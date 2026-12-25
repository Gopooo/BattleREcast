# stdlib reduite, compilee avec le vrai Python 3.12.8 (meme format .pyc que 3.12.x)
import os,sys,zipfile,importlib.util,marshal,py_compile,modulefinder
L='/tmp/sr/cpython/Lib'
skip={'test','idlelib','tkinter','lib2to3','ensurepip','venv','turtledemo','pydoc_data','distutils','unittest','sqlite3','curses','dbm','ctypes','multiprocessing','msilib','wsgiref','xmlrpc','asyncio','concurrent','__phello__','xml','tomllib','zoneinfo'}
n=0
with zipfile.ZipFile(sys.argv[1],'w',zipfile.ZIP_DEFLATED,compresslevel=9) as z:
    for d,ds,fs in os.walk(L):
        rel=os.path.relpath(d,L);ds[:]=sorted(x for x in ds if x!='__pycache__' and not (rel=='.' and x in skip))
        for f in sorted(fs):
            if not f.endswith('.py') or (rel=='.' and f in('pydoc.py','turtle.py','doctest.py','pdb.py','antigravity.py','this.py','_pydecimal.py','imaplib.py','smtplib.py','mailbox.py','tarfile.py','pickletools.py','optparse.py','cProfile.py','profile.py','pstats.py','ftplib.py','nntplib.py','telnetlib.py','poplib.py','webbrowser.py','cgi.py','cgitb.py')): continue
            p=os.path.join(d,f);a=f if rel=='.' else rel+'/'+f;src=open(p,'rb').read()
            code=compile(src,a,'exec',dont_inherit=True,optimize=2);data=importlib.util.MAGIC_NUMBER+(0).to_bytes(4,'little')+(315532800).to_bytes(4,'little')+(len(src)&0xffffffff).to_bytes(4,'little')+marshal.dumps(code)
            z.writestr(zipfile.ZipInfo(a+'c',(1980,1,1,0,0,0)),data,zipfile.ZIP_DEFLATED,9);n+=1
print(n,os.path.getsize(sys.argv[1]))
