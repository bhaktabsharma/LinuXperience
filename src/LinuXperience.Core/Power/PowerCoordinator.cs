using LinuXperience.Core.Logging;
using LinuXperience.Core.Performance;

namespace LinuXperience.Core.Power;

/// <summary>
/// Event-driven: nothing here polls or owns a timer. The host calls <see cref="Refresh"/> when Windows reports a
/// power change, when settings change, or when the user opens the dashboard. <see cref="DecisionChanged"/> fires only
/// when the outcome actually changes, so consumers (the dock in Phase 3) wake up only when something is different.
/// </summary>
public sealed class PowerCoordinator
{
    private readonly IPowerSource _source;
    private readonly Func<PowerSettings> _settings;
    private readonly Func<PerformanceMode> _userMode;
    private readonly ILog _log;
    private readonly Func<DateTimeOffset> _clock;
    private bool _desktopActive = true;

    public PowerSnapshot Snapshot { get; private set; } = PowerSnapshot.Unknown;
    public PowerDecision Decision { get; private set; }
    public BatteryHistory History { get; } = new();
    public int ReadCount { get; private set; }
    public event Action<PowerDecision>? DecisionChanged;

    public PowerCoordinator(IPowerSource source, Func<PowerSettings> settings, Func<PerformanceMode> userMode,
        ILog? log = null, Func<DateTimeOffset>? clock = null)
    {
        _source = source;
        _settings = settings;
        _userMode = userMode;
        _log = log ?? NullLog.Instance;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Decision = PowerPolicy.Decide(PowerSnapshot.Unknown, _settings(), _userMode(), true);
        Refresh();
    }

    /// <summary>False while the session is locked or the machine is suspending: animations are paused.</summary>
    public bool DesktopActive
    {
        get => _desktopActive;
        set
        {
            if (_desktopActive == value) return;
            _desktopActive = value;
            Refresh();
        }
    }

    public void Refresh()
    {
        try
        {
            Snapshot = _source.Read();
            ReadCount++;
            History.Add(_clock(), Snapshot);
        }
        catch (Exception ex)
        {
            _log.Warn("Could not read power state: " + ex.Message);   // keep the last known snapshot
        }

        var next = PowerPolicy.Decide(Snapshot, _settings(), _userMode(), _desktopActive);
        if (next == Decision) return;
        Decision = next;
        _log.Info($"Power profile: {PowerProfiles.DisplayName(next.Profile)}. {next.Reason}");
        DecisionChanged?.Invoke(next);
    }
}
