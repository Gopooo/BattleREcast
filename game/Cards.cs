// Cartes en plus : un fichier texte par carte dans le dossier "mods/cards" du jeu. Chaque carte est la copie d'un personnage du
// jeu, avec son propre nom et son propre modele. Le serveur lit les memes fichiers.
//   copy=<identifiant du personnage copie>   id=<nouvel identifiant>   key=<cle du nom>   name=<nom>   prefab=<modele>
// Facultatif :
//   element=UNDEAD   health=290   attack=50 ou 50,50,90 (un nombre par palier)   sounds=<banque de sons>
//   look=dark   lookcolor=74,52,150 : element montre a la place du vrai (Looks.cs)
//   attacks=<identifiant du personnage qui prete ses attaques>   ability=<nom du pouvoir>
//   basic=<fichier>.json   special=<fichier>.json : attaque de base et pouvoir ecrits a part, comme les fiches de cartes du jeu
//   abilitytext=<description du pouvoir>
//   cards=none (sans les cartes reservees du personnage copie)
//   cards=<fichier>.json,<fichier>.json : ses propres cartes reservees, a la place de celles du personnage copie
//   buffs=<fichier>.json,<fichier>.json : ses propres effets qui durent, poses par l'action AddBuff de ses cartes
//   voice=<dossier> : ses propres sons, mods/sounds/<dossier>/<evenement>.wav (Character_Hit, SwapIn, OnRankUp, OnKnockedOut...)
//   picture=<image> : <image>.png pour la carte, <image>_avatar.png en combat, <image>_deck.png dans les decks,
//                     <image>_power.png pour la carte du pouvoir (sinon <image>.png)
// Carte seule, pour un personnage du jeu ou pour tous : <nom>.card, une fiche comme celles du jeu (JSON), avec son propre "id", "Title" et
// "Text". "LimitedToCharacter" donne le personnage. Son image est <PortraitMaterialOrTexturePaths>.png. Ses effets qui durent : *.buff
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BattleMode;
using Newtonsoft.Json;
using UnityEngine;

public static class LocalCards
{
    static Dictionary<string, string> copied;                           // image -> nom du portrait copie
    static Dictionary<string, Texture2D> pictures;
    static Dictionary<string, Material> materials;
    static List<string> singles;                                       // images des cartes seules

    static string Folder { get { return Path.Combine(Application.persistentDataPath, "mods/cards"); } }

    // Appele quand toutes les fiches du jeu sont lues.
    public static void Load(Dictionary<string, DefinitionBase> all)
    {
        copied = new Dictionary<string, string>();
        pictures = new Dictionary<string, Texture2D>();
        materials = new Dictionary<string, Material>();
        singles = new List<string>();
        LocalMods.Cards = new List<string>();
        LocalLooks.Clear();
        LocalCode.Load();
        try
        {
            if (!Directory.Exists(Folder)) return;
            string[] files = Directory.GetFiles(Folder, "*.txt");
            for (int i = 0; i < files.Length; i++)
            {
                try { Add(all, File.ReadAllText(files[i])); }
                catch (Exception e) { Debug.LogException(e); }          // une carte abimee n'empeche pas les autres
            }
            files = Directory.GetFiles(Folder, "*.buff");
            for (int i = 0; i < files.Length; i++) Buff(all, Path.GetFileName(files[i]));
            files = Directory.GetFiles(Folder, "*.card");
            for (int i = 0; i < files.Length; i++)
            {
                try { Single(all, files[i]); }
                catch (Exception e) { Debug.LogException(e); }
            }
        }
        catch (Exception e) { Debug.LogException(e); }                  // au pire, le jeu d'origine
        try { LocalRealms.Load(all); }
        catch (Exception e) { Debug.LogException(e); }                  // au pire, l'histoire d'origine
        try { LocalShelves.Sort(all); }
        catch (Exception e) { Debug.LogException(e); }                  // au pire, les onglets d'origine
    }

    static string Value(string text, string name)
    {
        string[] lines = text.Replace("\r", "").Split('\n');
        for (int i = 0; i < lines.Length; i++) if (lines[i].StartsWith(name + "=")) return lines[i].Substring(name.Length + 1).Trim();
        return "";
    }

    static object Clone(object from)
    {
        return typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(from, null);
    }

    // "50" ou "50,50,90" -> trois nombres
    static int[] Numbers(string text)
    {
        string[] part = text.Split(',');
        int[] n = new int[3];
        for (int i = 0; i < 3; i++) n[i] = int.Parse(part[i < part.Length ? i : part.Length - 1].Trim());
        return n;
    }

    // Attaque reservee a la nouvelle carte : copie d'une attaque du jeu, ou fiche ecrite dans un fichier a cote de la carte.
    // Son identifiant est celui de la carte, avec un autre dernier chiffre.
    static string Attack(Dictionary<string, DefinitionBase> all, string attack, string id, char mark, string file)
    {
        CardDefinition model = (CardDefinition)all[attack], card = null;
        if (file.Length > 0)
        {
            try { card = (CardDefinition)JsonConvert.DeserializeObject(File.ReadAllText(Path.Combine(Folder, file)), typeof(CardDefinition)); }
            catch (Exception e) { Debug.LogException(e); }              // fiche abimee : l'attaque du jeu reste
            if (card != null && (card.OnDropCardJson == null || card.CardType != model.CardType)) card = null;
        }
        if (card == null) card = (CardDefinition)Clone(model);
        string mine = id.Substring(0, 35) + (id[35] == mark ? 'f' : mark);
        card.Id = mine;
        card.LimitedToCharacter = new List<string>();
        card.LimitedToCharacter.Add(id);
        all.Add(mine, card);
        return mine;
    }

    // Carte de deck reservee au nouveau personnage. Son identifiant est celui du personnage, avec c1, c2... a la fin.
    static CardDefinition Card(string file, string owner, string key, string face, int number)
    {
        CardDefinition card = (CardDefinition)JsonConvert.DeserializeObject(File.ReadAllText(Path.Combine(Folder, file)), typeof(CardDefinition));
        card.Id = owner.Substring(0, 34) + "c" + number;
        card.LimitedToCharacter = new List<string>();
        card.LimitedToCharacter.Add(owner);
        card.CardName = key + "_card" + number;
        card.CardDescription = key + "_card" + number + "_text";
        card.PortraitMaterialOrTexturePaths = new List<string>();
        card.PortraitMaterialOrTexturePaths.Add(face + "_card" + number);   // <image>_card1.png, sinon l'image d'attente du jeu
        card.IsCollectable = true;
        card.SetId = 1;
        return card;
    }

    // Carte seule. Ses textes viennent du serveur, sous les cles <nom>_plus et <nom>_plus_text.
    static void Single(Dictionary<string, DefinitionBase> all, string file)
    {
        CardDefinition card = (CardDefinition)JsonConvert.DeserializeObject(File.ReadAllText(file), typeof(CardDefinition));
        if (card == null || card.Id == null || card.Id.Length != 36 || card.OnDropCardJson == null || all.ContainsKey(card.Id)) return;
        string key = Path.GetFileNameWithoutExtension(file);
        card.CardName = key + "_plus";
        card.CardDescription = key + "_plus_text";
        if (card.PortraitMaterialOrTexturePaths != null) singles.AddRange(card.PortraitMaterialOrTexturePaths);
        all.Add(card.Id, card);
        LocalMods.Cards.Add(card.Id);
    }

    // Effet qui dure (piege, bonus, degats plus tard) : fiche ecrite comme celles du jeu, posee par l'action AddBuff avec son "id".
    static void Buff(Dictionary<string, DefinitionBase> all, string file)
    {
        try
        {
            BuffDefinition buff = (BuffDefinition)JsonConvert.DeserializeObject(File.ReadAllText(Path.Combine(Folder, file)), typeof(BuffDefinition));
            if (buff != null && buff.Id != null && buff.Id.Length == 36 && !all.ContainsKey(buff.Id)) all.Add(buff.Id, buff);
        }
        catch (Exception e) { Debug.LogException(e); }                  // un effet abime n'empeche pas la carte
    }

    static void Add(Dictionary<string, DefinitionBase> all, string text)
    {
        string copy = Value(text, "copy"), id = Value(text, "id"), key = Value(text, "key"), prefab = Value(text, "prefab");
        if (id.Length != 36 || key.Length == 0 || all.ContainsKey(id) || !all.ContainsKey(copy)) return;
        CharacterDefinition from = all[copy] as CharacterDefinition;
        if (from == null) return;
        CharacterDefinition card = (CharacterDefinition)Clone(from);
        card.Id = id;
        card.characterlockey = key;
        if (prefab.Length > 0) card.PrefabName = prefab;
        if (Value(text, "file").Length > 0) LocalBundles.Own(id, Value(text, "file"), from.foldername);

        string v = Value(text, "element");
        if (v.Length > 0) card.element = (Elements)Enum.Parse(typeof(Elements), v.ToUpper());
        try { LocalLooks.Add(id, Value(text, "picture"), Value(text, "look"), Value(text, "lookcolor")); }
        catch (Exception e) { Debug.LogException(e); }              // sinon elle montre son vrai element
        v = Value(text, "health");
        if (v.Length > 0) card.base_max_hp = new List<int>(Numbers(v));
        v = Value(text, "attack");
        if (v.Length > 0)
        {
            int[] n = Numbers(v);
            for (int i = 0; i < 3; i++) n[i] = -Math.Abs(n[i]);         // negatif dans les fiches du jeu
            card.attackValue = n;
        }
        v = Value(text, "sounds");
        if (v.Length > 0)
        {
            card.SoundBank = v;
            // le moteur de sons choisit les bruits et la voix d'apres ce numero : celui du personnage qui prete sa banque
            foreach (DefinitionBase d in all.Values)
            {
                CharacterDefinition o = d as CharacterDefinition;
                if (o == null || o.SoundBank != v) continue;
                card.WwiseId = o.WwiseId;
                card.SoundBankVO = o.SoundBankVO;
                break;
            }
        }
        v = Value(text, "voice");
        if (v.Length > 0)
        {
            card.SoundBankVO = "";                                      // pas la voix d'un autre
            card.WwiseId = LocalMods.AddVoice(v, card.WwiseId);
        }

        string[] buffs = Value(text, "buffs").Split(',');
        for (int i = 0; i < buffs.Length; i++) if (buffs[i].Trim().Length > 0) Buff(all, buffs[i].Trim());
        LocalMods.Need(id, v, Value(text, "basic") + "," + Value(text, "special") + "," + Value(text, "cards") + "," + Value(text, "buffs"));

        string lender = Value(text, "attacks"), basic = Value(text, "basic"), special = Value(text, "special");
        bool lent = lender.Length > 0 && all.ContainsKey(lender) && all[lender] is CharacterDefinition;
        bool own = lent || basic.Length > 0 || special.Length > 0;
        if (own)
        {
            CharacterDefinition other = lent ? (CharacterDefinition)all[lender] : from;
            card.basic_attack_card_id = Attack(all, other.basic_attack_card_id, id, 'a', basic);
            card.special_ability_card_id = Attack(all, other.special_ability_card_id, id, 'b', special);
            CardDefinition power = (CardDefinition)all[card.special_ability_card_id];
            if (Value(text, "ability").Length > 0) power.CardName = key + "_ability";
            if (Value(text, "abilitytext").Length > 0) power.CardDescription = key + "_ability_text";
        }
        // Les cartes reservees du personnage copie marchent aussi pour la nouvelle, et ses attaques si elle n'en a pas d'autres.
        string deck = Value(text, "cards");
        bool cards = deck.Length == 0;
        string face = Value(text, "picture");
        string[] files = cards || deck == "none" ? new string[0] : deck.Split(',');
        for (int i = 0; i < files.Length && i < 9; i++)
        {
            try { all.Add(id.Substring(0, 34) + "c" + (i + 1), Card(files[i].Trim(), id, key, face, i + 1)); }
            catch (Exception e) { Debug.LogException(e); }              // une carte abimee n'empeche pas les autres
        }
        List<DefinitionBase> list = new List<DefinitionBase>(all.Values);
        for (int i = 0; i < list.Count; i++)
        {
            CardDefinition c = list[i] as CardDefinition;
            if (c == null || c.LimitedToCharacter == null || !c.LimitedToCharacter.Contains(copy) || c.LimitedToCharacter.Contains(id)) continue;
            bool attack = c.Id == from.basic_attack_card_id || c.Id == from.special_ability_card_id;
            if (attack ? !own : cards) c.LimitedToCharacter.Add(id);
        }

        v = Value(text, "picture");
        if (v.Length > 0 && File.Exists(Path.Combine(Folder, v + ".png")) && !copied.ContainsKey(v))
        {
            copied.Add(v, from.foldername);
            card.characterPortraitMaterialNames = new List<string>();
            card.characterPortraitMaterialNames.Add(v);
        }
        all.Add(id, card);
    }

    // Dossier des portraits d'un personnage : le nom de son image pour une carte en plus.
    public static string Face(CharacterDefinition d)
    {
        List<string> names = d.characterPortraitMaterialNames;
        return copied != null && names != null && names.Count > 0 && copied.ContainsKey(names[0]) ? names[0] : d.foldername;
    }

    // Demande de portrait : l'image de la carte si c'en est une, sinon null et le jeu charge le sien.
    public static UnityEngine.Object Picture(string bundle, string path, Type type)
    {
        if (path != null && path.Contains("/realm_") && type != typeof(Material) && type.IsAssignableFrom(typeof(Texture2D))) return LocalRealms.Picture(Path.GetFileNameWithoutExtension(path));
        if (copied == null || path == null) return null;
        string name = Path.GetFileNameWithoutExtension(path), found = null;
        if (singles.Contains(name)) return type != typeof(Material) && type.IsAssignableFrom(typeof(Texture2D)) && File.Exists(Path.Combine(Folder, name + ".png")) ? Image(name, "") : null;
        if (copied.Count == 0) return null;
        bool power = path.Contains("SpecialAbilities/");
        if (power && name.EndsWith("_SA")) name = name.Substring(0, name.Length - 3);     // suffixe du jeu pour l'image d'un pouvoir
        foreach (string face in copied.Keys) if (name.StartsWith(face + "_card"))
        {
            if (type == typeof(Material) || !type.IsAssignableFrom(typeof(Texture2D)) || !File.Exists(Path.Combine(Folder, name + ".png"))) return null;
            return Image(face, name.Substring(face.Length));
        }
        foreach (string face in copied.Keys) if (name == face || name.EndsWith("_" + face)) found = face;
        if (found == null) return null;
        bool deck = name.StartsWith("DeckBuilderPortrait_"), avatar = name.StartsWith("skylander_");
        Texture2D image = Image(found, deck ? "_deck" : avatar ? "_avatar" : power ? "_power" : "");
        if (type != typeof(Material)) return type.IsAssignableFrom(typeof(Texture2D)) ? image : null;
        if (!deck || image == null) return null;                        // la carte se debrouille avec l'image seule
        Material material;
        if (materials.TryGetValue(found, out material) && material != null) return material;
        Material model = Global.GameApplication.GAAssetBundleManager.LoadAsset<Material>(bundle, path.Replace(found, copied[found]));
        if (model == null) return null;
        material = new Material(model);
        material.mainTexture = image;
        materials[found] = material;
        return material;
    }

    static Texture2D Image(string face, string kind)
    {
        Texture2D image;
        if (pictures.TryGetValue(face + kind, out image) && image != null) return image;
        string file = Path.Combine(Folder, face + kind + ".png");
        if (!File.Exists(file)) return kind.Length > 0 ? Image(face, "") : null;
        image = new Texture2D(2, 2, TextureFormat.ARGB32, true);
        image.LoadImage(File.ReadAllBytes(file));
        image.wrapMode = TextureWrapMode.Clamp;
        image.name = face + kind;
        pictures[face + kind] = image;
        return image;
    }
}
