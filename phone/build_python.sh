set -e
a=$1; host=$2; O=/tmp/sr/out-$a; rm -rf py-$a; mkdir py-$a; cd py-$a
no=""; for m in _ctypes _sqlite3 _tkinter _curses _curses_panel readline _lzma _bz2 _dbm _gdbm nis ossaudiodev spwd _crypt _uuid _multiprocessing _posixshmem _multibytecodec _codecs_cn _codecs_hk _codecs_iso2022 _codecs_jp _codecs_kr _codecs_tw audioop _elementtree pyexpat termios resource syslog mmap _lsprof _xxsubinterpreters _xxinterpchannels _xxtestfuzz _zoneinfo _asyncio _decimal grp; do no="$no py_cv_module_$m=n/a"; done
env CC=/tmp/sr/bin/$a-cc CXX=/tmp/sr/bin/$a-c++ AR=/tmp/sr/bin/$a-ar RANLIB=/tmp/sr/bin/$a-ranlib READELF=readelf MODULE_BUILDTYPE=static CPPFLAGS="-I$O/include" CFLAGS="-Wno-date-time -Wno-error=date-time" LDFLAGS="-static -L$O/lib" ZLIB_CFLAGS="-I$O/include" ZLIB_LIBS="-L$O/lib -lz" $no \
 ac_cv_file__dev_ptmx=no ac_cv_file__dev_ptc=no ac_cv_func_dlopen=no ac_cv_lib_dl_dlopen=no ac_cv_buggy_getaddrinfo=no \
 ../cpython/configure --host=$host --build=x86_64-linux-gnu --with-build-python=/usr/bin/python3.12 --disable-shared --disable-test-modules --without-ensurepip --with-openssl=$O --with-openssl-rpath=no --enable-ipv6 --without-doc-strings --prefix=/x > cfg.log 2>&1
make -j2 libpython3.12.a > make.log 2>&1
make -j2 python >> make.log 2>&1 || true
ls -la libpython3.12.a python || true
