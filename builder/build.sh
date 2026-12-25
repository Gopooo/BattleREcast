#!/bin/sh
# Builds BattlecastBuilder.exe on Linux. Needs: python3, mono-mcs, gcc, binutils-mingw-w64.
# Usage: ./build.sh [project folder] [reference assemblies]
# The reference assemblies list what really exists in Windows' .NET Framework. Mono has more, so without them
# the .exe can compile, work with Mono, and fail on Windows:
#   git clone --depth 1 https://github.com/mono/reference-assemblies
set -e
cd "$(dirname "$0")"
ref="${2:-reference-assemblies}/v4.6.1"
[ -f "$ref/mscorlib.dll" ] || { echo "Missing: $ref (see the top of this script)"; exit 1; }
python3 payload.py "${1:-..}" payload.zip
x86_64-w64-mingw32-windres --preprocessor=gcc --preprocessor-arg=-E --preprocessor-arg=-xc --preprocessor-arg=-DRC_INVOKED -O res app.rc -o app.res
mcs -noconfig -nostdlib -langversion:7 -optimize+ -target:winexe -platform:anycpu -out:BattlecastBuilder.exe -win32res:app.res -resource:payload.zip,payload.zip \
  -r:"$ref/mscorlib.dll" -r:"$ref/System.dll" -r:"$ref/System.Core.dll" -r:"$ref/System.Numerics.dll" -r:"$ref/System.IO.Compression.dll" \
  -r:"$ref/System.Drawing.dll" -r:"$ref/System.Windows.Forms.dll" Window.cs Apk.cs Models.cs Builder.gen.cs
