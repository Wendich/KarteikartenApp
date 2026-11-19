#!/usr/bin/env python3
"""Bestehenden geschuetzten Miner auf lokalen P2Pool vorbereiten."""
from pathlib import Path
import json
import shutil
import subprocess
import time

from install_p2pool import ROOT, SOURCE
from p2pool_runtime import primary_address


def main():
    settings = Path.home() / ".config/blueprinthub/mining.json"
    data = json.loads(settings.read_text())
    if data["wallet"]:
        primary_address(data["wallet"])
    backup = ROOT / "vor-p2pool"
    if not backup.exists():
        backup.mkdir(mode=0o700)
        shutil.copy2(settings, backup / "mining.json")
        for name in ("mining.py", "p2pool_runtime.py"):
            if (ROOT / name).exists():
                shutil.copy2(ROOT / name, backup / name)
        (backup / "mining.json").chmod(0o600)
    subprocess.run(["systemctl", "--user", "stop", "blueprinthub-mining.service"], check=True)
    for name in ("mining.py", "wallet.py", "p2pool_runtime.py"):
        shutil.copy2(SOURCE / name, ROOT / name)
        (ROOT / name).chmod(0o600)
    for folder in ("monero", "p2pool"):
        path = Path.home() / ".local/share/blueprinthub" / folder
        path.mkdir(parents=True, exist_ok=True)
        path.chmod(0o700)
    (Path.home() / ".local/share/blueprinthub/p2pool/api").mkdir(exist_ok=True)
    node_data = Path.home() / ".local/share/blueprinthub/monero"
    config = (f"data-dir={node_data}\nlog-file={node_data / 'monerod.log'}\n"
        "log-level=0\nprune-blockchain=1\nsync-pruned-blocks=1\n"
        "rpc-bind-ip=127.0.0.1\nrpc-bind-port=18081\n"
        "zmq-pub=tcp://127.0.0.1:18083\np2p-bind-ip=127.0.0.1\n"
        "p2p-bind-port=18080\nno-igd=1\nout-peers=8\nin-peers=0\n"
        "max-concurrency=2\nblock-sync-size=20\n"
        "block-download-max-size=134217728\nmax-txpool-weight=134217728\n"
        "limit-rate-up=256\nlimit-rate-down=1024\n"
        "db-sync-mode=safe:sync:1000\n")
    (ROOT / "monerod.conf").write_text(config)
    (ROOT / "monerod.conf").chmod(0o600)
    units = Path.home() / ".config/systemd/user"
    for name in ("blueprinthub-monero.service", "blueprinthub-p2pool.service"):
        dest = units / name
        if dest.exists() and dest.read_text() != (SOURCE / name).read_text():
            raise RuntimeError("Bestehender abweichender Monero/P2Pool-Dienst wird nicht ueberschrieben.")
        shutil.copy2(SOURCE / name, dest)
    data["pool"] = "127.0.0.1:3333"
    data.setdefault("start_requested", False)
    temp = settings.with_name(settings.name + ".new")
    temp.write_text(json.dumps(data, indent=2) + "\n")
    temp.chmod(0o600)
    temp.replace(settings)
    subprocess.run(["systemctl", "--user", "daemon-reload"], check=True)
    subprocess.run(["systemctl", "--user", "enable", "--now", "blueprinthub-monero.service"], check=True)
    for _ in range(60):
        from p2pool_runtime import node_info
        try:
            info = node_info()
        except (OSError, ValueError, RuntimeError):
            time.sleep(1)
        else:
            print("Monero-RPC bereit:", json.dumps({key: info[key] for key in
                ("height", "target_height", "synchronized", "outgoing_connections_count")}), flush=True)
            break
    else:
        subprocess.run(["journalctl", "--user", "-u", "blueprinthub-monero.service", "-n", "20", "--no-pager"], check=True)
        raise RuntimeError("Monero-RPC nach60Sekunden nicht bereit.")
    print("Lokaler P2Pool-Mini als Minerziel vorbereitet; Node synchronisiert im Hintergrund.", flush=True)
    print("Keine Wallet: P2Pool und Mining starten erst nach eigener primaerer4-Adresse.", flush=True)


if __name__ == "__main__":
    main()
