using WowUI.Core;
using WowUI.Layout;
using WowUI.Platform.Abstractions;
using WowUI.Rendering.Abstractions;
using WowUI.Style;

namespace Relay;

/// <summary>
/// Platform capabilities consumed by <see cref="Studio"/> and shared panels across
/// Desktop, Android, Browser WebAssembly, and headless tests.
/// </summary>
public interface IStudioPlatformServices
{
    IClipboard Clipboard { get; }
    Task<bool> LaunchUriAsync(Uri uri);
    void Post(Action action);
    void RequestFrame();
    bool IsVisible { get; }
    bool PrefersReducedMotion { get; }
    float ViewportWidth { get; }
    float ViewportHeight { get; }
    float ScaleFactor { get; }
    string PlatformName { get; }
    string RendererName { get; }
    bool HasBackButton { get; }
    event Action? BackRequested;
    event Action? FrameCompleted;
    IWindowChromeController? Chrome { get; }
    void HideWindow();
    void ShowWindow();
    bool MinimizeToBackground { get; set; }
    void ApplyDarkMode(bool dark);
    void EnableOverlayScrollbar();
    NodeArena? Arena { get; }
    LayoutStyleTable? LayoutTable { get; }
    VectorPathTable? VectorPaths { get; }
    AnimationController? Animations { get; }
    TextInputStateTable? TextInputs { get; }
    ITextMeasurer? TextMeasurer { get; }
    RenderFramePipeline? Pipeline { get; }
    IDisposable SubscribeWindowState(Action handler);
    IDisposable SubscribeFocusExit(Action handler);
    void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider);
}

public sealed class NullStudioPlatformServices : IStudioPlatformServices
{
    public static readonly NullStudioPlatformServices Instance = new();
    private static readonly InMemoryClipboard s_clipboard = new();

    public IClipboard Clipboard => s_clipboard;
    public Task<bool> LaunchUriAsync(Uri uri) => Task.FromResult(false);
    public void Post(Action action) => action();
    public void RequestFrame() { }
    public bool IsVisible => true;
    public bool PrefersReducedMotion => false;
    public float ViewportWidth => 1100f;
    public float ViewportHeight => 744f;
    public float ScaleFactor => 1f;
    public string PlatformName => "Headless";
    public string RendererName => "Headless";
    public bool HasBackButton => false;
    public event Action? BackRequested { add { } remove { } }
    public event Action? FrameCompleted { add { } remove { } }
    public IWindowChromeController? Chrome => null;
    public void HideWindow() { }
    public void ShowWindow() { }
    public bool MinimizeToBackground { get; set; }
    public void ApplyDarkMode(bool dark) { }
    public void EnableOverlayScrollbar() { }
    public NodeArena? Arena => null;
    public LayoutStyleTable? LayoutTable => null;
    public VectorPathTable? VectorPaths => null;
    public AnimationController? Animations => null;
    public TextInputStateTable? TextInputs => null;
    public ITextMeasurer? TextMeasurer => null;
    public RenderFramePipeline? Pipeline => null;
    public IDisposable SubscribeWindowState(Action handler) => NoopDisposable.Instance;
    public IDisposable SubscribeFocusExit(Action handler) => NoopDisposable.Instance;
    public void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider) { }

    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();
        public void Dispose() { }
    }
}

public sealed class StudioCallbackDisposable(Action dispose) : IDisposable
{
    private Action? _dispose = dispose;

    public void Dispose() => Interlocked.Exchange(ref _dispose, null)?.Invoke();
}
