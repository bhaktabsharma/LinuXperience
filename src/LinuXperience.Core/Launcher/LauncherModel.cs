using LinuXperience.Core.Apps;

namespace LinuXperience.Core.Launcher;

/// <summary>All launcher behaviour except drawing: query, category filter, keyboard selection, favorites, launch accounting.</summary>
public sealed class LauncherModel
{
    private readonly IReadOnlyList<AppEntry> _catalog;
    private readonly UsageStore _usage;
    private readonly Func<DateTimeOffset> _clock;

    public string Query { get; private set; } = "";
    public AppCategory? Category { get; private set; }
    public IReadOnlyList<AppEntry> Results { get; private set; } = Array.Empty<AppEntry>();
    public int SelectedIndex { get; private set; } = -1;
    public AppEntry? Selected => SelectedIndex >= 0 && SelectedIndex < Results.Count ? Results[SelectedIndex] : null;

    public LauncherModel(IReadOnlyList<AppEntry> catalog, UsageStore usage, Func<DateTimeOffset>? clock = null)
    {
        _catalog = catalog;
        _usage = usage;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        Refresh(null);
    }

    public void SetQuery(string? query) { Query = query ?? ""; Refresh(null); }
    public void SetCategory(AppCategory? category) { Category = category; Refresh(null); }

    /// <summary>Arrow keys wrap around; page keys stop at the ends.</summary>
    public void Move(int delta, bool wrap = true)
    {
        var n = Results.Count;
        if (n == 0) { SelectedIndex = -1; return; }
        var start = SelectedIndex < 0 ? 0 : SelectedIndex;
        SelectedIndex = wrap ? ((start + delta) % n + n) % n : Math.Clamp(start + delta, 0, n - 1);
    }

    public void Select(int index) { if (index >= 0 && index < Results.Count) SelectedIndex = index; }

    public AppEntry? Activate()
    {
        var app = Selected;
        if (app is not null) _usage.RecordLaunch(app.Id, _clock());
        return app;
    }

    public bool ToggleFavoriteSelected()
    {
        var app = Selected;
        if (app is null) return false;
        var added = _usage.ToggleFavorite(app.Id);
        Refresh(app.Id);
        return added;
    }

    private void Refresh(string? keepId)
    {
        Results = LauncherSearch.Query(_catalog, Query, _usage, Category, _clock());
        var idx = keepId is null ? -1 : Results.ToList().FindIndex(a => a.Id == keepId);
        SelectedIndex = Results.Count == 0 ? -1 : Math.Max(idx, 0);
    }
}
