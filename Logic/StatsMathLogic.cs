using System;

namespace MatchZy
{
    // Derived player stats (ADR, percentages, rating) and the buy type of a team's round. Shared by
    // the stats events and the stats JSON so both report the same numbers.
    public static class StatsMathLogic
    {
        public const string BuyPistol = "pistol";
        public const string BuyEco = "eco";
        public const string BuyForce = "force";
        public const string BuyFull = "full";

        // Average equipment value per player (dollars) below which a round is an eco, and from which
        // it is a full buy. A rifle with armor is about 3700; pistol and armor is under 1500.
        public const int EcoBelow = 1500;
        public const int FullFrom = 3700;

        /// <summary>Average damage per round, one decimal.</summary>
        public static double Adr(int damage, int rounds)
        {
            return rounds > 0 ? Math.Round((double)damage / rounds, 1) : 0;
        }

        /// <summary>part / whole as a percentage with one decimal, 0 when whole is 0.</summary>
        public static double Percent(int part, int whole)
        {
            return whole > 0 ? Math.Round((double)part / whole * 100, 1) : 0;
        }

        /// <summary>
        /// Simplified HLTV 2.0 rating, two decimals, clamped to 0..3:
        /// 0.0073*KAST% + 0.3591*KPR - 0.5329*DPR + 0.2372*Impact + 0.0032*ADR + 0.1587, where
        /// Impact is approximated from kills per round and the 3k/4k/5k rounds.
        /// </summary>
        public static double Rating(int kills, int deaths, int damage, double kastPercent, int kills3, int kills4, int kills5, int rounds)
        {
            double kpr = rounds > 0 ? (double)kills / rounds : 0;
            double dpr = rounds > 0 ? (double)deaths / rounds : 0;
            double adr = rounds > 0 ? (double)damage / rounds : 0;
            double impact = kpr * 0.5 + (kills5 * 0.5 + kills4 * 0.3 + kills3 * 0.2) / Math.Max(1, rounds);
            double rating = 0.0073 * kastPercent + 0.3591 * kpr - 0.5329 * dpr + 0.2372 * impact + 0.0032 * adr + 0.1587;
            return Math.Round(Math.Max(0.0, Math.Min(3.0, rating)), 2);
        }

        /// <summary>
        /// Whether the round that starts after roundsPlayed rounds is a pistol round: the first
        /// round of each regulation half. Overtime halves start with money, so they are not.
        /// </summary>
        public static bool IsPistolRound(int roundsPlayed, int maxRounds)
        {
            if (roundsPlayed == 0)
                return true;
            return maxRounds >= 2 && roundsPlayed == maxRounds / 2;
        }

        /// <summary>
        /// Buy type of a team from the equipment value of its players at the end of freeze time:
        /// "pistol" on a pistol round, else "eco", "force" or "full" by the average per player.
        /// Null when the team has no players.
        /// </summary>
        public static string? BuyType(int teamEquipmentValue, int players, bool pistolRound)
        {
            if (players <= 0)
                return null;
            if (pistolRound)
                return BuyPistol;
            int average = teamEquipmentValue / players;
            if (average < EcoBelow)
                return BuyEco;
            return average < FullFrom ? BuyForce : BuyFull;
        }

        /// <summary>
        /// Damage a hit really took off the victim: player_hurt reports the weapon's full damage,
        /// which is more than the victim had left on a kill (an AWP headshot reports 400+).
        /// </summary>
        public static int EffectiveDamage(int reportedDamage, int healthBeforeHit)
        {
            if (reportedDamage <= 0 || healthBeforeHit <= 0)
                return 0;
            return Math.Min(reportedDamage, healthBeforeHit);
        }
    }
}
