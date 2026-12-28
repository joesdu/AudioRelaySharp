using WowUI.Style;

namespace Relay;

/// <summary>
/// GPU vector-path renderer implementing every custom-painted surface of AudioRelaySharp:
/// brand mark, 9-layer animated swatch preview, radar pulse, 13-layer audio waveform,
/// 70-segment level meter, scrolling dual-series latency chart, and pixel-grid QR code.
/// </summary>
public static class StudioArt
{
    private static uint Ink(StudioTheme.Rgb rgb, float alpha = 1f)
    {
        byte a = (byte)Math.Clamp((int)MathF.Round(alpha * 255f), 0, 255);
        return ((uint)a << 24) | ((uint)rgb.R << 16) | ((uint)rgb.G << 8) | rgb.B;
    }

    private static uint Rgb(byte r, byte g, byte b, byte a = 255)
        => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    private static VectorPathLayer StrokedPath(
        VectorPath path,
        float vw,
        float vh,
        uint colorRgba,
        float strokeWidth,
        VectorStrokeCap cap = VectorStrokeCap.Butt)
        => new(
            Path: path,
            ViewBoxWidth: vw,
            ViewBoxHeight: vh,
            FillRgba: 0u,
            UseCurrentColorForFill: false,
            StrokeRgba: colorRgba,
            UseCurrentColorForStroke: false,
            StrokeWidth: strokeWidth,
            StrokeCap: cap,
            StrokeJoin: VectorStrokeJoin.Round);

    private static VectorPathLayer FilledPath(VectorPath path, float vw, float vh, uint colorRgba)
        => new(
            Path: path,
            ViewBoxWidth: vw,
            ViewBoxHeight: vh,
            FillRgba: colorRgba,
            UseCurrentColorForFill: false,
            StrokeRgba: 0u,
            UseCurrentColorForStroke: false,
            StrokeWidth: 0f);

    private static VectorPath BuildPolyline(ReadOnlySpan<(float X, float Y)> points)
    {
        var b = VectorPath.CreateBuilder(points.Length);
        b.MoveTo(points[0].X, points[0].Y);
        for (int i = 1; i < points.Length; i++)
            b.LineTo(points[i].X, points[i].Y);
        return b.Build();
    }

    private static VectorPath BuildRect(float x, float y, float w, float h)
    {
        var b = VectorPath.CreateBuilder(5);
        b.MoveTo(x, y);
        b.LineTo(x + w, y);
        b.LineTo(x + w, y + h);
        b.LineTo(x, y + h);
        b.Close();
        return b.Build();
    }

    internal static StudioNode Mark(StudioTheme theme)
    {
        var color = Ink(theme.Signal);
        return StudioNode.Surface("brandmark", (w, h) =>
        {
            ReadOnlySpan<float> heights = [0.20f, 0.52f, 0.88f, 0.38f, 0.68f, 0.22f];
            var b = VectorPath.CreateBuilder(heights.Length * 2);
            float mid = h * 0.5f;
            for (int i = 0; i < heights.Length; i++)
            {
                float barH = mid * heights[i];
                float x = (i + 0.5f) * w / heights.Length;
                b.MoveTo(x, mid - barH);
                b.LineTo(x, mid + barH);
            }
            return new NodeVectorPathSpec(StrokedPath(b.Build(), w, h, color, 3.4f, VectorStrokeCap.Round));
        });
    }

    internal static NodeVectorPathSpec? Swatch(float w, float h, StudioTheme theme, bool dark, float progress)
    {
        if (w < 1f || h < 1f) return null;
        Span<(float X, float Y)> points = stackalloc (float, float)[57];
        var accent = theme.Accent(dark);
        float phase = theme.Signal.R / 95f;
        float sweep = 1.55f * progress - 0.26f;
        bool showPulse = sweep is > 0f and < 1f;
        var layers = new VectorPathLayer[9 + (showPulse ? 2 : 0)];
        int li = 0;
        (float X, float Y) pulsePt = default;

        for (int j = 8; j >= 0; j--)
        {
            float layer = j / 8f;
            for (int i = 0; i < points.Length; i++)
            {
                float x = i / (points.Length - 1f);
                float d = (x - sweep) * 8f;
                float pulse = progress is > 0f and < 1f ? MathF.Exp(-d * d) : 0f;
                float y = MathF.Sin(8.5f * x + phase - 1.7f * layer)
                    + 0.46f * MathF.Cos(16f * x - phase - 2.3f * layer);
                points[i] = (x * w, h * (0.47f + 0.18f * layer + (0.167f + 0.055f * pulse) * y - 0.09f * pulse));
            }
            if (j == 0 && showPulse)
            {
                pulsePt = points[(int)MathF.Round(sweep * (points.Length - 1))];
            }
            var shade = accent.Blend(theme.Companion(dark), layer);
            float alpha = j == 0 ? 0.98f : 0.58f - 0.43f * layer;
            float stroke = j == 0 ? 2.2f : 1.2f;
            layers[li++] = StrokedPath(BuildPolyline(points), w, h, Ink(shade, alpha), stroke, VectorStrokeCap.Round);
        }

        if (showPulse)
        {
            layers[li++] = FilledPath(VectorPath.CreateCircleArc(pulsePt.X, pulsePt.Y, 7f, 0f, 360f), w, h, Ink(accent, 0.18f));
            layers[li] = FilledPath(VectorPath.CreateCircleArc(pulsePt.X, pulsePt.Y, 3f, 0f, 360f), w, h, Ink(accent));
        }

        return new NodeVectorPathSpec(layers);
    }

    internal static NodeVectorPathSpec? Radar(float w, float h, float progress, StudioTheme theme, bool dark)
    {
        if (w < 1f || h < 1f) return null;
        float cx = w * 0.5f, cy = h * 0.5f;
        var accent = theme.Accent(dark);
        float pulse = MathF.Sin(progress * MathF.PI);
        var layers = new List<VectorPathLayer>(8);

        for (int i = 3; i > 0; i--)
            layers.Add(FilledPath(VectorPath.CreateCircleArc(cx, cy, i * 11f, 0f, 360f), w, h, Ink(accent, 0.08f)));

        if (pulse > 0f)
        {
            layers.Add(FilledPath(VectorPath.CreateCircleArc(cx, cy, 5f + 30f * progress, 0f, 360f), w, h, Ink(accent, 0.14f * pulse)));
            float angle = progress * MathF.Tau - MathF.PI * 0.5f;
            var lb = VectorPath.CreateBuilder(2);
            lb.MoveTo(cx, cy);
            lb.LineTo(cx + 32f * MathF.Cos(angle), cy + 32f * MathF.Sin(angle));
            layers.Add(StrokedPath(lb.Build(), w, h, Ink(accent, 0.68f * pulse), 1.2f, VectorStrokeCap.Round));
        }

        layers.Add(FilledPath(VectorPath.CreateCircleArc(cx, cy, 6f + 1.5f * pulse, 0f, 360f), w, h, Ink(accent)));
        layers.Add(FilledPath(VectorPath.CreateCircleArc(cx + 22f, cy - 13f, 3f + pulse, 0f, 360f), w, h, Ink(theme.Companion(dark))));
        layers.Add(FilledPath(VectorPath.CreateCircleArc(cx - 17f, cy + 10f, 2f + pulse, 0f, 360f), w, h, Ink(accent, 0.8f)));
        return new NodeVectorPathSpec(layers.ToArray());
    }

    // Quantize foreground bar alphas into 6 buckets to keep GPU vector layer count ultra low while staying visually identical.
    internal static NodeVectorPathSpec? DrawWave(float w, float h, float[]? history, float fraction, float phase, StudioTheme theme)
    {
        if (w < 1f || h < 1f) return null;
        float mid = h * 0.51f, top = h * 0.39f;
        float swell = 0.72f * MathF.Sin(phase * 17f), bend = phase * 11f;
        int segments = Math.Clamp((int)(w / 5f), 48, 104);
        Span<(float X, float Y)> points = stackalloc (float, float)[segments + 1];
        Span<float> envelope = stackalloc float[segments + 1];
        for (int i = 0; i <= segments; i++)
        {
            float u = (float)i / segments;
            float s = MathF.Sin(u * MathF.PI);
            envelope[i] = top * s * s;
        }

        const int carrierLayers = 13;
        const int alphaBuckets = 6;
        var layers = new List<VectorPathLayer>(carrierLayers + alphaBuckets);

        for (int j = carrierLayers - 1; j >= 0; j--)
        {
            float t = j / (carrierLayers - 1f);
            uint color = Ink(theme.Signal.Blend(theme.Echo, t), 0.20f + 0.55f * MathF.Pow(1f - t, 4f));
            for (int i = 0; i <= segments; i++)
            {
                float u = (float)i / segments;
                float offset = 0.76f * MathF.Sin(13f * u - 2.4f + t * 3.4f + swell)
                    + 0.26f * MathF.Sin(27f * u - 5f * t - bend)
                    + 0.10f * MathF.Cos(36f * u + t * 5f + phase * 23f);
                points[i] = (u * w, mid + envelope[i] * offset);
            }
            layers.Add(StrokedPath(BuildPolyline(points), w, h, color, 1.2f, VectorStrokeCap.Round));
        }

        int bars = Math.Clamp((int)(w / 6f), 10, 96);
        var highlight = theme.Signal.Blend(new(0xffffff), 0.17f);
        var bucketBuilders = new VectorPathBuilder?[alphaBuckets];
        for (int i = 0; i < bars; i++)
        {
            float u = (i + 0.5f) / bars;
            float edge = MathF.Sin(MathF.PI * u);
            float amp;
            if (history == null)
            {
                amp = edge * edge * (0.17f + 0.66f * MathF.Abs(MathF.Sin(9.3f * u + swell) *
                    MathF.Cos(53f * u + phase * 14f)) + 0.09f * MathF.Sin(i * 3.1f + phase * 37f));
            }
            else
            {
                float index = u * (history.Length - 2) + fraction;
                int k = Math.Clamp((int)index, 0, history.Length - 2);
                amp = history[k] + (history[k + 1] - history[k]) * (index - k);
            }
            float x = u * w, barH = 0.4f + top * amp * 0.86f;
            int bucket = Math.Clamp((int)(edge * alphaBuckets), 0, alphaBuckets - 1);
            var builder = bucketBuilders[bucket] ??= VectorPath.CreateBuilder(32);
            builder.MoveTo(x, mid - barH);
            builder.LineTo(x, mid + barH);
        }

        for (int bi = 0; bi < alphaBuckets; bi++)
        {
            if (bucketBuilders[bi] is not { } builder) continue;
            float edgeRep = (bi + 0.5f) / alphaBuckets;
            layers.Add(StrokedPath(builder.Build(), w, h, Ink(highlight, 0.38f + 0.6f * edgeRep), 2.2f, VectorStrokeCap.Round));
        }

        return new NodeVectorPathSpec(layers.ToArray());
    }

    internal static NodeVectorPathSpec? DrawMeter(float w, float h, float peak, StudioTheme theme, bool dark)
    {
        if (w < 1f || h < 1f) return null;
        const int count = 70;
        float segW = w / count;
        int on = Math.Clamp((int)MathF.Ceiling(peak * count), 0, count);
        int normal = Math.Min(on, 55), amber = Math.Min(on, 65);

        void AppendRects(VectorPathBuilder builder, int start, int end)
        {
            for (int i = start; i < end; i++)
            {
                float x = i * segW;
                float rw = Math.Max(1f, segW - 2f);
                builder.MoveTo(x, 0f);
                builder.LineTo(x + rw, 0f);
                builder.LineTo(x + rw, h);
                builder.LineTo(x, h);
                builder.Close();
            }
        }

        var layers = new List<VectorPathLayer>(4);
        if (normal > 0)
        {
            var b = VectorPath.CreateBuilder(normal * 5);
            AppendRects(b, 0, normal);
            layers.Add(FilledPath(b.Build(), w, h, Ink(theme.Accent(dark))));
        }
        if (amber > normal)
        {
            var b = VectorPath.CreateBuilder((amber - normal) * 5);
            AppendRects(b, normal, amber);
            layers.Add(FilledPath(b.Build(), w, h, Rgb(244, 194, 99)));
        }
        if (on > amber)
        {
            var b = VectorPath.CreateBuilder((on - amber) * 5);
            AppendRects(b, amber, on);
            layers.Add(FilledPath(b.Build(), w, h, Rgb(250, 119, 102)));
        }
        if (count > on)
        {
            var b = VectorPath.CreateBuilder((count - on) * 5);
            AppendRects(b, on, count);
            layers.Add(FilledPath(b.Build(), w, h, dark ? Rgb(56, 67, 81) : Rgb(205, 219, 224)));
        }

        return new NodeVectorPathSpec(layers.ToArray());
    }

    internal static NodeVectorPathSpec? DrawChart(float w, float h, float[]? queue, float[] rtt, float limit, float shift, StudioTheme theme, bool dark)
    {
        if (w < 1f || h < 1f) return null;
        uint grid = dark ? Rgb(56, 71, 85) : Rgb(217, 225, 231);
        var gb = VectorPath.CreateBuilder(10);
        for (int i = 0; i <= 4; i++)
        {
            float y = h * i / 4f;
            gb.MoveTo(0f, y);
            gb.LineTo(w, y);
        }

        var layers = new List<VectorPathLayer>(3)
        {
            StrokedPath(gb.Build(), w, h, grid, 1.2f)
        };

        VectorPath Trace(float[] values)
        {
            Span<(float X, float Y)> points = stackalloc (float, float)[values.Length];
            float dx = w / (values.Length - 2);
            for (int i = 0; i < points.Length; i++)
                points[i] = ((i - shift) * dx, 3f + (h - 6f) * (1f - values[i] / MathF.Max(1f, limit)));
            return BuildPolyline(points);
        }

        if (queue != null)
            layers.Add(StrokedPath(Trace(queue), w, h, Ink(theme.Accent(dark)), 2.2f, VectorStrokeCap.Round));
        layers.Add(StrokedPath(Trace(rtt), w, h, Ink(theme.Companion(dark)), 2.2f, VectorStrokeCap.Round));
        return new NodeVectorPathSpec(layers.ToArray());
    }

    internal static NodeVectorPathSpec? DrawQr(float w, float h, System.Collections.BitArray[] matrix)
    {
        if (w < 1f || h < 1f || matrix.Length == 0) return null;
        int cell = (int)(Math.Min(w, h) / matrix.Length);
        if (cell == 0) return null;
        float x0 = MathF.Round((w - cell * matrix.Length) * 0.5f);
        float y0 = MathF.Round((h - cell * matrix.Length) * 0.5f);

        var bg = FilledPath(BuildRect(0f, 0f, w, h), w, h, Rgb(255, 255, 255));
        var modules = VectorPath.CreateBuilder(matrix.Length * 12);
        for (int y = 0; y < matrix.Length; y++)
        {
            for (int x = 0; x < matrix.Length;)
            {
                if (!matrix[y][x]) { x++; continue; }
                int start = x;
                while (x < matrix.Length && matrix[y][x]) x++;
                float rx = x0 + start * cell;
                float ry = y0 + y * cell;
                float rw = (x - start) * cell;
                modules.MoveTo(rx, ry);
                modules.LineTo(rx + rw, ry);
                modules.LineTo(rx + rw, ry + cell);
                modules.LineTo(rx, ry + cell);
                modules.Close();
            }
        }
        var fg = FilledPath(modules.Build(), w, h, Rgb(4, 22, 28));
        return new NodeVectorPathSpec(bg, fg);
    }
}
