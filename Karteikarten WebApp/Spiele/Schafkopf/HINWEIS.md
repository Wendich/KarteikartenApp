# Schafkopf (Webspiel)

Dieser Ordner enthält den Spielcode von **mkre/Schafkopf** (https://github.com/mkre/Schafkopf, Stand: Commit `e599b2f`, 10.11.2025),
das auf **thielepaul/Schafkopf** (https://github.com/thielepaul/Schafkopf) aufbaut.
Lizenz: **GNU General Public License v3.0** (siehe `LICENSE`).

Die Weboberfläche liegt unter `wwwroot/spiele/schafkopf/` (JavaScript, CSS, Kartenbilder, Bootstrap 4.3.1, jQuery, SignalR-Client; deren eigene Lizenzen
liegen jeweils daneben bzw. stehen in den Dateien). Für die Kartenbilder in `wwwroot/spiele/schafkopf/carddecks/` nennt das Original keine eigene Lizenz oder Quelle.

## Änderungen gegenüber dem Original

- Dateien in `Models/`, `GameState/`, `Hubs/`: `#nullable disable` ergänzt, damit sie im Projekt mit aktivierten Nullable-Hinweisen ohne Warnungen bauen.
- `Hubs/SchafkopfHub.cs`:
  - Spielbar auch ohne Anmeldung; dafür höchstens 5 Tische je Besitzer (Benutzername bzw. IP-Adresse).
  - Tischliste ist ein `ConcurrentDictionary` (threadsicher); höchstens 200 Tische; Tischnamen höchstens 30 Zeichen, ohne Steuerzeichen.
  - Chat-Nachrichten höchstens 500 Zeichen; Chat ohne Tisch wird ignoriert; fehlender Benutzername führt nicht mehr zu einem Fehler.
- `TischAufraeumer.cs` (neu): entfernt Tische, an denen länger als 30 Minuten niemand verbunden ist.
- Weboberfläche: Pfade auf `/spiele/schafkopf/...` angepasst, deutsche Beschriftung ergänzt, Bibliotheken lokal eingebunden.
- Die Seiten `Pages/Spiele/` binden das Spiel in das BlueprintHub-Layout ein.
- Computer-Mitspieler (`SchafkopfBot.cs`, `Models/Game.cs`, `Hubs/SchafkopfHub.cs`): Beim Anlegen eines Tischs lassen sich bis zu drei Bots in vier Stärken
  hinzufügen. Ein Bot ist ein Spieler mit Pseudo-Verbindung; Nachrichten des Spiels an ihn werden über einen Hub-Filter abgefangen, danach antwortet er über die
  normalen Hub-Methoden. Die Karten wählt das Programm **openschafkopf** (MIT-Lizenz, `Data/Tools/openschafkopf/`) per `suggest-card`; die Stärke ergibt sich aus den
  Schaltern `--simulate-hands`, `--branching`, `--prune`. Bettel und Hochzeit kennt openschafkopf nicht, dort spielen die Bots die niedrigste zulässige Karte.
  `CreateGame` hat dafür zwei zusätzliche Parameter (Anzahl und Stufe der Bots), `Game` speichert den Kartenverlauf.
