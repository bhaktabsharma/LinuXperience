using System.Text;

namespace LinuXperience.Core.Logging;

public interface ILog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
}

public sealed class NullLog : ILog
{
    public static readonly NullLog Instance = new();
    public void Info(string message) { }
    public void Warn(string message) { }
    public void Error(string message, Exception? ex = null) { }
}

/// <summary>Small append-only log. Logging must never crash the app, so every IO failure is swallowed.</summary>
public sealed class FileLog : ILog
{
    private const long MaxBytes = 256 * 1024;
    private readonly string _path;
    private readonly object _gate = new();

    public FileLog(string path)
    {
        _path = path;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var info = new FileInfo(path);
            if (info.Exists && info.Length > MaxBytes)
                File.Move(path, path + ".old", overwrite: true);
        }
        catch { /* ignore */ }
    }

    public void Info(string message) => Write("INFO ", message);
    public void Warn(string message) => Write("WARN ", message);
    public void Error(string message, Exception? ex = null) =>
        Write("ERROR", ex is null ? message : message + " | " + ex.GetType().Name + ": " + ex.Message);

    private void Write(string level, string message)
    {
        try
        {
            lock (_gate)
                File.AppendAllText(_path, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level} {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { /* ignore */ }
    }
}
