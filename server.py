import base64
import datetime
import functools
import hmac
import html
import ipaddress
import json
import os
import queue
import re
import runpy
import secrets
import select
import shutil
import socket
import ssl
import sys
import random
import hashlib
import math
import time
import uuid
import struct
import threading
import zlib
import urllib.error
import urllib.request
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from urllib.parse import urljoin, urlparse


# ============================================================
# CONFIG
# ============================================================

HOST = "0.0.0.0"
# Vrai quand ce serveur tourne dans l'application Android, avec le jeu (voir phone_main.py).
PHONE = os.environ.get("BATTLECAST_PHONE") == "1"
PUBLIC_HOST = "10.0.2.2"
PORT = 8000

BASE_URL = f"http://{PUBLIC_HOST}:{PORT}"
BASE_DIR = os.path.dirname(os.path.abspath(__file__))

SAVE_FILE = os.path.join(BASE_DIR, "save.json")
OPTIONS_FILE = os.path.join(BASE_DIR, "options.json")
SERVER_VERSION = "1.13.0"


def load_options():
    """options.json : {"tout_debloquer": true/false, "scanner": true/false}.

    Absent : cree au premier lancement.
    tout_debloquer : nouvelle partie -> false (les royaumes se debloquent comme dans
      le jeu d'origine), partie existante -> true (personne ne perd un royaume ouvert).
    scanner : le bouton SCAN demande une cle Vuforia personnelle (page /vuforia, qui met ce
      reglage a jour). Nouvelle partie -> false : le jeu affiche son propre message au lieu
      de rester bloque.
    """
    existing = os.path.exists(SAVE_FILE)
    options = {"tout_debloquer": existing, "scanner": existing, "multijoueur": False, "relais": "", "identifiant": "",
               "amis": True, "upnp": True, "rendezvous": "https://ntfy.sh"}
    try:
        with open(OPTIONS_FILE, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
        if not isinstance(data, dict):
            raise ValueError("un objet JSON est attendu")
        for name in options:
            if isinstance(options[name], bool) and isinstance(data.get(name), bool):
                options[name] = data[name]
            elif isinstance(options[name], str) and isinstance(data.get(name), str):
                options[name] = data[name].strip()
            elif name in data:
                print('options.json : "%s" a une valeur incorrecte, ignorée' % name)
    except FileNotFoundError:
        pass
    except Exception as e:
        print("options.json illisible, valeurs par defaut :", e)
    return options


def write_default_options():
    if os.path.exists(OPTIONS_FILE):
        return
    try:
        with open(OPTIONS_FILE, "w", encoding="utf-8") as f:
            json.dump(OPTIONS, f, indent=2)
    except Exception as e:
        print("options.json non cree :", e)


def save_options():
    with open(OPTIONS_FILE, "w", encoding="utf-8") as f:
        json.dump(OPTIONS, f, indent=2)


OPTIONS = load_options()

# Identité de ce serveur en multijoueur : sert à reconnaître son joueur dans un match.
if not re.fullmatch(r"[0-9a-f]{12}", OPTIONS["identifiant"]):
    OPTIONS["identifiant"] = uuid.uuid4().hex[:12]
    try:
        save_options()
    except OSError as e:
        print("options.json non écrit :", e)

def find_definitions_file():
    """Cherche battlecast-definitions.txt a cote du serveur, puis au-dessus, puis dans Documents."""
    name = "battlecast-definitions.txt"
    candidates = [
        os.path.join(BASE_DIR, name),
        os.path.join(os.path.dirname(BASE_DIR), name),
        os.path.join(os.path.expanduser("~"), "Documents", name),
    ]
    for candidate in candidates:
        if os.path.exists(candidate):
            return candidate
    print("ATTENTION : " + name + " introuvable. Mets-le dans " + BASE_DIR)
    return candidates[0]


DEFINITIONS_FILE = find_definitions_file()


# ============================================================
# CARTES EN PLUS (dossier mods/cards)
# ============================================================
# Un fichier texte par carte : la copie d'un personnage du jeu, avec son propre nom et son propre modèle.
# Le jeu lit les mêmes fichiers (game/Cards.cs). Sur le téléphone, ils sont dans le dossier du jeu.
def extra_card_folders():
    folders = [os.path.join(BASE_DIR, "mods", "cards")]
    package = re.search(r"/([A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)+)/files(?:/|$)", BASE_DIR.replace("\\", "/"))
    if package:
        folders.append("/storage/emulated/0/Android/data/" + package.group(1) + "/files/mods/cards")
    return folders


def load_deck_cards(folder, card):
    """Cartes de deck réservées à une carte en plus (cards=a.json,b.json) : identifiant -> fiche. Mêmes règles que game/Cards.cs."""
    deck = {}
    names = card.get("cards", "")
    for i, name in enumerate(names.split(",")[:9] if names not in ("", "none") else [], 1):
        try:
            with open(os.path.join(folder, name.strip()), encoding="utf-8-sig") as f:
                deck[card["id"][:34] + "c%d" % i] = dict(json.load(f), number=i)
        except (OSError, ValueError) as e:
            print("Carte de deck illisible :", name, e)
    return deck


def load_extra_cards():
    cards = {}
    for folder in extra_card_folders():
        try:
            names = sorted(n for n in os.listdir(folder) if n.lower().endswith(".txt"))
        except OSError:
            continue
        for name in names:
            try:
                with open(os.path.join(folder, name), encoding="utf-8-sig") as f:
                    card = dict(line.strip().split("=", 1) for line in f if "=" in line)
            except (OSError, ValueError) as e:
                print("Carte en plus illisible :", name, e)
                continue
            guid = r"[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}"
            if (all(re.fullmatch(guid, card.get(k, "")) for k in ("id", "copy"))
                    and re.fullmatch(r"[a-z0-9_]+", card.get("key", ""))):
                cards.setdefault(card["id"], card)
                card.setdefault("deck", load_deck_cards(folder, card))
            else:
                print("Carte en plus incomplète :", name)
    return cards


def load_single_cards():
    """Cartes seules (<nom>.card) : une carte de deck pour un personnage du jeu ou pour tous. Identifiant -> fiche."""
    cards = {}
    for folder in extra_card_folders():
        try:
            names = sorted(n for n in os.listdir(folder) if n.lower().endswith(".card"))
        except OSError:
            continue
        for name in names:
            try:
                with open(os.path.join(folder, name), encoding="utf-8-sig") as f:
                    card = dict(json.load(f), key=name[:-5])
            except (OSError, ValueError, TypeError) as e:
                print("Carte seule illisible :", name, e)
                continue
            if re.fullmatch(r"[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", str(card.get("id", ""))):
                cards.setdefault(card["id"], card)
            else:
                print("Carte seule sans identifiant :", name)
    return cards


EXTRA_CARDS = load_extra_cards()
SINGLE_CARDS = load_single_cards()
EXTRA_CARD_TYPES = {"OffensiveSpell": 1, "DefensiveSpell": 2, "OffensiveEquipment": 4, "DefensiveEquipment": 8, "Relic": 512}
EXTRA_ELEMENTS = {"AIR": 1, "EARTH": 2, "FIRE": 4, "LIFE": 8, "MAGIC": 16, "TECH": 32, "UNDEAD": 64, "WATER": 128, "NONE": 256}


def with_extra_cards(text):
    """Ajoute les cartes en plus au texte des définitions : élément et cartes réservées du personnage copié, sauf indication contraire."""
    for def_id, card in list(EXTRA_CARDS.items()):
        copy = card["copy"]
        line = re.search(r"[^\n]*BATTLECAST_CHARDEF \| " + copy + r" \|[^\n]*\n", text)
        if not line or def_id in text:
            print("Carte en plus ignorée :", card.get("name", def_id))
            del EXTRA_CARDS[def_id]
            continue
        new = re.sub(r'"characterlockey":"[^"]*"', '"characterlockey":"' + card["key"] + '"', line.group(0).replace(copy, def_id))
        element = EXTRA_ELEMENTS.get(card.get("element", "").upper())
        if element:
            new = re.sub(r'"element":\d+', '"element":%d' % element, new)
        text = text[:line.end()] + new + text[line.end():]
        for deck_id, deck_card in card["deck"].items():
            text += '\n09-13 00:00:00.000  0  0 I Unity   : BATTLECAST_CARDDEF | %s | %s\n' % (deck_id, json.dumps({
                "CardType": EXTRA_CARD_TYPES.get(deck_card.get("CardType"), 1), "GemCost": int(deck_card.get("GemCost", 0)),
                "Element": EXTRA_ELEMENTS.get(str(deck_card.get("Element", "")).upper(), 0), "LimitedToCharacter": [def_id],
                "IsEligibleForAutoPopulation": True, "IsBasic": False, "CardRarity": deck_card.get("CardRarity", "common"),
                "IsCollectable": False, "SetId": 1}, separators=(",", ":")))      # jamais dans les packs : elle est donnée avec le personnage
        if not card.get("cards"):
            text = re.sub(r'("LimitedToCharacter":\[[^\]]*"' + copy + '")', r'\1,"' + def_id + '"', text)
    for def_id, card in list(SINGLE_CARDS.items()):
        if def_id in text:
            del SINGLE_CARDS[def_id]
            continue
        text += '\n09-13 00:00:00.000  0  0 I Unity   : BATTLECAST_CARDDEF | %s | %s\n' % (def_id, json.dumps({
            "CardType": EXTRA_CARD_TYPES.get(card.get("CardType"), 1), "GemCost": int(card.get("GemCost", 0)),
            "Element": EXTRA_ELEMENTS.get(str(card.get("Element", "")).upper(), 0), "LimitedToCharacter": card.get("LimitedToCharacter") or None,
            "IsEligibleForAutoPopulation": False, "IsBasic": False, "CardRarity": card.get("CardRarity", "common"),
            "IsCollectable": False, "SetId": 1}, separators=(",", ":")))      # jamais dans les packs : toujours possédée
    return text

# ============================================================
# PHYSICAL CARD SCANNER
# ============================================================

SPITFIRE_DEF_ID = "8a83f018-911b-4105-8b93-a7d4fec28909"

SCAN_TARGETS = {
    "dustdevil_en_standard": "ab867391-8bc6-4420-b9bc-35ba1ac23359",
    "shock_en_standard": "73c1e29e-74d4-44c1-8565-2c548be1f987",
    "lightningstorm_en_standard": "2a8412bf-7dae-4f4f-afa5-d75bc13c4df1",
    "lightningclawstance_en_standard": "4de8babd-3b9e-438e-ad1c-5e4c31d4a082",
    "jetvac_en_standard": "49c037d5-b4a8-4098-8108-a74ca0114267",
    "heartoftherainbow_en_standard": "ca7e056a-2541-4120-a6c7-d5592452bf1d",
    "wingtips_en_standard": "f3ef90f1-b0c4-4e69-9136-a0d231e6404c",
    "windtunnel_en_standard": "785a8944-aa97-4c02-9ed4-c43b022141bd",
    "windfall_en_standard": "5e58c421-277c-468a-b9b0-8c9c2b2394f8",
    "whirlwind_en_standard": "8d920b12-a0cf-4911-a541-f9f82f93dfb5",
    "whirlandswirl_en_standard": "c0a20348-d582-4d8f-8246-5973a24f49f1",
    "gust_en_standard": "d3828807-05f0-4096-bc8f-183146249042",
    "whiplashbash_en_standard": "9ee58755-57a4-479d-8a86-1b0aa2243a52",
    "tinytwister_en_standard": "42e3da8c-f1d1-452f-8f33-7cc6d7aa621c",
    "forkedlightning_en_standard": "bdbbc868-1818-401a-a8e5-70c2f3947a96",
    "thunderstorm_en_standard": "d1dc2345-742f-4a49-b1bb-3e6306bcda35",
    "teleportattack_en_standard": "abb8e0fd-9e15-4d4d-9892-b7521bb7a6b9",
    "suctionabduction_en_standard": "4f886e6f-866e-47d5-9309-2255f43e7550",
    "suckstobeyou_en_standard": "725a6624-63c0-4e27-851a-5acfd9a9e50f",
    "stormblade_en_standard": "91562cde-4fb1-4573-8577-7138a61f5c5c",
    "finishingblow_en_standard": "a2a6e499-5539-40fe-8628-b62a5889d00a",
    "splinteringgale_en_standard": "a1960e37-39db-483c-b532-933122fd84fe",
    "smokescreen_en_standard": "cf67c570-a247-4e0e-8d45-46b9a1bf2933",
    "duplicatordd2_en_standard": "8329a091-404a-4008-af7b-12b0789a772a",
    "drainyday_en_standard": "c15224f6-1555-4e85-baeb-43cb5762e7c8",
    "showerofsparks_en_standard": "d72b092a-f812-4cb5-b824-96928105f89c",
    "rainbowbubble_en_standard": "c8d1a273-15cb-464c-9e02-7342847d3fdb",
    "birdbrain_en_standard": "3ce0b2d5-bcd2-4a7d-b9aa-896942e0a8c8",
    "beambarrage_en_standard": "8a721c04-b341-4ee3-a449-7d4896c77e33",
    "azuriteweathervane_en_standard": "181e862d-4633-45f3-bf0e-52cd552c220d",
    "atlasofages_en_standard": "a5436bb7-9ac7-4576-aec1-ee0685cf8a21",
    "hurlingboulder_en_standard": "5c14fe62-7f95-4382-b8eb-679211c8559f",
    "laserbeamlighthouse_en_standard": "2bbf3469-9408-498a-8d12-27e03451f91a",
    "landslide_en_standard": "fc78d683-262e-4fcf-a892-084aa0046d72",
    "mydadrocks_en_standard": "5cdf3ba3-90d2-4238-b77b-1e2e007bf1db",
    "meteorstrike_en_standard": "fda658f1-3f7d-4e9b-885d-74972d242e19",
    "harmonicpulse_en_standard": "29575ce1-229c-4783-9e5c-d90112ecbbaa",
    "timedelasers_en_standard": "7054582b-8afa-458e-b22e-516fd1e57d00",
    "themotherlode_en_standard": "d5ae8c88-3a81-4ce3-8c64-83838e75e75b",
    "takeitforgranite_en_standard": "75418f42-08f8-4d8a-a9f2-6bd015fa5ee8",
    "flashwing_en_standard": "c811766b-e48e-4eec-a627-0cf678177b3d",
    "stonestare_en_standard": "1d20537b-683d-4d27-8ef6-33398451695f",
    "faultassault_en_standard": "a6b6021d-5cf9-47d5-9f6f-057fc19eb71b",
    "excavate_en_standard": "735575fa-ff1a-4406-b8d4-8e68ed6d8014",
    "smashmouth_en_standard": "bd0d506f-a3b3-4a3e-9213-8fddafa4736e",
    "smashhit_en_standard": "253bbb34-e9f7-4aeb-ba75-b799f67cb382",
    "earthquake_en_standard": "70638744-474c-4d11-bd86-b223af92eb33",
    "dropthehammer_en_standard": "9d948a94-d4b7-4261-85d2-84a89e28b621",
    "skylithiumscale_en_standard": "9d17e5fc-ca4d-48fb-a0f3-3ebd67c8c428",
    "crystallinecrust_en_standard": "f590817f-a385-4644-bd46-474005b1c647",
    "crystalcudgel_en_standard": "2e42766c-370f-4fa9-b905-b5ae253b7cf3",
    "crusher_en_standard": "c43f8ff1-e626-434a-b7cd-f59c37877188",
    "rocksolid_en_standard": "eecc08e7-ebe5-40c2-9bce-5368af133d12",
    "cobaltcornerstone_en_standard": "d0aca3d9-9a10-4b45-8452-2cf4d2cf0399",
    "ripchain_en_standard": "ed5248e9-f127-4694-be93-641a91186606",
    "chainsweep_en_standard": "ad908a8e-19d1-4649-aedf-a88aad72adfc",
    "reflectiveray_en_standard": "fa030a96-a368-48b8-a6ce-e61c6dfdd60d",
    "quicksand_en_standard": "554ba70c-e763-4723-9ccd-4307f10cfe0f",
    "propheticpick_en_standard": "3f77c814-6f06-4020-938c-8eecff0ff4ed",
    "boulderbash_en_standard": "08a39ba0-58dd-44a7-93c6-398aacf01155",
    "spitfire_en_standard": "8a83f018-911b-4105-8b93-a7d4fec28909",
    "fireball_en_standard": "4b8f6908-4a13-4c7a-b278-42a7b2e69a73",
    "5thdegreeburn_en_standard": "07cd093b-7622-4ed8-95fc-7a3bd566b266",
    "slowburn_en_standard": "b041a259-6876-48fc-984c-6467963b926a",
    "lostinthefire_en_standard": "9265e686-23c8-40f4-9daf-f4a2ff896b7e",
    "moodring_en_standard": "dc0e139a-947e-4c4c-9c23-797253b2a66f",
    "hotpants_en_standard": "4380cbc6-7550-4981-9fed-0f7f156213b2",
    "magmacore_en_standard": "8de874f2-0f0c-4f47-8a4f-b1c49bc8fbd4",
    "heatstroke_en_standard": "373c5294-3510-42aa-8e1f-31da0e9cf37e",
    "trialbyfire_en_standard": "ec5c6644-5b50-40db-90e8-4426aa41cbe2",
    "torchnado_en_standard": "8dd44940-1759-4f57-a7a2-ffee605b2927",
    "fuelforthefire_en_standard": "5930da05-aea6-4878-9ad4-1f872b61f595",
    "toohottohandle_en_standard": "1c062038-0937-4f64-ad23-1afa06f6c990",
    "flamewave_en_standard": "320b82b8-c808-4a0f-b0de-42cc119abf93",
    "firehose_en_standard": "5fb1417e-9ffa-48dd-b222-025e1619ab22",
    "feelmypain_en_standard": "d5adde2b-af03-47a3-be27-4703b500b7b7",
    "eruptor_en_standard": "61cec597-2186-4ac2-b307-cffc32651b2e",
    "slaginate_en_standard": "7ad1da7d-2b87-4ed8-93d6-0f2555be045b",
    "cauterizingpole_en_standard": "6a61029f-6f3b-40b7-a77b-0a80fa5ffc81",
    "burningrubber_en_standard": "e9e98f71-6056-4bac-b76b-ddbbc91f5e0c",
    "pyroclasticblast_en_standard": "22c9da0c-6b3b-4f24-a967-0fca70cf8be1",
    "nitrotank_en_standard": "8cd9c3ec-8ed9-4c50-afbc-02c2c9fe6a4f",
    "nitromethaneboost_en_standard": "53027770-e4b4-4cf2-92b4-65d02b653274",
    "bonfirekindling_en_standard": "43591c22-d3d9-4115-8538-b035ee65dcb9",
    "autofire_en_standard": "fee062bf-382f-4761-b634-59c2eae0451f",
    "stealthelf_en_standard": "4c536f7f-c3e0-4b1d-a704-d1334b954ff2",
    "feastoffury_en_standard": "3dfcc0a5-4c3a-4e74-9fd4-5a8800c491de",
    "juicebox_en_standard": "ca746f0d-e48f-4e98-8f94-67dda46c9b61",
    "ressurectionring_en_standard": "92e50be6-82a2-410c-a05f-f76bbbda11dc",
    "jurassicbark_en_standard": "47a8af7b-7415-4093-b692-7fb20c13b4b9",
    "leafygreens_en_standard": "263b43fa-7cc4-46e6-aa55-899b248b0df0",
    "musclesprouts_en_standard": "883aa63a-7fe7-423d-8b86-56ad4cafe48c",
    "heartoftheforest_en_standard": "4dbe8d72-a960-4226-9229-5f03287b0556",
    "growthspurt_en_standard": "7d05bf11-f639-4178-b3b3-2e8fe29ed008",
    "tricksterstrap_en_standard": "7db5dbc5-67a9-44bd-a137-a90e70da772d",
    "grapeshot_en_standard": "7926f57f-60c1-4132-b3bb-ba1b8f5126e2",
    "triballore_en_standard": "dfd5597f-4d5e-43fe-858d-9a947f99997e",
    "treewrecked_en_standard": "3ee2e4ca-e726-4f42-9ba6-7de0d89b0f5f",
    "treerex_en_standard": "41aab9f2-b16d-42c3-8325-ff4b44a36d92",
    "tapandsap_en_standard": "8b13655c-efaa-4366-96ad-27af4c781027",
    "foodfight_en_standard": "5fa4d61b-c9b5-49d7-b3a8-e1d027caba8e",
    "stealthelfepic_en_standard": "2ee1943d-84c2-443f-9b65-5eebe51bfced",
    "fertilizer_en_standard": "97f2bafe-0d00-424e-befe-bd58169ccce6",
    "enchanteddaggers_en_standard": "655a4519-6dcd-4a82-ba8f-aa60f56a6342",
    "scorncrow_en_standard": "3b949110-0c89-449d-bce1-f55cb7129459",
    "sapoftheancients_en_standard": "944087ab-d563-40df-af76-a32dee453a4f",
    "root_en_standard": "3908f606-83b4-49f7-ab2d-0b4ca285e93c",
    "collectivestrength_en_standard": "0db1f76b-4b9a-4e3c-a8cc-8241f7a00f3d",
    "pumpitup_en_standard": "9bb45241-2d2b-403b-a20b-aaaf350490c8",
    "bramblewand_en_standard": "31526b61-48f4-454f-9022-518f6e823a97",
    "bloom_en_standard": "caebfc29-110a-4a60-9817-f6d18bb78e2d",
    "backtoyourroots_en_standard": "996e9d3a-3cef-4627-8bbc-d0bb58f79e6e",
    "allyoucaneat_en_standard": "f24239f9-85f4-497e-8273-0d7f7ef2334f",
    "aggressiveadaptation_en_standard": "0bc1afb8-4922-40e4-9d59-e7d0da433113",
    "agelessbonsai_en_standard": "75173f54-02d1-4167-8300-69c3a038ae30",
    "hornsfirst_en_standard": "f4fb329d-1614-4133-b8da-9cabea15d486",
    "mindreader_en_standard": "7a0617cc-0099-4017-a748-e4a471a3109b",
    "magicmayhem_en_standard": "7198dd87-8f5b-417d-acc8-693b32fcfae1",
    "wishfulthinking_en_standard": "02e6b18f-f09c-4a78-8417-04f9726d5afb",
    "warphat_en_standard": "57264ec9-4859-4448-bbb4-ee347f2c19ac",
    "toomuchtodrink_en_standard": "45b869cd-8e55-4f38-a084-e7964577c503",
    "fortunetelling_en_standard": "e9467cd8-c10e-4c1b-a89b-be3487e12c93",
    "thoughttheft_en_standard": "9c4d7783-0cfa-4238-be2b-bd752de315dc",
    "switcheroo_en_standard": "107b2efa-d7f6-4693-93b7-a3ab484621fe",
    "fizzbang_en_standard": "afa9c0a4-7902-40f1-a817-69e37350bb73",
    "starshellstopper_en_standard": "77c21418-2589-4aad-84eb-08a17e283f91",
    "spyromania_en_standard": "8a6678fe-bd4e-49fb-9d88-9644a11e6ae1",
    "spyro_en_standard": "34bbc5b7-d8f5-4083-a483-2b17c18fe42f",
    "explosiverunes_en_standard": "9d1f605a-77bb-4cc6-8361-61a970400793",
    "sodafountain_en_standard": "f9001316-cb0f-48a0-a5cf-7ca7495abaf9",
    "essenceignition_en_standard": "c08389c0-938b-408a-bc68-833806fb2c94",
    "dragonsfamiliar_en_standard": "e4aa2ada-e43e-4288-9129-4d666e135369",
    "dragondrop_en_standard": "a00cd192-a492-4dc2-9413-0d126607fabe",
    "rubthis_en_standard": "755b4c9b-a9c5-4a90-835c-82ab2d314f9d",
    "ripplingpulse_en_standard": "c7bf35f5-165b-4c9e-a04d-daed4048836b",
    "chuggernaut_en_standard": "a8d14f75-c057-4fb3-8e98-289b6691e141",
    "rerun_en_standard": "ec1549e2-e33f-4bf5-92ff-c43e4529d377",
    "burp_en_standard": "05c3a4ee-46b9-4201-8c60-7b7e634967a2",
    "burninginsight_en_standard": "0bc56d67-544e-43ed-9fda-4b4571db0940",
    "popfizz_en_standard": "a242ad04-6d3d-4df6-bca0-52aa853d5b16",
    "orbitalstrike_en_standard": "f12e87b9-edb4-44e1-bd83-ec95695e4770",
    "obswand_en_standard": "74f37d3d-7b34-48f5-83c2-5934004ebba9",
    "ninjini_en_standard": "a9c621df-5940-43ec-aa0a-a77b28d8f4f9",
    "netherwarp_en_standard": "a492573b-bc10-4a05-a6d0-33effe945948",
    "abracastabra_en_standard": "5868b2b3-9239-482e-a3af-8a60e84f9bfa",
    "portalreset_en_standard": "89921f47-dc2a-41ea-8b63-7fbc01c26239",
    "healingelixir_en_standard": "637fb51b-2800-4296-aa6c-27d8303716a6",
    "powersurge_en_standard": "a7f12388-ad6b-450b-a68f-9f4a54c711e4",
    "goodiebag_en_standard": "53ee0b27-0e43-474e-9be8-2481ad70c835",
    "flick_en_standard": "84ab8b14-f079-476c-8d07-15b2e71015bf",
    "firstaid_en_standard": "1d5d3352-cb91-47ef-87e1-88cb16ce01ee",
    "energize_en_standard": "a72e8973-860b-4596-8121-f34ead79fb86",
    "elementalrage_en_standard": "da1cb8d1-08f9-4d4a-a37e-6df9042defa7",
    "skyironshield_en_standard": "64066574-c3e5-493d-948d-7090c68682c4",
    "crystalofclarity_en_standard": "ce15c835-195a-4186-8564-7554965e2f4c",
    "shinyhelmet_en_standard": "b202fbb7-90e1-4b1c-bb7b-65b1848c9561",
    "criticalcare_en_standard": "991a94d5-9225-4ac0-8a99-f4187eccd64f",
    "chalkalbatross_en_standard": "d3b0a345-572f-41be-8b10-d6a72e98d6ec",
    "break_en_standard": "31786e76-eccb-4087-acbf-bcf5b061b644",
    "portalblast_en_standard": "5af8f1de-c3ab-4a10-9c5e-f48652d3f629",
    "pitfight_en_standard": "9d1c4338-8960-43a0-89fe-b0b2dc7e758c",
    "northernlights_en_standard": "015a1ccc-e35f-4d91-9875-a80ad1c6227b",
    "bladedbracers_en_standard": "7bfc39fe-fc57-45b2-84b5-bff55cd6b6fa",
    "anvilrain_en_standard": "654f67de-dbf9-4ddf-b037-b5717ed88e7a",
    "anvilanche_en_standard": "b08e8c4c-b13e-454e-8b41-a6ece298cc06",
    "triggerhappy_en_standard": "69ce4f93-3e4e-4018-9773-0c2873fda0ff",
    "krankitup_en_standard": "9221133a-6e85-412c-b118-b13ed5b7e8c5",
    "kineticarmor_en_standard": "eca8c91e-6f2d-46f1-8e82-cf63233eaa0c",
    "jawbreaker_en_standard": "c605e8ee-9f5d-4c4d-9293-376c1462be93",
    "jackpot_en_standard": "b9f6db82-7a1d-432f-92f9-fe19d1c118ca",
    "mobilegenerator_en_standard": "3f24a733-b7d6-46da-88fb-3d75a3b72bd1",
    "haywire_en_standard": "56010a4f-408e-4aec-a347-2fd0b96b3a5b",
    "warlybirds_en_standard": "f38b5f30-7e0d-438e-aa7f-357abcde2814",
    "virtualram_en_standard": "59b9304e-f45d-46ca-9656-50dbdef95bf9",
    "forcefieldgenerator_en_standard": "f7f33969-da00-4285-b0bb-7cf36620b161",
    "thedoubleizer_en_standard": "dfbf7848-d229-4316-864f-2a3633123769",
    "surpriseatech_en_standard": "387e2a2c-227a-4f56-bf0e-e0ec17c928e8",
    "startingfromscrap_en_standard": "818dc115-510a-4acc-9eff-48ac4ca23125",
    "skylithiumsurge_en_standard": "4ee572e8-56b8-4a9b-a601-824a53c1ba92",
    "doyoufeellucky_en_standard": "1f6112ae-f93b-492c-a4bf-0a6fc89fedbf",
    "shortcircuit_en_standard": "eacd6ed6-e6cd-4b2f-972f-1dd34c213f01",
    "sabotage_en_standard": "9bc42b2c-fc61-40bf-bca9-35a05699f458",
    "rummage_en_standard": "9111a712-48c2-4745-9a0c-fd4c322ef9ec",
    "countdown_en_standard": "e703d5cf-610d-49d9-844d-654cfa353cd7",
    "copycat_en_standard": "dc1c1685-b7f3-421e-86aa-b70b361bac6a",
    "rockemsockem_en_standard": "d7255bbf-c4c8-43b2-8b35-4870fc7011f7",
    "cogofwar_en_standard": "5b45d39f-9777-4076-8f38-9d0a2c609054",
    "refuse_en_standard": "b0127994-ac33-4c52-9cee-014ac321ba86",
    "calltoarms_en_standard": "0d920b08-c7c5-4933-9ae5-922fadd9ae61",
    "putagunonit_en_standard": "55cf03b6-5c30-4882-bb9b-6b370eaa447f",
    "bowlofboom_en_standard": "c0864a37-6d72-428d-a8c7-1eb8e1e130de",
    "bombrero_en_standard": "65049ea5-ffa2-48f5-8bb5-f8525abfa6bb",
    "backblast_en_standard": "739dc199-9baa-4edf-b62e-7edccc5f0450",
    "armsdealer_en_standard": "2a9e03c5-7460-4b24-8675-9d7fdb2be603",
    "arkeyanbattlearmor_en_standard": "92549dcd-0daf-42f2-9b94-9db642bcb36d",
    "abouttoblow_en_standard": "ff47f1a8-3556-49e0-abd1-815711db563b",
    "portalreset_it_standard": "89921f47-dc2a-41ea-8b63-7fbc01c26239",
    "portalreset_fr_standard": "89921f47-dc2a-41ea-8b63-7fbc01c26239",
    "portalreset_es_standard": "89921f47-dc2a-41ea-8b63-7fbc01c26239",
    "portalreset_de_standard": "89921f47-dc2a-41ea-8b63-7fbc01c26239",
    "shadowcloak_en_standard": "19693de2-64de-45f2-8ba0-63f69b51889c",
    "amuletofhealing_en_standard": "492f904d-af0d-4c55-83c5-b14006b10dc8",
    "healingrain_en_standard": "3d55858a-5389-4da0-b100-15e6e5b3a706",
    "jinxed_en_standard": "1453bf4f-dd78-49f8-a9ce-5975d4320a1b",
    "kryptking_en_standard": "7f3438ce-2776-4cfa-b2b4-fe868ab90a77",
    "krakensbeak_en_standard": "44833a58-9bdc-43fd-8f27-d3766d2c7a0c",
    "lingeringlure_en_standard": "81d55c08-61c3-4ffa-b4eb-e9b82367091b",
    "leechingmist_en_standard": "68fcd516-3b21-40c0-8932-e6175cad90dd",
    "jellyfishsquall_en_standard": "1d7fc377-b5db-438c-9edc-a1fcb706f557",
    "impendingdoom_en_standard": "667c9a06-58bd-4e05-b948-63d8e4985ca5",
    "icestorm_en_standard": "223b6302-98d5-47ce-9599-10239c73511f",
    "monstermash_en_standard": "ce542b8f-ee08-4d8f-99e0-e8c39b473d47",
    "mineblown_en_standard": "9ce9654e-04ed-4e8d-9723-00c1de288e91",
    "hookshot_en_standard": "063b3187-0b0a-42f0-bbc8-e8ae9d39f0ab",
    "hex_en_standard": "70b05500-b389-4928-a214-fe77693e1818",
    "herecomesthewalrus_en_standard": "09f8c44f-7f0d-47ea-bf23-e4d7f5ce06be",
    "xl500scope_en_standard": "612f1ff0-6e5b-4afc-bbad-f481f2af3110",
    "whalewhomp_en_standard": "a29bb076-443a-4d23-a05c-da17c5f23307",
    "weaken_en_standard": "955df7a9-6a40-48f4-aa74-4c736f8ba935",
    "waterfall_en_standard": "90488466-4bb0-48ad-add5-477c27546338",
    "washbuckler_en_standard": "293406c2-896c-4333-8c95-6af61cd18014",
    "vampiricvile_en_standard": "e423b6d5-7e8b-433f-81c5-3d7f201d262f",
    "graveyardgrudgematch_en_standard": "896b8b45-032e-408d-96aa-19c5385807e7",
    "trickshot_en_standard": "1ca550b3-4c05-4e37-aeb6-7fe1cc3881aa",
    "gofish_en_standard": "4355bcd9-74c6-4059-84b5-92263d48f43e",
    "traptaniumarrow_en_standard": "9da1fb0e-7dfb-49d0-887a-42fec83e7d50",
    "trappedmaskermind_en_standard": "5d879cae-2413-4eaf-989c-f421cc0586ed",
    "touchofdarkness_en_standard": "9accc87b-f725-42d2-a01b-624d1451a0c4",
    "forgottenheadstone_en_standard": "9fe55014-2396-41a8-b178-92c1991732f6",
    "forebodingcurse_en_standard": "62e0a456-318a-45ee-a125-183a44091095",
    "tangledkelp_en_standard": "4720836c-6f7f-49a4-a0af-6cd4b9e551e5",
    "swarmwelcome_en_standard": "f0a7dd17-5143-42db-934a-908e0c6f6c49",
    "swapinfreezeblade_en_standard": "52fafc2f-f7f9-4f17-af78-e8fc9d4e85fe",
    "flashflood_en_standard": "cc331476-a9e0-4333-8062-8374d97cb8c0",
    "splishsplash_en_standard": "3c6c0d08-9b34-492b-b829-7e283ae5bbd5",
    "soulsurvivor_en_standard": "3523fb26-9adc-4dc3-b9e6-5b0c1b86d051",
    "everflowingfountain_en_standard": "a2f5c841-0468-466f-b965-8440b30e071d",
    "snapshot_en_standard": "676b2e66-aded-4232-8919-deb8ec0ad8fb",
    "electriceel_en_standard": "e8ccc434-c389-4743-bee2-4b8315634583",
    "douse_en_standard": "636529f2-26c6-4e2c-b385-9c1b0eb37d61",
    "discobrawl_en_standard": "18bbc5d6-375d-4a66-bc76-7889339461c5",
    "cuttingahead_en_standard": "ad30d73b-57f1-4a5a-bef6-2a7bed55a4f8",
    "showmethemummy_en_standard": "da173704-aab6-45ba-bf8d-997f4333ed48",
    "sharkattack_en_standard": "072a0c1d-2202-4519-9eb1-01a9ffafe402",
    "rust_en_standard": "9cba564b-e032-4f63-85bf-4872459e5ac8",
    "rollerbrawl_en_standard": "bdd83cbc-a27d-472d-ba1b-c9cf8cb32e1a",
    "cranialsmash_en_standard": "db929c52-6cb4-4284-adf6-62d6bee4309d",
    "rockrolld_en_standard": "4a5b49e4-3c78-4b6b-bfae-d4c04599131d",
    "riptide_en_standard": "f68934ef-42aa-4eb2-a17d-0d8f01db9d56",
    "closeshave_en_standard": "863e6cf8-24f4-457b-a6e9-e5c87b880921",
    "ridethewave_en_standard": "efeaea7d-7c7b-4186-8eff-e65bd4e6a9cc",
    "restlessspirit_en_standard": "ca6189b1-f047-4416-8962-eb36cb8ea82e",
    "canofkelp_en_standard": "c98bc659-6e94-4a94-a44f-2118eaabc282",
    "raiseyourhands_en_standard": "4da77873-c926-4c7e-95d7-1f15d94e0a24",
    "bubblingcauldron_en_standard": "1ca51516-386d-48c1-9ccf-c5291046d2ec",
    "bubblesnare_en_standard": "c56e7112-fbde-48af-8a8b-d4495d407296",
    "paralyzingink_en_standard": "01890173-bd0f-45f9-a34d-60504ea9c1b9",
    "boo_en_standard": "a75f598f-7ee4-4075-ad8c-782d2dfbb57f",
    "bladesofgory_en_standard": "98796408-57d4-4c58-a389-d526e3b6472f",
    "biggerisbetter_en_standard": "f3274403-99d4-44eb-a57f-32447da288c0",
    "batattack_en_standard": "15363836-df33-43d4-970d-3e4e905b1236",

    # --- Cibles ajoutées (résolues avec battlecast-definitions.txt) ---
    # Correspondances sûres : le nom de la cible = le nom de la carte collectable.
    "hothead_en_standard": "dead67fa-a67b-4d9b-88eb-6d9e11c4c35f",          # Hot Head (Skylander)
    "brimstone_en_standard": "7b8f71c0-58da-4830-9569-24320ac3540e",        # Brimstone (Ultimate)
    "ninjastrike_en_standard": "e2e373fc-06da-404f-9658-9592e2e187f4",      # Ninja Strike
    "abracaboom_en_standard": "7463eb05-ce47-4a1d-b145-fa8aa47ab422",       # Abracaboom
    "ghostswords_en_standard": "26ccd697-5cfe-4ce5-934d-a2095adaf90c",      # Ghost Swords
    "shieldofelements_en_standard": "cc06af24-d0a4-42a5-bd7c-590a7134a7ad", # Shield of Elements
    "stoke_en_standard": "25758269-0bae-476d-bef0-fa58d868e12c",            # Stoke the Flame
    "mad_en_standard": "d9c76005-e81b-4dda-b69c-266de8ba9852",              # Mad Energy
    "thermal_en_standard": "dd795121-ee53-4c1c-97c2-1a61eedd4447",          # Thermal Vent
    "temperature_en_standard": "0c0b487b-0ca2-4fd1-a5f1-8ef30e5d717f",      # Temperature Tantrum
    "snow_en_standard": "6b2099d1-8b0d-4365-b8af-42139f2d8ce6",             # Snow Blind
    "lights_en_standard": "57dda2db-a974-40e7-ade4-804e723b3a38",           # Lights Out
    "tidal_en_standard": "e8c23432-068a-4706-8ae8-8992438245f8",            # Tidal Wave
    # HYPOTHÈSE : les cibles "bigg" semblent être des cartes promo grand format.
    # Associées au personnage / à la carte correspondante (à vérifier en scannant).
    "sonicboombigg_en_standard": "b6bc585c-3ae5-4467-b0be-9e6853e8c6cf",     # Sonic Boom
    "prismbreakbigg_en_standard": "bb7c11cd-63e3-48a3-89c7-b376133a3a9f",    # Prism Break
    "hotheadbigg_en_standard": "e2255f59-f9b9-45ca-a771-8b8310a0f71a",       # Hot Head Obsidian
    "triggerhappybigg_en_standard": "676d1eea-748c-483e-9c0e-f493324939e7",  # Trigger Happy High Noon
    "sonicboomspellbigg_standard": "51417d66-77b3-4a96-a9a1-d51e9dd9f377",   # carte Sonic Boom
    "prismbreakspellbigg_en_standard": "57c04ed9-0c03-47d8-ac28-92884c7c4b32" # carte Prism Break
}

# ============================================================
# DEFINITIONS : CHARACTERS / CARDS
# ============================================================

def load_definitions():
    if not os.path.exists(DEFINITIONS_FILE):
        print("ERREUR : battlecast-definitions.txt introuvable")
        print(DEFINITIONS_FILE)
        return [], [], []

    try:
        with open(DEFINITIONS_FILE, "r", encoding="utf-16") as f:
            text = f.read()
    except UnicodeError:
        try:
            with open(DEFINITIONS_FILE, "r", encoding="utf-8") as f:
                text = f.read()
        except Exception as e:
            print("ERREUR lecture definitions :", e)
            return [], [], []
    except Exception as e:
        print("ERREUR lecture definitions :", e)
        return [], [], []

    text = with_extra_cards(text)
    character_ids = re.findall(
        r"BATTLECAST_CHARDEF\s+\|\s+"
        r"([0-9a-fA-F\-]{36})\s+\|",
        text
    )
    character_ids = list(dict.fromkeys(character_ids))

    all_card_ids = re.findall(
        r"BATTLECAST_CARDDEF\s+\|\s+"
        r"([0-9a-fA-F\-]{36})\s+\|",
        text
    )
    all_card_ids = list(dict.fromkeys(all_card_ids))

    record_pattern = re.compile(
        r'(?=09-13 \d\d:\d\d:\d\d\.\d{3}\s+'
        r'\d+\s+\d+\s+I Unity\s+:\s+'
        r'BATTLECAST_(?:CHARDEF|CARDDEF)\s+\|\s+)'
    )

    records = record_pattern.split(text)
    collectable_card_ids = []

    for record in records:
        if "BATTLECAST_CARDDEF" not in record:
            continue

        record = record.replace("\r", "").replace("\n", "")

        match = re.search(
            r'BATTLECAST_CARDDEF\s+\|\s+'
            r'([0-9a-fA-F\-]{36})\s+\|\s+'
            r'(.*)',
            record
        )

        if not match:
            continue

        def_id = match.group(1)
        partial_json = match.group(2)

        if '"IsCollectable":true' not in partial_json:
            continue

        card_type_match = re.search(r'"CardType":(\d+)', partial_json)
        if card_type_match:
            card_type = int(card_type_match.group(1))

            # Types exclus observés précédemment
            if card_type in (64, 128):
                continue

        if def_id not in collectable_card_ids:
            collectable_card_ids.append(def_id)

    return character_ids, all_card_ids, collectable_card_ids


ALL_CHARACTERS, ALL_CARDS, COLLECTABLE_CARDS = load_definitions()

print("Personnages détectés :", len(ALL_CHARACTERS))
if SINGLE_CARDS:
    print("Cartes seules :", ", ".join(str(c.get("Title", d)) for d, c in SINGLE_CARDS.items()))
if EXTRA_CARDS:
    print("Cartes en plus :", ", ".join(c.get("name", d) for d, c in EXTRA_CARDS.items()))
print("Cartes totales détectées :", len(ALL_CARDS))
print("Cartes collectables détectées :", len(COLLECTABLE_CARDS))
print("Total inventaire :", len(ALL_CHARACTERS) + len(ALL_CARDS))


INACTIVE_SET_ID = "1002"


def load_collectable_cards_by_rarity():
    """Extrait les cartes collectables par rareté depuis le dump de définitions."""
    result = {
        "common": [],
        "rare": [],
        "epic": [],
        "ultimate": []
    }

    if not os.path.exists(DEFINITIONS_FILE):
        return result

    try:
        try:
            with open(DEFINITIONS_FILE, "r", encoding="utf-16") as f:
                raw = f.read()
        except UnicodeError:
            with open(DEFINITIONS_FILE, "r", encoding="utf-8") as f:
                raw = f.read()
    except Exception as e:
        print("ERREUR lecture raretés cartes :", e)
        return result

    # Les dumps peuvent être coupés sur plusieurs lignes de logcat.
    # On repère chaque début de définition puis on analyse jusqu'à la suivante.
    chunks = re.split(
        r'(?=BATTLECAST_CARDDEF\s+\|\s+[0-9a-fA-F\-]{36}\s+\|)',
        raw.replace("\r", "").replace("\n", "")
    )

    for chunk in chunks:
        m_id = re.search(
            r'BATTLECAST_CARDDEF\s+\|\s+([0-9a-fA-F\-]{36})\s+\|',
            chunk
        )
        if not m_id:
            continue

        def_id = m_id.group(1)

        if def_id not in COLLECTABLE_CARDS:
            continue

        # Le jeu n'active que le set 1 ("activesets" dans /config). Les 32 cartes
        # "reward" du set 1002 n'ont jamais ete distribuees : pas de tirage.
        m_set = re.search(r'"SetId":(\d+)', chunk)
        if m_set and m_set.group(1) == INACTIVE_SET_ID:
            continue

        m_rarity = re.search(r'"CardRarity":"([^"]+)"', chunk, re.IGNORECASE)
        if not m_rarity:
            continue

        rarity = m_rarity.group(1).lower()
        if rarity in result and def_id not in result[rarity]:
            result[rarity].append(def_id)

    print(
        "Wheel rarities :",
        "common", len(result["common"]),
        "| rare", len(result["rare"]),
        "| epic", len(result["epic"]),
        "| ultimate", len(result["ultimate"])
    )
    return result


WHEEL_CARDS_BY_RARITY = load_collectable_cards_by_rarity()


# Skylanders collectables : raretes extraites directement du runtime.
# Le gros dump BATTLECAST_CHARDEF est tronque par logcat avant CardRarity,
# donc cette table courte est la source fiable pour les packs.
SKYLANDERS_BY_RARITY = {'common': ['70b05500-b389-4928-a214-fe77693e1818', 'bb7c11cd-63e3-48a3-89c7-b376133a3a9f', '253bbb34-e9f7-4aeb-ba75-b799f67cb382', '676b2e66-aded-4232-8919-deb8ec0ad8fb', 'b6bc585c-3ae5-4467-b0be-9e6853e8c6cf', '8a83f018-911b-4105-8b93-a7d4fec28909', '34bbc5b7-d8f5-4083-a483-2b17c18fe42f', '4c536f7f-c3e0-4b1d-a704-d1334b954ff2', '91562cde-4fb1-4573-8577-7138a61f5c5c', '69ce4f93-3e4e-4018-9773-0c2873fda0ff', '676d1eea-748c-483e-9c0e-f493324939e7'], 'rare': ['c43f8ff1-e626-434a-b7cd-f59c37877188', '5fa4d61b-c9b5-49d7-b3a8-e1d027caba8e', 'dead67fa-a67b-4d9b-88eb-6d9e11c4c35f', 'e2255f59-f9b9-45ca-a771-8b8310a0f71a', 'c605e8ee-9f5d-4c4d-9293-376c1462be93', '49c037d5-b4a8-4098-8108-a74ca0114267', 'a242ad04-6d3d-4df6-bca0-52aa853d5b16', 'f68934ef-42aa-4eb2-a17d-0d8f01db9d56', 'bdd83cbc-a27d-472d-ba1b-c9cf8cb32e1a'], 'epic': [], 'ultimate': ['e703d5cf-610d-49d9-844d-654cfa353cd7', '61cec597-2186-4ac2-b307-cffc32651b2e', 'c811766b-e48e-4eec-a627-0cf678177b3d', '7f3438ce-2776-4cfa-b2b4-fe868ab90a77', 'a9c621df-5940-43ec-aa0a-a77b28d8f4f9', '41aab9f2-b16d-42c3-8325-ff4b44a36d92', '293406c2-896c-4333-8c95-6af61cd18014', '8d920b12-a0cf-4911-a541-f9f82f93dfb5']}


def get_pack_pool_by_rarity(rarity):
    """Pool packs uniquement : cartes collectables + Skylanders de meme rarete."""
    return list(dict.fromkeys(
        list(WHEEL_CARDS_BY_RARITY.get(rarity, []))
        + list(SKYLANDERS_BY_RARITY.get(rarity, []))
    ))


def make_card_instance(def_id, card_variant=0):
    return {
        "defId": def_id,
        "playerId": "local-player",
        "cardVariant": int(card_variant),
        "level": 1,
        "heroicLevel": 0,
        "maxXp": 100,
        "earnedXp": 0,
        "levelUpPrice": 0
    }


def empty_display_reward():
    return {
        "groups": [],
        "unGrouped": [],
        "coinUps": []
    }


def choose_wheel_card(rarity):
    pool = WHEEL_CARDS_BY_RARITY.get(rarity, [])
    if not pool:
        pool = COLLECTABLE_CARDS
    return random.choice(pool) if pool else None


def get_daily_featured_cards():
    """
    Recrée les 3 Featured Cards quotidiennes.
    La vidéo d'origine montre typiquement 2 Common + 1 Rare.
    Prix restaurés ici :
      - Common : 50 coins
      - Common : 50 coins
      - Rare   : 65 coins
    La sélection est déterministe pour une même date.
    """
    day_key = get_daily_wheel_key()
    seed_bytes = hashlib.sha256(
        ("battlecast-featured-" + day_key).encode("utf-8")
    ).digest()
    rng = random.Random(int.from_bytes(seed_bytes[:8], "big"))

    pools = [
        list(WHEEL_CARDS_BY_RARITY.get("common", [])),
        list(WHEEL_CARDS_BY_RARITY.get("common", [])),
        list(WHEEL_CARDS_BY_RARITY.get("rare", [])),
    ]
    prices = [50, 50, 65]

    chosen = []
    used = set()

    for pool, price in zip(pools, prices):
        pool = [x for x in pool if x not in used]
        if not pool:
            pool = [x for x in COLLECTABLE_CARDS if x not in used]
        if not pool:
            continue

        def_id = rng.choice(pool)
        used.add(def_id)
        chosen.append({
            "defId": def_id,
            "cardVariant": 0,
            "price": price
        })

    return day_key, chosen


def normalize_featured_state():
    today = get_daily_wheel_key()
    if FEATURED_STATE.get("date") != today:
        FEATURED_STATE["date"] = today
        FEATURED_STATE["purchasedDefIds"] = []


def get_free_pack_status():
    today = get_daily_wheel_key()
    claimed_today = str(FREE_PACK_STATE.get("lastClaimDate", "") or "") == today
    next_midnight = get_next_local_midnight_epoch()

    return {
        "available": not claimed_today,
        "nextPayout": next_midnight,
        "alertTime": next_midnight,
        "reminderTime": next_midnight
    }


def build_daily_free_pack_cards():
    """
    Mini pack quotidien de 3 cartes.
    Le client utilise l'animation ThreeCardFreePack pour 3 cartes.
    La composition exacte d'origine n'est pas connue, donc on utilise ici
    une sélection quotidienne stable : 2 Common + 1 Rare.
    """
    day_key = get_daily_wheel_key()
    seed_bytes = hashlib.sha256(
        ("battlecast-free-pack-" + day_key).encode("utf-8")
    ).digest()
    rng = random.Random(int.from_bytes(seed_bytes[:8], "big"))

    rarities = ["common", "common", "rare"]
    chosen = []
    used = set()

    for rarity in rarities:
        pool = [
            x for x in WHEEL_CARDS_BY_RARITY.get(rarity, [])
            if x not in used
        ]
        if not pool:
            pool = [x for x in COLLECTABLE_CARDS if x not in used]
        if not pool:
            continue

        def_id = rng.choice(pool)
        used.add(def_id)
        chosen.append(def_id)

    return chosen


def get_featured_response():
    normalize_featured_state()
    day_key, cards = get_daily_featured_cards()
    purchased = set(FEATURED_STATE.get("purchasedDefIds", []) or [])

    result = []
    for card in cards:
        item = dict(card)
        item["purchaseAllowed"] = card["defId"] not in purchased
        result.append(item)

    return {
        "expiryTime": get_next_local_midnight_epoch(),
        "featuredCards": result
    }


def _date_from_key(value):
    try:
        return time.strptime(value, "%Y-%m-%d")
    except Exception:
        return None


def _day_number(value):
    parsed = _date_from_key(value)
    if parsed is None:
        return None
    return int(time.mktime(parsed) // 86400)


def get_next_local_midnight_epoch():
    now = time.localtime()
    tomorrow_midnight = time.mktime((
        now.tm_year,
        now.tm_mon,
        now.tm_mday + 1,
        0, 0, 0,
        0, 0, -1
    ))
    return int(tomorrow_midnight)


def normalize_wheel_streak():
    """Reset la série si le joueur a raté au moins un jour."""
    today = get_daily_wheel_key()
    last_free = str(WHEEL_STATE.get("lastFreeSpinDate", "") or "")

    if not last_free or last_free == today:
        return

    today_num = _day_number(today)
    last_num = _day_number(last_free)

    if today_num is None or last_num is None or today_num - last_num > 1:
        WHEEL_STATE["consecutiveSpin"] = 0


def get_wheel_status():
    normalize_wheel_streak()

    today = get_daily_wheel_key()
    free_taken = WHEEL_STATE.get("lastFreeSpinDate") == today
    paid_taken = WHEEL_STATE.get("paidSpinDate") == today
    consecutive = max(0, min(4, int(WHEEL_STATE.get("consecutiveSpin", 0) or 0)))

    # Le 5e jour est une Super Spin : quatre jours déjà complétés,
    # puis la prochaine free spin utilise la super roue.
    has_super = (not free_taken) and consecutive >= 4

    if not free_taken:
        can_spin = True
        next_price = 0
    elif not paid_taken:
        can_spin = int(PLAYER_DATA.get("coins", 0) or 0) >= 50
        next_price = 50
    else:
        can_spin = False
        next_price = 0

    return {
        "today": today,
        "free_taken": free_taken,
        "paid_taken": paid_taken,
        "consecutive": consecutive,
        "has_super": has_super,
        "can_spin": can_spin,
        "next_price": next_price,
        "next_midnight": get_next_local_midnight_epoch()
    }


def mark_wheel_spin_used(was_free, was_super):
    today = get_daily_wheel_key()

    if was_free:
        if was_super:
            # Fin du cycle de 5 jours.
            WHEEL_STATE["consecutiveSpin"] = 0
        else:
            WHEEL_STATE["consecutiveSpin"] = min(
                4,
                int(WHEEL_STATE.get("consecutiveSpin", 0) or 0) + 1
            )
        WHEEL_STATE["lastFreeSpinDate"] = today
    else:
        WHEEL_STATE["paidSpinDate"] = today


def get_daily_wheel_key():
    """Date locale du serveur, utilisée comme rotation quotidienne."""
    return time.strftime("%Y-%m-%d", time.localtime())


def build_daily_wheel():
    """
    Construit une roue stable pour toute la journée :
      - exactement 1 pack
      - 20 coins
      - 50 coins
      - 7 cartes
      - Epic non garantie
      - Ultimate possible mais rare

    La même date donne exactement la même composition, même après
    redémarrage du serveur. Le lendemain, une nouvelle roue est générée.
    """
    day_key = get_daily_wheel_key()

    # Seed stable entre les processus Python (contrairement à hash()).
    digest = hashlib.sha256(
        ("battlecast-wheel-" + day_key).encode("utf-8")
    ).digest()
    seed = int.from_bytes(digest[:8], "big")
    rng = random.Random(seed)

    def roll_rarity():
        # Approximation de distribution en attendant de retrouver
        # les probabilités officielles du backend d'origine.
        roll = rng.random()
        if roll < 0.55:
            return "common"
        if roll < 0.83:
            return "rare"
        if roll < 0.97:
            return "epic"
        return "ultimate"

    prize_type_for_rarity = {
        "common": 1,
        "rare": 2,
        "epic": 3,
        "ultimate": 4
    }

    wheel = [
        {"prizeType": 13, "value": 0, "rarity": None},  # PACK
        {"prizeType": 0, "value": 20, "rarity": None},
        {"prizeType": 0, "value": 50, "rarity": None}
    ]

    for _ in range(7):
        rarity = roll_rarity()
        wheel.append({
            "prizeType": prize_type_for_rarity[rarity],
            "value": 0,
            "rarity": rarity
        })

    rng.shuffle(wheel)
    return day_key, wheel


def get_daily_wheel():
    day_key, wheel = build_daily_wheel()
    return day_key, wheel


def build_daily_super_wheel():
    """Super roue quotidienne : approximation plus généreuse du backend original."""
    day_key = get_daily_wheel_key()

    digest = hashlib.sha256(
        ("battlecast-superwheel-" + day_key).encode("utf-8")
    ).digest()
    seed = int.from_bytes(digest[:8], "big")
    rng = random.Random(seed)

    # Toujours 1 pack, puis principalement Rare/Epic/Ultimate.
    wheel = [
        {"prizeType": 13, "value": 0, "rarity": None},
        {"prizeType": 2, "value": 0, "rarity": "rare"},
        {"prizeType": 2, "value": 0, "rarity": "rare"},
        {"prizeType": 3, "value": 0, "rarity": "epic"},
        {"prizeType": 3, "value": 0, "rarity": "epic"},
        {"prizeType": 3, "value": 0, "rarity": "epic"},
        {"prizeType": 3, "value": 0, "rarity": "epic"},
        {"prizeType": 4, "value": 0, "rarity": "ultimate"},
        {"prizeType": 4, "value": 0, "rarity": "ultimate"},
        {"prizeType": 0, "value": 100, "rarity": None}
    ]

    rng.shuffle(wheel)
    return day_key, wheel


def get_daily_super_wheel():
    return build_daily_super_wheel()


def add_digital_card_copy(def_id):
    """Ajoute une copie numérique et la mémorise pour les prochains démarrages."""
    if not def_id:
        return

    def_id = str(def_id)

    # Source de vérité persistante.
    new_count = int(DIGITAL_CARDS.get(def_id, 0) or 0) + 1
    DIGITAL_CARDS[def_id] = new_count

    # Un Skylander gagné en pack va dans "characters", pas dans "cards".
    # Avant, il était ajouté aux cartes puis disparaissait au redémarrage
    # (build_digital_card_inventory ne garde que les IDs de ALL_CARDS).
    is_character = def_id in ALL_CHARACTERS and def_id not in ALL_CARDS
    list_key = "characters" if is_character else "cards"
    count_key = "characterCount" if is_character else "cardCount"

    items = PLAYER_DATA.get(list_key, [])
    existing = next(
        (item for item in items if item.get("defId") == def_id),
        None
    )

    if existing is None:
        existing = make_xp_info(def_id, True)
        items.append(existing)

    ownership = existing.setdefault("ownership", {}).setdefault("owned", {})
    ownership["digitalCount"] = new_count
    ownership.setdefault("physicalCount", 0)

    PLAYER_DATA[list_key] = items
    PLAYER_DATA[count_key] = len(items)
    if is_character and OWNED_CHARACTERS is not None:
        OWNED_CHARACTERS.add(def_id)

    print(
        "DIGITAL CARD ->",
        def_id,
        "| copies =", new_count,
        flush=True
    )


# ============================================================
# BATTLE PACKS
# ============================================================

BATTLE_PACK_PRICE = 500

# Reconstruction basée sur les deux vitrines du Store :
# 4 Rare + 2 Epic/Ultimate + 3 cartes fixes mises en avant.
BATTLE_PACK_FIXED_CARDS = {
    "battlepack1": [
        "91562cde-4fb1-4573-8577-7138a61f5c5c",  # Stormblade
        "34bbc5b7-d8f5-4083-a483-2b17c18fe42f",  # Spyro
        "676b2e66-aded-4232-8919-deb8ec0ad8fb",  # Snap Shot
    ],
    "battlepack2": [
        "253bbb34-e9f7-4aeb-ba75-b799f67cb382",  # Smash Hit
        "69ce4f93-3e4e-4018-9773-0c2873fda0ff",  # Trigger Happy
        "70b05500-b389-4928-a214-fe77693e1818",  # Hex
    ],
}


def build_battle_pack_cards(sku_id):
    fixed_cards = list(BATTLE_PACK_FIXED_CARDS.get(str(sku_id), []))
    if len(fixed_cards) != 3:
        return None

    # Les six cartes aléatoires sont uniques dans un même pack.
    used = set(fixed_cards)

    rare_pool = [
        x for x in get_pack_pool_by_rarity("rare")
        if x not in used
    ]
    if len(rare_pool) < 4:
        return None

    rare_cards = random.sample(rare_pool, 4)
    used.update(rare_cards)

    high_pool = [
        x
        for rarity in ("epic", "ultimate")
        for x in get_pack_pool_by_rarity(rarity)
        if x not in used
    ]
    if len(high_pool) < 2:
        return None

    high_cards = random.sample(high_pool, 2)

    # Les 6 premières cartes forment les 3 paires spéciales attendues
    # par l'animation Battle Pack. Les 3 cartes fixes restent non groupées.
    return rare_cards + high_cards + fixed_cards


def purchase_battle_pack(sku_id):
    sku_id = str(sku_id)
    if sku_id not in BATTLE_PACK_FIXED_CARDS:
        return None, "unknown_sku"

    current_coins = int(PLAYER_DATA.get("coins", 0) or 0)
    if current_coins < BATTLE_PACK_PRICE:
        return None, "not_enough_coins"

    def_ids = build_battle_pack_cards(sku_id)
    if not def_ids or len(def_ids) != 9:
        return None, "pack_generation_failed"

    PLAYER_DATA["coins"] = current_coins - BATTLE_PACK_PRICE

    pack_cards = []
    for def_id in def_ids:
        pack_cards.append(make_card_instance(def_id, 0))
        add_digital_card_copy(def_id)

    details = {
        "packs": [{
            "cards": pack_cards,
            "displayOptions": {
                "groups": [[0, 1], [2, 3], [4, 5]],
                "unGrouped": [6, 7, 8],
                "coinUps": []
            }
        }],
        "cards": [],
        "gold": [],
        "goldenPoints": [],
        "goldenTickets": [],
        "achievementType": {
            "Key": 0,
            "Value": ""
        }
    }

    reward_id = "battle-pack-" + uuid.uuid4().hex
    reward_payload = {
        "type": 2,
        "details": details,
        "quests": [],
        "createTime": int(time.time() * 1000)
    }

    LOCKER[reward_id] = reward_payload
    save_progress()

    print(
        "BATTLE PACK PURCHASE ->",
        sku_id,
        "| price =", BATTLE_PACK_PRICE,
        "| cards =", def_ids,
        "| coins left =", PLAYER_DATA["coins"],
        "| locker =", reward_id,
        flush=True
    )

    return {
        "currentRewardId": reward_id,
        "unopenedRewards": {
            reward_id: reward_payload
        }
    }, "ok"


# ============================================================
# BOOSTER PACK
# ============================================================

BOOSTER_PACK_PRICE = 500

def build_booster_pack_cards():
    """8 cartes : 5 Common + 2 Rare + 1 Epic/Ultimate."""
    chosen = []
    used = set()

    for rarity, count in (("common", 5), ("rare", 2)):
        pool = [x for x in get_pack_pool_by_rarity(rarity) if x not in used]
        if len(pool) < count:
            return None
        picks = random.sample(pool, count)
        chosen.extend(picks)
        used.update(picks)

    # Les sources historiques garantissent une Epic ou Ultimate, sans imposer
    # ici une probabilité Ultimate non confirmée. Tirage sur le pool combiné.
    high_pool = [
        x for rarity in ("epic", "ultimate")
        for x in get_pack_pool_by_rarity(rarity)
        if x not in used
    ]
    if not high_pool:
        return None
    chosen.append(random.choice(high_pool))
    return chosen

def purchase_booster_pack():
    current_coins = int(PLAYER_DATA.get("coins", 0) or 0)
    if current_coins < BOOSTER_PACK_PRICE:
        return None, "not_enough_coins"

    def_ids = build_booster_pack_cards()
    if not def_ids or len(def_ids) != 8:
        return None, "pack_generation_failed"

    PLAYER_DATA["coins"] = current_coins - BOOSTER_PACK_PRICE
    pack_cards = []
    for def_id in def_ids:
        pack_cards.append(make_card_instance(def_id, 0))
        add_digital_card_copy(def_id)

    details = {
        "packs": [{
            "cards": pack_cards,
            "displayOptions": {
                "groups": [],
                "unGrouped": list(range(8)),
                "coinUps": []
            }
        }],
        "cards": [], "gold": [], "goldenPoints": [], "goldenTickets": [],
        "achievementType": {"Key": 0, "Value": ""}
    }

    reward_id = "booster-pack-" + uuid.uuid4().hex
    reward_payload = {
        "type": 2, "details": details, "quests": [],
        "createTime": int(time.time() * 1000)
    }
    LOCKER[reward_id] = reward_payload
    save_progress()
    print("BOOSTER PACK PURCHASE -> price =", BOOSTER_PACK_PRICE,
          "| cards =", def_ids, "| coins left =", PLAYER_DATA["coins"],
          "| locker =", reward_id, flush=True)
    return {
        "currentRewardId": reward_id,
        "unopenedRewards": {reward_id: reward_payload}
    }, "ok"


# ============================================================
# MISSION REWARDS
#
# Dump original du jeu :
#   RewardType 1 = COINS
#
# Chaque position de la liste correspond au palier d'étoile :
#   index 0 = récompense 1 étoile
#   index 1 = récompense 2 étoiles
#   index 2 = récompense 3 étoiles
#
# Une liste vide = aucune récompense définie pour cette mission.
# ============================================================

MISSION_REWARDS = {'6e904035-0105-4403-9232-6ad52135f62b': [0, 5, 15],
 'c1b05e9d-0d6e-4a57-9d58-0aaeb7c1b9b9': [0, 5, 15],
 'e85469b3-954e-4849-97bc-e222cfdc3d63': [5, 10, 15],
 '6b565727-5576-4de4-a733-194a746b880f': [0, 5, 15],
 '3ebe015b-2e6e-4d01-9b9a-23f0250ec25b': [0, 5, 15],
 'feb8978e-9e6c-4455-aeb3-e0c25ae5f664': [10, 15, 25],
 '49d6907e-d0ab-4e3c-8300-72efa64c897b': [0, 5, 15],
 '3a1d65c7-8ecb-4202-a768-36f154814e5c': [30, 40, 50],
 'd22ed554-14dc-4216-a9aa-391515635439': [0, 5, 15],
 '02b8c238-c5a8-49c9-9519-ae5e52f4b455': [0, 5, 15],
 'f7c0178b-7b54-4420-8494-896090a8615d': [5, 10, 15],
 '27c13b38-7b83-4362-9c8d-9a81aadff94f': [0, 5, 15],
 '9f9d5c61-8d45-410e-8e45-62ff41c378fb': [0, 5, 15],
 '160eeeb9-46b3-4e44-9721-8859928afc8b': [10, 15, 25],
 'cf1213cb-1c5f-4aad-893d-034254f17ec5': [0, 5, 15],
 '8dfc3f89-14b1-4eba-96d0-02e310f472a1': [30, 40, 50],
 'df822dcf-c9fe-4acb-aded-22c64077f59d': [0, 5, 15],
 '38277944-6232-4bce-ac60-c0d58acd11a4': [0, 5, 15],
 '27018626-3e3c-4416-a4f7-239e5489a584': [5, 10, 15],
 '4eec0ccb-9ba1-4538-aa61-39590056acf7': [0, 5, 15],
 '55408e67-c53e-4424-880a-2a7f8449a7e0': [0, 5, 15],
 '422f2653-d69c-4f6d-aa50-7e598a220e73': [10, 15, 25],
 '6a2ba821-4f87-4efb-9135-30452baa5b71': [0, 5, 15],
 'e0fd5ae0-9529-4e28-94eb-602f5823511b': [30, 40, 50],
 '1bb1e594-3e13-435a-8e10-2a7eae5a15d1': [5, 10, 15],
 '84179add-e2fd-4838-8847-9d4df0eacd97': [10, 15, 35],
 '7409fc54-0427-42cf-a73e-899982edde6e': [10, 15, 35],
 'cc2ea5f2-6755-4a88-8475-9da32b2835d4': [10, 15, 35],
 'eda2e196-934c-4e90-a668-ac1f50c0bf99': [15, 35, 100],
 '603c0bc0-2982-49e1-b90b-07c8f80ea291': [5, 10, 15],
 '70887273-0d0a-4dc9-8c4c-f68b1881394b': [5, 10, 20],
 'b7b93186-9af7-4d1e-812d-30cf6fec7aa5': [5, 10, 20],
 'ae68d591-16af-4c93-af32-f801eb9a77e3': [5, 10, 20],
 '2cdb81e6-e11c-43a0-9169-d9929ce3c614': [5, 10, 20],
 '5401d9a5-1224-49c8-8a45-d849c432af86': [5, 10, 20],
 '77ad2b90-fc39-41e0-b029-e1c78156d52b': [5, 10, 20],
 '962eef1f-50cb-49a0-9cdb-2ff8dc262985': [10, 15, 35],
 'e99e8d1c-c908-4259-bf3d-f3199847d3b7': [0, 5, 15],
 '17537feb-4b67-474a-aee8-4b007b3f56d0': [0, 5, 15],
 'a90a2430-76f2-48a8-a9a0-e8bb2381065e': [5, 10, 15],
 'd7334814-95c9-4031-8e70-dd791a0ab224': [0, 5, 15],
 '17a2db75-717f-40ea-8722-fc29c481c104': [0, 5, 15],
 'e2163074-ddda-4c09-b443-d4951ab40a6e': [10, 15, 25],
 '81e90b07-5de9-4e64-b7d1-902b15cd7aff': [0, 5, 15],
 'f341cbfd-5bdd-4509-be3c-a744c8a8bfbd': [30, 40, 50],
 '77809d8e-feec-4a84-9f70-e4d4eba3686a': [0, 5, 15],
 'bacbf4ef-5a6c-49b2-b1aa-8afd9dd78a06': [0, 5, 15],
 '91eaa351-20a4-44c5-a74a-e3b4cd220ccf': [5, 10, 15],
 'effdc88e-dd86-4a48-a535-e452266a77ca': [0, 5, 15],
 'ab638ad1-86cd-4162-a6f4-660f67ea5071': [0, 5, 15],
 'ab02329f-bfda-4dc9-8826-f92688398f8d': [10, 15, 25],
 'bf321df8-e20a-4592-b900-f47d0b69882f': [0, 5, 15],
 '79579d77-9984-4a93-9748-f0885a008af7': [30, 40, 50],
 '4f76d3a2-048a-47d0-9f6b-393f16ef23a3': [0, 5, 15],
 'e847feaa-0338-46d1-9510-ebef954d9229': [0, 5, 15],
 '5c71377c-d660-4f1c-a01b-0b75bd484c06': [5, 10, 15],
 'be33255f-ce07-4b86-bbf0-26ad2547a924': [0, 5, 15],
 '5cae1fff-d64f-4cad-8760-99126ad6df99': [0, 5, 15],
 'f6cba38f-7ad6-4ccb-8d05-8fa1ad107b8b': [10, 15, 25],
 '1eef6f13-bb73-46ab-9aeb-ea7fac460b6c': [0, 5, 15],
 'e9938e4c-38f7-4501-89dd-19c50a612310': [30, 40, 50],
 'b02a9406-620d-49da-8517-ec101af167fe': [0, 5, 15],
 '9658657f-03c9-47d1-9180-c0a6483c0b52': [0, 5, 15],
 '0ede05c9-663a-4171-95e7-68eea2d9aebf': [5, 10, 15],
 '7c1bdb30-bb49-429d-9c53-78f39370c88a': [0, 5, 15],
 '9acf9706-05d0-4b68-8770-aa2c07620f7b': [0, 5, 15],
 'ef326cca-82e2-40f5-9e87-92ea37735630': [10, 15, 25],
 '8f809382-0226-46f6-81e7-f6b10ccdfe59': [0, 5, 15],
 'c51f0e50-ccea-48f4-86cd-0f76d87144c0': [30, 40, 50],
 '1bf8a98e-040f-44c5-89fb-7a8dbcc171f2': [0, 5, 15],
 '2bc6dfa5-5369-425b-a21c-40a53705c4d5': [0, 5, 15],
 '8885f2c1-6d64-4006-997e-6eba77f16077': [5, 10, 15],
 '17a0713a-1649-47d5-8918-1ddbf3a39a28': [0, 5, 15],
 'c0dd5187-a9e2-4148-a1b7-e95faabbe595': [0, 5, 15],
 '4e2ad72f-e53f-40bb-a55e-5521409ce0c4': [10, 15, 25],
 'dfdc4d54-5f05-4a36-8361-a67c90072f68': [0, 5, 15],
 '17f32c84-dd50-4eda-9fd3-850daacab189': [30, 40, 50],
 '4da14acb-bbea-44af-b003-b771d376c8b9': [],
 'cbe81e26-a4e7-4916-b82e-e184e448b2c7': [],
 '7ad5e0fa-72ff-4bb5-a284-dc63c1acde93': [],
 '82a9b848-f661-4ae3-a34d-a25af245157b': [],
 '0f5d63b3-624f-4740-8522-6f9d3bc8e20a': [],
 '41076f5c-121f-45fd-9c5f-9bf37ebdd3b9': [],
 '5997f82c-5a5a-46c9-be22-bb6f14a33765': [],
 'e4d798ae-447e-4668-9cfc-ad4325f6a624': [],
 '4d146d3d-2e43-47a9-adf3-1a2dcbd217c0': [],
 '3c91a3d9-e0f9-4476-947a-999a1b81f4bd': [50],
 '39d59236-0c55-4a08-84dc-a763f0ccd3cd': [],
 '3abb042e-bd28-4756-ac80-68f1927305c5': [10],
 'b19a1f04-c4fe-4297-a593-f99b88651072': [10],
 '26975df4-baad-46c5-9bd3-1c53f077e71f': [500],
 '8203040a-c88f-41e1-b20f-c9edc5b8cc03': [],
 '3796f090-d853-4657-a41c-ca1115592691': [],
 '9f8bdfb1-2eaa-4077-9e93-694438ea8de2': [],
 'a9cbaaac-8284-4ac5-8c1f-ee32ba20fb6b': [],
 'c456ce25-4fae-4bf0-9b2b-ebd38517dcd1': [],
 '32baf725-5ef8-4c9d-bdfb-0ac83a00d8a4': [],
 '16c04b9c-95fa-4ada-a880-b106132a77b9': [],
 'b3a7536b-35a7-41f3-87c7-58911ec3d681': [],
 '85b18246-8923-4df3-8358-2a3103444464': []}


# ============================================================
# SAVE DATA
# ============================================================

MISSIONS = []
TUTORIALS = []
DECKS = []
LOCKER = {}
SAVED_COINS = None
SAVED_PLAYER_NAME = None
# Personnages possédés (persistant). None = pas encore initialisé.
OWNED_CHARACTERS = None
# True si aucune sauvegarde n'existait au démarrage : nouveau joueur.
IS_NEW_PLAYER = not os.path.exists(SAVE_FILE)
PHYSICAL_CARDS = {}
CLAIMED_SERIALS = {}
# Exemplaires physiques reconnus par empreinte visuelle bruitée.
# Format: {targetName: [{"defId": str, "serialSamples": [str, ...]}, ...]}
PHYSICAL_CARD_INSTANCES = {}

# Seuils reconstruits à partir de scans répétés de deux cartes Spitfire physiques.
SERIAL_MATCH_MAX_DISTANCE = 0.30
SERIAL_MATCH_MIN_COMPARABLE_BITS = 20
SERIAL_MAX_SAMPLES_PER_CARD = 8

# V2: le scanner peut aussi insérer/supprimer des bits (les longueurs observées
# varient, ex. 62/64 caractères). Une distance d'édition tolérante aux ?
# récupère ces lectures sans élargir le seuil Hamming classique.
SERIAL_EDIT_MATCH_MAX_DISTANCE = 0.22
SERIAL_EDIT_MIN_KNOWN_BITS = 35
SERIAL_REGISTER_MIN_KNOWN_BITS = 20  # en dessous : lecture scanner invalide, jamais une nouvelle copie

STATE_LOCK = threading.RLock()

WHEEL_STATE = {
    "lastFreeSpinDate": "",
    "paidSpinDate": "",
    "consecutiveSpin": 0
}
FEATURED_STATE = {
    "date": "",
    "purchasedDefIds": []
}
FREE_PACK_STATE = {
    "lastClaimDate": ""
}

# Quest test : Get 3 wins in VS
# Progression persistante des quests autres que VS WINS.
# Format : {questId: {"progress": int, "finished": bool}}
QUEST_STATE = {}

# Victoires / defaites du joueur en mode VS (sauvegardees dans save.json).
MATCH_RECORD = {"wins": 0, "losses": 0, "lastMatch": "", "online": []}

# Offre "DAILY COINS" de la boutique : 50 pièces par jour pendant 30 jours.
# lastDay = dernier jour payé (numéro de jour du calendrier local).
DAILY_COINS_STATE = {"daysLeft": 0, "lastDay": 0}

QUEST_VS_WINS = {
    "progress": 0,
    "finished": False
}

# Magic Tickets / Golden Points (reconstruction provisoire).
# Les vidéos historiques montrent une fiole normalisée 0..1 et un changement
# Ultimate -> Rare après attribution. En attendant le backend original,
# 4 nouveaux scans physiques Epic/Ultimate remplissent une fiole.
GOLDEN_POINTS_PER_ELIGIBLE_SCAN = 0.25
GOLDEN_TICKET_SEQUENCE = ["ultimate", "rare", "epic", "common"]
GOLDEN_TICKET_STATE = {
    "progress": 0.0,
    "nextTicket": "ultimate",
    "commonTickets": 0,
    "rareTickets": 0,
    "epicTickets": 0,
    "ultimateTickets": 0
}

DIGITAL_CARDS = {}
DIGITAL_CARDS_LOADED = False

# Progression persistante des Skylanders.
# Format : {defId: {"level": int, "earnedXp": int, "maxXp": int}}
CHARACTER_PROGRESS = {}

# Progression persistante des cartes non-Skylanders.
# Elles ne gagnent pas d'XP en combat dans notre restauration : montée via pièces / doublons.
CARD_PROGRESS = {}

# Modèle provisoire d'XP persistante :
# les événements CharXPChange du match sont utilisés comme compteur d'activité.
XP_PER_ACTIVITY_POINT = 3
XP_VICTORY_BONUS = 2
XP_PER_LEVEL = 100
MAX_CHARACTER_LEVEL = 20

# Prix provisoire observé pour un Skylander : 150 pièces pour un niveau complet.
# Le jeu proratait ensuite le prix selon l'XP déjà gagnée.
CHARACTER_FULL_LEVEL_PRICE = 150
LEVEL_PRICE_STEP = 5

# Prix complet d'un niveau de carte selon la rareté observée.
# Epic reste une reconstruction provisoire à 300.
CARD_FULL_LEVEL_PRICE = {
    "common": 150,
    "rare": 150,
    "epic": 150,
    "ultimate": 150,
}


def load_save():
    global MISSIONS
    global TUTORIALS
    global DECKS
    global LOCKER
    global SAVED_COINS
    global PHYSICAL_CARDS
    global CLAIMED_SERIALS
    global PHYSICAL_CARD_INSTANCES
    global WHEEL_STATE
    global FEATURED_STATE
    global FREE_PACK_STATE
    global DIGITAL_CARDS
    global DIGITAL_CARDS_LOADED
    global CHARACTER_PROGRESS
    global CARD_PROGRESS
    global GOLDEN_TICKET_STATE
    global QUEST_VS_WINS
    global MATCH_RECORD
    global SAVED_PLAYER_NAME
    global OWNED_CHARACTERS

    if not os.path.exists(SAVE_FILE):
        print("Aucune sauvegarde existante.")
        return

    try:
        with open(SAVE_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)

        missions = data.get("missions", [])
        tutorials = data.get("tutorials", [])
        decks = data.get("decks", [])
        locker = data.get("locker", {})
        coins = data.get("coins")
        physical_cards = data.get("physicalCards", {})
        claimed_serials = data.get("claimedSerials", {})
        physical_card_instances = data.get("physicalCardInstances", {})
        wheel_state = data.get("wheelState", {})
        featured_state = data.get("featuredState", {})
        free_pack_state = data.get("freePackState", {})
        digital_cards = data.get("digitalCards")
        character_progress = data.get("characterProgress", {})
        card_progress = data.get("cardProgress", {})
        golden_ticket_state = data.get("goldenTicketState", {})
        quest_vs_wins = data.get("questVsWins", {})
        quest_state = data.get("quests", {})
        owned_characters = data.get("ownedCharacters")
        if isinstance(owned_characters, list):
            OWNED_CHARACTERS = set(str(x) for x in owned_characters)
        player_name = data.get("playerName")

        if isinstance(missions, list):
            MISSIONS = missions

        if isinstance(tutorials, list):
            TUTORIALS = tutorials

        if isinstance(decks, list):
            DECKS = decks

        if isinstance(locker, dict):
            LOCKER = locker

        if isinstance(coins, int):
            SAVED_COINS = coins
        if isinstance(physical_cards, dict):
            PHYSICAL_CARDS = physical_cards
        if isinstance(claimed_serials, dict):
            CLAIMED_SERIALS = claimed_serials
        if isinstance(physical_card_instances, dict):
            PHYSICAL_CARD_INSTANCES = physical_card_instances
        if isinstance(wheel_state, dict):
            WHEEL_STATE.update(wheel_state)
        if isinstance(featured_state, dict):
            FEATURED_STATE.update(featured_state)
        if isinstance(free_pack_state, dict):
            FREE_PACK_STATE.update(free_pack_state)

        if isinstance(digital_cards, dict):
            DIGITAL_CARDS = {
                str(def_id): max(0, int(count or 0))
                for def_id, count in digital_cards.items()
                if int(count or 0) > 0
            }
            DIGITAL_CARDS_LOADED = True

        if isinstance(character_progress, dict):
            cleaned_progress = {}
            for def_id, progress in character_progress.items():
                if not isinstance(progress, dict):
                    continue
                try:
                    level = max(1, min(MAX_CHARACTER_LEVEL, int(progress.get("level", 1) or 1)))
                    earned_xp = max(0, int(progress.get("earnedXp", 0) or 0))
                    max_xp = max(1, int(progress.get("maxXp", XP_PER_LEVEL) or XP_PER_LEVEL))
                    if level >= MAX_CHARACTER_LEVEL:
                        earned_xp = 0
                    else:
                        earned_xp = min(earned_xp, max_xp - 1)
                    cleaned_progress[str(def_id)] = {
                        "level": level,
                        "earnedXp": earned_xp,
                        "maxXp": max_xp
                    }
                except Exception:
                    continue
            CHARACTER_PROGRESS = cleaned_progress

        if isinstance(golden_ticket_state, dict):
            GOLDEN_TICKET_STATE.update(golden_ticket_state)
            GOLDEN_TICKET_STATE["progress"] = max(0.0, min(1.0, float(GOLDEN_TICKET_STATE.get("progress", 0.0) or 0.0)))
            if GOLDEN_TICKET_STATE.get("nextTicket") not in GOLDEN_TICKET_SEQUENCE:
                GOLDEN_TICKET_STATE["nextTicket"] = "ultimate"
            for _rarity in GOLDEN_TICKET_SEQUENCE:
                _key = _rarity + "Tickets"
                GOLDEN_TICKET_STATE[_key] = max(0, int(GOLDEN_TICKET_STATE.get(_key, 0) or 0))

        if isinstance(quest_state, dict):
            # Garde la structure telle quelle (quests quotidiennes + anciennes).
            QUEST_STATE.update(quest_state)

        if isinstance(player_name, str) and player_name.strip():
            SAVED_PLAYER_NAME = player_name.strip()[:32]

        match_record = data.get("matchRecord")
        if isinstance(match_record, dict):
            for _key in ("wins", "losses"):
                try:
                    MATCH_RECORD[_key] = max(0, int(match_record.get(_key, 0) or 0))
                except Exception:
                    MATCH_RECORD[_key] = 0
            MATCH_RECORD["lastMatch"] = str(match_record.get("lastMatch", "") or "")
            online = match_record.get("online")
            MATCH_RECORD["online"] = [str(x) for x in online][-30:] if isinstance(online, list) else []

        daily_coins = data.get("dailyCoinsState")
        if isinstance(daily_coins, dict):
            for _key in ("daysLeft", "lastDay"):
                try:
                    DAILY_COINS_STATE[_key] = max(0, int(daily_coins.get(_key, 0) or 0))
                except (TypeError, ValueError):
                    DAILY_COINS_STATE[_key] = 0

        if isinstance(quest_vs_wins, dict):
            try:
                QUEST_VS_WINS["progress"] = max(0, min(3, int(quest_vs_wins.get("progress", 0) or 0)))
            except Exception:
                QUEST_VS_WINS["progress"] = 0
            QUEST_VS_WINS["finished"] = bool(
                quest_vs_wins.get("finished", False)
                or QUEST_VS_WINS["progress"] >= 3
            )

        if isinstance(card_progress, dict):
            cleaned_card_progress = {}
            for def_id, progress in card_progress.items():
                if not isinstance(progress, dict):
                    continue
                try:
                    level = max(1, min(MAX_CHARACTER_LEVEL, int(progress.get("level", 1) or 1)))
                    cleaned_card_progress[str(def_id)] = {
                        "level": level,
                        "earnedXp": 0,
                        "maxXp": XP_PER_LEVEL
                    }
                except Exception:
                    continue
            CARD_PROGRESS = cleaned_card_progress

        print(
            "Sauvegarde chargée :",
            len(MISSIONS), "missions,",
            len(TUTORIALS), "tutorials,",
            len(DECKS), "decks,",
            len(LOCKER), "rewards locker"
        )

    except Exception as e:
        print("ERREUR chargement sauvegarde :", e)


load_save()


# ============================================================
# HELPERS
# ============================================================

def get_character_progress(def_id):
    progress = CHARACTER_PROGRESS.get(str(def_id), {})
    return {
        "level": max(1, min(MAX_CHARACTER_LEVEL, int(progress.get("level", 1) or 1))),
        "earnedXp": max(0, int(progress.get("earnedXp", 0) or 0)),
        "maxXp": max(1, int(progress.get("maxXp", XP_PER_LEVEL) or XP_PER_LEVEL))
    }


def get_card_variant_for_level(level):
    """Battlecast prestige variant derived from persistent level.

    None   = levels 1-9
    Silver = levels 10-19
    Gold   = level 20

    CardVariant enum is serialized as int: None=0, Silver=1, Gold=2.
    """
    level = int(level or 1)
    if level >= 20:
        return 2
    if level >= 10:
        return 1
    return 0


def get_character_level_up_price(def_id):
    """Prix en pièces pour terminer le niveau courant.

    Modèle provisoire Battlecast : 150 pièces pour un niveau complet,
    proratisé selon l'XP restante et arrondi au palier supérieur de 5.
    """
    if def_id not in ALL_CHARACTERS:
        return 0

    progress = get_character_progress(def_id)
    if progress["level"] >= MAX_CHARACTER_LEVEL:
        return 0

    max_xp = max(1, int(progress["maxXp"]))
    earned_xp = max(0, min(max_xp - 1, int(progress["earnedXp"])))
    remaining_ratio = (max_xp - earned_xp) / float(max_xp)
    raw_price = CHARACTER_FULL_LEVEL_PRICE * remaining_ratio

    # Les prix observés dans l'UI sont propres (ex. 110), donc palier de 5.
    return max(LEVEL_PRICE_STEP, int(math.ceil(raw_price / LEVEL_PRICE_STEP) * LEVEL_PRICE_STEP))


def get_card_progress(def_id):
    progress = CARD_PROGRESS.get(str(def_id), {})
    return {
        "level": max(1, min(MAX_CHARACTER_LEVEL, int(progress.get("level", 1) or 1))),
        "earnedXp": 0,
        "maxXp": XP_PER_LEVEL
    }


def get_card_rarity(def_id):
    # Les cartes viennent du dump CARDDEF ; les Skylanders de la table runtime.
    # Avant, un Skylander Ultimate (Eruptor, Flashwing...) tombait en "common"
    # et ne remplissait jamais la jauge Magic Ticket.
    for table in (WHEEL_CARDS_BY_RARITY, SKYLANDERS_BY_RARITY):
        for rarity, ids in table.items():
            if def_id in ids:
                return rarity
    return "common"


def get_card_level_up_price(def_id):
    if def_id not in ALL_CARDS:
        return 0
    progress = get_card_progress(def_id)
    if progress["level"] >= MAX_CHARACTER_LEVEL:
        return 0
    return int(CARD_FULL_LEVEL_PRICE.get(get_card_rarity(def_id), 150))


def sync_golden_ticket_inventory():
    inventory = PLAYER_DATA.get("goldenTicketsInventory")
    if not isinstance(inventory, dict):
        return
    inventory["playerId"] = "local-player"
    inventory["commonTickets"] = int(GOLDEN_TICKET_STATE.get("commonTickets", 0))
    inventory["rareTickets"] = int(GOLDEN_TICKET_STATE.get("rareTickets", 0))
    inventory["epicTickets"] = int(GOLDEN_TICKET_STATE.get("epicTickets", 0))
    inventory["ultimateTickets"] = int(GOLDEN_TICKET_STATE.get("ultimateTickets", 0))
    inventory["goldenPointsProgress"] = float(GOLDEN_TICKET_STATE.get("progress", 0.0))
    inventory["nextTicket"] = str(GOLDEN_TICKET_STATE.get("nextTicket", "ultimate"))


def award_golden_points_for_new_physical_card(def_id):
    """Attribue les Golden Points uniquement aux nouveaux scans Epic/Ultimate."""
    rarity = get_card_rarity(def_id)
    if rarity not in ("epic", "ultimate"):
        print("MAGIC TICKET -> scan non éligible | rarity =", rarity, flush=True)
        return None

    previous = float(GOLDEN_TICKET_STATE.get("progress", 0.0) or 0.0)
    raw_new = previous + GOLDEN_POINTS_PER_ELIGIBLE_SCAN
    ticket_earned = raw_new >= 1.0 - 1e-9
    ticket_reward = ""

    if ticket_earned:
        ticket_reward = str(GOLDEN_TICKET_STATE.get("nextTicket", "ultimate"))
        ticket_key = ticket_reward + "Tickets"
        GOLDEN_TICKET_STATE[ticket_key] = int(GOLDEN_TICKET_STATE.get(ticket_key, 0) or 0) + 1
        new_progress = max(0.0, raw_new - 1.0)

        try:
            index = GOLDEN_TICKET_SEQUENCE.index(ticket_reward)
        except ValueError:
            index = 0
        GOLDEN_TICKET_STATE["nextTicket"] = GOLDEN_TICKET_SEQUENCE[(index + 1) % len(GOLDEN_TICKET_SEQUENCE)]
    else:
        new_progress = min(1.0, raw_new)

    GOLDEN_TICKET_STATE["progress"] = new_progress
    sync_golden_ticket_inventory()

    reward = {
        "previousProgress": previous,
        "newProgress": new_progress,
        "ticketEarned": ticket_earned,
        "ticketReward": ticket_reward,
        "nextTicket": str(GOLDEN_TICKET_STATE.get("nextTicket", "ultimate"))
    }

    details = {
        "packs": [],
        "cards": [],
        "gold": [],
        "goldenPoints": [reward],
        "goldenTickets": ([{"ticketReward": ticket_reward}] if ticket_earned else []),
        "achievementType": {"Key": 0, "Value": ""}
    }
    reward_id = "golden-points-" + uuid.uuid4().hex
    LOCKER[reward_id] = {
        "type": 2,
        "details": details,
        "quests": [],
        "createTime": int(time.time() * 1000)
    }

    print(
        "MAGIC TICKET ->", rarity.upper(),
        "| progress =", round(previous, 2), "->", round(new_progress, 2),
        "| ticket =", ticket_reward if ticket_earned else "none",
        "| next =", GOLDEN_TICKET_STATE.get("nextTicket"),
        flush=True
    )
    return reward


def sync_card_progress_item(def_id):
    progress = get_card_progress(def_id)
    for item in PLAYER_DATA.get("cards", []):
        if item.get("defId") == def_id:
            item["level"] = progress["level"]
            item["earnedXp"] = 0
            item["maxXp"] = XP_PER_LEVEL
            item["levelUpPrice"] = get_card_level_up_price(def_id)
            item["cardVariant"] = get_card_variant_for_level(progress["level"])
            return item
    return None


def buy_card_level(def_id):
    if not def_id or def_id not in ALL_CARDS:
        return None, "unknown_card", 0

    progress = get_card_progress(def_id)
    if progress["level"] >= MAX_CHARACTER_LEVEL:
        sync_card_progress_item(def_id)
        return make_xp_info(def_id, False), "max_level", 0

    price = get_card_level_up_price(def_id)
    coins = int(PLAYER_DATA.get("coins", 0) or 0)
    if coins < price:
        sync_card_progress_item(def_id)
        return make_xp_info(def_id, False), "not_enough_coins", price

    PLAYER_DATA["coins"] = coins - price
    new_level = min(MAX_CHARACTER_LEVEL, progress["level"] + 1)
    CARD_PROGRESS[str(def_id)] = {
        "level": new_level,
        "earnedXp": 0,
        "maxXp": XP_PER_LEVEL
    }
    sync_card_progress_item(def_id)
    save_progress()
    return make_xp_info(def_id, False), "ok", price



def redeem_golden_ticket(def_id, ticket_rarity):
    """Dépense un Magic Ticket compatible et débloque/level-up la carte."""
    def_id = str(def_id or "")
    ticket_rarity = str(ticket_rarity or "").strip().lower()

    if def_id not in COLLECTABLE_CARDS:
        return None, "unknown_card"

    valid = ("common", "rare", "epic", "ultimate")
    if ticket_rarity not in valid:
        return None, "invalid_ticket"

    card_rarity = get_card_rarity(def_id)
    rank = {"common": 0, "rare": 1, "epic": 2, "ultimate": 3}
    if rank[ticket_rarity] < rank.get(card_rarity, 0):
        return None, "ticket_too_low"

    ticket_key = ticket_rarity + "Tickets"
    available = int(GOLDEN_TICKET_STATE.get(ticket_key, 0) or 0)
    if available <= 0:
        return None, "no_ticket"

    already_owned = int(DIGITAL_CARDS.get(def_id, 0) or 0) > 0
    GOLDEN_TICKET_STATE[ticket_key] = available - 1

    if not already_owned:
        add_digital_card_copy(def_id)
        xp_info = make_xp_info(def_id, True)
    else:
        progress = get_card_progress(def_id)
        new_level = min(MAX_CHARACTER_LEVEL, int(progress["level"]) + 1)
        CARD_PROGRESS[def_id] = {
            "level": new_level,
            "earnedXp": 0,
            "maxXp": XP_PER_LEVEL
        }
        sync_card_progress_item(def_id)
        xp_info = make_xp_info(def_id, False)

    sync_golden_ticket_inventory()
    save_progress()
    return xp_info, ("level_up" if already_owned else "unlock")


def make_xp_info(def_id, is_new=True):
    if def_id in ALL_CHARACTERS:
        progress = get_character_progress(def_id)
        level_up_price = get_character_level_up_price(def_id)
    elif def_id in ALL_CARDS:
        progress = get_card_progress(def_id)
        level_up_price = get_card_level_up_price(def_id)
    else:
        progress = {"level": 1, "earnedXp": 0, "maxXp": XP_PER_LEVEL}
        level_up_price = 0
    return {
        "level": progress["level"],
        "earnedXp": progress["earnedXp"],
        "maxXp": progress["maxXp"],
        "heroicLevel": 0,
        "defId": def_id,
        "playerId": "local-player",
        "ownership": {
            "owned": {
                # Vrais compteurs (avant : toujours 1 / 0).
                # Au moins 1 copie numérique pour rester "possédé" côté client,
                # sauf pour les objets uniquement physiques (Spitfire) que
                # make_physical_xp_info remet à 0 juste après.
                "digitalCount": max(1, int(DIGITAL_CARDS.get(str(def_id), 0) or 0)),
                "physicalCount": int(PHYSICAL_CARDS.get(str(def_id), 0) or 0)
            }
        },
        "levelUpPrice": level_up_price,
        "cardVariant": get_card_variant_for_level(progress["level"]),
        "purchaseDate": "",
        "isNew": is_new
    }


def sync_character_progress_item(def_id):
    progress = get_character_progress(def_id)
    for item in PLAYER_DATA.get("characters", []):
        if item.get("defId") == def_id:
            item["level"] = progress["level"]
            item["earnedXp"] = progress["earnedXp"]
            item["maxXp"] = progress["maxXp"]
            item["levelUpPrice"] = get_character_level_up_price(def_id)
            item["cardVariant"] = get_card_variant_for_level(progress["level"])
            return item
    return None


def award_character_xp(def_id, amount):
    """Ajoute l'XP persistante avec au maximum un level-up par match."""
    if not def_id or def_id not in ALL_CHARACTERS:
        return None

    amount = max(0, int(amount or 0))
    progress = get_character_progress(def_id)
    old_level = progress["level"]
    old_xp = progress["earnedXp"]

    if old_level >= MAX_CHARACTER_LEVEL or amount <= 0:
        CHARACTER_PROGRESS[str(def_id)] = progress
        sync_character_progress_item(def_id)
        return {
            "defId": def_id, "oldLevel": old_level, "newLevel": old_level,
            "oldXp": old_xp, "newXp": old_xp, "gained": 0
        }

    new_level = old_level
    new_xp = old_xp + amount
    max_xp = progress["maxXp"]

    # Le client considère >1 level gagné en un combat comme anormal.
    if new_xp >= max_xp:
        new_level = min(MAX_CHARACTER_LEVEL, old_level + 1)
        new_xp = 0 if new_level >= MAX_CHARACTER_LEVEL else (new_xp - max_xp)
        if new_xp >= max_xp:
            new_xp = max_xp - 1

    CHARACTER_PROGRESS[str(def_id)] = {
        "level": new_level,
        "earnedXp": new_xp,
        "maxXp": XP_PER_LEVEL
    }
    sync_character_progress_item(def_id)

    return {
        "defId": def_id, "oldLevel": old_level, "newLevel": new_level,
        "oldXp": old_xp, "newXp": new_xp, "gained": amount
    }


def buy_character_level(def_id):
    """Achète la fin du niveau courant et renvoie le XpInfo mis à jour."""
    if not def_id or def_id not in ALL_CHARACTERS:
        return None, "unknown_character", 0

    progress = get_character_progress(def_id)
    if progress["level"] >= MAX_CHARACTER_LEVEL:
        sync_character_progress_item(def_id)
        return make_xp_info(def_id, False), "max_level", 0

    price = get_character_level_up_price(def_id)
    coins = int(PLAYER_DATA.get("coins", 0) or 0)

    if coins < price:
        sync_character_progress_item(def_id)
        return make_xp_info(def_id, False), "not_enough_coins", price

    PLAYER_DATA["coins"] = coins - price
    new_level = min(MAX_CHARACTER_LEVEL, progress["level"] + 1)

    CHARACTER_PROGRESS[str(def_id)] = {
        "level": new_level,
        "earnedXp": 0,
        "maxXp": XP_PER_LEVEL
    }
    sync_character_progress_item(def_id)
    save_progress()

    return make_xp_info(def_id, False), "ok", price


def make_quest_data(quest_id, quest_type, target, progress,
                    title, description, reward_type, reward_value,
                    sky_char="", elem_type="", card_type="", gem_cost=0,
                    finished=False):
    return {
        "questProgression": {
            "id": quest_id,
            "questType": quest_type,
            "targetValue": int(target),
            "targetProgress": int(progress),
            "skyChar": sky_char,
            "elemType": elem_type,
            "cardType": card_type,
            "gemCost": int(gem_cost),
            "finished": bool(finished),
            "valid": "2099-12-31T23:59:59Z"
        },
        "questUIDetails": {
            # Battlecast affiche desc en haut et title en bas sur cette carte.
            "titleLocsKey": title,
            "descLocsKey": description,
            "rewardParams": [reward_type, str(reward_value)],
            "locsParams": []
        }
    }


def make_vs_wins_quest():
    progress = max(0, min(3, int(QUEST_VS_WINS.get("progress", 0) or 0)))
    finished = bool(QUEST_VS_WINS.get("finished", False) or progress >= 3)
    return make_quest_data(
        "quest_vs_wins_test", "VSWINS", 3, progress,
        "VS WINS", "Get 3 wins in VS",
        "BOOSTER", "1",
        finished=finished
    )


def get_test_quests():
    quests = []

    # Quest fonctionnelle : progression + completion + Booster.
    # Une quest terminée ne doit plus être renvoyée par GET /quests.
    vs_progress = max(0, min(3, int(QUEST_VS_WINS.get("progress", 0) or 0)))
    vs_finished = bool(QUEST_VS_WINS.get("finished", False) or vs_progress >= 3)
    if not vs_finished:
        quests.append(make_vs_wins_quest())

    # Quests quotidiennes (le client n'en affiche que 3 au maximum).
    quests.extend(get_daily_quest_list())

    return quests[:MAX_ACTIVE_QUESTS]


def award_vs_wins_booster_reward():
    """Crée le Booster de récompense de la quest VS WINS, sans débiter de coins."""
    def_ids = build_booster_pack_cards()
    if not def_ids or len(def_ids) != 8:
        print("[QUEST] VS WINS -> génération du Booster impossible", flush=True)
        return None

    pack_cards = []
    for def_id in def_ids:
        pack_cards.append(make_card_instance(def_id, 0))
        add_digital_card_copy(def_id)

    details = {
        "packs": [{
            "cards": pack_cards,
            "displayOptions": {
                "groups": [],
                "unGrouped": list(range(8)),
                "coinUps": []
            }
        }],
        "cards": [],
        "gold": [],
        "goldenPoints": [],
        "goldenTickets": [],
        "achievementType": {"Key": 0, "Value": ""}
    }

    reward_id = "quest-vs-wins-booster-" + uuid.uuid4().hex
    LOCKER[reward_id] = {
        "type": 2,
        "details": details,
        "quests": [],
        "createTime": int(time.time() * 1000)
    }

    print(
        "[QUEST] VS WINS -> BOOSTER REWARD | cards =", def_ids,
        "| locker =", reward_id,
        flush=True
    )
    return reward_id


def load_two_player_match(match_blob):
    """Le match, si deux humains y jouent. Sinon None."""
    try:
        match = json.loads(match_blob) if isinstance(match_blob, str) else match_blob
        players = [p for p in match.get("PlayerList") or [] if isinstance(p, dict)]
    except Exception:
        return None
    humans = sum(p.get("PlayerControllerType") == "Human" for p in players)
    return match if humans >= 2 else None


def match_player_server(player):
    """Identifiant du serveur d'un joueur : local-player-<identifiant>-<unique>."""
    found = re.match(r"local-player-([0-9a-f]{12})-", str(player.get("PlayerId", "") or ""))
    return found.group(1) if found else ""


def slim_match(match):
    """Résumé avec seulement ce qui sert à compter le match : c'est ce qui part chez l'autre joueur."""
    kept, used, xp, hp = [], {}, {}, {}

    def number(value):
        try:
            return int(value or 0)
        except (TypeError, ValueError):
            return 0

    for event in match.get("EventList") or []:
        if not isinstance(event, dict):
            continue
        name, who, char = event.get("EventString"), event.get("PlayerType"), event.get("CharDefId")
        if char:
            used[(who, char)] = True
        if name == "CharXPChange" and char:
            xp[(who, char)] = xp.get((who, char), 0) + max(0, number(event.get("XPChange")))
        elif name == "CharHPChange":
            change = (number(event["HPNew"]) - number(event["HPOld"]) if "HPOld" in event and "HPNew" in event
                      else number(event.get("HPChange")))
            hp[(who, change > 0)] = hp.get((who, change > 0), 0) + change
        elif name == "DropCard" and event.get("CardDefId"):
            kept.append({"EventString": name, "PlayerType": who, "CardDefId": event["CardDefId"]})
    kept += [{"EventString": "Used", "PlayerType": who, "CharDefId": char} for who, char in used]
    kept += [{"EventString": "CharXPChange", "PlayerType": who, "CharDefId": char, "XPChange": n} for (who, char), n in xp.items()]
    kept += [{"EventString": "CharHPChange", "PlayerType": who, "HPChange": n} for (who, _), n in hp.items()]
    summary = match.get("Summary") or {}
    return {
        "MatchParams": {"GamePlayMode": (match.get("MatchParams") or {}).get("GamePlayMode")},
        "Summary": {k: summary.get(k) for k in ("WinningPlayerType", "GameServerGeneratedMatchId", "DateTimeStartUTC")},
        "PlayerList": [{k: p.get(k) for k in ("PlayerType", "PlayerControllerType", "PlayerId", "PlayerName")}
                       for p in match.get("PlayerList") or [] if isinstance(p, dict)],
        "EventList": kept,
    }


def count_online_match(match, match_id):
    """Compte un match en ligne pour le joueur de ce serveur : bilan, XP et quêtes.

    Le match est réécrit de son point de vue (lui en PlayerA, l'autre en adversaire),
    et passe ensuite par les mêmes calculs qu'un VS contre l'ordinateur."""
    if match_id in MATCH_RECORD["online"]:
        return False
    players = [p for p in match.get("PlayerList") or [] if isinstance(p, dict)]
    mine = [p for p in players if match_player_server(p) == OPTIONS["identifiant"]]
    if len(mine) != 1:
        print("[MULTI] match non compté :", "les deux jeux utilisent la même partie" if len(mine) > 1
              else "ce joueur n'y était pas", flush=True)
        return False

    side = mine[0].get("PlayerType")
    swap = {"PlayerA": "PlayerB", "PlayerB": "PlayerA"} if side == "PlayerB" else {}
    turn = lambda value: swap.get(value, value)
    view = {
        "MatchParams": {"GamePlayMode": "OfflineVS"},
        "Summary": dict(match.get("Summary") or {}, WinningPlayerType=turn((match.get("Summary") or {}).get("WinningPlayerType"))),
        "PlayerList": [dict(p, PlayerType=turn(p.get("PlayerType")),
                            PlayerControllerType="Human" if p is mine[0] else "AI") for p in players],
        "EventList": [dict(e, PlayerType=turn(e.get("PlayerType"))) for e in match.get("EventList") or [] if isinstance(e, dict)],
    }
    other = next((str(p.get("PlayerName") or "").split("#")[0] for p in players if p is not mine[0]), "")
    result = {"PlayerA": "VICTOIRE", "PlayerB": "défaite"}.get(view["Summary"]["WinningPlayerType"], "match sans gagnant")
    print("[MULTI]", result, "contre", other or "un autre joueur", flush=True)
    process_match_xp(view)
    record_vs_match(view)
    process_vs_wins_quest(view)
    process_extra_quests(view)
    MATCH_RECORD["online"] = (MATCH_RECORD["online"] + [match_id])[-30:]
    save_progress()
    return True


def record_vs_match(match_blob):
    """Compte une victoire ou une defaite en VS. Un meme match n'est compte qu'une fois."""
    try:
        match = json.loads(match_blob) if isinstance(match_blob, str) else match_blob
    except Exception:
        return False
    if not isinstance(match, dict):
        return False
    if (match.get("MatchParams", {}) or {}).get("GamePlayMode") not in ("OfflineVS", "OnlineVS"):
        return False

    human_type = None
    for player in match.get("PlayerList", []) or []:
        if isinstance(player, dict) and (
            player.get("PlayerControllerType") == "Human" or player.get("PlayerId") == "local-player"
        ):
            human_type = player.get("PlayerType")
            break
    winner = (match.get("Summary", {}) or {}).get("WinningPlayerType")
    if not human_type or winner not in ("PlayerA", "PlayerB"):
        return False

    fingerprint = hashlib.sha256(json.dumps(match, sort_keys=True).encode("utf-8")).hexdigest()[:16]
    if fingerprint == MATCH_RECORD["lastMatch"]:
        return False
    MATCH_RECORD["lastMatch"] = fingerprint
    MATCH_RECORD["wins" if winner == human_type else "losses"] += 1
    print("[VS] bilan :", MATCH_RECORD["wins"], "victoires /", MATCH_RECORD["losses"], "defaites", flush=True)
    return True


def process_vs_wins_quest(match_blob):
    """Compte uniquement une victoire du joueur humain dans un match OfflineVS."""
    if not match_blob or QUEST_VS_WINS.get("finished", False):
        return False

    try:
        match = json.loads(match_blob) if isinstance(match_blob, str) else match_blob
    except Exception as e:
        print("[QUEST] matchBlob JSON invalide :", e, flush=True)
        return False

    if not isinstance(match, dict):
        return False

    params = match.get("MatchParams", {}) or {}
    summary = match.get("Summary", {}) or {}
    players = match.get("PlayerList", []) or []

    if params.get("GamePlayMode") != "OfflineVS":
        return False

    human_type = None
    for player in players:
        if not isinstance(player, dict):
            continue
        if player.get("PlayerControllerType") == "Human" or player.get("PlayerId") == "local-player":
            human_type = player.get("PlayerType")
            break

    winner = summary.get("WinningPlayerType")
    if not human_type or winner != human_type:
        print("[QUEST] VS WINS -> pas de victoire humaine, progression inchangée", flush=True)
        return False

    old = max(0, min(3, int(QUEST_VS_WINS.get("progress", 0) or 0)))
    new = min(3, old + 1)
    QUEST_VS_WINS["progress"] = new
    QUEST_VS_WINS["finished"] = new >= 3

    # La récompense est créée uniquement au passage vers 3/3.
    if old < 3 and new >= 3:
        award_vs_wins_booster_reward()

    quest = make_vs_wins_quest()
    locker_id = "quest-vs-wins-" + uuid.uuid4().hex
    LOCKER[locker_id] = {
        "type": 1,
        "details": {
            "packs": [], "cards": [], "gold": [],
            "goldenPoints": [], "goldenTickets": [],
            "achievementType": {"Key": 0, "Value": ""}
        },
        "quests": [quest],
        "createTime": int(time.time() * 1000)
    }

    print(
        "[QUEST] VS WINS ->", old, "->", new,
        "| finished =", QUEST_VS_WINS["finished"],
        "| locker =", locker_id,
        flush=True
    )
    return True


# ============================================================
# QUESTS QUOTIDIENNES
# ============================================================
#
# Reconstruction du système d'origine à partir du client :
#   - QuestType (enum client) : CHARWINS, CARDCOST, CARDTYPE, DAMAGE, HEAL
#   - QuestElement : AIR, EARTH, FIRE, LIFE, MAGIC, TECH, UNDEAD, WATER
#   - QuestRewardUnit : GOLD, BOOSTER, CARD
#   - PlayerDataManager.GetMaxQuestCount() = 3 (le client n'en affiche que 3)
#   - Textes du client : "TODAY'S QUESTS", "out of quests / check back tomorrow"
#
# Fonctionnement :
#   - au plus 3 quests actives ;
#   - à chaque nouveau jour, les quests terminées disparaissent et de
#     nouvelles quests complètent la liste jusqu'à 3 ;
#   - une quest non terminée reste d'un jour à l'autre ;
#   - si les 3 sont finies dans la journée : "reviens demain".
#
# La progression vient du matchBlob envoyé par PUT /stats :
#   DropCard      : PlayerType, CharDefId, CardDefId
#   CharHPChange  : PlayerType, CharDefId, HPOld, HPNew, HPChange
#   Summary.WinningPlayerType

SPYRO_DEF_ID = "34bbc5b7-d8f5-4083-a483-2b17c18fe42f"
MAX_ACTIVE_QUESTS = 3

# Enum CardTypes du client (flags).
CARD_TYPE_SPELL_MASK = 1 | 2          # OffensiveSpell | DefensiveSpell
CARD_TYPE_GEAR_MASK = 4 | 8           # OffensiveEquipment | DefensiveEquipment
CARD_TYPE_RELIC_MASK = 512            # Relic

# Enum Elements (flags) vérifiée avec les définitions :
# Jet-Vac=1 (Air), Eruptor=4 (Fire), Tree Rex=8 (Life), Spyro=16 (Magic).
ELEMENT_FLAGS = {
    "AIR": 1, "EARTH": 2, "FIRE": 4, "LIFE": 8,
    "MAGIC": 16, "TECH": 32, "UNDEAD": 64, "WATER": 128,
}

CARDTYPE_QUESTS = {
    "GEAR":  {"mask": CARD_TYPE_GEAR_MASK,  "targets": [8, 10, 12], "title": "PLAY GEAR",   "word": "gear cards"},
    "SPELL": {"mask": CARD_TYPE_SPELL_MASK, "targets": [12, 15, 20], "title": "PLAY SPELLS", "word": "spell cards"},
    "RELIC": {"mask": CARD_TYPE_RELIC_MASK, "targets": [2, 3, 4],    "title": "PLAY RELICS", "word": "relic cards"},
}


def _read_definitions_text():
    if not os.path.exists(DEFINITIONS_FILE):
        return ""
    try:
        try:
            with open(DEFINITIONS_FILE, "r", encoding="utf-16") as f:
                return with_extra_cards(f.read())
        except UnicodeError:
            with open(DEFINITIONS_FILE, "r", encoding="utf-8") as f:
                return with_extra_cards(f.read())
    except Exception as e:
        print("ERREUR lecture définitions (quests) :", e)
        return ""


def load_quest_definitions():
    """Types / coûts des cartes et élément / nom des Skylanders."""
    raw = _read_definitions_text().replace("\r", "").replace("\n", "")
    raw = re.sub(r'\d\d-\d\d \d\d:\d\d:\d\d\.\d{3}\s+\d+\s+\d+\s+I Unity\s+:\s+', "", raw)
    chunks = re.split(
        r'(?=BATTLECAST_(?:CHARDEF|CARDDEF)\s+\|\s+[0-9a-fA-F\-]{36}\s+\|)', raw
    )
    card_types, card_costs, characters = {}, {}, {}
    card_info = {}
    for chunk in chunks:
        m = re.match(r'BATTLECAST_(CHARDEF|CARDDEF)\s+\|\s+([0-9a-fA-F\-]{36})\s+\|', chunk)
        if not m:
            continue
        kind, def_id = m.group(1), m.group(2)
        if kind == "CARDDEF":
            m_type = re.search(r'"CardType":(\d+)', chunk)
            m_cost = re.search(r'"GemCost":(\d+)', chunk)
            if m_type:
                card_types.setdefault(def_id, int(m_type.group(1)))
            if m_cost:
                card_costs.setdefault(def_id, int(m_cost.group(1)))
            if def_id not in card_info:
                m_el = re.search(r'"Element":(\d+)', chunk)
                m_lim = re.search(r'"LimitedToCharacter":(\[[^\]]*\]|null)', chunk)
                m_auto = re.search(r'"IsEligibleForAutoPopulation":(true|false)', chunk)
                m_basic = re.search(r'"IsBasic":(true|false)', chunk)
                m_rar = re.search(r'"CardRarity":"([^"]*)"', chunk)
                card_info[def_id] = {
                    "element": int(m_el.group(1)) if m_el else 0,
                    "limited": re.findall(r'[0-9a-fA-F\-]{36}', m_lim.group(1)) if m_lim else [],
                    "type": int(m_type.group(1)) if m_type else 0,
                    "autopop": bool(m_auto and m_auto.group(1) == "true"),
                    "basic": bool(m_basic and m_basic.group(1) == "true"),
                    "rarity": (m_rar.group(1).lower() if m_rar else ""),
                }
        else:
            m_key = re.search(r'"characterlockey":"([^"]+)"', chunk)
            m_elem = re.search(r'"element":(\d+)', chunk)
            characters.setdefault(def_id, {
                "lockey": m_key.group(1) if m_key else "",
                "element": int(m_elem.group(1)) if m_elem else 0,
            })
    return card_types, card_costs, characters, card_info


CARD_TYPES, CARD_COSTS, CHARACTER_META, CARD_INFO = load_quest_definitions()
BASIC_CARD_IDS = [d for d, info in CARD_INFO.items() if info["basic"] and d in COLLECTABLE_CARDS]
print("Cartes de base (IsBasic) :", len(BASIC_CARD_IDS))
GEAR_CARD_IDS = {d for d, t in CARD_TYPES.items() if t & CARD_TYPE_GEAR_MASK}
print("Cartes Gear détectées :", len(GEAR_CARD_IDS))


def get_quest_character_pool():
    """Skylanders jouables ayant un vrai nom traduit (exclut Kaos, Chompy...)."""
    localization = load_localization()
    owned = {c.get("defId") for c in PLAYER_DATA.get("characters", [])}
    pool = []
    for def_id, meta in CHARACTER_META.items():
        key = meta.get("lockey", "")
        name = localization.get(key, "")
        if not key or not name or name == key:
            continue
        if owned and def_id not in owned:
            continue
        pool.append((def_id, name.upper(), meta.get("element", 0)))
    pool.sort()
    return pool


def _reward_for(rng, base_gold):
    # Environ une quest sur six donne un Booster (comme la quest VS WINS).
    if rng.random() < 0.16:
        return "BOOSTER", 1
    return "GOLD", int(base_gold)


def generate_quest(rng, quest_id, exclude_kinds):
    """Tire une quest au hasard, en évitant deux quests du même genre."""
    kinds = [k for k in ("CHARWINS", "ELEMWINS", "CARDTYPE", "CARDCOST", "DAMAGE", "HEAL")
             if k not in exclude_kinds]
    if not kinds:
        kinds = ["DAMAGE"]
    kind = rng.choice(kinds)

    quest = {
        "id": quest_id, "kind": kind, "progress": 0, "finished": False,
        "skyChar": "", "elemType": "", "cardType": "", "gemCost": 0,
    }

    if kind == "CHARWINS":
        pool = get_quest_character_pool()
        if not pool:
            return generate_quest(rng, quest_id, set(exclude_kinds) | {"CHARWINS"})
        def_id, name, _ = rng.choice(pool)
        target = rng.choice([3, 4, 5])
        quest.update(questType="CHARWINS", target=target, char=def_id,
                     title="CHARACTER WINS", desc="Get %d wins with %s" % (target, name),
                     skyChar=name)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, 20 * target)

    elif kind == "ELEMWINS":
        elem = rng.choice(sorted(ELEMENT_FLAGS))
        target = rng.choice([3, 4, 5])
        quest.update(questType="CHARWINS", target=target, element=ELEMENT_FLAGS[elem],
                     title="ELEMENT WINS",
                     desc="Get %d wins with %s %s Skylander" % (
                         target, "an" if elem[0] in "AEIOU" else "a", elem),
                     elemType=elem)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, 20 * target)

    elif kind == "CARDTYPE":
        name = rng.choice(sorted(CARDTYPE_QUESTS))
        spec = CARDTYPE_QUESTS[name]
        target = rng.choice(spec["targets"])
        quest.update(questType="CARDTYPE", target=target, mask=spec["mask"],
                     title=spec["title"], desc="Play %d %s" % (target, spec["word"]),
                     cardType=name)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, 70)

    elif kind == "CARDCOST":
        min_cost = rng.choice([3, 4, 5])
        target = {3: 10, 4: 8, 5: 5}[min_cost]
        quest.update(questType="CARDCOST", target=target, minCost=min_cost,
                     title="BIG SPENDER",
                     desc="Play %d cards costing %d+ gems" % (target, min_cost),
                     gemCost=min_cost)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, 80)

    elif kind == "DAMAGE":
        target = rng.choice([1000, 1500, 2000])
        quest.update(questType="DAMAGE", target=target,
                     title="DAMAGE", desc="Deal %d damage" % target)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, target // 20)

    else:  # HEAL
        target = rng.choice([200, 300, 400])
        quest.update(questType="HEAL", target=target,
                     title="HEAL", desc="Heal %d health" % target)
        quest["rewardType"], quest["rewardValue"] = _reward_for(rng, target // 4)

    return quest


def _migrate_legacy_quests():
    """Reprend Spyro / Gear (version précédente) sans perdre leur progression."""
    legacy = []
    spyro = QUEST_STATE.get("quest_spyro_wins_test")
    if isinstance(spyro, dict) and not spyro.get("finished"):
        legacy.append({
            "id": "quest_spyro_wins_test", "kind": "CHARWINS", "questType": "CHARWINS",
            "target": 5, "char": SPYRO_DEF_ID, "progress": int(spyro.get("progress", 0) or 0),
            "finished": False, "title": "CHARACTER WINS", "desc": "Get 5 wins with SPYRO",
            "skyChar": "SPYRO", "elemType": "", "cardType": "", "gemCost": 0,
            "rewardType": "GOLD", "rewardValue": 100,
        })
    gear = QUEST_STATE.get("quest_play_gear_test")
    if isinstance(gear, dict) and not gear.get("finished"):
        legacy.append({
            "id": "quest_play_gear_test", "kind": "CARDTYPE", "questType": "CARDTYPE",
            "target": 10, "mask": CARD_TYPE_GEAR_MASK, "progress": int(gear.get("progress", 0) or 0),
            "finished": False, "title": "PLAY GEAR", "desc": "Play 10 gear cards",
            "skyChar": "", "elemType": "", "cardType": "GEAR", "gemCost": 0,
            "rewardType": "GOLD", "rewardValue": 70,
        })
    if "quest_spyro_wins_test" not in QUEST_STATE and "quest_play_gear_test" not in QUEST_STATE:
        # Sauvegarde sans aucune quest : on garde les deux quests de départ.
        legacy = []
        QUEST_STATE["quest_spyro_wins_test"] = {"progress": 0, "finished": False}
        QUEST_STATE["quest_play_gear_test"] = {"progress": 0, "finished": False}
        return _migrate_legacy_quests()
    return legacy


def refresh_daily_quests():
    """Remplace les quests terminées par de nouvelles, une fois par jour."""
    daily = QUEST_STATE.get("daily")
    today = get_daily_wheel_key()
    changed = False

    if not isinstance(daily, dict):
        daily = {"date": today, "quests": _migrate_legacy_quests(), "counter": 0}
        QUEST_STATE["daily"] = daily
        changed = True
        fill = True
    else:
        fill = daily.get("date") != today

    if fill:
        quests = [q for q in daily.get("quests", []) if not q.get("finished")]
        seed = int.from_bytes(
            hashlib.sha256(("battlecast-quests-" + today).encode("utf-8")).digest()[:8], "big"
        )
        rng = random.Random(seed)
        while len(quests) < MAX_ACTIVE_QUESTS:
            daily["counter"] = int(daily.get("counter", 0) or 0) + 1
            quest_id = "daily-%s-%d" % (today, daily["counter"])
            used_kinds = {q.get("kind") for q in quests}
            quests.append(generate_quest(rng, quest_id, used_kinds))
        daily["quests"] = quests
        daily["date"] = today
        changed = True
        print("[QUEST] Quests du jour :", [q["desc"] for q in quests], flush=True)

    return changed


def quest_to_client(quest):
    progress = max(0, min(int(quest["target"]), int(quest.get("progress", 0) or 0)))
    return make_quest_data(
        quest["id"], quest["questType"], quest["target"], progress,
        quest["title"], quest["desc"],
        quest["rewardType"], str(quest["rewardValue"]),
        sky_char=quest.get("skyChar", ""), elem_type=quest.get("elemType", ""),
        card_type=quest.get("cardType", ""), gem_cost=quest.get("gemCost", 0),
        finished=bool(quest.get("finished") or progress >= int(quest["target"]))
    )


def get_daily_quest_list():
    if refresh_daily_quests():
        save_progress()
    return [
        quest_to_client(q) for q in QUEST_STATE["daily"].get("quests", [])
        if not q.get("finished")
    ]


def _find_human_player_type(match):
    for player in match.get("PlayerList", []) or []:
        if not isinstance(player, dict):
            continue
        if player.get("PlayerControllerType") == "Human" or player.get("PlayerId") == "local-player":
            return player.get("PlayerType")
    # Story / mode solo : le joueur local est PlayerA (cf. process_match_xp).
    return "PlayerA"


def _give_quest_reward(quest):
    if quest["rewardType"] == "BOOSTER":
        award_vs_wins_booster_reward()
        print("[QUEST]", quest["id"], "-> REWARD BOOSTER", flush=True)
        return

    amount_gold = int(quest["rewardValue"])
    PLAYER_DATA["coins"] = int(PLAYER_DATA.get("coins", 0) or 0) + amount_gold
    reward_id = "quest-reward-" + uuid.uuid4().hex
    LOCKER[reward_id] = {
        "type": 2,
        "details": {
            "packs": [], "cards": [],
            "gold": [{"goldAmount": amount_gold, "reason": "QUEST_REWARD"}],
            "goldenPoints": [], "goldenTickets": [],
            "achievementType": {"Key": 0, "Value": ""}
        },
        "quests": [],
        "createTime": int(time.time() * 1000)
    }
    print("[QUEST]", quest["id"], "-> REWARD", amount_gold, "coins", flush=True)


def _advance_quest(quest, amount):
    if quest.get("finished") or amount <= 0:
        return False
    target = int(quest["target"])
    old = max(0, min(target, int(quest.get("progress", 0) or 0)))
    new = min(target, old + int(amount))
    if new == old:
        return False
    quest["progress"] = new
    quest["finished"] = new >= target
    if quest["finished"]:
        _give_quest_reward(quest)

    # Notification post-match (LockerPayload type 1, comme VS WINS).
    LOCKER["quest-progress-" + uuid.uuid4().hex] = {
        "type": 1,
        "details": {
            "packs": [], "cards": [], "gold": [],
            "goldenPoints": [], "goldenTickets": [],
            "achievementType": {"Key": 0, "Value": ""}
        },
        "quests": [quest_to_client(quest)],
        "createTime": int(time.time() * 1000)
    }
    print("[QUEST]", quest["desc"], ":", old, "->", new, "| finished =", quest["finished"], flush=True)
    return True


def process_extra_quests(match_blob):
    """Fait avancer les quests quotidiennes à partir du résumé de match."""
    if not match_blob:
        return False
    try:
        match = json.loads(match_blob) if isinstance(match_blob, str) else match_blob
    except Exception:
        return False
    if not isinstance(match, dict):
        return False

    refresh_daily_quests()

    human = _find_human_player_type(match)
    won = (match.get("Summary", {}) or {}).get("WinningPlayerType") == human

    used_chars = set()
    played_cards = []
    damage = 0
    healed = 0
    for event in match.get("EventList", []) or []:
        if not isinstance(event, dict):
            continue
        name = event.get("EventString")
        is_human = event.get("PlayerType") == human

        if is_human and event.get("CharDefId"):
            used_chars.add(event.get("CharDefId"))

        if name == "DropCard" and is_human and event.get("CardDefId"):
            played_cards.append(event.get("CardDefId"))

        elif name == "CharHPChange":
            try:
                if "HPOld" in event and "HPNew" in event:
                    delta = int(event.get("HPNew") or 0) - int(event.get("HPOld") or 0)
                else:
                    delta = int(event.get("HPChange") or 0)
            except Exception:
                delta = 0
            if is_human and delta > 0:
                healed += delta
            elif not is_human and delta < 0:
                damage += -delta

    used_elements = 0
    for def_id in used_chars:
        used_elements |= int(CHARACTER_META.get(def_id, {}).get("element", 0) or 0)

    changed = False
    for quest in QUEST_STATE["daily"].get("quests", []):
        if quest.get("finished"):
            continue
        kind = quest.get("kind")
        amount = 0
        if kind == "CHARWINS":
            amount = 1 if (won and quest.get("char") in used_chars) else 0
        elif kind == "ELEMWINS":
            amount = 1 if (won and used_elements & int(quest.get("element", 0))) else 0
        elif kind == "CARDTYPE":
            mask = int(quest.get("mask", 0))
            amount = sum(1 for c in played_cards if CARD_TYPES.get(c, 0) & mask)
        elif kind == "CARDCOST":
            min_cost = int(quest.get("minCost", 99))
            amount = sum(1 for c in played_cards if CARD_COSTS.get(c, 0) >= min_cost)
        elif kind == "DAMAGE":
            amount = damage
        elif kind == "HEAL":
            amount = healed
        if amount:
            changed |= _advance_quest(quest, amount)

    print("[QUEST] match | won =", won, "| chars =", len(used_chars),
          "| cartes =", len(played_cards), "| dégâts =", damage, "| soins =", healed, flush=True)
    return changed


def process_match_xp(match_blob):
    """
    Modèle provisoire : chaque point CharXPChange de PlayerA vaut 3 XP persistants.
    Une victoire ajoute +2 XP aux Skylanders qui ont effectivement été utilisés.
    """
    if not match_blob:
        return []

    try:
        match = json.loads(match_blob) if isinstance(match_blob, str) else match_blob
    except Exception as e:
        print("[XP] matchBlob JSON invalide :", e, flush=True)
        return []

    if not isinstance(match, dict):
        return []

    activity = {}
    for event in match.get("EventList", []) or []:
        if not isinstance(event, dict):
            continue
        if event.get("PlayerType") != "PlayerA":
            continue
        if event.get("EventString") != "CharXPChange":
            continue
        def_id = event.get("CharDefId")
        if not def_id:
            continue
        try:
            delta = max(0, int(event.get("XPChange", 0) or 0))
        except Exception:
            delta = 0
        if delta:
            activity[def_id] = activity.get(def_id, 0) + delta

    summary = match.get("Summary", {}) or {}
    won = summary.get("WinningPlayerType") == "PlayerA"

    results = []
    for def_id, points in activity.items():
        gained = points * XP_PER_ACTIVITY_POINT
        if won:
            gained += XP_VICTORY_BONUS
        result = award_character_xp(def_id, gained)
        if result:
            result["activityPoints"] = points
            results.append(result)
            print(
                "[XP]", def_id,
                "| activity =", points,
                "| +", gained, "XP",
                "| L", result["oldLevel"], result["oldXp"],
                "-> L", result["newLevel"], result["newXp"],
                flush=True
            )

    if not results:
        print("[XP] Aucun CharXPChange PlayerA trouvé dans ce match.", flush=True)

    return results


def make_physical_xp_info(def_id, physical_count, is_new=True):
    item = make_xp_info(def_id, is_new)
    item["ownership"]["owned"]["digitalCount"] = 0
    item["ownership"]["owned"]["physicalCount"] = int(physical_count)
    # Migration : avant l'ajout de CHARACTER_PROGRESS, le nombre de copies physiques
    # servait directement de niveau. On conserve au moins cette valeur.
    if str(def_id) not in CHARACTER_PROGRESS:
        item["level"] = max(1, min(MAX_CHARACTER_LEVEL, int(physical_count)))
    return item


def get_owned_character_ids():
    """Personnages réellement possédés : départ/legacy + numériques + scannés."""
    owned = set(OWNED_CHARACTERS or [])
    owned.update(d for d, c in PHYSICAL_CARDS.items() if int(c or 0) > 0 and d in ALL_CHARACTERS)
    owned.update(d for d, c in DIGITAL_CARDS.items() if int(c or 0) > 0 and d in ALL_CHARACTERS)
    owned.update(d for d in EXTRA_CARDS if d in ALL_CHARACTERS)      # cartes en plus : toujours possédées
    return owned


def build_character_inventory():
    inventory = []
    owned = get_owned_character_ids()
    # L'ordre de ALL_CHARACTERS suit les définitions : l'écran de fin du
    # tutoriel affiche les 3 premiers personnages possédés dans cet ordre.
    for character_id in ALL_CHARACTERS:
        if not LOCALIZATION_UNLOCK_ALL and character_id not in owned:
            continue
        item = make_xp_info(character_id, True)
        item["ownership"]["owned"]["physicalCount"] = int(PHYSICAL_CARDS.get(character_id, 0) or 0)
        inventory.append(item)
    return inventory


def sync_scanned_item_in_player_data(def_id):
    """Synchronise physicalCount d'une carte/personnage scanné avec /playerdata."""
    physical_count = int(PHYSICAL_CARDS.get(def_id, 0) or 0)

    if def_id in ALL_CHARACTERS:
        items = PLAYER_DATA.get("characters", [])
        existing = next(
            (item for item in items if item.get("defId") == def_id),
            None
        )

        if existing is None:
            existing = make_xp_info(def_id, True)
            items.append(existing)
        existing["ownership"]["owned"]["physicalCount"] = physical_count
        if OWNED_CHARACTERS is not None and physical_count > 0:
            OWNED_CHARACTERS.add(def_id)

        PLAYER_DATA["characterCount"] = len(items)
        return

    if def_id in ALL_CARDS:
        items = PLAYER_DATA.get("cards", [])
        existing = next(
            (item for item in items if item.get("defId") == def_id),
            None
        )

        if existing is None:
            existing = make_xp_info(def_id, True)
            items.append(existing)

        # On conserve le digitalCount existant pour ne pas casser la restauration
        # actuelle, et on ajoute simplement la possession physique.
        existing["ownership"]["owned"]["physicalCount"] = physical_count
        PLAYER_DATA["cardCount"] = len(items)


def is_item_owned_before_scan(def_id):
    """True si le joueur possédait déjà cette carte/Skylander avant ce scan."""
    if int(PHYSICAL_CARDS.get(def_id, 0) or 0) > 0:
        return True

    collection_name = "characters" if def_id in ALL_CHARACTERS else "cards"
    for item in PLAYER_DATA.get(collection_name, []):
        if item.get("defId") != def_id:
            continue
        owned = ((item.get("ownership") or {}).get("owned") or {})
        if int(owned.get("digitalCount", 0) or 0) > 0:
            return True
        if int(owned.get("physicalCount", 0) or 0) > 0:
            return True
    return False


def award_duplicate_scan_level(def_id):
    """Une nouvelle copie physique d'un objet déjà possédé donne +1 niveau."""
    if def_id in ALL_CHARACTERS:
        progress = get_character_progress(def_id)
        old_level = progress["level"]
        if old_level >= MAX_CHARACTER_LEVEL:
            sync_character_progress_item(def_id)
            return old_level, old_level

        new_level = min(MAX_CHARACTER_LEVEL, old_level + 1)
        CHARACTER_PROGRESS[str(def_id)] = {
            "level": new_level,
            # On conserve la progression partielle du niveau courant.
            "earnedXp": progress["earnedXp"],
            "maxXp": progress["maxXp"]
        }
        sync_character_progress_item(def_id)
        return old_level, new_level

    if def_id in ALL_CARDS:
        progress = get_card_progress(def_id)
        old_level = progress["level"]
        if old_level >= MAX_CHARACTER_LEVEL:
            sync_card_progress_item(def_id)
            return old_level, old_level

        new_level = min(MAX_CHARACTER_LEVEL, old_level + 1)
        CARD_PROGRESS[str(def_id)] = {
            "level": new_level,
            "earnedXp": 0,
            "maxXp": XP_PER_LEVEL
        }
        sync_card_progress_item(def_id)
        return old_level, new_level

    return None, None


# ============================================================
# DIGITAL COLLECTION
# ============================================================
# TEMPORAIRE : affiche toute la collection pour le travail de localisation.
# Ne modifie pas DIGITAL_CARDS/save.json ; remettre False pour revenir au comportement normal.
LOCALIZATION_UNLOCK_ALL = False
# Migration : si l'ancienne sauvegarde ne possède pas encore le champ
# "digitalCards", on conserve le comportement de test précédent avec
# une seule carte de départ. Dès la prochaine sauvegarde, la collection
# numérique devient persistante dans save.json.
TEST_START_CARD_ID = (
    COLLECTABLE_CARDS[0]
    if COLLECTABLE_CARDS
    else (ALL_CARDS[0] if ALL_CARDS else None)
)

# ------------------------------------------------------------
# PERSONNAGES / CARTES DE DÉPART
# ------------------------------------------------------------
# Les 3 Skylanders donnés à la fin du tutoriel de base. Le client
# (PostMatchSummaryManager.ShowTutorialCardRewards) affiche simplement
# les 3 premiers personnages possédés : c'est au serveur de les donner.
STARTER_CHARACTERS = [
    "69ce4f93-3e4e-4018-9773-0c2873fda0ff",  # Trigger Happy
    "49c037d5-b4a8-4098-8108-a74ca0114267",  # Jet-Vac
    "8a83f018-911b-4105-8b93-a7d4fec28909",  # Spitfire
]

# Skylanders jouables (nom traduit dans le jeu). Les autres personnages des
# définitions sont des ennemis (Kaos, Chompies, Trolls...) et ne doivent pas
# apparaître dans la collection.
PLAYABLE_SKYLANDERS = [
    "e703d5cf-610d-49d9-844d-654cfa353cd7", "c43f8ff1-e626-434a-b7cd-f59c37877188",
    "61cec597-2186-4ac2-b307-cffc32651b2e", "c811766b-e48e-4eec-a627-0cf678177b3d",
    "5fa4d61b-c9b5-49d7-b3a8-e1d027caba8e", "70b05500-b389-4928-a214-fe77693e1818",
    "dead67fa-a67b-4d9b-88eb-6d9e11c4c35f", "e2255f59-f9b9-45ca-a771-8b8310a0f71a",
    "c605e8ee-9f5d-4c4d-9293-376c1462be93", "49c037d5-b4a8-4098-8108-a74ca0114267",
    "7f3438ce-2776-4cfa-b2b4-fe868ab90a77", "a9c621df-5940-43ec-aa0a-a77b28d8f4f9",
    "a242ad04-6d3d-4df6-bca0-52aa853d5b16", "bb7c11cd-63e3-48a3-89c7-b376133a3a9f",
    "f68934ef-42aa-4eb2-a17d-0d8f01db9d56", "bdd83cbc-a27d-472d-ba1b-c9cf8cb32e1a",
    "253bbb34-e9f7-4aeb-ba75-b799f67cb382", "676b2e66-aded-4232-8919-deb8ec0ad8fb",
    "b6bc585c-3ae5-4467-b0be-9e6853e8c6cf", "8a83f018-911b-4105-8b93-a7d4fec28909",
    "34bbc5b7-d8f5-4083-a483-2b17c18fe42f", "4c536f7f-c3e0-4b1d-a704-d1334b954ff2",
    "91562cde-4fb1-4573-8577-7138a61f5c5c", "41aab9f2-b16d-42c3-8325-ff4b44a36d92",
    "69ce4f93-3e4e-4018-9773-0c2873fda0ff", "676d1eea-748c-483e-9c0e-f493324939e7",
    "293406c2-896c-4333-8c95-6af61cd18014", "8d920b12-a0cf-4911-a541-f9f82f93dfb5",
]


def get_starter_card_ids():
    """30 cartes de base (IsBasic) + cartes Common propres aux 3 starters."""
    cards = list(BASIC_CARD_IDS)
    for def_id, info in CARD_INFO.items():
        if def_id not in COLLECTABLE_CARDS or def_id in cards:
            continue
        if info["rarity"] == "common" and any(c in STARTER_CHARACTERS for c in info["limited"]):
            cards.append(def_id)
    return cards


if OWNED_CHARACTERS is None:
    if IS_NEW_PLAYER:
        # Nouveau joueur : 3 Skylanders + cartes de départ.
        OWNED_CHARACTERS = set(STARTER_CHARACTERS)
        for _card_id in get_starter_card_ids():
            DIGITAL_CARDS[_card_id] = max(1, int(DIGITAL_CARDS.get(_card_id, 0) or 0))
        print("NOUVEAU JOUEUR -> starters :", len(OWNED_CHARACTERS),
              "| cartes de départ :", len(get_starter_card_ids()))
    else:
        # Ancienne sauvegarde : avant, tous les personnages étaient débloqués.
        # On garde tous les Skylanders jouables (sans les ennemis).
        OWNED_CHARACTERS = set(PLAYABLE_SKYLANDERS) & set(ALL_CHARACTERS)
        print("MIGRATION -> Skylanders conservés :", len(OWNED_CHARACTERS))


def get_extra_deck_card_ids():
    return [d for card in EXTRA_CARDS.values() for d in card["deck"] if d in ALL_CARDS] + [d for d in SINGLE_CARDS if d in ALL_CARDS]


def build_digital_card_inventory():
    # Cartes de deck des cartes en plus : toujours possédées
    inventory = [make_xp_info(d, True) for d in get_extra_deck_card_ids() if d not in DIGITAL_CARDS and d not in PHYSICAL_CARDS]

    if LOCALIZATION_UNLOCK_ALL:
        # Vue temporaire : toutes les cartes réellement collectables sont possédées.
        # On ne touche volontairement pas à DIGITAL_CARDS afin de ne pas polluer save.json.
        source = ((def_id, max(1, int(DIGITAL_CARDS.get(def_id, 0) or 0)))
                  for def_id in COLLECTABLE_CARDS)
    else:
        # Cartes possédées = copies numériques + cartes physiques scannées.
        # (Avant, une carte seulement scannée n'apparaissait pas dans la collection.)
        owned_ids = list(DIGITAL_CARDS.keys()) + [
            d for d in PHYSICAL_CARDS.keys() if d not in DIGITAL_CARDS
        ]
        source = ((d, int(DIGITAL_CARDS.get(d, 0) or 0)) for d in owned_ids)

    for def_id, count in source:
        count = int(count or 0)
        physical = int(PHYSICAL_CARDS.get(def_id, 0) or 0)
        if count <= 0 and physical <= 0:
            continue

        # Ignore les IDs qui ne correspondent plus à une définition carte connue.
        if def_id not in ALL_CARDS:
            continue

        item = make_xp_info(def_id, True)
        item["ownership"]["owned"]["digitalCount"] = count
        item["ownership"]["owned"]["physicalCount"] = physical
        inventory.append(item)

    return inventory


INITIAL_DIGITAL_CARD_INVENTORY = build_digital_card_inventory()

PLAYER_DATA = {
    "playerMatchRecord": {
        "wins": MATCH_RECORD["wins"],
        "losses": MATCH_RECORD["losses"]
    },

    # Garde la valeur élevée déjà utilisée jusque-là.
    # Les rewards Story sont quand même ajoutées à ce solde.
    "coins": SAVED_COINS if SAVED_COINS is not None else 0,

    "cards": INITIAL_DIGITAL_CARD_INVENTORY,

    "characters": build_character_inventory(),

    "goldenTicketsInventory": {
        "playerId": "local-player",
        "commonTickets": int(GOLDEN_TICKET_STATE.get("commonTickets", 0)),
        "rareTickets": int(GOLDEN_TICKET_STATE.get("rareTickets", 0)),
        "epicTickets": int(GOLDEN_TICKET_STATE.get("epicTickets", 0)),
        "ultimateTickets": int(GOLDEN_TICKET_STATE.get("ultimateTickets", 0)),
        "goldenPointsProgress": float(GOLDEN_TICKET_STATE.get("progress", 0.0)),
        "nextTicket": str(GOLDEN_TICKET_STATE.get("nextTicket", "ultimate"))
    },

    "cardCount": len(INITIAL_DIGITAL_CARD_INVENTORY),
    "characterCount": len(build_character_inventory()),
    "characterScore": 0,
    "playerName": SAVED_PLAYER_NAME or "BattlecastPlayer",
    # Faux : le jeu demande lui-même le pseudo (premier VS ou liste d'amis).
    "customNameSet": bool(SAVED_PLAYER_NAME) and SAVED_PLAYER_NAME != "BattlecastPlayer"
}

# Niveau demande par le dernier royaume (Kaos).
MAX_REALM_LEVEL = 61


def get_skylanders_level():
    """Skylanders Level = somme des niveaux des Skylanders possedes.

    La formule exacte du serveur d'origine n'est pas connue : celle-ci monte a
    chaque nouveau Skylander et a chaque niveau gagne, comme dans le jeu.
    """
    return sum(
        max(1, int(item.get("level", 1) or 1))
        for item in PLAYER_DATA.get("characters", [])
        if isinstance(item, dict)
    )


def player_data_for_client():
    """Recalcule les valeurs qui dependent de la progression avant l'envoi."""
    level = get_skylanders_level()
    if OPTIONS["tout_debloquer"]:
        # Tout debloque : au moins le niveau demande par le dernier royaume.
        level = max(level, MAX_REALM_LEVEL)
    PLAYER_DATA["characterScore"] = level
    PLAYER_DATA["characterCount"] = len(PLAYER_DATA.get("characters", []))
    PLAYER_DATA["playerMatchRecord"] = {
        "wins": MATCH_RECORD["wins"], "losses": MATCH_RECORD["losses"]
    }
    if not OPTIONS["tout_debloquer"]:
        return dict(PLAYER_DATA, playerName=player_tag())

    # Triche "unlock all" : tous les personnages (ennemis et boss compris) et toutes les
    # cartes. Uniquement dans la réponse : rien n'est ajouté à la partie enregistrée.
    everything = dict(PLAYER_DATA, playerName=player_tag())
    for name, count, ids in (("characters", "characterCount", ALL_CHARACTERS),
                             ("cards", "cardCount", COLLECTABLE_CARDS + get_enemy_card_ids())):
        owned = {item.get("defId"): item for item in PLAYER_DATA.get(name, [])}
        items = [owned.pop(def_id, None) or make_xp_info(def_id, False) for def_id in dict.fromkeys(ids)]
        everything[name] = items + list(owned.values())
        everything[count] = len(everything[name])
    return everything


def player_tag():
    """Nom#code, comme dans le jeu d'origine : c'est ce qu'on donne à un ami.
    Le jeu enlève lui-même la partie après # pendant les matchs."""
    name = PLAYER_DATA.get("playerName") or "BattlecastPlayer"
    return name + "#" + FRIENDS_DATA["code"] if FRIENDS_DATA["code"] else name


def set_player_name(text):
    name = clean_name(str(text or "").split("#")[0].strip())[:16].strip()
    if not name or name == "?":
        return False
    PLAYER_DATA["playerName"], PLAYER_DATA["customNameSet"] = name, True
    save_progress()
    print("Nom du joueur ->", name, flush=True)
    return True


def get_enemy_card_ids():
    """Cartes jouables jamais collectables dans le jeu : ennemis, boss et cartes créées en combat.
    Les types 64 et 128 sont des attaques, pas des cartes de deck."""
    return [d for d in ALL_CARDS if d not in COLLECTABLE_CARDS and CARD_INFO.get(d, {}).get("type") in (1, 2, 4, 512)]


def decks_for_game():
    """Une carte en plus retirée du dossier peut rester dans un deck : le jeu ne la connaît plus, elle n'est pas envoyée."""
    known = set(ALL_CHARACTERS)
    if not known:
        return DECKS
    known.update(ALL_CARDS)
    return [dict(d, **{k: [c for c in d[k] if not isinstance(c, str) or c in known]
                       for k in ("characters", "cards") if isinstance(d.get(k), list)}) for d in DECKS]


# Vrai pendant une restauration : l'ancienne partie ne doit plus rien écrire.
SAVE_BLOCKED = False


def save_progress():
    if SAVE_BLOCKED:
        return
    data = {
        "missions": MISSIONS,
        "tutorials": TUTORIALS,
        "decks": DECKS,
        "locker": LOCKER,
        "coins": PLAYER_DATA.get("coins", 0),
        "physicalCards": PHYSICAL_CARDS,
        "claimedSerials": CLAIMED_SERIALS,
        "physicalCardInstances": {
            target: [
                {k: v for k, v in instance.items() if not k.startswith("_")}
                for instance in instances
            ]
            for target, instances in PHYSICAL_CARD_INSTANCES.items()
        },
        "wheelState": WHEEL_STATE,
        "featuredState": FEATURED_STATE,
        "freePackState": FREE_PACK_STATE,
        "questVsWins": QUEST_VS_WINS,
        "matchRecord": MATCH_RECORD,
        "dailyCoinsState": DAILY_COINS_STATE,
        "digitalCards": DIGITAL_CARDS,
        "characterProgress": CHARACTER_PROGRESS,
        "cardProgress": CARD_PROGRESS,
        "goldenTicketState": GOLDEN_TICKET_STATE,
        "quests": QUEST_STATE,
        "ownedCharacters": sorted(OWNED_CHARACTERS or []),
        "playerName": PLAYER_DATA.get("playerName", "BattlecastPlayer")
    }

    try:
        # Écriture atomique : on écrit un fichier temporaire puis on le renomme.
        # Si le serveur est coupé pendant l'écriture, save.json reste intact.
        tmp_file = SAVE_FILE + ".tmp"
        with open(tmp_file, "w", encoding="utf-8") as f:
            json.dump(
                data,
                f,
                indent=2,
                ensure_ascii=False
            )
            f.flush()
            os.fsync(f.fileno())
        os.replace(tmp_file, SAVE_FILE)

        print("Sauvegarde écrite.")

    except Exception as e:
        print("ERREUR écriture sauvegarde :", e)


def generate_deck_id():
    i = 1

    while True:
        deck_id = f"local-deck-{i}"

        exists = any(
            deck.get("deckID") == deck_id
            for deck in DECKS
        )

        if not exists:
            return deck_id

        i += 1


def generate_locker_id(mission_id):
    return (
        "mission-reward-"
        + mission_id
        + "-"
        + uuid.uuid4().hex
    )


def get_owned_card_ids():
    if LOCALIZATION_UNLOCK_ALL:
        return list(COLLECTABLE_CARDS)
    if OPTIONS["tout_debloquer"]:
        return list(dict.fromkeys(COLLECTABLE_CARDS + get_enemy_card_ids()))
    ids = [d for d, c in DIGITAL_CARDS.items() if int(c or 0) > 0 and d in ALL_CARDS]
    ids += [d for d, c in PHYSICAL_CARDS.items() if int(c or 0) > 0 and d in ALL_CARDS and d not in ids]
    return ids + [d for d in get_extra_deck_card_ids() if d not in ids]


def build_autofill_card_ids(selected_character_ids, size=30):
    """Deck automatique avec les cartes possédées compatibles avec l'équipe.

    Priorité : cartes propres aux personnages choisis, puis cartes de leurs
    éléments, puis cartes non élémentaires / de base.
    """
    team = set(selected_character_ids or [])
    team_elements = 0
    for c in team:
        team_elements |= int(CHARACTER_META.get(c, {}).get("element", 0) or 0)

    character_cards, element_cards, neutral_cards = [], [], []
    for def_id in get_owned_card_ids():
        info = CARD_INFO.get(def_id)
        if not info:
            continue
        if info["limited"]:
            if team & set(info["limited"]):
                character_cards.append(def_id)
            continue  # carte réservée à un autre personnage
        if not (info["autopop"] or info["basic"]):
            continue
        if info["element"] & team_elements:
            element_cards.append(def_id)
        elif info["element"] in (0, 256) or info["basic"]:
            neutral_cards.append(def_id)

    deck = (character_cards + element_cards + neutral_cards)[:size]
    if not deck:
        deck = list(COLLECTABLE_CARDS[:size])
    return deck


def build_mission_deck(selected_character_ids):
    selected_characters = [
        make_xp_info(character_id, False)
        for character_id in selected_character_ids
    ]

    selected_cards = [
        make_xp_info(card_id, False)
        for card_id in build_autofill_card_ids(selected_character_ids)
    ]

    return {
        "cards": selected_cards,
        "characters": selected_characters,
        "usingCustomDeck": False
    }


def build_custom_mission_deck(deck):
    character_ids = deck.get("characters", [])
    card_ids = deck.get("cards", [])

    if not card_ids:
        print("   ATTENTION : deck custom sans cartes")
        print("   -> fallback vers un deck automatique")
        card_ids = build_autofill_card_ids(character_ids)

    return {
        "cards": [
            make_xp_info(card_id, False)
            for card_id in card_ids
        ],

        "characters": [
            make_xp_info(character_id, False)
            for character_id in character_ids
        ],

        "usingCustomDeck": True
    }


def make_reward_payload(gold_amounts, mission_id):
    """
    Crée le RewardDetails attendu par le client.

    gold_amounts peut contenir plusieurs paliers nouvellement gagnés,
    par exemple [5, 15] lors d'un passage de 1 étoile à 3 étoiles.
    """

    gold = []

    for amount in gold_amounts:
        if amount <= 0:
            continue

        gold.append({
            "goldAmount": int(amount),
            "reason": "MISSION_REWARD"
        })

    return {
        "type": 2,  # LockerPayload.Type.REWARD

        "details": {
            "packs": [],
            "cards": [],
            "gold": gold,
            "goldenPoints": [],
            "goldenTickets": [],
            "achievementType": {
                "Key": 0,
                "Value": ""
            }
        },

        "quests": [],
        "createTime": int(time.time() * 1000),

        # Champ supplémentaire sans danger, utile pour debug côté serveur.
        "missionId": mission_id
    }


def create_mission_reward(mission_id, old_progress, new_progress):
    """
    Donne uniquement les paliers nouvellement franchis.

    Exemples :
      0 -> 3 : reward 1★ + 2★ + 3★
      1 -> 3 : reward 2★ + 3★
      3 -> 3 : rien
    """

    rewards = MISSION_REWARDS.get(mission_id, [])

    if not rewards:
        print(
            "Aucune reward définie pour mission",
            mission_id
        )
        return None

    old_progress = max(0, min(int(old_progress), 3))
    new_progress = max(0, min(int(new_progress), 3))

    if new_progress <= old_progress:
        return None

    newly_earned = []

    # Exemple :
    # old=1 / new=3
    # -> indices 1 et 2
    for star_index in range(old_progress, new_progress):
        if star_index >= len(rewards):
            continue

        amount = rewards[star_index]

        try:
            amount = int(amount)
        except Exception:
            amount = 0

        newly_earned.append(amount)

    positive_rewards = [
        amount
        for amount in newly_earned
        if amount > 0
    ]

    if not positive_rewards:
        print(
            "Mission",
            mission_id,
            ": nouveau palier mais reward = 0"
        )
        return None

    total_gold = sum(positive_rewards)

    # Le backend original attribuait logiquement la monnaie
    # au moment où la reward est créée ; le locker sert à l'affichage.
    PLAYER_DATA["coins"] = (
        int(PLAYER_DATA.get("coins", 0))
        + total_gold
    )

    locker_id = generate_locker_id(mission_id)

    LOCKER[locker_id] = make_reward_payload(
        positive_rewards,
        mission_id
    )

    print(
        "Reward créée :",
        locker_id,
        "| mission =",
        mission_id,
        "| paliers =",
        positive_rewards,
        "| total =",
        total_gold,
        "coins"
    )

    return locker_id


# ============================================================
# ROYAUMES EN PLUS (dossier mods/realms, voir game/Realms.cs)
# ============================================================
# Le jeu lit l'île et les missions ; le serveur, leurs textes et les pièces gagnées à 1, 2 et 3 étoiles.
def load_extra_realms():
    realms, seen = [], set()
    for folder in (os.path.join(os.path.dirname(f), "realms") for f in extra_card_folders()):
        try:
            names = sorted(os.listdir(folder))
        except OSError:
            continue
        for name in names:
            path = os.path.join(folder, name)
            if name in seen or not os.path.exists(os.path.join(path, "realm.txt")):
                continue
            seen.add(name)
            texts, missions = {}, 0
            for file in sorted(os.listdir(path)):
                if file != "texts.json" and not re.fullmatch(r"mission.*\.json", file):
                    continue
                try:
                    with open(os.path.join(path, file), encoding="utf-8-sig") as f:
                        data = json.load(f)
                    if file == "texts.json":
                        texts = {str(k): str(v) for k, v in data.items()}
                    elif re.fullmatch(r"[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}", data["id"]) and data["id"] not in MISSION_REWARDS:
                        MISSION_REWARDS[data["id"]] = [int(v["coins"]) for r in data.get("rewards", []) for v in r["rewardValues"]]
                        missions += 1
                except (OSError, ValueError, KeyError, TypeError, AttributeError) as e:
                    print("Royaume en plus :", name, file, "illisible :", e)
            print("Royaume en plus :", name, "|", missions, "missions")
            realms.append({"name": name, "texts": texts})
    return realms


EXTRA_REALMS = load_extra_realms()


# ============================================================
# DÉBLOCAGE DU MODE HISTOIRE
# ============================================================
# Le client (PlayerDataManager.IsMissionLocked) considère une mission comme
# verrouillée tant qu'elle n'est pas dans la liste renvoyée par GET /missions
# ou que les missions précédentes n'ont pas d'étoile. Les mondes, eux, sont
# débloqués par characterScore (le « Skylanders Level »).
#
# Réglage : "tout_debloquer" dans options.json.
# true : toutes les missions non jouées sont envoyées au jeu avec 1 étoile,
# ce qui débloque tout. C'est uniquement de l'affichage : rien n'est écrit
# dans save.json, et quand tu termines vraiment une mission tu reçois quand
# même toutes ses récompenses (1, 2 et 3 étoiles).


def get_missions_for_client():
    if not OPTIONS["tout_debloquer"]:
        return MISSIONS
    played = {m.get("missionId") for m in MISSIONS if isinstance(m, dict)}
    result = list(MISSIONS)
    for mission_id in MISSION_REWARDS:
        if mission_id not in played:
            result.append({"missionId": mission_id, "progress": 1})
    return result


# ============================================================
# CONFIG / STATIC MODELS
# ============================================================

CONFIG = {
    "version": "1",
    "force_upgrade": False,
    "use_remote_assets": False,
    "device_quality": "high",

    "paths": {
        "playerdecks_v2": f"{BASE_URL}/playerdecks_v2",
        "playercards": f"{BASE_URL}/playercards",
        "commerce": f"{BASE_URL}/commerce",
        "definitions": f"{BASE_URL}/definitions",
        "friends": f"{BASE_URL}/friends",
        "localization": f"{BASE_URL}/localization",
        "locker": f"{BASE_URL}/locker",
        "matchmaking": f"{BASE_URL}/matchmaking",
        "playerdata": f"{BASE_URL}/playerdata",
        "missions": f"{BASE_URL}/missions",
        "quests": f"{BASE_URL}/quests",
        "singleplayer": f"{BASE_URL}/singleplayer",
        "stats": f"{BASE_URL}/stats",
        "assetbundles": f"{BASE_URL}/assetbundles",
        "audioAssets": f"{BASE_URL}/audioAssets",
        # Bouton PRIVACY POLICY du panneau Settings : ouvre la page de la clé Vuforia.
        "privacy_policy": f"{BASE_URL}/vuforia",
        # Bouton TERMS OF SERVICE : ouvre la page d'options.
        "terms_of_service": f"{BASE_URL}/options"
    },

    "settings": {
        "motd_content": "Welcome Back to Battlecast!",
        "offline_names": "",
        "post_match_reset_mode": 0,
        "post_match_data_timeout": 30,
        "activesets": "1"
    },

    "killswitches": {
        "maintenance": False,
        "store": True,
        "scan": bool(OPTIONS["scanner"]),
        "versus": True,
        "story": True,
        "tutorial": True,
        "collection": True,
        "quests": True,
        "rewards": True,
        "golden_ticket_v2": True,
        "friends": True,
        "customplayername": True
    },

    "definition_version": 0
}


# ============================================================
# CLÉ VUFORIA  (scanner des vraies cartes)
# ============================================================
# La clé fournie avec le jeu est annulée. Chacun met la sienne sur la page /vuforia
# (dans le jeu : Settings > VUFORIA KEY). Elle reste dans vuforia_key.txt, à côté du
# serveur, et part au jeu dans /config : l'APK n'a pas besoin d'être refait.
VUFORIA_KEY_FILE = os.path.join(BASE_DIR, "vuforia_key.txt")


def clean_vuforia_key(text):
    """La clé sans espaces ni retours à la ligne, ou None si ce n'en est pas une."""
    key = "".join(str(text or "").split()).strip("\"'")
    return key if re.fullmatch(r"[A-Za-z0-9+/=]{100,2000}", key) else None


def load_vuforia_key():
    try:
        with open(VUFORIA_KEY_FILE, "r", encoding="utf-8-sig") as f:
            key = clean_vuforia_key(f.read())
        if key is None:
            print("vuforia_key.txt ne ressemble pas à une clé Vuforia : ignorée")
        return key
    except FileNotFoundError:
        return None
    except Exception as e:
        print("vuforia_key.txt illisible :", e)
        return None


def save_vuforia_key(key):
    """Enregistre la clé (None = l'enlever). Le bouton SCAN suit."""
    if key is None:
        if os.path.exists(VUFORIA_KEY_FILE):
            os.remove(VUFORIA_KEY_FILE)
    else:
        tmp_file = VUFORIA_KEY_FILE + ".tmp"
        with open(tmp_file, "w", encoding="utf-8") as f:
            f.write(key + "\n")
        os.replace(tmp_file, VUFORIA_KEY_FILE)
    OPTIONS["scanner"] = key is not None
    save_options()


def config_for_client(host="127.0.0.1"):
    """CONFIG, avec la clé Vuforia, le bouton SCAN et le multijoueur dans leur état actuel."""
    config = dict(CONFIG, paths=dict(CONFIG["paths"]), killswitches=dict(CONFIG["killswitches"]))
    key = load_vuforia_key()
    if key:
        config["paths"]["vuforia_key"] = key
    config["killswitches"]["scan"] = bool(key or OPTIONS["scanner"])
    if OPTIONS["multijoueur"]:
        # "adresse:port:0" : le jeu cherche un vrai joueur à travers ce relais.
        # Avec un code d'ami, c'est ce serveur qui fait passer la partie jusqu'à l'ami.
        relay = OPTIONS["relais"] or host
        if ":" not in relay:
            relay += ":%d" % RELAY_PORT
        config["paths"]["multiplayer"] = relay + ":0"
    config["paths"]["multiplayer_id"] = OPTIONS["identifiant"]
    if RELAY_SOCKET is not None:
        # Liste d'amis du jeu, et défis : ils passent toujours par ce serveur.
        config["paths"]["presence"] = "ws://%s:%d/presence" % (host, PORT)
        config["paths"]["challenge"] = "%s:%d:0" % (host, RELAY_PORT)
    return config


# ============================================================
# MULTIJOUEUR
# ============================================================
# Le jeu contient un vrai mode réseau : en VS, un des deux joueurs devient l'hôte du
# match et l'autre s'y connecte, en UDP. BlueStacks et les box empêchent de joindre
# directement un joueur : les deux envoient donc tout ici, et ce relais fait suivre à
# l'autre. Il ne lit pas et ne modifie pas les paquets.
RELAY_PORT = PORT + 1
RELAY_ACTIVE_SECONDS = 60
RELAY_PAIR_SECONDS = 15
RELAY_MATCH_PACKETS = 25        # en 5 secondes : bien plus qu'un joueur qui cherche une partie
RELAY_PLAYERS = {}
RELAY_SOCKET = None
RELAY_THREAD = None


def valid_relay_address(text):
    return bool(re.fullmatch(r"[A-Za-z0-9.\-]+(:\d{1,5})?", text))


def relay_players():
    limit = time.monotonic() - RELAY_ACTIVE_SECONDS
    return [address for address, player in list(RELAY_PLAYERS.items()) if player["last"] > limit]


def player_label(address):
    if address[0] == "ami":
        friend = friend_by_id(address[1])
        return (friend.name if friend else "?") + " (ami)"
    return "%s:%d" % address


def relay_targets(address, player, now):
    """À qui faire suivre. Deux joueurs en plein match restent entre eux : un troisième
    qui cherche une partie ne reçoit pas leurs paquets et ne les dérange pas."""
    peer = player.get("peer")
    if peer:
        other = RELAY_PLAYERS.get(peer)
        if other and other.get("peer") == address and now - other["last"] < RELAY_PAIR_SECONDS:
            return [peer]
        player["peer"] = None
    is_friend = address[0] == "ami"
    if is_friend and address[1] != FRIENDS_RUN["opponent"]:
        return []
    free = []
    for other_address in relay_players():
        other = RELAY_PLAYERS[other_address]
        if (other_address != address and other_address[0] != "ami"
                and not (other.get("peer") and now - other["last"] < RELAY_PAIR_SECONDS)):
            free.append(other_address)
    if not is_friend and FRIENDS_RUN["opponent"]:
        free.append(("ami", FRIENDS_RUN["opponent"]))
    playing = [a for a in free if a in RELAY_PLAYERS and RELAY_PLAYERS[a]["rate"] >= RELAY_MATCH_PACKETS
               and now - RELAY_PLAYERS[a]["last"] < 5]
    if player["rate"] >= RELAY_MATCH_PACKETS and len(playing) == 1:
        player["peer"], RELAY_PLAYERS[playing[0]]["peer"] = playing[0], address
        print("[MULTI] match en cours entre %s et %s" % (player_label(address), player_label(playing[0])), flush=True)
        return playing
    return free


def relay_loop(sock, sock6):
    main = [s for s in (sock, sock6) if s is not None]
    while RELAY_SOCKET is sock:
        extra = {s: n for n, s in list(FRIENDS_RUN["extra"].items())}
        try:
            ready = select.select(main + list(extra), [], [], 0.05 if extra else 0.3)[0]
        except (OSError, ValueError):
            if RELAY_SOCKET is not sock:
                break
            time.sleep(0.01)        # une prise en plus vient d'être fermée
            continue
        for one in ready:
            try:
                data, address = one.recvfrom(4096)
            except OSError:
                continue            # Windows : un joueur a fermé son jeu
            address = address[:2] + ((extra[one],) if one in extra else ())
            if len(address) == 3 and not data.startswith(TUNNEL):
                continue
            try:
                relay_packet(data, address)
            except Exception as e:
                print("[MULTI] paquet ignoré :", e, flush=True)
        now = time.monotonic()
        for a in [a for a, p in list(RELAY_PLAYERS.items()) if now - p["last"] > RELAY_ACTIVE_SECONDS]:
            print("[MULTI] joueur parti :", player_label(a), flush=True)
            RELAY_PLAYERS.pop(a, None)


def relay_packet(data, address):
    if data.startswith(TUNNEL):
        friend, data = tunnel_receive(data, address)
        if friend is None:
            return
        address = ("ami", friend.entry["id"])
    elif data[:2] == b"\x01\x01" and data[4:8] == STUN_COOKIE:
        stun_receive(data)
        return
    elif not is_near_address(address[0]):
        return                  # Internet : seulement les amis, par leur tunnel
    elif data.startswith(LINK_REQUEST):
        answer_link(RELAY_SOCKET, data, address)
        return
    elif not data.startswith(b"BHU\0"):
        return                  # pas un paquet du jeu
    now = time.monotonic()
    player = RELAY_PLAYERS.get(address)
    if player is None or now - player["last"] > RELAY_ACTIVE_SECONDS:
        player = RELAY_PLAYERS[address] = {"last": now, "since": now, "count": 0, "rate": 0, "peer": None}
        print("[MULTI] joueur détecté :", player_label(address), "| actifs :", len(relay_players()), flush=True)
    player["last"] = now
    player["count"] += 1
    if now - player["since"] >= 5:
        player["rate"], player["count"], player["since"] = player["count"], 0, now
    for other in relay_targets(address, player, now):
        if other[0] == "ami":
            friend = friend_by_id(other[1])
            if friend:
                tunnel_send(friend, b"G" + data)
        else:
            udp_send(data, other)


# ------------------------------------------------------------
# Liaison entre les serveurs des joueurs (même port UDP que le relais)
# ------------------------------------------------------------
# Un seul des deux jeux envoie le bilan du match, et ce n'est pas toujours le même. Le
# serveur invité contacte donc celui de l'hôte toutes les quelques secondes : il dit qu'il
# est en ligne, dépose les bilans qu'il a et récupère ceux qui concernent son joueur.
# Une réponse n'est jamais plus grosse que la demande.
LINK_REQUEST, LINK_REPLY, LINK_PART = b"BCS\0", b"BCR\0", b"BCD\0"
LINK_SIZE = 1100
LINK_PART_SIZE = 1000
LINK_PUT_SIZE = 600         # avant l'encodage base64
LINK_EVERY = 4
LINK_ONLINE_SECONDS = 20
ONLINE_PLAYERS = {}         # chez l'hôte : identifiant -> nom, niveau, dernière nouvelle
MATCH_RESULTS = {}          # chez l'hôte : identifiant du match -> joueurs concernés, contenu
MATCH_INCOMING = {}         # chez l'hôte : morceaux d'un bilan en train d'arriver
MATCH_TO_SEND = []          # chez l'invité : bilans pas encore déposés
HOST_LINK = {"last": 0, "players": [], "run": 0}


def clean_name(value):
    return re.sub(r"[\x00-\x1f<>]", "", str(value or ""))[:24] or "?"


def publish_match(match):
    """Garde un match terminé pour les serveurs des joueurs concernés."""
    data = zlib.compress(json.dumps(match, sort_keys=True, ensure_ascii=False).encode("utf-8"), 9)
    match_id = keep_match(match, data)
    if OPTIONS["relais"] and match_id not in MATCH_TO_SEND:
        MATCH_TO_SEND.append(match_id)
    return match_id


def keep_match(match, data):
    match_id = hashlib.sha256(data).hexdigest()[:16]
    MATCH_RESULTS[match_id] = {"data": data, "for": {match_player_server(p) for p in match["PlayerList"]}}
    while len(MATCH_RESULTS) > 20:
        MATCH_RESULTS.pop(next(iter(MATCH_RESULTS)))
    return match_id


def online_players():
    """Les autres joueurs en ligne, vus d'ici."""
    if OPTIONS["relais"]:
        return HOST_LINK["players"] if host_link_ok() else []
    limit = time.monotonic() - LINK_ONLINE_SECONDS
    return [{"id": i, "name": p["name"], "level": p["level"]} for i, p in list(ONLINE_PLAYERS.items()) if p["last"] > limit]


def host_link_ok():
    return bool(HOST_LINK["last"]) and time.monotonic() - HOST_LINK["last"] < LINK_ONLINE_SECONDS


def answer_link(sock, data, address, friend=None):
    if len(data) < LINK_SIZE:
        return
    request = json.loads(data[4:].decode("utf-8"))
    who = str(request.get("id", ""))
    if not re.fullmatch(r"[0-9a-f]{12}", who) or (friend and friend.entry["id"] != who):
        return
    put = request.get("put")
    if put:
        match_id, part, parts = str(put[0]), int(put[1]), int(put[2])
        if not re.fullmatch(r"[0-9a-f]{16}", match_id) or not 0 <= part < parts <= 200:
            return
        if match_id not in MATCH_RESULTS:
            while len(MATCH_INCOMING) >= 10 and match_id not in MATCH_INCOMING:
                MATCH_INCOMING.pop(next(iter(MATCH_INCOMING)))
            pieces = MATCH_INCOMING.setdefault(match_id, {})
            pieces[part] = base64.b64decode(str(put[3]))
            if len(pieces) == parts:
                whole = b"".join(pieces[i] for i in sorted(pieces))
                MATCH_INCOMING.pop(match_id)
                if hashlib.sha256(whole).hexdigest()[:16] == match_id and len(whole) < 200000:
                    # À part : le relais ne doit pas attendre pendant un match.
                    threading.Thread(target=receive_match, args=(match_id, whole), daemon=True).start()
        sock.sendto(LINK_REPLY + json.dumps({"put": [match_id, part]}).encode(), address)
        return
    want = request.get("want")
    if want:
        result = MATCH_RESULTS.get(str(want[0]))
        part = int(want[1])
        if result and who in result["for"] and 0 <= part * LINK_PART_SIZE < len(result["data"]):
            chunk = result["data"][part * LINK_PART_SIZE:(part + 1) * LINK_PART_SIZE]
            sock.sendto(LINK_PART + str(want[0]).encode() + struct.pack("<H", part) + chunk, address)
        return
    if friend is None:
        if who not in ONLINE_PLAYERS and len(ONLINE_PLAYERS) >= 50:
            oldest = min(ONLINE_PLAYERS, key=lambda i: ONLINE_PLAYERS[i]["last"])
            ONLINE_PLAYERS.pop(oldest)
        known = any(p["id"] == who for p in online_players())
        ONLINE_PLAYERS[who] = {"name": clean_name(request.get("name")), "level": int(request.get("level", 0) or 0), "last": time.monotonic()}
        if not known:
            print("[MULTI] en ligne :", ONLINE_PLAYERS[who]["name"], flush=True)
    else:
        friend.place = read_place(request.get("place"))
    have = set(request.get("have") or [])
    waiting = next(([i, (len(m["data"]) + LINK_PART_SIZE - 1) // LINK_PART_SIZE]
                    for i, m in MATCH_RESULTS.items() if who in m["for"] and i not in have), None)
    players = [{"id": OPTIONS["identifiant"], "name": clean_name(PLAYER_DATA.get("playerName")), "level": get_skylanders_level(), "place": my_place()}]
    if friend is None:
        players += [p for p in online_players() if p["id"] != who]
    while True:
        reply = LINK_REPLY + json.dumps({"players": players, "match": waiting}, ensure_ascii=False).encode("utf-8")
        if len(reply) <= LINK_SIZE or not players:
            break
        players.pop()
    sock.sendto(reply, address)


def receive_match(match_id, data):
    """Bilan déposé par le serveur d'un invité."""
    try:
        match = json.loads(zlib.decompressobj().decompress(data, 2000000).decode("utf-8"))
        with STATE_LOCK:
            keep_match(match, data)
            if any(match_player_server(p) == OPTIONS["identifiant"] for p in match["PlayerList"]):
                count_online_match(match, match_id)
    except Exception as e:
        print("[MULTI] bilan reçu illisible :", e, flush=True)


def link_send_match(sock, target, match_id):
    """Dépose un bilan chez l'hôte. Vrai quand tout est arrivé."""
    data = MATCH_RESULTS.get(match_id, {}).get("data")
    if data is None:
        return True
    parts = (len(data) + LINK_PUT_SIZE - 1) // LINK_PUT_SIZE
    for part in range(parts):
        chunk = base64.b64encode(data[part * LINK_PUT_SIZE:(part + 1) * LINK_PUT_SIZE]).decode()
        for _ in range(12):
            reply = link_ask(sock, target, {"id": OPTIONS["identifiant"], "put": [match_id, part, parts, chunk]})
            if reply is not None and reply.get("put") == [match_id, part]:
                break
        else:
            return False
    return True


def link_ask(sock, target, content):
    """Envoie une demande et attend sa réponse (None si rien n'arrive)."""
    data = LINK_REQUEST + json.dumps(content, ensure_ascii=False).encode("utf-8")
    sock.sendto(data.ljust(LINK_SIZE), target)
    want = content.get("want")
    limit = time.monotonic() + 0.8
    while time.monotonic() < limit:
        try:
            data, _ = sock.recvfrom(4096)
        except socket.timeout:
            continue
        except ConnectionResetError:
            return None
        if want is None and data.startswith(LINK_REPLY):
            reply = json.loads(data[4:].decode("utf-8"))
            if ("put" in reply) == ("put" in content):      # sinon : réponse en retard à une autre demande
                return reply
        if want is not None and data.startswith(LINK_PART + want[0].encode() + struct.pack("<H", want[1])):
            return data[22:]
    return None


def link_fetch_match(sock, target, match_id, parts):
    data = b""
    for part in range(min(int(parts), 200)):
        for _ in range(12):
            chunk = link_ask(sock, target, {"id": OPTIONS["identifiant"], "want": [match_id, part]})
            if chunk is not None:
                break
        else:
            return None
        data += chunk
    if hashlib.sha256(data).hexdigest()[:16] != match_id:
        return None
    return json.loads(zlib.decompress(data).decode("utf-8"))


def link_round(sock, target, still):
    """Un échange avec un autre serveur. Renvoie (réponse, encore un bilan à prendre ?)."""
    with STATE_LOCK:
        hello = {"id": OPTIONS["identifiant"], "name": clean_name(PLAYER_DATA.get("playerName")),
                 "level": get_skylanders_level(), "have": MATCH_RECORD["online"][-10:], "place": my_place()}
    reply = link_ask(sock, target, hello) or link_ask(sock, target, hello) or link_ask(sock, target, hello)
    waiting = (reply or {}).get("match")
    if waiting:
        match = link_fetch_match(sock, target, str(waiting[0]), waiting[1])
        if match is not None:
            with STATE_LOCK:
                if still() and not count_online_match(match, str(waiting[0])):
                    MATCH_RECORD["online"] = (MATCH_RECORD["online"] + [str(waiting[0])])[-30:]
            return reply, True
    return reply, False


def link_loop(run, host):
    """Chez l'invité : garde le contact avec le serveur de l'hôte."""
    name, _, port = host.partition(":")
    told = None
    while HOST_LINK["run"] == run:
        try:
            target = (socket.gethostbyname(name), int(port or RELAY_PORT))
            with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
                sock.settimeout(0.3)
                while HOST_LINK["run"] == run:
                    reply, more = link_round(sock, target, lambda: HOST_LINK["run"] == run)
                    if reply is not None:
                        HOST_LINK["last"] = time.monotonic()
                        HOST_LINK["players"] = [{"id": str(p.get("id")), "name": clean_name(p.get("name")), "level": int(p.get("level", 0) or 0)}
                                                for p in reply.get("players") or [] if isinstance(p, dict)][:50]
                        while MATCH_TO_SEND and link_send_match(sock, target, MATCH_TO_SEND[0]):
                            MATCH_TO_SEND.pop(0)
                    if host_link_ok() != told:
                        told = host_link_ok()
                        print("[MULTI]", "relié à l'hôte" if told else "l'hôte ne répond pas :", "" if told else host, flush=True)
                    if not more:
                        time.sleep(LINK_EVERY)
        except Exception as e:
            if told is not False:
                told = False
                print("[MULTI] hôte injoignable :", e, flush=True)
            time.sleep(LINK_EVERY)


# ------------------------------------------------------------
# Jouer à distance : codes d'ami
# ------------------------------------------------------------
# Chaque joueur a un code. L'un des deux tape celui de l'autre, une seule fois. Ensuite les
# deux serveurs se retrouvent à chaque démarrage et se parlent directement en UDP :
#   1. Rendez-vous : chacun dépose ses adresses, chiffrées, sur un service public de
#      messages (ntfy.sh). Sans le code, elles sont illisibles.
#   2. Les deux s'envoient des paquets en même temps : chaque box croit que l'autre répond
#      et laisse passer. Rien à régler. Quand la box l'accepte (UPnP), un port est aussi
#      ouvert pendant le jeu, ce qui aide face à une connexion plus stricte.
#      Une connexion « stricte » (4G souvent) change de port à chaque destinataire. L'ami
#      strict parle alors depuis beaucoup de prises et l'autre essaie beaucoup de ports,
#      jusqu'à ce que deux se croisent. Seul le cas strict contre strict reste sans solution.
#   3. Les paquets du jeu passent dans ce tunnel. Ils ne passent jamais par ntfy.sh.
FRIENDS_FILE = os.path.join(BASE_DIR, "friends.json")
FRIEND_LETTERS = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ"     # sans 0/O ni 1/I
FRIENDS_MAX = 50
STUN_SERVERS = (("stun.l.google.com", 19302), ("stun.cloudflare.com", 3478))
STUN_COOKIE = b"\x21\x12\xa4\x42"
TUNNEL = b"BCT\0"
TUNNEL_PIECE = 1150             # au-dessus, le paquet part en morceaux
TUNNEL_DEAD_SECONDS = 12
EXTRA_SOCKETS = 200             # connexion stricte : prises ouvertes en même temps
RENDEZVOUS_DAILY_MAX = 200      # ntfy.sh en accepte 250 par jour
# Certificats racine de Let's Encrypt (publics) : certains Windows ne les ont pas encore.
EXTRA_ROOTS = """\
-----BEGIN CERTIFICATE-----
MIIFazCCA1OgAwIBAgIRAIIQz7DSQONZRGPgu2OCiwAwDQYJKoZIhvcNAQELBQAw
TzELMAkGA1UEBhMCVVMxKTAnBgNVBAoTIEludGVybmV0IFNlY3VyaXR5IFJlc2Vh
cmNoIEdyb3VwMRUwEwYDVQQDEwxJU1JHIFJvb3QgWDEwHhcNMTUwNjA0MTEwNDM4
WhcNMzUwNjA0MTEwNDM4WjBPMQswCQYDVQQGEwJVUzEpMCcGA1UEChMgSW50ZXJu
ZXQgU2VjdXJpdHkgUmVzZWFyY2ggR3JvdXAxFTATBgNVBAMTDElTUkcgUm9vdCBY
MTCCAiIwDQYJKoZIhvcNAQEBBQADggIPADCCAgoCggIBAK3oJHP0FDfzm54rVygc
h77ct984kIxuPOZXoHj3dcKi/vVqbvYATyjb3miGbESTtrFj/RQSa78f0uoxmyF+
0TM8ukj13Xnfs7j/EvEhmkvBioZxaUpmZmyPfjxwv60pIgbz5MDmgK7iS4+3mX6U
A5/TR5d8mUgjU+g4rk8Kb4Mu0UlXjIB0ttov0DiNewNwIRt18jA8+o+u3dpjq+sW
T8KOEUt+zwvo/7V3LvSye0rgTBIlDHCNAymg4VMk7BPZ7hm/ELNKjD+Jo2FR3qyH
B5T0Y3HsLuJvW5iB4YlcNHlsdu87kGJ55tukmi8mxdAQ4Q7e2RCOFvu396j3x+UC
B5iPNgiV5+I3lg02dZ77DnKxHZu8A/lJBdiB3QW0KtZB6awBdpUKD9jf1b0SHzUv
KBds0pjBqAlkd25HN7rOrFleaJ1/ctaJxQZBKT5ZPt0m9STJEadao0xAH0ahmbWn
OlFuhjuefXKnEgV4We0+UXgVCwOPjdAvBbI+e0ocS3MFEvzG6uBQE3xDk3SzynTn
jh8BCNAw1FtxNrQHusEwMFxIt4I7mKZ9YIqioymCzLq9gwQbooMDQaHWBfEbwrbw
qHyGO0aoSCqI3Haadr8faqU9GY/rOPNk3sgrDQoo//fb4hVC1CLQJ13hef4Y53CI
rU7m2Ys6xt0nUW7/vGT1M0NPAgMBAAGjQjBAMA4GA1UdDwEB/wQEAwIBBjAPBgNV
HRMBAf8EBTADAQH/MB0GA1UdDgQWBBR5tFnme7bl5AFzgAiIyBpY9umbbjANBgkq
hkiG9w0BAQsFAAOCAgEAVR9YqbyyqFDQDLHYGmkgJykIrGF1XIpu+ILlaS/V9lZL
ubhzEFnTIZd+50xx+7LSYK05qAvqFyFWhfFQDlnrzuBZ6brJFe+GnY+EgPbk6ZGQ
3BebYhtF8GaV0nxvwuo77x/Py9auJ/GpsMiu/X1+mvoiBOv/2X/qkSsisRcOj/KK
NFtY2PwByVS5uCbMiogziUwthDyC3+6WVwW6LLv3xLfHTjuCvjHIInNzktHCgKQ5
ORAzI4JMPJ+GslWYHb4phowim57iaztXOoJwTdwJx4nLCgdNbOhdjsnvzqvHu7Ur
TkXWStAmzOVyyghqpZXjFaH3pO3JLF+l+/+sKAIuvtd7u+Nxe5AW0wdeRlN8NwdC
jNPElpzVmbUq4JUagEiuTDkHzsxHpFKVK7q4+63SM1N95R1NbdWhscdCb+ZAJzVc
oyi3B43njTOQ5yOf+1CceWxG1bQVs5ZufpsMljq4Ui0/1lvh+wjChP4kqKOJ2qxq
4RgqsahDYVvTH9w7jXbyLeiNdd8XM2w9U/t7y0Ff/9yi0GE44Za4rF2LN9d11TPA
mRGunUHBcnWEvgJBQl9nJEiU0Zsnvgc/ubhPgXRR4Xq37Z0j4r7g1SgEEzwxA57d
emyPxgcYxn/eR44/KJ4EBs+lVDR3veyJm+kXQ99b21/+jh5Xos1AnX5iItreGCc=
-----END CERTIFICATE-----
-----BEGIN CERTIFICATE-----
MIICGzCCAaGgAwIBAgIQQdKd0XLq7qeAwSxs6S+HUjAKBggqhkjOPQQDAzBPMQsw
CQYDVQQGEwJVUzEpMCcGA1UEChMgSW50ZXJuZXQgU2VjdXJpdHkgUmVzZWFyY2gg
R3JvdXAxFTATBgNVBAMTDElTUkcgUm9vdCBYMjAeFw0yMDA5MDQwMDAwMDBaFw00
MDA5MTcxNjAwMDBaME8xCzAJBgNVBAYTAlVTMSkwJwYDVQQKEyBJbnRlcm5ldCBT
ZWN1cml0eSBSZXNlYXJjaCBHcm91cDEVMBMGA1UEAxMMSVNSRyBSb290IFgyMHYw
EAYHKoZIzj0CAQYFK4EEACIDYgAEzZvVn4CDCuwJSvMWSj5cz3es3mcFDR0HttwW
+1qLFNvicWDEukWVEYmO6gbf9yoWHKS5xcUy4APgHoIYOIvXRdgKam7mAHf7AlF9
ItgKbppbd9/w+kHsOdx1ymgHDB/qo0IwQDAOBgNVHQ8BAf8EBAMCAQYwDwYDVR0T
AQH/BAUwAwEB/zAdBgNVHQ4EFgQUfEKWrt5LSDv6kviejM9ti6lyN5UwCgYIKoZI
zj0EAwMDaAAwZQIwe3lORlCEwkSHRhtFcP9Ymd70/aTSVaYgLXTWNLxBo1BfASdW
tL4ndQavEi51mI38AjEAi/V3bNTIZargCyzuFJ0nN6T5U6VR5CmD1/iQMVtCnwr1
/q4AaOeMSQ+2b1tbFfLn
-----END CERTIFICATE-----
"""

FRIENDS_LOCK = threading.RLock()
FRIENDS_DATA = {"code": "", "friends": [], "invites": [], "seen": []}
FRIENDS = {}                    # secret -> Friend
FRIENDS_RUN = {"run": 0, "stream": 0, "open": frozenset(), "stream_ok": False, "day": "", "sent": 0,
               "stun": {}, "stun_wait": {}, "gathered": 0, "candidates": [], "upnp": None, "strict": None,
               "opponent": None, "next_search": 0, "extra": {}, "extra_number": 0, "started": 0}
FRIENDS_JOBS = queue.Queue()
FRIENDS_SEEN = []               # messages déjà lus
RELAY_SOCKET6 = None


def small_hash(secret, use, size=16):
    return hashlib.blake2b(secret, digest_size=size, person=use.encode()).digest()


def seal(key, data):
    """Chiffre et signe (Python n'a pas d'AES en standard : SHAKE-256 + BLAKE2)."""
    nonce = os.urandom(12)
    stream = hashlib.shake_256(b"c" + key + nonce).digest(len(data))
    mixed = (int.from_bytes(data, "little") ^ int.from_bytes(stream, "little")).to_bytes(len(data), "little")
    return nonce + hashlib.blake2b(nonce + mixed, key=key, digest_size=12).digest() + mixed


def unseal(key, data):
    """Contenu, ou None si le message n'a pas été fait avec cette clé."""
    nonce, sign, mixed = data[:12], data[12:24], data[24:]
    if len(sign) != 12 or not hmac.compare_digest(sign, hashlib.blake2b(nonce + mixed, key=key, digest_size=12).digest()):
        return None
    stream = hashlib.shake_256(b"c" + key + nonce).digest(len(mixed))
    return (int.from_bytes(mixed, "little") ^ int.from_bytes(stream, "little")).to_bytes(len(mixed), "little")


class Friend:
    def __init__(self, entry):
        self.entry = entry
        self.secret = bytes.fromhex(entry["secret"])
        self.topic = "bc-" + small_hash(self.secret, "topic").hex()
        self.room_key = small_hash(self.secret, "room", 32)
        self.keys()
        self.candidates = []        # adresses à essayer
        self.paths = {}             # adresse -> {"last", "rtt"} : adresses qui ont répondu
        self.tokens = {}            # essai envoyé -> (adresse, heure)
        self.active = None
        self.level = 0
        self.punch_until = 0
        self.next_ping = 0
        self.strict = False         # sa connexion change de port à chaque destinataire
        self.ports = []             # ports que le service STUN a vus chez lui
        self.guess = None           # ports à essayer chez lui
        self.guess_token = b""
        self.extra = []             # nos prises en plus (numéros dans FRIENDS_RUN["extra"])
        self.extra_turn = 0
        self.next_ask = time.monotonic()
        self.tries = 0
        self.last_invite = self.last_sent = -99999      # derniers messages de rendez-vous
        self.heard = -99999         # dernier message de rendez-vous reçu
        self.blocked = False
        self.inbox = queue.Queue(200)
        self.pieces = {}
        self.said_search = 0
        self.place = None           # où il est dans le jeu, None s'il ne joue pas
        self.told = (False, None)   # ce que notre jeu sait de lui
        self.search, self.search_time = 0, -999     # ce qu'il cherche (voir choose_opponent)

    def keys(self):
        self.key_send = small_hash(self.secret, "t" + OPTIONS["identifiant"], 32)
        self.key_receive = small_hash(self.secret, "t" + self.entry["id"], 32) if self.entry["id"] else None

    @property
    def name(self):
        return self.entry["name"] or self.entry["code"] or "?"

    @property
    def ref(self):
        """Son identifiant dans la liste d'amis du jeu."""
        return self.entry["id"] or self.topic

    # Ces deux méthodes remplacent une prise UDP pour la liaison entre serveurs (link_ask).
    def sendto(self, data, _target=None):
        tunnel_send(self, b"L" + data)

    def recvfrom(self, _size=0):
        try:
            return self.inbox.get(timeout=0.3), None
        except queue.Empty:
            raise socket.timeout() from None


def new_friend_code():
    return "".join(secrets.choice(FRIEND_LETTERS) for _ in range(8))


def read_friend_code(text):
    """Code tapé par le joueur ("Nom#CODE" ou "CODE"), remis en forme. None s'il est incomplet."""
    code = re.sub(r"[\s\-_.]", "", str(text or "").split("#")[-1]).upper()
    return code if len(code) == 8 and all(c in FRIEND_LETTERS for c in code) else None


@functools.lru_cache(maxsize=64)
def friend_mailbox(code):
    """Boîte aux lettres d'un code : (sujet, clé). Volontairement lent à calculer."""
    raw = hashlib.scrypt(code.encode(), salt=b"battlecast-friend", n=2 ** 14, r=8, p=1, dklen=48)
    return "bc-" + raw[:16].hex(), raw[16:]


def load_friends():
    data = {"code": "", "friends": [], "invites": [], "seen": []}
    try:
        with open(FRIENDS_FILE, "r", encoding="utf-8-sig") as f:
            read = json.load(f)
        data["code"] = read_friend_code(read.get("code")) or ""
        data["seen"] = [str(s) for s in read.get("seen") or []][-100:]
        for e in read.get("friends") or []:
            if isinstance(e, dict) and re.fullmatch(r"[0-9a-f]{32}", str(e.get("secret"))) and len(data["friends"]) < FRIENDS_MAX:
                entry = {"id": e["id"] if re.fullmatch(r"[0-9a-f]{12}", str(e.get("id"))) else "",
                         "name": clean_name(e.get("name")) if e.get("name") else "",
                         "secret": e["secret"], "code": read_friend_code(e.get("code")) or ""}
                if entry["id"] or entry["code"]:
                    data["friends"].append(entry)
        for e in read.get("invites") or []:
            if (isinstance(e, dict) and re.fullmatch(r"[0-9a-f]{32}", str(e.get("secret")))
                    and re.fullmatch(r"[0-9a-f]{12}", str(e.get("id")))):
                data["invites"].append({"id": e["id"], "name": clean_name(e.get("name")), "secret": e["secret"],
                                        "date": int(e.get("date", 0) or 0)})
    except FileNotFoundError:
        pass
    except Exception as e:
        # Ne pas écraser un fichier abîmé : il contient la liste d'amis.
        print("[AMIS] friends.json illisible :", e, flush=True)
        try:
            os.replace(FRIENDS_FILE, FRIENDS_FILE + ".bak")
        except OSError:
            pass
    return data


def save_friends():
    with FRIENDS_LOCK:
        try:
            with open(FRIENDS_FILE + ".tmp", "w", encoding="utf-8") as f:
                json.dump(FRIENDS_DATA, f, indent=2, ensure_ascii=False)
            os.replace(FRIENDS_FILE + ".tmp", FRIENDS_FILE)
        except OSError as e:
            print("[AMIS] friends.json non enregistré :", e, flush=True)


# --- Tunnel -------------------------------------------------

def udp_send(data, address):
    """address : (ip, port), ou (ip, port, numéro) pour passer par une prise en plus."""
    if len(address) == 3:
        sock, address = FRIENDS_RUN["extra"].get(address[2]), address[:2]
    else:
        sock = RELAY_SOCKET6 if ":" in address[0] else RELAY_SOCKET
    if sock is None:
        return
    try:
        sock.sendto(data, address)
    except OSError:
        pass                # réseau coupé ou adresse injoignable d'ici


def tunnel_send(friend, plain, address=None):
    address = address or friend.active
    if address is None:
        return
    if len(plain) > TUNNEL_PIECE:
        mark = os.urandom(4)
        total = (len(plain) + TUNNEL_PIECE - 1) // TUNNEL_PIECE
        for i in range(total):
            piece = b"F" + mark + bytes((i, total)) + plain[i * TUNNEL_PIECE:(i + 1) * TUNNEL_PIECE]
            udp_send(TUNNEL + seal(friend.key_send, piece), address)
        return
    udp_send(TUNNEL + seal(friend.key_send, plain), address)


def tunnel_ping(friend, address, now):
    token = os.urandom(8)
    friend.tokens[token] = (address, now)
    while len(friend.tokens) > 1500:
        friend.tokens.pop(next(iter(friend.tokens)))
    tunnel_send(friend, b"P" + token, address)


def tunnel_receive(data, address):
    """Paquet d'un ami. Renvoie (ami, paquet du jeu) quand il faut le faire suivre."""
    friends = list(FRIENDS.values())
    friends.sort(key=lambda f: f.active != address)     # le plus probable d'abord
    for friend in friends:
        plain = unseal(friend.key_receive, data[4:]) if friend.key_receive else None
        if plain is not None:
            break
    else:
        return None, None
    now = time.monotonic()
    kind, body = plain[:1], plain[1:]
    if kind == b"F" and len(body) > 6:
        mark, i, total = body[:4], body[4], body[5]
        pieces = friend.pieces.setdefault(mark, {})
        pieces[i] = body[6:]
        while len(friend.pieces) > 20:
            friend.pieces.pop(next(iter(friend.pieces)))
        if len(pieces) < total:
            return None, None
        friend.pieces.pop(mark, None)
        plain = b"".join(pieces[k] for k in sorted(pieces))
        kind, body = plain[:1], plain[1:]
    if kind == b"P":
        tunnel_send(friend, b"O" + body, address)
        if address not in friend.paths:
            if address not in friend.candidates and len(friend.candidates) < 30:
                friend.candidates.append(address)
            # Il nous joint : lui répondre tout de suite par le même chemin.
            tunnel_ping(friend, address, now)
    elif kind == b"O":
        if body and body == friend.guess_token:
            # Un des ports devinés est le bon : le vérifier normalement.
            friend.guess_token, friend.guess = b"", None
            tunnel_ping(friend, address, now)
            return None, None
        target, sent = friend.tokens.pop(body, (None, 0))
        if target == address:
            rtt = now - sent
            path = friend.paths.setdefault(address, {"rtt": rtt, "first": now})
            path["last"], path["rtt"] = now, min(rtt, path["rtt"] * 0.8 + rtt * 0.2)
            current = friend.paths.get(friend.active)
            if current is None:
                friend.active, friend.tries, friend.blocked, friend.next_ask = address, 0, False, None
                FRIENDS_JOBS.put(("online", friend))
            elif address != friend.active and (path["rtt"] < current["rtt"] * 0.7 or now - current["last"] > 5):
                friend.active = address
    elif kind == b"L":
        if body.startswith(LINK_REQUEST):
            answer_link(friend, body, None, friend)
        elif not friend.inbox.full():
            friend.inbox.put(body)
    elif kind == b"W" and body:
        friend.search, friend.search_time = body[0], now
    elif kind == b"S":
        friend.place = read_place(body.decode("ascii", "replace"))
    elif kind == b"C":
        challenge_from_friend(friend, json.loads(body.decode("utf-8")))
    elif kind == b"N":
        FRIENDS_JOBS.put(("removed", friend))
    elif kind == b"X":
        if friend.active:
            friend_lost(friend, said=True)
    elif kind == b"G" and body.startswith(b"BHU\0"):
        return friend, body
    return None, None


def open_extra(friend):
    """Connexion stricte : beaucoup de prises, donc beaucoup de ports ouverts sur la box."""
    if len(FRIENDS_RUN["extra"]) > EXTRA_SOCKETS // 2:
        return                      # déjà en cours avec un autre ami
    for _ in range(EXTRA_SOCKETS):
        try:
            sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
            sock.setblocking(False)
            sock.bind((HOST, 0))
        except OSError:
            break
        FRIENDS_RUN["extra_number"] += 1
        FRIENDS_RUN["extra"][FRIENDS_RUN["extra_number"]] = sock
        friend.extra.append(FRIENDS_RUN["extra_number"])


def close_extra(friend, keep_used=False):
    used = {a[2] for a in friend.paths if len(a) == 3} if keep_used else set()
    for number in [n for n in friend.extra if n not in used]:
        sock = FRIENDS_RUN["extra"].pop(number, None)
        if sock is not None:
            sock.close()
    friend.extra = [n for n in friend.extra if n in used]


def guess_ports(friend):
    """Ports à essayer chez un ami strict : d'abord près de ceux déjà vus, puis au hasard."""
    near = []
    for step in range(1, 129):
        for port in friend.ports:
            near += [port + step, port - step]
    near = [p for p in dict.fromkeys(near) if 1024 <= p <= 65535][:400]
    far = random.sample(range(1024, 65536), 6000)
    order = []
    while near or far:              # moitié-moitié : on ne sait pas comment sa box choisit
        order += [bucket.pop(0) for bucket in (near, far) if bucket]
        if len(order) >= 4000:
            break
    return order


def friend_lost(friend, said=False):
    friend.active, friend.paths, friend.candidates, friend.punch_until = None, {}, [], 0
    close_extra(friend)
    friend.guess, friend.guess_token = None, b""
    friend.tries, friend.search, friend.place = 0, 0, None
    friend.next_ask = None if said else time.monotonic()      # s'il a dit au revoir, il se manifestera
    RELAY_PLAYERS.pop(("ami", friend.entry["id"]), None)
    print("[AMIS]", friend.name, "est parti" if said else "ne répond plus", flush=True)
    if CHALLENGE and CHALLENGE["friend"] == friend.entry["id"]:
        end_challenge("CHALLENGE_CANCELLED")


def friend_by_id(who):
    """Le tunnel ouvert avec ce joueur, ou None."""
    found = [f for f in FRIENDS.values() if f.active and f.entry["id"] == who]
    return min(found, key=lambda f: f.secret) if found else None


# --- Nos adresses -------------------------------------------

def local_address(target, family=socket.AF_INET):
    """Adresse de ce PC sur le réseau qui mène à target. Aucun paquet n'est envoyé."""
    try:
        with socket.socket(family, socket.SOCK_DGRAM) as sock:
            sock.connect((target, 9))
            return sock.getsockname()[0]
    except OSError:
        return None


def is_public_address(text):
    try:
        return ipaddress.ip_address(text).is_global
    except ValueError:
        return False


def is_near_address(text):
    """Réseau de la maison ou VPN de jeu : les seuls d'où le jeu lui-même peut nous parler."""
    try:
        ip = ipaddress.ip_address(text)
    except ValueError:
        return False
    return not ip.is_global or (ip.version == 4 and int(ip) >> 24 in (25, 26))      # Hamachi, Radmin VPN


def stun_receive(data):
    server = FRIENDS_RUN["stun_wait"].pop(data[8:20], None)
    if server is None:
        return
    place, end = 20, min(len(data), 20 + struct.unpack(">H", data[2:4])[0])
    while place + 4 <= end:
        kind, size = struct.unpack(">HH", data[place:place + 4])
        value = data[place + 4:place + 4 + size]
        if kind in (0x0001, 0x0020) and len(value) >= 8 and value[1] == 1:
            port, ip = struct.unpack(">H", value[2:4])[0], value[4:8]
            if kind == 0x0020:
                port ^= 0x2112
                ip = bytes(a ^ b for a, b in zip(ip, STUN_COOKIE))
            FRIENDS_RUN["stun"][server] = (socket.inet_ntoa(ip), port)
            return
        place += 4 + size + (-size % 4)


def gather_candidates():
    """Toutes les adresses où un ami peut essayer de joindre ce serveur."""
    now = time.monotonic()
    if now - FRIENDS_RUN["gathered"] < 15 and FRIENDS_RUN["candidates"]:
        return FRIENDS_RUN["candidates"]
    FRIENDS_RUN["stun"] = {}
    for attempt in range(3):
        for server in STUN_SERVERS:
            if server not in FRIENDS_RUN["stun"]:
                try:
                    target = socket.getaddrinfo(server[0], server[1], socket.AF_INET, socket.SOCK_DGRAM)[0][4]
                except OSError:
                    continue
                mark = os.urandom(12)
                FRIENDS_RUN["stun_wait"][mark] = server
                udp_send(b"\x00\x01\x00\x00" + STUN_COOKIE + mark, target)
        limit = time.monotonic() + 0.5
        while time.monotonic() < limit and len(FRIENDS_RUN["stun"]) < len(STUN_SERVERS):
            time.sleep(0.02)
        if len(FRIENDS_RUN["stun"]) == len(STUN_SERVERS):
            break
    FRIENDS_RUN["stun_wait"].clear()
    seen = list(FRIENDS_RUN["stun"].values())
    FRIENDS_RUN["strict"] = len(set(seen)) > 1 if len(seen) > 1 else None
    found = []
    main = local_address("192.0.2.1")
    addresses = [main] if main else []
    try:
        addresses += [i[4][0] for i in socket.getaddrinfo(socket.gethostname(), None, socket.AF_INET, socket.SOCK_DGRAM)]
    except OSError:
        pass
    for ip in addresses:
        if not ip.startswith(("127.", "169.254.", "0.")) and (ip, RELAY_PORT) not in found and len(found) < 6:
            found.append((ip, RELAY_PORT))
    found += [a for a in dict.fromkeys(seen) if a not in found]
    if FRIENDS_RUN["upnp"] and FRIENDS_RUN["upnp"]["address"] not in found:
        found.append(FRIENDS_RUN["upnp"]["address"])
    if RELAY_SOCKET6 is not None:
        ip = local_address("2001:4860:4860::8888", socket.AF_INET6)
        if ip and is_public_address(ip):
            found.append((ip, RELAY_PORT))
    FRIENDS_RUN["candidates"], FRIENDS_RUN["gathered"] = found, now
    return found


# --- Box (UPnP) ---------------------------------------------

def upnp_request(url, action, service, values):
    body = ('<?xml version="1.0"?><s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/" '
            's:encodingStyle="http://schemas.xmlsoap.org/soap/encoding/"><s:Body><u:%s xmlns:u="%s">%s</u:%s></s:Body></s:Envelope>'
            % (action, service, "".join("<%s>%s</%s>" % (k, v, k) for k, v in values), action))
    request = urllib.request.Request(url, data=body.encode(), method="POST", headers={
        "Content-Type": 'text/xml; charset="utf-8"', "SOAPAction": '"%s#%s"' % (service, action)})
    try:
        with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(request, timeout=4) as answer:
            return answer.status, answer.read(20000).decode("utf-8", "replace")
    except urllib.error.HTTPError as e:
        return e.code, e.read(20000).decode("utf-8", "replace")


def upnp_find():
    """Cherche la box. Renvoie (adresse de commande, service, notre adresse), ou None."""
    mine = local_address("192.0.2.1")
    if not mine or is_public_address(mine):
        return None
    places = []
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as sock:
        sock.bind((mine, 0))
        sock.setsockopt(socket.IPPROTO_IP, socket.IP_MULTICAST_TTL, 2)
        sock.settimeout(0.3)
        home = mine.rsplit(".", 1)[0]
        for host in ("239.255.255.250", home + ".1", home + ".254"):
            for wanted in ("urn:schemas-upnp-org:device:InternetGatewayDevice:1", "upnp:rootdevice"):
                try:
                    sock.sendto(("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\n"
                                 "MX: 1\r\nST: %s\r\n\r\n" % wanted).encode(), (host, 1900))
                except OSError:
                    pass
        limit = time.monotonic() + 2.5
        while time.monotonic() < limit and len(places) < 12:
            try:
                data, address = sock.recvfrom(4096)
            except socket.timeout:
                continue
            except OSError:
                continue
            found = re.search(rb"(?im)^location:\s*(http://\S+)", data)
            place = found.group(1).decode("ascii", "replace") if found else ""
            # La réponse doit parler d'elle-même : pas question d'aller voir ailleurs.
            if place and urlparse(place).hostname == address[0] and not is_public_address(address[0]) and place not in places:
                places.append(place)
    for place in places:
        try:
            with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(place, timeout=3) as answer:
                text = answer.read(200000).decode("utf-8", "replace")
        except Exception:
            continue
        for block in re.findall(r"<service>(.*?)</service>", text, re.S):
            service = re.search(r"<serviceType>\s*(urn:[\w\-.:]*:WAN(?:IP|PPP)Connection:\d+)\s*<", block)
            control = re.search(r"<controlURL>\s*(\S+?)\s*<", block)
            if service and control:
                url = urljoin(place, html.unescape(control.group(1)))
                if urlparse(url).hostname == urlparse(place).hostname:
                    return url, service.group(1), mine
    return None


def upnp_open():
    """Demande à la box d'ouvrir le port du jeu. Vrai si elle accepte."""
    known = FRIENDS_RUN["upnp"]
    box = known["box"] if known else upnp_find()
    if box is None:
        return False
    url, service, mine = box
    port = known["address"][1] if known else RELAY_PORT
    lease = known["lease"] if known else 3600
    for _ in range(5):
        status, text = upnp_request(url, "AddPortMapping", service, [
            ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", "UDP"), ("NewInternalPort", RELAY_PORT),
            ("NewInternalClient", mine), ("NewEnabled", 1), ("NewPortMappingDescription", "Battlecast"), ("NewLeaseDuration", lease)])
        if status == 200:
            _, text = upnp_request(url, "GetExternalIPAddress", service, [])
            ip = re.search(r"<NewExternalIPAddress>\s*([\d.]+)\s*<", text)
            if not ip or not is_public_address(ip.group(1)):
                upnp_request(url, "DeletePortMapping", service, [("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", "UDP")])
                FRIENDS_RUN["upnp"] = None
                return False        # une deuxième box ou l'opérateur est devant : inutile
            FRIENDS_RUN["upnp"] = {"box": box, "address": (ip.group(1), port), "lease": lease}
            return True
        if "<errorCode>725<" in text and lease:
            lease = 0               # cette box ne sait pas limiter la durée
        elif "<errorCode>718<" in text:
            port = random.randint(20000, 60000)
        else:
            break
    FRIENDS_RUN["upnp"] = None
    return False


def upnp_close():
    known, FRIENDS_RUN["upnp"] = FRIENDS_RUN["upnp"], None
    if known:
        url, service, _ = known["box"]
        try:
            upnp_request(url, "DeletePortMapping", service, [
                ("NewRemoteHost", ""), ("NewExternalPort", known["address"][1]), ("NewProtocol", "UDP")])
        except Exception:
            pass


# --- Rendez-vous --------------------------------------------

def rendezvous_open(path, data=None, headers=None, timeout=20):
    context = ssl.create_default_context()
    if EXTRA_ROOTS.strip():
        context.load_verify_locations(cadata=EXTRA_ROOTS)
    request = urllib.request.Request(OPTIONS["rendezvous"].rstrip("/") + "/" + path, data=data,
                                     headers=dict(headers or {}, **{"User-Agent": "Battlecast-server/" + SERVER_VERSION}))
    return urllib.request.urlopen(request, timeout=timeout, context=context)


def rendezvous_post(topic, key, content, keep=False):
    """Dépose un message chiffré. keep : le garder pour quelqu'un qui n'est pas là."""
    day = time.strftime("%Y-%m-%d")
    if FRIENDS_RUN["day"] != day:
        FRIENDS_RUN["day"], FRIENDS_RUN["sent"] = day, 0
    if FRIENDS_RUN["sent"] >= RENDEZVOUS_DAILY_MAX:
        raise OSError("trop de messages de rendez-vous aujourd'hui")
    FRIENDS_RUN["sent"] += 1
    data = base64.b64encode(seal(key, json.dumps(content, ensure_ascii=False).encode("utf-8")))
    headers = {"Firebase": "no"} if keep else {"Firebase": "no", "Cache": "no"}
    rendezvous_open(topic, data, headers).read(5000)


def rendezvous_topics():
    with FRIENDS_LOCK:
        return [friend_mailbox(FRIENDS_DATA["code"])[0]] + [f.topic for f in FRIENDS.values()]


def rendezvous_listen(run, stream):
    """Écoute les rendez-vous. Une nouvelle écoute remplace l'ancienne quand la liste change."""
    wait, told = 2, False
    while FRIENDS_RUN["run"] == run and FRIENDS_RUN["stream"] == stream:
        topics = rendezvous_topics()
        try:
            # 45 secondes au plus entre deux nouvelles du service : au-delà, la connexion est morte.
            with rendezvous_open(",".join(topics) + "/json?since=12h", timeout=100) as answer:
                for line in answer:
                    if FRIENDS_RUN["run"] != run or FRIENDS_RUN["stream"] != stream:
                        return
                    if not line.strip():
                        continue
                    event = json.loads(line.decode("utf-8"))
                    if event.get("event") == "open":
                        FRIENDS_RUN["open"], FRIENDS_RUN["stream_ok"], wait, told = frozenset(topics), True, 2, False
                        now = time.monotonic()
                        for friend in list(FRIENDS.values()):
                            if not friend.active and now - friend.last_sent > 60 and now - friend.last_invite > 21600:
                                friend.next_ask, friend.tries = now, 0
                    elif event.get("event") == "message" and event.get("id") not in FRIENDS_SEEN:
                        FRIENDS_SEEN.append(event.get("id"))
                        del FRIENDS_SEEN[:-300]
                        try:
                            rendezvous_receive(str(event.get("topic")), base64.b64decode(str(event.get("message")), validate=True))
                        except Exception as e:
                            print("[AMIS] message de rendez-vous ignoré :", e, flush=True)
        except Exception as e:
            if not told and FRIENDS_RUN["run"] == run and FRIENDS_RUN["stream"] == stream:
                told = True
                print("[AMIS] service de rendez-vous injoignable, nouvel essai en cours :", e, flush=True)
        if FRIENDS_RUN["stream"] == stream:
            FRIENDS_RUN["stream_ok"], FRIENDS_RUN["open"] = False, frozenset()
        limit = time.monotonic() + wait
        while time.monotonic() < limit and FRIENDS_RUN["run"] == run and FRIENDS_RUN["stream"] == stream:
            time.sleep(0.2)
        wait = min(wait * 2, 120)


def rendezvous_receive(topic, data):
    with FRIENDS_LOCK:
        mailbox, key = friend_mailbox(FRIENDS_DATA["code"])
        if topic == mailbox:
            plain = unseal(key, data)
            if plain is not None:
                accept_invitation(json.loads(plain.decode("utf-8")))
            return
        friend = next((f for f in FRIENDS.values() if f.topic == topic), None)
        plain = unseal(friend.room_key, data) if friend else None
        if plain is None:
            return
        content = json.loads(plain.decode("utf-8"))
        who = str(content.get("id"))
        if who == OPTIONS["identifiant"] or not re.fullmatch(r"[0-9a-f]{12}", who):
            return                  # notre propre message
        if friend.entry["id"] and friend.entry["id"] != who:
            return
        if content.get("no"):
            forget_friend(friend, "a refusé ou retiré")
            return
        name = clean_name(content.get("name"))
        if friend.entry["id"] != who or friend.entry["name"] != name:
            first = not friend.entry["id"]
            friend.entry.update(id=who, name=name, code="")
            friend.keys()
            save_friends()
            if first:
                print("[AMIS]", name, "est maintenant ton ami", flush=True)
                game_event("INVITE_ACCEPTED")
        now = time.monotonic()
        friend.level, friend.heard = int(content.get("level", 0) or 0), now
        friend.strict = content.get("strict") is True
        friend.ports = [int(p) for p in (content.get("ports") or [])[:4]]
        if not friend.active and now >= friend.punch_until:
            friend.candidates = []          # celles d'avant ne valent plus rien
        for item in (content.get("at") or [])[:12]:
            try:
                address = (str(ipaddress.ip_address(item[0])), int(item[1]))
            except (ValueError, TypeError, IndexError):
                continue
            ip = ipaddress.ip_address(address[0])
            if ip.is_loopback or ip.is_multicast or ip.is_unspecified or not 1024 <= address[1] <= 65535:
                continue
            if address not in friend.candidates:
                friend.candidates.append(address)
        friend.candidates = friend.candidates[-24:]
        if not friend.active:
            friend.punch_until, friend.next_ping, friend.blocked = now + (35 if friend.strict or FRIENDS_RUN["strict"] else 20), now, False
            friend.guess = None
        if content.get("ask") and now - friend.last_sent > 5:
            FRIENDS_JOBS.put(("here", friend, False))


def accept_invitation(content):
    """Quelqu'un a tapé notre code."""
    who, secret = str(content.get("id")), str(content.get("secret"))
    if not re.fullmatch(r"[0-9a-f]{12}", who) or not re.fullmatch(r"[0-9a-f]{32}", secret):
        return
    mark = hashlib.sha256(secret.encode()).hexdigest()[:16]
    if mark in FRIENDS_DATA["seen"] or secret in FRIENDS or any(e["secret"] == secret for e in FRIENDS_DATA["invites"]):
        return                      # déjà reçue, ou ami retiré depuis
    if who == OPTIONS["identifiant"]:
        return print("[AMIS] invitation ignorée : les deux serveurs ont la même identité (options.json copié ?)", flush=True)
    if len(FRIENDS) >= FRIENDS_MAX or len(FRIENDS_DATA["invites"]) >= 20:
        return print("[AMIS] invitation ignorée : la liste est pleine", flush=True)
    invite = {"id": who, "name": clean_name(content.get("name")), "secret": secret, "date": int(time.time() * 1000)}
    FRIENDS_DATA["invites"].append(invite)
    code = read_friend_code(content.get("code"))
    if code and any(f.entry["code"] == code for f in FRIENDS.values()):
        answer_invite(invite_ref(invite), True)     # on avait aussi tapé le sien
        return
    save_friends()
    print("[AMIS]", invite["name"], "veut devenir ton ami : accepte dans la liste d'amis du jeu", flush=True)
    game_event("INVITE_RECEIVED")


def invite_ref(invite):
    return hashlib.sha256(invite["secret"].encode()).hexdigest()[:16]


def answer_invite(ref, accept):
    with FRIENDS_LOCK:
        invite = next((e for e in FRIENDS_DATA["invites"] if invite_ref(e) == ref), None)
        if invite is None:
            return "error"
        FRIENDS_DATA["invites"].remove(invite)
        FRIENDS_DATA["seen"] = (FRIENDS_DATA["seen"] + [ref])[-100:]
        entry = {"id": invite["id"], "name": invite["name"], "secret": invite["secret"], "code": ""}
        if accept:
            FRIENDS_DATA["friends"].append(entry)
            FRIENDS[entry["secret"]] = Friend(entry)
            print("[AMIS]", entry["name"], "est maintenant ton ami", flush=True)
            restart_stream()
        else:
            FRIENDS_JOBS.put(("no", Friend(entry)))
        save_friends()
    game_event("FRIEND_CHANGED")
    return "invite_yes" if accept else "invite_no"


def restart_stream():
    FRIENDS_RUN["stream"] += 1
    threading.Thread(target=rendezvous_listen, args=(FRIENDS_RUN["run"], FRIENDS_RUN["stream"]), daemon=True).start()


def friends_send_loop(run):
    """Envoie les messages de rendez-vous, sans jamais faire attendre le match."""
    renew = 0
    while FRIENDS_RUN["run"] == run:
        # Rien n'est demandé à la box tant qu'il n'y a pas d'ami.
        if OPTIONS["upnp"] and FRIENDS and time.monotonic() > renew:
            renew = time.monotonic() + 1500
            try:
                upnp_open()
            except Exception:
                pass
        try:
            job = FRIENDS_JOBS.get(timeout=0.5)
        except queue.Empty:
            continue
        friend = job[1]
        if job[0] == "removed":
            forget_friend(friend, "t'a retiré de sa liste")
            continue
        if job[0] == "no":
            try:
                rendezvous_post(friend.topic, friend.room_key, {"id": OPTIONS["identifiant"], "no": True}, keep=True)
            except Exception:
                pass
            continue
        if job[0] == "online":
            if any(f is not friend and f.active and f.entry["id"] == friend.entry["id"] for f in list(FRIENDS.values())):
                continue            # deuxième lien avec le même ami (voir forget_double)
            print("[AMIS]", friend.name, "est en ligne |", describe_path(friend), flush=True)
            continue
        if friend.entry["secret"] not in FRIENDS or friend.active:
            continue
        try:
            # Être déjà à l'écoute avant de parler, sinon la réponse serait perdue.
            limit = time.monotonic() + 15
            while friend.topic not in FRIENDS_RUN["open"] and time.monotonic() < limit and FRIENDS_RUN["run"] == run:
                time.sleep(0.05)
            if friend.topic not in FRIENDS_RUN["open"]:
                continue            # hors ligne : on recommencera à la reconnexion
            with STATE_LOCK:
                me = {"id": OPTIONS["identifiant"], "name": clean_name(PLAYER_DATA.get("playerName")), "level": get_skylanders_level()}
            if not friend.entry["id"] and friend.entry["code"]:
                topic, key = friend_mailbox(friend.entry["code"])
                rendezvous_post(topic, key, dict(me, secret=friend.entry["secret"], code=FRIENDS_DATA["code"]), keep=True)
                friend.last_invite = time.monotonic()
            else:
                rendezvous_post(friend.topic, friend.room_key, dict(
                    me, ask=job[2], at=gather_candidates(), strict=FRIENDS_RUN["strict"],
                    ports=[a[1] for a in FRIENDS_RUN["stun"].values()]))
                friend.last_sent = time.monotonic()
        except Exception as e:
            print("[AMIS] rendez-vous non envoyé :", e, flush=True)
            friend.next_ask = time.monotonic() + 60


ASK_AGAIN = (30, 300, 21600)        # puis toutes les 6 heures : c'est l'ami qui appelle en arrivant


def punch_strict(friend, now):
    """Un seul des deux est strict : multiplier les essais jusqu'à ce que deux se croisent."""
    public = [a for a in friend.candidates if len(a) == 2 and ":" not in a[0] and is_public_address(a[0])]
    if friend.strict and not FRIENDS_RUN["strict"]:
        if friend.guess is None:
            friend.guess, friend.guess_token = guess_ports(friend), os.urandom(8)
        for ip in list(dict.fromkeys(a[0] for a in public))[:1]:
            for port in friend.guess[:8]:
                tunnel_send(friend, b"P" + friend.guess_token, (ip, port))
            del friend.guess[:8]
    elif FRIENDS_RUN["strict"] and not friend.strict:
        if not friend.extra:
            open_extra(friend)
        # Chaque prise parle toutes les 5 secondes environ, par petits groupes.
        for number in friend.extra[friend.extra_turn:friend.extra_turn + 10]:
            for address in public[:2]:
                tunnel_ping(friend, address + (number,), now)
        friend.extra_turn = (friend.extra_turn + 10) % max(1000, len(friend.extra))


def friend_tick(friend, now):
    if friend.active:
        if friend.extra and now - friend.paths.get(friend.active, {}).get("first", now) > 3:
            close_extra(friend, keep_used=True)
        path = friend.paths.get(friend.active)
        if path is None or now - path["last"] > TUNNEL_DEAD_SECONDS:
            friend_lost(friend)
            return
        if now >= friend.next_ping:
            late = now - path["last"] > 4
            friend.next_ping = now + (0.5 if late else 2.5)
            tunnel_ping(friend, friend.active, now)
            for address in [a for a in friend.candidates if a != friend.active]:
                other = friend.paths.get(address)
                # Garder les autres chemins ouverts, et tous les réessayer en cas de souci.
                if late or (other and now - other.get("ping", 0) > 10):
                    if other:
                        other["ping"] = now
                    tunnel_ping(friend, address, now)
        return
    if now < friend.punch_until:
        punch_strict(friend, now)
        if now >= friend.next_ping:
            friend.next_ping = now + (0.25 if friend.punch_until - now > 10 else 1)
            for address in list(friend.candidates):
                if len(address) == 2:
                    tunnel_ping(friend, address, now)
        return
    if friend.punch_until:
        friend.punch_until, friend.blocked, friend.candidates = 0, True, []
        close_extra(friend)
        friend.guess, friend.guess_token = None, b""
        friend.next_ask = now + ASK_AGAIN[min(friend.tries, 2)]
        print("[AMIS]", friend.name, "est là, mais les deux connexions ne laissent pas passer |", describe_network(), flush=True)
    if friend.next_ask is not None and now >= friend.next_ask:
        # Une invitation attend 12 heures sur le service : inutile de la répéter.
        friend.next_ask = now + ASK_AGAIN[min(friend.tries, 2) if friend.entry["id"] else 2]
        friend.tries += 1
        FRIENDS_JOBS.put(("here", friend, True))


# Ce qu'un serveur dit à ses amis pendant que son joueur est en VS.
NOT_SEARCHING, WANTS_YOU, IN_MATCH, WANTS_OTHER = 0, 1, 2, 3


def choose_opponent(now):
    """Choisit l'ami que notre joueur affronte. Avec trois amis ou plus qui cherchent en même
    temps, chacun prend la paire au plus petit numéro : les deux côtés font le même choix."""
    here = [p for a, p in list(RELAY_PLAYERS.items()) if a[0] != "ami" and now - p["last"] < 6]
    chosen, locked = None, False
    if CHALLENGE and CHALLENGE["accepted"]:
        chosen = CHALLENGE["friend"]                # un défi : l'adversaire est déjà connu
    elif len(here) == 1:
        peer = here[0]["peer"]
        if peer and peer[0] == "ami" and now - RELAY_PLAYERS.get(peer, {"last": -999})["last"] < RELAY_PAIR_SECONDS:
            chosen, locked = peer[1], True
        else:
            free = {f.entry["id"] for f in FRIENDS.values()
                    if f.active and f.search in (WANTS_YOU, WANTS_OTHER) and now - f.search_time < 6}
            chosen = min(free, default=None, key=lambda who: hashlib.sha256("".join(sorted((who, OPTIONS["identifiant"]))).encode()).digest())
    changed = chosen != FRIENDS_RUN["opponent"]
    FRIENDS_RUN["opponent"] = chosen
    if changed or now >= FRIENDS_RUN["next_search"]:
        FRIENDS_RUN["next_search"] = now + 1
        for friend in list(FRIENDS.values()):
            state = (NOT_SEARCHING if len(here) != 1 else WANTS_YOU if friend.entry["id"] == chosen
                     else IN_MATCH if locked else WANTS_OTHER)
            if friend.active and (state or friend.said_search):
                tunnel_send(friend, b"W" + bytes((state,)))
                friend.said_search = state


def friends_loop(run):
    while FRIENDS_RUN["run"] == run:
        now = time.monotonic()
        with FRIENDS_LOCK:
            challenge_tick(now)
            choose_opponent(now)
            for friend in list(FRIENDS.values()):
                try:
                    friend_tick(friend, now)
                except Exception as e:
                    print("[AMIS] erreur avec", friend.name, ":", e, flush=True)
                state = (bool(friend.active and friend.place), friend.place)
                if state != friend.told:
                    # Notre jeu met sa liste à jour tout de suite.
                    if state[0] != friend.told[0]:
                        game_event("FRIEND_LOGGED_ON" if state[0] else "FRIEND_LOGGED_OFF")
                    elif state[0]:
                        game_event("FRIEND_PRESENCE_UPDATE", presence={"playerId": friend.ref, "newLocation": friend.place})
                    friend.told = state
        time.sleep(0.05)


def friends_link_loop(run):
    """Échange avec chaque ami en ligne : nom, niveau et bilans des matchs."""
    while FRIENDS_RUN["run"] == run:
        for friend in list(FRIENDS.values()):
            if FRIENDS_RUN["run"] != run or not friend.active:
                continue
            try:
                while not friend.inbox.empty():
                    friend.inbox.get_nowait()
                for _ in range(5):                      # plusieurs bilans en attente
                    reply, more = link_round(friend, None, lambda: FRIENDS_RUN["run"] == run)
                    me = next(iter((reply or {}).get("players") or []), None)
                    if isinstance(me, dict):
                        friend.level, friend.place = int(me.get("level", 0) or 0), read_place(me.get("place"))
                        if clean_name(me.get("name")) != friend.entry["name"]:
                            friend.entry["name"] = clean_name(me.get("name"))
                            save_friends()
                    if not more:
                        break
                forget_double(friend)
            except Exception as e:
                print("[AMIS] échange avec", friend.name, "à refaire :", e, flush=True)
        time.sleep(LINK_EVERY)


def forget_double(friend):
    """Si les deux ont tapé le code de l'autre, il y a deux liens : n'en garder qu'un."""
    with FRIENDS_LOCK:
        for other in list(FRIENDS.values()):
            if other is not friend and other.entry["id"] == friend.entry["id"] and friend.active and (
                    not other.active and time.monotonic() - other.heard > 60 or other.active and other.secret > friend.secret):
                FRIENDS.pop(other.entry["secret"], None)
                FRIENDS_DATA["friends"] = [e for e in FRIENDS_DATA["friends"] if e["secret"] != other.entry["secret"]]
                save_friends()


def describe_path(friend):
    """Par où passe la partie, pour la page d'options."""
    path = friend.paths.get(friend.active)
    if path is None:
        return ""
    kind = "IPv6" if ":" in friend.active[0] else "Internet" if is_public_address(friend.active[0]) else "home network"
    return "%s, %d ms" % (kind, max(1, round(path["rtt"] * 1000)))


def describe_network():
    parts = []
    if FRIENDS_RUN["strict"] is not None:
        parts.append("NAT " + ("strict" if FRIENDS_RUN["strict"] else "ok"))
    elif FRIENDS_RUN["gathered"]:
        parts.append("NAT ?")
    parts.append("UPnP " + ("yes" if FRIENDS_RUN["upnp"] else "no"))
    parts.append("IPv6 " + ("yes" if any(":" in a[0] for a in FRIENDS_RUN["candidates"]) else "no"))
    return ", ".join(parts)


def friends_payload():
    now, rows, names = time.monotonic(), [], set()
    with FRIENDS_LOCK:
        for friend in sorted(FRIENDS.values(), key=lambda f: (not f.active, f.name.lower())):
            who = friend.entry["id"]
            if who and who in names:
                continue
            names.add(who)
            state = ("online" if friend.active else "invited" if not who else "connecting" if now < friend.punch_until
                     else "blocked" if friend.blocked else "offline")
            rows.append({"ref": friend.ref, "name": friend.name,
                         "level": friend.level, "state": state, "path": describe_path(friend), "place": friend.place,
                         "searching": bool(friend.active and friend.search and now - friend.search_time < 6),
                         "playing": bool(friend.active and (friend.search == IN_MATCH or RELAY_PLAYERS.get(("ami", who), {}).get("peer")))})
        return {"code": FRIENDS_DATA["code"], "tag": player_tag(), "list": rows,
                "invites": [{"ref": invite_ref(e), "name": e["name"]} for e in FRIENDS_DATA["invites"]],
                "service": FRIENDS_RUN["stream_ok"] or now - FRIENDS_RUN["started"] < 15,
                "network": describe_network() if FRIENDS_RUN["gathered"] else ""}


def add_friend(text):
    code = read_friend_code(text)
    if code is None:
        return "friend_bad"
    with FRIENDS_LOCK:
        if code == FRIENDS_DATA["code"]:
            return "friend_self"
        if len(FRIENDS) >= FRIENDS_MAX:
            return "friend_full"
        if not any(e["code"] == code for e in FRIENDS_DATA["friends"]):
            typed = str(text).split("#")[0].strip() if "#" in str(text) else ""
            entry = {"id": "", "name": clean_name(typed) if typed else "", "secret": secrets.token_hex(16), "code": code}
            FRIENDS_DATA["friends"].append(entry)
            if FRIENDS_RUN["run"] and RELAY_SOCKET is not None:
                FRIENDS[entry["secret"]] = Friend(entry)
                restart_stream()
            save_friends()
    game_event("FRIEND_CHANGED")
    return "friend_added"


def remove_friend(ref):
    with FRIENDS_LOCK:
        chosen = next((f for f in FRIENDS.values() if f.ref == ref), None)
        if chosen is None:
            return "error"
        for friend in list(FRIENDS.values()):
            if friend is chosen or (chosen.entry["id"] and friend.entry["id"] == chosen.entry["id"]):
                for _ in range(3):
                    if friend.active:
                        tunnel_send(friend, b"N")
                FRIENDS_JOBS.put(("no", friend))    # s'il n'est pas là, il le saura en revenant
                forget_friend(friend)
    return "friend_removed"


def forget_friend(friend, why=None):
    with FRIENDS_LOCK:
        if FRIENDS.pop(friend.entry["secret"], None) is None:
            return
        close_extra(friend)
        friend.active = None
        RELAY_PLAYERS.pop(("ami", friend.entry["id"]), None)
        FRIENDS_DATA["friends"] = [e for e in FRIENDS_DATA["friends"] if e["secret"] != friend.entry["secret"]]
        save_friends()
        restart_stream()
    if why:
        print("[AMIS]", friend.name, why, flush=True)
    if CHALLENGE and CHALLENGE["friend"] == friend.entry["id"]:
        end_challenge("CHALLENGE_CANCELLED")
    game_event("FRIEND_CHANGED")


def change_friend_code():
    with FRIENDS_LOCK:
        FRIENDS_DATA["code"] = new_friend_code()
        save_friends()
        if RELAY_SOCKET is not None:
            restart_stream()
    return "friend_code"


def start_friends():
    """Avec le relais : retrouve les amis de friends.json."""
    global RELAY_SOCKET6
    with FRIENDS_LOCK:
        FRIENDS_RUN["run"] += 1
        run = FRIENDS_RUN["run"]
        if not FRIENDS_DATA["code"]:
            FRIENDS_DATA["code"] = new_friend_code()
            save_friends()
        FRIENDS.clear()
        for entry in FRIENDS_DATA["friends"]:
            FRIENDS[entry["secret"]] = Friend(entry)
    while not FRIENDS_JOBS.empty():
        FRIENDS_JOBS.get_nowait()
    FRIENDS_RUN["gathered"], FRIENDS_RUN["started"] = 0, time.monotonic()
    print("[AMIS] ton code d'ami :", FRIENDS_DATA["code"], "| amis :", len(FRIENDS), flush=True)
    restart_stream()
    for loop in (friends_send_loop, friends_loop, friends_link_loop):
        threading.Thread(target=loop, args=(run,), daemon=True).start()


def stop_friends():
    for friend in list(FRIENDS.values()):
        if friend.active:
            for _ in range(3):
                tunnel_send(friend, b"X")       # dire au revoir : il le voit tout de suite
            friend.active = None
        close_extra(friend)
    for link in list(GAME["links"]):
        try:
            link.sock.shutdown(socket.SHUT_RDWR)
        except OSError:
            pass
    FRIENDS_RUN["run"] += 1
    FRIENDS_RUN["stream_ok"], FRIENDS_RUN["open"] = False, frozenset()
    upnp_close()


FRIENDS_DATA.update(load_friends())


# ------------------------------------------------------------
# La liste d'amis du jeu
# ------------------------------------------------------------
# Le jeu a déjà tout : pseudo, liste, invitations à accepter, défis. Il garde une connexion
# WebSocket ouverte (/presence) pour savoir qui est en ligne et recevoir les défis.
PLACES = ("AWAY", "MENU", "IN_MATCH", "SCANNING")
CHALLENGE_SECONDS = 30              # choix de ce serveur : la durée d'origine n'est pas connue
CHALLENGE_ACCEPTED_SECONDS = 900    # ensuite : le choix des personnages, puis la partie
CHALLENGE = {}                      # vide, ou le défi en cours
CHALLENGE_SEEN = []
GAME = {"links": [], "place": None, "last": -999}


def read_place(value):
    return value if value in PLACES else None


def my_place():
    """Où est notre joueur dans le jeu. None quand le jeu est fermé."""
    if GAME["links"]:
        return GAME["place"] or "MENU"
    return "MENU" if time.monotonic() - GAME["last"] < 90 else None


def say_place():
    for friend in list(FRIENDS.values()):
        if friend.active:
            tunnel_send(friend, b"S" + (my_place() or "").encode())


class GameLink:
    """Une connexion WebSocket du jeu (RFC 6455)."""

    def __init__(self, handler):
        self.sock, self.input, self.outbox = handler.connection, handler.rfile, queue.Queue()
        self.writer = threading.Thread(target=self.write, daemon=True)
        self.writer.start()

    def write(self):
        """À part : un jeu en pause ne doit pas bloquer le reste du serveur."""
        while True:
            data = self.outbox.get()
            if data is None:
                return
            try:
                self.sock.sendall(data)
            except OSError:
                return

    def send(self, kind, data):
        size = len(data)
        head = bytes((0x80 | kind,)) + (bytes((size,)) if size < 126 else b"\x7e" + struct.pack(">H", size)
                                        if size < 65536 else b"\x7f" + struct.pack(">Q", size))
        self.outbox.put(head + data)

    def read(self, count):
        data = self.input.read(count)
        if data is None or len(data) < count:
            raise ConnectionError("connexion fermée")
        return data

    def messages(self):
        whole = b""
        while True:
            first, second = self.read(2)
            size = second & 127
            if size == 126:
                size = struct.unpack(">H", self.read(2))[0]
            elif size == 127:
                size = struct.unpack(">Q", self.read(8))[0]
            if size > 65536 or not second & 128:
                raise ConnectionError("message incorrect")
            mask, data = self.read(4), self.read(size)
            data = bytes(c ^ mask[i & 3] for i, c in enumerate(data))
            kind = first & 15
            if kind == 8:
                self.send(8, data[:2])
                return
            if kind == 9:
                self.send(10, data)
            elif kind in (0, 1, 2):
                whole += data
                if first & 128:
                    yield whole
                    whole = b""


def presence_link(handler):
    key = str(handler.headers.get("Sec-WebSocket-Key") or "")
    if not key or not handler.is_home_client() or handler.headers.get("Origin"):
        handler.send_json({"message": "game only"}, 403)
        return
    accept = base64.b64encode(hashlib.sha1((key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11").encode()).digest()).decode()
    handler.close_connection = True
    handler.connection.sendall(("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n"
                                "Sec-WebSocket-Accept: %s\r\n\r\n" % accept).encode())
    handler.connection.settimeout(60)       # le jeu donne des nouvelles toutes les 10 secondes
    link = GameLink(handler)
    GAME["links"].append(link)
    GAME["place"] = "MENU"
    print("[AMIS] le jeu est relié à la liste d'amis", flush=True)
    say_place()
    try:
        for text in link.messages():
            try:
                game_message(json.loads(text.decode("utf-8")))
            except Exception as e:
                print("[AMIS] message du jeu ignoré :", e, flush=True)
    except (OSError, ConnectionError, struct.error):
        pass
    finally:
        GAME["links"].remove(link)
        link.outbox.put(None)
        link.writer.join(1)
        if not GAME["links"]:
            GAME["last"] = -999
            print("[AMIS] le jeu n'est plus relié à la liste d'amis", flush=True)
            if CHALLENGE and not CHALLENGE["accepted"]:
                send_challenge("decline" if CHALLENGE["incoming"] else "cancel")
                CHALLENGE.clear()
            say_place()


def game_event(event, **more):
    text = json.dumps(dict(more, event=event), ensure_ascii=False).encode("utf-8")
    for link in list(GAME["links"]):
        link.send(1, text)


def enum_number(value, names):
    """Le jeu écrit ses choix en nombres ou en toutes lettres."""
    if isinstance(value, str) and not value.isdigit():
        return names.index(value.upper()) if value.upper() in names else -1
    return int(value if value is not None else -1)


def game_message(message):
    if not isinstance(message, dict):
        return
    if isinstance(message.get("challenge"), dict):
        challenge_from_game(message["challenge"])
        return
    place = enum_number(message.get("location"), PLACES)
    if 0 <= place < len(PLACES) and PLACES[place] != GAME["place"]:
        GAME["place"] = PLACES[place]
        if CHALLENGE and CHALLENGE["accepted"]:
            if place == 2:
                CHALLENGE["played"] = True
            elif place == 1 and CHALLENGE["played"]:
                CHALLENGE.clear()           # le match est fini
        say_place()


def challenge_event(event):
    me, other = OPTIONS["identifiant"], CHALLENGE["friend"]
    game_event(event, challenge={
        "challengerId": other if CHALLENGE["incoming"] else me, "challengeTargetId": me if CHALLENGE["incoming"] else other,
        "challengeId": CHALLENGE["id"], "createTime": CHALLENGE["made"],
        # le jeu annule un défi dont l'heure est passée, même accepté : une fois accepté, il faut le temps de choisir ses cartes
        "expiryTime": CHALLENGE["made"] + (CHALLENGE_ACCEPTED_SECONDS if CHALLENGE["accepted"] else CHALLENGE_SECONDS) * 1000})


def new_challenge(friend, challenge_id, incoming):
    CHALLENGE.clear()
    CHALLENGE.update(id=challenge_id, friend=friend.entry["id"], incoming=incoming, accepted=False, played=False,
                     made=int(time.time() * 1000), until=time.monotonic() + CHALLENGE_SECONDS)


def end_challenge(event):
    if CHALLENGE:
        challenge_event(event)
        CHALLENGE.clear()


def send_challenge(what, friend=None, challenge_id=None):
    """Prévient l'ami. Répété, parce qu'un paquet UDP peut se perdre ; il ne lit que le premier."""
    friend = friend or friend_by_id(CHALLENGE["friend"])
    data = b"C" + json.dumps({"do": what, "id": challenge_id or CHALLENGE["id"]}).encode()

    def repeat():
        for _ in range(8):
            if friend and friend.active:
                tunnel_send(friend, data)
            time.sleep(0.15)
    threading.Thread(target=repeat, daemon=True).start()


def challenge_from_game(detail):
    what = enum_number(detail.get("operation"), ("CREATE", "ACCEPT", "DECLINE", "CANCEL"))
    with FRIENDS_LOCK:
        if what == 0:
            friend = friend_by_id(str(detail.get("destination")))
            if friend is None or (CHALLENGE and time.monotonic() < CHALLENGE["until"] and not CHALLENGE["accepted"]):
                return
            new_challenge(friend, str(uuid.uuid4()), False)
            challenge_event("CHALLENGE_CREATED")
            print("[AMIS] défi envoyé à", friend.name, flush=True)
            send_challenge("create")
        elif CHALLENGE and detail.get("challengeId") == CHALLENGE["id"]:
            if what == 1 and CHALLENGE["incoming"] and not CHALLENGE["accepted"]:
                CHALLENGE["accepted"], CHALLENGE["until"] = True, time.monotonic() + CHALLENGE_ACCEPTED_SECONDS
                send_challenge("accept")
                challenge_event("CHALLENGE_STARTED")
                print("[AMIS] défi accepté", flush=True)
            elif what in (2, 3):
                send_challenge("decline" if what == 2 and not CHALLENGE["accepted"] else "cancel")
                CHALLENGE.clear()
                print("[AMIS] défi annulé", flush=True)


def challenge_from_friend(friend, content):
    what, challenge_id = content.get("do"), str(content.get("id"))[:64]
    with FRIENDS_LOCK:
        if (what, challenge_id) in CHALLENGE_SEEN:
            return
        CHALLENGE_SEEN.append((what, challenge_id))
        del CHALLENGE_SEEN[:-50]
        if what == "create":
            busy = CHALLENGE and time.monotonic() < CHALLENGE["until"]
            if busy or not GAME["links"] or my_place() == "IN_MATCH":
                send_challenge("decline", friend, challenge_id)
                return
            new_challenge(friend, challenge_id, True)
            challenge_event("CHALLENGE_RECEIVED")
            print("[AMIS]", friend.name, "te défie !", flush=True)
        elif CHALLENGE and challenge_id == CHALLENGE["id"] and CHALLENGE["friend"] == friend.entry["id"]:
            if what == "accept" and not CHALLENGE["incoming"] and not CHALLENGE["accepted"]:
                CHALLENGE["accepted"], CHALLENGE["until"] = True, time.monotonic() + CHALLENGE_ACCEPTED_SECONDS
                challenge_event("CHALLENGE_ACCEPTED")
                print("[AMIS]", friend.name, "accepte le défi", flush=True)
            elif what in ("decline", "cancel"):
                print("[AMIS]", friend.name, "refuse ou annule le défi", flush=True)
                end_challenge("CHALLENGE_DECLINED" if what == "decline" else "CHALLENGE_CANCELLED")


def challenge_tick(now):
    if CHALLENGE and now > CHALLENGE["until"]:
        if CHALLENGE["accepted"]:
            CHALLENGE.clear()
        else:
            end_challenge("CHALLENGE_CANCELLED" if CHALLENGE["incoming"] else "CHALLENGE_DECLINED")


def friends_for_game():
    me, rows, names = OPTIONS["identifiant"], [], set()
    with FRIENDS_LOCK:
        for friend in sorted(FRIENDS.values(), key=lambda f: not f.active):
            if friend.ref in names:
                continue
            names.add(friend.ref)
            online = bool(friend.active and friend.place)
            rows.append({"playerId": friend.ref, "playerName": friend.name, "unreadMessage": False,
                         "presence": {"playerId": friend.ref, "online": online, "Location": friend.place or "AWAY"}})
            friend.told = (online, friend.place)
        invites = [{"playerId": e["id"], "playerName": e["name"], "inviteId": invite_ref(e), "inviteeId": me,
                    "dateCreated": e["date"]} for e in FRIENDS_DATA["invites"]]
    return {"playerId": me, "friends": rows}, {"playerId": me, "invites": invites}


FRIEND_ERRORS = {
    "friend_bad": "This is not a complete friend code.", "friend_self": "This is your own code.",
    "friend_full": "Your friends list is full."}

def stop_relay():
    global RELAY_SOCKET, RELAY_SOCKET6
    HOST_LINK["run"] += 1       # arrête aussi la liaison vers un hôte
    if RELAY_SOCKET is not None:
        stop_friends()
        sock, sock6 = RELAY_SOCKET, RELAY_SOCKET6
        RELAY_SOCKET = RELAY_SOCKET6 = None
        # Attendre la fin de la réception, sinon le port reste occupé.
        RELAY_THREAD.join(3)
        sock.close()
        if sock6 is not None:
            sock6.close()
        RELAY_PLAYERS.clear()


def open_relay_socket(family):
    sock = socket.socket(family, socket.SOCK_DGRAM)
    try:
        if family == socket.AF_INET6:
            sock.setsockopt(socket.IPPROTO_IPV6, socket.IPV6_V6ONLY, 1)
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_RCVBUF, 1 << 20)
        sock.bind(("::" if family == socket.AF_INET6 else HOST, RELAY_PORT))
        sock.setblocking(False)
    except OSError:
        sock.close()
        raise
    return sock


def update_relay():
    """Démarre ou arrête le relais et les amis, ou la liaison vers l'hôte (chez l'invité)."""
    global RELAY_SOCKET, RELAY_SOCKET6, RELAY_THREAD
    HOST_LINK["run"] += 1
    HOST_LINK["last"], HOST_LINK["players"] = 0, []
    if OPTIONS["multijoueur"] and OPTIONS["relais"]:
        threading.Thread(target=link_loop, args=(HOST_LINK["run"], OPTIONS["relais"]), daemon=True).start()
    wanted = OPTIONS["amis"] or OPTIONS["multijoueur"] and not OPTIONS["relais"]
    if wanted and RELAY_SOCKET is None:
        try:
            sock = open_relay_socket(socket.AF_INET)
        except OSError as e:
            print("[MULTI] relais impossible sur le port %d :" % RELAY_PORT, e, flush=True)
            return
        try:
            RELAY_SOCKET6 = open_relay_socket(socket.AF_INET6)
        except OSError:
            RELAY_SOCKET6 = None        # pas d'IPv6 sur ce PC
        RELAY_SOCKET = sock
        RELAY_THREAD = threading.Thread(target=relay_loop, args=(sock, RELAY_SOCKET6), daemon=True)
        RELAY_THREAD.start()
        print("[MULTI] relais prêt sur le port UDP %d" % RELAY_PORT, flush=True)
        start_friends()
    elif not wanted and RELAY_SOCKET is not None:
        stop_relay()
        print("[MULTI] relais arrêté", flush=True)


VUFORIA_TEXTS = {
    "title": "Vuforia key",
    "intro": "Scanning real cards needs your own Vuforia key. The Basic licence is free.",
    "steps": "Create an account on <b>developer.vuforia.com</b>, open the <b>Plan &amp; Licenses</b> tab, generate a Basic licence, click on it and copy the long key.",
    "place": "Paste your key here",
    "save": "Save", "delete": "Remove the key",
    "yes": "A key is saved (%d characters).", "no": "No key saved.",
    "saved": "Key saved. Close the game completely, then start it again.",
    "deleted": "Key removed. The scanner is off.",
    "bad": "This is not a complete Vuforia key. Check that you copied all of it.",
    "error": "The server does not answer.",
    "note": "The key stays on your PC, in vuforia_key.txt. Do not share it.",
}


def vuforia_page():
    """Page volontairement simple : elle doit marcher dans un vieux navigateur Android."""
    t = VUFORIA_TEXTS
    key = load_vuforia_key()
    messages = json.dumps({k: t[k] for k in ("saved", "deleted", "bad", "error")}, ensure_ascii=False)
    return """<!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>%s</title><style>
body{font:16px/1.5 sans-serif;background:#14182b;color:#eef;margin:0;padding:24px}
main{max-width:560px;margin:0 auto}h1{font-size:24px;margin:0 0 12px}
textarea{width:100%%;box-sizing:border-box;height:150px;font:14px monospace;padding:10px;border-radius:8px;border:1px solid #56608c;background:#fff;color:#111}
button{font-size:16px;padding:12px 18px;margin:12px 10px 0 0;border:0;border-radius:8px;background:#2f7bff;color:#fff}
#d{background:#3a4166}.s{padding:10px 12px;border-radius:8px;background:#232a4a}#m{font-weight:bold;min-height:24px}
</style></head><body><main><h1>%s</h1><p>%s</p><p>%s</p><p class="s" id="st">%s</p>
<textarea id="k" placeholder="%s" autocomplete="off" autocapitalize="off" spellcheck="false"></textarea><br>
<button id="b">%s</button><button id="d">%s</button><p id="m"></p><p>%s</p></main><script>
var T=%s;function g(i){return document.getElementById(i)}
function send(v){var x=new XMLHttpRequest();x.open("POST","/vuforia/save");x.setRequestHeader("Content-Type","application/json");
x.onload=function(){var o={};try{o=JSON.parse(x.responseText)}catch(e){}
g("m").innerHTML=T[o.result]||T.error;if(o.state)g("st").innerHTML=o.state;if(x.status===200)g("k").value=""};
x.onerror=function(){g("m").innerHTML=T.error};x.send(JSON.stringify({key:v}))}
g("b").onclick=function(){send(g("k").value)};g("d").onclick=function(){send(null)};
</script></body></html>""" % (t["title"], t["title"], t["intro"], t["steps"],
                              t["yes"] % len(key) if key else t["no"], t["place"], t["save"], t["delete"],
                              t["note"], messages)


# ============================================================
# PAGE D'OPTIONS  (dans le jeu : Settings > MORE OPTIONS)
# ============================================================
# Triche, copies de la partie, nouvelle partie, tutoriel. Toute action qui remplace
# la partie en cours en garde d'abord une copie dans le dossier backups.
BACKUP_DIR = os.path.join(BASE_DIR, "backups")
AUTO_BACKUPS_KEPT = 14
RESTART_REQUESTED = False


def read_backup(path):
    """Résumé d'une copie, ou None si ce n'est pas une partie lisible."""
    try:
        with open(path, "r", encoding="utf-8-sig") as f:
            data = json.load(f)
        if not isinstance(data, dict) or not isinstance(data.get("missions"), list) or "coins" not in data:
            return None
        return {
            "date": time.strftime("%Y-%m-%d %H:%M", time.localtime(os.path.getmtime(path))),
            "missions": len(data["missions"]),
            "coins": int(data.get("coins", 0) or 0),
        }
    except Exception:
        return None


def list_backups():
    """Copies du dossier backups, puis anciens save*.json posés à côté du serveur."""
    found = []
    for folder, prefix in ((BACKUP_DIR, "backups/"), (BASE_DIR, "")):
        if not os.path.isdir(folder):
            continue
        for name in os.listdir(folder):
            path = os.path.join(folder, name)
            if not re.fullmatch(r"save.*\.json", name) or os.path.abspath(path) == os.path.abspath(SAVE_FILE):
                continue
            info = read_backup(path)
            if info:
                found.append(dict(info, name=prefix + name, path=path, time=os.path.getmtime(path)))
    return sorted(found, key=lambda item: item["time"], reverse=True)


def make_backup(reason):
    """Copie de save.json. Renvoie son nom, ou None s'il n'y a pas encore de partie."""
    if not os.path.exists(SAVE_FILE):
        return None
    os.makedirs(BACKUP_DIR, exist_ok=True)
    base = "save_%s_%s" % (time.strftime("%Y-%m-%d_%H-%M-%S"), reason)
    name, number = base + ".json", 2
    while os.path.exists(os.path.join(BACKUP_DIR, name)):
        name, number = "%s_%d.json" % (base, number), number + 1
    # copyfile et pas copy2 : la date du fichier est celle de la copie.
    shutil.copyfile(SAVE_FILE, os.path.join(BACKUP_DIR, name))
    print("[BACKUP]", name, flush=True)
    return name


def make_daily_backup():
    """Une copie automatique par jour de jeu, au démarrage. Garde les dernières."""
    try:
        names = sorted(os.listdir(BACKUP_DIR)) if os.path.isdir(BACKUP_DIR) else []
        auto = [n for n in names if re.fullmatch(r"save_[0-9_\-]+_auto(_\d+)?\.json", n)]
        if not any(n.startswith("save_" + time.strftime("%Y-%m-%d")) for n in auto):
            made = make_backup("auto")
            if made:
                auto.append(made)
        for name in auto[:-AUTO_BACKUPS_KEPT]:
            os.remove(os.path.join(BACKUP_DIR, name))
    except OSError as e:
        print("[BACKUP] copie automatique impossible :", e, flush=True)


def options_payload():
    return {
        "unlock_all": bool(OPTIONS["tout_debloquer"]),
        "key": load_vuforia_key() is not None,
        "multi": {"on": OPTIONS["multijoueur"], "host": OPTIONS["relais"],
                  "name": PLAYER_DATA.get("playerName"), "named": PLAYER_DATA.get("customNameSet"),
                  "ready": host_link_ok() if OPTIONS["relais"] else RELAY_SOCKET is not None, "players": len(relay_players()),
                  "online": online_players(),
                  "friends": friends_payload() if RELAY_SOCKET is not None else None},
        "current": {
            "missions": len(MISSIONS),
            "coins": int(PLAYER_DATA.get("coins", 0) or 0),
            "level": get_skylanders_level(),
        },
        "backups": [
            {k: item[k] for k in ("name", "date", "missions", "coins")} for item in list_backups()[:60]
        ],
    }


def run_option(action, value):
    """Exécute une action de la page. Renvoie (résultat, redémarrer le serveur ?)."""
    global SAVE_BLOCKED

    if action == "unlock_all" and isinstance(value, bool):
        OPTIONS["tout_debloquer"] = value
        save_options()
        return "unlock_on" if value else "unlock_off", False

    if action == "multi" and isinstance(value, dict):
        host = str(value.get("host", "") or "").strip()
        if host and not valid_relay_address(host):
            return "multi_bad", False
        OPTIONS["multijoueur"], OPTIONS["relais"] = bool(value.get("on")), host
        save_options()
        update_relay()
        if not OPTIONS["multijoueur"]:
            return "multi_off", False
        return "multi_on" if OPTIONS["relais"] or RELAY_SOCKET is not None else "error", False

    if action == "friend_add":
        if not OPTIONS["amis"]:
            OPTIONS["amis"] = True
            save_options()
            update_relay()
        return add_friend(value), False

    if action == "friend_remove":
        return remove_friend(value), False

    if action in ("invite_yes", "invite_no"):
        return answer_invite(value, action == "invite_yes"), False

    if action == "name":
        return "name_saved" if set_player_name(value) else "name_bad", False

    if action == "friend_code":
        return change_friend_code(), False

    if action == "backup":
        save_progress()
        return "backup_done" if make_backup("manual") else "error", False

    if action == "restore":
        chosen = next((item for item in list_backups() if item["name"] == value), None)
        if chosen is None:
            return "error", False
        save_progress()
        make_backup("before-restore")
        shutil.copyfile(chosen["path"], SAVE_FILE + ".tmp")
        os.replace(SAVE_FILE + ".tmp", SAVE_FILE)
        SAVE_BLOCKED = True
        return "restored", True

    if action == "import":
        # Partie venant d'un autre appareil (bouton "Copy my save" de sa page).
        try:
            data = json.loads(value) if isinstance(value, str) else None
        except ValueError:
            data = None
        if not isinstance(data, dict) or not isinstance(data.get("missions"), list) or "coins" not in data:
            return "import_bad", False
        save_progress()
        make_backup("before-import")
        with open(SAVE_FILE + ".tmp", "w", encoding="utf-8") as f:
            json.dump(data, f, indent=2, ensure_ascii=False)
        os.replace(SAVE_FILE + ".tmp", SAVE_FILE)
        SAVE_BLOCKED = True
        return "imported", True

    if action == "new_game":
        save_progress()
        if not make_backup("before-new-game"):
            return "error", False
        os.remove(SAVE_FILE)
        SAVE_BLOCKED = True
        return "new_game", True

    if action == "tutorial":
        save_progress()
        make_backup("before-tutorial")
        TUTORIALS.clear()
        save_progress()
        return "tutorial", False

    return "error", False


OPTIONS_HTML = """<!DOCTYPE html><html lang="en"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1"><title>More options</title><style>
body{font:16px/1.5 sans-serif;background:#14182b;color:#eef;margin:0;padding:24px}
main{max-width:680px;margin:0 auto}h1{font-size:24px;margin:0 0 4px}h2{font-size:18px;margin:0 0 6px}
section{background:#1d2340;border-radius:10px;padding:16px;margin:16px 0}p{margin:0 0 10px}
.q{color:#a9b2d8;font-size:14px}button{font-size:15px;padding:10px 16px;margin:4px 8px 4px 0;border:0;border-radius:8px;background:#2f7bff;color:#fff}
.g{background:#3a4166}.w{background:#c9472f}.on{background:#2f9e5b}button:disabled{opacity:.5}
#m{position:sticky;top:0;background:#2a315a;border-radius:8px;padding:10px 12px;font-weight:bold;display:none}
input{width:100%;box-sizing:border-box;font-size:16px;padding:10px;border-radius:8px;border:1px solid #56608c}
.r{border-top:1px solid #333c68;padding:10px 0;overflow:hidden}.r button{float:right;margin:0 0 0 10px}
.bt{display:inline-block;font-size:15px;padding:10px 16px;margin:4px 8px 4px 0;border-radius:8px;background:#2f7bff;color:#fff;text-decoration:none}label.g{background:#3a4166}#if{position:absolute;left:-9999px}#ip{width:100%;box-sizing:border-box;font:13px monospace;padding:8px;border-radius:8px;border:1px solid #3a4166;background:#0f1322;color:#eef}h3{font-size:15px;margin:14px 0 4px}.c{font:bold 24px monospace;letter-spacing:1px;margin-right:10px;-webkit-user-select:all;user-select:all}.i{width:230px;margin-right:8px;font-family:monospace}
.dot{display:inline-block;width:10px;height:10px;border-radius:5px;background:#667;margin-right:8px}.dot.y{background:#35c46f}.dot.w{background:#e0a83a}
.r b{display:block;font-weight:normal}.r .q{word-break:break-all}#l{margin-top:12px}a{color:#8db6ff}
</style></head><body><main><h1>More options</h1><p class="q" id="cur"></p><p id="m"></p>
<section><h2>Cheat: unlock all</h2><p class="q">Every realm and mission, every card, and every character, even the enemies and bosses you normally cannot play. Your own game is not changed: turn it OFF and you find it as it was.</p><button id="u"></button></section>
<section><h2>Friends</h2><h3>Your name</h3><p><input id="na" class="i" maxlength="16" autocomplete="off" spellcheck="false"><button id="ns">Save</button></p>
<div id="fr"><h3>Your friend code</h3><p><b class="c" id="fc"></b> <button id="fy" class="g">Copy</button><button id="fn" class="g">New code</button></p>
<p class="q">Give it to a friend. In the game, your friend opens the friends list (green button), presses ADD and types it. You accept, and you can challenge each other. It works from anywhere: the two PCs connect directly, so friends can see each other's Internet address.</p>
<h3>Add a friend</h3><p><input id="fi" class="i" placeholder="Friend's code" maxlength="40" autocomplete="off" autocapitalize="characters" spellcheck="false"><button id="fa">Add</button></p>
<div id="fl"></div><p class="q" id="fw"></p></div></section>
<section><h2>VS button</h2><p class="q">OFF: VS plays against the computer. ON: VS waits for a friend who also pressed VS.</p><button id="v"></button>
<p><a href="#" id="ha">Advanced: host address</a></p><div id="hb" style="display:none"><p class="q">For VS on a home network or a VPN without Internet access. Leave empty if you use the friends list.</p>
<p><input id="h" placeholder="Example: 192.168.1.20" autocomplete="off" autocapitalize="off" spellcheck="false"></p><button id="s" class="g">Save the address</button></div><p class="q" id="ms"></p></section>
<section><h2>Backups</h2><p class="q">A copy is made automatically every day you play, and before every action on this page that changes your game.</p><button id="b">Back up now</button><div id="l"></div>
<h3>Move your game to another device</h3><p class="q">Copy your save to a file here, then choose this file on the same page of the other device.</p><a class="bt" href="/options/save" download>Copy my save</a><label class="bt g" for="if">Use a save file</label><input type="file" id="if"><p class="q">If no file list opens, open the save on the other device as text, copy all of it, and paste it here:</p><textarea id="ip" rows="2" spellcheck="false" autocomplete="off" autocapitalize="off"></textarea><div id="iz" style="display:none"><p id="iq"></p><button id="iy">Use this save</button><button id="ix" class="g">Cancel</button></div></section>
<section><h2>Game</h2><button id="t" class="g">Replay the tutorials</button><button id="n" class="w">New game</button><p class="q">New game starts from zero. Your current game is backed up first.</p></section>
<section><h2>Card scanner</h2><p id="k"></p><a href="/vuforia">Vuforia key</a></section>
</main><script>
var T={unlock_on:"Unlock all is ON.",unlock_off:"Unlock all is OFF.",multi_on:"VS waits for a friend.",multi_off:"VS plays against the computer.",multi_bad:"This is not an address. Example: 192.168.1.20",name_saved:"Name saved.",name_bad:"Enter a name.",invite_yes:"Friend added.",invite_no:"Invitation declined.",friend_added:"Invitation sent. Your friend has to accept it.",friend_bad:"This is not a complete friend code. It has 8 letters and numbers.",friend_self:"This is your own code. Enter your friend's code.",friend_full:"Your friends list is full.",friend_removed:"Friend removed.",friend_code:"You have a new code. The old one no longer works. Your friends stay.",backup_done:"Backup done.",restored:"Backup restored.",imported:"Your save is ready. The previous one is in the backups.",import_bad:"This is not a Battlecast save file.",new_game:"New game ready.",tutorial:"Tutorials reset.",error:"That did not work. Nothing was lost."};
var AGAIN=" Close the game completely, then start it again.",armed=null,busy=false;
function g(i){return document.getElementById(i)}
function say(t){g("m").style.display="block";g("m").textContent=t}
function ask(m,u,v,f){var x=new XMLHttpRequest();x.open(m,u);x.timeout=8000;x.setRequestHeader("Content-Type","application/json");
x.onload=function(){var o=null;try{o=JSON.parse(x.responseText)}catch(e){}f(o)};x.onerror=x.ontimeout=function(){f(null)};x.send(v?JSON.stringify(v):null)}
function twice(b,f){if(armed&&armed.b===b){clearTimeout(armed.t);b.textContent=armed.s;armed=null;f();return}
if(armed){clearTimeout(armed.t);armed.b.textContent=armed.s}
armed={b:b,s:b.textContent,t:setTimeout(function(){b.textContent=armed.s;armed=null},4000)};b.textContent="Press again to confirm"}
function run(a,v){if(busy)return;busy=true;say("Please wait...");ask("POST","/options/run",{action:a,value:v},function(o){
if(!o){busy=false;say(T.error);return}var t=(T[o.result]||T.error)+(/error|backup_done|bad|friend_|name_|invite_/.test(o.result)?"":AGAIN);
if(o.restart){setTimeout(function(){back(t,0)},1500)}else{busy=false;say(t);if(/friend_added/.test(o.result))g("fi").value="";load()}})}
function back(t,n){ask("GET","/options/data",null,function(o){if(o){busy=false;say(t);show(o)}else if(n<30){setTimeout(function(){back(t,n+1)},1000)}else{busy=false;say("The server did not come back. Look at its window.")}})}
function show(o){g("cur").textContent="Current game: "+o.current.missions+" missions, "+o.current.coins+" coins, Skylanders Level "+o.current.level;
var u=g("u");u.textContent=o.unlock_all?"ON":"OFF";u.className=o.unlock_all?"on":"g";u.onclick=function(){run("unlock_all",!o.unlock_all)};
var v=g("v");v.textContent=o.multi.on?"ON":"OFF";v.className=o.multi.on?"on":"g";if(document.activeElement!==g("h"))g("h").value=o.multi.host;
v.onclick=function(){run("multi",{on:!o.multi.on,host:g("h").value})};g("s").onclick=function(){run("multi",{on:o.multi.on,host:g("h").value})};
var on=[];for(var j=0;j<o.multi.online.length;j++)on.push(o.multi.online[j].name+" (level "+o.multi.online[j].level+")");
g("ms").textContent=!o.multi.on?"":(o.multi.host?(o.multi.ready?"Connected to the host "+o.multi.host+".":"The host "+o.multi.host+" does not answer yet."):o.multi.ready?"":"Multiplayer could not start. Look at the server window.")+(on.length?" Online here: "+on.join(", ")+".":"");
if(o.multi.host)g("hb").style.display="block";if(document.activeElement!==g("na")&&!g("na").dirty)g("na").value=o.multi.named?o.multi.name:"";friends(o.multi.friends);
g("k").textContent=o.key?"A key is saved.":"No key saved.";
var l=g("l");l.innerHTML="";if(!o.backups.length)l.textContent="No backup yet.";
for(var i=0;i<o.backups.length;i++)(function(x){var d=document.createElement("div");d.className="r";var b=document.createElement("button");b.textContent="Restore";b.className="g";
b.onclick=function(){twice(b,function(){run("restore",x.name)})};var n=document.createElement("b");n.textContent=x.date+": "+x.missions+" missions, "+x.coins+" coins";
var q=document.createElement("span");q.className="q";q.textContent=x.name;d.appendChild(b);d.appendChild(n);d.appendChild(q);l.appendChild(d)})(o.backups[i])}
var ST={online:"online",offline:"offline",connecting:"connecting...",blocked:"online, but your two connections block each other",invited:"invitation sent"};
function friends(f){g("fr").style.display=f?"block":"none";if(!f)return;g("fc").textContent=f.tag;
g("fw").textContent=(f.service?"":"The meeting service (ntfy.sh) does not answer yet. Check the Internet connection of this PC. ")+(f.network?"Connection: "+f.network+".":"");
var l=g("fl");if(armed&&l.contains(armed.b))return;l.innerHTML="";if(!f.list.length&&!f.invites.length)l.innerHTML='<p class="q">No friend yet.</p>';
for(var j=0;j<f.invites.length;j++)(function(x){var d=document.createElement("div");d.className="r";var y=document.createElement("button"),z=document.createElement("button");y.textContent="Accept";z.textContent="Decline";z.className="g";
y.onclick=function(){run("invite_yes",x.ref)};z.onclick=function(){run("invite_no",x.ref)};var n=document.createElement("b");n.textContent=x.name;var q=document.createElement("span");q.className="q";q.textContent="wants to be your friend";
d.appendChild(z);d.appendChild(y);d.appendChild(n);d.appendChild(q);l.appendChild(d)})(f.invites[j]);
for(var i=0;i<f.list.length;i++)(function(x){var d=document.createElement("div");d.className="r";var b=document.createElement("button");b.textContent="Remove";b.className="g";
b.onclick=function(){twice(b,function(){run("friend_remove",x.ref)})};var n=document.createElement("b");var p=document.createElement("span");p.className="dot"+(x.state==="online"?" y":x.state==="offline"?"":" w");
n.appendChild(p);n.appendChild(document.createTextNode(x.name+(x.level?" (level "+x.level+")":"")));var q=document.createElement("span");q.className="q";
q.textContent=x.playing?"in a match":x.searching?"is waiting for you in VS!":(x.state==="online"&&!x.place?"PC on, game closed":ST[x.state])+(x.path?" ("+x.path+")":"");d.appendChild(b);d.appendChild(n);d.appendChild(q);l.appendChild(d)})(f.list[i])}
g("ha").onclick=function(){var s=g("hb").style;s.display=s.display==="none"?"block":"none";return false};
g("fa").onclick=function(){run("friend_add",g("fi").value)};g("fi").onkeydown=function(e){if(e.keyCode===13)g("fa").onclick()};
g("na").oninput=function(){this.dirty=true};g("ns").onclick=function(){g("na").dirty=false;run("name",g("na").value)};g("na").onkeydown=function(e){if(e.keyCode===13)g("ns").onclick()};
g("fn").onclick=function(){var b=this;twice(b,function(){run("friend_code")})};
g("fy").onclick=function(){var t=document.createElement("textarea");t.value=g("fc").textContent;document.body.appendChild(t);t.select();var k=false;try{k=document.execCommand("copy")}catch(e){}document.body.removeChild(t);say(k?"Code copied.":"Copy it by hand: "+g("fc").textContent)};
function load(){ask("GET","/options/data",null,function(o){if(o)show(o);else say("The server does not answer.")})}
g("b").onclick=function(){run("backup")};
var held=null;function hold(t){held=null;g("iz").style.display="none";var d=null;try{d=JSON.parse(t)}catch(e){}
if(!d||!d.missions||d.missions.length===undefined||d.coins===undefined){say(T.import_bad);return}
held=t;g("iq").textContent="This save: "+d.missions.length+" missions, "+d.coins+" coins. It takes the place of your current game, which is backed up first.";g("iz").style.display="block";g("m").style.display="none";g("iz").scrollIntoView()}
function drop(){held=null;g("iz").style.display="none";g("ip").value="";g("if").value=""}
g("if").onchange=function(){var f=this.files[0];if(!f)return;if(f.size>20000000){say(T.import_bad);return}var r=new FileReader();r.onload=function(){hold(r.result)};r.onerror=function(){say(T.error)};r.readAsText(f)};
g("ip").oninput=function(){var t=this.value;if(t.length>20)hold(t)};g("ix").onclick=drop;g("iy").onclick=function(){var t=held;if(!t)return;drop();run("import",t)};
g("t").onclick=function(){var b=this;twice(b,function(){run("tutorial")})};g("n").onclick=function(){var b=this;twice(b,function(){run("new_game")})};load();
setInterval(function(){if(!busy&&!armed)load()},3000);
</script></body></html>"""


LOCALIZATION_FILE = os.path.join(BASE_DIR, "localization.json")


def load_localization():
    try:
        with open(LOCALIZATION_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)

        if not isinstance(data, dict):
            raise ValueError("localization.json doit contenir un objet JSON {cle: texte}")

        return {str(key): str(value) for key, value in data.items()}

    except FileNotFoundError:
        print("[LOCALIZATION] fichier introuvable :", LOCALIZATION_FILE)
        return {}

    except Exception as e:
        print("[LOCALIZATION] erreur de lecture :", e)
        return {}


# ============================================================
# ÉDITEUR DE TRADUCTION  (http://localhost:8000/editor)
# ============================================================
# Page web locale pour compléter localization.json sans ouvrir le JSON.
# Accessible uniquement depuis le PC lui-même (127.0.0.1), pas depuis le réseau.
# Les modifications sont écrites tout de suite dans localization.json
# (avec une copie de secours localization.json.bak à la première modif).

_EDITOR_TECH_RE = re.compile(
    r'^(M\d|W\d|x\d|r\d|k\d|q\d|s\d|b\d|f\d|Z\d|AR_[A-Z]|island_(fog|smoke|rock|falls|fountain|dirt|s_|sm|l$|fou)'
    r'|cc_|vs_|wheel_B|reward_pan|reward_plate[ad]|mission_(head|starh|select_window_de)|UI_VFX|VFX_'
    r'|tutorial_(arrow|box|checkmark)_debug|tutorial_music)'
)


def editor_category(key):
    if _EDITOR_TECH_RE.match(key):
        return "technique"
    if key.endswith("_param_tooltip"):
        return "infobulles"
    if (key.startswith("a1_c") or re.search(r'mission\d.*_name$', key)) and "behavior" not in key:
        return "missions"
    if "buff" in key or "behavior" in key:
        return "effets"
    if key.startswith(("tutorial_", "adv_tutorial")):
        return "tutoriels"
    if key.startswith(("basicattack", "ability_", "specialability", "abilitygreeble",
                       "abilitytroll", "abilitychompy", "abilitycount")):
        return "capacites"
    if key.endswith(("_name", "_desc")):
        return "cartes"
    return "interface"


def load_localization_ordered():
    try:
        with open(LOCALIZATION_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)
        return data if isinstance(data, dict) else {}
    except Exception as e:
        print("[EDITOR] lecture impossible :", e)
        return {}


def save_localization_entries(changes):
    """changes = {cle: texte}. Écriture atomique + sauvegarde .bak une fois."""
    data = load_localization_ordered()
    backup = LOCALIZATION_FILE + ".bak"
    if not os.path.exists(backup) and os.path.exists(LOCALIZATION_FILE):
        try:
            with open(LOCALIZATION_FILE, "r", encoding="utf-8") as src, \
                 open(backup, "w", encoding="utf-8") as dst:
                dst.write(src.read())
        except Exception as e:
            print("[EDITOR] copie de secours impossible :", e)

    for key, value in changes.items():
        key = str(key)
        value = str(value)
        # Texte vide = on remet la clé (texte "non traduit").
        data[key] = value if value.strip() else key

    tmp = LOCALIZATION_FILE + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(data, f, ensure_ascii=False, indent=2)
        f.flush()
        os.fsync(f.fileno())
    os.replace(tmp, LOCALIZATION_FILE)
    return data


EDITOR_HTML = r"""<!DOCTYPE html>
<html lang="fr"><head><meta charset="utf-8">
<title>Battlecast – Éditeur de traduction</title>
<style>
:root{--bg:#14161c;--panel:#1d2029;--line:#2c303c;--txt:#e7e9ee;--mute:#8b90a0;--acc:#f2b632;--ok:#4cc38a;--warn:#e5674e}
*{box-sizing:border-box}body{margin:0;font:14px/1.45 system-ui,Segoe UI,sans-serif;background:var(--bg);color:var(--txt)}
header{position:sticky;top:0;z-index:5;background:var(--panel);border-bottom:1px solid var(--line);padding:12px 16px}
h1{margin:0 0 8px;font-size:17px}h1 span{color:var(--acc)}
.bar{display:flex;flex-wrap:wrap;gap:8px;align-items:center}
input[type=search]{flex:1;min-width:220px;padding:8px 10px;border-radius:6px;border:1px solid var(--line);background:#0f1116;color:var(--txt)}
select,button{padding:7px 10px;border-radius:6px;border:1px solid var(--line);background:#0f1116;color:var(--txt);cursor:pointer}
button.primary{background:var(--acc);color:#111;border-color:var(--acc);font-weight:600}
label{color:var(--mute);display:flex;gap:5px;align-items:center}
.stats{margin-top:8px;color:var(--mute);font-size:13px}
.progress{height:6px;background:#0f1116;border-radius:3px;margin-top:6px;overflow:hidden}.progress div{height:100%;background:var(--ok)}
main{padding:12px 16px}
.row{display:grid;grid-template-columns:minmax(200px,32%) 1fr;gap:10px;padding:8px 0;border-bottom:1px solid var(--line)}
.key{font-family:Consolas,monospace;font-size:12.5px;word-break:break-all}
.key small{display:block;color:var(--mute);font-family:system-ui;margin-top:2px}
textarea{width:100%;min-height:34px;resize:vertical;padding:6px 8px;border-radius:6px;border:1px solid var(--line);background:#0f1116;color:var(--txt);font:inherit}
textarea.missing{border-color:#5a3a33}textarea.dirty{border-color:var(--acc)}textarea.saved{border-color:var(--ok)}
.more{text-align:center;padding:14px}.toast{position:fixed;right:16px;bottom:16px;background:var(--ok);color:#111;padding:8px 14px;border-radius:6px;display:none;font-weight:600}
.hint{color:var(--mute);font-size:12.5px;margin-top:6px}
.sug{display:flex;gap:8px;align-items:flex-start;margin-top:5px;font-size:13px}
.sug .t{flex:1;white-space:pre-wrap;color:var(--txt)}.sug button{padding:3px 9px;font-size:12px;white-space:nowrap}
.tag{font-size:11px;padding:2px 7px;border-radius:10px;white-space:nowrap;color:#111;background:var(--mute)}
.sug a{color:var(--acc)}.sug .t small{display:block;color:var(--mute)}.tag.dialogue14,.tag.carte2,.tag.nom2s,.tag.ennemi2,.tag.effet2,.tag.relu{background:var(--ok)}.tag.carte1,.tag.nom1s,.tag.ennemi1{background:#a9b8e8}.tag.video{background:#e88fb4}.tag.perime,.tag.corr,.tag.effet1{background:var(--warn)}.key a{color:var(--acc)}.tag.ecran14{background:#7cc4e8}.tag.deduit14{background:#a9b8e8}.tag.nom2016{background:var(--acc)}.tag.desc2016{background:var(--warn)}
#bulk{display:none}
#tips{border-color:var(--acc);color:var(--acc);font-weight:600}#tips.on{background:var(--acc);color:#111}
.tip{font:600 15px system-ui;color:var(--txt);word-break:normal}.tip+small{font-size:13px}.key small{word-break:normal;overflow-wrap:anywhere}
.tag.capture,.tag.modele,.tag.wikitip,.tag.mission{background:var(--ok)}.tag.mission_dev{background:var(--warn)}
</style></head><body>
<header>
 <h1>Skylanders Battlecast — <span>éditeur de traduction</span></h1>
 <div class="bar">
  <input id="q" type="search" placeholder="Rechercher une clé ou un texte (ex : a1_cf_m3, chompy, Buzz)…">
  <button id="tips">Infobulles de combat</button>
  <select id="cat">
   <option value="">Toutes catégories</option>
   <option value="infobulles">Infobulles de combat</option>
   <option value="interface">Interface</option><option value="missions">Missions</option>
   <option value="tutoriels">Tutoriels (Buzz)</option><option value="capacites">Attaques / capacités</option>
   <option value="cartes">Cartes / personnages</option><option value="effets">Effets / buffs</option>
   <option value="technique">Technique (jamais affiché)</option>
  </select>
  <select id="src">
   <option value="">Toutes les sources</option>
   <option value="any">Avec un texte d'origine trouvé</option>
   <option value="dialogue14">Dialogues de la 1.4 (exacts)</option>
   <option value="carte2">Cartes : 2 sites + jeu (sûres)</option>
   <option value="carte1">Cartes : 1 seul site + jeu</option>
   <option value="nom2s">Noms d'ennemis : 2 sources (sûrs)</option>
   <option value="nom1s">Noms d'ennemis : 1 source + jeu</option>
   <option value="corr">⚠ Corrections à faire</option>
   <option value="ennemi2">Cartes ennemies : noms, wiki + image du jeu (très fiables)</option>
   <option value="relu">Cartes ennemies : textes confirmés (wiki + code du jeu)</option>
   <option value="ennemi1">Cartes ennemies : à lire sur l'image de la carte</option>
   <option value="effet2">Noms d'effets : 2016 + carte actuelle (très fiables)</option>
   <option value="effet1">Noms d'effets : DÉDUITS de la carte (non retrouvés)</option>
   <option value="video">Noms de missions (titres de vidéos)</option>
   <option value="capture">Lus sur une capture du jeu (sûrs)</option>
   <option value="modele">Même modèle qu'une capture + wiki</option>
   <option value="wikitip">Infobulles et îles : wiki (texte affiché en jeu)</option>
   <option value="mission">Missions : textes confirmés</option>
   <option value="mission_dev">Missions : noms à vérifier en vidéo</option>
   <option value="ecran14">Écrans de la 1.4 (fiables)</option>
   <option value="deduit14">Écrans 1.4, clé déduite</option>
   <option value="nom2016">Noms de 2016 (à vérifier)</option>
   <option value="desc2016">Descriptions de 2016 (référence)</option>
   <option value="none">Aucune source : à chercher</option>
  </select>
  <label><input id="miss" type="checkbox" checked> seulement les manquants</label>
  <label><input id="used" type="checkbox" checked> seulement ceux repérés dans le jeu</label>
  <label><input id="tech" type="checkbox"> afficher la catégorie technique</label>
  <button id="bulk"></button>
  <button class="primary" id="saveall">Tout enregistrer</button>
 </div>
 <div class="stats" id="stats"></div><div class="progress"><div id="pbar"></div></div>
 <div class="hint" id="hint">Écris le texte puis quitte la case (ou Ctrl+Entrée) : c'est enregistré dans localization.json. Vide une case pour la remettre « non traduite ». Relance le jeu pour voir les changements.</div>
</header>
<main><div id="list"></div><div class="more"><button id="morebtn">Afficher plus</button></div></main>
<div class="toast" id="toast">Enregistré</div>
<script>
let DATA=[],shown=0,PAGE=150;
const $=id=>document.getElementById(id);
const isMissing=e=>!e.value||e.value===e.key;
function toast(t){const x=$('toast');x.textContent=t;x.style.display='block';clearTimeout(x._t);x._t=setTimeout(()=>x.style.display='none',1400)}
async function load(){const r=await fetch('/editor/data');DATA=await r.json();render(true)}
function filtered(){
 const q=$('q').value.trim().toLowerCase(),c=$('cat').value,m=$('miss').checked,t=$('tech').checked,u=$('used').checked,s=$('src').value;
 return DATA.filter(e=>{
  if(!t&&e.cat==='technique'&&c!=='technique'&&!e.sug.length)return false;
  if(u&&!e.used&&!q)return false;
  if(s==='any'&&!e.sug.length)return false;
  if(s==='none'&&e.sug.length)return false;
  if(s&&s!=='any'&&s!=='none'&&!e.sug.some(x=>x.s===s))return false;
  if(c&&e.cat!==c)return false;
  if(m&&!isMissing(e)&&!hasCorr(e))return false;
  if(q&&!(e.key.toLowerCase().includes(q)||(e.value||'').toLowerCase().includes(q)||e.sug.some(x=>x.t.toLowerCase().includes(q))))return false;
  return true}).sort((a,b)=>c==='infobulles'?(a.mission?a.mission.ordre:9999)-(b.mission?b.mission.ordre:9999):0)}
const HINT0=$('hint').textContent,HINT1="Le texte est affiché en bas de l'écran pendant le combat, au-dessus des cristaux : mets la vidéo en pause au début du match. Entrée = enregistrer et passer à la mission suivante. Recopie exactement ce qui est écrit, sans deviner.";
function stats(){
 const T=DATA.filter(e=>e.cat==='infobulles'),td=T.filter(e=>!isMissing(e)).length,on=$('cat').value==='infobulles';
 $('tips').textContent=`Infobulles de combat (${td} / ${T.length})`;$('tips').classList.toggle('on',on);$('hint').textContent=on?HINT1:HINT0;
 const useful=DATA.filter(e=>e.used),done=useful.filter(e=>!isMissing(e)).length;
 const pct=useful.length?Math.round(done*100/useful.length):0;
 $('stats').textContent=`${done} / ${useful.length} textes repérés dans le jeu sont remplis (${pct} %) — ${filtered().length} dans la vue actuelle`;
 $('pbar').style.width=pct+'%';
 const b=$('bulk'),l=bulkList();b.style.display=l.length?'inline-block':'none';b.textContent=`Accepter ces ${l.length} textes`}
const hasCorr=e=>e.sug.some(x=>x.s==='corr');
const SRC={capture:'Lu sur une capture du jeu · sûr',modele:'Même modèle qu\'une capture + wiki',wikitip:'Wiki · texte affiché en jeu',mission:'Recopié du jeu · confirmé',mission_dev:'À vérifier en vidéo',relu:'Wiki + code du jeu · fiable',effet2:'2016 + carte actuelle · très fiable',effet1:'DÉDUIT · pas retrouvé',corr:'Correction',ennemi2:'Wiki + image du jeu · très fiable',ennemi1:'Wiki + effet du jeu · à relire',nom2s:'2 sources · sûr',nom1s:'1 source + jeu',carte2:'2 sites + jeu · sûr',carte1:'1 site + jeu',video:'Titre de vidéo',perime:'Texte périmé · ne pas copier',dialogue14:'Dialogue 1.4 · exact',ecran14:'Écran 1.4 · fiable',deduit14:'Écran 1.4 · clé déduite',nom2016:'Janvier 2016 · à vérifier',desc2016:'Janvier 2016 · référence seulement'};
// Acceptation groupée : seulement les sources 1.4 exactes/fiables, sans ambiguïté.
function bulkList(){const s=$('src').value;if(!['dialogue14','ecran14','carte2','nom2s','ennemi2','relu','effet2','effet1','wikitip','capture','modele'].includes(s))return[];
 return filtered().filter(e=>isMissing(e)&&e.sug.length===1&&e.sug[0].s===s)}
function sugHtml(e,i){return e.sug.map((x,n)=>`<div class="sug"><span class="tag ${x.s}">${SRC[x.s]||x.s}</span><span class="t">${esc(x.t)}${x.d?`<small>Source : ${esc(x.d)}</small>`:''}${/^https:\/\/(skylanders\.fandom\.com|skylanderswiki\.com)\//.test(x.u||'')?`<small><a href="${esc(x.u)}" target="_blank" rel="noopener">ouvrir la page source</a></small>`:''}</span>${x.s==='desc2016'||x.s==='perime'?'':`<button data-use="${i}" data-n="${n}">Utiliser</button>`}</div>`).join('')}
const CATNAME={infobulles:'Infobulle de combat',interface:'Interface',missions:'Missions',tutoriels:'Tutoriel (Buzz)',capacites:'Attaque / capacité',cartes:'Carte / personnage',effets:'Effet / buff',technique:'Technique'};
function tipHtml(e,i,v){const m=e.mission,yt='https://www.youtube.com/results?search_query='+encodeURIComponent('Skylanders Battlecast '+m.monde+' Realm Mission '+m.num);
 return `<div class="row"><div class="key"><div class="tip">${esc(m.monde)} ${m.num}${m.nom?' · '+esc(m.nom):''}</div><small>${e.video?`<a href="${esc(e.video)}" target="_blank" rel="noopener">▶ vidéo de la mission</a>`:`pas de vidéo connue · <a href="${esc(yt)}" target="_blank" rel="noopener">chercher sur YouTube</a>`}</small>${m.regle?`<small>Règle avant le combat : ${esc(m.regle)}</small>`:''}<small>${esc(e.key)}</small></div>
 <div><textarea data-i="${i}" class="${isMissing(e)?'missing':''}" placeholder="(texte affiché pendant le combat)">${esc(v)}</textarea>${isMissing(e)?sugHtml(e,i):''}</div></div>`}
function rowHtml(e,i){
 const v=isMissing(e)?'':e.value;
 if($('cat').value==='infobulles'&&e.mission)return tipHtml(e,i,v);
 return `<div class="row"><div class="key">${esc(e.key)}<small>${CATNAME[e.cat]||e.cat}${e.absent?' · absente du fichier':''}${e.used?'':' · non repérée dans le jeu'}</small>${e.note?`<small>⚠ ${esc(e.note)}</small>`:''}${e.video?`<small><a href="${esc(e.video)}" target="_blank" rel="noopener">▶ vidéo de la mission</a></small>`:''}</div>
 <div><textarea data-i="${i}" class="${isMissing(e)?'missing':''}" placeholder="(non traduit)">${esc(v)}</textarea>${isMissing(e)||hasCorr(e)?sugHtml(e,i):''}</div></div>`}
function esc(s){return String(s).replace(/[&<>"]/g,c=>({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;'}[c]))}
let VIEW=[];
function render(reset){
 if(reset){VIEW=filtered();shown=0;$('list').innerHTML=''}
 const part=VIEW.slice(shown,shown+PAGE);
 $('list').insertAdjacentHTML('beforeend',part.map((e,k)=>rowHtml(e,DATA.indexOf(e))).join(''));
 shown+=part.length;$('morebtn').style.display=shown<VIEW.length?'':'none';stats()}
async function save(changes){
 const r=await fetch('/editor/save',{method:'POST',headers:{'Content-Type':'application/json'},body:JSON.stringify(changes)});
 if(!r.ok){toast('Erreur d\'enregistrement');return false}
 for(const k in changes){const e=DATA.find(x=>x.key===k);if(e){e.value=changes[k].trim()?changes[k]:k;e.absent=false}}
 stats();return true}
document.addEventListener('input',ev=>{if(ev.target.tagName==='TEXTAREA'){ev.target.classList.add('dirty');ev.target.classList.remove('saved')}});
async function commit(ta){
 if(!ta.classList.contains('dirty'))return;const e=DATA[+ta.dataset.i];
 if(await save({[e.key]:ta.value})){ta.classList.remove('dirty','missing');ta.classList.add(isMissing(e)?'missing':'saved');toast('Enregistré : '+e.key)}}
document.addEventListener('focusout',ev=>{if(ev.target.tagName==='TEXTAREA')commit(ev.target)});
document.addEventListener('keydown',ev=>{if(ev.target.tagName!=='TEXTAREA'||ev.key!=='Enter'||ev.shiftKey||ev.isComposing)return;
 if(ev.ctrlKey){ev.preventDefault();commit(ev.target)}
 else if($('cat').value==='infobulles'){ev.preventDefault();const l=[...document.querySelectorAll('textarea')],n=l[l.indexOf(ev.target)+1];if(n){n.focus();n.scrollIntoView({block:'center'})}else ev.target.blur()}});
$('tips').onclick=()=>{const on=$('cat').value!=='infobulles';$('cat').value=on?'infobulles':'';if(on){$('src').value='';$('q').value=''}render(true);window.scrollTo(0,0)};
$('saveall').onclick=async()=>{const ch={};document.querySelectorAll('textarea.dirty').forEach(t=>ch[DATA[+t.dataset.i].key]=t.value);
 if(!Object.keys(ch).length){toast('Rien à enregistrer');return}
 if(await save(ch)){document.querySelectorAll('textarea.dirty').forEach(t=>{t.classList.remove('dirty');t.classList.add('saved')});toast(Object.keys(ch).length+' texte(s) enregistré(s)')}};
let qt;$('q').oninput=()=>{clearTimeout(qt);qt=setTimeout(()=>render(true),200)};
document.addEventListener('click',async ev=>{const b=ev.target;if(!b.dataset||b.dataset.use===undefined)return;
 const e=DATA[+b.dataset.use],ta=document.querySelector(`textarea[data-i="${b.dataset.use}"]`);ta.value=e.sug[+b.dataset.n].t;ta.classList.add('dirty');await commit(ta)});
$('bulk').onclick=async()=>{const l=bulkList();if(!l.length||!confirm(`Enregistrer ${l.length} textes ${$('src').value==='effet1'?'DÉDUITS (pas retrouvés dans une source)':"d'origine"} dans localization.json ? Les textes déjà remplis ne sont pas touchés.`))return;
 const ch={};l.forEach(e=>ch[e.key]=e.sug[0].t);if(await save(ch)){toast(l.length+' textes enregistrés');render(true)}};
['cat','miss','tech','used','src'].forEach(id=>$(id).onchange=()=>render(true));
$('morebtn').onclick=()=>render(false);
window.addEventListener('beforeunload',e=>{if(document.querySelector('textarea.dirty')){e.preventDefault();e.returnValue=''}});
load();
</script></body></html>"""


SUGGESTIONS_FILE = os.path.join(BASE_DIR, "suggestions_textes.json")


def load_text_suggestions():
    """Textes d'origine retrouves dans le jeu. Fichier optionnel, jamais modifie ici."""
    try:
        with open(SUGGESTIONS_FILE, "r", encoding="utf-8") as f:
            data = json.load(f)
        return data if isinstance(data, dict) else {}
    except FileNotFoundError:
        return {}
    except Exception as e:
        print("[EDITOR] suggestions illisibles :", e)
        return {}


VIDEOS_FILE = os.path.join(BASE_DIR, "videos_missions.json")
_MISSION_CODES = {"air": "ca", "earth": "ce", "fire": "cf", "kaos": "ck", "life": "cl",
                  "magic": "cm", "tech": "ct", "undead": "cu", "water": "cw"}


def load_mission_videos():
    """{"a1_ck_m6": {"nom": ..., "url": ...}} depuis les titres de videos_missions.json."""
    try:
        with open(VIDEOS_FILE, "r", encoding="utf-8") as f:
            videos = json.load(f)
    except FileNotFoundError:
        return {}
    except Exception as e:
        print("[EDITOR] videos illisibles :", e)
        return {}
    result = {}
    for v in videos:
        m = re.search(r"\b(air|earth|fire|kaos|life|magic|tech|undead|water)\s+mission\s+(\d+)\s*[-\u2013:]\s*(.+)$",
                      str(v.get("title", "")).strip(), re.I)
        url = str(v.get("url", ""))
        if m and url.startswith("https://www.youtube.com/watch?v="):
            result.setdefault("a1_%s_m%d" % (_MISSION_CODES[m.group(1).lower()], int(m.group(2))),
                              {"nom": m.group(3).strip(), "url": url})
    return result


_MISSION_ORDER = [("cf", "Fire"), ("ca", "Air"), ("cu", "Undead"), ("ct", "Tech"), ("cm", "Magic"),
                  ("cl", "Life"), ("ce", "Earth"), ("cw", "Water"), ("ck", "Kaos")]


def editor_mission_info(key, data):
    """Contexte d'une infobulle de combat : monde, numero, nom et regle de la mission."""
    m = re.match(r"^(a1_(c[a-z])_m(\d+))_param_tooltip$", key)
    codes = [code for code, _ in _MISSION_ORDER]
    if not m or m.group(2) not in codes:
        return None
    rang = codes.index(m.group(2))
    texte = lambda k: "" if data.get(k, k) == k else str(data[k])
    return {
        "ordre": rang * 100 + int(m.group(3)),
        "monde": _MISSION_ORDER[rang][1],
        "num": int(m.group(3)),
        "nom": texte(m.group(1) + "_name"),
        "regle": texte(m.group(1) + "_param_1"),
    }


def editor_data_payload():
    data = load_localization_ordered()
    extra = load_text_suggestions()
    suggestions = dict(extra.get("suggestions", {}))
    notes = extra.get("notes", {})
    videos = load_mission_videos()
    for prefix, video in videos.items():
        suggestions[prefix + "_name"] = [{"t": video["nom"].upper(), "s": "video"}]
    used = set(extra.get("utilises", []))

    # Cles demandees par le jeu mais absentes de localization.json.
    # Elles ne sont ajoutees au fichier que lorsqu'un texte est enregistre.
    keys = dict(data)
    for k in extra.get("absents", []):
        keys.setdefault(k, k)

    return [
        {
            "key": k,
            "value": v,
            "cat": editor_category(k),
            "sug": [x for x in suggestions.get(k, [])
                    if x.get("s") != "corr" or v == k or (v in x.get("old", []) and v != x.get("t"))],
            "used": (k in used) if used else True,
            "absent": k not in data,
            "note": notes.get(k, ""),
            "mission": editor_mission_info(k, data),
            "video": videos.get(k[:k.find("_", 6)] if k.startswith("a1_c") else "", {}).get("url", ""),
        }
        for k, v in keys.items()
    ]


ASSET_BUNDLE_MODEL = {
    "version": "1",
    "baseCDNPath": BASE_URL,
    "bundlesToDownload": {}
}


# ============================================================
# HTTP SERVER
# ============================================================

def serial_distance(a, b):
    """Distance de Hamming tolérante: les ? sont ignorés.
    Retourne (distance, bits_comparables).
    """
    a = str(a or "")
    b = str(b or "")
    comparable = 0
    errors = 0
    for x, y in zip(a, b):
        if x not in "01" or y not in "01":
            continue
        comparable += 1
        if x != y:
            errors += 1
    if comparable == 0:
        return 1.0, 0
    return errors / comparable, comparable


def serial_known_bits(serial):
    return sum(1 for c in str(serial or "") if c in "01")


def serial_edit_distance(a, b):
    """Distance de Levenshtein normalisée, avec ? comme joker.

    Contrairement au Hamming, elle tolère les insertions/suppressions de bits
    observées sur les lectures Vuforia (serials de longueurs différentes).
    """
    a = str(a or "")
    b = str(b or "")
    if not a or not b:
        return 1.0, max(len(a), len(b))

    previous = list(range(len(b) + 1))
    for i, x in enumerate(a, 1):
        current = [i] + [0] * len(b)
        for j, y in enumerate(b, 1):
            substitution = 0 if (x == y or x == "?" or y == "?") else 1
            current[j] = min(
                previous[j] + 1,      # suppression
                current[j - 1] + 1,  # insertion
                previous[j - 1] + substitution
            )
        previous = current

    edits = previous[-1]
    return edits / max(len(a), len(b)), edits


def find_physical_card_instance(target_name, def_id, serial):
    """Cherche un exemplaire physique déjà enregistré.

    V2 hybride :
      1) Hamming tolérant aux ? pour les lectures normalement alignées.
      2) Levenshtein tolérant aux ? pour les lectures où le scanner a
         inséré/supprimé des bits.

    Les échantillons trop pauvres en vrais bits ne servent pas d'ancre au
    second test afin d'éviter qu'une chaîne remplie de ? matche n'importe quoi.
    """
    best = None
    best_distance = 1.0
    best_comparable = 0
    best_method = "hamming"

    instances = PHYSICAL_CARD_INSTANCES.get(str(target_name), [])
    if not isinstance(instances, list):
        return None, best_distance, best_comparable

    # D'abord le matching historique Hamming.
    for instance in instances:
        if not isinstance(instance, dict) or instance.get("defId") != def_id:
            continue
        samples = instance.get("serialSamples", [])
        if not isinstance(samples, list):
            continue
        for sample in samples:
            distance, comparable = serial_distance(sample, serial)
            if comparable < SERIAL_MATCH_MIN_COMPARABLE_BITS:
                continue
            if distance < best_distance or (distance == best_distance and comparable > best_comparable):
                best = instance
                best_distance = distance
                best_comparable = comparable
                best_method = "hamming"

    if best is not None and best_distance <= SERIAL_MATCH_MAX_DISTANCE:
        best["_lastMatchMethod"] = best_method
        return best, best_distance, best_comparable

    # Fallback V2 : réalignement par distance d'édition.
    edit_best = None
    edit_best_distance = 1.0
    edit_best_known = 0
    incoming_known = serial_known_bits(serial)

    if incoming_known >= SERIAL_EDIT_MIN_KNOWN_BITS:
        for instance in instances:
            if not isinstance(instance, dict) or instance.get("defId") != def_id:
                continue
            samples = instance.get("serialSamples", [])
            if not isinstance(samples, list):
                continue
            for sample in samples:
                sample_known = serial_known_bits(sample)
                if sample_known < SERIAL_EDIT_MIN_KNOWN_BITS:
                    continue
                distance, edits = serial_edit_distance(sample, serial)
                if distance < edit_best_distance:
                    edit_best = instance
                    edit_best_distance = distance
                    edit_best_known = min(sample_known, incoming_known)

    if edit_best is not None and edit_best_distance <= SERIAL_EDIT_MATCH_MAX_DISTANCE:
        edit_best["_lastMatchMethod"] = "edit"
        return edit_best, edit_best_distance, edit_best_known

    return None, min(best_distance, edit_best_distance), max(best_comparable, edit_best_known)


def remember_physical_scan(instance, serial):
    """Ajoute une lecture utile à l'exemplaire afin d'améliorer les futurs matchs."""
    serial = str(serial or "")
    samples = instance.setdefault("serialSamples", [])
    if serial and serial not in samples:
        samples.append(serial)
        if len(samples) > SERIAL_MAX_SAMPLES_PER_CARD:
            del samples[:-SERIAL_MAX_SAMPLES_PER_CARD]


def create_physical_card_instance(target_name, def_id, serial):
    instance = {
        "defId": def_id,
        "serialSamples": [str(serial or "")] if serial else []
    }
    PHYSICAL_CARD_INSTANCES.setdefault(str(target_name), []).append(instance)
    return instance



# ============================================================
# LOCAL COIN PACK PURCHASES
# ============================================================

LOCAL_COIN_PACKS = {
    "500_coins": 500,
    "1100_coins": 1100,
    "2300_coins": 2300,
    "6000_coins": 6000,
    "13000_coins": 13000,
}

DAILY_COINS_PRODUCT = "50_daily_coins"
DAILY_COINS_AMOUNT = 50
DAILY_COINS_DAYS = 30

def pay_daily_coins():
    """Verse les pièces quotidiennes dues (rattrape les jours sans jouer)."""
    if DAILY_COINS_STATE["daysLeft"] <= 0:
        return 0
    today = datetime.date.today().toordinal()
    days = min(today - DAILY_COINS_STATE["lastDay"], DAILY_COINS_STATE["daysLeft"])
    if days <= 0:
        return 0
    DAILY_COINS_STATE["daysLeft"] -= days
    DAILY_COINS_STATE["lastDay"] = today
    amount = days * DAILY_COINS_AMOUNT
    PLAYER_DATA["coins"] = int(PLAYER_DATA.get("coins", 0) or 0) + amount
    save_progress()
    print("DAILY COINS -> +", amount, "| days left =", DAILY_COINS_STATE["daysLeft"], flush=True)
    return amount

def redeem_local_coin_pack(product_id):
    if str(product_id) == DAILY_COINS_PRODUCT:
        if DAILY_COINS_STATE["daysLeft"] > 0:
            return None
        # Le premier versement a lieu à l'achat.
        DAILY_COINS_STATE["daysLeft"] = DAILY_COINS_DAYS
        DAILY_COINS_STATE["lastDay"] = datetime.date.today().toordinal() - 1
        added = pay_daily_coins()
        return {
            "status": "ok",
            "productId": DAILY_COINS_PRODUCT,
            "coinsAdded": added,
            "coins": PLAYER_DATA["coins"]
        }

    amount = LOCAL_COIN_PACKS.get(str(product_id))
    if amount is None:
        return None

    PLAYER_DATA["coins"] = int(PLAYER_DATA.get("coins", 0) or 0) + amount
    save_progress()

    print(
        "LOCAL COIN PURCHASE ->",
        product_id,
        "| +", amount,
        "| balance =", PLAYER_DATA["coins"],
        flush=True
    )

    return {
        "status": "ok",
        "productId": str(product_id),
        "coinsAdded": amount,
        "coins": PLAYER_DATA["coins"]
    }

class BattlecastHandler(BaseHTTPRequestHandler):

    server_version = "BattlecastLocal/1.0"

    # Le serveur traite les requêtes en parallèle (ThreadingHTTPServer) mais
    # tout l'état du joueur est global : un seul handler à la fois le modifie.
    def do_GET(self):
        if self.get_path() == "/presence":
            presence_link(self)     # reste ouverte tant que le jeu tourne
            return
        self.note_game()
        with STATE_LOCK:
            self._handle_GET()

    def do_POST(self):
        self.note_game()
        with STATE_LOCK:
            self._handle_POST()

    def do_PUT(self):
        self.note_game()
        with STATE_LOCK:
            self._handle_PUT()

    def do_DELETE(self):
        self.note_game()
        with STATE_LOCK:
            self._handle_DELETE()

    def note_game(self):
        """Une requête du jeu, pas d'une de nos pages : le joueur est là."""
        if not self.get_path().startswith(("/options", "/vuforia", "/editor", "/favicon")):
            GAME["last"] = time.monotonic()

    def handle_friends(self, method, path, request_data):
        """Actions de la liste d'amis du jeu."""
        parts = path.strip("/").split("/")
        if method == "POST" and path == "/friends/invite":
            result = run_option("friend_add", (request_data or {}).get("inviteeName") if isinstance(request_data, dict) else "")[0]
            print("[AMIS] ajout depuis le jeu ->", result, flush=True)
            if result in FRIEND_ERRORS:
                self.send_json({"message": FRIEND_ERRORS[result]}, 400)
                return
        elif len(parts) == 3 and parts[1] == "invite":
            answer_invite(parts[2], method == "PUT")
        elif method == "DELETE" and len(parts) == 2:
            remove_friend(parts[1])
        elif method == "POST" and path == "/friends/challenge" and isinstance(request_data, dict):
            challenge_from_game({"operation": 0, "destination": request_data.get("friendId")})
        self.send_json({"status": "ok"})

    def log_message(self, format, *args):
        print(
            "%s - - [%s] %s"
            % (
                self.address_string(),
                self.log_date_time_string(),
                format % args
            )
        )

    def get_path(self):
        return urlparse(self.path).path

    def read_json_body(self):
        length = int(
            self.headers.get("Content-Length", "0") or 0
        )

        if length <= 0:
            return {}

        raw = self.rfile.read(length)

        if not raw:
            return {}

        try:
            return json.loads(raw.decode("utf-8"))
        except Exception as e:
            print("ERREUR JSON :", e)
            print("BODY brut :", raw)
            return {}

    def is_local_client(self):
        return self.client_address[0] in ("127.0.0.1", "::1", "localhost")

    def is_home_client(self):
        """Ce PC, BlueStacks ou un appareil du réseau de la maison."""
        try:
            return ipaddress.ip_address(self.client_address[0]).is_private
        except ValueError:
            return False

    def send_html(self, html, status=200):
        payload = html.encode("utf-8")
        self.send_response(status)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(payload)))
        self.end_headers()
        self.wfile.write(payload)

    def public_url(self):
        """Adresse par laquelle ce client nous joint (BlueStacks, telephone en Wi-Fi...)."""
        host = str(self.headers.get("Host", "") or "").strip()
        if re.fullmatch(r"[A-Za-z0-9.\-]+(:\d{1,5})?", host):
            return "http://" + host
        return BASE_URL

    def send_json(self, obj, status=200):
        text = json.dumps(
            obj,
            ensure_ascii=False
        )
        url = self.public_url()
        if url != BASE_URL:
            text = text.replace(BASE_URL, url)
        payload = text.encode("utf-8")

        self.send_response(status)
        self.send_header(
            "Content-Type",
            "application/json; charset=utf-8"
        )
        self.send_header(
            "Content-Length",
            str(len(payload))
        )
        self.end_headers()
        self.wfile.write(payload)

    # --------------------------------------------------------
    # GET
    # --------------------------------------------------------

    def _handle_GET(self):
        path = self.get_path()

        print("")
        print("GET", path)

        if path == "/config":
            self.send_json(config_for_client(self.public_url()[len("http://"):].split(":")[0]))
            return

        if path == "/playerdata":
            pay_daily_coins()
            self.send_json(player_data_for_client())
            return

        if path == "/playerdata/tutorials":
            self.send_json({
                "tutorials": TUTORIALS
            })
            return

        if path == "/playerdata/goldentickets/inventory":
            sync_golden_ticket_inventory()
            self.send_json(
                PLAYER_DATA["goldenTicketsInventory"]
            )
            return

        if path.startswith("/stats/status"):
            # StatsProgress.SUCCESS = 1
            self.send_json({
                "result": 1
            })
            return

        if path in ("/editor", "/editor/"):
            if not self.is_local_client():
                self.send_json({"error": "editor_local_only"}, 403)
                return
            self.send_html(EDITOR_HTML)
            return

        if path in ("/vuforia", "/vuforia/"):
            if not self.is_home_client():
                self.send_json({"error": "home_network_only"}, 403)
                return
            self.send_html(vuforia_page())
            return

        if path == "/options/save":
            if not self.is_home_client():
                self.send_json({"error": "home_network_only"}, 403)
                return
            save_progress()
            with open(SAVE_FILE, "rb") as f:
                payload = f.read()
            self.send_response(200)
            self.send_header("Content-Type", "application/json; charset=utf-8")
            self.send_header("Content-Disposition", 'attachment; filename="battlecast-save-%s.json"' % time.strftime("%Y-%m-%d"))
            self.send_header("Content-Length", str(len(payload)))
            self.end_headers()
            self.wfile.write(payload)
            return

        if path in ("/options", "/options/", "/options/data"):
            if not self.is_home_client():
                self.send_json({"error": "home_network_only"}, 403)
            elif path == "/options/data":
                self.send_json(options_payload())
            else:
                self.send_html(OPTIONS_HTML)
            return

        if path == "/editor/data":
            if not self.is_local_client():
                self.send_json({"error": "editor_local_only"}, 403)
                return
            self.send_json(editor_data_payload())
            return

        if path == "/localization":
            localization = load_localization()
            print("[LOCALIZATION] sending", len(localization), "strings")
            for card in EXTRA_CARDS.values():
                localization[card["key"]] = card.get("name", "").upper() or card["key"]
                if card.get("ability"):
                    localization[card["key"] + "_ability"] = card["ability"]
                if card.get("abilitytext"):
                    localization[card["key"] + "_ability_text"] = card["abilitytext"]
                for deck_card in card["deck"].values():
                    name = "%s_card%d" % (card["key"], deck_card["number"])
                    localization[name] = str(deck_card.get("Title", name))
                    localization[name + "_text"] = str(deck_card.get("Text", ""))
            for card in SINGLE_CARDS.values():
                localization[card["key"] + "_plus"] = str(card.get("Title", card["key"]))
                localization[card["key"] + "_plus_text"] = str(card.get("Text", ""))
            for realm in EXTRA_REALMS:
                localization.update(realm["texts"])
            # Ce bouton ouvre maintenant la page de la clé (voir CLÉ VUFORIA).
            localization["mainmenu_privacy_policy_button_text"] = "VUFORIA KEY"
            localization["mainmenu_terms_of_service_button_text"] = "MORE OPTIONS"
            self.send_json(localization)
            return

        if path in (
            "/assetbundles",
            "/audioAssets"
        ):
            self.send_json(ASSET_BUNDLE_MODEL)
            return

        if path == "/playerdecks_v2":
            # ATTENTION :
            # cette route doit rester un DeckList.
            self.send_json({
                "decks": decks_for_game()
            })
            return

        if path == "/quests":
            self.send_json({
                "questlist": get_test_quests()
            })
            return

        if path == "/missions":
            # Doit être une liste racine.
            self.send_json(get_missions_for_client())
            return

        if path == "/playerdata/wheelspin":
            state = get_wheel_status()

            self.send_json({
                "canSpinWheel": state["can_spin"],
                "hasSuperSpin": state["has_super"],
                "freeSpinTaken": state["free_taken"],
                "consecutiveSpin": state["consecutive"],
                "nextSpinPrice": state["next_price"],
                "nextSpinAvailable": state["next_midnight"],
                "alertTime": state["next_midnight"]
            })
            return

        if path in ("/commerce/sku/wheel", "/commerce/sku/superwheel"):
            state = get_wheel_status()
            is_super = path.endswith("/superwheel")

            if is_super:
                day_key, wheel = get_daily_super_wheel()
                price = 0
                label = "SUPER WHEEL"
            else:
                day_key, wheel = get_daily_wheel()
                price = 0 if not state["free_taken"] else 50
                label = "DAILY WHEEL"

            print(
                label,
                day_key,
                "| price =",
                price,
                "|",
                [
                    (
                        p["rarity"].upper()
                        if p["rarity"]
                        else ("PACK" if p["prizeType"] == 13 else str(p["value"]) + " COINS")
                    )
                    for p in wheel
                ]
            )

            self.send_json({
                "rewards": [
                    {
                        "prizeType": prize["prizeType"],
                        "value": prize["value"]
                    }
                    for prize in wheel
                ],
                "price": price
            })
            return

        if path == "/commerce/sku/featuredcards":
            response = get_featured_response()
            print(
                "FEATURED CARDS",
                FEATURED_STATE.get("date"),
                "->",
                [
                    (c["defId"], c["price"], c["purchaseAllowed"])
                    for c in response["featuredCards"]
                ],
                flush=True
            )
            self.send_json(response)
            return

        if path == "/playerdata/dailycards":
            status = get_free_pack_status()
            print(
                "FREE PACK STATUS ->",
                "available =", status["available"],
                "| nextPayout =", status["nextPayout"],
                flush=True
            )
            self.send_json(status)
            return

        if path == "/locker":
            # Le GoldenTicketVialManager relit le Locker juste après un scan.
            # Log détaillé pour vérifier exactement le payload reçu par Unity.
            magic_ids = [
                reward_id for reward_id, payload in LOCKER.items()
                if isinstance(payload, dict)
                and isinstance(payload.get("details"), dict)
                and payload["details"].get("goldenPoints")
            ]
            print(
                "Locker envoyé :", len(LOCKER), "item(s)",
                "| GoldenPoints =", len(magic_ids),
                flush=True
            )
            # Snapshot : /locker/pop peut supprimer un item en parallèle pendant
            # que ce GET est encore en train de journaliser la réponse.
            locker_snapshot = dict(LOCKER)
            for reward_id in magic_ids:
                payload = locker_snapshot.get(reward_id)
                if payload is not None:
                    print(
                        "GOLDEN LOCKER PAYLOAD ->", reward_id,
                        json.dumps(payload, ensure_ascii=False),
                        flush=True
                    )

            self.send_json({"locker": locker_snapshot})
            return

        if path == "/playerdata/dailycoins":
            # DailyCoinsData : offre "50 pièces par jour pendant 30 jours".
            pay_daily_coins()
            next_midnight = get_next_local_midnight_epoch()
            self.send_json({
                "active": DAILY_COINS_STATE["daysLeft"] > 0,
                "daysRemaining": DAILY_COINS_STATE["daysLeft"],
                "nextPayout": next_midnight,
                "alertTime": next_midnight
            })
            return

        if path.startswith("/friends"):
            friends, invites = friends_for_game()
            self.send_json(invites if path == "/friends/invite" else
                           {"presence": [f["presence"] for f in friends["friends"]]} if path == "/friends/presence" else friends)
            return

        if path == "/commerce/sku":
            self.send_json({
                "skus": [
                    {"skuId": "battlepack1", "price": 500},
                    {"skuId": "battlepack2", "price": 500},
                    {"skuId": "boosterpack", "price": BOOSTER_PACK_PRICE}
                ]
            })
            return
        if (
            path.startswith("/playercards")
            or path.startswith("/commerce")
            or path.startswith("/definitions")
            or path.startswith("/matchmaking")
            or path.startswith("/singleplayer")
            or path.startswith("/stats")
        ):
            self.send_json({
                "status": "ok"
            })
            return

        print("GET inconnu :", path)

        self.send_json({
            "status": "ok",
            "path": path
        })

    # --------------------------------------------------------
    # POST
    # --------------------------------------------------------

    def _handle_POST(self):

        coin_purchase_match = re.fullmatch(r"/commerce/coinpurchase/([^/?]+)", urlparse(self.path).path)

        if coin_purchase_match:

            product_id = coin_purchase_match.group(1)

            result = redeem_local_coin_pack(product_id)

            if result is None:

                self.send_json({"status": "error", "error": "unknown_product", "productId": product_id}, 404)

            else:

                self.send_json(result)

            return

        path = self.get_path()
        request_data = self.read_json_body()

        if path.startswith("/friends/"):
            self.handle_friends("POST", path, request_data)
            return

        # Avant l'affichage de la requête : la clé ne doit jamais apparaître dans la console.
        if path == "/vuforia/save":
            json_sent = "application/json" in str(self.headers.get("Content-Type", "")).lower()
            if not self.is_home_client() or not json_sent:
                self.send_json({"error": "home_network_only"}, 403)
                return
            value = request_data.get("key") if isinstance(request_data, dict) else ""
            key = None if value is None else clean_vuforia_key(value)
            if value is not None and key is None:
                self.send_json({"result": "bad"}, 400)
                return
            try:
                save_vuforia_key(key)
            except OSError as e:
                print("[VUFORIA] erreur :", e, flush=True)
                self.send_json({"result": "error"}, 500)
                return
            print("[VUFORIA]", "clé enregistrée, relance le jeu" if key else "clé enlevée", flush=True)
            self.send_json({"result": "saved" if key else "deleted",
                            "state": VUFORIA_TEXTS["yes"] % len(key) if key else VUFORIA_TEXTS["no"]})
            return

        if path == "/options/run":
            json_sent = "application/json" in str(self.headers.get("Content-Type", "")).lower()
            if not self.is_home_client() or not json_sent or not isinstance(request_data, dict):
                self.send_json({"error": "home_network_only"}, 403)
                return
            try:
                result, restart = run_option(request_data.get("action"), request_data.get("value"))
            except OSError as e:
                print("[OPTIONS] erreur :", e, flush=True)
                result, restart = "error", False
            print("[OPTIONS]", request_data.get("action"), "->", result, flush=True)
            self.send_json({"result": result, "restart": restart})
            if restart:
                global RESTART_REQUESTED
                RESTART_REQUESTED = True
                threading.Thread(target=self.server.shutdown, daemon=True).start()
            return

        if path == "/editor/save":
            if not self.is_local_client():
                self.send_json({"error": "editor_local_only"}, 403)
                return
            if not isinstance(request_data, dict) or not request_data:
                self.send_json({"error": "empty"}, 400)
                return
            try:
                save_localization_entries(request_data)
                print("[EDITOR] enregistré :", ", ".join(list(request_data)[:5]),
                      ("(+%d)" % (len(request_data) - 5)) if len(request_data) > 5 else "", flush=True)
                self.send_json({"status": "ok", "saved": len(request_data)})
            except Exception as e:
                print("[EDITOR] erreur :", e, flush=True)
                self.send_json({"error": str(e)}, 500)
            return

        print("")
        print("POST", path)
        print(
            json.dumps(
                request_data,
                ensure_ascii=False
            )
        )



        if path == "/commerce/sku/boosterpack":
            response, result = purchase_booster_pack()
            if result == "ok":
                self.send_json(response)
            else:
                print("BOOSTER PACK REFUSED |", result,
                      "| coins =", PLAYER_DATA.get("coins", 0), flush=True)
                self.send_json({"currentRewardId": None, "unopenedRewards": {}})
            return

        # Pièces de la boutique (gratuites ici) : le jeu attend une PurchaseResponse,
        # vide puisque les pièces sont déjà ajoutées au solde.
        coin_sku_match = re.fullmatch(r"/commerce/sku/(\d+_(?:daily_)?coins)", path)
        if coin_sku_match:
            if redeem_local_coin_pack(coin_sku_match.group(1)) is None:
                print("COIN PACK REFUSED ->", coin_sku_match.group(1), flush=True)
                self.send_json({"status": "error", "error": "unknown_product"}, 404)
            else:
                self.send_json({"currentRewardId": None, "unopenedRewards": {}})
            return

        battle_pack_match = re.fullmatch(r"/commerce/sku/(battlepack1|battlepack2)", path)
        if battle_pack_match:
            sku_id = battle_pack_match.group(1)
            response, result = purchase_battle_pack(sku_id)

            if result == "ok":
                self.send_json(response)
            elif result == "not_enough_coins":
                print(
                    "BATTLE PACK REFUSED | not enough coins |",
                    "sku =", sku_id,
                    "| coins =", PLAYER_DATA.get("coins", 0),
                    "| price =", BATTLE_PACK_PRICE,
                    flush=True
                )
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {}
                })
            else:
                print("BATTLE PACK REFUSED |", result, "| sku =", sku_id, flush=True)
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {}
                })
            return

        golden_ticket_match = re.fullmatch(
            r"/commerce/goldenticket/purchase/([0-9a-fA-F\-]{36})",
            path
        )
        if golden_ticket_match:
            def_id = golden_ticket_match.group(1)
            ticket_rarity = request_data.get("rarity", "") if isinstance(request_data, dict) else ""
            xp_info, result = redeem_golden_ticket(def_id, ticket_rarity)

            if xp_info is None:
                print("MAGIC TICKET REDEEM REFUSED ->", def_id, "| ticket =", ticket_rarity, "| reason =", result, flush=True)
                self.send_json({})
                return

            print(
                "MAGIC TICKET REDEEM ->", def_id,
                "| ticket =", ticket_rarity,
                "| card rarity =", get_card_rarity(def_id),
                "| action =", result,
                "| tickets left =", GOLDEN_TICKET_STATE.get(str(ticket_rarity).lower() + "Tickets", 0),
                flush=True
            )
            self.send_json(xp_info)
            return

        card_level_match = re.fullmatch(
            r"/commerce/cardlevel/([0-9a-fA-F\-]{36})/(\d+)",
            path
        )
        if card_level_match:
            def_id = card_level_match.group(1)
            client_price = int(card_level_match.group(2))
            server_price = get_card_level_up_price(def_id)

            xp_info, result, charged_price = buy_card_level(def_id)

            if xp_info is None:
                print("CARD LEVEL UP REFUSED | unknown card |", def_id, flush=True)
                self.send_json({})
                return

            if result == "ok":
                print(
                    "CARD LEVEL UP ->", def_id,
                    "| rarity =", get_card_rarity(def_id),
                    "| client price =", client_price,
                    "| charged =", charged_price,
                    "| level =", xp_info["level"],
                    "| variant =", xp_info.get("cardVariant", 0),
                    "| coins left =", PLAYER_DATA.get("coins", 0),
                    flush=True
                )
            elif result == "not_enough_coins":
                print(
                    "CARD LEVEL UP REFUSED | not enough coins |", def_id,
                    "| client price =", client_price,
                    "| server price =", server_price,
                    "| coins =", PLAYER_DATA.get("coins", 0),
                    flush=True
                )
            elif result == "max_level":
                print("CARD LEVEL UP REFUSED | max level |", def_id, flush=True)

            self.send_json(xp_info)
            return

        character_level_match = re.fullmatch(
            r"/commerce/characterlevel/([0-9a-fA-F\-]{36})/(\d+)",
            path
        )
        if character_level_match:
            def_id = character_level_match.group(1)
            client_price = int(character_level_match.group(2))
            server_price = get_character_level_up_price(def_id)

            xp_info, result, charged_price = buy_character_level(def_id)

            if xp_info is None:
                print("CHARACTER LEVEL UP REFUSED | unknown character |", def_id, flush=True)
                self.send_json({})
                return

            if result == "ok":
                print(
                    "CHARACTER LEVEL UP ->", def_id,
                    "| client price =", client_price,
                    "| charged =", charged_price,
                    "| level =", xp_info["level"],
                    "| variant =", xp_info.get("cardVariant", 0),
                    "| coins left =", PLAYER_DATA.get("coins", 0),
                    flush=True
                )
            elif result == "not_enough_coins":
                print(
                    "CHARACTER LEVEL UP REFUSED | not enough coins |",
                    def_id,
                    "| client price =", client_price,
                    "| server price =", server_price,
                    "| coins =", PLAYER_DATA.get("coins", 0),
                    flush=True
                )
            elif result == "max_level":
                print("CHARACTER LEVEL UP REFUSED | max level |", def_id, flush=True)

            # CommerceApi attend un XpInfo complet, même en cas de refus,
            # sinon l'UI peut reconstruire un personnage au niveau 0.
            self.send_json(xp_info)
            return

        if path == "/playerdata/dailycards/cards":
            status = get_free_pack_status()

            if not status["available"]:
                print("FREE PACK REFUSED | already claimed today", flush=True)
                self.send_json([])
                return

            def_ids = build_daily_free_pack_cards()
            pack_cards = []

            for def_id in def_ids:
                pack_cards.append(make_card_instance(def_id, 0))
                add_digital_card_copy(def_id)

            details = {
                "packs": [{
                    "cards": pack_cards,
                    "displayOptions": {
                        "groups": [],
                        "unGrouped": list(range(len(pack_cards))),
                        "coinUps": []
                    }
                }],
                "cards": [],
                "gold": [],
                "goldenPoints": [],
                "goldenTickets": [],
                "achievementType": {
                    "Key": 0,
                    "Value": ""
                }
            }

            reward_id = "free-pack-" + uuid.uuid4().hex
            reward_payload = {
                "type": 2,
                "details": details,
                "quests": [],
                "createTime": int(time.time() * 1000)
            }

            LOCKER[reward_id] = reward_payload
            FREE_PACK_STATE["lastClaimDate"] = get_daily_wheel_key()
            save_progress()

            print(
                "FREE PACK CLAIMED ->",
                def_ids,
                "| locker =", reward_id,
                flush=True
            )

            # FreePackButtonBehavior n'utilise pas le contenu de cette liste :
            # le callback de succès lance l'animation puis ouvre le Locker.
            self.send_json([])
            return

        if path.startswith("/commerce/sku/featuredcards/"):
            normalize_featured_state()

            def_id = path.rsplit("/", 1)[-1]
            _, featured_cards = get_daily_featured_cards()
            featured = next(
                (card for card in featured_cards if card["defId"] == def_id),
                None
            )

            if featured is None:
                print("FEATURED PURCHASE REFUSED | card not featured |", def_id, flush=True)
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {},
                    "prizeType": 1,
                    "prizeIndex": 0,
                    "prizeDetails": {
                        "packs": [],
                        "cards": [],
                        "gold": [],
                        "goldenPoints": [],
                        "goldenTickets": []
                    }
                })
                return

            purchased = FEATURED_STATE.setdefault("purchasedDefIds", [])
            if def_id in purchased:
                print("FEATURED PURCHASE REFUSED | already purchased |", def_id, flush=True)
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {},
                    "prizeType": 1,
                    "prizeIndex": 0,
                    "prizeDetails": {
                        "packs": [],
                        "cards": [],
                        "gold": [],
                        "goldenPoints": [],
                        "goldenTickets": []
                    }
                })
                return

            price = int(featured["price"])
            current_coins = int(PLAYER_DATA.get("coins", 0) or 0)

            if current_coins < price:
                print(
                    "FEATURED PURCHASE REFUSED | not enough coins |",
                    current_coins, "<", price,
                    flush=True
                )
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {},
                    "prizeType": 1,
                    "prizeIndex": 0,
                    "prizeDetails": {
                        "packs": [],
                        "cards": [],
                        "gold": [],
                        "goldenPoints": [],
                        "goldenTickets": []
                    }
                })
                return

            PLAYER_DATA["coins"] = current_coins - price
            add_digital_card_copy(def_id)

            details = {
                "packs": [],
                "cards": [{
                    "card": make_card_instance(def_id, int(featured.get("cardVariant", 0))),
                    "character": None,
                    "displayOptions": empty_display_reward()
                }],
                "gold": [],
                "goldenPoints": [],
                "goldenTickets": [],
                "achievementType": {
                    "Key": 0,
                    "Value": ""
                }
            }

            reward_id = "featured-reward-" + uuid.uuid4().hex
            reward_payload = {
                "type": 2,
                "details": details,
                "quests": [],
                "createTime": int(time.time() * 1000)
            }

            LOCKER[reward_id] = reward_payload
            purchased.append(def_id)
            save_progress()

            print(
                "FEATURED PURCHASE ->",
                def_id,
                "| price =", price,
                "| coins left =", PLAYER_DATA["coins"],
                flush=True
            )

            self.send_json({
                "currentRewardId": reward_id,
                "unopenedRewards": {
                    reward_id: reward_payload
                },
                "prizeType": 1,
                "prizeIndex": 0,
                "prizeDetails": details
            })
            return

        if path in ("/commerce/sku/wheel", "/commerce/sku/superwheel"):
            state = get_wheel_status()
            requested_super = path.endswith("/superwheel")

            # Détermine si ce spin est le gratuit du jour ou le second spin à 50.
            is_free_spin = not state["free_taken"]
            is_super_spin = is_free_spin and state["has_super"]

            # Sécurité : le client ne doit appeler superwheel que le jour 5.
            if requested_super != is_super_spin:
                print(
                    "WHEEL REFUSED | wrong endpoint | requested_super =",
                    requested_super,
                    "| expected_super =",
                    is_super_spin,
                    flush=True
                )
                self.send_json({
                    "currentRewardId": None,
                    "unopenedRewards": {},
                    "prizeType": 0,
                    "prizeIndex": 0,
                    "prizeDetails": {
                        "packs": [],
                        "cards": [],
                        "gold": [],
                        "goldenPoints": [],
                        "goldenTickets": []
                    }
                })
                return

            if not is_free_spin:
                if state["paid_taken"]:
                    print("WHEEL REFUSED | daily limit reached", flush=True)
                    self.send_json({
                        "currentRewardId": None,
                        "unopenedRewards": {},
                        "prizeType": 0,
                        "prizeIndex": 0,
                        "prizeDetails": {
                            "packs": [],
                            "cards": [],
                            "gold": [],
                            "goldenPoints": [],
                            "goldenTickets": []
                        }
                    })
                    return

                if int(PLAYER_DATA.get("coins", 0) or 0) < 50:
                    print("WHEEL REFUSED | not enough coins", flush=True)
                    self.send_json({
                        "currentRewardId": None,
                        "unopenedRewards": {},
                        "prizeType": 0,
                        "prizeIndex": 0,
                        "prizeDetails": {
                            "packs": [],
                            "cards": [],
                            "gold": [],
                            "goldenPoints": [],
                            "goldenTickets": []
                        }
                    })
                    return

                PLAYER_DATA["coins"] = int(PLAYER_DATA.get("coins", 0) or 0) - 50

            if is_super_spin:
                day_key, wheel = get_daily_super_wheel()
            else:
                day_key, wheel = get_daily_wheel()

            prize_index = random.randrange(len(wheel))
            selected = wheel[prize_index]
            prize_type = selected["prizeType"]

            details = {
                "packs": [],
                "cards": [],
                "gold": [],
                "goldenPoints": [],
                "goldenTickets": [],
                "achievementType": {
                    "Key": 0,
                    "Value": ""
                }
            }

            if prize_type == 0:
                amount = int(selected["value"])
                PLAYER_DATA["coins"] = int(
                    PLAYER_DATA.get("coins", 0) or 0
                ) + amount

                details["gold"].append({
                    "goldAmount": amount,
                    "reason": "wheel_spin"
                })

                print(
                    "SUPER" if is_super_spin else "WHEEL",
                    day_key,
                    "->",
                    prize_index,
                    "| COINS |",
                    amount,
                    flush=True
                )

            elif prize_type == 13:
                # IMPORTANT :
                # le pack gagné via la roue doit rester sur le format
                # ThreeCardFreePack validé en jeu. Les tests avec un
                # nombre différent provoquaient un softlock côté client.
                pack_cards = []
                pack_rarities = ["common", "rare", "epic"]

                for rarity in pack_rarities:
                    def_id = choose_wheel_card(rarity)
                    if not def_id:
                        continue

                    pack_cards.append(make_card_instance(def_id, 0))
                    add_digital_card_copy(def_id)

                details["packs"].append({
                    "cards": pack_cards,
                    "displayOptions": {
                        "groups": [],
                        "unGrouped": [0, 1, 2],
                        "coinUps": []
                    }
                })

                print(
                    "SUPER" if is_super_spin else "WHEEL",
                    day_key,
                    "->",
                    prize_index,
                    "| PACK |",
                    len(pack_cards),
                    "cards (ThreeCardFreePack)",
                    flush=True
                )

            else:
                rarity = selected["rarity"] or "common"
                def_id = choose_wheel_card(rarity)

                if def_id:
                    card_instance = make_card_instance(def_id, 0)
                    add_digital_card_copy(def_id)

                    details["cards"].append({
                        "card": card_instance,
                        "character": None,
                        "displayOptions": empty_display_reward()
                    })

                print(
                    "SUPER" if is_super_spin else "WHEEL",
                    day_key,
                    "->",
                    prize_index,
                    "| CARD",
                    rarity.upper(),
                    "|",
                    def_id,
                    flush=True
                )

            # Consomme le spin APRÈS avoir construit la récompense.
            mark_wheel_spin_used(
                was_free=is_free_spin,
                was_super=is_super_spin
            )

            reward_id = "wheel-reward-" + uuid.uuid4().hex

            reward_payload = {
                "type": 2,
                "details": details,
                "quests": [],
                "createTime": int(time.time() * 1000)
            }

            LOCKER[reward_id] = reward_payload
            save_progress()

            new_state = get_wheel_status()
            print(
                "WHEEL STATE ->",
                "freeTaken =", new_state["free_taken"],
                "| paidTaken =", new_state["paid_taken"],
                "| streak =", new_state["consecutive"],
                "| nextPrice =", new_state["next_price"],
                "| canSpin =", new_state["can_spin"],
                flush=True
            )

            self.send_json({
                "currentRewardId": reward_id,
                "unopenedRewards": {
                    reward_id: reward_payload
                },
                "prizeType": prize_type,
                "prizeIndex": prize_index,
                "prizeDetails": details
            })
            return

        if path == "/playerdata/status":
            self.send_json({
                "checkRequired": False
            })
            return

        # ----------------------------------------------------
        # PHYSICAL CARD SCANNER
        # ----------------------------------------------------

        if path == "/playercards/card/check":
            serial = str(request_data.get("serial", "") or "")
            target_name = str(request_data.get("targetName", "") or "")
            def_id = SCAN_TARGETS.get(target_name)

            print("CARD CHECK")
            print("  targetName =", target_name)
            print("  serial =", serial)

            if not def_id:
                status = "CLAIMED"
            elif serial_known_bits(serial) < SERIAL_REGISTER_MIN_KNOWN_BITS:
                # Une lecture presque vide (ex. uniquement des '?') ne constitue jamais
                # l'identifiant d'une nouvelle carte physique. Si ce target a déjà un
                # exemplaire local, OWNED est le résultat le plus sûr ; sinon on refuse
                # la lecture avec CLAIMED sans rien persister.
                has_local_instance = any(
                    isinstance(x, dict) and x.get("defId") == def_id
                    for x in PHYSICAL_CARD_INSTANCES.get(target_name, [])
                )
                status = "OWNED" if has_local_instance else "CLAIMED"
                print(
                    "  Lecture invalide ignorée | bits connus =",
                    serial_known_bits(serial),
                    "| aucune copie/niveau ajouté"
                )
            else:
                instance, distance, comparable = find_physical_card_instance(
                    target_name, def_id, serial
                )
                if instance is not None:
                    status = "OWNED"
                    print(
                        "  Empreinte déjà connue | distance =",
                        round(distance, 3),
                        "| bits comparables =",
                        comparable,
                        "| méthode =", instance.get("_lastMatchMethod", "hamming")
                    )
                elif int(PHYSICAL_CARDS.get(def_id, 0) or 0) >= 10:
                    status = "OWNEDTENCOPIES"
                else:
                    status = "AVAILABLE"

            print("  CheckCardStatus =", status)
            self.send_json({"status": status})
            return

        if path == "/playercards/card/register":
            serial = str(request_data.get("serial", "") or "")
            target_name = str(request_data.get("targetName", "") or "")
            def_id = SCAN_TARGETS.get(target_name)

            print("CARD REGISTER")
            print("  targetName =", target_name)
            print("  serial =", serial)

            if not def_id:
                self.send_json({
                    "checkCardStatus": "CLAIMED",
                    "cardDefId": "",
                    "cardLevel": 1
                })
                return

            known_bits = serial_known_bits(serial)
            if known_bits < SERIAL_REGISTER_MIN_KNOWN_BITS:
                # IMPORTANT : ne jamais transformer un échec de lecture du scanner
                # en nouvel exemplaire physique. Aucun save, aucun physicalCount,
                # aucun level-up et (plus tard) aucun Golden Point.
                current_count = int(PHYSICAL_CARDS.get(def_id, 0) or 0)
                has_local_instance = any(
                    isinstance(x, dict) and x.get("defId") == def_id
                    for x in PHYSICAL_CARD_INSTANCES.get(target_name, [])
                )
                invalid_status = "OWNED" if has_local_instance else "CLAIMED"
                print(
                    "Lecture invalide ignorée -> aucun changement",
                    "| bits connus =", known_bits,
                    "| physicalCount =", current_count
                )
                self.send_json({
                    "checkCardStatus": invalid_status,
                    "cardDefId": def_id,
                    "cardLevel": max(1, current_count)
                })
                return

            instance, distance, comparable = find_physical_card_instance(
                target_name, def_id, serial
            )
            if instance is not None:
                # Même exemplaire physique : on mémorise cette nouvelle lecture bruitée,
                # mais surtout PAS de physicalCount supplémentaire ni de level-up.
                remember_physical_scan(instance, serial)
                CLAIMED_SERIALS[serial] = def_id  # compatibilité avec les anciennes saves/logs
                save_progress()
                current_count = int(PHYSICAL_CARDS.get(def_id, 0) or 0)
                print(
                    "Même carte physique reconnue -> aucun level-up",
                    "| distance =", round(distance, 3),
                    "| bits comparables =", comparable,
                    "| méthode =", instance.get("_lastMatchMethod", "hamming")
                )
                self.send_json({
                    "checkCardStatus": "OWNED",
                    "cardDefId": def_id,
                    "cardLevel": max(1, current_count)
                })
                return

            current_count = int(PHYSICAL_CARDS.get(def_id, 0) or 0)

            if current_count >= 10:
                self.send_json({
                    "checkCardStatus": "OWNEDTENCOPIES",
                    "cardDefId": def_id,
                    "cardLevel": max(1, current_count)
                })
                return

            # Un doublon physique valide fait gagner +1 niveau dans le jeu original.
            # Le premier scan d'une carte totalement absente l'acquiert simplement au niveau 1.
            was_owned = is_item_owned_before_scan(def_id)

            current_count += 1
            PHYSICAL_CARDS[def_id] = current_count
            CLAIMED_SERIALS[serial] = def_id
            create_physical_card_instance(target_name, def_id, serial)

            sync_scanned_item_in_player_data(def_id)

            old_level = new_level = None
            if was_owned:
                old_level, new_level = award_duplicate_scan_level(def_id)

            # Resynchronise après le level-up pour envoyer level/cardVariant corrects.
            sync_scanned_item_in_player_data(def_id)
            if def_id in ALL_CHARACTERS:
                sync_character_progress_item(def_id)
            elif def_id in ALL_CARDS:
                sync_card_progress_item(def_id)

            # Magic Ticket Meter : uniquement une NOUVELLE carte physique Epic/Ultimate.
            # Les rescans sortent plus haut et ne passent donc jamais ici.
            award_golden_points_for_new_physical_card(def_id)

            save_progress()

            print(
                "Carte physique enregistrée :",
                target_name,
                "->",
                def_id,
                "| physicalCount =",
                current_count,
                "| duplicate =",
                was_owned,
                "| level =",
                (str(old_level) + " -> " + str(new_level)) if old_level is not None else "1 (new acquisition)"
            )

            # Le client considère AVAILABLE comme le succès de RegisterCard.
            self.send_json({
                "checkCardStatus": "AVAILABLE",
                "cardDefId": def_id,
                "cardLevel": current_count
            })
            return

        # ----------------------------------------------------
        # STORY DECK
        # ----------------------------------------------------

        if path == "/missions/deck":
            character_ids = request_data.get(
                "characters",
                []
            )

            deck_id = request_data.get("deckId")

            if deck_id:
                deck = next(
                    (
                        deck
                        for deck in DECKS
                        if deck.get("deckID") == deck_id
                    ),
                    None
                )

                if deck:
                    print(
                        "Story avec deck custom :",
                        deck_id
                    )

                    self.send_json(
                        build_custom_mission_deck(deck)
                    )
                    return

                print(
                    "Deck custom introuvable :",
                    deck_id
                )

            print(
                "Story avec personnages :",
                character_ids
            )

            self.send_json(
                build_mission_deck(character_ids)
            )
            return

        # ----------------------------------------------------
        # AUTOFILL
        # ----------------------------------------------------

        if path == "/playerdecks_v2/autofill":
            character_ids = (
                request_data.get("characterIds")
                or request_data.get("characters")
                or []
            )

            self.send_json(
                build_mission_deck(character_ids)
            )
            return

        # ----------------------------------------------------
        # CREATE DECK
        # ----------------------------------------------------

        if path == "/playerdecks_v2/deck":
            deck_id = generate_deck_id()

            deck = {
                "deckID": deck_id,
                "name": request_data.get(
                    "name",
                    "Custom Deck"
                ),
                "characters": request_data.get(
                    "characters",
                    []
                ),
                "cards": request_data.get(
                    "cards",
                    []
                )
            }

            DECKS.append(deck)
            save_progress()

            print(
                "Deck créé :",
                deck_id
            )

            self.send_json({
                "id": deck_id
            })
            return

        # ----------------------------------------------------
        # COMPLETE MISSION + CREATE STORY REWARD
        # ----------------------------------------------------

        if path == "/missions":
            incoming = (
                request_data
                if isinstance(request_data, list)
                else [request_data]
            )

            for mission in incoming:
                if not isinstance(mission, dict):
                    continue

                mission_id = mission.get("missionId")
                progress = mission.get(
                    "progress",
                    0
                )

                if not mission_id:
                    continue

                try:
                    progress = int(progress)
                except Exception:
                    progress = 0

                if progress <= 0:
                    continue

                if progress > 3:
                    progress = 3

                existing = next(
                    (
                        item
                        for item in MISSIONS
                        if item.get("missionId")
                        == mission_id
                    ),
                    None
                )

                if existing:
                    try:
                        old_progress = int(
                            existing.get(
                                "progress",
                                0
                            )
                        )
                    except Exception:
                        old_progress = 0
                else:
                    old_progress = 0

                best_progress = max(
                    old_progress,
                    progress
                )

                if existing:
                    existing["progress"] = best_progress

                    print(
                        "Mission mise à jour :",
                        mission_id,
                        old_progress,
                        "->",
                        best_progress
                    )

                else:
                    MISSIONS.append({
                        "missionId": mission_id,
                        "progress": best_progress
                    })

                    print(
                        "Nouvelle mission sauvegardée :",
                        mission_id,
                        best_progress
                    )

                # Ne donne que les paliers réellement nouveaux.
                if best_progress > old_progress:
                    create_mission_reward(
                        mission_id,
                        old_progress,
                        best_progress
                    )

            save_progress()

            # Exactement ce que CompleteMission attend :
            # List<SinglePlayerMissionModel>
            self.send_json(get_missions_for_client())
            return

        # ----------------------------------------------------
        # LOCKER POP / MARK AS READ
        #
        # MarkAsReadRequest:
        # {
        #   "lockerIds": ["id1", "id2"]
        # }
        #
        # MarkAsReadResponse:
        # {
        #   "locker": [LockerPayload, ...]
        # }
        # ----------------------------------------------------

        if path.rstrip("/") == "/locker/pop":
            locker_ids = request_data.get(
                "lockerIds",
                []
            )

            if not isinstance(locker_ids, list):
                locker_ids = []

            popped = []

            for locker_id in locker_ids:
                payload = LOCKER.pop(
                    locker_id,
                    None
                )

                if payload is not None:
                    popped.append(payload)

                    print(
                        "Locker consommé :",
                        locker_id
                    )

            save_progress()

            self.send_json({
                "locker": popped
            })
            return

        print(
            "POST inconnu :",
            path
        )

        self.send_json({
            "status": "ok",
            "path": path
        })

    # --------------------------------------------------------
    # PUT
    # --------------------------------------------------------

    def _handle_PUT(self):
        path = self.get_path()
        request_data = self.read_json_body()

        print("")
        print("PUT", path)
        print(
            json.dumps(
                request_data,
                ensure_ascii=False
            )
        )

        # ----------------------------------------------------
        # MATCH STATS
        # ----------------------------------------------------

        if path.startswith("/friends/"):
            self.handle_friends("PUT", path, None)
            return

        if path == "/stats":
            match_blob = None
            if isinstance(request_data, dict):
                match_blob = (
                    request_data.get("matchblob")
                    or request_data.get("matchBlob")
                )

            online_match = load_two_player_match(match_blob)
            if online_match is not None:
                # Seul l'hôte du match envoie ce bilan : le garder aussi pour l'autre joueur.
                online_match = slim_match(online_match)
                match_id = publish_match(online_match)
                count_online_match(online_match, match_id)
                self.send_json({"id": "local-match-1"})
                return

            xp_results = process_match_xp(match_blob)
            record_changed = record_vs_match(match_blob)
            quest_changed = process_vs_wins_quest(match_blob)
            extra_quest_changed = process_extra_quests(match_blob)
            if xp_results or record_changed or quest_changed or extra_quest_changed:
                save_progress()

            self.send_json({
                "id": "local-match-1"
            })
            return

        # ----------------------------------------------------
        # PLAYER NAME / AGE
        # PlayerApi.SetPlayerName : PUT /playerdata/name {"name": "..."}
        # PlayerApi.PutAge        : PUT /playerdata/age?deviceToken=...
        # ----------------------------------------------------

        if path == "/playerdata/name":
            if not set_player_name(request_data.get("name") if isinstance(request_data, dict) else ""):
                self.send_json({"message": "Enter a name."}, 400)
                return
            self.send_json(player_data_for_client())
            return

        if path == "/playerdata/age":
            self.send_json({})
            return

        # ----------------------------------------------------
        # TUTORIALS
        # ----------------------------------------------------

        if path == "/playerdata/tutorials":
            incoming = (
                request_data
                if isinstance(request_data, list)
                else request_data.get(
                    "tutorials",
                    [request_data]
                )
            )

            if not isinstance(incoming, list):
                incoming = []

            for tutorial in incoming:
                if not isinstance(tutorial, dict):
                    continue

                # On essaie plusieurs noms possibles d'identifiant.
                tutorial_id = (
                    tutorial.get("tutorialId")
                    or tutorial.get("tutorialID")
                    or tutorial.get("id")
                )

                if tutorial_id is None:
                    TUTORIALS.append(tutorial)
                    continue

                existing = next(
                    (
                        item
                        for item in TUTORIALS
                        if (
                            item.get("tutorialId")
                            or item.get("tutorialID")
                            or item.get("id")
                        )
                        == tutorial_id
                    ),
                    None
                )

                if existing:
                    existing.update(tutorial)
                else:
                    TUTORIALS.append(tutorial)

            save_progress()

            self.send_json({
                "tutorials": TUTORIALS
            })
            return

        # ----------------------------------------------------
        # UPDATE DECK
        # ----------------------------------------------------

        prefix = "/playerdecks_v2/deck/"

        if path.startswith(prefix):
            deck_id = path[len(prefix):]

            deck = next(
                (
                    deck
                    for deck in DECKS
                    if deck.get("deckID")
                    == deck_id
                ),
                None
            )

            if deck is None:
                deck = {
                    "deckID": deck_id,
                    "name": "Custom Deck",
                    "characters": [],
                    "cards": []
                }

                DECKS.append(deck)

            if "name" in request_data:
                deck["name"] = request_data["name"]

            if "characters" in request_data:
                deck["characters"] = request_data[
                    "characters"
                ]

            if "cards" in request_data:
                deck["cards"] = request_data[
                    "cards"
                ]

            save_progress()

            print(
                "Deck mis à jour :",
                deck_id
            )

            self.send_json({
                "id": deck_id
            })
            return

        print(
            "PUT inconnu :",
            path
        )

        self.send_json({
            "status": "ok",
            "path": path
        })

    # --------------------------------------------------------
    # DELETE
    # --------------------------------------------------------

    def _handle_DELETE(self):
        path = self.get_path()

        print("")
        print("DELETE", path)

        if path.startswith("/friends/"):
            self.handle_friends("DELETE", path, None)
            return

        prefix = "/playerdecks_v2/deck/"

        if path.startswith(prefix):
            deck_id = path[len(prefix):]

            before = len(DECKS)

            DECKS[:] = [
                deck
                for deck in DECKS
                if deck.get("deckID")
                != deck_id
            ]

            save_progress()

            print(
                "Deck supprimé :",
                deck_id,
                "|",
                before,
                "->",
                len(DECKS)
            )

            self.send_json({
                "id": deck_id
            })
            return

        self.send_json({
            "status": "ok",
            "path": path
        })


# ============================================================
# MAIN
# ============================================================

def another_server_is_running():
    """Sous Windows, deux serveurs peuvent ecouter le meme port sans erreur : on verifie avant."""
    try:
        with socket.create_connection(("127.0.0.1", PORT), timeout=1):
            return True
    except OSError:
        return False


def main():
    if another_server_is_running():
        print("")
        print("UN SERVEUR TOURNE DEJA sur le port %d." % PORT)
        print("Ferme son autre fenetre (Ctrl+C dedans), puis relance celui-ci.")
        print("Rien n'a ete modifie.")
        sys.exit(1)

    write_default_options()
    print("========================================")
    print(" Skylanders Battlecast local server", SERVER_VERSION)
    print("========================================")
    print("URL :", BASE_URL)
    print("Éditeur de traduction : http://localhost:%d/editor" % PORT)
    _videos, _loc = load_mission_videos(), load_localization_ordered()
    if _videos:
        _norm = lambda t: re.sub(r"[^a-z0-9]", "", str(t).lower())
        _known = [k for k in _videos if _loc.get(k + "_name", k + "_name") != k + "_name"]
        _good = [k for k in _known if _norm(_loc[k + "_name"]) == _norm(_videos[k]["nom"])]
        print("Vidéos de missions : %d (contrôle sur tes noms déjà remplis : %d / %d)" % (len(_videos), len(_good), len(_known)))
        for k in _known:
            if k not in _good:
                print("   différence %s : toi « %s » / vidéo « %s »" % (k, _loc[k + "_name"], _videos[k]["nom"]))
    print("Save :", SAVE_FILE)
    print("Skylanders Level :", get_skylanders_level(), "| tout debloquer :", "oui" if OPTIONS["tout_debloquer"] else "non", "| scanner :", "oui" if OPTIONS["scanner"] else "non", "(options.json)")
    print("Clé Vuforia :", "enregistrée" if load_vuforia_key() else "aucune (jeu : Settings > VUFORIA KEY, ou http://localhost:8000/vuforia)")
    print("Missions reward dumpées :", len(MISSION_REWARDS))
    print("Targets scanner supportées :", len(SCAN_TARGETS))
    print("Locker en attente :", len(LOCKER))
    print("Coins :", PLAYER_DATA["coins"])
    print("Character XP progression :", len(CHARACTER_PROGRESS), "entries")
    print("Card progression :", len(CARD_PROGRESS), "entries")
    print("XP model :", XP_PER_ACTIVITY_POINT, "XP/activity +", XP_VICTORY_BONUS, "victory,", XP_PER_LEVEL, "XP/level")
    print(
        "Digital cards :",
        len(DIGITAL_CARDS),
        "types /",
        sum(int(v or 0) for v in DIGITAL_CARDS.values()),
        "copies"
    )
    print("")

    if IS_NEW_PLAYER:
        # Fige tout de suite les starters et cartes de départ dans save.json.
        save_progress()
    make_daily_backup()
    update_relay()

    server = ThreadingHTTPServer(
        # Sur un téléphone, seul le téléphone lui-même a besoin du serveur web.
        ("127.0.0.1" if PHONE else HOST, PORT),
        BattlecastHandler
    )

    try:
        server.serve_forever()
    except KeyboardInterrupt:
        print("")
        print("Arrêt du serveur...")
    finally:
        server.server_close()
        stop_relay()

    if RESTART_REQUESTED:
        # La partie a été remplacée : tout relire depuis les fichiers, dans la même fenêtre.
        print("")
        print("Redémarrage avec la nouvelle partie...", flush=True)
        runpy.run_path(os.path.abspath(__file__), run_name="__main__")


if __name__ == "__main__":
    main()
