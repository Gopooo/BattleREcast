// Mod "Stage photos": takes the pictures of the 10 stages of the game for Free Play, without the characters.
// During the next battle, each stage is loaded, photographed by the camera of the battle and removed. It is done once.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class Mod
{
    const string Key = "battlecast_stage_photos_2";
    static readonly int[] stages = { 1, 2, 3, 11, 10, 6, 7, 8, 4, 9 };         // AIR to DOJO, as in the choice STAGE

    static UILabel label;
    static bool running;
    static int at, good;
    static float since, ready;                          // start of the battle; the stage is loaded since
    static AsyncOperation loading;
    static List<Transform> others;                      // the objects at the top of the scene before the stage came
    static List<GameObject> scenery;                    // those that came with it
    static Camera eye;
    static string message;                              // shown for a few seconds at the end
    static float until;

    static bool Done { get { return PlayerPrefs.GetInt(Key, 0) == 1; } }
    static string Text { get { return Done ? "STAGE PHOTOS: DONE" : "STAGE PHOTOS: NEXT BATTLE"; } }

    // The button of the settings, to take them again
    public static void Settings(SettingsPanel panel)
    {
        label = LocalMusic.Add(panel, "StagePhotosButton", Text, new EventDelegate.Callback(Switch));
    }

    static void Switch() { Save(!Done); if (label != null) label.text = Text; }
    static void Save(bool done) { PlayerPrefs.SetInt(Key, done ? 1 : 0); PlayerPrefs.Save(); }

    static string Name(int n) { return ((MissionDefinition.MissionStages)stages[n]).ToString(); }

    public static void Frame()
    {
        if (!running && Done) return;
        if (!LocalCamera.IsFighting()) { if (running) Remove(); running = false; since = 0f; loading = null; return; }
        if (since == 0f) since = Time.unscaledTime;
        if (!running)
        {
            if (Time.unscaledTime - since < 3f || LocalCamera.IsLooking() || Camera.main == null) return;
            running = true;
            eye = Camera.main;
            at = good = 0;
            Begin();
            return;
        }
        if (loading != null)
        {
            if (!loading.isDone) { others = Top(); return; }
            loading = null;
            Global.GameApplication.GAAssetBundleManager.UnloadBundlesForScene(Name(at), false);
            List<Transform> now = Top();
            for (int i = 0; i < now.Count; i++) if (!others.Contains(now[i])) scenery.Add(now[i].gameObject);
            ready = Time.unscaledTime;
        }
        if (Time.unscaledTime - ready < 1f) return;             // its water, its smoke... have started
        try { if (scenery.Count > 0 && Shoot()) good++; }
        catch (Exception e) { Debug.LogException(e); }
        Remove();
        at++;
        if (at < stages.Length) { Begin(); return; }
        running = false;
        if (good > 0) Save(true);
        message = "PICTURES OF THE STAGES: " + good + " / " + stages.Length;
        until = Time.unscaledTime + 4f;
        Resources.UnloadUnusedAssets();
    }

    static List<Transform> Top()
    {
        List<Transform> top = new List<Transform>();
        Transform[] all = UnityEngine.Object.FindObjectsOfType<Transform>();
        for (int i = 0; i < all.Length; i++) if (all[i].parent == null) top.Add(all[i]);
        return top;
    }

    static void Remove()
    {
        for (int i = 0; scenery != null && i < scenery.Count; i++) if (scenery[i] != null) UnityEngine.Object.Destroy(scenery[i]);
        scenery = null;
    }

    static void Begin()
    {
        scenery = new List<GameObject>();
        others = Top();
        ready = Time.unscaledTime;
        try
        {
            Global.GameApplication.GAAssetBundleManager.LoadBundlesForScene(Name(at), null);
            loading = Application.LoadLevelAdditiveAsync(Name(at));
        }
        catch (Exception e) { Debug.LogException(e); loading = null; }
    }

    static bool Shoot()
    {
        if (eye == null) return false;
        // Only what came with this stage is drawn, and only its lights are on, for the time of this picture
        List<Renderer> hidden = new List<Renderer>();
        List<Light> dark = new List<Light>();
        List<Projector> shadows = new List<Projector>();          // those of the characters on the ground
        RenderTexture before = RenderTexture.active, old = eye.targetTexture;
        RenderTexture large = RenderTexture.GetTemporary(2560, 1440, 24), small = RenderTexture.GetTemporary(1280, 720, 0);      // reduced after: smooth edges
        try
        {
            Renderer[] all = UnityEngine.Object.FindObjectsOfType<Renderer>();
            for (int i = 0; i < all.Length; i++) if (all[i].enabled && !Mine(all[i].transform)) { all[i].enabled = false; hidden.Add(all[i]); }
            Light[] lights = UnityEngine.Object.FindObjectsOfType<Light>();
            for (int i = 0; i < lights.Length; i++) if (lights[i].enabled && !Mine(lights[i].transform)) { lights[i].enabled = false; dark.Add(lights[i]); }
            Projector[] marks = UnityEngine.Object.FindObjectsOfType<Projector>();
            for (int i = 0; i < marks.Length; i++) if (marks[i].enabled && !Mine(marks[i].transform)) { marks[i].enabled = false; shadows.Add(marks[i]); }
            eye.targetTexture = large;
            eye.Render();
            Graphics.Blit(large, small);
            RenderTexture.active = small;
            Texture2D picture = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            picture.ReadPixels(new Rect(0f, 0f, 1280f, 720f), 0, 0);
            string folder = Path.Combine(Application.persistentDataPath, "mods/stages");
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(Path.Combine(folder, "game_hd_" + stages[at] + ".png"), picture.EncodeToPNG());
            UnityEngine.Object.Destroy(picture);
            return true;
        }
        finally
        {
            eye.targetTexture = old;
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(large);
            RenderTexture.ReleaseTemporary(small);
            for (int i = 0; i < hidden.Count; i++) hidden[i].enabled = true;
            for (int i = 0; i < dark.Count; i++) dark[i].enabled = true;
            for (int i = 0; i < shadows.Count; i++) shadows[i].enabled = true;
        }
    }

    static bool Mine(Transform t)
    {
        for (int i = 0; i < scenery.Count; i++) if (scenery[i] != null && t.IsChildOf(scenery[i].transform)) return true;
        return false;
    }

    public static void Draw()
    {
        bool end = !running && message != null && Time.unscaledTime < until;
        if (!running && !end) return;
        float w = Screen.width, h = Screen.height;
        GUI.color = new Color(0.02f, 0.05f, 0.12f, 1f);
        GUI.DrawTexture(new Rect(0f, end ? h * 0.42f : 0f, w, end ? h * 0.16f : h), Texture2D.whiteTexture);
        GUI.color = Color.white;
        GUIStyle text = GUI.skin.GetStyle("label");
        TextAnchor before = text.alignment;
        text.alignment = TextAnchor.MiddleCenter;
        text.fontSize = (int)(h / 20f);
        GUI.Label(new Rect(0f, h * 0.42f, w, h * 0.16f), end ? message : "TAKING THE PICTURES OF THE STAGES: " + (at + 1) + " / " + stages.Length, text);
        text.alignment = before;
    }
}
