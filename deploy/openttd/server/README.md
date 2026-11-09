# Temporäre native OpenTTD-Räume (15.3)

## Installation ohne root

Linux x86_64; `bash`, `curl`, `tar`, `xz`, `sha256sum`, `python3` benötigt.
Vom Workspace aus:

```sh
bash deploy/openttd/server/install.sh
```

Default: `Karteikarten WebApp/App_Data/openttd/server/openttd`.
Optional erstes Argument: anderer **noch nicht existierender** Installationsordner.
Keine Paketinstallation, Dienste, HOME-Konfiguration oder privilegierten Änderungen.
Der Installer prüft feste SHA-256-Werte und bricht bei vorhandenen Zielen ab.
`OPENTTD_DOWNLOAD_CACHE` darf einen lokalen Cache mit den beiden Originalarchiven
enthalten; auch Cache-Dateien werden vollständig gegen die festen Hashes geprüft.
Ein falscher Hash führt zum Abbruch, nicht zu einem alternativen Download.

Unveränderte offizielle Pakete:

* https://cdn.openttd.org/openttd-releases/15.3/openttd-15.3-linux-generic-amd64.tar.xz
  SHA256 `f49eb25d61b00f8f4d332fee02b530ad75552d1efb8f2bb01e7ca5e6540fe059`
* https://cdn.openttd.org/opengfx-releases/7.1/opengfx-7.1-all.zip
  SHA256 `928fcf34efd0719a3560cbab6821d71ce686b6315e8825360fba87a7a94d7846`

OpenTTD und OpenGFX stehen unter GPL v2. Original-Lizenz-/README-Dateien bleiben
unverändert im Paket (OpenTTD `COPYING.md`, OpenGFX im originalen Basisset-Tar
und zusätzlich unter `opengfx-licenses/`).
Korrespondierende offizielle Quellen, Build-Anleitungen und Lizenzhinweise:

* https://cdn.openttd.org/openttd-releases/15.3/openttd-15.3-source.tar.xz
* https://github.com/OpenTTD/OpenTTD/tree/15.3 (README, COMPILING)
* https://cdn.openttd.org/opengfx-releases/7.1/opengfx-7.1-source.tar.xz

Bei Weitergabe eines Binärpakets GPL-Pflichten beachten, insbesondere den
korrespondierenden Quellcode mitliefern oder ein GPL-konformes Angebot machen;
ein Quellenlink allein ersetzt diese Verpflichtung nicht.

## Program.cs: exakte Einbindung (durch den aufrufenden Agenten)

```csharp
using Karteikarten_WebApp.Spiele.OpenTtd;

builder.Services.Configure<OpenTtdOptionen>(
    builder.Configuration.GetSection(OpenTtdOptionen.Abschnitt));
builder.Services.AddSingleton<OpenTtdRaumManager>();
builder.Services.AddHostedService<OpenTtdRaumManager>(
    sp => sp.GetRequiredService<OpenTtdRaumManager>());
// Im vorhandenen AddRateLimiter konfigurieren:
// "openttd-erstellen": 5/min pro Remote-IP, QueueLimit = 0.
// Die bestehende Policy "spiel" schützt GETs und WS-Handshakes.

// Hinter vertrauenswürdig konfigurierten ForwardedHeaders (falls Proxy vorhanden):
app.UseWebSockets(); // vor der Ausführung der Endpunkte
app.MapOpenTtdEndpunkte();
```

Optional: `OpenTtd:InstalledNativeBinary` (absolut oder relativ zum ContentRoot).
Kein Schlüssel/Token notwendig. Keine Ports müssen nach außen geöffnet werden.
Origin-Prüfung verlangt exakt `Request.Scheme://Request.Host`; unbekannte,
fehlende oder fremde Origins führen zu 403. Bei Reverse-Proxies muss die App
das tatsächliche externe Scheme/Host über **vertrauenswürdige** ForwardedHeaders
kennen; keine pauschale Vertrauensfreigabe beliebiger Proxies konfigurieren.

## Vertrag und Grenzen

* Alle vier Routen sind `AllowAnonymous`, öffentliches Einladen über sechsstellige
  kryptografisch zufällige Codes (keine Zugangskontrolle/Geheimnisse).
* `GET /spiele/openttd/raeume`: `verfuegbar`, `hinweis`, `maxRaeume:3`, `raeume`.
* `POST /spiele/openttd/raeume`: ohne Daten oder `{}`; 201 mit RoomDTO und Location.
  Exakter Same-Origin-Header erforderlich, höchstens 1024 Bytes, ein vorhandener
  Body muss JSON sein. Keine Nutzerdaten werden gebunden, keine Dateiuploads.
* `GET /spiele/openttd/raeume/{code}`: RoomDTO, 404 bei unbekannt/entfernt,
  410 für einen bekannten gerade abgestürzten Prozess (bis Cleanup).
* RoomDTO: `code`, `name`, `verbindungen`, `erstelltAm`.
  **Verbindungen sind Sockets, nicht Spieler**; OpenTTD kann zusätzliche
  Query-Verbindungen öffnen.
* `GET /spiele/openttd/raeume/{code}/socket`: ausschließlich binärer WS zu genau
  diesem Raum/Loopback-Port. Subprotokoll `binary`, wenn angeboten.
  Maximal 32 gleichzeitige Verbindungen/Raum; 1 MiB pro Nachricht, auch über
  Fragmente kumuliert. Streaming mit 16-KiB-Puffer und Backpressure, keine
  unbegrenzte Nachrichtensammlung. Text: 1003; übergroß: 1009; native
  Verbindungsfehler: 1011; Raumende: 1001; reguläres Ende: 1000.
* Maximal drei native Prozesse, parallele Anlage wird mit 429 abgewiesen.
  Volle Kapazität: 409; fehlende/fehlerhafte Installation/Starttimeout: 503.
  Einzelne Prozesse brauchen bis zu 40 Sekunden bis zur Startbereitschaft.
* Server: `-D127.0.0.1:<Port> -x -X -c <eigene raum.cfg>`, kein Fork,
  private zufällige temp-Verzeichnisse (0700), keine globale OpenTTD-Konfiguration.
  Eigener `on_dedicated.scr`-Marker belegt erfolgreichen nativen Listen-Start,
  danach TCP-Probe ausschließlich am eigenen Port.
* 256×256, 1950, keine KI, keine NewGRFs/externen Downloads, keine Registrierung/
  Relay-Nutzung, Survey `no`. Leere Spiele pausieren (`min_active_clients=1`).
* Nach zehn Minuten ohne beobachtete WS-Verbindungen: Prozess beenden und
  ausschließlich das selbst erzeugte Raumverzeichnis löschen (Sweep alle 5 s).
  Timer beginnt nach erfolgreicher Erstellung und erneut nach letztem Disconnect.
  Serverabstürze werden protokolliert und entfernt; keine Erfolgssimulation.
* App-Shutdown: alle Räume parallel per `quit`, nach 3 s gezielter eigener
  Prozessbaum-Kill, maximal 2 s Exit-Wartezeit, 1 s IO-Drain.
  Keine `pkill`-/`killall`-Operationen.
* In-Memory/Single-App-Instanz; keine DB/Persistenz oder Wiederaufnahme nach
  App-Neustart. Bei hartem OS-Abbruch können temporäre Dateien/Prozesse übrig
  bleiben: keine fremden oder historischen Verzeichnisse automatisch löschen.
* Spielstände **vor Verlassen im OpenTTD-Client lokal speichern**, anschließend
  bestehenden Browser-.sav-Export verwenden. Kein Server-Spielstandupload und
  kein Serverexport-Endpunkt.

Konfigurationsnamen/Tags geprüft im offiziellen 15.3-Quellcode:
`src/table/settings/{network_settings,network_private_settings,network_secrets_settings,
world_settings,difficulty_settings,script_settings,gui_settings}.ini`,
`src/settings.cpp` (private.cfg), `src/fileio.cpp` (`-X`, config-spezifische Pfade),
`src/network/network.cpp` (Listen-Erfolg vor on_dedicated.scr).

## Fokussierter Test

```sh
dotnet build "Karteikarten WebApp/Karteikarten WebApp.csproj"
dotnet run --project Tests/openttd_server/OpenttdServer.Tests.csproj -- \
  "$PWD/Karteikarten WebApp/App_Data/openttd/server/openttd"
```

Dieser eigenständige Konsolen-Regressionscheck nutzt das bestehende Testmuster,
keine neue Testbibliothek und keine Produktiv-DB. Er startet nur seine eigenen
Server und beendet genau diese wieder. Zwei echte Browser-Spieler werden separat
im Browser-/Engine-Integrationstest geprüft.

Der tatsächliche Zwei-Client-Test läuft mit `Tests/openttd.multiplayer.browser.cjs`.
Er benötigt `TEST_URL` zur isolierten App, ein separates `TEST_ARTIFACTS`-Verzeichnis
und die vorhandene Playwright-Installation über `NODE_PATH`. Mit `TEST_BROWSER=firefox`
wird Firefox statt Chromium geprüft. Beide Browserprofile treten demselben echten
Raum bei und exportieren jeweils die gemeinsame Welt als native `.sav`-Datei.
Der Enginevertrag verwendet `Module.openttdRoomWebSocketUrl` mit der festen
Same-Origin-Raumroute und `Module.arguments = ['-n', '127.0.0.1:3979']`.
Die Oberfläche setzt `client_name` vor dem nativen Spielstart in der lokalen
Konfiguration; der Spielername steht nur im URL-Fragment, nicht im Einladungslink.
