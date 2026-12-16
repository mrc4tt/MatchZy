using System.Collections.Generic;
using System.Globalization;

namespace MatchZy
{
    public enum PracticeDamageInfoMode
    {
        Detailed,
        Simple,
        Off,
    }

    // The practice damage line for hits on bots (.damageinfo), kept free of CounterStrikeSharp so
    // it can be unit tested (tests/MatchZy.Tests).
    public static class PracticeDamageInfoLogic
    {
        private const float UnitsToMeters = 0.0254f;

        public static PracticeDamageInfoMode Cycle(PracticeDamageInfoMode current) => current switch
        {
            PracticeDamageInfoMode.Detailed => PracticeDamageInfoMode.Simple,
            PracticeDamageInfoMode.Simple => PracticeDamageInfoMode.Off,
            _ => PracticeDamageInfoMode.Detailed,
        };

        public static bool TryParseMode(string? value, out PracticeDamageInfoMode mode)
        {
            switch (value?.Trim().ToLowerInvariant())
            {
                case "detailed":
                case "detail":
                case "full":
                    mode = PracticeDamageInfoMode.Detailed;
                    return true;
                case "simple":
                case "basic":
                case "short":
                    mode = PracticeDamageInfoMode.Simple;
                    return true;
                case "off":
                case "none":
                case "false":
                case "0":
                    mode = PracticeDamageInfoMode.Off;
                    return true;
                default:
                    mode = PracticeDamageInfoMode.Detailed;
                    return false;
            }
        }

        public static string ModeLabel(PracticeDamageInfoMode mode) => mode switch
        {
            PracticeDamageInfoMode.Simple => "simple",
            PracticeDamageInfoMode.Off => "off",
            _ => "detailed",
        };

        // The engine's hitgroup numbers (player_hurt "hitgroup"). 0 = generic (grenades, fire).
        public static string HitgroupName(int hitgroup) => hitgroup switch
        {
            1 => "head",
            2 => "chest",
            3 => "stomach",
            4 => "left arm",
            5 => "right arm",
            6 => "left leg",
            7 => "right leg",
            8 => "neck",
            10 => "gear",
            _ => "",
        };

        // "head, -12 armor, 14.2 m": the part that follows the damage line. Empty when there is
        // nothing to add.
        public static string FormatDetails(int hitgroup, int armorDamage, float? distanceUnits)
        {
            var parts = new List<string>(3);
            string name = HitgroupName(hitgroup);
            if (name != "")
                parts.Add(name);
            if (armorDamage > 0)
                parts.Add($"-{armorDamage} armor");
            if (distanceUnits is float units && float.IsFinite(units) && units >= 0f)
                parts.Add((units * UnitsToMeters).ToString("0.0", CultureInfo.InvariantCulture) + " m");
            return string.Join(", ", parts);
        }
    }
}
