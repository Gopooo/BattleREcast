// Sons et effets mis par le joueur, appeles depuis les attaques des cartes en plus (fichiers .json) :
//   PlaySFX   "Name": "mods/cynder/cri"                 -> mods/sounds/cynder/cri.wav (16 bits)
//   SpawnVFX  "VfxName": "mods/flashwing/cynder_ghost"  -> prefab cynder_ghost dans le fichier du personnage flashwing
//             (nom en "arrow_" : projectile tourne vers sa cible)
using System;
using System.Collections.Generic;
using System.IO;
using BattleMode;
using UnityEngine;

public static class LocalMods
{
    static Dictionary<string, AudioClip> clips;

    // Debut d'AudioManager.Play. Vrai : le son est a nous, le moteur de sons du jeu n'a rien a faire.
    public static bool Sound(AudioManager m, string name, float volume)
    {
        if (name == null || !name.StartsWith("mods/")) return false;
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
            a.VFXPrefab = Global.GameApplication.GAAssetBundleManager.LoadAsset<GameObject>("battlemode/characters/" + name.Substring(0, cut), name.Substring(cut + 1));
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // Debut de VFXController.Update. Le jeu deplace un projectile sans le tourner : un prefab dont le nom commence par "arrow_"
    // garde sa pointe (axe Z) vers la cible, et disparait en arrivant.
    public static void Arrow(VFXController c)
    {
        if (c == null || !c.gameObject.name.StartsWith("arrow_") || c.m_destination_xform == null) return;
        Vector3 way = c.m_destination_xform.position + c.m_end_offset - c.transform.position;
        if (c.m_elapsed_time >= c.m_duration) UnityEngine.Object.Destroy(c.gameObject);
        else if (way.sqrMagnitude > 0.0001f) c.transform.rotation = Quaternion.LookRotation(way);
    }
}
