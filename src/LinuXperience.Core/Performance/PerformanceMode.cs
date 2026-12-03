namespace LinuXperience.Core.Performance;

public enum PerformanceMode { UltraLight, Balanced, PremiumVisual }

/// <summary>What each mode allows. Phase 2 stores the chosen mode; the dock/launcher (Phase 3) read these flags.</summary>
public sealed record ModeProfile(bool Animations, bool Transparency, bool Blur, bool Widgets, bool HoverEffects, bool ExpensiveAnimations);

public static class ModeProfiles
{
    public static ModeProfile For(PerformanceMode mode) => mode switch
    {
        PerformanceMode.UltraLight => new ModeProfile(false, false, false, false, false, false),
        PerformanceMode.Balanced => new ModeProfile(true, true, false, false, true, false),
        PerformanceMode.PremiumVisual => new ModeProfile(true, true, true, true, true, true),
        _ => new ModeProfile(true, true, false, false, true, false),
    };
}

public sealed record SystemCapabilities(long TotalRamMb, int LogicalCores, bool HasBattery, bool OnBattery, int WindowsBuild)
{
    public const int MinSupportedBuild = 17763; // Windows 10 1809
    public bool IsSupportedWindows => WindowsBuild >= MinSupportedBuild;
}

public sealed record ModeRecommendation(PerformanceMode Mode, string Reason);

public static class ModeRecommender
{
    public static ModeRecommendation Recommend(SystemCapabilities c)
    {
        if (c.TotalRamMb < 4096 || c.LogicalCores <= 2)
            return new(PerformanceMode.UltraLight, "Limited RAM or CPU cores: Ultra Light keeps the desktop responsive.");
        if (c.OnBattery && c.TotalRamMb < 8192)
            return new(PerformanceMode.UltraLight, "Running on battery with modest RAM: Ultra Light saves power.");
        if (c.OnBattery)
            return new(PerformanceMode.Balanced, "Running on battery: Balanced limits effects to save power.");
        if (c.TotalRamMb >= 16384 && c.LogicalCores >= 8)
            return new(PerformanceMode.PremiumVisual, "Plenty of RAM and cores: Premium Visual is comfortable.");
        return new(PerformanceMode.Balanced, "Balanced suits most PCs.");
    }
}
