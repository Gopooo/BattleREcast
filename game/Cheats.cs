// Menu de triche et de decouverte, hors ligne et avec "Unlock all" seulement. Meme classe que la camera libre (FreeCamera.cs).
// COMMANDS, CHARACTERS, CARDS : les ordres de triche des developpeurs, encore dans le jeu (ServerLogicDebugCheatCommandJob).
// ANIMATIONS : les boutons de leur outil de test (AnimTestCharacter), avec les memes reglages.
// EFFECTS : tous les effets du jeu, joues par sa propre fonction (BattleModeUtil.sPlayVFX).
// ORIGINAL : leur panneau de test, reste eteint dans la scene de combat. Le menu lui-meme est un ajout.
using System;
using System.Collections.Generic;
using BattleMode;
using UnityEngine;

public static partial class LocalCamera
{
    static bool open, small;                            // menu ouvert ; range dans un petit bouton
    static GameObject door2;                            // bouton DEBUG CHEATS de la fenetre
    static bool plain2, used;
    static int page, first;                             // onglet, premiere ligne affichee
    static float ox, oy, unit;                          // coin du menu, hauteur de l'ecran
    static Rect zone;
    static Texture2D dark;
    static string note;                                 // message en bas du menu
    static bool foe;                                    // cible : moi ou l'ennemi
    static int slot;                                    // personnage vise, 0 a 5
    static List<string> people, deck, effects;          // "nom affiche|identifiant", tries
    static bool every;                                  // tous les effets, ou ceux sans utilisation trouvee
    static int effect;
    static GameObject shown;                            // effet en cours
    static bool acted;                                  // une animation a ete lancee : remettre les personnages au repos ensuite
    static GameObject original;
    static bool endless, safeFoe, safeMe;               // tour infini, ennemi invincible, moi invincible
    static int group = 3;                               // cartes : toutes, attaques, sans utilisation trouvee, celles du personnage au combat
    static string owner;                                // personnage dont la liste montre les cartes

    static GameInstance Game { get { return Global.GameApplication.FindConsumerGameInstance(true); } }

    static bool Offline
    {
        get
        {
            GameInstance game = Game;
            NetworkGame.GamePlayMode mode = game.NetworkGameClient.GetGamePlayMode();
            return game.ServerLogic != null
                && (mode == NetworkGame.GamePlayMode.FreePlay || mode == NetworkGame.GamePlayMode.OfflineVS || mode == NetworkGame.GamePlayMode.SinglePlayer);
        }
    }

    // --- Ouvrir, ranger, fermer -------------------------------------------------------------------

    static void Cheats(bool asking)
    {
        asking = asking && Offline;
        if (door2 != null && door2.activeInHierarchy && !Offline) door2.SetActive(false);
        if (asking && door2 == null && !plain2)
        {
            try { door2 = Door("DEBUG CHEATS", FreeCam == null, true, new EventDelegate.Callback(Open)); }
            catch (Exception e) { Debug.LogException(e); }
            plain2 = door2 == null;
        }
        unit = Mathf.Min(Screen.height, Screen.width / 1.5f);             // tablettes 4:3 : tout est un peu plus petit
        GUI.skin.GetStyle("button").fontSize = (int)(unit / 46f);
        GUI.skin.GetStyle("label").fontSize = (int)(unit / 42f);
        ox = Screen.width - unit * 0.15f; oy = Screen.height - unit * 0.21f;
        if (asking && plain2 && Hit(0f, 0f, 0.14f, 0.06f, "CHEATS", false)) Open();
        if (small && !open && !on && !asking && Hit(0f, 0.07f, 0.14f, 0.06f, "CHEATS", false)) Open();
        if (!open) return;
        try { Panel(); }
        catch (Exception e) { Debug.LogException(e); note = "Error: " + e.Message; }
    }

    static void Open()
    {
        if (GUIManager.Instance.m_confirmationPanel.activeInHierarchy) Shut();
        if (!Fighting || !Offline || !Unlocked) return;
        if (original != null) original.SetActive(false);
        Allow(true);
        used = open = true;
        small = false;
        note = "";
        Block();
    }

    static void Hide() { Rest(); open = false; small = true; Block(); }
    static void Close() { Rest(); open = small = false; Block(); }

    // Fin du combat.
    static void Finish()
    {
        if (!used) return;
        used = open = small = false;
        endless = safeFoe = safeMe = false;
        shown = null;
        acted = false;
        if (original != null) original.SetActive(false);
        Allow(false);
        Block();
    }

    static void Allow(bool yes) { Global.GameApplication.Settings.BattleModeVars.ServerAllowDebugCheatCommands.BoolValue = yes; }

    // Le doigt est sur le menu ? (la camera libre peut tourner autour pendant qu'on regarde un effet)
    public static bool Covers(Vector2 finger) { return zone.Contains(new Vector2(finger.x, Screen.height - finger.y)); }

    // --- Dessin ----------------------------------------------------------------------------------

    static bool Hit(float x, float y, float w, float h, string text, bool lit)
    {
        Color before = GUI.color;
        GUI.color = lit ? new Color(1f, 0.82f, 0.2f, 1f) : new Color(1f, 1f, 1f, 1f);
        bool hit = GUI.Button(new Rect(ox + x * unit, oy + y * unit, w * unit, h * unit), text, GUI.skin.GetStyle("button"));
        GUI.color = before;
        return hit;
    }

    static void Say(float x, float y, float w, float h, string text)
    {
        GUI.Label(new Rect(ox + x * unit, oy + y * unit, w * unit, h * unit), text, GUI.skin.GetStyle("label"));
    }

    static void Panel()
    {
        // en bas pour regarder les personnages, a droite pour les listes
        bool low = page == 3 || page == 4;
        float w = low ? 1.46f : 0.98f, h = page == 3 ? 0.31f : page == 4 ? 0.24f : 0.94f;
        ox = low ? (Screen.width - w * unit) * 0.5f : Screen.width - (w + 0.01f) * unit;
        oy = low ? Screen.height - (h + 0.015f) * unit : (Screen.height - h * unit) * 0.5f;
        zone = new Rect(ox, oy, w * unit, h * unit);
        if (dark == null) dark = NetUtil.sCreateTexture2DColor(2, 2, 0.05f, 0.06f, 0.09f, 0.88f);
        GUI.DrawTexture(zone, dark);
        string[] tabs = "COMMANDS,CHARACTERS,CARDS,ANIMATIONS,EFFECTS".Split(',');
        GUIStyle style = GUI.skin.GetStyle("button");
        style.fontSize = (int)(unit / 56f);                 // "CHARACTERS" et "ANIMATIONS" ne tenaient pas
        for (int i = 0; i < 5; i++)
            if (Hit(0.01f + i * 0.138f, 0.01f, 0.134f, 0.055f, tabs[i], page == i)) { if (page != i) { Rest(); page = i; first = 0; note = ""; } return; }
        style.fontSize = (int)(unit / 46f);
        if (Hit(w - 0.27f, 0.01f, 0.125f, 0.055f, "HIDE", false)) { Hide(); return; }
        if (Hit(w - 0.14f, 0.01f, 0.13f, 0.055f, "CLOSE", false)) { Close(); return; }
        if (page == 0) Orders(); else if (page == 1) People(); else if (page == 2) Cards(); else if (page == 3) Moves(); else Effects();
        if (!low && note != null && note.Length > 0) Say(0.02f, 0.88f, 0.94f, 0.05f, note);
    }

    // --- Ordres des developpeurs ------------------------------------------------------------------

    static void Orders()
    {
        string[] all = ("Draw Card (gold):drawcard,Add Gem:addgem 1,All In:allin,End Turn:endturn,Swap Char:swapchar,Hurt (enemy to 1 HP):hurt,KO enemy:ko,"
            + "Nuke (KO all enemies):nuke,Nuke Me:nukeme,Heal Mine:healmychars,Heal Enemy:healenemychars,Hurt Mine (-10):damagemychars 10").Split(',');
        for (int i = 0; i < all.Length; i++)
        {
            string[] one = all[i].Split(':');
            if (Hit(0.02f + i % 3 * 0.317f, 0.09f + i / 3 * 0.1f, 0.307f, 0.09f, one[0], false)) Send(one[1], -1);
        }
        if (Hit(0.02f, 0.51f, 0.307f, 0.09f, "INFINITE TURN", endless)) { endless = !endless; note = endless ? "END TURN now gives you a new turn. The enemy never plays." : "The enemy plays again."; }
        if (Hit(0.337f, 0.51f, 0.307f, 0.09f, "INVINCIBLE ENEMY", safeFoe)) { safeFoe = !safeFoe; note = safeFoe ? "The enemy loses no more HP. KO, Nuke and Hurt have no effect." : ""; }
        if (Hit(0.654f, 0.51f, 0.307f, 0.09f, "INVINCIBLE ME", safeMe)) { safeMe = !safeMe; note = safeMe ? "You lose no more HP." : ""; }
        Say(0.02f, 0.64f, 0.94f, 0.05f, "The developers' own test panel, as it was left in the game:");
        if (Hit(0.02f, 0.69f, 0.46f, 0.08f, "OPEN THE ORIGINAL PANEL", false)) Original();
    }

    // --- Appeles par le jeu -------------------------------------------------------------------------

    // Fin d'un tour, dans ServerLogic.UpdateGame : a qui le suivant ?
    public static void NextTurn(PlaySystem.JobInfo job, NetworkGame.PlayerType next)
    {
        if (endless && Offline) next = Game.NetworkGameClient.GetMyPlayerType();
        job.SetSrcPlayerType(next);
    }

    // Points de vie perdus ou gagnes, dans ServerAgent.ChangeHealth. Le nombre de degats s'affiche quand meme.
    public static int Harm(ServerAgent who, int change)
    {
        if (change >= 0 || !safeFoe && !safeMe || who.Player == null || !Offline) return change;
        return (who.Player.PlayerType == Game.NetworkGameClient.GetMyPlayerType() ? safeMe : safeFoe) ? 0 : change;
    }

    // Le jeu ne montre qu'une cible d'attaque, la premiere : la mienne. Une attaque donnee passe devant.
    public static CardObject Attack(Transform place)
    {
        CardObject[] all = place.gameObject.GetComponentsInChildren<CardObject>();
        if (all.Length == 0) return null;
        if (!used || all.Length == 1) return all[0];
        CardObject pick = null;
        for (int i = all.Length - 1; i >= 0 && pick == null; i--)
            if (all[i].CardLayoutCtrl == null || !all[i].CardLayoutCtrl.m_queuedCards.Contains(all[i])) pick = all[i];
        if (pick == null) return all[0];
        for (int i = 0; i < all.Length; i++) if (all[i] != pick) all[i].Hide(true);
        return pick;
    }

    // Comme BattleMode.CardTestCardSelect.OnDealCard et ClientLogicAutoPlay. target : 0 a 5, ou -1 si l'ordre n'a pas de cible.
    static void Send(string command, int target)
    {
        GameInstance game = Game;
        if (!Fighting || !Offline) return;
        NetworkGame.PlayerType me = game.NetworkGameClient.GetMyPlayerType();
        if (command == "drawcard")          // cet ordre plante si la pioche est vide
        {
            ServerStateFrameInfo.PlayerData mine = game.ServerLogic.ServerStateFrameInfo.FindPlayerDataByPlayerType(me);
            if (mine == null || mine.CardDeckStateInfo.ActiveDeck.Count == 0) { note = "The deck is empty."; return; }
        }
        PlaySystem.JobInfo job = new PlaySystem.JobInfo(null);
        job.SetJobType(PlaySystem.JobType.DebugCheatCommand);
        job.SetJobRunMode(PlaySystem.JobRunMode.ClientCheckConditions);
        job.SetRestrictedPlayerType(me);
        job.SetRestrictedGlobalRoundCounter(game.ClientLogic.ClientStateFrameInfo.GetGlobalRoundCounter());
        job.SetPlayTicketString(game.NetworkGameClient.GetMostRecentPlayTicket());
        job.SetSrcPlayerType(me);
        if (target >= 0)
        {
            job.SetTgtPlayerType(Side(target));
            job.SetTgtCharacterType((CharacterType)Kind(target));
        }
        job.SetDebugCheatCommandString(command);
        game.ClientLogic.ClientPlaySystemManager.CreateJob(job);
        note = "Sent: " + command.Split(' ')[0];
    }

    // --- Personnages ------------------------------------------------------------------------------

    // 0 a 2 : les miens, 3 a 5 : ceux d'en face
    static NetworkGame.PlayerType Side(int n)
    {
        NetworkGame.PlayerType me = Game.NetworkGameClient.GetMyPlayerType();
        return n < 3 ? me : NetworkGame.sGetOppositePlayerType(me);
    }
    static int Kind(int n) { return (Side(n) == NetworkGame.PlayerType.PlayerA ? (int)CharacterType.PlayerACharacterOne : (int)CharacterType.PlayerBCharacterOne) + n % 3; }

    static string Name(CharacterDefinition d)
    {
        if (d == null) return "?";
        string key = d.characterlockey == null ? "" : d.characterlockey, name = LocalizationManager.Instance.GetLocalization(key);
        return name == key || string.IsNullOrEmpty(name) ? d.PrefabName : name;
    }

    // Peut se battre : une attaque, et un modele dans les fichiers. Sert aussi a la liste du panneau d'origine.
    public static bool Usable(string id)
    {
        CharacterDefinition d = DefinitionManager.Instance.GetDefinition<CharacterDefinition>(id);
        return d != null && d.attackValue != null && d.attackValue.Length > 0
            && Global.GameApplication.GAAssetBundleManager.m_bundleNamesWithVariant.ContainsKey(AssetBundlePaths.GetBundleName(d));
    }

    static void People()
    {
        ClientStateFrameInfo state = Game.ClientLogic.ClientStateFrameInfo;
        for (int i = 0; i < 6; i++)
        {
            ClientStateFrameInfo.CharacterData c = state.FindCharacterDataByPlayerTypeAndCharacterType(Side(i), (CharacterType)Kind(i));
            string text = c == null ? "-" : (i < 3 ? "MINE: " : "ENEMY: ") + Name(DefinitionManager.Instance.GetDefinition<CharacterDefinition>(c.CardInformation.CardDefId))
                + "\nHP " + (int)c.DisplayHp + "   RANK " + c.XPInfo.RankValue;
            if (Hit(0.02f + i % 3 * 0.317f, 0.08f + i / 3 * 0.085f, 0.307f, 0.078f, text, slot == i)) slot = i;
        }
        string[] all = "HP -100,HP -10,HP -1,HP +1,HP +10,HP +100,RANK -1,RANK +1".Split(',');
        for (int i = 0; i < all.Length; i++)
            if (Hit(0.02f + i * 0.118f, 0.26f, 0.114f, 0.06f, all[i], false)) Send((i < 6 ? "changehealth " : "changerank ") + int.Parse(all[i].Split(' ')[1].Replace("+", "")), slot);
        if (people == null)
        {
            people = new List<string>();
            List<string> ids = CharacterInventoryManager.Instance.GetAllCharacterIDs();
            for (int i = 0; i < ids.Count; i++) if (Usable(ids[i])) people.Add(Name(DefinitionManager.Instance.GetDefinition<CharacterDefinition>(ids[i])) + "|" + ids[i]);
            people.Sort();
            // les boss qui ont plusieurs formes portent le meme nom : les points de vie les distinguent
            for (int i = 0; i < people.Count; i++)
            {
                string[] one = people[i].Split('|');
                bool twin = i > 0 && people[i - 1].StartsWith(one[0] + " (") || i + 1 < people.Count && people[i + 1].StartsWith(one[0] + "|");
                if (twin) people[i] = one[0] + " (HP " + DefinitionManager.Instance.GetDefinition<CharacterDefinition>(one[1]).base_max_hp[0] + ")|" + one[1];
            }
        }
        string pick = Choose(people, 3, 8, 0.34f, false);
        if (pick != null) Send("changechar " + pick, slot);
    }

    // Une liste par pages. Rend l'identifiant touche.
    static string Choose(List<string> list, int columns, int lines, float y, bool letters)
    {
        int size = columns * lines;
        string pick = null;
        float w = 0.95f / columns;
        for (int i = 0; i < size && first + i < list.Count; i++)
        {
            string[] one = list[first + i].Split('|');
            if (Hit(0.02f + i % columns * w, y + i / columns * 0.057f, w - 0.008f, 0.052f, one[0], false)) pick = one[1];
        }
        y += lines * 0.057f + 0.008f;
        if (Hit(0.02f, y, 0.13f, 0.06f, "< PREV", false)) first = first - size < 0 ? (list.Count - 1) / size * size : first - size;
        if (Hit(0.16f, y, 0.13f, 0.06f, "NEXT >", false)) first = first + size >= list.Count ? 0 : first + size;
        Say(0.31f, y + 0.012f, 0.3f, 0.05f, (first / size + 1) + " / " + ((list.Count - 1) / size + 1));
        if (letters && Hit(0.45f, y, 0.2f, 0.06f, "NEXT LETTER", false))
        {
            int i = first;
            while (i < list.Count && list[i][0] == list[first][0]) i++;
            first = i >= list.Count ? 0 : i;
        }
        return pick;
    }

    // --- Cartes ----------------------------------------------------------------------------------

    static void Cards()
    {
        if (group == 3)
        {
            ClientStateFrameInfo.CharacterData now = Game.ClientLogic.ClientStateFrameInfo.FindCurrentCharacterDataForPlayerByPlayerType(Side(foe ? 3 : 0));
            string who = now == null ? "" : now.CardInformation.CardDefId;
            if (who != owner) { deck = null; first = 0; }               // il a change de place : ses cartes a lui
            owner = who;
        }
        if (deck == null)
        {
            deck = new List<string>();
            List<string> ids = group == 2 ? new List<string>(Unused().Split(',')) : group == 4 ? (LocalMods.Cards ?? new List<string>()) : DefinitionManager.Instance.GetDefinitionIDList<CardDefinition>(true);
            for (int i = 0; i < ids.Count; i++)
            {
                if ((group == 2 || group == 4) && !DefinitionManager.Instance.HasDefinition<CardDefinition>(ids[i])) continue;
                CardDefinition d = DefinitionManager.Instance.GetDefinition<CardDefinition>(ids[i]);
                if (d == null || string.IsNullOrEmpty(d.CardName)) continue;
                if (group == 3 && (d.LimitedToCharacter == null || !d.LimitedToCharacter.Contains(owner))) continue;
                if (group == 1 && d.CardType != CardTypes.BasicAttack && d.CardType != CardTypes.SpecialAttack) continue;
                string name = LocalizationManager.Instance.GetLocalization(d.CardName);
                if (string.IsNullOrEmpty(name) || name == d.CardName) name = d.CardName.Replace("_name", "");       // pas de texte connu
                else if (group != 3 && d.LimitedToCharacter != null && d.LimitedToCharacter.Count > 0 && DefinitionManager.Instance.HasDefinition<CharacterDefinition>(d.LimitedToCharacter[0]))
                    name = name + " (" + Name(DefinitionManager.Instance.GetDefinition<CharacterDefinition>(d.LimitedToCharacter[0])) + ")";
                if (group == 3) name = name + (d.CardType == CardTypes.BasicAttack ? " (ATTACK)" : d.CardType == CardTypes.SpecialAttack ? " (ABILITY)" : " (" + d.GemCost + ")");
                deck.Add(name.Replace("|", " ") + "|" + ids[i]);
            }
            deck.Sort();
        }
        if (Hit(0.02f, 0.08f, 0.3f, 0.055f, "GIVE TO ME", !foe)) foe = false;
        if (Hit(0.33f, 0.08f, 0.3f, 0.055f, "GIVE TO THE ENEMY", foe)) foe = true;
        string[] groups = "THIS CHARACTER,ALL THE CARDS,ATTACKS,UNUSED,MY MODS".Split(',');
        for (int k = 0; k < 5; k++)
        {
            int i = k == 0 ? 3 : k == 4 ? 4 : k - 1;
            if (Hit(0.02f + k * 0.19f, 0.14f, 0.185f, 0.055f, groups[k], group == i)) { if (group != i) { group = i; deck = null; first = 0; } return; }
        }
        if (group == 4 && deck.Count == 0) { Say(0.02f, 0.23f, 0.95f, 0.05f, "No card here. Add the .zip of a card in MODS, and turn it on."); return; }
        string pick = Choose(deck, 2, 10, 0.21f, group < 2);
        if (pick != null) Send((foe ? "givethem " : "gimme ") + pick, -1);
    }

    // Cartes qu'aucune mission, aucun deck, aucun personnage du jeu et aucune ligne de code n'utilise.
    static string Unused()
    {
        return "30cb0a9e-f2c3-4c25-a308-9c6c00cb79fd,cf33c5c2-1995-406b-adc5-47f877d8b933,9980a327-5573-414b-8e69-d1b713b27d2f,"
            + "247211b8-0731-493c-b82b-e9a1530d25dee,636db9d9-e145-4e5e-9ccf-1eb91ce56a79,ed33c7f6-fcc2-4e5c-80f3-4cacb96ba970,"
            + "ef74ec3c-9126-41ae-9979-c89b77fb38be,309d87c6-7f36-45ad-82c9-617410f4e09e,39e01a10-6cdc-45f7-80f3-b10220af82ad,"
            + "56ac4f3e-b4e5-45cb-bb8a-3c4963003f7d,dcb26e02-f9a0-4157-a0a9-b4831279e802,1a3000d9-5020-4423-a37f-7eaa4ba1876f,"
            + "ab1ded04-b11f-42ac-88aa-f26ef7410056,7f422ea5-3a69-4275-bcc7-2aadaf3337da";
    }

    // --- Animations -------------------------------------------------------------------------------

    static CharacterBase Actor(bool enemy)
    {
        ClientStateFrameInfo.CharacterData c = Game.ClientLogic.ClientStateFrameInfo.FindCurrentCharacterDataForPlayerByPlayerType(Side(enemy ? 3 : 0));
        return c == null ? null : c.CharacterBaseOrNull;
    }

    static void Moves()
    {
        // les noms et les reglages de AnimTestCharacter
        string[] all = ("Intro:play:Prepare,Touch Reaction:bool:tapped,Victory:trigger:Victory,Rank Up:trigger:RankUp,Knocked Out:DisabledType:1,Revive:revive:0,"
            + "Swap Out:Swap:1,Swap In:swapin:2,Normal Hit:ReactType:1,Medium React:ReactType:2,Heavy Hit:ReactType:3,Positive React:ReactType:4,Negative React:ReactType:5,"
            + "Basic Attack:CastType:10,Portal Cast:CastType:1,Self Cast:CastType:8,Spell 1:CastType:2,Spell 2:CastType:3,Spell 3:CastType:4,Spell 4:CastType:5,"
            + "Spell 5:CastType:6,Spell 6:CastType:7,Spell 7:CastType:9").Split(',');
        Target();
        for (int i = 0; i < all.Length; i++)
        {
            string[] one = all[i].Split(':');
            if (Hit(0.01f + i % 8 * 0.18f, 0.075f + i / 8 * 0.06f, 0.176f, 0.055f, one[0], false)) Animate(one[1], one[2]);
        }
    }

    static void Target()
    {
        if (Hit(0.71f, 0.01f, 0.13f, 0.055f, "MINE", !foe)) foe = false;
        if (Hit(0.845f, 0.01f, 0.13f, 0.055f, "ENEMY", foe)) foe = true;
        if (FreeCam != null && Hit(0.99f, 0.01f, 0.14f, 0.055f, on ? "STOP CAM" : "FREE CAM", on)) FreeCam();
        if (note != null && note.Length > 0) Say(0.01f, -0.05f, 1.4f, 0.05f, note);
    }

    static void Animate(string how, string what)
    {
        CharacterBase who = Actor(foe);
        Animator a = who == null ? null : who.GetAnimator();
        if (a == null || a.runtimeAnimatorController == null) { note = "No animations on this character."; return; }
        note = "";
        acted = true;
        if (how == "play") { a.Play(what, 0, 0f); Neutral(a); return; }
        if (how == "revive")
        {
            if (!a.GetCurrentAnimatorStateInfo(0).IsName("GenericKnockedOut")) a.Play("GenericKnockedOut", 0, 0f);
            a.SetInteger("DisabledType", 0);
            return;
        }
        if (how == "swapin")
        {
            if (!a.GetCurrentAnimatorStateInfo(0).IsName("SwapOut")) a.Play("SwapOut", 0, 0f);
            a.SetInteger("Swap", 2);
            return;
        }
        if (!a.GetCurrentAnimatorStateInfo(0).IsName("Idle")) { a.Play("Idle", 0, 0f); Neutral(a); }
        if (how == "bool") a.SetBool(what, true);
        else if (how == "trigger") a.SetTrigger(what);
        else a.SetInteger(how, int.Parse(what));
    }

    static void Neutral(Animator a)
    {
        a.SetInteger("DisabledType", 0);
        a.SetInteger("Swap", 0);
        a.SetInteger("ReactType", 0);
        a.SetInteger("CastType", 0);
    }

    // En quittant l'onglet : plus d'effet, et les deux personnages debout, pour que le combat reprenne normalement.
    static void Rest()
    {
        if (shown != null) UnityEngine.Object.Destroy(shown);
        shown = null;
        if (!acted) return;
        acted = false;
        for (int i = 0; i < 2; i++)
        {
            CharacterBase who = Actor(i == 1);
            Animator a = who == null ? null : who.GetAnimator();
            if (a == null || a.runtimeAnimatorController == null || a.GetCurrentAnimatorStateInfo(0).IsName("Idle")) continue;
            Neutral(a);
            a.Play("Idle", 0, 0f);
        }
    }

    // --- Effets ----------------------------------------------------------------------------------

    static void Effects()
    {
        if (effects == null)
        {
            effects = new List<string>();
            for (int i = 0; i < UnusedParts + (every ? UsedParts : 0); i++) effects.AddRange(EffectNames(i).Split('|'));
            effects.Sort();
            effect = 0;
        }
        Target();
        int before = effect;
        if (Hit(0.01f, 0.08f, 0.12f, 0.065f, "<< 10", false)) effect -= 10;
        if (Hit(0.135f, 0.08f, 0.16f, 0.065f, "< PREV", false)) effect -= 1;
        if (Hit(1.165f, 0.08f, 0.16f, 0.065f, "NEXT >", false)) effect += 1;
        if (Hit(1.33f, 0.08f, 0.12f, 0.065f, "10 >>", false)) effect += 10;
        effect = (effect + effects.Count) % effects.Count;
        if (Hit(0.3f, 0.08f, 0.86f, 0.065f, effects[effect] + "   (" + (effect + 1) + " / " + effects.Count + ")   PLAY", false) || effect != before) Spawn(effects[effect]);
        if (Hit(0.01f, 0.16f, 0.47f, 0.06f, "NO USE FOUND IN THE GAME", !every) && every) { every = false; effects = null; return; }
        if (Hit(0.49f, 0.16f, 0.47f, 0.06f, "ALL THE EFFECTS", every) && !every) { every = true; effects = null; }
    }

    static void Spawn(string name)
    {
        if (shown != null) UnityEngine.Object.Destroy(shown);
        shown = null;
        note = "";
        CharacterBase who = Actor(foe);
        if (who == null) return;
        GameObject model = Global.GameApplication.GAAssetBundleManager.LoadAsset<GameObject>("battlemode/vfx.sab", name);
        if (model == null) { note = name + ": not in the files."; return; }
        try { shown = BattleModeUtil.sPlayVFX(who.transform, model, "VFXParent"); }
        catch (Exception e) { Debug.LogException(e); note = name + ": cannot be played here."; }
    }

    // --- Panneau d'origine ------------------------------------------------------------------------

    static void Original()
    {
        note = "";
        if (original == null) original = Find();
        if (original == null) return;
        open = small = false;
        Block();
        original.SetActive(true);
    }

    static GameObject Find()
    {
        CardTestPanel test = null;
        UICamera[] cameras = UnityEngine.Object.FindObjectsOfType<UICamera>();
        for (int i = 0; i < cameras.Length && test == null; i++)
        {
            CardTestPanel[] found = cameras[i].transform.root.gameObject.GetComponentsInChildren<CardTestPanel>(true);
            if (found.Length > 0) test = found[0];
        }
        GameObject root = test == null ? null : test.gameObject;
        if (root == null)
        {
            CardTestHelper helper = UnityEngine.Object.FindObjectOfType(typeof(CardTestHelper)) as CardTestHelper;
            if (helper != null && helper.m_cardTestRoot != null) root = helper.m_cardTestRoot.gameObject;
            else note = helper == null ? "Original panel: not found in this scene." : "Original panel: its link is empty in this version.";
        }
        if (root == null) return null;
        // Il n'a pas de bouton pour se fermer : une copie de "Deal Card", entre les deux listes, sous END TURN.
        try
        {
            UIButton[] buttons = root.GetComponentsInChildren<UIButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                if (buttons[i].gameObject.name != "DealCardButton") continue;
                Transform a = buttons[i].transform;
                GameObject made = UnityEngine.Object.Instantiate(buttons[i].gameObject) as GameObject;
                made.name = "CloseButton";
                Transform t = made.transform;
                t.parent = a.parent;
                t.localRotation = a.localRotation;
                t.localScale = a.localScale;
                Detach(made);
                t.localPosition = a.parent.InverseTransformPoint(root.transform.TransformPoint(new Vector3(0f, 455f, 0f)));
                UILabel text = made.GetComponent<UILabel>();
                if (text != null) { text.autoResizeBoxCollider = false; text.text = "Close"; }
                UIButton button = made.GetComponent<UIButton>();
                button.onClick.Clear();
                EventDelegate.Add(button.onClick, new EventDelegate.Callback(Leave));
                break;
            }
            // "Characters Invincible" : son code a ete vide avant la sortie du jeu, il ne ferait rien
            if (test != null && test.m_invincibleToggle != null) test.m_invincibleToggle.gameObject.SetActive(false);
        }
        catch (Exception e) { Debug.LogException(e); }
        return root;
    }

    static void Leave() { if (original != null) original.SetActive(false); }
}
