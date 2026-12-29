"""Fabrique le manifeste de la version téléphone à partir de l'original (AXML binaire)."""
import struct, sys
u16 = lambda d, o: struct.unpack_from('<H', d, o)[0]
u32 = lambda d, o: struct.unpack_from('<I', d, o)[0]
ANDROID = 'http://schemas.android.com/apk/res/android'
RES = {'name': 0x01010003, 'label': 0x01010001, 'theme': 0x01010000, 'authorities': 0x01010018, 'exported': 0x01010010,
       'screenOrientation': 0x0101001e, 'configChanges': 0x0101001f, 'targetSdkVersion': 0x01010270, 'launchMode': 0x0101001d, 'scheme': 0x01010027}


class Axml:
    def __init__(s, d):
        assert u16(d, 0) == 3; o = 8; s.nodes = []; s.res = []
        while o < len(d):
            t, h, z = u16(d, o), u16(d, o + 2), u32(d, o + 4); c = d[o:o + z]
            if t == 1: s.pool(c, h)
            elif t == 0x180: s.res = list(struct.unpack_from('<%dI' % ((z - 8) // 4), c, 8))
            else: s.nodes.append(bytearray(c))
            o += z

    def pool(s, c, h):
        n, styles, flags, start = u32(c, 8), u32(c, 12), u32(c, 16), u32(c, 20); assert styles == 0
        s.utf8 = bool(flags & 0x100); s.str = []
        for i in range(n):
            a = start + u32(c, h + 4 * i)
            if s.utf8:
                for _ in 0, 1:
                    l = c[a]; a += 1
                    if l & 0x80: l = (l & 0x7f) << 8 | c[a]; a += 1
                s.str.append(c[a:a + l].decode())
            else:
                l = u16(c, a); a += 2
                if l & 0x8000: l = (l & 0x7fff) << 16 | u16(c, a); a += 2
                s.str.append(c[a:a + 2 * l].decode('utf-16-le'))

    def i(s, t):
        if t not in s.str: s.str.append(t)
        return s.str.index(t)

    def attr(s, name):
        r = [k for k, v in enumerate(s.res) if v == RES[name]]; assert r, name
        return r[0]

    def start(s, tag, attrs):
        """attrs : (nom, type, valeur) ; triés par identifiant comme Android le demande."""
        ns = s.i(ANDROID); b = b''
        for name, kind, value in sorted(attrs, key=lambda a: RES[a[0]]):
            v = s.i(value) if kind == 3 else value & 0xffffffff
            b += struct.pack('<IIIHBBI', ns, s.attr(name), v if kind == 3 else 0xffffffff, 8, 0, kind, v)
        return bytearray(struct.pack('<HHIIIIIHHHHHH', 0x102, 16, 36 + len(b), 1, 0xffffffff, 0xffffffff, s.i(tag), 20, 20, len(attrs), 0, 0, 0) + b)

    def end(s, tag): return bytearray(struct.pack('<HHIIIII', 0x103, 16, 24, 1, 0xffffffff, 0xffffffff, s.i(tag)))

    def tag(s, n): return s.str[u32(n, 20)] if u16(n, 0) in (0x102, 0x103) else None

    def attrs(s, n):
        for k in range(u16(n, 28)):
            q = 16 + u16(n, 24) + 20 * k; m = u32(n, q + 4)
            yield q, s.res[m] if m < len(s.res) else None, n[q + 15], u32(n, q + 16)

    def save(s):
        off, data = [], b''
        for t in s.str:
            off.append(len(data))
            if s.utf8:
                e = t.encode(); L = lambda n: bytes([n]) if n < 128 else bytes([0x80 | n >> 8, n & 255]); data += L(len(t)) + L(len(e)) + e + b'\0'
            else:
                e = t.encode('utf-16-le'); n = len(e) // 2; data += (struct.pack('<H', n) if n < 0x8000 else struct.pack('<HH', 0x8000 | n >> 16, n & 0xffff)) + e + b'\0\0'
        data += bytes(-len(data) % 4); st = 28 + 4 * len(off)
        p = struct.pack('<HHIIIIII', 1, 28, st + len(data), len(off), 0, 0x100 if s.utf8 else 0, st, 0) + struct.pack('<%dI' % len(off), *off) + data
        r = struct.pack('<HHI', 0x180, 8, 8 + 4 * len(s.res)) + struct.pack('<%dI' % len(s.res), *s.res); b = p + r + b''.join(map(bytes, s.nodes))
        return struct.pack('<HHI', 3, 8, 8 + len(b)) + b


def telephone(src, target=25):
    x = Axml(src); pkg = 'com.activision.skylanders.battlecast.sl'; n = 0
    # version d'Android visée : 24 au moins, sinon Android 15 refuse l'installation
    for e in x.nodes:
        if u16(e, 0) == 0x102 and x.tag(e) == 'uses-sdk':
            for q, r, k, v in x.attrs(e):
                if r == RES['targetSdkVersion']: struct.pack_into('<I', e, q + 16, target); n += 1
    assert n == 2
    # le jeu n'est plus lancé directement : c'est notre écran de démarrage qui le lance
    l = [e for e in x.nodes if u16(e, 0) == 0x102 and x.tag(e) == 'category' and any(x.str[v] == 'android.intent.category.LAUNCHER' for q, r, k, v in x.attrs(e) if k == 3)]
    assert len(l) == 1; d = x.i('android.intent.category.DEFAULT')
    for q, r, k, v in x.attrs(l[0]):
        if k == 3: struct.pack_into('<I', l[0], q + 8, d); struct.pack_into('<I', l[0], q + 16, d)
    label = [v for e in x.nodes if u16(e, 0) == 0x102 and x.tag(e) == 'application' for q, r, k, v in x.attrs(e) if r == RES['label']][0]
    app = [i for i, e in enumerate(x.nodes) if u16(e, 0) == 0x103 and x.tag(e) == 'application']; assert len(app) == 1
    S, B, R, I, F = 3, 0x12, 1, 0x10, 0x11
    x.nodes[app[0]:app[0]] = [
        x.start('activity', [('theme', R, 0x01030007), ('label', R, label), ('name', S, 'local.battlecast.StartActivity'), ('exported', B, -1), ('screenOrientation', I, 6), ('configChanges', F, 0x40000fff)]),
        x.start('intent-filter', []), x.start('action', [('name', S, 'android.intent.action.MAIN')]), x.end('action'),
        x.start('category', [('name', S, 'android.intent.category.LAUNCHER')]), x.end('category'), x.end('intent-filter'), x.end('activity'),
        # les mods du joueur : une deuxième icône
        x.start('activity', [('theme', R, 0x01030007), ('label', S, 'Battlecast Mods'), ('name', S, 'local.battlecast.ModsActivity'), ('exported', B, -1), ('screenOrientation', I, 6), ('configChanges', F, 0x40000fff)]),
        x.start('intent-filter', []), x.start('action', [('name', S, 'android.intent.action.MAIN')]), x.end('action'),
        x.start('category', [('name', S, 'android.intent.category.LAUNCHER')]), x.end('category'), x.end('intent-filter'),
        # battlecast://mods : le bouton MODS du jeu (game/Music.cs)
        x.start('intent-filter', []), x.start('action', [('name', S, 'android.intent.action.VIEW')]), x.end('action'),
        x.start('category', [('name', S, 'android.intent.category.DEFAULT')]), x.end('category'), x.start('data', [('scheme', S, 'battlecast')]), x.end('data'), x.end('intent-filter'), x.end('activity'),
        x.start('service', [('name', S, 'local.battlecast.ServerService'), ('exported', B, 0)]), x.end('service'),
        x.start('provider', [('name', S, 'local.battlecast.StartProvider'), ('exported', B, 0), ('authorities', S, pkg + '.local')]), x.end('provider')]
    return x.save()


if __name__ == '__main__':
    s = open(sys.argv[1], 'rb').read(); a = Axml(s); print('relu identique :', a.save() == s, 'utf8', a.utf8, len(a.str))
    open(sys.argv[2], 'wb').write(telephone(s))
