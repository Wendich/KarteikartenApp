# Nachrangiges Monero-Mining

Der Server wird nun mit lokalem Monero-Node und P2Pool Mini betrieben.
Primaere4-Adresse, Synchronisierung und abweichende Aktivierung sind in
[P2POOL.md](./P2POOL.md) beschrieben. Der HashVault-Abschnitt unten erklaert
den vorherigen bzw. alternativen Zentralpool-Betrieb.

XMRig 6.26.0 wird vom offiziellen Release heruntergeladen und gegen die
veroeffentlichte SHA256-Pruefsumme geprueft. Keine GPU-Nutzung, keine
Root-Ausfuehrung des Miners, kein MSR-/Prefetcher-Tuning und keine globale
Hugepage-Reservierung. Das schuetzt den vorhandenen Website-/Qwen-Betrieb.
Diese vorsichtigen Einstellungen erreichen nicht zwingend maximale
Benchmarkwerte eines speziell fuer Mining optimierten Servers.

## Desktop und Aktivierung

Die Server-Desktopverknuepfung **Monero Mining (XMRig)** oeffnet ein
Terminalmenue fuer Wallet, Start, Stop, Status und Protokoll.
**Monero Mining stoppen** beendet Mining und deaktiviert dessen Autostart.

Ohne eigene oeffentliche Monero-Mainnet-Adresse startet kein Pool-Mining.
Die Adresse wird inklusive Base58-/Keccak-Pruefsumme validiert. Niemals
Seed-Woerter oder private Schluessel eingeben.

1. Desktopmenue oeffnen, `1 Wallet einrichten` waehlen, Adresse einfuegen.
2. `2 Test starten/fortsetzen` waehlen.
3. Beim lokalen P2Pool wartet der Start auf vollstaendigen Node-Sync
   und einen gueltigen Stratum-Job. Erst beim tatsaechlichen Minerstart
   beginnt das 72-Stunden-Testfenster. Der Benutzer-systemd-Autostart
   uebersteht auch die vorherige Wartezeit auf die Synchronisierung.
4. Pausen und Serverneustarts verlaengern das Testfenster nicht.
   Nach Ablauf gibt es kein automatisches weiteres Mining.
5. Fuer einen weiteren Test bewusst `3 Neuen 72-Stunden-Test starten`
   waehlen. `4 Stoppen` schaltet Mining und Autostart aus.

### Vorheriger / alternativer HashVault-Betrieb

Nur bei bewusst auf HashVault umgestellter Konfiguration gilt:
Pool `pool.hashvault.pro:443`, TLS, Monero/RandomX. Der Pool erhaelt beim
Start die oeffentliche Auszahlungsadresse und die Server-IP.
Laut Pool-Konfiguration bei Einrichtung: 0,9 % PPLNS-Poolgebuehr,
mindestens 0,001 XMR Auszahlung, voreingestellte Wallet-Schwelle 0,11 XMR.
Die Auszahlungsschwelle gegebenenfalls im Pool-Dashboard bewusst senken.
XMRig hat zusaetzlich 1 % Entwicklergebuehr. Gebuehren und Poolparameter
koennen sich aendern; geringe Test-Ertraege sind eventuell noch nicht
auszahlbar. Es gibt keine Ertragsgarantie.

## Automatische Priorisierung

Nur der Miner und seine Threads laufen mit `SCHED_IDLE` und nice 19.
Der kleine Schutzprozess bleibt normal geplant, damit er schnell reagieren
kann. Maximal 8 GiB Speicher, ab 6 GiB Speicherdruck, kein Miner-Swap.

Alle 0,5 Sekunden wird der vorhandene authentifizierte llama.cpp-Endpunkt
`/slots` abgefragt. Sobald irgendein Slot `is_processing=true` meldet,
wird XMRig pausiert. Das erfasst LibreChat, alte Website-KI-Chats sowie
direkte Zugriffe auf denselben Modellserver. Die Pause ist nicht synchron
zum ersten Request-Byte; im vollen Lasttest betrug sie etwa 1,7 Sekunden.
Es gibt keine harte Zeitgarantie. Niedrigste CPU-Prioritaet gilt
auch in diesem kurzen Zeitfenster. SIGSTOP/SIGCONT haelt den gesamten
eigenen Minerprozess mit allen Threads an, ohne auf dessen unter Last
langsamer reagierende HTTP-API zu warten. Das pausiert auch Pool-Netzverkehr;
bei laengeren Pausen kann die Verbindung abbrechen und wird beim Wiederanlauf
von XMRig erneut aufgebaut.

Weitere Pausengruende:

- Website-/LibreChat-Dienste brauchen zusammen mindestens 0,75 CPU-Kerne
  (75 % eines Kerns) im Fuenfsekundenmittel; dieser Wert gilt aber nur als
  Pausengrund, wenn er mindestens drei Sekunden ununterbrochen anliegt. Auf
  dem 192-Thread-Server loesten normale Website-/LibreChat-Hintergrundlast und
  kurze Spitzen damit dennoch unnoetig Pausen aus. Die aktuelle Regel pausiert
  erst bei mindestens vier belegten CPU-Kernen im Fuenfsekundenmittel, wenn
  diese Last drei Sekunden anhaelt. Aktive Modellsitzungen bleiben ein
  sofortiger Pausengrund; der Miner laeuft weiterhin mit `SCHED_IDLE`.
- Weniger als 10 GiB RAM sind verfuegbar.
- Eine CPU erreicht 85 Grad C. Wiederanlauf erst unter 80 Grad C.
- Modell, CPU-Lastzaehler oder Temperatursensoren sind nicht auslesbar.

Nach einem Pausengrund muessen 30 Sekunden ohne neuen Pausengrund
vergehen. Bei Fehlern wird niemals ohne Schutz weitergemined. Falls die
Modellueberwachung fehlschlaegt, bleibt genau der eigene Minerprozess
per SIGSTOP angehalten.

Prioritaet allein isoliert RAM-Bandbreite und CPU-Cache nicht komplett.
Die Pausen helfen; garantiert null Einfluss auf Antwortzeiten ist auf
gemeinsamer Hardware nicht moeglich.

## Dateien und Betrieb

Quellcode: `deploy/mining/`. Laufzeit:
`~/.local/share/blueprinthub/mining/`. Private Einstellungen:
`~/.config/blueprinthub/mining.json` mit Dateirechten 0600.
Der zufaellige Miner-Steuertoken und der vorhandene lokale Modellschluessel
werden nicht im Protokoll ausgegeben. Miner-HTTP-API nur auf
`127.0.0.1:18088`, mit Token.
Die HTTP-API ist auf lesenden Zugriff beschraenkt; Pausen werden lokal
ueber Prozesssignale gesteuert.

```bash
python3 deploy/mining/install.py
python3 deploy/mining/install_p2pool.py
python3 deploy/mining/activate_p2pool.py
python3 ~/.local/share/blueprinthub/mining/mining.py menu
python3 ~/.local/share/blueprinthub/mining/mining.py status
python3 ~/.local/share/blueprinthub/mining/mining.py stop
journalctl --user -u blueprinthub-mining.service -f
```

Ein manueller `systemctl --user stop` beendet den aktuellen Lauf;
der Menuepunkt Stop deaktiviert zusaetzlich den Autostart.

## Validierung und Dreitagestest

```bash
python3 -m unittest -v test_mining
python3 ~/.local/share/blueprinthub/mining/mining.py probe
```

`probe` prueft nur Schutzsignale und startet keinen Miner. Der
Entwicklertest `guard --benchmark` verwendet einen lokalen 1M-Benchmark
ohne Wallet, ohne Pool und ohne Ergebnisuebermittlung, mit denselben
Schutzregeln. Nicht parallel zum echten Mining starten: beide verwenden
denselben lokalen API-Port und dieselbe Statusdatei.
Der Schutzprozess erkennt das abgeschlossene Benchmark-Ergebnis,
prueft die RandomX-1M-Referenzsumme und beendet den Miner anschliessend
selbst. XMRig allein wartet nach diesem Benchmark sonst auf Strg+C.

Fuer den 72h-Wirtschaftlichkeitstest kWh am Strommessgeraet und
gutgeschriebene Pool-Ertraege erfassen. Website-/KI-Pausen mitrechnen.
Verbrauch sowohl insgesamt als auch gegen einen vergleichbaren Betrieb
ohne Mining bewerten. CPU-Sensoren allein messen nicht den ganzen Server.
