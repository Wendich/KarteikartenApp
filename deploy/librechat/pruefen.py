#!/usr/bin/env python3
"""Isolierter Integrationstest: keine Produktionskonten oder produktiven Schluessel."""
import base64
import fcntl
import hashlib
import http.client
import http.cookies
import http.server
import json
import os
from pathlib import Path
import re
import secrets
import sqlite3
import subprocess
import sys
import tempfile
import threading
import time
import urllib.parse


def main():
    app = Path(sys.argv[1]).resolve()
    with tempfile.TemporaryDirectory(prefix="librechat-test-") as verzeichnis:
        temp = Path(verzeichnis)
        key = temp / "signatur.pem"
        subprocess.run(["openssl", "genpkey", "-algorithm", "RSA", "-pkeyopt",
                        "rsa_keygen_bits:2048", "-out", str(key)], check=True,
                       stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
        geheimnis = secrets.token_hex(32)
        weiterleitungen = []
        modell_anfragen = []
        modell_daten = {"data": [{"id": "test-qwen"}]}
        modell_status = 200
        stream_begonnen = threading.Event()
        stream_freigabe = threading.Event()
        model_override = temp / "modellwechsel/modelle.json"

        class Modell(http.server.BaseHTTPRequestHandler):
            def do_GET(self):
                weiterleitungen.append((self.path, self.headers.get("Authorization"), self.headers.get("Cookie")))
                self.send_response(modell_status)
                self.send_header("Content-Type", "application/json")
                self.end_headers()
                self.wfile.write(model_override.read_bytes() if model_override.exists() else json.dumps(modell_daten).encode())

            def do_POST(self):
                assert self.headers.get("Content-Length") is not None, "Privater Modellzugang benoetigt Content-Length"
                if self.headers.get("Transfer-Encoding", "").lower() == "chunked":
                    teile = []
                    while True:
                        groesse = int(self.rfile.readline().split(b";", 1)[0].strip(), 16)
                        if groesse == 0:
                            while self.rfile.readline().strip():
                                pass
                            break
                        teile.append(self.rfile.read(groesse))
                        assert self.rfile.read(2) == b"\r\n"
                    payload = b"".join(teile)
                else:
                    payload = self.rfile.read(int(self.headers.get("Content-Length", "0")))
                daten = json.loads(payload)
                modell_anfragen.append(daten)
                self.send_response(200)
                legacy = daten.get("chat_template_kwargs") is not None
                self.send_header("Content-Type", "application/json" if legacy else "text/event-stream")
                self.end_headers()
                if daten.get("test") == "halten":
                    stream_begonnen.set()
                    stream_freigabe.wait(timeout=15)
                if legacy:
                    self.wfile.write(b'{"choices":[{"message":{"content":"Test"}}]}')
                else:
                    self.wfile.write(b'data: {"choices":[{"delta":{"content":"Test"}}]}\n\ndata: [DONE]\n\n')

            def log_message(self, *_):
                pass

        modell = http.server.ThreadingHTTPServer(("127.0.0.1", 0), Modell)
        threading.Thread(target=modell.serve_forever, daemon=True).start()
        env = os.environ | {
            "ASPNETCORE_ENVIRONMENT": "Production",
            "ConnectionStrings__DefaultConnection": f"Data Source={temp / 'website.db'}",
            "LibreChat__Aktiv": "true",
            "LibreChat__ClientSecret": geheimnis,
            "LibreChat__SignaturDatei": str(key),
            "LibreChat__Verschluesselung": secrets.token_hex(32),
            "LibreChat__Datenbank": str(temp / "oidc.db"),
            "LibreChat__Issuer": "https://blueprinthub.org/",
            "LibreChat__ChatUrl": "https://chat.blueprinthub.org/",
            "LokaleKi__Aktiv": "true",
            "LokaleKi__BaseUrl": f"http://127.0.0.1:{modell.server_port}/v1",
            "LokaleKi__Schluessel": "test-intern-nicht-an-browser",
            "LokaleKi__SchluesselDatei": "",
            "LokaleKi__Benutzer__0": "test-erlaubt",
            "BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR": str(temp / "modellwechsel"),
            "BLUEPRINTHUB_AUTO_MODEL_SWITCH": "1",
            "BLUEPRINTHUB_MODEL_MANAGER_SCRIPT": str(Path(__file__).with_name("SperrProbe") / "fake_manager.py"),
        }
        # Immer den aktuellen Quellstand testen, nicht einen alten Release-Build.
        subprocess.run(["dotnet", "build", str(app / "Karteikarten WebApp.csproj"), "-c", "Release", "--nologo", "-v", "q"],
                       check=True, stdout=subprocess.DEVNULL)
        probe = temp / "sperrprobe"
        subprocess.run(["dotnet", "build", str(Path(__file__).with_name("SperrProbe") / "SperrProbe.csproj"),
                        "-c", "Release", "-o", str(probe),
                        f"-p:GatewayApp={app / 'bin/Release/net10.0/Karteikarten WebApp.dll'}"], check=True)

        def legacy_test(erwartet):
            subprocess.run(["dotnet", str(probe / "SperrProbe.dll"),
                            f"http://127.0.0.1:{modell.server_port}/v1", erwartet], env=env, check=True)

        protokoll = (temp / "app.log").open("w+")
        prozess = subprocess.Popen(
            ["dotnet", str(app / "bin/Release/net10.0/Karteikarten WebApp.dll"),
             "--urls", "http://127.0.0.1:5081"],
            cwd=app, env=env, stdout=protokoll, stderr=subprocess.STDOUT)
        cookies = {}

        def token_laufzeiten_pruefen(tokens):
            def payload(token):
                encoded = token.split(".")[1]
                return json.loads(base64.urlsafe_b64decode(encoded + "=" * (-len(encoded) % 4)))
            identitaet = payload(tokens["id_token"])
            zugriff = payload(tokens["access_token"])
            identitaet_dauer = identitaet["exp"] - identitaet["iat"]
            zugriff_dauer = zugriff["exp"] - zugriff["iat"]
            print(f"SSO-Laufzeiten: ID {identitaet_dauer}s, Modellzugriff {zugriff_dauer}s.")
            assert identitaet_dauer == 600, "LibreChat-Anmeldung muss nach 10 Minuten erneuert werden"
            assert zugriff_dauer == 900, "Modellzugriff muss auf 15 Minuten begrenzt bleiben"
            assert zugriff["exp"] - identitaet["exp"] >= 299, "Anmeldung muss vor dem Modellzugriff ablaufen"

        def anfrage(pfad, methode="GET", daten=None, token=None, mit_cookies=True):
            h = {"Host": "blueprinthub.org", "X-Forwarded-Proto": "https"}
            if mit_cookies and cookies:
                h["Cookie"] = "; ".join(f"{k}={v}" for k, v in cookies.items())
            if token:
                h["Authorization"] = "Bearer " + token
            if daten is not None:
                if pfad.endswith("/chat/completions"):
                    h["Content-Type"] = "application/json"
                    daten = json.dumps(daten)
                else:
                    h["Content-Type"] = "application/x-www-form-urlencoded"
                    daten = urllib.parse.urlencode(daten)
            c = http.client.HTTPConnection("127.0.0.1", 5081, timeout=15)
            c.request(methode, pfad, daten, h)
            r = c.getresponse()
            body = r.read().decode()
            headers = dict(r.getheaders())
            if mit_cookies:
                for name, value in r.getheaders():
                    if name.lower() == "set-cookie":
                        jar = http.cookies.SimpleCookie()
                        jar.load(value)
                        cookies.update({k: v.value for k, v in jar.items()})
            status = r.status
            c.close()
            return status, headers, body

        def anmelden(name, ruecksprung="/konto/ki"):
            cookies.clear()
            s, _, body = anfrage("/konto/login?ReturnUrl=" + urllib.parse.quote(ruecksprung, safe=""))
            assert s == 200, (s, body)
            antiforgery = re.search(r'name="__RequestVerificationToken"[^>]*value="([^"]+)"', body)[1]
            s, h, body = anfrage("/konto/login", "POST", {
                "Benutzername": name, "Passwort": "test-passwort-2026",
                "ReturnUrl": ruecksprung, "__RequestVerificationToken": antiforgery})
            assert s == 302, (s, body)
            return h["Location"]

        def token_holen(name, scope="openid profile email offline_access website_api"):
            assert anmelden(name) == "/konto/ki"
            verifier = secrets.token_urlsafe(48)
            challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).decode().rstrip("=")
            query = {
                "client_id": "blueprinthub-librechat", "response_type": "code",
                "redirect_uri": "https://chat.blueprinthub.org/oauth/openid/callback",
                "scope": scope, "state": "test-zustand",
                "nonce": "test-nonce", "code_challenge": challenge, "code_challenge_method": "S256",
            }
            s, h, body = anfrage("/connect/authorize?" + urllib.parse.urlencode(query))
            assert s == 302, (s, body)
            parameter = urllib.parse.parse_qs(urllib.parse.urlsplit(h["Location"]).query)
            assert parameter["state"] == ["test-zustand"], parameter
            code = parameter["code"][0]
            daten = {
                "client_id": "blueprinthub-librechat", "client_secret": geheimnis,
                "grant_type": "authorization_code", "code": code, "code_verifier": verifier,
                "redirect_uri": query["redirect_uri"],
            }
            s, _, body = anfrage("/connect/token", "POST", daten, mit_cookies=False)
            assert s == 200, (s, body)
            tokens = json.loads(body)
            assert "id_token" in tokens and "refresh_token" in tokens
            tokens["_code_daten"] = daten
            return tokens

        try:
            for _ in range(90):
                if prozess.poll() is not None:
                    raise RuntimeError("Testanwendung wurde unerwartet beendet")
                try:
                    if anfrage("/")[0] == 200:
                        break
                except (OSError, http.client.HTTPException):
                    pass
                time.sleep(1)
            else:
                raise RuntimeError("Testanwendung wurde nicht bereit")

            with sqlite3.connect(temp / "website.db") as db:
                salt = secrets.token_bytes(16)
                digest = hashlib.pbkdf2_hmac("sha256", b"test-passwort-2026", salt, 100000, 32)
                hashwert = base64.b64encode(salt).decode() + ":" + base64.b64encode(digest).decode()
                for name in ["test-erlaubt", "test-gesperrt"]:
                    db.execute('INSERT INTO Benutzer (Benutzername, AnzeigeName, PasswortHash, WiederherstellungsHash, Erstellt) VALUES (?, ?, ?, ?, ?)',
                               (name, name, hashwert, "", "2026-01-01 00:00:00"))

            s, _, body = anfrage("/.well-known/openid-configuration", mit_cookies=False)
            assert s == 200, (s, body)
            discovery = json.loads(body)
            assert discovery["issuer"] == "https://blueprinthub.org/"
            assert "S256" in discovery["code_challenge_methods_supported"]
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", mit_cookies=False)
            assert s == 401, s
            assert not weiterleitungen
            tokens = token_holen("test-erlaubt")
            token_laufzeiten_pruefen(tokens)
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", token=tokens["id_token"], mit_cookies=False)
            assert s == 401, "Ein ID-Token darf keinen Modellzugriff erlauben"
            ohne_api = token_holen("test-erlaubt", "openid profile email offline_access")
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", token=ohne_api["access_token"], mit_cookies=False)
            assert s == 403, "Ein Token ohne API-Scope darf keinen Modellzugriff erlauben"
            manipuliert = tokens["access_token"][:-12] + "ungueltigABC"
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", token=manipuliert, mit_cookies=False)
            assert s == 401, "Manipulierte Signaturen muessen abgelehnt werden"
            s, _, body = anfrage("/connect/userinfo", token=tokens["access_token"], mit_cookies=False)
            assert s == 200 and json.loads(body)["preferred_username"] == "test-erlaubt", (s, body)
            s, _, body = anfrage("/internal/librechat/qwen/v1/models", token=tokens["access_token"], mit_cookies=False)
            assert s == 200, (s, body)
            assert weiterleitungen == [("/v1/models", "Bearer test-intern-nicht-an-browser", None)], weiterleitungen
            s, h, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"test": "stream"}, token=tokens["access_token"], mit_cookies=False)
            assert s == 200 and h["Content-Type"].startswith("text/event-stream") and "data: [DONE]" in body, (s, body)
            s, h, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen", "messages": [{"role": "user", "content": "Hallo"}]},
                token=tokens["access_token"], mit_cookies=False)
            assert s == 200 and "data: [DONE]" in body, (s, body)
            assert modell_anfragen[-1]["model"] == "test-qwen"
            vorher = len(modell_anfragen)
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-inaktiv", "messages": []}, token=tokens["access_token"], mit_cookies=False)
            assert s == 404 and json.loads(body)["error"]["code"] == "model_not_active", (s, body)
            assert len(modell_anfragen) == vorher, "Inaktive Modelle duerfen nicht weitergeleitet werden"
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": 123}, token=tokens["access_token"], mit_cookies=False)
            assert s == 400, (s, body)
            assert len(modell_anfragen) == vorher
            modell_daten = {"data": []}
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
            assert s == 503, (s, body)
            assert len(modell_anfragen) == vorher
            modell_daten = {"data": [{"id": "test-qwen"}]}
            modell_status = 503
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
            assert s == 503, (s, body)
            assert len(modell_anfragen) == vorher
            modell_status = 200
            steuerung = temp / "modellwechsel/wechsel.json"
            steuerung.write_text('{"phase":"wechsel"}')
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
            assert s == 503, (s, body)
            assert len(modell_anfragen) == vorher
            legacy_test("gesperrt")
            steuerung.write_text("{defekt")
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
            assert s == 503, (s, body)
            assert len(modell_anfragen) == vorher
            steuerung.write_text('{"phase":"bereit"}')
            with (steuerung.parent / "intake.lock").open("a+b") as sperre:
                fcntl.lockf(sperre, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
                s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                    {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
                assert s == 503, (s, body)
                assert len(modell_anfragen) == vorher
                legacy_test("gesperrt")
            legacy_test("bereit")
            vorher = len(modell_anfragen)
            legacy_test("inaktiv")
            assert len(modell_anfragen) == vorher
            ergebnisse = []
            stream = threading.Thread(target=lambda: ergebnisse.append(
                anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                    {"model": "test-qwen", "test": "halten"},
                    token=tokens["access_token"], mit_cookies=False)), daemon=True)
            stream.start()
            try:
                assert stream_begonnen.wait(timeout=5)
                with (steuerung.parent / "intake.lock").open("a+b") as sperre:
                    try:
                        fcntl.lockf(sperre, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
                    except BlockingIOError:
                        pass
                    else:
                        raise AssertionError("Streaming muss die fcntl-Wechselsperre bis zum Ende halten")
                steuerung.write_text('{"phase":"wechsel"}')
                s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                    {"model": "test-qwen"}, token=tokens["access_token"], mit_cookies=False)
                assert s == 503, (s, body)
            finally:
                stream_freigabe.set()
                stream.join(timeout=10)
                steuerung.write_text('{"phase":"bereit"}')
            assert len(ergebnisse) == 1 and ergebnisse[0][0] == 200 and "data: [DONE]" in ergebnisse[0][2]
            old_id = "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K"
            new_id = "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M"
            for model in (old_id, new_id):
                s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                    {"model": model}, token=tokens["access_token"], mit_cookies=False)
                assert s == 200 and "data: [DONE]" in body, (s, body)
                assert modell_anfragen[-1]["model"] == model
                assert json.loads(model_override.read_text())["data"][0]["id"] == model
            manager_log = steuerung.parent / "manager-anfragen.txt"
            before = manager_log.read_text()
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": new_id}, token=tokens["access_token"], mit_cookies=False)
            assert s == 200 and manager_log.read_text() == before, (s, body)
            legacy_test("automatisch")
            assert json.loads(model_override.read_text())["data"][0]["id"] == old_id
            with (steuerung.parent / "intake.lock").open("a+b") as sperre:
                fcntl.lockf(sperre, fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0)
                before = manager_log.read_text()
                s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                    {"model": new_id}, token=tokens["access_token"], mit_cookies=False)
                assert s == 503, (s, body)
                assert manager_log.read_text() == before
                assert json.loads(model_override.read_text())["data"][0]["id"] == old_id
            model_override.unlink()
            s, _, _ = anfrage("/internal/librechat/qwen/v1/slots", token=tokens["access_token"], mit_cookies=False)
            assert s == 404, s
            s, _, body = anfrage("/connect/token", "POST", {
                "client_id": "blueprinthub-librechat", "client_secret": geheimnis,
                "grant_type": "refresh_token", "refresh_token": tokens["refresh_token"]}, mit_cookies=False)
            assert s == 200 and "access_token" in json.loads(body), (s, body)
            erneuert = json.loads(body)
            token_laufzeiten_pruefen(erneuert)
            # LibreChat nutzt mitunter eine aeltere Kopie des Refresh-Tokens (Chat-Sitzung und MCP).
            # Das darf die Anmeldung nicht widerrufen (frueher: HTTP 401 im Chat). Gewartet wird laenger als die
            # Kulanzzeit von OpenIddict (30 s), im echten Fall lagen 8,5 Minuten dazwischen.
            time.sleep(31)
            s, _, body = anfrage("/connect/token", "POST", {
                "client_id": "blueprinthub-librechat", "client_secret": geheimnis,
                "grant_type": "refresh_token", "refresh_token": tokens["refresh_token"]}, mit_cookies=False)
            assert s == 200 and "access_token" in json.loads(body), ("Zweite Nutzung des Refresh-Tokens", s, body)
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=erneuert["access_token"], mit_cookies=False)
            assert s == 200, ("Erstes erneuertes Token nach zweiter Nutzung widerrufen", s, body)
            s, _, body = anfrage("/internal/librechat/qwen/v1/chat/completions", "POST",
                {"model": "test-qwen"}, token=erneuert["access_token"], mit_cookies=False)
            assert s == 200 and "data: [DONE]" in body, (s, body)
            proxy_abrufe = len(weiterleitungen)
            gesperrt = token_holen("test-gesperrt")
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", token=gesperrt["access_token"], mit_cookies=False)
            assert s == 403, s
            assert len(weiterleitungen) == proxy_abrufe
            assert anmelden("test-erlaubt", "https://example.invalid/") == "/", "Externer ReturnUrl muss verworfen werden"
            with sqlite3.connect(temp / "website.db") as db:
                db.execute("DELETE FROM Benutzer WHERE Benutzername = 'test-erlaubt'")
            s, _, _ = anfrage("/internal/librechat/qwen/v1/models", token=tokens["access_token"], mit_cookies=False)
            assert s == 403, s
            s, _, _ = anfrage("/connect/token", "POST", gesperrt["_code_daten"], mit_cookies=False)
            assert s == 400, "Autorisierungscode darf nicht zweimal nutzbar sein"
            print("OK: Discovery, Anmeldung, lokaler ReturnUrl, PKCE, Replay, Userinfo, Refresh mit Modellantwort, sichere Token-Laufzeiten, Modellwechsel, Streaming, Freigabeliste und geloeschte Konten.")
        except Exception:
            protokoll.flush()
            print((temp / "app.log").read_text()[-12000:], file=sys.stderr)
            raise
        finally:
            prozess.terminate()
            try:
                prozess.wait(timeout=15)
            except subprocess.TimeoutExpired:
                prozess.kill()
                prozess.wait()
            modell.shutdown()
            protokoll.close()


if __name__ == "__main__":
    main()
