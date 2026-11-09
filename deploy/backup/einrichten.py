#!/usr/bin/env python3
"""Eigener GPG-Schlüssel für unbeaufsichtigte, verschlüsselte USB-Sicherungen."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


def gpg(home, *args, data=None):
    return subprocess.run(
        ["gpg", "--homedir", str(home), "--batch", "--no-tty", "--pinentry-mode",
         "loopback", "--passphrase", "", *args],
        input=data, stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=True,
    ).stdout


def agent_beenden(home):
    subprocess.run(["gpgconf", "--homedir", str(home), "--kill", "gpg-agent"],
                   check=True, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def wiederherstellung_geprueft(schluesselkopie, chiffrat, klartext, versuche=4):
    """Entschlüsselt das Chiffrat allein aus der Schlüsselkopie.

    Jeder Versuch läuft in einem eigenen, frisch importierten Schlüsselbund.
    GnuPG 2.4 lässt einen eben importierten Geheimschlüssel je nach Pfad des
    Prüfordners als "Bad secret key" scheitern; ein kurzer Ordnername und ein
    Neustart von gpg-agent umgehen das zuverlässig. Nur ein erfolgreicher
    Durchlauf gilt als Nachweis, Fehlversuche allein beweisen nichts.
    """
    for versuch in range(versuche):
        with tempfile.TemporaryDirectory(prefix="bh-") as directory:
            fresh = Path(directory)
            fresh.chmod(0o700)
            try:
                gpg(fresh, "--import", data=schluesselkopie)
                agent_beenden(fresh)
                if gpg(fresh, "--decrypt", data=chiffrat) == klartext:
                    return True
            except subprocess.CalledProcessError:
                if versuch == versuche - 1:
                    raise
            finally:
                agent_beenden(fresh)
    return False


def private_file(path, data):
    path.parent.mkdir(parents=True, exist_ok=True, mode=0o700)
    if path.exists() or path.is_symlink():
        if path.is_symlink() or path.read_bytes() != data:
            raise RuntimeError(f"Vorhandene Datei wird nicht überschrieben: {path}")
        path.chmod(0o600)
        return
    with path.open("xb") as target:
        target.write(data)
    path.chmod(0o600)


def setup(home):
    if os.geteuid() == 0:
        raise RuntimeError("Als normaler Benutzer ausführen, nicht mit sudo.")
    if not shutil.which("gpg"):
        raise RuntimeError("GnuPG fehlt. Bitte zuerst gpg installieren.")
    key_home = home / ".local/share/blueprinthub-backup-schluessel"
    if key_home.is_symlink():
        raise RuntimeError("Der Schlüsselordner darf kein symbolischer Link sein.")
    key_home.mkdir(parents=True, exist_ok=True, mode=0o700)
    key_home.chmod(0o700)
    listed = gpg(key_home, "--with-colons", "--list-secret-keys").decode()
    fingerprints = [line.split(":")[9] for line in listed.splitlines() if line.startswith("fpr:")]
    if not fingerprints:
        gpg(key_home, "--quick-generate-key", "BlueprintHub USB-Sicherung",
            "future-default", "default", "0")
        listed = gpg(key_home, "--with-colons", "--list-secret-keys").decode()
        fingerprints = [line.split(":")[9] for line in listed.splitlines() if line.startswith("fpr:")]
    primary = [line for line in listed.splitlines() if line.startswith("sec:")]
    if len(primary) != 1 or not fingerprints:
        raise RuntimeError("Im eigenen Schlüsselordner muss genau ein Hauptschlüssel liegen.")
    fingerprint = fingerprints[0]
    config = home / ".config/blueprinthub"
    config.mkdir(parents=True, exist_ok=True, mode=0o700)
    config.chmod(0o700)
    public = gpg(key_home, "--armor", "--export", fingerprint)
    secret = gpg(key_home, "--armor", "--export-secret-keys", fingerprint)
    if not public or not secret:
        raise RuntimeError("Der Wiederherstellungsschlüssel konnte nicht exportiert werden.")
    private_file(config / "backup-empfaenger.txt", (fingerprint + "\n").encode())
    private_file(config / "backup-public.asc", public)
    recovery = home / "BlueprintHub-Wiederherstellungsschluessel.asc"
    private_file(recovery, secret)
    # Tatsächliche Wiederherstellung allein aus der separat aufbewahrten Kopie.
    sample = b"BlueprintHub: Wiederherstellungsschluessel geprueft."
    encrypted = gpg(key_home, "--trust-model", "always", "--recipient", fingerprint,
                    "--encrypt", data=sample)
    if not wiederherstellung_geprueft(recovery.read_bytes(), encrypted, sample):
        raise RuntimeError("Die Entschlüsselungsprüfung ist fehlgeschlagen.")
    print("Verschlüsselung und Wiederherstellung aus der Schlüsselkopie erfolgreich geprüft.")
    print(f"Wiederherstellungsschlüssel: {recovery}")
    print("Diese Datei getrennt vom USB-Backup sicher aufbewahren. Nicht öffentlich teilen.")
    print("Ohne diesen Schlüssel sind die verschlüsselten Archive nach PC-Verlust unlesbar.")
    print("Der lokale Schlüssel ist für automatische Prüfungen ohne Passwort nutzbar; "
          "Linux-Konto und PC-Datenträger entsprechend schützen.")


if __name__ == "__main__":
    argparse.ArgumentParser(description=__doc__).parse_args()
    os.umask(0o077)
    try:
        setup(Path.home())
    except (OSError, RuntimeError, subprocess.CalledProcessError) as error:
        # GPG-Standardfehler können Pfade enthalten, niemals Schlüsselmaterial ausgeben.
        raise SystemExit(f"Schlüsseleinrichtung fehlgeschlagen: {error}") from error
