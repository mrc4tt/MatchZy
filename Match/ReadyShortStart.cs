using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    // matchzy_ready_short_start_delay: everyone on T and CT is ready, but the match does not start
    // because there are fewer players than it waits for.
    // - Pug (no match loaded): fewer ready players than matchzy_minimum_ready_required (10), so a
    //   3v3, 4v4 or 4v5 never started without an admin.
    // - Match without listed players and without players_per_team (.matchsetup, "players": "any")
    //   with uneven sides (4v5): the ready check waits for the short side to fill up.
    // - Match with listed players (matchzy_ready_short_start_loaded): a team has fewer players on
    //   the server than its roster and all of them are ready. Players are not meant to type
    //   .forceready; the countdown starts the match for them, also when matchzy_allow_force_ready
    //   is off.
    // Nothing tells the server whether more players are on the way, so it must not start at once.
    // A countdown runs instead and the match then starts as it stands. .unready or a player
    // joining a side stops it.
    public partial class MatchZy
    {
        // RequiredPlayersOnSide then takes each open side at the size it has. Only set for the
        // length of one readiness check, never across a frame.
        private bool openSidesOwnSize;

        // The countdown ran out: CheckLiveRequired starts a pug below matchzy_minimum_ready_required.
        private bool shortStartNow;

        // When the countdown ends; null while it does not run.
        private DateTime? shortStartAt;
        private int shortStartLastAnnounced = -1;

        // Short sides of a loaded match the running countdown will force-ready when it ends.
        // Refreshed by every ShortStartPossible call.
        private readonly List<CsTeam> shortStartForceSides = new();

        // Sides force-readied by the countdown, not by .forceready: IsTeamReady holds them to
        // ShortStartMinimumOnSide instead of the .forceready minimum. Cleared with the force-ready
        // itself (new ready phase, match reset).
        private readonly HashSet<CsTeam> shortStartedSides = new();

        // Everyone on both sides is ready and only the uneven sides keep the match from starting.
        private bool ShortStartPossible(out int ct, out int t)
        {
            ct = 0;
            t = 0;
            shortStartForceSides.Clear();
            if (readyShortStartDelay.Value <= 0 || !readyEnabled.Value || IsJoinReadyMode())
                return false;
            if (!readyAvailable || matchStarted || matchStartInProgress || mapChangePending)
                return false;
            if (isPractice || isDryRun)
                return false;
            if (!isMatchSetup)
                return PugShortStartPossible(out ct, out t);
            if (!reverseTeamSides.TryGetValue("CT", out Team? ctTeam) || !reverseTeamSides.TryGetValue("TERRORIST", out Team? tTeam))
                return false;
            if (ctTeam == null || tTeam == null)
                return false;
            if (!IsOpenSizedTeam(ctTeam) || !IsOpenSizedTeam(tTeam))
                return RosterShortStartPossible(out ct, out t);
            (ct, _) = GetTeamPlayerCount((int)CsTeam.CounterTerrorist, false);
            (t, _) = GetTeamPlayerCount((int)CsTeam.Terrorist, false);
            if (!ReadyLogic.UnevenSides(ct, t, -1) || !ReadyLogic.ShortSideIsMajority(ct, t))
                return false;
            openSidesOwnSize = true;
            try
            {
                return IsTeamsReady() && IsSpectatorsReady();
            }
            finally
            {
                openSidesOwnSize = false;
            }
        }

        // A side of a loaded match with listed players that the countdown may start short-handed:
        // fewer players than it needs, everyone on it ready, and enough of them (half of
        // players_per_team rounded up, more than half of the other side, and never below
        // matchzy_ready_max_missing or min_players_to_ready).
        // Not while one of the team's registered players is
        // on the server without a team yet (still loading in): then the side is about to be
        // complete. Independent of matchzy_allow_force_ready: that convar is about the command.
        private bool SideMayStartShort(CsTeam side)
        {
            if (!readyShortStartLoaded.Value || readyShortStartDelay.Value <= 0 || !readyEnabled.Value || IsJoinReadyMode())
                return false;
            if (!isMatchSetup || IsBotSide((int)side))
                return false;
            if (!reverseTeamSides.TryGetValue(side == CsTeam.CounterTerrorist ? "CT" : "TERRORIST", out Team? team) || team == null)
                return false;
            (int present, int ready) = GetTeamPlayerCount((int)side, false);
            if (!ReadyLogic.ShortSideMayStart(present, ready, RequiredPlayersOnSide((int)side), ShortStartMinimumOnSide((int)side), EffectiveReadyPerTeam()))
                return false;
            // Against the other side as it stands: 2v3 starts, 2v4 does not.
            (int other, _) = GetTeamPlayerCount(side == CsTeam.CounterTerrorist ? (int)CsTeam.Terrorist : (int)CsTeam.CounterTerrorist, false);
            if (other > 0 && present != other && !ReadyLogic.ShortSideIsMajority(present, other))
                return false;
            return !RosterPlayerLoadingIn(side);
        }

        private int ShortStartMinimumOnSide(int side)
            => ReadyLogic.ShortStartMinimum(matchConfig.PlayersPerTeam, GetTeamMinReady(side), ReadyFloor());

        // The ready time limit (Forfeit.cs): a side the countdown would start counts as ready, so
        // a team that is there and ready with one player missing does not lose (or tie) on time
        // because the other team kept the countdown from starting.
        private bool SideReadyOrMayStartShort(int side)
            => IsTeamReady(side) || SideMayStartShort((CsTeam)side);

        // Loaded match with listed players: at least one side is short and may start as it stands
        // (SideMayStartShort), and the match would start if those sides were force-readied, so the
        // countdown does that for them.
        private bool RosterShortStartPossible(out int ct, out int t)
        {
            (ct, _) = GetTeamPlayerCount((int)CsTeam.CounterTerrorist, false);
            (t, _) = GetTeamPlayerCount((int)CsTeam.Terrorist, false);
            if (!readyShortStartLoaded.Value)
                return false;
            var shortSides = new List<CsTeam>();
            foreach (CsTeam side in new[] { CsTeam.CounterTerrorist, CsTeam.Terrorist })
            {
                if (IsTeamReady((int)side))
                    continue;
                if (!SideMayStartShort(side))
                    return false;
                shortSides.Add(side);
            }
            if (shortSides.Count == 0)
                return false;

            // Would the match start with those sides force-readied? Asked through the real ready
            // check, so spectators, the other side and every ready convar keep their say.
            var before = shortSides.ToDictionary(s => s, s => (Forced: teamReadyOverride[s], Short: shortStartedSides.Contains(s)));
            bool starts;
            try
            {
                foreach (CsTeam side in shortSides)
                {
                    teamReadyOverride[side] = true;
                    shortStartedSides.Add(side);
                }
                starts = IsTeamsReady() && IsSpectatorsReady();
            }
            finally
            {
                foreach (var (side, was) in before)
                {
                    teamReadyOverride[side] = was.Forced;
                    if (!was.Short)
                        shortStartedSides.Remove(side);
                }
            }
            if (starts)
                shortStartForceSides.AddRange(shortSides);
            return starts;
        }

        // A registered player of the team on `side` who is connected but on no team yet.
        private bool RosterPlayerLoadingIn(CsTeam side)
        {
            if (!reverseTeamSides.TryGetValue(side == CsTeam.CounterTerrorist ? "CT" : "TERRORIST", out Team? team) || team == null)
                return false;
            var roster = new HashSet<ulong>();
            foreach (string id in RosterPlayerIds(team))
                if (ulong.TryParse(id, out ulong steamId))
                    roster.Add(steamId);
            if (roster.Count == 0)
                return false;
            foreach (var p in Utilities.GetPlayers())
            {
                if (p == null || !p.IsValid || p.IsBot || p.IsHLTV)
                    continue;
                if (p.TeamNum == (int)CsTeam.None && roster.Contains(p.SteamID))
                    return true;
            }
            return false;
        }

        // Pug (no match loaded): every player on T and CT is ready, but they are fewer than
        // matchzy_minimum_ready_required (10 by default), so a 3v3, 4v4 or 4v5 never got there.
        // With 0 ("every connected player") or matchzy_ready_per_team the normal check already
        // starts the match, so there is nothing to count down.
        private bool PugShortStartPossible(out int ct, out int t)
        {
            ct = 0;
            t = 0;
            int needed = EffectiveMinimumReadyRequired();
            if (needed <= 0 || EffectiveReadyPerTeam() > 0)
                return false;
            (int gatePlayers, int readyPlayers) = CountReadyGatePlayers();
            if (gatePlayers <= 0 || readyPlayers < gatePlayers || readyPlayers >= needed)
                return false;
            (ct, _) = GetTeamPlayerCount((int)CsTeam.CounterTerrorist, false);
            (t, _) = GetTeamPlayerCount((int)CsTeam.Terrorist, false);
            return ct == t ? ct > 0 : ReadyLogic.ShortSideIsMajority(ct, t);
        }

        // Called every second during the ready phase (SendReadyStatusHintMessage).
        private void HandleShortStartCountdown()
        {
            if (!ShortStartPossible(out int ct, out int t))
            {
                if (shortStartAt != null)
                {
                    shortStartAt = null;
                    if (readyAvailable && !matchStarted && !matchStartInProgress && !mapChangePending)
                        PrintLocalizedToAll("matchzy.ready.shortstartstopped");
                }
                return;
            }
            DateTime now = DateTime.UtcNow;
            if (shortStartAt == null)
            {
                int delay = readyShortStartDelay.Value;
                shortStartAt = now.AddSeconds(delay);
                shortStartLastAnnounced = delay;
                PrintLocalizedToAll("matchzy.ready.shortstartcountdown", ct, t, delay);
                return;
            }
            int left = (int)Math.Ceiling((shortStartAt.Value - now).TotalSeconds);
            if (left > 0)
            {
                if (left != shortStartLastAnnounced && (left <= 5 || left % 10 == 0))
                {
                    shortStartLastAnnounced = left;
                    PrintLocalizedToAll("matchzy.ready.shortstartin", ct, t, left);
                }
                return;
            }
            shortStartAt = null;
            Log($"[ShortStart] Everyone is ready, starting the match {ct}v{t}.");
            // Loaded match: the short sides are force-readied, exactly as .forceready leaves them.
            foreach (CsTeam side in shortStartForceSides)
            {
                teamReadyOverride[side] = true;
                shortStartedSides.Add(side);
                Log($"[ShortStart] {side} starts short-handed (force-readied by the countdown).");
            }
            openSidesOwnSize = true;
            shortStartNow = true;
            try
            {
                CheckLiveRequired();
            }
            finally
            {
                openSidesOwnSize = false;
                shortStartNow = false;
            }
        }
    }
}
