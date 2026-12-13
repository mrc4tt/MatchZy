using System;
using System.Collections.Generic;
using System.Globalization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Timers;

namespace MatchZy
{
    // .countdown [seconds] - a clock that runs down in the middle of the screen, started by the
    // player's first step: for timing an execute against the round time. Without a number it is
    // the round time of the map type (mp_roundtime_defuse). .countdown again cancels it.
    public partial class MatchZy
    {
        private sealed class PracticeCountdown
        {
            public CounterStrikeSharp.API.Modules.Timers.Timer? Timer;
            public float Seconds;
            // Server.CurrentTime at the player's first step; negative until then.
            public float Started = -1f;
            // The centre line in the player's language with "{0}" left in for the clock: looked
            // up once, not ten times a second.
            public string CenterFormat = "{0}";
        }

        private const float CountdownMaxSeconds = 3600f;

        private readonly Dictionary<int, PracticeCountdown> practiceCountdowns = new();
        private readonly Dictionary<int, int> countdownLastTick = new();

        [ConsoleCommand("css_countdown", "Practice: a countdown that starts when you move (default: the round time)")]
        public void OnCountdownConsoleCommand(CCSPlayerController? player, CommandInfo command)
            => HandleCountdownCommand(player, command.ArgString);

        public void HandleCountdownCommand(CCSPlayerController? player, string arg)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !player!.UserId.HasValue)
                return;
            int uid = player.UserId.Value;
            // A server with "." as a CSS chat trigger runs both the chat dispatch and css_countdown
            // for one chat line: the second call would cancel what the first one started.
            if (countdownLastTick.TryGetValue(uid, out int tick) && tick == Server.TickCount)
                return;
            countdownLastTick[uid] = Server.TickCount;
            arg = (arg ?? "").Trim();
            // No number while one runs: cancel it.
            if (arg == "" && StopPracticeCountdown(uid))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.countdowncancelled"));
                return;
            }

            float seconds;
            if (arg == "")
            {
                float minutes = 0f;
                try { minutes = ConVar.Find("mp_roundtime_defuse")?.GetPrimitiveValue<float>() ?? 0f; }
                catch (Exception e) { Log($"[Countdown] mp_roundtime_defuse: {e.Message}"); }
                seconds = minutes > 0f ? minutes * 60f : 115f;
            }
            else if (!float.TryParse(arg, NumberStyles.Float, CultureInfo.InvariantCulture, out seconds) || seconds < 1f)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".countdown [seconds]"));
                return;
            }
            seconds = Math.Min(seconds, CountdownMaxSeconds);

            StopPracticeCountdown(uid);
            var owner = player;
            var state = new PracticeCountdown
            {
                Seconds = seconds,
                CenterFormat = Localizer.ForPlayer(player, "matchzy.px.countdowncenter", "{0}"),
            };
            state.Timer = AddTimer(0.1f, () => TickPracticeCountdown(owner, uid, state), TimerFlags.REPEAT | TimerFlags.STOP_ON_MAPCHANGE);
            practiceCountdowns[uid] = state;
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.countdownarmed", CountdownClock(seconds)));
        }

        private void TickPracticeCountdown(CCSPlayerController player, int uid, PracticeCountdown state)
        {
            // The userid can be handed to another player after a disconnect.
            if (!isPractice || !IsPlayerValid(player) || player.UserId != uid
                || !practiceCountdowns.TryGetValue(uid, out var current) || current != state)
            {
                state.Timer?.Kill();
                if (practiceCountdowns.TryGetValue(uid, out var other) && other == state)
                    practiceCountdowns.Remove(uid);
                return;
            }
            // The game clock, like the round timer it stands in for.
            float now = Server.CurrentTime;
            if (state.Started < 0f)
            {
                var velocity = player.PlayerPawn.Value?.AbsVelocity;
                if (velocity == null || velocity.X * velocity.X + velocity.Y * velocity.Y < 25f)
                    return;
                state.Started = now;
            }
            float left = state.Seconds - (now - state.Started);
            if (left <= 0f)
            {
                StopPracticeCountdown(uid);
                player.PrintToCenter(Localizer.ForPlayer(player, "matchzy.px.countdowndone"));
                PrintToPlayerChat(player, Localizer.ForPlayer(player, "matchzy.px.countdowndone"));
                return;
            }
            // An open menu owns the centre panel, and so does the .startround countdown.
            if (IsCenterMenuOpen(player) || startRoundPending)
                return;
            player.PrintToCenter(state.CenterFormat.Replace("{0}", CountdownClock(left)));
        }

        // 95.3 -> "1:35.3"
        private static string CountdownClock(float seconds)
        {
            int minutes = (int)(seconds / 60f);
            return string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds - minutes * 60f:00.0}");
        }

        private bool StopPracticeCountdown(int userId)
        {
            if (!practiceCountdowns.Remove(userId, out var state))
                return false;
            state.Timer?.Kill();
            return true;
        }

        // Every exit from practice mode.
        private void ClearPracticeCountdowns()
        {
            foreach (var state in practiceCountdowns.Values)
                state.Timer?.Kill();
            practiceCountdowns.Clear();
            countdownLastTick.Clear();
        }
    }
}
