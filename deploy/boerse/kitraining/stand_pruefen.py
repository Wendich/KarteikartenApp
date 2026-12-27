"""Einen Stand vom gemieteten Rechner prüfen, bevor er hier benutzt wird (Aufruf: vast.sh her). Läuft ohne Netz im Container.

Geladen werden nur Zahlen und einfache Listen (weights_only), nie Programmcode. Geschrieben wird eine frische Fassung, in der die Schätzungen
als veraltet gelten: Der nächste Start hier rechnet sie neu, statt Dateien des fremden Rechners zu übernehmen."""
import math, sys
import torch

g = torch.load(sys.argv[1], map_location="cpu", weights_only=True)
fehlt = {"st", "netz", "opt", "ruhig", "eingaben"} - set(g)
if fehlt:
    sys.exit(f"Der Stand ist unvollständig: {', '.join(sorted(fehlt))}")


def zahlen(x):
    if torch.is_tensor(x):
        yield x
    elif isinstance(x, dict):
        for v in x.values():
            yield from zahlen(v)
    elif isinstance(x, (list, tuple)):
        for v in x:
            yield from zahlen(v)


if not all(torch.isfinite(t).all() for t in zahlen(g) if t.is_floating_point()):
    sys.exit("Der Stand enthält kaputte Zahlen")
m = g["st"].get("meister")
if m:
    m["kurse"], m["tage"] = None, False
torch.save(g, sys.argv[2])
note = (m or {}).get("pruef", {}).get("note") if isinstance((m or {}).get("pruef"), dict) else None
print(f"In Ordnung: {g['st'].get('schritte', 0)} Schritte, " + (f"Meister Fassung {m['nr']} aus {len(m['mitglieder'])} Netzen" if m else "noch kein Meister")
      + (f", {note:.2f} % besser als die Formel" if note is not None and math.isfinite(note) else ""))
