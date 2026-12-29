using System;
using HarmonyLib;
using UnityEngine;
using Object = UnityEngine.Object;

namespace YourKick;

// Use the installed kick prefab as a view model only. Its vanilla Initialize
// also spawns a damage trigger, so the two visual copies never call it.
internal sealed class Boots : IDisposable
{
    readonly Leg left, right;
    readonly GameObject swish, slam, spark;

    static readonly AccessTools.FieldRef<PlayerStompLeg, GameObject> Swish = AccessTools.FieldRefAccess<PlayerStompLeg, GameObject>("SFXKickLight");
    static readonly AccessTools.FieldRef<PlayerStompLeg, GameObject> Slam = AccessTools.FieldRefAccess<PlayerStompLeg, GameObject>("SFXKickHeavy");
    static readonly AccessTools.FieldRef<PlayerStompLeg, GameObject> Spark = AccessTools.FieldRefAccess<PlayerStompLeg, GameObject>("VFXImpact");
    static readonly AccessTools.FieldRef<PlayerStompLeg, Transform> Joint = AccessTools.FieldRefAccess<PlayerStompLeg, Transform>("legJointAnchor");
    static readonly AccessTools.FieldRef<PlayerStompLeg, Transform> Slide = AccessTools.FieldRefAccess<PlayerStompLeg, Transform>("legSubAnchor");
    static readonly AccessTools.FieldRef<Enemy.EnemyHuman, GameObject> Knockdown = AccessTools.FieldRefAccess<Enemy.EnemyHuman, GameObject>("SFXKnockdown");

    internal Boots(GameObject prefab, Transform parent)
    {
        var model = prefab.GetComponent<PlayerStompLeg>();
        swish = Swish(model);
        slam = Slam(model);
        spark = Spark(model);
        try
        {
            left = new Leg(prefab, parent, -1);
            right = new Leg(prefab, parent, 1);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Whoosh(GameManager g) => g.soundManager.CreateSound(swish, g.player.GetMovementScript().transform.position);

    internal void Thud(GameManager g, Vector3 contact) => g.soundManager.CreateSound(slam, contact);

    internal void Impact(GameManager g, Vector3 contact, Enemy.EnemyHuman heavyTarget)
    {
        Thud(g, contact);
        if (heavyTarget)
        {
            var knockdown = Knockdown(heavyTarget);
            if (knockdown && knockdown != slam) g.soundManager.CreateSound(knockdown, contact);
            g.player.GetHUD().GetHitIndicator().HitIndicator(false, false);
        }
        Object.Instantiate(spark, contact, Quaternion.identity);
    }

    internal void Pose(Transform camera, float age, float extension, float unwind, float shock)
    {
        left.Pose(camera, age, extension, unwind, shock);
        right.Pose(camera, age, extension, unwind, shock);
    }

    public void Dispose()
    {
        left?.Remove();
        right?.Remove();
    }

    sealed class Leg
    {
        readonly Transform root, joint, slide, knee, ankle;
        readonly Quaternion kneeRest, ankleRest;
        readonly int side;

        internal Leg(GameObject prefab, Transform parent, int side)
        {
            this.side = side;
            root = Object.Instantiate(prefab, parent).transform;
            try
            {
                var leg = root.GetComponent<PlayerStompLeg>();
                leg.enabled = false;
                joint = Joint(leg);
                slide = Slide(leg);
                if (!joint || !slide) throw new InvalidOperationException("Kick rig anchors are missing.");
                foreach (var bone in root.GetComponentsInChildren<Transform>(true))
                {
                    if (bone.name.EndsWith(":L_Leg_knee", StringComparison.Ordinal)) knee = bone;
                    if (bone.name.EndsWith(":L_Leg_ankle", StringComparison.Ordinal)) ankle = bone;
                }
                if (knee) kneeRest = knee.localRotation;
                if (ankle) ankleRest = ankle.localRotation;
                if (side > 0) root.localScale = new Vector3(-1, 1, 1);
            }
            catch
            {
                Remove();
                throw;
            }
        }

        internal void Pose(Transform camera, float age, float extension, float unwind, float shock)
        {
            if (!root) return;
            float lead = side < 0 ? 0f : .019f;
            float tuck = Mathf.SmoothStep(0f, 1f, (age - lead) / .084f);
            float push = Mathf.Clamp01(extension - lead * 12f * (1f - extension)) * (1f - unwind);
            float raise = tuck * (1f - unwind);
            float bend = raise * (1f - push);
            float spread = .31f + bend * .12f - push * .14f;
            var hip = new Vector3(side * spread, -.93f + raise * .27f - shock * .05f, -.23f);
            root.rotation = camera.rotation;
            // The camera is under a scaled rig. Work in metres, independent of its scale.
            root.position = camera.position + camera.rotation * hip - root.TransformVector(joint.localPosition);
            joint.localRotation = Quaternion.Euler(22f - 43f * raise + 12f * push + side * 1.8f,
                -4f * bend + 1.5f * push, 13f * raise - 7f * push + 4f * shock);
            slide.localPosition = Vector3.forward * (.51f + .46f * raise + .48f * push - .10f * shock);
            if (knee) knee.localRotation = kneeRest * Quaternion.Euler(0, 0, 43f * bend - 7f * push);
            if (ankle) ankle.localRotation = ankleRest * Quaternion.Euler(0, 0, -16f * bend + 9f * push);
        }

        internal void Remove() { if (root) Object.Destroy(root.gameObject); }
    }
}
