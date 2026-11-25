using System.Reflection;

namespace KakeRank.Data.Helpers;

public static class AppInfo
{
    public const string DisplayName = "KakeRank";

    public static Version Version { get; } =
        Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0);

    // Shown Like The Release Tags, v1.0
    public static string VersionText { get; } = $"{DisplayName} v{Version.ToString(2)}";
}
