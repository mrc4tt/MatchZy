using System.Text.Json.Serialization;

namespace MatchZy;

// Live events MatchZy adds on top of Get5's: clutch_started, clutch_ended, bomb_begin_plant,
// bomb_begin_defuse, round_mvp and round_stats. One class serves both event formats: in the Get5
// format the player is the "player" object, in the legacy format the flat player_name /
// player_steamid / player_team fields. The fields of the other format are null and left out.

public abstract class LivePlayerRoundEvent : MatchZyTimedRoundEvent
{
    [JsonPropertyName("player")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Get5PlayerInfo? Player { get; init; }

    [JsonPropertyName("player_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerName { get; init; }

    [JsonPropertyName("player_steamid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerSteamId { get; init; }

    // "CT" | "T"
    [JsonPropertyName("player_team")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerTeam { get; init; }

    protected LivePlayerRoundEvent(string eventName)
        : base(eventName) { }
}

// clutch_started: one player is left alive against 1-5 opponents.
// clutch_ended: that round ended; "won" says whether the clutcher's team took it.
public class ClutchLiveEvent : LivePlayerRoundEvent
{
    [JsonPropertyName("opponents")]
    public int Opponents { get; init; }

    // Only in clutch_ended.
    [JsonPropertyName("won")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Won { get; init; }

    public ClutchLiveEvent(string eventName)
        : base(eventName) { }
}

// bomb_begin_plant / bomb_begin_defuse: a player started planting or defusing.
public class BombBeginLiveEvent : LivePlayerRoundEvent
{
    // "a" | "b" in the Get5 format, "A" | "B" in the legacy format, null when unknown.
    [JsonPropertyName("site")]
    public string? Site { get; init; }

    // Only in bomb_begin_defuse.
    [JsonPropertyName("has_kit")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? HasKit { get; init; }

    // Only in bomb_begin_defuse: milliseconds left on the bomb.
    [JsonPropertyName("bomb_time_remaining")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? BombTimeRemaining { get; init; }

    public BombBeginLiveEvent(string eventName)
        : base(eventName) { }
}

public class RoundMvpLiveEvent : LivePlayerRoundEvent
{
    // The engine's MVP reason code.
    [JsonPropertyName("reason")]
    public int Reason { get; init; }

    public RoundMvpLiveEvent()
        : base("round_mvp") { }
}

public class RoundStatsClutch
{
    [JsonPropertyName("player")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Get5PlayerInfo? Player { get; init; }

    [JsonPropertyName("player_name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerName { get; init; }

    [JsonPropertyName("player_steamid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerSteamId { get; init; }

    [JsonPropertyName("player_team")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PlayerTeam { get; init; }

    [JsonPropertyName("opponents")]
    public int Opponents { get; init; }

    [JsonPropertyName("won")]
    public bool Won { get; init; }
}

public class RoundStatsPlayer
{
    // Get5 format.
    [JsonPropertyName("player")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Get5PlayerInfo? Player { get; init; }

    // Legacy format.
    [JsonPropertyName("name")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; init; }

    [JsonPropertyName("steamid")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? SteamId { get; init; }

    [JsonPropertyName("team")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Team { get; init; }

    [JsonPropertyName("kills")]
    public int Kills { get; init; }

    [JsonPropertyName("headshots")]
    public int Headshots { get; init; }

    [JsonPropertyName("assists")]
    public int Assists { get; init; }

    [JsonPropertyName("damage")]
    public int Damage { get; init; }

    [JsonPropertyName("survived")]
    public bool Survived { get; init; }

    // Died and a teammate killed the killer within the trade window.
    [JsonPropertyName("traded")]
    public bool Traded { get; init; }

    [JsonPropertyName("trade_kills")]
    public int TradeKills { get; init; }

    [JsonPropertyName("opening_kill")]
    public bool OpeningKill { get; init; }

    [JsonPropertyName("opening_death")]
    public bool OpeningDeath { get; init; }

    // Kill, assist, survived or traded this round.
    [JsonPropertyName("kast")]
    public bool Kast { get; init; }
}

// round_stats: what each player did in the round that just ended. Sent right after round_end.
public class RoundStatsLiveEvent : MatchZyTimedRoundEvent
{
    [JsonPropertyName("reason")]
    public int Reason { get; init; }

    [JsonPropertyName("winner")]
    public required Winner Winner { get; init; }

    // Equipment value of each side at the end of freeze time, and the buy type derived from it
    // ("pistol", "eco", "force", "full"). Null when freeze time did not end this round.
    [JsonPropertyName("ct_equipment_value")]
    public int? CtEquipmentValue { get; init; }

    [JsonPropertyName("t_equipment_value")]
    public int? TEquipmentValue { get; init; }

    [JsonPropertyName("ct_buy_type")]
    public string? CtBuyType { get; init; }

    [JsonPropertyName("t_buy_type")]
    public string? TBuyType { get; init; }

    [JsonPropertyName("clutch")]
    public RoundStatsClutch? Clutch { get; init; }

    [JsonPropertyName("players")]
    public required List<RoundStatsPlayer> Players { get; init; }

    public RoundStatsLiveEvent()
        : base("round_stats") { }
}
