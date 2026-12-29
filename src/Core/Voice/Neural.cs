using System.Numerics.Tensors;

namespace Relay.Voice;

// Immutable weights are shared by all live links. Only the small recurrent
// state belongs to a particular microphone. Every matrix is output-major, so
// the same contiguous FP32 reduction runs on SSE2, NEON and newer processors.
internal sealed class Gru
{
    readonly float[] input, recurrent, bias;
    readonly int size, features, offset;

    public Gru(Weights weights, int id, int size = 256, int features = 256, int direction = 0, int directions = 1,
        bool constant = false)
    {
        string Name(int i) => constant ? $"/emb_gru/Constant_{id + i}_output_0" : $"onnx::GRU_{id + i}";
        this.size = size;
        this.features = features;
        offset = direction * size * 3;
        input = weights.Get(Name(0), directions * size * 3 * features);
        recurrent = weights.Get(Name(1), directions * size * 3 * size);
        bias = weights.Get(Name(directions == 2 ? -1 : 2), directions * size * 6);
    }

    // ONNX z,r,h gate order, with the reset applied after the recurrent
    // affine transform. Keep the previous state intact through all three.
    public void Step(ReadOnlySpan<float> x, Span<float> state)
    {
        int n = size;
        Span<float> gates = stackalloc float[n * 3];
        for (int i = 0; i < 2 * n; i++)
        {
            int row = offset + i;
            gates[i] = bias[2 * offset + i] + TensorPrimitives.Dot(x, input.AsSpan(row * features, features))
                     + bias[2 * offset + 3 * n + i] + TensorPrimitives.Dot(state, recurrent.AsSpan(row * n, n));
        }
        var mix = gates[..(2 * n)];
        TensorPrimitives.Sigmoid(mix, mix);
        var candidate = gates[(2 * n)..];
        for (int i = 0; i < n; i++)
        {
            int row = offset + 2 * n + i;
            float value = bias[offset + row] + TensorPrimitives.Dot(x, input.AsSpan(row * features, features));
            float history = bias[offset + row + 3 * n] + TensorPrimitives.Dot(state, recurrent.AsSpan(row * n, n));
            candidate[i] = value + gates[n + i] * history;
        }
        TensorPrimitives.Tanh(candidate, candidate);
        for (int i = 0; i < n; i++) state[i] = candidate[i] + gates[i] * (state[i] - candidate[i]);
    }
}

internal sealed class GroupLinear
{
    readonly float[] matrix;
    readonly int inputs, outputs, groups;

    public GroupLinear(Weights weights, string key, int groups, int inputs, int outputs)
    {
        this.groups = groups;
        this.inputs = inputs / groups;
        this.outputs = outputs / groups;
        var original = weights.Get(key, this.inputs * outputs);
        matrix = new float[original.Length];
        for (int g = 0; g < groups; g++)
        for (int i = 0; i < this.inputs; i++)
        for (int j = 0; j < this.outputs; j++)
            matrix[(g * this.outputs + j) * this.inputs + i] = original[(g * this.inputs + i) * this.outputs + j];
    }

    public void Apply(ReadOnlySpan<float> source, Span<float> destination, bool relu = true)
    {
        for (int g = 0; g < groups; g++)
        {
            var x = source.Slice(g * inputs, inputs);
            for (int j = 0; j < outputs; j++)
            {
                int k = g * outputs + j;
                float dot = TensorPrimitives.Dot(x, matrix.AsSpan(k * inputs, inputs));
                destination[k] = relu ? Math.Max(0, dot) : dot;
            }
        }
    }
}
