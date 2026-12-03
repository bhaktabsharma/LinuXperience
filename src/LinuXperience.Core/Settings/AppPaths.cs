namespace LinuXperience.Core.Settings;

/// <summary>Everything LinuXperience writes lives under one per-user folder, so uninstall can remove it in one step.</summary>
public sealed class AppPaths
{
    public string Root { get; }
    public AppPaths(string root) => Root = root;

    public string BackupDir => Path.Combine(Root, "backup");
    public string UserThemesDir => Path.Combine(Root, "themes");
    public string SettingsFile => Path.Combine(Root, "settings.json");
    public string LogFile => Path.Combine(Root, "linuxperience.log");
    public string BenchDir => Path.Combine(Root, "bench");
    /// <summary>Copies of assets that Windows points at (cursors), kept outside the install folder.</summary>
    public string AppliedDir => Path.Combine(Root, "applied");
    public string UsageFile => Path.Combine(Root, "usage.json");
    /// <summary>Bookkeeping for the Windows Terminal style: what we created, and a copy of any file we had to replace.</summary>
    public string TerminalStateDir => Path.Combine(Root, "terminal");
    /// <summary>The record of the running instance (process id, exe path, start time) used for a safe shutdown.</summary>
    public string RunDir => Path.Combine(Root, "run");
    /// <summary>Earlier versions of a user theme that was replaced by an import. Never deleted automatically.</summary>
    public string ThemeBackupDir => Path.Combine(Root, "theme-backups");

    public static AppPaths ForCurrentUser()
    {
        var baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir)) baseDir = Path.GetTempPath();
        return new AppPaths(Path.Combine(baseDir, "LinuXperience"));
    }
}
