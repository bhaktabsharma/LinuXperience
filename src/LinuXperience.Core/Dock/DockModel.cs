using LinuXperience.Core.Apps;

namespace LinuXperience.Core.Dock;

public sealed record RunningWindow(long Hwnd, int ProcessId, string? ExePath, string Title);

public enum DockItemKind { Launcher, Pinned, Running }

public sealed record DockItem(
    string Key, DockItemKind Kind, string? AppId, string Name, string? IconPath, string? LaunchPath,
    bool IsPinned, IReadOnlyList<long> Windows, bool IsActive)
{
    public bool IsRunning => Windows.Count > 0;

    /// <summary>What the user can see. Used to skip rebuilding the dock when nothing visible changed.</summary>
    public string Signature => $"{Key}|{Kind}|{Name}|{IconPath}|{IsPinned}|{IsRunning}|{IsActive}";
}

public static class DockModel
{
    public const string LauncherKey = "launcher";

    public static IReadOnlyList<DockItem> Build(IReadOnlyList<string> pinnedIds, IReadOnlyList<AppEntry> catalog,
        IReadOnlyList<RunningWindow> windows, long foregroundHwnd)
    {
        var byId = new Dictionary<string, AppEntry>();
        foreach (var a in catalog) byId.TryAdd(a.Id, a);

        var items = new List<DockItem>
        {
            new(LauncherKey, DockItemKind.Launcher, null, "Applications", null, null, false, Array.Empty<long>(), false),
        };
        var used = new HashSet<long>();

        DockItem ForApp(AppEntry app, DockItemKind kind)
        {
            var matched = windows.Where(w => !used.Contains(w.Hwnd) && Matches(app, w)).ToList();
            foreach (var w in matched) used.Add(w.Hwnd);
            var hwnds = matched.Select(w => w.Hwnd).ToList();
            return new DockItem("app:" + app.Id, kind, app.Id, app.Name, app.ShortcutPath, app.ShortcutPath,
                kind == DockItemKind.Pinned, hwnds, hwnds.Contains(foregroundHwnd));
        }

        var pinnedSeen = new HashSet<string>();
        foreach (var id in pinnedIds)
            if (byId.TryGetValue(id, out var app) && pinnedSeen.Add(id)) items.Add(ForApp(app, DockItemKind.Pinned));

        // Unpinned running windows, grouped per program; ordered by process id (roughly launch order, stable while windows are focused).
        var groups = windows.Where(w => !used.Contains(w.Hwnd))
            .GroupBy(GroupKey)
            .OrderBy(g => g.Min(w => w.ProcessId)).ThenBy(g => g.Key, StringComparer.Ordinal);
        foreach (var g in groups)
        {
            var first = g.First();
            var catalogApp = first.ExePath is null ? null : catalog.FirstOrDefault(a => !pinnedSeen.Contains(a.Id) && Matches(a, first));
            var hwnds = g.Select(w => w.Hwnd).ToList();
            var active = hwnds.Contains(foregroundHwnd);
            if (catalogApp is not null)
                items.Add(new DockItem("app:" + catalogApp.Id, DockItemKind.Running, catalogApp.Id, catalogApp.Name, catalogApp.ShortcutPath,
                    catalogApp.ShortcutPath, false, hwnds, active));
            else
                items.Add(new DockItem("run:" + g.Key, DockItemKind.Running, null, DisplayName(first), first.ExePath, first.ExePath, false, hwnds, active));
        }
        return items;
    }

    private static bool IsFrameHost(RunningWindow w) =>
        w.ExePath is not null && string.Equals(AppText.FileName(w.ExePath), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);

    private static string GroupKey(RunningWindow w)
    {
        if (IsFrameHost(w)) return "frame:" + w.Hwnd;       // Store apps all share one host process: keep them apart
        return w.ExePath is null ? "pid:" + w.ProcessId : w.ExePath.ToLowerInvariant();
    }

    private static string DisplayName(RunningWindow w)
    {
        if (IsFrameHost(w) && !string.IsNullOrWhiteSpace(w.Title)) return w.Title;
        if (w.ExePath is not null) return AppText.FileNameWithoutExtension(w.ExePath);
        return string.IsNullOrWhiteSpace(w.Title) ? "Application" : w.Title;
    }

    private static bool Matches(AppEntry app, RunningWindow w)
    {
        if (app.TargetPath is null || w.ExePath is null || IsFrameHost(w)) return false;
        return string.Equals(AppText.FileName(app.TargetPath), AppText.FileName(w.ExePath), StringComparison.OrdinalIgnoreCase);
    }
}

public static class DefaultPins
{
    private static readonly string[] Browsers = { "microsoft edge", "google chrome", "firefox", "brave", "opera" };
    private static readonly string[] Terminals = { "windows terminal", "terminal", "windows powershell", "powershell" };

    /// <summary>First-run pins: up to 3 installed browsers, File Explorer and one terminal. Nothing is pinned that is not installed.</summary>
    public static IReadOnlyList<string> Pick(IReadOnlyList<AppEntry> catalog)
    {
        var ids = new List<string>();
        AppEntry? Find(string phrase) => catalog.FirstOrDefault(a => AppText.ContainsPhrase(AppText.Normalize(a.Name), AppText.Normalize(phrase)));

        foreach (var b in Browsers)
        {
            if (ids.Count >= 3) break;
            if (Find(b) is { } app && !ids.Contains(app.Id)) ids.Add(app.Id);
        }
        if (Find("file explorer") is { } fe && !ids.Contains(fe.Id)) ids.Add(fe.Id);
        foreach (var t in Terminals)
            if (Find(t) is { } term) { if (!ids.Contains(term.Id)) ids.Add(term.Id); break; }
        return ids;
    }
}
