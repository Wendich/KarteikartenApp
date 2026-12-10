#!/usr/bin/env python3
"""Erzeugt genau ein Lied mit ACE-Step 1.5 XL und beendet sich danach wieder.

Laeuft im Container aus dem Dockerfile daneben. Der Auftrag liegt als
/auftrag/auftrag.json, die fertigen Dateien landen in /auftrag/ausgabe, und der
Fortschritt geht Zeile fuer Zeile als

    @FORTSCHRITT <prozent> <text>

nach stdout – die Website liest das mit und zeigt es auf dem Reiter an.

Warum ein Lauf je Lied und kein dauerhafter Dienst: solange ACE-Step laeuft,
belegt es die Grafikkarte fast vollstaendig (gemessene Spitze 13,8 GB von 16 GB),
und dann ist kein Platz fuer das Sprachmodell. Ein Lauf je Lied gibt die Karte
sofort wieder frei; das Laden der Modelle kostet dafuer einmalig etwa eine halbe
bis eine Minute.
"""
import json
import os
import sys
import time
import traceback
from pathlib import Path

AUFTRAG = Path(os.environ.get("ACESTEP_AUFTRAG", "/auftrag"))
MODELLE = {"xl-turbo": "acestep-v15-xl-turbo",
           "xl-base": "acestep-v15-xl-base",
           "xl-sft": "acestep-v15-xl-sft"}
FORMATE = {"mp3", "flac", "wav"}


def melden(prozent, text):
    print(f"@FORTSCHRITT {int(prozent)} {text}", flush=True)


def zahl(wert, klein, gross, vorgabe):
    try:
        w = float(wert)
    except (TypeError, ValueError):
        return vorgabe
    return min(gross, max(klein, w))


def main():
    sys.stdout.reconfigure(line_buffering=True)
    plan = json.loads((AUFTRAG / "auftrag.json").read_text())

    modell = MODELLE.get(str(plan.get("modell", "xl-turbo")), MODELLE["xl-turbo"])
    turbo = modell.endswith("turbo")
    dauer = zahl(plan.get("dauer"), 10, 600, 120)
    # Turbo ist auf 1-20 Schritte destilliert, die Basis braucht 32-64.
    schritte = int(zahl(plan.get("schritte"), 1, 20 if turbo else 200, 8 if turbo else 48))
    startwert = int(zahl(plan.get("startwert"), 0, 2**31 - 1, 0))
    zufaellig = bool(plan.get("zufaellig", startwert <= 0))
    text = (plan.get("text") or "").strip() or "[Instrumental]"
    format_ = str(plan.get("format", "mp3")).lower()
    if format_ not in FORMATE:
        format_ = "mp3"

    ausgabe = AUFTRAG / "ausgabe"
    ausgabe.mkdir(parents=True, exist_ok=True)

    melden(2, "Umgebung wird vorbereitet …")
    import torch
    from acestep.handler import AceStepHandler
    from acestep.llm_inference import LLMHandler
    from acestep.inference import GenerationParams, GenerationConfig, generate_music

    if not torch.cuda.is_available():
        raise SystemExit("Die Grafikkarte ist im Container nicht sichtbar (ROCm/kfd).")
    print(f"# Karte: {torch.cuda.get_device_name(0)}, PyTorch {torch.__version__}", flush=True)

    uhr = {}
    melden(6, "Musikmodell wird geladen …")
    t = time.time()
    dit = AceStepHandler()
    dit.initialize_service(
        project_root=os.environ.get("ACESTEP_PROJECT_ROOT", "/modelle"),
        config_path=modell, device="cuda",
        # Auslagern ja, aber das DiT bleibt auf der Karte: so passt alles in 16 GB,
        # ohne dass bei jedem Rechenschritt 9 GB ueber den Bus wandern.
        offload_to_cpu=True, offload_dit_to_cpu=False,
        # Keine Quantisierung: 13,8 GB passen, und die INT8-Teile von torchao sind
        # fuer dieses PyTorch nicht gebaut (sie liefern NaN).
        quantization=None)
    uhr["modell_laden"] = round(time.time() - t, 1)

    melden(16, "Textmodell wird geladen …")
    t = time.time()
    llm = LLMHandler()
    llm.initialize(checkpoint_dir=os.environ.get("ACESTEP_CHECKPOINTS_DIR", "/modelle/checkpoints"),
                   lm_model_path="acestep-5Hz-lm-1.7B",
                   backend=os.environ.get("ACESTEP_LM_BACKEND", "pt"),
                   device="cuda", offload_to_cpu=True)
    uhr["text_laden"] = round(time.time() - t, 1)

    params = GenerationParams(
        caption=(plan.get("beschreibung") or "instrumental music")[:512],
        lyrics=text[:4096],
        duration=float(dauer),
        inference_steps=schritte,
        # shift wird fuer Turbo nicht automatisch gesetzt, 3.0 ist die Empfehlung.
        shift=3.0 if turbo else zahl(plan.get("shift"), 1.0, 5.0, 1.0),
        guidance_scale=zahl(plan.get("fuehrung"), 1.0, 15.0, 7.0),
        seed=-1 if zufaellig else startwert,
        thinking=bool(plan.get("denken", False)),
        vocal_language=str(plan.get("sprache", "de"))[:8],
    )
    for name, wert in (("bpm", plan.get("bpm")), ("keyscale", plan.get("tonart")),
                       ("timesignature", plan.get("taktart"))):
        if wert not in (None, "", 0) and hasattr(params, name):
            setattr(params, name, wert)

    einstellungen = GenerationConfig(batch_size=1, use_random_seed=zufaellig,
                                     seeds=None if zufaellig else [startwert],
                                     audio_format=format_)

    def fortschritt(anteil, desc=None, **_):
        try:
            a = float(anteil)
        except (TypeError, ValueError):
            return
        melden(25 + min(1.0, max(0.0, a)) * 70, desc or "Musik wird gerechnet …")

    melden(25, "Musik wird gerechnet …")
    t = time.time()
    ergebnis = generate_music(dit, llm, params, einstellungen,
                              save_dir=str(ausgabe), progress=fortschritt)
    uhr["erzeugen"] = round(time.time() - t, 1)

    if not getattr(ergebnis, "success", False):
        raise SystemExit(f"ACE-Step meldet einen Fehler: {getattr(ergebnis, 'error', 'unbekannt')}")

    dateien = []
    for stueck in ergebnis.audios:
        pfad = Path(stueck.get("path", ""))
        if pfad.is_file():
            dateien.append({"datei": pfad.name,
                            "bytes": pfad.stat().st_size,
                            "startwert": (stueck.get("params") or {}).get("seed"),
                            "tonart": stueck.get("key")})
    if not dateien:
        raise SystemExit("Der Lauf ist durchgelaufen, hat aber keine Datei geliefert.")

    melden(99, "Datei wird bereitgelegt …")
    (AUFTRAG / "ergebnis.json").write_text(json.dumps({
        "ok": True, "modell": modell, "dauer": dauer, "schritte": schritte,
        "format": format_, "dateien": dateien, "zeiten": uhr,
        "vram_spitze_gb": round(torch.cuda.max_memory_allocated() / 1e9, 2),
    }, ensure_ascii=False, indent=2) + "\n")
    melden(100, "Fertig.")
    print(f"# Zeiten: {uhr}, {uhr['erzeugen']} s Rechenzeit fuer {dauer:.0f} s Musik "
          f"(Faktor {uhr['erzeugen'] / dauer:.2f})", flush=True)


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception as fehler:  # noqa: BLE001 – der Grund soll ins Protokoll
        traceback.print_exc()
        print(f"@FORTSCHRITT 100 Fehlgeschlagen: {fehler}", flush=True)
        sys.exit(1)
