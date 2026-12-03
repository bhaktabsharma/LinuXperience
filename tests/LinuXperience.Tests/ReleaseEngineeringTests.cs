using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using LinuXperience.Core.Build;

namespace LinuXperience.Tests;

/// <summary>
/// Guards for the release engineering: signing, labelling, CI and documentation. They read the repository's own files, so the rules in
/// documentation/SIGNING.md and SMART_APP_CONTROL.md cannot silently rot: no keys or secrets committed, no change to any Windows security
/// control, every action pinned, no password on a command line, unsigned builds labelled, no promise the project cannot keep.
/// </summary>
public static class ReleaseEngineeringTests
{
    private static string Root => T.RepoRoot();
    private static string Read(params string[] relative) => File.ReadAllText(Path.Combine(new[] { Root }.Concat(relative).ToArray()));

    private static readonly string[] SkippedFolders = { ".git", "bin", "obj", "artifacts", ".vs", "node_modules" };

    private static IEnumerable<string> RepoFiles()
    {
        var stack = new Stack<string>();
        stack.Push(Root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            foreach (var sub in Directory.EnumerateDirectories(dir))
                if (!SkippedFolders.Contains(Path.GetFileName(sub), StringComparer.OrdinalIgnoreCase)) stack.Push(sub);
            foreach (var f in Directory.EnumerateFiles(dir)) yield return f;
        }
    }

    private static IEnumerable<string> Scripts() =>
        Directory.EnumerateFiles(Path.Combine(Root, "scripts"), "*.ps1", SearchOption.AllDirectories);

    private static IEnumerable<string> Workflows() =>
        Directory.EnumerateFiles(Path.Combine(Root, ".github", "workflows"), "*.yml");

    private static string Rel(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    public static void RunAll()
    {
        BuildInfoTests();
        SecretsAndKeys();
        SecurityControls();
        WorkflowRules();
        ScriptRules();
        InstallerRules();
        DocumentationRules();
        PowerShellSelfTest();
    }

    // ---------------------------------------------------------------- build channel

    private static void BuildInfoTests()
    {
        T.Run("Build info: only an exact \"release\" channel is a release; anything else counts as development", () =>
        {
            T.Eq(BuildInfo.ReleaseChannel, BuildInfo.ParseChannel("release"));
            T.Eq(BuildInfo.ReleaseChannel, BuildInfo.ParseChannel("  Release "));
            foreach (var raw in new string?[] { null, "", "dev", "releases", "release candidate", "true", "signed" })
                T.Eq(BuildInfo.DevelopmentChannel, BuildInfo.ParseChannel(raw), "value: " + (raw ?? "<null>"));
        });

        T.Run("Build info: the build stamps its channel into the assembly and the app can report it in one line", () =>
        {
            var attribute = typeof(BuildInfo).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .SingleOrDefault(a => a.Key == BuildInfo.ChannelMetadataKey);
            T.True(attribute is not null, "Directory.Build.props must stamp LinuXperience.BuildChannel into every assembly");
            T.Eq(BuildInfo.Channel, BuildInfo.ParseChannel(attribute!.Value));
            T.True(BuildInfo.Channel is BuildInfo.DevelopmentChannel or BuildInfo.ReleaseChannel);
            var line = BuildInfo.Describe();
            T.True(line.StartsWith("LinuXperience ", StringComparison.Ordinal) && line.Contains(BuildInfo.Version, StringComparison.Ordinal), line);
            if (!BuildInfo.IsReleaseChannel) T.True(line.Contains("not a signed release", StringComparison.Ordinal), "a development build must say so: " + line);
            T.Eq(0, line.Count(c => c == '\n'), "one line for the log");
        });
    }

    // ---------------------------------------------------------------- secrets and keys

    private static void SecretsAndKeys()
    {
        T.Run("Signing guard: no private key, key container or certificate secret is part of the repository", () =>
        {
            var forbiddenExtensions = new[] { ".pfx", ".p12", ".pvk", ".snk", ".jks", ".keystore", ".key" };
            var textExtensions = new[] { ".md", ".yml", ".yaml", ".json", ".ps1", ".cs", ".csproj", ".props", ".iss", ".txt", ".xaml", ".py", ".config", ".editorconfig", ".sln" };
            // The marker is assembled from pieces so that this file does not contain it.
            var privateKey = new Regex("-----BEGIN " + "(?:RSA |EC |DSA |OPENSSH |ENCRYPTED )?PRIVATE KEY" + "-----");
            var base64Pfx = new Regex(@"^\s*MII[A-Za-z0-9+/=]{200,}\s*$", RegexOptions.Multiline);
            var literalSecret = new Regex(@"LX_SIGN_(?:PASSWORD|PFX_BASE64)\s*[:=]\s*['""]?[A-Za-z0-9+/=]{8,}");
            var offenders = new List<string>();
            foreach (var f in RepoFiles())
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (forbiddenExtensions.Contains(ext)) offenders.Add(Rel(f) + " (key or certificate container)");
                if (!textExtensions.Contains(ext) || new FileInfo(f).Length > 1_000_000) continue;
                var text = File.ReadAllText(f);
                if (privateKey.IsMatch(text)) offenders.Add(Rel(f) + " (private key block)");
                if (base64Pfx.IsMatch(text)) offenders.Add(Rel(f) + " (base64 certificate bundle)");
                if (literalSecret.IsMatch(text)) offenders.Add(Rel(f) + " (a literal signing secret)");
            }
            T.True(offenders.Count == 0, string.Join("; ", offenders));
        });

        T.Run("Signing guard: .gitignore keeps key and certificate containers out of the repository", () =>
        {
            var ignore = Read(".gitignore");
            foreach (var pattern in new[] { "*.pfx", "*.p12", "*.pvk", "*.snk", "*.key" })
                T.True(ignore.Split('\n').Select(l => l.Trim()).Contains(pattern), ".gitignore must list " + pattern);
        });
    }

    // ---------------------------------------------------------------- Windows security controls

    private static void SecurityControls()
    {
        T.Run("Security guard: no script, workflow or installer changes or bypasses a Windows security control", () =>
        {
            // Each entry is a way of weakening, excluding from or getting around Defender, Smart App Control, WDAC / Code Integrity, AppLocker,
            // the machine's trust stores or the execution policy. None may appear in anything this repository runs.
            var forbidden = new[]
            {
                "Set-MpPreference", "Add-MpPreference", "Remove-MpPreference", "ExclusionPath", "ExclusionProcess", "ExclusionExtension",
                "DisableRealtimeMonitoring", "DisableAntiSpyware", "VerifiedAndReputablePolicyState", "CiPolicies", "CiTool", "ConvertFrom-CIPolicy",
                "SiPolicy", "Set-AppLockerPolicy", "New-AppLockerPolicy", "Set-ExecutionPolicy", "Unblock-File", "bcdedit", "Set-ProcessMitigation",
                "New-SelfSignedCertificate", "-addstore", "Cert:\\LocalMachine", "Cert:\\CurrentUser\\Root", "StoreName]::Root", "TrustedPublisher",
                "HKLM:", "HKEY_LOCAL_MACHINE", "Zone.Identifier", "pull_request_target"
            };
            var files = Scripts().Concat(Workflows()).Concat(Directory.EnumerateFiles(Path.Combine(Root, "installer"), "*.iss")).ToList();
            T.True(files.Count >= 10, "expected to scan the scripts, workflows and installer; found " + files.Count);
            var offenders = new List<string>();
            foreach (var f in files)
            {
                var text = File.ReadAllText(f);
                foreach (var bad in forbidden)
                    if (text.Contains(bad, StringComparison.OrdinalIgnoreCase) && !(bad == "HKLM:" && f.EndsWith(".iss", StringComparison.Ordinal)))
                        offenders.Add(Rel(f) + ": " + bad);
            }
            T.True(offenders.Count == 0, string.Join("; ", offenders));
        });

        T.Run("Security guard: binaries keep their names and places (nothing is renamed, moved or disguised to get past application control)", () =>
        {
            var build = Read("scripts", "build.ps1");
            // The only renaming the build does is the visible -UNSIGNED label on the ARCHIVES and SETUP files; executables and libraries keep their names.
            // Word boundaries matter: "Remove-Item" contains "move-Item".
            foreach (var bad in new[] { @"\bRename-Item\b", @"\bMove-Item\b", @"(?m)^\s*ren\s", @"\bmklink\b", "SymbolicLink", "Junction" })
                T.True(!Regex.IsMatch(build, bad, RegexOptions.IgnoreCase), "build.ps1 must not use: " + bad);
            foreach (var f in Scripts())
                T.True(!Regex.IsMatch(File.ReadAllText(f), @"\b(Rename-Item|Move-Item)\b[^\r\n]*\.(exe|dll)", RegexOptions.IgnoreCase), Rel(f) + " must not rename or move executables or libraries");
        });

        T.Run("Security guard: Windows P/Invoke assembly restricts DLL search paths to System32", () =>
        {
            var platformDir = Path.Combine(Root, "src", "LinuXperience.Platform.Windows");
            var hasAssemblyAttr = Directory.EnumerateFiles(platformDir, "*.cs", SearchOption.AllDirectories)
                .Any(f => File.ReadAllText(f).Contains("assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)", StringComparison.Ordinal));
            T.True(hasAssemblyAttr, "LinuXperience.Platform.Windows must set [assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]");
        });
    }

    // ---------------------------------------------------------------- workflows

    private static void WorkflowRules()
    {
        T.Run("Workflows: every third-party action is pinned to a full commit SHA", () =>
        {
            var uses = new Regex(@"^\s*-?\s*uses:\s*(?<action>[^\s@]+)@(?<ref>[^\s#]+)", RegexOptions.Multiline);
            var sha = new Regex("^[0-9a-f]{40}$");
            var offenders = new List<string>();
            var count = 0;
            foreach (var f in Workflows())
                foreach (Match m in uses.Matches(File.ReadAllText(f)))
                {
                    if (m.Groups["action"].Value.StartsWith("./", StringComparison.Ordinal)) continue;
                    count++;
                    if (!sha.IsMatch(m.Groups["ref"].Value)) offenders.Add(Rel(f) + ": " + m.Groups["action"].Value + "@" + m.Groups["ref"].Value);
                }
            T.True(count >= 10, "expected to find the pinned actions; found " + count);
            T.True(offenders.Count == 0, string.Join("; ", offenders));
        });

        T.Run("Workflows: only the optional signed-release workflow can reach a signing secret, and it needs an approved environment", () =>
        {
            foreach (var f in Workflows())
            {
                var name = Path.GetFileName(f);
                var text = File.ReadAllText(f);
                if (name == "release-signed.yml") continue;
                T.True(!Regex.IsMatch(text, @"\bsecrets\."), name + " must not reference secrets.*");
                T.True(!text.Contains("LX_SIGN_", StringComparison.Ordinal), name + " must not use the signing variables");
            }
            var signed = Read(".github", "workflows", "release-signed.yml");
            T.True(signed.Contains("environment: release-signing", StringComparison.Ordinal), "secrets belong to a protected environment");
            T.True(!Regex.IsMatch(signed, @"^\s*pull_request\b", RegexOptions.Multiline), "a pull request must never be able to sign anything");
            T.True(Regex.IsMatch(signed, @"secrets\.LX_SIGN_PFX_BASE64") && Regex.IsMatch(signed, @"secrets\.LX_SIGN_PASSWORD"));
            T.True(signed.Contains("persist-credentials: false", StringComparison.Ordinal));
        });

        T.Run("Workflows: no step prints a signing secret", () =>
        {
            var printing = new Regex(@"(?i)(echo|Write-Host|Write-Output|Write-Verbose|Out-File|Add-Content|Set-Content)[^\r\n]*(secrets\.LX_SIGN|env:LX_SIGN_PASSWORD|env:LX_SIGN_PFX_BASE64|\$LX_SIGN_PASSWORD|\$LX_SIGN_PFX)");
            var offenders = Scripts().Concat(Workflows()).Where(f => printing.IsMatch(File.ReadAllText(f))).Select(Rel).ToList();
            T.True(offenders.Count == 0, string.Join(", ", offenders));
        });

        T.Run("Workflows: unsigned and signed releases are mutually exclusive and labelled differently", () =>
        {
            var unsigned = Read(".github", "workflows", "release.yml");
            var signed = Read(".github", "workflows", "release-signed.yml");
            T.True(unsigned.Contains("vars.LX_SIGNING_ENABLED != 'true'", StringComparison.Ordinal), "the unsigned path runs only while signing is off");
            T.True(signed.Contains("vars.LX_SIGNING_ENABLED == 'true'", StringComparison.Ordinal), "the signed path runs only when signing is on (or on a manual run)");
            T.True(unsigned.Contains("prerelease: true", StringComparison.Ordinal) && unsigned.Contains("UNSIGNED", StringComparison.Ordinal), "an unsigned release is a pre-release that says UNSIGNED");
            T.True(!signed.Contains("prerelease: true", StringComparison.Ordinal));
            T.True(!Regex.IsMatch(unsigned, @"build\.ps1[^\r\n]*\s-Release\b"), "the unsigned path never builds a 'release' channel build");
            T.True(Regex.IsMatch(signed, @"build\.ps1[^\r\n]*-Release"), "the signed path builds with -Release (which signs and verifies, or fails)");
            T.True(signed.Contains("-ExpectSigned", StringComparison.Ordinal) && signed.Contains("verify-signatures.ps1", StringComparison.Ordinal));
            T.True(signed.Contains("An UNSIGNED file is present in a signed release", StringComparison.Ordinal), "a signed release must refuse any UNSIGNED file");
            T.True(Read(".github", "workflows", "ci.yml").Contains("UNSIGNED", StringComparison.Ordinal), "CI output is labelled UNSIGNED");
        });

        T.Run("Workflows: CI reports real test counts and keeps the results", () =>
        {
            var ci = Read(".github", "workflows", "ci.yml");
            T.True(ci.Contains("--summary-json", StringComparison.Ordinal) && ci.Contains("--results", StringComparison.Ordinal));
            T.True(Regex.IsMatch(ci, @"exit code \$(testExit|LASTEXITCODE)"), "a failed or incomplete run fails the step");
            T.True(Regex.Matches(ci, "name: test-results-").Count == 2, "both the Windows and the Linux job keep their results");
        });

        T.Run("Workflows: CI runs the runner on Windows and Linux, lists tests first, allows no unexplained skip, verifies the result files and cannot go green on a bad run", () =>
        {
            var ci = Read(".github", "workflows", "ci.yml");
            T.True(ci.Contains("runs-on: windows-latest", StringComparison.Ordinal) && ci.Contains("runs-on: ubuntu-latest", StringComparison.Ordinal), "a Windows and a Linux job");
            T.Eq(2, Regex.Matches(ci, @"tests/LinuXperience\.Tests -c Release --no-build -- --list").Count, "both jobs list the tests before running them");
            T.True(ci.Contains("--label Windows --max-skipped 0", StringComparison.Ordinal), "Windows must run every test: no skip is accepted there");
            T.True(Regex.IsMatch(ci, @"--label Linux --max-skipped 1\b"), "Linux accepts exactly the one skip that cannot run there (Windows PowerShell 5.1)");
            T.Eq(2, Regex.Matches(ci, @"verify-test-results\.ps1 -ResultsDir artifacts/test-results -MaxSkipped [01] -RequireList").Count, "both jobs cross-check summary, JUnit and --list");
            T.Eq(2, Regex.Matches(ci, @"--summary-md ").Count, "both jobs publish a Markdown summary to the run page");
            T.Eq(2, Regex.Matches(ci, @"--results artifacts/test-results/junit\.xml").Count, "both jobs write a JUnit file");
            T.Eq(2, Regex.Matches(ci, @"timeout-minutes: \d+").Count, "a hung job cannot hold a runner for the 6-hour default");
            T.Eq(2, Regex.Matches(ci, @"if-no-files-found: error").Count - Regex.Matches(ci, @"name: LinuXperience-win-x64-UNSIGNED-development-build\s+path: [^\r\n]+\s+if-no-files-found: error").Count, "a missing results folder is an error, not a warning");
            T.True(!ci.Contains("continue-on-error", StringComparison.Ordinal), "no step may ignore its own failure");
            T.True(!Regex.IsMatch(ci, @"\|\|\s*(true|exit 0|\$true)", RegexOptions.IgnoreCase), "no '|| true' swallows a failing command");
            T.True(!Regex.IsMatch(ci, @"(?m)^\s+if:\s*\$?\{?\{?\s*(false|0)\b"), "no step is disabled");
        });

        T.Run("Workflows: the signed-release workflow can only be started by a release tag or by hand, and no workflow uses a trigger that runs untrusted code with secrets", () =>
        {
            var signedEvents = TriggerEvents(Read(".github", "workflows", "release-signed.yml"));
            T.True(signedEvents.SetEquals(new[] { "push", "workflow_dispatch" }), "release-signed.yml triggers: " + string.Join(", ", signedEvents));
            T.True(Regex.IsMatch(Read(".github", "workflows", "release-signed.yml"), @"(?m)^  push:\r?\n    tags: \['v\*'\]"), "a push triggers it only for v* tags, never for a branch");
            foreach (var f in Workflows())
            {
                var events = TriggerEvents(File.ReadAllText(f));
                T.True(events.Count > 0, Rel(f) + ": no trigger was found, so this rule would be vacuous");
                foreach (var dangerous in new[] { "pull_request_target", "workflow_run", "issue_comment", "pull_request_review", "pull_request_review_comment", "repository_dispatch" })
                    T.True(!events.Contains(dangerous), Rel(f) + " must not use the '" + dangerous + "' trigger (it runs with the base repository's secrets and token)");
            }
            var ci = Read(".github", "workflows", "ci.yml");
            T.True(TriggerEvents(ci).SetEquals(new[] { "push", "pull_request" }), "ci.yml runs for pushes and pull requests only");
            T.True(Regex.IsMatch(ci, @"(?m)^permissions:\r?\n  contents: read\r?\n"), "ci.yml's token is read-only");
            T.True(!ci.Contains(": write", StringComparison.Ordinal) && !Regex.IsMatch(ci, @"(?m)^\s+environment:"), "ci.yml never writes and never enters an environment (where secrets live)");
        });
    }

    /// <summary>The event names under a workflow's top-level <c>on:</c> key (the keys at two-space indent), or the names in an inline <c>on: [a, b]</c> / <c>on: a</c>.</summary>
    private static HashSet<string> TriggerEvents(string workflow)
    {
        var events = new HashSet<string>(StringComparer.Ordinal);
        var inOn = false;
        foreach (var line in workflow.Replace("\r", "").Split('\n'))
        {
            if (Regex.IsMatch(line, @"^on:\s*(#.*)?$")) { inOn = true; continue; }
            if (line.StartsWith("on:", StringComparison.Ordinal))
            {
                foreach (Match m in Regex.Matches(line[3..], @"[a-z_]+")) events.Add(m.Value);
                return events;
            }
            if (!inOn) continue;
            if (line.Length > 0 && !char.IsWhiteSpace(line[0]) && line[0] != '#') break;   // the next top-level key ends the block
            var key = Regex.Match(line, @"^  ([a-z_]+):");
            if (key.Success) events.Add(key.Groups[1].Value);
        }
        return events;
    }

    // ---------------------------------------------------------------- scripts

    private static void ScriptRules()
    {
        T.Run("Build script: runs the real test runner, judges its result file, and never reports success without one", () =>
        {
            var build = Read("scripts", "build.ps1");
            foreach (var needed in new[] { "tests/LinuXperience.Tests", "--summary-json", "Resolve-LxTestOutcome", "Tests did not pass", "TESTS WERE NOT RUN", "-SkipTests" })
                T.True(build.Contains(needed, StringComparison.Ordinal), "build.ps1 must contain: " + needed);
            T.True(build.Contains("-Release cannot be combined with -SkipTests", StringComparison.Ordinal), "a release is never made from untested code");
            var lib = Read("scripts", "lib", "signing.ps1");
            T.True(lib.Contains("0x800711C7", StringComparison.Ordinal) && lib.Contains("TESTS WERE NOT RUN", StringComparison.Ordinal), "an application-control block is reported as NOT RUN");
        });

        T.Run("Scripts are plain ASCII (Windows PowerShell 5.1 reads a script without a byte-order mark as ANSI, which corrupts other characters)", () =>
        {
            var offenders = Scripts().Concat(Directory.EnumerateFiles(Path.Combine(Root, "installer"), "*.iss")).Concat(Workflows())
                .Where(f => File.ReadAllBytes(f).Any(b => b > 0x7F)).Select(Rel).ToList();
            T.True(offenders.Count == 0, "non-ASCII characters in: " + string.Join(", ", offenders));
        });

        T.Run("Signing scripts: the password is never on a command line, and the key is never written to disk", () =>
        {
            var offenders = new List<string>();
            foreach (var f in Scripts())
            {
                var text = File.ReadAllText(f);
                // signtool switches that carry a password, a .pfx path, a CSP or a key container.
                if (Regex.IsMatch(text, @"(?i)\bsign\b[^\r\n]*\s/(p|f|csp|kc)\s")) offenders.Add(Rel(f) + ": signtool password/pfx switch");
                if (Regex.IsMatch(text, @"(?i)(WriteAllBytes|Import-PfxCertificate|Set-Content[^\r\n]*-Encoding\s+Byte)")) offenders.Add(Rel(f) + ": writes or reads a pfx file");
            }
            T.True(offenders.Count == 0, string.Join("; ", offenders));
            var lib = Read("scripts", "lib", "signing.ps1");
            T.True(lib.Contains("/sha1", StringComparison.Ordinal) && lib.Contains("PersistKeySet", StringComparison.Ordinal), "signing selects the certificate by thumbprint from the user's store");
            T.True(!lib.Contains("Exportable", StringComparison.Ordinal), "the imported key must not be exportable");
        });

        T.Run("Signing scripts: only RSA code-signing certificates are accepted (Smart App Control does not support ECC signatures)", () =>
        {
            var lib = Read("scripts", "lib", "signing.ps1");
            foreach (var needed in new[] { "1.3.6.1.5.5.7.3.3", "GetRSAPublicKey", "ECC", "2048", "HasPrivateKey" })
                T.True(lib.Contains(needed, StringComparison.Ordinal), "signing.ps1 must check: " + needed);
        });

        T.Run("Signing scripts: every LinuXperience executable AND library is signed, not just the .exe files", () =>
        {
            var lib = Read("scripts", "lib", "signing.ps1");
            T.True(lib.Contains("LinuXperience*.dll", StringComparison.Ordinal) && lib.Contains("LinuXperience*.exe", StringComparison.Ordinal) && lib.Contains("unins", StringComparison.Ordinal));
            T.True(Read("scripts", "build.ps1").Contains("-FirstPartyOnly", StringComparison.Ordinal));
        });

        T.Run("Release checks: cover integrity, startup, upgrade, uninstall, restore and file preservation, run only on disposable machines, and report skips as skips", () =>
        {
            var text = Read("scripts", "release-checks.ps1");
            foreach (var needed in new[] { "SHA256SUMS", "--stop-instance", "--restore", "/PURGEDATA", "Upgrade", "Uninstall (keep data)", "SKIPPED", "-AcknowledgeDisposableMachine", "GITHUB_ACTIONS", "unins000.exe", "Get-RegistrySnapshot" })
                T.True(text.Contains(needed, StringComparison.Ordinal), "release-checks.ps1 must contain: " + needed);
            T.True(text.Contains("already exists", StringComparison.Ordinal), "it refuses to run over real user data");
        });
    }

    // ---------------------------------------------------------------- installer

    private static void InstallerRules()
    {
        T.Run("Installer script: signing is conditional, signs the uninstaller too, and an unsigned installer is labelled in its file name", () =>
        {
            var lines = Read("installer", "LinuXperience.iss").Replace("\r", "").Split('\n');
            var stack = new Stack<(string Name, bool InElse)>();
            var signToolInSign = false; var signedUninstallerInSign = false; var unsignedDefinedInElse = false;
            foreach (var raw in lines)
            {
                var line = raw.Trim();
                if (line.StartsWith("#ifdef ", StringComparison.Ordinal) || line.StartsWith("#ifndef ", StringComparison.Ordinal))
                    stack.Push((line.Split(' ')[1], false));
                else if (line == "#else" && stack.Count > 0) { var top = stack.Pop(); stack.Push((top.Name, true)); }
                else if (line == "#endif" && stack.Count > 0) stack.Pop();
                var inSign = stack.Any(s => s.Name == "Sign" && !s.InElse);
                var inSignElse = stack.Any(s => s.Name == "Sign" && s.InElse);
                if (line.StartsWith("SignTool=lxsign", StringComparison.Ordinal)) { T.True(inSign, "SignTool must sit inside #ifdef Sign"); signToolInSign = true; }
                if (line.StartsWith("SignedUninstaller=yes", StringComparison.Ordinal)) { T.True(inSign, "SignedUninstaller must sit inside #ifdef Sign"); signedUninstallerInSign = true; }
                if (line.StartsWith("#define SignFlavor \"-UNSIGNED\"", StringComparison.Ordinal)) { T.True(inSignElse, "-UNSIGNED belongs to the unsigned branch"); unsignedDefinedInElse = true; }
            }
            T.True(signToolInSign && signedUninstallerInSign && unsignedDefinedInElse, "the installer must sign setup AND uninstaller when /DSign is given, and label itself -UNSIGNED otherwise");
            T.True(Read("installer", "LinuXperience.iss").Contains("OutputBaseFilename=LinuXperience-v{#AppVersion}-Setup{#Flavor}{#SignFlavor}", StringComparison.Ordinal));
        });

        T.Run("Build script: the installer is compiled with the sign tool only when signatures were verified, and carries no password", () =>
        {
            var build = Read("scripts", "build.ps1");
            T.True(build.Contains("/DSign", StringComparison.Ordinal) && build.Contains("/Slxsign=", StringComparison.Ordinal) && build.Contains("$publishSigned", StringComparison.Ordinal));
            T.True(build.Contains("'$q'", StringComparison.Ordinal) && build.Contains("$f'", StringComparison.Ordinal), "Inno's quote and file placeholders ($q, $f) are used instead of hand-escaped quotes");
            T.True(build.Contains("-UNSIGNED", StringComparison.Ordinal), "unsigned archives are labelled");
        });
    }

    // ---------------------------------------------------------------- documentation

    private static void DocumentationRules()
    {
        T.Run("Documentation: signing, Smart App Control, testing, release checklist and the upgrade report exist and are linked from the README", () =>
        {
            var readme = Read("README.md");
            foreach (var doc in new[] { "SIGNING.md", "SMART_APP_CONTROL.md", "TESTING.md", "RELEASE_CHECKLIST.md", "UPGRADE_REPORT_V080_SIGNING.md" })
            {
                T.True(File.Exists(Path.Combine(Root, "documentation", doc)), "documentation/" + doc + " must exist");
                T.True(readme.Contains("documentation/" + doc, StringComparison.Ordinal), "README must link documentation/" + doc);
            }
        });

        T.Run("Documentation: Smart App Control limits are stated, signing is never promised to be enough, and no document tells anyone to get around the control", () =>
        {
            var sac = Read("documentation", "SMART_APP_CONTROL.md");
            foreach (var needed in new[] { "not a guarantee", "unsigned", "0x800711C7", "RSA", "Trusted Root Program", "reputation" })
                T.True(sac.Contains(needed, StringComparison.OrdinalIgnoreCase), "SMART_APP_CONTROL.md must mention: " + needed);
            var promises = new Regex(@"(?i)(guarantees? (that )?(it )?(will|is)[^.\n]{0,40}smart app control|(is|are|will be) (fully )?(trusted|compatible|accepted) (by|with) smart app control|always (runs|works) (on|with) smart app control)");
            var evasion = new Regex(@"(?i)\b(disable|turn off|switch off|bypass|circumvent|evade|get around)\b[^.\n]{0,25}\b(smart app control|wdac|code integrity|applocker|defender)\b");
            var offenders = new List<string>();
            var docs = Directory.EnumerateFiles(Path.Combine(Root, "documentation"), "*.md").Append(Path.Combine(Root, "README.md")).Append(Path.Combine(Root, "SECURITY.md"));
            foreach (var f in docs)
            {
                var text = File.ReadAllText(f);
                if (promises.IsMatch(text)) offenders.Add(Rel(f) + ": promises acceptance");
                if (evasion.IsMatch(text)) offenders.Add(Rel(f) + ": mentions disabling or getting around a security control");
            }
            T.True(offenders.Count == 0, string.Join("; ", offenders));
        });

        T.Run("Documentation: the test project is still dependency-free, as TESTING.md says", () =>
        {
            var csproj = Read("tests", "LinuXperience.Tests", "LinuXperience.Tests.csproj");
            T.True(!csproj.Contains("PackageReference", StringComparison.Ordinal), "the test project has no NuGet dependencies");
            T.True(Read("documentation", "TESTING.md").Contains("dependency-free", StringComparison.OrdinalIgnoreCase));
        });
    }

    // ---------------------------------------------------------------- PowerShell scripts

    private static string? FindOnPath(string name)
    {
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), file);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* a malformed PATH entry */ }
        }
        return null;
    }

    private static void PowerShellSelfTest()
    {
        // Both hosts are ALWAYS registered, under names that never change, so --list is identical on every machine. A host that is not
        // there makes its test SKIPPED with the reason, never silently absent. The Windows CI job runs with --max-skipped 0, so a missing
        // host cannot go unnoticed there.
        T.Run("Release scripts: the PowerShell self-test passes under PowerShell 7 (pwsh)", () =>
            RunSelfTest(FindOnPath("pwsh"), "pwsh was not found on PATH"));
        T.Run("Release scripts: the PowerShell self-test passes under Windows PowerShell 5.1", () =>
            RunSelfTest(OperatingSystem.IsWindows() ? FindOnPath("powershell") : null,
                OperatingSystem.IsWindows() ? "powershell.exe was not found on PATH" : "Windows PowerShell 5.1 exists only on Windows"));
    }

    private static void RunSelfTest(string? host, string missingReason)
    {
        if (host is null) T.SkipTest(missingReason + "; the release scripts were NOT checked under this host on this machine");
        var psi = new ProcessStartInfo(host) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-NonInteractive");
        if (OperatingSystem.IsWindows()) { psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass"); }   // this child process only; no setting is changed
        psi.ArgumentList.Add("-File");
        psi.ArgumentList.Add(Path.Combine(Root, "scripts", "selftest.ps1"));
        using var p = Process.Start(psi) ?? throw new Exception("could not start " + host);
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(180_000)) { try { p.Kill(true); } catch (InvalidOperationException) { } throw new Exception("the self-test did not finish within 3 minutes"); }
        var output = stdout.Result + stderr.Result;
        var failures = output.Replace("\r", "").Split('\n').Where(l => l.StartsWith("FAIL", StringComparison.Ordinal)).ToList();
        T.True(p.ExitCode == 0 && failures.Count == 0, "exit code " + p.ExitCode + "; " + string.Join(" | ", failures.DefaultIfEmpty(output.Length > 400 ? output[^400..] : output)));
    }
}
