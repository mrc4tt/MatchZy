using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Utils;
using CS2MenuManager.API.Class;
using CS2MenuManager.API.Menu;

namespace MatchZy
{
    public partial class MatchZy
    {
        // CS2MenuManager is an OPTIONAL runtime dependency. Its assembly is only
        // JIT-resolved on the first touch of a menu type (WasdMenu), which happens
        // inside the OpenX menu-builder methods, never at Load(). If the shared
        // plugin isn't installed, that first touch throws FileNotFound/TypeLoad on
        // the NextFrame callback. Route every menu open through here so a missing
        // optional dep degrades to a chat message instead of crashing the frame.
        // `open` must be a method group whose body is the first WasdMenu reference -
        // this wrapper itself references no menu type, so it always JIT-resolves.
        private void OpenMenuGuarded(CCSPlayerController player, Action<CCSPlayerController> open)
        {
            try
            {
                open(player);
                if (player.IsValid)
                {
                    _centerMenuHolders.Add(player.Slot);
                    _centerMenuSeenAt[player.Slot] = DateTime.UtcNow;
                }
            }
            catch (Exception e) when (e is FileNotFoundException || e is TypeLoadException || e is FileLoadException)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.menu.menumanagermissing"));
                Log($"[Menu] CS2MenuManager not available: {e.Message}");
            }
            catch (Exception e)
            {
                // Runs from a NextFrame callback: a menu that fails to build must not throw there.
                Log($"[Menu FATAL] {e.Message}");
            }
        }

        // Center-panel menu gate. A WasdMenu repaints the center HTML panel every tick, and the ready
        // panel, classic ready hint, tech pause box, .timer and spawn-marker hover wrote over it, so
        // the menu flickered (.matchadmin / .matchsetup during the ready-up, .nades with .timer on).
        // Those writers skip a player whose menu is open. Slots are added in OpenMenuGuarded, so the
        // menu library is only asked (MenuStillOpen) after it has loaded.
        private readonly HashSet<int> _centerMenuHolders = new();
        // When the library last reported the slot's menu as open (or when it was opened here). The
        // library can report "no menu" for a moment right after Display and between two wizard
        // steps; taking that at face value dropped the slot for good, so every gate (ready panel,
        // use key, buy menu block) stopped seeing the menu. A slot is only dropped after the menu
        // has been gone for half a second.
        private readonly Dictionary<int, DateTime> _centerMenuSeenAt = new();
        private static readonly TimeSpan CenterMenuGoneAfter = TimeSpan.FromMilliseconds(500);

        private bool IsCenterMenuOpen(CCSPlayerController player)
        {
            if (_centerMenuHolders.Count == 0 || !_centerMenuHolders.Contains(player.Slot))
                return false;
            bool open;
            try
            {
                open = MenuStillOpen(player);
            }
            catch (Exception)
            {
                open = false;
            }
            DateTime now = DateTime.UtcNow;
            if (open)
            {
                _centerMenuSeenAt[player.Slot] = now;
                return true;
            }
            if (_centerMenuSeenAt.TryGetValue(player.Slot, out DateTime seenAt) && now - seenAt < CenterMenuGoneAfter)
                return true;
            _centerMenuHolders.Remove(player.Slot);
            _centerMenuSeenAt.Remove(player.Slot);
            return false;
        }

        // Own method so the menu type is only JIT-resolved here, never in the always-run callers.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool MenuStillOpen(CCSPlayerController player)
        {
            return MenuManager.GetActiveMenu(player) != null;
        }

        // Pre-JIT the CS2MenuManager assembly on a BACKGROUND thread at Load. Without this the whole
        // menu dependency graph is assembly-loaded + JIT'd on the game thread at the FIRST menu open
        // (observed: .nades -> 1772ms frame stall -> recv queue overflow for every client). Doing the
        // first touch inside Task.Run moves that cost off the game thread; the later real open finds
        // everything warm. The optional-dependency invariant is preserved: this method itself contains
        // no menu type (so it always JIT-resolves), the touch happens inside the task, and a missing
        // plugin just lands in the catch - plugin keeps running, menus degrade as before.
        private static bool _menuWarmupStarted;
        public void WarmupMenuAssembly()
        {
            if (_menuWarmupStarted)
                return;
            _menuWarmupStarted = true;
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    TouchMenuTypes();
                }
                catch (Exception e) when (e is System.IO.FileNotFoundException or System.IO.FileLoadException or TypeLoadException)
                {
                    // Optional dependency not installed: say what that means instead of the exception name.
                    Log("CS2MenuManager is not installed: the in-game menus (.matchadmin, .matchsetup, ...) are off. Everything else works.");
                }
                catch (Exception e)
                {
                    Log($"[Menu] CS2MenuManager failed to load: {e.GetType().Name}: {e.Message}");
                }
            });
        }

        // First menu-type touch - kept in its own method so its JIT (and the assembly load it
        // triggers) happens only when invoked from the warmup task, never on the Load path.
        private static void TouchMenuTypes()
        {
            _ = typeof(WasdMenu).Assembly.FullName;
        }

        [ConsoleCommand("css_matchadmin", "Opens the MatchZy admin chat menu")]
        [ConsoleCommand("css_ma", "Opens the MatchZy admin chat menu")]
        public void OnMatchAdminCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
            {
                ReplyToUserCommand(player, "matchadmin must be run from a client (chat menu).");
                return;
            }
            if (!IsPlayerAdmin(player, "css_matchadmin", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            // Without the optional menu plugin: the same things as chat commands, and where to get it.
            if (!IsMenuManagerInstalled())
            {
                SendAdminMenuFallback(player);
                return;
            }
            // Defer so menu render isn't clobbered when entered via .chat dispatch.
            // Re-validated: the player can leave before the next frame.
            Server.NextFrame(() => { if (IsPlayerValid(player)) OpenMenuGuarded(player, OpenMatchAdminMenu); });
        }

        // .ma on a server without CS2MenuManager. A new server owner types .ma first and used to
        // get one line saying a plugin is missing; this lists the commands behind the menu's
        // sections instead. No menu type in here.
        private void SendAdminMenuFallback(CCSPlayerController player)
        {
            PrintToPlayerChat(player, M(player, "matchzy.admin.nomenu.header"));
            PrintHelpLine(player, "matchzy.help.line", M(player, "matchzy.menu.title.modes"), ".match .scrim .prac .exitprac .warmup");
            PrintHelpLine(player, "matchzy.help.line", M(player, "matchzy.menu.title.control"), ".start .restart .endmatch .restore <round> .map <name>");
            PrintHelpLine(player, "matchzy.help.line", M(player, "matchzy.menu.title.pause"), ".fp .fup .pause .unpause .tech");
            PrintHelpLine(player, "matchzy.help.line", M(player, "matchzy.menu.title.settings"), ".kr .whitelist .friendlyfire .allchat .teamsize <n>");
            PrintHelpLine(player, "matchzy.help.line", M(player, "matchzy.menu.item.status"), ".status .doctor .mhelp");
            player.PrintToChat($" {M(player, "matchzy.admin.nomenu.install")}");
        }

        // Menu text in the player's own language. No menu type in here, so it is safe on any path.
        private string M(CCSPlayerController player, string key, params object[] args)
            => Localizer.ForPlayer(player, key, args);

        // Own method (never inlined) so the menu assembly is only resolved inside it; a missing
        // CS2MenuManager lands in the catch of the caller instead of failing the caller's own JIT.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static void ProbeMenuAssembly()
        {
            _ = typeof(WasdMenu).Assembly.FullName;
        }

        private static bool IsMenuManagerInstalled()
        {
            try
            {
                ProbeMenuAssembly();
                return true;
            }
            catch (Exception e) when (e is FileNotFoundException || e is TypeLoadException || e is FileLoadException)
            {
                return false;
            }
        }

        private void OpenMatchAdminMenu(CCSPlayerController player)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.admin"), this);
            menu.AddItem(M(player, "matchzy.menu.title.quick"), (p, _) => OpenAdminQuickStartMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.item.status"), (p, o) =>
            {
                o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                foreach (string line in BuildStatusLines(p))
                    PrintToPlayerChat(p, line);
            });
            menu.AddItem(M(player, "matchzy.menu.item.newsetup"), (p, _) => OnMatchSetupCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.title.control"), (p, _) => OpenMatchControlMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.item.pausemenu"), (p, _) => OpenPauseMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.title.ready"), (p, _) => OpenAdminReadyMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.title.players"), (p, _) => OpenAdminPlayersMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.title.settings"), (p, _) => OpenAdminSettingsMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.title.maps"), (p, _) => OpenAdminMapMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.title.modes"), (p, _) => OpenModesMenu(p, menu));
            menu.Display(player, 0);
        }

        // .ma -> Quick start: the three things a new admin wants first, by what they do instead of
        // by command name, each followed by one chat line saying what happens next.
        private void OpenAdminQuickStartMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.quick"), this) { PrevMenu = parent };
            void Item(string labelKey, Action<CCSPlayerController> start, Func<bool> worked, string hintKey)
            {
                menu.AddItem(M(player, labelKey), (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    start(p);
                    // The mode commands switch over a moment later (cfg, restart); the hint follows
                    // only when the switch happened, so a refusal is not followed by "match mode is on".
                    AddTimer(1.0f, () =>
                    {
                        if (IsPlayerValid(p) && worked())
                            PrintToPlayerChat(p, Localizer.ForPlayer(p, hintKey));
                    });
                });
            }
            Item("matchzy.menu.item.quickmatch", p => OnMatchCommand(p, null),
                () => readyAvailable && !matchStarted && !isPractice && isMatchModeEnabled, "matchzy.admin.quick.match");
            Item("matchzy.menu.item.quickscrim", p => OnScrimCommand(p, null),
                () => readyAvailable && !matchStarted && !isPractice && !isMatchModeEnabled, "matchzy.admin.quick.match");
            Item("matchzy.menu.item.quickprac", p => OnPracCommand(p, null), () => isPractice, "matchzy.admin.quick.prac");
            menu.AddItem(M(player, "matchzy.menu.item.quicksetup"), (p, _) => OnMatchSetupCommand(p, null));
            menu.Display(player, 0);
        }

        // Yes / No before an action that cannot be taken back. "No" is the first entry, so a
        // double press of E does not confirm.
        private void OpenAdminConfirmMenu(CCSPlayerController player, WasdMenu parent, string what, Action<CCSPlayerController> action)
        {
            var menu = new WasdMenu($"{what}?", this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.no"), (p, _) => parent.Display(p, 0));
            menu.AddItem(M(player, "matchzy.menu.yes"), (p, o) =>
            {
                o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                action(p);
            });
            menu.Display(player, 0);
        }

        // .ma -> Change Map: the maps of matchzymaps.cfg. The change itself is .map (not while a
        // match is running).
        private void OpenAdminMapMenu(CCSPlayerController player, WasdMenu parent)
        {
            if (mapRotationList.Count == 0)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.menu.setupnomaps"));
                return;
            }
            var menu = new WasdMenu(M(player, "matchzy.menu.title.maps"), this) { PrevMenu = parent };
            foreach (string map in mapRotationList)
            {
                string capturedMap = map;
                menu.AddItem(map, (p, _) => OpenAdminConfirmMenu(p, menu, capturedMap, admin => HandleMapChangeCommand(admin, capturedMap)));
            }
            menu.Display(player, 0);
        }

        // .ma -> Match Control -> Veto (only during a veto): take the pending ban / pick / side step
        // for the team whose turn it is, or skip the veto.
        private void OpenAdminVetoMenu(CCSPlayerController player, WasdMenu parent)
        {
            if (!isVeto && !isPreVeto)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.novetotoskip"));
                return;
            }
            var menu = new WasdMenu(M(player, "matchzy.menu.title.veto"), this) { PrevMenu = parent };
            (string team, string action) = VetoPendingStep();
            if (action != "")
            {
                string teamName = team == "team1" ? matchzyTeam1.teamName : matchzyTeam2.teamName;
                IEnumerable<string> choices = action == "side" ? new[] { "ct", "t" } : new List<string>(matchConfig.MapsLeftInVetoPool);
                foreach (string choice in choices)
                {
                    string value = choice;
                    menu.AddItem($"{teamName} {action}: {(action == "side" ? value.ToUpperInvariant() : value)}", (p, o) =>
                    {
                        o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                        if (!AdminMenuAllowed(p))
                            return;
                        string error = TakeVetoStepFor(team, action, value);
                        Log($"[AdminMenu] {p.PlayerName} veto step {team} {action} {value}: {(error == "" ? "ok" : error)}");
                        if (error != "")
                            ReplyToUserCommand(p, error);
                    });
                }
            }
            menu.AddItem(M(player, "matchzy.menu.item.skipveto"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.skipveto"), admin => OnSkipVetoCommand(admin, null)));
            menu.Display(player, 0);
        }

        // .ma -> Ready-up: what an admin does when the start hangs on the ready phase.
        private void OpenAdminReadyMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.ready"), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.item.readyall"), (p, o) =>
            {
                o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                AdminMarkEveryoneReady(p);
            });
            menu.AddItem(M(player, "matchzy.menu.item.addtime", 1), (p, _) => HandleAddReadyTimeCommand(p, "60"));
            menu.AddItem(M(player, "matchzy.menu.item.addtime", 5), (p, _) => HandleAddReadyTimeCommand(p, "300"));
            menu.AddItem(M(player, "matchzy.menu.item.teamsize", EffectiveMinimumReadyRequired()), (p, _) => OpenAdminTeamSizeMenu(p, menu));
            menu.Display(player, 0);
        }

        private void OpenAdminTeamSizeMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.teamsize"), this) { PrevMenu = parent };
            foreach (int size in new[] { 1, 2, 4, 6, 8, 10 })
            {
                int captured = size;
                menu.AddItem(size.ToString(), (p, o) =>
                {
                    o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                    HandleReadyRequiredCommand(p, captured.ToString());
                });
            }
            menu.Display(player, 0);
        }

        // Every player who counts for the start and has not typed .ready is marked ready through
        // their own .ready, so the ready panel, the tags and the start check follow as usual.
        private void AdminMarkEveryoneReady(CCSPlayerController admin)
        {
            if (!AdminMenuAllowed(admin))
                return;
            if (!readyAvailable || matchStarted || isPractice)
            {
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.cmd.readycheck.unavailable"));
                return;
            }
            var waiting = playerData
                .Where(kv => IsReadyGatePlayer(kv.Value) && !(playerReadyStatus.TryGetValue(kv.Key, out bool ready) && ready))
                .Select(kv => kv.Value)
                .ToList();
            Log($"[AdminMenu] {admin.PlayerName} marked {waiting.Count} player(s) ready");
            foreach (var waitingPlayer in waiting)
                OnPlayerReady(waitingPlayer, null);
            ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.readyall", waiting.Count));
        }

        private void OpenMatchControlMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.control"), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.item.forcestart"), (p, _) => OnStartCommand(p, null));
            // Restore the current round from its backup. OnRestartRoundCommand is the practice-only
            // .rs and did nothing in a match.
            menu.AddItem(M(player, "matchzy.menu.item.restartround"), (p, _) => OnRestoreCurrentRoundCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.restoreround"), (p, _) => OpenRestoreRoundMenu(p, menu));
            if (isSideSelectionPhase)
            {
                menu.AddItem(M(player, "matchzy.menu.item.sidestay"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.sidestay"), admin => AdminSideDecision(admin, false, null)));
                menu.AddItem(M(player, "matchzy.menu.item.sideswitch"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.sideswitch"), admin => AdminSideDecision(admin, true, null)));
            }
            if (isVeto || isPreVeto)
                menu.AddItem(M(player, "matchzy.menu.title.veto"), (p, _) => OpenAdminVetoMenu(p, menu));
            menu.AddItem(M(player, "matchzy.menu.item.restartmatch"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.restartmatch"), admin => OnRestartMatchCommand(admin, null)));
            menu.AddItem(M(player, "matchzy.menu.item.forceend"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.forceend"), admin => OnEndMatchCommand(admin, null)));
            menu.AddItem(M(player, "matchzy.menu.item.stopmatch"), (p, _) => OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.stopmatch"), admin => OnStopMatchCommand(admin, null)));
            menu.Display(player, 0);
        }

        // One restorable backup in the restore menu.
        private sealed record BackupMenuEntry(string FileName, string Label);

        // .ma -> Match Control -> Restore Round: pick a round from a list instead of typing
        // !restore <round> / !loadbackup <file>. In a live match the list is this map's round
        // backups (newest round first); with no live match (after a crash or restart) it is the
        // newest backup files on disk across all matches, like .backup. Every pick asks for a
        // confirmation, and the restore itself is the same RestoreRoundBackup the commands use.
        private void OpenRestoreRoundMenu(CCSPlayerController player, WasdMenu parent)
        {
            if (!IsPlayerAdmin(player, "css_restore", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            bool live = isMatchLive;
            List<BackupMenuEntry> entries = live ? LiveBackupMenuEntries(player) : DiskBackupMenuEntries(player);
            if (entries.Count == 0)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, live ? "matchzy.backupmsg.nobackupsformatch" : "matchzy.backupmsg.nobackups"));
                return;
            }

            var menu = new WasdMenu(M(player, live ? "matchzy.menu.title.restoreround" : "matchzy.menu.title.restorebackup"), this) { PrevMenu = parent };
            if (live && !string.IsNullOrEmpty(lastMatchZyBackupFileName))
                {
                string previous = M(player, "matchzy.menu.item.previousround");
                menu.AddItem(previous, (p, _) => OpenRestoreConfirmMenu(p, menu, new BackupMenuEntry(lastMatchZyBackupFileName, previous), true));
            }
            foreach (var entry in entries)
                menu.AddItem(entry.Label, (p, _) => OpenRestoreConfirmMenu(p, menu, entry, live));
            menu.Display(player, 0);
        }

        private void OpenRestoreConfirmMenu(CCSPlayerController player, WasdMenu parent, BackupMenuEntry entry, bool live)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.restoreconfirm", entry.Label), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.item.yesrestore"), (p, o) =>
            {
                o.PostSelectAction = CS2MenuManager.API.Enum.PostSelectAction.Close;
                // The menu can sit open while the match moves on: re-check before restoring.
                if (!IsPlayerAdmin(p, "css_restore", "@css/config"))
                {
                    SendPlayerNotAdminMessage(p);
                    return;
                }
                if (live && !isMatchLive)
                {
                    ReplyToUserCommand(p, Localizer.ForPlayer(p, "matchzy.backupmsg.matchnotlive"));
                    return;
                }
                Log($"[RestoreMenu] {p.PlayerName} restores {entry.FileName}");
                RestoreRoundBackup(p, entry.FileName);
            });
            menu.AddItem(M(player, "matchzy.menu.no"), (p, _) => parent.Display(p, 0));
            menu.Display(player, 0);
        }

        // This map's round backups of the live match, newest round first.
        private List<BackupMenuEntry> LiveBackupMenuEntries(CCSPlayerController player)
        {
            var entries = new List<BackupMenuEntry>();
            string prefix = $"matchzy_{liveMatchId}_{matchConfig.CurrentMapNumber}_round";
            var rounds = GetBackups(liveMatchId.ToString())
                .Select(path => Path.GetFileName(path))
                .Where(name => name.StartsWith(prefix, StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                .Select(name => (name, ok: int.TryParse(name[prefix.Length..^5], out int round), round))
                .Where(x => x.ok)
                .OrderByDescending(x => x.round)
                .Take(15);
            string backupDir = Path.Combine(Server.GameDirectory, "csgo", "MatchZyDataBackup");
            foreach (var (name, _, round) in rounds)
            {
                var data = BackupMenuInfo(Path.Combine(backupDir, name));
                string score = data == null ? "" : $" | {data.GetValueOrDefault("team1_score", "0")}-{data.GetValueOrDefault("team2_score", "0")}";
                string ago = data != null && DateTime.TryParse(data.GetValueOrDefault("timestamp", ""), out var t) ? $" | {BackupTimeAgo(player, DateTime.Now - t, false)}" : "";
                entries.Add(new BackupMenuEntry(name, $"{M(player, "matchzy.menu.round", round)}{score}{ago}"));
            }
            return entries;
        }

        // What the restore menu shows of a backup file. The menu is opened in the middle of a match
        // and read and parsed up to 15 backup files on every open, each with the whole round state
        // in it. The few fields the labels need are kept per file until the file changes (a round
        // backup is written once, then once more when the engine's own file is added to it).
        private static readonly string[] BackupMenuFields = { "matchid", "map_name", "round", "team1_score", "team2_score", "timestamp" };
        private readonly Dictionary<string, (DateTime Mtime, long Length, Dictionary<string, string>? Info)> _backupMenuInfo = new();

        private Dictionary<string, string>? BackupMenuInfo(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                _backupMenuInfo.Remove(path);
                return null;
            }
            DateTime mtime = file.LastWriteTimeUtc;
            long length = file.Length;
            if (_backupMenuInfo.TryGetValue(path, out var hit) && hit.Mtime == mtime && hit.Length == length)
                return hit.Info;
            var data = ParseBackupFile(path);
            Dictionary<string, string>? info = null;
            if (data != null)
            {
                info = new Dictionary<string, string>();
                foreach (string field in BackupMenuFields)
                    if (data.TryGetValue(field, out var value))
                        info[field] = value;
            }
            // Old matches' files are never asked for again: start over rather than grow.
            if (_backupMenuInfo.Count >= 256)
                _backupMenuInfo.Clear();
            _backupMenuInfo[path] = (mtime, length, info);
            return info;
        }

        // No live match: the newest backup files on disk, across all matches (crash recovery).
        private List<BackupMenuEntry> DiskBackupMenuEntries(CCSPlayerController player)
        {
            var entries = new List<BackupMenuEntry>();
            string backupDir = Path.Combine(Server.GameDirectory, "csgo", "MatchZyDataBackup");
            if (!Directory.Exists(backupDir))
                return entries;
            var files = new DirectoryInfo(backupDir).GetFiles("matchzy_*.json")
                .OrderByDescending(f => f.LastWriteTime)
                .Take(10);
            foreach (var file in files)
            {
                var data = BackupMenuInfo(file.FullName);
                if (data == null)
                    continue;
                string ago = DateTime.TryParse(data.GetValueOrDefault("timestamp", ""), out var t) ? $" | {BackupTimeAgo(player, DateTime.Now - t, true)}" : "";
                entries.Add(new BackupMenuEntry(file.Name,
                    $"#{data.GetValueOrDefault("matchid", "?")} {data.GetValueOrDefault("map_name", "?")} R{data.GetValueOrDefault("round", "?")}" +
                    $" | {data.GetValueOrDefault("team1_score", "0")}-{data.GetValueOrDefault("team2_score", "0")}{ago}"));
            }
            return entries;
        }

        private void OpenPauseMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.pause"), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.item.pause"), (p, _) => OnPauseCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.unpause"), (p, _) => OnUnpauseCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.forcepause"), (p, _) => OnForcePauseCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.forceunpause"), (p, _) => OnForceUnpauseCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.tac"), (p, _) => OnTacCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.tech"), (p, _) => OnTechCommand(p, null));
            menu.Display(player, 0);
        }

        private void OpenModesMenu(CCSPlayerController player, WasdMenu parent)
        {
            var menu = new WasdMenu(M(player, "matchzy.menu.title.modes"), this) { PrevMenu = parent };
            menu.AddItem(M(player, "matchzy.menu.item.warmup"), (p, _) => OnWarmupCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.matchmode"), (p, _) => OnMatchCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.practice"), (p, _) => OnPracCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.exitpractice"), (p, _) => OnExitPracCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.dryrun"), (p, _) => OnDryRunCommand(p, null));
            menu.AddItem(M(player, "matchzy.menu.item.exitdryrun"), (p, _) => OnExitDryCommand(p, null));
            menu.Display(player, 0);
        }
    }
}
