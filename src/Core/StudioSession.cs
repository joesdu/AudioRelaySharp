namespace Relay;

// The view can read the active profile, but never needs its private key or an
// audio device handle. Android runs in-process. Desktop implements this contract
// over a same-user control connection to the CLI.
public interface IStudioPreferences
{
    string Id { get; }
    Config Read { get; }
    int Grants => Read.Trusted.Length;
    void Update(Func<Config, Config> change);
}

public interface IStudioVoice
{
    bool MicrophoneInUse { get; }
    bool Muted { get; }
    VoiceOptions Options { get; }
    VoiceModels Models { get; }
    string? Warning { get; }
    bool Mute(bool? value = null);
    void Hold(object owner, bool down);
    void SetPushToTalk(bool enabled);
    void Update(Func<VoiceOptions, VoiceOptions> edit, CancellationToken token = default);
}

public interface IStudioTrial : IDisposable
{
    bool Available { get; }
    Task RecordAsync(string source, Meter? remote = null);
    Task PlayAsync(bool processed, string sink = "default");
}

public enum MixControl { Receive, Send, Peer, MuteReceive, MuteSend }

public interface IStudioSession
{
    IStudioPreferences Profile { get; }
    IStudioVoice Voice { get; }
    IStudioTrial CreateTrial();
    bool Hosting { get; }
    bool Paused { get; }
    Link[] Links { get; }
    Request[] Requests { get; }
    Nearby[] Nearby { get; }
    string Status { get; set; }
    void Report(string text);
    void Scan();
    IReadOnlyList<Device> Devices();
    Task ShareAsync(bool enable);
    void Connect(Target target, Route? desired);
    void Disconnect(Link link);
    void Answer(Request request, bool accept);
    void SetPaused(bool pause);
    void SetBuffer(PlaybackBuffer buffer);
    void SetRoute(string identity, Route? route);
    void ClearRoutes();
    void ForgetAll();
    Task ApplySceneAsync(RoutingPlan plan, Link? link);
    void RequestRouting(Link link);
    void DismissRouting(Link link);
    void Mix(Link link, MixControl control, int value);
}

public sealed partial class RelayEngine
{
    IStudioPreferences IStudioSession.Profile => Profile;
    IStudioVoice IStudioSession.Voice => Voice;
    IStudioTrial IStudioSession.CreateTrial() => new VoiceTrial(this);
    bool IStudioSession.Paused => Paused;
    Nearby[] IStudioSession.Nearby => Radar?.Devices ?? [];
    string IStudioSession.Status { get => Status; set => Status = value; }
    void IStudioSession.Scan() => Radar?.Refresh();
    IReadOnlyList<Device> IStudioSession.Devices() => Backend.Devices();
    Task IStudioSession.ShareAsync(bool enable)
    {
        Serve(enable);
        Profile.Update(c => c with { Host = enable, Web = enable && c.Web });
        return Task.CompletedTask;
    }

    void IStudioSession.Connect(Target target, Route? desired) => Connect(target, desired);
    void IStudioSession.Disconnect(Link link) => link.Disconnect();
    void IStudioSession.Answer(Request request, bool accept) => request.Answer(accept);
    void IStudioSession.DismissRouting(Link link) => link.RoutingRequested = false;
    void IStudioSession.Mix(Link link, MixControl control, int value) => link.Stats.Adjust(control, value);
    Task IStudioSession.ApplySceneAsync(RoutingPlan plan, Link? link)
    {
        ApplyScene(plan, link);
        return Task.CompletedTask;
    }
}

// The desktop mirror has no playout queue or hardware rings. A small copy of
// their counters is enough for the latency chart and session details.
public readonly record struct PlaybackReading(int QueuedMs, int TargetMs, int PeakQueueMs, double JitterMs,
    BufferConstraint Constraint, long Missing, long Late, long Skipped, long Starvations, long Recovered,
    int Quantum, int HardwareUnderruns, long DeviceSkips, double Ppm);

public sealed partial class Meter
{
    internal PlaybackReading? RemoteReading;
    public PlaybackReading Reading
    {
        get
        {
            if (RemoteReading is { } reading) return reading;
            var q = queue;
            return new(q?.QueuedMs ?? 0, q?.TargetMs ?? 0, q?.PeakQueueMs ?? 0, q?.JitterMs ?? 0,
                q?.Constraint ?? default, q?.Missing ?? 0, q?.Late ?? 0, q?.Skipped ?? 0, q?.Starvations ?? 0,
                q?.Recovered ?? 0, playback?.Quantum ?? 0, playback?.HardwareUnderruns ?? 0, DeviceSkips, Drift.Ppm);
        }
    }

    internal void Adjust(MixControl control, int value)
    {
        switch (control)
        {
            case MixControl.Receive: Volume = Math.Clamp(value, 0, 150); break;
            case MixControl.Send: SendVolume = Math.Clamp(value, 0, 150); break;
            case MixControl.Peer: PeerGain = Math.Clamp(value, 0, 100); break;
            case MixControl.MuteReceive: Mute = value != 0; break;
            case MixControl.MuteSend: MuteInput = value != 0; break;
            default: throw new ArgumentOutOfRangeException(nameof(control));
        }
    }
}

public enum ServiceAction { Start, Stop, Restart }

public interface IDesktopService
{
    bool Running { get; }
    bool Managed { get; }
    int ProcessId { get; }
    bool Tick(bool visible);
    Task ChangeAsync(ServiceAction action);
}
