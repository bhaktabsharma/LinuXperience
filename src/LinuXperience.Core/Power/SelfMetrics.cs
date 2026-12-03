using System.Diagnostics;

namespace LinuXperience.Core.Power;

public sealed record SelfMetrics(double WorkingSetMb, double PrivateMb, TimeSpan CpuTime, TimeSpan Uptime, int Threads);

/// <summary>LinuXperience's OWN footprint (this process only). Total Windows usage is deliberately not mixed in.</summary>
public static class SelfMetricsReader
{
    public static SelfMetrics? Read()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return new SelfMetrics(p.WorkingSet64 / 1048576.0, p.PrivateMemorySize64 / 1048576.0,
                p.TotalProcessorTime, DateTime.Now - p.StartTime, p.Threads.Count);
        }
        catch { return null; }
    }

    /// <summary>CPU use as a percentage of the whole machine (all cores) over an interval.</summary>
    public static double CpuPercent(TimeSpan cpuDelta, TimeSpan wallDelta, int cores)
    {
        if (wallDelta <= TimeSpan.Zero || cores <= 0) return 0;
        return Math.Max(0, cpuDelta.TotalSeconds / wallDelta.TotalSeconds / cores * 100.0);
    }
}
