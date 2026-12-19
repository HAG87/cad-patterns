using System.IO;

namespace HatchPatternViewer;

public sealed record HatchLine(
    double AngleDegrees,
    double OriginX,
    double OriginY,
    double DeltaX,
    double DeltaY,
    IReadOnlyList<double> DashLengths)
{
    public (double X, double Y) GetFamilyOrigin(double index)
    {
        var radians = AngleDegrees * Math.PI / 180;
        var cos = Math.Cos(radians);
        var sin = Math.Sin(radians);
        return (
            OriginX + index * (DeltaX * cos - DeltaY * sin),
            OriginY + index * (DeltaX * sin + DeltaY * cos));
    }
}

public sealed record HatchPattern(
    string Name,
    string Description,
    IReadOnlyList<HatchLine> Lines);

public sealed record PatParseResult(
    IReadOnlyList<HatchPattern> Patterns,
    IReadOnlyList<string> Warnings,
    string? Error = null);

public static class PatParser
{
    public static PatParseResult ParseFile(string path)
    {
        string[] contents;
        try
        {
            contents = File.ReadAllLines(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new PatParseResult([], [], ex.Message);
        }

        var patterns = new List<HatchPattern>();
        var warnings = new List<string>();
        var lines = new List<HatchLine>();
        string? name = null;
        string description = "";

        void CompletePattern()
        {
            if (name is null)
            {
                return;
            }

            if (lines.Count == 0)
            {
                warnings.Add($"'{name}' has no usable hatch lines.");
            }
            patterns.Add(new HatchPattern(name, description, lines.ToArray()));
        }

        for (var index = 0; index < contents.Length; index++)
        {
            var text = contents[index].Trim().TrimStart('\uFEFF');
            if (text.Contains('\u001a'))
            {
                break;
            }

            if (text.Length == 0 || text.StartsWith(';'))
            {
                continue;
            }

            if (text.StartsWith('*'))
            {
                CompletePattern();
                lines = [];
                var header = text[1..].Split(',', 2);
                name = header[0].Trim();
                description = header.Length == 2 ? header[1].Trim() : "";
                if (name.Length == 0)
                {
                    name = $"Unnamed pattern at line {index + 1}";
                    warnings.Add($"Pattern header at line {index + 1} has no name.");
                }
                continue;
            }

            if (name is null)
            {
                warnings.Add($"Ignored data before the first pattern header at line {index + 1}.");
                continue;
            }

            var data = text.Split(';', 2)[0].Trim();
            if (TryParseLine(data, out var hatchLine))
            {
                lines.Add(hatchLine);
            }
            else
            {
                warnings.Add($"Could not parse line {index + 1} in '{name}'.");
            }
        }

        CompletePattern();

        if (patterns.Count == 0)
        {
            return new PatParseResult([], warnings, "No pattern definitions were found.");
        }

        return new PatParseResult(patterns, warnings);
    }

    private static bool TryParseLine(string text, out HatchLine line)
    {
        line = null!;
        var fields = text.Split(',');
        if (fields.Length < 5
            || !TryNumber(fields[0], out var angle)
            || !TryNumber(fields[1], out var originX)
            || !TryNumber(fields[2], out var originY)
            || !TryNumber(fields[3], out var deltaX)
            || !TryNumber(fields[4], out var deltaY))
        {
            return false;
        }

        var dashes = new double[fields.Length - 5];
        for (var index = 5; index < fields.Length; index++)
        {
            if (!TryNumber(fields[index], out dashes[index - 5]))
            {
                return false;
            }
        }

        if (dashes.Length > 0 && dashes.All(dash => dash == 0))
        {
            return false;
        }

        line = new HatchLine(angle, originX, originY, deltaX, deltaY, dashes);
        return true;
    }

    private static bool TryNumber(string text, out double value)
    {
        return double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float,
                   System.Globalization.CultureInfo.InvariantCulture, out value)
               && double.IsFinite(value)
               && Math.Abs(value) <= 1_000_000_000;
    }
}
