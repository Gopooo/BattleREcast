# BattleREcast

Skylanders Battlecast (Android, 2016) stopped working when its servers closed. BattleREcast brings **version 1.4.1187** back with a small server, inside the game itself or on your own PC, and with **real player vs player matches**.

**As faithful to the original as possible.** The cards, characters, statistics, missions and pictures are those of the game. The original server was lost, so part of what it sent had to be rebuilt, such as the odds in packs, some prices and the daily quests. [Here is the full list](#what-is-original-and-what-is-rebuilt), with everything that was added.

**Why some texts are missing.** The game did not contain its own texts. It downloaded them from the server each time it started, and kept no copy. When the server closed, they were lost, probably for good. 1,889 of 3,439 have been recovered so far. The others show their internal name, such as `friends_status_offline`: nothing is invented to fill the gap. An old video or screenshot of the game can bring one back.

**No game file is included.** You need your own copy of the original game: the 1.4.1187 APK and its OBB file. Please do not ask for them here.

*Version française plus bas.*

<img src="images/main-menu.jpg" width="100%" alt="Main menu of the game">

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
- **Free Play**: a battle against the computer where you choose the stage, the music, the enemies and their level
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

With **unlock all**, two more buttons appear in the Settings window during a battle against the computer:

- **FREE CAM**: move the camera freely around the stage
- **DEBUG CHEATS**: the developers' own test commands, a viewer for characters, cards, animations and effects (some of them were never used in the game), infinite turn and invincibility

They never work in a match against another player.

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
| `game/` | Source code (C#) of what is added inside the game: Free Play, free camera, cheats, iPad graphics |

The server's messages are in French for now.

---

## En français

**BattleREcast** refait marcher **Skylanders Battlecast 1.4.1187**, sur téléphone Android ou dans BlueStacks 5, et permet de jouer **à deux en vrai**. Aucun fichier du jeu n'est fourni : il te faut ton APK 1.4.1187 et son fichier OBB, ou ton fichier `.xapk`, qui contient les deux.

**Le plus fidèle possible au jeu d'origine :** les cartes, les personnages, les statistiques, les missions et les images sont ceux du jeu. Le serveur d'origine étant perdu, une partie de ce qu'il envoyait est reconstituée (contenu des packs, certains prix, quêtes du jour…). La liste complète, avec ce qui a été ajouté, est plus haut, en anglais.

**Pourquoi il manque des textes :** le jeu ne contenait pas ses propres textes. Il les téléchargeait depuis le serveur à chaque démarrage, sans en garder de copie. À la fermeture du serveur, ils ont été perdus, sans doute pour toujours. 1 889 sur 3 439 ont été retrouvés pour l'instant. Les autres affichent leur nom interne, par exemple `friends_status_offline` : rien n'est inventé pour boucher le trou. Une vieille vidéo ou une capture du jeu peut permettre d'en retrouver un.

**Nouveau dans la 1.5.2 :** les couleurs bizarres sur les ailes de Whirlwind et sur certaines armes (couteaux de Stealth Elf...) sont réparées. C'était une erreur du jeu d'origine, visible seulement sur certains téléphones et PC.

**Nouveau dans la 1.5.1 :** le défi entre amis n'est plus annulé après 30 secondes une fois accepté ; avec **unlock all**, la collection montre toutes les cartes, ennemis, boss, reliques et les 32 cartes jamais sorties comprises ; le relief manquant de certains personnages est réparé (une case à décocher dans le builder pour garder l'aspect d'origine) ; des textes en plus ont été retrouvés.

1. Télécharge `BattlecastBuilder.exe` dans la page Releases et ouvre-le. Pas besoin de Python.
2. Choisis ton APK et ton OBB (ou seulement ton `.xapk`), puis appuie sur **Build**.
3. Désinstalle le jeu d'origine s'il est installé.
4. Installe `Battlecast.apk` : copie-le sur le téléphone et ouvre-le, ou glisse-le dans la fenêtre de BlueStacks.

**Graphismes HD et vrai Kaos (facultatif) :** si tu as aussi ta copie de la version iPad 1.4.3673 (`.ipa`), choisis-la dans la troisième case du builder. Il convertit les décors, les personnages, les cartes et les menus de l'iPad pour Android. L'APK fait alors environ 750 Mo. Testé dans BlueStacks 5, pas encore sur téléphone.

**Free Play** est un combat contre l'ordinateur où tu choisis le décor, la musique, les ennemis et leur niveau. Avec **unlock all** (dans MORE OPTIONS), la fenêtre Settings donne aussi une caméra libre et un menu de triche pendant les combats contre l'ordinateur.

Il existe aussi une version BlueStacks avec le serveur sur le PC : voir plus haut, en anglais.

**À deux :** chacun a son serveur. Dans la liste d'amis du jeu (bouton vert), ton nom complet s'affiche, par exemple `Alex#K7QM2XPA`. Ton ami le tape dans ADD, tu acceptes, et vous pouvez vous défier. Rien à régler sur la box.

---

## Licence

The code of this project is under the [MIT licence](LICENSE). This does not cover the game, its names, its texts, its data and its pictures (screenshots included), nor the programs listed in [CREDITS.md](CREDITS.md), which keep their own licences.

Unofficial fan project, not affiliated with or endorsed by Activision. Skylanders and Skylanders Battlecast are trademarks of Activision Publishing, Inc. The game, its names, its texts and its pictures belong to their owners.

<sub>AI was used in this project. The game stays true to what it was at the time: its pictures and voices are the original ones, and the recovered texts were not generated. Many of them were tracked down by hand, in old videos, in screenshots and on the wiki. A lot of work went into this, with tests in the real game all along the way.</sub>

<sub>Une IA a été utilisée dans ce projet. Le jeu reste fidèle à ce qu'il était à l'époque : ses images et ses voix sont celles d'origine, et les textes retrouvés n'ont pas été générés. Beaucoup ont été cherchés à la main, dans de vieilles vidéos, des captures et sur le wiki. Il y a eu beaucoup de travail derrière, avec des tests dans le vrai jeu tout du long.</sub>
