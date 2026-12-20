using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Pen = System.Windows.Media.Pen;
using Point = System.Windows.Point;

namespace HatchPatternViewer;

public sealed class PatternThumbnail : FrameworkElement
{
    private const double ThumbnailScale = 8;
    private PatternThumbnailCache.ThumbnailKey? _pendingKey;

    public static readonly DependencyProperty PatternProperty =
        DependencyProperty.Register(nameof(Pattern), typeof(HatchPattern), typeof(PatternThumbnail),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FallbackTextProperty =
        DependencyProperty.Register(nameof(FallbackText), typeof(string), typeof(PatternThumbnail),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BitmapResolutionProperty =
        DependencyProperty.Register(nameof(BitmapResolution), typeof(int), typeof(PatternThumbnail),
            new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(PatternThumbnail),
            new FrameworkPropertyMetadata(new CornerRadius(0), FrameworkPropertyMetadataOptions.AffectsRender));

    public HatchPattern? Pattern
    {
        get => (HatchPattern?)GetValue(PatternProperty);
        set => SetValue(PatternProperty, value);
    }

    public string FallbackText
    {
        get => (string)GetValue(FallbackTextProperty);
        set => SetValue(FallbackTextProperty, value);
    }

    public int BitmapResolution
    {
        get => (int)GetValue(BitmapResolutionProperty);
        set => SetValue(BitmapResolutionProperty, value);
    }

    public CornerRadius CornerRadius
    {
        get => (CornerRadius)GetValue(CornerRadiusProperty);
        set => SetValue(CornerRadiusProperty, value);
    }

    public static void Prerender(HatchPattern pattern, double width, double height, int resolution)
    {
        var bitmapKey = PatternThumbnailCache.ThumbnailKey.Create(
            pattern, width, height, ThumbnailScale, resolution);
        PatternPreviewCache.Start(bitmapKey.DrawingKey, () =>
        {
            if (PatternPreviewCache.TryGet(bitmapKey.DrawingKey, out var preview) && preview.Drawing is not null)
            {
                PatternThumbnailCache.Start(bitmapKey, preview.Drawing);
            }
        });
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
            RenderThumbnail(drawingContext, bounds);
        }
        finally
        {
            drawingContext.Pop();
        }
    }

    private void RenderThumbnail(DrawingContext drawingContext, Rect bounds)
    {
        if (Pattern is not { Lines.Count: > 0 } pattern || ActualWidth < 2 || ActualHeight < 2)
        {
            DrawCenteredText(drawingContext,
                string.IsNullOrWhiteSpace(FallbackText) ? "No preview available" : FallbackText, bounds);
            return;
        }

        var bitmapKey = PatternThumbnailCache.ThumbnailKey.Create(
            pattern, ActualWidth, ActualHeight, ThumbnailScale, BitmapResolution);
        if (PatternThumbnailCache.TryGet(bitmapKey, out var thumbnail))
        {
            if (thumbnail.Error is not null)
            {
                DrawCenteredText(drawingContext, thumbnail.Error, bounds);
            }
            else if (thumbnail.Bitmap is not null)
            {
                drawingContext.DrawImage(thumbnail.Bitmap, bounds);
            }
            return;
        }

        if (PatternPreviewCache.TryGet(bitmapKey.DrawingKey, out var preview))
        {
            if (preview.Error is not null)
            {
                DrawCenteredText(drawingContext, preview.Error, bounds);
                return;
            }

            if (preview.Drawing is not null)
            {
                RequestBitmap(bitmapKey, preview.Drawing);
                DrawCenteredText(drawingContext, "Preparing thumbnail…", bounds);
                return;
            }
        }

        RequestVectorPreview(bitmapKey);
        DrawCenteredText(drawingContext, "Preparing thumbnail…", bounds);
    }

    private void RequestVectorPreview(PatternThumbnailCache.ThumbnailKey bitmapKey)
    {
        if (_pendingKey == bitmapKey)
        {
            return;
        }

        _pendingKey = bitmapKey;
        PatternPreviewCache.Start(bitmapKey.DrawingKey, () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_pendingKey == bitmapKey)
            {
                _pendingKey = null;
                InvalidateVisual();
            }
        })));
    }

    private void RequestBitmap(PatternThumbnailCache.ThumbnailKey key, DrawingGroup drawing)
    {
        if (_pendingKey == key)
        {
            return;
        }

        _pendingKey = key;
        PatternThumbnailCache.Start(key, drawing, () => Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_pendingKey == key)
            {
                _pendingKey = null;
                InvalidateVisual();
            }
        })));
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
