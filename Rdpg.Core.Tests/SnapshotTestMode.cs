namespace Rdpg.Core.Tests;

internal static class SnapshotTestMode
{
    public const string UpdateEnvVar = "RDPG_UPDATE_SNAPSHOTS";

    public static bool ShouldSkipRegularTests()
        => string.Equals(Environment.GetEnvironmentVariable(UpdateEnvVar), "1", StringComparison.Ordinal);
}
