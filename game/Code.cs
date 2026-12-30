// Mods avec du code : mods/code/<nom>.dll, une bibliotheque .NET 3.5 compilee avec l'Assembly-CSharp.dll du joueur.
// Le jeu cherche dedans les classes publiques nommees Mod, et appelle celles de ces methodes qui existent (public static) :
//   void Start()                                      une fois, quand le jeu demarre
//   void Frame()                                      a chaque image
//   void Level(string scene)                          une scene vient d'etre chargee
//   void Settings(SettingsPanel panel)                les reglages s'ouvrent ; LocalMusic.Add(...) y met un bouton
//   bool Music(AudioManager m, string name, float v)  une musique va commencer ; true : silence
//   void Draw()                                       pour dessiner avec les outils simples d'Unity (OnGUI), plusieurs fois par image
//   bool Back()                                       touche retour ; true : le mod s'en est servi, le jeu ne fait rien
//   bool Choose(int setting)                          Free Play, appui sur STAGE (0) ou MUSIC (1) ; true : le mod propose lui-meme le choix
// Le reste du jeu est a portee de main : ses classes, ses objets, et la reflexion pour ce qui est prive.
// Une methode qui echoue est ecrite dans le journal (MODCODE) ; Frame et Draw ne sont plus appelees apres 20 echecs.
using System;
using System.IO;
using System.Reflection;
using UnityEngine;

public static class LocalCode
{
    static bool loaded;
    static int count;
    static string[] file;
    static MethodInfo[] frame, level, settings, music, draw, back, choose;
    static int[] failed;
    static string scene;

    // Au premier besoin ; avant la lecture des cartes (Cards.cs), pour qu'elles trouvent les actions ajoutees par les mods.
    public static void Load()
    {
        if (loaded) return;
        loaded = true;
        file = new string[64];
        frame = new MethodInfo[64];
        level = new MethodInfo[64];
        settings = new MethodInfo[64];
        music = new MethodInfo[64];
        draw = new MethodInfo[64];
        back = new MethodInfo[64];
        choose = new MethodInfo[64];
        failed = new int[64];
        try
        {
            string folder = Path.Combine(Application.persistentDataPath, "mods/code");
            if (!Directory.Exists(folder)) return;
            string[] all = Directory.GetFiles(folder, "*.dll");
            Array.Sort(all, string.CompareOrdinal);
            for (int i = 0; i < all.Length; i++) Open(all[i]);
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    static void Open(string path)
    {
        string name = Path.GetFileName(path);
        try
        {
            Type[] types = Assembly.Load(File.ReadAllBytes(path)).GetTypes();
            bool found = false;
            for (int i = 0; i < types.Length; i++)
            {
                if (types[i].Name != "Mod" || !types[i].IsPublic || count >= 64) continue;
                found = true;
                int n = count;
                file[n] = name;
                frame[n] = Method(types[i], "Frame", 0);
                level[n] = Method(types[i], "Level", 1);
                settings[n] = Method(types[i], "Settings", 1);
                music[n] = Method(types[i], "Music", 3);
                draw[n] = Method(types[i], "Draw", 0);
                back[n] = Method(types[i], "Back", 0);
                choose[n] = Method(types[i], "Choose", 1);
                count = n + 1;
                Debug.Log("MODCODE: " + name + " loaded");
                Call(n, Method(types[i], "Start", 0), null);
            }
            if (!found) Debug.LogError("MODCODE: " + name + ": no public class named Mod");
        }
        catch (Exception e) { Debug.LogError("MODCODE: " + name + ": " + e); }
    }

    static MethodInfo Method(Type type, string name, int arguments)
    {
        MethodInfo m = type.GetMethod(name, BindingFlags.Public | BindingFlags.Static);
        return m != null && m.GetParameters().Length == arguments ? m : null;
    }

    static object Call(int n, MethodInfo method, object[] with)
    {
        if (method == null) return null;
        try { return method.Invoke(null, with); }
        catch (Exception e)
        {
            failed[n]++;
            if (failed[n] <= 20) Debug.LogError("MODCODE: " + file[n] + ", " + method.Name + ": " + (e.InnerException != null ? e.InnerException : e));
            return null;
        }
    }

    // Une fois par image.
    public static void Frame()
    {
        Load();
        if (count == 0) return;
        string now = Application.loadedLevelName;
        bool changed = now != scene;
        scene = now;
        for (int i = 0; i < count; i++)
        {
            if (changed && level[i] != null) Call(i, level[i], new object[] { now });
            if (frame[i] != null && failed[i] < 20) Call(i, frame[i], null);
        }
    }

    public static void Settings(SettingsPanel panel)
    {
        Load();
        for (int i = 0; i < count; i++) if (settings[i] != null) Call(i, settings[i], new object[] { panel });
    }

    public static bool Music(AudioManager m, string name, float loud)
    {
        Load();
        bool silent = false;
        for (int i = 0; i < count; i++)
        {
            if (music[i] == null) continue;
            object answer = Call(i, music[i], new object[] { m, name, loud });
            if (answer is bool && (bool)answer) silent = true;
        }
        return silent;
    }

    public static void Draw()
    {
        for (int i = 0; i < count; i++) if (draw[i] != null && failed[i] < 20) Call(i, draw[i], null);
    }

    static bool Yes(int n, MethodInfo method, object[] with)
    {
        object answer = Call(n, method, with);
        return answer is bool && (bool)answer;
    }

    public static bool Back()
    {
        for (int i = 0; i < count; i++) if (back[i] != null && Yes(i, back[i], null)) return true;
        return false;
    }

    // Un mod propose lui-meme les choix de Free Play ?
    public static bool Chooses()
    {
        for (int i = 0; i < count; i++) if (choose[i] != null) return true;
        return false;
    }

    public static bool Choose(int setting)
    {
        for (int i = 0; i < count; i++) if (choose[i] != null && Yes(i, choose[i], new object[] { setting })) return true;
        return false;
    }
}
