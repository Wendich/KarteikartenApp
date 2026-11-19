#!/usr/bin/env python3
"""Monero-Mining bedienen und bei KI, Website-Last oder Ressourcenknappheit pausieren."""
import argparse
from collections import deque
from datetime import datetime
import json
import os
from pathlib import Path
import re
import signal
import socket
import subprocess
import sys
import threading
import time
import urllib.error
import urllib.request

from wallet import validate
from p2pool_runtime import node_info, primary_address

ROOT = Path(__file__).resolve().parent
SETTINGS = Path.home() / ".config/blueprinthub/mining.json"
STATUS = ROOT / "status.json"
UNIT = "blueprinthub-mining.service"
P2POOL = "127.0.0.1:3333"
WEBSITE_CONFIG = Path.home() / "KI-Ordner/Karteikarten App/Karteikarten WebApp/appsettings.Production.json"
CHAT_CONTAINERS = ("blueprinthub-librechat-api-1", "blueprinthub-librechat-mongodb-1",
                   "blueprinthub-librechat-meilisearch-1")


def log(message):
    print(datetime.now().astimezone().isoformat(timespec="seconds"), message, flush=True)


def write_json(path, data):
    temp = path.with_name(path.name + ".new")
    with temp.open("w") as file:
        json.dump(data, file, indent=2, ensure_ascii=False)
        file.write("\n")
    temp.chmod(0o600)
    temp.replace(path)


def settings():
    data = json.loads(SETTINGS.read_text())
    if data["pool"] not in ("pool.hashvault.pro:443", P2POOL):
        raise ValueError("Unerwarteter Mining-Pool; Konfiguration bewusst pruefen.")
    if data["wallet"]:
        (primary_address if data["pool"] == P2POOL else validate)(data["wallet"])
    if not isinstance(data["stop_at"], (int, float, type(None))):
        raise ValueError("Ungueltiges Testende.")
    return data


def miner_config(data, benchmark=False):
    local = data.get("pool") == P2POOL
    if not benchmark:
        (primary_address if local else validate)(data["wallet"])
    return {
        "autosave": False, "background": False, "colors": False, "title": False, "watch": False,
        "randomx": {"init": 8, "mode": "fast", "1gb-pages": False, "rdmsr": False,
                    "wrmsr": False, "cache_qos": False, "numa": True},
        "cpu": {"enabled": True, "huge-pages": False, "huge-pages-jit": False,
                "priority": None, "yield": True, "max-threads-hint": 100, "asm": True},
        "opencl": {"enabled": False}, "cuda": {"enabled": False},
        "donate-level": 1, "donate-over-proxy": 1, "print-time": 60, "health-print-time": 60,
        "api": {"worker-id": "confiusedserver19"},
        "http": {"enabled": True, "host": "127.0.0.1", "port": 18088,
                 "access-token": data["control_token"], "restricted": True},
        "pools": [] if benchmark else [{
            "url": data["pool"], "user": "x" if local else data["wallet"], "pass": "x",
            "coin": "monero", "rig-id": "confiusedserver19", "tls": not local,
            "keepalive": True, "enabled": True,
        }],
        "retries": 5, "retry-pause": 10, "dmi": False,
    }


def http_json(url, token, payload=None, timeout=1):
    headers = {"Authorization": "Bearer " + token}
    body = None
    if payload is not None:
        body = json.dumps(payload).encode()
        headers["Content-Type"] = "application/json"
    request = urllib.request.Request(url, data=body, headers=headers)
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.load(response)


def model_busy():
    data = json.loads(WEBSITE_CONFIG.read_text())["LokaleKi"]
    if not data["Aktiv"]:
        return False
    key = Path(data["SchluesselDatei"]).read_text().strip()
    url = data["BaseUrl"].removesuffix("/v1").rstrip("/") + "/slots"
    slots = http_json(url, key, timeout=0.8)
    if not isinstance(slots, list) or not slots:
        raise ValueError("Keine gueltigen Modellslots erhalten.")
    if any(not isinstance(slot.get("is_processing"), bool) for slot in slots):
        raise ValueError("Modellslot-Aktivitaet fehlt.")
    return any(slot["is_processing"] for slot in slots)


def pool_readiness():
    info = node_info()
    if not info["synchronized"]:
        return f"Monero synchronisiert: {info['height']}/{info['target_height']}"
    request = {"id": 1, "jsonrpc": "2.0", "method": "login",
               "params": {"login": "blueprinthub-readiness", "pass": "x", "agent": "blueprinthub"}}
    with socket.create_connection(("127.0.0.1", 3333), timeout=2) as connection:
        connection.sendall(json.dumps(request).encode() + b"\n")
        with connection.makefile("rb") as response:
            line = response.readline(131072)
    if not line.endswith(b"\n"):
        raise RuntimeError("P2Pool liefert keine vollstaendige Stratum-Antwort.")
    reply = json.loads(line)
    if reply.get("error"):
        raise RuntimeError("P2Pool lehnt Stratum-Readiness ab: " + str(reply["error"]))
    job = reply.get("result", {}).get("job", {})
    if not job.get("blob") or not job.get("target"):
        return "P2Pool wartet auf einen gueltigen Mining-Job."
    return None


def memory_available_gib():
    for line in Path("/proc/meminfo").read_text().splitlines():
        if line.startswith("MemAvailable:"):
            return int(line.split()[1]) / 1024 ** 2
    raise RuntimeError("MemAvailable nicht auslesbar.")


def cpu_temperature():
    values = []
    for folder in Path("/sys/class/hwmon").glob("hwmon*"):
        name = folder / "name"
        if not name.exists() or name.read_text().strip() != "k10temp":
            continue
        for label in folder.glob("temp*_label"):
            if label.read_text().strip() == "Tctl":
                values.append(float(label.with_name(label.name.replace("_label", "_input")).read_text()) / 1000)
    if len(values) != 2:
        raise RuntimeError("Temperatur beider EPYC-CPUs nicht auslesbar.")
    return max(values)


def cpu_usage(path):
    for line in path.read_text().splitlines():
        if line.startswith("usage_usec "):
            return int(line.split()[1]) / 1_000_000
    raise ValueError("cgroup CPU-Nutzung fehlt.")


class WebsiteLoad:
    def __init__(self):
        self.last = {}
        self.previous_time = None
        self.paths = []
        self.refresh_at = 0
        self.samples = deque()
        self.total = 0.0

    def refresh(self):
        group = subprocess.check_output(
            ["systemctl", "--user", "show", "blueprinthub.service", "-p", "ControlGroup", "--value"],
            text=True, timeout=3).strip()
        if not group:
            raise RuntimeError("Website-cgroup fehlt.")
        groups = [group]
        for name in CHAT_CONTAINERS:
            pid = int(subprocess.check_output(
                ["docker", "inspect", name, "--format", "{{.State.Pid}}"], text=True, timeout=3).strip())
            if pid <= 0:
                raise RuntimeError(f"LibreChat-Dienst ist nicht gestartet: {name}")
            raw = Path(f"/proc/{pid}/cgroup").read_text()
            group = next((line[3:] for line in raw.splitlines() if line.startswith("0::")), None)
            if not group:
                raise RuntimeError(f"cgroup fuer {name} nicht gefunden.")
            groups.append(group)
        self.paths = [Path("/sys/fs/cgroup") / group.lstrip("/") / "cpu.stat" for group in groups]
        self.refresh_at = time.monotonic() + 15

    def sample(self):
        if not self.paths or time.monotonic() >= self.refresh_at:
            self.refresh()
        now = time.monotonic()
        current = {str(path): cpu_usage(path) for path in self.paths}
        if self.previous_time is not None:
            self.total += sum(max(0.0, value - self.last.get(path, value))
                              for path, value in current.items())
        self.last, self.previous_time = current, now
        self.samples.append((now, self.total))
        while len(self.samples) > 2 and self.samples[1][0] <= now - 5:
            self.samples.popleft()
        start, total = self.samples[0]
        return (self.total - total) / (now - start) if now > start else 0.0


class Policy:
    def __init__(self, quiet_seconds=30, website_cpu_cores=4, website_busy_seconds=3):
        self.quiet_seconds = quiet_seconds
        self.website_cpu_cores = website_cpu_cores
        self.website_busy_seconds = website_busy_seconds
        self.blocked_until = 0.0
        self.hot = False
        self.website_busy_since = None

    def decide(self, now, busy, web_cpu, memory_gib, temperature, error=None):
        if temperature is not None:
            if temperature >= 85:
                self.hot = True
            elif temperature < 80:
                self.hot = False
        if web_cpu >= self.website_cpu_cores:
            if self.website_busy_since is None:
                self.website_busy_since = now
        else:
            self.website_busy_since = None
        if error:
            reason = "Ueberwachung nicht verfuegbar: " + error
        elif busy:
            reason = "KI-Anfrage aktiv"
        elif (self.website_busy_since is not None
              and now - self.website_busy_since >= self.website_busy_seconds):
            reason = "Website-/LibreChat-Last"
        elif memory_gib < 10:
            reason = "Weniger als 10 GiB RAM verfuegbar"
        elif self.hot:
            reason = "CPU-Temperatur zu hoch"
        else:
            reason = None
        if reason:
            self.blocked_until = now + self.quiet_seconds
            return reason
        if now < self.blocked_until:
            return "Ruhezeit nach Last"
        return None


class Miner:
    def __init__(self, config, token, benchmark):
        self.token = token
        self.paused = False
        self.frozen = False
        self.benchmark_result = None
        self.output_error = None
        self.reader = None
        args = [sys.executable, str(ROOT / "miner_start.py"), "-c", str(config)]
        if benchmark:
            args += ["--bench=1M", "--algo=rx/0"]
            self.process = subprocess.Popen(args, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                                            text=True, bufsize=1)
            self.reader = threading.Thread(target=self.read_benchmark, daemon=True)
            self.reader.start()
        else:
            self.process = subprocess.Popen(args)
        log(f"XMRig gestartet, PID {self.process.pid}, CPU SCHED_IDLE/nice19, GPU aus.")

    def read_benchmark(self):
        try:
            for line in self.process.stdout:
                print(line, end="", flush=True)
                result = parse_benchmark(line)
                if result:
                    self.benchmark_result = result
        except OSError as error:
            self.output_error = str(error)
            log("FEHLER beim Lesen des Benchmark-Ergebnisses: " + str(error))

    def summary(self):
        return http_json("http://127.0.0.1:18088/2/summary", self.token)

    def pause(self):
        if self.paused:
            return
        os.kill(self.process.pid, signal.SIGSTOP)
        self.frozen = True
        self.paused = True

    def resume(self):
        if not self.paused:
            return
        if self.frozen:
            os.kill(self.process.pid, signal.SIGCONT)
            self.frozen = False
        self.paused = False

    def close(self):
        if self.process.poll() is None:
            if self.frozen:
                os.kill(self.process.pid, signal.SIGCONT)
            self.process.terminate()
            try:
                self.process.wait(timeout=10)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait(timeout=5)
        if self.reader:
            self.reader.join(timeout=2)
            self.process.stdout.close()


def parse_benchmark(line):
    match = re.search(r"benchmark finished in ([0-9]+(?:\.[0-9]+)?) seconds \(([0-9]+(?:\.[0-9]+)?) h/s\)"
                      r" hash sum = ([0-9A-Fa-f]{16})", line)
    if not match:
        return None
    checksum = match[3].upper()
    return {"seconds": float(match[1]), "hashrate_hs": float(match[2]), "checksum": checksum,
            "verified": checksum == "898B6E0431C28A6B" and float(match[1]) > 0 and float(match[2]) > 0}


def update_status(state, **details):
    previous = json.loads(STATUS.read_text()) if STATUS.exists() else {}
    if previous.get("state") != state or previous.get("reason") != details.get("reason"):
        log(state + (": " + details["reason"] if details.get("reason") else ""))
    write_json(STATUS, {"state": state, "updated_at": time.time(), **details})


def observe(load):
    busy = model_busy()
    cpu = load.sample()
    memory = memory_available_gib()
    temperature = cpu_temperature()
    return busy, cpu, memory, temperature


def guard(benchmark=False):
    data = settings()
    if not benchmark:
        if not data["wallet"]:
            update_status("wallet-fehlt", reason="Desktop-Verknuepfung oeffnen und eigene XMR-Adresse eintragen.")
            return
        if ((data["stop_at"] is None and not data.get("start_requested"))
                or (data["stop_at"] is not None and data["stop_at"] <= time.time())):
            update_status("test-beendet", reason="72-Stunden-Test beendet oder noch nicht gestartet.")
            return
    config_path = ROOT / ("benchmark.json" if benchmark else "xmrig.json")
    write_json(config_path, miner_config(data, benchmark))
    stop = threading.Event()
    for sig in (signal.SIGTERM, signal.SIGINT):
        signal.signal(sig, lambda *_: stop.set())
    load = WebsiteLoad()
    policy = Policy()
    policy.blocked_until = time.monotonic() + 5
    miner = None
    next_status = 0
    next_pool_check = 0
    pool_reason = None
    try:
        while not stop.is_set():
            if not benchmark and data["stop_at"] is not None and time.time() >= data["stop_at"]:
                update_status("test-beendet", reason="72-Stunden-Test automatisch beendet.")
                break
            if miner and benchmark:
                if miner.output_error:
                    raise RuntimeError("Benchmark-Ergebnis nicht lesbar: " + miner.output_error)
                if miner.benchmark_result:
                    if not miner.benchmark_result["verified"]:
                        raise RuntimeError("Offline-Benchmark hat eine falsche RandomX-Pruefsumme.")
                    update_status("benchmark-beendet", reason="Offline-Benchmark mit korrekter RandomX-Pruefsumme.",
                                  benchmark=miner.benchmark_result)
                    break
            try:
                busy, cpu, memory, temperature = observe(load)
                reason = policy.decide(time.monotonic(), busy, cpu, memory, temperature)
            except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
                reason = policy.decide(time.monotonic(), False, 0, 0, None, str(error))
                busy, cpu, memory, temperature = None, None, None, None
            if miner is not None and miner.process.poll() is not None:
                code = miner.process.returncode
                raise RuntimeError(f"XMRig wurde unerwartet beendet: Exit {code}.")
            if not benchmark and data.get("pool") == P2POOL and reason is None:
                if time.monotonic() >= next_pool_check:
                    try:
                        pool_reason = pool_readiness()
                    except (OSError, ValueError, RuntimeError) as error:
                        pool_reason = "P2Pool/Monero noch nicht bereit: " + str(error)
                    next_pool_check = time.monotonic() + 5
                if pool_reason:
                    reason = pool_reason
            if reason:
                if miner:
                    miner.pause()
            else:
                if miner is None:
                    if not benchmark and data["stop_at"] is None:
                        data["stop_at"] = time.time() + 72 * 3600
                        write_json(SETTINGS, data)
                        log("72-Stunden-Test beginnt erst jetzt, nach Sync und Mining-Readiness.")
                    miner = Miner(config_path, data["control_token"], benchmark)
                miner.resume()
            now = time.monotonic()
            state = "pausiert" if reason else ("benchmark" if benchmark else "mining")
            old = json.loads(STATUS.read_text()) if STATUS.exists() else {}
            if now >= next_status or old.get("reason") != reason or old.get("state") != state:
                update_status(state, reason=reason, miner_pid=miner.process.pid if miner else None,
                    model_busy=busy, website_cpu_cores=cpu, memory_available_gib=memory,
                    cpu_temperature_c=temperature, stop_at=data["stop_at"] if not benchmark else None)
                next_status = now + 5
            stop.wait(0.5)
        else:
            update_status("gestoppt", reason="Mining auf Benutzerwunsch gestoppt.")
    finally:
        if miner:
            miner.close()


def systemctl(*args, unit=UNIT):
    subprocess.run(["systemctl", "--user", *args, unit], check=True)


def setup():
    systemctl("stop")
    data = settings()
    if data["pool"] == P2POOL:
        systemctl("stop", unit="blueprinthub-p2pool.service")
    print("Nur die oeffentliche XMR-Empfangsadresse eingeben, niemals Seed oder private Schluessel.")
    if data["pool"] == P2POOL:
        print("Fuer P2Pool die primaere Adresse mit4 und95Zeichen aus Feather verwenden.")
    address = (primary_address if data["pool"] == P2POOL else validate)(input("Monero-Adresse: ").strip())
    data["wallet"] = address
    data["stop_at"] = None
    data["start_requested"] = False
    write_json(SETTINGS, data)
    print("Adresse mit Pruefsumme gespeichert. Pool:", data["pool"])
    print("Bei P2Pool ist diese Adresse auf der Sidechain oeffentlich sichtbar.")
    print("Mining startet erst ueber '72-Stunden-Test starten'.")


def start(new=False):
    data = settings()
    if not data["wallet"]:
        raise ValueError("Zuerst eigene Monero-Adresse unter 'Wallet einrichten' speichern.")
    if new or data["stop_at"] is None:
        systemctl("stop")
        data["stop_at"] = None if data.get("pool") == P2POOL else time.time() + 72 * 3600
        data["start_requested"] = True
        write_json(SETTINGS, data)
    elif data["stop_at"] <= time.time():
        raise ValueError("Der Test ist beendet. Fuer weitere 72 Stunden bewusst 'Neuen Test' waehlen.")
    systemctl("enable")
    if data.get("pool") == P2POOL:
        for unit in ("blueprinthub-monero.service", "blueprinthub-p2pool.service"):
            systemctl("enable", unit=unit)
            systemctl("start", unit=unit)
    systemctl("start")
    time.sleep(1)
    status()


def status():
    data = settings()
    print("Wallet:", "eingerichtet" if data["wallet"] else "FEHLT - noch kein Pool-Mining moeglich")
    print("Pool:", data["pool"], "| Coin: Monero | GPU: AUS | CPU: SCHED_IDLE/nice19")
    print("Testende:", datetime.fromtimestamp(data["stop_at"]).astimezone().isoformat()
          if data["stop_at"] else "noch nicht gestartet")
    if data.get("start_requested") and data["stop_at"] is None:
        print("Test vorgemerkt; 72Stunden beginnen erst nach Node-/P2Pool-Sync.")
    subprocess.run(["systemctl", "--user", "show", UNIT, "-p", "ActiveState", "-p", "SubState"], check=True)
    if STATUS.exists():
        print(STATUS.read_text())
    try:
        summary = http_json("http://127.0.0.1:18088/2/summary", data["control_token"])
    except (OSError, ValueError) as error:
        print("Miner-API derzeit nicht erreichbar (Miner gestoppt/noch nicht gestartet):", error)
    else:
        print("Hashrate H/s:", summary.get("hashrate", {}).get("total"))
        print("Akzeptierte Shares:", summary.get("results", {}).get("shares_good"))
        print("Miner pausiert:", summary.get("paused"))


def stop_mining():
    systemctl("stop")
    systemctl("disable")
    if settings()["pool"] == P2POOL:
        systemctl("stop", unit="blueprinthub-p2pool.service")
        systemctl("disable", unit="blueprinthub-p2pool.service")
    update_status("gestoppt", reason="Miner/P2Pool ausgeschaltet. Monero-Node-Sync laeuft unabhaengig.")


def node_status():
    info = node_info()
    print(json.dumps({key: info[key] for key in
        ("height", "target_height", "synchronized", "outgoing_connections_count")}, indent=2))
    for unit in ("blueprinthub-monero.service", "blueprinthub-p2pool.service"):
        subprocess.run(["systemctl", "--user", "show", unit, "-p", "ActiveState", "-p", "SubState"], check=True)


def menu():
    while True:
        print("\nMonero-Mining - nachrangig, GPU aus, KI-/Website-Schutz")
        print("1 Wallet einrichten\n2 Test starten/fortsetzen\n3 Neuen 72-Stunden-Test starten"
              "\n4 Stoppen\n5 Status\n6 Live-Protokoll\n7 Monero/P2Pool-Syncstatus\n0 Beenden")
        choice = input("Auswahl: ").strip()
        try:
            if choice == "0":
                return
            if choice == "1":
                setup()
            elif choice == "2":
                start()
            elif choice == "3":
                if input("Neuen 72-Stunden-Test starten? [ja/nein]: ").strip().lower() == "ja":
                    start(new=True)
            elif choice == "4":
                stop_mining()
            elif choice == "5":
                status()
            elif choice == "6":
                subprocess.run(["journalctl", "--user", "-u", UNIT, "-f", "-n", "30"], check=True)
            elif choice == "7":
                node_status()
            else:
                print("Ungueltige Auswahl.")
        except (ValueError, OSError, subprocess.SubprocessError) as error:
            print("FEHLER:", error, file=sys.stderr)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["menu", "setup", "start", "new-test", "stop", "status", "guard", "probe", "node-status"])
    parser.add_argument("--benchmark", action="store_true")
    args = parser.parse_args()
    os.umask(0o077)
    if args.command == "menu":
        menu()
    elif args.command == "setup":
        setup()
    elif args.command in ("start", "new-test"):
        start(new=args.command == "new-test")
    elif args.command == "stop":
        stop_mining()
    elif args.command == "status":
        status()
    elif args.command == "guard":
        guard(args.benchmark)
    elif args.command == "node-status":
        node_status()
    else:
        busy, cpu, memory, temperature = observe(WebsiteLoad())
        print(json.dumps({"model_busy": busy, "website_cpu_cores": cpu,
                          "memory_available_gib": memory, "cpu_temperature_c": temperature}, indent=2))


if __name__ == "__main__":
    try:
        main()
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        log("FEHLER: " + str(error))
        if sys.argv[1:2] == ["guard"]:
            update_status("fehlgeschlagen", reason=str(error))
        raise SystemExit(1)
