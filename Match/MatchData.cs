using System.Text.Json.Serialization;

namespace MatchZy;

public class Winner
{
    [JsonPropertyName("side")]
    public string Side { get; set; }

    [JsonPropertyName("team")]
    public string Team { get; set; }

    public Winner(string side, string team)
    {
        Side = side;
        Team = team;
    }
}

public class StatsPlayer
{
    [JsonPropertyName("steamid")]
    public required string SteamId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("stats")]
    public required PlayerStats Stats { get; init; }

    // Bots have a made-up steamid (matchzy_stats_include_bots, bot teams); a panel skips them by this.
    [JsonPropertyName("is_bot")]
    public bool IsBot { get; init; }
}

// Referred from PugSharp
public class PlayerStats
{
    [JsonPropertyName("kills")]
    public int Kills { get; set; }

    [JsonPropertyName("deaths")]
    public int Deaths { get; set; }

    [JsonPropertyName("assists")]
    public int Assists { get; set; }

    [JsonPropertyName("flash_assists")]
    public int FlashAssists { get; set; }

    [JsonPropertyName("team_kills")]
    public int TeamKills { get; set; }

    [JsonPropertyName("suicides")]
    public int Suicides { get; set; }

    [JsonPropertyName("damage")]
    public int Damage { get; set; }

    [JsonPropertyName("utility_damage")]
    public int UtilityDamage { get; set; }

    [JsonPropertyName("enemies_flashed")]
    public int EnemiesFlashed { get; set; }

    [JsonPropertyName("friendlies_flashed")]
    public int FriendliesFlashed { get; set; }

    [JsonPropertyName("knife_kills")]
    public int KnifeKills { get; set; }

    [JsonPropertyName("awp_kills")]
    public int AwpKills { get; set; }

    // Enemy kills per weapon; only weapons with at least one kill are listed.
    [JsonPropertyName("weapon_kills")]
    public Dictionary<string, int> WeaponKills { get; set; } = new();

    // weapon_kills summed per weapon type; every type is always present (see WeaponKillLogic.Types).
    [JsonPropertyName("weapon_type_kills")]
    public Dictionary<string, int> WeaponTypeKills { get; set; } = new();

    [JsonPropertyName("headshot_kills")]
    public int HeadshotKills { get; set; }

    [JsonPropertyName("rounds_played")]
    public int RoundsPlayed { get; set; }

    [JsonPropertyName("bomb_defuses")]
    public int BombDefuses { get; set; }

    [JsonPropertyName("bomb_plants")]
    public int BombPlants { get; set; }

    [JsonPropertyName("1k")]
    public int Kills1 { get; set; }

    [JsonPropertyName("2k")]
    public int Kills2 { get; set; }

    [JsonPropertyName("3k")]
    public int Kills3 { get; set; }

    [JsonPropertyName("4k")]
    public int Kills4 { get; set; }

    [JsonPropertyName("5k")]
    public int Kills5 { get; set; }

    [JsonPropertyName("1v1")]
    public int OneV1s { get; set; }

    [JsonPropertyName("1v2")]
    public int OneV2s { get; set; }

    [JsonPropertyName("1v3")]
    public int OneV3s { get; set; }

    [JsonPropertyName("1v4")]
    public int OneV4s { get; set; }

    [JsonPropertyName("1v5")]
    public int OneV5s { get; set; }

    [JsonPropertyName("first_kills_t")]
    public int FirstKillsT { get; set; }

    [JsonPropertyName("first_kills_ct")]
    public int FirstKillsCT { get; set; }

    [JsonPropertyName("first_deaths_t")]
    public int FirstDeathsT { get; set; }

    [JsonPropertyName("first_deaths_ct")]
    public int FirstDeathsCT { get; set; }

    [JsonPropertyName("trade_kills")]
    public int TradeKills { get; set; }

    [JsonPropertyName("kast")]
    public int Kast { get; set; }

    [JsonPropertyName("score")]
    public int Score { get; set; }

    [JsonPropertyName("mvp")]
    public int Mvps { get; set; }

    // ---- MatchZy extras (not in Get5's stats object) ----

    // Clutch situations entered; the "1vN" fields above are the ones won.
    [JsonPropertyName("1v1_attempts")]
    public int OneV1Attempts { get; set; }

    [JsonPropertyName("1v2_attempts")]
    public int OneV2Attempts { get; set; }

    [JsonPropertyName("1v3_attempts")]
    public int OneV3Attempts { get; set; }

    [JsonPropertyName("1v4_attempts")]
    public int OneV4Attempts { get; set; }

    [JsonPropertyName("1v5_attempts")]
    public int OneV5Attempts { get; set; }

    // Deaths a teammate avenged within the trade window.
    [JsonPropertyName("traded_deaths")]
    public int TradedDeaths { get; set; }

    [JsonPropertyName("rounds_survived")]
    public int RoundsSurvived { get; set; }

    [JsonPropertyName("adr")]
    public double Adr { get; set; }

    [JsonPropertyName("hs_percent")]
    public double HsPercent { get; set; }

    // "kast" above is the number of rounds; this is the percentage of the player's rounds.
    [JsonPropertyName("kast_percent")]
    public double KastPercent { get; set; }

    [JsonPropertyName("rating")]
    public double Rating { get; set; }

    [JsonPropertyName("shots_fired")]
    public int ShotsFired { get; set; }

    [JsonPropertyName("shots_on_target")]
    public int ShotsOnTarget { get; set; }

    [JsonPropertyName("accuracy")]
    public double Accuracy { get; set; }

    [JsonPropertyName("he_damage")]
    public int HeDamage { get; set; }

    [JsonPropertyName("fire_damage")]
    public int FireDamage { get; set; }

    // Seconds enemies were blinded by the player's flashbangs.
    [JsonPropertyName("enemy_blind_time")]
    public double EnemyBlindTime { get; set; }

    [JsonPropertyName("grenades_thrown")]
    public Dictionary<string, int> GrenadesThrown { get; set; } = new();

    // The engine's own match counters, as the scoreboard code keeps them.
    [JsonPropertyName("equipment_value")]
    public int EquipmentValue { get; set; }

    [JsonPropertyName("money_saved")]
    public int MoneySaved { get; set; }

    [JsonPropertyName("cash_earned")]
    public int CashEarned { get; set; }

    [JsonPropertyName("kill_reward")]
    public int KillReward { get; set; }

    [JsonPropertyName("live_time")]
    public int LiveTime { get; set; }
}

public class MatchZyTeamWrapper
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; }

    public MatchZyTeamWrapper(string id, string name)
    {
        Id = id;
        Name = name;
    }
}

public class MatchZyStatsTeam : MatchZyTeamWrapper
{
    [JsonPropertyName("series_score")]
    public int SeriesScore { get; set; }

    [JsonPropertyName("score")]
    public int Score { get; set; }

    [JsonPropertyName("score_ct")]
    public int ScoreCT { get; set; }

    [JsonPropertyName("score_t")]
    public int ScoreT { get; set; }

    [JsonPropertyName("players")]
    public List<StatsPlayer> Players { get; set; }

    // Get5: "ct" / "t", null when not known.
    [JsonPropertyName("side")]
    public string? Side { get; set; }

    [JsonPropertyName("starting_side")]
    public string? StartingSide { get; set; }

    public MatchZyStatsTeam(string id, string name, int seriesScore, int score, int scoreCt, int scoreT, List<StatsPlayer> players)
        : base(id, name)
    {
        SeriesScore = seriesScore;
        Score = score;
        ScoreCT = scoreCt;
        ScoreT = scoreT;
        Players = players;
    }
}
