#!/usr/bin/env python3
"""Monero-Node und P2Pool starten, ohne Walletgeheimnisse oder Root-Mining."""
import json
from pathlib import Path
import shutil
import signal
import subprocess
import sys
import threading
import urllib.request

ROOT = Path(__file__).resolve().parent
SETTINGS = Path.home() / ".config/blueprinthub/mining.json"
NODE_DATA = Path.home() / ".local/share/blueprinthub/monero"
POOL_DATA = Path.home() / ".local/share/blueprinthub/p2pool"


def binary(name):
    manifest = json.loads((ROOT / (name + "-download.json")).read_text())
    return ROOT / name / manifest["binary"]


def node_info():
    with urllib.request.urlopen("http://127.0.0.1:18081/get_info", timeout=2) as response:
        info = json.load(response)
    if info.get("status") != "OK" or not isinstance(info.get("synchronized"), bool):
        raise RuntimeError("Monero-RPC liefert keinen gueltigen Synchronisationsstatus.")
    return info


def primary_address(address):
    from wallet import validate
    validate(address)
    if len(address) != 95 or not address.startswith("4"):
        raise ValueError("P2Pool: primaere Monero-Mainnet-Adresse mit 4 und 95 Zeichen verwenden, keine 8-Subadresse.")
    return address


def stop_process(process):
    if process.poll() is None:
        process.terminate()
        try:
            process.wait(timeout=20)
        except subprocess.TimeoutExpired:
            process.kill()
            process.wait(timeout=5)


def run(command):
    stop = threading.Event()
    for sig in (signal.SIGTERM, signal.SIGINT):
        signal.signal(sig, lambda *_: stop.set())
    if command == "node":
        data = NODE_DATA
        args = [str(binary("monerod")), "--config-file", str(ROOT / "monerod.conf"), "--non-interactive"]
    else:
        settings = json.loads(SETTINGS.read_text())
        if not settings["wallet"]:
            print("P2Pool bereitgestellt, aber eigene primaere4-Wallet fehlt. Kein Poolstart.", flush=True)
            return
        address = primary_address(settings["wallet"])
        while not stop.is_set():
            try:
                info = node_info()
            except (OSError, ValueError, RuntimeError) as error:
                print("P2Pool wartet: Monero-RPC nicht verfuegbar:", error, flush=True)
            else:
                if info["synchronized"]:
                    break
                print(f"P2Pool wartet auf Monero-Sync: {info['height']}/{info['target_height']}", flush=True)
            stop.wait(30)
        if stop.is_set():
            return
        data = POOL_DATA
        args = [str(binary("p2pool")), "--host", "127.0.0.1", "--rpc-port", "18081",
                "--zmq-port", "18083", "--wallet", address,
                "--stratum", "127.0.0.1:3333", "--p2p", "127.0.0.1:37888",
                "--mini", "--light-mode", "--no-upnp", "--no-color",
                "--out-peers", "10", "--in-peers", "10", "--loglevel", "1",
                "--data-dir", str(POOL_DATA), "--data-api", str(POOL_DATA / "api"), "--local-api"]
    if shutil.disk_usage(data).free < 30 * 1024 ** 3:
        raise RuntimeError("Weniger als30GiB freie Platte; Monero/P2Pool bleibt zum Website-Schutz gestoppt.")
    process = subprocess.Popen(args, cwd=data)
    try:
        while not stop.is_set():
            if process.poll() is not None:
                raise RuntimeError(f"{command} wurde unerwartet beendet: Exit{process.returncode}")
            if shutil.disk_usage(data).free < 30 * 1024 ** 3:
                raise RuntimeError("Freie Platte unter30GiB; Monero/P2Pool wird zum Website-Schutz beendet.")
            stop.wait(30)
    finally:
        stop_process(process)


if __name__ == "__main__":
    try:
        run(sys.argv[1])
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as error:
        print("FEHLER:", error, file=sys.stderr, flush=True)
        raise SystemExit(78)
