using System.Numerics.Tensors;
using Relay.Voice;

namespace Relay;

public enum VoicePreset { Original, Meeting, Noisy, Podcast, Custom }

public readonly record struct Equalizer(int Hz31, int Hz62, int Hz125, int Hz250, int Hz500, int Hz1K,
    int Hz2K, int Hz4K, int Hz8K, int Hz16K)
{
    public static ReadOnlySpan<int> Frequencies => [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000];

    public int this[int band] => band switch
    {
        0 => Hz31, 1 => Hz62, 2 => Hz125, 3 => Hz250, 4 => Hz500, 5 => Hz1K, 6 => Hz2K, 7 => Hz4K,
        8 => Hz8K, 9 => Hz16K, _ => throw new ArgumentOutOfRangeException(nameof(band))
    };

    public static Equalizer From(ReadOnlySpan<int> values)
    {
        if (values.Length != 10) throw new ArgumentException("Expected ten bands");
        return new(values[0], values[1], values[2], values[3], values[4], values[5], values[6],
            values[7], values[8], values[9]);
    }

    public bool IsValid()
    {
        for (int i = 0; i < 10; i++) if (this[i] is < -12 or > 12) return false;
        return true;
    }
}

public readonly record struct VoiceOptions(VoicePreset Preset = VoicePreset.Original,
    NoiseModel Model = NoiseModel.None, bool LowCut = false, bool AutoGain = false,
    int GateDb = 0, bool ReduceTail = false, Equalizer Eq = default)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Bypass => Model == NoiseModel.None && !LowCut && !AutoGain && GateDb == 0 && !ReduceTail && Eq == default;
    internal bool Valid() => Enum.IsDefined(Preset) && Enum.IsDefined(Model) &&
        (GateDb == 0 || GateDb is >= -75 and <= -20) && Eq.IsValid();

    public static VoiceOptions For(VoicePreset mode) => mode switch
    {
        VoicePreset.Meeting => new(mode, LowCut: true, AutoGain: true, GateDb: -52),
        VoicePreset.Noisy => new(mode, LowCut: true, AutoGain: true, GateDb: -42, ReduceTail: true,
            Eq: new(-6, -4, -2, -1, 0, 1, 2, 1, 0, -1)),
        VoicePreset.Podcast => new(mode, LowCut: true, AutoGain: true, GateDb: -60,
            Eq: new(-5, -3, 1, -2, -1, 0, 1, 2, 1, 0)),
        _ => default
    };
}

// Runs on the media worker, never the audio device callback. Mono is only
// formed on an explicitly processed microphone path. Bypass is bit-exact.
internal sealed class VoiceProcessor
{
    readonly VoiceOptions options;
    readonly SpectralFilter? neural;
    readonly Biquad[] filters;
    readonly float threshold;
    float level, gain = 1, gate = 1, previous = 1, tail;
    int hangover;
    bool idle;
    public bool Speaking { get; private set; }

    public VoiceProcessor(VoiceOptions options, Func<SpectralFilter>? makeFilter = null)
    {
        this.options = options;
        neural = makeFilter?.Invoke();
        var list = new List<Biquad>();
        if (options.LowCut) list.Add(new Biquad(85));
        for (int i = 0; i < 10; i++)
            if (options.Eq[i] != 0) list.Add(new Biquad(Equalizer.Frequencies[i], options.Eq[i]));
        filters = list.ToArray();
        threshold = MathF.Pow(10, (options.GateDb == 0 ? -54 : options.GateDb) / 20f);
    }

    public void Silence()
    {
        if (idle) return;
        idle = true;
        Speaking = false;
        hangover = 0;
        level = tail = 0;
        previous = gate = gain = 1;
        foreach (ref var filter in filters.AsSpan()) filter.Reset();
        neural?.Reset();
    }

    public void Process(Span<short> stereo)
    {
        if (options.Bypass) return;
        idle = false;
        Span<float> mono = stackalloc float[Audio.Frames];
        while (!stereo.IsEmpty)
        {
            int frames = Math.Min(mono.Length, stereo.Length / 2);
            if (frames == 0) throw new ArgumentException("Expected stereo samples");
            var block = mono[..frames];
            for (int i = 0; i < frames; i++) block[i] = (stereo[2 * i] + stereo[2 * i + 1]) * (1f / 65536);
            neural?.Process(block);
            foreach (ref var filter in filters.AsSpan()) filter.Apply(block);
            float rms = MathF.Sqrt(TensorPrimitives.Dot(block, block) / frames);
            if (rms >= threshold) hangover = 28;
            else if (hangover > 0) hangover--;
            Speaking = hangover > 0;
            // Short attack, 140 ms hold. Ramp the block boundary to avoid
            // switching clicks. Quiet passages cannot drive the AGC upward.
            gate += (Speaking || options.GateDb == 0 ? 1 - gate : -gate * .12f);
            level += (rms - level) * (rms > level ? .22f : .018f);
            if (options.AutoGain && rms > threshold)
            {
                float target = Math.Clamp(.105f / Math.Max(.001f, level), .24f, 3.5f);
                gain += (target - gain) * (target < gain ? .35f : .012f);
            }
            tail = Math.Max(rms, tail * .957f);
            float room = options.ReduceTail && tail > threshold ? Math.Clamp(4 * rms / tail, .25f, 1) : 1;
            float end = gain * gate * room;
            float delta = (end - previous) / frames;
            for (int i = 0; i < frames; i++)
            {
                float v = block[i] * (previous + delta * (i + 1));
                if (MathF.Abs(v) > .85f) v = MathF.CopySign(.85f + .15f * MathF.Tanh((MathF.Abs(v) - .85f) / .15f), v);
                stereo[2 * i] = stereo[2 * i + 1] = (short)(32767 * v);
            }
            previous = end;
            stereo = stereo[(frames * 2)..];
        }
    }

    // Transposed direct form II, one octave per peaking section.
    struct Biquad
    {
        readonly float b0, b1, b2, a1, a2;
        float s1, s2;
        public Biquad(int frequency, int db = 0)
        {
            double omega = 2 * Math.PI * frequency / Audio.Rate;
            double alpha = Math.Sin(omega) / (db == 0 ? Math.Sqrt(2) : 2 * Math.Sqrt(2));
            double a = Math.Pow(10, db / 40d), c = Math.Cos(omega), scale = 1 / (1 + alpha / a);
            a1 = (float)(-2 * c * scale);
            a2 = (float)((1 - alpha / a) * scale);
            b0 = (float)((db == 0 ? .5 * (1 + c) : 1 + alpha * a) * scale);
            b1 = db == 0 ? -2 * b0 : a1;
            b2 = db == 0 ? b0 : (float)((1 - alpha * a) * scale);
        }
        public void Reset() => s1 = s2 = 0;
        public void Apply(Span<float> data)
        {
            foreach (ref float x in data)
            {
                float y = b0 * x + s1;
                s1 = b1 * x - a1 * y + s2;
                s2 = b2 * x - a2 * y;
                x = y;
            }
            if (MathF.Abs(s1) + MathF.Abs(s2) < 1e-20f) Reset();
        }
    }
}
