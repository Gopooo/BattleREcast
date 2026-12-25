set -e
a=$1; cfg=$2; rm -rf ssl-$a; cp -r openssl ssl-$a; cd ssl-$a
CC=/tmp/sr/bin/$a-cc AR=/tmp/sr/bin/$a-ar RANLIB=/tmp/sr/bin/$a-ranlib ./Configure $cfg no-shared no-tests no-asm no-async no-dso no-engine no-legacy no-dynamic-engine no-comp no-ssl3 no-idea no-camellia no-aria no-sm2 no-sm3 no-sm4 no-rc2 no-rc4 no-rc5 no-md4 no-mdc2 no-whirlpool no-seed no-bf no-cast no-des no-dsa no-srp no-psk no-ct no-cms no-ts no-ocsp no-gost --prefix=/tmp/sr/out-$a --openssldir=/ssl > cfg.log 2>&1
make -j2 build_libs > make.log 2>&1; make install_dev > inst.log 2>&1; ls -la /tmp/sr/out-$a/lib*/*.a
