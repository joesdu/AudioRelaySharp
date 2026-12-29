using Relay.Voice;

namespace Relay;

// The control plane swaps whole processors. The media thread takes one
// volatile reference per packet and owns all of its filter and GRU state.
public sealed class VoiceControl : IStudioVoice
{
    readonly Profile profile;
    readonly Lock gate = new(), apply = new();
    readonly HashSet<Meter> attached = [];
    Func<SpectralFilter>? model;
    VoiceOptions active;
    volatile bool muted;
    object? press;
    int previews, microphones;

    internal IDisposable Preview()
    {
        lock (gate)
        {
            previews++;
            foreach (var meter in attached) meter.Previewing = true;
        }
        return new PreviewScope(this);
    }

    sealed class PreviewScope(VoiceControl owner) : IDisposable
    {
        public void Dispose()
        {
            lock (owner.gate)
                if (--owner.previews == 0)
                    foreach (var meter in owner.attached) meter.Previewing = false;
        }
    }

    public VoiceModels Models { get; }
    public bool Muted => muted;
    public bool MicrophoneInUse => Volatile.Read(ref microphones) != 0;
    public event Action? StateChanged;
    public VoiceOptions Options { get { lock (gate) return active; } }
    public string? Warning { get; private set; }

    public VoiceControl(Profile profile)
    {
        this.profile = profile;
        Models = new(profile.DirectoryPath);
        active = profile.Read.Voice;
        muted = profile.Read.PushToTalk;
        try { model = Models.Load(active.Model); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            active = active with { Model = NoiseModel.None };
            Warning = "降噪模型不可用，已旁路 AI 降噪";
        }
    }

    public static bool IsMic(string source) => source == "mic" || source.StartsWith("in:", StringComparison.Ordinal);

    public void SetPushToTalk(bool enabled)
    {
        lock (gate)
        {
            profile.Update(c => c with { PushToTalk = enabled });
            if (enabled || press != null) SetMuted(true);
            press = null;
        }
        StateChanged?.Invoke();
    }

    bool SetMuted(bool value)
    {
        if (muted == value) return false;
        muted = value;
        foreach (var meter in attached) meter.MicMuted = value;
        return true;
    }

    // A tap, tray action or IPC toggle must not latch the microphone
    // open while push-to-talk is enabled. Only a held press can open it.
    public bool Mute(bool? value = null)
    {
        lock (gate)
        {
            bool next = value ?? !muted;
            if (!next && profile.Read.PushToTalk) return false;
            press = null;
            if (!SetMuted(next)) return true;
        }
        StateChanged?.Invoke();
        return true;
    }

    // Only the control which acquired the press may release it. A mute
    // command always wins, including during a held keyboard shortcut.
    public void Hold(object owner, bool down)
    {
        lock (gate)
        {
            if (down)
            {
                if (press != null || microphones == 0 || !profile.Read.PushToTalk) return;
                press = owner;
            }
            else
            {
                if (press != owner) return;
                press = null;
            }
            if (!SetMuted(!down)) return;
        }
        StateChanged?.Invoke();
    }

    public void Apply(VoiceOptions settings) => Update(_ => settings);

    // Serialize edits from all front ends. Reading and verifying weights
    // must never delay a key release, a mute or a status query.
    public void Update(Func<VoiceOptions, VoiceOptions> edit, CancellationToken token = default)
    {
        lock (apply)
        {
            token.ThrowIfCancellationRequested();
            var settings = edit(active);
            if (!settings.Valid()) throw new ArgumentOutOfRangeException(nameof(edit));
            if (settings == active && settings == profile.Read.Voice && Warning == null) return;
            var factory = settings.Model == active.Model ? model : Models.Load(settings.Model);
            token.ThrowIfCancellationRequested();
            profile.Update(c => c with { Voice = settings });
            lock (gate)
            {
                active = settings;
                model = factory;
                Warning = null;
                foreach (var meter in attached) Configure(meter);
            }
        }
    }

    public IDisposable Attach(Meter meter, Route route, bool incomingMic)
    {
        meter.MicSource = IsMic(route.Source);
        meter.MicSink = incomingMic && route.Receive;
        lock (gate)
        {
            meter.MicMuted = muted;
            meter.Previewing = previews > 0;
            Configure(meter);
            if (!attached.Add(meter)) throw new InvalidOperationException("Audio stream already attached");
            if (meter.MicSource || meter.MicSink) microphones++;
        }
        if (meter.MicSource || meter.MicSink) StateChanged?.Invoke();
        return new Binding(this, meter);
    }

    void Configure(Meter meter)
    {
        meter.InputProcessor = meter.MicSource && !active.Bypass ? new(active, model) : null;
        meter.OutputProcessor = meter.MicSink && !active.Bypass ? new(active, model) : null;
    }

    internal VoiceProcessor TestProcessor()
    {
        lock (gate) return new(active, model);
    }

    sealed class Binding(VoiceControl owner, Meter meter) : IDisposable
    {
        public void Dispose()
        {
            bool microphone = meter.MicSource || meter.MicSink;
            lock (owner.gate)
            {
                if (!owner.attached.Remove(meter)) return;
                if (microphone && --owner.microphones == 0 && owner.profile.Read.PushToTalk)
                {
                    owner.press = null;
                    owner.SetMuted(true);
                }
                meter.InputProcessor = meter.OutputProcessor = null;
            }
            if (microphone) owner.StateChanged?.Invoke();
        }
    }
}
