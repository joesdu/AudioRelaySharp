using WowUI.Core;
using WowUI.Platform.Abstractions;
using WowUI.Style;

namespace Relay;

public sealed partial class Studio
{
    private static bool LinuxDesktop => OperatingSystem.IsLinux() && !OperatingSystem.IsAndroid();
    private static bool CaptionButtons => OperatingSystem.IsWindows() || LinuxDesktop;
    public static bool CustomTitleBar => CaptionButtons || OperatingSystem.IsMacOS();

    private IWindowChromeController? _chrome;
    private readonly StudioNodeRef _maximizeBtnRef = new();
    private long _lastCaptionClickTick;
    private float _lastCaptionX, _lastCaptionY;
    private bool _captionDragging;

    private void AttachTitleBar()
    {
        _chrome = Platform.Chrome;
        if (_chrome != null)
        {
            _chrome.WindowStateChanged += OnChromeStateChanged;
        }
        Platform.SetWindowMaximizedHitRect(() =>
        {
            if (popup.Length != 0 || Engine.Requests.Length != 0) return null;
            var rect = _maximizeBtnRef.BorderBox;
            return rect.Width > 0f && rect.Height > 0f ? rect : null;
        });
    }

    private void DetachTitleBar()
    {
        if (_chrome != null)
        {
            _chrome.WindowStateChanged -= OnChromeStateChanged;
            _chrome = null;
        }
        Platform.SetWindowMaximizedHitRect(null);
    }

    private void OnChromeStateChanged(WindowVisualState _) => Invalidate();
    private void WindowChanged() => Invalidate();

    private StudioNode TitleBar(StudioTheme theme, StudioNode nav, bool connected, bool modal)
    {
        var mark = D("brandbadge", StudioArt.Mark(theme));
        var brand = D("brand", mark, T("AudioRelaySharp", "wordmark"));
        var actions = D("row top-actions",
            mobile ? null : Badge(ips.Length != 0 ? "局域网在线" : "本机模式", ips.Length > 0),
            connected ? B("", Engine.Paused ? StudioIcons.Play : StudioIcons.Pause, () => Engine.SetPaused(!Engine.Paused), "square solid") : null,
            B("", C.Dark ? StudioIcons.Sun : StudioIcons.Moon, () => SetDark(!C.Dark), "square ghost"));

        if (modal)
        {
            LockActions(nav);
            LockActions(actions);
        }

        var top = D("top" + (CaptionButtons ? " with-controls" : "") + (modal ? " locked" : ""),
            brand,
            mobile ? null : nav,
            CaptionButtons ? D("row window-tools", actions, WindowButtons()) : actions);

        if (!CustomTitleBar) return top;

        if (host.BindCaption is { } bind)
        {
            bind(top);
        }
        else
        {
            top.WindowRegion = "caption";
            top.OnPointerDown = OnCaptionPointerDown;
            top.OnPointerMove = OnCaptionPointerMove;
            top.OnPointerUp = OnCaptionPointerUp;
            top.OnPointerCancel = OnCaptionPointerUp;
        }

        if (OperatingSystem.IsWindows()) mark.WindowRegion = "sysmenu";
        if (OperatingSystem.IsMacOS() && _chrome?.WindowState != WindowVisualState.FullScreen)
        {
            float leading = _chrome?.NativeTitleBarHeight ?? 0f;
            top.PaddingLeftPx = leading > 0f ? MathF.Ceiling(leading) : 78f;
        }
        return top;
    }

    private void OnCaptionPointerDown(RoutedEvent e)
    {
        if (e.PointerButton != 0 || e.IsDefaultPrevented || _chrome == null) return;
        // Ignore clicks originating from interactive buttons/controls inside the title bar.
        if (e.Target != e.CurrentTarget && _arena != null && !e.Target.IsNone && _arena.IsAlive(e.Target))
        {
            for (var cur = e.Target; !cur.IsNone && cur != e.CurrentTarget && _arena.IsAlive(cur); cur = _arena.GetTopology(cur).Parent)
            {
                if (_arena.GetTag(cur) == ElementTag.Button || _arena.IsFocusable(cur))
                {
                    _lastCaptionClickTick = 0;
                    return;
                }
            }
        }

        long now = Environment.TickCount64;
        if (_lastCaptionClickTick != 0 && now - _lastCaptionClickTick <= 400
            && MathF.Abs(e.PointerX - _lastCaptionX) <= 4f && MathF.Abs(e.PointerY - _lastCaptionY) <= 4f)
        {
            _lastCaptionClickTick = 0;
            _captionDragging = false;
            _chrome.ToggleMaximize();
            return;
        }

        _lastCaptionClickTick = now;
        _lastCaptionX = e.PointerX;
        _lastCaptionY = e.PointerY;
        _captionDragging = true;
    }

    private void OnCaptionPointerMove(RoutedEvent e)
    {
        if (!_captionDragging || _chrome == null) return;
        if (MathF.Abs(e.PointerX - _lastCaptionX) < 3f && MathF.Abs(e.PointerY - _lastCaptionY) < 3f) return;
        _captionDragging = false;
        _lastCaptionClickTick = 0;
        _chrome.BeginMoveDrag();
    }

    private void OnCaptionPointerUp(RoutedEvent _) => _captionDragging = false;

    private static void LockActions(StudioNode group)
    {
        group.Inert = true;
        foreach (var child in group.Children)
        {
            if (child.Tag != ElementTag.Button) continue;
            child.Disabled = true;
            child.OnClick = null;
        }
    }

    private StudioNode WindowButtons()
    {
        bool maximized = _chrome?.IsMaximized == true;
        bool toTray = host.TrayAvailable && C.Tray;
        var minBtn = CaptionButton("minimize", host.MinimizeToBackground ? "最小化到后台，再次启动应用可恢复窗口" : "最小化", StudioIcons.Minus, () =>
        {
            if (host.MinimizeToBackground) Platform.HideWindow();
            else _chrome?.Minimize();
        });
        var maxBtn = CaptionButton("maximize", maximized ? "还原窗口" : "最大化", maximized ? StudioIcons.Copy : StudioIcons.Square, () =>
        {
            _chrome?.ToggleMaximize();
        });
        maxBtn.Ref = _maximizeBtnRef;
        var closeBtn = CaptionButton("close", toTray ? "隐藏到托盘" : "关闭主窗口", StudioIcons.X, () =>
        {
            if (toTray) Platform.HideWindow();
            else _chrome?.RequestClose();
        });
        return D("caption-buttons", D("caption-divider"), minBtn, maxBtn, closeBtn);
    }

    private StudioNode CaptionButton(string region, string label, NodeVectorPathSpec icon, Action click)
    {
        var btn = StudioNode.Button(
            "caption-button " + region,
            click,
            D("caption-face", I(icon)));
        btn.AriaLabel = L(label);
        btn.Title = L(label);
        btn.WindowRegion = region;
        return btn;
    }
}
