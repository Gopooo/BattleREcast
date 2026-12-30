// Stages du joueur, pour FREE PLAY : mods/stages/<fichier>.txt
//   name=FOREST              nom dans le choix STAGE
//   base=LIFE                stage du jeu charge en meme temps : ses lumieres eclairent les personnages, son decor est cache
//   data=forest01            mods/stages/forest01/ : stage.bin (les formes) et ses images .png
//   music=MIRAGE_1           facultatif : sa musique, mods/music/MIRAGE_1.ogg      ambience=AMB_FIRE : son de fond
//   move=0,0,0  turn=0  scale=1      facultatif : place du decor
// mods/stages/<data>/effects.bin : effets animes (StageEffects.cs)      mods/stages/<fichier>.jpg : image dans le choix des stages
// Le combat, les cameras et les regles sont ceux du jeu. Au moindre probleme, le stage du jeu reste visible.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

public static class LocalStages
{
    static string[] files, names;
    static MissionDefinition mission;                                  // la mission Free Play et le stage choisi pour elle
    static string file, photo;
    static float when;

    static string Folder { get { return Path.Combine(Application.persistentDataPath, "mods/stages"); } }

    // Les noms des stages en plus, relus quand le menu s'ouvre.
    public static string[] Names(bool again)
    {
        if (names != null && !again) return names;
        List<string> f = new List<string>(), n = new List<string>();
        try
        {
            if (Directory.Exists(Folder))
            {
                string[] all = Directory.GetFiles(Folder, "*.txt");
                Array.Sort(all, string.CompareOrdinal);
                for (int i = 0; i < all.Length; i++)
                {
                    string name = Value(File.ReadAllText(all[i]), "name").Replace(',', ' ').ToUpper();
                    if (name.Length == 0) continue;
                    f.Add(all[i]);
                    n.Add(name);
                }
            }
        }
        catch (Exception e) { Debug.LogException(e); }
        files = f.ToArray();
        names = n.ToArray();
        Array.Sort(names, files, StringComparer.Ordinal);
        return names;
    }

    // Le stage du jeu qui va avec, comme il est ecrit dans la liste (LIFE...).
    public static string Base(int which) { return Value(File.ReadAllText(files[which]), "base").ToUpper(); }

    public static string Music(int which) { return Value(File.ReadAllText(files[which]), "music"); }
    public static string Ambience(int which) { return Value(File.ReadAllText(files[which]), "ambience"); }

    // Image d'un stage. which : numero du stage en plus, ou -1 - (numero du stage du jeu). null si elle n'existe pas.
    public static Texture2D Picture(int which)
    {
        string f = which >= 0 ? Path.ChangeExtension(files[which], ".jpg") : Path.Combine(Folder, "game_" + (-1 - which) + ".png");
        if (which < 0 && File.Exists(Large(f))) f = Large(f);
        if (!File.Exists(f)) return null;
        Texture2D t = new Texture2D(2, 2, TextureFormat.RGB24, false);
        if (!t.LoadImage(File.ReadAllBytes(f))) { UnityEngine.Object.Destroy(t); return null; }
        t.wrapMode = TextureWrapMode.Clamp;
        return t;
    }

    // Les photos des versions d'avant etaient deux fois plus petites.
    static string Large(string f) { return f.Replace("game_", "game_hd_"); }

    // Les stages du jeu n'ont pas d'image : une photo est prise la premiere fois qu'on y joue, une seconde apres le debut du combat.
    public static void Photo()
    {
        if (photo == null) return;
        if (when == 0f) when = Time.time;
        if (Time.time - when < 1f) return;
        string to = photo;
        photo = null;
        Camera eye = Camera.main;
        if (eye == null) return;
        RenderTexture before = RenderTexture.active, old = eye.targetTexture, room = RenderTexture.GetTemporary(960, 540, 24);
        List<Renderer> hidden = new List<Renderer>();                   // les personnages et leurs ombres, le temps de la photo
        List<Projector> shadows = new List<Projector>();
        try
        {
            BattleMode.CharacterBase[] all = UnityEngine.Object.FindObjectsOfType<BattleMode.CharacterBase>();
            for (int i = 0; i < all.Length; i++)
            {
                Renderer[] parts = all[i].GetComponentsInChildren<Renderer>();
                for (int j = 0; j < parts.Length; j++) if (parts[j].enabled) { parts[j].enabled = false; hidden.Add(parts[j]); }
            }
            Projector[] dark = UnityEngine.Object.FindObjectsOfType<Projector>();
            for (int i = 0; i < dark.Length; i++) if (dark[i].enabled && dark[i].name.StartsWith("Blob Shadow")) { dark[i].enabled = false; shadows.Add(dark[i]); }
            eye.targetTexture = room;
            eye.Render();
            RenderTexture.active = room;
            Texture2D t = new Texture2D(960, 540, TextureFormat.RGB24, false);
            t.ReadPixels(new Rect(0f, 0f, 960f, 540f), 0, 0);
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(to, t.EncodeToPNG());
            UnityEngine.Object.Destroy(t);
        }
        catch (Exception e) { Debug.LogException(e); }
        for (int i = 0; i < hidden.Count; i++) hidden[i].enabled = true;
        for (int i = 0; i < shadows.Count; i++) shadows[i].enabled = true;
        eye.targetTexture = old;
        RenderTexture.active = before;
        RenderTexture.ReleaseTemporary(room);
    }

    // which : numero du stage en plus, -1 pour un stage du jeu
    public static void Choose(MissionDefinition m, int which)
    {
        mission = m;
        file = which < 0 ? null : files[which];
    }

    static string Value(string text, string name)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith(name + "=")) return lines[i].Substring(name.Length + 1).Trim();
        return "";
    }

    static float Number(string text, float normal)
    {
        float v;
        return float.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : normal;
    }

    // Debut de MissionLoader.OnLevelFinishedLoading : le decor du jeu vient d'etre charge, l'ecran de chargement est encore la.
    public static void Ready(MissionLoader loader)
    {
        MissionDefinition now = loader.m_missionDefinition;
        LocalEffects.Stop();
        string file = LocalStages.mission != null && now == LocalStages.mission ? LocalStages.file : LocalRealms.Stage(now);
        bool mine = file != null;
        if (mine && now != LocalStages.mission)                         // mission d'un royaume en plus : la musique du stage vient avec
        {
            string t = File.ReadAllText(file);
            LocalMusic.Choose(now, Value(t, "music"), Value(t, "ambience"));
        }
        LocalMusic.Ready(now);
        photo = null;
        when = 0f;
        if (!mine)
        {
            if (loader.m_missionDefinition != null) photo = Path.Combine(Folder, "game_" + (int)loader.m_missionDefinition.stagePrefab + ".png");
            if (photo != null) photo = Large(photo);
            if (photo != null && File.Exists(photo)) photo = null;
            return;
        }
        GameObject made = null;
        try
        {
            float start = Time.realtimeSinceStartup;
            GameObject game = GameObject.Find("/" + now.stagePrefab.ToString());
            if (game == null) { Debug.LogError("STAGE: scenery of " + now.stagePrefab + " not found"); return; }
            string text = File.ReadAllText(file);
            made = new GameObject("Mod stage");
            made.SetActive(false);
            Build(made, Path.Combine(Folder, Value(text, "data")), game);
            string[] move = Value(text, "move").Split(',');
            if (move.Length == 3) made.transform.position = new Vector3(Number(move[0], 0f), Number(move[1], 0f), Number(move[2], 0f));
            made.transform.rotation = Quaternion.Euler(0f, Number(Value(text, "turn"), 0f), 0f);
            made.transform.localScale = Vector3.one * Number(Value(text, "scale"), 1f);
            Renderer[] old = game.GetComponentsInChildren<Renderer>(true);
            made.transform.parent = game.transform;                    // enleve avec lui a la fin du combat
            for (int i = 0; i < old.Length; i++) old[i].enabled = false;
            made.SetActive(true);
            try { LocalEffects.Load(made, Path.Combine(Folder, Value(text, "data")), Particle("Particles/Additive(BHS)", "particles_additive(bhs)"), Particle("Particles/Alpha Blended(BHS)", "particle alpha blend(bhs)")); }
            catch (Exception e) { LocalEffects.Stop(); Debug.LogException(e); }          // sans ses effets, le stage reste bon
            Debug.Log("STAGE: " + Path.GetFileName(file) + " ready in " + (int)((Time.realtimeSinceStartup - start) * 1000f) + " ms");
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            if (made != null) UnityEngine.Object.Destroy(made);
        }
    }

    // stage.bin : nombre de formes, puis pour chacune : genre, image, teinte, sommets, coordonnees d'image, triangles.
    //   0 : image telle quelle        1 : image decoupee, teintee        2 : ombres et lumieres, multipliees sur ce qui est dessous
    static void Build(GameObject made, string folder, GameObject game)
    {
        Dictionary<string, Texture2D> images = new Dictionary<string, Texture2D>();
        Shader plain = Get("Unlit/Texture", "fx_pyroclastic_target", game), cut = Get("Legacy Shaders/Transparent/Cutout/VertexLit", "agelessbonsai", game),
            light = Get("Particles/Multiply (Double)", "vfx_impending_doom", game);
        if (plain == null) plain = Get("Mobile/Unlit (Supports Lightmap)", "vfx_go_fish_casting", game);
        if (plain == null) throw new Exception("STAGE: no shader");
        using (BinaryReader r = new BinaryReader(new MemoryStream(File.ReadAllBytes(Path.Combine(folder, "stage.bin")))))
        {
            int parts = r.ReadInt32();
            for (int p = 0; p < parts; p++)
            {
                int kind = r.ReadInt32();
                string name = r.ReadString();
                Color tint = new Color(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), 1f);
                int n = r.ReadInt32();
                Vector3[] v = new Vector3[n];
                Vector2[] uv = new Vector2[n];
                for (int i = 0; i < n; i++) v[i] = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                for (int i = 0; i < n; i++) uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
                int[] t = new int[r.ReadInt32()];
                for (int i = 0; i < t.Length; i++) t[i] = r.ReadInt32();
                Shader shader = kind == 0 ? plain : kind == 1 ? cut : light;
                if (shader == null) { Debug.LogError("STAGE: no shader for part " + p); continue; }

                Texture2D image;
                if (!images.TryGetValue(name, out image))
                {
                    image = new Texture2D(2, 2, TextureFormat.ARGB32, true);
                    image.LoadImage(File.ReadAllBytes(Path.Combine(folder, name + ".png")));
                    image.wrapMode = kind == 2 ? TextureWrapMode.Clamp : TextureWrapMode.Repeat;
                    image.anisoLevel = 4;
                    images[name] = image;
                }
                Mesh mesh = new Mesh();
                mesh.vertices = v;
                mesh.uv = uv;
                mesh.triangles = t;
                if (kind == 1) mesh.RecalculateNormals();
                if (kind == 2)
                {
                    Color32[] half = new Color32[n];
                    for (int i = 0; i < n; i++) half[i] = new Color32(128, 128, 128, 255);
                    mesh.colors32 = half;
                }
                mesh.RecalculateBounds();
                Material m = new Material(shader);
                m.mainTexture = image;
                if (kind == 1)
                {
                    m.SetColor("_Color", Color.black);
                    m.SetColor("_SpecColor", Color.black);
                    m.SetColor("_Emission", tint);
                    m.SetFloat("_Cutoff", 0.5f);
                }
                if (kind == 2) m.renderQueue = 2460;                    // juste apres les decors et les personnages, avant les effets
                GameObject o = new GameObject("part " + p);
                o.transform.parent = made.transform;
                o.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer shown = o.AddComponent<MeshRenderer>();
                shown.sharedMaterial = m;
                shown.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                shown.receiveShadows = false;
            }
        }
    }

    // Les deux shaders d'effets sont dans le fichier commun, toujours charge.
    static Shader Particle(string name, string asset)
    {
        Shader s = Shader.Find(name);
        if (s == null) s = Global.GameApplication.GAAssetBundleManager.LoadAsset<Shader>("shared_assets.sab", asset);
        if (s == null) throw new Exception("STAGE: shader " + name + " not found");
        return s;
    }

    // Un shader du jeu : deja la, dans le decor, ou pris a l'un de ses effets.
    static Shader Get(string name, string effect, GameObject game)
    {
        Shader s = Shader.Find(name);
        if (s != null) return s;
        s = In(game, name);
        if (s != null) return s;
        s = In(Global.GameApplication.GAAssetBundleManager.LoadAsset<GameObject>("battlemode/vfx.sab", effect), name);
        if (s == null) Debug.LogError("STAGE: shader " + name + " not found");
        return s;
    }

    static Shader In(GameObject o, string name)
    {
        if (o == null) return null;
        Renderer[] all = o.GetComponentsInChildren<Renderer>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Material[] m = all[i].sharedMaterials;
            for (int j = 0; j < m.Length; j++)
                if (m[j] != null && m[j].shader != null && (m[j].shader.name == name || "Legacy Shaders/" + m[j].shader.name == name)) return m[j].shader;
        }
        return null;
    }
}
