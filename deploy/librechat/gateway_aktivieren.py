#!/usr/bin/env python3
import os
import argparse
import fcntl
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import time
import urllib.request


HOME = Path.home()
PROJEKT = HOME / "KI-Ordner/Karteikarten App"
APP = PROJEKT / "Karteikarten WebApp"
QUELLE = Path(__file__).resolve().parent


def bereit():
    anfrage = urllib.request.Request("http://127.0.0.1:5000/",
        headers={"Host": "blueprinthub.org", "X-Forwarded-Proto": "https"})
    with urllib.request.urlopen(anfrage, timeout=10) as response:
        if response.status != 200:
            raise RuntimeError("Website nicht bereit.")


def aufnahme_sperren(warten):
    root = HOME / ".local/share/blueprinthub/modellwechsel"
    zugang = (root / "zugang.lock").open("a+b")
    intake = (root / "intake.lock").open("a+b")
    print("Warte auf ein freies Modellfenster; laufende Antworten werden nicht unterbrochen.", flush=True)
    try:
        for _ in range(warten):
            try:
                fcntl.flock(zugang, fcntl.LOCK_EX | fcntl.LOCK_NB)
                try:
                    fcntl.lockf(intake, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
                except BlockingIOError:
                    fcntl.flock(zugang, fcntl.LOCK_UN)
                    time.sleep(1)
                    continue
                return zugang, intake
            except BlockingIOError:
                time.sleep(1)
        raise RuntimeError(f"Keine sichere freie Modellaufnahme innerhalb von {warten} Sekunden.")
    except:
        intake.close()
        zugang.close()
        raise


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--warten-sekunden", type=int, default=300)
    parser.add_argument("--nur-pruefen", action="store_true")
    args = parser.parse_args()
    if args.warten_sekunden < 1 or args.warten_sekunden > 5400:
        raise RuntimeError("Wartezeit muss zwischen 1 und 5400 Sekunden liegen.")
    quellen = {}
    namen_quellen = ["LibreChatModell", "AiClient", "ModellBetrieb"]
    if (QUELLE / "LibreChatIdentitaet.neu.cs").exists():
        namen_quellen.append("LibreChatIdentitaet")
    for name in namen_quellen:
        ziel = APP / f"Services/{name}.cs"
        snapshot = QUELLE / f"{name}.vorher.cs"
        vorher = snapshot.read_bytes() if snapshot.exists() else None
        neu = (QUELLE / f"{name}.neu.cs").read_bytes()
        aktuell = ziel.read_bytes() if ziel.exists() else None
        if aktuell not in (vorher, neu):
            raise RuntimeError(f"{name} wurde zwischenzeitlich geaendert; nicht ueberschrieben.")
        quellen[ziel] = (aktuell, neu)
    cache = HOME / ".cache/blueprinthub"
    cache.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="gateway-pruefung-", dir=cache) as temp:
        isoliert = Path(temp) / "Karteikarten WebApp"
        dateien = subprocess.check_output(["git", "-C", str(PROJEKT), "ls-files", "-z",
            "--cached", "--others", "--exclude-standard", "--", "Karteikarten WebApp"]).split(b"\0")
        endungen = {".cs", ".csproj", ".cshtml", ".html", ".json", ".css", ".js", ".svg", ".png",
                    ".jpg", ".jpeg", ".webp", ".ico", ".woff", ".woff2", ".ttf"}
        for eintrag in dateien:
            if not eintrag:
                continue
            relativ = Path(os.fsdecode(eintrag))
            quelle = PROJEKT / relativ
            if (quelle.suffix not in endungen or quelle.is_symlink()
                or quelle.name == "appsettings.Production.json"
                or any(teil in {"bin", "obj", "uploads", "backups"} for teil in relativ.parts)):
                continue
            ausgabe = Path(temp) / relativ
            ausgabe.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(quelle, ausgabe)
        obj = isoliert / "obj"
        obj.mkdir(exist_ok=True)
        for quelle in (APP / "obj").glob("*"):
            if quelle.is_file() and (quelle.name.startswith("project.") or ".nuget.g." in quelle.name):
                shutil.copy2(quelle, obj / quelle.name)
        for ziel, (_, neu) in quellen.items():
            (isoliert / "Services" / ziel.name).write_bytes(neu)
        subprocess.run(["dotnet", "build", str(isoliert / "Karteikarten WebApp.csproj"),
                        "-c", "Release", "--no-restore"], check=True)
        subprocess.run(["python3", str(QUELLE / "pruefen.py"), str(isoliert)], check=True)
        if args.nur_pruefen:
            print("Isolierte Pruefung erfolgreich; keine laufende Website veraendert.")
            return
        output = isoliert / "bin/Release/net10.0"
        laufzeit = APP / "bin/Release/net10.0"
        namen = ["Karteikarten WebApp.dll", "Karteikarten WebApp.pdb"]
        backup = HOME / ".config/blueprinthub" / f"gateway-vorher-{time.time_ns()}"
        backup.mkdir(mode=0o700)
        for name in namen:
            if not (output / name).is_file() or not (laufzeit / name).is_file():
                raise RuntimeError("Erwartetes Website-Buildartefakt fehlt.")
            shutil.copy2(laufzeit / name, backup / name)
        for ziel in quellen:
            if ziel.exists():
                shutil.copy2(ziel, backup / ziel.name)
        sys.path.insert(0, str(Path(__file__).resolve().parent))
        from modell_beschaeftigt import model_busy
        dropin = HOME / ".config/systemd/user/blueprinthub.service.d/modellwechsel-auto.conf"
        env_neu = b"[Service]\nEnvironment=BLUEPRINTHUB_AUTO_MODEL_SWITCH=1\n"
        env_alt = dropin.read_bytes() if dropin.exists() else None
        if env_alt not in (None, env_neu):
            raise RuntimeError("Vorhandene Auto-Modellwechsel-Konfiguration wird nicht ueberschrieben.")
        zugang, intake = aufnahme_sperren(args.warten_sekunden)
        try:
            if model_busy():
                raise RuntimeError("Direkte Backend-Anfrage noch aktiv; Website-Aktualisierung nicht begonnen.")
            subprocess.run(["systemctl", "--user", "stop", "blueprinthub.service"], check=True)
            for ziel, (_, neu) in quellen.items():
                ziel.write_bytes(neu)
            for name in namen:
                shutil.copy2(output / name, laufzeit / name)
            dropin.parent.mkdir(parents=True, exist_ok=True)
            dropin.write_bytes(env_neu)
            subprocess.run(["systemctl", "--user", "daemon-reload"], check=True)
            subprocess.run(["systemctl", "--user", "restart", "blueprinthub.service"], check=True)
            for _ in range(30):
                try:
                    bereit()
                    break
                except (OSError, RuntimeError):
                    time.sleep(1)
            else:
                raise RuntimeError("Website nach Gateway-Aktualisierung nicht bereit.")
        except (OSError, RuntimeError, subprocess.SubprocessError):
            for ziel, (vorher, _) in quellen.items():
                if vorher is None:
                    ziel.unlink(missing_ok=True)
                else:
                    shutil.copy2(backup / ziel.name, ziel)
            for name in namen:
                shutil.copy2(backup / name, laufzeit / name)
            if env_alt is None:
                dropin.unlink(missing_ok=True)
            else:
                dropin.write_bytes(env_alt)
            subprocess.run(["systemctl", "--user", "daemon-reload"], check=True)
            subprocess.run(["systemctl", "--user", "restart", "blueprinthub.service"], check=True)
            raise
        finally:
            intake.close()
            zugang.close()
        print("Gateway aktiviert: ehrliche Modellauswahl, SSO und Streaming isoliert geprueft.")


if __name__ == "__main__":
    main()
