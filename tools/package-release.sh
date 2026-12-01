#!/bin/sh
# A release's zip for one platform, from a build made here (.github/workflows/release.yml runs it on each):
#
#   tools/package-release.sh build linux-x86_64 dist     # -> dist/clankforth-X.Y.Z-linux-x86_64.zip
#
# In it: the clankforth program and the shared libraries it brings (Linux: OpenSSL and mimalloc, found by the program
# in lib/ beside it - zlib and glibc are the system's. Windows: every DLL of MSYS2's it loads, beside it), forth.h and actors.h with libclankforth.a for a host built against it, the docs and examples, the updater
# (update.sh; update.ps1 and update.cmd), VERSION, and MANIFEST, the list of the zip's files. The library's
# Forth (core/, basis/) is inside the program. A project's own scripts go in a folder of their own beside it:
# `clankforth myproject/main.fs` finds myproject's vocabularies (a script's folder is a root of its USING:s).
set -eu

build=$1
platform=$2
out=$3
here=$(cd "$(dirname "$0")/.." && pwd)

version=$(sed -n 's/^#define CLANKFORTH_VERSION_\(MAJOR\|MINOR\|PATCH\) \([0-9]*\).*/\2/p' "$here/src/forth.h" |
          paste -sd. -)
name=clankforth-$version-$platform
stage=$out/$name
rm -rf "$stage"
mkdir -p "$stage/include" "$stage/lib"

case $platform in
windows-*)
    cp "$build/clankforth.exe" "$stage/"
    # (MSYS2's ldd lists the DLLs it loads; those of UCRT64's are shipped, Windows' own are every system's)
    ldd "$build/clankforth.exe" | awk '$3 ~ /ucrt64/ { print $3 }' | while read -r dll; do
        cp "$dll" "$stage/"
    done
    ;;
linux-*)
    cp "$build/clankforth" "$stage/"
    # OpenSSL and mimalloc - the release's own, built for it (release.yml) - go in lib/, and the program looks there
    # first; zlib and glibc are the system's (every distribution has them)
    ldd "$build/clankforth" | awk '/libssl|libcrypto|libmimalloc/ { print $1, $3 }' | while read -r soname path; do
        cp -L "$path" "$stage/lib/$soname"
    done
    patchelf --set-rpath '$ORIGIN/lib' "$stage/clankforth"
    ;;
*)
    echo "package-release.sh: no platform $platform (linux-*, windows-*)" >&2
    exit 1
    ;;
esac

cp "$here/src/forth.h" "$here/src/actors.h" "$stage/include/"
cp "$build/libclankforth.a" "$stage/lib/"
cp "$here/README.md" "$here/CHANGELOG.md" "$here/LICENSE" "$stage/"
cp -r "$here/docs" "$here/examples" "$stage/"
case $platform in   # (the updater: the folder brought to a later release - tools/update.sh, update.ps1)
windows-*) cp "$here/tools/update.ps1" "$here/tools/update.cmd" "$stage/" ;;
*) cp "$here/tools/update.sh" "$stage/" ;;
esac
echo "$version" >"$stage/VERSION"   # (what the updater reads: the program needn't run to say it)
# MANIFEST: the release's files - what the updater replaces, and deletes when a later release hasn't one (what else
# is in the folder, a project's, it leaves)
(cd "$stage" && touch MANIFEST && find . -type f | sed 's|^\./||' | LC_ALL=C sort >MANIFEST)

(cd "$out" && rm -f "$name.zip" && zip -qr "$name.zip" "$name")
rm -rf "$stage"
echo "$out/$name.zip"
