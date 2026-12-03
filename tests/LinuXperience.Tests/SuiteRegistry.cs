namespace LinuXperience.Tests;

/// <summary>
/// The one list of test suites. Program.cs runs it, and the registration tests (HarnessTests) check it against the source files,
/// so a suite that is written but not listed here fails a test instead of silently never running.
/// </summary>
public static class SuiteRegistry
{
    public static IReadOnlyList<(string Name, Action RunAll)> All { get; } = new (string, Action)[]
    {
        ("Themes", ThemeTests.RunAll),
        ("Engine", EngineTests.RunAll),
        ("Misc", MiscTests.RunAll),
        ("Power", PowerTests.RunAll),
        ("Bench", BenchTests.RunAll),
        ("Desktop", DesktopTests.RunAll),
        ("Extras", ExtrasTests.RunAll),
        ("Resources", ResourceTests.RunAll),
        ("Reliability", ReliabilityTests.RunAll),
        ("Safety", SafetyTests.RunAll),
        ("TestRunner", HarnessTests.RunAll),
        ("ReleaseEngineering", ReleaseEngineeringTests.RunAll),
    };

    /// <summary>Runs (or, in --list mode, only registers) every suite. A suite that throws outside a test is recorded as a failure.</summary>
    public static void RunAll(TestRunner runner)
    {
        foreach (var (name, runAll) in All) runner.RunSuite(name, runAll);
    }
}
