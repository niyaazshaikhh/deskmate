using DeskMate.App;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class WindowSizingTests
{
    [Theory]
    [InlineData(1d, 960d, 540d)]
    [InlineData(1.25d, 960d, 540d)]
    [InlineData(1.5d, 1152d, 648d)]
    public void InitialBounds_Fit1280By720AtCommonScaling(double scale, double expectedPhysicalWidth, double expectedPhysicalHeight)
    {
        var bounds = WindowSizing.CalculateInitialBounds(
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: 1280,
            workAreaHeightPixels: 720,
            scalingFactor: scale,
            minWidth: 768,
            minHeight: 432);

        Assert.InRange(Math.Abs(bounds.Width * scale - expectedPhysicalWidth), 0d, 0.001d);
        Assert.InRange(Math.Abs(bounds.Height * scale - expectedPhysicalHeight), 0d, 0.001d);
        Assert.InRange(Math.Abs(bounds.Width / bounds.Height - WindowSizing.AspectRatio), 0d, 0.000001d);
        Assert.True(bounds.Width * scale <= 1280);
        Assert.True(bounds.Height * scale <= 720);
        Assert.InRange(Math.Abs(bounds.PositionX - (1280 - bounds.Width * scale) / 2d), 0d, 1d);
        Assert.InRange(Math.Abs(bounds.PositionY - (720 - bounds.Height * scale) / 2d), 0d, 1d);
        Assert.True(bounds.Width < bounds.MaxWidth);
    }

    [Fact]
    public void InitialBounds_UsesSeventyFivePercentOfStandardUsableAreaAndCentersIt()
    {
        var bounds = WindowSizing.CalculateInitialBounds(
            workAreaX: 100,
            workAreaY: 50,
            workAreaWidthPixels: 1494,
            workAreaHeightPixels: 840,
            scalingFactor: 1,
            minWidth: 768,
            minHeight: 432);

        Assert.Equal(1120d, bounds.Width);
        Assert.Equal(630d, bounds.Height);
        Assert.Equal(287, bounds.PositionX);
        Assert.Equal(155, bounds.PositionY);
        Assert.True(bounds.Width < bounds.MaxWidth);
        Assert.True(bounds.Height < bounds.MaxHeight);
    }

    [Fact]
    public void InitialBounds_MaximumNeverExceedsScaledWorkArea()
    {
        const double scaling = 1.5d;
        const double workAreaWidth = 1280d;
        const double workAreaHeight = 680d;

        var bounds = WindowSizing.CalculateInitialBounds(
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: workAreaWidth,
            workAreaHeightPixels: workAreaHeight,
            scalingFactor: scaling,
            minWidth: 768,
            minHeight: 432);

        Assert.True(bounds.MaxWidth * scaling <= workAreaWidth);
        Assert.True(bounds.MaxHeight * scaling <= workAreaHeight);
        Assert.InRange(Math.Abs(bounds.MaxWidth / bounds.MaxHeight - WindowSizing.AspectRatio), 0d, 0.000001d);
    }

    [Fact]
    public void InitialBounds_RejectsWorkAreaBelowRuntimeMinimum()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => WindowSizing.CalculateInitialBounds(
            workAreaX: 0,
            workAreaY: 0,
            workAreaWidthPixels: 640,
            workAreaHeightPixels: 480,
            scalingFactor: 1,
            minWidth: 768,
            minHeight: 432));
    }

    [Theory]
    [InlineData(true, 1600d, 600d, 1200d, 675d)]
    [InlineData(false, 1100d, 600d, 1066.6666666667d, 600d)]
    [InlineData(true, 500d, 300d, 768d, 432d)]
    public void PreserveAspectRatio_ClampsAndKeepsSixteenByNine(
        bool widthIsDriver,
        double requestedWidth,
        double requestedHeight,
        double expectedWidth,
        double expectedHeight)
    {
        var size = WindowSizing.PreserveAspectRatio(
            requestedWidth,
            requestedHeight,
            widthIsDriver,
            minWidth: 768,
            maxWidth: 1200);

        Assert.InRange(Math.Abs(size.Width - expectedWidth), 0d, 0.00001d);
        Assert.InRange(Math.Abs(size.Height - expectedHeight), 0d, 0.00001d);
        Assert.InRange(Math.Abs(size.Width / size.Height - WindowSizing.AspectRatio), 0d, 0.000001d);
    }
}
