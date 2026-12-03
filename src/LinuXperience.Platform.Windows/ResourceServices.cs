using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using LinuXperience.Core.Resources;
using ComFileTime = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace LinuXperience.Platform.Windows;

/// <summary>
/// Whole-PC CPU/memory/process count plus LinuXperience's own usage, kept apart. CPU needs two readings, so the first
/// <see cref="Read"/> only records a starting point and returns null.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsResourceSampler
{
    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")] private static extern bool GetSystemTimes(out ComFileTime idle, out ComFileTime kernel, out ComFileTime user);
    [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX status);

    private static ulong Ticks(ComFileTime t) => ((ulong)(uint)t.dwHighDateTime << 32) | (uint)t.dwLowDateTime;

    private readonly string? _appProcessName;
    private (ulong Idle, ulong Kernel, ulong User)? _prevSystem;
    private TimeSpan _prevAppCpu;
    private DateTime _prevWallUtc;

    /// <param name="appProcessName">Process name to measure (e.g. "LinuXperience"), or null for the current process.</param>
    public WindowsResourceSampler(string? appProcessName = null) => _appProcessName = appProcessName;

    public bool AppIsRunning() => _appProcessName is null || Process.GetProcessesByName(_appProcessName).Length > 0;

    public ResourceSample? Read()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;
        var now = DateTime.UtcNow;
        var (appCpu, appMemMb) = AppUsage();
        var sys = (Idle: Ticks(idle), Kernel: Ticks(kernel), User: Ticks(user));

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        var usedMb = GlobalMemoryStatusEx(ref mem) ? (mem.ullTotalPhys - mem.ullAvailPhys) / 1048576.0 : double.NaN;
        var procs = ProcessCount();

        ResourceSample? result = null;
        if (_prevSystem is { } prev && now > _prevWallUtc)
        {
            var sysCpu = CpuMath.SystemCpuPercent(sys.Idle - prev.Idle, sys.Kernel - prev.Kernel, sys.User - prev.User);
            var appPct = CpuMath.ProcessCpuPercent(appCpu - _prevAppCpu, now - _prevWallUtc, Environment.ProcessorCount);
            result = new ResourceSample(new DateTimeOffset(now, TimeSpan.Zero), sysCpu, usedMb, procs, appPct, appMemMb);
        }
        _prevSystem = sys;
        _prevAppCpu = appCpu;
        _prevWallUtc = now;
        return result;
    }

    private (TimeSpan Cpu, double MemMb) AppUsage()
    {
        var cpu = TimeSpan.Zero;
        double mem = 0;
        Process[] list;
        try { list = _appProcessName is null ? new[] { Process.GetCurrentProcess() } : Process.GetProcessesByName(_appProcessName); }
        catch (Exception) { return (cpu, mem); }
        foreach (var p in list)
        {
            try { cpu += p.TotalProcessorTime; mem += p.WorkingSet64 / 1048576.0; }
            catch (Exception) { /* process exited or is protected */ }
            finally { p.Dispose(); }
        }
        return (cpu, mem);
    }

    private static int ProcessCount()
    {
        try
        {
            var all = Process.GetProcesses();
            var n = all.Length;
            foreach (var p in all) p.Dispose();
            return n;
        }
        catch (Exception) { return 0; }
    }
}

/// <summary>Disk writes made by this process, from Windows' own I/O counters (shows how little LinuXperience writes).</summary>
[SupportedOSPlatform("windows")]
public static class SelfIo
{
    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [DllImport("kernel32.dll")] private static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);

    public static (ulong WriteBytes, ulong WriteOps)? Read()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            return GetProcessIoCounters(p.Handle, out var c) ? (c.WriteTransferCount, c.WriteOperationCount) : null;
        }
        catch (Exception) { return null; }
    }
}

/// <summary>Moves memory this process is not using out of its working set. Pages come back on demand if needed.</summary>
[SupportedOSPlatform("windows")]
public static class WorkingSet
{
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);

    public static void Trim()
    {
        try
        {
            using var p = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
        }
        catch (Exception) { /* best effort */ }
    }
}
