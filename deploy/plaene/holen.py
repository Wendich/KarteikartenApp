#!/usr/bin/env python3
"""Holt die Planbibliothek fuer den Reiter „Plaene“ aus Wikimedia Commons.

Quelle ist der Historic American Buildings Survey (HABS) der Library of Congress: seit 1933
vermessene und gezeichnete Baudenkmaeler der USA. Die Blaetter sind Werke der
US-Bundesregierung und damit gemeinfrei; auf Commons liegen zu denselben Haeusern auch die
Aufnahmen der Fotografen desselben Programms. Genau das macht die Sammlung fuer uns
brauchbar: Plan UND Haus, derselbe Bau, dieselbe Kennung.

Warum nicht direkt bei der Library of Congress: loc.gov liegt hinter einem Cloudflare-Schutz,
der automatische Abfragen mit 403 abweist (geprueft am 17.12.2026). Commons hat dieselben
Dateien, eine offene Schnittstelle und rechnet TIFF-Scans in JPEG um - wir muessten sonst
100-MB-TIFFs laden und selbst umwandeln.

Aufbau einer HABS-Dateinamens auf Commons (sehr regelmaessig):

    <Name>, <Adresse>, <Ort>, <Landkreis>, <ST> HABS <Kennung> (sheet 3 of 17).tif   <- Plan
    <Name>, <Adresse>, <Ort>, <Landkreis>, <ST> HABS <Kennung>7.tif                  <- Foto

Die Kennung (z. B. „VT,1-VERG,1-“) ist die Nummer des Bauwerks im Programm und endet auf einen
Bindestrich. Alles zu einem Haus hat damit denselben Namensanfang - ein einziger Aufruf von
list=allimages&aiprefix=… liefert Plaene und Fotos zusammen.

Aufruf:  holen.py [--ziel ORDNER] [--anzahl N] [--blaetter N] [--fotos N] [--staaten A,B,C]
Erneuter Aufruf laedt nur, was fehlt.
"""
import argparse
import json
import os
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request

API = "https://commons.wikimedia.org/w/api.php"
# Wikimedia moechte eine sprechende Kennung sehen. Bewusst ohne persoenliche Angaben; wer
# will, traegt hier eine eigene Kontaktadresse ein.
KENNUNG = "Planbibliothek-Import/1.0 (Wikimedia-Commons-API-Client)"
# Pause zwischen zwei Aufrufen. Commons wirft bei zu dichter Folge 429 („Too Many Requests“),
# und das Umrechnen der TIFF-Scans in JPEG kostet dort richtig Rechenzeit - eine Sekunde
# Abstand ist angemessen, nicht uebervorsichtig.
PAUSE = 1.0
# Wie lange nach einem 429 gewartet wird, wenn die Antwort nichts anderes sagt (Sekunden).
NACHGEBEN = [30, 60, 120, 240, 480]

# Bundesstaaten, aus denen gesammelt wird - breit gestreut, damit die Bibliothek nicht aus
# einer einzigen Gegend besteht. Jeder Name muss als Kategorie
# „Historic American Buildings Survey of <Name> - Drawings“ existieren.
STAATEN_STANDARD = [
    "Massachusetts", "Virginia", "California", "Pennsylvania", "Louisiana", "Texas",
    "New Mexico", "Ohio", "Vermont", "South Carolina", "Hawaii", "Washington, D.C.",
    "Michigan", "Colorado", "Puerto Rico", "Maryland", "Oregon", "Georgia",
]
# Kategorien, deren Namen vom Schema abweichen: Anzeigename -> Kategoriename.
KATEGORIE_AUSNAHMEN = {
    "Louisiana": "Historic American Buildings Survey of Louisiana - Drawings",
}

BILD_ENDUNGEN = ("tif", "tiff", "png", "jpg", "jpeg")
BLATT_MUSTER = re.compile(
    r"^(?P<vorn>.+?) \(sheet (?P<nr>\d+) of (?P<von>\d+)\)\.(?P<endung>" + "|".join(BILD_ENDUNGEN) + r")$",
    re.IGNORECASE)
FOTO_MUSTER = re.compile(r"^(?P<vorn>.+?-)(?P<nr>\d+)\.(?P<endung>" + "|".join(BILD_ENDUNGEN) + r")$",
                         re.IGNORECASE)
# „… County“, „… Parish“, „… Borough“ - die Verwaltungsebene zwischen Ort und Bundesstaat.
KREIS_MUSTER = re.compile(r"\b(County|Parish|Borough|Municipality|Census Area|City and Borough)\b",
                          re.IGNORECASE)


def api(**felder):
    """Eine Abfrage an die Commons-Schnittstelle, mit Wiederholung bei Netzfehlern."""
    felder.setdefault("format", "json")
    felder.setdefault("formatversion", "1")
    adresse = API + "?" + urllib.parse.urlencode(felder)
    letzter = None
    for versuch in range(6):
        try:
            anfrage = urllib.request.Request(adresse, headers={"User-Agent": KENNUNG})
            with urllib.request.urlopen(anfrage, timeout=90) as antwort:
                zeit_abwarten()
                return json.loads(antwort.read().decode("utf-8"))
        except urllib.error.HTTPError as fehler:
            letzter = fehler
            if fehler.code in (429, 503):
                time.sleep(wartezeit(fehler, versuch))
                continue
            time.sleep(3 * (versuch + 1))
        except (urllib.error.URLError, TimeoutError, json.JSONDecodeError, OSError) as fehler:
            letzter = fehler
            time.sleep(3 * (versuch + 1))
    raise RuntimeError(f"Commons antwortet nicht: {letzter}")


def wartezeit(fehler, versuch):
    """Wie lange nach einem 429 gewartet wird - bevorzugt, was der Server selbst sagt."""
    kopf = ""
    try:
        kopf = fehler.headers.get("Retry-After", "") or ""
    except Exception:
        kopf = ""
    if kopf.strip().isdigit():
        return min(900, max(5, int(kopf.strip())))
    return NACHGEBEN[min(versuch, len(NACHGEBEN) - 1)]


def zeit_abwarten():
    time.sleep(PAUSE)


def kategorie_dateien(kategorie, hoechstens=1200):
    """Alle Dateinamen einer Kategorie (ohne „File:“)."""
    namen = []
    weiter = None
    while len(namen) < hoechstens:
        felder = dict(action="query", list="categorymembers", cmtitle="Category:" + kategorie,
                      cmtype="file", cmlimit="500")
        if weiter:
            felder["cmcontinue"] = weiter
        antwort = api(**felder)
        mitglieder = antwort.get("query", {}).get("categorymembers", [])
        if not mitglieder:
            break
        namen.extend(m["title"][len("File:"):] for m in mitglieder)
        weiter = antwort.get("continue", {}).get("cmcontinue")
        if not weiter:
            break
    return namen[:hoechstens]


def angaben_aus_namen(vorn):
    """Zerlegt „Name, Adresse, Ort, Kreis, ST HABS Kennung-“ in seine Teile."""
    if " HABS " not in vorn:
        return None
    beschreibung, kennung = vorn.rsplit(" HABS ", 1)
    teile = [t.strip() for t in beschreibung.split(",") if t.strip()]
    if len(teile) < 2:
        return None
    name = teile[0]
    rest = teile[1:]
    bundesstaat_kuerzel = rest[-1] if len(rest[-1]) <= 3 else ""
    if bundesstaat_kuerzel:
        rest = rest[:-1]
    kreis = ""
    if rest and KREIS_MUSTER.search(rest[-1]):
        kreis = rest[-1]
        rest = rest[:-1]
    ort = rest[-1] if rest else ""
    adresse = ", ".join(rest[:-1]) if len(rest) > 1 else ""
    return {"name": name, "adresse": adresse, "ort": ort, "landkreis": kreis,
            "kuerzel": bundesstaat_kuerzel, "kennung": kennung.strip()}


def unterkategorien(kategorie, hoechstens=40):
    """Die Unterkategorien einer Kategorie - manche Bundesstaaten sortieren so."""
    antwort = api(action="query", list="categorymembers", cmtitle="Category:" + kategorie,
                  cmtype="subcat", cmlimit=str(hoechstens))
    return [m["title"][len("Category:"):]
            for m in antwort.get("query", {}).get("categorymembers", [])]


def bauwerke_aus_kategorie(kategorie):
    """Gruppiert die Blaetter einer Kategorie nach Bauwerk (Namensanfang bis zur Kennung)."""
    gefunden = {}
    dateien = kategorie_dateien(kategorie)
    if not dateien:
        # Einige Bundesstaaten legen die Blaetter in Unterkategorien statt direkt hinein.
        for unter in unterkategorien(kategorie)[:25]:
            dateien.extend(kategorie_dateien(unter, hoechstens=300))
    for datei in dateien:
        treffer = BLATT_MUSTER.match(datei)
        if not treffer:
            continue
        vorn = treffer.group("vorn")
        angaben = angaben_aus_namen(vorn)
        if not angaben or not angaben["name"]:
            continue
        eintrag = gefunden.setdefault(vorn, {"praefix": vorn, "blaetter": set(), **angaben})
        eintrag["blaetter"].add(int(treffer.group("nr")))
    return gefunden


def dateien_zum_bauwerk(praefix):
    """Alle Commons-Dateien, deren Name mit diesem Praefix beginnt."""
    namen = []
    weiter = None
    while True:
        felder = dict(action="query", list="allimages", aiprefix=praefix, ailimit="200", aiprop="")
        if weiter:
            felder["aicontinue"] = weiter
        antwort = api(**felder)
        bilder = antwort.get("query", {}).get("allimages", [])
        namen.extend(b["name"].replace("_", " ") for b in bilder)
        weiter = antwort.get("continue", {}).get("aicontinue")
        if not weiter or len(namen) > 600:
            break
    return namen


def bestes_je_blatt(namen, praefix):
    """Je Blattnummer eine Datei; der Originalscan (.tif) schlaegt die PNG-Ausgabe."""
    je_nummer = {}
    for name in namen:
        if not name.startswith(praefix):
            continue
        treffer = BLATT_MUSTER.match(name)
        if not treffer:
            continue
        nr = int(treffer.group("nr"))
        endung = treffer.group("endung").lower()
        rang = 0 if endung in ("tif", "tiff") else 1
        if nr not in je_nummer or rang < je_nummer[nr][0]:
            je_nummer[nr] = (rang, name, int(treffer.group("von")))
    return [(nr, wert[1], wert[2]) for nr, wert in sorted(je_nummer.items())]


def fotos_finden(namen, praefix):
    """Die Aufnahmen desselben Bauwerks: Praefix + laufende Nummer, ohne „(sheet …)“."""
    gefunden = []
    for name in namen:
        if BLATT_MUSTER.match(name):
            continue
        treffer = FOTO_MUSTER.match(name)
        if not treffer:
            continue
        if treffer.group("vorn").strip() != praefix.strip():
            continue
        gefunden.append((int(treffer.group("nr")), name))
    return [name for _, name in sorted(gefunden)]


def bildangaben(titel, breite):
    """imageinfo fuer bis zu 50 Dateien auf einmal, mit gerechneter Vorschau in JPEG."""
    ergebnis = {}
    for anfang in range(0, len(titel), 50):
        teil = titel[anfang:anfang + 50]
        antwort = api(action="query", prop="imageinfo", iiprop="url|size|mime|extmetadata",
                      iiurlwidth=str(breite),
                      iiextmetadatafilter="LicenseShortName|UsageTerms|Credit|ImageDescription|DateTimeOriginal",
                      titles="|".join("File:" + t for t in teil))
        for seite in antwort.get("query", {}).get("pages", {}).values():
            angaben = (seite.get("imageinfo") or [None])[0]
            if not angaben or not angaben.get("thumburl"):
                continue
            ergebnis[seite["title"][len("File:"):]] = angaben
    return ergebnis


def laden(adresse, ziel):
    """Laedt eine Datei, wenn sie noch nicht da ist. Gibt die Groesse zurueck (0 = Fehlschlag)."""
    if os.path.exists(ziel) and os.path.getsize(ziel) > 1024:
        return os.path.getsize(ziel)
    os.makedirs(os.path.dirname(ziel), exist_ok=True)
    vorlaeufig = ziel + ".teil"
    for versuch in range(4):
        try:
            anfrage = urllib.request.Request(adresse, headers={"User-Agent": KENNUNG})
            with urllib.request.urlopen(anfrage, timeout=300) as antwort, open(vorlaeufig, "wb") as datei:
                while True:
                    brocken = antwort.read(262144)
                    if not brocken:
                        break
                    datei.write(brocken)
            if os.path.getsize(vorlaeufig) < 1024:
                raise OSError("Antwort zu klein")
            os.replace(vorlaeufig, ziel)
            zeit_abwarten()
            return os.path.getsize(ziel)
        except urllib.error.HTTPError as fehler:
            if fehler.code in (429, 503):
                time.sleep(wartezeit(fehler, versuch))
            else:
                time.sleep(3 * (versuch + 1))
        except (urllib.error.URLError, TimeoutError, OSError):
            time.sleep(3 * (versuch + 1))
    if os.path.exists(vorlaeufig):
        os.remove(vorlaeufig)
    return 0


def text_aus_html(wert):
    """Die Beschreibungen kommen als HTML-Schnipsel; wir zeigen nur Text an."""
    if not wert:
        return ""
    ohne = re.sub(r"<[^>]+>", " ", wert)
    ohne = ohne.replace("&amp;", "&").replace("&quot;", '"').replace("&#39;", "'")
    return re.sub(r"\s+", " ", ohne).strip()


def schluessel_aus_kennung(kennung, name):
    roh = (kennung + "-" + name).lower()
    roh = re.sub(r"[^a-z0-9]+", "-", roh).strip("-")
    return roh[:80]


def verzeichnis_schreiben(ziel, sammlungen, gebaeude):
    """Schreibt plaene.json - ueber eine Hilfsdatei, damit die Website nie eine halbe liest.

    Wird nach JEDEM Bauwerk aufgerufen und nicht erst am Ende: Der Lauf dauert ueber eine
    Stunde, und bricht er ab (Netz, 429, Strom), waere sonst alles Geladene nutzlos. So ist
    die Bibliothek von Anfang an benutzbar und waechst einfach mit.
    """
    verzeichnis = {
        "erzeugt": time.strftime("%Y-%m-%dT%H:%M:%SZ", time.gmtime()),
        "sammlungen": sammlungen,
        "gebaeude": sorted(gebaeude, key=lambda g: (g["bundesstaat"], g["ort"], g["name"])),
    }
    pfad = os.path.join(ziel, "plaene.json")
    vorlaeufig = pfad + ".neu"
    with open(vorlaeufig, "w", encoding="utf-8") as datei:
        json.dump(verzeichnis, datei, ensure_ascii=False, indent=1)
    os.replace(vorlaeufig, pfad)
    return pfad


def main():
    global PAUSE
    zerleger = argparse.ArgumentParser(description="Planbibliothek aus Wikimedia Commons holen")
    zerleger.add_argument("--ziel", default=os.path.expanduser("~/.local/share/blueprinthub/plaene"))
    zerleger.add_argument("--anzahl", type=int, default=36, help="Hoechstzahl der Bauwerke")
    zerleger.add_argument("--blaetter", type=int, default=8, help="Hoechstzahl Planblaetter je Bauwerk")
    zerleger.add_argument("--fotos", type=int, default=3, help="Hoechstzahl Fotos je Bauwerk")
    zerleger.add_argument("--staaten", default="", help="Komma-Liste statt der Vorgabe")
    zerleger.add_argument("--breite", type=int, default=2048, help="angefragte Breite der Planansicht")
    zerleger.add_argument("--pause", type=float, default=PAUSE,
                          help="Sekunden Abstand zwischen zwei Aufrufen bei Commons")
    werte = zerleger.parse_args()
    PAUSE = max(0.2, werte.pause)

    staaten = [s.strip() for s in werte.staaten.split(",") if s.strip()] or STAATEN_STANDARD
    bilder_ordner = os.path.join(werte.ziel, "bilder")
    os.makedirs(bilder_ordner, exist_ok=True)

    print(f"Ziel: {werte.ziel}")
    print(f"Bundesstaaten: {', '.join(staaten)}")

    # 1. Kandidaten je Bundesstaat sammeln.
    kandidaten = []
    for staat in staaten:
        kategorie = KATEGORIE_AUSNAHMEN.get(
            staat, f"Historic American Buildings Survey of {staat} - Drawings")
        try:
            gefunden = bauwerke_aus_kategorie(kategorie)
        except RuntimeError as fehler:
            print(f"  {staat}: uebersprungen ({fehler})")
            continue
        brauchbar = [dict(wert, bundesstaat=staat) for wert in gefunden.values()
                     if len(wert["blaetter"]) >= 3]
        brauchbar.sort(key=lambda w: (-len(w["blaetter"]), w["name"]))
        print(f"  {staat}: {len(gefunden)} Bauwerke, davon {len(brauchbar)} mit mindestens "
              "3 Blaettern", flush=True)
        kandidaten.append(brauchbar)

    # 2. Reihum einen aus jedem Bundesstaat, damit die Mischung stimmt.
    reihe = []
    for stufe in range(max((len(k) for k in kandidaten), default=0)):
        for liste in kandidaten:
            if stufe < len(liste):
                reihe.append(liste[stufe])

    sammlung = {
        "habs": {
            "name": "Historic American Buildings Survey",
            "kurz": "HABS",
            "herausgeber": "Library of Congress, Washington",
            "lizenz": "Gemeinfrei (Werk der US-Bundesregierung)",
            "lizenzUrl": "https://www.loc.gov/rr/print/res/114_habs.html",
            "ueber": "Seit 1933 vermisst und zeichnet der Historic American Buildings Survey "
                     "Baudenkmaeler der Vereinigten Staaten - Grundrisse, Schnitte, Ansichten und "
                     "Einzelheiten, dazu Aufnahmen desselben Hauses. Die Blaetter sind Werke der "
                     "US-Bundesregierung und damit gemeinfrei.",
            "quelle": "https://commons.wikimedia.org/wiki/Category:Historic_American_Buildings_Survey",
        }
    }

    # Zwei Durchgaenge. Zu vielen Bauwerken hat Commons nur Zeichnungen und keine einzige
    # Aufnahme (in Washington, D.C. gilt das fuer fast alle). Haeuser MIT Foto sind schoener,
    # weil die Uebersicht dann das Haus zeigt und nicht einen Grundriss - also kommen sie
    # zuerst. Reicht das nicht fuer die gewuenschte Zahl, fuellen die reinen Planbauwerke auf;
    # ihre Vorschau ist dann das erste Blatt.
    gebaeude = []
    geladen_bytes = 0
    zurueckgestellt = []
    # Nicht endlos abfragen: Jede Pruefung kostet einen Aufruf bei Commons.
    hoechstens_pruefen = max(60, werte.anzahl * 4)
    geprueft = 0

    for durchgang in (1, 2):
        quelle = reihe if durchgang == 1 else zurueckgestellt
        for eintrag in quelle:
            if len(gebaeude) >= werte.anzahl:
                break
            if durchgang == 1:
                if geprueft >= hoechstens_pruefen:
                    break
                geprueft += 1
                praefix = eintrag["praefix"]
                try:
                    alle = dateien_zum_bauwerk(praefix)
                except RuntimeError as fehler:
                    print(f"  uebersprungen ({fehler}): {eintrag['name']}", flush=True)
                    continue
                blaetter = bestes_je_blatt(alle, praefix)[:werte.blaetter]
                fotos = fotos_finden(alle, praefix)[:werte.fotos]
                if len(blaetter) < 3:
                    continue
                if not fotos:
                    zurueckgestellt.append((eintrag, blaetter, []))
                    continue
            else:
                eintrag, blaetter, fotos = eintrag
                praefix = eintrag["praefix"]

            schluessel = schluessel_aus_kennung(eintrag["kennung"], eintrag["name"])
            unterordner = os.path.join("habs", schluessel)
            try:
                gross = bildangaben([b[1] for b in blaetter] + fotos, werte.breite)
                klein = bildangaben([b[1] for b in blaetter] + fotos, 480)
            except RuntimeError as fehler:
                print(f"  uebersprungen ({fehler}): {eintrag['name']}")
                continue

            blatt_liste = []
            for nr, datei, von in blaetter:
                g, k = gross.get(datei), klein.get(datei)
                if not g or not k:
                    continue
                ziel_gross = f"{unterordner}/blatt-{nr:02d}.jpg"
                ziel_klein = f"{unterordner}/blatt-{nr:02d}-klein.jpg"
                groesse = laden(g["thumburl"], os.path.join(bilder_ordner, ziel_gross))
                if not groesse:
                    continue
                geladen_bytes += groesse
                geladen_bytes += laden(k["thumburl"], os.path.join(bilder_ordner, ziel_klein))
                blatt_liste.append({
                    "nummer": nr, "vonBlaettern": von,
                    "datei": ziel_gross, "vorschau": ziel_klein,
                    "breite": g.get("thumbwidth", 0), "hoehe": g.get("thumbheight", 0),
                    "quelle": g.get("descriptionurl", ""),
                })

            foto_liste = []
            for lauf, datei in enumerate(fotos, start=1):
                g, k = gross.get(datei), klein.get(datei)
                if not g or not k:
                    continue
                ziel_gross = f"{unterordner}/foto-{lauf:02d}.jpg"
                ziel_klein = f"{unterordner}/foto-{lauf:02d}-klein.jpg"
                groesse = laden(g["thumburl"], os.path.join(bilder_ordner, ziel_gross))
                if not groesse:
                    continue
                geladen_bytes += groesse
                geladen_bytes += laden(k["thumburl"], os.path.join(bilder_ordner, ziel_klein))
                foto_liste.append({
                    "datei": ziel_gross, "vorschau": ziel_klein,
                    "breite": g.get("thumbwidth", 0), "hoehe": g.get("thumbheight", 0),
                    "quelle": g.get("descriptionurl", ""),
                })

            if len(blatt_liste) < 3:
                continue

            beispiel = gross.get(blaetter[0][1], {}).get("extmetadata", {})
            gebaeude.append({
                "schluessel": schluessel,
                "sammlung": "habs",
                "name": eintrag["name"],
                "adresse": eintrag["adresse"],
                "ort": eintrag["ort"],
                "landkreis": eintrag["landkreis"],
                "bundesstaat": eintrag["bundesstaat"],
                "land": "Vereinigte Staaten",
                "kennung": "HABS " + eintrag["kennung"],
                "datierung": text_aus_html(beispiel.get("DateTimeOriginal", {}).get("value", "")),
                "beteiligte": text_aus_html(beispiel.get("ImageDescription", {}).get("value", ""))[:400],
                "lizenz": text_aus_html(beispiel.get("LicenseShortName", {}).get("value", "")) or "Gemeinfrei",
                # Gibt es eine Aufnahme, zeigt die Uebersicht das Haus; sonst das erste Blatt.
                "vorschau": (foto_liste[0] if foto_liste else blatt_liste[0])["vorschau"],
                "blaetter": blatt_liste,
                "fotos": foto_liste,
            })
            verzeichnis_schreiben(werte.ziel, sammlung, gebaeude)
            print(f"  [{len(gebaeude):>3}/{werte.anzahl}] {eintrag['name']} ({eintrag['ort']}, "
                  f"{eintrag['bundesstaat']}) - {len(blatt_liste)} Blaetter, "
                  f"{len(foto_liste) or 'keine'} Fotos, "
                  f"bisher {geladen_bytes // 1048576} MB", flush=True)

    pfad = verzeichnis_schreiben(werte.ziel, sammlung, gebaeude)

    blaetter_gesamt = sum(len(g["blaetter"]) for g in gebaeude)
    print(f"\nFertig: {len(gebaeude)} Bauwerke, {blaetter_gesamt} Planblaetter, "
          f"{geladen_bytes // 1048576} MB in {bilder_ordner}")
    print(f"Verzeichnis: {pfad}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
