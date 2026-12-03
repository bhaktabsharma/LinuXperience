namespace LinuXperience.Core.Bench;

public static class BenchFolder
{
    public const int MaxFiles = 50;
    public const long MaxFileBytes = 2L * 1024 * 1024;

    public static (IReadOnlyList<BenchRun> Runs, IReadOnlyList<string> Problems) Load(string dir)
    {
        var runs = new List<BenchRun>();
        var problems = new List<string>();
        if (!Directory.Exists(dir)) return (runs, problems);
        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*.csv").OrderBy(f => f, StringComparer.Ordinal).Take(MaxFiles))
            {
                var label = Path.GetFileNameWithoutExtension(file);
                try
                {
                    if (new FileInfo(file).Length > MaxFileBytes) { problems.Add(label + ": file is too large."); continue; }
                    var run = BenchCsv.Parse(label, File.ReadAllText(file));
                    if (!BenchCondition.IsValid(run.Condition) || run.Samples.Count == 0)
                    {
                        problems.Add(label + ": " + (run.Problems.FirstOrDefault() ?? "no readings"));
                        continue;
                    }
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
        var (runs, problems) = Load(dir);
        return BenchReport.Build(runs, problems, dir);
    }
}
