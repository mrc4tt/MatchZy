using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Events;

namespace MatchZy
{
    public partial class MatchZy
    {
        // Every event handler this plugin registers goes through here (this hides BasePlugin's
        // method for calls inside the class), so a throw in any handler is logged as
        // "[EventX FATAL]" with the stack and the event goes on with HookResult.Continue. Handlers
        // registered as inline lambdas had no try/catch, and a throw skipped the rest of their
        // state changes (for example the knife round end leaving the side choice never started).
        public new void RegisterEventHandler<T>(GameEventHandler<T> handler, HookMode hookMode = HookMode.Post) where T : GameEvent
        {
            string name = typeof(T).Name;
            // A handler that throws on every player_hurt would write a stack trace per hit:
            // the first throw is logged, then every 100th.
            int errors = 0;
            base.RegisterEventHandler<T>((@event, info) =>
            {
                try
                {
                    return handler(@event, info);
                }
                catch (Exception e)
                {
                    if (errors++ % 100 == 0)
                        Log($"[{name} FATAL] {e}" + (errors > 1 ? $" (throw #{errors})" : ""));
                    return HookResult.Continue;
                }
            }, hookMode);
        }
    }
}
