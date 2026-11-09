#!/usr/bin/env bash
set -euo pipefail

# Unprivileged, pinned Linux x86_64 installation. No system packages/services/HOME changes.
root="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")/../../.." && pwd)"
target="${1:-$root/Karteikarten WebApp/App_Data/openttd/server}"
[[ "$(uname -s)" == Linux && "$(uname -m)" == x86_64 ]] || {
    printf '%s\n' 'Dieses Paket benötigt Linux x86_64.' >&2; exit 1;
}
[[ ! -e "$target" ]] || {
    printf 'Ziel existiert bereits; wird nicht überschrieben: %s\n' "$target" >&2; exit 1;
}
mkdir -p -- "$(dirname -- "$target")"
stage="$(mktemp -d "$(dirname -- "$target")/.openttd-install-XXXXXXXX")"
trap 'rm -rf -- "$stage"' EXIT

download() {
    local name="$1" url="$2" hash="$3"
    if [[ -n "${OPENTTD_DOWNLOAD_CACHE:-}" && -f "$OPENTTD_DOWNLOAD_CACHE/$name" ]]; then
        cp -- "$OPENTTD_DOWNLOAD_CACHE/$name" "$stage/$name"
    else
        curl --fail --location --proto '=https' --tlsv1.2 --retry 2 \
            --output "$stage/$name" "$url"
    fi
    printf '%s  %s\n' "$hash" "$stage/$name" | sha256sum --check --status
}

download openttd-15.3-linux-generic-amd64.tar.xz \
    https://cdn.openttd.org/openttd-releases/15.3/openttd-15.3-linux-generic-amd64.tar.xz \
    f49eb25d61b00f8f4d332fee02b530ad75552d1efb8f2bb01e7ca5e6540fe059
download opengfx-7.1-all.zip \
    https://cdn.openttd.org/opengfx-releases/7.1/opengfx-7.1-all.zip \
    928fcf34efd0719a3560cbab6821d71ce686b6315e8825360fba87a7a94d7846

tar -xJf "$stage/openttd-15.3-linux-generic-amd64.tar.xz" -C "$stage"
python3 -c 'import sys,zipfile; z=zipfile.ZipFile(sys.argv[1]); z.extract("opengfx-7.1.tar", sys.argv[2])' \
    "$stage/opengfx-7.1-all.zip" "$stage"
package="$stage/openttd-15.3-linux-generic-amd64"
cp -- "$stage/opengfx-7.1.tar" "$package/baseset/opengfx-7.1.tar"
# Include the graphics GPL/readme visibly as well as unchanged in its original tar.
mkdir "$package/opengfx-licenses"
tar -xf "$stage/opengfx-7.1.tar" -C "$package/opengfx-licenses" \
    opengfx-7.1/license.txt opengfx-7.1/readme.txt
cp -- "$(dirname -- "${BASH_SOURCE[0]}")/README.md" "$package/SERVER-INSTALLATION.md"
mv -- "$package" "$target"
printf 'OpenTTD 15.3 installiert: %s/openttd\n' "$target"
printf '%s\n' 'GPL: COPYING.md; Grafiklizenz: opengfx-licenses/opengfx-7.1/license.txt'
