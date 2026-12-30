// Sons et effets mis par le joueur, appeles depuis les attaques des cartes en plus (fichiers .json) :
//   PlaySFX   "Name": "mods/cynder/cri"                 -> mods/sounds/cynder/cri.wav (16 bits)
//   SpawnVFX  "VfxName": "mods/flashwing/cynder_ghost"  -> prefab cynder_ghost dans le fichier du personnage flashwing
//   buff      "BuffUIObject": "mods/fiest_rh/fiest_gear" -> objet montre au milieu de l'ecran quand le Gear est joue
//             (noms en "arrow_", "beam_", "timed_" : voir Arrow ; animation : AnimationClip <nom>_anim dans le meme fichier)
using System;
using System.Collections.Generic;
using System.IO;
using BattleMode;
using UnityEngine;

public static class LocalMods
{
    public static List<string> Cards;                                  // cartes seules ajoutees : leurs numeros, pour les triches

    static Dictionary<string, AudioClip> clips;
    static List<string> voices;                                         // dossiers des voix ; numero de la premiere : 10000
    static List<float> lenders;                                         // numero du personnage qui prete ses bruits
    static string voice;                                                // voix du dernier personnage annonce au moteur de sons
    // Tout ce qui a deja servi reste en memoire : chercher un fichier ou un effet pendant une attaque fige l'image.
    static Dictionary<string, int> spoken;                              // nombre de fichiers pour chaque evenement de chaque voix
    static Dictionary<string, GameObject> effects;
    static Dictionary<string, string[]> needs;                          // personnage -> sa voix, puis les fichiers de ses attaques
    static AudioSource player;
    static int level = -1;

    public static void Need(string id, string voiceFolder, string files)
    {
        if (needs == null) needs = new Dictionary<string, string[]>();
        needs[id] = (voiceFolder + "," + files).Split(',');
    }

    // Debut de CharacterBase.OnCharacterPrefabLoaded : le modele d'un personnage vient d'etre charge, avant le combat.
    // Ses effets et ses sons sont charges ici plutot qu'a la premiere attaque.
    public static void Warm(CharacterBase c)
    {
        try
        {
            string[] need;
            CharacterDefinition d = c == null ? null : c.m_characterDefinition;
            if (d == null || needs == null || d.Id == null || !needs.TryGetValue(d.Id, out need)) return;
            float start = Time.realtimeSinceStartup;
            // le fichier reste ouvert le temps de tout prendre, sinon le jeu le rouvre pour chaque effet
            AssetBundleManager bundles = Global.GameApplication.GAAssetBundleManager;
            string full;
            AssetBundle[] open = bundles.m_bundleNamesWithVariant.TryGetValue(AssetBundlePaths.GetBundleName(d), out full) ? bundles.LoadAssetBundleWithDependencies(full) : null;
            string root = Path.Combine(Application.persistentDataPath, "mods/");
            int n = 0;
            for (int i = 1; i < need.Length; i++)
            {
                string file = root + "cards/" + need[i].Trim();
                if (need[i].Trim().Length == 0 || !File.Exists(file)) continue;
                string[] part = File.ReadAllText(file).Split('"');
                for (int k = 0; k < part.Length; k++)
                {
                    if (!part[k].StartsWith("mods/")) continue;
                    if (k > 1 && (part[k - 2] == "VfxName" || part[k - 2] == "BuffUIObject")) Prefab(part[k].Substring(5)); else Clip(part[k]);
                    n++;
                }
            }
            if (need[0].Length > 0 && Directory.Exists(root + "sounds/" + need[0]))
                foreach (string file in Directory.GetFiles(root + "sounds/" + need[0], "*.wav"))
                { Clip("mods/" + need[0] + "/" + Path.GetFileNameWithoutExtension(file)); n++; }
            if (open != null) bundles.UnloadAssetBundles(open, false);
            Debug.Log("MODS: " + d.Id + ", " + n + " effects and sounds ready in " + (int)((Time.realtimeSinceStartup - start) * 1000f) + " ms");
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // Un seul lecteur, garde d'un combat a l'autre. Les sons du jeu ne passent pas par Unity : sa camera n'a pas forcement d'oreille.
    public static AudioSource Player()
    {
        if (player == null)
        {
            GameObject o = new GameObject("Mod sounds");
            UnityEngine.Object.DontDestroyOnLoad(o);
            player = o.AddComponent<AudioSource>();
            player.spatialBlend = 0f;
            level = -1;
        }
        if (level != Application.loadedLevel)
        {
            level = Application.loadedLevel;
            AudioListener mine = player.GetComponent<AudioListener>();
            bool other = false;
            foreach (AudioListener a in UnityEngine.Object.FindObjectsOfType<AudioListener>()) if (a != mine) other = true;
            if (mine == null && !other) player.gameObject.AddComponent<AudioListener>();
            else if (mine != null) mine.enabled = !other;
        }
        return player;
    }

    static AudioClip Clip(string name)
    {
        if (clips == null) clips = new Dictionary<string, AudioClip>();
        AudioClip clip;
        if (clips.TryGetValue(name, out clip) && clip != null) return clip;
        string file = Path.Combine(Application.persistentDataPath, "mods/sounds/" + name.Substring(5) + ".wav");
        if (!File.Exists(file)) return null;
        clip = Wav(name, File.ReadAllBytes(file));
        clips[name] = clip;
        return clip;
    }

    // Debut d'AssetBundleManager.UnloadBundlesForScene. En quittant une scene, le jeu detruit les fichiers communs, avec les
    // shaders dont se servent les effets gardes ici (ils deviendraient roses au match suivant) : ils seront relus.
    public static void Forget(bool destroy)
    {
        if (destroy) effects = null;
    }

    // Effet du fichier d'un personnage : "flashwing/cynder_ghost"
    static GameObject Prefab(string name)
    {
        if (effects == null) effects = new Dictionary<string, GameObject>();
        GameObject effect;
        if (effects.TryGetValue(name, out effect) && effect != null) return effect;
        int cut = name.IndexOf('/');
        string file = LocalBundles.Open("battlemode/characters/" + name.Substring(0, cut).ToLowerInvariant()), short_ = name.Substring(cut + 1);
        effect = Global.GameApplication.GAAssetBundleManager.LoadAsset<GameObject>(file, short_);
        if (effect == null) return null;
        effects[name] = effect;
        if (effect.GetComponent<Animation>() != null) return effect;
        // animation de l'effet, si le fichier en a une : <nom>_anim
        AnimationClip clip = Global.GameApplication.GAAssetBundleManager.LoadAsset<AnimationClip>(file, short_ + "_anim");
        if (clip == null) return effect;
        Animation play = effect.AddComponent<Animation>();
        play.AddClip(clip, clip.name);
        play.clip = clip;
        play.playAutomatically = true;
        return effect;
    }

    // Debut de ClientBuffInstance.get_UIPrefab : objet d'un Gear, que le jeu montre au milieu de l'ecran puis pose pres du
    // personnage. "BuffUIObject": "mods/fiest_rh/fiest_gear" ; null pour ceux du jeu.
    public static GameObject Gear(string name)
    {
        if (name == null || !name.StartsWith("mods/")) return null;
        try { return Prefab(name.Substring(5)); }
        catch (Exception e) { Debug.LogException(e); return null; }
    }

    public static float AddVoice(string folder, float lender)
    {
        if (voices == null) { voices = new List<string>(); lenders = new List<float>(); }
        voices.Add(folder);
        lenders.Add(lender);
        return 9999f + voices.Count;
    }

    // Debut d'AudioManager.SetWwiseVariable : le jeu annonce quel personnage va faire du bruit.
    public static float Speaker(string variable, float value)
    {
        if (variable != "WwisePlayerCharacter") return value;
        voice = null;
        int i = (int)value - 10000;
        if (voices == null || i < 0 || i >= voices.Count) return value;
        voice = voices[i];
        return lenders[i];
    }

    // Son du personnage pour cet evenement, en plus de celui du jeu. Plusieurs fichiers (SwapIn, SwapIn_2, SwapIn_3) : un au hasard.
    static void Speak(AudioManager m, string name, float volume)
    {
        string file = "mods/" + voice + "/" + (name.StartsWith("Play_") ? name.Substring(5) : name);
        if (spoken == null) spoken = new Dictionary<string, int>();
        int n;
        if (!spoken.TryGetValue(file, out n))
        {
            string start = Path.Combine(Application.persistentDataPath, "mods/sounds/" + file.Substring(5));
            if (File.Exists(start + ".wav")) { n = 1; while (File.Exists(start + "_" + (n + 1) + ".wav")) n++; }
            spoken[file] = n;
        }
        if (n == 0) return;
        int k = UnityEngine.Random.Range(1, n + 1);
        Sound(m, k == 1 ? file : file + "_" + k, volume);
    }

    const string Cries = "|Attack_VO|Character_Hit|SwapIn|SwapOut|OnKnockedOut|OnKnockOut|OnDefeat|OnVictory|OnRankUp|"
        + "TouchReaction|TouchReact|Intro_Taunt|OnCharacterSelect|OnCharacterLevel|OnCharacterGuilded|";

    // Debut d'AudioManager.Play. Vrai : le son est a nous, le moteur de sons du jeu n'a rien a faire.
    public static bool Sound(AudioManager m, string name, float volume)
    {
        if (name == null) return false;
        if (!name.StartsWith("mods/"))
        {
            if (voice == null) return false;
            Speak(m, name, volume);
            // cris et repliques : le moteur du jeu les dirait avec la voix du personnage qui prete ses bruits. Silence si on n'a pas la vraie.
            return Cries.IndexOf("|" + (name.StartsWith("Play_") ? name.Substring(5) : name) + "|", StringComparison.Ordinal) >= 0;
        }
        try
        {
            AudioClip clip = Clip(name);
            if (clip == null) return true;
            Player().PlayOneShot(clip, volume * m.m_globalVolumePercentate[AudioTypes.SFX]);
        }
        catch (Exception e) { Debug.LogException(e); }
        return true;
    }

    static AudioClip Wav(string name, byte[] b)
    {
        int channels = 1, rate = 44100, at = 12;
        while (at + 8 <= b.Length)
        {
            string id = "" + (char)b[at] + (char)b[at + 1] + (char)b[at + 2] + (char)b[at + 3];
            int size = BitConverter.ToInt32(b, at + 4);
            at += 8;
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(b, at + 2);
                rate = BitConverter.ToInt32(b, at + 4);
                if (BitConverter.ToInt16(b, at + 14) != 16) throw new Exception(name + ": 16-bit WAV only");
            }
            if (id == "data")
            {
                // par petits morceaux : un grand tableau par son ferait gonfler la memoire du jeu
                int total = Math.Min(size, b.Length - at) / 2 / channels * channels, step = 32768 / channels * channels;
                AudioClip clip = AudioClip.Create(name, total / channels, channels, rate, false);
                float[] f = new float[step];
                for (int done = 0; done < total; done += step)
                {
                    if (total - done < step) f = new float[total - done];
                    for (int i = 0, k = at + 2 * done; i < f.Length; i++, k += 2) f[i] = (short)(b[k] | b[k + 1] << 8) / 32768f;
                    clip.SetData(f, done / channels);
                }
                return clip;
            }
            at += size + (size & 1);
        }
        throw new Exception(name + ": not a WAV file");
    }

    // Avant qu'un effet ne soit cherche dans le fichier commun des effets.
    public static void Effect(SpawnVFXAction action)
    {
        SpawnVFXAction.SpawnVFXActionArgs a = action.m_args;
        string path = a.VFXPrefabPath;
        int i = path == null ? -1 : path.IndexOf("/mods/");
        if (i < 0) return;
        try
        {
            a.VFXPrefab = Prefab(path.Substring(i + 6).Replace(".prefab", ""));
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // Debut de VFXController.Update, pour les effets du joueur. D'apres le debut du nom du prefab :
    //   arrow_ : projectile qui garde sa pointe (axe Z) vers la cible (le jeu deplace un projectile sans le tourner)
    //   beam_  : rayon tendu du lanceur a la cible (longueur : axe Z, de 0 a 1), avec la trajectoire "Spot"
    //   timed_ : reste en place le temps demande, avec la trajectoire "Spot"
    // Les trois disparaissent a la fin de leur duree.
    public static void Arrow(VFXController c)
    {
        if (c == null) return;
        string name = c.gameObject.name;
        bool arrow = name.StartsWith("arrow_"), beam = name.StartsWith("beam_");
        if (!arrow && !beam && !name.StartsWith("timed_")) return;
        if (c.m_elapsed_time >= c.m_duration) { UnityEngine.Object.Destroy(c.gameObject); return; }
        if (beam)
        {
            Vector3 line = c.m_target_pos - c.m_start_pos;
            if (line.sqrMagnitude < 0.0001f) return;
            c.transform.position = c.m_start_pos;
            c.transform.rotation = Quaternion.LookRotation(line);
            Vector3 size = c.transform.localScale;
            size.z = line.magnitude;
            c.transform.localScale = size;
        }
        if (!arrow || c.m_destination_xform == null) return;
        Vector3 way = c.m_destination_xform.position + c.m_end_offset - c.transform.position;
        if (way.sqrMagnitude > 0.0001f) c.transform.rotation = Quaternion.LookRotation(way);
    }
}
