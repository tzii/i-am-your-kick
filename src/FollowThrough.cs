using System.Collections.Generic;
using Enemy;
using HarmonyLib;
using UnityEngine;

namespace YourKick;

// One shared budget per kick. A ricochet can score another hit, but each
// guard can only be hit once, and secondary launches lose energy.
public sealed class FollowThrough : MonoBehaviour
{
    static readonly AccessTools.FieldRef<EnemyHumanRagdollManager, Rigidbody[]> Bodies =
        AccessTools.FieldRefAccess<EnemyHumanRagdollManager, Rigidbody[]>("rigidbodies");
    static readonly AccessTools.FieldRef<EnemyHuman, Transform> Waist =
        AccessTools.FieldRefAccess<EnemyHuman, Transform>("waistBone");
    static readonly AccessTools.FieldRef<EnemyHuman, Transform> Chest =
        AccessTools.FieldRefAccess<EnemyHuman, Transform>("chestBone");

    HashSet<EnemyHuman> victims;
    readonly HashSet<Enemy.Enemy> broken = new HashSet<Enemy.Enemy>();
    KickProfile profile;
    Boots boots;
    Transform waist, chest;
    Vector3 previous, heading;
    int depth;
    float remaining;
    const int MaxVictims = 4;
    Vector3 Center => Vector3.Lerp(waist.position, chest.position, .45f);

    internal static void Launch(EnemyHuman enemy, Vector3 velocity, KickProfile profile, Boots boots,
        HashSet<EnemyHuman> victims = null, int depth = 0)
    {
        var ragdoll = enemy.GetRagdollManager();
        var waist = Waist(enemy);
        var chest = Chest(enemy);
        var direction = Vector3.ProjectOnPlane(velocity, Vector3.up).normalized;
        enemy.RemoveSelfFromTurret();
        // Keep native death, disarming and objective credit without a Backbreaker bonus.
        enemy.BackbreakerKill(direction, false);
        if (!ragdoll) return;

        var bones = Bodies(ragdoll);
        float mass = 0f;
        Vector3 center = Vector3.zero;
        foreach (var b in bones)
        {
            if (!b || b.isKinematic) continue;
            center += b.worldCenterOfMass * b.mass;
            mass += b.mass;
        }
        if (mass <= 0f) return;
        center /= mass;
        // A rigid-body velocity field spins the entire skeleton without
        // changing its centre-of-mass velocity or pulling joints apart.
        Vector3 spin = Vector3.Cross(Vector3.up, direction) * (profile.Overkill ? 10f : 2.5f);
        foreach (var b in bones)
        {
            if (!b || b.isKinematic) continue;
            if (profile.Overkill || velocity.sqrMagnitude > 32f * 32f)
            {
                b.collisionDetectionMode = CollisionDetectionMode.Continuous;
                b.maxAngularVelocity = Mathf.Max(b.maxAngularVelocity, 18f);
            }
            b.velocity = velocity + Vector3.Cross(spin, b.worldCenterOfMass - center);
            b.angularVelocity = spin;
        }

        if (!profile.Bowling || !waist || !chest) return;
        var follow = ragdoll.gameObject.AddComponent<FollowThrough>();
        follow.victims = victims ?? new HashSet<EnemyHuman> { enemy };
        follow.waist = waist;
        follow.chest = chest;
        follow.previous = follow.Center;
        follow.profile = profile;
        follow.boots = boots;
        follow.heading = direction;
        follow.depth = depth;
        follow.remaining = profile.Overkill ? 1.5f : .85f;
    }

    void FixedUpdate()
    {
        var g = GameManager.instance;
        if (!waist || !chest || !g || !g.AI ||
            (remaining -= Time.fixedDeltaTime) <= 0f)
        { Destroy(this); return; }

        Vector3 start = previous, end = Center;
        previous = end;
        Vector3 delta = end - start;
        float speed = delta.magnitude / Time.fixedDeltaTime;
        if (speed < 5f) return;
        if (speed >= 12f) Hazards.Strike(g, start, end, .7f, true, broken);
        // The last generation, and any body once the budget is spent, only breaks props.
        if (depth >= 2 || victims.Count >= MaxVictims) return;

        var flat = Vector3.ProjectOnPlane(delta, Vector3.up);
        // Falling nearly straight down leaves no useful horizontal direction.
        bool falling = flat.sqrMagnitude < .25f * delta.sqrMagnitude;
        if (!falling) heading = flat.normalized;

        // Kills remove enemies synchronously. Snapshot only the contacts before
        // applying damage, never mutate the game's list inside its enumerator.
        List<EnemyHuman> contacts = null;
        foreach (var other in g.AI.GetActiveEnemies())
        {
            if (!other || other.dead || !other.isActiveAndEnabled || victims.Contains(other)) continue;
            bool downed = other.IsKnockedDown();
            // Standard leaves a downed guard for the player to stomp. A slow
            // body can't hurt them either, and must not use up the budget.
            if (downed && !(profile.Overkill && speed >= 12f)) continue;
            var feet = other.transform.position;
            var target = other.GetHeadAnchor().position;
            float low = feet.y + (downed ? .15f : .45f), high = Mathf.Max(target.y, low);
            if (downed || falling)
            {
                // Someone lying or leaning is hit anywhere from feet to head.
                var span = Vector3.ProjectOnPlane(target - feet, Vector3.up);
                target = feet + span * Mathf.Clamp01(Vector3.Dot(start - feet, span) / Mathf.Max(span.sqrMagnitude, .0001f));
            }
            target.y = (low + high) * .5f;
            var path = falling ? delta : flat;
            var t = Mathf.Clamp01(Vector3.Dot(target - start, path) / Mathf.Max(path.sqrMagnitude, .00001f));
            var closest = start + delta * t;
            target.y = Mathf.Clamp(closest.y, low, high);
            // Look from where the body passes the guard, not from behind the last corner.
            if ((closest - target).sqrMagnitude > 1f || Flight.Blocked(g, start, closest) || Flight.Blocked(g, closest, target)) continue;
            (contacts ??= new List<EnemyHuman>()).Add(other);
        }
        if (contacts == null) return;
        foreach (var other in contacts)
        {
            if (victims.Count >= MaxVictims) break;
            if (!other || other.dead || !victims.Add(other)) continue;
            var dir = heading;
            if (falling)
            {
                var away = Vector3.ProjectOnPlane(other.transform.position - end, Vector3.up);
                if (away.sqrMagnitude > .04f) dir = away.normalized;
            }
            if (profile.Overkill && speed >= 12f)
            {
                var chestPoint = Vector3.Lerp(other.transform.position, other.GetHeadAnchor().position, .82f);
                Launch(other, dir * Mathf.Min(speed * .68f, 45f) + Vector3.up * 7f, profile, boots, victims, depth + 1);
                Feedback(g, chestPoint);
            }
            else other.KnockDown(dir, true, true);
            // Brittle guards die from a knockdown too.
            if (other.dead) KickReward.Apply(g, other, profile.BowlingBonus, true);
        }
    }

    // A lighter version of the direct hit that fades with distance.
    void Feedback(GameManager g, Vector3 contact)
    {
        boots.Impact(g, contact, null);
        float near = 1f - .7f * Mathf.InverseLerp(5f, 35f, Vector3.Distance(contact, g.player.GetPosition()));
        g.inputManager.GetRumbleManager().CreateRumble(.55f * near, .45f * near, .12f);
        if (profile.Motion > 0) _ = new CameraShake(48f, .9f * near * profile.Motion, .11f);
    }
}
