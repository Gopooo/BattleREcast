// Elements en plus, pour l'affichage seulement (Dark, Light...). Le jeu n'en connait que huit : une carte de "mods/cards" garde un
// de ces huit elements pour les regles et les cartes jouables, et montre celui-ci a la place.
//   look=dark             nom de l'element montre
//   lookcolor=74,52,150   sa couleur
//   mods/cards/<look>_icon.png : son icone          mods/cards/<look>_back.png : le fond derriere le personnage
// Au moindre probleme, la carte garde l'apparence de son vrai element.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class LocalLooks
{
    static Dictionary<string, string> looks;                                               // personnage ou image -> element montre
    static Dictionary<string, Color> colors;
    static Dictionary<string, Texture2D> pictures;
    static Dictionary<string, Mesh> frames;
    static Dictionary<int, Material> icons;               // matiere d'origine des icones changees

    // Appele a chaque lecture des cartes. Avant, tout est vide et le jeu ne change pas.
    public static void Clear()
    {
        looks = new Dictionary<string, string>();
        colors = new Dictionary<string, Color>();
        if (pictures != null) return;
        pictures = new Dictionary<string, Texture2D>();
        frames = new Dictionary<string, Mesh>();
        icons = new Dictionary<int, Material>();
    }

    public static void Add(string id, string face, string look, string color)
    {
        if (look.Length == 0) return;
        look = look.ToLower();
        string[] c = color.Split(',');
        if (c.Length == 3) colors[look] = new Color(int.Parse(c[0].Trim()) / 255f, int.Parse(c[1].Trim()) / 255f, int.Parse(c[2].Trim()) / 255f);
        if (!colors.ContainsKey(look)) return;
        looks[id] = look;
        if (face.Length > 0) looks[face] = look;
    }

    static string Of(string key)
    {
        string look;
        return key != null && looks != null && looks.TryGetValue(key, out look) ? look : null;
    }

    // Nom de l'element d'un personnage pour les couleurs des menus et des portraits de combat.
    public static string Name(CharacterDefinition d)
    {
        string look = Of(d.Id);
        return look != null ? look : d.element.ToString();
    }

    // Couleur demandee par ces menus : vrai si c'est un element en plus.
    public static bool Tint(string name, ref Color color)
    {
        return name != null && colors != null && colors.TryGetValue(name.ToLower(), out color);
    }

    // Carte d'un personnage, retrouvee par le nom de son image.
    public static void Character(DynamicCard card, string face)
    {
        Show(card, Of(face));
    }

    // Carte de deck ou pouvoir reserve a un personnage.
    public static void Spell(DynamicCard card, CardDefinition d)
    {
        List<string> owners = d == null ? null : d.LimitedToCharacter;
        Show(card, owners != null && owners.Count == 1 ? Of(owners[0]) : null);
    }

    static void Show(DynamicCard card, string look)
    {
        if (card == null || icons == null) return;
        try { Icon(card.m_characterIcon, look); }
        catch (Exception e) { Debug.LogException(e); }
        if (look == null) return;
        try { Frame(card, look); }
        catch (Exception e) { Debug.LogException(e); }
        try
        {
            Texture2D back = Image(look + "_back");
            if (back != null && card.m_portrait_bkg != null) card.m_portrait_bkg.material.mainTexture = back;
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // L'icone du jeu est un morceau d'une grande image : on garde sa forme et on lui donne une image entiere.
    static void Icon(MeshSprite icon, string look)
    {
        if (icon == null || (look == null && icons.Count == 0)) return;
        MeshRenderer shown = icon.GetComponent<MeshRenderer>();
        MeshFilter shape = icon.GetComponent<MeshFilter>();
        if (shown == null || shape == null) return;
        int id = icon.GetInstanceID();
        Material before;
        if (icons.TryGetValue(id, out before))                          // cette carte servait a un autre personnage
        {
            shown.sharedMaterial = before;
            icons.Remove(id);
            if (look == null) icon.SetSpriteName(icon.SpriteName);
        }
        if (look == null) return;
        Texture2D image = Image(look + "_icon");
        if (image == null || icon.OriginalMesh == null || shown.sharedMaterial == null) return;
        icons[id] = shown.sharedMaterial;
        Material mine = new Material(shown.sharedMaterial);
        mine.mainTexture = image;
        shown.sharedMaterial = mine;
        shape.sharedMesh = icon.OriginalMesh;
        icon.gameObject.SetActive(true);
    }

    // Le jeu redessine l'icone a chaque fois que la carte reapparait : vrai si c'est une des notres, a laisser telle quelle.
    public static bool Keep(MeshSprite icon)
    {
        if (icons == null || icons.Count == 0 || !icons.ContainsKey(icon.GetInstanceID())) return false;
        MeshFilter shape = icon.GetComponent<MeshFilter>();
        if (shape != null && icon.OriginalMesh != null) shape.sharedMesh = icon.OriginalMesh;
        return true;
    }

    // Le cadre est peint sommet par sommet. Ce qui change d'un element a l'autre prend la nouvelle couleur, le reste ne bouge pas.
    static void Frame(DynamicCard card, string look)
    {
        MeshFilter shape = card.m_cardFrameImage == null ? null : card.m_cardFrameImage.GetComponent<MeshFilter>();
        Mesh from = shape == null ? null : shape.sharedMesh;
        if (from == null || card.m_variant == BattleMode.CardVariant.Gold || from.name.EndsWith("_" + look)) return;
        string key = from.GetInstanceID() + "_" + look;
        Mesh mine;
        if (!frames.TryGetValue(key, out mine) || mine == null)
        {
            Color[] a = from.colors, b = null;
            if (a.Length == 0) return;
            foreach (Mesh other in Resources.FindObjectsOfTypeAll(typeof(Mesh)))
                if (other != from && other.name == from.name && other.vertexCount == from.vertexCount && Differ(a, other.colors)) { b = other.colors; break; }
            float top = 0.01f;
            for (int i = 0; i < a.Length; i++) if (Painted(a[i], b, i)) top = Mathf.Max(top, a[i].maxColorComponent);
            Color c = colors[look];
            for (int i = 0; i < a.Length; i++)
            {
                if (!Painted(a[i], b, i)) continue;
                float light = a[i].maxColorComponent / top;
                a[i] = new Color(c.r * light, c.g * light, c.b * light, a[i].a);
            }
            mine = (Mesh)UnityEngine.Object.Instantiate(from);
            mine.name = from.name + "_" + look;
            mine.colors = a;
            frames[key] = mine;
        }
        shape.sharedMesh = mine;
    }

    static bool Differ(Color[] a, Color[] b)
    {
        if (b.Length != a.Length) return false;
        for (int i = 0; i < a.Length; i++) if (Far(a[i], b[i])) return true;
        return false;
    }

    static bool Far(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) > 0.03f;
    }

    // Sans autre cadre pour comparer : les gris et les blancs (le metal) restent.
    static bool Painted(Color a, Color[] b, int i)
    {
        if (b != null) return Far(a, b[i]);
        return a.maxColorComponent - Mathf.Min(a.r, Mathf.Min(a.g, a.b)) > 0.06f;
    }

    static Texture2D Image(string name)
    {
        Texture2D image;
        if (pictures.TryGetValue(name, out image) && image != null) return image;
        string file = Path.Combine(Application.persistentDataPath, "mods/cards/" + name + ".png");
        if (!File.Exists(file)) return null;
        image = new Texture2D(2, 2, TextureFormat.ARGB32, true);
        image.LoadImage(File.ReadAllBytes(file));
        image.wrapMode = TextureWrapMode.Clamp;
        image.name = name;
        pictures[name] = image;
        return image;
    }
}
