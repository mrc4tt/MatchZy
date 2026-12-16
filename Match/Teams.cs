using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using Newtonsoft.Json.Linq;

namespace MatchZy
{
    public class Team
    {
        // Do not transfer engine-backed coach controllers to the backup worker.
        // Coaches are excluded from the serialized format already.
        internal Team SnapshotForBackup() => new()
        {
            id = id,
            teamName = teamName,
            teamFlag = teamFlag,
            teamTag = teamTag,
            teamPlayers = teamPlayers?.DeepClone(),
            teamCoaches = teamCoaches?.DeepClone(),
            seriesScore = seriesScore,
            openRoster = openRoster,
            botTeam = botTeam,
            botDifficulty = botDifficulty,
        };

        [JsonPropertyName("id")]
        public string id = "";

        [JsonPropertyName("teamname")]
        public required string teamName;

        [JsonPropertyName("teamflag")]
        public string teamFlag = "";

        [JsonPropertyName("teamtag")]
        public string teamTag = "";

        [JsonPropertyName("teamplayers")]
        public JToken? teamPlayers;

        // "captain": optional SteamID64 of the player who does the team's veto. 0 = not set
        // (the first connected player in roster order is used).
        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public ulong teamCaptain;

        // "coaches": optional roster of SteamIDs (same shapes as "players") that may join this team
        // as its coach. Listed coaches are made coaches automatically on connect.
        [JsonPropertyName("teamcoaches")]
        public JToken? teamCoaches;

        [JsonIgnore, Newtonsoft.Json.JsonIgnore]
        public HashSet<CCSPlayerController> coach = [];

        [JsonPropertyName("seriesscore")]
        public int seriesScore = 0;

        // "players": "any" - any human not on another roster plays for this team.
        [JsonPropertyName("openroster")]
        public bool openRoster = false;

        // "bots": true - this team is played by bots (see Match/BotTeam.cs).
        [JsonPropertyName("botteam")]
        public bool botTeam = false;

        [JsonPropertyName("botdifficulty")]
        public int botDifficulty = 2;
    }

    public partial class MatchZy
    {
        [ConsoleCommand("css_coach", "Sets coach for the requested team")]
        public void OnCoachCommand(CCSPlayerController? player, CommandInfo command)
        {
            HandleCoachCommand(player, command.ArgString);
        }

        // Listed under a team's "coaches" and under no team's "players": one rule for body and
        // spectator (mode 3) coaches alike.
        private bool IsCoachOnlyListed(CCSPlayerController player)
            => GetRosteredCoachTeam(player.SteamID) != null
                && !LookupRosterEntry(matchzyTeam1.teamPlayers, player.SteamID)
                && !LookupRosterEntry(matchzyTeam2.teamPlayers, player.SteamID);

        [ConsoleCommand("css_play", "Sets coach for the requested team")]
        [ConsoleCommand("css_uncoach", "Sets coach for the requested team")]
        public void OnUnCoachCommand(CCSPlayerController? player, CommandInfo? command)
        {
            // In practice there is no coach: .play replays your .record path instead.
            if (isPractice)
            {
                HandleReplayCommand(player, command?.ArgString ?? "");
                return;
            }
            // matchzy_coaching_mode 3: a spectator coach may have no player pawn, so it is handled
            // before the pawn check below.
            if (player != null && player.IsValid && IsSpectatorCoach(player))
            {
                // Same rule as the body coach below: a coach-only roster entry would become an extra
                // player. Mode 3 makes listed coaches spectator coaches (AssignRosteredCoach), so
                // they land here.
                if (IsCoachOnlyListed(player))
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.uncoachlisted"));
                    return;
                }
                EndSpectatorCoach(player);
                return;
            }
            if (player == null || !player.PlayerPawn.IsValid)
                return;
            if (isPractice)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.uncoachmatchonly"));
                return;
            }
            // Listed only as a coach (not as a player): uncoaching would put an extra player on the team.
            if (IsCoachOnlyListed(player))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.uncoachlisted"));
                return;
            }

            // A coach is alive only in freeze time (KillCoaches runs when it ends), frozen
            // (MOVETYPE_NONE), untouchable (TakesDamage off) and stripped at the viewing spot.
            // Uncoaching then would leave that body in the round: alive, unkillable, unable to move,
            // so the team could never be eliminated. Killing it here would count as the player's
            // death, so wait until the round has started and the coach body is gone.
            if ((isMatchLive || isKnifeRound) && player.PawnIsAlive
                && (matchzyTeam1.coach.Contains(player) || matchzyTeam2.coach.Contains(player)))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.uncoachfreeze"));
                return;
            }

            if (matchzyTeam1.coach.Contains(player))
            {
                player.Clan = "";
                matchzyTeam1.coach.Remove(player);
                SetPlayerVisible(player);
            }
            else if (matchzyTeam2.coach.Contains(player))
            {
                player.Clan = "";
                matchzyTeam2.coach.Remove(player);
                SetPlayerVisible(player);
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.notcoaching"));
                return;
            }

            if (player.InGameMoneyServices != null)
                player.InGameMoneyServices.Account = 0;

            // Give the ex-coach a competitive teammate color back (they were forced to -1).
            Server.NextFrame(EnforceCompetitiveTeammateColors);

            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.uncoached"));
        }

        [ConsoleCommand("matchzy_addplayer", "Adds player to the provided team")]
        [ConsoleCommand("get5_addplayer", "Adds player to the provided team")]
        public void OnAddPlayerCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player != null || command == null)
                return;
            if (!isMatchSetup)
            {
                command.ReplyToCommand("No match is setup!");
                return;
            }
            if (IsHalfTimePhase())
            {
                command.ReplyToCommand("Cannot add players during halftime. Please wait until the next round starts.");
                return;
            }
            if (command.ArgCount < 3)
            {
                command.ReplyToCommand("Usage: matchzy_addplayer <steam64> <team> \"<name>\"");
                return;
            }

            string playerSteamId = command.ArgByIndex(1);
            string playerTeam = command.ArgByIndex(2);
            string playerName = command.ArgByIndex(3);
            bool success;
            if (playerTeam == "team1")
            {
                success = AddPlayerToTeam(playerSteamId, playerName, matchzyTeam1.teamPlayers);
            }
            else if (playerTeam == "team2")
            {
                success = AddPlayerToTeam(playerSteamId, playerName, matchzyTeam2.teamPlayers);
            }
            else if (playerTeam == "spec")
            {
                success = AddPlayerToTeam(playerSteamId, playerName, matchConfig.Spectators);
            }
            else
            {
                command.ReplyToCommand("Unknown team: must be one of team1, team2, spec");
                return;
            }
            if (!success)
            {
                command.ReplyToCommand($"Failed to add player {playerName} to {playerTeam}. They may already be on a team or you provided an invalid Steam ID.");
                return;
            }
            command.ReplyToCommand($"Player {playerName} added to {playerTeam} successfully!");
            string placed = PlaceAddedRosterPlayer(playerSteamId);
            if (placed != "")
                command.ReplyToCommand(placed);
        }

        // matchzy_addplayer for someone who is already on the server (a stand-in watching from the
        // spectators): the roster change alone left them where they were until they reconnected,
        // and out of playerData, so they could not ready up either. Returns the line for the
        // caller, "" when the player is not on the server or is already where they belong.
        private string PlaceAddedRosterPlayer(string steamId)
        {
            if (!ulong.TryParse(steamId, out ulong id))
                return "";
            CCSPlayerController? online = null;
            foreach (var p in Utilities.GetPlayers())
            {
                if (p != null && p.IsValid && !p.IsBot && !p.IsHLTV && p.Connected == PlayerConnectedState.Connected && p.SteamID == id)
                {
                    online = p;
                    break;
                }
            }
            if (online == null)
                return "";

            // A player outside the rosters is not tracked (ready-up, stats); this one is now.
            UpdatePlayersMap();
            if (IsMatchCoach(online) || IsSpectatorCoach(online))
                return "";
            string name = online.PlayerName;
            // Still in the team menu: the jointeam lock lets them pick their roster side.
            if (online.TeamNum == (byte)CsTeam.None)
                return $"{name} is on the server in the team menu and can join their side now.";

            CsTeam target = GetPlayerTeam(online);
            if (target == CsTeam.None)
                target = CsTeam.Spectator;
            if (online.Team == target)
                return "";
            bool toSide = target is CsTeam.Terrorist or CsTeam.CounterTerrorist;
            if (toSide && IsSideFull(target, online))
                return $"{name} is on the server but stays where they are: their side is full (players_per_team).";
            // From one side to the other in a live match costs a death and a round: left to the
            // admin. From the spectators they join dead and play from the next round.
            if (toSide && isMatchLive && online.TeamNum != (byte)CsTeam.Spectator)
                return $"{name} is on the server on the other side and was not moved: the match is live.";
            SwitchPlayerTeam(online, target);
            return $"{name} is on the server and is moved to {target}.";
        }

        // For panels: list a coach on a team of the loaded match. matchzy_addplayer puts the
        // SteamID in "players", and .coach then refuses it when the team has a "coaches" list or
        // matchzy_coach_listed_only is on, so a panel had no way to add a coach after the load.
        [ConsoleCommand("matchzy_addcoach", "Adds a coach to the provided team of the loaded match")]
        [ConsoleCommand("get5_addcoach", "Adds a coach to the provided team of the loaded match")]
        public void OnAddCoachCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player != null || command == null)
                return;
            if (!isMatchSetup)
            {
                command.ReplyToCommand("No match is setup!");
                return;
            }
            if (IsHalfTimePhase())
            {
                command.ReplyToCommand("Cannot add coaches during halftime. Please wait until the next round starts.");
                return;
            }
            if (command.ArgCount < 3)
            {
                command.ReplyToCommand("Usage: matchzy_addcoach <steam64> <team1|team2> \"<name>\"");
                return;
            }
            if (!ulong.TryParse(command.ArgByIndex(1), out ulong steamId) || steamId == 0)
            {
                command.ReplyToCommand("Invalid Steam64");
                return;
            }
            string coachTeamArg = command.ArgByIndex(2);
            Team? coachTeam = coachTeamArg == "team1" ? matchzyTeam1 : coachTeamArg == "team2" ? matchzyTeam2 : null;
            if (coachTeam == null)
            {
                command.ReplyToCommand("Unknown team: must be one of team1, team2");
                return;
            }
            if (coachTeam.botTeam)
            {
                command.ReplyToCommand($"{coachTeamArg} is a bot team and takes no coach.");
                return;
            }
            if (LookupRosterEntry(matchzyTeam1.teamCoaches, steamId) || LookupRosterEntry(matchzyTeam2.teamCoaches, steamId))
            {
                command.ReplyToCommand($"{steamId} is already listed as a coach.");
                return;
            }
            // A SteamID listed as a player plays (AssignRosteredCoach), so the coach entry would do nothing.
            if (LookupRosterEntry(matchzyTeam1.teamPlayers, steamId) || LookupRosterEntry(matchzyTeam2.teamPlayers, steamId))
            {
                command.ReplyToCommand($"{steamId} is listed as a player. Remove them with matchzy_removeplayer first.");
                return;
            }

            string coachName = command.ArgCount > 3 ? command.ArgByIndex(3) : "";
            string steamIdText = steamId.ToString();
            if (coachTeam.teamCoaches is JArray coachArray)
                coachArray.Add(steamIdText);
            else if (coachTeam.teamCoaches is JObject coachObject)
                coachObject[steamIdText] = coachName;
            else
                coachTeam.teamCoaches = new JObject { [steamIdText] = coachName };

            command.ReplyToCommand($"Coach {steamIdText} added to {coachTeamArg} successfully!");
            if (!coachEnabled.Value)
                command.ReplyToCommand("Note: coaching is disabled (matchzy_coach_enabled), so the entry has no effect until it is enabled.");

            // Already on the server: the same idempotent step a listed coach gets on connect and on
            // the player list refresh. Next frame, as it touches the scoreboard and clan tag.
            Server.NextFrame(() =>
            {
                if (!isMatchSetup)
                    return;
                CCSPlayerController? coach = PlayerFromSteamId(steamId);
                if (IsPlayerValid(coach))
                    AssignRosteredCoach(coach!);
            });
        }

        // For panels: kick by SteamID64, so they need not parse "status" for the user id (which
        // changes on every connect). get5_status lists steamid and userid of the players.
        [ConsoleCommand("matchzy_kick", "Kicks the player with the given SteamID64")]
        [CommandHelper(minArgs: 1, usage: "<steam64> [reason]")]
        public void OnKickPlayerCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            if (!ulong.TryParse(command.ArgByIndex(1), out ulong steamId))
            {
                command.ReplyToCommand("[MatchZy] Usage: matchzy_kick <steam64> [reason]");
                return;
            }
            var target = Utilities.GetPlayers().FirstOrDefault(p => IsPlayerValid(p) && !p.IsBot && !p.IsHLTV && p.SteamID == steamId);
            if (target == null || !target.UserId.HasValue)
            {
                command.ReplyToCommand($"[MatchZy] No player with SteamID {steamId} is on the server.");
                return;
            }
            string reason = command.ArgCount > 2 ? string.Join(" ", Enumerable.Range(2, command.ArgCount - 2).Select(command.ArgByIndex)) : "";
            reason = new string(reason.Where(c => c != '"' && c != ';' && !char.IsControl(c)).ToArray()).Trim();
            if (reason.Length > 120)
                reason = reason[..120];
            int userId = target.UserId.Value;
            Log($"[matchzy_kick] Kicking {target.PlayerName} ({steamId}){(reason != "" ? $": {reason}" : "")}");
            command.ReplyToCommand($"[MatchZy] Kicked {target.PlayerName} ({steamId}).");
            Server.NextFrame(() => Server.ExecuteCommand(reason != "" ? $"kickid {userId} \"{reason}\"" : $"kickid {userId}"));
        }

        [ConsoleCommand("matchzy_removeplayer", "Removes the player from all the teams")]
        [ConsoleCommand("get5_removeplayer", "Removes the player from all the teams")]
        [CommandHelper(minArgs: 1, usage: "<steam64>")]
        public void OnRemovePlayerCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player != null || command == null)
                return;
            if (!isMatchSetup)
            {
                command.ReplyToCommand("No match is setup!");
                return;
            }
            if (IsHalfTimePhase())
            {
                command.ReplyToCommand("Cannot remove players during halftime. Please wait until the next round starts.");
                return;
            }

            string arg = command.GetArg(1);

            if (!ulong.TryParse(arg, out ulong steamId))
            {
                command.ReplyToCommand($"Invalid Steam64");
                return;
            }

            bool success = RemovePlayerFromTeam(steamId.ToString());
            if (success)
            {
                command.ReplyToCommand($"Successfully removed player {steamId}");
            }
            else
            {
                command.ReplyToCommand($"Player {steamId} not found in any team or the Steam ID was invalid.");
            }
        }

        /// <summary>
        /// Copies the serialized fields of <paramref name="source"/> onto <paramref name="target"/>,
        /// keeping the target's object identity. Required because teamSides is keyed by Team
        /// reference; see the call site in RestoreRoundBackup. The runtime-only `coach` set is
        /// intentionally not copied - it holds live controllers and is JsonIgnore'd.
        /// </summary>
        private static void CopyTeamData(Team source, Team target)
        {
            target.id = source.id;
            target.teamName = source.teamName;
            target.teamFlag = source.teamFlag;
            target.teamTag = source.teamTag;
            target.teamPlayers = source.teamPlayers;
            target.teamCoaches = source.teamCoaches;
            target.seriesScore = source.seriesScore;
            target.openRoster = source.openRoster;
            target.botTeam = source.botTeam;
            target.botDifficulty = source.botDifficulty;
        }

        public bool AddPlayerToTeam(string steamId, string name, JToken? team)
        {
            // Shape-agnostic lookups: indexing a JArray roster with a string key throws.
            if (!ulong.TryParse(steamId, out ulong parsedSteamId))
                return false;
            if (LookupRosterEntry(matchzyTeam1.teamPlayers, parsedSteamId))
                return false;
            if (LookupRosterEntry(matchzyTeam2.teamPlayers, parsedSteamId))
                return false;
            if (LookupRosterEntry(matchConfig.Spectators, parsedSteamId))
                return false;

            if (team is JObject jObjectTeam)
            {
                jObjectTeam.Add(steamId, name);
                LoadClientNames();
                return true;
            }
            else if (team is JArray jArrayTeam)
            {
                // An array roster holds SteamID64s only (no names), so store the id.
                jArrayTeam.Add(steamId);
                LoadClientNames();
                return true;
            }
            return false;
        }

        public bool RemovePlayerFromTeam(string steamId)
        {
            // The coach lists too: matchzy_addcoach had no way back otherwise.
            List<JToken?> teams = [matchzyTeam1.teamPlayers, matchzyTeam2.teamPlayers, matchConfig.Spectators, matchzyTeam1.teamCoaches, matchzyTeam2.teamCoaches];

            bool removed = false;
            foreach (var team in teams)
            {
                if (team is JObject jObjectTeam)
                {
                    removed |= jObjectTeam.Remove(steamId);
                }
                else if (team is JArray jArrayTeam)
                {
                    // JArray.Remove compares token references, so match the SteamID by value.
                    foreach (var entry in jArrayTeam.Where(e => (e.Type == JTokenType.String || e.Type == JTokenType.Integer) && e.ToString() == steamId).ToList())
                    {
                        entry.Remove();
                        removed = true;
                    }
                }
            }
            if (removed)
                LoadClientNames();
            return removed;
        }
    }
}
