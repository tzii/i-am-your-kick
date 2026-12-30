using System.Collections.Generic;
using Enemy;
using UnityEngine;

namespace YourKick;

// Breakable level props in the way of a dive or a flying guard.
internal static class Hazards
{
    static Collider[] near = new Collider[64];

    // Each dive or body passes its own set, so it damages a prop only once,
    // however many colliders the prop has or steps it takes to pass.
    // A diving player leaves explosives alone, because the blast would hit them.
    internal static bool Strike(GameManager g, Vector3 from, Vector3 to, float radius, bool explosives, HashSet<Enemy.Enemy> done)
    {
        bool struck = false;
        int count;
        // A full buffer may have left something out. Grow it and look again.
        while ((count = Physics.OverlapCapsuleNonAlloc(from, to, radius, near, Physics.AllLayers, QueryTriggerInteraction.Collide)) == near.Length)
            near = new Collider[near.Length * 2];
        for (int i = 0; i < count; i++)
        {
            var receiver = near[i] ? near[i].GetComponent<DamageReceiver>() : null;
            var prop = receiver ? receiver.GetEnemy() as EnvironmentalHazardDestructible : null;
            if (!prop || prop.dead || done.Contains(prop) || !explosives && prop is EnvironmentalHazardExplosive) continue;
            // The prop can be level geometry itself. Only something else is cover.
            if (Physics.Linecast(from, near[i].bounds.center, out var cover, g.layermasks.levelGeometry, QueryTriggerInteraction.Ignore) &&
                cover.collider.GetComponentInParent<EnvironmentalHazardDestructible>() != prop) continue;
            done.Add(prop);
            prop.Damage(prop is EnvironmentalHazardExplosive ? 99f : 1f);
            struck = true;
        }
        return struck;
    }
}
