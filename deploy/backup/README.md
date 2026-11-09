# Umami-Exporter für die verschlüsselte Vollsicherung

`backup-usb.sh` darf nicht selbst mit Docker sprechen. Stattdessen gibt es genau
einen root-eigenen Befehl, der einen **geprüften** PostgreSQL-Custom-Dump der
Umami-Datenbank auf die Standardausgabe schreibt:

```
/usr/local/sbin/blueprinthub-umami-export
```

## Einmalige Einrichtung

```sh
sudo python3 deploy/backup/umami-installieren.py
```

Der Installer legt an:

- `/usr/local/sbin/blueprinthub-umami-export` (root:root, 0755, atomar ersetzt).
  Der Pfad zum `docker`-Programm wird bei der Installation fest eingesetzt.
- `/etc/sudoers.d/blueprinthub-umami-export` mit **genau einer** Regel für den
  aufrufenden Benutzer:
  `<benutzer> ALL=(root) NOPASSWD: /usr/local/sbin/blueprinthub-umami-export ""`

Das abschließende `""` erlaubt ausschließlich den **argumentlosen** Aufruf. Die
Regel wird vor dem Aktivieren mit `visudo --check` geprüft und erst danach
atomar an ihren Platz verschoben; eine ungültige Datei wird verworfen statt
sudo unbrauchbar zu machen. Anschließend prüft der Installer mit
`sudo --list --user <benutzer>`, dass die Freigabe wirklich greift.

Wiederholte Ausführung ist unschädlich und erneuert nur Exporter und Regel.

## Was der Exporter tut

1. Lehnt Argumente ab und besteht auf root über die vorgesehene sudo-Regel.
2. Entfernt geerbte Variablen wie `DOCKER_HOST`, `DOCKER_CONTEXT` und die
   `PG*`-Variablen und setzt einen festen `PATH`. Der Zielsocket lässt sich
   dadurch nicht über die Umgebung umbiegen.
3. Sucht über die Compose-Label (`com.docker.compose.project=blueprinthub-umami`,
   `service=db`) **genau einen** laufenden Datenbankcontainer.
4. Schreibt `pg_dump --format=custom` zunächst in ein privates Verzeichnis unter
   `/var/tmp` (0700, nur root), niemals direkt auf die Standardausgabe.
5. Prüft Größe und `PGDMP`-Kennung.
6. Spielt den Dump in einer **eigenen temporären Datenbank**
   (`umami_pruefung_<zufall>`, `TEMPLATE template0`) im selben Container mit
   `pg_restore --exit-on-error` wirklich ein und vergleicht den Tabellenbestand
   mit der produktiven Datenbank. Die produktive Datenbank wird dabei nicht
   verändert. Die Prüfdatenbank wird auch im Fehlerfall gelöscht.
7. Gibt den Dump erst nach bestandener Prüfung auf der Standardausgabe aus und
   räumt das temporäre Verzeichnis auf.

Jede Abweichung führt zu einem Fehlerstatus und einer Meldung auf der
Standardfehlerausgabe. `backup-usb.sh` bricht dann ab, ohne ein unvollständiges
Archiv zu veröffentlichen.

## Voraussetzungen

Der Umami-Stack muss laufen, sonst findet der Exporter keinen Container:

```sh
sudo docker compose --env-file "$HOME/.config/blueprinthub/umami.env" \
    -f deploy/umami/compose.yaml up -d
```

## Bewusst nicht enthalten

- Keine Mitgliedschaft in der `docker`-Gruppe und kein allgemeiner
  `sudo docker`-Freibrief.
- Kein zusätzlicher Dienst, kein Timer und keine Autostart-Änderung.
- Keine Zugangsdaten im Projektordner; der Exporter nutzt den lokalen
  Unix-Socket des Containers als Betriebssystembenutzer `postgres`.
