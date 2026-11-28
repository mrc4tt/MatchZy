using MatchZy;

namespace MatchZy.Tests;

public class ReadyLogicTests
{
    [Theory]
    [InlineData(5, -1, 0)]  // off
    [InlineData(5, 0, 5)]   // full team
    [InlineData(5, 1, 4)]
    [InlineData(2, 1, 1)]   // wingman
    [InlineData(1, 1, 1)]   // 1v1: never below one
    [InlineData(5, 9, 1)]
    [InlineData(0, 1, 0)]
    public void ReadyFloor(int perTeam, int maxMissing, int expected)
        => Assert.Equal(expected, ReadyLogic.ReadyFloor(perTeam, maxMissing));

    [Theory]
    [InlineData(5, 0, 4, 5)]  // open / bot roster keeps players_per_team
    [InlineData(5, 5, 4, 5)]
    [InlineData(5, 7, 4, 5)]  // roster with subs: players_per_team is the most
    [InlineData(5, 4, 0, 4)]  // no floor: a roster of 4 readies as 4
    [InlineData(5, 3, 0, 3)]
    [InlineData(5, 3, 4, 4)]  // floor 4: a roster of 3 can no longer ready up alone
    [InlineData(5, 3, 5, 5)]
    public void RequiredOnSide(int perTeam, int roster, int floor, int expected)
        => Assert.Equal(expected, ReadyLogic.RequiredOnSide(perTeam, roster, floor));

    [Theory]
    [InlineData(4, 4, 5, 4)]  // 4v4 without rosters: each side needs 4
    [InlineData(4, 5, 5, 5)]  // 4v5: the short side still needs 5
    [InlineData(5, 4, 5, 5)]
    [InlineData(6, 6, 5, 5)]  // never above players_per_team
    [InlineData(0, 0, 5, 0)]  // nobody there: RequiredOnSide keeps players_per_team
    [InlineData(3, 0, 5, 3)]  // against a bot team: the humans on the side
    public void OpenSideSize(int own, int other, int perTeam, int expected)
        => Assert.Equal(expected, ReadyLogic.OpenSideSize(own, other, perTeam));

    [Theory]
    [InlineData(4, 5, 1, true)]
    [InlineData(5, 4, 1, true)]
    [InlineData(3, 4, 1, true)]
    [InlineData(3, 5, 1, false)]   // two short
    [InlineData(3, 5, 2, true)]
    [InlineData(1, 5, -1, true)]   // -1: any difference
    [InlineData(4, 4, 1, false)]   // even sides start at once, no countdown
    [InlineData(0, 1, 1, false)]   // an empty side never starts
    [InlineData(4, 5, 0, false)]   // 0: even teams only
    public void UnevenSides(int side1, int side2, int maxMissing, bool expected)
        => Assert.Equal(expected, ReadyLogic.UnevenSides(side1, side2, maxMissing));

    [Theory]
    [InlineData(4, 4, 1, true)]
    [InlineData(3, 3, 0, true)]
    [InlineData(4, 5, 1, true)]
    [InlineData(4, 5, 0, false)]
    [InlineData(3, 5, 1, false)]
    [InlineData(1, 5, -1, true)]
    [InlineData(0, 4, 1, false)]   // one side empty
    [InlineData(2, 0, -1, false)]
    public void ShortSides(int side1, int side2, int maxMissing, bool expected)
        => Assert.Equal(expected, ReadyLogic.ShortSides(side1, side2, maxMissing));

    [Theory]
    [InlineData(false, 1, 5, 0, 0)]  // not in the match config
    [InlineData(true, 0, 5, 0, 0)]
    [InlineData(true, 1, 5, 0, 1)]   // panel default 1: one ready player is enough
    [InlineData(true, 1, 5, 4, 4)]   // floor 4 lifts it
    [InlineData(true, 3, 5, 4, 4)]
    [InlineData(true, 5, 5, 4, 0)]   // not lower than required: everyone readies
    [InlineData(true, 1, 4, 4, 0)]   // floor reaches required: everyone readies
    public void ConfigMinimum(bool set, int configMin, int required, int floor, int expected)
        => Assert.Equal(expected, ReadyLogic.ConfigMinimum(set, configMin, required, floor));

    [Theory]
    [InlineData(5, 1, 1, 0, 4)]   // forceready_max_missing 1
    [InlineData(5, 1, -1, 0, 1)]  // Get5 rule
    [InlineData(5, 1, -1, 4, 4)]  // ready floor still applies
    [InlineData(5, 1, 2, 4, 4)]   // looser forceready limit cannot undercut the ready floor
    [InlineData(5, 5, 1, 0, 5)]   // match config stricter
    public void ForceReadyMinimum(int perTeam, int configMin, int forceMaxMissing, int floor, int expected)
        => Assert.Equal(expected, ReadyLogic.ForceReadyMinimum(perTeam, configMin, forceMaxMissing, floor));

    [Theory]
    [InlineData(4, 4, 5, 4)]  // 4v4 config without players_per_team
    [InlineData(4, 0, 5, 4)]  // other team open ("any") or bots
    [InlineData(3, 4, 5, 4)]  // one team short: the larger roster sets the size
    [InlineData(7, 6, 5, 5)]  // substitutes: never above the mode default
    [InlineData(0, 0, 5, 5)]  // no rosters
    [InlineData(2, 2, 2, 2)]  // wingman
    [InlineData(3, 3, 2, 2)]
    public void PlayersPerTeamFromRosters(int roster1, int roster2, int modeDefault, int expected)
        => Assert.Equal(expected, ReadyLogic.PlayersPerTeamFromRosters(roster1, roster2, modeDefault));

    [Theory]
    [InlineData(4, 4, 5, 4, 0, true)]   // 4 of 5, all ready, one short is allowed
    [InlineData(4, 3, 5, 4, 0, false)]  // one of the four has not typed .ready
    [InlineData(3, 3, 5, 4, 0, false)]  // two short: .forceready would refuse too
    [InlineData(5, 5, 5, 4, 0, false)]  // complete side: the normal ready check decides
    [InlineData(0, 0, 5, 4, 0, false)]  // nobody on the side
    [InlineData(4, 1, 5, 4, 1, true)]   // matchzy_ready_per_team 1: one ready player confirms
    [InlineData(4, 0, 5, 4, 1, false)]
    [InlineData(1, 1, 2, 1, 0, true)]   // wingman 1v2
    public void ShortSideMayStart(int present, int ready, int required, int forceMinimum, int readyPerTeam, bool expected)
        => Assert.Equal(expected, ReadyLogic.ShortSideMayStart(present, ready, required, forceMinimum, readyPerTeam));
}
