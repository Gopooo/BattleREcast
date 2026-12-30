// Mod "Music button": a MUSIC button in the settings, to turn the music of the game on and off.
// An example of a mod with code: see "Make a mod with code" in the README.
using System;
using System.Reflection;
using UnityEngine;

public static class Mod
{
    static UILabel label;
    // Name of the last music, private in some versions of the game's library
    static readonly FieldInfo last = typeof(AudioManager).GetField("m_previousMusicName", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

    static bool Off { get { return PlayerPrefs.GetInt("battlecast_music_off", 0) == 1; } }

    static string Text { get { return Off ? "MUSIC: OFF" : "MUSIC: ON"; } }

    // The settings open
    public static void Settings(SettingsPanel panel)
    {
        label = LocalMusic.Add(panel, "LocalMusicButton", Text, new EventDelegate.Callback(Switch));
    }

    // A music is about to start: true for silence
    public static bool Music(AudioManager manager, string name, float volume)
    {
        return Off;
    }

    static void Switch()
    {
        AudioManager manager = AudioManager.Instance;
        manager.Play("MenuSelect", false);
        PlayerPrefs.SetInt("battlecast_music_off", Off ? 0 : 1);
        PlayerPrefs.Save();
        string name = (string)last.GetValue(manager);
        if (Off) manager.StopAllMusic();
        last.SetValue(manager, Off ? name : "");
        if (!Off && !string.IsNullOrEmpty(name)) manager.Play(name, 1f, true);
        if (label != null) label.text = Text;
    }
}
