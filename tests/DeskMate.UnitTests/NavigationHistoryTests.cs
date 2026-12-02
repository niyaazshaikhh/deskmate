using DeskMate.Application;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class NavigationHistoryTests
{
    [Fact]
    public void StartsWithoutBackOrForwardHistory()
    {
        var history = new NavigationHistory();

        Assert.Null(history.Current);
        Assert.False(history.CanGoBack);
        Assert.False(history.CanGoForward);
        Assert.Null(history.GoBack());
        Assert.Null(history.GoForward());
    }

    [Fact]
    public void NavigateDeduplicatesConsecutiveTabs()
    {
        var history = new NavigationHistory();
        history.Navigate("Home");
        history.Navigate("Model");
        history.Navigate("Model");

        Assert.Equal("Model", history.Current);
        Assert.True(history.CanGoBack);
        Assert.Equal("Home", history.GoBack());
        Assert.False(history.CanGoBack);
    }

    [Fact]
    public void GoBackAndForwardMoveWithinHistory()
    {
        var history = new NavigationHistory();
        history.Navigate("Home");
        history.Navigate("Model");
        history.Navigate("Capture");

        Assert.Equal("Model", history.GoBack());
        Assert.True(history.CanGoForward);
        Assert.Equal("Home", history.GoBack());
        Assert.False(history.CanGoBack);
        Assert.Equal("Model", history.GoForward());
        Assert.Equal("Capture", history.GoForward());
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void NewManualNavigationClearsForwardHistory()
    {
        var history = new NavigationHistory();
        history.Navigate("Home");
        history.Navigate("Model");
        history.Navigate("Capture");
        history.GoBack();

        history.Navigate("Settings");

        Assert.Equal("Settings", history.Current);
        Assert.False(history.CanGoForward);
        Assert.Equal("Model", history.GoBack());
        Assert.Equal("Home", history.GoBack());
        Assert.Equal("Model", history.GoForward());
        Assert.Equal("Settings", history.GoForward());
        Assert.False(history.CanGoForward);
    }

    [Fact]
    public void NavigateRejectsMissingTabName()
    {
        var history = new NavigationHistory();

        Assert.Throws<ArgumentException>(() => history.Navigate(" "));
    }

    [Fact]
    public void Navigate_CapsBackEntriesFifo_PreservingRecentTraversal()
    {
        Assert.Equal(64, NavigationHistory.DefaultMaxBackEntries);
        Assert.Throws<ArgumentOutOfRangeException>(() => new NavigationHistory(0));

        var history = new NavigationHistory();
        for (var i = 0; i < 70; i++)
        {
            history.Navigate($"Tab{i}");
        }

        Assert.Equal("Tab69", history.Current);
        Assert.Equal(64, history.BackCount);
        Assert.Equal(65, history.Count);

        string? oldestReachable = null;
        var backSteps = 0;
        while (history.CanGoBack)
        {
            oldestReachable = history.GoBack();
            backSteps++;
        }

        Assert.Equal(64, backSteps);
        Assert.Equal("Tab5", oldestReachable);
        Assert.False(history.CanGoBack);
        Assert.True(history.CanGoForward);

        for (var i = 0; i < 64; i++)
        {
            Assert.Equal($"Tab{i + 6}", history.GoForward());
        }

        Assert.False(history.CanGoForward);
        Assert.Equal("Tab69", history.Current);
    }
}
