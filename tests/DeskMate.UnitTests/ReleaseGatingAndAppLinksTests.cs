using DeskMate.App;
using DeskMate.App.Views;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ReleaseGatingAndAppLinksTests
{
    [Fact]
    public void HomeView_BuildFlagMatchesActiveConfiguration()
    {
#if DEBUG
        Assert.True(HomeView.IsDebugBuild);
        Assert.True(HomeView.ShouldShowMockChrome(HomeView.IsDebugBuild));
#else
        Assert.False(HomeView.IsDebugBuild);
        Assert.False(HomeView.ShouldShowMockChrome(HomeView.IsDebugBuild));
#endif
    }

    [Theory]
    [InlineData(SessionState.Idle, "Ctrl + Alt + G", "Start Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Connecting, "Ctrl + Alt + K", "Cancel connection (Ctrl + Alt + K)")]
    [InlineData(SessionState.Active, "Ctrl + Alt + G", "Stop Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Stopping, "Ctrl + Alt + G", "Stopping session…")]
    public void StartSessionToolTip_InRelease_ExcludesMockCopyAndIncludesShortcut(
        SessionState state,
        string shortcut,
        string expectedTooltip)
    {
        var tooltip = HomeView.BuildStartSessionToolTip(state, shortcut, isDebugBuild: false);

        Assert.Equal(expectedTooltip, tooltip);
        Assert.DoesNotContain("mock", tooltip, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void StartSessionToolTip_InDebug_PreservesMockPreviewGuidance()
    {
        var idleTooltip = HomeView.BuildStartSessionToolTip(SessionState.Idle, "Ctrl + Alt + G", isDebugBuild: true);
        var activeTooltip = HomeView.BuildStartSessionToolTip(SessionState.Active, "Ctrl + Alt + G", isDebugBuild: true);

        Assert.Contains("mock", idleTooltip, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("mock", activeTooltip, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(SessionState.Idle, "Ctrl + Alt + G", "Start Session (Ctrl + Alt + G)")]
    [InlineData(SessionState.Connecting, "Ctrl + Alt + G", "Connecting session")]
    [InlineData(SessionState.Active, "Ctrl + Alt + G", "Stop Session, active for 00:05:12")]
    [InlineData(SessionState.Stopping, "Ctrl + Alt + G", "Stopping session")]
    public void StartSessionAccessibleName_InRelease_ExcludesMockCopy(
        SessionState state,
        string shortcut,
        string expectedName)
    {
        var name = HomeView.BuildStartSessionAccessibleName(
            state,
            TimeSpan.FromSeconds(312),
            shortcut,
            isDebugBuild: false);

        Assert.Equal(expectedName, name);
        Assert.DoesNotContain("mock", name, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ResolveEffectiveModelId_UsesSharedModelDirectlyInRelease()
    {
        Assert.Equal(
            "example-a-guided",
            HomeView.ResolveEffectiveModelId("example-a-guided", isDebugBuild: false, mockSelectorIndex: -1, selectedMockModelId: null));
        Assert.Null(
            HomeView.ResolveEffectiveModelId(null, isDebugBuild: false, mockSelectorIndex: 0, selectedMockModelId: "example-a-guided"));

        Assert.Null(
            HomeView.ResolveEffectiveModelId("example-a-guided", isDebugBuild: true, mockSelectorIndex: -1, selectedMockModelId: "example-a-guided"));
        Assert.Equal(
            "example-b-guided",
            HomeView.ResolveEffectiveModelId("example-b-guided", isDebugBuild: true, mockSelectorIndex: 0, selectedMockModelId: "example-a-guided"));
    }

    [Fact]
    public void AppLinks_CentralizesSixValidHttpsDestinations()
    {
        Assert.Equal(6, AppLinks.AllDestinations.Count);
        foreach (var (label, url) in AppLinks.AllDestinations)
        {
            Assert.False(string.IsNullOrWhiteSpace(label));
            Assert.True(Uri.TryCreate(url, UriKind.Absolute, out var uri));
            Assert.Equal(Uri.UriSchemeHttps, uri!.Scheme);
            Assert.True(AppLinks.IsPlaceholderUrl(url));
        }

        Assert.False(AppLinks.IsPlaceholderUrl("https://deskmate.app/download"));
        Assert.False(AppLinks.IsPlaceholderUrl(null));
    }

    [Fact]
    public void AppLinks_FormatsCleanProductionTooltipsAndFeedback()
    {
        var liveToolTip = AppLinks.FormatDestinationToolTip("GitHub", "https://github.com/deskmate-app/deskmate", isDebugBuild: false);
        var liveAccessibleName = AppLinks.FormatDestinationAccessibleName("GitHub", "https://github.com/deskmate-app/deskmate", isDebugBuild: false);
        var releaseFeedback = AppLinks.FormatLinkClickFeedback(AppLinks.WebsiteUrl, isDebugBuild: false);
        var releaseUpdate = AppLinks.FormatUpdateCheckFeedback("v0.1.0", isDebugBuild: false);
        var debugUpdate = AppLinks.FormatUpdateCheckFeedback("v0.1.0", isDebugBuild: true);

        Assert.Equal("Open GitHub (https://github.com/deskmate-app/deskmate)", liveToolTip);
        Assert.Equal("GitHub, opens https://github.com/deskmate-app/deskmate", liveAccessibleName);
        Assert.DoesNotContain("mock", releaseFeedback, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("mock", releaseUpdate, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("Mock check:", debugUpdate, StringComparison.Ordinal);
    }
}
