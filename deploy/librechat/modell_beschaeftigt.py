#!/usr/bin/env python3
"""Prueft, ob das lokale Sprachmodell gerade eine Anfrage bearbeitet.

Frueher lag diese Funktion in deploy/mining/mining.py. Nach dem Entfernen des
Monero-Minings steht sie hier eigenstaendig, damit gateway_aktivieren.py und
login_zuruecksetzen.py weiterhin warten koennen, statt einen laufenden Chat
abzuschneiden.
"""
import json
from pathlib import Path
import urllib.request


WEBSITE_CONFIG = Path.home() / "KI-Ordner/Karteikarten App/Karteikarten WebApp/appsettings.Production.json"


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
