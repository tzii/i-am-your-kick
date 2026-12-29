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
    Transform waist, chest;
    Vector3 previous;
    int depth;
    float remaining;
    bool overkill;
    const int MaxVictims = 4;
    Vector3 Center => Vector3.Lerp(waist.position, chest.position, .45f);

    internal static void Launch(EnemyHuman enemy, Vector3 velocity, bool overkill, bool bowling,
        HashSet<EnemyHuman> victims = null, int depth = 0)
    {
        var ragdoll = enemy.GetRagdollManager();
        var waist = Waist(enemy);
        var chest = Chest(enemy);
        var direction = Vector3.ProjectOnPlane(velocity, Vector3.up).normalized;
        enemy.RemoveSelfFromTurret();
        // Keep native death, disarming and objective credit without a second timer bonus.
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
        Vector3 spin = Vector3.Cross(Vector3.up, direction) * (overkill ? 10f : 2.5f);
        foreach (var b in bones)
        {
            if (!b || b.isKinematic) continue;
            if (overkill || velocity.sqrMagnitude > 32f * 32f)
            {
                b.collisionDetectionMode = CollisionDetectionMode.Continuous;
                b.maxAngularVelocity = Mathf.Max(b.maxAngularVelocity, 18f);
            }
            b.velocity = velocity + Vector3.Cross(spin, b.worldCenterOfMass - center);
            b.angularVelocity = spin;
        }

        if (!bowling || !waist || !chest || depth >= 2) return;
        var follow = ragdoll.gameObject.AddComponent<FollowThrough>();
        follow.victims = victims ?? new HashSet<EnemyHuman> { enemy };
        follow.waist = waist;
        follow.chest = chest;
        follow.previous = follow.Center;
        follow.overkill = overkill;
        follow.depth = depth;
        follow.remaining = overkill ? 1.5f : .85f;
    }

    void FixedUpdate()
    {
        var g = GameManager.instance;
        if (!waist || !chest || !g || !g.AI || victims.Count >= MaxVictims ||
            (remaining -= Time.fixedDeltaTime) <= 0f)
        { Destroy(this); return; }

        Vector3 start = previous, end = Center;
        previous = end;
        Vector3 delta = end - start;
        float speed = delta.magnitude / Time.fixedDeltaTime;
        if (speed < 5f) return;

        // Kills remove enemies synchronously. Snapshot only the contacts before
        // applying damage, never mutate the game's list inside its enumerator.
        List<EnemyHuman> contacts = null;
        foreach (var other in g.AI.GetActiveEnemies())
        {
            if (!other || other.dead || !other.isActiveAndEnabled || other.IsKnockedDown() || victims.Contains(other)) continue;
            var target = other.GetHeadAnchor().position;
            var flat = Vector3.ProjectOnPlane(delta, Vector3.up);
            var t = Mathf.Clamp01(Vector3.Dot(target - start, flat) / Mathf.Max(flat.sqrMagnitude, .00001f));
            var closest = start + delta * t;
            target.y = Mathf.Clamp(closest.y, other.transform.position.y + .45f, target.y);
            if ((closest - target).sqrMagnitude > 1f || Flight.Blocked(g, start, target)) continue;
            (contacts ??= new List<EnemyHuman>()).Add(other);
        }
        if (contacts == null) return;
        var dir = Vector3.ProjectOnPlane(delta, Vector3.up).normalized;
        if (dir.sqrMagnitude < .5f) return;
        foreach (var other in contacts)
        {
            if (victims.Count >= MaxVictims) break;
            if (!other || other.dead || !victims.Add(other)) continue;
            if (overkill && speed >= 12f)
                Launch(other, dir * Mathf.Min(speed * .68f, 45f) + Vector3.up * 7f, true, true, victims, depth + 1);
            else other.KnockDown(dir, true, true);
        }
    }
}
