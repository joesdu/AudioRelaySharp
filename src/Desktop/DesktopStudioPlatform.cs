using System.Diagnostics;
using System.Runtime.InteropServices;
using WowUI.Core;
using WowUI.Desktop;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Platform.Desktop;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace Relay;

internal sealed partial class DesktopStudioPlatform : IStudioPlatformServices
{
    private readonly WowUIDesktopSession _session;
    private readonly INativeDesktopWindow _window;
    private Action? _frameCompleted;

    public DesktopStudioPlatform(WowUIDesktopSession session)
    {
        _session = session;
        _window = session.Window;
        _session.FrameRendered += OnFrameRendered;
    }

    private void OnFrameRendered(FrameMetrics _) => _frameCompleted?.Invoke();

    public IClipboard Clipboard => _session.Platform.Clipboard;

    public Task<bool> LaunchUriAsync(Uri uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return Task.FromResult(true);
        }
        catch (Exception)
        {
            return Task.FromResult(false);
        }
    }

    public void Post(Action action) => _session.Dispatcher.Post(action);
    public void RequestFrame() => _session.Pipeline.RequestFrame();
    public bool IsVisible => _session.IsVisible && !_window.IsMinimized;
    public bool PrefersReducedMotion => false;
    public float ViewportWidth => _window.LogicalWidth;
    public float ViewportHeight => _window.LogicalHeight;
    public float ScaleFactor => _window.ScaleFactor;
    public string PlatformName => OperatingSystem.IsWindows() ? "Win32" : OperatingSystem.IsMacOS() ? "AppKit" : "Linux";
    public string RendererName => _session.Backend.BackendName;
    public bool HasBackButton => false;
    public event Action? BackRequested { add { } remove { } }
    public event Action? FrameCompleted
    {
        add => _frameCompleted += value;
        remove => _frameCompleted -= value;
    }
    public IWindowChromeController? Chrome => _window;
    public bool MinimizeToBackground { get; set; }
    public NodeArena? Arena => _session.Arena;
    public LayoutStyleTable? LayoutTable => LayoutStyleTable.For(_session.Arena);
    public VectorPathTable? VectorPaths => VectorPathTable.For(_session.Arena);
    public AnimationController? Animations => _session.Pipeline.Animations;
    public TextInputStateTable? TextInputs => TextInputStateTable.For(_session.Arena);
    public ITextMeasurer? TextMeasurer => _session.Pipeline.TextMeasurer;
    public RenderFramePipeline? Pipeline => _session.Pipeline;

    public void EnableOverlayScrollbar() => _session.Pipeline.EnableAutoFadingScrollbars = true;

    public void HideWindow()
    {
        if (OperatingSystem.IsWindows() && _window.NativeWindowHandle != 0)
        {
            ShowWindow(_window.NativeWindowHandle, SW_HIDE);
            return;
        }
        _window.Minimize();
    }

    public void ShowWindow()
    {
        if (OperatingSystem.IsWindows() && _window.NativeWindowHandle != 0)
        {
            ShowWindow(_window.NativeWindowHandle, SW_SHOW);
            if (_window.IsMinimized) ShowWindow(_window.NativeWindowHandle, SW_RESTORE);
            SetForegroundWindow(_window.NativeWindowHandle);
            return;
        }
        _window.Restore();
        _window.TryActivate();
    }

    public void ApplyDarkMode(bool dark)
    {
        if (!OperatingSystem.IsWindows() || _window.NativeWindowHandle == 0) return;
        int value = dark ? 1 : 0;
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
            _ = DwmSetWindowAttribute(_window.NativeWindowHandle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int));
        else if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763))
            _ = DwmSetWindowAttribute(_window.NativeWindowHandle, DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref value, sizeof(int));
    }

    public IDisposable SubscribeWindowState(Action handler)
    {
        Action<WindowVisualState> onState = _ => handler();
        Action<int, int, float> onResize = (_, _, _) => handler();
        _window.WindowStateChanged += onState;
        _window.Resized += onResize;
        return new StudioCallbackDisposable(() =>
        {
            _window.WindowStateChanged -= onState;
            _window.Resized -= onResize;
        });
    }

    public IDisposable SubscribeFocusExit(Action handler) => new StudioCallbackDisposable(() => { });

    public void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider) => _window.MaximizeButtonRectProvider = provider;

    public static void ApplyInitialWindowSize(WowUIDesktopOptions options)
    {
        options.Title = "AudioRelaySharp";
        options.Width = 1100;
        options.Height = 744;
        options.MinWidth = 390;
        options.MinHeight = 520;
        if (!OperatingSystem.IsWindows()) return;

        var monitor = MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)Marshal.SizeOf<MONITORINFO>() };
        if (monitor == 0 || GetMonitorInfoW(monitor, ref info) == 0) return;

        // Convert physical work area to logical pixels using primary monitor DPI.
        uint dpiX = 96, dpiY = 96;
        try { _ = GetDpiForMonitor(monitor, 0, out dpiX, out dpiY); }
        catch (EntryPointNotFoundException) { }
        float scale = dpiX > 0 ? dpiX / 96f : 1f;
        int workW = (int)MathF.Floor((info.rcWork.Right - info.rcWork.Left) / scale);
        int workH = (int)MathF.Floor((info.rcWork.Bottom - info.rcWork.Top) / scale);
        if (workW > 0 && workH > 0)
        {
            options.Width = Math.Clamp(workW - 32, 390, options.Width);
            options.Height = Math.Clamp(workH - 32, 520, options.Height);
        }
    }

    public static void ApplyWin32WindowIcon(nint hwnd)
    {
        if (!OperatingSystem.IsWindows() || hwnd == 0) return;
        using var stream = typeof(DesktopStudioPlatform).Assembly.GetManifestResourceStream("Relay.Window.ico");
        if (stream == null) return;
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        if (TryCreateIconFromIco(bytes, 32, out nint bigIcon))
            _ = SendMessageW(hwnd, WM_SETICON, ICON_BIG, bigIcon);
        if (TryCreateIconFromIco(bytes, 16, out nint smallIcon))
            _ = SendMessageW(hwnd, WM_SETICON, ICON_SMALL, smallIcon);
    }

    private static unsafe bool TryCreateIconFromIco(byte[] icoBytes, int desiredSize, out nint hIcon)
    {
        hIcon = 0;
        if (icoBytes.Length < 6) return false;
        ushort count = BitConverter.ToUInt16(icoBytes, 4);
        if (count == 0 || icoBytes.Length < 6 + count * 16) return false;

        int bestIdx = 0;
        int bestScore = int.MaxValue;
        for (int i = 0; i < count; i++)
        {
            int entry = 6 + i * 16;
            int w = icoBytes[entry] == 0 ? 256 : icoBytes[entry];
            int score = Math.Abs(w - desiredSize);
            if (score < bestScore)
            {
                bestScore = score;
                bestIdx = i;
            }
        }

        int bestEntry = 6 + bestIdx * 16;
        uint dataSize = BitConverter.ToUInt32(icoBytes, bestEntry + 8);
        uint dataOffset = BitConverter.ToUInt32(icoBytes, bestEntry + 12);
        if (dataOffset + dataSize > (uint)icoBytes.Length || dataSize == 0) return false;

        fixed (byte* ptr = &icoBytes[dataOffset])
        {
            hIcon = CreateIconFromResourceEx(ptr, dataSize, 1, 0x00030000, desiredSize, desiredSize, 0);
        }
        return hIcon != 0;
    }

    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;
    private const uint WM_SETICON = 0x0080;
    private const nint ICON_SMALL = 0;
    private const nint ICON_BIG = 1;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1 = 19;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
    private const uint MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public uint cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [LibraryImport("user32.dll")]
    private static partial int ShowWindow(nint hWnd, int nCmdShow);

    [LibraryImport("user32.dll")]
    private static partial int SetForegroundWindow(nint hWnd);

    [LibraryImport("user32.dll")]
    private static partial nint SendMessageW(nint hWnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromPoint(POINT pt, uint dwFlags);

    [LibraryImport("user32.dll")]
    private static partial int GetMonitorInfoW(nint hMonitor, ref MONITORINFO lpmi);

    [LibraryImport("shcore.dll")]
    private static partial int GetDpiForMonitor(nint hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [LibraryImport("user32.dll")]
    private static unsafe partial nint CreateIconFromResourceEx(
        byte* presbits, uint dwResSize, int fIcon, uint dwVer, int cxDesired, int cyDesired, uint flags);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint hwnd, int attr, ref int attrValue, int attrSize);
}
