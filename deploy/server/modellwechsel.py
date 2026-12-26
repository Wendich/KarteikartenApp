#!/usr/bin/env python3
"""Privater, serialisierter Wechsel gepruefter lokaler GGUF-Modelle; es ist immer genau eines geladen."""
import argparse
import contextlib
import errno
import fcntl
import json
import os
from pathlib import Path
import subprocess
import sys
import time
import urllib.error
import urllib.request

ROOT = Path.home() / "KI-Ordner/Karteikarten App"
CONFIG = ROOT / "Karteikarten WebApp/appsettings.Production.json"
STATE = Path.home() / ".local/share/blueprinthub/modellwechsel"
IMAGE = "sha256:e2c6eb94324ad55e5dff32d85b81f56b93f5bb866c877c5c439bf16d7c3b69eb"
OLD_BACKUP = "llama-qwen36-vor-wechsel"
PROXY = "blueprinthub-modellzugang.service"
# Freigegebene Modelle. Es laeuft immer genau eines; STANDARD ist die Vorgabe.
# ngl/ncmoe: GPU-Schichten bzw. MoE-Experten-Schichten auf der CPU (Radeon VII, 16 GB VRAM).
# ctx: Kontextgroesse in Tokens (pro Modell; Vorgabe 16384).
# mems: RAM-Knoten. NUMA 0 gehoert der Website; alle Modelle laufen strikt auf NUMA 1 (seit 2026-12 92 GB).
# Rechenkerne und Faeden des Modellcontainers. Vorgabe: Prozessor 2 (CPUs 48-95), damit die
# Website Prozessor 1 fuer sich behaelt. Sehr grosse Modelle duerfen das je Eintrag ueber
# "cpus"/"faeden" aufweiten; "mems" regelt davon unabhaengig die RAM-Knoten.
KERNE_STANDARD = "48-95"
FAEDEN_STANDARD = "24"
# Ladeart (--load-mode): wie llama.cpp die Gewichtsdatei in den Speicher holt.
#   none  Normal lesen. Die Daten liegen danach doppelt im Speicher, einmal im
#         Dateizwischenspeicher des Kernels und einmal im Modellspeicher. Fuer die kleinen
#         Modelle seit jeher so und bewaehrt - sie sind klein genug, dass das nicht stoert.
#   dio   DirectIO: liest am Dateizwischenspeicher vorbei direkt in den Modellspeicher.
#         Richtig fuer grosse Modelle, die gerade noch in den Arbeitsspeicher passen.
#         Gemessen am 18.12.2026 (Neustart des Servers, Qwen3-235B mit "none"): 2 x 97 GB
#         passen nicht in 168 GB, also raeumte der Kernel dauernd auf (kswapd ueber zwei
#         Minuten Rechenzeit, 212 Mio. weggeworfene Speicherseiten), und 3 GB wurden auf die
#         Platte ausgelagert - auch Teile der Website.
#   mmap  Datei nur einblenden und beim Rechnen stueckweise von der SSD holen. Die EINZIGE
#         Art, mit der ein Modell laufen kann, das groesser ist als der Arbeitsspeicher.
#         Mit "none" wuerde so eines beim Laden scheitern.
LADEART_STANDARD = "none"
# Umordnen der Gewichte beim Laden (--repack; llama.cpp hat es von Haus aus an, "--no-repack"
# schaltet es ab). Das Umordnen macht das spaetere Rechnen auf der CPU schneller, kostet aber
# Ladezeit auf genau EINEM Kern - das Einlesen selbst ist in llama.cpp nicht auf mehrere Kerne
# verteilt, "-t" gilt nur fuers Rechnen. Beim Neustart am 18.12.2026 brauchte Qwen3-235B ueber
# 20 Minuten, davon 1177 s reine Nutzerzeit gegen nur 33 s Systemzeit: die Zeit ging also fast
# vollstaendig in Rechenarbeit des Programms, nicht ins Lesen (die Platte stand zuletzt bei
# 0 MB/s). Das Umordnen ist dafuer die naheliegende Erklaerung, bewiesen ist es nicht (perf
# braucht hier root). Abschalten ist ein TAUSCH: schnelleres Laden gegen moeglicherweise
# langsameres Antworten - vor einer Umstellung beides messen.
UMORDNEN_STANDARD = True
MODELS = {
    "qwen35b": {
        "name": "Qwen 3.5 35B-A3B (Q6_K)",
        "id": "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K",
        "path": "/models/qwen35-35b-a3b-q6-k/Qwen3.5-35B-A3B-Q6_K.gguf",
        "files": [("Qwen3.5-35B-A3B-Q6_K.gguf", 28852861568)],
        "manifest": ("unsloth/Qwen3.5-35B-A3B-GGUF", "bc014a17be43adabd7066b7a86075ff935c6a4e2", "Q6_K",
                     ["56ddab06cc049b66fee8cff294c0b0e5e848f3381ed0da1a3a16a7bd80e8280a"]),
        # Hybrides Modell: nur jede 4. Schicht hat volle Attention, KV-Cache ~20 KiB/Token (256k ~5 GB VRAM).
        # ncmoe 32: VRAM ~15,4 GB beim Start, ~27 tok/s; 38k-Token-Test: 101 tok/s Einlesen, 17 tok/s Antwort.
        # Seit NUMA 1 92 GB hat: volles Kontextfenster 256k (n_ctx_train), dafuer mehr Experten im RAM.
        "ngl": "99", "ncmoe": "32", "mems": "0,1", "ctx": "262144",
        "frueher": [{"ngl": "99", "ctx": "262144", "ncmoe": "32", "mems": "1"},
                    {"ngl": "99", "ctx": "16384", "ncmoe": "24", "mems": "1"},
                    {"ngl": "99", "ctx": "65536", "ncmoe": "24", "mems": "1"}],
        "params": (34660610688, 34660610688),
    },
    "devstral24b": {
        "name": "Devstral Small 2 24B (Q4_K_M)",
        "id": "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M",
        "path": "/models/devstral-small-2-24b-q4-k-m/Devstral-Small-2-24B-Instruct-2512-Q4_K_M.gguf",
        "files": [("Devstral-Small-2-24B-Instruct-2512-Q4_K_M.gguf", 14334446752)],
        "manifest": ("unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF", "6e458b8add42681bfd023de5eab93637694aaf82",
                     "Q4_K_M", ["d14ba9edee1bb4c4996a726deb81e49ae81800a3216f0774634238c380aee496"]),
        # Dichtes Modell, KV-Cache ~160 KiB/Token (~40 GiB bei 256k = offizielles Maximum laut Mistral;
        # die GGUF nennt 393216 per YaRN). Nur 6 der 40 Schichten auf der GPU (VRAM ~13,6 GB beim Start;
        # ngl 8 waren schon 16,5 GB), Rest auf NUMA 1 (~50 GB). Dadurch nur ~3 tok/s.
        "ngl": "6", "ncmoe": "0", "mems": "0,1", "ctx": "262144",
        # Frueher ausgelieferte Einstellungen: als laufender Ausgangszustand eines Wechsels weiter erlaubt.
        "frueher": [{"ngl": "6", "ctx": "262144", "mems": "1"},
                    {"ngl": "32", "ctx": "16384", "mems": "1"},
                    {"ngl": "13", "ctx": "155648", "mems": "1"},
                    {"ngl": "8", "ctx": "262144", "mems": "1"}],
        "params": (23572403200, 23572403200),
    },
    "gptoss120b": {
        "name": "gpt-oss-120b (MXFP4)",
        "id": "ggml-org/gpt-oss-120b-GGUF:MXFP4",
        "path": "/models/gpt-oss-120b-mxfp4/gpt-oss-120b-MXFP4.gguf",
        "files": [("gpt-oss-120b-MXFP4.gguf", 63387346208)],
        "manifest": ("ggml-org/gpt-oss-120b-GGUF", "f59990363fbbb67f01bce03e5e7bf0929e3e320b", "MXFP4",
                     ["582bd40f6886200101f4c4ed9f25f3fe80cc14c86e9e2b37746cd8904a0c622d"]),
        # Seit NUMA 1 92 GB hat: Experten strikt dort (mems 1, ~58 GB), volles Modell-Kontextfenster 128k.
        # ncmoe 35: VRAM-Puffer fuer lange Eingaben. Mit ncmoe 34 stieg der VRAM beim Einlesen von 35k Tokens
        # kurz auf 17,14 von 17,16 GB (-fa off). ncmoe 33 war nicht schneller als 34 (~16 tok/s).
        "ngl": "99", "ncmoe": "35", "mems": "0,1", "ctx": "131072",
        "frueher": [{"ngl": "99", "ctx": "131072", "ncmoe": "35", "mems": "1"},
                    {"ngl": "99", "ctx": "16384", "ncmoe": "30", "mems": "0,1"},
                    {"ngl": "99", "ctx": "131072", "ncmoe": "33", "mems": "1"},
                    {"ngl": "99", "ctx": "131072", "ncmoe": "34", "mems": "1"}],
        "params": (116829156672, 116829156672),
        # Denkt immer (Harmony); fuer den Kurztest knapp halten und genug Tokens lassen.
        "test_kwargs": {"reasoning_effort": "low"}, "test_tokens": 400,
    },
    # Standardmodell und Modell der KI-Karteikarten: MoE mit 4B aktiven Parametern, passt komplett in die
    # 16 GB der Radeon VII (keine Experten auf der CPU) und ist dadurch viel schneller als Qwen.
    # Nur 5 von 30 Schichten haben globale Attention (2 KV-Koepfe), der Rest Sliding Window 1024.
    "gemma26b": {
        "name": "Gemma 4 26B-A4B (UD-Q3_K_XL, Karteikarten)",
        "id": "unsloth/gemma-4-26B-A4B-it-GGUF:UD-Q3_K_XL",
        "path": "/models/gemma4-26b-a4b-q3-k-xl/gemma-4-26B-A4B-it-UD-Q3_K_XL.gguf",
        "files": [("gemma-4-26B-A4B-it-UD-Q3_K_XL.gguf", 12907280096)],
        "manifest": ("unsloth/gemma-4-26B-A4B-it-GGUF", "c099eb48e663fd284577b04978a94ffccb261841", "UD-Q3_K_XL",
                     ["90a918830420e6a36e01c0d219e563f1d0ca7f223dffd90ad4e02ef4f3253fde"]),
        "ngl": "99", "ncmoe": "0", "mems": "0,1", "ctx": "65536",
        "frueher": [{"ngl": "99", "ctx": "65536", "ncmoe": "0", "mems": "1"}],
        "params": (25233142046, 25233142046),
    },
    # ---------------------------------------------------------------- Die drei Grossen
    # Seit 16.12.2026 liegen auf der neuen 2-TB-M.2 (/srv/models) drei sehr grosse Modelle.
    # Zwei davon sind groesser als der gesamte Arbeitsspeicher des Rechners (152 GB) und
    # werden beim Rechnen von der SSD nachgeladen. Das funktioniert nur, weil es
    # Mischmodelle (MoE) sind: je Token rechnet nur ein kleiner Teil der Gewichte mit.
    # Gemeinsam ist ihnen: "mems": "0,1" (ein Knoten reicht nicht), alle Experten auf der CPU,
    # und ein kleiner Startkontext. Die Zahlen sind Schaetzungen aus dem Aufbau der Modelle
    # (GGUF-Kopfdaten), nicht gemessen – nach dem ersten erfolgreichen Laden gehoeren die
    # wirklichen Werte hierher, und der bis dahin benutzte Satz in "frueher".
    "qwen235b": {
        "name": "Qwen3-235B-A22B Instruct 2507 (UD-Q3_K_XL)",
        "id": "unsloth/Qwen3-235B-A22B-Instruct-2507-GGUF:UD-Q3_K_XL",
        "path": "/models/qwen3-235b-a22b-q3-k-xl/Qwen3-235B-A22B-Instruct-2507-UD-Q3_K_XL-00001-of-00003.gguf",
        "files": [
            ("Qwen3-235B-A22B-Instruct-2507-UD-Q3_K_XL-00001-of-00003.gguf", 49696044032),
            ("Qwen3-235B-A22B-Instruct-2507-UD-Q3_K_XL-00002-of-00003.gguf", 49961779264),
            ("Qwen3-235B-A22B-Instruct-2507-UD-Q3_K_XL-00003-of-00003.gguf", 4495103648),
        ],
        "manifest": ("unsloth/Qwen3-235B-A22B-Instruct-2507-GGUF", "437d6915c5c512869e4cf8b16b840bbe3fb172bc", "UD-Q3_K_XL", [
            "fdc97b81e974822bd6a086be65edbaaa5aeb7f9ca5d75beb4ea8520ffa48ea00",
            "c3e2f552b584a6a5132a772d7f6f1eeb89fa4cbd71c824e2cdfcd6d37e5e3984",
            "9d4f0e396eb1e437e37516b1d50f1e4c026e930cf8c64c195e00bb2e8ef9301a",
        ]),
        # 97 GiB auf der Platte – mehr als ein RAM-Knoten hat (Knoten 1: 76,5 GB), aber weniger
        # als beide zusammen (152 GB). Dieses Modell passt also wirklich in den Speicher, wenn
        # es beide Knoten benutzen darf; die drei Grossen stehen deshalb alle auf "0,1".
        # 94 Schichten, 128 Experten, davon 8 je Token aktiv (22 B aktive Parameter).
        # KV-Cache rund 188 KiB/Token (4 KV-Koepfe), bei 16k also etwa 3 GB VRAM.
        # ncmoe 94 = alle Expertenschichten auf der CPU; auf der Grafikkarte bleiben Attention
        # und KV. Startwerte, noch nicht gemessen – nach dem ersten Laden nachziehen.
        "ngl": "99", "ncmoe": "94", "mems": "0,1", "ctx": "16384",
        # 97 GiB passen in die 152 GB RAM, aber nicht zweimal: deshalb DirectIO statt "none".
        "ladeart": "dio",
        "frueher": [
            # Bis zum 18.12.2026 wurde mit "--load-mode none" geladen. Ein so gestarteter
            # Container darf weiterlaufen, damit der Wechselmanager ihn nicht als "veraendert"
            # abweist; erst beim naechsten Start gilt "dio".
            {"ngl": "99", "ctx": "16384", "ncmoe": "94", "mems": "0,1", "ladeart": "none"},
            # VERSUCH VOM 17.12.2026, RUECKGAENGIG GEMACHT - nicht noch einmal probieren:
            # Mit allen 94 Expertenlagen auf dem Prozessor war die Grafikkarte im Leerlauf nur
            # mit 8,10 von 15,98 GiB belegt. Sechs Lagen auf die Karte zu legen (ncmoe 88)
            # kostete gemessene 6,09 GiB - die Schaetzung aus den GGUF-Kopfdaten von 0,98 GiB
            # je Lage stimmte also -, brachte aber KEIN Tempo: die Testantwort fiel von 2,45
            # auf 1,82 Token/s (zu kleine Stichprobe, aber die Richtung stimmte), und der
            # Betreiber empfand es im Gespraech ebenfalls als langsamer. Kein Wunder: Die
            # Karte fasst nur 6 von 94 Lagen, und bei 89 % Belegung bleibt dem Speicherpool
            # fuer lange Eingaben kaum noch Luft. Geblieben ist ncmoe 94.
            {"ngl": "99", "ctx": "16384", "ncmoe": "88", "mems": "0,1", "ladeart": "none"},
        ],
        "params": (235093634560, 235093634560),
        # Einlesen von der SSD dauert; die ueblichen 20 Minuten reichen nicht.
        "ladefrist": 2400, "test_timeout": 900,
    },
    "kimi1t": {
        "name": "Kimi K2 Thinking 1T-A32B (UD-Q2_K_XL)",
        "id": "unsloth/Kimi-K2-Thinking-GGUF:UD-Q2_K_XL",
        "path": "/models/kimi-k2-thinking-q2-k-xl/Kimi-K2-Thinking-UD-Q2_K_XL-00001-of-00008.gguf",
        "files": [
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00001-of-00008.gguf", 48379118944),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00002-of-00008.gguf", 47348946016),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00003-of-00008.gguf", 48198998784),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00004-of-00008.gguf", 49783198976),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00005-of-00008.gguf", 49779299584),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00006-of-00008.gguf", 49779299584),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00007-of-00008.gguf", 49784804608),
            ("Kimi-K2-Thinking-UD-Q2_K_XL-00008-of-00008.gguf", 43293020544),
        ],
        "manifest": ("unsloth/Kimi-K2-Thinking-GGUF", "7e4f5d413a9bb469174b2cc9e47d457d16bc6702", "UD-Q2_K_XL", [
            "0690916351a38d7168e33235ae0befea5f31dc99d8b0670448fdd3501e1bc387",
            "e439052d4c4021803dde6ade3650b3e36c731bc9ac7e71f7fa5a1157bd177520",
            "5111dd5b39e9537afae23294c673ecbe1fe5238ed51f44355f363691e9115038",
            "4082ca8976005d203f368fa72884c5893b7fdd5980ff11e394ae6d722ae94348",
            "cc7e1b78ec457204ecc4b5b3b734cfa2859071439e3e94fe9456135bd6f431cd",
            "5bbac81e2bab03d26e9ae17be8a0f7a156fd3ea12dc6af0d3d33fe5c97f17113",
            "de70a97ea80ad68501af5bdd48bd82952e20e19b47059aac3ee3f3b0f8903926",
            "0967698517f65a7e7c1a0231ceb7e5f1e3f39eaef1028849e80a28b355baad23",
        ]),
        # 360 GiB auf der Platte, also weit mehr als die 152 GB Arbeitsspeicher: llama.cpp
        # bildet die Datei in den Speicher ein (mmap) und holt sich beim Rechnen nur die Teile
        # von der SSD, die es braucht. ACHTUNG, bis 18.12.2026 war das ein Widerspruch: der
        # Startbefehl setzte fest "--load-mode none", also OHNE mmap - damit haette dieses
        # Modell beim Laden scheitern muessen, weil 360 GB nicht in 152 GB RAM passen.
        # Geladen worden ist Kimi noch nie, deshalb ist es nie aufgefallen. Jetzt steht hier
        # "ladeart": "mmap", damit der Startbefehl zum Kommentar passt. Das geht, weil je Token nur 8 von 384 Experten gefragt
        # sind – kostet aber Tempo. Mit unter einem Token je Sekunde ist zu rechnen.
        # Aufbau DeepSeek-V3 (MLA): 61 Schichten, KV-Cache nur rund 69 KiB/Token, 16k also 1,1 GB.
        # Startwerte, noch nicht gemessen.
        "ngl": "99", "ncmoe": "61", "mems": "0,1", "ctx": "16384",
        "ladeart": "mmap",
        "frueher": [],
        "params": (1026408232448, 1026408232448),
        # Einlesen von der SSD dauert; die ueblichen 20 Minuten reichen nicht.
        "ladefrist": 5400, "test_timeout": 1800,
    },
    "qwen38": {
        "name": "Qwen3.8 2.4T-A95B (UD-Q1_0)",
        "id": "unsloth/Qwen3.8-2.4T-A95B-GGUF:UD-Q1_0",
        "path": "/models/qwen38-2400b-a95b-q1-0/Qwen3.8-2.4T-A95B-UD-Q1_0-00001-of-00010.gguf",
        "files": [
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00001-of-00010.gguf", 10943264),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00002-of-00010.gguf", 48759636544),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00003-of-00010.gguf", 49951472352),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00004-of-00010.gguf", 49054612640),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00005-of-00010.gguf", 49046553504),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00006-of-00010.gguf", 49061135392),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00007-of-00010.gguf", 48736861088),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00008-of-00010.gguf", 49046553504),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00009-of-00010.gguf", 47768863488),
            ("Qwen3.8-2.4T-A95B-UD-Q1_0-00010-of-00010.gguf", 5819761472),
        ],
        "manifest": ("unsloth/Qwen3.8-2.4T-A95B-GGUF", "567d3e6ac26c5474b18311e619c04350fb9a5556", "UD-Q1_0", [
            "b7770552b2ac24e7334c917bc92e90e218e87cfe29484db65e62e8ef2a60334d",
            "2765517f833c736338d3ab34354e1c10eb8d79e62325f998285b435e5cf03dcd",
            "43dc39847b3b958080aa93ecccf20fece35c953ce74d62508c8474f256d5beda",
            "24710e6aca650cb3ed13c723dc9a02831e7f84e698e9e553f9aac9eb8e122e20",
            "fb6b3e15cc45195f63587d038771ce3990891f96fc2b9f6a024f004c17b2541a",
            "c1339e0cc566ae9b15da059e54d5b3c3ff4618b108e739f586d04f55f7de7927",
            "40003ae09858a1503a37537859d07b6fbb04331fa6f601eacf1bf475148e7dc5",
            "bcab99291940f3432a03bf93cb98a2556771611e9c126420d2cbbaf63030837d",
            "d1a70e92fadddde2d2e40aa756718ee7f8a28eab83b3a5cae97f6b5abe579552",
            "29778abef7a7808ea28854074b0e7c20ec4c9eb7069d9287a02e2815eea6d7f6",
        ]),
        # ACHTUNG, LAEUFT AUF DIESEM SERVER NICHT (geprueft 17.12.2026, zweimal):
        # Die Datei benutzt den ggml-Datentyp 66. Das Abbild rocm-633 lehnt ihn ab
        # ("invalid ggml type 66. should be in [0, 44)"), das taggleiche rocm-727 (llama.cpp
        # Bau 13436) kennt ihn zwar als Nummer, aber ohne Umsetzung: "type 66 ((null)) ...
        # not a multiple of block size (0)". Ein neueres Abbild hilft also NICHT.
        # Grund: Unsloth nennt diesen Typ "Q1_0" (UD-IQ1_XXXS, 1,1875 Bit) und schreibt dazu,
        # man brauche ihren eigenen Zweig – github.com/unslothai/llama.cpp, Branch
        # "iq1-narrow", PR 61 –, der nicht im offiziellen llama.cpp steckt. Fuer die Radeon
        # VII (gfx906) gibt es nur fremde Abbilder (mxxm/llama-cpp-gfx906); niemand baut
        # daraus den Unsloth-Zweig. Dazu nennt Unsloth mindestens 450 GB Arbeitsspeicher –
        # dieser Server hat 152 GB. Selbst mit passendem llama.cpp waere es also quaelend
        # langsam. Der Eintrag bleibt stehen, damit die Suche nicht noch einmal gemacht wird;
        # in librechat.yaml steht Qwen3.8 NICHT. Die anderen beiden Grossen benutzen nur
        # bekannte Typen (nachgeprueft).
        # 370 GiB auf der Platte und 2,4 Billionen Parameter – das groesste Modell hier.
        # Wie bei Kimi wird von der SSD gestroemt; je Token sind 10 von 512 Experten aktiv
        # (95 B aktive Parameter), also mehr als bei Kimi. Entsprechend langsam.
        # 93 Schichten, KV-Cache rund 186 KiB/Token, 16k also etwa 2,9 GB.
        # Startwerte, noch nicht gemessen.
        "ngl": "99", "ncmoe": "93", "mems": "0,1", "ctx": "16384",
        # Groesser als der Arbeitsspeicher, also wie Kimi nur mit mmap denkbar.
        "ladeart": "mmap",
        "frueher": [],
        "params": (2446182725504, 2446182725504),
        # Einlesen von der SSD dauert; die ueblichen 20 Minuten reichen nicht.
        "ladefrist": 5400, "test_timeout": 1800,
    },
}
# Seit 26.12.2026 Gemma: liegt ganz auf der Grafikkarte, der Arbeitsspeicher von Prozessor 2 bleibt
# damit fuer das Tiefentraining des Boersenspiels frei (Services/Boerse/BoersenTief.cs).
STANDARD = "gemma26b"
# Fruehere Modelle: nur noch als laufender Ausgangszustand eines Wechsels erkannt, nicht mehr waehlbar.
RETIRED = {
    "35b": {
        "name": "Qwen 3.6 35B (Q6_K, ausgemustert)",
        "id": "unsloth/Qwen3.6-35B-A3B-GGUF:Q6_K",
        "path": "/models/models--unsloth--Qwen3.6-35B-A3B-GGUF/snapshots/"
                "a483e9e6cbd595906af30beda3187c2663a1118c/Qwen3.6-35B-A3B-UD-Q6_K.gguf",
        "files": [("Qwen3.6-35B-A3B-UD-Q6_K.gguf", 29308320736)],
        "ngl": "99", "ncmoe": "24", "mems": "0,1", "params": (34660610688, 34660610688),
    },
    "122b": {
        "name": "Qwen 3.5 122B (UD-Q4_K_XL, ausgemustert)",
        "id": "unsloth/Qwen3.5-122B-A10B-GGUF:UD-Q4_K_XL",
        "path": "/models/qwen35-122b-ud-q4-k-xl/"
                "Qwen3.5-122B-A10B-UD-Q4_K_XL-00001-of-00003.gguf",
        "files": [
            ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00001-of-00003.gguf", 10943552),
            ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00002-of-00003.gguf", 49640779424),
            ("Qwen3.5-122B-A10B-UD-Q4_K_XL-00003-of-00003.gguf", 27378273056),
        ],
        "manifest": ("unsloth/Qwen3.5-122B-A10B-GGUF", "51eab4d59d53f573fb9206cb3ce613f1d0aa392b", "UD-Q4_K_XL", [
            "467c9bd92ea518539cf75bf5a5fbfbd35e9a0b40d766ccaa67bf120e12041df3",
            "ecdbd42d43b0df9fa0ef9a584e09e95a43966ef03a122aba0b87a99d44d9ad98",
            "13300e0f059e6fa21aa0fabde2a554f9deea366c0e54f268045769b214b28c97",
        ]),
        "ngl": "99", "ncmoe": "45", "mems": "0,1", "params": (122111526912, 122111526912),
    },
}
ALL = {**MODELS, **RETIRED}


class Refused(RuntimeError):
    pass


def command(*args):
    result = subprocess.run(args, capture_output=True, text=True)
    if result.returncode:
        # Docker/HTTP diagnostics can contain private configuration: never echo them.
        raise Refused("Serverkommando fehlgeschlagen: " + args[0])
    return result.stdout.strip()


def inspect(name="llama"):
    return json.loads(command("docker", "inspect", name))[0]


def credentials():
    data = json.loads(CONFIG.read_text())["LokaleKi"]
    key = Path(data["SchluesselDatei"]).read_text().strip()
    if not key or "\n" in key or "\r" in key:
        raise Refused("Private Produktions-Schluesseldatei ist ungueltig.")
    return key


def api(path, payload=None, port=8081, timeout=15):
    request = urllib.request.Request(
        f"http://127.0.0.1:{port}" + path,
        headers={"Authorization": "Bearer " + credentials()})
    if payload is not None:
        request.data = json.dumps(payload).encode()
        request.add_header("Content-Type", "application/json")
    with urllib.request.urlopen(request, timeout=timeout) as response:
        return json.load(response)


def write_state(phase, **details):
    STATE.mkdir(mode=0o700, parents=True, exist_ok=True)
    target = STATE / "wechsel.json"
    pending = STATE / "wechsel.json.neu"
    with pending.open("w") as file:
        os.chmod(pending, 0o600)
        json.dump({"phase": phase, "zeit": time.time(), **details}, file, indent=2)
        file.write("\n")
        file.flush()
        os.fsync(file.fileno())
    pending.replace(target)


@contextlib.contextmanager
def admission_lock(exclusive):
    STATE.mkdir(mode=0o700, parents=True, exist_ok=True)
    with (STATE / "zugang.lock").open("a") as lock:
        os.chmod(lock.name, 0o600)
        try:
            fcntl.flock(lock, (fcntl.LOCK_EX if exclusive else fcntl.LOCK_SH) | fcntl.LOCK_NB)
        except BlockingIOError:
            raise Refused("Laufende Anfrage oder Modellwechsel; Wechsel verweigert.")
        try:
            yield
        finally:
            fcntl.flock(lock, fcntl.LOCK_UN)


@contextlib.contextmanager
def intake_lock():
    STATE.mkdir(mode=0o700, parents=True, exist_ok=True)
    with (STATE / "intake.lock").open("a+b") as lock:
        os.chmod(lock.name, 0o600)
        try:
            # POSIX byte-range locks interoperate with .NET FileStream.Lock(0, 1).
            fcntl.lockf(lock.fileno(), fcntl.LOCK_EX | fcntl.LOCK_NB, 1, 0, os.SEEK_SET)
        except OSError as error:
            if error.errno in (errno.EACCES, errno.EAGAIN):
                raise Refused("Laufende Gateway-Anfrage; Intake-Lock belegt, Wechsel verweigert.")
            raise
        try:
            if os.fstat(lock.fileno()).st_size == 0:
                lock.write(b"\0")
                lock.flush()
            yield
        finally:
            fcntl.lockf(lock.fileno(), fcntl.LOCK_UN, 1, 0, os.SEEK_SET)


def ctx(name):
    return ALL[name].get("ctx", "16384")


def varianten(name, laufend):
    """Erlaubte (ngl, ctx, ncmoe, mems, ladeart, umordnen): neue Container nur die aktuelle
    Vorgabe, laufende auch fruehere. Was in einem frueheren Eintrag fehlt, wird aus der
    aktuellen Vorgabe ergaenzt."""
    model = ALL[name]
    jetzt = (model["ngl"], ctx(name), model["ncmoe"], model["mems"],
             model.get("ladeart", LADEART_STANDARD), model.get("umordnen", UMORDNEN_STANDARD))
    erlaubt = [jetzt]
    if laufend:
        erlaubt += [(v["ngl"], v["ctx"], v.get("ncmoe", jetzt[2]), v.get("mems", jetzt[3]),
                     v.get("ladeart", jetzt[4]), v.get("umordnen", jetzt[5]))
                    for v in model.get("frueher", [])]
    return erlaubt


def option(args, flag):
    if args.count(flag) != 1 or args.index(flag) + 1 >= len(args):
        raise Refused("Modellargument fehlt oder ist mehrdeutig: " + flag)
    return args[args.index(flag) + 1]


def identify(container, legacy=False):
    args = container["Args"]
    if "-hf" in args:
        if legacy and option(args, "-hf") == RETIRED["35b"]["id"]:
            return "35b"
        raise Refused("Automatisches Herunterladen ist im Wechselmanager nicht erlaubt.")
    for name, model in ALL.items():
        if "-m" in args and option(args, "-m") == model["path"]:
            aliases = option(args, "--alias")
            if aliases == model["id"] or (
                legacy and name == "122b"
                and aliases == RETIRED["122b"]["id"] + "," + RETIRED["35b"]["id"]
            ):
                return name
    raise Refused("GGUF-Pfad oder API-Alias entspricht keinem freigegebenen Modell.")


def validate(container, legacy=False, laufend=False):
    name = identify(container, legacy)
    host = container["HostConfig"]
    required = {"NetworkMode": "host", "IpcMode": "host",
                "CpusetCpus": ALL[name].get("cpus", KERNE_STANDARD),
                "ShmSize": 8589934592, "Privileged": False, "Memory": 0}
    if any(host.get(key) != value for key, value in required.items()):
        raise Refused("Host-, Speicher- oder CPU-Konfiguration wurde veraendert.")
    mems = host.get("CpusetMems")
    if legacy and name == "35b" and mems == "":
        mems = ALL[name]["mems"]
    if mems not in {v[3] for v in varianten(name, laufend or legacy)}:
        raise Refused("RAM-Knotenbindung entspricht nicht der Freigabe fuer dieses Modell.")
    if container["Image"] != IMAGE or container["Path"] != "llama-server":
        raise Refused("Unbekanntes Modellimage oder Entrypoint.")
    if host.get("CapAdd") or host.get("DeviceRequests"):
        raise Refused("Unerwartete Containerrechte oder GPU-Konfiguration.")
    if host.get("SecurityOpt") != ["label=disable"] or host.get("GroupAdd") != ["video"]:
        raise Refused("Unerwartete Container-Sicherheitskonfiguration.")
    devices = {(d["PathOnHost"], d["PathInContainer"], d["CgroupPermissions"])
               for d in host.get("Devices", [])}
    if devices != {("/dev/kfd", "/dev/kfd", "rwm"), ("/dev/dri", "/dev/dri", "rwm")}:
        raise Refused("GPU-Geraetemapping wurde veraendert.")
    mounts = {(m["Source"], m["Destination"], m["RW"])
              for m in container["Mounts"] if m["Type"] == "bind"}
    expected = {("/srv/models", "/models", True), ("/srv/llama", "/secrets", False),
                (str(Path.home() / "rocblas-633/library"), "/opt/rocm/lib/rocblas/library", False)}
    if mounts != expected or len(container["Mounts"]) != 3:
        raise Refused("Modell-, Geheimnis- oder ROCm-Bibliotheksbindung wurde veraendert.")
    args = container["Args"]
    checks = {"--api-key-file": "/secrets/api-key", "-c": "", "-ngl": "",
              "-ncmoe": "", "-t": ALL[name].get("faeden", FAEDEN_STANDARD), "-fa": "off",
              "--load-mode": "", "--port": "8080" if legacy else "8081",
              "--host": "0.0.0.0" if legacy else "127.0.0.1"}
    if not legacy or name == "122b":
        checks.update({"-np": "1", "-b": "512", "-ub": "128"})
    fest = {k: v for k, v in checks.items()
            if k not in ("-c", "-ngl", "-ncmoe", "--load-mode")}
    if any(option(args, k) != v for k, v in fest.items()) or (
            (option(args, "-ngl"), option(args, "-c"), option(args, "-ncmoe"), mems,
             option(args, "--load-mode"), "--no-repack" not in args)
            not in varianten(name, laufend or legacy)):
        raise Refused("Kontext-, Slot-, Offload- oder API-Konfiguration wurde veraendert.")
    if not all(flag in args for flag in ["--jinja", "--no-mmproj"]):
        raise Refused("Erforderliche Modellargumente fehlen.")
    expected_args = set(checks) | {"-m", "--alias", "-hf", "--jinja", "--no-mmproj",
                                   "--no-repack"}
    if any(arg.startswith("-") and arg not in expected_args for arg in args):
        raise Refused("Unerwartete Modellargumente; kein automatisches Ueberschreiben.")
    policy = host["RestartPolicy"]["Name"]
    if policy != "always" and not (legacy and name == "35b" and policy == "no"):
        raise Refused("Restartpolicy entspricht nicht der freigegebenen Konfiguration.")
    env = dict(value.split("=", 1) for value in container["Config"]["Env"])
    if env.get("LLAMA_CACHE") != "/models" or env.get("HSA_OVERRIDE_GFX_VERSION") != "9.0.6":
        raise Refused("ROCm-Umgebungsvariablen wurden veraendert.")
    return name


def validate_files(name):
    model = ALL[name]
    folder = Path("/srv/models") / Path(model["path"]).relative_to("/models").parent
    for filename, size in model["files"]:
        path = folder / filename
        if not path.is_file() or path.stat().st_size != size:
            raise Refused("Verifiziertes GGUF fehlt oder hat eine andere Groesse: " + filename)
        with path.open("rb") as file:
            if file.read(8) != b"GGUF\x03\x00\x00\x00":
                raise Refused("GGUF-v3-Dateikopf fehlt: " + filename)
    if "manifest" in model:
        repository, revision, quantization, hashes = model["manifest"]
        try:
            manifest = json.loads((folder / "manifest.json").read_text())
        except (OSError, ValueError):
            raise Refused("Download-Pruefmanifest fehlt; zuerst modelle-herunterladen.py ausfuehren.")
        if (manifest.get("repository") != repository
            or manifest.get("revision") != revision
            or manifest.get("quantization") != quantization
            or manifest.get("files") != [
                {"name": f, "bytes": b, "sha256": h}
                for (f, b), h in zip(model["files"], hashes)
            ]):
            raise Refused("Download-Pruefmanifest stimmt nicht mit der freigegebenen Revision ueberein.")


def idle(port):
    if api("/health", port=port).get("status") != "ok":
        raise Refused("Modell ist nicht bereit; Wechsel verweigert.")
    slots = api("/slots", port=port)
    if not isinstance(slots, list) or len(slots) != 1:
        raise Refused("Genau ein autorisierter Modellslot wird erwartet.")
    if slots[0].get("is_processing") is not False:
        raise Refused("Laufende oder unbekannte Slot-Anfrage; Wechsel verweigert.")


def verify_models(name, port=8081, laufend=False):
    data = api("/v1/models", port=port).get("data")
    if not isinstance(data, list) or len(data) != 1 or data[0].get("id") != ALL[name]["id"]:
        raise Refused("Tatsaechliche API-Modellkennung passt nicht zum geladenen GGUF.")
    meta = data[0].get("meta", {})
    low, high = ALL[name]["params"]
    kontexte = {int(v[1]) for v in varianten(name, laufend)}
    if not low <= meta.get("n_params", 0) <= high or meta.get("n_ctx") not in kontexte:
        raise Refused("Tatsaechliche Parameterzahl oder Kontext passt nicht zum Modell.")
    return meta


def ready(name, laufend=False, frist=None):
    # Die grossen Modelle lesen beim Start zweistellige Gigabyte von der SSD; fuer sie steht
    # eine eigene "ladefrist" im Modelleintrag.
    frist = frist or ALL[name].get("ladefrist", 1200)
    deadline = time.monotonic() + frist
    while time.monotonic() < deadline:
        container = inspect()
        state = container["State"]
        if state["Status"] != "running" or state.get("OOMKilled") or state.get("Restarting"):
            raise Refused("Modellcontainer ist nicht stabil.")
        try:
            healthy = api("/health").get("status") == "ok"
        except urllib.error.HTTPError as error:
            if error.code not in (502, 503):
                raise Refused("Autorisierter API-Test wurde abgelehnt.")
            healthy = False
        except OSError:
            healthy = False
        if healthy:
            idle(8081)
            return verify_models(name, laufend=laufend)
        time.sleep(3)
    raise Refused(f"Modell nach {frist // 60} Minuten nicht bereit.")


def completion(name):
    model = MODELS[name]
    result = api("/v1/chat/completions", {
        "model": model["id"],
        "messages": [{"role": "user", "content": "Antworte nur mit dem Wort OK."}],
        "max_tokens": model.get("test_tokens", 8), "temperature": 0,
        "chat_template_kwargs": model.get("test_kwargs", {"enable_thinking": False}),
    }, timeout=model.get("test_timeout", 300))
    if result.get("model") != MODELS[name]["id"]:
        raise Refused("Antwort identifiziert ein anderes Modell.")
    content = result.get("choices", [{}])[0].get("message", {}).get("content")
    if not isinstance(content, str) or not content.strip():
        raise Refused("Keine sichtbare kurze Modellantwort.")
    return content.strip()[:100]


def ready_proxy(name, timeout=30):
    deadline = time.monotonic() + timeout
    while time.monotonic() < deadline:
        try:
            healthy = api("/health", port=8080, timeout=3).get("status") == "ok"
        except (OSError, urllib.error.HTTPError):
            healthy = False
        if healthy:
            return verify_models(name, port=8080)
        time.sleep(.2)
    raise Refused("Autorisierter Modellzugang ist noch nicht bereit.")


def create(name):
    model = MODELS[name]
    command("docker", "create", "--name", "llama", "--restart", "always",
            "--network", "host", "--ipc", "host", "--security-opt", "label=disable",
            "--device", "/dev/kfd", "--device", "/dev/dri", "--group-add", "video",
            "--cpuset-cpus", model.get("cpus", KERNE_STANDARD),
            "--cpuset-mems", model["mems"], "--shm-size", "8g",
            "-e", "LLAMA_CACHE=/models", "-e", "HSA_OVERRIDE_GFX_VERSION=9.0.6",
            "-v", "/srv/models:/models", "-v", "/srv/llama:/secrets:ro",
            "-v", str(Path.home() / "rocblas-633/library") + ":/opt/rocm/lib/rocblas/library:ro",
            IMAGE, "llama-server", "-m", model["path"], "--alias", model["id"],
            "-ngl", model["ngl"], "-ncmoe", model["ncmoe"],
            "-t", model.get("faeden", FAEDEN_STANDARD), "-c", ctx(name),
            "-np", "1", "-b", "512", "-ub", "128", "-fa", "off", "--no-mmproj",
            "--load-mode", model.get("ladeart", LADEART_STANDARD),
            *([] if model.get("umordnen", UMORDNEN_STANDARD) else ["--no-repack"]),
            "--jinja", "--api-key-file", "/secrets/api-key",
            "--host", "127.0.0.1", "--port", "8081")


def service_active(name):
    result = subprocess.run(["systemctl", "--user", "is-active", name],
                            capture_output=True, text=True)
    return result.returncode == 0


def switch(name, bootstrap=False, restart=False):
    credentials()
    with admission_lock(True), intake_lock():
        previous = inspect()
        old = validate(previous, legacy=bootstrap, laufend=True)
        port = 8080 if bootstrap else 8081
        if not bootstrap and not service_active(PROXY):
            raise Refused("Autorisierter Modellzugang ist nicht aktiv.")
        validate_files(name)
        validate_files(old)
        idle(port)
        verify_models(old, port, laufend=True)
        if old == name and not bootstrap and not restart:
            return {"aktiv": old, "model_id": ALL[old]["id"], "bereits_aktiv": True}
        backup = "llama-vor-modellwechsel-" + str(time.time_ns())
        write_state("wechsel", vorher=old, ziel=name)
        stopped = False
        new_created = False
        renamed = False
        try:
            # A second authorized slot read catches direct legacy traffic before initial deployment.
            idle(port)
            command("docker", "stop", "--time", "30", "llama")
            stopped = True
            command("docker", "update", "--restart", "no", "llama")
            command("docker", "rename", "llama", backup)
            renamed = True
            create(name)
            new_created = True
            command("docker", "start", "llama")
            validate(inspect())
            meta = ready(name)
            response = completion(name)
            idle(8081)
            if bootstrap:
                command("systemctl", "--user", "start", PROXY)
            ready_proxy(name)
            result = {"aktiv": name, "model_id": MODELS[name]["id"],
                      "gguf": MODELS[name]["path"], "meta": meta, "antwort": response,
                      "vorher_container": backup}
            write_state("bereit", **result)
            with (STATE / "pruefungen.jsonl").open("a") as audit:
                os.chmod(audit.name, 0o600)
                audit.write(json.dumps({"zeit": time.time(), **result}) + "\n")
            return result
        except BaseException:
            if bootstrap and service_active(PROXY):
                command("systemctl", "--user", "stop", PROXY)
            if new_created:
                with contextlib.suppress(Exception):
                    command("docker", "stop", "--time", "30", "llama")
                if inspect()["State"]["Status"] == "running":
                    write_state("fehlgeschlagen", grund="Neuer Container nicht sicher angehalten.")
                    raise Refused("Rueckfall verweigert: neuer Container laeuft noch.")
                failed = "llama-fehlgeschlagen-" + str(time.time_ns())
                command("docker", "update", "--restart", "no", "llama")
                command("docker", "rename", "llama", failed)
            if stopped:
                if renamed:
                    command("docker", "rename", backup, "llama")
                command("docker", "update", "--restart", "always", "llama")
                command("docker", "start", "llama")
                if rueckfall_bestaetigen(old, name):
                    raise Refused(f"Wechsel auf {ALL[name]['name']} fehlgeschlagen. "
                                  f"{ALL[old]['name']} laeuft weiter und ist benutzbar; "
                                  "der Grund steht im Protokoll des Containers "
                                  "llama-fehlgeschlagen-*.")
            write_state("fehlgeschlagen", vorher=old, ziel=name,
                        grund="Wechsel fehlgeschlagen; vorheriger Container wieder gestartet.")
            raise Refused("Wechsel fehlgeschlagen. Vorheriger Container wieder gestartet.")


def rueckfall_bestaetigen(old, ziel):
    """Nach einem Rueckfall: laeuft das alte Modell wirklich wieder? Dann "bereit" vermerken.

    Warum das sein muss: Die Website liest wechsel.json und weist bei jeder anderen Phase als
    "bereit"/"erfolgreich" JEDE Anfrage ab - auch die an das alte Modell. Ein gescheiterter
    Wechsel sperrte deshalb die gesamte KI der Seite, bis jemand von Hand eingriff, obwohl der
    Rueckfall sauber funktioniert hatte und das alte Modell antwortete. Beobachtet am
    17.12.2026: ein Versuch mit Qwen3.8 scheiterte am Dateiformat, danach ging eine Stunde
    lang gar nichts mehr.

    "bereit" wird nur vermerkt, wenn das alte Modell dieselben Pruefungen besteht wie nach
    einem gelungenen Wechsel (Container stimmt, Modell geladen, kurze Antwort). Sonst bleibt
    es bei "fehlgeschlagen", und dann soll auch wirklich jemand nachsehen.
    """
    try:
        validate(inspect(), laufend=True)
        # Kurze Frist mit Absicht: Das alte Modell lief eben noch, es muss in wenigen Minuten
        # wieder da sein. Warteten wir hier die volle Ladefrist ab, bliebe die Website im
        # schlechten Fall bis zu 20 Minuten gesperrt, statt den Fehlschlag gleich zu melden.
        meta = ready(old, laufend=True, frist=300)
        antwort = completion(old)
        idle(8081)
    except BaseException:
        return False
    write_state("bereit", aktiv=old, model_id=ALL[old]["id"], gguf=ALL[old]["path"],
                meta=meta, antwort=antwort,
                hinweis=f"Wechsel auf {ziel} fehlgeschlagen; {old} laeuft unveraendert weiter.")
    return True


def menu():
    print("Echter GGUF-Modellwechsel (kein blosser Aliaswechsel) - es ist immer genau ein Modell geladen")
    keys = list(MODELS)
    for i, key in enumerate(keys, 1):
        print(f"{i}: {MODELS[key]['name']}" + (" [Standard]" if key == STANDARD else ""))
    print(f"{len(keys) + 1}: Status\nEnter: Abbruch")
    choice = input("Auswahl: ").strip()
    if choice == str(len(keys) + 1):
        return status()
    if not choice.isdigit() or not 1 <= int(choice) <= len(keys):
        return
    name = keys[int(choice) - 1]
    print("Wechselt tatsaechlich die Gewichte. Laufende Chats verhindern den Wechsel.")
    if input("Zum Bestaetigen WECHSEL eingeben: ").strip() == "WECHSEL":
        print(json.dumps(switch(name), indent=2, ensure_ascii=False))


def status():
    name = validate(inspect(), laufend=True)
    meta = verify_models(name, laufend=True)
    slots = api("/slots")
    return {"aktiv": name, "model_id": ALL[name]["id"], "gguf": ALL[name]["path"], "standard": STANDARD,
            "meta": meta, "slot_belegt": any(s.get("is_processing") is not False for s in slots),
            "zugang": json.loads((STATE / "wechsel.json").read_text()).get("phase")}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("aktion", choices=["status", "wechsel", "neustart", "standard", "dialog"])
    parser.add_argument("modell", nargs="?", choices=MODELS)
    parser.add_argument("--initialisieren", action="store_true",
                        help="Nur einmal bei Installation des geschuetzten API-Zugangs.")
    args = parser.parse_args()
    try:
        if args.aktion == "dialog":
            result = menu()
        elif args.aktion == "status":
            result = status()
        else:
            if args.aktion == "wechsel" and not args.modell:
                parser.error("wechsel benoetigt eines von: " + ", ".join(MODELS))
            if args.aktion == "standard":
                name = STANDARD
            else:
                name = args.modell or validate(inspect(), laufend=True)
            if name not in MODELS:
                raise Refused("Ausgemustertes Modell; bitte eines von " + ", ".join(MODELS) + " waehlen.")
            result = switch(name, bootstrap=args.initialisieren, restart=args.aktion == "neustart")
        if result is not None:
            print(json.dumps(result, indent=2, ensure_ascii=False))
    except Exception as error:
        if isinstance(error, Refused):
            print(str(error), file=sys.stderr)
        else:
            print("Serverpruefung fehlgeschlagen (" + type(error).__name__ + "); keine privaten Details ausgegeben.",
                  file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
