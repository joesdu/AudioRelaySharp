namespace Relay;

public enum AudioScenario { Listen, Microphone, Headset }
public enum RoutePlatform { Windows, Mac, Linux, Android }
public sealed record RoutingPlan(AudioScenario Scenario, bool Hosting, string Source, string Sink, string Tip, string? Blocker = null)
{
    public bool Ready => Blocker == null;
    public Route WithDevices(Route current) => current with { Source = Source, Sink = Sink };
}

// A scene describes the two ends of one cable. Never silently monitor an
// arbitrary input, change OS defaults, or grant a new pairing permission.
public static class AudioScenarios
{
    public static RoutePlatform Platform => OperatingSystem.IsAndroid() ? RoutePlatform.Android :
        OperatingSystem.IsWindows() ? RoutePlatform.Windows : OperatingSystem.IsMacOS() ? RoutePlatform.Mac : RoutePlatform.Linux;

    static bool Cable(Device d) => d.Name.Contains("CABLE", StringComparison.OrdinalIgnoreCase) ||
        d.Name.Contains("VB-Audio", StringComparison.OrdinalIgnoreCase) ||
        d.Name.Contains("BlackHole", StringComparison.OrdinalIgnoreCase) ||
        d.Name.Contains("AudioRelaySharp", StringComparison.OrdinalIgnoreCase);

    public static RoutingPlan Plan(AudioScenario scenario, bool hosting, IReadOnlyList<Device> devices, RoutePlatform? os = null)
    {
        if (!Enum.IsDefined(scenario)) throw new ArgumentOutOfRangeException(nameof(scenario));
        bool listen = scenario != AudioScenario.Microphone, speak = scenario != AudioScenario.Listen;
        string tip = "", source = "off", sink = "off";
        RoutingPlan Result(string? blocker = null) => new(scenario, hosting, source, sink, tip, blocker);
        if (!hosting)
        {
            if (speak) source = "mic";
            if (listen) sink = "default";
            tip = speak ? "在电脑上选择同一场景，再连接电脑并允许使用麦克风。" : "在电脑上开启共享，然后连接这台电脑。";
        }
        else
        {
            if (listen) source = "monitor";
            if (speak)
            {
                switch (os ?? Platform)
                {
                    case RoutePlatform.Windows:
                        var cable = CableRoute.Find16(devices) ?? devices.FirstOrDefault(CableRoute.IsStandard);
                        if (cable == null) return Result("请先安装 VB-CABLE，然后刷新设备。");
                        sink = cable.Id;
                        tip = "会议或游戏的麦克风选 CABLE Output。关闭 Windows 的「侦听此设备」和应用内麦克风监听。";
                        if (listen)
                        {
                            // Pin to a real render endpoint so a later change of
                            // Windows default device cannot feed the mic back.
                            var playback = devices.FirstOrDefault(d => d is { Capture: false, Primary: true } &&
                                d.Id.StartsWith("out:", StringComparison.Ordinal) && !Cable(d));
                            playback ??= devices.FirstOrDefault(d => !d.Capture && d.Id.StartsWith("out:", StringComparison.Ordinal) && !Cable(d));
                            if (playback == null) return Result("没有找到独立的扬声器或耳机，请先启用一个播放设备。");
                            source = "loop:" + playback.Id[4..];
                            if (!playback.Primary) tip = "请让游戏或会议使用下方选中的播放设备。" + tip;
                        }
                        break;
                    case RoutePlatform.Linux:
                        sink = "virtual";
                        tip = "连接后，在游戏或会议里选择 AudioRelaySharp 虚拟麦克风。关闭应用内的麦克风监听。";
                        break;
                    case RoutePlatform.Mac:
                        var blackHole = devices.FirstOrDefault(d => !d.Capture && d.Name.Contains("BlackHole 2ch", StringComparison.OrdinalIgnoreCase))
                            ?? devices.FirstOrDefault(d => !d.Capture && d.Name.Contains("BlackHole", StringComparison.OrdinalIgnoreCase));
                        if (blackHole == null) return Result("请先安装 BlackHole 2ch，然后刷新设备。");
                        sink = blackHole.Id;
                        tip = "在会议或游戏里选择 BlackHole 作为麦克风，系统输出保留扬声器或耳机。";
                        break;
                    default:
                        return Result("请在电脑上开启共享，再用手机连接电脑。");
                }
            }
        }
        if (source != "off" && !devices.Any(d => d.Capture && d.Id == source) ||
            sink != "off" && !devices.Any(d => !d.Capture && d.Id == sink))
            return Result("所需设备不可用，请刷新设备列表或手动选择路由。");
        return Result();
    }

    public static bool FeedbackRisk(Route route, IReadOnlyList<Device> devices)
    {
        if (!route.Send || !route.Receive) return false;
        if (route.Source == "virtual" && route.Sink == "virtual") return false;
        if (route.Source == "monitor" && route.Sink == "default") return true;
        var source = route.Source == "monitor" ? devices.FirstOrDefault(d => d.Primary && d.Capture) :
            devices.FirstOrDefault(d => d.Capture && d.Id == route.Source);
        var sink = route.Sink == "default" ? devices.FirstOrDefault(d => d.Primary && !d.Capture) :
            devices.FirstOrDefault(d => !d.Capture && d.Id == route.Sink);
        if (source == null || sink == null) return false;
        return source.Id.StartsWith("loop:", StringComparison.Ordinal) && sink.Id == "out:" + source.Id[5..] ||
            Cable(source) && Cable(sink);
    }

    public static Config Apply(Config config, RoutingPlan plan, string? identity = null)
    {
        if (!plan.Ready) throw new InvalidOperationException(plan.Blocker);
        if (identity != null)
        {
            if (!Config.Fingerprint(identity)) throw new ArgumentException(nameof(identity));
            var route = plan.WithDevices(config.Preferred(identity, plan.Hosting));
            return config with
            {
                // An explicit per-peer scene may need to open a previously
                // disabled direction. Other devices retain their own routes.
                HostSource = plan.Hosting && config.HostSource == "off" ? plan.Source : config.HostSource,
                HostSink = plan.Hosting && config.HostSink == "off" ? plan.Sink : config.HostSink,
                PendingCable16 = config.PendingCable16 && !(plan.Hosting && plan.Sink != "off"),
                Routes = new(config.Routes) { [identity] = route }
            };
        }
        return plan.Hosting
            ? config with { HostSource = plan.Source, HostSink = plan.Sink, PendingCable16 = false }
            : config with { ClientSource = plan.Source, ClientSink = plan.Sink };
    }
}
