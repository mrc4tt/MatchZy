using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Utils;
using CS2MenuManager.API.Class;
using CS2MenuManager.API.Menu;

namespace MatchZy
{
    public partial class MatchZy
    {
        // .ma -> Players: pick a player, then move them to a side or Spectator, swap them with a
        // player on the other side, make or remove them as coach, or kick them. The menu can sit
        // open while players leave, so every action looks the target up again by user id and
        // SteamID before it does anything.

        private static string AdminMenuSideName(byte teamNum) => teamNum switch
        {
            (byte)CsTeam.CounterTerrorist => "CT",
            (byte)CsTeam.Terrorist => "T",
            (byte)CsTeam.Spectator => "SPEC",
            _ => "-",
        };

        private static List<CCSPlayerController> AdminMenuHumans()
        {
            return Utilities.GetPlayers()
                .Where(p => p != null && p.IsValid && !p.IsBot && !p.IsHLTV && p.UserId.HasValue
                    && p.Connected == PlayerConnectedState.Connected)
                .OrderBy(p => p.TeamNum)
                .ThenBy(p => p.PlayerName)
                .ToList();
        }

        private CCSPlayerController? AdminMenuTarget(CCSPlayerController admin, int userId, ulong steamId)
        {
            CCSPlayerController? target = Utilities.GetPlayerFromUserid(userId);
            if (target == null || !target.IsValid || target.SteamID != steamId || target.Connected != PlayerConnectedState.Connected)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.playergone"));
                return null;
            }
            return target;
        }

        private bool AdminMenuAllowed(CCSPlayerController admin)
        {
            if (IsPlayerValid(admin) && IsPlayerAdmin(admin, "css_matchadmin", "@css/config"))
                return true;
            SendPlayerNotAdminMessage(admin);
            return false;
        }

        private void OpenAdminPlayersMenu(CCSPlayerController player, WasdMenu parent)
        {
            if (!AdminMenuAllowed(player))
                return;
            var humans = AdminMenuHumans();
            if (humans.Count == 0)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.admin.noplayers"));
                return;
            }
            var menu = new WasdMenu(M(player, "matchzy.menu.title.players"), this) { PrevMenu = parent };
            foreach (var human in humans)
            {
                int userId = human.UserId!.Value;
                ulong steamId = human.SteamID;
                menu.AddItem($"{human.PlayerName} ({AdminMenuSideName(human.TeamNum)})",
                    (p, _) => OpenAdminPlayerActionsMenu(p, menu, userId, steamId));
            }
            menu.Display(player, 0);
        }

        private void OpenAdminPlayerActionsMenu(CCSPlayerController player, WasdMenu parent, int userId, ulong steamId)
        {
            if (!AdminMenuAllowed(player))
                return;
            CCSPlayerController? target = AdminMenuTarget(player, userId, steamId);
            if (target == null)
                return;

            var menu = new WasdMenu($"{target.PlayerName} ({AdminMenuSideName(target.TeamNum)})", this) { PrevMenu = parent };
            foreach (var (team, key) in new[]
            {
                (CsTeam.CounterTerrorist, "matchzy.menu.item.movect"),
                (CsTeam.Terrorist, "matchzy.menu.item.movet"),
                (CsTeam.Spectator, "matchzy.menu.item.movespec"),
            })
            {
                if (target.TeamNum == (byte)team)
                    continue;
                CsTeam wanted = team;
                menu.AddItem(M(player, key), (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    if (!AdminMenuAllowed(p))
                        return;
                    CCSPlayerController? t = AdminMenuTarget(p, userId, steamId);
                    if (t != null)
                        AdminMovePlayer(p, t, wanted);
                });
            }
            if (target.TeamNum == (byte)CsTeam.Terrorist || target.TeamNum == (byte)CsTeam.CounterTerrorist)
                menu.AddItem(M(player, "matchzy.menu.item.swapwith"), (p, _) => OpenAdminSwapMenu(p, menu, userId, steamId));

            if (readyAvailable && !matchStarted && !isPractice && IsReadyGatePlayer(target))
            {
                bool isReady = playerReadyStatus.TryGetValue(userId, out bool readyNow) && readyNow;
                menu.AddItem(M(player, isReady ? "matchzy.menu.item.markunready" : "matchzy.menu.item.markready"), (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    if (!AdminMenuAllowed(p))
                        return;
                    CCSPlayerController? t = AdminMenuTarget(p, userId, steamId);
                    if (t == null)
                        return;
                    Log($"[AdminMenu] {p.PlayerName} marks {t.PlayerName} {(isReady ? "not ready" : "ready")}");
                    if (isReady)
                        OnPlayerUnReady(t, null);
                    else
                        OnPlayerReady(t, null);
                    ReplyToUserCommand(p, Localizer.ForPlayer(p, isReady ? "matchzy.admin.markedunready" : "matchzy.admin.markedready", t.PlayerName));
                });
            }

            if (!isPractice && !isSleep)
            {
                bool coaching = IsMatchCoach(target) || IsSpectatorCoach(target);
                menu.AddItem(M(player, coaching ? "matchzy.menu.item.removecoach" : "matchzy.menu.item.makecoach"), (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    if (!AdminMenuAllowed(p))
                        return;
                    CCSPlayerController? t = AdminMenuTarget(p, userId, steamId);
                    if (t != null)
                        AdminToggleCoach(p, t);
                });
            }

            if (target != player)
                menu.AddItem(M(player, "matchzy.menu.item.kick"), (p, _) => OpenAdminKickConfirmMenu(p, menu, userId, steamId));
            menu.Display(player, 0);
        }

        private void OpenAdminSwapMenu(CCSPlayerController player, WasdMenu parent, int userId, ulong steamId)
        {
            if (!AdminMenuAllowed(player))
                return;
            CCSPlayerController? target = AdminMenuTarget(player, userId, steamId);
            if (target == null)
                return;
            byte otherSide = target.TeamNum == (byte)CsTeam.Terrorist ? (byte)CsTeam.CounterTerrorist : (byte)CsTeam.Terrorist;
            var others = AdminMenuHumans().Where(p => p.TeamNum == otherSide && !IsMatchCoach(p)).ToList();
            if (others.Count == 0)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.admin.swapnone"));
                return;
            }
            var menu = new WasdMenu(M(player, "matchzy.menu.title.swap", target.PlayerName), this) { PrevMenu = parent };
            foreach (var other in others)
            {
                int otherUserId = other.UserId!.Value;
                ulong otherSteamId = other.SteamID;
                menu.AddItem($"{other.PlayerName} ({AdminMenuSideName(other.TeamNum)})", (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    if (!AdminMenuAllowed(p))
                        return;
                    CCSPlayerController? a = AdminMenuTarget(p, userId, steamId);
                    CCSPlayerController? b = a == null ? null : AdminMenuTarget(p, otherUserId, otherSteamId);
                    if (a != null && b != null)
                        AdminSwapPlayers(p, a, b);
                });
            }
            menu.Display(player, 0);
        }

        private void OpenAdminKickConfirmMenu(CCSPlayerController player, WasdMenu parent, int userId, ulong steamId)
        {
            if (!AdminMenuAllowed(player))
                return;
            CCSPlayerController? target = AdminMenuTarget(player, userId, steamId);
            if (target == null)
                return;
            var menu = new WasdMenu(M(player, "matchzy.menu.title.kick", target.PlayerName), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.no"), (p, _) => parent.Display(p, 0));
            menu.AddItem(M(player, "matchzy.menu.yes"), (p, o) =>
            {
                o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                if (!IsPlayerValid(p) || !IsPlayerAdmin(p, "css_kick", "@css/kick", "@css/config"))
                {
                    SendPlayerNotAdminMessage(p);
                    return;
                }
                CCSPlayerController? t = AdminMenuTarget(p, userId, steamId);
                if (t == null || !t.UserId.HasValue)
                    return;
                int kickUserId = t.UserId.Value;
                string name = t.PlayerName;
                string reason = SanitizeKickMessage(Localizer.ForPlayer(t, "matchzy.admin.kickreason"));
                Log($"[AdminMenu] {p.PlayerName} kicked {name} ({t.SteamID})");
                PrintLocalizedToAll("matchzy.admin.kicked", name);
                Server.NextFrame(() => Server.ExecuteCommand($"kickid {kickUserId} \"{reason}\""));
            });
            menu.Display(player, 0);
        }

        // Why a move is refused, as a lang key; null when it may go ahead. Moves are for the time
        // before the match starts and for practice: a move kills and respawns the player, which has
        // no place in a running round, and in a match with listed players the match config decides
        // the sides.
        private string? AdminMoveRefusal(CCSPlayerController target, CsTeam team)
        {
            if (!isPractice && matchStarted)
                return "matchzy.admin.movematchrunning";
            if (target.TeamNum == (byte)CsTeam.None)
                return "matchzy.admin.movenoteam";
            if (IsMatchCoach(target) || IsSpectatorCoach(target))
                return "matchzy.admin.movecoach";
            if (!isPractice && (team == CsTeam.Terrorist || team == CsTeam.CounterTerrorist)
                && (isMatchSetup || isVeto) && IsTeamWhitelistConfigured())
                return "matchzy.admin.moveroster";
            return null;
        }

        private void AdminMovePlayer(CCSPlayerController admin, CCSPlayerController target, CsTeam team)
        {
            if (target.TeamNum == (byte)team)
                return;
            string? refusal = AdminMoveRefusal(target, team);
            if (refusal == null && !isPractice && IsSideFull(team, target))
                refusal = "matchzy.admin.movefull";
            if (refusal != null)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, refusal, target.PlayerName));
                return;
            }
            AdminApplyMove(target, team);
            Log($"[AdminMenu] {admin.PlayerName} moved {target.PlayerName} to {team}");
            ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.moved", target.PlayerName, AdminMenuSideName((byte)team)));
        }

        private void AdminSwapPlayers(CCSPlayerController admin, CCSPlayerController a, CCSPlayerController b)
        {
            bool onSides(CCSPlayerController p) => p.TeamNum == (byte)CsTeam.Terrorist || p.TeamNum == (byte)CsTeam.CounterTerrorist;
            if (!onSides(a) || !onSides(b) || a.TeamNum == b.TeamNum)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.swapnone"));
                return;
            }
            CsTeam teamA = (CsTeam)a.TeamNum;
            CsTeam teamB = (CsTeam)b.TeamNum;
            string? refusal = AdminMoveRefusal(a, teamB);
            CCSPlayerController refused = a;
            if (refusal == null)
            {
                refusal = AdminMoveRefusal(b, teamA);
                refused = b;
            }
            if (refusal != null)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, refusal, refused.PlayerName));
                return;
            }
            AdminApplyMove(a, teamB);
            AdminApplyMove(b, teamA);
            Log($"[AdminMenu] {admin.PlayerName} swapped {a.PlayerName} and {b.PlayerName}");
            ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.swapped", a.PlayerName, b.PlayerName));
        }

        // The same path as .t / .ct / .spec: suicide, next frame the team change, then the respawn.
        // Never ChangeTeam on a live player (see SideSwitchCommand).
        private void AdminApplyMove(CCSPlayerController target, CsTeam team)
        {
            if (team == CsTeam.Spectator)
            {
                // As .spec does: a noclipping player keeps the move type into observer mode otherwise.
                CCSPlayerPawn? pawn = target.PlayerPawn?.IsValid == true ? target.PlayerPawn.Value : null;
                if (pawn != null && pawn.MoveType == MoveType_t.MOVETYPE_NOCLIP)
                    pawn.MoveType = MoveType_t.MOVETYPE_WALK;
            }
            SideSwitchCommand(target, team);
        }

        // Runs the player's own .coach / .uncoach, so every rule of those commands applies (coach
        // lists, not in a live round, coaching turned off). The player sees the reason for a refusal;
        // the admin is told a frame later whether it took effect.
        private void AdminToggleCoach(CCSPlayerController admin, CCSPlayerController target)
        {
            bool wasCoach = IsMatchCoach(target) || IsSpectatorCoach(target);
            if (!wasCoach && target.TeamNum != (byte)CsTeam.Terrorist && target.TeamNum != (byte)CsTeam.CounterTerrorist)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.coachneedsteam", target.PlayerName));
                return;
            }
            Log($"[AdminMenu] {admin.PlayerName} {(wasCoach ? "removes" : "sets")} coach {target.PlayerName}");
            if (wasCoach)
                OnUnCoachCommand(target, null);
            else
                HandleCoachCommand(target, "");

            string name = target.PlayerName;
            Server.NextFrame(() =>
            {
                if (!IsPlayerValid(admin))
                    return;
                bool isCoach = target.IsValid && (IsMatchCoach(target) || IsSpectatorCoach(target));
                string key = isCoach == wasCoach ? "matchzy.admin.coachunchanged" : isCoach ? "matchzy.admin.coachon" : "matchzy.admin.coachoff";
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, key, name));
            });
        }
    }
}
