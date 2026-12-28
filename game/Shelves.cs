// Collection : un onglet par element en plus (look=... dans "mods/cards", voir Looks.cs), apres les dix du jeu.
// Le jeu range toujours ces cartes avec leur vrai element. Seules les listes affichees changent : les Skylanders d'un element en plus
// passent a la fin de la page SKYLANDERS, regroupes, et les cartes reservees a ces Skylanders vont dans leur onglet.
// Sans carte ajoutee, les listes et les onglets du jeu ne changent pas.
using System;
using System.Collections.Generic;
using UnityEngine;

public static class LocalShelves
{
    const int First = 10;                                              // le jeu a les onglets 0 (Skylanders) a 9
    static List<string> tabs;                     // onglet 10, 11... -> element montre
    static Dictionary<string, int> cards;      // carte -> 0, 1...
    static Dictionary<string, int> heroes;     // personnage -> 0, 1...
    static object cardsFrom, newsFrom;                                 // le jeu redemande la meme liste plusieurs fois par image
    static int cardsFrame, newsFrame, cardsCount, newsCount;
    static List<List<CardCollectionManager.CardDetails>> cardsMade;
    static List<List<string>> newsMade;

    // Appele une fois les cartes ajoutees.
    public static void Sort(Dictionary<string, DefinitionBase> all)
    {
        tabs = new List<string>();
        cards = new Dictionary<string, int>();
        heroes = new Dictionary<string, int>();
        cardsFrom = newsFrom = null;
        List<string> found = new List<string>();
        foreach (DefinitionBase one in all.Values)
        {
            if (!(one is CharacterDefinition)) continue;
            string look = LocalLooks.Of(one.Id);
            if (look != null && !found.Contains(look)) found.Add(look);
        }
        if (found.Count == 0) return;
        found.Sort(string.CompareOrdinal);
        foreach (DefinitionBase one in all.Values)
        {
            if (one is CharacterDefinition)
            {
                string look = LocalLooks.Of(one.Id);
                if (look != null) heroes[one.Id] = found.IndexOf(look);
                continue;
            }
            CardDefinition card = one as CardDefinition;
            if (card == null || card.LimitedToCharacter == null || card.LimitedToCharacter.Count != 1) continue;
            string his = LocalLooks.Of(card.LimitedToCharacter[0]);
            if (his != null) cards[card.Id] = found.IndexOf(his);
        }
        tabs.AddRange(found);
    }

    static int Extra { get { return tabs == null ? 0 : tabs.Count; } }

    public static int Count(int normal) { return normal + Extra; }

    // Les cartes montrees, onglet par onglet.
    public static List<List<CardCollectionManager.CardDetails>> Cards(List<List<CardCollectionManager.CardDetails>> all)
    {
        if (Extra == 0 || all == null || all.Count != First) return all;
        int count = 0;
        for (int i = 0; i < all.Count; i++) count += all[i].Count;
        if (cardsFrom == all && cardsFrame == Time.frameCount && cardsCount == count) return cardsMade;
        List<List<CardCollectionManager.CardDetails>> made = new List<List<CardCollectionManager.CardDetails>>();
        for (int i = 0; i < First + Extra; i++) made.Add(new List<CardCollectionManager.CardDetails>());
        List<List<CardCollectionManager.CardDetails>> last = new List<List<CardCollectionManager.CardDetails>>();
        for (int i = 0; i < Extra; i++) last.Add(new List<CardCollectionManager.CardDetails>());
        for (int i = 0; i < First; i++)
            for (int j = 0; j < all[i].Count; j++)
            {
                CardCollectionManager.CardDetails card = all[i][j];
                int own;
                if (i == 0) (heroes.TryGetValue(card.m_definitionID, out own) ? last[own] : made[0]).Add(card);
                else made[cards.TryGetValue(card.m_definitionID, out own) ? First + own : i].Add(card);
            }
        for (int i = 0; i < last.Count; i++) made[0].AddRange(last[i]);
        cardsFrom = all;
        cardsFrame = Time.frameCount;
        cardsCount = count;
        cardsMade = made;
        return made;
    }

    // Les nouvelles cartes, pour les pastilles rouges.
    public static List<List<string>> News(List<List<string>> all)
    {
        if (Extra == 0 || all == null || all.Count != First) return all;
        int count = 0;
        for (int i = 0; i < all.Count; i++) count += all[i].Count;
        if (newsFrom == all && newsFrame == Time.frameCount && newsCount == count) return newsMade;
        List<List<string>> made = new List<List<string>>();
        for (int i = 0; i < First + Extra; i++) made.Add(new List<string>());
        for (int i = 0; i < First; i++)
            for (int j = 0; j < all[i].Count; j++)
            {
                int own;
                made[i > 0 && cards.TryGetValue(all[i][j], out own) ? First + own : i].Add(all[i][j]);
            }
        newsFrom = all;
        newsFrame = Time.frameCount;
        newsCount = count;
        newsMade = made;
        return made;
    }

    // Un onglet vient d'etre prepare par le jeu, qui ne connait pas son icone et l'a cachee.
    public static void Tab(CardCollectionCategoryTab tab)
    {
        try
        {
            int own = (int)tab.categoryType - First;
            if (own < 0 || own >= Extra || tab.categoryIcon == null) return;
            tab.gameObject.name = "Tab9" + (First + own);              // la grille range par nom : apres "Tab9"
            tab.categoryIconString = "look_";                          // une image qui n'existe pas : la notre la remplace
            Draw(tab.categoryIcon, tabs[own], "look_deselected");
            Highlight(tab, false);
            UIGrid grid = tab.ccManager == null ? null : tab.ccManager.categoryTabGrid;
            if (grid != null && grid.maxPerLine > 0 && grid.maxPerLine < First + Extra) grid.maxPerLine = First + Extra;
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    public static void Highlight(CardCollectionCategoryTab tab, bool on)
    {
        if ((int)tab.categoryType < First || tab.categoryIcon == null) return;
        UITexture mine = Mine(tab.categoryIcon);
        if (mine == null) return;
        mine.color = on ? Color.white : new Color(0.56f, 0.66f, 0.82f);     // le bleu gris des autres onglets
        mine.depth = tab.categoryIcon.depth;
    }

    // Telephone : la liste des onglets est une fenetre a part.
    public static void PhoneTabs(CardCollectionPhoneTabManager phone)
    {
        try
        {
            for (int own = 0; own < Extra; own++)
            {
                GameObject made = (GameObject)UnityEngine.Object.Instantiate(phone.tabPrefab.gameObject);
                CardCollectionPhoneTab tab = made.GetComponent<CardCollectionPhoneTab>();
                made.SetActive(true);
                made.name = "Tab_9" + (First + own);
                made.transform.parent = phone.tabGrid.transform;
                made.transform.localPosition = Vector3.zero;
                made.transform.localScale = Vector3.one;
                tab.InitTab((CardCollectionCategoryTab.TabType)(First + own), phone, phone.manager);
                if (tab.categoryIcon != null) Draw(tab.categoryIcon, tabs[own], "look_");
                phone.tabs.Add(tab);
            }
            if (Extra > 0) phone.tabGrid.Reposition();
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    // Telephone : l'icone de l'onglet ouvert.
    public static void PhoneActive(CardCollectionPhoneTabManager phone, int type)
    {
        try
        {
            if (phone.currentTabItemSprite == null) return;
            int own = type - First;
            if (own >= 0 && own < Extra) { Draw(phone.currentTabItemSprite, tabs[own], "look_"); return; }
            UITexture mine = Mine(phone.currentTabItemSprite);
            if (mine != null) mine.gameObject.SetActive(false);
        }
        catch (Exception e) { Debug.LogException(e); }
    }

    static UITexture Mine(UISprite icon)
    {
        Transform t = icon.transform.Find("look");
        return t == null ? null : t.GetComponent<UITexture>();
    }

    // Le symbole de l'element, pose sur l'icone du jeu : elle reste en place, vide, et la notre suit ses mouvements.
    static void Draw(UISprite icon, string look, string empty)
    {
        Texture2D image = LocalLooks.Image(look + "_tab");                   // avec une ombre, comme les icones voisines
        if (image == null) image = LocalLooks.Image(look + "_icon");
        icon.gameObject.SetActive(true);
        icon.spriteName = empty;
        UITexture mine = Mine(icon);
        if (mine == null)
        {
            GameObject room = new GameObject("look");
            room.layer = icon.gameObject.layer;
            room.transform.parent = icon.transform;
            room.transform.localRotation = Quaternion.identity;
            room.transform.localScale = Vector3.one;
            mine = room.AddComponent<UITexture>();
            if (icon.material != null) mine.shader = icon.material.shader;
        }
        int side = Mathf.RoundToInt(Mathf.Min(icon.width, icon.height) * 1.12f);     // aussi grand que les symboles du jeu
        mine.gameObject.SetActive(true);
        mine.mainTexture = image;
        mine.width = side;
        mine.height = side;
        mine.depth = icon.depth;
        Vector2 middle = icon.pivotOffset;                             // le milieu de l'icone, ou que soit son point d'attache
        mine.transform.localPosition = new Vector3((0.5f - middle.x) * icon.width, (0.5f - middle.y) * icon.height + side * 0.02f, 0f);
    }
}
