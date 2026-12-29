using System.Collections.Generic;
using System.IO;
using Enemy;
using HarmonyLib;
using UnityEngine;

namespace YourKick;

// A kill type of our own for the level timer. The game's HUD popup, results
// list and run overview read the seconds, label and icon straight from it.
[HarmonyPatch]
internal static class KickReward
{
    static readonly AccessTools.FieldRef<LevelCombatTimerIncreaseInformation, Texture> Icon =
        AccessTools.FieldRefAccess<LevelCombatTimerIncreaseInformation, Texture>("icon");
    static readonly AccessTools.FieldRef<LevelCombatTimerIncreaseInformation, float> Amount =
        AccessTools.FieldRefAccess<LevelCombatTimerIncreaseInformation, float>("amountIncrease");
    static readonly AccessTools.FieldRef<LevelCombatTimer, List<QueuedTimerIncrease>> Queue =
        AccessTools.FieldRefAccess<LevelCombatTimer, List<QueuedTimerIncrease>>("queuedIncreases");
    static LevelCombatTimerIncreaseInformation info;

    // The kill has already queued the game's 0.3 s reward for this guard.
    // Swap that entry, so one kill never pays twice. Zero keeps the original.
    internal static void Apply(GameManager g, EnemyHuman enemy, float seconds)
    {
        if (seconds <= 0f || !enemy) return;
        if (!info) info = Create();
        Amount(info) = seconds;
        var timer = g.levelController.GetCombatTimer();
        var entry = Queue(timer).Find(q => q.GetEnemy() == enemy && !q.IsVoided());
        if (entry == null) return;
        entry.OverrideInfo(info);
        g.levelController.GetGameplayTracker().GetKillInfoFromEnemy(enemy, true)?.SetKillScoreInfo(info);
    }

    static LevelCombatTimerIncreaseInformation Create()
    {
        var made = ScriptableObject.CreateInstance<LevelCombatTimerIncreaseInformation>();
        made.name = "Dropkick Kill";
        made.hideFlags = HideFlags.HideAndDontSave;
        using var stream = typeof(KickReward).Assembly.GetManifestResourceStream("dropkick.png");
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) { name = "Dropkick icon", hideFlags = HideFlags.HideAndDontSave };
        texture.LoadImage(bytes.ToArray(), true);
        texture.wrapMode = TextureWrapMode.Clamp;
        Icon(made) = texture;
        return made;
    }

    // The game looks labels up in its story file, which has no dropkick.
    [HarmonyPatch(typeof(LevelCombatTimerIncreaseInformation), nameof(LevelCombatTimerIncreaseInformation.GetDescription)), HarmonyPrefix]
    static bool Label(LevelCombatTimerIncreaseInformation __instance, ref string __result)
    {
        if (!info || __instance != info) return true;
        __result = "Dropkick Kill";
        return false;
    }
}
