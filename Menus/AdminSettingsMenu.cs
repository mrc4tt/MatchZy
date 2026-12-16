using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Translations;
using CS2MenuManager.API.Class;
using CS2MenuManager.API.Menu;

namespace MatchZy
{
    public partial class MatchZy
    {
        // .ma -> Settings: the on/off settings an admin changes most, each with its current value.
        // A click flips it and draws the menu again with the new value. These are the same runtime
        // values the chat commands and convars set: nothing is written to config.cfg, so a server
        // restart brings the configured defaults back.
        private void OpenAdminSettingsMenu(CCSPlayerController player, WasdMenu parent)
        {
            if (!AdminMenuAllowed(player))
                return;
            var menu = new WasdMenu(M(player, "matchzy.menu.title.settings"), this) { PrevMenu = parent };

            void Toggle(string nameKey, bool value, Action<CCSPlayerController> flip)
            {
                string label = $"{M(player, nameKey)}: {M(player, value ? "matchzy.menu.on" : "matchzy.menu.off")}";
                menu.AddItem(label, (p, _) =>
                {
                    if (!AdminMenuAllowed(p))
                        return;
                    try
                    {
                        flip(p);
                    }
                    catch (Exception e)
                    {
                        Log($"[AdminMenu FATAL] {nameKey}: {e.Message}");
                    }
                    OpenAdminSettingsMenu(p, parent);
                });
            }

            // A value with no command of its own: flip it and tell the admin.
            Action<CCSPlayerController> Plain(string nameKey, Func<bool> get, Action<bool> set) => p =>
            {
                bool value = !get();
                set(value);
                Log($"[AdminMenu] {p.PlayerName} set {nameKey} = {value}");
                PrintToPlayerChat(p, Localizer.ForPlayer(p, "matchzy.admin.setting", M(p, nameKey),
                    Localizer.ForPlayer(p, value ? "matchzy.cc.enabled" : "matchzy.cc.disabled")));
            };

            Toggle("matchzy.menu.set.knife", isKnifeRequired, p => OnKnifeCommand(p, null));
            Toggle("matchzy.menu.set.playout", isPlayOutEnabled, p =>
            {
                // Overtime and clinch are fixed once the match runs (see OnScrimCommand).
                if (matchStarted)
                {
                    ReplyToUserCommand(p, Localizer.ForPlayer(p, "matchzy.admin.lockedafterstart"));
                    return;
                }
                Plain("matchzy.menu.set.playout", () => isPlayOutEnabled, v => isPlayOutEnabled = v)(p);
                HandlePlayoutConfig();
            });
            Toggle("matchzy.menu.set.whitelist", isWhitelistRequired, p => OnWLCommand(p, null));
            Toggle("matchzy.menu.set.ffire", friendlyFireGrenadesOnly || (friendlyFireOverride ?? CfgFriendlyFireDefault()),
                p => HandleFriendlyFireCommand(p, ""));
            Toggle("matchzy.menu.set.allchat", !allChatMuted, p => HandleAllChatCommand(p, ""));
            Toggle("matchzy.menu.set.autopause", autoPauseEnabled.Value, p => OnAutoPauseCommand(p, null!));
            Toggle("matchzy.menu.set.techpause", techPauseEnabled.Value,
                Plain("matchzy.menu.set.techpause", () => techPauseEnabled.Value, v => techPauseEnabled.Value = v));
            Toggle("matchzy.menu.set.stop", isStopCommandAvailable,
                Plain("matchzy.menu.set.stop", () => isStopCommandAvailable, v => isStopCommandAvailable = v));
            Toggle("matchzy.menu.set.coach", coachEnabled.Value,
                Plain("matchzy.menu.set.coach", () => coachEnabled.Value, v => coachEnabled.Value = v));
            Toggle("matchzy.menu.set.sidevote", knifeSideVote.Value,
                Plain("matchzy.menu.set.sidevote", () => knifeSideVote.Value, v => knifeSideVote.Value = v));
            Toggle("matchzy.menu.set.shortstart", readyShortStartLoaded.Value,
                Plain("matchzy.menu.set.shortstart", () => readyShortStartLoaded.Value, v => readyShortStartLoaded.Value = v));
            menu.AddItem(M(player, "matchzy.menu.item.savesettings"), (p, _) =>
                OpenAdminConfirmMenu(p, menu, M(p, "matchzy.menu.item.savesettings"), AdminSaveSettingsToConfig));
            menu.Display(player, 0);
        }

        // Writes the current value of the settings above that have a convar into config.cfg, so
        // they are the server's defaults after a restart too. Friendly fire and all chat have no
        // convar (the mode cfgs / a vote decide them) and are left out.
        private void AdminSaveSettingsToConfig(CCSPlayerController admin)
        {
            if (!AdminMenuAllowed(admin))
                return;
            static string B(bool value) => value ? "true" : "false";
            var values = new List<KeyValuePair<string, string>>
            {
                new("matchzy_knife_enabled_default", B(isKnifeRequired)),
                new("matchzy_playout_enabled_default", B(isPlayOutEnabled)),
                new("matchzy_whitelist_enabled_default", B(isWhitelistRequired)),
                new("matchzy_autopause_enabled", B(autoPauseEnabled.Value)),
                new("matchzy_enable_tech_pause", B(techPauseEnabled.Value)),
                new("matchzy_stop_command_available", B(isStopCommandAvailable)),
                new("matchzy_coach_enabled", B(coachEnabled.Value)),
                new("matchzy_knife_side_vote", B(knifeSideVote.Value)),
                new("matchzy_ready_short_start_loaded", B(readyShortStartLoaded.Value)),
            };
            string path = Path.Combine(MatchZyCfgDir, ConfigFiles.Paths.Config);
            try
            {
                string content = File.Exists(path) ? File.ReadAllText(path) : "";
                File.WriteAllText(path, CfgValueLogic.SetValues(content, values));
                // The value a match reset goes back to.
                knifeEnabledDefault = isKnifeRequired;
                Log($"[AdminMenu] {admin.PlayerName} saved the settings to {path}");
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.settingssaved"));
            }
            catch (Exception e)
            {
                Log($"[AdminMenu] Could not write {path}: {e.Message}");
                ReplyToUserCommand(admin, Localizer.ForPlayer(admin, "matchzy.admin.settingssavefailed", e.Message));
            }
        }
    }
}
