# Vollständige, verschlüsselte USB-App-Sicherung

Jeder Aufruf von `./backup-usb.sh` sichert ab jetzt den vollständigen **dauerhaften
App-Bestand**, einschließlich Umami/PostgreSQL und privater Zugangsdaten.
`--voll` bleibt als kompatibler Aufruf erhalten; es gibt keinen reduzierten Modus
mehr. Die Entscheidung gilt auch für die vorhandene automatische Sicherung.
Diese Vorgabe bleibt bestehen, bis der Betreiber sie ausdrücklich ändert:
Neue dauerhafte App-Daten oder angebundene Dienste müssen in Sicherung und
Wiederherstellung aufgenommen werden, nicht stillschweigend ausgeschlossen.

## Einmalige Einrichtung

Im Projektordner im eigenen Terminal:

```sh
python3 deploy/backup/einrichten.py
sudo python3 deploy/backup/umami-installieren.py
./backup-usb.sh --voll
```

Der erste Befehl erzeugt einen eigenen GPG-Schlüssel unter
`~/.local/share/blueprinthub-backup-schluessel/` (700), unabhängig vom persönlichen
GPG-Schlüsselbund. Eine separat importierbare Schlüsselkopie liegt unter
`~/BlueprintHub-Wiederherstellungsschluessel.asc` (600). Sie wird bei erneuter
Einrichtung nicht ersetzt. Ihre tatsächliche Verwendbarkeit wird mit einem
frischen Schlüsselbund und einer Ver-/Entschlüsselung geprüft.

**Diese Schlüsseldatei getrennt vom USB-Backup sicher aufbewahren**, zum Beispiel
auf einem zweiten sicher verwahrten Datenträger. Nicht öffentlich teilen.
Ohne den Schlüssel sind die Archive bei einem Verlust des PCs nicht
wiederherstellbar. Der Schlüssel gehört absichtlich nicht in das Archiv, das er
selbst entschlüsseln muss. Auf exFAT ersetzen Dateirechte keine Verschlüsselung.
Der lokale Schlüssel ist für unbeaufsichtigte Entschlüsselungsprüfungen ohne
Passphrase nutzbar: Linux-Konto und PC-Datenträger schützen, idealerweise mit
Datenträgerverschlüsselung.

Der zweite Befehl benötigt einmalig das Administratorpasswort **im eigenen
Terminal**, nicht im Chat. Er installiert einen root-eigenen, fest begrenzten
Umami-Exporter mit einer einzigen argumentlosen sudo-Freigabe. Kein allgemeiner
Docker-Zugriff, keine Docker-Gruppe und kein zusätzlicher App-Hintergrunddienst.
Details: [Umami-Exporter](deploy/backup/README.md).

## Enthaltener Bestand

- Gesamter Projektordner einschließlich Quellcode, Build-Ordner, `.env`-Dateien,
  Uploads/Bilder/PDFs, Spiele, OpenTTD-Engine, Quellen/Lizenzen und nativem Server.
- Konsistenter SQLite-Online-Snapshot statt der ungeprüften laufenden DB/WAL/SHM.
- Konsistenter PostgreSQL-Custom-Dump der Umami-Datenbank. Vor dem Export erfolgt
  eine echte Wiederherstellung in einer eigenen temporären Datenbank im
  PostgreSQL-Container. Die produktive Datenbank wird dabei nicht verändert.
- Vollständiges `~/.config/blueprinthub/` einschließlich `umami.json`, `umami.env`,
  `umami-einrichtung.json`, Zugangsdaten, IDs und öffentlichem Backup-Schlüssel.
- ASP.NET-DataProtection-Schlüssel unter `~/.aspnet/DataProtection-Keys/`.
- `/etc/caddy/Caddyfile`, beide Desktop-Verknüpfungen und die vorhandenen
  Benutzer-Dienstdateien. Das Sichern dieser Dateien aktiviert die Dienste nicht.
- Vollständiges `~/.cloudflared/` mit `config.yml` und der Zugangsdatei des
  Cloudflare-Tunnels. Cloudflare gibt diese Datei nicht erneut aus; ohne sie
  bleibt die Domain nach einem Datenverlust unerreichbar.
- Ein konkreter Umfangshinweis unter `blueprinthub/SICHERUNGSUMFANG.txt`.

Dies ist eine vollständige Sicherung der dauerhaft gespeicherten **App**, kein
Festplattenabbild und keine Sicherung fremder Benutzerprofile/Dienste. Auf einem
anderen Rechner sind Linux, .NET 10, Docker/Compose und Caddy neu bereitzustellen.
Docker-Images kommen aus den dokumentierten Versionsständen der Compose-Datei;
Caddy kann Zertifikate erneut beziehen. Flüchtige OpenTTD-Räume sind bewusst
temporär und müssen vor dem Verlassen als Spielstand exportiert werden.
Gast-Karteikarten und OpenTTD-Spielstände **anderer Nutzerbrowser** sind nicht auf
dem Server verfügbar und können nicht automatisch auf dessen USB-Stick gesichert
werden. Dafür die vorhandenen JSON-/Spielstand-Exporte verwenden.

## Sicherheit und Prüfung

- Der Stick **D-LIVE 13_7** wird bei Bedarf regulär mit `udisksctl` eingehängt.
  Ziel und Unterordner müssen wirklich auf diesem Blockgerät liegen.
- Lokales `flock` verhindert überlappende Aufrufe.
- Private temporäre Dateien liegen im lokalen Laufzeit-/Cache-Verzeichnis mit
  restriktiven Rechten, niemals unverschlüsselt auf dem USB-Stick. Normale
  Beendigung, Fehler und Signale räumen sie auf; ein harter Stromausfall kann
  lokale Reste hinterlassen. Das Laufzeitverzeichnis ist üblicherweise flüchtig.
- Das gesamte tar/gzip-Archiv wird direkt in GPG gestreamt. Auf dem USB entsteht
  ausschließlich verschlüsseltes Material, zunächst als versteckte `.partial`.
- Vor Veröffentlichung: vollständiges Entschlüsseln/Lesen, Inhaltsprüfung,
  bytegleiche Wiederherstellung von SQLite, PostgreSQL-Dump und externer
  Konfiguration sowie SQLite-Integritätsprüfung. Der PostgreSQL-Dump wurde zuvor
  bereits durch tatsächliches Wiederherstellen geprüft.
- Nur nach Erfolg werden `sync -f` und die atomare Veröffentlichung als
  `blueprinthub-voll-<Zeitstempel>-<Zufall>.tar.gz.gpg` ausgeführt.
  Fehler bei einem Pflichtteil führen zum Fehlerstatus, nicht zu einem
  vermeintlich vollständigen Backup.
- Die letzten **40 erfolgreichen verschlüsselten Vollarchive** bleiben erhalten.
  Ältere unverschlüsselte Archive und fremde Dateien werden nicht gelöscht.
  Diese Altarchive sind weiterhin schutzbedürftig und hatten noch nicht den
  neuen vollständigen Umfang. `.partial` zählt nicht als Sicherung.

## Appstart und laufende Sicherungen

Beide Desktop-Verknüpfungen starten BlueprintHub weiterhin in einem sichtbaren
Konsole-Fenster. **Strg+C** beendet App und Sicherungsschleife; das gehaltene
Fenster lässt die Ausgabe stehen. Für einen Neustart die Verknüpfung erneut
öffnen. Der Benutzer-Autostartdienst bleibt deaktiviert.

Während die App läuft, wird sofort und anschließend alle **drei Stunden** eine
vollständige verschlüsselte Sicherung versucht. Bei Fehlern steht die Ursache
im Terminal; die App läuft weiter, der nächste Versuch folgt nach drei Stunden.
Es gibt keinen neuen Zeitplan und keine automatische App-Umstellung.
Ein laufender Firefox bleibt unverändert. Caddy bleibt ein separater Dienst.

## Betrieb auf dem Ubuntu-Server

Produktivrechner ist `confiusedserver19` (`192.168.0.31`, Ubuntu 26.04 LTS,
Benutzer `confiuszius`, Projektpfad `~/KI-Ordner/Karteikarten App`).

### CPU-Aufteilung

Die Maschine hat zwei NUMA-Knoten. BlueprintHub benutzt ausschließlich
**Knoten 0 = CPUs 0-47,96-143**. **Knoten 1 = CPUs 48-95,144-191** bleibt einem
Sprachmodell vorbehalten und darf nicht belegt werden. Durchgesetzt wird das an
vier Stellen:

| Was | Wie |
|---|---|
| App, `dotnet build`, Sicherungsschleife, OpenTTD-Server | `start-server.sh` wechselt einmal per `taskset` und vererbt die Bindung an alle Kindprozesse |
| Umami und PostgreSQL | `cpuset` in `deploy/umami/compose.knoten0.yaml` |
| `caddy`, `docker`, `containerd` | `CPUAffinity=` in `/etc/systemd/system/<dienst>.service.d/cpu-knoten0.conf` |
| Einmalige Einrichtungsskripte | eigener `taskset`-Selbstaufruf |

Das Sprachmodell seinerseits ist mit `--cpuset-cpus 48-95` an Knoten 1 gebunden
(siehe „Sprachmodell auf Knoten 1").

Eine andere Aufteilung lässt sich ohne Änderung am Skript setzen:

```sh
BLUEPRINTHUB_CPUS=0-15 ./start-server.sh
```

### Starten und beenden

```sh
cd ~/KI-Ordner/Karteikarten\ App
./start-server.sh
```

Das Skript prüft die Voraussetzungen, meldet den Zustand des Cloudflare-Tunnels
und übergibt an `start-produktion.sh`. Damit gelten unverändert:
Einzelinstanz-Sperre, Release-Build vor dem Start, sofortige und dann
dreistündliche Sicherung sowie **Strg+C** als sauberer Stopp von App und
Sicherungsschleife. Für den Start beim Hochfahren siehe „Autostart" weiter
unten; der Terminalstart bleibt daneben jederzeit möglich.

Umami und PostgreSQL laufen davon unabhängig als Container mit
`restart: always` und kommen nach einem Neustart von selbst hoch.

### Zeitzone

Ubuntu-Server laufen ab Werk auf UTC. Die Archivnamen enthalten die lokale
Zeit, deshalb wirken Sicherungen vom Server sonst eine Stunde zu früh. Die
Aufbewahrung der 40 neuesten Archive sortiert nach echter Änderungszeit und
bleibt davon unberührt. Einmalig umstellen:

```sh
sudo timedatectl set-timezone Europe/Berlin
```

### Einmalige Einrichtung des Servers

Die beiden Skripte liegen im Projekt unter `deploy/server/`:

```sh
cd ~/KI-Ordner/Karteikarten\ App
sudo bash deploy/server/einrichten.sh     # .NET 10, Caddy, Umami-Exporter, CPU-Grenzen
sudo bash deploy/server/usb-freigabe.sh   # Einhängerecht für den Sicherungsstick
sudo bash deploy/server/autostart.sh      # cloudflared, Dienste für App und Tunnel
bash deploy/server/sprachmodell.sh        # Sprachmodell auf Knoten 1 (ohne sudo)
```

Alle vier sind wiederholbar. `einrichten.sh` startet Docker und containerd neu,
damit die CPU-Grenze greift; laufende Container danach einmal wieder hochfahren:

```sh
docker compose --env-file "$HOME/.config/blueprinthub/umami.env" \
    -f deploy/umami/compose.yaml -f deploy/umami/compose.knoten0.yaml up -d
```

Ohne die USB-Freigabe verweigert polkit auf einem Server ohne Desktop das von
`backup-usb.sh` benötigte `udisksctl mount`. Die Regel gilt nur für den
Sicherungsbenutzer, nur für die Einhängeaktionen und nur für den Datenträger
mit dem Namen `D-LIVE 13_7`.

### Sprachmodell auf Knoten 1

Das Sprachmodell gehört nicht zu BlueprintHub, teilt sich aber die Maschine. Es
läuft als Docker-Container `llama` auf einer Radeon VII (gfx906), gebunden an
Knoten 1. Aufgesetzt wird es mit:

```sh
bash deploy/server/sprachmodell.sh
```

Das Skript ist nötig, weil das Container-Image eine **unvollständige
rocBLAS-Bibliothek** mitbringt: von 210 Tensile-Dateien fehlen 54, und zwar
genau alle `*_fallback.dat`. Die zugehörigen Code-Objekte sind vorhanden, nur
die Indexdateien fehlen. Trifft llama.cpp auf eine Matrixform ohne passende
Lösung, greift rocBLAS ins Leere und der Server stirbt mit SIGSEGV
(Exit-Code 139).

Das Muster war eindeutig: Der Absturz kam immer beim **letzten, unvollständigen
Stapel** eines Prompts — 2048 Token liefen durch, die restlichen 1152 lösten
ihn aus. Kurze Anfragen blieben unauffällig, weil llama.cpp dafür eigene Kernel
benutzt und rocBLAS gar nicht erst anspricht. Deshalb wirkte der Fehler
sporadisch und wurde fälschlich für ein Speicherproblem gehalten; weder RAM
noch VRAM waren je erschöpft.

Die Reparatur ersetzt den Bibliotheksordner durch den vollständigen aus dem
offiziellen AMD-Paket (ROCm 6.3.3). Da die Radeon VII seit ROCm 7 nicht mehr
unterstützt wird, ist 6.3.3 die letzte passende Fassung; das Image muss daher
den Tag `rocm-633` tragen, dessen `librocblas.so.4` zur ABI des Pakets passt.
Der Ordner liegt unter `~/rocblas-633/library` und wird schreibgeschützt in den
Container gehängt. Fehlt er, legt ihn das Skript neu an.

Der API-Schlüssel liegt in `/srv/llama/api-key` und wird nur beim Start des
Containers gelesen. Nach einem Neuaufbau muss ein Client mit altem Schlüssel
also nicht angepasst werden — der Schlüssel bleibt derselbe.

### Öffentliche Adresse

`blueprinthub.org` wird über einen **Cloudflare Tunnel** bedient, nicht über
eine Portweiterleitung. `cloudflared` baut eine ausgehende Verbindung zu
Cloudflare auf und reicht Anfragen an `127.0.0.1:5000` weiter. Im Router ist
dafür nichts einzustellen, und bei Cloudflare bleibt der DNS-Eintrag
unverändert — er zeigt auf den Tunnel, nicht auf eine IP-Adresse.

Die Zugangsdaten liegen in `~/.cloudflared`: `config.yml` nennt Tunnel-Kennung
und Ziel, die Datei `<Tunnel-Kennung>.json` ist das Geheimnis. Cloudflare gibt
sie **nicht erneut aus**, deshalb liegt der Ordner im Vollbackup unter
`blueprinthub/konfiguration/cloudflared/`.

Der Tunnel darf immer nur auf **einer** Maschine laufen. Laufen zwei, verteilt
Cloudflare die Anfragen auf beide, und die Maschine ohne App antwortet mit 502.
Umzug deshalb in dieser Reihenfolge:

1. Auf dem alten PC abschalten: `sudo systemctl disable --now blueprinthub-tunnel`
2. Ordner `~/.cloudflared` auf den Server kopieren
3. Auf dem Server: `sudo bash deploy/server/autostart.sh`

Caddy wird auf dem Server **nicht** gebraucht und ist abgeschaltet: Der Tunnel
spricht die App direkt an. Ein laufender Caddy käme ohne Portweiterleitung an
kein Zertifikat und würde nur erfolglose ACME-Anfragen stellen. Die
Konfiguration bleibt für den Fall erhalten, dass später doch direkt
veröffentlicht werden soll.

Ohne Tunnel ist die App auf dem Server unter `http://127.0.0.1:5000` erreichbar,
zum Beispiel über einen SSH-Tunnel:
`ssh -L 5000:127.0.0.1:5000 confiuszius@192.168.0.31`.

### Autostart

```sh
cd ~/KI-Ordner/Karteikarten\ App
sudo bash deploy/server/autostart.sh
```

Das Skript installiert `cloudflared`, legt die Benutzerdienste
`blueprinthub.service` und `blueprinthub-tunnel.service` an, schaltet beide in
den Autostart und erlaubt dem Benutzer über `loginctl enable-linger` den Start
ohne Anmeldung. Danach kommen App und Tunnel nach einem Stromausfall von selbst
wieder hoch. Steuerung ohne `sudo`:

```sh
systemctl --user status  blueprinthub
systemctl --user restart blueprinthub
systemctl --user stop    blueprinthub
journalctl --user -u blueprinthub -f
```

Bewusst **Benutzer**dienste statt Systemdienste: Nur so benutzen der Start aus
dem Terminal und der Start durch systemd dieselbe Einzelinstanz-Sperre in
`$XDG_RUNTIME_DIR`. Als Systemdienst liefe sonst eine zweite Instanz parallel.
Läuft die App bereits in einem Terminal, lässt `autostart.sh` sie in Ruhe und
weist auf **Strg+C** hin.

Was beim Hochfahren von selbst startet:

| Teil | Mechanismus |
|---|---|
| WebApp samt Sicherungsschleife | Benutzerdienst `blueprinthub.service` + `enable-linger` |
| Cloudflare-Tunnel | Benutzerdienst `blueprinthub-tunnel.service` |
| Sprachmodell, Umami, PostgreSQL | `restart: always` am Container, getragen von `docker.service` |

Die Container benutzen `always` und nicht `unless-stopped`. Der Unterschied
zeigt sich nur nach einem **manuellen** Stopp: Bei `unless-stopped` bliebe der
Container dann auch über einen Neustart hinweg unten. Aus demselben Grund
taugt `docker kill` nicht als Prüfung des Autostarts — Docker wertet das als
manuellen Stopp und überspringt die Regel absichtlich. Aussagekräftig ist nur
ein echter Neustart der Maschine.

Wird die App von Hand im Terminal gestartet, hängt sie an dieser Sitzung und
stirbt mit ihr. Für den Dauerbetrieb daher den Dienst benutzen; der
Terminalstart ist für Fehlersuche gedacht. Beide gleichzeitig verhindert die
Einzelinstanz-Sperre von selbst.

### Anbieter „Zuhause gehostet“

In der KI-Anbieterauswahl steht neben Anthropic und OpenAI ein dritter Eintrag:
**🏠 Zuhause gehostet**. Er benutzt das Sprachmodell auf dem eigenen Server
(Knoten 1), kostet nichts und verlässt den Rechner nicht.

Mehrere Anbieter nebeneinander sind möglich: Unter *Einstellungen* lassen sich
beliebig viele Profile anlegen — etwa eines für Anthropic, eines für OpenAI und
eines für das eigene Modell. Im Chat erscheinen sie als Leiste **„Schlüssel:“**
unter dem Eingabefeld; ein Klick wechselt den Anbieter samt hinterlegtem Modell,
ohne die Einstellungen zu öffnen. Die Modellauswahl daneben zeigt bei
freigeschaltetem Konto zusätzlich die Gruppe **🏠 Zuhause gehostet** mit dem
Modell des eigenen Servers.

Eingerichtet wird er ausschließlich über `appsettings.Production.json`:

```json
"LokaleKi": {
  "Aktiv": true,
  "BaseUrl": "http://127.0.0.1:8080/v1",
  "Modell": "unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K",
  "SchluesselDatei": "/home/confiuszius/.config/blueprinthub/lokale-ki.key",
  "Benutzer": [ "Confiusedhussler", "ADM" ]
}
```

Vier Dinge sind dabei wichtig:

**Die Freigabeliste ist Pflicht.** Die Registrierung auf blueprinthub.org steht
jedem offen, und die Grafikkarte hat nur einen Rechenplatz. Ohne Eintrag in
`Benutzer` bleibt der Anbieter abgeschaltet — auch bei `"Aktiv": true`.

**Groß- und Kleinschreibung zählt.** In der Datenbank sind `adm` und `ADM` zwei
verschiedene Konten (SQLite vergleicht die Spalte binär). Die Liste wird daher
exakt verglichen; `adm` bekommt keinen Zugang, nur `ADM`.

**Adresse und Schlüssel kommen immer vom Server**, nie aus dem gespeicherten
Profil oder dem Formular. Der Grund ist die SSRF-Sperre: `AiClient` blockiert
für alle anderen Anbieter absichtlich jedes Ziel im Heimnetz, weil Benutzer die
Basis-URL selbst eintragen dürfen. Nur dieser eine Anbieter darf an der Sperre
vorbei — und genau deshalb darf sein Ziel nicht aus Benutzerdaten stammen. Ein
von Hand abgeschicktes Formular kann den Server auf kein anderes Ziel lenken.

**Die Schlüsseldatei ist eine Kopie.** Das Original unter `/srv/llama/api-key`
gehört root mit Rechten 0600 und ist für die App (läuft als `confiuszius`) nicht
lesbar. Wird der Schlüssel im Container je neu erzeugt, muss die Kopie
nachgezogen werden:

```sh
install -m 600 /dev/null ~/.config/blueprinthub/lokale-ki.key
sudo cat /srv/llama/api-key > ~/.config/blueprinthub/lokale-ki.key
```

Die App liest die Datei bei **jedem** Zugriff neu, ein Neustart ist dafür also
nicht nötig.

#### Denkaufwand beim eigenen Modell

Qwen3 ist ein denkendes Modell: Es schreibt seinen Gedankengang in
`reasoning_content`, und diese Tokens zählen in `max_tokens` mit. Ohne Zutun
verbraucht das Denken das ganze Budget, `content` bleibt **leer** und im Chat
erscheint eine leere Antwort. Die App fängt das ab:

* Denkaufwand **„aus“** (Voreinstellung) schaltet das Denken per
  `chat_template_kwargs: {"enable_thinking": false}` ab — kurze, direkte Antworten.
* Bei jedem anderen Denkaufwand bekommt das Modell zusätzlich zum eingestellten
  Budget eine Reserve, damit nach dem Denken noch Antwort übrig bleibt.
* Kommt trotzdem nichts zurück, erscheint statt des leeren Felds ein Hinweis mit
  der Ursache.

Beim Start steht im Protokoll, ob alles greift:

```
Eigenes Sprachmodell aktiv: http://127.0.0.1:8080/v1, freigeschaltet für 2 Konto/Konten.
```

Fehlt diese Zeile, ist der Abschnitt nicht eingerichtet oder die Freigabeliste
ist leer.

### Bildschirm, Desktop und Terminals

Am Server hängt ein Bildschirm an der Onboard-Grafik (ASPEED, Ausgang `VGA-1`).
Die Radeon VII bleibt dem Sprachmodell vorbehalten und wird für die Anzeige
**nicht** benutzt.

Der Desktop (XFCE über `lightdm`, eingerichtet mit `deploy/server/desktop.sh`)
läuft auf dem virtuellen Terminal **vt7**. Die Textkonsolen daneben bleiben
davon unberührt — eine Anmeldung auf `tty1` läuft also weiter, auch wenn der
Desktop den Bildschirm zeigt.

| Tastenkombination | Ziel |
| --- | --- |
| `Strg`+`Alt`+`F1` | Textkonsole 1 — die ursprüngliche Anmeldung samt Verlauf |
| `Strg`+`Alt`+`F2` … `F6` | weitere Textkonsolen |
| `Strg`+`Alt`+`F7` | zurück zum Desktop |

Im Desktop selbst gibt es `xfce4-terminal`. Ob eine alte Sitzung noch lebt,
verrät `ps -eo tty,pid,etime,comm | grep tty1`; die eingegebenen Befehle stehen
zusätzlich in `~/.bash_history`, der Systemverlauf in `journalctl`.

### Wiederkehrende AppArmor-Meldungen

Ubuntu liefert `who` inzwischen aus dem Paket `coreutils-from-uutils` (eine
Neufassung in Rust). Dessen AppArmor-Profil erlaubt kein Lesen von
`/etc/passwd` — dadurch zeigen `who` und `w` die Benutzernummer `1000` statt
`confiuszius`, und bei **jeder** Anmeldung landen mehrere Zeilen
`apparmor="DENIED" … comm="who"` im Kernelprotokoll. Auf dem Bildschirm kann
das wie ein Dauerfehler wirken; mit der Grafikkarte hat es nichts zu tun.

Reparatur (einmalig):

```sh
sudo bash deploy/server/apparmor-who-fix.sh
```

Das Skript legt nur `/etc/apparmor.d/local/who` an — die Originaldatei bleibt
unangetastet und wird weiter von Paketaktualisierungen gepflegt.

Prüfen, ob noch etwas abgelehnt wird:

```sh
journalctl -k -b | grep apparmor | grep DENIED
```

Davon zu unterscheiden sind Zeilen wie

```
workqueue: amdgpu_amdkfd_restore_userptr_worker [amdgpu] hogged CPU for >10000us
```

Das ist eine **Warnung, kein Fehler**: Ein Arbeitsauftrag der Grafikkarte lief
länger als 10 ms am Stück. Der Kernel meldet sie nur, wenn sich der Zähler etwa
verdoppelt (5, 11, 35, 131 …), sie wird also immer seltener. Sie tritt auf,
während das Sprachmodell Speicher auf der Karte umschichtet, und erfordert
nichts.

### Passwort des Serverkontos vergessen

`confiuszius` ist das **einzige** Konto mit sudo-Recht, ein Ersatzkonto gibt es
nicht. Der SSH-Schlüssel funktioniert unabhängig vom Passwort, nur `sudo` steht
dann still.

Weil das Konto in der Gruppe `docker` ist, lässt sich das Passwort **ohne
Neustart** zurücksetzen — die Webseite bleibt dabei online:

```sh
docker run --rm -it -v /:/host postgres:15-alpine chroot /host passwd confiuszius
```

Das alte Passwort wird nicht abgefragt. Hintergrund: Wer Container starten darf,
darf das Wirtssystem einhängen — Mitgliedschaft in `docker` ist damit faktisch
Root-Zugriff. Diese Gruppe deshalb niemandem geben, dem man nicht volles Root
anvertraut.

Nur falls Docker einmal nicht läuft, bleibt der klassische Weg: Neustart,
GRUB-Menü (Umschalttaste bzw. Esc), „Advanced options“ → „recovery mode“ →
„root shell“, dann `mount -o remount,rw /` und `passwd confiuszius`. Die Platte
ist nicht verschlüsselt, das funktioniert also ohne weitere Schlüssel.

## Entwickeln mit der lokalen KI

Seit die App auf dem Server läuft, lässt sie sich dort auch weiterentwickeln —
mit dem eigenen Sprachmodell auf Knoten 1, ohne Kosten und ohne dass Code den
Rechner verlässt.

### Git: das Sicherheitsnetz

Das Projekt liegt in einem lokalen Git-Repository. Das ist die Grundlage für
alles Weitere: Jede KI-Änderung wird ein eigener Commit und lässt sich mit
`/undo` oder `git revert` zurücknehmen.

**Git ersetzt die USB-Sicherung nicht.** Bewusst nicht im Repository:

| Ausgeschlossen | Grund |
|---|---|
| `karteikarten.db`, `wwwroot/uploads/` | Daten der Benutzer |
| `appsettings.Production.json` | maschinenspezifisch, enthält die Freigabeliste |
| `bin/`, `obj/`, `.vs/` | Bauergebnisse |
| `App_Data/openttd/server/`, `openschafkopf`, `spiele/openttd/engine/` | Fremdmaterial und kompilierte Programme (87 MB) |

Dadurch bleibt das Repository bei rund 30 MB statt 264 MB. Der vollständige
Bestand — inklusive Datenbank und Spieldateien — kommt weiterhin ausschließlich
aus der USB-Sicherung.

**Vor dem ersten Hochladen zu GitHub** die Absenderadresse anpassen, sonst wird
der Commit deinem Konto nicht zugeordnet:

```sh
git config user.email "deine-adresse@example.com"
```

### Aider im Terminal

Installiert über `uv` im Heimverzeichnis, ohne `sudo`. Gestartet wird er mit dem
Kürzel `ki`, das Schlüssel und Adresse selbst setzt und Aider auf Knoten 0
bindet:

```sh
cd ~/KI-Ordner/Karteikarten\ App
ki "Karteikarten WebApp/Services/LokaleKi.cs"
```

Immer **nur die Dateien nennen, um die es geht**. Der Kontext fasst 16 384
Token; eine Datei mit 130 Zeilen verbraucht davon bereits rund 6 000. „Lies das
ganze Projekt“ funktioniert nicht.

Zwei Betriebsarten, der Unterschied ist wichtig:

* `/ask <Frage>` — antwortet nur, ändert **nichts**. Für Verständnisfragen.
* Normale Eingabe — das Modell ändert Dateien und committet selbst.

Ohne `/ask` versucht das Modell fast jede Äußerung als Änderungsauftrag zu
deuten: Auf die Bitte „erkläre mir diese Klasse“ wollte es prompt einen
Kommentarblock in die Datei schreiben. Zum gefahrlosen Ausprobieren:

```sh
ki --dry-run "Datei.cs"      # zeigt Änderungen an, schreibt sie nicht
```

Nützliche Befehle im Gespräch: `/undo` nimmt den letzten Commit zurück,
`/diff` zeigt das zuletzt Geänderte, `/drop` entfernt Dateien aus dem Kontext,
`/clear` leert den Verlauf (hilft, wenn der Kontext voll ist).

**Nach jeder KI-Änderung die Tests laufen lassen** — das ersetzt einen großen
Teil der Sorgfalt, die sonst ein Mensch leisten müsste:

```sh
cd ~/KI-Ordner/Karteikarten\ App/Tests/Spiele.Regression
taskset -c 0-47,96-143 dotnet run
```

### VS Code mit Continue

Einmalig als root:

```sh
sudo bash deploy/server/entwicklungswerkzeuge.sh
```

Danach als normaler Benutzer die Erweiterung:

```sh
code --install-extension Continue.continue
```

Die Anbindung steht in `~/.continue/config.yaml` (Rechte 0600, enthält den
Schlüssel im Klartext). Eingerichtet sind Chat, Bearbeiten und Übernehmen —
**keine** automatische Vervollständigung beim Tippen: Dafür bräuchte es ein
Modell mit Fill-in-the-Middle-Unterstützung, und ein allgemeines Chatmodell
liefert dabei nur Unsinn.

Wichtig ist der Block, der das Denken abschaltet — ohne ihn bleiben die
Antworten **leer**, weil alle Token in den Gedankengang fließen (siehe
„Anbieter Zuhause gehostet“):

```yaml
    requestOptions:
      extraBodyProperties:
        chat_template_kwargs:
          enable_thinking: false
```

Wird der Schlüssel des Sprachmodells neu erzeugt, muss er hier **und** in
`~/.config/blueprinthub/lokale-ki.key` nachgezogen werden.

### Was das Modell nicht kann

Es sagt Token für Token das nächste wahrscheinliche Wort voraus. Seine Gewichte
sind eingefroren, es lernt im Betrieb nichts dazu und erinnert sich nach dem
Gespräch an nichts. Es prüft seine Vorschläge nicht und merkt eigene Fehler
nicht.

Belege aus dem eigenen Betrieb: Es empfahl `ua` statt `pro` — ein seit Jahren
veralteter Befehl — und riet zu einem überflüssigen Paket. Auf eine reine
Verständnisfrage wollte es ungefragt Dateien ändern. Prüfe deshalb besonders
Befehle, Paketnamen und Versionsangaben nach, und verlasse dich auf die Tests.

## Wiederherstellung

Zuerst in einen **leeren, privaten lokalen Ordner**, niemals über eine laufende
Installation entpacken. Auf einem neuen Rechner den separat verwahrten
Wiederherstellungsschlüssel in einen eigenen Schlüsselbund importieren:

```sh
umask 077
mkdir -m 700 wiederherstellung wiederherstellung-schluessel
gpg --homedir "$PWD/wiederherstellung-schluessel" \
    --import /SICHERER/PFAD/BlueprintHub-Wiederherstellungsschluessel.asc
gpgconf --homedir "$PWD/wiederherstellung-schluessel" --kill gpg-agent
set -o pipefail
gpg --homedir "$PWD/wiederherstellung-schluessel" \
    --decrypt /USB/PFAD/blueprinthub-voll-ZEIT-ZUFALL.tar.gz.gpg \
    | tar -xzf - -C wiederherstellung
```

Der `gpgconf`-Aufruf ist **nicht optional**. GnuPG 2.4 (unter anderem auf dem
Ubuntu-Server) behält den eben importierten Schlüssel in einem unbrauchbaren
Zwischenstand und meldet sonst `Bad secret key` — die Archive sind in dem Fall
trotzdem in Ordnung, nur der Agent muss einmal neu starten.

Nur weiterarbeiten, wenn beide Pipeline-Befehle erfolgreich waren.

1. App regulär anhalten und aktuellen Bestand separat sichern.
2. `Karteikarten App/` an den gewünschten Projektpfad zurückkopieren.
   `blueprinthub/karteikarten.db` nach
   `Karteikarten App/Karteikarten WebApp/karteikarten.db` übernehmen. Keine
   WAL-/SHM-Dateien der alten Installation übernehmen.
3. `blueprinthub/konfiguration/blueprinthub/` nach `~/.config/blueprinthub/`
   zurückspielen; Verzeichnis 700, Dateien 600.
   `DataProtection-Keys/` nach `~/.aspnet/DataProtection-Keys/` zurückspielen,
   ebenfalls nur für den Benutzer lesbar.
4. Bei einem neuen PC den importierten Schlüsselbund geschützt nach
   `~/.local/share/blueprinthub-backup-schluessel/` übernehmen (keinen zweiten
   Schlüssel erzeugen). Den separaten Wiederherstellungsschlüssel weiter
   unabhängig aufbewahren.
5. Für Umami eine **neue leere** PostgreSQL-Datenbank bereitstellen, nicht einen
   laufenden Statistikbestand überschreiben. Aus dem wiederhergestellten Projekt
   zunächst nur den DB-Container starten:

   ```sh
   sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" \
       -f deploy/umami/compose.yaml up -d db
   # Nach Bereitschaft der neuen leeren Datenbank:
   sudo docker exec -i --user postgres blueprinthub-umami-db-1 \
       pg_restore --exit-on-error --no-owner --no-acl -U umami -d umami \
       < /LOKALER/PFAD/wiederherstellung/blueprinthub/umami.dump
   sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" \
       -f deploy/umami/compose.yaml up -d
   ```

6. Caddy-Konfiguration und Desktop-Dateien bewusst zurückspielen, lokale
   Pfade/LAN-IP/DNS prüfen. Die Benutzer-Dienstdateien nicht parallel
   zum manuellen Terminalstart aktivieren.
7. Cloudflare-Tunnel zurückspielen: `blueprinthub/konfiguration/cloudflared/`
   nach `~/.cloudflared` kopieren, Rechte setzen (`chmod 700 ~/.cloudflared`,
   `chmod 600` auf die Zugangsdatei) und in `config.yml` den Eintrag
   `credentials-file` auf das **neue** Heimverzeichnis anpassen — er enthält
   einen absoluten Pfad. `deploy/server/autostart.sh` erledigt diese Anpassung
   von selbst. Der Tunnel darf nur auf einer Maschine laufen.
8. Einmal `sudo python3 deploy/backup/umami-installieren.py` am neuen Rechner,
   App über sichtbares Terminal starten, ADM-Statistik und Inhalte prüfen und
   eine neue verschlüsselte USB-Sicherung erfolgreich ausführen.

## Tests

Isolierte Fixtures, kein Löschen echter USB-Daten:

```sh
PYTHONDONTWRITEBYTECODE=1 python3 Tests/backup_usb_test.py
PYTHONDONTWRITEBYTECODE=1 python3 Tests/umami_backup_export_test.py
PYTHONDONTWRITEBYTECODE=1 python3 Tests/startskripte_test.py
bash -n backup-usb.sh
```

Die Regressionstests der WebApp (Notizen, Freischaltung des eigenen
Sprachmodells, Uno) laufen als Konsolenprogramm — **nicht** mit `dotnet test`,
das Projekt benutzt kein Testframework und `dotnet test` meldet dann klaglos
Erfolg, ohne irgendetwas auszuführen:

```sh
cd Tests/Spiele.Regression && dotnet run
```

Auf dem Server dabei an Knoten 0 binden, damit das Sprachmodell ungestört
bleibt:

```sh
cd ~/KI-Ordner/Karteikarten\ App/Tests/Spiele.Regression
taskset -c 0-47,96-143 dotnet run
```
