using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public partial class MatchZy
    {
        // Live events built from the advanced stats: clutch_started, clutch_ended, round_stats,
        // round_mvp, bomb_begin_plant and bomb_begin_defuse. Same gating as the other live events
        // (ShouldSendLiveEvent): the match is live and a remote log URL is set.

        // Equipment value and buy type of each side, set at the end of freeze time for round_stats.
        private int? roundCtEquipmentValue;
        private int? roundTEquipmentValue;
        private string? roundCtBuyType;
        private string? roundTBuyType;

        // The clutcher as they were when the clutch began (they may leave before the round ends),
        // and how it ended.
        private Get5PlayerInfo? roundClutchInfo;
        private string roundClutchLegacySteamId = "";
        private string roundClutchLegacyTeam = "";
        private int roundClutchOpponents;
        private bool? roundClutchWon;

        private void ResetRoundStatsEventState()
        {
            roundCtEquipmentValue = null;
            roundTEquipmentValue = null;
            roundCtBuyType = null;
            roundTBuyType = null;
            roundClutchInfo = null;
            roundClutchLegacySteamId = "";
            roundClutchLegacyTeam = "";
            roundClutchOpponents = 0;
            roundClutchWon = null;
            roundHealthLeft.Clear();
            bombBeginLastSentMs.Clear();
        }

        // A player can start and cancel a plant or defuse many times a second (fake defuses), and
        // every start is an HTTP request to the receiver: at most one per player and event a second.
        private readonly Dictionary<(int UserId, string EventName), long> bombBeginLastSentMs = new();
        private const int BombBeginMinIntervalMs = 1000;

        private bool BombBeginThrottled(CCSPlayerController player, string eventName)
        {
            var key = (player.UserId ?? -1, eventName);
            long now = Environment.TickCount64;
            if (bombBeginLastSentMs.TryGetValue(key, out long last) && now - last < BombBeginMinIntervalMs)
                return true;
            bombBeginLastSentMs[key] = now;
            return false;
        }

        // round_end counts the round in the score before it is sent; Get5's round_number is the
        // rounds played when the round started.
        private int RoundEndRoundNumber() => UseGet5Events ? liveRoundNumber : GetRoundNumer();

        private void SendClutchStartedEvent(CCSPlayerController clutcher, int opponents)
        {
            try
            {
                roundClutchInfo = Get5Player(clutcher);
                roundClutchLegacySteamId = clutcher.SteamID.ToString();
                roundClutchLegacyTeam = GetTeamSide(clutcher);
                roundClutchOpponents = opponents;
                roundClutchWon = null;
                if (!ShouldSendLiveEvent())
                    return;
                PublishEvent(BuildClutchEvent("clutch_started", GetRoundNumer(), null));
            }
            catch (Exception e)
            {
                Log($"[SendClutchStartedEvent FATAL] {e.Message}");
            }
        }

        private void SendClutchEndedEvent(bool won)
        {
            try
            {
                if (roundClutchInfo == null)
                    return;
                roundClutchWon = won;
                if (!ShouldSendLiveEvent())
                    return;
                PublishEvent(BuildClutchEvent("clutch_ended", RoundEndRoundNumber(), won));
            }
            catch (Exception e)
            {
                Log($"[SendClutchEndedEvent FATAL] {e.Message}");
            }
        }

        private ClutchLiveEvent BuildClutchEvent(string eventName, int roundNumber, bool? won)
        {
            bool get5 = UseGet5Events;
            return new ClutchLiveEvent(eventName)
            {
                MatchId = liveMatchId,
                MapNumber = matchConfig.CurrentMapNumber,
                RoundNumber = roundNumber,
                RoundTime = LiveRoundTimeMs(),
                Player = get5 ? roundClutchInfo : null,
                PlayerName = get5 ? null : roundClutchInfo!.Name,
                PlayerSteamId = get5 ? null : roundClutchLegacySteamId,
                PlayerTeam = get5 ? null : roundClutchLegacyTeam,
                Opponents = roundClutchOpponents,
                Won = won,
            };
        }

        // Called at round end, after round_end is queued and before the next round resets the
        // per-round stats.
        private void SendRoundStatsEvent(int roundNumber, int reason, Winner winner)
        {
            try
            {
                if (!ShouldSendLiveEvent())
                    return;

                bool get5 = UseGet5Events;
                var players = new List<RoundStatsPlayer>(playerRoundStats.Count);
                foreach (var round in playerRoundStats.Values)
                {
                    if (round.Info == null)
                        continue;
                    players.Add(new RoundStatsPlayer
                    {
                        Player = get5 ? round.Info : null,
                        Name = get5 ? null : round.Info.Name,
                        SteamId = get5 ? null : round.LegacySteamId,
                        Team = get5 ? null : round.LegacyTeam,
                        Kills = round.Kills,
                        Headshots = round.Headshots,
                        Assists = round.Assists,
                        Damage = round.Damage,
                        Survived = round.Survived,
                        Traded = round.WasTraded,
                        TradeKills = round.TradeKills,
                        OpeningKill = round.WasOpeningKill,
                        OpeningDeath = round.WasOpeningDeath,
                        Kast = round.GotKill || round.GotAssist || round.Survived || round.WasTraded,
                    });
                }

                RoundStatsClutch? clutch = null;
                if (roundClutchInfo != null && roundClutchWon.HasValue)
                {
                    clutch = new RoundStatsClutch
                    {
                        Player = get5 ? roundClutchInfo : null,
                        PlayerName = get5 ? null : roundClutchInfo.Name,
                        PlayerSteamId = get5 ? null : roundClutchLegacySteamId,
                        PlayerTeam = get5 ? null : roundClutchLegacyTeam,
                        Opponents = roundClutchOpponents,
                        Won = roundClutchWon.Value,
                    };
                }

                PublishEvent(new RoundStatsLiveEvent
                {
                    MatchId = liveMatchId,
                    MapNumber = matchConfig.CurrentMapNumber,
                    RoundNumber = roundNumber,
                    RoundTime = LiveRoundTimeMs(),
                    Reason = reason,
                    Winner = winner,
                    CtEquipmentValue = roundCtEquipmentValue,
                    TEquipmentValue = roundTEquipmentValue,
                    CtBuyType = roundCtBuyType,
                    TBuyType = roundTBuyType,
                    Clutch = clutch,
                    Players = players,
                });
            }
            catch (Exception e)
            {
                Log($"[SendRoundStatsEvent FATAL] {e.Message}");
            }
        }

        private void RegisterStatsLiveEvents()
        {
            RegisterEventHandler<EventBombBeginplant>((@event, info) =>
            {
                try
                {
                    if (!ShouldSendLiveEvent())
                        return HookResult.Continue;
                    var player = @event.Userid;
                    if (player == null || !player.IsValid || BombBeginThrottled(player, "bomb_begin_plant"))
                        return HookResult.Continue;

                    // The event's "site" is the entity index of the bombsite trigger; the pawn
                    // knows which zone it stands in (1 = A, 2 = B).
                    string? site = player.PlayerPawn?.Value?.WhichBombZone switch
                    {
                        1 => "A",
                        2 => "B",
                        _ => null,
                    };
                    PublishEvent(BuildBombBeginEvent("bomb_begin_plant", player, site, null, null));
                }
                catch (Exception e)
                {
                    Log($"[EventBombBeginplant FATAL] {e.Message}");
                }
                return HookResult.Continue;
            });

            RegisterEventHandler<EventBombBegindefuse>((@event, info) =>
            {
                try
                {
                    if (!ShouldSendLiveEvent())
                        return HookResult.Continue;
                    var player = @event.Userid;
                    if (player == null || !player.IsValid || BombBeginThrottled(player, "bomb_begin_defuse"))
                        return HookResult.Continue;

                    string site = GetPlantedBombSite();
                    PublishEvent(BuildBombBeginEvent("bomb_begin_defuse", player, site == "A" || site == "B" ? site : null, @event.Haskit, BombTimeRemainingMs()));
                }
                catch (Exception e)
                {
                    Log($"[EventBombBegindefuse FATAL] {e.Message}");
                }
                return HookResult.Continue;
            });

            RegisterEventHandler<EventRoundMvp>((@event, info) =>
            {
                try
                {
                    if (!ShouldSendLiveEvent())
                        return HookResult.Continue;
                    var player = @event.Userid;
                    if (player == null || !player.IsValid)
                        return HookResult.Continue;

                    bool get5 = UseGet5Events;
                    PublishEvent(new RoundMvpLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = RoundEndRoundNumber(),
                        RoundTime = LiveRoundTimeMs(),
                        Player = get5 ? Get5Player(player) : null,
                        PlayerName = get5 ? null : player.PlayerName,
                        PlayerSteamId = get5 ? null : player.SteamID.ToString(),
                        PlayerTeam = get5 ? null : GetTeamSide(player),
                        Reason = @event.Reason,
                    });
                }
                catch (Exception e)
                {
                    Log($"[EventRoundMvp FATAL] {e.Message}");
                }
                return HookResult.Continue;
            });
        }

        // site: "A" | "B" | null; sent lower case in the Get5 format, like bomb_planted.
        private BombBeginLiveEvent BuildBombBeginEvent(string eventName, CCSPlayerController player, string? site, bool? hasKit, int? bombTimeRemaining)
        {
            bool get5 = UseGet5Events;
            return new BombBeginLiveEvent(eventName)
            {
                MatchId = liveMatchId,
                MapNumber = matchConfig.CurrentMapNumber,
                RoundNumber = GetRoundNumer(),
                RoundTime = LiveRoundTimeMs(),
                Player = get5 ? Get5Player(player) : null,
                PlayerName = get5 ? null : player.PlayerName,
                PlayerSteamId = get5 ? null : player.SteamID.ToString(),
                PlayerTeam = get5 ? null : GetTeamSide(player),
                Site = get5 ? site?.ToLowerInvariant() : site,
                HasKit = hasKit,
                BombTimeRemaining = bombTimeRemaining,
            };
        }
    }
}
