# Qwen 3.5 122B auf dem Heimserver

Gewuenschtes Modell: `unsloth/Qwen3.5-122B-A10B-GGUF`, Quantisierung
`UD-Q4_K_XL`, Revision `51eab4d59d53f573fb9206cb3ce613f1d0aa392b`.
Die drei GGUF-Dateien sind zusammen 77.029.996.032 Bytes (77,03 GB) gross.
Nicht mit der Qwen-3.6-35B-Quantisierung verwechseln.

**Aktueller Betrieb:** Der installierte Modellwechselmanager
(siehe `deploy/server/modellwechsel-betrieb.md`) schaltet echte 35B-/122B-Gewichte
unter Intake-Sperre um. Die fruehere Alias-Kompatibilitaet ist aufgehoben.
Ein erneutes `umstellen.py` delegiert an diesen Manager und stellt keine
historischen Website- oder LibreChat-Konfigurationen wieder her.

## Einmaliger Wechsel

Der Serverauftrag `blueprinthub-qwen122-wechsel.service` wartet auf den
vorhandenen Download, prueft alle drei Dateigroessen und SHA256-Hashes
und schaltet erst danach das Modell um. Fortschritt und Ergebnis:

```bash
systemctl --user status blueprinthub-qwen122-wechsel.service --no-pager
journalctl --user -u blueprinthub-qwen122-wechsel.service -f
cat ~/.local/share/blueprinthub/modellwechsel-qwen122/status.json
```

`phase: download` bedeutet noch nicht, dass das neue Modell aktiv ist.
Nur `phase: erfolgreich` bestaetigt die abgeschlossene Inferenzpruefung
und Aktualisierung von Website und LibreChat. Ein Fehler bleibt sichtbar
im Journal und Status; es gibt keine unbegrenzten automatischen Neuversuche.
Der Auftrag laeuft unabhaengig von einer offenen SSH-Verbindung.
Waehrenddessen den Server nicht neu starten.

## Speicher und Laufzeit

Alle drei GGUF-Teile muessen nebeneinander unter
`/srv/models/qwen35-122b-ud-q4-k-xl/` liegen. llama.cpp wird mit dem ersten
Teil gestartet, auch wenn dieser selbst keine Tensoren enthaelt.
Der Server hat etwa 91 GiB RAM und eine Radeon VII mit 16 GiB VRAM.
Das Modell passt nicht vollstaendig auf die GPU.

Der Wechsel versucht zuerst `-ncmoe 45`: 45 der 48 Experten-Layer bleiben
im CPU-RAM, etwa 10,3 GiB Modellgewichte auf der GPU. Die Reserve wird fuer
Kontext und Rechenpuffer benoetigt. Bei einem Lade- oder Inferenzfehler wird
einmal mit allen 48 CPU-Experten-Layern versucht. Die verwendete Einstellung
steht nach erfolgreichem Wechsel in `ergebnis.json` und wird im
Startskript [sprachmodell.sh](./sprachmodell.sh) gespeichert.

CPU-Affinitaet bleibt `48-95`; RAM ist mit `--cpuset-mems 0,1` auf beiden
NUMA-Knoten verfuegbar. Ein einzelner Knoten hat nicht genug Speicher.
Kontext: 16.384 Tokens, ein gleichzeitiger Inferenzslot,
Batch 512 / Microbatch 128. Ein 122B-Modell ist auf dieser Hardware
voraussichtlich langsamer als das vorherige 35B-Modell.

Die bestehende ROCm-6.3.3-Imagekonfiguration, Radeon-VII-Geraete,
API-Schluesseldateien und reparierte rocBLAS-Bibliothek bleiben erhalten.
Diese Bibliotheksbindung nicht entfernen: Sie ist fuer die
zuverlaessige Verarbeitung laengerer Prompts erforderlich.

## Anwendung und Neustart

Nach erfolgreichen kurzen, laengeren und Streaming-Antworten werden
Website-Modellkennung, lokale API-Profile sowie LibreChat-Quell- und
Laufzeitkonfiguration aktualisiert. **Qwen Zuhause** ist bei neuen Chats
vorausgewaehlt; danach den Browser neu laden. Externe Anbieter bleiben
manuell waehlbar. Persoenliche Schluessel und die Modell-Freigabeliste
werden nicht veraendert.

Der alte API-Modellname darf **nicht** als Alias des neuen Modells erscheinen.
Der Inferenzzugang weist inaktive IDs mit HTTP 404 zurueck. Bestehende
Qwen-3.6-Unterhaltungen benoetigen das bewusst aktivierte echte 35B-Modell;
sie werden nicht stillschweigend vom 122B-Modell beantwortet.

```bash
python3 "$HOME/KI-Ordner/Karteikarten App/deploy/server/modellwechsel.py" neustart
curl -fsS http://127.0.0.1:8080/health
docker compose --project-directory ~/.local/share/blueprinthub/librechat restart api
systemctl --user restart blueprinthub.service
```

Docker startet den aktiven Modellcontainer nach einem Serverneustart
automatisch (`restart: always`). Der Downloadauftrag muss nicht erneut
gestartet werden.

## Rueckfall

Das vorherige Modell und der gestoppte Container
`llama-qwen36-vor-wechsel` werden nicht geloescht. Bei fehlgeschlagenem
Wechsel startet der Auftrag diesen Container wieder und stellt betroffene
Konfiguration und eigene Profil-Aenderungen wieder her.
Sicherungen liegen privat unter
`~/.local/share/blueprinthub/modellwechsel-qwen122/vorher/`.

Nach Installation des Wechselmanagers kann man bewusst zurueckkehren:

```bash
python3 "$HOME/KI-Ordner/Karteikarten App/deploy/server/modellwechsel.py" wechsel 35b
```

Dieser Wechsel laesst gestoppte Container und Gewichte erhalten. Er
veraendert weder Profile noch die aktuelle LibreChat-Konfiguration.
Das aktualisierte historische `umstellen.rollback()` delegiert ebenfalls
an den Manager, statt historische Konfigurationen wiederherzustellen.
Archivfassungen `*.vor-echtem-modellwechsel` nicht als aktive Bedienmethode
verwenden. Vorhandene Rueckfallsicherungen werden nicht ueberschrieben.
