using LinuXperience.Core.Apps;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Launcher;
using LinuXperience.Core.Themes;

namespace LinuXperience.Tests;

public sealed class FakeResolver : IShortcutResolver
{
    public Dictionary<string, string?> Targets = new(StringComparer.OrdinalIgnoreCase);
    public bool ThrowFor(string p) => p.Contains("broken", StringComparison.OrdinalIgnoreCase);
    public string? ResolveTarget(string shortcutPath)
    {
        if (ThrowFor(shortcutPath)) throw new InvalidOperationException("bad lnk");
        return Targets.TryGetValue(AppText.FileNameWithoutExtension(shortcutPath), out var t) ? t : null;
    }
}

public static class DesktopTests
{
    private static ShortcutInfo S(string name, string folder = "") => new(name, $@"C:\Menu\{(folder.Length > 0 ? folder + "\\" : "")}{name}.lnk", folder);
    private static AppEntry A(string name, AppCategory c = AppCategory.Other, string? target = null, string folder = "") =>
        new(AppText.IdFor(@"C:\Menu\" + name + ".lnk"), name, @"C:\Menu\" + name + ".lnk", target, folder, c);
    private static readonly DateTimeOffset Now = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);

    public static void RunAll()
    {
        T.Run("AppText.Normalize and phrase matching", () =>
        {
            T.Eq("node js", AppText.Normalize("Node.js")); T.Eq("7 zip", AppText.Normalize("  7-Zip  ")); T.Eq("", AppText.Normalize(null));
            T.True(AppText.ContainsPhrase("visual studio code", "studio code") && !AppText.ContainsPhrase("barcode scanner", "code"));
            T.Eq(AppText.IdFor(@"C:\A\b.lnk"), AppText.IdFor(@"c:\a\B.LNK")); T.Eq(12, AppText.IdFor("x").Length);
        });

        T.Run("Categorizer: names, whole words, folder hints", () =>
        {
            T.Eq(AppCategory.Internet, Categorizer.Classify("Google Chrome", "", null));
            T.Eq(AppCategory.Internet, Categorizer.Classify("Microsoft Edge", "", null));
            T.Eq(AppCategory.Development, Categorizer.Classify("Visual Studio Code", "Visual Studio Code", null));
            T.Eq(AppCategory.Other, Categorizer.Classify("Barcode Scanner", "", null));
            T.Eq(AppCategory.Office, Categorizer.Classify("Word", "", null)); T.Eq(AppCategory.Utilities, Categorizer.Classify("WordPad", "", null));
            T.Eq(AppCategory.System, Categorizer.Classify("Task Manager", "", null)); T.Eq(AppCategory.Games, Categorizer.Classify("Steam", "Steam", null));
            T.Eq(AppCategory.Media, Categorizer.Classify("VLC media player", "", null)); T.Eq(AppCategory.Media, Categorizer.Classify("Paint.NET", "", null));
            T.Eq(AppCategory.Utilities, Categorizer.Classify("Paint", "", null)); T.Eq(AppCategory.Utilities, Categorizer.Classify("Calculator", "", null));
            T.Eq(AppCategory.Games, Categorizer.Classify("Foo", "Games", null)); T.Eq(AppCategory.Utilities, Categorizer.Classify("Foo", "Accessories", null));
            T.Eq(AppCategory.System, Categorizer.Classify("Foo", "Windows Tools", null)); T.Eq(AppCategory.Other, Categorizer.Classify("Foo", "", null));
            T.Eq(AppCategory.Development, Categorizer.Classify("Something", "", @"C:\x\git.exe"));
        });

        T.Run("StartMenuScanner finds .lnk files recursively with folder hints, skips junk and missing roots", () =>
        {
            var root = T.TempDir(); var root2 = T.TempDir();
            Directory.CreateDirectory(Path.Combine(root, "Accessories")); Directory.CreateDirectory(Path.Combine(root, "Accessories", "Deep"));
            File.WriteAllText(Path.Combine(root, "Top App.lnk"), ""); File.WriteAllText(Path.Combine(root, "Accessories", "Calc.lnk"), "");
            File.WriteAllText(Path.Combine(root, "Accessories", "Deep", "Tool.LNK"), ""); File.WriteAllText(Path.Combine(root, "readme.txt"), "");
            File.WriteAllText(Path.Combine(root2, "Other.lnk"), "");
            var list = StartMenuScanner.Scan(new[] { root, "", Path.Combine(root, "nope"), root2, root });
            T.Eq(4, list.Count, string.Join(",", list.Select(l => l.Name)));
            T.Eq("", list.First(l => l.Name == "Top App").Folder); T.Eq("Accessories", list.First(l => l.Name == "Calc").Folder);
            T.Eq("Accessories", list.First(l => l.Name == "Tool").Folder);
            T.Eq(0, StartMenuScanner.Scan(new[] { Path.Combine(root, "nope") }).Count);
        });

        T.Run("AppCatalog: filters noise and Startup, dedupes, survives a throwing resolver, stable sorted ids", () =>
        {
            var r = new FakeResolver(); r.Targets["Chrome"] = @"C:\g\chrome.exe"; r.Targets["Chrome (2)"] = @"C:\g\chrome.exe";
            var shortcuts = new[]
            {
                S("Chrome"), S("Chrome", "Dup"), S("Uninstall Chrome"), S("Readme"), S("Release Notes"), S("Foo Website"), S("Autorun", "Startup"),
                S("broken thing"), S("Zed"), S("alpha"), S("Help Desk Tool"),
            };
            var cat = AppCatalog.Build(shortcuts, r);
            var names = cat.Select(c => c.Name).ToList();
            T.True(names.SequenceEqual(new[] { "alpha", "broken thing", "Chrome", "Help Desk Tool", "Zed" }), string.Join("|", names));
            T.True(cat.First(c => c.Name == "broken thing").TargetPath is null);
            T.Eq(AppCategory.Internet, cat.First(c => c.Name == "Chrome").Category);
            T.Eq(cat.Select(c => c.Id).Distinct().Count(), cat.Count);
            T.Eq(@"C:\g\chrome.exe", cat.First(c => c.Name == "Chrome").TargetPath);
        });

        T.Run("LauncherSearch.ScoreName tiers: exact > prefix > word > acronym > substring > fuzzy", () =>
        {
            var exact = LauncherSearch.ScoreName("Firefox", "firefox"); var prefix = LauncherSearch.ScoreName("Firefox Developer", "fire");
            var word = LauncherSearch.ScoreName("Mozilla Firefox", "fire"); var acr = LauncherSearch.ScoreName("Visual Studio Code", "vsc");
            var sub = LauncherSearch.ScoreName("Notepad", "tepa"); var fuzzy = LauncherSearch.ScoreName("Windows Terminal", "wtl");
            T.True(exact > prefix && prefix > word && word > acr && acr > sub && sub > fuzzy && fuzzy > 0, $"{exact} {prefix} {word} {acr} {sub} {fuzzy}");
            T.Eq(0, LauncherSearch.ScoreName("Calculator", "xyz")); T.Eq(0, LauncherSearch.ScoreName("Calculator", ""));
            T.True(LauncherSearch.ScoreName("Visual Studio Code", "vis stu") > 0 && LauncherSearch.ScoreName("Visual Studio Code", "code vis") > 0);
            T.Eq(0, LauncherSearch.ScoreName("Visual Studio Code", "vis xyz"));
        });

        T.Run("LauncherSearch.Query: boosts never beat a better tier; category filter; empty-query order", () =>
        {
            var usage = new UsageStore();
            var cat = new List<AppEntry> { A("Notepad", AppCategory.Utilities), A("Note Taker", AppCategory.Office), A("Zen Note", AppCategory.Office), A("Banana") };
            var res = LauncherSearch.Query(cat, "note", usage, null, Now);
            T.Eq("Note Taker", res[0].Name); T.True(res.Select(a => a.Name).Contains("Zen Note"));
            for (var i = 0; i < 50; i++) usage.RecordLaunch(cat[2].Id, Now); usage.ToggleFavorite(cat[2].Id);
            var tiers = LauncherSearch.Query(cat, "note", usage, null, Now).Select(a => a.Name).ToList();
            T.True(tiers.IndexOf("Notepad") < tiers.IndexOf("Zen Note"), "prefix match must beat a boosted word match: " + string.Join(",", tiers));
            T.True(LauncherSearch.Query(cat, "note", usage, AppCategory.Office, Now).All(a => a.Category == AppCategory.Office));

            var u2 = new UsageStore(); u2.ToggleFavorite(cat[3].Id); u2.RecordLaunch(cat[1].Id, Now);
            var empty = LauncherSearch.Query(cat, "", u2, null, Now).Select(a => a.Name).ToList();
            T.True(empty[0] == "Banana" && empty[1] == "Note Taker" && empty.Count == 4, string.Join(",", empty));
            T.Eq(2, LauncherSearch.Query(cat, "", u2, AppCategory.Office, Now).Count);
            T.True(LauncherSearch.Query(cat, "office", u2, null, Now).Count == 2, "category label search");
            T.Eq(3, LauncherSearch.Query(Enumerable.Range(0, 200).Select(i => A("App" + i)).ToList(), "", u2, null, Now, max: 3).Count);
        });

        T.Run("LauncherModel: wrap, page clamp, activate records launch, favorite keeps selection, empty results", () =>
        {
            var usage = new UsageStore(); var cat = Enumerable.Range(1, 5).Select(i => A("App" + i)).ToList();
            var m = new LauncherModel(cat, usage, () => Now);
            T.Eq(0, m.SelectedIndex); m.Move(-1); T.Eq(4, m.SelectedIndex); m.Move(1); T.Eq(0, m.SelectedIndex);
            m.Move(8, wrap: false); T.Eq(4, m.SelectedIndex); m.Move(-8, wrap: false); T.Eq(0, m.SelectedIndex);
            m.Select(2); var app = m.Activate(); T.Eq("App3", app!.Name); T.Eq(1, usage.LaunchCount(app.Id)); T.True(usage.IsDirty);
            m.Select(3); T.True(m.ToggleFavoriteSelected()); T.Eq("App4", m.Selected!.Name, "selection follows the app"); T.Eq(0, m.SelectedIndex, "favorites float up");
            m.SetQuery("zzz"); T.Eq(-1, m.SelectedIndex); T.True(m.Activate() is null); m.Move(1); T.Eq(-1, m.SelectedIndex);
            m.SetQuery("app5"); T.Eq("App5", m.Selected!.Name); m.SetCategory(AppCategory.Games); T.Eq(0, m.Results.Count);
        });

        T.Run("UsageStore: flush only when dirty, round-trip, corrupt file, prune", () =>
        {
            var p = Path.Combine(T.TempDir(), "usage.json"); var u = new UsageStore(p);
            u.Flush(); T.True(!File.Exists(p), "clean store writes nothing");
            u.RecordLaunch("a", Now); u.ToggleFavorite("b"); T.True(!File.Exists(p), "no write before flush"); u.Flush(); T.True(File.Exists(p) && !u.IsDirty);
            var u2 = new UsageStore(p); T.Eq(1, u2.LaunchCount("a")); T.True(u2.IsFavorite("b")); T.True(!u2.ToggleFavorite("b") && !u2.IsFavorite("b"));
            File.WriteAllText(p, "{ junk"); T.Eq(0, new UsageStore(p).Favorites.Count);
            var big = new UsageStore(); for (var i = 0; i < 520; i++) big.RecordLaunch("id" + i, Now.AddMinutes(i));
            T.True(big.Recent(1000).Count <= 500 && big.Recent(1)[0] == "id519");
        });

        T.Run("DockModel: pinned order, running match by exe name, grouping, active, unmatched, frame host", () =>
        {
            var chrome = A("Chrome", AppCategory.Internet, @"C:\g\chrome.exe"); var code = A("Code", AppCategory.Development, @"C:\v\Code.exe");
            var fox = A("Firefox", AppCategory.Internet, @"C:\f\firefox.exe");
            var cat = new[] { chrome, code, fox };
            var wins = new[]
            {
                new RunningWindow(10, 500, @"C:\G\CHROME.EXE", "Tab 1"), new RunningWindow(11, 500, @"C:\g\chrome.exe", "Tab 2"),
                new RunningWindow(20, 900, @"C:\Windows\notepad.exe", "Untitled"), new RunningWindow(30, 700, @"C:\f\firefox.exe", "Fox"),
                new RunningWindow(40, 100, @"C:\Windows\System32\ApplicationFrameHost.exe", "Calculator"),
                new RunningWindow(41, 100, @"C:\Windows\System32\ApplicationFrameHost.exe", "Settings"),
                new RunningWindow(50, 800, null, "Mystery"),
            };
            var items = DockModel.Build(new[] { code.Id, chrome.Id, "missing-id", chrome.Id }, cat, wins, foregroundHwnd: 11);
            T.Eq("launcher", items[0].Key); T.Eq(DockItemKind.Launcher, items[0].Kind);
            T.Eq("Code,Chrome", string.Join(",", items.Skip(1).Take(2).Select(i => i.Name)));
            T.True(!items[1].IsRunning && items[1].IsPinned); T.True(items[2].IsRunning && items[2].IsActive && items[2].Windows.Count == 2);
            var rest = items.Skip(3).ToList();
            T.True(rest.Any(i => i.Name == "Firefox" && i.AppId == fox.Id && !i.IsPinned && i.IsRunning), "unpinned catalog app keeps its identity (can be pinned)");
            T.True(rest.Any(i => i.Name == "notepad" && i.AppId is null)); T.True(rest.Any(i => i.Name == "Calculator") && rest.Any(i => i.Name == "Settings"));
            T.True(rest.Any(i => i.Name == "Mystery")); T.Eq(items.Count, items.Select(i => i.Key).Distinct().Count());
            T.True(rest.Select(i => i.Windows.Min()).ToList().Count == rest.Count);
            T.Eq(items.Select(i => i.Signature).ToList().Count, items.Count);
            var again = DockModel.Build(new[] { code.Id, chrome.Id }, cat, wins, 11); T.True(items.Select(i => i.Signature).SequenceEqual(again.Select(i => i.Signature)));
            var order = rest.Select(i => i.Name).ToList(); T.Eq("Calculator", order[0], "ordered by process id, not by z-order: " + string.Join(",", order));
        });

        T.Run("DefaultPins: installed browsers (max 3), explorer, one terminal; nothing invented", () =>
        {
            var cat = new[] { A("Microsoft Edge"), A("Google Chrome"), A("Firefox"), A("Brave"), A("File Explorer"), A("Windows PowerShell"), A("Windows Terminal") };
            var pins = DefaultPins.Pick(cat).Select(id => cat.First(a => a.Id == id).Name).ToList();
            T.Eq("Microsoft Edge,Google Chrome,Firefox,File Explorer,Windows Terminal", string.Join(",", pins));
            T.Eq(0, DefaultPins.Pick(new[] { A("Foo") }).Count); T.Eq(0, DefaultPins.Pick(Array.Empty<AppEntry>()).Count);
        });

        T.Run("DockGeometry: strips on all four edges, thickness re-applied, DPI scaling", () =>
        {
            var mon = new PxRect(0, 0, 1920, 1080);
            T.Eq(new PxRect(0, 1032, 1920, 1080), DockGeometry.Strip(DockEdge.Bottom, mon, 48)); T.Eq(new PxRect(0, 0, 1920, 48), DockGeometry.Strip(DockEdge.Top, mon, 48));
            T.Eq(new PxRect(0, 0, 48, 1080), DockGeometry.Strip(DockEdge.Left, mon, 48)); T.Eq(new PxRect(1872, 0, 1920, 1080), DockGeometry.Strip(DockEdge.Right, mon, 48));
            T.Eq(new PxRect(0, 1000, 1920, 1048), DockGeometry.ApplyThickness(DockEdge.Bottom, new PxRect(0, 900, 1920, 1048), 48), "after the shell moved it above the taskbar");
            T.Eq(76, DockGeometry.ThicknessDip(48)); T.Eq(114, DockGeometry.ThicknessPx(48, 1.5)); T.Eq(76, DockGeometry.ThicknessPx(48, 0.5));
            var second = new PxRect(1920, 0, 3840, 1080); T.Eq(new PxRect(1920, 1004, 3840, 1080), DockGeometry.Strip(DockEdge.Bottom, second, 76));
            T.True(DockGeometry.IsHorizontal(DockEdge.Top) && !DockGeometry.IsHorizontal(DockEdge.Left));
            T.True(DockGeometry.TryParseEdge(" LEFT ", out var e) && e == DockEdge.Left); T.True(!DockGeometry.TryParseEdge("middle", out _));
            T.Eq(1, (int)DockEdge.Top); T.Eq(3, (int)DockEdge.Bottom);
        });

        T.Run("DockGeometry.AutoHideRects: only 2 px stay on screen, for every edge", () =>
        {
            var mon = new PxRect(0, 0, 1920, 1080);
            var (sb, hb) = DockGeometry.AutoHideRects(DockEdge.Bottom, mon, 76); T.Eq(new PxRect(0, 1004, 1920, 1080), sb); T.Eq(1078, hb.Top); T.Eq(76, hb.Height);
            var (_, ht) = DockGeometry.AutoHideRects(DockEdge.Top, mon, 76); T.Eq(2, ht.Bottom); T.Eq(76, ht.Height);
            var (_, hl) = DockGeometry.AutoHideRects(DockEdge.Left, mon, 76); T.Eq(2, hl.Right); T.Eq(76, hl.Width);
            var (_, hr) = DockGeometry.AutoHideRects(DockEdge.Right, mon, 76); T.Eq(1918, hr.Left); T.Eq(76, hr.Width);
        });

        T.Run("AutoHideMachine: reveal on enter, hide after leave+timer, never while pointer inside or menu open", () =>
        {
            var m = new AutoHideMachine();
            T.Eq(AutoHideAction.None, m.PointerLeft()); T.True(m.IsShown, "disabled: always shown");
            T.Eq(AutoHideAction.StartHideTimer, m.SetEnabled(true));
            var m2 = new AutoHideMachine(); m2.SetEnabled(true);
            T.Eq(AutoHideAction.Hide, m2.TimerElapsed()); T.True(!m2.IsShown);
            T.Eq(AutoHideAction.Show, m2.PointerEntered()); T.True(m2.IsShown);
            T.Eq(AutoHideAction.None, m2.TimerElapsed(), "pointer inside: stay open");
            T.Eq(AutoHideAction.StartHideTimer, m2.PointerLeft()); T.Eq(AutoHideAction.CancelHideTimer, m2.PointerEntered());
            m2.PointerLeft(); m2.SetHeld(true); T.Eq(AutoHideAction.None, m2.TimerElapsed(), "menu open: stay open");
            T.Eq(AutoHideAction.StartHideTimer, m2.SetHeld(false)); T.Eq(AutoHideAction.Hide, m2.TimerElapsed());
            T.Eq(AutoHideAction.Show, m2.SetEnabled(false)); T.True(m2.IsShown); T.Eq(AutoHideAction.None, m2.TimerElapsed());
        });

        T.Run("DockSettingsResolver: theme defaults, user overrides, clamping, bad values", () =>
        {
            var theme = new ThemeDefinition { Dock = new DockSpec { Position = "left", IconSize = 40, AutoHide = true, Style = "taskbar" } };
            var e = DockSettingsResolver.Resolve(theme, new DockPrefs()); T.True(e.Edge == DockEdge.Left && e.IconSize == 40 && e.AutoHide && !e.Centered);
            var o = DockSettingsResolver.Resolve(theme, new DockPrefs { Position = "top", IconSize = 500, AutoHide = false, Style = "centered" });
            T.True(o.Edge == DockEdge.Top && o.IconSize == 128 && !o.AutoHide && o.Centered);
            var d = DockSettingsResolver.Resolve(null, new DockPrefs { Position = "sideways", IconSize = 2 });
            T.True(d.Edge == DockEdge.Bottom && d.IconSize == 16 && d.Centered);
            T.Eq(DockEdge.Bottom, DockSettingsResolver.Resolve(null, new DockPrefs()).Edge, "default edge");
            var bad = new ThemeDefinition { Id = "a-b", Name = "x", Accent = "#000000", Dock = new DockSpec { Style = "floating" } };
            T.True(ThemeValidator.Validate(bad).Any(x => x.Contains("dock.style")));
        });
    }
}
