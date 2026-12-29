// Musique : le bouton MUSIC des reglages, et les musiques du joueur pour les stages en plus.
//   mods/music/<NOM>.ogg (ou .mp3)      music=<NOM> dans mods/stages/<fichier>.txt : la musique de ce stage
//                                       ambience=<NOM> : son de fond du stage (vent, lave...), joue doucement avec
// Le moteur de sons du jeu ne lit que ses propres fichiers : ceux du joueur passent par Unity. Si un fichier ne se lit pas,
// la musique du jeu prend sa place.
using System;
using System.IO;
using BattleMode;
using UnityEngine;

public static class LocalMusic
{
    static MissionDefinition mission;                   // la mission Free Play, sa musique et son fond
    static string track, back;
    static string now, around;                          // pour le combat en cours
    static AudioSource[] source;                        // 0 : musique, 1 : fond
    static WWW[] load;
    static AudioClip[] clip;
    static string[] file;
    static float[] level, since;
    static float volume;                                // celui que le jeu demande
    static bool own;                                    // sa musique a lui : ne pas la remplacer
    static UILabel label;

    static string Folder { get { return Path.Combine(Application.persistentDataPath, "mods/music"); } }

    static bool Off { get { return PlayerPrefs.GetInt("battlecast_music_off", 0) == 1; } }

    // Les musiques en plus, sauf les sons de fond (AMB_...).
    public static string[] Names()
    {
        string all = "";
        try
        {
            if (Directory.Exists(Folder))
            {
                string[] f = Directory.GetFiles(Folder, "*.ogg");
                Array.Sort(f, string.CompareOrdinal);
                for (int i = 0; i < f.Length; i++)
                {
                    string n = Path.GetFileNameWithoutExtension(f[i]).Replace(',', ' ');
                    if (!n.StartsWith("AMB_")) all += (all.Length > 0 ? "," : "") + n;
                }
            }
        }
        catch (Exception e) { Debug.LogException(e); }
        return all.Length == 0 ? new string[0] : all.Split(',');
    }

    static bool Exists(string name) { return !string.IsNullOrEmpty(name) && (File.Exists(Path.Combine(Folder, name + ".ogg")) || File.Exists(Path.Combine(Folder, name + ".mp3"))); }

    // Free Play. null : la musique du jeu, aucun fond.
    public static void Choose(MissionDefinition m, string music, string ambience)
    {
        mission = m;
        track = Exists(music) ? music : null;
        back = Exists(ambience) ? ambience : null;
    }

    // Une mission vient d'etre chargee, celle-ci ou une autre.
    public static void Ready(MissionDefinition m)
    {
        bool mine = mission != null && m == mission;
        now = mine ? track : null;
        around = mine ? back : null;
    }

    // Debut d'AudioManager.Play. Vrai : le moteur de sons du jeu n'a rien a faire.
    public static bool Play(AudioManager m, string name, float loud, bool music)
    {
        if (!music || own) return false;
        if (string.IsNullOrEmpty(name)) return source != null;          // retour dans l'application : rien a rejouer
        try
        {
            volume = loud;
            bool battle = name == "Mission_Music";
            End(0);
            End(1);
            if (battle && around != null) Begin(1, around, 0.35f);
            if (Off) { m.m_previousMusicName = name; return true; }
            if (!battle || now == null) return false;
            m.StopAllMusic();
            Begin(0, now, loud);
            return true;
        }
        catch (Exception e) { Debug.LogException(e); return false; }
    }

    static void Begin(int i, string name, float loud)
    {
        if (source == null)
        {
            source = new AudioSource[2]; load = new WWW[2]; clip = new AudioClip[2]; file = new string[2]; level = new float[2]; since = new float[2];
        }
        End(i);
        level[i] = loud;
        string f = Path.Combine(Folder, name + ".ogg");
        Open(i, File.Exists(f) ? f : Path.Combine(Folder, name + ".mp3"));
    }

    static void Open(int i, string f)
    {
        file[i] = f;
        since[i] = Time.realtimeSinceStartup;
        load[i] = new WWW("file://" + f.Replace(" ", "%20"));
    }

    static void End(int i)
    {
        if (source == null) return;
        if (load[i] != null) { load[i].Dispose(); load[i] = null; }
        if (source[i] != null) { source[i].Stop(); source[i].clip = null; }
        if (clip[i] != null) { UnityEngine.Object.Destroy(clip[i]); clip[i] = null; }
        file[i] = null;
    }

    // Une fois par image.
    public static void Tick()
    {
        if (source == null || file[0] == null && file[1] == null) return;
        try
        {
            if (GameStateTracker.Instance == null || GameStateTracker.Instance.state != GameStateTracker.GameState.BattleMode) { End(0); End(1); return; }
            for (int i = 0; i < 2; i++)
            {
                if (load[i] == null) continue;
                if (!load[i].isDone) { if (Time.realtimeSinceStartup - since[i] > 15f) Failed(i, "too long"); continue; }
                if (!string.IsNullOrEmpty(load[i].error)) { Failed(i, load[i].error); continue; }
                if (clip[i] == null) clip[i] = load[i].GetAudioClip(false, false, file[i].EndsWith(".mp3") ? AudioType.MPEG : AudioType.OGGVORBIS);
                if (clip[i] == null || clip[i].loadState == AudioDataLoadState.Failed) { Failed(i, "not readable"); continue; }
                if (clip[i].loadState != AudioDataLoadState.Loaded) { if (Time.realtimeSinceStartup - since[i] > 15f) Failed(i, "too long"); continue; }
                if (clip[i].length < 0.5f) { Failed(i, "empty"); continue; }
                GameObject player = LocalMods.Player().gameObject;
                if (source[i] == null)
                {
                    source[i] = player.AddComponent<AudioSource>();
                    source[i].spatialBlend = 0f;
                    source[i].playOnAwake = false;
                }
                source[i].clip = clip[i];
                source[i].loop = true;
                source[i].volume = level[i] * AudioManager.Instance.m_globalVolumePercentate[(AudioTypes)i];
                source[i].Play();
                load[i].Dispose();
                load[i] = null;
                Debug.Log("MUSIC: " + Path.GetFileName(file[i]) + ", " + (int)clip[i].length + " s, ready in " + (int)((Time.realtimeSinceStartup - since[i]) * 1000f) + " ms");
            }
        }
        catch (Exception e) { Debug.LogException(e); if (file[0] != null) Failed(0, e.Message); End(1); }
    }

    // .ogg refuse par l'appareil : le .mp3 du meme nom, s'il existe. Sinon, la musique du jeu.
    static void Failed(int i, string why)
    {
        string old = file[i], other = Path.ChangeExtension(old, ".mp3");
        Debug.LogError("MUSIC: " + Path.GetFileName(old) + ": " + why);
        End(i);
        if (old != other && File.Exists(other)) { Open(i, other); return; }
        if (i == 0) Game("Mission_Music");
    }

    static void Game(string name)
    {
        AudioManager m = AudioManager.Instance;
        m.m_previousMusicName = "";
        own = true;
        try { m.Play(name, volume <= 0f ? 1f : volume, true); }
        finally { own = false; }
    }

    // --- Bouton des reglages --------------------------------------------------------------------

    static string Text { get { return Off ? "MUSIC: OFF" : "MUSIC: ON"; } }

    static void Switch()
    {
        try
        {
            AudioManager m = AudioManager.Instance;
            m.Play("MenuSelect", false);
            PlayerPrefs.SetInt("battlecast_music_off", Off ? 0 : 1);
            PlayerPrefs.Save();
            string name = m.m_previousMusicName;
            if (Off) { m.StopAllMusic(); m.m_previousMusicName = name; }
            else if (!string.IsNullOrEmpty(name)) Game(name);
        }
        catch (Exception e) { Debug.LogException(e); }
        if (label != null) label.text = Text;
    }

    // Debut de SettingsPanel.Start : un bouton de plus sous les autres, copie de celui des images par seconde. Le cadre s'allonge.
    public static void Button(SettingsPanel panel)
    {
        try
        {
            label = Add(panel, "LocalMusicButton", Text, new EventDelegate.Callback(Switch));
            // L'ecran des mods (phone/java, ModsActivity) n'existe que dans la version avec le serveur dans le jeu, qui cree ce dossier.
            if (Directory.Exists(Path.Combine(Application.persistentDataPath, "mods_store"))) Add(panel, "LocalModsButton", "MODS", new EventDelegate.Callback(OpenMods));
        }
        catch (Exception e) { Debug.LogException(e); }          // au pire, pas de bouton
    }

    // Adresse que seul notre ecran sait ouvrir (phone/make_manifest.py) : jamais un navigateur.
    static void OpenMods()
    {
        AudioManager.Instance.Play("MenuSelect", false);
        Application.OpenURL("battlecast://mods");
    }

    static UILabel Add(SettingsPanel panel, string name, string words, EventDelegate.Callback action)
    {
        UIButton model = panel.m_websiteButton;
        Transform a = model.transform, room = a.parent;
        float top = -1e9f, low = 1e9f;
        int count = 0;
        for (int i = 0; i < room.childCount; i++)
        {
            Transform t = room.GetChild(i);
            if (!t.gameObject.activeSelf || t.GetComponent<UIButton>() == null) continue;
            top = Mathf.Max(top, t.localPosition.y);
            low = Mathf.Min(low, t.localPosition.y);
            count++;
        }
        if (count < 2) return null;
        float step = (top - low) / (count - 1);

        GameObject made = UnityEngine.Object.Instantiate(model.gameObject) as GameObject;
        made.name = name;
        Transform c = made.transform;
        c.parent = room;
        c.localRotation = a.localRotation;
        c.localScale = a.localScale;

        UIWidget frame = room.GetComponent<UIWidget>();
        float up = 0f;
        if (frame != null && frame.pivot == UIWidget.Pivot.Center)
        {
            frame.SetAnchor((Transform)null);
            frame.height = frame.height + (int)step;
            up = step * 0.5f;
        }
        for (int i = 0; i < room.childCount; i++)
        {
            Transform t = room.GetChild(i);
            UIRect r = t.GetComponent<UIRect>();
            if (r != null) r.SetAnchor((Transform)null);
            if (t != c) t.localPosition = new Vector3(t.localPosition.x, t.localPosition.y + up, t.localPosition.z);
        }
        c.localPosition = new Vector3(a.localPosition.x, low + up - step, a.localPosition.z);

        // Texte. Un script du jeu pourrait y remettre celui d'origine : il est coupe sur la copie.
        UILabel shown = null;
        UILabel[] labels = made.GetComponentsInChildren<UILabel>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            MonoBehaviour[] all = labels[i].GetComponents<MonoBehaviour>();
            for (int j = 0; j < all.Length; j++) if (!(all[j] is UILabel || all[j] is UIButton)) all[j].enabled = false;     // ici, le texte et le bouton sont le meme objet
            labels[i].text = words;
            shown = labels[i];
        }
        UIEventTrigger other = made.GetComponent<UIEventTrigger>();
        if (other != null) UnityEngine.Object.Destroy(other);
        UIButton button = made.GetComponent<UIButton>();
        button.onClick.Clear();
        EventDelegate.Add(button.onClick, action);
        button.enabled = true;
        button.isEnabled = true;
        return shown;
    }
}
