using MatchZy;

namespace MatchZy.Tests;

public class PracticeSprayLogicTests
{
    [Theory]
    [InlineData("weapon_ak47", true)]
    [InlineData("m4a1_silencer", true)]
    [InlineData("weapon_knife_t", false)]
    [InlineData("bayonet", false)]
    [InlineData("hegrenade", false)]
    [InlineData("inferno", false)]
    [InlineData("weapon_taser", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void OnlyGunsAreTracked(string? weapon, bool expected)
        => Assert.Equal(expected, PracticeSprayLogic.IsTrackableGun(weapon));

    [Fact]
    public void WeaponFireAndPlayerHurtNamesAreTheSameGun()
        => Assert.Equal(PracticeSprayLogic.NormalizeWeaponName("weapon_AK47 "), PracticeSprayLogic.NormalizeWeaponName("ak47"));

    [Fact]
    public void SummaryOfASprayThatKills()
    {
        var burst = new PracticeSprayBurst();
        for (int i = 0; i < 10; i++)
            burst.RecordShot("weapon_ak47", 1000 + i * 100);
        burst.RecordHit(27, 2, 73, 1000);
        burst.RecordHit(27, 3, 46, 1200);
        burst.RecordHit(20, 5, 26, 1400);
        burst.RecordHit(100, 1, 0, 1700);
        // A hit after the kill (the next bot) does not move the time to kill.
        burst.RecordHit(27, 2, 73, 1900);

        Assert.Equal(700, burst.TimeToKillMs());
        Assert.Equal("ak47: 5/10 hits (50%) | 201 dmg | HS 1, chest 2, stomach 1, limbs 1 | kill in 700 ms",
            PracticeSprayLogic.FormatSummary(burst));
    }

    [Fact]
    public void NoSummaryWhenNothingHit()
    {
        var burst = new PracticeSprayBurst();
        burst.RecordShot("weapon_ak47", 1);
        Assert.Equal("", PracticeSprayLogic.FormatSummary(burst));
        Assert.Null(burst.TimeToKillMs());
    }

    [Fact]
    public void MoreHitsThanShotsCountsTheHitsAsShots()
    {
        // One shotgun shot, five pellets on the bot.
        var burst = new PracticeSprayBurst();
        burst.RecordShot("weapon_nova", 1);
        for (int i = 0; i < 5; i++)
            burst.RecordHit(9, 2, 55 - i * 9, 1);
        Assert.Equal("nova: 5/5 hits (100%) | 45 dmg | chest 5", PracticeSprayLogic.FormatSummary(burst));
    }
}
