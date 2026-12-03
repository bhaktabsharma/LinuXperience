using LinuXperience.Core.Logging;
using LinuXperience.Core.Performance;
using LinuXperience.Core.Settings;

namespace LinuXperience.Tests;

public static class MiscTests
{
    private static SystemCapabilities Caps(long ram, int cores, bool battery = false, bool onBattery = false, int build = 22631) =>
        new(ram, cores, battery, onBattery, build);

    public static void RunAll()
    {
        T.Run("ModeRecommender covers low-end, battery, mid and high-end PCs", () =>
        {
            T.Eq(PerformanceMode.UltraLight, ModeRecommender.Recommend(Caps(2048, 4)).Mode);
            T.Eq(PerformanceMode.UltraLight, ModeRecommender.Recommend(Caps(16384, 2)).Mode);
            T.Eq(PerformanceMode.UltraLight, ModeRecommender.Recommend(Caps(6000, 8, true, true)).Mode);
            T.Eq(PerformanceMode.Balanced, ModeRecommender.Recommend(Caps(16384, 12, true, true)).Mode);
            T.Eq(PerformanceMode.Balanced, ModeRecommender.Recommend(Caps(8192, 4)).Mode);
            T.Eq(PerformanceMode.PremiumVisual, ModeRecommender.Recommend(Caps(32768, 16)).Mode);
        });

        T.Run("ModeProfiles: Ultra Light turns everything optional off", () =>
        {
            var u = ModeProfiles.For(PerformanceMode.UltraLight);
            T.True(!u.Animations && !u.Transparency && !u.Blur && !u.Widgets && !u.HoverEffects && !u.ExpensiveAnimations);
            T.True(ModeProfiles.For(PerformanceMode.PremiumVisual).Blur);
            T.True(!ModeProfiles.For(PerformanceMode.Balanced).Blur);
        });

        T.Run("SystemCapabilities: Windows build floor", () =>
        {
            T.True(Caps(8192, 4, build: 17763).IsSupportedWindows);
            T.True(!Caps(8192, 4, build: 16299).IsSupportedWindows);
        });

        T.Run("SettingsStore: defaults, round-trip, corrupt file, invalid enum", () =>
        {
            var p = Path.Combine(T.TempDir(), "settings.json"); var s = new SettingsStore(p);
            T.Eq(PerformanceMode.Balanced, s.Load().Mode);
            s.Save(new AppSettings { Mode = PerformanceMode.UltraLight, LastThemeId = "arch-dark" });
            var l = s.Load(); T.Eq(PerformanceMode.UltraLight, l.Mode); T.Eq("arch-dark", l.LastThemeId);
            File.WriteAllText(p, "{ broken"); T.Eq(PerformanceMode.Balanced, s.Load().Mode);
            File.WriteAllText(p, "{ \"mode\": 999 }"); T.Eq(PerformanceMode.Balanced, s.Load().Mode);
            File.WriteAllText(p, "{ \"MODE\": \"UltraLight\" }"); T.Eq(PerformanceMode.UltraLight, s.Load().Mode, "keys are case-insensitive");
            File.WriteAllText(p, "{ \"mode\": \"Premium\\u0056isual\" }"); T.Eq(PerformanceMode.PremiumVisual, s.Load().Mode);
        });

        T.Run("Logging never throws, even on an unwritable path", () =>
        {
            var dir = T.TempDir(); var file = Path.Combine(dir, "f"); File.WriteAllText(file, "x");
            var bad = new FileLog(Path.Combine(file, "sub", "log.txt")); bad.Info("a"); bad.Warn("b"); bad.Error("c", new Exception("d"));
            var good = new FileLog(Path.Combine(dir, "ok.log")); good.Error("boom", new InvalidOperationException("why"));
            T.True(File.ReadAllText(Path.Combine(dir, "ok.log")).Contains("InvalidOperationException: why"));
            NullLog.Instance.Info("noop");
        });

        T.Run("AppPaths: everything lives under one root", () =>
        {
            var p = new AppPaths(Path.Combine("x", "root"));
            T.True(new[] { p.BackupDir, p.UserThemesDir, p.SettingsFile, p.LogFile }.All(s => s.StartsWith(p.Root)));
            T.True(AppPaths.ForCurrentUser().Root.EndsWith("LinuXperience"));
        });
    }
}
