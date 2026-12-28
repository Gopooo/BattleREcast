// Free Play : choisir le stage et la musique sur une page entiere, avec l'image des stages, au lieu de les faire defiler un par un.
// Dessine par-dessus le menu avec les outils simples d'Unity (OnGUI). Le menu du jeu ne recoit pas les doigts pendant ce temps.
using System;
using UnityEngine;

static partial class LocalFreePlay
{
    static int gallery;                             // 0 : fermee, 1 + reglage
    static int page;
    static Texture2D[] pictures;                    // celles de la page affichee
    static int loaded;                              // page dont les images sont chargees, -1 : aucune
    static Vector2 pressed;
    static bool broken;                             // au moindre probleme : comme avant, un choix apres l'autre
    static UICamera[] screens;
    static LayerMask[] masks;

    // Page 0 : les choix du jeu. Ensuite : les stages en plus.
    static int First(int p, int per, int own) { return p == 0 ? 0 : own + (p - 1) * per; }

    static void OpenGallery(int setting)
    {
        if (gallery != 0) return;
        if (broken) { Change(setting); return; }
        int own = Own(setting), at = Get(setting), per = setting == Stage ? 12 : 28;
        gallery = 1 + setting;
        page = setting != Stage || at < own ? 0 : 1 + (at - own) / per;
        loaded = -1;
        screens = UnityEngine.Object.FindObjectsOfType<UICamera>();
        masks = new LayerMask[screens.Length];
        for (int i = 0; i < screens.Length; i++) { masks[i] = screens[i].eventReceiverMask; screens[i].eventReceiverMask = 0; }
    }

    // Touche retour, croix, choix fait, ou menu quitte.
    public static bool CloseGallery()
    {
        if (gallery == 0) return false;
        gallery = 0;
        Forget();
        if (screens != null) for (int i = 0; i < screens.Length; i++) if (screens[i] != null) screens[i].eventReceiverMask = masks[i];
        screens = null;
        return true;
    }

    static void Forget()
    {
        if (pictures != null) for (int i = 0; i < pictures.Length; i++) if (pictures[i] != null) UnityEngine.Object.Destroy(pictures[i]);
        pictures = null;
        loaded = -1;
    }

    static int Own(int setting) { return setting == Stage ? 11 : 14; }

    static bool Tap(Rect r, string text, GUIStyle style)
    {
        return GUI.Button(r, text, style) && Vector2.Distance(pressed, Input.mousePosition) < Screen.height * 0.05f;
    }

    static void Fill(Rect r, Color c) { GUI.color = c; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = Color.white; }

    static void Gallery()
    {
        if (gallery == 0) return;
        if (row == null || !open || !row.activeInHierarchy) { CloseGallery(); return; }
        int setting = gallery - 1, own = Own(setting), columns = 4, lines = setting == Stage ? 3 : 7, per = columns * lines;
        string[] all = Choices(setting);
        int pages = setting == Stage ? 1 + (all.Length - own + per - 1) / per : (all.Length + per - 1) / per, chosen = Get(setting);
        float w = Screen.width, h = Screen.height;
        bool paint = Event.current.type == EventType.Repaint;
        if (paint && Input.GetMouseButtonDown(0)) pressed = Input.mousePosition;
        if (paint && Input.GetMouseButtonUp(0))
        {
            float x = Input.mousePosition.x - pressed.x, y = Input.mousePosition.y - pressed.y;
            if (Mathf.Abs(x) > w * 0.1f && Mathf.Abs(x) > 2f * Mathf.Abs(y)) page = Mathf.Clamp(page + (x < 0f ? 1 : -1), 0, pages - 1);
        }
        if (page >= pages) page = pages - 1;
        int first = setting == Stage ? First(page, per, own) : page * per, last = setting == Stage && page == 0 ? own : Math.Min(all.Length, first + per);
        if (setting == Stage && loaded != page && Event.current.type == EventType.Layout)
        {
            Forget();
            loaded = page;
            pictures = new Texture2D[last - first];
            for (int i = 0; i < pictures.Length; i++)
            {
                try
                {
                    int n = first + i;
                    if (n >= own) pictures[i] = LocalStages.Picture(n - own);
                    else if (n > 0) pictures[i] = LocalStages.Picture(-1 - Prefab(n));
                }
                catch (Exception e) { Debug.LogException(e); }
            }
        }

        GUIStyle button = GUI.skin.GetStyle("button"), text = GUI.skin.GetStyle("label");
        TextAnchor before = text.alignment;
        bool wrap = text.wordWrap;
        text.alignment = TextAnchor.MiddleCenter;
        text.wordWrap = true;
        Fill(new Rect(0f, 0f, w, h), new Color(0.03f, 0.10f, 0.24f, 0.97f));
        text.fontSize = (int)(h / 20f);
        GUI.Label(new Rect(w * 0.2f, h * 0.015f, w * 0.6f, h * 0.09f), setting == Stage ? "SELECT STAGE" : "SELECT MUSIC", text);
        button.fontSize = (int)(h / 26f);
        float side = h * 0.13f, left = side, wide = w - 2f * side, high = h * 0.86f;
        bool shut = Tap(new Rect(w - side * 0.92f, h * 0.02f, side * 0.84f, h * 0.085f), "X", button);
        if (page > 0 && Tap(new Rect(side * 0.12f, h * 0.42f, side * 0.76f, h * 0.2f), "<", button)) page--;
        else if (page < pages - 1 && Tap(new Rect(w - side * 0.88f, h * 0.42f, side * 0.76f, h * 0.2f), ">", button)) page++;

        float cell = wide / columns, tall = high / lines, gap = h * 0.012f;
        int pick = -1;
        for (int i = first; i < last; i++)
        {
            int k = i - first;
            Rect r = new Rect(left + k % columns * cell + gap, h * 0.115f + k / columns * tall + gap, cell - 2f * gap, tall - 2f * gap);
            float edge = h * 0.006f;
            if (i == chosen) Fill(new Rect(r.x - edge, r.y - edge, r.width + 2f * edge, r.height + 2f * edge), new Color(1f, 0.80f, 0.15f, 1f));
            Fill(r, new Color(0.10f, 0.30f, 0.58f, 1f));
            Rect name = r;
            Texture2D picture = setting == Stage && loaded == page && pictures != null && k < pictures.Length ? pictures[k] : null;
            if (picture != null)
            {
                GUI.DrawTexture(r, picture, ScaleMode.ScaleAndCrop, false);
                name = new Rect(r.x, r.y + r.height * 0.77f, r.width, r.height * 0.23f);
                Fill(name, new Color(0f, 0.05f, 0.15f, 0.72f));
            }
            text.fontSize = (int)Mathf.Min(h / 34f, r.width / 11f);
            GUI.Label(name, all[i].Replace('_', ' '), text);
            if (Tap(r, "", text)) pick = i;
        }
        text.fontSize = (int)(h / 40f);
        if (pages > 1) GUI.Label(new Rect(w * 0.4f, h * 0.965f, w * 0.2f, h * 0.035f), (page + 1) + " / " + pages, text);
        text.alignment = before;
        text.wordWrap = wrap;
        if (pick >= 0)
        {
            PlayerPrefs.SetInt("battlecast_freeplay_" + setting, pick);
            PlayerPrefs.Save();
            for (int i = 0; i < Count; i++) Write(i);
        }
        if (pick >= 0 || shut) CloseGallery();
    }
}
