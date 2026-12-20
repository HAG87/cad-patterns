using System.Globalization;

namespace HatchPatternViewer;

public static class PatternDuplicateDetector
{
    public static bool AreEquivalent(HatchPattern first, HatchPattern second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        var firstSignature = CreateSignature(first);
        return firstSignature is not null
               && string.Equals(firstSignature, CreateSignature(second), StringComparison.Ordinal);
    }

    public static IReadOnlyList<IReadOnlyList<T>> FindDuplicateGroups<T>(
        IEnumerable<T> items,
        Func<T, HatchPattern?> getPattern)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(getPattern);

        return items
            .Select(item => (Item: item, Pattern: getPattern(item)))
            .Where(item => item.Pattern is { Lines.Count: > 0 })
            .GroupBy(item => CreateSignature(item.Pattern!)!, StringComparer.Ordinal)
            .Where(group => group.Skip(1).Any())
            .Select(group => (IReadOnlyList<T>)group.Select(item => item.Item).ToArray())
            .ToArray();
    }

    private static string? CreateSignature(HatchPattern pattern)
    {
        if (pattern.Lines.Count == 0)
        {
            return null;
        }

        var families = pattern.Lines
            .Select(CreateFamilySignature)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal);
        return string.Join("|", families);
    }

    private static string CreateFamilySignature(HatchLine line)
    {
        var angle = PositiveModulo(line.AngleDegrees, 360);
        var deltaX = line.DeltaX;
        var deltaY = line.DeltaY;
        var dashes = line.DashLengths.Select(Quantize).ToArray();

        if (angle >= 180)
        {
            angle -= 180;
            deltaX = -deltaX;
            deltaY = -deltaY;
            Array.Reverse(dashes);
        }

        dashes = ReduceDashCycle(dashes);
        var radians = angle * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        var originX = line.OriginX * cos + line.OriginY * sin;
        var originY = -line.OriginX * sin + line.OriginY * cos;
        var hasDashes = dashes.Length > 0;
        var dashPeriod = dashes.Sum(Math.Abs);
        string dashSignature;

        if (deltaY < 0)
        {
            deltaX = -deltaX;
            deltaY = -deltaY;
        }

        if (deltaY > 0)
        {
            var lineOffset = Math.Floor(originY / deltaY);
            if (double.IsFinite(lineOffset))
            {
                originX -= lineOffset * deltaX;
                originY -= lineOffset * deltaY;
            }
        }

        if (hasDashes && dashPeriod > 0 && double.IsFinite(dashPeriod))
        {
            originX = PositiveModulo(originX, dashPeriod);
            deltaX = PositiveModulo(deltaX, dashPeriod);
            dashSignature = CreateDashSignature(dashes, originX, dashPeriod);
            originX = 0;
        }
        else
        {
            if (!hasDashes)
            {
                originX = 0;
                deltaX = 0;
            }

            dashSignature = string.Join(";", dashes.Select(Format));
        }

        return string.Join(",",
            Format(angle),
            Format(originX),
            Format(originY),
            Format(deltaX),
            Format(deltaY),
            dashSignature);
    }

    private static double[] ReduceDashCycle(double[] dashes)
    {
        for (var candidateLength = 1; candidateLength < dashes.Length; candidateLength++)
        {
            if (dashes.Length % candidateLength != 0)
            {
                continue;
            }

            if (dashes.Skip(candidateLength)
                .Select((dash, index) => dash == dashes[index % candidateLength])
                .All(matches => matches))
            {
                return dashes[..candidateLength];
            }
        }

        return dashes;
    }

    private static string CreateDashSignature(double[] dashes, double originX, double period)
    {
        var candidates = new List<string>(dashes.Length);
        var phaseShift = 0d;
        for (var start = 0; start < dashes.Length; start++)
        {
            var rotated = Enumerable.Range(0, dashes.Length)
                .Select(index => dashes[(start + index) % dashes.Length]);
            var phase = PositiveModulo(originX - phaseShift, period);
            candidates.Add($"{Format(phase)}:{string.Join(";", rotated.Select(Format))}");
            phaseShift += Math.Abs(dashes[start]);
        }

        return candidates.Order(StringComparer.Ordinal).First();
    }

    private static double PositiveModulo(double value, double divisor)
    {
        var remainder = value % divisor;
        return remainder < 0 ? remainder + divisor : remainder;
    }

    private static double Quantize(double value)
    {
        var rounded = Math.Round(value, 8, MidpointRounding.AwayFromZero);
        return rounded == 0 ? 0 : rounded;
    }

    private static string Format(double value)
    {
        return Quantize(value).ToString("0.########", CultureInfo.InvariantCulture);
    }
}
