#!/usr/bin/env python3
"""Einmalige Administratorfreigabe für den geprüften Umami-Export.

Installiert einen root-eigenen, fest verdrahteten Exporter unter
/usr/local/sbin/blueprinthub-umami-export und genau eine argumentlose
NOPASSWD-Regel dafür. Kein allgemeiner Docker-Zugriff, keine Docker-Gruppe und
kein zusätzlicher Hintergrunddienst. Wiederholte Ausführung ist unschädlich.

Aufruf: sudo python3 deploy/backup/umami-installieren.py
"""
import argparse
import os
from pathlib import Path
import pwd
import shutil
import subprocess
import sys
import tempfile

EXPORTER = Path("/usr/local/sbin/blueprinthub-umami-export")
SUDOERS = Path("/etc/sudoers.d/blueprinthub-umami-export")
COMPOSE_PROJEKT = "blueprinthub-umami"

# Der Exporter wird ohne Argumente und ohne vererbte Umgebung aufgerufen. Der
# Docker-Pfad wird bei der Installation fest eingesetzt, damit weder PATH noch
# DOCKER_HOST den Zielsocket umbiegen können.
EXPORTER_VORLAGE = '''#!/usr/bin/python3
"""Geprüfter PostgreSQL-Custom-Dump der Umami-Datenbank auf die Standardausgabe.

Root-eigen und ausschließlich argumentlos über eine einzelne sudo-Regel
aufrufbar. Vor der Ausgabe wird der Dump in einer eigenen temporären Datenbank
im selben Container tatsächlich wiederhergestellt. Die produktive Umami-
Datenbank wird dabei nicht verändert.
"""
import os
import secrets
import shutil
import subprocess
import sys
import tempfile

DOCKER = "@DOCKER@"
PROJEKT = "@PROJEKT@"
DIENST = "db"
DATENBANK = "umami"
BENUTZER = "umami"


def fehler(meldung):
    raise SystemExit(f"Umami-Export fehlgeschlagen: {meldung}")


def docker(*argumente, eingabe=None, ausgabe=None, pruefen=True):
    ergebnis = subprocess.run([DOCKER, *argumente], stdin=eingabe, stdout=ausgabe,
                              stderr=subprocess.PIPE, check=False)
    if pruefen and ergebnis.returncode:
        meldung = ergebnis.stderr.decode(errors="replace").strip().splitlines()
        fehler(meldung[-1] if meldung else f"docker {argumente[0]} endete mit {ergebnis.returncode}")
    return ergebnis


def container():
    ergebnis = docker("ps", "--quiet", "--filter", "status=running",
                      "--filter", f"label=com.docker.compose.project={PROJEKT}",
                      "--filter", f"label=com.docker.compose.service={DIENST}",
                      ausgabe=subprocess.PIPE)
    gefunden = ergebnis.stdout.decode().split()
    if not gefunden:
        fehler(f"Kein laufender {PROJEKT}-{DIENST}-Container. Umami-Stack zuerst starten.")
    if len(gefunden) > 1:
        fehler("Mehrere Datenbankcontainer gefunden; Umami-Stack bereinigen.")
    return gefunden[0]


def psql(cid, datenbank, befehl):
    ergebnis = docker("exec", "--user", "postgres", cid, "psql", "--no-psqlrc",
                      "--quiet", "--no-align", "--tuples-only",
                      "--set", "ON_ERROR_STOP=1", "-U", BENUTZER, "-d", datenbank,
                      "-c", befehl, ausgabe=subprocess.PIPE)
    return ergebnis.stdout.decode()


def tabellen(cid, datenbank):
    ausgabe = psql(cid, datenbank, "SELECT table_name FROM information_schema.tables "
                                   "WHERE table_schema = 'public' ORDER BY table_name")
    return sorted(zeile for zeile in ausgabe.split() if zeile)


def pruefwiederherstellung(cid, pfad):
    """Dump in einer eigenen leeren Datenbank wirklich einspielen und vergleichen."""
    erwartet = tabellen(cid, DATENBANK)
    if not erwartet:
        fehler("Die produktive Umami-Datenbank enthält keine Tabellen.")
    pruefdatenbank = "umami_pruefung_" + secrets.token_hex(8)
    psql(cid, "postgres", f'CREATE DATABASE "{pruefdatenbank}" TEMPLATE template0')
    try:
        with open(pfad, "rb") as quelle:
            docker("exec", "--interactive", "--user", "postgres", cid, "pg_restore",
                   "--exit-on-error", "--no-owner", "--no-acl", "-U", BENUTZER,
                   "-d", pruefdatenbank, eingabe=quelle, ausgabe=subprocess.DEVNULL)
        if tabellen(cid, pruefdatenbank) != erwartet:
            fehler("Die Testwiederherstellung ergab einen anderen Tabellenbestand.")
    finally:
        psql(cid, "postgres", f'DROP DATABASE IF EXISTS "{pruefdatenbank}"')


def main():
    if len(sys.argv) != 1:
        fehler("Dieser Befehl nimmt keine Argumente entgegen.")
    if os.geteuid() != 0:
        fehler("Nur über die vorgesehene sudo-Regel aufrufbar.")
    # Keine vererbte Umgebung verwenden; DOCKER_HOST o.ä. dürfen nicht wirken.
    for name in ("DOCKER_HOST", "DOCKER_CONTEXT", "DOCKER_CONFIG",
                 "DOCKER_TLS_VERIFY", "DOCKER_CERT_PATH", "PGSERVICEFILE",
                 "PGPASSFILE", "PGHOST", "PGPORT", "PGUSER", "PGPASSWORD"):
        os.environ.pop(name, None)
    os.environ["PATH"] = "/usr/sbin:/usr/bin:/sbin:/bin"
    os.umask(0o077)
    cid = container()
    # Der Dump entsteht zuerst privat auf der Platte, damit er vor der Ausgabe
    # vollständig geprüft werden kann.
    ordner = tempfile.mkdtemp(prefix="blueprinthub-umami-export.", dir="/var/tmp")
    try:
        pfad = os.path.join(ordner, "umami.dump")
        with open(pfad, "wb") as ziel:
            docker("exec", "--user", "postgres", cid, "pg_dump", "--format=custom",
                   "-U", BENUTZER, "-d", DATENBANK, ausgabe=ziel)
        if os.path.getsize(pfad) == 0:
            fehler("Der erzeugte Dump ist leer.")
        with open(pfad, "rb") as quelle:
            if quelle.read(5) != b"PGDMP":
                fehler("Der erzeugte Dump ist kein PostgreSQL-Custom-Dump.")
        pruefwiederherstellung(cid, pfad)
        with open(pfad, "rb") as quelle:
            shutil.copyfileobj(quelle, sys.stdout.buffer)
        sys.stdout.buffer.flush()
    finally:
        shutil.rmtree(ordner, ignore_errors=True)


if __name__ == "__main__":
    main()
'''

SUDOERS_VORLAGE = (
    "# BlueprintHub: einzige Freigabe für den geprüften Umami-Export.\n"
    "# Ausschließlich argumentlos; kein allgemeiner Docker-Zugriff.\n"
    "{benutzer} ALL=(root) NOPASSWD: {exporter} \"\"\n"
)


def aufrufenden_benutzer():
    name = os.environ.get("SUDO_USER")
    if not name or name == "root":
        raise RuntimeError("Bitte mit sudo als normaler Benutzer ausführen, "
                           "nicht direkt in einer root-Sitzung.")
    try:
        eintrag = pwd.getpwnam(name)
    except KeyError as fehler:
        raise RuntimeError(f"Unbekannter Benutzer: {name}") from fehler
    if eintrag.pw_uid == 0:
        raise RuntimeError("Der aufrufende Benutzer darf nicht root sein.")
    return eintrag.pw_name


def root_datei_schreiben(pfad, inhalt, rechte):
    """Atomar und erst nach vollständigem Schreiben sichtbar machen."""
    temporaer = pfad.with_name(pfad.name + ".neu")
    deskriptor = os.open(temporaer, os.O_WRONLY | os.O_CREAT | os.O_TRUNC, 0o600)
    try:
        with os.fdopen(deskriptor, "w", encoding="utf-8") as datei:
            datei.write(inhalt)
            datei.flush()
            os.fsync(datei.fileno())
        os.chown(temporaer, 0, 0)
        os.chmod(temporaer, rechte)
        os.replace(temporaer, pfad)
    except BaseException:
        temporaer.unlink(missing_ok=True)
        raise


def exporter_installieren():
    docker = shutil.which("docker", path="/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin")
    if not docker:
        raise RuntimeError("Docker wurde nicht gefunden. Zuerst Docker mit Compose installieren.")
    if '"' in docker or "\\" in docker:
        raise RuntimeError(f"Unerwarteter Docker-Pfad: {docker}")
    if EXPORTER.is_symlink():
        raise RuntimeError(f"Der Exporter darf kein symbolischer Link sein: {EXPORTER}")
    EXPORTER.parent.mkdir(parents=True, exist_ok=True)
    inhalt = EXPORTER_VORLAGE.replace("@DOCKER@", docker).replace("@PROJEKT@", COMPOSE_PROJEKT)
    root_datei_schreiben(EXPORTER, inhalt, 0o755)
    return docker


def sudoers_installieren(benutzer):
    if SUDOERS.is_symlink():
        raise RuntimeError(f"Die sudo-Regel darf kein symbolischer Link sein: {SUDOERS}")
    regel = SUDOERS_VORLAGE.format(benutzer=benutzer, exporter=EXPORTER)
    with tempfile.NamedTemporaryFile("w", encoding="utf-8", prefix="blueprinthub-sudoers.",
                                     dir="/etc/sudoers.d", delete=False) as datei:
        pruefpfad = Path(datei.name)
        datei.write(regel)
    try:
        os.chmod(pruefpfad, 0o440)
        pruefung = subprocess.run(["visudo", "--check", "--quiet", "--file", str(pruefpfad)],
                                  capture_output=True, text=True, check=False)
        if pruefung.returncode:
            raise RuntimeError("Die erzeugte sudo-Regel ist ungültig und wurde verworfen: "
                               + (pruefung.stderr.strip() or pruefung.stdout.strip()))
        os.chown(pruefpfad, 0, 0)
        os.replace(pruefpfad, SUDOERS)
    finally:
        pruefpfad.unlink(missing_ok=True)


def freigabe_pruefen(benutzer):
    pruefung = subprocess.run(
        ["sudo", "--non-interactive", "--list", "--user", benutzer, str(EXPORTER)],
        capture_output=True, text=True, check=False)
    if pruefung.returncode:
        raise RuntimeError("Die Freigabe wurde geschrieben, greift aber nicht. "
                           "Bitte /etc/sudoers auf eine spätere, widersprechende Regel prüfen.")


def main():
    argparse.ArgumentParser(description=__doc__).parse_args()
    if os.geteuid() != 0:
        raise RuntimeError("Bitte mit sudo ausführen: sudo python3 "
                           "deploy/backup/umami-installieren.py")
    if not shutil.which("visudo"):
        raise RuntimeError("visudo fehlt; die sudo-Regel kann nicht geprüft werden.")
    os.umask(0o022)
    benutzer = aufrufenden_benutzer()
    docker = exporter_installieren()
    sudoers_installieren(benutzer)
    freigabe_pruefen(benutzer)
    print(f"Exporter installiert: {EXPORTER} (root:root, 0755, Docker: {docker})")
    print(f"Einzige Freigabe für {benutzer}: argumentloser Aufruf ohne Passwort.")
    print("Kein allgemeiner Docker-Zugriff, keine Docker-Gruppe, kein Hintergrunddienst.")
    print("Geprüft wird bei jedem Export: PGDMP-Format und echte Wiederherstellung")
    print("in einer eigenen temporären Datenbank; die produktive bleibt unverändert.")
    print("Jetzt als normaler Benutzer sichern: ./backup-usb.sh --voll")


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, OSError, subprocess.CalledProcessError) as fehler:
        print(f"Installation fehlgeschlagen: {fehler}", file=sys.stderr)
        sys.exit(1)
