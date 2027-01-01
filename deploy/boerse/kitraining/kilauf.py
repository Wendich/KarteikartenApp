#!/usr/bin/env python3
"""Tauscht auf der Grafikkarte das Sprachmodell gegen das Live KI Training und wieder zurück. Nie beides zugleich.

  kilauf.py            Sprachmodell anhalten, trainieren bis „halt“ im Ordner liegt, Sprachmodell wieder starten
  kilauf.py aufraeumen nach einem Absturz: Reste entfernen und das Sprachmodell zurückholen, falls es dafür angehalten wurde

Gestartet von Services/Boerse/KiTraining.cs über „systemd-run --user“ als eigener Dienst (blueprinthub-kitraining).
So überlebt das Training einen Neustart der Website. Die beiden Sperren des Modellwechsels bleiben die ganze Zeit gehalten:
Dadurch wechselt niemand das Modell, und Chats bekommen sofort eine klare Absage statt zu hängen.
"""
import fcntl, json, os, signal, subprocess, sys, time
from pathlib import Path

HIER = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(HIER.parents[1] / "server"))
from modellwechsel import Refused, admission_lock, intake_lock  # noqa: E402

ORDNER = Path(os.environ.get("BLUEPRINTHUB_KITRAINING", Path.home() / ".local/share/blueprinthub/kitraining"))
ABBILD = os.environ.get("BLUEPRINTHUB_KITRAINING_IMAGE", "mixa3607/pytorch-gfx906:v2.14.1-rocm-7.14")
KRYPTO = os.environ.get("KI_ART") == "krypto"   # die zweite KI hat ihren eigenen Ordner; Marke und „halt“ bleiben hier
KORDNER = Path(os.environ.get("BLUEPRINTHUB_KIKRYPTO", Path.home() / ".local/share/blueprinthub/kikrypto"))
STAND = KORDNER / "stand" if KRYPTO else ORDNER
LLAMA, NAME = os.environ.get("BLUEPRINTHUB_LLAMA_CONTAINER", "llama"), "blueprinthub-kitraining"
PROGRAMM = os.environ.get("KI_PROGRAMM", "trainieren.py")   # handeln_lernen.py = der Versuch mit dem Netz, das selbst handelt
MARKE, HALT, FEHLER = ORDNER / "grafikkarte.json", ORDNER / "halt", ORDNER / "fehler.json"

PROTOKOLL = "protokoll.txt" if PROGRAMM == "trainieren.py" else PROGRAMM.removesuffix(".py") + ".txt"


def docker(*a, **k):
    return subprocess.run(["docker", *a], capture_output=True, text=True, **k)


def schreiben(datei, **d):
    neu = datei.with_suffix(".neu")
    neu.write_text(json.dumps(d, ensure_ascii=False))
    neu.replace(datei)


def marke(zustand, lief):
    schreiben(MARKE, zustand=zustand, pid=os.getpid(), lief=lief, ts=time.time())


def laeuft(name):
    return docker("inspect", "-f", "{{.State.Running}}", name).stdout.strip() == "true"


def zurueck(lief):
    """Erst das Training sicher weg, dann das Sprachmodell wieder her."""
    docker("rm", "-f", NAME)
    if lief:
        marke("rueckgabe", lief)
        for _ in range(3):
            if docker("start", LLAMA).returncode == 0:
                break
            time.sleep(3)
        else:
            print(f"WARNUNG: {LLAMA} ließ sich nicht starten", flush=True)
    MARKE.unlink(missing_ok=True)


def aufraeumen():
    if not MARKE.exists():
        return
    alt = json.loads(MARKE.read_text() or "{}")
    try:
        if b"kilauf.py" in Path(f"/proc/{alt.get('pid')}/cmdline").read_bytes() and alt["pid"] != os.getpid():
            sys.exit("Das Training läuft noch")
    except OSError:
        pass
    zurueck(bool(alt.get("lief")))


def main():
    ORDNER.mkdir(parents=True, exist_ok=True)
    aufraeumen()
    HALT.unlink(missing_ok=True)
    FEHLER.unlink(missing_ok=True)
    signal.signal(signal.SIGTERM, lambda *_: HALT.touch())
    signal.signal(signal.SIGINT, lambda *_: HALT.touch())
    marke("wartet", False)
    lief, frist = False, time.time() + 600
    try:
        while True:   # Eine laufende Antwort des Sprachmodells darf zu Ende kommen.
            try:
                with admission_lock(True), intake_lock():
                    lief = laeuft(LLAMA)
                    marke("uebergabe", lief)
                    if lief and docker("stop", LLAMA).returncode != 0:
                        raise RuntimeError("Das Sprachmodell ließ sich nicht anhalten")
                    time.sleep(2)
                    marke("training", lief)
                    trainieren()
                    zurueck(lief)
                return
            except Refused as e:
                if HALT.exists():
                    return
                if time.time() > frist:
                    raise RuntimeError(f"Das Sprachmodell ist dauernd beschäftigt ({e})")
                time.sleep(3)
    except Exception as e:
        schreiben(FEHLER, text=str(e)[:600], ts=time.time())
        raise
    finally:
        if MARKE.exists():
            zurueck(lief)
        HALT.unlink(missing_ok=True)


def stand_sperre():
    """Die nächtliche Schätzung schreibt in denselben Stand. Rechnet sie gerade, bricht sie ab; das Training schätzt am Anfang selbst neu."""
    sperre, frist = open((KORDNER if KRYPTO else ORDNER) / "sperre", "w"), time.time() + 60
    while True:
        docker("rm", "-f", "blueprinthub-kikrypto" if KRYPTO else "blueprinthub-kiaktien")
        try:
            fcntl.flock(sperre, fcntl.LOCK_EX | fcntl.LOCK_NB)
            return sperre
        except BlockingIOError:
            if time.time() > frist:
                raise RuntimeError("Die KI schätzt gerade neu, bitte später noch einmal")
            time.sleep(1)


def trainieren():
    sperre = stand_sperre()
    (STAND / "halt").unlink(missing_ok=True) if KRYPTO else None
    try:
        rechnen()
    finally:
        docker("rm", "-f", NAME)
        if KRYPTO:
            (STAND / "halt").unlink(missing_ok=True)
        sperre.close()


def rechnen():
    gruppen = [x for g in ("render", "video") if (n := subprocess.run(["getent", "group", g], capture_output=True, text=True).stdout.split(":"))[2:] for x in ("--group-add", n[2])]
    (STAND / "zwischen").mkdir(exist_ok=True)
    protokoll = open(ORDNER / PROTOKOLL, "w")
    p = subprocess.Popen(["docker", "run", "--rm", "--name", NAME, "--user", f"{os.getuid()}:{os.getgid()}", "-e", "HOME=/stand/zwischen", "-e", "PYTHONDONTWRITEBYTECODE=1",
                          "--network", "none", "--device", "/dev/kfd", "--device", "/dev/dri", *gruppen, "--security-opt", "seccomp=unconfined", "--ipc=host", "--cpus", "4",
                          "-v", f"{HIER}:/k:ro", "-v", f"{STAND}:/stand", *(("-v", f"{KORDNER}/kurse:/stand/kurse:ro", "-e", "KI_ART=krypto") if KRYPTO else ()), *(x for n in ("KI_SEKUNDEN", "KI_GEDULD", "KI_LAEUFE", "KI_ARTEN", "KI_STARTWERTE", "KI_SCHRITTE", "KI_SCHLUSS") if n in os.environ for x in ("-e", n)),
                          "--entrypoint", "python3", ABBILD, f"/k/{PROGRAMM}"], stdout=protokoll, stderr=subprocess.STDOUT)
    seit = None
    while p.poll() is None:
        time.sleep(1)
        if HALT.exists():
            seit = seit or time.time()
            (STAND / "halt").touch()
            if time.time() - seit > 60:   # Es sichert sonst in wenigen Sekunden; die letzte Sicherung ist höchstens eine Minute alt
                docker("stop", "-t", "10", NAME)
    if p.returncode != 0 and not HALT.exists():
        zeilen = [z for z in (ORDNER / PROTOKOLL).read_text(errors="replace").splitlines() if z.strip()]
        raise RuntimeError("Das Training ist abgebrochen: " + (zeilen[-1] if zeilen else f"Code {p.returncode}"))


if __name__ == "__main__":
    aufraeumen() if sys.argv[1:] == ["aufraeumen"] else main()
