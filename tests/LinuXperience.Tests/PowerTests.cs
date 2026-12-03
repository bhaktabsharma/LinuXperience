using LinuXperience.Core.Performance;
using LinuXperience.Core.Power;
using LinuXperience.Core.Settings;

namespace LinuXperience.Tests;

public sealed class FakePowerSource : IPowerSource
{
    public PowerSnapshot Next = Ac();
    public bool Throw;
    public int Reads;
    public PowerSnapshot Read() { Reads++; if (Throw) throw new IOException("power boom"); return Next; }

    public static PowerSnapshot Ac(int pct = 90) => new(true, false, true, pct, null, false, true);
    public static PowerSnapshot Battery(int pct = 70, bool saver = false) => new(true, true, false, pct, TimeSpan.FromHours(3), saver, true);
    public static PowerSnapshot Desktop() => new(false, false, false, null, null, false, true);
}

public static class PowerTests
{
    private static PowerDecision D(PowerSnapshot p, PowerSettings s, PerformanceMode m, bool active = true) => PowerPolicy.Decide(p, s, m, active);

    public static void RunAll()
    {
        T.Run("Power: defaults are opt-in (auto-switch off, reduce-effects on)", () =>
        {
            var s = new PowerSettings();
            T.True(!s.AutoSwitchOnBattery && !s.UsePremiumOnAc && s.ReduceEffectsOnBattery);
            T.True(!new AppSettings().Power.AutoSwitchOnBattery);
        });

        T.Run("Power policy: AC with defaults keeps the chosen mode and its effects", () =>
        {
            var d = D(FakePowerSource.Ac(), new PowerSettings(), PerformanceMode.Balanced);
            T.Eq(PowerProfile.Balanced, d.Profile); T.True(d.Effects.Transparency && d.Effects.Animations && !d.OnBattery);
        });

        T.Run("Power policy: battery without permission does NOT switch mode, but drops blur/transparency/expensive animations", () =>
        {
            var d = D(FakePowerSource.Battery(), new PowerSettings(), PerformanceMode.Balanced);
            T.Eq(PowerProfile.Balanced, d.Profile); T.True(d.OnBattery);
            T.True(!d.Effects.Transparency && !d.Effects.Blur && !d.Effects.ExpensiveAnimations && d.Effects.Animations);
        });

        T.Run("Power policy: auto-switch on battery -> Battery Saver with everything optional off", () =>
        {
            var d = D(FakePowerSource.Battery(), new PowerSettings { AutoSwitchOnBattery = true }, PerformanceMode.PremiumVisual);
            T.Eq(PowerProfile.BatterySaver, d.Profile); T.Eq(PerformanceMode.UltraLight, d.Mode);
            var e = d.Effects; T.True(!e.Animations && !e.Transparency && !e.Blur && !e.Widgets && !e.HoverEffects && !e.ExpensiveAnimations);
        });

        T.Run("Power policy: Premium on battery is downgraded to Balanced (AC-only profile)", () =>
        {
            var d = D(FakePowerSource.Battery(), new PowerSettings(), PerformanceMode.PremiumVisual);
            T.Eq(PowerProfile.Balanced, d.Profile); T.True(!d.Effects.Blur && !d.Effects.ExpensiveAnimations);
        });

        T.Run("Power policy: user can keep Premium on battery by turning reduce-effects off", () =>
        {
            var d = D(FakePowerSource.Battery(), new PowerSettings { ReduceEffectsOnBattery = false }, PerformanceMode.PremiumVisual);
            T.Eq(PowerProfile.PluggedInPremium, d.Profile); T.True(d.Effects.Blur && d.Effects.ExpensiveAnimations);
        });

        T.Run("Power policy: Plugged-in Premium on AC when enabled", () =>
        {
            var d = D(FakePowerSource.Ac(), new PowerSettings { UsePremiumOnAc = true }, PerformanceMode.UltraLight);
            T.Eq(PowerProfile.PluggedInPremium, d.Profile); T.True(d.Effects.Blur && d.Effects.ExpensiveAnimations && d.Effects.Widgets);
        });

        T.Run("Power policy: desktop PC (no battery) is never treated as on battery", () =>
        {
            var d = D(FakePowerSource.Desktop(), new PowerSettings { AutoSwitchOnBattery = true }, PerformanceMode.Balanced);
            T.Eq(PowerProfile.Balanced, d.Profile); T.True(!d.OnBattery);
        });

        T.Run("Power policy: unknown power source is treated as plugged in", () =>
        {
            var d = D(PowerSnapshot.Unknown, new PowerSettings { AutoSwitchOnBattery = true }, PerformanceMode.Balanced);
            T.Eq(PowerProfile.Balanced, d.Profile); T.True(d.Reason.Contains("unknown"));
        });

        T.Run("Power policy: Windows Battery Saver counts when auto-switch is allowed", () =>
        {
            var p = FakePowerSource.Ac() with { WindowsBatterySaverOn = true };
            T.Eq(PowerProfile.BatterySaver, D(p, new PowerSettings { AutoSwitchOnBattery = true }, PerformanceMode.Balanced).Profile);
            T.Eq(PowerProfile.Balanced, D(p, new PowerSettings(), PerformanceMode.Balanced).Profile);
        });

        T.Run("Power policy: idle/locked desktop pauses animations in every mode", () =>
        {
            foreach (var m in Enum.GetValues<PerformanceMode>())
            {
                var e = D(FakePowerSource.Ac(), new PowerSettings(), m, active: false).Effects;
                T.True(!e.Animations && !e.ExpensiveAnimations && !e.HoverEffects, "mode " + m);
            }
        });

        T.Run("Coordinator: reads once at start, never polls, raises event only on real change", () =>
        {
            var src = new FakePowerSource(); var settings = new PowerSettings(); var mode = PerformanceMode.Balanced;
            var c = new PowerCoordinator(src, () => settings, () => mode);
            T.Eq(1, src.Reads, "one read at construction");
            Thread.Sleep(50); T.Eq(1, src.Reads, "no background reads");
            var fired = 0; c.DecisionChanged += _ => fired++;
            c.Refresh(); c.Refresh(); T.Eq(0, fired, "same state => no event");
            src.Next = FakePowerSource.Battery(); c.Refresh(); T.Eq(1, fired); T.True(c.Decision.OnBattery);
            c.Refresh(); T.Eq(1, fired, "repeat reading => no event");
            settings.AutoSwitchOnBattery = true; c.Refresh(); T.Eq(2, fired); T.Eq(PowerProfile.BatterySaver, c.Decision.Profile);
            src.Next = FakePowerSource.Ac(); c.Refresh(); T.Eq(3, fired); T.Eq(PowerProfile.Balanced, c.Decision.Profile);
            mode = PerformanceMode.UltraLight; c.Refresh(); T.Eq(4, fired);
        });

        T.Run("Coordinator: DesktopActive toggles animations; read errors keep last state", () =>
        {
            var src = new FakePowerSource(); var s = new PowerSettings();
            var c = new PowerCoordinator(src, () => s, () => PerformanceMode.Balanced);
            T.True(c.Decision.Effects.Animations);
            c.DesktopActive = false; T.True(!c.Decision.Effects.Animations);
            c.DesktopActive = true; T.True(c.Decision.Effects.Animations);
            src.Throw = true; src.Next = FakePowerSource.Battery();
            c.Refresh();                                  // must not throw
            T.True(!c.Decision.OnBattery, "kept last known snapshot");
        });

        T.Run("BatteryHistory: ignores desktops, dedupes bursts, caps memory", () =>
        {
            var h = new BatteryHistory(50); var t0 = DateTimeOffset.UtcNow;
            h.Add(t0, FakePowerSource.Desktop()); h.Add(t0, PowerSnapshot.Unknown); T.Eq(0, h.Samples.Count);
            h.Add(t0, FakePowerSource.Battery(80)); h.Add(t0.AddSeconds(5), FakePowerSource.Battery(80)); T.Eq(1, h.Samples.Count);
            h.Add(t0.AddSeconds(30), FakePowerSource.Battery(80)); T.Eq(2, h.Samples.Count);
            for (var i = 0; i < 200; i++) h.Add(t0.AddMinutes(i + 1), FakePowerSource.Battery(79 - i % 5));
            T.True(h.Samples.Count <= 50);
        });

        T.Run("BatteryHistory: drain needs 15+ minutes on battery, then matches the true rate", () =>
        {
            var h = new BatteryHistory(); var t0 = DateTimeOffset.UtcNow;
            for (var m = 0; m <= 10; m++) h.Add(t0.AddMinutes(m), FakePowerSource.Battery(90 - m / 6));
            T.True(h.CurrentDrain() is null, "10 minutes is too short");
            h = new BatteryHistory();
            for (var m = 0; m <= 60; m++) h.Add(t0.AddMinutes(m), FakePowerSource.Battery((int)Math.Round(90 - 12.0 * m / 60)));
            var d = h.CurrentDrain(); T.True(d is not null);
            T.True(Math.Abs(d!.Value.PercentPerHour - 12.0) < 0.6, "drain was " + d.Value.PercentPerHour);
            h.Add(t0.AddMinutes(61), FakePowerSource.Ac());
            h.Add(t0.AddMinutes(62), new PowerSnapshot(true, false, true, 77, null, false, true));
            T.True(h.CurrentDrain() is null, "plugged in => no current drain");
        });

        T.Run("SelfMetrics: CPU percent maths and live read", () =>
        {
            T.Eq(12.5, SelfMetricsReader.CpuPercent(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), 8));
            T.Eq(0.0, SelfMetricsReader.CpuPercent(TimeSpan.FromSeconds(1), TimeSpan.Zero, 8));
            var m = SelfMetricsReader.Read(); T.True(m is not null && m.WorkingSetMb > 1 && m.Threads > 0);
        });

        T.Run("Settings: old settings file without a power section loads with safe defaults", () =>
        {
            var p = Path.Combine(T.TempDir(), "s.json"); var store = new SettingsStore(p);
            File.WriteAllText(p, "{ \"schemaVersion\": 1, \"mode\": \"UltraLight\", \"lastThemeId\": \"arch-dark\" }");
            var s = store.Load(); T.Eq(PerformanceMode.UltraLight, s.Mode); T.True(!s.Power.AutoSwitchOnBattery && s.Power.ReduceEffectsOnBattery);
            File.WriteAllText(p, "{ \"power\": null }"); T.True(store.Load().Power is not null);
            s.Power.AutoSwitchOnBattery = true; s.Power.UsePremiumOnAc = true; store.Save(s);
            var back = store.Load(); T.True(back.Power.AutoSwitchOnBattery && back.Power.UsePremiumOnAc);
        });
    }
}
