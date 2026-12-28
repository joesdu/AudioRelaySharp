using System.Diagnostics;
using WowUI.Style;

namespace Relay;

/// <summary>
/// Frame-clock-driven canvas repaint scheduler for AudioRelaySharp.
/// Updates only <see cref="VectorPathTable"/> (<c>DirtyFlags.Paint</c>) with zero DOM rebuilds or relayout.
/// </summary>
public sealed class StudioMotion : IDisposable
{
    private readonly List<(StudioNodeRef Ref, Func<float, float, NodeVectorPathSpec?> Paint)> _surfaces = [];
    private readonly StudioNodeRef _waveRef = new();
    private readonly float[] _peaks = new float[74];
    private const int ColumnMs = 50;
    private const float SweepMs = 540f;

    private IStudioPlatformServices? _platform;
    private StudioReconciler? _reconciler;
    private Func<float>? _source;
    private StudioNodeRef? _previewRef;
    private float _pendingPeak;
    private long _sampleAt;
    private long _requestedAt;
    private Timer? _pace;
    private bool _scheduled;
    private bool _reduced;
    private bool _initialized;
    private long _previewStarted;

    internal StudioTheme Theme { get; private set; } = StudioTheme.All[0];
    internal bool Dark { get; private set; } = true;
    public bool Reduced => _reduced || _platform?.PrefersReducedMotion == true;
    public bool Visible => _platform?.IsVisible ?? true;

    public void Mount(IStudioPlatformServices platform, StudioReconciler reconciler)
    {
        if (_platform != null) _platform.FrameCompleted -= OnFrame;
        _platform = platform;
        _reconciler = reconciler;
        platform.EnableOverlayScrollbar();
        platform.FrameCompleted += OnFrame;
    }

    public void Dispose()
    {
        if (_platform != null) _platform.FrameCompleted -= OnFrame;
        _platform = null;
        _reconciler = null;
        _pace?.Dispose();
        _pace = null;
        _scheduled = false;
        _surfaces.Clear();
        _source = null;
    }

    internal void Begin(bool reduceMotion, StudioTheme theme, bool dark)
    {
        _reduced = reduceMotion;
        if (Reduced) _previewStarted = 0;
        else if (_initialized && (theme != Theme || Dark != dark)) _previewStarted = Environment.TickCount64;
        Theme = theme;
        Dark = dark;
        _initialized = true;
        _previewRef = null;
        _surfaces.Clear();
    }

    internal StudioNode Preview(StudioTheme item)
    {
        if (item != Theme || _previewStarted == 0 || Environment.TickCount64 - _previewStarted >= SweepMs)
        {
            return StudioNode.Surface("swatch-art", (w, h) => StudioArt.Swatch(w, h, item, Dark, 1f));
        }

        _previewRef = new StudioNodeRef();
        Func<float, float, NodeVectorPathSpec?> paint = (w, h) =>
        {
            float progress = Math.Clamp((Environment.TickCount64 - _previewStarted) / SweepMs, 0f, 1f);
            if (progress >= 1f) _previewStarted = 0;
            return StudioArt.Swatch(w, h, item, Dark, progress);
        };
        _surfaces.Add((_previewRef, paint));
        return StudioNode.Surface("swatch-art", paint, _previewRef, dynamic: true);
    }

    public StudioNode Canvas(string cls, Func<float, float, NodeVectorPathSpec?> draw)
    {
        var nodeRef = new StudioNodeRef();
        _surfaces.Add((nodeRef, draw));
        return StudioNode.Surface(cls, draw, nodeRef, dynamic: true);
    }

    public StudioNode Wave(Func<float>? peak)
    {
        if ((_source == null) != (peak == null)) Reset();
        _source = peak;
        _surfaces.Add((_waveRef, DrawWave));
        return StudioNode.Surface("wave", DrawWave, _waveRef, dynamic: true);
    }

    private void Reset()
    {
        Array.Clear(_peaks);
        _pendingPeak = 0f;
        _sampleAt = 0;
    }

    private void Record()
    {
        if (_source == null) return;
        long now = Environment.TickCount64;
        if (_sampleAt == 0 || now - _sampleAt > 500)
        {
            Reset();
            _sampleAt = now;
        }
        _pendingPeak = Math.Max(_pendingPeak, _source());
        int steps = (int)((now - _sampleAt) / ColumnMs);
        if (steps < 1) return;
        _sampleAt += steps * ColumnMs;
        if (steps >= _peaks.Length)
        {
            _peaks.AsSpan().Fill(_pendingPeak);
        }
        else
        {
            Array.Copy(_peaks, steps, _peaks, 0, _peaks.Length - steps);
            _peaks.AsSpan(^steps..).Fill(_pendingPeak);
        }
        _pendingPeak = 0f;
    }

    private NodeVectorPathSpec? DrawWave(float w, float h)
    {
        long now = Environment.TickCount64;
        float phase = Reduced ? 0f : (now % 120000) * (MathF.Tau / 120000f);
        float fraction = Reduced ? 1f : Math.Clamp((now - _sampleAt) / (float)ColumnMs, 0f, 1f);
        return StudioArt.DrawWave(w, h, _source == null ? null : _peaks, fraction, phase, Theme);
    }

    private void OnFrame()
    {
        if (_scheduled || _surfaces.Count == 0 || Reduced || !Visible || _platform is not { } platform) return;
        double elapsed = Stopwatch.GetElapsedTime(_requestedAt).TotalMilliseconds;
        if (elapsed < 6.5)
        {
            _scheduled = true;
            _pace ??= new Timer(_ => platform.Post(Resume));
            _pace.Change(Math.Max(1, (int)Math.Round(1000d / 60 - elapsed)), Timeout.Infinite);
            return;
        }
        Repaint();
    }

    private void Resume()
    {
        _scheduled = false;
        if (!Reduced && Visible) Repaint();
    }

    public void SlowTick()
    {
        if (Reduced && Visible) Repaint();
    }

    private void Repaint()
    {
        if (_reconciler is not { } reconciler || _platform is not { } platform) return;
        _requestedAt = Stopwatch.GetTimestamp();
        bool any = false;
        for (int i = 0; i < _surfaces.Count; i++)
        {
            var (nodeRef, paint) = _surfaces[i];
            if (nodeRef == _previewRef && _previewStarted == 0) continue;
            if (nodeRef.Current.IsNone || nodeRef.Arena == null || !nodeRef.Arena.IsAlive(nodeRef.Current)) continue;
            if (nodeRef == _waveRef)
            {
                if (Reduced && _source == null) continue;
                Record();
            }
            reconciler.RepaintCanvas(nodeRef.Current, paint);
            any = true;
        }
        if (any) platform.RequestFrame();
    }
}
