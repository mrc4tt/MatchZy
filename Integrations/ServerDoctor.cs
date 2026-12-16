using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Memory;

namespace MatchZy
{
    public partial class MatchZy
    {
        private enum DoctorLevel
        {
            Ok,
            Warn,
            Fail,
        }

        // One check result. The text is English on purpose: it names launch options, files and
        // convars, and it is what a server owner pastes into a support request.
        private readonly record struct DoctorCheck(DoctorLevel Level, string Text);

        // matchzy_doctor / .doctor: checks the server setup MatchZy depends on (launch options, CSTV,
        // gamedata, config files, the optional menu plugin, the database) and prints one line per
        // check. Most "the match does not restore / record / open a menu" reports come down to one
        // of these.
        [ConsoleCommand("matchzy_doctor", "Checks the server setup MatchZy depends on")]
        [ConsoleCommand("css_doctor", "Checks the server setup MatchZy depends on (admin)")]
        public void OnDoctorCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!IsPlayerAdmin(player, "css_doctor", "@css/config"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            List<DoctorCheck> checks;
            try
            {
                checks = RunDoctorChecks(scanSignatures: true);
            }
            catch (Exception e)
            {
                Log($"[Doctor FATAL] {e.Message}");
                return;
            }

            int fails = checks.Count(c => c.Level == DoctorLevel.Fail);
            int warns = checks.Count(c => c.Level == DoctorLevel.Warn);
            Action<string> reply = AdminReply(player, command);

            if (player == null)
            {
                foreach (var check in checks)
                    reply(DoctorConsoleLine(check));
                reply(fails + warns == 0 ? "Server check: no problems found." : $"Server check: {fails} problem(s), {warns} warning(s).");
                reply("Database: checking, the result follows in the server log.");
            }
            else
            {
                // Chat shows what needs attention; the full list goes to the player's console.
                foreach (var check in checks)
                {
                    player.PrintToConsole($"[MatchZy] {DoctorConsoleLine(check)}");
                    if (check.Level != DoctorLevel.Ok)
                        reply($"{(check.Level == DoctorLevel.Fail ? ChatColorRed : ChatColorYellow)}{check.Text}");
                }
                reply(fails + warns == 0
                    ? Localizer.ForPlayer(player, "matchzy.doctor.summaryok")
                    : Localizer.ForPlayer(player, "matchzy.doctor.summarybad", fails, warns));
                reply(Localizer.ForPlayer(player, "matchzy.doctor.seeconsole"));
            }

            // The database is checked off the game thread: a MySQL server that does not answer would
            // freeze the server for the connect timeout.
            Task.Run(async () =>
            {
                string? error = await database.CheckConnectionAsync();
                string type = database.databaseType.ToString();
                Server.NextFrame(() =>
                {
                    var check = error == null
                        ? new DoctorCheck(DoctorLevel.Ok, $"Database ({type}) answers.")
                        : new DoctorCheck(DoctorLevel.Fail, $"Database ({type}) does not answer: {error}");
                    Log($"[Doctor] {DoctorConsoleLine(check)}");
                    if (player == null || !IsPlayerValid(player))
                        return;
                    player.PrintToConsole($"[MatchZy] {DoctorConsoleLine(check)}");
                    if (check.Level != DoctorLevel.Ok)
                        PrintToPlayerChat(player, $"{ChatColorRed}{check.Text}");
                });
            });
        }

        private static readonly string ChatColorRed = $"{CounterStrikeSharp.API.Modules.Utils.ChatColors.Red}";
        private static readonly string ChatColorYellow = $"{CounterStrikeSharp.API.Modules.Utils.ChatColors.Yellow}";

        private static string DoctorConsoleLine(DoctorCheck check)
        {
            string tag = check.Level switch
            {
                DoctorLevel.Ok => "[ OK ]",
                DoctorLevel.Warn => "[WARN]",
                _ => "[FAIL]",
            };
            return $"{tag} {check.Text}";
        }

        // Game thread only (convars, game directory, signature scan). scanSignatures is off for the
        // .status problem count: a scan of the server binary per signature is too much to repeat
        // every time someone opens the status.
        private List<DoctorCheck> RunDoctorChecks(bool scanSignatures)
        {
            var checks = new List<DoctorCheck>();
            void Ok(string text) => checks.Add(new DoctorCheck(DoctorLevel.Ok, text));
            void Warn(string text) => checks.Add(new DoctorCheck(DoctorLevel.Warn, text));
            void Fail(string text) => checks.Add(new DoctorCheck(DoctorLevel.Fail, text));

            // Round backups.
            if (RoundBackupFilesAllowed())
                Ok("Launch option -allow_round_backup_files is set.");
            else
                Fail("Launch option -allow_round_backup_files is missing: CS2 writes no round backups, so .restore, .stop and crash recovery cannot work.");

            // CSTV / demos.
            if (HasLaunchOption("-nohltv"))
            {
                Warn("Server was started with -nohltv: no demo is recorded.");
            }
            else
            {
                ConVar? tvEnable = ConVar.Find("tv_enable");
                if (tvEnable == null || tvEnable.GetPrimitiveValue<bool>())
                    Ok("CSTV is on (tv_enable 1): demos can be recorded.");
                else
                    Warn("tv_enable is 0: no demo is recorded. Set tv_enable 1 in server.cfg or as +tv_enable 1.");
            }

            // Config files.
            string cfgDir = MatchZyCfgDir;
            var missingCfgs = new[] { ConfigFiles.Paths.Config, ConfigFiles.Paths.Live, ConfigFiles.Paths.Warmup, ConfigFiles.Paths.Knife, ConfigFiles.Paths.Practice }
                .Where(name => !File.Exists(Path.Combine(cfgDir, name)))
                .ToList();
            if (missingCfgs.Count == 0)
                Ok($"Config files found in {cfgDir}.");
            else
                Warn($"Missing in {cfgDir}: {string.Join(", ", missingCfgs)}. Copy them from the release zip.");

            if (mapRotationList.Count > 0)
                Ok($"Map list has {mapRotationList.Count} maps.");
            else
                Warn("The map list is empty: .matchsetup and the map rotation have no maps.");

            // Admins.
            if (everyoneIsAdmin.Value)
                Warn("matchzy_everyone_is_admin is true: every player can run admin commands.");
            else if (loadedAdmins.Count > 0)
                Ok($"MatchZy admins.json lists {loadedAdmins.Count} admin(s).");
            else
                Ok("MatchZy admins.json lists no admins (CounterStrikeSharp admins still apply).");

            // Optional menu plugin.
            if (IsMenuManagerInstalled())
                Ok("CS2MenuManager is installed: in-game menus work.");
            else
                // Optional add-on: not a warning, so a server without it reports a clean check.
                Ok("CS2MenuManager is not installed (optional): the .ma, .matchsetup, .nades and .strats menus are off, the commands still work.");

            // Gamedata.
            DoctorGamedataChecks(checks, scanSignatures);

            // Events.
            string eventsUrl = !string.IsNullOrWhiteSpace(matchConfig.RemoteLogURL) ? matchConfig.RemoteLogURL : defaultRemoteLogURL;
            Ok(string.IsNullOrWhiteSpace(eventsUrl)
                ? "No events URL is set (matchzy_remote_log_url): events are not sent anywhere."
                : "An events URL is set (matchzy_remote_log_url). Send a test with matchzy_test_event.");

            return checks;
        }

        // Every signature in gamedata/matchzy.json is looked up in the running server binary. A
        // signature that is not found means the feature behind it is off until the gamedata is
        // updated for this CS2 build.
        private void DoctorGamedataChecks(List<DoctorCheck> checks, bool scanSignatures)
        {
            string? path = MzGameData.FilePath;
            if (path == null || !File.Exists(path))
            {
                checks.Add(new DoctorCheck(DoctorLevel.Fail,
                    "gamedata/matchzy.json is missing (addons/counterstrikesharp/gamedata): team switches, grenade rethrow and coach voice fall back or stop working."));
                return;
            }
            if (!scanSignatures)
                return;

            string platform = OperatingSystem.IsWindows() ? "windows" : "linux";
            var notFound = new List<string>();
            int total = 0;
            try
            {
                using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(path));
                foreach (JsonProperty entry in doc.RootElement.EnumerateObject())
                {
                    if (entry.Value.ValueKind != JsonValueKind.Object
                        || !entry.Value.TryGetProperty("signatures", out JsonElement sigs)
                        || !sigs.TryGetProperty(platform, out JsonElement sigEl)
                        || sigEl.ValueKind != JsonValueKind.String)
                        continue;
                    string sig = sigEl.GetString() ?? "";
                    if (sig == "")
                        continue;
                    total++;
                    nint found = 0;
                    try
                    {
                        found = NativeAPI.FindSignature(Addresses.ServerPath, sig);
                    }
                    catch (Exception)
                    {
                        found = 0;
                    }
                    if (found == 0)
                        notFound.Add(entry.Name);
                }
            }
            catch (Exception e)
            {
                checks.Add(new DoctorCheck(DoctorLevel.Fail, $"gamedata/matchzy.json cannot be read: {e.Message}"));
                return;
            }

            if (notFound.Count == 0)
                checks.Add(new DoctorCheck(DoctorLevel.Ok, $"Gamedata: all {total} signatures found in this CS2 build."));
            else
                checks.Add(new DoctorCheck(DoctorLevel.Warn,
                    $"Gamedata: {notFound.Count} of {total} signatures not found in this CS2 build ({string.Join(", ", notFound)}). Update MatchZy / gamedata/matchzy.json and restart the server."));
        }

        // Once after Load: a single log line when the setup has problems, so the owner sees it in
        // the server console without knowing the command exists.
        private void LogDoctorSummaryOnce()
        {
            try
            {
                var checks = RunDoctorChecks(scanSignatures: true);
                int fails = checks.Count(c => c.Level == DoctorLevel.Fail);
                int warns = checks.Count(c => c.Level == DoctorLevel.Warn);
                if (fails + warns > 0)
                    Log($"[Doctor] Server check: {fails} problem(s), {warns} warning(s). Type matchzy_doctor in the server console for the list.");
            }
            catch (Exception e)
            {
                Log($"[Doctor] startup check failed: {e.Message}");
            }
        }
    }
}
