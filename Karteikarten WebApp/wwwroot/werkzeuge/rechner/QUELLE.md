# Wissenschaftlicher Taschenrechner – Herkunft und Lizenz

Dieses Verzeichnis enthält den Taschenrechner des Werkzeuge-Reiters
(`/werkzeuge/rechner`). Der Code stammt aus einem fremden Open-Source-Projekt
und wurde für BlueprintHub angepasst.

## Quelle

| | |
| --- | --- |
| Projekt | Calc – Free Scientific & Graphing Calculator |
| Herkunft | https://github.com/Develifture/scientific-calculator |
| Übernommener Stand | Commit `f79fbd8a20fbc2e152867811500bfb63212ef5e9` vom 25.09.2026 |
| Lizenz | MIT – vollständiger Text in [LIZENZ-MIT.txt](./LIZENZ-MIT.txt) |

Die mitgelieferte Mathematikbibliothek `vendor/math.js` (math.js v13.2.3) steht
unter der Apache-2.0-Lizenz. Ihre Hinweise stehen in
[vendor/math.js.LICENSE.txt](./vendor/math.js.LICENSE.txt).

Die MIT-Lizenz verlangt, dass Urheberrechts- und Lizenzhinweis erhalten bleiben.
Beide Dateien müssen deshalb mit ausgeliefert werden und dürfen nicht
gelöscht werden.

## Angepasst gegenüber dem Original

* **Oberfläche auf Deutsch.** Tasten, Vorlesetexte, Reiter, Fehlermeldungen und
  Beschriftungen in `index.html`, `app.js`, `panels.js`, `tools.js`, `engine.js`
  und `graph.js`. Die Reiternamen sind zugleich die Schlüssel des `TABS`-Objekts
  in `panels.js`.
* **Eigene Kopfzeile entfernt.** Titel und Themenschalter des Originals fallen
  weg, weil die Seite schon eine Überschrift und einen Themenschalter hat.
* **Thema folgt der Webapp.** Beim Laden wird `karteikarten-theme` aus dem
  localStorage gelesen; danach meldet `wwwroot/js/werkzeuge.js` jede Umschaltung
  per `postMessage`.
* **Höhe wird gemeldet.** Der Rechner schickt seine Höhe an die einbettende
  Seite, damit der Rahmen keinen zweiten Scrollbalken braucht.
* **Kein Service Worker.** `sw.js` und seine Registrierung wurden entfernt, damit
  kein Zwischenspeicher veraltete Dateien der Webapp ausliefert.
* **Eigener Speicher-Namensraum.** Verlauf und Einstellungen liegen unter
  `rechner-…`, weil sich der Rechner den localStorage mit der übrigen Webapp
  teilt.
* **Verlauf leeren.** Zusätzliche Schaltfläche neben CSV und Kopieren.

## Wichtig bei Änderungen

`index.html` bringt eine eigene strikte Content-Security-Policy mit. Jedes
Inline-Skript darin ist über einen sha256-Hash freigegeben. Nach **jeder**
Änderung an einem Inline-Skript müssen die Hashes neu berechnet werden, sonst
blockiert der Browser das Skript und der Rechner bleibt leer:

```bash
python3 Tests/rechner_csp_hashes.py --setzen   # schreibt die Hashes
python3 Tests/rechner_csp_hashes.py            # prüft nur
```

Prüfung der gesamten Einbindung:

```bash
NODE_PATH=~/.copilot/session-state/<sitzung>/files/browser-tools/node_modules \
TEST_URL=http://127.0.0.1:5311 node Tests/rechner.browser.cjs
```

## Aktualisieren

1. Neuen Stand von GitHub holen und `src/` mit diesem Verzeichnis vergleichen.
2. Die oben genannten Anpassungen erneut einarbeiten – besonders die deutschen
   Texte und das Entfernen der Service-Worker-Registrierung.
3. `vendor/` nur zusammen mit `math.js.LICENSE.txt` austauschen.
4. CSP-Hashes neu setzen und den Browsertest laufen lassen.
