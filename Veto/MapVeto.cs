using System;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public partial class MatchZy
    {
        public bool isPreVeto = false;
        public bool isVeto = false;
        public int warningsPrinted = 0;
        public int vetoCountdownTime = 5; // In Seconds

        public bool mapChangePending = false;
        public CounterStrikeSharp.API.Modules.Timers.Timer? vetoStateTimer = null;
        public Dictionary<string, int> vetoCaptains = new() { { "team1", -1 }, { "team2", -1 } };

        public CsTeam lastVetoTeam = CsTeam.None;

        public void CreateVeto()
        {
            isDemoRecording = false;
            SwapPlayersToTeams();
            vetoCaptains["team1"] = GetTeamCaptain("team1");
            vetoCaptains["team2"] = GetTeamCaptain("team2");
            // Todo: Implement pauseOnVeto CVAR
            // if (pauseOnVeto) {
            //     Server.ExecuteCommand("mp_pause_match");
            //     isPaused = true;
            //     unpauseData["pauseTeam"] = "Admin";
            // }
            Server.ExecuteCommand("mp_warmup_end");
            Server.ExecuteCommand("mp_pause_match");
            isPaused = true;
            unpauseData["pauseTeam"] = "Admin";
            vetoStateTimer?.Kill();
            vetoStateTimer = AddTimer(1, VetoCountdown, TimerFlags.REPEAT);
            isVeto = true;
            readyAvailable = false;
            isWarmup = false;
            KillPhaseTimers();
        }

        public void VetoCountdown()
        {
            if (!isVeto)
            {
                warningsPrinted = 0;
                vetoStateTimer?.Kill();
                vetoStateTimer = null;
                return;
            }

            if (warningsPrinted >= vetoCountdownTime)
            {
                warningsPrinted = 0;
                // A captain who left during the countdown is replaced by a teammate when one is
                // there; the veto is only aborted when a team has nobody left.
                foreach (string teamKey in new[] { "team1", "team2" })
                {
                    int captain = vetoCaptains[teamKey];
                    if (!playerData.ContainsKey(captain) || !playerData[captain].IsValid)
                        vetoCaptains[teamKey] = GetTeamCaptain(teamKey);
                }
                int team1Captain = vetoCaptains["team1"];
                int team2Captain = vetoCaptains["team2"];
                if (!playerData.ContainsKey(team1Captain) || !playerData.ContainsKey(team2Captain) || !playerData[team1Captain].IsValid || !playerData[team2Captain].IsValid)
                {
                    AbortVeto();
                    vetoStateTimer?.Kill();
                    vetoStateTimer = null;
                    return;
                }

                PrintLocalizedToAll("matchzy.veto.captainfor", matchzyTeam1.teamName, playerData[team1Captain].PlayerName);
                PrintLocalizedToAll("matchzy.veto.captainfor", matchzyTeam2.teamName, playerData[team2Captain].PlayerName);

                PublishVetoStarted();
                // Stopped before the first step, so the step is not reported as "countdown".
                vetoStateTimer?.Kill();
                vetoStateTimer = null;
                HandleVetoStep();
                vetoStateTimer?.Kill();
                vetoStateTimer = null;
                return;
            }

            warningsPrinted++;
            int secondsRemaining = vetoCountdownTime - warningsPrinted + 1;
            PrintLocalizedToAll("matchzy.veto.commencing", secondsRemaining);
        }

        public void HandleVetoStep()
        {
            // As long as sides are not set for a map, either give side pick or auto-decide sides and recursively call this.
            if (matchConfig.MapSides.Count < matchConfig.Maplist.Count)
            {
                if (matchConfig.MatchSideType == "standard")
                {
                    CsTeam otherMatchTeam = lastVetoTeam;
                    if (lastVetoTeam == CsTeam.Terrorist)
                        otherMatchTeam = CsTeam.CounterTerrorist;
                    else if (lastVetoTeam == CsTeam.CounterTerrorist)
                        otherMatchTeam = CsTeam.Terrorist;
                    PromptForSideSelectionInChat(otherMatchTeam);
                }
                else
                {
                    HandleAutomaticSideSelection();
                    HandleVetoStep();
                }
            }
            else if (matchConfig.NumMaps > matchConfig.Maplist.Count)
            {
                if (matchConfig.MapsLeftInVetoPool.Count == 1)
                {
                    // Only 1 map left in the pool, add it by deduction and determine knife logic.
                    string mapName = matchConfig.MapsLeftInVetoPool[0];
                    PickMap(mapName, 0);
                    HandleAutomaticSideSelection();
                    FinishVeto();
                }
                else
                {
                    // More than 1 map in the pool and not all maps are picked; present choices as determine by config.
                    PromptForMapSelectionInChat(GetCurrentMapSelectionOption());
                }
            }
            else
            {
                FinishVeto();
            }
        }

        // matchzy_veto_step_timeout: the current ban/pick/side step is decided automatically when
        // the captain does not act in time. The token ties the timer to the step that armed it.
        private CounterStrikeSharp.API.Modules.Timers.Timer? vetoStepTimer = null;
        private int vetoStepToken = 0;

        private void CancelVetoStepTimer()
        {
            vetoStepTimer?.Kill();
            vetoStepTimer = null;
            vetoStepArmedAt = null;
            vetoStepToken++;
        }

        private void ArmVetoStepTimer()
        {
            CancelVetoStepTimer();
            int timeout = vetoStepTimeout.Value;
            if (timeout <= 0)
                return;
            int token = vetoStepToken;
            vetoStepArmedAt = DateTime.UtcNow;
            PrintLocalizedToAll("matchzy.util.vetosteptimeout", timeout);
            vetoStepTimer = AddTimer(timeout, () =>
            {
                vetoStepTimer = null;
                if (token != vetoStepToken || !isVeto)
                    return;
                AutoVetoStep();
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        // Does the pending veto step for the captain who ran out of time, through the same code
        // paths as the chat commands (so the usual chat lines and veto events are sent).
        private void AutoVetoStep()
        {
            vetoActionSource = "timeout";
            try
            {
                if (SidePickPending())
                {
                    Team team = matchzyTeam1;
                    if (lastVetoTeam == CsTeam.Terrorist)
                        team = reverseTeamSides["CT"];
                    else if (lastVetoTeam == CsTeam.CounterTerrorist)
                        team = reverseTeamSides["TERRORIST"];
                    string pickingTeam = team == matchzyTeam1 ? "team1" : "team2";
                    PrintLocalizedToAll("matchzy.util.vetonosideintime", team.teamName);
                    PickSide(CsTeam.CounterTerrorist, pickingTeam);
                    HandleVetoStep();
                    return;
                }

                string option = GetCurrentMapSelectionOption();
                if (option == "invalid" || matchConfig.MapsLeftInVetoPool.Count == 0)
                    return;
                string teamKey = option.StartsWith("team1") ? "team1" : "team2";
                Team stepTeam = teamKey == "team1" ? matchzyTeam1 : matchzyTeam2;
                int teamSide = teamSides[stepTeam] == "CT" ? (int)CsTeam.CounterTerrorist : (int)CsTeam.Terrorist;
                string map = matchConfig.MapsLeftInVetoPool[new Random().Next(matchConfig.MapsLeftInVetoPool.Count)];
                PrintLocalizedToAll("matchzy.util.vetonochoiceintime", stepTeam.teamName);
                bool done = option.EndsWith("_ban") ? BanMap(map, teamSide) : PickMap(map, teamSide);
                if (done)
                    HandleVetoStep();
            }
            catch (Exception e)
            {
                Log($"[AutoVetoStep] {e.Message}");
            }
            finally
            {
                vetoActionSource = "captain";
            }
        }

        public void PromptForMapSelectionInChat(string option)
        {
            ArmVetoStepTimer();
            string actionKey = "";
            object[] actionArgs = Array.Empty<object>();
            int client = -1;
            string stepKey = "";
            switch (option)
            {
                case "team1_ban":
                    actionKey = "matchzy.util.vetomustban";
                    actionArgs = new object[] { matchzyTeam1.teamName };
                    client = vetoCaptains["team1"];
                    stepKey = "matchzy.util.vetobanhint";
                    break;
                case "team2_ban":
                    actionKey = "matchzy.util.vetomustban";
                    actionArgs = new object[] { matchzyTeam2.teamName };
                    client = vetoCaptains["team2"];
                    stepKey = "matchzy.util.vetobanhint";
                    break;
                case "team1_pick":
                    actionKey = "matchzy.util.vetomustpick";
                    actionArgs = new object[] { matchzyTeam1.teamName, matchConfig.Maplist.Count + 1 };
                    client = vetoCaptains["team1"];
                    stepKey = "matchzy.util.vetopickhint";
                    break;
                case "team2_pick":
                    actionKey = "matchzy.util.vetomustpick";
                    actionArgs = new object[] { matchzyTeam2.teamName, matchConfig.Maplist.Count + 1 };
                    client = vetoCaptains["team2"];
                    stepKey = "matchzy.util.vetopickhint";
                    break;
            }

            if (!playerData.ContainsKey(client) || !playerData[client].IsValid)
            {
                Log($"[PromptForMapSelectionInChat] Invalid captain found with ID: {client}");
                return;
            }

            PrintLocalizedToAll(actionKey, actionArgs);

            string mapListAsString = string.Join(", ", matchConfig.MapsLeftInVetoPool);
            PrintLocalizedToAll("matchzy.veto.remainingmaps", mapListAsString);

            playerData[client].PrintToChat($"{chatPrefix} {Localizer.ForPlayer(playerData[client], stepKey)}");
        }

        [ConsoleCommand("css_pick", "Picks map")]
        public void OnPickMapCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null || command == null)
                return;
            if (command.ArgCount < 1)
                return;
            string mapArg = command.ArgByIndex(1);
            HandeMapPickCommand(player, mapArg);
        }

        [ConsoleCommand("css_ban", "Bans map")]
        public void OnBanMapCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null || command == null)
                return;
            if (command.ArgCount < 1)
                return;
            string mapArg = command.ArgByIndex(1);
            HandeMapBanCommand(player, mapArg);
        }

        public void HandeMapBanCommand(CCSPlayerController? player, string map)
        {
            if (!isVeto || SidePickPending() || player == null || map == null)
                return;

            int playerTeam = player.TeamNum;
            string currentTeamToBan;
            switch (GetCurrentMapSelectionOption())
            {
                case "team1_ban":
                    currentTeamToBan = "team1";
                    break;
                case "team2_ban":
                    currentTeamToBan = "team2";
                    break;
                case "invalid":
                case "team1_pick":
                case "team2_pick":
                default:
                    return;
            }

            if (player.UserId != vetoCaptains[currentTeamToBan])
                return;

            if (!BanMap(map, playerTeam))
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.util.vetoinvalidmap", map));
            }
            else
            {
                HandleVetoStep();
            }
        }

        public void HandeMapPickCommand(CCSPlayerController? player, string map)
        {
            if (!isVeto || SidePickPending() || player == null || map == null)
                return;

            int playerTeam = player.TeamNum;
            string currentTeamToPick;
            switch (GetCurrentMapSelectionOption())
            {
                case "team1_pick":
                    currentTeamToPick = "team1";
                    break;
                case "team2_pick":
                    currentTeamToPick = "team2";
                    break;
                case "invalid":
                case "team1_ban":
                case "team2_ban":
                default:
                    return;
            }

            if (player.UserId != vetoCaptains[currentTeamToPick])
                return;

            if (!PickMap(map, playerTeam))
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.util.vetoinvalidmap", map));
            }
            else
            {
                HandleVetoStep();
            }
        }

        public bool PickMap(string mapName, int team)
        {
            (bool mapRemoved, string mapRemovedName) = RemoveMapFromMapPool(mapName);

            if (!mapRemoved)
                return false;

            Team matchzyTeam = matchzyTeam1;

            if (team != 0)
            {
                matchzyTeam = (team == 2) ? reverseTeamSides["TERRORIST"] : reverseTeamSides["CT"];
                PrintLocalizedToAll("matchzy.util.vetopicked", matchzyTeam.teamName, mapRemovedName, matchConfig.Maplist.Count + 1);
            }

            matchConfig.Maplist.Add(mapRemovedName);

            var mapPickedEvent = new MatchZyMapPickedEvent
            {
                MatchId = liveMatchId,
                MapName = mapRemovedName,
                // 0-based like every other event (map_result, going_live, ...); the map was just added.
                MapNumber = matchConfig.Maplist.Count - 1,
                // The last map left is nobody's pick (the decider); it used to be reported as team1's.
                Team = team == 0 ? "none" : (matchzyTeam == matchzyTeam1) ? "team1" : "team2",
                Captain = VetoEventCaptain(matchzyTeam == matchzyTeam1 ? "team1" : "team2", decider: team == 0),
                Source = team == 0 ? "decider" : vetoActionSource,
            };

            PublishEvent(mapPickedEvent);

            lastVetoTeam = (CsTeam)team;

            return true;
        }

        public bool BanMap(string mapName, int team)
        {
            (bool mapRemoved, string mapRemovedName) = RemoveMapFromMapPool(mapName);

            if (!mapRemoved)
                return false;

            Team matchzyTeam = matchzyTeam1;

            if (team != 0)
            {
                matchzyTeam = (team == 2) ? reverseTeamSides["TERRORIST"] : reverseTeamSides["CT"];
                PrintLocalizedToAll("matchzy.util.vetobanned", matchzyTeam.teamName, mapRemovedName);
            }

            var mapMapVetoedEvent = new MatchZyMapVetoedEvent
            {
                MatchId = liveMatchId,
                MapName = mapRemovedName,
                Team = (matchzyTeam == matchzyTeam1) ? "team1" : "team2",
                Captain = VetoEventCaptain(matchzyTeam == matchzyTeam1 ? "team1" : "team2"),
                Source = vetoActionSource,
            };

            PublishEvent(mapMapVetoedEvent);

            lastVetoTeam = (CsTeam)team;

            return true;
        }

        private void HandleVetoCaptainLeft(int userId)
        {
            foreach (string teamKey in new[] { "team1", "team2" })
            {
                if (!vetoCaptains.TryGetValue(teamKey, out int captain) || captain != userId)
                    continue;

                int newCaptain = GetTeamCaptain(teamKey);
                if (newCaptain == -1)
                {
                    Log($"[Veto] Captain of {teamKey} left and no teammate is available - aborting the veto.");
                    AbortVeto();
                    return;
                }

                vetoCaptains[teamKey] = newCaptain;
                Team team = teamKey == "team1" ? matchzyTeam1 : matchzyTeam2;
                if (playerData.TryGetValue(newCaptain, out var newCaptainPlayer) && newCaptainPlayer.IsValid)
                    PrintLocalizedToAll("matchzy.util.vetonewcaptain", newCaptainPlayer.PlayerName, team.teamName);
                Log($"[Veto] Captain of {teamKey} left; new captain userid {newCaptain}.");
                // Re-prompt whatever the veto is waiting for (ban, pick or side) for the new captain.
                // Not during the "veto commencing" countdown: it prompts the first step itself.
                Server.NextFrame(() =>
                {
                    if (isVeto && vetoStateTimer == null)
                        HandleVetoStep();
                });
            }
        }

        public void AbortVeto()
        {
            CancelVetoStepTimer();
            // Todo: Add AbortVeto() when captain is disconnecting in-between veto
            PrintLocalizedToAll("matchzy.veto.captainleft");
            PrintLocalizedToAll("matchzy.veto.captainleft.ready");
            isPreVeto = true;
            isVeto = false;
            if (isPaused)
            {
                UnpauseMatch();
            }

            vetoCaptains = new() { { "team1", -1 }, { "team2", -1 } };
            foreach (var key in playerReadyStatus.Keys)
            {
                playerReadyStatus[key] = false;
            }

            readyAvailable = true;
            isWarmup = true;
            StartWarmup();
        }

        public void FinishVeto()
        {
            CancelVetoStepTimer();
            PrintLocalizedToAll("matchzy.veto.mapsdecided");
            matchConfig.MapsLeftInVetoPool.Clear();

            if (isPaused)
            {
                UnpauseMatch();
            }

            // If a team has a map advantage, don't print that map.
            int mapNumber = matchConfig.CurrentMapNumber;

            for (int i = mapNumber; i < matchConfig.Maplist.Count; i++)
            {
                PrintLocalizedToAll("matchzy.veto.mapnumber", i + 1 - mapNumber, matchConfig.Maplist[i]);
            }

            string currentMapName = Server.MapName;
            string mapToPlay = matchConfig.Maplist[0];

            // In case the sides don't match after selection, we check it here before writing the backup.
            // Also required if the map doesn't need to change.
            SetMapSides();
            ExecuteChangedConvars();
            foreach (var key in playerReadyStatus.Keys)
            {
                playerReadyStatus[key] = false;
            }

            if (IsMapReloadRequiredForGameMode() || mapReloadRequired || !IsSameMap(mapToPlay, currentMapName))
            {
                SetCorrectGameMode();
                //float delay = 7.0f;
                mapChangePending = true;
                // Todo: Implement displayGotvVeto cvar
                // if (displayGotvVeto) {
                //     delay += GetTvDelay();
                // }
                string nextMap = matchConfig.Maplist[matchConfig.CurrentMapNumber];
                Console.WriteLine("Changing map to: " + nextMap);
                ChangeMap(nextMap, 10);
                Console.WriteLine("Map change initiated.");
            }
            else
            {
                // Same map: the sides the veto decided (SetMapSides above) may differ from where
                // players were placed before the veto, so move them now. With a map change,
                // OnMapStart places them on the new map.
                PlaceMatchPlayers();
            }

            isWarmup = true;
            readyAvailable = true;
            isPreVeto = false;
            isVeto = false;
            StartWarmup();
        }

        // Veto captain of a team, in this order: the team's "captain" SteamID from the match config,
        // then the first connected player in roster order (panels list the captain first), then any
        // player on the team's side (no roster: .matchsetup, open teams).
        public int GetTeamCaptain(string team)
        {
            Team matchzyTeam = team == "team1" ? matchzyTeam1 : matchzyTeam2;
            int teamSide = teamSides[matchzyTeam] == "CT" ? 3 : 2;

            Dictionary<ulong, int> onSide = new();
            int firstOnSide = -1;
            foreach (var key in playerData.Keys)
            {
                var player = playerData[key];
                if (!player.IsValid || player.IsBot || player.TeamNum != teamSide)
                    continue;
                if (firstOnSide == -1)
                    firstOnSide = key;
                onSide.TryAdd(player.SteamID, key);
            }

            if (matchzyTeam.teamCaptain != 0 && onSide.TryGetValue(matchzyTeam.teamCaptain, out int configured))
                return configured;

            foreach (string rosterId in RosterPlayerIds(matchzyTeam))
            {
                if (ulong.TryParse(rosterId, out ulong steamId) && onSide.TryGetValue(steamId, out int listed))
                    return listed;
            }

            return firstOnSide;
        }

        public void SwapPlayersToTeams()
        {
            // No rosters (.matchsetup): the players chose their sides themselves, and GetPlayerTeam
            // has no team for anyone, which would send every player to None.
            if (!IsTeamWhitelistConfigured())
                return;
            foreach (var key in playerData.Keys)
            {
                var p = playerData[key];
                if (!p.IsValid || p.IsBot)
                    continue;
                CsTeam target = GetPlayerTeam(p);
                bool onPlayTeam = p.Team == CsTeam.Terrorist || p.Team == CsTeam.CounterTerrorist;
                bool toPlayTeam = target == CsTeam.Terrorist || target == CsTeam.CounterTerrorist;
                if (onPlayTeam && toPlayTeam)
                {
                    // T <-> CT: immediate, so the captains picked right after (CreateVeto) see the
                    // new sides. SwitchTeam only writes the team number on a play-team player.
                    if (p.Team != target)
                        p.SwitchTeam(target);
                }
                else
                {
                    // From or to Spectator / None: SwitchTeam from Spectator leaves the controller
                    // observing (a later respawn of it crashes) and rejects Spectator/None as a
                    // target. SwitchPlayerTeam handles both (engine join handler, kill-first).
                    SwitchPlayerTeam(p, target);
                }
            }
        }

        public string GetCurrentMapSelectionOption()
        {
            // Number of banned maps must be: original pool - (current pool + picked);
            // 7 - (4 + 2) = 1; if 4 are left and 2 were picked, 1 must have been banned.
            int mapsBanned = matchConfig.MapsPool.Count - (matchConfig.MapsLeftInVetoPool.Count + matchConfig.Maplist.Count);
            int index = matchConfig.Maplist.Count + mapsBanned;
            if (index > matchConfig.MapBanOrder.Count - 1)
            {
                return "invalid";
            }

            return matchConfig.MapBanOrder[index];
        }

        public bool SidePickPending()
        {
            return matchConfig.MapSides.Count < matchConfig.Maplist.Count && matchConfig.MatchSideType == "standard";
        }

        public void HandleAutomaticSideSelection()
        {
            if (matchConfig.MatchSideType == "random")
            {
                matchConfig.MapSides.Add(new Random().Next(0, 2) == 0 ? "team1_ct" : "team1_t");
            }
            else
            {
                matchConfig.MapSides.Add(matchConfig.MatchSideType == "never_knife" ? "team1_ct" : "knife");
            }
        }

        public (bool, string) RemoveMapFromMapPool(string mapName)
        {
            string mapRemoved = "";
            int eraseIndex = -1;
            // First check if we have a single match with a substring.
            if (mapName.Length >= 4)
            {
                for (int i = 0; i < matchConfig.MapsLeftInVetoPool.Count; i++)
                {
                    mapRemoved = matchConfig.MapsLeftInVetoPool[i];
                    if (mapRemoved.IndexOf(mapName, StringComparison.OrdinalIgnoreCase) > -1)
                    {
                        if (eraseIndex >= 0)
                        {
                            eraseIndex = -1; // If more than one match, reset and break.
                            break;
                        }

                        eraseIndex = i;
                    }
                }
            }

            // If no match or more than one match on substring, restart, this time only matching the full string.
            if (eraseIndex == -1)
            {
                for (int i = 0; i < matchConfig.MapsLeftInVetoPool.Count; i++)
                {
                    mapRemoved = matchConfig.MapsLeftInVetoPool[i];
                    if (mapRemoved == mapName)
                    {
                        eraseIndex = i;
                        break;
                    }
                }
            }

            if (eraseIndex >= 0)
            {
                mapRemoved = matchConfig.MapsLeftInVetoPool[eraseIndex];
                matchConfig.MapsLeftInVetoPool.RemoveAt(eraseIndex);
                return (true, mapRemoved);
            }

            if (mapName.IndexOf("cobble", StringComparison.OrdinalIgnoreCase) > -1)
            {
                // Because Cobblestone is the only map that's actually misspelled, we re-run the code if the input contained
                // "cobble" but there was no match, this time using "cbble" instead, which will match de_cbble.
                return RemoveMapFromMapPool("cbble");
            }

            return (false, mapRemoved);
        }

        public void PromptForSideSelectionInChat(CsTeam team)
        {
            ArmVetoStepTimer();
            string mapName = matchConfig.Maplist[^1];
            Team matchzyTeam = (team == CsTeam.CounterTerrorist) ? reverseTeamSides["CT"] : reverseTeamSides["TERRORIST"];
            string teamString = (matchzyTeam == matchzyTeam1) ? "team1" : "team2";

            PrintLocalizedToAll("matchzy.util.vetomustpickside", matchzyTeam.teamName, mapName);

            int client = vetoCaptains[teamString];
            if (!playerData.ContainsKey(client) || !playerData[client].IsValid)
                return;

            playerData[client].PrintToChat($"{chatPrefix} {Localizer.ForPlayer(playerData[client], "matchzy.util.vetosidehint")}");
        }

        public bool ValidateMapBanLogic()
        {
            // Rules live in MatchConfigLogic (Logic/, unit tested).
            string error = MatchConfigLogic.ValidateMapBanOrder(matchConfig.MapBanOrder, matchConfig.MapsPool.Count, matchConfig.NumMaps);
            if (error == "")
                return true;
            Log($"[ValidateMapBanLogic] {error}");
            return false;
        }

        public void HandleSideChoice(CsTeam side, int client)
        {
            if (!SidePickPending())
            {
                // No side selection is done by players in this case.
                return;
            }

            Team team = matchzyTeam1;

            if (lastVetoTeam == CsTeam.Terrorist)
                team = reverseTeamSides["CT"];
            else if (lastVetoTeam == CsTeam.CounterTerrorist)
                team = reverseTeamSides["TERRORIST"];

            string pickingTeam = (team == matchzyTeam1) ? "team1" : "team2";

            if (client != vetoCaptains[pickingTeam])
            {
                // Only captain can select a side.
                return;
            }

            PickSide(side, pickingTeam);
            HandleVetoStep();
        }

        public void PickSide(CsTeam side, string team)
        {
            if (side == CsTeam.CounterTerrorist)
            {
                matchConfig.MapSides.Add(team == "team1" ? "team1_ct" : "team1_t");
            }
            else
            {
                matchConfig.MapSides.Add(team == "team1" ? "team1_t" : "team1_ct");
            }

            int mapNumber = matchConfig.Maplist.Count - 1;

            string mapName = matchConfig.Maplist[mapNumber];

            string sideFormatted = (side == CsTeam.CounterTerrorist) ? "CT" : "T";

            Team matchzyTeam = (team == "team1") ? matchzyTeam1 : matchzyTeam2;

            PrintLocalizedToAll("matchzy.util.vetoelectedside", matchzyTeam.teamName, sideFormatted, mapName);

            var sidePickedEvent = new MatchZySidePickedEvent
            {
                MatchId = liveMatchId,
                MapName = mapName,
                MapNumber = mapNumber, // 0-based, like the other events
                Team = (matchzyTeam == matchzyTeam1) ? "team1" : "team2",
                Side = sideFormatted.ToLower(),
                Captain = VetoEventCaptain(team),
                Source = vetoActionSource,
            };
            PublishEvent(sidePickedEvent);
        }

        // Set from the match config's veto_first (null = decide as before).
        private Team? vetoFirstTeam = null;

        public void GenerateDefaultVetoSetup()
        {
            Team startingVetoTeam = vetoFirstTeam ?? matchzyTeam1;
            if (vetoFirstTeam != null)
            {
                // veto_first from the match config wins.
            }
            else if (lastVetoTeam == CsTeam.CounterTerrorist)
            {
                if (reverseTeamSides["CT"] == matchzyTeam1)
                    startingVetoTeam = matchzyTeam2;
                if (reverseTeamSides["CT"] == matchzyTeam2)
                    startingVetoTeam = matchzyTeam1;
            }
            else if (lastVetoTeam == CsTeam.Terrorist)
            {
                if (reverseTeamSides["TERRORIST"] == matchzyTeam1)
                    startingVetoTeam = matchzyTeam2;
                if (reverseTeamSides["TERRORIST"] == matchzyTeam2)
                    startingVetoTeam = matchzyTeam1;
            }

            switch (matchConfig.NumMaps)
            {
                case 1:
                    int numberOfBans = matchConfig.MapsPool.Count - 1; // Last map either played by default or ignored.
                    for (int i = 0; i < numberOfBans; i++)
                    {
                        matchConfig.MapBanOrder.Add(i % 2 == 0 ? (startingVetoTeam == matchzyTeam1 ? "team1_ban" : "team2_ban") : (startingVetoTeam == matchzyTeam1 ? "team2_ban" : "team1_ban"));
                    }

                    break;

                case 2:
                    // ban, ban, pick, pick needs a pool of at least 4. With 3 maps the two bans left one
                    // map, the "1 left" branch made it the only map and the BO2 stalled after map 1.
                    if (matchConfig.MapsPool.Count >= 4)
                    {
                        matchConfig.MapBanOrder.Add(startingVetoTeam == matchzyTeam1 ? "team1_ban" : "team2_ban");
                        matchConfig.MapBanOrder.Add(startingVetoTeam == matchzyTeam1 ? "team2_ban" : "team1_ban");
                    }
                    else if (matchConfig.MapsPool.Count == 3)
                    {
                        matchConfig.MapBanOrder.Add(startingVetoTeam == matchzyTeam1 ? "team1_ban" : "team2_ban");
                    }
                    matchConfig.MapBanOrder.Add(startingVetoTeam == matchzyTeam1 ? "team1_pick" : "team2_pick");
                    matchConfig.MapBanOrder.Add(startingVetoTeam == matchzyTeam1 ? "team2_pick" : "team1_pick");

                    break;

                default:
                    // Bo3 with 7 maps as an example.
                    // For this to work, a Bo3 requires a map pool of at least 5.
                    if (matchConfig.MapsPool.Count >= matchConfig.NumMaps + 2)
                    {
                        // 7 >= 3 + 2
                        int numberOfPicks = matchConfig.NumMaps - 1; // 2 picks in a Bo3
                        int totalNumberOfBans = matchConfig.MapsPool.Count - 1 - numberOfPicks;
                        // Determine how many bans before we start picking (may be 0):
                        int numberOfStartBans = matchConfig.NumMaps >= 5 ? totalNumberOfBans : matchConfig.MapsPool.Count - (matchConfig.NumMaps + 2); // Bo3 with 7 maps: 7 - (3 + 2) = 2
                        if (numberOfStartBans > 0)
                        {
                            // == 2
                            for (int i = 0; i < numberOfStartBans; i++)
                            {
                                matchConfig.MapBanOrder.Add(matchConfig.MapBanOrder.Count % 2 == 0 ? (startingVetoTeam == matchzyTeam1 ? "team1_ban" : "team2_ban") : (startingVetoTeam == matchzyTeam1 ? "team2_ban" : "team1_ban"));
                            }
                        }

                        // After the initial bans, add the picks:
                        for (int i = 0; i < numberOfPicks; i++)
                        {
                            matchConfig.MapBanOrder.Add(matchConfig.MapBanOrder.Count % 2 == 0 ? (startingVetoTeam == matchzyTeam1 ? "team1_pick" : "team2_pick") : (startingVetoTeam == matchzyTeam1 ? "team2_pick" : "team1_pick"));
                        }

                        // Determine how many bans to append to the end (may be 0):
                        int numberOfEndBans = totalNumberOfBans - numberOfStartBans;
                        if (numberOfEndBans > 0)
                        {
                            // == 2
                            for (int i = 0; i < numberOfEndBans; i++)
                            {
                                matchConfig.MapBanOrder.Add(matchConfig.MapBanOrder.Count % 2 == 0 ? (startingVetoTeam == matchzyTeam1 ? "team1_ban" : "team2_ban") : (startingVetoTeam == matchzyTeam1 ? "team2_ban" : "team1_ban"));
                            }
                        }
                    }
                    else
                    {
                        // else we just alternate picks and ignore the last map.
                        for (int i = 0; i < matchConfig.NumMaps; i++)
                        {
                            matchConfig.MapBanOrder.Add(i % 2 == 0 ? (startingVetoTeam == matchzyTeam1 ? "team1_pick" : "team2_pick") : (startingVetoTeam == matchzyTeam1 ? "team2_pick" : "team1_pick"));
                        }
                    }

                    break;
            }
        }

        public void SkipVeto()
        {
            // CreateVeto paused the match for the veto (mp_pause_match, pauseTeam "Admin") and runs
            // the countdown timer: skipping left both behind, so warmup started engine-paused.
            if (isVeto)
            {
                vetoStateTimer?.Kill();
                vetoStateTimer = null;
                Server.ExecuteCommand("mp_unpause_match");
                isPaused = false;
                unpauseData["ct"] = false;
                unpauseData["t"] = false;
                unpauseData["pauseTeam"] = "";
            }
            // Skipping only flipped the flags: the map list and the sides stayed empty (or half
            // filled), so the series stopped after its first map (HandleMatchEnd read past the end
            // of Maplist). Fill both the way a finished veto leaves them, the current map first.
            CompleteMapListForSkippedVeto();
            if (matchConfig.Maplist.Count > 0)
            {
                FinishVeto();
                return;
            }
            isWarmup = true;
            readyAvailable = true;
            isPreVeto = false;
            isVeto = false;
            StartWarmup();
        }

        private void CompleteMapListForSkippedVeto()
        {
            var pool = new List<string>(matchConfig.MapsLeftInVetoPool);
            // Nothing picked yet: play the map the server is on first, when it is in the pool.
            if (matchConfig.Maplist.Count == 0)
            {
                int current = pool.FindIndex(m => IsSameMap(m, Server.MapName));
                if (current > 0)
                {
                    string map = pool[current];
                    pool.RemoveAt(current);
                    pool.Insert(0, map);
                }
            }
            foreach (string map in pool)
            {
                if (matchConfig.Maplist.Count >= matchConfig.NumMaps)
                    break;
                if (!matchConfig.Maplist.Contains(map))
                    matchConfig.Maplist.Add(map);
            }
            while (matchConfig.MapSides.Count < matchConfig.Maplist.Count)
            {
                matchConfig.MapSides.Add(matchConfig.MatchSideType switch
                {
                    "never_knife" => "team1_ct",
                    "random" => new Random().Next(0, 2) == 0 ? "team1_ct" : "team1_t",
                    _ => "knife",
                });
            }
        }
    }
}
