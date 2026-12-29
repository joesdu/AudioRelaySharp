using AwAUI.UI;
using A = AwA.Arc.ArcIcons;

namespace Relay;

public sealed partial class Studio
{
    AudioScenario scenario;
    bool sceneHost, usbBusy;
    string usbResult = "";
    Link? scenePeer;

    void OpenScene(bool hosting, Link? peer = null)
    {
        scenePeer = peer;
        sceneHost = hosting;
        scenario = AudioScenario.Headset;
        popup = "scene";
        RefreshDevices();
    }

    Node Shortcuts()
    {
        bool playback = OperatingSystem.IsAndroid();
        return D("row wrap tools",
            B("快捷场景", A.Zap, () => OpenScene(!playback), "secondary grow"),
            B("麦克风", A.Mic, OpenVoice, "grow"));
    }

    Node SceneTabs(int current, Action<AudioScenario> select) =>
        Tabs(["只听声音", "只用麦克风", "耳机双向"], current, i => select((AudioScenario)i));

    Node ConnectScenes(Route route, bool send, bool receive)
    {
        int index = (route.Source, route.Sink) switch
        {
            ("off", "default") when receive => 0, ("mic", "off") when send => 1,
            ("mic", "default") when send && receive => 2, _ => -1
        };
        return SceneTabs(index, mode =>
        {
            var plan = AudioScenarios.Plan(mode, false, devices);
            if (!plan.Ready) { Toast(plan.Blocker!); return; }
            if (!send && plan.Source != "off" || !receive && plan.Sink != "off")
            {
                Toast("请先在电脑上应用相同场景，再刷新附近设备。");
                return;
            }
            connecting = plan.WithDevices(route);
        });
    }

    Node SceneSheet()
    {
        var peer = scenePeer;
        if (peer is { Connected: false }) return Sheet("快捷场景", T("连接已结束", "quiet"));
        var plan = AudioScenarios.Plan(scenario, sceneHost, devices);
        bool sideTone = scenario == AudioScenario.Headset;
        bool start = sceneHost && !Engine.Hosting;
        bool change = peer?.Route is { } route && (route.Source != plan.Source || route.Sink != plan.Sink);
        var apply = B(start ? "应用并开启共享" : change ? "应用并重新连接" : "应用场景", A.Check, () => Run(async () =>
        {
            await Engine.ApplySceneAsync(plan, peer);
            if (start) await Serve(true);
            popup = "";
            tab = 0;
            Toast(change && peer!.Incoming ? "已分配音频设备，未自动恢复时请在对方重新连接。" :
                !sceneHost && peer == null ? "已设置连接偏好，请选择要连接的电脑。" : "场景已应用");
        }), "main");
        apply.Disabled = !plan.Ready || loading;
        Node Flow(string title, string id, bool capture) => D("stack",
            D("row", I(capture ? A.ArrowUp : A.ArrowDown), T(title, "quiet")),
            T(DeviceName(id, capture), "strong"));
        bool missing = !plan.Ready && !loading;
        return Sheet(sideTone ? "耳机双向 · 防耳返" : "快捷场景",
            peer != null ? T(peer.Name, "strong") : OperatingSystem.IsAndroid() ? T("我连接其他设备", "quiet") :
                Tabs(["其他设备连接我", "我连接其他设备"], sceneHost ? 0 : 1, i => sceneHost = i == 0),
            SceneTabs((int)scenario, mode => scenario = mode),
            T(sideTone ? "耳机听电脑声音，手机麦克风单独送到会议或游戏。" :
                scenario == AudioScenario.Listen ? "把电脑正在播放的声音送到手机。" : "把手机变成电脑的麦克风。", "quiet"),
            plan.Ready ? D("detail",
                plan.Source != "off" ? Flow("发送给对方", plan.Source, true) : null,
                plan.Sink != "off" ? Flow("接收对方的音频到", plan.Sink, false) : null)
                : T(loading ? "正在读取设备…" : plan.Blocker!, "danger"),
            missing && host.Cable != null && sceneHost && plan.Sink == "off" ? CableAction() : null,
            missing && OperatingSystem.IsMacOS() && sceneHost ? MacHelp() : null,
            plan.Tip.Length > 0 ? T(plan.Tip, "quiet") : null,
            peer is { Incoming: true, Browser: false } &&
                (plan.Source != "off" && C.HostSource == "off" || plan.Sink != "off" && C.HostSink == "off")
                ? T("此操作也会打开共享端所需的音频方向。新设备仍需授权。", "tiny") : null,
            peer is { Browser: true } ? T("将更改共享端默认路由，请在网页上重新连接。", "tiny") :
                peer == null && C.Routes.Count != 0 ? T("已设置独立路由的设备，连接后可在设备卡片中单独应用。", "tiny") :
                change ? T("路由更改后，可能需要在两端重新确认配对。", "tiny") : null,
            sideTone && peer is { Incoming: false } ?
                peer.CanAskForRouting ? B("请电脑端检查防耳返", A.Laptop, () =>
                {
                    Engine.RequestRouting(peer);
                    popup = "";
                    Toast("已提醒电脑端，请在那里确认路由。");
                }, "secondary") : T("请在电脑端选择防耳返。", "quiet") : null,
            apply, B("刷新设备", A.RefreshCw, RefreshDevices, "ghost small"));
    }

    void Usb(string command)
    {
        if (host.Usb == null || usbBusy || Root?.Host?.Dispatcher is not { } dispatcher) return;
        usbBusy = true;
        usbResult = "";
        var connect = host.Usb;
        _ = Task.Run(async () =>
        {
            string message;
            try { message = await connect(command); }
            catch (Exception e) { message = e.Message; }
            dispatcher.Post(() =>
            {
                usbResult = message;
                usbBusy = false;
                Invalidate();
            });
        });
    }

    Node UsbTools()
    {
        var connect = B("开启 USB 转发", A.Link, () => Usb("on"), "main");
        var remove = B("移除转发", A.X, () => Usb("off"));
        connect.Disabled = remove.Disabled = usbBusy;
        return D("col", Line(), T("USB 直连 · ADB", "h3"),
            host.Usb == null ? D("col",
                T("电脑设置中开启 USB 转发和音频共享，再点下方按钮。", "quiet"),
                B("连接 USB 电脑", A.Link, () => Choose(Target.Parse("127.0.0.1")), "main")) :
                D("col", T("可选。电脑安装 adb，在手机上仅对信任的电脑允许 USB 调试。开启共享并转发后，手机使用 USB 直连。", "quiet"),
                    D("row wrap", connect, remove),
                    usbBusy ? T("正在连接…", "quiet") : usbResult.Length > 0 ? T(usbResult, "quiet") : null));
    }
}
