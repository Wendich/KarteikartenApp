#!/usr/bin/env python3
"""Inferenzzugang: keine Verwaltungsendpunkte, keine Schluessel in Logs."""
import hmac
import http.client
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import socket
import subprocess
import sys
import threading

from modellwechsel import STATE, Refused, admission_lock, credentials

GET_PATHS = {"/health", "/slots", "/v1/models", "/models", "/props"}
POST_PATHS = {"/v1/chat/completions", "/v1/completions", "/v1/embeddings",
              "/tokenize", "/detokenize"}


def active_id():
    state = json.loads((STATE / "wechsel.json").read_text())
    if state.get("phase") not in ("bereit", "erfolgreich") or not isinstance(state.get("model_id"), str):
        raise Refused("Modell nicht verifiziert bereit.")
    return state["model_id"]


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"
    server_version = "LokalerModellzugang"
    sys_version = ""

    def log_message(self, *args):
        pass

    def error(self, status, message):
        if getattr(self, "headers_sent", False):
            self.close_connection = True
            return
        payload = json.dumps({"error": {"message": message, "type": "model_access_error"}}).encode()
        self.send_response(status)
        self.send_header("Content-Type", "application/json")
        self.send_header("Content-Length", str(len(payload)))
        self.send_header("Connection", "close")
        self.end_headers()
        self.wfile.write(payload)
        self.close_connection = True

    def do_GET(self):
        self.forward(False)

    def do_POST(self):
        self.forward(True)

    def forward(self, post):
        try:
            self.connection.settimeout(30)
            path = self.path.split("?", 1)[0]
            if self.path != path or path not in (POST_PATHS if post else GET_PATHS):
                return self.error(404, "Endpunkt nicht freigegeben.")
            key = credentials()
            if path != "/health" and not hmac.compare_digest(
                self.headers.get("Authorization", "").encode(), ("Bearer " + key).encode()
            ):
                return self.error(401, "Autorisierung erforderlich.")
            body = None
            if post:
                if self.headers.get("Transfer-Encoding") or len(self.headers.get_all("Content-Length", [])) != 1:
                    return self.error(400, "Eindeutige Content-Length erforderlich.")
                length = int(self.headers["Content-Length"])
                if not 0 < length <= 32 * 1024 * 1024:
                    return self.error(413, "Anfragegroesse nicht freigegeben.")
                body = self.rfile.read(length)
                if len(body) != length:
                    return self.error(400, "Unvollstaendige Anfrage.")
                data = json.loads(body)
                if not isinstance(data, dict):
                    return self.error(400, "JSON-Objekt erforderlich.")
                with admission_lock(False):
                    model = active_id()
                    if path.startswith("/v1/") and data.get("model") != model:
                        return self.error(404, "Dieses Modell ist nicht aktiv. GGUF bewusst am Server wechseln.")
                    self.backend(path, body, key)
            else:
                self.backend(path, None, key)
        except Refused:
            self.error(503, "Modellwechsel oder laufende Wartung. Neue Anfrage spaeter wiederholen.")
        except (BrokenPipeError, ConnectionResetError):
            self.close_connection = True
        except (OSError, ValueError, KeyError, json.JSONDecodeError):
            self.error(503, "Lokales Modell derzeit nicht verfuegbar.")
        except Exception:
            self.error(503, "Modellzugang konnte Anfrage nicht sicher verarbeiten.")

    def backend(self, path, body, key):
        connection = http.client.HTTPConnection("127.0.0.1", 8081, timeout=900)
        try:
            connection.request("POST" if body is not None else "GET", path, body=body,
                               headers={"Authorization": "Bearer " + key,
                                        "Content-Type": "application/json", "Connection": "close"})
            response = connection.getresponse()
            self.send_response(response.status)
            content_type = response.getheader("Content-Type", "application/json")
            self.send_header("Content-Type", content_type)
            self.send_header("Connection", "close")
            if response.getheader("Content-Length"):
                self.send_header("Content-Length", response.getheader("Content-Length"))
            self.end_headers()
            self.headers_sent = True
            self.close_connection = True
            while block := response.read1(65536):
                self.wfile.write(block)
                self.wfile.flush()
        finally:
            connection.close()


class Server(ThreadingHTTPServer):
    daemon_threads = True
    request_queue_size = 32

    def handle_error(self, request, client_address):
        pass


def tailscale_addresses():
    """Addresses of the tailscale0 interface, empty when the device is absent."""
    found = []
    for family, flag, schalter in ((socket.AF_INET, "inet", "-4"), (socket.AF_INET6, "inet6", "-6")):
        try:
            output = subprocess.run(["ip", "-o", schalter, "addr", "show", "dev", "tailscale0"],
                                    capture_output=True, text=True, timeout=5, check=False).stdout
        except OSError:
            continue
        for line in output.splitlines():
            parts = line.split()
            if len(parts) > 3 and parts[2] == flag:
                address = parts[3].split("/")[0]
                if address and not address.startswith("fe80"):
                    found.append((family, address))
    return found


def serve(family, address, port=8080):
    """One listening socket; several run side by side in threads."""
    class Bound(Server):
        address_family = family

    with Bound((address, port), Handler) as server:
        print(f"lauscht auf {address}:{port}", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    credentials()
    # Existing inference endpoint only; there is deliberately no HTTP model-switch/Docker API.
    # Deliberately NOT 0.0.0.0: the website and LibreChat reach it over the loopback
    # device, direct clients such as Aider over Tailscale. Nothing else needs to see it,
    # and the host has no firewall of its own.
    endpoints = [(socket.AF_INET, "127.0.0.1")] + tailscale_addresses()
    threads = [threading.Thread(target=serve, args=(family, address), daemon=True)
               for family, address in endpoints]
    for thread in threads:
        thread.start()
    for thread in threads:
        thread.join()
