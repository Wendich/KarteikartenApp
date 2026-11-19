#!/usr/bin/env python3
"""Offline-Benchmark und echte Qwen-Anfrage pruefen, ohne Pool-Mining zu starten."""
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import time

import mining

ROOT = Path.home() / ".local/share/blueprinthub/mining"
UNIT = "blueprinthub-mining-benchmark.service"


def status():
    return json.loads((ROOT / "status.json").read_text()) if (ROOT / "status.json").exists() else {}


def main():
    active = subprocess.check_output(
        ["systemctl", "--user", "show", mining.UNIT, "-p", "ActiveState", "--value"], text=True).strip()
    if active in ("active", "activating"):
        raise RuntimeError("Mining laeuft bereits; Benchmark nicht parallel starten.")
    subprocess.run(["systemd-run", "--user", "--unit=" + UNIT.removesuffix(".service"),
        "--property=MemoryHigh=6G", "--property=MemoryMax=8G", "--property=MemorySwapMax=0",
        "--property=OOMScoreAdjust=500", "--property=NoNewPrivileges=yes",
        "--property=KillMode=control-group", "--property=TimeoutStopSec=20",
        "/usr/bin/python3", "-u", str(ROOT / "mining.py"), "guard", "--benchmark"], check=True)
    started = time.monotonic()
    result = {"pool_mining": False, "benchmark": "1M", "gpu_enabled": False}
    try:
        while time.monotonic() - started < 180:
            state = status()
            if state.get("state") == "benchmark" and state.get("miner_pid"):
                pid = state["miner_pid"]
                break
            if state.get("state") == "fehlgeschlagen":
                raise RuntimeError(state["reason"])
            time.sleep(0.25)
        else:
            raise RuntimeError("Offline-Miner nicht gestartet; Schutzbedingungen pruefen.")
        for _ in range(50):
            scheduler = subprocess.check_output(["chrt", "-p", str(pid)], text=True)
            if "SCHED_IDLE" in scheduler:
                break
            time.sleep(0.1)
        else:
            raise RuntimeError("Miner nicht mit SCHED_IDLE gestartet.")
        result["scheduler"] = "SCHED_IDLE"
        print("Echte Miner-Prioritaet verifiziert:", scheduler.strip(), flush=True)
        data = mining.settings()
        while time.monotonic() - started < 180:
            try:
                summary = mining.http_json("http://127.0.0.1:18088/2/summary", data["control_token"])
            except (OSError, ValueError):
                time.sleep(0.25)
                continue
            if any(isinstance(value, (int, float)) and value > 0
                   for value in summary.get("hashrate", {}).get("total", [])):
                print("Tatsaechliche Hashberechnung vor KI-Anfrage verifiziert.", flush=True)
                break
            time.sleep(0.25)
        else:
            raise RuntimeError("Keine echte Hashberechnung vor KI-Pausentest beobachtet.")
        policies = set()
        for task in Path(f"/proc/{pid}/task").iterdir():
            fields = (task / "stat").read_text().rsplit(")", 1)[1].split()
            policies.add(int(fields[38]))
        if policies != {5}:
            raise RuntimeError(f"Nicht alle Minerthreads laufen mit SCHED_IDLE: {policies}")
        result["all_miner_threads_idle"] = True
        cpu_before = cpu_seconds(pid)
        data = json.loads(mining.WEBSITE_CONFIG.read_text())["LokaleKi"]
        key = Path(data["SchluesselDatei"]).read_text().strip()
        payload = {"model": data["Modell"], "messages": [{
            "role": "user", "content": f"Neue Verifikation {time.time()}: " +
            "Dies ist ein Test der Modellverarbeitung. " * 120 +
            "Antworte ausschliesslich mit: Test erfolgreich."}],
            "max_tokens": 24, "temperature": 0,
            "chat_template_kwargs": {"enable_thinking": False}}
        with ThreadPoolExecutor(max_workers=1) as pool:
            requested = time.monotonic()
            future = pool.submit(mining.http_json, data["BaseUrl"] + "/chat/completions",
                                 key, payload, 300)
            paused = None
            while not future.done():
                state = status()
                if state.get("state") == "pausiert" and state.get("reason") == "KI-Anfrage aktiv":
                    paused = time.monotonic()
                    break
                time.sleep(0.1)
            if paused is None:
                raise RuntimeError("Echte KI-Anfrage hat Mining nicht sichtbar pausiert.")
            result["pause_detected_after_seconds"] = round(paused - requested, 3)
            print("Automatische KI-Pause beobachtet:", result["pause_detected_after_seconds"], "s", flush=True)
            if paused - requested > 2:
                raise RuntimeError("Mining-Pause reagiert nicht innerhalb von zwei Sekunden.")
            time.sleep(1)
            first = cpu_seconds(pid)
            time.sleep(1)
            second = cpu_seconds(pid)
            result["paused_miner_cpu_seconds_per_second"] = round(second - first, 3)
            print("Miner-CPU-Zeit waehrend KI-Pause:", second - first, "CPU-s/s", flush=True)
            if second - first > 0.01:
                raise RuntimeError("Miner braucht waehrend KI-Pause weiterhin zu viel CPU-Zeit.")
            stopped = Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()[0]
            if stopped != "T":
                raise RuntimeError("Laufender Miner ist waehrend KI-Anfrage nicht vollstaendig angehalten.")
            reply = future.result(timeout=300)
        content = reply["choices"][0]["message"]["content"]
        if not content or "Test erfolgreich" not in content:
            raise RuntimeError("Qwen lieferte keine erwartete Antwort.")
        result["qwen_reply"] = content
        result["qwen_prompt_tokens"] = reply["usage"]["prompt_tokens"]
        if result["qwen_prompt_tokens"] <= 512:
            raise RuntimeError("Echte KI-Anfrage testet keinen laengeren Prompt.")
        result["qwen_timings"] = reply.get("timings")
        resumed = False
        while time.monotonic() - started < 600:
            state = status()
            if state.get("state") == "benchmark":
                resumed = True
            if state.get("state") == "benchmark-beendet":
                if not resumed:
                    raise RuntimeError("Kein Wiederanlauf nach KI-Pause beobachtet.")
                result["resumed_after_pause"] = True
                result["offline_benchmark_finished"] = True
                result["benchmark_result"] = state["benchmark"]
                break
            if state.get("state") == "fehlgeschlagen":
                raise RuntimeError(state["reason"])
            time.sleep(0.25)
        else:
            raise RuntimeError("Benchmark nicht innerhalb von zehn Minuten beendet.")
        result["miner_cpu_seconds_before_qwen"] = cpu_before
        result["verified"] = True
        mining.write_json(ROOT / "validation.json", result)
        print(json.dumps(result, indent=2), flush=True)
    finally:
        loaded = subprocess.check_output(
            ["systemctl", "--user", "show", UNIT, "-p", "LoadState", "--value"], text=True).strip()
        if loaded != "not-found":
            subprocess.run(["systemctl", "--user", "stop", UNIT], check=True)
        else:
            print("Benchmarkdienst bereits beendet und freigegeben.", flush=True)


def cpu_seconds(pid):
    import os
    raw = Path(f"/proc/{pid}/stat").read_text().rsplit(")", 1)[1].split()
    return (int(raw[11]) + int(raw[12])) / os.sysconf("SC_CLK_TCK")


if __name__ == "__main__":
    main()
