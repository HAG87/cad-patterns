using System.Diagnostics;
using System.Windows.Media;

namespace HatchPatternViewer;

internal sealed record PatternPreviewResult(
    DrawingGroup? Drawing,
    string? Error,
    int Weight,
    double EffectiveScale,
    double RenderTimeMilliseconds);

internal static class PatternPreviewCache
{
    private const int MaxCachedEntries = 96;
    private const int MaxCachedWeight = 300_000;

    private static readonly object Gate = new();
    private static readonly SemaphoreSlim RenderSlots = new(2);
    private static readonly Dictionary<PreviewKey, LinkedListNode<CacheEntry>> Cache = [];
    private static readonly LinkedList<CacheEntry> Recency = [];
    private static readonly Dictionary<PreviewKey, Task<PatternPreviewResult>> Pending = [];
    private static readonly Dictionary<PreviewKey, List<Action<PatternPreviewResult>>> Completions = [];
    private static int _cachedWeight;

    public static bool TryGet(PreviewKey key, out PatternPreviewResult result)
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

    public static void Start(PreviewKey key, Action<PatternPreviewResult>? completed = null)
    {
        Task<PatternPreviewResult>? task = null;
        PatternPreviewResult? cachedResult = null;
        var alreadyCached = false;
        var startCompletion = false;
        lock (Gate)
        {
            if (Cache.TryGetValue(key, out var cached))
            {
                alreadyCached = true;
                cachedResult = cached.Value.Result;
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

                if (!Pending.TryGetValue(key, out task))
                {
                    task = Task.Run(async () =>
                    {
                        await RenderSlots.WaitAsync().ConfigureAwait(false);
                        try
                        {
                            var timer = Stopwatch.StartNew();
                            try
                            {
                                return PatternPreview.CreateDrawing(key.Pattern, key.Width, key.Height, key.Scale)
                                    with { RenderTimeMilliseconds = timer.Elapsed.TotalMilliseconds };
                            }
                            catch (Exception ex)
                            {
                                return new PatternPreviewResult(null, ex.GetBaseException().Message, 0, key.Scale,
                                    timer.Elapsed.TotalMilliseconds);
                            }
                        }
                        finally
                        {
                            RenderSlots.Release();
                        }
                    });
                    Pending.Add(key, task);
                    startCompletion = true;
                }
            }
        }

        if (alreadyCached)
        {
            if (cachedResult is not null)
            {
                completed?.Invoke(cachedResult);
            }
        }
        else if (task is not null && startCompletion)
        {
            _ = CompleteAsync(key, task);
        }
    }

    private static async Task CompleteAsync(PreviewKey key, Task<PatternPreviewResult> task)
    {
        PatternPreviewResult result;
        try
        {
            result = await task.ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            result = new PatternPreviewResult(null, ex.GetBaseException().Message, 0, key.Scale, 0);
        }

        Action<PatternPreviewResult>[] listeners;
        lock (Gate)
        {
            Pending.Remove(key);
            listeners = Completions.Remove(key, out var registered) ? registered.ToArray() : [];
            AddCacheEntry(key, result);
            var effectiveKey = PreviewKey.Create(key.Pattern, key.Width, key.Height, result.EffectiveScale);
            if (effectiveKey != key)
            {
                AddCacheEntry(effectiveKey, result);
            }
        }

        foreach (var listener in listeners)
        {
            listener(result);
        }
    }

    private static void AddCacheEntry(PreviewKey key, PatternPreviewResult result)
    {
        if (result.Weight > MaxCachedWeight)
        {
            return;
        }

        if (Cache.Remove(key, out var existing))
        {
            Recency.Remove(existing);
            _cachedWeight -= existing.Value.Result.Weight;
        }

        var node = new LinkedListNode<CacheEntry>(new CacheEntry(key, result));
        Cache.Add(key, node);
        Recency.AddFirst(node);
        _cachedWeight += result.Weight;

        while (Cache.Count > MaxCachedEntries || _cachedWeight > MaxCachedWeight)
        {
            var oldest = Recency.Last!;
            Recency.RemoveLast();
            Cache.Remove(oldest.Value.Key);
            _cachedWeight -= oldest.Value.Result.Weight;
        }
    }

    internal readonly record struct PreviewKey(
        HatchPattern Pattern,
        int Width,
        int Height,
        long ScaleBits)
    {
        public double Scale => BitConverter.Int64BitsToDouble(ScaleBits);

        public static PreviewKey Create(HatchPattern pattern, double width, double height, double scale)
        {
            var quantizedScale = Math.Round(scale * 2, MidpointRounding.AwayFromZero) / 2;
            return new PreviewKey(pattern, Math.Max(1, (int)Math.Ceiling(width)),
                Math.Max(1, (int)Math.Ceiling(height)), BitConverter.DoubleToInt64Bits(quantizedScale));
        }
    }

    private sealed record CacheEntry(PreviewKey Key, PatternPreviewResult Result);
}
