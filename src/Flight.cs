using System;
using System.Collections.Generic;
using Enemy;
using UnityEngine;

namespace YourKick;

internal sealed class Flight : IDisposable
{
    internal readonly PlayerMovement Owner;
    readonly GameManager game;
    readonly Vector3 forward;
    readonly float dive, speed;
    readonly KickProfile profile;
    Vector3 lastPosition;
    readonly Boots boots;
    readonly TimeManager clock;
    TimeScale pause;
    Vector3 previous;
    float age, recovery, held;
    bool hit, recovering;
    readonly EnemyHuman aimed;
    internal bool Striking => !recovering;
    readonly HashSet<Enemy.Enemy> broken = new HashSet<Enemy.Enemy>();
    // With no guard to hit, a late dive gives way to a ledge or a climb.
    internal bool Committed(EnemyHuman highlighted) => Striking && (age < .18f || highlighted ||
        aimed && !aimed.dead && Vector3.Dot(aimed.transform.position - Owner.transform.position, forward) > 0f);

    internal Flight(GameManager g, PlayerMovement m, GameObject prefab, KickProfile profile, EnemyHuman aimed, bool steer)
    {
        game = g;
        Owner = m;
        clock = game.timeManager;
        this.aimed = aimed;
        forward = m.transform.forward;
        if (aimed && steer)
        {
            var toward = Vector3.ProjectOnPlane(aimed.GetAimTarget().GetCenter() - m.transform.position, Vector3.up);
            if (toward.sqrMagnitude > 1f)
                forward = Vector3.RotateTowards(forward, toward.normalized, 8f * Mathf.Deg2Rad, 0f);
        }
        previous = m.transform.position;
        lastPosition = previous;
        this.profile = profile;
        // Project a fixed speed onto the aim direction. Retain a little
        // horizontal travel even looking straight down. Only a guard in the
        // reticle allows a climbing dive, so it can't be used to gain height.
        float pitch = Mathf.Clamp(g.player.GetLookScript().mCamera.transform.forward.y, -.97f, aimed ? .2f : .03f);
        dive = pitch * profile.Speed;
        speed = profile.Speed * Mathf.Sqrt(1f - pitch * pitch);
        boots = new Boots(prefab, m.transform);
    }

    internal void Whoosh() => boots.Whoosh(game);

    internal void Drive(ref Vector3 move, float baseSpeed, ref float vertical)
    {
        if (recovering) return;
        float burst = Mathf.SmoothStep(.54f, 1f, age / .078f);
        move = forward * (speed * burst / Mathf.Max(baseSpeed, 1f));
        // Preserve a small hop at takeoff, then follow the pitch of the dive.
        float pitch = Mathf.Lerp(Mathf.Max(0, dive), dive, Mathf.Clamp01(age / .095f));
        vertical = Mathf.Lerp(pitch, Mathf.Clamp(vertical, -4f, 3f), Mathf.Clamp01(1f - age / .080f));
    }

    internal bool Tick(ref float vertical, ref Vector3 move)
    {
        if (recovering)
        {
            if (pause != null)
            {
                held += Time.unscaledDeltaTime;
                if (held >= profile.Hold) Release();
            }
            // Advance from the same clock as the lunge and cooldown. During
            // slow motion compensate up to 2x, including fixed-rate capture.
            else recovery += Time.deltaTime / Mathf.Max(.5f, Time.timeScale);
            return recovery >= (hit ? .34f : .22f);
        }
        age += Time.deltaTime;
        var here = Owner.transform.position;
        if ((here - previous).sqrMagnitude > 100f) { move = Vector3.zero; return true; }
        bool stalled = (Owner.GetController().collisionFlags & CollisionFlags.Sides) != 0 &&
                       Vector3.Dot(here - lastPosition, forward) < .3f * speed * Time.deltaTime;
        lastPosition = here;
        if (age >= .068f)
        {
            var enemy = FindTarget(game, previous, here, forward, dive / speed);
            if (enemy)
            {
                hit = recovering = true;
                move = -forward * .32f;
                vertical = 3.7f;
                Owner.ClearFallInfo();
                Impact(enemy);
            }
            else if (Hazards.Strike(game, previous + Vector3.up, here + Vector3.up + forward * 1.1f, .5f, false, broken))
                boots.Impact(game, here + Vector3.up + forward, null);
            else if (stalled)
            {
                recovering = true;
                move = -forward * .55f;
                vertical = 1.8f;
                boots.Thud(game, here + Vector3.up);
                if (profile.Motion > 0) _ = new CameraShake(42f, .65f * profile.Motion, .095f);
            }
            else if (age >= .33f || (Owner.GetController().isGrounded && vertical <= 0))
            {
                recovering = true;
                move = Vector3.ClampMagnitude(move, 1f);
                vertical = Mathf.Min(vertical, 0f);
            }
            previous = here;
        }
        return false;
    }

    // Sweep the actual path after the character controller has resolved terrain.
    // Test against each guard's feet-to-head span, then reject cover and rear hits.
    static EnemyHuman FindTarget(GameManager g, Vector3 start, Vector3 end, Vector3 dir, float slope)
    {
        EnemyHuman best = null;
        float nearest = float.MaxValue;
        Vector3 travel = end - start;
        float distance = Mathf.Max(0, Vector3.Dot(travel, dir));
        float extension = 1.94f / Mathf.Sqrt(1f + slope * slope);
        bool steep = slope < -1f;
        foreach (var e in g.AI.GetActiveEnemies())
        {
            if (!e || e.dead || !e.isActiveAndEnabled) continue;
            var head = e.GetHeadAnchor().position;
            var feet = e.transform.position;
            var point = head;
            if (steep)
            {
                // A ducking guard's head can be behind us while their body
                // is directly below. Aim at the nearest part of their footprint.
                Vector3 span = Vector3.ProjectOnPlane(head - feet, Vector3.up);
                float t = Vector3.Dot(start - feet, span) / Mathf.Max(.0001f, span.sqrMagnitude);
                point = feet + span * Mathf.Clamp01(t);
            }
            var delta = point - start;
            float along = Vector3.Dot(delta, dir);
            if (along < (steep ? -.35f : .05f) || along > distance + 1.94f || along >= nearest) continue;
            var basePos = Vector3.Lerp(start, end, (along - Mathf.Min(1.2f, extension)) / Mathf.Max(.001f, distance));
            var relative = point - basePos;
            float reach = Vector3.Dot(relative, dir);
            if (Mathf.Abs(Vector3.Dot(relative, Vector3.Cross(Vector3.up, dir))) > .88f) continue;
            // Project onto the finite boot path. A guard directly under a
            // steep dive still intersects the descending end of the sweep.
            float y = basePos.y + 1.02f + Mathf.Clamp(reach, 0f, extension) * slope;
            if (steep)
            {
                // Height band the hip-to-boots line sweeps past this guard,
                // with half a metre of body and boot width on the low side. Keep
                // that margin for a ducking guard we have already drifted past.
                float before = Vector3.Dot(point - start, dir), after = before - distance;
                float hipA = start.y + 1.02f, hipB = end.y + 1.02f;
                float low = Mathf.Min(hipA + Mathf.Min(Mathf.Max(before, 0f) + .5f, extension) * slope,
                                      hipB + Mathf.Min(Mathf.Max(after, 0f) + .5f, extension) * slope);
                float high = Mathf.Max(hipA + Mathf.Clamp(before, 0f, extension) * slope,
                                       hipB + Mathf.Clamp(after, 0f, extension) * slope);
                if (reach > extension + .5f) continue;
                y = Mathf.Clamp(head.y, low, high);
            }
            if (y > head.y + .46f || y < feet.y - .36f) continue;
            var contact = new Vector3(point.x, Mathf.Clamp(y, Mathf.Min(head.y, feet.y + .45f), head.y), point.z);
            if (Blocked(g, basePos + Vector3.up * 1.1f, contact)) continue;
            nearest = along;
            best = e;
        }
        return best;
    }

    internal static bool Blocked(GameManager g, Vector3 from, Vector3 to) =>
        Physics.Linecast(from, to, g.layermasks.levelGeometry, QueryTriggerInteraction.Ignore);

    void Impact(EnemyHuman enemy)
    {
        var chest = Vector3.Lerp(enemy.transform.position, enemy.GetHeadAnchor().position, .82f);
        var velocity = forward * profile.Launch + Vector3.up * profile.Lift;
        FollowThrough.Launch(enemy, velocity, profile, boots);
        KickReward.Apply(game, enemy, profile.Bonus, false);
        if (profile.Hold > 0) pause = clock.CreateTimeScale(.035f);
        boots.Impact(game, chest - forward * .22f, profile.Overkill ? enemy : null);
        game.inputManager.GetRumbleManager().CreateRumble(1f, .9f, profile.Overkill ? .29f : .19f);
        if (profile.Motion > 0)
            _ = new CameraShake(54f, (profile.Overkill ? 3.2f : 1.55f) * profile.Motion, profile.Overkill ? .21f : .16f);
    }

    internal void Render(CameraManager camera)
    {
        float unwind = Mathf.SmoothStep(0f, 1f, recovery / (hit ? .34f : .22f));
        float extension = hit ? 1f : Mathf.SmoothStep(0f, 1f, (age - .038f) / .088f);
        float lean = Mathf.SmoothStep(0f, 1f, age / .12f) * (1f - unwind);
        float shock = hit ? Mathf.Exp(-recovery * 15f) * Mathf.Cos(recovery * 30f) : 0f;
        float amount = profile.Motion * Mathf.Clamp01(game.saveManager.CurrentSettings.screenshakeIntensity);
        var cam = camera.GetManagersCamera();
        bool heavy = profile.Overkill;
        float kick = heavy ? Mathf.Exp(-recovery * 12f) * Mathf.Cos(recovery * 34f) * (hit ? 1f : 0f) : shock;
        float tremor = heavy && pause != null ? Mathf.Sin(held * 175f) * .75f : 0f;
        float zoom = lean * (heavy ? 10f : 8f) - kick * (heavy ? 20f : 13f);
        if (amount > 0f)
        {
            cam.fieldOfView = Mathf.Clamp(cam.fieldOfView + zoom * amount, 10f, 155f);
            camera.transform.rotation *= Quaternion.Euler(
                (lean * (heavy ? -1.6f : 5f) + kick * (heavy ? 5f : -3f) + tremor) * amount,
                tremor * .55f * amount, (lean * (heavy ? -7f : -5f) + kick * (heavy ? 11f : 7f)) * amount);
        }
        boots.Pose(cam.transform, age, extension, unwind, shock);
    }

    void Release()
    {
        if (pause != null && clock) clock.DestroyTimeScale(pause);
        pause = null;
    }

    public void Dispose()
    {
        Release();
        boots.Dispose();
    }
}
