# BattleREcast

Skylanders Battlecast (Android, 2016) stopped working when its servers closed. BattleREcast brings **version 1.4.1187** back with a small server, inside the game itself or on your own PC, and with **real player vs player matches**.

**As faithful to the original as possible.** The cards, characters, statistics, missions and pictures are those of the game. The original server was lost, so part of what it sent had to be rebuilt, such as the odds in packs, some prices and the daily quests. [Here is the full list](#what-is-original-and-what-is-rebuilt), with everything that was added.

**Why some texts are missing.** The game did not contain its own texts. It downloaded them from the server each time it started, and kept no copy. When the server closed, they were lost, probably for good. 1,889 of 3,439 have been recovered so far. The others show their internal name, such as `friends_status_offline`: nothing is invented to fill the gap. An old video or screenshot of the game can bring one back.

**No game file is included.** You need your own copy of the original game: the 1.4.1187 APK and its OBB file. Please do not ask for them here.

*Version française plus bas.*

<img src="images/main-menu.jpg" width="100%" alt="Main menu of the game">

## New in 1.18.1: mods

- **Mods**: add Skylanders, cards, stages, music, story realms or changes to the game from a `.zip`, without building a new APK. Each one can be turned on or off. Without mods, the game is the original one. See [Your own files](#your-own-files)
- **Mods with code**: a mod can change more than 10,000 functions of the game
- **[Ready-made mods](mod-examples)**: free camera, [`Showcase_cam.zip`](mod-examples/Showcase_cam.zip) (a camera that turns around your Skylander and films the attacks: **SHOWCASE** in the Settings window during a battle), music button, FPS counter, stage gallery and a new card
- **The free camera is now a mod**: add [`Free_cam.zip`](mod-examples/Free_cam.zip) to get it back

Confirmed in BlueStacks 5. This version has not been tried on a phone yet: reports are welcome, and 1.5.2 stays available in the Releases.

## New in 1.5.2

- **Random colours repaired**: on some phones and PCs, the wings of Whirlwind and some weapons, such as the knives of Stealth Elf, were covered with random colours. The original game read a colour that it never set. The builder now sets it

## New in 1.5.1

- **Multiplayer fixed**: a challenge sent to a friend is no longer cancelled after 30 seconds once it is accepted. You have time to choose your team
- **The full collection**: with **unlock all**, the collection shows every character and card, with the enemies, the bosses, the relics and **the 32 cards that never came out**
- **Relief repaired** on some characters (Eruptor, Stealth Elf, Hex...). It is a box in the builder: untick it to keep the original look
- **More texts recovered**: enemy cards, never released cards, card keywords and online messages. None of them is invented

<img src="images/never-released-cards.jpg" width="100%" alt="Five of the 32 cards that never came out">

<details><summary>See the 32 cards</summary>

<img src="images/never-released-all.jpg" width="100%" alt="The 32 cards that never came out">

</details>

The makers of the game did not finish all of them: about a third have an effect, an animation or an icon missing, and Volatile Arc does nothing. Two still have no known text, Chain Reaction and Dragon's Secret.

## What works

- Story mode, versus against the computer, collection, decks, packs, daily spin, quests, featured cards, shop
- **On a phone without a PC**: the server is inside the game
- **Multiplayer**: two people, on the same network or far apart, play a real versus match. Wins, XP and quests count for both
- **Free Play**: a battle against the computer where you choose the stage, the music, the enemies and their level. Tap the right or the left half of STAGE and MUSIC for the next or the previous one: the stage is shown on the picture. The mod [`Stage_gallery.zip`](mod-examples/Stage_gallery.zip) shows them all on full pages instead, and [`Stage_photos.zip`](mod-examples/Stage_photos.zip) takes the pictures of the 10 stages of the game, without the characters, during your next battle
- **All the characters**: with **unlock all**, the enemies and the bosses can be in your team too, and the collection shows them with every card, even the ones that were never given out
- **Missing relief repaired**: a shader of the original game never compiled, so the relief of some characters (Eruptor, Stealth Elf, Hex...) was in the files but never shown. `BattlecastBuilder.exe` repairs it with the game's own code and textures. Untick the box in the builder to keep the graphics exactly as they were
- **HD graphics** and **the real Kaos**, if you also have the iPad version of the game (see below)
- Coins are free. The game can no longer start a real payment
- Up to 240 fps, set in the game
- Card scanning, with your own free Vuforia key
- Automatic backups of your save

## Screenshots

<img src="images/characters.jpg" width="100%" alt="Choice of the team, with the enemies and bosses">

<img src="images/story.jpg" width="49%" alt="Story mode: the map of the realms"> <img src="images/free-play.jpg" width="49%" alt="Free Play in the choice of the game mode">
<img src="images/collection.jpg" width="49%" alt="Collection of cards, with unlock all"> <img src="images/packs.jpg" width="49%" alt="Cards from a pack">
<img src="images/shop.jpg" width="49%" alt="Shop: featured cards"> <img src="images/spin.jpg" width="49%" alt="Daily spin">
<img src="images/quests.jpg" width="49%" alt="Daily quests"> <img src="images/challenge.jpg" width="49%" alt="Challenge sent to a friend">
<img src="images/settings.jpg" width="49%" alt="Settings window with MAX FPS: 240"> <img src="images/free-cam.jpg" width="49%" alt="Free camera above the Air stage">
<img src="images/debug-menu.jpg" width="49%" alt="The developers' debug menu during a battle"> <img src="images/debug-effects.jpg" width="49%" alt="DEBUG CHEATS: the effects viewer">

Taken in BlueStacks 5, most of them with the HD graphics from the iPad version. Names such as `friend_challenge_timer` are texts that had not been found yet when these were taken.

## Install (Android phone or BlueStacks 5)

The same APK works for both. The server is inside the game: nothing else to run.

1. On a Windows PC, download `BattlecastBuilder.exe` from the **Releases** page of this project and open it. There is nothing to install. Windows may warn that it does not know the program: choose **More info**, then **Run anyway**.
2. Choose your original APK and its OBB file (`main.1187.com.activision.skylanders.battlecast.sl.obb`), then press **Build**. If your copy of the game is a single `.xapk` file, choose only that: it contains both.
3. If the original game is installed, uninstall it first: the new one is signed with another key.
4. Install the new `Battlecast.apk` (about 580 MB, more with the iPad version):
   - **Phone:** copy it to the phone and open it. If Play Protect complains, choose **More details**, then **Install anyway**.
   - **BlueStacks:** drag it into the BlueStacks window. It is a large file: if BlueStacks says that something is not responding, choose **Wait**.

The PC is only needed to build the file. After that, the game runs everything by itself. Without the OBB file, the APK is small and asks for it at the first start.

If you would rather not run an .exe, or are not on Windows: put the APK and the OBB in this project's folder and run `build_phone_apk.bat`, or `python patch_apk.py --phone`. The result is the same, named `Battlecast-phone.apk`. The script does not read `.xapk` files: rename yours to `.zip` and take the APK and the OBB out of it.

- To update the game later, build the new version with the same .exe on the same PC, then install it over the old one. Your save stays.
- Android 5 or newer. The game is 32-bit only: some recent phones cannot run it.
- Your save is inside the game. To move it to another device, use **Copy my save** and **Use a save file** in MORE OPTIONS.
- Uninstalling the game deletes the save.
- Confirmed on a Samsung Galaxy S10 (story and online). Also runs in BlueStacks 5. Reports from other devices are welcome.
- Your signing key is created at the first build. Keep it, or you will not be able to update the game without uninstalling it. The .exe puts it in `%APPDATA%\Battlecast Builder`, the script puts it next to itself (`signing-key.p12`).

### HD graphics from the iPad version (optional)

The Android version has smaller pictures and simplified battle stages, and the model of the real Kaos is missing from it: his hologram stays at the end of the last mission. The iPad version has all of this.

<img src="images/comparison.jpg" width="100%" alt="The same battle with the Android graphics and with the iPad graphics">

<img src="images/kaos.jpg" width="100%" alt="The real Kaos in a battle">

If you have your own copy of the **iPad version 1.4.3673** (`.ipa` file), choose it in the third box of `BattlecastBuilder.exe`. The builder converts its graphics for Android on your PC:

- the 10 battle stages as they are on iPad, with real shadows and more objects
- larger pictures for the characters, cards, menus and effects, only where the iPad's are better
- the real Kaos, in the last mission and as a playable character with **unlock all**

The conversion takes a few minutes. The new APK is about 750 MB, and the game needs about 3 GB of free space on the device. The stages are heavier to draw, so an old phone can be slower with them. Confirmed in BlueStacks 5, not yet on a phone: reports are welcome.

This only works with the .exe, for the version with the server inside the game. As with the rest, please do not ask for the file here.

## Your own files

### Add a mod

The game and the mods are separate: a new mod never needs a new APK, and without mods the game is the original one.

1. Open the mods screen: **MODS** in the game's settings, or **Mods** while the game starts
2. Tap **Add a mod**. The mods already on the device, for example in Downloads, are listed there: tap **Add** next to one. **Browse files** and **Another app** look elsewhere. On BlueStacks, **Import from Windows** opens its Media Manager to take a `.zip` from the PC
3. Tap **Play**

The menu shows one kind at a time: Skylanders, single cards, stages, music, realms, game changes. A `.zip` with several characters, stages or cards becomes one mod for each of them. Each mod can be turned off or deleted there. **Use mods** turns them all off at once. When two mods hold the same file, the last one turned on is used, and the other one comes back when it is turned off.

**Files you copied by hand before** are still used. **Sort into mods** turns them into one mod per character, stage, card and realm, plus one for the music. No file is moved or lost.

### Make a mod

A mod is a `.zip` with one or more of the folders `cards`, `battlemode`, `sounds`, `music`, `stages`, `realms` and `code`, described below. Add a `mod.txt` next to them:

```
name=My mod
author=Me
version=1.0
about=One line about it
```

A picture named `mod.png` next to it is shown on the mod's card. Without it, the picture of the character is used.

A `.zip` with the same `name` replaces the older version. Only data files are taken: `.txt .json .card .buff .csv .png .jpg .wav .ogg .mp3 .slq .shq .sab .unity3d .bin`, and `.dll` in `code` only.

### Make a mod with code

A mod can also change how the game works. Put a .NET 3.5 library in `code/<name>.dll`, compiled in C# with the `Assembly-CSharp.dll` and `UnityEngine.dll` of your own APK (`assets/bin/Data/Managed`). The game looks for a public class named `Mod` in it, and calls the methods you wrote among these:

| Method (`public static`) | When |
|---|---|
| `void Start()` | Once, when the game starts |
| `void Frame()` | On every frame |
| `void Level(string scene)` | A scene has been loaded |
| `void Settings(SettingsPanel panel)` | The settings open. `LocalMusic.Add(panel, name, text, action)` adds a button |
| `bool Music(AudioManager manager, string name, float volume)` | A music is about to start. Return `true` for silence |
| `void Draw()` | To draw with Unity's `GUI`, several times per frame |
| `bool Back()` | The back button. Return `true` if the mod used it |
| `bool Choose(int setting)` | Free Play, a tap on STAGE (`0`) or MUSIC (`1`). Return `true` if the mod shows the choices itself |

From there, all the classes and objects of the game can be used. Errors are written in the Android log with the word `MODCODE`. A full example is in [`mod-examples/music_button`](mod-examples/music_button), ready to add with [`Music_button.zip`](mod-examples/Music_button.zip). [`free_cam`](mod-examples/free_cam) and [`stage_gallery`](mod-examples/stage_gallery) are larger ones.

Code can also add new actions for cards. [`mod-examples/health_swap`](mod-examples/health_swap) adds `SwapHealth` to the list of the game (`Damage`, `Heal`, `DrawCards`...) and a card that uses it. Both are in [`Health_Swap.zip`](mod-examples/Health_Swap.zip). Against a friend, both players need the same mod. For this, compile with the `Assembly-CSharp.dll` of the APK made by the builder.

#### Change any function of the game

More than 10,000 functions of the game have a door: a mod can step in before them, change what they receive, replace them, or change their result.

```csharp
public static void Start()
{
    LocalDoors.On(typeof(ServerAgent), "ChangeHpValue", new Converter<object[], object>(Hit));
}

static object Hit(object[] a)              // a[0]: the object (except for a static function), then its arguments
{
    int change = (int)a[1];
    if (change < 0) a[1] = change * 2;     // change an argument
    return LocalDoors.Go;                  // the function of the game goes on
}
```

Return anything else than `LocalDoors.Go` to replace the function: it is its result (`null` if it has none). `LocalDoors.Original(a)` runs the one of the game and returns its result. This example is in [`Double_damage.zip`](mod-examples/Double_damage.zip). [`Show_FPS.zip`](mod-examples/Show_FPS.zip) shows whether a mod slows the game down. Constructors, very small functions, generic ones and those with `ref` or `out` have no door.

A mod with code is always added turned off, and the game warns before turning it on: only use code from people you trust.

### What the folders hold

The game looks in its `mods` folder first (`Android/data/com.activision.skylanders.battlecast.sl/files/mods`). Installing another version does not touch it.

- **Other models:** use the same path as in the game, for example `mods/battlemode/characters/spyro.slq`.
- **Extra cards:** one text file per card in `mods/cards`. The card is a copy of a character of the game (same health, attacks and cards), with its own name and its own model:

  ```
  copy=676b2e66-aded-4232-8919-deb8ec0ad8fb
  id=52480001-676b-4232-8919-deb8ec0ad8fb
  key=snap_shot_rh_name
  name=SNAP SHOT (RH)
  prefab=SnapShotRH
  ```

  You can also add any of these lines:

  | Line | What it does |
  |---|---|
  | `element=UNDEAD` | Another element (AIR, EARTH, FIRE, LIFE, MAGIC, TECH, UNDEAD, WATER) |
  | `look=dark` + `lookcolor=74,54,158` | Show another element than the real one (the game only knows eight). The rules and the playable cards still follow `element=`. `dark_icon.png` (only the symbol, on a transparent background: the ring and its coloured centre belong to the card frame) and `dark_back.png` in the same folder give its icon and card background. The collection gets one more tab per element like this, with the cards reserved to its Skylanders |
  | `file=cynder_rh` | Its own model file, `mods/battlemode/characters/cynder_rh.slq`, instead of the copied character's. The game then loads only the characters of the battle. Its effects are named `mods/cynder_rh/...` |
  | `health=290` | Its health |
  | `attack=50,50,90` | Its power at each of the three stages |
  | `attacks=` + a character ID | It uses the two attacks of that character |
  | `ability=Spectral Lightning` | Another name for its ability |
  | `abilitytext=...` | Another description for its ability |
  | `basic=mycard_basic.json` and `special=mycard_special.json` | Its own basic attack and its own ability, written like the card files of the game: target, cost, animations, effects, damage |
  | `sounds=hex` | The sounds and the voice of another character |
  | `voice=mycard` | Its own voice, in `mods/sounds/mycard`: `Character_Hit.wav`, `SwapIn.wav`, `SwapOut.wav`, `OnRankUp.wav`, `OnKnockedOut.wav`, `TouchReaction.wav`. With `SwapIn_2.wav`, `SwapIn_3.wav`..., the game picks one at random |
  | `cards=none` | It does not get the cards that only the copied character can play |
  | `cards=mycard_1.json,mycard_2.json` | Its own deck cards (up to 9), instead of the cards that only the copied character can play. They are written like its attacks, with `Title` and `Text`. Their pictures are optional: `cynder_card1.png`, `cynder_card2.png`... |
  | `buffs=mycard_trap.json` | Its own lasting effects (traps, damage on a later turn...), written like the buff files of the game. A card starts one with the action `AddBuff` and its `id` |
  | `picture=cynder` | Its own pictures, next to the text file: `cynder.png` (card), `cynder_avatar.png` (battle), `cynder_deck.png` (decks), `cynder_power.png` (ability card) |

Extra stages for Free Play go in `mods/stages/`: one `<file>.txt` (`name=`, `base=` a stage of the game whose lights are kept, `data=` a folder with `stage.bin` and its `.png` pictures). They come after those of the game in the STAGE choice. Optional: `<file>.jpg` (its picture there), `music=` and `ambience=` (a file of `mods/music/`, `.ogg` or `.mp3`), and `effects.bin` in the data folder (moving glows, water, fire, sparks...). The formats are described in `game/Stages.cs`, `game/Music.cs` and `game/StageEffects.cs`.

New story realms go in `mods/realms/<name>/`: an island on the map, its missions, enemy decks and texts, written like the game's own files. The format is described in `game/Realms.cs`.

The mod [`Music_button.zip`](mod-examples/Music_button.zip) adds a MUSIC: ON / OFF button to the settings of the main menu.

  In these attack files, a sound named `mods/mycard/shout` plays your own `mods/sounds/mycard/shout.wav` (16-bit WAV), and an effect named `mods/flashwing/myeffect` is the prefab `myeffect` in that character's file. A projectile whose name starts with `arrow_` always points at its target. With the `Spot` trajectory, an effect whose name starts with `beam_` is stretched from the attacker to the target, and `timed_` stays in place for its `Duration`. An animation clip named `myeffect_anim` in the same file plays with the effect.

  `copy` is the ID of the character in `battlecast-definitions.txt`, `id` is any new one, and `prefab` is the name of the model in the copied character's file. Do not use an extra card against a friend who does not have it.

## Other way: BlueStacks with the server on the PC

More steps, but you can open the server's pages in your PC's browser, change its code and use the text editor.

You need [Python 3.8 or newer](https://www.python.org/downloads/) and BlueStacks 5.

1. Download this project and put your original APK in its folder.
2. Open PowerShell in the folder and build the playable APK:

   ```
   python -m pip install cryptography
   python patch_apk.py
   ```

   Or double-click `build_bluestacks_apk.bat`, which does the same.

   Your original APK is only read. The result is `Battlecast-patched.apk`.
3. If the original game is installed, uninstall it first: the new one is signed with another key.
4. In BlueStacks, turn on **Settings > Advanced > Android Debug Bridge**. Then install the game and its OBB file. Keep the OBB's original name:

   ```
   $adb = "C:\Program Files\BlueStacks_nxt\HD-Adb.exe"
   $obb = Get-Item "C:\path\to\main.*.com.activision.skylanders.battlecast.sl.obb"
   & $adb connect 127.0.0.1:5555
   & $adb install Battlecast-patched.apk
   & $adb push $obb.FullName "/sdcard/Android/obb/com.activision.skylanders.battlecast.sl/$($obb.Name)"
   ```
5. Double-click `start_server.bat`, keep its window open, and start the game.

Your save is `save.json`, next to the server.

## New buttons in the game's Settings

These three buttons used to open web pages that no longer exist.

| Button | What it does |
|---|---|
| **MAX FPS** | 30, 60, 90, 120, 144, 165 or 240 |
| **VUFORIA KEY** | Paste your own key to scan real cards |
| **MORE OPTIONS** | Your name and friend code, VS against a friend, backups, new game, and **unlock all**: every card and mission, enemies and never released cards included, and you can put the enemies and bosses in your team (Kaos is in the Magic tab) |

If you use the server on the PC, you can also open the last two in your browser: `http://localhost:8000/vuforia` and `http://localhost:8000/options`.

The mod [`Free_cam.zip`](mod-examples/Free_cam.zip) adds a **FREE CAM** button to the Settings window during a battle, to move the camera freely around the stage.

With **unlock all**, one more button appears there during a battle against the computer:

- **DEBUG CHEATS**: the developers' own test commands, a viewer for characters, cards, animations and effects (some of them were never used in the game), infinite turn and invincibility

It never works in a match against another player.

## Multiplayer

The game's own friends list works again. Each player runs their own server and keeps their own save. There is nothing to set up on the router.

1. Open the friends list (green button). The first time, the game asks for your name. Your full name is then shown at the top, for example `Alex#K7QM2XPA`: give it to your friend.
2. Your friend opens their list, presses **ADD** and types it. The part after `#` is enough.
3. Accept the invitation in your own list. You can now see each other online and send a **challenge**.

The VS button still plays against the computer. In MORE OPTIONS, you can make it wait for a friend instead.

**How it works.** Nothing is hosted. The two servers exchange their addresses, encrypted, through the public message service [ntfy.sh](https://ntfy.sh). Then the match goes directly from one PC to the other. This means that your friends' PCs can see your Internet address: accept only people you trust. Once you have a friend, the server also asks your router to open UDP port 8001 while it runs (UPnP). To refuse, set `"upnp": false` in `options.json`. To turn off everything about friends, set `"amis": false`.

If MORE OPTIONS says that your two connections block each other, both are of the strict kind. One of you has to use another connection, or both can use a VPN such as Tailscale with *Advanced: host address*.

Confirmed between two PCs, and from a phone, over the Internet and on 4G. Not every pair of connections could be tested.

## Card scanning

The licence key shipped with the game was cancelled. Create a free Basic licence on [developer.vuforia.com](https://developer.vuforia.com), then paste it in VUFORIA KEY. It stays in `vuforia_key.txt` on your PC. **Never share that file.**

## What is original and what is rebuilt

The game itself is original. The server was lost, so its answers had to be rebuilt.

- **Texts:** the 1,889 that were recovered come from what is left in the game's files, videos, screenshots, the wiki and other fans. The texts of many enemy cards were read on the card pictures of [battlecastcards.netlify.app](https://battlecastcards.netlify.app/enemies), a website by Legends of Skylands, and those of the never released cards on the captures that dark52 posted on [the darkSpyro forum](https://forum.darkspyro.net/spyro/viewposts.php?topic=131565) in 2016.
- **Rebuilt, because it came from the server:** XP per match, the Skylanders Level, some level-up prices, the content and the odds of packs, the prizes of the daily spin, the cards on sale each day, the magic ticket meter, the daily coins and the time to answer a challenge. They are based on what could be observed, and estimated where nothing was found.
- **Daily quests:** their kinds come from the game. Their wording, goals and rewards are rebuilt.
- **Free Play:** the game's files contain an unfinished mode with this name. Its settings window, its picture (made from the game's own pictures, on your device) and the choice of the enemies are new.
- **Added:** the free camera, the DEBUG CHEATS menu, infinite turn and invincibility. The other cheat commands are the developers' own.
- **Changed on purpose:** no Google sign-in, no statistics sent to Google, higher picture quality, English voices, no waiting before a match against the computer.

If you have a video, a screenshot or a memory that proves something wrong, open an issue.

To fill in missing texts, open `http://localhost:8000/editor` on the PC.

## Files

| File | Content |
|---|---|
| `server.py` | The server. Python only, nothing to install |
| `builder/` | Source code of `BattlecastBuilder.exe` (C#). `builder/build.sh` makes it, on Linux with Mono |
| `build_phone_apk.bat`, `build_bluestacks_apk.bat` | Double-click to build the game with Python |
| `patch_apk.py` | Builds the playable APK from yours |
| `battlecast-phone.zip`, `phone/` | The server engine for the phone version, and how it was built |
| `battlecast-1.4.1187.patch` | Only the differences. Useless without the original game |
| `battlecast-definitions.txt` | Identifiers and statistics of cards and characters |
| `localization.json` | Recovered texts |
| `images/` | Screenshots of this page |
| `game/` | Source code (C#) of what is added inside the game: Free Play, cheats, mods with code, iPad graphics, extra cards |

The server's messages are in French for now.

---

## En français

**BattleREcast** refait marcher **Skylanders Battlecast 1.4.1187**, sur téléphone Android ou dans BlueStacks 5, et permet de jouer **à deux en vrai**. Aucun fichier du jeu n'est fourni : il te faut ton APK 1.4.1187 et son fichier OBB, ou ton fichier `.xapk`, qui contient les deux.

**Le plus fidèle possible au jeu d'origine :** les cartes, les personnages, les statistiques, les missions et les images sont ceux du jeu. Le serveur d'origine étant perdu, une partie de ce qu'il envoyait est reconstituée (contenu des packs, certains prix, quêtes du jour…). La liste complète, avec ce qui a été ajouté, est plus haut, en anglais.

**Pourquoi il manque des textes :** le jeu ne contenait pas ses propres textes. Il les téléchargeait depuis le serveur à chaque démarrage, sans en garder de copie. À la fermeture du serveur, ils ont été perdus, sans doute pour toujours. 1 889 sur 3 439 ont été retrouvés pour l'instant. Les autres affichent leur nom interne, par exemple `friends_status_offline` : rien n'est inventé pour boucher le trou. Une vieille vidéo ou une capture du jeu peut permettre d'en retrouver un.

**Nouveau dans la 1.18.1 :** les mods. Tu ajoutes des Skylanders, des cartes, des stages, des musiques ou des changements du jeu avec un `.zip`, sans refaire l'APK, et chacun s'active ou se coupe. Sans mod, le jeu reste celui d'origine. La caméra libre est devenue un mod (`Free_cam.zip`). Testé dans BlueStacks 5, pas encore sur téléphone : la 1.5.2 reste disponible dans les Releases.

**Nouveau dans la 1.5.2 :** les couleurs bizarres sur les ailes de Whirlwind et sur certaines armes (couteaux de Stealth Elf...) sont réparées. C'était une erreur du jeu d'origine, visible seulement sur certains téléphones et PC.

**Nouveau dans la 1.5.1 :** le défi entre amis n'est plus annulé après 30 secondes une fois accepté ; avec **unlock all**, la collection montre toutes les cartes, ennemis, boss, reliques et les 32 cartes jamais sorties comprises ; le relief manquant de certains personnages est réparé (une case à décocher dans le builder pour garder l'aspect d'origine) ; des textes en plus ont été retrouvés.

1. Télécharge `BattlecastBuilder.exe` dans la page Releases et ouvre-le. Pas besoin de Python.
2. Choisis ton APK et ton OBB (ou seulement ton `.xapk`), puis appuie sur **Build**.
3. Désinstalle le jeu d'origine s'il est installé.
4. Installe `Battlecast.apk` : copie-le sur le téléphone et ouvre-le, ou glisse-le dans la fenêtre de BlueStacks.

**Graphismes HD et vrai Kaos (facultatif) :** si tu as aussi ta copie de la version iPad 1.4.3673 (`.ipa`), choisis-la dans la troisième case du builder. Il convertit les décors, les personnages, les cartes et les menus de l'iPad pour Android. L'APK fait alors environ 750 Mo. Testé dans BlueStacks 5, pas encore sur téléphone.

**Free Play** est un combat contre l'ordinateur où tu choisis le décor, la musique, les ennemis et leur niveau. Avec **unlock all** (dans MORE OPTIONS), la fenêtre Settings donne aussi un menu de triche pendant les combats contre l'ordinateur. Le mod `Free_cam.zip` ajoute une caméra libre.

Il existe aussi une version BlueStacks avec le serveur sur le PC : voir plus haut, en anglais.

**À deux :** chacun a son serveur. Dans la liste d'amis du jeu (bouton vert), ton nom complet s'affiche, par exemple `Alex#K7QM2XPA`. Ton ami le tape dans ADD, tu acceptes, et vous pouvez vous défier. Rien à régler sur la box.

---

## Licence

The code of this project is under the [MIT licence](LICENSE). This does not cover the game, its names, its texts, its data and its pictures (screenshots included), nor the programs listed in [CREDITS.md](CREDITS.md), which keep their own licences.

Unofficial fan project, not affiliated with or endorsed by Activision. Skylanders and Skylanders Battlecast are trademarks of Activision Publishing, Inc. The game, its names, its texts and its pictures belong to their owners.

<sub>AI was used in this project. The game stays true to what it was at the time: its pictures and voices are the original ones, and the recovered texts were not generated. Many of them were tracked down by hand, in old videos, in screenshots and on the wiki. A lot of work went into this, with tests in the real game all along the way.</sub>

<sub>Une IA a été utilisée dans ce projet. Le jeu reste fidèle à ce qu'il était à l'époque : ses images et ses voix sont celles d'origine, et les textes retrouvés n'ont pas été générés. Beaucoup ont été cherchés à la main, dans de vieilles vidéos, des captures et sur le wiki. Il y a eu beaucoup de travail derrière, avec des tests dans le vrai jeu tout du long.</sub>
