using System.Security.Cryptography;
using System.Text;

namespace LinuXperience.Core.Apps;

public enum AppCategory { Internet, Development, Media, Office, Games, Utilities, System, Other }

public static class AppCategoryExtensions
{
    public static string Label(this AppCategory c) => c.ToString();
}

/// <summary>A Start Menu shortcut as found on disk. Folder is the first-level Start Menu subfolder ("" if none).</summary>
public sealed record ShortcutInfo(string Name, string ShortcutPath, string Folder);

public sealed record AppEntry(string Id, string Name, string ShortcutPath, string? TargetPath, string Folder, AppCategory Category);

public interface IShortcutResolver
{
    /// <summary>Target executable of a .lnk, or null if unknown. Must not throw for a bad shortcut.</summary>
    string? ResolveTarget(string shortcutPath);
}

public static class AppText
{
    /// <summary>Lower-case letters/digits separated by single spaces ("Node.js" becomes "node js").</summary>
    public static string Normalize(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var sb = new StringBuilder(s.Length);
        var space = true;
        foreach (var ch in s)
        {
            if (char.IsLetterOrDigit(ch)) { sb.Append(char.ToLowerInvariant(ch)); space = false; }
            else if (!space) { sb.Append(' '); space = true; }
        }
        return sb.ToString().TrimEnd();
    }

    public static bool ContainsPhrase(string normalizedHaystack, string normalizedPhrase) =>
        normalizedPhrase.Length > 0 &&
        (" " + normalizedHaystack + " ").Contains(" " + normalizedPhrase + " ", StringComparison.Ordinal);

    /// <summary>File name of a path with either '\\' or '/' separators (so Windows paths behave the same on every OS).</summary>
    public static string FileName(string? path)
    {
        if (string.IsNullOrEmpty(path)) return "";
        var i = path.LastIndexOfAny(new[] { '\\', '/' });
        return i < 0 ? path : path[(i + 1)..];
    }

    public static string FileNameWithoutExtension(string? path)
    {
        var f = FileName(path);
        var d = f.LastIndexOf('.');
        return d > 0 ? f[..d] : f;
    }

    /// <summary>Stable id from the shortcut path (12 hex characters).</summary>
    public static string IdFor(string shortcutPath) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shortcutPath.ToLowerInvariant())))[..12].ToLowerInvariant();
}
