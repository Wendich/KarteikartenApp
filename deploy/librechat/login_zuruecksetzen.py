#!/usr/bin/env python3
import fcntl
import json
from pathlib import Path
import subprocess
import sys
import time
import urllib.request


HOME = Path.home()
sys.path.insert(0, str(Path(__file__).resolve().parent))
from modell_beschaeftigt import model_busy


def main():
    root = HOME / ".local/share/blueprinthub/modellwechsel"
    ende = time.monotonic() + 900
    with (root / "zugang.lock").open("a+b") as zugang, (root / "intake.lock").open("a+b") as intake:
        print("Warte auf das Ende laufender Modellanfragen; kein Chat wird abgebrochen.", flush=True)
        while time.monotonic() < ende:
            try:
                fcntl.flock(zugang, fcntl.LOCK_EX | fcntl.LOCK_NB)
                try:
                    fcntl.lockf(intake, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
                except BlockingIOError:
                    fcntl.flock(zugang, fcntl.LOCK_UN)
                    time.sleep(2)
                    continue
            except BlockingIOError:
                time.sleep(2)
                continue
            try:
                if model_busy():
                    time.sleep(1)
                    continue
                subprocess.run(["docker", "restart", "blueprinthub-librechat-api-1"], check=True)
                subprocess.run(["systemctl", "--user", "restart", "blueprinthub.service"], check=True)
                for _ in range(60):
                    try:
                        request = urllib.request.Request("http://127.0.0.1:5000/konto/login",
                            headers={"Host": "blueprinthub.org", "X-Forwarded-Proto": "https"})
                        with urllib.request.urlopen(request, timeout=3) as response:
                            if response.status != 200:
                                raise RuntimeError("Website-Anmeldung nicht bereit.")
                        with urllib.request.urlopen("http://127.0.0.1:3080/api/config", timeout=3) as response:
                            if not json.load(response)["openidLoginEnabled"]:
                                raise RuntimeError("OpenID-Anmeldung nicht aktiv.")
                        print("Anmeldeversuche beider Dienste zurueckgesetzt; Login und SSO bereit.", flush=True)
                        return
                    except (OSError, RuntimeError):
                        time.sleep(1)
                raise RuntimeError("Anmeldedienste nach Neustart nicht bereit.")
            finally:
                fcntl.lockf(intake, fcntl.LOCK_UN, 1, 0)
                fcntl.flock(zugang, fcntl.LOCK_UN)
        raise RuntimeError("Nach 15 Minuten kein sicheres Fenster fuer den Anmeldereset.")


if __name__ == "__main__":
    main()
