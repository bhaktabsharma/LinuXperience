using System.Globalization;

namespace LinuXperience.Core.Instance;

/// <summary>
/// Compares Windows user identities by the text form of their security identifier (for example "S-1-5-21-111-222-333-1001").
/// Kept free of Windows types so it can be unit-tested anywhere. It fails closed: a missing, empty or malformed SID is never
/// "the same user" as anything, not even as another missing SID.
/// </summary>
public static class UserSid
{
    private const ulong MaxAuthority = (1UL << 48) - 1;   // identifier authority is a 48-bit value
    private const int MaxSubAuthorities = 15;             // Windows allows at most 15

    /// <summary>True for the canonical form S-1-&lt;authority&gt;-&lt;sub-authority&gt;[-...], with every number in range.</summary>
    public static bool IsWellFormed(string? sid)
    {
        if (string.IsNullOrWhiteSpace(sid) || sid.Length > 184) return false;   // 184 = longest possible text form
        var parts = sid.Split('-');
        if (parts.Length is < 4 or > 3 + MaxSubAuthorities) return false;      // S, 1, authority, then 1 to 15 sub-authorities
        if (parts[0] != "S" || parts[1] != "1") return false;
        if (!IsDecimal(parts[2]) || !ulong.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var authority) || authority > MaxAuthority) return false;
        for (var i = 3; i < parts.Length; i++)
            if (!IsDecimal(parts[i]) || !uint.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out _)) return false;
        return true;
    }

    /// <summary>True only when both SIDs are present, well formed and identical.</summary>
    public static bool AreSameUser(string? processUserSid, string? currentUserSid) =>
        IsWellFormed(processUserSid) && IsWellFormed(currentUserSid) &&
        string.Equals(processUserSid, currentUserSid, StringComparison.OrdinalIgnoreCase);

    private static bool IsDecimal(string s)
    {
        if (s.Length == 0) return false;
        foreach (var c in s) if (c is < '0' or > '9') return false;
        return true;
    }
}
