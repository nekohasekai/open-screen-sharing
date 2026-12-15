using System.Reflection;

namespace Io.Nekohasekai.ScreenSharing.App;

internal static class AppVersion
{
    public static readonly string Marketing = Metadata("MarketingVersion");
    public static readonly int Build = int.Parse(Metadata("BuildNumber"));

    private static string Metadata(string key) =>
        typeof(AppVersion).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(attribute => attribute.Key == key)
            .Value!;
}
