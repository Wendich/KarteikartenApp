# Echter Modellwechsel auf dem Heimserver

Es laeuft immer **genau ein GGUF-Modell**. Standard ist `qwen35b`
(`python3 modellwechsel.py standard` laedt es).

| Auswahl | API-Modellname | GGUF | GPU-Aufteilung |
| --- | --- | --- | --- |
| `qwen35b` (Standard) | `unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K` | `qwen35-35b-a3b-q6-k/Qwen3.5-35B-A3B-Q6_K.gguf`, 28.852.861.568 Bytes | `-ngl 99 -ncmoe 24` |
| `devstral24b` | `unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M` | `devstral-small-2-24b-q4-k-m/…-Q4_K_M.gguf`, 14.334.446.752 Bytes | `-ngl 13`, Kontext 155.648 (dicht; KV-Cache ~160 KiB/Token; NUMA 1 ~95 % belegt) |
| `gptoss120b` | `ggml-org/gpt-oss-120b-GGUF:MXFP4` | `gpt-oss-120b-mxfp4/gpt-oss-120b-MXFP4.gguf`, 63.387.346.208 Bytes | `-ngl 99 -ncmoe 30` |

RAM-Aufteilung: NUMA 0 (46,7 GB, CPUs 0-47/96-143) gehoert der Website. Das Modell rechnet auf
CPUs 48-95 und nutzt strikt den RAM von NUMA 1 (29,5 GB, `--cpuset-mems 1`). Einzige Ausnahme:
`gptoss120b` braucht ~50 GB CPU-RAM und darf nur bei ausdruecklicher Wahl NUMA 0 mitnutzen
(`--cpuset-mems 0,1`). Danach mit `standard` zurueck zu Qwen 3.5 35B.

Kontextgroesse pro Modell (`ctx` in MODELS, Vorgabe 16.384): Devstral 155.648 (bis ~95 % RAM auf NUMA 1, gemessen 28,5 von 30,2 GB; VRAM ~16,0 GB). LibreChat-`tokenConfig` muss dazu passen.

Download und SHA256-Pruefung: `python3 modelle-herunterladen.py [qwen35b|devstral24b|gptoss120b]`
(revisionsgebunden; schreibt `manifest.json`, das der Wechsel verlangt).
Die frueheren Modelle Qwen 3.6 35B (`35b`) und Qwen 3.5 122B (`122b`) sind
ausgemustert (`RETIRED`): nur noch als laufender Ausgangszustand erkannt, nicht waehlbar.
LibreChat-Auswahl: `deploy/librechat/drei_modelle_aktivieren.py`.

## Bedienung

Auf dem Serverdesktop **KI-Modell wechseln** oeffnen.
Das Terminalmenue bietet die drei Modelle und Status; zum Wechsel muss
`WECHSEL` bestaetigt werden. Abbrechen veraendert nichts.

Alternativ per SSH, ohne sudo und ohne Passwortabfrage:

```bash
ssh -o BatchMode=yes confiuszius@192.168.0.31 \
  'python3 "$HOME/KI-Ordner/Karteikarten App/deploy/server/modellwechsel.py" status'
ssh -o BatchMode=yes confiuszius@192.168.0.31 \
  'python3 "$HOME/KI-Ordner/Karteikarten App/deploy/server/modellwechsel.py" wechsel devstral24b'
ssh -o BatchMode=yes confiuszius@192.168.0.31 \
  'python3 "$HOME/KI-Ordner/Karteikarten App/deploy/server/modellwechsel.py" standard'
```

`neustart` startet das aktuell gewaehlte Modell erneut mit denselben
Sicherheitspruefungen. `sprachmodell.sh [qwen35b|devstral24b|gptoss120b|standard|status|neustart|dialog]`
ist der kompatible Einstieg. Ohne Argument startet es das aktive Modell
neu, statt ungefragt das Modell zu wechseln.

**Eine Modellwahl in LibreChat startet keinen Servermodellwechsel.**
Die Anwendung muss inaktive IDs sichtbar als nicht verfuegbar behandeln.
Bestehende Chats des alten Modells werden nicht mehr unbemerkt vom neuen
Modell beantwortet: Der geschuetzte Inferenzzugang weist einen falschen
oder inaktiven `model`-Wert mit HTTP 404 zurueck.

## Schutz und Laufzeit

`modellzugang.py` betreibt den bisherigen Inferenzport **8080**.
Der eigentliche llama-Container nutzt **127.0.0.1:8081** im Hostnetz.
Es gibt ausdruecklich **keine oeffentliche Docker- oder Wechsel-Admin-API**.
Nur die private CLI kann Docker bedienen. Authorization wird aus der
normalen privaten Produktionskonfiguration `LokaleKi.SchluesselDatei`
gelesen; Schluessel erscheinen weder in CLI-Argumenten noch Logs.

Jede POST-Anfrage haelt waehrend ihrer gesamten Verarbeitung, einschliesslich
SSE-Streaming, eine gemeinsame Dateisperre. Der Manager fordert dieselbe
Sperre exklusiv und nichtblockierend an: Bei laufenden Anfragen wird der
Wechsel sofort verweigert. Zusaetzlich werden `/health`, `/slots` und die
echte `/v1/models`-Identitaet autorisiert geprueft. Neue Anfragen erhalten
waehrend des Wechsels HTTP 503, statt einen begonnenen Chat abzubrechen.
Health und Slots bleiben fuer den Mining-Schutz beobachtbar.

Die kooperierende lokale `flock`-Datei ist
`/home/confiuszius/.local/share/blueprinthub/modellwechsel/zugang.lock`
(privat, `0600`). Der Manager haelt `LOCK_EX | LOCK_NB`; der Inferenzzugang
haelt pro POST-Anfrage `LOCK_SH | LOCK_NB` bis zum Ende der Antwort.
Ein Gateway desselben Serverbenutzers kann dieselbe gemeinsame Sperre
ueber seine komplette Inferenz einschliesslich Streaming halten.
Es darf die Lockdatei niemals ersetzen oder loeschen. Bereits ueber Port
8080 geleitete Anfragen sind durch den Inferenzzugang selbst geschuetzt.
Die autorisierten Health-/Slots-Pruefungen erfolgen zusaetzlich innerhalb
der exklusiven Wechselsperre und nochmals unmittelbar vor dem Containerstopp.

Fuer das .NET-Website-Gateway gibt es zusaetzlich
`/home/confiuszius/.local/share/blueprinthub/modellwechsel/intake.lock`
(privat, `0600`). Der Manager verwendet darauf **POSIX `fcntl.lockf`** mit
`LOCK_EX | LOCK_NB`, Byteoffset 0 und Laenge 1, ueber den gesamten
Wechsel einschliesslich Bereitschafts-/Completionpruefung und Rueckfall.
Dies ist kompatibel mit `.NET FileStream.Lock(0, 1)`; BSD-`flock` allein
waere es nicht. Die Lockdatei niemals ersetzen oder loeschen.
Der Manager nimmt zuerst seine eigene exklusive `zugang.lock`-Sperre
und danach den POSIX-Intake-Lock. Erst wenn beide frei sind, werden
Konfiguration und autorisierte direkte Slots geprueft und `phase: wechsel`
geschrieben. Bei belegtem Intake-Lock wird **ohne jede Containeraktion**
verweigert; der bisherige Bereit-Status bleibt unveraendert.

Gateway-Vertrag: Neue POST-Chat-Anfragen nur bei `phase: bereit` oder
`phase: erfolgreich`. Das Gateway haelt `FileStream.Lock(0, 1)` ueber
die gesamte Inferenz einschliesslich Proxy-Streaming und prueft den
atomischen `wechsel.json`-Status unter dieser Sperre. Ungueltiger Status
ist fail closed HTTP 503. Eine vor der Installation fehlende Statusdatei
laesst ausschliesslich den vorherigen Gateway-Bestandsbetrieb offen;
der installierte Inferenzzugang verlangt eine gueltige Bereit-Identitaet.

Das einmalige Initialisieren (`--initialisieren`) ist ausschliesslich fuer
die erstmalige Installation vorgesehen: Der bisherige Direktzugang kann
vor seiner Ablösung noch nicht durch diese Sperre geschuetzt werden.
Deshalb nur bei bewusst ruhendem Chatbetrieb ausfuehren; zwei unmittelbare
autorisierte Idle-Pruefungen ersetzen fuer diesen ersten Schritt keine
globale Sperre aller bisherigen Direktclients. Im regulaeren Betrieb ist
der Backendport nicht vom Netzwerk erreichbar.

Vor dem Stoppen des Modells wird ein zuvor aktiver Mining-Guard kontrolliert
gestoppt. Sein Miner wird beendet; Node-Synchronisierung und P2Pool bleiben
unveraendert. Erst nach verifizierter kurzer Completion wird der zuvor aktive
Guard wieder gestartet. Bei Fehlern bleibt Mining **fail closed gestoppt**;
es wird keine fremde Wallet verwendet und kein Mining ungefragt gestartet.

Der Manager laesst GPU-, MSR- und Lueftereinstellungen unveraendert.
Beide Varianten verwenden ROCm 6.3.3 mit der erforderlichen Bindung
`/home/confiuszius/rocblas-633/library:/opt/rocm/lib/rocblas/library:ro`,
CPUs `48-95`, RAM-Knoten `0,1`, Hostnetz/Host-IPC, dieselben GPU-Geraete,
`/secrets/api-key`, `restart: always`, 16.384 Tokens und einen Slot.
GPU-Schichten und CPU-Experten-Layer je Modell siehe Tabelle oben.
Es werden keine zwei Modelle gleichzeitig geladen.

Vor jedem Wechsel werden das aktuelle Image, GGUF-Pfad, Alias, Offload,
Mounts, Geraete, Rechte und Laufzeitparameter geprueft. GGUF-v3-Kopf,
Dateigroessen und das bestehende SHA256-Pruefmanifest des neuen Modells
werden kontrolliert. Der zuvor vollstaendig verifizierte Download wird
nicht wiederholt; die statischen Dateipruefungen sind kein erneutes Hashen.
Fremde/unerwartete Konfigurationen werden nicht ueberschrieben.
Vor `phase: bereit` muss auch der oeffentliche Inferenzzugang antworten
und die korrekte echte Modellkennung liefern; ein nur gestarteter
systemd-Prozess gilt noch nicht als gebundener, erreichbarer API-Port.

## Fehler, Sicherungen und Anwendungen

Statusdatei: `~/.local/share/blueprinthub/modellwechsel/wechsel.json`.
Erfolgreiche echte Completion-/Modellpruefungen bleiben privat in
`pruefungen.jsonl` erhalten; Live-Zugangstests in `zugangstest-35b.json`
und `zugangstest-122b.json`.
Ein nach einem Prozessabbruch zurueckbleibender Status ausserhalb
`bereit`/`erfolgreich`
sperrt Inferenz fail closed. Vor einer Wiederaufnahme den Containerstatus
pruefen und bewusst `neustart` ausfuehren.

Gestoppte Container bleiben mit `restart: no` unter
`llama-vor-modellwechsel-...` erhalten. Fehlgeschlagene neue Container
werden ebenfalls nicht geloescht. Der urspruengliche Container
`llama-qwen36-vor-wechsel`, Downloads und das einmalige Migrationstool
bleiben bestehen. Der Manager schreibt **keine** Website-Konfiguration,
API-Profile, LibreChat-YAML oder Nutzerdaten um.

Die historische Direktstartfassung liegt unveraendert in
`deploy/server/sprachmodell-vor-modellmanager.sh`.
Die historische Anleitung `qwen122-betrieb.md` beschreibt die einmalige
Migration, nicht den jetzigen Wechselmanager. Die alte Alias-Kompatibilitaet
ist aufgehoben. Das aktualisierte `umstellen.py` delegiert nach Installation
des Managers an `wechsel 122b`, ohne historische YAML, Profile oder Container
wiederherzustellen. Sein `rollback()` delegiert an `wechsel 35b`.
`--pruefen` prueft das echte aktuelle Modell, ohne Gewichte zu wechseln.
Historischer Direktstart und `configure()` sind mit installiertem Manager
gesperrt. Auch der alte Staging-Einstieg `sprachmodell.sh` delegiert an den
Manager; ein Erststart ohne Manager verwendet ausschliesslich den neuen Alias.
Unveraenderte Originalfassungen bleiben als
`*.vor-echtem-modellwechsel` im privaten Migrationsverzeichnis erhalten;
sie sind Archivmaterial und keine aktuelle Bedienmethode.

LibreChat und das Website-Gateway muessen weiterhin Port 8080 und
**exakt** die obigen IDs verwenden. `/v1/models` liefert nur das echte
aktive Modell. Keine automatische Umleitung einer inaktiven ID und keine
automatische Wiederholung begonnenen Streamings mit anderen Gewichten.

```bash
systemctl --user status blueprinthub-modellzugang.service --no-pager
python3 -m unittest -q test_modellwechsel
python3 pruefen-modellwechsel.py
```

Der Live-Zugangstest erzeugt einen eigenen kurzen Stream, prueft die
Wechselsperre und die Ablehnung inaktiver IDs. Er schaltet selbst kein
Modell um. Beide Gewichte bewusst nacheinander per CLI aktivieren und
jeweils den Test ausfuehren; anschliessend wieder `wechsel 122b`.
