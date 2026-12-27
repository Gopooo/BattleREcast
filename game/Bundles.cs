// Fichiers de la version iPad convertis par le builder : un fichier present dans le dossier "models" passe avant celui
// du jeu. L'ecran de demarrage (StartActivity.java) remplit ce dossier.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class LocalBundles
{
    public static string Find(Uri root, string name)
    {
        // "mods" : fichiers mis par le joueur. Contrairement a "models", l'installation d'une autre version n'y touche pas.
        string mine = Path.Combine(Application.persistentDataPath, "mods/" + name);
        if (File.Exists(mine)) return mine;
        mine = Path.Combine(Application.persistentDataPath, "models/" + name);
        return File.Exists(mine) ? mine : UriExtension.WithPath(root, name);
    }

    // Kaos en personne n'a que le grand portrait (le petit n'existe dans aucune version du jeu) : le grand sert pour les deux.
    public static bool Large(CharacterDefinition d, bool active)
    {
        return active || d.foldername == "Kaos";
    }

    // Kaos en personne est joue par un ami qui a la version iPad, mais son modele manque ici : son hologramme le remplace.
    // Sans modele, le combat ne demarrerait jamais.
    public static CharacterDefinition Shown(CharacterDefinition d)
    {
        if (d == null || d.foldername != "Kaos" || Global.GameApplication.GAAssetBundleManager.m_bundleNamesWithVariant.ContainsKey("battlemode/characters/kaos")) return d;
        CharacterDefinition hologram = DefinitionManager.Instance.GetDefinition<CharacterDefinition>("c1421215-4741-47e2-9b0f-ff4aebce6cb8");
        return hologram != null ? hologram : d;
    }

    // Carte en plus qui a son propre fichier (ligne file= de sa fiche) : mods/battlemode/characters/<nom>.slq. Le jeu ne charge
    // alors que les personnages du combat, au lieu d'un gros fichier commun.
    static Dictionary<string, string> own;                              // numero de la carte -> nom du fichier, comme le jeu l'ecrit
    static Dictionary<string, string> host;                             // nom complet du fichier -> celui du personnage copie

    public static void Own(string id, string file, string folder)
    {
        string name = ("battlemode/characters/" + file).ToLowerInvariant();
        if (!File.Exists(Path.Combine(Application.persistentDataPath, "mods/" + name + ".slq"))) return;
        if (own == null) { own = new Dictionary<string, string>(); host = new Dictionary<string, string>(); }
        own[id] = name;
        host[name + ".slq"] = ("battlemode/characters/" + folder).ToLowerInvariant();
    }

    // Ajoute un de ces fichiers a la liste du jeu, qui est refaite a chaque demarrage du chargeur.
    public static string Open(string name)
    {
        if (host == null || !host.ContainsKey(name + ".slq")) return name;
        Dictionary<string, string> list = Global.GameApplication.GAAssetBundleManager.m_bundleNamesWithVariant;
        if (!list.ContainsKey(name)) list.Add(name, name + ".slq");
        return name;
    }

    // Fin d'AssetBundlePaths.GetBundleName
    public static string Name(string name, CharacterDefinition d)
    {
        string mine;
        return own != null && d != null && d.Id != null && own.TryGetValue(d.Id, out mine) ? Open(mine) : name;
    }

    // A la place de AssetBundleManifest.GetAllDependencies : ces fichiers ont besoin des memes fichiers communs (shaders) que
    // celui du personnage copie.
    public static string[] Depends(AssetBundleManifest manifest, string name)
    {
        string model;
        if (host != null && host.TryGetValue(name, out model))
        {
            Dictionary<string, string> list = Global.GameApplication.GAAssetBundleManager.m_bundleNamesWithVariant;
            if (!list.TryGetValue(model, out name)) name = model + ".slq";
        }
        return manifest.GetAllDependencies(name);
    }
}
