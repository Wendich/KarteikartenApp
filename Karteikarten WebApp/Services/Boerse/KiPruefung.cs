namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Die trainierte KI in „Auf Zeitspanne prüfen“: Schätzt sie eine unruhigere Zeit als üblich, ist weniger Geld im Markt.
/// <para>Hier wird nicht gerechnet, was die KI denkt. Das legt deploy/boerse/kitraining/trainieren.py bei jedem neuen Meister als Reihe je Aktie ab
/// (Ordner „schaetzung“). Deshalb geht die Prüfung auch, wenn das Training pausiert und das Sprachmodell geladen ist.</para>
/// </summary>
public sealed partial class BoersenSpiel
{
    /// <summary>Bis hierher hat die KI gelernt oder wurde an diesen Kursen ausgesucht (TEST_AB in trainieren.py).</summary>
    private static readonly double KiUnbekanntAb = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    /// <summary>Den Abschnitt ab <paramref name="von"/> mit der KI spielen. Dieselbe Regel wie der Geldtest im Reiter „Live KI Training“: einmal je
    /// Woche nachsehen, umschichten erst ab 10 Punkten Unterschied, mindestens 10 % bleiben im Markt.</summary>
    private object KiPruefen(BoersenStand s, string symbol, string name, List<Kerze> kerzen, int von, double start, BoersenTakt.Info takt)
    {
        static object Nein(string text) => new { fehler = text };
        if (KiTraining.Schaetzung(symbol, kerzen) is not { } reihe)
            return Nein(KiKrypto.IstKrypto(symbol) ? "Die Krypto-KI kennt diese Münze nicht. Sie lernt aus den Münzen der Börse Binance."
                : File.Exists(Path.Combine(KiTraining.Ordner, "schaetzung.json"))
                ? "Die KI kennt diese Aktie nicht. " + KiTraining.Kennt
                : "Die KI hat noch keine Schätzungen abgelegt. Starte das Training im Reiter „Live KI Training“ und warte auf den ersten Meister.");
        // Bei Tageskursen steht die Schätzung am Abend fest, gehandelt wird zum Schlusskurs. In allen anderen Takten gilt die vom Vortag.
        var tagesTakt = takt.Schluessel == "1d";
        double Tag(int i) => Math.Floor(kerzen[i].Ts / 86400) - (tagesTakt ? 0 : 1);
        while (von < kerzen.Count && Tag(von) < reihe[0]) von++;
        if (kerzen.Count - von < 20) return Nein("Für diese Zeit hat die KI keine Schätzungen. Sie reichen von Mitte 2023 bis zum letzten Kursabruf.");

        var buch = new BoersenHandelsBuch();
        double geld = start, menge = 0, gebuehren = 0, spitze = start, rueckschlag = 0, spitzeH = 0, rueckschlagH = 0, imMarkt = 0, gesehen = double.MinValue, stand = 1;
        int kaeufe = 0, verkaeufe = 0, z = 0;
        var erster = true;
        for (var i = von; i < kerzen.Count; i++)
        {
            var (kurs, tag) = (kerzen[i].Close, Tag(i));
            if (kurs <= 0) continue;
            while (z + 3 < reihe.Length && reihe[z + 3] <= tag) z += 3;
            var wert = geld + menge * kurs;
            if (tag - gesehen >= 7 && tag - reihe[z] <= 7)   // ist die letzte Schätzung älter als eine Woche, bleibt alles, wie es ist
            {
                gesehen = tag;
                stand = Math.Clamp(1 / reihe[z + 1], 0.1, 1);
                var ist = wert > 0 ? menge * kurs / wert : 0;
                if (erster || Math.Abs(stand - ist) > 0.1)
                {
                    erster = false;
                    var betrag = wert * stand - menge * kurs;
                    var grund = $"KI: {(reihe[z + 1] > 1.18 ? "unruhiger als üblich" : reihe[z + 1] < 0.85 ? "ruhiger als üblich" : "wie üblich")}, {Math.Round(stand * 100)} % im Markt";
                    if (betrag > 0)
                    {
                        betrag = Math.Min(betrag, geld - Gebuehr(s, Math.Min(betrag, geld)));
                        var g = Gebuehr(s, betrag);
                        if (betrag > g)
                        {
                            (geld, menge, gebuehren) = (geld - betrag - g, menge + betrag / kurs, gebuehren + g);
                            kaeufe++;
                            buch.Kauf(0, i, kurs, betrag, grund);
                        }
                    }
                    else if (-betrag > Gebuehr(s, -betrag))
                    {
                        var g = Gebuehr(s, -betrag);
                        buch.Verkauf(0, i, kurs, -betrag, -betrag / (menge * kurs) * 100, grund);
                        (geld, menge, gebuehren) = (geld - betrag - g, menge + betrag / kurs, gebuehren + g);
                        verkaeufe++;
                    }
                }
            }
            wert = geld + menge * kurs;
            imMarkt += wert > 0 ? menge * kurs / wert : 0;
            spitze = Math.Max(spitze, wert);
            rueckschlag = Math.Max(rueckschlag, (spitze - wert) / spitze * 100);
            spitzeH = Math.Max(spitzeH, kurs);
            rueckschlagH = Math.Max(rueckschlagH, (spitzeH - kurs) / spitzeH * 100);
        }
        var ende = geld + menge * kerzen[^1].Close;
        var halten = (start - Gebuehr(s, start)) / kerzen[von].Close * kerzen[^1].Close;
        return new
        {
            ertrag = (ende / start - 1) * 100, halten = (halten / start - 1) * 100, rueckschlag, haltenRueckschlag = rueckschlagH,
            handel = kaeufe + verkaeufe, gebuehren, imMarkt = imMarkt / (kerzen.Count - von) * 100, von = kerzen[von].Ts, bis = kerzen[^1].Ts,
            // Vor 2024 wurde der Meister an diesen Jahren ausgesucht, das wäre keine ehrliche Prüfung.
            bekannt = kerzen[von].Ts < KiUnbekanntAb,
            fassung = KiTraining.SchaetzungVon(symbol), diagramm = buch.Zeigen([(symbol, name, kerzen)], von, von),
        };
    }
}
