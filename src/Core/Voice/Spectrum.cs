using System.Numerics;
using System.Runtime.InteropServices;

namespace Relay.Voice;

// Mixed-radix transform for the two trained window sizes. Reordering and
// twiddles are precomputed. A plan has no mutable scratch and is shared.
internal sealed class Spectrum
{
    public static readonly Spectrum Full = new(960), Speech = new(512);
    readonly int[] permutation;
    readonly Vector2[] roots;
    readonly int[] radices;
    readonly float[] window;
    public int Hop => permutation.Length / 2;

    Spectrum(int size)
    {
        roots = new Vector2[size];
        permutation = new int[size];
        window = new float[size];
        radices = size == 960 ? [2, 2, 2, 2, 2, 2, 3, 5] : [2, 2, 2, 2, 2, 2, 2, 2, 2];
        for (int i = 0; i < size; i++)
        {
            int x = i, reversed = 0;
            foreach (int r in radices)
            {
                reversed = reversed * r + x % r;
                x /= r;
            }
            permutation[i] = reversed;
            double angle = -2 * Math.PI * i / size;
            roots[i] = new((float)Math.Cos(angle), (float)Math.Sin(angle));
            double v = Math.Sin(Math.PI * (i + 0.5) / size);
            window[i] = (float)(size == 960 ? Math.Sin(Math.PI / 2 * v * v) : Math.Sin(Math.PI * i / size));
        }
    }

    static Vector2 Product(Vector2 a, Vector2 b) => new(a.X * b.X - a.Y * b.Y, a.Y * b.X + a.X * b.Y);

    void Transform(Span<Vector2> buffer)
    {
        Span<Vector2> group = stackalloc Vector2[5];
        int step = 1;
        foreach (int radix in radices)
        {
            int span = step * radix, interval = buffer.Length / span;
            for (int start = 0; start < buffer.Length; start += span)
            for (int j = 0; j < step; j++)
            {
                int pos = start + j;
                if (radix == 2)
                {
                    var a = buffer[pos];
                    var b = Product(buffer[pos + step], roots[j * interval]);
                    buffer[pos] = a + b;
                    buffer[pos + step] = a - b;
                }
                else
                {
                    for (int k = 0; k < radix; k++) group[k] = buffer[pos + k * step];
                    for (int k = 0; k < radix; k++)
                    {
                        int stride = (j + k * step) * interval;
                        var sum = group[0];
                        for (int m = 1; m < radix; m++) sum += Product(group[m], roots[m * stride % roots.Length]);
                        buffer[pos + k * step] = sum;
                    }
                }
            }
            step = span;
        }
    }

    public void Forward(ReadOnlySpan<float> input, Span<Vector2> output)
    {
        int size = roots.Length;
        Span<Vector2> work = stackalloc Vector2[size];
        for (int i = 0; i < size; i++)
        {
            int k = permutation[i];
            work[i] = new(input[k] * window[k], 0);
        }
        Transform(work);
        float factor = size == 960 ? 1f / size : 1;
        for (int i = 0; i <= Hop; i++) output[i] = work[i] * factor;
    }

    public void Inverse(ReadOnlySpan<Vector2> input, Span<float> output, Span<float> overlap)
    {
        int size = roots.Length;
        Span<Vector2> work = stackalloc Vector2[size];
        for (int i = 0; i < size; i++)
        {
            int k = permutation[i];
            work[i] = k > Hop ? input[size - k] : new(input[k].X, -input[k].Y);
        }
        Transform(work);
        float factor = size == 960 ? 1 : 1f / size;
        for (int i = 0; i < Hop; i++)
        {
            output[i] = overlap[i] + work[i].X * (window[i] * factor);
            overlap[i] = work[Hop + i].X * (window[Hop + i] * factor);
        }
    }
}

internal abstract class SpectralFilter(Spectrum plan)
{
    readonly float[] source = new float[plan.Hop * 2], ready = new float[plan.Hop], overlap = new float[plan.Hop];
    readonly Vector2[] bins = new Vector2[plan.Hop + 1];
    int index;

    protected abstract void Enhance(Span<Vector2> spectrum);

    public virtual void Reset()
    {
        Array.Clear(source);
        Array.Clear(ready);
        Array.Clear(overlap);
        index = 0;
    }

    protected float Next(float value)
    {
        float result = ready[index];
        int hop = ready.Length;
        source[hop + index] = value;
        if (++index == hop)
        {
            plan.Forward(source, bins);
            Enhance(bins);
            plan.Inverse(bins, ready, overlap);
            source.AsSpan(hop).CopyTo(source);
            index = 0;
        }
        return result;
    }

    public virtual void Process(Span<float> signal)
    {
        foreach (ref float value in signal) value = Next(value);
    }
}

internal sealed class WidebandFilter : SpectralFilter
{
    static readonly int[] boundaries = MakeBands();
    readonly DeepFilterNet.State state;
    readonly float[] means = new float[32], units = new float[96];
    readonly Vector2[] history = new Vector2[5 * 481];
    int head;

    public WidebandFilter(DeepFilterNet network) : base(Spectrum.Full)
    {
        state = new(network);
        Reset();
    }

    static int[] MakeBands()
    {
        // Equal perceptual steps on the ERB scale, minimum two bins per band.
        const double baseHz = 24.7 * 9.265;
        double range = Math.Log(1 + 24000 / baseHz);
        var limits = new int[33];
        for (int i = 1; i < 32; i++)
            limits[i] = Math.Max(limits[i - 1] + 2, (int)Math.Round(baseHz * (Math.Exp(range * i / 32) - 1) / 50));
        limits[32] = 481;
        return limits;
    }

    public override void Reset()
    {
        base.Reset();
        state.Reset();
        Array.Clear(history);
        for (int i = 0; i < means.Length; i++) means[i] = -60 - 30f * i / (means.Length - 1);
        for (int i = 0; i < units.Length; i++) units[i] = .001f - .0009f * i / (units.Length - 1);
        head = 0;
    }

    protected override void Enhance(Span<Vector2> spectrum)
    {
        Span<float> erb = stackalloc float[32], features = stackalloc float[192];
        Span<float> gains = stackalloc float[32], taps = stackalloc float[960];
        for (int b = 0; b < 32; b++)
        {
            float power = 0;
            int from = boundaries[b], end = boundaries[b + 1];
            for (int i = from; i < end; i++) power += spectrum[i].LengthSquared();
            float level = 10 * MathF.Log10(power / (end - from) + 1e-10f);
            means[b] += .01f * (level - means[b]);
            erb[b] = (level - means[b]) / 40;
        }
        for (int i = 0; i < 96; i++)
        {
            units[i] += .01f * (spectrum[i].Length() - units[i]);
            var value = spectrum[i] / MathF.Sqrt(Math.Max(1e-12f, units[i]));
            features[i] = value.X;
            features[96 + i] = value.Y;
        }
        state.Predict(erb, features, gains, taps);
        spectrum.CopyTo(history.AsSpan(head * 481));
        head = (head + 1) % 5;
        // The central spectrum aligns the ERB mask with the five-tap complex
        // filter. Both use exactly two future hops, including after a reset.
        var center = history.AsSpan((head + 2) % 5 * 481, 481);
        for (int b = 0; b < 32; b++)
            for (int i = Math.Max(96, boundaries[b]); i < boundaries[b + 1]; i++)
                spectrum[i] = center[i] * gains[b];
        spectrum[..96].Clear();
        for (int t = 0; t < 5; t++)
        {
            var sample = history.AsSpan((head + t) % 5 * 481, 96);
            for (int i = 0; i < sample.Length; i++)
            {
                int pos = i * 10 + t * 2;
                float re = taps[pos], im = taps[pos + 1];
                var x = sample[i];
                spectrum[i] += new Vector2(x.X * re - x.Y * im, x.X * im + x.Y * re);
            }
        }
    }
}

// GTCRN was trained at 16 kHz. Decimate after filtering, then synthesize
// three phases without running the FIR over inserted zeros.
internal sealed class SpeechFilter(Gtcrn network) : SpectralFilter(Spectrum.Speech)
{
    const int Taps = 99, Section = Taps / 3;
    static readonly float[] fir = LowPass();
    static readonly float[][] phases = Split();
    readonly Gtcrn.State state = new(network);
    readonly float[] down = new float[Taps * 2], up = new float[Section * 2];
    int cursor, decimated, phase;

    static float[] LowPass()
    {
        var result = new float[Taps];
        double sum = 0;
        for (int i = 0; i < Taps; i++)
        {
            int x = i - Taps / 2;
            double t = 2 * Math.PI * i / (Taps - 1);
            double window = .42 - .5 * Math.Cos(t) + .08 * Math.Cos(2 * t);
            const double cutoff = 7200d / 24000;
            result[i] = (float)(window * (x == 0 ? cutoff : Math.Sin(Math.PI * cutoff * x) / (Math.PI * x)));
            sum += result[i];
        }
        for (int i = 0; i < Taps; i++) result[i] /= (float)sum;
        return result;
    }

    static float[][] Split()
    {
        float[][] result = [new float[Section], new float[Section], new float[Section]];
        for (int i = 0; i < Taps; i++) result[i % 3][i / 3] = 3 * fir[i];
        return result;
    }

    protected override void Enhance(Span<Vector2> spectrum)
    {
        Span<float> output = stackalloc float[514];
        state.Predict(MemoryMarshal.Cast<Vector2, float>(spectrum), output);
        MemoryMarshal.Cast<float, Vector2>(output).CopyTo(spectrum);
    }

    public override void Reset()
    {
        base.Reset();
        state.Reset();
        Array.Clear(up);
        Array.Clear(down);
        phase = decimated = cursor = 0;
    }

    public override void Process(Span<float> signal)
    {
        foreach (ref float value in signal)
        {
            if (--cursor < 0) cursor = Taps - 1;
            down[cursor] = down[cursor + Taps] = value;
            if (phase == 0)
            {
                if (--decimated < 0) decimated = Section - 1;
                float mono = System.Numerics.Tensors.TensorPrimitives.Dot(down.AsSpan(cursor, Taps), fir);
                up[decimated] = up[decimated + Section] = Next(mono);
            }
            value = System.Numerics.Tensors.TensorPrimitives.Dot(up.AsSpan(decimated, Section), phases[phase]);
            if (++phase == 3) phase = 0;
        }
    }
}
