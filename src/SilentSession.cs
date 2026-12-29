using System;
using HarmonyLib;
using UnityEngine;

namespace YourKick;

// Keep clips playing for dialogue and cutscene timing. Some channels
// bypass listener volume, so mute them before the source starts too.
[HarmonyPatch]
internal static class SilentSession
{
    internal static readonly bool Enabled = Array.IndexOf(Environment.GetCommandLineArgs(), "-dropkick-silent") >= 0;
    static bool verified;

    [HarmonyPrepare]
    static bool Prepare() => Enabled;

    [HarmonyPatch(typeof(AudioObject), nameof(AudioObject.Play)), HarmonyPrefix]
    static void MuteSource(AudioSource ___source)
    {
        if (___source) ___source.mute = true;
    }

    [HarmonyPatch(typeof(HUDEnemyRadioCamera), nameof(HUDEnemyRadioCamera.PlayAudio)), HarmonyPrefix]
    static void MuteRadio(AudioSource ___audioSource)
    {
        if (___audioSource) ___audioSource.mute = true;
    }

    [HarmonyPatch(typeof(Sounds.SoundManager), "Update"), HarmonyPrefix]
    static bool SessionAudio()
    {
        AudioListener.volume = 0f;
        if (!verified && AudioListener.volume == 0f)
        {
            Debug.Log("[Dropkick] Silent session active. Game listener volume is zero.");
            verified = true;
        }
        return false;
    }
}
