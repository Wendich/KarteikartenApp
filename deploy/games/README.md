# Webspiele

Die Spieleübersicht verwendet `Spiele/SpielKatalog.cs`; die zugehörigen Razor-Seiten liegen unter `Pages/Spiele`.

## Blockerino

- Upstream: [tokaa1/blockerino](https://github.com/tokaa1/blockerino), Commit `488544878d4f19e16fad043450c13e5070de4689`
- Lizenz: MIT; die Upstream-Lizenzdatei muss unter `wwwroot/spiele/blockerino/LICENSE.txt` mit ausgeliefert werden.
- Die Schriften Press Start 2P, Space Mono und Silkscreen haben eigene SIL-OFL-Hinweise; diese müssen ebenfalls mit ausgeliefert werden.
- Für den statischen Export muss `experiments.baseUrl` in `app.json` auf `/spiele/blockerino` zeigen. Gebaut wird mit `npx expo export --platform web --max-workers=2`.
- Die Pfadanpassung ist in `blockerino-baseurl.patch` festgehalten.
- Die Razor-Seite liefert `index.html` direkt unter `/spiele/blockerino` aus; so bleibt der URL-Pfad für den Expo-Router der App-Root.
- Der Inhalt aus `dist/` wird nach `Karteikarten WebApp/wwwroot/spiele/blockerino/` kopiert und von der Website statisch ausgeliefert.

## Scribble.rs

- Upstream: [scribble-rs/scribble.rs](https://github.com/scribble-rs/scribble.rs), Commit `1bda7ed8b880bb598dede5096c0e2f3f58abe0b8`
- Lizenz: BSD-3-Clause. Logo, Hintergrund und Favicon sind laut Upstream-README ausdrücklich ausgenommen; diese Dateien werden nicht mitgebaut. Die Startseite verwendet stattdessen eine Textüberschrift und einen CSS-Verlauf.
- Vor `scribble-brand.patch` aus den Upstream-Ressourcen entfernen: `background.png`, `favicon.svg`, `favicon_16.png`, `favicon_32.png`, `favicon_96.png`, `logo.png` und `logo.svg`.
- `scribble-resource.patch` begrenzt die parallelen Go-Buildjobs auf zwei; beide Patches lassen sich auf den angegebenen Commit anwenden.
- Der Container wird mit `deploy/games/compose.yml` gebaut. Er bindet ausschließlich an `127.0.0.1:8089`; die Website leitet `/spiele/scribble/` einschließlich WebSocket-Verbindungen per YARP weiter.
- Die Keyboard-Ressource verwendet einen kleingeschriebenen, neu benannten Pfad für Linux; ein Alias fängt bereits gespeicherte Browser-Weiterleitungen ab. Der Website-Canonicalizer bewahrt außerdem den Originalfall innerhalb dieses Spielpfads.
- Der gepinnte, bereits gepatchte Quellcode (ohne Markendateien) liegt unter `deploy/games/scribble-src/`. Neu bauen: `SCRIBBLE_SOURCE_DIR="$PWD/deploy/games/scribble-src" docker compose -f deploy/games/compose.yml up -d --build`.

Für Websiteänderungen zuerst `python3 deploy/librechat/gateway_aktivieren.py --nur-pruefen` ausführen und danach den abgesicherten Aktivierungsweg des Skripts verwenden.

## Brettspiele (lan-games)

- Upstream: [kbennett2000/lan-games](https://github.com/kbennett2000/lan-games), Commit `47da57fde05a28c23fedaecc1032300bfd25b967`
- Lizenz: MIT; der Lizenztext liegt unter `wwwroot/spiele/brettspiele-LICENSE.txt`.
- Der Quellcode liegt bereits gepatcht unter `deploy/games/brettspiele-src/` (ohne `.github`, `.claude`, `CLAUDE.md`, `docs`). `brettspiele-basepath.patch` setzt alle Client-Pfade (Assets, `/api`, Socket.io) auf `/spiele/brettspiele/` und aktiviert `trust proxy`, damit das Login-Limit pro Client-IP greift.
- YARP leitet `/spiele/brettspiele/` mit `PathRemovePrefix` an `127.0.0.1:8090` weiter; der Server selbst läuft weiter unter `/`.
- Geheimnis einmalig anlegen (nicht im Repo):
  `install -m 600 /dev/null ~/.config/blueprinthub/brettspiele.env && echo "JWT_SECRET=$(openssl rand -hex 48)" > ~/.config/blueprinthub/brettspiele.env`
- Bauen und starten: `SCRIBBLE_SOURCE_DIR="$PWD/deploy/games/scribble-src" docker compose -f deploy/games/compose.yml up -d --build brettspiele`
- Konten und Spielstände liegen im Docker-Volume `games_brettspiele-daten`.
