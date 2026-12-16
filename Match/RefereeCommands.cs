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
        // The side choice after the knife round, made by an admin or a panel instead of the winning
        // team: for a team that does not answer, or a referee's ruling. Console / RCON:
        // matchzy_side_decision <stay|switch|ct|t>; the admin menu has the same under Match Control.
        [ConsoleCommand("matchzy_side_decision", "Decides the side choice after the knife round: stay, switch, ct or t (the side the knife winners play)")]
        [ConsoleCommand("css_sidedecision", "Decides the side choice after the knife round: stay, switch, ct or t (admin)")]
        public void OnSideDecisionCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!IsPlayerAdmin(player, "css_sidedecision", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            HandleSideDecisionCommand(player, command.ArgCount > 1 ? command.ArgByIndex(1) : "", AdminReply(player, command));
        }

        // Also reached from the chat dispatch (.sidedecision <stay|switch|ct|t>).
        private void HandleSideDecisionCommand(CCSPlayerController? player, string argument, Action<string>? reply = null)
        {
            if (!IsPlayerAdmin(player, "css_sidedecision", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            reply ??= AdminReply(player, null);
            string arg = argument.Trim().ToLowerInvariant();
            bool switchSides;
            switch (arg)
            {
                case "stay": switchSides = false; break;
                case "switch": case "swap": switchSides = true; break;
                // The side the knife winners play: a switch when they are on the other one.
                case "ct": switchSides = knifeWinner != (int)CsTeam.CounterTerrorist; break;
                case "t": switchSides = knifeWinner != (int)CsTeam.Terrorist; break;
                default:
                    reply("Usage: matchzy_side_decision <stay|switch|ct|t>");
                    return;
            }
            AdminSideDecision(player, switchSides, reply);
        }

        // Same steps as the winners' own .stay / .switch (StartLive closes the side vote panel).
        private void AdminSideDecision(CCSPlayerController? admin, bool switchSides, Action<string>? reply)
        {
            reply ??= AdminReply(admin, null);
            if (admin != null && !AdminMenuAllowed(admin))
                return;
            if (!isSideSelectionPhase)
            {
                reply(Localizer.ForPlayer(admin, "matchzy.admin.nosideselection"));
                return;
            }
            Log($"[SideDecision] {(admin == null ? "console" : admin.PlayerName)}: {knifeWinnerName} {(switchSides ? "switch" : "stay")}");
            // Out of the command handler: StartLive runs cfgs and restarts the game.
            Server.NextFrame(() =>
            {
                if (!isSideSelectionPhase)
                    return;
                SideSelectionTimer?.Kill();
                SideSelectionTimer = null;
                PrintLocalizedToAll("matchzy.admin.sidedecision");
                if (switchSides)
                {
                    Server.ExecuteCommand("mp_swapteams;");
                    SwapSidesInTeamData(true);
                    PrintLocalizedToAll("matchzy.knife.decidedtoswitch", knifeWinnerName);
                }
                else
                {
                    PrintLocalizedToAll("matchzy.knife.decidedtostay", knifeWinnerName);
                }
                StartLive();
            });
            if (admin == null)
                reply($"Side decision taken: {(switchSides ? "switch" : "stay")}.");
        }
    }
}
