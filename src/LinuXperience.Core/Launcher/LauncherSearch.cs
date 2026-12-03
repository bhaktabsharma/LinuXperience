using LinuXperience.Core.Apps;

namespace LinuXperience.Core.Launcher;

public static class LauncherSearch
{
    /// <summary>Match quality of a name for a query: 0 = no match.</summary>
    public static int ScoreName(string name, string query)
    {
        var n = AppText.Normalize(name);
        var q = AppText.Normalize(query);
        if (q.Length == 0 || n.Length == 0) return 0;
        if (n == q) return 1000;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 800;

        var nTokens = n.Split(' ');
        var qTokens = q.Split(' ');
        if (qTokens.Length > 1)
        {
            var free = nTokens.ToList();
            var all = true;
            foreach (var qt in qTokens)
            {
                var i = free.FindIndex(t => t.StartsWith(qt, StringComparison.Ordinal));
                if (i < 0) { all = false; break; }
                free.RemoveAt(i);
            }
            if (all) return 650;
        }
        else if (nTokens.Any(t => t.StartsWith(q, StringComparison.Ordinal))) return 600;

        if (n.Contains(q, StringComparison.Ordinal)) return 400;

        var compact = q.Replace(" ", "");
        if (compact.Length >= 2 && new string(nTokens.Select(t => t[0]).ToArray()).StartsWith(compact, StringComparison.Ordinal)) return 500;
        if (compact.Length >= 3 && IsSubsequence(compact, n.Replace(" ", ""))) return 200;
        return 0;
    }

    private static bool IsSubsequence(string needle, string hay)
    {
        var i = 0;
        foreach (var ch in hay)
            if (i < needle.Length && ch == needle[i]) i++;
        return i == needle.Length;
    }

    /// <summary>Favorites, frequency and recency nudge results within a tier but never outrank a better match tier (max 80).</summary>
    public static int Boost(string id, UsageStore usage, DateTimeOffset now)
    {
        var b = usage.IsFavorite(id) ? 30 : 0;
        b += Math.Min(30, (int)(Math.Log(1 + usage.LaunchCount(id)) * 12));
        if (usage.LastLaunch(id) is { } last && now - last < TimeSpan.FromDays(7)) b += 20;
        return b;
    }

    public static IReadOnlyList<AppEntry> Query(IReadOnlyList<AppEntry> catalog, string query, UsageStore usage,
        AppCategory? category, DateTimeOffset now, int max = 60)
    {
        var pool = category is null ? catalog : catalog.Where(a => a.Category == category).ToList();
        var q = AppText.Normalize(query);

        if (q.Length == 0)
        {
            var byId = pool.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
            var result = new List<AppEntry>();
            var used = new HashSet<string>();
            foreach (var id in usage.Favorites)
                if (byId.TryGetValue(id, out var fav) && used.Add(id)) result.Add(fav);
            foreach (var id in usage.Recent(8, used))
                if (byId.TryGetValue(id, out var rec) && used.Add(id)) result.Add(rec);
            result.AddRange(pool.Where(a => used.Add(a.Id)).OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase));
            return result.Take(max).ToList();
        }

        return pool
            .Select(a =>
            {
                var s = ScoreName(a.Name, query);
                if (s == 0 && q.Length >= 3 && AppText.Normalize(a.Category.Label()).StartsWith(q, StringComparison.Ordinal)) s = 150;
                if (s == 0 && q.Length >= 3 && AppText.Normalize(a.Folder).Contains(q, StringComparison.Ordinal)) s = 100;
                return (App: a, Score: s == 0 ? 0 : s + Boost(a.Id, usage, now));
            })
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.App.Name, StringComparer.OrdinalIgnoreCase)
            .Take(max)
            .Select(x => x.App)
            .ToList();
    }
}
