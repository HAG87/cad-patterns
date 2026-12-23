namespace HatchPatternViewer;

internal static class PatternPerformanceRating
{
    public static char GradeForSegments(int segmentCount)
    {
        return segmentCount switch
        {
            <= 100 => 'A',
            <= 500 => 'B',
            <= 2_000 => 'C',
            <= 10_000 => 'D',
            _ => 'E'
        };
    }

    public static string GetLabel(PatternPreviewResult result)
    {
        var renderTime = $"{result.RenderTimeMilliseconds:0.0} ms";
        if (IsPreviewLimit(result))
        {
            return $"E · Very heavy · {renderTime}";
        }

        if (result.Error is not null)
        {
            return $"— · Render failed · {renderTime}";
        }

        var grade = GradeForSegments(result.Weight);
        var qualification = grade switch
        {
            'A' => "Very light",
            'B' => "Light",
            'C' => "Moderate",
            'D' => "Heavy",
            _ => "Very heavy"
        };
        return $"{grade} · {qualification} · {renderTime}";
    }

    public static string GetToolTip(PatternPreviewResult result)
    {
        var rating = IsPreviewLimit(result)
            ? "E · Very heavy (preview renderer limit reached)"
            : result.Error is not null
                ? $"Not rated ({result.Error})"
                : $"{GradeForSegments(result.Weight)} · {result.Weight:N0} line/dot primitives";
        return $"Preview performance: {rating}.{Environment.NewLine}"
               + $"The grade uses actual line and dot primitives generated for a 172 × 100 px card preview "
               + $"requested at 8 px/u (effective {result.EffectiveScale:0.#} px/u): "
               + "A ≤100, B ≤500, C ≤2,000, D ≤10,000, E >10,000. "
               + $"Measured vector-render time: {result.RenderTimeMilliseconds:0.0} ms.";
    }

    private static bool IsPreviewLimit(PatternPreviewResult result)
    {
        return result.Error?.StartsWith("Pattern remains too dense", StringComparison.Ordinal) == true;
    }
}
