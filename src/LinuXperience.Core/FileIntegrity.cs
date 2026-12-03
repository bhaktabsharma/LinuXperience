using System.Security.Cryptography;

namespace LinuXperience.Core;

/// <summary>SHA-256 helpers used to prove that a backup or a file we wrote is exactly what we expect.</summary>
public static class FileIntegrity
{
    public static string Sha256Hex(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string Sha256HexOfFile(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    /// <summary>Constant-shape comparison of two hex digests (case-insensitive).</summary>
    public static bool HexEquals(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
