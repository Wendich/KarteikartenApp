#!/usr/bin/env python3
import json
import os
from pathlib import Path
import subprocess
import tempfile
import time


HOME = Path.home()
PROJEKT = HOME / "KI-Ordner/Karteikarten App"


def laufende_pruefungen():
    result = []
    for proc in Path("/proc").iterdir():
        if not proc.name.isdigit():
            continue
        try:
            if proc.stat().st_uid != os.getuid():
                continue
            args = (proc / "cmdline").read_bytes().split(b"\0")
            probe = any(arg.endswith(b"/SperrProbe.dll") for arg in args)
            manager = any(arg.endswith(b"/modellwechsel.py") for arg in args) and b"wechsel" in args
            if probe or manager:
                result.append(proc.name)
        except (FileNotFoundError, PermissionError, ProcessLookupError):
            continue
    return result


def main():
    ende = time.monotonic() + 900
    while laufende_pruefungen():
        if time.monotonic() >= ende:
            raise RuntimeError("Vorheriger Modelltest/Wechsel ist noch nicht beendet.")
        print("Warte auf Ende des bereits laufenden Modelltests.", flush=True)
        time.sleep(10)
    app = PROJEKT / "Karteikarten WebApp"
    config = json.loads((app / "appsettings.Production.json").read_text())["LokaleKi"]
    env = os.environ.copy()
    env["BLUEPRINTHUB_AUTO_MODEL_SWITCH"] = "1"
    env["BLUEPRINTHUB_LIVE_MODEL_KEY_FILE"] = config["SchluesselDatei"]
    env.pop("BLUEPRINTHUB_MODEL_MANAGER_SCRIPT", None)
    env.pop("BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR", None)
    with tempfile.TemporaryDirectory(prefix="auto-model-live-", dir=HOME / ".cache/blueprinthub") as temp:
        subprocess.run(["dotnet", "build", str(PROJEKT / "deploy/librechat/SperrProbe/SperrProbe.csproj"),
            "-c", "Release", "--no-restore", "-o", temp,
            f"-p:GatewayApp={app / 'bin/Release/net10.0/Karteikarten WebApp.dll'}"], check=True)
        for model in ("unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K", "unsloth/Qwen3.5-122B-A10B-GGUF:UD-Q4_K_XL"):
            subprocess.run(["dotnet", str(Path(temp) / "SperrProbe.dll"),
                            config["BaseUrl"], "live", model], env=env, check=True)
    report = {"verified": True, "automatic_35b": True, "automatic_122b": True,
              "final_model": "122b", "reply_and_model_id_verified": True, "time": time.time()}
    path = HOME / ".local/share/blueprinthub/modellwechsel/automatische-modellwahl-pruefung.json"
    path.write_text(json.dumps(report, indent=2) + "\n")
    path.chmod(0o600)
    print("Beide automatischen Modellwechsel mit echter Antwort und aktiver ID erfolgreich.", flush=True)


if __name__ == "__main__":
    main()
