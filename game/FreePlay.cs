// Free Play : un mode du jeu d'origine que rien ne lancait plus. Ajoute a Assembly-CSharp.dll par faire_dll.py.
// Les reglages (stage, musique, ennemis, niveau) et le choix des ennemis sont des ajouts : ils n'existaient pas dans le jeu.
// STAGE et MUSIC : la moitie droite de leur texte passe au suivant, la moitie gauche au precedent. Le stage choisi se voit a la place de
// l'image de FREE PLAY. Un mod peut proposer ces choix autrement (LocalCode.Choose, mod-examples/stage_gallery).
// TEST lance les missions d'essai des developpeurs, restees dans le jeu sans aucun acces. Elles sont jouees telles quelles.
using System;
using System.Collections.Generic;
using BattleMode;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class LocalFreePlay
{
    static UIButton panel;                          // copie du panneau VS
    static UILabel title;                           // son texte
    static UILabel[] titles;                        // le meme texte et son ombre
    static GameObject row;                          // les reglages, sous les panneaux
    static UILabel[] values;
    static bool open;
    static float scale;                             // taille du texte des reglages
    static string test;                             // mission d'essai en cours
    static int phase;                               // 1 : choix des ennemis, 2 : choix de son equipe
    static List<CardInformation> enemies, enemyCards;
    static string[] tracks;                         // musiques du joueur
    static Texture2D picture;                       // image du panneau
    static Color32[] frame;                         // le cadre du panneau, ou le stage choisi est dessine a la place de l'image ; null : pas trouve
    static bool[] hole;                             // les points de ce dessin
    static int frameWide, frameHigh, holeX, holeY, holeWide, holeHigh;
    static Texture2D stage;                         // le panneau avec le stage choisi
    static int seen;                                // celui qui est montre, 0 : aucun

    public const int Stage = 0, Music = 1;
    const int Team = 2, Level = 3, Test = 4, Count = 5;

    static string Name(int setting) { return "STAGE,MUSIC,ENEMIES,LEVEL,TEST".Split(',')[setting]; }
    public static string[] Choices(int setting)
    {
        string places = "AIR,EARTH,FIRE,LIFE,MAGIC,TECH,UNDEAD,WATER,KAOS,DOJO";
        string[] mine = setting == Stage ? LocalStages.Names(false) : new string[0];         // stages du joueur, apres ceux du jeu
        if (setting == Music) mine = tracks == null ? tracks = LocalMusic.Names() : tracks;
        return (setting == Stage ? "RANDOM," + places + (mine.Length > 0 ? "," + string.Join(",", mine) : "") : setting == Music ? "SAME AS STAGE,RANDOM," + places + ",BOSS,OLD BATTLE" + (mine.Length > 0 ? "," + string.Join(",", mine) : "")
            : setting == Team ? "I CHOOSE,RANDOM,SAME AS MINE,ORIGINAL" : setting == Level ? "EASY,NORMAL,HARD" : "OFF,MILOTA 1,MILOTA 2,MILOTA 3,MILOTA 4,MILOTA 5,MILOTA 6,JINGHUI 1,TECH DEMO").Split(',');
    }
    // milotamission1 a 6, jinghuimission1 et tutorialtechdemo1
    static string TestId(int n)
    {
        return ("cbe81e26-a4e7-4916-b82e-e184e448b2c7,7ad5e0fa-72ff-4bb5-a284-dc63c1acde93,82a9b848-f661-4ae3-a34d-a25af245157b,"
            + "0f5d63b3-624f-4740-8522-6f9d3bc8e20a,41076f5c-121f-45fd-9c5f-9bf37ebdd3b9,5997f82c-5a5a-46c9-be22-bb6f14a33765,"
            + "4da14acb-bbea-44af-b003-b771d376c8b9,8203040a-c88f-41e1-b20f-c9edc5b8cc03").Split(',')[n - 1];
    }
    public static int Get(int setting)
    {
        int v = PlayerPrefs.GetInt("battlecast_freeplay_" + setting, setting == Level ? 1 : 0);
        return v < 0 || v >= Choices(setting).Length ? 0 : v;
    }

    // Combien de choix sont ceux du jeu ; ceux du joueur viennent apres.
    public static int Own(int setting) { return setting == Stage ? 11 : 14; }

    public static void Set(int setting, int value)
    {
        PlayerPrefs.SetInt("battlecast_freeplay_" + setting, value);
        PlayerPrefs.Save();
        if (row != null) for (int i = 0; i < Count; i++) Write(i);
        See();
    }

    // Les reglages sont a l'ecran.
    public static bool IsOpen() { return open && row != null && row.activeInHierarchy; }

    // L'image d'un choix de STAGE, null si elle n'existe pas. A detruire ensuite.
    public static Texture2D Picture(int choice)
    {
        return choice <= 0 ? null : choice >= Own(Stage) ? LocalStages.Picture(choice - Own(Stage)) : LocalStages.Picture(-1 - Prefab(choice));
    }

    static GameInstance Game { get { return Global.GameApplication.FindConsumerGameInstance(true); } }

    // --- Menu ---------------------------------------------------------------------------------

    // Remplace TweenAlpha.Begin pour le panneau VS du menu : le panneau FREE PLAY apparait et disparait avec lui.
    public static TweenAlpha Fade(GameObject vs, float seconds, float alpha)
    {
        try { Show(vs, seconds, alpha); }
        catch (Exception e) { Debug.LogException(e); }          // au pire, le menu reste celui d'origine
        return TweenAlpha.Begin(vs, seconds, alpha);
    }

    static void Show(GameObject vs, float seconds, float alpha)
    {
        phase = 0;
        if (alpha > 0f && panel == null && vs.activeInHierarchy)
        {
            MainMenu menu = UnityEngine.Object.FindObjectOfType(typeof(MainMenu)) as MainMenu;
            LocalStages.Names(true);
            tracks = null;
            if (menu != null && menu.m_storyButton != null) Build(menu, vs);
        }
        if (panel == null) return;
        Open(false);
        TweenAlpha.Begin(panel.gameObject, seconds, alpha);
        panel.enabled = alpha > 0f;
    }

    static void Build(MainMenu menu, GameObject vs)
    {
        Transform a = menu.m_storyButton.transform, b = vs.transform, room = b.parent;
        GameObject made = UnityEngine.Object.Instantiate(vs) as GameObject;
        Transform c = made.transform;
        c.parent = room;
        c.localRotation = b.localRotation;

        // Texte. Un script du jeu remet "VS" sur l'etiquette : il est coupe sur la copie.
        UILabel[] from = vs.GetComponentsInChildren<UILabel>(true), to = made.GetComponentsInChildren<UILabel>(true);
        title = null;
        titles = to;
        for (int i = 0; i < to.Length; i++)
        {
            if (i < from.Length && from[i] == menu.m_VSLockText) { to[i].gameObject.SetActive(false); to[i] = null; continue; }
            MonoBehaviour[] all = to[i].GetComponents<MonoBehaviour>();
            for (int j = 0; j < all.Length; j++) if (!(all[j] is UILabel)) all[j].enabled = false;
            to[i].text = "FREE PLAY";
            if (title == null) title = to[i];
        }
        // Le cadenas : memes images que le jeu cache quand VS est ouvert.
        UITexture[] pictures = made.GetComponentsInChildren<UITexture>(true);
        for (int i = 0; i < pictures.Length; i++) if (pictures[i].gameObject != made) pictures[i].gameObject.SetActive(false);

        UIButton[] buttons = made.GetComponentsInChildren<UIButton>(true);
        for (int i = 0; i < buttons.Length; i++) buttons[i].onClick.Clear();
        panel = made.GetComponent<UIButton>();
        EventDelegate.Add(panel.onClick, new EventDelegate.Callback(Press));

        // Trois panneaux au lieu de deux, centres au meme endroit, un peu plus petits si l'ecran est etroit.
        Detach(a); Detach(b); Detach(c);
        Vector3 pa = room.InverseTransformPoint(a.position), pb = b.localPosition, step = pb - pa, middle = (pa + pb) * 0.5f;
        float k = Mathf.Clamp((Screen.width * 1080f / Screen.height - 320f) / 1640f, 0.6f, 0.94f);
        a.position = room.TransformPoint(middle - step * k);
        b.localPosition = middle;
        c.localPosition = middle + step * k;
        a.localScale = a.localScale * k;
        b.localScale = b.localScale * k;
        c.localScale = b.localScale;

        try { Paint(made.GetComponent<UITexture>(), menu.m_storyButton.GetComponent<UITexture>()); }
        catch (Exception e) { Debug.LogException(e); }                  // au pire, l'image reste celle de VS
        seen = 0;
        row = null;
        try { if (title != null) Settings(made, c.InverseTransformPoint(a.position).x); }
        catch (Exception e) { Debug.LogException(e); row = null; }      // sans les reglages, le mode marche quand meme
    }

    // L'image : Jet-Vac (image de VS) contre Kaos (image de STORY), separes par un eclair. Elle est composee ici, a partir des
    // deux images du menu, a leur taille : la meme nettete, et aucune image a ajouter au jeu.
    static void Paint(UITexture target, UITexture story)
    {
        if (target == null || story == null || target.mainTexture == null || story.mainTexture == null) return;
        if (picture == null) picture = Compose(target.mainTexture, story.mainTexture);
        if (picture != null) target.mainTexture = picture;
    }

    // Les images du jeu ne sont pas lisibles directement : elles passent par la carte graphique.
    static Color32[] Read(Texture from, int w, int h)
    {
        RenderTexture room = RenderTexture.GetTemporary(w, h, 0), before = RenderTexture.active;
        Graphics.Blit(from, room);
        RenderTexture.active = room;
        Texture2D copy = new Texture2D(w, h, TextureFormat.ARGB32, false);
        copy.ReadPixels(new Rect(0f, 0f, w, h), 0, 0);
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(room);
        Color32[] all = copy.GetPixels32();
        UnityEngine.Object.Destroy(copy);
        return all;
    }

    static Texture2D Compose(Texture vs, Texture story)
    {
        int w = vs.width, h = vs.height;
        if (w < 64 || h < 64 || w > 2048 || h > 2048) return null;
        Color32[] a = Read(vs, w, h), b = Read(story, w, h);

        // Les deux panneaux ont le meme cadre et la meme bande bleue : l'image est l'endroit ou ils different.
        int[] columns = new int[w], lines = new int[h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = y * w + x;
                if (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 60) { columns[x]++; lines[y]++; }
            }
        int x0 = w / 2, x1 = w / 2, y0 = h * 55 / 100, y1 = y0;             // du milieu de l'image jusqu'au cadre
        while (x0 > 0 && columns[x0 - 1] > h / 8) x0--;
        while (x1 < w - 1 && columns[x1 + 1] > h / 8) x1++;
        while (y0 > 0 && lines[y0 - 1] > w / 8) y0--;
        while (y1 < h - 1 && lines[y1 + 1] > w / 8) y1++;
        int wide = x1 - x0 + 1, high = y1 - y0 + 1;
        if (wide < w / 2 || high < h / 2 || wide > w * 95 / 100 || high > h * 9 / 10) return null;     // autre dessin que prevu : on garde celle de VS

        // Un liseret de l'image d'origine reste au bord, et les coins ronds aussi.
        Hollow(vs, story, x0, y0, x1, y1);
        float inset = wide * 0.0045f, round = wide * 0.0205f;
        int left = (int)(wide * 0.08f), right = (int)(wide * 0.15f), edge = (int)(wide * 0.012f) + 1;
        for (int y = y0; y <= y1; y++)
        {
            float q = (y1 - y) / (float)high, seam = 0.40f + 0.06f * q + Zigzag(q * 7f, 0.018f) + Zigzag(q * 17f + 0.3f, 0.010f);     // q : 0 en haut
            for (int x = x0; x <= x1; x++)
            {
                float px = x - x0 + 0.5f, py = y - y0 + 0.5f, d = px / wide - seam;
                float cx = Mathf.Max(0f, Mathf.Max(inset + round - px, px - (wide - inset - round))), cy = Mathf.Max(0f, Mathf.Max(inset + round - py, py - (high - inset - round)));
                int i = y * w + x;
                if (cx * cx + cy * cy > round * round) { if (d > 0f) a[i] = b[i]; continue; }
                // Jet-Vac un peu plus a gauche, Kaos un peu plus a droite : des decalages entiers, donc aucun flou
                Color32 l = a[y * w + Mathf.Min(x1 - edge, x + left)], r = b[y * w + Mathf.Max(x0 + edge, x - right)];
                float side = Mathf.Clamp01(d * wide / 1.5f + 0.5f), far = Mathf.Abs(d), glow = 0f;
                if (far < 0.25f) glow = 0.75f * (float)(Math.Exp(-far / 0.010f) + 0.45 * Math.Exp(-far / 0.045f));
                l.r = Shade(l.r, r.r, side, glow * 255f);
                l.g = Shade(l.g, r.g, side, glow * 250f);
                l.b = Shade(l.b, r.b, side, glow * 235f);
                l.a = a[i].a;
                a[i] = l;
            }
        }
        Texture2D made = new Texture2D(w, h, TextureFormat.ARGB32, true);
        made.SetPixels32(a);
        made.Apply();
        return made;
    }

    static byte Shade(byte left, byte right, float side, float glow) { return (byte)Mathf.Min(255f, left + (right - left) * side + glow); }

    // Ligne brisee entre -size et size.
    static float Zigzag(float t, float size)
    {
        t = t - (int)t;
        return size * (t < 0.5f ? t * 4f - 1f : 3f - t * 4f);
    }

    // Detache un element des bords de l'ecran, sinon NGUI le remet a sa place.
    static void Detach(Transform t)
    {
        UIRect r = t.GetComponent<UIRect>();
        if (r != null) r.SetAnchor((Transform)null);
    }

    // Les reglages cote a cote, du bord gauche de STORY au bord droit de FREE PLAY. Un appui passe au choix suivant.
    static void Settings(GameObject made, float left)
    {
        Transform c = made.transform, model = title.transform;
        Bounds box = NGUIMath.CalculateRelativeWidgetBounds(c, c);
        float high = box.size.y, size = box.size.x, column = (size - left) / Count;
        GameObject all = new GameObject("FreePlaySettings");
        all.layer = made.layer;
        Transform r = all.transform;
        r.parent = c;
        r.localPosition = new Vector3(0f, 0f, 0f);
        r.localRotation = model.localRotation;
        r.localScale = new Vector3(1f, 1f, 1f);
        values = new UILabel[Count];
        scale = 0f;
        for (int i = 0; i < Count; i++)
        {
            GameObject g = UnityEngine.Object.Instantiate(title.gameObject) as GameObject;
            Transform t = g.transform;
            t.parent = r;
            t.localRotation = model.localRotation;
            t.localScale = new Vector3(1f, 1f, 1f);
            Detach(t);
            UILabel l = g.GetComponent<UILabel>();
            l.autoResizeBoxCollider = false;
            l.overflowMethod = UILabel.Overflow.ResizeFreely;
            l.multiLine = true;
            l.pivot = UIWidget.Pivot.Center;
            values[i] = l;
            if (scale == 0f)            // la meme taille partout : celle ou le choix le plus long tient dans sa colonne
            {
                l.text = LocalCode.Chooses() ? "MUSIC\nSAME AS STAGE" : "MUSIC\n< SAME AS STAGE >";
                scale = Mathf.Clamp(0.19f * high / Mathf.Max(1f, l.printedSize.y), 0f, 0.92f * column / Mathf.Max(1f, l.printedSize.x));
            }
            float s = scale;
            t.localScale = new Vector3(s, s, 1f);
            t.localPosition = new Vector3(left - size * 0.5f + box.center.x + column * (i + 0.5f), box.min.y - high * 0.2f, model.localPosition.z);
            BoxCollider zone = g.AddComponent<BoxCollider>();
            zone.center = new Vector3(0f, 0f, 0f);
            zone.size = new Vector3(column * 0.94f / s, high * 0.34f / s, 1f);
            UIButton button = g.AddComponent<UIButton>();
            EventDelegate.Add(button.onClick, i == Stage ? new EventDelegate.Callback(NextStage) : i == Music ? new EventDelegate.Callback(NextMusic)
                : i == Team ? new EventDelegate.Callback(NextTeam) : i == Level ? new EventDelegate.Callback(NextLevel) : new EventDelegate.Callback(NextTest));
        }
        for (int i = 0; i < Count; i++) Write(i);
        all.SetActive(false);
        row = all;
    }

    // Une mission d'essai a son stage, sa musique et ses personnages : les autres reglages sont eteints.
    static void Write(int setting)
    {
        string choice = Choices(setting)[Get(setting)].Replace('_', ' ');
        values[setting].text = Name(setting) + "\n" + (setting <= Music && !LocalCode.Chooses() ? "< " + choice + " >" : choice);
        values[setting].color = setting != Test && Get(Test) > 0 ? new Color(0.45f, 0.45f, 0.45f, 1f) : new Color(1f, 0.86f, 0.25f, 1f);
    }
    static void Change(int setting) { Step(setting, 1); }
    static void Step(int setting, int by)
    {
        int count = Choices(setting).Length;
        Set(setting, (Get(setting) + by + count) % count);
    }

    // STAGE et MUSIC : un mod propose le choix, sinon le suivant ou le precedent selon le cote touche.
    static void Pick(int setting)
    {
        if (LocalCode.Choose(setting)) return;
        Camera eye = NGUITools.FindCameraForLayer(values[setting].gameObject.layer);
        Step(setting, eye != null && Input.mousePosition.x < eye.WorldToScreenPoint(values[setting].transform.position).x ? -1 : 1);
    }

    static void NextStage() { Pick(Stage); }
    static void NextMusic() { Pick(Music); }
    static void NextTeam() { Change(Team); }
    static void NextLevel() { Change(Level); }
    static void NextTest() { Change(Test); }

    static void Open(bool on)
    {
        open = on && row != null;
        if (row != null) row.SetActive(open);
        if (titles != null) for (int i = 0; i < titles.Length; i++) if (titles[i] != null) titles[i].text = open ? "START" : "FREE PLAY";
        See();
    }

    // Montre le stage choisi a la place de l'image de FREE PLAY, tant que les reglages sont ouverts. RANDOM, une mission d'essai ou un
    // stage sans image : celle de FREE PLAY.
    static void See()
    {
        try
        {
            int now = open && panel != null && frame != null && Get(Test) == 0 ? Get(Stage) : 0;
            if (now == seen) return;
            seen = now;
            if (panel == null || frame == null) return;
            Texture2D from = now > 0 ? Picture(now) : null, made = null;
            if (from != null)
            {
                made = Framed(from);
                UnityEngine.Object.Destroy(from);
            }
            panel.GetComponent<UITexture>().mainTexture = made != null ? made : picture;
            if (stage != null) UnityEngine.Object.Destroy(stage);
            stage = made;
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // Le panneau, avec le milieu de cette image dans son cadre.
    static Texture2D Framed(Texture2D from)
    {
        int wide = Mathf.Max(holeWide, Mathf.RoundToInt(from.width * (float)holeHigh / from.height)), high = Mathf.Max(holeHigh, Mathf.RoundToInt(from.height * (float)wide / from.width));
        int left = (wide - holeWide) / 2, low = (high - holeHigh) / 2;
        Color32[] all = (Color32[])frame.Clone(), of = Read(from, wide, high);
        for (int y = 0; y < holeHigh; y++)
        {
            int to = (holeY + y) * frameWide + holeX, at = (low + y) * wide + left;
            for (int x = 0; x < holeWide; x++) if (hole[to + x]) all[to + x] = of[at + x];
        }
        Texture2D made = new Texture2D(frameWide, frameHigh, TextureFormat.ARGB32, true);
        made.SetPixels32(all);
        made.Apply();
        made.wrapMode = TextureWrapMode.Clamp;
        return made;
    }

    // Trouve les points du dessin dans le panneau : la ou les images de VS et de STORY different, jusqu'au cadre, et tout ce qui est entre.
    static void Hollow(Texture vs, Texture story, int x0, int y0, int x1, int y1)
    {
        int k = vs.width < 700 ? 2 : 1, w = vs.width * k, h = vs.height * k;            // un petit panneau est agrandi : le stage y est plus net
        Color32[] a = Read(vs, w, h), b = Read(story, w, h);
        int edge = 4 * k, left = Mathf.Max(0, x0 * k - edge), low = Mathf.Max(0, y0 * k - edge), right = Mathf.Min(w - 1, x1 * k + k - 1 + edge), top = Mathf.Min(h - 1, y1 * k + k - 1 + edge);
        int corner = (int)((x1 - x0 + 1) * k * 0.03f) + edge;
        bool[] made = new bool[w * h];
        for (int y = low; y <= top; y++)
            for (int x = left; x <= right; x++)
            {
                int i = y * w + x, dx = Mathf.Min(x - left, right - x), dy = Mathf.Min(y - low, top - y);
                bool inside = dx >= 2 * edge && dy >= 2 * edge && (dx >= corner || dy >= corner);
                made[i] = inside || Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 24;
            }
        // Au bord, un point ou les deux images se ressemblent par hasard n'est pas du cadre : ses voisins vers l'interieur et l'exterieur decident.
        for (int y = low + 1; y < top; y++)
            for (int x = left + 1; x < right; x++)
            {
                int i = y * w + x;
                if (!made[i] && (made[i - 1] && made[i + 1] || made[i - w] && made[i + w])) made[i] = true;
            }
        frame = a; hole = made;
        frameWide = w; frameHigh = h;
        holeX = left; holeY = low; holeWide = right - left + 1; holeHigh = top - low + 1;
    }

    // Premier appui : les reglages. Deuxieme appui : le jeu.
    static void Press()
    {
        if (!open && row != null) { Open(true); return; }
        enemies = enemyCards = null;
        test = null;
        GameInstance game = Game;
        game.GamePlayerData.ResetLastPlayedCampaignID();
        game.GamePlayerData.SelectedCharacters.Clear();
        game.PlayerDataManager.ClearSelectedDeckInfo();
        if (Get(Test) > 0 && Trial(game, TestId(Get(Test)))) return;
        Prepare();
        phase = Get(Team) == 0 ? 1 : 2;
        game.SetCharacterSelectSceneMode(CharacterSelectSceneMode.None);
        GameStateTracker.Instance.state = GameStateTracker.GameState.CharacterSelect;
    }

    // Une mission d'essai, avec son script, son equipe et ses ennemis. En mode Free Play, elle ne rapporte et n'enregistre rien.
    static bool Trial(GameInstance game, string id)
    {
        MissionDefinition m = DefinitionManager.Instance.GetDefinition<MissionDefinition>(id);
        if (m == null || m.playerCharacterIDs == null || !m.missionBehaviorDictionary.ContainsKey("tutorial")) return false;
        m.missionBehaviorDictionary["freeplay"] = m.missionBehaviorDictionary["tutorial"];
        test = id;
        phase = 0;
        game.GamePlayerData.SelectedMissionId = id;
        for (int i = 0; i < m.playerCharacterIDs.Count; i++) game.GamePlayerData.SelectedCharacters.Add(new CardInformation(m.playerCharacterIDs[i], CardVariant.None));
        game.NetworkGame.StartOfflineFreePlayGame();
        GameStateTracker.Instance.state = GameStateTracker.GameState.BattleMode;
        return true;
    }

    // Numero du decor dans le jeu.
    static int Prefab(int stage) { return int.Parse("1,2,3,11,10,6,7,8,4,9".Split(',')[stage - 1]); }

    // La fiche de mission utilisee est celle d'un essai des developpeurs (mode classe), que rien d'autre n'utilise.
    static void Prepare()
    {
        Settings.BattleModeVarsContainer vars = Global.GameApplication.Settings.BattleModeVars;
        string id = vars.RankedPlayMissionList.GetValue();
        MissionDefinition m = DefinitionManager.Instance.GetDefinition<MissionDefinition>(id);
        int extra = LocalStages.Names(false).Length, stage = Get(Stage), music = Get(Music), places = Choices(Stage).Length - 1 - extra, own = stage - places - 1;
        if (own >= 0)
        {
            stage = Array.IndexOf(Choices(Stage), LocalStages.Base(own));
            if (stage < 1 || stage > places) stage = 1;
        }
        if (stage == 0) stage = UnityEngine.Random.Range(1, places + 1);
        // sa musique a lui : celle du stage, ou celle choisie dans la liste
        string mine = music >= Own(Music) ? Choices(Music)[music] : music == 0 && own >= 0 ? LocalStages.Music(own) : null;
        if (music >= Own(Music)) music = 0;
        // 1 a 10 : comme les stages ; 11 : boss ; 12 : l'ancienne musique de combat, d'avant les royaumes
        if (music == 0) music = stage; else if (music == 1) music = UnityEngine.Random.Range(1, places + 2); else music--;
        m.stagePrefab = (MissionDefinition.MissionStages)Prefab(stage);
        LocalStages.Choose(m, own >= 0 ? own : -1);
        LocalMusic.Choose(m, mine, own >= 0 ? LocalStages.Ambience(own) : null);
        m.islandType = (MissionIsland.IslandType)int.Parse("6,7,1,2,8,4,5,3,10,12".Split(',')[stage - 1]);
        m.battleModeBGM = music == places + 2 ? "battle_music" : music == places + 1 ? "boss_music" : music == places ? "tutorial_music" : Choices(Stage)[music].ToLower() + "_mission_music";
        m.enemyMirrorMode = Get(Team) == 2;
        // Humeurs de l'ordinateur : celles de VS. Erreurs : 0.2 en VS, de 0 a 0.5 dans l'histoire.
        MissionDefinition vs = DefinitionManager.Instance.GetDefinition<MissionDefinition>(vars.DefaultMissionID.GetValue());
        float mistakes = Get(Level) == 0 ? 0.5f : Get(Level) == 1 ? 0.2f : 0f;
        m.AIInfo = new AIMissionDefinition(vs.AIInfo == null ? null : vs.AIInfo.MoodDefIdList, CharacterType.None, 0f, mistakes, null);
        Game.GamePlayerData.SelectedMissionId = id;
    }

    // --- Choix des equipes --------------------------------------------------------------------

    static bool Picking { get { return phase == 1 && Game.CharacterSelectSceneMode == CharacterSelectSceneMode.None; } }

    // Tous les personnages sont ouverts quand on choisit les ennemis, et seulement la.
    public static bool Everyone() { return Picking; }

    public static void Title(CharacterSelectManager screen)
    {
        if (!Picking) return;
        if (screen.m_selectTeamLabel != null) screen.m_selectTeamLabel.text = "SELECT 3 ENEMIES";
        if (screen.m_playerLabel != null) screen.m_playerLabel.text = "NEXT";
    }

    // L'equipe est choisie. Ennemis : le meme ecran revient pour choisir la sienne. Sinon : le combat.
    public static void Next(NetworkGame game)
    {
        if (!Picking) { phase = 0; game.StartOfflineFreePlayGame(); return; }
        GamePlayerData mine = Game.GamePlayerData;
        enemies = new List<CardInformation>(mine.SelectedCharacters);
        enemyCards = string.IsNullOrEmpty(mine.SelectedDeckID) ? null : new List<CardInformation>(mine.SelectedDeckCards);
        mine.SelectedCharacters.Clear();
        Game.PlayerDataManager.ClearSelectedDeckInfo();
        phase = 2;
        GameStateTracker.Instance.CallAllOnRemoveCallbacksThenFlush();
        SceneManager.LoadScene(SceneManager.GetActiveScene().name);
    }
    public static GameStateTracker.GameState After()
    {
        return phase == 2 ? GameStateTracker.GameState.CharacterSelect : GameStateTracker.GameState.BattleMode;
    }

    // --- Combat -------------------------------------------------------------------------------

    static bool On { get { return Game.NetworkGameClient.GetGamePlayMode() == NetworkGame.GamePlayMode.FreePlay; } }

    // Fin de NetworkGameClient.CreateClientConnectInfo. Sans reglage, le jeu met Hex, Hot Head et Whirlwind, sans aucune carte.
    public static NetworkGame.ClientConnectInfo Enemy(NetworkGame.ClientConnectInfo info)
    {
        if (!On) return info;
        List<CardInformation> team = info.BattleModeInfo.EnemyCharacterList, cards = info.BattleModeInfo.EnemyCardList;
        if (test != null)
        {
            // les ennemis et leurs cartes viennent deja de la mission ; son deck aussi, s'il existe
            bool first = true;
            string[] decks = MissionLoader.sGetPlayerDeckIDsForMission(test);
            for (int i = 0; decks != null && i < decks.Length; i++)
            {
                List<CardInformation> deck = CardListUtil.sGetCardInformationListFromCardDeckId(decks[i]);
                if (deck == null || deck.Count == 0) continue;
                if (first) info.BattleModeInfo.CardList.Clear();
                first = false;
                info.BattleModeInfo.CardList.AddRange(deck);
            }
            return info;
        }
        if (Get(Team) == 0 && enemies != null && enemies.Count > 0)
        {
            team.Clear(); team.AddRange(enemies);
            if (enemyCards != null && enemyCards.Count > 0) { cards.Clear(); cards.AddRange(enemyCards); }
        }
        else if (Get(Team) == 1) { team.Clear(); team.AddRange(Anyone()); }
        if (cards.Count == 0 && team.Count > 0) cards.AddRange(Deck(team));
        return info;
    }

    // Un personnage peut se battre s'il a une attaque et si son modele est dans les fichiers du jeu : celui de Kaos en personne
    // n'y est qu'avec la version iPad, et sans lui le combat ne demarrerait jamais.
    public static bool Usable(CharacterDefinition d)
    {
        return d.attackValue != null && d.attackValue.Length > 0 && !string.IsNullOrEmpty(d.foldername)
            && Global.GameApplication.GAAssetBundleManager.m_bundleNamesWithVariant.ContainsKey("battlemode/characters/" + d.foldername.ToLowerInvariant());
    }

    const string NoAttack = "ab1ded04-b11f-42ac-88aa-f26ef7410056";         // attaque provisoire, celle de Buzz : jamais au hasard
    const string Kaos = "4f376c34-e67e-44c4-9e5d-582a46458fb9", Hologram = "c1421215-4741-47e2-9b0f-ff4aebce6cb8";

    static List<CardInformation> Anyone()
    {
        List<string> ids = new List<string>();
        List<string> all = CharacterInventoryManager.Instance.GetAllCharacterIDs();
        for (int i = 0; i < all.Count; i++)
        {
            CharacterDefinition d = DefinitionManager.Instance.GetDefinition<CharacterDefinition>(all[i]);
            if (Usable(d) && d.basic_attack_card_id != NoAttack) ids.Add(all[i]);
        }
        List<CardInformation> team = new List<CardInformation>();
        while (team.Count < 3 && ids.Count > 0)
        {
            int n = UnityEngine.Random.Range(0, ids.Count);
            team.Add(new CardInformation(ids[n], CardVariant.None));
            ids.RemoveAt(n);
        }
        return team;
    }

    // Les ennemis et les boss jouent leurs propres cartes, celles de leurs decks de l'histoire. Le reste du deck est fait
    // comme celui de l'ordinateur en VS.
    static List<CardInformation> Deck(List<CardInformation> team)
    {
        List<CardInformation> own = new List<CardInformation>();
        Dictionary<string, bool> used = new Dictionary<string, bool>();
        List<string> decks = DefinitionManager.Instance.GetDefinitionIDList<DeckDefinition>(true);
        for (int i = 0; i < decks.Count; i++)
        {
            List<CardInformation> list = DefinitionManager.Instance.GetDefinition<DeckDefinition>(decks[i]).DeckCards;
            if (list != null) for (int j = 0; j < list.Count; j++) used[list[j].CardDefId] = true;
        }
        int[] count = new int[team.Count];
        List<string> all = DefinitionManager.Instance.GetDefinitionIDList<CardDefinition>(true);
        for (int i = 0; i < all.Count; i++)
        {
            if (!used.ContainsKey(all[i])) continue;
            CardDefinition d = DefinitionManager.Instance.GetDefinition<CardDefinition>(all[i]);
            if (d.IsCollectable || d.LimitedToCharacter == null) continue;
            for (int j = 0; j < team.Count; j++)
            {
                // Dans la derniere mission de l'histoire, l'hologramme joue les cartes de Kaos.
                if (count[j] >= 10 || !(d.LimitedToCharacter.Contains(team[j].CardDefId) || team[j].CardDefId == Hologram && d.LimitedToCharacter.Contains(Kaos))) continue;
                own.Add(new CardInformation(all[i], CardVariant.None)); own.Add(new CardInformation(all[i], CardVariant.None));
                count[j] += 2;
                break;
            }
        }
        return CardListUtil.sBuildNewAutoPopulatedCardInformationListForCharacters(CardListUtil.sCreateCardDefIdListFromCardInformationList(team),
            own, CardListUtil.sCreateFullSetOfCollectableCards(CardVariant.None), CardVariant.None);
    }

    // --- Missions d'essai : ce que le jeu ne sait plus afficher ---------------------------------

    // Leurs textes passaient par une fenetre de dialogue retiree du jeu : ils vont dans la bulle du tutoriel.
    public static DialogType Dialog(DialogType type) { return test != null && type == DialogType.UI && On ? DialogType.SpeechBubble : type; }

    // Les boutons NEXT et PREV ont ete retires aussi, et le script attendait la reponse pour toujours. Appele par OnGUI.
    public static void Draw()
    {
        if (test == null || !On || GameStateTracker.Instance.state != GameStateTracker.GameState.BattleMode || Game.ClientLogic == null) return;
        ClientPlaySystem.Manager client = Game.ClientLogic.ClientPlaySystemManager;
        if (client == null) return;
        PlayerInputRequestEntry entry = client.FindPlayerInputRequestEntryByPlayerInputRequestType(PlayerInputRequestType.DialogButton);
        DialogButtonPlayerInputRequest asked = entry == null ? null : entry.PlayerInputRequest as DialogButtonPlayerInputRequest;
        if (asked == null) return;
        GUIStyle style = GUI.skin.GetStyle("button");
        style.fontSize = Screen.height / 20;
        float w = Screen.height * 0.28f, h = Screen.height * 0.1f, x = Screen.width * 0.5f, y = Screen.height * 0.72f;
        DialogButtonResponseType answer = DialogButtonResponseType.None;
        bool both = asked.DialogButtonRequestType == DialogButtonRequestType.PrevNext;
        if (both || asked.DialogButtonRequestType == DialogButtonRequestType.Prev)
            if (GUI.Button(new Rect(both ? x - w * 1.05f : x - w * 0.5f, y, w, h), "PREV", style)) answer = DialogButtonResponseType.Prev;
        if (asked.DialogButtonRequestType != DialogButtonRequestType.Prev)
            if (GUI.Button(new Rect(both ? x + w * 0.05f : x - w * 0.5f, y, w, h), "NEXT", style)) answer = DialogButtonResponseType.Next;
        // une demande deja expiree peut encore trainer : la reponse va a toutes, le serveur ignore les anciennes
        for (int i = 0; i < 20 && entry != null && answer != DialogButtonResponseType.None; i++)
        {
            DialogButtonPlayerInputResponse r = new DialogButtonPlayerInputResponse(Game, entry.GetPlayerInputRequestId());
            r.SetDialogButtonResponseType(answer);
            client.SubmitPlayerInputResponse(r);
            entry = client.FindPlayerInputRequestEntryByPlayerInputRequestType(PlayerInputRequestType.DialogButton);
        }
    }

    // Quitter un combat : menu principal, et non la carte des royaumes.
    public static GameStateTracker.GameState Leave() { return On ? GameStateTracker.GameState.MainMenu : GameStateTracker.GameState.IslandSelect; }
}
