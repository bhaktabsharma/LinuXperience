using LinuXperience.Core.Bench;

namespace LinuXperience.Core.Power;

public sealed record BatterySample(DateTimeOffset TimeUtc, int Percent, bool OnBattery);

/// <summary>In-memory only: no disk writes. Holds the last few hours of readings taken while LinuXperience is running.</summary>
public sealed class BatteryHistory
{
    private readonly int _capacity;
    private readonly List<BatterySample> _samples = new();

    public BatteryHistory(int capacity = 720) => _capacity = Math.Max(10, capacity);

    public IReadOnlyList<BatterySample> Samples => _samples;

    public void Add(DateTimeOffset now, PowerSnapshot p)
    {
        if (!p.Known || !p.HasBattery || p.BatteryPercent is not int pct) return;
        var onBattery = p.OnBattery;
        if (_samples.Count > 0)
        {
            var last = _samples[^1];
            // Skip exact repeats within 20 s (several events for one change), keep everything else for the rate fit.
            if (last.Percent == pct && last.OnBattery == onBattery && now - last.TimeUtc < TimeSpan.FromSeconds(20)) return;
        }
        _samples.Add(new BatterySample(now, pct, onBattery));
        if (_samples.Count > _capacity) _samples.RemoveRange(0, _samples.Count - _capacity);
    }

    /// <summary>
    /// Drain in percentage points per hour over the latest uninterrupted stretch on battery, or null when there is
    /// not enough data yet (needs at least 15 minutes and 5 readings, so a single 1% step cannot mislead).
    /// </summary>
    public (double PercentPerHour, double StdErr, TimeSpan Window)? CurrentDrain()
    {
        var run = new List<BatterySample>();
        for (var i = _samples.Count - 1; i >= 0 && _samples[i].OnBattery; i--) run.Add(_samples[i]);
        run.Reverse();
        if (run.Count < 5) return null;
        var span = run[^1].TimeUtc - run[0].TimeUtc;
        if (span < TimeSpan.FromMinutes(15)) return null;

        var pts = run.Select(s => ((s.TimeUtc - run[0].TimeUtc).TotalHours, (double)s.Percent)).ToList();
        var fit = LinearFit.Fit(pts, yQuantization: 1.0);
        return fit is null ? null : (-fit.Value.Slope, fit.Value.SlopeStdErr, span);
    }
}
