using System.IO.Compression;
using System.Text;
using LinuXperience.Core.Themes;

namespace LinuXperience.Tests;

public static class ThemeTests
{
    /// <summary>A header-only JPEG (SOI, JFIF, a 32x16 baseline frame header, EOI): enough for the size and signature checks.</summary>
    public static readonly byte[] Jpeg = MakeJpeg(32, 16);

    public static byte[] MakeJpeg(int w, int h) => new byte[]
    {
        0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
        0xFF, 0xC0, 0x00, 0x11, 0x08, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 0x03, 0x01, 0x22, 0x00, 0x02, 0x11, 0x01, 0x03, 0x11, 0x01,
        0xFF, 0xD9,
    };

    /// <summary>A PNG signature plus IHDR chunk (CRC not checked by the sniffer): header-only, for size tests.</summary>
    public static byte[] MakePng(int w, int h)
    {
        var b = new List<byte> { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R' };
        b.AddRange(new[] { (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h });
        b.AddRange(new byte[] { 8, 6, 0, 0, 0, 0, 0, 0, 0 });
        return b.ToArray();
    }

    private static ThemeDefinition Good() => new()
    {
        Id = "my-theme",
        Name = "My Theme",
        Mode = "dark",
        Accent = "#112233",
        Wallpaper = "wall.jpg",
    };

    private static string BuildThemeFolder(string root, string id)
    {
        var dir = Path.Combine(root, id);
        Directory.CreateDirectory(dir);
        var def = Good(); def.Id = id; def.Name = id;
        File.WriteAllText(Path.Combine(dir, "theme.json"), ThemeSerializer.Serialize(def));
        File.WriteAllBytes(Path.Combine(dir, "wall.jpg"), Jpeg);
        return dir;
    }

    private static string MakeZip(string path, params (string Name, byte[] Data)[] entries)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            var e = zip.CreateEntry(name);
            using var s = e.Open();
            s.Write(data, 0, data.Length);
        }
        return path;
    }

    private static byte[] Json(ThemeDefinition d) => Encoding.UTF8.GetBytes(ThemeSerializer.Serialize(d));

    public static void RunAll()
    {
        T.Run("ColorUtil: #112233 -> ABGR 0xFF332211", () =>
            T.Eq(unchecked((int)0xFF332211), LinuXperience.Core.Engine.ColorUtil.HexToAbgr("#112233")));

        T.Run("WallpaperFit registry values", () =>
        {
            T.Eq(("10", "0"), WallpaperFit.Fill.ToRegistryValues());
            T.Eq(("0", "1"), WallpaperFit.Tile.ToRegistryValues());
            T.Eq(("6", "0"), WallpaperFit.Fit.ToRegistryValues());
            T.Eq(("22", "0"), WallpaperFit.Span.ToRegistryValues());
        });

        T.Run("Serializer round-trip keeps every field", () =>
        {
            var d = Good(); d.WallpaperFit = WallpaperFit.Fit; d.Dock.Position = "left"; d.Dock.IconSize = 64;
            var json = ThemeSerializer.Serialize(d);
            T.True(json.Contains("\"wallpaperFit\": \"fit\""), "enum should serialize as camelCase text");
            T.True(ThemeSerializer.TryDeserialize(json, out var back, out _) && back is not null);
            T.Eq("my-theme", back!.Id); T.Eq(WallpaperFit.Fit, back.WallpaperFit); T.Eq("left", back.Dock.Position); T.Eq(64, back.Dock.IconSize);
        });

        T.Run("Serializer tolerates JSON nulls and comments", () =>
        {
            var ok = ThemeSerializer.TryDeserialize("{ // c\n \"id\": \"abc\", \"name\": null, \"dock\": null, \"typography\": null, }", out var d, out _);
            T.True(ok && d is not null);
            T.Eq("", d!.Name); T.True(d.Dock is not null && d.Typography is not null);
            T.True(!ThemeSerializer.TryDeserialize("{ not json", out _, out var err) && !string.IsNullOrEmpty(err));
        });

        T.Run("Validator accepts a good theme", () => T.Eq(0, ThemeValidator.Validate(Good()).Count));

        T.Run("Validator rejects bad ids, accents, modes", () =>
        {
            foreach (var id in new[] { "Bad ID", "a", "../x", "UPPER", "-lead", new string('a', 41) })
            { var d = Good(); d.Id = id; T.True(ThemeValidator.Validate(d).Count > 0, "id accepted: " + id); }
            foreach (var accent in new[] { "red", "#12345", "#GGGGGG", "112233", "#1122334" })
            { var d = Good(); d.Accent = accent; T.True(ThemeValidator.Validate(d).Count > 0, "accent accepted: " + accent); }
            var m = Good(); m.Mode = "blue"; T.True(ThemeValidator.Validate(m).Count > 0);
        });

        T.Run("Validator rejects path-traversal / UNC / ADS / non-image wallpapers", () =>
        {
            foreach (var w in new[] { "../x.jpg", "a/b.jpg", @"a\b.jpg", @"C:\x.jpg", @"\\host\share\x.jpg", "x.exe", "wall:ads.jpg", "..", "x.jpg\0" })
            { var d = Good(); d.Wallpaper = w; T.True(ThemeValidator.Validate(d).Count > 0, "wallpaper accepted: " + w); }
        });

        T.Run("Validator rejects out-of-range dock/typography", () =>
        {
            var a = Good(); a.Dock.Position = "middle"; T.True(ThemeValidator.Validate(a).Count > 0);
            var b = Good(); b.Dock.IconSize = 5; T.True(ThemeValidator.Validate(b).Count > 0);
            var c = Good(); c.Dock.Opacity = 2; T.True(ThemeValidator.Validate(c).Count > 0);
            var d = Good(); d.Typography.UiSize = 100; T.True(ThemeValidator.Validate(d).Count > 0);
            var e = Good(); e.Dock.Opacity = double.NaN; T.True(ThemeValidator.Validate(e).Count > 0);
        });

        T.Run("ImageSniffer detects JPEG/PNG/BMP and rejects others", () =>
        {
            T.True(ImageSniffer.LooksLikeImage(Jpeg));
            T.True(ImageSniffer.LooksLikeImage(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
            T.True(ImageSniffer.LooksLikeImage(new byte[] { (byte)'B', (byte)'M', 0 }));
            T.True(!ImageSniffer.LooksLikeImage(Encoding.ASCII.GetBytes("MZ\x90\0 exe")));
            T.True(!ImageSniffer.LooksLikeImage(Array.Empty<byte>()));
        });

        T.Run("All 7 shipped themes load with zero problems", () =>
        {
            var repo = ThemeRepository.Load(Path.Combine(T.RepoRoot(), "themes"), Path.Combine(T.TempDir(), "none"));
            T.Eq(7, repo.Themes.Count, "theme count: " + string.Join("; ", repo.Problems));
            T.Eq(0, repo.Problems.Count, string.Join("; ", repo.Problems));
            T.Eq("arch-dark", repo.Themes[0].Definition.Id);
            T.True(repo.Themes.All(t => t.WallpaperPath is not null && File.Exists(t.WallpaperPath)));
            T.Eq(7, repo.Themes.Select(t => t.Definition.Id).Distinct().Count());
            T.True(repo.Themes.Any(t => !t.Definition.IsDark) && repo.Themes.Any(t => t.Definition.IsDark));
        });

        T.Run("Repository skips broken themes and reports each one", () =>
        {
            var root = T.TempDir();
            BuildThemeFolder(root, "good-one");
            Directory.CreateDirectory(Path.Combine(root, "bad-json")); File.WriteAllText(Path.Combine(root, "bad-json", "theme.json"), "{ nope");
            var noWall = BuildThemeFolder(root, "no-wall"); File.Delete(Path.Combine(noWall, "wall.jpg"));
            var fake = BuildThemeFolder(root, "fake-img"); File.WriteAllText(Path.Combine(fake, "wall.jpg"), "not an image");
            var dup = BuildThemeFolder(root, "dup-folder"); // same id as good-one
            var dd = Good(); dd.Id = "good-one"; File.WriteAllText(Path.Combine(dup, "theme.json"), ThemeSerializer.Serialize(dd));
            Directory.CreateDirectory(Path.Combine(root, ".import-temp"));
            var repo = ThemeRepository.Load(root, Path.Combine(root, "missing-dir"));
            T.Eq(1, repo.Themes.Count, string.Join("; ", repo.Problems));
            T.Eq(4, repo.Problems.Count, string.Join("; ", repo.Problems));
        });

        T.Run("Package export then import round-trips (and replace needs confirmation)", () =>
        {
            var src = T.TempDir(); var user = T.TempDir();
            var dir = BuildThemeFolder(src, "my-theme");
            var theme = new LoadedTheme(Good(), dir, false);
            var pkg = Path.Combine(T.TempDir(), "x" + ThemePackage.Extension);
            ThemePackage.Export(theme, pkg);
            T.True(File.Exists(pkg) && !File.Exists(pkg + ".tmp"));
            var r = ThemePackage.Import(pkg, user, new HashSet<string> { "arch-dark" });
            T.True(r.Success, r.Message); T.Eq("my-theme", r.ThemeId);
            var repo = ThemeRepository.Load(Path.Combine(T.TempDir(), "x"), user);
            T.Eq(1, repo.Themes.Count, string.Join("; ", repo.Problems)); T.True(!repo.Themes[0].IsBuiltIn);
            var backups = T.TempDir();
            var ask = ThemePackage.Import(pkg, user, new HashSet<string>(), backupDir: backups);
            T.True(!ask.Success && ask.NeedsOverwriteConfirmation, "an existing theme is never replaced without a yes");
            var again = ThemePackage.Import(pkg, user, new HashSet<string>(), allowOverwrite: true, backupDir: backups);
            T.True(again.Success, again.Message);
            T.Eq(0, Directory.GetDirectories(user).Count(d => Path.GetFileName(d).StartsWith('.') || d.Contains(".old-")), "no leftovers");
        });

        T.Run("Import rejects built-in id", () =>
        {
            var pkg = MakeZip(Path.Combine(T.TempDir(), "a.lxtheme"), ("theme.json", Json(Good())), ("wall.jpg", Jpeg));
            var r = ThemePackage.Import(pkg, T.TempDir(), new HashSet<string> { "my-theme" });
            T.True(!r.Success, r.Message);
        });

        T.Run("Import blocks zip-slip, subfolders, extra files, missing files", () =>
        {
            var user = T.TempDir();
            var reserved = new HashSet<string>();
            var cases = new List<string>
            {
                MakeZip(Path.Combine(T.TempDir(), "1.lxtheme"), ("../theme.json", Json(Good()))),
                MakeZip(Path.Combine(T.TempDir(), "2.lxtheme"), ("sub/theme.json", Json(Good()))),
                MakeZip(Path.Combine(T.TempDir(), "3.lxtheme"), ("theme.json", Json(Good())), ("wall.jpg", Jpeg), ("extra.dll", new byte[] { 1 })),
                MakeZip(Path.Combine(T.TempDir(), "4.lxtheme"), ("theme.json", Json(Good()))),             // wallpaper declared but absent
                MakeZip(Path.Combine(T.TempDir(), "5.lxtheme"), ("wall.jpg", Jpeg)),                        // no theme.json
                MakeZip(Path.Combine(T.TempDir(), "6.lxtheme"), ("theme.json", Json(Good())), ("evil.exe", new byte[] { 1 })), // unexpected file
                MakeZip(Path.Combine(T.TempDir(), "7.lxtheme"), (@"..\theme.json", Json(Good()))),
                MakeZip(Path.Combine(T.TempDir(), "8.lxtheme")),                                              // empty
            };
            foreach (var c in cases) T.True(!ThemePackage.Import(c, user, reserved).Success, "accepted: " + c);
            T.Eq(0, Directory.GetFileSystemEntries(user).Length, "nothing may be left in the themes folder");
            T.True(!File.Exists(Path.Combine(Path.GetDirectoryName(user)!, "theme.json")), "nothing escaped upward");
        });

        T.Run("Import rejects fake image, oversized JSON, invalid theme, non-zip", () =>
        {
            var user = T.TempDir();
            var fake = MakeZip(Path.Combine(T.TempDir(), "f.lxtheme"), ("theme.json", Json(Good())), ("wall.jpg", Encoding.ASCII.GetBytes("MZ not image")));
            T.True(!ThemePackage.Import(fake, user, new HashSet<string>()).Success);
            var big = MakeZip(Path.Combine(T.TempDir(), "b.lxtheme"), ("theme.json", new byte[ThemeRepository.MaxThemeJsonBytes + 10]));
            T.True(!ThemePackage.Import(big, user, new HashSet<string>()).Success);
            var bad = Good(); bad.Accent = "nope";
            T.True(!ThemePackage.Import(MakeZip(Path.Combine(T.TempDir(), "i.lxtheme"), ("theme.json", Json(bad)), ("wall.jpg", Jpeg)), user, new HashSet<string>()).Success);
            var junk = Path.Combine(T.TempDir(), "j.lxtheme"); File.WriteAllText(junk, "this is not a zip");
            T.True(!ThemePackage.Import(junk, user, new HashSet<string>()).Success);
            T.True(!ThemePackage.Import(Path.Combine(user, "missing.lxtheme"), user, new HashSet<string>()).Success);
            T.Eq(0, Directory.GetFileSystemEntries(user).Length, "no leftovers after failures");
        });
    }
}
