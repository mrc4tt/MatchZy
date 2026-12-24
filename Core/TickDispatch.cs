using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace MatchZy
{
    public partial class MatchZy
    {
        // One OnTick and one OnServerPostEntityThink listener for the whole plugin. Each used to be
        // its own listener (14 + 4), so the engine crossed into managed code 18 times a tick even
        // when every handler returned on its first line. The handlers run in the order they were
        // registered in before, each in its own try/catch so a throw in one does not skip the rest.
        private (string Name, Action Run)[] _tickHandlers = [];
        private (string Name, Action Run)[] _postThinkHandlers = [];
        private int[] _tickHandlerErrors = [];
        private int[] _postThinkHandlerErrors = [];

        // The player list for the tick handlers and the 0.1 s timers: Utilities.GetPlayers() builds
        // a new list on every call, and in practice up to five handlers asked for it in one tick.
        // Built at most once per server tick. Read-only for the callers, and only valid inside the
        // tick it was asked for in: never keep it across a timer, NextFrame or Task.
        private List<CCSPlayerController> _tickPlayers = [];
        private int _tickPlayersTick = -1;

        private List<CCSPlayerController> TickPlayers()
        {
            int tick = Server.TickCount;
            if (tick != _tickPlayersTick)
            {
                _tickPlayers = Utilities.GetPlayers();
                _tickPlayersTick = tick;
            }
            return _tickPlayers;
        }

        // Called once from Load.
        private void RegisterTickDispatch()
        {
            _tickHandlers =
            [
                (nameof(RenderReadyPanel), RenderReadyPanel),
                (nameof(TechPauseHudAntiFlashTick), TechPauseHudAntiFlashTick),
                (nameof(SpectatorCoachTick), SpectatorCoachTick),
                (nameof(ForbidCoachBotControlTick), ForbidCoachBotControlTick),
                (nameof(TraceArcTick), TraceArcTick),
                (nameof(OnBotJiggleTick), OnBotJiggleTick),
                (nameof(OnBotCombatTick), OnBotCombatTick),
                (nameof(OnFinderTick), OnFinderTick),
                (nameof(OnPathReplayTick), OnPathReplayTick),
                (nameof(OnNadeFollowTick), OnNadeFollowTick),
                (nameof(OnNadeSpeedTick), OnNadeSpeedTick),
                (nameof(OnRunBoostTick), OnRunBoostTick),
                (nameof(OnBotJumpTick), OnBotJumpTick),
                (nameof(OnStratRecordTick), OnStratRecordTick),
            ];
            // After the entities thought: the engine writes the fields these put back during the
            // think, after OnTick.
            _postThinkHandlers =
            [
                (nameof(SpectatorCoachCameraPostThink), SpectatorCoachCameraPostThink),
                (nameof(ForbidCoachBotControlTick), ForbidCoachBotControlTick),
                (nameof(OnPathReplayPostThink), OnPathReplayPostThink),
                (nameof(OnPracticeBuyZonePostThink), OnPracticeBuyZonePostThink),
            ];
            _tickHandlerErrors = new int[_tickHandlers.Length];
            _postThinkHandlerErrors = new int[_postThinkHandlers.Length];

            RegisterListener<Listeners.OnTick>(DispatchTick);
            RegisterListener<Listeners.OnServerPostEntityThink>(DispatchPostThink);

            // Same for the button listeners: seven of them, called for every key press and release
            // of every player. Same order as they were registered in.
            _buttonHandlers =
            [
                (nameof(OnReadyUseKey), OnReadyUseKey),
                (nameof(OnSpawnMarkerButtonHandler), OnSpawnMarkerButtonHandler),
                (nameof(OnNadeMarkerButtonHandler), OnNadeMarkerButtonHandler),
                (nameof(OnNadeFollowKey), OnNadeFollowKey),
                (nameof(OnBotSpawnMarkerButtonHandler), OnBotSpawnMarkerButtonHandler),
                (nameof(OnStopRecordButtons), OnStopRecordButtons),
                (nameof(OnSmokeTimerButtonHandler), OnSmokeTimerButtonHandler),
            ];
            _buttonHandlerErrors = new int[_buttonHandlers.Length];
            RegisterListener<Listeners.OnPlayerButtonsChanged>(DispatchButtons);
        }

        private (string Name, Listeners.OnPlayerButtonsChanged Run)[] _buttonHandlers = [];
        private int[] _buttonHandlerErrors = [];

        private void DispatchButtons(CCSPlayerController player, PlayerButtons pressed, PlayerButtons released)
        {
            var handlers = _buttonHandlers;
            for (int i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i].Run(player, pressed, released);
                }
                catch (Exception e)
                {
                    if (_buttonHandlerErrors[i]++ % 100 == 0)
                        Log($"[{handlers[i].Name} FATAL] {e.Message}\n{e.StackTrace}");
                }
            }
        }

        private void DispatchTick() => RunTickHandlers(_tickHandlers, _tickHandlerErrors);

        private void DispatchPostThink() => RunTickHandlers(_postThinkHandlers, _postThinkHandlerErrors);

        private void RunTickHandlers((string Name, Action Run)[] handlers, int[] errors)
        {
            for (int i = 0; i < handlers.Length; i++)
            {
                try
                {
                    handlers[i].Run();
                }
                catch (Exception e)
                {
                    // A handler that throws every tick would write 64 lines a second: log the
                    // first throw and then every 640th (about once per 10 s).
                    if (errors[i]++ % 640 == 0)
                        Log($"[{handlers[i].Name} FATAL] {e.Message}\n{e.StackTrace}");
                }
            }
        }
    }
}
