using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Relay;

// A private, versioned channel separate from the public CLI/JSON format.
// No certificate, grants, PCM, model weights or arbitrary command lines cross it.
internal enum StudioOp
{
    Hello, Poll, Preferences, Voice, Mute, Press, Release, PushToTalk, Devices, Scan, Host, Web, Pause,
    Connect, Disconnect, Answer, Buffer, Route, ClearRoutes, Forget, Scene, AskRouting, DismissRouting,
    Mix, ClearStatus, InstallCable, Record, Play, EndTrial, Stop, Detach
}

internal sealed record StudioCommand(StudioOp Op, long Session = 0, bool Flag = false, int Value = 0,
    string? Text = null, Target? Target = null, Route? Route = null, RoutingPlan? Plan = null,
    MixControl Mix = default, VoiceOptions? Voice = null, PreferenceEdit? Edit = null, long Trial = 0)
{
    public long Id { get; set; }
}

internal sealed record StudioReply(long Id, string? Error = null, StudioFrame? Frame = null,
    Device[]? Devices = null, CableResult? Cable = null, CableStep? Progress = null);

internal sealed record StudioFrame(int Pid, bool Managed, string Fingerprint, Config? Settings, int Grants,
    bool Hosting, bool Paused, bool MicMuted, bool InUse, VoiceOptions Voice, string? Warning, string Status,
    PeerFrame[] Peers, TicketFrame[] Tickets, Nearby[] Nearby, bool Bundled);

internal readonly record struct TicketFrame(long Ticket, string Code, string Name, string Address, string Description);

// A new connection to the same address gets a new session number. Never
// apply a delayed slider, approval or disconnect to a replacement connection.
internal readonly record struct PeerFrame(long Session, string Key, string Name, string Identity, string Phase,
    string Error, string PairingCode, bool Incoming, bool Connected, bool CanAskForRouting, bool RoutingRequested,
    bool RemoteSends, bool RemoteReceives, Route? Route, long MeterId, string CodecBackend, int Rtt, int Bitrate,
    bool MicSource, bool MicSink, float Input, float Output, int Volume, int SendVolume, int PeerGain, int RemoteGain,
    bool Mute, bool MuteInput, long Sent, long Received, long Errors, bool RepairNegotiated, int RepairGroup,
    bool Interleaved, bool Congested, long WireLoss, long ParitySent, int BufferMs, PlaybackReading Playback)
{
    internal static PeerFrame Capture(Link l)
    {
        var m = l.Stats;
        bool audio = m.HasAudio;
        return new(l.Session, l.Key, l.Name, l.Identity, l.Phase, l.Error, l.PairingCode, l.Incoming, l.Connected,
            l.CanAskForRouting, l.RoutingRequested, l.RemoteSends, l.RemoteReceives, l.Route, m.Started, m.CodecBackend,
            m.Rtt, m.Bitrate, m.MicSource, m.MicSink, audio ? m.Input : 0, audio ? m.Output : 0,
            m.Volume, m.SendVolume, m.PeerGain, m.RemoteGain, m.Mute, m.MuteInput, m.Sent, m.Received, m.Errors,
            m.RepairNegotiated, m.RepairGroup, m.Interleaved, m.Congested, m.WireLoss, m.ParitySent, m.BufferMs, m.Reading);
    }

    internal Link Apply(Link? previous)
    {
        var l = previous ?? new Link(Key, Name, Incoming) { Session = Session };
        l.Name = Name;
        l.Identity = Identity;
        l.Phase = Phase;
        l.Error = Error;
        l.PairingCode = PairingCode;
        l.Connected = Connected;
        l.CanAskForRouting = CanAskForRouting;
        l.RoutingRequested = RoutingRequested;
        l.RemoteSends = RemoteSends;
        l.RemoteReceives = RemoteReceives;
        l.Route = Route;
        if (l.Stats.Started != MeterId) l.Stats = new Meter { Started = MeterId };
        var m = l.Stats;
        m.CodecBackend = CodecBackend;
        m.Rtt = Rtt;
        m.Bitrate = Bitrate;
        m.MicSource = MicSource;
        m.MicSink = MicSink;
        m.Input = Input;
        m.Output = Output;
        m.LastAudio = Input != 0 || Output != 0 ? Environment.TickCount64 : 0;
        m.Volume = Volume;
        m.SendVolume = SendVolume;
        m.PeerGain = PeerGain;
        m.RemoteGain = RemoteGain;
        m.Mute = Mute;
        m.MuteInput = MuteInput;
        m.Sent = Sent;
        m.Received = Received;
        m.Errors = Errors;
        m.RepairNegotiated = RepairNegotiated;
        m.RepairGroup = RepairGroup;
        m.Interleaved = Interleaved;
        m.Congested = Congested;
        m.WireLoss = WireLoss;
        m.ParitySent = ParitySent;
        m.BufferMs = BufferMs;
        m.RemoteReading = Playback;
        return l;
    }
}

// Send only the fields the user changed. A concurrent TUI change, a newly
// paired computer or a background route update must survive a UI edit.
internal sealed record PreferenceEdit
{
    public string? Name { get; init; }
    public string? Theme { get; init; }
    public bool? Dark { get; init; }
    public bool? English { get; init; }
    public bool? ReduceMotion { get; init; }
    public bool? Tray { get; init; }
    public bool? StopServiceOnClose { get; init; }
    public bool? MicHotkeys { get; init; }
    public string? MicShortcut { get; init; }
    public bool? AutoStart { get; init; }
    public bool? AutoReconnect { get; init; }
    public UpdateSettings? Updates { get; init; }
    public string? HostSource { get; init; }
    public string? HostSink { get; init; }
    public string? ClientSource { get; init; }
    public string? ClientSink { get; init; }
    public bool? PendingCable16 { get; init; }
    public int? Volume { get; init; }
    public EncodingMode? Codec { get; init; }
    public bool SetUplink { get; init; }
    public EncodingMode? Uplink { get; init; }
    public TransportMode? Transport { get; init; }
    public RepairMode? Repair { get; init; }

    internal static PreferenceEdit Between(Config a, Config b) => new()
    {
        Name = a.Name == b.Name ? null : b.Name,
        Theme = a.Theme == b.Theme ? null : b.Theme,
        Dark = Changed(a.Dark, b.Dark),
        English = Changed(a.English, b.English),
        ReduceMotion = Changed(a.ReduceMotion, b.ReduceMotion),
        Tray = Changed(a.Tray, b.Tray),
        StopServiceOnClose = Changed(a.StopServiceOnClose, b.StopServiceOnClose),
        MicHotkeys = Changed(a.MicHotkeys, b.MicHotkeys),
        MicShortcut = a.MicShortcut == b.MicShortcut ? null : b.MicShortcut,
        AutoStart = Changed(a.AutoStart, b.AutoStart),
        AutoReconnect = Changed(a.AutoReconnect, b.AutoReconnect),
        Updates = Changed(a.Updates, b.Updates),
        HostSource = a.HostSource == b.HostSource ? null : b.HostSource,
        HostSink = a.HostSink == b.HostSink ? null : b.HostSink,
        ClientSource = a.ClientSource == b.ClientSource ? null : b.ClientSource,
        ClientSink = a.ClientSink == b.ClientSink ? null : b.ClientSink,
        PendingCable16 = Changed(a.PendingCable16, b.PendingCable16),
        Volume = Changed(a.Volume, b.Volume),
        Codec = Changed(a.Codec, b.Codec),
        SetUplink = a.Uplink != b.Uplink,
        Uplink = b.Uplink,
        Transport = Changed(a.Transport, b.Transport),
        Repair = Changed(a.Repair, b.Repair)
    };

    static T? Changed<T>(T a, T b) where T : struct => EqualityComparer<T>.Default.Equals(a, b) ? null : b;

    internal Config Apply(Config c)
    {
        var next = c with
        {
            Name = Name == null ? c.Name : Config.Clean(Name), Theme = Theme ?? c.Theme,
            Dark = Dark ?? c.Dark, English = English ?? c.English, ReduceMotion = ReduceMotion ?? c.ReduceMotion,
            Tray = Tray ?? c.Tray, StopServiceOnClose = StopServiceOnClose ?? c.StopServiceOnClose,
            MicHotkeys = MicHotkeys ?? c.MicHotkeys, MicShortcut = MicShortcut ?? c.MicShortcut,
            AutoStart = AutoStart ?? c.AutoStart, AutoReconnect = AutoReconnect ?? c.AutoReconnect,
            Updates = Updates ?? c.Updates, HostSource = HostSource ?? c.HostSource, HostSink = HostSink ?? c.HostSink,
            ClientSource = ClientSource ?? c.ClientSource, ClientSink = ClientSink ?? c.ClientSink,
            PendingCable16 = PendingCable16 ?? c.PendingCable16, Volume = Volume ?? c.Volume,
            Codec = Codec ?? c.Codec, Uplink = SetUplink ? Uplink : c.Uplink,
            Transport = Transport ?? c.Transport, Repair = Repair ?? c.Repair
        };
        if (!next.IsValid() || MicShortcut is { Length: > 80 } || Theme is { Length: > 64 })
            throw new InvalidDataException("Invalid settings.");
        return next;
    }
}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(StudioCommand))]
[JsonSerializable(typeof(StudioReply))]
internal partial class StudioJson : JsonSerializerContext;

internal static class StudioWire
{
    public static string Endpoint(string home) => LocalControl.Endpoint(home) + "-studio1";
    const int MaxFrame = 2 * 1024 * 1024;

    public static async ValueTask<T> Read<T>(Stream pipe, JsonTypeInfo<T> type, byte[] header, CancellationToken stop)
    {
        await pipe.ReadExactlyAsync(header, stop).ConfigureAwait(false);
        int size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is <= 0 or > MaxFrame) throw new InvalidDataException("Invalid control frame.");
        byte[] data = ArrayPool<byte>.Shared.Rent(size);
        try
        {
            await pipe.ReadExactlyAsync(data.AsMemory(0, size), stop).ConfigureAwait(false);
            return JsonSerializer.Deserialize(data.AsSpan(0, size), type) ?? throw new InvalidDataException();
        }
        finally { ArrayPool<byte>.Shared.Return(data); }
    }

    // Single writer per pipe. Reuse the backing store and send the length and
    // payload in one write, including on Windows byte-mode pipes.
    public static async ValueTask Write<T>(Stream pipe, T item, JsonTypeInfo<T> type,
        ArrayBufferWriter<byte> bytes, Utf8JsonWriter json, CancellationToken stop)
    {
        bytes.ResetWrittenCount();
        json.Reset(bytes);
        bytes.GetSpan(4);
        bytes.Advance(4);
        JsonSerializer.Serialize(json, item, type);
        if (bytes.WrittenCount > MaxFrame + 4) throw new InvalidDataException("Control frame too large.");
        BinaryPrimitives.WriteInt32LittleEndian(MemoryMarshal.AsMemory(bytes.WrittenMemory).Span, bytes.WrittenCount - 4);
        await pipe.WriteAsync(bytes.WrittenMemory, stop).ConfigureAwait(false);
    }
}
