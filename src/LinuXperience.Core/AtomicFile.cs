using System.Text;

namespace LinuXperience.Core;

/// <summary>
/// Crash-safe file writes: write to a uniquely named temp file next to the target, flush to disk, then replace the target in one
/// step. A crash or a full disk leaves either the old file or the new file, never a half-written one. The temp file is removed on failure.
/// </summary>
public static class AtomicFile
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static void WriteAllText(string path, string content) => WriteAllBytes(path, Utf8NoBom.GetBytes(content));

    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        // A unique name means two writers (or a leftover from a crash) can never collide on the same temp file.
        var tmp = Path.Combine(dir, "." + Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, full, overwrite: true);
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { /* best effort */ }
            throw;
        }
    }

    /// <summary>Removes temp files that an interrupted write may have left next to <paramref name="path"/>.</summary>
    public static int CleanLeftovers(string path)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        if (!Directory.Exists(dir)) return 0;
        var removed = 0;
        foreach (var f in Directory.EnumerateFiles(dir, "." + Path.GetFileName(full) + ".*.tmp"))
        {
            try { File.Delete(f); removed++; } catch (Exception) { /* in use or no permission: leave it */ }
        }
        return removed;
    }
}
