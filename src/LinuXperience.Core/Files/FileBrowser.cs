using LinuXperience.Core.Apps;

namespace LinuXperience.Core.Files;

public sealed record FileEntry(string Name, string FullPath, bool IsDirectory, long Size, DateTime ModifiedUtc);
public enum PlaceKind { Home, Desktop, Downloads, Documents, Pictures, Videos, Music, Drive }
public sealed record Place(string Name, string Path, PlaceKind Kind);
public sealed record Crumb(string Name, string Path);

public static class Places
{
    public static IReadOnlyList<Place> Default()
    {
        var list = new List<Place>();
        void Add(string name, string? path, PlaceKind kind)
        {
            if (!string.IsNullOrWhiteSpace(path) && Directory.Exists(path)) list.Add(new Place(name, path, kind));
        }
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Add("Home", home, PlaceKind.Home);
        Add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), PlaceKind.Desktop);
        Add("Downloads", string.IsNullOrEmpty(home) ? null : System.IO.Path.Combine(home, "Downloads"), PlaceKind.Downloads);
        Add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), PlaceKind.Documents);
        Add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), PlaceKind.Pictures);
        Add("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), PlaceKind.Videos);
        Add("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic), PlaceKind.Music);
        try
        {
            foreach (var d in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Local Disk" : d.VolumeLabel;
                list.Add(new Place($"{label} ({d.Name.TrimEnd('\\', '/')})", d.Name, PlaceKind.Drive));
            }
        }
        catch (Exception) { /* a drive that disappears while listing is skipped */ }
        return list;
    }
}

public static class DirectoryLister
{
    public const int MaxEntries = 3000;

    /// <summary>Folders first, then files, each sorted by name. Hidden, system, and dot-prefixed items are skipped unless asked for.</summary>
    public static (IReadOnlyList<FileEntry> Entries, string? Error) List(string dir, bool showHidden)
    {
        try
        {
            var info = new DirectoryInfo(dir);
            if (!info.Exists) return (Array.Empty<FileEntry>(), "This folder no longer exists.");
            var entries = new List<FileEntry>();
            foreach (var fsi in info.EnumerateFileSystemInfos())
            {
                try
                {
                    var attrs = fsi.Attributes;
                    if (!showHidden && ((attrs & (FileAttributes.Hidden | FileAttributes.System)) != 0 || fsi.Name.StartsWith('.'))) continue;
                    var isDir = (attrs & FileAttributes.Directory) != 0;
                    entries.Add(new FileEntry(fsi.Name, fsi.FullName, isDir, isDir ? 0 : (fsi as FileInfo)?.Length ?? 0, fsi.LastWriteTimeUtc));
                    if (entries.Count >= MaxEntries) break;
                }
                catch (Exception) { /* skip an entry that cannot be read */ }
            }
            var sorted = entries.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            return (sorted, entries.Count >= MaxEntries ? $"Showing the first {MaxEntries} items." : null);
        }
        catch (UnauthorizedAccessException) { return (Array.Empty<FileEntry>(), "Access to this folder is denied."); }
        catch (Exception ex) { return (Array.Empty<FileEntry>(), ex.Message); }
    }
}

public static class Breadcrumbs
{
    /// <summary>Splits a Windows or POSIX path into clickable parts ("C:\Users\me" becomes C:\, Users, me).</summary>
    public static IReadOnlyList<Crumb> Build(string path)
    {
        var crumbs = new List<Crumb>();
        if (string.IsNullOrWhiteSpace(path)) return crumbs;

        string root, rest;
        char sep;
        if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':')
        {
            sep = '\\'; root = path[..2] + "\\"; rest = path.Length > 2 ? path[2..] : "";
            crumbs.Add(new Crumb(path[..2], root));
        }
        else if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = path.TrimStart('\\').Split('\\', 3);
            if (parts.Length < 2) return crumbs;
            sep = '\\'; root = @"\\" + parts[0] + "\\" + parts[1] + "\\"; rest = parts.Length > 2 ? parts[2] : "";
            crumbs.Add(new Crumb(@"\\" + parts[0] + "\\" + parts[1], root));
        }
        else if (path.StartsWith('/'))
        {
            sep = '/'; root = "/"; rest = path[1..];
            crumbs.Add(new Crumb("/", "/"));
        }
        else return crumbs;

        var current = root;
        foreach (var part in rest.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries))
        {
            current = current.EndsWith(sep) ? current + part : current + sep + part;
            crumbs.Add(new Crumb(part, current));
        }
        return crumbs;
    }
}

public static class FileSearch
{
    /// <summary>Name search under a folder. Does not follow links, skips folders it cannot read, and stops at <paramref name="max"/> results.</summary>
    public static IReadOnlyList<FileEntry> Search(string root, string query, bool recursive, int max, CancellationToken cancel = default)
    {
        var q = query.Trim();
        var results = new List<FileEntry>();
        if (q.Length == 0 || !Directory.Exists(root)) return results;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint,
            MatchCasing = MatchCasing.CaseInsensitive,
        };
        try
        {
            foreach (var fsi in new DirectoryInfo(root).EnumerateFileSystemInfos("*", options))
            {
                cancel.ThrowIfCancellationRequested();
                if (HasDotSegment(root, fsi.FullName)) continue;
                if (!fsi.Name.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
                var isDir = (fsi.Attributes & FileAttributes.Directory) != 0;
                results.Add(new FileEntry(fsi.Name, fsi.FullName, isDir, isDir ? 0 : (fsi as FileInfo)?.Length ?? 0, fsi.LastWriteTimeUtc));
                if (results.Count >= max) break;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* return what was found */ }
        return results.OrderByDescending(e => e.IsDirectory).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool HasDotSegment(string root, string fullPath)
    {
        var relative = Path.GetRelativePath(root, fullPath);
        foreach (var part in relative.Split(new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar }, StringSplitOptions.RemoveEmptyEntries))
            if (part.StartsWith('.')) return true;
        return false;
    }
}

public static class RecentFiles
{
    /// <summary>Windows' "Recent" shortcuts resolved to existing files, newest first.</summary>
    public static IReadOnlyList<FileEntry> List(string recentDir, IShortcutResolver resolver, int max)
    {
        var result = new List<FileEntry>();
        if (!Directory.Exists(recentDir)) return result;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var lnk in new DirectoryInfo(recentDir).EnumerateFiles("*.lnk").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                string? target;
                try { target = resolver.ResolveTarget(lnk.FullName); } catch (Exception) { continue; }
                if (string.IsNullOrWhiteSpace(target) || !seen.Add(target)) continue;
                var info = new FileInfo(target);
                if (!info.Exists) continue;
                result.Add(new FileEntry(info.Name, info.FullName, false, info.Length, info.LastWriteTimeUtc));
                if (result.Count >= max) break;
            }
        }
        catch (Exception) { /* partial list is fine */ }
        return result;
    }
}

public enum BrowserView { List, Grid }

/// <summary>Navigation state of the file browser window: current folder, back/forward history, view mode, hidden files.</summary>
public sealed class FileBrowserModel
{
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private readonly List<string> _history = new();
    private int _index = -1;

    public string CurrentPath { get; private set; } = "";
    public IReadOnlyList<FileEntry> Entries { get; private set; } = Array.Empty<FileEntry>();
    public string? Message { get; private set; }
    public bool ShowHidden { get; private set; }
    public BrowserView View { get; set; } = BrowserView.List;
    public bool CanGoBack => _index > 0;
    public bool CanGoForward => _index >= 0 && _index < _history.Count - 1;
    public bool CanGoUp => ParentOf(CurrentPath) is not null;
    public IReadOnlyList<Crumb> Crumbs => Breadcrumbs.Build(CurrentPath);

    public bool NavigateTo(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) { Message = "This folder does not exist."; return false; }
        var normalized = NormalizePath(path);
        if (_index >= 0 && string.Equals(_history[_index], normalized, PathComparison)) { Load(normalized); return true; }
        if (_index < _history.Count - 1) _history.RemoveRange(_index + 1, _history.Count - _index - 1);
        _history.Add(normalized);
        _index = _history.Count - 1;
        Load(normalized);
        return true;
    }

    private static string NormalizePath(string path)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)); }
        catch (Exception) { return path; }
    }

    public bool Back() { if (!CanGoBack) return false; _index--; Load(_history[_index]); return true; }
    public bool Forward() { if (!CanGoForward) return false; _index++; Load(_history[_index]); return true; }
    public bool Up() => ParentOf(CurrentPath) is { } parent && NavigateTo(parent);
    public void Refresh() { if (CurrentPath.Length > 0) Load(CurrentPath); }
    public void SetShowHidden(bool value) { ShowHidden = value; Refresh(); }

    /// <summary>Shows search results or recent files in the same list without changing the folder history.</summary>
    public void ShowList(IReadOnlyList<FileEntry> entries, string? message) { Entries = entries; Message = message; }

    private void Load(string path)
    {
        CurrentPath = path;
        (Entries, Message) = DirectoryLister.List(path, ShowHidden);
    }

    public static string? ParentOf(string path)
    {
        var crumbs = Breadcrumbs.Build(path);
        return crumbs.Count >= 2 ? crumbs[^2].Path : null;
    }
}
