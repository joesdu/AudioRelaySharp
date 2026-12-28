using System.Runtime.InteropServices.JavaScript;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.Json.Serialization;
using WowUI.Browser;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Browser;
using WowUI.Rendering.Abstractions;
using WowUI.Style;
using Relay;

await JSHost.ImportAsync("audio", "/audio.js");
await JSHost.ImportAsync("appearance", "/appearance.js");

var builder = WowUIBrowserApplication.CreateBuilder(args);
builder.ConfigureBrowser(options =>
{
    options.AccessibilityTitle = "AudioRelaySharp · Web Player";
    options.UseLiveBrowserViewport = true;
    options.Fonts = new FontRegistryOptions
    {
        IncludeSystemDefaultFonts = true,
        LazyLoadCjkFonts = false,
        LazyLoadEmojiFonts = false
    };
});

using var app = builder.Build();
return await app.RunAsync<WebPlayerHost>(async session =>
{
    _ = session.LoadFontAsync("RelayChinese", "/Chinese.otf");
    session.StartAnimationLoop();
    await Task.Delay(Timeout.InfiniteTimeSpan);
    return 0;
});

[SupportedOSPlatform("browser")]
internal static partial class WebAppearance
{
    [JSImport("updates", "appearance")] public static partial string Updates();
    [JSImport("saveUpdates", "appearance")] public static partial bool SaveUpdates(string settings);
    [JSImport("theme", "appearance")] public static partial string Theme();
    [JSImport("dark", "appearance")] public static partial bool Dark();
    [JSImport("reduced", "appearance")] public static partial bool Reduced();
    [JSImport("tint", "appearance")] public static partial void Tint(string color);
    [JSImport("save", "appearance")] public static partial void Save(string key, bool dark, bool reduced);
    [JSImport("openUrl", "appearance")] public static partial bool OpenUrl(string url);
}

[JsonSerializable(typeof(UpdateSettings))]
internal partial class BrowserJson : JsonSerializerContext;

[SupportedOSPlatform("browser")]
internal static partial class WebAudio
{
    [JSImport("connect", "audio")] public static partial void Connect(string mode, int kbps);
    [JSImport("stop", "audio")] public static partial void Stop();
    [JSImport("state", "audio")] public static partial string State();
    [JSImport("peak", "audio")] public static partial double Peak();
    [JSImport("buffer", "audio")] public static partial int Buffer();
    [JSImport("isCustom", "audio")] public static partial bool IsCustom();
    [JSImport("setBuffer", "audio")] public static partial void SetBuffer(int ms, bool custom);
    [JSImport("quality", "audio")] public static partial int Quality();
    [JSImport("setQuality", "audio")] public static partial void SetQuality(int kbps);
    [JSImport("volume", "audio")] public static partial void Volume(int value);
    [JSImport("mute", "audio")] public static partial void Mute(bool muted);
}

internal sealed class BrowserStudioPlatform(IWowUIBrowserServices browser) : IStudioPlatformServices
{
    private WowUIBrowserSession Session => browser.Session;
    private Action? _frameCompleted;

    public IClipboard Clipboard => Session.Platform.Clipboard;
    public Task<bool> LaunchUriAsync(Uri uri) => Task.FromResult(WebAppearance.OpenUrl(uri.AbsoluteUri));
    public void Post(Action action) => Session.Dispatcher.Post(action);
    public void RequestFrame() => Session.RequestBrowserRender();
    public bool IsVisible => true;
    public bool PrefersReducedMotion => false;
    public float ViewportWidth => Session.Platform.CurrentMetrics.LogicalWidth;
    public float ViewportHeight => Session.Platform.CurrentMetrics.LogicalHeight;
    public float ScaleFactor => Session.Platform.CurrentMetrics.ScaleFactor;
    public string PlatformName => "Browser";
    public string RendererName => Session.Backend.BackendName;
    public bool HasBackButton => false;
    public event Action? BackRequested { add { } remove { } }
    public event Action? FrameCompleted
    {
        add => _frameCompleted += value;
        remove => _frameCompleted -= value;
    }
    public IWindowChromeController? Chrome => null;
    public void HideWindow() { }
    public void ShowWindow() { }
    public bool MinimizeToBackground { get; set; }
    public void ApplyDarkMode(bool dark) { }
    public void EnableOverlayScrollbar() => Session.Pipeline.EnableAutoFadingScrollbars = true;
    public NodeArena? Arena => Session.Arena;
    public LayoutStyleTable? LayoutTable => LayoutStyleTable.For(Session.Arena);
    public VectorPathTable? VectorPaths => VectorPathTable.For(Session.Arena);
    public AnimationController? Animations => Session.Pipeline.Animations;
    public TextInputStateTable? TextInputs => TextInputStateTable.For(Session.Arena);
    public ITextMeasurer? TextMeasurer => Session.Pipeline.TextMeasurer;
    public RenderFramePipeline? Pipeline => Session.Pipeline;
    public IDisposable SubscribeWindowState(Action handler) => new StudioCallbackDisposable(() => { });
    public IDisposable SubscribeFocusExit(Action handler) => new StudioCallbackDisposable(() => { });
    public void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider) { }

    public void Attach() => Session.FrameRendered += OnRendered;
    public void Detach() => Session.FrameRendered -= OnRendered;
    private void OnRendered(FrameMetrics _) => _frameCompleted?.Invoke();
}

public sealed class WebPlayerHost(IWowUIBrowserServices browser) : WowComponent
{
    private readonly BrowserStudioPlatform _platform = new(browser);
    private readonly StudioMotion _motion = new();
    private StudioReconciler? _reconciler;
    private NodeArena? _arena;
    private Timer? _timer;
    private UpdatePanel? _updates;
    private PlaybackPicker? _picker;
    private PlaybackPicker Picker => _picker ??= new(L);

    private string _status = "idle";
    private int _mode, _volume = 100;
    private bool _muted, _english, _reduceMotion, _dark = true;
    private StudioTheme _theme = StudioTheme.All[0];
    private PlaybackBuffer _buffer;
    private EncodingMode _quality = AudioQuality.Default;
    private int _bufferDraft, _columns, _errorView;
    private string _popup = "";
    private bool _disposed;
    private int PaletteColumns => ThemePicker.Columns(_platform.ViewportWidth);

    protected override NodeId Build(ref ComponentMountContext ctx, ref DisposableBag disposables)
    {
        _arena = ctx.Arena;
        var root = ctx.CreateElement(ElementTag.Div, "AudioRelaySharpWebRoot");
        StyleResolver.SetInlineStyle(_arena, root, new StyleDeclaration
        {
            WidthLength = CssLength.Percent(100),
            HeightLength = CssLength.Percent(100),
            IsFlexRow = false
        });
        StyleResolver.AddGlobalStyleSheet(_arena, StudioStyle.Sheet);

        _reconciler = new StudioReconciler(_arena, root);
        _platform.Attach();
        _motion.Mount(_platform, _reconciler);
        _platform.FrameCompleted += OnFrameCompleted;
        disposables.Add(new StudioCallbackDisposable(OnUnmount));

        var settings = new UpdateSettings(Disabled: true);
        var saved = WebAppearance.Updates();
        if (saved.Length > 0)
        {
            try { settings = JsonSerializer.Deserialize(saved, BrowserJson.Default.UpdateSettings); }
            catch (JsonException) { }
        }
        _updates = new UpdatePanel(settings, updated =>
        {
            if (!WebAppearance.SaveUpdates(JsonSerializer.Serialize(updated, BrowserJson.Default.UpdateSettings)))
                throw new IOException();
        }, L, Invalidate, _platform);

        _theme = StudioTheme.Find(WebAppearance.Theme());
        _dark = WebAppearance.Dark();
        _reduceMotion = WebAppearance.Reduced();
        WebAppearance.Tint(_theme.Background(_dark).Hex);
        _buffer = new(WebAudio.Buffer(), WebAudio.IsCustom());
        AudioQuality.TryFromKbps(WebAudio.Quality(), out _quality);

        CommitTree();
        _timer = new Timer(_ =>
        {
            _platform.Post(() =>
            {
                if (_disposed) return;
                _motion.SlowTick();
                string next = WebAudio.State();
                if (next == "idle") _updates?.Tick();
                if (next == _status && (_popup != "appearance" || _columns == PaletteColumns)) return;
                if (next != _status && next.StartsWith("failed|", StringComparison.Ordinal)) _errorView++;
                _status = next;
                CommitTree();
            });
        }, null, 100, 100);

        return root;
    }

    private void OnFrameCompleted() => _reconciler?.RepaintCanvasesIfResizedOrDirty(forceAll: false);

    private void OnUnmount()
    {
        if (_disposed) return;
        _disposed = true;
        _timer?.Dispose();
        _updates?.Dispose();
        _updates = null;
        _platform.FrameCompleted -= OnFrameCompleted;
        _platform.Detach();
        _motion.Dispose();
        _reconciler?.Dispose();
        _reconciler = null;
        if (_arena != null) StyleResolver.RemoveGlobalStyleSheet(_arena, StudioStyle.Sheet);
        WebAudio.Stop();
    }

    private string L(string value) => _english ? Words.En(value) : value;
    private void Invalidate() => _platform.Post(() => { if (!_disposed) CommitTree(); });
    private void CommitTree()
    {
        if (_disposed || _reconciler == null) return;
        _reconciler.Commit(BuildTree());
        _platform.RequestFrame();
    }

    private void ChangeAppearance(string? key = null, bool? night = null, bool? reduced = null)
    {
        if (key != null) _theme = StudioTheme.Find(key);
        if (night is { } value) _dark = value;
        if (reduced.HasValue) _reduceMotion = reduced.Value;
        WebAppearance.Tint(_theme.Background(_dark).Hex);
        WebAppearance.Save(_theme.Key, _dark, _reduceMotion);
        CommitTree();
    }

    private StudioNode Appearance()
    {
        var themes = new ThemePicker(L, _motion);
        _columns = PaletteColumns;
        var content = D("sheetbody",
            themes.Gallery(_columns, key => ChangeAppearance(key), value => ChangeAppearance(night: value)),
            D("split", themes.Toggle("减少动态效果", _reduceMotion, value => ChangeAppearance(reduced: value))));
        var sheet = D(_columns == 6 ? "sheet dialog appearance-wide" : "sheet dialog",
            D("split sheetbody-item", T("外观", "h2 grow"), B("完成", "btn small solid", Back)),
            content);
        sheet.Key = "appearance";
        sheet.Role = SemanticsRole.Dialog;
        sheet.AriaLabel = L("外观");
        return D("overlay", sheet);
    }

    private void Apply(PlaybackBuffer selected)
    {
        _buffer = selected;
        WebAudio.SetBuffer(_buffer.Ms, _buffer.Custom);
        _popup = "";
        CommitTree();
    }

    private void Back()
    {
        _popup = _popup == "buffer" ? "modes" : "";
        CommitTree();
    }

    private void SelectQuality(EncodingMode selected)
    {
        _quality = selected;
        WebAudio.SetQuality(_quality.Kbps());
        Back();
    }

    private StudioNode Options()
    {
        bool custom = _popup == "buffer";
        var title = _popup switch { "quality" => "音频质量", "buffer" => "自定义播放缓冲", _ => "播放缓冲" };
        var items = _popup == "quality"
            ? D("sheetbody", T("Opus 为目标码率。发起连接的一端选择音质，双向共用。", "quiet"), Picker.Quality(_quality, SelectQuality))
            : custom
                ? D("sheetbody", Picker.Slider(_bufferDraft, ms => { _bufferDraft = ms; CommitTree(); }),
                    B("应用缓冲", "btn main", () => Apply(new(_bufferDraft, true))))
                : D("sheetbody", Picker.Modes(_buffer, Apply, () =>
                {
                    _bufferDraft = _buffer.Ms == 0 ? 20 : _buffer.Ms;
                    _popup = "buffer";
                    CommitTree();
                }));
        var back = B("返回", "btn ghost small", Back);
        back.AriaLabel = L(custom ? "返回" : "关闭窗口");
        var sheet = D("sheet dialog", D("split sheetbody-item", T(title, "h2 grow"), back), items);
        sheet.Key = _popup;
        sheet.Role = SemanticsRole.Dialog;
        sheet.AriaLabel = L(title);
        return D("overlay", sheet);
    }

    private static StudioNode D(string cls, params StudioNode?[] nodes) => StudioNode.Div(cls, nodes);
    private StudioNode T(string label, string cls = "") => StudioNode.TextNode(L(label), cls);
    private StudioNode B(string label, string cls, Action act) => StudioNode.Button(cls, () => { act(); Invalidate(); }, T(label));
    private StudioNode Choice(string label, int i) => B(label, _mode == i ? "radio active" : "radio", () => _mode = i);

    private StudioNode BuildTree()
    {
        _motion.Begin(_reduceMotion, _theme, _dark);
        var parts = _status.Split('|');
        bool live = parts[0] == "live", waiting = parts[0] == "code", busy = live || waiting || parts[0] == "working";
        string title = parts[0] switch
        {
            "working" => "正在建立连接",
            "code" => "在电脑上确认配对",
            "live" => "音频已连接",
            "failed" => "连接中断",
            _ => "连接本机音频"
        };
        string sub = parts[0] switch
        {
            "working" => "正在准备音频设备和传输通道…",
            "code" => "请核对数字，确认一致后在电脑上允许本次连接。",
            "live" => $"{parts[1]}    /    {_quality.Label()}    /    48 kHz",
            "failed" => parts[1],
            _ => "选择传输方向，即可通过浏览器连接到共享设备。"
        };

        var card = D("card",
            T("传输方向", "h2"),
            busy ? T(new[] { "收听电脑", "发送麦克风", "双向传输" }[_mode], "bright")
                 : D("tabs", Choice("收听", 0), Choice("麦克风", 1), Choice("双向", 2)),
            _mode != 0 ? T("麦克风需要浏览器授权。双向传输建议佩戴耳机。", "quiet") : null,
            waiting ? D("blank", T(parts[1], "code")) : null,
            _mode != 1 ? D("split", T("播放音量", "strong"), T(_volume + "%", "bright")) : null,
            _mode != 1 ? StudioControls.Slider(0, 100, _volume, v => { _volume = (int)v; WebAudio.Volume(_volume); CommitTree(); }) : null,
            _mode != 1 ? Picker.Field("播放缓冲", Picker.Summary(_buffer), () => { _popup = "modes"; CommitTree(); }) : null,
            Picker.Field("音频质量", _quality.Label(), () => { _popup = "quality"; CommitTree(); },
                busy ? "断开连接后可切换音质。" : null),
            live && _mode != 0 ? B(_muted ? "恢复麦克风" : "静音麦克风", "btn", () => { _muted = !_muted; WebAudio.Mute(_muted); }) : null,
            B(busy ? "断开连接" : "开始连接", busy ? "btn stop" : "btn main", () =>
            {
                if (busy) { WebAudio.Stop(); _status = "idle"; }
                else { _status = "working"; _muted = false; WebAudio.Connect(new[] { "listen", "mic", "duplex" }[_mode], _quality.Kbps()); }
            }));

        var body = D("body",
            busy ? null : _updates?.Announcement(true),
            D("hero", T("WEB PLAYER   /   浏览器", "tag"), T(title, "h1"), T(sub, "quiet"),
                _motion.Wave(live ? static () => (float)WebAudio.Peak() : null)),
            card,
            T("本地直连 · 关闭页面将停止传输", "quiet"),
            _updates?.Card(new ThemePicker(L, _motion), true));
        body.MaxWidthPx = 660f;

        var colors = StudioNode.Button("btn small", () => { _popup = "appearance"; CommitTree(); },
            D("palette-icon", D("chip"), D("chip center"), D("chip last")));
        colors.AriaLabel = L("外观");

        var top = D("top",
            D("brand", D("brandbadge", StudioArt.Mark(_theme)), T("AudioRelaySharp", "wordmark")),
            D("row web-tools", colors, B(_english ? "中文" : "EN", "btn small", () => _english = !_english)));
        top.Inert = _popup.Length > 0;

        var stage = new StudioNode
        {
            Tag = ElementTag.Div,
            Class = "stage",
            Key = "web-stage-" + _errorView,
            ResetScrollOnKeyChange = true,
            Inert = _popup.Length > 0,
            Children = { body }
        };

        if (_popup.Length > 0) _motion.Begin(_reduceMotion, _theme, _dark);

        var app = D("app mobile hue-" + _theme.Key + (_dark ? "" : " light") + (_reduceMotion ? " still" : ""),
            top, stage, _popup switch { "appearance" => Appearance(), "" => null, _ => Options() });
        app.OnKeyDown = e => { if (_popup.Length > 0 && (VirtualKey)e.KeyCode == VirtualKey.Escape) Back(); };
        return app;
    }
}
