namespace LinuXperience.Core.Instance;

/// <param name="ExePath">Full image path of the process, null when Windows would not tell us (so it cannot be verified).</param>
/// <param name="SameUser">True when the process runs as the current user.</param>
public sealed record ProcessIdentity(string? ExePath, DateTimeOffset? StartTimeUtc, int SessionId, bool SameUser);

/// <summary>The operating-system side of stopping a process, kept behind an interface so the decision logic is testable.</summary>
public interface IProcessInspector
{
    /// <summary>Null when no such process exists.</summary>
    ProcessIdentity? Inspect(int pid);
    /// <summary>Asks the process to exit by itself (the app's own exit event, or closing its windows). True if the request was delivered.</summary>
    bool RequestClose(int pid);
    bool WaitForExit(int pid, TimeSpan timeout);
    /// <summary>Terminates exactly this process id.</summary>
    bool Kill(int pid);
}

public enum StopOutcome { NotRunning, StoppedGracefully, ForceTerminated, RefusedUnverified, Failed }

public sealed record StopResult(StopOutcome Outcome, string Detail)
{
    public bool Ok => Outcome is StopOutcome.NotRunning or StopOutcome.StoppedGracefully or StopOutcome.ForceTerminated;
}

/// <summary>
/// Stops the one verified LinuXperience instance that this installation started. It will not touch a process that merely has the same
/// name: the process id must still belong to the recorded instance, run the installed executable, started at the recorded time, and belong
/// to the current user. Order of events: verify, ask politely, wait, verify again, and only then force-terminate that single process.
/// </summary>
public sealed class InstanceStopper
{
    public static readonly TimeSpan DefaultGracefulTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan StartTimeTolerance = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(3);

    private readonly IProcessInspector _os;
    private readonly string _installedExe;

    public InstanceStopper(IProcessInspector os, string installedExePath)
    {
        _os = os;
        _installedExe = Normalize(installedExePath);
    }

    public StopResult Stop(InstanceRecord? record, TimeSpan gracefulTimeout)
    {
        if (record is null) return new StopResult(StopOutcome.NotRunning, "No running instance is recorded.");
        if (!SamePath(record.ExePath, _installedExe))
            return new StopResult(StopOutcome.RefusedUnverified, "The recorded instance was started from a different copy of LinuXperience, so it was left running.");

        var identity = _os.Inspect(record.Pid);
        if (identity is null) return new StopResult(StopOutcome.NotRunning, "The recorded instance is no longer running.");
        if (Mismatch(record, identity) is { } why) return new StopResult(StopOutcome.RefusedUnverified, why);

        var asked = _os.RequestClose(record.Pid);
        if (_os.WaitForExit(record.Pid, gracefulTimeout))
            return new StopResult(StopOutcome.StoppedGracefully, "LinuXperience closed normally.");

        // It did not exit in time. The id could in theory have been reused in the meantime, so prove identity again before any force.
        var again = _os.Inspect(record.Pid);
        if (again is null) return new StopResult(StopOutcome.StoppedGracefully, "LinuXperience closed normally.");
        if (Mismatch(record, again) is { } why2) return new StopResult(StopOutcome.RefusedUnverified, why2);

        if (!_os.Kill(record.Pid))
            return new StopResult(StopOutcome.Failed, asked ? "LinuXperience did not close and could not be terminated. Close it by hand and try again."
                                                            : "LinuXperience could not be asked to close or terminated. Close it by hand and try again.");
        return _os.WaitForExit(record.Pid, KillWait)
            ? new StopResult(StopOutcome.ForceTerminated, "LinuXperience did not close in time and was ended.")
            : new StopResult(StopOutcome.Failed, "LinuXperience is still running after it was ended. Close it by hand and try again.");
    }

    private string? Mismatch(InstanceRecord record, ProcessIdentity id)
    {
        if (id.ExePath is null) return "Windows would not say which program that process is, so it was left running.";
        if (!SamePath(id.ExePath, _installedExe)) return "That process id now belongs to a different program, so it was left running.";
        if (id.StartTimeUtc is null) return "The start time of that process could not be read, so it was left running.";
        if ((id.StartTimeUtc.Value - record.StartTimeUtc).Duration() > StartTimeTolerance)
            return "That process started at a different time than the recorded instance, so it was left running.";
        if (!id.SameUser) return "That process belongs to a different user, so it was left running.";
        if (id.SessionId != record.SessionId) return "That process is in a different Windows session, so it was left running.";
        return null;
    }

    private static bool SamePath(string a, string b) => string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
    {
        try { return Path.GetFullPath(path).TrimEnd('\\', '/'); }
        catch (Exception) { return path; }
    }
}
