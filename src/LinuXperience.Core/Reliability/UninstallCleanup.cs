using LinuXperience.Core.Apps;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Settings;
using LinuXperience.Core.Terminal;

namespace LinuXperience.Core.Reliability;

public sealed record CleanupStep(string Name, bool Ok, string Detail);

public sealed record CleanupResult(bool RestoreOk, IReadOnlyList<CleanupStep> Steps)
{
    public bool AllOk => Steps.All(s => s.Ok);
}

/// <summary>
/// What the uninstaller runs (LinuXperience.exe --uninstall-cleanup). It puts Windows back first and only removes
/// what LinuXperience itself created. It never deletes user documents, imported themes or measurement files unless the user
/// explicitly chose to purge application data, and it never does so while Windows still depends on a file.
/// </summary>
public sealed class UninstallCleanup
{
    private readonly TransformationEngine _engine;
    private readonly AppPaths _paths;
    private readonly Func<bool> _removeStartupEntry;
    private readonly string _terminalFragmentDir;

    public UninstallCleanup(TransformationEngine engine, AppPaths paths, Func<bool> removeStartupEntry, string terminalFragmentDir)
    {
        _engine = engine;
        _paths = paths;
        _removeStartupEntry = removeStartupEntry;
        _terminalFragmentDir = terminalFragmentDir;
    }

    public CleanupResult Run(bool purgeData)
    {
        var steps = new List<CleanupStep>();

        var restore = _engine.Restore();
        steps.Add(new CleanupStep("Restore Windows settings", restore.Success, restore.Message));

        steps.Add(Attempt("Startup entry", () => _removeStartupEntry() ? "removed" : "there was none"));
        steps.Add(Attempt("Terminal style", () => TerminalFragment.Remove(_terminalFragmentDir, _paths.TerminalStateDir).Detail));

        if (restore.Success)
        {
            steps.Add(Attempt("Cursor copies", () =>
            {
                if (!Directory.Exists(_paths.AppliedDir)) return "there were none";
                Directory.Delete(_paths.AppliedDir, recursive: true);
                return "removed";
            }));
        }
        else
        {
            steps.Add(new CleanupStep("Cursor copies", false, "kept: Windows may still use them until the restore succeeds"));
        }

        if (purgeData)
        {
            if (!restore.Success || !steps.All(s => s.Ok))
                steps.Add(new CleanupStep("Application data", false, "kept: something above did not finish, so nothing was purged"));
            else if (!IsSafeToPurge(_paths.Root))
                steps.Add(new CleanupStep("Application data", false, "kept: the folder did not look like LinuXperience's own folder"));
            else
                steps.Add(Attempt("Application data", () =>
                {
                    if (!Directory.Exists(_paths.Root)) return "there was none";
                    Directory.Delete(_paths.Root, recursive: true);
                    return "removed (settings, imported themes, logs, measurements)";
                }));
        }
        return new CleanupResult(restore.Success, steps);
    }

    /// <summary>Only a folder literally named LinuXperience, never a drive root or something short and generic.</summary>
    public static bool IsSafeToPurge(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) return false;
        var full = Path.GetFullPath(root).TrimEnd('\\', '/');
        var name = AppText.FileName(full);
        return string.Equals(name, "LinuXperience", StringComparison.Ordinal) && full.Length > 14 && Path.GetPathRoot(full)?.TrimEnd('\\', '/') != full;
    }

    private static CleanupStep Attempt(string name, Func<string> action)
    {
        try { return new CleanupStep(name, true, action()); }
        catch (Exception ex) { return new CleanupStep(name, false, ex.Message); }
    }
}

public sealed record CompatNote(string Feature, bool Supported, string Detail);

/// <summary>What this Windows build can and cannot do, so unsupported features are explained instead of failing silently.</summary>
public static class Compatibility
{
    public const int Windows10_1809 = 17763;
    public const int Windows10_1903 = 18362;
    public const int Windows11 = 22000;

    public static string Describe(int build) =>
        build >= Windows11 ? $"Windows 11 (build {build})" :
        build >= Windows10_1809 ? $"Windows 10 (build {build})" :
        $"Windows build {build} (older than Windows 10 1809)";

    public static IReadOnlyList<CompatNote> Notes(int build)
    {
        var notes = new List<CompatNote>();
        if (build < Windows10_1809)
        {
            notes.Add(new CompatNote("Windows version", false, "LinuXperience supports Windows 10 1809 and newer. Theme changes are disabled on this version."));
            return notes;
        }
        if (build < Windows10_1903)
            notes.Add(new CompatNote("System light mode", false, "The taskbar and Start only follow light/dark mode on Windows 10 1903 or newer. Apps still switch."));
        return notes;
    }
}
