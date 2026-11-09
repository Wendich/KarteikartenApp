# Farbspiel (UNO-Art)

Umsetzung der Regeln und der Raumlogik von **thjaed/online-uno-match** (https://github.com/thjaed/online-uno-match, Stand `cd6419e`, 29.04.2026) in C#.
Lizenz des Originals laut `LICENSE`: **GNU General Public License v3.0** (siehe `LICENSE`). In der `package.json` des Originals steht dagegen `"license": "ISC"`,
vermutlich der Standardwert von `npm init`. Die Klärung beim Autor ist offen; bis dahin gilt die strengere GPL-3.0.

Der Code ist eine **Neuumsetzung**, keine Kopie: Server (TypeScript, socket.io) → ASP.NET Core SignalR, Client (drei Seiten) → eine Seite
(`Pages/Spiele/Uno/`, `wwwroot/spiele/uno/`). Die Kartenbilder des Originals werden **nicht** verwendet, die Karten werden per CSS gezeichnet.

## Was übernommen wurde
- Deck mit 108 Karten, Startkarten, Stapeln von +2/+4, UNO-Ruf mit Strafe (`src/server/game.ts`, `deck.ts`).
- Raumcodes mit 6 Ziffern, bis zu 10 Spieler, Bots, Wiederverbinden nach kurzer Trennung (`src/server/server.ts`, `roomManager.ts`).

## Was anders ist (Fehler und Lücken des Originals behoben)
- Spielernamen werden nur als Text ausgegeben (Original: `innerHTML`, Skript-Einschleusung möglich).
- Richtungswechsel zu zweit wirkt wie Aussetzen; Startkarte ist immer eine Zahl oder ein einfacher Joker.
- Bots werden auch zu Spielbeginn angestoßen; der Zug eines Spielers, der geht, wird sauber weitergegeben, seine Karten kommen zurück ins Deck.
- Bot-Strategie ist austauschbar (`UnoBots.cs`) und kennt drei Stufen; Bots sehen keine fremden Hände.
- Nur der Gastgeber startet das Spiel und verwaltet Bots; Zeitlimit von 60 Sekunden pro Zug; Räume pro Besitzer und insgesamt begrenzt; leere Räume werden aufgeräumt.
- Auf eine Ziehstrafe darf jede +2 oder +4 gelegt werden (auch +2 auf +4, unabhängig von der Farbe).
- Ohne eigene +2/+4 wird eine Ziehstrafe sofort beim Zugbeginn automatisch gezogen; der betroffene Spieler setzt aus. Mit Konterkarte bleibt die Wahl zwischen Stapeln und „Ziehen“. Auch die letzte Karte einer Partie löst ihre Ziehstrafe aus.
- Eine freiwillig gezogene Karte darf sofort gelegt werden, wenn sie passt; sonst oder nach „Passen“ ist der Nächste dran (im Original endete der Zug mit dem Ziehen).
- Räume erhalten automatisch den Namen `Farbspiel-Tisch-{Code}`; Name und sechsstelliger Einladungscode bleiben beim Wiederverbinden erhalten und werden im Warteraum und im Spiel angezeigt.

## Regressionstests
Vom Workspace-Hauptordner aus: `dotnet run --project Tests/Spiele.Regression/Spiele.Regression.csproj`.
Prüft automatische und gestapelte Ziehstrafen, letzte Karten, Spielrichtung, Nachmischen, sofortiges Legen nach dem Ziehen, Raumnamen sowie 300 vollständige Bot-Partien.
