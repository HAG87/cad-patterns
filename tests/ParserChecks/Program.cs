using System;
using System.IO;
using System.Linq;
using HatchPatternViewer;

var path = Path.Combine(Path.GetTempPath(), $"pat-check-{Guid.NewGuid():N}.pat");
try
{
    File.WriteAllText(path, """
        ; AutoCAD hatch patterns
        *SOLID,solid lines
        0,0,0,0,1
        *DASHED,dash test
        45,1.5,-2.5,2,-2,1,-1 ; inline comment
        invalid line
        """);

    var result = PatParser.ParseFile(path);
    Require(result.Error is null, "A valid PAT file should not return a file-level error.");
    Require(result.Patterns.Count == 2, "Multiple pattern definitions should be parsed.");
    Require(result.Patterns[0].Name == "SOLID" && result.Patterns[0].Lines.Count == 1,
        "The first pattern name and line should be preserved.");
    Require(result.Patterns[1].Name == "DASHED" && result.Patterns[1].Description == "dash test",
        "Pattern names and descriptions should be parsed.");
    Require(result.Patterns[1].Lines[0].DashLengths.SequenceEqual([1d, -1d]),
        "Positive and negative dash lengths should be preserved.");
    Require(result.Warnings.Any(warning => warning.Contains("line 6", StringComparison.Ordinal)),
        "Malformed lines should produce a line-numbered warning.");
    var diagonalOrigin = result.Patterns[1].Lines[0].GetFamilyOrigin(1);
    Require(Math.Abs(diagonalOrigin.X - (1.5 + 2 * Math.Sqrt(2))) < 1e-9
            && Math.Abs(diagonalOrigin.Y - (-2.5)) < 1e-9,
        "Delta offsets must be rotated into the line's direction/perpendicular frame.");
    var perpendicularOffset = result.Patterns[1].Lines[0].GetFamilyOrigin(2);
    var offsetX = perpendicularOffset.X - result.Patterns[1].Lines[0].OriginX;
    var offsetY = perpendicularOffset.Y - result.Patterns[1].Lines[0].OriginY;
    var normalX = -Math.Sin(Math.PI / 4);
    var normalY = Math.Cos(Math.PI / 4);
    Require(Math.Abs(offsetX * normalX + offsetY * normalY - 2 * -2) < 1e-9,
        "Delta-y must set exact perpendicular line spacing.");

    File.WriteAllText(path, "*EMPTY,missing lines\nbad line\n\u001a*IGNORED,after EOF\n0,0,0,0,1\n");
    var empty = PatParser.ParseFile(path);
    Require(empty.Patterns.Count == 1 && empty.Patterns[0].Lines.Count == 0,
        "A named definition without valid lines should remain inspectable.");
    Require(empty.Warnings.Count > 0, "An empty definition should include a warning.");
    Require(empty.Patterns.All(pattern => pattern.Name != "IGNORED"),
        "The legacy DOS end-of-file marker should stop parsing.");

    File.WriteAllText(path, "*INVALID,zero dash period\n0,0,0,0,1,0,0\n");
    var invalid = PatParser.ParseFile(path);
    Require(invalid.Patterns.Single().Lines.Count == 0 && invalid.Warnings.Count > 0,
        "A dash sequence with no repeat period should be reported as malformed.");

    var cachePattern = new HatchPattern("CACHE", "", [new HatchLine(0, 0, 0, 0, 1, [])]);
    var densePattern = new HatchPattern("DENSE", "", [
        new HatchLine(0, 0, 0, 0, 1000, [0.0001, -0.0001])
    ]);
    var patternWithDifferentText = new HatchPattern("RENAMED", "another description", [
        new HatchLine(450, -2, 5, 1, 2, []),
        new HatchLine(360, 1.25, 2.5, 0.5, 1, [])
    ]);
    var basePattern = new HatchPattern("BASE", "", [
        new HatchLine(0, 0.25, 0.5, 0.5, 1, []),
        new HatchLine(90, 2, 3, 1, 2, [])
    ]);
    Require(PatternDuplicateDetector.AreEquivalent(basePattern, patternWithDifferentText),
        "Duplicate comparison should ignore names, descriptions, family ordering, angle turns, and continuous-line origin shifts.");
    Require(!PatternDuplicateDetector.AreEquivalent(basePattern,
            new HatchPattern("DIFFERENT", "", [
                new HatchLine(0, 0.25, 0.5, 0.5, 1, []),
                new HatchLine(90, 2, 3, 1, 2.1, [])
            ])),
        "Different hatch-line spacing should not be classified as a duplicate.");
    Require(PatternDuplicateDetector.FindDuplicateGroups(
                new[] { basePattern, patternWithDifferentText }, pattern => pattern).Single().Count == 2,
        "Duplicate scanning should return groups of equivalent pattern definitions.");
    var dashedPattern = new HatchPattern("DASHED", "", [new HatchLine(0, 0, 0, 0, 1, [1, -1])]);
    var rotatedDashCycle = new HatchPattern("DASHED-ROTATED", "", [
        new HatchLine(360, 1, 0, 0, 1, [-1, 1, -1, 1])
    ]);
    Require(PatternDuplicateDetector.AreEquivalent(dashedPattern, rotatedDashCycle),
        "Duplicate comparison should normalize cyclic dash phases and repeated dash cycles.");
    Require(!PatternDuplicateDetector.AreEquivalent(dashedPattern,
            new HatchPattern("DIFFERENT-DASH", "", [new HatchLine(0, 0, 0, 0, 1, [1, -2])])),
        "Different dash lengths should not be classified as duplicates.");

    var autoScaled = PatternPreview.CreateDrawing(densePattern, 120, 80, 2);
    Require(autoScaled.Error is null && autoScaled.EffectiveScale > 2
            && autoScaled.Drawing is { IsFrozen: true },
        "A dense preview should automatically increase scale until it can render.");
    var overLimitPattern = new HatchPattern("OVER-LIMIT", "", [
        new HatchLine(0, 0, 0, 0, 0.000001, [])
    ]);
    var overLimitPreview = PatternPreview.CreateDrawing(overLimitPattern, 172, 100, 8);
    Require(overLimitPreview.Error is not null
            && PatternPerformanceRating.GetLabel(overLimitPreview).StartsWith("E ·", StringComparison.Ordinal),
        "Patterns stopped by preview safety limits should receive the highest workload grade.");

    Require(PatternPerformanceRating.GradeForSegments(100) == 'A'
            && PatternPerformanceRating.GradeForSegments(101) == 'B'
            && PatternPerformanceRating.GradeForSegments(500) == 'B'
            && PatternPerformanceRating.GradeForSegments(501) == 'C'
            && PatternPerformanceRating.GradeForSegments(2_000) == 'C'
            && PatternPerformanceRating.GradeForSegments(2_001) == 'D'
            && PatternPerformanceRating.GradeForSegments(10_000) == 'D'
            && PatternPerformanceRating.GradeForSegments(10_001) == 'E',
        "Performance grades should use the documented segment-count bands.");

    var cacheKey = PatternPreviewCache.PreviewKey.Create(cachePattern, 120, 80, 8);
    var rendered = new TaskCompletionSource<PatternPreviewResult>(TaskCreationOptions.RunContinuationsAsynchronously);
    PatternPreviewCache.Start(cacheKey, result => rendered.TrySetResult(result));
    var renderResult = await rendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Require(PatternPreviewCache.TryGet(cacheKey, out var cached)
            && cached.Drawing is { IsFrozen: true }
            && renderResult.RenderTimeMilliseconds > 0
            && ReferenceEquals(renderResult, cached),
        "Background prerender should cache a frozen drawing safe to share with the UI.");
    PatternPreviewCache.Start(cacheKey);
    Require(PatternPreviewCache.TryGet(cacheKey, out var reused)
            && ReferenceEquals(cached.Drawing, reused.Drawing),
        "A repeated preview request should reuse the cached drawing.");

    var bitmapRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    var bitmapKey = new PatternThumbnailCache.ThumbnailKey(cacheKey, 2);
    PatternThumbnailCache.Start(bitmapKey, cached.Drawing!, () => bitmapRendered.TrySetResult());
    await bitmapRendered.Task.WaitAsync(TimeSpan.FromSeconds(10));
    Require(PatternThumbnailCache.TryGet(bitmapKey, out var cachedBitmap)
            && cachedBitmap.Bitmap is { IsFrozen: true, PixelWidth: 240, PixelHeight: 160 },
        "Thumbnail prerender should produce a frozen bitmap on the worker thread.");

    Console.WriteLine("PAT parser, preview cache, and thumbnail bitmap checks passed.");
}
finally
{
    File.Delete(path);
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
