using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace Relay;

// App-specific capabilities stay in the platform heads. The view never owns an audio device.
public sealed class StudioHost(RelayEngine engine)
{
    public RelayEngine Engine => engine;
    public Func<bool, Task>? Web { get; init; }
    public Func<string, Task>? Prepare { get; init; }
    public ICableSetup? Cable { get; init; }
    public Action<Studio>? MountStudio { get; init; }
    public Action<StudioNode>? BindCaption { get; set; }
    public bool MinimizeToBackground { get; set; }
    public Action<bool>? ApplyDarkMode { get; init; }
    public Action? StopService { get; init; }
    public Func<string>? WebUrl { get; init; }
    public bool TrayAvailable { get; set; }
    public IStudioPlatformServices PlatformServices { get; set; } = NullStudioPlatformServices.Instance;
    public Func<FontRegistration?>? CustomFontProvider { get; init; }
}

public sealed partial class Studio : WowComponent
{
    private readonly StudioHost host;
    private readonly StudioMotion motion = new();
    private readonly StudioControls.TextBoxStore textBoxes = new();
    private readonly List<Action> refreshMetrics = [];
    private readonly float[] queueHistory = new float[96], rttHistory = new float[96];

    private IStudioPlatformServices Platform => host.PlatformServices;
    private RelayEngine Engine => host.Engine;
    private Profile Prefs => Engine.Profile;
    private Config C => Prefs.Read;

    private StudioReconciler? _reconciler;
    private NodeArena? _arena;
    private NodeId _rootContainer = NodeId.None;
    private IDisposable? _windowStateSub;
    private UpdatePanel? updates;
    private Timer? timer;
    private int pending, tab, tick, bufferDraft, connectionView;
    private int _redrawQueued;
    private bool _disposed;
    private Meter? chartMeter;
    private float chartLimit = 20f;
    private long chartSampleAt;
    private const int ChartPeriod = 200;
    private int lastFingerprint;
    private long lastFullUpdate, lastMetric;
    private bool mobile, loading, refreshAgain;
    private string address = "", draftName = "", currentPopup = "", notice = "";
    private string? _openSelectKey;
    private string[] ips = [];
    private long expires, scanUntil;
    private const int ScanDuration = 900;
    private IReadOnlyList<Device> devices = [];
    private Link? editing;
    private Target? selected;
    private Route? custom, connecting;
    private int? volumeDraft;
    private long volumeChanged;
    private int ipIndex;

    public Studio(StudioHost host)
    {
        this.host = host;
    }

    public static FontRegistration CreateFallbackFontRegistration() => FontRegistration.FromStream(
        familyAlias: "RelayChinese",
        streamFactory: static () => typeof(Studio).Assembly.GetManifestResourceStream("Relay.Chinese.otf"),
        lazyLoad: false,
        scriptCoverage: FontScriptCoverage.Cjk | FontScriptCoverage.Latin,
        deduplicationId: "Relay.Chinese.otf");

    public static FontRegistryOptions CreateFontOptions() => new()
    {
        LazyLoadCjkFonts = true,
        LazyLoadEmojiFonts = true,
        IncludeSystemDefaultFonts = true,
        DefaultFallbackChain = OperatingSystem.IsWindows()
            ? [
                FontRegistryOptions.DefaultSansFamily,
                FontRegistryOptions.DefaultCjkFamily,
                "RelayChinese",
                FontRegistryOptions.DefaultMonoFamily,
                FontRegistryOptions.DefaultEmojiFamily
            ]
            : [
                FontRegistryOptions.DefaultSansFamily,
                "RelayChinese",
                FontRegistryOptions.DefaultCjkFamily,
                FontRegistryOptions.DefaultMonoFamily,
                FontRegistryOptions.DefaultEmojiFamily
            ],
        CustomFonts = [CreateFallbackFontRegistration()]
    };

    private string popup
    {
        get => currentPopup;
        set
        {
            if (currentPopup == value) return;
            _openSelectKey = null;
            if (currentPopup == "stats") chartMeter = null;
            currentPopup = value;
        }
    }

    private string Ip => ips.ElementAtOrDefault(ipIndex) ?? ips.FirstOrDefault() ?? "127.0.0.1";
    private string LocalAddress => C.Port == Config.DefaultPort ? Ip : Ip + ":" + C.Port;

    /// <summary>Opens a specific tab programmatically (used by visual snapshot tests and deep links).</summary>
    public void SelectTab(int value)
    {
        tab = Math.Clamp(value, 0, 2);
        _openSelectKey = null;
        RefreshDevices();
        InvalidateNow();
    }

    /// <summary>Updates theme color key programmatically (used by visual snapshot tests).</summary>
    public void SetThemeKey(string key)
    {
        Prefs.Update(c => c with { Theme = StudioTheme.Find(key).Key });
        InvalidateNow();
    }

    /// <summary>Updates dark/light mode programmatically (used by visual snapshot tests).</summary>
    public void SetDarkMode(bool dark)
    {
        SetDark(dark);
        InvalidateNow();
    }

    /// <summary>Opens or closes an overlay sheet programmatically (used by visual snapshot tests).</summary>
    public void OpenSheet(string name)
    {
        if (name is "quality" or "modes") pickerParent = "";
        popup = name;
        InvalidateNow();
    }

    /// <summary>Forces an immediate synchronous reconciliation and canvas repaint pass.</summary>
    public void InvalidateNow()
    {
        if (_disposed || _reconciler == null || _arena == null) return;
        CommitTree();
    }

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        _arena = ctx.Arena;
        _rootContainer = ctx.CreateElement(ElementTag.Div, "AudioRelaySharpRoot");
        var rootStyle = new StyleDeclaration
        {
            WidthLength = CssLength.Percent(100),
            HeightLength = CssLength.Percent(100),
            IsFlexRow = false
        };
        StyleResolver.SetInlineStyle(_arena, _rootContainer, rootStyle);
        StyleResolver.AddGlobalStyleSheet(_arena, StudioStyle.Sheet);

        _reconciler = new StudioReconciler(_arena, _rootContainer);
        disposables.Add(new StudioCallbackDisposable(OnUnmount));

        draftName = C.Name;
        host.MountStudio?.Invoke(this);
        SetTheme();
        motion.Mount(Platform, _reconciler);
        Platform.FrameCompleted += OnFrameCompleted;
        if (Platform.HasBackButton) Platform.BackRequested += Back;
        _windowStateSub = Platform.SubscribeWindowState(WindowChanged);
        if (CustomTitleBar) AttachTitleBar();

        CommitTree();
        RefreshDevices();

        updates = new UpdatePanel(
            C.Updates,
            value => Prefs.Update(c => c with { Updates = value }),
            L,
            Invalidate,
            Platform);

        timer = new Timer(_ =>
        {
            if (_disposed || Interlocked.Exchange(ref pending, 1) != 0) return;
            Platform.Post(() =>
            {
                Interlocked.Exchange(ref pending, 0);
                if (_disposed || _reconciler == null) return;
                var now = Environment.TickCount64;
                if (volumeDraft != null && now - volumeChanged > 350) FlushVolume();
                if (!motion.Visible) return;
                bool finishedScan = scanUntil != 0 && now >= scanUntil;
                if (finishedScan) scanUntil = 0;
                motion.SlowTick();
                if (++tick % 60 == 0) RefreshIps();

                var links = Engine.Links;
                var request = Engine.Requests.FirstOrDefault();
                if (links.Length == 0 && request == null) updates?.Tick();
                bool stats = popup == "stats" && request == null && editing?.Connected == true;
                bool sampled = stats && now - chartSampleAt >= ChartPeriod;
                if (sampled)
                {
                    var m = editing!.Stats;
                    if (m != chartMeter) ResetChart(m);
                    if (editing.Route?.Receive == true) Sample(queueHistory, m.Queue.QueuedMs);
                    Sample(rttHistory, m.Rtt);
                    float max = Math.Max(queueHistory.Max(), rttHistory.Max());
                    chartLimit = Math.Max(20f, MathF.Ceiling(max / 10f) * 10f);
                    chartSampleAt = now;
                }

                var fingerprint = HashCode.Combine(request, Engine.Status, Engine.Hosting, C, NarrowLayout,
                    now < expires, LocalAddress, Engine.Paused);
                fingerprint = HashCode.Combine(fingerprint, _openSelectKey, Platform.ViewportWidth, Platform.ViewportHeight);
                if (tab == 2) fingerprint = HashCode.Combine(fingerprint, PaletteColumns, ShortSettings);
                foreach (var item in Engine.Radar?.Devices ?? [])
                    fingerprint = HashCode.Combine(fingerprint, item.Device, item.Sends, item.Receives);
                foreach (var l in links)
                {
                    var m = l.Stats;
                    fingerprint = HashCode.Combine(fingerprint, l, l.Connected, l.Name, l.Phase, l.PairingCode, l.Error);
                    fingerprint = HashCode.Combine(fingerprint, l.Route, m, m.RemoteGain != 100);
                }
                if (finishedScan || fingerprint != lastFingerprint || now - lastFullUpdate >= 30000)
                {
                    lastFingerprint = fingerprint;
                    lastFullUpdate = now;
                    CommitTree();
                }
                else if (sampled || (popup.Length == 0 && request == null && now - lastMetric >= 300))
                {
                    lastMetric = now;
                    foreach (var refresh in refreshMetrics) refresh();
                    _reconciler.RefreshMetrics();
                }
            });
        }, null, 60, 100);

        return _rootContainer;
    }

    private void OnFrameCompleted()
    {
        if (_disposed || _reconciler == null) return;
        _reconciler.RepaintCanvasesIfResizedOrDirty(forceAll: false);
    }

    private void OnUnmount()
    {
        if (_disposed) return;
        _disposed = true;
        timer?.Dispose();
        timer = null;
        updates?.Dispose();
        updates = null;
        Platform.FrameCompleted -= OnFrameCompleted;
        if (Platform.HasBackButton) Platform.BackRequested -= Back;
        _windowStateSub?.Dispose();
        _windowStateSub = null;
        DetachTitleBar();
        motion.Dispose();
        refreshMetrics.Clear();
        chartMeter = null;
        _reconciler?.Dispose();
        _reconciler = null;
        if (_arena != null)
        {
            StyleResolver.RemoveGlobalStyleSheet(_arena, StudioStyle.Sheet);
        }
        FlushVolume();
    }

    private void Back()
    {
        if (Engine.Requests.Length == 0) CloseSheet();
    }

    private void Tab(int value)
    {
        tab = value;
        _openSelectKey = null;
        RefreshDevices();
    }

    private void Invalidate()
    {
        if (_disposed) return;
        if (Interlocked.Exchange(ref _redrawQueued, 1) != 0) return;
        Platform.Post(() =>
        {
            Interlocked.Exchange(ref _redrawQueued, 0);
            if (!_disposed) CommitTree();
        });
    }

    private void CommitTree()
    {
        if (_disposed || _reconciler == null || _arena == null) return;
        var tree = BuildTree();
        _reconciler.Commit(tree);
        Platform.RequestFrame();
    }

    private void ResetChart(Meter meter)
    {
        chartMeter = meter;
        Array.Clear(queueHistory);
        Array.Clear(rttHistory);
        chartLimit = 20f;
        chartSampleAt = 0;
    }

    private static void Sample(float[] samples, float value)
    {
        Array.Copy(samples, 1, samples, 0, samples.Length - 1);
        samples[^1] = value;
    }

    private void RefreshIps()
    {
        ips = Lan.Addresses().Select(x => x.ToString()).ToArray();
        if (ipIndex >= ips.Length) ipIndex = 0;
    }

    private void RefreshDevices()
    {
        if (loading) { refreshAgain = true; return; }
        loading = true;
        RefreshIps();
        Engine.Radar?.Refresh();
        _ = Task.Run(() =>
        {
            try
            {
                var list = Engine.Backend.Devices();
                Platform.Post(() => Loaded(list, null));
            }
            catch (Exception e) { Platform.Post(() => Loaded(null, e)); }
        });

        void Loaded(IReadOnlyList<Device>? list, Exception? error)
        {
            loading = false;
            if (refreshAgain) { refreshAgain = false; RefreshDevices(); return; }
            if (list == null) { Toast(error!.Message); return; }
            devices = list;
            if (host.Cable != null && C.PendingCable16)
                Do(() => CableRoute.ApplyPending(Prefs, list));
            Invalidate();
        }
    }

    private void SetTheme()
    {
        if (_arena != null)
        {
            StyleResolver.SetMediaEnvironment(
                _arena,
                prefersDark: C.Dark,
                prefersReducedMotion: C.ReduceMotion || Platform.PrefersReducedMotion,
                scaleFactor: Platform.ScaleFactor);
        }
        Platform.ApplyDarkMode(C.Dark);
        host.ApplyDarkMode?.Invoke(C.Dark);
    }

    private void SetDark(bool value)
    {
        Update(c => c with { Dark = value });
        SetTheme();
    }

    private void Toast(string text)
    {
        notice = text;
        expires = Environment.TickCount64 + 5500;
        Invalidate();
    }

    private void Do(Action action)
    {
        try { action(); }
        catch (Exception ex) { Toast(ex.Message); }
        Invalidate();
    }

    private async void Run(Func<Task> action)
    {
        try { await action(); }
        catch (Exception e) { Toast(e.Message); }
        Invalidate();
    }

    private void Update(Func<Config, Config> update) => Do(() => Prefs.Update(update));

    private static StudioNode D(string cls, params StudioNode?[] nodes) => StudioNode.Div(cls, nodes);
    private string L(string value) => C.English ? Words.En(value) : value;
    private StudioNode T(string label, string cls = "") => StudioNode.TextNode(L(label), cls);
    private static StudioNode I(NodeVectorPathSpec icon, string cls = "icon") => StudioNode.Icon(icon, cls);
    private static StudioNode Line() => D("rule");
    private StudioNode Badge(string text, bool active = false) => D(active ? "pill on" : "pill", D("dot"), T(text));

    private StudioNode B(string label, NodeVectorPathSpec? icon, Action click, string cls = "") =>
        StudioNode.Button(
            "btn " + cls,
            () => Do(click),
            icon != null ? I(icon) : null,
            label.Length == 0 ? null : T(label));

    private StudioNode Nav(string name, NodeVectorPathSpec icon, int index) =>
        StudioNode.Button(
            tab == index ? "navbtn active" : "navbtn",
            () => Do(() => Tab(index)),
            I(icon),
            T(name));

    private StudioNode Edit(string id, string text, string placeholder, Action<string> changed, Action submit) =>
        StudioControls.TextBox(textBoxes, Platform, id, text, L(placeholder), changed, submit, Invalidate);

    private StudioNode Tabs(string[] labels, int index, Action<int> change, bool enabled = true)
    {
        var tabs = D(enabled ? "tabs" : "tabs dim");
        for (int i = 0; i < labels.Length; i++)
        {
            int slot = i;
            var btn = StudioNode.Button(
                index == i ? "radio active" : "radio",
                enabled ? () => Do(() => change(slot)) : null,
                T(labels[i]));
            btn.Disabled = !enabled;
            tabs.Add(btn);
        }
        return tabs;
    }

    private bool NarrowLayout => OperatingSystem.IsAndroid() || Platform.ViewportWidth is > 0 and < 900;
    private int PaletteColumns => ThemePicker.Columns(Platform.ViewportWidth);
    private bool ShortSettings => NarrowLayout && PaletteColumns == 6 && Platform.ViewportHeight is > 0 and < 465;

    private StudioNode BuildTree()
    {
        refreshMetrics.Clear();
        var cfg = C;
        var theme = StudioTheme.Find(cfg.Theme);
        motion.Begin(cfg.ReduceMotion, theme, cfg.Dark);
        mobile = NarrowLayout;
        var links = Engine.Links;
        var request = Engine.Requests.FirstOrDefault();
        var nav = D("nav", Nav("传输台", StudioIcons.Activity, 0), Nav("音频路由", StudioIcons.SlidersHorizontal, 1), Nav("设置", StudioIcons.Settings, 2));
        var body = D("body");
        bool notifying = Environment.TickCount64 < expires;
        var status = notifying ? notice : Engine.Status;
        if (status.Length > 0)
        {
            var action = notifying ? null : CableRecovery(status);
            body.Add(D("split notice",
                action == null ? T(status, "grow") : D("stack grow", T(status), action),
                B("", StudioIcons.X, () => { Engine.Status = ""; expires = 0; }, "square ghost")));
        }

        switch (tab)
        {
            case 0:
                if (updates?.Announcement(mobile) is { } update) body.Add(update);
                body.Add(Hero(links));
                foreach (var link in links) body.Add(Session(link));
                body.Add(D(mobile ? "col" : "columns console", Peers(links), Quick(links)));
                body.Add(D("split wrap",
                    D("row", I(StudioIcons.ShieldCheck), T("本地直连 · 原生传输使用加密", "quiet")),
                    T("48 kHz   /   16 bit   /   Opus + PCM", "tiny")));
                break;
            case 1:
                Routing(body);
                break;
            case 2:
                Settings(body);
                break;
        }

        if (request != null || popup.Length > 0)
        {
            refreshMetrics.Clear();
            motion.Begin(cfg.ReduceMotion, theme, cfg.Dark);
        }

        StudioNode? overlay = request != null
            ? Pair(request)
            : popup switch
            {
                "stats" => StatsSheet(),
                "buffer" => BufferSheet(),
                "quality" => QualitySheet(),
                "modes" => ModeSheet(),
                "web" => WebSheet(),
                "connect" => ConnectSheet(),
                "route" => RouteSheet(),
                "cable" => CableSheet(),
                "usb" => UsbSheet(),
                "mac" => MacSheet(),
                "forget" => ForgetSheet(),
                _ => null
            };

        var stage = new StudioNode
        {
            Tag = ElementTag.Div,
            Class = "stage",
            Key = tab switch { 0 => "stage-0-" + (-connectionView), 2 => "stage-2-" + (ShortSettings ? 9 : 2 + PaletteColumns), _ => "stage-" + tab },
            ResetScrollOnKeyChange = true,
            Inert = overlay != null,
            Children = { body }
        };

        var top = TitleBar(theme, nav, links.Any(x => x.Connected), overlay != null);
        var appCls = "app hue-" + theme.Key
            + (cfg.ReduceMotion ? " still" : "")
            + (mobile ? " mobile" : "")
            + (OperatingSystem.IsAndroid() ? " android" : "")
            + (CustomTitleBar ? " extended" : "")
            + (cfg.Dark ? "" : " light");

        var app = D(appCls, top, stage, mobile ? nav : null, overlay);
        app.Key = "studio-app-root";
        app.OnPointerDown = _ =>
        {
            if (_openSelectKey != null)
            {
                _openSelectKey = null;
                Invalidate();
            }
        };
        app.OnKeyDown = e =>
        {
            var key = (VirtualKey)e.KeyCode;
            if (key == VirtualKey.Escape && !e.IsDefaultPrevented)
            {
                if (_openSelectKey != null)
                {
                    _openSelectKey = null;
                    e.PreventDefault();
                    Invalidate();
                }
                else if (popup.Length != 0 && request == null)
                {
                    e.PreventDefault();
                    CloseSheet();
                }
            }
        };
        return app;
    }

    private StudioNode Hero(Link[] links)
    {
        bool on = Engine.Hosting;
        int active = links.Count(l => l.Connected);
        string detail = on ? $"{C.Name}   ·   {LocalAddress}" : "让手机或另一台电脑接收声音，也可以用作麦克风。";
        if (!on && active > 0)
        {
            bool sending = links.Any(l => l.Connected && l.Route?.Send == true);
            bool receiving = links.Any(l => l.Connected && l.Route?.Receive == true);
            var direction = sending ? (receiving ? "双向传输" : "发送本机音频") : "接收音频";
            detail = L(direction) + "   ·   " + string.Join(C.English ? ", " : "、",
                links.Where(l => l.Connected).Take(3).Select(l => l.Name));
        }

        float Peak()
        {
            float peak = 0;
            foreach (var link in links)
            {
                var m = link.Stats;
                if (link.Connected && m.HasAudio) peak = Math.Max(peak, Math.Max(m.Input, m.Output));
            }
            return peak;
        }

        var art = D("visual", motion.Wave(active > 0 ? Peak : null));
        var left = D("col grow",
            T(on ? "SHARING   /   正在共享" :
              active > 0 ? "LIVE AUDIO   /   实时传输" : "LOCAL AUDIO   /   本机", "tag"),
            T(Engine.Paused && active > 0 ? "音频已暂停" :
              active > 0 ? (C.English ? active == 1 ? "1 device connected" : $"{active} devices connected" : $"{active} 台设备已连接") :
              on ? "等待设备接入" : "共享本机音频", "h1"),
            T(detail, "quiet"),
            mobile ? art : null,
            D("row wrap heroaction",
                B(on ? "停止共享" : "开启共享", on ? StudioIcons.Square : StudioIcons.ArrowUpFromLine,
                    () => Run(() => Serve(!on)), on ? "stop" : "main"),
                host.Web != null
                    ? B("浏览器连接", StudioIcons.Globe, () => popup = "web", "secondary")
                    : B("USB 连接", StudioIcons.Link, () => popup = "usb", "secondary")));
        return D(mobile ? "hero" : "hero desktophero", D("split", left, mobile ? null : art));
    }

    private async Task Serve(bool enable)
    {
        if (enable && C.HostSink == "off" && C.HostSource == "off")
        {
            tab = 1;
            Toast("请先选择要共享的音频源或接收设备");
            return;
        }
        if (enable && host.Prepare != null) await host.Prepare(C.HostSource);
        Engine.Serve(enable);
        Update(c => c with { Host = enable, Web = enable && c.Web });
        if (!enable)
        {
            if (host.Web != null) await host.Web(false);
            if (Engine.Links.All(x => x.Incoming)) host.StopService?.Invoke();
        }
    }

    private StudioNode Peers(Link[] links)
    {
        bool scanning = scanUntil > Environment.TickCount64;
        var nearby = Engine.Radar?.Devices ?? [];
        var list = nearby.Select(x => x.Device).Concat(C.Saved).DistinctBy(d => d.Id.Length > 0 ? d.Id : d.Key)
            .Where(t => links.All(l => l.Key != t.Key && (t.Id.Length == 0 || t.Id != l.Identity))).ToArray();
        var card = D("card",
            D("split",
                D("row", T("附近设备", "h2"), T(list.Length.ToString(), "pill")),
                B(scanning ? "搜索中" : "刷新", StudioIcons.RefreshCw, () =>
                {
                    scanUntil = Environment.TickCount64 + ScanDuration;
                    RefreshDevices();
                }, scanning ? "small ghost refreshing" : "small ghost")));
        if (list.Length == 0)
        {
            StudioNode radar = scanning && !motion.Reduced
                ? motion.Canvas("radar", (w, h) => StudioArt.Radar(w, h,
                    1f - Math.Clamp((scanUntil - Environment.TickCount64) / (float)ScanDuration, 0f, 1f), motion.Theme, motion.Dark))
                : StudioNode.Surface("radar", (w, h) => StudioArt.Radar(w, h, 0f, motion.Theme, motion.Dark));
            card.Add(D("blank", radar,
                T(scanning ? "正在重新发现局域网设备" : links.Length > 0 ? "没有其他设备" : "尚未发现共享设备", "h3"),
                T("在同一局域网的另一台设备上开启共享", "quiet")));
        }

        foreach (var t in list)
        {
            var device = D("split peer",
                D("row grow",
                    D("iconbox", I(StudioIcons.Laptop)),
                    D("stack grow",
                        T(t.Name, "strong"),
                        T(t.Address + L(nearby.Any(x => x.Device.Key == t.Key) ? " · 在线" : " · 已保存"), "quiet"))),
                B("连接", StudioIcons.ArrowRight, () => Choose(t), "small solid"));
            device.Key = t.Id.Length == 0 ? t.Key : t.Id;
            card.Add(device);
        }

        card.Add(Line());
        void Manual() => Do(() => Choose(Target.Parse(address)));
        card.Add(D("row",
            Edit("address", address, "输入 IP 地址或 IP:端口", s => address = s, Manual),
            B("连接", StudioIcons.Link, Manual)));
        return card;
    }

    private void Choose(Target t)
    {
        selected = t.Id.Length > 0 ? t : C.Saved.FirstOrDefault(s => s.Key == t.Key) ?? t;
        connecting = C.Preferred(selected.Id, false);
        popup = "connect";
    }

    private void ChangeVolume(int value)
    {
        foreach (var l in Engine.Links)
            if (l.Route?.Receive == true) l.Stats.Volume = value;
        volumeDraft = value;
        volumeChanged = Environment.TickCount64;
        Invalidate();
    }

    private void FlushVolume()
    {
        if (volumeDraft is not int value) return;
        volumeDraft = null;
        try { Prefs.Update(c => c with { Volume = value }); }
        catch (Exception e) { Engine.Report("音量未保存 · " + e.Message); }
    }
}
