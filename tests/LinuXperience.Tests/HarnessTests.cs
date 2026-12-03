using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace LinuXperience.Tests;

/// <summary>Tests of the test runner itself: the counts it reports are the only evidence a pass is real, so they are checked.</summary>
public static class HarnessTests
{
    private static TestRunner Quiet(bool list = false) => new(TextWriter.Null) { CurrentSuite = "Sample", ListOnly = list };

    private static RunOptions Opts(params string[] args)
    {
        T.True(RunOptions.TryParse(args, out var options, out var error), error);
        return options;
    }

    private static void Swallow(Action a)
    {
        try { a(); }
        catch (Exception) { /* a catch-all, like the code under test may have */ }
    }

    /// <summary>One pass, four failures (a real one, a duplicate name, a swallowed assertion, a suite crash) and two skips, over two suites.</summary>
    private static TestRunner Mixed()
    {
        var r = Quiet();
        r.RunSuite("Alpha", () =>
        {
            r.Run("passes", () => { });
            r.Run("fails <&> \"quoted\" | pipe", () => throw new InvalidOperationException("boom"));
            r.Run("passes", () => { });
        });
        r.RunSuite("Beta", () =>
        {
            r.Skip("registered skip", "reason & more");
            r.Run("skips itself", () => T.SkipTest("needs rights"));
            r.Run("swallowed", () => Swallow(() => T.True(false, "hidden")));
            throw new InvalidOperationException("suite blew up");
        });
        return r;
    }

    // The rules of the Jenkins junit-10 schema (jenkinsci/xunit-plugin, MIT) that this runner's output must obey, written as a strict subset so that
    // an attribute the real schema does not allow (for example "skipped" on <testsuites>) is rejected here too. The audit also validates real output
    // with the full schema using xmllint (documentation/TEST_HARNESS_AUDIT_V080.md).
    private const string JUnitSchema = """
        <xs:schema xmlns:xs='http://www.w3.org/2001/XMLSchema' elementFormDefault='qualified'>
          <xs:simpleType name='secs'><xs:restriction base='xs:string'><xs:pattern value='[0-9]+\.[0-9]{3}'/></xs:restriction></xs:simpleType>
          <xs:element name='testsuites'>
            <xs:complexType>
              <xs:sequence><xs:element ref='testsuite' minOccurs='0' maxOccurs='unbounded'/></xs:sequence>
              <xs:attribute name='name' type='xs:string'/>
              <xs:attribute name='time' type='secs'/>
              <xs:attribute name='tests' type='xs:nonNegativeInteger'/>
              <xs:attribute name='failures' type='xs:nonNegativeInteger'/>
              <xs:attribute name='errors' type='xs:nonNegativeInteger'/>
            </xs:complexType>
          </xs:element>
          <xs:element name='testsuite'>
            <xs:complexType>
              <xs:sequence><xs:element ref='testcase' minOccurs='0' maxOccurs='unbounded'/></xs:sequence>
              <xs:attribute name='name' type='xs:string' use='required'/>
              <xs:attribute name='tests' type='xs:nonNegativeInteger' use='required'/>
              <xs:attribute name='failures' type='xs:nonNegativeInteger' use='required'/>
              <xs:attribute name='errors' type='xs:nonNegativeInteger' use='required'/>
              <xs:attribute name='skipped' type='xs:nonNegativeInteger'/>
              <xs:attribute name='time' type='secs'/>
            </xs:complexType>
          </xs:element>
          <xs:element name='testcase'>
            <xs:complexType>
              <xs:choice minOccurs='0' maxOccurs='1'><xs:element ref='failure'/><xs:element ref='skipped'/></xs:choice>
              <xs:attribute name='name' type='xs:string' use='required'/>
              <xs:attribute name='classname' type='xs:string'/>
              <xs:attribute name='time' type='secs'/>
            </xs:complexType>
          </xs:element>
          <xs:element name='failure'>
            <xs:complexType><xs:simpleContent><xs:extension base='xs:string'>
              <xs:attribute name='message' type='xs:string'/>
              <xs:attribute name='type' type='xs:string'/>
            </xs:extension></xs:simpleContent></xs:complexType>
          </xs:element>
          <xs:element name='skipped'>
            <xs:complexType><xs:attribute name='message' type='xs:string'/><xs:attribute name='type' type='xs:string'/></xs:complexType>
          </xs:element>
        </xs:schema>
        """;

    private static List<string> SchemaErrors(string xml)
    {
        var errors = new List<string>();
        var settings = new XmlReaderSettings { ValidationType = ValidationType.Schema, ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings };
        using (var xsd = XmlReader.Create(new StringReader(JUnitSchema))) settings.Schemas.Add(null, xsd);
        settings.ValidationEventHandler += (_, e) => errors.Add(e.Message);
        using var reader = XmlReader.Create(new StringReader(xml), settings);
        while (reader.Read()) { }
        return errors;
    }

    public static void RunAll()
    {
        T.Run("Test runner: pass, fail and skip are counted separately, and a skip is never a pass", () =>
        {
            var r = Quiet();
            r.Run("passes", () => { });
            r.Run("fails", () => throw new InvalidOperationException("boom"));
            r.Skip("skipped", "needs a thing that is not here");
            T.Eq(3, r.Discovered, "discovered");
            T.Eq(1, r.Passed, "passed");
            T.Eq(1, r.Failed, "failed");
            T.Eq(1, r.Skipped, "skipped");
            T.True(r.SummaryLine.Contains("1 passed, 1 failed, 1 skipped (3 discovered)"), r.SummaryLine);
            var skip = r.Records.Single(x => x.Name == "skipped");
            T.True(skip.Outcome == TestOutcome.Skipped && skip.Detail == "needs a thing that is not here");
        });

        T.Run("Test runner: exit codes - all passed is 0, a failure is 1, zero tests is 2, nothing passed is 4, too many skips is 5 (never a success)", () =>
        {
            var ok = Quiet(); ok.Run("a", () => { }); ok.Skip("b", "reason");
            T.Eq(TestExit.Passed, ok.ExitCode, "one pass plus a skip");

            var bad = Quiet(); bad.Run("a", () => { }); bad.Run("b", () => throw new Exception("x"));
            T.Eq(TestExit.Failed, bad.ExitCode, "a failure");

            var none = Quiet();
            T.Eq(TestExit.NothingDiscovered, none.ExitCode, "nothing discovered");
            T.Eq("none-discovered", none.Status);

            var onlySkipped = Quiet(); onlySkipped.Skip("a", "reason"); onlySkipped.Run("b", () => T.SkipTest("reason"));
            T.Eq(0, onlySkipped.Passed, "nothing passed");
            T.Eq(TestExit.NothingPassed, onlySkipped.ExitCode, "skipped tests alone verify nothing, so the run is not a success");
            T.Eq("none-passed", onlySkipped.Status);
            T.True(onlySkipped.ToMarkdown().Contains("not a pass") && !onlySkipped.ToMarkdown().Contains(": PASSED"), "the Markdown verdict agrees");

            var limited = Quiet(); limited.MaxSkipped = 0; limited.Run("a", () => { }); limited.Skip("b", "reason");
            T.Eq(TestExit.TooManySkipped, limited.ExitCode, "a skip where none is allowed");
            T.Eq("too-many-skipped", limited.Status);
            var allowed = Quiet(); allowed.MaxSkipped = 1; allowed.Run("a", () => { }); allowed.Skip("b", "reason");
            T.Eq(TestExit.Passed, allowed.ExitCode, "one skip where one is allowed");
        });

        T.Run("Test runner: a failure keeps its exception type and message; a suite crash outside a test counts as a failure", () =>
        {
            var r = Quiet();
            r.Run("throws", () => throw new ArgumentException("bad value"));
            r.RecordSuiteCrash("Sample", new InvalidOperationException("setup exploded"));
            var f = r.Records.Where(x => x.Outcome == TestOutcome.Failed).ToList();
            T.Eq(2, f.Count);
            T.True(f[0].Detail == "ArgumentException: bad value", f[0].Detail ?? "");
            T.True(f[1].Name.Contains("crashed outside a test") && f[1].Detail!.Contains("setup exploded"));
            T.Eq(TestExit.Failed, r.ExitCode);
        });

        T.Run("Test runner: a suite that throws outside a test is a failure, in a run and in --list, and the next suite still runs", () =>
        {
            foreach (var list in new[] { false, true })
            {
                var r = Quiet(list);
                r.RunSuite("Boom", () => { r.Run("before", () => { }); throw new InvalidOperationException("static initializer failed"); });
                r.RunSuite("After", () => r.Run("after", () => { }));
                T.Eq(3, r.Discovered, "before + the crash record + after (list=" + list + ")");
                T.Eq(1, r.Failed, "the crash (list=" + list + ")");
                T.Eq(TestExit.Failed, r.ExitCode, "list=" + list);
                T.True(r.Records.Any(x => x.Suite == "Boom" && x.Name.Contains("crashed outside a test") && x.Detail!.Contains("static initializer failed")));
            }
        });

        T.Run("Test runner: duplicate and blank names fail across suites, in a run and in --list, so --list can never report a clean registration that a run would reject", () =>
        {
            foreach (var list in new[] { false, true })
            {
                var r = Quiet(list);
                r.RunSuite("One", () => r.Run("same", () => { }));
                r.RunSuite("Two", () => { r.Run("same", () => { }); r.Run("  ", () => { }); r.Run("x\u0001y", () => { }); r.Run("x?y", () => { }); });
                T.Eq(3, r.Failed, "duplicate across suites, blank name, and a name that is identical once XML-safe (list=" + list + ")");
                T.Eq(TestExit.Failed, r.Complete(Opts(list ? new[] { "--list" } : Array.Empty<string>())), "list=" + list);
                T.True(r.Records.Any(x => x.Detail is not null && x.Detail.Contains("Duplicate test name")));
            }
        });

        T.Run("Test runner: --list and a run register exactly the same tests in the same order, and --list runs none of them", () =>
        {
            var ran = 0;
            void Suites(TestRunner r)
            {
                r.RunSuite("One", () => { r.Run("a", () => ran++); r.Skip("b", "reason"); });
                r.RunSuite("Two", () => { r.Run("c", () => throw new Exception("x")); r.Run("d", () => T.SkipTest("later")); });
            }
            var listing = Quiet(true); Suites(listing);
            T.Eq(0, ran, "listing must not execute tests");
            var running = Quiet(); Suites(running);
            T.Eq(1, ran, "only the running pass executes");
            T.Eq(4, listing.Discovered, "listed");
            T.Eq(running.Discovered, listing.Discovered, "the same number is discovered");
            T.True(listing.Records.Select(x => (x.Suite, x.Name)).SequenceEqual(running.Records.Select(x => (x.Suite, x.Name))), "the same names, suites and order");
            T.True(listing.Records.All(x => x.Outcome == TestOutcome.Listed));
        });

        T.Run("Test runner: a failed assertion fails its test even when the exception is swallowed by the test, by code it calls, or on another thread", () =>
        {
            var r = Quiet();
            r.Run("swallowed in the test", () => { try { T.True(false, "first"); } catch (Exception) { } });
            r.Run("swallowed by code under test", () => Swallow(() => T.Eq(1, 2, "second")));
            r.Run("on another thread", () => { try { Task.Run(() => T.True(false, "third")).Wait(); } catch (AggregateException) { } });
            r.Run("thrown directly, never recorded", () => throw new AssertionException("direct"));
            r.Run("clean", () => { });
            T.Eq(4, r.Failed, "all three swallowed assertions and the directly thrown one are failures");
            T.Eq(1, r.Passed, "only the clean test passes");
            T.Eq(TestExit.Failed, r.ExitCode);
            T.True(r.Records.Where(x => x.Outcome == TestOutcome.Failed && x.Name != "thrown directly, never recorded").All(x => x.Detail!.Contains("caught inside the test")), "the report says why a swallowed assertion failed the test");
        });

        T.Run("Test runner: an assertion that fails after its test has finished is still a failure", () =>
        {
            var r = Quiet();
            using var gate = new ManualResetEventSlim();
            Thread? worker = null;
            r.Run("starts a thread", () =>
            {
                worker = new Thread(() => { gate.Wait(); try { T.True(false, "too late"); } catch (AssertionException) { } });
                worker.Start();
            });
            gate.Set();
            worker!.Join();
            T.Eq(1, r.Passed, "the test itself returned normally");
            T.Eq(1, r.Failed, "the late assertion is recorded");
            T.True(r.Records.Any(x => x.Name.Contains("after test 'starts a thread'")));
            T.Eq(TestExit.Failed, r.ExitCode);
        });

        T.Run("Test runner: a test skips itself with a reason (a skip, never a pass), and a failed assertion before the skip still fails it", () =>
        {
            var r = Quiet();
            r.Run("skips", () => T.SkipTest("no symlink rights"));
            r.Run("fails then skips", () => { try { T.True(false, "bad"); } catch (AssertionException) { } T.SkipTest("late"); });
            T.Eq(1, r.Skipped); T.Eq(1, r.Failed); T.Eq(0, r.Passed);
            T.Eq("no symlink rights", r.Records.Single(x => x.Name == "skips").Detail);
        });

        T.Run("Test runner: JUnit XML satisfies the JUnit schema rules and every record appears exactly once", () =>
        {
            var r = Mixed();
            var xml = r.ToJUnitText();
            var problems = SchemaErrors(xml);
            T.True(problems.Count == 0, string.Join(" | ", problems));
            var root = XDocument.Parse(xml).Root!;
            T.Eq(r.Discovered, root.Descendants("testcase").Count(), "one testcase per record");
            T.Eq(r.Discovered, root.Descendants("testsuite").Sum(s => (int)s.Attribute("tests")!), "suite totals add up");
            T.Eq(r.Failed, root.Descendants("failure").Count());
            T.Eq(r.Skipped, root.Descendants("skipped").Count());
            T.True(root.Descendants("failure").All(f => (string?)f.Attribute("type") is { Length: > 0 }), "every failure has a type");
            T.True(xml.StartsWith("<?xml", StringComparison.Ordinal), "the XML declaration is present");

            var noErrors = XDocument.Parse(xml);
            noErrors.Descendants("testsuite").First().Attribute("errors")!.Remove();
            T.True(SchemaErrors(noErrors.ToString()).Count > 0, "the schema check is not vacuous: a missing 'errors' attribute on a testsuite is caught");
            var rootSkipped = XDocument.Parse(xml);
            rootSkipped.Root!.SetAttributeValue("skipped", "1");
            T.True(SchemaErrors(rootSkipped.ToString()).Count > 0, "and so is an attribute the real schema does not allow ('skipped' on testsuites)");
        });

        T.Run("Test runner: JUnit, JSON and Markdown agree on every count and each names every failure and skip", () =>
        {
            var r = Mixed();
            T.Eq(7, r.Discovered); T.Eq(1, r.Passed); T.Eq(4, r.Failed); T.Eq(2, r.Skipped);
            T.Eq(r.Discovered, r.Passed + r.Failed + r.Skipped, "discovered is the sum");

            using var json = JsonDocument.Parse(r.ToJson());
            var j = json.RootElement;
            T.Eq(7, j.GetProperty("discovered").GetInt32()); T.Eq(1, j.GetProperty("passed").GetInt32());
            T.Eq(4, j.GetProperty("failed").GetInt32()); T.Eq(2, j.GetProperty("skipped").GetInt32());
            T.Eq("failed", j.GetProperty("status").GetString()); T.Eq(TestExit.Failed, j.GetProperty("exitCode").GetInt32());
            T.Eq(4, j.GetProperty("failures").GetArrayLength()); T.Eq(2, j.GetProperty("skippedTests").GetArrayLength());

            var junit = XDocument.Parse(r.ToJUnitText()).Root!;
            T.Eq("7", (string?)junit.Attribute("tests")); T.Eq("4", (string?)junit.Attribute("failures"));
            T.Eq(2, junit.Elements("testsuite").Sum(x => (int)x.Attribute("skipped")!), "skips are counted on the testsuites");

            var md = r.ToMarkdown();
            T.True(md.Contains("| 7 | 1 | 4 | 2 |"), "Markdown counts");
            T.Eq(4, md.Split('\n').Count(l => l.StartsWith("- FAILED: ", StringComparison.Ordinal)), "one Markdown line per failure");
            T.Eq(2, md.Split('\n').Count(l => l.StartsWith("- skipped: ", StringComparison.Ordinal)), "one Markdown line per skip");
            foreach (var failed in r.Records.Where(x => x.Outcome == TestOutcome.Failed))
            {
                T.True(json.RootElement.GetProperty("failures").EnumerateArray().Any(e => e.GetString()!.StartsWith(failed.Name + " -> ", StringComparison.Ordinal)), "JSON names: " + failed.Name);
                T.True(md.Contains(TestRunner.Md(failed.Name), StringComparison.Ordinal), "Markdown names: " + failed.Name);
                T.True(junit.Descendants("testcase").Any(tc => (string?)tc.Attribute("name") == failed.Name && tc.Element("failure") is not null), "JUnit names: " + failed.Name);
            }
            T.True(md.Contains("registered skip") && md.Contains("skips itself"));
        });

        T.Run("Test runner: names and messages with unpaired surrogates or control characters cannot make any result file unwritable", () =>
        {
            var r = Quiet();
            r.Run("lone \uD800 and \u0001 name", () => throw new Exception("message \uDC00 \u0002"));
            r.Skip("skip \uD800", "reason \uD800");
            var dir = T.TempDir();
            var code = r.Complete(Opts("--results", Path.Combine(dir, "j.xml"), "--summary-json", Path.Combine(dir, "s.json"), "--summary-md", Path.Combine(dir, "s.md")));
            T.Eq(TestExit.Failed, code, "the failing test decides the exit code, not the file writing");
            XDocument.Load(Path.Combine(dir, "j.xml"));
            JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "s.json"))).Dispose();
            T.True(File.ReadAllText(Path.Combine(dir, "s.md")).Contains("FAILED"));
        });

        T.Run("Test runner: Markdown and console output cannot be broken or spoofed by test names or messages", () =>
        {
            var console = new StringWriter();
            var r = new TestRunner(console) { CurrentSuite = "Sample" };
            r.Run("harmless\n::error::injected by a name", () => { });
            r.Run("fails | <b>named</b> `x`", () => throw new Exception("line one\n::set-output name=x::y\nline <img src=x> | three"));
            var lines = console.ToString().Replace("\r", "").Split('\n');
            T.True(!lines.Any(l => l.TrimStart().StartsWith("::", StringComparison.Ordinal)), "no console line can be a workflow command");
            T.True(lines.Count(l => l.StartsWith("FAIL  ", StringComparison.Ordinal)) == 1 && lines.Count(l => l.StartsWith("PASS  ", StringComparison.Ordinal)) == 1);

            var md = r.ToMarkdown();
            T.True(!md.Contains("<b>") && !md.Contains("<img"), "HTML is escaped");
            T.Eq(1, md.Split('\n').Count(l => l.StartsWith("- FAILED: ", StringComparison.Ordinal)), "a multi-line message stays on one bullet");
            T.True(md.Contains("\\|") && md.Contains("\\`"), "table and code characters are escaped");
            T.True(TestRunner.Md(new string('x', 5000)).Length < 400, "very long details are shortened");
        });

        T.Run("Test runner: result files are written where asked, and an unwritable path is reported, not ignored", () =>
        {
            var dir = T.TempDir();
            var r = new TestRunner(TextWriter.Null) { CurrentSuite = "Sample" };
            r.Run("a", () => { });
            T.Eq(TestExit.Passed, r.Complete(Opts("--results", Path.Combine(dir, "sub", "junit.xml"), "--summary-json", Path.Combine(dir, "s.json"), "--summary-md", Path.Combine(dir, "s.md"))));
            T.True(File.Exists(Path.Combine(dir, "sub", "junit.xml")) && File.Exists(Path.Combine(dir, "s.json")) && File.ReadAllText(Path.Combine(dir, "s.md")).Contains("PASSED"));

            // A file where a directory is needed cannot be created.
            var blocker = Path.Combine(dir, "blocker"); File.WriteAllText(blocker, "x");
            var r2 = new TestRunner(TextWriter.Null) { CurrentSuite = "Sample" };
            r2.Run("a", () => { });
            T.Eq(TestExit.ResultsNotWritten, r2.Complete(Opts("--summary-json", Path.Combine(blocker, "s.json"))), "an unwritable results file must not look like a pass");

            // A folder where a file is needed cannot be overwritten.
            var r3 = new TestRunner(TextWriter.Null) { CurrentSuite = "Sample" };
            r3.Run("a", () => { });
            T.Eq(TestExit.ResultsNotWritten, r3.Complete(Opts("--results", dir)), "a directory is not a results file");
            T.Eq(0, Directory.GetFiles(dir, "*.tmp-*", SearchOption.AllDirectories).Length, "no half-written temporary file is left behind");
        });

        T.Run("Test runner: one unwritable destination does not stop the other result files, and the exit code is still 3", () =>
        {
            var dir = T.TempDir();
            var blocker = Path.Combine(dir, "blocker"); File.WriteAllText(blocker, "x");
            var r = Quiet();
            r.Run("a", () => { });
            r.Run("b", () => throw new Exception("a real failure"));
            var code = r.Complete(Opts("--results", Path.Combine(blocker, "junit.xml"), "--summary-json", Path.Combine(dir, "s.json"), "--summary-md", Path.Combine(dir, "s.md")));
            T.Eq(TestExit.ResultsNotWritten, code);
            T.True(File.Exists(Path.Combine(dir, "s.json")) && File.Exists(Path.Combine(dir, "s.md")), "the summaries that could be written are written");
            T.True(File.ReadAllText(Path.Combine(dir, "s.md")).Contains("FAILED"), "and they carry the failure");
        });

        T.Run("Test runner: --list discovers without running anything and exits 0 only when something was found", () =>
        {
            var r = Quiet(true);
            var ran = false;
            r.Run("would run", () => ran = true);
            r.Skip("would skip", "reason");
            T.True(!ran, "listing must not execute tests");
            T.Eq(2, r.Discovered);
            T.Eq(TestExit.Passed, r.Complete(Opts("--list")));
            T.Eq(TestExit.NothingDiscovered, Quiet(true).Complete(Opts("--list")), "listing zero tests is not a success");
        });

        T.Run("Test runner: unknown or incomplete options are a usage error, so a typo cannot silently skip the results file", () =>
        {
            T.True(!RunOptions.TryParse(new[] { "--result", "x.xml" }, out _, out var e1) && e1.Contains("Unknown option"), e1);
            T.True(!RunOptions.TryParse(new[] { "--results" }, out _, out var e2) && e2.Contains("needs a value"), e2);
            T.True(!RunOptions.TryParse(new[] { "--results", "--list" }, out _, out var e3) && e3.Contains("needs a value"), e3);
            T.True(!RunOptions.TryParse(new[] { "--results", "" }, out _, out var e4) && e4.Contains("needs a value"), e4);
            T.True(!RunOptions.TryParse(new[] { "--max-skipped", "-1" }, out _, out var e5) && e5.Contains("whole number"), e5);
            T.True(!RunOptions.TryParse(new[] { "--max-skipped", "many" }, out _, out var e6) && e6.Contains("whole number"), e6);
            T.True(!RunOptions.TryParse(new[] { "--list", "--results", "x.xml" }, out _, out var e7) && e7.Contains("--list runs nothing"), e7);
            T.True(RunOptions.TryParse(Array.Empty<string>(), out _, out _));
            var ok = Opts("--max-skipped", "0", "--label", "Windows");
            T.True(ok.MaxSkipped == 0 && ok.Label == "Windows");
        });

        T.Run("Test runner: temporary folders are removed, read-only files do not block removal, and only a folder the runner made can be deleted", () =>
        {
            var r = Quiet();
            var dir = r.TempDir();
            T.True(TestRunner.IsOwnTempDir(dir, Path.GetTempPath()), "a folder TempDir() made is its own");
            var readOnly = Path.Combine(dir, "sub", "locked.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(readOnly)!);
            File.WriteAllText(readOnly, "x");
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            r.Run("a", () => { });
            r.Complete(Opts());
            T.True(!Directory.Exists(dir), "the folder and its read-only file are gone");
            T.Eq(0, r.LeftoverTempDirs);

            var temp = Path.GetTempPath();
            var hex = new string('a', 32);
            T.True(!TestRunner.IsOwnTempDir(temp, temp), "the temp root itself");
            T.True(!TestRunner.IsOwnTempDir(Path.Combine(temp, "lxtest-short"), temp), "a name that is not lxtest-<32 hex>");
            T.True(!TestRunner.IsOwnTempDir(Path.Combine(temp, "other-" + hex), temp), "another prefix");
            T.True(!TestRunner.IsOwnTempDir(Path.Combine(temp, "lxtest-" + hex, "child"), temp), "a child of a runner folder");
            T.True(!TestRunner.IsOwnTempDir(Path.Combine(T.RepoRoot(), "lxtest-" + hex), temp), "a right-looking name in the wrong place");
            T.True(!TestRunner.IsOwnTempDir(T.RepoRoot(), temp), "the repository");
            T.True(!TestRunner.IsOwnTempDir(Path.GetPathRoot(temp)!, temp), "a drive or file-system root");
        });

        T.Run("Test runner: cleanup removes a link inside its temporary folder without following it (skipped where links cannot be created)", () =>
        {
            var outside = T.TempDir();
            var precious = Path.Combine(outside, "precious.txt");
            File.WriteAllText(precious, "keep");
            var r = Quiet();
            var dir = r.TempDir();
            try { Directory.CreateSymbolicLink(Path.Combine(dir, "link"), outside); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                T.SkipTest("symbolic links cannot be created here (" + ex.GetType().Name + ")");
            }
            r.Run("a", () => { });
            r.Complete(Opts());
            T.True(!Directory.Exists(dir), "the runner's folder, including the link, is removed");
            T.True(File.Exists(precious), "the link's target and its contents are untouched");
        });

        T.Run("Registration: every suite class and every part of a suite is registered, and nothing is registered twice", () =>
        {
            var dir = Path.Combine(T.RepoRoot(), "tests", "LinuXperience.Tests");
            var registered = SuiteRegistry.All.Select(s => s.RunAll.Method.DeclaringType!).ToList();
            T.True(SuiteRegistry.All.Select(s => s.Name).Distinct(StringComparer.Ordinal).Count() == SuiteRegistry.All.Count && SuiteRegistry.All.All(s => !string.IsNullOrWhiteSpace(s.Name)), "suite names are unique");
            T.True(registered.Distinct().Count() == registered.Count, "a suite class is listed twice");

            var withRunAll = typeof(SuiteRegistry).Assembly.GetTypes()
                .Where(t => t.IsPublic && t.IsAbstract && t.IsSealed && t.GetMethod("RunAll", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes) is not null).ToList();
            var unlisted = withRunAll.Except(registered).Select(t => t.Name).ToList();
            T.True(unlisted.Count == 0, "suites with RunAll() that SuiteRegistry does not list: " + string.Join(", ", unlisted));

            var registeredNames = registered.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
            var calls = new Regex(@"\bT\.(Run|Skip)\(", RegexOptions.CultureInvariant);
            var orphanClasses = new List<string>();
            var orphanParts = new List<string>();
            foreach (var file in Directory.EnumerateFiles(dir, "*.cs").Where(f => Path.GetFileName(f) != "Harness.cs"))
            {
                var text = File.ReadAllText(file);
                if (!calls.IsMatch(text)) continue;
                foreach (Match c in Regex.Matches(text, @"static class (\w+)"))
                    if (!registeredNames.Contains(c.Groups[1].Value) && calls.IsMatch(text)) orphanClasses.Add(Path.GetFileName(file) + ": " + c.Groups[1].Value);

                // A private part of a suite (a method that registers tests) must be called from somewhere in its file.
                var headers = Regex.Matches(text, @"(?m)^    (?:public|private|internal) static [^\r\n]*\(").Cast<Match>().ToList();
                for (var i = 0; i < headers.Count; i++)
                {
                    var region = text[headers[i].Index..(i + 1 < headers.Count ? headers[i + 1].Index : text.Length)];
                    var m = Regex.Match(region, @"^    private static void (\w+)\(\)");
                    if (!m.Success || !calls.IsMatch(region)) continue;
                    if (!Regex.IsMatch(text, @"\b" + m.Groups[1].Value + @"\(\)\s*;")) orphanParts.Add(Path.GetFileName(file) + ": " + m.Groups[1].Value);
                }
            }
            T.True(orphanClasses.Count == 0, "classes with tests that are not registered: " + string.Join(", ", orphanClasses));
            T.True(orphanParts.Count == 0, "private suite parts that are never called: " + string.Join(", ", orphanParts));
        });

        T.Run("Registration: test names are unique across all suites, no suite is empty, and the discovered count equals the number of T.Run and T.Skip call sites", () =>
        {
            var listing = Quiet(true);
            using (T.Use(listing)) SuiteRegistry.RunAll(listing);
            var errors = listing.Records.Where(r => r.Outcome == TestOutcome.Failed).Select(r => r.Name + " -> " + r.Detail).ToList();
            T.True(errors.Count == 0, "registration errors: " + string.Join(" | ", errors));
            T.True(listing.Discovered > 0, "tests were discovered");
            foreach (var (name, _) in SuiteRegistry.All) T.True(listing.Records.Any(r => r.Suite == name), "suite '" + name + "' registered no test");

            var dir = Path.Combine(T.RepoRoot(), "tests", "LinuXperience.Tests");
            var sites = Directory.EnumerateFiles(dir, "*.cs").Where(f => Path.GetFileName(f) != "Harness.cs")
                .Sum(f => Regex.Matches(File.ReadAllText(f), @"\bT\.(Run|Skip)\(\s*""").Count);
            T.Eq(sites, listing.Discovered, "every T.Run/T.Skip call site is discovered exactly once (a loop, a condition or an unregistered suite would break this)");
        });
    }
}
