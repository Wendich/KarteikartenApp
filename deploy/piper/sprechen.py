#!/usr/bin/env python3
"""Spricht einen Text mit Piper und legt ihn als WAV-Datei ab.

Aufruf:
    python sprechen.py --stimme <stimme.onnx> --ziel <datei.wav> [--faeden 8] [--tempo 1.0]

Der Text kommt über die Standardeingabe (UTF-8), nicht als Argument: so kann er beliebige
Zeichen enthalten, ohne dass eine Kommandozeile ihn verstümmelt.

Warum dieses Skript und nicht `python -m piper`: Piper legt seine ONNX-Sitzung mit den
Voreinstellungen an, und die bedeuten „nimm alle Kerne“. Auf diesem Server sind das 144 Fäden
für einen Satz Text – gemessen 3 Minuten 47 Sekunden Rechenzeit für 4 Sekunden Ton, während
Website, Sprachmodell und Mining danebenliegen. Hier wird die Sitzung selbst gebaut und auf
--faeden begrenzt; mit 8 Fäden braucht derselbe Satz eine halbe Sekunde.
"""
import argparse
import json
import os
import sys
import wave


def main() -> int:
    p = argparse.ArgumentParser(description="Text zu Sprache mit Piper")
    p.add_argument("--stimme", required=True, help="Pfad zur .onnx-Stimme (daneben liegt .onnx.json)")
    p.add_argument("--ziel", required=True, help="Pfad der zu schreibenden WAV-Datei")
    p.add_argument("--faeden", type=int, default=8, help="Rechenfäden für ONNX (Vorgabe 8)")
    p.add_argument("--tempo", type=float, default=1.0, help="1.0 = normal, 0.8 = langsamer, 1.2 = schneller")
    a = p.parse_args()

    text = sys.stdin.read().strip()
    if not text:
        print("Kein Text auf der Standardeingabe.", file=sys.stderr)
        return 2

    # Erst hier importieren: ein Aufruf mit falschen Argumenten soll nicht 0,4 Sekunden
    # auf das Laden von onnxruntime warten.
    import onnxruntime
    from piper_tts import PiperVoice, SynthesisConfig
    from piper_tts.config import PiperConfig

    einstellungen = onnxruntime.SessionOptions()
    einstellungen.intra_op_num_threads = max(1, a.faeden)
    einstellungen.inter_op_num_threads = 1

    with open(a.stimme + ".json", "r", encoding="utf-8") as datei:
        aufbau = PiperConfig.from_dict(json.load(datei))
    sitzung = onnxruntime.InferenceSession(
        a.stimme, sess_options=einstellungen, providers=["CPUExecutionProvider"])
    stimme = PiperVoice(config=aufbau, session=sitzung)

    # Tempo 1.0 heißt: nichts vorgeben, dann gilt der Wert aus der Stimme selbst.
    # length_scale ist die Länge der Laute – größer ist langsamer, also der Kehrwert.
    sprechweise = SynthesisConfig(length_scale=None if abs(a.tempo - 1.0) < 0.01 else 1.0 / a.tempo)

    # Erst unter einem Zwischennamen schreiben und dann umbenennen: so sieht die Website
    # im Zwischenspeicher nie eine halbfertige Datei (os.replace ist unteilbar).
    zwischen = a.ziel + ".teil"
    try:
        with wave.open(zwischen, "wb") as ausgabe:
            stimme.synthesize_wav(text, ausgabe, sprechweise)
        os.replace(zwischen, a.ziel)
    except BaseException:
        try:
            os.unlink(zwischen)
        except OSError:
            pass
        raise
    return 0


if __name__ == "__main__":
    sys.exit(main())
