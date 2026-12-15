using System.Linq;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;

namespace MatchZy;

public class GrenadeThrownData
{
    // Called after a plugin throw (.throw, .rethrow, ...) with the thrower and the new projectile.
    // These projectiles are Globalname "custom", which the entity spawn handler skips.
    public static Action<CCSPlayerController, CBaseCSGrenadeProjectile>? Thrown;

    public Vector Position { get; private set; }

    public QAngle Angle { get; private set; }

    public Vector Velocity { get; private set; }

    // Angular velocity (spin) captured from the projectile at spawn. Separate from
    // linear Velocity: applying linear velocity to AngVelocity spins the model wrong
    // (spin is rad/s, launch is ~600-1000 u/s). Cosmetic - trajectory is driven by
    // linear velocity + gravity - but replaying the real spin matches the original throw.
    public Vector AngularVelocity { get; private set; }

    public Vector PlayerPosition { get; private set; }

    public QAngle PlayerAngle { get; private set; }

    public string Type { get; private set; }

    public DateTime ThrownTime { get; private set; }

    public float Delay { get; set; }

    public UInt16 ItemIndex { get; set; }

    public float DuckAmount { get; private set; }

    public GrenadeThrownData(Vector nadePosition, QAngle nadeAngle, Vector nadeVelocity, Vector playerPosition, QAngle playerAngle, string grenadeType, DateTime thrownTime, UInt16 itemIndex, float duckAmount = 0.0f, Vector? nadeAngularVelocity = null)
    {
        Position = new Vector(nadePosition.X, nadePosition.Y, nadePosition.Z);
        Angle = new QAngle(nadeAngle.X, nadeAngle.Y, nadeAngle.Z);
        Velocity = new Vector(nadeVelocity.X, nadeVelocity.Y, nadeVelocity.Z);
        AngularVelocity = nadeAngularVelocity != null
            ? new Vector(nadeAngularVelocity.X, nadeAngularVelocity.Y, nadeAngularVelocity.Z)
            : new Vector(0.0f, 0.0f, 0.0f);
        PlayerPosition = new Vector(playerPosition.X, playerPosition.Y, playerPosition.Z);
        PlayerAngle = new QAngle(playerAngle.X, playerAngle.Y, playerAngle.Z);
        Type = grenadeType;
        ThrownTime = thrownTime;
        Delay = 0;
        ItemIndex = itemIndex;
        // Snap to fully-standing or fully-ducked - anything in-between produces
        // the "MJ peak" half-crouch when restored (issue #391).
        DuckAmount = duckAmount >= 0.5f ? 1.0f : 0.0f;
    }

    public void LoadPosition(CCSPlayerController player)
    {
        if (player == null || player.PlayerPawn.Value == null)
            return;

        // molotov maps to weapon_incgrenade on CT, weapon_molotov on T.
        bool isCT = player.TeamNum == (byte)CsTeam.CounterTerrorist;
        string? nadeWeapon = Type switch
        {
            "smoke" => "weapon_smokegrenade",
            "hegrenade" => "weapon_hegrenade",
            "decoy" => "weapon_decoy",
            "flash" => "weapon_flashbang",
            "molotov" => isCT ? "weapon_incgrenade" : "weapon_molotov",
            _ => null,
        };
        // Issues #391/#393 (AG2): teleport back to the throw position and clear
        // the stuck throw pose. The pose only resets on a REAL weapon deploy, and
        // the only managed call that triggers one is GiveNamedItem - so giveDeploy
        // re-gives the (consumed) grenade by classname, which both restores it AND
        // plays the deploy that clears the pose, leaving the nade in hand at the
        // lineup. No respawn, so the rest of the inventory is untouched.
        MatchZy.TeleportAndClearPose(
            player,
            PlayerPosition,
            PlayerAngle,
            wantDucked: DuckAmount >= 0.5f,
            deployWeapon: nadeWeapon,
            giveDeploy: nadeWeapon != null
        );
    }

    // Managed fallback when a native *_Create sig didn't resolve from gamedata. Logs loudly so a
    // missing/stale gamedata entry is diagnosable instead of a silent dead rethrow.
    // Sig keys already warned about. The fallback runs on EVERY rethrow while a sig is
    // unresolved, and .rt / .throw is spammed constantly in practice - so the warning below
    // was a synchronous console write per grenade, on the game thread, on top of the slower
    // CreateEntityByName + DispatchSpawn path it is announcing. Warn once per key instead;
    // the condition is a deploy problem, not a per-throw event.
    private static readonly HashSet<string> WarnedUnresolvedSigs = new();

    private static T? CreateGrenadeFallback<T>(string className, string sigKey) where T : CBaseCSGrenadeProjectile
    {
        if (WarnedUnresolvedSigs.Add(sigKey))
            Console.WriteLine($"[MatchZy] {sigKey} sig unresolved - using entity API for '{className}'. Verify gamedata/matchzy.json is deployed to addons/counterstrikesharp/gamedata/ and matches this CS2 build. (This warning is printed once per sig key.)");
        var ent = Utilities.CreateEntityByName<T>(className);
        ent?.DispatchSpawn();
        return ent;
    }

    // A rethrow normally costs well under a millisecond. Anything slower is reported (rate limited)
    // so a remaining server-frame stall on .rt / .throw can be pinned to this path or ruled out.
    private const double SlowThrowWarnMs = 4.0;
    private static DateTime lastSlowThrowWarn = DateTime.MinValue;

    public void Throw(CCSPlayerController player, (int R, int G, int B)? smokeColor = null)
    {
        long startedAt = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            ThrowInternal(player, smokeColor);
        }
        finally
        {
            double ms = System.Diagnostics.Stopwatch.GetElapsedTime(startedAt).TotalMilliseconds;
            if (ms >= SlowThrowWarnMs && (DateTime.UtcNow - lastSlowThrowWarn).TotalSeconds >= 10)
            {
                lastSlowThrowWarn = DateTime.UtcNow;
                Console.WriteLine($"[MatchZy] Slow grenade rethrow: {Type} took {ms:0.0} ms on the game thread.");
            }
        }
    }

    private void ThrowInternal(CCSPlayerController player, (int R, int G, int B)? smokeColor)
    {
        if (player == null || !player.IsValid || player.Connected != PlayerConnectedState.Connected || !player.PlayerPawn.IsValid || player.PlayerPawn.Value == null)
            return;

        // Never re-throw a zero-velocity entry: a real thrown grenade always carries
        // launch velocity, so mag≈0 means a corrupt/garbage history record (e.g. a dead
        // nade that a pre-fix build re-recorded). Replaying it would spawn a stationary
        // grenade that drops into the floor/wall at the record's spawn point.
        if (Velocity.X * Velocity.X + Velocity.Y * Velocity.Y + Velocity.Z * Velocity.Z < 1.0f)
            return;

        // Native *_Create factories are resolved by sig from gamedata/matchzy.json. When a sig
        // is missing/stale (or the gamedata file isn't deployed) the factory is null and the old
        // code silently no-op'd - so smoke/he/molotov/decoy just never re-threw while flash (which
        // already used the managed entity API) kept working. Fall back to CreateEntityByName for
        // every type so a rethrow ALWAYS spawns a projectile; the common Teleport block below
        // imparts the recorded launch velocity regardless of how the entity was created.
        CBaseCSGrenadeProjectile? grenadeEntity = null;
        switch (Type)
        {
            case "smoke":
            {
                var factory = GrenadeFunctions.CSmokeGrenadeProjectile_CreateFunc;
                grenadeEntity = factory?.Invoke(Position.Handle, Angle.Handle, Velocity.Handle, AngularVelocity.Handle, IntPtr.Zero, ItemIndex, (int)player.Team);
                grenadeEntity ??= CreateGrenadeFallback<CSmokeGrenadeProjectile>("smokegrenade_projectile", "CSmokeGrenadeProjectile_Create");
                break;
            }
            case "molotov":
            case "incendiary":
            {
                var factory = GrenadeFunctions.CMolotovProjectile_CreateFunc;
                grenadeEntity = factory?.Invoke(Position.Handle, Angle.Handle, Velocity.Handle, AngularVelocity.Handle, IntPtr.Zero, ItemIndex);
                grenadeEntity ??= CreateGrenadeFallback<CMolotovProjectile>(Type == "incendiary" ? "incendiary_projectile" : "molotov_projectile", "CMolotovProjectile_Create");
                break;
            }
            case "hegrenade":
            {
                var factory = GrenadeFunctions.CHEGrenadeProjectile_CreateFunc;
                grenadeEntity = factory?.Invoke(Position.Handle, Angle.Handle, Velocity.Handle, AngularVelocity.Handle, IntPtr.Zero, ItemIndex);
                grenadeEntity ??= CreateGrenadeFallback<CHEGrenadeProjectile>("hegrenade_projectile", "CHEGrenadeProjectile_Create");
                break;
            }
            case "decoy":
            {
                var factory = GrenadeFunctions.CDecoyProjectile_CreateFunc;
                grenadeEntity = factory?.Invoke(Position.Handle, Angle.Handle, Velocity.Handle, AngularVelocity.Handle, IntPtr.Zero, ItemIndex);
                grenadeEntity ??= CreateGrenadeFallback<CDecoyProjectile>("decoy_projectile", "CDecoyProjectile_Create");
                break;
            }
            case "flash":
            {
                // Flash has no native factory - always the managed path.
                grenadeEntity = Utilities.CreateEntityByName<CFlashbangProjectile>("flashbang_projectile");
                grenadeEntity?.DispatchSpawn();
                break;
            }
            default:
                Console.WriteLine($"[MatchZy] Unknown Grenade: {Type}");
                break;
        }

        if (grenadeEntity == null)
            return;

        // Apply the recorded launch transform to EVERY grenade type - including smoke.
        // Smokes were previously excluded (DesignerName != "smokegrenade_projectile"),
        // relying on the native Create func to impart velocity; it does not, so a
        // re-thrown smoke dropped dead at the spawn origin with zero velocity. The
        // Teleport(pos, ang, vel) below is what actually launches the projectile.
        // Setting Globalname="custom" also marks the projectile so OnEntitySpawned
        // skips it - without it, dead re-thrown smokes were re-recorded into history
        // with zero velocity, poisoning .last / .rt.
        if (grenadeEntity != null)
        {
            // Native factories receive the recorded item index, but managed flash/fallback
            // creation did not. Assign after spawn, when the entity handle is valid, and
            // before detonation can run. Do not invent a weapon-info pointer or offset.
            grenadeEntity.ItemIndex = ItemIndex;
            grenadeEntity.InitialPosition.X = Position.X;
            grenadeEntity.InitialPosition.Y = Position.Y;
            grenadeEntity.InitialPosition.Z = Position.Z;

            grenadeEntity.InitialVelocity.X = Velocity.X;
            grenadeEntity.InitialVelocity.Y = Velocity.Y;
            grenadeEntity.InitialVelocity.Z = Velocity.Z;

            // Apply the recorded spin, NOT the linear velocity (old bug: AngVelocity was
            // set to Velocity, producing a wildly wrong model spin on rethrow).
            grenadeEntity.AngVelocity.X = AngularVelocity.X;
            grenadeEntity.AngVelocity.Y = AngularVelocity.Y;
            grenadeEntity.AngVelocity.Z = AngularVelocity.Z;

            grenadeEntity.Teleport(Position, Angle, Velocity);
            grenadeEntity.Globalname = "custom";
            grenadeEntity.TeamNum = player.TeamNum;
            grenadeEntity.Thrower.Raw = player.PlayerPawn.Raw;
            grenadeEntity.OriginalThrower.Raw = player.PlayerPawn.Raw;
            grenadeEntity.OwnerEntity.Raw = player.PlayerPawn.Raw;

            // Colored smoke on rethrow (.throw / .rt). The normal-throw color is applied in the
            // OnEntitySpawned handler, but that handler SKIPS Globalname=="custom" projectiles (set
            // above to stop re-recording), so a rethrown smoke was never colored. Apply it here from
            // the color the caller passed (null when matchzy_smoke_color_enabled is false).
            if (Type == "smoke" && smokeColor.HasValue)
            {
                var smoke = new CSmokeGrenadeProjectile(grenadeEntity.Handle);
                smoke.SmokeColor.X = smokeColor.Value.R;
                smoke.SmokeColor.Y = smokeColor.Value.G;
                smoke.SmokeColor.Z = smokeColor.Value.B;
            }
            Thrown?.Invoke(player, grenadeEntity);
        }
    }
}
