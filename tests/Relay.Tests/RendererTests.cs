using Microsoft.VisualStudio.TestTools.UnitTesting;
using Relay;
using WowUI.Core;
using WowUI.Layout;
using WowUI.Reactive;
using WowUI.Style;

namespace RelayTests;

[TestClass]
public sealed class RendererTests
{
    [TestMethod]
    public void StudioStyleSheetRegistersAllThemesAndKeyframes()
    {
        var sheet = StudioStyle.Sheet;
        Assert.IsTrue(sheet.Rules.Count > 100, $"Expected rich stylesheet, got {sheet.Rules.Count} rules.");
        Assert.IsNotNull(sheet.Keyframes);
        var names = sheet.Keyframes!.Select(k => k.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var expected in new[] { "appear", "rise", "panel", "enter", "select", "scan" })
        {
            Assert.IsTrue(names.Contains(expected), $"Missing @keyframes '{expected}'.");
        }
    }

    [TestMethod]
    public void StudioArtProducesValidGpuVectorLayersForAllSurfaces()
    {
        var theme = StudioTheme.Find("mint");
        Assert.IsNotNull(StudioArt.Swatch(120, 47, theme, dark: true, progress: 1f));
        Assert.IsNotNull(StudioArt.Swatch(120, 47, theme, dark: false, progress: 0.4f));
        Assert.IsNotNull(StudioArt.Radar(82, 72, 0.5f, theme, dark: true));
        Assert.IsNotNull(StudioArt.DrawWave(400, 142, null, 0f, 0.25f, theme));
        var peaks = new float[74];
        peaks[10] = 0.5f;
        peaks[40] = 0.9f;
        Assert.IsNotNull(StudioArt.DrawWave(400, 142, peaks, 0.35f, 0.25f, theme));

        foreach (float level in new[] { 0f, 0.5f, 0.85f, 1f })
        {
            var meter = StudioArt.DrawMeter(300, 5, level, theme, dark: true);
            Assert.IsNotNull(meter);
            Assert.IsGreaterThan(0, meter!.Layers.Length);
        }

        var queue = new float[96];
        var rtt = new float[96];
        queue[^1] = 10f;
        rtt[^1] = 5f;
        var chart = StudioArt.DrawChart(320, 94, queue, rtt, 20f, 0.5f, theme, dark: true);
        Assert.IsNotNull(chart);
        Assert.AreEqual(3, chart!.Layers.Length);

        var matrix = new[]
        {
            new System.Collections.BitArray([true, false, true]),
            new System.Collections.BitArray([false, true, false]),
            new System.Collections.BitArray([true, true, true])
        };
        var qr = StudioArt.DrawQr(194, 194, matrix);
        Assert.IsNotNull(qr);
        Assert.AreEqual(2, qr!.Layers.Length);
    }

    [TestMethod]
    public void StudioReconcilerPreservesNodeIdentityAndUpdatesMetricsInPlace()
    {
        var arena = new NodeArena();
        var root = arena.CreateNode(ElementTag.Root, "Root");
        var reconciler = new StudioReconciler(arena, root);
        int counter = 1;

        StudioNode Build(string cls) => StudioNode.Div(cls,
            new StudioNode
            {
                Tag = ElementTag.Text,
                Key = "metric",
                MetricReader = () => $"{counter} ms"
            });

        reconciler.Commit(Build("app hue-mint"));
        var firstRoot = reconciler.RootNode;
        var metricNode = arena.GetTopology(firstRoot).FirstChild;
        Assert.AreEqual("1 ms", arena.GetText(metricNode));

        counter = 42;
        reconciler.RefreshMetrics();
        Assert.AreEqual("42 ms", arena.GetText(metricNode));

        reconciler.Commit(Build("app hue-iris light"));
        Assert.AreEqual(firstRoot, reconciler.RootNode, "Theme switch must preserve NodeId so CSS transitions continue.");
        Assert.AreEqual(metricNode, arena.GetTopology(firstRoot).FirstChild);

        reconciler.Dispose();
        Assert.IsFalse(arena.IsAlive(firstRoot));
    }

    [TestMethod]
    public void SliderContinuesDraggingAfterValueChangeRebuildsTheTree()
    {
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "Host");
        var reconciler = new StudioReconciler(arena, hostRoot);
        var layout = new FlexLayoutEngine();
        double value = 50;
        int changes = 0;

        StudioNode Build()
        {
            var slider = StudioControls.Slider(0, 100, value, next =>
            {
                value = next;
                changes++;
            });
            return new StudioNode
            {
                Tag = ElementTag.Div,
                Class = "AudioRelaySharpRoot",
                InlineStyle = new StyleDeclaration
                {
                    WidthLength = CssLength.Px(400),
                    HeightLength = CssLength.Px(40)
                },
                Children = { slider }
            };
        }

        StyleResolver.AddGlobalStyleSheet(arena, StudioStyle.Sheet);
        try
        {
            reconciler.Commit(Build());
            StyleResolver.ResolveDirtyTree(arena, hostRoot);
            layout.ComputeLayout(arena, hostRoot, 400f, 40f);

            var sliderNode = arena.GetTopology(reconciler.RootNode).FirstChild;
            var trackNode = arena.GetTopology(sliderNode).FirstChild;
            Assert.IsGreaterThan(0f, arena.GetBoxModel(trackNode).BorderBox.Width);

            var down = new RoutedEvent(EventKind.PointerDown, sliderNode)
            {
                PointerId = 7,
                PointerX = 100f,
                PointerY = 20f
            };
            arena.DispatchEvent(down);
            Assert.AreEqual(1, changes);
            Assert.AreEqual(25d, value);

            reconciler.Commit(Build());
            StyleResolver.ResolveDirtyTree(arena, hostRoot);
            layout.ComputeLayout(arena, hostRoot, 400f, 40f);

            var move = new RoutedEvent(EventKind.PointerMove, sliderNode)
            {
                PointerId = 7,
                PointerX = 300f,
                PointerY = 20f
            };
            arena.DispatchEvent(move);

            Assert.AreEqual(2, changes);
            Assert.AreEqual(75d, value);
        }
        finally
        {
            StyleResolver.RemoveGlobalStyleSheet(arena, StudioStyle.Sheet);
            reconciler.Dispose();
        }
    }

    [TestMethod]
    public void OpenSelectMenuOverlaysWithoutIncreasingWrapperHeight()
    {
        var arena = new NodeArena();
        var hostRoot = arena.CreateNode(ElementTag.Root, "Host");
        var reconciler = new StudioReconciler(arena, hostRoot);
        var layout = new FlexLayoutEngine();
        var select = StudioControls.Select(
            "device",
            ["关闭", "默认麦克风", "系统播放声音"],
            selectedIndex: 0,
            isOpen: true,
            disabled: false,
            toggleOpen: static () => { },
            selectIndex: static _ => { });

        StyleResolver.AddGlobalStyleSheet(arena, StudioStyle.Sheet);
        try
        {
            reconciler.Commit(new StudioNode
            {
                Tag = ElementTag.Div,
                Class = "AudioRelaySharpRoot",
                InlineStyle = new StyleDeclaration
                {
                    WidthLength = CssLength.Px(400),
                    HeightLength = CssLength.Px(240)
                },
                Children = { select }
            });
            StyleResolver.ResolveDirtyTree(arena, hostRoot);
            layout.ComputeLayout(arena, hostRoot, 400f, 240f);

            var wrapper = arena.GetTopology(reconciler.RootNode).FirstChild;
            var menu = arena.GetTopology(wrapper).LastChild;
            Assert.AreEqual(40f, arena.GetBoxModel(wrapper).BorderBox.Height, 0.1f);
            Assert.IsGreaterThan(40f, arena.GetBoxModel(menu).BorderBox.Height);
        }
        finally
        {
            StyleResolver.RemoveGlobalStyleSheet(arena, StudioStyle.Sheet);
            reconciler.Dispose();
        }
    }

    [TestMethod]
    public void StudioMountsSwitchesTabsThemesAndSheetsHeadlessly()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var profile = new Profile(dir.FullName);
            using var engine = new RelayEngine(profile, new FakeAudioBackend());
            var platform = new TestStudioPlatform();
            var host = new StudioHost(engine) { PlatformServices = platform };
            var scheduler = new ReactiveScheduler();
            using var scope = scheduler.EnterScope();
            var arena = new NodeArena();
            var root = arena.CreateNode(ElementTag.Root, "Root");
            using var studio = new Studio(host);
            studio.Mount(arena, root);

            Assert.IsGreaterThan(20, arena.ActiveCount);
            studio.SelectTab(1);
            studio.SelectTab(2);
            studio.SetThemeKey("iris");
            studio.SetDarkMode(false);
            studio.OpenSheet("quality");
            studio.OpenSheet("modes");
            studio.OpenSheet("buffer");
            studio.OpenSheet("usb");
            studio.OpenSheet("");
            platform.Drain();

            var layout = new FlexLayoutEngine();
            StyleResolver.ResolveDirtyTree(arena, root);
            layout.ComputeLayout(arena, root, 1100f, 744f);
            Assert.IsGreaterThan(0f, arena.GetBoxModel(studio.RootNode).BorderBox.Width);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private sealed class TestStudioPlatform : IStudioPlatformServices
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _queue = new();
        private static readonly WowUI.Platform.Abstractions.InMemoryClipboard s_clipboard = new();

        public void Drain()
        {
            while (_queue.TryDequeue(out var action)) action();
        }

        public WowUI.Platform.Abstractions.IClipboard Clipboard => s_clipboard;
        public Task<bool> LaunchUriAsync(Uri uri) => Task.FromResult(false);
        public void Post(Action action) => _queue.Enqueue(action);
        public void RequestFrame() { }
        public bool IsVisible => true;
        public bool PrefersReducedMotion => false;
        public float ViewportWidth => 1100f;
        public float ViewportHeight => 744f;
        public float ScaleFactor => 1f;
        public string PlatformName => "Test";
        public string RendererName => "Headless";
        public bool HasBackButton => false;
        public event Action? BackRequested { add { } remove { } }
        public event Action? FrameCompleted { add { } remove { } }
        public WowUI.Platform.Abstractions.IWindowChromeController? Chrome => null;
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
        public WowUI.Rendering.Abstractions.RenderFramePipeline? Pipeline => null;
        public IDisposable SubscribeWindowState(Action handler) => new StudioCallbackDisposable(() => { });
        public IDisposable SubscribeFocusExit(Action handler) => new StudioCallbackDisposable(() => { });
        public void SetWindowMaximizedHitRect(Func<LayoutRect?>? provider) { }
    }

    private sealed class FakeAudioBackend : IAudioBackend
    {
        public string Name => "Fake";
        public IReadOnlyList<Device> Devices() => [new("in:default", "Default mic", true), new("out:default", "Default speaker", false)];
        public IDisposable Open(bool capture, string id, string peer, AudioRing ring, Action<string> error)
            => throw new NotSupportedException();
    }
}
