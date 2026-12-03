using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LinuXperience.Core.Apps;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Reads the target of a .lnk through the built-in WScript.Shell automation object (late-bound, so there is no fragile COM
/// interface declaration). Create and use it on one thread (the catalog loader uses a dedicated STA thread).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WshShortcutResolver : IShortcutResolver, IDisposable
{
    private object? _shell;
    private bool _unavailable;

    public string? ResolveTarget(string shortcutPath)
    {
        if (_unavailable) return null;
        try
        {
            _shell ??= Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!);
            dynamic shell = _shell!;
            dynamic link = shell.CreateShortcut(shortcutPath);
            string? target = link.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch (COMException)
        {
            return null;                    // this shortcut is unreadable; others may be fine
        }
        catch (Exception)
        {
            _unavailable = _shell is null;  // the automation object itself is missing or blocked: stop trying
            return null;
        }
    }

    public void Dispose()
    {
        if (_shell is not null && Marshal.IsComObject(_shell)) Marshal.FinalReleaseComObject(_shell);
        _shell = null;
    }
}
