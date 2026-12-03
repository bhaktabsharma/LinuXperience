using System.IO.Compression;

namespace LinuXperience.Core.Themes;

/// <param name="NeedsOverwriteConfirmation">True when nothing was imported because a theme with this id already exists. Ask the user, then import again with allowOverwrite.</param>
/// <param name="PreviousVersionPath">Where the replaced version of a theme was kept (only set after a confirmed overwrite).</param>
public sealed record ImportResult(bool Success, string Message, string? ThemeId = null,
    bool NeedsOverwriteConfirmation = false, string? PreviousVersionPath = null, string? ExistingThemeName = null);

/// <summary>
/// .lxtheme = a zip with exactly theme.json plus (optionally) the wallpaper file, both at the archive root.
/// Import is hostile-input safe: flat names only (no zip-slip), size caps, image signature check, validated schema.
/// Themes contain data only; importing never executes anything.
/// </summary>
public static class ThemePackage
{
    public const string Extension = ".lxtheme";
    public const long MaxWallpaperBytes = 30L * 1024 * 1024;

    public static void Export(LoadedTheme theme, string destinationPath)
    {
        var tmp = destinationPath + ".tmp";
        if (File.Exists(tmp)) File.Delete(tmp);
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                zip.CreateEntryFromFile(Path.Combine(theme.Directory, ThemeRepository.ThemeFileName),
                    ThemeRepository.ThemeFileName, CompressionLevel.Optimal);
                if (theme.WallpaperPath is { } wp)
                    zip.CreateEntryFromFile(wp, theme.Definition.Wallpaper, CompressionLevel.NoCompression);
            }
            File.Move(tmp, destinationPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
        }
    }

    /// <summary>
    /// Imports a package into <paramref name="userThemesDir"/> through a staging folder. If a user theme with the same id exists, nothing
    /// changes unless <paramref name="allowOverwrite"/> is true, and even then the old version is moved to <paramref name="backupDir"/>
    /// (never deleted). If anything fails after that, the old version is put back.
    /// </summary>
    public static ImportResult Import(string packagePath, string userThemesDir, ISet<string> reservedIds,
        bool allowOverwrite = false, string? backupDir = null)
    {
        string? staging = null;
        string? movedAside = null;
        string? existingDir = null;
        try
        {
            ZipArchive zip;
            try { zip = ZipFile.OpenRead(packagePath); }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                return new ImportResult(false, "This file is not a valid theme package.");
            }

            using (zip)
            {
                if (zip.Entries.Count is 0 or > 2)
                    return new ImportResult(false, "A theme package must contain theme.json and at most one wallpaper.");
                foreach (var entry in zip.Entries)
                {
                    if (entry.FullName != entry.Name || !ThemeValidator.IsSafeFileName(entry.FullName))
                        return new ImportResult(false, "The package contains an unsafe file path and was rejected.");
                }

                var jsonEntry = zip.Entries.FirstOrDefault(e => e.FullName == ThemeRepository.ThemeFileName);
                if (jsonEntry is null) return new ImportResult(false, "The package has no theme.json.");

                var jsonBytes = ReadLimited(jsonEntry, ThemeRepository.MaxThemeJsonBytes);
                if (jsonBytes is null) return new ImportResult(false, "theme.json is too large.");

                if (!ThemeSerializer.TryDeserialize(System.Text.Encoding.UTF8.GetString(jsonBytes), out var def, out var err) || def is null)
                    return new ImportResult(false, err ?? "theme.json is not valid.");
                var problems = ThemeValidator.Validate(def);
                if (problems.Count > 0) return new ImportResult(false, "Invalid theme: " + string.Join(" ", problems));
                if (reservedIds.Contains(def.Id))
                    return new ImportResult(false, $"'{def.Id}' is a built-in theme id. Change the id in theme.json and try again.");

                ZipArchiveEntry? wallEntry = null;
                if (!string.IsNullOrEmpty(def.Wallpaper))
                {
                    wallEntry = zip.Entries.FirstOrDefault(e => e.FullName == def.Wallpaper);
                    if (wallEntry is null) return new ImportResult(false, $"The wallpaper '{def.Wallpaper}' is missing from the package.");
                }
                if (zip.Entries.Count == 2 && wallEntry is null)
                    return new ImportResult(false, "The package contains an unexpected file.");

                Directory.CreateDirectory(userThemesDir);
                staging = Path.Combine(userThemesDir, ".import-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                File.WriteAllBytes(Path.Combine(staging, ThemeRepository.ThemeFileName), jsonBytes);

                if (wallEntry is not null)
                {
                    var wallPath = Path.Combine(staging, def.Wallpaper);
                    using (var src = wallEntry.Open())
                    using (var dst = new FileStream(wallPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        if (!CopyLimited(src, dst, MaxWallpaperBytes))
                            return new ImportResult(false, "The wallpaper is larger than 30 MB.");
                    }
                    var image = ImageSniffer.Inspect(wallPath);
                    if (!image.Valid)
                        return new ImportResult(false, "The wallpaper was rejected: " + image.Problem);
                }

                // Is there already a user theme with this id? Check by id, not only by folder name.
                var target = Path.Combine(userThemesDir, def.Id);
                existingDir = FindExistingThemeDir(userThemesDir, def.Id) ?? (Directory.Exists(target) ? target : null);
                if (existingDir is not null && !allowOverwrite)
                {
                    var existingName = ReadThemeName(existingDir) ?? def.Id;
                    return new ImportResult(false,
                        $"A theme named '{existingName}' (id '{def.Id}') is already imported. Importing this package would replace it. " +
                        "The current version would be kept in a backup folder.",
                        def.Id, NeedsOverwriteConfirmation: true, ExistingThemeName: existingName);
                }

                if (existingDir is not null)
                {
                    // Keep the old version: move it aside, never delete it.
                    var backups = backupDir ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(userThemesDir))!, "theme-backups");
                    movedAside = Path.Combine(backups, def.Id, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff"));
                    Directory.CreateDirectory(Path.GetDirectoryName(movedAside)!);
                    MoveDirectory(existingDir, movedAside);
                }
                try
                {
                    MoveDirectory(staging, target);
                    staging = null;
                }
                catch
                {
                    // Put the previous version back exactly where it was.
                    if (movedAside is not null && existingDir is not null && !Directory.Exists(existingDir))
                    {
                        MoveDirectory(movedAside, existingDir);
                        movedAside = null;
                    }
                    throw;
                }
                return new ImportResult(true,
                    movedAside is null ? $"Imported '{def.Name}'." : $"Imported '{def.Name}'. The previous version was kept in: {movedAside}",
                    def.Id, PreviousVersionPath: movedAside);
            }
        }
        catch (Exception ex)
        {
            return new ImportResult(false, "Import failed: " + ex.Message);
        }
        finally
        {
            if (staging is not null) TryDeleteDirectory(staging);
        }
    }

    private static string? FindExistingThemeDir(string userThemesDir, string id)
    {
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(userThemesDir))
            {
                if (Path.GetFileName(dir).StartsWith('.')) continue;
                var file = Path.Combine(dir, ThemeRepository.ThemeFileName);
                if (!File.Exists(file) || new FileInfo(file).Length > ThemeRepository.MaxThemeJsonBytes) continue;
                if (ThemeSerializer.TryDeserialize(File.ReadAllText(file), out var def, out _) && def is not null && def.Id == id) return dir;
            }
        }
        catch (Exception) { /* fall back to the folder-name check */ }
        return null;
    }

    private static string? ReadThemeName(string dir)
    {
        try
        {
            var file = Path.Combine(dir, ThemeRepository.ThemeFileName);
            return File.Exists(file) && new FileInfo(file).Length <= ThemeRepository.MaxThemeJsonBytes &&
                   ThemeSerializer.TryDeserialize(File.ReadAllText(file), out var def, out _) && def is not null ? def.Name : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Directory.Move, falling back to copy-then-delete only when source and destination are on different volumes.</summary>
    private static void MoveDirectory(string source, string destination)
    {
        try { Directory.Move(source, destination); return; }
        catch (IOException) when (!Directory.Exists(destination) &&
                                  !string.Equals(Path.GetPathRoot(Path.GetFullPath(source)), Path.GetPathRoot(Path.GetFullPath(destination)), StringComparison.OrdinalIgnoreCase))
        { }
        CopyDirectory(source, destination);
        Directory.Delete(source, recursive: true);
    }

    private static void CopyDirectory(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var f in Directory.GetFiles(source)) File.Copy(f, Path.Combine(destination, Path.GetFileName(f)), overwrite: false);
        foreach (var d in Directory.GetDirectories(source)) CopyDirectory(d, Path.Combine(destination, Path.GetFileName(d)));
    }

    private static byte[]? ReadLimited(ZipArchiveEntry entry, int max)
    {
        using var s = entry.Open();
        using var ms = new MemoryStream();
        return CopyLimited(s, ms, max) ? ms.ToArray() : null;
    }

    private static bool CopyLimited(Stream src, Stream dst, long max)
    {
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = src.Read(buf, 0, buf.Length)) > 0)
        {
            total += n;
            if (total > max) return false;
            dst.Write(buf, 0, n);
        }
        return true;
    }

    private static void TryDeleteDirectory(string dir)
    {
        try { Directory.Delete(dir, recursive: true); } catch { /* best effort */ }
    }
}
