namespace LinuXperience.Core.Bench;

public enum TargetOutcome { NotMeasured, Met, Exceeded, Inconclusive }

public sealed record BenchComparison(
    bool HasBoth,
    double BaselineDrain, double BaselineStdErr, int BaselineRuns,
    double TreatmentDrain, double TreatmentStdErr, int TreatmentRuns,
    double Difference, double DifferenceStdErr, double RelativePercent,
    bool SignificantDifference, TargetOutcome Target);

public static class BenchCompare
{
    /// <summary>The goal from the project spec, read as: at most 1 extra percentage point of battery per hour.</summary>
    public const double TargetExtraPercentPointsPerHour = 1.0;

    /// <summary>Intervals are +/- 2 standard errors (about 95% if the workload was steady).</summary>
    public static BenchComparison Compare(IEnumerable<DrainEstimate> estimates)
    {
        var valid = estimates.Where(e => e.Valid).ToList();
        var a = valid.Where(e => e.Condition == BenchCondition.Baseline).ToList();
        var b = valid.Where(e => e.Condition == BenchCondition.LinuXperience).ToList();
        if (a.Count == 0 || b.Count == 0)
        {
            var (ma, sa) = a.Count > 0 ? Pool(a) : (double.NaN, double.NaN);
            var (mb, sb) = b.Count > 0 ? Pool(b) : (double.NaN, double.NaN);
            return new BenchComparison(false, ma, sa, a.Count, mb, sb, b.Count, double.NaN, double.NaN, double.NaN, false, TargetOutcome.NotMeasured);
        }

        var (meanA, seA) = Pool(a);
        var (meanB, seB) = Pool(b);
        var diff = meanB - meanA;
        var seDiff = Math.Sqrt(seA * seA + seB * seB);
        var rel = meanA > 0 ? diff / meanA * 100.0 : double.NaN;
        var significant = Math.Abs(diff) > 2 * seDiff;
        var target = diff + 2 * seDiff <= TargetExtraPercentPointsPerHour ? TargetOutcome.Met
                   : diff - 2 * seDiff > TargetExtraPercentPointsPerHour ? TargetOutcome.Exceeded
                   : TargetOutcome.Inconclusive;
        return new BenchComparison(true, meanA, seA, a.Count, meanB, seB, b.Count, diff, seDiff, rel, significant, target);
    }

    /// <summary>Inverse-variance weighted mean of several runs of one condition.</summary>
    private static (double Mean, double StdErr) Pool(IReadOnlyList<DrainEstimate> runs)
    {
        double sumW = 0, sumWx = 0;
        foreach (var r in runs)
        {
            var v = Math.Max(r.StdErr, 0.05);
            var w = 1.0 / (v * v);
            sumW += w;
            sumWx += w * r.PercentPerHour;
        }
        return (sumWx / sumW, Math.Sqrt(1.0 / sumW));
    }
}
