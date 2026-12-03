using System.Diagnostics;
using System.Runtime.Versioning;
using System.Text;
using LinuXperience.Core.Terminal;

namespace LinuXperience.Platform.Windows;

[SupportedOSPlatform("windows")]
public static class TerminalLocator
{
    public static string FragmentDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Microsoft", "Windows Terminal", "Fragments", TerminalFragment.AppFolderName);

    /// <summary>True when Windows Terminal is installed for this user (execution alias or package folder present).</summary>
    public static bool IsInstalled()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        try
        {
            if (File.Exists(Path.Combine(local, "Microsoft", "WindowsApps", "wt.exe"))) return true;
            var packages = Path.Combine(local, "Packages");
            return Directory.Exists(packages) && Directory.EnumerateDirectories(packages, "Microsoft.WindowsTerminal*").Any();
        }
        catch (Exception) { return false; }
    }
}

[SupportedOSPlatform("windows")]
public static class WslDistros
{
    /// <summary>Installed WSL distributions (empty if WSL is not installed). Read-only: nothing is installed or started.</summary>
    public static IReadOnlyList<string> List()
    {
        try
        {
            var psi = new ProcessStartInfo("wsl.exe", "-l -q")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = Encoding.Unicode,   // wsl.exe writes UTF-16
            };
            using var p = Process.Start(psi);
            if (p is null) return Array.Empty<string>();
            var read = p.StandardOutput.ReadToEndAsync();
            if (!p.WaitForExit(4000))
            {
                try { p.Kill(); } catch (Exception) { }
                return Array.Empty<string>();
            }
            return Parse(read.Result);
        }
        catch (Exception) { return Array.Empty<string>(); }
    }

    public static IReadOnlyList<string> Parse(string output) =>
        output.Split('\n').Select(l => l.Replace("\0", "").Replace("\uFEFF", "").Trim())
            .Where(l => l.Length > 0 && !l.StartsWith("docker-desktop", StringComparison.OrdinalIgnoreCase)).ToList();
}

[SupportedOSPlatform("windows")]
public static class ExplorerHelper
{
    /// <summary>Opens Explorer on a folder, or selects a file inside its folder.</summary>
    public static void Reveal(string path, bool isDirectory)
    {
        var args = isDirectory ? $"\"{path}\"" : $"/select,\"{path}\"";
        using var p = Process.Start(new ProcessStartInfo("explorer.exe", args) { UseShellExecute = true });
    }

    /// <summary>Windows Terminal in a folder; falls back to Command Prompt when it is not installed.</summary>
    public static void TerminalHere(string directory)
    {
        try { using var p = Process.Start(new ProcessStartInfo("wt.exe", $"-d \"{directory}\"") { UseShellExecute = true }); }
        catch (Exception)
        {
            using var p = Process.Start(new ProcessStartInfo("cmd.exe") { WorkingDirectory = directory, UseShellExecute = true });
        }
    }
}
