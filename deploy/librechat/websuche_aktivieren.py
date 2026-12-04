#!/usr/bin/env python3
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time
import urllib.request


HOME = Path.home()
QUELLE = HOME / "KI-Ordner/Karteikarten App/deploy/librechat/librechat.yaml"
RUNTIME = HOME / ".local/share/blueprinthub/librechat"


def aktualisieren(text):
    if text.count("\ninterface:\n") != 1 or text.count("\nmodelSpecs:\n") != 1:
        raise RuntimeError("Unerwartete LibreChat-Konfigurationsstruktur.")
    start, rest = text.split("\ninterface:\n", 1)
    interface, rest = rest.split("\nmodelSpecs:\n", 1)
    lines = interface.splitlines()
    if not any(line.startswith("  webSearch:") for line in lines):
        lines.append("  webSearch: true")
    else:
        lines = ["  webSearch: true" if line.startswith("  webSearch:") else line for line in lines]
    if not any(line.startswith("  defaultPinnedTools:") for line in lines):
        lines.extend(["  defaultPinnedTools:", "    - web_search"])
    elif "    - web_search" not in lines:
        index = next(i for i, line in enumerate(lines) if line.startswith("  defaultPinnedTools:"))
        if lines[index] != "  defaultPinnedTools:":
            raise RuntimeError("Vorhandene Pin-Liste muss manuell zusammengefuehrt werden.")
        lines.insert(index + 1, "    - web_search")
    # Die Modell-Vorgaben bleiben unberuehrt: Eine feste Standard-Vorgabe wuerde LibreChat jeden neuen
    # Chat auf ihre Einstellungen zuruecksetzen lassen (siehe drei_modelle_aktivieren.py).
    return start + "\ninterface:\n" + "\n".join(lines) + "\nmodelSpecs:\n" + rest

def validieren(text):
    code = r"""
const fs = require("fs"), yaml = require("js-yaml"), dp = require("librechat-data-provider");
const c = dp.configSchema.parse(yaml.load(fs.readFileSync(0, "utf8")));
if (c.interface.webSearch !== true || !c.interface.defaultPinnedTools.includes("web_search") ||
    c.modelSpecs.list.some(s => s.default) ||
    c.webSearch.searchProvider !== "tavily" || c.webSearch.scraperProvider !== "tavily") {
  throw new Error("Websuche-Konfiguration nicht korrekt.");
}
console.log("Websuche, Pin und Tavily-Konfiguration validiert (keine zuruecksetzende Standard-Vorgabe).");
"""
    subprocess.run(["docker", "exec", "-i", "blueprinthub-librechat-api-1",
                    "node", "-e", code], input=text, text=True, check=True)


def speichern(path, data):
    fd, name = tempfile.mkstemp(dir=path.parent)
    try:
        with os.fdopen(fd, "wb") as file:
            file.write(data)
        os.chmod(name, path.stat().st_mode & 0o777)
        os.replace(name, path)
    finally:
        Path(name).unlink(missing_ok=True)


def neustart():
    subprocess.run(["docker", "compose", "--project-directory", str(RUNTIME),
                    "up", "-d", "--no-deps", "--force-recreate", "--wait",
                    "--wait-timeout", "240", "api"], check=True)


def main():
    paths = [QUELLE, RUNTIME / "librechat.yaml"]
    originals = {path: path.read_bytes() for path in paths}
    updates = {path: aktualisieren(data.decode()).encode() for path, data in originals.items()}
    for data in updates.values():
        validieren(data.decode())
    backup = HOME / ".config/blueprinthub" / f"websuche-vorher-{time.time_ns()}"
    backup.mkdir(mode=0o700)
    for i, data in enumerate(originals.values()):
        file = backup / f"konfiguration-{i}.yaml"
        file.write_bytes(data)
        file.chmod(0o600)
    try:
        for path, data in updates.items():
            speichern(path, data)
        neustart()
        with urllib.request.urlopen("http://127.0.0.1:3080/api/config", timeout=10) as response:
            config = json.load(response)
        if config.get("appTitle") != "BlueprintHub LibreChat":
            raise RuntimeError("LibreChat meldet eine unerwartete Konfiguration.")
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError):
        for path, data in originals.items():
            speichern(path, data)
        neustart()
        raise
    print("Websuche aktiviert; bestehende private Schluessel wurden nicht veraendert.")


if __name__ == "__main__":
    main()
