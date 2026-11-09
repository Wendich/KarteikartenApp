# Umami auf diesem PC

Die Webapp zeigt unter `/statistik` eine serverseitig geschützte Übersicht **nur für den exakten angemeldeten Benutzernamen `ADM`**.
Andere Benutzer erhalten HTTP 403, Gäste müssen sich anmelden. Der Link wird nur ADM angezeigt.
Umami und PostgreSQL laufen getrennt von der SQLite-Datenbank. Es gibt keine öffentliche Umami-Freigabe und keinen iframe mit Zugangstoken.

## Einrichten

Voraussetzungen: Docker mit Compose, Python 3, freier lokaler Port 3000. Im Workspace als normaler Linux-Benutzer:

```bash
python3 deploy/umami/einrichten.py
```

Das Skript fragt bei fehlendem Docker-Zugriff über `sudo` im Terminal nach Administratorrechten.
Es erzeugt zufällige Passwörter außerhalb des Projekts in `~/.config/blueprinthub/` (Ordner 700, Dateien 600),
startet Umami 3.4.1 und PostgreSQL 15, ersetzt das Umami-Standardpasswort,
erstellt einen separaten nichtadministrativen Dienstbenutzer samt privater Website und schreibt `umami.json`.
Eine wiederholte Ausführung verwendet dieselben Zugangsdaten und Website-IDs. Keine existierende fremde Installation übernehmen.
Auch eine nach dem Admin-Passwortwechsel unterbrochene Einrichtung lässt sich erneut ausführen.
Umami 3.4.1 beantwortet die Abfrage eines noch nicht angelegten Dienstbenutzers mit HTTP 200 und JSON `null`;
das Skript erkennt dies und legt das Dienstkonto an, bevor es sich damit anmeldet.
Nur vorbereiten, ohne Docker zu starten oder die Erfassung zu aktivieren:

```bash
python3 deploy/umami/einrichten.py --vorbereiten
```

Danach die Webapp **unter demselben Linux-Benutzer** neu starten. `Program.cs` liest `~/.config/blueprinthub/umami.json`.
Umgebungsvariablen wie `Umami__Aktiv=false` haben Vorrang. Ohne vollständige Konfiguration gibt es keine Erfassung;
ADM sieht einen Einrichtungshinweis statt erfundener Nullwerte. Bei Umami-Ausfall meldet die Statistikseite HTTP 503.

Der Container-Port ist ausschließlich an `127.0.0.1:3000` gebunden. Caddy, DNS und Router müssen nicht geändert werden:
Die Webapp leitet ausschließlich validierte allgemeine Seitenaufrufe intern an Umami weiter und liest die Statistik serverseitig.
Der öffentliche Proxy bietet **keinen** Zugriff auf die übrige Umami-API.

## Daten auch außerhalb der Webapp ansehen

Auf diesem PC `http://127.0.0.1:3000` öffnen und mit Umami-Benutzer `admin` anmelden.
Das zufällige Passwort steht in `~/.config/blueprinthub/umami-einrichtung.json` im Feld `adminPasswort`.
Dies ist **nicht** das Passwort des Webapp-Kontos ADM. Linux-Administratoren können lokale Geheimnisse grundsätzlich lesen.
Für Fernzugriff einen SSH-Tunnel verwenden, nicht das Dashboard öffentlich freigeben:

```bash
ssh -L 3000:127.0.0.1:3000 DEIN-LINUX-BENUTZER@DEIN-SERVER
```

## Datenschutz und Grenzen

- Eigener kleiner Pageview-Client über Umamis `/api/send`-Schnittstelle, kein externer Trackingdienst, keine Statistik-Cookies und kein Statistik-LocalStorage.
- Nur explizit erlaubte allgemeine Seiten werden gezählt. Keine Notiz-/Karteninhalte, Benutzer-/Notiz-/Stapel-IDs,
  Bearbeitungsseiten, Kontoseiten, Freigabetokens, Suchbegriffe, URL-Querys, Fragmente, individuellen Seitentitel oder Referrer.
- Die um öffentliche Links erweiterte Website wird nicht rückwirkend ausgewertet. Messung beginnt nach Einrichtung und Aktivierung.
- Die vom vertrauenswürdigen Reverse Proxy ermittelte IP-Adresse und der User-Agent werden intern an das lokale Umami übergeben.
  Umami nutzt diese für pseudonyme Besucher-/Sitzungserkennung und Browser-/Gerätestatistiken. Keine Behauptung vollständiger Anonymität.
- Do Not Track (`1`) und Global Privacy Control werden respektiert; ADM wird nicht getrackt. Adblocker können die Messung verhindern.
- Besucherzahlen sind Schätzungen, keine Konten- oder Personenzählung. Im Webapp-Dashboard: 1/7/30/90 Tage, Aufrufe, Besucher, Besuche, Bereiche und Browser.
- Der datensparsame Client speichert auch Umamis Cache-/Besuchstoken nicht. Umami gruppiert Besuche dadurch anhand seiner stündlichen Ableitung; die Besuchszahl kann von der normalen Umami-Tracker-Sitzungszählung abweichen.
- Zugriffsrechte der Webapp und separate Umami-Anmeldung sind unabhängig. Keine öffentlichen Share-Links im Umami anlegen.
- Die verschlüsselte USB-App-Vollsicherung enthält nach einmaliger Einrichtung auch PostgreSQL,
  private Umami-Konfiguration und Zugangsdaten; fehlt ein Pflichtteil, scheitert der Lauf ausdrücklich.
  Einrichtung, separater Wiederherstellungsschlüssel und Rückspielen: [BACKUP.md](../../BACKUP.md).
  Aufbewahrung/Löschung im Betrieb gesondert festlegen.
  Vor öffentlicher Aktivierung Datenschutzhinweise und die für den konkreten Betrieb erforderliche Rechtsgrundlage prüfen.

## Betrieb

```bash
# Status und Logs (aus dem Workspace):
sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" -f deploy/umami/compose.yaml ps
sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" -f deploy/umami/compose.yaml logs --tail=100 umami
# Beenden; Datenbank-Volume bleibt erhalten:
sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" -f deploy/umami/compose.yaml down
# Vollständiges verschlüsseltes App-Backup einschließlich PostgreSQL erstellen:
./backup-usb.sh --voll
```

Kein `down -v` verwenden, wenn die Statistik erhalten bleiben soll.
`~/.config/blueprinthub/` ist im verschlüsselten Vollbackup enthalten: Dort liegen die
für diese Installation benötigten Zugangsdaten und Website-IDs. Den separaten
Wiederherstellungsschlüssel unabhängig vom Backup sicher aufbewahren.
Zum Deaktivieren `Umami:Aktiv` in der privaten Konfiguration auf `false` setzen oder `Umami__Aktiv=false` beim Appstart setzen.
Versionswechsel bewusst durchführen, Sicherung erstellen und Umamis Migrationshinweise beachten.

API/Deployment geprüft gegen [Umami 3.4.1](https://github.com/umami-software/umami/tree/v3.4.1),
insbesondere `src/app/api/{send,auth/login,websites}/` und das offizielle Docker-Compose-Beispiel. Umami: MIT, PostgreSQL: PostgreSQL License.
Der echte Dockerstart kann ohne lokale Administratorfreigabe nicht durch den Assistenten verifiziert werden.

## Validierung

```bash
dotnet build "Karteikarten WebApp/Karteikarten WebApp.csproj"
PYTHONDONTWRITEBYTECODE=1 python3 Tests/umami_setup_test.py
# Mit installiertem Playwright-Modul und Chromium, bei freien Ports 3000/5108:
node Tests/umami.browser.cjs
```

Der Browsertest startet eine isolierte App/SQLite-Datenbank und einen Umami-API-Testserver, prüft ADM gegen Gäste/andere Konten,
Erfassungsdaten, Datenschutzfilter, Größenlimit, DNT/GPC, Fehler und Geheimnisfreiheit. Anschließend beendet er beide Testserver.
Der Setup-Test prüft private Dateirechte, Standardpasswortwechsel, Dienstbenutzer, private Website und wiederholbare Einrichtung.
Diese Tests ersetzen keinen Betriebscheck des tatsächlichen Docker-Containers.
