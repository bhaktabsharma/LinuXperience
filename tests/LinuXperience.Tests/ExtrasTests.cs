using System.Text.Json;
using LinuXperience.Core.Apps;
using LinuXperience.Core.Backup;
using LinuXperience.Core.Cursors;
using LinuXperience.Core.Dock;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Files;
using LinuXperience.Core.Icons;
using LinuXperience.Core.Terminal;
using LinuXperience.Core.Themes;
using LinuXperience.Core.WindowManagement;

namespace LinuXperience.Tests;

public static class ExtrasTests
{
    private static readonly byte[] CurBytes = { 0, 0, 2, 0, 1, 0, 32, 32, 0, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly byte[] PngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 };

    private static string MakeCursorPack(string root, string id, params string[] roles)
    {
        var dir = Path.Combine(root, id); Directory.CreateDirectory(dir);
        var def = new CursorPackDefinition { Id = id, Name = id };
        foreach (var r in roles) { def.Cursors[r] = r.ToLowerInvariant() + ".cur"; File.WriteAllBytes(Path.Combine(dir, r.ToLowerInvariant() + ".cur"), CurBytes); }
        File.WriteAllText(Path.Combine(dir, "pack.json"), JsonSerializer.Serialize(def));
        return dir;
    }

    public static void RunAll()
    {
        T.Run("Cursors: validation rejects bad roles, names, traversal, missing and fake files", () =>
        {
            var d = new CursorPackDefinition { Id = "ok-pack", Name = "x", Cursors = { ["Arrow"] = "a.cur" } };
            T.Eq(0, CursorPackRepository.Validate(d).Count);
            foreach (var bad in new[] { "../a.cur", "sub/a.cur", "a.exe", @"C:\a.cur", "a:x.cur" })
            { var x = new CursorPackDefinition { Id = "ok-pack", Name = "x", Cursors = { ["Arrow"] = bad } }; T.True(CursorPackRepository.Validate(x).Count > 0, bad); }
            T.True(CursorPackRepository.Validate(new CursorPackDefinition { Id = "ok-pack", Name = "x", Cursors = { ["Bogus"] = "a.cur" } }).Count > 0);
            T.True(CursorPackRepository.Validate(new CursorPackDefinition { Id = "Bad Id", Name = "x", Cursors = { ["Arrow"] = "a.cur" } }).Count > 0);
            T.True(CursorPackRepository.Validate(new CursorPackDefinition { Id = "ok-pack", Name = "x" }).Count > 0, "needs at least one role");
            var dir = T.TempDir();
            T.True(CursorPackRepository.Validate(d, dir).Any(m => m.Contains("missing")));
            File.WriteAllText(Path.Combine(dir, "a.cur"), "not a cursor"); T.True(CursorPackRepository.Validate(d, dir).Any(m => m.Contains("not a valid")));
            File.WriteAllBytes(Path.Combine(dir, "a.cur"), CurBytes); T.Eq(0, CursorPackRepository.Validate(d, dir).Count);
            T.True(CursorPackRepository.LooksLikeCursor("RIFF\0\0\0\0ACON"u8));
        });

        T.Run("Cursors: repository loads valid packs, reports broken ones; stager copies to a stable folder", () =>
        {
            var root = T.TempDir(); MakeCursorPack(root, "good-pack", "Arrow", "Hand");
            Directory.CreateDirectory(Path.Combine(root, "bad")); File.WriteAllText(Path.Combine(root, "bad", "pack.json"), "{ nope");
            var (packs, problems) = CursorPackRepository.Load(root);
            T.Eq(1, packs.Count); T.Eq(1, problems.Count);
            var staged = CursorPackStager.Stage(packs[0], Path.Combine(T.TempDir(), "applied"));
            T.Eq(2, staged.Count); T.True(staged.Values.All(File.Exists)); T.True(!staged["Arrow"].StartsWith(root));
            CursorPackStager.Stage(packs[0], Path.GetDirectoryName(Path.GetDirectoryName(staged["Arrow"]))!);   // re-staging overwrites cleanly
            T.Eq(0, CursorPackRepository.Load(Path.Combine(root, "nope")).Packs.Count);
        });

        T.Run("Engine + cursors: applied, then restored exactly (including values that did not exist)", () =>
        {
            var dir = T.TempDir(); var win = new FakeWindows(); var e = new TransformationEngine(win, new SnapshotStore(Path.Combine(dir, "b")));
            var original = win.Capture();
            var r = e.Enable(FakeWindows.Theme("t1", true, "#112233"), new Dictionary<string, string> { ["Arrow"] = @"C:\a\arrow.cur", ["Hand"] = @"C:\a\hand.cur", ["IBeam"] = @"C:\a\ibeam.cur" });
            T.True(r.Success, r.Message); T.Eq(@"C:\a\hand.cur", win.Cursors["Hand"]); T.Eq(@"C:\a\ibeam.cur", win.Cursors["IBeam"]);
            T.True(e.Restore().Success);
            T.Eq(@"%SystemRoot%\cursors\aero_arrow.cur", win.Cursors["Arrow"]); T.True(win.Cursors["Hand"] is null, "Hand did not exist originally");
            T.True(FakeWindows.Same(original, win.Capture()));
        });

        T.Run("Engine: a theme without cursors leaves them alone; an old backup without cursor data does not touch them", () =>
        {
            var dir = T.TempDir(); var win = new FakeWindows(); var store = new SnapshotStore(Path.Combine(dir, "b")); var e = new TransformationEngine(win, store);
            T.True(e.Enable(FakeWindows.Theme("t1", true, "#112233")).Success); T.Eq(@"%SystemRoot%\cursors\aero_arrow.cur", win.Cursors["Arrow"]);
            var snap = store.Load().Snapshot!; snap.CursorValues = null; store.SaveOriginal(snap);
            win.Cursors["Arrow"] = "user-changed"; T.True(e.Restore().Success); T.Eq("user-changed", win.Cursors["Arrow"]);
            T.True(JsonSerializer.Serialize(new WindowsSnapshot { CursorValues = new() { ["Arrow"] = null } }).Contains("null"), "absent values survive JSON");
        });

        T.Run("WtGuid: matches the id Windows Terminal uses for the 'Ubuntu' WSL profile; deterministic and distinct", () =>
        {
            T.Eq("{2c4de342-38b7-51cf-b940-2309a097f518}", WtGuid.ForWslDistro("Ubuntu"));
            T.Eq(WtGuid.ForWslDistro("Debian"), WtGuid.ForWslDistro("Debian")); T.True(WtGuid.ForWslDistro("Debian") != WtGuid.ForWslDistro("kali-linux"));
            T.True(System.Text.RegularExpressions.Regex.IsMatch(WtGuid.ForWslDistro("Arch"), "^\\{[0-9a-f]{8}-[0-9a-f]{4}-5[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}\\}$"));
        });

        T.Run("Terminal schemes: readable in dark and light themes for every built-in theme", () =>
        {
            var repo = ThemeRepository.Load(Path.Combine(T.RepoRoot(), "themes"), Path.Combine(T.TempDir(), "x"));
            T.Eq(7, repo.Themes.Count);
            foreach (var t in repo.Themes)
            {
                var c = TerminalSchemes.Build(t.Definition).Colors;
                T.True(Rgb.Contrast(c["foreground"], c["background"]) >= 7, $"{t.Definition.Id}: text contrast {Rgb.Contrast(c["foreground"], c["background"]):0.0}");
                foreach (var k in new[] { "red", "green", "yellow", "blue", "purple", "cyan" })
                    T.True(Rgb.Contrast(c[k], c["background"]) >= 3.0, $"{t.Definition.Id}: {k} contrast {Rgb.Contrast(c[k], c["background"]):0.0}");
                T.Eq(20, c.Count);
            }
            T.Eq("#808080", Rgb.Mix("#000000", "#FFFFFF", 0.5)); T.True(Math.Abs(Rgb.Contrast("#000000", "#FFFFFF") - 21) < 0.01);
        });

        T.Run("Terminal fragment: valid JSON, scheme + profile updates, WSL ids, removal only deletes our file", () =>
        {
            var theme = new ThemeDefinition { Id = "x-theme", Name = "X Theme", Accent = "#3584E4", Mode = "dark" };
            var json = TerminalFragment.Build(theme, new[] { "Ubuntu", "ubuntu", "docker", "" });
            using var doc = JsonDocument.Parse(json);
            var scheme = doc.RootElement.GetProperty("schemes")[0];
            T.Eq("LinuXperience X Theme", scheme.GetProperty("name").GetString()); T.True(scheme.TryGetProperty("brightPurple", out _) && scheme.TryGetProperty("cursorColor", out _));
            var profiles = doc.RootElement.GetProperty("profiles"); T.Eq(5, profiles.GetArrayLength(), "3 shells + 2 distinct distros");
            T.True(profiles.EnumerateArray().All(p => p.GetProperty("colorScheme").GetString() == "LinuXperience X Theme"));
            T.True(profiles.EnumerateArray().Any(p => p.GetProperty("updates").GetString() == "{2c4de342-38b7-51cf-b940-2309a097f518}"));
            var dir = Path.Combine(T.TempDir(), "Fragments", "LinuXperience");
            var state = T.TempDir();
            TerminalFragment.Apply(dir, json, state); T.True(File.Exists(Path.Combine(dir, "linuxperience.json")));
            File.WriteAllText(Path.Combine(dir, "someone-elses.json"), "{}");
            T.True(TerminalFragment.Remove(dir, state).Changed); T.True(File.Exists(Path.Combine(dir, "someone-elses.json")), "must not delete files we did not create"); T.True(Directory.Exists(dir));
            File.Delete(Path.Combine(dir, "someone-elses.json")); T.True(!TerminalFragment.Remove(dir, state).Changed); T.True(!Directory.Exists(dir), "empty folder removed");
        });

        T.Run("IconPack: validation, resolve by app then category, hostile names", () =>
        {
            var root = T.TempDir(); var dir = Path.Combine(root, "tiles"); Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "net.png"), PngBytes); File.WriteAllBytes(Path.Combine(dir, "chrome.png"), PngBytes);
            File.WriteAllText(Path.Combine(dir, "pack.json"), JsonSerializer.Serialize(new IconPackDefinition
            { Id = "tiles", Name = "Tiles", Categories = { ["Internet"] = "net.png" }, Apps = { ["Google Chrome"] = "chrome.png" } }));
            var (packs, problems) = IconPack.Load(root); T.Eq(1, packs.Count, string.Join(";", problems));
            var chrome = new AppEntry("1", "Google Chrome", "x", null, "", AppCategory.Internet); var other = new AppEntry("2", "Foo", "y", null, "", AppCategory.Internet);
            T.Eq(Path.Combine(dir, "chrome.png"), packs[0].Resolve(chrome)); T.Eq(Path.Combine(dir, "net.png"), packs[0].Resolve(other));
            T.True(packs[0].Resolve(new AppEntry("3", "Bar", "z", null, "", AppCategory.Games)) is null);
            var bad = new IconPackDefinition { Id = "bad-pack", Name = "b", Categories = { ["Nonsense"] = "../x.png" }, Apps = { ["a"] = "x.exe" } };
            T.True(IconPack.Validate(bad, null).Count >= 3);
            File.WriteAllText(Path.Combine(dir, "net.png"), "not png"); T.True(IconPack.Load(root).Problems.Count == 1);
        });

        T.Run("WindowTiler: halves, quarters, maximize, center; frame compensation", () =>
        {
            var work = new PxRect(0, 0, 1920, 1040);
            T.Eq(new PxRect(0, 0, 960, 1040), WindowTiler.Target(TileAction.LeftHalf, work)); T.Eq(new PxRect(960, 0, 1920, 1040), WindowTiler.Target(TileAction.RightHalf, work));
            T.Eq(new PxRect(0, 0, 1920, 520), WindowTiler.Target(TileAction.TopHalf, work)); T.Eq(new PxRect(0, 520, 1920, 1040), WindowTiler.Target(TileAction.BottomHalf, work));
            T.Eq(new PxRect(0, 0, 960, 520), WindowTiler.Target(TileAction.TopLeft, work)); T.Eq(new PxRect(960, 520, 1920, 1040), WindowTiler.Target(TileAction.BottomRight, work));
            T.Eq(work, WindowTiler.Target(TileAction.Maximize, work)); T.Eq(new PxRect(288, 104, 1632, 936), WindowTiler.Target(TileAction.Center, work));
            var offset = new PxRect(1920, 100, 3840, 1140); T.Eq(new PxRect(1920, 100, 2880, 1140), WindowTiler.Target(TileAction.LeftHalf, offset), "second monitor");
            var win = new PxRect(100, 100, 600, 500); var frame = new PxRect(107, 100, 593, 493);   // 7 px invisible side borders, 7 px bottom
            T.Eq(new PxRect(-7, 0, 967, 1047), WindowTiler.CompensateFrame(new PxRect(0, 0, 960, 1040), win, frame));
            T.Eq(new PxRect(0, 0, 100, 100), WindowTiler.CompensateFrame(new PxRect(0, 0, 100, 100), win, win), "no invisible border: unchanged");
        });

        T.Run("TilingHotKeys: unique keys, every action covered; theme pack ids validated", () =>
        {
            T.Eq(TilingHotKeys.All.Count, TilingHotKeys.All.Select(k => k.VirtualKey).Distinct().Count());
            T.Eq(Enum.GetValues<TileAction>().Length, TilingHotKeys.All.Select(k => k.Action).Distinct().Count());
            T.True(TilingHotKeys.All.All(k => k.Label.StartsWith("Ctrl+Alt+")));
            var t = new ThemeDefinition { Id = "a-b", Name = "x", Accent = "#000000", CursorPack = "linux-dark", IconPack = "" };
            T.Eq(0, ThemeValidator.Validate(t).Count);
            t.CursorPack = "../evil"; T.True(ThemeValidator.Validate(t).Any(m => m.Contains("cursorPack")));
            t.CursorPack = ""; t.IconPack = "C:\\x"; T.True(ThemeValidator.Validate(t).Any(m => m.Contains("iconPack")));
        });

        T.Run("Shipped assets: cursor packs and the tiles icon pack load with no problems; every dark/light theme maps to a real pack", () =>
        {
            var root = T.RepoRoot();
            var (cursors, cp) = CursorPackRepository.Load(Path.Combine(root, "cursors")); T.Eq(2, cursors.Count, string.Join(";", cp)); T.Eq(0, cp.Count);
            T.True(cursors.All(p => p.Definition.Cursors.Count == 4));
            var (icons, ip) = IconPack.Load(Path.Combine(root, "iconpacks")); T.Eq(1, icons.Count, string.Join(";", ip));
            foreach (var cat in Enum.GetValues<AppCategory>())
                T.True(icons[0].Resolve(new AppEntry("i", "Whatever", "p", null, "", cat)) is not null, "category " + cat);
            var repo = ThemeRepository.Load(Path.Combine(root, "themes"), Path.Combine(T.TempDir(), "x"));
            T.True(repo.Themes.All(th => cursors.Any(p => p.Definition.Id == th.Definition.CursorPack)));
        });

        T.Run("Breadcrumbs: drive, UNC, POSIX, odd input", () =>
        {
            var c = Breadcrumbs.Build(@"C:\Users\me\Docs");
            T.Eq("C:,Users,me,Docs", string.Join(",", c.Select(x => x.Name))); T.Eq(@"C:\", c[0].Path); T.Eq(@"C:\Users\me", c[2].Path);
            T.Eq(1, Breadcrumbs.Build(@"D:\").Count); T.Eq(@"D:\", Breadcrumbs.Build("D:")[0].Path);
            var unc = Breadcrumbs.Build(@"\\srv\share\a\b"); T.Eq(@"\\srv\share,a,b", string.Join(",", unc.Select(x => x.Name))); T.Eq(@"\\srv\share\a", unc[1].Path);
            var posix = Breadcrumbs.Build("/home/me/x"); T.Eq("/,home,me,x", string.Join(",", posix.Select(x => x.Name))); T.Eq("/home/me", posix[2].Path);
            T.Eq(0, Breadcrumbs.Build("").Count); T.Eq(0, Breadcrumbs.Build("relative\\path").Count);
            T.Eq(@"C:\Users", FileBrowserModel.ParentOf(@"C:\Users\me")); T.True(FileBrowserModel.ParentOf(@"C:\") is null);
        });

        T.Run("DirectoryLister: folders first, hidden filtered, errors reported not thrown", () =>
        {
            var d = T.TempDir(); Directory.CreateDirectory(Path.Combine(d, "zeta")); Directory.CreateDirectory(Path.Combine(d, "Alpha"));
            File.WriteAllText(Path.Combine(d, "b.txt"), "12345"); File.WriteAllText(Path.Combine(d, "A.txt"), ""); File.WriteAllText(Path.Combine(d, ".secret"), "x");
            var (list, err) = DirectoryLister.List(d, false);
            T.Eq("Alpha,zeta,A.txt,b.txt", string.Join(",", list.Select(e => e.Name)), "dirs first, case-insensitive order"); T.True(err is null);
            T.Eq(5L, list.First(e => e.Name == "b.txt").Size); T.True(DirectoryLister.List(d, true).Entries.Any(e => e.Name == ".secret"));
            T.True(DirectoryLister.List(Path.Combine(d, "nope"), false).Error is not null);
        });

        T.Run("DirectoryLister and FileSearch: dot-prefixed files and folders are hidden by default on every OS, shown when requested, and Windows Hidden/System attributes are respected", () =>
        {
            var d = T.TempDir();
            Directory.CreateDirectory(Path.Combine(d, ".dotdir"));
            File.WriteAllText(Path.Combine(d, ".dotdir", "report-inside.txt"), "x");
            File.WriteAllText(Path.Combine(d, ".dotreport.txt"), "x");
            File.WriteAllText(Path.Combine(d, "visible-report.txt"), "x");
            if (OperatingSystem.IsWindows())
            {
                var hiddenAttr = Path.Combine(d, "attr-hidden-report.txt");
                File.WriteAllText(hiddenAttr, "x");
                File.SetAttributes(hiddenAttr, FileAttributes.Hidden);
                var sysAttr = Path.Combine(d, "attr-system-report.txt");
                File.WriteAllText(sysAttr, "x");
                File.SetAttributes(sysAttr, FileAttributes.System);
            }

            var (defaultEntries, _) = DirectoryLister.List(d, false);
            T.Eq("visible-report.txt", string.Join(",", defaultEntries.Select(e => e.Name)), "dot-prefixed and hidden/system entries are excluded when showHidden=false");

            var (allEntries, _) = DirectoryLister.List(d, true);
            T.True(allEntries.Any(e => e.Name == ".dotdir" && e.IsDirectory), "dot-prefixed folder shown when showHidden=true");
            T.True(allEntries.Any(e => e.Name == ".dotreport.txt" && !e.IsDirectory), "dot-prefixed file shown when showHidden=true");
            if (OperatingSystem.IsWindows())
            {
                T.True(allEntries.Any(e => e.Name == "attr-hidden-report.txt"), "Windows Hidden file shown when showHidden=true");
                T.True(allEntries.Any(e => e.Name == "attr-system-report.txt"), "Windows System file shown when showHidden=true");
            }

            var searchResults = FileSearch.Search(d, "report", true, 50);
            T.Eq("visible-report.txt", string.Join(",", searchResults.Select(e => e.Name)), "FileSearch skips dot-prefixed files/folders and hidden/system files");

            var model = new FileBrowserModel();
            T.True(model.NavigateTo(d));
            T.Eq("visible-report.txt", string.Join(",", model.Entries.Select(e => e.Name)));
            model.SetShowHidden(true);
            T.True(model.Entries.Any(e => e.Name == ".dotdir") && model.Entries.Any(e => e.Name == ".dotreport.txt"));
            model.SetShowHidden(false);
            T.Eq("visible-report.txt", string.Join(",", model.Entries.Select(e => e.Name)));
        });

        T.Run("FileSearch: case-insensitive, recursive option, cap, cancellation, bad root", () =>
        {
            var d = T.TempDir(); Directory.CreateDirectory(Path.Combine(d, "sub", "deep"));
            File.WriteAllText(Path.Combine(d, "Report.txt"), ""); File.WriteAllText(Path.Combine(d, "sub", "report2.txt"), ""); File.WriteAllText(Path.Combine(d, "sub", "deep", "my-REPORT.md"), "");
            T.Eq(1, FileSearch.Search(d, "report", false, 50).Count); T.Eq(3, FileSearch.Search(d, "report", true, 50).Count);
            T.Eq(2, FileSearch.Search(d, "report", true, 2).Count); T.Eq(0, FileSearch.Search(d, "  ", true, 50).Count); T.Eq(0, FileSearch.Search(Path.Combine(d, "x"), "a", true, 5).Count);
            var cts = new CancellationTokenSource(); cts.Cancel();
            try { FileSearch.Search(d, "report", true, 50, cts.Token); T.True(false, "should cancel"); } catch (OperationCanceledException) { }
        });

        T.Run("RecentFiles: resolves shortcuts, newest first, de-duplicates, skips missing targets", () =>
        {
            var recent = T.TempDir(); var files = T.TempDir(); var r = new FakeResolver();
            string Make(string name, int ageMin, bool exists = true)
            {
                var target = Path.Combine(files, name); if (exists) File.WriteAllText(target, "x");
                var lnk = Path.Combine(recent, name + ".lnk"); File.WriteAllText(lnk, ""); File.SetLastWriteTimeUtc(lnk, DateTime.UtcNow.AddMinutes(-ageMin)); r.Targets[name] = target; return target;
            }
            Make("old.txt", 60); Make("new.txt", 1); Make("gone.txt", 5, exists: false);
            var dup = Path.Combine(recent, "dup.lnk"); File.WriteAllText(dup, ""); r.Targets["dup"] = Path.Combine(files, "new.txt");
            var list = RecentFiles.List(recent, r, 10);
            T.Eq("new.txt,old.txt", string.Join(",", list.Select(e => e.Name))); T.Eq(1, RecentFiles.List(recent, r, 1).Count); T.Eq(0, RecentFiles.List(Path.Combine(recent, "x"), r, 5).Count);
        });

        T.Run("FileBrowserModel: back/forward/up history, forward cleared by new navigation, missing folders refused", () =>
        {
            var root = T.TempDir(); foreach (var n in new[] { "a", "b", "c" }) Directory.CreateDirectory(Path.Combine(root, n));
            var m = new FileBrowserModel();
            T.True(m.NavigateTo(root) && m.NavigateTo(Path.Combine(root, "a")) && m.NavigateTo(Path.Combine(root, "b")));
            T.True(m.CanGoBack && !m.CanGoForward); T.True(m.Back()); T.Eq(Path.Combine(root, "a"), m.CurrentPath); T.True(m.CanGoForward);
            T.True(m.NavigateTo(Path.Combine(root, "c"))); T.True(!m.CanGoForward, "new navigation clears forward history");
            T.True(m.Back() && m.Back()); T.Eq(root, m.CurrentPath); T.True(!m.Back());
            T.True(!m.NavigateTo(Path.Combine(root, "missing")) && m.Message is not null); T.Eq(root, m.CurrentPath, "failed navigation keeps the current folder");
            T.True(m.NavigateTo(Path.Combine(root, "a")) && m.Up()); T.Eq(root, m.CurrentPath);
            File.WriteAllText(Path.Combine(root, ".h"), ""); m.Refresh(); T.True(!m.Entries.Any(e => e.Name == ".h")); m.SetShowHidden(true); T.True(m.Entries.Any(e => e.Name == ".h"));
            m.ShowList(new[] { new FileEntry("r", "r", false, 1, DateTime.UtcNow) }, "search"); T.Eq(1, m.Entries.Count); T.Eq(root, m.CurrentPath);
        });

        T.Run("FileBrowserModel: path normalization and OS-appropriate case semantics", () =>
        {
            var root = T.TempDir();
            var dirA = Path.Combine(root, "Alpha");
            var dirB = Path.Combine(dirA, "Beta");
            Directory.CreateDirectory(dirB);

            var m = new FileBrowserModel();
            T.True(m.NavigateTo(root));
            T.True(m.NavigateTo(dirA));
            T.True(m.NavigateTo(dirB));
            T.True(m.CanGoBack && !m.CanGoForward);

            // Trailing separator for the current folder must not create a duplicate history entry.
            T.True(m.NavigateTo(dirB + Path.DirectorySeparatorChar));
            T.Eq(dirB, m.CurrentPath);
            T.True(m.Back());
            T.Eq(dirA, m.CurrentPath);
            T.True(m.Forward());
            T.Eq(dirB, m.CurrentPath);

            // Up navigation and missing folder refusal.
            T.True(m.Up());
            T.Eq(dirA, m.CurrentPath);
            T.True(!m.NavigateTo(Path.Combine(root, "does-not-exist")) && m.Message is not null);
            T.Eq(dirA, m.CurrentPath);

            if (OperatingSystem.IsWindows())
            {
                // On Windows, differing case for the same folder must not push a new history entry.
                var upperA = Path.Combine(root, "ALPHA");
                T.True(m.NavigateTo(upperA));
                T.True(m.Back());
                T.Eq(dirB, m.CurrentPath, "Windows path comparison is case-insensitive");
            }
            else if (OperatingSystem.IsLinux())
            {
                // On Linux, 'alpha' and 'Alpha' are distinct directories.
                var lowerA = Path.Combine(root, "alpha");
                Directory.CreateDirectory(lowerA);
                T.True(m.NavigateTo(lowerA));
                T.Eq(lowerA, m.CurrentPath);
                T.True(m.Back());
                T.Eq(dirA, m.CurrentPath, "Linux path comparison is case-sensitive");
            }
        });
    }
}
