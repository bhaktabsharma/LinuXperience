using System.Globalization;
using System.Windows.Media;
using LinuXperience.Core.Files;

namespace LinuXperience.Shell;

public sealed class FileItem
{
    private readonly IconCache _icons;
    private ImageSource? _icon;
    private bool _iconLoaded;

    public FileEntry Entry { get; }
    public string Name => Entry.Name;
    public bool IsDirectory => Entry.IsDirectory;
    public string SizeText => Entry.IsDirectory ? "" : FormatSize(Entry.Size);
    public string ModifiedText => Entry.ModifiedUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public FileItem(FileEntry entry, IconCache icons)
    {
        Entry = entry;
        _icons = icons;
    }

    /// <summary>Generic icon per file type (fast, no per-file disk access), loaded when the row is first drawn.</summary>
    public ImageSource? Icon
    {
        get
        {
            if (!_iconLoaded)
            {
                _icon = _icons.GetGeneric(Entry.IsDirectory ? "" : System.IO.Path.GetExtension(Entry.Name), Entry.IsDirectory);
                _iconLoaded = true;
            }
            return _icon;
        }
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        var i = 0;
        while (v >= 1024 && i < units.Length - 1) { v /= 1024; i++; }
        return i == 0 ? $"{bytes} B" : $"{v:0.#} {units[i]}";
    }
}
