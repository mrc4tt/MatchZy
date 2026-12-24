using System.Globalization;
using System.Drawing;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Entities.Constants;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Memory.DynamicFunctions;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using CounterStrikeSharp.API.Modules.UserMessages;

namespace MatchZy
{
    public class Position
    {
        public Vector PlayerPosition { get; private set; }
        public QAngle PlayerAngle { get; private set; }

        public Position(Position other)
        {
            PlayerPosition = other.PlayerPosition;
            PlayerAngle = other.PlayerAngle;
        }

        public Position(Vector playerPosition, QAngle playerAngle)
        {
            PlayerPosition = new Vector(playerPosition.X, playerPosition.Y, playerPosition.Z);
            PlayerAngle = new QAngle(playerAngle.X, playerAngle.Y, playerAngle.Z);
        }

        public void Teleport(CCSPlayerController player)
        {
            if (player == null || !player.IsValid || !player.PlayerPawn.IsValid || player.PlayerPawn.Value == null)
                return;
            player.PlayerPawn.Value.Teleport(PlayerPosition, PlayerAngle, new Vector(0, 0, 0));
        }

        public override bool Equals(object? obj)
        {
            if (obj == null || GetType() != obj.GetType())
            {
                return false;
            }

            Position otherPosition = (Position)obj;

            return PlayerPosition.X == otherPosition.PlayerPosition.X && PlayerPosition.Y == otherPosition.PlayerPosition.Y && PlayerPosition.Z == otherPosition.PlayerPosition.Z && PlayerAngle.X == otherPosition.PlayerAngle.X && PlayerAngle.Y == otherPosition.PlayerAngle.Y && PlayerAngle.Z == otherPosition.PlayerAngle.Z;
        }

        public override int GetHashCode()
        {
            unchecked
            {
                int hash = 17;
                hash = hash * 23 + PlayerPosition.X.GetHashCode();
                hash = hash * 23 + PlayerPosition.Y.GetHashCode();
                hash = hash * 23 + PlayerPosition.Z.GetHashCode();
                hash = hash * 23 + PlayerAngle.X.GetHashCode();
                hash = hash * 23 + PlayerAngle.Y.GetHashCode();
                hash = hash * 23 + PlayerAngle.Z.GetHashCode();
                return hash;
            }
        }
    }

    public static class StringSimilarity
    {
        public static double DiceCoefficient(string s1, string s2)
        {
            var bigrams1 = GetBigrams(s1);
            var bigrams2 = GetBigrams(s2);

            int intersection = bigrams1.Intersect(bigrams2).Count();
            return (2.0 * intersection) / (bigrams1.Count + bigrams2.Count);
        }

        private static List<string> GetBigrams(string input)
        {
            var bigrams = new List<string>();
            for (int i = 0; i < input.Length - 1; i++)
            {
                bigrams.Add(input.Substring(i, 2));
            }
            return bigrams;
        }

        /// <summary>
        /// Finds the name from a list of names that is nearest to the input name using the Dice coefficient.
        /// </summary>
        /// <param name="inputName">The input name to match.</param>
        /// <param name="names">The list of names to search from.</param>
        /// <returns>The nearest matching name from the list.</returns>
        /// <summary>
        /// An exact (case-insensitive) match first, then the closest name by Dice coefficient, but
        /// only when it is close enough. FindNearestName always returns something, so a typo loaded
        /// (or deleted) a different, unrelated entry instead of answering "not found".
        /// </summary>
        public static string? FindMatchingName(string inputName, List<string> names, double minScore = 0.4)
        {
            string? exact = names.FirstOrDefault(n => string.Equals(n, inputName, StringComparison.OrdinalIgnoreCase));
            if (exact != null)
                return exact;
            if (inputName.Length == 1)
                return names.FirstOrDefault(name => name.StartsWith(inputName, StringComparison.OrdinalIgnoreCase));
            string? best = null;
            double bestScore = -1;
            foreach (var name in names)
            {
                double score = DiceCoefficient(inputName, name);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = name;
                }
            }
            return bestScore >= minScore ? best : null;
        }

        public static string FindNearestName(string inputName, List<string> names)
        {
            if (inputName.Length == 1)
            {
                // If input name is a single character, find the name that starts with the same character
                var matchingName = names.FirstOrDefault(name => name.StartsWith(inputName, StringComparison.OrdinalIgnoreCase));
                if (matchingName != null)
                {
                    return matchingName;
                }
            }
            // Otherwise, use the Dice coefficient to find the nearest name
            string nearestName = names.OrderByDescending(name => DiceCoefficient(inputName, name)).FirstOrDefault() ?? inputName;
            return nearestName;
        }
    }

    // Demo-arc: sampled flight path of one thrown grenade (see TraceArcTick / DrawArc).
    public class NadeArcTrace
    {
        public List<Vector> Points = new();
        public int Ticks = 0;
    }

    public partial class MatchZy
    {
        int maxLastGrenadesSavedLimit = 512;
        // Per-account saved-lineup cap (.savenade / .mynades).
        const int maxSavedNades = 500;
        Dictionary<int, List<GrenadeThrownData>> lastGrenadesData = new();
        // Per-player cursor into lastGrenadesData for no-arg .back stepping (issue
        // MatchZy-Enhanced#7 / CS:GO prac parity). Absent = not stepping yet: the first
        // no-arg .back jumps to the newest nade, each subsequent press steps one older,
        // and it stops at the oldest instead of wrapping. `.last` and `.back N` prime the
        // cursor so the next no-arg .back steps from there. Reset on a new throw and on
        // disconnect (indices renumber when the history is trimmed).
        Dictionary<int, int> lastGrenadeBackCursor = new();
        // Interactive spawn markers (issue MatchZy-Enhanced#9): while .showspawns beams
        // are drawn, pressing +use aimed at a marker teleports to that spawn. activeSpawnMarkers
        // mirrors the drawn beams (CT then T); spawnMarkersActive gates the OnPlayerButtonsChanged
        // listener so it's a no-op when hidden / outside practice. Per-player use timestamp
        // debounces a rapid/held +use so one press = one teleport.
        bool spawnMarkersActive = false;
        readonly List<Position> activeSpawnMarkers = new();
        readonly Dictionary<int, float> lastSpawnMarkerUseTime = new();
        const float spawnMarkerUseCooldown = 0.3f;      // seconds between accepted +use teleports
        // Spawn marker aim geometry lives in Logic/SpawnPickLogic.cs (unit tested).
        const float spawnMarkerAimMinDot = 0.985f;      // ~10 degree aim cone, used by the .shownades markers
        Dictionary<int, Dictionary<string, GrenadeThrownData>> nadeSpecificLastGrenadeData = new();
        Dictionary<int, DateTime> lastGrenadeThrownTime = new();
        // Molotov/incendiary detonation time is tracked PER PROJECTILE (entity index -> throw time +
        // thrower), because a per-player slot made a second molotov overwrite the first (double-lineup
        // practice printed wrong/missing times). EventMolotovDetonate carries no usable entityid, so the
        // print happens when the PROJECTILE entity is deleted: the projectile dies the moment its fire
        // starts, and OnEntityDeletedHandler pairs it with an EventInfernoStartburn seen for the same
        // thrower within 0.2s (infernoStartTimes). A mid-air burst deletes the projectile with no
        // startburn, so it correctly prints nothing. The startburn also records whether the fire came
        // from an incendiary (SourceItemDefIndex 48) - the old TeamNum label lied for picked-up nades.
        Dictionary<int, (DateTime Time, int Client)> molotovProjectileThrows = new();
        Dictionary<int, (DateTime Time, bool IsIncendiary)> infernoStartTimes = new();
        Dictionary<int, PlayerPracticeTimer> playerTimers = new();
        Dictionary<int, PlayerLocationData> savedPlayerLocationData = new();
        // Named position slots (#2): .savepos <name> / .loadpos <name> / .listpos / .delpos <name>.
        // Separate from the single default slot above (no-arg .savepos/.loadpos). userId -> name -> pos.
        Dictionary<int, Dictionary<string, PlayerLocationData>> namedPlayerPositions = new();
        const int maxNamedPositions = 32;
        // Flash-test HUD (#3): userIds who opted into a chat readout of their own blind duration
        // whenever they get flashed (pop-flash / self-flash tuning). Toggled by .flashtest / .ft.
        readonly HashSet<int> flashTestList = new();
        // .autoclear: when true, every detonation wipes older utility and keeps only the just-
        // detonated result (fast lineup iteration). Server-wide toggle.
        bool autoClearUtility = false;
        // .landmarker: when true, each detonation drops a short-lived beam at the impact point.
        bool showLandingMarkers = false;
        // .arc / .traceline (demo-arc): when true, each thrown grenade's flight is sampled
        // (projectile index -> point list) and drawn as a CBeam poly-line when it lands. Sampling
        // runs in TraceArcTick, gated so it's a no-op when nothing is being traced.
        bool traceNadeArcs = false;
        readonly Dictionary<uint, NadeArcTrace> tracedArcs = new();
        int arcTickCounter = 0;


        public Dictionary<byte, List<Position>> spawnsData = GetEmptySpawnsData();
        public Dictionary<byte, List<Position>> coachSpawns = GetEmptySpawnsData();
        // Enabled spawns above the lowest priority: the engine only uses them once the match spawns
        // are taken. Shown by .spawns in a dimmer colour, never numbered (.spawn N is match spawns only).

        private readonly object _botsDictLock = new();
        public Dictionary<int, Dictionary<string, object>> pracUsedBots = new Dictionary<int, Dictionary<string, object>>();
        // pracUsedBots entry key holding the claim sequence number (long) used by .kicklastbot.
        private const string PracBotSpawnSeqKey = "spawnseq";
        private long _pracBotSpawnSeq;
        private readonly HashSet<int> _botsBeingProcessed = new();

        public string practiceCfgPath => MatchZyCfgRel("prac.cfg");

        // Guard for practice-only commands: outside practice, tell the player instead of doing
        // nothing (a silent return looked like a broken command).
        private bool RequirePractice(CCSPlayerController? player)
        {
            if (isPractice)
                return true;
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cmd.pracnotactive"));
            return false;
        }
        public string dryrunCfgPath => MatchZyCfgRel("dryrun.cfg");

        // Resolved by key from the plugin's own gamedata/matchzy.json (single source of truth) -
        // the byte signature lives ONLY in gamedata, never in this source, so it self-heals on a
        // CS2 update by regenerating the gamedata entry (no code change / rebuild of MatchZy).
        // Ships with the plugin, so it resolves on fork and stock upstream CounterStrikeSharp.
        //
        // Lazy + guarded so the lookup runs on first practice use, NOT during MatchZy's static
        // initialization. A throwing resolve in a static field initializer surfaces as a
        // TypeInitializationException while CSS is instantiating the plugin (before Load(),
        // outside every try/catch) and makes CSS skip the whole plugin - the intermittent
        // "MatchZy didn't auto-load, need css_plugins load MatchZy" boot failure. If the key is
        // somehow absent (server on an older fork build), GetSignature throws and we degrade to a
        // no-op (breakrestore reports "unavailable" instead of crashing).
        private static readonly Lazy<Func<CCSGameRules, nint>?> CCSGameRules_PostCleanUp = new(() =>
        {
            try
            {
                return new MemoryFunctionWithReturn<CCSGameRules, nint>(
                    MzGameData.GetSignature("CCSGameRules_PostCleanUp")).Invoke;
            }
            catch
            {
                return null;
            }
        });

        private Dictionary<string, CounterStrikeSharp.API.Modules.Timers.Timer> collisionGroupTimers = new();
        public bool isSpawningBot;
        public bool isDryRun = false;
        public List<int> noFlashList = new List<int>();

        // UserIds whose next death is a practice side-switch suicide (.t/.ct/.spec) - zeroed in
        // the Post EventPlayerDeath handler so it never counts on the scoreboard.
        public readonly HashSet<int> practiceSwitchNoDeath = new();

        // Flags a practice team-switch suicide so it does not count as a death (see the Post
        // EventPlayerDeath handler in MatchZy.cs). The flag expires after a second: if the death
        // event never arrives, a stale flag would otherwise swallow the player's next real death.
        private void MarkPracticeSwitchNoDeath(int userId)
        {
            practiceSwitchNoDeath.Add(userId);
            AddTimer(1.0f, () => practiceSwitchNoDeath.Remove(userId));
        }

        public static Dictionary<byte, List<Position>> GetEmptySpawnsData()
        {
            // Pre-size the lists. Growing a List (List.AddWithResize) threw
            // ArrayTypeMismatchException when GetSpawns runs under the AcceleratorCSS Harmony tracer
            // (patched GetSpawns_Patch1): the resize allocates a fresh backing array and the
            // instrumented generic path mistyped it. A capacity that comfortably covers any
            // competitive map means the throwing resize path is never taken.
            return new Dictionary<byte, List<Position>>
            {
                { (byte)CsTeam.CounterTerrorist, new List<Position>(128) },
                { (byte)CsTeam.Terrorist, new List<Position>(128) },
            };
        }

        public void StartPracticeMode()
        {
            if (matchStarted)
                return;
            // A restore queued by a .match game does not survive a switch to practice (it kept the
            // match state across every later map change).
            isRoundRestorePending = false;
            pendingRestoreFileName = "";
            // Practice manages its own bots; clear any warmup aim-bots first.
            KillWarmupBots();
            isPractice = true;
            QuietShootingLog(true);
            isDryRun = false;
            isWarmup = false;
            readyAvailable = false;

            readyStatusHintTimer?.Kill();
            readyStatusHintTimer = null;

            // Undo the ready-phase HUD manipulation before loading prac.cfg. The panel forces
            // m_bWarmupPeriod=false + m_bGameRestart (to hide WARMUP + stop flashing); left set,
            // a stuck m_bGameRestart makes the game think a restart is already running, so
            // prac.cfg's mp_restartgame/mp_warmup_start are ignored (round never restarts, warmup
            // time wrong). Reset to a clean warmup baseline first.
            RestoreReadyPhaseGameState();

            ClearClanTags();

            ResetAllPlayerPracticeSettings(enteringPractice: true);

            var absolutePath = Path.Join(Server.GameDirectory + "/csgo/cfg", practiceCfgPath);

            // A mode loaded before (fshost css_dmon: a deathmatch plugin or gamemode cfg) can leave
            // mp_randomspawn and mp_teammates_are_enemies on, and an older prac.cfg copy does not
            // set them, so practice spawned everyone at random. Reset them first: prac.cfg and its
            // override still win.
            Server.ExecuteCommand("mp_randomspawn 0;mp_teammates_are_enemies 0");

            if (File.Exists(Path.Join(Server.GameDirectory + "/csgo/cfg", practiceCfgPath)))
            {
                practiceUsesWarmup = false;
                Server.ExecuteCommand($"execifexists {practiceCfgPath};{ModeOverrideExec(practiceCfgPath)};mp_roundtime 60;mp_roundtime_defuse 60");
            }
            else
            {
                practiceUsesWarmup = true;
                Server.ExecuteCommand("""sv_cheats "true"; mp_force_pick_time "0"; bot_quota "0"; sv_showimpacts "1"; mp_limitteams "0"; sv_deadtalk "true"; sv_full_alltalk "true"; sv_ignoregrenaderadio "false"; mp_forcecamera "0"; sv_grenade_trajectory_prac_pipreview "false"; sv_grenade_trajectory_prac_trailtime "3"; sv_infinite_ammo "1"; weapon_auto_cleanup_time "15"; weapon_max_before_cleanup "30"; mp_buy_anywhere "1"; mp_maxmoney "9999999"; mp_startmoney "9999999";""");
                Server.ExecuteCommand("""mp_weapons_allow_typecount "-1"; mp_death_drop_defuser "false"; mp_death_drop_taser "false"; mp_drop_knife_enable "true"; mp_death_drop_grenade "0"; ammo_grenade_limit_total "5"; mp_defuser_allocation "2"; mp_free_armor "2"; mp_ct_default_grenades "weapon_incgrenade weapon_hegrenade weapon_smokegrenade weapon_flashbang weapon_decoy"; mp_ct_default_primary "weapon_m4a1";""");
                Server.ExecuteCommand("""mp_t_default_grenades "weapon_molotov weapon_hegrenade weapon_smokegrenade weapon_flashbang weapon_decoy"; mp_t_default_primary "weapon_ak47"; mp_warmuptime 9999; mp_warmuptime_all_players_connected 0; mp_warmup_online_enabled "true"; mp_warmup_pausetimer "1"; mp_warmup_start; bot_quota_mode normal; mp_solid_teammates 2; mp_autoteambalance false; mp_teammates_are_enemies false; buddha 1; buddha_ignore_bots 1; buddha_reset_hp 100;""");
            }

            // Practice team-damage: grenade / molotov / friendly-fire testing would otherwise trip the
            // round's team-damage penalties (kick / warn). Disable them in practice regardless of which
            // cfg branch ran above.
            Server.ExecuteCommand("mp_autokick 0; mp_spawnprotectiontime 0; mp_td_dmgtokick 0; mp_td_dmgtowarn 0; mp_td_spawndmgthreshold 0; mp_tkpunish 0");
            // No cash awards in practice (money is maxed anyway). A kicked or self-killed practice
            // bot on the other team otherwise printed "+$300 ... compensation for the suicide of"
            // to every player. Every mode cfg sets both back to 1.
            Server.ExecuteCommand("mp_playercashawards 0; mp_teamcashawards 0");

            // Clear leftover bots ourselves (by name, CSTV-safe) - the cfg templates no longer run a
            // bare bot_kick, which could also take out the CSTV bot and kill GOTV.
            KickAllBotsProtectCSTV();

            // prac.cfg runs mp_warmup_start, not a full mp_restartgame, so the round-history icons
            // ("skulls") above the scoreboard survive whatever was played before - most visibly when
            // going dryrun -> .prac, where the dryrun rounds stay on screen. Practice never wants a
            // round history, so wipe it on entry (and again per round below).
            ScheduleRoundHistoryWipe();

            // Practice started right after a map load (AutoStart at +1s) usually runs before anyone
            // is connected. The engine only begins its warmup period on the first player connect, so
            // prac.cfg's mp_warmup_end was a no-op and the player then lands in a mp_warmuptime
            // countdown (5s on a typical server cfg) before practice actually becomes a round.
            // Settle it once things have landed; the warmup RoundStart in HandlePostRoundStartEvent
            // covers the first-connect case whenever it happens.
            AddTimer(3.0f, () => SettlePracticeWarmupState("+3s"));

            // Resolve the grenade factory signatures now, while practice is switching modes anyway,
            // instead of on the first .rt / .throw of each grenade type (a long stall mid-practice).
            GrenadeFunctions.Prewarm();

            GetSpawns();
            ResetPracticeExtras();
            AddTimer(1.5f, () => { if (isPractice) WarmSpawnFloorCache(); }, TimerFlags.STOP_ON_MAPCHANGE);
            if (practiceXrayDefault.Value)
                AddTimer(2.0f, StartXrayDefault, TimerFlags.STOP_ON_MAPCHANGE);
            if (spawnMarkersEnabledDefault.Value)
            {
                // Drawn on the next frame, so the boxes are there when practice is. They used to
                // come 2 seconds later. The practice cfg restarts the round a moment after this
                // (mp_warmup_end); should that restart take the marker entities with it, they are
                // drawn again, unless the player hid them in the meantime.
                Server.NextFrame(() => { if (isPractice) ShowAllSpawnMarkers(); });
                AddTimer(2.0f, () => { if (isPractice && spawnMarkersActive && !SpawnMarkerEntitiesAlive()) ShowAllSpawnMarkers(); }, TimerFlags.STOP_ON_MAPCHANGE);
            }
            // Not in this frame: the practice cfg above runs on a later frame, and every notify cvar
            // it changes prints "Server cvar ... changed" to chat, which pushed the first help lines
            // out of the chat window. Send the list once that burst is over.
            AddTimer(1.5f, () =>
            {
                if (!isPractice)
                    return;
                foreach (var helpPlayer in Utilities.GetPlayers())
                    SendPracticeHelp(helpPlayer);
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        /// <summary>
        /// Prints the short practice command list to one player. Sent to everyone when practice
        /// starts, and to a player who joins while practice is already running (they used to get
        /// no hint at all which commands exist).
        /// </summary>
        private void SendPracticeHelp(CCSPlayerController? helpPlayer)
        {
            if (helpPlayer == null || !helpPlayer.IsValid || helpPlayer.IsBot || helpPlayer.IsHLTV)
                return;
            // The short list (2026-11-17): nine lines of command names were more than a new
            // player reads. ".help more" has them all.
            SendPracticeQuickHelp(helpPlayer);
        }

        public void GetSpawns()
        {
            // Resetting spawn data to avoid any glitches
            spawnsData = GetEmptySpawnsData();

            int ctSkipped = 0, tSkipped = 0;
            try
            {
                // Materialize the entity queries to a concrete List<SpawnPoint> BEFORE iterating.
                // Iterating the lazy IEnumerable from FindAllEntitiesByDesignerName directly threw
                // ArrayTypeMismatchException when GetSpawns runs under the AcceleratorCSS Harmony
                // tracer (GetSpawns_Patch1): the instrumented generic-enumerator path mistypes its
                // backing array. A concrete List materialized outside the hot loop dodges it, and the
                // pre-sized spawnsData lists (GetEmptySpawnsData) avoid the resize path too.
                var spawnsct = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>("info_player_counterterrorist").ToList();
                ctSkipped = CollectMinPrioritySpawns(spawnsct, (byte)CsTeam.CounterTerrorist);

                var spawnst = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>("info_player_terrorist").ToList();
                tSkipped = CollectMinPrioritySpawns(spawnst, (byte)CsTeam.Terrorist);
            }
            catch (Exception e)
            {
                // Never let a spawn-scan failure (or a tracer artifact) crash the .prac command; keep
                // whatever was collected so far.
                Log($"[GetSpawns] Error scanning spawns: {e.GetType().Name}: {e.Message}");
            }

            Log($"[GetSpawns] Loaded {spawnsData[(byte)CsTeam.CounterTerrorist].Count} CT spawns, {spawnsData[(byte)CsTeam.Terrorist].Count} T spawns" + (ctSkipped + tSkipped > 0 ? $" (skipped {ctSkipped} CT / {tSkipped} T with null body/scene components)" : ""));

            GetCoachSpawns();
        }

        // Finds the minimum spawn priority in the (already materialized) list, then collects every
        // enabled spawn at that priority into spawnsData[team]. Returns how many were skipped for a
        // null body/scene component (some workshop maps ship spawns without a populated SceneNode,
        // which would NRE when building a Position). IMPORTANT: all competitive spawns are kept (not
        // just 5) so a coach present still leaves enough points for the 5 regular players.
        private int CollectMinPrioritySpawns(List<SpawnPoint> spawns, byte team)
        {
            int minPriority = int.MaxValue;
            foreach (var spawn in spawns)
            {
                if (spawn.IsValid && spawn.Enabled && spawn.Priority < minPriority)
                    minPriority = spawn.Priority;
            }

            int skipped = 0;
            foreach (var spawn in spawns)
            {
                if (!spawn.IsValid || !spawn.Enabled)
                    continue;
                var origin = spawn.CBodyComponent?.SceneNode?.AbsOrigin;
                var rotation = spawn.CBodyComponent?.SceneNode?.AbsRotation;
                if (origin == null || rotation == null)
                {
                    if (spawn.Priority == minPriority)
                        skipped++;
                    continue;
                }
                if (spawn.Priority == minPriority)
                    spawnsData[team].Add(new Position(origin, rotation));
            }
            return skipped;
        }

        private void HandleSpawnCommand(CCSPlayerController? player, string commandArg, byte teamNum, string command)
        {
            if (!isPractice || !IsPlayerValid(player))
                return;
            if (teamNum != 2 && teamNum != 3)
                return;
            if (!string.IsNullOrWhiteSpace(commandArg))
            {
                if (int.TryParse(commandArg, out int spawnNumber) && spawnNumber >= 1)
                {
                    // Adjusting the spawnNumber according to the array index.
                    spawnNumber -= 1;
                    if (spawnsData.ContainsKey(teamNum) && spawnsData[teamNum].Count <= spawnNumber)
                        return;
                    if (player?.PlayerPawn?.IsValid == true && player.PlayerPawn.Value != null)
                    {
                        // Route through TeleportUpright so a steep spawn angle doesn't tilt the
                        // whole body (issue MatchZy-Enhanced#8).
                        TeleportUpright(player, SpawnStandPosition(spawnsData[teamNum][spawnNumber].PlayerPosition), spawnsData[teamNum][spawnNumber].PlayerAngle);
                        ArmSmokeSpawnTimer(player);
                    }
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.movedtospawn", $"{spawnNumber + 1}/{spawnsData[teamNum].Count}"));
                }
                else
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.negativenumber", command));
                    return;
                }
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!{command} <number>"));
            }
        }

        private string GetNadeType(string nadeName)
        {
            switch (nadeName)
            {
                case "weapon_flashbang":
                    return "Flash";
                case "weapon_smokegrenade":
                    return "Smoke";
                case "weapon_hegrenade":
                    return "HE";
                case "weapon_decoy":
                    return "Decoy";
                case "weapon_molotov":
                    return "Molly";
                case "weapon_incgrenade":
                    return "Molly";
                default:
                    return "";
            }
        }

        private void HandleSaveNadeCommand(CCSPlayerController? player, string saveNadeName)
        {
            if (!isPractice || !IsPlayerValid(player))
                return;

            if (!string.IsNullOrWhiteSpace(saveNadeName))
            {
                // Parse: <name> [throwtype] [comment]. The 2nd token is treated as a throw style only
                // if it is a recognized one (normal/jump/run/walk/crouch...); otherwise it is part of
                // the comment. So both ".sn ctspawn jumpthrow bad smoke" and ".sn ctspawn just a note"
                // work - the first stores Throw="Jumpthrow" Desc="bad smoke", the second Desc="just a note".
                string[] lineupUserString = saveNadeName.Split(' ');
                string lineupName = lineupUserString[0];
                string lineupThrow = "";
                int descStart = 1;
                if (lineupUserString.Length >= 2)
                {
                    string? t = NormalizeThrowType(lineupUserString[1]);
                    if (t != null) { lineupThrow = t; descStart = 2; }
                }
                string lineupDesc = lineupUserString.Length > descStart
                    ? string.Join(" ", lineupUserString, descStart, lineupUserString.Length - descStart)
                    : "";

                string playerSteamID;
                if (isSaveNadesAsGlobalEnabled == false)
                {
                    playerSteamID = player!.SteamID.ToString();
                }
                else
                {
                    playerSteamID = "default";
                }

                var pawn = player!.Pawn.Value;
                var playerPawn = player.PlayerPawn.Value;
                var sceneNode = pawn?.CBodyComponent?.SceneNode;
                if (playerPawn == null || sceneNode == null || sceneNode.AbsOrigin == null)
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.posreadfailed"));
                    return;
                }
                QAngle playerAngle = playerPawn.EyeAngles;
                Vector playerPos = sceneNode.AbsOrigin;
                string currentMapName = Server.MapName;
                // Resolve the grenade in hand. Saving while holding a knife/pistol/rifle (or with no
                // active weapon) is allowed on purpose: Type stays empty and the marker label shows a
                // blank "[]" type line (name + throw still render). The ?? "" keeps this null-safe so
                // the command never throws when no weapon is active.
                string activeWeapon = playerPawn.WeaponServices?.ActiveWeapon?.Value?.DesignerName ?? "";
                string nadeType = GetNadeType(activeWeapon);

                // "Throw it, then .savenade": after the throw the grenade is often gone from the
                // hand. The throw says which grenade it was. Spot and aim stay what the player has
                // when they save (what they see is what is saved): taking them from the throw
                // instead put the aim mark somewhere else than the crosshair.
                var justThrown = RecentThrowNear(player, playerPos, nadeType);
                if (justThrown != null && nadeType == "")
                    nadeType = justThrown.Type switch
                    {
                        "smoke" => "Smoke", "flash" => "Flash", "hegrenade" => "HE", "decoy" => "Decoy",
                        "molotov" => "Molly", "incendiary" => "Incendiary", _ => "",
                    };

                string savednadesfileName = MatchZyCfgRel("savednades.json");
                string savednadesPath = Path.Join(Server.GameDirectory + "/csgo/cfg", savednadesfileName);

                // Check if the file exists, if not, create it with an empty JSON object
                if (!File.Exists(savednadesPath))
                {
                    File.WriteAllText(savednadesPath, "{}");
                }

                try
                {
                    string existingJson = ReadSavedNadesJson(savednadesPath);

                    var savedNadesDict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(existingJson) ?? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

                    // Check if the lineup name already exists for the given SteamID
                    if (savedNadesDict.ContainsKey(playerSteamID) && savedNadesDict[playerSteamID].ContainsKey(lineupName))
                    {
                        if (savedNadesDict[playerSteamID][lineupName]["Map"] == currentMapName)
                        {
                            // Lineup already exists on the same map, reply to the user and return
                            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupissaved"));
                            return;
                        }
                    }

                    // Per-account save cap: allow overwriting an existing name, but block
                    // brand-new lineups once the player hits maxSavedNades.
                    bool isNewLineup = !savedNadesDict.ContainsKey(playerSteamID) || !savedNadesDict[playerSteamID].ContainsKey(lineupName);
                    int currentCount = savedNadesDict.TryGetValue(playerSteamID, out var existingSlots) ? existingSlots.Count : 0;
                    if (isNewLineup && currentCount >= maxSavedNades)
                    {
                        PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nadelimitreached", $"{maxSavedNades}"));
                        return;
                    }

                    if (!savedNadesDict.ContainsKey(playerSteamID))
                    {
                        savedNadesDict[playerSteamID] = new Dictionary<string, Dictionary<string, string>>();
                    }

                    savedNadesDict[playerSteamID][lineupName] = new Dictionary<string, string>
                    {
                        // Store the EXACT feet origin (AbsOrigin), matching getpos_exact.
                        // A previous +4 lift wrote the position 4u above the real stance,
                        // so .loadnade teleported you 4u high - throwing before you fell
                        // those 4u released the nade from the wrong height (clipped tight
                        // corners). Teleporting to the exact standing origin is safe (the
                        // player stood there), same as setpos_exact.
                        // Invariant culture: "{x}" used the server locale, so a ',' locale wrote
                        // "123,5" and the file then failed to load elsewhere.
                        { "Position", LineupFormat.Format(playerPos.X, playerPos.Y, playerPos.Z) },
                        { "Angles", LineupFormat.Format(playerAngle.X, playerAngle.Y, playerAngle.Z) },
                        { "Desc", lineupDesc },
                        { "Map", currentMapName },
                        { "Type", nadeType },
                        { "Throw", lineupThrow },
                        { "Owner", player.PlayerName },
                    };

                    // The throw itself, when the player just threw this lineup: where the game let
                    // go of the grenade and how fast. With it the lineup can be thrown again exactly
                    // whatever the throw was (walk, crouch, right click), its landing calculated and
                    // its throw type read off the numbers instead of taken from a typed word.
                    AddLastThrowToLineup(player, savedNadesDict[playerSteamID][lineupName], nadeType, playerPos);

                    string updatedJson = JsonSerializer.Serialize(savedNadesDict, JsonIndented);

                    WriteTextAtomic(savednadesPath, updatedJson);
                    ShowNadeMarksAfterSave(player);

                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.lineupsavedsucces", lineupName));
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.lineupdeletehint", lineupName));
                    PrintLocalizedToAll("matchzy.pm.playersavedlineup", player.PlayerName, $"{lineupName} {playerPos} {playerAngle}");
                }
                catch (JsonException ex)
                {
                    Log($"Error handling JSON: {ex.Message}");
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.jsonerror"));
                }
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $".savenade <name> [throwtype] <comment> (throwtype: normal/jump/run/walk/crouch; shows on the .shownades label)"));
            }
        }

        [ConsoleCommand("css_mynades", "Shows how many grenade lineups you have saved")]
        public void OnMyNadesCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            string steamId = isSaveNadesAsGlobalEnabled ? "default" : player.SteamID.ToString();
            string path = Path.Join(Server.GameDirectory + "/csgo/cfg", MatchZyCfgRel("savednades.json"));
            int count = 0;
            try
            {
                var dict = ReadLineupFileShared(path); // read only
                if (dict != null && dict.TryGetValue(steamId, out var slots))
                    count = slots.Count;
            }
            catch (Exception e)
            {
                Log($"[MyNades] {e.Message}");
            }
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.mynades", $"{count}", $"{maxSavedNades}"));
        }

        private void HandleDeleteNadeCommand(CCSPlayerController? player, string saveNadeName)
        {
            if (!isPractice || player == null)
                return;

            if (string.IsNullOrWhiteSpace(saveNadeName))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".delnade <name> [name2 ...] | .delnade all"));
                return;
            }

            string playerSteamID = isSaveNadesAsGlobalEnabled ? "default" : player.SteamID.ToString();
            string savednadesPath = Path.Join(Server.GameDirectory + "/csgo/cfg", MatchZyCfgRel("savednades.json"));

            try
            {
                string existingJson = ReadSavedNadesJson(savednadesPath);
                var savedNadesDict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(existingJson) ?? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

                if (!savedNadesDict.TryGetValue(playerSteamID, out var slots) || slots.Count == 0)
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupnotfound", saveNadeName));
                    return;
                }

                string currentMap = Server.MapName;
                string[] names = saveNadeName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var deleted = new List<string>();
                var notFound = new List<string>();

                if (names.Length == 1 && names[0].Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    // Delete every lineup this player saved on the current map.
                    foreach (var kv in slots.Where(k => k.Value.TryGetValue("Map", out var m) && m == currentMap).ToList())
                    {
                        slots.Remove(kv.Key);
                        deleted.Add(kv.Key);
                    }
                }
                else
                {
                    // Delete each named lineup (only if it lives on the current map, as before).
                    foreach (var name in names)
                    {
                        if (slots.TryGetValue(name, out var info) && info.TryGetValue("Map", out var m) && m == currentMap)
                        {
                            slots.Remove(name);
                            deleted.Add(name);
                        }
                        else
                        {
                            notFound.Add(name);
                        }
                    }
                }

                if (deleted.Count > 0)
                {
                    WriteTextAtomic(savednadesPath, JsonSerializer.Serialize(savedNadesDict, JsonIndented));
                    ForgetDeletedLineups(player, deleted);
                    RefreshNadeMarkersIfActive(player);
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadesdeleted", string.Join(", ", deleted)));
                }
                if (notFound.Count > 0)
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadesnotfound", string.Join(", ", notFound)));
                if (deleted.Count == 0 && notFound.Count == 0)
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupnotfound", saveNadeName));
            }
            catch (JsonException ex)
            {
                Log($"Error handling JSON: {ex.Message}");
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.jsonerror"));
            }
        }

        private void HandleImportNadeCommand(CCSPlayerController? player, string saveNadeCode)
        {
            if (!isPractice || player == null)
                return;

            if (!string.IsNullOrWhiteSpace(saveNadeCode))
            {
                try
                {
                    string[] parts = saveNadeCode.Split(' ');

                    if (parts.Length == 7)
                    {
                        string lineupName = parts[0].Trim();
                        // A trailing ',' (copied from a getpos line) is dropped; a ',' inside a number is a
                        // decimal separator. Removing every ',' turned "1,5" into 15.
                        string[] posAng = parts.Skip(1).Select(p => p.TrimEnd(',')).ToArray();

                        // Only finite numbers inside the map bounds: NaN / Infinity / 1e39 were stored
                        // as-is and later used as a teleport target and marker origin.
                        var parsed = new float[6];
                        for (int i = 0; i < 6; i++)
                        {
                            if (!LineupFormat.TryParseNumber(posAng[i], out parsed[i]) || Math.Abs(parsed[i]) > 65536f)
                            {
                                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupinvalidcode"));
                                return;
                            }
                        }

                        string playerSteamID = player.SteamID.ToString();
                        string currentMapName = Server.MapName;

                        string savednadesfileName = MatchZyCfgRel("savednades.json");
                        string savednadesPath = Path.Join(Server.GameDirectory + "/csgo/cfg", savednadesfileName);

                        string existingJson = ReadSavedNadesJson(savednadesPath);

                        var savedNadesDict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(existingJson) ?? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

                        // Check if the lineup name already exists for the given SteamID on the same map
                        if (savedNadesDict.ContainsKey(playerSteamID) && savedNadesDict[playerSteamID].ContainsKey(lineupName))
                        {
                            var existingLineup = savedNadesDict[playerSteamID][lineupName];
                            if (existingLineup.ContainsKey("Map") && existingLineup["Map"] == currentMapName)
                            {
                                // Lineup already exists on the same map, reply to the user and return
                                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupalreadyexists", lineupName));
                                return;
                            }
                        }

                        if (!savedNadesDict.ContainsKey(playerSteamID))
                        {
                            savedNadesDict[playerSteamID] = new Dictionary<string, Dictionary<string, string>>();
                        }

                        savedNadesDict[playerSteamID][lineupName] = new Dictionary<string, string>
                        {
                            { "Position", LineupFormat.Format(parsed[0], parsed[1], parsed[2]) },
                            { "Angles", LineupFormat.Format(parsed[3], parsed[4], parsed[5]) },
                            { "Desc", "" },
                            { "Map", currentMapName },
                            // The import code has no grenade type; .loadnade and the library need one.
                            { "Type", "Smoke" },
                        };

                        string updatedJson = JsonSerializer.Serialize(savedNadesDict, JsonIndented);

                        WriteTextAtomic(savednadesPath, updatedJson);
                        RefreshNadeMarkersIfActive(player);

                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupimportedsuccess", lineupName));
                    }
                    else
                    {
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupinvalidcode"));
                    }
                }
                catch (JsonException ex)
                {
                    Log($"Error handling JSON: {ex.Message}");
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.jsonerror"));
                }
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $".importnade <code>"));
            }
        }

        // Read savednades.json, tolerating its absence. On a fresh server (or before
        // the first .savenade) the file does not exist yet; File.ReadAllText would throw
        // FileNotFoundException, which the callers' catch (JsonException) does NOT cover,
        // crashing .listnades/.loadnade/.delnade/.importnade. Returning "{}" yields an
        // empty dict so the normal "no lineups" branches fire instead.
        private static string ReadSavedNadesJson(string path)
            => File.Exists(path) ? File.ReadAllText(path) : "{}";

        // Write a lineup file through a temp file and a rename. File.WriteAllText truncates the
        // file first, so a server that was killed or crashed mid-write left it empty or cut off,
        // and every saved lineup was gone.
        private static void WriteTextAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            File.Move(tmp, path, overwrite: true);
            _lineupFileWrites++;
        }

        // Parsed copies of the lineup files (savednades.json, grenadelibrary.json) for the callers
        // that only READ them: the marks of .shownades are rebuilt from these on every save, delete,
        // viewer change and round restart, and .nextnade / .prevnade read them on every press. Each
        // of those parsed the whole file (every owner, every map). A copy is used again while no
        // write went through WriteTextAtomic and the file's time and size are what they were (an
        // edit by hand or by a panel). Game thread only.
        //
        // The dictionary is SHARED: a caller must not change it. Everything that changes a lineup
        // parses its own copy with ReadSavedNadesJson, as before.
        private static int _lineupFileWrites;
        private readonly Dictionary<string, (int Writes, DateTime Mtime, long Length, Dictionary<string, Dictionary<string, Dictionary<string, string>>> Data)> _lineupFileCache = new();

        private Dictionary<string, Dictionary<string, Dictionary<string, string>>>? ReadLineupFileShared(string path)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                _lineupFileCache.Remove(path);
                return null;
            }
            DateTime mtime = file.LastWriteTimeUtc;
            long length = file.Length;
            if (_lineupFileCache.TryGetValue(path, out var hit) && hit.Writes == _lineupFileWrites && hit.Mtime == mtime && hit.Length == length)
                return hit.Data;
            // A parse error goes to the caller (they all catch it), and nothing is cached.
            _lineupFileCache.Remove(path);
            var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(File.ReadAllText(path));
            if (data != null)
                _lineupFileCache[path] = (_lineupFileWrites, mtime, length, data);
            return data;
        }

        private void HandleListNadesCommand(CCSPlayerController? player, string nadeFilter)
        {
            if (!isPractice || player == null)
                return;

            string savednadesfileName = MatchZyCfgRel("savednades.json");
            string savednadesPath = Path.Join(Server.GameDirectory + "/csgo/cfg", savednadesfileName);

            try
            {
                string existingJson = ReadSavedNadesJson(savednadesPath);

                var savedNadesDict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(existingJson) ?? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.lineuplistheader", Server.MapName));

                var ordered = OrderedLineupsForMap(player, savedNadesDict, nadeFilter);
                if (ordered.Count == 0)
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nosavedlineups", Server.MapName));
                }
                else
                {
                    for (int i = 0; i < ordered.Count; i++)
                    {
                        string type = ordered[i].Info.TryGetValue("Type", out var t) ? t : "";
                        string name = ordered[i].Name;
                        // #N [Type] .ln <Name> or .ln #N
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.lineuplistentry", i + 1, type, name));
                    }
                }
            }
            catch (JsonException ex)
            {
                Log($"Error handling JSON: {ex.Message}");
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.jsonerror"));
            }
        }

        // group: the savednades.json owner key ("default" or a SteamID) when the caller already knows
        // which lineup it means (.ln #N, the nades menu); null searches the player's own, then default.
        private void HandleLoadNadeCommand(CCSPlayerController? player, string loadNadeName, string? group = null)
        {
            if (!isPractice || player == null || !IsPlayerValid(player))
                return;
            // Covers the chat .ln path and the nades menu too, not only css_loadnade.
            if (!CanPracticeTeleport(player))
                return;

            if (!string.IsNullOrWhiteSpace(loadNadeName))
            {
                string playerSteamID = player.SteamID.ToString();

                string savednadesfileName = MatchZyCfgRel("savednades.json");
                string savednadesPath = Path.Join(Server.GameDirectory + "/csgo/cfg", savednadesfileName);

                try
                {
                    string existingJson = ReadSavedNadesJson(savednadesPath);

                    var savedNadesDict = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, Dictionary<string, string>>>>(existingJson) ?? new Dictionary<string, Dictionary<string, Dictionary<string, string>>>();

                    // Load by index: .ln #3 or .ln 3 -> the 3rd lineup as numbered by .listnades.
                    string idxArg = loadNadeName.Trim().TrimStart('#');
                    if (int.TryParse(idxArg, out int loadIdx))
                    {
                        var ordered = OrderedLineupsForMap(player, savedNadesDict, "");
                        if (loadIdx >= 1 && loadIdx <= ordered.Count)
                        {
                            loadNadeName = ordered[loadIdx - 1].Name;
                            group = ordered[loadIdx - 1].Steam;
                        }
                        else
                        {
                            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadenotfound", loadNadeName));
                            return;
                        }
                    }

                    bool lineupFound = false;
                    bool lineupOnWrongMap = false;

                    // Resolve which lineup is meant before loading anything: an exact name in either
                    // group wins, then the closest name across both groups if it is close enough. It
                    // used to take the player's own closest name first, so clicking a shared lineup
                    // (or a typo) loaded an unrelated personal lineup.
                    string[] groups = group != null ? new[] { group } : new[] { playerSteamID, "default" };
                    var namesByGroup = groups
                        .Where(g => savedNadesDict.ContainsKey(g))
                        .Select(g => (Group: g, Names: savedNadesDict[g].Where(n => n.Value.ContainsKey("Map") && n.Value["Map"] == Server.MapName).Select(n => n.Key).ToList()))
                        .ToList();
                    string? resolvedGroup = null;
                    string? resolvedName = null;
                    foreach (var (g, names) in namesByGroup)
                    {
                        string? exact = names.FirstOrDefault(n => string.Equals(n, loadNadeName, StringComparison.OrdinalIgnoreCase));
                        if (exact != null)
                        {
                            resolvedGroup = g;
                            resolvedName = exact;
                            break;
                        }
                    }
                    if (resolvedName == null)
                    {
                        var all = namesByGroup.SelectMany(x => x.Names.Select(n => (x.Group, Name: n))).ToList();
                        string? fuzzy = StringSimilarity.FindMatchingName(loadNadeName, all.Select(x => x.Name).ToList());
                        if (fuzzy != null)
                        {
                            resolvedName = fuzzy;
                            resolvedGroup = all.First(x => x.Name == fuzzy).Group;
                        }
                    }
                    // Nothing of the player's own or shared by that name: the lineups other players
                    // saved on this map (matchzy_practice_lineups_visible_to_all). They come last, so
                    // a name the player uses themselves never loads someone else's lineup.
                    if (resolvedName == null && group == null && practiceLineupsVisibleToAll.Value)
                    {
                        var others = savedNadesDict
                            .Where(g => g.Key != playerSteamID && g.Key != "default")
                            .OrderBy(g => g.Key, StringComparer.Ordinal)
                            .SelectMany(g => g.Value
                                .Where(n => n.Value.TryGetValue("Map", out var m) && m == Server.MapName)
                                .Select(n => (Group: g.Key, Name: n.Key)))
                            .ToList();
                        var hit = others.FirstOrDefault(x => string.Equals(x.Name, loadNadeName, StringComparison.OrdinalIgnoreCase));
                        if (hit.Name == null)
                        {
                            string? fuzzy = StringSimilarity.FindMatchingName(loadNadeName, others.Select(x => x.Name).ToList());
                            if (fuzzy != null)
                                hit = others.First(x => x.Name == fuzzy);
                        }
                        if (hit.Name != null)
                        {
                            resolvedGroup = hit.Group;
                            resolvedName = hit.Name;
                            groups = new[] { hit.Group };
                        }
                    }

                    foreach (string currentSteamID in groups)
                    {
                        if (currentSteamID == resolvedGroup && savedNadesDict.ContainsKey(currentSteamID))
                        {
                            string nearestName = resolvedName!;

                            if (savedNadesDict[currentSteamID].ContainsKey(nearestName))
                            {
                                var lineupInfo = savedNadesDict[currentSteamID][nearestName];

                                // Check if the lineup contains the "Map" key and if it matches the current map
                                if (lineupInfo.ContainsKey("Map") && lineupInfo["Map"] == Server.MapName)
                                {
                                    // Parse position and angle. A malformed entry used to throw a
                                    // FormatException the JsonException handler did not catch.
                                    if (!LineupFormat.TryParse(lineupInfo.GetValueOrDefault("Position"), out float px, out float py, out float pz)
                                        || !LineupFormat.TryParse(lineupInfo.GetValueOrDefault("Angles"), out float ax, out float ay, out float az))
                                    {
                                        Log($"[LoadNade] Lineup '{nearestName}' has an invalid position or angle; skipping.");
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.lineupinvalidpos", nearestName));
                                        return;
                                    }
                                    Vector loadedPlayerPos = new Vector(px, py, pz);
                                    QAngle loadedPlayerAngle = new QAngle(ax, ay, az);

                                    // Issues #391/#393 (AG2): teleport to the
                                    // lineup position and clear any stuck throw
                                    // pose via a weapon re-deploy (no respawn).
                                    // The grenade is re-deployed by classname
                                    // (CS2 `slotN` grenade commands are dead).
                                    // Imported lineups (.importnade) carry no Type; default to smoke.
                                    string nadeType = lineupInfo.TryGetValue("Type", out var storedType) ? storedType : "Smoke";
                                    bool isCT = player.TeamNum == (byte)CsTeam.CounterTerrorist;
                                    string nadeWeapon = nadeType switch
                                    {
                                        "Flash" => "weapon_flashbang",
                                        "Smoke" => "weapon_smokegrenade",
                                        "HE" => "weapon_hegrenade",
                                        "Decoy" => "weapon_decoy",
                                        "Molly" => isCT ? "weapon_incgrenade" : "weapon_molotov",
                                        _ => "weapon_smokegrenade",
                                    };
                                    TeleportAndClearPose(player, loadedPlayerPos, loadedPlayerAngle, wantDucked: false, deployWeapon: nadeWeapon, giveDeploy: true);
                                    ShowNadeTutorial(player, nearestName, nadeType, LineupThrowLabel(lineupInfo, loadedPlayerPos), loadedPlayerPos, loadedPlayerAngle,
                                        lineupInfo.GetValueOrDefault("NadePos") ?? "", lineupInfo.GetValueOrDefault("NadeVel") ?? "");

                                    string? lineupDesc = lineupInfo.ContainsKey("Desc") ? lineupInfo["Desc"] : null;

                                    // Print messages
                                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineuploadedsuccess", nearestName));
                                    // Another player's lineup: say whose, and how to keep it.
                                    if (currentSteamID != playerSteamID && currentSteamID != "default")
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupcopyhint", nearestName, LineupOwnerLabel(currentSteamID, savedNadesDict[currentSteamID])));

                                    if (!string.IsNullOrWhiteSpace(lineupDesc))
                                    {
                                        player.PrintToCenter($"{lineupDesc}");
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.lineupdesc", lineupDesc));
                                    }

                                    lineupFound = true;
                                    break;
                                }
                                else
                                {
                                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadenotfoundonmap", nearestName));
                                    lineupOnWrongMap = true;
                                }
                            }
                        }
                    }

                    if (!lineupFound && !lineupOnWrongMap)
                    {
                        // Lineup not found
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadenotfound", loadNadeName));
                    }
                }
                catch (Exception ex)
                {
                    // Any failure (unreadable savednades.json, ...) used to leave the player without a reply.
                    Log($"[LoadNade] {ex.Message}");
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.nadenotfound", loadNadeName));
                }
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.loadnadenotfound"));
            }
        }

        // Spawn marker = a flat square outline on the floor (4 beams) plus the spawn number floating
        // above it, so the number to use with .spawn / css_spawn is visible in the world.
        const float spawnMarkerHalfSize = SpawnPickLogic.HalfSize;   // 32u box = player hull footprint
        // Lift the box +8u off the floor (issue MatchZy-Enhanced#11): at +0 the marker sinks under
        // shallow water (e.g. de_ancient) and is invisible.
        const float spawnMarkerFloorLift = SpawnPickLogic.FloorLift;
        const float spawnMarkerLabelHeight = SpawnPickLogic.LabelHeight;
        // Floor lookup: nav mesh point within this range of the spawn, and no further than
        // spawnMarkerMaxFloorDrop below/above it (a different floor level is not this spawn's floor).
        const float spawnMarkerNavSearchDistance = 128.0f;
        const float spawnMarkerMaxFloorDrop = 32.0f;
        const float spawnMarkerMinTraceDrop = 1.5f;
        const float spawnMarkerMaxTraceDrop = 256.0f;
        // Standing inside a box (this far up from its floor) + USE snaps onto that spawn.
        const float spawnMarkerStandInHeight = SpawnPickLogic.StandInHeight;

        // Per drawn marker, indexed like activeSpawnMarkers: the entities to recolor on hover.
        sealed class SpawnMarkerVisual
        {
            public required string Side;
            public required int Number;
            public required Color BaseColor;
            public readonly List<uint> Edges = new();
            public uint Label;
            public bool Highlighted;
            public float FloorZ;
            public float X, Y;
            public bool Hidden;
        }
        readonly List<SpawnMarkerVisual> spawnMarkerVisuals = new();
        static readonly Color spawnMarkerHoverColor = Color.Lime;
        // Beams always face the camera, so a wide edge stands up like the side of a box. One thin
        // square in the floor plane reads as a flat outline. (Two squares a few units apart were
        // tried as a band: the lines crossed at the corners and looked messy up close.)
        const float spawnMarkerEdgeWidth = 2.0f;

        public void ShowSpawnMarker(Position spawn, Color color, int number, string side)
        {
            var visual = new SpawnMarkerVisual { Side = side, Number = number, BaseColor = color };
            spawnMarkerVisuals.Add(visual);
            Vector p = spawn.PlayerPosition;
            visual.FloorZ = SpawnMarkerFloorZ(p);
            visual.X = p.X;
            visual.Y = p.Y;
            float z = visual.FloorZ + spawnMarkerFloorLift;
            foreach (float half in new[] { spawnMarkerHalfSize })
            {
                foreach (uint raw in DrawFloorBox(p.X, p.Y, z, half, color, spawn.PlayerAngle.Y, spawnMarkerEdgeWidth, followFloor: true))
                {
                    spawnMarkerEntities.Add(raw);
                    visual.Edges.Add(raw);
                }
            }

            var text = Utilities.CreateEntityByName<CPointWorldText>("point_worldtext");
            if (text == null)
                return;
            text.MessageText = number.ToString();
            text.Color = color;
            text.FontName = "Arial Bold";
            // The wrapper properties are get-only and default to off/0 (invisible label): schema-set them.
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_bEnabled", true);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flFontSize", 80.0f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flWorldUnitsPerPx", 0.25f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_bFullbright", true);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nJustifyHorizontal", 1);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nJustifyVertical", 1);
            // Billboard + roll 90 = upright and facing every viewer, never mirrored.
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nReorientMode", 1);
            Vector labelPos = new Vector(p.X, p.Y, visual.FloorZ + spawnMarkerLabelHeight);
            text.Teleport(labelPos, new QAngle(0, 0, 90), new Vector(0, 0, 0));
            text.DispatchSpawn();
            spawnMarkerEntities.Add(text.EntityHandle.Raw);
            visual.Label = text.EntityHandle.Raw;
        }

        // A flat square outline (4 beams) centered on (cx, cy) at height z. Returns the raw entity
        // handles so the caller can track and remove them. Shared by .showspawns and .showbotspawn.
        // yaw turns the square around its centre, so it lines up with the way the spawn faces.
        // followFloor: each corner sits on the floor below it. On a slope, steps or a kerb a flat
        // square at the height of its centre ran into the ground on the uphill side, so only part
        // of the outline showed.
        private List<uint> DrawFloorBox(float cx, float cy, float z, float halfSize, Color color, float yaw = 0.0f, float width = 4.0f, bool followFloor = false)
        {
            var handles = new List<uint>(4);
            float h = halfSize;
            float rad = yaw * MathF.PI / 180.0f;
            float cos = MathF.Cos(rad), sin = MathF.Sin(rad);
            // Corners in order, each edge runs from corner i to corner i+1.
            var local = new (float X, float Y)[] { (-h, -h), (h, -h), (h, h), (-h, h) };
            var corners = new (float X, float Y)[4];
            for (int c = 0; c < 4; c++)
                corners[c] = (cx + local[c].X * cos - local[c].Y * sin, cy + local[c].X * sin + local[c].Y * cos);
            var cornerZ = new float[] { z, z, z, z };
            if (followFloor)
            {
                for (int c = 0; c < 4; c++)
                {
                    try
                    {
                        // From a little above the box to a step below it. A hit outside that
                        // range is a wall, a body or a ledge far down: that corner keeps the
                        // height of the centre.
                        var top = new System.Numerics.Vector3(corners[c].X, corners[c].Y, z + 18f);
                        var bottom = new System.Numerics.Vector3(corners[c].X, corners[c].Y, z - 40f);
                        if (FinderTrace(top, bottom, out var hit, out _, out _) && hit.Z < z + 12f && hit.Z > z - 36f)
                            cornerZ[c] = hit.Z + spawnMarkerFloorLift;
                    }
                    catch
                    {
                        // No trace API: flat box.
                    }
                }
            }
            for (int i = 0; i < 4; i++)
            {
                var a = corners[i];
                var b = corners[(i + 1) % 4];
                CBeam? beam = Utilities.CreateEntityByName<CBeam>("beam");
                if (beam == null)
                {
                    Log($"Failed to create beam for a floor marker");
                    break;
                }
                beam.LifeState = 1;
                beam.Width = width;
                beam.Render = color;
                beam.EndPos.X = b.X;
                beam.EndPos.Y = b.Y;
                beam.EndPos.Z = cornerZ[(i + 1) % 4];
                beam.Teleport(new Vector(a.X, a.Y, cornerZ[i]), new QAngle(0, 0, 0), new Vector(0, 0, 0));
                beam.DispatchSpawn();
                handles.Add(beam.EntityHandle.Raw);
            }
            return handles;
        }

        // Spawn entities often sit a few units above the floor, so a box drawn at the spawn origin
        // floated. Use the nav mesh floor under the spawn instead; fall back to the spawn origin
        // when there is no nav mesh, the nearest nav point is on another level, or the running
        // CounterStrikeSharp build has no nav API (older stock builds).
        //
        // Cost: CCSNavArea.GetClosestNavArea rebuilds the area list and allocates two native
        // Vectors (Min/Max) per area on EVERY call. Once per spawn inside .showspawns that took
        // ~570 ms and the client was dropped (NETWORK_DISCONNECT_OVERFLOW). So the area bounds are
        // read once per map into plain floats, the floor height is cached per position, and the
        // cache is warmed when practice starts.
        private readonly record struct NavBounds(float MinX, float MinY, float MinZ, float MaxX, float MaxY, float MaxZ, IntPtr Area);
        private static List<NavBounds>? navBoundsCache;
        private static readonly Dictionary<(float X, float Y, float Z), float> spawnFloorZCache = new();

        private static float SpawnMarkerFloorZ(Vector spawn)
        {
            var key = (spawn.X, spawn.Y, spawn.Z);
            if (spawnFloorZCache.TryGetValue(key, out float cached))
                return cached;
            float floorZ = spawn.Z;
            // A player-sized box dropped from the spawn point lands where a spawning player
            // stands. Mappers put spawn entities well above a sloped floor (T spawn on de_dust2),
            // and the nav lookup below gave up on those (more than spawnMarkerMaxFloorDrop away,
            // or the closest point of a sloped area is not the one straight below), so the box
            // and the number hung in the air.
            try
            {
                var from = new System.Numerics.Vector3(spawn.X, spawn.Y, spawn.Z);
                if (FinderPlayerDrop(from, null, out var feet, out _))
                {
                    float drop = spawn.Z + 2f - feet.Z;
                    // Less than that: the drop started inside something, in practice the player or
                    // bot standing on this spawn. The boxes are drawn the moment practice starts,
                    // when everyone still stands on a spawn, and that box was left at the height
                    // of the spawn entity, in the air. Measured again through whoever stands there.
                    if (drop < spawnMarkerMinTraceDrop)
                    {
                        var occupant = PawnStandingOnSpawn(spawn);
                        if (occupant == null || !FinderPlayerDrop(from, occupant, out feet, out _))
                            return NavOrSpawnFloorZ(spawn);
                        drop = spawn.Z + 2f - feet.Z;
                        // Still blocked (a second body, a prop): not cached, measured again next time.
                        if (drop < spawnMarkerMinTraceDrop)
                            return NavOrSpawnFloorZ(spawn);
                    }
                    if (drop <= spawnMarkerMaxTraceDrop)
                    {
                        spawnFloorZCache[key] = feet.Z;
                        return feet.Z;
                    }
                }
            }
            catch
            {
                // CounterStrikeSharp build without the trace API: the nav lookup below.
            }
            floorZ = NavOrSpawnFloorZ(spawn);
            spawnFloorZCache[key] = floorZ;
            return floorZ;
        }

        // The living pawn whose body covers this spawn point, or null.
        private static CCSPlayerPawn? PawnStandingOnSpawn(Vector spawn)
        {
            foreach (var p in Utilities.GetPlayers())
            {
                if (p == null || !p.IsValid || !p.PawnIsAlive)
                    continue;
                var pawn = p.PlayerPawn.Value;
                var o = pawn?.AbsOrigin;
                if (pawn == null || !pawn.IsValid || o == null)
                    continue;
                float dx = o.X - spawn.X, dy = o.Y - spawn.Y, dz = o.Z - spawn.Z;
                if (dx * dx + dy * dy <= 34f * 34f && dz > -80f && dz < 80f)
                    return pawn;
            }
            return null;
        }

        // Where a player stands on this spawn. Spawn entities can sit well above the floor (the
        // engine lets a spawning player fall during freeze time), so a teleport to the entity
        // origin left the player in the air above the .showspawns box.
        private static Vector SpawnStandPosition(Vector spawn)
        {
            float floorZ = SpawnMarkerFloorZ(spawn);
            return floorZ < spawn.Z ? new Vector(spawn.X, spawn.Y, floorZ + 1.0f) : spawn;
        }

        private static float NavOrSpawnFloorZ(Vector spawn)
        {
            try
            {
                float? navZ = NavFloorZ(spawn.X, spawn.Y, spawn.Z);
                if (navZ.HasValue && Math.Abs(navZ.Value - spawn.Z) <= spawnMarkerMaxFloorDrop)
                    return navZ.Value;
            }
            catch
            {
                // Missing nav API or no nav mesh: keep the spawn origin.
            }
            return spawn.Z;
        }

        // Map change: the nav mesh and the spawn positions are the new map's.
        private static void ForgetNavFloorCache()
        {
            navBoundsCache = null;
            spawnFloorZCache.Clear();
        }

        // Fill the floor cache for every competitive spawn. Called a moment after practice starts,
        // so .showspawns itself only does dictionary lookups.
        private void WarmSpawnFloorCache()
        {
            foreach (var list in spawnsData.Values)
                foreach (var spawn in list)
                    SpawnMarkerFloorZ(spawn.PlayerPosition);
        }

        // Own NoInlining methods so a CounterStrikeSharp build without CCSNavArea only fails here,
        // inside the caller's try, instead of when the caller is JIT-compiled.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static float? NavFloorZ(float x, float y, float z)
        {
            var bounds = navBoundsCache ??= ReadNavBounds();
            float maxDistSq = spawnMarkerNavSearchDistance * spawnMarkerNavSearchDistance;
            float bestDistSq = float.MaxValue;
            IntPtr best = IntPtr.Zero;
            foreach (var b in bounds)
            {
                // Distance from the point to the area's bounding box (0 inside).
                float dx = Math.Max(Math.Max(b.MinX - x, 0.0f), x - b.MaxX);
                float dy = Math.Max(Math.Max(b.MinY - y, 0.0f), y - b.MaxY);
                float dz = Math.Max(Math.Max(b.MinZ - z, 0.0f), z - b.MaxZ);
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq > maxDistSq || distSq >= bestDistSq)
                    continue;
                bestDistSq = distSq;
                best = b.Area;
            }
            if (best == IntPtr.Zero)
                return null;
            return new CCSNavArea(best).GetClosestPoint(new Vector(x, y, z)).Z;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static List<NavBounds> ReadNavBounds()
        {
            var areas = CCSNavArea.GetAllNavAreas();
            var result = new List<NavBounds>(areas.Count);
            foreach (var area in areas)
            {
                Vector min = area.Min, max = area.Max;
                result.Add(new NavBounds(min.X, min.Y, min.Z, max.X, max.Y, max.Z, area.Handle));
            }
            return result;
        }

        // A beam with one end behind the viewer is drawn as a huge band across the whole screen
        // (seen live: standing on or next to a spawn box covered the view in its colour). The
        // outline of a box is therefore not drawn while a player stands this close to it; the
        // number stays. Shared entities: it is hidden for everyone, which only matters to someone
        // watching the exact box another player stands on.
        const float spawnMarkerHideDistance = 110.0f;
        const float spawnMarkerHideHeight = 160.0f;

        private void SetSpawnMarkerHidden(SpawnMarkerVisual visual, bool hidden)
        {
            if (visual.Hidden == hidden)
                return;
            visual.Hidden = hidden;
            const uint EF_NODRAW = 0x20;
            foreach (uint raw in visual.Edges)
            {
                var beam = new CHandle<CBeam>(raw).Value;
                if (beam == null || !beam.IsValid)
                    continue;
                beam.Effects = hidden ? beam.Effects | EF_NODRAW : beam.Effects & ~EF_NODRAW;
                Utilities.SetStateChanged(beam, "CBaseEntity", "m_fEffects");
            }
        }

        // Recolor one marker's box and number (hover highlight). Shared entities, so every player
        // sees it; in practice that only shows where someone is aiming.
        private void SetSpawnMarkerHighlight(SpawnMarkerVisual visual, bool on)
        {
            if (visual.Highlighted == on)
                return;
            visual.Highlighted = on;
            Color color = on ? spawnMarkerHoverColor : visual.BaseColor;
            foreach (uint raw in visual.Edges)
            {
                var beam = new CHandle<CBeam>(raw).Value;
                if (beam == null || !beam.IsValid)
                    continue;
                beam.Render = color;
                beam.Width = on ? spawnMarkerEdgeWidth + 1.0f : spawnMarkerEdgeWidth;
                Utilities.SetStateChanged(beam, "CBaseModelEntity", "m_clrRender");
                Utilities.SetStateChanged(beam, "CBeam", "m_fWidth");
            }
            // Label 0 = no number drawn (extra spawn); a zero handle would resolve to the world entity.
            var label = visual.Label == 0 ? null : new CHandle<CPointWorldText>(visual.Label).Value;
            if (label != null && label.IsValid)
            {
                label.Color = color;
                Utilities.SetStateChanged(label, "CPointWorldText", "m_Color");
            }
        }

        // While markers are shown: highlight the marker each player aims at and print which spawn
        // USE would take them to. 0.1s poll, only alive while markers are drawn.
        CounterStrikeSharp.API.Modules.Timers.Timer? spawnMarkerHoverTimer = null;
        readonly Dictionary<int, int> spawnMarkerAimedByPlayer = new();

        private void StartSpawnMarkerHover()
        {
            spawnMarkerHoverTimer?.Kill();
            spawnMarkerHoverTimer = AddTimer(0.1f, SpawnMarkerHoverTick, TimerFlags.REPEAT | TimerFlags.STOP_ON_MAPCHANGE);
        }

        private void StopSpawnMarkerHover()
        {
            spawnMarkerHoverTimer?.Kill();
            spawnMarkerHoverTimer = null;
            spawnMarkerAimedByPlayer.Clear();
        }

        private int _spawnMarkerAliveCheck;

        private void SpawnMarkerHoverTick()
        {
            try
            {
                if (!spawnMarkersActive || !isPractice)
                    return;
                // Self-heal twice a second, whatever removed the boxes: the redraw on round_start
                // alone did not bring them back after .rs / .rr. Next frame, because the redraw
                // restarts this timer.
                if (++_spawnMarkerAliveCheck >= 5)
                {
                    _spawnMarkerAliveCheck = 0;
                    if (!SpawnMarkerEntitiesAlive())
                    {
                        Server.NextFrame(RedrawLostPracticeMarkers);
                        return;
                    }
                }
                // Reused: this runs ten times a second for as long as the markers are shown.
                var hovered = _spawnHoverScratch;
                var eyes = _spawnHoverEyes;
                hovered.Clear();
                eyes.Clear();
                foreach (var player in TickPlayers())
                {
                    if (!IsHumanPlayerValid(player) || !player.UserId.HasValue)
                        continue;
                    var origin = player.PlayerPawn.Value?.AbsOrigin;
                    if (origin != null)
                        eyes.Add((origin.X, origin.Y, origin.Z));
                    int uid = player.UserId.Value;
                    int index = TargetSpawnMarkerIndex(player);
                    if (index >= 0)
                        hovered.Add(index);
                    spawnMarkerAimedByPlayer.TryGetValue(uid, out int previous);
                    // Stored +1 so a missing entry (0) means "aiming at nothing".
                    if (previous == index + 1)
                        continue;
                    spawnMarkerAimedByPlayer[uid] = index + 1;
                    if (index >= 0 && index < spawnMarkerVisuals.Count)
                    {
                        var v = spawnMarkerVisuals[index];
                        if (v.Number > 0 && !IsCenterMenuOpen(player))
                            player.PrintToCenter(Localizer.ForPlayer(player, "matchzy.pm.spawnmarkeraim", v.Side, v.Number));
                    }
                }
                for (int i = 0; i < spawnMarkerVisuals.Count; i++)
                {
                    var v = spawnMarkerVisuals[i];
                    SetSpawnMarkerHighlight(v, hovered.Contains(i));
                    bool near = false;
                    foreach (var e in eyes)
                    {
                        float dx = e.X - v.X, dy = e.Y - v.Y;
                        if (dx * dx + dy * dy < spawnMarkerHideDistance * spawnMarkerHideDistance
                            && Math.Abs(e.Z - v.FloorZ) < spawnMarkerHideHeight)
                        {
                            near = true;
                            break;
                        }
                    }
                    SetSpawnMarkerHidden(v, near);
                }
            }
            catch (Exception e)
            {
                Log($"[SpawnMarkerHover] {e.Message}");
            }
        }

        // Only the entities ShowSpawnMarker drew. Bot-position, coach-spawn, grenade-arc and landing
        // markers share the "beam" designer name but have their own owners/toggles, so a
        // designer-wide sweep here left those toggles on with dead entity refs. Stored as raw
        // entity handles (index + serial) so a stale entry after a map change resolves to null
        // instead of a dangling pointer.
        readonly List<uint> spawnMarkerEntities = new();

        // A round restart (.rs / .rr, mp_restartgame) cleans up the map and takes the beams, world
        // texts and glow props of the practice markers with it, while the plugin still had them
        // down as shown: no boxes, and E on a spawn did nothing visible. Drawn again when the
        // new round starts, only when they were on and their entities are gone.
        private void RestorePracticeMarkersAfterRoundRestart()
        {
            if (!isPractice || isDryRun || (!spawnMarkersActive && !grenadeLibraryActive))
                return;
            Server.NextFrame(RedrawLostPracticeMarkers);
            // Once more shortly after, for a cleanup that lands a few frames behind the event.
            AddTimer(0.5f, RedrawLostPracticeMarkers, TimerFlags.STOP_ON_MAPCHANGE);
        }

        private void RedrawLostPracticeMarkers()
        {
            if (!isPractice || isDryRun)
                return;
            try
            {
                if (spawnMarkersActive && !SpawnMarkerEntitiesAlive())
                    ShowAllSpawnMarkers(keepNadeMarkers: true);
                if (grenadeLibraryActive && NadeMarkersAllGone())
                {
                    var viewer = Utilities.GetPlayers().FirstOrDefault(p => IsPlayerValid(p) && _nadeViewers.Contains(p.SteamID));
                    if (viewer != null)
                        RefreshNadeMarkersIfActive(viewer);
                }
            }
            catch (Exception e)
            {
                Log($"[PracticeMarkers] redraw after round restart: {e.Message}");
            }
        }

        // Every drawn lineup mark has been removed by the game (and there were some).
        private bool NadeMarkersAllGone()
        {
            if (nadeMarkerEntities.Count == 0)
                return false;
            foreach (var ent in nadeMarkerEntities)
            {
                if (ent != null && ent.IsValid)
                    return false;
            }
            return true;
        }

        private bool SpawnMarkerEntitiesAlive()
        {
            foreach (uint raw in spawnMarkerEntities)
            {
                var ent = new CHandle<CBaseEntity>(raw).Value;
                if (ent == null || !ent.IsValid)
                    return false;
            }
            return spawnMarkerEntities.Count > 0;
        }

        private void ClearSpawnMarkerEntities()
        {
            foreach (uint raw in spawnMarkerEntities)
            {
                var ent = new CHandle<CBaseEntity>(raw).Value;
                if (ent != null && ent.IsValid)
                    SafeRemoveEntity(ent, "spawnmarker");
            }
            spawnMarkerEntities.Clear();
            spawnMarkerVisuals.Clear();
            activeSpawnMarkers.Clear();
            StopSpawnMarkerHover();
        }

        public void RemoveSpawnBeams()
        {
            ClearSpawnMarkerEntities();
            // Full teardown: also disarm the +use interaction. Every mode-transition path
            // (match start, prac restart, sleep, map change) already calls RemoveSpawnBeams,
            // so folding the flag/list reset here disarms interaction on all of them.
            spawnMarkersActive = false;
            activeSpawnMarkers.Clear();
            // Also tear down grenade-library markers (same mode-transition paths).
            HideNadeMarkers();
        }

        // #F self-flash: throw a flashbang at your own face for pop-flash reaction reps
        // (no teammate/bind needed). Spawns a flashbang_projectile at eye height moving
        // forward a hair so it arms and pops in front of you. Marked Globalname="custom"
        // so OnEntitySpawned does NOT record it into the .last/.rt nade history.
        [ConsoleCommand("css_blind", "Throw a flashbang at yourself (pop-flash reaction practice)")]
        public void OnSelfFlashCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue || player.PlayerPawn.Value == null)
                return;
            if (player.TeamNum != (byte)CsTeam.CounterTerrorist && player.TeamNum != (byte)CsTeam.Terrorist)
                return;
            var pawn = player.PlayerPawn.Value;
            if (pawn.AbsOrigin == null)
                return;

            Vector origin = pawn.AbsOrigin;
            QAngle ang = pawn.EyeAngles;
            double pitch = ang.X * Math.PI / 180.0;
            double yaw = ang.Y * Math.PI / 180.0;
            float fx = (float)(Math.Cos(pitch) * Math.Cos(yaw));
            float fy = (float)(Math.Cos(pitch) * Math.Sin(yaw));
            float fz = (float)(-Math.Sin(pitch));
            Vector spawnPos = new Vector(origin.X + fx * 20f, origin.Y + fy * 20f, origin.Z + 62f);
            Vector velocity = new Vector(fx * 150f, fy * 150f, fz * 150f + 60f);

            var flash = Utilities.CreateEntityByName<CFlashbangProjectile>("flashbang_projectile");
            if (flash == null)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.selfflashfail"));
                return;
            }
            flash.DispatchSpawn();
            flash.InitialPosition.X = spawnPos.X;
            flash.InitialPosition.Y = spawnPos.Y;
            flash.InitialPosition.Z = spawnPos.Z;
            flash.InitialVelocity.X = velocity.X;
            flash.InitialVelocity.Y = velocity.Y;
            flash.InitialVelocity.Z = velocity.Z;
            flash.Teleport(spawnPos, new QAngle(0, 0, 0), velocity);
            flash.Globalname = "custom";
            flash.TeamNum = player.TeamNum;
            flash.Thrower.Raw = player.PlayerPawn.Raw;
            flash.OriginalThrower.Raw = player.PlayerPawn.Raw;
            flash.OwnerEntity.Raw = player.PlayerPawn.Raw;
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.selfflash"));
        }

        // #I wipe: clear this player's grenade throw history (.last / .back / .rt / .throwindex
        // sources) without leaving/re-entering practice.
        [ConsoleCommand("css_wipe", "Clears your grenade throw history")]
        [ConsoleCommand("css_clearnades", "Clears your grenade throw history")]
        public void OnWipeNadesCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            lastGrenadesData.Remove(userId);
            nadeSpecificLastGrenadeData.Remove(userId);
            lastGrenadeBackCursor.Remove(userId);
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nadeswiped"));
        }

        [ConsoleCommand("css_god", "Sets Infinite health for player")]
        public void OnGodCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !IsPlayerValid(player))
                return;

            if (player?.PlayerPawn?.IsValid != true || player.PlayerPawn.Value == null)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.godfailed"));
                return;
            }

            int currentHP = player.PlayerPawn.Value.Health;

            if (currentHP > 100)
            {
                player.PlayerPawn.Value.Health = 100;
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.godstate", Localizer.ForPlayer(player, "matchzy.cc.disabled")));
            }
            else
            {
                player.PlayerPawn.Value.Health = int.MaxValue - 100; // max 32bit int
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.godstate", Localizer.ForPlayer(player, "matchzy.cc.enabled")));
            }
        }

        [ConsoleCommand("css_prac", "Starts practice mode")]
        [ConsoleCommand("css_tactics", "Starts practice mode")]
        public void OnPracCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (DeferExternalModeCall(player, command, () => OnPracCommand(null, null)))
                return;
            if (!IsPlayerAdmin(player, "css_prac", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            if (matchStarted)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.pracmatchstarted"));
                return;
            }

            matchStarted = false;
            matchStartInProgress = false;
            isPlayOutEnabled = false;
            isPlayOutEnabled2 = false;
            isKnifeRound = false;
            isKnifeRequired = false;

            SetExplicitMode(2);
            StartPracticeMode();
        }

        [ConsoleCommand("css_dry", "Play normal rounds with $16,000 and a 6-second freeze time")]
        [ConsoleCommand("css_dryrun", "Play normal rounds with $16,000 and a 6-second freeze time")]
        public void OnDryRunCommand(CCSPlayerController? player, CommandInfo? command)
            => HandleDryRunCommand(player, command?.ArgString ?? "");

        // .dryrun [0-60]: the number is the freeze time (dryrun.cfg has 6).
        public void HandleDryRunCommand(CCSPlayerController? player, string arg)
        {
            if (!IsPlayerAdmin(player, "css_prac", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            if (!TryParseDryRunFreeze(arg, out int? freezeSeconds))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".dryrun [0-60]"));
                return;
            }

            if (matchStarted)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.dryrunmatchstarted"));
                return;
            }

            // If already in dryrun, just restart the round instead of blocking
            if (isDryRun)
            {
                HandleDryRunRestartRound(player, arg);
                return;
            }

            // Coming from practice: the same teardown as leaving practice for a match, or the
            // practice per-player settings (impacts, grenade preview) and the spawn / lineup markers
            // stayed on through the dryrun.
            if (isPractice)
            {
                ResetAllPlayerPracticeSettings(enteringPractice: false);
                CleanupAllCollisionTimers();
                RemoveSpawnBeams();
            }

            KickAllBotsProtectCSTV();
            pracUsedBots = new Dictionary<int, Dictionary<string, object>>();
            noFlashList = new();

            ExecUnpracCommands(); // reset practice-specific cvars
            ExecDryRunCFG(); // apply dry run cvars and restart
            // After the cfg, before the restart it queued lands, so round 1 already uses it.
            if (freezeSeconds is int freeze)
                SetDryRunFreezeTime(freeze);
            readyStatusHintTimer?.Kill();
            readyStatusHintTimer = null;
            ClearClanTags();
            ClearPracticeTimers();

            isPractice = false;
            isDryRun = true;
            // Xray is on by default in practice: a dry run is a real round, nobody glows through walls.
            // Next frame: killing the glow props re-enters the engine from the command.
            Server.NextFrame(ResetXray);
            autoStartLatched = true; // explicit mode choice; no autostart mode maps to dryrun, so leave the cvar alone

            // Start dryrun from an empty round-history strip - whatever practice/warmup left behind is
            // not part of this dryrun. The rounds played during the dryrun then build up normally.
            ScheduleRoundHistoryWipe();
        }

        [ConsoleCommand("css_exitdryrun", "Exit Dryrun (back to match warmup)")]
        [ConsoleCommand("css_exitdry", "Exit Dryrun (back to match warmup)")]
        [ConsoleCommand("css_stopdry", "Exit Dryrun (back to match warmup)")]
        [ConsoleCommand("css_enddry", "Exit Dryrun (back to match warmup)")]
        public void OnExitDryCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!IsPlayerAdmin(player, "css_exitdry", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            if (matchStarted)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.alreadymatchmode"));
                return;
            }
            // Only a running dryrun can be exited: in practice this used to restart the game and
            // throw everyone out of practice with an "exited dryrun" message.
            if (!isDryRun)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.nodryrun"));
                return;
            }

            ExecExitDryCFG();
            // Exit dryrun to match warmup, NOT back into practice. Dryrun is usually a pre-match test,
            // so returning to practice was surprising; land in the neutral match-warmup hub (same as
            // .exitprac) and let the admin run .prac themselves if they want practice again.
            isDryRun = false;
            StartMatchMode();
            HandlePlayoutConfig();
            // ExecExitDryCFG's mp_restartgame lands a few frames later and can re-stamp the round
            // counters after StartMatchMode's wipe, leaving the dryrun icons on the warmup scoreboard.
            ScheduleRoundHistoryWipe();
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.exitdry"));
        }

        [ConsoleCommand("css_spawn", "Teleport to provided spawn")]
        [ConsoleCommand("css_sp", "Teleport to provided spawn")]
        public void OnSpawnCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (spawnsData.Values.Any(list => list.Count == 0))
                GetSpawns();
            if (player == null || !player.PlayerPawn.IsValid)
                return;

            if (player.TeamNum == (byte)CsTeam.Spectator)
                return;

            if (command.ArgCount >= 2)
            {
                string commandArg = command.ArgByIndex(1);
                HandleSpawnCommand(player, commandArg, player.TeamNum, "spawn");
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!spawn <round>"));
            }
        }

        [ConsoleCommand("css_ctspawn", "Teleport to provided CT spawn")]
        public void OnCtSpawnCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (spawnsData.Values.Any(list => list.Count == 0))
                GetSpawns();
            if (player == null || !player.PlayerPawn.IsValid)
                return;

            if (player.TeamNum == (byte)CsTeam.Spectator)
                return;

            if (command.ArgCount >= 2)
            {
                string commandArg = command.ArgByIndex(1);
                HandleSpawnCommand(player, commandArg, (byte)CsTeam.CounterTerrorist, "ctspawn");
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!ctspawn <round>"));
            }
        }

        [ConsoleCommand("css_tspawn", "Teleport to provided T spawn")]
        public void OnTSpawnCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (spawnsData.Values.Any(list => list.Count == 0))
                GetSpawns();
            if (player == null || !player.PlayerPawn.IsValid)
                return;

            if (player.TeamNum == (byte)CsTeam.Spectator)
                return;

            if (command.ArgCount >= 2)
            {
                string commandArg = command.ArgByIndex(1);
                HandleSpawnCommand(player, commandArg, (byte)CsTeam.Terrorist, "tspawn");
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!tspawn <round>"));
            }
        }

        // Practice bots have no fixed cap: the free player slots are the limit. Listen servers can
        // report a bogus Server.MaxPlayers (1), so that value is not trusted there.
        private static int FreePracticeBotSlots()
        {
            int max = Server.MaxPlayers;
            if (max <= 1)
                return 64;
            int occupied = Utilities.GetPlayers().Count(p => p?.IsValid == true && p.Connected == PlayerConnectedState.Connected);
            return Math.Max(0, max - occupied);
        }

        // Cached so the "bots are disabled" line is logged once per load, not on every .bot.
        private static bool? noBotsFlag;

        /// <summary>
        /// True when the server was started with -nobots, which makes every bot command pointless.
        /// </summary>
        /// <remarks>
        /// This used to read Environment.GetCommandLineArgs() directly, which inside the
        /// CounterStrikeSharp host does not reliably return the server's real argv - so -nobots went
        /// unnoticed and .bot ran anyway. With bots disabled the engine still hands out a controller
        /// and pawn for bot_add but never gives it a player model: the result is solid, damageable
        /// and completely invisible. HasLaunchOption (Util/CssApiCompat.cs) asks the engine's own
        /// ICommandLine through the fork's CommandLine helper, falling back to /proc/self/cmdline.
        /// </remarks>
        private static bool IsNoBotsFlagSet()
        {
            if (noBotsFlag == null)
            {
                noBotsFlag = HasLaunchOption("-nobots") || HasLaunchOption("+nobots") || HasLaunchOption("nobots");
            }

            return noBotsFlag.Value;
        }

        /// <summary>
        /// Every mode cfg sets bot_quota 0. With bot_quota_mode normal and bots still in the game
        /// (practice bots, bots added with bot_add from the console), the engine's quota sweep then
        /// kicks fake clients until the count fits, and it counts the CSTV bot too: "CSTV kicked by
        /// Console" right after exec scrim.cfg, and GOTV was gone for the whole match. Kicking the
        /// real bots by userid first leaves the sweep nothing to remove.
        /// </summary>
        public void KickBotsBeforeQuotaReset()
        {
            if (Utilities.GetPlayers().Any(p => p?.IsValid == true && p.IsBot && !p.IsHLTV))
                KickAllBotsProtectCSTV();
        }

        /// <summary>
        /// Kick every quota/practice/warmup bot by userid instead of running a bare bot_kick. The bare
        /// form (and the quota housekeeping of bot_quota_mode normal) can also take out the CSTV bot,
        /// which kills GOTV and any running demo recording. Kicking each bot by userid skips the HLTV
        /// client entirely. The quota is dropped to 0 first, else bot_quota_mode normal refills the bots.
        /// </summary>
        public void KickAllBotsProtectCSTV()
        {
            Server.ExecuteCommand("bot_quota 0");
            foreach (var p in Utilities.GetPlayers())
            {
                if (p?.IsValid != true || !p.IsBot || p.IsHLTV || !p.UserId.HasValue) continue;
                // kickid by userid: bot names can repeat, and a bare bot_kick also takes the CSTV bot.
                Server.ExecuteCommand($"kickid {p.UserId.Value}");
            }
        }

        private bool CanSpawnAnotherBot(CCSPlayerController? player)
        {
            // Protect the CSTV bot: bot_add on a full server makes the engine free a slot, and the
            // slot it takes is the CSTV bot's - which kicks CSTV and kills GOTV/demo recording. Count
            // every occupied slot (humans, bots AND CSTV) and refuse the spawn when there is no free
            // slot left for the new bot. Only enforced while a CSTV client is actually connected:
            // with tv_enable 0 there is nothing to protect, and listen servers can report a bogus
            // Server.MaxPlayers (1), which made this guard refuse every bot spawn there.
            bool cstvConnected = Utilities.GetPlayers().Any(p => p?.IsValid == true && p.IsHLTV);
            int occupiedSlots = Utilities.GetPlayers().Count(p => p?.IsValid == true && p.Connected == PlayerConnectedState.Connected);
            if (cstvConnected && occupiedSlots + 1 > Server.MaxPlayers)
            {
                player?.PrintToChat($" {ChatColors.Green}[MatchZy] {ChatColors.White}{Localizer.ForPlayer(player, "matchzy.prac.serverfullbot", occupiedSlots, Server.MaxPlayers)}");
                Log($"[CanSpawnAnotherBot] Refused bot spawn: {occupiedSlots}/{Server.MaxPlayers} slots occupied, a bot_add would displace the CSTV bot.");
                return false;
            }
            return true;
        }

        [ConsoleCommand("css_bot", "Spawns a bot at the player's position")]
        public void OnBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(
                player, /*crouch*/
                false
            );
        }

        [ConsoleCommand("css_tbot", "Spawns a T bot at the player's position")]
        public void OnTBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(
                player, /*crouch*/
                false,
                CsTeam.Terrorist
            );
        }

        [ConsoleCommand("css_ctbot", "Spawns a CT bot at the player's position")]
        public void OnCtBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(
                player, /*crouch*/
                false,
                CsTeam.CounterTerrorist
            );
        }

        [ConsoleCommand("css_cbot", "Spawns a crouched bot at the player's position")]
        [ConsoleCommand("css_crouchbot", "Spawns a crouched bot at the player's position")]
        [ConsoleCommand("css_duckbot")]
        public void OnCrouchBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            // crouched, auto team, boost the player onto the crouched bot (spawn above it).
            AddBot(
                player, /*crouch*/
                true,
                boost: true
            );
        }

        [ConsoleCommand("css_tcrouchbot", "Spawns a crouched T bot at the player's position")]
        public void OnTCrouchBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(
                player, /*crouch*/
                true,
                CsTeam.Terrorist
            );
        }

        [ConsoleCommand("css_ctcrouchbot", "Spawns a crouched CT bot at the player's position")]
        public void OnCtCrouchBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(
                player, /*crouch*/
                true,
                CsTeam.CounterTerrorist
            );
        }

        [ConsoleCommand("css_boost", "Spawns a bot at the player's position and boost the player on it")]
        public void OnBoostBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            // boost: lift handled inside SpawnBot (same tick the bot lands) with
            // collisions kept solid, so the player rests on the bot instead of
            // sinking through it.
            AddBot(player, /*crouch*/ false, boost: true);
        }

        [ConsoleCommand("css_cboost", "Spawns a crouched bot at the player's position and boost the player on it")]
        [ConsoleCommand("css_crouchboost", "Spawns a crouched bot at the player's position and boost the player on it")]
        [ConsoleCommand("css_duckboost")]
        public void OnCrouchBoostBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[Info] Bots disabled due to -nobots flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            if (!CanSpawnAnotherBot(player))
                return;

            AddBot(player, true, boost: true);
        }

        private void AddBot(CCSPlayerController? player, bool crouch, CsTeam? forceTeam = null, bool boost = false, Position? posOverride = null)
        {
            try
            {
                if (!isPractice || player == null || !player.IsValid || player.PlayerPawn?.IsValid != true || player.PlayerPawn.Value == null)
                    return;

                if (player.PlayerPawn.Value.MovementServices != null)
                {
                    try
                    {
                        CCSPlayer_MovementServices movementService = new(player.PlayerPawn.Value.MovementServices.Handle);
                        if ((int)movementService.DuckAmount == 1)
                        {
                            // Player was crouching while using .bot command
                            crouch = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[AddBot] Could not check crouch state: {ex.Message}");
                    }
                }

                isSpawningBot = true;
                RaisePracticeTeamSize();

                // Where the bot goes, taken now (the owner may walk on before the claim) and
                // handed to the spawn handler: see PlaceIncomingBot.
                var ownerPawnNow = player.PlayerPawn.Value;
                var ownerOriginNow = ownerPawnNow.CBodyComponent?.SceneNode?.AbsOrigin;
                if (posOverride == null && ownerOriginNow != null)
                    posOverride = new Position(ownerOriginNow, new QAngle(ownerPawnNow.EyeAngles.X, ownerPawnNow.EyeAngles.Y, 0));

                CsTeam targetTeam =
                    forceTeam
                    ?? (CsTeam)player.TeamNum switch
                    {
                        CsTeam.CounterTerrorist => CsTeam.Terrorist,
                        CsTeam.Terrorist => CsTeam.CounterTerrorist,
                        _ => CsTeam.Terrorist,
                    };

                // Pre-pin the quota to the bots we track now. bot_add_t/_ct raises bot_quota by one
                // itself, so after the add the quota equals the bots in the game and the engine's
                // quota think has no headroom to add a second bot. Pinning to count + 1 here left
                // the quota at count + 2 after the add, and every .bot spawned a pair (one kept,
                // the other kicked a moment later by the claim pass below; in a match log:
                // "[SpawnBot] kicking extra pair bot"). SpawnBot re-pins to the tracked count after
                // the claim, and its claim pass still kicks an extra if the engine adds one anyway.
                // The bot quota itself kicks nobody in practice (CstvKickGuard).
                int quotaBotCount;
                lock (_botsDictLock)
                    quotaBotCount = pracUsedBots.Count;

                // Add bot to opposite team or forced team. Use ONLY bot_add_t / bot_add_ct - it already
                // routes the bot to that team. A preceding bot_join_team ALSO spawned a bot, so the two
                // together produced two bots per .bot (confirmed via diag: one .bot -> Crew + Shamat).
                string botAdd = targetTeam == CsTeam.Terrorist ? "bot_add_t" : "bot_add_ct";
                _incomingBotPlace = posOverride;
                _incomingBotTeam = targetTeam;
                if (_kickBotFromTeam != null)
                {
                    // One command string, so nothing can run between its parts: the quota think is
                    // held (bot_join_delay, see HoldBotQuotaAdds) BEFORE the add, and the quota that
                    // bot_add raised by one goes straight back to the tracked count. Sent as
                    // separate commands, with the hold last, the think still added a second bot in
                    // the tick after the add. Only while the KickBotFromTeam hook is active: it
                    // keeps the quota from kicking anything in practice.
                    HoldBotQuotaAdds();
                    Server.ExecuteCommand($"bot_join_delay 999999; bot_quota {quotaBotCount}; {botAdd}; bot_quota {quotaBotCount}");
                }
                else
                {
                    Server.ExecuteCommand($"bot_quota {quotaBotCount}");
                    Server.ExecuteCommand(botAdd);
                }

                // Once bot is added, we teleport it to the requested position
                var targetPlayer = player; // Capture for timer safety
                AddTimer(
                    0.1f,
                    () =>
                    {
                        // Practice can end within the 0.1 s (.exitprac, match load): claiming and
                        // teleporting a bot then would touch a non-practice session.
                        if (!isPractice)
                        {
                            isSpawningBot = false;
                            return;
                        }
                        if (targetPlayer != null && targetPlayer.IsValid && targetPlayer.Connected == PlayerConnectedState.Connected)
                        {
                            SpawnBot(targetPlayer, crouch, boost, targetTeam, posOverride);
                        }
                        else
                        {
                            isSpawningBot = false;
                        }
                    },
                    TimerFlags.STOP_ON_MAPCHANGE
                );

                Server.ExecuteCommand("bot_stop 1");
                Server.ExecuteCommand("bot_freeze 1");
                Server.ExecuteCommand("bot_zombie 1");
            }
            catch (Exception ex)
            {
                Log($"[AddBot - ERROR] {ex.GetType().Name}: {ex.Message}");
                isSpawningBot = false;
            }
        }

        // The spot the bot being added right now is meant to stand on. The claim in SpawnBot runs
        // 0.1 s or more after bot_add, and until then the bot stood on a map spawn in plain view:
        // the client drew it there and then slid it across the map to the owner. The spawn handler
        // moves it on the frame after it spawns instead, so the first position a client is sent
        // for longer than a tick is the final one. SpawnBot still claims and places it afterwards.
        private Position? _incomingBotPlace;
        private CsTeam _incomingBotTeam = CsTeam.None;

        private void PlaceIncomingBot(CCSPlayerController bot)
        {
            var place = _incomingBotPlace;
            if (place == null)
                return;
            Server.NextFrame(() =>
            {
                try
                {
                    if (!isPractice || !isSpawningBot || !IsPlayerValid(bot) || !bot.IsBot || !bot.PawnIsAlive)
                        return;
                    var pawn = bot.PlayerPawn.Value;
                    if (pawn == null || !pawn.IsValid)
                        return;
                    byte frame = pawn.InterpolationFrame;
                    TeleportBotUpright(bot, place.PlayerPosition, place.PlayerAngle);
                    // The client interpolates between two positions that share an interpolation
                    // frame. If the teleport kept it, change it so the move is drawn as a snap.
                    if (pawn.InterpolationFrame == frame)
                    {
                        pawn.InterpolationFrame = (byte)(frame + 1);
                        Utilities.SetStateChanged(pawn, "CBaseEntity", "m_ubInterpolationFrame");
                    }
                }
                catch (Exception e)
                {
                    Log($"[SpawnBot] early placement failed: {e.Message}");
                }
            });
        }

        private CCSPlayerController? GetClosestBotOfPlayer(CCSPlayerController player)
        {
            if (!IsPlayerValid(player) || !player.UserId.HasValue)
                return null;

            CCSPlayerController? closestBot = null;
            float closestDistance = float.MaxValue;
            List<int> invalidBotIds = new();

            lock (_botsDictLock)
            {
                // Create snapshot to avoid modification during iteration
                var botSnapshot = pracUsedBots.ToList();

                foreach (var kvp in botSnapshot)
                {
                    int userId = kvp.Key;
                    var botDict = kvp.Value;

                    try
                    {
                        if (!botDict.ContainsKey("owner") || !botDict.ContainsKey("controller"))
                        {
                            invalidBotIds.Add(userId);
                            continue;
                        }

                        if (botDict["owner"] is not CCSPlayerController botOwner || botDict["controller"] is not CCSPlayerController bot)
                        {
                            invalidBotIds.Add(userId);
                            continue;
                        }

                        // Critical: Validate both controllers are still valid
                        if (!IsPlayerValid(bot) || !IsPlayerValid(botOwner) || bot.Connected != PlayerConnectedState.Connected || botOwner.Connected != PlayerConnectedState.Connected)
                        {
                            invalidBotIds.Add(userId);
                            continue;
                        }

                        if (!botOwner.UserId.HasValue || botOwner.UserId.Value != player.UserId.Value)
                            continue;

                        float distance = CalculateSafeDistance(botOwner, bot);
                        if (distance < closestDistance)
                        {
                            closestDistance = distance;
                            closestBot = bot;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[GetClosestBot] Exception for bot {userId}: {ex.Message}");
                        invalidBotIds.Add(userId);
                    }
                }

                foreach (var invalidId in invalidBotIds)
                {
                    pracUsedBots.Remove(invalidId);
                    _botsBeingProcessed.Remove(invalidId);
                }
            }

            return closestBot;
        }

        private float CalculateSafeDistance(CCSPlayerController player1, CCSPlayerController player2)
        {
            try
            {
                if (player1?.PlayerPawn?.IsValid != true || player1.PlayerPawn.Value == null || player2?.PlayerPawn?.IsValid != true || player2.PlayerPawn.Value == null)
                {
                    return float.MaxValue;
                }

                var p1Origin = player1.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsOrigin;
                var p2Origin = player2.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsOrigin;

                if (p1Origin == null || p2Origin == null)
                {
                    return float.MaxValue;
                }

                // Calculate Manhattan distance (more performant than Euclidean)
                return MathF.Abs(p1Origin.X - p2Origin.X) + MathF.Abs(p1Origin.Y - p2Origin.Y) + MathF.Abs(p1Origin.Z - p2Origin.Z);
            }
            catch (Exception ex)
            {
                Log($"[CalculateSafeDistance] Error: {ex.Message}");
                return float.MaxValue;
            }
        }

        [GameEventHandler]
        public HookResult OnPlayerSpawn(EventPlayerSpawn @event, GameEventInfo info)
        {
            try
            {
                return OnPlayerSpawnCore(@event);
            }
            catch (Exception e)
            {
                Log($"[EventPlayerSpawn FATAL] {e.Message}");
                return HookResult.Continue;
            }
        }

        private HookResult OnPlayerSpawnCore(EventPlayerSpawn @event)
        {
            var player = @event.Userid;
            if (!IsPlayerValid(player))
                return HookResult.Continue;
            if (player!.PlayerPawn.Value == null)
                return HookResult.Continue;

            if (player != null && player.UserId.HasValue && noFlashList.Contains(player.UserId.Value))
            {
                noFlashList.Remove(player.UserId.Value);
            }

            // disable noclip on spawn -- all no clipping functionality is handled by the plugin!
            // Movement adjustments are consistent with cs2-noclip.
            CBasePlayerPawn pawn = player!.PlayerPawn.Value!;
            pawn.ResetNoclipToWalk();

            if (matchStarted && (matchzyTeam1.coach.Contains(player!) || matchzyTeam2.coach.Contains(player!)))
            {
                player!.InGameMoneyServices!.Account = 0;

                Utilities.SetStateChanged(player, "CCSPlayerController", "m_pInGameMoneyServices");
                pawn.MoveType = MoveType_t.MOVETYPE_NONE;
                pawn.ActualMoveType = MoveType_t.MOVETYPE_NONE;

                return HookResult.Continue;
            }

            // Respawing a bot where it was actually spawned during practice session
            if (isPractice && player!.IsValid && player.IsBot && player.UserId.HasValue)
            {
                lock (_botsDictLock)
                {
                    if (pracUsedBots.TryGetValue(player.UserId.Value, out var botData))
                    {
                        if (botData["position"] is Position botPosition)
                        {
                            // Upright, like the first placement: the saved angle carries the owner's
                            // view pitch, and a plain teleport writes it into the model transform.
                            TeleportBotUpright(player, botPosition.PlayerPosition, botPosition.PlayerAngle);
                            GuardBotPlacement(player, botPosition, null, false);
                            bool isCrouched = (bool)botData["crouchstate"];
                            if (isCrouched)
                            {
                                player.PlayerPawn.Value!.Flags |= (uint)PlayerFlags.FL_DUCKING;
                                var crouchBot = player;
                                AddTimer(0.1f, () => SetBotDuckAmountFull(crouchBot));
                                AddTimer(0.2f, () => SetBotCrouching(crouchBot));
                            }
                            CCSPlayerController? botOwner = (CCSPlayerController)botData["owner"];

                            // PATCHED: Added validation before scheduling collision timer
                            if (botOwner != null && botOwner.IsValid && botOwner.PlayerPawn != null && botOwner.PlayerPawn.IsValid && player.IsValid && player.PlayerPawn != null && player.PlayerPawn.IsValid)
                            {
                                // PATCHED: Capture player reference in lambda to ensure validation
                                var botPlayer = player;
                                AddTimer(
                                    0.2f,
                                    () =>
                                    {
                                        // PATCHED: Validate both players still exist before disabling collisions
                                        if (IsPlayerValid(botOwner) && IsPlayerValid(botPlayer) && botOwner.PlayerPawn != null && botOwner.PlayerPawn.IsValid && botPlayer.PlayerPawn != null && botPlayer.PlayerPawn.IsValid)
                                        {
                                            TemporarilyDisableCollisions(botOwner, botPlayer);
                                        }
                                    }
                                );
                            }
                        }
                    }
                    else if (isSpawningBot && !player.IsHLTV && _incomingBotPlace != null
                        && (player.TeamNum == (byte)_incomingBotTeam || player.TeamNum == (byte)CsTeam.None))
                    {
                        PlaceIncomingBot(player);
                    }
                    else if (!isSpawningBot && !player.IsHLTV)
                    {
                        // Bot has been spawned, but we didn't spawn it, so kick it.
                        // This most often happens when a player changes team with bot_quota_mode set to fill
                        // Extra bots from bot_add are already handled in SpawnBot
                        // Delay this for a few seconds to prevent crashes
                        // Kick by userid, not name: the name may be reused by a bot we spawn in the
                        // meantime (and bot_kick with an unquoted name can match the wrong one).
                        string botName = player.PlayerName;
                        int strayUserId = player.UserId.Value;
                        var strayBot = player;
                        Log($"Kicking bot {botName} due to erroneous spawning");
                        AddTimer(
                            2.5f,
                            () =>
                            {
                                if (strayBot == null || !strayBot.IsValid || !strayBot.IsBot || strayBot.IsHLTV
                                    || strayBot.UserId != strayUserId)
                                    return;
                                int trackedBotCount;
                                lock (_botsDictLock)
                                {
                                    // Claimed as a practice bot since: keep it.
                                    if (pracUsedBots.ContainsKey(strayUserId))
                                        return;
                                    // A SpawnBot in flight has a bot that is not claimed yet: count it,
                                    // else the pin is one short and the engine drops that bot.
                                    trackedBotCount = pracUsedBots.Count + (isSpawningBot ? 1 : 0);
                                }
                                // Pin the quota to the tracked bots first, else bot_quota_mode normal
                                // refills the kicked slot and the next stray is kicked 2.5 s later, forever.
                                Server.ExecuteCommand($"bot_quota {trackedBotCount}");
                                Server.ExecuteCommand($"kickid {strayUserId}");
                            }
                        );
                    }
                }

                return HookResult.Continue;
            }

            return HookResult.Continue;
        }

        // Timer-deferred crouch writes for practice bots. The bot may have been kicked or its pawn
        // replaced by the time these fire, so re-validate the controller + pawn and re-fetch
        // MovementServices from the live pawn (a MovementServices captured before the timer can
        // point at freed memory).
        private void SetBotDuckAmountFull(CCSPlayerController? bot)
        {
            if (!IsPlayerValid(bot))
                return;
            var pawn = bot!.PlayerPawn.Value;
            if (pawn == null || !pawn.IsValid || pawn.MovementServices == null || pawn.MovementServices.Handle == IntPtr.Zero)
                return;
            try
            {
                new CCSPlayer_MovementServices(pawn.MovementServices.Handle).DuckAmount = 1;
            }
            catch (Exception ex)
            {
                Log($"[SetBotDuckAmountFull] {ex.Message}");
            }
        }

        private void SetBotCrouching(CCSPlayerController? bot)
        {
            if (!IsPlayerValid(bot))
                return;
            var pawn = bot!.PlayerPawn.Value;
            if (pawn == null || !pawn.IsValid || pawn.Bot == null)
                return;
            try
            {
                pawn.Bot.IsCrouching = true;
            }
            catch (Exception ex)
            {
                Log($"[SetBotCrouching] {ex.Message}");
            }
        }

        // ============================================================================
        // SEPARATE Coach Handling - Cleaner and safer
        // ============================================================================
        private void HandleCoachSpawn(CCSPlayerController player)
        {
            try
            {
                if (player.InGameMoneyServices != null)
                {
                    player.InGameMoneyServices.Account = 0;
                    Utilities.SetStateChanged(player, "CCSPlayerController", "m_pInGameMoneyServices");
                }

                if (player.PlayerPawn?.IsValid == true && player.PlayerPawn.Value != null)
                {
                    player.PlayerPawn.Value.MoveType = MoveType_t.MOVETYPE_NONE;
                    player.PlayerPawn.Value.ActualMoveType = MoveType_t.MOVETYPE_NONE;
                }
            }
            catch (Exception ex)
            {
                Log($"[HandleCoachSpawn] Error: {ex.Message}");
            }
        }

        // ============================================================================
        // IMPROVED Bot Respawn - Critical crash prevention
        // ============================================================================
        private void HandleBotRespawn(CCSPlayerController player)
        {
            if (!player.UserId.HasValue)
                return;

            int userId = player.UserId.Value;

            lock (_botsDictLock)
            {
                if (_botsBeingProcessed.Contains(userId))
                {
                    Log($"[HandleBotRespawn] Bot {userId} already being processed, skipping");
                    return;
                }

                if (pracUsedBots.ContainsKey(userId))
                {
                    _botsBeingProcessed.Add(userId);
                    try
                    {
                        RespawnTrackedBot(player, userId);
                    }
                    finally
                    {
                        _botsBeingProcessed.Remove(userId);
                    }
                }
                // Bot spawned but we didn't spawn it - kick after delay
                else if (!isSpawningBot && player.IsHLTV)
                {
                    ScheduleSafeBotKick();
                }
            }
        }

        // ============================================================================
        // SAFE Tracked Bot Respawn
        // ============================================================================
        private void RespawnTrackedBot(CCSPlayerController player, int userId)
        {
            try
            {
                if (!pracUsedBots.TryGetValue(userId, out var botData) || !botData.ContainsKey("position"))
                {
                    return;
                }

                if (player.PlayerPawn?.IsValid != true || player.PlayerPawn.Value == null)
                {
                    return;
                }

                if (botData["position"] is not Position botPosition)
                {
                    return;
                }

                // Teleport bot to stored position, upright (the saved angle carries the owner's view
                // pitch, and a plain teleport writes it into the model transform).
                TeleportBotUpright(player, botPosition.PlayerPosition, botPosition.PlayerAngle);
                GuardBotPlacement(player, botPosition, null, false);

                if (botData.ContainsKey("crouchstate") && botData["crouchstate"] is bool isCrouched && isCrouched)
                {
                    ApplyCrouchState(player);
                }

                // Handle collision disabling with owner
                if (botData.ContainsKey("owner") && botData["owner"] is CCSPlayerController botOwner)
                {
                    if (IsPlayerValid(botOwner) && botOwner.PlayerPawn?.IsValid == true)
                    {
                        AddTimer(0.2f, () => SafelyDisableCollisions(botOwner, player));
                    }
                }
            }
            catch (Exception ex)
            {
                Log($"[RespawnTrackedBot] Error for bot {userId}: {ex.Message}");
                lock (_botsDictLock)
                {
                    pracUsedBots.Remove(userId);
                }
            }
        }

        // ============================================================================
        // SAFE Crouch Application
        // ============================================================================
        private void ApplyCrouchState(CCSPlayerController player)
        {
            try
            {
                if (player.PlayerPawn?.IsValid != true || player.PlayerPawn.Value == null)
                    return;

                player.PlayerPawn.Value.Flags |= (uint)PlayerFlags.FL_DUCKING;

                if (player.PlayerPawn.Value.MovementServices != null)
                {
                    var capturedPlayer = player;
                    AddTimer(0.1f, () => SetBotDuckAmountFull(capturedPlayer));
                    AddTimer(0.2f, () => SetBotCrouching(capturedPlayer));
                }
            }
            catch (Exception ex)
            {
                Log($"[ApplyCrouchState] Error: {ex.Message}");
            }
        }

        // ============================================================================
        // SAFE Collision Disabling - Wrapped in validation
        // ============================================================================
        private void SafelyDisableCollisions(CCSPlayerController p1, CCSPlayerController p2)
        {
            if (!IsPlayerValid(p1) || !IsPlayerValid(p2) || p1.Connected != PlayerConnectedState.Connected || p2.Connected != PlayerConnectedState.Connected)
            {
                return;
            }

            if (p1.PlayerPawn?.IsValid == true && p1.PlayerPawn.Value != null && p2.PlayerPawn?.IsValid == true && p2.PlayerPawn.Value != null)
            {
                try
                {
                    TemporarilyDisableCollisions(p1, p2);
                }
                catch (Exception ex)
                {
                    Log($"[SafelyDisableCollisions] Error: {ex.Message}");
                }
            }
        }

        // ============================================================================
        // SAFE Bot Kick Scheduling
        // ============================================================================
        private void ScheduleSafeBotKick()
        {
            AddTimer(
                2.5f,
                () =>
                {
                    try
                    {
                        if (!isPractice)
                            return;

                        KickAllBotsProtectCSTV();
                    }
                    catch (Exception ex)
                    {
                        Log($"[ScheduleSafeBotKick] Error: {ex.Message}");
                    }
                }
            );
        }

        private float AbsolutDistance(CCSPlayerController player, CCSPlayerController bot)
        {
            try
            {
                if (player?.PlayerPawn?.IsValid != true || player.PlayerPawn.Value == null || bot?.PlayerPawn?.IsValid != true || bot.PlayerPawn.Value == null)
                    return float.MaxValue;

                var playerOrigin = player.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsOrigin;
                var botOrigin = bot.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsOrigin;

                if (playerOrigin == null || botOrigin == null)
                    return float.MaxValue;

                return MathF.Abs(playerOrigin.X - botOrigin.X) + MathF.Abs(playerOrigin.Y - botOrigin.Y) + MathF.Abs(playerOrigin.Z - botOrigin.Z);
            }
            catch
            {
                return float.MaxValue;
            }
        }

        // One .bot used to bring two bots (the second kicked 0.1 s later by the claim pass,
        // "[SpawnBot] kicking extra pair bot"). From the server binary (build 14200): bot_add from
        // the console does not raise bot_quota by one, it sets it to
        // max(quota + 1, humans on a team - spectators + bots), so with one player on a team the
        // quota lands one above the bots in the game, and with more players further above. The
        // quota think of the next tick (bot_quota_mode normal: wanted = bot_quota) then adds the
        // difference itself, on any team. Pinning bot_quota around the add did not stop it. bot_join_delay is meant to: while it is above the map time the quota think
        // wants zero bots, so it adds none, and what it then tries to kick is refused by the
        // KickBotFromTeam hook in practice. AddBot sets it in the same command string as the add;
        // it is held until the bot is claimed and the quota is pinned again (through the claim
        // retries too), and a timer lets go if the claim never happens. Only with the hook active:
        // without it the think would kick every practice bot.
        private int _botQuotaHoldSeq;
        private bool _botQuotaHeld;

        private void HoldBotQuotaAdds()
        {
            if (_kickBotFromTeam == null)
                return;
            _botQuotaHeld = true;
            int seq = ++_botQuotaHoldSeq;
            // Written to the convar directly, so it holds from this instant and does not depend
            // on when the command buffer runs; the command string in AddBot repeats it.
            try { ConVar.Find("bot_join_delay")?.SetValue(999999); }
            catch (Exception e) { Log($"[SpawnBot] bot_join_delay could not be set directly: {e.Message}"); }
            // Not STOP_ON_MAPCHANGE: left held, no bot would join on the next map either.
            AddTimer(2.0f, () =>
            {
                if (seq == _botQuotaHoldSeq)
                    ReleaseBotQuotaAdds();
            });
        }

        // For the "extra pair bot" log line: what the quota think saw.
        private string BotQuotaStateForLog()
        {
            try
            {
                int quota = ConVar.Find("bot_quota")?.GetPrimitiveValue<int>() ?? -1;
                int delay = ConVar.Find("bot_join_delay")?.GetPrimitiveValue<int>() ?? -1;
                int tracked;
                lock (_botsDictLock)
                    tracked = pracUsedBots.Count;
                return $"bot_quota {quota}, bot_join_delay {delay}, held {_botQuotaHeld}, tracked {tracked}, hook {(_kickBotFromTeam != null)}";
            }
            catch (Exception e)
            {
                return e.Message;
            }
        }

        private void ReleaseBotQuotaAdds()
        {
            if (!_botQuotaHeld)
                return;
            _botQuotaHeld = false;
            Server.ExecuteCommand("bot_join_delay 0");
        }

        private void SpawnBot(CCSPlayerController botOwner, bool crouch, bool boost = false, CsTeam targetTeam = CsTeam.None, Position? posOverride = null, int attempt = 0)
        {
            try
            {
                // Reached from timers (AddBot, retries): practice may have ended meanwhile.
                if (!isPractice) { isSpawningBot = false; return; }
                if (!IsPlayerValid(botOwner))
                {
                    isSpawningBot = false;
                    return;
                }

                if (botOwner.PlayerPawn == null || !botOwner.PlayerPawn.IsValid || botOwner.PlayerPawn.Value == null || botOwner.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsOrigin == null || botOwner.PlayerPawn.Value.CBodyComponent?.SceneNode?.AbsRotation == null)
                {
                    Log($"[SpawnBot] Bot owner has invalid pawn or components");
                    isSpawningBot = false;
                    return;
                }

                var botOwnerPawn = botOwner.PlayerPawn.Value;

                // Capture the spawn spot on the first attempt so retries land the bot where
                // the owner stood when the command was issued, not wherever they walked
                // meanwhile. A posOverride (named bot position via .loadbotpos) still wins.
                // The angle is the owner's VIEW (pitch + yaw), not the body rotation: the bot is
                // meant to look where the owner looked. TeleportBotUpright keeps the pitch off the body.
                posOverride ??= new Position(botOwnerPawn.CBodyComponent!.SceneNode!.AbsOrigin,
                    new QAngle(botOwnerPawn.EyeAngles.X, botOwnerPawn.EyeAngles.Y, 0));

                // Gather ALL unused bots first and pick the claim afterwards. bot_add_t/_ct
                // pair-spawns on current CS2 builds (one bot per team) and the enumeration
                // order is arbitrary: kicking/claiming while enumerating could kick the bot
                // we actually want or claim the wrong-team pair extra.
                List<CCSPlayerController> unusedBots = new();
                foreach (var tempPlayer in Utilities.FindAllEntitiesByDesignerName<CCSPlayerController>("cs_player_controller"))
                {
                    if (!IsPlayerValid(tempPlayer))
                        continue;
                    if (!tempPlayer.IsBot || tempPlayer.IsHLTV)
                        continue;
                    if (!tempPlayer.UserId.HasValue)
                        continue;
                    bool isAlreadyUsed;
                    lock (_botsDictLock)
                    {
                        isAlreadyUsed = pracUsedBots.ContainsKey(tempPlayer.UserId.Value);
                    }
                    if (isAlreadyUsed)
                        continue;

                    // ADDED: Validate tempPlayer has valid pawn before proceeding
                    if (tempPlayer.PlayerPawn == null || !tempPlayer.PlayerPawn.IsValid || tempPlayer.PlayerPawn.Value == null)
                    {
                        Log($"[SpawnBot] Bot {tempPlayer.PlayerName} has invalid pawn, skipping");
                        continue;
                    }
                    unusedBots.Add(tempPlayer);
                }

                // Prefer the requested team. Unassigned (team 0, still joining) is claimable
                // as a fallback - it is the bot bot_add_t/_ct itself requested.
                CCSPlayerController? claimedBot = targetTeam == CsTeam.None
                    ? unusedBots.FirstOrDefault()
                    : unusedBots.FirstOrDefault(b => b.TeamNum == (byte)targetTeam)
                      ?? unusedBots.FirstOrDefault(b => b.TeamNum == (byte)CsTeam.None);

                // The right-team bot of a pair often arrives a tick or two AFTER bot_add, so
                // a wrong-team-only enumeration here does not mean failure yet. Retry before
                // giving up, and kick nothing meanwhile (the extras are dealt with once the
                // outcome is known). isSpawningBot stays true across retries so the
                // erroneous-spawn kicker and the late sweep leave the incoming bot alone.
                if (claimedBot == null && attempt < 4)
                {
                    var retryOwner = botOwner;
                    var retryPos = posOverride;
                    AddTimer(0.15f, () =>
                    {
                        if (isPractice && IsPlayerValid(retryOwner) && retryOwner.Connected == PlayerConnectedState.Connected)
                        {
                            SpawnBot(retryOwner, crouch, boost, targetTeam, retryPos, attempt + 1);
                        }
                        else
                        {
                            isSpawningBot = false;
                        }
                    }, TimerFlags.STOP_ON_MAPCHANGE);
                    return;
                }

                // Kick every unused bot we are not claiming (pair extras / wrong-team spawns).
                // bot_quota is pinned below so they will not refill.
                foreach (var extra in unusedBots)
                {
                    if (extra == claimedBot)
                        continue;
                    Log($"[SpawnBot] kicking extra pair bot {extra.PlayerName} (team {extra.TeamNum}, wanted {(byte)targetTeam}; {BotQuotaStateForLog()})");
                    Server.ExecuteCommand($"kickid {extra.UserId!.Value}");
                }

                if (claimedBot != null)
                {
                    Position botOwnerPosition = posOverride;

                    lock (_botsDictLock)
                    {
                        pracUsedBots[claimedBot.UserId!.Value] = new Dictionary<string, object>();
                        pracUsedBots[claimedBot.UserId.Value]["controller"] = claimedBot;
                        pracUsedBots[claimedBot.UserId.Value]["position"] = botOwnerPosition;
                        pracUsedBots[claimedBot.UserId.Value]["owner"] = botOwner;
                        pracUsedBots[claimedBot.UserId.Value]["crouchstate"] = crouch;
                        // Claim order for .kicklastbot: userids (slots) are reused, so the highest
                        // userid is not necessarily the newest bot.
                        pracUsedBots[claimedBot.UserId.Value][PracBotSpawnSeqKey] = ++_pracBotSpawnSeq;
                    }

                    if (crouch)
                    {
                        if (claimedBot.PlayerPawn!.Value!.MovementServices != null)
                        {
                            var crouchBot = claimedBot;
                            AddTimer(0.1f, () => SetBotDuckAmountFull(crouchBot));
                            AddTimer(0.2f, () => SetBotCrouching(crouchBot));
                        }
                    }

                    // Now safe - we validated PlayerPawn.Value above.
                    // Route every bot spawn through TeleportUpright: full-angle teleport (bot
                    // inherits facing) then flatten the body scene node over several frames so a
                    // look-down pitch never tilts the model flat / clips it under the map. Body
                    // stands upright at the owner's (or the saved spot's) position.
                    TeleportBotUpright(claimedBot, botOwnerPosition.PlayerPosition, botOwnerPosition.PlayerAngle);
                    GuardBotPlacement(claimedBot, botOwnerPosition, boost ? botOwner : null, crouch);

                    if (boost)
                    {
                        // Boost: keep BOTH solid (no DEBRIS) and lift the owner
                        // onto the bot's crown in the same tick the bot lands, so
                        // the player rests on top instead of clipping through.
                        // Disabling collisions here is what made the player sink
                        // back through the bot (gravity re-overlaps the bot before
                        // the 0.5s re-solidify timer fires).
                        float ownerYaw = botOwnerPawn.EyeAngles.Y; // yaw only - keep body flat (issue #10)
                        botOwnerPawn.Teleport(
                            new Vector(botOwnerPosition.PlayerPosition.X, botOwnerPosition.PlayerPosition.Y, botOwnerPosition.PlayerPosition.Z + 80.0f),
                            new QAngle(0, ownerYaw, 0),
                            new Vector(0, 0, 0)
                        );
                        // The teleport rotation re-syncs for a few ticks; hold the body flat like
                        // every other teleport path does.
                        FlattenBodyRotationFrames(botOwner, ownerYaw, 6);
                    }
                    else
                    {
                        if (IsPlayerValid(botOwner) && IsPlayerValid(claimedBot) && botOwner.PlayerPawn != null && botOwner.PlayerPawn.IsValid && claimedBot.PlayerPawn != null && claimedBot.PlayerPawn.IsValid)
                        {
                            TemporarilyDisableCollisions(botOwner, claimedBot);
                        }
                    }
                }
                bool unusedBotFound = claimedBot != null;

                // Lock bot_quota to exactly the number of tracked practice bots. With bot_quota_mode
                // normal, kicking an extra bot (from bot_add spawning two, or a quota fill) triggers an
                // immediate REFILL - so the extra keeps coming back. Pinning the quota to our tracked
                // count stops the refill loop, so .bot leaves exactly one new bot.
                int trackedBotCount;
                lock (_botsDictLock)
                    trackedBotCount = pracUsedBots.Count;
                Server.ExecuteCommand($"bot_quota_mode normal; bot_quota {trackedBotCount}");
                // The quota now equals the bots in the game, so the quota think may run again.
                ReleaseBotQuotaAdds();
                _incomingBotPlace = null;

                if (!unusedBotFound)
                {
                    PrintLocalizedToAll("matchzy.pm.botlimit");
                }

                isSpawningBot = false;

                // Late-pair sweep: on current CS2 builds one bot_add_t/_ct can spawn a PAIR (one per
                // team, balance behavior), and the second bot often arrives a tick AFTER the dedupe
                // enumeration above - so it was never seen, the erroneous-spawn kicker skipped it
                // (isSpawningBot was still true), and ".bot added a bot to each team". Sweep again
                // shortly after and kick anything untracked, regardless of arrival timing.
                AddTimer(0.6f, KickUntrackedPracticeBots);
            }
            catch (JsonException ex)
            {
                Log($"[SpawnBot - FATAL] Error: {ex.Message}");
            }
            catch (Exception ex)
            {
                Log($"[SpawnBot - FATAL] Unexpected error: {ex.Message}");
                isSpawningBot = false;
            }
        }

        // Userids we've already issued a kick for in the late sweep. kickid is async - the bot lingers
        // a tick or two, so a second sweep (another .bot fired within ~0.6s) would re-see and re-log
        // the same leftover. Tracking the id here suppresses the duplicate log; the set self-prunes to
        // still-present bots each sweep, so an id is dropped once its kick actually lands.
        private readonly HashSet<int> _kickedUntrackedBotIds = new();

        // Kick every practice bot that is neither a tracked .bot nor a bot-replay puppet, then re-pin
        // the quota. Idempotent; safe to run any time in practice.
        private void KickUntrackedPracticeBots()
        {
            try
            {
                if (!isPractice || isSpawningBot)
                    return;
                var presentBotIds = new HashSet<int>();
                foreach (var p in Utilities.GetPlayers())
                {
                    if (p == null || !p.IsValid || !p.IsBot || p.IsHLTV || !p.UserId.HasValue)
                        continue;
                    int uid = p.UserId.Value;
                    presentBotIds.Add(uid);
                    bool tracked;
                    lock (_botsDictLock)
                        tracked = pracUsedBots.ContainsKey(uid);
                    if (!tracked)
                    {
                        // Only log the first time we kick this leftover; Add returns false if a prior
                        // sweep already flagged it (kick still pending) -> no duplicate log spam.
                        if (_kickedUntrackedBotIds.Add(uid))
                            Log($"[SpawnBot] kicking late untracked bot {p.PlayerName} (pair-spawn leftover)");
                        Server.ExecuteCommand($"kickid {uid}");
                    }
                }
                // Drop ids whose bot is gone (kick landed), so a later recycled userid logs fresh.
                _kickedUntrackedBotIds.IntersectWith(presentBotIds);
                int trackedCount;
                lock (_botsDictLock)
                    trackedCount = pracUsedBots.Count;
                Server.ExecuteCommand($"bot_quota {trackedCount}");
            }
            catch (Exception e)
            {
                Log($"[SpawnBot] late sweep: {e.Message}");
            }
        }

        // Safety net against sinking after a bot placement. The bot is put on the spot its owner
        // stood on, so it can never legitimately end up below that height; a boosted owner can
        // never legitimately be inside the bot it was lifted onto. Both happen when a teleport and
        // the collision solve of the same tick disagree (the pair overlaps for a tick and gravity
        // pulls one through the other, or through thin floor). Checked a few times in the first
        // second and put back; after that the players are on their own again.
        private const float BotSinkTolerance = 6.0f;

        private void GuardBotPlacement(CCSPlayerController bot, Position spot, CCSPlayerController? boostedOwner, bool crouch)
        {
            float x = spot.PlayerPosition.X, y = spot.PlayerPosition.Y, z = spot.PlayerPosition.Z;
            float yaw = spot.PlayerAngle.Y;
            // Standing hull is 72 high, ducked 54.
            float top = z + (crouch ? 54.0f : 72.0f);
            foreach (float delay in new[] { 0.1f, 0.3f, 0.6f, 1.0f })
            {
                AddTimer(delay, () =>
                {
                    try
                    {
                        if (!isPractice || !IsPlayerValid(bot) || !bot.PawnIsAlive)
                            return;
                        // A bot on a .replay / .strat path is moved by the recording: one that
                        // starts by dropping off a ledge is below its start spot on purpose.
                        if (bot.UserId.HasValue && IsBotReplayingPath(bot.UserId.Value))
                            return;
                        var botPawn = bot.PlayerPawn.Value;
                        var botOrigin = botPawn?.AbsOrigin;
                        if (botPawn == null || botOrigin == null)
                            return;
                        if (botOrigin.Z < z - BotSinkTolerance)
                        {
                            Log($"[GuardBotPlacement] {bot.PlayerName} sank {z - botOrigin.Z:F1} units, putting it back");
                            botPawn.Teleport(new Vector(x, y, z + 2.0f), new QAngle(0, yaw, 0), new Vector(0, 0, 0));
                        }

                        if (boostedOwner == null || !IsPlayerValid(boostedOwner) || !boostedOwner.PawnIsAlive)
                            return;
                        var ownerPawn = boostedOwner.PlayerPawn.Value;
                        var ownerOrigin = ownerPawn?.AbsOrigin;
                        if (ownerPawn == null || ownerOrigin == null)
                            return;
                        float dx = ownerOrigin.X - x, dy = ownerOrigin.Y - y;
                        // Only while still above the bot's footprint (hull is 32 wide): an owner who
                        // stepped off on purpose is left alone.
                        bool overBot = dx * dx + dy * dy < 24.0f * 24.0f;
                        if (overBot && ownerOrigin.Z < top - BotSinkTolerance && ownerOrigin.Z > z - 128.0f)
                        {
                            Log($"[GuardBotPlacement] {boostedOwner.PlayerName} sank into boost bot, lifting back");
                            // Null angle: keep the owner's own view and an upright body.
                            ownerPawn.Teleport(new Vector(ownerOrigin.X, ownerOrigin.Y, top + 2.0f), null, new Vector(0, 0, 0));
                        }
                    }
                    catch (Exception e)
                    {
                        Log($"[GuardBotPlacement] {e.Message}");
                    }
                }, TimerFlags.STOP_ON_MAPCHANGE);
            }
        }

        public void TemporarilyDisableCollisions(CCSPlayerController p1, CCSPlayerController p2)
        {
            if (!IsPlayerValid(p1) || !IsPlayerValid(p2))
            {
                Log($"[CollisionFix] Invalid player controller(s) - skipping collision disable");
                return;
            }

            if (p1.PlayerPawn == null || !p1.PlayerPawn.IsValid || p1.PlayerPawn.Value == null || p2.PlayerPawn == null || !p2.PlayerPawn.IsValid || p2.PlayerPawn.Value == null)
            {
                Log($"[CollisionFix] Invalid player pawn(s) - skipping collision disable");
                return;
            }

            string timerKey = $"{p1.UserId}_{p2.UserId}";

            if (collisionGroupTimers.ContainsKey(timerKey))
            {
                collisionGroupTimers[timerKey]?.Kill();
                collisionGroupTimers.Remove(timerKey);
            }

            // Reference collision code: https://github.com/Source2ZE/CS2Fixes/blob/f009e399ff23a81915e5a2b2afda20da2ba93ada/src/events.cpp#L150
            p1.PlayerPawn.Value!.Collision.CollisionAttribute.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
            p1.PlayerPawn.Value.Collision.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
            p2.PlayerPawn.Value!.Collision.CollisionAttribute.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;
            p2.PlayerPawn.Value.Collision.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_DEBRIS;

            // TODO: call CollisionRulesChanged
            var p1p = p1.PlayerPawn;
            var p2p = p2.PlayerPawn;

            var timer = AddTimer(
                0.5f,
                () =>
                {
                    try
                    {
                        if (p1p == null || !p1p.IsValid || p1p.Value == null || !p1p.Value.IsValid || p2p == null || !p2p.IsValid || p2p.Value == null || !p2p.Value.IsValid)
                        {
                            Log($"[CollisionFix] Player handle invalid - cleaning up timer for {timerKey}");
                            CleanupCollisionTimer(timerKey);
                            return;
                        }

                        if (p1p.Value.Collision == null || p2p.Value.Collision == null)
                        {
                            Log($"[CollisionFix] Collision component null - cleaning up timer for {timerKey}");
                            CleanupCollisionTimer(timerKey);
                            return;
                        }

                        if (!DoPlayersCollide(p1p.Value, p2p.Value))
                        {
                            // Once they no longer collide
                            p1p.Value.Collision.CollisionAttribute.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_PLAYER_MOVEMENT;
                            p1p.Value.Collision.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_PLAYER_MOVEMENT;
                            p2p.Value.Collision.CollisionAttribute.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_PLAYER_MOVEMENT;
                            p2p.Value.Collision.CollisionGroup = (byte)CollisionGroup.COLLISION_GROUP_PLAYER_MOVEMENT;
                            // TODO: call CollisionRulesChanged
                            CleanupCollisionTimer(timerKey);
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[CollisionFix] Exception in collision timer callback: {ex.Message}");
                        CleanupCollisionTimer(timerKey);
                    }
                },
                TimerFlags.REPEAT | TimerFlags.STOP_ON_MAPCHANGE
            );

            collisionGroupTimers[timerKey] = timer;
        }

        private void CleanupCollisionTimer(string timerKey)
        {
            if (collisionGroupTimers.ContainsKey(timerKey))
            {
                collisionGroupTimers[timerKey]?.Kill();
                collisionGroupTimers.Remove(timerKey);
            }
        }

        public bool DoPlayersCollide(CCSPlayerPawn p1, CCSPlayerPawn p2)
        {
            Vector p1min,
                p1max,
                p2min,
                p2max;
            var p1pos = p1.AbsOrigin;
            var p2pos = p2.AbsOrigin;
            p1min = p1.Collision.Mins + p1pos!;
            p1max = p1.Collision.Maxs + p1pos!;
            p2min = p2.Collision.Mins + p2pos!;
            p2max = p2.Collision.Maxs + p2pos!;

            return p1min.X <= p2max.X && p1max.X >= p2min.X && p1min.Y <= p2max.Y && p1max.Y >= p2min.Y && p1min.Z <= p2max.Z && p1max.Z >= p2min.Z;
        }

        public void CleanupAllCollisionTimers()
        {
            foreach (var timer in collisionGroupTimers.Values)
            {
                timer?.Kill();
            }
            collisionGroupTimers.Clear();
        }

        [ConsoleCommand("css_rs", "Removes bots from the practice session")]
        public void OnRestartRoundCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            // Restarts the game for everyone on the server: admins only.
            if (!IsPlayerAdmin(player, "css_rs", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }
            Server.ExecuteCommand("mp_restartgame 1");
        }

        [ConsoleCommand("css_nb", "")]
        [ConsoleCommand("css_nobot", "Removes the closest bot from the practice session")]
        public void OnNoBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !IsPlayerValid(player))
                return;

            if (IsNoBotsFlagSet())
            {
                Server.PrintToConsole("[MatchZy] Bots are disabled due to '-nobots' flag.");
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }

            var closestBot = GetClosestBotOfPlayer(player);
            if (closestBot == null || !IsPlayerValid(closestBot) || !closestBot.UserId.HasValue)
                return;
            KickPracticeBot(player, closestBot);
        }

        // Untracks and kicks one practice bot (.nobot, .dismiss).
        private void KickPracticeBot(CCSPlayerController? player, CCSPlayerController closestBot)
        {
            if (!closestBot.UserId.HasValue)
                return;

            int botUserId = closestBot.UserId.Value;

            lock (_botsDictLock)
            {
                if (_botsBeingProcessed.Contains(botUserId))
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.botbeingremoved"));
                    return;
                }
                _botsBeingProcessed.Add(botUserId);
            }

            Server.NextFrame(() =>
            {
                try
                {
                    if (closestBot.IsValid && closestBot.PlayerPawn?.IsValid == true && closestBot.Connected == PlayerConnectedState.Connected)
                    {
                        // Untrack the bot and pin bot_quota to what is left BEFORE the kick. With
                        // bot_quota_mode normal a bare kick left the quota one too high, the engine
                        // refilled the slot with a new bot, the stray-bot check kicked that one 2.5 s
                        // later, and the refill/kick cycle ran until the next quota change.
                        int remainingBots;
                        lock (_botsDictLock)
                        {
                            pracUsedBots.Remove(botUserId);
                            remainingBots = pracUsedBots.Count;
                        }
                        ForgetBotLoadout(botUserId);
                        Server.ExecuteCommand($"bot_quota {remainingBots}");
                        // kickid by the captured userid, not bot_kick <name> (names can repeat).
                        Server.ExecuteCommand($"kickid {botUserId}");

                        AddTimer(
                            0.1f,
                            () =>
                            {
                                lock (_botsDictLock)
                                {
                                    _botsBeingProcessed.Remove(botUserId);
                                }
                            }
                        );
                    }
                    else
                    {
                        lock (_botsDictLock)
                        {
                            pracUsedBots.Remove(botUserId);
                            _botsBeingProcessed.Remove(botUserId);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Log($"[OnNoBotCommand] Error kicking bot: {ex.Message}");
                    lock (_botsDictLock)
                    {
                        _botsBeingProcessed.Remove(botUserId);
                    }
                }
            });
        }

        public void CleanupBotTracking()
        {
            lock (_botsDictLock)
            {
                pracUsedBots.Clear();
                _botsBeingProcessed.Clear();
            }

            if (collisionGroupTimers != null)
            {
                foreach (var timer in collisionGroupTimers.Values)
                {
                    timer?.Kill();
                }
                collisionGroupTimers.Clear();
            }
        }

        [ConsoleCommand("css_nbs", "Removes bots from the practice session")]
        [ConsoleCommand("css_nbots", "Removes bots from the practice session")]
        [ConsoleCommand("css_kickbots", "Removes bots from the practice session")]
        [ConsoleCommand("css_kbots", "Removes bots from the practice session")]
        [ConsoleCommand("css_clearbots", "")]
        [ConsoleCommand("css_removebots", "")]
        [ConsoleCommand("css_nobots", "Removes bots from the practice session")]
        public void OnNoBotsCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            // Drop the quota to 0 BEFORE kicking, else bot_quota_mode normal refills the kicked bots.
            KickAllBotsProtectCSTV();
            lock (_botsDictLock)
                pracUsedBots = new Dictionary<int, Dictionary<string, object>>();
            // The kicked bots' userids are reused by the next bots: drop their armor/gun overrides.
            ResetBotLoadouts();
            CleanupAllCollisionTimers();
        }

        // Active .ff window: its restore timer and the movetypes snapshotted when it began. A second
        // .ff inside the window is ignored, else it would snapshot MOVETYPE_NONE as the "pre" state
        // and leave everyone frozen when the window ends.
        CounterStrikeSharp.API.Modules.Timers.Timer? fastForwardTimer = null;
        Dictionary<int, MoveType_t>? preFastForwardMoveTypes = null;

        [ConsoleCommand("css_ff", "Fast forwards the timescale to 20 seconds")]
        [ConsoleCommand("css_fastforward", "Fast forwards the timescale to 20 seconds")]
        public void OnFFCommand(CCSPlayerController? player, CommandInfo? command)
        {
            // Outside practice, .ff is the friendly fire toggle for the coming match (.friendlyfire).
            if (!isPractice)
            {
                OnFriendlyFireCommand(player, command);
                return;
            }
            if (player == null)
                return;

            if (preFastForwardMoveTypes != null)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.fastforwardrunning"));
                return;
            }

            Dictionary<int, MoveType_t> moveTypes = new();

            foreach (var key in playerData.Keys)
            {
                if (!IsPlayerValid(playerData[key]))
                    continue;
                moveTypes[key] = playerData[key].PlayerPawn.Value!.MoveType;

                playerData[key].PlayerPawn.Value!.MoveType = MoveType_t.MOVETYPE_NONE;
                Schema.SetSchemaValue(playerData[key].PlayerPawn.Value!.Handle, "CBaseEntity", "m_nActualMoveType", 0);
                Utilities.SetStateChanged(playerData[key].PlayerPawn.Value!, "CBaseEntity", "m_MoveType");
            }
            preFastForwardMoveTypes = moveTypes;

            PrintLocalizedToAll("matchzy.prac.fastforwarding");
            Server.ExecuteCommand("host_timescale 5");
            fastForwardTimer?.Kill();
            fastForwardTimer = AddTimer(10.0f, ResetFastForward);
        }

        public void ResetFastForward()
        {
            // Always drop the timescale first, even if practice ended during the window, so the
            // server never stays at 5x.
            Server.ExecuteCommand("host_timescale 1");
            fastForwardTimer = null;
            var moveTypes = preFastForwardMoveTypes;
            preFastForwardMoveTypes = null;
            if (moveTypes == null)
                return;

            foreach (var key in playerData.Keys)
            {
                var p = playerData[key];
                if (!IsPlayerValid(p))
                    continue;
                var pawn = p.PlayerPawn.Value!;
                MoveType_t restore;
                if (!isPractice || !moveTypes.TryGetValue(key, out restore))
                {
                    // Practice ended mid-window, or the player joined during it (no snapshot): only
                    // unfreeze pawns still held by the fast forward.
                    if (pawn.MoveType != MoveType_t.MOVETYPE_NONE)
                        continue;
                    restore = MoveType_t.MOVETYPE_WALK;
                }
                pawn.MoveType = restore;
                Schema.SetSchemaValue(pawn.Handle, "CBaseEntity", "m_nActualMoveType", (int)restore);
                Utilities.SetStateChanged(pawn, "CBaseEntity", "m_MoveType");
            }
        }

        [ConsoleCommand("css_clear", "Removes all the available granades")]
        public void OnClearAllCommand(CCSPlayerController? player, CommandInfo? command)
        {
            RemoveGrenadeEntities();
            ClearDecalsForAll();
        }

        [ConsoleCommand("css_cleanup", "Clears all utility currently on the map")]
        public void OnCleanupCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            RemoveGrenadeEntities();
            ClearDecalsForAll();
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.utilitycleared"));
        }

        [ConsoleCommand("css_autoclear", "Toggle auto-clearing older utility when a new grenade detonates")]
        public void OnAutoClearCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            autoClearUtility = !autoClearUtility;
            PrintToPlayerChat(player, Localizer.ForPlayer(player, autoClearUtility ? "matchzy.pm.autoclearon" : "matchzy.pm.autoclearoff"));
        }

        [ConsoleCommand("css_landmarker", "Toggle a beam marker at each grenade's detonation point")]
        [ConsoleCommand("css_lm", "Toggle a beam marker at each grenade's detonation point")]
        public void OnLandMarkerCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            showLandingMarkers = !showLandingMarkers;
            PrintToPlayerChat(player, Localizer.ForPlayer(player, showLandingMarkers ? "matchzy.pm.landmarkeron" : "matchzy.pm.landmarkeroff"));
        }

        [ConsoleCommand("css_arc", "Toggle drawing the trajectory arc of thrown grenades")]
        [ConsoleCommand("css_traceline", "Toggle drawing the trajectory arc of thrown grenades")]
        public void OnArcCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            traceNadeArcs = !traceNadeArcs;
            PrintToPlayerChat(player, Localizer.ForPlayer(player, traceNadeArcs ? "matchzy.pm.arcon" : "matchzy.pm.arcoff"));
        }

        // Register a freshly-thrown projectile for arc tracing (called from OnEntitySpawnedHandler
        // when .arc is on). projectile.Index keys the sampled points collected each tick.
        public void RegisterArcTrace(uint projectileIndex)
        {
            if (!traceNadeArcs)
                return;
            tracedArcs[projectileIndex] = new NadeArcTrace();
        }

        // OnTick sampler: append each traced projectile's position, and when it lands (entity gone)
        // or a safety cap is hit, draw its arc and drop it. Cheap no-op while nothing is traced.
        private void TraceArcTick()
        {
            if (tracedArcs.Count == 0)
                return;
            if (!isPractice)
            {
                tracedArcs.Clear();
                return;
            }

            arcTickCounter++;
            bool sample = (arcTickCounter % 2) == 0;   // ~32 samples/sec

            List<uint>? finished = null;
            foreach (var kv in tracedArcs)
            {
                var trace = kv.Value;
                trace.Ticks++;
                var ent = Utilities.GetEntityFromIndex<CBaseCSGrenadeProjectile>((int)kv.Key);
                bool alive = ent != null && ent.IsValid && ent.AbsOrigin != null;
                if (alive && sample && trace.Points.Count < 160)
                {
                    var o = ent!.AbsOrigin!;
                    trace.Points.Add(new Vector(o.X, o.Y, o.Z));
                }
                // Finish when the projectile is gone (detonated) or after a safety cap (~4s at 64t)
                // guards against an index that was reused by another entity.
                if (!alive || trace.Ticks > 256)
                    (finished ??= new()).Add(kv.Key);
            }

            if (finished != null)
            {
                foreach (var idx in finished)
                {
                    DrawArc(tracedArcs[idx].Points);
                    tracedArcs.Remove(idx);
                }
            }
        }

        // Extra keys (strings, as every value in the file; readers ignore keys they do not know):
        // NadePos / NadeVel = the projectile at release, ThrowFrom / ThrowAim = the player then,
        // Duck = crouch amount, ViewHeight = their eye height on the spot (lower on slopes).
        // The player's most recent throw from about here (within three minutes), of the grenade
        // type given ("" = any). Null when there is none.
        private GrenadeThrownData? RecentThrowNear(CCSPlayerController player, Vector playerPos, string nadeType)
        {
            if (!player.UserId.HasValue || !lastGrenadesData.TryGetValue(player.UserId.Value, out var throws) || throws.Count == 0)
                return null;
            string wanted = nadeType switch
            {
                "Smoke" => "smoke", "Flash" => "flash", "HE" => "hegrenade", "Decoy" => "decoy",
                "Molly" => "molotov", "Incendiary" => "incendiary", _ => "",
            };
            for (int i = throws.Count - 1; i >= 0 && i >= throws.Count - 5; i--)
            {
                var t = throws[i];
                if ((wanted != "" && t.Type != wanted) || (DateTime.Now - t.ThrownTime).TotalSeconds > 180)
                    continue;
                float dx = t.PlayerPosition.X - playerPos.X, dy = t.PlayerPosition.Y - playerPos.Y;
                if (dx * dx + dy * dy <= 250f * 250f)
                    return t;
            }
            return null;
        }

        private void AddLastThrowToLineup(CCSPlayerController player, Dictionary<string, string> lineup, string nadeType, Vector playerPos)
        {
            try
            {
                var pawn = player.PlayerPawn?.Value;
                if (pawn != null && pawn.IsValid && (pawn.Flags & (uint)PlayerFlags.FL_ONGROUND) != 0)
                    lineup["ViewHeight"] = pawn.ViewOffset.Z.ToString("0.###", CultureInfo.InvariantCulture);
                if (!player.UserId.HasValue || !lastGrenadesData.TryGetValue(player.UserId.Value, out var throws) || throws.Count == 0)
                    return;
                string wanted = nadeType switch
                {
                    "Smoke" => "smoke", "Flash" => "flash", "HE" => "hegrenade", "Decoy" => "decoy",
                    "Molly" => "molotov", "Incendiary" => "incendiary", _ => "",
                };
                for (int i = throws.Count - 1; i >= 0 && i >= throws.Count - 5; i--)
                {
                    var t = throws[i];
                    // A recent throw of the same grenade from about here (a run-up ends a little away).
                    if ((wanted != "" && t.Type != wanted) || (DateTime.Now - t.ThrownTime).TotalSeconds > 180)
                        continue;
                    float dx = t.PlayerPosition.X - playerPos.X, dy = t.PlayerPosition.Y - playerPos.Y;
                    if (dx * dx + dy * dy > 250f * 250f)
                        continue;
                    // Only the throw of this very lineup: thrown with the aim that is being saved.
                    // (A throw with another aim would give the lineup a landing it does not have.)
                    var aimNow = player.PlayerPawn?.Value?.EyeAngles;
                    if (aimNow == null)
                        return;
                    float dPitch = Math.Abs(aimNow.X - t.PlayerAngle.X), dYaw = Math.Abs(aimNow.Y - t.PlayerAngle.Y);
                    if (dYaw > 180f) dYaw = 360f - dYaw;
                    if (dPitch > 0.5f || dYaw > 0.5f)
                        return;
                    lineup["NadePos"] = LineupFormat.Format(t.Position.X, t.Position.Y, t.Position.Z);
                    lineup["NadeVel"] = LineupFormat.Format(t.Velocity.X, t.Velocity.Y, t.Velocity.Z);
                    lineup["ThrowFrom"] = LineupFormat.Format(t.PlayerPosition.X, t.PlayerPosition.Y, t.PlayerPosition.Z);
                    // How it was thrown, as .save notes it (jumpthrow, step, run, which button).
                    if ((!lineup.TryGetValue("Throw", out var given) || string.IsNullOrWhiteSpace(given))
                        && lastThrownInfo.TryGetValue(player.Slot, out var how) && (DateTime.Now - how.At).TotalSeconds <= 180)
                        lineup["Throw"] = how.Throw;
                    lineup["ThrowAim"] = LineupFormat.Format(t.PlayerAngle.X, t.PlayerAngle.Y, 0f);
                    lineup["Duck"] = t.DuckAmount.ToString("0.##", CultureInfo.InvariantCulture);
                    return;
                }
            }
            catch (Exception e)
            {
                Log($"[SaveNade] throw data not added: {e.Message}");
            }
        }

        // Store a recorded throw into the per-player history (source for .last / .back / .rt /
        // .throwindex). Shared by the normal AbsVelocity path and the position-delta recovery
        // path in OnEntitySpawnedHandler.
        public void RecordThrownNade(int client, string nadeType, Vector position, QAngle angle, Vector playerPos, QAngle eyeAngles, ushort itemIndex, float duckAmount, Vector velocity, Vector angularVelocity)
        {
            var data = new GrenadeThrownData(position, angle, velocity, playerPos, eyeAngles, nadeType, DateTime.Now, itemIndex, duckAmount, angularVelocity);
            if (!lastGrenadesData.ContainsKey(client))
                lastGrenadesData[client] = new();
            if (!nadeSpecificLastGrenadeData.ContainsKey(client))
                nadeSpecificLastGrenadeData[client] = new();

            nadeSpecificLastGrenadeData[client][nadeType] = data;
            lastGrenadesData[client].Add(data);
            if (maxLastGrenadesSavedLimit != 0 && lastGrenadesData[client].Count > maxLastGrenadesSavedLimit)
                lastGrenadesData[client].RemoveAt(0);

            // Reset the no-arg .back cursor: a new throw restarts stepping from the newest nade
            // (issue MatchZy-Enhanced#7), and avoids a stale index after the history trim.
            lastGrenadeBackCursor.Remove(client);

            AddThrowToPathRecording(client, data);
        }

        // Every beam is a networked entity that all clients draw. One arc used one beam per sampled tick
        // (up to ~160), so a few players throwing in practice put hundreds of beams on everyone's screen.
        // Cap each arc at MaxArcSegments (the curve still reads fine) and the live total at MaxArcBeams,
        // dropping the oldest arcs first.
        private const int MaxArcSegments = 32;
        private const int MaxArcBeams = 256;
        private readonly Queue<List<CBeam>> _liveArcs = new();
        private int _liveArcBeamCount;

        private static List<Vector> DownsampleArc(List<Vector> pts)
        {
            if (pts.Count - 1 <= MaxArcSegments)
                return pts;

            var step = (pts.Count - 1 + MaxArcSegments - 1) / MaxArcSegments;
            var sampled = new List<Vector>(MaxArcSegments + 2);
            for (int i = 0; i < pts.Count - 1; i += step)
                sampled.Add(pts[i]);
            sampled.Add(pts[^1]);
            return sampled;
        }

        private void RemoveArc(List<CBeam> beams)
        {
            foreach (var b in beams)
                if (b != null && b.IsValid)
                    SafeRemoveEntity(b, "arc");
            beams.Clear();
        }

        // Draw a sampled arc as a chain of CBeams, auto-removed after a few seconds.
        private void DrawArc(List<Vector> pts)
        {
            if (pts.Count < 2)
                return;
            pts = DownsampleArc(pts);
            long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
            var beams = new List<CBeam>(pts.Count - 1);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                var b = Utilities.CreateEntityByName<CBeam>("beam");
                if (b == null)
                    continue;
                b.LifeState = 1;
                b.Width = 1.5f;
                b.Render = Color.Cyan;
                b.EndPos.X = pts[i + 1].X;
                b.EndPos.Y = pts[i + 1].Y;
                b.EndPos.Z = pts[i + 1].Z;
                b.Teleport(pts[i], new QAngle(0, 0, 0), new Vector(0, 0, 0));
                b.DispatchSpawn();
                beams.Add(b);
            }
            // Arcs expire in throw order, so already-removed (empty) ones sit at the head.
            while (_liveArcs.Count > 0 && _liveArcs.Peek().Count == 0)
                _liveArcs.Dequeue();
            _liveArcs.Enqueue(beams);
            _liveArcBeamCount += beams.Count;
            while (_liveArcBeamCount > MaxArcBeams && _liveArcs.Count > 1)
            {
                var oldest = _liveArcs.Dequeue();
                _liveArcBeamCount -= oldest.Count;
                RemoveArc(oldest);
            }

            AddTimer(10.0f, () =>
            {
                _liveArcBeamCount -= beams.Count;
                RemoveArc(beams);
            }, TimerFlags.STOP_ON_MAPCHANGE);
            double elapsedMs = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            if (elapsedMs >= 5.0)
                Log($"[arc perf] Created {beams.Count} beams in {elapsedMs:F1} ms on the game thread.");
        }

        [ConsoleCommand("css_spec", "Switches team to Spectator")]
        public void OnSpecCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;

            // Force respawn before switching to spec to clear any noclip/movement state
            if (player.PlayerPawn?.IsValid == true && player.PlayerPawn.Value != null)
            {
                if (player.PlayerPawn.Value.MoveType == MoveType_t.MOVETYPE_NOCLIP)
                {
                    player.PlayerPawn.Value.MoveType = MoveType_t.MOVETYPE_WALK;
                }
            }

            SideSwitchCommand(player, CsTeam.Spectator);
        }

        [ConsoleCommand("css_fas", "Switches all other players to spectator")]
        [ConsoleCommand("css_watchme", "Switches all other players to spectator")]
        [ConsoleCommand("css_observeme", "Switches all other players to spectator")]
        public void OnFASCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null)
                return;
            // Moves every other player to spectator: admins only.
            if (!IsPlayerAdmin(player, "css_fas", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            SideSwitchCommand(player, CsTeam.None);
        }

        [ConsoleCommand("css_noblind", "Disables flash effect for the player")]
        [ConsoleCommand("css_noflash", "Disables flash effect for the player")]
        public void OnNoFlashCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || player.UserId == null)
                return;

            int userId = player.UserId.Value;

            if (noFlashList.Contains(userId))
            {
                noFlashList.Remove(userId);
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.noflashoff"));
            }
            else
            {
                noFlashList.Add(userId);
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.noflashon"));
                Server.NextFrame(() =>
                {
                    if (!IsPlayerValid(player))
                        return;
                    KillFlashEffect(player);
                });
            }
        }

        [ConsoleCommand("css_breakrestore", "")]
        [ConsoleCommand("css_nobreak", "")]
        [ConsoleCommand("css_repair", "Restores everything .break destroyed")]
        public void OnBreakRestoreCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;

            var gameRules = GetGameRulesProxy()?.GameRules;
            if (gameRules == null)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.breakrestorenorules"));
                return;
            }

            var postCleanUp = CCSGameRules_PostCleanUp.Value;
            if (postCleanUp == null)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.breakrestorenosig"));
                Log("[OnBreakRestoreCommand] CCSGameRules_PostCleanUp signature unresolved - breakrestore skipped.");
                return;
            }

            // A stale signature resolves to a zero handle: the key is there, but the call throws
            // ("Invalid function pointer"). Same answer as a missing key instead of an unhandled throw.
            try
            {
                postCleanUp(gameRules);
            }
            catch (Exception e)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.breakrestorenosig"));
                Log($"[OnBreakRestoreCommand] CCSGameRules_PostCleanUp failed (stale signature?): {e.Message}");
                return;
            }
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.prac.breakrestored"));
        }

        [ConsoleCommand("css_break", "Breaks the breakable entities")]
        public void OnBreakCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;

            var entities = Utilities.FindAllEntitiesByDesignerName<CBreakable>("prop_dynamic").Concat(Utilities.FindAllEntitiesByDesignerName<CBreakable>("func_breakable")).Concat(Utilities.FindAllEntitiesByDesignerName<CBreakable>("prop_door_rotating")).Concat(Utilities.FindAllEntitiesByDesignerName<CBreakable>("func_door")).Concat(Utilities.FindAllEntitiesByDesignerName<CBreakable>("func_door_rotating"));

            foreach (var entity in entities)
            {
                if (entity?.IsValid != true || entity.CBodyComponent?.SceneNode == null)
                    continue;

                var position = entity.CBodyComponent.SceneNode.AbsOrigin;
                var className = entity.DesignerName;
                var handle = entity.Handle.ToString();

                entity.AcceptInput("Break");
            }
        }

        public void KillFlashEffect(CCSPlayerController player)
        {
            if (!IsPlayerValid(player))
                return;
            var playerPawn = player.PlayerPawn.Value;
            if (playerPawn == null)
                return;
            playerPawn.FlashMaxAlpha = 0.5f;
        }

        // CsTeam.None is a special value to mean force all other players to spectator
        private void SideSwitchCommand(CCSPlayerController player, CsTeam team)
        {
            if (team > CsTeam.None)
            {
                // SideSwitchCommand runs inside a chat/console command handler (.t/.ct/.spec), i.e.
                // on the engine's command-dispatch stack - so everything below is marshalled off it
                // via Server.NextFrame first.
                Server.NextFrame(() =>
                {
                    // Controller-only validity, NOT IsPlayerValid: a spectator whose player pawn
                    // the engine already destroyed fails IsPlayerValid's pawn checks, and the
                    // whole switch would silently no-op for exactly the player this path must
                    // serve. Pawn-dependent steps below guard themselves.
                    if (player == null || !player.IsValid || player.Connected != PlayerConnectedState.Connected)
                        return;

                    // Already on the requested side (e.g. .ct while on CT): skip the whole
                    // suicide -> SwitchTeam -> Respawn cycle. Switching to the team you are already on
                    // still runs the engine's ChangeBasePlayerTeamAndPendingTeam path with
                    // req team == current team, which has rarely crashed there - and there is nothing
                    // to switch. Just put a dead player back in on T/CT (never respawn a spectator).
                    // Route through RespawnWhenTeamApplied: a pawn-less ex-spectator no-ops the
                    // fork's Respawn(), the helper handles that case.
                    if ((byte)team == player.TeamNum)
                    {
                        if ((team == CsTeam.Terrorist || team == CsTeam.CounterTerrorist) && !player.PawnIsAlive)
                            RespawnWhenTeamApplied(player, team, attemptsLeft: 5);
                        return;
                    }

                    try
                    {
                        // Kill the live pawn BEFORE changing team. The engine's live-player
                        // ChangeTeam strips/destroys the held weapons inline; weapon-lifecycle hooks
                        // from other plugins (e.g. skin plugins) then re-enter on a half-destroyed
                        // weapon and SIGSEGV *inside* ChangeTeam - the reproducible .t/.ct/.spec
                        // practice crash. A normal death just DROPS the weapons, so a dead,
                        // weaponless player never hits that strip path.
                        CCSPlayerPawn? pawn = player.PlayerPawn.Value;
                        if (pawn != null && pawn.IsValid && player.PawnIsAlive)
                        {
                            // Flag this player so the side-switch suicide does NOT count as a
                            // death on the practice scoreboard. The engine increments the death
                            // stat during EventPlayerDeath, AFTER any restore we could do here -
                            // so the reset is done in the Post EventPlayerDeath handler (fires the
                            // exact death tick → scoreboard never settles on the +1). See
                            // MatchZy.cs. Only flag when a suicide actually fires: a stale flag
                            // (e.g. from a spectator switch with no pawn to kill) would swallow
                            // the player's next real death instead.
                            if (player.UserId.HasValue)
                                MarkPracticeSwitchNoDeath(player.UserId.Value);
                            // A pawn that cannot take damage (e.g. after .coachtest) ignores the
                            // suicide and would reach the team change alive.
                            pawn.TakesDamage = true;
                            pawn.CommitSuicide(explode: false, force: true);
                        }

                        // Do the actual switch a frame later, once the death (and weapon drop) has
                        // settled and the pawn is no longer holding anything to strip.
                        Server.NextFrame(() =>
                        {
                            // Controller-only validity (see the guard at the top of this path):
                            // IsPlayerValid would reject the pawn-less ex-spectator this branch
                            // must handle.
                            if (player == null || !player.IsValid || player.Connected != PlayerConnectedState.Connected)
                                return;
                            try
                            {
                                // For a live T<->CT switch use SwitchTeam, not ChangeTeam. ChangeTeam
                                // is a vtable OFFSET in gamedata (fragile across CS2 builds) and runs
                                // the engine's full live team-change path (weapon strip → plugin hooks
                                // → SIGSEGV). SwitchTeam is SIGNATURE-based (build-robust) and just
                                // sets the team number; the Respawn below puts the player in on the
                                // new side.
                                // TWO exceptions - in both the pawn is dead / absent, so the engine's
                                // weapon-strip path has nothing to strip and the full path is safe:
                                // 1. Target Spectator: SwitchTeam only accepts play teams -
                                //    SwitchTeam(Spectator=1) logs "CCSPlayerPawnBase::SwitchTeam( 1 )
                                //    - invalid team index." and does nothing. Use ChangeTeam. No
                                //    respawn (spectator).
                                // 2. Source Spectator/None (.t/.ct while spectating): SwitchTeam only
                                //    writes the team number - it does NOT leave observer mode or
                                //    create a player pawn, so a follow-up Respawn fires on an
                                //    observer-state controller. That is the never-respawn-a-Spectator
                                //    crash class; live symptom is the client dropping itself with
                                //    NETWORK_DISCONNECT_LOOPDEACTIVATE right after the switch.
                                //    ChangeTeam alone is not enough either: it applies the team but
                                //    leaves the controller POSSESSING the observer pawn, and the
                                //    respawn vfunc no-ops while observing - the player lands on the
                                //    team but stays dead forever. Upstream MatchZy never solved this
                                //    (it blocks the switch with "use the team menu").
                                //    Every CSS-level API was tried and fails here:
                                //    ExecuteClientCommandFromServer only dispatches registered
                                //    ConCommands (FindConCommand) and jointeam is handled in the
                                //    game's ClientCommand dispatch -> silent no-op;
                                //    ExecuteClientCommand pushes the command to the client, which
                                //    refuses server-pushed jointeam -> also inert; and SetPawn on
                                //    the detached dead pawn SIGSEGVs (both the CSS 4-arg binding
                                //    and a CS2Fixes-matched 6-arg binding - confirmed twice live).
                                //    Working fix: call the ENGINE's own join handler directly -
                                //    HandleCommand_JoinTeam(controller, team, 2 = immediate) -
                                //    exactly what the engine's spectate/jointeam commands invoke
                                //    (see handleCommandJoinTeam). Falls back to ChangeTeam (team
                                //    applies, player stays dead, helper nags the team menu) if the
                                //    gamedata key is missing (gamedata/matchzy.json not deployed).
                                // Never from team None (still in the team menu): the join handler on an
                                // unassigned controller is the 0.8.88 crash class. They pick a team first.
                                if (player.TeamNum == (byte)CsTeam.None)
                                {
                                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.spectatorbroken"));
                                    return;
                                }
                                bool fromSpectator = player.TeamNum <= (byte)CsTeam.Spectator;
                                bool joinHandlerUsed = true;
                                if (team == CsTeam.Spectator)
                                {
                                    // Only once the pawn is really dead: the suicide above can be a
                                    // no-op or land a few ticks late (see MoveToSpectatorWhenDead).
                                    MoveToSpectatorWhenDead(player, suicideSent: true);
                                }
                                else if (fromSpectator)
                                {
                                    try
                                    {
                                        handleCommandJoinTeam.Value.Invoke(player, (byte)team, 2, 0f);
                                    }
                                    catch (Exception joinEx)
                                    {
                                        Log($"[SideSwitchCommand] HandleCommand_JoinTeam unavailable ({joinEx.Message}), falling back to ChangeTeam");
                                        player.ChangeTeam(team);
                                        joinHandlerUsed = false;
                                    }
                                }
                                else
                                {
                                    player.SwitchTeam(team);
                                }

                                // Practice: respawn onto an actual playing side (T/CT) so you're
                                // live instantly. NEVER respawn when the target is Spectator -
                                // respawning a spectator crashes the server.
                                if (team == CsTeam.Terrorist || team == CsTeam.CounterTerrorist)
                                {
                                    if (fromSpectator && !joinHandlerUsed)
                                    {
                                        // The ChangeTeam fallback leaves the controller observing;
                                        // a Respawn on that controller is the never-respawn-a-
                                        // spectator crash class. The player joins via the team menu.
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.spectatorbroken"));
                                    }
                                    else if (fromSpectator)
                                    {
                                        // The join handler applies the team a few frames later; the
                                        // helper polls for it to land, then respawns.
                                        RespawnWhenTeamApplied(player, team, RespawnRetryAttempts);
                                    }
                                    else
                                    {
                                        player.Respawn();
                                    }
                                }
                            }
                            catch (Exception ex)
                            {
                                // Not the "from spectator" text: this is any failure, also T <-> CT.
                                Log($"[SideSwitchCommand] Switch to {team} failed: {ex}");
                                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.teamswitchfailed"));
                            }
                        });
                    }
                    catch (Exception ex)
                    {
                        Log($"[SideSwitchCommand] Switch to {team} failed before the team change: {ex}");
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.teamswitchfailed"));
                    }
                });
                return;
            }

            // .watchme / .fas: force every OTHER human to spectator. Same crash class as the self
            // switch above - x.ChangeTeam(Spectator) on a live pawn runs the weapon-strip path and
            // other plugins' weapon hooks re-enter on a half-destroyed weapon -> SIGSEGV. Use the same
            // safe path: off the command stack -> CommitSuicide (drops weapons) -> next frame
            // SwitchTeam(Spectator) (signature-based). No respawn (spectator).
            Server.NextFrame(() =>
            {
                foreach (var x in Utilities.GetPlayers())
                {
                    if (x == null || !x.IsValid || x.IsBot || x.IsHLTV || x.UserId == player.UserId)
                        continue;
                    var target = x;
                    try
                    {
                        CCSPlayerPawn? pawn = target.PlayerPawn.Value;
                        if (pawn != null && pawn.IsValid && target.PawnIsAlive)
                        {
                            // .fas moves the others to spectator; that suicide is not a death either.
                            if (target.UserId.HasValue)
                                MarkPracticeSwitchNoDeath(target.UserId.Value);
                            // A pawn that cannot take damage ignores the suicide.
                            pawn.TakesDamage = true;
                            pawn.CommitSuicide(explode: false, force: true);
                        }
                        Server.NextFrame(() =>
                        {
                            // Gate on controller validity only: after the suicide the pawn may be
                            // invalid, but ChangeTeam operates on the controller.
                            if (target == null || !target.IsValid)
                                return;
                            // ChangeTeam, NOT SwitchTeam: SwitchTeam is signature-based and only accepts
                            // play teams (T/CT) - SwitchTeam(Spectator=1) logs
                            // "CCSPlayerPawnBase::SwitchTeam( 1 ) - invalid team index." and does nothing.
                            // The pawn was just suicided above (dead, weapons dropped), so ChangeTeam's
                            // weapon-strip path has nothing to strip -> no crash. No respawn (spectator).
                            // Only once the pawn is really dead (see MoveToSpectatorWhenDead).
                            MoveToSpectatorWhenDead(target, suicideSent: true);
                        });
                    }
                    catch (Exception ex)
                    {
                        Log($"[watchme] {ex.Message}");
                    }
                }
            });
        }

        private const int RespawnRetryAttempts = 20;

        // Engine CCSPlayerController::HandleCommand_JoinTeam(controller, team, flags, f)
        // - the function the engine's own "jointeam" client command dispatches to
        // (identified in libserver.so build 14173 by its error string
        // "HandleCommand_JoinTeam( %d ) - invalid team index."). flags: bit 1 set
        // (value 3) queues the change to the next round for a dead/spectating player
        // ("teamchange_pending"); value 2 applies the join IMMEDIATELY - the engine's
        // internal spectate handler calls (controller, 1, 2). This runs the complete
        // join flow (leave observer mode, set up the pawn) that no CSS-callable API
        // reaches: ChangeTeam leaves the controller observing, and both
        // ExecuteClientCommand variants fail to deliver "jointeam" (see the comment at
        // the call site). Resolved from the gamedata key
        // "CBasePlayerController_HandleCommand_JoinTeam" (the name the gamedata regen
        // tooling emits) or the older "CCSPlayerController_HandleCommandJoinTeam", shipped
        // in the plugin's own gamedata/matchzy.json so it resolves on both the fork and
        // stock upstream CounterStrikeSharp (regenerate via the CS2SigMaker/ida-pro-mcp
        // tooling if a CS2 update breaks it). Both names are accepted because a regen
        // renamed the key once and silently broke this path. If neither key is present
        // GetSignature throws, the caller catches and falls back to ChangeTeam + the
        // team-menu hint.
        private static readonly string[] HandleCommandJoinTeamKeys =
        {
            "CBasePlayerController_HandleCommand_JoinTeam",
            "CCSPlayerController_HandleCommandJoinTeam",
        };

        private static readonly Lazy<MemoryFunctionVoid<CCSPlayerController, int, int, float>> handleCommandJoinTeam =
            new(() => new MemoryFunctionVoid<CCSPlayerController, int, int, float>(ResolveHandleCommandJoinTeamSignature()));

        private static string ResolveHandleCommandJoinTeamSignature()
        {
            Exception? last = null;
            foreach (var key in HandleCommandJoinTeamKeys)
            {
                try
                {
                    return MzGameData.GetSignature(key);
                }
                catch (Exception e)
                {
                    last = e;
                }
            }
            throw new InvalidOperationException(
                $"None of the gamedata keys {string.Join(", ", HandleCommandJoinTeamKeys)} is present in gamedata/matchzy.json.", last);
        }

        // Respawn a player once a spectator->team join (client-issued "jointeam", see
        // SideSwitchCommand) has actually applied. The join lands some frames/net round
        // trips later, so poll on a short timer instead of a single next-frame check.
        // Stops as soon as the player is alive, disconnects, practice ends, or attempts
        // run out (~2s at 0.1s per attempt).
        //
        // Traps this helper works around (all confirmed on a live server):
        // - Do NOT gate on IsPlayerValid: it requires a valid PLAYER pawn, which an
        //   ex-spectator may not have, so the guard would bail out every attempt.
        //   Controller-level validity is enough for the calls below.
        // - The fork's Respawn() early-returns on a null pawn; when the pawn handle is
        //   empty, call the CCSPlayerController_Respawn vfunc directly (it recreates the
        //   pawn).
        // - The controller may still possess the OBSERVER pawn after the team applies; in
        //   that state the respawn vfunc no-ops, so a few plain Respawn() attempts are
        //   followed by one escalation: re-possess the player pawn via the FULL-ARITY
        //   SetPawn binding (setPawnFullArity - the CSS built-in 4-arg binding SIGSEGVs,
        //   see its comment), then the respawn vfunc. This mirrors CS2Fixes'
        //   CCSPlayerController::Respawn() exactly.
        // - If nothing lands, tell the player to use the team menu (upstream MatchZy's
        //   fallback for this same engine limitation).
        // keepGoing: optional predicate replacing the default "still in practice" check (the
        // match-setup auto-placement respawns during the ready phase, where isPractice is false).
        private void RespawnWhenTeamApplied(CCSPlayerController player, CsTeam team, int attemptsLeft, Func<bool>? keepGoing = null)
        {
            AddTimer(0.1f, () =>
            {
                if (!(keepGoing?.Invoke() ?? isPractice) || player == null || !player.IsValid || player.Connected != PlayerConnectedState.Connected)
                    return;
                if (player.PawnIsAlive)
                    return;
                if (player.TeamNum == (byte)team)
                {
                    try
                    {
                        // NO SetPawn escalation here - EVER. Re-possessing the detached dead
                        // pawn of an ex-spectator SIGSEGVs, confirmed twice on a live server
                        // (with the CSS built-in 4-arg binding AND with the CS2Fixes-matched
                        // full-arity binding). CS2Fixes only ever calls SetPawn on a pawn the
                        // controller still possesses (their spec-joiners go through the
                        // ENGINE's own jointeam handler first, hooked at the metamod level,
                        // which CSS plugins cannot trigger).
                        if (player.PlayerPawn.Value == null)
                        {
                            Log($"[RespawnWhenTeamApplied] {player.PlayerName}: pawn handle empty, calling Respawn vfunc directly ({attemptsLeft} attempts left)");
                            VoidThisVFunc(player.Handle, MzGameData.GetOffset("CCSPlayerController_Respawn"))(player.Handle);
                        }
                        else
                        {
                            player.Respawn();
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"[RespawnWhenTeamApplied] respawn failed: {ex.Message}");
                        return;
                    }
                    // Don't stop yet: verify next attempt that the respawn actually took
                    // (it can no-op while the join is still settling).
                }
                if (attemptsLeft > 1)
                {
                    RespawnWhenTeamApplied(player, team, attemptsLeft - 1, keepGoing);
                }
                else
                {
                    Log($"[RespawnWhenTeamApplied] gave up: {player.PlayerName} team={player.TeamNum} target={(byte)team} pawnNull={player.PlayerPawn.Value == null} alive={player.PawnIsAlive}");
                    // Only when the player is on the side they asked for and still dead. Someone
                    // who changed their mind (T -> CT -> T, or on to Spectator) while this was
                    // polling has nothing wrong with them and gets no message.
                    // Practice only (keepGoing == null). In a warmup or a match setup the engine
                    // spawns the player itself with the next restart: a team change while the warmup
                    // round is loading stays dead for longer than this helper waits, and the player
                    // got an error message for a switch that worked.
                    if (keepGoing == null && player.TeamNum == (byte)team && !player.PawnIsAlive)
                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.teamswitchfailed"));
                }
            });
        }

        // Snapshot every live utility entity (projectiles + smoke clouds + infernos),
        // deduped by handle. Snapshotting first avoids removing during enumeration (crash).
        private List<(CBaseEntity entity, string label)> GatherUtilityEntities()
        {
            // One pass over the entity list. Six FindAllEntitiesByDesignerName calls (one per
            // projectile type) walked the whole list six times on every grenade detonation while
            // .autoclear was on.
            var entities = new List<(CBaseEntity? entity, string label)>();
            foreach (var e in Utilities.GetAllEntities())
            {
                if (e == null || e.Handle == nint.Zero)
                    continue;
                string? label = e.DesignerName switch
                {
                    "smokegrenade_projectile" => "smoke",
                    "molotov_projectile" => "molotov",
                    "inferno" => "inferno",
                    "hegrenade_projectile" => "hegrenade",
                    "flashbang_projectile" => "flashbang",
                    "decoy_projectile" => "decoy",
                    _ => null,
                };
                if (label != null)
                    entities.Add((new CBaseEntity(e.Handle), label));
            }

            var unique = new List<(CBaseEntity entity, string label)>();
            var seen = new HashSet<nint>();
            foreach (var (entity, label) in entities)
            {
                if (entity == null || entity.Handle == nint.Zero)
                    continue;
                if (!seen.Add(entity.Handle))
                    continue;
                unique.Add((entity, label));
            }
            return unique;
        }

        // Wipes blood and bullet-hole decals on every client. Decals are client-side, so nothing on
        // the server can remove them; the engine's own GE_ClearWorldDecalsEvent (202, world: walls,
        // floors) and GE_ClearEntityDecalsEvent (203, props and other entities) tell each client to
        // drop them. flagstoclear is a decal-type mask: all bits set clears every type.
        public void ClearDecalsForAll()
        {
            if (!isPractice)
                return;
            foreach (int id in new[] { 202, 203 })
            {
                try
                {
                    var msg = UserMessage.FromId(id);
                    msg.SetUInt("flagstoclear", uint.MaxValue);
                    var recipients = new RecipientFilter();
                    recipients.AddAllPlayers();
                    msg.Send(recipients);
                }
                catch (Exception ex)
                {
                    Log($"[ClearDecals] Could not send decal clear message {id}: {ex.Message}");
                }
            }
        }

        public void RemoveGrenadeEntities()
        {
            if (!isPractice)
                return;

            // Drop pending detonation times: .clear before utility lands left stale entries that made a
            // later .rt print absurd flight times.
            lastGrenadeThrownTime.Clear();
            molotovProjectileThrows.Clear();
            infernoStartTimes.Clear();

            var unique = GatherUtilityEntities();
            // Defer actual removal to next frame to avoid touching entities mid-update
            Server.NextFrame(() =>
            {
                foreach (var (entity, label) in unique)
                {
                    SafeRemoveEntity(entity, label);
                }
            });
        }

        // Clear all utility EXCEPT what sits within `radius` of keepPos. Used by .autoclear
        // on a detonation: the just-detonated smoke cloud / inferno spawns at the detonation
        // point, so keeping a small radius preserves the newest result while wiping older util.
        public void ClearUtilityExcept(Vector keepPos, float radius)
        {
            if (!isPractice)
                return;

            var unique = GatherUtilityEntities();
            float r2 = radius * radius;
            Server.NextFrame(() =>
            {
                foreach (var (entity, label) in unique)
                {
                    if (entity != null && entity.IsValid && entity.AbsOrigin is { } o)
                    {
                        float dx = o.X - keepPos.X, dy = o.Y - keepPos.Y, dz = o.Z - keepPos.Z;
                        if (dx * dx + dy * dy + dz * dz <= r2)
                            continue;   // keep the just-detonated / nearby utility
                    }
                    SafeRemoveEntity(entity, label);
                }
            });
        }

        // Called from every detonate handler. Runs the opt-in detonation behaviors:
        // .autoclear (wipe older utility, keep what just detonated at (x,y,z)) and
        // .landmarker (draw a temporary beam at the detonation point).
        public void OnUtilityDetonated(float x, float y, float z)
        {
            if (!isPractice)
                return;
            if (autoClearUtility)
                ClearUtilityExcept(new Vector(x, y, z), 200f);
            if (showLandingMarkers)
                DrawLandingMarker(x, y, z);
        }

        // Landing marker: a short vertical beam at a detonation point, auto-removed after a
        // few seconds. Reuses the CBeam draw from the spawn markers; removes itself on its own timer.
        private void DrawLandingMarker(float x, float y, float z)
        {
            CBeam? beam = Utilities.CreateEntityByName<CBeam>("beam");
            if (beam == null)
                return;
            beam.LifeState = 1;
            beam.Width = 3;
            beam.Render = Color.Yellow;
            Vector basePos = new Vector(x, y, z + 4.0f);
            beam.EndPos.X = x;
            beam.EndPos.Y = y;
            beam.EndPos.Z = z + 70.0f;
            beam.Teleport(basePos, new QAngle(0, 0, 0), new Vector(0, 0, 0));
            beam.DispatchSpawn();
            // Resolved through the handle (a map change frees the entity) and dropped on map change.
            uint beamRaw = beam.EntityHandle.Raw;
            AddTimer(6.0f, () =>
            {
                var live = new CHandle<CBeam>(beamRaw).Value;
                if (live != null && live.IsValid)
                    SafeRemoveEntity(live, "landmarker");
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        private void SafeRemoveEntity(CBaseEntity? entity, string label)
        {
            // Extra validation to avoid native crashes (invalid handle / already freed)
            if (entity == null || entity.Handle == nint.Zero || !entity.IsValid)
                return;

            try
            {
                // Some entities are safer to kill than remove directly
                entity.AcceptInput("Kill");
            }
            catch
            {
                // Fallback to Remove if Kill input is not supported
                try
                {
                    entity.Remove();
                }
                catch (Exception ex)
                {
                    Log($"[RemoveGrenadeEntities] Failed to remove {label}: {ex.Message}");
                }
            }
        }

        public void ExecDryRunCFG()
        {
            var absolutePath = Path.Join(Server.GameDirectory + "/csgo/cfg", dryrunCfgPath);

            // We try to find the CFG in the cfg folder, if it is not there then we execute the default CFG.
            if (File.Exists(absolutePath))
            {
                ExecModeCfgAndRestart(dryrunCfgPath, "mp_restartgame 1;mp_warmup_end;");
            }
            else
            {
                Server.ExecuteCommand("ammo_grenade_limit_default 1;ammo_grenade_limit_flashbang 2;ammo_grenade_limit_total 4;bot_quota 0;cash_player_bomb_defused 300;cash_player_bomb_planted 300;cash_player_damage_hostage -30;cash_player_interact_with_hostage 300;cash_player_killed_enemy_default 300;cash_player_killed_enemy_factor 1;cash_player_killed_hostage -1000;cash_player_killed_teammate -300;cash_player_rescued_hostage 1000;cash_team_elimination_bomb_map 3250;cash_team_elimination_hostage_map_ct 3000;cash_team_elimination_hostage_map_t 3000;cash_team_hostage_alive 0;cash_team_hostage_interaction 600;cash_team_loser_bonus 1400;cash_team_loser_bonus_consecutive_rounds 500;cash_team_planted_bomb_but_defused 600;cash_team_rescued_hostage 600;cash_team_terrorist_win_bomb 3500;cash_team_win_by_defusing_bomb 3500;");
                Server.ExecuteCommand("cash_team_win_by_hostage_rescue 2900;cash_team_win_by_time_running_out_bomb 3250;cash_team_win_by_time_running_out_hostage 3250;ff_damage_reduction_bullets 0.33;ff_damage_reduction_grenade 0.85;ff_damage_reduction_grenade_self 1;ff_damage_reduction_other 0.4;mp_afterroundmoney 0;mp_autokick 0;mp_autoteambalance 0;mp_backup_restore_load_autopause 1;mp_backup_round_auto 1;mp_buy_anywhere 0;mp_buy_during_immunity 0;mp_buytime 20;mp_c4timer 40;mp_ct_default_melee weapon_knife;mp_ct_default_primary \"\";mp_ct_default_secondary weapon_hkp2000;mp_death_drop_defuser 1;mp_death_drop_grenade 2;mp_death_drop_gun 1;mp_defuser_allocation 0;mp_drop_knife_enable 0;mp_display_kill_assists 1;mp_endmatch_votenextmap 0;mp_forcecamera 1;mp_free_armor 0;mp_freezetime 6;mp_friendlyfire 1;mp_give_player_c4 1;mp_halftime 1;mp_halftime_duration 15;mp_halftime_pausetimer 0;mp_ignore_round_win_conditions 0;mp_limitteams 0;mp_match_can_clinch 1;mp_match_end_restart 0;mp_maxmoney 16000;mp_maxrounds 24;mp_molotovusedelay 0;mp_overtime_enable 1;mp_overtime_halftime_pausetimer 0;mp_overtime_maxrounds 6;mp_overtime_startmoney 10000;mp_playercashawards 1;mp_randomspawn 0;mp_respawn_immunitytime 0;mp_respawn_on_death_ct 0;mp_respawn_on_death_t 0;mp_round_restart_delay 5;mp_roundtime 1.92;mp_roundtime_defuse 1.92;mp_roundtime_hostage 1.92;mp_solid_teammates 1;mp_starting_losses 1;mp_startmoney 16000;mp_t_default_melee weapon_knife;mp_t_default_primary \"\";mp_t_default_secondary weapon_glock;mp_teamcashawards 1;mp_timelimit 0;mp_weapons_allow_map_placed 1;mp_weapons_allow_zeus 1;mp_weapons_glow_on_ground 0;mp_win_panel_display_time 3;occlusion_test_async 0;spec_freeze_deathanim_time 0;spec_freeze_panel_extended_time 0;spec_freeze_time 2;spec_freeze_time_lock 2;spec_replay_enable 0;sv_allow_votes 1;sv_auto_full_alltalk_during_warmup_half_end 0;sv_coaching_enabled 1;sv_competitive_official_5v5 1;sv_deadtalk 1;sv_hibernate_postgame_delay 300;sv_holiday_mode 0;sv_ignoregrenaderadio 0;sv_occlude_players 1;sv_talk_enemy_dead 0;sv_talk_enemy_living 0;sv_voiceenable 1;tv_relayvoice 1;mp_team_timeout_max 4;mp_team_timeout_time 30;sv_vote_command_delay 0;cash_team_bonus_shorthanded 0;cash_team_loser_bonus_shorthanded 0;mp_spectators_max 20;mp_team_intro_time 0;mp_restartgame 3;mp_warmup_end;");
            }
        }

        public void ExecExitDryCFG()
        {
            Server.ExecuteCommand("mp_restartgame 1;mp_warmup_end");
        }

        public void ExecUnpracCommands()
        {
            // Bot jiggle and its position markers belong to the practice session; the next session
            // used to start with bots already jiggling.
            _botJiggleOn = false;
            ClearBotPosViz();
            ResetPracticeExtras();

            // A .ff still running when practice ends would leave the server at 5x (and players
            // frozen) until its 10 s timer fired; end it now.
            if (fastForwardTimer != null || preFastForwardMoveTypes != null)
            {
                fastForwardTimer?.Kill();
                ResetFastForward();
            }
            // Same for .nadespeed with a grenade still in the air: host_timescale is a cheat convar,
            // so the tick's own reset came one frame after sv_cheats went off and was refused,
            // leaving warmup or the match in slow motion.
            RestoreNadeSpeed();
            nadeSpeedScale = 1f;
            // prac.cfg settings no mode cfg resets: undo them here, before sv_cheats goes off (buddha is
            // a cheat command). Otherwise all-talk and buddha stayed on into a dry run or warmup.
            Server.ExecuteCommand("buddha 0; buddha_ignore_bots 0; sv_full_alltalk 0; sv_showimpacts 0;");
            // A .bot still waiting for its bot holds the quota think (HoldBotQuotaAdds).
            ReleaseBotQuotaAdds();
            RestorePracticeTeamSize();
            QuietShootingLog(false);
            // .bot / .botshoot set bot_stop/bot_freeze/bot_zombie 1 and bot_dont_shoot 1. They are cheat
            // cvars, so they can only be reset while sv_cheats is still on (same as LeaveModeOnUnload);
            // left at 1 the warmup and match bots stood still and never fired. bot_difficulty is left
            // alone: the warmup bot code sets its own.
            Server.ExecuteCommand("bot_stop 0; bot_freeze 0; bot_zombie 0; bot_dont_shoot 0");
            // sv_infinite_ammo is cheat protected as well: after sv_cheats went off the server
            // refused the reset ("is cheat protected, change ignored"), so it goes here too.
            Server.ExecuteCommand("sv_infinite_ammo 0");
            Server.ExecuteCommand("sv_cheats false;sv_grenade_trajectory_prac_pipreview false;sv_grenade_trajectory_prac_trailtime 0; mp_ct_default_grenades \"\"; mp_ct_default_primary \"\"; mp_t_default_grenades \"\"; mp_t_default_primary \"\"; mp_teammates_are_enemies false;");
            Server.ExecuteCommand("mp_death_drop_defuser true; mp_death_drop_taser true; mp_drop_knife_enable false; mp_death_drop_grenade 2; ammo_grenade_limit_total 4; ammo_grenade_limit_flashbang 2; ammo_grenade_limit_default 1; mp_defuser_allocation 0; mp_force_pick_time 15");
        }

        // Leaves practice mode (and a dry run) without resetting the match: .exitprac / .match reset
        // it right after, a match load keeps the config it is loading. A match loaded during .prac
        // used to keep isPractice on through its warmup (practice commands worked) and never ran the
        // unprac commands, so prac.cfg values no mode cfg resets (default grenades, infinite ammo)
        // carried into the knife round and the live match. The unprac commands are queued, so what
        // the caller queues next (the match's cvars, warmup.cfg, a changelevel) runs after them.
        private void EndPracticeMode()
        {
            isPractice = false;
            isDryRun = false;
            ResetAllPlayerPracticeSettings(enteringPractice: false);
            CleanupAllCollisionTimers();
            ExecUnpracCommands();
            RemoveSpawnBeams();
            // ResetMatch clears these as well, but a successful match load does not run it.
            pracUsedBots = new Dictionary<int, Dictionary<string, object>>();
            noFlashList = new();
            lastGrenadesData = new();
            nadeSpecificLastGrenadeData = new();
        }

        public bool IsValidPositionForLastGrenade(CCSPlayerController player, int position)
        {
            int userId = player.UserId!.Value;
            if (!lastGrenadesData.ContainsKey(userId) || lastGrenadesData[userId].Count <= 0)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nothrownnades"));
                return false;
            }

            if (lastGrenadesData[userId].Count < position)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.grenadehistory", $"{lastGrenadesData[userId].Count}"));
                return false;
            }

            return true;
        }

        public void RethrowSpecificNade(CCSPlayerController player, string nadeType)
        {
            if (!isPractice || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            if (!nadeSpecificLastGrenadeData.ContainsKey(userId) || !nadeSpecificLastGrenadeData[userId].ContainsKey(nadeType))
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nothrownnadestype", nadeType));
                return;
            }
            GrenadeThrownData grenadeThrown = nadeSpecificLastGrenadeData[userId][nadeType];
            if (grenadeThrown != null)
                AddTimer(grenadeThrown.Delay, () => { if (isPractice && IsPlayerValid(player)) grenadeThrown.Throw(player, SmokeColorForThrow(player)); }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        // Practice teleports (.back, .last, .loadpos, .loadnade) only move a living player on T/CT:
        // teleporting a dead pawn or a spectator moves an entity the player is not controlling.
        private bool CanPracticeTeleport(CCSPlayerController? player)
        {
            if (player == null || !IsPlayerValid(player))
                return false;
            if (player.TeamNum != (byte)CsTeam.Terrorist && player.TeamNum != (byte)CsTeam.CounterTerrorist)
                return false;
            if (player.PlayerPawn.Value!.LifeState != (byte)LifeState_t.LIFE_ALIVE)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.prac.mustbealive"));
                return false;
            }
            return true;
        }

        public void HandleBackCommand(CCSPlayerController? player, string number)
        {
            if (!isPractice || player == null || !player.UserId.HasValue)
                return;
            // Guard here (not only in css_back) so the chat .back path is covered too.
            if (!CanPracticeTeleport(player))
                return;
            int userId = player.UserId.Value;
            if (!string.IsNullOrWhiteSpace(number))
            {
                if (int.TryParse(number, out int positionNumber) && positionNumber >= 1)
                {
                    if (IsValidPositionForLastGrenade(player, positionNumber))
                    {
                        positionNumber -= 1;
                        lastGrenadesData[userId][positionNumber].LoadPosition(player);
                        // Prime the cursor so a following no-arg .back steps older from here.
                        lastGrenadeBackCursor[userId] = positionNumber;
                        PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.tptogrenade", $"{positionNumber + 1}/{lastGrenadesData[userId].Count}"));
                    }
                }
                else
                {
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.backinvalidvalue"));
                    return;
                }
            }
            else
            {
                // No-arg .back: step iteratively backward through nade history (CS:GO prac
                // parity, issue MatchZy-Enhanced#7). First press jumps to the newest nade;
                // each subsequent press steps one older; at the oldest it stops (no wrap).
                if (!lastGrenadesData.ContainsKey(userId) || lastGrenadesData[userId].Count <= 0)
                {
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nothrownnades"));
                    return;
                }
                int count = lastGrenadesData[userId].Count;
                int cursor;
                if (!lastGrenadeBackCursor.TryGetValue(userId, out cursor))
                {
                    // First press with no active cursor: jump to the most recent nade.
                    cursor = count - 1;
                }
                else if (cursor <= 0)
                {
                    // Already at the oldest nade in history - don't wrap around.
                    lastGrenadeBackCursor[userId] = 0;
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.backatoldest"));
                    return;
                }
                else
                {
                    // Step one grenade older.
                    cursor -= 1;
                }
                // Defensive clamp: the history can only shrink from the front on a new throw,
                // and a throw resets the cursor, so this should already be in range.
                if (cursor >= count)
                    cursor = count - 1;
                lastGrenadeBackCursor[userId] = cursor;
                lastGrenadesData[userId][cursor].LoadPosition(player);
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.tptogrenade", $"{cursor + 1}/{count}"));
            }
        }

        public void HandleThrowIndexCommand(CCSPlayerController? player, string argString)
        {
            if (!isPractice || !IsPlayerValid(player))
                return;
            int userId = player!.UserId!.Value;

            if (string.IsNullOrEmpty(argString))
            {
                int thrownCount = lastGrenadesData.ContainsKey(userId) ? lastGrenadesData[userId].Count : 0;
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.throwindextonumber", thrownCount));
                return;
            }

            string[] argsList = argString.Split();

            foreach (string arg in argsList)
            {
                if (int.TryParse(arg, out int positionNumber) && positionNumber >= 1)
                {
                    if (IsValidPositionForLastGrenade(player, positionNumber))
                    {
                        positionNumber -= 1;
                        GrenadeThrownData grenadeThrown = lastGrenadesData[userId][positionNumber];
                        AddTimer(grenadeThrown.Delay, () => { if (isPractice && IsPlayerValid(player)) grenadeThrown.Throw(player, SmokeColorForThrow(player)); }, TimerFlags.STOP_ON_MAPCHANGE);
                        PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.throwgrenadehistory", $"{positionNumber + 1}/{lastGrenadesData[userId].Count}"));
                    }
                }
                else
                {
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.backnegativenumber", arg));
                }
            }
        }

        public void HandleDelayCommand(CCSPlayerController? player, string delay)
        {
            if (!isPractice || !IsPlayerValid(player))
                return;

            if (!isPractice || player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            if (string.IsNullOrWhiteSpace(delay))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!delay <delay_in_seconds>"));
                return;
            }

            // 0 is allowed so a previously set delay can be cleared.
            if (float.TryParse(delay, out float delayInSeconds) && delayInSeconds >= 0)
            {
                if (IsValidPositionForLastGrenade(player, 0))
                {
                    lastGrenadesData[userId].Last().Delay = delayInSeconds;
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.delaygrenade", $"{delayInSeconds:0.00}", $"{lastGrenadesData[userId].Count}"));
                }
            }
            else
            {
                // Invalid number: show usage. The old reply indexed lastGrenadesData[userId] (KeyNotFound
                // with no throw history) and its text claimed the delay had been set.
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!delay <delay_in_seconds>"));
                return;
            }
        }

        public void DisplayPracticeTimerCenter(int userId)
        {
            if (!playerTimers.TryGetValue(userId, out var practiceTimer))
                return;
            // Practice ended while the REPEAT timer was running: stop it here so it doesn't keep
            // ticking into the match.
            if (!isPractice)
            {
                practiceTimer.KillTimer();
                playerTimers.Remove(userId);
                return;
            }
            if (!playerData.ContainsKey(userId))
                return;
            if (!IsPlayerValid(playerData[userId]))
                return;
            var timerPlayer = playerData[userId];
            // An open menu (.nades, .strats) owns the center panel; the timer keeps running.
            // The .startround countdown does too while it runs.
            if (IsCenterMenuOpen(timerPlayer) || startRoundPending)
                return;
            timerPlayer.PrintToCenter(Localizer.ForPlayer(timerPlayer, "matchzy.prac.timercenter", playerTimers[userId].GetTimerResult().ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)));
        }

        // Kill and drop every running .timer. Called on any exit from practice mode.
        public void ClearPracticeTimers()
        {
            foreach (var practiceTimer in playerTimers.Values)
                practiceTimer.KillTimer();
            playerTimers.Clear();
            ClearPracticeRepeats();
            ClearPracticeCountdowns();
        }

        [ConsoleCommand("css_throw", "Throws the last thrown grenade")]
        [ConsoleCommand("css_rethrow", "Throws the last thrown grenade")]
        [ConsoleCommand("css_rt", "Throws the last thrown grenade")]
        public void OnRethrowCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            if (!lastGrenadesData.ContainsKey(userId) || lastGrenadesData[userId].Count <= 0)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nothrownnades"));
                return;
            }
            GrenadeThrownData lastGrenade = lastGrenadesData[userId].Last();
            if (lastGrenade != null)
                AddTimer(lastGrenade.Delay, () => { if (isPractice && IsPlayerValid(player)) lastGrenade.Throw(player, SmokeColorForThrow(player)); }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        [ConsoleCommand("css_grt", "Rethrows every player's last thrown grenade at once")]
        [ConsoleCommand("css_globalrethrow", "Rethrows every player's last thrown grenade at once")]
        public void OnGlobalRethrowCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            // Throws for every player on the server: admins only.
            if (!IsPlayerAdmin(player, "css_grt", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            int thrown = 0;
            foreach (var target in Utilities.GetPlayers())
            {
                // Re-validate every target - GetPlayers can include stale/disconnecting slots.
                if (!IsPlayerValid(target) || !target.UserId.HasValue)
                    continue;
                int userId = target.UserId.Value;
                if (!lastGrenadesData.ContainsKey(userId) || lastGrenadesData[userId].Count <= 0)
                    continue;

                GrenadeThrownData lastGrenade = lastGrenadesData[userId].Last();
                if (lastGrenade == null)
                    continue;

                // Capture the target so the delayed callback throws for the right player;
                // Throw() re-validates before touching the pawn (safe if they leave meanwhile).
                CCSPlayerController thrower = target;
                AddTimer(lastGrenade.Delay, () => { if (isPractice && IsPlayerValid(thrower)) lastGrenade.Throw(thrower, SmokeColorForThrow(thrower)); }, TimerFlags.STOP_ON_MAPCHANGE);
                thrown++;
            }

            if (player != null)
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.rethrewcount", thrown));
        }

        // Normalize a named-position slot: trim, lowercase, keep [a-z0-9_-], cap length.
        // Empty result => caller falls back to the default (no-arg) slot.
        private static string SanitizePosName(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "";
            var sb = new System.Text.StringBuilder();
            foreach (char c in raw.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-')
                    sb.Append(c);
                if (sb.Length >= 24)
                    break;
            }
            return sb.ToString();
        }

        [ConsoleCommand("css_savepos", "Saves the player location. Usage: .savepos [name]")]
        public void OnSavePosCommand(CCSPlayerController? player, CommandInfo? command)
        {
            string name = command != null && command.ArgCount >= 2 ? command.ArgByIndex(1) : "";
            HandleSavePosCommand(player, name);
        }

        public void HandleSavePosCommand(CCSPlayerController? player, string name)
        {
            if (!isPractice || player == null || !player.UserId.HasValue || player.PlayerPawn.Value == null)
                return;

            int userId = player.UserId.Value;
            var pawn = player.PlayerPawn.Value;
            Vector position = new(pawn.AbsOrigin?.X, pawn.AbsOrigin?.Y, pawn.AbsOrigin?.Z);
            QAngle angle = new(pawn.EyeAngles?.X, pawn.EyeAngles?.Y, pawn.EyeAngles?.Z);
            var data = new PlayerLocationData(position, angle);

            string slot = SanitizePosName(name);
            if (slot == "")
            {
                // Default single slot (unchanged behavior).
                savedPlayerLocationData[userId] = data;
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.savepos"));
                return;
            }

            if (!namedPlayerPositions.TryGetValue(userId, out var slots))
            {
                slots = new();
                namedPlayerPositions[userId] = slots;
            }
            if (!slots.ContainsKey(slot) && slots.Count >= maxNamedPositions)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.posslotsfull", $"{maxNamedPositions}"));
                return;
            }
            slots[slot] = data;
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.saveposnamed", slot));
        }

        [ConsoleCommand("css_loadpos", "Loads a saved player location. Usage: .loadpos [name]")]
        public void OnLoadPosCommand(CCSPlayerController? player, CommandInfo? command)
        {
            string name = command != null && command.ArgCount >= 2 ? command.ArgByIndex(1) : "";
            HandleLoadPosCommand(player, name);
        }

        public void HandleLoadPosCommand(CCSPlayerController? player, string name)
        {
            if (!isPractice || player == null || !player.UserId.HasValue)
                return;

            if (!CanPracticeTeleport(player))
                return;

            int userId = player.UserId.Value;
            string slot = SanitizePosName(name);

            if (slot == "")
            {
                if (!savedPlayerLocationData.TryGetValue(userId, out var defaultData))
                {
                    PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.notsavedpos"));
                    return;
                }
                defaultData.LoadPosition(player);
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.loadpos"));
                return;
            }

            if (!namedPlayerPositions.TryGetValue(userId, out var slots) || !slots.TryGetValue(slot, out var data))
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.notsavedposnamed", slot));
                return;
            }
            data.LoadPosition(player);
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.loadposnamed", slot));
        }

        [ConsoleCommand("css_listpos", "Lists your named saved positions")]
        public void OnListPosCommand(CCSPlayerController? player, CommandInfo? command)
        {
            HandleListPosCommand(player);
        }

        public void HandleListPosCommand(CCSPlayerController? player)
        {
            if (!isPractice || player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            if (!namedPlayerPositions.TryGetValue(userId, out var slots) || slots.Count == 0)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.posnonenamed"));
                return;
            }
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.poslist", string.Join(", ", slots.Keys.OrderBy(k => k))));
        }

        [ConsoleCommand("css_delpos", "Deletes a named saved position. Usage: .delpos <name>")]
        public void OnDelPosCommand(CCSPlayerController? player, CommandInfo? command)
        {
            string name = command != null && command.ArgCount >= 2 ? command.ArgByIndex(1) : "";
            HandleDelPosCommand(player, name);
        }

        public void HandleDelPosCommand(CCSPlayerController? player, string name)
        {
            if (!isPractice || player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            string slot = SanitizePosName(name);
            if (slot == "")
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".delpos <name>"));
                return;
            }
            if (namedPlayerPositions.TryGetValue(userId, out var slots) && slots.Remove(slot))
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.delposnamed", slot));
            else
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.notsavedposnamed", slot));
        }

        [ConsoleCommand("css_flashtest", "Toggle a readout of your own blind duration when flashed")]
        public void OnFlashTestCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue)
                return;
            int userId = player.UserId.Value;
            if (flashTestList.Remove(userId))
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.flashtestoff"));
            else
            {
                flashTestList.Add(userId);
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.flashteston"));
            }
        }

        [ConsoleCommand("css_throwsmoke", "Throws the last thrown smoke")]
        [ConsoleCommand("css_rethrowsmoke", "Throws the last thrown smoke")]
        public void OnRethrowSmokeCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
                return;
            RethrowSpecificNade(player, "smoke");
        }

        [ConsoleCommand("css_throwflash", "Throws the last thrown flash")]
        [ConsoleCommand("css_rethrowflash", "Throws the last thrown flash")]
        public void OnRethrowFlashCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
                return;
            RethrowSpecificNade(player, "flash");
        }

        [ConsoleCommand("css_throwgrenade", "Throws the last thrown he grenade")]
        [ConsoleCommand("css_rethrowgrenade", "Throws the last thrown he grenade")]
        [ConsoleCommand("css_thrownade", "Throws the last thrown he grenade")]
        [ConsoleCommand("css_rethrownade", "Throws the last thrown he grenade")]
        public void OnRethrowGrenadeCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
                return;
            RethrowSpecificNade(player, "hegrenade");
        }

        [ConsoleCommand("css_throwmolotov", "Throws the last thrown molotov")]
        [ConsoleCommand("css_rethrowmolotov", "Throws the last thrown molotov")]
        public void OnRethrowMolotovCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
                return;
            RethrowSpecificNade(player, "molotov");
        }

        [ConsoleCommand("css_throwdecoy", "Throws the last thrown decoy")]
        [ConsoleCommand("css_rethrowdecoy", "Throws the last thrown decoy")]
        public void OnRethrowDecoyCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (player == null)
                return;
            RethrowSpecificNade(player, "decoy");
        }

        [ConsoleCommand("css_last", "Teleports to the last thrown grenade position")]
        public void OnLastCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue)
                return;

            // No teleporting spectators or dead pawns
            if (!CanPracticeTeleport(player))
                return;

            int userId = player.UserId.Value;
            if (!lastGrenadesData.ContainsKey(userId) || lastGrenadesData[userId].Count <= 0)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.notthrownnade"));
                return;
            }
            lastGrenadesData[userId].Last().LoadPosition(player);
            // Prime the cursor at the newest nade so a following no-arg .back steps older.
            lastGrenadeBackCursor[userId] = lastGrenadesData[userId].Count - 1;
        }

        [ConsoleCommand("css_back", "Teleports to the provided position in grenade thrown history")]
        public void OnBackCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (player == null || !player.UserId.HasValue)
                return;

            // Prevent spectators from teleporting
            if (player.TeamNum == (byte)CsTeam.Spectator)
            {
                return;
            }

            if (command.ArgCount >= 2)
            {
                string commandArg = command.ArgByIndex(1);
                HandleBackCommand(player, commandArg);
            }
            else
            {
                int userId = player!.UserId!.Value;
                int thrownCount = lastGrenadesData.ContainsKey(userId) ? lastGrenadesData[userId].Count : 0;
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.backtonumber", thrownCount));
            }
        }

        [ConsoleCommand("css_throwidx", "Throws grenade of provided position in grenade thrown history")]
        [ConsoleCommand("css_throwindex", "Throws grenade of provided position in grenade thrown history")]
        public void OnThrowIndexCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!isPractice || !IsPlayerValid(player))
            {
                return;
            }

            if (command.ArgCount >= 2)
            {
                HandleThrowIndexCommand(player!, command.ArgString);
            }
            else
            {
                int userId = player!.UserId!.Value;
                int thrownCount = lastGrenadesData.ContainsKey(userId) ? lastGrenadesData[userId].Count : 0;
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.pm.throwindextonumber", thrownCount));
            }
        }

        [ConsoleCommand("css_lastindex", "Returns index of the last thrown grenade")]
        public void OnLastIndexCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;
            if (IsValidPositionForLastGrenade(player!, 1))
            {
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.indexlastgrenade", $"{lastGrenadesData[player!.UserId!.Value].Count}"));
            }
        }

        [ConsoleCommand("css_delay", "Adds a delay to the last thrown grenade. Usage: !delay <delay_in_seconds>")]
        public void OnDelayCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;
            if (command.ArgCount >= 2)
            {
                HandleDelayCommand(player!, command.ArgByIndex(1));
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!delay <delay_in_seconds>"));
            }
        }

        [ConsoleCommand("css_timer", "Starts a timer, use .timer again to stop it.")]
        public void OnTimerCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;
            int userId = player!.UserId!.Value;
            if (playerTimers.ContainsKey(userId))
            {
                playerTimers[userId].KillTimer();
                // Invariant '.' and two decimals: the localizer formats with the player's culture.
                string timerResult = playerTimers[userId].GetTimerResult().ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                player.PrintToCenter(Localizer.ForPlayer(player, "matchzy.prac.timercenter", timerResult));
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.prac.timerstopped", timerResult));
                playerTimers.Remove(userId);
            }
            else
            {
                playerTimers[userId] = new PlayerPracticeTimer(PracticeTimerType.Immediate) { StartTime = DateTime.Now, Timer = AddTimer(0.2f, () => DisplayPracticeTimerCenter(userId), TimerFlags.REPEAT) };
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.prac.timerstarted"));
            }
        }

        [ConsoleCommand("css_sn", "Saves current nade position")]
        [ConsoleCommand("css_savenade", "Saves current nade position")]
        public void OnSaveNadeCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            HandleSaveNadeCommand(player, command.ArgString);
        }

        [ConsoleCommand("css_ln", "Loades the nade with provided filter")]
        [ConsoleCommand("css_loadnade", "Loades the nade with provided filter")]
        public void OnLoadNadeCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            HandleLoadNadeCommand(player, command.ArgString);
        }

        [ConsoleCommand("css_lin", "Lists the nade with provided filter")]
        [ConsoleCommand("css_listnades", "Lists the nade with provided filter")]
        public void OnListNadesCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            HandleListNadesCommand(player, command.ArgString);
        }

        [ConsoleCommand("css_importnade", "Imports the nade with the given code")]
        [ConsoleCommand("css_in", "Imports the nade with the given code")]
        public void OnImportNadeCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            HandleImportNadeCommand(player, command.ArgString);
        }

        [ConsoleCommand("css_deletenade", "Deletes the nade by name")]
        [ConsoleCommand("css_delnade", "Deletes the nade by name")]
        [ConsoleCommand("css_dn", "Deletes the nade by name")]
        [ConsoleCommand("css_delsmoke", "Deletes the nade by name")]
        [ConsoleCommand("css_deletesmoke", "Deletes the nade by name")]
        [ConsoleCommand("css_dellineup", "Deletes the nade by name")]
        [ConsoleCommand("css_deletelineup", "Deletes the nade by name")]
        public void OnDeleteNadeCommand(CCSPlayerController? player, CommandInfo command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            HandleDeleteNadeCommand(player, command.ArgString);
        }

        [ConsoleCommand("css_solid", "Toggles mp_solid_teammates in practice mode")]
        public void OnSolidCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            int solidValue = ConVar.Find("mp_solid_teammates")!.GetPrimitiveValue<int>();
            int newSolidValue = (solidValue == 0 || solidValue == 1) ? 2 : 1;
            ConVar.Find("mp_solid_teammates")!.SetValue(newSolidValue);
            PrintLocalizedToAll("matchzy.prac.solidteammates", newSolidValue);
        }

        [GameEventHandler]
        public HookResult OnPlayerDisconnect(EventPlayerDisconnect @event, GameEventInfo info)
        {
            var player = @event.Userid;
            // Controller-level check: a leaving player can already be Disconnecting or have no
            // pawn, and IsPlayerValid would then skip the per-slot cleanup.
            if (player == null || !player.IsValid)
                return HookResult.Continue;

            if (playerImpacts.ContainsKey(player!.Slot))
            {
                playerImpacts.Remove(player.Slot);
            }

            _pipPreviewEnabled[player.Slot] = practicePreviewDefault.Value;

            try
            {
                ForgetPracticePlayerOnDisconnect(player);
            }
            catch (Exception e)
            {
                Log($"[EventPlayerDisconnect FATAL] practice cleanup: {e.Message}");
            }

            return HookResult.Continue;
        }

        // Per-player practice state is keyed by userid or slot, and both are reused by the next
        // player (or bot) that connects: without this a newcomer inherited the leaver's .regen,
        // .smoketimer, saved-respawn, impacts/.pip and bot armor/gun overrides.
        internal void ForgetPracticePlayerOnDisconnect(CCSPlayerController player)
        {
            _nadeFollows.Remove(player.SteamID);
            _nadeFollowEnabled.Remove(player.SteamID);
            _nadeFollowLast.Remove(player.SteamID);
            // .showrec beams only their owner sees: they stayed alive, and their CheckTransmit
            // listener registered, until practice ended.
            HideRecDisplay(player.SteamID);
            int slot = player.Slot;
            playerImpacts.Remove(slot);
            if (slot >= 0 && slot < _pipPreviewEnabled.Length)
                _pipPreviewEnabled[slot] = practicePreviewDefault.Value;
            smokeTimerEnabled.Remove(slot);
            smokeTimerArmed.Remove(slot);
            smokeTimerStart.Remove(slot);
            if (!player.UserId.HasValue)
                return;
            int uid = player.UserId.Value;
            respawnAtSavedLocation.Remove(uid);
            // The .timer repeater would run on for nobody, and the next player with this userid
            // would get the leaver's throws (.last, .back), saved positions and noflash.
            if (playerTimers.Remove(uid, out var practiceTimer))
                practiceTimer.KillTimer();
            StopPracticeRepeat(uid);
            StopPracticeCountdown(uid);
            lastGrenadesData.Remove(uid);
            lastGrenadeBackCursor.Remove(uid);
            nadeSpecificLastGrenadeData.Remove(uid);
            savedPlayerLocationData.Remove(uid);
            namedPlayerPositions.Remove(uid);
            flashTestList.Remove(uid);
            noFlashList.Remove(uid);
            practiceDamageInfoOverrides.Remove(uid);
            ForgetPracticeSprayPlayer(uid);
            lastSpawnMarkerUseTime.Remove(uid);
            ForgetBotLoadout(uid);
            // The leaver's override can be what kept buddha off (or the regen timer on); re-derive
            // the health mode from the players that remain.
            if (humanRegenOverride.Remove(uid))
                ApplyPracticeHealthMode();
        }

        [GameEventHandler]
        public HookResult OnPlayerConnectFull(EventPlayerConnectFull @event, GameEventInfo info)
        {
            var player = @event.Userid;
            if (!IsPlayerValid(player) || player!.IsBot)
                return HookResult.Continue;

            if (isPractice)
            {
                // Impacts ON by default in practice. sv_showimpacts is replicated per client and the
                // client keeps whatever it last received (0 from the previous mode, e.g. deathmatch),
                // so push the practice value explicitly; .impacts toggles it off per player.
                player.ReplicateConVar("sv_showimpacts", "1");
                // Don't add to dictionary - let first .impacts command handle it

                // Grenade preview camera starts at matchzy_practice_grenade_preview_default (off unless
                // the admin turned it on); .cam / .preview / .pip toggle it per player.
                ResetPipPreviewToDefault(player);

                // Retry impacts after 2 seconds to ensure it sticks
                AddTimer(
                    2.0f,
                    () =>
                    {
                        if (!IsPlayerValid(player) || !player.IsValid)
                            return;

                        player.ReplicateConVar("sv_showimpacts", "1");
                        ReapplyPipPreview(player);
                    }
                );
            }

            return HookResult.Continue;
        }

        private Dictionary<int, bool> playerImpacts = new Dictionary<int, bool>();

        [ConsoleCommand("css_impacts", "Toggles sv_showimpacts in practice mode")]
        public void OnImpactsCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            // Not in the dictionary = never toggled = at the per-player default, which is ON
            // (OnPlayerConnectFull / ResetAllPlayerPracticeSettings replicate sv_showimpacts 1).
            // Keep this in sync with those two sites or the first press toggles the wrong way.
            if (!playerImpacts.ContainsKey(player!.Slot))
            {
                playerImpacts[player.Slot] = true;
            }

            bool currentState = playerImpacts[player.Slot];

            bool enabled = !currentState;
            playerImpacts[player.Slot] = enabled;

            player.ReplicateConVar("sv_showimpacts", enabled ? "1" : "0");

            player.PrintToChat($" {Localizer.ForPlayer(player, "matchzy.prac.showimpacts", Localizer.ForPlayer(player, enabled ? "matchzy.cc.enabled" : "matchzy.cc.disabled"))}");
        }

        private readonly bool[] _pipPreviewEnabled = new bool[64];

        [ConsoleCommand("css_cam", "Toggles nade preview mode for practices")]
        [ConsoleCommand("css_nadecam", "Toggles nade preview mode for practices")]
        [ConsoleCommand("css_traj", "Toggles sv_grenade_trajectory_prac_pipreview in practice mode")]
        [ConsoleCommand("css_pip", "Toggles sv_grenade_trajectory_prac_pipreview in practice mode")]
        [ConsoleCommand("css_preview", "Toggles sv_grenade_trajectory_prac_pipreview in practice mode")]
        public void OnTrajCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            bool enabled = !_pipPreviewEnabled[player!.Slot];
            _pipPreviewEnabled[player.Slot] = enabled;

            player.ReplicateConVar("sv_grenade_trajectory_prac_pipreview", enabled ? "1" : "0");

            player.PrintToChat($" {Localizer.ForPlayer(player, "matchzy.prac.grenadepreviewcam", Localizer.ForPlayer(player, enabled ? "matchzy.cc.enabled" : "matchzy.cc.disabled"))}");
        }

        // The engine convar in prac.cfg is not the default: servers that kept an older prac.cfg
        // still have it on true there, so the default comes from MatchZy's own convar instead.
        private void ResetPipPreviewToDefault(CCSPlayerController player)
        {
            int slot = player.Slot;
            if (slot < 0 || slot >= _pipPreviewEnabled.Length)
                return;
            bool enabled = practicePreviewDefault.Value;
            _pipPreviewEnabled[slot] = enabled;
            player.ReplicateConVar("sv_grenade_trajectory_prac_pipreview", enabled ? "1" : "0");
        }

        // Push the player's own preview state again (the server-wide convar can overwrite it).
        private void ReapplyPipPreview(CCSPlayerController? player)
        {
            if (!isPractice || !IsPlayerValid(player) || player!.IsBot)
                return;
            int slot = player.Slot;
            if (slot < 0 || slot >= _pipPreviewEnabled.Length)
                return;
            player.ReplicateConVar("sv_grenade_trajectory_prac_pipreview", _pipPreviewEnabled[slot] ? "1" : "0");
        }

        [ConsoleCommand("css_bestspawn", "Teleports you to your team's closest spawn from your current position")]
        public void OnBestSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToBestSpawn(player!, player!.TeamNum);
        }

        [ConsoleCommand("css_worstspawn", "Teleports you to your team's furthest spawn from your current position")]
        public void OnWorstSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToWorstSpawn(player!, player!.TeamNum);
        }

        [ConsoleCommand("css_bestctspawn", "Teleports you to CT team's closest spawn from your current position")]
        public void OnBestCTSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToBestSpawn(player!, (byte)CsTeam.CounterTerrorist);
        }

        [ConsoleCommand("css_worstctspawn", "Teleports you to CT team's furthest spawn from your current position")]
        public void OnWorstCTSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToWorstSpawn(player!, (byte)CsTeam.CounterTerrorist);
        }

        [ConsoleCommand("css_besttspawn", "Teleports you to T team's closest spawn from your current position")]
        public void OnBestTSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToBestSpawn(player!, (byte)CsTeam.Terrorist);
        }

        [ConsoleCommand("css_worsttspawn", "Teleports you to T team's furthest spawn from your current position")]
        public void OnWorstTSpawnCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;

            if (player!.TeamNum == (byte)CsTeam.Spectator)
                return;

            TeleportPlayerToWorstSpawn(player!, (byte)CsTeam.Terrorist);
        }

        [ConsoleCommand("css_showspawns", "Highlights all the competitive spawns")]
        public void OnShowSpawnsCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;
            // Next frame: creating ~100 entities is too much work for the client's command
            // processing (the engine drops a client whose commands take too long).
            Server.NextFrame(() =>
            {
                if (!isPractice || !IsPlayerValid(player))
                    return;
                ShowAllSpawnMarkers();
            });
        }

        // Draws the numbered box at every competitive spawn and arms the USE teleport. Also used at
        // practice start when matchzy_spawn_markers_enabled_default is on.
        // keepNadeMarkers: the redraw after a round restart. RemoveSpawnBeams also takes the
        // .shownades markers down, which that redraw has to leave alone.
        public void ShowAllSpawnMarkers(bool keepNadeMarkers = false)
        {
            if (keepNadeMarkers)
                ClearSpawnMarkerEntities();
            else
                RemoveSpawnBeams();   // clears the flag + list too
            if (spawnsData.Values.Any(list => list.Count == 0))
                GetSpawns();
            // Numbered like .spawn / .ctspawn / .tspawn: 1-based index into the team's list.
            var ctSpawns = spawnsData[(byte)CsTeam.CounterTerrorist];
            for (int i = 0; i < ctSpawns.Count; i++)
            {
                ShowSpawnMarker(ctSpawns[i], Color.DodgerBlue, i + 1, "CT");
                activeSpawnMarkers.Add(ctSpawns[i]);
            }
            var tSpawns = spawnsData[(byte)CsTeam.Terrorist];
            for (int i = 0; i < tSpawns.Count; i++)
            {
                ShowSpawnMarker(tSpawns[i], Color.Orange, i + 1, "T");
                activeSpawnMarkers.Add(tSpawns[i]);
            }
            // Arm the +use teleport now that markers are drawn.
            spawnMarkersActive = activeSpawnMarkers.Count > 0;
            if (spawnMarkersActive)
                StartSpawnMarkerHover();
        }

        // +use onto a drawn spawn marker teleports to that spawn (issue MatchZy-Enhanced#9).
        // Registered as an OnPlayerButtonsChanged listener so it fires once on the rising edge
        // of the Use button - no per-tick polling. Gated on spawnMarkersActive so it's a no-op
        // whenever markers are hidden or we're not in practice.
        private void OnSpawnMarkerButtonHandler(CCSPlayerController player, PlayerButtons pressed, PlayerButtons released)
        {
            if (!spawnMarkersActive || !isPractice)
                return;
            if (IsFinderDrawing(player))
                return;
            if ((pressed & PlayerButtons.Use) == 0)
                return;
            if (!IsPlayerValid(player) || player.IsBot || !player.UserId.HasValue)
                return;

            int uid = player.UserId.Value;
            float now = Server.CurrentTime;
            if (lastSpawnMarkerUseTime.TryGetValue(uid, out float last) && now - last < spawnMarkerUseCooldown)
                return;

            int bestIndex = TargetSpawnMarkerIndex(player);
            if (bestIndex < 0)
                return;

            lastSpawnMarkerUseTime[uid] = now;
            Position target = activeSpawnMarkers[bestIndex];
            // Defer off the input callback and re-validate (rules #4 / #7): teleport upright so a
            // steep spawn angle doesn't tilt the model.
            Server.NextFrame(() =>
            {
                if (!IsPlayerValid(player))
                    return;
                TeleportUpright(player, SpawnStandPosition(target.PlayerPosition), target.PlayerAngle);
                ArmSmokeSpawnTimer(player);
            });
        }

        // The marker USE would teleport to, or -1: the one the player aims at, else the box they
        // stand in. Shared by the USE handler and the hover highlight so the highlighted marker is
        // always the one E picks.
        // Reused by TargetSpawnMarkerIndex (game thread only; the hover timer calls it per player at 10 Hz).
        readonly List<(System.Numerics.Vector3 Spawn, float FloorZ)> spawnMarkerPickBuffer = new();
        // Server tick the buffer was filled in: every player's pick in the same tick reads the
        // same marker positions (two native reads per marker), so it is filled once per tick.
        private int _spawnPickBufferTick = -1;
        private readonly HashSet<int> _spawnHoverScratch = new();
        private readonly List<(float X, float Y, float Z)> _spawnHoverEyes = new();

        private int TargetSpawnMarkerIndex(CCSPlayerController player)
        {
            if (player.TeamNum != (byte)CsTeam.CounterTerrorist && player.TeamNum != (byte)CsTeam.Terrorist)
                return -1;
            var pawn = player.PlayerPawn.Value;
            if (pawn == null || pawn.AbsOrigin == null)
                return -1;

            // Eye position (ViewOffset: lower while crouched) + forward unit vector from the view angles.
            Vector origin = pawn.AbsOrigin;
            var eye = new System.Numerics.Vector3(origin.X, origin.Y, origin.Z + pawn.ViewOffset.Z);
            QAngle ang = pawn.EyeAngles;
            var forward = SpawnPickLogic.Forward(ang.X, ang.Y);

            var markers = spawnMarkerPickBuffer;
            int pickTick = Server.TickCount;
            if (pickTick != _spawnPickBufferTick || markers.Count != activeSpawnMarkers.Count)
            {
                _spawnPickBufferTick = pickTick;
                markers.Clear();
                for (int i = 0; i < activeSpawnMarkers.Count; i++)
                {
                    Vector sp = activeSpawnMarkers[i].PlayerPosition;
                    float floorZ = i < spawnMarkerVisuals.Count ? spawnMarkerVisuals[i].FloorZ : sp.Z;
                    markers.Add((new System.Numerics.Vector3(sp.X, sp.Y, sp.Z), floorZ));
                }
            }
            int picked = SpawnPickLogic.PickMarker(new System.Numerics.Vector3(origin.X, origin.Y, origin.Z), eye, forward, markers);
            // The pick is by angle only, so a spawn behind a wall was "aimed at" too: its name
            // came up while looking at the wall, and E went through it. Needs a clear line to
            // the box. Without the trace API (stock CounterStrikeSharp) the pick stays as it was.
            if (picked >= 0 && picked < markers.Count && HasCssTraceApi
                && !SpawnMarkerInSight(new Vector(eye.X, eye.Y, eye.Z), markers[picked].Spawn, markers[picked].FloorZ, pawn))
                return -1;
            return picked;
        }

        // Clear line from the eye to the spawn box at three heights (one is enough: a box half
        // behind a crate still counts). A hit right at the box is the box's own floor or a prop on it.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool SpawnMarkerInSight(Vector eye, System.Numerics.Vector3 spawn, float floorZ, CCSPlayerPawn ignore)
        {
#if HAS_CSS_TRACE
            var opts = new TraceOptions { InteractsWith = Contents.Solid };
            for (int i = 0; i < SpawnMarkerSightHeights.Length; i++)
            {
                var target = new Vector(spawn.X, spawn.Y, floorZ + SpawnMarkerSightHeights[i]);
                var tr = Trace.TraceEndShape(eye, target, ignore, opts);
                if (!tr.DidHit())
                    return true;
                var hp = tr.HitPoint;
                float hx = hp.X - target.X, hy = hp.Y - target.Y, hz = hp.Z - target.Z;
                if (hx * hx + hy * hy + hz * hz <= 24f * 24f)
                    return true;
            }
            return false;
#else
            return true;
#endif
        }

        private static readonly float[] SpawnMarkerSightHeights = { 36f, 64f, 8f };

        [ConsoleCommand("css_spawns", "Toggles the competitive spawn markers")]
        public void OnToggleSpawnsCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (spawnMarkersActive)
                OnHideSpawnsCommand(player, command);
            else
                OnShowSpawnsCommand(player, command);
        }

        [ConsoleCommand("css_hidespawns", "Hides the highlighted spawns")]
        public void OnHideSpawnsCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player))
                return;
            if (!IsPlayerValid(player))
                return;
            RemoveSpawnBeams();   // also disarms the +use interaction
        }

        private void ResetAllPlayerPracticeSettings(bool enteringPractice)
        {
            if (!enteringPractice)
            {
                // Every mode transition out of practice runs through here: stop the .timer repeaters
                // and take down the .showbotpos markers (RemoveSpawnBeams only owns spawn markers).
                ClearPracticeTimers();
                ClearBotPosViz();
            }

            var players = Utilities.GetPlayers().Where(p => IsPlayerValid(p) && !p.IsBot);

            foreach (var player in players)
            {
                if (enteringPractice)
                {
                    // Entering practice mode - set practice defaults (impacts on; see OnPlayerConnectFull)
                    player.ReplicateConVar("sv_showimpacts", "1");
                    if (playerImpacts.ContainsKey(player.Slot))
                        playerImpacts.Remove(player.Slot);

                    // Preview camera starts at matchzy_practice_grenade_preview_default; the player
                    // toggles it with .cam / .preview / .pip.
                    ResetPipPreviewToDefault(player);
                    // prac.cfg runs a frame later, and a server that kept an older prac.cfg still
                    // sets the convar to true there: the engine then replicates true to everyone
                    // after the per-player value above. Send each player's own state once more.
                    var late = player;
                    AddTimer(1.0f, () => ReapplyPipPreview(late), TimerFlags.STOP_ON_MAPCHANGE);
                }
                else
                {
                    // Exiting practice mode - turn everything OFF
                    player.ReplicateConVar("sv_showimpacts", "0");
                    player.ReplicateConVar("sv_grenade_trajectory_prac_pipreview", "0");
                    if (playerImpacts.ContainsKey(player.Slot))
                        playerImpacts.Remove(player.Slot);
                    _pipPreviewEnabled[player.Slot] = false;
                }
            }
        }

        // Valid competitive teammate colors (see GetPlayerTeammateColor). Anything else
        // falls back to red, so we clamp input to this range.
        private static readonly string[] CompColorNames = { "blue", "green", "yellow", "orange", "purple" };

        [ConsoleCommand("css_color", "Set your competitive teammate color (0-4)")]
        public void OnColorCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!IsPlayerValid(player) || command == null)
                return;

            // Guard: a valid int in 0..4. int.Parse threw on non-numeric input before,
            // and out-of-range values networked as the red fallback.
            if (command.ArgCount < 2
                || !int.TryParse(command.ArgByIndex(1), out int color)
                || color < 0 || color >= CompColorNames.Length)
            {
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.cc.usage", $"css_color <0-{CompColorNames.Length - 1}>  ({string.Join(", ", CompColorNames.Select((c, i) => $"{i}={c}"))})"));
                return;
            }

            int previous = player!.CompTeammateColor;
            if (color == previous)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.prac.coloralready", color, CompColorNames[color]));
                return;
            }

            player.CompTeammateColor = color;
            // Mark networked-dirty so the change actually propagates to clients.
            Utilities.SetStateChanged(player, "CCSPlayerController", "m_iCompTeammateColor");
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.prac.colorset", color, CompColorNames[color]));
        }

        public void TeleportPlayerToBestSpawn(CCSPlayerController player, byte teamNum)
        {
            // Spawn lists can be empty (not collected yet on this map): collect like css_spawn does,
            // and no-op if there are still none rather than indexing [-1].
            if (!spawnsData.TryGetValue(teamNum, out List<Position>? teamSpawns) || teamSpawns.Count == 0)
            {
                GetSpawns();
                if (!spawnsData.TryGetValue(teamNum, out teamSpawns) || teamSpawns.Count == 0)
                    return;
            }
            var playerPawn = player?.PlayerPawn?.Value;
            var playerPosition = playerPawn?.CBodyComponent?.SceneNode?.AbsOrigin;
            if (playerPawn == null || playerPosition == null)
                return;
            int closestIndex = -1;
            double minDistance = double.MaxValue;
            for (int index = 0; index < teamSpawns.Count; index++)
            {
                Vector spawnPosition = teamSpawns[index].PlayerPosition;
                Vector diff = playerPosition - spawnPosition;
                float distance = diff.Length();
                if (distance < minDistance)
                {
                    minDistance = distance;
                    closestIndex = index;
                }
            }

            if (closestIndex < 0)
                return;
            TeleportUpright(player, SpawnStandPosition(teamSpawns[closestIndex].PlayerPosition), teamSpawns[closestIndex].PlayerAngle);
        }

        public void TeleportPlayerToWorstSpawn(CCSPlayerController player, byte teamNum)
        {
            // Spawn lists can be empty (not collected yet on this map): collect like css_spawn does,
            // and no-op if there are still none rather than indexing [-1].
            if (!spawnsData.TryGetValue(teamNum, out List<Position>? teamSpawns) || teamSpawns.Count == 0)
            {
                GetSpawns();
                if (!spawnsData.TryGetValue(teamNum, out teamSpawns) || teamSpawns.Count == 0)
                    return;
            }
            var playerPawn = player?.PlayerPawn?.Value;
            var playerPosition = playerPawn?.CBodyComponent?.SceneNode?.AbsOrigin;
            if (playerPawn == null || playerPosition == null)
                return;
            int farthestIndex = -1;
            double maxDistance = double.MinValue;
            for (int index = 0; index < teamSpawns.Count; index++)
            {
                Vector spawnPosition = teamSpawns[index].PlayerPosition;
                Vector diff = playerPosition - spawnPosition;
                float distance = diff.Length();
                if (distance > maxDistance)
                {
                    maxDistance = distance;
                    farthestIndex = index;
                }
            }

            if (farthestIndex < 0)
                return;
            TeleportUpright(player, SpawnStandPosition(teamSpawns[farthestIndex].PlayerPosition), teamSpawns[farthestIndex].PlayerAngle);
        }
    }
}
