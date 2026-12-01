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
}
