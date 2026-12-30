using System.Collections.Generic;
using System.IO;
using Enemy;
using HarmonyLib;
using UnityEngine;

namespace YourKick;

// Kill types of our own for the level timer. The game's HUD popup, results
// list and run overview read the seconds, label and icon straight from them.
[HarmonyPatch]
internal static class KickReward
{
    static readonly AccessTools.FieldRef<LevelCombatTimerIncreaseInformation, Texture> Icon =
        AccessTools.FieldRefAccess<LevelCombatTimerIncreaseInformation, Texture>("icon");
    static readonly AccessTools.FieldRef<LevelCombatTimerIncreaseInformation, float> Amount =
        AccessTools.FieldRefAccess<LevelCombatTimerIncreaseInformation, float>("amountIncrease");
    static readonly AccessTools.FieldRef<LevelCombatTimer, List<QueuedTimerIncrease>> Queue =
        AccessTools.FieldRefAccess<LevelCombatTimer, List<QueuedTimerIncrease>>("queuedIncreases");
    // One per label and amount. The results screen keeps a reference to every
    // kill's entry, so changing one in place would rewrite earlier kills.
    static readonly Dictionary<(bool, float), LevelCombatTimerIncreaseInformation> Made =
        new Dictionary<(bool, float), LevelCombatTimerIncreaseInformation>();

    // The kill has already queued the game's 0.3 s reward for this guard.
    // Swap that entry, so one kill never pays twice. Zero keeps the original.
    internal static void Apply(GameManager g, EnemyHuman enemy, float seconds, bool bowled)
    {
        if (seconds <= 0f || !enemy) return;
        var timer = g.levelController.GetCombatTimer();
        var entry = Queue(timer).Find(q => q.GetEnemy() == enemy && !q.IsVoided());
        if (entry == null) return;
        if (!Made.TryGetValue((bowled, seconds), out var info) || !info)
            Made[(bowled, seconds)] = info = Create(bowled, seconds);
        entry.OverrideInfo(info);
        g.levelController.GetGameplayTracker().GetKillInfoFromEnemy(enemy, true)?.SetKillScoreInfo(info);
    }

    static LevelCombatTimerIncreaseInformation Create(bool bowled, float seconds)
    {
        var made = ScriptableObject.CreateInstance<LevelCombatTimerIncreaseInformation>();
        made.name = bowled ? "Bowling Kill" : "Dropkick Kill";
        Amount(made) = seconds;
        made.hideFlags = HideFlags.HideAndDontSave;
        using var stream = typeof(KickReward).Assembly.GetManifestResourceStream(bowled ? "bowling.png" : "dropkick.png");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = made.name + " icon", hideFlags = HideFlags.HideAndDontSave };
        texture.LoadImage(bytes.ToArray(), true);
        texture.wrapMode = TextureWrapMode.Clamp;
        Icon(made) = texture;
        return made;
    }

    // The game looks labels up in its story file, which has neither of ours.
    [HarmonyPatch(typeof(LevelCombatTimerIncreaseInformation), nameof(LevelCombatTimerIncreaseInformation.GetDescription)), HarmonyPrefix]
    static bool Label(LevelCombatTimerIncreaseInformation __instance, ref string __result)
    {
        foreach (var made in Made.Values)
        {
            if (__instance != made) continue;
            __result = made.name;
            return false;
        }
        return true;
    }
}
