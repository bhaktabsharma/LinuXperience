using LinuXperience.Core.Performance;

namespace LinuXperience.Core.Power;

/// <summary>The three power-aware profiles. Each maps 1:1 to a visual mode; Premium is meant for AC power only.</summary>
public enum PowerProfile { BatterySaver, Balanced, PluggedInPremium }

public static class PowerProfiles
{
    public static string DisplayName(PowerProfile p) => p switch
    {
        PowerProfile.BatterySaver => "Battery Saver",
        PowerProfile.PluggedInPremium => "Plugged-in Premium",
        _ => "Balanced",
    };

    public static PowerProfile FromMode(PerformanceMode m) => m switch
    {
        PerformanceMode.UltraLight => PowerProfile.BatterySaver,
        PerformanceMode.PremiumVisual => PowerProfile.PluggedInPremium,
        _ => PowerProfile.Balanced,
    };
}

/// <summary>One reading of the machine's power state. <see cref="Known"/> is false when Windows could not tell AC from battery.</summary>
public sealed record PowerSnapshot(
    bool HasBattery, bool OnBattery, bool Charging, int? BatteryPercent,
    TimeSpan? TimeRemaining, bool WindowsBatterySaverOn, bool Known)
{
    public static readonly PowerSnapshot Unknown = new(false, false, false, null, null, false, false);
}

public interface IPowerSource
{
    PowerSnapshot Read();
}

/// <summary>User choices. Automatic switching is opt-in: it stays off until the user turns it on.</summary>
public sealed class PowerSettings
{
    /// <summary>On battery (or Windows Battery Saver on): switch to Battery Saver automatically. Default: off.</summary>
    public bool AutoSwitchOnBattery { get; set; }
    /// <summary>On AC power: use Plugged-in Premium instead of the chosen mode. Default: off.</summary>
    public bool UsePremiumOnAc { get; set; }
    /// <summary>On battery: turn off blur, transparency and expensive animations. Default: on.</summary>
    public bool ReduceEffectsOnBattery { get; set; } = true;
}

/// <summary>What the desktop components should do right now. Phase 3 components read <see cref="Effects"/>.</summary>
public sealed record PowerDecision(PowerProfile Profile, PerformanceMode Mode, ModeProfile Effects, bool OnBattery, string Reason);
