using System;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using UnityEngine.InputSystem;
using Enemy;
using Equipment;

namespace YourKick;

[BepInPlugin(Id, "Dropkick", "1.3.0")]
[BepInProcess("I Am Your Beast.exe")]
[HarmonyPatch]
public sealed class Dropkick : BaseUnityPlugin
{
    const string Id = "local.iayb.dropkick";
    static Dropkick mod;
    static Flight flight;
    static PlayerMovement spent;
    static float ready;
    const float DiveRange = 7f;
    static int drivenFrame = -2;
    static PlayerMovement drivenOwner;
    static readonly AccessTools.FieldRef<PlayerMovement, Vector3> Movement =
        AccessTools.FieldRefAccess<PlayerMovement, Vector3>("uprightMovementVector");
    Harmony hooks;
    ConfigEntry<float> speed, launch, freeze, motion, bonus, bowlingBonus;
    ConfigEntry<bool> bowling, overkill, toggle, steer;

    void Awake()
    {
        mod = this;
        if (SilentSession.Enabled) AudioListener.volume = 0f;
        overkill = Config.Bind("Dropkick", "Overkill", false, "Double launch speed, tumble, heavier impact and lethal chains.");
        toggle = Config.Bind("Dropkick", "EnableF8", true, "Allow F8 to switch modes in a level and save your selection.");
        speed = Option("DiveSpeed", 17f, 9f, 26f, "Forward speed in metres per second before the run-up bonus.");
        launch = Option("LaunchSpeed", 26f, 10f, 65f, "Base speed. Overkill doubles base plus sprint up to 75 m/s. Above 29.5 base, sprinting can reduce the multiplier.");
        freeze = Option("HitStop", .078f, 0f, .22f, "Base seconds of near-freeze on contact. Zero disables it.");
        motion = Option("CameraMotion", 1f, 0f, 2f, "Scales the camera lean, shake and FOV pulse. Zero disables all three.");
        bonus = Option("KillBonus", .8f, 0f, 5f, "Seconds added to the level timer for a direct dropkick kill, in steps of 0.1. In horde mode each second is 100 points. Zero keeps the game's normal kill reward of 0.3.");
        bowlingBonus = Option("BowlingBonus", 1f, 0f, 5f, "Seconds added for each guard killed by a flying guard, in steps of 0.1. Zero keeps the game's normal kill reward of 0.3.");
        // 1.2 wrote its default of 1.0 to every settings file. Move that to the
        // new default once, and leave any other value alone.
        var version = Config.Bind("Internal", "SettingsVersion", 1, "Used once to update old defaults. Leave this alone.");
        if (version.Value < 2)
        {
            if (bonus.Value == 1f) bonus.Value = .8f;
            version.Value = 2;
        }
        steer = Config.Bind("Dropkick", "AimHelp", true, "Turn a dive up to 8 degrees toward the guard in your reticle.");
        bowling = Config.Bind("Dropkick", "Bowling", true, "Allow a flying guard to hit others. Overkill launches them too. Flying guards also set off barrels.");
        hooks = new Harmony(Id);
        try
        {
            hooks.PatchAll(typeof(Dropkick).Assembly);
            Logger.LogInfo("Dropkick ready. Overkill = " + overkill.Value);
        }
        catch (Exception e)
        {
            hooks.UnpatchSelf();
            Logger.LogError(e);
        }
    }

    // Read the new Input System directly so the regular kick binding stays untouched.
    static void ToggleMode()
    {
        mod.overkill.Value = !mod.overkill.Value;
        ModeNotice.Show(mod.overkill.Value);
        Debug.Log("[Dropkick] Overkill = " + mod.overkill.Value);
    }

    ConfigEntry<float> Option(string name, float value, float min, float max, string help) =>
        Config.Bind("Dropkick", name, value, new ConfigDescription(help, new AcceptableValueRange<float>(min, max)));

    static void Finish()
    {
        if (flight != null && flight.Striking && flight.Owner)
        {
            ref var move = ref Movement(flight.Owner);
            move = Vector3.ClampMagnitude(move, 1f);
        }
        flight?.Dispose();
        flight = null;
    }

    static bool Active(GameManager g, PlayerMovement m) =>
        g && g.levelController && g.levelController.GetLevelState() == LevelController.LevelState.Active &&
        g.player && g.player.GetMovementScript() == m && !g.player.GetHealthManager().IsDead() &&
        m && m.isActiveAndEnabled && m.GetMoveState() == PlayerMovement.MoveState.Upright &&
        m.GetController().enabled && !g.player.GetImmobilizer().IsMovementImmobilized();

    // The controller often drops its contact flag for a frame while standing.
    // The game's coyote timer tells that apart from a jump, which zeroes it.
    static bool Supported(GameManager g, PlayerMovement m, float vertical, float coyote, float coyoteDuration)
    {
        if (vertical > 0) return false;
        var c = m.GetController();
        if (c.isGrounded) return true;
        if (coyote <= 0) return false;
        // Contact within three physics steps also covers a capsule resting on
        // a ledge edge, where the narrow foot probe below finds no floor.
        if (coyote > coyoteDuration - 3f * Time.fixedDeltaTime) return true;
        // Sprinting down a steep slope opens a gap of over half a metre. Probe
        // the foot, not the whole capsule, so a ledge behind us can't mask a drop.
        float radius = Mathf.Min(.16f, c.radius * .5f);
        var origin = m.transform.position + Vector3.up * (radius + .25f);
        return Physics.SphereCast(origin, radius, Vector3.down, out var floor, 1.1f,
            g.layermasks.levelGeometry, QueryTriggerInteraction.Ignore) && floor.normal.y > .5f;
    }

    // Only what PlayerStompCollider really affects. It ignores explosive barrels.
    static bool Kickable(Enemy.Enemy entity) =>
        entity && !entity.dead && (
            entity is EnvironmentalHazardDestructible && !(entity is EnvironmentalHazardExplosive) ||
            entity.GetComponent<PlacedEquipment>() && !entity.GetComponentInParent<TossedEquipment>() ||
            entity.GetComponent<Snowman>());

    static EnemyHuman AimedGuard(GameManager g, PlayerMovement m)
    {
        var highlighted = g.player.GetAimManager().GetHighlightedTarget();
        var guard = highlighted ? highlighted.GetEnemy() as EnemyHuman : null;
        return guard && !guard.dead && guard.GetAimTarget() &&
            Vector3.Distance(m.transform.position, guard.GetAimTarget().GetCenter()) <= DiveRange ? guard : null;
    }

    // Let KickCheck create its original collider for interactables in reach.
    // That keeps level scripts and equipment rules in charge of the response.
    // It aims at any highlighted target in reach, though. When that is a
    // barrel and something useful is beside it, redirect holds the kick point.
    static bool NativeTarget(GameManager g, PlayerMovement m, out Vector3? redirect)
    {
        redirect = null;
        bool distracted = false;
        var highlighted = g.player.GetAimManager().GetHighlightedTarget();
        var target = highlighted ? highlighted.GetEnemy() : null;
        if (target && target.GetAimTarget())
        {
            float range = Vector3.Distance(m.transform.position, target.GetAimTarget().GetCenter());
            // A guard under the reticle within dive range always wins.
            if (target is EnemyHuman && !target.dead && range <= DiveRange) return false;
            if (range <= m.GetKickDistance())
            {
                if (Kickable(target)) return true;
                distracted = true;
            }
        }

        var aim = (g.player.GetLookScript().transform.forward * 2f + m.transform.forward).normalized;
        var point = m.transform.position + Vector3.up + aim * 2f;
        if (!Reachable(point)) return false;
        if (distracted && Vector3.Distance(m.transform.position, point) <= m.GetKickDistance()) redirect = point;
        return true;
    }

    static bool Reachable(Vector3 point)
    {
        foreach (var col in Physics.OverlapSphere(point, .75f, Physics.AllLayers, QueryTriggerInteraction.Collide))
        {
            var receiver = col.GetComponent<DamageReceiver>();
            if (!receiver)
            {
                if (col.GetComponentInParent<EnvironmentalHazardDropHazardDropper>()) return true;
                continue;
            }
            var entity = receiver.GetEnemy();
            if (!entity)
            {
                var button = receiver.GetComponent<SwitchInteractable>();
                if (button && button.Usable && button.CanInteract()) return true;
            }
            else if (Kickable(entity)) return true;
        }
        return false;
    }

    [HarmonyPatch(typeof(PlayerMovement), "KickCheck"), HarmonyPrefix]
    static bool Kick(PlayerMovement __instance, GameObject ___kickPrefab, GameObject ___SFXKick,
        ref float ___vMomentum, ref Vector3 ___uprightMovementVector, float ___uprightMovementSpeed,
        ref float ___coyoteTimer, float ___coyoteTimeDuration)
    {
        var g = GameManager.instance;
        var m = __instance;
        if (!Active(g, m)) { Finish(); return true; }
        if (g.levelController.IsLevelPaused() || Time.deltaTime <= 0) return false;
        if (flight != null && flight.Owner != m) Finish();
        bool pressed = g.inputManager.kick.Pressed();
        if (!Driving(m) && (pressed || spent == m) && Supported(g, m, ___vMomentum, ___coyoteTimer, ___coyoteTimeDuration))
        {
            spent = null;
            ready = 0f;
            if (pressed) Finish();
            if (flight == null) return true;
        }
        // A hop straight after landing cuts the old recovery short.
        if (pressed && flight != null && !flight.Striking && spent != m) Finish();
        if (flight == null)
        {
            if (!pressed || !m.CanKick()) return true;
            if (NativeTarget(g, m, out var redirect))
            {
                if (redirect == null) return true;
                m.TryKick(redirect.Value);
                return false;
            }
            if (spent == m || Time.time < ready) return false;
            if (!m.TryStand()) return true;
            try
            {
                var profile = new KickProfile(mod.overkill.Value, mod.bowling.Value,
                    mod.speed.Value, mod.launch.Value, mod.freeze.Value, mod.motion.Value, mod.bonus.Value, mod.bowlingBonus.Value, m);
                flight = new Flight(g, m, ___kickPrefab, profile, AimedGuard(g, m), mod.steer.Value);
                flight.Whoosh();
                ___coyoteTimer = 0f;
                g.player.CreatePlayerVocal(___SFXKick);
                spent = m;
                ready = Time.time + .46f;
                m.ClearFallInfo();
            }
            catch (Exception e)
            {
                mod.Logger.LogError(e);
                Finish();
                return true;
            }
        }
        if (flight.Striking)
        {
            drivenFrame = Time.frameCount;
            drivenOwner = m;
            flight.Drive(ref ___uprightMovementVector, ___uprightMovementSpeed, ref ___vMomentum);
        }
        return false;
    }

    static bool Driving(PlayerMovement m) => flight != null && flight.Owner == m && flight.Striking;

    static bool Committed(PlayerMovement m) => Driving(m) && flight.Committed(AimedGuard(GameManager.instance, m));

    // The game lerps toward this goal immediately after KickCheck. Returning
    // the driven vector keeps that lerp neutral at every frame rate.
    [HarmonyPatch(typeof(PlayerMovement), "CalculateUprightMovementGoal"), HarmonyPrefix]
    static bool Goal(PlayerMovement __instance, Vector3 ___uprightMovementVector, ref Vector3 __result)
    {
        if (!Driving(__instance)) return true;
        __result = ___uprightMovementVector;
        return false;
    }

    [HarmonyPatch(typeof(PlayerMovement), "UpdatePerchCheck"), HarmonyPrefix]
    static bool Perch(PlayerMovement __instance) => !Committed(__instance);

    [HarmonyPatch(typeof(PlayerMovement), "StartClimb"), HarmonyPrefix]
    static bool Climb(PlayerMovement __instance) => !Committed(__instance);

    [HarmonyPatch(typeof(PlayerMovement), "StartPerching"), HarmonyPrefix]
    static bool Branch(PlayerMovement __instance) => !Committed(__instance);

    [HarmonyPatch(typeof(PlayerMovement), "Update"), HarmonyPostfix]
    static void AfterMove(PlayerMovement __instance, ref float ___vMomentum, ref Vector3 ___uprightMovementVector)
    {
        if (flight == null || flight.Owner != __instance) return;
        var g = GameManager.instance;
        if (!Active(g, __instance)) { Finish(); return; }
        if (g.levelController.IsLevelPaused() || Time.deltaTime <= 0) return;
        try
        {
            if (flight.Tick(ref ___vMomentum, ref ___uprightMovementVector)) Finish();
        }
        catch (Exception e)
        {
            ___uprightMovementVector = Vector3.ClampMagnitude(___uprightMovementVector, 1f);
            Finish();
            mod.Logger.LogError(e);
        }
    }

    [HarmonyPatch(typeof(CameraManager), "LateUpdate"), HarmonyPostfix]
    static void CameraPose(CameraManager __instance)
    {
        if (flight != null && GameManager.instance && GameManager.instance.cameraManager == __instance)
            flight.Render(__instance);
    }

    [HarmonyPatch(typeof(PlayerDropOnEnemyCollider), nameof(PlayerDropOnEnemyCollider.TryStompEnemy)), HarmonyPrefix]
    static bool AllowStomp() => flight == null || !flight.Striking;

    [HarmonyPatch(typeof(PlayerMovement), "ChangeState"), HarmonyPrefix]
    static void ChangeState(PlayerMovement __instance, PlayerMovement.MoveState newState)
    {
        if (spent == __instance && (newState == PlayerMovement.MoveState.Perching ||
            newState == PlayerMovement.MoveState.Climbing || newState == PlayerMovement.MoveState.Skidding))
        {
            spent = null;
            ready = 0f;
        }
        if (flight?.Owner == __instance && newState != PlayerMovement.MoveState.Upright) Finish();
    }

    // StartSkid samples controller.velocity even after ChangeState disposes the dive.
    [HarmonyPatch(typeof(PlayerMovement), "StartSkid"), HarmonyPostfix]
    static void CapSkid(PlayerMovement __instance, ref float ___skidVelocity, float ___additiveSkidSpeed)
    {
        if (drivenOwner != __instance || Time.frameCount - drivenFrame > 1) return;
        float cap = __instance.GetWalkSpeed() + __instance.GetAdditiveSprintSpeed() + ___additiveSkidSpeed;
        ___skidVelocity = Mathf.Min(___skidVelocity, cap);
    }

    [HarmonyPatch(typeof(TimeManager), "Update"), HarmonyPrefix]
    static void CheckOwner(TimeManager __instance)
    {
        var g = GameManager.instance;
        if (flight != null && !Active(g, flight.Owner)) Finish();
        if (g && g.timeManager == __instance && mod.toggle.Value && g.levelController &&
            g.levelController.GetLevelState() == LevelController.LevelState.Active && !g.levelController.IsLevelPaused() && Keyboard.current?.f8Key.wasPressedThisFrame == true)
            ToggleMode();
    }
}
