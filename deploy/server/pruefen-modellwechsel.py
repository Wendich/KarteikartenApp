#!/usr/bin/env python3
"""Expliziter Live-Zugangstest; schaltet keine Gewichte und benutzt nur den privaten Produktionskey."""
import json
import threading
import time
import urllib.error
import urllib.request

import modellwechsel as manager


def main():
    name = manager.validate(manager.inspect(), laufend=True)
    model_id = manager.ALL[name]["id"]
    manager.idle(8081)
    meta = manager.verify_models(name, port=8080, laufend=True)
    for wrong in [*(m["id"] for k, m in manager.ALL.items() if k != name),
                  "not-a-real-local-model"]:
        try:
            manager.api("/v1/chat/completions",
                        {"model": wrong, "messages": [], "max_tokens": 1}, port=8080)
        except urllib.error.HTTPError as error:
            code = error.code
            error.close()
            if code != 404:
                raise RuntimeError("Inaktives Modell wird nicht eindeutig abgelehnt.")
        else:
            raise RuntimeError("Inaktives Modell erreicht faelschlich die Inferenz.")
    output = {}

    def stream():
        try:
            request = urllib.request.Request(
                "http://127.0.0.1:8080/v1/chat/completions",
                data=json.dumps({
                    "model": model_id,
                    "messages": [{"role": "user", "content":
                                  "Schreibe einen kurzen vierzeiligen Reim ueber einen ruhigen Wald."}],
                    "max_tokens": 64, "temperature": 0, "stream": True,
                    "chat_template_kwargs": {"enable_thinking": False},
                }).encode(),
                headers={"Authorization": "Bearer " + manager.credentials(),
                         "Content-Type": "application/json"})
            content = ""
            done = False
            models = set()
            with urllib.request.urlopen(request, timeout=300) as response:
                if not response.headers["Content-Type"].startswith("text/event-stream"):
                    raise RuntimeError("SSE-Header fehlt.")
                for line in response:
                    if not line.startswith(b"data: "):
                        continue
                    data = line[6:].strip()
                    if data == b"[DONE]":
                        done = True
                        break
                    chunk = json.loads(data)
                    models.add(chunk.get("model"))
                    for choice in chunk.get("choices", []):
                        content += choice.get("delta", {}).get("content", "") or ""
            output.update(done=done, zeichen=len(content), model_ids=sorted(models))
        except Exception as error:
            output["error_type"] = type(error).__name__

    thread = threading.Thread(target=stream)
    thread.start()
    refused = False
    try:
        deadline = time.monotonic() + 60
        while time.monotonic() < deadline:
            if any(slot["is_processing"] for slot in manager.api("/slots", port=8080)):
                break
            time.sleep(.1)
        else:
            raise RuntimeError("Kein belegter Slot im Streamingtest beobachtet.")
        # Do not invoke switch here: even a broken lock must not actually change a model in a test.
        try:
            with manager.admission_lock(True):
                pass
        except manager.Refused:
            refused = True
        if not refused:
            raise RuntimeError("Laufender Stream wird nicht durch die Wechsel-Sperre geschuetzt.")
    finally:
        thread.join(320)
    if thread.is_alive() or not output.get("done") or output.get("zeichen", 0) < 1:
        raise RuntimeError("Streamingtest lieferte keine vollstaendige sichtbare Antwort.")
    if output["model_ids"] != [model_id] or manager.validate(manager.inspect()) != name:
        raise RuntimeError("Streamingidentitaet stimmt nicht.")
    result = {"aktiv": name, "model_id": model_id, "meta": meta, "stream": output,
              "busy_lock_verweigert": refused, "inaktive_ids_http": 404}
    with (manager.STATE / ("zugangstest-" + name + ".json")).open("w") as file:
        __import__("os").chmod(file.name, 0o600)
        json.dump(result, file, indent=2)
        file.write("\n")
    print(json.dumps(result, indent=2))


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        raise SystemExit("Live-Test fehlgeschlagen (" + type(error).__name__ + ").")
