using System.Text;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public partial class MatchZy
    {
        // .status: one screen that answers "what is the server doing and why has the match not
        // started". Phase, match and map, score, pause, who is missing or not ready, the toggles an
        // admin changes most, demo / events / backup, and the number of setup problems .doctor found.
        [ConsoleCommand("css_matchstatus", "Shows what the match is doing right now (admin)")]
        [ConsoleCommand("css_mstatus", "Shows what the match is doing right now (admin)")]
        [ConsoleCommand("matchzy_status", "Shows what the match is doing right now")]
        public void OnMatchStatusCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!IsPlayerAdmin(player, "css_matchstatus", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            Action<string> reply = AdminReply(player, command);
            foreach (string line in BuildStatusLines(player))
                reply(line);
        }

        // Chat for a player; the command's own reply for the console, so an RCON caller gets the
        // text back (Server.PrintToConsole does not reach an RCON reply). Console text has no colors.
        private Action<string> AdminReply(CCSPlayerController? player, CommandInfo? command)
        {
            if (player != null)
                return message => { if (player.IsValid) PrintToPlayerChat(player, message); };
            if (command != null)
                return message => command.ReplyToCommand($"[MatchZy] {PlainText(message)}");
            return message => Server.PrintToConsole($"[MatchZy] {PlainText(message)}");
        }

        // Chat color codes are control characters; a console shows them as junk.
        private static string PlainText(string message)
        {
            var sb = new StringBuilder(message.Length);
            foreach (char c in message)
            {
                if (c >= ' ')
                    sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        // matchzy_ready_stall_admin_hint: a loaded match that sits in the ready-up gets its admins a
        // line with who is missing or not ready, without anyone having to ask.
        private DateTime? _readyStallSince;
        private DateTime _readyStallHintAt = DateTime.MinValue;

        private void RegisterReadyStallHint()
        {
            AddTimer(30.0f, CheckReadyStall, CounterStrikeSharp.API.Modules.Timers.TimerFlags.REPEAT);
        }

        private void CheckReadyStall()
        {
            try
            {
                int after = readyStallAdminHint.Value;
                bool waiting = after > 0 && isMatchSetup && readyAvailable && !matchStarted && !isPractice
                    && !isSleep && !isVeto && !isDryRun && !everyoneIsAdmin.Value && CountReadyGatePlayers().Players > 0;
                if (!waiting)
                {
                    _readyStallSince = null;
                    return;
                }
                DateTime now = DateTime.UtcNow;
                _readyStallSince ??= now;
                if ((now - _readyStallSince.Value).TotalSeconds < after || (now - _readyStallHintAt).TotalSeconds < after)
                    return;
                _readyStallHintAt = now;
                int minutes = (int)Math.Round((now - _readyStallSince.Value).TotalMinutes);
                foreach (var admin in Utilities.GetPlayers())
                {
                    if (admin == null || !admin.IsValid || admin.IsBot || admin.IsHLTV
                        || !IsPlayerAdmin(admin, "css_matchstatus", "@css/config"))
                        continue;
                    PrintToPlayerChat(admin, Localizer.ForPlayer(admin, "matchzy.status.stallhint", minutes));
                    foreach (string line in ReadyCheckTeamLines(admin))
                        PrintToPlayerChat(admin, line);
                }
            }
            catch (Exception e)
            {
                Log($"[ReadyStallHint FATAL] {e.Message}");
            }
        }

        private string StatusPhaseKey()
        {
            if (isSleep)
                return "matchzy.status.phase.sleep";
            if (isDryRun)
                return "matchzy.status.phase.dryrun";
            if (isPractice)
                return "matchzy.status.phase.practice";
            if (isVeto)
                return "matchzy.status.phase.veto";
            if (isPreVeto)
                return "matchzy.status.phase.preveto";
            if (isSideSelectionPhase)
                return "matchzy.status.phase.sides";
            if (matchStarted && isKnifeRound)
                return "matchzy.status.phase.knife";
            if (isMatchLive)
                return "matchzy.status.phase.live";
            return "matchzy.status.phase.warmup";
        }

        private List<string> BuildStatusLines(CCSPlayerController? viewer)
        {
            string L(string key, params object[] args) => Localizer.ForPlayer(viewer, key, args);
            string OnOff(bool on) => L(on ? "matchzy.cc.enabled" : "matchzy.cc.disabled");

            var lines = new List<string> { L("matchzy.status.header", ModuleVersion) };
            lines.Add(L("matchzy.status.phase", L(StatusPhaseKey())));

            if (isMatchSetup || matchStarted)
            {
                lines.Add(L("matchzy.status.match", liveMatchId, matchConfig.CurrentMapNumber + 1,
                    Math.Max(matchConfig.NumMaps, 1), Server.MapName));
            }
            if (matchStarted && !isPractice)
            {
                (int team1, int team2) = GetTeamsScore();
                lines.Add(L("matchzy.status.score", matchzyTeam1.teamName, team1, team2, matchzyTeam2.teamName,
                    matchzyTeam1.seriesScore, matchzyTeam2.seriesScore));
            }

            if (isPaused)
            {
                string by = unpauseData.TryGetValue("pauseTeam", out object? team) ? team as string ?? "" : "";
                lines.Add(IsCurrentPauseAuto() || by == "AUTO"
                    ? L("matchzy.status.pausedauto")
                    : L("matchzy.status.paused", string.IsNullOrEmpty(by) ? "-" : by));
            }

            // Ready-up: what the start is waiting for.
            if (readyAvailable && !matchStarted && !isPractice && !isSleep)
            {
                if (isMatchSetup)
                {
                    lines.AddRange(ReadyCheckTeamLines(viewer));
                }
                else
                {
                    int perTeam = EffectiveReadyPerTeam();
                    int total = perTeam > 0 ? perTeam * 2 : EffectiveMinimumReadyRequired();
                    int ready = perTeam > 0
                        ? CountedReadyForSide(CsTeam.CounterTerrorist, perTeam) + CountedReadyForSide(CsTeam.Terrorist, perTeam)
                        : CountReadyGatePlayers().Ready;
                    lines.Add(L("matchzy.cmd.readycheck.readyplayers", ready, total));
                    var notReady = playerData
                        .Where(kv => IsReadyGatePlayer(kv.Value) && !(playerReadyStatus.TryGetValue(kv.Key, out bool r) && r))
                        .Select(kv => kv.Value.PlayerName)
                        .ToList();
                    if (notReady.Count > 0)
                        lines.Add(L("matchzy.cmd.readycheck.notready", ShortNameList(notReady)));
                }
            }

            if (!isPractice && !isSleep)
            {
                lines.Add(L("matchzy.status.settings", OnOff(isKnifeRequired), OnOff(isPlayOutEnabled),
                    OnOff(isWhitelistRequired), OnOff(!allChatMuted)));
            }
            if (matchStarted && !isPractice)
            {
                lines.Add(L("matchzy.status.resources", OnOff(isDemoRecording),
                    OnOff(!string.IsNullOrWhiteSpace(matchConfig.RemoteLogURL)),
                    string.IsNullOrEmpty(lastMatchZyBackupFileName) ? "-" : lastMatchZyBackupFileName));
            }

            int problems = 0;
            try
            {
                problems = RunDoctorChecks(scanSignatures: false).Count(c => c.Level == DoctorLevel.Fail);
            }
            catch (Exception e)
            {
                Log($"[Status] doctor checks failed: {e.Message}");
            }
            if (problems > 0)
                lines.Add(L("matchzy.status.problems", problems));
            return lines;
        }
    }
}
