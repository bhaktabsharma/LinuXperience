using LinuXperience.Core;
using LinuXperience.Core.Backup;
using LinuXperience.Core.Engine;

namespace LinuXperience.Tests;

public static class EngineTests
{
    private static (TransformationEngine Engine, FakeWindows Win, SnapshotStore Store, WindowsSnapshot Original, string Dir) Make()
    {
        var dir = T.TempDir();
        var win = new FakeWindows();
        var store = new SnapshotStore(Path.Combine(dir, "backup"));
        return (new TransformationEngine(win, store), win, store, FakeWindows.Clone(win.State), dir);
    }

    public static void RunAll()
    {
        T.Run("Engine: Enable applies theme, Restore returns EXACT original", () =>
        {
            var (e, win, store, original, dir) = Make();
            var r = e.Enable(FakeWindows.Theme("t1", dark: true, "#112233"));
            T.True(r.Success, r.Message); T.True(e.IsEnabled);
            T.Eq(0, win.State.AppsUseLightTheme); T.Eq(unchecked((int)0xFF332211), win.State.DwmAccentColor);
            T.True(!FakeWindows.Same(original, win.State), "state must have changed");
            var back = e.Restore();
            T.True(back.Success, back.Message); T.True(!e.IsEnabled);
            T.True(FakeWindows.Same(original, win.State), "restored state must equal original (including absent values)");
            T.Eq(1, Directory.GetFiles(Path.Combine(dir, "backup", "history"), "restored-*.json").Length);
        });

        T.Run("Engine: switching themes keeps the TRUE original backup", () =>
        {
            var (e, win, _, original, _) = Make();
            T.True(e.Enable(FakeWindows.Theme("t1", true, "#112233", "a.jpg")).Success);
            T.True(e.Enable(FakeWindows.Theme("t2", false, "#AABBCC", "b.jpg")).Success);
            T.Eq(1, win.State.AppsUseLightTheme);
            T.True(e.Restore().Success);
            T.True(FakeWindows.Same(original, win.State), "must return to the original, not to theme 1");
        });

        T.Run("Engine: Restore with nothing enabled changes nothing", () =>
        {
            var (e, win, _, original, _) = Make();
            var r = e.Restore();
            T.True(r.Success && !e.IsEnabled); T.Eq(0, win.RestoreCalls); T.True(FakeWindows.Same(original, win.State));
        });

        T.Run("Engine: apply failure rolls back automatically", () =>
        {
            var (e, win, _, original, _) = Make();
            win.FailApply = true;
            var r = e.Enable(FakeWindows.Theme("t1", true, "#112233", "x.jpg"));
            T.True(!r.Success); T.True(!e.IsEnabled); T.True(FakeWindows.Same(original, win.State), "partial change must be undone");
        });

        T.Run("Engine: apply AND rollback failure keeps backup; retry succeeds", () =>
        {
            var (e, win, _, original, _) = Make();
            win.FailApply = true; win.FailRestore = true;
            var r = e.Enable(FakeWindows.Theme("t1", true, "#112233", "x.jpg"));
            T.True(!r.Success && e.IsEnabled, "backup must be kept");
            win.FailApply = false; win.FailRestore = false;
            T.True(e.Restore().Success); T.True(!e.IsEnabled); T.True(FakeWindows.Same(original, win.State));
        });

        T.Run("Engine: failed restore keeps backup for retry", () =>
        {
            var (e, win, _, original, _) = Make();
            T.True(e.Enable(FakeWindows.Theme("t1", true, "#112233")).Success);
            win.FailRestore = true;
            var r = e.Restore();
            T.True(!r.Success && e.IsEnabled);
            win.FailRestore = false;
            T.True(e.Restore().Success); T.True(FakeWindows.Same(original, win.State));
        });

        T.Run("Engine: corrupt backup is quarantined on Enable (with warning)", () =>
        {
            var (e, _, store, _, dir) = Make();
            Directory.CreateDirectory(Path.Combine(dir, "backup"));
            File.WriteAllText(store.FilePath, "{ garbage");
            var r = e.Enable(FakeWindows.Theme("t1", true, "#112233"));
            T.True(r.Success, r.Message); T.Eq(1, r.Warnings.Count);
            T.Eq(1, Directory.GetFiles(Path.Combine(dir, "backup", "history"), "corrupt-*.json").Length);
            T.True(store.Load().Status == SnapshotStatus.Ok);
        });

        T.Run("Engine: corrupt backup blocks Restore and changes nothing", () =>
        {
            var (e, win, store, _, dir) = Make();
            Directory.CreateDirectory(Path.Combine(dir, "backup"));
            File.WriteAllText(store.FilePath, "nope");
            var r = e.Restore();
            T.True(!r.Success); T.Eq(0, win.RestoreCalls); T.True(File.Exists(store.FilePath), "file must be left in place");
        });

        T.Run("Engine: if the backup cannot be written, NOTHING is changed", () =>
        {
            var dir = T.TempDir();
            var blocker = Path.Combine(dir, "blocker"); File.WriteAllText(blocker, "i am a file, not a folder");
            var win = new FakeWindows();
            var e = new TransformationEngine(win, new SnapshotStore(blocker));
            var r = e.Enable(FakeWindows.Theme("t1", true, "#112233"));
            T.True(!r.Success); T.Eq(0, win.ApplyCalls, "Apply must not run without a safe backup");
        });

        T.Run("Engine: a backup left by an interrupted session is honored", () =>
        {
            var (e, win, store, original, dir) = Make();
            T.True(e.Enable(FakeWindows.Theme("t1", true, "#112233")).Success);
            var e2 = new TransformationEngine(win, new SnapshotStore(Path.Combine(dir, "backup")));   // "app restarted"
            T.True(e2.IsEnabled);
            T.True(e2.Restore().Success); T.True(FakeWindows.Same(original, win.State));
        });

        T.Run("SnapshotStore: round-trip, version check, history pruning", () =>
        {
            var dir = T.TempDir(); var store = new SnapshotStore(dir);
            T.True(store.Load().Status == SnapshotStatus.Missing);
            var s = new FakeWindows().Capture(); s.CapturedAtUtc = DateTimeOffset.UtcNow;
            store.SaveOriginal(s);
            var l = store.Load(); T.True(l.Status == SnapshotStatus.Ok && FakeWindows.Same(s, l.Snapshot!));
            T.True(!File.Exists(store.FilePath + ".tmp"), "no temp file left behind");
            File.WriteAllText(store.FilePath, "{\"schemaVersion\": 99}");
            T.True(store.Load().Status == SnapshotStatus.Corrupt);
            for (var i = 0; i < 13; i++) { store.SaveOriginal(s); store.Archive(); Thread.Sleep(3); }
            T.Eq(10, Directory.GetFiles(Path.Combine(dir, "history"), "restored-*.json").Length);
        });

        T.Run("AtomicFile: overwrites and leaves no temp file", () =>
        {
            var p = Path.Combine(T.TempDir(), "sub", "f.txt");
            AtomicFile.WriteAllText(p, "one"); AtomicFile.WriteAllText(p, "two");
            T.Eq("two", File.ReadAllText(p)); T.True(!File.Exists(p + ".tmp"));
        });
    }
}
