// Mod "Show FPS": frames per second at the top of the screen, with the average and the slowest moment of the last 20 seconds.
using UnityEngine;

public static class Mod
{
    static float[] past = new float[40];                // half seconds
    static int at, known, frames;
    static float since, slowest, worst;
    static float[] worsts = new float[40];
    static string text = "";

    public static void Frame()
    {
        float now = Time.realtimeSinceStartup;
        if (since == 0f) { since = now; return; }
        frames++;
        if (Time.unscaledDeltaTime > slowest) slowest = Time.unscaledDeltaTime;
        if (now - since < 0.5f) return;
        float fps = frames / (now - since);
        past[at] = fps;
        worsts[at] = slowest;
        at = (at + 1) % past.Length;
        if (known < past.Length) known++;
        float sum = 0f;
        worst = 0f;
        for (int i = 0; i < known; i++) { sum += past[i]; if (worsts[i] > worst) worst = worsts[i]; }
        text = "FPS " + Mathf.RoundToInt(fps) + "     20 s: average " + Mathf.RoundToInt(sum / known) + ", longest frame " + Mathf.RoundToInt(worst * 1000f) + " ms";
        frames = 0;
        slowest = 0f;
        since = now;
    }

    public static void Level(string scene) { at = known = 0; }

    public static void Draw()
    {
        if (Event.current.type != EventType.Repaint) return;
        float h = Screen.height, w = Screen.width;
        GUIStyle style = GUI.skin.GetStyle("label");
        TextAnchor before = style.alignment;
        style.alignment = TextAnchor.MiddleCenter;
        style.fontSize = (int)(h / 40f);
        Rect r = new Rect(w * 0.5f - h * 0.4f, 0f, h * 0.8f, h * 0.045f);
        GUI.color = new Color(0f, 0f, 0f, 0.6f);
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUI.Label(r, text, style);
        style.alignment = before;
    }
}
