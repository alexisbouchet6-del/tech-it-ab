#!/usr/bin/env bash
# Compile le moteur IA du Convertisseur (upscayl-bin.exe, Real-ESRGAN ncnn + Vulkan) pour Windows 64 bits,
# depuis Linux avec MinGW, à partir de sources épinglées par commit. Liaison statique : l'exe ne dépend que de
# DLL système Windows + vulkan-1.dll (installée par les pilotes graphiques Intel / AMD / NVIDIA).
# Usage : bash suite/Convertisseur/build-ia-engine.sh <dossier de sortie>
# Développé by alex.b
set -euo pipefail

OUT=${1:?usage : build-ia-engine.sh <dossier de sortie>}
mkdir -p "$OUT"; OUT=$(cd "$OUT" && pwd)
WORK=$(mktemp -d)
trap 'rm -rf "$WORK"' EXIT

# sources épinglées (aucune branche mobile)
UPSCAYL_COMMIT=0beb39028a0ddd83250e845b4c3333c0675e3b97
NCNN_COMMIT=6125c9f47cd14b589de0521350668cf9d3d37e3c
LIBWEBP_COMMIT=8ea81561d2fdd382da60f57958741a7c23a18eb6
GLSLANG_COMMIT=4afd69177258d0636f78d2c4efb823ab6382a187

fetch() {  # fetch <dossier> <url> <commit>
  mkdir -p "$1"
  git -C "$1" init -q
  git -C "$1" remote add origin "$2"
  git -C "$1" fetch -q --depth 1 origin "$3"
  git -C "$1" checkout -q FETCH_HEAD
  [ "$(git -C "$1" rev-parse HEAD)" = "$3" ] || { echo "commit inattendu pour $2" >&2; exit 1; }
}

SRC="$WORK/upscayl-ncnn"
fetch "$SRC" https://github.com/upscayl/upscayl-ncnn "$UPSCAYL_COMMIT"
fetch "$SRC/src/ncnn" https://github.com/Tencent/ncnn "$NCNN_COMMIT"
fetch "$SRC/src/libwebp" https://github.com/webmproject/libwebp "$LIBWEBP_COMMIT"
fetch "$SRC/src/ncnn/glslang" https://github.com/KhronosGroup/glslang "$GLSLANG_COMMIT"

# bibliothèque d'import vulkan-1.dll pour MinGW (liste des fonctions vk* du chargeur Vulkan)
VK="$WORK/vk"; mkdir -p "$VK/include"
cp -r /usr/include/vulkan "$VK/include/"
[ -d /usr/include/vk_video ] && cp -r /usr/include/vk_video "$VK/include/"
LOADERS=(/usr/lib/x86_64-linux-gnu/libvulkan.so.1*); LOADER=${LOADERS[0]}
[ -f "$LOADER" ] || { echo "libvulkan1 absente (apt install libvulkan-dev)" >&2; exit 1; }
{ echo "LIBRARY vulkan-1.dll"; echo "EXPORTS"; nm -D --defined-only "$LOADER" | awk '$2=="T" && $3 ~ /^vk/ {print $3}'; } > "$VK/vulkan-1.def"
x86_64-w64-mingw32-dlltool -d "$VK/vulkan-1.def" -l "$VK/libvulkan-1.a"

cat > "$WORK/mingw.cmake" <<'EOF'
set(CMAKE_SYSTEM_NAME Windows)
set(CMAKE_SYSTEM_PROCESSOR x86_64)
set(CMAKE_C_COMPILER x86_64-w64-mingw32-gcc-posix)
set(CMAKE_CXX_COMPILER x86_64-w64-mingw32-g++-posix)
set(CMAKE_RC_COMPILER x86_64-w64-mingw32-windres)
set(CMAKE_FIND_ROOT_PATH /usr/x86_64-w64-mingw32)
set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
EOF

GCCDIR=$(dirname "$(x86_64-w64-mingw32-g++-posix -print-libgcc-file-name)")
B="$WORK/build"
# -include cstdint : glslang épinglé antérieur à GCC 13 ; -municode : point d'entrée wmain (chemins Unicode)
# CMAKE_POLICY_VERSION_MINIMUM : CMake 4 (runners GitHub) refuse les cmake_minimum_required < 3.5 de ncnn/glslang
cmake -S "$SRC/src" -B "$B" -DCMAKE_TOOLCHAIN_FILE="$WORK/mingw.cmake" \
  -DCMAKE_POLICY_VERSION_MINIMUM=3.5 \
  -DVulkan_INCLUDE_DIR="$VK/include" -DVulkan_LIBRARY="$VK/libvulkan-1.a" \
  -DGLSLANGVALIDATOR_EXECUTABLE="$(command -v glslangValidator)" \
  -DCMAKE_CXX_FLAGS="-include cstdint" \
  -DCMAKE_EXE_LINKER_FLAGS="-static -static-libgcc -static-libstdc++" \
  -DCMAKE_INTERPROCEDURAL_OPTIMIZATION=OFF > "$WORK/cmake.log" 2>&1 || { tail -40 "$WORK/cmake.log"; exit 1; }
# -municode ajouté après la détection du compilateur (le programme de test de CMake n'a pas de wmain)
cmake "$B" -DCMAKE_EXE_LINKER_FLAGS="-static -static-libgcc -static-libstdc++ -municode" >> "$WORK/cmake.log" 2>&1 \
  || { tail -40 "$WORK/cmake.log"; exit 1; }
# OpenMP lié en statique (sinon libgomp-1.dll serait requise)
sed -i "s#$GCCDIR/libgomp.dll.a#$GCCDIR/libgomp.a#g" "$B/CMakeFiles/upscayl-bin.dir/linkLibs.rsp" 2>/dev/null || true
cmake --build "$B" -j"$(nproc)" > "$WORK/make.log" || { tail -40 "$WORK/make.log"; exit 1; }
if grep -q "libgomp.dll.a" "$B/CMakeFiles/upscayl-bin.dir/linkLibs.rsp"; then
  sed -i "s#$GCCDIR/libgomp.dll.a#$GCCDIR/libgomp.a#g" "$B/CMakeFiles/upscayl-bin.dir/linkLibs.rsp"
  rm -f "$B/upscayl-bin.exe"; cmake --build "$B" --target upscayl-bin > "$WORK/make2.log"
fi
x86_64-w64-mingw32-strip -o "$OUT/upscayl-bin.exe" "$B/upscayl-bin.exe"

# contrôle : seules des DLL système + vulkan-1.dll
DEPS=$(objdump -p "$OUT/upscayl-bin.exe" | awk '/DLL Name/ {print tolower($3)}' | sort -u | tr '\n' ' ')
echo "Dépendances : $DEPS"
for d in $DEPS; do
  case "$d" in vulkan-1.dll|kernel32.dll|msvcrt.dll|ole32.dll|oleaut32.dll|user32.dll|advapi32.dll|shell32.dll|shlwapi.dll|windowscodecs.dll) ;;
    *) echo "Dépendance inattendue : $d" >&2; exit 1 ;; esac
done
sha256sum "$OUT/upscayl-bin.exe"
echo "OK : $OUT/upscayl-bin.exe"
