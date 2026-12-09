using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Utils;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace MatchZy
{
    public partial class MatchZy
    {
        public MatchConfig matchConfig = new();
        public bool isMatchSetup = false;
        public bool matchModeOnly = false;
        public bool resetCvarsOnSeriesEnd = true;
        public string loadedConfigFile = "";
        public bool isG5ApiMatch = false;

        public Team matchzyTeam1 = new() { teamName = "COUNTER-TERRORISTS" };

        public Team matchzyTeam2 = new() { teamName = "TERRORISTS" };

        public Dictionary<Team, string> teamSides = new();
        public Dictionary<string, Team> reverseTeamSides = new();
        public List<string> mapRotationList = new();

        [ConsoleCommand("css_team1", "Sets team name for team CT")]
        [ConsoleCommand("css_ctname", "Sets team name for team CT")]
        public void OnTeam1Command(CCSPlayerController? player, CommandInfo command)
        {
            HandleTeamNameChangeCommand(player, command.ArgString, 1);
        }

        [ConsoleCommand("css_team2", "Sets team name for Terrorist")]
        [ConsoleCommand("css_tname", "Sets team name for Terrorist")]
        public void OnTeam2Command(CCSPlayerController? player, CommandInfo command)
        {
            HandleTeamNameChangeCommand(player, command.ArgString, 2);
        }

        [ConsoleCommand("matchzy_loadmatch", "Loads a match from the given JSON file path (relative to the csgo/ directory)")]
        public void LoadMatch(CCSPlayerController? player, CommandInfo command)
        {
            try
            {
                if (player != null)
                    return;
                // Also while a load waits for its changelevel (pendingMatchLoadJson): a second load
                // then replaced the pending config.
                if (IsMatchLoadedOrPending())
                {
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.matchisalreadysetup", liveMatchId));
                    Log($"[LoadMatch] A match is already setup with id: {liveMatchId}, cannot load a new match!");
                    return;
                }

                string fileName = command.ArgString;
                string filePath = Path.Join(Server.GameDirectory + "/csgo", fileName);
                if (!File.Exists(filePath))
                {
                    // command.ReplyToCommand($"[LoadMatch] Provided file does not exist! Usage: matchzy_loadmatch <filename>");
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.filedoesntexist"));
                    Log($"[LoadMatch] Provided file does not exist! Usage: matchzy_loadmatch <filename>");
                    return;
                }

                string jsonData = File.ReadAllText(filePath);
                bool success = LoadMatchFromJSON(jsonData);
                // (LoadMatchFromJSON reports exceptions as a failed load, so this resets too.)
                if (!success)
                {
                    // command.ReplyToCommand("Match load failed! Resetting current match");
                    ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.matchloadfailed"));
                    // ResetMatch clears isPractice but not the practice cvars.
                    if (isPractice || isDryRun)
                        EndPracticeMode();
                    ResetMatch();
                }

                loadedConfigFile = fileName;
            }
            catch (Exception e)
            {
                Log($"[LoadMatch - FATAL] An error occured: {e.Message}");
                return;
            }
        }

        [ConsoleCommand("get5_loadmatch_url", "Loads a match from the given URL")]
        [ConsoleCommand("matchzy_loadmatch_url", "Loads a match from the given URL")]
        public void LoadMatchFromURL(CCSPlayerController? player, CommandInfo command)
        {
            if (player != null)
                return;
            if (IsMatchLoadedOrPending())
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.get5matchisalreadysetup", liveMatchId));
                Log($"[LoadMatchDataCommand] A match is already setup with id: {liveMatchId}, cannot load a new match!");
                return;
            }

            string url = command.ArgByIndex(1);

            string headerName = command.ArgCount > 3 ? command.ArgByIndex(2) : "";
            string headerValue = command.ArgCount > 3 ? command.ArgByIndex(3) : "";

            // The header value is usually an auth token: never write it to the log.
            Log($"[LoadMatchDataCommand] Match setup request received with URL: {RedactUrl(url)} headerName: {headerName}{(headerValue != "" ? " (header value set)" : "")}");

            if (!IsValidUrl(url))
            {
                // command.ReplyToCommand($"[LoadMatchDataCommand] Invalid URL: {url}. Please provide a valid URL to load the match!");
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.invalidurl", RedactUrl(url)));
                Log($"[LoadMatchDataCommand] Invalid URL: {RedactUrl(url)}. Please provide a valid URL to load the match!");
                RecordMatchLoad(false, "Invalid URL.");
                return;
            }

            try
            {
                Log($"[LoadMatchFromURL] Fetching match config from URL...");

                // Fetch async to avoid blocking game thread
                Task.Run(async () =>
                {
                    // One slow or failed fetch (cold CDN edge, DNS/TLS hiccup, a 502 from the panel)
                    // used to drop the whole match setup: the panel's RCON command had already
                    // returned, so nothing tried again. Retry timeouts, network errors and
                    // 5xx/408/429 a few times; each attempt gets its own time limit so the retries
                    // still finish well within the shared client's timeout.
                    const int maxAttempts = 3;
                    for (int attempt = 1; attempt <= maxAttempts; attempt++)
                    {
                        try
                        {
                            using var request = new HttpRequestMessage(HttpMethod.Get, url);
                            if (headerName != "")
                            {
                                request.Headers.TryAddWithoutValidation(headerName, headerValue);
                            }

                            using var attemptTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                            using var response = await _sharedHttpClient.SendAsync(request, attemptTimeout.Token);

                            if (response.IsSuccessStatusCode)
                            {
                                string jsonData = await response.Content.ReadAsStringAsync(attemptTimeout.Token);
                                // Not the body itself: its cvars block can carry tokens (remote log header values).
                                Log($"[LoadMatchFromURL] Received match config ({jsonData.Length} characters).");

                                // LoadMatchFromJSON uses native APIs - must run on game thread
                                Server.NextFrame(() =>
                                {
                                    // The issuer may have left during the fetch; reply to the console then.
                                    if (player != null && !player.IsValid)
                                        player = null;
                                    // The fetch can take a while (retries): another load may have set up
                                    // a match meanwhile. Loading over it reset that match.
                                    if (IsMatchLoadedOrPending())
                                    {
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.get5matchisalreadysetup", liveMatchId));
                                        Log($"[LoadMatchFromURL] A match was set up while the config was downloading; not loading this one.");
                                        return;
                                    }
                                    bool success = LoadMatchFromJSON(jsonData);
                                    if (!success)
                                    {
                                        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.matchloadfailed"));
                                        // ResetMatch clears isPractice but not the practice cvars.
                                        if (isPractice || isDryRun)
                                            EndPracticeMode();
                                        ResetMatch();
                                        return;
                                    }

                                    loadedConfigFile = url;
                                    isG5ApiMatch = true;
                                    Log($"[LoadMatchFromURL] G5API match detected and marked");
                                });
                                return;
                            }

                            var statusCode = response.StatusCode;
                            int code = (int)statusCode;
                            bool transient = code >= 500 || code == 408 || code == 429;
                            if (transient && attempt < maxAttempts)
                            {
                                Log($"[LoadMatchFromURL] Attempt {attempt}/{maxAttempts} got HTTP {code}; retrying in {attempt * 2}s.");
                                await Task.Delay(TimeSpan.FromSeconds(attempt * 2));
                                continue;
                            }

                            Server.NextFrame(() =>
                            {
                                if (player != null && !player.IsValid)
                                    player = null;
                                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.httprequestfailed", statusCode));
                            });
                            Log($"[LoadMatchFromURL] HTTP request failed with status code: {statusCode}");
                            RecordMatchLoad(false, $"The match config URL answered HTTP {code} ({statusCode}).");
                            return;
                        }
                        catch (Exception ex) when (attempt < maxAttempts && (ex is HttpRequestException || ex is TaskCanceledException))
                        {
                            Log($"[LoadMatchFromURL] Attempt {attempt}/{maxAttempts} failed: {ex.Message}; retrying in {attempt * 2}s.");
                            await Task.Delay(TimeSpan.FromSeconds(attempt * 2));
                        }
                        catch (Exception ex)
                        {
                            Log($"[LoadMatchFromURL - FATAL] Async fetch error after {attempt} attempt(s): {ex.Message}");
                            RecordMatchLoad(false, $"The match config could not be downloaded: {ex.Message}");
                            return;
                        }
                    }
                });
            }
            catch (Exception e)
            {
                Log($"[LoadMatchFromURL - FATAL] An error occured: {e.Message}");
                return;
            }
        }

        // Rules live in MatchConfigLogic (Logic/, unit tested).
        private static string ValidateMatchJsonStructure(JObject jsonData) => MatchConfigLogic.ValidateMatchJson(jsonData);

        public bool LoadMatchFromJSON(string jsonData, bool skipMapChange = false)
        {
            // Any exception (invalid JSON, e.g. an HTML error page served with status 200, or an
            // unexpected value) used to escape to the caller half-applied and without a reset.
            // Report it as a failed load instead; every caller then resets the match.
            // The last log line of a refused load is its reason (every refusal logs one): kept for
            // get5_status "last_match_load", so a panel learns why its config was not loaded.
            matchLoadLogTail = null;
            matchLoadLogCapture = true;
            try
            {
                bool loaded = LoadMatchFromJSONCore(jsonData, skipMapChange);
                matchLoadLogCapture = false;
                if (loaded)
                    SaveActiveMatch(jsonData);
                RecordMatchLoad(loaded, loaded ? "" : matchLoadLogTail ?? "The match config was refused.");
                return loaded;
            }
            catch (Exception e)
            {
                matchLoadLogCapture = false;
                Log($"[LoadMatchFromJSON] The match config could not be loaded: {e.Message}");
                RecordMatchLoad(false, $"The match config could not be loaded: {e.Message}");
                return false;
            }
            finally
            {
                matchLoadLogCapture = false;
            }
        }

        private bool matchLoadLogCapture;
        private string? matchLoadLogTail;

        // Outcome of the latest match load (matchzy_loadmatch, matchzy_loadmatch_url, recovery).
        // Immutable and swapped whole: the URL fetch records its failures from a thread-pool task.
        private sealed record MatchLoadResult(bool Ok, string Error, DateTime At);
        private volatile MatchLoadResult? lastMatchLoad;

        private void RecordMatchLoad(bool ok, string error)
        {
            // Log lines carry a "[Source] " prefix; a panel only needs the text.
            error = System.Text.RegularExpressions.Regex.Replace(error, @"^\[[^\]]*\]\s*", "");
            lastMatchLoad = new MatchLoadResult(ok, error, DateTime.UtcNow);
        }

        private bool LoadMatchFromJSONCore(string jsonData, bool skipMapChange)
        {
            JObject jsonDataObject = JObject.Parse(jsonData);
            // The match config decides the mode from here on, not an earlier .1v1 pug choice.
            pugOneVsOneMode = false;

            string validationError = ValidateMatchJsonStructure(jsonDataObject);

            if (validationError != "")
            {
                Log($"[LoadMatchDataCommand] {validationError}");
                return false;
            }

            // Loading a match ends practice mode and a dry run, like .exitprac but keeping this
            // match. Before the changelevel, the match's cvars and warmup.cfg below, so those run
            // after the unprac commands and win.
            if (isPractice || isDryRun)
            {
                Log("[LoadMatchFromJSON] Ending practice mode / dry run to load the match.");
                EndPracticeMode();
                ScheduleRoundHistoryWipe();
            }

            // A new match: the previous series' end state must not block this one.
            // As in Get5: nobody is ready in a newly loaded match (a .ready typed before the load, or a
            // .forceready, carried over when the map did not change), and the game is not left paused.
            foreach (var key in playerReadyStatus.Keys.ToList())
                playerReadyStatus[key] = false;
            foreach (var team in teamReadyOverride.Keys.ToList())
                teamReadyOverride[team] = false;
            shortStartedSides.Clear();
            _readyStatusDirty = true;
            if (isPaused)
                UnpauseMatch();
            else if (GetGameRules()?.GamePaused == true)
                Server.ExecuteCommand("mp_unpause_match;"); // paused outside MatchZy (console)
            matchLoadGeneration++;
            seriesEnded = false;
            currentMapFinished = false;

            // A fresh load must not inherit a matchid from before it. A pug started with .start
            // (no match config, so isMatchSetup stays false and the load is allowed) has its own
            // database row in liveMatchId; without a "matchid" in the JSON, the eager allocation
            // below saw that id as preassigned, skipped creating a row and the loaded match's
            // stats, events and demo name went to the pug's match. The changelevel resume
            // (skipMapChange) re-loads the same match and is left alone.
            if (!skipMapChange && liveMatchId > 0)
            {
                Log($"[LoadMatchFromJSON] Clearing matchid {liveMatchId} left from before this load.");
                liveMatchId = -1;
            }

            if (jsonDataObject["matchid"] != null)
            {
                long.TryParse(jsonDataObject["matchid"]!.ToString(), out long parsedId);
                // Only honor positive matchids. Zero/negative means "no existing
                // match" - let InitMatchAsync allocate a fresh autoincrement row.
                if (parsedId > 0)
                    liveMatchId = parsedId;
                else
                    Log($"[LoadMatchFromJSON] Ignoring invalid matchid={parsedId} from JSON; will allocate new.");
            }

            JToken team1 = jsonDataObject["team1"]!;
            JToken team2 = jsonDataObject["team2"]!;
            JToken maplist = jsonDataObject["maplist"]!;

            if (team1["id"] != null)
                matchzyTeam1.id = team1["id"]!.ToString();
            if (team2["id"] != null)
                matchzyTeam2.id = team2["id"]!.ToString();

            matchzyTeam1.teamName = RemoveSpecialCharacters(team1["name"]!.ToString());
            matchzyTeam2.teamName = RemoveSpecialCharacters(team2["name"]!.ToString());
            matchzyTeam1.teamTag = RemoveSpecialCharacters(team1["tag"]?.ToString() ?? "");
            matchzyTeam2.teamTag = RemoveSpecialCharacters(team2["tag"]?.ToString() ?? "");
            matchzyTeam1.teamPlayers = team1["players"] == null || team1["players"]!.Type == JTokenType.Null ? null : team1["players"];
            matchzyTeam2.teamPlayers = team2["players"] == null || team2["players"]!.Type == JTokenType.Null ? null : team2["players"];
            matchzyTeam1.teamCoaches = CoachRosterFrom(team1);
            matchzyTeam2.teamCoaches = CoachRosterFrom(team2);
            matchzyTeam1.teamCaptain = ulong.TryParse(team1["captain"]?.ToString(), out ulong team1Captain) ? team1Captain : 0;
            matchzyTeam2.teamCaptain = ulong.TryParse(team2["captain"]?.ToString(), out ulong team2Captain) ? team2Captain : 0;

            // Players-vs-bots keys (Match/BotTeam.cs). Set on every load: the Team objects outlive
            // a match, so a flag left over from the previous one would carry into this one.
            matchzyTeam1.botTeam = IsBotTeamToken(team1);
            matchzyTeam2.botTeam = IsBotTeamToken(team2);
            matchzyTeam1.botDifficulty = BotDifficultyFrom(team1);
            matchzyTeam2.botDifficulty = BotDifficultyFrom(team2);
            matchzyTeam1.openRoster = !matchzyTeam1.botTeam && IsOpenRosterToken(team1["players"]);
            matchzyTeam2.openRoster = !matchzyTeam2.botTeam && IsOpenRosterToken(team2["players"]);
            // One team without any listed player against a bot team or a team with a roster: nobody
            // could be on that team (GetPlayerTeam had no team for them), so its players were left
            // out of the match or kicked. Treat it like "players": "any". Two empty rosters stay
            // as they are: that is the free-for-all match of .matchsetup.
            bool team1Empty = !matchzyTeam1.botTeam && !matchzyTeam1.openRoster && RosterSize(matchzyTeam1.teamPlayers) == 0;
            bool team2Empty = !matchzyTeam2.botTeam && !matchzyTeam2.openRoster && RosterSize(matchzyTeam2.teamPlayers) == 0;
            if (team1Empty && !team2Empty && !matchzyTeam2.openRoster)
                matchzyTeam1.openRoster = true;
            else if (team2Empty && !team1Empty && !matchzyTeam1.openRoster)
                matchzyTeam2.openRoster = true;
            // The "any" marker is not a roster; the bot team has none.
            if (matchzyTeam1.openRoster || matchzyTeam1.botTeam)
                matchzyTeam1.teamPlayers = null;
            if (matchzyTeam2.openRoster || matchzyTeam2.botTeam)
                matchzyTeam2.teamPlayers = null;

            if (matchzyTeam1.botTeam && matchzyTeam2.botTeam)
            {
                Log("[LOADMATCH] team1 and team2 cannot both be bot teams.");
                return false;
            }
            if (matchzyTeam1.openRoster && matchzyTeam2.openRoster)
            {
                Log("[LOADMATCH] Only one team can use \"players\": \"any\" - leave both rosters out for a free-for-all join instead.");
                return false;
            }

            var loadedConfig = new MatchConfig
            {
                MatchId = liveMatchId,
                MapsPool = maplist.ToObject<List<string>>()!,
                MapsLeftInVetoPool = maplist.ToObject<List<string>>()!,
                NumMaps = jsonDataObject["num_maps"]!.Value<int>(),
                // Get5's default. Not matchzy_minimum_ready_required: that is a pug's total over
                // both teams (10), and as a per-team minimum it made .forceready impossible for a
                // short-handed team (4v5).
                MinPlayersToReady = 1,
                MatchTitle = (jsonDataObject["match_title"]?.Type == JTokenType.String ? jsonDataObject["match_title"]!.ToString() : "").Trim(),
            };
            // The remote log settings come from config.cfg / the console, not the match JSON. Start
            // from the server's own settings (not the previous match's, which a "cvars" block may
            // have changed); this match's "cvars" block can still override them when it runs.
            // Applied before publishing, so a concurrent event send never sees an empty URL.
            ApplyDefaultRemoteLog(loadedConfig);
            matchConfig = loadedConfig;

            GetOptionalMatchValues(jsonDataObject);

            if (matchConfig.MapsPool.Count == matchConfig.NumMaps)
            {
                matchConfig.SkipVeto = true;
                isPreVeto = false;
            }
            else if (matchConfig.MapsPool.Count < matchConfig.NumMaps)
            {
                Log($"[LOADMATCH] The map pool {matchConfig.MapsPool.Count} is not large enough to play a series of {matchConfig.NumMaps} maps.");
                return false;
            }

            // A bot team cannot take part in a veto, so a bot match plays a fixed map list:
            // maplist length == num_maps, or skip_veto true (the first num_maps maps are played).
            if (HasBotTeam() && !matchConfig.SkipVeto)
            {
                Log($"[LOADMATCH] A match with a bot team needs a fixed map list: give exactly num_maps maps ({matchConfig.NumMaps}) or set \"skip_veto\": true. Refusing to load.");
                return false;
            }
            if (HasBotTeam() && IsNoBotsFlagSet())
                Log("[LOADMATCH] WARNING: the server runs with -nobots, so the bot team will be empty.");

            if (!matchConfig.SkipVeto)
            {
                if (matchConfig.MapBanOrder.Count != 0)
                {
                    if (!ValidateMapBanLogic())
                        return false;
                }
                else
                {
                    GenerateDefaultVetoSetup();
                }
            }

            ApplySeriesScoreFromConfig(team1, team2);

            GetCvarValues(jsonDataObject);

            Log($"[LOADMATCH] PlayersPerTeam: {matchConfig.PlayersPerTeam} MinPlayersToReady: {matchConfig.MinPlayersToReady} SeriesClinch: {matchConfig.SeriesCanClinch}");
            Log($"[LOADMATCH] MapsPool: {string.Join(", ", matchConfig.MapsPool)} MapsLeftInVetoPool: {string.Join(", ", matchConfig.MapsLeftInVetoPool)}");
            try { WarnAboutMatchConfig(jsonDataObject); }
            catch (Exception e) { Log($"[LOADMATCH] Match config warnings failed: {e.Message}"); }

            LoadClientNames();

            if (matchConfig.SkipVeto)
            {
                // Copy the first k maps from the maplist to the final match maps.
                for (int i = 0; i < matchConfig.NumMaps; i++)
                {
                    matchConfig.Maplist.Add(matchConfig.MapsPool[i]);

                    // Push a map side if one hasn't been set yet.
                    if (matchConfig.MapSides.Count < matchConfig.Maplist.Count)
                    {
                        if (matchConfig.MatchSideType == "standard" || matchConfig.MatchSideType == "always_knife")
                        {
                            matchConfig.MapSides.Add("knife");
                        }
                        else if (matchConfig.MatchSideType == "random")
                        {
                            matchConfig.MapSides.Add(new Random().Next(0, 2) == 0 ? "team1_ct" : "team1_t");
                        }
                        else
                        {
                            matchConfig.MapSides.Add("team1_ct");
                        }
                    }
                }

                // Bots cannot knife and pick a side, so a bot match draws each knife side at random.
                if (HasBotTeam())
                {
                    for (int i = 0; i < matchConfig.MapSides.Count; i++)
                    {
                        if (matchConfig.MapSides[i] == "knife")
                            matchConfig.MapSides[i] = new Random().Next(0, 2) == 0 ? "team1_ct" : "team1_t";
                    }
                }

                string currentMapName = Server.MapName;
                // CurrentMapNumber is not 0 when the config resumes a series ("series_score").
                string mapName = matchConfig.Maplist[matchConfig.CurrentMapNumber].ToString();

                if (!skipMapChange && (IsMapReloadRequiredForGameMode() || mapReloadRequired || !IsSameMap(mapName, currentMapName)))
                {
                    SetCorrectGameMode();
                    // The match needs a different map than the one we're on. Finishing setup here is
                    // pointless: the changelevel ends this map -> OnMapEnd -> ResetMatch wipes it, and
                    // the match would arrive on the new map as "none" (get5_status none/null, default
                    // team names, no ready). Stash the config and changelevel; OnMapStart re-loads it
                    // on the target map (skipMapChange, currentMap == mapName -> no second changelevel),
                    // carrying the match across like get5. Return success so the caller still records
                    // loadedConfigFile / isG5ApiMatch (captured in OnMapEndHandler, restored on resume).
                    // A name that is not a stock map, workshop id/name or collection map cannot be
                    // changed to (ChangeMap only logs that). Reporting success then left the panel
                    // believing the match was loaded while the server stayed on the old map.
                    if (!IsSafeMapName(mapName) || BuildMapChangeCommand(mapName) == null)
                    {
                        Log($"[LoadMatchFromJSON] Cannot change to the first map '{mapName}' (not a stock map, workshop id/name or collection map).");
                        return false;
                    }
                    pendingMatchLoadJson = jsonData;
                    ArmPendingMatchLoadTimeout(mapName);
                    ChangeMap(mapName, 0);
                    return true;
                }
            }
            else
            {
                isPreVeto = true;
            }

            readyAvailable = true;

            // This is done before starting warmup so that cvars like get5_remote_log_url are set properly to send the events
            ExecuteChangedConvars();

            StartWarmup();
            isMatchSetup = true;
            // A shutdown scheduled by the previous series must not close the server on this match.
            _seriesEndShutdownTimer?.Kill();
            _seriesEndShutdownTimer = null;
            // StartWarmup ran just before isMatchSetup was set, so start the no-show timer here.
            MarkReadyPhaseStarted();

            if (matchConfig.SkipVeto)
                SetMapSides();

            SetTeamNames();
            UpdatePlayersMap();
            // After SetMapSides: the bot team's side is only known from here on.
            ApplyBotTeam();
            // Only when the sides are known (no veto pending); after a veto FinishVeto sets them
            // and the jointeam handler places players as they pick a team.
            if (matchConfig.SkipVeto)
                PlaceMatchPlayers();

            // Eagerly allocate matchid right after config validates so liveMatchId
            // is set well before HandleMatchStart fires. Avoids -1 leaking into
            // events, demo filenames, and round-backup names during warmup/knife.
            // If JSON already supplied a valid matchid (positive), skip alloc.
            string seriesType = "BO" + matchConfig.NumMaps.ToString();
            string mapNameForInit = Server.MapName;
            string serverIpForInit = GetServerIpForStats();
            string team1NameForInit = matchzyTeam1.teamName;
            string team2NameForInit = matchzyTeam2.teamName;
            int currentMapNumForInit = matchConfig.CurrentMapNumber;
            long preassignedId = liveMatchId;

            int seriesNumMaps = matchConfig.NumMaps;
            string matchzyTeam1Id = matchzyTeam1.id;
            string matchzyTeam2Id = matchzyTeam2.id;
            string matchzyTeam1Name = matchzyTeam1.teamName;
            string matchzyTeam2Name = matchzyTeam2.teamName;

            int loadGeneration = matchLoadGeneration;
            // Taken now: series_start is sent after the database round trip.
            var seriesStartTarget = CurrentRemoteLogTarget();
            Task.Run(async () =>
            {
                long allocatedId = preassignedId;
                if (allocatedId <= 0)
                {
                    int[] backoffMs = { 0, 200, 500, 1000, 2000 };
                    for (int attempt = 0; attempt < backoffMs.Length; attempt++)
                    {
                        if (backoffMs[attempt] > 0)
                            await Task.Delay(backoffMs[attempt]);
                        allocatedId = await database.InitMatchAsync(team1NameForInit, team2NameForInit, "-", false, -1, currentMapNumForInit, seriesType, mapNameForInit, serverIpForInit);
                        if (allocatedId > 0)
                            break;
                        Log($"[LoadMatchFromJSON] eager alloc attempt {attempt + 1}/{backoffMs.Length} returned {allocatedId}, retrying...");
                    }
                }
                else
                {
                    // The JSON supplied the matchid, so nothing has allocated a parent row for it.
                    // Create it now: matchzy_stats_maps/_players carry a foreign key to
                    // matchzy_stats_matches, and it also gives .stopmatch during warmup/veto a row
                    // to close out.
                    await database.EnsureMatchRowAsync(allocatedId, team1NameForInit, team2NameForInit, seriesType, serverIpForInit);
                }

                Server.NextFrame(() =>
                {
                    if (loadGeneration != matchLoadGeneration)
                    {
                        Log($"[LoadMatchFromJSON] Discarding matchid {allocatedId}: the match was reset or replaced while it was being allocated.");
                        // The allocation created matches/maps rows; close them so they do not stay
                        // "running" forever (end_time NULL). Only an id this load allocated: an id the
                        // JSON supplied belongs to the match itself, and a reload of that same match
                        // (panel re-send, .recover, auto-recover) during the await would otherwise
                        // set end_time on the rows of the match that is now running.
                        if (preassignedId <= 0)
                            CancelOrphanMatchRow(allocatedId, currentMapNumForInit);
                        return;
                    }
                    // series_start only for a load that is still current (queued here, on the game
                    // thread, in order with the match's other events).
                    var t1 = new MatchZyTeamWrapper(matchzyTeam1Id, matchzyTeam1Name);
                    var t2 = new MatchZyTeamWrapper(matchzyTeam2Id, matchzyTeam2Name);
                    Func<long, MatchZySeriesStartedEvent> seriesStart = id => new MatchZySeriesStartedEvent
                    {
                        MatchId = id,
                        NumberOfMaps = seriesNumMaps,
                        Team1 = t1,
                        Team2 = t2,
                    };
                    // The id the match actually runs under: a ready-up can have allocated one before
                    // this arrived (that one wins, see below).
                    long seriesId = liveMatchId > 0 && liveMatchId != allocatedId ? liveMatchId : allocatedId;
                    if (seriesId > 0)
                        SendEventAsync(seriesStart(seriesId), seriesStartTarget);
                    else
                    {
                        // No id yet (database unreachable): an event with matchid -1 is dropped, and
                        // nothing sent series_start later. HandleMatchStart sends it once it has an id.
                        owedSeriesStart = seriesStart;
                        owedSeriesStartTarget = seriesStartTarget;
                    }
                    // HandleMatchStart may already have allocated one (ready-up before this finished).
                    if (liveMatchId > 0 && liveMatchId != allocatedId)
                    {
                        Log($"[LoadMatchFromJSON] Keeping matchid {liveMatchId}; the early allocation {allocatedId} arrived after the match had started.");
                        if (preassignedId <= 0)
                            CancelOrphanMatchRow(allocatedId, currentMapNumForInit);
                        return;
                    }
                    if (allocatedId > 0)
                    {
                        liveMatchId = allocatedId;
                        Log($"[LoadMatchFromJSON] Success with matchid: {liveMatchId}");
                    }
                    else
                    {
                        Log("[LoadMatchFromJSON] WARNING: eager alloc failed; HandleMatchStart will retry.");
                    }
                });

            });

            WarnIfRoundBackupFlagMissing();
            return true;
        }

        // series_start held back while the match had no id (see LoadMatchFromJSON).
        private Func<long, MatchZySeriesStartedEvent>? owedSeriesStart = null;
        private RemoteLogTarget? owedSeriesStartTarget = null;

        private void SendOwedSeriesStart()
        {
            if (owedSeriesStart == null || liveMatchId <= 0)
                return;
            SendEventAsync(owedSeriesStart(liveMatchId), owedSeriesStartTarget);
            owedSeriesStart = null;
            owedSeriesStartTarget = null;
        }

        // A load waiting for its changelevel (pendingMatchLoadJson) is only resolved by OnMapStart.
        // If the map never changes (workshop download fails, a collection map that is missing,
        // host_workshop_map error) the stashed config stayed pending forever and every later
        // matchzy_loadmatch / get5_loadmatch_url was rejected as "already setup". A map change
        // resolves the load, so the timeout is stopped by it (STOP_ON_MAPCHANGE). A workshop or
        // collection map can need a first-time download, during which host_workshop_map keeps the
        // old map running for minutes; dropping the load then lost the match when the download
        // finished, so those get a much longer timeout.
        private const float PendingMatchLoadTimeoutSeconds = 120f;
        private const float PendingWorkshopMatchLoadTimeoutSeconds = 900f;
        private CounterStrikeSharp.API.Modules.Timers.Timer? pendingMatchLoadTimer = null;
        private int pendingMatchLoadToken = 0;

        private void ArmPendingMatchLoadTimeout(string mapName)
        {
            pendingMatchLoadTimer?.Kill();
            pendingMatchLoadTimer = null;
            int token = ++pendingMatchLoadToken;
            string? changeCommand = BuildMapChangeCommand(mapName);
            bool workshop = changeCommand != null && !changeCommand.StartsWith("changelevel", StringComparison.OrdinalIgnoreCase);
            float timeoutSeconds = workshop ? PendingWorkshopMatchLoadTimeoutSeconds : PendingMatchLoadTimeoutSeconds;
            pendingMatchLoadTimer = AddTimer(timeoutSeconds, () =>
            {
                try
                {
                    if (token != pendingMatchLoadToken)
                        return;
                    pendingMatchLoadTimer = null;
                    if (pendingMatchLoadJson == null)
                        return;
                    Log($"[LoadMatchFromJSON] The map change to '{mapName}' for the pending match load did not happen within {timeoutSeconds:0}s; dropping the pending load.");
                    // Only the players let in while the load was pending skipped the roster check;
                    // DropPendingMatchLoad clears the set.
                    var letInWhilePending = pendingLoadConnects.ToList();
                    // The panel was told the load succeeded. With a matchid from the JSON it can be
                    // told it is gone (match_cancelled, to the match config's URL).
                    if (liveMatchId > 0 && !isMatchSetup && !matchStarted)
                    {
                        PublishEvent(new MatchCancelledEvent
                        {
                            MatchId = liveMatchId,
                            Reason = "load_failed",
                            Team1 = new MatchZyTeamWrapper(matchzyTeam1.id, matchzyTeam1.teamName),
                            Team2 = new MatchZyTeamWrapper(matchzyTeam2.id, matchzyTeam2.teamName),
                            Team1Score = 0,
                            Team2Score = 0,
                        });
                    }
                    DropPendingMatchLoad();
                    PrintLocalizedToAdmins("matchzy.mm.matchloadfailed");
                    RecheckRosterAfterPendingLoad(letInWhilePending);
                }
                catch (Exception e)
                {
                    Log($"[PendingMatchLoadTimeout FATAL] {e.Message}");
                }
            }, CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE);
        }

        // Forget a pending (changelevel-waiting) match load. Also called by ResetMatch outside a map
        // change, so .endmatch / a failed load clears it too.
        private void DropPendingMatchLoad()
        {
            pendingMatchLoadToken++;
            pendingMatchLoadTimer?.Kill();
            pendingMatchLoadTimer = null;
            pendingMatchLoadJson = null;
            pendingMatchLoadIsG5 = false;
            pendingMatchLoadConfigFile = "";
            pendingLoadConnects.Clear();
        }

        // A matches/maps row created for an id the match does not use: mark it cancelled.
        private void CancelOrphanMatchRow(long matchId, int mapNumber)
        {
            if (matchId <= 0)
                return;
            Task.Run(async () => await database.SetMatchCancelledAsync(matchId, mapNumber, 0, 0, 0, 0));
        }

        // A match without any roster (.matchsetup) only knew its teams as "whoever is on that side
        // now". After map 1 of a series the players stand on swapped sides while team1 is CT again,
        // and a side picked in a veto moved the team names but not the players, so the series
        // score and the sides went to the wrong group. Once everyone is ready (before the veto or
        // the knife), the players on each side become that team's roster, and the match behaves
        // like one loaded with listed players. Not with an empty side (an admin starting alone):
        // a one-sided roster would shut the other team out.
        private void LockOpenMatchTeams()
        {
            if (!isMatchSetup || IsTeamWhitelistConfigured())
                return;
            int ct = 0, t = 0;
            foreach (var p in playerData.Values)
            {
                if (p == null || !p.IsValid || p.IsBot)
                    continue;
                if (p.TeamNum == (int)CsTeam.CounterTerrorist) ct++;
                else if (p.TeamNum == (int)CsTeam.Terrorist) t++;
            }
            if (ct == 0 || t == 0)
                return;
            if (LockTeamsManually())
                Log($"[LockOpenMatchTeams] Rosters taken from the sides: {matchzyTeam1.teamName} {RosterSize(matchzyTeam1.teamPlayers)}, {matchzyTeam2.teamName} {RosterSize(matchzyTeam2.teamPlayers)}.");
        }

        public bool LockTeamsManually()
        {
            try
            {
                CsTeam team1 = teamSides[matchzyTeam1] == "CT" ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
                CsTeam team2 = teamSides[matchzyTeam2] == "CT" ? CsTeam.CounterTerrorist : CsTeam.Terrorist;

                Dictionary<ulong, string> team1Players = new();
                Dictionary<ulong, string> team2Players = new();
                Dictionary<ulong, string> spectatorPlayers = new();

                foreach (var key in playerData.Keys)
                {
                    if (!playerData[key].IsValid)
                        continue;
                    if (playerData[key].TeamNum == (int)team1)
                        team1Players.Add(playerData[key].SteamID, playerData[key].PlayerName);
                    else if (playerData[key].TeamNum == (int)team2)
                        team2Players.Add(playerData[key].SteamID, playerData[key].PlayerName);
                    else if (playerData[key].TeamNum == (int)CsTeam.Spectator)
                        spectatorPlayers.Add(playerData[key].SteamID, playerData[key].PlayerName);
                }

                matchzyTeam1.teamPlayers = JToken.FromObject(team1Players);
                matchzyTeam2.teamPlayers = JToken.FromObject(team2Players);
                matchConfig.Spectators = JToken.FromObject(spectatorPlayers);
            }
            catch (Exception e)
            {
                Log($"[LockTeamsManually - FATAL] An error occured: {e.Message}");
                return false;
            }

            return true;
        }

        public void SaveMatchToJSON(string fileName = "")
        {
            try
            {
                if (!isMatchSetup)
                {
                    Log("[SaveMatchToJSON] No match is currently setup to save!");
                    return;
                }

                var matchData = new JObject();

                matchData["matchid"] = liveMatchId;
                matchData["num_maps"] = matchConfig.NumMaps;
                // Only when the match config set it: a reload then takes the team size from the
                // rosters or the players on the server again, as the first load did.
                if (matchConfig.PlayersPerTeamSet)
                    matchData["players_per_team"] = matchConfig.PlayersPerTeam;
                // Only when the match config set it, so a reload keeps the unset fallbacks.
                if (matchConfig.MinPlayersToReadySet)
                    matchData["min_players_to_ready"] = matchConfig.MinPlayersToReady;
                matchData["min_spectators_to_ready"] = matchConfig.MinSpectatorsToReady;
                matchData["skip_veto"] = matchConfig.SkipVeto;
                matchData["clinch_series"] = matchConfig.SeriesCanClinch;
                matchData["wingman"] = matchConfig.Wingman;
                if (!string.IsNullOrEmpty(matchConfig.GameMode))
                    matchData["game_mode"] = matchConfig.GameMode;

                var team1Data = new JObject();
                team1Data["id"] = matchzyTeam1.id;
                team1Data["name"] = matchzyTeam1.teamName;
                if (matchzyTeam1.teamTag != "")
                    team1Data["tag"] = matchzyTeam1.teamTag;
                team1Data["players"] = matchzyTeam1.teamPlayers;
                if (matchzyTeam1.teamCoaches != null)
                    team1Data["coaches"] = matchzyTeam1.teamCoaches;
                matchData["team1"] = team1Data;

                var team2Data = new JObject();
                team2Data["id"] = matchzyTeam2.id;
                team2Data["name"] = matchzyTeam2.teamName;
                if (matchzyTeam2.teamTag != "")
                    team2Data["tag"] = matchzyTeam2.teamTag;
                team2Data["players"] = matchzyTeam2.teamPlayers;
                if (matchzyTeam2.teamCoaches != null)
                    team2Data["coaches"] = matchzyTeam2.teamCoaches;
                matchData["team2"] = team2Data;

                if (matchConfig.Spectators != null)
                {
                    var spectatorsData = new JObject();
                    spectatorsData["players"] = matchConfig.Spectators;
                    matchData["spectators"] = spectatorsData;
                }

                matchData["maplist"] = JArray.FromObject(matchConfig.MapsPool);

                if (matchConfig.MapSides != null && matchConfig.MapSides.Count > 0)
                {
                    matchData["map_sides"] = JArray.FromObject(matchConfig.MapSides);
                }

                if (matchConfig.MapBanOrder != null && matchConfig.MapBanOrder.Count > 0)
                {
                    matchData["veto_mode"] = JArray.FromObject(matchConfig.MapBanOrder);
                }

                if (matchConfig.ChangedCvars != null && matchConfig.ChangedCvars.Count > 0)
                {
                    var cvarsData = new JObject();
                    foreach (var cvar in matchConfig.ChangedCvars)
                    {
                        cvarsData[cvar.Key] = cvar.Value;
                    }
                    matchData["cvars"] = cvarsData;
                }

                if (string.IsNullOrEmpty(fileName))
                {
                    string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
                    fileName = $"match_{liveMatchId}_{timestamp}.json";
                }

                string filePath = Path.Join(Server.GameDirectory + "/csgo", fileName);

                string jsonString = matchData.ToString(Formatting.Indented);
                File.WriteAllText(filePath, jsonString);

                Log($"[SaveMatchToJSON] Match configuration saved to: {fileName}");
            }
            catch (Exception e)
            {
                Log($"[SaveMatchToJSON - FATAL] An error occurred: {e.Message}");
            }
        }

        public void SetMapSides()
        {
            int mapNumber = matchConfig.CurrentMapNumber;
            if (matchConfig.MapSides[mapNumber] == "team1_ct" || matchConfig.MapSides[mapNumber] == "team2_t")
            {
                teamSides[matchzyTeam1] = "CT";
                teamSides[matchzyTeam2] = "TERRORIST";
                reverseTeamSides["CT"] = matchzyTeam1;
                reverseTeamSides["TERRORIST"] = matchzyTeam2;
                isKnifeRequired = false;
            }
            else if (matchConfig.MapSides[mapNumber] == "team2_ct" || matchConfig.MapSides[mapNumber] == "team1_t")
            {
                teamSides[matchzyTeam2] = "CT";
                teamSides[matchzyTeam1] = "TERRORIST";
                reverseTeamSides["CT"] = matchzyTeam2;
                reverseTeamSides["TERRORIST"] = matchzyTeam1;
                isKnifeRequired = false;
            }
            else if (matchConfig.MapSides[mapNumber] == "knife")
            {
                // The knife round decides who plays which side, but teamSides/reverseTeamSides
                // still have to be seeded here. They are session-persistent dictionaries, so the
                // branch that used to only set isKnifeRequired left the PREVIOUS match's mapping
                // in place: after a halftime or a knife .switch that mapping is inverted, and
                // after a round restore its keys can point at Team objects that no longer exist.
                // GetPlayerTeam reads them to place every single player, so a carry-over either
                // puts both teams on the wrong side or (on a stale key) resolves everyone to
                // CsTeam.None, which drops them from playerData and leaves the server unlocked.
                // Seed the canonical pre-knife layout; the .stay/.switch handlers swap from here.
                teamSides[matchzyTeam1] = "CT";
                teamSides[matchzyTeam2] = "TERRORIST";
                reverseTeamSides["CT"] = matchzyTeam1;
                reverseTeamSides["TERRORIST"] = matchzyTeam2;
                isKnifeRequired = true;
            }

            SetTeamNames();
        }

        // Team "series_score" (Get5): the maps each team has already won, for a panel that loads a
        // series again in the middle (server crash, moved to another server). The series then
        // goes on with the next map of the list at that score. Only with a fixed map list: after a
        // veto the config's maplist is the pool again, so the maps played are not known, and the
        // series starts over (the round backups, matchzy_loadbackup, are the way back then).
        private void ApplySeriesScoreFromConfig(JToken team1, JToken team2)
        {
            static int Score(JToken team) =>
                team["series_score"] is JToken token && (token.Type == JTokenType.Integer || token.Type == JTokenType.String)
                && int.TryParse(token.ToString(), out int score) ? score : 0;

            int score1 = Score(team1);
            int score2 = Score(team2);
            if (score1 == 0 && score2 == 0)
                return;

            int played = score1 + score2;
            int mapsToWin = (matchConfig.NumMaps / 2) + 1;
            if (score1 < 0 || score2 < 0 || played >= matchConfig.NumMaps
                || (matchConfig.SeriesCanClinch && (score1 >= mapsToWin || score2 >= mapsToWin)))
            {
                Log($"[LOADMATCH] series_score {score1}-{score2} leaves no map to play in a series of {matchConfig.NumMaps}: ignored, the series starts at 0-0.");
                return;
            }
            if (!matchConfig.SkipVeto)
            {
                Log($"[LOADMATCH] series_score {score1}-{score2} ignored: the match has a veto, so the maps already played are not known. The series starts at 0-0; restore a round backup (matchzy_loadbackup) to continue it.");
                return;
            }

            matchzyTeam1.seriesScore = score1;
            matchzyTeam2.seriesScore = score2;
            matchConfig.CurrentMapNumber = played;
            Log($"[LOADMATCH] series_score {score1}-{score2}: the series continues with map {played + 1} of {matchConfig.NumMaps}.");
        }

        // The match title of a loaded match, set next to the names. Get5's {MAPNUMBER} and {MAXMAPS}
        // are filled in.
        private void ApplyMatchTitle()
        {
            if (!isMatchSetup)
                return;
            string title = (matchConfig.MatchTitle ?? "")
                .Replace("{MAPNUMBER}", (matchConfig.CurrentMapNumber + 1).ToString())
                .Replace("{MAXMAPS}", matchConfig.NumMaps.ToString());
            if (title.Length > 64)
                title = title[..64];
            Server.ExecuteCommand($"mp_teammatchstat_txt {TeamNameArg(title)}");
        }

        public void SetTeamNames()
        {
            string ctName = reverseTeamSides["CT"].teamName;
            string tName = reverseTeamSides["TERRORIST"].teamName;

            // Vanilla mode: auto-naming disabled and the teams still carry the scrim defaults (a
            // Get5/JSON match has explicit names and skips this) - keep mp_teamname_1/2 empty so the
            // scoreboard shows the game's own names, incl. on halftime/knife-swap re-applies.
            if (!autoTeamNamesEnabled.Value && ctName == "COUNTER-TERRORISTS" && tName == "TERRORISTS")
            {
                Server.ExecuteCommand("mp_teamname_1 \"\"; mp_teamname_2 \"\"");
                return;
            }

            // The engine swaps what mp_teamname_1/mp_teamname_2 display on the scoreboard
            // each time sides switch (halftime, knife swap, OT halftime).
            // Default: mp_teamname_1 → CT scoreboard, mp_teamname_2 → T scoreboard
            // After swap: mp_teamname_1 → T scoreboard, mp_teamname_2 → CT scoreboard
            if (isConvarMappingSwapped)
            {
                Server.ExecuteCommand($"mp_teamname_1 {TeamNameArg(tName)}; mp_teamname_2 {TeamNameArg(ctName)}");
                ApplyMatchTitle();
            }
            else
            {
                Server.ExecuteCommand($"mp_teamname_1 {TeamNameArg(ctName)}; mp_teamname_2 {TeamNameArg(tName)}");
                ApplyMatchTitle();
            }

            // Also set directly on CCSTeam entities for reliability.
            // Use the cached CCSTeam refs and only rescan on a miss. The refs can be stale right
            // after a changelevel (SetTeamNames may run before the post-map RefreshTeamEntities
            // timer fires) and a stale handle NREs on the ClanTeamname setter, which is what the
            // IsValid check plus RefreshTeamEntities covers. The old unconditional
            // FindAllEntitiesByDesignerName walked the whole entity list, reading DesignerName out
            // of native memory for every entity, twice per round on the game thread (inline at
            // round_start and again from the 0.5 s timer).
            try
            {
                if (_cachedCtTeam == null || !_cachedCtTeam.IsValid || _cachedTTeam == null || !_cachedTTeam.IsValid)
                    RefreshTeamEntities();
                if (_cachedCtTeam != null && _cachedCtTeam.IsValid)
                    _cachedCtTeam.ClanTeamname = ctName;
                if (_cachedTTeam != null && _cachedTTeam.IsValid)
                    _cachedTTeam.ClanTeamname = tName;
            }
            catch (Exception e)
            {
                Log($"[SetTeamNames] Entity approach failed (non-fatal): {e.Message}");
            }
        }

        public void GetCvarValues(JObject jsonDataObject)
        {
            try
            {
                if (jsonDataObject["cvars"] == null)
                    return;

                foreach (JProperty cvarData in jsonDataObject["cvars"]!)
                {
                    string cvarName = cvarData.Name;
                    string cvarValue = cvarData.Value.ToString();

                    // Each entry becomes a console command, so only real convars (and MatchZy/Get5
                    // settings) with plain values are accepted. A key such as "quit" or a value
                    // containing a quote or ';' could otherwise run any console command from the
                    // match JSON.
                    if (!IsAllowedMatchCvar(cvarName, cvarValue, out string rejectReason))
                    {
                        Log($"[GetCvarValues] Ignoring cvar '{cvarName}' from the match config: {rejectReason}");
                        continue;
                    }

                    var cvar = ConVar.Find(cvarName);
                    matchConfig.ChangedCvars[cvarName] = cvarValue;
                    // Only the first value from before the match is kept. Names are compared without
                    // case like convar names, so "HOSTNAME" and "hostname" in one cvars block do not
                    // save the match's own value as the original.
                    if (matchConfig.OriginalCvars.Keys.Any(k => k.Equals(cvarName, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (cvar != null)
                    {
                        // An empty read of a non-string convar means the value could not be read;
                        // restoring "" would set it to 0 after the series, so keep the server value.
                        string original = GetConvarStringValue(cvar);
                        if (original != "" || cvar.Type == ConVarType.String)
                            matchConfig.OriginalCvars[cvarName] = original;
                    }
                    else if (PluginSettingAccessors.TryGetValue(cvarName, out var accessor))
                    {
                        // MatchZy settings that are console commands have no convar to read back, so
                        // remember the server's own value; otherwise the match's value stayed on the
                        // server after the series (e.g. matchzy_kick_when_no_match_loaded).
                        matchConfig.OriginalCvars[cvarName] = accessor.Get();
                        // get5_max_tech_pauses / get5_tech_pause_time also switch on Get5 pause rules;
                        // remember the server's mode so the series end puts it back.
                        if (cvarName.Equals("get5_max_tech_pauses", StringComparison.OrdinalIgnoreCase)
                            || cvarName.Equals("get5_tech_pause_time", StringComparison.OrdinalIgnoreCase)
                            || cvarName.Equals("matchzy_max_tech_pauses", StringComparison.OrdinalIgnoreCase)
                            || cvarName.Equals("matchzy_tech_pause_time", StringComparison.OrdinalIgnoreCase))
                            matchConfig.OriginalCvars.TryAdd("matchzy_tech_pause_mode", techPauseMode.Value.ToString());
                    }
                    else if (GetFakeConVarValue(cvarName) is string fakeValue)
                    {
                        // FakeConVar settings (matchzy_enable_tech_pause, ...) are not engine convars
                        // either; without this their match value stayed on the server after the series.
                        matchConfig.OriginalCvars[cvarName] = fakeValue;
                    }
                }
            }
            catch (Exception e)
            {
                Log($"[GetCvarValues FATAL] An error occurred: {e.Message}");
            }
        }

        public void GetOptionalMatchValues(JObject jsonDataObject)
        {
            // "friendly_fire": true / false / "grenades" (team damage from HE and molotov only).
            // Same as .ffire on / off / nades; applied after the mode cfg on every map.
            if (jsonDataObject["friendly_fire"] is JToken ffToken && ffToken.Type != JTokenType.Null)
            {
                string ff = ffToken.ToString().Trim().ToLowerInvariant();
                if (ff is "grenades" or "nades")
                    SetFriendlyFireMode("grenades");
                else if (ff is "true" or "1")
                    SetFriendlyFireMode("on");
                else if (ff is "false" or "0")
                    SetFriendlyFireMode("off");
                else
                    Log($"[LoadMatch] Ignoring friendly_fire \"{ff}\": use true, false or \"grenades\".");
            }
            if (jsonDataObject["map_sides"] != null)
            {
                matchConfig.MapSides = jsonDataObject["map_sides"]!.ToObject<List<string>>()!;
            }

            matchConfig.PlayersPerTeamSet = jsonDataObject["players_per_team"] != null;
            if (jsonDataObject["players_per_team"] != null)
            {
                matchConfig.PlayersPerTeam = jsonDataObject["players_per_team"]!.Value<int>();
            }

            if (jsonDataObject["min_players_to_ready"] != null)
            {
                matchConfig.MinPlayersToReady = jsonDataObject["min_players_to_ready"]!.Value<int>();
                matchConfig.MinPlayersToReadySet = true;
            }

            if (jsonDataObject["min_spectators_to_ready"] != null)
            {
                matchConfig.MinSpectatorsToReady = jsonDataObject["min_spectators_to_ready"]!.Value<int>();
            }

            if (jsonDataObject["spectators"] != null && jsonDataObject["spectators"]!["players"] != null)
            {
                matchConfig.Spectators = jsonDataObject["spectators"]!["players"]!;
                if (matchConfig.Spectators is JArray spectatorsArray && spectatorsArray.Count == 0)
                {
                    // Convert the empty JArray to an empty JObject
                    matchConfig.Spectators = new JObject();
                }
            }

            if (jsonDataObject["clinch_series"] != null)
            {
                matchConfig.SeriesCanClinch = ParseCvarBool(jsonDataObject["clinch_series"]!.ToString(), matchConfig.SeriesCanClinch);
            }

            // Get5 side_type: standard / always_knife / never_knife (and MatchZy's random).
            if (jsonDataObject["side_type"] != null)
            {
                string sideType = jsonDataObject["side_type"]!.ToString().Trim().ToLowerInvariant();
                if (sideType is "standard" or "always_knife" or "never_knife" or "random")
                    matchConfig.MatchSideType = sideType;
                else
                    Log($"[LOADMATCH] Unknown side_type '{sideType}', using standard.");
            }

            // Get5 veto_first: team1 / team2 / random. Decides who starts a generated veto.
            vetoFirstTeam = null;
            if (jsonDataObject["veto_first"] != null)
            {
                string vetoFirst = jsonDataObject["veto_first"]!.ToString().Trim().ToLowerInvariant();
                vetoFirstTeam = vetoFirst switch
                {
                    "team1" => matchzyTeam1,
                    "team2" => matchzyTeam2,
                    "random" => new Random().Next(0, 2) == 0 ? matchzyTeam1 : matchzyTeam2,
                    _ => null,
                };
            }

            if (jsonDataObject["skip_veto"] != null)
            {
                matchConfig.SkipVeto = ParseCvarBool(jsonDataObject["skip_veto"]!.ToString(), matchConfig.SkipVeto);
            }

            if (jsonDataObject["wingman"] != null)
            {
                matchConfig.Wingman = ParseCvarBool(jsonDataObject["wingman"]!.ToString(), matchConfig.Wingman);
            }

            if (jsonDataObject["game_mode"] != null)
            {
                matchConfig.GameMode = jsonDataObject["game_mode"]!.ToString().Trim().ToLowerInvariant();
            }
            else if (!matchConfig.Wingman && matchConfig.MapsPool.Count > 0 && matchConfig.MapsPool.All(IsRushMap))
            {
                // Rush maps only play in the rush game mode.
                matchConfig.GameMode = "rush";
            }
            else if (matchConfig.Wingman && jsonDataObject["players_per_team"] != null && matchConfig.PlayersPerTeam == 1)
            {
                // A Get5-style 1v1 config: "wingman": true with one player per team and no game_mode.
                // Without this it played with live_wingman.cfg instead of live_1v1.cfg.
                matchConfig.GameMode = "1v1";
            }
            matchConfig.Wingman = MatchGameMode() == "wingman";

            if (jsonDataObject["players_per_team"] == null)
            {
                // Not in the match config: take the team size from the rosters (two rosters of 4 =
                // 4v4), at most the mode's default. Get5 always used 5, which made a 4v4 config
                // without players_per_team wait for a fifth player on each side forever.
                int modeDefault = DefaultPlayersPerTeam(MatchGameMode());
                matchConfig.PlayersPerTeam = ReadyLogic.PlayersPerTeamFromRosters(
                    ListedRosterSize(matchzyTeam1), ListedRosterSize(matchzyTeam2), modeDefault);
                if (matchConfig.PlayersPerTeam != modeDefault)
                    Log($"[LOADMATCH] players_per_team not set: using {matchConfig.PlayersPerTeam} from the team rosters.");
            }

            if (jsonDataObject["veto_mode"] != null)
            {
                matchConfig.MapBanOrder = jsonDataObject["veto_mode"]!.ToObject<List<string>>()!;
            }
        }

        public void HandleTeamNameChangeCommand(CCSPlayerController? player, string teamName, int teamNum)
        {
            if (!IsPlayerAdmin(player, "css_team", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            // if (matchStarted)
            // {
            //     // ReplyToUserCommand(player, "Team names cannot be changed once the match is started!");
            //     ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.teamcannotbechanged"));
            //     return;
            // }

            teamName = RemoveSpecialCharacters(teamName.Trim());

            if (teamName == "")
            {
                // ReplyToUserCommand(player, $"Usage: !team{teamNum} <name>");
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", $"!team{teamNum} <name>"));
                return;
            }

            string oldTeamName = "";
            if (teamNum == 1)
            {
                // teamNum 1 = CT side command: find whichever team is currently CT
                Team ctTeam = reverseTeamSides["CT"];
                oldTeamName = ctTeam.teamName;
                ctTeam.teamName = teamName;
                foreach (var coach in ctTeam.coach)
                {
                    ApplyClanTag(coach, $"[{ctTeam.teamName} COACH]");
                }
            }
            else if (teamNum == 2)
            {
                // teamNum 2 = T side command: find whichever team is currently T
                Team tTeam = reverseTeamSides["TERRORIST"];
                oldTeamName = tTeam.teamName;
                tTeam.teamName = teamName;
                foreach (var coach in tTeam.coach)
                {
                    ApplyClanTag(coach, $"[{tTeam.teamName} COACH]");
                }
            }

            SetTeamNames();

            // Propagate rename to DB so matchzy_stats_matches.team{1,2}_name
            // matches in-memory state. Snapshot before Task.Run to avoid
            // native-thread access.
            long matchIdSnap = liveMatchId;
            string t1Snap = matchzyTeam1.teamName;
            string t2Snap = matchzyTeam2.teamName;
            if (matchIdSnap > 0)
            {
                Task.Run(() => database.UpdateTeamNamesAsync(matchIdSnap, t1Snap, t2Snap));
            }

            // Add confirmation message
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.mm.teamchanged", oldTeamName == "" ? $"Team {teamNum}" : oldTeamName, teamName));

            // Refresh the wizard's Confirm menu so the new team name is visible
            // immediately. Defer one frame so the chat broadcast doesn't clobber
            // the menu render (same race ChatMenu has with EventPlayerChat).
            if (player != null && activeSetup != null && activeSetup.AdminSteamId == player.SteamID)
            {
                Server.NextFrame(() =>
                {
                    // Re-validate after the frame, and open through the guard: CS2MenuManager is
                    // optional and a missing library must not throw out of this callback.
                    if (IsPlayerValid(player))
                        OpenMenuGuarded(player!, OpenConfirmMenu);
                });
            }
        }

        public void SwapSidesInTeamData(bool swapTeams)
        {
            // Surrender votes are kept per side; a side swap must not carry them to the other team.
            ResetGGVotes();
            (teamSides[matchzyTeam1], teamSides[matchzyTeam2]) = (teamSides[matchzyTeam2], teamSides[matchzyTeam1]);
            (reverseTeamSides["CT"], reverseTeamSides["TERRORIST"]) = (reverseTeamSides["TERRORIST"], reverseTeamSides["CT"]);

            // The engine also swaps what mp_teamname_1/mp_teamname_2 map to on the scoreboard
            isConvarMappingSwapped = !isConvarMappingSwapped;
        }

        // Returns true when at least one team has a non-empty player whitelist.
        // When false (e.g. matches created via .matchsetup wizard), team locking is bypassed
        // so players can freely choose T/CT without being forced back to spectator.
        /// <summary>
        /// True when the side already has players_per_team players (humans, no coaches, not
        /// counting <paramref name="except"/>). A roster may list substitutes; only
        /// players_per_team of them play at once.
        /// </summary>
        private bool IsSideFull(CsTeam side, CCSPlayerController? except)
        {
            if (side is not (CsTeam.Terrorist or CsTeam.CounterTerrorist) || matchConfig.PlayersPerTeam <= 0)
                return false;
            int count = 0;
            foreach (var p in Utilities.GetPlayers())
            {
                if (p == null || !p.IsValid || p.IsBot || p.IsHLTV || p.Team != side)
                    continue;
                if (except != null && p == except)
                    continue;
                if (IsMatchCoach(p))
                    continue;
                count++;
            }
            return count >= matchConfig.PlayersPerTeam;
        }

        private bool IsTeamWhitelistConfigured()
        {
            return RosterSize(matchzyTeam1.teamPlayers) > 0 || RosterSize(matchzyTeam2.teamPlayers) > 0
                || OpenRosterTeam() != null || HasBotTeam();
        }

        // Counts a roster token in either supported shape. Counting only JObject meant an
        // array-form roster read as "no whitelist" and quietly disabled team locking.
        private static int RosterSize(JToken? roster)
        {
            return roster switch
            {
                JObject rosterObject => rosterObject.Count,
                JArray rosterArray => rosterArray.Count,
                _ => 0,
            };
        }

        /// <summary>
        /// Resolves the side a rostered player belongs on. Returns CsTeam.None when the player is
        /// not in the match config - callers treat that as "not part of this match".
        ///
        /// None is also what a lookup failure degrades to, and that is expensive: every caller
        /// (EventPlayerConnectFull, UpdatePlayersMap, the jointeam listener) skips a None player,
        /// so a systematic failure here empties playerData, silently un-enforces team locking for
        /// the whole server and leaves matchzy_stats_players empty for the match. Hence TryGetValue
        /// plus a loud log rather than a bare indexer inside a catch-all.
        /// </summary>
        private CsTeam GetPlayerTeam(CCSPlayerController player)
        {
            var steamId = player.SteamID;
            try
            {
                // The bot team never takes a human, even one listed on its roster.
                Team? rosteredTeam = null;
                if (!matchzyTeam1.botTeam && LookupRosterEntry(matchzyTeam1.teamPlayers, steamId))
                    rosteredTeam = matchzyTeam1;
                else if (!matchzyTeam2.botTeam && LookupRosterEntry(matchzyTeam2.teamPlayers, steamId))
                    rosteredTeam = matchzyTeam2;
                else if (GetRosteredCoachTeam(steamId) is Team coachTeam)
                    rosteredTeam = coachTeam;
                else if (LookupRosterEntry(matchConfig.Spectators, steamId))
                    return CsTeam.Spectator;
                else
                    rosteredTeam = OpenRosterTeam();

                if (rosteredTeam == null)
                    return CsTeam.None;

                if (!teamSides.TryGetValue(rosteredTeam, out string? side))
                {
                    // teamSides is keyed by Team reference and has no entry for this object: the
                    // side mapping was never seeded for this match, or the Team instances were
                    // replaced (round restore) without re-registering them. Recover with the
                    // canonical layout instead of dropping every player out of the match.
                    Log($"[GetPlayerTeam - ERROR] No side registered for team '{rosteredTeam.teamName}'; reseeding default sides (team1=CT, team2=T).");
                    teamSides[matchzyTeam1] = "CT";
                    teamSides[matchzyTeam2] = "TERRORIST";
                    reverseTeamSides["CT"] = matchzyTeam1;
                    reverseTeamSides["TERRORIST"] = matchzyTeam2;
                    side = teamSides[rosteredTeam];
                }

                return side == "CT" ? CsTeam.CounterTerrorist : CsTeam.Terrorist;
            }
            catch (Exception ex)
            {
                Log($"[GetPlayerTeam - FATAL] Exception occurred for {steamId}: {ex.Message}");
                return CsTeam.None;
            }
        }

        /// <summary>
        /// True when the steamid appears in a roster token. Accepts both shapes MatchZy match
        /// configs use: a JObject keyed by steamid ({"765...": "Name"}) and a plain JArray of
        /// steamids. A JArray indexed with a string key throws, which took the whole lookup down.
        /// </summary>
        // Logs what in a valid match config will probably not behave as the panel meant (see
        // MatchConfigWarnings), as [LOADMATCH] WARNING lines, and tells the admins on the server.
        // Esportligaen's 4v4 never started because team2 listed 6 players (one also as spectator)
        // with players_per_team 5, and nothing said so.
        private void WarnAboutMatchConfig(JObject jsonDataObject)
        {
            static List<string> Ids(JToken? token) => token switch
            {
                JObject o => o.Properties().Select(p => p.Name).ToList(),
                JArray a => a.Select(e => e.ToString()).ToList(),
                _ => new List<string>(),
            };
            // A matchzy_ready_per_team in the match's "cvars" block applies to this match.
            int perTeam = readyPerTeam.Value;
            if (jsonDataObject["cvars"]?["matchzy_ready_per_team"] is JToken perTeamToken
                && int.TryParse(perTeamToken.ToString(), out int cvarPerTeam))
                perTeam = cvarPerTeam;

            var warnings = MatchConfigWarnings.Collect(new MatchConfigWarnings.Input
            {
                Team1Name = $"team1 ({matchzyTeam1.teamName})",
                Team2Name = $"team2 ({matchzyTeam2.teamName})",
                Team1Players = RosterPlayerIds(matchzyTeam1).ToList(),
                Team2Players = RosterPlayerIds(matchzyTeam2).ToList(),
                Spectators = Ids(matchConfig.Spectators),
                PlayersPerTeam = matchConfig.PlayersPerTeam,
                PlayersPerTeamSet = jsonDataObject["players_per_team"] != null,
                MinPlayersToReady = matchConfig.MinPlayersToReady,
                MinPlayersToReadySet = matchConfig.MinPlayersToReadySet,
                ReadyPerTeam = perTeam,
            });
            if (warnings.Count == 0)
                return;
            foreach (string warning in warnings)
                Log($"[LOADMATCH] WARNING: {warning}");
            int count = warnings.Count;
            Server.NextFrame(() =>
            {
                foreach (var p in Utilities.GetPlayers())
                {
                    if (p == null || !p.IsValid || p.IsBot || p.IsHLTV || !IsPlayerAdmin(p, "", "@css/config"))
                        continue;
                    PrintToPlayerChat(p, Localizer.ForPlayer(p, "matchzy.loadmatch.warnings", count));
                }
            });
        }

        private static bool LookupRosterEntry(JToken? roster, ulong steamId)
        {
            if (roster == null)
                return false;
            string key = steamId.ToString();
            if (roster is JObject rosterObject)
                return rosterObject[key] != null;
            // Get5 panels often write SteamID64s as bare numbers, so accept integers as well as strings.
            if (roster is JArray rosterArray)
                return rosterArray.Any(entry => (entry.Type == JTokenType.String || entry.Type == JTokenType.Integer) && entry.ToString() == key);
            return false;
        }

        // Set by EndSeries until the match is reset: the series is over and must not be ended again
        // (a second series_end, and the winner in the database overwritten).
        public bool seriesEnded = false;

        // Bumped by every match load and reset. Async work started for one match (the matchid
        // allocation at load) compares it before writing match state, so a .stopmatch or a new load
        // during the database round trip cannot receive the previous match's id.
        private int matchLoadGeneration = 0;

        // True from the end of a map until the next map goes live. Between the maps of a series there
        // is no map in progress, so ending the series then must not write end data for a map row.
        private bool currentMapFinished = false;

        public void EndSeries(string? winnerName, int restartDelay, int t1score, int t2score, bool writeEndData = true, bool noWinner = false, bool kickPlayers = true)
        {
            try { CleanupOldRoundBackups(); } catch (Exception e) { Log($"[BackupCleanup] {e.Message}"); }
            try { CleanupOldDemos(); } catch (Exception e) { Log($"[DemoCleanup] {e.Message}"); }
            if (seriesEnded)
            {
                Log($"[EndSeries] Series {liveMatchId} has already ended; ignoring the second end.");
                return;
            }
            seriesEnded = true;
            ClearActiveMatch("series ended");
            long matchId = liveMatchId;
            (int team1Score, int team2Score) = (matchzyTeam1.seriesScore, matchzyTeam2.seriesScore);
            if (winnerName == "Draw")
                winnerName = null;
            if (winnerName == null)
            {
                PrintLocalizedToAll("matchzy.matchmsg.seriestied", matchzyTeam1.teamName, matchzyTeam2.teamName);
            }
            else
            {
                PrintLocalizedToAll("matchzy.matchmsg.serieswon", winnerName);
            }

            var seriesResultEvent = new MatchZySeriesResultEvent()
            {
                MatchId = matchId,
                // A forfeit or surrender names its winner even when the series score does not show
                // one (1-1 in a BO3); otherwise use the series score.
                // noWinner: a tie by decision (nobody ready in time), whatever the series score says.
                Winner = noWinner ? BuildWinnerFor(null)
                    : winnerName == matchzyTeam1.teamName ? BuildWinnerFor(matchzyTeam1)
                    : winnerName == matchzyTeam2.teamName ? BuildWinnerFor(matchzyTeam2)
                    : BuildWinner(team1Score, team2Score),
                Team1SeriesScore = team1Score,
                Team2SeriesScore = team2Score,
                TimeUntilRestore = 10,
            };

            // -1 = no map in progress (between maps): SetMatchEndDataAsync then leaves the map rows alone.
            // Queued now, on the game thread: the event queue sends it after the map_result queued
            // before it (it used to wait for that task plus 500 ms on a background thread).
            PublishEvent(seriesResultEvent);
            // Before the reset below: it needs this match's remote log URL.
            ScheduleSeriesEndShutdown(matchId);
            int currentMapNumber = currentMapFinished ? -1 : matchConfig.CurrentMapNumber;
            Task.Run(async () =>
            {
                // HandleMatchEnd already wrote end data for this map; writing again here
                // duplicated the update and could clobber the map row's scores with series scores.
                if (writeEndData)
                {
                    // Map columns get this map's round score, the match columns the series score
                    // (both used to receive the series score).
                    await database.SetMatchEndDataAsync(matchId, currentMapNumber, winnerName ?? "Draw", t1score, t2score, winnerName ?? "Draw", team1Score, team2Score);
                }
            });

            // FIRST: Disable engine auto-change BEFORE restoring cvars - prevents race condition
            // where ResetChangedConvars re-enables them and engine races the plugin's map change.
            Server.ExecuteCommand("mp_match_end_changelevel 0");
            Server.ExecuteCommand("mp_match_end_restart 0");
            Server.ExecuteCommand("mp_endmatch_votenextmap 0");

            if (resetCvarsOnSeriesEnd)
                ResetChangedConvars();
            isMatchLive = false;
            isConvarMappingSwapped = false;

            // Re-enforce AFTER convar reset in case ResetChangedConvars restored them
            Server.ExecuteCommand("mp_match_end_changelevel 0");
            Server.ExecuteCommand("mp_match_end_restart 0");

            // Check if auto changelevel should be disabled
            bool shouldDisableAutoChangelevel = !matchEndAutoChangelevel.Value || isG5ApiMatch;

            if (isG5ApiMatch)
            {
                Log($"[EndSeries] G5API match detected - disabling auto changelevel to allow G5 to manage map rotation");
            }

            if (shouldDisableAutoChangelevel)
            {
                Log($"[EndSeries] Auto changelevel is disabled (ConVar: {matchEndAutoChangelevel.Value}, G5API: {isG5ApiMatch})");
                // Stay on map → keep GOTV/CSTV relay alive so spectators can watch to the end.
                // The old fork cfg dropped sv_hibernate_postgame_delay to 5 (upstream is 300),
                // so the server hibernated 5s postgame once only spectators remained → CSTV
                // disconnect. Restore the 300s grace at match end so the broadcast survives.
                Server.ExecuteCommand("sv_hibernate_postgame_delay 300");
                // With mp_match_end_restart 0 the engine itself changelevels to the next mapgroup map
                // by NAME when the intermission ends. On a workshop server that map has no
                // maps/<name>.vpk, the load fails with clients attached and the server crashes.
                // Have the engine restart the current map instead (OnPlainChangelevelGuard is the
                // second line of defence).
                if (IsWorkshopServer)
                {
                    Log("[EndSeries] Workshop server: mp_match_end_restart 1 so the engine does not changelevel by map name.");
                    Server.ExecuteCommand("mp_match_end_restart 1");
                }
                // Kept in matchEndMapChangeTimer (killed by ResetMatch and every match load) and
                // stopped by a map change: an untracked timer fired on the next match a panel
                // loaded within the restart delay, reset it and kicked everyone.
                matchEndMapChangeTimer?.Kill();
                matchEndMapChangeTimer = AddTimer(
                    restartDelay,
                    () =>
                    {
                        matchEndMapChangeTimer = null;
                        ResetMatch(false);
                        if (kickPlayers)
                            KickPlayersWithNoMatch();
                    },
                    CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE
                );
                return;
            }

            // Last map of the series: the change follows the end-of-match countdown.
            float mapChangeDelay = MatchEndMapChangeDelay(restartDelay);

            // Guard against empty map rotation
            if (mapRotationList.Count == 0)
            {
                Log("[EndSeries] WARNING: Map rotation list is empty! Cannot auto-changelevel. Resetting match on current map.");
                PrintLocalizedToAll("matchzy.matchmsg.norotationmaps");
                // Tracked and stopped by a map change, as above.
                matchEndMapChangeTimer?.Kill();
                matchEndMapChangeTimer = AddTimer(
                    restartDelay,
                    () =>
                    {
                        matchEndMapChangeTimer = null;
                        ResetMatch(false);
                        if (kickPlayers)
                            KickPlayersWithNoMatch();
                    },
                    CounterStrikeSharp.API.Modules.Timers.TimerFlags.STOP_ON_MAPCHANGE
                );
                return;
            }

            // Get the next map in rotation
            string currentMap = Server.MapName;
            int currentIndex = mapRotationList.FindIndex(m => IsSameMap(m, currentMap));
            string nextMap = currentIndex >= 0 && currentIndex < mapRotationList.Count - 1 ? mapRotationList[currentIndex + 1] : mapRotationList[0];

            Log($"[EndSeries] Current map: {currentMap}, Next map: {nextMap}, Change in {mapChangeDelay}s");

            // Notify players
            PrintLocalizedToAll("matchzy.matchmsg.nextmap", nextMap, (int)mapChangeDelay);

            matchEndMapChangeTimer = AddTimer(
                mapChangeDelay,
                () =>
                {
                    // Reset match state FIRST, then change map - serialized to avoid race condition
                    ResetMatch(false);
                    if (kickPlayers)
                        KickPlayersWithNoMatch();

                    // Use the appropriate command based on map type
                    ChangeMapFromRotation(nextMap);

                    matchEndMapChangeTimer = null;
                }
            );
        }

        private void ChangeMapFromRotation(string mapName)
        {
            // Ensure demo is stopped before map change to prevent GOTV flush crash
            StopDemoAndAnnounce();

            // Prevent engine from racing us with its own map change
            Server.ExecuteCommand("mp_match_end_changelevel 0");
            Server.ExecuteCommand("mp_match_end_restart 0");
            Server.ExecuteCommand("mp_endmatch_votenextmap 0");
            KickAllBotsProtectCSTV();

            // Execute on next frame for engine state safety
            Server.NextFrame(() =>
            {
                // workshop/<id>, bare ids and known workshop names -> host_workshop_map,
                // collection maps -> ds_workshop_changelevel, stock maps -> changelevel.
                string? command = IsSafeMapName(mapName) ? BuildMapChangeCommand(mapName) : null;
                if (command == null)
                {
                    Log($"[ChangeMapFromRotation] WARNING: cannot load '{mapName}' (not a stock map, no workshop id or collection). Staying on the current map.");
                    return;
                }
                Log($"[ChangeMapFromRotation] {command}");
                Server.ExecuteCommand(command);
            });
        }

        public void HandlePlayoutConfig()
        {
            // A value set in the match config's "cvars" block wins over the mode defaults below;
            // e.g. "mp_overtime_enable": "0" for draws used to be overwritten with live.cfg's 1.
            bool fromMatchConfig(string cvar) => matchConfig.ChangedCvars.ContainsKey(cvar);

            if (isPlayOutEnabled || isPlayOutEnabled2)
            {
                if (!fromMatchConfig("mp_overtime_enable"))
                    Server.ExecuteCommand("mp_overtime_enable 0");
                if (!fromMatchConfig("mp_match_can_clinch"))
                    Server.ExecuteCommand("mp_match_can_clinch 0");
                Server.ExecuteCommand("mp_match_end_changelevel 0");
                Server.ExecuteCommand("mp_match_end_restart 0");
                Server.ExecuteCommand("mp_endmatch_votenextmap 0");
                return;
            }

            var absoluteCfgPath = Path.Join(Server.GameDirectory + "/csgo/cfg", LiveCfgPathForMode());
            string? matchCanClinch = GetConvarValueFromCFGFile(absoluteCfgPath, "mp_match_can_clinch");
            string? overtimeEnabled = GetConvarValueFromCFGFile(absoluteCfgPath, "mp_overtime_enable");
            if (!fromMatchConfig("mp_match_can_clinch"))
                Server.ExecuteCommand($"mp_match_can_clinch {matchCanClinch ?? "1"}");
            if (!fromMatchConfig("mp_overtime_enable"))
                Server.ExecuteCommand($"mp_overtime_enable {overtimeEnabled ?? "1"}");
        }
    }
}
