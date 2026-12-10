#!/usr/bin/env python3
"""Erzeugt genau ein Lied mit ACE-Step 1.5 XL und beendet sich danach wieder.

Drei Aufgaben, alle mit demselben Modell (XL-Turbo kann sie laut Modell-Tabelle):

    neu       aus Beschreibung und Liedtext ein neues Lied (text2music).
              Mit "stilvorlage" zusaetzlich ein hochgeladenes Lied als Stilvorbild
              (reference_audio, Staerke ueber "stilstaerke", 0,2 ist die Empfehlung).
    cover     ein hochgeladenes Lied neu einspielen: Melodie und Aufbau bleiben,
              Stil und Stimme kommen aus der Beschreibung.
    abschnitt nur den Bereich "von"-"bis" neu erzeugen, der Rest bleibt (repaint).

Bei cover und abschnitt bestimmt das Ausgangslied die Laenge ("duration is locked to
the source audio", acestep/inference.py), und ACE-Step ueberspringt dabei das
Textmodell - es wird fuer diese Aufgaben gar nicht geladen.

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
# Welche Aufgabe heisst bei ACE-Step wie, und braucht sie ein Ausgangslied?
AUFGABEN = {"neu": "text2music", "cover": "cover", "abschnitt": "repaint"}
MIT_QUELLE = {"cover", "abschnitt"}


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

    aufgabe = str(plan.get("aufgabe", "neu"))
    if aufgabe not in AUFGABEN:
        aufgabe = "neu"

    def datei_aus_auftrag(name):
        """Eine vom Auftrag mitgebrachte Datei - nur direkt im Auftragsordner."""
        if not name:
            return None
        pfad = (AUFTRAG / Path(str(name)).name)
        if not pfad.is_file():
            raise SystemExit(f"Die Datei {pfad.name} liegt nicht im Auftragsordner.")
        return str(pfad)

    quelle = datei_aus_auftrag(plan.get("quelle"))
    if aufgabe in MIT_QUELLE and quelle is None:
        raise SystemExit(f"Die Aufgabe '{aufgabe}' braucht ein Ausgangslied ('quelle').")
    stilvorlage = datei_aus_auftrag(plan.get("stilvorlage")) if aufgabe == "neu" else None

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
    from acestep.constants import TASK_INSTRUCTIONS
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

    # Aufmerksamkeit von Hand auf "eager" stellen. ACE-Step macht das selbst, aber nur
    # fuer NVIDIA-Karten vor Ampere: es fragt torch.cuda.get_device_capability() ab, und
    # eine Radeon VII meldet dort 9.0, also "kann bfloat16". Kann sie aber nicht in
    # Hardware - und das zusammengefasste SDPA-Verfahren laeuft beim Weichmachen
    # (softmax) ueber, je laenger das Stueck, desto schlimmer. Bei 20 Sekunden fiel das
    # nicht auf, bei zwei Minuten kam nur noch ein Brummen heraus, bei einem Lauf sogar
    # lauter NaN-Werte. "eager" rechnet das softmax in float32 und ist damit sicher;
    # ACE-Steps eigener Kommentar dazu steht in init_service_loader.py (Fehler #924/#927).
    # Das Modell liest die Einstellung bei jedem Schritt neu, deshalb genuegt sie hier.
    if getattr(dit, "model", None) is not None and getattr(dit.model, "config", None) is not None:
        vorher = getattr(dit.model.config, "_attn_implementation", "?")
        dit.model.config._attn_implementation = "eager"
        print(f"# Aufmerksamkeit: {vorher} -> eager (bfloat16-Sicherheit auf gfx906)", flush=True)
    uhr["modell_laden"] = round(time.time() - t, 1)

    # Cover und Abschnitt haengen am Ausgangslied; ACE-Step ueberspringt dabei das
    # Textmodell ohnehin (DIRECT_CONDITIONING_TASKS in acestep/inference.py), und
    # generate_music nimmt ausdruecklich llm_handler=None. Also gar nicht laden.
    llm = None
    if aufgabe not in MIT_QUELLE:
        melden(16, "Textmodell wird geladen …")
        t = time.time()
        llm = LLMHandler()
        llm.initialize(checkpoint_dir=os.environ.get("ACESTEP_CHECKPOINTS_DIR", "/modelle/checkpoints"),
                       lm_model_path="acestep-5Hz-lm-1.7B",
                       backend=os.environ.get("ACESTEP_LM_BACKEND", "pt"),
                       device="cuda", offload_to_cpu=True)
        uhr["text_laden"] = round(time.time() - t, 1)

    # Bei cover und abschnitt gibt das Ausgangslied die Laenge vor; -1 heisst
    # „nimm sie aus dem Lied“ (acestep/inference.py setzt audio_duration dann selbst).
    von = zahl(plan.get("von"), 0, 3600, 0.0)
    bis = zahl(plan.get("bis"), -1, 3600, -1.0)
    if aufgabe == "abschnitt" and bis != -1 and bis <= von:
        raise SystemExit("Der Abschnitt endet nicht nach seinem Anfang.")
    stilstaerke = zahl(plan.get("stilstaerke"), 0.05, 1.0, 0.2)

    params = GenerationParams(
        task_type=AUFGABEN[aufgabe],
        instruction=TASK_INSTRUCTIONS[AUFGABEN[aufgabe]],
        src_audio=quelle,
        reference_audio=stilvorlage,
        audio_cover_strength=stilstaerke if stilvorlage else 1.0,
        repainting_start=von,
        repainting_end=bis,
        caption=(plan.get("beschreibung") or "instrumental music")[:512],
        lyrics=text[:4096],
        duration=-1.0 if aufgabe in MIT_QUELLE else float(dauer),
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
        "ok": True, "aufgabe": aufgabe, "modell": modell,
        "dauer": dauer, "schritte": schritte,
        "format": format_, "dateien": dateien, "zeiten": uhr,
        "vram_spitze_gb": round(torch.cuda.max_memory_allocated() / 1e9, 2),
    }, ensure_ascii=False, indent=2) + "\n")
    melden(100, "Fertig.")
    print(f"# Zeiten: {uhr}, Aufgabe {aufgabe}, {uhr['erzeugen']} s Rechenzeit", flush=True)


if __name__ == "__main__":
    try:
        main()
    except SystemExit:
        raise
    except Exception as fehler:  # noqa: BLE001 – der Grund soll ins Protokoll
        traceback.print_exc()
        print(f"@FORTSCHRITT 100 Fehlgeschlagen: {fehler}", flush=True)
        sys.exit(1)
