#!/usr/bin/env bash
# Prüft, ob der aktuelle Ausbaustand wirklich auf der Platte liegt und
# ob der Neubau ihn auch übernommen hat.
#
# Aufruf:
#   cd "/run/media/hussler/D-LIVE 13_7/Karteikarten App"
#   bash pruefen.sh

set -u
cd "$(dirname "$0")/Karteikarten WebApp" || exit 1

MARKER="AUSBAUSTAND 2026-10-24-A"

echo "Ordner: $(pwd)"
echo
echo "=== 1. Liegen die Quelldateien mit dem neuen Stand auf der Platte? ==="

pruefe_datei() {
    if [ ! -f "$1" ]; then
        printf '  FEHLT      %s\n' "$1"
        return 1
    fi
    if grep -q "$2" "$1" 2>/dev/null; then
        printf '  OK         %s\n' "$1"
        return 0
    fi
    printf '  VERALTET   %s  (erwartet: %s)\n' "$1" "$2"
    return 1
}

fehler=0
pruefe_datei "Models/Karte.cs"            "BildRueckseite"   || fehler=1
pruefe_datei "Services/BildSpeicher.cs"   "$MARKER"          || fehler=1
pruefe_datei "Data/DatenbankSchema.cs"    "$MARKER"          || fehler=1
pruefe_datei "Program.cs"                 "AUSBAUSTAND 2026-10-25-A" || fehler=1
pruefe_datei "Services/NotizText.cs"      "KartenErkennen"   || fehler=1
pruefe_datei "Models/Artikel.cs"          "ArtikelKategorie" || fehler=1
pruefe_datei "Pages/Lernen/Index.cshtml"  "lern-bereich"     || fehler=1
pruefe_datei "wwwroot/css/site.css"       "column-reverse"   || fehler=1
pruefe_datei "wwwroot/js/site.js"         "$MARKER"          || fehler=1

echo
if [ "$fehler" -ne 0 ]; then
    echo "ERGEBNIS: Die Quelldateien sind NICHT aktuell."
    echo "  -> Die Änderungen sind gar nicht erst auf dem Datenträger angekommen."
    echo "     Bitte diese Ausgabe zurückmelden; die Dateien werden dann direkt zum"
    echo "     Einfügen bereitgestellt. Ein Neubau hilft in diesem Fall nicht."
    exit 1
fi

echo "ERGEBNIS: Alle Quelldateien sind aktuell."
echo
echo "=== 2. Hat die Datenbank die Bild-Spalten? ==="
if command -v sqlite3 >/dev/null 2>&1; then
    sqlite3 karteikarten.db "PRAGMA table_info(Karten);" | awk -F'|' '{print "  Spalte: " $2}'
else
    echo "  (sqlite3 nicht installiert - wird beim Start automatisch ergänzt)"
fi

echo
echo "=== 3. Alten Baustand entfernen und sauber neu bauen ==="
echo "  Hintergrund: Auf Wechseldatenträgern (exFAT/NTFS) sind Zeitstempel"
echo "  ungenau. MSBuild hält die alte Programmdatei dann für aktuell und"
echo "  überspringt das Übersetzen - die App läuft mit altem Code weiter."
echo
rm -rf bin obj && echo "  bin/ und obj/ gelöscht."
echo
echo "Jetzt starten mit:"
echo "  cd \"$(pwd)\""
echo "  dotnet run --launch-profile http"
echo
echo "In der Startausgabe muss diese Zeile erscheinen:"
echo "  ### AUSBAUSTAND 2026-10-25-A ... ###"
