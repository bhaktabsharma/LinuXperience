using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace LinuXperience.Platform.Windows;

internal static class NativeMethods
{
    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const uint SPI_SETDESKWALLPAPER = 0x0014;
    private const uint SPIF_UPDATEINIFILE = 0x01;
    private const uint WM_SETTINGCHANGE = 0x001A;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoGet(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool SystemParametersInfoSet(uint uiAction, uint uiParam, string pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW", SetLastError = true)]
    private static extern bool SystemParametersInfoPtr(uint uiAction, uint uiParam, IntPtr pvParam, uint fWinIni);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, UIntPtr wParam, string lParam,
        uint flags, uint timeoutMs, out UIntPtr result);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    public static string GetWallpaper()
    {
        var sb = new StringBuilder(1024);
        if (!SystemParametersInfoGet(SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Could not read the current wallpaper.");
        return sb.ToString();
    }

    /// <summary>Sets the wallpaper (empty string = solid colour). Persisted for the user; others are notified via <see cref="BroadcastSettingChange"/>.</summary>
    public static void SetWallpaper(string path)
    {
        if (!SystemParametersInfoSet(SPI_SETDESKWALLPAPER, 0, path, SPIF_UPDATEINIFILE))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows refused to change the wallpaper.");
    }

    /// <summary>Makes Windows re-read the cursor registry values (SPI_SETCURSORS).</summary>
    public static void ReloadCursors()
    {
        if (!SystemParametersInfoPtr(0x0057, 0, IntPtr.Zero, 0x0002))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows refused to reload the cursors.");
    }

    /// <summary>Tells running apps the theme changed. Time-limited so a hung window can never block us.</summary>
    public static void BroadcastSettingChange()
    {
        SendMessageTimeout(HWND_BROADCAST, WM_SETTINGCHANGE, UIntPtr.Zero, "ImmersiveColorSet",
            SMTO_ABORTIFHUNG, 1500, out _);
    }

    public readonly record struct PowerStatus(byte AcLine, byte BatteryFlag, byte Percent, byte SystemFlag, int SecondsLeft);

    /// <summary>Single cheap call (no polling loop). Returns false if Windows cannot report power status.</summary>
    public static bool TryGetPowerStatus(out PowerStatus status)
    {
        if (!GetSystemPowerStatus(out var s))
        {
            status = default;
            return false;
        }
        status = new PowerStatus(s.ACLineStatus, s.BatteryFlag, s.BatteryLifePercent, s.SystemStatusFlag, s.BatteryLifeTime);
        return true;
    }
}
