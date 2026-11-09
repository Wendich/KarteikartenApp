#!/usr/bin/env python3
"""Lokale Umami-Einrichtung; Zugangsdaten bleiben ausserhalb des Workspaces."""
import argparse
import json
import os
from pathlib import Path
import secrets
import subprocess
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid

ORDNER = Path.home() / ".config" / "blueprinthub"
ZUSTAND = ORDNER / "umami-einrichtung.json"
UMGEBUNG = ORDNER / "umami.env"
KONFIGURATION = ORDNER / "umami.json"
COMPOSE = Path(__file__).with_name("compose.yaml")
BASIS = "http://127.0.0.1:3000"


def privat_schreiben(pfad, text):
    temporaer = pfad.with_name(pfad.name + ".tmp")
    descriptor = os.open(temporaer, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    with os.fdopen(descriptor, "w", encoding="utf-8") as datei:
        datei.write(text)
    os.replace(temporaer, pfad)
    os.chmod(pfad, 0o600)


def json_schreiben(pfad, daten):
    privat_schreiben(pfad, json.dumps(daten, indent=2) + "\n")


def vorbereiten():
    if os.getuid() == 0:
        raise RuntimeError("Als normaler Benutzer starten, nicht mit sudo. Nur Docker fragt bei Bedarf nach sudo.")
    ORDNER.mkdir(parents=True, exist_ok=True, mode=0o700)
    os.chmod(ORDNER, 0o700)
    if ZUSTAND.exists():
        daten = json.loads(ZUSTAND.read_text(encoding="utf-8"))
    else:
        if UMGEBUNG.exists() or KONFIGURATION.exists():
            raise RuntimeError("Vorhandene Umami-Konfiguration ohne Einrichtungszustand. Nichts wurde überschrieben.")
        daten = {
            "adminPasswort": secrets.token_hex(24),
            "dienstPasswort": secrets.token_hex(24),
            "dienstId": str(uuid.uuid4()),
            "websiteId": str(uuid.uuid4()),
            "datenbankPasswort": secrets.token_hex(24),
            "appSecret": secrets.token_hex(32),
            "zweiFaktorSchluessel": secrets.token_hex(32),
        }
        json_schreiben(ZUSTAND, daten)
    for feld in ("adminPasswort", "dienstPasswort", "dienstId", "websiteId",
                 "datenbankPasswort", "appSecret", "zweiFaktorSchluessel"):
        if not isinstance(daten.get(feld), str) or not daten[feld]:
            raise RuntimeError("Einrichtungszustand unvollständig. Bestehende Daten nicht überschrieben.")
    os.chmod(ZUSTAND, 0o600)
    inhalt = (
        f"POSTGRES_PASSWORD={daten['datenbankPasswort']}\n"
        f"APP_SECRET={daten['appSecret']}\n"
        f"TWO_FACTOR_ENCRYPTION_KEY={daten['zweiFaktorSchluessel']}\n"
    )
    if UMGEBUNG.exists() and UMGEBUNG.read_text(encoding="utf-8") != inhalt:
        raise RuntimeError("Docker-Zugangsdaten unterscheiden sich vom Einrichtungszustand. Bitte manuell prüfen.")
    if not UMGEBUNG.exists():
        privat_schreiben(UMGEBUNG, inhalt)
    os.chmod(UMGEBUNG, 0o600)
    return daten


def api(pfad, daten=None, token=None):
    headers = {"Accept": "application/json"}
    if daten is not None:
        headers["Content-Type"] = "application/json"
    if token:
        headers["Authorization"] = "Bearer " + token
    anfrage = urllib.request.Request(
        BASIS + pfad,
        data=json.dumps(daten).encode() if daten is not None else None,
        headers=headers,
    )
    # Keine Proxy-Umgebungsvariablen oder Weiterleitungen fuer lokale Zugangsdaten.
    class KeineWeiterleitung(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None

    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), KeineWeiterleitung())
    with opener.open(anfrage, timeout=10) as antwort:
        inhalt = antwort.read(1024 * 1024)
        return json.loads(inhalt) if inhalt else {}


def anmelden(name, passwort):
    antwort = api("/api/auth/login", {"username": name, "password": passwort})
    if not isinstance(antwort.get("token"), str) or not antwort["token"]:
        raise RuntimeError("Umami lieferte kein Anmeldetoken. Bei 2FA einen separaten Dienstbenutzer verwenden.")
    return antwort


def bootstrap(daten):
    for versuch in range(90):
        try:
            api("/api/heartbeat")
            break
        except (urllib.error.URLError, TimeoutError) as fehler:
            if isinstance(fehler, urllib.error.HTTPError):
                fehler.close()
            if versuch == 89:
                raise RuntimeError("Umami wurde nicht rechtzeitig bereit. Docker-Logs prüfen.")
            time.sleep(2)
    try:
        admin = anmelden("admin", daten["adminPasswort"])
    except urllib.error.HTTPError as fehler:
        fehler.close()
        if fehler.code != 401:
            raise
        admin = anmelden("admin", "umami")
        api("/api/users/" + admin["user"]["id"], {"password": daten["adminPasswort"]}, admin["token"])
        admin = anmelden("admin", daten["adminPasswort"])
    try:
        bestehender_dienst = api("/api/users/" + daten["dienstId"], token=admin["token"])
    except urllib.error.HTTPError as fehler:
        fehler.close()
        if fehler.code != 404:
            raise
        bestehender_dienst = None
    # Umami 3.4.1 liefert fuer unbekannte Benutzer HTTP 200 mit JSON null.
    if bestehender_dienst is None:
        api("/api/users", {
            "id": daten["dienstId"], "username": "blueprinthub-statistik",
            "password": daten["dienstPasswort"], "role": "user",
        }, admin["token"])
    elif not isinstance(bestehender_dienst, dict) or bestehender_dienst.get("id") != daten["dienstId"]:
        raise RuntimeError("Umami lieferte einen unerwarteten Dienstbenutzer. Keine bestehenden Benutzer verändert.")
    dienst = anmelden("blueprinthub-statistik", daten["dienstPasswort"])
    websites = api("/api/websites", token=dienst["token"])
    if not isinstance(websites, dict) or not isinstance(websites.get("data"), list):
        raise RuntimeError("Umami lieferte keine gültige Website-Liste.")
    if not any(website.get("id") == daten["websiteId"] for website in websites["data"]):
        api("/api/websites", {
            "id": daten["websiteId"], "name": "BlueprintHub", "domain": "blueprinthub.org",
        }, dienst["token"])
    json_schreiben(KONFIGURATION, {"Umami": {
        "Aktiv": True, "BasisUrl": BASIS + "/", "Domain": "blueprinthub.org",
        "WebsiteId": daten["websiteId"], "Benutzername": "blueprinthub-statistik",
        "Passwort": daten["dienstPasswort"],
    }})


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--vorbereiten", action="store_true", help="Nur private Konfiguration erzeugen; keine Container starten.")
    args = parser.parse_args()
    daten = vorbereiten()
    if args.vorbereiten:
        print("Private Docker-Konfiguration vorbereitet. Noch keine Erfassung aktiviert.")
        print("Zum Starten ohne --vorbereiten ausführen:", Path(__file__).resolve())
        return
    docker = ["docker"]
    pruefung = subprocess.run(docker + ["info", "--format", "{{.ServerVersion}}"],
                             stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False)
    if pruefung.returncode:
        docker = ["sudo", "docker"]
        print("Docker benötigt Administratorrechte; sudo fragt im Terminal nach deinem Passwort.", flush=True)
    subprocess.run(docker + ["compose", "--env-file", str(UMGEBUNG), "-f", str(COMPOSE),
                            "up", "-d", "--wait", "--wait-timeout", "240"], check=True)
    bootstrap(daten)
    print("Umami eingerichtet. Webapp unter demselben Linux-Benutzer neu starten.")
    print("In der Webapp als ADM: /statistik")
    print("Separates lokales Dashboard: http://127.0.0.1:3000 (Benutzer: admin)")
    print("Das zufällige Dashboard-Passwort steht nur lokal unter adminPasswort in:", ZUSTAND)
    print("Keine öffentliche Dashboard-Freigabe und keine Änderungen am Reverse Proxy vorgenommen.")


if __name__ == "__main__":
    try:
        main()
    except (RuntimeError, OSError, ValueError, KeyError, subprocess.CalledProcessError) as fehler:
        if isinstance(fehler, urllib.error.HTTPError):
            fehler.close()
            route = urllib.parse.urlsplit(fehler.url).path
            print(f"Einrichtung fehlgeschlagen: Umami-API HTTP {fehler.code} bei {route}. Keine Zugangsdaten ausgegeben.", file=sys.stderr)
        else:
            print(f"Einrichtung fehlgeschlagen: {fehler}", file=sys.stderr)
        sys.exit(1)
