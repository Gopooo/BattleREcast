"""payload.zip : tout ce que le .exe ajoute, pris dans le dossier du projet."""
import bz2,hashlib,io,sys,zipfile,re
P=sys.argv[1]+'/';out=sys.argv[2]
def num(b): n=int.from_bytes(b[:7]+bytes([b[7]&127]),'little');return -n if b[7]&128 else n
def parts(p):
    a,b=num(p[8:16]),num(p[16:24]);c=bz2.decompress(p[32:32+a]);return b''.join(num(c[i:i+8]).to_bytes(8,'little',signed=True) for i in range(0,len(c),8)),bz2.decompress(p[32+a:32+a+b]),bz2.decompress(p[32+a+b:])
z=zipfile.ZipFile(P+'battlecast-phone.zip')
with zipfile.ZipFile(out,'w') as o:
    def w(n,d,m=8): i=zipfile.ZipInfo(n,(2026,12,23,0,0,0));o.writestr(i,d,m,9)
    for n,p in (('dll',open(P+'battlecast-1.4.1187.patch','rb').read()),('manifest',z.read('manifest.patch'))):
        for k,d in zip(('control','diff','extra'),parts(p)): w(n+'.'+k,d)
    for n in ('classes2.dex','libbattlecast_arm.so','libbattlecast_x86.so','cacert.pem','phone_main.py'): w(n,z.read(n))
    w('stdlib.zip',z.read('stdlib.zip'),0)
    for n in ('server.py','battlecast-definitions.txt','localization.json'): w(n,open(P+n,'rb').read())
s=open(P+'patch_apk.py').read();g=lambda k:re.search(k+r' = "([0-9a-f]{64})"',s)[1]
t=open('Builder.cs').read()
for a,b in (('@@DLL0@@','SHA_BEFORE'),('@@DLL1@@','SHA_AFTER'),('@@MAN1@@','SHA_MANIFEST')): assert a in t;t=t.replace(a,g(b))
open('Builder.gen.cs','w').write(t)
