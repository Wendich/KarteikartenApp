#!/usr/bin/env python3
"""LibreChat auf demselben Server vorbereiten, starten und freischalten."""
import argparse
import http.client
import json
import os
from pathlib import Path
import re
import shutil
import sqlite3
import subprocess
import time
import urllib.request

HOME = Path.home()
PRIVATE = HOME / ".config/blueprinthub"
RUNTIME = HOME / ".local/share/blueprinthub/librechat"
CONFIG = PRIVATE / "librechat.json"
ENV = PRIVATE / "librechat.env"
QUELLE = Path(__file__).resolve().parent


def speichern(pfad, inhalt):
    zwischen = pfad.with_name(pfad.name + ".neu")
    with zwischen.open("w") as datei:
        datei.write(inhalt)
        datei.flush()
        os.fsync(datei.fileno())
    zwischen.chmod(0o600)
    zwischen.replace(pfad)


def compose(*argumente, **kwargs):
    return subprocess.run(["docker", "compose", "--project-directory", str(RUNTIME),
                           *argumente], check=True, **kwargs)


def bereit():
    with urllib.request.urlopen("http://127.0.0.1:3080/api/config", timeout=10) as antwort:
        if antwort.status != 200:
            raise RuntimeError("LibreChat ist noch nicht bereit.")

def anmeldung_bereit():
    verbindung = http.client.HTTPConnection("127.0.0.1", 3080, timeout=10)
    try:
        verbindung.request("GET", "/oauth/openid", headers={
            "Host": "chat.blueprinthub.org", "X-Forwarded-Proto": "https"})
        antwort = verbindung.getresponse()
        antwort.read()
        return antwort.status == 302 and (antwort.getheader("Location") or "").startswith(
            "https://blueprinthub.org/connect/authorize?")
    finally:
        verbindung.close()


def vorbereiten(image):
    import secrets
    PRIVATE.mkdir(parents=True, mode=0o700, exist_ok=True)
    RUNTIME.mkdir(parents=True, mode=0o700, exist_ok=True)
    for name in ("uploads", "logs", "data", "skills"):
        (RUNTIME / name).mkdir(mode=0o700, exist_ok=True)
    if not CONFIG.exists() and not ENV.exists():
        if not image:
            raise RuntimeError("Beim ersten Einrichten ist --image erforderlich.")
        signatur = PRIVATE / "librechat-signatur.pem"
        if signatur.exists():
            raise RuntimeError("Signaturdatei existiert ohne vollstaendige Konfiguration; nicht ueberschrieben.")
        subprocess.run(["openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt",
                        "rsa_keygen_bits:3072", "-out", str(signatur)],
                       check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
        signatur.chmod(0o600)
        secret = secrets.token_hex(32)
        optionen = {
            "Aktiv": False, "Issuer": "https://blueprinthub.org/",
            "ChatUrl": "https://chat.blueprinthub.org/", "ClientSecret": secret,
            "SignaturDatei": str(signatur), "Verschluesselung": secrets.token_hex(32),
            "Datenbank": str(RUNTIME / "identitaet.db")
        }
        variablen = {
            "LIBRECHAT_IMAGE": image, "APP_UID": str(os.getuid()), "APP_GID": str(os.getgid()),
            "APP_CPUS": os.environ.get("BLUEPRINTHUB_CPUS", "0-47,96-143"),
            "NODE_ENV": "production", "PORT": "3080", "HOST": "127.0.0.1",
            "DOMAIN_CLIENT": "https://chat.blueprinthub.org",
            "DOMAIN_SERVER": "https://chat.blueprinthub.org",
            "APP_TITLE": "BlueprintHub LibreChat", "TRUST_PROXY": "1",
            "ALLOW_EMAIL_LOGIN": "false", "ALLOW_REGISTRATION": "false",
            "ALLOW_SOCIAL_LOGIN": "true", "ALLOW_SOCIAL_REGISTRATION": "true",
            "OPENID_ISSUER": optionen["Issuer"], "OPENID_CLIENT_ID": "blueprinthub-librechat",
            "OPENID_CLIENT_SECRET": secret, "OPENID_SESSION_SECRET": secrets.token_hex(32),
            "OPENID_CALLBACK_URL": "/oauth/openid/callback",
            "OPENID_SCOPE": "openid profile email offline_access website_api",
            "OPENID_USERNAME_CLAIM": "preferred_username",
            "OPENID_NAME_CLAIM": "name",
            "OPENID_EMAIL_CLAIM": "email",
            "OPENID_ADMIN_ROLE": "admin",
            "OPENID_ADMIN_ROLE_PARAMETER_PATH": "blueprinthub_role",
            "OPENID_ADMIN_ROLE_TOKEN_KIND": "id",
            "OPENID_REUSE_TOKENS": "true", "OPENID_GENERATE_NONCE": "true",
            "OPENID_REUSE_MAX_SESSION_AGE_MS": "0",
            "OPENID_DISCOVERY_RETRY_ATTEMPTS": "0", "OPENID_DISCOVERY_RETRY_DELAY_MS": "5000",
            "OPENID_USE_PKCE": "true", "OPENID_BUTTON_LABEL": "Mit BlueprintHub anmelden",
            "CREDS_KEY": secrets.token_hex(32), "CREDS_IV": secrets.token_hex(16),
            "JWT_SECRET": secrets.token_hex(32), "JWT_REFRESH_SECRET": secrets.token_hex(32),
            "MONGO_PASSWORD": secrets.token_hex(32), "MEILI_MASTER_KEY": secrets.token_hex(32),
            "OPENAI_API_KEY": "user_provided", "ANTHROPIC_API_KEY": "user_provided",
            "TAVILY_API_KEY": "user_provided", "ALLOW_PASSWORD_RESET": "false",
            "DEBUG_LOGGING": "false", "DEBUG_CONSOLE": "false",
            "SCHEDULES_SINGLE_PROCESS": "true",
        }
        speichern(ENV, "".join(f"{name}={wert}\n" for name, wert in variablen.items()))
        with sqlite3.connect(optionen["Datenbank"]) as db:
            db.execute("PRAGMA journal_mode=WAL")
        speichern(CONFIG, json.dumps({"LibreChat": optionen}, indent=2) + "\n")
    elif not CONFIG.exists() or not ENV.exists():
        raise RuntimeError("Unvollstaendige Einrichtung: JSON und .env muessen gemeinsam vorhanden sein.")
    elif image:
        inhalt = ENV.read_text()
        speichern(ENV, re.sub(r"(?m)^LIBRECHAT_IMAGE=.*$", "LIBRECHAT_IMAGE=" + image, inhalt))
    for name in ("compose.yaml", "librechat.yaml"):
        shutil.copy2(QUELLE / name, RUNTIME / name)
    verknuepfung = RUNTIME / ".env"
    if verknuepfung.is_symlink() and verknuepfung.resolve() != ENV:
        raise RuntimeError("Die Runtime-.env verweist auf eine unerwartete Datei.")
    if not verknuepfung.exists():
        verknuepfung.symlink_to(ENV)
    elif not verknuepfung.is_symlink():
        raise RuntimeError("Runtime-.env ist keine verwaltete Verknuepfung; nicht ueberschrieben.")
    compose("config", "--quiet")
    print("Private Konfiguration vorbereitet. Bestehende Schluessel bleiben erhalten.")


def starten():
    compose("pull", "--quiet")
    compose("up", "-d", "--wait", "--wait-timeout", "240")
    bereit()
    image = next(zeile.split("=", 1)[1] for zeile in ENV.read_text().splitlines()
                 if zeile.startswith("LIBRECHAT_IMAGE="))
    digest = subprocess.check_output(
        ["docker", "image", "inspect", image, "--format", "{{index .RepoDigests 0}}"],
        text=True).strip()
    if "@sha256:" not in digest:
        raise RuntimeError("Image konnte nicht auf einen unveraenderlichen Digest festgelegt werden.")
    speichern(ENV, re.sub(r"(?m)^LIBRECHAT_IMAGE=.*$", "LIBRECHAT_IMAGE=" + digest, ENV.read_text()))
    print("LibreChat bereit; Image-Digest fuer folgende Starts festgeschrieben.")


def routing():
    bereit()
    config = HOME / ".cloudflared/config.yml"
    inhalt = config.read_text()
    tunnel = re.search(r"(?m)^tunnel:\s*([a-f0-9-]+)\s*$", inhalt)
    if not tunnel:
        raise RuntimeError("Keine eindeutige Tunnel-ID in der vorhandenen Konfiguration.")
    hostname = "chat.blueprinthub.org"
    marker = "  - service: http_status:404"
    if hostname not in inhalt:
        if inhalt.count(marker) != 1:
            raise RuntimeError("Tunnel-Fallback ist nicht eindeutig; Routing nicht veraendert.")
        neu = inhalt.replace(marker,
            f"  - hostname: {hostname}\n    service: http://127.0.0.1:5000\n" + marker)
        temp = config.with_name("config.librechat-neu.yml")
        speichern(temp, neu)
        subprocess.run(["cloudflared", "tunnel", "--config", str(temp),
                        "ingress", "validate"], check=True)
        subprocess.run(["cloudflared", "tunnel", "route", "dns", tunnel[1], hostname], check=True)
        sicherung = config.with_name("config.vor-librechat.yml")
        if not sicherung.exists():
            shutil.copy2(config, sicherung)
        temp.replace(config)
    subprocess.run(["systemctl", "--user", "restart", "blueprinthub-tunnel.service"], check=True)
    print("Chat-Subdomain dem bestehenden Tunnel zugeordnet.")


def aktivieren(aktiv):
    if aktiv:
        bereit()
    config = json.loads(CONFIG.read_text())
    vorher = config["LibreChat"]["Aktiv"]
    config["LibreChat"]["Aktiv"] = aktiv
    speichern(CONFIG, json.dumps(config, indent=2) + "\n")
    try:
        subprocess.run(["systemctl", "--user", "restart", "blueprinthub.service"], check=True)
        for _ in range(90):
            try:
                anfrage = urllib.request.Request("http://127.0.0.1:5000/",
                    headers={"Host": "blueprinthub.org", "X-Forwarded-Proto": "https"})
                with urllib.request.urlopen(anfrage, timeout=3) as antwort:
                    if antwort.status == 200:
                        if aktiv:
                            for _ in range(60):
                                if anmeldung_bereit():
                                    break
                                time.sleep(1)
                            else:
                                raise RuntimeError("LibreChat-OpenID-Anmeldung wurde nicht bereit.")
                        print("Webseite bereit; LibreChat " + ("aktiviert." if aktiv else "deaktiviert."))
                        return
            except OSError:
                time.sleep(1)
        raise RuntimeError("Webseite wurde nach dem Neustart nicht bereit.")
    except Exception:
        config["LibreChat"]["Aktiv"] = vorher
        speichern(CONFIG, json.dumps(config, indent=2) + "\n")
        subprocess.run(["systemctl", "--user", "restart", "blueprinthub.service"], check=True)
        raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("aktion", choices=["vorbereiten", "starten", "routing", "aktivieren", "deaktivieren"])
    parser.add_argument("--image", help="Offizielles LibreChat-Image; beim ersten Vorbereiten erforderlich.")
    args = parser.parse_args()
    os.umask(0o077)
    if args.aktion == "vorbereiten":
        vorbereiten(args.image)
    elif args.aktion == "starten":
        starten()
    elif args.aktion == "routing":
        routing()
    else:
        aktivieren(args.aktion == "aktivieren")


if __name__ == "__main__":
    main()
