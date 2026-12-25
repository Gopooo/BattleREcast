"""Démarre server.py dans l'application Android. Lancé par le moteur, jamais à la main.

Trois choses changent par rapport à un PC :
  - Android n'a pas /etc/resolv.conf : les noms (ntfy.sh...) sont cherchés ici, avec les
    serveurs DNS que l'application donne, puis des serveurs publics.
  - le serveur web n'écoute que ce téléphone.
  - quand l'application se ferme, l'entrée standard se ferme : on s'arrête proprement.
"""
import _thread
import os
import runpy
import secrets
import socket
import struct
import sys
import threading
import time

threading.stack_size(1 << 20)
FOLDER = os.path.dirname(os.path.abspath(__file__))
PUBLIC_DNS = ["1.1.1.1", "8.8.8.8", "9.9.9.9"]
CACHE = {}
system_getaddrinfo = socket.getaddrinfo


def dns_servers():
    """dns.txt est réécrit par l'application quand le téléphone change de réseau."""
    try:
        with open(os.path.join(FOLDER, "dns.txt"), encoding="ascii") as f:
            given = [line.strip() for line in f if line.strip()]
    except OSError:
        given = []
    return list(dict.fromkeys([s for s in given if "%" not in s] + PUBLIC_DNS))


def ask_dns(name, kind, server):
    """Demande A (1) ou AAAA (28). Renvoie (adresses, durée), ou None sans réponse."""
    mark = secrets.token_bytes(2)
    labels = b"".join(bytes((len(p),)) + p for p in name.encode("idna").split(b".") if p)
    query = mark + b"\x01\x00\x00\x01\x00\x00\x00\x00\x00\x00" + labels + b"\0" + struct.pack(">HH", kind, 1)
    family = socket.AF_INET6 if ":" in server else socket.AF_INET
    with socket.socket(family, socket.SOCK_DGRAM) as sock:
        sock.settimeout(1.5)
        sock.connect((server, 53))
        sock.send(query)
        while True:
            data = sock.recv(4096)
            if data[:2] == mark and len(data) >= 12 and data[2] & 0x80:
                break
    if data[3] & 15 not in (0, 3):
        return None

    def skip(place):
        while data[place]:
            if data[place] & 0xC0:
                return place + 2
            place += data[place] + 1
        return place + 1
    place = 12
    for _ in range(struct.unpack(">H", data[4:6])[0]):
        place = skip(place) + 4
    found, life = [], 300
    for _ in range(struct.unpack(">H", data[6:8])[0]):
        place = skip(place)
        what, _, ttl, size = struct.unpack(">HHIH", data[place:place + 10])
        value = data[place + 10:place + 10 + size]
        place += 10 + size
        if what == kind and size in (4, 16):
            found.append(socket.inet_ntop(socket.AF_INET if size == 4 else socket.AF_INET6, value))
            life = min(life, max(30, ttl))
    return found, life


def find_name(name, kind):
    known = CACHE.get((name, kind))
    if known and known[1] > time.monotonic():
        return known[0]
    for server in dns_servers():
        try:
            answer = ask_dns(name, kind, server)
        except (OSError, struct.error, IndexError):
            continue
        if answer is not None:
            CACHE[name, kind] = (answer[0], time.monotonic() + answer[1])
            return answer[0]
    return known[0] if known else []


def getaddrinfo(host, port, family=0, type=0, proto=0, flags=0):
    name = host.decode() if isinstance(host, bytes) else host
    if name and "." in name:
        for kind in (socket.AF_INET, socket.AF_INET6):
            try:
                socket.inet_pton(kind, name)
                break
            except OSError:
                pass
        else:
            found = find_name(name, 1) if family in (0, socket.AF_INET) else []
            if not found and family in (0, socket.AF_INET6):
                found = find_name(name, 28)
            if not found:
                raise socket.gaierror(socket.EAI_NONAME, "nom introuvable : " + name)
            result = []
            for address in found:
                result += system_getaddrinfo(address, port, 0, type, proto, flags)
            return result
    return system_getaddrinfo(host, port, family, type, proto, flags)


def gethostbyname(name):
    return getaddrinfo(name, None, socket.AF_INET, socket.SOCK_STREAM)[0][4][0]


def stop_with_app():
    try:
        while sys.stdin.buffer.read(1):
            pass
    except (OSError, ValueError, AttributeError):
        pass
    _thread.interrupt_main()
    time.sleep(8)
    os._exit(0)             # l'arrêt propre n'a pas suffi


socket.getaddrinfo, socket.gethostbyname = getaddrinfo, gethostbyname
os.environ["BATTLECAST_PHONE"] = "1"
os.environ["SSL_CERT_FILE"] = os.path.join(FOLDER, "cacert.pem")
os.chdir(FOLDER)
threading.Thread(target=stop_with_app, daemon=True).start()
sys.argv = [os.path.join(FOLDER, "server.py")]
runpy.run_path(sys.argv[0], run_name="__main__")
