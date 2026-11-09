#!/usr/bin/env python3
"""Persistente lokale App-Konfiguration vollständig für das Archiv bereitstellen."""
import argparse
import json
import os
from pathlib import Path
import shutil


def copy_tree(source, target):
    if source.is_symlink():
        raise RuntimeError(f"Konfigurationsordner ist ein symbolischer Link: {source}")
    for path in source.rglob("*"):
        if path.is_symlink():
            raise RuntimeError(f"Symbolischer Link in externer Konfiguration: {path}")
    shutil.copytree(source, target)


def collect_tunnel(home, output):
    """Cloudflare-Tunnel sichern: ohne diese Dateien bleibt die Domain nach einem
    Datenverlust unerreichbar, denn die Zugangsdatei lässt sich nicht neu abrufen."""
    folder = home / ".cloudflared"
    config = folder / "config.yml"
    if not folder.is_dir() or folder.is_symlink():
        raise RuntimeError(f"Cloudflare-Tunnel-Konfiguration fehlt: {folder}")
    if not config.is_file() or config.is_symlink() or config.stat().st_size == 0:
        raise RuntimeError(f"Tunnel-Konfiguration fehlt: {config}")
    credentials = ""
    for line in config.read_text().splitlines():
        key, separator, value = line.partition(":")
        if separator and key.strip() == "credentials-file":
            credentials = value.strip().strip("\"'")
    if not credentials:
        raise RuntimeError(f"In {config} fehlt der Eintrag credentials-file.")
    path = Path(credentials)
    if not path.is_file() or path.is_symlink() or path.stat().st_size == 0:
        raise RuntimeError(f"Zugangsdatei des Tunnels fehlt: {path}")
    target = output / "cloudflared"
    copy_tree(folder, target)
    # Liegt die Zugangsdatei außerhalb des Ordners, wäre sie sonst nicht im Archiv.
    if path.parent != folder:
        shutil.copy2(path, target / path.name)


def collect(home, output):
    private = home / ".config/blueprinthub"
    required = ("umami.json", "umami.env", "umami-einrichtung.json",
                "backup-empfaenger.txt", "backup-public.asc")
    for name in required:
        path = private / name
        if not path.is_file() or path.is_symlink() or path.stat().st_size == 0:
            raise RuntimeError(f"Erforderliche private Konfiguration fehlt: {path}")
    # Keine Secrets anzeigen; JSON muss lesbar und die aktive Integration enthalten sein.
    with (private / "umami.json").open() as source:
        if not isinstance(json.load(source), dict):
            raise RuntimeError("Ungültige private Umami-Konfiguration.")
    output.mkdir(mode=0o700, parents=True, exist_ok=True)
    copy_tree(private, output / "blueprinthub")
    protection = home / ".aspnet/DataProtection-Keys"
    if not protection.is_dir():
        raise RuntimeError(f"ASP.NET-DataProtection-Schlüssel fehlen: {protection}")
    copy_tree(protection, output / "DataProtection-Keys")
    quelle = home / "Schreibtisch"
    if quelle.is_dir() and not quelle.is_symlink():
        desktop = output / "desktop"
        desktop.mkdir(mode=0o700)
        for name in ("Karteikarten-App.desktop", "Karteikarten-WebApp.desktop"):
            source = quelle / name
            if not source.is_file() or source.is_symlink():
                raise RuntimeError(f"Desktop-Verknüpfung fehlt: {source}")
            shutil.copy2(source, desktop / name)
    elif quelle.exists():
        raise RuntimeError(f"Der Schreibtischordner ist kein Verzeichnis: {quelle}")
    caddy = Path("/etc/caddy/Caddyfile")
    if not caddy.is_file() or caddy.is_symlink():
        raise RuntimeError("Caddy-Konfiguration fehlt oder ist ein symbolischer Link.")
    shutil.copy2(caddy, output / "Caddyfile")
    collect_tunnel(home, output)
    units = home / ".config/systemd/user"
    for name in ("kartei-app.service", "blueprinthub.service",
                 "blueprinthub-tunnel.service"):
        service = units / name
        if service.is_file():
            if service.is_symlink():
                raise RuntimeError(f"Die Dienstdatei darf kein symbolischer Link sein: {name}")
            shutil.copy2(service, output / name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("ziel", type=Path)
    args = parser.parse_args()
    os.umask(0o077)
    try:
        collect(Path.home(), args.ziel)
    except (OSError, RuntimeError, ValueError) as error:
        raise SystemExit(f"Konfigurationssicherung fehlgeschlagen: {error}") from error
