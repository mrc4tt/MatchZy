using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Timers;

namespace MatchZy
{
    // .repeat <seconds> <command> - run one of the player's own commands again and again, for
    // example ".repeat 5 .throw" to have the last grenade thrown every five seconds while they
    // practise against it. One repeat per player; .stoprepeat ends it, and so do leaving practice
    // mode, a map change and a disconnect.
    //
    // Only the throw commands can be repeated. Anything else on a timer is a way to pester the
    // other players of a shared practice server (.rr every second) or to fill a file (.save).
    // The command runs as the player's own console command (css_<word>), so it passes the same
    // checks as when they type it. Only plain arguments are taken: nothing that could start a
    // second console command.
    public partial class MatchZy
    {
        // Two seconds: a smoke lives about 20 s, so one player keeps at most ten in the air.
        private const float RepeatMinSeconds = 2.0f;
        private const float RepeatMaxSeconds = 600.0f;

        private readonly Dictionary<int, CounterStrikeSharp.API.Modules.Timers.Timer> practiceRepeats = new();

        // Each has a css_ console command of the same name.
        private static readonly HashSet<string> RepeatableCommands = new(StringComparer.Ordinal)
        {
            "throw", "rethrow", "rt", "grt", "globalrethrow", "throwidx", "throwindex",
            "throwsmoke", "rethrowsmoke", "throwflash", "rethrowflash", "throwgrenade", "rethrowgrenade",
            "thrownade", "rethrownade", "throwmolotov", "rethrowmolotov", "throwdecoy", "rethrowdecoy",
        };
        private static readonly Regex RepeatArgs = new("^[0-9 ]*$", RegexOptions.Compiled);

        [ConsoleCommand("css_repeat", "Practice: repeat one of your commands every <seconds>")]
        public void OnRepeatConsoleCommand(CCSPlayerController? player, CommandInfo command)
            => HandleRepeatCommand(player, command.ArgString);

        public void HandleRepeatCommand(CCSPlayerController? player, string argString)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !player!.UserId.HasValue)
                return;
            string[] parts = (argString ?? "").Trim().Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            string word = parts.Length >= 2 ? parts[1].TrimStart('.', '!', '/').ToLowerInvariant() : "";
            if (word.StartsWith("css_", StringComparison.Ordinal))
                word = word.Substring(4);
            string args = parts.Length == 3 ? parts[2].Trim() : "";
            if (parts.Length < 2
                || !float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float seconds)
                || float.IsNaN(seconds) || !RepeatArgs.IsMatch(args))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".repeat <seconds> <command>"));
                return;
            }
            if (!RepeatableCommands.Contains(word))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.repeatnotallowed"));
                return;
            }
            seconds = Math.Clamp(seconds, RepeatMinSeconds, RepeatMaxSeconds);

            int uid = player.UserId.Value;
            StopPracticeRepeat(uid);
            string console = args == "" ? $"css_{word}" : $"css_{word} {args}";
            var owner = player;
            void Run()
            {
                // The userid can be handed to another player after a disconnect.
                if (!isPractice || !IsPlayerValid(owner) || owner.UserId != uid)
                {
                    StopPracticeRepeat(uid);
                    return;
                }
                owner.ExecuteClientCommandFromServer(console);
            }
            practiceRepeats[uid] = AddTimer(seconds, Run, TimerFlags.REPEAT | TimerFlags.STOP_ON_MAPCHANGE);
            // Once right away (next frame: the command may teleport or throw).
            Server.NextFrame(() => { if (practiceRepeats.ContainsKey(uid)) Run(); });
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.repeatstarted",
                "." + (args == "" ? word : word + " " + args), seconds.ToString("0.##", CultureInfo.InvariantCulture)));
        }

        [ConsoleCommand("css_stoprepeat", "Practice: stop your .repeat")]
        public void OnStopRepeatCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !player!.UserId.HasValue)
                return;
            bool stopped = StopPracticeRepeat(player.UserId.Value);
            ReplyToUserCommand(player, Localizer.ForPlayer(player, stopped ? "matchzy.px.repeatstopped" : "matchzy.px.repeatnone"));
        }

        private bool StopPracticeRepeat(int userId)
        {
            if (!practiceRepeats.Remove(userId, out var timer))
                return false;
            timer.Kill();
            return true;
        }

        // Every exit from practice mode.
        private void ClearPracticeRepeats()
        {
            foreach (var timer in practiceRepeats.Values)
                timer.Kill();
            practiceRepeats.Clear();
        }

        [ConsoleCommand("css_forward", "Teleports one grenade newer in your thrown history (after .back)")]
        public void OnForwardCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player) || player == null || !player.UserId.HasValue || !CanPracticeTeleport(player))
                return;
            int userId = player.UserId.Value;
            if (!lastGrenadesData.TryGetValue(userId, out var history) || history.Count <= 0)
            {
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.nothrownnades"));
                return;
            }
            int count = history.Count;
            // No .back before it: the newest grenade, same as .last.
            int cursor = lastGrenadeBackCursor.TryGetValue(userId, out int at) ? at + 1 : count - 1;
            if (cursor >= count)
            {
                lastGrenadeBackCursor[userId] = count - 1;
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.forwardatnewest"));
                return;
            }
            lastGrenadeBackCursor[userId] = cursor;
            history[cursor].LoadPosition(player);
            PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.pm.tptogrenade", $"{cursor + 1}/{count}"));
        }
    }
}
