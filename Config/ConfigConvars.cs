using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    public partial class MatchZy
    {
        public FakeConVar<bool> practiceAimLock = new("matchzy_practice_aim_lock", "Practice lineups: with the pin pulled on the spot of a loaded lineup, an aim that is within one degree of the saved aim is put back on it exactly, so a small nudge of the mouse does not spoil the throw. Default: true", true);
        public FakeConVar<bool> practiceAimRings = new("matchzy_practice_aim_rings", "Practice lineups: a player standing on a saved lineup spot sees a ring for each lineup thrown from there, where it is aimed (red, green when the crosshair is in it). Only that player sees them. Default: true", true);
        public FakeConVar<bool> practiceAutoShowLineups = new("matchzy_practice_autoshow_lineups", "Practice lineups: show a player's saved lineup marks as soon as they are in practice mode, without .shownades. Default: false", false);
        public FakeConVar<int> readyStallAdminHint = new("matchzy_ready_stall_admin_hint", "Loaded match: when the ready-up has waited this many seconds, the admins on the server get a chat line with who is missing or not ready, repeated at the same interval. 0 = off. Default: 180", 180);

        public FakeConVar<int> sideSelectionTimeout = new("matchzy_side_selection_timeout", "Seconds the knife round winners have to pick a side (.stay / .switch) before the sides stay as they are (minimum 5). Default: 60", 60);

        public FakeConVar<bool> knifeSideVote = new("matchzy_knife_side_vote", "After the knife round the winning team picks its side in the game's own vote panel (F1 = switch sides, F2 = stay). .stay / .switch keep working. Default: false", false);
        public FakeConVar<bool> practiceLineupsVisibleToAll = new("matchzy_practice_lineups_visible_to_all", "Practice lineups: every player can browse and load the lineups other players saved on the map (.nades -> Other players, .loadnade <name>). Only the owner can change or delete them. Default: true", true);
        public FakeConVar<bool> practiceLandingMarks = new("matchzy_practice_landing_marks", "Practice lineups: .shownades also shows a floating grenade where each saved lineup lands, and a loaded lineup a square where it lands. Default: false", false);
        public FakeConVar<bool> practiceLineupFloorSquares = new("matchzy_practice_lineup_floor_squares", "Practice lineups: .shownades draws a square on the floor under each throw spot mark. Default: false", false);
        public FakeConVar<bool> practiceThrowVerdict = new("matchzy_practice_throw_verdict", "Practice lineups: after a throw of a loaded lineup, say in chat how far from the saved landing it came down and show the score over the landing spot. Default: false", false);
        public FakeConVar<bool> practiceLineupFlightPath = new("matchzy_practice_lineup_flight_path", "Practice lineups: a loaded lineup draws the calculated flight path of its grenade as an orange line. Default: false", false);
        public FakeConVar<bool> practiceFinderEnabled = new("matchzy_practice_finder_enabled", "Practice lineups: allow .draw and .find (draw a landing box, let the server work out lineups that land in it). Default: true", true);
        public FakeConVar<bool> practiceDebugLog = new("matchzy_practice_debug_log", "Practice lineups: write a debug log of throws, verdicts and searches to <plugin>/calib/finder.log. For fault finding only. Default: false", false);

        public FakeConVar<bool> cstvKickGuard = new("matchzy_cstv_kick_guard", "Keep the bot quota from kicking the CSTV client: when CS2 trims bots (a lowered bot_quota, bot_quota_mode fill and a player joining a team) it kicks SourceTV first, which stops CSTV and splits the demo. Needs the KickBotFromTeam gamedata signature. Default: true", true);
        public FakeConVar<bool> demoLiveOnly = new("matchzy_demo_live_only", "Only live maps (match, scrim, hill) are recorded: MatchZy sets tv_autorecord 0 and stops any CSTV recording that runs outside a live map (CS2's tv_autorecord records every map from load, also practice and an idle server for hours). MatchZy's own match demos are not affected. false = tv_autorecord is left as the server sets it. Default: false", false);
        public FakeConVar<float> friendlyFlashMinDuration = new("matchzy_friendly_flash_min_duration_seconds", "Shortest blind time, in seconds, for a flashed teammate to count in friendlies_flashed. 0 counts every team flash. Default: 0", 0f);
        public FakeConVar<bool> statsIncludeBots = new("matchzy_stats_include_bots", "Whether bots on CT/T get player stats (database, CSV and stats events). Bots have no SteamID, so each is recorded under a stable id of 90000000000000000 plus a hash of its name. Default: false", false);

        public FakeConVar<string> remoteBackupContentType = new("matchzy_remote_backup_content_type", "Content-Type of the round backups sent to matchzy_remote_backup_url. \"application/json\" or \"application/octet-stream\" (what G5API accepts); the body is the same JSON either way. Default: application/json", "application/json");

        public FakeConVar<string> eventsFormat = new("matchzy_events_format", "Format of the live events sent to matchzy_remote_log_url (player_death, bomb_planted, player_hurt, ...). \"get5\" follows Get5's event schema (nested player/weapon objects, round_time), \"legacy\" is the flat format of 0.8.94 and older. Default: get5", "get5");

        public FakeConVar<int> emptyShutdownSeconds = new("matchzy_empty_shutdown_seconds", "Close the server (quit) after it has had no players for this many seconds, counted from server start too. Sends server_shutdown with reason empty first and waits for demo and backup uploads. 0 = off. Default: 0", 0);

        public FakeConVar<int> seriesEndShutdownSeconds = new("matchzy_series_end_shutdown_seconds", "Close the server (quit) this many seconds after a series ends, also on a forfeit, .gg or get5_endmatch. Sends server_shutdown with reason series_end first and waits for demo and backup uploads. 0 = off. Default: 0", 0);

        public FakeConVar<bool> smokeColorEnabled = new("matchzy_smoke_color_enabled", "Whether player-specific smoke color is enabled or not. Default: false", false);

        public FakeConVar<float> botJiggleRange = new("matchzy_botjiggle_range", "Practice .botjiggle: how far (units) bots strafe side-to-side. Default: 30", 30.0f);

        public FakeConVar<string> lineupTargetAngles = new("matchzy_lineup_target_angles", "Extra rotation (pitch yaw roll) added to the lineup trainer's aim target model, for tuning how it faces the wall. Default: \"0 0 0\"", "0 0 0");
        public FakeConVar<bool> replaySmooth = new("matchzy_replay_smooth", "Practice .replay / .strat bots: keep the client interpolating between path steps (no weapon hitch) and write the recorded aim after the bots think. false = the older per-tick teleport and setang only. Default: true", true);
        // Read from config.cfg as text at load (ConfigManager.ModeCfgAutoUpdateEnabled): the merge runs before the cfg is executed.
        public FakeConVar<bool> cfgAutoUpdate = new(ConfigManager.ModeCfgAutoUpdateCvar, "After a plugin update, carry changed and new defaults of the mode cfgs (warmup.cfg, live.cfg, prac.cfg ...) into the server's own files. Only lines that still have the old default are changed; the file as it was is kept as <name>.cfg.bak. Read when the plugin loads. Default: true", true);
        public FakeConVar<string> practiceFollowNadeDefault = new("matchzy_practice_follownade_default", "Practice: the grenade follow camera mode players start with. key = E (use) while your grenade is in the air follows it, lineup = automatic for throws from a lineup spot, always = every throw, off. Players change their own with .follownade. Default: key", "key");
        public FakeConVar<bool> practiceXrayDefault = new("matchzy_practice_xray_default", "Practice: turn xray (players and bots seen through walls) on when practice starts. .xray still turns it off and on. Default: true", true);

        public FakeConVar<float> practiceBotRespawnDelay = new("matchzy_practice_bot_respawn_delay", "Practice: seconds before a killed practice bot is back on its spot (0.1 to 60). Default: 0.1", 0.1f);
        public FakeConVar<string> practiceDamageChat = new("matchzy_practice_damage_chat", "Practice: the chat line for a hit on a bot, until a player chooses with .damageinfo. detailed = damage, health, hitgroup, armor damage, distance; simple = damage and health; off = no line. Default: detailed", "detailed");
        public FakeConVar<bool> practiceSprayDefault = new("matchzy_practice_spray_default", "Practice: .spray (a summary line after each spray on a bot) is on for every player when practice starts. Players toggle it with .spray / .recoil. Default: false", false);

        public FakeConVar<bool> practicePreviewDefault = new("matchzy_practice_grenade_preview_default", "Practice: turn the grenade preview camera (picture-in-picture view of where a grenade lands) on for every player when practice starts or they join. Each player can still toggle it with .cam / .preview / .pip. Default: false", false);
        public FakeConVar<bool> spawnMarkersEnabledDefault = new("matchzy_spawn_markers_enabled_default", "Show the .showspawns markers automatically when practice mode starts. Default: true", true);


        // Coach viewing-spot source. 1 = use a spawns/coach/<map>.json spot when one exists (hand-tuned
        // override via .savecoachspawn), otherwise compute it. 2 = always compute the spot behind the
        // team (ignore the JSON files). Default: 1.
        public FakeConVar<bool> coachEnabled = new("matchzy_coach_enabled", "Whether players can become a coach with .coach / css_coach. Players already coaching stay coaches until .uncoach or the match resets. Default: true", true);

        public FakeConVar<bool> specCoachNoXray = new("matchzy_spectator_coach_no_xray", "Spectator coach (matchzy_coaching_mode 3): turn off the game's own spectator x-ray on the coach's screen (it would outline the enemy too; teammates get outlines from matchzy_spectator_coach_team_xray). Sends game_mode 0 to the coach's client only (its HUD then treats the match as casual); the server and the players keep the real game mode. Default: true", true);
        public FakeConVar<bool> specCoachTeamXray = new("matchzy_spectator_coach_team_xray", "Spectator coach (matchzy_coaching_mode 3): outline the coached team's living players through walls on the coach's screen, like a dead teammate sees them. Built from glowing model copies that only the coaches of that side receive; enemies never get one. Default: true", true);
        public FakeConVar<bool> specCoachHideEnemies = new("matchzy_spectator_coach_hide_enemies", "Spectator coach (matchzy_coaching_mode 3): enemies the coached team has not spotted, and that the watched teammate cannot see, are not sent to the coach's client (no model, outline or radar dot). Needed because the CS2 client still gives a spectator coach enemy x-ray and a full radar. BETA, opt-in: with it on, servers ended with FATAL ERROR: WriteEnterPVS: GetEntServerClass failed around round starts in testing. Default: false", false);
        public FakeConVar<bool> coachCommUnrestricted = new("matchzy_coach_comm_unrestricted", "Spectator coach (matchzy_coaching_mode 3): the coach's voice and team chat reach the coached team at any time, not only in warmup, timeouts and halftime (CS:GO's sv_coach_comm_unrestricted; patches the engine gate, enemies still never hear the coach). Default: false", false);
        public FakeConVar<bool> specCoachPawnTeam = new("matchzy_spectator_coach_pawn_team", "Spectator coach (matchzy_coaching_mode 3): give the coach's observer pawn the coached team, so mp_forcecamera 1 keeps the camera on that team in first person. Default: true", true);
        public FakeConVar<int> coachingMode = new("matchzy_coaching_mode", "Coach spot source: 1 = spawns/coach JSON override then computed, 2 = always computed (ignore JSON), 3 = BETA spectator coach (no body: coach watches from the Spectator team, locked to their team in first person, unspotted enemies hidden, teammates outlined). Default: 1", 1);

        public FakeConVar<bool> warmupInstantRespawn = new("matchzy_warmup_instant_respawn", "Instant-respawn warmup: the dead respawn at once at their team spawn with 2 seconds of spawn protection, no bomb, no friendly fire, buying all warmup and full money on every respawn. Set after warmup.cfg, so it works with older warmup.cfg copies. false = warmup.cfg decides. Default: false", false);
        public FakeConVar<bool> warmupEnabled = new("matchzy_warmup_enabled", "Whether warmup mode is enabled. If false, warmup.cfg will not be loaded. Default: true", true);

        public FakeConVar<bool> techPauseEnabled = new("matchzy_enable_tech_pause", "Whether .tech command is enabled or not. Default: true", true);

        public FakeConVar<int> techPauseDuration = new("matchzy_tech_pause_duration", "Tech pause duration in seconds. Default value: 300", 300);

        public FakeConVar<int> maxTechPausesAllowed = new("matchzy_max_tech_pauses_allowed", " Max tech pauses allowed. Default value: 2", 2);

        public FakeConVar<bool> autoPauseEnabled = new("matchzy_autopause_enabled", "Whether to automatically pause when a team has fewer than minimum players. Replaces sv_matchpause_auto_5v5. Default: true", true);

        public FakeConVar<int> autoPauseMinPlayers = new("matchzy_autopause_minplayers", "Minimum players required per team before auto-pause triggers. Default: 5", 5);

        public FakeConVar<bool> coachListedOnly = new("matchzy_coach_listed_only", "In a match loaded from a match config, only the SteamIDs in a team's \"coaches\" list may coach that team; teams without a list have no coach. Default: false", false);

        public FakeConVar<bool> hideFailedConnectMessages = new("matchzy_hide_failed_connect_messages", "Hide the chat line when a player leaves before they were fully connected (\"failed to connect\", a timed out or cancelled join). Leave messages of players who were in the game are still shown. Default: false", false);
        public FakeConVar<bool> loadedMatchHideModeHints = new("matchzy_loaded_match_hide_mode_hints", "In a match loaded from a match config, show only the ready-up hint when a player joins, not the mode hints (.scrim / .prac / .knife) and the admin help line. Default: true", true);

        public FakeConVar<int> overtimePausesPerTeam = new("matchzy_overtime_pauses_per_team", "How many times each team may use .pause in each overtime period. 0 = no limit. Admin pauses are not counted. Default: 1", 1);

        public FakeConVar<int> forfeitReadyTimeout = new("matchzy_forfeit_ready_timeout", "Seconds after the ready phase of a loaded match begins before a team that is not ready forfeits the series (neither ready: the series ends in a tie). 0 = off. Get5 name: get5_time_to_start. Default: 0", 0);
        public FakeConVar<int> forfeitJoinGraceSeconds = new("matchzy_forfeit_join_grace_seconds", "When the ready time of a loaded match runs out while a registered player of the team that is not ready has joined in the last this many seconds, the forfeit waits for them up to this long. Once per player per ready phase. 0 = off. Default: 60", 60);

        public FakeConVar<int> forfeitVetoReadyTimeout = new("matchzy_forfeit_veto_ready_timeout", "Like matchzy_forfeit_ready_timeout, for the ready-up before the map veto. -1 = same as matchzy_forfeit_ready_timeout, 0 = no limit. Get5 name: get5_time_to_start_veto. Default: -1", -1);

        public FakeConVar<int> forceReadyMaxMissing = new("matchzy_forceready_max_missing", "Loaded matches: how many players a team may be short of players_per_team and still use .forceready (1 = at most one short, 4 in a 5v5). min_players_to_ready in the match config can only make it stricter. -1 = only min_players_to_ready decides (Get5). Default: 1", 1);
        public FakeConVar<int> readyMaxMissing = new("matchzy_ready_max_missing", "Loaded matches: how many players a team may be short of players_per_team and still ready up, whichever way (.ready with a smaller roster, min_players_to_ready in the match config, join mode, matchzy_ready_per_team, .forceready). 1 = at least 4 in a 5v5, 0 = full teams only. Admins can still css_forcestart. -1 = off: the roster and the match config decide. Default: -1", -1);
        public FakeConVar<bool> adminCallEnabled = new("matchzy_admin_call_enabled", "Admin tickets: .admin [message] writes to the match's ticket (every player in the match sees it), .report [message] to a private one (only the admins). Each message is an admin_called event to the remote log URL; a panel answers with matchzy_admin_reply and closes with matchzy_admin_close. Off: the commands do nothing (they may belong to another plugin). Default: false", false);
        public FakeConVar<int> allChatMuteVotesNeeded = new("matchzy_allchat_mute_votes", "Players on a team who must write .mute / !mute (alias .nochat) to turn off all chat: the teams can then no longer write to each other until the map changes. Team chat, admins and chat commands are not affected; admins turn it on or off with .allchat. While CS2-SimpleAdmin is loaded, !mute is its admin command and players vote with .nochat. Capped at the number of players on the teams. 0 = off. Default: 0", 0);
        public FakeConVar<int> adminCallCooldown = new("matchzy_admin_call_cooldown", "Seconds a player has to wait between two .admin / .report messages (spam filter). Default: 5", 5);
        public FakeConVar<int> adminTicketTimeout = new("matchzy_admin_ticket_timeout", "Minutes without a message after which an admin ticket counts as closed, so the next .admin / .report opens a new one. Tickets of a loaded match also close when the match ends. 0 = only matchzy_admin_close and the match end close them. Default: 30", 30);
        public FakeConVar<int> demoKeepDays = new("matchzy_demo_keep_days", "Deletes .dem files in matchzy_demo_path older than this many days, at plugin load and at series end. The demo being recorded and demos still uploading are never deleted. Only the demo folder is cleaned, not other folders (a tv_autorecord demo outside it stays). 0 = keep everything. Default: 0", 0);
        public FakeConVar<int> backupKeepDays = new("matchzy_backup_keep_days", "Deletes MatchZy's round backups (csgo/MatchZyDataBackup/matchzy_*_round*.json and the engine's csgo/matchzy_*_round*.txt) older than this many days, at plugin load and at series end. The running match's backups are never deleted. 0 = keep everything. Default: 0", 0);
        public FakeConVar<int> readyMode = new("matchzy_ready_mode", "How teams get ready in a loaded match. 0 = players type .ready. 1 = join mode: a team is ready once min_players_to_ready of its players are on its side, and the match starts matchzy_join_start_delay seconds later. Default: 0", 0);

        public FakeConVar<int> joinStartDelay = new("matchzy_join_start_delay", "matchzy_ready_mode 1: seconds between everyone having joined and the match starting. Default: 10", 10);

        public FakeConVar<int> pauseHud = new("matchzy_pause_hud", "On-screen box during a pause (.tech, .pause, .tac): who called it, time left, who can unpause, tech pauses / tactical timeouts left and which teams typed .unpause. 0 = off, 1 = small center text, 2 = center box. Default: 2", 2);

        public FakeConVar<int> techPauseMode = new("matchzy_tech_pause_mode", "0 = a technical pause ends on its own after matchzy_tech_pause_duration seconds. 1 = Get5 rules: after matchzy_tech_pause_duration seconds in freeze time either team can unpause (0 = both teams always have to), the pausing team can cancel the pause before it takes effect, and matchzy_max_tech_pauses_allowed 0 means unlimited. get5_max_tech_pauses / get5_tech_pause_time switch to 1. Default: 0", 0);

        public FakeConVar<int> forfeitLeaveTimeout = new("matchzy_forfeit_leave_timeout", "Seconds a team may have no players left during a live map of a loaded match before it forfeits the series. 0 = off. Default: 0", 0);

        public FakeConVar<int> vetoStepTimeout = new("matchzy_veto_step_timeout", "Seconds a veto captain has for each ban, pick or side choice before it is made at random (side: CT). 0 = no limit. Default: 0", 0);

        public FakeConVar<int> autoResumeDelay = new("matchzy_autopause_resume_delay", "Delay in seconds before auto-resuming when teams are balanced. Default: 3", 3);

        public FakeConVar<bool> autoRecover = new("matchzy_auto_recover", "Whether a match interrupted by a crash, restart or plugin reload is recovered on its own: 10 seconds after the server is ready with no match loaded, the newest round backup of that match is restored (or its match config loaded again). Default: true", true);

        public FakeConVar<int> autoRecoverMaxAge = new("matchzy_auto_recover_max_age", "Minutes since an interrupted match was last active (loaded or a round backed up) after which it is no longer recovered on its own. Default: 180", 180);

        public FakeConVar<string> rawBackupRestoreMode = new("matchzy_raw_backup_restore", "What Valve's mp_backup_restore_load_file does: redirect = go through MatchZy's restore when a MatchZy backup with the same name exists, block = refuse it, allow = run it as is (score only, no rosters or team names). Default: redirect", "redirect");

        public FakeConVar<bool> roundWatchdog = new("matchzy_round_watchdog", "Whether a live round that never ends (one side all dead, or the timer at 0:00 with no bomb planted) is fixed by MatchZy: after 3 seconds it clears mp_ignore_round_win_conditions and a stuck m_bGameRestart, after 8 seconds it ends the round. Default: true", true);

        public FakeConVar<bool> restoreAutoUnpause = new("matchzy_restore_auto_unpause", "Whether the match unpauses by itself after a round restore (!restore). When disabled, both teams (or an admin) must unpause. Requires matchzy_pause_after_restore. Default: false", false);

        public FakeConVar<bool> restoreScoreboardStats = new("matchzy_restore_scoreboard_stats", "Whether a round restore also rolls back the scoreboard (round history and player kills/deaths/assists/damage) to the restored round. Default: true", true);

        public FakeConVar<int> restoreUnpauseDelay = new("matchzy_restore_unpause_delay", "Countdown in seconds before the automatic unpause after a round restore. Only used when matchzy_restore_auto_unpause is enabled. Default: 5", 5);

        // Default MUST be "" so the auto "team_<playername>" naming in HandleMatchStart runs.
        // Non-empty default ("CT"/"T") always won the custom-name branch → demos/hostname
        // showed "CT" & "T" instead of team_<playername>.
        public FakeConVar<string> teamNameCt = new("matchzy_ct_name", "Set teamname for CT. Set to \"\" to disable/use default.", "");

        public FakeConVar<string> teamNameT = new("matchzy_t_name", "Set teamname for Terrorist. Set to \"\" to disable/use default.", "");

        // When false, scrim mode leaves scoreboard team names alone: no team_<playername> auto-naming,
        // no matchzy_ct_name/matchzy_t_name, mp_teamname_1/2 kept empty (vanilla names). Match mode
        // (Get5/JSON setups) is unaffected - explicit team1/team2 names from the config still apply.
        public FakeConVar<bool> autoTeamNamesEnabled = new("matchzy_auto_team_names_enabled", "Whether MatchZy sets scoreboard team names in scrim mode (team_<player> or matchzy_ct_name/matchzy_t_name). false = keep vanilla names. Match/JSON team names are unaffected. Default: true", true);

        public FakeConVar<bool> enableDamageReport = new("matchzy_enable_damage_report", "Whether to show damage report after each round or not. Default: true", true);

        // One convar picks the ready-status display mode:
        //   0 = classic center text (old style; warmup left untouched)
        //   1 = HTML READY-UP panel, warmup suppressed: own WARMUP badge, no native 'Warmup' pill,
        //       but a frozen 1:00 round timer top-center (hiding warmup forces the client to draw the
        //       round timer; no netvar can blank it)
        public FakeConVar<int> readyHintStyle = new("matchzy_ready_hint_style", "Ready-status display mode. 0 = classic center text. 1 = HTML READY-UP panel (progress bar, per-player status) with the native warmup suppressed: own WARMUP badge, no native 'Warmup' pill, frozen 1:00 top timer. 2 = no center text, upstream MatchZy's chat reminder listing the players who are not ready (every matchzy_chat_messages_timer_delay seconds), native warmup suppressed the same way as 1 (no 'Warmup' pill). Default: 1", 1, ConVarFlags.FCVAR_NONE, new CounterStrikeSharp.API.Modules.Cvars.Validators.RangeValidator<int>(0, 2));

        public FakeConVar<int> readyPerTeam = new("matchzy_ready_per_team", "Per-team ready-up. 0 = off (pug: matchzy_minimum_ready_required players in total, loaded match: every player on both teams). N = a team is ready once N of its players have typed .ready, and the match starts when CT and T are both ready. In a loaded match the team's registered players (its roster, at most players_per_team) must also all be on the side, unless the team uses .forceready. Works with and without a loaded match. Default: 0", 0, ConVarFlags.FCVAR_NONE, new CounterStrikeSharp.API.Modules.Cvars.Validators.RangeValidator<int>(0, 10));

        public FakeConVar<bool> readyUseKey = new("matchzy_ready_use_key", "Whether the use key (E) readies a player up during the ready phase, on top of .ready. E only readies, it never un-readies. The ready hints then say 'press E'. Default: true", false);

        public FakeConVar<bool> readyShortStartLoaded = new("matchzy_ready_short_start_loaded", "Loaded matches with listed players: the matchzy_ready_short_start_delay countdown also starts the match when a team has fewer players on the server than its roster and everyone on T and CT is ready (4v5, 4v4, 3v4, 3v5). The short team has at least half of players_per_team (rounded up) and more than half of the other side, so 2v3 and 3v5 start and 2v4 does not; matchzy_ready_max_missing and min_players_to_ready make that stricter. Does not depend on .forceready (matchzy_allow_force_ready, matchzy_forceready_max_missing). When the ready time runs out, such a team counts as ready. false = the match waits for the missing players. Default: true", true);

        public FakeConVar<int> readyShortStartDelay = new("matchzy_ready_short_start_delay", "When everyone on T and CT is ready but there are fewer players than the match waits for, it starts by itself after this many seconds. Pug: fewer than matchzy_minimum_ready_required (3v3, 4v4, 4v5). Match without listed players and without players_per_team (.matchsetup, \"players\": \"any\"): uneven sides (4v5). .unready or a player joining a side stops the countdown. The short side must have more than half of the players of the larger side (3v5 starts, 2v5 and 1v2 do not). 0 = off. Default: 20", 20, ConVarFlags.FCVAR_NONE, new CounterStrikeSharp.API.Modules.Cvars.Validators.RangeValidator<int>(0, 300));

        public FakeConVar<bool> readyTestBots = new("matchzy_ready_test_bots", "Testing only: bots on T and CT count as players who are ready, so one person can fill the sides with bot_add_ct / bot_add_t and try the ready rules and the short start countdown alone. Leave off on a server that plays matches. Default: false", false);

        public FakeConVar<bool> readyHintBlinkEnabled = new("matchzy_ready_hint_blink", "Blink the 'YOU ARE NOT READY' line on the HTML READY-UP panel to grab attention. ONLY applies when matchzy_ready_hint_style is 1 (the HTML panel); no effect in classic style (0). Default: false", false);

        public FakeConVar<bool> readyClanTagEnabled = new("matchzy_ready_clantag_enabled", "Whether to show [READY] / [UNREADY] clan tags on the scoreboard during the ready phase. Default: true", true);

        public FakeConVar<bool> teamClanTagEnabled = new("matchzy_team_clantag_enabled", "Whether to show each team's tag from the match config (team1.tag / team2.tag) as the players' clan tag while the match is live. Off leaves live clan tags empty. Default: false", false);


        // Label facing: yaw (degrees) ADDED to the lineup's throw direction. CPointWorldText has no
        // reliable billboard, so the label sits at a fixed angle - tune this until the text reads
        // correctly on your server (try 0 / 90 / 180 / 270; re-run .shownades after each change).

        // World scale of the label (world units per pixel). Bigger = larger/more readable from a
        // distance (but huge up close). Re-run .shownades after changing. Default: 0.2

        public FakeConVar<bool> readyEnabled = new("matchzy_ready_enabled", "Whether players can ready up (.ready, .r, .unready, .forceready, ping, join ready mode). false = only an admin starts the match with .start / .forcestart, and every phase that waits for a ready-up (veto, map start) waits for the admin. The ready time limit (matchzy_forfeit_ready_timeout) does not run. Default: true", true);
        public FakeConVar<bool> readyUpByPing = new("matchzy_ready_up_by_ping", "Whether pinging (middle-mouse / scroll button) toggles your ready status during warmup. Set false if players ready up by accident when pinging. Default: true", true);

        public FakeConVar<bool> everyoneIsAdmin = new("matchzy_everyone_is_admin", "If set to true, all the players will have admin privilege. Default: false", false);

        public FakeConVar<bool> allowPauseCommand = new("matchzy_allow_pause", "Enable or disable .pause command", true);

        public FakeConVar<bool> allowUnpauseCommand = new("matchzy_allow_unpause", "Enable or disable .unpause command", true);

        public FakeConVar<string> hostnameFormat = new("matchzy_hostname_format", "The server hostname to use. Set to \"\" to disable/use existing. Example: MatchZy | {TEAM1} vs {TEAM2}. Default: \"\"", "");

        public FakeConVar<bool> stopCommandNoDamage = new("matchzy_stop_command_no_damage", "Whether the stop command becomes unavailable if a player damages a player from the opposing team.", false);

        public FakeConVar<bool> pracUseOpensBuyMenu = new("matchzy_prac_use_opens_buymenu", "Whether E (+use) opens the buy menu in practice mode. Off keeps E free for the practice markers; B still opens the buy menu everywhere. Default: false", false);

        // Registered as a real FakeConVar (not a ConsoleCommand) so a value set from a cfg
        // (e.g. `matchzy_autostart_mode 2` in a mapchange/exec script) is stored on the ConVar
        // and read live at AutoStart time. A ConsoleCommand handler could not be resolved by
        // ConVar.Find and lost the cfg value to a load-time snapshot race. 0=none, 1=match, 2=practice.
        public FakeConVar<int> autoStartModeCvar = new("matchzy_autostart_mode", "Which mode the plugin loads on startup: 0 for neither, 1 for match mode, 2 for practice mode. Default: 1", 1);

        public FakeConVar<string> matchStartMessage = new("matchzy_match_start_message", "Message to show when the match starts. Use $$$ to break message into multiple lines. Set to \"\" to disable.", "");

        public FakeConVar<bool> matchEndAutoChangelevel = new("matchzy_match_end_auto_changelevel", "Whether to automatically change map after match end. Disable this for G5API/tournament matches. Default: true", true);

        public FakeConVar<bool> asayConsoleEnabled = new("matchzy_asay_console_enabled", "Whether MatchZy responds to the css_asay console command (!asay, all-chat). Disable if another plugin such as CS2-SimpleAdmin owns css_asay, to avoid duplicate chat output. The .asay chat command stays available regardless. Default: true", true);

        public FakeConVar<bool> mapConsoleCommandEnabled = new("matchzy_map_console_command_enabled", "Whether MatchZy registers the css_map console command (!map). MatchZy also auto-yields it: if a dedicated map plugin (CS2-SimpleAdmin / CS2MapChange) is installed alongside, css_map is NOT registered even when this is true, avoiding a ConCommand conflict that can block players from connecting. Set false to never register it. The .map chat command stays available regardless. Default: true", true);

        public FakeConVar<bool> commandSuggestions = new("matchzy_command_suggestions", "Whether a mistyped chat command gets a 'did you mean' reply naming the closest MatchZy command (.redy -> .ready). Only near misses are answered. Default: true", true);

        public FakeConVar<bool> dotTriggerDedupe = new("matchzy_dot_trigger_dedupe", "Only has an effect when \".\" is listed in PublicChatTrigger/SilentChatTrigger in CounterStrikeSharp's configs/core.json. CSS then already runs css_<command> for a dot message before the chat event fires, so MatchZy skips its own chat dispatch for commands it registers as console commands - otherwise every such command runs twice and prints twice. Set to false to restore the old double-dispatch behaviour. Default: true", true);

        /// <summary>
        /// Parses a boolean setting given as a console command argument. Accepts true/false and 1/0
        /// (case-insensitive, optional quotes). Anything else keeps the current value. bool.TryParse
        /// alone rejects "1", so "matchzy_x 1" could never switch a false setting on.
        /// </summary>
        private static bool ParseCvarBool(string? args, bool current)
        {
            string value = (args ?? "").Trim().Trim('"').Trim();
            if (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase))
                return true;
            if (value == "0" || value.Equals("false", StringComparison.OrdinalIgnoreCase))
                return false;
            return current;
        }

        [ConsoleCommand("matchzy_whitelist_enabled_default", "Whether Whitelist is enabled by default or not. Default value: false")]
        public void MatchZyWLConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            isWhitelistRequired = ParseCvarBool(args, isWhitelistRequired);
        }

        [ConsoleCommand("matchzy_knife_enabled_default", "Whether knife round is enabled by default or not. Default value: true")]
        public void MatchZyKnifeConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            knifeEnabledDefault = ParseCvarBool(args, knifeEnabledDefault);
            // In a loaded match the knife round is decided by map_sides (SetMapSides), also when
            // this setting arrives through the match config's "cvars" block.
            if (!isMatchSetup)
                isKnifeRequired = knifeEnabledDefault;
        }

        // matchzy_knife_enabled_default. ResetMatch used to force isKnifeRequired = true, so the
        // setting was lost after the first match reset.
        public bool knifeEnabledDefault = true;

        [ConsoleCommand("matchzy_playout_enabled_default", "Whether knife round is enabled by default or not. Default value: true")]
        public void MatchZyPlayoutConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            isPlayOutEnabled = ParseCvarBool(args, isPlayOutEnabled);
        }

        [ConsoleCommand("matchzy_save_nades_as_global_enabled", "Whether nades should be saved globally instead of being privated to players by default or not. Default value: false")]
        public void MatchZySaveNadesAsGlobalConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            isSaveNadesAsGlobalEnabled = ParseCvarBool(args, isSaveNadesAsGlobalEnabled);
        }

        [ConsoleCommand("matchzy_kick_when_no_match_loaded", "Whether to kick all clients and prevent anyone from joining the server if no match is loaded. Default value: false")]
        public void MatchZyMatchModeOnlyConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            matchModeOnly = ParseCvarBool(args, matchModeOnly);
        }

        [ConsoleCommand("matchzy_reset_cvars_on_series_end", "Whether parameters from the cvars section of a match configuration and the hostname set by matchzy_hostname_format are restored to their original values when a series ends or the match is stopped. Default value: true")]
        public void MatchZyResetCvarsOnSeriesEndConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            resetCvarsOnSeriesEnd = ParseCvarBool(args, resetCvarsOnSeriesEnd);
        }

        [ConsoleCommand("matchzy_minimum_ready_required", "Minimum ready players required to start the match. Default: 2")]
        public void MatchZyMinimumReadyRequired(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            // Since there is already a console command for this purpose, we will use the same.
            OnReadyRequiredCommand(player, command);
        }

        [ConsoleCommand("matchzy_demo_path", "Path of folder in which demos will be saved. If defined, it must not start with a slash and must end with a slash. Set to empty string to use the csgo root.")]
        public void MatchZyDemoPath(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            if (command.ArgCount == 2)
            {
                string path = command.ArgByIndex(1);
                if (path == "")
                {
                    demoPath = "";
                }
                else if (path[0] != '/' && path[0] != '.' && path[^1] == '/' && !path.Contains("//"))
                {
                    demoPath = path;
                }
            }
        }

        [ConsoleCommand("matchzy_demo_name_format", "Format of demo filname")]
        public void MatchZyDemoNameFormat(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            if (command.ArgCount == 2)
            {
                string format = command.ArgByIndex(1).Trim();

                if (!string.IsNullOrEmpty(format))
                {
                    demoNameFormat = format;
                }
            }
        }

        [ConsoleCommand("matchzy_nade_pose_flicker_free", "Experimental: after a .last/.back/.ln nade restore, reselect the grenade same-frame (no knife flash) instead of the 1-frame knife bounce. May leave the throw pose stuck on some builds. Default: false")]
        public void MatchZyNadePoseFlickerFree(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            if (command.ArgCount == 2)
            {
                string v = command.ArgByIndex(1).Trim();
                nadePoseFlickerFree = v == "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase);
            }
        }

        [ConsoleCommand("get5_demo_upload_url", "If defined, recorded demos will be uploaded to this URL once the map ends.")]
        [ConsoleCommand("matchzy_demo_upload_url", "If defined, recorded demos will be uploaded to this URL once the map ends.")]
        public void MatchZyDemoUploadURL(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string url = command.ArgByIndex(1);
            if (url.Trim() == "")
            {
                // An explicit empty value (matchzy_demo_upload_url "") turns uploads off; before, it
                // was ignored and demos kept going to the old (maybe expired presigned) URL.
                if (command.ArgCount >= 2)
                    demoUploadURL = "";
                return;
            }
            if (!IsValidUrl(url))
            {
                Log($"[MatchZyDemoUploadURL] Invalid URL: {RedactUrl(url)}. Please provide a valid URL for uploading the demo!");
                return;
            }

            demoUploadURL = url;
        }

        [ConsoleCommand("get5_demo_upload_s3", "If true, demo upload uses HTTP PUT to matchzy_demo_upload_url (e.g. S3 presigned URL) with raw .dem body. Default value: false")]
        [ConsoleCommand("matchzy_demo_upload_s3", "If true, demo upload uses HTTP PUT to matchzy_demo_upload_url (e.g. S3 presigned URL) with raw .dem body. Default value: false")]
        public void MatchZyDemoUploadS3(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null) return;
            // Accept 1/0 as well as true/false. bool.TryParse rejects "1", and the upstream
            // fallback ANDed against the current value, so on a false-default field
            // "matchzy_demo_upload_s3 1" could never switch it on.
            string value = command.ArgByIndex(1).Trim();
            if (value == "") return;

            isDemoUploadS3Enabled = value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        [ConsoleCommand("matchzy_stop_command_available", "Whether .stop command is enabled or not (to restore the current round). Default value: true")]
        public void MatchZyStopCommandEnabled(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            isStopCommandAvailable = ParseCvarBool(args, isStopCommandAvailable);
        }

        [ConsoleCommand("matchzy_use_pause_command_for_tactical_pause", "Whether to use !pause/.pause command for tactical pause or normal pause (unpauses only when both teams use unpause command, for admin force-unpauses the game). Default value: false")]
        public void MatchZyPauseForTacticalCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            isPauseCommandForTactical = ParseCvarBool(args, isPauseCommandForTactical);
        }

        [ConsoleCommand("matchzy_pause_after_restore", "Whether to pause the match after a round is restored using matchzy. Default value: true")]
        public void MatchZyPauseAfterStopEnabled(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            pauseAfterRoundRestore = ParseCvarBool(args, pauseAfterRoundRestore);
        }

        [ConsoleCommand("matchzy_allow_pause", "Enable or disable .pause command")]
        public void MatchZyAllowPauseConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            allowPauseCommand.Value = ParseCvarBool(command.ArgString, allowPauseCommand.Value);
        }

        [ConsoleCommand("matchzy_allow_unpause", "Enable or disable .unpause command")]
        public void MatchZyAllowUnpauseConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            allowUnpauseCommand.Value = ParseCvarBool(command.ArgString, allowUnpauseCommand.Value);
        }

        [ConsoleCommand("prefix")]
        [ConsoleCommand("matchzy_chat_prefix", "Chat prefix of MatchZy messages. Default: {Green}[MatchZy]{Default}")]
        public void MatchZyChatPrefix(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            string args = command.ArgString.Trim();

            if (string.IsNullOrEmpty(args))
            {
                // Same as the config.cfg default (it used to fall back to a red prefix).
                chatPrefix = $"{ChatColors.Green}[MatchZy]{ChatColors.Default}";
                return;
            }

            args = GetColorTreatedString(args);

            chatPrefix = args;
        }

        [ConsoleCommand("matchzy_admin_chat_prefix", "Chat prefix to show whenever an admin sends message using .asay <message>. Default value: [{Red}ADMIN{Default}]")]
        public void MatchZyAdminChatPrefix(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            string args = command.ArgString.Trim();

            if (string.IsNullOrEmpty(args))
            {
                adminChatPrefix = $"[{ChatColors.Red}ADMIN{ChatColors.Default}]";
                return;
            }

            args = GetColorTreatedString(args);

            adminChatPrefix = args;
        }

        [ConsoleCommand("matchzy_chat_messages_timer_delay", "Number of seconds of delay before sending reminder messages from MatchZy (like unready message, paused message, etc). Default: 21")]
        public void MatchZyChatMessagesTimerDelay(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            if (command.ArgCount >= 2)
            {
                string commandArg = command.ArgByIndex(1);
                if (!string.IsNullOrWhiteSpace(commandArg))
                {
                    if (int.TryParse(commandArg, out int chatTimerDelayValue) && chatTimerDelayValue >= 0)
                    {
                        chatTimerDelay = chatTimerDelayValue;
                    }
                    else
                    {
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cvars.invalidvalue"));
                    }
                }
            }
            else if (command.ArgCount == 1)
            {
                ReplyToUserCommand(player, $"matchzy_chat_messages_timer_delay = {chatTimerDelay}");
            }
        }

        [ConsoleCommand("matchzy_ct_name", "Set teamname for CT. Set to \"\" to disable/use default.")]
        public void MatchZyCTNameConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            if (command.ArgCount >= 2)
            {
                string teamName = command.ArgString.Trim();
                if (teamName.StartsWith("\"") && teamName.EndsWith("\""))
                {
                    teamName = teamName.Substring(1, teamName.Length - 2);
                }
                teamNameCt.Value = teamName;
            }
            else if (command.ArgCount == 1)
            {
                ReplyToUserCommand(player, $"matchzy_ct_name = \"{teamNameCt.Value}\"");
            }
        }

        [ConsoleCommand("matchzy_t_name", "Set teamname for Terrorist. Set to \"\" to disable/use default.")]
        public void MatchZyTNameConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;

            if (command.ArgCount >= 2)
            {
                string teamName = command.ArgString.Trim();
                if (teamName.StartsWith("\"") && teamName.EndsWith("\""))
                {
                    teamName = teamName.Substring(1, teamName.Length - 2);
                }
                teamNameT.Value = teamName;
            }
            else if (command.ArgCount == 1)
            {
                ReplyToUserCommand(player, $"matchzy_t_name = \"{teamNameT.Value}\"");
            }
        }

        [ConsoleCommand("matchzy_allow_force_ready", "Whether force ready using !forceready is enabled or not (Currently works in Match Setup only). Default value: True")]
        [ConsoleCommand("get5_allow_force_ready", "Whether force ready using !forceready is enabled or not (Currently works in Match Setup only). Default value: True")]
        public void MatchZyAllowForceReadyConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            allowForceReady = ParseCvarBool(args, allowForceReady);
        }

        [ConsoleCommand("matchzy_max_saved_last_grenades", "Maximum number of grenade history that may be saved per-map, per-client. Set to 0 to disable. Default value: 512")]
        public void MatchZyMaxSavedLastGrenadesConvar(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string args = command.ArgString;

            if (int.TryParse(args, out int maxLastGrenadesSavedLimitValue))
            {
                maxLastGrenadesSavedLimit = maxLastGrenadesSavedLimitValue;
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"matchzy_max_saved_last_grenades <number>"));
            }
        }

        [ConsoleCommand("get5_remote_backup_url", "A URL to send backup files to over HTTP. Leave empty to disable.")]
        [ConsoleCommand("matchzy_remote_backup_url", "A URL to send backup files to over HTTP. Leave empty to disable.")]
        [CommandHelper(minArgs: 1, usage: "<remote_backup_upload_url>")]
        public void MatchZyBackupUploadURL(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string url = command.ArgByIndex(1);
            if (url.Trim() == "")
            {
                // An explicit empty value turns remote backups off (see matchzy_demo_upload_url).
                if (command.ArgCount >= 2)
                    backupUploadURL = "";
                return;
            }
            if (!IsValidUrl(url))
            {
                return;
            }

            backupUploadURL = url;
        }

        [ConsoleCommand("get5_remote_backup_header_key", "If defined, a custom HTTP header with this name is added to the backup HTTP request.")]
        [ConsoleCommand("matchzy_remote_backup_header_key", "If defined, a custom HTTP header with this name is added to the backup HTTP request.")]
        [CommandHelper(minArgs: 1, usage: "<remote_backup_header_key>")]
        public void BackupUploadHeaderKeyCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string header = command.ArgByIndex(1).Trim();

            if (header != "")
                backupUploadHeaderKey = header;
        }

        [ConsoleCommand("get5_remote_backup_header_value", "If defined, the value of the custom header added to the backup HTTP request.")]
        [ConsoleCommand("matchzy_remote_backup_header_value", "If defined, the value of the custom header added to the backup HTTP request.")]
        [CommandHelper(minArgs: 1, usage: "<remote_backup_header_value>")]
        public void BackupUploadHeaderValueCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            string headerValue = command.ArgByIndex(1).Trim();

            if (headerValue != "")
                backupUploadHeaderValue = headerValue;
        }
    }
}
