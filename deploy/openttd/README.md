# OpenTTD 15.3 – selbstgehostete Browser-Engine

Gebaut wird der **offizielle Emscripten-Port** aus OpenTTD 15.3, kein Nachbau.
Die Engine läuft als Einzelspieler im Browser. Das umgebende HTML und die
Import-/Export-Oberfläche liegen bewusst außerhalb dieses Buildprojekts.

## Reproduzieren (Linux x86_64)

Voraussetzungen: Bash, Python 3, curl, tar, unzip, patch, Make, GCC/G++ mit C++20.
Kein Docker, sudo, globales SDK und keine Server-/Datenbankänderung erforderlich.

```bash
OPENTTD_BUILD_CACHE=/absoluter/pfad/ausserhalb/des/workspace \
JOBS=4 bash deploy/openttd/build.sh
```

Der Defaultcache liegt im ursprünglichen Copilot-Sessionordner; für andere
Rechner explizit `OPENTTD_BUILD_CACHE` setzen. Das Skript lädt gepinnte Quellen
mit SHA-256-Prüfung, CMake 3.31.6 und emsdk 3.1.57 (Commit
`229d83fc706e10a39d4948a804cbbf17225cdda0`). emsdk installiert das offizielle
SDK `523b29e1b99a61069a2fa9f9d3cc9be1c4c53d4d` und Node 16.20.0 ausschließlich
im Cache. Die Portdownloads sind zusätzlich durch Emscriptens SHA-512-Prüfungen
gesichert. Das Skript liefert die vollständigen Quellarchive mit aus.
Auch die SDK-/Node-Binärarchive werden vor Installation SHA-256-geprüft.
`SOURCE_DATE_EPOCH=1775315764` fixiert die eingebettete Buildzeit auf den
Upstream-Commitzeitpunkt. Für bitidentische Wiederholungen dieselbe
Hosttoolchain und denselben Cache-/Buildpfad verwenden.

OpenTTD-Tag: `15.3`, Git-Commit `14ec60f248547d4d062a1160f0fc26d742319888`.
Hosttools: `cmake -DOPTION_TOOLS_ONLY=ON -DCMAKE_BUILD_TYPE=Release`,
anschließend `cmake --build host --target tools -j 4`.
Ziel: `emcmake cmake -DHOST_BINARY_DIR=... -DCMAKE_BUILD_TYPE=Release
-DOPTION_USE_ASSERTS=OFF -DOPTION_SURVEY_KEY=`, anschließend
`cmake --build wasm --target openttd -j 4`. Die exakten ausführbaren Befehle
stehen in `build.sh`.

Die drei auszuliefernden Dateien heißen exakt:

* `/spiele/openttd/engine/openttd.js`
* `/spiele/openttd/engine/openttd.wasm`
* `/spiele/openttd/engine/openttd.data`

Das Upstream-HTML wird nicht ausgeliefert. Kein Schlüssel, kein Profil und keine
Datei aus der Produktivdatenbank wird in das Datenpaket aufgenommen.
OpenGFX **7.1** liegt im virtuellen FS unter `/baseset/opengfx-7.1`.
OpenSFX **1.0.3** liegt vollständig unter `/baseset/opensfx-1.0.3`.
Nur `english.lng` und `german.lng` werden vorab geladen.

## Embedding-Vertrag und Spielstände

Vor dem klassischen, nicht als Modul geladenen `openttd.js`-Script muss
`window.Module` gesetzt sein: `canvas`, `locateFile`, `onRuntimeInitialized`,
`printErr`, `setStatus`, `onAbort`. `locateFile` muss alle Dateinamen auf
`/spiele/openttd/engine/` abbilden. Die öffentliche Laufzeit-API enthält
explizit `Module.FS` und `Module.cwrap`.
Das fokussierbare Canvas muss die ID **`canvas`** tragen, da SDL diesen
Selektor auch intern verwendet; eine beliebige andere ID reicht nicht.

IDBFS mountet **`/home/web_user/.openttd`** in IndexedDB derselben Origin.
Spielstände: **`/home/web_user/.openttd/save/`**, Autosaves darunter
`autosave/`. Der native Laden-/Speichern-Dialog nutzt dieselben echten Dateien.
Binärimport: `FS.mkdirTree`, `FS.writeFile(path, Uint8Array)`.
Export: `FS.readFile(path)` liefert ein `Uint8Array`.
Nach Import/Löschung `FS.syncfs(false, callback)` abwarten; Export benötigt keine
UTF-8-Konvertierung. Während des Spiels **kein** erneutes `syncfs(true)` auslösen.
Der Engine-Build selbst implementiert keine zusätzliche Save-Headerprüfung.
Die Engine besitzt ihre native Versions-/Formatprüfung und kann keine neueren,
unbekannten Saveversionen oder fehlende NewGRF-Abhängigkeiten versprechen.
Verifiziert in `src/saveload/saveload.cpp:2808–2811`: `OTTX` ist LZMA,
`OTTZ` zlib, `OTTN` unkomprimiert; diese drei Formate sind unterstützt.
`OTTD` ist älteres LZO und in diesem offiziellen WASM-Port mangels LZO-Port
**nicht** unterstützt. Der Header allein beweist keine gültige Save-Datei.

Upstream ruft beim nativen Speichern `window.openttd_syncfs` auf. Dieser Hook
ist vorhanden. Optionale Bootstrap-/Warn-/Exit-Callbacks sind abgesichert.
`Module.onPersistenceError(error)` ist ein zusätzlicher optionaler Fehlerhook.
Die UI sollte ihn belegen und ihre eigenen `FS.syncfs`-Fehler behandeln.

**Ladefehler sind fail-closed:** Der ergänzende preRun-Hook wird wegen der
Emscripten-3.1.57-Reihenfolge zuletzt registriert und dadurch zuerst ausgeführt.
Schlägt die initiale IDBFS-Wiederherstellung fehl, werden `printErr`, `setStatus`
und `onAbort` informiert. Die Run-Dependency bleibt stehen, das Spiel startet
nicht, weitere Schreibsynchronisation ist gesperrt. Es wird niemals bewusst
ein leeres Ersatzprofil zurückgeschrieben.

Nur wenn nach erfolgreichem IDBFS-Laden **keine** Datei
`/home/web_user/.openttd/openttd.cfg` existiert, wird angelegt:

```ini
[misc]
language = german.lng
```

Sprache und sonstige Einstellungen einer bestehenden Konfiguration bleiben
unverändert. Die einzige gezielte Ausnahme ist die Survey-Teilnahme:

```ini
[network]
participate_survey = no
```

Der genaue Upstream-Schlüssel steht in
`src/table/settings/network_private_settings.ini` (`ask`, `no`, `yes`;
`PS_NO` in `src/settings_type.h`). Er liegt bei aktuellen Profilen in
`/home/web_user/.openttd/private.cfg`. `src/settings.cpp::LoadFromConfig`
liest ihn bei Profilen vor der Private-/Secrets-Aufteilung noch aus
`openttd.cfg`. Der Hook setzt daher nach erfolgreichem IDBFS-Laden **nur diesen
Schlüssel in beiden Dateien** auf `no`, auch bei vorhandenem `ask`/`yes`.
Andere Abschnitte, Werte und Zeilenenden bleiben erhalten. Es gibt keine
automatische Teilnahme und keinen Startdialog zur Datenerhebung.
`src/network/network_survey.cpp::Transmit` überträgt nur bei `PS_YES`.
Zusätzlich sperrt die umgebende CSP externe Verbindungen. Dies ist eine
Startkonfiguration, keine neue native API oder Änderung der Survey-Logik.

Browserdatenlöschung, Privatmodus und Speicherquoten bleiben Browsergrenzen;
wichtige `.sav`-Dateien regelmäßig separat exportieren.
Die umgebende Importoberfläche begrenzt Dateien ausdrücklich auf **128 MiB**.
Spielstände bleiben ausschließlich im IndexedDB-Speicher dieses Browsers
und dieser Origin, nicht im Benutzerkonto oder auf dem Appserver. Eine
exklusive Browser-Sperre erlaubt nur **einen aktiven Spieltab** derselben Origin
(`navigator.locks`); dadurch werden konkurrierende Profile-Schreibzugriffe
mehrerer Tabs verhindert.

## CSP, Speicher und Sound

`-sEXPORTED_RUNTIME_METHODS=['cwrap','FS']`, `-sDYNAMIC_EXECUTION=0`.
Kein JavaScript-`unsafe-eval` nötig. Die Spielseite benötigt
`script-src 'self' 'wasm-unsafe-eval'` und `connect-src 'self'` für WASM/Daten.
Initialer WASM-Heap: **32 MiB**, Wachstum aktiviert, Emscriptenstandardmaximum
**2 GiB**. Tatsächlich verfügbare Ressourcen sind geräteabhängig.

Die Startargumente sind `-mnull -ssdl -vsdl`: echte SDL2-Soundeffekte,
weiterhin **keine MIDI-Musik**. Das freie OpenSFX 1.0.3 wird vollständig
mitgeladen; kein externer Contentdownload und keine Original-TTD-Sounds.
OpenTTDs unveränderte Effektlautstärke ist für neue Profile 100 von 127,
`sound.click_beep = true`. Bestehende Benutzereinstellungen bleiben erhalten.
Der Soundtreiber ist für Einzelspieler und Raum-Mehrspieler-Clients identisch.

### Exakter Audiovertrag für die einbettende UI

Nach SDL-Soundinitialisierung ist `Module.openttdAudioContext` der **echte**
SDL2-AudioContext (vorher `null`). Kein Ersatzkontext, keine Oszillatoren und
kein Zugriff der UI auf Emscripten-Interna nötig.

```javascript
// Direkt aus dem Nutzer-Click aufrufen, ohne vorheriges await/Download:
try {
  const result = await Module.openttdSetAudioEnabled(true); // oder false
  // { enabled: true, muted: false, state: 'running' }
  // false: { enabled: false, muted: true, state: <Kontextzustand> }
} catch (error) {
  // Echter Error, z.B. code === 'blocked', state === 'suspended'.
  // Gewünschter Zustand wurde NICHT erreicht; UI nicht auf Erfolg umschalten.
}
```

**Resolve bedeutet: gewünschter Zustand erreicht.** Aktivieren löst nur nach
erfolgreichem Resume eines tatsächlich laufenden Kontexts auf. Fehler lehnen
das Promise mit einem `Error` ab: `error.code` ist `not-ready`, `unavailable`
oder `blocked`, `error.state` der Kontextzustand (vor Initialisierung
`unavailable`). Ein verweigertes bzw. länger als 1500 ms ausstehendes Resume
bleibt stumm und lehnt ab. Bei `blocked` einen weiteren expliziten
Aktivierungsklick anbieten. `onRuntimeInitialized` liegt vor Native-Main;
ein zu früher Aufruf lehnt mit `not-ready` ab und erzeugt keinen Ersatzkontext.

**Start immer stumm**, nicht im Profil gespeichert. Die native SDL-
Initialisierung setzt synchron ein GainNode-Gate mit Gain 0, bevor der erste
Audiocallback läuft. `false` setzt diesen Gain sofort auf 0, suspendiert aber
nicht den Kontext: SDLs automatische Browser-Resume-Hooks können den Ton
deshalb nicht versehentlich wieder einschalten. Ein später fertig werdendes
älteres Resume kann einen neueren Stummschaltauftrag nicht überholen.
Aktivieren nach dem asynchronen Engine-Download benötigt möglicherweise
einen neuen tatsächlichen Nutzerklick. Soundeffekte hängen weiterhin von
den nativen Soundeinstellungen und Browser-/Betriebssystemlautstärken ab.

OpenGFX ist frei; keine Originalgrafiken aus Transport Tycoon werden geliefert.
Die begrenzte gleich-originige Raum-WebSocket-Verbindung bleibt unverändert;
fremde Verbindungen und externe Contentdownloads bleiben gesperrt.

## Quellen, Lizenzen und Änderungen

Die ausgelieferte Übersicht ist **`/spiele/openttd/engine/LIZENZEN.txt`**.
Vollständige OpenTTD- und OpenGFX-Quellarchive, Runtime-/Bibliotheksquellen,
unveränderte Lizenztexte und alle lokalen Buildänderungen liegen unter
**`/spiele/openttd/engine/quellen/`**; `build.sh` enthält URLs und SHA-256-Werte.
Die lokalen Skripte und Patches sind zusätzlich als
**`/spiele/openttd/engine/quellen/integration-15.3.tar.gz`** gebündelt;
dadurch sind keine zusätzlichen StaticFile-MIME-Freigaben für `.sh`/`.patch`
nötig. In ein leeres Verzeichnis entpacken und `deploy/openttd/build.sh`
mit externem Cache ausführen.

* OpenTTD: https://github.com/OpenTTD/OpenTTD/tree/15.3 – GPL v2.
* OpenGFX: https://cdn.openttd.org/opengfx-releases/7.1/ – GPL v2;
  Originalquellen `opengfx-7.1-source.tar.xz`.
* OpenSFX: https://cdn.openttd.org/opensfx-releases/1.0.3/ – Sounds
  CC BY-SA 3.0 Unported; übrige Dateien GPL v2+ / CDDL 1.1 dual-lizenziert.
  Unverändertes komplettes Basisset `opensfx-1.0.3.tar`, bevorzugte Quellen
  `opensfx-1.0.3-source.tar.xz`, vollständige Lizenztexte
  `OpenSFX-LICENSE.txt`, Autoren-/Samplezuordnung `OpenSFX-README.txt` und
  `src/opensfx.sfo` im Quellarchiv. Keine Sounddatei wurde verändert.
  Download-ZIP SHA-256:
  `e0a218b7dd9438e701503b0f84c25a97c1c11b7c2f025323fb19d6db16ef3759`;
  Quellarchiv:
  `43cacb3ca2d86e5729d19c7fcf2533e1bb9c9a32a39f515cf6cbe665ec32635c`.
* Emscripten: https://github.com/emscripten-core/emscripten/tree/3.1.57 –
  MIT / University of Illinois NCSA, enthält die Laufzeit-/Systemquellen.
* SDL 2.28.4, zlib 1.2.13, libpng 1.6.39, XZ/liblzma 5.4.6:
  zugehörige Quellarchive und Lizenztexte liegen ebenfalls im Quellenverzeichnis.
  Eingebettete OpenTTD-Drittkomponenten einschließlich fmt und Fonts sind im
  vollständigen OpenTTD-Archiv mit ihren eigenen Lizenzhinweisen enthalten.

`browser.patch` ergänzt FS-Export, eval-freies Linking, deutsches Sprachpaket,
SDL-Soundstart und den synchronen Audiogate-Initialisierungshook.
`persistence-pre.js` ergänzt IDBFS-Schutz, optionale Callbackdefaults, neue
deutsche Profile und die gezielte Survey-Deaktivierung auch für Bestandsprofile.
Die Ergänzungen stehen unter GPL v2.
Der Build ändert keine OpenTTD-Simulations-/Savegame-Logik.
Da GitHub-Archive keine Gitmetadaten enthalten, erzeugt das Buildskript die
Upstream-Datei `.ottdrev` mit dem verifizierten Tag, Datum und Commit und
kennzeichnet den Quellstand ausdrücklich als geändert (`REV_MODIFIED=2`).

## Fokussierter echter Engine-Test

Mit vorhandenem Playwright (kein neues Testframework erforderlich):

```bash
NODE_PATH=/pfad/zu/bestehenden/node_modules \
node Tests/openttd_build_smoke.cjs
```

Der Test startet einen eigenen kurzlebigen Loopbackserver und Chromium
(`/usr/bin/chromium`, alternativ `CHROMIUM_PATH`), lädt die echten Artefakte
unter strikter CSP, erzeugt eine echte Welt und speichert über die native
Spielkonsole einen echten LZMA-Spielstand, exportiert/importiert ihn binär,
lädt ihn nach einem neuen Seitenstart nativ und speichert erneut. Außerdem
prüft er sichtbares
Canvasrendering, FS-/Sprach-/Grafikdateien,
binäre IDBFS-Persistenz über Reload, Erhalt vorhandener Konfiguration und den
gesperrten Start/Schreibzugriff nach simuliertem IndexedDB-Ladefehler.
Bei neuen Profilen und beim Reload bestehender `ask`-/`yes`-Profile prüft er
außerdem `participate_survey = no` in beiden Konfigurationsdateien sowie den
unveränderten Erhalt fremder Einstellungen und CRLF-Zeilenenden.
Er verwendet keine Produktivprofile und keine bestehenden Dienste.
Die konkret ausgelieferten Dateigrößen, SHA-256-Werte und der abgeschlossene
Prüfumfang stehen in `/spiele/openttd/engine/buildinfo.txt`.

### Verifizierbarer echter Audiotest

```bash
NODE_PATH=/pfad/zu/bestehenden/node_modules node Tests/openttd_audio.browser.cjs
TEST_BROWSER=firefox PLAYWRIGHT_BROWSERS_PATH=/pfad/zu/isolierten/browsern \
NODE_PATH=/pfad/zu/bestehenden/node_modules node Tests/openttd_audio.browser.cjs
```

Eigener temporärer Loopbackserver, echte Engine, neuer isolierter Browser-
Kontext, strikte CSP. Chromium verwendet ausdrücklich
`--autoplay-policy=document-user-activation-required`.
Der Test versucht das Resume zuerst aus einem Timer **ohne** Nutzeraktivierung.
Erst anschließend aktiviert er über einen echten Buttonklick, betätigt
OpenTTDs nativen Pause-Toolbarbutton (`SndClickBeep`, `SND_15_BEEP`) und misst
echte Nichtnull-PCM sowohl hinter dem SDL-Callback als auch mit einem
WebAudio-Analyser hinter dem Gain-Gate. Nach Stummschalten muss die native
Soundquelle weiter Nichtnull-Daten liefern, die Ausgabe aber exakt null sein;
erneutes Aktivieren muss wieder Nichtnull-Ausgabe liefern.
Kein Test-Soundgenerator, kein Proxy-Kontext und kein testweiser nativer Export.
Chromium und Firefox am 2026-11-04 erfolgreich; Peak jeweils 0,0330505371,
stumm 0. Das belegt digitale Ausgabe, nicht hörbare Lautsprecher am Endgerät.

### Native Konsole zuverlässig bedienen

Es gibt keinen exportierten JavaScript-Konsolenhelper; `Module.cwrap` allein
stellt keinen solchen Befehl bereit. Der Engine-Test verwendet echte Eingaben:

```javascript
await page.locator('canvas').click({ position: { x: 10, y: 100 } });
await page.keyboard.press('Backquote');
await page.waitForTimeout(500);
await page.keyboard.type('save engine-smoke', { delay: 50 });
await page.keyboard.press('Enter');
```

Die halbe Sekunde nach dem Öffnen ist wichtig: Ohne sie ging das erste Zeichen
verloren (`save` wurde zu `ave`). Im iframe dieselben Eingaben über den Frame
und dessen Canvas fokussieren; die Tastatur danach auf der Browserseite bedienen.
Wenn die Konsole schon offen ist, `Backquote` nicht erneut senden.
Weitere native Befehle sind `newgame`, `load <dateiname>` und `getseed`.
Nach einem weltwechselnden Befehl das Laden/Generieren abwarten; nach `save`
auf die tatsächliche Datei im FS und abgeschlossene Persistenz warten.

## UI-Regression und native Kompatibilitätsprüfung

Der separate UI-Regressionstest verwendet ein Stub-Dateisystem. Er benötigt
einen **isolierten Appserver** unter `http://127.0.0.1:5109` mit eigenem
Daten-/Konfigurationsverzeichnis; keinesfalls dafür einen Produktivdienst
stoppen oder dessen Datenbank verwenden. Gegen den bereits separat gestarteten
Testserver vom Workspace-Root aus:

```bash
TEST_URL=http://127.0.0.1:5109 \
NODE_PATH="$HOME/.copilot/session-state/8a2388e4-91ca-4c04-83e2-56246b173bd7/files/browser-tools/node_modules" \
node Tests/openttd.browser.cjs
```

Bei anderem Sessioncache `NODE_PATH` entsprechend anpassen. Geprüft werden
Gast-/Lazy-Start und CSP, binäre Dateioperationen/Persistenz, das 128-MiB-Limit,
Mehrtab-Sperre/serialisierte Synchronisation/Fehler sowie fehlende Engine-Dateien.
Diese Stub-Regression ersetzt nicht den echten Engine-Smoke-Test oben und
nicht die folgende tatsächliche Import-/Export-Prüfung in der eingebetteten
Spielseite.

### Echter UI-/Browser-/PC-Roundtrip

Gegen einen bereits separat gestarteten isolierten Appserver:

```bash
TEST_URL=http://127.0.0.1:5109 \
TEST_ARTIFACTS=/absoluter/pfad/ausserhalb/des/workspace/openttd-e2e \
NODE_PATH="$HOME/.copilot/session-state/8a2388e4-91ca-4c04-83e2-56246b173bd7/files/browser-tools/node_modules" \
OPENTTD_NATIVE=/isolierter/pfad/zu/openttd-15.3/openttd \
node Tests/openttd.integration.browser.cjs
```

`TEST_ARTIFACTS` muss auf ein separates Prüfverzeichnis außerhalb des Webroots
und außerhalb produktiver Daten zeigen. `OPENTTD_NATIVE` ist optional; mit
diesem Pfad wird zusätzlich das offizielle native OpenTTD 15.3 zur Prüfung der
erzeugten Spielstände verwendet. Bei anderen Sessionverzeichnissen `NODE_PATH`
anpassen. Den Test weder gegen einen Produktivdienst noch mit einer
Produktivdatenbank betreiben.

**Vom Parent am 2026-11-04 tatsächlich erfolgreich geprüft:** Weltgenerierung
über die native Spielkonsole, Export/Download über die echte UI, Reimport,
Browserreload, natives Laden und erneutes Speichern. Beide `.sav`-Dateien
bestanden zusätzlich das native OpenTTD-15.3-`-q` mit Savegameversion **362**.
Keine JavaScriptfehler und keine externen Requests aus dem Spielframe.
Damit ist die Browser-/PC-Kompatibilität für diesen echten Roundtrip
nachgewiesen; dies ist keine Zusage für beliebige Fremdspielstände/NewGRFs.
Die UI akzeptiert `OTTX`/`OTTZ`/`OTTN` und weist `OTTD`/LZO spezifisch ab.

Für eine zusätzliche plattformübergreifende Prüfung eines tatsächlich aus dem
Browser exportierten Spielstands kann ein separat bezogenes, geprüftes natives
OpenTTD 15.3 verwendet werden:

```bash
/isolierter/pfad/zu/openttd-15.3/openttd -q /absoluter/pfad/exportierter-spielstand.sav
```

Das native Programm und Prüfspielstände bleiben außerhalb des Workspace/
Webroots. Ein erfolgreicher Dateiinformationstest ist eine zusätzliche
Kompatibilitätsprüfung, kein Ersatz für natives Laden und Weiterspielen.
