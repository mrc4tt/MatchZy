using System;
using System.Collections.Generic;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;

namespace MatchZy
{
    // .damageinfo: how much the practice damage line for a hit on a bot says. detailed = damage,
    // health, hitgroup, armor damage and distance; simple = damage and health; off = nothing.
    // Per player; matchzy_practice_damage_chat is what a player has until they choose.
    public partial class MatchZy
    {
        private readonly Dictionary<int, PracticeDamageInfoMode> practiceDamageInfoOverrides = new();

        [ConsoleCommand("css_damageinfo", "Practice: what the damage line for a hit on a bot shows: css_damageinfo [detailed|simple|off]")]
        public void OnDamageInfoCommand(CCSPlayerController? player, CommandInfo? command)
            => HandleDamageInfoCommand(player, command?.ArgString ?? "");

        private void HandleDamageInfoCommand(CCSPlayerController? player, string arg)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !player!.UserId.HasValue)
                return;

            PracticeDamageInfoMode mode;
            if (string.IsNullOrWhiteSpace(arg))
            {
                mode = PracticeDamageInfoLogic.Cycle(PracticeDamageInfoModeOf(player));
            }
            else if (!PracticeDamageInfoLogic.TryParseMode(arg, out mode))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.cc.usage", ".damageinfo [detailed|simple|off]"));
                return;
            }

            practiceDamageInfoOverrides[player.UserId.Value] = mode;
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.damageinfo", PracticeDamageInfoLogic.ModeLabel(mode)));
        }

        private void ResetPracticeDamageInfo() => practiceDamageInfoOverrides.Clear();

        private PracticeDamageInfoMode PracticeDamageInfoModeOf(CCSPlayerController player)
        {
            if (player.UserId.HasValue && practiceDamageInfoOverrides.TryGetValue(player.UserId.Value, out var mode))
                return mode;
            return PracticeDamageInfoLogic.TryParseMode(practiceDamageChat.Value, out var fromConvar) ? fromConvar : PracticeDamageInfoMode.Detailed;
        }

        // Called from the player_hurt handler for a human's hit on a practice bot.
        private void PrintPracticeBotDamage(CCSPlayerController attacker, CCSPlayerController victim, EventPlayerHurt @event)
        {
            var mode = PracticeDamageInfoModeOf(attacker);
            if (mode == PracticeDamageInfoMode.Off)
                return;

            string line = Localizer.ForPlayer(attacker, "matchzy.pracc.damage", @event.DmgHealth, victim.PlayerName, @event.Health);
            if (mode == PracticeDamageInfoMode.Detailed)
            {
                float? distance = null;
                var from = attacker.PlayerPawn.Value?.AbsOrigin;
                var to = victim.PlayerPawn.Value?.AbsOrigin;
                if (from != null && to != null)
                {
                    float dx = to.X - from.X, dy = to.Y - from.Y, dz = to.Z - from.Z;
                    distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                }
                string details = PracticeDamageInfoLogic.FormatDetails(@event.Hitgroup, @event.DmgArmor, distance);
                if (details != "")
                    line += $" [{details}]";
            }
            PrintToPlayerChat(attacker, line);
        }
    }
}
