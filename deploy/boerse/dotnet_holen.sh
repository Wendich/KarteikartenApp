#!/usr/bin/env bash
# Holt Microsofts eigene .NET-Laufzeit für die Rechenprogramme des Börsenspiels (Services/Boerse/BoersenTief.cs, RechenDotnet).
#
# Grund: Die Fassung aus den Ubuntu-Paketen stürzte am 27.12.2026 siebenmal mit „Internal CLR error (0x80131506)“ ab, meist kurz nach dem Start einer
# Rechnung. Mit der Fassung von Microsoft gab es bei 415 Starts keinen Absturz. Die Website selbst läuft weiter mit der Ubuntu-Fassung.
#
# Liegt neben dem System und braucht kein sudo. Ist die Version des Systems schon da, geschieht nichts. Laufende Rechnungen behalten ihre alte Fassung.
set -euo pipefail
ziel="${BLUEPRINTHUB_DOTNET:-$HOME/.local/share/blueprinthub/dotnet}"
version="$(dotnet --list-runtimes | awk '$1=="Microsoft.AspNetCore.App"{print $2}' | sort -V | tail -1)"
[[ "$version" =~ ^10\.0\.[0-9]+$ ]] || { echo "Rechen-.NET: unerwartete Version „$version“" >&2; exit 1; }
if [[ -x "$ziel/$version/dotnet" && "$(readlink "$ziel/aktuell" 2>/dev/null)" == "$version" ]]; then echo "Rechen-.NET $version ist da"; exit 0; fi
mkdir -p "$ziel"
tmp="$(mktemp -d "$ziel/.neu-XXXXXX")"
trap 'rm -rf "$tmp"' EXIT
curl -fsS -m 60 https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json -o "$tmp/releases.json"
read -r url summe < <(python3 -I - "$tmp/releases.json" "$version" <<'P'
import json, sys
for r in json.load(open(sys.argv[1]))["releases"]:
    a = r.get("aspnetcore-runtime") or {}
    if a.get("version") == sys.argv[2]:
        for f in a["files"]:
            if f["rid"] == "linux-x64" and f["name"] == "aspnetcore-runtime-linux-x64.tar.gz": print(f["url"], f["hash"])
P
) || true
[[ "${url:-}" == https://builds.dotnet.microsoft.com/* && -n "${summe:-}" ]] || { echo "Rechen-.NET: $version steht nicht in der Liste von Microsoft" >&2; exit 1; }
curl -fsS -m 300 "$url" -o "$tmp/laufzeit.tar.gz"
echo "$summe  $tmp/laufzeit.tar.gz" | sha512sum -c --quiet
mkdir "$tmp/fertig" && tar -xzf "$tmp/laufzeit.tar.gz" -C "$tmp/fertig"
"$tmp/fertig/dotnet" --list-runtimes | grep -q "Microsoft.AspNetCore.App $version "
rm -rf "${ziel:?}/$version" && mv "$tmp/fertig" "$ziel/$version"
ln -sfn "$version" "$ziel/aktuell.neu" && mv -T "$ziel/aktuell.neu" "$ziel/aktuell"
echo "Rechen-.NET $version geholt und geprüft"
