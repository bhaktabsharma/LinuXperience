using System.Globalization;
using System.Text;

namespace LinuXperience.Core.Bench;

public static class BenchCondition
{
    public const string Baseline = "baseline";             // LinuXperience turned off, original Windows settings
    public const string LinuXperience = "linuxperience";   // LinuXperience turned on
    public static bool IsValid(string? c) => c == Baseline || c == LinuXperience;
}

public sealed record BenchSample(DateTimeOffset TimeUtc, int Percent, bool OnAc);

public sealed record BenchRun(string Label, string Condition, IReadOnlyList<BenchSample> Samples, IReadOnlyList<string> Problems);

/// <summary>
/// File format (plain text, one file per run):
///   # linuxperience-battery-bench v1
///   # condition=baseline
///   utc,percent,on_ac
///   2026-11-25T10:00:00.0000000Z,80,0
/// </summary>
public static class BenchCsv
{
    public const string Magic = "# linuxperience-battery-bench v1";
    public const string ColumnHeader = "utc,percent,on_ac";

    public static string Header(string condition) =>
        Magic + "\n# condition=" + condition + "\n" + ColumnHeader + "\n";

    public static string Row(BenchSample s) =>
        s.TimeUtc.UtcDateTime.ToString("o", CultureInfo.InvariantCulture) + "," + s.Percent.ToString(CultureInfo.InvariantCulture) + "," + (s.OnAc ? "1" : "0") + "\n";

    public static string ToText(string condition, IEnumerable<BenchSample> samples)
    {
        var sb = new StringBuilder(Header(condition));
        foreach (var s in samples) sb.Append(Row(s));
        return sb.ToString();
    }

    /// <summary>Tolerant parser: a truncated last line (recorder killed mid-write) is reported, not fatal.</summary>
    public static BenchRun Parse(string label, string text)
    {
        var problems = new List<string>();
        var samples = new List<BenchSample>();
        string? condition = null;
        var sawMagic = false;
        var lineNo = 0;
        foreach (var raw in text.Split('\n'))
        {
            lineNo++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                if (line == Magic) sawMagic = true;
                else if (line.StartsWith("# condition=", StringComparison.Ordinal)) condition = line.Substring("# condition=".Length).Trim();
                continue;
            }
            if (line == ColumnHeader) continue;
            var parts = line.Split(',');
            if (parts.Length == 3 &&
                DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var t) &&
                int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var pct) && pct is >= 0 and <= 100 &&
                (parts[2] == "0" || parts[2] == "1"))
            {
                samples.Add(new BenchSample(t.ToUniversalTime(), pct, parts[2] == "1"));
            }
            else problems.Add($"line {lineNo} could not be read and was ignored.");
        }
        if (!sawMagic) problems.Add("missing the file header; this may not be a LinuXperience benchmark file.");
        if (!BenchCondition.IsValid(condition)) problems.Add("condition must be 'baseline' or 'linuxperience'.");
        return new BenchRun(label, condition ?? "unknown", samples, problems);
    }
}
