# LibreChat auf BlueprintHub

LibreChat laeuft auf demselben Server unter `https://chat.blueprinthub.org`.
Der bisherige API-Reiter startet die OpenID-Anmeldung mit dem aktuell
angemeldeten BlueprintHub-Konto. Unter **KI & API-Schluessel** ist die
Kontozuordnung erklaert; dort bleiben auch die bisherigen Chats und
API-Einstellungen erreichbar. Es gibt keine automatische Datenmigration.

## Anmeldung und Schluessel

- Die Website stellt mit OpenIddict einen OpenID-Connect-Provider bereit.
  Es gibt ausschliesslich einen vertraulichen Client mit festem Callback,
  Authorization-Code-Flow und verpflichtendem PKCE.
- Die unveraenderliche numerische Konto-ID ist der OpenID-Subject.
- ID-Tokens gelten 10 Minuten, Modellzugriffs-Tokens weiterhin 15 Minuten.
  LibreChat muss die Anmeldung erneuern, bevor der Modellzugriff ablaeuft.
  `OPENID_REUSE_MAX_SESSION_AGE_MS=0` verhindert, dass die native
  Erneuerung stattdessen ein zwischengespeichertes Tokenpaar zurueckgibt.
  Refresh-Tokens bleiben sieben Tage gueltig; Ablaufpruefung und Freigabeliste
  bleiben aktiv. Nach der Umstellung LibreChat neu laden und gegebenenfalls
  erneut ueber BlueprintHub anmelden.
  Aeltere Website-Sitzungen ohne Konto-ID muessen sich fuer SSO erneut anmelden.
- Die LibreChat-Adminrolle folgt dem bestehenden Website-Administratorkonto
  `ADM`. Eine erste Anmeldung eines normalen Kontos verleiht keine dauerhafte
  Administratorrolle.
- Es werden keine echten E-Mail-Adressen eingefuehrt. LibreChat erhaelt einen
  technischen Alias `konto-ID@accounts.blueprinthub.invalid`; dieser ist nicht
  zustellbar und wird nicht als verifizierte Kontaktadresse ausgewiesen.
- Persoenliche Anbieter- und Tavily-Schluessel werden in LibreChats nativer
  Schluesselverwaltung gespeichert und sind dem verknuepften Konto zugeordnet.
  Die Speicherung erfolgt mit LibreChats serverseitiger Verschluesselung.
  Weder Website-Passwoerter noch der interne Qwen-Schluessel werden weitergereicht.
- LibreChat und Website haben getrennte Sitzungen. Auf gemeinsam genutzten
  Geraeten in beiden Anwendungen abmelden. Der Website-Reiter startet die
  Anmeldung erneut mit dem aktuellen Website-Konto.
- Auch die Datenspeicher sind getrennt: Vor dem Loeschen eines Website-Kontos
  bitte dessen LibreChat-Konto in LibreChat loeschen. Ein geloeschtes
  Website-Konto kann keine neuen SSO-Tokens beziehen oder das lokale Modell
  benutzen. Bestehende externe LibreChat-Sitzungen sind nicht automatisch
  durch eine Website-Abmeldung beendet.

## Lokales Qwen

LibreChat darf nicht den gemeinsamen llama.cpp-Schluessel an Benutzer ausgeben.
Stattdessen authentifiziert es Anfragen am Website-Modellproxy mit dem
persoenlichen OpenID-Access-Token. Der Proxy prueft Token, Client, bestehende
Konto-ID und die Freigabe. Mit `LokaleKi:AlleKonten: true`
(Produktion, seit 2026-11-27) darf jedes bestehende BlueprintHub-Konto die
Modelle nutzen; ohne diese Option gilt die `LokaleKi:Benutzer`-Freigabeliste.
Erst danach setzt er den internen Schluessel ein.

`OPENID_AUTO_REDIRECT=true` in `librechat.env` leitet die LibreChat-Anmeldeseite
direkt zu BlueprintHub weiter; wer dort schon angemeldet ist, landet ohne
Klick wieder in LibreChat. Das fruehere Fenster „AI API Chat“
(`/apichat`, `/apichat/umbenennen`) leitet auf LibreChat um; die
API-Einstellungen unter `/apichat/einstellungen` bleiben fuer die
KI-Funktionen in Notizen erhalten.

Nur `GET .../models` und `POST .../chat/completions` werden weitergeleitet.
Antworten bleiben streamingfaehig. Nicht freigeschaltete Konten koennen
weiterhin eigene externe API-Zugaenge in LibreChat verwenden.

Bei jedem neuen Chat ist **Qwen Zuhause** bereits ausgewaehlt.
Die Vorauswahl verwendet `modelSpecs.list[].default: true` und
`modelSpecs.prioritize: true`; `enforce: false` laesst die manuelle
Anbieterwahl zu. Externe Anbieter bleiben unter `addedEndpoints` erreichbar.
Nach einer Konfigurationsaenderung LibreChat neu starten und im Browser
neu laden. Bestehende Unterhaltungen und persoenliche Schluessel werden
dadurch nicht geaendert.

### Zwischen beiden Qwen-Modellen wechseln

In LibreChat sind **Qwen 3.5 122B** (neues Standardmodell) und
**Qwen 3.6 35B** (vorheriges Modell) getrennt auswaehlbar. Wegen des
gemeinsam genutzten RAMs und der einzigen Radeon VII ist jeweils nur
ein Modell geladen. Das gewuenschte Modell in LibreChat auswaehlen und
eine Nachricht absenden. Der freigeschaltete automatische Wechsel laedt es
bei Bedarf vor der Antwort. Das kann einige Minuten dauern; die Auswahl
allein ohne Absenden startet noch keinen Ladevorgang.
Der Serverdesktop **Qwen Modell wechseln** bleibt als manueller Bedienweg erhalten.

Ein laufender anderer Chat verhindert den Wechsel und wird nicht abgebrochen.
Nach dessen Ende die Anfrage erneut absenden. Nur die zwei festgelegten
Modell-IDs duerfen automatisch wechseln; unbekannte IDs werden abgewiesen.
Es wird nicht unter einem alten Namen mit dem neuen Modell geantwortet.
Bestehende Chats bleiben gespeichert. Die bisherigen
Kompatibilitaets-Aliase bedeuteten kein gleichzeitiges Laden beider Modelle.
Eine lokale Modellanfrage benoetigt keinen neuen persoenlichen API-Schluessel:
der vorhandene serverseitige Zugriff und die Website-Kontofreigabe gelten
weiter. Das ist unabhaengig von Tavily fuer Websuche.

LibreChat und die bisherigen Website-KI-Chats verwenden dieselbe
Linux-Wechselsperre. Eine laufende Antwort haelt diese bis zum vollstaendigen
Antwortende; der Modellmanager darf sie nicht unterbrechen. Waehrend des
Wechsels werden neue lokale Chat-Anfragen sichtbar mit HTTP 503 abgewiesen.
Unlesbare oder beschaedigte Wechselstatusdaten sperren ebenfalls neue Anfragen.
Externe KI-Anbieter sind von dieser lokalen Sperre nicht betroffen.
Die Aktivierung ist serverseitig ueber `BLUEPRINTHUB_AUTO_MODEL_SWITCH=1`
im Benutzer-systemd-Drop-in geschaltet. Ohne diese Freigabe bleibt der
manuelle Bedienweg bestehen. Die automatische Anforderung erfolgt vor
der Inferenzsperre, damit der Modellmanager seine exklusive Sperre bekommt.

## Websuche und Tavily

Die Websuche ist ein Werkzeug im Eingabefeld, kein eigener Anbieter-Reiter.
Im **+ / Werkzeuge**-Menue **Websuche / Web Search** einschalten.
Die Lupe beziehungsweise der Websuche-Chip wird standardmaessig angeheftet;
bereits gespeicherte persoenliche Pin-Einstellungen koennen davon abweichen.
Das Qwen-Preset blendet die Werkzeugleiste nicht aus.

Das Zahnrad **Konfigurieren / Configure** neben Websuche oeffnet die
persoenliche Schluesselverwaltung. Fuer **Search Provider: Tavily** und
**Scraper: Tavily Extract** wird derselbe Tavily-API-Schluessel verwendet;
ein Reranker-Schluessel ist bei **None** nicht erforderlich. Gespeicherte
Schluessel werden in Formularen nicht als Klartext zurueckgegeben.
Ein leeres oder maskiertes Feld bedeutet deshalb nicht, dass der Schluessel
geloescht wurde. **Revoke / Widerrufen** loescht dagegen die gespeicherten Werte.

Ein Modellwechsel benoetigt keinen neuen Tavily- oder lokalen Modellschluessel.
Die lokale Modell-Authentifizierung bleibt serverseitig; Tavily wird nur
fuer eingeschaltete Websuche verwendet. Eine verfuegbare Websuche garantiert
nicht, dass das Modell bei jeder Nachricht sucht. Fuer einen Test ausdruecklich
eine aktuelle Webrecherche mit Quellen verlangen.

## Einrichtung

Die Quellcodeaenderungen zuerst bereitstellen und die .NET-Abhaengigkeiten
mit `dotnet restore` aktualisieren. Die laufende Website nicht nebenbei
in ihren verwendeten Build-Ordner hinein kompilieren.

```bash
python3 deploy/librechat/einrichten.py vorbereiten --image registry.librechat.ai/librechat-ai/librechat:v0.8.8
python3 deploy/librechat/einrichten.py starten
python3 deploy/librechat/einrichten.py aktivieren
python3 deploy/librechat/einrichten.py routing
```

`starten` zieht die Images, wartet auf den Healthcheck und schreibt den
LibreChat-Image-Digest fuer folgende Starts fest. `aktivieren` startet die
Website kontrolliert neu; schlaegt deren Bereitschaftspruefung fehl, wird
der vorherige Aktivierungswert wiederhergestellt.
`routing` erweitert den vorhandenen Cloudflare-Tunnel und legt den
DNS-Eintrag an, ohne bestehende DNS-Eintraege zwangsweise zu ueberschreiben.
OpenID-Discovery wird im Hintergrund wiederholt, bis die Website bereit ist.
Die verwendete nicht-RC-Version v0.8.8 ist upstream als Prerelease gefuehrt;
das Image wird nach dem Herunterladen auf seinen unveraenderlichen Digest
festgelegt. Aktualisierungen bewusst einspielen und erneut testen.

Interne Ports sind ausschliesslich an Loopback gebunden:
LibreChat 3080, MongoDB 27018, Meilisearch 7701. CPU-Bindung wie bei der Website:
NUMA-Knoten 0; die vorhandene Modellkonfiguration auf dem anderen Knoten
verwendet CPUs 48-95. Das Qwen-3.5-122B-Modell benoetigt RAM beider Knoten;
die CPU-Affinitaet bleibt erhalten. Modellwechsel, Speicheraufteilung und
Rueckfall sind in [qwen122-betrieb.md](../server/qwen122-betrieb.md) beschrieben.
Docker startet die Container nach einem Serverneustart.
Der Kontext des Qwen-Endpunkts ist auf die tatsaechlich bereitgestellten
16.384 Tokens begrenzt, nicht auf den groesseren theoretischen Modellkontext.
Eine zusaetzliche RAG-Installation fuer Dokumenten-Vektorsuche ist nicht
Bestandteil dieser Einrichtung.

Private Konfiguration, mit Dateirechten 0600:

- `~/.config/blueprinthub/librechat.json`: Website-SSO-Konfiguration
- `~/.config/blueprinthub/librechat.env`: LibreChat- und Datenbankgeheimnisse
- `~/.config/blueprinthub/librechat-signatur.pem`: persistenter Signaturschluessel

Laufzeitdateien und Uploads:
`~/.local/share/blueprinthub/librechat/`.
MongoDB, Suchindex und Bilder verwenden benannte Docker-Volumes.
Keine Geheimnisse ins Repository aufnehmen und keine `.env`-Ausgaben teilen.

## Pruefen

Nur an einer isolierten Quellcodekopie ausfuehren:

```bash
dotnet build "Karteikarten WebApp/Karteikarten WebApp.csproj" -c Release
python3 deploy/librechat/pruefen.py "Karteikarten WebApp"
```

Der Test startet eine getrennte Instanz auf Loopback-Port 5081 mit temporaeren
Datenbanken, eigenen Testkonten und einem Mock-Modell. Er prueft Discovery,
Anmeldung, ReturnUrl-Schutz, PKCE-Codeaustausch, Replay-Schutz, Token-Refresh,
600/900-Sekunden-Laufzeiten bei Anmeldung und Refresh, Modellantwort nach
Refresh, Userinfo, Modellweiterleitung, Freigabeliste und geloeschte Konten.
Er verwendet keine produktiven Passwoerter oder Anbieter-Schluessel.

Die abgestimmte OpenID-Erneuerung laesst sich mit den vorbereiteten
`*.neu.cs`- und `*.vorher.cs`-Dateien ueber
`python3 deploy/librechat/openid_erneuerung_aktivieren.py` aktivieren.
`--nur-pruefen` baut und testet isoliert, ohne produktive Dienste zu aendern.
Die Aktivierung wartet laufende Antworten ab, sichert die privaten
Konfigurationsdateien und erstellt nur den LibreChat-API-Container neu.
Ein Benutzer-Browsertest nach frischer SSO-Anmeldung ist zusaetzlich noetig.

Betrieb:

```bash
docker compose --project-directory ~/.local/share/blueprinthub/librechat ps
docker compose --project-directory ~/.local/share/blueprinthub/librechat logs --tail 60 api
curl -fsS http://127.0.0.1:3080/api/config >/dev/null
```

## Sicherung und Wiederherstellung

Das bestehende verschluesselte USB-Vollbackup ruft `sichern.py` auf, sobald
LibreChat eingerichtet ist. Exportiert werden ein MongoDB-Archiv, ein
SQLite-Backup der OpenID-Datenbank, Uploads, Skills, Bilder und Laufzeit-YAML.
Die private Konfigurationssicherung erfasst zusaetzlich die `.env`, RSA-Datei
und JSON-Konfiguration. Der Suchindex ist kein Ersatz fuer die MongoDB-Daten.

Bei einer Wiederherstellung zuerst die private Konfiguration mit identischen
Verschluesselungsschluesseln und geschuetzten Dateirechten zurueckspielen.
**CREDS_KEY und CREDS_IV nicht neu erzeugen**, sonst lassen sich vorhandene
persoenliche API-Schluessel nicht mehr entschluesseln. MongoDB aus dem
Export mit `mongorestore --archive --gzip` wiederherstellen, die SQLite-Datei
und Dateien bei gestoppten Anwendungen zurueckspielen. Keine laufenden
MongoDB-Volume-Dateien als konsistentes Backup behandeln.

## Rueckfall

```bash
python3 deploy/librechat/einrichten.py deaktivieren
```

Dadurch wird der bisherige API-Chat wieder zum Hauptreiter. Alte Chats und
API-Profile werden durch die LibreChat-Einrichtung nicht geloescht.
Die neuen Docker-Volumes bleiben erhalten. Niemals `docker compose down -v`
verwenden, wenn diese Daten noch gebraucht werden.

## PC-Bruecke (MCP „Mein PC“)

Die KI kann auf dem eigenen PC eines Nutzers programmieren. Ablauf:
LibreChat → MCP `pc-bruecke` (`/internal/librechat/pc/mcp`, persoenliches
OpenID-Token) → `PcBrueckeVermittlung` → Long-Polling der Brücke
(`/pc-bruecke/api/abholen` / `ergebnis`, Schluessel `bhpc_…`, nur SHA-256 in
`PcBrueckeSchluessel`). Auftraege gehen nur an die Brücke desselben Kontos;
eine neu gestartete Brücke loest die alte ab.

- Nutzerseite: `/Konto/PcBruecke` (Download, Schluessel, Status).
- Programm: `PcBruecke/` (Windows/Linux, eigenstaendig). Bauen und
  bereitstellen: `deploy/pc-bruecke/bauen.sh` → `App_Data/pc-bruecke/`
  (nicht versioniert), Download unter `/pc-bruecke/download/{windows,linux}`.
- Lesen nur innerhalb des Arbeitsordners (auch Symlinks werden geprueft),
  Schreiben und Befehle nur nach Bestaetigung (j/n) oder Sitzungsfreigabe (s).
- `librechat.yaml`: `mcpSettings.allowedAddresses: 127.0.0.1:5000`;
  `interface.mcpServers.create: false`, damit Nutzer keine eigenen
  MCP-Ziele (z. B. 127.0.0.1:5000 mit gefaelschten Kopfzeilen) anlegen.
- Interne LibreChat-Aufrufe (Qwen und MCP) sind pro Zugriffstoken auf
  120/min begrenzt (`librechat-intern`), nicht mehr gemeinsam pro IP.
