using System.Globalization;
using System.Text.Json;

namespace Relay;

// One CLI service per desktop profile. Control clients never open audio
// hardware or serialize samples over the control pipe.
public sealed class AudioService(RelayEngine engine, Func<bool, Task> web)
{
    public const string Help = """
        AudioRelaySharp
          serve [command ...]            run the service in the foreground
          tui                            attach a terminal or start a local service
          gui | status | devices | scan | requests | saved | shutdown
          host on|off     web on|off     pause on|off      mic on|off|toggle
          connect IP[:PORT] [listen|mic|headset]           IPv6 [address]:port
          allow CODE | deny CODE         disconnect KEY|all
          scene host|client|KEY listen|mic|headset [preview]    ask-routing KEY
          route host|client|KEY SOURCE SINK [QUALITY [UPLINK]]
          reset-route KEY|all            forget all
          gain KEY send|receive|peer PERCENT     mute KEY send|receive on|off
          volume 0..150                  buffer auto|low|normal|music|5..200
          quality pcm|10|24|32|64|96|128|160|256|450 [UPLINK|same]
          transport auto|udp|tcp         fec auto|off|on
          voice original|meeting|noisy|podcast  voice ai off|gtcrn|df3|df2
          voice gain|cut|tail on|off     voice gate off|-75..-20
          voice eq DB ...                ten bands from 31 Hz to 16 kHz, -12..12
          models [download MODEL | import ABSOLUTE_PATH]
          test-mic raw|processed [KEY]
          shortcut down|up|toggle CHORD  use the compositor binding from Settings
          set name NAME | set reconnect|autoconnect|ptt on|off
          usb list|on|off [SERIAL]       update            cable install (Windows)
        Use device IDs from devices, link keys from status, and off to disable a direction.
        mic off mutes only the microphone. Verify both codes before using allow.
        Append --json to a command for machine-readable output. ARS_PROFILE selects a profile.
        """;

    public Func<string, Task>? Prepare { get; init; }
    public Func<Task<CableResult>>? InstallCable { get; init; }
    public Action? Activate { get; set; }
    public Action? Shutdown { get; set; }
    public RelayEngine Engine => engine;
    internal ShortcutControl Shortcuts { get; } = new(engine);
    readonly SemaphoreSlim changes = new(1, 1);
    Profile Profile => engine.Profile;
    Config Config => Profile.Read;

    public async Task StartAsync()
    {
        engine.Start();
        if (Config.Web && engine.Hosting) await web(true).ConfigureAwait(false);
    }

    public static string Json(ServiceReply reply) => JsonSerializer.Serialize(reply, ControlJson.Default.ServiceReply);
    public ServiceStatus Snapshot() => ServiceStatus.Read(engine);

    static bool Switch(string text) => text switch
    {
        "on" => true, "off" => false, _ => throw new FormatException("Use on or off.")
    };

    static int Number(string s, int min, int max) => int.TryParse(s, NumberStyles.AllowLeadingSign,
        CultureInfo.InvariantCulture, out int n) && n >= min && n <= max ? n :
        throw new FormatException($"Expected an integer between {min} and {max}.");

    static EncodingMode Quality(string value) => value == "pcm" ? EncodingMode.Pcm :
        int.TryParse(value, out var rate) && AudioQuality.TryFromKbps(rate, out var mode) ? mode :
        throw new FormatException("Unknown quality. Use pcm or a supported bitrate.");

    static NoiseModel Model(string name) => name switch
    {
        "gtcrn" => NoiseModel.Gtcrn, "df3" => NoiseModel.DeepFilterNet3, "df2" => NoiseModel.DeepFilterNet2,
        "off" => NoiseModel.None, _ => throw new FormatException("Use gtcrn, df3, df2 or off.")
    };

    static AudioScenario Scene(string name) => name switch
    {
        "listen" => AudioScenario.Listen, "mic" => AudioScenario.Microphone, "headset" => AudioScenario.Headset,
        _ => throw new FormatException("Use listen, mic or headset.")
    };

    Link Peer(string key) => engine.Links.SingleOrDefault(l => l.Key == key && l.Connected)
        ?? throw new ArgumentException("No matching active link. Use status to get the exact key.");

    static PlaybackBuffer Buffer(string name)
    {
        int n = name switch
        {
            "auto" => 0, "low" => 10, "normal" => 25, "music" => 100,
            _ => Number(name, 5, 200)
        };
        if (n % 5 != 0) throw new FormatException("Buffer must be a multiple of 5 ms.");
        return new PlaybackBuffer(n, char.IsAsciiDigit(name[0]));
    }

    void ChangeVoice(string[] args)
    {
        engine.Voice.Update(current => args switch
        {
            [_, "original"] => default,
            [_, "meeting"] => VoiceOptions.For(VoicePreset.Meeting) with { Model = current.Model },
            [_, "noisy"] => VoiceOptions.For(VoicePreset.Noisy) with { Model = current.Model },
            [_, "podcast"] => VoiceOptions.For(VoicePreset.Podcast) with { Model = current.Model },
            [_, "ai", var id] => current with { Model = Model(id) },
            [_, "gain", var value] => current with { Preset = VoicePreset.Custom, AutoGain = Switch(value) },
            [_, "cut", var value] => current with { Preset = VoicePreset.Custom, LowCut = Switch(value) },
            [_, "tail", var value] => current with { Preset = VoicePreset.Custom, ReduceTail = Switch(value) },
            [_, "gate", var value] => current with { Preset = VoicePreset.Custom, GateDb = value == "off" ? 0 : Number(value, -75, -20) },
            [_, "eq", ..] when args.Length == 12 => current with { Preset = VoicePreset.Custom,
                Eq = Equalizer.From(args.Skip(2).Select(x => Number(x, -12, 12)).ToArray()) },
            _ => throw new FormatException("Invalid voice setting. See help.")
        });
    }

    void SetRoute(string[] args)
    {
        string key = args[1], source = args[2], sink = args[3];
        var devices = engine.Backend.Devices();
        if (source == "off" && sink == "off" ||
            source != "off" && !devices.Any(d => d.Capture && d.Id == source) ||
            sink != "off" && !devices.Any(d => !d.Capture && d.Id == sink))
            throw new ArgumentException("Invalid route. Check devices and enable at least one direction.");
        bool defaults = key is "host" or "client";
        var peer = defaults ? null : Peer(key);
        if (peer?.Browser == true) throw new ArgumentException("Browser sessions use the host defaults.");
        bool host = peer?.Incoming ?? key == "host";
        if (args.Length > 4 && host) throw new ArgumentException("The connecting peer controls quality.");
        var route = (peer == null ? Config.Defaults(host) : Config.Preferred(peer.Identity, host))
            with { Source = source, Sink = sink };
        if (args.Length > 4) route = route with { Codec = Quality(args[4]) };
        if (args.Length > 5) route = route with { Uplink = args[5] == "same" ? null : Quality(args[5]) };
        if (peer != null) engine.SetRoute(peer.Identity, route);
        else Profile.Update(c => host ? c with { HostSource = source, HostSink = sink, PendingCable16 = false } :
            c with { ClientSource = source, ClientSink = sink, Codec = route.Codec, Uplink = route.Uplink });
    }

    public async Task<ServiceReply> ExecuteAsync(string[] args, CancellationToken token = default)
    {
        if (args is not { Length: > 0 and <= 16 } ||
            args.Any(a => string.IsNullOrEmpty(a) || a.Length > 1100 || a.Any(char.IsControl)))
            return ServiceReply.Error("Invalid command. Use help.");
        try
        {
            switch (args)
            {
                case ["status"]:
                    var status = Snapshot();
                    return new(true, status.Describe(), status);
                case ["requests"]:
                    var pending = Snapshot();
                    return new(true, string.Join('\n', pending.PairingPrompts()), pending);
                case ["saved"]:
                    return new(true, string.Join('\n', Config.Saved.Select(x => $"{x.Key}  {x.Name}")), Snapshot());
                case ["devices"]:
                    var devices = engine.Backend.Devices().ToArray();
                    return new(true, string.Join('\n', devices.Select(d => $"{(d.Capture ? "in " : "out")}  {d.Id}  {d.Name}")),
                        Devices: devices);
                case ["scan"]:
                    engine.Radar?.Refresh();
                    await Task.Delay(450, token).ConfigureAwait(false);
                    var scan = Snapshot();
                    return new(true, string.Join('\n', scan.Nearby.Select(n => $"{n.Device.Key}  {n.Device.Name}")), scan);
                case ["help"]: return new(true, Help);
                case ["gui"]:
                    if (Activate == null) return ServiceReply.Error("GUI unavailable on this service.");
                    Activate();
                    return new(true, "Opening AudioRelaySharp");
                case ["shutdown"]: return new(true, "Stopping AudioRelaySharp");
                case ["shortcut", "down" or "up" or "toggle", var chord]:
                    return Shortcuts.Invoke(args[1], chord);
                case ["mic", var value]:
                    if (!engine.Voice.Mute(value == "toggle" ? null : !Switch(value)))
                        return ServiceReply.Error("Push-to-talk is enabled. Hold the talk button or use set ptt off first.");
                    return new(true, engine.Voice.Muted ? "Microphone muted" : "Microphone open");
                case ["pause", var value]:
                    engine.SetPaused(Switch(value));
                    return new(true, engine.Paused ? "Paused" : "Resumed");
                case ["allow" or "deny", var code]:
                    var matches = engine.Requests.Where(r => r.Code == code).ToArray();
                    if (matches.Length != 1) return ServiceReply.Error("No unique pending request for that code.");
                    matches[0].Answer(args[0] == "allow");
                    return new(true, args[0] == "allow" ? "Accepted" : "Rejected");
                case ["models"]:
                    var store = engine.Voice.Models;
                    return new(true, store.Folder + "\n" + string.Join('\n', VoiceModel.All.Select(m =>
                        $"{m.Title}  {(store.Present(m.Id) ? "local" : "missing")}  +{m.DelayMs} ms  {m.Download}")));
                case ["models", "import", var path]:
                    if (!Path.IsPathFullyQualified(path)) return ServiceReply.Error("Use an absolute path to a model file.");
                    using (var inputFile = File.OpenRead(path))
                    {
                        var model = await engine.Voice.Models.ImportAsync(inputFile, token).ConfigureAwait(false);
                        return new(true, engine.Voice.Models.Location(model));
                    }
                case ["models", "download", var id] when id != "off":
                    await engine.Voice.Models.DownloadAsync(Model(id), token).ConfigureAwait(false);
                    return new(true, engine.Voice.Models.Location(Model(id)));
                case ["update"]:
                    var update = await ReleaseUpdates.CheckAsync(token).ConfigureAwait(false);
                    return update.Version == null ? ServiceReply.Error(update.Error.ToString()) :
                        new(true, $"{ReleaseUpdates.Installed} → {update.Version}\n" +
                            $"{(Config.English ? update.NotesEnglish : update.Notes) ?? update.NotesEnglish ?? update.Notes}\n" +
                            $"{ReleaseUpdates.Package(update.Version.ToString(), update.Asset) ?? ReleaseUpdates.Details(update.Version.ToString())}");
                case ["usb", ..]:
                    return new(true, await UsbBridge.Command(args[1..], Config.Port, token).ConfigureAwait(false));
                case ["test-mic", "raw" or "processed", ..] when args.Length is 2 or 3:
                    Meter? input = args.Length == 3 ? Peer(args[2]).Stats : null;
                    if (input == null && Prepare != null) await Prepare("mic").ConfigureAwait(false);
                    using (var trial = new VoiceTrial(engine))
                    using (token.Register(trial.Dispose))
                    {
                        await trial.RecordAsync("mic", input).ConfigureAwait(false);
                        await trial.PlayAsync(args[1] == "processed").ConfigureAwait(false);
                    }
                    return new(true, "Sample cleared");
            }
            await changes.WaitAsync(token).ConfigureAwait(false);
            try { return await ChangeAsync(args).ConfigureAwait(false); }
            finally { changes.Release(); }
        }
        catch (OperationCanceledException) { return ServiceReply.Error("Cancelled or timed out."); }
        catch (Exception e) { return ServiceReply.Error(e.Message); }
    }

    async Task<ServiceReply> ChangeAsync(string[] args)
    {
        switch (args)
        {
            case ["host", var value]:
                bool on = Switch(value);
                if (on && !Config.Defaults(true).Send && !Config.Defaults(true).Receive)
                    return ServiceReply.Error("Choose a host route first.");
                if (on && Prepare != null) await Prepare(Config.HostSource).ConfigureAwait(false);
                engine.Serve(on);
                if (!on) await web(false).ConfigureAwait(false);
                Profile.Update(c => c with { Host = on, Web = on && c.Web });
                break;
            case ["web", var value]:
                bool enable = Switch(value);
                if (enable && !engine.Hosting) return ServiceReply.Error("Use host on before web on.");
                await web(enable).ConfigureAwait(false);
                Profile.Update(c => c with { Web = enable });
                break;
            case ["connect", var address, ..] when args.Length is 2 or 3:
                var target = Target.Parse(address);
                var saved = Config.Saved.FirstOrDefault(p => p.Key == target.Key);
                var peer = saved ?? engine.Radar?.Devices.FirstOrDefault(p => p.Device.Key == target.Key)?.Device ?? target;
                Route? route = null;
                if (args.Length == 3)
                {
                    var plan = AudioScenarios.Plan(Scene(args[2]), false, engine.Backend.Devices());
                    if (!plan.Ready) return ServiceReply.Error(plan.Blocker!);
                    route = plan.WithDevices(Config.Preferred(peer.Id, false));
                }
                if (Prepare != null) await Prepare((route ?? Config.Preferred(peer.Id, false)).Source).ConfigureAwait(false);
                var link = engine.Connect(peer, route);
                return new(true, $"{link.Key}  {link.Phase}  •  check requests on both peers");
            case ["disconnect", var key]:
                var links = engine.Links.Where(l => key == "all" || l.Key == key).ToArray();
                if (links.Length == 0) return ServiceReply.Error("No matching connection.");
                foreach (var l in links) l.Disconnect();
                break;
            case ["ask-routing", var key]:
                engine.RequestRouting(Peer(key));
                break;
            case ["scene", var sceneTarget, var name, ..] when args.Length == 3 || (args.Length == 4 && args[3] == "preview"):
                var scenePeer = sceneTarget is "host" or "client" ? null : Peer(sceneTarget);
                var scene = AudioScenarios.Plan(Scene(name), scenePeer?.Incoming ?? sceneTarget == "host", engine.Backend.Devices());
                if (scene.Ready && args.Length == 3) engine.ApplyScene(scene, scenePeer);
                return new(scene.Ready, scene.Blocker ?? $"{scene.Source} → peer → {scene.Sink}\n{scene.Tip}", Plan: scene);
            case ["route", ..] when args.Length is >= 4 and <= 6:
                SetRoute(args);
                return new(true, "Saved. Reconnect to apply devices and encoding.");
            case ["reset-route", var key]:
                if (key == "all") engine.ClearRoutes();
                else engine.SetRoute(Peer(key).Identity, null);
                break;
            case ["forget", "all"]: engine.ForgetAll(); break;
            case ["voice", ..]: ChangeVoice(args); break;
            case ["volume", var value]:
                int percent = Number(value, 0, 150);
                Profile.Update(c => c with { Volume = percent });
                foreach (var session in engine.Links) session.Stats.Volume = percent;
                break;
            case ["gain", var key, "receive" or "send" or "peer", var value]:
                var meter = Peer(key).Stats;
                int gain = Number(value, 0, args[2] == "peer" ? 100 : 150);
                if (args[2] == "receive") meter.Volume = gain;
                else if (args[2] == "send") meter.SendVolume = gain;
                else meter.PeerGain = gain;
                break;
            case ["mute", var key, "receive" or "send", var value]:
                var mixer = Peer(key).Stats;
                if (args[2] == "receive") mixer.Mute = Switch(value);
                else mixer.MuteInput = Switch(value);
                break;
            case ["quality", var value, ..] when args.Length is 2 or 3:
                Profile.Update(c => c with { Codec = Quality(value), Uplink = args.Length == 2 ? c.Uplink :
                    args[2] == "same" ? null : Quality(args[2]) });
                break;
            case ["buffer", var value]:
                engine.SetBuffer(Buffer(value));
                break;
            case ["transport", "tcp" or "udp" or "auto"]:
                Profile.Update(c => c with { Transport = Enum.Parse<TransportMode>(args[1], true) });
                break;
            case ["fec", "off" or "on" or "auto"]:
                Profile.Update(c => c with { Repair = Enum.Parse<RepairMode>(args[1], true) });
                break;
            case ["set", "name", var value]:
                Profile.Update(c => c with { Name = Relay.Config.Clean(value) });
                break;
            case ["set", "reconnect", var value]:
                Profile.Update(c => c with { AutoReconnect = Switch(value) });
                break;
            case ["set", "autoconnect", var value]:
                Profile.Update(c => c with { AutoStart = Switch(value) });
                break;
            case ["set", "ptt", var value]:
                Shortcuts.SetPushToTalk(Switch(value));
                break;
            case ["cable", "install"] when InstallCable != null:
                var setup = await InstallCable().ConfigureAwait(false);
                return new(setup.Status == CableStatus.Ready, setup.Status.ToString());
            default: return ServiceReply.Error("Unknown command or invalid arguments. Use help.");
        }
        return new(true, "OK");
    }
}
