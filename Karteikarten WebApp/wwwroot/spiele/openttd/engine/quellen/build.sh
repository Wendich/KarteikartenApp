#!/usr/bin/env bash
# Linux x86_64; no root, Docker or globally installed SDK required.
set -euo pipefail
HERE="$(cd -- "$(dirname -- "$0")" && pwd)"
ROOT="$(cd -- "$HERE/../.." && pwd)"
CACHE="${OPENTTD_BUILD_CACHE:-/home/hussler/.copilot/session-state/8a2388e4-91ca-4c04-83e2-56246b173bd7/files/openttd-build}"
OUT="$ROOT/Karteikarten WebApp/wwwroot/spiele/openttd/engine"
JOBS="${JOBS:-4}"
# Upstream tag commit date; keeps __DATE__/__TIME__ in rev.cpp deterministic.
export SOURCE_DATE_EPOCH=1775315764
mkdir -p "$CACHE" "$OUT/quellen"
cd "$CACHE"
fetch() {
    local file="$1" digest="$2" url="$3"
    if [[ ! -f "$file" ]]; then curl --fail --location --retry 2 --max-time 300 --output "$file" "$url"; fi
    python3 -c 'import hashlib,sys; p,h=sys.argv[1:]; actual=hashlib.sha256(open(p,"rb").read()).hexdigest(); assert actual==h, (p,actual,h)' "$file" "$digest"
}
fetch openttd-15.3.tar.gz c8c54e3619d9ee347ac869b632500af4f6740b709a6a3a7cff508ca7d5cb6fb7 https://codeload.github.com/OpenTTD/OpenTTD/tar.gz/refs/tags/15.3
fetch cmake.tar.gz 5a1133ff103c71eb5120e2cc3de922733e7d8a26a98ae716397e8676adb367bf https://github.com/Kitware/CMake/releases/download/v3.31.6/cmake-3.31.6-linux-x86_64.tar.gz
fetch emsdk-3.1.57.tar.gz dda969f09cd1ad4f1cabcaae2b46529fcfe913c3e8ffb46c9988a06bfe1adb43 https://codeload.github.com/emscripten-core/emsdk/tar.gz/229d83fc706e10a39d4948a804cbbf17225cdda0
fetch sdk-binaries-3.1.57.tar.xz 5bc444132258d4404d396f2044a4a334064ad0f1022555cad5ec72804a98ba5a https://storage.googleapis.com/webassembly/emscripten-releases-builds/linux/523b29e1b99a61069a2fa9f9d3cc9be1c4c53d4d/wasm-binaries.tar.xz
fetch node-v16.20.0-linux-x64.tar.xz dff21020b555cc165a1ac36da7d4f6c810b35409c94e00afc51d5d370aae47ae https://storage.googleapis.com/webassembly/emscripten-releases-builds/deps/node-v16.20.0-linux-x64.tar.xz
fetch opengfx-7.1-all.zip 928fcf34efd0719a3560cbab6821d71ce686b6315e8825360fba87a7a94d7846 https://cdn.openttd.org/opengfx-releases/7.1/opengfx-7.1-all.zip
fetch opengfx-7.1-source.tar.xz 5322524ffd854cb65d1a4f156d84a3573c4156d08c3757aafd1b8fa3cda41f5a https://cdn.openttd.org/opengfx-releases/7.1/opengfx-7.1-source.tar.xz
fetch opensfx-1.0.3-all.zip e0a218b7dd9438e701503b0f84c25a97c1c11b7c2f025323fb19d6db16ef3759 https://cdn.openttd.org/opensfx-releases/1.0.3/opensfx-1.0.3-all.zip
fetch opensfx-1.0.3-source.tar.xz 43cacb3ca2d86e5729d19c7fcf2533e1bb9c9a32a39f515cf6cbe665ec32635c https://cdn.openttd.org/opensfx-releases/1.0.3/opensfx-1.0.3-source.tar.xz
fetch emscripten-3.1.57.tar.gz 6cbb3cfaf8b7baf82b7bed27e67dba9a668adf2e52dcbcfcd80bee64c284477e https://codeload.github.com/emscripten-core/emscripten/tar.gz/refs/tags/3.1.57
fetch sdl-2.28.4.zip 078183c0603cf59f4a97435284e347fff3ec615635d028cc19deea587ebff31d https://github.com/libsdl-org/SDL/archive/release-2.28.4.zip
fetch zlib-1.2.13.tar.gz 1525952a0a567581792613a9723333d7f8cc20b87a81f920fb8bc7e3f2251428 https://github.com/madler/zlib/archive/refs/tags/v1.2.13.tar.gz
fetch libpng-1.6.39.tar.gz af4fb7f260f839919e5958e5ab01a275d4fe436d45442a36ee62f73e5beb75ba https://storage.googleapis.com/webassembly/emscripten-ports/libpng-1.6.39.tar.gz
fetch xz-5.4.6.tar.xz b92d4e3a438affcf13362a1305cd9d94ed47ddda22e456a42791e630a5644f5c https://github.com/tukaani-project/xz/releases/download/v5.4.6/xz-5.4.6.tar.xz
if [[ ! -d cmake-3.31.6-linux-x86_64 ]]; then tar -xzf cmake.tar.gz; fi
if [[ ! -d emsdk ]]; then
    mkdir emsdk
    tar -xzf emsdk-3.1.57.tar.gz --strip-components=1 -C emsdk
fi
export PATH="$CACHE/cmake-3.31.6-linux-x86_64/bin:$PATH"
mkdir -p emsdk/downloads
if [[ ! -x emsdk/upstream/bin/clang ]]; then
    cp sdk-binaries-3.1.57.tar.xz emsdk/downloads/523b29e1b99a61069a2fa9f9d3cc9be1c4c53d4d-wasm-binaries.tar.xz
fi
if [[ ! -x emsdk/node/16.20.0_64bit/bin/node ]]; then
    cp node-v16.20.0-linux-x64.tar.xz emsdk/downloads/
fi
./emsdk/emsdk install 3.1.57
./emsdk/emsdk activate 3.1.57
source "$CACHE/emsdk/emsdk_env.sh"
# Re-extract only upstream-owned files; build output and SDK stay in cache.
tar -xzf openttd-15.3.tar.gz
patch --batch --fuzz=0 -d OpenTTD-15.3 -p1 -i "$HERE/browser.patch"
python3 - "$HERE" "$CACHE" <<'PY'
from pathlib import Path
import sys
here, cache = map(Path, sys.argv[1:])
pre = cache / "OpenTTD-15.3/os/emscripten/pre.js"
# Emscripten 3.1.57 runs preRun callbacks in reverse registration order.
# Register the supplement last so its syncfs guard runs before upstream.
pre.write_text("Module.arguments = Module.arguments || [];\nModule.preRun = Module.preRun || [];\n" + pre.read_text() + "\n" + (here / "persistence-pre.js").read_text())
# GitHub's archive has no .git or .ottdrev. Preserve verified tag metadata,
# explicitly marking these integration sources as modified (REV_MODIFIED=2).
(cache / "OpenTTD-15.3/.ottdrev").write_text("15.3\t20260404\t2\t14ec60f248547d4d062a1160f0fc26d742319888\t1\t1\n")
PY
cp OpenTTD-15.3/os/emscripten/ports/liblzma.py emsdk/upstream/emscripten/tools/ports/contrib/liblzma.py
cmake -S OpenTTD-15.3 -B host -DOPTION_TOOLS_ONLY=ON -DCMAKE_BUILD_TYPE=Release
cmake --build host --target tools -j "$JOBS"
mkdir -p wasm/baseset
unzip -o opengfx-7.1-all.zip
tar -xf opengfx-7.1.tar -C wasm/baseset
unzip -o opensfx-1.0.3-all.zip
python3 -c 'import hashlib; assert hashlib.sha256(open("opensfx-1.0.3.tar","rb").read()).hexdigest() == "531a243c5f0742e34d53704263302bbb847a3dc1e618831097ee940088b7b879"'
tar -xf opensfx-1.0.3.tar -C wasm/baseset
emcmake cmake -S OpenTTD-15.3 -B wasm \
    -DHOST_BINARY_DIR="$CACHE/host" -DCMAKE_BUILD_TYPE=Release \
    -DOPTION_USE_ASSERTS=OFF -DOPTION_SURVEY_KEY=
# CMake does not track --pre-js/preloaded asset contents as link dependencies.
# Force relinking after regenerating them, including on incremental rebuilds.
cmake -E rm -f "$CACHE/wasm/openttd.html"
cmake --build wasm --target openttd -j "$JOBS"
for file in openttd.js openttd.wasm openttd.data; do install -m 644 "wasm/$file" "$OUT/$file"; done
# Complete preferred source form for upstream, modifications and shipped graphics.
cp openttd-15.3.tar.gz opengfx-7.1-source.tar.xz emscripten-3.1.57.tar.gz \
    opensfx-1.0.3.tar opensfx-1.0.3-source.tar.xz \
    emsdk-3.1.57.tar.gz sdl-2.28.4.zip zlib-1.2.13.tar.gz libpng-1.6.39.tar.gz xz-5.4.6.tar.xz "$OUT/quellen/"
cp "$HERE/build.sh" "$HERE/browser.patch" "$HERE/persistence-pre.js" "$HERE/README.md" "$OUT/quellen/"
cp OpenTTD-15.3/COPYING.md "$OUT/quellen/OpenTTD-COPYING.txt"
cp wasm/baseset/opengfx-7.1/license.txt "$OUT/quellen/OpenGFX-LICENSE.txt"
cp wasm/baseset/opensfx-1.0.3/license.txt "$OUT/quellen/OpenSFX-LICENSE.txt"
cp wasm/baseset/opensfx-1.0.3/readme.txt "$OUT/quellen/OpenSFX-README.txt"
cp emsdk/upstream/emscripten/LICENSE "$OUT/quellen/Emscripten-LICENSE.txt"
cp emsdk/upstream/emscripten/cache/ports/sdl2/SDL-release-2.28.4/LICENSE.txt "$OUT/quellen/SDL-LICENSE.txt"
cp emsdk/upstream/emscripten/cache/ports/zlib/zlib-1.2.13/LICENSE "$OUT/quellen/zlib-LICENSE.txt"
cp emsdk/upstream/emscripten/cache/ports/libpng/libpng-1.6.39/LICENSE "$OUT/quellen/libpng-LICENSE.txt"
cp emsdk/upstream/emscripten/cache/ports/contrib.liblzma/xz-5.4.6/COPYING "$OUT/quellen/xz-COPYING.txt"
cp emsdk/upstream/emscripten/system/lib/libcxx/LICENSE.TXT "$OUT/quellen/LLVM-libcxx-LICENSE.txt"
cp emsdk/upstream/emscripten/system/lib/libcxxabi/LICENSE.TXT "$OUT/quellen/LLVM-libcxxabi-LICENSE.txt"
# Also provide scripts/patches as a standard downloadable archive: no extra
# StaticFile MIME mapping for .sh or .patch is required by the embedding app.
tar --sort=name --mtime="@1775315764" --owner=0 --group=0 --numeric-owner \
    -czf "$OUT/quellen/integration-15.3.tar.gz" -C "$ROOT" \
    deploy/openttd/build.sh deploy/openttd/browser.patch \
    deploy/openttd/persistence-pre.js deploy/openttd/README.md
# Regenerate the downloadable manifest after copying integration sources.
# Paths are relative to the engine directory; exclude the manifest itself.
python3 - "$OUT" <<'PY'
from pathlib import Path
import hashlib
import re
import sys
out = Path(sys.argv[1])
# Keep the shipped descriptive build record accurate after every relink,
# including revisions that regenerate native version/EM_ASM metadata.
record = out / "buildinfo.txt"
if record.exists():
    text = record.read_text()
    sizes = {}
    for name in ("openttd.js", "openttd.wasm", "openttd.data"):
        artifact = out / name
        sizes[name] = artifact.stat().st_size
        digest = hashlib.sha256(artifact.read_bytes()).hexdigest()
        text = re.sub(r"^" + re.escape(name) + r"\s+\d+\s+[0-9a-f]{64}$",
                      f"{name:<17}{sizes[name]:<12}{digest}", text, flags=re.M)
    text = re.sub(r"Mehrgröße Datenpaket:.*",
                  f"Mehrgröße Datenpaket: {sizes['openttd.data'] - 8121125} Bytes; "
                  f"JS +{sizes['openttd.js'] - 258243} Bytes; "
                  f"WASM +{sizes['openttd.wasm'] - 10315322} Bytes.", text)
    record.write_text(text)
files = sorted([*out.glob("openttd.*"), *out.joinpath("quellen").iterdir()])
lines = [
    hashlib.sha256(p.read_bytes()).hexdigest() + "  " + p.relative_to(out).as_posix()
    for p in files if p.is_file() and p.name != "SHA256SUMS.txt"
]
(out / "quellen/SHA256SUMS.txt").write_text("\n".join(lines) + "\n")
PY
sha256sum "$OUT"/openttd.* "$OUT/quellen/"*
