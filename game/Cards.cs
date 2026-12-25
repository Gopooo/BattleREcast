// Cartes en plus : un fichier texte par carte dans le dossier "mods/cards" du jeu. Chaque carte est la copie d'un personnage du
// jeu, avec son propre nom et son propre modele. Le serveur lit les memes fichiers.
//   copy=<identifiant du personnage copie>   id=<nouvel identifiant>   key=<cle du nom>   name=<nom>   prefab=<modele>
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

public static class LocalCards
{
    // Appele quand toutes les fiches du jeu sont lues.
    public static void Load(Dictionary<string, DefinitionBase> all)
    {
        try
        {
            string folder = Path.Combine(Application.persistentDataPath, "mods/cards");
            if (!Directory.Exists(folder)) return;
            string[] files = Directory.GetFiles(folder, "*.txt");
            for (int i = 0; i < files.Length; i++)
            {
                try { Add(all, File.ReadAllText(files[i])); }
                catch (Exception e) { Debug.LogException(e); }          // une carte abimee n'empeche pas les autres
            }
        }
        catch (Exception e) { Debug.LogException(e); }                  // au pire, le jeu d'origine
    }

    static string Value(string text, string name)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith(name + "=")) return lines[i].Substring(name.Length + 1).Trim();
        return "";
    }

    static void Add(Dictionary<string, DefinitionBase> all, string text)
    {
        string copy = Value(text, "copy"), id = Value(text, "id"), key = Value(text, "key"), prefab = Value(text, "prefab");
        if (id.Length != 36 || key.Length == 0 || all.ContainsKey(id) || !all.ContainsKey(copy)) return;
        CharacterDefinition from = all[copy] as CharacterDefinition;
        if (from == null) return;
        MethodInfo clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic);
        CharacterDefinition card = (CharacterDefinition)clone.Invoke(from, null);
        card.Id = id;
        card.characterlockey = key;
        if (prefab.Length > 0) card.PrefabName = prefab;
        // Ses attaques et ses cartes reservees marchent aussi pour la copie.
        List<DefinitionBase> list = new List<DefinitionBase>(all.Values);
        for (int i = 0; i < list.Count; i++)
        {
            CardDefinition c = list[i] as CardDefinition;
            if (c != null && c.LimitedToCharacter != null && c.LimitedToCharacter.Contains(copy)) c.LimitedToCharacter.Add(id);
        }
        all.Add(id, card);
    }
}
