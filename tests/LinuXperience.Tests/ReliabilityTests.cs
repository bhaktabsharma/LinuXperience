using LinuXperience.Core.Backup;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Reliability;
using LinuXperience.Core.Settings;
using LinuXperience.Core.Terminal;

namespace LinuXperience.Tests;

public static class ReliabilityTests
{
    private sealed class Env
    {
        public string Base = T.TempDir();
        public AppPaths Paths;
        public FakeWindows Win = new();
        public TransformationEngine Engine;
        public string FragDir;
        public bool StartupRemoved, StartupThrows;
        public Env()
        {
            Paths = new AppPaths(Path.Combine(Base, "LinuXperience"));
            FragDir = Path.Combine(Base, "Fragments", "LinuXperience");
            Engine = new TransformationEngine(Win, new SnapshotStore(Paths.BackupDir));
        }
        public UninstallCleanup Cleanup() => new(Engine, Paths, () => StartupThrows ? throw new InvalidOperationException("registry locked") : StartupRemoved = true, FragDir);
        public void Populate()
        {
            Directory.CreateDirectory(Path.Combine(Paths.AppliedDir, "cursors")); File.WriteAllText(Path.Combine(Paths.AppliedDir, "cursors", "arrow.cur"), "x");
            Directory.CreateDirectory(Paths.UserThemesDir); File.WriteAllText(Path.Combine(Paths.UserThemesDir, "mine.txt"), "user theme");
            File.WriteAllText(Paths.SettingsFile, "{}"); Directory.CreateDirectory(Paths.BenchDir); File.WriteAllText(Path.Combine(Paths.BenchDir, "bench-x.csv"), "data");
            TerminalFragment.Apply(FragDir, "{}", Paths.TerminalStateDir);
        }
    }

    public static void RunAll()
    {
        T.Run("Cleanup: restores Windows, removes only what we created, keeps user data by default", () =>
        {
            var e = new Env(); var original = e.Win.Capture(); e.Populate();
            T.True(e.Engine.Enable(FakeWindows.Theme("t1", true, "#112233"), new Dictionary<string, string> { ["Arrow"] = "x" }).Success);
            var r = e.Cleanup().Run(purgeData: false);
            T.True(r.RestoreOk && r.AllOk, string.Join("; ", r.Steps.Select(s => s.Name + "=" + s.Ok + ":" + s.Detail)));
            T.True(FakeWindows.Same(original, e.Win.Capture())); T.True(e.StartupRemoved);
            T.True(!File.Exists(Path.Combine(e.FragDir, "linuxperience.json")) && !Directory.Exists(e.Paths.AppliedDir));
            T.True(File.Exists(Path.Combine(e.Paths.UserThemesDir, "mine.txt")) && File.Exists(e.Paths.SettingsFile) && File.Exists(Path.Combine(e.Paths.BenchDir, "bench-x.csv")), "user data stays");
        });

        T.Run("Cleanup: a failed restore keeps cursor copies and refuses to purge", () =>
        {
            var e = new Env(); e.Populate(); T.True(e.Engine.Enable(FakeWindows.Theme("t1", true, "#112233")).Success);
            e.Win.FailRestore = true;
            var r = e.Cleanup().Run(purgeData: true);
            T.True(!r.RestoreOk && !r.AllOk); T.True(Directory.Exists(e.Paths.AppliedDir), "Windows may still point at these"); T.True(Directory.Exists(e.Paths.Root), "nothing purged");
            T.True(r.Steps.Any(s => s.Name == "Application data" && !s.Ok && s.Detail.Contains("kept")));
            e.Win.FailRestore = false; var again = e.Cleanup().Run(purgeData: true);
            T.True(again.AllOk && !Directory.Exists(e.Paths.Root), "a later run succeeds and purges");
        });

        T.Run("Cleanup: purge works only for a folder named LinuXperience; one failing step does not stop the others", () =>
        {
            T.True(UninstallCleanup.IsSafeToPurge(@"C:\Users\me\AppData\Local\LinuXperience"));
            foreach (var bad in new[] { @"C:\", "", @"C:\Users", @"C:\Users\me\Documents", "/", @"C:\Users\me\AppData\Local\LinuXperience2", @"C:\x\linuxperience" })
                T.True(!UninstallCleanup.IsSafeToPurge(bad), bad);
            var e = new Env(); e.Populate(); e.StartupThrows = true;
            var r = e.Cleanup().Run(purgeData: false);
            T.True(r.RestoreOk && !r.AllOk && r.Steps.Any(s => s.Name == "Startup entry" && !s.Ok && s.Detail.Contains("locked")));
            T.True(!Directory.Exists(e.Paths.AppliedDir) && !File.Exists(Path.Combine(e.FragDir, "linuxperience.json")), "later steps still ran");
            var wrong = new AppPaths(Path.Combine(e.Base, "Documents")); Directory.CreateDirectory(wrong.Root); File.WriteAllText(Path.Combine(wrong.Root, "mine.docx"), "x");
            var rr = new UninstallCleanup(e.Engine, wrong, () => true, e.FragDir).Run(purgeData: true);
            T.True(File.Exists(Path.Combine(wrong.Root, "mine.docx")) && rr.Steps.Any(s => s.Name == "Application data" && !s.Ok), "an unexpected folder is never deleted");
        });

        T.Run("Cleanup: idempotent on a PC where LinuXperience was never turned on", () =>
        {
            var e = new Env(); var r1 = e.Cleanup().Run(purgeData: true); T.True(r1.AllOk, string.Join("; ", r1.Steps.Select(s => s.Name + ":" + s.Detail)));
            var r2 = e.Cleanup().Run(purgeData: false); T.True(r2.AllOk);
        });

        T.Run("Engine verification: a policy that ignores dark mode produces a warning, not a failure or rollback", () =>
        {
            var e = new Env(); e.Win.PolicyBlocksTheme = true;
            var r = e.Engine.Enable(FakeWindows.Theme("t1", true, "#112233"));
            T.True(r.Success && e.Engine.IsEnabled); T.True(r.Warnings.Any(w => w.Contains("light/dark")), string.Join("|", r.Warnings));
            var ok = new Env().Engine.Enable(FakeWindows.Theme("t1", true, "#112233")); T.Eq(0, ok.Warnings.Count);
        });

        T.Run("Compatibility: build thresholds and notes", () =>
        {
            T.True(Compatibility.Describe(22631).StartsWith("Windows 11") && Compatibility.Describe(19045).StartsWith("Windows 10") && Compatibility.Describe(10240).Contains("older"));
            T.Eq(0, Compatibility.Notes(22631).Count); T.Eq(0, Compatibility.Notes(19045).Count);
            var n1809 = Compatibility.Notes(17763); T.Eq(1, n1809.Count); T.True(n1809[0].Detail.Contains("1903"));
            var old = Compatibility.Notes(16299); T.True(old.Count == 1 && !old[0].Supported);
        });
    }
}
