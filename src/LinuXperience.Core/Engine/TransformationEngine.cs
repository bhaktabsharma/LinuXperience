using LinuXperience.Core.Backup;
using LinuXperience.Core.Logging;
using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Engine;

public sealed record EngineResult(bool Success, string Message, IReadOnlyList<string> Warnings)
{
    public static EngineResult Ok(string message, IReadOnlyList<string>? warnings = null) =>
        new(true, message, warnings ?? Array.Empty<string>());
    public static EngineResult Fail(string message, IReadOnlyList<string>? warnings = null) =>
        new(false, message, warnings ?? Array.Empty<string>());
}

/// <summary>
/// Turn ON  = back up the original Windows settings once, then apply a theme.
/// Turn OFF = put the backed-up settings back exactly, then archive the backup.
/// Not thread-safe: callers must serialize calls (the UI does).
/// </summary>
public sealed class TransformationEngine
{
    private readonly IWindowsSettings _windows;
    private readonly SnapshotStore _store;
    private readonly ILog _log;

    public TransformationEngine(IWindowsSettings windows, SnapshotStore store, ILog? log = null)
    {
        _windows = windows;
        _store = store;
        _log = log ?? NullLog.Instance;
    }

    /// <summary>True while a backup of the original settings exists, i.e. LinuXperience is (or was interrupted while) active.</summary>
    public bool IsEnabled => _store.Exists;

    public EngineResult Enable(LoadedTheme theme, IReadOnlyDictionary<string, string>? cursors = null)
    {
        var warnings = new List<string>();
        WindowsSnapshot original;
        try
        {
            var existing = _store.Load();
            switch (existing.Status)
            {
                case SnapshotStatus.Ok:
                    original = existing.Snapshot!;           // keep the TRUE original; never overwrite it
                    break;
                case SnapshotStatus.Corrupt:
                    var moved = _store.Quarantine();
                    warnings.Add("The previous backup was unreadable and was moved aside" + (moved is null ? "." : $" to {moved}."));
                    _log.Warn("Corrupt snapshot quarantined: " + existing.Error);
                    original = CaptureAndSave();
                    break;
                default:
                    original = CaptureAndSave();
                    break;
            }
        }
        catch (Exception ex)
        {
            _log.Error("Backup failed; nothing was changed.", ex);
            return EngineResult.Fail("Could not back up your current settings, so nothing was changed. " + ex.Message, warnings);
        }

        try
        {
            var d = theme.Definition;
            var request = new AppearanceRequest(theme.WallpaperPath, d.WallpaperFit, d.IsDark, d.Accent, cursors);
            _windows.Apply(request);
            _log.Info($"Applied theme '{d.Id}'.");
            warnings.AddRange(Verify(request));
            return EngineResult.Ok($"{d.Name} is on. Use Turn off to return Windows to its original look.", warnings);
        }
        catch (Exception ex)
        {
            _log.Error($"Applying theme '{theme.Definition.Id}' failed; rolling back.", ex);
            try
            {
                _windows.Restore(original);
                _store.Archive();
                return EngineResult.Fail("The theme could not be applied, so your original settings were put back. " + ex.Message, warnings);
            }
            catch (Exception rollbackEx)
            {
                _log.Error("Rollback failed; backup kept.", rollbackEx);
                return EngineResult.Fail("The theme could not be applied and the automatic rollback was incomplete. Your backup is kept: choose Turn off to retry. " + ex.Message, warnings);
            }
        }
    }

    public EngineResult Restore()
    {
        var load = _store.Load();
        switch (load.Status)
        {
            case SnapshotStatus.Missing:
                return EngineResult.Ok("Nothing to restore. Windows is already using your original settings.");
            case SnapshotStatus.Corrupt:
                _log.Error("Restore blocked: backup unreadable: " + load.Error);
                return EngineResult.Fail("The backup file could not be read (" + load.Error + "). Nothing was changed.");
        }

        try
        {
            _windows.Restore(load.Snapshot!);
        }
        catch (Exception ex)
        {
            _log.Error("Restore incomplete; backup kept for retry.", ex);
            var detail = ex is AggregateException agg ? string.Join(" ", agg.InnerExceptions.Select(i => i.Message)) : ex.Message;
            return EngineResult.Fail("Some settings could not be restored. Your backup is kept; choose Turn off again to retry. " + detail);
        }

        try
        {
            _store.Archive();
        }
        catch (Exception ex)
        {
            // Settings are already restored; a leftover backup file is harmless but would make IsEnabled stay true.
            _log.Warn("Restored, but archiving the backup failed: " + ex.Message);
            return EngineResult.Ok("Windows is back to its original settings.", new[] { "The backup file could not be archived: " + ex.Message });
        }
        _log.Info("Original settings restored.");
        return EngineResult.Ok("Windows is back to its original settings.");
    }

    /// <summary>
    /// Reads Windows back after applying. A group policy, a Windows update or another tool can refuse or revert a setting; the user is
    /// told which one, and the theme still counts as applied (nothing is rolled back for a partial result).
    /// </summary>
    private List<string> Verify(AppearanceRequest r)
    {
        var problems = new List<string>();
        try
        {
            var after = _windows.Capture();
            var light = r.DarkMode ? 0 : 1;
            if (after.AppsUseLightTheme != light || after.SystemUsesLightTheme != light)
                problems.Add("Windows did not accept the light/dark setting (a policy or another tool may control it).");
            if (after.DwmAccentColor != ColorUtil.HexToAbgr(r.AccentHex))
                problems.Add("Windows did not accept the accent colour.");
            if (r.Cursors is { Count: > 0 } && after.CursorValues is { } now &&
                r.Cursors.Any(kv => now.TryGetValue(kv.Key, out var v) && !string.Equals(v, kv.Value, StringComparison.OrdinalIgnoreCase)))
                problems.Add("Windows did not accept the cursor change.");
        }
        catch (Exception ex)
        {
            _log.Warn("Could not verify the applied settings: " + ex.Message);
        }
        foreach (var p in problems) _log.Warn(p);
        return problems;
    }

    private WindowsSnapshot CaptureAndSave()
    {
        var snap = _windows.Capture();
        snap.CapturedAtUtc = DateTimeOffset.UtcNow;
        _store.SaveOriginal(snap);
        _log.Info("Original Windows settings backed up.");
        return snap;
    }
}
