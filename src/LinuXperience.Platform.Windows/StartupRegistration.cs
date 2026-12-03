using System.Runtime.Versioning;
using Microsoft.Win32;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Optional "start the dock at sign-in" through the standard per-user Run key (no services, no scheduled tasks, no admin rights).
/// Only ever added when the user ticks the box, and removed by unticking it or by uninstalling.
/// </summary>
[SupportedOSPlatform("windows")]
public static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "LinuXperience";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string s && s.Length > 0;
    }

    public static void Enable(string exePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true)
            ?? throw new InvalidOperationException("Cannot open the Windows startup list.");
        key.SetValue(ValueName, $"\"{exePath}\" --dock", RegistryValueKind.String);
    }

    /// <summary>
    /// Returns true if an entry existed and was removed. When <paramref name="expectedExePath"/> is given, the entry is removed only if it
    /// still launches that executable: a value that someone re-pointed at another program is left alone.
    /// </summary>
    public static bool Disable(string? expectedExePath = null)
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        if (key?.GetValue(ValueName) is not string current) return false;
        if (expectedExePath is { Length: > 0 } &&
            current.IndexOf(expectedExePath, StringComparison.OrdinalIgnoreCase) < 0)
            return false;
        key.DeleteValue(ValueName, throwOnMissingValue: false);
        return true;
    }
}
