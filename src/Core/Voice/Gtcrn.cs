using System.Numerics.Tensors;

namespace Relay.Voice;

// Streaming GTCRN. All spectral rows use contiguous channels. Fold batch
// normalization into decoder weights once and retain only the dilated history.
internal sealed class Gtcrn(Weights w)
{
    const int Width = 33, Stride = 16, Map = Width * Stride;
    readonly GroupLinear reduce = new(w, "onnx::MatMul_3414", 1, 192, 64);
    readonly GroupLinear expand = new(w, "onnx::MatMul_3932", 1, 64, 192);
    readonly Kernel down0 = new(w, 3380, 9, 16, 5, 3422);
    readonly Kernel down1 = new(w, 3383, 8, 16, 5, 3423);
    readonly Kernel up1 = new(w, 3, 8, 16, 5, 3927, "conv", "bn");
    readonly Kernel up0 = new(w, 4, 16, 2, 5, 0, "conv", "bn");
    readonly Block[] blocks =
    [
        new(w, 0, 1, 3431, 3451), new(w, 1, 2, 3472, 3492), new(w, 2, 5, 3513, 3533),
        new(w, 3, 5, 3834, 3854), new(w, 4, 2, 3867, 3887), new(w, 5, 1, 3900, 3920)
    ];
    readonly DualPath first = new(w, 1, 3595, 3661), second = new(w, 2, 3733, 3799);

    sealed class Kernel
    {
        readonly float[] weight, bias;
        readonly int inputs, outputs;
        readonly float slope;

        public Kernel(Weights weights, int id, int channels, int outputs, int count, int activation,
            string? key = null, string? norm = null)
        {
            this.outputs = outputs;
            inputs = channels * count;
            slope = activation == 0 ? 1 : weights.Get("onnx::PRelu_" + activation, 1)[0];
            if (key == null)
            {
                weight = weights.Get("onnx::Conv_" + id, outputs * inputs);
                bias = weights.Get("onnx::Conv_" + (id + 1), outputs);
                return;
            }
            string prefix = $"decoder.de_convs.{id}.";
            var source = weights.Get(prefix + key + ".weight", outputs * inputs);
            var b = weights.Get(prefix + key + ".bias", outputs);
            var scale = weights.Get(prefix + norm + ".weight", outputs);
            var shift = weights.Get(prefix + norm + ".bias", outputs);
            var mean = weights.Get(prefix + norm + ".running_mean", outputs);
            var variance = weights.Get(prefix + norm + ".running_var", outputs);
            weight = new float[source.Length];
            bias = new float[outputs];
            int group = channels == 1 ? 1 : id == 3 ? 8 : outputs;
            for (int j = 0; j < outputs; j++)
            {
                float factor = scale[j] / MathF.Sqrt(variance[j] + 1e-5f);
                bias[j] = shift[j] + (b[j] - mean[j]) * factor;
                for (int i = 0; i < channels; i++)
                for (int k = 0; k < count; k++)
                {
                    int row = (j / group * channels + i) * group + j % group;
                    weight[j * inputs + i * count + k] = factor * source[row * count + count - 1 - k];
                }
            }
        }

        public float At(int output, ReadOnlySpan<float> x)
        {
            float v = bias[output] + TensorPrimitives.Dot(x, weight.AsSpan(output * inputs, inputs));
            return v >= 0 ? v : v * slope;
        }

        public void Apply(ReadOnlySpan<float> x, Span<float> y)
        {
            for (int i = 0; i < outputs; i++) y[i] = At(i, x);
        }

        public void Resize(ReadOnlySpan<float> input, Span<float> output, bool up, int groups = 1)
        {
            int channels = inputs / 5, step = channels * groups;
            int width = input.Length / step;
            Span<float> row = stackalloc float[inputs];
            for (int f = 0; f < output.Length / outputs; f++)
            for (int g = 0; g < groups; g++)
            {
                for (int k = 0; k < 5; k++)
                {
                    int index = (up ? f : 2 * f) + k - 2;
                    bool valid = up ? (index & 1) == 0 && (uint)(index / 2) < width : (uint)index < width;
                    if (up) index /= 2;
                    for (int c = 0; c < channels; c++)
                        row[c * 5 + k] = valid ? input[index * step + g * channels + c] : 0;
                }
                for (int j = g * (outputs / groups); j < (g + 1) * (outputs / groups); j++)
                    output[f * outputs + j] = At(j, row);
            }
        }
    }

    static void Neighbors(ReadOnlySpan<float> input, Span<float> output, int channels, int stride)
    {
        int width = input.Length / stride;
        for (int f = 0; f < width; f++)
        for (int c = 0; c < channels; c++)
        {
            int pos = f * stride + c, i = (f * channels + c) * 3;
            output[i] = f > 0 ? input[pos - stride] : 0;
            output[i + 1] = input[pos];
            output[i + 2] = f + 1 < width ? input[pos + stride] : 0;
        }
    }

    sealed class Block
    {
        public readonly int Dilation;
        readonly Kernel before, depth, after;
        readonly Gru attention;
        readonly GroupLinear projection;
        readonly float[] bias;

        public Block(Weights weights, int id, int dilation, int slope, int gru)
        {
            Dilation = dilation;
            int key = 3386 + id * 9;
            if (id < 3)
            {
                before = new(weights, key, 24, 16, 1, slope);
                depth = new(weights, key + 3, 1, 16, 9, slope + 1);
                after = new(weights, key + 6, 16, 8, 1, 0);
            }
            else
            {
                before = new(weights, id - 3, 24, 16, 1, slope, "point_conv1", "point_bn1");
                depth = new(weights, id - 3, 1, 16, 9, slope + 1, "depth_conv.ConvTranspose2d", "depth_bn");
                after = new(weights, id - 3, 16, 8, 1, 0, "point_conv2", "point_bn2");
            }
            attention = new(weights, gru, 16, 8);
            projection = new(weights, "onnx::MatMul_" + (gru + 3), 1, 16, 8);
            string prefix = id < 3 ? $"encoder.en_convs.{id + 2}" : $"decoder.de_convs.{id - 3}";
            bias = weights.Get(prefix + ".tra.att_fc.bias", 8);
        }

        public void Apply(ReadOnlySpan<float> input, Span<float> output, Span<float> memory, Span<float> hidden)
        {
            Span<float> unfolded = stackalloc float[Width * 24];
            Neighbors(input, unfolded, 8, 16);
            var current = memory[^Map..];
            for (int f = 0; f < Width; f++)
                before.Apply(unfolded.Slice(f * 24, 24), current[(f * Stride)..]);

            Span<float> patch = stackalloc float[9], row = stackalloc float[Stride];
            Span<float> energy = stackalloc float[8], gates = stackalloc float[8];
            energy.Clear();
            for (int f = 0; f < Width; f++)
            {
                for (int c = 0; c < Stride; c++)
                {
                    for (int t = 0; t < 3; t++)
                    {
                        int pos = t * Dilation * Map + f * Stride + c;
                        patch[t * 3] = f == 0 ? 0 : memory[pos - Stride];
                        patch[t * 3 + 1] = memory[pos];
                        patch[t * 3 + 2] = f + 1 == Width ? 0 : memory[pos + Stride];
                    }
                    row[c] = depth.At(c, patch);
                }
                for (int c = 0; c < 8; c++)
                {
                    float v = after.At(c, row);
                    energy[c] += v * v;
                    output[f * Stride + 2 * c] = v;
                    output[f * Stride + 2 * c + 1] = input[f * Stride + 8 + c];
                }
            }
            memory[Map..].CopyTo(memory);
            for (int c = 0; c < 8; c++) energy[c] /= Width;
            attention.Step(energy, hidden);
            projection.Apply(hidden, gates, relu: false);
            TensorPrimitives.Add(gates, bias, gates);
            TensorPrimitives.Sigmoid(gates, gates);
            for (int i = 0; i < Map; i += 2) output[i] *= gates[(i / 2) % 8];
        }
    }

    sealed class DualPath(Weights weights, int id, int intra, int inter)
    {
        readonly Gru[] frequency =
        [
            new(weights, intra, 4, 8, 0, 2), new(weights, intra, 4, 8, 1, 2),
            new(weights, intra + 43, 4, 8, 0, 2), new(weights, intra + 43, 4, 8, 1, 2)
        ];
        readonly Gru[] time = [new(weights, inter, 8, 8), new(weights, inter + 20, 8, 8)];
        readonly Projection horizontal = new(weights, $"dpgrnn{id}.intra", intra + 45);
        readonly Projection vertical = new(weights, $"dpgrnn{id}.inter", inter + 23);

        public void Apply(Span<float> x, Span<float> memory)
        {
            Span<float> temp = stackalloc float[Map], state = stackalloc float[4];
            for (int lane = 0; lane < 4; lane++)
            {
                state.Clear();
                for (int i = 0; i < Width; i++)
                {
                    int pos = ((lane & 1) == 0 ? i : Width - 1 - i) * Stride;
                    frequency[lane].Step(x.Slice(pos + lane / 2 * 8, 8), state);
                    state.CopyTo(temp[(pos + lane * 4)..]);
                }
            }
            horizontal.Add(temp, x);
            for (int i = 0; i < Map; i += 8)
                time[(i / 8) % 2].Step(x.Slice(i, 8), memory.Slice(i, 8));
            vertical.Add(memory, x);
        }
    }

    sealed class Projection(Weights weights, string prefix, int id)
    {
        readonly GroupLinear fc = new(weights, "onnx::MatMul_" + id, 1, 16, 16);
        readonly float[] bias = weights.Get(prefix + "_fc.bias", Stride);
        readonly float[] scale = weights.Get(prefix + "_ln.weight", Map);
        readonly float[] offset = weights.Get(prefix + "_ln.bias", Map);

        public void Add(ReadOnlySpan<float> input, Span<float> output)
        {
            Span<float> values = stackalloc float[Map];
            for (int i = 0; i < Map; i += Stride)
            {
                var row = values.Slice(i, Stride);
                fc.Apply(input.Slice(i, Stride), row, relu: false);
                TensorPrimitives.Add(row, bias, row);
            }
            float mean = TensorPrimitives.Sum(values) / Map;
            TensorPrimitives.Subtract(values, mean, values);
            float norm = 1 / MathF.Sqrt(TensorPrimitives.Dot(values, values) / Map + 1e-5f);
            for (int i = 0; i < Map; i++) output[i] += values[i] * norm * scale[i] + offset[i];
        }
    }

    internal sealed class State(Gtcrn net)
    {
        readonly float[][] memory = net.blocks.Select(b => new float[Map * (b.Dilation * 2 + 1)]).ToArray();
        readonly float[] hidden = new float[6 * Stride], inter = new float[2 * Map];
        readonly float[] first = new float[Stride * 65], skips = new float[Map * 4];
        readonly float[] a = new float[129 * 9], b = new float[Stride * 65];

        public void Reset()
        {
            foreach (var frames in memory) Array.Clear(frames);
            Array.Clear(hidden);
            Array.Clear(inter);
        }

        public void Predict(ReadOnlySpan<float> input, Span<float> output)
        {
            Span<float> features = stackalloc float[129 * 3];
            Span<float> high = stackalloc float[192], low = stackalloc float[64];
            for (int c = 0; c < 3; c++)
            {
                for (int i = 0; i < 257; i++)
                {
                    float re = input[2 * i], im = input[2 * i + 1];
                    float v = c == 0 ? MathF.Sqrt(re * re + im * im + 1e-12f) : c == 1 ? re : im;
                    if (i < 65) features[3 * i + c] = v;
                    else high[i - 65] = v;
                }
                net.reduce.Apply(high, low, relu: false);
                for (int i = 0; i < 64; i++) features[(65 + i) * 3 + c] = low[i];
            }
            Neighbors(features, a, 3, 3);
            net.down0.Resize(a, first, false);
            net.down1.Resize(first, skips.AsSpan(0, Map), false, 2);
            for (int i = 0; i < 3; i++)
                net.blocks[i].Apply(skips.AsSpan(i * Map, Map), skips.AsSpan((i + 1) * Map, Map),
                    memory[i], hidden.AsSpan(i * Stride, Stride));

            var x = a.AsSpan(0, Map);
            var y = b.AsSpan(0, Map);
            skips.AsSpan(3 * Map).CopyTo(x);
            net.first.Apply(x, inter.AsSpan(0, Map));
            net.second.Apply(x, inter.AsSpan(Map));
            for (int i = 3; i < 6; i++)
            {
                TensorPrimitives.Add(x, skips.AsSpan((6 - i) * Map, Map), x);
                net.blocks[i].Apply(x, y, memory[i], hidden.AsSpan(i * Stride, Stride));
                var tmp = x;
                x = y;
                y = tmp;
            }
            TensorPrimitives.Add(x, skips.AsSpan(0, Map), x);
            net.up1.Resize(x, a.AsSpan(0, first.Length), true, 2);
            TensorPrimitives.Add(first, a.AsSpan(0, first.Length), a.AsSpan(0, first.Length));
            var mask = b.AsSpan(0, 2 * 129);
            net.up0.Resize(a.AsSpan(0, first.Length), mask, true);
            TensorPrimitives.Tanh(mask, mask);
            mask[..130].CopyTo(output);
            for (int c = 0; c < 2; c++)
            {
                for (int i = 0; i < 64; i++) low[i] = mask[130 + i * 2 + c];
                net.expand.Apply(low, high, relu: false);
                for (int i = 0; i < 192; i++) output[(i + 65) * 2 + c] = high[i];
            }
            for (int i = 0; i < 514; i += 2)
            {
                float real = output[i], imag = output[i + 1];
                output[i] = real * input[i] - imag * input[i + 1];
                output[i + 1] = real * input[i + 1] + imag * input[i];
            }
        }
    }
}
