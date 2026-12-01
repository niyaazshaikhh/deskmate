using DeskMate.App;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ResponsiveBreakpointsTests
{
    [Theory]
    [InlineData(768d, 432d, true, true, false)]
    [InlineData(879d, 600d, true, true, false)]
    [InlineData(880d, 500d, false, false, false)]
    [InlineData(960d, 499d, true, false, false)]
    [InlineData(960d, 540d, false, false, false)]
    [InlineData(1120d, 630d, false, false, false)]
    [InlineData(1180d, 664d, false, false, true)]
    [InlineData(1440d, 900d, false, false, true)]
    public void Classify_ResolvesCompactCompactWidthAndWideThresholds(
        double width,
        double height,
        bool expectedCompact,
        bool expectedCompactWidth,
        bool expectedWide)
    {
        var state = ResponsiveBreakpoints.Classify(width, height);

        Assert.Equal(expectedCompact, state.IsCompact);
        Assert.Equal(expectedCompactWidth, state.IsCompactWidth);
        Assert.Equal(expectedWide, state.IsWide);
    }

    [Fact]
    public void Classify_HandlesNonFiniteInputsAndMaintainsContentMaxWidth()
    {
        Assert.Equal(default, ResponsiveBreakpoints.Classify(double.NaN, 540d));
        Assert.Equal(default, ResponsiveBreakpoints.Classify(960d, double.PositiveInfinity));
        Assert.Equal(1160d, ResponsiveBreakpoints.ContentMaxWidth);
    }
}
