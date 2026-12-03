using System.IO.Compression;
using System.Text;
using System.Text.Json;
using LinuXperience.Core;
using LinuXperience.Core.Backup;
using LinuXperience.Core.Engine;
using LinuXperience.Core.Instance;
using LinuXperience.Core.Settings;
using LinuXperience.Core.Terminal;
using LinuXperience.Core.Themes;

namespace LinuXperience.Tests;

/// <summary>v0.8.0: Windows Terminal preservation, verified shutdown, theme-import protection, backup integrity, installer script rules.</summary>
public static class SafetyTests
{
    private const string UserFile = "{ \"schemes\": [ { \"name\": \"My Own\" } ], \"note\": \"hand written\" }";
    private static readonly string OursJson = TerminalFragment.Build(new ThemeDefinition { Id = "x-theme", Name = "X Theme", Accent = "#3584E4", Mode = "dark" }, Array.Empty<string>());

    private static (string Frag, string State) Dirs() => (Path.Combine(T.TempDir(), "Fragments", "LinuXperience"), Path.Combine(T.TempDir(), "state"));
    private static string File1(string frag) => Path.Combine(frag, TerminalFragment.FileName);

    public static void RunAll()
    {
        TerminalTests();
        ThemeImportTests();
        ImageTests();
        BackupTests();
        InstanceTests();
        ScriptAndSettingsTests();
    }

    // ---------------------------------------------------------------- A. Windows Terminal

    private static void TerminalTests()
    {
        T.Run("Terminal: fresh apply creates only our file and Remove deletes it and the empty folder", () =>
        {
            var (frag, state) = Dirs();
            var r = TerminalFragment.Apply(frag, OursJson, state);
            T.True(r.Kind == TerminalApplyKind.Created && File.Exists(File1(frag)));
            T.True(TerminalFragment.LoadState(state) is { CreatedByApp: true, Status: "applied" });
            var rm = TerminalFragment.Remove(frag, state);
            T.True(rm.Changed && !File.Exists(File1(frag)) && !Directory.Exists(frag));
            T.True(!File.Exists(Path.Combine(state, TerminalFragment.StateFileName)), "state cleared");
        });

        T.Run("Terminal: a pre-existing user file is backed up (verified) and put back byte-for-byte on removal", () =>
        {
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag);
            var original = new UTF8Encoding(false).GetBytes(UserFile); File.WriteAllBytes(File1(frag), original);
            var r = TerminalFragment.Apply(frag, OursJson, state);
            T.True(r.Kind == TerminalApplyKind.ReplacedExisting && r.BackupPath is not null && File.Exists(r.BackupPath));
            T.True(File.ReadAllBytes(r.BackupPath!).SequenceEqual(original), "backup is an exact copy");
            T.True(File.ReadAllText(File1(frag)) == OursJson);
            var rm = TerminalFragment.Remove(frag, state);
            T.True(rm.RestoredPrevious && File.ReadAllBytes(File1(frag)).SequenceEqual(original), "user's file is back exactly");
            T.True(Directory.Exists(frag), "the folder still holds the user's file");
        });

        T.Run("Terminal: applying twice keeps the FIRST original, never backs up our own file as the user's", () =>
        {
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag); File.WriteAllText(File1(frag), UserFile);
            TerminalFragment.Apply(frag, OursJson, state);
            var second = TerminalFragment.Apply(frag, OursJson.Replace("X Theme", "X Theme 2"), state);
            T.True(second.Kind == TerminalApplyKind.Updated && second.BackupPath is null);
            T.True(TerminalFragment.Remove(frag, state).RestoredPrevious);
            T.Eq(UserFile, File.ReadAllText(File1(frag)));
        });

        T.Run("Terminal: a file the user edited after we wrote it is kept, not deleted or silently overwritten", () =>
        {
            var (frag, state) = Dirs();
            TerminalFragment.Apply(frag, OursJson, state);
            File.WriteAllText(File1(frag), "{ \"edited\": true }");
            var rm = TerminalFragment.Remove(frag, state);
            T.True(rm.PreservedCopy is not null && File.ReadAllText(rm.PreservedCopy) == "{ \"edited\": true }", "user's edits survive in a copy");
            T.True(!File.Exists(File1(frag)));
            // and Apply over an edited file preserves the edit too
            var (frag2, state2) = Dirs();
            TerminalFragment.Apply(frag2, OursJson, state2);
            File.WriteAllText(File1(frag2), "{ \"edited\": 2 }");
            var again = TerminalFragment.Apply(frag2, OursJson, state2);
            T.True(again.Kind == TerminalApplyKind.ReplacedExisting && File.ReadAllText(again.BackupPath!) == "{ \"edited\": 2 }");
        });

        T.Run("Terminal: an unknown file with no record is never deleted", () =>
        {
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag); File.WriteAllText(File1(frag), UserFile);
            var rm = TerminalFragment.Remove(frag, state);
            T.True(!rm.Changed && File.ReadAllText(File1(frag)) == UserFile && rm.Detail.Contains("left in place"));
        });

        T.Run("Terminal: a file written by 0.7.x (no record, our exact shape) is removed, and a copy is kept", () =>
        {
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag); File.WriteAllText(File1(frag), OursJson);
            var rm = TerminalFragment.Remove(frag, state);
            T.True(rm.Changed && !File.Exists(File1(frag)) && rm.PreservedCopy is not null && File.Exists(rm.PreservedCopy));
        });

        T.Run("Terminal: interrupted activation. The write never landed: user's file stays. The write landed: ours is removed", () =>
        {
            // (a) crash after the safety copy and the pending record, before the file was replaced
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag); File.WriteAllText(File1(frag), UserFile);
            TerminalFragment.Apply(frag, OursJson, state);
            var st = TerminalFragment.LoadState(state)!;
            File.WriteAllText(File1(frag), UserFile);                      // pretend the replace never happened
            File.WriteAllText(Path.Combine(state, TerminalFragment.StateFileName),
                JsonSerializer.Serialize(new { schemaVersion = 1, status = "pending", fragmentFile = File1(frag), createdByApp = false, backupFile = st.BackupFile, backupSha256 = st.BackupSha256, pendingSha256 = st.AppliedSha256, extraCopies = Array.Empty<string>() }));
            var rm = TerminalFragment.Remove(frag, state);
            T.True(File.ReadAllText(File1(frag)) == UserFile && !rm.Changed, "user's file untouched");
            // (b) crash after the replace landed, before the final state write
            var (frag2, state2) = Dirs();
            TerminalFragment.Apply(frag2, OursJson, state2);
            var s2 = TerminalFragment.LoadState(state2)!;
            File.WriteAllText(Path.Combine(state2, TerminalFragment.StateFileName),
                JsonSerializer.Serialize(new { schemaVersion = 1, status = "pending", fragmentFile = File1(frag2), createdByApp = true, pendingSha256 = s2.AppliedSha256, extraCopies = Array.Empty<string>() }));
            T.True(TerminalFragment.Remove(frag2, state2).Changed && !File.Exists(File1(frag2)));
        });

        T.Run("Terminal: failures change nothing (bad JSON, relative paths, folder that cannot be created)", () =>
        {
            var (frag, state) = Dirs();
            T.True(Throws<ArgumentException>(() => TerminalFragment.Apply(frag, "{ not json", state)) && !Directory.Exists(frag));
            T.True(Throws<ArgumentException>(() => TerminalFragment.Apply("relative/dir", OursJson, state)));
            T.True(Throws<ArgumentException>(() => TerminalFragment.Remove(frag, "also/relative")));
            var blockerRoot = T.TempDir(); var blocker = Path.Combine(blockerRoot, "Fragments"); File.WriteAllText(blocker, "a file where a folder should be");
            T.True(Throws<IOException>(() => TerminalFragment.Apply(Path.Combine(blocker, "LinuXperience"), OursJson, state)) || Throws<DirectoryNotFoundException>(() => TerminalFragment.Apply(Path.Combine(blocker, "LinuXperience"), OursJson, state)));
            T.True(!File.Exists(Path.Combine(state, TerminalFragment.StateFileName)), "no half-finished record is left behind");
        });

        T.Run("Terminal: never writes through a symbolic link (skipped, and reported as skipped, where links cannot be created)", () =>
        {
            var (_, state) = Dirs();
            var real = T.TempDir(); var link = Path.Combine(T.TempDir(), "LinuXperience");
            try { Directory.CreateSymbolicLink(link, real); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                T.SkipTest("symbolic links cannot be created here (" + ex.GetType().Name + "); the check that Apply never writes through a link was NOT run");
            }
            T.True(Throws<IOException>(() => TerminalFragment.Apply(link, OursJson, state)) && !Directory.EnumerateFileSystemEntries(real).Any(), "never writes through a link");
        });

        T.Run("Terminal: a damaged record is quarantined and never trusted for deletion", () =>
        {
            var (frag, state) = Dirs(); Directory.CreateDirectory(frag); Directory.CreateDirectory(state);
            File.WriteAllText(File1(frag), UserFile);
            File.WriteAllText(Path.Combine(state, TerminalFragment.StateFileName), "{ garbage");
            var rm = TerminalFragment.Remove(frag, state);
            T.True(!rm.Changed && File.ReadAllText(File1(frag)) == UserFile);
            T.True(Directory.GetFiles(state, "terminal-state.corrupt-*").Length == 1);
        });
    }

    // ---------------------------------------------------------------- C. Theme import

    private static ThemeDefinition Def(string name = "Mine") => new() { Id = "my-theme", Name = name, Accent = "#3584E4", Mode = "dark", Wallpaper = "wall.jpg" };

    private static string Pkg(string name, byte[] image, ThemeDefinition? def = null, string wall = "wall.jpg")
    {
        var path = Path.Combine(T.TempDir(), "p.lxtheme");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string n, byte[] d) { var e = zip.CreateEntry(n); using var s = e.Open(); s.Write(d); }
        Add("theme.json", Encoding.UTF8.GetBytes(ThemeSerializer.Serialize(def ?? Def(name))));
        Add(wall, image);
        return path;
    }

    private static void ThemeImportTests()
    {
        T.Run("Import: an existing theme is NEVER replaced without confirmation, and nothing changes", () =>
        {
            var user = T.TempDir(); var backups = T.TempDir();
            T.True(ThemePackage.Import(Pkg("Version One", ThemeTests.Jpeg), user, new HashSet<string>(), backupDir: backups).Success);
            var before = File.ReadAllText(Path.Combine(user, "my-theme", "theme.json"));
            var r = ThemePackage.Import(Pkg("Version Two", ThemeTests.Jpeg), user, new HashSet<string>(), backupDir: backups);
            T.True(!r.Success && r.NeedsOverwriteConfirmation && r.ExistingThemeName == "Version One", r.Message);
            T.Eq(before, File.ReadAllText(Path.Combine(user, "my-theme", "theme.json")), "existing theme untouched");
            T.Eq(0, Directory.GetFileSystemEntries(backups).Length, "no backup needed yet");
            T.Eq(1, Directory.GetDirectories(user).Length, "no staging leftovers");
        });

        T.Run("Import: confirmed overwrite keeps the previous version in the backup folder", () =>
        {
            var user = T.TempDir(); var backups = T.TempDir();
            ThemePackage.Import(Pkg("Version One", ThemeTests.Jpeg), user, new HashSet<string>(), backupDir: backups);
            var r = ThemePackage.Import(Pkg("Version Two", ThemeTests.Jpeg), user, new HashSet<string>(), allowOverwrite: true, backupDir: backups);
            T.True(r.Success && r.PreviousVersionPath is not null, r.Message);
            T.True(File.ReadAllText(Path.Combine(r.PreviousVersionPath!, "theme.json")).Contains("Version One"), "old version preserved");
            T.True(File.ReadAllText(Path.Combine(user, "my-theme", "theme.json")).Contains("Version Two"), "new version active");
            T.True(File.Exists(Path.Combine(r.PreviousVersionPath!, "wall.jpg")), "old wallpaper preserved too");
        });

        T.Run("Import: a rejected package leaves the existing theme and the backup folder alone, even with overwrite allowed", () =>
        {
            var user = T.TempDir(); var backups = T.TempDir();
            ThemePackage.Import(Pkg("Version One", ThemeTests.Jpeg), user, new HashSet<string>(), backupDir: backups);
            var r = ThemePackage.Import(Pkg("Version Two", Encoding.ASCII.GetBytes("MZ definitely not an image")), user, new HashSet<string>(), allowOverwrite: true, backupDir: backups);
            T.True(!r.Success);
            T.True(File.ReadAllText(Path.Combine(user, "my-theme", "theme.json")).Contains("Version One"));
            T.Eq(0, Directory.GetFileSystemEntries(backups).Length);
            T.Eq(1, Directory.GetDirectories(user).Length);
        });

        T.Run("Import: a user theme with the same id in a differently named folder is detected too", () =>
        {
            var user = T.TempDir(); var backups = T.TempDir();
            var odd = Path.Combine(user, "renamed-folder"); Directory.CreateDirectory(odd);
            File.WriteAllText(Path.Combine(odd, "theme.json"), ThemeSerializer.Serialize(Def("Hand made")));
            File.WriteAllBytes(Path.Combine(odd, "wall.jpg"), ThemeTests.Jpeg);
            var r = ThemePackage.Import(Pkg("New", ThemeTests.Jpeg), user, new HashSet<string>(), backupDir: backups);
            T.True(r.NeedsOverwriteConfirmation && r.ExistingThemeName == "Hand made");
            T.True(Directory.Exists(odd));
        });

        T.Run("Import: theme ids cannot escape the themes folder", () =>
        {
            var user = T.TempDir();
            foreach (var id in new[] { "../evil", "..\\evil", "a/b", "C:evil", "UPPER", "x", "", "a..b", new string('a', 41) })
            {
                var d = Def(); d.Id = id;
                T.True(!ThemePackage.Import(Pkg("x", ThemeTests.Jpeg, d), user, new HashSet<string>()).Success, "accepted id: " + id);
            }
            T.Eq(0, Directory.GetFileSystemEntries(user).Length);
            T.True(!Directory.Exists(Path.Combine(Path.GetDirectoryName(user)!, "evil")));
        });
    }

    // ---------------------------------------------------------------- image limits

    private static void ImageTests()
    {
        T.Run("Image check: reads PNG, JPEG and BMP sizes from headers", () =>
        {
            T.True(Check(ThemeTests.MakePng(1920, 1080), ".png") is { Valid: true, Width: 1920, Height: 1080 });
            T.True(Check(ThemeTests.MakeJpeg(3840, 2160), ".jpg") is { Valid: true, Width: 3840, Height: 2160 });
            var bmp = new byte[54]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M'; BitConverter.GetBytes(40).CopyTo(bmp, 14); BitConverter.GetBytes(800).CopyTo(bmp, 18); BitConverter.GetBytes(-600).CopyTo(bmp, 22);
            T.True(Check(bmp, ".bmp") is { Valid: true, Width: 800, Height: 600 });
        });

        T.Run("Image check: oversized, mismatched, truncated and non-images are rejected", () =>
        {
            T.True(!Check(ThemeTests.MakePng(20000, 20000), ".png").Valid, "decompression bomb size");
            T.True(!Check(ThemeTests.MakePng(10000, 10000), ".png").Valid, "100 megapixels");
            T.True(!Check(ThemeTests.MakeJpeg(60000, 60000), ".jpg").Valid);
            T.True(!Check(ThemeTests.MakePng(0, 10), ".png").Valid);
            T.True(!Check(ThemeTests.MakePng(100, 100), ".jpg").Valid, "PNG bytes named .jpg");
            T.True(!Check(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0 }, ".jpg").Valid, "JPEG without a frame header");
            T.True(!Check(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, ".png").Valid, "truncated PNG");
            T.True(!Check(Encoding.ASCII.GetBytes("MZ not an image"), ".png").Valid);
            T.True(!Check(Array.Empty<byte>(), ".jpg").Valid);
        });

        T.Run("Import: an oversized-pixel wallpaper is rejected and nothing is left behind", () =>
        {
            var user = T.TempDir();
            var r = ThemePackage.Import(Pkg("Big", ThemeTests.MakePng(30000, 30000), Def("Big"), "wall.jpg"), user, new HashSet<string>());
            T.True(!r.Success);
            var d = Def("Big"); d.Wallpaper = "wall.png";
            T.True(!ThemePackage.Import(Pkg("Big", ThemeTests.MakePng(30000, 30000), d, "wall.png"), user, new HashSet<string>()).Success);
            T.Eq(0, Directory.GetFileSystemEntries(user).Length);
        });
    }

    private static ImageCheck Check(byte[] bytes, string ext) => ImageSniffer.Inspect(new MemoryStream(bytes), ext);

    // ---------------------------------------------------------------- backups

    private static void BackupTests()
    {
        T.Run("SnapshotStore: writes a verified digest and a timestamped copy; tampering is detected", () =>
        {
            var dir = T.TempDir(); var store = new SnapshotStore(dir);
            var snap = new FakeWindows().Capture(); snap.CapturedAtUtc = DateTimeOffset.UtcNow;
            store.SaveOriginal(snap);
            T.True(File.Exists(store.HashPath) && Directory.GetFiles(Path.Combine(dir, "history"), "captured-*.json").Length == 1);
            T.True(store.Load().Status == SnapshotStatus.Ok);
            File.WriteAllText(store.FilePath, File.ReadAllText(store.FilePath).Replace("\"wallpaperStyle\": \"10\"", "\"wallpaperStyle\": \"2\""));
            var l = store.Load(); T.True(l.Status == SnapshotStatus.Corrupt && l.Error!.Contains("integrity"), l.Error ?? "no error text");
        });

        T.Run("SnapshotStore: a 0.7.0 snapshot (no digest file) still loads, so an upgrade can restore it", () =>
        {
            var dir = T.TempDir(); var store = new SnapshotStore(dir);
            var snap = new FakeWindows().Capture(); snap.CapturedAtUtc = DateTimeOffset.UtcNow;
            store.SaveOriginal(snap); File.Delete(store.HashPath);
            T.True(store.Load().Status == SnapshotStatus.Ok);
            var e = new TransformationEngine(new FakeWindows(), store);
            T.True(e.IsEnabled && e.Restore().Success);
        });

        T.Run("Engine: a tampered backup blocks Restore without changing Windows, and stays on disk", () =>
        {
            var dir = T.TempDir(); var win = new FakeWindows(); var store = new SnapshotStore(Path.Combine(dir, "b"));
            var e = new TransformationEngine(win, store);
            T.True(e.Enable(FakeWindows.Theme("t1", true, "#112233")).Success);
            File.AppendAllText(store.FilePath, " ");
            var r = e.Restore();
            T.True(!r.Success && win.RestoreCalls == 0 && File.Exists(store.FilePath));
        });

        T.Run("AtomicFile: unique temp names, no leftovers, leftovers can be cleaned", () =>
        {
            var p = Path.Combine(T.TempDir(), "f.json");
            AtomicFile.WriteAllText(p, "one"); AtomicFile.WriteAllBytes(p, Encoding.UTF8.GetBytes("two"));
            T.Eq("two", File.ReadAllText(p)); T.Eq(0, Directory.GetFiles(Path.GetDirectoryName(p)!, "*.tmp").Length);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(p)!, ".f.json.deadbeef.tmp"), "crashed write");
            T.Eq(1, AtomicFile.CleanLeftovers(p)); T.True(File.Exists(p));
            var blocker = Path.Combine(T.TempDir(), "blocker"); File.WriteAllText(blocker, "x");
            T.True(Throws<IOException>(() => AtomicFile.WriteAllText(Path.Combine(blocker, "sub", "f"), "x")) || Throws<DirectoryNotFoundException>(() => AtomicFile.WriteAllText(Path.Combine(blocker, "sub", "f"), "x")));
        });
    }

    // ---------------------------------------------------------------- B. verified process stop

    private sealed class FakeOs : IProcessInspector
    {
        public ProcessIdentity? Identity; public ProcessIdentity? IdentityAfterWait; public bool ExitsOnRequest, KillWorks = true, RequestDelivered = true;
        public int Kills, Requests, Inspects; public bool Alive = true; public int? LastKilled;
        public ProcessIdentity? Inspect(int pid) { Inspects++; return !Alive ? null : (Inspects > 1 && IdentityAfterWait is not null ? IdentityAfterWait : Identity); }
        public bool RequestClose(int pid) { Requests++; if (ExitsOnRequest) Alive = false; return RequestDelivered; }
        public bool WaitForExit(int pid, TimeSpan t) => !Alive;
        public bool Kill(int pid) { Kills++; LastKilled = pid; if (KillWorks) Alive = false; return KillWorks; }
    }

    private const string Exe = @"C:\Users\me\AppData\Local\Programs\LinuXperience\LinuXperience.exe";
    private static readonly DateTimeOffset Started = new(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);
    private static InstanceRecord Rec(string exe = Exe) => new() { Pid = 4242, ExePath = exe, StartTimeUtc = Started, SessionId = 1 };
    private static ProcessIdentity Id(string? exe = Exe, DateTimeOffset? start = null, bool user = true, int session = 1) => new(exe, start ?? Started, session, user);

    private static void InstanceTests()
    {
        T.Run("Stop: no record, or a process that already exited, means nothing to do and nothing is killed", () =>
        {
            var os = new FakeOs { Identity = Id() };
            T.True(new InstanceStopper(os, Exe).Stop(null, TimeSpan.Zero).Outcome == StopOutcome.NotRunning);
            os.Alive = false;
            T.True(new InstanceStopper(os, Exe).Stop(Rec(), TimeSpan.Zero).Outcome == StopOutcome.NotRunning && os.Kills == 0 && os.Requests == 0);
        });

        T.Run("Stop: a graceful exit is never followed by a kill", () =>
        {
            var os = new FakeOs { Identity = Id(), ExitsOnRequest = true };
            var r = new InstanceStopper(os, Exe).Stop(Rec(), TimeSpan.FromSeconds(1));
            T.True(r.Outcome == StopOutcome.StoppedGracefully && os.Kills == 0 && os.Requests == 1);
        });

        T.Run("Stop: a verified instance that ignores the request is force-terminated, exactly once, by its own id", () =>
        {
            var os = new FakeOs { Identity = Id() };
            var r = new InstanceStopper(os, Exe).Stop(Rec(), TimeSpan.FromMilliseconds(10));
            T.True(r.Outcome == StopOutcome.ForceTerminated && os.Kills == 1 && os.LastKilled == 4242);
        });

        T.Run("Stop: refuses anything it cannot positively identify (different folder, reused id, other user, other session, unreadable)", () =>
        {
            void Refuses(string why, ProcessIdentity identity, InstanceRecord? rec = null)
            {
                var os = new FakeOs { Identity = identity };
                var r = new InstanceStopper(os, Exe).Stop(rec ?? Rec(), TimeSpan.Zero);
                T.True(r.Outcome == StopOutcome.RefusedUnverified && os.Kills == 0 && os.Requests == 0, why + ": " + r.Outcome);
            }
            Refuses("same name, different folder", Id(@"D:\Downloads\LinuXperience.exe"));
            Refuses("unrelated program now owns the id", Id(@"C:\Windows\notepad.exe"));
            Refuses("id reused: different start time", Id(start: Started.AddMinutes(5)));
            Refuses("another user's process", Id(user: false));
            Refuses("another session", Id(session: 3));
            Refuses("path unreadable (access denied)", Id(null));
            Refuses("record points at another copy", Id(), Rec(@"D:\Portable\LinuXperience.exe"));
        });

        T.Run("Stop: if the id is reused WHILE waiting, the new process is not killed", () =>
        {
            var os = new FakeOs { Identity = Id(), IdentityAfterWait = Id(@"C:\Windows\explorer.exe", Started.AddHours(1)) };
            var r = new InstanceStopper(os, Exe).Stop(Rec(), TimeSpan.FromMilliseconds(10));
            T.True(r.Outcome == StopOutcome.RefusedUnverified && os.Kills == 0);
        });

        T.Run("Stop: reports failure honestly when the process cannot be ended", () =>
        {
            var os = new FakeOs { Identity = Id(), KillWorks = false };
            var r = new InstanceStopper(os, Exe).Stop(Rec(), TimeSpan.FromMilliseconds(10));
            T.True(r.Outcome == StopOutcome.Failed && !r.Ok && os.Kills == 1);
        });

        T.Run("UserSid: only two present, well-formed, identical SIDs count as the same user", () =>
        {
            const string me = "S-1-5-21-1111-2222-3333-1001";
            T.True(UserSid.AreSameUser(me, me));
            T.True(UserSid.AreSameUser(me, me.ToLowerInvariant().Replace("s-", "S-")), "comparison ignores letter case");
            T.True(!UserSid.AreSameUser(me, "S-1-5-21-1111-2222-3333-1002"), "different user");
            T.True(!UserSid.AreSameUser("S-1-5-21-1111-2222-3333-1001", "S-1-5-21-9999-2222-3333-1001"), "different domain/machine");
            T.True(UserSid.AreSameUser("S-1-5-18", "S-1-5-18") && UserSid.AreSameUser("S-1-1-0", "S-1-1-0"), "well-known SIDs are valid");
            // missing identity: never the same, not even as another missing identity
            T.True(!UserSid.AreSameUser(null, me) && !UserSid.AreSameUser(me, null) && !UserSid.AreSameUser(null, null));
            T.True(!UserSid.AreSameUser("", me) && !UserSid.AreSameUser(me, "   ") && !UserSid.AreSameUser("", ""));
            // malformed text is refused even when both sides are identical
            foreach (var bad in new[] { "not a sid", "S-1-5", "S-1", "S-2-5-21-1", "X-1-5-21-1", "S-1-5-21-abc", "S-1-5--21", "S-1-5-21-", " S-1-5-18", "S-1-5-18 ",
                                        "S-1-5-+21", "S-1-5-21-4294967296", "S-1-281474976710656-1", "S-1-5-21-1.5", "S-1-5-0x15" })
            {
                T.True(!UserSid.IsWellFormed(bad), "accepted: " + bad);
                T.True(!UserSid.AreSameUser(bad, bad), "identical malformed SIDs must not match: " + bad);
            }
            T.True(UserSid.IsWellFormed("S-1-5-" + string.Join("-", Enumerable.Repeat("1", 15))), "15 sub-authorities is the maximum");
            T.True(!UserSid.IsWellFormed("S-1-5-" + string.Join("-", Enumerable.Repeat("1", 16))), "16 is too many");
            T.True(UserSid.IsWellFormed("S-1-281474976710655-1") && UserSid.IsWellFormed("S-1-5-4294967295"), "range limits are inclusive");
            T.True(!UserSid.IsWellFormed(new string('1', 400)));
        });

        T.Run("WindowsProcessInspector: access rights stay minimal (guards against 'widen it so it compiles')", () =>
        {
            var src = File.ReadAllText(Path.Combine(T.RepoRoot(), "src", "LinuXperience.Platform.Windows", "WindowsProcessInspector.cs"));
            foreach (var required in new[] { "EventWaitHandleAcl.OpenExisting", "EventWaitHandleRights.Modify", "ProcessTerminate = 0x0001", "ProcessQueryLimitedInformation = 0x1000",
                                              "Synchronize = 0x00100000", "TokenQuery = 0x0008", "UserSid.AreSameUser" })
                T.True(src.Contains(required, StringComparison.Ordinal), "missing: " + required);
            foreach (var forbidden in new[] { "FullControl", "EventWaitHandleRights.Synchronize", "EventWaitHandleRights.ReadPermissions", "EventWaitHandleRights.ChangePermissions", "EventWaitHandleRights.Delete",
                                               "0x1FFFFF", "PROCESS_ALL_ACCESS", "ProcessAllAccess", "TokenAllAccess", ".Equals(me.User)" })
                T.True(!src.Contains(forbidden, StringComparison.Ordinal), "forbidden: " + forbidden);
            T.Eq(1, src.Split("EventWaitHandleRights.").Length - 1, "exactly one access-right value is used for the exit event");
        });

        T.Run("Instance record: round trip, corrupt or huge files are ignored, another instance's record is never deleted", () =>
        {
            var dir = T.TempDir();
            InstanceFile.Write(dir, Rec()); var r = InstanceFile.Read(dir);
            T.True(r is { Pid: 4242, SessionId: 1 } && r.StartTimeUtc == Started);
            InstanceFile.Delete(dir, 1); T.True(InstanceFile.Read(dir) is not null, "other pid: kept");
            InstanceFile.Delete(dir, 4242); T.True(InstanceFile.Read(dir) is null && !File.Exists(Path.Combine(dir, InstanceFile.FileName)));
            File.WriteAllText(Path.Combine(dir, InstanceFile.FileName), "{ nope"); T.True(InstanceFile.Read(dir) is null);
            File.WriteAllText(Path.Combine(dir, InstanceFile.FileName), new string(' ', 10_000)); T.True(InstanceFile.Read(dir) is null);
            T.Eq(@"Local\LinuXperience.Exit.4242", InstanceFile.ExitEventName(4242));
        });
    }

    // ---------------------------------------------------------------- installer script and settings

    private static void ScriptAndSettingsTests()
    {
        T.Run("Installer script: no kill-by-image-name anywhere; shutdown goes through --stop-instance", () =>
        {
            var script = File.ReadAllText(Path.Combine(T.RepoRoot(), "installer", "LinuXperience.iss"));
            T.True(!script.Contains("taskkill", StringComparison.OrdinalIgnoreCase), "taskkill must not be used");
            T.True(!script.Contains("/IM", StringComparison.Ordinal), "no image-name targeting");
            T.True(script.Contains("--stop-instance") && script.Contains("--uninstall-cleanup"));
            T.True(script.Contains("PrivilegesRequired=lowest"), "per-user install by default");
            T.True(!script.Contains("powershell", StringComparison.OrdinalIgnoreCase), "no PowerShell from the installer");
        });

        T.Run("Source scan: no process-kill-by-name, shell-script execution or network access in the app code", () =>
        {
            var offenders = new List<string>();
            foreach (var f in Directory.EnumerateFiles(Path.Combine(T.RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories))
            {
                if (f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) || f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)) continue;
                var text = File.ReadAllText(f);
                foreach (var bad in new[] { "taskkill", "HttpClient", "WebClient", "DownloadFile", "Invoke-Expression", "-ExecutionPolicy", "System.Net.Http", "Process.Start(\"powershell" })
                    if (text.Contains(bad, StringComparison.OrdinalIgnoreCase)) offenders.Add(Path.GetFileName(f) + ": " + bad);
                // Looking a process up by name to MEASURE it is fine (BatteryBench); ending one found by name is not.
                if (text.Contains("GetProcessesByName", StringComparison.Ordinal) && (text.Contains(".Kill(", StringComparison.Ordinal) || text.Contains("CloseMainWindow", StringComparison.Ordinal)))
                    offenders.Add(Path.GetFileName(f) + ": GetProcessesByName next to Kill/CloseMainWindow");
            }
            T.True(offenders.Count == 0, string.Join("; ", offenders));
        });

        T.Run("Shell: one entry point (the WPF-generated App.Main) and no member named Main that would collide with it (CS0102)", () =>
        {
            var shell = Path.Combine(T.RepoRoot(), "src", "LinuXperience.Shell");
            var proj = File.ReadAllText(Path.Combine(shell, "LinuXperience.Shell.csproj"));
            T.True(proj.Contains("<UseWPF>true</UseWPF>") && proj.Contains("<OutputType>WinExe</OutputType>"));
            foreach (var forbidden in new[] { "StartupObject", "EnableDefaultApplicationDefinition", "GenerateProgramFile", "<Compile " })
                T.True(!proj.Contains(forbidden, StringComparison.Ordinal), "csproj must not redefine the entry point or compile items: " + forbidden);
            T.True(!File.Exists(Path.Combine(shell, "Program.cs")), "a second entry-point file would conflict with the generated one");
            var xaml = File.ReadAllText(Path.Combine(shell, "App.xaml"));
            T.True(xaml.Contains("<Application ") && xaml.Contains("x:Class=\"LinuXperience.Shell.App\""), "App.xaml is the application definition");

            // A member (field, property, method) called Main inside App is exactly what WPF's generated "public static void Main()" collides with.
            var declaresMain = new System.Text.RegularExpressions.Regex(
                @"^\s*(?:(?:public|private|internal|protected|static|readonly|override|new)\s+)+[\w<>\[\]?.,]+\s+Main\s*(?:\{|;|=|\()",
                System.Text.RegularExpressions.RegexOptions.Multiline);
            T.True(declaresMain.IsMatch("    public MainWindow? Main { get; private set; }"), "the pattern must catch the v0.8.0 mistake");
            T.True(declaresMain.IsMatch("    public static void Main()") && !declaresMain.IsMatch("        Main.Show();") && !declaresMain.IsMatch("    private MainWindow? _mainWindow;"));
            var offenders = Directory.EnumerateFiles(shell, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
                .Where(f => declaresMain.IsMatch(File.ReadAllText(f))).Select(Path.GetFileName).ToList();
            T.True(offenders.Count == 0, "member named Main in: " + string.Join(", ", offenders));
        });

        T.Run("Settings: forced memory trimming is off by default and survives a round trip", () =>
        {
            T.True(!new AppSettings().TrimMemoryAfterClose);
            var dir = T.TempDir(); var store = new SettingsStore(Path.Combine(dir, "settings.json"));
            var s = new AppSettings { TrimMemoryAfterClose = true }; store.Save(s);
            T.True(store.Load().TrimMemoryAfterClose);
        });

        T.Run("Projects target .NET 10 and the version is 0.8.0", () =>
        {
            var root = T.RepoRoot();
            foreach (var proj in Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(proj);
                T.True(text.Contains("net10.0") && !text.Contains("net8.0"), proj);
            }
            T.True(File.ReadAllText(Path.Combine(root, "Directory.Build.props")).Contains("<Version>0.8.0</Version>"));
        });
    }

    private static bool Throws<TEx>(Action a) where TEx : Exception
    {
        try { a(); return false; } catch (TEx) { return true; }
    }
}
