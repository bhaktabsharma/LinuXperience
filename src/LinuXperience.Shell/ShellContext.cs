using System.IO;
using LinuXperience.Core.Backup;
using LinuXperience.Core.Cursors;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Logging;
using LinuXperience.Core.Performance;
using LinuXperience.Core.Power;
using LinuXperience.Core.Settings;
using LinuXperience.Core.Themes;
using LinuXperience.Platform.Windows;

namespace LinuXperience.Shell;

/// <summary>Wires the portable Core to the Windows adapter once at startup. No background threads, timers or services.</summary>
public sealed class ShellContext
{
    public AppPaths Paths { get; }
    public ILog Log { get; }
    public TransformationEngine Engine { get; }
    public SettingsStore SettingsStore { get; }
    public AppSettings Settings { get; }
    public SystemCapabilities Capabilities { get; }
    public PowerCoordinator Power { get; }
    public DesktopController? Desktop { get; set; }
    public string BuiltInThemesDir { get; }

    private ShellContext(AppPaths paths, ILog log, TransformationEngine engine, SettingsStore settingsStore,
        AppSettings settings, SystemCapabilities capabilities, PowerCoordinator power)
    {
        Paths = paths;
        Log = log;
        Engine = engine;
        SettingsStore = settingsStore;
        Settings = settings;
        Capabilities = capabilities;
        Power = power;
        BuiltInThemesDir = Path.Combine(AppContext.BaseDirectory, "themes");
    }

    public static ShellContext Create()
    {
        var paths = AppPaths.ForCurrentUser();
        Directory.CreateDirectory(paths.Root);
        var log = new FileLog(paths.LogFile);
        var engine = new TransformationEngine(new WindowsSettingsService(), new SnapshotStore(paths.BackupDir), log);
        var settingsStore = new SettingsStore(paths.SettingsFile);

        SystemCapabilities caps;
        try { caps = CapabilityDetector.Detect(); }
        catch (Exception ex)
        {
            log.Warn("Capability detection failed: " + ex.Message);
            caps = new SystemCapabilities(4096, 4, false, false, SystemCapabilities.MinSupportedBuild);
        }
        var settings = settingsStore.Load();
        var power = new PowerCoordinator(new WindowsPowerSource(), () => settings.Power, () => settings.Mode, log);
        return new ShellContext(paths, log, engine, settingsStore, settings, caps, power);
    }

    /// <summary>The theme currently applied to Windows, or null when LinuXperience is off.</summary>
    public LoadedTheme? ActiveTheme() => Engine.IsEnabled ? LoadThemes().Find(Settings.LastThemeId) : null;

    /// <summary>Copies the theme's cursor pack to a stable per-user folder and returns role to path, or null if the theme has none.</summary>
    public IReadOnlyDictionary<string, string>? PrepareCursors(LoadedTheme theme)
    {
        var id = theme.Definition.CursorPack;
        if (string.IsNullOrEmpty(id)) return null;
        try
        {
            var (packs, problems) = CursorPackRepository.Load(Path.Combine(AppContext.BaseDirectory, "cursors"));
            foreach (var problem in problems) Log.Warn("Cursor pack skipped: " + problem);
            var pack = packs.FirstOrDefault(p => p.Definition.Id == id);
            if (pack is null)
            {
                Log.Warn($"Theme '{theme.Definition.Id}' asks for cursor pack '{id}', which is not installed. Cursors are left unchanged.");
                return null;
            }
            return CursorPackStager.Stage(pack, Path.Combine(Paths.AppliedDir, "cursors"));
        }
        catch (Exception ex)
        {
            Log.Warn("Could not prepare cursors: " + ex.Message);
            return null;   // the theme still applies; cursors stay as they are
        }
    }

    public ThemeRepository LoadThemes() => ThemeRepository.Load(BuiltInThemesDir, Paths.UserThemesDir);

    public void SaveSettings()
    {
        try { SettingsStore.Save(Settings); }
        catch (Exception ex) { Log.Warn("Could not save settings: " + ex.Message); }
    }
}
