using System.Reflection;

namespace LinuXperience.Core.Build;

/// <summary>
/// Which kind of build this is. The build writes the channel into the assembly (<c>LinuXperience.BuildChannel</c>, from the MSBuild property
/// <c>LxBuildChannel</c>): "development" by default, "release" only when scripts\build.ps1 -Release produced the build.
/// The channel says how the build was MADE. It is not proof that a copy is signed: a signature is checked with scripts\verify-signatures.ps1
/// (or Windows itself), never assumed from this value. A missing or unrecognised value counts as development, so a mistake can only make
/// a build look less trusted, never more.
/// </summary>
public static class BuildInfo
{
    public const string DevelopmentChannel = "development";
    public const string ReleaseChannel = "release";
    public const string ChannelMetadataKey = "LinuXperience.BuildChannel";

    public static string Channel { get; } = ReadChannel(typeof(BuildInfo).Assembly);

    public static string Version { get; } = typeof(BuildInfo).Assembly.GetName().Version?.ToString(3) ?? "unknown";

    public static bool IsReleaseChannel => Channel == ReleaseChannel;

    /// <summary>One line for the log, for example "LinuXperience 0.8.0 (development build, not a signed release)".</summary>
    public static string Describe() => "LinuXperience " + Version + (IsReleaseChannel
        ? " (release build)"
        : " (development build, not a signed release)");

    /// <summary>Maps the raw metadata value to a channel. Only an exact "release" (any letter case) is a release.</summary>
    public static string ParseChannel(string? raw) =>
        string.Equals(raw?.Trim(), ReleaseChannel, StringComparison.OrdinalIgnoreCase) ? ReleaseChannel : DevelopmentChannel;

    private static string ReadChannel(Assembly assembly)
    {
        foreach (var attribute in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
            if (string.Equals(attribute.Key, ChannelMetadataKey, StringComparison.Ordinal))
                return ParseChannel(attribute.Value);
        return DevelopmentChannel;
    }
}
