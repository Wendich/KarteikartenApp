namespace Karteikarten_WebApp.Services;

/// <summary>
/// Fertiger Code zum Mitnehmen für das Werkzeug „Sonnenzeiten“ (/werkzeuge/sonne).
/// Wird auf der Seite in aufklappbaren Kästen angezeigt, mit Knöpfen zum Kopieren und Speichern.
/// Die Rechnung ist dieselbe wie in wwwroot/js/werkzeuge.js (Funktion „sonne“) – beim Ändern beide anpassen.
/// Absichtlich ohne Umlaute, damit der Code auf jedem Server und in jeder Konsole gleich aussieht.
/// </summary>
public static class SonneCode
{
    /// <summary>Eigenständiges Python-Skript: Sonnenzeiten, Dämmerung und Nachtmodus-Entscheidung.</summary>
    public const string Python = """"
    #!/usr/bin/env python3
    """Sonnenzeiten fuer einen Ort: Aufgang, Untergang, Taglaenge, Trend, Daemmerung.

    Keine Fremdbibliotheken, nur die Python-Standardbibliothek. Gerechnet wird nach dem
    Verfahren der NOAA; die Genauigkeit liegt bei etwa einer Minute. Alle Zeiten erscheinen
    in der Zeitzone des Rechners (Sommerzeit wird automatisch beruecksichtigt).

      python3 sonne.py 48.02 11.58                 Bericht fuer heute
      python3 sonne.py 48.02 11.58 --tag 2026-12-21
      python3 sonne.py 48.02 11.58 --json          maschinenlesbar
      python3 sonne.py 48.02 11.58 --nachtmodus    Rueckgabewert 0 = dunkel, 1 = hell
      python3 sonne.py 48.02 11.58 --nachtmodus --winkel -3

    Der "Untergang" ist Vereinbarungssache: -0.833 Grad heisst, der Oberrand der Sonne
    beruehrt den Horizont, die Lichtbrechung der Luft ist eingerechnet. Fuer die Umschaltung
    einer Kamera ist -6 Grad (buergerliche Daemmerung) der brauchbarere Wert.
    """
    import argparse
    import datetime as dt
    import json
    import math
    import sys

    AUFGANG = -0.833
    DAEMMERUNG = {"buergerlich": -6.0, "nautisch": -12.0, "astronomisch": -18.0}
    TOTBEREICH = 30.0  # Sekunden: darunter gilt die Taglaenge als unveraendert (Sonnenwende)


    def _jahrhundert(jd):
        return (jd - 2451545.0) / 36525.0


    def _jultag(tag):
        """Julianischer Tag fuer 0 Uhr UTC des Kalendertages."""
        return tag.toordinal() + 1721424.5


    def _sonne(jd):
        """Deklination (Grad) und Zeitgleichung (Minuten) zum julianischen Tag."""
        t = _jahrhundert(jd)
        l0 = (280.46646 + t * (36000.76983 + t * 0.0003032)) % 360.0
        m = 357.52911 + t * (35999.05029 - 0.0001537 * t)
        e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t)
        mr = math.radians(m)
        mitte = (math.sin(mr) * (1.914602 - t * (0.004817 + 0.000014 * t))
                 + math.sin(2 * mr) * (0.019993 - 0.000101 * t)
                 + math.sin(3 * mr) * 0.000289)
        omega = math.radians(125.04 - 1934.136 * t)
        laenge = math.radians(l0 + mitte - 0.00569 - 0.00478 * math.sin(omega))
        eps0 = 23.0 + (26.0 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60.0) / 60.0
        eps = math.radians(eps0 + 0.00256 * math.cos(omega))
        deklination = math.degrees(math.asin(math.sin(eps) * math.sin(laenge)))
        y = math.tan(eps / 2.0) ** 2
        l0r = math.radians(l0)
        zeitgleichung = 4.0 * math.degrees(
            y * math.sin(2 * l0r) - 2 * e * math.sin(mr)
            + 4 * e * y * math.sin(mr) * math.cos(2 * l0r)
            - 0.5 * y * y * math.sin(4 * l0r) - 1.25 * e * e * math.sin(2 * mr))
        return deklination, zeitgleichung


    def _minuten_zu_zeit(tag, minuten):
        return (dt.datetime.combine(tag, dt.time(0), dt.timezone.utc)
                + dt.timedelta(minutes=minuten))


    def ereignisse(tag, breite, laenge, winkel=AUFGANG):
        """Aufgang, Untergang und Hoechststand als UTC-Zeitpunkte.

        Aufgang/Untergang sind None, wenn die Sonne an diesem Tag den Winkel nicht
        kreuzt (Polartag oder Polarnacht).
        """
        deklination, zeitgleichung = _sonne(_jultag(tag) + 0.5)
        mittag = 720.0 - 4.0 * laenge - zeitgleichung
        br, dek = math.radians(breite), math.radians(deklination)
        teiler = math.cos(br) * math.cos(dek)
        if abs(teiler) < 1e-12:
            return None, None, _minuten_zu_zeit(tag, mittag)
        cos_h = (math.cos(math.radians(90.0 - winkel)) - math.sin(br) * math.sin(dek)) / teiler
        if cos_h < -1.0 or cos_h > 1.0:
            return None, None, _minuten_zu_zeit(tag, mittag)
        h = 4.0 * math.degrees(math.acos(cos_h))
        return (_minuten_zu_zeit(tag, mittag - h),
                _minuten_zu_zeit(tag, mittag + h),
                _minuten_zu_zeit(tag, mittag))


    def hoehe(zeitpunkt, breite, laenge):
        """Hoehe der Sonnenmitte ueber dem Horizont in Grad (ohne Lichtbrechung)."""
        utc = zeitpunkt.astimezone(dt.timezone.utc)
        jd = _jultag(utc.date()) + (utc.hour * 3600 + utc.minute * 60 + utc.second) / 86400.0
        deklination, zeitgleichung = _sonne(jd)
        minuten = utc.hour * 60.0 + utc.minute + utc.second / 60.0
        stundenwinkel = math.radians((minuten + zeitgleichung + 4.0 * laenge) / 4.0 - 180.0)
        br, dek = math.radians(breite), math.radians(deklination)
        return math.degrees(math.asin(
            math.sin(br) * math.sin(dek) + math.cos(br) * math.cos(dek) * math.cos(stundenwinkel)))


    def taglaenge(tag, breite, laenge, winkel=AUFGANG):
        """Taglaenge in Sekunden. 0 = Sonne bleibt unten, 86400 = Sonne bleibt oben."""
        auf, unter, mittag = ereignisse(tag, breite, laenge, winkel)
        if auf and unter:
            return (unter - auf).total_seconds()
        return 86400.0 if hoehe(mittag, breite, laenge) > winkel else 0.0


    def bericht(tag, breite, laenge, jetzt=None, winkel_nacht=-6.0):
        """Alle Werte fuer einen Tag als Wortverzeichnis."""
        auf, unter, mittag = ereignisse(tag, breite, laenge)
        laenge_heute = taglaenge(tag, breite, laenge)
        unterschied = laenge_heute - taglaenge(tag - dt.timedelta(days=1), breite, laenge)
        jetzt = jetzt or dt.datetime.now(dt.timezone.utc).astimezone()
        sonnenhoehe = hoehe(jetzt, breite, laenge)
        daemmerung = {}
        for name, grad in DAEMMERUNG.items():
            d_auf, d_unter, _ = ereignisse(tag, breite, laenge, grad)
            daemmerung[name] = (d_auf, d_unter)
        return {
            "tag": tag, "aufgang": auf, "untergang": unter, "mittag": mittag,
            "taglaenge_sekunden": laenge_heute, "unterschied_sekunden": unterschied,
            "trend": "zunehmend" if unterschied > TOTBEREICH else "abnehmend" if unterschied < -TOTBEREICH else "gleich",
            "daemmerung": daemmerung, "sonnenhoehe": sonnenhoehe,
            "nacht": sonnenhoehe < winkel_nacht, "jetzt": jetzt,
        }


    def _uhr(zeitpunkt):
        return zeitpunkt.astimezone().strftime("%H:%M") if zeitpunkt else "--:--"


    def _dauer(sekunden):
        return "{}h{:02d}".format(int(sekunden // 3600), int(sekunden % 3600) // 60)


    def main(argv=None):
        p = argparse.ArgumentParser(description="Sonnenaufgang, Sonnenuntergang und Taglaenge.")
        p.add_argument("breite", type=float, help="Breitengrad, Norden positiv (z. B. 48.02)")
        p.add_argument("laenge", type=float, help="Laengengrad, Osten positiv (z. B. 11.58)")
        p.add_argument("--tag", help="Datum als JJJJ-MM-TT, Standard heute")
        p.add_argument("--winkel", type=float, default=-6.0,
                       help="Sonnenhoehe in Grad, ab der es als Nacht gilt (Standard -6)")
        p.add_argument("--json", action="store_true", help="Ausgabe maschinenlesbar")
        p.add_argument("--nachtmodus", action="store_true",
                       help="nur 'nacht' oder 'tag' ausgeben, Rueckgabewert 0 = nacht")
        a = p.parse_args(argv)
        if not -90.0 <= a.breite <= 90.0 or not -180.0 <= a.laenge <= 180.0:
            p.error("Breite muss zwischen -90 und 90, Laenge zwischen -180 und 180 liegen.")
        tag = dt.date.fromisoformat(a.tag) if a.tag else dt.date.today()
        b = bericht(tag, a.breite, a.laenge, winkel_nacht=a.winkel)

        if a.nachtmodus:
            print("nacht" if b["nacht"] else "tag")
            return 0 if b["nacht"] else 1
        if a.json:
            print(json.dumps({
                "tag": str(tag),
                "aufgang": _uhr(b["aufgang"]), "untergang": _uhr(b["untergang"]),
                "mittag": _uhr(b["mittag"]),
                "taglaenge_minuten": round(b["taglaenge_sekunden"] / 60.0, 1),
                "unterschied_sekunden": round(b["unterschied_sekunden"]),
                "trend": b["trend"],
                "daemmerung_anfang": _uhr(b["daemmerung"]["buergerlich"][0]),
                "daemmerung_ende": _uhr(b["daemmerung"]["buergerlich"][1]),
                "sonnenhoehe_grad": round(b["sonnenhoehe"], 2),
                "nacht": b["nacht"],
                "aufgang_utc": b["aufgang"].strftime("%H:%M") if b["aufgang"] else None,
                "untergang_utc": b["untergang"].strftime("%H:%M") if b["untergang"] else None,
            }, ensure_ascii=False))
            return 0

        zeichen = {"zunehmend": "+", "abnehmend": "-", "gleich": "="}[b["trend"]]
        zone = b["jetzt"].strftime("%Z%z") or "Ortszeit"
        print("Ort {:.4f} / {:.4f} am {} ({})".format(a.breite, a.laenge, tag.strftime("%d.%m.%Y"), zone))
        if b["aufgang"] and b["untergang"]:
            print("Sonnenaufgang um {}, Sonnenuntergang um {}, Hoechststand {}."
                  .format(_uhr(b["aufgang"]), _uhr(b["untergang"]), _uhr(b["mittag"])))
        else:
            print("Heute kein Auf- oder Untergang: die Sonne bleibt {}."
                  .format("unter dem Horizont" if b["taglaenge_sekunden"] == 0 else "ueber dem Horizont"))
        print("Taglaenge {} oder {:.0f} Minuten ({}), gegenueber gestern {:+.0f} Sekunden."
              .format(_dauer(b["taglaenge_sekunden"]), b["taglaenge_sekunden"] / 60.0,
                      zeichen, b["unterschied_sekunden"]))
        print("Buergerliche Daemmerung von {} bis {} - dazwischen ist es hell genug."
              .format(_uhr(b["daemmerung"]["buergerlich"][0]), _uhr(b["daemmerung"]["buergerlich"][1])))
        print("Jetzt steht die Sonne {:+.1f} Grad hoch, also {}."
              .format(b["sonnenhoehe"], "Nachtmodus" if b["nacht"] else "Tagmodus"))
        return 0


    if __name__ == "__main__":
        sys.exit(main())
    """";

    /// <summary>Kleines Umschaltskript für die Kamera, gedacht für den Aufruf per cron.</summary>
    public const string Schalter = """
        #!/bin/sh
        # nachtmodus.sh - schaltet die Webcam je nach Sonnenstand um.
        # Alle 10 Minuten von cron aufrufen. Schaltet nur, wenn sich der Zustand geaendert hat.

        ORT="48.02 11.58"                        # Breitengrad Laengengrad deines Standorts
        WINKEL=-6                                # Sonnenhoehe, ab der Nachtmodus gilt
        SKRIPT=/opt/webcam/sonne.py
        ZUSTAND=/var/tmp/webcam-nachtmodus

        NEU=$(python3 "$SKRIPT" $ORT --nachtmodus --winkel $WINKEL)
        ALT=$(cat "$ZUSTAND" 2>/dev/null)
        [ "$NEU" = "$ALT" ] && exit 0            # nichts zu tun

        printf '%s' "$NEU" > "$ZUSTAND"
        if [ "$NEU" = nacht ]; then
            # Nachtmodus EIN - hier der Befehl deiner Kamera, zwei Beispiele:
            # curl -s -u "$BENUTZER:$PASSWORT" "http://192.168.1.50/cgi-bin/configManager.cgi?action=setConfig&VideoInMode[0].Config[0]=3"
            v4l2-ctl -d /dev/video0 --set-ctrl=backlight_compensation=1
        else
            # Nachtmodus AUS
            v4l2-ctl -d /dev/video0 --set-ctrl=backlight_compensation=0
        fi
        logger -t webcam "Umschaltung auf $NEU"
        """;

    /// <summary>Einträge für die Aufgabenliste (crontab -e).</summary>
    public const string Cron = """
        # Alle 10 Minuten pruefen, ob umgeschaltet werden muss:
        */10 * * * * /opt/webcam/nachtmodus.sh

        # Jeden Morgen um 6 Uhr die Zeiten des Tages ins Protokoll schreiben:
        0 6 * * * /usr/bin/python3 /opt/webcam/sonne.py 48.02 11.58 | /usr/bin/logger -t sonne
        """;

    /// <summary>Befehle zum Ausprobieren, bevor die Automatik eingeschaltet wird.</summary>
    public const string Pruefen = """
        # 1. Skript ablegen und ausfuehrbar machen
        sudo install -m 755 sonne.py /opt/webcam/sonne.py
        sudo install -m 755 nachtmodus.sh /opt/webcam/nachtmodus.sh

        # 2. Bericht fuer heute ansehen (nichts wird geschaltet)
        python3 /opt/webcam/sonne.py 48.02 11.58

        # 3. Entscheidung testen: gibt 'nacht' oder 'tag' aus
        python3 /opt/webcam/sonne.py 48.02 11.58 --nachtmodus

        # 4. Zu einem anderen Zeitpunkt gegenpruefen, z. B. zur Sonnenwende
        python3 /opt/webcam/sonne.py 48.02 11.58 --tag 2026-12-21

        # 5. Umschaltung einmal von Hand auslesen und das Protokoll ansehen
        sudo /opt/webcam/nachtmodus.sh && journalctl -t webcam -n 5
        """;
}
