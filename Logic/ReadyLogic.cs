using System;

namespace MatchZy
{
    // How many players a side of a loaded match needs before it counts as ready, kept free of
    // CounterStrikeSharp so it can be unit tested (tests/MatchZy.Tests). The plugin feeds it
    // players_per_team, the side's roster size and the convar / match config values.
    public static class ReadyLogic
    {
        // matchzy_ready_max_missing: the fewest players a side can ready up with, whatever the
        // roster or min_players_to_ready say. 0 = no floor (maxMissing -1).
        public static int ReadyFloor(int playersPerTeam, int maxMissing)
        {
            if (maxMissing < 0 || playersPerTeam <= 0)
                return 0;
            return Math.Clamp(playersPerTeam - maxMissing, 1, playersPerTeam);
        }

        // Players a side needs before .ready alone makes it ready: players_per_team, or the roster
        // size when smaller (0 = no roster: open or bot team), never below the floor.
        public static int RequiredOnSide(int playersPerTeam, int rosterSize, int floor)
        {
            if (rosterSize <= 0)
                return playersPerTeam;
            return Math.Max(Math.Min(playersPerTeam, rosterSize), Math.Min(floor, playersPerTeam));
        }

        // Team size of a side with no listed roster in a match config without players_per_team:
        // the larger of the two sides on the server, at most players_per_team. 0 while both sides
        // are empty (RequiredOnSide then keeps players_per_team).
        public static int OpenSideSize(int ownPresent, int otherPresent, int playersPerTeam)
        {
            return Math.Min(Math.Max(playersPerTeam, 0), Math.Max(Math.Max(ownPresent, otherPresent), 0));
        }

        // Two sides of different size that may start on their own: both have players and the short
        // side misses at most maxMissing of the larger side's size (-1 = any difference).
        public static bool UnevenSides(int side1, int side2, int maxMissing)
        {
            if (side1 <= 0 || side2 <= 0 || side1 == side2)
                return false;
            return maxMissing < 0 || Math.Abs(side1 - side2) <= maxMissing;
        }

        // A pug with fewer ready players than matchzy_minimum_ready_required: the sides may start
        // as they stand when both have players and differ by at most maxMissing (-1 = any).
        public static bool ShortSides(int side1, int side2, int maxMissing)
        {
            if (side1 <= 0 || side2 <= 0)
                return false;
            return maxMissing < 0 || Math.Abs(side1 - side2) <= maxMissing;
        }

        // A side of a loaded match with fewer players than it needs that may start as it stands
        // (the short start countdown): it has players, enough of them for .forceready, and all of
        // them are ready (with matchzy_ready_per_team, that many of them).
        public static bool ShortSideMayStart(int present, int ready, int required, int forceMinimum, int readyPerTeam)
        {
            if (present <= 0 || present >= required || present < forceMinimum)
                return false;
            return readyPerTeam > 0 ? ready >= readyPerTeam : ready >= present;
        }

        // Fewest players a short side keeps when the countdown starts the match for it: half of
        // players_per_team, rounded up (5v5: 3, 4v4: 2, 2v2: 1), never below min_players_to_ready
        // or the ready floor (matchzy_ready_max_missing), which is how a tournament makes it
        // stricter. The sides are compared too (ShortSideIsMajority), so 2v3 starts and 2v4 does
        // not. matchzy_forceready_max_missing is about the .forceready command and plays no part.
        public static int ShortStartMinimum(int playersPerTeam, int configMin, int floor)
        {
            int minimum = Math.Max(Math.Max(configMin, floor), 1);
            if (playersPerTeam <= 0)
                return minimum;
            return Math.Max(minimum, (playersPerTeam + 1) / 2);
        }

        // Two sides that may start as they stand: the short one has more than half of the players
        // of the larger one (2v3, 3v4, 3v5 and 4v5 start, 1v2, 2v4 and 2v5 do not).
        public static bool ShortSideIsMajority(int side1, int side2)
        {
            if (side1 <= 0 || side2 <= 0)
                return false;
            return Math.Min(side1, side2) * 2 > Math.Max(side1, side2);
        }

        // The match config's min_players_to_ready when it lets the side ready up with fewer than
        // `required` ready players, raised to the floor. 0 = not set, or not lower than required:
        // then every player the side needs has to be ready.
        public static int ConfigMinimum(bool configSet, int configMin, int required, int floor)
        {
            if (!configSet || configMin < 1)
                return 0;
            int minimum = Math.Max(configMin, floor);
            return minimum < required ? minimum : 0;
        }

        // players_per_team when the match config leaves it out: the larger roster of the two teams
        // (coaches not counted), at most the game mode's default, so a 4v4 config with two rosters
        // of 4 plays as 4v4 and substitutes on a roster of 6 do not make it a 6v6. Rosters of 0
        // (open "any", bot team, no list) do not count; with none left the mode default applies.
        public static int PlayersPerTeamFromRosters(int roster1, int roster2, int modeDefault)
        {
            int largest = Math.Max(roster1, roster2);
            if (largest <= 0 || modeDefault <= 0)
                return modeDefault;
            return Math.Min(largest, modeDefault);
        }

        // Players a side needs for .forceready: min_players_to_ready, but never fewer than
        // players_per_team - matchzy_forceready_max_missing (-1 = no such limit) or the ready floor.
        public static int ForceReadyMinimum(int playersPerTeam, int configMin, int forceMaxMissing, int floor)
        {
            int minimum = Math.Max(configMin, floor);
            if (forceMaxMissing < 0)
                return minimum;
            return Math.Max(minimum, Math.Max(1, playersPerTeam - forceMaxMissing));
        }
    }
}
