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


def klang_messen(pfad):
    """Misst eine fertige Datei: gueltige Zahlen und Verteilung der Energie.

    Zweck ist eine Notbremse, kein Geschmacksurteil. Zwei Faelle sind messbar kaputt und
    sollen den Auftrag scheitern lassen, statt beim Nutzer als Datei zu landen:

      * Alle Werte gleich oder nicht endlich. Lief das Modell in NaN, schreibt soundfile
        daraus lauter -32768 - eine starre Gleichspannung (gemessen am 11.12.).
      * Fast nichts oberhalb 500 Hz. Ein Brummen hatte dort 0,3 bis 1,3 Prozent der
        Energie, gesunde Musik 35 Prozent und mehr; die Grenze von 2 Prozent liegt
        weit unter allem, was noch nach Musik klingt.
    """
    import numpy as np
    import soundfile as klangdatei
    daten, rate = klangdatei.read(str(pfad), dtype="float32", always_2d=True)
    mono = daten.mean(axis=1)
    if mono.size == 0:
        return {"gueltig": False, "grund": "Die Datei enthaelt keine Tonwerte."}
    if not bool(np.isfinite(mono).all()):
        return {"gueltig": False, "grund": "Die Datei enthaelt NaN- oder Unendlich-Werte."}
    if float(mono.max() - mono.min()) < 1e-4:
        return {"gueltig": False, "grund": "Die Datei ist eine starre Gleichspannung ohne Ton."}
    spektrum = np.abs(np.fft.rfft(mono)) ** 2
    frequenz = np.fft.rfftfreq(mono.size, 1.0 / rate)
    gesamt = float(spektrum.sum())
    if gesamt <= 0.0:
        return {"gueltig": False, "grund": "Die Datei ist stumm."}
    unter100 = float(spektrum[frequenz < 100.0].sum()) / gesamt
    ueber500 = float(spektrum[frequenz > 500.0].sum()) / gesamt
    mass = {"unter_100hz": round(unter100, 4), "ueber_500hz": round(ueber500, 4)}
    if ueber500 < 0.02:
        return {"gueltig": False, "grund": f"Nur Brummen: oberhalb 500 Hz liegen "
                                           f"{ueber500 * 100:.1f} Prozent der Energie.", **mass}
    return {"gueltig": True, **mass}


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

    # Die Aufmerksamkeit bleibt auf dem Verfahren, das ACE-Step selbst aussucht (hier "sdpa").
    # Am 10.12. stand hier eine Umstellung auf "eager" von Hand - gedacht als Schutz gegen
    # Ueberlauf in bfloat16. Danach kam aus jedem Auftrag nur noch Brummen. Gemessen am
    # 11.12.: ueber 500 Hz lagen 0,3 bis 1,3 Prozent der Energie, unter 100 Hz 88 bis 92
    # Prozent; der Lauf vom 10.12. 18:07 mit genau denselben Sampler-Werten, aber "sdpa"
    # und ohne DCW, hatte oberhalb 500 Hz mehr Energie als unter 100 Hz - gesunde Musik.
    # Darum beides zurueck auf den Stand, in dem die Musik nachweislich gut war.
    if getattr(dit, "model", None) is not None and getattr(dit.model, "config", None) is not None:
        print(f"# Aufmerksamkeit: {getattr(dit.model.config, '_attn_implementation', '?')} "
              f"(wie von ACE-Step gewaehlt)", flush=True)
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
        # Wavelet-Korrektur (DCW) aus. ACE-Step schaltet sie fuer Turbo von sich aus ein und
        # rechnet damit in jedem Schritt an den Baendern des Latents (xL + s*(xL-yL), siehe
        # acestep/models/common/dcw_correction.py). Bis zum 10.12. lief sie nie mit, weil ihr
        # Import still scheiterte - und genau in dieser Zeit klang die Musik gut. Seit sie
        # mitlaeuft, kam aus allen drei Aufgaben nur Brummen (Messung im Kommentar oben).
        # Sie ist eine Verbesserung aus einem Papier fuer Bilder mit 50 Schritten; bei acht
        # Schritten auf dieser Karte bringt sie nichts und schadet hoerbar.
        dcw_enabled=False,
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

    # Sporadisches Brummen: dieselben Einstellungen liefern meist Musik, manchmal aber eine
    # Datei, in der fast alle Energie unter 100 Hz liegt (gemessen am 11.12.2026: erster Lauf
    # 100 % unter 100 Hz, zweiter Lauf mit neuem Startwert 60 % unter / 12 % ueber 500 Hz und
    # einwandfrei). Es haengt also am Startwert, nicht an der Aufgabe. Darum wird ein
    # unbrauchbares Ergebnis bis zu VERSUCHE-mal mit neuem Startwert neu gerechnet, statt den
    # Auftrag scheitern zu lassen. Die Zeitgrenze der Website kennt den Faktor (MusikAuftraege).
    #
    # Warum vier: beim Umbau eines hochgeladenen Liedes kommt etwa jedes zweite Ergebnis als
    # Brummen heraus (vom Nutzer am 11.12.2026 so beobachtet). Bei 50 Prozent bleiben nach vier
    # Versuchen rund 6 Prozent Ausfall ubrig; Rechenzeit kostet das nur, wenn es wirklich
    # schiefgeht.
    VERSUCHE = 4
    melden(25, "Musik wird gerechnet …")
    dateien, letzte_dateien, letzter_grund = [], [], ""
    for versuch in range(1, VERSUCHE + 1):
        if versuch > 1:
            # Neuer, zufaelliger Startwert - mit demselben kaeme wieder dasselbe Brummen.
            einstellungen = GenerationConfig(batch_size=1, use_random_seed=True,
                                             seeds=None, audio_format=format_)
            melden(25, f"Nur Brummen – Versuch {versuch} von {VERSUCHE} …")

        t = time.time()
        ergebnis = generate_music(dit, llm, params, einstellungen,
                                  save_dir=str(ausgabe), progress=fortschritt)
        uhr["erzeugen" if versuch == 1 else f"erzeugen{versuch}"] = round(time.time() - t, 1)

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

        melden(96, "Ergebnis wird geprueft …")
        schlecht = ""
        for eintrag in dateien:
            messung = klang_messen(ausgabe / eintrag["datei"])
            eintrag["klang"] = messung
            print(f"# Klang {eintrag['datei']} (Versuch {versuch}): {messung}", flush=True)
            if not messung.get("gueltig") and not schlecht:
                schlecht = messung.get("grund") or "unbrauchbar"
        if not schlecht:
            break

        # Die unbrauchbaren Dateien muessen weg: sonst sammelt die Website sie am Ende ein.
        letzte_dateien, letzter_grund = dateien, schlecht
        for eintrag in dateien:
            try:
                (ausgabe / eintrag["datei"]).unlink()
            except OSError:
                pass
        dateien = []
    else:
        (AUFTRAG / "ergebnis.json").write_text(json.dumps(
            {"ok": False, "grund": letzter_grund, "versuche": VERSUCHE,
             "meldung": f"Es kam {VERSUCHE}-mal nur Brummen heraus statt Musik. Das passiert "
                        "auf dieser Grafikkarte sporadisch - bitte noch einmal versuchen, "
                        "am besten mit einer anderen Beschreibung oder Laenge.",
             "dateien": letzte_dateien},
            ensure_ascii=False, indent=2) + "\n")
        raise SystemExit(f"Nach {VERSUCHE} Versuchen nur Brummen: {letzter_grund}")

    uhr["versuche"] = versuch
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
