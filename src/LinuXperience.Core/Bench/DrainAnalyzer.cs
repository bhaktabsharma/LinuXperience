namespace LinuXperience.Core.Bench;

public sealed record DrainEstimate(
    string Label, string Condition, bool Valid, string? Problem,
    double PercentPerHour, double StdErr, int Samples, TimeSpan Duration, int StartPercent, int EndPercent);

public static class DrainAnalyzer
{
    public const int MinSamples = 10;
    public static readonly TimeSpan MinDuration = TimeSpan.FromMinutes(20);

    /// <summary>Battery drain in percentage points per hour for one run, or an explanation of why the run cannot be used.</summary>
    public static DrainEstimate Estimate(BenchRun run)
    {
        DrainEstimate Invalid(string why, int n = 0, TimeSpan? d = null, int a = 0, int b = 0) =>
            new(run.Label, run.Condition, false, why, double.NaN, double.NaN, n, d ?? TimeSpan.Zero, a, b);

        if (!BenchCondition.IsValid(run.Condition)) return Invalid("unknown condition");
        var s = run.Samples.OrderBy(x => x.TimeUtc).ToList();
        if (s.Count < MinSamples) return Invalid($"only {s.Count} readings (need {MinSamples}+)", s.Count);

        var duration = s[^1].TimeUtc - s[0].TimeUtc;
        var start = s[0].Percent;
        var end = s[^1].Percent;
        if (s.Any(x => x.OnAc)) return Invalid("AC power was connected during the run", s.Count, duration, start, end);
        if (duration < MinDuration) return Invalid($"run was {duration.TotalMinutes:0} min (need {MinDuration.TotalMinutes:0}+)", s.Count, duration, start, end);

        var gaps = s.Zip(s.Skip(1), (a, b) => b.TimeUtc - a.TimeUtc).OrderBy(g => g).ToList();
        var median = gaps[gaps.Count / 2];
        var limit = TimeSpan.FromTicks(Math.Max(TimeSpan.FromMinutes(5).Ticks, median.Ticks * 5));
        if (gaps[^1] > limit) return Invalid($"{gaps[^1].TotalMinutes:0}-minute gap in readings (sleep or paused recorder)", s.Count, duration, start, end);
        if (end > start) return Invalid("battery level rose during the run (charging?)", s.Count, duration, start, end);

        var pts = s.Select(x => ((x.TimeUtc - s[0].TimeUtc).TotalHours, (double)x.Percent)).ToList();
        var fit = LinearFit.Fit(pts, yQuantization: 1.0);
        if (fit is null) return Invalid("not enough spread in time to fit a rate", s.Count, duration, start, end);
        return new DrainEstimate(run.Label, run.Condition, true, null, -fit.Value.Slope, fit.Value.SlopeStdErr, s.Count, duration, start, end);
    }
}
