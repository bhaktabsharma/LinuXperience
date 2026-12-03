using System.Runtime.Versioning;
using LinuXperience.Core.Power;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Reads AC/battery state with GetSystemPowerStatus. Called only when Windows signals a power change,
/// when settings change, or while the dashboard is open and focused.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsPowerSource : IPowerSource
{
    public PowerSnapshot Read()
    {
        if (!NativeMethods.TryGetPowerStatus(out var s)) return PowerSnapshot.Unknown;

        // BatteryFlag: 128 = no system battery, 255 = unknown. ACLineStatus: 0 = battery, 1 = AC, 255 = unknown.
        var hasBattery = s.BatteryFlag != 255 && (s.BatteryFlag & 128) == 0;
        var known = s.AcLine != 255;
        var onBattery = hasBattery && s.AcLine == 0;
        var charging = hasBattery && (s.BatteryFlag & 8) != 0;
        int? percent = s.Percent <= 100 ? s.Percent : null;
        TimeSpan? left = onBattery && s.SecondsLeft >= 0 ? TimeSpan.FromSeconds(s.SecondsLeft) : null;
        var saver = (s.SystemFlag & 1) != 0;   // Windows Battery Saver
        return new PowerSnapshot(hasBattery, onBattery, charging, hasBattery ? percent : null, left, saver, known);
    }
}
