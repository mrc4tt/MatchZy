using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities;
using CounterStrikeSharp.API.Modules.Events;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using Microsoft.Extensions.Logging;

namespace MatchZy
{
    public partial class MatchZy : BasePlugin
    {
        public override string ModuleName => "MatchZy";
        public override string ModuleVersion => "1.0.36";

        // Shown next to the version in the load line and the version command, so a log or a
        // support question tells this fork (1.0.x) apart from the original MatchZy (0.x).
        public const string ForkLabel = "fork by mrc4tt, not the original MatchZy by WD-; support: github.com/mrc4tt/MatchZy";
        public override string ModuleAuthor => "Miksen/mrc4tt (based on MatchZy by WD-)";
        public override string ModuleDescription => "A plugin for running and managing CS2 practice/pugs/scrims/matches!";
        public string chatPrefix = $"{ChatColors.Green}[MatchZy]{ChatColors.Default}";
        public string adminChatPrefix = $"[{ChatColors.Red}ADMIN{ChatColors.Default}]";

        // Plugin start phase data
        public bool isPractice = false;
        public bool isSleep = false;
        public bool readyAvailable = false;
        public bool matchStarted = false;
        // Synchronous guard: HandleMatchStart defers StartKnifeRound to Task.Run→Server.NextFrame,
        // so matchStarted flips late. Two rapid CheckLiveRequired calls both passed → knife started
        // twice → "KNIFE!" printed 6x. Set true synchronously at entry, cleared on match reset.
        public bool matchStartInProgress = false;
        public bool isWarmup = false;
        public bool isKnifeRound = false;
        public bool isSideSelectionPhase = false;
        public bool isMatchLive = false;
        public bool isConvarMappingSwapped = false;
        public long liveMatchId = -1;
        public int autoStartMode = 1;
        private bool autoStartLatched = false;
        // Mode chosen by an explicit mode command (SetExplicitMode), applied by the next AutoStart in
        // preference to matchzy_autostart_mode. Survives the config.cfg exec that Load() queues, which
        // lands AFTER a loading script's own `matchzy_autostart_mode N` and overwrites it.
        private int? explicitAutoStartMode = null;
        // True when practice runs inside a paused warmup (StartPracticeMode's built-in fallback,
        // mp_warmup_start). False when prac.cfg drives it (mp_warmup_end -> live 60 min round).
        private bool practiceUsesWarmup = false;
        private int explicitAutoStartModeGraceTick = -1;
        // As in Get5: set when a map is played to its end, cleared on map start. While set, the next
        // match changes the level even when it starts on the current map (on load, or after the
        // veto), so it never starts on a map the engine restarted in place after a match (CSTV
        // client kicked, players coming back into their old controllers and sides).
        public bool mapReloadRequired = false;

        // Carries a just-loaded match across the changelevel it triggers. When a match config's
        // first map differs from the current map, LoadMatchFromJSON changelevels to it; that ends the
        // outgoing map -> OnMapEnd -> ResetMatch, which would wipe the match (get5_status: none). We
        // stash the config here, skip finishing setup on the outgoing map, and re-load it on the new
        // map's OnMapStart (where currentMap == mapName, so no second changelevel). isG5ApiMatch and
        // loadedConfigFile are caller-set after LoadMatchFromJSON returns, so OnMapEndHandler captures
        // them just before the reset and the resume restores them.
        public string? pendingMatchLoadJson = null;
        public bool pendingMatchLoadIsG5 = false;
        public string pendingMatchLoadConfigFile = "";

        public CounterStrikeSharp.API.Modules.Timers.Timer? SideSelectionTimer = null;

        // Pause Data
        public bool isPaused = false;
        public Dictionary<string, object> unpauseData = new Dictionary<string, object>
        {
            { "ct", false },
            { "t", false },
            { "pauseTeam", "" },
        };

        bool isPauseCommandForTactical = false;

        // Knife Data
        public int knifeWinner = 0;
        public string knifeWinnerName = "";

        // Players Data (including admins)
        public int connectedPlayers = 0;
        private Dictionary<int, bool> playerReadyStatus = new Dictionary<int, bool>();
        private Dictionary<int, CCSPlayerController> playerData = new Dictionary<int, CCSPlayerController>();

        private void SetupRestartConfirmationCleanup()
        {
            AddTimer(
                10.0f,
                () =>
                {
                    var now = DateTime.Now;
                    var expired = pendingRestartConfirmations.Where(kvp => (now - kvp.Value).TotalSeconds > RESTART_CONFIRMATION_TIMEOUT_SECONDS).Select(kvp => kvp.Key).ToList();

                    foreach (var steamId in expired)
                    {
                        pendingRestartConfirmations.Remove(steamId);
                    }
                },
                TimerFlags.REPEAT
            );
        }

        // Admin Data
        private Dictionary<string, string> loadedAdmins = new Dictionary<string, string>();

        // Cached ConVar references - looked up once, avoid per-frame string lookups
        private ConVar? _cvTvEnable = null;
        private ConVar? _cvTvDelay = null;
        private ConVar? _cvMatchRestartDelay = null;
        private ConVar? _cvMatchEndChangelevel = null;
        private ConVar? _cvMatchEndRestart = null;

        // Cached CCSTeam entity references - refreshed on map start, avoids entity scan per event
        private CCSTeam? _cachedCtTeam = null;
        private CCSTeam? _cachedTTeam = null;

        /// <summary>
        /// Refreshes cached CCSTeam entity references. Call on map start and when entities may have changed.
        /// </summary>
        private void RefreshTeamEntities()
        {
            _cachedCtTeam = null;
            _cachedTTeam = null;
            try
            {
                var teamEntities = Utilities.FindAllEntitiesByDesignerName<CCSTeam>("cs_team_manager");
                foreach (var team in teamEntities)
                {
                    if (team.Teamname == "CT")
                        _cachedCtTeam = team;
                    else if (team.Teamname == "TERRORIST")
                        _cachedTTeam = team;
                }
            }
            catch (Exception e)
            {
                Log($"[RefreshTeamEntities] Failed: {e.Message}");
            }
        }

        // Timers
        public CounterStrikeSharp.API.Modules.Timers.Timer? unreadyPlayerMessageTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? sideSelectionMessageTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? pausedStateTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? roundKnifeStartMessageTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? readyStatusHintTimer = null;
        public CounterStrikeSharp.API.Modules.Timers.Timer? matchEndMapChangeTimer = null;

        // Ready status hint - event-driven with dirty flag to avoid per-second recomputation
        private bool _readyStatusDirty = true;

        // Each message is kept in chat display for ~13 seconds, hence setting default chat timer to 13 seconds.
        // Configurable using matchzy_chat_messages_timer_delay <seconds>
        public int chatTimerDelay = 21;
        public int afterReadyDelay = 3;
        public int roundKnifeStartMessageDelay = 11;

        // Game Config
        public bool isKnifeRequired = true;
        public int minimumReadyRequired = 2;
        public bool isWhitelistRequired = false;
        public bool isSaveNadesAsGlobalEnabled = false;
        public bool isPlayOutEnabled = false;
        public bool isPlayOutEnabled2 = false;
        // Folder name of a detected dedicated map plugin (CS2-SimpleAdmin / CS2MapChange), or null.
        // When set, MatchZy yields the map command: it registers neither css_map nor handles .map,
        // so a single .map does not fire two changelevels (which disconnects players). Set in Load.
        private string? _conflictingMapPlugin;
        // Server time of the last accepted map-change request, to debounce a duplicate .map that
        // fires both the chat dispatch and css_map (on servers where '.' is a chat trigger).
        // Server.CurrentTime is map-relative, so this is reset in OnMapStart (and a negative
        // delta is treated as a clock restart) - otherwise a stamp from the previous map blocks
        // every .map on the new one.
        private float _lastMapChangeRequestTime = -999f;

        // True when the server lists "." in PublicChatTrigger/SilentChatTrigger in CounterStrikeSharp's
        // configs/core.json. CSS's Host_Say detour then routes ".cmd" to css_cmd BEFORE firing the
        // player_chat event, so a dot command MatchZy also registers as css_* would run twice (the
        // console handler, then the chat dispatch below) - two prints, two actions. Set in Load.
        private bool _dotIsCssChatTrigger;

        // Every console command name MatchZy itself registers ("css_ready", ...), collected by
        // reflection in Load so it can never drift from the [ConsoleCommand] attributes. Used with
        // _dotIsCssChatTrigger to decide which dot commands the chat dispatch must skip.
        private readonly HashSet<string> _ownConsoleCommands = new(StringComparer.OrdinalIgnoreCase);
        public bool playerHasTakenDamage = false;

        // User command - action map
        public Dictionary<string, Action<CCSPlayerController?, CommandInfo?>>? commandActions;

        // Chat-dispatch words that reach a practice handler which stays silent outside practice
        // mode. The bare forms that sit in commandActions never get this far.
        private static readonly HashSet<string> PracticeOnlyArgCommands = new(StringComparer.Ordinal)
        {
            ".savenade", ".sn", ".delnade", ".dn", ".deletenade", ".delnades", ".delsmoke", ".deletesmoke",
            ".dellineup", ".deletelineup", ".importnade", ".listnades", ".lin", ".loadnade", ".ln",
            ".libadd", ".libremove", ".liblist", ".sharenades", ".copynade", ".savebotpos", ".sbp", ".loadbotpos", ".lbp",
            ".delbotpos", ".dbp", ".savepos", ".loadpos", ".delpos", ".spawn", ".sp", ".ctspawn", ".cts",
            ".tspawn", ".ts", ".back", ".delay", ".repeat", ".countdown", ".throwindex", ".throwidx",
        };

        // Chat-dispatch words that are neither a commandActions key nor a css_ console command.
        // A word handled in EventPlayerChat but missing here would get a "did you mean" reply for
        // a neighbouring command, so new dot-only argument commands go in this list
        // (ChatCommandCoverageTests reads this file and fails the build's tests when one is missing).
        private static readonly string[] DotOnlyArgCommands = { ".cts", ".ts", ".libadd", ".libremove", ".liblist", ".sharenades", ".copynade", ".delnades", ".report", ".map" };

        private HashSet<string>? _knownDotCommands;

        // Every dot command MatchZy answers to: commandActions keys, the css_ console commands
        // (each has a dot twin) and the dot-only argument words. Built on first use, after Load
        // has filled the first two.
        private HashSet<string> KnownDotCommands()
        {
            if (_knownDotCommands != null)
                return _knownDotCommands;
            var known = new HashSet<string>(StringComparer.Ordinal);
            if (commandActions != null)
            {
                foreach (string key in commandActions.Keys)
                {
                    int space = key.IndexOf(' ');
                    known.Add((space > 0 ? key.Substring(0, space) : key).ToLowerInvariant());
                }
            }
            foreach (string css in _ownConsoleCommands)
            {
                if (css.StartsWith("css_", StringComparison.OrdinalIgnoreCase) && css.Length > 4)
                    known.Add("." + css.Substring(4).ToLowerInvariant());
            }
            foreach (string word in DotOnlyArgCommands)
                known.Add(word);
            foreach (string word in PracticeOnlyArgCommands)
                known.Add(word);
            _knownDotCommands = known;
            return known;
        }

        // ".redy" -> "Did you mean .ready?". Only for a dot word MatchZy does not know that is a
        // near miss of exactly one it does (CommandSuggestLogic), so another plugin's commands and
        // ordinary chat starting with a dot stay unanswered.
        private void SuggestChatCommand(CCSPlayerController player, string cmdWord)
        {
            try
            {
                if (!commandSuggestions.Value || cmdWord.Length < 5 || cmdWord[0] != '.')
                    return;
                var known = KnownDotCommands();
                if (known.Contains(cmdWord))
                    return;
                string? suggestion = CommandSuggestLogic.Closest(cmdWord, known);
                if (suggestion == null || !IsPlayerValid(player))
                    return;
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.cmd.didyoumean", cmdWord, suggestion));
            }
            catch (Exception e)
            {
                Log($"[SuggestChatCommand] {e.Message}");
            }
        }

        // SQLite/MySQL Database
        private Database database = new();

        /// <summary>
        /// Count alive non-bot, non-HLTV players per team. Used by scorebot events.
        /// </summary>
        private bool IsMatchCoach(CCSPlayerController? player)
        {
            return player != null && (matchzyTeam1.coach.Contains(player) || matchzyTeam2.coach.Contains(player));
        }

        private (int ctAlive, int tAlive) CountAlivePlayers()
        {
            int ct = 0,
                t = 0;
            foreach (var kvp in playerData)
            {
                var p = kvp.Value;
                if (p == null || !p.IsValid || p.IsBot || p.IsHLTV || IsMatchCoach(p))
                    continue;
                if (p.PlayerPawn?.Value == null)
                    continue;
                if (p.PlayerPawn.Value.LifeState != (byte)LifeState_t.LIFE_ALIVE)
                    continue;
                if (p.TeamNum == (int)CsTeam.CounterTerrorist)
                    ct++;
                else if (p.TeamNum == (int)CsTeam.Terrorist)
                    t++;
            }
            return (ct, t);
        }

        /// <summary>
        /// Get a player's side string ("CT" / "T" / "unknown").
        /// </summary>
        private static string GetTeamSide(CCSPlayerController? player)
        {
            if (player == null || !player.IsValid)
                return "unknown";
            return player.TeamNum == (int)CsTeam.CounterTerrorist ? "CT" : "T";
        }

        public void DrawSideSelection()
        {
            if (!isSideSelectionPhase)
                return;

            SideSelectionTimer?.Kill();
            SideSelectionTimer = null;

            SideSelectionTimer = AddTimer(
                Math.Max(5, sideSelectionTimeout.Value),
                () =>
                {
                    Server.NextFrame(() =>
                    {
                        if (!isSideSelectionPhase)
                            return;

                        PrintLocalizedToAll("matchzy.knife.decidedtostay", knifeWinnerName);
                        StartLive();
                    });
                }
            );

            // Timers for alerts - these are safe as they only display messages
            AddTimer(
                20.0f,
                () =>
                {
                    if (isSideSelectionPhase)
                    {
                        Server.NextFrame(() =>
                        {
                            PrintLocalizedToAll("matchzy.cmd.sidechoicetimeleft", knifeWinnerName, 40);
                        });
                    }
                }
            );

            AddTimer(
                40.0f,
                () =>
                {
                    if (isSideSelectionPhase)
                    {
                        Server.NextFrame(() =>
                        {
                            PrintLocalizedToAll("matchzy.cmd.sidechoicetimeleft", knifeWinnerName, 20);
                        });
                    }
                }
            );

            AddTimer(
                50.0f,
                () =>
                {
                    if (isSideSelectionPhase)
                    {
                        Server.NextFrame(() =>
                        {
                            PrintLocalizedToAll("matchzy.cmd.sidechoicetimeleft", knifeWinnerName, 10);
                        });
                    }
                }
            );
        }

        public override void Load(bool hotReload)
        {
            // Before anything resolves a signature: lets a new gamedata key work after a plugin
            // reload, without a server restart (see MzGameData).
            MzGameData.Init(ModuleDirectory);
            // Run DB init on a background thread instead of blocking Load with
            // .GetAwaiter().GetResult(). Blocking here races with other plugins'
            // SQLite native init on worker threads (observed crash: concurrent
            // open from CS2_SimpleAdmin + MatchZy main-thread open during Load
            // segfaulted in EnsureConnectionOpen). Every Database method opens its own
            // connection and first awaits this init (capped at 60 s), so DB calls made
            // before it completes wait for it instead of failing.
            string moduleDir = ModuleDirectory;
            string gameDir = Server.GameDirectory;
            _ = Task.Run(async () =>
            {
                try
                {
                    await database.InitializeDatabaseAsync(moduleDir, gameDir);
                }
                catch (Exception ex)
                {
                    Log($"[Load] Database init failed: {ex.Message}");
                }
            });
            // Pre-pay the first live round_start's serializer/JIT costs off the game thread.
            //
            // On a hot reload (css_plugins reload, players on the server) config.cfg is exec'd only once
            // its matchzy_* / get5_* handlers are compiled: queued right away, the exec raced the
            // background JIT and the game thread compiled them itself, one ~130 ms "Input Handling"
            // frame. The 0.5 s timer caps the wait if the warm-up is slow; AutoStart reads the cfg
            // values at 1.0 s, so the exec still lands first. A cold load keeps the immediate exec:
            // NextFrame and timers do not run while an empty server hibernates, which would hold the
            // whole config back until the first player joins.
            string? pendingConfigExec = null;
            int configExecDone = 0;
            void ExecConfigOnce()
            {
                if (pendingConfigExec != null && Interlocked.Exchange(ref configExecDone, 1) == 0)
                {
                    // config.cfg sets every convar at load: commands in it that answer on the
                    // console (matchzy_minimum_ready_required) stay quiet for this window.
                    configExecQuietUntil = DateTime.UtcNow.AddSeconds(3);
                    Server.ExecuteCommand(pendingConfigExec);
                }
            }
            WarmRoundStartPaths(() => { if (hotReload) Server.NextFrame(ExecConfigOnce); });
            // Wrap startup config/ConVar/AutoStart init in try/catch. A throw anywhere
            // here (missing/locked cfg file, transient I/O error, null ConVar) would
            // otherwise propagate out of Load() and make CSS abort the plugin load -
            // the observed "sometimes the plugin doesn't load". Treat as non-fatal.
            try
            {
                // This sets default config ConVars (Backup)

                var configManager = new ConfigManager();
                configManager.InitializeConfigs(ConfigManager.CollectRegisteredNames(this));
                mapRotationList = configManager.LoadMapRotation();
                EnsureLevelLoadBotQuota();

                // Load MatchZy admins (admins.json). Was never called before, so
                // loadedAdmins stayed empty and IsPlayerAdmin ignored the file.
                LoadAdmins();

                // Use the SAME case-resolved dir the configs were created in. Hardcoding
                // lowercase "matchzy" here failed on case-sensitive Linux when the on-disk
                // dir was e.g. "MatchZy" → execifexists skipped → config.cfg (demo_path etc.) ignored.
                var matchzyCfgDir = configManager.GetMatchZyCfgDir();
                var cfgFolderName = Path.GetFileName(matchzyCfgDir.TrimEnd('/'));
                // One startup line instead of one per step; warnings and errors still log on their own.
                Log($"MatchZy {ModuleVersion} ({ForkLabel}) loaded | config: csgo/cfg/{cfgFolderName} | maps: {mapRotationList.Count} | admins: {loadedAdmins.Count}");
                // After config.cfg has been executed: one log line if the server setup has problems.
                AddTimer(15.0f, LogDoctorSummaryOnce);
                var configPath = Path.Combine(matchzyCfgDir, ConfigFiles.Paths.Config);
                if (File.Exists(configPath))
                {
                    pendingConfigExec = $"execifexists {cfgFolderName}/{ConfigFiles.Paths.Config}";
                    if (hotReload)
                        AddTimer(0.5f, ExecConfigOnce);
                    else
                        ExecConfigOnce();
                }

                // Detect a dedicated map plugin (CS2-SimpleAdmin / CS2MapChange) now - folder scan,
                // config-independent - so both the console css_map registration below AND the .map
                // chat dispatch (see EventPlayerChat) can yield to it. If MatchZy also handled the
                // map change, one .map would fire TWO changelevels (MatchZy + that plugin via
                // CSS routing .map -> css_map), disconnecting players (NETWORK_DISCONNECT_CREATE_SERVER_FAILED).
                _conflictingMapPlugin = DetectConflictingMapPlugin();

                DetectDotChatTrigger();

                // Register css_map dynamically (NOT via a [ConsoleCommand] attribute) only when
                // enabled AND no dedicated map plugin is present. Deferred so the config.cfg value
                // is applied first.
                AddTimer(3.0f, () =>
                {
                    if (!mapConsoleCommandEnabled.Value)
                        return;
                    // A dedicated map plugin (e.g. CS2-SimpleAdmin) owns css_map and .map.
                    if (_conflictingMapPlugin != null)
                        return;
                    AddCommand("css_map", "Changes the map (map name or workshop id)", (p, c) => OnMapCommand(p, c));
                    // Registered dynamically, so it carries no [ConsoleCommand] attribute for the
                    // reflection sweep in DetectDotChatTrigger to find. Add it by hand.
                    _ownConsoleCommands.Add("css_map");
                });

                teamSides[matchzyTeam1] = "CT";
                teamSides[matchzyTeam2] = "TERRORIST";
                reverseTeamSides["CT"] = matchzyTeam1;
                reverseTeamSides["TERRORIST"] = matchzyTeam2;

                // Cache ConVar references once - avoids per-frame string-based lookups
                _cvTvEnable = ConVar.Find("tv_enable");
                _cvMatchRestartDelay = ConVar.Find("mp_match_restart_delay");
                _cvMatchEndChangelevel = ConVar.Find("mp_match_end_changelevel");
                _cvMatchEndRestart = ConVar.Find("mp_match_end_restart");

                autoStartModeCvar.ValueChanged += OnAutoStartModeCvarChanged;
                // Ready panel, hints and clan tags follow matchzy_ready_enabled at once, not on the next ready toggle.
                readyEnabled.ValueChanged += (_, _) => _readyStatusDirty = true;
                // Turned on mid-map (config.cfg exec at load, or rcon): stop an idle recording now.
                demoLiveOnly.ValueChanged += (_, _) => Server.NextFrame(() => EnforceDemoLiveOnly("enabled"));

                _loadedMidMap = !hotReload && AreServerGlobalsReady();
                if (!hotReload)
                {
                    // Initial autostart for the already-running map. OnMapStart does not
                    // replay for the map that was loaded before the plugin, so this timer
                    // is the only initial trigger. Use the same 1.0s delay + entity refresh
                    // as the OnMapStart path: 0.1s was too early - config.cfg exec hadn't
                    // applied (stale autoStartMode) and team entities weren't ready yet
                    // (AutoStart → StartWarmup touches entities → intermittent NRE).
                    AddTimer(
                        1.0f,
                        () =>
                        {
                            // AutoStart reads matchzy_autostart_mode live from its ConVar, so any
                            // cfg that set it (mapchange/exec scripts) is already reflected here.
                            RefreshTeamEntities();
                            // css_plugins load mid-map (fshost mode switch): players already on the
                            // server never send player_connect_full again, so register them here or
                            // the ready-up counts 0/0 and the match never starts.
                            UpdatePlayersMap();
                            _readyStatusDirty = true;
                            AutoStart();
                            // OnAllPluginsLoaded (which sends server_ready) only runs at server
                            // start; a runtime load has to announce itself.
                            if (_loadedMidMap)
                                ScheduleServerReady(hotReload: false);
                        }
                    );
                }
                else
                {
                    // Plugin should not be reloaded while a match is live (this would messup with the match flags which were set)
                    // Only hot-reload the plugin if you are testing something and don't want to restart the server time and again.
                    UpdatePlayersMap();
                    RefreshTeamEntities();

                    // Defer AutoStart the same 1.0s as the cold-load path. On css_plugins restart the
                    // plugin is unloaded+reloaded, so the FakeConVar is re-registered at its code default
                    // (autostart_mode=1). config.cfg is re-exec'd above (execifexists) to restore the
                    // admin's value, but Server.ExecuteCommand only QUEUES the cfg to the command buffer -
                    // it runs next frame. Calling AutoStart() synchronously here read the stale default
                    // (1 -> warmup) before `matchzy_autostart_mode 2` applied, so a practice-mode server
                    // came up in match/warmup after a restart. The 1.0s delay lets the cfg exec land first.
                    AddTimer(1.0f, AutoStart);
                }
            }
            catch (Exception ex)
            {
                Log($"[Load FATAL] Startup config/init failed (non-fatal, plugin still loaded): {ex}");
            }

            // Warm the optional CS2MenuManager assembly on a background thread so the first .ma/.nades
            // open doesn't JIT the whole menu dependency graph on the game thread (1.7s frame stall).
            WarmupMenuAssembly();
            // matchzy_backup_keep_days: once config.cfg has been applied.
            AddTimer(30.0f, () => { try { CleanupOldRoundBackups(); } catch (Exception e) { Log($"[BackupCleanup] {e.Message}"); } });
            // matchzy_demo_keep_days: same moment.
            AddTimer(30.0f, () => { try { CleanupOldDemos(); } catch (Exception e) { Log($"[DemoCleanup] {e.Message}"); } });

            SetupRestartConfirmationCleanup();

            commandActions = new Dictionary<string, Action<CCSPlayerController?, CommandInfo?>>
            {
                { ".ready", OnPlayerReady },
                { ".r", OnRCommand },
                { ".gaben", OnPlayerReady },
                { ".rdy", OnPlayerReady },
                { ".forceready", OnForceReadyCommandCommand },
                { ".admin", (p, _) => HandleAdminCall(p, "", report: false) },
                { ".calladmin", (p, _) => HandleAdminCall(p, "", report: false) },
                { ".unready", OnPlayerUnReady },
                { ".notready", OnPlayerUnReady },
                { ".ur", OnPlayerUnReady },
                { ".nr", OnPlayerUnReady },
                { ".urdy", OnPlayerUnReady },
                { ".stay", OnTeamStay },
                { ".switch", OnTeamSwitch },
                { ".swap", OnTeamSwitch },
                { ".tech", OnTechCommand },
                { ".p", OnPauseCommand },
                { ".pause", OnPauseCommand },
                { ".unpause", OnUnpauseCommand },
                { ".up", OnUnpauseCommand },
                { ".forcepause", OnForcePauseCommand },
                { ".fp", OnForcePauseCommand },
                { ".forceunpause", OnForceUnpauseCommand },
                { ".fup", OnForceUnpauseCommand },
                { ".tac", OnTacCommand },
                { ".rk", OnKnifeCommand },
                { ".knife", OnKnifeCommand },
                { ".kr", OnKnifeCommand },
                { ".start", OnStartCommand },
                { ".force", OnStartCommand },
                { ".forcestart", OnStartCommand },
                { ".friendlyfire", OnFriendlyFireCommand },
                { ".ffire", OnFriendlyFireCommand },
                { ".allchat", OnAllChatCommand },
                { ".nochat", OnNoChatCommand },
                { ".breakrestore", OnBreakRestoreCommand },
                { ".nobreak", OnBreakRestoreCommand },
                { ".repair", OnBreakRestoreCommand },
                { ".rs", OnRestartRoundCommand },
                // .rr restarts the round in practice; everywhere else it matches !rr (restore the
                // current round). It used to be practice-only, so it did nothing in a match.
                { ".rr", (p, c) => { if (isPractice) OnRestartRoundCommand(p, c); else OnRestoreCurrentRoundCommand(p, c); } },
                { ".restart", OnRestartMatchCommand },
                { ".abort", OnRestartMatchCommand },
                { ".forceend", OnEndMatchCommand },
                { ".forcestop", OnStopMatchCommand },
                { ".matchgg", OnSurrenderCommand },
                { ".endmatch", OnStopMatchCommand },
                { ".endgame", OnStopMatchCommand },
                { ".endscrim", OnStopMatchCommand },
                { ".stopgame", OnStopMatchCommand },
                { ".stopmatch", OnStopMatchCommand },
                { ".matchstop", OnStopMatchCommand },
                { ".exitscrim", OnStopMatchCommand },
                { ".end", OnStopMatchCommand },
                { ".settings", OnMatchSettingsCommand },
                { ".config", OnMatchSettingsCommand },
                { ".whitelist", OnWLCommand },
                { ".globalnades", OnSaveNadesAsGlobalCommand },
                { ".prac", OnPracCommand },
                { ".showspawns", OnShowSpawnsCommand },
                { ".hidespawns", OnHideSpawnsCommand },
                { ".spawns", OnToggleSpawnsCommand },
                { ".draw", OnFinderDrawCommand },
                { ".find", OnFinderFindCommand },
                { ".findgo", OnFinderGoCommand },
                { ".results", OnFinderResultsCommand },
                { ".n", OnFinderNextCommand },
                { ".next", OnFinderNextCommand },
                { ".prev", OnFinderPrevCommand },
                { ".tactics", OnPracCommand },
                { ".training", OnPracCommand },
                { ".dryrun", OnDryRunCommand },
                { ".dry", OnDryRunCommand },
                { ".exitdry", OnExitDryCommand },
                { ".exitdryrun", OnExitDryCommand },
                { ".stopdry", OnExitDryCommand },
                { ".enddry", OnExitDryCommand },
                { ".noflash", OnNoFlashCommand },
                { ".noblind", OnNoFlashCommand },
                { ".break", OnBreakCommand },
                { ".bot", OnBotCommand },
                { ".tbot", OnTBotCommand },
                { ".ctbot", OnCtBotCommand },
                { ".listbotpos", OnListBotPosCommand },
                { ".listbp", OnListBotPosCommand },
                { ".showbotpos", OnShowBotPosCommand },
                { ".showbp", OnShowBotPosCommand },
                { ".botjiggle", OnBotJiggleCommand },
                { ".previewnade", OnTrajCommand },
                { ".nadepreview", OnTrajCommand },
                { ".nadecam", OnTrajCommand },
                { ".follownade", OnFollowNadeCommand },
                { ".train", OnTrainCommand },
                { ".skip", OnTrainSkipCommand },
                { ".savelast", OnSaveLastCommand },
                { ".save", OnSaveLastCommand },
                { ".sl", OnSaveLastCommand },
                { ".throwsync", OnThrowSyncCommand },
                { ".nadespeed", OnNadeSpeedCommand },
                { ".nextnade", OnNextNadeCommand },
                { ".prevnade", OnPrevNadeCommand },
                { ".cam", OnTrajCommand },
                { ".preview", OnTrajCommand },
                { ".warmup", OnWarmupCommand },
                { ".crouchbot", OnCrouchBotCommand },
                { ".tcrouchbot", OnTCrouchBotCommand },
                { ".ctcrouchbot", OnCtCrouchBotCommand },
                { ".cbot", OnCrouchBotCommand },
                { ".boost", OnBoostBotCommand },
                { ".movebot", OnMoveBotCommand },
                { ".swapbot", OnSwapBotCommand },
                { ".botaim", OnBotAimCommand },
                { ".crouchboost", OnCrouchBoostBotCommand },
                { ".cboost", OnCrouchBoostBotCommand },
                { ".nobot", OnNoBotCommand },
                { ".removebot", OnNoBotCommand },
                { ".kickbot", OnNoBotCommand },
                { ".unbot", OnNoBotCommand },
                { ".nb", OnNoBotCommand },
                { ".nobots", OnNoBotsCommand },
                { ".clearbots", OnNoBotsCommand },
                { ".removebots", OnNoBotsCommand },
                { ".kickbots", OnNoBotsCommand },
                { ".nbots", OnNoBotsCommand },
                { ".nbts", OnNoBotsCommand },
                { ".nbs", OnNoBotsCommand },
                { ".kbots", OnNoBotsCommand },
                { ".solid", OnSolidCommand },
                { ".impacts", OnImpactsCommand },
                { ".traj", OnTrajCommand },
                { ".pip", OnTrajCommand },
                { ".god", OnGodCommand },
                { ".ff", OnFFCommand },
                { ".fastforward", OnFFCommand },
                { ".clear", OnClearAllCommand },
                { ".match", OnMatchCommand },
                { ".uncoach", OnUnCoachCommand },
                { ".play", OnUnCoachCommand },
                { ".exitprac", OnExitPracCommand },
                { ".exittraining", OnExitPracCommand },
                { ".noprac", OnExitPracCommand },
                { ".stop", OnStopCommand },
                // Backup listing + quick restores. Without these the dot form was never dispatched
                // (CSS only auto-routes ! and /), so .backup/.backups looked broken in game.
                { ".backup", OnBackupMenuCommand },
                { ".backups", OnBackupMenuCommand },
                { ".recover", OnRecoverCommand },
                { ".backupmenu", OnBackupMenuCommand },
                { ".restorelast", OnRestoreLastCommand },
                { ".rl", OnRestoreLastCommand },
                { ".restorecurrent", OnRestoreCurrentRoundCommand },
                { ".rrestore", OnRestoreCurrentRoundCommand },
                { ".help", OnHelpCommand },
                { ".scrim", OnScrimCommand },
                { ".playout", OnScrimCommand },
                { ".po", OnScrimCommand },
                { ".hill", OnHillCommand },
                { ".t", OnTCommand },
                { ".ct", OnCTCommand },
                { ".spec", OnSpecCommand },
                { ".fas", OnFASCommand },
                { ".watchme", OnFASCommand },
                { ".observeme", OnFASCommand },
                { ".last", OnLastCommand },
                { ".forward", OnForwardCommand },
                { ".stoprepeat", OnStopRepeatCommand },
                { ".throw", OnRethrowCommand },
                { ".rethrow", OnRethrowCommand },
                { ".rt", OnRethrowCommand },
                { ".grt", OnGlobalRethrowCommand },
                { ".globalrethrow", OnGlobalRethrowCommand },
                { ".throwsmoke", OnRethrowSmokeCommand },
                { ".rethrowsmoke", OnRethrowSmokeCommand },
                { ".thrownade", OnRethrowGrenadeCommand },
                { ".rethrownade", OnRethrowGrenadeCommand },
                { ".rethrowgrenade", OnRethrowGrenadeCommand },
                { ".throwgrenade", OnRethrowGrenadeCommand },
                { ".rethrowflash", OnRethrowFlashCommand },
                { ".throwflash", OnRethrowFlashCommand },
                { ".rethrowdecoy", OnRethrowDecoyCommand },
                { ".throwdecoy", OnRethrowDecoyCommand },
                { ".throwmolotov", OnRethrowMolotovCommand },
                { ".rethrowmolotov", OnRethrowMolotovCommand },
                { ".timer", OnTimerCommand },
                { ".sleep", OnSleepCommand },
                { ".lastindex", OnLastIndexCommand },
                { ".bestspawn", OnBestSpawnCommand },
                { ".worstspawn", OnWorstSpawnCommand },
                { ".bestctspawn", OnBestCTSpawnCommand },
                { ".worstctspawn", OnWorstCTSpawnCommand },
                { ".besttspawn", OnBestTSpawnCommand },
                { ".worsttspawn", OnWorstTSpawnCommand },
                { ".savepos", OnSavePosCommand },
                { ".loadpos", OnLoadPosCommand },
                { ".listpos", OnListPosCommand },
                { ".delpos", OnDelPosCommand },
                { ".flashtest", OnFlashTestCommand },
                { ".ft", OnFlashTestCommand },
                { ".blind", OnSelfFlashCommand },
                { ".wipe", OnWipeNadesCommand },
                { ".clearnades", OnWipeNadesCommand },
                { ".cleanup", OnCleanupCommand },
                { ".autoclear", OnAutoClearCommand },
                { ".landmarker", OnLandMarkerCommand },
                { ".lm", OnLandMarkerCommand },
                { ".mynades", OnMyNadesCommand },
                { ".shownades", HandleShowNadesCommand },
                { ".sharenades", (p, _) => HandleShareNadesCommand(p, "") },
                { ".hidenades", HandleHideNadesCommand },
                { ".nadetoggle", HandleNadeToggleCommand },
                { ".arc", OnArcCommand },
                { ".traceline", OnArcCommand },
                { ".nades", OnNadesMenuCommand },
                { ".warmupbots", OnWarmupBotsCommand },
                { ".coachtest", OnCoachTestCommand },
                { ".version", OnMatchZyVersionCommand },
                // Dot forms of admin commands that .mhelp lists; before these only the ! form worked.
                { ".skipveto", OnSkipVetoCommand },
                { ".sv", OnSkipVetoCommand },
                { ".rmap", OnMapReloadCommand },
                { ".surrender", OnSurrenderCommand },
                { ".configs", OnMatchSettingsCommand },
                { ".kniferound", OnKnifeCommand },
                { ".autopause", (p, _) => OnAutoPauseCommand(p, null!) },
                { ".readycheck", OnReadyCheckCommand },
                { ".rcheck", OnReadyCheckCommand },
                { ".rc", OnReadyCheckCommand },
                { ".mhelp", OnAdminHelpCommand },
                { ".matchadmin", OnMatchAdminCommand },
                { ".ma", OnMatchAdminCommand },
                { ".status", OnMatchStatusCommand },
                { ".matchstatus", OnMatchStatusCommand },
                { ".mstatus", OnMatchStatusCommand },
                { ".doctor", OnDoctorCommand },
                { ".demostatus", OnDemoStatusCommand },
                { ".matchsetup", OnMatchSetupCommand },
            };

            RegisterEventHandler<EventPlayerConnectFull>(EventPlayerConnectFullHandler);
            RegisterReconnectMoneyGuard();
            RegisterEventHandler<EventPlayerDisconnect>(EventPlayerDisconnectHandler);
            RegisterEventHandler<EventPlayerDisconnect>(EventPlayerDisconnectPreHandler, hookMode: HookMode.Pre);
            RegisterEventHandler<EventCsWinPanelRound>(EventCsWinPanelRoundHandler, hookMode: HookMode.Pre);
            RegisterEventHandler<EventCsWinPanelMatch>(EventCsWinPanelMatchHandler);
            RegisterEventHandler<EventRoundStart>(EventRoundStartHandler);
            RegisterEventHandler<EventRoundFreezeEnd>(EventRoundFreezeEndHandler);
            InitRoundWatchdog();
            RegisterEventHandler<EventPlayerSpawn>(OnCoachPlayerSpawn, HookMode.Post);
            RegisterEventHandler<EventPlayerDeath>(OnCoachDeathPost, HookMode.Post);
            RegisterEventHandler<EventRoundMvp>((@event, info) => OnCoachRoundStatsPost(), HookMode.Post);
            RegisterEventHandler<EventRoundEnd>((@event, info) => OnCoachRoundStatsPost(), HookMode.Post);
            RegisterEventHandler<EventPlayerSpawn>((@event, info) =>
            {
                RefreshTeamClanTag(@event.Userid);
                return HookResult.Continue;
            }, HookMode.Post);
            RegisterEventHandler<EventPlayerGivenC4>(EventPlayerGivenC4);
            RegisterEventHandler<EventBotTakeover>(OnCoachBotTakeover);
            RegisterEventHandler<EventBombPickup>(OnCoachBombPickup);
            RegisterEventHandler<EventBombDropped>(OnCoachBombDropped);
            RegisterEventHandler<EventPlayerDeath>(OnCoachDeathBombCheck, HookMode.Post);
            // Created once for the plugin's lifetime (no map-change flag), so it is never stacked.
            AddTimer(0.5f, CheckStuckBomb, TimerFlags.REPEAT);
            RegisterEventHandler<EventPlayerDeath>(EventPlayerDeathPreHandler, hookMode: HookMode.Pre);
            RegisterEventHandler<EventPlayerPing>(EventPlayerPingHandler);
            RegisterListener<Listeners.OnMapEnd>(OnMapEndHandler);
            // Before the lifecycle hooks: a redirected workshop changelevel is announced once,
            // by the workshop command it turns into.
            RegisterWorkshopHooks(hotReload);
            RegisterCstvKickGuard();
            RegisterServerLifecycleHooks();
            RegisterListener<Listeners.OnClientDisconnectPost>(playerSlot =>
            {
                // May not be required, but just to be on safe side so that player data is properly updated in dictionaries
                // Update: Commenting the below function as it was being called multiple times on map change.
            });

            RegisterListener<Listeners.OnEntitySpawned>(OnEntitySpawnedHandler);
            RegisterListener<Listeners.OnPlayerTakeDamagePre>(OnPlayerTakeDamagePreFriendlyFire);
            RegisterListener<Listeners.OnEntityDeleted>(OnEntityDeletedHandler);
            // Ready-panel HTML render: runs every tick but early-outs cheaply unless the ready
            // phase is active (matchzy_ready_hint_style = 1). Per-tick re-send keeps the panel
            // solid. NOTE: a ClientPrint suppression hook to hide the native "WARMUP" HUD was
            // tried and removed - the WARMUP banner is a client-side Panorama element driven by
            // m_bWarmupPeriod, NOT a server ClientPrint (verified in libserver.so: the "WARMUP"
            // string has no server xref), so no print hook can suppress it. The hook only spammed
            // the DynoHook "could not allocate trampoline" error for zero benefit.
            // RenderReadyPanel and every other per-tick handler run from the one OnTick /
            // OnServerPostEntityThink pair in RegisterTickDispatch (Core/TickDispatch.cs).
            // ForbidCoachBotControlTick is in both lists: the engine sets the flag during the
            // observer's think, after OnTick, so a write there alone was overwritten before the
            // snapshot and the coach could still take over a bot.
            RegisterTickDispatch();
            RegisterSpectatorCoachListeners();
            RegisterCoachCommPatch();
            RegisterPauseNoticeFilter();

            // Hot load/reload while a ready phase is already up: run the panel render immediately on
            // the next frame instead of waiting for the natural OnTick, so the native "Warmup" HUD is
            // suppressed and the panel drawn as fast as possible (minimizes the native-warmup flash
            // right after the plugin finishes loading). No-op if not in a ready phase / not style 1.
            // Also restart the classic-hint timer: RenderReadyPanel (mode 1) re-registers as an OnTick
            // listener on every Load, but the mode-0 classic center box is driven by this 1s timer,
            // which is only started inside StartWarmup - not re-run on a hot reload if the server is
            // already in warmup. Without this, mode 0 shows nothing after unload/load. The callback
            // self-gates on readyAvailable, so restarting it unconditionally is safe.
            if (hotReload)
            {
                Server.NextFrame(() => { try { RenderReadyPanel(); } catch { } });
                readyStatusHintTimer?.Kill();
                readyStatusHintTimer = AddTimer(1.0f, SendReadyStatusHintMessage, TimerFlags.REPEAT);

                // A hot reload starts a fresh plugin instance with EMPTY per-player state - connect
                // events (EventPlayerConnectFull) do not replay - so the ready system reads 0/0 and the
                // NotReady list is empty. Re-populate playerData / playerReadyStatus from the currently
                // connected humans so the ready gate + hint count them. Deferred 1s so readyAvailable
                // has settled after the reload.
                //
                // Also clear the leftover mode-1 gamerules manipulation: m_bGameRestart stuck true (mode
                // 1 sets it every tick for anti-flash) makes the engine think a restart is in progress,
                // which SUPPRESSES the mode-0 classic center print (it broadcasts but is invisible until
                // a round restart). RestoreReadyPhaseGameState resets m_bGameRestart=false +
                // m_bWarmupPeriod=true. Guarded so a live match is never touched.
                AddTimer(1.0f, () =>
                {
                    foreach (var p in Utilities.GetPlayers())
                    {
                        if (p == null || !p.IsValid || p.IsBot || p.IsHLTV || !p.UserId.HasValue)
                            continue;
                        int uid = p.UserId.Value;
                        playerData[uid] = p;
                        if (!playerReadyStatus.ContainsKey(uid))
                            playerReadyStatus[uid] = (readyAvailable && !matchStarted)
                                ? (matchConfig.MinPlayersToReady == -1)
                                : true;
                    }
                    connectedPlayers = playerData.Count;
                    _readyStatusDirty = true;

                    if (readyAvailable && !matchStarted)
                        RestoreReadyPhaseGameState();
                });
            }

            // The +use handlers (spawn markers of .showspawns, lineup marks of .shownades, the
            // ready key, ...) run from the one button listener in RegisterTickDispatch.

            // Grenade library: the CheckTransmit listener that hides the marker a player stands on is
            // registered by .shownades and removed when the markers are hidden (SetNadeTransmitListener).

            // The demo-arc sampler (TraceArcTick, .arc) and botjiggle (OnBotJiggleTick) run from
            // RegisterTickDispatch.

            // Practice extras: .botshoot tick, .showbotspawn USE handler, respawn hooks.
            RegisterPracticeExtras();


            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    // Side counts in the ready data (panel, readycheck, clan tags) depend on teams.
                    _readyStatusDirty = true;
                    CCSPlayerController? player = @event.Userid;
                    RefreshTeamClanTag(player);
                    if (!IsPlayerValid(player))
                        return HookResult.Continue;

                    if (matchzyTeam1.coach.Contains(player!) || matchzyTeam2.coach.Contains(player!))
                    {
                        @event.Silent = true;
                        return HookResult.Changed;
                    }
                    return HookResult.Continue;
                },
                HookMode.Pre
            );

            // A team can type .ready while a player is still missing; the side only counts as ready
            // once that player is on it. The start check used to run on .ready / ping / .forceready
            // only, so the match sat in warmup after the last player joined until someone typed
            // .ready again. Re-check after a player joins T or CT (same delay as after .ready).
            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    try
                    {
                        if (!readyAvailable || matchStarted || IsJoinReadyMode())
                            return HookResult.Continue;
                        if (@event.Team != (int)CsTeam.CounterTerrorist && @event.Team != (int)CsTeam.Terrorist)
                            return HookResult.Continue;
                        AddTimer(Math.Max(1, afterReadyDelay), () => CheckLiveRequired(), TimerFlags.STOP_ON_MAPCHANGE);
                    }
                    catch (Exception e)
                    {
                        Log($"[EventPlayerTeam ReadyCheck FATAL] {e}");
                    }
                    return HookResult.Continue;
                },
                HookMode.Post
            );

            // A veto captain who changes team can no longer ban or pick for their team (the
            // ban/pick checks only look at the captain's userid), which hung the veto. Hand the
            // captaincy to a teammate, or abort the veto when nobody is left on that side.
            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    if (!isVeto)
                        return HookResult.Continue;
                    CCSPlayerController? player = @event.Userid;
                    if (player == null || !player.IsValid || !player.UserId.HasValue)
                        return HookResult.Continue;
                    int userId = player.UserId.Value;
                    if (!vetoCaptains.ContainsValue(userId))
                        return HookResult.Continue;
                    // Next frame: TeamNum still holds the old team while the event fires.
                    Server.NextFrame(() =>
                    {
                        if (!isVeto)
                            return;
                        foreach (string teamKey in new[] { "team1", "team2" })
                        {
                            if (vetoCaptains[teamKey] != userId)
                                continue;
                            Team team = teamKey == "team1" ? matchzyTeam1 : matchzyTeam2;
                            if (!teamSides.TryGetValue(team, out string? side))
                                continue;
                            int teamSide = side == "CT" ? (int)CsTeam.CounterTerrorist : (int)CsTeam.Terrorist;
                            bool stillOnSide = player.IsValid && player.TeamNum == teamSide;
                            if (!stillOnSide)
                                HandleVetoCaptainLeft(userId);
                        }
                    });
                    return HookResult.Continue;
                },
                HookMode.Post
            );

            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    if (!isMatchSetup && !isVeto)
                        return HookResult.Continue;

                    // Open-join matches (no team whitelist, e.g. .matchsetup wizard): let players choose freely.
                    if (!IsTeamWhitelistConfigured())
                        return HookResult.Continue;

                    CCSPlayerController? player = @event.Userid;

                    // Controller-level check: a player who arrives on a side without a pawn (the
                    // engine's auto-assign after the team menu times out, or a join from Spectator)
                    // failed IsPlayerValid and was never moved back, so someone off the roster
                    // could end up on the other team (and coach it).
                    if (player == null || !player.IsValid || player.Connected != PlayerConnectedState.Connected)
                        return HookResult.Continue;

                    if (player!.IsHLTV || player.IsBot)
                    {
                        return HookResult.Continue;
                    }

                    // Where the player is going, not where they were (player_team fires before the
                    // controller's team number is updated).
                    CsTeam joinedTeam = (CsTeam)@event.Team;
                    bool isJoin = @event.Oldteam <= (int)CsTeam.Spectator;
                    // A join during halftime goes to the side the team is still on (the engine swaps
                    // at the next round start); the swap's own T<->CT moves are checked against the
                    // new sides.
                    CsTeam playerTeam = isJoin ? GetPlayerTeamInEngine(player) : GetPlayerTeam(player);
                    if (playerTeam == CsTeam.None && !IsMatchCoach(player))
                        playerTeam = CsTeam.Spectator;
                    // A full side (players_per_team) takes no more players; extra roster players
                    // (substitutes) watch until a slot opens.
                    // Only for a real join (from the menu or Spectator). A T<->CT move is a side swap
                    // (halftime, knife .switch) where the engine moves players one by one, so the
                    // target side still looks full and half the teams would be sent to Spectator.
                    if (isJoin && playerTeam is CsTeam.Terrorist or CsTeam.CounterTerrorist && !IsMatchCoach(player) && IsSideFull(playerTeam, player))
                    {
                        PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.cmd.teamfullspectator", matchConfig.PlayersPerTeam));
                        playerTeam = CsTeam.Spectator;
                    }
                    if (joinedTeam == playerTeam || joinedTeam == CsTeam.None)
                        return HookResult.Continue;

                    // (Off-roster players were mapped to Spectator above: SwitchPlayerTeam ignores
                    // None, so they used to keep whatever team the engine auto-assigned.)
                    SwitchPlayerTeam(player, playerTeam);

                    return HookResult.Continue;
                }
            );

            // Respawn a fresh team-joiner during the ready-phase "fake warmup". The HTML ready panel
            // (matchzy_ready_hint_style 1) forces m_bWarmupPeriod=false to hide the native banner,
            // which also disables warmup's automatic respawn of someone who just picked a team - so
            // they get stuck in the observer/spectator cam for several seconds until a later respawn
            // wave. Respawn them promptly. T/CT only (never respawn a spectator -> crash), and only if
            // they aren't already alive. matchzy_warmup_instant_respawn promises the same in a real
            // warmup: mp_respawn_on_death only brings back the dead, not someone joining mid-round.
            // Controller-level validity only: a fresh joiner (from None or Spectator) has no player
            // pawn yet, so IsPlayerValid failed for exactly the players this is for.
            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    if (!readyAvailable || matchStarted || !(_fakeWarmupActive || warmupInstantRespawn.Value))
                        return HookResult.Continue;
                    if (@event.Team != (int)CsTeam.Terrorist && @event.Team != (int)CsTeam.CounterTerrorist)
                        return HookResult.Continue;

                    CCSPlayerController? player = @event.Userid;
                    if (player == null || !player.IsValid || player.IsBot || player.IsHLTV || player.Connected != PlayerConnectedState.Connected)
                        return HookResult.Continue;
                    // Coaches are intentionally unspawned - never respawn them.
                    if (matchzyTeam1.coach.Contains(player) || matchzyTeam2.coach.Contains(player))
                        return HookResult.Continue;

                    // Polls until the team has applied, then respawns (recreating the pawn when the
                    // handle is empty); stops once alive or when the ready phase ends.
                    CsTeam team = (CsTeam)@event.Team;
                    // Three times the usual wait (6 s): while the warmup round is loading (the
                    // restarts StartWarmup queues) a respawn does not take, and the player should
                    // be in as soon as it does instead of waiting for the next respawn wave.
                    RespawnWhenTeamApplied(player, team, RespawnRetryAttempts * 3,
                        keepGoing: () => readyAvailable && !matchStarted && (_fakeWarmupActive || warmupInstantRespawn.Value)
                            && !matchzyTeam1.coach.Contains(player) && !matchzyTeam2.coach.Contains(player));

                    return HookResult.Continue;
                },
                HookMode.Post
            );

            // Someone who spawned on T/CT and then went to Spectator (an observer auto-assigned by the
            // team menu timeout before the roster lock moved them, or anyone picking Spectator in a
            // .match / .scrim warmup) leaves their dead player pawn on the spawn point it took: the
            // controller observes through a separate observer pawn. The body kept that spawn
            // occupied, so at the next round start a player spawned on someone else or not at all.
            // Park the body away from the spawns. Not in practice, and not while live (a body there
            // lies where the player died, not on a spawn).
            RegisterEventHandler<EventPlayerTeam>(
                (@event, info) =>
                {
                    if (isPractice || isMatchLive)
                        return HookResult.Continue;
                    if (@event.Team != (int)CsTeam.Spectator)
                        return HookResult.Continue;
                    if (@event.Oldteam != (int)CsTeam.Terrorist && @event.Oldteam != (int)CsTeam.CounterTerrorist)
                        return HookResult.Continue;
                    CCSPlayerController? player = @event.Userid;
                    if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
                        return HookResult.Continue;
                    int? userId = player.UserId;
                    // Off the event: the team change kills the pawn inside it.
                    AddTimer(0.1f, () => ParkSpectatorBody(player, userId));
                    return HookResult.Continue;
                },
                HookMode.Post
            );

            AddCommandListener(
                "jointeam",
                (player, info) =>
                {
                    if ((isMatchSetup || isVeto) && player != null && player.IsValid && IsTeamWhitelistConfigured())
                    {
                        if (int.TryParse(info.ArgByIndex(1), out int joiningTeam))
                        {
                            // Halftime: the side the team is on now, where its players and its free
                            // slot are. The next half's side is still full of the other team.
                            int playerTeam = (int)GetPlayerTeamInEngine(player);

                            // Allow spectators to join freely (team 1 = spectator in CS2)
                            if (joiningTeam == 1)
                            {
                                return HookResult.Continue;
                            }

                            // For other teams, restrict to assigned team. Someone who is not in the
                            // match (None) only gets Spectator: "jointeam 0" is the menu's
                            // auto-select and used to match None, so an observer was put on a
                            // side, took a spawn and was only then moved to Spectator.
                            if (joiningTeam != playerTeam || (playerTeam == (int)CsTeam.None && !IsMatchCoach(player)))
                            {
                                return HookResult.Stop;
                            }

                            // ...and only while it has room (players_per_team; coaches excluded).
                            if (!IsMatchCoach(player) && IsSideFull((CsTeam)joiningTeam, player))
                            {
                                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.cmd.teamfull", matchConfig.PlayersPerTeam));
                                return HookResult.Stop;
                            }
                        }
                    }
                    // Ready phase: a T <-> CT change from the team menu. The engine's own change
                    // leaves the player dead and observing, where the respawn call does nothing, so
                    // they sat out until the next round reset (about 7 seconds in the ready phase's
                    // round) instead of spawning right away as in a warmup. Do the change the way
                    // practice .t / .ct does (suicide, next frame SwitchTeam, respawn), which keeps
                    // the controller on its player pawn. Joins from Spectator or the team menu, a
                    // full side and coaches stay with the engine.
                    if (player != null && player.IsValid && !player.IsBot && !player.IsHLTV
                        && readyAvailable && !matchStarted && !isPractice && !isVeto
                        && (_fakeWarmupActive || warmupInstantRespawn.Value)
                        && int.TryParse(info.ArgByIndex(1), out int wantedTeam)
                        && (wantedTeam == (int)CsTeam.Terrorist || wantedTeam == (int)CsTeam.CounterTerrorist)
                        && (player.TeamNum == (byte)CsTeam.Terrorist || player.TeamNum == (byte)CsTeam.CounterTerrorist)
                        && player.TeamNum != wantedTeam
                        && !IsMatchCoach(player) && !IsSideFull((CsTeam)wantedTeam, player))
                    {
                        SideSwitchCommand(player, (CsTeam)wantedTeam);
                        return HookResult.Stop;
                    }
                    return HookResult.Continue;
                }
            );

            AddCommandListener("noclip", OnConsoleNoClip); // Override noclip
            // Valve's raw round restore goes through MatchZy's restore (matchzy_raw_backup_restore).
            AddCommandListener("mp_backup_restore_load_file", OnRawBackupRestoreCommand, HookMode.Pre);

            RegisterKnifeSideVote();
            RegisterReadyStallHint();

            RegisterEventHandler<EventRoundEnd>(
                (@event, info) =>
                {
                    if (!isKnifeRound)
                        return HookResult.Continue;

                    DetermineKnifeWinner();
                    @event.Winner = knifeWinner;
                    int finalEvent = 10;
                    if (knifeWinner == 3)
                    {
                        finalEvent = 8;
                    }
                    else if (knifeWinner == 2)
                    {
                        finalEvent = 9;
                    }
                    @event.Reason = finalEvent;
                    // A pause requested while the knife was being played never got a freeze time to
                    // land in; release it so side selection is not paused, and ask again once live.
                    CarryPendingPauseToLive();
                    isSideSelectionPhase = true;
                    isKnifeRound = false;
                    try { PublishKnifeRoundEnded(knifeWinner); }
                    catch (Exception e) { Log($"[PhaseEvents] knife_round_ended: {e.Message}"); }
                    StartAfterKnifeWarmup();

                    return HookResult.Changed;
                },
                HookMode.Pre
            );

            RegisterEventHandler<EventRoundEnd>(
                (@event, info) =>
                {
                    try
                    {
                        // Practice rounds still tick (mp_roundtime 60), so the round-history strip
                        // refills with icons nobody wants in practice. Wipe it again after each round
                        // end; the engine bumps the counters during/just after the event, so a delayed
                        // pass is needed on top of the next-frame one. Dryrun is excluded on purpose -
                        // it plays real rounds and its history is meaningful until .exitdry.
                        if (isPractice && !isDryRun && !matchStarted)
                        {
                            Server.NextFrame(() => ClearRoundHistory());
                            AddTimer(2.0f, () => ClearRoundHistory(), TimerFlags.STOP_ON_MAPCHANGE);
                        }

                        // Dryrun does NOT auto-end on round end: it keeps playing rounds (add bots, play
                        // with friends, run multiple rounds) until an admin explicitly runs .exitdry.
                        // So no special dryrun handling here - it simply falls through the !isMatchLive
                        // guard below and rounds continue like a normal non-live game.
                        if (!isMatchLive)
                            return HookResult.Continue;
                        HandlePostRoundEndEvent(@event);
                        return HookResult.Continue;
                    }
                    catch (Exception e)
                    {
                        Log($"[EventRoundEnd FATAL] An error occurred: {e.Message}");
                        return HookResult.Continue;
                    }
                },
                HookMode.Post
            );

            RegisterListener<Listeners.OnMapStart>(mapName =>
            {
                ForgetPracticeTeamSize();
                // The cached cs_gamerules proxy belongs to the previous map's entity system.
                InvalidateGameRulesCache();
                ClearCoachSpawnCache();
                ForgetPracticeEntitiesOnMapStart();
                // Set by FinishVeto when it queued a changelevel; the new map is here.
                mapChangePending = false;
                mapEnding = false;
                // A fresh map: new CSTV client, no controllers left over from a finished match.
                mapReloadRequired = false;
                teamSidesAheadOfEngine = false;
                // .mute (all chat off) lasts one map.
                ResetAllChatVote();
                // Server.CurrentTime restarts near 0 on a new map: a settle window from the old map
                // would hold back the coach weapon strip for minutes.
                coachStripSettleUntil = 0;
                RestoreBotControllable();

                // Re-arm AutoStart latch: allow exactly one AutoStart for this new map.
                autoStartLatched = false;

                // Clear the .map debounce stamp: it holds a time from the PREVIOUS map and
                // Server.CurrentTime restarts near 0 here, so a stale stamp would make the next
                // .map look like a duplicate and get silently dropped.
                _lastMapChangeRequestTime = -999f;

                // A map change stops GOTV recording engine-side. Map changes we do not drive ourselves
                // (CS2-SimpleAdmin css_map, an RTV plugin, a plain changelevel) skip our teardown, so
                // without this isDemoRecording stayed true and every later match silently refused to
                // start a demo on the "already recording" guard.
                ResetDemoStateOnMapStart();
                ScheduleDemoLiveOnlyCheck();

                // Coach-spawn markers: the beams/labels are destroyed by the map change but the toggle
                // stayed "on" (stale entity handles). Refresh so .showcoachspawns keeps working across
                // a map change instead of going invisible-but-still-on.
                RefreshCoachSpawnVizOnMapStart();
                RefreshBotPosVizOnMapStart();
                AddTimer(
                    1.0f,
                    () =>
                    {
                        // Refresh cached team entities after map load (entities aren't available immediately)
                        RefreshTeamEntities();

                        // Resume a match whose load triggered this changelevel: re-load the stashed
                        // config on the target map (skipMapChange -> no second changelevel) and restore
                        // the caller-set flags captured in OnMapEndHandler. Without this the match was
                        // wiped by the changelevel's ResetMatch and the server would AutoStart instead.
                        if (pendingMatchLoadJson != null)
                        {
                            string json = pendingMatchLoadJson;
                            bool wasG5 = pendingMatchLoadIsG5;
                            string configFile = pendingMatchLoadConfigFile;
                            pendingMatchLoadJson = null;
                            pendingMatchLoadIsG5 = false;
                            pendingMatchLoadConfigFile = "";
                            Log($"[OnMapStart] Resuming pending match load on {mapName} (get5={wasG5})");
                            bool ok = LoadMatchFromJSON(json, skipMapChange: true);
                            if (ok)
                            {
                                if (wasG5) isG5ApiMatch = true;
                                if (configFile != "") loadedConfigFile = configFile;
                            }
                            else
                            {
                                Log($"[OnMapStart] Pending match re-load FAILED on {mapName}; resetting.");
                                ResetMatch();
                            }
                            FlushPendingLoadConnects(ok);
                            return;
                        }

                        if (!isMatchSetup)
                        {
                            AutoStart();
                            return;
                        }

                        // A loaded match continued on this map (series map 2, the veto's map, a restore):
                        // make sure it is the map the match expects. A plain map change from another
                        // plugin or .map during warmup would otherwise keep the match on a map that is
                        // not in its map list.
                        if (!isPreVeto && !isVeto && matchConfig.CurrentMapNumber < matchConfig.Maplist.Count)
                        {
                            string expectedMap = matchConfig.Maplist[matchConfig.CurrentMapNumber];
                            // Plain names only: a workshop id/spec carries no reliable name to compare
                            // against, and changing to it on every map start could loop. A plain name
                            // that is a known workshop map is reloaded through its workshop id.
                            bool plainMapName = !expectedMap.All(char.IsDigit) && !expectedMap.Contains('/') && !expectedMap.Contains(':');
                            if (plainMapName && !string.Equals(expectedMap, mapName, StringComparison.OrdinalIgnoreCase)
                                && (IsStockMap(expectedMap) || IsKnownWorkshopMap(expectedMap)))
                            {
                                Log($"[OnMapStart] Loaded match expects {expectedMap} but the server is on {mapName}; changing back.");
                                ChangeMap(expectedMap, 3);
                                return;
                            }
                        }

                        if (isWarmup)
                            StartWarmup();
                        // Players stay connected across the map change; put them on the sides of this map.
                        PlaceMatchPlayers();
                        if (isPractice)
                            StartPracticeMode();
                    }
                );
            });

            RegisterEventHandler<EventPlayerDeath>(
                (@event, info) =>
                {
                    // Setting money back to 16000 when a player dies in warmup
                    var player = @event.Userid;
                    if (!isWarmup)
                        return HookResult.Continue;
                    if (!IsPlayerValid(player))
                        return HookResult.Continue;
                    if (player!.InGameMoneyServices != null)
                        player.InGameMoneyServices.Account = 16000;
                    return HookResult.Continue;
                }
            );

            // Practice side-switch (.t/.ct/.spec) suicide must not count as a death. This Post
            // handler fires AFTER the engine has incremented the death stat, so decrementing here
            // lands on the same tick - the scoreboard never settles on the +1.
            RegisterEventHandler<EventPlayerDeath>(
                (@event, info) =>
                {
                    var victim = @event.Userid;
                    if (victim == null || !victim.IsValid || victim.UserId == null)
                        return HookResult.Continue;
                    if (!practiceSwitchNoDeath.Remove(victim.UserId.Value))
                        return HookResult.Continue;

                    var ms = victim.ActionTrackingServices?.MatchStats;
                    if (ms != null)
                        ms.Deaths = Math.Max(0, ms.Deaths - 1);
                    // Suicide also docks a point - give it back so the switch is score-neutral.
                    victim.Score += 1;
                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerDeath>(
                (@event, info) =>
                {
                    if (!isMatchLive)
                        return HookResult.Continue;

                    var victim = @event.Userid;
                    var attacker = @event.Attacker;
                    var assister = @event.Assister;

                    OnAdvancedStatsPlayerDeath(victim, attacker, assister, @event.Weapon ?? "", @event.Assistedflash, @event.Headshot);

                    return HookResult.Continue;
                }
            );

            // Advanced stats: bomb plants/defuses and team flashes (not gated on the remote log URL,
            // unlike the scorebot handlers below, so the stats are complete either way).
            // Each of these reads its event fields (native calls, and a string for Weapon) as
            // arguments, so the live check comes first: these fire in warmup, knife and practice too.
            RegisterEventHandler<EventBombPlanted>((@event, info) =>
            {
                if (!isMatchLive)
                    return HookResult.Continue;
                OnAdvancedStatsBombPlanted(@event.Userid);
                return HookResult.Continue;
            });
            RegisterEventHandler<EventBombDefused>((@event, info) =>
            {
                if (!isMatchLive)
                    return HookResult.Continue;
                OnAdvancedStatsBombDefused(@event.Userid);
                return HookResult.Continue;
            });
            RegisterEventHandler<EventPlayerBlind>((@event, info) =>
            {
                if (!isMatchLive)
                    return HookResult.Continue;
                OnAdvancedStatsPlayerBlind(@event.Userid, @event.Attacker, @event.BlindDuration);
                return HookResult.Continue;
            });
            // Advanced stats: damage per round, HE and fire damage, grenades thrown.
            RegisterEventHandler<EventPlayerHurt>((@event, info) =>
            {
                if (!isMatchLive)
                    return HookResult.Continue;
                try
                {
                    OnAdvancedStatsPlayerHurt(@event.Userid, @event.Attacker, @event.Weapon ?? "", @event.DmgHealth, @event.Health);
                }
                catch (Exception e)
                {
                    Log($"[EventPlayerHurt FATAL] {e.Message}");
                }
                return HookResult.Continue;
            });
            RegisterEventHandler<EventGrenadeThrown>((@event, info) =>
            {
                if (!isMatchLive)
                    return HookResult.Continue;
                try
                {
                    OnAdvancedStatsGrenadeThrown(@event.Userid, @event.Weapon ?? "");
                }
                catch (Exception e)
                {
                    Log($"[EventGrenadeThrown FATAL] {e.Message}");
                }
                return HookResult.Continue;
            });

            // ── Live scorebot: player_death event ──
            // Gated on isMatchLive (not matchStarted, which also covers the knife round and the
            // post-knife side selection warmup), like player_hurt and the utility events.
            RegisterEventHandler<EventPlayerDeath>(
                (@event, info) =>
                {
                    // Not the second before the going-live restart: it wipes what happens there.
                    if (!isMatchLive || IsGoingLiveRestartPending())
                        return HookResult.Continue;
                    if (string.IsNullOrEmpty(matchConfig.RemoteLogURL))
                        return HookResult.Continue;

                    var victim = @event.Userid;
                    if (victim == null || !victim.IsValid)
                        return HookResult.Continue;
                    // The coach is killed at the end of every freeze time; that is not a round death.
                    if (IsMatchCoach(victim))
                        return HookResult.Continue;

                    var attacker = @event.Attacker;
                    var assister = @event.Assister;
                    bool isSuicide = attacker == null || !attacker.IsValid || attacker == victim;

                    // Count alive players per team AFTER this death
                    var (ctAlive, tAlive) = CountAlivePlayers();

                    if (UseGet5Events)
                    {
                        bool assisterValid = assister != null && assister.IsValid;
                        bool bomb = @event.Weapon == "planted_c4";
                        bool killedByOther = attacker != null && attacker.IsValid && attacker != victim;
                        PublishEvent(new Get5PlayerDeathEvent
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            RoundNumber = GetRoundNumer(),
                            RoundTime = LiveRoundTimeMs(),
                            Player = Get5Player(victim),
                            Weapon = Get5Weapon(@event.Weapon),
                            Bomb = bomb,
                            Headshot = @event.Headshot,
                            ThruSmoke = @event.Thrusmoke,
                            Penetrated = @event.Penetrated,
                            AttackerBlind = @event.Attackerblind,
                            NoScope = @event.Noscope,
                            // Get5: falling or your own grenade is a suicide, the bomb is not.
                            Suicide = !bomb && !killedByOther,
                            FriendlyFire = killedByOther && attacker!.TeamNum == victim.TeamNum,
                            Attacker = killedByOther ? Get5Player(attacker!) : null,
                            Assist = assisterValid ? new Get5AssistInfo
                            {
                                Player = Get5Player(assister!),
                                FriendlyFire = assister!.TeamNum == victim.TeamNum,
                                FlashAssist = @event.Assistedflash,
                            } : null,
                            CtAlive = ctAlive,
                            TAlive = tAlive,
                        });
                        return HookResult.Continue;
                    }

                    var deathEvent = new PlayerDeathLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = GetRoundNumer(),
                        AttackerName = isSuicide ? null : attacker?.PlayerName,
                        AttackerSteamId = isSuicide ? null : attacker?.SteamID.ToString(),
                        AttackerTeam = isSuicide ? null : GetTeamSide(attacker),
                        VictimName = victim.PlayerName,
                        VictimSteamId = victim.SteamID.ToString(),
                        VictimTeam = GetTeamSide(victim),
                        AssisterName = assister != null && assister.IsValid ? assister.PlayerName : null,
                        AssisterSteamId = assister != null && assister.IsValid ? assister.SteamID.ToString() : null,
                        Weapon = @event.Weapon ?? "unknown",
                        Headshot = @event.Headshot,
                        Penetrated = @event.Penetrated > 0,
                        Noscope = @event.Noscope,
                        Thrusmoke = @event.Thrusmoke,
                        Attackerblind = @event.Attackerblind,
                        IsSuicide = isSuicide,
                        CtAlive = ctAlive,
                        TAlive = tAlive,
                    };

                    PublishEvent(deathEvent);
                    return HookResult.Continue;
                },
                HookMode.Post
            );

            // ── Live scorebot: bomb_planted event (live rounds only, not the knife round) ──
            RegisterEventHandler<EventBombPlanted>(
                (@event, info) =>
                {
                    if (!isMatchLive)
                        return HookResult.Continue;
                    if (string.IsNullOrEmpty(matchConfig.RemoteLogURL))
                        return HookResult.Continue;

                    var player = @event.Userid;
                    if (player == null || !player.IsValid)
                        return HookResult.Continue;

                    var (ctAlive, tAlive) = CountAlivePlayers();

                    if (UseGet5Events)
                    {
                        PublishEvent(new Get5BombPlayerEvent("bomb_planted")
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            RoundNumber = GetRoundNumer(),
                            RoundTime = LiveRoundTimeMs(),
                            Player = Get5Player(player),
                            Site = Get5BombSite(refresh: true),
                            CtAlive = ctAlive,
                            TAlive = tAlive,
                        });
                        return HookResult.Continue;
                    }

                    var plantEvent = new BombPlantedLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = GetRoundNumer(),
                        PlayerName = player.PlayerName,
                        PlayerSteamId = player.SteamID.ToString(),
                        Site = GetPlantedBombSite(refresh: true),
                        CtAlive = ctAlive,
                        TAlive = tAlive,
                    };

                    PublishEvent(plantEvent);
                    return HookResult.Continue;
                }
            );

            // ── Live scorebot: bomb_defused event (live rounds only, not the knife round) ──
            RegisterEventHandler<EventBombDefused>(
                (@event, info) =>
                {
                    if (!isMatchLive)
                        return HookResult.Continue;
                    if (string.IsNullOrEmpty(matchConfig.RemoteLogURL))
                        return HookResult.Continue;

                    var player = @event.Userid;
                    if (player == null || !player.IsValid)
                        return HookResult.Continue;

                    var (ctAlive, tAlive) = CountAlivePlayers();

                    if (UseGet5Events)
                    {
                        PublishEvent(new Get5BombDefusedEvent
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            RoundNumber = GetRoundNumer(),
                            RoundTime = LiveRoundTimeMs(),
                            Player = Get5Player(player),
                            Site = Get5BombSite(),
                            BombTimeRemaining = BombTimeRemainingMs(),
                            CtAlive = ctAlive,
                            TAlive = tAlive,
                        });
                        return HookResult.Continue;
                    }

                    var defuseEvent = new BombDefusedLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = GetRoundNumer(),
                        PlayerName = player.PlayerName,
                        PlayerSteamId = player.SteamID.ToString(),
                        Site = GetPlantedBombSite(),
                        CtAlive = ctAlive,
                        TAlive = tAlive,
                    };

                    PublishEvent(defuseEvent);
                    return HookResult.Continue;
                }
            );

            // ── Live scorebot: freezetime_end event ──
            RegisterEventHandler<EventRoundFreezeEnd>(
                (@event, info) =>
                {
                    if (!isMatchLive)
                        return HookResult.Continue;
                    MarkLiveRoundPlayStart();
                    roundStartSentByRestore = false;
                    if (string.IsNullOrEmpty(matchConfig.RemoteLogURL))
                        return HookResult.Continue;

                    int ctAlive = 0,
                        tAlive = 0;
                    int ctPlayers = 0,
                        tPlayers = 0,
                        ctEquipment = 0,
                        tEquipment = 0;
                    var players = new List<LivePlayerInfo>();
                    var get5Players = new List<Get5FreezetimePlayer>();

                    // All controllers, bots included: playerData holds humans only, so bots were missing
                    // from the alive counts (and from the Get5 players list, while player_hurt reports them).
                    foreach (var p in Utilities.GetPlayers())
                    {
                        if (p == null || !p.IsValid || p.IsHLTV || IsMatchCoach(p))
                            continue;
                        if (p.PlayerPawn?.Value == null)
                            continue;

                        var pawn = p.PlayerPawn.Value;
                        // ItemServices is materialized as the base CPlayer_ItemServices, so an
                        // `as CCSPlayer_ItemServices` cast is always null; wrap the pointer instead.
                        var itemServicesPtr = pawn.ItemServices;
                        var csItemServices = itemServicesPtr != null ? new CCSPlayer_ItemServices(itemServicesPtr.Handle) : null;
                        bool alive = pawn.LifeState == (byte)LifeState_t.LIFE_ALIVE;
                        string side =
                            p.TeamNum == (int)CsTeam.CounterTerrorist ? "CT"
                            : p.TeamNum == (int)CsTeam.Terrorist ? "T"
                            : "SPEC";
                        if (side == "SPEC")
                            continue;

                        if (alive)
                        {
                            if (side == "CT")
                                ctAlive++;
                            else
                                tAlive++;
                        }

                        int equipmentValue = alive ? pawn.CurrentEquipmentValue : 0;
                        if (side == "CT")
                        {
                            ctPlayers++;
                            ctEquipment += equipmentValue;
                        }
                        else
                        {
                            tPlayers++;
                            tEquipment += equipmentValue;
                        }

                        if (UseGet5Events)
                        {
                            int userId = p.UserId ?? 0;
                            get5Players.Add(new Get5FreezetimePlayer
                            {
                                SteamId = p.IsBot ? $"BOT-{userId}" : p.SteamID.ToString(),
                                Name = p.PlayerName,
                                UserId = userId,
                                Side = Get5Side(p.TeamNum),
                                IsBot = p.IsBot,
                                Health = alive ? pawn.Health : 0,
                                Armor = pawn.ArmorValue,
                                HasHelmet = csItemServices?.HasHelmet == true,
                                HasDefuser = csItemServices?.HasDefuser == true,
                                Money = p.InGameMoneyServices?.Account ?? 0,
                                EquipmentValue = equipmentValue,
                            });
                            continue;
                        }

                        // The legacy list stays humans only, as before.
                        if (p.IsBot)
                            continue;
                        players.Add(
                            new LivePlayerInfo
                            {
                                Name = p.PlayerName,
                                SteamId = p.SteamID.ToString(),
                                Team = side,
                                Hp = alive ? pawn.Health : 0,
                                Armor = pawn.ArmorValue,
                                HasHelmet = csItemServices?.HasHelmet == true,
                                HasDefuser = csItemServices?.HasDefuser == true,
                                Money = p.InGameMoneyServices?.Account ?? 0,
                                EquipmentValue = equipmentValue,
                            }
                        );
                    }

                    bool pistolRound = StatsMathLogic.IsPistolRound(GetRoundNumer(), ConVar.Find("mp_maxrounds")?.GetPrimitiveValue<int>() ?? 0);
                    roundCtEquipmentValue = ctEquipment;
                    roundTEquipmentValue = tEquipment;
                    roundCtBuyType = StatsMathLogic.BuyType(ctEquipment, ctPlayers, pistolRound);
                    roundTBuyType = StatsMathLogic.BuyType(tEquipment, tPlayers, pistolRound);

                    if (UseGet5Events)
                    {
                        PublishEvent(new Get5FreezetimeEndEvent
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            RoundNumber = GetRoundNumer(),
                            CtAlive = ctAlive,
                            TAlive = tAlive,
                            Players = get5Players,
                            CtEquipmentValue = ctEquipment,
                            TEquipmentValue = tEquipment,
                            CtBuyType = roundCtBuyType,
                            TBuyType = roundTBuyType,
                        });
                        return HookResult.Continue;
                    }

                    var freezeEndEvent = new FreezetimeEndLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = GetRoundNumer(),
                        CtAlive = ctAlive,
                        TAlive = tAlive,
                        Players = players,
                        CtEquipmentValue = ctEquipment,
                        TEquipmentValue = tEquipment,
                        CtBuyType = roundCtBuyType,
                        TBuyType = roundTBuyType,
                    };

                    PublishEvent(freezeEndEvent);
                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerHurt>(
                (@event, info) =>
                {
                    // Plain warmup: neither branch below has anything to do.
                    if (!matchStarted && !isPractice)
                        return HookResult.Continue;

                    CCSPlayerController? attacker = @event.Attacker;
                    CCSPlayerController? victim = @event.Userid;

                    if (!IsPlayerValid(attacker) || !IsPlayerValid(victim))
                        return HookResult.Continue;

                    if (isPractice && victim!.IsBot && !attacker!.IsBot)
                    {
                        PrintPracticeBotDamage(attacker!, victim, @event);
                        OnPracticeSprayBotHurt(attacker!, @event);
                        return HookResult.Continue;
                    }

                    if (!attacker!.IsValid)
                        return HookResult.Continue;

                    bool isDamageDealt = @event.DmgHealth > 0 || @event.DmgArmor > 0;
                    if (attacker.IsBot && !isDamageDealt)
                        return HookResult.Continue;
                    if (matchStarted && victim!.TeamNum != attacker.TeamNum)
                    {
                        int targetId = (int)victim.UserId!;
                        UpdatePlayerDamageInfo(@event, targetId);
                        if (attacker != victim)
                            playerHasTakenDamage = true;
                    }

                    return HookResult.Continue;
                }
            );

            RegisterLiveUtilityEvents();
            RegisterStatsLiveEvents();
            RegisterPlayerSayListeners();
            StartForfeitMonitor();
            StartEmptyShutdownMonitor();

            // ── Live scorebot: player_hurt event ──
            RegisterEventHandler<EventPlayerHurt>(
                (@event, info) =>
                {
                    // Not the second before the going-live restart: it wipes what happens there.
                    if (!isMatchLive || IsGoingLiveRestartPending())
                        return HookResult.Continue;
                    if (string.IsNullOrEmpty(matchConfig.RemoteLogURL))
                        return HookResult.Continue;

                    var victim = @event.Userid;
                    // Get5 reports bots (player.is_bot); the legacy format leaves bot victims out.
                    if (victim == null || !victim.IsValid || (victim.IsBot && !UseGet5Events))
                        return HookResult.Continue;

                    var attacker = @event.Attacker;
                    bool hasDamage = @event.DmgHealth > 0 || @event.DmgArmor > 0;
                    if (!hasDamage)
                        return HookResult.Continue;

                    if (UseGet5Events)
                    {
                        PublishEvent(new Get5PlayerHurtEvent
                        {
                            MatchId = liveMatchId,
                            MapNumber = matchConfig.CurrentMapNumber,
                            RoundNumber = GetRoundNumer(),
                            RoundTime = LiveRoundTimeMs(),
                            Player = Get5Player(victim),
                            Attacker = Get5PlayerOrNull(attacker),
                            Weapon = Get5Weapon(@event.Weapon),
                            Damage = @event.DmgHealth,
                            DamageArmor = @event.DmgArmor,
                            Health = @event.Health,
                            Armor = @event.Armor,
                            Hitgroup = @event.Hitgroup,
                            FriendlyFire = attacker != null && attacker.IsValid && attacker != victim && attacker.TeamNum == victim.TeamNum,
                        });
                        return HookResult.Continue;
                    }

                    var hurtEvent = new PlayerHurtLiveEvent
                    {
                        MatchId = liveMatchId,
                        MapNumber = matchConfig.CurrentMapNumber,
                        RoundNumber = GetRoundNumer(),
                        AttackerName = attacker != null && attacker.IsValid && !attacker.IsBot ? attacker.PlayerName : null,
                        AttackerSteamId = attacker != null && attacker.IsValid && !attacker.IsBot ? attacker.SteamID.ToString() : null,
                        VictimName = victim.PlayerName,
                        VictimSteamId = victim.SteamID.ToString(),
                        VictimTeam = GetTeamSide(victim),
                        HpRemaining = @event.Health,
                        ArmorRemaining = @event.Armor,
                        DamageHealth = @event.DmgHealth,
                        DamageArmor = @event.DmgArmor,
                        Weapon = @event.Weapon ?? "unknown",
                        Hitgroup = @event.Hitgroup,
                    };

                    PublishEvent(hurtEvent);
                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerChat>(
                (@event, info) =>
                {
                    int index = @event.Userid + 1;

                    if (@event.Userid < 0)
                    {
                        // This is likely a console command or invalid event, skip processing
                        return HookResult.Continue;
                    }

                    // Everything below is dot-command dispatch. An ordinary chat line was trimmed,
                    // lower-cased, split and compared against some sixty command words first.
                    string? chatText = @event.Text;
                    if (chatText == null)
                        return HookResult.Continue;
                    int firstChar = 0;
                    while (firstChar < chatText.Length && char.IsWhiteSpace(chatText[firstChar]))
                        firstChar++;
                    if (firstChar >= chatText.Length || chatText[firstChar] != '.')
                        return HookResult.Continue;

                    var playerUserId = NativeAPI.GetUseridFromIndex(index);

                    var originalMessage = chatText.Trim();
                    var message = originalMessage.ToLower();

                    var parts = originalMessage.Split(' ');
                    var messageCommand = parts.Length > 0 ? parts[0] : string.Empty;
                    var messageCommandArg = parts.Length > 1 ? string.Join(' ', parts.Skip(1)) : string.Empty;

                    CCSPlayerController? player = null;
                    if (playerData.TryGetValue(playerUserId, out CCSPlayerController? value))
                    {
                        player = value;
                    }

                    if (player == null)
                    {
                        // playerData intentionally excludes team==None players during match setup /
                        // match-mode-only (the ready/whitelist gate). But that must NOT kill chat
                        // command dispatch, else a spectator/unassigned admin loses EVERY dot command
                        // (.ma, .match, .stopmatch, ...) - !ma still works only because CSS's ! trigger
                        // bypasses this path. Resolve the controller directly so dot commands dispatch;
                        // each handler still runs its own admin/state checks. The direct lookup comes
                        // first: rebuilding playerData (a scan of every controller) on each such chat
                        // line was pure overhead, since those players are excluded on purpose.
                        var directPlayer = Utilities.GetPlayerFromUserid(playerUserId);
                        if (directPlayer != null && directPlayer.IsValid && !directPlayer.IsBot && !directPlayer.IsHLTV)
                        {
                            player = directPlayer;
                        }
                        else
                        {
                            // Not resolvable directly: playerData may be stale, rebuild and retry.
                            UpdatePlayersMap();
                            if (!playerData.TryGetValue(playerUserId, out CCSPlayerController? playerValue))
                                return HookResult.Continue;
                            player = playerValue;
                        }
                    }

                    // Final null check - if player is still null after all attempts, return
                    if (player == null)
                    {
                        return HookResult.Continue;
                    }

                    // Duplicate-dispatch guard for servers that list "." in PublicChatTrigger /
                    // SilentChatTrigger in CounterStrikeSharp's configs/core.json. CSS's Host_Say
                    // detour routes ".cmd args" to "css_cmd args" and only fires player_chat
                    // afterwards, so by the time we get here the console handler has ALREADY run.
                    // Handling it a second time below executes the command twice and prints every
                    // reply twice. Skip only the commands MatchZy itself registers as css_* - the
                    // dot-only aliases (.rdy, .nr, .knife, ...) have no console twin, CSS does
                    // nothing for those, and this dispatch stays their only handler.
                    // See DetectDotChatTrigger (ConsoleCommands.cs).
                    if (_dotIsCssChatTrigger && dotTriggerDedupe.Value && message.Length > 1 && message[0] == '.')
                    {
                        // messageCommand is the first whitespace-separated token of the ORIGINAL
                        // (case-preserving) message, so lower it - console command names are lower.
                        string dotWord = messageCommand.Length > 1 ? messageCommand.Substring(1).ToLower() : string.Empty;
                        if (dotWord.Length > 0 && _ownConsoleCommands.Contains("css_" + dotWord))
                            return HookResult.Continue;
                    }

                    // Handling player commands - exact match first, then prefix-based
                    if (commandActions.TryGetValue(message, out var action))
                    {
                        action(player, null);
                        // Exact match found - skip prefix checks (these commands take no args)
                        return HookResult.Continue;
                    }

                    // Commands that take arguments are matched on the exact command word. A prefix
                    // match ran the wrong command: ".mapx" ran .map, ".spec x" ran .spawn (".sp"),
                    // ".banana" ran .ban. A trailing space in the old prefix meant "argument
                    // required"; that is kept as an explicit non-empty argument check.
                    string cmdWord = messageCommand.ToLowerInvariant();

                    // The handlers of these return without a word outside practice mode, so a
                    // player typing .delnade in warmup saw nothing happen. Say why instead.
                    if (!isPractice && PracticeOnlyArgCommands.Contains(cmdWord))
                    {
                        RequirePractice(player);
                        return HookResult.Continue;
                    }

                    // Practice extras (.botshoot, .startround, .placebot, .slp, ...): bare and argument forms.
                    if (HandlePracticeExtraChatCommand(player, cmdWord, messageCommandArg))
                        return HookResult.Continue;

                    // .1v1 / .wingman / .5v5 [map] (bare forms land here too: they are not in commandActions).
                    if (GameModeChatCommands.TryGetValue(cmdWord, out var chatGameMode))
                    {
                        HandleGameModeCommand(player, chatGameMode, messageCommandArg);
                        return HookResult.Continue;
                    }

                    // .dryrun 15 / .rr 15: dryrun freeze time (the bare forms match exactly above).
                    if ((cmdWord == ".dryrun" || cmdWord == ".dry") && messageCommandArg != "")
                    {
                        HandleDryRunCommand(player, messageCommandArg);
                        return HookResult.Continue;
                    }
                    if (cmdWord == ".rr" && messageCommandArg != "" && isDryRun)
                    {
                        HandleDryRunRestartRound(player, messageCommandArg);
                        return HookResult.Continue;
                    }
                    // ".rr 15" is the dryrun form only; outside a dryrun it got no answer at all.
                    if (cmdWord == ".rr" && messageCommandArg != "")
                    {
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.nodryrun"));
                        return HookResult.Continue;
                    }

                    if ((cmdWord == ".ffire" || cmdWord == ".friendlyfire") && messageCommandArg != "")
                    {
                        HandleFriendlyFireCommand(player, messageCommandArg);
                        return HookResult.Continue;
                    }

                    if (cmdWord == ".allchat" && messageCommandArg != "")
                    {
                        HandleAllChatCommand(player, messageCommandArg);
                        return HookResult.Continue;
                    }

                    // .report is handled (and hidden) by the say listener, before the line reaches chat.
                    if ((cmdWord == ".admin" || cmdWord == ".calladmin") && messageCommandArg != "")
                    {
                        HandleAdminCall(player, messageCommandArg, report: false);
                        return HookResult.Continue;
                    }

                    if (cmdWord == ".sidedecision")
                    {
                        HandleSideDecisionCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".addreadytime")
                    {
                        HandleAddReadyTimeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".readyrequired")
                    {
                        HandleReadyRequiredCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".teamsize")
                    {
                        HandleReadyRequiredCommand(player, messageCommandArg);
                    }

                    // The whole word ".restore": the argument-less aliases (.restorelast,
                    // .restorecurrent, .rrestore) are other words and matched exactly above. A bare
                    // ".restore" comes here too and gets the usage line (it got no answer before).
                    if (cmdWord == ".restore")
                    {
                        HandleRestoreCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".listbackups")
                    {
                        HandleListBackupsChatCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".asay")
                    {
                        HandleAdminSayCommand(player, messageCommandArg);
                    }

                    // .map chat dispatch (CSS's default chat triggers are ! and /, so . is not
                    // auto-routed to css_map - MatchZy handles it here). Skip it when MatchZy is
                    // yielding the map command (convar off, or a dedicated map plugin detected) so
                    // the owning plugin handles .map alone. HandleMapChangeCommand is also debounced,
                    // which covers servers that DO add . as a chat trigger (then .map hits both this
                    // dispatch and css_map) - without it the map would change twice and disconnect
                    // players (NETWORK_DISCONNECT_CREATE_SERVER_FAILED).
                    if (cmdWord == ".map" && mapConsoleCommandEnabled.Value && _conflictingMapPlugin == null)
                    {
                        HandleMapChangeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".savenade" || cmdWord == ".sn")
                    {
                        HandleSaveNadeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".delnade" || cmdWord == ".dn")
                    {
                        HandleDeleteNadeCommand(player, messageCommandArg);
                    }

                    // Players look for "smoke" or "lineup", not "nade": same delete under those words.
                    if (cmdWord is ".deletenade" or ".delnades" or ".delsmoke" or ".deletesmoke" or ".dellineup" or ".deletelineup")
                    {
                        HandleDeleteNadeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".importnade")
                    {
                        HandleImportNadeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".listnades" || cmdWord == ".lin")
                    {
                        HandleListNadesCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".libadd")
                    {
                        HandleLibAddCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".copynade")
                    {
                        HandleCopyNadeCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".sharenades")
                    {
                        HandleShareNadesCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".libremove")
                    {
                        HandleLibRemoveCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".liblist")
                    {
                        HandleLibListCommand(player, messageCommandArg);
                    }

                    if ((cmdWord is ".find" or ".findgo" or ".results" or ".draw" or ".throwsync" or ".nadespeed" or ".nextnade" or ".prevnade" or ".savelast" or ".save" or ".sl" or ".train") && messageCommandArg != "")
                    {
                        HandleFinderChatCommand(player, cmdWord, messageCommandArg);
                    }

                    if (cmdWord == ".help" && messageCommandArg != "")
                    {
                        SendAvailableCommandsMessage(player, full: true);
                    }

                    if (cmdWord == ".loadnade" || cmdWord == ".ln")
                    {
                        HandleLoadNadeCommand(player, messageCommandArg);
                    }

                    if ((cmdWord == ".warmupbots" && messageCommandArg != ""))
                    {
                        HandleWarmupBotsCommand(player, messageCommandArg);
                    }
                    // Named bot positions (arg forms). Order: longer prefixes first.
                    if (cmdWord == ".savebotpos" || cmdWord == ".sbp")
                    {
                        HandleSaveBotPosCommand(player, messageCommandArg);
                    }
                    else if (cmdWord == ".loadbotpos" || cmdWord == ".lbp")
                    {
                        HandleLoadBotPosCommand(player, messageCommandArg);
                    }
                    else if (cmdWord == ".delbotpos" || cmdWord == ".dbp")
                    {
                        HandleDelBotPosCommand(player, messageCommandArg);
                    }

                    // Named position slots (#2). No-arg .savepos/.loadpos/.listpos/.delpos hit the
                    // exact-match block above (returns early); these fire only for the arg forms.
                    if ((cmdWord == ".savepos" && messageCommandArg != ""))
                    {
                        HandleSavePosCommand(player, messageCommandArg);
                    }

                    if ((cmdWord == ".loadpos" && messageCommandArg != ""))
                    {
                        HandleLoadPosCommand(player, messageCommandArg);
                    }

                    if ((cmdWord == ".delpos" && messageCommandArg != ""))
                    {
                        HandleDelPosCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".spawn" || cmdWord == ".sp")
                    {
                        HandleSpawnCommand(player, messageCommandArg, player.TeamNum, "spawn");
                    }

                    if (cmdWord == ".ctspawn" || cmdWord == ".cts")
                    {
                        HandleSpawnCommand(player, messageCommandArg, (byte)CsTeam.CounterTerrorist, "ctspawn");
                    }

                    if (cmdWord == ".tspawn" || cmdWord == ".ts")
                    {
                        HandleSpawnCommand(player, messageCommandArg, (byte)CsTeam.Terrorist, "tspawn");
                    }

                    if (cmdWord == ".team1" || cmdWord == ".ctname")
                    {
                        HandleTeamNameChangeCommand(player, messageCommandArg, 1);
                    }

                    if (cmdWord == ".team2" || cmdWord == ".tname")
                    {
                        HandleTeamNameChangeCommand(player, messageCommandArg, 2);
                    }

                    if (cmdWord == ".savecoachspawn")
                    {
                        HandleSaveCoachSpawnCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".clearcoachspawns")
                    {
                        HandleClearCoachSpawnsCommand(player);
                    }

                    if (cmdWord == ".showcoachspawns")
                    {
                        OnShowCoachSpawnsCommand(player, null);
                    }
                    else if (cmdWord == ".listcoachspawns")
                    {
                        HandleListCoachSpawnsCommand(player);
                    }

                    // Order matters: .coachtest must not be swallowed by the .coach prefix.
                    if (cmdWord == ".coachtest")
                    {
                        OnCoachTestCommand(player, null);
                    }
                    else if (cmdWord == ".coach")
                    {
                        HandleCoachCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".ban")
                    {
                        HandeMapBanCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".pick")
                    {
                        HandeMapPickCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".back")
                    {
                        HandleBackCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".countdown")
                    {
                        HandleCountdownCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".repeat")
                    {
                        HandleRepeatCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".delay")
                    {
                        HandleDelayCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".throwindex")
                    {
                        HandleThrowIndexCommand(player, messageCommandArg);
                    }

                    if (cmdWord == ".throwidx")
                    {
                        HandleThrowIndexCommand(player, messageCommandArg);
                    }

                    SuggestChatCommand(player, cmdWord);

                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventPlayerBlind>(
                (@event, info) =>
                {
                    CCSPlayerController? player = @event.Userid;
                    CCSPlayerController? attacker = @event.Attacker;
                    if (!isPractice)
                        return HookResult.Continue;

                    if (!IsPlayerValid(player) || !IsPlayerValid(attacker))
                        return HookResult.Continue;

                    if (attacker!.IsValid && !attacker.IsBot)
                    {
                        double roundedBlindDuration = Math.Round(@event.BlindDuration, 2);
                        PrintToPlayerChat(attacker, Localizer.ForPlayer(attacker, "matchzy.pracc.blind", player!.PlayerName, roundedBlindDuration));
                    }

                    var userId = player!.UserId;

                    // #3 flash-test HUD: tell the VICTIM their own blind duration (pop-flash /
                    // self-flash tuning), opt-in per player via .flashtest. Distinct from the
                    // attacker readout above.
                    if (userId != null && !player.IsBot && flashTestList.Contains((int)userId))
                    {
                        double ownBlind = Math.Round(@event.BlindDuration, 2);
                        bool self = attacker!.Handle == player.Handle;
                        PrintToPlayerChat(player, Localizer.ForPlayer(player, self ? "matchzy.pm.flashtestself" : "matchzy.pm.flashtestother", $"{ownBlind}"));
                    }

                    if (userId != null && noFlashList.Contains((int)userId))
                    {
                        Server.NextFrame(() =>
                        {
                            // Re-validate player - may have disconnected
                            if (!IsPlayerValid(player))
                                return;
                            KillFlashEffect(player);
                        });
                    }

                    return HookResult.Continue;
                }
            );

            RegisterEventHandler<EventSmokegrenadeDetonate>(EventSmokegrenadeDetonateHandler);
            RegisterEventHandler<EventFlashbangDetonate>(EventFlashbangDetonateHandler);
            RegisterEventHandler<EventHegrenadeDetonate>(EventHegrenadeDetonateHandler);
            RegisterEventHandler<EventMolotovDetonate>(EventMolotovDetonateHandler);
            RegisterEventHandler<EventInfernoStartburn>(EventInfernoStartburnHandler);
            RegisterEventHandler<EventDecoyStarted>(EventDecoyDetonateHandler);
        }
    }
}
