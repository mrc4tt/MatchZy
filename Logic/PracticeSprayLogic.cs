using System;
using System.Collections.Generic;
using System.Globalization;

namespace MatchZy
{
    // One spray on a bot (.spray): the shots fired until the gun has been quiet for a moment, and
    // the hits of those shots. Kept free of CounterStrikeSharp so it can be unit tested.
    public sealed class PracticeSprayBurst
    {
        public string WeaponName { get; private set; } = "";
        public int ShotsFired { get; private set; }
        public int ShotsHit { get; private set; }
        public int TotalDamage { get; private set; }
        public int HeadHits { get; private set; }
        public int ChestHits { get; private set; }
        public int StomachHits { get; private set; }
        public int LimbHits { get; private set; }
        public long FirstShotMs { get; private set; }
        public long LastShotMs { get; private set; }
        public long? KillMs { get; private set; }

        public void RecordShot(string weapon, long nowMs)
        {
            WeaponName = PracticeSprayLogic.NormalizeWeaponName(weapon);
            if (ShotsFired == 0)
                FirstShotMs = nowMs;
            ShotsFired++;
            LastShotMs = nowMs;
        }

        public void RecordHit(int damage, int hitgroup, int remainingHealth, long nowMs)
        {
            ShotsHit++;
            TotalDamage += Math.Max(0, damage);
            switch (hitgroup)
            {
                case 1:
                case 8:
                    HeadHits++;
                    break;
                case 2:
                    ChestHits++;
                    break;
                case 3:
                    StomachHits++;
                    break;
                case 4:
                case 5:
                case 6:
                case 7:
                    LimbHits++;
                    break;
            }
            if (remainingHealth <= 0 && KillMs == null)
                KillMs = nowMs;
        }

        // First shot to the killing hit. Null when the bot survived the spray.
        public int? TimeToKillMs() => KillMs is long kill ? (int)Math.Max(0, kill - FirstShotMs) : null;
    }

    public static class PracticeSprayLogic
    {
        private static readonly HashSet<string> NotAGun = new(StringComparer.Ordinal)
        {
            "hegrenade", "flashbang", "smokegrenade", "molotov", "incgrenade", "decoy", "c4", "planted_c4",
            "healthshot", "tagrenade", "breachcharge", "bumpmine", "shield", "snowball", "taser", "inferno",
        };

        // weapon_fire says "weapon_ak47", player_hurt says "ak47".
        public static string NormalizeWeaponName(string? weapon)
        {
            string name = (weapon ?? "").Trim().ToLowerInvariant();
            return name.StartsWith("weapon_", StringComparison.Ordinal) ? name["weapon_".Length..] : name;
        }

        public static bool IsTrackableGun(string? weapon)
        {
            string name = NormalizeWeaponName(weapon);
            if (name == "" || name.Contains("knife", StringComparison.Ordinal) || name.Contains("bayonet", StringComparison.Ordinal))
                return false;
            return !NotAGun.Contains(name);
        }

        // "ak47: 12/30 hits (40%) | 412 dmg | HS 2, chest 7, stomach 2, limbs 1 | kill in 840 ms".
        // Empty when no shot of the spray hit. A shotgun's pellets and a bullet through two bots
        // give more hits than shots: the shots are then counted as the hits.
        public static string FormatSummary(PracticeSprayBurst burst)
        {
            if (burst.ShotsHit <= 0)
                return "";

            int fired = Math.Max(burst.ShotsFired, burst.ShotsHit);
            int accuracy = (int)Math.Round(100.0 * burst.ShotsHit / fired);
            string gun = burst.WeaponName == "" ? "gun" : burst.WeaponName;
            string summary = string.Create(CultureInfo.InvariantCulture,
                $"{gun}: {burst.ShotsHit}/{fired} hits ({accuracy}%) | {burst.TotalDamage} dmg");

            var where = new List<string>(4);
            if (burst.HeadHits > 0)
                where.Add($"HS {burst.HeadHits}");
            if (burst.ChestHits > 0)
                where.Add($"chest {burst.ChestHits}");
            if (burst.StomachHits > 0)
                where.Add($"stomach {burst.StomachHits}");
            if (burst.LimbHits > 0)
                where.Add($"limbs {burst.LimbHits}");
            if (where.Count > 0)
                summary += " | " + string.Join(", ", where);

            if (burst.TimeToKillMs() is int ttk)
                summary += string.Create(CultureInfo.InvariantCulture, $" | kill in {ttk} ms");
            return summary;
        }
    }
}
