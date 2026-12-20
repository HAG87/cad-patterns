using System.Collections.Concurrent;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace HatchPatternViewer;

internal sealed record PatternThumbnailResult(BitmapSource? Bitmap, string? Error);

internal static class PatternThumbnailCache
{
    private const int MaxCachedEntries = 256;
    private const long MaxCachedPixels = 4_000_000;

    private static readonly object Gate = new();
    private static readonly BlockingCollection<RenderRequest> Queue = new();
    private static readonly Dictionary<ThumbnailKey, LinkedListNode<CacheEntry>> Cache = [];
    private static readonly LinkedList<CacheEntry> Recency = [];
    private static readonly Dictionary<ThumbnailKey, List<Action>> Completions = [];
    private static readonly HashSet<ThumbnailKey> Pending = [];
    private static readonly Thread Worker = StartWorker();
    private static long _cachedPixels;

    public static bool TryGet(ThumbnailKey key, out PatternThumbnailResult result)
    {
        lock (Gate)
        {
            if (!Cache.TryGetValue(key, out var node))
            {
                result = null!;
                return false;
            }

            Recency.Remove(node);
            Recency.AddFirst(node);
            result = node.Value.Result;
            return true;
        }
    }

    public static void Start(
        ThumbnailKey key,
        DrawingGroup drawing,
        Action? completed = null)
    {
        var alreadyCached = false;
        lock (Gate)
        {
            if (Cache.ContainsKey(key))
            {
                alreadyCached = true;
            }
            else
            {
                if (completed is not null)
                {
                    if (!Completions.TryGetValue(key, out var listeners))
                    {
                        listeners = [];
                        Completions.Add(key, listeners);
                    }
                    listeners.Add(completed);
                }

                if (Pending.Add(key))
                {
                    Queue.Add(new RenderRequest(key, drawing));
                }
            }
        }

        if (alreadyCached)
        {
            completed?.Invoke();
        }
    }

    private static Thread StartWorker()
    {
        var worker = new Thread(ProcessQueue)
        {
            IsBackground = true,
            Name = "PAT thumbnail renderer"
        };
        worker.SetApartmentState(ApartmentState.STA);
        worker.Start();
        return worker;
    }

    private static void ProcessQueue()
    {
        foreach (var request in Queue.GetConsumingEnumerable())
        {
            PatternThumbnailResult result;
            try
            {
                var visual = new DrawingVisual();
                using (var context = visual.RenderOpen())
                {
                    context.DrawDrawing(request.Drawing);
                }

                var bitmap = new RenderTargetBitmap(
                    request.Key.PixelWidth,
                    request.Key.PixelHeight,
                    96 * request.Key.Resolution,
                    96 * request.Key.Resolution,
                    PixelFormats.Pbgra32);
                bitmap.Render(visual);
                bitmap.Freeze();
                result = new PatternThumbnailResult(bitmap, null);
            }
            catch (Exception ex)
            {
                result = new PatternThumbnailResult(null, ex.GetBaseException().Message);
            }

            Action[] listeners;
            lock (Gate)
            {
                Pending.Remove(request.Key);
                listeners = Completions.Remove(request.Key, out var registered) ? registered.ToArray() : [];
                AddCacheEntry(request.Key, result);
            }

            foreach (var listener in listeners)
            {
                listener();
            }
        }
    }

    private static void AddCacheEntry(ThumbnailKey key, PatternThumbnailResult result)
    {
        var pixels = result.Bitmap is null ? 0L : (long)key.PixelWidth * key.PixelHeight;
        if (Cache.Remove(key, out var existing))
        {
            Recency.Remove(existing);
            _cachedPixels -= existing.Value.Pixels;
        }

        var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, result, pixels));
        Cache.Add(key, node);
        Recency.AddFirst(node);
        _cachedPixels += pixels;

        while (Cache.Count > MaxCachedEntries || _cachedPixels > MaxCachedPixels)
        {
            var oldest = Recency.Last!;
            Recency.RemoveLast();
            Cache.Remove(oldest.Value.Key);
            _cachedPixels -= oldest.Value.Pixels;
        }
    }

    internal readonly record struct ThumbnailKey(PatternPreviewCache.PreviewKey DrawingKey, int Resolution)
    {
        public int Width => DrawingKey.Width;
        public int Height => DrawingKey.Height;
        public int PixelWidth => checked(Width * Resolution);
        public int PixelHeight => checked(Height * Resolution);

        public static ThumbnailKey Create(
            HatchPattern pattern,
            double width,
            double height,
            double scale,
            int resolution)
        {
            if (resolution is < 1 or > 4)
            {
                throw new ArgumentOutOfRangeException(nameof(resolution));
            }
            return new ThumbnailKey(
                PatternPreviewCache.PreviewKey.Create(pattern, width, height, scale), resolution);
        }
    }

    private sealed record RenderRequest(ThumbnailKey Key, DrawingGroup Drawing);
    private sealed record CacheEntry(
        ThumbnailKey Key,
        PatternThumbnailResult Result,
        long Pixels);
}
