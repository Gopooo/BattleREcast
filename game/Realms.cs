// Royaumes en plus dans l'histoire : un dossier par royaume dans "mods/realms". Le serveur lit les memes fichiers (textes, pieces).
//   realm.txt            after=<identifiant de l'ile d'avant> : l'ile s'ouvre quand sa derniere mission est gagnee
//                        standin=<identifiant d'un personnage du jeu> : remplace un ennemi absent
//                        stage=<fiche de mission>,<stage> : un stage de mods/stages, avec sa musique (une ligne par mission)
//                        place=x,y : facultatif, position sur la carte par rapport a l'ile d'avant. Sinon, une place libre est cherchee.
//                        arrow=x0,y0,x1,y1,longueur,angle : facultatif, les deux bouts de l'eclair par rapport a l'ile d'avant, puis la longueur
//                          et l'angle de l'eclair copie. Sinon, il garde ses proportions entre ses deux iles
//                        effect=image,devant,nombre,duree,x,y,dispersion x,y,trajet x,y,taille,largeur/hauteur,croissance,opacite,r,g,b,rotation
//                          image animee sur l'ile (fumee, lueur...), centree sur elle ; une ligne par effet
//   island.json          l'ile, ecrite comme dans les fiches du jeu (nom, campagne, liste des missions)
//   mission*.json        les missions, ecrites comme celles du jeu       deck*.json : les cartes des ennemis
//   texts.json           les textes (lus par le serveur)
//   island.png, icon.png dessin de l'ile et symbole de l'element
// L'ile est une copie de celle d'avant, l'eclair une copie d'un eclair de la carte. Au moindre probleme, la carte reste celle du jeu.
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;

public static class LocalRealms
{
    static List<IslandDefinition> islands;
    static List<string> folders;
    static Dictionary<string, string> stages;                   // mission -> fichier de stage
    static Dictionary<string, Texture2D> pictures;
    static IslandSelectManager map;
    static List<IslandSelectIslandButton> buttons;              // un par royaume, null si absent
    static List<UITexture> icons, titles;
    static List<UITexture> puffs;                               // images animees, avec leur ligne "effect", leur numero et leur ile
    static List<float[]> moves;
    static List<int> numbers, owners;

    static string Folder { get { return Path.Combine(Application.persistentDataPath, "mods/realms"); } }

    static string Value(string text, string name)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith(name + "=")) return lines[i].Substring(name.Length + 1).Trim();
        return "";
    }

    // mods/realms/log.txt : ce qui s'est passe, puisque le jeu ne montre pas ses erreurs.
    static void Note(string text)
    {
        Debug.Log("REALM: " + text);
        try { File.AppendAllText(Path.Combine(Folder, "log.txt"), text + "\n"); }
        catch (Exception e) { Debug.LogException(e); }
    }

    static object Read(string file, Type type) { return JsonConvert.DeserializeObject(File.ReadAllText(file), type); }

    // Appele quand toutes les fiches du jeu et les cartes en plus sont lues.
    public static void Load(Dictionary<string, DefinitionBase> all)
    {
        islands = new List<IslandDefinition>();
        folders = new List<string>();
        stages = new Dictionary<string, string>();
        pictures = new Dictionary<string, Texture2D>();
        if (!Directory.Exists(Folder)) return;
        try { File.Delete(Path.Combine(Folder, "log.txt")); }
        catch (Exception e) { Debug.LogException(e); }
        string[] found = Directory.GetDirectories(Folder);
        Array.Sort(found, string.CompareOrdinal);
        for (int i = 0; i < found.Length; i++)
        {
            try { if (File.Exists(Path.Combine(found[i], "realm.txt"))) Realm(all, found[i]); }
            catch (Exception e) { Note(found[i] + ": " + e); }      // un royaume abime n'empeche pas les autres
        }
    }

    static void Realm(Dictionary<string, DefinitionBase> all, string folder)
    {
        string text = File.ReadAllText(Path.Combine(folder, "realm.txt")), after = Value(text, "after"), standin = Value(text, "standin");
        IslandDefinition island = (IslandDefinition)Read(Path.Combine(folder, "island.json"), typeof(IslandDefinition));
        AdventureDefinition story = null;
        List<DefinitionBase> list = new List<DefinitionBase>(all.Values);
        for (int i = 0; i < list.Count; i++)
        {
            AdventureDefinition a = list[i] as AdventureDefinition;
            if (a == null || a.islands == null) continue;
            for (int j = 0; j < a.islands.Count; j++) if (a.islands[j].Id == after) story = a;
        }
        if (story == null) { Note(folder + ": the island before it was not found"); return; }

        string[] files = Directory.GetFiles(folder, "deck*.json");
        for (int i = 0; i < files.Length; i++)
        {
            DeckDefinition deck = (DeckDefinition)Read(files[i], typeof(DeckDefinition));
            for (int j = deck.DeckCards.Count - 1; j >= 0; j--) if (!all.ContainsKey(deck.DeckCards[j].CardDefId)) deck.DeckCards.RemoveAt(j);
            if (!all.ContainsKey(deck.Id)) all.Add(deck.Id, deck);
        }
        files = Directory.GetFiles(folder, "mission*.json");
        for (int i = 0; i < files.Length; i++)
        {
            MissionDefinition m = (MissionDefinition)Read(files[i], typeof(MissionDefinition));
            for (int j = 0; j < m.enemyCharacterIDs.Count; j++) if (!all.ContainsKey(m.enemyCharacterIDs[j]))
            {
                Note(Path.GetFileName(files[i]) + ": enemy " + m.enemyCharacterIDs[j] + " is not installed");
                m.enemyCharacterIDs[j] = standin;
            }
            if (!all.ContainsKey(m.Id)) all.Add(m.Id, m);
            string[] lines = text.Replace("\r", "").Split('\n');
            string start = "stage=" + Path.GetFileNameWithoutExtension(files[i]) + ",";
            for (int j = 0; j < lines.Length; j++) if (lines[j].StartsWith(start)) stages[m.Id] = lines[j].Substring(start.Length).Trim();
        }
        story.islands.Add(island);
        islands.Add(island);
        folders.Add(folder);
        Note(island.name + ", " + files.Length + " missions");
    }

    // Fichier du stage d'une mission, null si elle garde celui du jeu.
    public static string Stage(MissionDefinition m)
    {
        string name;
        if (m == null || m.Id == null || stages == null || !stages.TryGetValue(m.Id, out name)) return null;
        string file = Path.Combine(Application.persistentDataPath, "mods/stages/" + name + ".txt");
        return File.Exists(file) ? file : null;
    }

    // Image "realm_<dossier>_<image>" demandee par un menu du jeu.
    public static Texture2D Picture(string name)
    {
        int cut = name.LastIndexOf('_');
        if (cut < 7) return null;
        return Image(Path.Combine(Folder, name.Substring(6, cut - 6)), name.Substring(cut + 1));
    }

    static Texture2D Image(string folder, string name)
    {
        string file = Path.Combine(folder, name + ".png");
        Texture2D image;
        if (pictures.TryGetValue(file, out image) && image != null) return image;
        if (!File.Exists(file)) return null;
        image = new Texture2D(2, 2, TextureFormat.ARGB32, true);
        image.LoadImage(File.ReadAllBytes(file));
        image.wrapMode = TextureWrapMode.Clamp;
        pictures[file] = image;
        return image;
    }

    // --- La carte ------------------------------------------------------------------------------

    // Debut d'IslandSelectManager.InitIslands : les boutons des royaumes en plus rejoignent les autres, le jeu fait le reste.
    public static void Map(IslandSelectManager m)
    {
        if (islands == null || islands.Count == 0) return;
        if (map != m)
        {
            map = m;
            Note("map opened, " + m.campaignButtons.Count + " buttons");
            buttons = new List<IslandSelectIslandButton>();
            icons = new List<UITexture>();
            titles = new List<UITexture>();
            puffs = new List<UITexture>();
            moves = new List<float[]>();
            numbers = new List<int>();
            owners = new List<int>();
            for (int i = 0; i < islands.Count; i++) { buttons.Add(null); icons.Add(null); titles.Add(null); }
        }
        for (int i = 0; i < islands.Count; i++)
        {
            if (buttons[i] != null) continue;
            GameObject made = null, bolt = null;
            try
            {
                string text = File.ReadAllText(Path.Combine(folders[i], "realm.txt")), after = Value(text, "after");
                IslandSelectIslandButton from = null;
                IslandSelectMapArrowBehavior model = null;
                for (int j = 0; j < m.campaignButtons.Count; j++)
                {
                    IslandSelectIslandButton b = m.campaignButtons[j];
                    if (b == null) continue;
                    if (b.m_islandID == after) from = b;
                    for (int k = 0; b.m_incomingArrows != null && k < b.m_incomingArrows.Count; k++)
                    {
                        IslandSelectMapArrowBehavior a = b.m_incomingArrows[k];
                        // de preference l'eclair qui mene a l'ile d'avant
                        if (a != null && a.sourceIsland != null && a.destinationIsland != null && (model == null || b.m_islandID == after)) model = a;
                    }
                }
                if (from == null || model == null) { Note("this map has no button or arrow to copy"); continue; }

                Transform top = Top(from);                      // l'ile entiere, dessin compris
                Tree(top, 0);
                Tree(model.transform, 0);
                Vector3 go = Place(m, from, top.parent, Value(text, "place"));
                made = Copy(top.gameObject);
                made.name = "Realm " + islands[i].name;
                made.transform.position = top.position + go;
                IslandSelectIslandButton mine = made.GetComponentInChildren<IslandSelectIslandButton>();
                mine.m_islandImage = (UITexture)Own(from.m_islandImage, mine.m_islandImage, made.transform, go);
                mine.m_elementIcon = (UISprite)Own(from.m_elementIcon, mine.m_elementIcon, made.transform, go);
                mine.m_campaignNameBox = (UISprite)Own(from.m_campaignNameBox, mine.m_campaignNameBox, made.transform, go);
                mine.m_campaignNameLabel = (UILabel)Own(from.m_campaignNameLabel, mine.m_campaignNameLabel, made.transform, go);
                if (mine.m_button == null || !mine.m_button.transform.IsChildOf(made.transform) || !mine.m_checkIcon.transform.IsChildOf(made.transform)) throw new Exception("the button is outside of its island");
                mine.m_islandID = islands[i].Id;
                mine.m_campaignID = islands[i].campaigns[0].Id;
                mine.m_incomingArrows = new List<IslandSelectMapArrowBehavior>();
                Transform scroll = m.m_scrollBehavior.m_scrollView.transform;
                Vector3 pan = scroll.parent == null ? go : scroll.parent.InverseTransformVector(go);
                mine.m_newIslandScrollViewPos = from.m_newIslandScrollViewPos - new Vector3(pan.x, pan.y, 0f);
                Renderer[] smoke = made.GetComponentsInChildren<Renderer>(true);             // les effets de l'ile copiee
                for (int j = 0; j < smoke.Length; j++) smoke[j].enabled = false;
                Texture2D picture = Image(folders[i], "island"), symbol = Image(folders[i], "icon");
                if (picture != null)
                {
                    mine.m_islandImage.material = null;                                       // celui du jeu est partage, on n'y touche pas
                    mine.m_islandImage.shader = Shader.Find("Unlit/Transparent Colored");
                    mine.m_islandImage.mainTexture = picture;
                }
                if (symbol != null)
                {
                    icons[i] = Over(mine.m_elementIcon, symbol);
                    titles[i] = Over(m.m_islandElementSprite, symbol);
                }

                bolt = Copy(model.gameObject);
                bolt.name = "Realm arrow";
                Bend(bolt.transform, model.transform, model, from, mine);
                float[] ends = Numbers(Value(text, "arrow"), 0);
                if (ends.Length == 6)
                {
                    Vector3 middle = new Vector3((ends[0] + ends[2]) * 0.5f, (ends[1] + ends[3]) * 0.5f, 0f);
                    float dx = ends[2] - ends[0], dy = ends[3] - ends[1];
                    bolt.transform.position = from.transform.position + top.parent.TransformVector(middle);
                    Vector3 flat = bolt.transform.localPosition;
                    bolt.transform.localPosition = new Vector3(flat.x, flat.y, model.transform.localPosition.z);
                    bolt.transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(dy, dx) * Mathf.Rad2Deg - ends[5]) * model.transform.rotation;
                    bolt.transform.localScale = model.transform.localScale * (Mathf.Sqrt(dx * dx + dy * dy) / ends[4]);
                }
                IslandSelectMapArrowBehavior arrow = bolt.GetComponent<IslandSelectMapArrowBehavior>();
                arrow.sourceIsland = from;
                arrow.destinationIsland = mine;
                arrow.adventureDefinition = m.m_adventureDefinition;
                arrow.enabledStateObjects = Mine(model.enabledStateObjects, arrow.enabledStateObjects, bolt.transform, model, from, mine);
                arrow.disabledStateObjects = Mine(model.disabledStateObjects, arrow.disabledStateObjects, bolt.transform, model, from, mine);
                mine.m_incomingArrows.Add(arrow);
                if (m.mapArrows != null) m.mapArrows.Add(arrow);
                Hide(m, model.transform, bolt.transform);

                m.campaignButtons.Add(mine);
                buttons[i] = mine;
                try { Effects(text, i, mine.m_islandImage); }
                catch (Exception e) { Note("effects: " + e); }          // sans ses effets, l'ile reste bonne
                Vector3 at = made.transform.localPosition, was = top.localPosition;
                Note(islands[i].name + " on the map, place=" + (int)(at.x - was.x) + "," + (int)(at.y - was.y));
            }
            catch (Exception e)
            {
                Note("map: " + e);
                if (made != null) UnityEngine.Object.Destroy(made);
                if (bolt != null) UnityEngine.Object.Destroy(bolt);
            }
        }
    }

    // Le plus petit groupe qui contient le bouton d'une ile et son dessin, sans contenir une autre ile.
    static Transform Top(IslandSelectIslandButton b)
    {
        Transform t = b.transform;
        while (!b.m_islandImage.transform.IsChildOf(t) && t.parent != null && t.parent.GetComponentsInChildren<IslandSelectIslandButton>(true).Length == 1) t = t.parent;
        return t;
    }

    // Une piece de l'ile copiee : deja dedans, ou a copier a part si la carte la range ailleurs.
    static UIWidget Own(UIWidget old, UIWidget made, Transform inside, Vector3 go)
    {
        if (made != null && made.transform.IsChildOf(inside)) return made;
        if (old == null) return null;
        GameObject g = Copy(old.gameObject);
        IslandSelectIslandButton[] more = g.GetComponentsInChildren<IslandSelectIslandButton>(true);
        for (int i = 0; i < more.Length; i++) more[i].gameObject.SetActive(false);              // les boutons ranges sous le dessin
        g.transform.position = old.transform.position + go;
        g.transform.parent = inside;
        UIWidget w = g.GetComponent<UIWidget>();
        Note(old.name + " was outside of the island");
        return w;
    }

    static void Tree(Transform t, int depth)
    {
        if (depth > 3) return;
        string line = "";
        for (int i = 0; i < depth; i++) line += "  ";
        Vector3 p = t.localPosition;
        line += t.name + (t.gameObject.activeSelf ? "" : " (off)") + " " + (int)p.x + "," + (int)p.y + "," + (int)p.z + " x" + t.localScale.x + " :";
        Component[] all = t.GetComponents<Component>();
        for (int i = 0; i < all.Length; i++) if (all[i] != null && !(all[i] is Transform)) line += " " + all[i].GetType().Name;
        Note(line);
        for (int i = 0; i < t.childCount && i < 12; i++) Tree(t.GetChild(i), depth + 1);
    }

    static GameObject Copy(GameObject from)
    {
        GameObject made = UnityEngine.Object.Instantiate(from) as GameObject;
        Transform t = made.transform, f = from.transform;
        t.parent = f.parent;
        t.localPosition = f.localPosition;
        t.localRotation = f.localRotation;
        t.localScale = f.localScale;
        return made;
    }

    // Ou poser l'ile : a la distance et dans la direction d'un des eclairs de la carte, la ou c'est le plus degage.
    static Vector3 Place(IslandSelectManager m, IslandSelectIslandButton from, Transform room, string wanted)
    {
        string[] xy = wanted.Split(',');
        if (xy.Length == 2) return room.TransformVector(new Vector3(float.Parse(xy[0]), float.Parse(xy[1]), 0f));
        Vector3 start = room.InverseTransformPoint(from.transform.position), best = Vector3.zero, low = start, high = start;
        List<IslandSelectIslandButton> all = m.campaignButtons;
        float reach = 0f;
        int count = 0;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i] == null) continue;
            Vector3 p = room.InverseTransformPoint(all[i].transform.position);
            low = Vector3.Min(low, p);
            high = Vector3.Max(high, p);
            for (int k = 0; all[i].m_incomingArrows != null && k < all[i].m_incomingArrows.Count; k++)
            {
                IslandSelectMapArrowBehavior a = all[i].m_incomingArrows[k];
                if (a == null || a.sourceIsland == null) continue;
                reach += Vector3.Distance(p, room.InverseTransformPoint(a.sourceIsland.transform.position));
                count++;
            }
        }
        reach = count == 0 ? 1200f : reach / count;
        // le fond de la carte, s'il est la : l'ile reste dessus
        UIWidget[] wide = m.m_scrollBehavior.m_scrollView.GetComponentsInChildren<UIWidget>(true);
        UIWidget sky = null;
        for (int i = 0; i < wide.Length; i++) if (sky == null || wide[i].width * wide[i].height > sky.width * sky.height) sky = wide[i];
        if (sky != null)
        {
            Vector3[] c = sky.worldCorners;
            Vector3 a = room.InverseTransformPoint(c[0]), b = room.InverseTransformPoint(c[2]);
            Note("largest picture: " + sky.name + " " + (int)a.x + "," + (int)a.y + " to " + (int)b.x + "," + (int)b.y + " ; islands " + (int)low.x + "," + (int)low.y + " to " + (int)high.x + "," + (int)high.y + " ; reach " + (int)reach);
            Vector3 edge = new Vector3(reach * 0.4f, reach * 0.4f, 0f);
            low = Vector3.Min(low, a + edge);
            high = Vector3.Max(high, b - edge);
        }
        float score = -1e9f;
        for (int turn = 0; turn < 24; turn++)
        {
            Vector3 v = Quaternion.Euler(0f, 0f, turn * 15f) * Vector3.right * reach, p = start + v;
            float near = 1e9f;
            for (int i = 0; i < all.Count; i++) if (all[i] != null && all[i] != from)
                near = Mathf.Min(near, Vector2.Distance(p, room.InverseTransformPoint(all[i].transform.position)));
            near = Mathf.Min(near, reach * 1.1f);
            float outside = Mathf.Max(0f, Mathf.Max(low.x - p.x, p.x - high.x)) + Mathf.Max(0f, Mathf.Max(low.y - p.y, p.y - high.y));
            float s = near - 0.6f * outside + 0.15f * v.x;         // plutot vers la droite, la suite de l'histoire
            if (s > score) { score = s; best = v; }
        }
        return room.TransformVector(best);
    }

    // Meme place par rapport a ses deux iles que l'eclair copie : tourne et allonge ce qu'il faut.
    static void Bend(Transform t, Transform old, IslandSelectMapArrowBehavior model, IslandSelectIslandButton from, IslandSelectIslandButton to)
    {
        Vector3 a = model.sourceIsland.transform.position, before = model.destinationIsland.transform.position - a;
        Vector3 b = from.transform.position, now = to.transform.position - b;
        before.z = 0f;
        now.z = 0f;
        float grow = before.magnitude < 1e-6f ? 1f : now.magnitude / before.magnitude;
        Quaternion turn = Quaternion.Euler(0f, 0f, Mathf.Atan2(now.y, now.x) * Mathf.Rad2Deg - Mathf.Atan2(before.y, before.x) * Mathf.Rad2Deg);
        t.position = b + turn * (old.position - a) * grow;
        t.rotation = turn * old.rotation;
        t.localScale = old.localScale * grow;
    }

    // Ce que l'eclair allume et eteint : deja copie s'il est range dedans, a copier sinon.
    static List<GameObject> Mine(List<GameObject> old, List<GameObject> made, Transform inside, IslandSelectMapArrowBehavior model, IslandSelectIslandButton from, IslandSelectIslandButton to)
    {
        List<GameObject> all = new List<GameObject>();
        for (int i = 0; old != null && i < old.Count; i++)
        {
            if (old[i] == null) continue;
            if (made != null && i < made.Count && made[i] != null && made[i].transform.IsChildOf(inside)) { all.Add(made[i]); continue; }
            GameObject g = Copy(old[i]);
            Bend(g.transform, old[i].transform, model, from, to);
            g.transform.parent = inside;
            all.Add(g);
        }
        return all;
    }

    // Les effets de la carte s'eteignent quand une fenetre s'ouvre : ceux de l'eclair copie aussi.
    static void Hide(IslandSelectManager m, Transform old, Transform made)
    {
        if (m.m_vfx == null) return;
        int count = m.m_vfx.Count;
        for (int i = 0; i < count; i++)
        {
            if (m.m_vfx[i] == null || !m.m_vfx[i].transform.IsChildOf(old)) continue;
            Transform t = m.m_vfx[i].transform;
            string path = "";
            while (t != old) { path = path.Length == 0 ? t.name : t.name + "/" + path; t = t.parent; }
            Transform mine = path.Length == 0 ? made : made.Find(path);
            if (mine != null) m.m_vfx.Add(mine.gameObject);
        }
    }

    // Symbole de l'element par-dessus celui du jeu, qui ne connait que les siens.
    static UITexture Over(UISprite under, Texture2D symbol)
    {
        if (under == null) return null;
        GameObject g = new GameObject("Realm symbol");
        g.layer = under.gameObject.layer;
        g.transform.parent = under.transform;
        g.transform.localPosition = Vector3.zero;
        g.transform.localRotation = Quaternion.identity;
        g.transform.localScale = Vector3.one;
        UITexture t = g.AddComponent<UITexture>();
        t.mainTexture = symbol;
        t.depth = under.depth + 1;
        t.width = under.width;
        t.height = under.width;
        t.enabled = false;
        return t;
    }

    // Les nombres d'une ligne, a partir du rang donne.
    static float[] Numbers(string line, int start)
    {
        string[] part = line.Split(',');
        if (line.Length == 0 || part.Length <= start) return new float[0];
        float[] n = new float[part.Length - start];
        for (int i = 0; i < n.Length; i++) n[i] = float.Parse(part[start + i].Trim(), System.Globalization.CultureInfo.InvariantCulture);
        return n;
    }

    static void Effects(string text, int realm, UITexture island)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (!lines[i].StartsWith("effect=")) continue;
            string line = lines[i].Substring(7);
            float[] n = Numbers(line, 1);
            Texture2D picture = Image(folders[realm], line.Split(',')[0].Trim());
            if (n.Length != 17 || picture == null) { Note("effect not understood: " + line); continue; }
            for (int k = 0; k < (int)n[1]; k++)
            {
                GameObject g = new GameObject("Realm effect");
                g.layer = island.gameObject.layer;
                g.transform.parent = island.transform;
                g.transform.localPosition = Vector3.zero;
                g.transform.localRotation = Quaternion.identity;
                g.transform.localScale = Vector3.one;
                UITexture t = g.AddComponent<UITexture>();
                t.mainTexture = picture;
                t.depth = island.depth + (n[0] > 0.5f ? 1 : -1);
                t.width = (int)(n[9] * n[10]);
                t.height = (int)n[9];
                t.color = new Color(n[13] / 255f, n[14] / 255f, n[15] / 255f, 0f);
                puffs.Add(t);
                moves.Add(n);
                numbers.Add(k);
                owners.Add(realm);
            }
        }
    }

    // Hasard toujours pareil pour une image, un tour et un usage donnes : de -1 a 1.
    static float Chance(int number, float turn, float use)
    {
        return Mathf.Repeat(Mathf.Sin(number * 12.99f + turn * 78.23f + use * 37.72f) * 4375.85f, 1f) * 2f - 1f;
    }

    static void Move()
    {
        float now = Time.realtimeSinceStartup;
        for (int i = 0; i < puffs.Count; i++)
        {
            UITexture t = puffs[i];
            if (t == null) continue;
            bool open = buttons[owners[i]] != null && (int)buttons[owners[i]].m_state == 0;
            if (t.enabled != open) t.enabled = open;
            if (!open) continue;
            float[] n = moves[i];
            float at = now / n[2] + numbers[i] / n[1], turn = Mathf.Floor(at), f = at - turn;
            turn = Mathf.Repeat(turn, 50f);
            t.transform.localPosition = new Vector3(n[3] + n[5] * Chance(i, turn, 1f) + n[7] * f, n[4] + n[6] * Chance(i, turn, 2f) + n[8] * f, 0f);
            t.transform.localRotation = Quaternion.Euler(0f, 0f, n[16] * (Chance(i, turn, 3f) * 3f + f));
            float size = Mathf.Lerp(1f, n[11], f);
            t.transform.localScale = new Vector3(size, size, 1f);
            t.alpha = Mathf.Sin(f * Mathf.PI) * n[12];
        }
    }

    // Une fois par image : le symbole suit l'etat de l'ile (cadenas ou non) et la campagne ouverte.
    public static void Tick()
    {
        if (map == null || buttons == null) return;
        Move();
        for (int i = 0; i < buttons.Count; i++)
        {
            if (buttons[i] == null) continue;
            if (icons[i] != null) icons[i].enabled = (int)buttons[i].m_state == 0;
            if (titles[i] != null && map.m_missionPanel != null)
                titles[i].enabled = map.m_missionPanel.activeInHierarchy && map.m_gameInstance != null && map.m_gameInstance.GamePlayerData.LastPlayedCampaignID == islands[i].campaigns[0].Id;
        }
    }
}
