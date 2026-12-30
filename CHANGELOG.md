# Changelog

Based on [MatchZy](https://github.com/shobhit-pathak/MatchZy) by Shobhit Pathak, adapted for CS2 game-server hosting: remote log HTTP API, G5API compatibility, auto changelevel, advanced stats (HLTV 2.0 rating / KAST / clutch / opening duels), a coach system, a pause overhaul, and in-game admin and match-setup menus.

# 1.0.36

#### December 30, 2026

- Less work per server tick and per event. The 18 per-tick listeners are one OnTick and one OnServerPostEntityThink listener. The advanced stats handlers for `player_hurt`, `player_blind`, `grenade_thrown`, `bomb_planted` and `bomb_defused` return before reading the event outside a live match, and the damage report handler does the same in plain warmup. With mode-3 coaches and `matchzy_spec_coach_hide_enemies` off, the transmit filter no longer builds the player list every tick. No coach set is built on `player_spawn` in a match without coaches.
- Practice: handlers that ran in the same tick share one player list instead of one each. `.botshoot` looks for smoke grenades once a second instead of ten times (a smoke thrown less than a second before it blooms can be seen through for up to a second). `.showrec` checks its beams once per tick instead of once per player. Aiming at a landing mark runs one pick per pass instead of two. On a CounterStrikeSharp build without `CCSPlayerAnimationState`, `.botshoot` no longer throws once per bot per tick.
- `.find`: the end of a search (the full-length check of every hit and the rating of the results) and the aim correction for the eye height on a lineup run a few milliseconds per tick, like the search itself. They used to run in one tick: 200 to 300 simulated throws, a freeze of the whole server at the end of every search. Results appear a moment later than before.
- Lineups: the marks of `.shownades`, `.nextnade` / `.prevnade` and `.mynades` no longer read and parse `savednades.json` and `grenadelibrary.json` on every use; a parsed copy is kept until the file changes (also by hand or by a panel).
- Remote log: a live event (damage, kill, grenade) that waited more than 10 seconds in the send queue is dropped, so a receiver that answers slowly no longer holds `round_end` and `map_result` back behind hundreds of old live events. The server log says how many were dropped.
- Coaches: the dropped-bomb check (twice a second) walks the entity list once per pass instead of up to six times. With mode-3 coaches and `matchzy_spec_coach_hide_enemies` on, the C4 is tracked when it spawns instead of looked up ten times a second, and the coached side is read from the players twice a second instead of ten times.
- The seven `+use` / button listeners are one. MySQL: the per-round player stats are written in one transaction, as on SQLite.
- The restore menu keeps the label of each backup file (score, round, time) until the file changes, instead of reading and parsing up to 15 backup files every time it is opened.
- Commands that gave no answer now say why: a bare `.restore` prints the usage line, `.rr <seconds>` outside a dryrun says no dryrun is running, `.tech` says when the match is not live or tech pauses are off (`matchzy_max_tech_pauses_allowed 0`), `.pause` / `.tech` / `.unpause` from a spectator (a mode-3 coach too) say that only players on a team can, and `.savenade` / `.delnade` / `.importnade` say so when `savednades.json` cannot be read.
- Fixed: a player who disconnected with `.showrec` on left the path's beams on the map, hidden from everyone, until practice ended.
- An event handler that throws on every event logs the first throw and then every 100th, not a stack trace per event.
- CounterStrikeSharp's `admin_overrides.json` now applies to MatchZy commands. An enabled entry replaces the flags the command asks for (`check_type` `any` or `all`), and an entry with empty `flags` lets every player use the command, for example `css_map` for `.map`. MatchZy checks permissions itself, so entries for its commands had no effect before. Players in MatchZy's `admins.json` and `@css/root` keep access. Without an entry nothing changes.
- Fixed: a map name with capitals in a match config, backup or `get5_loadmatch` map list (`De_Ancient`) passed validation, which ignores case, and was sent to `changelevel` as written. The engine cannot load it that way and the server shut down (`NETWORK_DISCONNECT_CREATE_SERVER_FAILED`). The map file's own spelling is used now. `.map` was not affected.

# 1.0.35

#### December 22, 2026

- New `matchzy_demo_status` (chat `.demostatus`) for admins: whether MatchZy is recording right now, the demo file, its size on disk, how long it has been recording, seconds since the file was last written and `tv_delay`. When it is not recording it also says if CSTV is off or the CSTV bot is not on the server. For servers where the output of `tv_status` cannot be read.
- MatchZy no longer sets `tv_record_immediate`. It used to send `tv_record_immediate 1` at every recording start; the value is now whatever the server sets. To keep demos written to disk while the match runs, put `tv_record_immediate 1` in your own server cfg (for example the cfg that holds your CSTV settings).
- The server log says `[Demo] RECORDING: <file>` when a recording is confirmed on disk and `[Demo] STOPPED: <file> (<size>, <length>)` when it ends. These replace `Recording confirmed on disk`, `[StopDemo] tv_stoprecord` and `[StopDemoRecording] tv_stoprecord`.
- When the demo watchdog restarts a stalled recording, the chat says so, and the new recording gets its own "CSTV is recording this match" or "could not be started" line. A restart used to be visible in the server log only.

# 1.0.34

#### December 16, 2026

- New `.status` (also `.mstatus`, `.matchstatus`, console `matchzy_status`) for admins: the phase (warmup, veto, knife round, side selection, live, practice), match id and map number, the score, who paused, which players are missing or have not typed `.ready`, the knife / play all rounds / whitelist / all chat settings, whether a demo is recording and events are sent, the last round backup, and how many setup problems `.doctor` found.
- New `matchzy_doctor` (chat `.doctor`) for admins: checks the launch option `-allow_round_backup_files`, CSTV (`tv_enable`, `-nohltv`), the config files, the map list, `matchzy_everyone_is_admin`, CS2MenuManager, every signature in `gamedata/matchzy.json` against the running CS2 build, the events URL and the database connection, and prints one line per check (`[ OK ]`, `[WARN]`, `[FAIL]`). The server log gets one line after start when a check fails.
- `.ma`: new **Players** entry. Pick a player and move them to CT, T or Spectator, swap them with a player on the other side, make or remove them as coach, or kick them (with a confirmation). Moves and swaps work before the match starts and in practice; in a match with listed players the match config decides the sides.
- `.ma`: new **Settings** entry with the current value of each setting: knife round, play all rounds, whitelist, friendly fire, all chat, auto pause, tech pause, `.stop`, coaching, the knife side vote panel and the short-handed start. Selecting one flips it. Nothing is written to `config.cfg`.
- `.ma`: new **Match Status** entry (the `.status` lines in chat). The knife toggle moved from Match Control to Settings.
- With WeaponPaints installed, `!knife` / `/knife` (`css_knife`) from a player no longer toggles the knife round. Both plugins register `css_knife`, so an admin who opened the WeaponPaints knife menu also turned the knife round off. MatchZy now leaves that command to WeaponPaints when `plugins/WeaponPaints/WeaponPaints.dll` exists and tells the admin once to use `.kr`. The help lines, the join line for admins, `.mhelp` and the `config.cfg` comments now name `.kr` instead of `.knife`, so what admins read cannot be mistaken for the WeaponPaints command. `.knife` (with a dot), `.rk`, `.kr`, `.kniferound`, `css_roundknife` and `css_knife` from the server console work as before. Without WeaponPaints nothing changes.
- The `.ma` and `.matchsetup` menus are shown in each player's language (all 12 languages); they were English only.
- `.ma`: new **Ready-up** entry: mark everyone ready, add 1 or 5 minutes of ready time, set the number of players needed to ready. A player in **Players** can be marked ready or not ready.
- `.ma`: new **Change Map** entry with the maps of `matchzymaps.cfg`.
- `.ma` -> Match Control: Restart Match, Force End Match and Stop Match ask Yes / No first. During the side selection it has "Knife winners: stay / switch", and during a veto a **Veto** entry that takes the pending ban, pick or side step for the team whose turn it is, or skips the veto.
- `.ma` -> Settings: new "Save as server default" writes the settings that have a convar to `config.cfg`.
- `.matchsetup`: the first step lists the last 3 setups started from the wizard ("Again: BO3 competitive: ..."); picking one goes straight to the confirm step. They are kept in `matchsetup_recent.json` in the MatchZy cfg folder.
- New `matchzy_side_decision <stay|switch|ct|t>` (chat `.sidedecision`) for admins and panels: decides the side choice after the knife round for the winning team.
- New convar `matchzy_side_selection_timeout` (default `60`): seconds the knife round winners have to pick a side. It was fixed at 60.
- New convar `matchzy_ready_stall_admin_hint` (default `180`): in a loaded match whose ready-up has waited that many seconds, the admins on the server get a chat line with who is missing or not ready, repeated at the same interval. `0` turns it off.
- Practice: new convar `matchzy_practice_xray_default` (default `true`): `false` leaves xray off when practice starts.
- Practice: new convar `matchzy_practice_bot_respawn_delay` (default `0.1`): seconds before a killed practice bot is back (0.1 to 60).
- `.ma`: new **Quick start** entry at the top: start a match, start a scrim, start practice or open the setup wizard, each followed by a chat line that says what happens next.
- `.ma` on a server without CS2MenuManager lists the chat commands behind the menu's sections and where to get the plugin. It used to answer with one line saying the plugin is missing.
- `.help` ends with a line for admins (`.ma`, `.status`, `.mhelp`) and, before a match, a link to the new "Your first match" guide.
- Six refusals say what to do next: not an admin (where the SteamID64 goes), a mode or map change, sleep mode and `.readycheck` while a match is running, `.r` outside the ready-up, and "No match is loaded".
- Practice: `.damageinfo [detailed|simple|off]` chooses what the chat line for a hit on a bot says. `detailed` adds the hitgroup, the armor damage and the distance (`... [head, -12 armor, 14.2 m]`), `simple` is the line as it was, `off` hides it. Without a word it steps to the next one. The default is `detailed` (`matchzy_practice_damage_chat`), so the line is longer than before.
- Practice: `.spray` / `.recoil` prints one line after each spray on a bot: hits out of shots, damage, where the hits landed and the time to kill (`ak47: 12/30 hits (40%) | 412 dmg | HS 2, chest 7 | kill in 840 ms`). Per player, off until turned on; `matchzy_practice_spray_default 1` turns it on for everyone. A shotgun's pellets count as one hit each, so its percentage says little.
- `matchzy_addplayer` for a player who is already on the server moves them to their side at once (from the spectators any time; from the other side only before the match is live) and says so in its reply. They used to stay where they were until they reconnected, and could not ready up.
- `get5_status` reports a match started without a config (`.match`, `.scrim`) from its knife round on (`knife`, `live`, ...) with its match id. It reported `none`, so a panel saw a server in the middle of a pug as free. The ready-up of such a match is still `none`.
- Fixed a round restore that was forced in warmup (the restore command typed a second time) staying queued: the match was kept across the next map change and the next map's start restored the old round again.
- Fixed a round restore of a wingman, rush or 1v1 match on a server running another game mode: the map is loaded again in the match's game mode before the round is restored.
- Fixed a server restart between two maps of a series: the automatic recovery restored the last round of the map that was already finished, or loaded the match config again and started the series at 0-0. When a series moves on, the saved match now carries the maps as decided (also after a veto), their sides and the series score, so the recovery continues with the next map. Needs the teams listed in the match config itself (not `fromfile`).
- Fixed the veto's delayed change to the first map still running after the match was ended or replaced within those 10 seconds: the server changed to the dropped match's map.
- Fixed rush (`rush_001`) playing real rounds during the ready-up with `matchzy_ready_hint_style` `1` or `2`: those styles turn the engine's warmup off and hold the round open with `mp_ignore_round_win_conditions`, but in rush the engine sets the round time for the arena at every round start and ends the round anyway. Rounds ended every few seconds, the score counted up and the arena changed, also on an empty server. Rush now keeps the engine's warmup during the ready-up; the game's own "Warmup" label can show next to the READY-UP panel there.
- Fixed round 1 of a rush match starting with the players in one arena and the objective (the tower) in another. Rush now goes live with a single restart (`mp_warmup_end` from warmup, `mp_restartgame 1` otherwise) instead of both in the same frame, which started two rounds within a second.

# 1.0.33

#### December 15, 2026

- Practice: the grenade follow camera no longer starts by itself. New default mode `key`: press E (use) while your last grenade is in the air (or a smoke / decoy still lies there) and the camera follows it; E, jump or a click brings you back (one look per grenade). It works for throws by hand and for `.throw` / `.rethrow`. What you aim at keeps E: a lineup mark, a landing icon or a spawn marker. `.follownade` now cycles E key / lineup spots (automatic, as before) / every throw / off. New convar `matchzy_practice_follownade_default` (`key`, `lineup`, `always`, `off`; default `key`) sets the mode players start with.
- New convar `matchzy_knife_side_vote` (default `false`): after the knife round the winning team picks its side in the game's own vote panel ("Swap the teams?", shown in each player's language): F1 = switch sides, F2 = stay. The majority of the team decides as soon as the other answer cannot win, a tie stays, and after 30 seconds the votes cast decide. `.stay` / `.switch` / `.ct` / `.t` keep working and end the vote. With no vote cast the panel closes and the chat commands and the side selection time limit decide as before.
- Knife round won by a side with no human player on it (bots only, or everyone left): the side choice is "stay" after 5 seconds and the match goes live. Before, nobody could type `.stay` / `.switch` and the match waited the full 60 seconds.
- Fixed `.sleep` / `css_sleep` from practice mode leaving the practice settings on: players kept their grenades, infinite ammo and `sv_cheats`, and practice bots stayed frozen. Sleep mode now ends practice mode first, as `.exitprac` and a match load do.
- Fixed the ready and coach scoreboard tags showing double brackets (`[[READY]]`, `[[UNREADY]]`, `[[Team COACH]]`). The game puts a clan tag in brackets itself, so the tags are now sent without their own.
- Changed: the spawn smoke timer is off by default. After a spawn teleport a smoke no longer prints "Smoke thrown ... after your first move" and "Smoke popped ... (flight ...)" in chat. `.smoketimer` turns it on for you, as before; it stays on until you leave or practice ends.
- Removed the `.shownades` chat notice "The lineup trainer's figures and targets load with the next map change" shown when the plugin was loaded in the middle of a map. The simple markers are still used until the map changes.
- Changed: the lineup marks (`.shownades`, and the marks that come on after `.savenade`) no longer show a floating grenade where each lineup lands, and no longer draw a square on the floor under each throw spot. A throw spot is marked by its glowing grenade only. Both are back with the new convars `matchzy_practice_landing_marks true` and `matchzy_practice_lineup_floor_squares true` (default `false`). With the landing marks off, no landing is simulated when the marks are drawn, and a loaded lineup no longer shows a square where it lands (the flight path stays).
- Changed: a loaded lineup no longer draws the orange line of its calculated flight path. New convar `matchzy_practice_lineup_flight_path true` brings it back (default `false`). With it and the landing marks off, loading a lineup simulates no flight. A `.find` result still shows its path.
- Changed: a throw of a loaded lineup no longer prints its verdict in chat ("on target", "missed", how far off) or shows the score over the landing spot. New convar `matchzy_practice_throw_verdict true` brings both back (default `false`). `.train` shows its own verdict as before.
- New convar `matchzy_practice_lineups_visible_to_all` (default `true`): in practice every player can browse and load the lineups other players saved on the map, from `.nades` -> "Other players" (one entry per player, then their lineups) or with `.loadnade <name>` when the player has no lineup of that name. Only the owner can rename, change or delete a lineup, and the `.shownades` marks stay the player's own and the shared ones. A saved lineup now stores the name of the player who saved it; older lineups show the SteamID until that player is on the server. Set it to `false` for the old behavior (private lineups are seen by their owner only).
- New practice command `.copynade <name>`: copies a lineup another player saved on the map into your own lineups, so it gets a mark with `.shownades` and can be renamed or changed without touching the original. A name you already use gets a number. Loading another player's lineup says whose it is and names the command.
- New practice commands to move a bot that is already there: `.movebot` brings your nearest bot to where you stand, `.swapbot` changes places with it, and `.botaim` adds a bot on the floor you are aiming at, facing you (aimed at a wall: the floor in front of it; under a low ceiling the bot is ducked). A bot moved onto a ducked player's spot is ducked too. The bot keeps its new spot when it respawns. `.botaim` needs the trace API of the CounterStrikeSharp fork.
- New practice command `.repeat <seconds> <command>`: runs one of your throw commands again and again (`.throw`, `.throwsmoke`, `.throwflash`, `.throwindex 2 3`, `.grt` and their other names), for example `.repeat 5 .throw` to have your last grenade thrown every five seconds. 2 to 600 seconds, one repeat per player; `.stoprepeat` ends it, and so do leaving practice mode, a map change and a disconnect.
- New practice command `.forward`: after `.back`, steps one grenade newer in your throw history.
- New practice command `.countdown [seconds]`: a clock in the middle of the screen that runs down from the round time (`mp_roundtime_defuse`), or from the given seconds, and starts with your first step. For timing an execute against the round clock. `.countdown` again cancels it.
- Fixed `.showspawns` showing "T spawn 3" / "CT spawn 3" while looking at a wall with a spawn behind it. A spawn box now needs a clear line of sight to be aimed at; E through a wall no longer teleports either.
- Performance: hiding a big `.shownades` library removes its entities 40 per frame instead of all in one frame (the marks still vanish from the screen at once), and the per-round player stats are written to SQLite in one transaction instead of one commit per player.
- Performance: `.shownades` with a big library no longer builds everything in one frame. Throw spots are drawn 8 per frame, the landing marks after them, and a lineup's landing point is simulated once per map instead of at every save, delete and redraw. Players who do not view the marks cost one validity check per marker per tick instead of one per marker per player.
- Performance (spectator coach): the glow props are resolved once per tick instead of once per client, the camera lock checks the watched teammate's slot first instead of walking every slot each frame, and the search for the C4 ten times a second only runs with `matchzy_spectator_coach_hide_enemies` on.
- Performance: the code of the first live round (first hit, first kill, demo start, the round end with its stats and damage report) is compiled in the background when the plugin loads instead of on the game thread in the middle of that round. Ordinary chat lines skip the dot-command parsing, and several practice bots dying in the same frame share one entity scan.
- Fixed the `.showspawns` boxes and the `.shownades` markers being gone after `.rs` / `.rr` in practice: the round restart removed them while they still counted as shown. They are drawn again when the new round starts.
- `.strat` removes its bots when the last role has reached the end of its path. Before, they stood at their end positions until `.strat stop`. A bot whose path is shorter still waits for the others.
- Practice with `.shownades` markers up: the server no longer works out on every tick, for every player, which markers match the grenade in hand. That is kept until the markers change, which removes a steady stream of small allocations (frame hitches with 100+ lineups shown).
- Matches with a coach: two small per-tick allocations are gone (the bot takeover guard and the stuck bomb check).
- Practice: a killed bot no longer leaves its guns and grenades on the floor. Players still drop theirs as the server is set up (`mp_death_drop_gun`).
- Fixed `.botgun` leaving the bot with empty hands and the new gun on its back: the gun was handed over while the old one still took the slot, so it fell to the floor and was picked up again. The bot now gets the gun once the slot is free and holds it.
- Practice: the "No valid positions in history for BacktrackPlayer" lag compensation reports no longer fill the server console when you shoot a bot that was just placed or respawned. The earlier attempt looked for the wrong engine logging channel and only logged "LagCompensation logging channel not found".
- The `.showspawns` boxes are drawn the moment practice starts (`matchzy_spawn_markers_enabled_default`), not 2 seconds later.
- `.showspawns` draws CT spawns in a deeper blue (T spawns stay orange).
- Fixed `.showspawns` and `.showbotspawn` boxes and numbers hanging in the air where the map has its spawn points above a sloped floor (T spawn on de_dust2). The floor is now found by dropping a player-sized box from the spawn point, the same way a spawning player lands. `.spawn`, `.bestspawn`, `.worstspawn` and E on a spawn box put the player on that floor instead of in the air above it.
- `.rec` / `.replay` and `.strat` bots get the first recorded pistol and primary when the replay starts, and a recorded gun replaces the one the bot holds in that slot. Before, the gun was handed over at the moment of the switch, and with the slot taken it landed on the floor while the bot kept its own gun.
- `round_end` event has a new field `bomb_site`: `"a"` or `"b"`, empty when no bomb was planted in the round.
- New `matchzy_friendly_flash_min_duration_seconds` (default `0`): the shortest blind time for a flashed teammate to count in `friendlies_flashed`. `0` counts every team flash, as before.
- Fixed `matchzy_stats_players` and the stats CSV missing the stats of the round a player left in: a kill made in the last round of a map by a player who left before the round ended was in the events and the demo, but not in the database. A player's stats are now also written when they leave during a live map.

# 1.0.32

#### December 9, 2026

- `matchzy_ready_short_start_loaded` is now `true` by default. In a loaded match with listed players, a team that has fewer players on the server than its roster (4 of 5, in a 4v5 or a 4v4) starts by itself: once everyone on T and CT has typed `.ready`, the chat counts down `matchzy_ready_short_start_delay` seconds and the match starts as it stands. Nobody has to type `.forceready`. An existing `config.cfg` keeps the value it has: a server that ran 1.0.31 has `matchzy_ready_short_start_loaded false` in it and has to change the line.
- The short start countdown of a loaded match no longer needs `matchzy_allow_force_ready true`. A server can turn `.forceready` off for players and still have a 4v5 start by itself.
- When the ready time of a loaded match runs out (`matchzy_forfeit_ready_timeout`), a team that is on the server, ready and only short of players the countdown allows counts as ready. Such a team lost the series, or got a tie, when the other team was the one that was not ready.
- The short start countdown has its own limit and no longer follows `matchzy_forceready_max_missing`: the short team has at least half of `players_per_team` (rounded up) and more than half of the other side (in a pug or a match without listed players only the second). A 5v5 can start 4v5, 4v4, 3v4, 3v3 and 3v5, not 2v5; rosters of 3 and 4 can start 2v3, not 2v4; a 2v2 never starts 1v2. Before, a team could be at most one player short and a 1v2 started. A tournament that wants at most one player short sets `matchzy_ready_max_missing 1`, or `min_players_to_ready` in the match config. `.forceready` itself is unchanged.
- The load message for two rosters of different size now reads "This match is 3v4: Alpha 3, Bravo 4" instead of "The teams need a different number of players". It read like an error; such a match is fine.

# 1.0.31

#### December 9, 2026

- The mode cfgs (`warmup.cfg`, `knife.cfg`, `live.cfg`, `prac.cfg`, `dryrun.cfg` and the others) now follow changed defaults after an update, like `config.cfg` already gets new settings. When a version changes a default, the line in your file is changed too, but only when it still has the old default: a value you changed stays, and so does a setting you removed or commented out. Settings that are new in a version are added at the bottom under `// --- Added by MatchZy update ---`. Your file as it was is kept as `<name>.cfg.bak` and every change is written to the server console. The old defaults come from the `defaults/` folder, so the first update that can change anything is the one after this version. New setting `matchzy_cfg_auto_update` (default `true`) turns it off. `_override` files are never touched.
- New console command `matchzy_addcoach <steam64> <team1|team2> "<name>"` (alias `get5_addcoach`): lists a coach on a team of the loaded match, like `coaches` in the match config. A coach who is already on the server becomes the team's coach at once, others when they connect. Until now a panel could only add the SteamID with `matchzy_addplayer` and ask the coach to type `.coach`, which is refused when the team has a `coaches` list or `matchzy_coach_listed_only` is on. Not during halftime, and not for a SteamID that is listed as a player. `matchzy_removeplayer` also removes a SteamID from the coach lists.
- New setting `matchzy_practice_grenade_preview_default` (default `false`). With `true`, the grenade preview camera (the small picture-in-picture view of where a grenade lands) is on for every player when practice starts and when they join. Each player can still turn it off and on with `.cam`, `.preview` or `.pip`. Setting `sv_grenade_trajectory_prac_pipreview` in `prac.cfg` does not do this: MatchZy sends each player their own value, because servers that kept an older `prac.cfg` still have it on `true` there.
- Practice: a player who joined after another one left could get the leaver's `.last` / `.back` throws, saved positions (`.loadpos`) and `.timer`. That state is kept per user id, which the server hands out again, and it was not cleared when a player disconnected.
- A match config with a `maplist` that is not a list made `matchzy_validate_match` (and loading the match) fail with an error in the server log and no reply. It now answers that `maplist` is wrong.
- Practice: the lineup files (`savednades.json`, `grenadelibrary.json`) are written to a temporary file that then replaces the old one. A server that crashed or was killed while a lineup was being saved could leave the file empty, and every saved lineup was lost.
- Events: with more than 10000 events waiting for a receiver that does not answer, only the result events (`series_start`, `going_live`, `map_result`, `series_end`, `demo_upload_ended`, `server_shutdown`) are still queued. Match events had no limit, so a receiver that was down for hours made the queue grow for as long.
- Removed the debug command `matchzy_debug_usermessages`.
- Stability and performance pass: the practice spawn handler, the grenade finder's throw tracking and menu opening no longer let an error escape into the server frame, the ready phase no longer respawns a player who is still loading in, the damage report data is cleared every round with `matchzy_enable_damage_report false`, `.throwsync` stops after 30 simulated flights, and the practice buy zone fix, the spectator coach camera and the grenade finder do less work per tick.
- Events: the player stats of `round_end` and `map_result` now also carry `adr`, `hs_percent`, `kast_percent`, `rating`, the clutch attempts (`1v1_attempts` to `1v5_attempts`, next to the wins in `1v1` to `1v5`), `traded_deaths`, `rounds_survived`, `shots_fired`, `shots_on_target`, `accuracy`, `he_damage`, `fire_damage`, `enemy_blind_time`, `grenades_thrown` (per grenade type) and the engine's `equipment_value`, `money_saved`, `cash_earned`, `kill_reward` and `live_time`. A website or Discord bot had to wait for the stats JSON file for rating and ADR and could not work out a clutch or accuracy percentage at all. The existing fields are unchanged.
- Events: new `round_stats`, sent right after `round_end`, with what each player did in that round (`kills`, `headshots`, `assists`, `damage`, `survived`, `traded`, `trade_kills`, `opening_kill`, `opening_death`, `kast`), the round's clutch and each side's buy type.
- Events: new `clutch_started` and `clutch_ended` (`player`, `opponents`, `won`) when one player is left against 1 to 5 opponents.
- Events: new `bomb_begin_plant` and `bomb_begin_defuse` (`site`, `has_kit`, `bomb_time_remaining`) and `round_mvp`.
- Events: `freezetime_end` now carries each player's `equipment_value`, each side's total (`ct_equipment_value`, `t_equipment_value`) and buy type (`ct_buy_type`, `t_buy_type`: `pistol`, `eco`, `force` or `full`).
- Practice: saving a lineup (`.savenade`, `.save`) now also says how to delete it: `.delnade <name>`, or **Delete a lineup** in `.nades`. Nothing on screen told a player the delete command.
- Practice: `.nades` has a **Delete a lineup** entry: it lists your own lineups on the map and deletes the one you pick after a yes/no. Lineups in the shared library are not listed (`.libremove`).
- Practice: `.delsmoke`, `.deletesmoke`, `.dellineup`, `.deletelineup` and `.delnades` do the same as `.delnade`.
- New `matchzy_ready_short_start_loaded` (default `false`): with `true`, 4v5 and 4v4 in a loaded match with listed players (a match config from a panel) start by themselves. When a team has fewer players on the server than its roster and everyone on T and CT has typed `.ready`, the chat counts down `matchzy_ready_short_start_delay` seconds (default 20) and the match starts as it stands. Without it the short team has to know and type `.forceready`, or an admin has to force the start; the countdown only covered pugs and matches without listed players. The same limits as `.forceready` apply (at most `matchzy_forceready_max_missing` players short, default 1), `.unready` or a joining player stops the countdown, and it does not run while a registered player is still loading in.
- Fixed the two teams' map scores being swapped in `map_result`, the map's database row and `get5_status` when a map ended on a round that swaps sides. Also fixed them being swapped for a moment after a round restore during the halftime.
- `get5_status` now reports `round_time` while the match is live, as in Get5: the milliseconds since the freeze time of the current round ended (0 during the freeze time), the same value the events send. It was always `null`, so a panel that polls `get5_status` could not show how far into the round the match is. Outside a live match it stays `null`.
- A mistyped chat command gets a reply naming the closest command: `.redy` answers "Did you mean .ready?". Only near misses of one command are answered (4 letters or more, one or two letters off), so other plugins' dot commands and normal chat get no reply. `matchzy_command_suggestions false` turns it off (default `true`).
- Practice: the argument forms of the lineup, bot position, saved position, spawn, `.back`, `.delay` and `.throwindex` chat commands (`.delnade x`, `.ln x`, `.spawn 3`, ...) now answer "Practice mode is not active!" outside practice mode. They did nothing and said nothing. That reply also names `.prac` now.
- Practice: "not found" replies for lineups, bot positions, strategies and the shared library now name the command that lists the names (`.listnades`, `.listbp`, `.liststrat`, `.liblist`).
- Practice: fixed `.stratslot`, `.strat`, the `.strats` menu and leaving practice mode doing nothing on upstream CounterStrikeSharp (the server console showed `ArgumentOutOfRangeException` in `GetPlayerFromSteamId`). A strategy with no owner yet, or one loaded from disk, was looked up with SteamID 0, which upstream rejects.
- Practice: grenades thrown while recording a slot with `.stratslot` are now part of the slot, so the bot throws them in `.strat`. They were left out (only `.rec` and `.stratrec` kept them). Slots recorded before this have no grenades: record them again.
- New `matchzy_loadbackup_url <url> [header name] [header value]` (also `get5_loadbackup_url`, server console and RCON only): downloads a round backup and restores it like `matchzy_loadbackup`. For a panel that keeps the uploaded backups (`matchzy_remote_backup_url`) and restores one on a server that no longer has the file, such as a restarted container or a match moved to another server. G5API sends this command; it was answered with "Unknown command". The reply comes before the download is done, so check `get5_status` or the `backup_loaded` event for the result.
- `get5_status`: each team now has `players`, the humans on its side with `steamid`, `name`, `ready` and `coach`, so a panel can show who has not typed `.ready`. New `matchzy_version` with the MatchZy release; `plugin_version` stays `0.15.0`.
- `matchzy_listbackups` from the server console or RCON prints one plain row per backup again, starting with the file name (`<file> <timestamp> <team1> <team2> <map> <score1> <score2>`). The numbered row has no file name, so G5API found no backups and its round restore answered "Backup not found on the game server". In chat the numbered list is unchanged.
- `css_endmatch team1` and `css_endmatch team2` now end the series with that team as the winner, like `get5_endmatch <team>` (G5API sends this for a forfeit). The team was ignored: the match was cancelled without a winner and without `map_result` and `series_end`. Without a team `css_endmatch` still cancels.
- Events: `map_picked` for the last map left in the pool (the decider) now has `team` `none`. It was sent as `team1`, so a panel showed the decider as team 1's pick.
- Veto: fixed the wrong player being made a team's veto captain in a loaded match. The captain was the first player of the team to have connected, so a panel that lists the captain first in `players` (G5API and G5V do) showed one captain and the server announced another. It is now the first player in the order of the team's `players` list who is on the server. A team in the match config can also name its captain with `"captain": "<steamid64>"`, which wins over the list order. Without a roster (`.matchsetup`) nothing changes.
- New `matchzy_remote_backup_content_type` (default `application/json`): the Content-Type of the round backups sent to `matchzy_remote_backup_url`. Set `application/octet-stream` for G5API, which stores only uploads of that type and answered every backup with 412. The body is the same JSON either way, and a match config may set it in `cvars`.
- Events (`get5` format): a cancelled match (`css_endmatch`, `.endmatch`, `get5_endmatch` without a team, a forfeit with no winner) now sends `series_end` with `winner.team` `none` and the series score before `match_cancelled`, as Get5 does. A Get5 panel closes the match and frees the server on `series_end` only, so a match stopped on the server stayed open in G5API. A receiver that handles both events gets both. The `legacy` format is unchanged.
- Events: the players in `round_end` and `map_result` have `is_bot` (`true` for bots counted through `matchzy_stats_include_bots` or a bot team, whose `steamid` is made up).
- `get5_status`: new `last_match_load` (`ok`, `error`, `seconds_ago`) with the outcome of the latest match load. `matchzy_loadmatch_url` answers before the download is done, so a panel could only guess why its match did not load: the field names the reason (HTTP status, invalid JSON, a map pool smaller than `num_maps`, ...). Each player in `players` also has `userid`, and each team has `missing_players`: the listed players who are not on its side.
- New `matchzy_kick <steam64> [reason]` (server console and RCON only): kicks a player by SteamID64, so a panel need not read the user id out of `status`.
- `get5_status` has a `veto` object while a veto is pending or running (`gamestate` `pre_veto` / `veto`): `active`, the step it waits for (`team`, `action` = `ban` / `pick` / `side`, `side_map`), `seconds_left` (with `matchzy_veto_step_timeout`), `order`, `maps_left`, `maps_picked`, `map_sides` and both captains (`team1_captain`, `team2_captain` with `steamid` and `name`). A panel can show the veto live without rebuilding it from events.
- New event `veto_started`, sent when the veto countdown is over and the first step is asked: `team1_captain`, `team2_captain`, `order`, `maps_left`, `maps_picked`. Sent again when a veto resumes after a captain left.
- `map_vetoed`, `map_picked` and `side_picked` carry `source` (`captain`, `timeout`, `rcon` or `decider`) and, for a step a captain took, `captain` (`steamid`, `name`).
- New `matchzy_veto <team1|team2> <ban|pick|side> <map|ct|t>` (alias `get5_veto`, server console and RCON only): takes the pending veto step for a team, with the same chat lines and events as the captain's `.ban` / `.pick` / `.ct` / `.t`. Answers with one JSON line, `{"ok":true,"error":""}` or `{"ok":false,"error":"the veto is waiting for team2 ban"}`. The captains can still use the chat commands; the veto itself starts as before, when both teams are ready.
- Match config: a team's `series_score` (Get5) is read. A panel that loads a series again in the middle (server crash, moved to another server) continues with the next map of the list at that score, instead of starting at 0-0 on map 1. Only for a fixed map list (`skip_veto`, or as many maps as `num_maps`): with a veto the maps already played are not known, the score is ignored with a line in the log, and a round backup (`matchzy_loadbackup`) is the way to continue. A score that leaves no map to play is ignored too.
- Match config: `match_title` is now shown in the spectator HUD (`mp_teammatchstat_txt`, with `{MAPNUMBER}` and `{MAXMAPS}` filled in) and cleared when the match ends.
- Round backup uploads (`matchzy_remote_backup_url`) are retried up to three times on a network error, a timeout or HTTP 5xx/408/429. One failed upload left a hole in the panel's backup list.
- Practice: fixed `.shownades` not showing a player's own lineups when another player had turned the marks on first. The marks are one set for the server and were built from the lineups of the first player who asked, so a second player saw that player's lineups and not their own, also right after `.savenade`; and one player's save or delete took the other viewers' own marks away. The set now holds the lineups of every player who has the marks on (plus the shared ones), and is rebuilt when a player turns them on or off. Players with the marks on therefore see each other's lineups.
- Practice: new `.sharenades` (Config admins): moves every player's private lineups on the current map to the shared group that all players see, `.sharenades all` for every map. For a server where lineups were saved per player (`matchzy_save_nades_as_global_enabled false`, the default) and are wanted by the whole team, also those of players who no longer play there. A shared lineup of the same name at another spot is kept; the moved one gets `<name>_2`. To save new lineups as shared from the start, set `matchzy_save_nades_as_global_enabled true` or type `.globalnades`.

# 1.0.30

#### November 25, 2026

- Practice: with `matchzy_save_nades_as_global_enabled true`, a lineup saved with `.save` / `.savenade` shows up in `.shownades` (marks, landing spots, `.nextnade`, `.train`). The marks only read the player's own lineups, while a save with the convar on goes to the group everyone shares, so the lineup was in `.listnades` but never drawn.
- Practice: `.save` without a name numbers the lineup across all players and the shared library (`smoke1`, `smoke2`, ...), not per player. Two players both got `smoke1`. The Grenade Finder's `find1`, `find2`, ... names are numbered the same way.
- Practice: `.libadd <name>` no longer replaces a library lineup of the same name that stands at another spot or aim: the new one is added as `<name>_2` (the reply says the name it got). Adding the same spot and aim again still updates the lineup. `.libadd` also finds a lineup saved with `matchzy_save_nades_as_global_enabled true`.

# 1.0.29

#### November 25, 2026

- Stats events (`round_end`, `map_result`) and the `_stats.json` file have three new player stats: `weapon_kills`, the enemies killed per weapon (`{"ak47": 9, "awp": 7, "knife": 1}`, only weapons with a kill, every knife model as `knife`, fire as `inferno`), `weapon_type_kills`, the same kills summed per type (`pistol`, `smg`, `rifle`, `sniper`, `shotgun`, `machinegun`, `grenade`, `knife`, `other`, all always present), and `awp_kills`, the AWP count on its own. Team kills do not count, and bots report none like the other extra stats.
- `get5_status` no longer swaps the two teams' `current_map_score`, `side`, `connected_clients` and `ready` during halftime. MatchZy switches its side data at the end of the half's last round, the game moves the teams and their scores only when the next half starts, so for the length of the halftime each team was read from the other side. The same read gave swapped map scores to `get5_endmatch` / `.forceend` used during halftime.
- A kill in the second between "LIVE" and the restart that starts round 1 no longer counts. Players are still alive from the warmup or the knife round's side selection there, and the restart wipes the scoreboard: such a kill was sent as a `player_death` event and counted in the advanced stats (rating, opening kills, `weapon_kills`), but was missing from `kills` in `matchzy_stats_players`, which then was 1 lower than the events.
- A player who joins during halftime (reconnect, team menu) is put on the side their team is still on and changes sides with it. The team menu only allowed the next half's side, which was still full of the other team, so with `players_per_team` set the join was refused as "team full".
- `.coach t` / `.coach ct` during halftime registers the coach for the team that is on that side now, not for the team that plays it in the next half.
- A player who reconnects during the knife round or its side selection is moved to their team's side, as in the ready phase. The game puts a returning player back on the side they left from, which can be the other team's.
- `get5_status` and `get5_web_available` report `post_game` from the end of a series until the match is reset. On a server where the game restarts the map in place after a match (workshop maps), they said `live` for the seconds between that restart and the reset.
- A match that starts on the map the previous match was played to its end on reloads that map first (when it is loaded, or after its veto), as Get5 does. Where the game restarted the map in place after a match, the next match could start without a CSTV client (no demo) and with returning players on the side they left from.

# 1.0.28

#### November 23, 2026

- Practice: Inspect (F) no longer starts the grenade follow camera while your grenade is in the air; F stays free for cycling lineup marks. `.follownade` (lineup spots / every throw / off) is unchanged.

# 1.0.27

#### November 22, 2026

- A match config can set `matchzy_kick_when_no_match_loaded` and `matchzy_whitelist_enabled_default` again. 1.0.26 refused both from a match config's `cvars` block, so a panel that turns the kick on per match no longer kept people who are not in the match off the server: they stayed as spectators. A server that has `matchzy_kick_when_no_match_loaded true` in its own config.cfg was not affected.

# 1.0.26

#### November 22, 2026

- Ready phase (`matchzy_ready_hint_style` 1 and 2): a death no longer ends the round, and the dead respawn right away again. warmup.cfg runs a frame after the plugin starts it, so its `mp_ignore_round_win_conditions 0` and `mp_respawn_on_death 0` overwrote the ready phase rules whenever a warmup started while the ready phase was already on (`.warmup`, a match loaded in warmup, the end of a veto). With one player on the server every team change restarted the round a few seconds later. The plugin now checks the rules twice a second and puts them back.
- The ready time limit (`matchzy_forfeit_ready_timeout`, `get5_time_to_start`) only applies before the first map of a series. It also ran in the warmup of map 2 and 3, counted from the first second after the map change, so a break between maps forfeited a series that was being played: the panel got `series_end` and showed the match as finished while the teams readied up and played on without a match.
- Between two maps of a series nobody counts as ready while the map change is queued, so a `.forceready`, `.start` or team join during a slow change (workshop download) can no longer start the next map's match on the map that is about to unload, which then cancelled the series.
- An open MatchZy menu is no longer forgotten a moment after it opens. The ready panel, the tech pause box, `.timer` and the spawn marker hover text were meant to stay out of the way of an open menu, but the menu was dropped from that check right away, so they drew over it.
- E no longer opens the buy menu while a MatchZy menu is open (`.matchsetup`, `.matchadmin` and the others, where E selects). B still opens it. Before, picking an option in a buy zone opened the buy menu on top of the menu.
- Changing team in warmup no longer shows an error message: a change made while the warmup round was loading printed the practice text about switching from spectator although the change worked. A change between T and CT from the team menu during the ready phase now puts the player in right away; the engine left them dead until the next round reset (about 7 seconds). In practice, a change that really failed says "Could not switch team" instead of the spectator text.
- A match config that points `matchzy_remote_log_url`, `matchzy_demo_upload_url` or `matchzy_remote_backup_url` (or the `get5_` names) at another host no longer gets the header or auth value the server has in its own config.cfg. A config that sends its own header value with the URL works as before; the server's value is back when the match ends.
- Round backups uploaded to `matchzy_remote_backup_url` no longer hold the remote log header and auth values or the values of cvars whose name contains password, header_value, auth, token, secret or key. The backup file on the server is unchanged, and restoring from it works as before.
- More cvars are ignored when they come from a match config's `cvars` block: `sv_cheats`, `sv_setsteamaccount`, `sv_lan`, `ip`, `hostport`, the log file cvars (`con_logfile`, `sv_logfile`, `sv_logsdir`, `sv_log_onefile`, `log`), `sv_rcon_whitelist_address`, and the MatchZy settings that belong to the server owner (`matchzy_kick_when_no_match_loaded`, `matchzy_whitelist_enabled_default`, `matchzy_demo_keep_days`, `matchzy_backup_keep_days`, `matchzy_auto_recover`, `matchzy_auto_recover_max_age`, `matchzy_raw_backup_restore`, `matchzy_practice_debug_log`, `matchzy_ready_test_bots`, `matchzy_map_console_command_enabled`, `matchzy_asay_console_enabled`). Each one is logged and skipped; the match still loads. Passwords (`sv_password`, `tv_password`) and game settings are still accepted.
- A match config where one team has no listed players, against a bot team or a team with listed players, treats that team like `"players": "any"`. Before, nobody could be on that team: its players were left out of the match or kicked.
- Practice: saved recordings (`.saverec`, 64 per map), strategies (`.createstrat`, 32), bot positions (`.savebotpos`, 64) and bot spawn pools (`.botspawn`, 32 pools of 64 spots) have a limit, and new bot position and pool names only take letters, digits, `_` and `-` (32 characters). Saving over an existing name still works at the limit, and entries saved earlier under other names still load and can be deleted.
- Practice: a player who takes the slot of one who left no longer inherits their grenade finder type and lineup step, and a plugin reload during practice puts the team size, the bot join delay and the lag compensation console lines back.
- Practice: a `.replay` / `.strat` bot whose recording starts by dropping off a ledge is no longer pulled back to its start during the first second.
- The server log shows the SQLite version at start and warns when an older library than the one MatchZy ships got loaded (an old `runtimes/` folder left in the plugin folder). The release build stops when the zip does not hold MatchZy's own SQLite builds.
- MatchZy.dll no longer contains the build machine's folder paths.
- A `.matchsetup` (`.ma`) series keeps its teams: when everyone is ready (before the veto or the knife round), the players on CT and T become the two teams' player lists, as in a match loaded with listed players. Before, a team was "whoever is on that side now", so after map 1 of a BO3 the series score went to the wrong group, and a side picked in the veto moved the team names but not the players. A player who joins after that is not in the match until an admin adds them (`matchzy_addplayer <steamid64> <team1|team2>`). Not when one side is empty at the start.
- `.skipveto` on a BO2 / BO3 fills the map list (the current map first, then the pool in order) and the sides, so the series continues after its first map instead of stopping there.
- `.forceready` works in a `.matchsetup` match played 2v2, 3v3 or 4v4: it counted against the mode's 5 players and refused. Such a match still starts by itself when everyone is ready.
- `get5_status` answers only the server console (RCON, panels) and admins. Its reply holds the match config URL, which any player could read from their own console.
- `matchzy_ready_use_key` is off by default: E is also the key for doors, pickups and defusing, so players readied up by accident. Set it to `true` to turn it on.
- A pug with `matchzy_minimum_ready_required` above 0 needs at least one ready player on each side; two players on the same team no longer start the match for everyone.
- Practice: `.nadespeed` no longer leaves the server in slow motion when practice ends (or the plugin unloads) while a grenade is still in the air. The speed is back to normal for the next practice session too.
- The short start countdown no longer carries over into the next ready phase after `.start`, `.prac` or `.dryrun` cut it off (a "Countdown stopped" line without a countdown, or a start without one).
- Practice: a map change while in practice no longer writes the old map's team size into the new map (wingman to competitive: "Team is full" when adding bots).
- Practice: `.loadrec` / `.listrec` no longer fail on a saved recording with an empty weapon entry.
- The stats CSV escapes a player name that starts with `=`, `+`, `-` or `@`, so a spreadsheet does not read it as a formula.
- A round backup's `round` value is only used when it is a plain number.
- Responses from a match config URL or an event receiver are limited to 16 MB.
- A match made with `.matchsetup` (`.ma`) counts its players again. Both teams of such a match have an empty player list, and every player was then treated as "not in the match": the ready panel stayed at CT 0 / T 0, `.ready` never started the match, a map veto found no captains and stopped, and with `matchzy_kick_when_no_match_loaded true` every non-admin was kicked. A match without any listed player now tracks everyone on the server, like a pug; players pick T or CT themselves.
- Quieter server console at load: the outdated `sv_infinite_ammo 0` line is taken out of mode cfgs already on the server (warmup.cfg, live.cfg and the others; only that exact line), so "Convar 'sv_infinite_ammo' is cheat protected, change ignored" no longer shows at every warmup and match start. "Minimum players required to start the match has been set to" is no longer printed when config.cfg sets it at load; it still answers when an admin runs the command.
- The round-end damage report also lists bots as opponents. A player who only faced bots in a round (a bot standing in for a player who left, or a test alone on the server) used to get no report at all.
- Practice `.replay` / `.strat` bots move without the weapon hitching on every step, look where the recording looked (pitch included), switch to the recorded weapon when they own it, and fire when the recording fired. The replay used to teleport the bot each tick, which made the client snap instead of interpolating; the interpolation frame is now kept between path steps and only changed on a real jump (start, loop, drift). New recordings store buttons and weapon changes; older ones still play. `matchzy_replay_smooth false` brings back the old behaviour.
- New `matchzy_ready_use_key` (default false): the use key (E) readies a player up during the ready phase, on top of `.ready`. E only readies, it never un-readies, and it does nothing for spectators, coaches, in join ready mode or while a center menu is open. The ready panel and the classic center text say "press E or type .ready".
- A match without listed players and without `players_per_team` (`.matchsetup`, or teams with `"players": "any"`) now starts when everyone on T and CT is ready and both sides have the same number of players. The side needs as many players as the larger of the two sides has (at most the mode's team size), so a 4v4 starts once all 8 are ready. Before, each side waited for 5 players and only an admin's `.forcestart` started the match. A match config that sets `players_per_team` or lists the players is unchanged, and so is join ready mode.
- New `matchzy_ready_short_start_delay` (default 20, 0 = off): when everyone on T and CT is ready but there are fewer players than the match waits for, the chat counts down and the match starts as it stands, without an admin or `.forceready`. In a pug that is fewer than `matchzy_minimum_ready_required` players (10), so a 3v3, 4v4 or 4v5 now starts by itself; before, it sat in warmup until an admin used `.forcestart`. In a match without listed players and without `players_per_team` it is uneven sides (4v5). `.unready` or a player joining a side stops the countdown. The sides may differ by at most `matchzy_forceready_max_missing` players (default 1), so a 3v5 still waits.
- New `matchzy_ready_test_bots` (default false, testing only): bots on T and CT count as players who are ready. One person can then fill the sides with `bot_add_ct` / `bot_add_t`, type `.ready` and try the ready rules and the short start countdown alone.
- The round-end damage report uses the FACEIT layout, `To: [87 / 3 hits] From: [100 / 4 hits] - name (13 hp)`, with the dealt part in green and the taken part in red. A dead enemy shows `(killed)` when you got the kill and `(dead)` otherwise. The lines are sorted by damage dealt and are in each player's own language (they were English only).
- The ready-up start check no longer fails on a player who has no ready entry yet.
- Spectator coach (mode 3): at halftime and overtime the coach no longer briefly follows, sees and talks to the other team between the last round of the half and the side swap. MatchZy swaps its side data at round end, but the engine moves the players only at the next round start; the coach now follows the engine's sides.
- Spectator coach: unloading or reloading MatchZy puts back sv_coaching_enabled, mp_forcecamera, bot_controllable, the coach comm patch and the coach's own game settings. Left on, sv_coaching_enabled could crash the next round start once MatchZy's guard was gone.
- Spectator coach: the radar message filter looked the message up under a name the server does not register, so it was never installed (log line "CS_UM_ProcessSpottedEntityUpdate not found"). It now looks it up by the message name, so a coach is taken off the radar update again while the server-side coach state is not set.
- `matchzy_minimum_ready_required` defaults to 2 (was 10): a pug starts once two players are ready, at least one on each side. Set it to 10 to wait for a full 5v5. A config.cfg already on the server keeps its value.
- Practice: leaving practice mode turns infinite ammo off before cheats go off. It was sent after, so the server refused it and wrote "Convar 'sv_infinite_ammo' is cheat protected, change ignored" to the console. The same line is gone from the mode cfg files (warmup, live, scrim, dry run, sleep, hill), where it could only produce that message; remove `sv_infinite_ammo 0` from your own copies to silence it there.
- Spectator coach: a coach who disconnects no longer leaves the engine coach flag behind for the next player in that slot.
- Spectator coach: coaches listed under "coaches" in the match config become spectator coaches in mode 3 instead of coaches with a body.
- `matchzy_spectator_coach_hide_enemies` now defaults to false (beta, opt-in): it was linked to "WriteEnterPVS: GetEntServerClass failed" crashes around round starts.
- Spectator coach: glow outlines are created one frame after the round start instead of during it, when nobody of the coached team is alive the camera is held still instead of free, mp_forcecamera goes back to its old value when the last coach leaves, and a terrorist coach keeps the C4 until it has been handed to a teammate.
- Coach C4 hand-off no longer stays blocked after a map change, and the coach comm patch is only removed when the patched bytes are still ours.
- A match load that waits for a map change no longer blocks the server if the map never loads (failed workshop download, missing collection map). The load is dropped after 2 minutes for stock maps and 15 minutes for workshop and collection maps (time for a first download); admins get a chat line, and when the match config has a matchid the panel gets `match_cancelled` with the new reason `load_failed`. `.endmatch` and other resets clear it too.
- With `matchzy_kick_when_no_match_loaded`, players who joined while a match load waited for its map change are checked against the roster once the load finishes, fails or times out. Players who were on the server before the load are not affected.
- Reloading the same match while it is being set up (panel re-send, `.recover`, automatic recovery) no longer marks that match as ended in the database.
- A round restore during warmup (crash recovery, `.restore`, `.recover`) can no longer be undone by the "live match fell back into warmup" fix: it waits for restores and runs at most once every 10 seconds.
- Automatic recovery, `.recover` and `matchzy_loadbackup` wait while a match load is still waiting for its map change instead of starting a second load.
- Match result events (going_live, map_result, series_end) are no longer sent twice after a slow receiver: a timed-out request is not retried. Connection failures and HTTP 5xx/408/429 are still retried, for at most 30 seconds.
- With CS2-SimpleAdmin and `matchzy_allchat_mute_votes` above 0, an admin's `!mute` reaches CS2-SimpleAdmin again.
- In practice mode the bot quota no longer kicks any bot or SourceTV (MatchZy manages practice bots itself), also when `matchzy_cstv_kick_guard` is off.
- Ending practice (`.exitprac`, `.match`, loading a match) while the grenade camera follows a throw puts you back where you threw, instead of inside a wall or in the sky.
- The grenade camera no longer starts while you record (`.rec`, `.stratrec`, `.stratslot` or their countdowns), so the camera flight is not saved into recorded paths; starting a recording ends a running grenade camera first.
- The grenade camera keeps your previous movement state (noclip, frozen) and makes the right weapon visible again when it ends; teleporting during it (`.loadnade`, `.back`, `.noclip`) ends it cleanly.
- Unloading or reloading MatchZy removes the grenade camera, the lineup trainer targets and hint, `.shownades` markers and `.xray` glows, and turns engine assert messages back on.
- Turning `.noclip` off while the grenade camera follows a throw puts you back where you threw.
- Saving or deleting recordings and strategies no longer causes a short hitch on maps with many saved paths.
- Practice `.bot` adds one bot again: it used to add two and kick one right away (`[SpawnBot] kicking extra pair bot` in the log).
- Practice `.xray` no longer fills the server console with `Assertion Failed ... EF_IN_STAGING_LIST` lines while it is on.
- New (beta) spectator coach, `matchzy_coaching_mode 3`: the coach has no body and watches from the Spectator team, locked in first person on their own team, like coaching in CS:GO. The radar shows the own team and spotted enemies only, unspotted enemies and a dropped bomb (CT coach) are not sent to the coach, teammates are outlined through walls and enemies never are. The coach goes back to the team at `.uncoach` and at the end of the match.
- New convars for the spectator coach: `matchzy_spectator_coach_hide_enemies` (default off, opt-in), `matchzy_spectator_coach_no_xray`, `matchzy_spectator_coach_team_xray`, `matchzy_spectator_coach_pawn_team` (default on) and `matchzy_coach_comm_unrestricted` (default off: coach voice and team chat to the team at any time, CS:GO's `sv_coach_comm_unrestricted`). New gamedata signatures `CCSGameRules_CanPlayerHear_CoachCommGate` and `CPlayer_ObserverServices::IsValidObserverTarget`.
- Removed `matchzy_prac_disable_magazine_drop` (removed from config.cfg on update): CS2 no longer has `sv_magazine_drop_enabled`, so `.prac` and leaving practice only printed an unknown-command line.
- New `matchzy_cstv_kick_guard` (default on): when CS2's bot quota trims bots (a lowered `bot_quota`, or `bot_quota_mode fill` and a player joining a team) it kicked SourceTV first, which stopped CSTV and split the running demo in two. The quota now skips SourceTV and kicks a real bot instead (new gamedata signature `KickBotFromTeam`).
- A live match that the engine put back into warmup ("Game Commencing" when the first player joins a team that was empty at `.start`, for example bots added later or a team coached from Spectator) now ends that warmup again on its own.
- `.match`, `.prac` and `.sleep` called by another plugin (a practice add-on leaving practice from its own map-end listener) now run a frame later and are ignored while the map is changing. Running the mode switch during a changelevel worked on a level that was being torn down and could crash the server.
- A coach's bomb is no longer deleted and replaced: the coach drops it and the dropped C4 is moved to a teammate, who picks it up. Deleting and re-giving C4s around round (re)starts could still end the server with "WriteEnterPVS: GetEntServerClass failed". A coach's other weapons are removed by the engine again (as in 1.0.24) once the bomb is handed on, instead of being deleted one by one.
- Grenade follow camera in practice: after a throw from a lineup trainer spot the camera follows the grenade full screen and then backs off to show where it landed, with a cyan trail of the flight. Jump to come back to where you threw. `.follownade` switches between lineup spots only (default), every throw, and off, per player. It moves your own (invisible, noclip) player behind the grenade, not a separate view, so only you are affected.
- The clinch trophy on the scoreboard's round timeline (round 13 of 24) now follows `.match`, `.scrim` and `.hill` in warmup: it appears again after `.scrim` -> `.match` and disappears after `.match` -> `.scrim`, without a restart. Before, it kept the previous mode until the match went live.
- Lineup trainer for the grenade library: `.shownades` marks each lineup spot with a glowing green figure. Near a spot, a red target shows on the wall or sky where each of its lineups aims, the selected one glowing green (F cycles). Standing on the spot (no key needed) adds a hint box at the bottom of the screen that says how to throw (for example "Left Click + Jump"), in the player's language. Targets and hint are only shown to that player. E on a marker, `.nades` and `.loadnade` still teleport onto the spot; a lineup loaded without a shown marker gets the same targets and hint for that player. The throw style comes from `.savenade <name> <style>` (normal, jump, run, walk, crouch). New `matchzy_lineup_target_angles` tunes how the target model faces the wall. The beams and text labels of `.shownades` are gone, and with them `matchzy_grenadelibrary_labels` and `matchzy_grenadelibrary_label_scale` (removed from config.cfg on update).
- New `matchzy_allchat_mute_votes` (default `0` = off): when that many players on a team write `.mute` or `!mute` (alias `.nochat`), all chat is turned off until the map changes, so the teams can no longer write to each other. Team chat, admins and chat commands (lines starting with `.`, `!` or `/`) still work. Admins turn all chat on or off with `.allchat [on|off]`. To keep chat quiet, the vote lines are not shown, only the first vote is announced, and a blocked player is told once per map. While CS2-SimpleAdmin is loaded, `!mute` stays its admin mute: a bare `.mute` / `!mute` tells the player to vote with `.nochat`.
- Fixed a server crash ("WriteEnterPVS: GetEntServerClass failed") when a coach got the bomb: two of the hand-off paths (the round-start bomb and a pickup) could run in the same frame, both removed the same C4 and both gave out a new one. Each C4 is now removed once, and only one replacement is given.
- Coaches can no longer take control of a bot on their team while they spectate (CS2 offers it to any dead player watching a bot). The "take control" option is turned off for coaches, and a takeover that still happens is ended at once: the coach is put back to spectating and the bot's body dies. The permission is now also cleared after the engine's own update each tick, and if a coach still takes over a bot, `bot_controllable` is set to 0 until the map changes.
- `.uncoach` during freeze time of a live or knife round now answers that it works once the round has started. Before, the coach body stayed in the round frozen at the viewing spot, unarmed and unable to take damage, so the team could never be eliminated.
- `.matchsetup` with a veto and "Skip knife" now gives team1 CT on every map. Before, the veto's side picks and a knife round on the decider were used anyway.
- A technical pause (`matchzy_tech_pause_mode 0`) now counts `matchzy_tech_pause_duration` only while it is in effect in freeze time. A `.tech` called early in a long round could run out before the pause began; the unpause then cancelled it, and the team still lost the pause.
- The `.nades` menu no longer teleports a dead player to a shared lineup or gives them a grenade.
- A coach who is picked as the bomb carrier no longer loses the C4: the spawn strip deleted it before the hand-off to a player. A player who becomes coach during freeze time now hands over the bomb and is stripped at once, instead of dropping their weapons for the team when freeze time ends.
- A BO2 veto from a pool of 3 maps now bans one map and picks two. Before, two bans left one map and the series stopped after map 1.
- The restart after a series end (G5API servers, servers without auto changelevel, an empty map rotation) no longer fires on the next match: a match loaded within the restart delay was reset and its players kicked.
- `matchzy_loadmatch` and `matchzy_loadmatch_url` are refused while another loaded match waits for its map change, and a URL load checks again when the download finishes. A second load used to replace the first.
- Loading a match whose first map cannot be loaded (not a stock map, workshop id or collection map) now fails with a log line. Before, the load reported success and the server stayed on the old map. After such a veto, `.stopmatch` now lets the next ready-up start again.
- `min_spectators_to_ready` works again: spectators can `.ready` when the match config asks for ready spectators. Since 1.0.24 their `.ready` was refused, so such a match never started.
- A `veto_mode` with an unknown entry (for example `team1_veto`) is refused at load with an error naming it. Before, the veto stopped at that step.
- `matchzy_validate_match` no longer fails with an exception on odd values such as `"num_maps": "three"`, and its error messages for `num_maps` and `map_sides` say what is allowed.
- The plugin no longer crashes the server at start when `cfg/MatchZy/matchzymaps.cfg` is missing and cannot be created (read-only folder, full disk). The map rotation is empty then.
- `.match`, `.scrim` and `.hill` from practice, sleep or a dry run now start the chosen mode with its settings. `.hill` from practice started a scrim, and `.match` used the knife default instead of the knife it announced.
- `.rr` in practice restarts the round also when "." is a CounterStrikeSharp chat trigger.
- Readying up by ping now sends the `player_ready` / `player_unready` events and the team-ready message, like `.ready`.
- `.skipveto` only works while a veto runs, and it now lifts the veto's pause. Outside a veto it switched the server to warmup on top of practice or an idle server.
- `.start` / `.forcestart` and `.warmup` are refused during the map veto (they restarted it), and `.warmup` is refused in practice (it changed the cfg but left practice on).
- With `matchzy_kick_when_no_match_loaded`, a registered player who connects while a loaded match changes map is no longer kicked as "not in the match".
- `matchzy_demo_upload_url ""` and `matchzy_remote_backup_url ""` now turn uploads off. Before, an empty value was ignored and the old URL stayed in use.
- `series_start` is sent once the match has a matchid when the database was not reachable at load. Before, it was dropped.
- With `matchzy_demo_upload_s3 1` and a demo split into several parts (recording restarted, CSTV reconnected), only the largest part is uploaded and the others are reported as failed in `demo_upload_ended`. Each part used to overwrite the previous one at the same presigned URL.
- MySQL: team names longer than 64 characters no longer stop the stats of a match, new tables are created as utf8mb4, and a player whose name the database cannot store is saved with the name reduced to plain characters instead of being left out.
- Advanced stats with bots in the stats (`matchzy_stats_include_bots`, bot teams): a kill on a bot counts for KAST, opening duels and trades, and living bots count for clutches.
- Match events (`map_result`, `series_end`, `demo_upload_ended`, ...) are sent again up to two times after a timeout or a server error from the receiver, in order. A single failure lost them before.
- A forfeit, `.gg` or `get5_endmatch` now writes the final player stats, the CSV and the stats JSON for the map in progress.
- Database calls made right after the server starts wait for the database setup instead of failing.
- Database rows created by the early matchid allocation are closed when the match does not use that id.
- Practice: `.xray` glows and `.runboost` are forgotten at a map change instead of being removed later through stale handles.
- Practice: per-player settings (`.liferegon`, `.smoketimer`, saved respawn, bot loadouts) are cleared when the player leaves, so the next player in that slot does not inherit them and one player's `.liferegon false` no longer keeps the whole server in timer health mode.
- Practice: `.nobots`, `.kicklastbot` and replay bots forget the bot's `.botgun` / `.armor`, so a new bot does not inherit them. `.kicklastbot` kicks the bot added last.
- Practice: a bot added just before leaving practice no longer stays in the match warmup or dry run, and leaving practice turns off `bot_stop`, `bot_freeze`, `bot_zombie` and `bot_dont_shoot`.
- Practice: strat playback no longer stays "busy" when its owner leaves while the bots spawn, and players frozen by a `.rec` or `.strat` countdown are unfrozen when practice ends.
- Practice: a damaged saved paths, strats or bot spawns file no longer breaks `.listrec`, `.strat` and the other commands of that map, and saves made in quick succession no longer overwrite each other.
- Practice: `.showbotpos` markers are no longer drawn after a map change out of practice.
- An error in an event handler is logged with its event name and no longer skips the rest of the handler's work.
- A failed demo upload no longer writes the S3 signature details from the receiver's reply to the log.

- `.help` showed long command lists cut off: CS2 cuts a chat message that is too long instead of wrapping it, so in practice mode most of the Bots line (`.botshoot`, `.rec`, `.strat` and the rest) was never visible. Long lists now continue on extra lines with the same label (at most 68 characters a line), and the recording and strat commands have their own Rec/Strats line. `.spawns` is listed too. The command list shown when practice starts was sent in the same frame as the practice cfg, whose "Server cvar ... changed" notices then pushed its first lines out of the chat window; it now comes 1.5 seconds later.
- Stats could be off after a plugin reload or an update with `[InitializeDatabase - FATAL] ... Unable to load shared library 'e_sqlite3'`: .NET only looked for SQLite in its own runtime folder when MatchZy.deps.json / runtimes/ were not used. MatchZy now loads its own libe_sqlite3.so itself, next to MatchZy.dll or in runtimes/linux-x64/native/.
- Linux: uploading a new libe_sqlite3.so over the old one while the server runs (FTP overwrites the file in place) could crash the server in the dynamic linker the next time SQLite was used, since the running library is read straight from that file. MatchZy now loads a private copy from `native-cache/` in its plugin folder, named by the file's content, so uploads never touch the loaded library. Older copies are removed automatically.
- Practice: E no longer opens the buy menu. With buy-anywhere the whole map counts as a buy zone, so pressing E to use a spawn marker or lineup opened the buy menu instead; B still opens it everywhere. New `matchzy_prac_use_opens_buymenu` (default false) brings the old behaviour back.
- Practice: E on the spawn markers picks the box or number under your crosshair. Before, with spawns close together a nearer marker next to the crosshair won, so you could not pick the one you aimed at.
- New `.spawns` (`css_spawns`) in practice mode toggles the spawn markers on and off (same as `.showspawns` / `.hidespawns`).
- The SQLite database no longer leaves `matchzy.db-wal` and `matchzy.db-shm` next to `matchzy.db` (for example on FTP): it uses the normal rollback journal again. An existing database is switched on the next start and the two files are removed. `matchzy.db` alone is now always a complete copy.
- The release zip is 2.4 MB (6 MB unpacked, 35 files) instead of 36 MB unpacked with 59 files. The bundled SQLite is built with only what MatchZy uses (no full-text search, R-tree, sessions and so on), which halves its size. The debug symbols are inside MatchZy.dll (no MatchZy.pdb; error logs keep their line numbers), and the Microsoft.Extensions logging/DI abstractions are left out because CounterStrikeSharp always uses its own copies. Also gone: no runtimes/ folder with macOS, ARM and musl libraries a game server never loads. It still serves Linux and Windows servers: libe_sqlite3.so and e_sqlite3.dll sit next to MatchZy.dll. Windows now also gets our own SQLite 3.50.2 build (CVE-2025-6965 fixed); before, it got the package's older SQLite. After updating, delete the leftover runtimes/ folder, MatchZy.pdb and Microsoft.Extensions.*.dll from the plugin folder: they are no longer used, and an old MatchZy.pdb can give wrong line numbers in error logs.
- The ready panel kept the old language after `!lang` until something else on it changed (a ready count, the mode), because the cached panel did not record which language it was built in. It now switches right away.
- Chat translations in Brazilian Portuguese (`pt-BR`) and Turkish (`tr`). Each player sees their own language once they pick it with `!lang`.
- Leaving practice mode left terrorists with the full practice grenade set and an AK-47 on every spawn: the reset of `mp_t_default_grenades` and `mp_t_default_primary` was missing a space and never ran. The flashbang and per-type grenade limits from practice are now reset too.
- Unloading MatchZy while practice was on (a host switching the server to retakes, deathmatch or prefire without a map change) kept practice players in noclip and kept respawn on death on. Noclip, `mp_respawn_on_death_ct/t`, `mp_ignore_round_win_conditions` and `mp_respawn_immunitytime` are now reset on unload.
- Practice lineups: `.save` (also `.savelast`, `.sl`) saves the grenade you just threw as a lineup, with the grenade type, how it was thrown (jumpthrow, step, run, which mouse button) and the place the throw started from. `.save <name>` gives it a name. `.savenade` now also stores how the lineup was thrown when you have just thrown it.
- Practice lineups: `.shownades` marks are the grenade of the lineup's type with a square on the floor, and the place each lineup lands is marked as well. Aim at a mark and press E to stand on the throw spot with the grenade in hand; E on a landing mark takes you to where it is thrown from (a menu when several lineups land there). Marks behind a wall cannot be picked.
- Practice lineups: hold E on one of your own lineup marks to rename it, give it a description, put it in a set or delete it. The menu is moved with W / S and picked with E.
- Practice lineups: standing on a lineup spot shows a ring for each lineup thrown from there, where it is aimed: red, and green when the crosshair is in it. Only that player sees them. `matchzy_practice_aim_rings` (default true). This replaces the aim target model and the hint box of the lineup trainer.
- Practice lineups: a throw of a loaded lineup is compared with the saved one. Chat says how far from the saved landing it came down and, when it differed, why (aim moved, not on the spot, jump and throw not together).
- Practice lineups: `matchzy_practice_aim_lock` (default true): with the pin pulled on the spot of a loaded lineup, an aim within one degree of the saved aim is put back on it exactly.
- Practice lineups: `.train [type|set]` takes you through your saved lineups one by one and judges each throw (PERFECT, GOOD, MISS); `.skip` skips one.
- (Beta) Grenade finder: `.draw` marks a box where a grenade should land and `.find` works out lineups that land in it from the area around you, for the grenade you hold (smoke, decoy, HE, flashbang, molotov). `.next` / `.prev` and E on a result go through them; `.find check` first throws them for real, hidden. Needs the MatchZy CounterStrikeSharp build. `matchzy_practice_finder_enabled` (default true) switches it off.
- Practice: `.throwsync [names]` throws several saved lineups so that they go off together, `.nadespeed <10-500|off>` slows or speeds up time while your grenade is in the air, `.nextnade` / `.prevnade [type]` step through your lineups.
- Practice: the grenade follow camera stays closer behind the grenade and pulls back when it has landed; pressing Inspect (F) while your grenade is in the air starts it.
- Practice: `.help` shows a short list (save, show, train and the everyday commands); `.help more` shows every command by group. The same short list is shown when practice starts.
- Practice lineups: a lineup spot that lies inside a kerb or a wall no longer leaves you stuck after the teleport: you are put on the nearest place a player fits, and chat says so.
- `.delnade` of a lineup you had loaded also puts it away: its line on screen and its aim ring go, and E no longer takes you back to it.
- New convars `matchzy_practice_autoshow_lineups` (default false: show a player's lineup marks without `.shownades`) and `matchzy_practice_debug_log` (default false: a debug log of throws and searches for fault finding).
- Practice: a `.boost` / `.crouchboost` bot no longer comes back tilted after it respawns when you looked up or down while placing it, and your own body is held upright while you are lifted onto the bot. The respawn teleport used the saved view pitch, which the engine writes into the model transform.
- Practice: a bot placed with `.bot`, `.crouchbot`, `.boost` or `.crouchboost` now looks up or down the way you did when you placed it, also after it respawns. The body stays upright: the bot is moved with the turn only, and the up/down angle is set on its view alone, so neither the bot nor you end up tilted or in the floor.
- Practice: a bot you placed comes back right after it dies (about 0.1 s) instead of after the death animation and freeze cam. `.botrespawn false` still turns bot respawns off.
- Practice: the grenade preview camera (the small picture-in-picture view of where a grenade lands) is now off when practice starts. Each player turns it on for themselves with `.cam`, `.preview` or `.pip`. `.preview` is a new name for the same toggle.
- Practice: `.spawns` boxes are turned the way the spawn faces and drawn as two thin squares that lie flat on the floor; a wide edge stood up like the side of a box. Turning them on or off no longer writes to chat.
- Practice: xray (players and bots glow through walls) is on when practice starts. `.xray` turns it off and on again. Terrorists glow red (was orange), counter-terrorists blue. Starting a dry run turns xray off.
- Practice: `.jump` makes the bot at your aim jump once on its spot. `.bhop` turns auto bunnyhop (hold jump) on and off for everyone on the server. `.r` respawns you while in practice (outside practice it is still ready / unpause).
- `.help` prints the commands of the current mode to the console as a table (command and description in two columns, grouped in sections), now also in match, scrim, warmup, veto and dry run, with the admin commands you are allowed to use. The practice list uses the same table.
- `.mhelp` prints the admin commands to the console as the same table: the ones you can run by category, then the ones you cannot with the permission each needs.
- Practice: `.bot` no longer brings a second bot that is kicked again a moment later ("[SpawnBot] kicking extra pair bot" in the log). The server's bot quota added one on its own right after the requested bot; it is now held back (`bot_join_delay`, set in the same command as the add) until the bot is placed.
- Practice: a new bot (`.bot`, `.tbot`, `.ctbot`, `.replay` and the rest) no longer shows up on a map spawn and slides across the map to you. It is moved to its spot on the frame after it spawns.
- Practice: `.bot` after `.nobots` no longer fails with "Could not add bot to the game: Team is full" on an empty team. The game kept the old head count of the side; it is refreshed before every bot add.
- Practice: the server console no longer fills with "No valid positions in history for BacktrackPlayer" lag compensation reports when you shoot a bot that was just placed or respawned. The engine's LagCompensation log channel is not echoed while practice is on.
- Practice: `.bot` is no longer limited to five bots, neither in total ("Maximum number of bots (5) already reached!") nor per side ("the team is full"). Practice raises the team size of the game rules and puts it back when it ends; the map's spawn points and the server's player slots (`-maxplayers`) still set the ceiling.
- Practice: `.botrespawn` switched back on brings back the bots that died while it was off. A bot that does not come back after two respawn tries is replaced by a new bot on the same spot (`[BotRespawn]` in the log), and the round no longer ends when it is switched on with a whole side dead.
- An admin who joins gets one short chat line with the mode, the mode commands, `.ma` and `.mhelp`, instead of a long mode line followed by a second admin hint.
- Practice: when a grenade rethrow signature does not resolve on this server, the console says so when practice starts (`Grenade rethrow factories resolved: 3/4 (windows)`) with the reason for each one. Nothing is printed when all four resolve. A grenade from `.rt` / `.throw` that bounces without ever detonating means its signature did not resolve.
- `de_cbble` (Cobblestone) is in the default `matchzymaps.cfg`, the map list for the rotation after a match and the `.matchsetup` wizard. The file is only written when it does not exist, so a server that already has one adds the line `de_cbble` itself.

# 1.0.25

#### November 13, 2026

- New `matchzy_auto_recover` (default on) with `matchzy_auto_recover_max_age` (default 180 minutes): a loaded match is kept in `MatchZyDataBackup/active_match.json` until the series ends or the match is cancelled. A match interrupted by a crash, a restart or a plugin reload used to be gone from memory, so the server had no rosters, team names or match id and `matchzy_kick_when_no_match_loaded` kicked every player. Ten seconds after the server is ready with no match loaded, MatchZy now restores the newest round backup of that match (or loads its match config again when no round was backed up yet) and sends `match_recovered`.
- With `matchzy_kick_when_no_match_loaded`, a player on the roster of the interrupted match is let in while no match is loaded, and admins are told in chat.
- New `.recover` / `matchzy_recover` / `css_recover`: restores the interrupted match without a file name (its newest backup), or a given round number or file.
- New `matchzy_raw_backup_restore` (default `redirect`): Valve's `mp_backup_restore_load_file` only brought the score back, not the rosters, team names or pause state, and MatchZy did not know about it. It now runs MatchZy's restore of the `.json` with the same name (`.txt` and `.json` names both work). When only the `.txt` exists, the `.json` is rebuilt from another backup of the same match, or from the loaded or interrupted match, with each team's side worked out for that round from the halftime parity; admins are asked to check the sides. `block` refuses the command, `allow` runs it as before.
- `matchzy_loadbackup` takes the `.txt` name of Valve's command, a name without extension, a path, `latest` or a round number. The `.txt` name used to be looked up as is and reported as "does not exist".
- `.restore` returned without a word when no match was live; `.restore`, `.restorelast` and `.restorecurrent` now list the newest backups on disk and the command to load one.
- A round restored from warmup (crash recovery, or `.restore` typed twice) could get stuck with every player dead and the timer at 0:00. The ready phase forces `m_bGameRestart` and `mp_ignore_round_win_conditions 1` for its fake warmup, and leaving it only reset the convars, so the engine kept treating a restart as in progress and never ended the round. Both are now cleared when the ready phase ends and before and after every restore, and a technical pause box is closed before the restore loads.
- New `matchzy_round_watchdog` (default on): a live round with one side all dead, or the timer past 0:00 with no bomb planted, gets the round-win overrides cleared after 3 seconds and is ended after 8 seconds. The state is logged as `[RoundWatchdog]`.
- Players kicked at connect see the reason in the disconnect dialog (not whitelisted, no match loaded, not in the match, series over). The server log has a `[ConnectGate]` line with the loaded match id and roster sizes, panels get a `player_kicked` event, and every disconnect is logged with the engine's reason (`[Disconnect]`).

# 1.0.24

#### November 10, 2026

- `.breakrestore` answers that the signature is missing when a CS2 update made `CCSGameRules_PostCleanUp` stale. Before, the command failed without a reply.
- New events for panels: `knife_round_started`, `knife_round_ended` (with the winner), `halftime_started`, `side_swap` (with team1's new side) and `overtime_started` (with the overtime number). `matchzy_test_event` sends a `test_event` to the remote log URL(s) to check that a panel can be reached.
- New `matchzy_backup_keep_days` (default `0`, off): deletes round backup files older than that many days at plugin load and at series end. Nothing removed them before, so the disk filled up on servers that run for months. The running match's backups are kept.
- A few seconds after going live, MatchZy lifts an engine pause it did not start (for example from the map load or a cfg). Before, the match sat paused and `.unpause` did nothing.
- In-game menus (`.matchadmin`, `.matchsetup`, `.nades`, `.strats`) no longer flicker. The ready panel, the classic ready text, the technical pause box, the practice `.timer` and the spawn-marker text wrote over the menu in the middle of the screen; they now wait while a player has a menu open. The `.timer` text also no longer covers the `.startround` countdown.
- New admin tickets. `.admin [message]` (also `.calladmin`) writes to the match's ticket: one open thread per match that every player's messages go into, and every player in the match sees the messages and the admins' answers, so both teams see what was agreed. `.report [message]` opens a private thread that only the reporter and the admins see. Admins on the server get the messages in chat, and every message is an `admin_called` event (`thread_id`, `kind`, `new_thread`, server and player) so a panel or ticket system can open a ticket and add to it. The panel answers with `matchzy_admin_reply <thread_id> <message>` and closes with `matchzy_admin_close` over RCON (events `admin_reply` and `admin_thread_closed`); a match's tickets also close when the match ends. Turned on with the new `matchzy_admin_call_enabled` (default `false`), `matchzy_admin_call_cooldown` (seconds between messages, default `5`) and `matchzy_admin_ticket_timeout` (default `30` minutes).
- New events for panels: `player_ready`, `player_unready`, `team_ready`, `all_players_ready`, `unpause_requested` and `demo_recording_start`. The field names match the ones tournament panels such as auto-tournament already read.
- A tactical timeout (`.tac`, or `.pause` with `matchzy_pause_command_for_tactical`) is now sent as a pause event: `game_paused` with `pause_type` `tactical`, the team and `max_duration` (`mp_team_timeout_time`) when it is called, and `game_unpaused` when it ends (legacy format: `match_paused` / `match_unpaused`). Before, a panel or scorebot did not see tactical timeouts at all.
- A regular pause (`.pause`) and a tactical timeout (`.tac`) now show an on-screen box like the technical pause (`matchzy_pause_hud`). `.pause`: the team and player who paused, whether it waits for freeze time, and which teams have typed `.unpause`. `.tac`: the team and player, the time left of the timeout and the timeouts left. Before, players only saw CS2's own pause text. While the box is shown (`matchzy_pause_hud 2`), CS2's red "The match is set to pause during freeze time" box is hidden, since the box says the same; with `0` or `1`, or an admin `.forcepause`, it stays.
- `matchzy_ready_hint_style` now defaults to `1`: the HTML ready-up panel instead of the classic center text. New installs get it in config.cfg; existing servers keep the value in their config.cfg and change it there to switch.
- The ready panel labels each side's count (`Ready (min. 4): CT 2  T 1`) and the short-handed line now says how many players have joined (`3 joined (min. 4): 1 missing`). Before, both showed a bare `2/4`, which read as if a team could only have 4 players. In a loaded match the total next to the progress bar (`5 / 8`) is gone for the same reason, and the classic center text (`matchzy_ready_hint_style 0`) shows the same per-side line instead of `Waiting for players [Ready: 5/8]`. The short-handed line (panel, center text and chat) also stays hidden for 30 seconds after a player joins the side, so it no longer warns about missing players while they are still loading in.
- A technical pause (`.tech`) now shows a box in the middle of every player's screen for as long as it lasts: the team and player who called it, whether it is waiting for freeze time, the time until it ends on its own (or until either team can unpause with `matchzy_tech_pause_mode 1`), the technical pauses the team has left and which teams have typed `.unpause`. New `matchzy_pause_hud` (default `2`): `1` shows a single line of center text instead (the text `matchzy_tech_pause_mode 1` showed before, now also for mode 0), `0` turns it off.
- Loading a match (`matchzy_loadmatch`, `matchzy_loadmatch_url`, `.matchsetup`) while practice mode or a dry run is running now ends it like `.exitprac`, and the match loads normally. Before, the server stayed in practice through the match warmup (practice commands such as `.bot` and `.god` still worked), and practice settings that the match cfgs do not reset (for example free default grenades) stayed on into the knife round and the live match. A failed load during practice also turns the practice settings off before going back to warmup.
- A player who joins while practice mode is already running (for example started automatically at map start after switching from another mode) now gets the short practice command list in chat. Before, it was only printed to the players on the server when practice started.
- Players are put on their roster side during warmup again after a map change (series map, the veto's map). CS2 gives a reconnecting player back their old team while they are still connecting, before MatchZy's team lock sees them, so warmups could run with both teams mixed. MatchZy now checks each player's side right after they finish connecting and moves them if needed.
- Players who were on the wrong side in warmup and were moved to their roster side when the match started no longer sit out the knife round (or the first live round) dead. MatchZy now puts everyone on their roster side before the knife/live restart, respawns a player it moves during the ready phase (also with the HTML ready panel, which turns the native warmup off) or the first freeze time, and respawns any roster player who is still dead when that freeze time starts.
- Team names show on the correct sides after a round restore (`.restore`, `matchzy_loadbackup`). The engine ties the first team name to the team that started the map as CT, but MatchZy always gave it team1's name, so the names were swapped on the scoreboard when team1 started as T or the restored round was in the other half. The halftime name swap after the restore follows the restored round too.
- A registered player who coaches with `.coach` (in a match config without a `coaches` list) no longer counts as a missing player in the ready-up. Before, a 5-player roster with one coaching still needed 5 players on the side, so a 4v4 never started even when both teams were ready.
- Spectators and coaches are no longer part of the ready-up. `.ready`, `.unready` and pinging from them are ignored with a chat line, a pug with `matchzy_minimum_ready_required` no longer counts their ready, and the not-ready lists (center text after `.ready`, chat reminder with `matchzy_ready_hint_style 2`) no longer name them.
- The `ready` state of each team in the get5 status (`get5_status`, read by panels) now follows the same rule that starts the match (roster size, `min_players_to_ready`, `matchzy_ready_per_team`, `.forceready`). Before, it was only true when every player on the side was ready, so a panel could show a team as not ready while the server counted it as ready, or the other way round.
- A match config without `players_per_team` now takes the team size from the `players` rosters: the larger roster of the two teams (coaches not counted), at most the game mode's default (5 in competitive). Two rosters of 4 play as 4v4. Before, it was always 5, so a 4v4 match only started with `css_forcestart`, and `matchzy_ready_max_missing` was measured against 5. The `[LOADMATCH]` log line now shows `PlayersPerTeam`.
- New `matchzy_demo_live_only` (default `false`): only live maps (match, scrim, hill) are recorded. MatchZy sets `tv_autorecord 0` and stops any CSTV recording outside a live map, so practice mode and an idle server no longer fill the disk with demos. CS2's `tv_autorecord` records every map from the moment it loads, which wrote large demos of servers left idle for hours. MatchZy's own match demos are not affected.
- A team can type `.ready` while a player is still missing, and the match now starts by itself once that player has fully connected and is on the side. Before, the start was only checked on `.ready`, a ping or `.forceready`, so the match stayed in warmup after the last player joined until someone typed `.ready` again.
- `.readycheck` in a loaded match now shows per team what the match is waiting for: players on the side and ready players against what the team needs, the registered players who are missing by name (marked when they sit on Spectator), and who on the side has not typed `.ready`. A ready team gets one line. Before, it only showed totals, which did not say why a match with everyone ready did not start. It also answers in the server console / RCON now.
- A team waiting for a registered player now sees who is missing by name. The ready panel and the classic center text show up to 2 names (`4 joined (min. 5): missing alpha5`), and the chat message after `.ready` names all of them, marked when they sit on Spectator. Only the player's own team is shown. Without a roster (`"players": "any"`) it keeps the count.
- Loading a match now warns about a config that is valid but will probably not start as meant: a player listed for both teams, a team player also listed under `spectators`, a roster with more players than `players_per_team`, teams that need a different number of players, and `min_players_to_ready` that is ignored (with `matchzy_ready_per_team`) or lets a short team start. Each is a `[LOADMATCH] WARNING` line in the server console, and admins on the server get a chat line with the count. The match still loads.
- New `matchzy_demo_keep_days` (default `0`, off): deletes `.dem` files in `matchzy_demo_path` older than that many days, at plugin load and at series end. The demo being recorded and demos still uploading are kept. Nothing removed old demos before, so servers that keep them locally ran out of disk.
- New `matchzy_validate_match <file|url> [header] [value]` (server console / RCON): checks a match config without loading it, also while a match runs. It says whether the config would load (or why not), shows the teams, team size, maps and ready-up it gives, and prints the load warnings. A panel can test what it sends before a tournament.

# 1.0.23

#### November 5, 2026

- A player who left a live match and came back in the same round got back the money they had at the start of that round. CS2 keeps an in-memory round backup for reconnecting players (`mp_backup_round_auto`) and restores their cash from it, so money spent that round was refunded while the bought weapons stayed on the ground for teammates (players reported 4000 turning into 6000). MatchZy now remembers the money a player leaves with and sets it back to that if they return in the same round with more. A reconnect in a later round, and money earned after coming back, are not touched. Each correction is logged.

# 1.0.22

#### November 5, 2026

- Round backups are found again on servers where a hosting egg, `server.cfg` or another plugin changed `mp_backup_round_file_pattern` (for example to `backups/%prefix%_round%round%.txt`). CS2 then wrote the round files to a folder MatchZy does not read, so the backups had no round data and `.restore` failed. MatchZy now sets the pattern back to `%prefix%_round%round%.txt` when a match goes live and logs the old value.
- On Metamod servers the round backup files no longer stay in `csgo/addons/metamod/`. CS2 writes them to the first game search path, which Metamod's `gameinfo.gi` line makes `csgo/addons/metamod/`, and it no longer accepts a full path to `csgo/`. MatchZy now moves each round file to `csgo/` about two seconds after the round starts, once CS2 has finished writing it (also files left there by older versions). Restores load them from `csgo/` as before. If `csgo/` is not writable, the files stay where they are and a warning is logged once.
- Round backup files are now also looked for in `csgo/backups/`, for servers whose `gameinfo.gi` adds that folder as a game search path (some Pelican/Pterodactyl eggs). CS2 writes the round files to the first such folder, so MatchZy found no round data there and `.restore` failed. Servers without it still use `csgo/` or `csgo/addons/metamod/`.
- The startup line and `css_matchzy_version` now also say that this is the fork by mrc4tt and not the original MatchZy by WD-, with where to get support (`github.com/mrc4tt/MatchZy`), so a log or console output tells this fork (1.0.x) apart from the original MatchZy (0.9.x). The `MatchZy version: x` line is unchanged.

# 1.0.21

#### November 2, 2026

- MySqlConnector updated from 2.4.0 to 2.6.2 for GHSA-473q-m89c-ghf8. MatchZy connects with the default TLS mode, in which the older version sent the MySQL password before verifying the server certificate, so a man-in-the-middle between the game server and a remote MySQL server could read it. SQLite is not affected.
- `noclip` in the console now only works in practice mode. MatchZy takes over the `noclip` command to apply it server-side, and that handler ran before the engine's `sv_cheats` check without checking for practice, so any alive player could noclip during warmup, the knife round, scrims and live matches. Dry run counts as outside practice.
- With `matchzy_ready_hint_style 1` or `2`, a player who joined a team during warmup while the round was running stayed in the observer view until the round ended. The join respawn checked for a player pawn, which someone who just joined from the team menu or Spectator does not have yet, so it never ran. Joiners now spawn as soon as their team is set, and with `matchzy_warmup_instant_respawn true` also in the native warmup.
- New `matchzy_warmup_instant_respawn` (default `false`): a warmup where the dead respawn at once at their team spawn with 2 seconds of spawn protection, no bomb, no friendly fire, buying all warmup and full money on every respawn. It is set after `warmup.cfg`, so servers with an older `warmup.cfg` copy do not have to edit it. Friendly fire, buy time and respawn cash return to their previous values when the warmup ends.
- With `matchzy_ready_hint_style 1` or `2`, a warmup that restarted while the ready phase was already running (match loaded during warmup, veto finished, map reload) ran `warmup.cfg` again, which turned the ready phase's respawn and no-round-end rules off. Rounds then ended when one side was eliminated and the dead only came back with the next round. The rules are now put back after the cfg.
- New `matchzy_ready_max_missing` (default `-1` = off): the fewest players a team can ready up with in a loaded match, `players_per_team` minus this. It applies to every way of readying up (a smaller roster, `min_players_to_ready` in the match config, join mode, `matchzy_ready_per_team`, `.forceready`). Before, `matchzy_forceready_max_missing` only limited `.forceready`, so a panel sending `min_players_to_ready 1` or a 3-player roster still let a short team start with plain `.ready`.
- Ready reminders in a loaded match no longer read as "everyone must type .ready" when fewer are enough: players on a side that is already ready are left out of the waiting list, the chat reminder (`matchzy_ready_hint_style 2`) says how many each side needs, and the classic center hint counts ready players against what the start needs instead of everyone on the server.
- A server started without `-allow_round_backup_files` now warns admins in chat when a match is loaded and when it goes live, not only in the log. CS2 saves no round backups without it, so the missing option used to show up only when a `.restore` failed with every round already lost.
- Warmup, knife round, scrim and all live cfgs now set `mp_drop_knife_enable 0`, and `warmup.cfg` / `knife.cfg` also set `mp_defuser_allocation 0`. A knife-drop or free-defuser value from `server.cfg` or another plugin used to carry into these modes. Servers with their own cfg copies get the new values automatically unless their cfg sets them.
- `matchzy_spawn_markers_enabled_default` is now `true`: the `.showspawns` markers are drawn as soon as practice starts, so players can walk into a spawn box (or aim at it) and press E to teleport there without knowing the command. `.hidespawns` hides them; set it to `false` for the old behaviour.
- New `.smoketimer` spawn smoke timer in practice (on by default, `.smoketimer` turns it off for you): after a spawn teleport (E on a spawn marker, `.spawn`, `.ctspawn`, `.tspawn`) a clock starts on your first move, jump or shot. A smoke you throw then reports how many seconds after that start it was thrown and when it popped, with its flight time, so a spawn smoke can be checked against the round start.
- Chat messages are now also translated to German (`de`), Spanish (`es`), French (`fr`), Norwegian (`nb`), Polish (`pl`), Russian (`ru`) and Swedish (`sv`). Each player sees their own language (`!lang <code>`); messages without a translation stay in English.
- A pause still pending when the last map of a series ended (for example an auto-pause after a player left during the final round) stayed queued through the end-of-match intermission and the reset. It is now cleared when the map ends, as it already was between the maps of a series.

# 1.0.20

#### October 24, 2026

- Fixed a match loaded with `matchzy_loadmatch` / `matchzy_loadmatch_url` during a running `.start` pug reusing the pug's match id when the match config has no `matchid`. Its stats, events, demo name and round backups went to the pug's match. The loaded match now gets its own id; a `matchid` in the match config is still used as before.
- `.showspawns`: pressing E on a spawn marker now picks the marker you aim at more precisely. The aim tolerance is a fixed distance around the marker instead of an angle, so a far marker next to the one you aim at is no longer picked, and the aim is taken from your real eye height (also while crouched).

# 1.0.19

#### October 24, 2026

- Fixed CSTV demos not being recorded on Windows servers. The current CS2 build rejects the drive-less `/csserver/game/csgo/demos/...` path that `tv_record` was given ("is a current-drive-root path", "couldn't open file ... for writing"), so every attempt failed. On Windows the demo path is now relative to `csgo/`, and MatchZy finds the file in `csgo/` or `csgo/addons/metamod/` for the recording check and the upload. Linux servers are unchanged.

# 1.0.18

#### October 24, 2026

- New `matchzy_ready_enabled` (default `true`). Set it to `false` and players can no longer ready up: `.ready`, `.r`, `.unready`, `.forceready`, `.readycheck`, ready by ping and join ready mode are turned off, and only an admin starts the match with `.start` / `.forcestart`. This also applies before the map veto and to pugs. The ready time limit does not run, the `[READY]` / `[UNREADY]` clan tags are hidden, and the ready hint says the server is waiting for an admin.
- New `matchzy_hide_failed_connect_messages` (default `false`). Set it to `true` to hide the chat line when a player leaves before they were fully connected, such as "failed to connect" or a cancelled join. Leave messages of players who were in the game are still shown.

# 1.0.17

#### October 24, 2026

- `matchzy_remote_log_url ""` now clears the remote log URL and stops sending events. Before, the empty value was ignored and the server kept sending every later match's events to the old webhook until the plugin was reloaded. The same works for `matchzy_remote_log_header_key`, `matchzy_remote_log_header_value`, `matchzy_remote_log_auth_key`, `matchzy_remote_log_auth_value` and the `get5_` names. An empty value in a match config's `cvars` is still ignored.
- Running a remote log setting without a value (`matchzy_remote_log_url`) prints what it is set to. Header and auth values are shown masked. An invalid URL is now logged instead of ignored without a message.
- `matchzy_loadmatch_url` / `get5_loadmatch_url` tries the download up to 3 times when it times out, hits a network error or gets HTTP 5xx, 408 or 429, with 2 and 4 seconds between attempts and 20 seconds per attempt. Other errors such as 404 or invalid JSON still fail at once.

# 1.0.16

#### October 24, 2026

- The hostname set by `matchzy_hostname_format` no longer stays on the server after a series. The hostname from before the match is saved and put back together with the match config's `cvars` when the series ends or the match is stopped (unless `matchzy_reset_cvars_on_series_end` is false). Round backups keep it, so it is also put back after a `.restore` or a server restart.
- Demo uploads no longer fail for team names with letters outside ASCII (for example `Ærø`). The demo file name now converts them (`æ` to `ae`, `é` to `e`) or drops them; before, the upload request was refused because the file name is sent in the `MatchZy-FileName` / `Get5-FileName` headers.
- A `.pause` or `.forcepause` during the knife round (or `.forcepause` during side selection) now starts in the first live round. The engine only pauses at the next freeze time, so the pause used to hang over side selection, where `.unpause` does not work.
- Series: when a match config or override cfg sets `mp_match_restart_delay` below 18, the change to the next map now happens 3 seconds before the game's own restart. Before, the fixed 15 second change could come too late and the game loaded another map.
- Added `.ffire nades` and `"friendly_fire": "grenades"` in the match config: only HE and molotov/incendiary damage teammates, bullets, knife and zeus do not. `.ffire on` / `.ffire off` and `"friendly_fire": true` / `false` set friendly fire directly; `.ffire` without an argument still toggles it.

# 1.0.15

#### October 23, 2026

- Ready panel in a loaded match: the per-side count no longer goes above what the side needs. With `"min_players_to_ready": 1` and three ready players on CT, the panel showed `CT 3/1`; it now shows `CT 1/1`. A side that is ready through `.forceready` shows as full.

# 1.0.14

#### October 23, 2026

- `min_players_to_ready` in a match config now sets how many players of each team must type `.ready`, when it is lower than `players_per_team` (or the team's roster size). With `"min_players_to_ready": 1`, one ready player on CT and one on T start the match, and the ready panel shows 2 instead of 10. Before, the value only applied to `.forceready` and every player on both teams had to ready up. Leave it out (or set it to `players_per_team`) to keep the full ready-up.

# 1.0.13

#### October 23, 2026

- When `live.cfg` or `live_wingman.cfg` is missing on disk and MatchZy falls back to its built-in live settings, the match config's `cvars` are now applied before the game restart. Before, the restart ran first, so settings it reads (such as the number of tactical timeouts from `mp_team_timeout_max`) kept the built-in value.
- `live_wingman.cfg` and `live_rush.cfg` now set the tactical timeouts: 1 timeout of 60 seconds per team and 1 more in each overtime (`mp_team_timeout_max 1`, `mp_team_timeout_time 60`, `mp_team_timeout_ot_max 1`, `mp_team_timeout_ot_add_each 1`, `mp_team_timeout_ot_add_once 1`). Before, wingman and rush kept the values from whatever mode ran before (for example 4 x 30 seconds after a 5v5 match). Existing servers get these settings without changing their cfg files.
- `live_wingman.cfg`: overtime has 6 rounds (`mp_overtime_maxrounds 6`, was 4), a team playing short-handed gets no extra money (`cash_team_bonus_shorthanded 0`, was 1000), and team voice is recorded in the CSTV demo (`tv_relayvoice 1`).
- `dryrun.cfg` and `sleep.cfg`: `cash_team_bonus_shorthanded 0` (was 1000), the same as `live.cfg`.
- Removed `sv_damage_print_enable` from the built-in settings used when a cfg file is missing. CS2 does not have this convar.

# 1.0.12

#### October 21, 2026

- Fixed missing or shared spawn points after an observer joined before the players. With a loaded match (`get5_loadmatch_url`, `matchzy_loadmatch`), someone not on a team roster could use the team menu's auto-select (or wait for the menu to time out) and land on a team, take a spawn, and only then be moved to Spectator. The spawn stayed blocked by their body, so at round start a player spawned on top of another or not at all. Auto-select is now refused for anyone who is not on a team roster, and anyone who goes from a team to Spectator before the match is live has their body moved off the spawn. This also covers players who pick Spectator in a `.match` or `.scrim` warmup.

# 1.0.11

#### October 17, 2026

- A match config with `game_mode` `rush`, `1v1` or `wingman` now always goes live with that mode's cfg (`live_rush.cfg`, `live_1v1.cfg`, `live_wingman.cfg`). The cfg was picked from the server's current `game_mode`, so a match whose game mode had not been applied yet went live with `live.cfg`.
- A match config with `"wingman": true` and `"players_per_team": 1` and no `game_mode` is played as 1v1 (`live_1v1.cfg`) instead of wingman.

# 1.0.10

#### October 17, 2026

- `live_1v1.cfg` now uses the wingman format: 16 rounds (MR8, first to 9), $8000 max money, 1:30 rounds, 40 second bomb timer, overtime MR2 with $8000. Existing servers keep their current `live_1v1.cfg`; delete it to get the new defaults, or set the values in `live_1v1_override.cfg`.
- New admin commands `.1v1`, `.wingman` (`.2v2`) and `.5v5` (`.competitive`), also as `css_1v1`, `css_wingman`, `css_5v5`: switch the server's game mode and reload the map, or change to the map given (`.wingman de_inferno`). `.1v1` runs in the wingman game mode and goes live with `live_1v1.cfg`. Needs `@css/map`, only before a match has started.
- In a pug, `matchzy_minimum_ready_required` and `matchzy_ready_per_team` now follow the game mode: at most 2 ready players for 1v1, 4 for wingman and 6 for rush (1, 2 and 3 per team). A lower value set by the admin still applies, and 5v5 is unchanged.
- Round backups work again on the CS2 update of October 15, 2026. CS2 now rejects a round backup path that is absolute ("Rejecting round backup file path"), so no round backup files were written and every restore failed with nothing to load. MatchZy now sets a plain file name and finds the files in `csgo/` or `csgo/addons/metamod/`. The `-allow_round_backup_files` launch option is still required.
- New practice commands on the bot at your aim: `.kevlar` and `.armor` toggle its kevlar or kevlar + helmet, `.botgun <weapon>` changes its weapon (both kept when the bot respawns), `.dismiss` removes it and `.runboost` puts you on it while it runs with your movement keys. `.dismissall` removes all bots.
- New practice strategy recorder: `.stratrec` records every living player on your team at once after a 3 second countdown, `.strat [name] [me <role>]` plays it back with one bot per role (all start together), `.strat stop` ends it. `.savestrat`, `.liststrat` and `.delstrat` keep strategies per map in `strats/<map>.json`.
- Strategies can be built one slot at a time: `.createstrat <name>`, then `.stratslot <name> <1-5>` records that slot while bots play the slots already recorded. `.playgroup <name>` plays a strategy, `.strats` opens a menu for it all.
- `.rec` (new alias `.record`) freezes you for a 3 second countdown before recording. In practice `.play` replays your recording (outside practice it is still `.uncoach`).
- New practice command `.stoprecord`: stops your `.rec` or `.stratrec` recording. A double right click or Shift + E while recording does the same.
- `.shownades` markers now include a glowing grenade model (in the lineup's color) that shows through walls, so saved lineups can be found across the map. `.shownades <filter>` shows only `smoke`, `flash`, `he`, `molly`, `decoy`, `mine`, `global` or lineups whose name or description contains the text; `.shownades all` clears it.
- New practice command `.expire`: smokes and molotovs do not run out until you type it again.
- New practice command `.coloredsmokes`: turns colored smokes on or off without editing `matchzy_smoke_color_enabled`.
- New practice command `.xray`: every player and bot glows through walls.
- New alias `.observeme` (`css_observeme`) for `.fas`.
- `.dryrun` takes an optional freeze time from 0 to 60 seconds (`.dryrun 15`); the default stays 6. In a dryrun `.rr` (and `!rr`) restarts the round, `.rr 15` restarts it with a 15 second freeze time.
- New alias `.repair` (`css_repair`) for `.nobreak` / `.breakrestore`.
- A coach's scoreboard line stays at 0 for the whole match: it is cleared when a player becomes coach, after their end-of-freezetime death, after round MVPs and at round end and start.
- A coach is moved to its team's side after halftime on every map. Before, this only happened on maps with a coach viewing-spawn file.
- 1v1 matches (`"game_mode": "1v1"`) now run in the wingman game mode (`game_mode 2`) instead of competitive.

# 1.0.9

#### October 16, 2026

- New "Restore Round..." in `.ma` under Match Control: pick the round to restore from a list (round, score, how long ago) instead of typing `!restore <round>`. With no live match, for example after a server crash, it lists the newest backups on disk, like `.backup`, and restores the whole match from the one you pick. Every pick asks for confirmation.
- The knife round can now be turned on or off from the server console or the game panel console with `css_knife`, `css_rk`, `css_kr`, `css_kniferound` or `css_roundknife`. Each call toggles it. Before, these commands did nothing outside the game.
- New `game_mode` key in match configs: `competitive`, `wingman`, `rush` or `1v1`. MatchZy switches the server to the right `game_mode` before the map loads (rush is `game_type 0` / `game_mode 6`, 1v1 runs in the competitive game mode). `"wingman": true` still works.
- Rush (3v3) matches go live with the new `live_rush.cfg`, based on Valve's rush rules: 15 rounds, no halftime, 40 second rounds, $10000 max money. A match config whose maps are all rush maps (`rush_001` and other `rush_` maps, `aim_rush`) is played as rush without setting `game_mode`. A pug on a server in `game_mode 6` or on a rush map also uses `live_rush.cfg`.
- 1v1 matches go live with the new `live_1v1.cfg`, with common 1on1 ladder rules: 24 rounds (MR12), $16000 max money, 10 second freeze time, 1:55 rounds, no short-handed bonus.
- Without `players_per_team` in the match config, the team size now follows the mode: 1 for 1v1, 2 for wingman, 3 for rush, 5 for competitive. Before, wingman matches defaulted to 5.
- `.matchsetup` asks for the game mode after the series. Rush offers only the rush maps from `matchzymaps.cfg` (or `rush_001` when there are none); the other modes leave rush maps out.
- New override files `live_rush_override.cfg` and `live_1v1_override.cfg` work like the other `_override` files.
- Fixed the CSTV bot being kicked when a match, scrim or hill went live while bots were still on the server (for example bots added with `bot_add`). The mode cfg's `bot_quota 0` removed the CSTV bot together with the other bots, and no demo was recorded. MatchZy now kicks the bots itself before the cfg runs.
- With `tv_enable 1`, MatchZy now checks that the CSTV bot is actually on the server before it sends `tv_record`. If the bot is missing, MatchZy restarts CSTV (`tv_enable 0` then `tv_enable 1`, needs `tv_enable_dynamic 1`) and records a few seconds later. If the bot is still missing, no `tv_record` is sent and the chat says the match is not being recorded.
- If the CSTV bot is kicked during a match, the demo so far is kept and a new demo starts once CSTV is back. Both files are uploaded at the end of the map.
- New `matchzy_series_end_shutdown_seconds` (default 0, off): closes the server (`quit`) this many seconds after a series ends, also after a forfeit, `.gg` or `get5_endmatch`. It first sends `server_shutdown` with reason `series_end` to the server's remote log URL and to the match's own, and waits for demo and backup uploads. A match loaded within the delay cancels the shutdown. Before, a forfeit put the server back in warmup and the players could ready up and play a match that sent no events.
- With `matchzy_kick_when_no_match_loaded` on, players still on the server when a series ends (also after a forfeit) are now kicked once the match is reset, unless the panel has loaded a new match by then. Admins stay. As in Get5, a match ended with `get5_endmatch` does not kick anyone. Before, only new connects were kicked, so the players left over could ready up and play a game no panel received.
- Fixed a possible server crash on the map change between maps of a series. The server's cfgs can restore `bot_quota` on every level load, so the engine added bots while the players were still reconnecting; on a full server the next bot crashed it. MatchZy now puts `bot_quota 0` in `csgo/cfg/gamemode_competitive_server.cfg` and `gamemode_competitive2v2_server.cfg` (the file is created when missing, the line is added when the file has no `bot_quota`; a different value set by you is kept and logged as a warning).
- Fixed the coach kill at the end of freezetime firing on the next map when the map changed during freezetime.
- Fixed no player stats being recorded in a game started without a loaded match while `matchzy_kick_when_no_match_loaded` was on. Every player on the server was dropped from the player list because there was no roster to find them on (log: `playerData is empty during a live round`).
- New `matchzy_forfeit_join_grace_seconds` (default 60): when the ready time of a loaded match runs out while a registered player of the team that is not ready has just joined, the forfeit waits up to this long so the player can pick a side and ready up. Each player gets it once per ready phase. Before, a player who connected 30 seconds before the deadline lost the series for their team while still choosing a side.
- The ready time reminders now name the registered players a team is still missing, for example `Herning: 4/5 players on the server. Missing: Mio0p.` A team that typed `.ready` while short-handed used to think it was ready.
- `.tech`, `.pause` and `.tac` in the ready phase of a loaded match now answer that pauses only work once the match is live, with the ready time left. They used to do nothing, and the ready time kept running.
- The delivery of `series_start`, `going_live`, `map_result`, `series_end`, `demo_upload_ended` and `server_shutdown` is now logged with the match id and HTTP status, also when it succeeds or when no remote log URL is set, so a missing result can be traced in the server log.
- Fixed no demos and no round backups being written on Windows servers. MatchZy passed `tv_record` and `mp_backup_round_file` a full path with a drive letter, which the engine rejects (`record D:/...: invalid path`). On Windows the path is now sent without the drive letter (`/Steam/.../csgo/...`), so demos and backups still land in `csgo/` and not in `csgo/addons/metamod/`. Linux servers keep the full path.
- Fixed the bomb sometimes dropping outside the map when a Terrorist coach was given it. The coach is killed at the end of freezetime to spectate, and the death dropped the bomb at the coach viewing spot. The bomb is now moved to a Terrorist player before the coach is killed.
- Fixed the bomb lost outside the map when a coach picked it up: a teammate dropped it during freezetime, the coach stood on it, and the freezetime kill dropped it at the coach viewing spot. A bomb a coach gets at spawn or picks up is passed straight to a random Terrorist player, while the coach is still alive, and a bomb a coach drops for any other reason (for example dying before freezetime ends, with the bomb falling out of the map) is given to a live Terrorist player. The round-start hand-off also retries for 3 seconds when no Terrorist player has spawned yet. In a match with a coach, a coach still holding the bomb is checked twice a second and the bomb passed to a random Terrorist player, and a dropped bomb that a Terrorist player stands on for 1.5 seconds without picking it up (visible but not collectable) is replaced by a new bomb in that player's hands.
- On load, MatchZy now removes settings it no longer has (for example `matchzy_random_spawns`) from an existing `config.cfg`. These lines printed "Unknown command" every time the file was run. Only the active setting line is removed: comments and commented-out settings stay, and settings MatchZy still uses are not changed.
- `.showspawns` now draws a box on the floor at each spawn with the spawn number above it, instead of a vertical beam. The box follows the floor (from the map's nav mesh) instead of the spawn point, which often sits a few units above the ground. The number is the one `.spawn`, `.ctspawn` and `.tspawn` take. The marker you aim at turns green and the center of the screen shows which spawn it is, so you can see what USE (E) will teleport you to before you press it. Aiming at the box or the number both work, and so does standing inside a box: USE then puts you exactly on that spawn, facing the spawn direction. To put a spawn on a key, bind the console command instead of a chat line: `bind F1 "css_spawn 1"`.
- New `.botshoot` in practice: bots shoot back. They stay on their spot, turn to the nearest enemy they can see and fire after `.botreactiontime` (0-1000 ms, default 500). Active smokes block their view. Bots lose their grenades while it is on.
- New `.startround` in practice: clears thrown utility, respawns dead players and bots, puts every player on a different random spawn of their side, puts the bots back on their spot with full health and freezes everyone for 5 seconds with a countdown.
- New `.botrespawn` (bots respawn after dying, on by default) and `.botlifereg` (bots heal back to 100 HP, off by default) in practice.
- New `.liferegon` (your own health regeneration) and `.allliferegon <true|false>` (everyone) in practice. Regeneration is on by default, as before; turn it off to be able to die against `.botshoot` bots.
- New bot spawn pools in practice: `.botspawn <name>` adds your spot to a pool, `.placebot <number> <name>` replaces the bots with bots on random spots of the pool, `.placenewbot` adds them to the current bots, `.listbotspawn` and `.delbotspawn` manage the pools. `.showbotspawn` shows the spots as green boxes; stand in one and press USE (E) to delete it. Pools are saved per map in `botspawns.json`.
- New `.kicklastbot`, `.botjigglerange <units>` and `.botjigglerandom` (only a random half of the bots jiggle) in practice.
- New `.slp`, `.tlp` and `.dlp` in practice: save, teleport to and delete your saved location. After a death you respawn at your saved location.
- New `matchzy_spawn_markers_enabled_default` (default false): shows the `.showspawns` markers automatically when practice starts.
- Fixed a server stutter of about 130 ms when MatchZy is reloaded (`css_plugins reload`) with players on the server. `config.cfg` now runs once the commands it calls are ready instead of right away.
- The server console no longer prints the startup lines about the round_start warm-up, the grenade functions, and the `css_map` command being left to CS2-SimpleAdmin.
- Dryrun rounds now use the map's normal competitive spawns, the same as a match round. Dryrun used to move players to random spawn points every round, including spawn points a match never uses (for example 10 instead of 5 on Dust2 T), and some players were not moved, which could leave two players on the same spawn.
- Fixed `.nobot` in practice starting an endless loop where a new bot joined every few seconds and was kicked again ("Kicking bot ... due to erroneous spawning").
- Fixed `.throw` and `.rethrow` (`.rt`) sending a grenade thrown while running or jumping to a different spot than the original throw. The rethrow now starts from the grenade's exact release point.
- The `.tac` hint printed when a match, scrim or hill goes live now shows the server's real tactical timeout settings (`mp_team_timeout_max` x `mp_team_timeout_time`) instead of a fixed "4 x 30 seconds". Scrim and hill, which use 3 x 31 seconds, showed the wrong numbers. With `mp_team_timeout_max 0` the hint says tactical pauses are off.
- `.tac` now tells the chat how many tactical timeouts the team has left.
- `.help` before a match goes live now lists the player commands (`.ready`, `.unready`, `.coach <side>`, `.tac`, `.tech`). The admin commands (`.start`, `.knife`, `.scrim` / `.playout`, `.endmatch`, `.match` in scrim mode) are only shown to admins; players used to see them without being able to use them. In a live match `.help` shows how many tactical timeouts your team has left.
- The chat hints on joining a team in warmup follow the same rule: players get `.ready` and `.help`, admins also get one line with the current mode and the commands to change it (in Match Mode `.scrim`, `.knife` with the knife round setting, `.prac`; in Scrim Mode `.match`, `.prac`). Before, every player was told to type `.scrim`, a scrim server suggested switching to Scrim, and the `.prac` / `.knife` hints went to every admin on the server each time someone joined.
- The CSTV demo now starts on the first round after the going-live restart, about a second after LIVE. Before, it usually started 8 seconds after LIVE, in the middle of the first freeze time.
- The chat now says "CSTV is recording this match." about 3 seconds after the recording starts (was "CSTV Recording..." after 6 seconds). When a map ends, the chat says the recording is finished, with the demo file name, and whether it will be uploaded. The same message is shown when the recording stops early: `.endmatch`, a reset, or a map change or reload during a match. The CSTV messages are now translated (English, Danish, Albanian).
- `.clear` and `.cleanup` in practice now also remove blood and bullet holes from the map for every player.
- Loading MatchZy while a map is running (`css_plugins load MatchZy`, as hosting panels do when switching modes) now registers the players who are already on the server. Before, the ready-up counted 0/0 and the match never started until players reconnected. `server_ready` is now also sent after such a load.
- Unloading MatchZy (`css_plugins unload`) cleans up after itself: warmup bots, the bot team and spawn/grenade markers are removed; after practice, cheats, buddha, infinite ammo, frozen bots, buy-anywhere, money, warmup, round time and team-damage settings are reset, so the next mode doesn't inherit them.
- Unloading during the ready phase (`matchzy_ready_hint_style` 1 or 2) no longer leaves the next mode in a paused warmup with 60-minute rounds.
- Unloading no longer freezes the server for up to 3 seconds while `server_shutdown` is sent.
- `.arc` draws at most 32 beam segments per grenade arc and keeps at most 256 arc beams on the map (oldest removed first), instead of one beam per tick of flight for every throw. Each beam is drawn by every client.
- `.shownades` markers are only sent to the players who turned them on (each player toggles them for themselves), and the lineup labels only within 1500 units. Before, one player's `.shownades` put a beam and a world-text label per lineup on every player's screen.
- During the ready phase with `matchzy_ready_hint_style` 1, the frozen 1:00 round timer is re-pinned about twice a second instead of on every tick, so clients no longer get a game rules update 64 times a second.
- `player_disconnect` is no longer sent for a player kicked on connect for not being in the match (or not on the whitelist), who never got a `player_connect`, nor for a player who leaves before Steam has authenticated them (it was sent with steamid `0`).
- New practice commands `.rec` and `.replay`: `.rec` records your movement and the grenades you throw (up to 60 seconds, `.rec` again stops), `.replay [t|ct]` lets a practice bot walk the last recording and throw the same grenades at the same moment, on the team you recorded on, or the one given. `.replay stop` stops it. The bot is removed when the replay ends or is stopped.
- `.replay` bots now crouch where you crouched, and draw the grenade shortly before each throw and switch back to their gun afterwards. The throw animation itself is not played.
- New `.replay loop` repeats the path until `.replay stop`. It can be combined with the team: `.replay ct loop`.
- New `.saverec <name>`, `.loadrec <name>`, `.listrec` and `.delrec <name>` in practice: keep recorded paths (with their grenades) per map, in `pathrecordings/<map>.json` in the MatchZy config folder. `.loadrec` makes the path your current one for `.replay`.
- New `.showrec` in practice: draws your current path on the map (white, blue where you crouched), with a green post at the start, a red one at the end and a post in the grenade color at every throw spot. Only you see it; `.showrec` again hides it.
- Fixed round backups not being written on servers where the game folder is reached through a different path than the one the engine runs from (for example a Docker host path): CS2 printed "Rejecting round backup file path" and wrote no round file, so `.restore` had nothing to load. The backup prefix and the demo path now use the game folder of the running server binary, and MatchZy reads the round files and demos back from that same folder.
- A live match with only a coach as human player (bots playing) no longer logs "[UpdatePlayerStats] Nothing to write" and a "no player stats collected" warning every round. Coaches get no stats row and bots are only recorded with `matchzy_stats_include_bots`, so nothing is logged for that case, and the empty database write is skipped. Real problems (empty or invalid player data) are logged once per map.
- CS2 now only writes and loads round backups when the server is started with `-allow_round_backup_files` (without it: "Round backup files are disabled" and every restore fails). MatchZy logs a warning when the launch option is missing, and `.restore` / the restore menu say so in chat instead of pausing the match and then failing.
- Removed the `[round_start perf]` log line.
- Practice now turns off cash awards (`mp_playercashawards 0`, `mp_teamcashawards 0`). A practice bot that was kicked or died on its own printed "+$300 for neutralizing an enemy" and "compensation for the suicide of" to the other team. The match, scrim and other mode cfgs turn them back on.
- A `.replay` bot that is dead when the replay starts is now waited for (up to 3 seconds, for `.botrespawn`) instead of ending the replay at once.
- `round_end` and `map_result` now fill `score_ct` and `score_t` on `team1` / `team2` with the rounds each team won on each side of the map. Both were always 0. The team objects also gain `side` (the side the team is on) and `starting_side` (the side it started the map on), `ct` or `t` as in Get5. Round backups keep the side scores, so they are right again after a restore.

# 1.0.8

#### October 6, 2026

- Killing a coach at the end of freeze time (or moving a coach back to their team) no longer gives money to the other team. A suicide in CS2 pays a random enemy the kill reward, and the coach removal counted as one.

# 1.0.7

#### October 5, 2026

- `matchzy_ready_per_team` in a loaded match now also waits for the team's registered players: a team is ready once N of its players typed `.ready` and all players in its roster (at most `players_per_team`) are on the server. Before, one `.ready` with `matchzy_ready_per_team 1` started the match while teammates were still missing. A team can still start without a missing player with `.forceready`. Pugs without a match config are unchanged.
- A team waiting for registered players is told in chat and on the ready panel how many are missing (for example `Team 3/4: 1 missing`), in every ready mode. The hint no longer suggests `.forceready`, which stays available but optional.

# 1.0.6

#### October 5, 2026

- With `matchzy_kick_when_no_match_loaded` on, a joining player no longer sees the mode hints (`.scrim`, `.prac`, `.knife`) in warmup, also before a match is loaded. Such a server only plays loaded matches.
- Shorter console output on load: one line with the MatchZy version, config folder, map count and admin count, and one with the database type, instead of a line per step. Warnings and errors are logged as before.
- When CS2MenuManager is not installed, the console now says that the in-game menus (`.matchadmin`, `.matchsetup`, ...) are off, instead of `[Menu] warmup skipped: FileNotFoundException`.

# 1.0.5

#### October 5, 2026

- The ready panel and the center ready text now say the short-handed team is still waiting for its missing players, or can use `.forceready` to start without them, instead of only telling them to type `.forceready`. If the missing player joins, `.ready` is enough as usual.

# 1.0.4

#### October 5, 2026

- Each mode now starts from MatchZy's built-in default for that mode, then runs your mode cfg and its `<mode>_override.cfg` as before. Settings your cfg leaves out (for example in an older `live.cfg`) no longer keep the value from the previous mode. Before, `mp_weapons_allow_typecount 0` in `warmup_override.cfg` carried into a `live.cfg` without that line, and nobody could buy in the match. Values set in your cfgs and overrides still win. Applies to warmup, knife, live, live_wingman, scrim, hill, dryrun and sleep; not to practice mode. Server-level settings (`sv_hibernate_when_empty`, `tv_relayvoice`, `sv_lan`, `sv_pure`, `sv_steamgroup_exclusive`, `sv_kick_ban_duration`, `sv_competitive_minspec`, `mp_logdetail`) are not filled in, so your server.cfg values stay. If you left a setting out of a mode cfg on purpose to keep an earlier value, set it in that mode's override.
- The match config `cvars` are now applied after every mode cfg, also in warmup and the knife round, so they always win over the mode cfg and its override. Before, warmup.cfg and knife.cfg could overwrite them until the match went live.
- `player_connect` is now also sent for players who join while a match load is changing the map.
- 4v5 in loaded matches: a team whose roster in the match config lists fewer players than `players_per_team` now readies up with that many. A team registered with 4 players is ready once those 4 have typed `.ready`, without `.forceready`; a team of 5 still needs all 5. Coaches listed as players do not count; open (`"any"`) and bot rosters are unchanged.
- New `matchzy_forceready_max_missing` (default `1`): `.forceready` needs at least `players_per_team` minus this many players, so by default a team may be at most one player short (4 in a 5v5). `min_players_to_ready` in the match config can only make it stricter; before, a match config with `min_players_to_ready 1` (common in panels) let a single player force-start the match. `-1` keeps the old rule (only `min_players_to_ready`).
- A team that is waiting for a registered player who has not joined, but has enough players for `.forceready`, is told in chat and on the ready panel how many are missing and that `.forceready` starts without them.
- The ready panel (`matchzy_ready_hint_style 1`) in a loaded match now counts towards what the teams need (for example `7 / 9` in a 4v5) and shows ready / needed per side, instead of using `matchzy_minimum_ready_required`.
- With `matchzy_team_clantag_enabled` turned off during a live match, team tags are removed at each player's next spawn.

# 1.0.3

#### October 4, 2026

- A short-handed team (for example 4 players in a 5v5 match) can start with `.forceready` again when the match config has no `min_players_to_ready`. MatchZy used `matchzy_minimum_ready_required` (default 10, a pug's total over both teams) as the per-team minimum, so `.forceready` asked for 10 players. The default is now 1, as in Get5. A `min_players_to_ready` in the match config works as before.
- Join ready mode (`matchzy_ready_mode 1`) without `min_players_to_ready` in the match config waits for `players_per_team` players per team.

# 1.0.2

#### October 4, 2026

- Workshop servers no longer crash at match end. A server started with `+host_workshop_map <id>` and/or `+host_workshop_collection <id>` and no `+map <name>` is detected as a workshop server. A plain `changelevel <name>` for a workshop map looked for `maps/<name>.vpk`, failed to mount it with players connected, and crashed the server (`~CServerChangelevelState with non empty m_Clients`).
- Every map change MatchZy makes (map rotation, `.map`, match load, veto, backup restore, map reload) now uses `host_workshop_map <id>` for workshop maps, `ds_workshop_changelevel <name>` for collection maps and `changelevel` only for maps in the server's `maps/` folder. The boot map is linked to its `+host_workshop_map` id.
- A console `changelevel` / `map` for a workshop map from the engine or another plugin is replaced with the workshop command, or blocked when the map cannot be loaded.
- With auto changelevel disabled, a workshop server sets `mp_match_end_restart 1` at series end so the engine restarts the map instead of changing level by name.
- Match config, veto, backup and map rotation entries in workshop form (`workshop/<id>`, `<id>`) now count as the current map when that workshop map is loaded, so no needless map change.
- `.map` takes an unknown collection map only as `ws:<name>`; workshop ids must be digits only.
- A backup for a workshop map whose id is not known is refused instead of leaving a restore pending for the wrong map.

# 1.0.1

#### October 4, 2026

- New `matchzy_team_clantag_enabled` (default `false`): while the match is live, players get their team's `tag` from the match config (`team1.tag` / `team2.tag`) as their scoreboard clan tag. Coaches keep their coach tag. The tag is reapplied on spawn and team change.
- New optional `tag` field for `team1` / `team2` in the match config.
- No `[READY]` / `[UNREADY]` clan tags in join ready mode (`matchzy_ready_mode 1`), where nobody types `.ready` and every player showed `[UNREADY]` for the whole warmup.

# 1.0.0

#### October 3, 2026

- New `player_connect` event: sent when a player joins a loaded match (and again after each map change) with the player and their IP address without the port. Players kicked for not being in the match are not sent.
- New `player_say` event: sent for every chat line (`say` and `say_team`, chat commands included) while a match is loaded, with the message as typed. `round_number` is `-1` while the match is not live. A command that ends the match, such as `.stopmatch`, is still sent to that match's URL.
- `{TEAM1}` and `{TEAM2}` in `matchzy_hostname_format` and `matchzy_match_start_message` now keep the spaces in team names (`Team Name` instead of `Team_Name`). Demo file names still use `_`.
- Coaches are no longer listed among the players who are not ready (they never counted towards the ready-up).

# 0.8.99

#### October 3, 2026

- New `.friendlyfire` (also `.ffire`, and `.ff` outside practice mode): admins turn friendly fire on or off for the coming match, scrim or hill before it starts, like `.knife` for the knife round. It is applied on top of live.cfg / scrim.cfg / hill.cfg and the match config on every map of the series, and cleared when the match is reset. In practice mode `.ff` is still fast-forward.

# 0.8.98

#### October 3, 2026

- New `matchzy_empty_shutdown_seconds` (default `0`, off): closes the server with `quit` once it has had no players for that many seconds. Bots and CSTV do not count, players reconnecting during a map change do, and the count also runs from server start, so a server nobody joins is closed too. Before quitting, MatchZy sends the `server_shutdown` event with `reason` `empty` and `empty_seconds`, and it waits while a demo or round backup upload is still running. Can be set per match in the match config's `cvars`.

# 0.8.97

#### October 3, 2026

- New setting names `matchzy_max_tech_pauses` and `matchzy_tech_pause_time`: they set `matchzy_max_tech_pauses_allowed` / `matchzy_tech_pause_duration` and switch to Get5 pause rules, like `get5_max_tech_pauses` / `get5_tech_pause_time`. `get5_allow_technical_pause` sets `matchzy_enable_tech_pause`. All three also work in a match config's `cvars` block.

# 0.8.96

#### October 3, 2026

- Ready-up time limit, Get5 style: `get5_time_to_start` / `matchzy_time_to_start` set `matchzy_forfeit_ready_timeout`, and the new `matchzy_forfeit_veto_ready_timeout` (`get5_time_to_start_veto`) sets a separate limit for the ready-up before the map veto (default `-1`, same as the map).
- New `.addreadytime <seconds>` (also `matchzy_add_ready_time` / `get5_add_ready_time`) gives the teams more time to ready up, at most the full time.
- When neither team is ready in time the series now ends in a tie (`series_end` with no winner), as in Get5, instead of being cancelled.
- The ready-up time limit reminders follow Get5: every minute, every 30 seconds in the last five minutes, and at 10 seconds. The clock does not run while a round restore is waiting for the teams.
- New join ready mode `matchzy_ready_mode 1`: in a loaded match a team is ready once `min_players_to_ready` of its players are on its side, and the match starts `matchzy_join_start_delay` (default 10) seconds after everyone has joined.
- New `matchzy_tech_pause_mode 1` for Get5 technical pause rules: a pause counts once it takes effect in freeze time, the pausing team can cancel it before then, it never ends on its own, and once it has lasted `matchzy_tech_pause_duration` seconds either team can `.unpause`. A countdown is shown in the center of the screen. `get5_max_tech_pauses` and `get5_tech_pause_time` set the limits and switch to this mode. The default (`0`) keeps the current behavior.
- Technical pauses used are saved in round backups. Restoring a backup of another map or match (for example after a server crash) brings back its counts; restoring a round of the current map keeps the pauses already used.
- The default config.cfg is reorganized into sections with shorter, corrected descriptions, and now also lists `matchzy_prac_disable_magazine_drop`, `matchzy_grenadelibrary_labels`, `matchzy_grenadelibrary_label_scale` and `matchzy_botjiggle_range`. Setting names and defaults are unchanged, and existing config.cfg files are not rewritten (compare with `defaults/config.cfg`).
- `matchzy_chat_prefix` with an empty value now falls back to the green `[MatchZy]` prefix, the same as the config.cfg default.
- Fixed a possible server crash after a map change when `.shownades` markers, `.showspawns` markers or `.landmarker` beams were active (the plugin kept using the previous map's entities).
- Delayed rethrows (`.delay` with `.rt` / `.throw`) no longer fire after practice has ended or the map has changed.
- Leaving practice now turns off all-talk, `buddha` and impact markers, which carried over into a dry run or warmup. dryrun.cfg also sets `sv_full_alltalk 0`.
- A practice bot kicked by the console or another plugin no longer keeps a bot slot reserved (the server kept adding and kicking a replacement bot).
- After a map veto that changes map, the match can no longer start on the old map before the map change (possible with join ready mode or a quick `.ready`).
- A surrender vote (`css_gg`) from one team no longer stops the other team's vote from expiring.
- Auto-pause: a long `matchzy_autopause_resume_delay` no longer schedules several resumes, and the match is not resumed when a player dropped again during the delay.
- `css_unpause` from the server console now unpauses the match.
- `.matchsetup` no longer replaces a match another admin or a panel loaded while the wizard was open.
- A match start that was stopped while the database was still being set up no longer goes ahead later, and its database row is closed.
- Removing a retired setting from config.cfg no longer removes a commented-out setting right above it.
- Player names ending in a backslash no longer break the forced player names file.
- MySQL passwords containing `;` work.
- In the Get5 event format, `game_unpaused` is sent when the pause after a round restore ends on its own, `player_disconnect` and `round_start` are never dropped while the receiver is unreachable, and `freezetime_end` counts and lists bots.
- The built-in warmup settings (used when warmup.cfg is missing) now match warmup.cfg (free armor, CSTV voice relay).
- Albanian practice messages and a Danish coach message that were still in English are translated.
- `.loadbotpos` without a name spawns every saved bot again, one after the other (only one bot appeared).
- The `.nades` menu also lists the shared lineups added with `.libadd`, marked (G).
- `.autopause` takes effect immediately: turning it on during a live map starts the check, turning it off ends an auto-pause in progress.
- scrim.cfg, hill.cfg and knife.cfg now set `sv_deadtalk 1` like live.cfg, so dead players can talk to their living teammates in scrims too. Existing cfg files are not rewritten.

# 0.8.95

#### October 3, 2026

- Live events now use Get5's event format by default (new `matchzy_events_format`, default `get5`). `player_death`, `bomb_planted`, `bomb_defused`, `bomb_exploded` and `grenade_thrown` match Get5's schema (nested `player` / `attacker` / `assist` and `weapon` objects, `round_time`, Get5 field names), pauses are sent as `game_paused` / `game_unpaused`, and MatchZy's own live events (`player_kill`, `player_hurt`, `player_blinded`, `grenade_detonated`, `bomb_pickup`, `bomb_dropped`, `freezetime_end`) use the same objects. If your receiver reads the old flat fields (`killer_name`, `victim_steamid`, ...), set `matchzy_events_format legacy` to keep the old format.
- Get5 format: `player_disconnect` sends a Get5 `player` object, and the new `backup_loaded` event (`round_number`, `filename`) is sent when a round backup is restored, followed by that round's `round_start`. The pause after a restore is sent as `game_paused` with `pause_type` `backup`, `.pause` is reported as `technical`, `weapon.id` is SourceMod's weapon ID as Get5 sends it (G5API stores it), and `round_end`'s `round_number` is the rounds played when the round started, as in Get5.
- Loading a match clears ready flags and force-ready from before the load and unpauses the game, as in Get5 (on the same map they used to carry over).
- `round_end` now reports `round_time` (milliseconds since freeze time ended) instead of always 0.
- New optional per-mode override files: `warmup_override.cfg`, `knife_override.cfg`, `live_override.cfg`, `live_wingman_override.cfg`, `scrim_override.cfg`, `hill_override.cfg`, `prac_override.cfg`, `dryrun_override.cfg` and `sleep_override.cfg` in `cfg/MatchZy/`. Each runs right after its mode cfg, so a server can change a few settings without editing the mode cfg itself. MatchZy never ships, creates or changes these files, so they survive every update. Settings from a loaded match config still apply on top.
- The default warmup.cfg is back to normal CS2 warmup values: `mp_respawn_immunitytime 0`, `mp_weapons_allow_typecount -1` (no purchase limit) and `ammo_grenade_limit_flashbang 2`. Existing warmup.cfg files are not rewritten. If you installed 0.8.94 fresh and want the normal values, compare your warmup.cfg with `cfg/MatchZy/defaults/warmup.cfg`. To keep the 0.8.94 values (5 s spawn protection, no flashbangs), put them in `warmup_override.cfg`.
- Added `mikzy_version` and `css_mikzy_version` as aliases for `matchzy_version`.
- Coach scoreboard tags (`[TEAM COACH]`) now show up and stay: they were sent without a network update, replaced by `[UNREADY]` within a second during warmup, and removed when the match went live.
- Practice commands (`.spawn`, `.bot`, `.break`, `.savepos` and the rest) now reply "Practice mode is not active!" outside practice instead of doing nothing.
- Less work on the game thread: the ready panel and the scoreboard ready tags only update when something changed, the `.shownades` marker check only runs while markers are shown, `whitelist.cfg` is only re-read when the file changes, and the hostname is only set again when it differs.
- `.forceready` now works with `matchzy_ready_per_team`: a force-readied side counts as ready even with fewer than N players, so a short-handed team can start the match and is no longer at risk of the forfeit timer.
- `.readycheck` with `matchzy_ready_per_team` counts at most N ready players per side, so it no longer reports "waiting for 0" while one side still has nobody ready.
- `matchzy_ready_hint_style 2` with `matchzy_ready_per_team`: the chat reminder only lists players on sides that are not ready yet, and shows the per-team minimum instead of `matchzy_minimum_ready_required`.
- dryrun.cfg now sets `mp_weapons_allow_typecount 5`, so a dry run started from warmup no longer keeps the warmup purchase limit.
- prac.cfg now sets `mp_respawn_immunitytime 0`, so practice started from warmup no longer gives 5 seconds of spawn protection (grenade damage on freshly spawned players and bots works again). Existing cfg files are not rewritten: add the line to your own dryrun.cfg and prac.cfg, or compare with `cfg/MatchZy/defaults/`.
- When a live, scrim or hill cfg file is missing, the built-in fallback settings now show the round timer again (`sv_hide_roundtime_until_seconds 0`).
- The `map_change` event is no longer sent at server start for the boot map (it had an empty `map_name` and arrived before `server_ready`).
- The first `.rt` / `.throw` after a server start no longer stalls the server while the rethrow code is compiled.

# 0.8.94

#### October 2, 2026

- `matchzy_minimum_ready_required` defaults to 10 again (was 2). Existing config.cfg files keep their value.
- The reference copies of the default cfgs and `database.json.example` moved from `addons/counterstrikesharp/plugins/MatchZy/defaults/` to `cfg/MatchZy/defaults/` (in the folder your server uses, `matchzy` or `MatchZy`). MatchZy rewrites them on every load, with a README.txt that explains how to use them. They are never executed. The old `plugins/MatchZy/defaults/` folder can be deleted.
- New convar `matchzy_ready_per_team` (default 0, off): a team is ready once that many of its players have typed `.ready`, and the match starts when both teams are ready. `1` means one player from CT and one from T. Works for pugs and loaded matches; in a loaded match it replaces the rule that every player must ready up.
- warmup.cfg: `mp_respawn_immunitytime 5`, `mp_weapons_allow_typecount 0` and `ammo_grenade_limit_flashbang 0` (no flashbangs in warmup) and `sv_hide_roundtime_until_seconds 1`, which hides the top timer during warmup. The live configs set it back to 0.
- `matchzy_ready_hint_style 2` now removes the native "Warmup" label in the middle of the screen, the same way style 1 does (the ready phase runs as a warmup that never ends, with respawns), without showing the HTML panel. The chat reminder is unchanged. live_wingman.cfg, scrim.cfg and hill.cfg now set `mp_weapons_allow_typecount 5` and scrim.cfg / hill.cfg set `mp_respawn_immunitytime 0`, so the warmup values never carry into a live game. Existing cfg files are not rewritten.
- Practice: the grenade rethrow functions are resolved when practice starts, so the first `.rt` / `.throw` of each grenade type no longer stalls the server. A rethrow that takes unusually long is logged.
- Shorter server-frame stall when config.cfg is executed at plugin load: its `matchzy_*` / `get5_*` command handlers are prepared in the background first.
- No more `[ResetMatch - FATAL] [ERROR]: Global Variables not initialized yet` at server start (the map-end reset now waits until the server has loaded a map), and the repeated `[AutoStart] skipped` log lines are gone.

# 0.8.93

#### October 1, 2026

- New remote log events `server_ready` (plugins loaded and `config.cfg` applied), `map_change` (before a map change, with the target map when a map command requested it) and `server_shutdown` (`quit`, `_restart`, fatal error or plugin unload). They are sent with or without a loaded match.
- Fixed a server crash in practice when switching from `.spec` back to `.t` or `.ct`: the Linux signature for the engine team-join handler matched the wrong function since CS2 build 14182 and is updated in `gamedata/matchzy.json`.
- Security: a match config's `cvars` block (and a backup that carries it) can now only set real convars and MatchZy/Get5 settings. Action commands such as `matchzy_loadmatch_url`, `matchzy_loadbackup` and `get5_endmatch`, and `matchzy_everyone_is_admin`, are ignored and logged. `matchzy_demo_path` and `matchzy_demo_name_format` must be relative paths without `..`.
- Security: team names, tags and flags loaded from a round backup are cleaned the same way as match config team names.
- Match configs with `1` / `0` for `skip_veto`, `clinch_series` or `wingman` are accepted (they were refused as "should be a boolean").
- `get5_endmatch` / `.forceend` after a series has ended now replies that the series is over, instead of sending a second `series_end` and overwriting the winner in the database. Ending a series between two maps no longer writes a result for the next, unplayed map.
- Bots are kicked one by one by user id instead of with `bot_kick` (warmup bots, bot teams, map changes, the warmup fallback config), so the CSTV bot is never kicked with them.
- A round restore that is refused because the backup has no usable round data no longer changes the running match first (match id, teams, sides, timeouts). A queued restore that is refused when the match goes live now starts the match normally instead of leaving the server in warmup.
- Chat commands that take an argument (`.map`, `.ban`, `.pick`, `.spawn`, `.sp`, `.team1`, `.back`, ...) only run when the command word matches exactly, so `.mapx` no longer runs `.map` and `.spec x` no longer runs `.spawn`.
- A series is clinched once the trailing team can no longer catch up, so drawn maps are counted (a BO5 at 2-0 with two draws no longer plays a fifth map).
- `get5_endmatch team1|team2` / `.forceend team1|team2` during a live map now sends `map_result` for that map (won by the named team) before `series_end`.
- Veto: a captain who changes team is replaced by a teammate (the veto hung waiting for them), and a captain who left during the veto countdown is replaced instead of aborting the veto.
- Match config `cvars` that set an on/off or number MatchZy setting such as `matchzy_enable_tech_pause` or `matchzy_tech_pause_duration` now take effect (they were rejected as "can't be converted") and are restored at series end.
- Changed convars are restored as `1`/`0` instead of `True`/`False` and with a `.` decimal separator on every server locale. 64-bit float convars are read correctly.
- Match load URLs are logged and shown without their query string or credentials.
- The series score is still written to the database when the map row update fails.
- Practice: `.savenade` and `.importnade` save positions with a `.` decimal separator on every server locale; lineups saved with `,` still load. A lineup with an invalid position is refused with a message instead of an error. `.importnade` no longer turns `1,5` into `15`.
- Practice: `.last`, `.loadpos` and `.loadnade` no longer move dead players or spectators.
- Practice: `.fas` no longer adds a death to the players it moves to spectator.
- Practice: ending practice during `.ff` resets the timescale and unfreezes players right away.
- Team names with spaces are shown in full on the scoreboard (`mp_teamname_1` / `mp_teamname_2` are now quoted).
- Demo and round backup paths are always quoted, so they also work on Windows servers. `tv_record_immediate 1` is only sent when the server has that convar.
- SQLite databases use WAL mode, so overlapping writes at the end of a map wait less for the file lock. Back up `matchzy.db` together with its `-wal` and `-shm` files.
- A restore requested during warmup now only says that it is queued (it used to print "Backup file loaded successfully" first).
- Practice: if a grenade signature in `gamedata/matchzy.json` resolves to an empty address, `.rethrow` / `.throwindex` use the entity fallback instead of failing with "Invalid function pointer".
- Practice: the server log says why a thrown grenade was not recorded.
- The release zip no longer contains anything under `cfg/`, so extracting an update never overwrites your `cfg/MatchZy/` files and no longer creates a second `cfg/MatchZy/` folder on servers that use `cfg/matchzy/`. MatchZy writes any missing cfg on load. Reference copies of the current defaults are in `addons/counterstrikesharp/plugins/MatchZy/defaults/`.
- The default cfgs written on a fresh install are now the same files the release zip used to ship. The plugin's built-in copies had drifted from them (for example `mp_match_end_changelevel`, `mp_round_restart_delay`, `mp_win_panel_display_time`). Existing cfg files are not changed.
- `admins.json`: every listed SteamID64 is a full MatchZy admin again. The value is free text (for example the player's name) and is no longer read as admin flags; use CounterStrikeSharp's own admin system for limited admins.
- A remote log URL or header set in a match config's `cvars` now only applies to that match. The next match goes back to the server's own `matchzy_remote_log_url` settings instead of keeping the previous match's URL. `series_end` and `match_cancelled` still go to the URL of the match they belong to.
- Events are sent with a 60 second timeout instead of 10 seconds, and a failed send names the event and host in the log.
- Loading a match config with a `matchid` that was already used reopens that match in the database: the match row's end time and winner are cleared when its first map starts, and a replayed map's result is cleared when it starts again.
- Stability: dropped grenades cleared after a practice `.t` / `.ct` switch, and the pawn of a player who leaves practice, are now removed with the engine's Kill input instead of being freed directly (the "WriteEnterPVS: GetEntServerClass failed" crash class).
- Stability: moving a player to spectator (`.spec`, `.fas`, players outside a loaded match) waits until the player is actually dead before changing team, also for a player who cannot take damage. Changing team on a living player can crash the server.
- Stability: the veto no longer moves spectators onto a team with a plain team switch (which left them stuck observing), and a spectator joining a team is never respawned when the server's team-join signature is missing.
- Stability: `.coachtest` no longer strips weapons inside the chat command handler.
- A match that failed to start (an error during the knife or go-live setup) no longer blocks every later ready-up until a map change.
- A matchid allocated after the match was stopped or replaced is discarded instead of being given to the next match.
- Live events read their target URL and match id when the event happens, not later on a background thread, so an event sent while a match resets is no longer lost or sent to the wrong place.
- `.unpause` (both teams) or an admin unpause now ends an auto-pause even when a team is still short: the match plays on, and only a further drop in players pauses it again. Before, the match paused again within 10 seconds.
- A round restore that has to set the round up again (a restore queued in warmup, or after a crash) now records a demo, and a scrim or hill game is restored as a scrim or hill game instead of a match.
- A restore that needs another map no longer loses the match when it was started with `.match` instead of a match config.
- A map change from outside MatchZy in the middle of a loaded match now sends `match_cancelled` with reason `map_changed` and closes the match in the database.
- A force-ready only lasts for the ready phase it was given in (it carried over to the next map and after the veto).
- Forfeits, `.ffw` walkovers and `.gg` surrenders now stop and upload the demo, send `map_result` for the map in progress before `series_end`, and write the real map score (a score of 16 was written before, wrong for MR12). All of them give the winner the series.
- A second end-of-map event can no longer count the same map twice in the series score.
- `get5_status` can report `pending_restore`.
- The stats export JSON names no winner for a drawn map (it named team2).
- Performance: coach matches no longer scan the whole entity list once per player at every round start (the spawn points are cached per map), `.autoclear` scans once per grenade instead of six times, bomb defuse and explode events reuse the site found at the plant, the whitelist file is only read when the whitelist is on, and chat from spectators during match setup no longer rebuilds the player list.
- Practice: `.ln` and the nades menu load the lineup you picked. A shared lineup in the menu, `.ln #N`, or a name with a typo used to load your own closest-named lineup instead; a name that matches nothing now says so.
- Practice: `.delbotpos` only deletes a saved bot position with exactly that name (a typo deleted another one). `.loadbotpos` no longer loads an unrelated position for a typo.
- Practice: `.exitdry` only works during a dryrun (in practice it restarted the game). Starting `.dry` from practice turns off the practice markers, impacts and grenade preview first, and leaving practice stops `.botjiggle`.
- Practice: a delayed rethrow no longer fails when the player left during the delay.
- Practice: `.ln` always replies, also when savednades.json cannot be read.
- Help texts: `.ff` skips 10 seconds, `.crouchbot` adds a crouching bot, `.importnade` has no `.in` chat alias, and non-admins are no longer pointed to `.mhelp`.
- The technical pause "not enabled" message showed a raw translation key.
- The admin and match setup menu titles no longer contain the chat prefix's colour codes.
- New `matchzy_ready_hint_style 2`: no center text during the ready phase. Instead, like upstream MatchZy, the chat lists the players who are not ready every `matchzy_chat_messages_timer_delay` seconds (in each player's language). Styles 0 and 1 are unchanged.
- `.coach` only works in warmup and during freeze time. Becoming a coach in the middle of a live round left the team a player short for the rest of the round.
- Practice: `.rs`, `.grt` and `.fas` are admin commands now (they affect every player on the server).
- Live events are sent through one queue in the order they happened, so a receiver no longer gets `round_end` after `map_result` or `match_unpaused` before `match_paused`. `series_end` no longer waits a fixed half second. When the receiver keeps failing, the high-volume live events (kills, damage, grenades, ...) are dropped for 30 seconds at a time so they cannot hold up match events; live events give up after 10 seconds, match events after 60.
- Advanced stats (rating, KAST, opening duels, trades, clutches) are stored in each round backup and put back on a round restore, so the rounds that are replayed are no longer counted twice.
- An auto-pause that both teams agreed to play through stays lifted after halftime (the agreed player counts followed the side, not the team).
- `.t` / `.ct` while still in the team menu asks the player to pick a team first instead of forcing the join.
- A queued restore from a `.match` game is dropped when the server switches to practice or sleep.
- Translations: about 250 chat messages that were English-only (coach, practice, pauses, backups, forfeits, `.gg`, `.ffw`, admin replies and more) are now in the language files, with Danish and Albanian translations. Messages sent to one player use that player's language instead of the server's. The ready-phase center hint (classic style) and the "not ready" list are shown in each player's own language too. Practice toggles such as `.god`, `.impacts` and `.traj` now say On/Off instead of True/False.

# 0.8.92

#### October 1, 2026

- Fixed round backup files (`matchzy_<matchid>_<map>_roundNN.txt`) being written to `csgo/addons/metamod/` instead of `csgo/` on Metamod servers since the September 22 CS2 update. Backups were saved without round data, so `.stop` and `.restore` had nothing to load.

# 0.8.91

#### September 29, 2026

- New `matchzy_coach_listed_only` (default false): in a match loaded from a match config, only the SteamIDs in a team's `"coaches"` list may coach that team, and a team without a list has no coach. Use `matchzy_coach_enabled false` to turn coaching off completely.
- The coaching docs now list who can coach in each case (no match loaded, match config with and without a `coaches` list, admins, coaching disabled) with a full match config example.

# 0.8.90

#### September 29, 2026

- Fixed a server crash about one second after a player connected to a server with a loaded match (0.8.88 and 0.8.89). The automatic team placement on connect forced the engine's team join on a player who was still in the team menu. Players now pick a team from the menu again, as before 0.8.88; the roster lock still only lets them join their own team, and a player who ends up on the wrong side, is off the roster or is a substitute on a full side is still moved.
- New `matchzy_loaded_match_hide_mode_hints` (default true): in a match loaded from a match config (JSON file, URL or `.matchsetup`), a joining player only sees "Please type .ready to ready up!". The mode hints (.scrim, .prac, .knife) and the admin help line are not shown, since they do not apply to a loaded match. Set it to false to show them as before.

# 0.8.89

#### September 29, 2026

- Tactical timeouts in overtime: live.cfg now sets `mp_team_timeout_ot_add_once 1`, `mp_team_timeout_ot_add_each 0` and `mp_team_timeout_ot_max 5`, so each team gets one extra tactical timeout (`.tac`) when the match goes to overtime. The old live.cfg had no `mp_team_timeout_ot_add_once`, so a team that had used its timeouts in regulation had none in overtime. `mp_team_timeout_max` is now 4 (was 3). These are only defaults: both config.cfg and live.cfg can be edited to your needs. Set the timeouts in `cfg/MatchZy/live.cfg` (it runs when the match goes live, so the same lines in config.cfg would be overridden), or per match in the match config's `cvars` block. Note that live.cfg is part of the release zip, so extracting an update over the server replaces it; keep a copy of your edits (config.cfg is never replaced).
- New `matchzy_overtime_pauses_per_team` (default 1, 0 = no limit): how many times each team may use `.pause` in each overtime period. Admin pauses are not counted; regulation is unchanged. Chat announces the overtime allowance when overtime starts. Change it to your needs in config.cfg.
- `.pause` no longer requires tech pauses to be enabled. It was refused whenever `matchzy_enable_tech_pause` was false.

# 0.8.88

#### September 29, 2026

- Fixed a knife round being played although the match config sets the side (`"map_sides": ["team1_ct"]` and similar). Every player who connected during warmup switched the knife round back on. The same reset also undid `.scrim` / `.hill` (no knife) and an admin's `.knife off`, and `matchzy_knife_enabled_default false` was lost after the first match reset. In a loaded match `map_sides` now always decides.
- Players in a loaded match are put on their team automatically when they connect (no team menu), listed spectators on Spectator, and anyone not in the match on Spectator. Players already on the server when a match is loaded are moved to their team as well. A player the game auto-assigned to the wrong team, or who came from Spectator, is moved back too; before, only a player with a live body was corrected, so someone could end up on (and coach) the other team.
- `players_per_team` is enforced when players join: substitutes listed in a roster wait on Spectator while their side is full. Side swaps (halftime, knife switch) are not affected.
- After a veto that keeps the current map, and after every map change of a loaded match, players are moved to the sides of that map.
- `.coach` without a `coaches` list now requires the player to be on that team's roster. A player not in the match (for example an admin exempt from the kick) could coach either team.
- `get5_endmatch` / `.forceend` / `!forceend` now follow Get5: without an argument they cancel the match (in any state, including warmup and veto), with `team1` or `team2` that team wins the series. They used to do nothing outside a live map and, mid-map, score the map for the team ahead and move a series on.
- A stopped or cancelled match sends `match_cancelled` and closes its database row also when it is stopped before going live (warmup, veto, knife, between maps).
- A database outage at ready-up no longer replaces the match id with -1 (which silenced every event for the map).
- The veto no longer hangs when a captain leaves: a teammate takes over, or the veto is aborted when the team is empty.
- `skip_veto` now defaults to false like Get5: a map pool larger than `num_maps` is vetoed unless `"skip_veto": true` is set. A pool of exactly `num_maps` maps is played in order as before. The Get5 keys `side_type` (standard, always_knife, never_knife, random) and `veto_first` (team1, team2, random) are now read. `skip_veto`, `clinch_series` and `wingman` accept 1/0 as well as true/false.
- Match config `cvars` are applied before the live restart, so round 1 already uses them, and `mp_overtime_enable` / `mp_match_can_clinch` from the match config are no longer overwritten by the live.cfg values.
- `matchzy_remote_backup_url` (`get5_remote_backup_url`) now uploads every round backup (with the Get5 headers). The setting was read but never used.
- Surrender (`!gg`) needs votes from the players on the team (all but one), not from `min_players_to_ready`: with `min_players_to_ready 1` one player could surrender. It is not available in a multi-map series (it would end the whole series), coaches cannot vote, and votes reset at halftime and on a new match.
- `series_end` is sent after `map_result` has been delivered. `map_picked` and `side_picked` use a 0-based `map_number` like the other events. `get5_status` reports side as `ct`/`t` and ready state and connected players per team.
- Pause and unpause messages name the right team after halftime.
- The previous match's veto no longer decides who starts the next veto.
- Security: entries in the match config `cvars` block must be a real convar or a `matchzy_` / `get5_` setting with a plain value; anything else (e.g. `quit`, or a value with a quote or `;`) is ignored and logged. `rcon_password` cannot be set from a match config. Map names from a match config, veto, backup or `.map` may only contain letters, digits and `_ - . / :`. Match config loads that fail (invalid JSON, `num_maps` below 1, a team without a name, a non-numeric `matchid`) are refused and reset cleanly. The load URL's auth header value, the match config body and presigned demo upload URLs are no longer written to the log.
- MatchZy's own `admins.json` now honors flags in its value: a value such as `"@css/chat"` grants only the commands that accept that flag. An empty value or text without flags (for example the player's name) keeps full admin, as before.
- MatchZy settings set in a match config's `cvars` block (for example `matchzy_kick_when_no_match_loaded`, `matchzy_knife_enabled_default`, demo and backup upload settings) are restored at series end like the other cvars; they used to stay on the server. The remote log settings are kept so `series_end` still reaches the match's URL. A stopped or cancelled match now restores its `cvars` too.
- New `matchzy_forfeit_ready_timeout` (default 0 = off): in a loaded match, a team that is not ready this many seconds after the ready phase of a map began forfeits the series; if neither team is ready the match is cancelled (`match_cancelled` with reason `no_show`). Reminders are printed at 5, 2 and 1 minute(s) and 30 seconds.
- New `matchzy_forfeit_leave_timeout` (default 0 = off): in a loaded match, a team with no players left on its side for this many seconds during a live map forfeits the series.
- New `matchzy_veto_step_timeout` (default 0 = off): seconds a veto captain has for each ban, pick or side choice before it is made at random (a random map, or CT for a side).
- New `knife_won` event (Get5 format: `team`, `side`, `swapped`) when the knife winner has chosen a side.
- The `1k` stat (rounds with exactly one kill) is filled in the stats events.
- `.importnade` refuses codes with invalid numbers, and imported lineups load as smokes instead of failing.
- `.matchsetup`: a stale menu of an admin whose wizard was taken over can no longer change or cancel the new admin's setup.
- Fixed `.t` / `.ct` from spectator in practice falling back to the old behavior (player left dead with a team-menu hint). The gamedata key had been renamed to `CBasePlayerController_HandleCommand_JoinTeam` in `gamedata/matchzy.json` while the plugin still looked up `CCSPlayerController_HandleCommandJoinTeam`. Both names are now accepted.
- Match configs that list team `"players"` as an array of SteamID64s are accepted again (as strings or as plain numbers). The load check only allowed the object form. Adding a player to an array roster with `matchzy_addplayer` now stores the SteamID instead of the name, and `matchzy_removeplayer` removes from array rosters and spectators too.
- `matchzy_remote_log_url` and its header settings set in config.cfg are kept when a match config is loaded. Before, loading a match dropped them, so no events were sent for that match unless the URL was repeated in the match config's `cvars` block.
- The default for `matchzy_minimum_ready_required` in a newly generated config.cfg is now 2 (was 10), matching the plugin default. The default for `matchzy_chat_messages_timer_delay` is now 21 seconds in the plugin as well (was 13). Existing config.cfg files keep their values.
- On/off settings such as `matchzy_whitelist_enabled_default`, `matchzy_knife_enabled_default` and `matchzy_allow_pause` now accept `1` and `0` as well as `true` and `false`. Before, `1` could not switch a disabled setting on.
- `matchzy_admin_chat_prefix` with an empty value now resets the admin prefix. It reset the normal chat prefix instead.
- `.version` in chat now replies. It printed nothing.
- `.skipveto` / `.sv`, `.rmap`, `.surrender`, `.configs`, `.kniferound`, `.autopause` and `.listbackups` now work with the dot prefix, as `.mhelp` lists them. Before, only the `!` form worked. `.mhelp` also shows the real team name commands (`.team1` / `.team2`), `.rrestore` instead of `.rr`, and lists `.forceend` separately.
- Fixed a loaded match being wiped by its own map change. The map change to map 2 of a series, and to the map picked in the veto, reset the whole match (series score, rosters, veto result), so the next map came up as an empty server. A cross-map round restore was lost the same way. A map change in the middle of a live map still resets the match; a map change during warmup of a loaded match keeps the match and changes back to the match's map.
- Fixed warmup never ending after a map veto. The match-start guard stayed set after the veto, so the second ready-up was ignored.
- A forfeit or surrender reports its winner in `series_end` even when the series score is level.
- Fixed every finished series being announced as a tie ("X and Y have tied the match") with `series_end` winner "none". A drawn scrim or pug no longer announces "Draw has won the match".
- `map_result` and `series_end` report the correct winning side, and a draw as side "0" / team "none". Before, the side was "2" whenever team2 won and a draw was reported as a team2 win.
- `round_end` `winner.team` is now the team that won the round. It was the team ahead on score.
- A drawn map in a series no longer breaks the series (the next map lookup ran past the end of the map list).
- matchzy_stats_matches gets its winner and end time when the series ends, not after every map. Surrender (`css_gg`) stores the map's round score in matchzy_stats_maps instead of the series score.
- The last round's player stats are written to the database before the map's CSV export.
- Stats events now fill `kast`, `trade_kills`, `first_kills_t/ct`, `first_deaths_t/ct`, `flash_assists`, `friendlies_flashed`, `team_kills`, `suicides`, `knife_kills`, `bomb_plants`, `bomb_defuses` and `1v3`-`1v5` (human players). They were always 0.
- A suicide no longer counts as a kill for KAST, and team kills no longer count as opening or trade kills.
- Coaches are left out of player stats, the CSV, the stats JSON, the damage report, `player_death` / `freezetime_end` events and alive counts. Their end-of-freezetime death used to be the first death of every round, which took the opening duel stats away from the players.
- `freezetime_end` reports `has_helmet` and `has_defuser` correctly. They were always false.
- `player_death`, `bomb_planted`, `bomb_defused` and `freezetime_end` are sent for live rounds only, not during the knife round or side selection.
- New `player_kill` event for every kill in a live round: killer, victim, assister (and whether it was a flash assist), weapon, headshot, wallbang, no-scope, through smoke, blind, distance, team kill, opening kill, trade kill, the killer's HP, and the killer's kills this round and this map. `player_death` is still sent as before and also covers suicides and world deaths.
- New `player_disconnect` event (user id, SteamID, name, team, reason) while a match is loaded.
- Disconnect cleanup (ready check, player list, coach list, practice data) no longer requires the leaving player to still have a valid, connected pawn, so it also runs for spectators and players already marked as disconnecting.
- Auto-pause now triggers when a player leaves a full match. It required 10 connected players, which is exactly what a disconnect takes away. Only players on T/CT count (not spectators or coaches), so a smaller match is never auto-paused.
- A manual or admin pause is no longer auto-resumed because of an earlier auto-pause.
- `matchzy_max_tech_pauses_allowed` and `matchzy_tech_pause_duration` are now enforced: each team gets its tech pauses per map, and a tech pause ends on its own when the time runs out (-1 = no limit). Unpausing earlier, or a later regular or admin pause, cancels that countdown.
- `matchzy_allow_unpause false` now disables `.unpause`. The setting existed but was never checked.
- `matchzy_allow_pause`, `matchzy_allow_unpause`, `matchzy_stop_command_no_damage` and `matchzy_asay_console_enabled` are added to config.cfg (appended to existing files with their current defaults).
- `.stop` works in round 1 of scrim and hill (it looked for a backup file name that was never written).
- A round restore during the last round of a half no longer skips the halftime side swap, which mixed up team scores and stats for the rest of the map.
- `.match`, `.scrim` and `.hill` no longer change knife/playout settings when a match is already running. Typed during the knife round they could leave the match stuck.
- `.match` / `.scrim` / `.hill` could reset a loaded match after the server had been in sleep mode once.
- A match start no longer continues if the match was reset while its database row was being created.
- A failed demo recording is no longer reported as the match demo, and the part recorded before a stall is still uploaded when the restart fails. A restarted recording no longer overwrites an earlier demo with the same name (the new file gets `_part2`, ...), and all parts of a map's demo are uploaded. Demo uploads stream the file instead of loading it into memory.
- The advanced stats JSON counts rounds from the scoreboard, so a replayed round no longer lowers ADR and rating.
- The coach no longer causes a possible crash when the bomb is moved from the coach to a player, or when a coach on the wrong team is moved back.
- `.matchsetup` is no longer locked for everyone when the admin using it closed the menu or left. The lock is released when its owner is gone or after 3 minutes without use.
- `.rr` and the admin menu's "Restart Round" restore the current round in a match (`.rr` still restarts the round in practice). They did nothing outside practice.
- `.forceend` and `!forceend` now do the same thing (end the match through the normal match-end path, like `get5_endmatch`).
- Practice: `.ff` twice in a row no longer leaves players frozen, and the server no longer stays at 5x speed when practice ends during a fast forward.
- Practice: `.timer` stops when practice mode ends instead of running into the match.
- Practice: `.back` no longer teleports spectators or dead players.
- Practice: `.hidespawns` / `.showspawns` no longer remove bot position, coach spot or grenade markers.
- Practice: a damaged `botpositions.json` or grenade library file is backed up and never overwritten by a later save.
- Practice: fixed a possible server crash when a crouching bot was kicked right after spawning.
- Practice: `.delay 0` clears a grenade delay, and `.delay` with no throw history no longer errors.
- Practice: best/worst spawn commands no longer error on maps where spawns had not been collected yet.
- Practice: stray bots are kicked by id, so a practice bot with the same name is never kicked by mistake.
- Added a documentation site at https://matchzy.miksen.me.

# 0.8.87

#### September 28, 2026

- New optional `"coaches"` list per team in the match config (object keyed by SteamID64 or an array, like `"players"`). Listed coaches can join their team, are not kicked by `matchzy_kick_when_no_match_loaded`, and become its coach automatically. When a team has a list, only those SteamIDs can `.coach` it. See the README.
- Coaches no longer count toward `players_per_team` in the ready check and no longer need to `.ready`.

# 0.8.86

#### September 28, 2026

- New `matchzy_coach_enabled` (default true): set it to false to turn off `.coach` / `css_coach`. Players who are already coaching stay coaches until `.uncoach` or the match resets.
- `.coach` now only lets you coach the team you are on. `.coach ct` while on T (or from spectator) is refused, so a player can no longer register as the other team's coach.
- New live remote log events: `grenade_thrown`, `grenade_detonated` (smoke, flash, HE, molotov with position), `player_blinded` (who flashed whom, duration, team flash), `bomb_pickup`, `bomb_dropped` and `bomb_exploded`. Sent while the match is live and a remote log URL is set, like `player_hurt`.
- `bomb_planted` and `bomb_defused` now report the correct site. Previously `site` was almost always "B".

# 0.8.85

#### September 27, 2026

- New `matchzy_stats_include_bots` (default false): bots on CT/T get player stats in the database, CSV and stats events. Bots have no SteamID, so each is recorded under a stable id of 90000000000000000 plus a hash of its name (one row per bot per map). Bots are still not tracked as match players, so the ready system, veto and pauses are unchanged.
- Players vs bots matches: a team with `"players": "any"` takes any human not on another roster, and a team with `"bots": true` (optional `"bot_difficulty"` 0-3) is filled with bots up to `players_per_team` and kept on its side through warmup, live, halftime, overtime and round restores. A bot match needs a fixed map list (the load is refused if it would veto), draws knife sides at random, and the bot side always counts as ready/unpaused and is ignored by autopause. Bot stats are recorded automatically; `.warmupbots` is disabled in these matches. See the README.
- A live round with only bots now logs that plainly (and names the convar) instead of the roster warning "Every connected player resolved to CsTeam.None".
- Removed `matchzy_coach_debug` and its coach/spawn debug log lines. Coaches are now always killed at the end of freezetime.
- Removed the `[rethrow perf]` timing line that slow practice rethrows printed to the server console.
- Practice: a normal throw now stores the grenade's launch velocity reliably, so `.rethrow` / `.rt` no longer spawns nothing after a throw was recorded with zero velocity.

# 0.8.83

#### September 16, 2026

- Prepare managed rethrow entry points during background load warm-up to reduce first-use JIT work. Flash timings now separate entity creation from DispatchSpawn, and replayed projectiles receive the recorded item index on the managed creation path too.
- Reduced repeated native player reads during round damage initialization, death tracking, and practice marker visibility checks. Added slow arc-render timings and released HTTP response resources after remote event delivery.
- Practice rethrows resolve only the requested grenade factory instead of initializing all four on first use. Slow rethrows log signature-resolution, spawn, and setup timings to help diagnose gameplay stalls.
- Round backups now serialize match and team configuration on a background worker using independent snapshots, reducing game-thread work while retaining the existing restore format.
- Warm selected round-start methods and JSON serializer metadata in the background when the plugin loads, reducing first-use initialization work. Live testing is still required to determine whether this reduces the observed round-start stalls.
- Round start no longer walks the full entity list to set the scoreboard team names, no longer re-reads live.cfg on rounds 1 and 2 (the file is cached and re-read only when it changes on disk), and encodes the scoreboard part of the round backup off the game thread.
- Round start now logs a "[round_start perf]" line whenever its game-thread work exceeds 5 ms, naming the stages that went over.

# 0.8.82

#### September 15, 2026

- Practice bot commands (.bot, .tbot, .ctbot, .crouchbot, .boost, .crouchboost) now correctly refuse to run on servers started with -nobots. The check read the command line through the .NET runtime, which inside CounterStrikeSharp does not return the server's real launch options, so the flag was never seen. With bots disabled the engine still creates a controller and pawn for each bot_add but gives it no player model, which is why .bot appeared to place an invisible bot that could still be shot and damaged. The flag is now read from the engine's own command line.
- .warmupbots now refuses to run on a server started with -nobots as well, instead of setting a bot quota the engine answers with invisible bot shells.
- .nobot used a different, broken -nobots check (it looked for a value on a flag that carries none), so it never matched either. It now uses the same check as the rest of the bot commands.
- The "bots are disabled" notice is now sent only to the player who ran the command, in that player's language, instead of being broadcast to everyone in the server's default language.
- Launch options are now read from the engine command line for every check that uses them, so -nohltv (used to skip CSTV and demo recording) is detected on servers where it previously went unnoticed.
- Fixed .map being ignored after a map change. The duplicate-command guard stored a timestamp from the previous map, and because server time restarts on every map load the next .map looked like a repeat and was dropped until the server had been running long enough. Changing map twice in a row works again.

# 0.8.80

#### September 4, 2026

- Fixed the plugin starting warmup on top of a practice session when it was loaded from a mode-switch script. A script such as `css_plugins load "MatchZy"; matchzy_autostart_mode 2; css_prac` ran css_prac correctly, but the plugin's own config.cfg exec (queued at load) landed after the script's lines and reset matchzy_autostart_mode to 1, so the delayed autostart then exec'd warmup.cfg over prac.cfg. The explicit mode commands now consume that map's autostart, so the delayed autostart no longer overrides a mode an admin already chose.
- css_prac, css_match, css_scrim, css_exitprac and css_sleep now also write the chosen mode to matchzy_autostart_mode (2, 1, 1, 1, 0), so the mode survives a map change. Before, a map change always fell back to the value in config.cfg, which sent a practice server back to warmup when a mode-switch script reloaded the map to apply game_alias. css_dryrun is unchanged (no autostart mode maps to dryrun).
- Practice started by autostart on a fresh map (matchzy_autostart_mode 2, or the mode-switch flow above) now becomes a real practice round as soon as the first player connects. prac.cfg ran before anyone was in, so its mp_warmup_end did nothing and the engine started its own warmup on the first connect: the player sat through the server's mp_warmuptime countdown before practice settings (60 min round) took effect. The warmup is now ended right away. The built-in fallback practice (no prac.cfg) keeps its paused warmup and pins mp_warmuptime to 9999 so a short inherited value does not run a countdown.
- Bullet impacts (sv_showimpacts) are now on for every player when practice starts or a player joins practice; .impacts turns them off per player. Before, each client was sent sv_showimpacts 0 on connect and at practice start, so nobody saw impacts until .impacts, and coming from another mode (deathmatch) the client kept that mode's 0. The .impacts toggle also assumed the wrong starting state, so it could take two presses.

# 0.8.79

#### September 2, 2026

- .mhelp now shows each admin the commands they can actually run. The chat summary is built from the same permission checks the commands use, grouped by category, so an admin with only the map/practice flag (SourceMod "g") sees .match, .scrim, .prac, .map and the like, while .start, .endmatch, .restore and other match-control commands are left out. The console copy lists every admin command with a check mark or a blank box and, for each command the player cannot use, the permission it needs (for example "needs: @css/config"), followed by a short flag legend.
- .mhelp is no longer restricted to admins holding @css/config. Any player who passes at least one admin command's permission check can open it; before, a map/practice-only admin was told they were not an admin and got no guide at all.
- The admin command list is now a single table in the plugin (Util/AdminCommandCatalog.cs) that records, per command, the exact permission key and flags its handler checks. Per-player command_overrides from admins.json are honored by the guide the same way the commands honor them. New admin commands must be added to this table to appear in .mhelp.

# 0.8.78

#### September 1, 2026

- The .map command and match-config map changes now accept workshop maps by name with a "ws:" prefix (for example "ws:cs_alpine"), changed via ds_workshop_changelevel. The map must be part of the workshop collection the server hosts. Workshop ids keep working as before, and can also be given as "ws/<id>".
- Match-config maplists, the veto flow and the next map in a series now accept the "workshop/<id>" and "workshop/<id>/<name>" map formats (the same formats the map-rotation file documents). Previously these formats only worked in the map rotation; a match config using them logged "Map not valid, cannot change" and the match never changed map.

# 0.8.77

#### August 25, 2026

- MatchZy now also runs on stock upstream CounterStrikeSharp (roflmuffin), not only the forked build. On stock servers, css_scrim / css_match and demo recording no longer fail with a TypeLoadException: the CSTV enabled check reads the process command line instead of the fork-only CommandLine helper, and the coach auto-placement and grenade library label positioning detect the fork's Trace API at runtime and fall back cleanly when it is absent (coach uses a simple hover spot, labels keep their saved position).
- gamedata/matchzy.json now includes the CCSPlayer_WeaponServices_SelectItem vtable offset, so putting a restored grenade or weapon in hand (.last / .back / .ln) also works on stock CounterStrikeSharp, whose core gamedata does not carry that key.

# 0.8.76

#### August 17, 2026

- Practice .bot no longer refuses to spawn a bot when CSTV is disabled. The full-server guard that protects the CSTV bot from being displaced now only applies while a CSTV client is actually connected; with tv_enable 0 (common on listen servers, which can also report a wrong max player count) bots spawn normally again.

# 0.8.75

#### August 15, 2026

- matchzy_kick_when_no_match_loaded works again. The kick was lost in an earlier fork revision, so the convar let anyone join: with it enabled, players who are not on the loaded match's roster (or anyone at all when no match is loaded) are now kicked on connect. Admins are exempt so they can join to manage the server.
- The css_whitelist player whitelist is enforced again: with whitelisting enabled, players whose SteamID is not in whitelist.cfg are kicked on connect. The check existed but was never called, so it did nothing.
- Fixed a server crash when a player who was not part of a set-up match joined a team or spectate: the plugin tried to move them to team "None" and respawn them there, which can take the server down.

# 0.8.74

#### August 11, 2026

- Demo recording is now verified by the file actually growing on disk, not only by the file existing. CSTV's demo writer buffers tv_delay seconds of frames in memory before anything past the header reaches disk, so the check waits out the configured CSTV delay plus a margin before it treats a static file as a dead recording. A dead recording is stopped and started again into a new file, up to three attempts.
- The demo file is watched for the whole match, not only at the start. The file size is sampled once a minute; a recording whose file stops growing for several minutes in a row (scaled to the CSTV delay) is restarted into a new demo file. The restart is silent in chat and only reported in the server log.
- A failed demo start runs tv_stoprecord before retrying, so a recording the engine considers open but stalled cannot make every retry fail with "already recording".
- The plugin now sets tv_enable_dynamic 0 when a demo recording starts and when practice mode is set up. Dynamic CSTV (a +tv_enable_dynamic 1 launch option used by some hosts) removes the CSTV bot whenever nobody is spectating, which looks like the bot being kicked and can stall a running recording.
- Practice bot commands (.bot and friends) no longer add a bot when the server has no free slot. bot_add on a full server takes the CSTV bot's slot, kicking CSTV and killing CSTV and the demo recording. The player gets a chat message that the server is full instead.
- Bots are now kicked one by one by name instead of with a bare bot_kick (practice start and end, dryrun start, match reset, and the warmup and practice cfg templates). The bare bot_kick could also take out the CSTV bot, which killed CSTV and the demo recording.
- Molotov and incendiary detonation times in practice are now tracked per projectile instead of per player, so throwing two mollies in a row prints a correct time for each. The molotov/incendiary label now comes from the grenade itself instead of the thrower's team, which mislabeled picked-up nades.
- Added matchzy_auto_team_names_enabled. Set to 0 to stop MatchZy from renaming scoreboard teams in scrim mode (the automatic team_<playername> naming at knife/match start), keeping the game's own team names. Team names from a Get5/JSON match config are always applied regardless. Setting matchzy_ct_name or matchzy_t_name to "" never disabled the renaming, it only switched to the player-based naming; the config.cfg comments now say so.

# 0.8.73

#### August 6, 2026

- Fixed CSTV demos not being recorded on .match, .scrim and .hill. The cfg for each of those modes is followed by mp_restartgame, and that restart kills a recording started before it. The demo was started on the round change that the cfg itself causes, which happens just before the restart, so the recording was thrown away a second later and no .dem was ever written. The plugin now waits for the restart to finish before starting the demo.
- The plugin now checks a few seconds after starting a demo that the file really exists on disk, and starts it again if it does not (up to three attempts). A dropped recording used to go unnoticed until the end of the map, when the demo turned out to be missing.
- CSTV recording now also works on servers that enable CSTV from a config file. Only the tv_enable launch option was checked, so a server that set tv_enable 1 in autoexec.cfg, server.cfg or a hosting provider's own CSTV config recorded nothing and said nothing about it.
- Fixed no demo being recorded for the rest of the session after a map change made by another plugin. A map change done through CS2-SimpleAdmin, an RTV plugin or the changelevel command did not go through MatchZy, so the plugin still believed a recording was running and refused to start a new one on every following match.
- The "CSTV Recording..." message in chat is now only shown once the demo file has actually been created, and it is shown once per match. Previously it was printed at go-live whenever tv_enable was 1, which said the match was being recorded even when the recording had already been dropped. If no demo could be started, the server now says that in chat instead of staying silent.
- Demos are now written continuously (tv_record_immediate) instead of being held in memory, so a demo of a match that ends in a server crash is no longer lost.
- Demo recording now reports itself in the server log: when it starts, when it is confirmed on disk, when it is retried, when it stops, and the reason when it is not started at all.
- A match that is stopped before it finishes now gets an end time written to the database. Stopping a match with .stopmatch, !endmatch, !forceend, !restart, !surrender or the Stop Match button in the admin menu left end_time empty in matchzy_stats_maps and matchzy_stats_matches, so the match stayed in the database looking like it was still running. The round score at the moment of the stop is stored as well.
- A stopped match is recognisable by having an end time but no winner. The winner column is left empty on purpose, since a match that plays out always stores a team name or "Draw" there. Rows that already have an end time are never overwritten.
- This also covers a match stopped during the knife round or side selection, which had already been given a database row at ready-up.
- config.cfg is no longer part of the release zip. Unpacking an update over an existing server could overwrite an edited config.cfg and wipe the settings on it. Servers without a config.cfg still get a complete one written on the next plugin load, and servers that have one keep it: new cvars from an update are appended to it as before.
- The release zip now contains database.json.example next to the config files, listing the MySQL fields. The real database.json is still never shipped, since overwriting it on an update would replace the server's MySQL login with the SQLite default and quietly stop stats from reaching the database.
- scrim.cfg written by the plugin now includes sv_pure, sv_pure_kick_clients and sv_pure_trace, matching the scrim.cfg that ships in the release zip.
- Fixed player stats not being saved on MySQL when the match config carries its own matchid. The plugin wrote the map row without first creating the match row it points at, which MySQL rejects, and every later write for that match was then skipped with "Invalid matchId: -1" in the log. The match row is now created up front. SQLite was unaffected, so this only showed on servers using MySQL.
- Loading a match config with a matchid that was already used no longer breaks stats for that match. The map row is updated instead of inserted a second time.
- A match that supplies its own matchid now gets its database row at load time rather than at go-live, so stopping it during warmup or veto still records an end time.
- Fixed database writes being lost when several of them happened at once. Round-end player stats, map-end data and series-end data share the end of the last round, and they were all sent over one shared database connection, which cannot handle simultaneous use. Each operation now uses its own connection.
- Fixed team assignment on maps set to knife in the match config. Sides were not initialised for those maps, so the plugin reused the side assignment left over from the previous match. Depending on what that was, teams were placed on the wrong sides, or no player was recognised as part of the match at all and everyone could join whichever team they wanted.
- Restoring a round backup no longer breaks side tracking for the rest of the session. The restore replaced the team objects the plugin tracks sides by, which could leave every player unassigned from that point on. Coach assignments now also survive a restore.
- Match configs that list team players as an array of Steam IDs are now accepted everywhere. Previously only the object form was recognised, and an array made the plugin treat the match as having no team lists, which disabled team locking.
- A player row the database rejects no longer takes the rest of the team down with it. One bad row used to abort the write for every remaining player in that round; each player is now written on its own and the skipped one is named in the log.
- The server log now says so when a round produces no player stats at all, instead of leaving an empty player stats table as the only clue. It also reports when only part of a team was written.
- Fixed .restore doing nothing while restoring the same round from the server console worked. The round snapshot is taken at round start, the same moment the server writes its own round file, so the copy stored inside the snapshot could be cut off half way. Restoring then wrote that cut-off copy over the server's intact round file, and the load failed without an error. A cut-off copy is now detected and the server's own file is used instead.
- A round snapshot no longer stores a half written copy of the server's round file. It is left empty instead and filled in a moment later, which already happened when the file was missing entirely but not when it was still being written.
- Round backups are checked for completeness before being offered to the server. An incomplete file is reported as such rather than being loaded and silently ignored.
- Fixed player stats never being written on a database created by an earlier MatchZy version. The four multi kill columns were named enemies5k, enemies4k, enemies3k and enemies2k here but enemy5ks, enemy4ks, enemy3ks and enemy2ks everywhere else, and an existing table is never altered by the plugin, so every player row was rejected by the database. The match and map tables were unaffected, which is why matches kept being recorded while the player table stayed empty. The upstream names are now used, and a table created by an affected version is renamed automatically on the next plugin load.
- server_ip in the match table again includes the port, as it did before. Rows written since then hold the address without it.
- Fixed a possible server crash when a player leaves in the same moment they are moved to their assigned team during match setup or veto. The team move is applied one frame later and the player was not re-checked in between.
- !loadbackup now says when it cannot read a file name from what was typed, instead of reporting that a backup with an empty name does not exist. Every use of the command is also written to the server log with the file name it received, since its replies otherwise only reach the player who typed it.
- Loading a backup during warmup now states that the backup is queued and will be restored once the match goes live. It previously reported that the backup had loaded successfully even though nothing had been restored yet, which is why running the command a second time appeared to be required: the second run forces the restore immediately. Both options are now named in the message.
- The round icons above the scoreboard are now cleared when switching game mode. Rounds played in dryrun stayed on screen after .prac, .exitdry, .scrim or .hill, so practice or warmup started with a row of icons from a game that was already over. Entering and restarting a dryrun clears them as well, so a dryrun always starts from an empty row.
- Practice mode keeps the row of round icons empty. Practice rounds still end and used to add an icon each time, filling the top of the scoreboard over a long session. Dryrun is unaffected and still builds up its round icons normally until .exitdry.

# 0.8.72

#### August 5, 2026

- Added matchzy_restore_auto_unpause. When enabled, the match unpauses on its own after a round restore instead of waiting for both teams to type .unpause. Default: false (unchanged behavior).
- Added matchzy_restore_unpause_delay, the countdown in seconds used by the automatic unpause. Default: 5.
- Fixed the match staying paused with no way to unpause when matchzy_pause_after_restore was disabled. The game already pauses itself on a backup load (mp_backup_restore_load_autopause), and MatchZy did not know about it, so .unpause did nothing.
- Restoring a backup that holds no round data no longer reports a successful restore and pauses the match. The admin now gets a message that nothing was restored. If the server still has the round file the game itself wrote for that round, the restore now uses it instead of refusing.
- Round backups no longer end up without round data. The backup was written at round start, at which point the game had not always finished writing its own round file yet, so the round data was missing and that round could not be restored later. The backup is now completed once the game is done.
- A round restore is now announced only once the server has actually loaded it. If the load does not take effect, the restore is reported as failed in chat and the reason is written to the server console, instead of announcing a successful restore and pausing a match that never moved.
- The round backup file is now rewritten from the stored backup every time before it is loaded. A leftover file from an earlier match with the same match id and round number was being loaded instead, which could make a restore do nothing.
- Restoring the current round with !restorecurrent, !restartround, !rr or !rrestore no longer asks for a "yes" confirmation. The command is admin-only and !restore never asked for one.
- Fixed .restorecurrent and .rrestore replying "invalid value for restore command" when typed with anything after the command name.
- The pause after a round restore is now applied after the backup has actually been loaded, instead of before it.
- A round restore now also rolls the scoreboard back: the round history above the scoreboard is cut to the restored round, and player kills, deaths, assists, damage, score and MVPs are set back to what they were in that round. Added matchzy_restore_scoreboard_stats to turn it off. Older backup files only get the round history rolled back, since they carry no player snapshot.
- The chat commands .backup, .backups, .backupmenu, .restorelast, .rl, .restorecurrent and .rrestore now work. Only the !backup and /backup forms were reaching the plugin.
- The round history above the scoreboard is now cleared when a match is ended and the server returns to warmup, instead of keeping the win icons of the finished match next to a 0-0 score.
- Fixed MatchZy writing config files into a second cfg folder on servers that have both csgo/cfg/matchzy and csgo/cfg/MatchZy. One folder is now picked consistently (an exact lowercase "matchzy" first), and the folder in use is printed in the server log at startup. If both folders exist, a warning names the one being used so the unused folder can be deleted.
- database.json is now read from the same cfg folder as the rest of the config files instead of a hardcoded lowercase path.
- Fixed MatchZy commands running twice on servers that list "." as a chat trigger in CounterStrikeSharp's configs/core.json (for example "PublicChatTrigger": [ "!", "." ]). CounterStrikeSharp already turns ".map" into the css_map console command, and MatchZy handled the same chat line a second time, so the command was carried out twice and every reply was printed twice (".map junkname" answered "Invalid map name!" twice). MatchZy now detects the trigger at startup and leaves those commands to CounterStrikeSharp. Chat commands that have no console command of their own, such as .rdy and .knife, are unaffected. Servers using the default "!" and "/" triggers see no change.
- Added matchzy_dot_trigger_dedupe to turn the above off (default: true). It only has an effect on servers that use "." as a chat trigger.

# 0.8.71

#### August 1, 2026

- Recorded demos are now uploaded once the map ends, if matchzy_demo_upload_url is set. The fork previously stopped the recording without ever uploading it.
- Added matchzy_demo_upload_s3 (alias get5_demo_upload_s3). When enabled, the demo is sent with an HTTP PUT and the raw .dem file as the body, for S3-compatible storage that uses presigned upload URLs. Sign the URL with Content-Type application/octet-stream. Default: false.
- Added matchzy_demo_upload_header_key and matchzy_demo_upload_header_value (aliases get5_demo_upload_header_key / get5_demo_upload_header_value) to send a custom authentication header with the upload.
- Large demo uploads no longer fail part way through. The upload now has its own timeout instead of sharing the 10 second one used for event publishing.
- Added the demo_upload_ended event, sent to the remote log URL after each upload with the demo filename and whether it succeeded.
- An invalid matchzy_demo_upload_url is now reported in the server log instead of being ignored silently.
- matchzy_demo_upload_url and the two upload header settings are deliberately not written to config.cfg, because a presigned URL and an authentication token are credentials and config.cfg is world readable. Set them from a private cfg. config.cfg documents the syntax in a comment.

# 0.8.70

#### July 31, 2026

- Fixed match end data being written to the database twice at series end (duplicate "[SetMatchEndData] Match X end data set successfully" log lines). The second write could also overwrite the final map's per-map score with the series score.

# 0.8.69

#### July 30, 2026

- Fixed `.t` / `.ct` while spectating in practice: previously the player was either kicked (client drop with NETWORK_DISCONNECT_LOOPDEACTIVATE) or joined the team permanently dead. The switch now calls the engine's own HandleCommand_JoinTeam (immediate mode), which runs the complete join flow and spawns the player. Requires the updated gamedata/matchzy.json (new key: CCSPlayerController_HandleCommandJoinTeam); without it the switch falls back to the old behavior plus a team-menu hint.
- Fixed a practice side-switch sometimes swallowing the player's next real death on the scoreboard: the no-death flag was set even when no switch suicide fired (e.g. switching while dead or spectating) and lingered until the next death.

# 0.8.68

#### July 29, 2026

- Fixed `.botjiggle` making a freshly spawned `.bot` invisible: the jiggle anchored the new bot at the map spawn point it briefly appeared on and yanked it back there every tick, so it never showed up at the lineup. Jiggle now strafes each bot around its assigned practice spot; bots not spawned via practice commands are no longer jiggled at all.
- `.bot` now pre-pins bot_quota to the expected count (current bots + 1) right before bot_add, so the engine's quota logic has no headroom to spawn the second bot of a pair in the first place. If the engine pair-spawns anyway, the extra is still detected and kicked as before.
- Fixed `.bot` / `.tbot` / `.ctbot` sometimes spawning nothing (console: "kicking wrong-team pair bot"): when bot_add pair-spawned one bot per team, the wrong-team bot could be seen first and the requested one arrived a tick later, after the claim pass had already given up and kicked everything. The claim now prefers the requested team over the whole set and retries briefly before failing, so the right bot is kept and only the pair extra is kicked.
- `.backups` (css_backupmenu) now works when no match is live: it lists the 5 newest backup files on disk (match id, round, score, map, age) with a ready-to-use restore command for each. Useful after a server crash - reconnect, run `.backups`, restore the round the match crashed on.
- Added `css_loadbackup` as an alias of `matchzy_loadbackup` / `get5_loadbackup`, so a backup file can be restored from chat with `!loadbackup <file>` (admin only). Previously the command was only usable from the server console.

# 0.8.67

#### July 28, 2026

- Removed `matchzy_random_spawns` and the 0.8.65 coach auto-scatter entirely. Live match/scrim rounds always use the map's competitive spawns; a coach never changes player spawn behavior (the coach sits at their own viewing spot and does not take a competitive spawn point). Dryrun mode keeps its random spawns. If your existing config.cfg contains a matchzy_random_spawns line, it can be deleted (a leftover line only causes a harmless unknown-command console note).
- Fixed a coach still displacing one player off the standard competitive spawns (e.g. Ancient CT: one player left in the back corner instead of the line of 5). The reseat treated every enabled spawn as valid, so the displaced player was never pulled back; it now only accepts the map's lowest-priority (competitive) spawn set and moves the displaced player onto the spawn the coach freed up. Also fixed a player standing exactly on a competitive spawn being re-teleported every round (a neighbouring player could claim that spawn first; spawn claiming is now nearest-first).
- Added `bot_quota 0` to live.cfg, scrim.cfg, hill.cfg, knife.cfg and warmup.cfg. The CS2 default is 10, so on servers whose base config never zeroes it the engine could quietly add or refill bots during warmup and matches.
- Added `mp_randomspawn 0` to scrim.cfg, hill.cfg and knife.cfg (live.cfg already had it). The cvar is sticky, so a mode or plugin that had set it to 1 earlier could leave scrim/hill/knife rounds with randomized engine spawns.
- The coach-displaced player is now corrected in the spawn frame itself (before the client renders), instead of a visible teleport during freezetime - players no longer notice anything when a coach is on. Nobody is ever moved to Spectator (no ghosting window), and the timer-based reseat stays as a safety net.
- The coach's freezetime death no longer shows up in the kill feed (the old suppression only matched self-attributed suicides; the forced kill reports the world as attacker and slipped through).
- The coach no longer steals one of the five competitive teammate colors: the coach is set colorless and the five real players on each side always hold the five distinct colors (the ex-coach gets a color back on .uncoach).
- Fixed the coach not dying at all on current CS2 builds: the coach body is made untouchable at placement, and the engine now drops the forced suicide when the pawn takes no damage - damage is re-enabled for the kill itself. Also moved the kill to the end of freezetime (about 1 second before live) so the coach is alive at the viewing spot for the whole tactical talk, without an idle body entering the live round or a long black death-cam during freezetime.
- The coach is never moved through the Spectator team anymore (ghosting risk): the freezetime-end fallback for a still-alive coach now kills the coach instead of bouncing them Spectator-and-back, and the coach team fixup switches directly between sides.

# 0.8.66

#### July 27, 2026

- Fixed CSTV demos not recording on `.scrim` and `.hill` (worked on `.match`). scrim.cfg / hill.cfg run `mp_restartgame`, whose restart clobbered the `tv_record` that was started on a fixed 2s timer; the demo now starts on the first live round after the restart settles (with a fallback), so it records reliably.
- Fixed `matchzy_random_spawns` (and the coach auto-shuffle) leaving players on the same spawns every round: the shuffle ran at round start before players finished respawning, so the teleport did nothing. It now runs a moment later, so spawns actually vary. Added debug lines (under `matchzy_coach_debug`) showing the spawn pool size and how many players were moved.

# 0.8.65

#### July 27, 2026

- Added `matchzy_random_spawns` (default false): randomizes player spawns each live round across all enabled map spawns instead of the fixed competitive set, so maps no longer always reuse the same spots (e.g. Dust2 T now uses all 10 spawns, not the same 5). For casual/scrim variety only; leave off for ranked matches. While on, the coach spawn-reseat is skipped. (Note: a side can only vary up to the number of spawn entities the map defines - Dust2 CT has only 5, so it cannot vary.)
- Random spawns now also turn on automatically while a coach is present (no need to set the convar), since a coach on a side is exactly when spawns look "always the same". Coaches are excluded from the shuffle (they stay at their viewing spot). Reverts to normal once the last coach leaves.
- Fixed the coach being killed ~1 second AFTER the round went live (visible/idle body into the round) instead of during freezetime. The kill is now scheduled at a small fixed delay early in freezetime, so the coach body is reliably gone before the round starts, regardless of the `mp_freezetime` value (previously it read `mp_freezetime` - a float cvar - as an int, mistiming the kill).
- Fixed `.watchme` / `.fas` (and `.spec`) failing to move players to Spectator and spamming `CCSPlayerPawnBase::SwitchTeam( 1 ) - invalid team index.`: `SwitchTeam` only accepts T/CT, so the Spectator move now uses `ChangeTeam` on the already-dead pawn.
- Removed log warning spam `Field CCSPlayerController:m_szClanName is not networked, but SetStateChanged was called on it` (and the same for `CCSGameRules:m_fNextUpdateTeamClanNamesTime`) from the ready clan-tag refresh. Both fields are not networked, so the calls were no-ops; scoreboard tag updates are unaffected.

# 0.8.64

#### July 24, 2026

- Fixed a rare server crash when using `.ct` / `.t` / `.spec` to switch to the side you are already on. It ran a redundant suicide plus team-switch to your current team (the engine's `ChangeBasePlayerTeamAndPendingTeam` with the requested team equal to the current one occasionally crashed). It is now a no-op, only respawning you if you were dead on T/CT.
- `.cbot` / `.crouchbot` / `.duckbot` now boost you on top of the crouched bot (spawn above it), matching `.crouchboost`.
- Fixed `.crouchboost` / `.cboost` skipping the player-validity and bot-limit checks that `.boost` already ran.
- Fixed `.loadbotpos` placing a bot tilted or under the map when the saved spot was recorded while looking up or down: the bot is now always placed upright, facing the saved direction.
- Reduced duplicate "kicking late untracked bot" log spam when spawning several bots in quick succession.
- Removed the experimental `.jt` / `.jumpthrow` command and the `matchzy_experimental_jumpthrow` convar (the server-side input injection was unreliable across CS2 builds).

# 0.8.63

#### July 24, 2026

- Fixed a match load being wiped when the config's first map differs from the current map. Loading via `get5_loadmatch_url` / `matchzy_loadmatch` (or the file variants) changelevels to the match map; that changelevel ended the outgoing map and reset the just-loaded match, so the server arrived on the new map with no match (`get5_status` returned `none` / null matchid, default team names, no ready). The match is now carried across the changelevel and re-loaded on the target map, matching get5 behavior. Loading while already on the first map was unaffected and still works.

# 0.8.62

#### July 24, 2026

- New named bot positions (practice): `.savebotpos <name>` (`.sbp`) saves your current spot as a named bot placement for the current map, `.loadbotpos <name>` (`.lbp`) spawns a bot at that saved spot (no name spawns every saved placement on the map), `.listbotpos` (`.listbp`) lists them, `.delbotpos <name>` (`.dbp`) removes one. Stored per map in `cfg/matchzy/botpositions.json`.
- New `.showbotpos` (`.showbp`): toggles in-world markers (beam plus name label, CT lime / T orange) at every saved bot placement on the map; redraws itself after a map change.
- New `.botjiggle`: toggles all practice bots strafing side to side for dodge/aim reps. New `matchzy_botjiggle_range` convar (default 30) tunes the strafe width.
- `.cbot` / `.crouchbot` / `.duckbot` now boost you on top of the crouched bot (spawn above it), matching `.crouchboost`.
- Practice now prints the molotov/incendiary burn time in chat when your fire detonates (via the inferno start-burn event), alongside the other utility detonation timings.
- Fixed bot placements spawning under the map or lying prone: the saved-position file now serializes correctly, and every bot spawn is placed upright (keeps its facing without the view pitch tilting the model or clipping it through the floor).
- Fixed `.crouchboost` / `.cboost` skipping the player-validity and bot-limit checks that `.boost` already ran.

# 0.8.61

#### July 20, 2026

- Coach viewing spots reworked across the whole map pool. By default (matchzy_coaching_mode 1) each active map now ships a hand-tuned spot behind the team; maps without one fall back to a computed spot (stands behind the team with line of sight, keeps a real stand-back distance so it is never nose-to-back with a player, refuses a lower-level spot, and uses an overhead camera above the spawn when no clean ground spot exists).
- New `matchzy_coaching_mode` (default 1): 1 uses a `spawns/coach/<map>.json` spot when present (hand-tuned override) otherwise computes it, 2 always computes the coach spot behind the team and ignores the JSON files.
- Coach spawn files reworked: the old fixed per-map viewing spots were removed (they were the "always the same bad spot" complaint). Placement is computed live for every map; a `spawns/coach/<map>.json` entry is only an optional override, and `.savecoachspawn t|ct` writes/replaces one (saving your exact view angle) for any map that needs hand-tuning.
- New `.showcoachspawns` (admin): draws the coach viewing spot for both sides in-world (blue = CT, orange = T), matching `matchzy_coaching_mode`, and survives a map change instead of going invisible-but-on. Reloads the JSON each time so hand-edits show immediately.
- New `.coachtest` (admin, debug): places you like a coach on your current side right now (run again to release) so a single admin can check the coach spot on any map without a match.
- Coach placement is now silent (no landing sound), the coach can no longer be damaged/killed by teammates, and players already on a competitive spawn are never re-teleported (the reseat only moves a genuinely coach-displaced player, and near-duplicate spawns can't seat two players on top of each other).
- Coach spawn files are read/written under a case-resolved plugin path (prefers an existing `matchzy` folder over `MatchZy`), so a saved spot is found again on case-sensitive Linux.
- Practice `.bot` fix: one `bot_add` could pair-spawn a bot on the other team (and the claim was team-blind, so a CT player could get a CT bot); the wrong-team bot is now kicked and `.bot` adds exactly one bot on the opposing team.
- Fixed a server crash from `.watchme` / `.fas`: forcing the other players to spectator used the live-player team-change path (weapon strip -> other plugins' weapon hooks re-enter on a half-destroyed weapon -> crash). It now drops weapons first and switches team the safe way, the same fix `.t`/`.ct`/`.spec` already had.

# 0.8.60

#### July 19, 2026

- Fixed the coach falling out of the map with a black screen on maps where the team spawn backs onto the map edge (Mirage T): the behind-team spot is now validated with wall and floor probes and moves closer to the spawn until it is inside the world.
- Fixed players being re-teleported every round while a coach was on, even on the coachless side: anyone standing on any valid team spawn is now left alone (maps like Mirage enable more spawn points than the team size), and near-duplicate spawn points can no longer seat two players almost on top of each other.
- New `.coachtest` (admin): instantly places you like a coach on your current side and back again on the second run - lets a single admin verify coach placement on any map without bots or a match.
- Coach spawn computation is hardened against the AcceleratorCSS tracer: a failure now falls back to the fixed viewing spot instead of erroring in the spawn handler.

# 0.8.59

#### July 19, 2026

- Practice grenade library: `.shownades` toggles in-world markers for every saved lineup on the map (yours + the shared pack), `.hidenades` hides them, and `css_shownades` can be bound to a key. Markers and labels are colored by grenade type (smoke blue, flash yellow, HE red, molotov orange, decoy grey).
- Grenade library labels show the type, comment and throw style, are readable from every angle (never mirrored), and no longer clip into walls next to the lineup.
- Grenade library: press E aimed at a marker to teleport to the lineup with the right grenade equipped; lineups saved on the same spot share one marker and F cycles between them (a counter like 1/2 is shown).
- Grenade library: the marker you are standing on hides for you only (no beam blocking the throw) and reappears when you walk away - no need to run `.shownades` again.
- Grenade library shared pack: admins can promote lineups with `.libadd <name>`, remove with `.libremove <name>` and list with `.liblist` - visible to everyone on the server.
- `.savenade <name> [throwtype] <comment>` accepts an optional throw style (jump/run/walk/crouch) as the second word; `.listnades` numbers lineups and `.ln #N` loads by number. Saving without a grenade in hand is allowed (the label shows a blank type).
- New `.nades` menu: browse the grenade library by type and click a lineup to load it (requires the CS2MenuManager plugin).
- New `.warmupbots [count]` (admin): adds aim-warmup bots during the warmup/ready phase; they are removed automatically the moment the knife round or live match starts.
- Practice `.bot` fixes: the engine could pair-spawn a second bot on the other team (leaving a bot on each team) and could even hand you a bot on your OWN team; both are detected and kicked, so `.bot` adds exactly one bot on the opposing team again.
- Practice colored smoke no longer reverts to grey a few seconds after blooming, and rethrown smokes (`.rt` / `.throw`) are colored too.
- Fixed `matchzy_autostart_mode 2` being ignored after `css_plugins restart MatchZy`: the plugin read the convar before config.cfg had re-applied, so a practice server came back up in match mode.
- Dry Run no longer ends after a single round: play as many rounds as you like (with bots or friends) until an admin runs `.exitdry`, which now returns to match warmup instead of forcing practice mode (run `.prac` yourself if wanted).
- `.match` and `.scrim` now print a compact status line (Knife / DemoRec / Playout with colored Enabled/Disabled) plus a `.help` hint, and `.help` during the ready phase shows the same status block with the available commands.
- Coach overhaul: the coach now spawns behind their own team automatically on every map (no per-map file), can no longer be damaged or killed by teammates, and the players' competitive spawns are left untouched (previously everyone was re-teleported each round when a coach was on, which shuffled spawns).
- Fixed scrim.cfg never applying `mp_autoteambalance 0` (the setting was glued into a comment). Note: existing scrim.cfg files on disk keep the old text - delete the file to regenerate it.
- Fixed the first `.ma` / `.nades` menu open stalling the server for over a second (the menu library is now warmed up in the background at plugin load).
- `.shownades` failures now log the full error and a single bad marker no longer prevents the rest from drawing.
- `.matchsetup` wizard: added a Best of 2 (BO2) series option and a "Back to Admin Menu" entry at the top of the wizard.
- Removed the experimental `.predict` grenade predictor along with `matchzy_experimental_predictor` and the `matchzy_predict_*` convars.

# 0.8.58

#### July 18, 2026

- Fixed dot-prefix chat commands (`.ma`, `.match`, `.stopmatch`, ...) doing nothing during match setup: a spectator / unassigned admin is excluded from the internal player map while a match is being set up, which stopped the chat handler from resolving them, so only the `!` versions (e.g. `!ma`) worked. Dot commands now dispatch for those players too.
- Fixed `.stopmatch` and the "Stop Match" button in the `.ma` / `css_ma` admin menu not stopping a match that had been set up but was not yet live (setup / veto / warmup / knife). Stop now works in every pre-live and live state, not just once the match goes live.
- Added `.matchstop` as an alias for stopping/ending a match (alongside the existing `.stopmatch`, `.endmatch`, `.stopgame`, `.endgame`, `.forcestop`, `.forceend`, `.end`, `.exitscrim`).

# 0.8.57

#### July 17, 2026

- Fixed `.bot` spawning two bots at once: the redundant `bot_join_team` before `bot_add_t`/`bot_add_ct` spawned an extra bot, and `bot_quota_mode normal` then refilled any kicked extra. `.bot` now adds exactly one bot (quota is pinned to the tracked bot count).
- Practice now disables the round's team-damage penalties (autokick / team-damage warn/kick / TK punish), so grenade / molotov / friendly-fire testing no longer risks a kick.
- Fixed a lingering ghost body in practice: a player who disconnects mid-practice could leave an orphaned pawn (the round is kept alive so the engine does not always reap it). The disconnecting pawn is now removed on the next frame.
- The ready-status display is controlled by a single convar, `matchzy_ready_hint_style`: `0` = classic center text (default), `1` = HTML READY-UP panel with the native warmup suppressed (panel shows its own `WARMUP` badge and no native pill, at the cost of a frozen `1:00` round timer top-center). This folds in the old `matchzy_ready_hide_warmup_hud` toggle (retired) and the experimental `matchzy_ready_block_warmup_announce` (removed); both are auto-removed from an existing config.cfg on update. Note: hiding the native warmup is what forces CS2 to draw the round timer, and no server value can blank it, hence the frozen `1:00`.
- Hardened practice spawn loading (`.prac`): the spawn scan is now materialized and guarded so it cannot crash the command (fixes an `ArrayTypeMismatchException` seen when running under the AcceleratorCSS Harmony tracer).
- Fixed the ready phase after a live plugin reload (`css_plugins unload/load`): per-player ready state and the gamerules warmup state are now restored on hot reload, so the ready hint counts connected players (with the NotReady list) and displays correctly instead of reading 0/0 or staying invisible until a round restart.

# 0.8.56

#### July 16, 2026

- Practice named position slots: `.savepos <name>` saves a position under a name, `.loadpos <name>` teleports back to it, `.listpos` lists your saved names, and `.delpos <name>` removes one (up to 32 per player). `.savepos` / `.loadpos` with no name keep working as the single default slot.
- Practice flash test: `.flashtest` (or `.ft`) toggles a chat readout of your own blind duration each time you get flashed, for tuning pop-flashes and self-flashes.
- Practice self-flash: `.blind` throws a flashbang at your own face for pop-flash reaction reps (no teammate or client bind needed).
- Practice `.wipe` (or `.clearnades`) clears your grenade throw history (the source for `.last` / `.back` / `.rt` / `.throwindex`) without leaving and re-entering practice.
- Practice `.jt` (`.jumpthrow`) jumpthrows the grenade in your hand, gated behind the new convar `matchzy_experimental_jumpthrow` (default `false`). Experimental: it forces the jump and release server-side, which the engine may ignore on some CS2 builds, so it ships off by default.
- Practice `.cleanup` clears all utility currently on the map (smokes, mollies, infernos, live projectiles).
- Practice `.autoclear` toggles auto-clearing utility: when on, each time a grenade detonates the older utility is removed and only the just-detonated result is kept, for fast lineup iteration.
- Practice `.landmarker` (`.lm`) toggles a marker at each grenade's detonation point so you can see exactly where it landed.
- Practice `.arc` (`.traceline`) toggles drawing the flight path of thrown grenades as an in-world trajectory line.
- Practice saved grenade lineups are now capped at 500 per player, and `.mynades` shows how many you have saved.
- Fixed `.rt` / `.throw` (rethrow last grenade) silently doing nothing after a normal mouse1 throw: a freshly thrown grenade could be recorded with zero velocity (its velocity field lags a frame on current CS2 builds), which the rethrow's zero-velocity guard then dropped. The launch velocity is now recovered from the projectile's movement when the direct read comes back empty.
- Added an experimental grenade landing predictor: `.predict` draws the flight arc and a landing marker for the grenade in your hand, gated behind `matchzy_experimental_predictor` (default `false`). It forward-simulates the throw (with world-collision wall/floor bounces when built against a CounterStrikeSharp API that exposes the trace natives, otherwise a no-collision estimate), tunable live via `matchzy_predict_gravity` / `matchzy_predict_throwspeed` / `matchzy_predict_elasticity` / `matchzy_predict_friction`, with a `matchzy_predict_debug` readout of predicted-vs-actual landing distance for calibration.
- Fixed a countdown timer appearing during the ready phase when the HTML ready panel (`matchzy_ready_hint_style 1`) is used: hiding the native WARMUP banner also dropped `mp_warmup_pausetimer`, so the round timer counted down. The timer is now frozen during the ready phase, matching paused warmup.
- The HTML ready panel now shows a `WARMUP` badge at the top, since the native WARMUP banner is hidden while the panel is up.
- Fixed the HTML ready panel dropping lines (e.g. the NOT READY status) in languages with accented characters such as Danish and Albanian: accented text broke the center-HTML rendering, so it is now escaped to render correctly in every language.
- Practice `.delnade` can now delete multiple lineups at once: `.delnade <name1> <name2> ...` removes each, and `.delnade all` removes every lineup you saved on the current map. It reports which were deleted and which were not found.
- Fixed a rare `ArrayTypeMismatchException` when entering practice (`.prac` -> `GetSpawns`) on servers running a call-history crash tracer: the spawn lists are now pre-sized so the list-grow path that tripped it is never taken.
- Added `matchzy_ready_up_by_ping` (default `true`): set it `false` to stop pinging (middle-mouse / scroll button) from toggling your ready status, for players who ready up by accident.
- The ready panel (and classic ready hint) no longer shows during `.dryrun`, which has no ready gate.
- config.cfg now auto-removes retired convar lines on load, so an upgraded server no longer spams "Unknown command" when config.cfg execs.
- Fixed getting stuck in the spectator/observer camera for several seconds after picking a team during the ready phase (with the HTML ready panel): hiding the native warmup also disabled warmup's auto-respawn, so a fresh team-joiner was not spawned. Players are now respawned on join, with a periodic safety sweep that keeps every T/CT player spawned during the ready phase.

# 0.8.55

#### July 16, 2026

- Practice spawn markers are now interactive: with `.showspawns` active, aim at a spawn marker and press USE (E) to teleport to that spawn. `.hidespawns` (or leaving practice) disarms it.
- Practice spawn markers are now lifted slightly off the floor so they stay visible over shallow water (e.g. de_ancient) instead of sinking out of sight.
- Practice `.back` with no number now steps backward through your grenade history like CS:GO practice mode: the first `.back` jumps to your most recent nade, each further `.back` goes one older, and it stops at the oldest instead of printing a usage message. `.last` and `.back <number>` set the starting point, and the cursor resets when you throw a new nade.
- Fixed practice spawn teleports (`.spawn`, best/worst spawn) tilting the whole player model sideways at steep spawn angles after a recent CS2 update: they now keep the body upright (same fix already used for `.last` / `.back` nade lineups).
- Build now compiles against the fork's CounterStrikeSharp API DLL at `~/CounterStrikeSharp` (1.0.398) instead of the NuGet package (which tops out at 1.0.371), so the plugin matches the newer server runtime ABI. This fixes an `EntryPointNotFound` error triggered on 1.0.39x runtimes.

# 0.8.54

#### July 16, 2026

- Fixed practice rethrow (`.throw` / `.rt` / `.throwsmoke` etc.) only working for flashbangs: smoke / HE / molotov / decoy re-throws silently did nothing when their native `*_Create` signature failed to resolve from `gamedata/matchzy.json`. They now fall back to the managed entity API (like flash always has) so a rethrow always spawns, and log a clear warning when the signature was missing so a stale/undeployed gamedata file is diagnosable. Also added incendiary (CT molotov) rethrow support.
- Fixed re-thrown grenades spinning wrong: the projectile's angular velocity (spin) was being set to its linear launch velocity on rethrow. The real spin is now captured at throw time and replayed, so a rethrown nade tumbles like the original (cosmetic; landing spot was already correct).
- Added `.grt` (`.globalrethrow`, console `css_grt`) in practice: rethrows every player's last thrown grenade at once, for setting up full team executes in one command.
- Fixed `.listnades` / `.loadnade` / `.delnade` / `.importnade` throwing a `FileNotFoundException` (server error spam) on a fresh server before any lineup was saved: the missing `savednades.json` is now treated as empty instead of crashing the command.

# 0.8.53

#### July 15, 2026

- Reworked the "waiting for players" ready screen into a per-player HTML panel: title, progress bar, ready count, CT/T split, current mode (Match / Scrim / Hill / Match Setup), and each player's own READY / NOT READY status, shown in their own language. New convar `matchzy_ready_hint_style` (0 = classic center text, 1 = HTML panel, default `1`) and `matchzy_ready_hint_blink` (blink the NOT READY line to grab attention, style 1 only, default `false`).
- The native "WARMUP" HUD banner can be hidden during the ready phase (with the HTML ready panel) so it no longer overlaps the panel. A "fake warmup" keeps the pre-match ready phase playing like warmup (round never ends, respawn on death, no round-time expiry) while the banner is hidden, and the center panel no longer flashes.
- Fixed the ready panel showing the wrong mode: switching `.scrim` / `.hill` during warmup now updates the panel immediately, and `.hill` -> `.match` no longer leaves the server stuck in hill mode.
- Practice grenade spawns and `.breakrestore` now resolve their signatures by key from CounterStrikeSharp's gamedata instead of hardcoded byte patterns. MatchZy ships its own `gamedata/matchzy.json` (auto-loaded by CounterStrikeSharp, included in the release `.zip` at `addons/counterstrikesharp/gamedata/matchzy.json`), so it works on stock CounterStrikeSharp without editing the core `gamedata.json`. Missing/stale keys degrade gracefully instead of crashing.
- Added `matchzy_ready_clantag_enabled` (default `true`) to toggle the `[READY]` / `[UNREADY]` scoreboard clan tags shown during the ready phase.
- MatchZy now auto-yields the map command when a dedicated map plugin (CS2-SimpleAdmin / CS2MapChange) is installed alongside: it registers neither `css_map` nor handles the `.map` chat command, letting the other plugin own map changes. This avoids a `css_map` ConCommand conflict (which could block players from connecting) and a double map change (two plugins both firing a changelevel disconnected players). Map changes are also debounced, so a single `.map` never changes the map twice even on servers that add `.` as a chat trigger (where `.map` hits both the chat dispatch and `css_map`). `matchzy_map_console_command_enabled` (default `true`) gates the console command; set it `false` to never register `css_map`.

# 0.8.52

#### July 15, 2026

- Added optional `.map` / `css_map` admin command for changing the map. The `css_map` console command is gated by `matchzy_map_console_command_enabled` (default `true`) so it can defer to another plugin such as CS2-SimpleAdmin without a conflict; the `.map` chat command is always available. The map name is validated and resolved before the demo is stopped and bots are kicked (a typo no longer tears the server down and loses the recording), supports workshop ids via `host_workshop_map`, and resolves bare names (e.g. `mirage` -> `de_mirage`).
- Config folder is now case-agnostic: an existing `cfg/MatchZy/` or `cfg/matchzy/` is auto-detected and used for **every** MatchZy file (cfgs, `savednades.json`, `admins.json`, `whitelist.cfg`). Also fixes cfgs failing to exec on case-sensitive Linux when the folder was `MatchZy/` but paths were hardcoded lowercase. Keep only one of the two folders.
- `admins.json` is now actually loaded at startup (was never called before, so it had no effect); only valid SteamID64 entries grant admin, and a reload drops removed admins.
- Fixed practice smoke rethrow (`.rt` / `.throwsmoke`) dropping the smoke dead at the spawn origin. Smoke was excluded from the velocity-apply path.
- Fixed `.loadnade` / `.back` / `.last` auto-throwing the restored grenade (dead into a wall at tight lineups); the pose-clear now redeploys the nade without triggering a throw.
- Fixed `.savenade` storing the position 4 units above the real stance, which made loadnade lineups release from the wrong height.
- Removed the end-of-match summary panel (the center-HTML MVP / clutch / top-frag panel) and its `matchzy_match_summary_panel` and `matchzy_match_summary_panel_duration` convars.

# 0.8.51

#### July 13, 2026

- Grouped the source into concern folders (Core / Match / Practice / Stats / Pause / ...) with no namespace or build change.

# 0.8.50

#### July 11, 2026

- Bumped CounterStrikeSharp API to 1.0.371.
- Fixed a server crash and a phantom death when switching team with `.t` / `.ct` / `.spec` in practice.
- Kept the player model flat on `.last` / `.back` when the lineup was aimed at a steep pitch.
- Auto-clean the stale `publish/` folder on `dotnet publish`.

# 0.8.49

#### July 9, 2026

- Bumped for the Valve game update (build 14168).

# 0.8.48

#### July 2, 2026

- Added ClanTags support and small fixes.
- Release / CI housekeeping (untrack build artifacts, fix `release.yml`).

# 0.8.41 – 0.8.46

#### July 1, 2026

- Re-arm AutoStart on the first player connect so warmup execs after an empty-map load (0.8.46).
- Iterated on the warmup-timer pause so the HUD reliably shows a plain paused "WARMUP" (`mp_warmup_pausetimer` / `mp_warmup_online_enabled` handling) (0.8.41–0.8.45).

# 0.8.40

#### July 1, 2026

- Added the `matchzy_nade_pose_flicker_free` toggle for nade restore.

# 0.8.39

#### July 1, 2026

- Clear the stuck throw-pose on all grenade restores.

# 0.8.38

#### July 1, 2026

- Ship cfgs under `cfg/MatchZy/` in the release artifact.
- Don't create `matchzy/` when `MatchZy/` already exists.
- Added the in-game coach spawn builder.
