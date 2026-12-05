using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy;

/// <summary>
/// Advanced statistics tracking for HLTV-style stats
/// Tracks: KAST, Opening Duels, Trade Kills, Clutches
/// </summary>
public partial class MatchZy
{
    // ═══════════════════════════════════════════════════════════════════
    // Per-round tracking data
    // ═══════════════════════════════════════════════════════════════════

    // Track if this is the first kill of the round
    private bool roundFirstKillOccurred = false;

    // Track deaths this round with timestamp for trade kill detection
    private List<RoundDeath> roundDeaths = new List<RoundDeath>();

    // Track per-player round stats for KAST calculation
    private Dictionary<ulong, PlayerRoundStats> playerRoundStats = new Dictionary<ulong, PlayerRoundStats>();

    // Track alive players per team for clutch detection
    private int aliveT = 0;
    private int aliveCT = 0;
    private bool clutchInProgress = false;
    private ulong? clutchPlayer = null;
    private int clutchOpponents = 0;

    // Advanced stats storage (persists across rounds)
    private Dictionary<ulong, AdvancedPlayerStats> advancedStats = new Dictionary<ulong, AdvancedPlayerStats>();

    // Total rounds played (for percentage calculations)
    private int totalRoundsPlayed = 0;

    // ═══════════════════════════════════════════════════════════════════
    // Data structures
    // ═══════════════════════════════════════════════════════════════════

    private class RoundDeath
    {
        public ulong VictimSteamId { get; set; }
        public ulong? KillerSteamId { get; set; }
        public CsTeam VictimTeam { get; set; }
        public DateTime Time { get; set; }
        public bool WasTraded { get; set; } = false;
    }

    private class PlayerRoundStats
    {
        public bool GotKill { get; set; } = false;
        public int Kills { get; set; } = 0; // enemy kills this round (for 1k rounds)
        public bool GotAssist { get; set; } = false;
        public bool Survived { get; set; } = true; // Assume alive until death
        public bool WasTraded { get; set; } = false;
        public bool WasOpeningKill { get; set; } = false;
        public bool WasOpeningDeath { get; set; } = false;

        // For the round_stats event only.
        public int Headshots { get; set; } = 0;
        public int Assists { get; set; } = 0;
        public int TradeKills { get; set; } = 0;
        public int Damage { get; set; } = 0; // health taken off enemies
        // Who this was at round start: the player may have left by the time the round ends.
        public Get5PlayerInfo? Info { get; set; }
        public string LegacySteamId { get; set; } = "";
        public string LegacyTeam { get; set; } = "";
    }

    public class AdvancedPlayerStats
    {
        public int RoundsPlayed { get; set; } = 0;
        public int KastRounds { get; set; } = 0; // Rounds with K/A/S/T
        public int OpeningKills { get; set; } = 0;
        public int OpeningDeaths { get; set; } = 0;
        public int TradeKills { get; set; } = 0;
        public int TradedDeaths { get; set; } = 0; // Deaths that were traded by teammate

        // Per-side opening duels (the side the player was on when it happened)
        public int FirstKillsT { get; set; } = 0;
        public int FirstKillsCT { get; set; } = 0;
        public int FirstDeathsT { get; set; } = 0;
        public int FirstDeathsCT { get; set; } = 0;

        // Counters the engine's MatchStats does not provide
        public int TeamKills { get; set; } = 0;
        public int Suicides { get; set; } = 0;
        public int KnifeKills { get; set; } = 0;
        // Enemy kills per weapon, keyed by WeaponKillLogic.Key ("ak47", "awp", "knife", ...).
        // Needs the setter: the round backup snapshot is read back with System.Text.Json, which
        // leaves a get-only property empty.
        public Dictionary<string, int> WeaponKills { get; set; } = new();
        public int FlashAssists { get; set; } = 0;
        public int FriendliesFlashed { get; set; } = 0;
        public int BombPlants { get; set; } = 0;
        public int BombDefuses { get; set; } = 0;
        public int Kills1 { get; set; } = 0; // rounds with exactly one kill (Get5 "1k")
        public int RoundsSurvived { get; set; } = 0;
        // Health taken off enemies with HE grenades and with fire (molotov / incendiary).
        public int HeDamage { get; set; } = 0;
        public int FireDamage { get; set; } = 0;
        // Seconds enemies were blinded by this player's flashbangs.
        public double EnemyBlindTime { get; set; } = 0;
        // Grenades thrown per type ("flashbang", "smokegrenade", "hegrenade", "molotov",
        // "incgrenade", "decoy"). Needs the setter, like WeaponKills.
        public Dictionary<string, int> GrenadesThrown { get; set; } = new();

        // Clutch stats
        public int Clutch1v1Attempts { get; set; } = 0;
        public int Clutch1v1Wins { get; set; } = 0;
        public int Clutch1v2Attempts { get; set; } = 0;
        public int Clutch1v2Wins { get; set; } = 0;
        public int Clutch1v3Attempts { get; set; } = 0;
        public int Clutch1v3Wins { get; set; } = 0;
        public int Clutch1v4Attempts { get; set; } = 0;
        public int Clutch1v4Wins { get; set; } = 0;
        public int Clutch1v5Attempts { get; set; } = 0;
        public int Clutch1v5Wins { get; set; } = 0;

        public double KastPercentage => RoundsPlayed > 0 ? (double)KastRounds / RoundsPlayed * 100 : 0;
    }

    // ═══════════════════════════════════════════════════════════════════
    // Round lifecycle handlers
    // ═══════════════════════════════════════════════════════════════════

    // Bots get advanced stats only when they are stat players (matchzy_stats_include_bots, or a bot
    // team), the same rule StatsPlayers() applies. Either way a bot still takes part in the round:
    // its death can be the opening duel or a trade, and it counts as a living player for clutches.
    private bool TracksAdvancedStats(CCSPlayerController player)
    {
        return !player.IsBot || statsIncludeBots.Value || HasBotTeam();
    }

    // Bots have SteamID 0; key them like the rest of the stats code so each bot keeps its own row.
    private static ulong AdvancedStatsKey(CCSPlayerController player)
    {
        return player.IsBot ? BotStatsId(player.PlayerName) : player.SteamID;
    }

    private void OnAdvancedStatsRoundStart()
    {
        if (!isMatchLive)
            return;

        // Reset per-round tracking
        roundFirstKillOccurred = false;
        roundDeaths.Clear();
        playerRoundStats.Clear();
        clutchInProgress = false;
        clutchPlayer = null;
        clutchOpponents = 0;
        ResetRoundStatsEventState();

        // Initialize round stats for all players
        foreach (var player in Utilities.GetPlayers())
        {
            // Only players on a side; spectators and coaches are not part of the round.
            if (player == null || !player.IsValid || player.IsHLTV || player.TeamNum is not (2 or 3) || IsMatchCoach(player))
                continue;
            if (!TracksAdvancedStats(player))
                continue;
            var steamId = AdvancedStatsKey(player);

            playerRoundStats[steamId] = new PlayerRoundStats
            {
                Info = Get5Player(player),
                LegacySteamId = player.SteamID.ToString(),
                LegacyTeam = GetTeamSide(player),
            };

            // Ensure advanced stats entry exists
            if (!advancedStats.ContainsKey(steamId))
            {
                advancedStats[steamId] = new AdvancedPlayerStats();
            }
        }

        // Count alive players
        UpdateAliveCounts();
    }

    private void OnAdvancedStatsRoundEnd(CsTeam winnerTeam)
    {
        // A round restore loading: the stats were just put back to the restored round's start.
        if (!isMatchLive || isRoundRestoring)
            return;

        totalRoundsPlayed++;

        // Process clutch result if one was in progress
        if (clutchInProgress && clutchPlayer.HasValue)
        {
            ProcessClutchResult(winnerTeam);
        }

        // Calculate KAST for each player
        foreach (var kvp in playerRoundStats)
        {
            var steamId = kvp.Key;
            var roundStats = kvp.Value;

            if (!advancedStats.ContainsKey(steamId))
            {
                advancedStats[steamId] = new AdvancedPlayerStats();
            }

            var stats = advancedStats[steamId];
            stats.RoundsPlayed++;

            // KAST: Kill OR Assist OR Survived OR Traded
            bool kast = roundStats.GotKill || roundStats.GotAssist || roundStats.Survived || roundStats.WasTraded;
            if (kast)
            {
                stats.KastRounds++;
            }

            if (roundStats.Kills == 1)
            {
                stats.Kills1++;
            }
            if (roundStats.Survived)
            {
                stats.RoundsSurvived++;
            }

            // Opening stats
            if (roundStats.WasOpeningKill)
            {
                stats.OpeningKills++;
            }
            if (roundStats.WasOpeningDeath)
            {
                stats.OpeningDeaths++;
            }
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    // Kill event handler (call this from EventPlayerDeath)
    // ═══════════════════════════════════════════════════════════════════

    private AdvancedPlayerStats AdvancedStatsFor(ulong steamId)
    {
        if (!advancedStats.TryGetValue(steamId, out var stats))
        {
            stats = new AdvancedPlayerStats();
            advancedStats[steamId] = stats;
        }
        return stats;
    }

    // Bomb plant/defuse and team-flash counters for the stats events. Stat players only, live match
    // only, like the rest of the advanced stats.
    private void OnAdvancedStatsBombPlanted(CCSPlayerController? player)
    {
        if (isMatchLive && player != null && player.IsValid && TracksAdvancedStats(player))
            AdvancedStatsFor(AdvancedStatsKey(player)).BombPlants++;
    }

    private void OnAdvancedStatsBombDefused(CCSPlayerController? player)
    {
        if (isMatchLive && player != null && player.IsValid && TracksAdvancedStats(player))
            AdvancedStatsFor(AdvancedStatsKey(player)).BombDefuses++;
    }

    private void OnAdvancedStatsPlayerBlind(CCSPlayerController? victim, CCSPlayerController? attacker, float duration)
    {
        if (!isMatchLive || duration <= 0f || IsGoingLiveRestartPending())
            return;
        if (victim == null || !victim.IsValid || attacker == null || !attacker.IsValid || !TracksAdvancedStats(attacker))
            return;
        if (attacker != victim && attacker.TeamNum == victim.TeamNum)
            AdvancedStatsFor(AdvancedStatsKey(attacker)).FriendliesFlashed++;
        // Only a victim playing on a side: a spectator or coach is not an enemy.
        else if (attacker.TeamNum != victim.TeamNum && victim.TeamNum is (2 or 3) && attacker.TeamNum is (2 or 3) && !IsMatchCoach(victim))
            AdvancedStatsFor(AdvancedStatsKey(attacker)).EnemyBlindTime += duration;
    }

    // Health each player has left this round, to cap the damage player_hurt reports at what the
    // hit really took (see StatsMathLogic.EffectiveDamage). Cleared at round start.
    private readonly Dictionary<ulong, int> roundHealthLeft = new();

    private void OnAdvancedStatsPlayerHurt(CCSPlayerController? victim, CCSPlayerController? attacker, string weapon, int damage, int healthAfter)
    {
        if (!isMatchLive || IsGoingLiveRestartPending())
            return;
        if (victim == null || !victim.IsValid || IsMatchCoach(victim))
            return;

        ulong victimKey = AdvancedStatsKey(victim);
        int before = roundHealthLeft.TryGetValue(victimKey, out int left) ? left : 100;
        roundHealthLeft[victimKey] = Math.Max(0, healthAfter);
        int dealt = StatsMathLogic.EffectiveDamage(damage, before);
        if (dealt <= 0)
            return;

        // Enemy damage only, like the engine's damage counter.
        if (attacker == null || !attacker.IsValid || attacker == victim || attacker.TeamNum == victim.TeamNum)
            return;
        if (!TracksAdvancedStats(attacker))
            return;

        ulong attackerKey = AdvancedStatsKey(attacker);
        if (playerRoundStats.TryGetValue(attackerKey, out var roundStats))
            roundStats.Damage += dealt;

        string key = WeaponKillLogic.Key(weapon) ?? "";
        if (key == "hegrenade")
            AdvancedStatsFor(attackerKey).HeDamage += dealt;
        else if (key == "inferno")
            AdvancedStatsFor(attackerKey).FireDamage += dealt;
    }

    private void OnAdvancedStatsGrenadeThrown(CCSPlayerController? player, string weapon)
    {
        if (!isMatchLive || IsGoingLiveRestartPending())
            return;
        if (player == null || !player.IsValid || IsMatchCoach(player) || !TracksAdvancedStats(player))
            return;
        if (WeaponKillLogic.Key(weapon) is not string key)
            return;
        var thrown = AdvancedStatsFor(AdvancedStatsKey(player)).GrenadesThrown;
        thrown[key] = thrown.GetValueOrDefault(key) + 1;
    }

    // Set by OnAdvancedStatsPlayerDeath for the death it just processed; read by the player_kill
    // event handler, which is registered after it and runs for the same player_death.
    private bool lastDeathWasTradeKill = false;

    public void OnAdvancedStatsPlayerDeath(CCSPlayerController? victim, CCSPlayerController? attacker, CCSPlayerController? assister, string weapon = "", bool assistedFlash = false, bool headshot = false)
    {
        lastDeathWasTradeKill = false;
        // A bot victim is NOT skipped even when bots are not stat players: its death still decides
        // the opening duel and can be a trade, and the human who killed it is owed the K in KAST.
        // Only the bot's own counters are gated on victimTracked below.
        if (!isMatchLive || victim == null || !victim.IsValid)
            return;
        // Warmup or side selection players are still alive in the second before the going-live
        // restart, which wipes the scoreboard: a kill there is not a kill of the match.
        if (IsGoingLiveRestartPending())
            return;
        // The coach's end-of-freezetime suicide would otherwise be the first death of every round
        // and take the opening duel away from the real players.
        if (IsMatchCoach(victim))
            return;

        var victimSteamId = AdvancedStatsKey(victim);
        bool victimTracked = TracksAdvancedStats(victim);
        var victimTeam = (CsTeam)victim.TeamNum;

        bool attackerValid = attacker != null && attacker.IsValid;
        bool isSuicide = !attackerValid || attacker == victim;
        bool isTeamKill = !isSuicide && attacker!.TeamNum == victim.TeamNum;
        bool attackerTracked = attackerValid && TracksAdvancedStats(attacker!);

        if (isSuicide)
        {
            // World damage / fall / bomb has no attacker; only an explicit self-kill is a suicide.
            if (attackerValid && victimTracked)
                AdvancedStatsFor(victimSteamId).Suicides++;
        }
        else if (isTeamKill)
        {
            if (attackerTracked)
                AdvancedStatsFor(AdvancedStatsKey(attacker!)).TeamKills++;
        }
        else if (attackerTracked && (weapon.Contains("knife", StringComparison.OrdinalIgnoreCase) || weapon.Contains("bayonet", StringComparison.OrdinalIgnoreCase)))
        {
            AdvancedStatsFor(AdvancedStatsKey(attacker!)).KnifeKills++;
        }

        // Enemy kills only: a team kill or suicide is not a kill with the weapon.
        if (!isSuicide && !isTeamKill && attackerTracked && WeaponKillLogic.Key(weapon) is string weaponKey)
        {
            var weaponKills = AdvancedStatsFor(AdvancedStatsKey(attacker!)).WeaponKills;
            weaponKills[weaponKey] = weaponKills.GetValueOrDefault(weaponKey) + 1;
        }

        if (assistedFlash && !isTeamKill && assister != null && assister.IsValid && TracksAdvancedStats(assister) && assister.TeamNum != victim.TeamNum)
            AdvancedStatsFor(AdvancedStatsKey(assister)).FlashAssists++;

        // Mark player as dead this round
        if (playerRoundStats.TryGetValue(victimSteamId, out var victimRoundStats))
        {
            victimRoundStats.Survived = false;
        }

        // Track the death
        var death = new RoundDeath
        {
            VictimSteamId = victimSteamId,
            // Only a kill on an enemy counts as the killer's: a suicide used to credit the victim
            // with a kill (KAST "K" for dying), and a team kill counted as an opening/trade kill.
            // A bot killer is recorded too (by its stats key) so killing it back is a trade; it is
            // only credited below when bots are stat players.
            KillerSteamId = !isSuicide && !isTeamKill ? AdvancedStatsKey(attacker!) : null,
            VictimTeam = victimTeam,
            Time = DateTime.UtcNow,
        };

        // ─────────────────────────────────────────────────────────────────
        // Opening kill/death detection
        // ─────────────────────────────────────────────────────────────────
        if (!roundFirstKillOccurred)
        {
            roundFirstKillOccurred = true;

            // Mark opening death
            if (playerRoundStats.TryGetValue(victimSteamId, out var vrs))
            {
                vrs.WasOpeningDeath = true;
            }
            if (victimTracked && victimTeam == CsTeam.Terrorist)
                AdvancedStatsFor(victimSteamId).FirstDeathsT++;
            else if (victimTracked && victimTeam == CsTeam.CounterTerrorist)
                AdvancedStatsFor(victimSteamId).FirstDeathsCT++;

            // Mark opening kill
            if (death.KillerSteamId.HasValue && playerRoundStats.TryGetValue(death.KillerSteamId.Value, out var krs))
            {
                krs.WasOpeningKill = true;
            }
            if (death.KillerSteamId.HasValue && attackerTracked)
            {
                // The killer is on the other side of the victim.
                if (victimTeam == CsTeam.CounterTerrorist)
                    AdvancedStatsFor(death.KillerSteamId.Value).FirstKillsT++;
                else if (victimTeam == CsTeam.Terrorist)
                    AdvancedStatsFor(death.KillerSteamId.Value).FirstKillsCT++;
            }
        }

        // ─────────────────────────────────────────────────────────────────
        // Trade kill detection (kill within 5 seconds of teammate death)
        // ─────────────────────────────────────────────────────────────────
        if (death.KillerSteamId.HasValue)
        {
            var killerSteamId = death.KillerSteamId.Value;
            var killerTeam = victimTeam == CsTeam.Terrorist ? CsTeam.CounterTerrorist : CsTeam.Terrorist;

            // Check if this kill avenges a recent teammate death.
            // Perf: manual scan for the first match instead of .Where().ToList()
            // + .Any() + .First() - this runs on every death (~10x/round) and the
            // LINQ chain allocated a closure + List each call.
            var now = DateTime.UtcNow;
            RoundDeath? tradedDeath = null;
            foreach (var d in roundDeaths)
            {
                if (
                    d.VictimTeam == killerTeam
                    && d.KillerSteamId == victimSteamId // the person who just died killed our teammate
                    && !d.WasTraded
                    && (now - d.Time).TotalSeconds <= 5
                )
                {
                    tradedDeath = d;
                    break;
                }
            }

            if (tradedDeath != null)
            {
                // This is a trade kill!
                tradedDeath.WasTraded = true;
                lastDeathWasTradeKill = true;

                // Mark the killer's trade kill stat
                if (attackerTracked)
                    AdvancedStatsFor(killerSteamId).TradeKills++;

                // Mark the traded player's round stats
                if (playerRoundStats.TryGetValue(killerSteamId, out var traderRoundStats))
                    traderRoundStats.TradeKills++;
                if (playerRoundStats.TryGetValue(tradedDeath.VictimSteamId, out var tradedPlayerStats))
                {
                    tradedPlayerStats.WasTraded = true;
                }

                // Update their traded deaths count
                if (advancedStats.TryGetValue(tradedDeath.VictimSteamId, out var tradedStats))
                {
                    tradedStats.TradedDeaths++;
                }
            }

            // Mark that killer got a kill this round
            if (playerRoundStats.TryGetValue(killerSteamId, out var killerRoundStats))
            {
                killerRoundStats.GotKill = true;
                killerRoundStats.Kills++;
                if (headshot)
                    killerRoundStats.Headshots++;
            }
        }

        // ─────────────────────────────────────────────────────────────────
        // Assist tracking
        // ─────────────────────────────────────────────────────────────────
        if (assister != null && assister.IsValid)
        {
            if (playerRoundStats.TryGetValue(AdvancedStatsKey(assister), out var assisterRoundStats))
            {
                assisterRoundStats.GotAssist = true;
                assisterRoundStats.Assists++;
            }
        }

        // Add death to round deaths list
        roundDeaths.Add(death);

        // Update alive counts and check for clutch
        UpdateAliveCounts();
        CheckClutchSituation(victimTeam);
    }

    // ═══════════════════════════════════════════════════════════════════
    // Clutch detection
    // ═══════════════════════════════════════════════════════════════════

    private void UpdateAliveCounts()
    {
        aliveT = 0;
        aliveCT = 0;

        // Perf: iterate the cached playerData dict instead of Utilities.GetPlayers()
        // - this runs on every player death during live matches (~10x/round), and
        // GetPlayers() allocates a List + crosses the native boundary each call.
        foreach (var player in playerData.Values)
        {
            if (player == null || !player.IsValid || player.IsBot)
                continue;
            var pawn = player.PlayerPawn?.Value;
            if (pawn == null || pawn.Health <= 0)
                continue;

            var team = player.TeamNum;
            if (team == (int)CsTeam.Terrorist)
                aliveT++;
            else if (team == (int)CsTeam.CounterTerrorist)
                aliveCT++;
        }

        // Bots are not in playerData, but a living bot is still an opponent (or a teammate): leaving
        // them out reported a 1v1 against a full bot side, or a "clutch" with a bot still alive.
        foreach (var bot in Utilities.GetPlayers())
        {
            if (bot == null || !bot.IsValid || !bot.IsBot || bot.IsHLTV)
                continue;
            var pawn = bot.PlayerPawn?.Value;
            if (pawn == null || pawn.Health <= 0)
                continue;

            if (bot.TeamNum == (int)CsTeam.Terrorist)
                aliveT++;
            else if (bot.TeamNum == (int)CsTeam.CounterTerrorist)
                aliveCT++;
        }
    }

    private void CheckClutchSituation(CsTeam victimTeam)
    {
        // A clutch begins when one team has exactly 1 player and the other has more
        if (clutchInProgress)
            return; // Already tracking a clutch

        CCSPlayerController? clutcher = null;
        int opponents = 0;

        if (aliveT == 1 && aliveCT > 0)
        {
            // T is clutching
            clutcher = Utilities.GetPlayers().FirstOrDefault(p => p != null && p.IsValid && !p.IsHLTV && TracksAdvancedStats(p) && !IsMatchCoach(p) && p.TeamNum == (int)CsTeam.Terrorist && p.PlayerPawn?.Value != null && p.PlayerPawn.Value.Health > 0);
            opponents = aliveCT;
        }
        else if (aliveCT == 1 && aliveT > 0)
        {
            // CT is clutching
            clutcher = Utilities.GetPlayers().FirstOrDefault(p => p != null && p.IsValid && !p.IsHLTV && TracksAdvancedStats(p) && !IsMatchCoach(p) && p.TeamNum == (int)CsTeam.CounterTerrorist && p.PlayerPawn?.Value != null && p.PlayerPawn.Value.Health > 0);
            opponents = aliveT;
        }

        if (clutcher != null && opponents >= 1 && opponents <= 5)
        {
            clutchInProgress = true;
            clutchPlayer = AdvancedStatsKey(clutcher);
            clutchOpponents = opponents;

            // Record clutch attempt
            var stats = AdvancedStatsFor(clutchPlayer.Value);
            switch (opponents)
            {
                case 1:
                    stats.Clutch1v1Attempts++;
                    break;
                case 2:
                    stats.Clutch1v2Attempts++;
                    break;
                case 3:
                    stats.Clutch1v3Attempts++;
                    break;
                case 4:
                    stats.Clutch1v4Attempts++;
                    break;
                case 5:
                    stats.Clutch1v5Attempts++;
                    break;
            }

            SendClutchStartedEvent(clutcher, opponents);
        }
    }

    private void ProcessClutchResult(CsTeam winnerTeam)
    {
        if (!clutchPlayer.HasValue || !advancedStats.ContainsKey(clutchPlayer.Value))
            return;

        var clutcherPlayer = Utilities.GetPlayers().FirstOrDefault(p => p != null && p.IsValid && !p.IsHLTV && AdvancedStatsKey(p) == clutchPlayer.Value);

        if (clutcherPlayer == null)
        {
            // The clutcher left before the round ended: not a win, and no stat changes.
            SendClutchEndedEvent(false);
            return;
        }

        var clutcherTeam = (CsTeam)clutcherPlayer.TeamNum;
        bool clutchWon = clutcherTeam == winnerTeam;
        SendClutchEndedEvent(clutchWon);

        if (clutchWon)
        {
            var stats = advancedStats[clutchPlayer.Value];
            switch (clutchOpponents)
            {
                case 1:
                    stats.Clutch1v1Wins++;
                    break;
                case 2:
                    stats.Clutch1v2Wins++;
                    break;
                case 3:
                    stats.Clutch1v3Wins++;
                    break;
                case 4:
                    stats.Clutch1v4Wins++;
                    break;
                case 5:
                    stats.Clutch1v5Wins++;
                    break;
            }

            //Log($"[AdvancedStats] Clutch WON: {clutcherPlayer.PlayerName} 1v{clutchOpponents}");
        }
        else
        {
            //Log($"[AdvancedStats] Clutch LOST: {clutcherPlayer.PlayerName} 1v{clutchOpponents}");
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    // Reset stats for new match
    // ═══════════════════════════════════════════════════════════════════

    private sealed class AdvancedStatsSnapshot
    {
        public Dictionary<ulong, AdvancedPlayerStats> Players { get; set; } = new();
        public int TotalRoundsPlayed { get; set; }
    }

    /// <summary>
    /// The advanced stats as they are at the start of the current round, stored in each round
    /// backup. A round restore puts them back: the opening kills, trades, clutches and KAST of the
    /// rounds being replayed used to stay counted and were then counted a second time.
    /// </summary>
    private string CaptureAdvancedStatsSnapshot()
    {
        try
        {
            return JsonSerializer.Serialize(new AdvancedStatsSnapshot { Players = advancedStats, TotalRoundsPlayed = totalRoundsPlayed });
        }
        catch (Exception ex)
        {
            Log($"[AdvancedStats] Could not capture the snapshot: {ex.Message}");
            return "";
        }
    }

    private void RestoreAdvancedStatsSnapshot(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return; // older backup without the snapshot: keep the current stats
        try
        {
            var snapshot = JsonSerializer.Deserialize<AdvancedStatsSnapshot>(json);
            if (snapshot == null)
                return;
            advancedStats = snapshot.Players ?? new();
            totalRoundsPlayed = snapshot.TotalRoundsPlayed;
            // The round being restored starts again from scratch.
            playerRoundStats.Clear();
            roundDeaths.Clear();
            roundFirstKillOccurred = false;
            clutchInProgress = false;
            clutchPlayer = null;
            clutchOpponents = 0;
            ResetRoundStatsEventState();
        }
        catch (Exception ex)
        {
            Log($"[AdvancedStats] Could not restore the snapshot: {ex.Message}");
        }
    }

    private void ResetAdvancedStats()
    {
        ResetLiveKillCounters();
        advancedStats.Clear();
        playerRoundStats.Clear();
        roundDeaths.Clear();
        roundFirstKillOccurred = false;
        totalRoundsPlayed = 0;
        clutchInProgress = false;
        clutchPlayer = null;
        clutchOpponents = 0;
        ResetRoundStatsEventState();
    }

    // ═══════════════════════════════════════════════════════════════════
    // Get advanced stats for a player
    // ═══════════════════════════════════════════════════════════════════

    public AdvancedPlayerStats? GetAdvancedStats(ulong steamId)
    {
        return advancedStats.TryGetValue(steamId, out var stats) ? stats : null;
    }

    // ═══════════════════════════════════════════════════════════════════
    // JSON Export for Wings stats page
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// Collects all match stats data on the MAIN THREAD. Call this before Task.Run().
    /// Returns a pre-built MatchStatsJson object safe to serialize on any thread.
    /// </summary>
    public MatchStatsJson? CollectMatchStatsForExport(string demoFilename, int t1score, int t2score, List<StatsPlayer> playerStatsListTeam1, List<StatsPlayer> playerStatsListTeam2)
    {
        try
        {
            // Rounds on the scoreboard, not the round_end counter: a round replayed after a restore
            // ends twice, which counted it twice and understated ADR, KPR and rating.
            int roundsPlayed = t1score + t2score > 0 ? t1score + t2score : totalRoundsPlayed;
            var allPlayers = new List<MatchStatsPlayer>();

            foreach (var player in playerStatsListTeam1)
            {
                allPlayers.Add(CreateMatchStatsPlayer(player, matchzyTeam1.teamName, roundsPlayed));
            }
            foreach (var player in playerStatsListTeam2)
            {
                allPlayers.Add(CreateMatchStatsPlayer(player, matchzyTeam2.teamName, roundsPlayed));
            }

            return new MatchStatsJson
            {
                MatchId = liveMatchId,
                Map = Server.MapName,
                Date = DateTime.UtcNow.ToString("o"),
                TotalRounds = roundsPlayed,
                DemoFilename = demoFilename,
                Team1 = new TeamStatsJson
                {
                    Name = matchzyTeam1.teamName,
                    Score = t1score,
                    Players = allPlayers.Where(p => p.Team == matchzyTeam1.teamName).OrderByDescending(p => p.Rating).ToList(),
                },
                Team2 = new TeamStatsJson
                {
                    Name = matchzyTeam2.teamName,
                    Score = t2score,
                    Players = allPlayers.Where(p => p.Team == matchzyTeam2.teamName).OrderByDescending(p => p.Rating).ToList(),
                },
                // Empty on a draw (it used to name team2).
                Winner = t1score > t2score ? matchzyTeam1.teamName : t2score > t1score ? matchzyTeam2.teamName : "",
            };
        }
        catch (Exception ex)
        {
            Log($"[AdvancedStats] Failed to collect stats: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    /// Writes pre-collected match stats to disk. Safe to call from a background thread.
    /// </summary>
    public async Task WriteMatchStatsJsonAsync(MatchStatsJson matchStats, string demoFilename, string statsDirectory)
    {
        try
        {
            if (!Directory.Exists(statsDirectory))
            {
                Directory.CreateDirectory(statsDirectory);
            }

            string statsFilename = Path.GetFileNameWithoutExtension(demoFilename) + "_stats.json";
            string statsPath = Path.Combine(statsDirectory, statsFilename);

            var options = new JsonSerializerOptions { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

            string json = JsonSerializer.Serialize(matchStats, options);
            await File.WriteAllTextAsync(statsPath, json);

            //Log($"[AdvancedStats] Match stats exported to: {statsPath}");
        }
        catch (Exception ex)
        {
            Log($"[AdvancedStats] Failed to export stats: {ex.Message}");
        }
    }

    private MatchStatsPlayer CreateMatchStatsPlayer(StatsPlayer player, string teamName, int rounds)
    {
        var stats = player.Stats;
        var steamId = ulong.Parse(player.SteamId);
        var advanced = GetAdvancedStats(steamId) ?? new AdvancedPlayerStats();

        double kastPercent = advanced.KastPercentage;

        return new MatchStatsPlayer
        {
            Name = player.Name,
            SteamId = player.SteamId,
            Team = teamName,
            Kills = stats.Kills,
            Deaths = stats.Deaths,
            Assists = stats.Assists,
            Damage = stats.Damage,
            Adr = StatsMathLogic.Adr(stats.Damage, rounds),
            Kast = Math.Round(kastPercent, 1),
            Rating = StatsMathLogic.Rating(stats.Kills, stats.Deaths, stats.Damage, kastPercent, stats.Kills3, stats.Kills4, stats.Kills5, rounds),
            HeadshotKills = stats.HeadshotKills,
            HsPercent = StatsMathLogic.Percent(stats.HeadshotKills, stats.Kills),
            MultiKills = stats.Kills5 + stats.Kills4 + stats.Kills3,
            Kills5 = stats.Kills5,
            Kills4 = stats.Kills4,
            Kills3 = stats.Kills3,
            OpeningKills = advanced.OpeningKills,
            OpeningDeaths = advanced.OpeningDeaths,
            TradeKills = advanced.TradeKills,
            Clutch1v1 = $"{advanced.Clutch1v1Wins}/{advanced.Clutch1v1Attempts}",
            Clutch1v2 = $"{advanced.Clutch1v2Wins}/{advanced.Clutch1v2Attempts}",
            FlashAssists = stats.FlashAssists,
            UtilityDamage = stats.UtilityDamage,
            // Same three fields as the player stats of the round_end / map_result events.
            AwpKills = stats.AwpKills,
            WeaponKills = stats.WeaponKills,
            WeaponTypeKills = stats.WeaponTypeKills,
        };
    }
}

// ═══════════════════════════════════════════════════════════════════
// JSON export data structures
// ═══════════════════════════════════════════════════════════════════

public class MatchStatsJson
{
    [JsonPropertyName("match_id")]
    public long MatchId { get; set; }

    [JsonPropertyName("map")]
    public string Map { get; set; } = "";

    [JsonPropertyName("date")]
    public string Date { get; set; } = "";

    [JsonPropertyName("total_rounds")]
    public int TotalRounds { get; set; }

    [JsonPropertyName("demo_filename")]
    public string DemoFilename { get; set; } = "";

    [JsonPropertyName("winner")]
    public string Winner { get; set; } = "";

    [JsonPropertyName("team1")]
    public TeamStatsJson Team1 { get; set; } = new();

    [JsonPropertyName("team2")]
    public TeamStatsJson Team2 { get; set; } = new();
}

public class TeamStatsJson
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("score")]
    public int Score { get; set; }

    [JsonPropertyName("players")]
    public List<MatchStatsPlayer> Players { get; set; } = new();
}

public class MatchStatsPlayer
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("steam_id")]
    public string SteamId { get; set; } = "";

    [JsonPropertyName("team")]
    public string Team { get; set; } = "";

    [JsonPropertyName("kills")]
    public int Kills { get; set; }

    [JsonPropertyName("deaths")]
    public int Deaths { get; set; }

    [JsonPropertyName("assists")]
    public int Assists { get; set; }

    [JsonPropertyName("damage")]
    public int Damage { get; set; }

    [JsonPropertyName("adr")]
    public double Adr { get; set; }

    [JsonPropertyName("kast")]
    public double Kast { get; set; }

    [JsonPropertyName("rating")]
    public double Rating { get; set; }

    [JsonPropertyName("headshot_kills")]
    public int HeadshotKills { get; set; }

    [JsonPropertyName("hs_percent")]
    public double HsPercent { get; set; }

    [JsonPropertyName("multi_kills")]
    public int MultiKills { get; set; }

    [JsonPropertyName("5k")]
    public int Kills5 { get; set; }

    [JsonPropertyName("4k")]
    public int Kills4 { get; set; }

    [JsonPropertyName("3k")]
    public int Kills3 { get; set; }

    [JsonPropertyName("opening_kills")]
    public int OpeningKills { get; set; }

    [JsonPropertyName("opening_deaths")]
    public int OpeningDeaths { get; set; }

    [JsonPropertyName("trade_kills")]
    public int TradeKills { get; set; }

    [JsonPropertyName("1v1")]
    public string Clutch1v1 { get; set; } = "0/0";

    [JsonPropertyName("1v2")]
    public string Clutch1v2 { get; set; } = "0/0";

    [JsonPropertyName("flash_assists")]
    public int FlashAssists { get; set; }

    [JsonPropertyName("utility_damage")]
    public int UtilityDamage { get; set; }

    [JsonPropertyName("awp_kills")]
    public int AwpKills { get; set; }

    [JsonPropertyName("weapon_kills")]
    public Dictionary<string, int> WeaponKills { get; set; } = new();

    [JsonPropertyName("weapon_type_kills")]
    public Dictionary<string, int> WeaponTypeKills { get; set; } = new();
}
