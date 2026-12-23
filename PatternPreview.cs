using System.Windows;
using System.Windows.Media;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;

namespace HatchPatternViewer;

public sealed class PatternPreview : FrameworkElement
{
    private const int MaxFamiliesPerPattern = 20_000;
    private const int MaxDashCyclesPerLine = 10_000;
    private const int MaxDrawnSegments = 50_000;
    private const double MaxPreviewScale = 200;
    private PatternPreviewCache.PreviewKey? _pendingKey;
    private double _effectiveScale = double.NaN;

    public static readonly DependencyProperty PatternProperty =
        DependencyProperty.Register(nameof(Pattern), typeof(HatchPattern), typeof(PatternPreview),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ScaleProperty =
        DependencyProperty.Register(nameof(Scale), typeof(double), typeof(PatternPreview),
            new FrameworkPropertyMetadata(12d, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FallbackTextProperty =
        DependencyProperty.Register(nameof(FallbackText), typeof(string), typeof(PatternPreview),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(PatternPreview),
            new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));

    public HatchPattern? Pattern
    {
        get => (HatchPattern?)GetValue(PatternProperty);
        set => SetValue(PatternProperty, value);
    }

    public double Scale
    {
        get => (double)GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    public string FallbackText
    {
        get => (string)GetValue(FallbackTextProperty);
        set => SetValue(FallbackTextProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public event Action<double>? RenderedScaleChanged;

    internal static void Prerender(
        HatchPattern pattern,
        double width,
        double height,
        double scale,
        Action<PatternPreviewResult>? completed = null)
    {
        var key = PatternPreviewCache.PreviewKey.Create(pattern, width, height, scale);
        PatternPreviewCache.Start(key, completed);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        base.OnRender(drawingContext);

        var bounds = new Rect(RenderSize);
        var clip = PreviewClipGeometry.Create(bounds, CornerRadius);
        var borderPen = new Pen(new SolidColorBrush(Color.FromRgb(218, 225, 233)), 1);
        drawingContext.DrawGeometry(Brushes.White, borderPen, clip);
        drawingContext.PushClip(clip);
        try
        {
            RenderPreview(drawingContext, bounds);
        }
        finally
        {
            drawingContext.Pop();
        }
    }

    private void RenderPreview(DrawingContext drawingContext, Rect bounds)
    {
        if (Pattern is not { Lines.Count: > 0 } pattern || ActualWidth < 2 || ActualHeight < 2)
        {
            DrawCenteredText(drawingContext, string.IsNullOrWhiteSpace(FallbackText) ? "No preview available" : FallbackText, bounds);
            return;
        }

        var key = PatternPreviewCache.PreviewKey.Create(pattern, ActualWidth, ActualHeight,
            Math.Clamp(Scale, 0.1, 200));
        if (PatternPreviewCache.TryGet(key, out var cached))
        {
            _pendingKey = null;
            if (cached.Error is not null)
            {
                DrawCenteredText(drawingContext, cached.Error, bounds);
                return;
            }

            if (cached.Drawing is not null)
            {
                SetEffectiveScale(cached.EffectiveScale);
                drawingContext.DrawDrawing(cached.Drawing);
                return;
            }
        }

        RequestPreview(key);
        DrawCenteredText(drawingContext, "Preparing preview…", bounds);
    }

    private void RequestPreview(PatternPreviewCache.PreviewKey key)
    {
        if (_pendingKey == key)
        {
            return;
        }

        _pendingKey = key;
        PatternPreviewCache.Start(key, _ => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_pendingKey == key)
            {
                _pendingKey = null;
                InvalidateVisual();
            }
        })));
    }

    internal static PatternPreviewResult CreateDrawing(HatchPattern pattern, int width, int height, double scale)
    {
        var effectiveScale = Math.Clamp(scale, 0.1, MaxPreviewScale);
        while (true)
        {
            var result = CreateDrawingAtScale(pattern, width, height, effectiveScale);
            if (result.Error is null || effectiveScale >= MaxPreviewScale)
            {
                return result;
            }

            effectiveScale = Math.Min(MaxPreviewScale, effectiveScale * 2);
        }
    }

    private static PatternPreviewResult CreateDrawingAtScale(HatchPattern pattern, int width, int height, double scale)
    {
        var halfWidth = width / (2 * scale);
        var halfHeight = height / (2 * scale);
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(45, 54, 66)), 1);
        pen.Freeze();
        var group = new DrawingGroup();
        var drawnSegments = 0;
        var canRender = true;
        using (var groupContext = group.Open())
        {
            foreach (var hatchLine in pattern.Lines)
            {
                if (!DrawLineFamily(groupContext, hatchLine, pen, scale, width, height,
                        halfWidth, halfHeight, ref drawnSegments))
                {
                    canRender = false;
                    break;
                }
            }
        }

        if (!canRender)
        {
            return new PatternPreviewResult(null,
                $"Pattern remains too dense at the maximum preview scale ({MaxPreviewScale:0} px/u).",
                drawnSegments, scale, 0);
        }

        group.Freeze();
        return new PatternPreviewResult(group, null, drawnSegments, scale, 0);
    }

    private void SetEffectiveScale(double effectiveScale)
    {
        if (Math.Abs(_effectiveScale - effectiveScale) < 0.01)
        {
            return;
        }

        _effectiveScale = effectiveScale;
        RenderedScaleChanged?.Invoke(effectiveScale);
    }

    private static bool DrawLineFamily(
        DrawingContext context,
        HatchLine hatchLine,
        Pen pen,
        double scale,
        double width,
        double height,
        double halfWidth,
        double halfHeight,
        ref int drawnSegments)
    {
        var radians = hatchLine.AngleDegrees * Math.PI / 180;
        var ux = Math.Cos(radians);
        var uy = Math.Sin(radians);
        var nx = -uy;
        var ny = ux;
        var originNormal = nx * hatchLine.OriginX + ny * hatchLine.OriginY;
        var normalSpacing = hatchLine.DeltaY;
        var normalExtent = Math.Abs(nx) * halfWidth + Math.Abs(ny) * halfHeight;
        var firstIndex = 0d;
        var lastIndex = 0d;

        if (normalSpacing != 0)
        {
            var first = (-normalExtent - originNormal) / normalSpacing;
            var last = (normalExtent - originNormal) / normalSpacing;
            firstIndex = Math.Ceiling(Math.Min(first, last));
            lastIndex = Math.Floor(Math.Max(first, last));
        }

        if (!double.IsFinite(firstIndex) || !double.IsFinite(lastIndex) || lastIndex < firstIndex)
        {
            return true;
        }

        var familyCount = lastIndex - firstIndex + 1;
        if (!double.IsFinite(familyCount) || familyCount > MaxFamiliesPerPattern)
        {
            return false;
        }

        for (var index = firstIndex; index <= lastIndex; index++)
        {
            var normal = originNormal + index * normalSpacing;
            var baseX = nx * normal;
            var baseY = ny * normal;
            if (!ClipLine(baseX, baseY, ux, uy, halfWidth, halfHeight, out var start, out var end))
            {
                continue;
            }

            var familyOrigin = hatchLine.GetFamilyOrigin(index);
            var dashStart = familyOrigin.X * ux + familyOrigin.Y * uy;
            if (!DrawDashes(context, pen, scale, width, height, baseX, baseY, ux, uy, start, end,
                    dashStart, hatchLine.DashLengths, ref drawnSegments))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DrawDashes(
        DrawingContext context,
        Pen pen,
        double scale,
        double width,
        double height,
        double baseX,
        double baseY,
        double ux,
        double uy,
        double start,
        double end,
        double dashStart,
        IReadOnlyList<double> dashes,
        ref int drawnSegments)
    {
        if (dashes.Count == 0)
        {
            return DrawSegment(context, pen, scale, width, height, baseX, baseY, ux, uy, start, end, ref drawnSegments);
        }

        var period = dashes.Sum(Math.Abs);
        if (period <= 0 || !double.IsFinite(period))
        {
            return DrawSegment(context, pen, scale, width, height, baseX, baseY, ux, uy, start, end, ref drawnSegments);
        }

        var firstCycle = Math.Floor((start - dashStart) / period) - 1;
        var lastCycle = Math.Ceiling((end - dashStart) / period) + 1;
        var cycleCount = lastCycle - firstCycle + 1;
        if (!double.IsFinite(cycleCount) || cycleCount > MaxDashCyclesPerLine)
        {
            return false;
        }

        for (var cycle = firstCycle; cycle <= lastCycle; cycle++)
        {
            var position = dashStart + cycle * period;
            foreach (var dash in dashes)
            {
                var length = Math.Abs(dash);
                if (dash > 0)
                {
                    var segmentStart = Math.Max(start, position);
                    var segmentEnd = Math.Min(end, position + length);
                    if (segmentEnd > segmentStart)
                    {
                        if (!DrawSegment(context, pen, scale, width, height, baseX, baseY, ux, uy,
                                segmentStart, segmentEnd, ref drawnSegments))
                        {
                            return false;
                        }
                    }
                }
                else if (dash == 0 && position >= start && position <= end)
                {
                    if (++drawnSegments > MaxDrawnSegments)
                    {
                        return false;
                    }
                    var point = ToScreen(baseX + ux * position, baseY + uy * position, scale, width, height);
                    context.DrawEllipse(pen.Brush, null, point, 1.1, 1.1);
                }

                position += length;
            }
        }

        return true;
    }

    private static bool DrawSegment(
        DrawingContext context,
        Pen pen,
        double scale,
        double width,
        double height,
        double baseX,
        double baseY,
        double ux,
        double uy,
        double start,
        double end,
        ref int drawnSegments)
    {
        if (++drawnSegments > MaxDrawnSegments)
        {
            return false;
        }

        var first = ToScreen(baseX + ux * start, baseY + uy * start, scale, width, height);
        var last = ToScreen(baseX + ux * end, baseY + uy * end, scale, width, height);
        context.DrawLine(pen, first, last);
        return true;
    }

    private static bool ClipLine(
        double x,
        double y,
        double ux,
        double uy,
        double halfWidth,
        double halfHeight,
        out double start,
        out double end)
    {
        start = double.NegativeInfinity;
        end = double.PositiveInfinity;
        return ClipAxis(x, ux, -halfWidth, halfWidth, ref start, ref end)
               && ClipAxis(y, uy, -halfHeight, halfHeight, ref start, ref end)
               && end >= start;
    }

    private static bool ClipAxis(double origin, double direction, double min, double max, ref double start, ref double end)
    {
        if (Math.Abs(direction) < 1e-12)
        {
            return origin >= min && origin <= max;
        }

        var first = (min - origin) / direction;
        var last = (max - origin) / direction;
        start = Math.Max(start, Math.Min(first, last));
        end = Math.Min(end, Math.Max(first, last));
        return end >= start;
    }

    private static Point ToScreen(double x, double y, double scale, double width, double height)
    {
        return new Point(width / 2 + x * scale, height / 2 - y * scale);
    }

    private void DrawCenteredText(DrawingContext context, string text, Rect bounds)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var formatted = new FormattedText(text,
            System.Globalization.CultureInfo.CurrentUICulture,
            System.Windows.FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            12,
            new SolidColorBrush(Color.FromRgb(117, 129, 145)),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);
        context.DrawText(formatted, new Point(Math.Max(8, (bounds.Width - formatted.Width) / 2),
            Math.Max(8, (bounds.Height - formatted.Height) / 2)));
    }
}

internal static class PreviewClipGeometry
{
    public static Geometry Create(Rect bounds, CornerRadius cornerRadius)
    {
        var geometry = new StreamGeometry();
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            geometry.Freeze();
            return geometry;
        }

        var topLeft = ClampRadius(cornerRadius.TopLeft);
        var topRight = ClampRadius(cornerRadius.TopRight);
        var bottomRight = ClampRadius(cornerRadius.BottomRight);
        var bottomLeft = ClampRadius(cornerRadius.BottomLeft);
        var scale = 1d;
        ConstrainScale(bounds.Width, topLeft + topRight, ref scale);
        ConstrainScale(bounds.Width, bottomLeft + bottomRight, ref scale);
        ConstrainScale(bounds.Height, topLeft + bottomLeft, ref scale);
        ConstrainScale(bounds.Height, topRight + bottomRight, ref scale);

        topLeft *= scale;
        topRight *= scale;
        bottomRight *= scale;
        bottomLeft *= scale;

        using (var context = geometry.Open())
        {
            context.BeginFigure(new Point(bounds.Left + topLeft, bounds.Top), true, true);
            context.LineTo(new Point(bounds.Right - topRight, bounds.Top), true, false);
            AddCorner(context, topRight, new Point(bounds.Right, bounds.Top + topRight));
            context.LineTo(new Point(bounds.Right, bounds.Bottom - bottomRight), true, false);
            AddCorner(context, bottomRight, new Point(bounds.Right - bottomRight, bounds.Bottom));
            context.LineTo(new Point(bounds.Left + bottomLeft, bounds.Bottom), true, false);
            AddCorner(context, bottomLeft, new Point(bounds.Left, bounds.Bottom - bottomLeft));
            context.LineTo(new Point(bounds.Left, bounds.Top + topLeft), true, false);
            AddCorner(context, topLeft, new Point(bounds.Left + topLeft, bounds.Top));
        }

        geometry.Freeze();
        return geometry;
    }

    private static double ClampRadius(double radius)
    {
        return double.IsFinite(radius) ? Math.Max(0, radius) : 0;
    }

    private static void ConstrainScale(double dimension, double radiusSum, ref double scale)
    {
        if (radiusSum > dimension && radiusSum > 0)
        {
            scale = Math.Min(scale, dimension / radiusSum);
        }
    }

    private static void AddCorner(StreamGeometryContext context, double radius, Point endPoint)
    {
        if (radius > 0)
        {
            context.ArcTo(endPoint, new Size(radius, radius), 0, false,
                SweepDirection.Clockwise, true, false);
        }
        else
        {
            context.LineTo(endPoint, true, false);
        }
    }
}
