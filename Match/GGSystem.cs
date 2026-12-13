using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public partial class MatchZy
    {
        private Dictionary<CsTeam, HashSet<int>> ggVotes = new() { { CsTeam.CounterTerrorist, new HashSet<int>() }, { CsTeam.Terrorist, new HashSet<int>() } };

        // One expiry timer per side: a shared one was killed by the other side's vote, so the first
        // side's partial votes never expired.
        private readonly Dictionary<CsTeam, CounterStrikeSharp.API.Modules.Timers.Timer?> ggResetTimers = new();

        [ConsoleCommand("css_gg", "Vote to surrender the match")]
        public void OnGGCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!IsPlayerValid(player))
                return;
            if (!isMatchLive)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggnotlive"));
                return;
            }

            if (IsHalfTimePhase())
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.gghalftime"));
                return;
            }

            var playerTeam = player!.Team;
            if (playerTeam != CsTeam.Terrorist && playerTeam != CsTeam.CounterTerrorist)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggnoteam"));
                return;
            }

            // Coaches do not play and do not vote.
            if (IsMatchCoach(player))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggcoach"));
                return;
            }

            // A surrender ends the whole series. In a BO2/BO3/BO5 that would hand over the remaining
            // maps too, so it is only allowed in a single-map match.
            if (isMatchSetup && matchConfig.NumMaps > 1)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggseries"));
                return;
            }

            (int t1score, int t2score) = GetTeamsScore();
            int playerTeamScore = 0;
            int opponentTeamScore = 0;
            string playerTeamName = GetTeamName(playerTeam);

            Team? playerMatchTeam = null;
            if (playerTeam == CsTeam.CounterTerrorist)
            {
                playerMatchTeam = reverseTeamSides["CT"];
                if (reverseTeamSides["CT"] == matchzyTeam1)
                {
                    playerTeamScore = t1score;
                    opponentTeamScore = t2score;
                }
                else
                {
                    playerTeamScore = t2score;
                    opponentTeamScore = t1score;
                }
            }
            else if (playerTeam == CsTeam.Terrorist)
            {
                playerMatchTeam = reverseTeamSides["TERRORIST"];
                if (reverseTeamSides["TERRORIST"] == matchzyTeam1)
                {
                    playerTeamScore = t1score;
                    opponentTeamScore = t2score;
                }
                else
                {
                    playerTeamScore = t2score;
                    opponentTeamScore = t1score;
                }
            }

            int scoreDifference = opponentTeamScore - playerTeamScore;
            if (scoreDifference < 6)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggnotlosing", playerTeamScore, opponentTeamScore));
                return;
            }

            var teamPlayers = playerData.Values.Where(p => IsPlayerValid(p) && p.Team == playerTeam).ToList();

            if (!player.UserId.HasValue)
                return;

            if (ggVotes[playerTeam].Contains(player.UserId.Value))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.matchmsg.ggalreadyvoted"));
                return;
            }

            ggVotes[playerTeam].Add(player.UserId.Value);

            // Sized from the players actually on the team (no coaches), not from min_players_to_ready:
            // a tournament config with min_players_to_ready 1 let a single player surrender.
            int teamSize = GetTeamPlayerCount(playerTeam);
            int votesNeeded = teamSize <= 2 ? Math.Max(1, teamSize) : teamSize - 1;

            int currentVotes = ggVotes[playerTeam].Count;

            PrintLocalizedToAll("matchzy.matchmsg.ggvoted", player.PlayerName, currentVotes, votesNeeded, playerTeamName, playerTeamScore, opponentTeamScore);

            if (currentVotes >= votesNeeded)
            {
                (int finalT1score, int finalT2score) = GetTeamsScore();
                int finalPlayerTeamScore = 0;
                int finalOpponentTeamScore = 0;

                if (playerTeam == CsTeam.CounterTerrorist)
                {
                    if (reverseTeamSides["CT"] == matchzyTeam1)
                    {
                        finalPlayerTeamScore = finalT1score;
                        finalOpponentTeamScore = finalT2score;
                    }
                    else
                    {
                        finalPlayerTeamScore = finalT2score;
                        finalOpponentTeamScore = finalT1score;
                    }
                }
                else if (playerTeam == CsTeam.Terrorist)
                {
                    if (reverseTeamSides["TERRORIST"] == matchzyTeam1)
                    {
                        finalPlayerTeamScore = finalT1score;
                        finalOpponentTeamScore = finalT2score;
                    }
                    else
                    {
                        finalPlayerTeamScore = finalT2score;
                        finalOpponentTeamScore = finalT1score;
                    }
                }

                int finalScoreDifference = finalOpponentTeamScore - finalPlayerTeamScore;
                if (finalScoreDifference < 6)
                {
                    PrintLocalizedToAll("matchzy.matchmsg.ggcancelled", playerTeamName, finalPlayerTeamScore, finalOpponentTeamScore);
                    ResetGGVotes();
                    return;
                }

                CsTeam winnerTeam = playerTeam == CsTeam.CounterTerrorist ? CsTeam.Terrorist : CsTeam.CounterTerrorist;
                string winnerTeamName = GetTeamName(winnerTeam);

                PrintLocalizedToAll("matchzy.matchmsg.ggsurrendered", playerTeamName, winnerTeamName);

                Team winnerMatchTeam = playerMatchTeam == matchzyTeam1 ? matchzyTeam2 : matchzyTeam1;
                EndSeriesWithWinner(winnerMatchTeam);
                ResetGGVotes();
            }
            else
            {
                if (ggResetTimers.TryGetValue(playerTeam, out var oldTimer))
                    oldTimer?.Kill();
                ggResetTimers[playerTeam] = AddTimer(
                    60.0f,
                    () =>
                    {
                        if (ggVotes[playerTeam].Count > 0)
                        {
                            PrintLocalizedToAll("matchzy.matchmsg.ggexpired", playerTeamName);
                            ggVotes[playerTeam].Clear();
                        }
                    }
                );
            }
        }

        // Match team name of a side (moved here from the removed FFWSystem.cs).
        private string GetTeamName(CsTeam team)
        {
            if (team == CsTeam.CounterTerrorist)
            {
                if (reverseTeamSides["CT"] == matchzyTeam1)
                {
                    return matchzyTeam1.teamName;
                }
                else
                {
                    return matchzyTeam2.teamName;
                }
            }
            else if (team == CsTeam.Terrorist)
            {
                if (reverseTeamSides["TERRORIST"] == matchzyTeam1)
                {
                    return matchzyTeam1.teamName;
                }
                else
                {
                    return matchzyTeam2.teamName;
                }
            }
            return "Unknown Team";
        }

        private void ResetGGVotes()
        {
            foreach (var timer in ggResetTimers.Values)
                timer?.Kill();
            ggResetTimers.Clear();
            ggVotes[CsTeam.CounterTerrorist].Clear();
            ggVotes[CsTeam.Terrorist].Clear();
        }

        private void OnMatchEnd()
        {
            ResetGGVotes();
        }

        public void OnSideSwitch()
        {
            ResetGGVotes();
        }
    }
}
