using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Cvars;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.UserMessages;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy
{
    // Knife round side choice as the game's own vote panel (matchzy_knife_side_vote).
    //
    // After the knife round the winning team gets the yes/no vote of the game on screen
    // ("Swap the teams?", in each player's own language): F1 = switch sides, F2 = stay.
    // The server does not call a real vote. It borrows the vote controller: marks an issue as
    // running so the engine accepts the clients' "vote" command, sends the VoteStart user
    // message to the winning team and reads the counts back when vote_cast fires. The outcome
    // is applied by MatchZy (the same as .switch / .stay), never by the engine's own issue.
    //
    // .stay / .switch / .ct / .t keep working while the vote runs; the first decision ends it.
    // No vote cast when the time is up: the panel closes and the chat commands and the normal
    // side selection time limit decide, as without the vote.
    public partial class MatchZy
    {
        private const int KsvUserMessageVoteStart = 346; // CS_UM_VoteStart
        private const int KsvUserMessageVotePass = 347;  // CS_UM_VotePass
        private const int KsvUserMessageVoteFailed = 348; // CS_UM_VoteFailed
        private const int KsvCallerServer = 99;
        private const int KsvVoteUncast = 5;
        // Any valid issue index: the engine only takes a client's vote while an issue is active.
        private const int KsvBorrowedIssueIndex = 2;
        private const int KsvFailedGeneric = 0;
        private const int KsvFailedYesMustExceedNo = 3;
        private const float KsvStartDelaySeconds = 3.0f;
        private const float KsvDurationSeconds = 30.0f;

        private bool _knifeSideVoteActive;
        private int _knifeSideVoteId;
        private int _knifeSideVoteVoters;
        private CounterStrikeSharp.API.Modules.Timers.Timer? _knifeSideVoteTimer;
        private CounterStrikeSharp.API.Modules.Timers.Timer? _knifeSideVoteKeepAlive;
        // Slot -> answer (0 = yes / switch, 1 = no / stay) of the players asked. Counted here and
        // not read from the controller: the engine clears its own counts when it closes the issue.
        private readonly Dictionary<int, int> _knifeSideVoteAnswers = new();
        private readonly HashSet<int> _knifeSideVoteSlots = new();
        private float _knifeSideVoteStartedAt;
        private int _knifeSideVoteReopens;
        // sv_allow_votes as it was before the vote, null while MatchZy has not touched it.
        private bool? _knifeSideVotePrevAllowVotes;
        private const float KsvKeepAliveSeconds = 0.5f;
        private const int KsvMaxReopens = 12;

        private void RegisterKnifeSideVote()
        {
            RegisterEventHandler<EventVoteCast>((@event, info) =>
            {
                try
                {
                    if (_knifeSideVoteActive)
                    {
                        var voter = @event.Userid;
                        if (voter != null && voter.IsValid && _knifeSideVoteSlots.Contains(voter.Slot)
                            && (@event.VoteOption == 0 || @event.VoteOption == 1))
                            _knifeSideVoteAnswers[voter.Slot] = @event.VoteOption;
                        OnKnifeSideVoteCast();
                    }
                }
                catch (Exception e)
                {
                    Log($"[EventVoteCast FATAL] {e}");
                }
                return HookResult.Continue;
            });
        }

        private static CVoteController? FindVoteController()
        {
            CVoteController? found = null;
            foreach (var c in Utilities.FindAllEntitiesByDesignerName<CVoteController>("vote_controller"))
            {
                if (c != null && c.IsValid)
                    found = c;
            }
            return found;
        }

        // Called when side selection starts (StartAfterKnifeWarmup).
        private void QueueKnifeSideVote()
        {
            if (!knifeSideVote.Value)
                return;
            int id = ++_knifeSideVoteId;
            _knifeSideVoteTimer?.Kill();
            // A moment after the round end, so the panel does not come up under the round end banner.
            _knifeSideVoteTimer = AddTimer(KsvStartDelaySeconds, () =>
            {
                _knifeSideVoteTimer = null;
                if (id != _knifeSideVoteId || !isSideSelectionPhase)
                    return;
                try
                {
                    StartKnifeSideVote();
                }
                catch (Exception e)
                {
                    // The chat commands still decide.
                    _knifeSideVoteActive = false;
                    RestoreAllowVotesAfterKnifeSideVote();
                    Log($"[KnifeSideVote] Could not start the vote: {e}");
                }
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        private void StartKnifeSideVote()
        {
            var controller = FindVoteController();
            if (controller == null)
            {
                Log("[KnifeSideVote] No vote_controller entity, side choice by chat commands only.");
                return;
            }

            var voters = new RecipientFilter();
            _knifeSideVoteSlots.Clear();
            _knifeSideVoteAnswers.Clear();
            foreach (var p in Utilities.GetPlayers())
            {
                if (IsHumanPlayerValid(p) && p.TeamNum == knifeWinner)
                {
                    voters.Add(p);
                    _knifeSideVoteSlots.Add(p.Slot);
                }
            }
            if (voters.Count == 0)
                return;
            _knifeSideVoteStartedAt = Server.CurrentTime;
            _knifeSideVoteReopens = 0;

            AllowVotesForKnifeSideVote();
            ResetVoteController(controller);
            OpenBorrowedIssue(controller, voters.Count);

            _knifeSideVoteActive = true;
            _knifeSideVoteVoters = voters.Count;
            FireVoteChanged(0, 0, voters.Count);

            SendKnifeSideVoteStart(voters);

            PrintLocalizedToAll("matchzy.knife.sidevote", knifeWinnerName);
            Log($"[KnifeSideVote] Started for {knifeWinnerName}, {voters.Count} voter(s).");

            int id = _knifeSideVoteId;
            _knifeSideVoteKeepAlive?.Kill();
            _knifeSideVoteKeepAlive = AddTimer(KsvKeepAliveSeconds, () =>
            {
                try
                {
                    KeepKnifeSideVoteOpen(id);
                }
                catch (Exception e)
                {
                    Log($"[KnifeSideVote] Keep-alive failed: {e.Message}");
                    _knifeSideVoteKeepAlive?.Kill();
                    _knifeSideVoteKeepAlive = null;
                }
            }, TimerFlags.REPEAT | TimerFlags.STOP_ON_MAPCHANGE);
            _knifeSideVoteTimer?.Kill();
            _knifeSideVoteTimer = AddTimer(KsvDurationSeconds, () =>
            {
                _knifeSideVoteTimer = null;
                if (id != _knifeSideVoteId || !_knifeSideVoteActive)
                    return;
                try
                {
                    OnKnifeSideVoteTimeUp();
                }
                catch (Exception e)
                {
                    _knifeSideVoteActive = false;
                    RestoreAllowVotesAfterKnifeSideVote();
                    Log($"[KnifeSideVote] Time up handling failed: {e}");
                }
            }, TimerFlags.STOP_ON_MAPCHANGE);
        }

        // The engine drops every client vote while sv_allow_votes is 0 (first check of its vote
        // cast code), and the live cfgs set it to 0. On for the time the panel is up, then back.
        // A player cannot call a vote of their own meanwhile: an issue is already running.
        private void AllowVotesForKnifeSideVote()
        {
            try
            {
                var cv = ConVar.Find("sv_allow_votes");
                if (cv == null)
                    return;
                bool was = cv.GetPrimitiveValue<bool>();
                if (was)
                    return;
                _knifeSideVotePrevAllowVotes ??= was;
                cv.SetValue(true);
            }
            catch (Exception e)
            {
                Log($"[KnifeSideVote] sv_allow_votes on: {e.Message}");
            }
        }

        private void RestoreAllowVotesAfterKnifeSideVote()
        {
            if (_knifeSideVotePrevAllowVotes is not bool was)
                return;
            _knifeSideVotePrevAllowVotes = null;
            try
            {
                ConVar.Find("sv_allow_votes")?.SetValue(was);
            }
            catch (Exception e)
            {
                Log($"[KnifeSideVote] sv_allow_votes restore: {e.Message}");
            }
        }

        private static void SendKnifeSideVoteStart(RecipientFilter to)
        {
            var start = UserMessage.FromId(KsvUserMessageVoteStart);
            start.SetInt("team", -1);
            start.SetInt("player_slot", KsvCallerServer);
            start.SetInt("vote_type", -1);
            start.SetString("disp_str", "#SFUI_vote_swap_teams");
            start.SetString("details_str", "");
            start.SetBool("is_yes_no_vote", true);
            start.Send(to);
        }

        private (int Yes, int No) KnifeSideVoteCounts()
        {
            int yes = 0, no = 0;
            foreach (var a in _knifeSideVoteAnswers.Values)
            {
                if (a == 0) yes++;
                else no++;
            }
            return (yes, no);
        }

        // The engine closes the borrowed issue on its own schedule, and the panel goes with it.
        // While MatchZy's vote runs the issue is opened again and the panel sent again to the
        // players who have not answered yet.
        private void KeepKnifeSideVoteOpen(int id)
        {
            if (id != _knifeSideVoteId || !_knifeSideVoteActive)
            {
                _knifeSideVoteKeepAlive?.Kill();
                _knifeSideVoteKeepAlive = null;
                return;
            }
            if (!isSideSelectionPhase)
            {
                CancelKnifeSideVote();
                return;
            }
            var controller = FindVoteController();
            if (controller == null || controller.ActiveIssueIndex == KsvBorrowedIssueIndex)
                return;
            if (_knifeSideVoteReopens >= KsvMaxReopens)
                return;
            _knifeSideVoteReopens++;
            Log($"[KnifeSideVote] The engine closed the issue {Server.CurrentTime - _knifeSideVoteStartedAt:0.0} s in (index {controller.ActiveIssueIndex}), reopening ({_knifeSideVoteReopens}).");

            OpenBorrowedIssue(controller, _knifeSideVoteVoters);
            var (yes, no) = KnifeSideVoteCounts();
            FireVoteChanged(yes, no, _knifeSideVoteVoters);

            var pending = new RecipientFilter();
            foreach (var p in Utilities.GetPlayers())
            {
                if (IsHumanPlayerValid(p) && _knifeSideVoteSlots.Contains(p.Slot) && !_knifeSideVoteAnswers.ContainsKey(p.Slot))
                    pending.Add(p);
            }
            if (pending.Count > 0)
                SendKnifeSideVoteStart(pending);
        }

        private static void ResetVoteController(CVoteController controller)
        {
            for (int i = 0; i < controller.VotesCast.Length; i++)
                controller.VotesCast[i] = KsvVoteUncast;
            for (int i = 0; i < controller.VoteOptionCount.Length; i++)
                controller.VoteOptionCount[i] = 0;
        }

        // The controller as a running yes/no vote. Without m_bIsYesNoVote the engine refuses the
        // clients' votes ("Trying to resolve a vote that is not a YES/NO vote") and vote_cast never
        // fires. m_iOnlyTeamToVote -1: who may vote is decided by who gets the panel.
        private void OpenBorrowedIssue(CVoteController controller, int voters)
        {
            controller.PotentialVotes = voters;
            controller.IsYesNoVote = true;
            controller.OnlyTeamToVote = -1;
            controller.ActiveIssueIndex = KsvBorrowedIssueIndex;
            NotifyVoteController(controller);
        }

        private void NotifyVoteController(CVoteController controller)
        {
            try
            {
                Utilities.SetStateChanged(controller, "CVoteController", "m_iActiveIssueIndex");
                Utilities.SetStateChanged(controller, "CVoteController", "m_nPotentialVotes");
                Utilities.SetStateChanged(controller, "CVoteController", "m_bIsYesNoVote");
                Utilities.SetStateChanged(controller, "CVoteController", "m_iOnlyTeamToVote");
            }
            catch (Exception e)
            {
                Log($"[KnifeSideVote] SetStateChanged: {e.Message}");
            }
        }

        // The counts on the panel come from this event, not from the entity.
        private static void FireVoteChanged(int yes, int no, int potential)
        {
            var ev = NativeAPI.CreateEvent("vote_changed", true);
            NativeAPI.SetEventInt(ev, "vote_option1", yes);
            NativeAPI.SetEventInt(ev, "vote_option2", no);
            NativeAPI.SetEventInt(ev, "vote_option3", 0);
            NativeAPI.SetEventInt(ev, "vote_option4", 0);
            NativeAPI.SetEventInt(ev, "vote_option5", 0);
            NativeAPI.SetEventInt(ev, "potentialVotes", potential);
            NativeAPI.FireEvent(ev, false);
        }

        // vote_cast. Nothing is closed in here: the engine fires this event from the middle of its
        // vote cast code and afterwards indexes its issue list with m_iActiveIssueIndex again.
        // Setting it to -1 inside the event made that read a wild pointer and crashed the server.
        // The decision is taken on the next frame.
        private void OnKnifeSideVoteCast()
        {
            int id = _knifeSideVoteId;
            Server.NextFrame(() =>
            {
                if (id != _knifeSideVoteId || !_knifeSideVoteActive)
                    return;
                try
                {
                    EvaluateKnifeSideVote();
                }
                catch (Exception e)
                {
                    Log($"[KnifeSideVote] Evaluate failed: {e}");
                }
            });
        }

        private void EvaluateKnifeSideVote()
        {
            if (!isSideSelectionPhase)
            {
                CancelKnifeSideVote();
                return;
            }
            var (yes, no) = KnifeSideVoteCounts();
            int n = _knifeSideVoteVoters;
            FireVoteChanged(yes, no, n);

            // Decided as soon as the other answer cannot win any more. A tie stays.
            if (yes * 2 > n)
                FinishKnifeSideVote(switchSides: true);
            else if (no * 2 >= n)
                FinishKnifeSideVote(switchSides: false);
        }

        private void OnKnifeSideVoteTimeUp()
        {
            if (!isSideSelectionPhase)
            {
                CancelKnifeSideVote();
                return;
            }
            var (yes, no) = KnifeSideVoteCounts();
            if (yes + no == 0)
            {
                // Nobody voted: the panel closes, .stay / .switch and the time limit decide.
                CancelKnifeSideVote();
                return;
            }
            FinishKnifeSideVote(switchSides: yes > no);
        }

        private void FinishKnifeSideVote(bool switchSides)
        {
            if (!_knifeSideVoteActive)
                return;
            CloseKnifeSideVote(passed: switchSides, failReason: KsvFailedYesMustExceedNo);
            Log($"[KnifeSideVote] {knifeWinnerName}: {(switchSides ? "switch" : "stay")}.");
            // Out of the event: StartLive runs cfgs and restarts the game.
            Server.NextFrame(() =>
            {
                if (!isSideSelectionPhase)
                    return;
                SideSelectionTimer?.Kill();
                SideSelectionTimer = null;
                if (switchSides)
                {
                    Server.ExecuteCommand("mp_swapteams;");
                    SwapSidesInTeamData(true);
                    PrintLocalizedToAll("matchzy.knife.decidedtoswitch", knifeWinnerName);
                }
                else
                {
                    PrintLocalizedToAll("matchzy.knife.decidedtostay", knifeWinnerName);
                }
                StartLive();
            });
        }

        // Side selection ended another way (.stay / .switch, time limit, match reset): close the panel.
        private void CancelKnifeSideVote()
        {
            _knifeSideVoteId++;
            _knifeSideVoteTimer?.Kill();
            _knifeSideVoteTimer = null;
            _knifeSideVoteKeepAlive?.Kill();
            _knifeSideVoteKeepAlive = null;
            RestoreAllowVotesAfterKnifeSideVote();
            if (!_knifeSideVoteActive)
                return;
            try
            {
                CloseKnifeSideVote(passed: false, failReason: KsvFailedGeneric);
            }
            catch (Exception e)
            {
                _knifeSideVoteActive = false;
                Log($"[KnifeSideVote] Cancel failed: {e.Message}");
            }
        }

        private void CloseKnifeSideVote(bool passed, int failReason)
        {
            _knifeSideVoteActive = false;
            _knifeSideVoteId++;
            _knifeSideVoteTimer?.Kill();
            _knifeSideVoteTimer = null;
            _knifeSideVoteKeepAlive?.Kill();
            _knifeSideVoteKeepAlive = null;
            RestoreAllowVotesAfterKnifeSideVote();

            var controller = FindVoteController();
            if (controller != null)
            {
                controller.ActiveIssueIndex = -1;
                NotifyVoteController(controller);
            }

            var everyone = new RecipientFilter();
            everyone.AddAllPlayers();
            if (passed)
            {
                var pass = UserMessage.FromId(KsvUserMessageVotePass);
                pass.SetInt("team", -1);
                pass.SetInt("vote_type", 2);
                pass.SetString("disp_str", "#SFUI_vote_passed_swap_teams");
                pass.SetString("details_str", "");
                pass.Send(everyone);
            }
            else
            {
                var failed = UserMessage.FromId(KsvUserMessageVoteFailed);
                failed.SetInt("team", -1);
                failed.SetInt("reason", failReason);
                failed.Send(everyone);
            }
        }
    }
}
