#!/usr/bin/env bash
# Baut die PC-Brücke für Windows und Linux und legt sie dort ab, wo die WebApp sie
# unter /pc-bruecke/download/{windows,linux} ausliefert (App_Data/pc-bruecke, nicht versioniert).
set -euo pipefail
projekt="$(cd "$(dirname "$0")/../.." && pwd)"
ziel="$projekt/Karteikarten WebApp/App_Data/pc-bruecke"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT
mkdir -p "$ziel"
for rid in win-x64 linux-x64; do
    dotnet publish "$projekt/PcBruecke/PcBruecke.csproj" -c Release -r "$rid" -o "$tmp/$rid" --nologo -v q
done
install -m 0644 "$tmp/win-x64/blueprinthub-pc-bruecke.exe" "$ziel/blueprinthub-pc-bruecke.exe"
install -m 0755 "$tmp/linux-x64/blueprinthub-pc-bruecke" "$ziel/blueprinthub-pc-bruecke"
cd "$ziel"
for f in blueprinthub-pc-bruecke.exe blueprinthub-pc-bruecke; do sha256sum "$f" > "$f.sha256"; done
ls -l "$ziel"
