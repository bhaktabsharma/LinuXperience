using System.Globalization;
using System.Runtime;
using System.Text;

namespace LinuXperience.Core.Resources;

/// <summary>One reading. System* = the whole PC. App* = LinuXperience's own process(es) only.</summary>
public sealed record ResourceSample(DateTimeOffset TimeUtc, double SysCpu, double SysMemMb, int Procs, double AppCpu, double AppMemMb);

public sealed record ResourceRun(string Label, string Condition, IReadOnlyList<ResourceSample> Samples, IReadOnlyList<string> Problems);

public static class CpuMath
{
    /// <summary>
    /// Windows' kernel time already includes idle time, so busy = (kernel + user) - idle. Inputs are deltas between two readings.
    /// </summary>
    public static double SystemCpuPercent(ulong idleDelta, ulong kernelDelta, ulong userDelta)
    {
        var total = kernelDelta + userDelta;
        if (total == 0) return 0;
        var busy = total > idleDelta ? total - idleDelta : 0;
        return Math.Clamp(busy * 100.0 / total, 0, 100);
    }

    /// <summary>A process's CPU use as a share of the whole machine (all cores).</summary>
    public static double ProcessCpuPercent(TimeSpan cpuDelta, TimeSpan wallDelta, int cores) =>
        wallDelta <= TimeSpan.Zero || cores <= 0 ? 0 : Math.Clamp(cpuDelta.TotalSeconds / wallDelta.TotalSeconds / cores * 100.0, 0, 100);
}

public static class MemoryTrim
{
    /// <summary>Gives memory that is no longer needed back (compacting collection). Called a few seconds after a window closes.</summary>
    public static void Run()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect();
    }
}

public static class ResourceCsv
{
    public const string Magic = "# linuxperience-resource-bench v1";
    public const string ColumnHeader = "utc,sys_cpu,sys_mem_mb,procs,app_cpu,app_mem_mb";

    public static string Header(string condition) => Magic + "\n# condition=" + condition + "\n" + ColumnHeader + "\n";

    public static string Row(ResourceSample s)
    {
        var c = CultureInfo.InvariantCulture;
        return string.Join(",", s.TimeUtc.UtcDateTime.ToString("o", c), s.SysCpu.ToString("0.###", c), s.SysMemMb.ToString("0.#", c),
            s.Procs.ToString(c), s.AppCpu.ToString("0.###", c), s.AppMemMb.ToString("0.#", c)) + "\n";
    }

    public static ResourceRun Parse(string label, string text)
    {
        var problems = new List<string>();
        var samples = new List<ResourceSample>();
        string? condition = null;
        var magic = false;
        var n = 0;
        foreach (var raw in text.Split('\n'))
        {
            n++;
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                if (line == Magic) magic = true;
                else if (line.StartsWith("# condition=", StringComparison.Ordinal)) condition = line["# condition=".Length..].Trim();
                continue;
            }
            if (line == ColumnHeader) continue;
            var p = line.Split(',');
            var c = CultureInfo.InvariantCulture;
            if (p.Length == 6 && DateTimeOffset.TryParse(p[0], c, DateTimeStyles.AssumeUniversal, out var t) &&
                double.TryParse(p[1], NumberStyles.Float, c, out var sc) && double.TryParse(p[2], NumberStyles.Float, c, out var sm) &&
                int.TryParse(p[3], NumberStyles.None, c, out var pr) && double.TryParse(p[4], NumberStyles.Float, c, out var ac) &&
                double.TryParse(p[5], NumberStyles.Float, c, out var am) && sc is >= 0 and <= 100 && sm >= 0 && ac >= 0 && am >= 0)
                samples.Add(new ResourceSample(t.ToUniversalTime(), sc, sm, pr, ac, am));
            else problems.Add($"line {n} could not be read and was ignored.");
        }
        if (!magic) problems.Add("missing the file header.");
        if (condition != "baseline" && condition != "linuxperience") problems.Add("condition must be 'baseline' or 'linuxperience'.");
        return new ResourceRun(label, condition ?? "unknown", samples, problems);
    }
}

public sealed record Stat(double Mean, double StdErr, int N)
{
    /// <summary>Mean and standard error of the mean. Consecutive readings are correlated, so treat ranges as optimistic.</summary>
    public static Stat Of(IEnumerable<double> values)
    {
        var v = values.ToList();
        if (v.Count == 0) return new Stat(double.NaN, double.NaN, 0);
        var mean = v.Average();
        if (v.Count < 2) return new Stat(mean, double.NaN, v.Count);
        var sd = Math.Sqrt(v.Sum(x => (x - mean) * (x - mean)) / (v.Count - 1));
        return new Stat(mean, sd / Math.Sqrt(v.Count), v.Count);
    }
}

public sealed record ConditionSummary(string Condition, int Runs, int Samples, Stat SysCpu, Stat SysMem, Stat Procs, Stat AppCpu, Stat AppMem);

public static class ResourceReport
{
    public const int MinSamples = 12;
    private static string F(double v, string f = "0.0") => double.IsNaN(v) ? "n/a" : v.ToString(f, CultureInfo.InvariantCulture);
    private static string S(Stat s, string f = "0.0") => $"{F(s.Mean, f)} +/- {F(2 * s.StdErr, f)}";
    private static string D(double v, string f = "0.0") => (v >= 0 ? "+" : "-") + Math.Abs(v).ToString(f, CultureInfo.InvariantCulture);

    public static ConditionSummary? Summarize(IEnumerable<ResourceRun> runs, string condition)
    {
        var used = runs.Where(r => r.Condition == condition && r.Samples.Count >= MinSamples).ToList();
        if (used.Count == 0) return null;
        var all = used.SelectMany(r => r.Samples).ToList();
        return new ConditionSummary(condition, used.Count, all.Count, Stat.Of(all.Select(s => s.SysCpu)), Stat.Of(all.Select(s => s.SysMemMb)),
            Stat.Of(all.Select(s => (double)s.Procs)), Stat.Of(all.Select(s => s.AppCpu)), Stat.Of(all.Select(s => s.AppMemMb)));
    }

    public static string HowToMeasure() => string.Join("\n", new[]
    {
        "How to measure (about 10 minutes, same apps open and same idle PC in both runs):",
        "  1. Baseline: choose 'Turn off and restore Windows', close LinuXperience, then run:",
        "       LinuXperience.BatteryBench.exe resources record --condition baseline --minutes 5",
        "  2. Start LinuXperience, turn it on (dock if you use it), leave it idle, then run:",
        "       LinuXperience.BatteryBench.exe resources record --condition linuxperience --minutes 5",
        "  3. LinuXperience.BatteryBench.exe resources report",
    });

    public static string Build(IReadOnlyList<ResourceRun> runs, IReadOnlyList<string> loadProblems, string? folder = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Measured resource use");
        if (folder is not null) sb.AppendLine("Source files: " + folder);
        var a = Summarize(runs, "baseline");
        var b = Summarize(runs, "linuxperience");
        if (a is not null || b is not null)
        {
            sb.AppendLine("Every number comes from recorded readings. Ranges are +/- 2 standard errors; readings in a row are correlated, so they are optimistic.");
            sb.AppendLine();
        }
        if (a is null && b is null)
        {
            sb.AppendLine();
            sb.AppendLine("No resource measurements yet, so no CPU or memory figures are claimed.");
            sb.AppendLine();
            sb.AppendLine(HowToMeasure());
        }
        else
        {
            sb.AppendLine("Whole PC (everything running on Windows)");
            if (a is not null) sb.AppendLine($"  Baseline:       CPU {S(a.SysCpu)} %   memory in use {S(a.SysMem, "0")} MB   processes {S(a.Procs, "0")}   ({a.Samples} readings)");
            if (b is not null) sb.AppendLine($"  LinuXperience:  CPU {S(b.SysCpu)} %   memory in use {S(b.SysMem, "0")} MB   processes {S(b.Procs, "0")}   ({b.Samples} readings)");
            if (a is not null && b is not null)
            {
                string Line(string name, Stat x, Stat y, string f, string unit)
                {
                    var diff = y.Mean - x.Mean;
                    var se = Math.Sqrt(x.StdErr * x.StdErr + y.StdErr * y.StdErr);
                    var verdict = double.IsNaN(se) ? "" : Math.Abs(diff) > 2 * se ? "  (measurable)" : "  (within noise)";
                    return $"  Difference:     {name} {D(diff, f)} +/- {F(2 * se, f)} {unit}{verdict}";
                }
                sb.AppendLine(Line("CPU", a.SysCpu, b.SysCpu, "0.0", "percentage points"));
                sb.AppendLine(Line("memory", a.SysMem, b.SysMem, "0", "MB"));
                sb.AppendLine(Line("processes", a.Procs, b.Procs, "0.0", "processes"));
            }
            sb.AppendLine();
            sb.AppendLine("LinuXperience only (its own processes, measured separately from the whole PC)");
            if (b is null) sb.AppendLine("  No LinuXperience run recorded yet.");
            else sb.AppendLine($"  CPU {S(b.AppCpu, "0.00")} % of the PC   memory {S(b.AppMem, "0")} MB");
            if (a is null || b is null)
            {
                sb.AppendLine();
                sb.AppendLine("A baseline AND a LinuXperience run are both needed to compare.");
                sb.AppendLine();
                sb.AppendLine(HowToMeasure());
            }
        }
        if (loadProblems.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Files with problems");
            foreach (var p in loadProblems) sb.AppendLine("  " + p);
        }
        return sb.ToString().TrimEnd();
    }

    public static (IReadOnlyList<ResourceRun> Runs, IReadOnlyList<string> Problems) LoadFolder(string dir)
    {
        var runs = new List<ResourceRun>();
        var problems = new List<string>();
        if (!Directory.Exists(dir)) return (runs, problems);
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "res-*.csv").OrderBy(f => f, StringComparer.Ordinal).Take(50))
            {
                var label = Path.GetFileNameWithoutExtension(file);
                try
                {
                    if (new FileInfo(file).Length > 4L * 1024 * 1024) { problems.Add(label + ": file is too large."); continue; }
                    var run = ResourceCsv.Parse(label, File.ReadAllText(file));
                    if (run.Condition is not ("baseline" or "linuxperience") || run.Samples.Count == 0) { problems.Add(label + ": " + (run.Problems.FirstOrDefault() ?? "no readings")); continue; }
                    runs.Add(run);
                    foreach (var p in run.Problems) problems.Add(label + ": " + p);
                }
                catch (Exception ex) { problems.Add(label + ": " + ex.Message); }
            }
        }
        catch (Exception ex) { problems.Add("Cannot read " + dir + ": " + ex.Message); }
        return (runs, problems);
    }

    public static string LoadReport(string dir)
    {
        var (runs, problems) = LoadFolder(dir);
        return Build(runs, problems, dir);
    }
}
