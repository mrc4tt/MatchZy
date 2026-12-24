using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Memory;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using Newtonsoft.Json.Linq;

namespace MatchZy;

public partial class MatchZy
{
    public CounterStrikeSharp.API.Modules.Timers.Timer? coachKillTimer = null;

    public HashSet<CCSPlayerController> GetAllCoaches()
    {
        HashSet<CCSPlayerController> coaches = new(matchzyTeam1.coach);
        coaches.UnionWith(matchzyTeam2.coach);

        return coaches;
    }

    public HookResult OnCoachPlayerSpawn(EventPlayerSpawn @event, GameEventInfo info)
    {
        try
        {
            return OnCoachPlayerSpawnCore(@event);
        }
        catch (Exception e)
        {
            Log($"[EventPlayerSpawn FATAL] coach: {e}");
            return HookResult.Continue;
        }
    }

    private HookResult OnCoachPlayerSpawnCore(EventPlayerSpawn @event)
    {
        if (!matchStarted)
            return HookResult.Continue;

        CCSPlayerController? player = @event.Userid;
        if (!IsPlayerValid(player))
            return HookResult.Continue;

        // Every spawn of every player in a match: no coach set is built when nobody coaches.
        if (player == null || matchzyTeam1.coach.Count + matchzyTeam2.coach.Count == 0)
            return HookResult.Continue;
        HashSet<CCSPlayerController> coaches = GetBodyCoaches();
        if (!coaches.Contains(player))
        {
            // Real player spawning while a coach is on: the coach body is a 6th team member, so
            // the engine may have allocated THIS player a non-competitive overflow spawn. Correct
            // it in the spawn frame (same 0.01s pattern as the coach move below) - the client has
            // not rendered the spawn yet, so the correction is invisible; no team switches, no
            // visible freezetime teleport. The timer reseat in HandleCoaches stays as safety net.
            if (coaches.Count > 0)
                AddTimer(0.01f, () => FixDisplacedPlayerSpawn(player));
            return HookResult.Continue;
        }

        // This player is a coach - immediately move them to their viewing position
        // This happens DURING the spawn event, preventing them from occupying a competitive spawn

        // Load this map's coach JSON once per map. The old "any side empty" guard reloaded every spawn
        // for single-side files AND never reloaded when both sides were saved - so a map change kept
        // the previous map's spots. Track the loaded map and reload only when it changes.
        if (_coachSpawnsLoadedMap != Server.MapName)
        {
            GetCoachSpawns();
            _coachSpawnsLoadedMap = Server.MapName;
        }

        // Deterministic per-coach index so multiple coaches on the same side never collide on the
        // same spot. (The previous new Random() was wall-clock seeded, so coaches spawning on the same
        // tick drew identical indices and stacked.)
        List<CCSPlayerController> sideCoaches = coaches.Where(c => IsPlayerValid(c) && c.TeamNum == player.TeamNum).OrderBy(c => c.Slot).ToList();
        int coachIdx = sideCoaches.IndexOf(player);
        if (coachIdx < 0)
            coachIdx = 0;

        // Priority (matchzy_coaching_mode): mode 1 = a hand-saved spawns/coach/<map>.json spot for this
        // side WINS (admins tune a problem map with .savecoachspawn, no recompile), else compute it;
        // mode 2 = always compute the spot behind the team, ignoring the JSON files. Compute works on
        // every map with no per-map file, clear of the players' spawns.
        bool useJsonSpots = coachingMode.Value != 2;
        Position? newPosition = null;
        if (useJsonSpots && coachSpawns.Count > 0 && coachSpawns.TryGetValue(player.TeamNum, out List<Position>? coachTeamSpawns) && coachTeamSpawns != null && coachTeamSpawns.Count > 0)
        {
            Position basePosition = coachTeamSpawns[coachIdx % coachTeamSpawns.Count];
            int overflow = coachIdx / coachTeamSpawns.Count;
            newPosition = new(new Vector(basePosition.PlayerPosition.X + overflow * 40.0f, basePosition.PlayerPosition.Y, basePosition.PlayerPosition.Z + overflow * 8.0f), basePosition.PlayerAngle);
        }
        else if (TryGetBehindTeamCoachSpawn(player.TeamNum, coachIdx, out Position behindPos))
        {
            newPosition = behindPos;
        }

        if (newPosition != null)
        {
            AddTimer(
                0.01f,
                () =>
                {
                    if (!IsPlayerValid(player) || !player.PlayerPawn.IsValid || player.PlayerPawn.Value == null)
                        return;

                    // Freeze BEFORE teleporting: teleporting to an elevated coach spot while MoveType
                    // was still WALK let the pawn fall a frame and play an audible landing sound.
                    // MOVETYPE_NONE first = no fall = silent placement.
                    player.PlayerPawn.Value.MoveType = MoveType_t.MOVETYPE_NONE;
                    player.PlayerPawn.Value.ActualMoveType = MoveType_t.MOVETYPE_NONE;
                    player.PlayerPawn.Value.Teleport(newPosition.PlayerPosition, newPosition.PlayerAngle, new Vector(0, 0, 0));

                    SetPlayerInvisible(player: player, setWeaponsInvisible: false);
                    // The coach is an INVISIBLE body near the team - teammates spraying through its
                    // spot register team damage on it (and can kill it), which trips team-damage
                    // penalties / weird round endings. Make it untouchable.
                    player.PlayerPawn.Value.TakesDamage = false;

                    HandleCoachWeapons(player);
                    if (player.InGameMoneyServices != null)
                        player.InGameMoneyServices.Account = 0;

                    AddTimer(
                        0.05f,
                        () =>
                        {
                            if (!IsPlayerValid(player) || !player.PlayerPawn.IsValid || player.PlayerPawn.Value == null)
                                return;
                            player.PlayerPawn.Value.Teleport(newPosition.PlayerPosition, newPosition.PlayerAngle, new Vector(0, 0, 0));
                        }
                    );

                    Log($"[OnCoachPlayerSpawn] Moved coach {player.PlayerName} to viewing position during spawn");
                }
            );
        }
        else
        {
            Log($"[OnCoachPlayerSpawn] WARNING: No valid coach spawn found for coach {player.PlayerName} (Team: {player.TeamNum}). Coach will spawn at default location!");
        }

        return HookResult.Continue;
    }

    public void HandleCoachCommand(CCSPlayerController? player, string side)
    {
        if (!IsPlayerValid(player))
            return;
        if (isPractice)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.matchonly"));
            return;
        }
        if (!coachEnabled.Value)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.disabled"));
            return;
        }
        // Not in the middle of a live round: an alive player becoming a coach mid-round had their
        // money zeroed and left their team a player short for the rest of the round.
        var coachRules = GetGameRules();
        if ((isMatchLive || isKnifeRound) && coachRules != null && !coachRules.FreezePeriod && !coachRules.WarmupPeriod)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.notinliveround"));
            return;
        }

        side = side.Trim().ToLower();

        if (string.IsNullOrEmpty(side))
        {
            if (player!.TeamNum == (byte)CsTeam.Terrorist)
            {
                side = "t";
            }
            else if (player!.TeamNum == (byte)CsTeam.CounterTerrorist)
            {
                side = "ct";
            }
            else
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.usage"));
                return;
            }
        }

        if (side != "t" && side != "ct")
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.usage"));
            return;
        }

        // A coach may only coach the side they are on. Otherwise a player could register as the
        // other team's coach (and be treated as one: kept out of alive counts, handed the bomb
        // transfer, relocated to that team's coach spot) without ever joining that team.
        byte wantedTeam = side == "t" ? (byte)CsTeam.Terrorist : (byte)CsTeam.CounterTerrorist;
        if (player!.TeamNum != wantedTeam)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.ownteamonly"));
            return;
        }

        if (matchzyTeam1.coach.Contains(player!) || matchzyTeam2.coach.Contains(player!))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.alreadycoaching"));
            return;
        }

        Team matchZyCoachTeam;

        // The coach is on wantedTeam as the engine has it. During halftime reverseTeamSides
        // already names the next half's sides, where that side belongs to the other team.
        bool coachSideSwapPending = IsHalfSwapPendingInEngine();
        if (side == "t")
        {
            matchZyCoachTeam = reverseTeamSides[coachSideSwapPending ? "CT" : "TERRORIST"];
        }
        else if (side == "ct")
        {
            matchZyCoachTeam = reverseTeamSides[coachSideSwapPending ? "TERRORIST" : "CT"];
        }
        else
        {
            return;
        }

        // A team with a "coaches" list in the match config only takes the coaches listed there.
        if (RosterSize(matchZyCoachTeam.teamCoaches) > 0 && !LookupRosterEntry(matchZyCoachTeam.teamCoaches, player!.SteamID))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.notlisted", matchZyCoachTeam.teamName));
            return;
        }

        // matchzy_coach_listed_only: in a loaded match only the SteamIDs in a team's "coaches" list may
        // coach it; a team without a list has no coach.
        if (isMatchSetup && coachListedOnly.Value && RosterSize(matchZyCoachTeam.teamCoaches) == 0)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.nolistedcoaches", matchZyCoachTeam.teamName));
            return;
        }

        // Without a coaches list, a team with a player roster is coached by someone on that roster.
        // Standing on the side was not enough: a player who is not in the match (an admin exempt
        // from the kick, or anyone the engine auto-assigned) could coach either team.
        if (RosterSize(matchZyCoachTeam.teamCoaches) == 0 && RosterSize(matchZyCoachTeam.teamPlayers) > 0
            && !LookupRosterEntry(matchZyCoachTeam.teamPlayers, player!.SteamID))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.notonroster", matchZyCoachTeam.teamName));
            return;
        }

        // matchzy_coaching_mode 3 (experimental): bodyless coach on the Spectator team.
        if (coachingMode.Value == 3)
        {
            StartSpectatorCoach(player!, matchZyCoachTeam, (CsTeam)wantedTeam);
            return;
        }

        matchZyCoachTeam.coach.Add(player!);
        // A player who played earlier in the match keeps no stats line as coach.
        ResetCoachScoreboard(player!);
        ApplyClanTag(player!, $"{matchZyCoachTeam.teamName} COACH");
        if (player.InGameMoneyServices != null)
            player.InGameMoneyServices.Account = 0;
        Server.NextFrame(EnforceCompetitiveTeammateColors);
        // Becoming a coach in freeze time of a live or knife round: the body only gets the coach
        // treatment at its next spawn, and KillCoaches kills it where it stands when freeze time
        // ends, so its weapons dropped for the team and a carried C4 fell at that spot. Hand the
        // bomb off and strip the body now.
        if ((isMatchLive || isKnifeRound) && player.PawnIsAlive)
        {
            CCSPlayerController newCoach = player;
            Server.NextFrame(() =>
            {
                if (!IsPlayerValid(newCoach) || !newCoach.PawnIsAlive || !GetAllCoaches().Contains(newCoach))
                    return;
                if (HoldsBomb(newCoach))
                    TransferCoachBomb(newCoach);
                HandleCoachWeapons(newCoach);
            });
        }
        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coach.nowcoaching", matchZyCoachTeam.teamName));
        PrintLocalizedToAll("matchzy.coach.announce", player.PlayerName, matchZyCoachTeam.teamName);
    }

    public void HandleCoaches()
    {
        coachKillTimer?.Kill();
        coachKillTimer = null;
        HashSet<CCSPlayerController> coaches = GetBodyCoaches();
        if (coaches.Count == 0)
            return;
        if (spawnsData.Values.Any(list => list.Count == 0))
            GetSpawns();

        // Coach viewing-position file is OPTIONAL now. If present we relocate coaches to a
        // clean viewing spot; if absent, coaches just stay at their engine spawn until killed.
        // Either way the real-player reseat below still runs - that is what actually fixes
        // "one player doesn't get their normal spawn", and it needs only engine spawns.
        bool haveCoachSpawns = HasCoachSpawns();
        if (!haveCoachSpawns)
        {
            GetCoachSpawns();
            haveCoachSpawns = HasCoachSpawns();
        }

        // Kill the coach at the very END of freezetime (~1s before live) - late enough that the
        // coach is alive at the viewing spot for the whole tactical talk, early enough that the
        // body is gone before the round goes live. (An early 2s-in kill parked the coach in a
        // black freezetime death-cam for the rest of freezetime; a kill AFTER live shows an idle
        // body into the round - both were user-reported.) GetFreezeTime reads mp_freezetime by its
        // actual cvar type (float; reading it as int reinterprets the bits = garbage).
        float freeze = GetFreezeTime();
        float killDelay = Math.Max(0.5f, freeze - 1.0f);
        // STOP_ON_MAPCHANGE: armed in a round_start of the old map, a pending kill would land up
        // to a freezetime later on the NEW level and teleport/kill players while they reconnect.
        coachKillTimer ??= AddTimer(killDelay, KillCoaches, TimerFlags.STOP_ON_MAPCHANGE);

        // The coach belongs to its team, not to a side: after halftime (or any side swap) a coach
        // left on the old side is moved to its team's side. This used to run only on maps with a
        // coach viewing-spawn file, so elsewhere a coach could stay on the wrong side.
        foreach (CCSPlayerController coach in coaches)
        {
            if (!IsPlayerValid(coach))
                continue;
            ResetCoachScoreboard(coach);
            AddTimer(0.5f, () => HandleCoachTeam(coach), TimerFlags.STOP_ON_MAPCHANGE);
        }
        if (!haveCoachSpawns)
        {
            Log($"[HandleCoaches] No coach viewing spawns for map {Server.MapName}; coaches stay at engine spawn, but real players are still re-seated onto competitive spawns.");
        }

        // Always force the real (non-coach) players onto the canonical competitive spawns.
        // The game allocates spawn points to ALL bodies on a team, coaches included, so a
        // coach can grab a good spawn and bump a real player to a far/wrong one. Relocating
        // coaches alone does not fix the already-bumped player - this does, regardless of
        // coach count (1-5+) and regardless of whether a coach-spawn file exists.
        // Early pass at 0.2s so the coach-displaced player is restored before anyone registers the
        // wrong spawn; the 0.6s pass stays as an idempotent safety net (players already seated are
        // never touched, so running twice is free).
        AddTimer(0.2f, EnforceCompetitiveSpawns);
        AddTimer(0.6f, EnforceCompetitiveSpawns);

        // Coach steals one of the five competitive teammate colors from a real player -
        // strip the coach's color and re-hand the five colors to the real players.
        AddTimer(0.5f, EnforceCompetitiveTeammateColors);

        Log($"[HandleCoaches] Handled {coaches.Count} coach(es)");
    }

    /// <summary>
    /// Re-seats non-coach players onto their team's canonical competitive spawns (the
    /// min-priority set from <see cref="GetSpawns"/>). Spawn-centric greedy: each competitive
    /// spawn claims its nearest unclaimed player, so every spawn gets filled and no two players
    /// share one. If a side has more players than competitive spawns (e.g. bot_quota fill while
    /// testing), the extra players are left where the engine put them rather than stacked.
    /// Only invoked when coaches are present, so coachless matches keep vanilla spawns.
    /// </summary>
    private void EnforceCompetitiveSpawns()
    {
        // Runs on an AddTimer callback: an escaped exception here becomes a CSS runtime error box.
        try
        {
            EnforceCompetitiveSpawnsCore();
        }
        catch (Exception e)
        {
            Log($"[EnforceCompetitiveSpawns] failed: {e.GetType().Name}: {e.Message}");
        }
    }

    private void EnforceCompetitiveSpawnsCore()
    {
        HashSet<CCSPlayerController> coaches = GetAllCoaches();

        foreach (byte side in new[] { (byte)CsTeam.CounterTerrorist, (byte)CsTeam.Terrorist })
        {
            List<CCSPlayerController> realPlayers = Utilities.GetPlayers().Where(p => IsPlayerValid(p) && p.TeamNum == side && !coaches.Contains(p) && p.PawnIsAlive && p.PlayerPawn.Value?.CBodyComponent?.SceneNode != null).ToList();
            if (realPlayers.Count == 0)
                continue;

            List<Position> spawns = GetCanonicalCompetitiveSpawns(side, realPlayers.Count);
            if (spawns.Count == 0)
                continue;

            if (spawns.Count < realPlayers.Count)
            {
                // Overflow (more players than competitive spawns). We still seat as many as we
                // have spawns; leftover players stay put. Log it so it's visible during testing.
                Log($"[EnforceCompetitiveSpawns] Team {side}: {realPlayers.Count} players > {spawns.Count} spawns, seating nearest {spawns.Count}");
            }

            // STABILITY PRE-PASS: any player already standing ON a competitive spawn keeps it and is
            // NOT touched. The old flow teleported every player each round (even the ones the engine
            // had already seated correctly), which read as "our spawns get thrown around whenever a
            // coach is on". After this pass only the genuinely displaced player(s) remain.
            List<CCSPlayerController> remainingPlayers = new(realPlayers);
            List<Position> remainingSpawns = new(spawns);
            // Keep-tolerance MUST exceed the 64u near-duplicate dedupe in GetCompetitiveSpawnCandidates:
            // the engine can seat a player on a spawn entity that the dedupe dropped (its kept twin
            // is up to 64u away), and with a 40u tolerance that player read as "not on a spawn" and
            // was re-teleported EVERY round (observed on Mirage CT: the same source coordinate each
            // time). 75u > 64u closes that gap.
            const float keepDistSq = 75.0f * 75.0f;
            // NEAREST-FIRST claiming, not first-within-tolerance. A body the engine nudged between
            // two spawns (6 bodies on 5 spawns) is within 75u of BOTH neighbors; with first-hit
            // claiming it stole the spawn another player was standing ON (observed on Ancient CT:
            // "Wolf unmatched - nearest candidate 1u away" and a 192u re-teleport every round).
            // Repeatedly claim the globally closest (player, spawn) pair inside tolerance instead;
            // the player standing 1u from his spawn always wins it. N<=5 per side, O(N^3) trivial.
            while (remainingPlayers.Count > 0 && remainingSpawns.Count > 0)
            {
                int keepP = -1, keepS = -1;
                float keepBest = float.MaxValue;
                for (int pi = 0; pi < remainingPlayers.Count; pi++)
                {
                    Vector pos = remainingPlayers[pi].PlayerPawn.Value!.CBodyComponent!.SceneNode!.AbsOrigin;
                    for (int si = 0; si < remainingSpawns.Count; si++)
                    {
                        Vector sp = remainingSpawns[si].PlayerPosition;
                        float dx = sp.X - pos.X, dy = sp.Y - pos.Y, dz = sp.Z - pos.Z;
                        float dist = dx * dx + dy * dy + dz * dz;
                        if (dist < keepBest)
                        {
                            keepBest = dist;
                            keepP = pi;
                            keepS = si;
                        }
                    }
                }
                if (keepP < 0 || keepBest > keepDistSq)
                    break; // no pair left inside keep tolerance - the rest are genuinely displaced
                // Already seated on this spawn - claim the pair, no teleport.
                remainingPlayers.RemoveAt(keepP);
                remainingSpawns.RemoveAt(keepS);
            }


            // Remaining (displaced) players: bind the globally-closest (player, spawn) pairs. Beats a
            // spawn-centric greedy because the coach-bumped player snaps to the freed competitive slot
            // instead of staying at the far overflow spawn. N<=5 per side so O(N^3) is trivial.
            while (remainingPlayers.Count > 0 && remainingSpawns.Count > 0)
            {
                int bestP = -1,
                    bestS = -1;
                float bestDist = float.MaxValue;
                for (int pi = 0; pi < remainingPlayers.Count; pi++)
                {
                    Vector pos = remainingPlayers[pi].PlayerPawn.Value!.CBodyComponent!.SceneNode!.AbsOrigin;
                    for (int si = 0; si < remainingSpawns.Count; si++)
                    {
                        Vector sp = remainingSpawns[si].PlayerPosition;
                        float dx = sp.X - pos.X;
                        float dy = sp.Y - pos.Y;
                        float dz = sp.Z - pos.Z;
                        float dist = dx * dx + dy * dy + dz * dz;
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            bestP = pi;
                            bestS = si;
                        }
                    }
                }
                if (bestP < 0 || bestS < 0)
                    break;

                CCSPlayerController player = remainingPlayers[bestP];
                Position spawn = remainingSpawns[bestS];


                new Position(spawn).Teleport(player);
                remainingPlayers.RemoveAt(bestP);
                remainingSpawns.RemoveAt(bestS); // claim both so nothing is reused
            }
        }
    }

    /// <summary>
    /// True when a coach viewing-position file is currently loaded for both sides.
    /// </summary>
    private bool HasCoachSpawns()
    {
        return coachSpawns.Count > 0 && coachSpawns.TryGetValue((byte)CsTeam.CounterTerrorist, out List<Position>? ct) && ct.Count > 0 && coachSpawns.TryGetValue((byte)CsTeam.Terrorist, out List<Position>? t) && t.Count > 0;
    }

    /// <summary>
    /// Returns up to <paramref name="count"/> competitive spawns for a side, taken from the live
    /// map entities ordered by <c>Priority</c> ascending - i.e. the spawns the engine would assign
    /// to that many coachless players. Independent of the cached min-priority <c>spawnsData</c>.
    /// </summary>
    private List<Position> GetTopCompetitiveSpawns(byte side, int count)
    {
        List<CoachSpawnCandidate> cands = GetCompetitiveSpawnCandidates(side);
        var result = new List<Position>(Math.Min(count, cands.Count));
        foreach (var cand in cands)
        {
            if (result.Count >= count)
                break;
            result.Add(cand.Pos);
        }
        return result;
    }

    /// <summary>
    /// Competitive teammate colors: the engine hands out the five colors by join order, so a
    /// coach steals one and a real player ends up colorless. Enforce: coaches get NO color (-1),
    /// and the (up to) five real players on each side hold the five distinct colors. Idempotent -
    /// players already holding a unique color keep it, only blanks/duplicates are reassigned.
    /// Also called after .uncoach so the ex-coach gets a color back.
    /// </summary>
    private void EnforceCompetitiveTeammateColors()
    {
        try
        {
            HashSet<CCSPlayerController> coaches = GetAllCoaches();
            foreach (byte side in new[] { (byte)CsTeam.CounterTerrorist, (byte)CsTeam.Terrorist })
            {
                List<CCSPlayerController> sidePlayers = Utilities.GetPlayers().Where(p => IsPlayerValid(p) && p.TeamNum == side).OrderBy(p => p.Slot).ToList();
                HashSet<int> used = new();
                List<CCSPlayerController> needColor = new();
                foreach (CCSPlayerController p in sidePlayers)
                {
                    if (coaches.Contains(p))
                    {
                        if (p.CompTeammateColor != -1)
                        {
                            p.CompTeammateColor = -1;
                            Utilities.SetStateChanged(p, "CCSPlayerController", "m_iCompTeammateColor");
                        }
                        continue;
                    }
                    int c = p.CompTeammateColor;
                    if (c >= 0 && c <= 4 && !used.Contains(c))
                        used.Add(c);
                    else
                        needColor.Add(p);
                }
                int next = 0;
                foreach (CCSPlayerController p in needColor)
                {
                    while (next <= 4 && used.Contains(next))
                        next++;
                    if (next > 4)
                        break; // more than 5 real players on a side (bot testing) - extras stay colorless
                    p.CompTeammateColor = next;
                    Utilities.SetStateChanged(p, "CCSPlayerController", "m_iCompTeammateColor");
                    used.Add(next);
                }
            }
        }
        catch (Exception e)
        {
            Log($"[EnforceCompetitiveTeammateColors] failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Spawn-frame correction for a real player while coaching: if the engine allocated this
    /// player a spawn OUTSIDE the canonical competitive set (because the coach body consumed
    /// one), move them onto the nearest FREE canonical spawn immediately - one frame after the
    /// spawn event, before the client renders, so nobody sees a teleport. By this point every
    /// pawn of the round's spawn wave exists, so occupancy checks against live positions are
    /// accurate. Coach bodies never count as occupying (their own spawn hook moves them away).
    /// </summary>
    private void FixDisplacedPlayerSpawn(CCSPlayerController player)
    {
        // Runs on an AddTimer callback: an escaped exception would become a CSS runtime error box.
        try
        {
            HashSet<CCSPlayerController> coaches = GetBodyCoaches();
            if (coaches.Count == 0)
                return;
            if (!IsPlayerValid(player) || coaches.Contains(player) || !player.PawnIsAlive)
                return;
            byte side = player.TeamNum;
            if (side != (byte)CsTeam.Terrorist && side != (byte)CsTeam.CounterTerrorist)
                return;
            Vector? playerPos = player.PlayerPawn.Value?.CBodyComponent?.SceneNode?.AbsOrigin;
            if (playerPos == null)
                return;

            List<CCSPlayerController> teamPlayers = Utilities.GetPlayers().Where(p => IsPlayerValid(p) && p.TeamNum == side && !coaches.Contains(p)).ToList();
            List<Position> canonical = GetCanonicalCompetitiveSpawns(side, teamPlayers.Count);
            if (canonical.Count == 0)
                return;

            // Run the SAME nearest-first player<->spawn matching the timer reseat uses (75u
            // tolerance, globally closest pair claims first). The two passes must agree, or a
            // player skipped here gets visibly teleported by the reseat 0.2s later. Two earlier
            // per-spawn heuristics both disagreed with the matching:
            // - "within 75u = seated" ignored that a CLOSER teammate owns that spawn (Ancient CT:
            //   Wolf 72u from an occupied spawn read as seated),
            // - "any teammate within 75u = occupied" let one teammate standing between two spawns
            //   mark BOTH as taken, so no free spawn was ever found (Inferno T: Crusher 73u from
            //   a claimed spawn, left for the visible reseat).
            const float seatDistSq = 75.0f * 75.0f;
            List<CCSPlayerController> mPlayers = teamPlayers.Where(p => p.PawnIsAlive && p.PlayerPawn.Value?.CBodyComponent?.SceneNode != null).ToList();
            List<Position> mSpawns = new(canonical);
            bool playerMatched = false;
            while (mPlayers.Count > 0 && mSpawns.Count > 0)
            {
                int bp = -1, bs = -1;
                float bd = float.MaxValue;
                for (int pi = 0; pi < mPlayers.Count; pi++)
                {
                    Vector pos = mPlayers[pi].PlayerPawn.Value!.CBodyComponent!.SceneNode!.AbsOrigin;
                    for (int si = 0; si < mSpawns.Count; si++)
                    {
                        Vector sp = mSpawns[si].PlayerPosition;
                        float dx = sp.X - pos.X, dy = sp.Y - pos.Y, dz = sp.Z - pos.Z;
                        float d = dx * dx + dy * dy + dz * dz;
                        if (d < bd)
                        {
                            bd = d;
                            bp = pi;
                            bs = si;
                        }
                    }
                }
                if (bp < 0 || bd > seatDistSq)
                    break; // no pair left inside tolerance
                if (mPlayers[bp] == player)
                {
                    playerMatched = true;
                    break; // this player rightfully owns a canonical spawn - untouched
                }
                mPlayers.RemoveAt(bp);
                mSpawns.RemoveAt(bs);
            }
            if (playerMatched)
                return;

            // Displaced: move onto the nearest canonical spawn NOT claimed by a closer teammate.
            Position? best = null;
            float bestDistSq = float.MaxValue;
            foreach (Position s in mSpawns)
            {
                float dx = s.PlayerPosition.X - playerPos.X, dy = s.PlayerPosition.Y - playerPos.Y, dz = s.PlayerPosition.Z - playerPos.Z;
                float distSq = dx * dx + dy * dy + dz * dz;
                if (distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    best = s;
                }
            }
            if (best == null)
                return;

            new Position(best).Teleport(player);
        }
        catch (Exception e)
        {
            Log($"[FixDisplacedPlayerSpawn] failed: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>
    /// Canonical competitive spawn set for a side = the map's lowest-Priority spawn tier(s), NOT
    /// every enabled spawn. The engine fills the lowest tier first, so with no coach the team sits
    /// exactly on this set - the layout teams expect (e.g. Ancient CT: the fixed line of 5). A
    /// coach adds a 6th body, which overflows one player onto a HIGHER-priority spawn (Ancient CT:
    /// the dark back corner) - anyone off this set is "displaced" and gets pulled back.
    /// Tier expansion: whole tiers (Priority ascending) are taken until there are at least
    /// <paramref name="playerCount"/> spawns. Taking the WHOLE tier keeps the Mirage fix intact:
    /// Mirage T has 10 equal-priority spawns and the engine seats players freely across all 10,
    /// so all 10 stay valid and nobody is churned every round. On maps with a strict 5-spawn
    /// lowest tier (Ancient/Dust2), only those 5 are valid.
    /// </summary>
    private List<Position> GetCanonicalCompetitiveSpawns(byte side, int playerCount)
    {
        List<CoachSpawnCandidate> cands = GetCompetitiveSpawnCandidates(side);
        List<Position> spawns = new();
        for (int ci = 0; ci < cands.Count; ci++)
        {
            if (spawns.Count >= playerCount && cands[ci].Priority != cands[ci - 1].Priority)
                break;
            spawns.Add(cands[ci].Pos);
        }
        if (spawns.Count == 0)
            spawns = spawnsData.TryGetValue(side, out List<Position>? fallback) ? fallback : new List<Position>();
        return spawns;
    }

    /// <summary>
    /// Scans the live spawn entities for a side and returns them deduped (64u near-duplicate
    /// filter) and ordered by (Priority, Index) ascending, with the Priority retained so callers
    /// can reason about priority tiers (the engine fills the lowest tier first).
    /// </summary>
    // Spawn points are static for a map, but this scan walks the whole entity list and used to run
    // once per spawning player (plus per side) at every round start with a coach present: up to ~10
    // full scans in one tick. Cached per map and side; cleared on map start (ClearCoachSpawnCache).
    private readonly Dictionary<byte, List<CoachSpawnCandidate>> _coachSpawnCache = new();
    private string _coachSpawnCacheMap = "";

    public void ClearCoachSpawnCache()
    {
        _coachSpawnCache.Clear();
        _coachSpawnCacheMap = "";
    }

    private List<CoachSpawnCandidate> GetCompetitiveSpawnCandidates(byte side)
    {
        string map = Server.MapName;
        if (_coachSpawnCacheMap != map)
        {
            _coachSpawnCache.Clear();
            _coachSpawnCacheMap = map;
        }
        if (_coachSpawnCache.TryGetValue(side, out var cached))
            return cached;
        var scanned = ScanCompetitiveSpawnCandidates(side);
        // An empty result (scan failed, or spawns not created yet) is not cached, so it is retried.
        if (scanned.Count > 0)
            _coachSpawnCache[side] = scanned;
        return scanned;
    }

    private List<CoachSpawnCandidate> ScanCompetitiveSpawnCandidates(byte side)
    {
        string designerName = side == (byte)CsTeam.CounterTerrorist ? "info_player_counterterrorist" : "info_player_terrorist";
        // MATERIALIZE the native entity enumeration first and guard the whole scan: under the
        // AcceleratorCSS Harmony tracer, iterating the lazy enumerable inside a patched method throws
        // ArrayTypeMismatchException (same artifact the 0.8.57 .prac spawn fix addressed). On failure
        // return empty - callers fall back to spawnsData / the JSON coach spot.
        // ENTIRE body guarded: on dust2 the ArrayTypeMismatchException artifact (AcceleratorCSS
        // Harmony tracer) fired in the sort/pick section, which sat OUTSIDE the earlier scan-only
        // try and escaped into the reseat timer. Value-tuple list + List.Sort replaced with a plain
        // class list + manual insertion ordering, which the tracer tolerates.
        var candidates = new List<CoachSpawnCandidate>();
        try
        {
            var raw = Utilities.FindAllEntitiesByDesignerName<SpawnPoint>(designerName).ToList();
            foreach (var s in raw)
            {
                if (s == null || !s.IsValid || !s.Enabled || s.CBodyComponent?.SceneNode == null)
                    continue;
                var cand = new CoachSpawnCandidate
                {
                    Priority = (int)s.Priority,
                    Index = s.Index,
                    Pos = new Position(s.CBodyComponent.SceneNode.AbsOrigin, s.CBodyComponent.SceneNode.AbsRotation),
                };
                // Insertion keeping (Priority, Index) order - deterministic, no List.Sort.
                int at = 0;
                while (at < candidates.Count
                       && (candidates[at].Priority < cand.Priority
                           || (candidates[at].Priority == cand.Priority && candidates[at].Index <= cand.Index)))
                    at++;
                candidates.Insert(at, cand);
            }
        }
        catch (Exception e)
        {
            Log($"[GetCompetitiveSpawnCandidates] scan failed (team {side}): {e.GetType().Name}: {e.Message}");
            return new List<CoachSpawnCandidate>();
        }
        const float minSpawnGapSq = 64.0f * 64.0f;
        var picked = new List<CoachSpawnCandidate>(candidates.Count);
        try
        {
            foreach (var cand in candidates)
            {
                Position c = cand.Pos;
                bool tooClose = false;
                foreach (var p in picked)
                {
                    float dx = c.PlayerPosition.X - p.Pos.PlayerPosition.X;
                    float dy = c.PlayerPosition.Y - p.Pos.PlayerPosition.Y;
                    float dz = c.PlayerPosition.Z - p.Pos.PlayerPosition.Z;
                    if (dx * dx + dy * dy + dz * dz < minSpawnGapSq)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (!tooClose)
                    picked.Add(cand);
            }
        }
        catch (Exception e)
        {
            Log($"[GetCompetitiveSpawnCandidates] dedupe failed (team {side}): {e.GetType().Name}: {e.Message}");
        }
        return picked;
    }

    private sealed class CoachSpawnCandidate
    {
        public int Priority;
        public uint Index;
        public Position Pos = null!;
    }

    /// <summary>
    /// Option B: compute a coach viewing position BEHIND the team's own spawns. Guarantees the coach
    /// never lands inside the 5 players' spawn cluster (so it can't bump/scramble their spawn points):
    /// it projects every team spawn onto the spawn-facing axis, takes the rear-most, and places the
    /// coach a margin further back + up, looking the way the team faces. coachIdx spreads multiple
    /// coaches sideways. Returns false if no team spawns were found (caller falls back to the JSON spot).
    /// </summary>
    private bool TryGetBehindTeamCoachSpawn(byte teamNum, int coachIdx, out Position result)
    {
        result = null!;
        try
        {
            return TryGetBehindTeamCoachSpawnCore(teamNum, coachIdx, out result);
        }
        catch (Exception e)
        {
            // Never let a placement computation escape into the spawn-event handler (an unguarded
            // ArrayTypeMismatch from the AcceleratorCSS tracer did exactly that). Fall back to the
            // JSON viewing spot.
            // Full stack: the tracer-induced ArrayTypeMismatch kept surviving section guards, and
            // Message-only logging made the throwing line unidentifiable.
            Log($"[TryGetBehindTeamCoachSpawn] failed (team {teamNum}): {e}");
            return false;
        }
    }

    private bool TryGetBehindTeamCoachSpawnCore(byte teamNum, int coachIdx, out Position result)
    {
        result = null!;
        // ALL enabled spawns (32-cap), not just 10: Ancient CT proved maps can enable more, and the
        // inside-cluster rejection below is only as good as the spawn list it checks against (a bot
        // seated on spawn #11 stood right in front of the coach).
        var spawns = GetTopCompetitiveSpawns(teamNum, 32);
        if (spawns.Count == 0)
            return false;

        float cx = 0, cy = 0, cz = 0, fx = 0, fy = 0;
        foreach (var s in spawns)
        {
            cx += s.PlayerPosition.X;
            cy += s.PlayerPosition.Y;
            cz += s.PlayerPosition.Z;
            double yaw = s.PlayerAngle.Y * Math.PI / 180.0;
            fx += (float)Math.Cos(yaw);
            fy += (float)Math.Sin(yaw);
        }
        int n = spawns.Count;
        cx /= n; cy /= n; cz /= n;

        // Average spawn-facing direction (the way the team looks out of spawn).
        float flen = (float)Math.Sqrt(fx * fx + fy * fy);
        if (flen < 0.0001f) { fx = 1; fy = 0; flen = 1; }
        fx /= flen; fy /= flen;

        // Rear-most spawn along that axis (most negative projection = furthest back).
        float minProj = 0;
        foreach (var s in spawns)
        {
            float proj = (s.PlayerPosition.X - cx) * fx + (s.PlayerPosition.Y - cy) * fy;
            if (proj < minProj) minProj = proj;
        }

        const float up = 90.0f;        // units above the floor for an overview
        const float pitch = 12.0f;     // downward look pitch (degrees)
        float yawDeg = (float)(Math.Atan2(fy, fx) * 180.0 / Math.PI);
        // Spread extra coaches sideways (perpendicular to the facing axis) so they don't stack.
        float rx = fy, ry = -fx;
        float spread = coachIdx * 55.0f;
        // Rear-most spawn point at eye height - the wall/void probe starts here.
        var rear = new Vector(cx + fx * minProj + rx * spread, cy + fy * minProj + ry * spread, cz + 64.0f);

#if HAS_CSS_TRACE
        // Runtime-probed: the Trace API only exists in the forked CounterStrikeSharp build. The
        // trace body lives in its own NoInlining method so stock servers never JIT a reference to
        // the missing types (TypeLoadException otherwise). Stock falls to the short hover below.
        if (HasCssTraceApi)
        {
            try
            {
                if (TryCoachSpotViaTrace(teamNum, spawns, cx, cy, cz, fx, fy, rear, up, pitch, yawDeg, out result))
                    return true;
            }
            catch
            {
                // Trace failure - fall through to the unvalidated fallback below.
            }
        }
#endif
        // No trace API (or it failed): a short, safe hover just behind and above the rear spawn.
        result = new Position(new Vector(rear.X - fx * 40.0f, rear.Y - fy * 40.0f, cz + up), new QAngle(pitch, yawDeg, 0.0f));
        return true;
    }

#if HAS_CSS_TRACE
    // The naive "220u behind" can land OUTSIDE the world on maps whose spawn backs onto the map
    // edge (Mirage T: coach fell into the void with a black screen). Validate each candidate:
    // the path from the rear spawn to it must be clear (not through a wall), and there must be a
    // floor under it. Shrink the margin until a valid spot is found; give up -> caller falls back.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private bool TryCoachSpotViaTrace(byte teamNum, List<Position> spawns, float cx, float cy, float cz, float fx, float fy, Vector rear, float up, float pitch, float yawDeg, out Position result)
    {
        var opts = new TraceOptions { InteractsWith = Masks.Solid };
        // Spawn-cluster eye point the coach must be able to SEE (LOS requirement below).
        var clusterEye = new Vector(cx, cy, cz + 64.0f);
        // Only meaningful stand-back distances: a 40-70u "behind" spot puts the coach nose-to-back
        // with the rear player (Ancient CT). If nothing >= 110u is clear, use the overhead camera.
        foreach (float margin in new[] { 220.0f, 160.0f, 110.0f })
        {
            var cand = new Vector(rear.X - fx * margin, rear.Y - fy * margin, rear.Z);
            // Wall probe: rear spawn -> candidate must not pass through solid.
            var wall = Trace.TraceEndShape(rear, cand, null, opts);
            if (wall.DidHit())
                continue;
            // Floor probe: there must be ground beneath (void = no hit = outside the map).
            var floor = Trace.TraceEndShape(cand, new Vector(cand.X, cand.Y, cand.Z - 600.0f), null, opts);
            if (!floor.DidHit())
                continue;
            // The floor behind can be a DIFFERENT level (Inferno: a terrace below the spawn with a
            // wall in between - the coach ended up staring at bricks). Require (a) the candidate
            // eye to be at least at the team's eye height (a spot on a LOWER level gives a view
            // through railings/over walls at best), and (b) clear line of sight back to the
            // cluster; otherwise try a shorter margin.
            var eyePos = new Vector(cand.X, cand.Y, floor.HitPoint.Z + up);
            if (eyePos.Z < clusterEye.Z - 16.0f)
                continue;
            // Must stand CLEAR of the spawn cluster: on maps with radial spawn facings the
            // averaged "behind" direction can point back INTO the cluster (Ancient CT put the
            // coach at ground level nose-to-back with a bot). Require distance to the nearest
            // spawn; too close -> shorter margin won't help either, but the loop falls through
            // to the overhead fallback.
            bool insideCluster = false;
            foreach (var s in spawns)
            {
                float ddx = cand.X - s.PlayerPosition.X, ddy = cand.Y - s.PlayerPosition.Y;
                if (ddx * ddx + ddy * ddy < 90.0f * 90.0f)
                {
                    insideCluster = true;
                    break;
                }
            }
            if (insideCluster)
                continue;
            var los = Trace.TraceEndShape(eyePos, clusterEye, null, opts);
            if (los.DidHit())
                continue;
            result = new Position(eyePos, new QAngle(pitch, yawDeg, 0.0f));
            return true;
        }

        // No behind-spot with a clear view: hover ABOVE the rear spawn looking down instead - the
        // rear spawn itself is guaranteed inside the world and has line of sight to the team.
        // A ceiling probe keeps the hover under covered spawns.
        float topZ = cz + 150.0f;
        var ceil = Trace.TraceEndShape(rear, new Vector(rear.X, rear.Y, cz + 200.0f), null, opts);
        if (ceil.DidHit())
            topZ = Math.Min(topZ, ceil.HitPoint.Z - 30.0f);
        var overheadPos = new Vector(rear.X, rear.Y, Math.Max(topZ, cz + 80.0f));
        result = new Position(overheadPos, new QAngle(40.0f, yawDeg, 0.0f));
        return true;
    }
#endif

    // ── .coachtest : solo debug of the coach placement ─────────────────────────────────────────
    // The real coach flow only runs on a SPAWN event (so .coach during warmup does nothing until a
    // respawn/round start, which makes solo testing awkward). .coachtest places YOU like a coach
    // right now: computes the behind-team spot for your current side, teleports + freezes +
    // invisible + undamageable - exactly the live placement path. Run again to release.
    private readonly HashSet<int> _coachTestActive = new();

    [ConsoleCommand("css_coachtest", "Debug: place yourself like a coach right now; run again to release")]
    public void OnCoachTestCommand(CCSPlayerController? player, CommandInfo? command)
    {
        if (!IsPlayerValid(player) || !player!.UserId.HasValue)
            return;
        if (!IsPlayerAdmin(player, "css_coachtest", "@css/map", "@custom/prac"))
        {
            SendPlayerNotAdminMessage(player);
            return;
        }
        int uid = player.UserId.Value;
        var pawn = player.PlayerPawn.Value;
        if (pawn == null)
            return;

        if (_coachTestActive.Remove(uid))
        {
            // Release: visible, walkable, damageable again.
            SetPlayerVisible(player);
            pawn.MoveType = MoveType_t.MOVETYPE_WALK;
            pawn.ActualMoveType = MoveType_t.MOVETYPE_WALK;
            pawn.TakesDamage = true;
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.testreleased"));
            return;
        }

        if (player.TeamNum != (byte)CsTeam.Terrorist && player.TeamNum != (byte)CsTeam.CounterTerrorist)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.testjointeam"));
            return;
        }
        if (!TryGetBehindTeamCoachSpawn(player.TeamNum, 0, out Position spot))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.testnospot"));
            return;
        }
        // Off the command-dispatch stack: MoveCoachToPosition strips weapons (the engine path other
        // plugins' weapon hooks re-enter) and teleports, which must not run inside the handler.
        Server.NextFrame(() =>
        {
            if (!IsPlayerValid(player))
                return;
            MoveCoachToPosition(player, spot, "coachtest");
        });
        _coachTestActive.Add(uid);
        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.testplaced", spot.PlayerPosition.X.ToString("0"), spot.PlayerPosition.Y.ToString("0"), spot.PlayerPosition.Z.ToString("0")));
    }

    private void MoveCoachToPosition(CCSPlayerController coach, Position position, string timing)
    {
        if (!IsPlayerValid(coach))
            return;
        if (!coach.PlayerPawn.IsValid || coach.PlayerPawn.Value == null)
            return;

        try
        {
            HandleCoachWeapons(coach);
            SetPlayerInvisible(player: coach, setWeaponsInvisible: false);

            coach.PlayerPawn.Value.MoveType = MoveType_t.MOVETYPE_NONE;
            coach.PlayerPawn.Value.ActualMoveType = MoveType_t.MOVETYPE_NONE;
            // Untouchable: teammates must not be able to damage/kill the invisible coach body.
            coach.PlayerPawn.Value.TakesDamage = false;

            coach.PlayerPawn.Value.Teleport(position.PlayerPosition, position.PlayerAngle, new Vector(0, 0, 0));

            if (coach.PlayerPawn.Value.AbsVelocity != null)
            {
                coach.PlayerPawn.Value.AbsVelocity.X = 0;
                coach.PlayerPawn.Value.AbsVelocity.Y = 0;
                coach.PlayerPawn.Value.AbsVelocity.Z = 0;
            }
        }
        catch (Exception ex)
        {
            Log($"[MoveCoachToPosition] Error at {timing}: {ex.Message}");
        }
    }

    private void HandleCoachWeapons(CCSPlayerController coach, int attempt = 0)
    {
        if (!IsPlayerValid(coach))
            return;
        // Going live: wait until the engine's round restart has settled before killing weapons.
        float wait = coachStripSettleUntil - Server.CurrentTime;
        if (wait > 0)
        {
            AddTimer(wait + 0.1f, () => HandleCoachWeapons(coach, attempt), TimerFlags.STOP_ON_MAPCHANGE);
            return;
        }
        // The bomb goes first (dropped and moved to a teammate, never deleted), then the rest by the
        // engine's RemoveWeapons() as in 1.0.24. Killing the coach's held weapons one by one with
        // entity IO (to keep the C4 in the inventory) was followed by "FATAL ERROR: WriteEnterPVS:
        // GetEntServerClass failed" in testing. With nobody to take the bomb it goes with the rest.
        if (HoldsBomb(coach) && RandomBombTarget() != null && attempt < 10)
        {
            HandOffCoachBomb(coach, "HandleCoachWeapons");
            AddTimer(0.3f, () => HandleCoachWeapons(coach, attempt + 1), TimerFlags.STOP_ON_MAPCHANGE);
            return;
        }
        coach.RemoveWeapons();
    }

    /// <summary>
    /// Transfers bomb from coach to first available non-coach terrorist.
    /// </summary>
    public void TransferCoachBomb(CCSPlayerController coach)
    {
        // Runs off the EventPlayerGivenC4 dispatch. Removing a held, networked C4 synchronously
        // inside that event (the old bomb.Remove()) is the WriteEnterPVS / weapon-hook crash
        // class, so the hand-off runs next frame. KillCoaches repeats it before the freezetime
        // kill in case this one found nobody to take the bomb.
        Server.NextFrame(() => TryCoachBombHandOff(coach, 0));
    }

    // The bomb is handed out while the round's players are still spawning, so the first hand-off
    // can find no live terrorist. Retry every 0.25 s for 3 s instead of leaving the coach holding
    // it: a coach who dies before freezetime ends (a fall from the viewing spot) drops it there.
    private void TryCoachBombHandOff(CCSPlayerController coach, int attempt)
    {
        if (!IsPlayerValid(coach) || coach.TeamNum != (int)CsTeam.Terrorist)
            return;
        // The bomb can reach the coach's inventory a few frames after player_given_c4, so a miss
        // is retried too, not only "no live terrorist yet".
        if (HoldsBomb(coach) && HandOffCoachBomb(coach, "EventPlayerGivenC4"))
            return;
        if (attempt < 12)
            AddTimer(0.25f, () => TryCoachBombHandOff(coach, attempt + 1), TimerFlags.STOP_ON_MAPCHANGE);
        else if (HoldsBomb(coach))
            Log($"[TryCoachBombHandOff] Coach {coach.PlayerName} still holds the bomb after 3 s of hand-off attempts.");
    }

    // EventPlayerGivenC4 only covers the bomb handed out at round start. A coach can also pick it
    // up: a teammate drops it during freezetime and the coach stands on it. The freezetime kill
    // then dropped it at the coach viewing spot, often outside the map, and the team had no bomb
    // for the round. Hand a picked-up bomb straight on, like the round-start one.
    public HookResult OnCoachBombPickup(EventBombPickup @event, GameEventInfo info)
    {
        try
        {
            if (!matchStarted)
                return HookResult.Continue;
            var picker = @event.Userid;
            if (picker == null || !picker.IsValid || !GetAllCoaches().Contains(picker))
                return HookResult.Continue;
            Server.NextFrame(() =>
            {
                if (IsPlayerValid(picker) && picker.TeamNum == (int)CsTeam.Terrorist)
                    HandOffCoachBomb(picker, "EventBombPickup");
            });
        }
        catch (Exception e)
        {
            Log($"[EventBombPickup FATAL] {e.Message}");
        }
        return HookResult.Continue;
    }

    // Safety net for every other way a coach ends up dropping the bomb (a death, a team switch, a
    // hand-off that found nobody): the dropped C4 is removed and given to a live terrorist who is
    // not a coach, instead of lying at the coach spot.
    public HookResult OnCoachBombDropped(EventBombDropped @event, GameEventInfo info)
    {
        try
        {
            if (!matchStarted)
                return HookResult.Continue;
            var dropper = @event.Userid;
            if (dropper != null && dropper.IsValid)
            {
                // Remembered for the stuck-bomb check: a player standing on the bomb they just
                // dropped is not a stuck bomb.
                lastBombDropperSlot = dropper.Slot;
                lastBombDropTime = Server.CurrentTime;
            }
            if (dropper == null || !dropper.IsValid || !GetAllCoaches().Contains(dropper))
                return HookResult.Continue;
            int bombIndex = (int)@event.Entindex;
            string coachName = dropper.PlayerName;
            Server.NextFrame(() => RecoverCoachDroppedBomb(bombIndex, coachName));
        }
        catch (Exception e)
        {
            Log($"[EventBombDropped FATAL] {e.Message}");
        }
        return HookResult.Continue;
    }

    // Coach death: the bomb_dropped event above may not name the coach for a death drop, so look
    // for an ownerless C4 near where the coach died as well. Only when no player holds a C4.
    public HookResult OnCoachDeathBombCheck(EventPlayerDeath @event, GameEventInfo info)
    {
        try
        {
            if (!matchStarted)
                return HookResult.Continue;
            var victim = @event.Userid;
            if (victim == null || !victim.IsValid || victim.TeamNum != (int)CsTeam.Terrorist || !IsMatchCoach(victim))
                return HookResult.Continue;
            var o = victim.PlayerPawn.Value?.AbsOrigin;
            if (o == null)
                return HookResult.Continue;
            float dx = o.X, dy = o.Y, dz = o.Z;
            string coachName = victim.PlayerName;
            Server.NextFrame(() =>
            {
                int nearest = -1;
                float nearestDistSq = 512.0f * 512.0f;
                foreach (var c4 in Utilities.FindAllEntitiesByDesignerName<CBasePlayerWeapon>("weapon_c4"))
                {
                    if (c4 == null || !c4.IsValid)
                        continue;
                    // Someone holds a bomb: nothing was lost.
                    if (IsBombCarried(c4))
                        return;
                    var p = c4.AbsOrigin;
                    if (p == null)
                        continue;
                    float d = (p.X - dx) * (p.X - dx) + (p.Y - dy) * (p.Y - dy) + (p.Z - dz) * (p.Z - dz);
                    if (d < nearestDistSq)
                    {
                        nearestDistSq = d;
                        nearest = (int)c4.Index;
                    }
                }
                if (nearest >= 0)
                    RecoverCoachDroppedBomb(nearest, coachName);
            });
        }
        catch (Exception e)
        {
            Log($"[OnCoachDeathBombCheck FATAL] {e.Message}");
        }
        return HookResult.Continue;
    }

    // A bomb a player can see but cannot pick up: a terrorist standing on a dropped C4 picks it up
    // on touch, so one who stands on it for 1.5 s without getting it is on a broken bomb (seen
    // with coaches on the server). The C4 is then removed and a new one given to that player.
    // Checked twice a second, only in a live match with a coach; touches nothing otherwise. The same
    // check first takes the bomb off any live coach who still holds it.
    private const float StuckBombSeconds = 1.5f;
    private readonly Dictionary<uint, float> stuckBombSince = new();
    private int lastBombDropperSlot = -1;
    private float lastBombDropTime;

    private void CheckStuckBomb()
    {
        try
        {
            // Counted first: no coach set is built twice a second in a match without coaches.
            if (!matchStarted || matchzyTeam1.coach.Count + matchzyTeam2.coach.Count == 0)
            {
                stuckBombSince.Clear();
                return;
            }
            float now = Server.CurrentTime;
            HashSet<CCSPlayerController> coaches = GetAllCoaches();
            // One walk over the entities and one player list for the whole pass: every HoldsBomb /
            // IsBombCarried below used to do its own (about six walks per pass with a bomb on the
            // ground). Nothing in this pass creates or removes a C4 before the last read of the list.
            var c4s = _stuckBombC4s;
            c4s.Clear();
            foreach (var found in Utilities.FindAllEntitiesByDesignerName<CBasePlayerWeapon>("weapon_c4"))
                if (found != null && found.IsValid)
                    c4s.Add(found);
            var players = TickPlayers();
            // A live coach holding the bomb, however they got it: pass it to the nearest player now,
            // long before the freezetime kill could drop it. Runs in every match phase, pauses
            // included, since the coach can be handed the bomb at any round start.
            foreach (var coach in coaches)
            {
                if (IsPlayerValid(coach) && coach.PawnIsAlive && coach.TeamNum == (int)CsTeam.Terrorist && HoldsBomb(coach, c4s))
                {
                    HandOffCoachBomb(coach, "CheckStuckBomb");
                    return;
                }
            }
            if (!isMatchLive || isPaused)
            {
                stuckBombSince.Clear();
                return;
            }
            foreach (var c4 in c4s)
            {
                if (c4 == null || !c4.IsValid || c4.AbsOrigin == null || IsBombKillQueued(c4))
                    continue;
                if (IsBombCarried(c4, players))
                {
                    stuckBombSince.Remove(c4.Index);
                    continue;
                }
                var b = c4.AbsOrigin;
                CCSPlayerController? onIt = null;
                foreach (var p in players)
                {
                    if (!IsPlayerValid(p) || coaches.Contains(p) || p.TeamNum != (int)CsTeam.Terrorist || !p.PawnIsAlive || HoldsBomb(p, c4s))
                        continue;
                    if (p.Slot == lastBombDropperSlot && now - lastBombDropTime < 3.0f)
                        continue;
                    var o = p.PlayerPawn.Value?.AbsOrigin;
                    if (o == null)
                        continue;
                    float dx = o.X - b.X, dy = o.Y - b.Y, dz = b.Z - o.Z;
                    if (dx * dx + dy * dy <= 40.0f * 40.0f && dz > -16.0f && dz < 72.0f)
                    {
                        onIt = p;
                        break;
                    }
                }
                if (onIt == null)
                {
                    stuckBombSince.Remove(c4.Index);
                    continue;
                }
                if (!stuckBombSince.TryGetValue(c4.Index, out float since))
                {
                    stuckBombSince[c4.Index] = now;
                    continue;
                }
                if (now - since < StuckBombSeconds || coachBombRecoveryPending)
                    continue;

                stuckBombSince.Remove(c4.Index);
                var target = onIt;
                Log($"[CheckStuckBomb] {target.PlayerName} stood on the dropped bomb for {StuckBombSeconds:0.0}s without picking it up at {b.X:0}/{b.Y:0}/{b.Z:0}; giving a new one.");
                if (!QueueBombKill(c4))
                    continue;
                coachBombRecoveryPending = true;
                Server.NextFrame(() =>
                {
                    coachBombRecoveryPending = false;
                    if (IsPlayerValid(target) && target.PawnIsAlive && target.TeamNum == (int)CsTeam.Terrorist && !HoldsBomb(target))
                        target.GiveNamedItem("weapon_c4");
                });
                return;
            }
        }
        catch (Exception e)
        {
            Log($"[CheckStuckBomb FATAL] {e.Message}");
        }
    }

    // Set while a recovered bomb is on its way to a player, so the drop event and the death check
    // for the same drop never hand out two bombs.
    private bool coachBombRecoveryPending;

    private void RecoverCoachDroppedBomb(int bombIndex, string coachName)
    {
        if (coachBombRecoveryPending)
            return;
        var bomb = Utilities.GetEntityFromIndex<CBasePlayerWeapon>(bombIndex);
        if (bomb == null || !bomb.IsValid || bomb.DesignerName != "weapon_c4" || IsBombKillQueued(bomb))
            return;
        // Someone already picked it up again.
        if (IsBombCarried(bomb))
            return;
        var target = NearestBombTarget(bomb.AbsOrigin);
        if (target == null)
        {
            Log($"[RecoverCoachDroppedBomb] Coach {coachName} dropped the bomb and there is no live terrorist to give it to.");
            return;
        }
        // Move the dropped C4 to the player instead of deleting it and giving a new one (deleting
        // C4s around round starts is the WriteEnterPVS crash class).
        var o = target.PlayerPawn.Value?.AbsOrigin;
        if (o == null)
            return;
        bomb.Teleport(new Vector(o.X, o.Y, o.Z + 8.0f), null, new Vector(0, 0, 0));
        coachBombRecoveryPending = true;
        AddTimer(1.0f, () => coachBombRecoveryPending = false, TimerFlags.STOP_ON_MAPCHANGE);
        Log($"[RecoverCoachDroppedBomb] Bomb dropped by coach {coachName} moved to {target.PlayerName}.");
    }

    // The live terrorist (not a coach, not already carrying a bomb) closest to a point: the coach
    // or the dropped bomb. The nearest player is the one the bomb would most likely have reached
    // anyway, so the hand-off does not move it across spawn. No point: the first one found.
    // A random live terrorist (not a coach, not already carrying a bomb), like the engine picks the
    // round's carrier. Used when a coach hands the bomb on: the coach spot is fixed, so the nearest
    // player would be the same one round after round.
    private CCSPlayerController? RandomBombTarget()
    {
        HashSet<CCSPlayerController> coaches = GetAllCoaches();
        var candidates = Utilities.GetPlayers()
            .Where(p => IsPlayerValid(p) && !coaches.Contains(p) && p.TeamNum == (int)CsTeam.Terrorist && p.PawnIsAlive && !HoldsBomb(p))
            .ToList();
        return candidates.Count == 0 ? null : candidates[Random.Shared.Next(candidates.Count)];
    }

    private CCSPlayerController? NearestBombTarget(Vector? from)
    {
        HashSet<CCSPlayerController> coaches = GetAllCoaches();
        CCSPlayerController? best = null;
        float bestDistSq = float.MaxValue;
        foreach (var p in Utilities.GetPlayers())
        {
            if (!IsPlayerValid(p) || coaches.Contains(p) || p.TeamNum != (int)CsTeam.Terrorist || !p.PawnIsAlive || HoldsBomb(p))
                continue;
            var o = p.PlayerPawn.Value?.AbsOrigin;
            if (from == null || o == null)
                return p;
            float d = (o.X - from.X) * (o.X - from.X) + (o.Y - from.Y) * (o.Y - from.Y) + (o.Z - from.Z) * (o.Z - from.Z);
            if (d < bestDistSq)
            {
                bestDistSq = d;
                best = p;
            }
        }
        return best;
    }

    // True when a live player really has this C4 in their inventory. The owner handle alone is not
    // enough: a bomb dropped from a dead coach was seen still pointing at the coach, lying on the
    // ground with only its light showing and impossible to pick up.
    private static bool IsBombCarried(CBasePlayerWeapon c4, List<CCSPlayerController>? players = null)
    {
        foreach (var p in players ?? Utilities.GetPlayers())
        {
            if (p == null || !p.IsValid || !p.PawnIsAlive)
                continue;
            var weapons = p.PlayerPawn.Value?.WeaponServices?.MyWeapons;
            if (weapons == null)
                continue;
            foreach (var h in weapons)
            {
                var w = h.Value;
                if (w != null && w.IsValid && w.Index == c4.Index)
                    return true;
            }
        }
        return false;
    }

    // c4s: the weapon_c4 entities the caller collected in this same pass (CheckStuckBomb); null
    // = look them up here.
    private static bool HoldsBomb(CCSPlayerController player, List<CBasePlayerWeapon>? c4s = null) => FindHeldBomb(player, c4s) != null;

    private readonly List<CBasePlayerWeapon> _stuckBombC4s = new();

    // C4 entities already sent "Kill", by entity handle (index + serial, so a new entity that reuses
    // the slot is not mistaken for it). Several paths hand a coach's bomb on (the given_c4 retries,
    // the pickup event, CheckStuckBomb twice a second, the drop recovery) and two of them could run
    // in the same frame: both found the same C4 before the engine deleted it, both sent "Kill" and
    // both gave out a new bomb. Killing an entity that is already queued for deletion is the
    // WriteEnterPVS / GetEntServerClass crash class (seen right after two hand-offs logged together).
    private static readonly HashSet<uint> c4KillQueued = new();

    private static bool IsBombKillQueued(CBasePlayerWeapon c4) => c4KillQueued.Contains(c4.EntityHandle.Raw);

    // Sends "Kill" once per C4; false when another path already did (then do not hand out a new one).
    private bool QueueBombKill(CBasePlayerWeapon c4)
    {
        uint handle = c4.EntityHandle.Raw;
        if (!c4KillQueued.Add(handle))
            return false;
        c4.AcceptInput("Kill");
        // The engine deletes it at the end of the frame; forget the handle a little later.
        AddTimer(1.0f, () => c4KillQueued.Remove(handle), TimerFlags.STOP_ON_MAPCHANGE);
        return true;
    }

    // The C4 a player carries. The inventory list is checked first; a coach was seen carrying the
    // bomb (it dropped on the freezetime kill) while it was not found there, so every C4 whose
    // owner is this player's pawn counts as well.
    private static CBasePlayerWeapon? FindHeldBomb(CCSPlayerController player, List<CBasePlayerWeapon>? c4s = null)
    {
        var pawn = player.PlayerPawn.Value;
        if (pawn == null || !pawn.IsValid)
            return null;
        var weapons = pawn.WeaponServices?.MyWeapons;
        if (weapons != null)
        {
            foreach (var h in weapons)
            {
                var w = h.Value;
                if (w != null && w.IsValid && w.DesignerName == "weapon_c4" && !IsBombKillQueued(w))
                    return w;
            }
        }
        foreach (var c4 in c4s ?? Utilities.FindAllEntitiesByDesignerName<CBasePlayerWeapon>("weapon_c4"))
        {
            if (c4 != null && c4.IsValid && !IsBombKillQueued(c4) && c4.OwnerEntity.IsValid && c4.OwnerEntity.Index == pawn.Index)
                return c4;
        }
        return null;
    }

    /// <summary>
    /// Moves a coach's C4 to a random live non-coach terrorist: the coach drops it and the dropped
    /// C4 is moved to the carrier, who picks it up (the bomb is never deleted).
    /// A coach must never die holding the bomb: the death drops it at the coach viewing spot,
    /// which is often outside the playable area, and the team loses the bomb for the round.
    /// Returns true when the hand-off was started.
    /// </summary>
    private string lastNoBombTargetLogKey = "";

    private bool HandOffCoachBomb(CCSPlayerController coach, string context)
    {
        if (!IsPlayerValid(coach) || !HoldsBomb(coach))
            return false;

        var target = RandomBombTarget();
        if (target == null)
        {
            // The twice-a-second check and the hand-off retries hit this every time until a terrorist
            // is alive (a coach alone on T, warmup, everyone dead): log it once per coach and round.
            string key = $"{coach.Slot}_{GetRoundNumer()}";
            if (key != lastNoBombTargetLogKey)
            {
                lastNoBombTargetLogKey = key;
                Log($"[HandOffCoachBomb] {context}: no live terrorist to take the bomb from coach {coach.PlayerName}");
            }
            return false;
        }

        var bomb = FindHeldBomb(coach);
        if (bomb == null || coachBombRecoveryPending)
            return false;

        // The bomb is never deleted: killing the coach's C4 and giving the carrier a new one ended
        // the server with "FATAL ERROR: WriteEnterPVS: GetEntServerClass failed" around round
        // (re)starts, even with one kill per C4. Instead the coach drops it through the engine (C4
        // made active first, a frame later the drop) and the dropped C4 is moved to the carrier's
        // feet, where the normal pickup takes it. coachBombRecoveryPending keeps the drop event and
        // the stuck-bomb check off this bomb meanwhile.
        coachBombRecoveryPending = true;
        uint bombHandle = bomb.EntityHandle.Raw;
        SwitchWeaponNative(coach, "weapon_c4");
        Server.NextFrame(() =>
        {
            try
            {
                var c4 = new CHandle<CBasePlayerWeapon>(bombHandle).Value;
                var active = IsPlayerValid(coach) ? coach.PlayerPawn.Value?.WeaponServices?.ActiveWeapon.Value : null;
                if (c4 == null || !c4.IsValid || active == null || !active.IsValid || active.EntityHandle.Raw != bombHandle)
                {
                    // Not in hand (switch refused, coach gone): the retries / the twice-a-second check try again.
                    coachBombRecoveryPending = false;
                    string why = c4 == null || !c4.IsValid ? "bomb gone" : active == null || !active.IsValid ? "no active weapon" : $"active is {active.DesignerName}";
                    string key = $"switch_{coach.Slot}_{GetRoundNumer()}";
                    if (key != lastNoBombTargetLogKey)
                    {
                        lastNoBombTargetLogKey = key;
                        Log($"[HandOffCoachBomb] {context}: could not put the bomb in coach {coach.PlayerName}'s hand ({why}); retrying.");
                    }
                    return;
                }
                coach.DropActiveWeapon();
                Server.NextFrame(() =>
                {
                    try
                    {
                        var dropped = new CHandle<CBasePlayerWeapon>(bombHandle).Value;
                        var o = IsPlayerValid(target) && target.PawnIsAlive && target.TeamNum == (int)CsTeam.Terrorist
                            ? target.PlayerPawn.Value?.AbsOrigin : null;
                        if (dropped != null && dropped.IsValid && !IsBombCarried(dropped) && o != null)
                        {
                            dropped.Teleport(new Vector(o.X, o.Y, o.Z + 8.0f), null, new Vector(0, 0, 0));
                            Log($"[HandOffCoachBomb] {context}: bomb moved from coach {coach.PlayerName} to {target.PlayerName}");
                        }
                        else
                        {
                            Log($"[HandOffCoachBomb] {context}: bomb from coach {coach.PlayerName} not moved (dropped: {dropped?.IsValid == true}, carried: {dropped != null && dropped.IsValid && IsBombCarried(dropped)}, carrier alive: {o != null})");
                        }
                    }
                    catch (Exception e)
                    {
                        Log($"[HandOffCoachBomb] move: {e.Message}");
                    }
                    // Let the pickup land before the drop and stuck-bomb paths look at it again.
                    AddTimer(1.0f, () => coachBombRecoveryPending = false, TimerFlags.STOP_ON_MAPCHANGE);
                });
            }
            catch (Exception e)
            {
                coachBombRecoveryPending = false;
                Log($"[HandOffCoachBomb] drop: {e.Message}");
            }
        });
        return true;
    }

    /// <summary>
    /// A coach is out of the game, so its scoreboard line stays at 0: the end-of-freezetime kill
    /// (and a side-fix suicide) would otherwise add a death and take a point every round. Called on
    /// every round start and from a Post player_death handler, because the engine changes the stats
    /// during the event (a Pre or timer reset lands before the +1).
    /// </summary>
    private void ResetCoachScoreboard(CCSPlayerController coach)
    {
        try
        {
            if (coach == null || !coach.IsValid)
                return;
            var stats = coach.ActionTrackingServices?.MatchStats;
            if (stats != null)
            {
                stats.Kills = 0;
                stats.Deaths = 0;
                stats.Assists = 0;
                stats.Damage = 0;
                stats.HeadShotKills = 0;
                stats.EnemiesFlashed = 0;
                stats.UtilityDamage = 0;
                stats.Objective = 0;
                stats.KillReward = 0;
                stats.CashEarned = 0;
            }
            coach.Score = 0;
            coach.MVPs = 0;
            Utilities.SetStateChanged(coach, "CCSPlayerController", "m_iScore");
            Utilities.SetStateChanged(coach, "CCSPlayerController", "m_iMVPs");
            Utilities.SetStateChanged(coach, "CCSPlayerController", "m_pActionTrackingServices");
        }
        catch (Exception e)
        {
            Log($"[ResetCoachScoreboard] {e.Message}");
        }
    }

    // Post round_mvp / round_end: the engine hands out MVPs and end-of-round points during the
    // event, so every coach is put back to 0 right after.
    public HookResult OnCoachRoundStatsPost()
    {
        try
        {
            if (!matchStarted)
                return HookResult.Continue;
            foreach (var coach in GetAllCoaches())
                ResetCoachScoreboard(coach);
        }
        catch (Exception e)
        {
            Log($"[OnCoachRoundStatsPost FATAL] {e.Message}");
        }
        return HookResult.Continue;
    }

    // Post: runs after the engine counted the coach's death.
    public HookResult OnCoachDeathPost(EventPlayerDeath @event, GameEventInfo info)
    {
        try
        {
            if (!matchStarted)
                return HookResult.Continue;
            var victim = @event.Userid;
            if (victim != null && IsMatchCoach(victim))
                ResetCoachScoreboard(victim);
        }
        catch (Exception e)
        {
            Log($"[OnCoachDeathPost FATAL] {e.Message}");
        }
        return HookResult.Continue;
    }

    public CsTeam GetCoachTeam(CCSPlayerController coach)
    {
        if (matchzyTeam1.coach.Contains(coach))
        {
            if (teamSides[matchzyTeam1] == "CT")
            {
                return CsTeam.CounterTerrorist;
            }
            else if (teamSides[matchzyTeam1] == "TERRORIST")
            {
                return CsTeam.Terrorist;
            }
        }
        if (matchzyTeam2.coach.Contains(coach))
        {
            if (teamSides[matchzyTeam2] == "CT")
            {
                return CsTeam.CounterTerrorist;
            }
            else if (teamSides[matchzyTeam2] == "TERRORIST")
            {
                return CsTeam.Terrorist;
            }
        }
        return CsTeam.Spectator;
    }

    private void HandleCoachTeam(CCSPlayerController playerController)
    {
        if (!IsPlayerValid(playerController))
            return;

        CsTeam oldTeam = GetCoachTeam(playerController);
        if (playerController.Team != oldTeam && (oldTeam == CsTeam.Terrorist || oldTeam == CsTeam.CounterTerrorist))
        {
            // Direct switch - the old upstream flow hopped through Spectator first
            // (ChangeTeam(Spectator) -> ChangeTeam(back)), which is both a ghosting window
            // and a scoreboard flicker. Coaches must never touch the Spectator team.
            // Never ChangeTeam a live pawn (weapon-strip path, other plugins' weapon hooks
            // re-enter -> SIGSEGV): SwitchTeam skips the strip, and a live coach is killed
            // first, like the practice side switch.
            if (playerController.PawnIsAlive)
            {
                // A coach on the wrong side is not in that side's coach list, so the
                // EventPlayerGivenC4 hand-off skipped it. Don't let the suicide drop the bomb;
                // when the C4 was killed, wait a frame for it to be gone before the suicide.
                Action killAndSwitch = () =>
                {
                    if (!IsPlayerValid(playerController) || playerController.Team == oldTeam)
                        return;
                    if (playerController.PawnIsAlive)
                        WithCoachSuicideCashSuppressed(() => playerController.CommitSuicide(false, true));
                    Server.NextFrame(() =>
                    {
                        if (IsPlayerValid(playerController) && playerController.Team != oldTeam)
                            playerController.SwitchTeam(oldTeam);
                    });
                };
                if (HandOffCoachBomb(playerController, "HandleCoachTeam"))
                    Server.NextFrame(killAndSwitch);
                else
                    killAndSwitch();
            }
            else
            {
                playerController.SwitchTeam(oldTeam);
            }
        }
        if (playerController.InGameMoneyServices != null)
            playerController.InGameMoneyServices.Account = 0;
    }

    /// <summary>
    /// Runs a coach suicide with every suicide-related cash rule zeroed, then restores them.
    /// A suicide in CS2 pays a random enemy the kill reward ("An enemy player was awarded
    /// compensation for the suicide of ...", cash_player_killed_enemy_default * _factor), and the
    /// short-handed side can also trigger cash_team_*_shorthanded. Without this every forced
    /// coach suicide gifts the opposing team money. ConVar objects are written directly
    /// (SetConvarValue): Server.ExecuteCommand queues to frame-end, after the inline suicide.
    /// </summary>
    private void WithCoachSuicideCashSuppressed(Action suicide)
    {
        string[] names =
        {
            "mp_suicide_penalty",
            "cash_player_killed_enemy_default",
            "cash_player_killed_enemy_factor",
            "cash_team_bonus_shorthanded",
            "cash_team_loser_bonus_shorthanded",
            "spec_freeze_time",
            "spec_freeze_time_lock",
            "spec_freeze_deathanim_time",
        };
        var saved = new List<(ConVar? cvar, string value)>();
        foreach (string name in names)
        {
            ConVar? cvar = ConVar.Find(name);
            saved.Add((cvar, GetConvarStringValue(cvar)));
            SetConvarValue(cvar, "0");
        }
        try
        {
            suicide();
        }
        finally
        {
            // Restore originals synchronously, even if a suicide threw.
            foreach (var (cvar, value) in saved)
                SetConvarValue(cvar, value);
        }
    }

    private void KillCoaches()
    {
        // The one-shot has fired: drop the reference so HandleCoaches never calls Kill() on a
        // timer the timer system already freed.
        coachKillTimer = null;
        if (isPaused || IsTacticalTimeoutActive())
            return;
        HashSet<CCSPlayerController> coaches = GetBodyCoaches();
        if (coaches.Count == 0)
            return;

        // Take the bomb off any coach first. The hand-off at EventPlayerGivenC4 can miss (no live
        // teammate yet at that frame), and the death below would drop the C4 at the coach viewing
        // spot, often outside the map. The C4 is killed via entity IO, so the suicide waits one
        // frame for it to be gone instead of dropping an entity that is being deleted.
        bool bombMoved = false;
        foreach (var coach in coaches)
        {
            if (coach.TeamNum == (int)CsTeam.Terrorist && coach.PawnIsAlive)
                bombMoved |= HandOffCoachBomb(coach, "KillCoaches");
        }
        if (bombMoved)
            Server.NextFrame(KillCoachesNow);
        else
            KillCoachesNow();
    }

    private void KillCoachesNow()
    {
        if (isPaused || IsTacticalTimeoutActive())
            return;
        HashSet<CCSPlayerController> coaches = GetBodyCoaches();
        if (coaches.Count == 0)
            return;
        WithCoachSuicideCashSuppressed(() =>
        {
            foreach (var coach in coaches)
            {
                if (!IsPlayerValid(coach))
                    continue;
                if (isPaused || IsTacticalTimeoutActive())
                    continue;

                if (!coach.PlayerPawn.IsValid || coach.PlayerPawn.Value == null || coach.PlayerPawn.Value.CBodyComponent?.SceneNode == null)
                    continue;
                // Already dead - nothing to kill (suiciding a dead pawn just risks engine noise).
                if (!coach.PawnIsAlive)
                    continue;

                Position coachPosition = new(coach.PlayerPawn.Value.CBodyComponent.SceneNode.AbsOrigin, coach.PlayerPawn.Value.CBodyComponent.SceneNode.AbsRotation);
                coach.PlayerPawn.Value.Teleport(new Vector(coachPosition.PlayerPosition.X, coachPosition.PlayerPosition.Y, coachPosition.PlayerPosition.Z + 20.0f), coachPosition.PlayerAngle, new Vector(0, 0, 0));
                // The coach body is made untouchable (TakesDamage = false) at placement so
                // teammates cannot hurt the invisible body - but the suicide is itself a damage
                // event, and with TakesDamage off CommitSuicide silently does nothing (observed:
                // "[KillCoaches] Killed ..." logged while the coach stayed alive). Re-enable
                // damage for the kill; the pawn is dead a tick later so it never becomes shootable.
                coach.PlayerPawn.Value.TakesDamage = true;
                coach.PlayerPawn.Value.CommitSuicide(explode: false, force: true);
                // Always logged: the freezetime kill is otherwise completely
                // silent in production logs, which made "coach did not die" impossible to
                // diagnose from a server log.
                Log($"[KillCoaches] Killed coach {coach.PlayerName} during freezetime");
                // Verify with a small delay - the death lands a few ticks after CommitSuicide,
                // so a next-frame check false-positives.
                CCSPlayerController coachRef = coach;
                AddTimer(0.3f, () =>
                {
                    if (IsPlayerValid(coachRef) && coachRef.PawnIsAlive)
                        Log($"[KillCoaches] WARNING: {coachRef.PlayerName} still alive after CommitSuicide");
                });
            }
        });
    }

    /// <summary>
    /// Admin tool: capture the caller's current position + view angle and append it as a coach
    /// viewing spot for the current map/side, then persist to spawns/coach/{map}.json. Lets server
    /// owners build the coach-spawn file in-game instead of editing JSON by hand. Side defaults to
    /// the caller's team; pass "t"/"ct" to override.
    /// </summary>
    [ConsoleCommand("css_savecoachspawn", "Save your current position as a coach viewing spawn for this map")]
    [CommandHelper(minArgs: 0, usage: "[t|ct]", whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void OnSaveCoachSpawnCommand(CCSPlayerController? player, CommandInfo command)
    {
        HandleSaveCoachSpawnCommand(player, command.ArgCount > 1 ? command.GetArg(1) : "");
    }

    public void HandleSaveCoachSpawnCommand(CCSPlayerController? player, string sideArg)
    {
        if (!IsPlayerAdmin(player, "css_savecoachspawn", "@css/config"))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.utility.dontpermission"));
            return;
        }
        if (!IsPlayerValid(player) || !player!.PlayerPawn.IsValid || player.PlayerPawn.Value?.CBodyComponent?.SceneNode == null)
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.mustbealive"));
            return;
        }

        // Resolve side: explicit arg wins, else caller's current team.
        string side = sideArg.Trim().ToLower();
        byte team;
        if (side == "t")
            team = (byte)CsTeam.Terrorist;
        else if (side == "ct")
            team = (byte)CsTeam.CounterTerrorist;
        else if (player.TeamNum == (byte)CsTeam.Terrorist || player.TeamNum == (byte)CsTeam.CounterTerrorist)
            team = player.TeamNum;
        else
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.saveusage"));
            return;
        }

        // Sync in-memory set with disk before editing (keeps the OTHER side's saved spot intact).
        if (!HasCoachSpawns())
            GetCoachSpawns();

        Vector origin = player.PlayerPawn.Value.CBodyComponent.SceneNode.AbsOrigin;
        // Save the VIEW angle (EyeAngles), not the body AbsRotation (pitch is always 0 on a standing
        // pawn) - so an elevated overview spot keeps its downward look when the coach is placed there.
        QAngle angle = player.PlayerPawn.Value.EyeAngles;

        // REPLACE this side's spot (one spot per side). Appending stacked duplicates: re-running to
        // adjust a spot left the old spot at index 0, which is exactly the one the coach then used.
        coachSpawns[team] = new List<Position> { new Position(origin, angle) };

        if (SaveCoachSpawnsFile())
        {
            string sideName = team == (byte)CsTeam.Terrorist ? "T" : "CT";
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.spawnsaved", sideName, Server.MapName, origin.X.ToString("F0"), origin.Y.ToString("F0"), origin.Z.ToString("F0")));
            _coachSpawnsLoadedMap = "";   // force reload on next placement
        }
        else
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.spawnsavefailed"));
        }
    }

    /// <summary>
    /// Admin tool: delete every saved coach viewing spawn for the current map (both sides) and
    /// remove the on-disk file so you can rebuild from scratch.
    /// </summary>
    [ConsoleCommand("css_clearcoachspawns", "Clear all coach viewing spawns for this map")]
    [CommandHelper(minArgs: 0, usage: "", whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void OnClearCoachSpawnsCommand(CCSPlayerController? player, CommandInfo command)
    {
        HandleClearCoachSpawnsCommand(player);
    }

    public void HandleClearCoachSpawnsCommand(CCSPlayerController? player)
    {
        if (!IsPlayerAdmin(player, "css_clearcoachspawns", "@css/config"))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.utility.dontpermission"));
            return;
        }

        coachSpawns = GetEmptySpawnsData();
        _coachSpawnsLoadedMap = "";
        try
        {
            string path = Path.Combine(CoachSpawnsDir(), $"{Server.MapName}.json");
            if (File.Exists(path))
                File.Delete(path);
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.spawnscleared", Server.MapName));
        }
        catch (Exception ex)
        {
            Log($"[OnClearCoachSpawnsCommand] Error deleting coach spawn file: {ex.Message}");
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.spawnsclearfailed"));
        }
    }

    /// <summary>
    /// Admin tool: report how many coach viewing spawns are currently loaded for each side.
    /// </summary>
    [ConsoleCommand("css_listcoachspawns", "List loaded coach viewing spawns for this map")]
    [CommandHelper(minArgs: 0, usage: "", whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void OnListCoachSpawnsCommand(CCSPlayerController? player, CommandInfo command)
    {
        HandleListCoachSpawnsCommand(player);
    }

    public void HandleListCoachSpawnsCommand(CCSPlayerController? player)
    {
        if (!IsPlayerAdmin(player, "css_listcoachspawns", "@css/config"))
        {
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.utility.dontpermission"));
            return;
        }

        if (!HasCoachSpawns())
            GetCoachSpawns();

        int ct = coachSpawns.TryGetValue((byte)CsTeam.CounterTerrorist, out List<Position>? ctList) ? ctList.Count : 0;
        int t = coachSpawns.TryGetValue((byte)CsTeam.Terrorist, out List<Position>? tList) ? tList.Count : 0;
        ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.spawnslist", Server.MapName, ct, t));
    }

    /// <summary>
    /// Serializes the in-memory <see cref="coachSpawns"/> set to spawns/coach/{map}.json in the
    /// same shape <see cref="GetCoachSpawns"/> reads back ({ teamNum: [ { Vector, QAngle } ] }).
    /// Returns true on success.
    /// </summary>
    private bool SaveCoachSpawnsFile()
    {
        try
        {
            string dir = CoachSpawnsDir();
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"{Server.MapName}.json");

            var outData = new Dictionary<string, List<Dictionary<string, string>>>();
            foreach (var entry in coachSpawns)
            {
                if (entry.Value == null || entry.Value.Count == 0)
                    continue;
                var positions = new List<Dictionary<string, string>>();
                foreach (Position pos in entry.Value)
                {
                    positions.Add(
                        new Dictionary<string, string>
                        {
                            ["Vector"] = string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} {2:F2}", pos.PlayerPosition.X, pos.PlayerPosition.Y, pos.PlayerPosition.Z),
                            ["QAngle"] = string.Format(CultureInfo.InvariantCulture, "{0:F2} {1:F2} {2:F2}", pos.PlayerAngle.X, pos.PlayerAngle.Y, pos.PlayerAngle.Z),
                        }
                    );
                }
                outData[entry.Key.ToString()] = positions;
            }

            string json = JsonSerializer.Serialize(outData, JsonIndented);
            File.WriteAllText(path, json);
            Log($"[SaveCoachSpawnsFile] Wrote coach spawns for {Server.MapName} to {path}");
            return true;
        }
        catch (Exception ex)
        {
            Log($"[SaveCoachSpawnsFile] Error: {ex.Message}");
            return false;
        }
    }

    // The coach-spawns directory, resolved case-insensitively. ModuleDirectory is whatever casing the
    // plugin folder happens to have (MatchZy vs matchzy); on case-sensitive Linux a read written under
    // one casing would be invisible under the other. Prefer an EXISTING sibling dir that matches the
    // plugin-folder name case-insensitively (lowercase wins if both exist), so read + write always
    // agree. Cached per session.
    private string? _coachSpawnsDirCache;
    private string CoachSpawnsDir()
    {
        if (_coachSpawnsDirCache != null)
            return _coachSpawnsDirCache;
        string baseDir = ModuleDirectory;
        try
        {
            string parent = Path.GetDirectoryName(ModuleDirectory.TrimEnd('/', '\\')) ?? "";
            string leaf = Path.GetFileName(ModuleDirectory.TrimEnd('/', '\\'));
            if (Directory.Exists(parent))
            {
                var matches = Directory.GetDirectories(parent)
                    .Where(d => string.Equals(Path.GetFileName(d), leaf, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => Path.GetFileName(d))   // lowercase sorts after uppercase; take lowercase first below
                    .ToList();
                // Prefer an all-lowercase match ("matchzy") if present, else the DLL's own dir.
                var lower = matches.FirstOrDefault(d => Path.GetFileName(d) == leaf.ToLowerInvariant());
                baseDir = lower ?? (matches.Count > 0 ? matches[0] : ModuleDirectory);
            }
        }
        catch (Exception e)
        {
            Log($"[CoachSpawnsDir] resolve failed, using ModuleDirectory: {e.Message}");
        }
        _coachSpawnsDirCache = Path.Combine(baseDir, "spawns", "coach");
        return _coachSpawnsDirCache;
    }

    // Resolve the coach viewing spot for a side EXACTLY as OnCoachPlayerSpawn would (mode 1: JSON
    // override then computed; mode 2: always computed). Used by .showcoachspawns so what you see is
    // what the coach gets. Returns null if nothing resolves.
    private Position? ResolveCoachSpot(byte team)
    {
        // Always reload from disk (coachSpawns.Count is always 2 - both team keys are pre-created -
        // so a "Count == 0" guard never reloaded, and a hand-edited JSON never showed up). Cheap; this
        // is a debug/visualization path.
        GetCoachSpawns();
        if (coachingMode.Value != 2
            && coachSpawns.TryGetValue(team, out List<Position>? list) && list != null && list.Count > 0)
            return list[0];
        return TryGetBehindTeamCoachSpawn(team, 0, out Position p) ? p : null;
    }

    private readonly List<CBaseEntity> _coachSpawnViz = new();
    private bool _coachSpawnVizOn;
    // Map that coachSpawns was last loaded for (reload the JSON only on a map change). "" forces reload.
    private string _coachSpawnsLoadedMap = "";

    [ConsoleCommand("css_showcoachspawns", "Show the coach viewing spot for both sides in-world")]
    public void OnShowCoachSpawnsCommand(CCSPlayerController? player, CommandInfo? command)
    {
        if (!IsPlayerValid(player))
            return;
        if (!IsPlayerAdmin(player, "css_showcoachspawns", "@css/config"))
        {
            SendPlayerNotAdminMessage(player);
            return;
        }

        if (_coachSpawnVizOn)
        {
            ClearCoachSpawnViz();
            ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.coachmsg.markershidden"));
            return;
        }

        int shown = 0;
        foreach (var (team, name, col) in new[]
        {
            ((byte)CsTeam.CounterTerrorist, "CT", System.Drawing.Color.DeepSkyBlue),
            ((byte)CsTeam.Terrorist, "T", System.Drawing.Color.Orange),
        })
        {
            Position? spot = ResolveCoachSpot(team);
            if (spot == null)
                continue;
            DrawCoachSpawnMarker(spot.PlayerPosition, spot.PlayerAngle, $"COACH {name}", col);
            shown++;
        }
        _coachSpawnVizOn = shown > 0;
        ReplyToUserCommand(player, shown > 0
            ? Localizer.ForPlayer(player, "matchzy.coachmsg.markersshowing", shown)
            : Localizer.ForPlayer(player, "matchzy.coachmsg.nospot"));
    }

    private void DrawCoachSpawnMarker(Vector pos, QAngle ang, string label, System.Drawing.Color color)
    {
        // Tall vertical beam at the spot.
        var beam = Utilities.CreateEntityByName<CBeam>("beam");
        if (beam != null)
        {
            beam.LifeState = 1;
            beam.Width = 3.0f;
            beam.Render = color;
            beam.EndPos.X = pos.X;
            beam.EndPos.Y = pos.Y;
            beam.EndPos.Z = pos.Z + 72.0f;
            beam.Teleport(new Vector(pos.X, pos.Y, pos.Z), new QAngle(0, 0, 0), new Vector(0, 0, 0));
            beam.DispatchSpawn();
            _coachSpawnViz.Add(beam);
        }

        // Billboard label above it (same proven CPointWorldText setup as the grenade library markers).
        var text = Utilities.CreateEntityByName<CPointWorldText>("point_worldtext");
        if (text != null)
        {
            text.MessageText = label;
            text.Color = color;
            text.FontName = "Arial Bold";
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_bEnabled", true);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flFontSize", 60.0f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flWorldUnitsPerPx", 0.25f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_bFullbright", true);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_bDrawBackground", true);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flBackgroundBorderWidth", 6.0f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_flBackgroundBorderHeight", 4.0f);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nJustifyHorizontal", 1);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nJustifyVertical", 1);
            Schema.SetSchemaValue(text.Handle, "CPointWorldText", "m_nReorientMode", 1); // billboard
            text.Teleport(new Vector(pos.X, pos.Y, pos.Z + 90.0f), new QAngle(0, ang.Y, 90), new Vector(0, 0, 0));
            text.DispatchSpawn();
            _coachSpawnViz.Add(text);
        }
    }

    private void ClearCoachSpawnViz()
    {
        foreach (var e in _coachSpawnViz)
            if (e != null && e.IsValid)
                SafeRemoveEntity(e, "coachviz");
        _coachSpawnViz.Clear();
        _coachSpawnVizOn = false;
    }

    // On a map change the marker entities are gone but _coachSpawnVizOn was still true. If markers
    // were on, redraw them for the NEW map (after a delay so spawn entities exist); otherwise just
    // drop the stale handles.
    public void RefreshCoachSpawnVizOnMapStart()
    {
        _coachSpawnViz.Clear();   // handles from the old map are dead
        if (!_coachSpawnVizOn)
            return;
        _coachSpawnVizOn = false; // let the redraw re-set it
        AddTimer(2.0f, () =>
        {
            try
            {
                int shown = 0;
                foreach (var (team, name, col) in new[]
                {
                    ((byte)CsTeam.CounterTerrorist, "CT", System.Drawing.Color.DeepSkyBlue),
                    ((byte)CsTeam.Terrorist, "T", System.Drawing.Color.Orange),
                })
                {
                    Position? spot = ResolveCoachSpot(team);
                    if (spot == null)
                        continue;
                    DrawCoachSpawnMarker(spot.PlayerPosition, spot.PlayerAngle, $"COACH {name}", col);
                    shown++;
                }
                _coachSpawnVizOn = shown > 0;
            }
            catch (Exception e)
            {
                Log($"[CoachSpawnViz] map-start redraw: {e.Message}");
            }
        });
    }

    private void GetCoachSpawns()
    {
        coachSpawns = GetEmptySpawnsData();
        try
        {
            string spawnsConfigPath = Path.Combine(CoachSpawnsDir(), $"{Server.MapName}.json");

            if (!File.Exists(spawnsConfigPath))
            {
                Log($"[GetCoachSpawns] Coach spawn file not found: {spawnsConfigPath}");
                return;
            }

            string spawnsConfig = File.ReadAllText(spawnsConfigPath);

            var jsonDictionary = JsonSerializer.Deserialize<Dictionary<string, List<Dictionary<string, string>>>>(spawnsConfig);
            if (jsonDictionary is null)
            {
                Log($"[GetCoachSpawns] Failed to deserialize coach spawns JSON for map {Server.MapName}");
                return;
            }

            foreach (var entry in jsonDictionary)
            {
                if (!byte.TryParse(entry.Key, out byte team))
                {
                    Log($"[GetCoachSpawns] Invalid team ID in JSON: {entry.Key}");
                    continue;
                }

                List<Position> positionList = new(64);

                foreach (var positionData in entry.Value)
                {
                    try
                    {
                        string[] vectorArray = positionData["Vector"].Split(' ');
                        string[] angleArray = positionData["QAngle"].Split(' ');

                        // Parse position and angle with Invariant culture to handle both "." and "," as decimal separators
                        // Also remove any remaining commas used as thousands separators
                        float x = float.Parse(vectorArray[0].Replace(",", ""), CultureInfo.InvariantCulture);
                        float y = float.Parse(vectorArray[1].Replace(",", ""), CultureInfo.InvariantCulture);
                        float z = float.Parse(vectorArray[2].Replace(",", ""), CultureInfo.InvariantCulture);

                        float pitch = float.Parse(angleArray[0].Replace(",", ""), CultureInfo.InvariantCulture);
                        float yaw = float.Parse(angleArray[1].Replace(",", ""), CultureInfo.InvariantCulture);
                        float roll = float.Parse(angleArray[2].Replace(",", ""), CultureInfo.InvariantCulture);

                        Vector vector = new(x, y, z);
                        QAngle qAngle = new(pitch, yaw, roll);

                        Position position = new(vector, qAngle);

                        positionList.Add(position);
                    }
                    catch (Exception ex)
                    {
                        Log($"[GetCoachSpawns] Error parsing position data for team {entry.Key}: {ex.Message}");
                    }
                }

                if (positionList.Count > 0)
                {
                    coachSpawns[team] = positionList;
                }
            }

            int totalSpawns = coachSpawns[(byte)CsTeam.CounterTerrorist].Count + coachSpawns[(byte)CsTeam.Terrorist].Count;
            if (totalSpawns > 0)
            {
                Log($"[GetCoachSpawns] Loaded {coachSpawns[(byte)CsTeam.CounterTerrorist].Count} CT and {coachSpawns[(byte)CsTeam.Terrorist].Count} T coach spawns for map {Server.MapName}");
            }
            else
            {
                Log($"[GetCoachSpawns] No valid coach spawns found in {Server.MapName}.json");
            }
        }
        catch (Exception ex)
        {
            Log($"[GetCoachSpawns] FATAL error loading coach spawns for map {Server.MapName}: {ex.Message}");
        }
    }

    // Reads a team's optional "coaches" roster. Accepts the same shapes as "players": an object
    // keyed by SteamID ({"765...": "Name"}) or an array of SteamIDs. A bot team takes no coaches.
    private JToken? CoachRosterFrom(JToken team)
    {
        JToken? coaches = team["coaches"];
        if (coaches == null || coaches.Type == JTokenType.Null || IsBotTeamToken(team))
            return null;
        if (coaches.Type != JTokenType.Object && coaches.Type != JTokenType.Array)
        {
            Log("[LOADMATCH] Ignoring \"coaches\": it must be an object keyed by SteamID or an array of SteamIDs.");
            return null;
        }
        return coaches;
    }

    // The team whose "coaches" roster lists this SteamID, or null. Always null while coaching
    // is disabled, so a listed coach is then treated like anyone else not in the match.
    private Team? GetRosteredCoachTeam(ulong steamId)
    {
        if (!coachEnabled.Value)
            return null;
        if (!matchzyTeam1.botTeam && LookupRosterEntry(matchzyTeam1.teamCoaches, steamId))
            return matchzyTeam1;
        if (!matchzyTeam2.botTeam && LookupRosterEntry(matchzyTeam2.teamCoaches, steamId))
            return matchzyTeam2;
        return null;
    }

    // Makes a player listed under a team's "coaches" that team's coach. Idempotent: called on
    // connect and from UpdatePlayersMap. A SteamID listed as a player too plays instead.
    private void AssignRosteredCoach(CCSPlayerController player)
    {
        if (player == null || !player.IsValid || player.IsBot || player.IsHLTV)
            return;
        Team? coachTeam = GetRosteredCoachTeam(player.SteamID);
        if (coachTeam == null)
            return;
        if (LookupRosterEntry(matchzyTeam1.teamPlayers, player.SteamID) || LookupRosterEntry(matchzyTeam2.teamPlayers, player.SteamID))
            return;
        if (matchzyTeam1.coach.Contains(player) || matchzyTeam2.coach.Contains(player))
            return;

        // matchzy_coaching_mode 3: a listed coach is a spectator coach, never a body coach. The
        // start (move to Spectator) waits until the player is on a team; the player_team event
        // queues it again when they get one.
        if (coachingMode.Value == 3)
        {
            QueueRosteredSpectatorCoach(player);
            return;
        }

        coachTeam.coach.Add(player);
        ResetCoachScoreboard(player);
        ApplyClanTag(player, $"{coachTeam.teamName} COACH");
        if (player.InGameMoneyServices != null)
            player.InGameMoneyServices.Account = 0;
        Server.NextFrame(EnforceCompetitiveTeammateColors);
        PrintLocalizedToAll("matchzy.coach.announce", player.PlayerName, coachTeam.teamName);
    }
}
