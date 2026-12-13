#!/bin/bash
set -e
# r0-reproducible-native-build follow-up (2026-08-14): LIB_SRC used to point at
# /mnt/c/Temp/ft8_lib_headers -- an untracked local clone that made this script
# unreproducible on any other machine, exactly the defect R0 fixed for the Windows
# build (rebuild_shim.bat). Repointed at the now-tracked, version-controlled
# native/ft8_lib_vendor/ tree (content-identical to upstream, see PROVENANCE.md)
# plus the already-tracked MSVC/VLA-patched decode.c/monitor.c at
# native/ft8_lib_build/patched/ -- mirrors rebuild_shim.bat's own /I structure.
# dev-tasks/2026-09-15-build-linux-sh-hardcoded-ft8-root-landmine.md: derive FT8_ROOT from this
# script's own location (native/ft8_lib_build/build_linux.sh -> repo root is two levels up),
# rather than a literal path, so the script builds against and writes back to whichever worktree
# actually invoked it -- not always the Architect's own checkout. `cd .../../.. && pwd` (not `git
# rev-parse --show-toplevel`) deliberately -- the WSL distro this script actually runs in has no
# git installed, confirmed live 2026-09-15, so a git-based derivation would break the real target
# environment even though it resolves correctly on a machine that does have git. Resolves correctly
# whether invoked by a relative path, an absolute path, or from inside its own directory
# (BASH_SOURCE[0] is set correctly in all three cases by bash).
FT8_ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
BUILD_DIR=$FT8_ROOT/native/ft8_lib_build
SRC_DIR=$FT8_ROOT/src/OpenWSFZ.Ft8/Native
LIB_SRC=$FT8_ROOT/native/ft8_lib_vendor
PATCHED=$BUILD_DIR/patched
OBJ_DIR=$BUILD_DIR/linux_obj

mkdir -p "$OBJ_DIR"

GCC="gcc -std=c11 -D_GNU_SOURCE -O2 -Wall -fPIC -I$LIB_SRC"

echo "Compiling ft8_lib sources..."
$GCC -c "$LIB_SRC/ft8/constants.c" -o "$OBJ_DIR/constants.o"
$GCC -c "$LIB_SRC/ft8/crc.c"       -o "$OBJ_DIR/crc.o"
$GCC -I"$LIB_SRC/ft8" -c "$PATCHED/ft8/decode.c" -o "$OBJ_DIR/decode.o"
$GCC -c "$LIB_SRC/ft8/encode.c"    -o "$OBJ_DIR/encode.o"
$GCC -c "$LIB_SRC/ft8/ldpc.c"      -o "$OBJ_DIR/ldpc.o"
$GCC -c "$LIB_SRC/ft8/message.c"   -o "$OBJ_DIR/message.o"
$GCC -c "$LIB_SRC/ft8/text.c"      -o "$OBJ_DIR/text.o"
$GCC -I"$LIB_SRC/common" -c "$PATCHED/common/monitor.c" -o "$OBJ_DIR/monitor.o"
$GCC -c "$LIB_SRC/fft/kiss_fft.c"  -o "$OBJ_DIR/kiss_fft.o"
$GCC -c "$LIB_SRC/fft/kiss_fftr.c" -o "$OBJ_DIR/kiss_fftr.o"

echo "Compiling ft8_shim.c..."
$GCC -I"$SRC_DIR" -c "$SRC_DIR/ft8_shim.c" -o "$OBJ_DIR/ft8_shim.o"

echo "Compiling sync_refiner.c (r1-sync-refiner-instrument-validation, OpenWSFZ-original, diagnostic-only)..."
$GCC -I"$SRC_DIR" -c "$LIB_SRC/refine/sync_refiner.c" -o "$OBJ_DIR/sync_refiner.o"

echo "Compiling coherent_llr.c (r2-coherent-llr-instrument, OpenWSFZ-original, diagnostic-only)..."
$GCC -I"$SRC_DIR" -c "$LIB_SRC/refine/coherent_llr.c" -o "$OBJ_DIR/coherent_llr.o"

echo "Compiling coherent_fallback.c (COH-FALLBACK Stage 1, OpenWSFZ-original, diagnostic-only)..."
$GCC -I"$SRC_DIR" -c "$LIB_SRC/refine/coherent_fallback.c" -o "$OBJ_DIR/coherent_fallback.o"

echo "Compiling subfeas_fit.c (sub-feas-native-subtraction, OpenWSFZ-original, no production call site yet)..."
$GCC -c "$LIB_SRC/subfeas/subfeas_fit.c" -o "$OBJ_DIR/subfeas_fit.o"

echo "Linking libft8.so..."
gcc -shared -o "$BUILD_DIR/libft8.so" \
    "$OBJ_DIR/constants.o" \
    "$OBJ_DIR/crc.o" \
    "$OBJ_DIR/decode.o" \
    "$OBJ_DIR/encode.o" \
    "$OBJ_DIR/ldpc.o" \
    "$OBJ_DIR/message.o" \
    "$OBJ_DIR/text.o" \
    "$OBJ_DIR/monitor.o" \
    "$OBJ_DIR/kiss_fft.o" \
    "$OBJ_DIR/kiss_fftr.o" \
    "$OBJ_DIR/ft8_shim.o" \
    "$OBJ_DIR/sync_refiner.o" \
    "$OBJ_DIR/coherent_llr.o" \
    "$OBJ_DIR/coherent_fallback.o" \
    "$OBJ_DIR/subfeas_fit.o" \
    -lm

echo "Verifying exports..."
nm -D "$BUILD_DIR/libft8.so" | grep "ft8_"

# Refuse a library that needs a newer glibc than the floor (2026-11-29 and 2026-12-05: a build in a distro with glibc 2.43 produced a .so that
# WSL Debian and Ubuntu 24.04 cannot load, and it was committed). What matters is the symbol versions the OUTPUT needs, not the host's glibc.
# The floor is named once, in tools/check_glibc_floor.py (GLIBC_FLOOR = (x, y)); it is read from there as text, because a distro may have no
# python3. objdump comes with the toolchain. Anything that cannot be read stops the build: the committed .so is replaced only after the check passes.
echo "Checking the glibc floor..."
FLOOR=$(sed -n 's/^GLIBC_FLOOR = (\([0-9]*\), *\([0-9]*\)).*/\1.\2/p' "$FT8_ROOT/tools/check_glibc_floor.py")
if [ -z "$FLOOR" ]; then
    echo "ERROR: cannot read GLIBC_FLOOR from tools/check_glibc_floor.py; the committed libft8.so is unchanged." >&2
    exit 1
fi
if ! SYMBOLS=$(objdump -T "$BUILD_DIR/libft8.so"); then
    echo "ERROR: objdump could not read the new libft8.so; the committed libft8.so is unchanged." >&2
    exit 1
fi
NEEDED=$(printf '%s\n' "$SYMBOLS" | grep -oE 'GLIBC_[0-9]+(\.[0-9]+)+' | sed 's/^GLIBC_//' | sort -uV | tail -n 1)
if [ -z "$NEEDED" ]; then
    echo "ERROR: found no GLIBC_ symbol version in the new libft8.so, so the floor cannot be checked; the committed libft8.so is unchanged." >&2
    exit 1
fi
if [ "$(printf '%s\n%s\n' "$FLOOR" "$NEEDED" | sort -V | tail -n 1)" != "$FLOOR" ]; then
    echo "ERROR: the new libft8.so needs GLIBC_$NEEDED, above the floor GLIBC_$FLOOR. Build with: wsl -d Debian. The committed libft8.so is unchanged." >&2
    exit 1
fi
echo "Highest glibc needed: GLIBC_$NEEDED (floor GLIBC_$FLOOR)"

echo "Copying to repo..."
cp "$BUILD_DIR/libft8.so" "$FT8_ROOT/src/OpenWSFZ.Ft8/Native/linux-x64/libft8.so"
echo "Linux build SUCCESS"
