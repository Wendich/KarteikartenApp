#!/usr/bin/env python3
"""Berechnet die CSP-Hashes der Inline-Skripte des Taschenrechners neu.

Die Seite wwwroot/werkzeuge/rechner/index.html bringt eine eigene strikte
Content-Security-Policy als <meta>-Element mit. Jedes Inline-Skript darin muss
mit einem sha256-Hash freigegeben werden, sonst blockiert der Browser es.

Aufruf:
    python3 Tests/rechner_csp_hashes.py           # prueft nur (Exitcode 1 bei Abweichung)
    python3 Tests/rechner_csp_hashes.py --setzen  # schreibt die Hashes in die Datei
"""

import base64
import hashlib
import pathlib
import re
import sys

SEITE = pathlib.Path(__file__).resolve().parent.parent / "Karteikarten WebApp" / "wwwroot" / "werkzeuge" / "rechner" / "index.html"

INLINE_SKRIPT = re.compile(r"<script(?![^>]*\bsrc=)[^>]*>(.*?)</script>", re.DOTALL)
SCRIPT_SRC = re.compile(r"(script-src )([^;]*)(;)")


def hashes(html: str) -> list[str]:
    werte = []
    for rumpf in INLINE_SKRIPT.findall(html):
        # Der HTML-Parser normalisiert Zeilenenden auf LF, bevor der Hash gebildet wird.
        roh = rumpf.replace("\r\n", "\n").replace("\r", "\n").encode("utf-8")
        werte.append("sha256-" + base64.b64encode(hashlib.sha256(roh).digest()).decode("ascii"))
    return werte


def main() -> int:
    html = SEITE.read_text(encoding="utf-8")
    erwartet = hashes(html)
    if not erwartet:
        print("Keine Inline-Skripte gefunden – stimmt der Pfad?", file=sys.stderr)
        return 1

    treffer = SCRIPT_SRC.search(html)
    if treffer is None:
        print("Keine script-src-Direktive in der CSP gefunden.", file=sys.stderr)
        return 1

    quellen = [t for t in treffer.group(2).split() if not t.startswith("'sha256-")]
    neu = " ".join(quellen + [f"'{h}'" for h in erwartet])
    if treffer.group(2).strip() == neu:
        print(f"CSP-Hashes sind aktuell ({len(erwartet)} Inline-Skripte).")
        return 0

    if "--setzen" not in sys.argv:
        print("CSP-Hashes sind veraltet. Erwartet:", file=sys.stderr)
        print("  script-src " + neu, file=sys.stderr)
        print("Mit --setzen schreiben.", file=sys.stderr)
        return 1

    SEITE.write_text(html[: treffer.start(2)] + neu + html[treffer.end(2):], encoding="utf-8")
    print("CSP-Hashes aktualisiert:\n  script-src " + neu)
    return 0


if __name__ == "__main__":
    sys.exit(main())
