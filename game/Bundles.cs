// Fichiers de la version iPad convertis par le builder : un fichier present dans le dossier "models" passe avant celui
// du jeu. L'ecran de demarrage (StartActivity.java) remplit ce dossier.
using System;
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
}
