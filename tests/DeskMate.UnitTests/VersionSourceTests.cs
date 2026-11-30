using Xunit;

namespace DeskMate.UnitTests;

public sealed class VersionSourceTests
{
    [Fact]
    public void AssemblyVersion_MatchesRootVersionFile()
    {
        var versionFilePath = Path.Combine(AppContext.BaseDirectory, "VERSION");
        Assert.True(File.Exists(versionFilePath), "The root VERSION file must be copied to the test output.");

        var expectedVersion = File.ReadAllText(versionFilePath).Trim();
        var actualVersion = typeof(global::DeskMate.App.App).Assembly.GetName().Version?.ToString(3);

        Assert.Equal(expectedVersion, actualVersion);
    }
}
