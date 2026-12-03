using System.Globalization;
using System.Text;

namespace LinuXperience.Core.Bench;

public static class BenchReport
{
    private static string N(double v, string f = "0.0") => v.ToString(f, CultureInfo.InvariantCulture);
    private static string Signed(double v) => (v >= 0 ? "+" : "-") + Math.Abs(v).ToString("0.0", CultureInfo.InvariantCulture);

    public static string HowToMeasure() => string.Join("\n", new[]
    {
        "How to measure (about 2 hours, laptop unplugged the whole time):",
        "  1. Same screen brightness, same Wi-Fi state, no other apps, no charging.",
        "  2. Baseline: choose 'Turn off and restore Windows', close LinuXperience, then run:",
        "       LinuXperience.BatteryBench.exe record --condition baseline --minutes 60",
        "  3. Charge back to a similar level, turn LinuXperience on, then run:",
        "       LinuXperience.BatteryBench.exe record --condition linuxperience --minutes 60",
        "  4. Best: repeat as baseline, linuxperience, linuxperience, baseline to cancel drift.",
        "  5. Open this page again, or run: LinuXperience.BatteryBench.exe report",
    });

    public static string Build(IReadOnlyList<BenchRun> runs, IReadOnlyList<string> loadProblems, string? folder = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Measured battery impact");
        if (folder is not null) sb.AppendLine("Source files: " + folder);
        sb.AppendLine("Every number below comes from recorded runs. Nothing is estimated or assumed.");
        sb.AppendLine("Ranges are +/- 2 standard errors (about 95% if the workload was steady).");
        sb.AppendLine();

        if (runs.Count == 0)
        {
            sb.AppendLine("No battery measurements yet, so no battery savings or costs are claimed.");
            sb.AppendLine();
            sb.AppendLine(HowToMeasure());
            AppendProblems(sb, loadProblems);
            return sb.ToString().TrimEnd();
        }

        var estimates = runs.Select(DrainAnalyzer.Estimate).ToList();
        sb.AppendLine("Runs");
        foreach (var e in estimates.OrderBy(x => x.Label, StringComparer.Ordinal))
        {
            sb.Append("  ").Append(e.Label).Append("  [").Append(e.Condition).Append("]  ")
              .Append(N(e.Duration.TotalMinutes, "0")).Append(" min, ").Append(e.Samples).Append(" readings, ")
              .Append(e.StartPercent).Append("% to ").Append(e.EndPercent).Append("%: ");
            sb.AppendLine(e.Valid
                ? N(e.PercentPerHour) + " +/- " + N(2 * e.StdErr) + " %/h"
                : "not used (" + e.Problem + ")");
        }
        sb.AppendLine();

        var c = BenchCompare.Compare(estimates);
        if (c.BaselineRuns > 0)
            sb.AppendLine($"Baseline (LinuXperience off):  {N(c.BaselineDrain)} +/- {N(2 * c.BaselineStdErr)} %/h from {c.BaselineRuns} valid run(s)");
        if (c.TreatmentRuns > 0)
            sb.AppendLine($"LinuXperience on:              {N(c.TreatmentDrain)} +/- {N(2 * c.TreatmentStdErr)} %/h from {c.TreatmentRuns} valid run(s)");

        if (!c.HasBoth)
        {
            sb.AppendLine();
            sb.AppendLine("Not enough valid data to compare: a valid baseline run AND a valid LinuXperience run are both required.");
            sb.AppendLine();
            sb.AppendLine(HowToMeasure());
        }
        else
        {
            sb.AppendLine($"Difference:                    {Signed(c.Difference)} +/- {N(2 * c.DifferenceStdErr)} %/h ({Signed(c.RelativePercent)}% of the baseline drain)");
            sb.AppendLine();
            sb.AppendLine(c.SignificantDifference
                ? (c.Difference > 0 ? "Result: the LinuXperience runs drained measurably faster."
                                    : "Result: the LinuXperience runs drained measurably slower.")
                : "Result: no difference detectable at this measurement precision.");
            sb.AppendLine(c.Target switch
            {
                TargetOutcome.Met => $"Target (at most {N(BenchCompare.TargetExtraPercentPointsPerHour)} extra %/h): met, including the uncertainty.",
                TargetOutcome.Exceeded => $"Target (at most {N(BenchCompare.TargetExtraPercentPointsPerHour)} extra %/h): NOT met.",
                _ => $"Target (at most {N(BenchCompare.TargetExtraPercentPointsPerHour)} extra %/h): inconclusive. Record longer or more runs.",
            });
        }
        AppendProblems(sb, loadProblems);
        return sb.ToString().TrimEnd();
    }

    private static void AppendProblems(StringBuilder sb, IReadOnlyList<string> problems)
    {
        if (problems.Count == 0) return;
        sb.AppendLine();
        sb.AppendLine("Files with problems");
        foreach (var p in problems) sb.AppendLine("  " + p);
    }
}
