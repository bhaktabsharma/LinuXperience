using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LinuXperience.Core.Themes;

namespace LinuXperience.Core.Terminal;

public static class Rgb
{
    public static (int R, int G, int B) Parse(string hex) =>
        (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));

    public static string Hex(int r, int g, int b) => $"#{r:X2}{g:X2}{b:X2}";

    public static string Mix(string a, string b, double t)
    {
        var (ar, ag, ab) = Parse(a);
        var (br, bg, bb) = Parse(b);
        int L(int x, int y) => (int)Math.Round(x + (y - x) * t);
        return Hex(L(ar, br), L(ag, bg), L(ab, bb));
    }

    /// <summary>WCAG contrast ratio between two colours (1 to 21).</summary>
    public static double Contrast(string a, string b)
    {
        double Lum(string h)
        {
            var (r, g, bl) = Parse(h);
            double C(int v) { var s = v / 255.0; return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
            return 0.2126 * C(r) + 0.7152 * C(g) + 0.0722 * C(bl);
        }
        var la = Lum(a); var lb = Lum(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }
}

public sealed record TerminalScheme(string Name, IReadOnlyDictionary<string, string> Colors);

public static class TerminalSchemes
{
    public static TerminalScheme Build(ThemeDefinition t)
    {
        var accent = t.Accent;
        Dictionary<string, string> c;
        if (t.IsDark)
        {
            var bg = Rgb.Mix("#0B0D11", accent, 0.05);
            c = new()
            {
                ["background"] = bg,
                ["foreground"] = "#D8DCE3",
                ["cursorColor"] = accent,
                ["selectionBackground"] = Rgb.Mix(bg, accent, 0.35),
                ["black"] = "#1B1F27",
                ["red"] = "#E06C75",
                ["green"] = "#8FBF7F",
                ["yellow"] = "#E5C07B",
                ["blue"] = Rgb.Mix("#61AFEF", accent, 0.5),
                ["purple"] = "#C678DD",
                ["cyan"] = "#56B6C2",
                ["white"] = "#C5CAD3",
                ["brightBlack"] = "#5B6472",
                ["brightRed"] = "#F07178",
                ["brightGreen"] = "#A6D189",
                ["brightYellow"] = "#F0CB8A",
                ["brightBlue"] = Rgb.Mix("#7FBFFF", accent, 0.35),
                ["brightPurple"] = "#D7A1EC",
                ["brightCyan"] = "#7AD0DA",
                ["brightWhite"] = "#F2F4F7",
            };
        }
        else
        {
            var bg = "#F6F7F9";
            c = new()
            {
                ["background"] = bg,
                ["foreground"] = "#1B1F27",
                ["cursorColor"] = Rgb.Mix(accent, "#000000", 0.25),
                ["selectionBackground"] = Rgb.Mix(bg, accent, 0.28),
                ["black"] = "#1B1F27",
                ["red"] = "#B8323C",
                ["green"] = "#347026",
                ["yellow"] = "#7D5F17",
                ["blue"] = Rgb.Mix("#2A64B0", accent, 0.3),
                ["purple"] = "#8338A0",
                ["cyan"] = "#1A7380",
                ["white"] = "#6B7280",
                ["brightBlack"] = "#5B6472",
                ["brightRed"] = "#C7423E",
                ["brightGreen"] = "#3E8A2E",
                ["brightYellow"] = "#946D14",
                ["brightBlue"] = Rgb.Mix("#2F6FBF", accent, 0.3),
                ["brightPurple"] = "#9A48B5",
                ["brightCyan"] = "#1F8795",
                ["brightWhite"] = "#8A93A1",
            };
        }
        return new TerminalScheme("LinuXperience " + t.Name, c);
    }
}

/// <summary>Windows Terminal profile identifiers. WSL profile ids are name-based UUIDv5 values.</summary>
public static class WtGuid
{
    public const string WindowsPowerShell = "{61c54bbd-c2c6-5271-96e7-009a87ff44bf}";
    public const string PowerShell7 = "{574e775e-4f2a-5b96-ac1e-a2962a402336}";
    public const string CommandPrompt = "{0caa0dad-35be-5f56-a8ff-afceeeaa6101}";
    private const string WslNamespace = "2bde4a90-d05f-401c-9492-e40884ead1d8";

    /// <summary>RFC 4122 version 5 UUID of a distribution name (UTF-16LE), as Windows Terminal derives WSL profile ids.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Security", "CA5350:Do Not Use Weak Cryptographic Algorithms",
        Justification = "RFC 4122 version 5 UUIDs are defined as SHA-1 name hashes, and Windows Terminal derives WSL profile ids this way. It is an identifier, not a security control.")]
    public static string ForWslDistro(string distroName)
    {
        var ns = Convert.FromHexString(WslNamespace.Replace("-", ""));
        var name = Encoding.Unicode.GetBytes(distroName);
        var data = new byte[ns.Length + name.Length];
        Buffer.BlockCopy(ns, 0, data, 0, ns.Length);
        Buffer.BlockCopy(name, 0, data, ns.Length, name.Length);
        var h = SHA1.HashData(data);
        h[6] = (byte)((h[6] & 0x0F) | 0x50);
        h[8] = (byte)((h[8] & 0x3F) | 0x80);
        var x = Convert.ToHexString(h, 0, 16).ToLowerInvariant();
        return "{" + $"{x[..8]}-{x.Substring(8, 4)}-{x.Substring(12, 4)}-{x.Substring(16, 4)}-{x.Substring(20, 12)}" + "}";
    }
}

/// <summary>How an <see cref="TerminalFragment.Apply"/> call changed the user's folder.</summary>
public enum TerminalApplyKind
{
    /// <summary>No file existed; ours was created.</summary>
    Created,
    /// <summary>Our own, unmodified file was updated in place.</summary>
    Updated,
    /// <summary>A file we did not provably create was there; a verified copy was saved first, then it was replaced.</summary>
    ReplacedExisting,
}

public sealed record TerminalApplyResult(TerminalApplyKind Kind, string? BackupPath);

/// <param name="Changed">True when a file was deleted or put back.</param>
/// <param name="RestoredPrevious">True when a file that existed before LinuXperience was put back.</param>
/// <param name="PreservedCopy">Where a copy of a file the user had edited (or that we could not identify) was kept, if any.</param>
public sealed record TerminalRemoveResult(bool Changed, string Detail, bool RestoredPrevious = false, string? PreservedCopy = null);

/// <summary>What we remember about the fragment so removal can be exact. Lives outside the Windows Terminal folders.</summary>
public sealed class TerminalState
{
    public int SchemaVersion { get; set; } = 1;
    /// <summary>"pending" while an activation is in flight (a crash here is recoverable), "applied" afterwards.</summary>
    public string Status { get; set; } = "applied";
    public string FragmentFile { get; set; } = "";
    /// <summary>True when no file existed before LinuXperience wrote one: removal then deletes it.</summary>
    public bool CreatedByApp { get; set; }
    /// <summary>Name (inside the state folder's backup directory) of the user's original file, if there was one.</summary>
    public string? BackupFile { get; set; }
    public string? BackupSha256 { get; set; }
    /// <summary>SHA-256 of the content we last wrote. A file with a different hash was changed by someone else.</summary>
    public string? AppliedSha256 { get; set; }
    /// <summary>SHA-256 of the content being written while Status is "pending".</summary>
    public string? PendingSha256 { get; set; }
    /// <summary>Copies of other versions we preserved (a file the user edited, or an unidentified file).</summary>
    public List<string> ExtraCopies { get; set; } = new();
    public DateTimeOffset AtUtc { get; set; }
}

/// <summary>
/// A Windows Terminal "fragment extension": a small JSON file in a per-user folder that adds a colour scheme and applies it to
/// existing profiles. The user's own settings.json is never edited.
/// <para>
/// Safety rules: a file that already exists is copied (and the copy verified) before anything is replaced; every write is atomic;
/// what we created is recorded outside the terminal's folders; removal deletes only a file whose hash proves it is the one we wrote,
/// puts a pre-existing file back, and keeps a copy of anything it is not sure about. Nothing is ever deleted on a guess.
/// </para>
/// </summary>
public static class TerminalFragment
{
    public const string FileName = "linuxperience.json";
    public const string AppFolderName = "LinuXperience";
    public const string StateFileName = "terminal-state.json";
    private const string BackupSubDir = "backup";
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private static readonly JsonSerializerOptions StateJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, PropertyNameCaseInsensitive = true };

    public static string Build(ThemeDefinition theme, IEnumerable<string> wslDistros)
    {
        var scheme = TerminalSchemes.Build(theme);
        var schemeJson = new JsonObject { ["name"] = scheme.Name };
        foreach (var (k, v) in scheme.Colors) schemeJson[k] = v;

        var profiles = new JsonArray();
        foreach (var id in new[] { WtGuid.PowerShell7, WtGuid.WindowsPowerShell, WtGuid.CommandPrompt })
            profiles.Add(new JsonObject { ["updates"] = id, ["colorScheme"] = scheme.Name });
        foreach (var distro in wslDistros.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            profiles.Add(new JsonObject { ["updates"] = WtGuid.ForWslDistro(distro.Trim()), ["colorScheme"] = scheme.Name });

        var root = new JsonObject { ["schemes"] = new JsonArray(schemeJson), ["profiles"] = profiles };
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // ------------------------------------------------------------------ apply

    /// <exception cref="ArgumentException">The JSON is invalid or a path is not absolute.</exception>
    /// <exception cref="IOException">The folder or file cannot be written, or is a link. Nothing was changed.</exception>
    /// <exception cref="UnauthorizedAccessException">No permission. Nothing was changed.</exception>
    public static TerminalApplyResult Apply(string fragmentDir, string json, string stateDir)
    {
        RequireAbsolute(fragmentDir, nameof(fragmentDir));
        RequireAbsolute(stateDir, nameof(stateDir));
        try { using var _ = JsonDocument.Parse(json); }
        catch (JsonException ex) { throw new ArgumentException("The terminal style is not valid JSON.", nameof(json), ex); }

        var bytes = Utf8NoBom.GetBytes(json);
        var newHash = FileIntegrity.Sha256Hex(bytes);
        var file = Path.Combine(fragmentDir, FileName);
        RejectLinks(fragmentDir, file);

        var previousState = LoadState(stateDir);
        var state = previousState is null ? new TerminalState() : Clone(previousState);
        state.FragmentFile = file;

        byte[]? existing = File.Exists(file) ? File.ReadAllBytes(file) : null;
        var existingHash = existing is null ? null : FileIntegrity.Sha256Hex(existing);
        TerminalApplyKind kind;
        string? backupPath = null;

        if (existing is null)
        {
            if (previousState is null) { state.CreatedByApp = true; kind = TerminalApplyKind.Created; }
            else kind = TerminalApplyKind.Created;   // our file vanished; whatever we recorded about the user's original stays valid
        }
        else if (previousState is not null &&
                 (FileIntegrity.HexEquals(previousState.AppliedSha256, existingHash) || FileIntegrity.HexEquals(previousState.PendingSha256, existingHash)))
        {
            kind = TerminalApplyKind.Updated;       // provably the file we wrote
        }
        else
        {
            // A file we cannot prove is ours. Preserve it first, verified, before touching anything.
            var legacyOurs = previousState is null && LooksLikeOurFragment(existing);
            var name = (legacyOurs ? "legacy-" : previousState is null ? "original-" : "user-modified-") + Stamp() + ".json";
            backupPath = SaveVerifiedCopy(stateDir, name, existing, existingHash!);
            if (previousState is null && !legacyOurs)
            {
                state.CreatedByApp = false;
                state.BackupFile = name;
                state.BackupSha256 = existingHash;
            }
            else
            {
                if (previousState is null) state.CreatedByApp = true;   // a leftover from LinuXperience 0.7.x
                state.ExtraCopies.Add(name);
            }
            kind = TerminalApplyKind.ReplacedExisting;
        }

        // Intent first: if we crash between here and the final state write, Remove() can still tell what happened.
        state.Status = "pending";
        state.PendingSha256 = newHash;
        state.AtUtc = DateTimeOffset.UtcNow;
        SaveState(stateDir, state);

        try
        {
            AtomicFile.WriteAllBytes(file, bytes);
            if (!FileIntegrity.HexEquals(FileIntegrity.Sha256HexOfFile(file), newHash))
                throw new IOException("The terminal style file did not read back correctly.");
        }
        catch
        {
            // Put things back exactly as they were. The old file is untouched unless the read-back failed.
            try
            {
                if (existing is not null && !FileIntegrity.HexEquals(FileIntegrity.Sha256HexOfFile(file), existingHash)) AtomicFile.WriteAllBytes(file, existing);
            }
            catch (Exception) { /* the verified copy in the state folder still has it */ }
            try
            {
                if (previousState is null) DeleteStateFile(stateDir); else SaveState(stateDir, previousState);
            }
            catch (Exception) { /* leave the pending record; Remove() understands it */ }
            throw;
        }

        state.Status = "applied";
        state.AppliedSha256 = newHash;
        state.PendingSha256 = null;
        SaveState(stateDir, state);
        return new TerminalApplyResult(kind, backupPath);
    }

    // ------------------------------------------------------------------ remove

    /// <summary>
    /// Undoes <see cref="Apply"/>: deletes the file only when its hash proves we wrote it, restores a pre-existing file, and keeps a copy of
    /// anything it cannot identify. Safe to call when nothing was ever applied, and safe to call twice.
    /// </summary>
    public static TerminalRemoveResult Remove(string fragmentDir, string stateDir)
    {
        RequireAbsolute(fragmentDir, nameof(fragmentDir));
        RequireAbsolute(stateDir, nameof(stateDir));
        var file = Path.Combine(fragmentDir, FileName);
        RejectLinks(fragmentDir, file);

        var state = LoadState(stateDir);
        byte[]? current = File.Exists(file) ? File.ReadAllBytes(file) : null;
        var currentHash = current is null ? null : FileIntegrity.Sha256Hex(current);
        var changed = false; var restored = false; string? preserved = null; var detail = "removed";

        if (state is null)
        {
            // Nothing recorded: either never applied, or applied by LinuXperience 0.7.x (which kept no record).
            if (current is null)
            {
                RemoveFolderIfEmpty(fragmentDir);
                return new TerminalRemoveResult(false, "there was none");
            }
            if (!LooksLikeOurFragment(current))
                return new TerminalRemoveResult(false, "left in place: the file does not look like one LinuXperience wrote");
            preserved = SaveVerifiedCopy(stateDir, "legacy-removed-" + Stamp() + ".json", current, currentHash!);
            File.Delete(file);
            changed = true;
            detail = "removed (written by an earlier version; a copy was kept)";
        }
        else if (current is null)
        {
            // Our file is already gone. If it had replaced a user's file, give that file back.
            if (state.BackupFile is not null) { restored = RestoreOriginal(state, stateDir, file); changed = restored; }
            detail = restored ? "the previous file was put back" : "there was none";
        }
        else
        {
            var ours = FileIntegrity.HexEquals(state.AppliedSha256, currentHash) || FileIntegrity.HexEquals(state.PendingSha256, currentHash);
            var isOriginalAgain = state.BackupSha256 is not null && FileIntegrity.HexEquals(state.BackupSha256, currentHash);
            if (isOriginalAgain)
            {
                detail = "the previous file is already in place";   // an interrupted activation never replaced it
            }
            else
            {
                if (!ours)
                {
                    // Edited by someone since we wrote it. Keep their version, then continue as normal.
                    preserved = SaveVerifiedCopy(stateDir, "user-modified-" + Stamp() + ".json", current, currentHash!);
                }
                if (state.BackupFile is not null)
                {
                    restored = RestoreOriginal(state, stateDir, file);
                    changed = restored;
                    if (!restored) return new TerminalRemoveResult(false, "left in place: the saved original could not be verified", false, preserved);
                    detail = "the previous file was put back";
                }
                else
                {
                    File.Delete(file);
                    changed = true;
                    detail = preserved is null ? "removed" : "removed (your edited version was kept)";
                }
            }
        }

        DeleteStateFile(stateDir);
        RemoveFolderIfEmpty(fragmentDir);
        return new TerminalRemoveResult(changed, detail, restored, preserved);
    }

    /// <summary>Removes our own folder only when it is completely empty; a folder holding anyone's files is never touched.</summary>
    private static void RemoveFolderIfEmpty(string dir)
    {
        try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
        catch (IOException) { /* leave it */ }
        catch (UnauthorizedAccessException) { /* leave it */ }
    }

    private static bool RestoreOriginal(TerminalState state, string stateDir, string file)
    {
        var backup = Path.Combine(stateDir, BackupSubDir, state.BackupFile!);
        if (!File.Exists(backup)) return false;
        var bytes = File.ReadAllBytes(backup);
        if (state.BackupSha256 is not null && !FileIntegrity.HexEquals(FileIntegrity.Sha256Hex(bytes), state.BackupSha256)) return false;
        AtomicFile.WriteAllBytes(file, bytes);
        return FileIntegrity.HexEquals(FileIntegrity.Sha256HexOfFile(file), FileIntegrity.Sha256Hex(bytes));
    }

    // ------------------------------------------------------------------ state + helpers

    public static TerminalState? LoadState(string stateDir)
    {
        var path = Path.Combine(stateDir, StateFileName);
        if (!File.Exists(path)) return null;
        try
        {
            var s = JsonSerializer.Deserialize<TerminalState>(File.ReadAllText(path), StateJson);
            if (s is { SchemaVersion: 1 }) { s.ExtraCopies ??= new(); return s; }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { /* handled below */ }
        // Unreadable record: keep it for inspection and carry on as if there were none (removal then only trusts a content match).
        try { File.Move(path, Path.Combine(stateDir, "terminal-state.corrupt-" + Stamp() + ".json"), overwrite: false); } catch (Exception) { }
        return null;
    }

    private static void SaveState(string stateDir, TerminalState state) =>
        AtomicFile.WriteAllText(Path.Combine(stateDir, StateFileName), JsonSerializer.Serialize(state, StateJson));

    private static void DeleteStateFile(string stateDir)
    {
        var path = Path.Combine(stateDir, StateFileName);
        if (File.Exists(path)) File.Delete(path);
    }

    private static TerminalState Clone(TerminalState s) => JsonSerializer.Deserialize<TerminalState>(JsonSerializer.Serialize(s, StateJson), StateJson)!;

    private static string SaveVerifiedCopy(string stateDir, string name, byte[] bytes, string expectedHash)
    {
        var path = Path.Combine(stateDir, BackupSubDir, name);
        AtomicFile.WriteAllBytes(path, bytes);
        if (!FileIntegrity.HexEquals(FileIntegrity.Sha256HexOfFile(path), expectedHash))
            throw new IOException("The safety copy of your Windows Terminal file could not be verified, so nothing was changed.");
        return path;
    }

    private static string Stamp() => DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff");

    private static void RequireAbsolute(string path, string name)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path))
            throw new ArgumentException("A full path is required.", name);
    }

    /// <summary>Never write through a junction or symbolic link: that could change a file somewhere else entirely.</summary>
    private static void RejectLinks(string fragmentDir, string file)
    {
        if (Directory.Exists(fragmentDir) && new DirectoryInfo(fragmentDir).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The Windows Terminal fragment folder is a link, so it was left alone.");
        if (File.Exists(file) && new FileInfo(file).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("The Windows Terminal fragment file is a link, so it was left alone.");
    }

    /// <summary>
    /// True when the bytes have exactly the shape <see cref="Build"/> produces: one "LinuXperience ..." scheme and profile updates that
    /// all use it. Used only for files written by LinuXperience 0.7.x, which kept no record.
    /// </summary>
    public static bool LooksLikeOurFragment(ReadOnlySpan<byte> bytes)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes.ToArray());
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            if (root.EnumerateObject().Any(p => p.Name is not ("schemes" or "profiles"))) return false;
            if (!root.TryGetProperty("schemes", out var schemes) || schemes.ValueKind != JsonValueKind.Array || schemes.GetArrayLength() != 1) return false;
            var name = schemes[0].TryGetProperty("name", out var n) ? n.GetString() : null;
            if (name is null || !name.StartsWith("LinuXperience ", StringComparison.Ordinal)) return false;
            if (!root.TryGetProperty("profiles", out var profiles) || profiles.ValueKind != JsonValueKind.Array) return false;
            foreach (var p in profiles.EnumerateArray())
            {
                if (p.ValueKind != JsonValueKind.Object || p.EnumerateObject().Count() != 2) return false;
                if (!p.TryGetProperty("updates", out _)) return false;
                if (!p.TryGetProperty("colorScheme", out var cs) || cs.GetString() != name) return false;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }
}
