using System.Runtime.Versioning;
using LinuXperience.Core.Performance;

namespace LinuXperience.Platform.Windows;

[SupportedOSPlatform("windows")]
public static class CapabilityDetector
{
    /// <summary>One-time probe (no polling): RAM, cores, battery, Windows build.</summary>
    public static SystemCapabilities Detect()
    {
        var ramMb = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (1024 * 1024);
        var power = new WindowsPowerSource().Read();
        return new SystemCapabilities(ramMb, Environment.ProcessorCount, power.HasBattery, power.OnBattery, Environment.OSVersion.Version.Build);
    }
}
