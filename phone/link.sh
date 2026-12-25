set -e
a=$1; cd /tmp/sr/py-$a
../bin/$a-cc -Os -Wno-date-time -I../cpython/Include -I. -c ../launcher.c -o launcher.o
../bin/$a-cc -static -s -Wl,-z,stack-size=1048576 -o ../engine-$a launcher.o libpython3.12.a Modules/_hacl/libHacl_Hash_SHA2.a -L/tmp/sr/out-$a/lib -lssl -lcrypto -lz -lpthread -lm
ls -la ../engine-$a; file ../engine-$a | cut -c1-140
