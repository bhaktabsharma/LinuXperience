using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using LinuXperience.Core.Instance;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Windows implementation of <see cref="IProcessInspector"/>. Uses only documented Win32 calls with the minimum access rights
/// (query-limited, synchronize, terminate). It can only ever act on processes the current user is allowed to open.
/// NOTE: written without a Windows machine to run it on; see documentation/UPGRADE_REPORT_V080.md (NOT VERIFIED).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsProcessInspector : IProcessInspector
{
    private const uint ProcessTerminate = 0x0001;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const uint Synchronize = 0x00100000;
    private const uint TokenQuery = 0x0008;
    private const int ErrorInvalidParameter = 87;   // OpenProcess: no process with this id
    private const uint WaitObject0 = 0;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool QueryFullProcessImageNameW(IntPtr process, uint flags, StringBuilder name, ref int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool TerminateProcess(IntPtr process, uint exitCode);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool ProcessIdToSessionId(uint pid, out uint session);
    [DllImport("advapi32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    public ProcessIdentity? Inspect(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation | Synchronize, false, pid);
        if (handle == IntPtr.Zero)
        {
            // No such process: gone. Anything else (typically access denied): it exists but cannot be identified, so it will be refused.
            return Marshal.GetLastWin32Error() == ErrorInvalidParameter ? null : new ProcessIdentity(null, null, -1, false);
        }
        try
        {
            if (WaitForSingleObject(handle, 0) == WaitObject0) return null;   // already exited (a handle can outlive its process)

            string? path = null;
            var size = 1024;
            var sb = new StringBuilder(size);
            if (QueryFullProcessImageNameW(handle, 0, sb, ref size)) path = sb.ToString();

            DateTimeOffset? started = null;
            if (GetProcessTimes(handle, out var creation, out _, out _, out _)) started = new DateTimeOffset(DateTime.FromFileTimeUtc(creation), TimeSpan.Zero);

            var session = ProcessIdToSessionId((uint)pid, out var s) ? (int)s : -1;
            return new ProcessIdentity(path, started, session, IsCurrentUser(handle));
        }
        finally { CloseHandle(handle); }
    }

    public bool RequestClose(int pid)
    {
        try
        {
            // The running app waits on this per-session event; only the same user can open it. .NET 10 has no EventWaitHandle.OpenExisting
            // overload that takes access rights: EventWaitHandleAcl.OpenExisting is the replacement. Modify (EVENT_MODIFY_STATE) is the
            // narrowest right that allows Set(), and no read, delete or full-control right is requested.
            using var exit = EventWaitHandleAcl.OpenExisting(InstanceFile.ExitEventName(pid), EventWaitHandleRights.Modify);
            return exit.Set();
        }
        catch (Exception ex) when (ex is WaitHandleCannotBeOpenedException or UnauthorizedAccessException or IOException) { /* fall back below */ }

        try
        {
            using var p = Process.GetProcessById(pid);
            return p.CloseMainWindow();
        }
        catch (Exception) { return false; }
    }

    public bool WaitForExit(int pid, TimeSpan timeout)
    {
        var handle = OpenProcess(Synchronize, false, pid);
        if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() == ErrorInvalidParameter;   // gone, or cannot tell (then not "exited")
        try
        {
            var ms = (uint)Math.Clamp(timeout.TotalMilliseconds, 0, 120_000);
            return WaitForSingleObject(handle, ms) == WaitObject0;
        }
        finally { CloseHandle(handle); }
    }

    public bool Kill(int pid)
    {
        var handle = OpenProcess(ProcessTerminate, false, pid);
        if (handle == IntPtr.Zero) return false;
        try { return TerminateProcess(handle, 1); }
        finally { CloseHandle(handle); }
    }

    private static bool IsCurrentUser(IntPtr processHandle)
    {
        var token = IntPtr.Zero;
        try
        {
            if (!OpenProcessToken(processHandle, TokenQuery, out token)) return false;
            using var other = new WindowsIdentity(token);
            using var me = WindowsIdentity.GetCurrent();
            // SecurityIdentifier.Equals does not accept null, and either identity can be missing. Compare the validated SID text instead:
            // a missing or malformed SID on either side means "not the same user" (the process is then refused, never ended).
            return UserSid.AreSameUser(other.User?.Value, me.User?.Value);
        }
        catch (Exception) { return false; }
        finally { if (token != IntPtr.Zero) CloseHandle(token); }
    }
}
