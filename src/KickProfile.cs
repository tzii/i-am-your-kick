using UnityEngine;

namespace YourKick;

// Snapshot at takeoff. Switching modes cannot change a kick or a chain in progress.
internal readonly struct KickProfile
{
    internal readonly bool Overkill, Bowling;
    internal readonly float Speed, Launch, Lift, Hold, Motion, Bonus, BowlingBonus;

    internal KickProfile(bool overkill, bool bowling, float speed, float launch, float hold, float motion, float bonus, float bowlingBonus, PlayerMovement m)
    {
        Overkill = overkill;
        Bowling = bowling;
        float run = Mathf.Clamp01(Vector3.Dot(m.GetController().velocity, m.transform.forward) /
                                  Mathf.Max(1f, m.GetWalkSpeed() + m.GetAdditiveSprintSpeed()));
        Speed = speed + run * 4f;
        Launch = Mathf.Min(75f, (launch + run * 8f) * (overkill ? 2f : 1f));
        Lift = overkill ? 10.5f + Launch * .05f : 5.7f + Launch * .07f;
        Hold = Mathf.Min(.24f, hold * (overkill ? 1.55f : 1f));
        Motion = motion;
        // The timer itself only counts tenths.
        Bonus = Mathf.Round(bonus * 10f) / 10f;
        BowlingBonus = Mathf.Round(bowlingBonus * 10f) / 10f;
    }
}

public sealed class ModeNotice : MonoBehaviour
{
    static ModeNotice current;
    string label;
    float until;

    internal static void Show(bool overkill)
    {
        if (!current) current = new GameObject("Dropkick mode").AddComponent<ModeNotice>();
        current.label = overkill ? "DROPKICK    /    OVERKILL" : "DROPKICK    /    STANDARD";
        current.until = Time.unscaledTime + 1.35f;
    }

    void Update() { if (Time.unscaledTime >= until) Destroy(gameObject); }

    void OnGUI()
    {
        var style = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold, fontSize = Mathf.Clamp(Screen.height / 52, 14, 32) };
        float size = style.fontSize;
        GUI.Box(new Rect(Screen.width / 2f - 8f * size, Screen.height * .18f, size * 16f, size * 2.2f), label, style);
    }
}
