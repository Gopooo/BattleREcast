// Camera libre en combat. C'est un ajout : le jeu ne l'a jamais proposee. Ajoute a Assembly-CSharp.dll par faire_dll.py.
// Une camera a part est posee par-dessus celles du jeu, qui continuent de travailler dessous sans etre touchees : l'interface
// est donc cachee, et tout revient comme avant en sortant.
// Le bouton est dans la fenetre "LEAVING BATTLE MODE", celle de l'engrenage. La touche C marche aussi. Seulement avec "Unlock all".
using System;
using BattleMode;
using UnityEngine;

static partial class LocalCamera
{
    static bool on;
    static GameObject door;                             // bouton FREE CAM de la fenetre
    static bool plain;                                  // copie du bouton ratee : bouton simple a la place
    static Camera eye;
    static Vector3 pivot, seenPivot, home;              // point regarde : voulu, affiche (avec un peu de douceur), au depart
    static float yaw, pitch, away, seenYaw, seenPitch, seenAway;
    static int fingers;                                 // doigts poses a l'image d'avant
    static Vector2 middle;
    static float spread, touched, started;
    static bool ignored;                                // geste commence sur le menu de triche : pas pour la camera
    static UICamera[] screens;                          // pour rendre le tactile a l'interface en sortant
    static LayerMask[] masks;
    static GameObject behind;
    static bool cards;

    static ClientLogic Logic
    {
        get
        {
            if (GameStateTracker.Instance == null || GameStateTracker.Instance.state != GameStateTracker.GameState.BattleMode) return null;
            GameInstance game = Global.GameApplication.FindConsumerGameInstance(true);
            return game == null || game.ClientLogic == null || game.ClientLogic.ClientStateFrameInfo == null ? null : game.ClientLogic;
        }
    }

    // Du debut du combat a la fin, sans l'ecran de victoire ou de defaite.
    static bool Fighting
    {
        get
        {
            ClientLogic logic = Logic;
            if (logic == null) return false;
            GamePlayPhase phase = logic.ClientStateFrameInfo.GetGamePlayPhase();
            return phase >= GamePlayPhase.MissionScriptBehaviour && phase < GamePlayPhase.GameOver;
        }
    }

    // "Unlock all" : le serveur donne tous les personnages, boss compris. L'hologramme de Kaos ne s'obtient pas autrement.
    static bool Unlocked { get { return !CharacterInventoryManager.Instance.IsCharacterLocked("c1421215-4741-47e2-9b0f-ff4aebce6cb8"); } }

    // Appele par OnGUI, plusieurs fois par image ; la camera ne bouge que pendant l'affichage, une fois par image.
    public static void Draw()
    {
        if (Event.current.type == EventType.Repaint) { LocalCode.Frame(); LocalMusic.Tick(); LocalRealms.Tick(); LocalEffects.Tick(on ? eye : null); }
        if (!Fighting) { if (on) Stop(); Finish(); return; }
        if (Event.current.type == EventType.Layout) LocalStages.Photo();
        GameObject window = GUIManager.Instance == null ? null : GUIManager.Instance.m_confirmationPanel;
        bool asking = !on && window != null && window.activeInHierarchy && Unlocked;
        if (asking && door == null && !plain)
        {
            try { door = Door("FREE CAM", !Offline, false, new EventDelegate.Callback(Enter)); }
            catch (Exception e) { Debug.LogException(e); }
            plain = door == null;
        }
        Cheats(asking);
        if (on && eye == null) Stop();
        if (Event.current.type == EventType.Repaint)
        {
            if (Input.GetKeyDown(KeyCode.C)) { if (on) Stop(); else if (Unlocked) Start(); }
            if (on) Move();
        }
        if (!on && !(asking && plain)) return;
        if (on && (open || Time.unscaledTime - touched > 3f)) return;         // image propre pour les captures ; toucher l'ecran le ramene
        float h = Screen.height, w = Screen.width;
        GUIStyle button = GUI.skin.GetStyle("button");
        button.fontSize = (int)(h / 46f);
        Color before = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, 0.9f);
        if (GUI.Button(new Rect(w - h * 0.15f, h * 0.86f, h * 0.14f, h * 0.06f), on ? "EXIT" : "FREE CAM", button)) { if (on) Stop(); else Enter(); }
        if (on && Time.unscaledTime - started < 6f)
        {
            GUIStyle box = GUI.skin.GetStyle("box");
            box.fontSize = (int)(h / 46f);
            GUI.Label(new Rect(w * 0.5f - h * 0.55f, h * 0.02f, h * 1.1f, h * 0.045f), "1 finger: turn     2 fingers: move, zoom     Keys: WASD / ZQSD, R, F, wheel", box);
        }
        GUI.color = before;
    }

    // Copie du bouton QUIT, sous la fenetre. Elle en fait partie : elle s'ouvre et se ferme avec elle.
    static GameObject Door(string text, bool alone, bool second, EventDelegate.Callback action)
    {
        UIButton model = GUIManager.Instance.m_confirmationBtnYes;
        if (model == null) return null;
        Transform a = model.transform, b = GUIManager.Instance.m_confirmationBtnNo.transform;
        GameObject made = UnityEngine.Object.Instantiate(model.gameObject) as GameObject;
        made.name = "LocalButton " + text;
        Transform t = made.transform;
        t.parent = a.parent;
        t.localRotation = a.localRotation;
        t.localScale = a.localScale;
        Detach(made);
        UIWidget size = made.GetComponent<UIWidget>();
        float high = (size == null ? 129f : size.height) * a.localScale.y, x = a.localPosition.x, y = b.localPosition.x;
        t.localPosition = new Vector3(alone ? (x + y) * 0.5f : second ? Mathf.Max(x, y) : Mathf.Min(x, y), Mathf.Min(a.localPosition.y, b.localPosition.y) - high * 1.9f, a.localPosition.z);

        // Texte. Un script du jeu y remettrait "QUIT" : il est coupe sur la copie.
        UILabel[] labels = made.GetComponentsInChildren<UILabel>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            MonoBehaviour[] all = labels[i].GetComponents<MonoBehaviour>();
            for (int j = 0; j < all.Length; j++) if (!(all[j] is UILabel)) all[j].enabled = false;
            labels[i].text = text;
        }
        BackButton back = made.GetComponent<BackButton>();
        if (back != null) back.enabled = false;
        UIEventTrigger other = made.GetComponent<UIEventTrigger>();
        if (other != null) UnityEngine.Object.Destroy(other);
        UIButton button = made.GetComponent<UIButton>();
        button.onClick.Clear();
        EventDelegate.Add(button.onClick, action);
        return made;
    }

    // Detache un element des bords de l'ecran, sinon NGUI le remet a sa place.
    static void Detach(GameObject g)
    {
        UIRect[] r = g.GetComponentsInChildren<UIRect>(true);
        for (int i = 0; i < r.Length; i++) if (r[i].gameObject == g) r[i].SetAnchor((Transform)null);
    }

    // Ferme la fenetre comme son bouton CANCEL. Dans cette version, l'engrenage coupe les cartes et c'est CANCEL qui les
    // rallume : les boutons de la scene appellent CardTouchManager.DisableTouches et EnableTouches. Cacher la fenetre ne suffit pas.
    static void Shut()
    {
        UIButton cancel = GUIManager.Instance.m_confirmationBtnNo;
        if (cancel != null)
        {
            UIEventTrigger other = cancel.GetComponent<UIEventTrigger>();
            if (other != null) { EventDelegate.Execute(other.onPress); EventDelegate.Execute(other.onRelease); EventDelegate.Execute(other.onClick); }
            EventDelegate.Execute(cancel.onClick);
        }
        GUIManager.Instance.m_confirmationPanel.SetActive(false);
        if (CardTouchManager.Instance != null) CardTouchManager.Instance.m_touchEnabled = true;
    }

    static void Enter()
    {
        Shut();
        if (Fighting && !on) Start();
    }

    // Touche retour ou Echap : sort de la camera libre, ou ferme le menu, au lieu de proposer de quitter le combat.
    public static bool Back()
    {
        if (LocalFreePlay.CloseGallery()) return true;
        if (on) { Stop(); return true; }
        if (!open) return false;
        Close();
        return true;
    }

    // L'interface et les cartes ne recoivent plus les doigts tant que la camera libre ou le menu de triche est ouvert.
    // Le jeu a deja un interrupteur pour les cartes.
    static void Block()
    {
        bool want = on || open;
        if (want == (screens != null)) return;
        CardTouchManager hand = CardTouchManager.Instance;
        if (want)
        {
            screens = UnityEngine.Object.FindObjectsOfType<UICamera>();
            masks = new LayerMask[screens.Length];
            for (int i = 0; i < screens.Length; i++) { masks[i] = screens[i].eventReceiverMask; screens[i].eventReceiverMask = 0; }
            behind = UICamera.fallThrough;
            UICamera.fallThrough = null;
            cards = hand != null && hand.m_touchEnabled;
            if (hand != null) hand.m_touchEnabled = false;
            return;
        }
        for (int i = 0; i < screens.Length; i++) if (screens[i] != null) screens[i].eventReceiverMask = masks[i];
        screens = null;
        if (UICamera.fallThrough == null && behind != null) UICamera.fallThrough = behind;
        behind = null;
        if (hand != null && cards) hand.m_touchEnabled = true;
    }

    static void Start()
    {
        Camera main = Camera.main, from = main;
        if (main == null) return;
        int mask = main.cullingMask;
        PanningCamera pan = PanningCamera.Instance;                 // celle des attaques speciales, qui remplace la principale
        if (pan != null && pan._camRef != null)
        {
            mask |= pan._camRef.cullingMask;
            if (pan._camRef.enabled) from = pan._camRef;
        }
        GameObject made = new GameObject("LocalCamera");
        eye = made.AddComponent<Camera>();
        eye.CopyFrom(from);
        eye.targetTexture = null;
        eye.rect = new Rect(0f, 0f, 1f, 1f);
        eye.cullingMask = mask;
        eye.depth = 90f;                                            // au-dessus de toutes les autres
        eye.nearClipPlane = 0.1f;
        eye.farClipPlane = Mathf.Max(from.farClipPlane, 500f);
        if (from.clearFlags != CameraClearFlags.Skybox)
        {
            eye.clearFlags = CameraClearFlags.SolidColor;
            eye.backgroundColor = new Color(0f, 0f, 0f, 1f);
        }

        // Meme vue qu'avant, en tournant autour du milieu des deux equipes.
        Transform t = from.transform;
        Vector3 angles = t.eulerAngles, place = t.position, ahead = t.forward, center = new Vector3(0f, 1.5f, 0f);
        ClientLogicUIHooks hooks = Logic.GetClientLogicUIHooksOrNull();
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
        on = true;
        Block();
    }

    static void Stop()
    {
        on = false;
        Block();
        if (eye != null) UnityEngine.Object.Destroy(eye.gameObject);
        eye = null;
    }

    static float Key(KeyCode a, KeyCode b, KeyCode c) { return Input.GetKey(a) || Input.GetKey(b) || Input.GetKey(c) ? 1f : 0f; }

    static void Move()
    {
        float h = Screen.height, time = Mathf.Min(Time.deltaTime, 0.1f);
        Quaternion turn = Quaternion.Euler(pitch, yaw, 0f);
        Vector3 right = turn * Vector3.right, up = turn * Vector3.up, ahead = turn * Vector3.forward;

        // Doigts, ou souris.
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
        if (count > 0 && fingers == 0) ignored = open && Covers(now);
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

        // Clavier (AZERTY et QWERTY) et molette.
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
