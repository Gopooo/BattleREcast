// Sons et effets mis par le joueur, appeles depuis les attaques des cartes en plus (fichiers .json) :
//   PlaySFX   "Name": "mods/cynder/cri"                 -> mods/sounds/cynder/cri.wav (16 bits)
//   SpawnVFX  "VfxName": "mods/flashwing/cynder_ghost"  -> prefab cynder_ghost dans le fichier du personnage flashwing
//             (noms en "arrow_", "beam_", "timed_" : voir Arrow ; animation : AnimationClip <nom>_anim dans le meme fichier)
using System;
using System.Collections.Generic;
using System.IO;
using BattleMode;
using UnityEngine;

public static class LocalMods
{
    static Dictionary<string, AudioClip> clips;
    static List<string> voices;                                         // dossiers des voix ; numero de la premiere : 10000
    static List<float> lenders;                                         // numero du personnage qui prete ses bruits
    static string voice;                                                // voix du dernier personnage annonce au moteur de sons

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
        string start = Path.Combine(Application.persistentDataPath, "mods/sounds/" + file.Substring(5));
        if (!File.Exists(start + ".wav")) return;
        int n = 1;
        while (File.Exists(start + "_" + (n + 1) + ".wav")) n++;
        int k = UnityEngine.Random.Range(1, n + 1);
        Sound(m, k == 1 ? file : file + "_" + k, volume);
    }

    // Debut d'AudioManager.Play. Vrai : le son est a nous, le moteur de sons du jeu n'a rien a faire.
    public static bool Sound(AudioManager m, string name, float volume)
    {
        if (name == null) return false;
        if (!name.StartsWith("mods/"))
        {
            if (voice != null) Speak(m, name, volume);
            return false;
        }
        try
        {
            if (clips == null) clips = new Dictionary<string, AudioClip>();
            AudioClip clip;
            if (!clips.TryGetValue(name, out clip) || clip == null)
            {
                string file = Path.Combine(Application.persistentDataPath, "mods/sounds/" + name.Substring(5) + ".wav");
                if (!File.Exists(file)) return true;
                clip = Wav(name, File.ReadAllBytes(file));
                clips[name] = clip;
            }
            GameObject o = new GameObject("Mod sound");
            UnityEngine.Object.DontDestroyOnLoad(o);
            // les sons du jeu ne passent pas par Unity : sa camera n'a pas forcement d'oreille
            if (UnityEngine.Object.FindObjectOfType(typeof(AudioListener)) == null) o.AddComponent<AudioListener>();
            AudioSource s = o.AddComponent<AudioSource>();
            s.spatialBlend = 0f;
            s.PlayOneShot(clip, volume * m.m_globalVolumePercentate[AudioTypes.SFX]);
            UnityEngine.Object.Destroy(o, clip.length + 0.5f);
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
                float[] f = new float[Math.Min(size, b.Length - at) / 2];
                for (int i = 0; i < f.Length; i++) f[i] = BitConverter.ToInt16(b, at + 2 * i) / 32768f;
                AudioClip clip = AudioClip.Create(name, f.Length / channels, channels, rate, false);
                clip.SetData(f, 0);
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
            string name = path.Substring(i + 6).Replace(".prefab", "");
            int cut = name.IndexOf('/');
            string file = "battlemode/characters/" + name.Substring(0, cut);
            name = name.Substring(cut + 1);
            GameObject effect = Global.GameApplication.GAAssetBundleManager.LoadAsset<GameObject>(file, name);
            a.VFXPrefab = effect;
            // animation de l'effet, si le fichier en a une : <nom>_anim
            if (effect == null || effect.GetComponent<Animation>() != null) return;
            AnimationClip clip = Global.GameApplication.GAAssetBundleManager.LoadAsset<AnimationClip>(file, name + "_anim");
            if (clip == null) return;
            Animation player = effect.AddComponent<Animation>();
            player.AddClip(clip, clip.name);
            player.clip = clip;
            player.playAutomatically = true;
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
