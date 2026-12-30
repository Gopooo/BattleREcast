// Mod "Free cam": a free camera in battle, with a button in the window of the gear and the C key.
// Its camera is laid over those of the game, which keep working below: the interface is hidden, and all comes back as before on leaving.
using System;
using System.Reflection;
using BattleMode;
using UnityEngine;

public static class Mod
{
    static GameObject door;                             // the FREE CAM button of the window
    static bool plain;                                  // its copy failed: a simple button instead
    static Camera eye;
    static readonly FieldInfo panning = typeof(PanningCamera).GetField("_camRef", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    static Vector3 pivot, seenPivot, home;              // point looked at: wanted, shown (a little softer), at the start
    static float yaw, pitch, away, seenYaw, seenPitch, seenAway;
    static int fingers;                                 // fingers on the screen on the frame before
    static Vector2 middle;
    static float spread, touched, started;
    static bool ignored;                                // gesture begun on the menu of DEBUG CHEATS: not for the camera

    public static void Start() { LocalCamera.FreeCam = new EventDelegate.Callback(Toggle); }

    static bool On { get { return eye != null && LocalCamera.IsLooking(); } }

    static void Toggle() { if (On) Leave(); else Enter(); }

    // Button of the window: it closes first
    static void Pressed()
    {
        LocalCamera.Shut();
        if (LocalCamera.IsFighting() && !On) Enter();
    }

    public static bool Back()
    {
        if (!On) return false;
        Leave();
        return true;
    }

    // Several times per frame; the camera moves on Repaint only, once per frame
    public static void Draw()
    {
        if (!LocalCamera.IsFighting()) { if (eye != null) Leave(); return; }
        GameObject window = GUIManager.Instance == null ? null : GUIManager.Instance.m_confirmationPanel;
        bool asking = !On && window != null && window.activeInHierarchy;
        if (asking && door == null && !plain)
        {
            try { door = LocalCamera.Door("FREE CAM", !LocalCamera.IsOffline() || !LocalCamera.IsUnlocked(), false, new EventDelegate.Callback(Pressed)); }
            catch (Exception e) { Debug.LogException(e); }
            plain = door == null;
        }
        if (Event.current.type == EventType.Repaint)
        {
            if (Input.GetKeyDown(KeyCode.C)) { if (On) Leave(); else Enter(); }
            if (On) Move();
        }
        bool on = On;
        if (!on && !(asking && plain)) return;
        if (on && (LocalCamera.IsMenuOpen() || Time.unscaledTime - touched > 3f)) return;         // clean picture for screenshots; touching the screen brings it back
        float h = Screen.height, w = Screen.width;
        GUIStyle button = GUI.skin.GetStyle("button");
        button.fontSize = (int)(h / 46f);
        Color before = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.9f);
        if (GUI.Button(new Rect(w - h * 0.15f, h * 0.86f, h * 0.14f, h * 0.06f), on ? "EXIT" : "FREE CAM", button)) { if (on) Leave(); else Pressed(); }
        if (on && Time.unscaledTime - started < 6f)
        {
            GUIStyle box = GUI.skin.GetStyle("box");
            box.fontSize = (int)(h / 46f);
            GUI.Label(new Rect(w * 0.5f - h * 0.55f, h * 0.02f, h * 1.1f, h * 0.045f), "1 finger: turn     2 fingers: move, zoom     Keys: WASD / ZQSD, R, F, wheel", box);
        }
        GUI.color = before;
    }

    static void Enter()
    {
        Camera main = Camera.main, from = main;
        if (main == null) return;
        int mask = main.cullingMask;
        PanningCamera pan = PanningCamera.Instance;                 // the one of special attacks, which replaces the main one
        Camera other = pan == null ? null : panning.GetValue(pan) as Camera;
        if (other != null)
        {
            mask |= other.cullingMask;
            if (other.enabled) from = other;
        }
        GameObject made = new GameObject("FreeCam");
        eye = made.AddComponent<Camera>();
        eye.CopyFrom(from);
        eye.targetTexture = null;
        eye.rect = new Rect(0f, 0f, 1f, 1f);
        eye.cullingMask = mask;
        eye.depth = 90f;                                            // above all the others
        eye.nearClipPlane = 0.1f;
        eye.farClipPlane = Mathf.Max(from.farClipPlane, 500f);
        if (from.clearFlags != CameraClearFlags.Skybox)
        {
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = new Color(0f, 0f, 0f, 1f);
        }

        // Same view as before, turning around the middle of the two teams
        Transform t = from.transform;
        Vector3 angles = t.eulerAngles, place = t.position, ahead = t.forward, center = new Vector3(0f, 1.5f, 0f);
        ClientLogicUIHooks hooks = Global.GameApplication.FindConsumerGameInstance(true).ClientLogic.GetClientLogicUIHooksOrNull();
        if (hooks != null && hooks.CharacterBasePlayerACharacter1 != null && hooks.CharacterBasePlayerBCharacter1 != null)
            center = (hooks.CharacterBasePlayerACharacter1.transform.position + hooks.CharacterBasePlayerBCharacter1.transform.position) * 0.5f + new Vector3(0f, 1.5f, 0f);
        yaw = seenYaw = angles.y;
        pitch = seenPitch = angles.x > 180f ? angles.x - 360f : angles.x;
        away = seenAway = Mathf.Clamp(Vector3.Dot(center - place, ahead), 3f, 30f);
        pivot = seenPivot = home = place + ahead * away;
        made.transform.position = place;
        made.transform.rotation = t.rotation;

        fingers = 0;
        started = touched = Time.unscaledTime;
        LocalCamera.Look(eye);
    }

    static void Leave()
    {
        LocalCamera.Look(null);
        if (eye != null) UnityEngine.Object.Destroy(eye.gameObject);
        eye = null;
    }

    static float Key(KeyCode a, KeyCode b, KeyCode c) { return Input.GetKey(a) || Input.GetKey(b) || Input.GetKey(c) ? 1f : 0f; }

    static void Move()
    {
        float h = Screen.height, time = Mathf.Min(Time.deltaTime, 0.1f);
        Quaternion turn = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 right = turn * Vector3.right, up = turn * Vector3.up, ahead = turn * Vector3.forward;

        // Fingers, or mouse
        int count = Input.touchCount;
        Vector2 now = Vector2.zero;
        float gap = 0f;
        if (count >= 2)
        {
            Vector2 a = Input.GetTouch(0).position, b = Input.GetTouch(1).position;
            now = (a + b) * 0.5f;
            gap = Vector2.Distance(a, b);
            count = 2;
        }
        else if (count == 1) now = Input.GetTouch(0).position;
        else if (Input.GetMouseButton(0)) { now = Input.mousePosition; count = 1; }
        if (count > 0 && fingers == 0) ignored = LocalCamera.IsMenuOpen() && LocalCamera.Covers(now);
        if (count > 0 && count == fingers && !ignored)
        {
            float x = (now.x - middle.x) / h, y = (now.y - middle.y) / h;
            if (count == 1) { yaw += x * 180f; pitch = Mathf.Clamp(pitch - y * 180f, -85f, 85f); }
            else
            {
                pivot = pivot - (right * x + up * y) * (away * 1.15f);
                if (gap > 1f && spread > 1f) away = away * spread / gap;
            }
        }
        fingers = count; middle = now; spread = gap;

        // Keyboard (AZERTY and QWERTY) and wheel
        float forward = Key(KeyCode.W, KeyCode.Z, KeyCode.UpArrow) - Key(KeyCode.S, KeyCode.S, KeyCode.DownArrow);
        float side = Key(KeyCode.D, KeyCode.D, KeyCode.RightArrow) - Key(KeyCode.A, KeyCode.Q, KeyCode.LeftArrow);
        float rise = Key(KeyCode.R, KeyCode.R, KeyCode.PageUp) - Key(KeyCode.F, KeyCode.F, KeyCode.PageDown);
        float speed = (4f + away * 0.4f) * (Input.GetKey(KeyCode.LeftShift) ? 3f : 1f) * time;
        pivot = pivot + (ahead * forward + right * side + new Vector3(0f, rise, 0f)) * speed;
        float wheel = Input.GetAxis("Mouse ScrollWheel");
        away = Mathf.Clamp(away * Mathf.Clamp(1f - wheel, 0.5f, 1.5f), 0.5f, 80f);
        pivot = new Vector3(Mathf.Clamp(pivot.x, home.x - 80f, home.x + 80f), Mathf.Clamp(pivot.y, home.y - 30f, home.y + 60f), Mathf.Clamp(pivot.z, home.z - 80f, home.z + 80f));
        if (count > 0 || forward != 0f || side != 0f || rise != 0f || wheel != 0f) touched = Time.unscaledTime;

        float soft = Mathf.Clamp01(time * 14f);
        seenYaw += (yaw - seenYaw) * soft;
        seenPitch += (pitch - seenPitch) * soft;
        seenAway += (away - seenAway) * soft;
        seenPivot = Vector3.Lerp(seenPivot, pivot, soft);
        turn = Quaternion.Euler(seenPitch, seenYaw, 0f);
        Transform t = eye.transform;
        t.rotation = turn;
        t.position = seenPivot - turn * Vector3.forward * seenAway;
    }
}
