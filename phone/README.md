# Phone version: what is in battlecast-phone.zip

`python patch_apk.py original.apk --phone` puts the same `server.py` inside the game. Android has no Python, so this folder builds one.

| In the zip | Built from |
|---|---|
| `libbattlecast_arm.so`, `libbattlecast_x86.so` | CPython 3.12.8, OpenSSL 3.0.15 and zlib 1.3.1, with `launcher.c`. One static program per processor, linked with musl by Zig (`pip install ziglang`). The x86 one is for emulators |
| `stdlib.zip` | The Python standard library, compiled (`make_stdlib.py`) |
| `classes2.dex` | `java/`: start screen, mods screen, service that keeps the server running, copy of the OBB file and of the converted iPad graphics |
| `manifest.patch` | Only the differences made by `make_manifest.py` |
| `cacert.pem` | Mozilla's root certificates, from certifi |

The scripts show the exact options. They expect the sources next to them and paths need to be adapted.

Android stops a program that uses a system call it does not know. `launcher.c` turns this into a normal error, so that musl uses the older call instead. This was checked with the real Android 8, 10 and 14 filters.
