using LinuXperience.Core.Performance;

namespace LinuXperience.Core.Power;

/// <summary>Pure decision logic (no Windows calls, no I/O), so every case is unit-tested.</summary>
public static class PowerPolicy
{
    public static PowerDecision Decide(PowerSnapshot p, PowerSettings s, PerformanceMode userMode, bool desktopActive)
    {
        // Desktop PCs (no battery) and unknown readings count as plugged in: we never degrade visuals on a guess.
        var onBattery = p.Known && p.HasBattery && p.OnBattery;
        var lowPower = onBattery || (p.Known && p.WindowsBatterySaverOn);
        var mode = userMode;
        string reason;

        if (s.AutoSwitchOnBattery && lowPower)
        {
            mode = PerformanceMode.UltraLight;
            reason = onBattery
                ? "On battery, and you allowed automatic switching: Battery Saver is active."
                : "Windows Battery Saver is on, and you allowed automatic switching: Battery Saver is active.";
        }
        else if (!onBattery)
        {
            if (s.UsePremiumOnAc)
            {
                mode = PerformanceMode.PremiumVisual;
                reason = "Plugged in: Plugged-in Premium is active.";
            }
            else
            {
                reason = p.Known ? $"Plugged in: using your chosen mode ({ModeLabel(mode)})."
                                 : $"Power source unknown: treating it as plugged in ({ModeLabel(mode)}).";
            }
        }
        else if (mode == PerformanceMode.PremiumVisual && s.ReduceEffectsOnBattery)
        {
            mode = PerformanceMode.Balanced;
            reason = "On battery: Premium needs AC power, so Balanced is used.";
        }
        else
        {
            reason = $"On battery: using your chosen mode ({ModeLabel(mode)}).";
        }

        var fx = ModeProfiles.For(mode);
        if (lowPower && s.ReduceEffectsOnBattery)
            fx = fx with { Blur = false, Transparency = false, ExpensiveAnimations = false };

        if (!desktopActive)
        {
            fx = fx with { Animations = false, ExpensiveAnimations = false, HoverEffects = false };
            reason += " The desktop is idle or locked, so animations are paused.";
        }

        return new PowerDecision(PowerProfiles.FromMode(mode), mode, fx, onBattery, reason);
    }

    private static string ModeLabel(PerformanceMode m) => m switch
    {
        PerformanceMode.UltraLight => "Ultra Light",
        PerformanceMode.PremiumVisual => "Premium Visual",
        _ => "Balanced",
    };
}
