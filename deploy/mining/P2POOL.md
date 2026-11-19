# Lokaler Monero-Node und P2Pool

Diese Einrichtung ersetzt HashVault durch den lokalen P2Pool-Mini.
Der vorhandene XMRig und dessen Website-/KI-Schutz bleiben erhalten.
Alle Prozesse laufen im Benutzerkonto, kein Miner dauerhaft als root.
Es gibt keine globalen MSR-/Hugepage-Aenderungen.

## Wallet und erste Aktivierung

Eine eigene neue Monero-Mainnet-Wallet in Feather auf dem PC erstellen.
Seed und private Schluessel ausschliesslich dort verwahren. Fuer diese
Einrichtung die **primaere Adresse mit 4 und 95 Zeichen** verwenden,
nicht eine 8-Subadresse und nicht eine integrierte106-Zeichen-Adresse.
Die oeffentliche Adresse wird inklusive Pruefsumme validiert.
Eine separate Mining-Wallet ist sinnvoll: Adressen sind auf P2Pool oeffentlich.

Feather 2.9.1 ist auf dem PC installiert; eine Wallet wurde nicht erstellt.
Im Willkommensassistenten eine eigene neue Mainnet-Wallet erstellen und
die Seed-Woerter persoenlich sicher offline sichern. Danach:

1. Im ersten Konto (Account 0) **Receive** oeffnen.
2. Rechtsklick auf eine Spaltenueberschrift, **Show change address** aktivieren.
   Gegebenenfalls auch **Show used addresses** aktivieren.
3. Die nun sichtbare primaere 95-stellige Adresse mit **4** per
   **Copy Address** kopieren.

Dieser Weg zeigt keine privaten Schluessel an. Nicht den Keys-Dialog
oeffnen, nur um die oeffentliche Adresse zu kopieren.
Siehe [offizielle Feather-Anleitung](https://docs.featherwallet.org/guides/primary-address).
Feather muss fuer Mining und Zahlungseingaenge nicht offen bleiben.
Zum Anzeigen neuer Zahlungen muss die Wallet spaeter synchronisieren.

Auf dem Server **Monero Mining (XMRig)** oeffnen:

1. `1 Wallet einrichten`: primaere oeffentliche4-Adresse einfuegen.
2. `2 Test starten/fortsetzen`: P2Pool und geschuetztes Mining vormerken.
3. `7 Monero/P2Pool-Syncstatus`: Fortschritt ansehen.

Der Monero-Node muss zuerst die Blockchain synchronisieren. P2Pool wartet
automatisch darauf. XMRig startet erst, wenn der Node synchronisiert ist
und der lokale Stratumserver einen gueltigen Mining-Job liefert.
**Erst dann beginnt die72-Stunden-Testfrist**, nicht waehrend des Downloads.
Pausen/Neustarts verlaengern sie nicht.

Ohne eigene Adresse startet weder P2Pool noch XMRig. Es wird keine
fremde Auszahlungadresse als Ersatz benutzt.

## Programme und Ports

- Monero CLI0.18.5.4: Downloadhash plus GPG-signierte kanonische
  Monero-Hashliste verifiziert. Erwarteter BinaryFate-Fingerprint:
  `81AC591FE9C4B65C5806AFC3F0AF4D462A0BDF92`.
- P2Pool4.18.1: offizieller Linux-Release mit SHA256 verifiziert.
- XMRig6.26.0: bereits verifiziert installiert.

Monero-Daten: `~/.local/share/blueprinthub/monero/`.
P2Pool-Daten: `~/.local/share/blueprinthub/p2pool/`.
Binaries und Konfiguration: `~/.local/share/blueprinthub/mining/`.
Vorherige Miningkonfiguration:
`~/.local/share/blueprinthub/mining/vor-p2pool/mining.json` (0600).

RPC `127.0.0.1:18081`, ZMQ-Pub `127.0.0.1:18083`,
Stratum `127.0.0.1:3333`. P2Pool-P2P lokal37888, ausgehende
Verbindungen erlaubt. UPnP/automatische Routerfreigaben sind aus.
Es werden keine RPC-/Stratum-Ports ins Internet geoeffnet.
Weitere Miningrechner sind nicht automatisch angeschlossen; dafuer
muesste Stratum bewusst auf eine LAN-Adresse gebunden und begrenzt werden.

## Ressourcen und Synchronisierung

Pruned Node, maximal2CPU-Kerne Rechenzeit, MemoryMax4GiB,
niedrigste CPU-/I/O-Prioritaet. Download auf1024kB/s begrenzt,
Upload auf256kB/s, acht ausgehende Monero-Peers.
P2Pool Mini im Lightmode spart einen weiteren2GiB-RandomX-Datensatz,
maximal1CPU-Kern Rechenzeit und MemoryMax2GiB.

Die erste Synchronisierung kann Stunden bis mehrere Tage dauern.
Blockchain-Groessen wachsen; die oft genannten65GiB sind keine
dauerhaft garantierte Groesse. Vor der Einrichtung waren262GiB frei.
Unter30GiB freier Platte stoppen die Hintergrunddienste sichtbar mit
Fehler, statt die Websiteplatte vollzuschreiben.

Diese Grenzen schuetzen Website/Qwen, machen die Synchronisierung
aber langsamer. Gemeinsam genutzte Platte/RAM sind nicht vollstaendig isoliert.

## Betrieb

```bash
python3 ~/.local/share/blueprinthub/mining/mining.py node-status
systemctl --user status blueprinthub-monero.service --no-pager
journalctl --user -u blueprinthub-monero.service -f
journalctl --user -u blueprinthub-p2pool.service -f
```

Desktop-Stop beendet Miner und P2Pool und deren Autostart.
Der Monero-Node bleibt unabhaengig zur Synchronisierung aktiv.
Alles stoppen:

```bash
python3 ~/.local/share/blueprinthub/mining/mining.py stop
systemctl --user disable --now blueprinthub-monero.service
```

Node wieder starten:

```bash
systemctl --user enable --now blueprinthub-monero.service
```

P2Pool benoetigt keine Anmeldung und verwahrt keine Pool-Wallet.
Auszahlungen gehen direkt an die eigene Adresse, abhaengig von Shares,
PPLNS-Fenster und gefundenen Monero-Bloecken. Der Pool selbst hat0%Gebuehr;
XMRig behaelt seine1%Entwicklergebuehr. Ein72h-Test garantiert keine
Auszahlung und ist wegen der Varianz kein sicherer Langzeit-Ertragsnachweis.
Gupax muss fuer diesen Serverbetrieb auf dem PC nicht laufen.
