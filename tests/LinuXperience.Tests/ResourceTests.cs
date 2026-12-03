using LinuXperience.Core.Resources;

namespace LinuXperience.Tests;

public static class ResourceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 26, 9, 0, 0, TimeSpan.Zero);

    private static ResourceRun Synth(string label, string cond, double cpu, double mem, int procs, double appCpu, double appMem, int n = 60, int seed = 1)
    {
        var r = new Random(seed);
        var list = Enumerable.Range(0, n).Select(i => new ResourceSample(T0.AddSeconds(i * 5),
            Math.Clamp(cpu + (r.NextDouble() - 0.5) * 2, 0, 100), mem + (r.NextDouble() - 0.5) * 40, procs + r.Next(-2, 3),
            Math.Max(0, appCpu + (r.NextDouble() - 0.5) * 0.02), Math.Max(0, appMem + (r.NextDouble() - 0.5) * 4))).ToList();
        return new ResourceRun(label, cond, list, Array.Empty<string>());
    }

    public static void RunAll()
    {
        T.Run("CpuMath: kernel time includes idle; clamps; zero deltas", () =>
        {
            T.Eq(50.0, CpuMath.SystemCpuPercent(idleDelta: 50, kernelDelta: 60, userDelta: 40));      // total 100, idle 50
            T.Eq(0.0, CpuMath.SystemCpuPercent(100, 100, 0)); T.Eq(0.0, CpuMath.SystemCpuPercent(0, 0, 0)); T.Eq(0.0, CpuMath.SystemCpuPercent(500, 100, 100), "idle > total clamps to 0");
            T.Eq(100.0, CpuMath.SystemCpuPercent(0, 10, 90));
            T.Eq(12.5, CpuMath.ProcessCpuPercent(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), 8)); T.Eq(0.0, CpuMath.ProcessCpuPercent(TimeSpan.FromSeconds(1), TimeSpan.Zero, 8));
            T.Eq(100.0, CpuMath.ProcessCpuPercent(TimeSpan.FromSeconds(50), TimeSpan.FromSeconds(1), 2));
        });

        T.Run("Stat: mean, standard error, edge cases", () =>
        {
            var s = Stat.Of(new[] { 2.0, 4, 4, 4, 5, 5, 7, 9 }); T.Eq(5.0, s.Mean); T.True(Math.Abs(s.StdErr - Math.Sqrt(32.0 / 7) / Math.Sqrt(8)) < 1e-9);
            T.True(double.IsNaN(Stat.Of(Array.Empty<double>()).Mean)); T.True(double.IsNaN(Stat.Of(new[] { 3.0 }).StdErr));
        });

        T.Run("ResourceCsv: round-trip, truncated line tolerated, bad files reported", () =>
        {
            var run = Synth("x", "baseline", 3, 6000, 200, 0, 0, 20);
            var text = ResourceCsv.Header("baseline") + string.Concat(run.Samples.Select(ResourceCsv.Row));
            var back = ResourceCsv.Parse("x", text); T.Eq(20, back.Samples.Count); T.Eq(0, back.Problems.Count); T.Eq("baseline", back.Condition);
            T.True(Math.Abs(back.Samples[3].SysMemMb - run.Samples[3].SysMemMb) < 0.06);
            T.Eq(1, ResourceCsv.Parse("x", text + "2026-11-26T09:").Problems.Count);
            T.True(ResourceCsv.Parse("x", "hello").Problems.Count >= 2); T.True(ResourceCsv.Parse("x", ResourceCsv.Header("nope")).Problems.Any(p => p.Contains("condition")));
            T.Eq(0, ResourceCsv.Parse("x", ResourceCsv.Header("baseline") + "2026-11-26T09:00:00Z,150,1,1,0,0\n").Samples.Count, "CPU over 100% is rejected");
        });

        T.Run("ResourceReport: no data claims nothing; needs both conditions; separates PC from LinuXperience", () =>
        {
            var none = ResourceReport.Build(Array.Empty<ResourceRun>(), Array.Empty<string>());
            T.True(none.Contains("No resource measurements yet") && none.Contains("resources record --condition baseline") && !none.Contains("+/-"));
            var onlyA = ResourceReport.Build(new[] { Synth("a", "baseline", 3, 6000, 200, 0, 0) }, Array.Empty<string>());
            T.True(onlyA.Contains("A baseline AND a LinuXperience run") && !onlyA.Contains("Difference:"));
            var short1 = ResourceReport.Build(new[] { Synth("a", "baseline", 3, 6000, 200, 0, 0, n: 5) }, Array.Empty<string>());
            T.True(short1.Contains("No resource measurements yet"), "runs under 12 readings are not used");
        });

        T.Run("ResourceReport: recovers known differences and flags noise", () =>
        {
            var runs = new[] { Synth("a", "baseline", 3.0, 6000, 200, 0, 0, seed: 1), Synth("b", "linuxperience", 3.3, 6090, 203, 0.05, 62, seed: 2) };
            var text = ResourceReport.Build(runs, Array.Empty<string>());
            T.True(text.Contains("Whole PC") && text.Contains("LinuXperience only") && text.Contains("Difference:"));
            var b = ResourceReport.Summarize(runs, "linuxperience")!; var a = ResourceReport.Summarize(runs, "baseline")!;
            T.True(Math.Abs((b.SysMem.Mean - a.SysMem.Mean) - 90) < 15, "memory difference " + (b.SysMem.Mean - a.SysMem.Mean));
            T.True(Math.Abs(b.AppMem.Mean - 62) < 2 && Math.Abs(b.AppCpu.Mean - 0.05) < 0.01); T.True(Math.Abs(a.AppMem.Mean) < 1, "baseline has no LinuXperience process");
            T.True(text.Contains("(measurable)") && text.Contains("memory"));
            var same = ResourceReport.Build(new[] { Synth("a", "baseline", 3, 6000, 200, 0, 0, seed: 3), Synth("b", "linuxperience", 3, 6000, 200, 0.02, 60, seed: 4) }, Array.Empty<string>());
            T.True(same.Contains("(within noise)"), same);
        });

        T.Run("ResourceReport folder: loads res-*.csv only, lists bad files, handles a missing folder", () =>
        {
            var dir = T.TempDir();
            foreach (var (name, run) in new[] { ("res-a.csv", Synth("a", "baseline", 3, 6000, 200, 0, 0)), ("res-b.csv", Synth("b", "linuxperience", 3.1, 6050, 201, 0.04, 61, seed: 2)) })
                File.WriteAllText(Path.Combine(dir, name), ResourceCsv.Header(run.Condition) + string.Concat(run.Samples.Select(ResourceCsv.Row)));
            File.WriteAllText(Path.Combine(dir, "res-junk.csv"), "junk"); File.WriteAllText(Path.Combine(dir, "bench-battery.csv"), "not ours");
            var (runs, problems) = ResourceReport.LoadFolder(dir); T.Eq(2, runs.Count); T.Eq(1, problems.Count);
            T.True(ResourceReport.LoadReport(dir).Contains("Difference:")); T.True(ResourceReport.LoadReport(Path.Combine(dir, "x")).Contains("No resource measurements yet"));
        });

        T.Run("MemoryTrim runs without throwing and does not grow memory", () =>
        {
            var before = GC.GetTotalMemory(false); var junk = new byte[8_000_000]; GC.KeepAlive(junk); junk = null!;
            MemoryTrim.Run(); T.True(GC.GetTotalMemory(true) < before + 4_000_000);
        });
    }
}
