using System;
using System.Numerics;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Core.Translations;
using CounterStrikeSharp.API.Modules.Commands;
using CounterStrikeSharp.API.Modules.Timers;
using CounterStrikeSharp.API.Modules.Utils;
using Vector = CounterStrikeSharp.API.Modules.Utils.Vector;

namespace MatchZy
{
    // Moving a practice bot that is already there, instead of removing it and adding a new one:
    //   .movebot  the player's nearest bot comes to where the player stands
    //   .swapbot  the player and their nearest bot change places
    //   .botaim   a new bot on the floor the player is aiming at, facing the player
    // The bot's stored spot (pracUsedBots "position") moves with it, so it respawns on the new
    // spot and .botjiggle strafes around it.
    public partial class MatchZy
    {
        [ConsoleCommand("css_movebot", "Moves your nearest practice bot to where you stand")]
        public void OnMoveBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player))
                return;
            var bot = OwnBotToMove(player!);
            var spot = bot == null ? null : StandingSpot(player!);
            if (bot == null || spot == null)
                return;
            bool ducked = IsFullyDucked(player!);
            // Engine re-entry (teleport) from a command handler: next frame.
            Server.NextFrame(() =>
            {
                if (!MoveBotTo(player!, bot, spot, ducked, out _))
                    return;
                // The bot now stands inside its owner: let them walk out of it. (A dead bot comes
                // to the spot at its respawn, which handles the overlap itself.)
                if (bot.PawnIsAlive)
                    TemporarilyDisableCollisions(player!, bot);
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.botmoved", bot.PlayerName));
            });
        }

        [ConsoleCommand("css_swapbot", "Swaps places with your nearest practice bot")]
        public void OnSwapBotCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player) || !CanPracticeTeleport(player))
                return;
            var bot = OwnBotToMove(player!);
            var mine = bot == null ? null : StandingSpot(player!);
            if (bot == null || mine == null)
                return;
            if (!bot.PawnIsAlive)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.nobotofyours"));
                return;
            }
            bool ducked = IsFullyDucked(player!);
            Server.NextFrame(() =>
            {
                if (!isPractice || !IsPlayerValid(player) || !IsPlayerValid(bot) || !bot.PawnIsAlive || !player!.PawnIsAlive)
                    return;
                var botPawn = bot.PlayerPawn.Value;
                var playerPawn = player.PlayerPawn.Value;
                var botOrigin = botPawn?.AbsOrigin;
                if (botPawn == null || playerPawn == null || botOrigin == null)
                    return;
                // Copies: AbsOrigin and EyeAngles read the live entity, which is about to move.
                var botPos = new Vector(botOrigin.X, botOrigin.Y, botOrigin.Z);
                var botAngle = new QAngle(0, botPawn.EyeAngles.Y, 0);
                if (!MoveBotTo(player, bot, mine, ducked, out bool botWasCrouched))
                    return;
                // Teleport with an angle (the only move that also turns the player's own view),
                // ducked where the bot was ducked: its spot may be too low to stand in.
                string? held = playerPawn.WeaponServices?.ActiveWeapon?.Value?.DesignerName;
                TeleportAndClearPose(player, botPos, botAngle, wantDucked: botWasCrouched, deployWeapon: held);
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.botswapped", bot.PlayerName));
            });
        }

        [ConsoleCommand("css_botaim", "Spawns a bot on the floor you are aiming at")]
        public void OnBotAimCommand(CCSPlayerController? player, CommandInfo? command)
        {
            if (!RequirePractice(player) || !IsPlayerValid(player))
                return;
            if (IsNoBotsFlagSet())
            {
                PrintToPlayerChat(player!, Localizer.ForPlayer(player, "matchzy.pm.nobots"));
                return;
            }
            var pawn = player!.PlayerPawn.Value;
            var origin = pawn?.AbsOrigin;
            if (pawn == null || origin == null)
                return;

            // The floor under the crosshair. Aimed at a wall: the floor a step out from it.
            var eye = new Vector3(origin.X, origin.Y, origin.Z + pawn.ViewOffset.Z);
            var look = GrenadeSimLogic.Forward(pawn.EyeAngles.X, pawn.EyeAngles.Y);
            Vector3? floor = null;
            if (HasCssTraceApi && FinderTrace(eye, eye + look * 8192f, out var hit, out var normal, out _, pawn))
            {
                if (normal.Z > 0.7f)
                {
                    floor = hit;
                }
                else
                {
                    // 20 units: clear of the wall with a 32 wide player hull.
                    var out20 = hit + normal * 20f;
                    if (FinderTrace(out20, out20 - new Vector3(0, 0, 1024f), out var below, out var belowNormal, out _) && belowNormal.Z > 0.7f)
                        floor = below;
                }
            }
            bool crouch = false;
            if (floor != null)
                floor = FitBotSpot(floor.Value, out crouch);
            if (floor == null)
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.botaimnospot"));
                return;
            }
            if (!CanSpawnAnotherBot(player))
                return;

            var at = floor.Value;
            // Facing the player who placed it.
            float yaw = MathF.Atan2(origin.Y - at.Y, origin.X - at.X) * (180f / MathF.PI);
            AddBot(player, crouch: crouch, posOverride: new Position(new Vector(at.X, at.Y, at.Z + 1f), new QAngle(0, yaw, 0)));
        }

        // A point on a floor -> a spot a bot fits on, or null. The point is moved clear of walls
        // (the player hull is 32 wide), put back on the floor, and the room above it measured:
        // crouch is set where a bot only fits ducked (hull 72 high standing, 54 ducked).
        private static readonly Vector3[] BotFitDirections =
        {
            new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0),
            new(0.7071f, 0.7071f, 0), new(0.7071f, -0.7071f, 0), new(-0.7071f, 0.7071f, 0), new(-0.7071f, -0.7071f, 0),
        };

        private static Vector3? FitBotSpot(Vector3 floor, out bool crouch)
        {
            crouch = false;
            const float clear = 18f;
            var waist = floor + new Vector3(0, 0, 36f);
            var push = Vector3.Zero;
            foreach (var dir in BotFitDirections)
            {
                if (FinderTrace(waist, waist + dir * clear, out var wall, out _, out _))
                    push -= dir * (clear - Vector3.Distance(waist, wall));
            }
            if (push != Vector3.Zero)
            {
                waist += push;
                // Back on the floor: the push may have gone over a step or an edge.
                if (!FinderTrace(waist, waist - new Vector3(0, 0, 100f), out var under, out var normal, out _) || normal.Z <= 0.7f)
                    return null;
                floor = under;
            }

            // Head room over the centre and the four corners of a slightly smaller footprint.
            float room = 74f;
            for (int i = 0; i < 5; i++)
            {
                var foot = floor + new Vector3(i == 0 ? 0f : (i <= 2 ? 12f : -12f), i == 0 ? 0f : (i % 2 == 1 ? 12f : -12f), 2f);
                if (FinderTrace(foot, foot + new Vector3(0, 0, 72f), out var ceiling, out _, out _))
                    room = MathF.Min(room, ceiling.Z - floor.Z);
            }
            if (room < 56f)
                return null;
            crouch = room < 74f;
            return floor;
        }

        // Fully ducked, as .bot reads it: a bot put on that player's spot is ducked too.
        private static bool IsFullyDucked(CCSPlayerController player)
        {
            try
            {
                var services = player.PlayerPawn.Value?.MovementServices;
                return services != null && (int)new CCSPlayer_MovementServices(services.Handle).DuckAmount == 1;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // The player's nearest own practice bot that can be moved, or null with the reason told.
        private CCSPlayerController? OwnBotToMove(CCSPlayerController player)
        {
            var bot = GetClosestBotOfPlayer(player);
            // A bot on a .replay / .strat path is moved by its recording.
            if (bot == null || !IsPlayerValid(bot) || !bot.UserId.HasValue || IsBotReplayingPath(bot.UserId.Value))
            {
                ReplyToUserCommand(player, Localizer.ForPlayer(player, "matchzy.px.nobotofyours"));
                return null;
            }
            return bot;
        }

        // Where the player stands and the way they face, as a spot for a bot (no view pitch: a
        // pitch in the stored angle tilts the bot's model).
        private static Position? StandingSpot(CCSPlayerController player)
        {
            var pawn = player.PlayerPawn.Value;
            var origin = pawn?.AbsOrigin;
            if (pawn == null || origin == null)
                return null;
            return new Position(new Vector(origin.X, origin.Y, origin.Z), new QAngle(0, pawn.EyeAngles.Y, 0));
        }

        // Puts a tracked practice bot on a new spot and makes that its spot from now on. Called on
        // a later frame than the command, so everything is checked again. False: nothing was done.
        // duck: the spot was taken from a ducked player, so a standing bot may not fit: the bot is
        // ducked from now on. A bot that was ducked already stays ducked (wasCrouched).
        private bool MoveBotTo(CCSPlayerController owner, CCSPlayerController bot, Position spot, bool duck, out bool wasCrouched)
        {
            wasCrouched = false;
            if (!isPractice || !IsPlayerValid(owner) || !IsPlayerValid(bot) || !bot.IsBot || !bot.UserId.HasValue)
                return false;
            lock (_botsDictLock)
            {
                if (!pracUsedBots.TryGetValue(bot.UserId.Value, out var data))
                    return false;
                data["position"] = spot;
                wasCrouched = data.TryGetValue("crouchstate", out var c) && c is bool b && b;
                if (duck)
                    data["crouchstate"] = true;
            }
            // A dead bot is put on the new spot (and ducked) when it respawns.
            if (!bot.PawnIsAlive)
                return true;
            TeleportBotUpright(bot, spot.PlayerPosition, spot.PlayerAngle);
            if (duck && !wasCrouched)
            {
                // Same steps as a crouched bot's respawn.
                var pawn = bot.PlayerPawn.Value;
                if (pawn != null && pawn.IsValid)
                    pawn.Flags |= (uint)PlayerFlags.FL_DUCKING;
                AddTimer(0.1f, () => SetBotDuckAmountFull(bot), TimerFlags.STOP_ON_MAPCHANGE);
                AddTimer(0.2f, () => SetBotCrouching(bot), TimerFlags.STOP_ON_MAPCHANGE);
            }
            GuardBotPlacement(bot, spot, null, duck || wasCrouched);
            return true;
        }
    }
}
