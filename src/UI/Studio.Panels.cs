using QRCoder;
using WowUI.Core;

namespace Relay;

public sealed partial class Studio
{
    private StudioNode Metric<T>(Func<T> read, Func<T, string> format, string cls = "strong")
    {
        var lastRaw = read();
        var lastText = format(lastRaw);
        return new StudioNode
        {
            Tag = ElementTag.Text,
            Class = cls,
            Text = lastText,
            MetricReader = () =>
            {
                var nextRaw = read();
                if (!EqualityComparer<T>.Default.Equals(lastRaw, nextRaw))
                {
                    lastRaw = nextRaw;
                    lastText = format(nextRaw);
                }
                return lastText;
            }
        };
    }

    private StudioNode Session(Link link)
    {
        var m = link.Stats;
        var r = link.Route;
        var card = D("card session",
            D("split",
                D("row grow",
                    D("iconbox", I(link.Browser ? StudioIcons.Globe : StudioIcons.Smartphone)),
                    D("stack grow", T(link.Name, "h3"), T(L(link.Phase) + " · " + link.Key, "quiet"))),
                D("row",
                    link.Connected ? B("", StudioIcons.ChartLine, () =>
                    {
                        editing = link;
                        ResetChart(link.Stats);
                        popup = "stats";
                    }, "square") : null,
                    link.Connected && !link.Browser ? B("", StudioIcons.SlidersHorizontal, () =>
                    {
                        editing = link;
                        custom = C.Preferred(link.Identity, link.Incoming);
                        popup = "route";
                    }, "square") : null,
                    B("断开", null, link.Disconnect, "small"))));
        card.Key = link.Key;
        if (!link.Connected || r == null)
        {
            if (link.PairingCode.Length > 0 && link.Phase == "等待确认")
                card.Add(D("blank", T(link.PairingCode, "code"), T("请在另一台设备上核对配对码", "quiet")));
            if (link.Error.Length != 0) card.Add(T(link.Error, "danger"));
            return card;
        }
        card.Add(D("split wrap",
            T(link.Browser ? "浏览器发起连接，由网页选择音质。" : link.Incoming ? "音质由对方选择" : "音质由本机选择", "quiet"),
            !link.Browser && C.Routes.ContainsKey(link.Identity) ? T("独立路由", "bright") : null));
        if (r.Receive && m.RemoteGain != 100)
            card.Add(Metric(() => m.RemoteGain,
                v => (C.English ? "Remote level · " : "远端音量 · ") + v + "%", "quiet"));
        if (r.Send) card.Add(Mix(true, r.Source, m));
        if (r.Receive) card.Add(Mix(false, r.Sink, m));
        StudioNode Stat(string title, StudioNode value) => D("stack", T(title, "tiny"), value);
        card.Add(D("split wrap",
            Stat("传输格式", T($"{r.Codec.Label()} · {r.Codec.PacketMs()} ms", "strong")),
            Stat("控制往返", Metric(() => m.Rtt, static v => v + " ms")),
            Stat("收发合计", Metric(() => m.Bitrate, static v => v + " kbps")),
            r.Receive ? Stat("排队", Metric(() => m.Queue.QueuedMs, static v => v + " ms")) : null,
            r.Receive ? Stat("缺帧 / 迟到", Metric(() => (m.Queue.Missing, m.Queue.Late), static v => $"{v.Missing} / {v.Late}")) : null,
            Stat("音频包 ↑ / ↓", Metric(() => (m.Sent, m.Received), static v => $"{v.Sent} / {v.Received}"))));
        return card;
    }

    private StudioNode Mix(bool send, string id, Meter m)
    {
        bool muted = send ? m.MuteInput : m.Mute;
        int volume = send ? m.SendVolume : m.Volume;

        return D("col",
            D("split",
                D("row grow", I(send ? StudioIcons.ArrowUp : StudioIcons.ArrowDown),
                    T(L(send ? "发送 · " : "接收 · ") + L(DeviceName(id, send)), "grow"),
                    T(volume + "%", "quiet")),
                B(muted ? "恢复" : "静音", muted ? StudioIcons.BellOff : StudioIcons.Volume2,
                    () => { if (send) m.MuteInput = !m.MuteInput; else m.Mute = !m.Mute; },
                    muted ? "small stop" : "small")),
            StudioControls.Slider(0, 150, volume, v =>
            {
                if (send) m.SendVolume = (int)v;
                else m.Volume = (int)v;
                Invalidate();
            }),
            motion.Canvas("meter", (w, h) =>
                StudioArt.DrawMeter(w, h, m.HasAudio ? (send ? m.Input : m.Output) : 0f, motion.Theme, motion.Dark)));
    }

    private string DeviceName(string id, bool input) => id == "off" ? "关闭" :
        devices.FirstOrDefault(x => x.Id == id && x.Capture == input)?.Name ?? "设备不可用";

    private StudioNode DeviceField(string fieldKey, string label, bool input, string id, Action<string> change, string? reason = null)
    {
        Device[] all = [new("off", "关闭", input), ..devices.Where(x => x.Capture == input)];
        int selectedIndex = Array.FindIndex(all, d => d.Id == id);
        if (selectedIndex < 0)
        {
            selectedIndex = all.Length;
            all = [..all, new(id, loading ? "正在读取设备…" : "设备不可用，请重新选择", input)];
        }
        bool isOpen = string.Equals(_openSelectKey, fieldKey, StringComparison.Ordinal);
        return D("stack",
            T(label, "quiet"),
            StudioControls.Select(
                fieldKey,
                all.Select(d => L(d.Name)).ToArray(),
                selectedIndex,
                isOpen,
                reason != null,
                () =>
                {
                    _openSelectKey = isOpen ? null : fieldKey;
                    Invalidate();
                },
                i =>
                {
                    _openSelectKey = null;
                    if (reason == null && i >= 0 && i < all.Length && all[i].Id != id) Do(() => change(all[i].Id));
                    else Invalidate();
                }),
            reason == null ? null : T(reason, "tiny"));
    }

    private void Routing(StudioNode body)
    {
        body.Add(D("split", T("音频路由", "h1"), B("刷新设备", StudioIcons.RefreshCw, RefreshDevices)));
        var config = C;
        var local = D("card",
            D("row", D("iconbox", I(StudioIcons.Upload)), T("其他设备连接我", "h2")),
            DeviceField("host-source", "发送给对方", true, config.HostSource, id => Update(c => c with { HostSource = id }),
                OperatingSystem.IsAndroid() && Engine.Hosting ? "请先停止共享，再切换录音设备" : null),
            DeviceField("host-sink", "接收对方的音频到", false, config.HostSink, id => Update(c => c with { HostSink = id, PendingCable16 = false })),
            host.Cable != null ? CableAction() : null,
            T("开启共享后生效。关闭一个方向会拒绝该方向的新请求。", "quiet"));
        var remote = D("card",
            D("row", D("iconbox", I(StudioIcons.Download)), T("我连接其他设备", "h2")),
            DeviceField("client-source", "发送给对方", true, config.ClientSource, id => Update(c => c with { ClientSource = id })),
            DeviceField("client-sink", "接收对方的音频到", false, config.ClientSink, id => Update(c => c with { ClientSink = id })),
            T("用作手机麦克风时，选择默认麦克风并在电脑上开启接收。", "quiet"));
        body.Add(D(mobile ? "col" : "columns", local, remote));
        body.Add(D("card",
            D("row", I(StudioIcons.Layers), T("每台设备独立路由", "h2")),
            T("已连接的设备可以单独设定输入、输出和编码。更改设备与编码后请重新连接。", "quiet"),
            OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid()
                ? T("选择独立虚拟设备后，请在系统设置中把指定应用的输出或输入切到对应的 AudioRelaySharp 设备。", "quiet") : null,
            OperatingSystem.IsMacOS() ? MacHelp() : null,
            config.Routes.Count > 0 ? B("清除独立路由", StudioIcons.RotateCcw, Engine.ClearRoutes) : null));
        foreach (var l in Engine.Links) body.Add(Session(l));
    }

    private StudioNode Toggle(string label, string detail, bool on, Action<bool> set, string? reason = null)
    {
        var button = StudioNode.Button(
            "toggle" + (on ? " checked" : "") + (reason != null ? " dim" : ""),
            reason == null ? () => Do(() => set(!on)) : null,
            D("stack grow", T(label, "h3"), T(reason ?? detail, "quiet")),
            D("track", D("knob")));
        button.AriaLabel = L(label);
        button.AriaChecked = on;
        button.Disabled = reason != null;
        return button;
    }

    private void Settings(StudioNode body)
    {
        var language = Tabs(["简体中文", "English"], C.English ? 1 : 0, i => Update(c => c with { English = i == 1 }));
        if (!ShortSettings)
            body.Add(D("split", T("设置", "h1"), D("languages", language)));
        var themes = new ThemePicker(L, motion);
        var gallery = themes.Gallery(PaletteColumns,
            key => Update(c => c with { Theme = key }), SetDark);
        body.Add(D(ShortSettings ? "card appearance low" : "card appearance", gallery));
        if (updates != null) body.Add(updates.Card(themes, mobile));

        void Save()
        {
            if (string.IsNullOrWhiteSpace(draftName)) { Toast("请填写设备名称"); return; }
            Update(c => c with { Name = Config.Clean(draftName) });
            Toast("设备名称已保存");
        }

        var identity = D("card",
            T("本机设备", "h2"),
            D("row", Edit("name", draftName, "设备名称", v => draftName = v, Save), B("保存", StudioIcons.Check, Save, "main")),
            D("split", D("stack grow", T("连接地址", "quiet"), T(LocalAddress, "strong")), B("复制", StudioIcons.Copy, () => Copy(LocalAddress), "small")),
            ips.Length > 1 ? B("切换网络接口", StudioIcons.ArrowDownUp, () => ipIndex = (ipIndex + 1) % ips.Length) : null,
            D("row", I(StudioIcons.Fingerprint), T(L("证书指纹  ") + Prefs.Id[..16], "quiet")),
            Line(),
            OperatingSystem.IsMacOS() ? MacHelp() : B("USB 共享网络指南", StudioIcons.Link, () => popup = "usb"),
            host.Web != null ? B("浏览器连接", StudioIcons.Globe, () => popup = "web") : null);

        var options = D("card",
            T("连接与偏好", "h2"),
            ShortSettings ? language : null,
            Toggle("自动重连", "网络短暂中断时自动重试", C.AutoReconnect, v => Update(c => c with { AutoReconnect = v })),
            !OperatingSystem.IsAndroid() ? Toggle("启动时连接", "启动应用后连接已保存的设备", C.AutoStart, v => Update(c => c with { AutoStart = v })) : null,
            Toggle("减少动态效果", "关闭装饰动画，降低波形刷新频率", C.ReduceMotion, v => { Update(c => c with { ReduceMotion = v }); SetTheme(); }),
            host.TrayAvailable ? Toggle("关闭到托盘", "关闭窗口后继续传输音频", C.Tray, v => Update(c => c with { Tray = v })) : null,
            Line(),
            D("split wrap",
                T(C.English ? $"{C.Saved.Length} saved · {C.Trusted.Length} permissions" : $"已记住 {C.Saved.Length} 台主机 · {C.Trusted.Length} 条授权", "quiet"),
                B("清除配对和历史记录", StudioIcons.Trash2, () => popup = "forget", "small")));

        body.Add(D(mobile ? "col" : "columns preferences", identity, options));

        if (OperatingSystem.IsAndroid())
        {
            var state = TransferContext.For(C, Engine.Hosting, Engine.Links);
            var playback = state.CanReceive ? null : "选择接收设备后可用";
            body.Add(D("card",
                T("音频设备偏好", "h2"),
                Toggle("低延迟播放", "使用低延迟路径。若声音断续，可关闭并重新连接", C.LowLatency, v => Update(c => c with { LowLatency = v }), playback),
                Toggle("请求音频焦点", "其他播放器或来电打断时降低音量或暂停播放", C.AudioFocus, v => Update(c => c with { AudioFocus = v }), playback),
                Toggle("语音处理", "在设备支持时启用麦克风回声消除和降噪", C.VoiceProcessing, v => Update(c => c with { VoiceProcessing = v }), state.UsesMic ? null : "选择麦克风作为发送源后可用"),
                T("设备偏好在下次打开音频设备时生效。", "quiet")));
        }

        body.Add(D("split wrap runtime",
            D("row", I(StudioIcons.Laptop), T("窗口后端", "quiet"), T(Platform.PlatformName, "strong")),
            D("row", T("渲染器", "quiet"), T(Platform.RendererName, "strong"))));
        body.Add(D("split wrap",
            T($"AudioRelaySharp   /   {typeof(Studio).Assembly.GetName().Version?.ToString(3)}   ·   MITNC-1.0", "quiet"),
            T($"WowUI  ·  Lucide  ·  {RuntimeLabel}", "tiny")));
    }

    public const string RuntimeLabel = ".NET 11";

    private void Copy(string text) => Run(async () =>
        Toast(await Platform.Clipboard.SetTextAsync(text) ? "已复制到剪贴板" : "剪贴板不可用"));

    private StudioNode Overlay(StudioNode sheet)
    {
        var cls = CustomTitleBar ? (mobile ? "overlay overlay-extended-mobile" : "overlay overlay-extended") : "overlay";
        var overlay = D(cls, sheet);
        overlay.StopPointerBubble = true;
        return overlay;
    }

    private StudioNode Sheet(string title, params StudioNode?[] content)
    {
        bool back = popup == "buffer" || (popup is "quality" or "modes" && pickerParent.Length > 0);
        var dismiss = B("", back ? StudioIcons.ArrowLeft : StudioIcons.X, CloseSheet, "square ghost");
        dismiss.AriaLabel = L(back ? "返回" : "关闭窗口");
        var items = D("sheetbody");
        if (Environment.TickCount64 < expires && popup is not ("quality" or "modes" or "buffer"))
            items.Add(T(notice, "quiet"));
        foreach (var node in content)
        {
            if (node != null) items.Add(node);
        }
        var header = D("split sheetbody-item", T(title, "h2 grow"), dismiss);
        var sheet = D("sheet dialog", header, items);
        sheet.Role = SemanticsRole.Dialog;
        sheet.AriaLabel = L(title);
        sheet.Key = "sheet-" + popup;
        return Overlay(sheet);
    }

    private StudioNode Pair(Request r) => Overlay(D("sheet",
        D("row", I(StudioIcons.ShieldCheck), T("确认连接", "h2")),
        T(r.Name, "h1"),
        T(r.Address + " · " + L(r.Description), "quiet"),
        D("blank", T(r.Code, "code")),
        T("请核对两台设备上的数字，只有完全一致且信任对方时才允许连接。", "quiet"),
        D("split",
            B("拒绝", StudioIcons.X, () => r.Answer(false)),
            B("确认一致", StudioIcons.Check, () => r.Answer(true), "main"))));

    private StudioNode StatsSheet()
    {
        var link = editing!;
        if (!link.Connected) return Sheet("传输详情", T("连接已结束", "quiet"));
        var m = link.Stats;
        if (m != chartMeter) ResetChart(m);
        bool web = link.Browser;
        bool receiving = link.Route?.Receive == true;
        var chart = motion.Canvas("chart", (w, h) =>
        {
            float shift = motion.Reduced ? 1f : Math.Clamp((Environment.TickCount64 - chartSampleAt) / (float)ChartPeriod, 0f, 1f);
            return StudioArt.DrawChart(w, h, receiving ? queueHistory : null, rttHistory, chartLimit, shift, motion.Theme, motion.Dark);
        });
        StudioNode Detail(string title, StudioNode value) => D("split", T(title, "quiet"), value);
        StudioNode PlaybackDetails()
        {
            var q = m.Queue;
            return D("detail",
                Detail("网络抖动", Metric(() => Math.Round(q.JitterMs, 2), static v => $"{v:F2} ms")),
                Detail("请求缓冲", Metric(() => m.BufferMs, v => v == 0 ? L("自动") : v + " ms")),
                Detail("目标缓冲 / 峰值", Metric(() => (q.TargetMs, q.PeakQueueMs), static v => $"{v.TargetMs} / {v.PeakQueueMs} ms")),
                Detail("缓冲依据", Metric(() => q.Constraint, v => L(v switch
                {
                    BufferConstraint.Adaptive => "自动调整",
                    BufferConstraint.Device => "设备回调",
                    BufferConstraint.Speech => "语音帧",
                    BufferConstraint.Burst => "成批到达",
                    _ => "按设置"
                }))),
                Detail("播放回调", Metric(() => m.Playback.Quantum / Audio.Channels, v => v == 0 ? "—" : v + L(" 帧"))),
                Detail("缺帧 / 迟到 / 丢弃", Metric(() => (q.Missing, q.Late, q.Skipped), static v => $"{v.Missing} / {v.Late} / {v.Skipped}")),
                Detail("重新缓冲", Metric(() => q.Starvations, static v => v.ToString())),
                Detail("时钟补偿", Metric(() => Math.Round(m.Drift.Ppm), static v => $"{v:F0} ppm")),
                OperatingSystem.IsAndroid() ? Detail("播放设备欠载", Metric(() => m.Playback.HardwareUnderruns, static v => v.ToString())) : null);
        }
        return Sheet("传输详情",
            T(link.Name, "h3"),
            D("split",
                Metric(() => m.Rtt, v => L("往返 ") + v + " ms", "comparison"),
                receiving ? Metric(() => m.Queue.QueuedMs, v => L("排队 ") + v + " ms", "bright") : null,
                Metric(() => chartLimit, static v => v + " ms", "tiny")),
            chart,
            T("曲线展示最近约 19 秒。往返时间不包含设备和音频缓冲延迟。", "quiet"),
            Detail("编解码器", Metric(() => m.CodecBackend, static v => v.Length == 0 ? "—" : v)),
            receiving ? PlaybackDetails() : null,
            Detail("设备跳帧 / 传输错误", Metric(() => (m.DeviceSkips, m.Errors), static v => $"{v.DeviceSkips} / {v.Errors}")),
            !web && link.Route?.Send == true ? D("col",
                D("split", T("远端播放音量", "strong"), T(m.PeerGain + "%", "bright")),
                StudioControls.Slider(0, 100, m.PeerGain, v => { m.PeerGain = (int)v; Invalidate(); }),
                T("仅调节对方设备上这一路的音量，不修改系统音量。", "quiet")) : null);
    }

    private StudioNode ConnectSheet()
    {
        var t = selected!;
        var r = connecting!;
        var peer = Engine.Radar?.Devices.FirstOrDefault(n => n.Device.Key == t.Key &&
            (t.Id.Length == 0 || n.Device.Id == t.Id));
        bool canSend = peer?.Receives != false, canReceive = peer?.Sends != false;
        var active = r with { Source = canSend ? r.Source : "off", Sink = canReceive ? r.Sink : "off" };
        var start = B("开始连接", StudioIcons.Link, () => Run(async () =>
        {
            if (!active.Send && !active.Receive) return;
            if (host.Prepare != null) await host.Prepare(active.Source);
            var defaults = C.Defaults(false);
            Engine.Connect(t, active == defaults && !C.Routes.ContainsKey(t.Id) ? null : active);
            popup = ""; address = ""; tab = 0; connectionView++;
        }), "main");
        start.Disabled = !active.Send && !active.Receive;
        return Sheet(L("连接 ") + t.Name,
            T(t.Key, "quiet"),
            DeviceField("connect-source", "发送给对方", true, r.Source, id => connecting = r with { Source = id },
                canSend ? null : "对方未开启接收。"),
            DeviceField("connect-sink", "接收音频到", false, r.Sink, id => connecting = r with { Sink = id },
                canReceive ? null : "对方未开启发送。"),
            QualityField(r.Codec, start.Disabled ? "请选择至少一个音频方向" : null),
            BufferField(new(r.BufferMs, r.CustomBuffer), active.Receive ? null : "仅在本机接收音频时生效。"),
            T("本机发起连接，音质用于双向传输。这里的更改将保存为独立路由。", "quiet"),
            T("首次连接需要双方确认。开启双向传输时建议使用耳机，防止回声。", "quiet"),
            start);
    }

    private StudioNode RouteSheet()
    {
        var link = editing!;
        if (!link.Connected) return Sheet(link.Name, T("连接已结束", "quiet"));
        var r = custom!;
        bool canSend = link.RemoteReceives && (!link.Incoming || C.HostSource != "off");
        bool canReceive = link.RemoteSends && (!link.Incoming || C.HostSink != "off");
        string? sourceReason = !canSend ? "此连接未开放发送方向。"
            : link.Incoming && OperatingSystem.IsAndroid() ? "Android 共享录音源须与当前授权一致" : null;
        var save = B("保存独立路由", StudioIcons.Check, () =>
        {
            if (!link.Connected) return;
            var route = link.Incoming ? r with { Codec = link.Route!.Codec } : r;
            Engine.SetRoute(link.Identity, route);
            popup = "";
            Toast("缓冲已保存，设备和音质在重连后生效。");
        }, "main");
        save.Disabled = !(canSend && r.Send || canReceive && r.Receive);
        return Sheet(link.Name,
            DeviceField("route-source", "发送给对方", true, r.Source, id => custom = r with { Source = id }, sourceReason),
            DeviceField("route-sink", "接收音频到", false, r.Sink, id => custom = r with { Sink = id },
                canReceive ? null : "此连接未开放接收方向。"),
            QualityField(link.Incoming ? link.Route!.Codec : r.Codec,
                link.Incoming ? "编码由发起连接的一端决定。" : null),
            BufferField(new(r.BufferMs, r.CustomBuffer),
                canReceive && r.Receive ? null : "仅在本机接收音频时生效。"),
            T(save.Disabled ? "请保留至少一个方向" : "此设备优先使用独立设置。缓冲立即应用，设备和音质在重连后生效。", "quiet"),
            save,
            C.Routes.ContainsKey(link.Identity) ? B("恢复默认路由", StudioIcons.RotateCcw, () =>
            {
                Engine.SetRoute(link.Identity, null);
                popup = "";
                Toast("已恢复默认路由，设备和音质在重连后生效。");
            }) : null);
    }

    private StudioNode WebSheet()
    {
        var url = host.WebUrl?.Invoke() ?? $"https://{Ip}:{Config.WebPort}/";
        return Sheet("浏览器连接",
            T("无需安装客户端，同一网络的设备可以通过浏览器收听或发送麦克风。", "quiet"),
            C.Web && Engine.Hosting ? Qr(url) : null,
            C.Web && Engine.Hosting ? D("row", T(url, "grow"), B("", StudioIcons.Copy, () => Copy(url), "square")) : null,
            C.Web && Engine.Hosting ? T("本机使用自签名证书。请先在浏览器核对证书 SHA-256 指纹，再确认配对。", "quiet") : null,
            C.Web && Engine.Hosting ? T(string.Join(" ", Prefs.Id.Chunk(8).Select(x => new string(x))), "tiny") : null,
            ips.Length > 1 ? B("切换网络接口", StudioIcons.ArrowDownUp, () => ipIndex = (ipIndex + 1) % ips.Length) : null,
            B(C.Web ? "关闭浏览器访问" : "开启共享与浏览器访问", StudioIcons.Globe, () => Run(async () =>
            {
                bool enable = !C.Web;
                if (enable && !Engine.Hosting) await Serve(true);
                if (enable && !Engine.Hosting) return;
                await host.Web!(enable);
                Update(c => c with { Web = enable });
            }), C.Web ? "stop" : "main"));
    }

    private string? qrUrl;
    private System.Collections.BitArray[]? qrMatrix;

    private StudioNode Qr(string url)
    {
        if (qrMatrix == null || url != qrUrl)
        {
            using var code = QRCodeGenerator.GenerateQrCode(url, QRCodeGenerator.ECCLevel.M);
            qrMatrix = code.ModuleMatrix.Select(row => (System.Collections.BitArray)row.Clone()).ToArray();
            qrUrl = url;
        }
        var captured = qrMatrix;
        return StudioNode.Surface("qr", (w, h) => StudioArt.DrawQr(w, h, captured));
    }

    private StudioNode MacHelp() => B("Mac 音频与权限", StudioIcons.ShieldCheck, () => popup = "mac");

    private StudioNode MacSheet() => Sheet("Mac 音频与权限",
        T("系统播放声音", "h3"),
        T("首次共享时允许系统音频录制。若连接后没有声音，请在「系统设置 → 隐私与安全性」检查录制权限，重新打开应用。", "quiet"),
        T("附近设备", "h3"),
        T("允许本地网络访问以发现和连接设备。发送本机麦克风时才需要麦克风权限。", "quiet"),
        T("使用虚拟麦克风", "h3"),
        T("共享系统声音无需驱动。如需把手机用作会议麦克风，可自行安装 BlackHole 2ch，在这里把接收设备和会议应用的麦克风都选为 BlackHole 2ch。", "quiet"),
        B("BlackHole 2ch", StudioIcons.ExternalLink, () => Run(async () =>
            await Platform.LaunchUriAsync(new Uri("https://github.com/ExistentialAudio/BlackHole")))));

    private StudioNode UsbSheet() => Sheet("通过 USB 连接",
        T("1   使用数据线连接手机和电脑。"),
        T("2   在 Android 网络设置中开启 USB 网络共享，等待电脑获得 IP 地址。"),
        T("3   在发送端开启共享，另一端刷新附近设备，或输入 USB 网卡的 IPv4 地址。"),
        T("音频通过 USB 网络传输，不需要 USB 调试。开启共享可能同时使用移动数据。", "quiet"));

    private StudioNode ForgetSheet() => Sheet("清除全部配对？",
        T("会断开当前连接，并删除已保存的设备、授权和独立路由。"),
        B("清除并断开", StudioIcons.Trash2, () =>
        {
            Engine.ForgetAll();
            popup = "";
        }, "stop"));
}
