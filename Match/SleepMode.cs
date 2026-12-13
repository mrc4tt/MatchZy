using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;

namespace MatchZy
{
    public partial class MatchZy
    {
        public string sleepCfgPath => MatchZyCfgRel("sleep.cfg");

        public void StartSleepMode()
        {
            if (matchStarted)
                return;
            // See StartPracticeMode: a queued restore does not survive a switch to sleep.
            isRoundRestorePending = false;
            pendingRestoreFileName = "";
            isSleep = true;

            // From practice mode or a dry run: undo what prac.cfg set and no other cfg resets
            // (infinite ammo, default grenades, cheats, frozen bots). With a sleep.cfg on the
            // server this was skipped, so players kept their grenades and infinite ammo in sleep
            // mode. Queued before sleep.cfg, so the cfg has the last word.
            if (isPractice || isDryRun)
                EndPracticeMode();

            ResetAllPlayerPracticeSettings(enteringPractice: false);
            CleanupAllCollisionTimers();

            isPractice = false;
            isDryRun = false;
            isWarmup = false;
            readyAvailable = false;
            matchStarted = false;
            matchStartInProgress = false;
            isSideSelectionPhase = false;
            isMatchLive = false;

            readyStatusHintTimer?.Kill();
            readyStatusHintTimer = null;

            var absolutePath = Path.Join(Server.GameDirectory + "/csgo/cfg", sleepCfgPath);

            if (File.Exists(Path.Join(Server.GameDirectory + "/csgo/cfg", sleepCfgPath)))
            {
                ExecModeCfg(sleepCfgPath);
            }
            else
            {
                CleanupAllCollisionTimers();
                ExecUnpracCommands();
                Server.ExecuteCommand("""exec gamemode_competitive.cfg;""");
            }

            Log($"[StartSleepMode] MatchZy disabled!");
        }

        [ConsoleCommand("css_sleep", "Starts sleep mode")]
        public void OnSleepCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (DeferExternalModeCall(player, command, () => OnSleepCommand(null, null)))
                return;
            if (!IsPlayerAdmin(player, "css_sleep", "@css/map", "@custom/prac"))
            {
                SendPlayerNotAdminMessage(player);
                return;
            }

            if (matchStarted)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.sleep.sleepwhenmatchstared"));
                return;
            }

            SetExplicitMode(0);
            StartSleepMode();
        }
    }
}
