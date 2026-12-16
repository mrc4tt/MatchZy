using System.Runtime.Serialization;
using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public class Get5Status
    {
        [JsonPropertyName("plugin_version")]
        public required string PluginVersion { get; set; }

        // Not in Get5: the MatchZy release. plugin_version stays the Get5 version panels check for.
        [JsonPropertyName("matchzy_version")]
        public string MatchZyVersion { get; set; } = "";

        // Not in Get5: the outcome of the latest match load on this server (matchzy_loadmatch_url
        // answers before the download is done). null until a load was tried.
        [JsonPropertyName("last_match_load")]
        public Get5StatusMatchLoad? LastMatchLoad { get; set; } = null;

        [JsonPropertyName("gamestate")]
        public required string GameState { get; set; }

        [JsonPropertyName("paused")]
        public bool Paused { get; set; } = false;

        [JsonPropertyName("loaded_config_file")]
        public string? LoadedConfigFile { get; set; } = null;

        [JsonPropertyName("matchid")]
        public long? MatchId { get; set; } = null;

        [JsonPropertyName("map_number")]
        public int? MapNumber { get; set; } = null;

        [JsonPropertyName("round_number")]
        public int? RoundNumber { get; set; } = -1;

        [JsonPropertyName("round_time")]
        public int? RoundTime { get; set; } = null;

        [JsonPropertyName("team1")]
        public Get5StatusTeam? Team1 { get; set; } = null;

        [JsonPropertyName("team2")]
        public Get5StatusTeam? Team2 { get; set; } = null;

        [JsonPropertyName("maps")]
        public string[]? Maps { get; set; } = null;

        // Not in Get5: the veto in progress (gamestate pre_veto or veto), null otherwise.
        [JsonPropertyName("veto")]
        public Get5StatusVeto? Veto { get; set; } = null;
    }

    public class Get5StatusTeam
    {
        [JsonPropertyName("name")]
        public required string Name { get; set; }

        [JsonPropertyName("series_score")]
        public required int SeriesScore { get; set; } = 0;

        [JsonPropertyName("current_map_score")]
        public required int CurrentMapScore { get; set; } = 0;

        [JsonPropertyName("connected_clients")]
        public required int ConnectedClients { get; set; } = 0;

        [JsonPropertyName("ready")]
        public required bool Ready { get; set; } = false;

        [JsonPropertyName("side")]
        public required string Side { get; set; }

        // Not in Get5: the humans on the team's side right now, with each one's own ready state.
        [JsonPropertyName("players")]
        public List<Get5StatusPlayer> Players { get; set; } = new();

        // Not in Get5: the team's listed players who are not on its side (not connected, still
        // loading or on Spectator). Empty without a roster.
        [JsonPropertyName("missing_players")]
        public List<Get5StatusMissingPlayer> MissingPlayers { get; set; } = new();
    }

    public class Get5StatusMissingPlayer
    {
        [JsonPropertyName("steamid")]
        public required string SteamId { get; set; }

        [JsonPropertyName("name")]
        public required string Name { get; set; }
    }

    public class Get5StatusMatchLoad
    {
        [JsonPropertyName("ok")]
        public required bool Ok { get; set; }

        // Why the load was refused or failed; empty when ok.
        [JsonPropertyName("error")]
        public required string Error { get; set; }

        [JsonPropertyName("seconds_ago")]
        public required int SecondsAgo { get; set; }
    }

    public class Get5StatusPlayer
    {
        [JsonPropertyName("steamid")]
        public required string SteamId { get; set; }

        [JsonPropertyName("name")]
        public required string Name { get; set; }

        [JsonPropertyName("ready")]
        public required bool Ready { get; set; }

        // The server's user id, as kickid and status use it.
        [JsonPropertyName("userid")]
        public int UserId { get; set; }

        // Coaches are on the side but do not count towards connected_clients or the ready gate.
        [JsonPropertyName("coach")]
        public bool Coach { get; set; }
    }

    public enum Get5GameState : int
    {
        None = 0,
        PreVeto = 1,
        Veto = 2,
        Warmup = 3,
        Knife = 4,
        WaitingForKnifeDecision = 5,
        GoingLive = 6,
        Live = 7,
        PendingRestore = 8,
        PostGame = 9,
    }

    public class G5WebAvailable
    {
        [JsonPropertyName("gamestate")]
        public required int GameState { get; init; }

        [JsonPropertyName("available")]
        public int Available { get; } = 1;

        [JsonPropertyName("plugin_version")]
        public string PluginVersion { get; } = "0.15.0";
    }

    public partial class MatchZy
    {
        [ConsoleCommand("get5_status", "Returns get5 status")]
        public void Get5StatusCommand(CCSPlayerController? player, CommandInfo command)
        {
            // Panels ask over RCON (player == null). The reply holds the match config URL, which can
            // carry a token, so a player typing it in their own console gets nothing unless admin.
            if (player != null && !IsPlayerAdmin(player, "get5_status", "@css/config"))
                return;
            // TODO: Add remaining Get5 status data as specified in https://splewis.github.io/get5/latest/commands/#get5_status
            //       The missing attributes are:
            //       - "matchid"    - It is currently implemented to return long and correspunds to the "liveMatchId".
            //                        However, it does not return the correct values when in scrim or manual mode.
            //       - "teamX.connected_clients" - This is not implemented. Feel free to help implement this. Currently it returns -1 to indicate that it is not implemented.
            //       - "teamX.ready" - This is not implemented. Feel free to help implement this. Currently it indicates if everyone (not just the team) is ready.

            string PluginVersion = "0.15.0";

            Get5GameState gamestate = getGet5Gamestate();
            string gamestateString = mapGet5GameState(gamestate);
            Get5Status get5Status = new Get5Status
            {
                PluginVersion = PluginVersion,
                MatchZyVersion = ModuleVersion,
                GameState = gamestateString,
                Paused = isPaused,
            };

            var matchLoad = lastMatchLoad;
            if (matchLoad != null)
            {
                get5Status.LastMatchLoad = new Get5StatusMatchLoad
                {
                    Ok = matchLoad.Ok,
                    Error = matchLoad.Error,
                    SecondsAgo = (int)Math.Max(0, (DateTime.UtcNow - matchLoad.At).TotalSeconds),
                };
            }

            if (gamestate != Get5GameState.None)
            {
                get5Status.LoadedConfigFile = loadedConfigFile;
                get5Status.MatchId = liveMatchId;
                get5Status.MapNumber = matchConfig.CurrentMapNumber;
            }

            if (isMatchSetup)
            {
                (int team1, int team2) = GetTeamsScore();

                // Get5 reports per team: side as "ct"/"t", the team's own ready state and its
                // connected players. (It used to send "terrorist", the server-wide ready state for
                // both teams and -1 for connected clients.)
                // During halftime teamSides already holds the next half's sides while the players
                // are still on the old ones: report the side the team is on right now.
                bool swapPending = IsHalfSwapPendingInEngine();
                CsTeam SideOf(Team t) => (teamSides[t] == "CT") != swapPending ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
                // The same rule as the ready gate (roster size, min_players_to_ready,
                // matchzy_ready_per_team, .forceready), so a panel shows what actually starts the match.
                bool TeamReady(CsTeam side) => IsTeamReady((int)side);
                List<Get5StatusPlayer> StatusPlayers(CsTeam side)
                {
                    List<Get5StatusPlayer> players = new();
                    foreach (var (userId, p) in playerData)
                    {
                        if (!IsPlayerValid(p) || p.IsBot || p.IsHLTV || p.TeamNum != (int)side)
                            continue;
                        players.Add(new Get5StatusPlayer
                        {
                            SteamId = p.SteamID.ToString(),
                            Name = p.PlayerName,
                            Ready = playerReadyStatus.TryGetValue(userId, out bool ready) && ready,
                            UserId = userId,
                            Coach = matchzyTeam1.coach.Contains(p) || matchzyTeam2.coach.Contains(p),
                        });
                    }
                    return players;
                }
                List<Get5StatusMissingPlayer> StatusMissing(Team team, List<Get5StatusPlayer> present)
                {
                    List<Get5StatusMissingPlayer> missing = new();
                    var names = team.teamPlayers as Newtonsoft.Json.Linq.JObject;
                    foreach (string id in RosterPlayerIds(team))
                    {
                        if (present.Any(p => p.SteamId == id))
                            continue;
                        string name = names?[id]?.ToString() ?? "";
                        missing.Add(new Get5StatusMissingPlayer { SteamId = id, Name = name });
                    }
                    return missing;
                }
                CsTeam side1 = SideOf(matchzyTeam1);
                CsTeam side2 = SideOf(matchzyTeam2);

                get5Status.Team1 = new Get5StatusTeam
                {
                    Name = matchzyTeam1.teamName,
                    SeriesScore = matchzyTeam1.seriesScore,
                    CurrentMapScore = team1,
                    ConnectedClients = GetTeamPlayerCount(side1),
                    Ready = TeamReady(side1),
                    Side = side1 == CsTeam.CounterTerrorist ? "ct" : "t",
                    Players = StatusPlayers(side1),
                };

                get5Status.Team2 = new Get5StatusTeam
                {
                    Name = matchzyTeam2.teamName,
                    SeriesScore = matchzyTeam2.seriesScore,
                    CurrentMapScore = team2,
                    ConnectedClients = GetTeamPlayerCount(side2),
                    Ready = TeamReady(side2),
                    Side = side2 == CsTeam.CounterTerrorist ? "ct" : "t",
                    Players = StatusPlayers(side2),
                };
                get5Status.Team1.MissingPlayers = StatusMissing(matchzyTeam1, get5Status.Team1.Players);
                get5Status.Team2.MissingPlayers = StatusMissing(matchzyTeam2, get5Status.Team2.Players);
                get5Status.Veto = BuildVetoStatus();
            }

            if (gamestate >= Get5GameState.GoingLive)
            {
                get5Status.Maps = matchConfig.Maplist.ToArray();
            }

            if (gamestate == Get5GameState.Live)
            {
                get5Status.RoundNumber = GetRoundNumer();
                // Milliseconds since freeze time ended, 0 during freeze time: the value the events send.
                get5Status.RoundTime = LiveRoundTimeMs();
            }

            command.ReplyToCommand(JsonSerializer.Serialize(get5Status));
        }

        [ConsoleCommand("get5_web_available", "Returns get5 web available")]
        public void Get5WebAvailable(CCSPlayerController? player, CommandInfo command)
        {
            command.ReplyToCommand(JsonSerializer.Serialize(new G5WebAvailable { GameState = (int)getGet5Gamestate() }));
        }

        private Get5GameState getGet5Gamestate()
        {
            // Get state from MatchZy state phase data and map to get5 state
            // Get5 states: pre_veto, veto, warmup, knife, waiting_for_knife_decision, going_live, live, pending_restore, post_game
            // Please note, that Get5 have moved from integer based states to string based states, so the integer based states are not used.
            //
            // TODO: Missing "going_live" state, as this is not tracked. It has an event (GoingLiveEvent), but it is not read (only ever dispatched).
            //       Therefore, a "proxy" is used to determine if the match is going live (and no other state is "active")
            Get5GameState state = Get5GameState.None;

            // The order of checks have been checked to work. Please be carefull if you change the order.
            // No loaded match and nothing started: none. A match started without a config (.match,
            // .scrim) is reported from its knife round on, so a panel sees the server as busy and
            // gets the match id its round backups are stored under. Its warmup stays "none": a
            // server waiting in the ready-up is free for a panel to load a match on.
            if (!isMatchSetup && (!matchStarted || isDryRun || isPractice))
            {
                state = Get5GameState.None;
            }
            else if (isVeto)
            {
                state = Get5GameState.Veto;
            }
            else if (isPreVeto)
            {
                state = Get5GameState.PreVeto;
            }
            else if (isKnifeRound)
            {
                state = Get5GameState.Knife;
            }
            else if (isSideSelectionPhase)
            {
                state = Get5GameState.WaitingForKnifeDecision;
            }
            // seriesEnded: the series is over until ResetMatch runs. When the game leaves the post
            // game before that (in-place restart on a workshop server), isMatchLive is already false
            // and matchStarted still true, which reported "live" for a finished series.
            else if (IsPostGamePhase() || seriesEnded)
            {
                state = Get5GameState.PostGame;
            }
            // Restoring first: isMatchLive is also true while a round restore loads, which made
            // pending_restore unreachable.
            else if (isRoundRestoring)
            {
                state = Get5GameState.PendingRestore;
            }
            else if (isMatchLive)
            {
                state = Get5GameState.Live;
            }
            else if (matchStarted)
            {
                state = Get5GameState.Live;
            }
            else if (isWarmup)
            {
                state = Get5GameState.Warmup;
            }

            return state;
        }

        private string mapGet5GameState(Get5GameState state)
        {
            switch (state)
            {
                case Get5GameState.None:
                    return "none";
                case Get5GameState.PreVeto:
                    return "pre_veto";
                case Get5GameState.Veto:
                    return "veto";
                case Get5GameState.Warmup:
                    return "warmup";
                case Get5GameState.Knife:
                    return "knife";
                case Get5GameState.WaitingForKnifeDecision:
                    return "waiting_for_knife_decision";
                case Get5GameState.GoingLive:
                    return "going_live";
                case Get5GameState.Live:
                    return "live";
                case Get5GameState.PendingRestore:
                    return "pending_restore";
                case Get5GameState.PostGame:
                    return "post_game";
                default:
                    return "none";
            }
        }
    }
}
