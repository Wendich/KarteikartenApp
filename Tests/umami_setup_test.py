import importlib.util
import json
import os
from pathlib import Path
import stat
import tempfile
import threading
import unittest
import urllib.error
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

spec = importlib.util.spec_from_file_location(
    "umami_setup", Path(__file__).resolve().parents[1] / "deploy" / "umami" / "einrichten.py")
setup = importlib.util.module_from_spec(spec)
spec.loader.exec_module(setup)


class UmamiSetupTest(unittest.TestCase):
    def test_prepare_and_bootstrap_are_private_and_idempotent(self):
        state = {"password": "umami", "user": None, "website": None, "changes": 0}

        class Handler(BaseHTTPRequestHandler):
            def log_message(self, *_):
                pass

            def reply(self, status_code, body):
                payload = json.dumps(body).encode()
                self.send_response(status_code)
                self.send_header("Content-Type", "application/json")
                self.send_header("Content-Length", str(len(payload)))
                self.end_headers()
                self.wfile.write(payload)

            def do_GET(self):
                if self.path == "/api/heartbeat":
                    self.reply(200, {})
                elif self.path.startswith("/api/users/"):
                    self.reply(200, state["user"])
                elif self.path == "/api/websites":
                    self.reply(200, {"data": [state["website"]] if state["website"] else []})
                else:
                    self.reply(404, {})

            def do_POST(self):
                body = json.loads(self.rfile.read(int(self.headers["Content-Length"])))
                if self.path == "/api/auth/login":
                    if body["username"] == "admin":
                        if body["password"] != state["password"]:
                            self.reply(401, {})
                        else:
                            self.reply(200, {"token": "test-admin", "user": {"id": "test-admin-id"}})
                    elif state["user"] and body["password"] == state["user"]["password"]:
                        self.reply(200, {"token": "test-service"})
                    else:
                        self.reply(401, {})
                elif self.path == "/api/users/test-admin-id":
                    state["password"] = body["password"]
                    state["changes"] += 1
                    self.reply(200, {})
                elif self.path == "/api/users":
                    state["user"] = body
                    state["changes"] += 1
                    self.reply(200, body)
                elif self.path == "/api/websites":
                    state["website"] = body
                    state["changes"] += 1
                    self.reply(200, body)
                else:
                    self.reply(404, {})

        server = ThreadingHTTPServer(("127.0.0.1", 0), Handler)
        thread = threading.Thread(target=server.serve_forever)
        thread.start()
        try:
            with tempfile.TemporaryDirectory(prefix="umami-setup-test-") as directory:
                setup.ORDNER = Path(directory) / "private"
                setup.ZUSTAND = setup.ORDNER / "umami-einrichtung.json"
                setup.UMGEBUNG = setup.ORDNER / "umami.env"
                setup.KONFIGURATION = setup.ORDNER / "umami.json"
                setup.BASIS = f"http://127.0.0.1:{server.server_port}"
                data = setup.vorbereiten()
                self.assertEqual(setup.vorbereiten(), data)
                self.assertFalse(setup.KONFIGURATION.exists())
                self.assertEqual(stat.S_IMODE(setup.ORDNER.stat().st_mode), 0o700)
                for file in [setup.ZUSTAND, setup.UMGEBUNG]:
                    self.assertEqual(stat.S_IMODE(file.stat().st_mode), 0o600)
                setup.bootstrap(data)
                self.assertEqual(state["changes"], 3)
                self.assertEqual(state["user"]["role"], "user")
                self.assertNotEqual(state["password"], "umami")
                self.assertNotIn("shareId", state["website"])
                self.assertEqual(stat.S_IMODE(setup.KONFIGURATION.stat().st_mode), 0o600)
                config = json.loads(setup.KONFIGURATION.read_text())["Umami"]
                self.assertTrue(config["Aktiv"])
                self.assertEqual(config["WebsiteId"], data["websiteId"])
                self.assertNotEqual(config["Passwort"], data["adminPasswort"])
                setup.bootstrap(data)
                self.assertEqual(state["changes"], 3)
                setup.UMGEBUNG.write_text("POSTGRES_PASSWORD=manually-changed\n")
                with self.assertRaisesRegex(RuntimeError, "unterscheiden"):
                    setup.vorbereiten()
        finally:
            server.shutdown()
            thread.join()
            server.server_close()


if __name__ == "__main__":
    unittest.main()
