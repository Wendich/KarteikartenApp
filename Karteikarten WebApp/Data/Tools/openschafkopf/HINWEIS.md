# openschafkopf

Programm zur Analyse von Schafkopf, hier als Rechenkern für die Computer-Mitspieler (`suggest-card`).
Quelle: https://github.com/phimuemue/openschafkopf (Stand `816c241`, 27.10.2026), Lizenz: **MIT** (siehe `LICENSE`, Copyright (c) 2019 phimuemue).

Selbst gebaut mit `cargo build --release -p openschafkopf` (Rust, dazu `lessc` aus dem npm-Paket `less`); die Datei `openschafkopf` ist das Ergebnis.
Der Pfad lässt sich in `appsettings.json` ändern: `"Schafkopf": { "OpenSchafkopfPfad": "Data/Tools/openschafkopf/openschafkopf" }`.
Fehlt die Datei, spielen die Bots mit einer einfachen Ersatzstrategie (niedrigste zulässige Karte).
