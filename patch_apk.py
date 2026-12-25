"""Builds a playable copy of Skylanders Battlecast 1.4.1187 from YOUR OWN original APK.

    python patch_apk.py original.apk                              BlueStacks on this PC
    python patch_apk.py original.apk --phone                      Android phone or tablet, no PC needed to play
    python patch_apk.py original.apk --phone --obb main.1187....obb    same, with the game data inside: one single file

The original APK is only read. Nothing from the game is included in this project:
battlecast-1.4.1187.patch only holds the changes, and does nothing without the original.
Needs Python 3.8+ and one package:  python -m pip install cryptography
"""
import argparse, base64, bz2, datetime, getpass, hashlib, os, re, struct, sys, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
PATCH = os.path.join(HERE, "battlecast-1.4.1187.patch")
KEY = os.path.join(HERE, "signing-key.p12")
KEY_PASSWORD = b"battlecast-local"      # protects a throwaway key made on this PC
DLL = "assets/bin/Data/Managed/Assembly-CSharp.dll"
SHA_BEFORE = "76e754dc06ff411136a4fa6d932a09f9fbfcde28bf568a04dcb7f15ffaa9839a"
SHA_AFTER = "e9fb51d463f42d243a8f06261b6eb4731edd88519b76717258c20cd7b0919bd3"
PHONE = os.path.join(HERE, "battlecast-phone.zip")      # server engine for Android, see phone/README.md
PHONE_URL = "http://127.0.0.1:8000"     # the phone itself
PHONE_FILES = ("server.py", "battlecast-definitions.txt", "localization.json")
MANIFEST = "AndroidManifest.xml"
SHA_MANIFEST = "b74765000f3e711675219211a7c0104e6d5e20291e0c84aed229ec30d234085b"
OLD_URL = "https://orca-gate.prod.beachheadstudio.com"
LOCAL_URL = "http://10.0.2.2:8000"      # the PC, seen from BlueStacks


def stop(text):
    sys.exit("\nERROR: " + text)


def bspatch(old, patch):
    """Standard BSDIFF40 format, applied with the Python standard library only."""
    if patch[:8] != b"BSDIFF40":
        stop("the .patch file is damaged, download it again.")

    def number(b):
        n = int.from_bytes(b[:7] + bytes([b[7] & 0x7F]), "little")
        return -n if b[7] & 0x80 else n

    a, b, size = (number(patch[i:i + 8]) for i in (8, 16, 24))
    control = bz2.decompress(patch[32:32 + a])
    diff = bz2.decompress(patch[32 + a:32 + a + b])
    extra = bz2.decompress(patch[32 + a + b:])
    new, o, d, e = bytearray(), 0, 0, 0
    for i in range(0, len(control), 24):
        x, y, z = (number(control[i + j:i + j + 8]) for j in (0, 8, 16))
        chunk, base = diff[d:d + x], old[o:o + x]
        if any(chunk):
            new += bytes((p + q) & 255 for p, q in zip(chunk, base))
        else:
            new += base
        new += extra[e:e + y]
        d += x; e += y; o += x + z
    if len(new) != size:
        stop("the patch did not apply correctly.")
    return bytes(new)


def set_server(dll, url):
    """The address is a .NET string: length byte, UTF-16 text, zero byte."""
    entry = lambda t: bytes([len(t) * 2 + 1]) + t.encode("utf-16-le") + b"\0"
    old, new = entry(OLD_URL), entry(url)
    if dll.count(old) != 1:
        stop("server address not found in the game code.")
    return dll.replace(old, new + bytes(len(old) - len(new)))


def set_fps(dll, fps):
    """LocalFps.Get returns PlayerPrefs.GetInt("battlecast_fps", 60): this changes that 60.

    It is only the first value: the MAX FPS button in the game settings changes it later."""
    get_int = bytes.fromhex("28 ab 03 00 0a 2a")
    old = b"\x20" + struct.pack("<i", 60) + get_int
    if dll.count(old) != 1:
        stop("frame rate setting not found in the game code.")
    return dll.replace(old, b"\x20" + struct.pack("<i", fps) + get_int)


def signing_key(path, password):
    from cryptography import x509
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.asymmetric import rsa
    from cryptography.hazmat.primitives.serialization import pkcs12
    if path == KEY and not os.path.exists(path):
        key = rsa.generate_private_key(public_exponent=65537, key_size=2048)
        name = x509.Name([x509.NameAttribute(x509.NameOID.COMMON_NAME, "Battlecast local build")])
        now = datetime.datetime(2020, 1, 1)
        cert = (x509.CertificateBuilder().subject_name(name).issuer_name(name).public_key(key.public_key())
                .serial_number(x509.random_serial_number()).not_valid_before(now)
                .not_valid_after(now + datetime.timedelta(days=36500)).sign(key, hashes.SHA256()))
        with open(path, "wb") as f:
            f.write(pkcs12.serialize_key_and_certificates(
                b"battlecast", key, cert, None, serialization.BestAvailableEncryption(password)))
        print("Signing key created:", os.path.basename(path), "- keep it, updates need the same key.")
        return key, cert
    try:
        with open(path, "rb") as f:
            key, cert, _ = pkcs12.load_key_and_certificates(f.read(), password)
    except ValueError:
        stop("cannot open %s: wrong password, or not a PKCS12 keystore." % path)
    if key is None or cert is None:
        stop("no key inside " + path)
    return key, cert


def attribute(name, value):
    """One "name: value" line of a signature file, wrapped at 70 bytes."""
    raw = (name + ": " + value).encode("utf-8")
    lines, raw = [raw[:70]], raw[70:]
    while raw:
        lines.append(b" " + raw[:69]); raw = raw[69:]
    return b"\r\n".join(lines) + b"\r\n"


def signature_files(digests, key, cert):
    from cryptography.hazmat.primitives import hashes, serialization
    from cryptography.hazmat.primitives.serialization import pkcs7
    sha = lambda b: base64.b64encode(hashlib.sha256(b).digest()).decode()
    parts = [(n, attribute("Name", n) + attribute("SHA-256-Digest", d) + b"\r\n") for n, d in digests]
    manifest = b"Manifest-Version: 1.0\r\nCreated-By: Battlecast patcher\r\n\r\n" + b"".join(p for _, p in parts)
    sf = (b"Signature-Version: 1.0\r\n" + attribute("SHA-256-Digest-Manifest", sha(manifest)) + b"\r\n"
          + b"".join(attribute("Name", n) + attribute("SHA-256-Digest", sha(p)) + b"\r\n" for n, p in parts))
    block = (pkcs7.PKCS7SignatureBuilder().set_data(sf).add_signer(cert, key, hashes.SHA256())
             .sign(serialization.Encoding.DER, [pkcs7.PKCS7Options.DetachedSignature,
                                               pkcs7.PKCS7Options.Binary, pkcs7.PKCS7Options.NoAttributes]))
    return [("META-INF/MANIFEST.MF", manifest), ("META-INF/BATTLECA.SF", sf), ("META-INF/BATTLECA.RSA", block)]


def write_entry(out, name, data, method):
    info = zipfile.ZipInfo(name, (2016, 10, 18, 0, 0, 0))
    info.compress_type, info.external_attr = method, 0
    if method == zipfile.ZIP_STORED:    # Android wants stored files on a multiple of 4
        start = out.fp.tell() + 30 + len(name.encode("utf-8"))
        size = 6 + (-(start + 6)) % 4
        info.extra = struct.pack("<HHH", 0xD935, size - 4, 4) + bytes(size - 6)
    out.writestr(info, data)


def write_big_entry(out, name, path):
    """A large file, stored as is. Returns its SHA-256."""
    info, digest = zipfile.ZipInfo(name, (2016, 10, 18, 0, 0, 0)), hashlib.sha256()
    info.compress_type, info.external_attr, info.file_size = zipfile.ZIP_STORED, 0, os.path.getsize(path)
    start = out.fp.tell() + 30 + len(name.encode("utf-8"))
    size = 6 + (-(start + 6)) % 4
    info.extra = struct.pack("<HHH", 0xD935, size - 4, 4) + bytes(size - 6)
    with open(path, "rb") as source, out.open(info, "w") as target:
        while True:
            block = source.read(1 << 20)
            if not block:
                return digest.digest()
            digest.update(block)
            target.write(block)


def phone_files(names, manifest):
    """What the phone version adds: {name in the APK: (content, compress?)}."""
    if not os.path.exists(PHONE):
        stop("battlecast-phone.zip is missing, download the project again.")
    added = {}
    with zipfile.ZipFile(PHONE) as z:
        new_manifest = bspatch(manifest, z.read("manifest.patch"))
        if hashlib.sha256(new_manifest).hexdigest() != SHA_MANIFEST:
            stop("this APK does not have the original manifest. Use the untouched 1.4.1187 APK.")
        added[MANIFEST] = (new_manifest, True)
        added["classes2.dex"] = (z.read("classes2.dex"), True)
        for cpu in sorted({n.split("/")[1] for n in names if re.fullmatch(r"lib/[^/]+/[^/]+\.so", n)}):
            for engine in ("libbattlecast_arm.so", "libbattlecast_x86.so"):
                added["lib/%s/%s" % (cpu, engine)] = (z.read(engine), True)
        for n in ("stdlib.zip", "cacert.pem", "phone_main.py"):
            added["assets/battlecast/" + n] = (z.read(n), not n.endswith(".zip"))
    for n in PHONE_FILES:
        with open(os.path.join(HERE, n), "rb") as f:
            added["assets/battlecast/" + n] = (f.read(), True)
    return added


def find_original():
    for folder in (HERE, os.getcwd()):
        for f in sorted(os.listdir(folder)):
            if not f.lower().endswith(".apk"):
                continue
            try:                                # the APKs made by this script do not count
                with zipfile.ZipFile(os.path.join(folder, f)) as z:
                    if hashlib.sha256(z.read(DLL)).hexdigest() == SHA_BEFORE:
                        return os.path.join(folder, f)
            except (zipfile.BadZipFile, KeyError, OSError):
                pass
    stop("no original 1.4.1187 APK in this folder. Put it here, or give its path:\n\n    python patch_apk.py path\\to\\original.apk")


def main():
    p = argparse.ArgumentParser(description="Patch your own Skylanders Battlecast 1.4.1187 APK.")
    p.add_argument("apk", nargs="?")
    p.add_argument("--server", help="address of the PC running server.py (default: BlueStacks)")
    p.add_argument("--phone", action="store_true", help="put the server inside the game: plays on a phone without a PC")
    p.add_argument("--obb", help="with --phone: also put the game data file (OBB) inside the APK")
    p.add_argument("--fps", type=int, default=60, help="frame rate limit at first launch, 30 to 240 (default: 60). "
                   "Change it later in the game: Settings, MAX FPS")
    p.add_argument("--output")
    p.add_argument("--keystore", help="your own PKCS12 keystore, to update a game already signed with it")
    p.add_argument("--patch", default=PATCH, help=argparse.SUPPRESS)
    p.add_argument("--sha", default=SHA_AFTER, help=argparse.SUPPRESS)
    o = p.parse_args()
    try:
        import cryptography  # noqa: F401
    except ImportError:
        stop("a package is missing. Run this, then try again:\n\n    python -m pip install cryptography")
    if o.phone and o.server:
        stop("--phone and --server do not go together: the phone version has its own server.")
    if o.obb and not o.phone:
        stop("--obb needs --phone.")
    if o.phone and not o.obb:
        for folder in (HERE, os.getcwd()):
            found = [f for f in sorted(os.listdir(folder)) if re.fullmatch(r"main\.1187\..+\.obb", f)]
            if found:
                o.obb = os.path.join(folder, found[0])
                print("Game data found:", found[0])
                break
    if o.obb:
        if not os.path.exists(o.obb):
            stop("file not found: " + o.obb)
        with open(o.obb, "rb") as f:
            if f.read(2) != b"PK" or os.path.getsize(o.obb) < 50 << 20:
                stop("this is not the game's OBB file: " + o.obb)
    o.output = o.output or ("Battlecast-phone.apk" if o.phone else "Battlecast-patched.apk")
    url = (o.server or (PHONE_URL if o.phone else LOCAL_URL)).rstrip("/")
    if not re.fullmatch(r"http://[A-Za-z0-9.\-]+(:\d+)?", url) or len(url) > len(OLD_URL):
        stop("--server must look like http://192.168.1.20:8000")
    if not 30 <= o.fps <= 240:
        stop("--fps must be between 30 and 240.")
    apk = o.apk or find_original()
    if not os.path.exists(apk):
        stop("file not found: " + apk)
    if os.path.abspath(apk) == os.path.abspath(o.output):
        stop("the output must not replace the original.")
    if o.keystore:
        key, cert = signing_key(o.keystore, getpass.getpass("Keystore password (nothing shows while typing): ").encode())
    else:
        key, cert = signing_key(KEY, KEY_PASSWORD)

    print("Reading", os.path.basename(apk))
    try:
        source = zipfile.ZipFile(apk)
        dll = source.read(DLL)
    except (zipfile.BadZipFile, KeyError):
        stop("this is not a Skylanders Battlecast APK.")
    if hashlib.sha256(dll).hexdigest() != SHA_BEFORE:
        stop("this APK is not the untouched 1.4.1187 version (another version, or already patched).")
    print("Patching the game code")
    with open(o.patch, "rb") as f:
        dll = bspatch(dll, f.read())
    if hashlib.sha256(dll).hexdigest() != o.sha:
        stop("the patch result is wrong, download the project again.")
    dll = set_fps(set_server(dll, url), o.fps)

    added = phone_files(source.namelist(), source.read(MANIFEST)) if o.phone else {}
    if "classes2.dex" in source.namelist():
        added and stop("this APK already has a classes2.dex: use the untouched 1.4.1187 APK.")

    print("Writing and signing the new APK")
    temp, digests = o.output + ".tmp", []
    with source, zipfile.ZipFile(temp, "w") as out:
        for info in source.infolist():
            n = info.filename
            if info.is_dir() or n in added or re.fullmatch(r"META-INF/(MANIFEST\.MF|[^/]+\.(SF|RSA|DSA|EC))", n, re.I):
                continue
            data = dll if n == DLL else source.read(info)
            digests.append((n, base64.b64encode(hashlib.sha256(data).digest()).decode()))
            write_entry(out, n, data, info.compress_type)
        for n, (data, squeeze) in added.items():
            digests.append((n, base64.b64encode(hashlib.sha256(data).digest()).decode()))
            write_entry(out, n, data, zipfile.ZIP_DEFLATED if squeeze else zipfile.ZIP_STORED)
        if o.obb:
            print("Adding the game data (%d MB)" % (os.path.getsize(o.obb) >> 20))
            n = "assets/battlecast/game.obb"
            digests.append((n, base64.b64encode(write_big_entry(out, n, o.obb)).decode()))
        for n, data in signature_files(digests, key, cert):
            write_entry(out, n, data, zipfile.ZIP_DEFLATED)
    os.replace(temp, o.output)
    print("\nDone:", os.path.abspath(o.output))
    if o.phone:
        print("The server is inside the game." + ("" if o.obb else " The game will ask for its OBB file the first time."))
    else:
        print("Server address in the game:", url, "| frame rate limit:", o.fps)


if __name__ == "__main__":
    main()
