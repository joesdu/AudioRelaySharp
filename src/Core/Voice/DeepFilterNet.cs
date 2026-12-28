using System.Numerics.Tensors;

namespace Relay.Voice;

// Fixed streaming evaluation of the published 48 kHz DeepFilterNet 2 and 3
// graphs. Tensors stay frequency-major in memory, including skip connections.
// No session creation or graph interpretation in the media loop.
internal sealed class DeepFilterNet
{
    const int Channels = 64, Hidden = 256, Bands = 32, Bins = 96;
    readonly bool v3;
    readonly float[] erbKernel, erbBias, specKernel, filterKernel, maskKernel;
    readonly float maskBias;
    readonly Pointwise specMix, filterMix;
    readonly FreqConv enc1, enc2, enc3, specDown;
    readonly FreqConv up1, up2, up3;
    readonly Residual skip0, skip1, skip2, skip3;
    readonly GroupLinear specMap, encoderIn, maskIn, maskOut, filterIn, filterOut;
    readonly GroupLinear? encoderOut, filterSkip;
    readonly Gru encoder, mask1, mask2, filter1, filter2;

    public DeepFilterNet(Dictionary<string, Weights> layers, bool v3)
    {
        this.v3 = v3;
        var enc = layers["enc"];
        int e = v3 ? 282 : 268;
        erbKernel = enc.Get($"onnx::Conv_{e}", Channels * 9);
        erbBias = enc.Get($"onnx::Conv_{e + 1}", Channels);
        specKernel = enc.Get("df_conv0.1.weight", Channels * 9);
        specMix = new(enc, e + 12);
        enc1 = new(enc, "erb_conv1", e + 3);
        enc2 = new(enc, "erb_conv2", e + 6);
        enc3 = new(enc, "erb_conv3", e + 9);
        specDown = new(enc, "df_conv1", e + 15);
        specMap = new(enc, "df_fc_emb.0.weight", v3 ? 32 : 8, 3072, 512);
        encoderIn = new(enc, "emb_gru.linear_in.0.weight", v3 ? 16 : 8, v3 ? 512 : 1024, Hidden);
        encoder = new(enc, v3 ? 3 : 318, constant: v3);
        if (v3) encoderOut = new(enc, "emb_gru.linear_out.0.weight", 16, Hidden, 512);

        var mask = layers["erb_dec"];
        int m = v3 ? 288 : 283;
        maskIn = new(mask, "emb_gru.linear_in.0.weight", v3 ? 16 : 8, v3 ? 512 : Hidden, Hidden);
        mask1 = new(mask, 3, constant: true);
        mask2 = new(mask, 9, constant: true);
        maskOut = new(mask, "emb_gru.linear_out.0.weight", v3 ? 16 : 8, Hidden, 512);
        skip3 = new(mask, m);
        up3 = new(mask, "convt3", m + 3);
        skip2 = new(mask, m + 6);
        up2 = new(mask, "convt2", m + 9);
        skip1 = new(mask, m + 12);
        up1 = new(mask, "convt1", m + 15);
        skip0 = new(mask, m + 18);
        maskKernel = mask.Get($"onnx::Conv_{m + 21}", Channels * 3);
        maskBias = mask.Get($"onnx::Conv_{m + 22}", 1)[0];

        var df = layers["df_dec"];
        filterIn = new(df, "df_gru.linear_in.0.weight", 8, v3 ? 512 : Hidden, Hidden);
        filter1 = new(df, v3 ? 291 : 273);
        filter2 = new(df, v3 ? 311 : 293);
        if (v3) filterSkip = new(df, "df_skip.weight", 16, 512, Hidden);
        filterOut = new(df, "df_out.0.weight", v3 ? 16 : 8, Hidden, Bins * 10);
        filterMix = new(df, v3 ? 268 : 250, 10);
        var conv = df.Get("df_convp.1.weight", 10 * 32 * 5);
        filterKernel = new float[conv.Length];
        for (int i = 0; i < 10; i++)
        for (int t = 0; t < 5; t++)
        for (int c = 0; c < 32; c++)
            filterKernel[(i * 5 + t) * 32 + c] = conv[(i * 32 + c) * 5 + t];
    }

    sealed class Pointwise(Weights layer, int id, int size = Channels)
    {
        readonly float[] w = layer.Get($"onnx::Conv_{id}", size * size);
        readonly float[] b = layer.Get($"onnx::Conv_{id + 1}", size);

        public void Apply(ReadOnlySpan<float> input, Span<float> output)
        {
            for (int c = 0; c < size; c++)
                output[c] = Math.Max(0, TensorPrimitives.Dot(input, w.AsSpan(c * size, size)) + b[c]);
        }
    }

    sealed class FreqConv(Weights layer, string key, int id)
    {
        readonly float[] kernel = layer.Get(key + ".0.weight", Channels * 3);
        readonly Pointwise mix = new(layer, id);

        public void Apply(ReadOnlySpan<float> input, Span<float> output)
        {
            int width = input.Length / Channels, bins = output.Length / Channels;
            Span<float> row = stackalloc float[Channels];
            for (int f = 0; f < bins; f++)
            {
                bool up = bins > width;
                int center = up ? f / 2 : f * (width / bins);
                var current = input[(center * Channels)..];
                for (int c = 0; c < Channels; c++)
                {
                    int k = c * 3, i = center * Channels + c;
                    if (up)
                    {
                        row[c] = (f & 1) == 0 ? current[c] * kernel[k + 1]
                            : current[c] * kernel[k + 2] + (center + 1 < width ? current[c + Channels] * kernel[k] : 0);
                    }
                    else
                    {
                        row[c] = current[c] * kernel[k + 1] + (center > 0 ? input[i - Channels] * kernel[k] : 0)
                            + (center + 1 < width ? current[c + Channels] * kernel[k + 2] : 0);
                    }
                }
                mix.Apply(row, output[(f * Channels)..]);
            }
        }
    }

    sealed class Residual(Weights layer, int id)
    {
        readonly float[] scale = layer.Get($"onnx::Conv_{id}", Channels);
        readonly float[] offset = layer.Get($"onnx::Conv_{id + 1}", Channels);

        public void Add(ReadOnlySpan<float> skip, Span<float> row)
        {
            for (int i = 0; i < skip.Length; i++)
            {
                int c = i % Channels;
                row[i] += Math.Max(0, skip[i] * scale[c] + offset[c]);
            }
        }
    }

    // All mutable storage is bounded by one step of the network. The five
    // spectral feature maps rotate by index instead of being copied.
    internal sealed class State(DeepFilterNet model)
    {
        readonly float[] bands = new float[Bands * 3], features = new float[Bins * 2 * 3];
        readonly float[] e0 = new float[Bands * Channels], e1 = new float[16 * Channels];
        readonly float[] e2 = new float[8 * Channels], e3 = new float[8 * Channels];
        readonly float[] spectra = new float[5 * Bins * Channels], c1 = new float[48 * Channels];
        readonly float[] recurrent = new float[5 * Hidden];
        readonly float[] a = new float[Bands * Channels], b = new float[Bands * Channels];
        int cursor;

        public void Reset()
        {
            Array.Clear(bands);
            Array.Clear(features);
            Array.Clear(spectra);
            Array.Clear(recurrent);
        }

        public void Predict(ReadOnlySpan<float> erb, ReadOnlySpan<float> spectrum, Span<float> gains, Span<float> coefficients)
        {
            Feed(bands, erb);
            Feed(features, spectrum);
            var c0 = spectra.AsSpan(cursor * Bins * Channels, Bins * Channels);
            model.Initial(bands, e0, false);
            model.Initial(features, c0, true);
            model.enc1.Apply(e0, e1);
            model.enc2.Apply(e1, e2);
            model.enc3.Apply(e2, e3);
            model.specDown.Apply(c0, c1);

            Span<float> embedding = stackalloc float[512];
            Span<float> hidden = stackalloc float[Hidden];
            e3.CopyTo(a, 0);
            model.specMap.Apply(c1, a.AsSpan(512));
            if (model.v3) TensorPrimitives.Add(e3, a.AsSpan(512, 512), a.AsSpan(0, 512));
            model.encoderIn.Apply(a, hidden);
            var encoderState = recurrent.AsSpan(0, Hidden);
            model.encoder.Step(hidden, encoderState);
            if (model.encoderOut != null) model.encoderOut.Apply(encoderState, embedding);
            else encoderState.CopyTo(embedding);

            model.maskIn.Apply(embedding, hidden);
            Decode(model.mask1, model.mask2, 1, hidden);
            model.maskOut.Apply(hidden, a);
            model.skip3.Add(e3, a);
            model.up3.Apply(a.AsSpan(0, 512), b.AsSpan(0, 512));
            model.skip2.Add(e2, b);
            model.up2.Apply(b.AsSpan(0, 512), a.AsSpan(0, 1024));
            model.skip1.Add(e1, a);
            model.up1.Apply(a.AsSpan(0, 1024), b);
            model.skip0.Add(e0, b);
            model.Mask(b, gains);

            model.filterIn.Apply(embedding, hidden);
            Decode(model.filter1, model.filter2, 3, hidden, embedding);
            model.filterOut.Apply(hidden, coefficients, relu: false);
            TensorPrimitives.Tanh(coefficients, coefficients);
            cursor = (cursor + 1) % 5;
            model.Refine(spectra, cursor, coefficients);
        }

        void Decode(Gru first, Gru second, int index, Span<float> input, ReadOnlySpan<float> embedding = default)
        {
            var left = recurrent.AsSpan(index * Hidden, Hidden);
            var right = recurrent.AsSpan((index + 1) * Hidden, Hidden);
            first.Step(input, left);
            second.Step(left, right);
            if (!embedding.IsEmpty) model.filterSkip?.Apply(embedding, input, relu: false);
            if (model.v3 && embedding.IsEmpty) right.CopyTo(input);
            else TensorPrimitives.Add(input, right, input);
        }

        static void Feed(Span<float> history, ReadOnlySpan<float> current)
        {
            history[current.Length..].CopyTo(history);
            current.CopyTo(history[^current.Length..]);
        }
    }

    void Initial(ReadOnlySpan<float> input, Span<float> output, bool complex)
    {
        int width = complex ? Bins : Bands;
        var w = complex ? specKernel : erbKernel;
        Span<float> patch = stackalloc float[9];
        Span<float> row = stackalloc float[Channels];
        for (int f = 0; f < width; f++)
        {
            int group = complex ? Channels / 2 : Channels;
            for (int c = 0; c < Channels; c += group)
            {
                for (int t = 0; t < 3; t++)
                {
                    int pos = (complex ? 2 * t + c / group : t) * width + f;
                    patch[t * 3] = f == 0 ? 0 : input[pos - 1];
                    patch[t * 3 + 1] = input[pos];
                    patch[t * 3 + 2] = f + 1 == width ? 0 : input[pos + 1];
                }
                for (int j = c; j < c + group; j++)
                    row[j] = TensorPrimitives.Dot(patch, w.AsSpan(j * 9, 9));
            }
            var target = output[(f * Channels)..];
            if (complex) specMix.Apply(row, target);
            else for (int j = 0; j < Channels; j++) target[j] = Math.Max(0, row[j] + erbBias[j]);
        }
    }

    void Mask(ReadOnlySpan<float> input, Span<float> gains)
    {
        for (int f = 0; f < Bands; f++)
        {
            float sum = maskBias;
            for (int c = 0; c < Channels; c++)
            {
                int i = f * Channels + c;
                if (f > 0) sum += maskKernel[c * 3] * input[i - Channels];
                sum += maskKernel[c * 3 + 1] * input[i];
                if (f + 1 < Bands) sum += maskKernel[c * 3 + 2] * input[i + Channels];
            }
            gains[f] = sum;
        }
        TensorPrimitives.Sigmoid(gains, gains);
    }

    void Refine(ReadOnlySpan<float> spectra, int first, Span<float> coefficients)
    {
        Span<float> row = stackalloc float[10], refined = stackalloc float[10];
        for (int f = 0; f < Bins; f++)
        {
            row.Clear();
            for (int t = 0; t < 5; t++)
            {
                int pos = ((first + t) % 5 * Bins + f) * Channels;
                for (int j = 0; j < 10; j++)
                    row[j] += TensorPrimitives.Dot(spectra.Slice(pos + j / 5 * 32, 32), filterKernel.AsSpan((j * 5 + t) * 32, 32));
            }
            filterMix.Apply(row, refined);
            var band = coefficients.Slice(f * 10, 10);
            TensorPrimitives.Add(band, refined, band);
        }
    }
}
