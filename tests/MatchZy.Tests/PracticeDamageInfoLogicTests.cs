using MatchZy;

namespace MatchZy.Tests;

public class PracticeDamageInfoLogicTests
{
    [Fact]
    public void CycleGoesDetailedSimpleOffAndAround()
    {
        Assert.Equal(PracticeDamageInfoMode.Simple, PracticeDamageInfoLogic.Cycle(PracticeDamageInfoMode.Detailed));
        Assert.Equal(PracticeDamageInfoMode.Off, PracticeDamageInfoLogic.Cycle(PracticeDamageInfoMode.Simple));
        Assert.Equal(PracticeDamageInfoMode.Detailed, PracticeDamageInfoLogic.Cycle(PracticeDamageInfoMode.Off));
    }

    [Theory]
    [InlineData("detailed", PracticeDamageInfoMode.Detailed)]
    [InlineData(" FULL ", PracticeDamageInfoMode.Detailed)]
    [InlineData("simple", PracticeDamageInfoMode.Simple)]
    [InlineData("short", PracticeDamageInfoMode.Simple)]
    [InlineData("off", PracticeDamageInfoMode.Off)]
    [InlineData("0", PracticeDamageInfoMode.Off)]
    public void ParsesTheModeNames(string input, PracticeDamageInfoMode expected)
    {
        Assert.True(PracticeDamageInfoLogic.TryParseMode(input, out var mode));
        Assert.Equal(expected, mode);
        // The label of a mode parses back to it.
        Assert.True(PracticeDamageInfoLogic.TryParseMode(PracticeDamageInfoLogic.ModeLabel(mode), out var again));
        Assert.Equal(mode, again);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("verbose")]
    public void RejectsAnythingElse(string? input)
        => Assert.False(PracticeDamageInfoLogic.TryParseMode(input, out _));

    [Fact]
    public void DetailsListHitgroupArmorAndDistanceInMeters()
        => Assert.Equal("head, -12 armor, 25.4 m", PracticeDamageInfoLogic.FormatDetails(1, 12, 1000f));

    [Theory]
    [InlineData(0, 0, null, "")]
    [InlineData(0, 0, 100f, "2.5 m")]
    [InlineData(3, 0, null, "stomach")]
    [InlineData(2, 7, float.NaN, "chest, -7 armor")]
    [InlineData(7, 0, -1f, "right leg")]
    public void DetailsLeaveOutWhatIsNotKnown(int hitgroup, int armor, float? distance, string expected)
        => Assert.Equal(expected, PracticeDamageInfoLogic.FormatDetails(hitgroup, armor, distance));
}
