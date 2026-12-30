// Ce que partagent le menu de triche (Cheats.cs) et les mods qui prennent la camera en combat (mod-examples/free_cam) : les boutons de
// la fenetre "LEAVING BATTLE MODE", et l'interface qui ne recoit plus les doigts pendant ce temps.
using System;
using BattleMode;
using UnityEngine;

public static partial class LocalCamera
{
    static bool on;                                     // la vue est celle d'un mod
    static Camera eye;                                  // sa camera
    // La camera d'un mod : la fonction qui l'allume et l'eteint. Le menu de triche a alors son bouton FREE CAM.
    public static EventDelegate.Callback FreeCam;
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

    // La fenetre "LEAVING BATTLE MODE" est ouverte, et ses boutons en plus peuvent s'y montrer.
    public static bool Asking()
    {
        GameObject window = GUIManager.Instance == null ? null : GUIManager.Instance.m_confirmationPanel;
        return !on && window != null && window.activeInHierarchy && Fighting && Unlocked;
    }

    // Un mod montre le combat avec sa camera ; null : c'est fini. L'interface et les cartes sont coupees entre les deux.
    public static void Look(Camera view)
    {
        eye = view;
        on = view != null;
        Block();
    }

    // Pour les mods (des methodes : l'outil qui ajoute ce code au jeu ne garde pas les proprietes).
    public static bool IsLooking() { return on; }
    public static bool IsFighting() { return Fighting; }
    public static bool IsOffline() { return Offline; }
    public static bool IsUnlocked() { return Unlocked; }

    // Le menu de triche est ouvert.
    public static bool IsMenuOpen() { return open; }

    // Appele par OnGUI, plusieurs fois par image.
    public static void Draw()
    {
        if (Event.current.type == EventType.Repaint) { LocalCode.Frame(); LocalMusic.Tick(); LocalRealms.Tick(); LocalEffects.Tick(on ? eye : null); }
        LocalCode.Draw();
        if (!Fighting) { if (on) Look(null); Finish(); return; }
        if (Event.current.type == EventType.Layout) LocalStages.Photo();
        if (on && eye == null) Look(null);
        Cheats(Asking());
    }

    // Copie du bouton QUIT, sous la fenetre. Elle en fait partie : elle s'ouvre et se ferme avec elle.
    public static GameObject Door(string text, bool alone, bool second, EventDelegate.Callback action)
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
    public static void Shut()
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

    // Touche retour ou Echap : pour les mods, ou ferme le menu, au lieu de proposer de quitter le combat.
    public static bool Back()
    {
        if (LocalCode.Back()) return true;
        if (!open) return false;
        Close();
        return true;
    }

    // L'interface et les cartes ne recoivent plus les doigts tant qu'un mod tient la camera ou que le menu de triche est ouvert.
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
}
