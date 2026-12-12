#!/usr/bin/env python3
"""Erkennt in einer Tondatei die gespielten Noten und schreibt sie als MIDI-Datei.

Aufruf:
    python noten.py --eingabe <ton.wav> --ziel <noten.mid> [Einstellungen]

Gerechnet wird mit Basic Pitch (Spotify, Apache-2.0). Das Modell ist ein ONNX-Netz von
0,22 MB, das im Paket mitgeliefert wird – keine Grafikkarte, kein TensorFlow.

Am Ende steht eine Zeile "@ERGEBNIS {…}" mit Zahlen zur Ausgabe; die Website liest sie
(Services/Noten/NotenAuftraege.cs). Fortschritt gibt Basic Pitch nicht her, nur Anfang und Ende.

Warum eine eigene ONNX-Sitzung: Basic Pitch legt seine Sitzung mit den Voreinstellungen an,
und die heißen "nimm alle Kerne" – auf diesem Server 144 Fäden neben Website, Sprachmodell und
Mining. Hier wird die Sitzung ersetzt und auf --faeden begrenzt (wie in deploy/piper/sprechen.py).
"""
import argparse
import json
import sys


def notenname(nummer: int) -> str:
    """MIDI-Nummer → Name, deutsch (H statt B), mit Oktave: 60 → C4."""
    namen = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "H"]
    return f"{namen[nummer % 12]}{nummer // 12 - 1}"


def main() -> int:
    p = argparse.ArgumentParser(description="Tondatei zu MIDI-Noten")
    p.add_argument("--eingabe", required=True, help="Tondatei (WAV, von der Website vorbereitet)")
    p.add_argument("--ziel", required=True, help="Pfad der zu schreibenden MIDI-Datei")
    p.add_argument("--faeden", type=int, default=8, help="Rechenfäden für ONNX (Vorgabe 8)")
    # Die vier Regler, die auf der Seite stehen. Die Vorgaben sind die von Basic Pitch selbst.
    p.add_argument("--anschlag", type=float, default=0.5,
                   help="Wie deutlich ein Ton anfangen muss (0,05–0,95; höher = weniger Noten)")
    p.add_argument("--tonschwelle", type=float, default=0.3,
                   help="Wie deutlich ein Ton klingen muss, um weiterzulaufen")
    p.add_argument("--mindestlaenge", type=float, default=127.7,
                   help="Kürzere Noten als dies (in Millisekunden) fliegen raus")
    p.add_argument("--tiefste", type=float, default=None, help="Tiefster erlaubter Ton in Hertz")
    p.add_argument("--hoechste", type=float, default=None, help="Höchster erlaubter Ton in Hertz")
    p.add_argument("--tempo", type=float, default=120.0, help="Tempo, das in die MIDI-Datei geschrieben wird")
    p.add_argument("--tonbeugung", action="store_true",
                   help="Tonhöhenverläufe (Pitch Bends) auch bei überlappenden Noten")
    a = p.parse_args()

    # Erst hier importieren: ein Aufruf mit falschen Argumenten soll nicht auf das Laden
    # von onnxruntime und librosa warten.
    import onnxruntime as ort
    from basic_pitch import ICASSP_2022_MODEL_PATH
    from basic_pitch.inference import Model, predict

    if not str(ICASSP_2022_MODEL_PATH).endswith(".onnx"):
        print(f"Unerwartetes Modell: {ICASSP_2022_MODEL_PATH} (ONNX erwartet).", file=sys.stderr)
        return 3

    modell = Model(ICASSP_2022_MODEL_PATH)
    einstellungen = ort.SessionOptions()
    einstellungen.intra_op_num_threads = max(1, a.faeden)
    einstellungen.inter_op_num_threads = 1
    modell.model = ort.InferenceSession(
        str(ICASSP_2022_MODEL_PATH), sess_options=einstellungen, providers=["CPUExecutionProvider"])

    _, midi, noten = predict(
        a.eingabe,
        model_or_model_path=modell,
        onset_threshold=a.anschlag,
        frame_threshold=a.tonschwelle,
        minimum_note_length=a.mindestlaenge,
        minimum_frequency=a.tiefste,
        maximum_frequency=a.hoechste,
        multiple_pitch_bends=a.tonbeugung,
        melodia_trick=True,
        midi_tempo=a.tempo,
    )

    # Erst unter einem Zwischennamen schreiben und dann umbenennen, damit die Website nie
    # eine halbfertige Datei sieht.
    import os
    zwischen = a.ziel + ".teil"
    midi.write(zwischen)
    os.replace(zwischen, a.ziel)

    tonhoehen = [n[2] for n in noten]
    ergebnis = {
        "noten": len(noten),
        "sekunden": round(max((n[1] for n in noten), default=0.0), 2),
        "tiefste": notenname(min(tonhoehen)) if tonhoehen else "",
        "hoechste": notenname(max(tonhoehen)) if tonhoehen else "",
        "bytes": os.path.getsize(a.ziel),
    }
    print("@ERGEBNIS " + json.dumps(ergebnis, ensure_ascii=False), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
