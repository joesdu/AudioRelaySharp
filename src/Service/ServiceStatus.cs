using System.Text;
using System.Text.Json.Serialization;

namespace Relay;

public sealed record ActiveLink(string Key, string Name, string Identity, string Phase, bool Connected,
    bool Incoming, bool Browser, string Error, Route? Route, EncodingMode? SendCodec, string Transport,
    int Volume, int SendVolume, int RemoteVolume, bool Muted, bool SendMuted, bool Voice, int Level,
    int LatencyMs, int BufferMs, int Bitrate, long Sent, long Received, long Missing, long Late, long Repaired,
    int RepairGroup, bool Interleaved, bool Congested, long Errors, long WireLoss, long Parity, long Stale, bool RoutingRequested,
    string PairingCode)
{
    internal static ActiveLink From(Link link)
    {
        var m = link.Stats;
        var r = link.Route;
        var q = r?.Receive == true && link.Connected ? m.Queue : null;
        return new(link.Key, link.Name, link.Identity, link.Phase, link.Connected, link.Incoming, link.Browser, link.Error,
            r, r?.Send == true ? r.Transmit : null, m.Transport, m.Volume, m.SendVolume, m.PeerGain, m.Mute, m.MuteInput,
            m.MicSource || m.MicSink, m.HasAudio ? (int)(100 * Math.Max(m.Input, m.Output)) : 0, m.Rtt, q?.TargetMs ?? 0, m.Bitrate,
            m.Sent, m.Received, q?.Missing ?? 0, q?.Late ?? 0, q?.Recovered ?? 0,
            m.RepairGroup, m.Interleaved, m.Congested, m.Errors, m.WireLoss, m.ParitySent, m.Stale, link.RoutingRequested,
            link.PairingCode);
    }
}

public sealed record PendingRequest(string Code, string Name, string Address, string Description);

public sealed record ServiceStatus(string Name, string Fingerprint, int Port, bool Hosting, bool Web,
    bool Paused, bool MicMuted, bool PushToTalk, string LastMessage, TransportMode Transport, RepairMode Repair,
    Route Host, Route Client, VoiceOptions Voice, int Volume, bool AutoReconnect, bool AutoStart,
    ActiveLink[] Links, PendingRequest[] Requests, Nearby[] Nearby, Target[] Saved, string[] WebAddresses)
{
    public int ProcessId { get; init; }
    public string? ServiceVersion { get; init; }

    internal static ServiceStatus Read(RelayEngine engine)
    {
        var c = engine.Profile.Read;
        return new(c.Name, engine.Profile.Id, c.Port, engine.Hosting, c.Web && engine.Hosting, engine.Paused,
            engine.Voice.Muted, c.PushToTalk, engine.Status, c.Transport, c.Repair, c.Defaults(true), c.Defaults(false),
            engine.Voice.Options, c.Volume, c.AutoReconnect, c.AutoStart,
            engine.Links.Select(ActiveLink.From).ToArray(),
            engine.Requests.Select(r => new PendingRequest(r.Code, r.Name, r.Address, r.Description)).ToArray(),
            engine.Radar?.Devices ?? [], c.Saved, c.Web && engine.Hosting
                ? engine.LocalOnly ? [$"https://127.0.0.1:{Config.WebPort}/"] :
                    Lan.Addresses().Select(ip => $"https://{ip}:{Config.WebPort}/").ToArray() : [])
            { ProcessId = Environment.ProcessId, ServiceVersion = ReleaseUpdates.Installed.ToString() };
    }

    internal string MicState => MicMuted ? "muted" : Links.Any(l => l.Connected && l.Voice) ? "live" : "idle";

    // One end may already trust its local route. It still needs to show
    // the code until the other end confirms its new source or sink.
    internal IEnumerable<ActiveLink> AwaitingPeer => Links.Where(l => l.PairingCode.Length != 0 &&
        !Requests.Any(p => p.Code == l.PairingCode));

    internal IEnumerable<string> PairingPrompts()
    {
        foreach (var p in Requests) yield return $"Pair {p.Code}  {p.Name}  {p.Address}  {p.Description}";
        foreach (var l in AwaitingPeer) yield return $"Verify {l.PairingCode} on the other device  {l.Name}  {l.Key}";
    }

    public string Describe()
    {
        var b = new StringBuilder();
        b.AppendLine($"{Name}  •  host {(Hosting ? $"on :{Port}" : "off")}  •  web {(Web ? "on" : "off")}  •  mic {MicState}{(Paused ? "  •  paused" : "")}");
        b.AppendLine($"Host   {Host.Source} → peer → {Host.Sink}");
        b.AppendLine($"Client {Client.Source} → peer → {Client.Sink}");
        b.AppendLine($"{Transport}  •  {Client.Codec.Label()}  •  uplink {Client.Uplink?.Label() ?? "same"}  •  buffer {(Client.BufferMs == 0 ? "auto" : $"{Client.BufferMs} ms")}  •  FEC {Repair}");
        b.AppendLine($"Voice  {Voice.Preset}  •  {Voice.Model}");
        foreach (string url in WebAddresses) b.AppendLine(url);
        foreach (var prompt in PairingPrompts()) b.AppendLine(prompt);
        foreach (var l in Links)
        {
            b.AppendLine($"{l.Key}  {l.Name}  {l.Phase}  {l.Error}");
            if (l.RoutingRequested) b.AppendLine($"  Sidetone reported. Preview with scene {l.Key} headset preview");
            if (l.Connected) b.AppendLine($"  ↑ {l.SendCodec?.Label() ?? "off"}  ↓ {(l.Route?.Receive == true ? l.Route.Codec.Label() : "off")}  RTT {l.LatencyMs} ms  buffer {l.BufferMs} ms  drop {l.Missing}  recovered {l.Repaired}");
        }
        if (LastMessage.Length > 0) b.AppendLine(LastMessage);
        return b.ToString().TrimEnd();
    }
}

public sealed record ServiceReply(bool Ok, string Text, ServiceStatus? State = null, Device[]? Devices = null,
    RoutingPlan? Plan = null)
{
    internal static ServiceReply Error(string text) => new(false, text);
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ServiceReply))]
[JsonSerializable(typeof(string[]))]
internal partial class ControlJson : JsonSerializerContext;
