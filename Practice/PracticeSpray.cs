using System;
using System.Collections.Generic;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;

namespace MatchZy
{
    // .spray / .recoil: after each spray on a practice bot, one chat line with hits out of shots,
    // damage, where the hits landed and the time to kill. Per player, off until turned on
    // (matchzy_practice_spray_default).
    public partial class MatchZy
    {
        // A spray is over when the gun has been quiet this long.
        private const float SprayIdleSeconds = 0.65f;

        private readonly Dictionary<int, bool> practiceSprayOverrides = new();
        private readonly Dictionary<int, PracticeSprayBurst> practiceSprayBursts = new();
        // Players with a flush timer running: one timer per spray, not one per shot.
        private readonly HashSet<int> practiceSprayFlushPending = new();

        private void RegisterPracticeSpray()
        {
            RegisterEventHandler<EventWeaponFire>(OnPracticeSprayWeaponFire);
        }

        [ConsoleCommand("css_spray", "Practice: a summary line after each spray on a bot (hits, damage, hitgroups, time to kill)")]
        [ConsoleCommand("css_recoil", "Practice: a summary line after each spray on a bot (hits, damage, hitgroups, time to kill)")]
        public void OnSprayCommand(CCSPlayerController? player, CommandInfo? command)
            => HandleSprayToggle(player);

        private void HandleSprayToggle(CCSPlayerController? player)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !player!.UserId.HasValue)
                return;

            int userId = player.UserId.Value;
            bool on = !IsPracticeSprayOn(userId);
            practiceSprayOverrides[userId] = on;
            if (!on)
                practiceSprayBursts.Remove(userId);
            ReplyToUserCommand(player, Localizer.ForPlayer(player, on ? "matchzy.px.sprayon" : "matchzy.px.sprayoff"));
        }

        private bool IsPracticeSprayOn(int userId)
            => practiceSprayOverrides.TryGetValue(userId, out bool on) ? on : practiceSprayDefault.Value;

        private void ResetPracticeSpray()
        {
            practiceSprayOverrides.Clear();
            practiceSprayBursts.Clear();
            practiceSprayFlushPending.Clear();
        }

        private void ForgetPracticeSprayPlayer(int userId)
        {
            practiceSprayOverrides.Remove(userId);
            practiceSprayBursts.Remove(userId);
        }

        private HookResult OnPracticeSprayWeaponFire(EventWeaponFire @event, GameEventInfo info)
        {
            // weapon_fire comes for every shot on the server: out at once unless someone uses it.
            if (!isPractice || (practiceSprayOverrides.Count == 0 && !practiceSprayDefault.Value))
                return HookResult.Continue;
            try
            {
                var player = @event.Userid;
                if (player == null || !player.IsValid || player.IsBot || !player.UserId.HasValue)
                    return HookResult.Continue;
                int userId = player.UserId.Value;
                if (!IsPracticeSprayOn(userId) || !PracticeSprayLogic.IsTrackableGun(@event.Weapon))
                    return HookResult.Continue;

                // Another gun: the spray with the old one is over.
                string weapon = PracticeSprayLogic.NormalizeWeaponName(@event.Weapon);
                if (practiceSprayBursts.TryGetValue(userId, out var burst) && burst.WeaponName != weapon)
                {
                    FlushPracticeSpray(userId);
                    burst = null;
                }
                if (burst == null)
                    practiceSprayBursts[userId] = burst = new PracticeSprayBurst();
                burst.RecordShot(weapon, Environment.TickCount64);
                SchedulePracticeSprayFlush(userId, SprayIdleSeconds);
            }
            catch (Exception e)
            {
                Log($"[EventWeaponFire FATAL] {e.Message}");
            }
            return HookResult.Continue;
        }

        // Called from the player_hurt handler for a human's hit on a practice bot.
        private void OnPracticeSprayBotHurt(CCSPlayerController attacker, EventPlayerHurt @event)
        {
            if (!attacker.UserId.HasValue)
                return;
            int userId = attacker.UserId.Value;
            if (!IsPracticeSprayOn(userId) || !PracticeSprayLogic.IsTrackableGun(@event.Weapon))
                return;

            long now = Environment.TickCount64;
            if (!practiceSprayBursts.TryGetValue(userId, out var burst))
            {
                // A hit without its weapon_fire (turned on in the middle of a spray).
                practiceSprayBursts[userId] = burst = new PracticeSprayBurst();
                burst.RecordShot(@event.Weapon, now);
                SchedulePracticeSprayFlush(userId, SprayIdleSeconds);
            }
            burst.RecordHit(@event.DmgHealth, @event.Hitgroup, @event.Health, now);
        }

        // The timer holds the user id only and looks the player up again when it fires.
        private void SchedulePracticeSprayFlush(int userId, float delay)
        {
            if (!practiceSprayFlushPending.Add(userId))
                return;
            AddTimer(delay, () =>
            {
                practiceSprayFlushPending.Remove(userId);
                if (!isPractice || !practiceSprayBursts.TryGetValue(userId, out var burst))
                    return;
                float quiet = (Environment.TickCount64 - burst.LastShotMs) / 1000f;
                if (quiet < SprayIdleSeconds)
                    SchedulePracticeSprayFlush(userId, Math.Max(0.05f, SprayIdleSeconds - quiet));
                else
                    FlushPracticeSpray(userId);
            });
        }

        private void FlushPracticeSpray(int userId)
        {
            if (!practiceSprayBursts.Remove(userId, out var burst))
                return;
            string summary = PracticeSprayLogic.FormatSummary(burst);
            if (summary == "")
                return;
            var player = Utilities.GetPlayerFromUserid(userId);
            if (!IsPlayerValid(player) || player!.IsBot)
                return;
            PrintToPlayerChat(player, $"{Localizer.ForPlayer(player, "matchzy.px.spraylabel")} {summary}");
        }
    }
}
