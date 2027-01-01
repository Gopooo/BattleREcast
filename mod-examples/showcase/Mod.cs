// Mod "Showcase cam": while nothing happens in the battle, a camera without interface goes around your Skylander, shot after shot;
// when an attack starts, it films the one that attacks from the front, then the one that is hit. A tap gives the interface back to play.
// Like Free cam, its camera is laid over those of the game, which keep working below.
using System;
using System.Reflection;
using BattleMode;
using UnityEngine;

public static class Mod
{
    // A shot: where it starts and ends around the Skylander (0: in front of it, 90: on the side of the camera of the game, 180: behind), tilt, distance (1: the whole body), height looked at (0: feet, 1: head)
    struct Shot
    {
        public float Time, Yaw, YawEnd, Pitch, PitchEnd, Away, AwayEnd, Look, LookEnd;
        public Shot(float time, float yaw, float yawEnd, float pitch, float pitchEnd, float away, float awayEnd, float look, float lookEnd)
        { Time = time; Yaw = yaw; YawEnd = yawEnd; Pitch = pitch; PitchEnd = pitchEnd; Away = away; AwayEnd = awayEnd; Look = look; LookEnd = lookEnd; }
    }

    static readonly Shot[] shots = new Shot[]
    {
        new Shot(4.5f, 100f, 25f, 8f, 8f, 1.1f, 1.05f, 0.5f, 0.5f),       // on its side, then up to its face
        new Shot(3.5f, 30f, 14f, -6f, -3f, 0.85f, 0.75f, 0.62f, 0.68f),       // from below, coming closer
        new Shot(7f, 205f, -12f, 13f, 11f, 1.1f, 1.1f, 0.5f, 0.5f),       // the great turn, from its back to its face
        new Shot(3.5f, 48f, 38f, 4f, 6f, 0.7f, 0.7f, 0.18f, 0.8f),       // from the feet to the head
        new Shot(4f, 195f, 150f, 12f, 10f, 1.35f, 1.3f, 0.6f, 0.6f),       // behind it, the opponent in front
        new Shot(4f, 130f, 40f, 24f, 5f, 1.4f, 0.95f, 0.5f, 0.55f),       // from above, coming down
    };

    // Attacks: from the front; the next ones when somebody stands there
    static readonly Shot[] attacks = new Shot[]
    {
        new Shot(3f, 36f, 24f, 4f, 3f, 1.3f, 1.15f, 0.52f, 0.52f),
        new Shot(3f, 58f, 46f, 6f, 5f, 1.3f, 1.15f, 0.52f, 0.52f),
        new Shot(3f, 85f, 72f, 8f, 7f, 1.3f, 1.15f, 0.52f, 0.52f),
    };

    const float Wide = 46f;                             // angle of view of the shots
    static readonly FieldInfo panning = typeof(PanningCamera).GetField("_camRef", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
    static readonly FieldInfo held = typeof(LocalCamera).GetField("eye", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);

    static GameObject door;                             // button of the window
    static bool failed, running, action, wasDown, cards, told;
    static Camera eye;
    static float quiet, busy, rested, began, note;      // last movement in the battle, since when it lasts, last touch, start of the shot
    static int now = -1, front;
    static bool acting;                                 // the shot is one of an attack
    static CharacterBase star;                          // the one that attacks, or that is hit

    static CharacterBase who;                           // the Skylander shown, and its size
    static Transform[] bones;
    static Renderer[] solids;
    static float ground, high, large, side = 1f;
    static Vector3 middle, anchor;                      // anchor: its place when the shot of an attack began
    static bool measured;

    static bool On { get { return eye != null; } }

    static ClientLogic Logic
    {
        get
        {
            GameInstance game = Global.GameApplication.FindConsumerGameInstance(true);
            return game == null || game.ClientLogic == null || game.ClientLogic.ClientStateFrameInfo == null ? null : game.ClientLogic;
        }
    }

    static CharacterBase Fighter(bool mine)
    {
        ClientLogic logic = Logic;
        if (logic == null) return null;
        ClientStateFrameInfo.CharacterData c = mine ? logic.ClientStateFrameInfo.FindCurrentCharacterDataForMe() : logic.ClientStateFrameInfo.FindCurrentCharacterDataForEnemy();
        return c == null ? null : c.CharacterBaseOrNull;
    }

    static bool Window
    {
        get
        {
            GameObject w = GUIManager.Instance == null ? null : GUIManager.Instance.m_confirmationPanel;
            return w != null && w.activeInHierarchy;
        }
    }

    static bool Down { get { return Input.touchCount > 0 || Input.GetMouseButton(0); } }

    // Button of the window: it closes first
    static void Pressed()
    {
        LocalCamera.Shut();
        if (running) Stop(); else Begin();
    }

    static void Begin()
    {
        if (!LocalCamera.IsFighting()) return;
        running = true;
        now = -1;
        who = null;
        quiet = Time.unscaledTime - 10f;
        busy = Time.unscaledTime;
        if (!told) note = Time.unscaledTime + 4f;
        told = true;
        Enter();
    }

    static void Stop() { running = false; Leave(); }

    public static bool Back()
    {
        if (!running || Window) return false;
        Stop();
        return true;
    }

    public static void Draw()
    {
        if (!LocalCamera.IsFighting()) { if (running) Stop(); return; }
        if (Window && door == null && !failed) Place();
        if (Event.current.type != EventType.Repaint) return;
        if (Window && door != null) Name(running ? "STOP SHOW" : "SHOWCASE");
        if (Input.GetKeyDown(KeyCode.V)) { if (running) Stop(); else if (!Window && !LocalCamera.IsLooking()) Begin(); }
        if (!running) return;
        if (On && held != null && !object.ReferenceEquals(held.GetValue(null), eye)) { Drop(); running = false; return; }      // another mod took the view
        Watch();
        bool down = Down;
        if (On)
        {
            if (wasDown && !down && !LocalCamera.IsMenuOpen()) { Leave(); rested = Time.unscaledTime; }       // a tap: the interface comes back, to play
            else
            {
                CardTouchManager hand = CardTouchManager.Instance;         // the game may give the cards back at a change of turn
                if (hand != null && hand.m_touchEnabled) { cards = true; hand.m_touchEnabled = false; }
                Film();
            }
        }
        else
        {
            if (down || Window || LocalCamera.IsMenuOpen() || LocalCamera.IsLooking()) rested = Time.unscaledTime;
            float free = Time.unscaledTime - rested;
            if (free > 6f || action && free > 0.2f) Enter();               // nobody plays, or an attack just started
        }
        wasDown = On && down;
        if (On && Time.unscaledTime < note)
        {
            GUIStyle box = GUI.skin.GetStyle("box");
            box.fontSize = (int)(Screen.height / 46f);
            GUI.Label(new Rect(Screen.width * 0.5f - Screen.height * 0.4f, Screen.height * 0.9f, Screen.height * 0.8f, Screen.height * 0.045f), "Tap the screen to play     Back: stop", box);
        }
    }

    static void Place()
    {
        try
        {
            bool free = LocalCamera.FreeCam != null;                       // Free cam is there too: ours goes on the line below
            door = LocalCamera.Door("SHOWCASE", free || !LocalCamera.IsOffline() || !LocalCamera.IsUnlocked(), false, new EventDelegate.Callback(Pressed));
            if (door == null) { failed = true; return; }
            if (!free) return;
            Transform t = door.transform;
            UIWidget size = door.GetComponent<UIWidget>();
            float tall = (size == null ? 129f : size.height) * t.localScale.y;
            t.localPosition = t.localPosition - new Vector3(0f, tall * 1.25f, 0f);
            UIRoot root = NGUITools.FindInParents<UIRoot>(door);
            if (root == null) return;
            Vector3 p = root.transform.InverseTransformPoint(t.position);
            float low = tall * 0.6f - root.activeHeight * 0.5f;            // not under the edge of the screen
            if (p.y < low) { p.y = low; t.position = root.transform.TransformPoint(p); }
        }
        catch (Exception e) { failed = true; Debug.LogException(e); }
    }

    static void Name(string text)
    {
        UILabel[] labels = door.GetComponentsInChildren<UILabel>(true);
        for (int i = 0; i < labels.Length; i++) if (labels[i].text != text) labels[i].text = text;
    }

    static Camera Special()
    {
        PanningCamera pan = PanningCamera.Instance;                        // the one of special attacks, which replaces the main one
        return pan == null ? null : panning.GetValue(pan) as Camera;
    }

    static void Enter()
    {
        Camera main = Camera.main, other = Special();
        if (main == null || LocalCamera.IsLooking()) return;
        Camera from = other != null && other.enabled ? other : main;
        eye = new GameObject("ShowcaseCam").AddComponent<Camera>();
        eye.CopyFrom(from);
        eye.targetTexture = null;
        eye.rect = new Rect(0f, 0f, 1f, 1f);
        eye.cullingMask = main.cullingMask | (other == null ? 0 : other.cullingMask);
        eye.depth = 90f;                                                   // above all the others
        eye.farClipPlane = Mathf.Max(from.farClipPlane, 500f);
        if (from.clearFlags != CameraClearFlags.Skybox)
        {
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = new Color(0f, 0f, 0f, 1f);
        }
        cards = false;
        wasDown = false;
        began = -1f;
        LocalCamera.Look(eye);
        Film();
    }

    static void Leave()
    {
        if (eye == null) return;
        LocalCamera.Look(null);
        CardTouchManager hand = CardTouchManager.Instance;
        if (cards && hand != null) hand.m_touchEnabled = true;
        Drop();
    }

    static void Drop()
    {
        if (eye != null) UnityEngine.Object.Destroy(eye.gameObject);
        eye = null;
    }

    // Does something happen? The two Skylanders at rest and no camera of a special attack: no.
    static void Watch()
    {
        CharacterBase a = Fighter(true), b = Fighter(false);
        Camera other = Special();
        bool first = Moves(a), second = Moves(b), special = other != null && other.enabled, moves = first || second;
        float t = Time.unscaledTime;
        if (!moves) busy = t;
        else if (t - busy > 12f) moves = false;                            // a movement without end is not an attack
        if (special || moves || a == null) quiet = t;
        bool before = action;
        action = t - quiet < 0.8f;
        if (!action) return;
        if (!before || star == null || star != a && star != b) star = null;
        if (star != null && (star == a ? first : second)) return;          // it has not finished
        if (first && second)
        {
            ClientStateFrameInfo info = Logic.ClientStateFrameInfo;        // both at once: the one whose turn it is
            CharacterBase owner = a;
            ClientStateFrameInfo.CharacterData c = info.FindCurrentCharacterDataForPlayerByPlayerType(info.GetCurrentPlayersTurn());
            if (c != null && c.CharacterBaseOrNull == b) owner = b;
            star = owner;
        }
        else if (first) star = a;
        else if (second) star = b;
        else if (star == null) star = a;
    }

    static bool Moves(CharacterBase c) { return c != null && !c.IsHidden && c.IsAnimationBusy(); }

    static void Film()
    {
        CharacterBase mine = Fighter(true);
        Transform t = eye.transform;
        CharacterBase shown = action ? star : mine;
        if (shown != null && !shown.IsHidden)
        {
            if (shown != who) { who = shown; measured = false; began = -1f; }
            if (action != acting) { acting = action; began = -1f; }
            Measure();
            if (measured)
            {
                if (began < 0f || !acting && Time.unscaledTime - began > shots[now].Time) Next();
                Shot s = acting ? attacks[front] : shots[now];
                Vector3 place, look;
                Aim(s, Mathf.Clamp01((Time.unscaledTime - began) / s.Time), out place, out look);
                t.position = place;
                t.rotation = Quaternion.LookRotation(look - place);
                eye.fieldOfView = Wide;
                eye.nearClipPlane = 0.05f;
                return;
            }
        }
        // The view of the game
        began = -1f;
        measured = false;
        Camera other = Special(), from = other != null && other.enabled ? other : Camera.main;
        if (from == null) return;
        t.position = from.transform.position;
        t.rotation = from.transform.rotation;
        eye.fieldOfView = from.fieldOfView;
        eye.nearClipPlane = from.nearClipPlane;
    }

    // The next shot where nobody stands between the camera and the Skylander
    static void Next()
    {
        began = Time.unscaledTime;
        anchor = middle;
        // The stages are only built for the camera of the game: ours stays on the same side, or it would see the emptiness behind
        CharacterBase enemy = Foe();
        Camera main = Camera.main;
        if (enemy != null && main != null)
        {
            Vector3 ahead = enemy.transform.position - who.transform.position, seen = main.transform.position - who.transform.position;
            side = ahead.z * seen.x - ahead.x * seen.z >= 0f ? 1f : -1f;
        }
        if (acting)
        {
            for (front = 0; front < attacks.Length; front++) if (Clear(attacks[front])) return;
            front = 0;
            return;
        }
        for (int i = 0; i < shots.Length; i++)
        {
            now = (now + 1) % shots.Length;
            if (Clear(shots[now])) return;
        }
        now = 0;
    }

    static CharacterBase Foe() { CharacterBase mine = Fighter(true); return who == mine ? Fighter(false) : mine; }

    static bool Clear(Shot s)
    {
        for (int i = 0; i <= 8; i++)
        {
            Vector3 from, look;
            Aim(s, i / 8f, out from, out look);
            ClientLogic logic = Logic;
            if (logic == null || logic.GetClientLogicUIHooksOrNull() == null) return true;
            ClientLogicUIHooks h = logic.GetClientLogicUIHooksOrNull();
            if (Hides(h.CharacterBasePlayerACharacter1, from) || Hides(h.CharacterBasePlayerACharacter2, from) || Hides(h.CharacterBasePlayerACharacter3, from)
                || Hides(h.CharacterBasePlayerBCharacter1, from) || Hides(h.CharacterBasePlayerBCharacter2, from) || Hides(h.CharacterBasePlayerBCharacter3, from)) return false;
        }
        return true;
    }

    static bool Hides(CharacterBase c, Vector3 from)
    {
        if (c == null || c == who || c.IsHidden || c.CharacterGameObj == null || !c.CharacterGameObj.activeInHierarchy) return false;
        Vector3 to = middle - from, at = c.transform.position - from;
        to.y = 0f; at.y = 0f;
        float length = to.magnitude;
        if (length < 0.01f) return false;
        float along = Vector3.Dot(at, to) / length, room = high * 0.4f;
        return along > -room && along < length - room && (at - to * (along / length)).magnitude < room;
    }

    // Place of the camera, and point looked at, at a moment (0 to 1) of a shot
    static void Aim(Shot s, float t, out Vector3 place, out Vector3 look)
    {
        CharacterBase enemy = Foe();
        Vector3 ahead = enemy == null ? who.transform.forward : enemy.transform.position - who.transform.position;     // it faces its opponent
        ahead.y = 0f;
        if (ahead.sqrMagnitude < 0.01f) ahead = Vector3.forward;
        float soft = t * t * (3f - 2f * t);
        t = Mathf.Lerp(t, soft, 0.6f);
        float yaw = Mathf.Lerp(s.Yaw, s.YawEnd, t) * side, pitch = Mathf.Lerp(s.Pitch, s.PitchEnd, t);
        float half = Mathf.Tan(Wide * 0.5f * Mathf.Deg2Rad), wide = half * Screen.width / Screen.height;
        float away = (Mathf.Max(high * 0.5f / half, large * 0.5f / wide) * 1.05f + large * 0.25f) * Mathf.Lerp(s.Away, s.AwayEnd, t);
        look = middle;
        look.y = ground + high * Mathf.Lerp(s.Look, s.LookEnd, t);
        Vector3 around = acting ? new Vector3(anchor.x, look.y, anchor.z) : look;      // attacks: the camera keeps its place and turns its head, a leap cannot push it into the opponent
        place = around + Quaternion.Euler(0f, yaw, 0f) * (Quaternion.LookRotation(ahead) * (Quaternion.Euler(-pitch, 0f, 0f) * new Vector3(0f, 0f, away)));
        place.y = Mathf.Max(place.y, who.transform.position.y + high * 0.12f);          // never under the ground
    }

    // Its size, by its bones: the boxes of the game are far too large
    static void Measure()
    {
        GameObject body = who.CharacterGameObj;
        if (body == null || !body.activeInHierarchy) { measured = false; return; }
        if (!measured)
        {
            SkinnedMeshRenderer[] skins = body.GetComponentsInChildren<SkinnedMeshRenderer>();
            int n = 0;
            for (int i = 0; i < skins.Length; i++) n += skins[i].bones.Length;
            bones = new Transform[n];
            n = 0;
            for (int i = 0; i < skins.Length; i++) { Transform[] b = skins[i].bones; for (int j = 0; j < b.Length; j++) bones[n++] = b[j]; }
            solids = n > 0 ? body.GetComponentsInChildren<MeshRenderer>() : body.GetComponentsInChildren<Renderer>();
        }
        bool any = false;
        Vector3 min = Vector3.zero, max = Vector3.zero;
        for (int i = 0; i < bones.Length; i++)
        {
            if (bones[i] == null) continue;
            Vector3 p = bones[i].position;
            if (!any) { min = max = p; any = true; }
            else { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        }
        if (!any)
        {
            for (int i = 0; i < solids.Length; i++)
            {
                if (solids[i] == null || !solids[i].enabled || solids[i] is ParticleSystemRenderer) continue;
                Bounds b = solids[i].bounds;
                if (!any) { min = b.min; max = b.max; any = true; }
                else { min = Vector3.Min(min, b.min); max = Vector3.Max(max, b.max); }
            }
        }
        if (!any) { measured = false; return; }
        min.y = Mathf.Min(min.y, who.transform.position.y);
        float tall = Mathf.Max((max.y - min.y) * 1.18f, 0.5f), across = Mathf.Max(new Vector2(max.x - min.x, max.z - min.z).magnitude * 1.1f, 0.5f);
        Vector3 center = (min + max) * 0.5f;
        float soft = measured ? Mathf.Clamp01(Time.deltaTime * 1.5f) : 1f;             // the camera does not shake with its breathing
        ground = Mathf.Lerp(ground, min.y, soft);
        high = Mathf.Lerp(high, tall, soft);
        large = Mathf.Lerp(large, across, soft);
        middle = Vector3.Lerp(middle, center, measured && acting ? Mathf.Clamp01(Time.deltaTime * 6f) : soft);         // it follows a leap
        measured = true;
    }
}
