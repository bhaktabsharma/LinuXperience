using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LinuXperience.Tests;

/// <summary>Listed means: discovered by --list and deliberately not run.</summary>
public enum TestOutcome { Passed, Failed, Skipped, Listed }

/// <param name="FailureType">Exception type of a failure (JUnit "type"), when there is one.</param>
/// <param name="Trace">Stack trace of a failure, kept for the JUnit file only.</param>
public sealed record TestRecord(string Suite, string Name, TestOutcome Outcome, string? Detail, TimeSpan Duration, string? FailureType = null, string? Trace = null);

/// <summary>Thrown by <see cref="T.True"/>, <see cref="T.Eq{TV}"/> and <see cref="T.Fail"/>. The failure is also recorded on the running test before the throw, so catching the exception does not hide it.</summary>
public sealed class AssertionException : Exception
{
    public AssertionException(string message) : base(message) { }
}

/// <summary>Thrown by <see cref="T.SkipTest"/>: the running test ends as skipped, with the reason, instead of passing.</summary>
public sealed class TestSkippedException : Exception
{
    public TestSkippedException(string reason) : base(reason) { }
}

/// <summary>Process exit codes of the test executable. Only <see cref="Passed"/> means "tests ran, at least one passed, none failed".</summary>
public static class TestExit
{
    /// <summary>At least one test passed, none failed, and any skip limit was respected.</summary>
    public const int Passed = 0;
    /// <summary>At least one test failed, a name was duplicated or blank, or a suite crashed outside a test.</summary>
    public const int Failed = 1;
    /// <summary>No test was discovered. "Zero tests" is never reported as a success.</summary>
    public const int NothingDiscovered = 2;
    /// <summary>A results file that was asked for could not be written, so the outcome cannot be recorded.</summary>
    public const int ResultsNotWritten = 3;
    /// <summary>Tests were discovered but none passed (every one was skipped): nothing was verified.</summary>
    public const int NothingPassed = 4;
    /// <summary>More tests were skipped than <c>--max-skipped</c> allows.</summary>
    public const int TooManySkipped = 5;
    /// <summary>Unknown or incomplete command-line option.</summary>
    public const int UsageError = 64;
}

/// <summary>Command line: <c>--results junit.xml --summary-json summary.json --summary-md summary.md --label Windows --max-skipped 0 --list</c>.</summary>
public sealed class RunOptions
{
    public const string Usage =
        "Usage: LinuXperience.Tests [--results <junit.xml>] [--summary-json <file>] [--summary-md <file>] [--label <text>] [--max-skipped <n>] | --list\n" +
        "  --results       write a JUnit XML file (one entry per test)\n" +
        "  --summary-json  write the discovered/passed/failed/skipped counts as JSON\n" +
        "  --summary-md    append a Markdown summary (for example to $GITHUB_STEP_SUMMARY)\n" +
        "  --label         name this run in the summaries (for example the operating system)\n" +
        "  --max-skipped   fail (exit 5) when more than <n> tests were skipped; 0 means no skip is acceptable\n" +
        "  --list          list the tests without running them (cannot be combined with the options above)\n" +
        "Exit codes: 0 passed, 1 failures or registration errors, 2 no tests discovered, 3 results file not written, 4 no test passed, 5 too many skipped, 64 usage error.";

    public string? JUnitPath { get; private set; }
    public string? SummaryJsonPath { get; private set; }
    public string? SummaryMarkdownPath { get; private set; }
    public string? Label { get; private set; }
    public int? MaxSkipped { get; private set; }
    public bool ListOnly { get; private set; }

    public static bool TryParse(string[] args, out RunOptions options, out string error)
    {
        options = new RunOptions();
        error = "";
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            switch (a)
            {
                case "--list":
                    options.ListOnly = true;
                    break;
                case "--results":
                case "--summary-json":
                case "--summary-md":
                case "--label":
                case "--max-skipped":
                    if (i + 1 >= args.Length || args[i + 1].StartsWith("--", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(args[i + 1]))
                    {
                        error = "Option " + a + " needs a value.";
                        return false;
                    }
                    var value = args[++i];
                    if (a == "--results") options.JUnitPath = value;
                    else if (a == "--summary-json") options.SummaryJsonPath = value;
                    else if (a == "--summary-md") options.SummaryMarkdownPath = value;
                    else if (a == "--label") options.Label = value;
                    else if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var max)) options.MaxSkipped = max;
                    else
                    {
                        error = "Option --max-skipped needs a whole number of 0 or more, not '" + value + "'.";
                        return false;
                    }
                    break;
                default:
                    error = "Unknown option '" + a + "'.";
                    return false;
            }
        }
        if (options.ListOnly && (options.JUnitPath is not null || options.SummaryJsonPath is not null || options.SummaryMarkdownPath is not null || options.MaxSkipped is not null))
        {
            error = "--list runs nothing, so it cannot be combined with --results, --summary-json, --summary-md or --max-skipped (they would be silently ignored).";
            return false;
        }
        return true;
    }
}

/// <summary>The test that is running right now on this logical thread of execution. It lets an assertion fail its own test even when the exception is swallowed.</summary>
internal sealed class TestContext
{
    internal static readonly AsyncLocal<TestContext?> Current = new();

    private readonly TestRunner _owner;
    private readonly string _suite;
    private readonly string _name;
    private readonly List<string> _failures = new();
    private bool _finished;

    internal TestContext(TestRunner owner, string suite, string name) { _owner = owner; _suite = suite; _name = name; }

    internal void Note(string message)
    {
        bool late;
        lock (_failures)
        {
            late = _finished;
            if (!late) _failures.Add(message);
        }
        if (late) _owner.RecordLateFailure(_suite, _name, message);
    }

    internal string[] Finish()
    {
        lock (_failures)
        {
            _finished = true;
            return _failures.ToArray();
        }
    }
}

/// <summary>
/// Dependency-free test runner (no NuGet needed), kept deliberately: see documentation/TESTING.md for why it was not replaced by xUnit.
/// Discovery and execution share one code path, so <c>--list</c> reports exactly what a run discovers. It counts what it discovered, passed,
/// failed and skipped, never reports "zero tests" or "nothing passed" as success, and writes machine-readable results.
/// Instances are independent so the runner itself can be tested.
/// </summary>
public sealed class TestRunner
{
    private const string TempPrefix = "lxtest-";

    private readonly object _gate = new();
    private readonly List<TestRecord> _records = new();
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private readonly List<(string Path, string Root)> _tempDirs = new();
    private readonly TextWriter _out;
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public TestRunner(TextWriter output) => _out = output;

    public string CurrentSuite { get; set; } = "";
    public bool ListOnly { get; set; }
    public string? Label { get; set; }
    public int? MaxSkipped { get; set; }
    public int LeftoverTempDirs { get; private set; }
    public IReadOnlyList<TestRecord> Records { get { lock (_gate) return _records.ToArray(); } }

    /// <summary>Every registration is counted, in a run and in --list alike: Discovered = Passed + Failed + Skipped + Listed.</summary>
    public int Discovered => Count(null);
    public int Passed => Count(TestOutcome.Passed);
    public int Failed => Count(TestOutcome.Failed);
    public int Skipped => Count(TestOutcome.Skipped);

    private int Count(TestOutcome? outcome)
    {
        lock (_gate) return outcome is null ? _records.Count : _records.Count(r => r.Outcome == outcome);
    }

    public int ExitCode =>
        Failed > 0 ? TestExit.Failed :
        Discovered == 0 ? TestExit.NothingDiscovered :
        ListOnly ? TestExit.Passed :
        Passed == 0 ? TestExit.NothingPassed :
        MaxSkipped is { } max && Skipped > max ? TestExit.TooManySkipped :
        TestExit.Passed;

    public string Status =>
        Failed > 0 ? "failed" :
        Discovered == 0 ? "none-discovered" :
        ListOnly ? "listed" :
        Passed == 0 ? "none-passed" :
        MaxSkipped is { } max && Skipped > max ? "too-many-skipped" :
        "passed";

    public string SummaryLine => string.Create(CultureInfo.InvariantCulture,
        $"{Passed} passed, {Failed} failed, {Skipped} skipped ({Discovered} discovered)");

    // ---------------------------------------------------------------- registration and execution

    /// <summary>Registers (and, unless listing, runs) a test. Blank and duplicate names are failures in both modes.</summary>
    public void Run(string name, Action test)
    {
        if (!Admit(name)) return;
        if (ListOnly) { Add(CurrentSuite, name, TestOutcome.Listed, null, TimeSpan.Zero); return; }

        var context = new TestContext(this, CurrentSuite, name);
        var previous = TestContext.Current.Value;
        TestContext.Current.Value = context;
        Exception? thrown = null;
        string? skipReason = null;
        AssertionException? reached = null;
        var sw = Stopwatch.StartNew();
        try { test(); }
        catch (TestSkippedException s) { skipReason = s.Message; }
        catch (AssertionException a) { reached = a; }
        catch (Exception ex) { thrown = ex; }
        finally
        {
            sw.Stop();
            TestContext.Current.Value = previous;
        }
        var recorded = context.Finish().ToList();
        // An assertion exception that reaches the runner is a failure whether or not it was recorded first (it could be thrown directly).
        if (reached is not null && !recorded.Contains(reached.Message)) recorded.Add(reached.Message);
        var assertions = recorded.ToArray();

        if (thrown is not null)
        {
            var detail = thrown.GetType().Name + ": " + thrown.Message;
            if (assertions.Length > 0) detail += " | failed assertion(s): " + string.Join(" | ", assertions);
            Add(CurrentSuite, name, TestOutcome.Failed, detail, sw.Elapsed, thrown.GetType().Name, thrown.StackTrace);
        }
        else if (assertions.Length > 0)
        {
            var detail = "AssertionException: " + string.Join(" | ", assertions);
            if (reached is null || assertions.Length > 1) detail += " (an assertion failed but its exception was caught inside the test or the code it called; it still fails the test)";
            Add(CurrentSuite, name, TestOutcome.Failed, detail, sw.Elapsed, nameof(AssertionException));
        }
        else if (skipReason is not null) Add(CurrentSuite, name, TestOutcome.Skipped, skipReason, sw.Elapsed);
        else Add(CurrentSuite, name, TestOutcome.Passed, null, sw.Elapsed);
    }

    /// <summary>Records a test that is deliberately not run, with the reason. Prefer <see cref="T.SkipTest"/> inside a test, which keeps the registration identical on every machine.</summary>
    public void Skip(string name, string reason)
    {
        if (!Admit(name)) return;
        Add(CurrentSuite, name, ListOnly ? TestOutcome.Listed : TestOutcome.Skipped, ListOnly ? null : reason, TimeSpan.Zero);
    }

    /// <summary>Runs one suite's registration code. An exception that escapes it is a failure, in a run and in --list, so a crash can never hide behind a passing count.</summary>
    public void RunSuite(string name, Action registerAndRun)
    {
        CurrentSuite = name;
        try { registerAndRun(); }
        catch (Exception ex) { RecordSuiteCrash(name, ex); }
    }

    public void RecordSuiteCrash(string suite, Exception ex) =>
        Add(suite, "Suite '" + suite + "' crashed outside a test", TestOutcome.Failed, ex.GetType().Name + ": " + ex.Message, TimeSpan.Zero, ex.GetType().Name, ex.StackTrace);

    internal void RecordLateFailure(string suite, string test, string message) =>
        Add(suite, "Assertion failed after test '" + test + "' had finished", TestOutcome.Failed, "AssertionException: " + message, TimeSpan.Zero, nameof(AssertionException));

    private bool Admit(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            Add(CurrentSuite, "<unnamed test>", TestOutcome.Failed, "A test needs a non-empty name; it was not registered or run.", TimeSpan.Zero);
            return false;
        }
        bool fresh;
        lock (_gate) fresh = _names.Add(XmlSafe(name));
        if (!fresh)
        {
            Add(CurrentSuite, name, TestOutcome.Failed, "Duplicate test name (names must be unique across ALL suites); this test did not run. Results would be ambiguous.", TimeSpan.Zero);
            return false;
        }
        return true;
    }

    private void Add(string suite, string name, TestOutcome outcome, string? detail, TimeSpan duration, string? failureType = null, string? trace = null)
    {
        lock (_gate) _records.Add(new TestRecord(suite, name, outcome, detail, duration, failureType, trace));
        if (ListOnly) return;   // --list prints its own table in Complete
        switch (outcome)
        {
            case TestOutcome.Passed: _out.WriteLine("PASS  " + Flat(name)); break;
            case TestOutcome.Skipped: _out.WriteLine("SKIP  " + Flat(name)); WriteDetail(detail); break;
            default: _out.WriteLine("FAIL  " + Flat(name)); WriteDetail(detail); break;
        }
    }

    // ---------------------------------------------------------------- console safety

    /// <summary>One line, no control characters: a name or message cannot start a new console line (for example a GitHub workflow command).</summary>
    internal static string Flat(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(char.IsControl(ch) ? ' ' : ch);
        return sb.ToString();
    }

    private void WriteDetail(string? detail)
    {
        var lines = (detail ?? "").Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        for (var i = 0; i < lines.Length; i++) _out.WriteLine((i == 0 ? "      -> " : "      |  ") + Flat(lines[i]));
    }

    // ---------------------------------------------------------------- temporary folders

    public string TempDir()
    {
        var root = Path.GetTempPath();
        var d = Path.Combine(root, TempPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        lock (_tempDirs) _tempDirs.Add((d, root));
        return d;
    }

    /// <summary>True only for a folder this runner could have made: a direct child of the temp root it was created in, named lxtest-&lt;32 hex digits&gt;.</summary>
    internal static bool IsOwnTempDir(string path, string root)
    {
        try
        {
            var sep = new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar };
            var full = Path.GetFullPath(path).TrimEnd(sep);
            var parent = Path.GetDirectoryName(full);
            var expected = Path.GetFullPath(root).TrimEnd(sep);
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return parent is not null && string.Equals(parent, expected, comparison) && Regex.IsMatch(Path.GetFileName(full), "^" + TempPrefix + "[0-9a-f]{32}$");
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return false; }
    }

    private void CleanTempDirs()
    {
        (string Path, string Root)[] dirs;
        lock (_tempDirs) { dirs = _tempDirs.ToArray(); _tempDirs.Clear(); }
        var left = 0;
        foreach (var (path, root) in dirs)
        {
            if (!Directory.Exists(path)) continue;
            if (!IsOwnTempDir(path, root)) { left++; _out.WriteLine("WARNING: refusing to delete '" + Flat(path) + "': it is not a folder this runner created."); continue; }
            if (!TryDelete(path)) { left++; _out.WriteLine("WARNING: could not remove the temporary folder '" + Flat(path) + "'."); }
        }
        LeftoverTempDirs = left;
    }

    private static bool TryDelete(string path)
    {
        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                // A link is removed as a link; its target is never entered.
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) Directory.Delete(path, false);
                else Directory.Delete(path, true);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 0) ClearReadOnly(path);
            }
        }
        return !Directory.Exists(path);
    }

    private static void ClearReadOnly(string root)
    {
        try
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
            foreach (var entry in Directory.EnumerateFileSystemEntries(root, "*", options))
            {
                var attributes = File.GetAttributes(entry);
                if ((attributes & FileAttributes.ReadOnly) != 0) File.SetAttributes(entry, attributes & ~FileAttributes.ReadOnly);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the retry reports what is left */ }
    }

    // ---------------------------------------------------------------- finishing

    /// <summary>Prints the summary, writes every requested result file (one failing destination does not stop the others), removes temporary folders and returns the process exit code.</summary>
    public int Complete(RunOptions options)
    {
        CleanTempDirs();

        if (ListOnly)
        {
            var records = Records;
            foreach (var r in records.Where(r => r.Outcome != TestOutcome.Failed)) _out.WriteLine(Flat(r.Suite) + " | " + Flat(r.Name));
            foreach (var r in records.Where(r => r.Outcome == TestOutcome.Failed)) _out.WriteLine("REGISTRATION ERROR: " + Flat(r.Name) + " -> " + Flat(r.Detail));
            _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"\n{Discovered} tests discovered (listed only; none were run)"));
            return ExitCode;
        }

        _out.WriteLine();
        _out.WriteLine(SummaryLine);
        foreach (var r in Records.Where(r => r.Outcome == TestOutcome.Skipped))
            _out.WriteLine("SKIPPED: " + Flat(r.Name) + " (" + Flat(r.Detail) + ")");
        switch (Status)
        {
            case "none-discovered": _out.WriteLine("NO TESTS WERE DISCOVERED. That is not a pass."); break;
            case "none-passed": _out.WriteLine("NO TEST PASSED (every discovered test was skipped). Nothing was verified; that is not a pass."); break;
            case "too-many-skipped": _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Skipped} tests were skipped but at most {MaxSkipped} may be. That is not a pass.")); break;
        }
        if (LeftoverTempDirs > 0) _out.WriteLine(string.Create(CultureInfo.InvariantCulture, $"WARNING: {LeftoverTempDirs} temporary folder(s) could not be removed."));

        var errors = new List<string>();
        TryWrite(options.JUnitPath, ToJUnitText, append: false, errors);
        TryWrite(options.SummaryJsonPath, ToJson, append: false, errors);
        TryWrite(options.SummaryMarkdownPath, ToMarkdown, append: true, errors);
        if (errors.Count > 0)
        {
            foreach (var e in errors) _out.WriteLine("The results file could not be written: " + Flat(e));
            return TestExit.ResultsNotWritten;
        }
        return ExitCode;
    }

    private static void TryWrite(string? path, Func<string> text, bool append, List<string> errors)
    {
        if (path is null) return;
        try { WriteFile(path, text(), append); }
        catch (Exception ex) { errors.Add(path + ": " + ex.GetType().Name + ": " + ex.Message); }
    }

    private static void WriteFile(string path, string text, bool append)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var utf8 = new UTF8Encoding(false);
        if (append) { File.AppendAllText(full, text, utf8); return; }
        // Write beside the target and move it into place, so a crash never leaves a half-written results file.
        var temporary = full + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllText(temporary, text, utf8);
            File.Move(temporary, full, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* nothing more can be done */ }
        }
    }

    // ---------------------------------------------------------------- result formats

    private static string Seconds(TimeSpan t) => t.TotalSeconds.ToString("0.000", CultureInfo.InvariantCulture);

    /// <summary>Removes characters that XML 1.0 cannot carry, including unpaired surrogates (a test name or message must never make the results file unwritable).</summary>
    internal static string XmlSafe(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            if (char.IsHighSurrogate(ch) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(ch).Append(s[i + 1]); i++; }
            else sb.Append(!char.IsSurrogate(ch) && XmlConvert.IsXmlChar(ch) ? ch : '?');
        }
        return sb.ToString();
    }

    private string RunTitle => "LinuXperience.Tests" + (string.IsNullOrWhiteSpace(Label) ? "" : " (" + Flat(Label) + ")");

    public XDocument ToJUnit()
    {
        var records = Records;
        var root = new XElement("testsuites",
            new XAttribute("name", XmlSafe(RunTitle)),
            new XAttribute("tests", records.Count),
            new XAttribute("failures", records.Count(r => r.Outcome == TestOutcome.Failed)),
            new XAttribute("errors", 0),
            new XAttribute("time", Seconds(_clock.Elapsed)));   // no "skipped" here: the JUnit schema allows it on a testsuite, not on testsuites
        foreach (var group in records.GroupBy(r => r.Suite))
        {
            var suiteName = XmlSafe(group.Key.Length == 0 ? "Tests" : group.Key);
            var suite = new XElement("testsuite",
                new XAttribute("name", suiteName),
                new XAttribute("tests", group.Count()),
                new XAttribute("failures", group.Count(r => r.Outcome == TestOutcome.Failed)),
                new XAttribute("errors", 0),
                new XAttribute("skipped", group.Count(r => r.Outcome is TestOutcome.Skipped or TestOutcome.Listed)),
                new XAttribute("time", Seconds(TimeSpan.FromTicks(group.Sum(r => r.Duration.Ticks)))));
            foreach (var r in group)
            {
                var tc = new XElement("testcase",
                    new XAttribute("classname", suiteName),
                    new XAttribute("name", XmlSafe(r.Name)),
                    new XAttribute("time", Seconds(r.Duration)));
                if (r.Outcome == TestOutcome.Failed)
                {
                    var body = XmlSafe(r.Detail) + (string.IsNullOrEmpty(r.Trace) ? "" : "\n" + XmlSafe(r.Trace));
                    tc.Add(new XElement("failure",
                        new XAttribute("message", XmlSafe(Flat(r.Detail))),
                        new XAttribute("type", XmlSafe(r.FailureType ?? "Failure")),
                        body));
                }
                else if (r.Outcome == TestOutcome.Skipped) tc.Add(new XElement("skipped", new XAttribute("message", XmlSafe(Flat(r.Detail)))));
                else if (r.Outcome == TestOutcome.Listed) tc.Add(new XElement("skipped", new XAttribute("message", "listed only; not run")));
                suite.Add(tc);
            }
            root.Add(suite);
        }
        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    /// <summary>The JUnit file as written: XDocument.ToString() drops the XML declaration, so it is added here.</summary>
    public string ToJUnitText() => "<?xml version=\"1.0\" encoding=\"utf-8\"?>\n" + ToJUnit().Root!.ToString(SaveOptions.None) + "\n";

    private sealed record Summary(string? Label, int Discovered, int Passed, int Failed, int Skipped, string Status, int ExitCode, int? MaxSkipped, double Seconds,
        IReadOnlyList<string> Failures, IReadOnlyList<string> SkippedTests);

    public string ToJson()
    {
        var records = Records;
        var summary = new Summary(Label, Discovered, Passed, Failed, Skipped, Status, ExitCode, MaxSkipped, Math.Round(_clock.Elapsed.TotalSeconds, 3),
            records.Where(r => r.Outcome == TestOutcome.Failed).Select(r => r.Name + " -> " + r.Detail).ToList(),
            records.Where(r => r.Outcome == TestOutcome.Skipped).Select(r => r.Name + " (" + r.Detail + ")").ToList());
        return JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
    }

    /// <summary>Escapes Markdown and HTML so a test name or message cannot break the table, spoof a heading or inject markup into a step summary.</summary>
    internal static string Md(string? s, int max = 300)
    {
        var flat = Flat(s);
        if (flat.Length > max) flat = flat[..max] + "... (shortened; the JUnit file has the full text)";
        var sb = new StringBuilder(flat.Length + 8);
        foreach (var ch in flat)
        {
            switch (ch)
            {
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '&': sb.Append("&amp;"); break;
                case '\\': case '`': case '*': case '_': case '[': case ']': case '|': case '#': case '~': sb.Append('\\').Append(ch); break;
                default: sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    public string ToMarkdown()
    {
        var records = Records;
        var sb = new StringBuilder();
        var verdict = Status switch
        {
            "passed" => "PASSED",
            "failed" => "FAILED",
            "none-discovered" => "NO TESTS DISCOVERED (not a pass)",
            "none-passed" => "NO TEST PASSED (all skipped; not a pass)",
            "too-many-skipped" => "TOO MANY SKIPPED (not a pass)",
            _ => "LISTED ONLY (nothing was run)",
        };
        sb.Append("### LinuXperience tests").Append(string.IsNullOrWhiteSpace(Label) ? "" : " (" + Md(Label, 60) + ")").Append(": ").Append(verdict).Append("\n\n");
        sb.Append("| Discovered | Passed | Failed | Skipped |\n|---:|---:|---:|---:|\n");
        sb.Append(string.Create(CultureInfo.InvariantCulture, $"| {Discovered} | {Passed} | {Failed} | {Skipped} |\n\n"));
        foreach (var r in records.Where(r => r.Outcome == TestOutcome.Failed)) sb.Append("- FAILED: ").Append(Md(r.Name)).Append(" -> ").Append(Md(r.Detail)).Append('\n');
        foreach (var r in records.Where(r => r.Outcome == TestOutcome.Skipped)) sb.Append("- skipped: ").Append(Md(r.Name)).Append(" (").Append(Md(r.Detail)).Append(")\n");
        return sb.Append('\n').ToString();
    }
}

/// <summary>The static face of the default runner, so test code reads <c>T.Run(...)</c>, <c>T.True(...)</c>.</summary>
public static class T
{
    private static readonly AsyncLocal<TestRunner?> Override = new();

    public static TestRunner Default { get; } = new(Console.Out);

    /// <summary>The runner that <c>T.Run</c> registers with: the default one, unless <see cref="Use"/> is active.</summary>
    public static TestRunner Runner => Override.Value ?? Default;

    /// <summary>Directs <c>T.Run</c>/<c>T.Skip</c> to another runner until disposed (used to list every suite without running it).</summary>
    public static IDisposable Use(TestRunner runner)
    {
        var previous = Override.Value;
        Override.Value = runner;
        return new Scope(() => Override.Value = previous);
    }

    private sealed class Scope : IDisposable
    {
        private readonly Action _restore;
        public Scope(Action restore) => _restore = restore;
        public void Dispose() => _restore();
    }

    public static void Run(string name, Action test) => Runner.Run(name, test);

    public static void Skip(string name, string reason) => Runner.Skip(name, reason);

    /// <summary>Ends the running test as SKIPPED with a reason. A test that returns early instead is counted as a pass.</summary>
    [DoesNotReturn]
    public static void SkipTest(string reason) => throw new TestSkippedException(reason);

    /// <summary>Records the failure on the running test, then throws. Recording first means catching the exception cannot turn the failure into a pass.</summary>
    [DoesNotReturn]
    public static void Fail(string message)
    {
        TestContext.Current.Value?.Note(message);
        throw new AssertionException(message);
    }

    public static void True(bool condition, string message = "expected true")
    {
        if (!condition) Fail(message);
    }

    public static void Eq<TV>(TV expected, TV actual, string? message = null)
    {
        if (!EqualityComparer<TV>.Default.Equals(expected, actual))
            Fail($"{message ?? "values differ"}: expected <{expected}> but was <{actual}>");
    }

    public static string TempDir() => Runner.TempDir();

    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LinuXperience.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new Exception("Repository root (LinuXperience.sln) not found.");
    }
}
