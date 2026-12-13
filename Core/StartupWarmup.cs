using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace MatchZy
{
    public partial class MatchZy
    {
        // Methods the first LIVE round_start runs for the first time in the process. Warmup and
        // knife rounds take the !matchStarted / !isMatchLive early-outs, so the backup, stats and
        // damage-info paths are cold until the first live round, and that round pays their tier-0
        // JIT on the game thread. Anything here that references an optional runtime dependency
        // (CS2MenuManager menu types, fork-only CounterStrikeSharp types) must stay out of this list:
        // JIT-compiling such a method loads the assembly, which is exactly what the lazy menu
        // resolution in AdminMenu.cs is built to avoid.
        private static readonly string[] RoundStartWarmMethods =
        {
            nameof(HandlePostRoundStartEvent),
            nameof(HandlePlayoutConfig),
            nameof(GetConvarValueFromCFGFile),
            nameof(ReadCfgFileCached),
            nameof(FormatCvarValue),
            nameof(GetTeamsScore),
            nameof(GetRoundNumer),
            nameof(GetGameRules),
            nameof(HandleCoaches),
            nameof(GetAllCoaches),
            nameof(CreateMatchZyRoundDataBackup),
            nameof(CaptureScoreboardSnapshot),
            nameof(GetMatchConfig),
            nameof(GetTeamConfig),
            nameof(InitPlayerDamageInfo),
            nameof(UpdateHostname),
            nameof(SetTeamNames),
            nameof(RefreshTeamEntities),
            nameof(OnAdvancedStatsRoundStart),
            nameof(UpdateAliveCounts),
            // AutoStart fires ~1s after load / map start and runs the warmup entry path on the
            // game thread in the same frame as the cfg's mp_restartgame. A hot reload loads a
            // fresh in-memory assembly, so all of these are cold again on every reload.
            nameof(AutoStart),
            nameof(StartWarmup),
            nameof(StartSleepMode),
            nameof(ExecWarmupCfg),
            nameof(ExecWarmupModeCfg),
            nameof(WarmupInstantRespawnCommands),
            nameof(KickAllBotsProtectCSTV),
            nameof(ApplyBotTeam),
            nameof(MarkReadyPhaseStarted),
            nameof(SendReadyStatusHintMessage),
            nameof(ClearRoundHistory),
            // The rest of the first live round. Its round_start also starts the demo and takes
            // the stats snapshot for the backup; the first hit, kill and round_end ran cold in
            // the middle of play (round_end builds every player's stats and the damage report in
            // one frame).
            nameof(EventRoundStartHandler),
            nameof(RespawnDeadMatchPlayersInFreeze),
            nameof(CaptureAdvancedStatsSnapshot),
            nameof(AddSideScoresToBackup),
            nameof(EngineRoundBackupCandidates),
            nameof(ResetLiveRoundKillCounters),
            nameof(ClearLiveRoundPlayStart),
            nameof(TryStartPendingDemo),
            nameof(StartDemoRecording),
            nameof(IsCstvClientPresent),
            nameof(EngineDemoDirs),
            nameof(ToAsciiFileName),
            nameof(UpdatePlayerDamageInfo),
            nameof(OnAdvancedStatsPlayerHurt),
            nameof(OnAdvancedStatsPlayerDeath),
            nameof(CheckClutchSituation),
            nameof(IsGoingLiveRestartPending),
            nameof(EventPlayerDeathPreHandler),
            nameof(CountAlivePlayers),
            nameof(HandlePostRoundEndEvent),
            nameof(GetPlayerStatsDict),
            nameof(ShowDamageInfo),
            nameof(OnAdvancedStatsRoundEnd),
            nameof(CountSideScore),
            nameof(BuildStatsTeam),
            nameof(SendRoundStatsEvent),
            nameof(PublishPostRoundPhaseEvents),
            nameof(IsTeamSwapRequired),
            nameof(IsOvertimeStartingNext),
            nameof(PublishEvent),
            nameof(EnqueueEvent),
            nameof(HandleMatchEnd),
        };

        private const BindingFlags AllDeclaredMethods = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

        // JIT-compiles (without running) every method of this plugin class that matches. Returns
        // how many were prepared.
        private int PrepareMatchingMethods(Func<MethodInfo, bool> match)
        {
            int prepared = 0;
            foreach (MethodInfo method in typeof(MatchZy).GetMethods(AllDeclaredMethods))
            {
                if (method.ContainsGenericParameters || !match(method))
                    continue;
                if (PrepareMethodLogged(method))
                    prepared++;
            }
            return prepared;
        }

        private bool PrepareMethodLogged(MethodInfo method)
        {
            try
            {
                RuntimeHelpers.PrepareMethod(method.MethodHandle);
                return true;
            }
            catch (Exception e)
            {
                Log($"[Warmup] Could not prepare {method.Name}: {e.GetType().Name}: {e.Message}");
                return false;
            }
        }

        // matchzy_* / get5_* console-command handlers, the ones config.cfg calls.
        private int PrepareConfigCommandHandlers()
        {
            return PrepareMatchingMethods(method =>
                method.GetCustomAttributes<CounterStrikeSharp.API.Core.Attributes.Registration.ConsoleCommandAttribute>()
                    .Any(attr => attr.Command.StartsWith("matchzy_", StringComparison.Ordinal) || attr.Command.StartsWith("get5_", StringComparison.Ordinal)));
        }

        /// <summary>
        /// Pays the one-off costs of the live round_start path on a thread-pool thread at Load
        /// instead of on the game thread during the first live round of a match.
        ///
        /// The slow-frame profiler showed exactly one ~90 ms "MatchZy round_start" frame per
        /// match, not one per round. That is the first-use cost of the code the first live round
        /// touches: Newtonsoft builds and caches its contract for MatchConfig and Team on the
        /// first SerializeObject, System.Text.Json builds its metadata for the scoreboard and
        /// round-data types on the first Serialize, and the JIT compiles every method on the path
        /// on first call. All three caches are process-wide and thread-safe, so doing the same
        /// calls with throwaway data here means the real round finds them warm. Touches nothing
        /// in the engine, so it is safe off the game thread.
        /// </summary>
        /// <param name="configHandlersReady">Runs on the background thread as soon as the config.cfg
        /// handlers are compiled (also when that step failed), so Load can queue the exec then.</param>
        private void WarmRoundStartPaths(Action configHandlersReady)
        {
            _ = Task.Run(() =>
            {
                try
                {
                    // First, because Load() queues config.cfg right after this starts and the exec runs
                    // on the next frame: JIT the matchzy_* / get5_* console-command handlers it calls.
                    // The first exec ran ~60 cold handlers back to back on the game thread, which showed
                    // up as one ~100 ms "Input Handling" frame at server start. JIT is thread-safe; a
                    // handler the game thread reaches while it is still being compiled here just waits
                    // for that compile instead of doing it twice. Only these prefixes: menu commands
                    // must stay cold (CS2MenuManager is an optional, lazily resolved dependency).
                    try
                    {
                        PrepareConfigCommandHandlers();
                    }
                    finally
                    {
                        configHandlersReady();
                    }

                    // Newtonsoft: contract cache for the two types the round backup serializes.
                    Newtonsoft.Json.JsonConvert.SerializeObject(new MatchConfig());
                    Newtonsoft.Json.JsonConvert.SerializeObject(new Team { teamName = "warmup" });

                    // System.Text.Json: metadata is cached per options instance, so use the same
                    // instances the real path uses (default options for the scoreboard, the shared
                    // BackupJsonOptions for the round-data dictionary).
                    JsonSerializer.Serialize(new List<ScoreboardSnapshot> { new ScoreboardSnapshot() });
                    JsonSerializer.Serialize(new Dictionary<string, string> { { "warmup", "" } }, BackupJsonOptions);
                    JsonSerializer.Deserialize<Dictionary<string, string>>("{\"warmup\":\"\"}");
                    // The stats snapshot every live round_start puts in the backup.
                    JsonSerializer.Serialize(new AdvancedStatsSnapshot
                    {
                        Players = new Dictionary<ulong, AdvancedPlayerStats> { { 0UL, new AdvancedPlayerStats() } },
                    });
                    // Regex construction and its first match, used for the demo file name.
                    ToAsciiFileName("warm up");

                    // Prepare managed rethrow entry points without invoking them. Native
                    // signature resolution and entity creation must remain on the game thread.
                    // Throw is a thin timing wrapper; the real body is the private ThrowInternal.
                    var throwMethod = typeof(GrenadeThrownData).GetMethod(nameof(GrenadeThrownData.Throw));
                    var throwInternalMethod = typeof(GrenadeThrownData).GetMethod("ThrowInternal", BindingFlags.NonPublic | BindingFlags.Instance);
                    var createMethod = typeof(CounterStrikeSharp.API.Utilities).GetMethods()
                        .Single(m => m.Name == "CreateEntityByName" && m.IsGenericMethodDefinition)
                        .MakeGenericMethod(typeof(CounterStrikeSharp.API.Core.CFlashbangProjectile));
                    var spawnMethod = typeof(CounterStrikeSharp.API.Core.CBaseEntity)
                        .GetMethod("DispatchSpawn", Type.EmptyTypes);
                    foreach (var method in new[] { throwMethod, throwInternalMethod, createMethod, spawnMethod })
                    {
                        if (method != null)
                            PrepareMethodLogged(method);
                    }

                    // JIT the round_start methods themselves. PrepareMethod compiles without
                    // running anything.
                    PrepareMatchingMethods(method => Array.IndexOf(RoundStartWarmMethods, method.Name) >= 0);
                }
                catch (Exception e)
                {
                    Log($"[Warmup] round_start warm-up failed: {e.GetType().Name}: {e.Message}");
                }
            });
        }
    }
}
