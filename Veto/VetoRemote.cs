using System.Text.Json;
using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    // The veto as a panel sees it: in get5_status ("veto") and in the veto events ("captain").
    public class VetoCaptainInfo
    {
        [JsonPropertyName("steamid")]
        public required string SteamId { get; init; }

        [JsonPropertyName("name")]
        public required string Name { get; init; }
    }

    public class Get5StatusVeto
    {
        // false while the teams ready up for the veto (pre_veto) and during the countdown.
        [JsonPropertyName("active")]
        public bool Active { get; set; }

        // The step the veto waits for: "team1" / "team2" and "ban" / "pick" / "side". Both empty
        // when no step is pending.
        [JsonPropertyName("team")]
        public string Team { get; set; } = "";

        [JsonPropertyName("action")]
        public string Action { get; set; } = "";

        // The map a pending side choice is for.
        [JsonPropertyName("side_map")]
        public string SideMap { get; set; } = "";

        // Seconds until the step is decided automatically; null without matchzy_veto_step_timeout.
        [JsonPropertyName("seconds_left")]
        public int? SecondsLeft { get; set; } = null;

        [JsonPropertyName("order")]
        public List<string> Order { get; set; } = new();

        [JsonPropertyName("maps_left")]
        public List<string> MapsLeft { get; set; } = new();

        [JsonPropertyName("maps_picked")]
        public List<string> MapsPicked { get; set; } = new();

        [JsonPropertyName("map_sides")]
        public List<string> MapSides { get; set; } = new();

        [JsonPropertyName("team1_captain")]
        public VetoCaptainInfo? Team1Captain { get; set; } = null;

        [JsonPropertyName("team2_captain")]
        public VetoCaptainInfo? Team2Captain { get; set; } = null;
    }

    public partial class MatchZy
    {
        // Who decides the step being applied: "captain" (chat), "timeout" (matchzy_veto_step_timeout)
        // or "rcon" (matchzy_veto). Read by the veto events; only set for the duration of one step.
        private string vetoActionSource = "captain";
        private DateTime? vetoStepArmedAt = null;

        private VetoCaptainInfo? VetoCaptain(string teamKey)
        {
            if (!vetoCaptains.TryGetValue(teamKey, out int userId))
                return null;
            if (!playerData.TryGetValue(userId, out var captain) || !IsPlayerValid(captain))
                return null;
            return new VetoCaptainInfo { SteamId = captain.SteamID.ToString(), Name = captain.PlayerName };
        }

        // The captain to name in a veto event: nobody for the decider and for steps the captain did
        // not take (timeout, RCON).
        private VetoCaptainInfo? VetoEventCaptain(string teamKey, bool decider = false)
        {
            return decider || vetoActionSource != "captain" ? null : VetoCaptain(teamKey);
        }

        // The team that picks the side of the map picked last: the team that did not pick the map.
        private string VetoSidePickTeamKey()
        {
            Team team = matchzyTeam1;
            if (lastVetoTeam == CsTeam.Terrorist)
                team = reverseTeamSides["CT"];
            else if (lastVetoTeam == CsTeam.CounterTerrorist)
                team = reverseTeamSides["TERRORIST"];
            return team == matchzyTeam1 ? "team1" : "team2";
        }

        // (team, action) the veto waits for; both empty when none (not in a veto, countdown, done).
        private (string Team, string Action) VetoPendingStep()
        {
            if (!isVeto || vetoStateTimer != null)
                return ("", "");
            if (SidePickPending())
                return (VetoSidePickTeamKey(), "side");
            string option = GetCurrentMapSelectionOption();
            int split = option.IndexOf('_');
            if (split <= 0)
                return ("", "");
            return (option[..split], option[(split + 1)..]);
        }

        private Get5StatusVeto? BuildVetoStatus()
        {
            if (!isVeto && !isPreVeto)
                return null;
            (string team, string action) = VetoPendingStep();
            int? secondsLeft = null;
            int timeout = vetoStepTimeout.Value;
            if (action != "" && timeout > 0 && vetoStepArmedAt != null)
                secondsLeft = Math.Max(0, timeout - (int)(DateTime.UtcNow - vetoStepArmedAt.Value).TotalSeconds);
            return new Get5StatusVeto
            {
                Active = isVeto && vetoStateTimer == null,
                Team = team,
                Action = action,
                SideMap = action == "side" && matchConfig.Maplist.Count > 0 ? matchConfig.Maplist[^1] : "",
                SecondsLeft = secondsLeft,
                Order = new List<string>(matchConfig.MapBanOrder),
                MapsLeft = new List<string>(matchConfig.MapsLeftInVetoPool),
                MapsPicked = new List<string>(matchConfig.Maplist),
                MapSides = new List<string>(matchConfig.MapSides),
                Team1Captain = VetoCaptain("team1"),
                Team2Captain = VetoCaptain("team2"),
            };
        }

        private void PublishVetoStarted()
        {
            PublishEvent(
                new MatchZyVetoStartedEvent
                {
                    MatchId = liveMatchId,
                    Team1Captain = VetoCaptain("team1"),
                    Team2Captain = VetoCaptain("team2"),
                    Order = new List<string>(matchConfig.MapBanOrder),
                    MapsLeft = new List<string>(matchConfig.MapsLeftInVetoPool),
                    MapsPicked = new List<string>(matchConfig.Maplist),
                }
            );
        }

        // For panels that run the veto on the website: takes the pending step for a team, through
        // the same code as the captain's chat command (same chat lines, same events). Answers with
        // one JSON line: {"ok":true} or {"ok":false,"error":"..."}.
        [ConsoleCommand("matchzy_veto", "Takes the pending veto step for a team")]
        [ConsoleCommand("get5_veto", "Takes the pending veto step for a team")]
        [CommandHelper(minArgs: 3, usage: "<team1|team2> <ban|pick|side> <map|ct|t>")]
        public void OnRemoteVetoCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            void Reply(string error)
            {
                command.ReplyToCommand(JsonSerializer.Serialize(new Dictionary<string, object> { { "ok", error == "" }, { "error", error } }));
            }

            try
            {
                string team = command.ArgByIndex(1).Trim().ToLowerInvariant();
                string action = command.ArgByIndex(2).Trim().ToLowerInvariant();
                string value = command.ArgByIndex(3).Trim();

                if (team != "team1" && team != "team2")
                {
                    Reply("team must be team1 or team2");
                    return;
                }
                if (action != "ban" && action != "pick" && action != "side")
                {
                    Reply("action must be ban, pick or side");
                    return;
                }
                if (!isVeto)
                {
                    Reply(isPreVeto ? "the veto has not started: the teams are not ready" : "no veto is running");
                    return;
                }
                Reply(TakeVetoStepFor(team, action, value));
            }
            catch (Exception e)
            {
                Log($"[OnRemoteVetoCommand] {e.Message}");
                Reply("internal error, see the server log");
            }
        }

        // Takes the pending veto step for a team on its behalf (matchzy_veto over RCON, the admin
        // menu). Returns "" when the step was taken, else why not (English, for a panel or an admin).
        // The veto events report it as "rcon": the step was not taken by the team's captain.
        private string TakeVetoStepFor(string team, string action, string value)
        {
            (string pendingTeam, string pendingAction) = VetoPendingStep();
            if (pendingAction == "")
                return "the veto is not waiting for a step yet";
            if (pendingTeam != team || pendingAction != action)
                return $"the veto is waiting for {pendingTeam} {pendingAction}";

            vetoActionSource = "rcon";
            try
            {
                if (action == "side")
                {
                    string side = value.ToLowerInvariant();
                    if (side != "ct" && side != "t")
                        return "side must be ct or t";
                    PickSide(side == "ct" ? CsTeam.CounterTerrorist : CsTeam.Terrorist, team);
                }
                else
                {
                    Team stepTeam = team == "team1" ? matchzyTeam1 : matchzyTeam2;
                    int teamSide = teamSides[stepTeam] == "CT" ? (int)CsTeam.CounterTerrorist : (int)CsTeam.Terrorist;
                    bool done = action == "ban" ? BanMap(value, teamSide) : PickMap(value, teamSide);
                    if (!done)
                        return $"{value} is not a map left in the pool";
                }
            }
            finally
            {
                vetoActionSource = "captain";
            }

            // The step is taken: its timer must not also decide it before the next frame.
            CancelVetoStepTimer();
            // The next step can end the veto (map change, moving players): not from inside the
            // command handler.
            Server.NextFrame(() =>
            {
                if (isVeto)
                    HandleVetoStep();
            });
            return "";
        }
    }
}
