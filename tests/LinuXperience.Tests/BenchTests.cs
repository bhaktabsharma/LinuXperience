using LinuXperience.Core.Bench;

namespace LinuXperience.Tests;

public static class BenchTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 25, 10, 0, 0, TimeSpan.Zero);

    /// <summary>Synthetic run with a KNOWN drain rate, rounded to whole percent like real Windows readings.</summary>
    public static BenchRun Synth(string label, string cond, double start, double perHour, int minutes = 60, double noiseSd = 0.0, int seed = 1, int stepMin = 1)
    {
        var rng = new Random(seed); var list = new List<BenchSample>();
        for (var m = 0; m <= minutes; m += stepMin)
        {
            var noise = noiseSd == 0 ? 0 : noiseSd * Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
            var pct = (int)Math.Clamp(Math.Round(start - perHour * m / 60.0 + noise), 0, 100);
            list.Add(new BenchSample(T0.AddMinutes(m), pct, false));
        }
        return new BenchRun(label, cond, list, Array.Empty<string>());
    }

    public static void RunAll()
    {
        T.Run("LinearFit: exact line, quantization floor, too-few points", () =>
        {
            var pts = Enumerable.Range(0, 10).Select(i => ((double)i, 3.0 - 0.5 * i)).ToList();
            var f = LinearFit.Fit(pts)!.Value; T.True(Math.Abs(f.Slope + 0.5) < 1e-9 && Math.Abs(f.Intercept - 3.0) < 1e-9 && f.SlopeStdErr < 1e-9);
            T.True(Math.Abs(LinearFit.Fit(pts, 1.0)!.Value.SlopeStdErr - Math.Sqrt(1.0 / 12 / 82.5)) < 1e-9, "floor must equal sqrt(q^2/12/Sxx)");
            T.True(LinearFit.Fit(pts.Take(2).ToList()) is null);
            T.True(LinearFit.Fit(Enumerable.Repeat((1.0, 2.0), 5).ToList()) is null, "no spread in x");
        });

        T.Run("BenchCsv: round-trip, tolerant of a truncated last line", () =>
        {
            var run = Synth("x", BenchCondition.Baseline, 80, 10, 30);
            var text = BenchCsv.ToText(run.Condition, run.Samples);
            var back = BenchCsv.Parse("x", text);
            T.Eq(run.Samples.Count, back.Samples.Count); T.Eq("baseline", back.Condition); T.Eq(0, back.Problems.Count);
            T.Eq(run.Samples[5].TimeUtc, back.Samples[5].TimeUtc); T.Eq(run.Samples[5].Percent, back.Samples[5].Percent);
            var cut = BenchCsv.Parse("x", text + "2026-11-25T11:3");
            T.Eq(run.Samples.Count, cut.Samples.Count); T.Eq(1, cut.Problems.Count);
            T.True(BenchCsv.Parse("x", "utc,percent,on_ac\n1,2,3").Problems.Count >= 2, "no header/condition and a bad row are reported");
            T.True(BenchCsv.Parse("x", BenchCsv.Header("sideways")).Problems.Any(p => p.Contains("condition")));
        });

        T.Run("DrainAnalyzer recovers a known 10 %/h drain (60 min, whole-percent readings)", () =>
        {
            foreach (var start in new[] { 87.0, 80.3, 95.7, 64.1 })
            {
                var e = DrainAnalyzer.Estimate(Synth("r", BenchCondition.Baseline, start, 10));
                T.True(e.Valid, e.Problem ?? ""); T.True(Math.Abs(e.PercentPerHour - 10) < 0.4, $"start {start}: got {e.PercentPerHour}");
                T.True(e.StdErr > 0 && e.StdErr < 0.6);
            }
            var noisy = DrainAnalyzer.Estimate(Synth("n", BenchCondition.Baseline, 90, 8, 90, noiseSd: 0.6, seed: 5, stepMin: 2));
            T.True(noisy.Valid && Math.Abs(noisy.PercentPerHour - 8) < 3 * noisy.StdErr + 0.3, $"noisy: {noisy.PercentPerHour} +/- {noisy.StdErr}");
        });

        T.Run("DrainAnalyzer rejects unusable runs with a reason", () =>
        {
            T.True(!DrainAnalyzer.Estimate(Synth("a", "baseline", 80, 10, 5)).Valid, "too short");
            var ac = Synth("a", "baseline", 80, 10); var s = ac.Samples.ToList(); s[30] = s[30] with { OnAc = true };
            T.True(DrainAnalyzer.Estimate(ac with { Samples = s }).Problem!.Contains("AC"));
            var gap = Synth("g", "baseline", 80, 10, 120, stepMin: 1).Samples.Where(x => x.TimeUtc < T0.AddMinutes(40) || x.TimeUtc > T0.AddMinutes(70)).ToList();
            T.True(DrainAnalyzer.Estimate(new BenchRun("g", "baseline", gap, Array.Empty<string>())).Problem!.Contains("gap"));
            var charging = Synth("c", "baseline", 50, -10);
            T.True(!DrainAnalyzer.Estimate(charging).Valid, "rising battery");
            T.True(!DrainAnalyzer.Estimate(Synth("u", "weird", 80, 10)).Valid, "unknown condition");
            T.True(!DrainAnalyzer.Estimate(Synth("f", "baseline", 80, 10, 18, stepMin: 2)).Valid, "few readings");
        });

        T.Run("Compare: not measured / met / inconclusive / exceeded", () =>
        {
            DrainEstimate E(string c, double rate, int seed) => DrainAnalyzer.Estimate(Synth(c + seed, c, 90, rate, 60, seed: seed));
            T.Eq(TargetOutcome.NotMeasured, BenchCompare.Compare(new[] { E("baseline", 10, 1) }).Target);
            T.True(!BenchCompare.Compare(Array.Empty<DrainEstimate>()).HasBoth);

            var met = BenchCompare.Compare(new[] { E("baseline", 10, 1), E("linuxperience", 10.2, 2) });
            T.Eq(TargetOutcome.Met, met.Target); T.True(!met.SignificantDifference || Math.Abs(met.Difference) < 0.6, "diff " + met.Difference);

            var inc = BenchCompare.Compare(new[] { E("baseline", 10, 1), E("linuxperience", 11.0, 2) });
            T.Eq(TargetOutcome.Inconclusive, inc.Target);

            var bad = BenchCompare.Compare(new[] { E("baseline", 10, 1), E("linuxperience", 12.5, 2) });
            T.Eq(TargetOutcome.Exceeded, bad.Target); T.True(bad.SignificantDifference && bad.RelativePercent > 15);

            var faster = BenchCompare.Compare(new[] { E("baseline", 10, 1), E("linuxperience", 8.0, 2) });
            T.True(faster.SignificantDifference && faster.Difference < 0 && faster.Target == TargetOutcome.Met);
        });

        T.Run("Compare: ABBA pooling uses all valid runs and ignores invalid ones", () =>
        {
            var runs = new[]
            {
                DrainAnalyzer.Estimate(Synth("a1", "baseline", 90, 10, seed: 1)), DrainAnalyzer.Estimate(Synth("b1", "linuxperience", 90, 10.4, seed: 2)),
                DrainAnalyzer.Estimate(Synth("b2", "linuxperience", 90, 10.2, seed: 3)), DrainAnalyzer.Estimate(Synth("a2", "baseline", 90, 10.1, seed: 4)),
                DrainAnalyzer.Estimate(Synth("bad", "baseline", 90, 30, 5)),
            };
            var c = BenchCompare.Compare(runs);
            T.Eq(2, c.BaselineRuns); T.Eq(2, c.TreatmentRuns); T.True(Math.Abs(c.Difference - 0.25) < 0.4, "diff " + c.Difference);
        });

        T.Run("Report: with no data it claims NOTHING and explains how to measure", () =>
        {
            var r = BenchReport.Build(Array.Empty<BenchRun>(), Array.Empty<string>());
            T.True(r.Contains("No battery measurements yet") && r.Contains("record --condition baseline"));
            T.True(!r.Contains("%/h"), "must not print any drain figure"); T.True(!r.Contains("saving") || r.Contains("no battery savings"));
        });

        T.Run("Report: baseline only is flagged as incomplete; full data shows ranges, verdict and target", () =>
        {
            var one = BenchReport.Build(new[] { Synth("a", "baseline", 90, 10) }, Array.Empty<string>());
            T.True(one.Contains("Not enough valid data to compare") && !one.Contains("Difference:"));
            var full = BenchReport.Build(new[] { Synth("a", "baseline", 90, 10), Synth("b", "linuxperience", 90, 12.5, seed: 2) }, new[] { "x.csv: broken" });
            T.True(full.Contains("Difference:") && full.Contains("NOT met") && full.Contains("measurably faster") && full.Contains("x.csv: broken"));
            T.True(full.Contains("+/-"));
        });

        T.Run("BenchFolder: loads recorded files, lists bad ones, handles a missing folder", () =>
        {
            var dir = T.TempDir();
            File.WriteAllText(Path.Combine(dir, "a.csv"), BenchCsv.ToText("baseline", Synth("a", "baseline", 90, 10).Samples));
            File.WriteAllText(Path.Combine(dir, "b.csv"), BenchCsv.ToText("linuxperience", Synth("b", "linuxperience", 90, 10.1, seed: 2).Samples));
            File.WriteAllText(Path.Combine(dir, "junk.csv"), "hello");
            File.WriteAllText(Path.Combine(dir, "ignored.txt"), "x");
            var (runs, problems) = BenchFolder.Load(dir);
            T.Eq(2, runs.Count); T.Eq(1, problems.Count, string.Join("; ", problems));
            var report = BenchFolder.LoadReport(dir); T.True(report.Contains("Difference:") && report.Contains("junk"));
            T.True(BenchFolder.LoadReport(Path.Combine(dir, "nope")).Contains("No battery measurements yet"));
        });
    }
}
