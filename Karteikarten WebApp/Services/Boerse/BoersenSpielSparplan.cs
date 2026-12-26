using System.Globalization;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Sparpläne mit Grenzen: Eingaben lesen, Rückblick und Auto-Suche für den Dialog „Neuer Sparplan“
// (extras.js) und der Stand der Grenzen für den laufenden Plan. Regeln: BoersenSparGrenzen.cs.
public sealed partial class BoersenSpiel
{
    /// <summary>Liest die Grenzen aus der Anfrage; null = Feld fehlt, also nichts ändern.</summary>
    private static List<BoersenSparGrenze>? GrenzenLesen(JsonNode? knoten)
    {
        if (knoten is not JsonArray liste) return null;
        if (liste.Count > BoersenSparGrenzen.MaxGrenzen) throw new BoersenFehler($"Höchstens {BoersenSparGrenzen.MaxGrenzen} Grenzen");
        var aus = new List<BoersenSparGrenze>();
        foreach (var x in liste)
        {
            if (x is not JsonObject g) throw new BoersenFehler("Grenze ist unvollständig");
            var art = Text(g, "art");
            if (art is null || !BoersenSparGrenzen.Arten.Contains(art)) throw new BoersenFehler("Unbekannte Art von Grenze");
            var tage = Pflicht(g["tage"], "Zeitraum der Grenze");
            if (tage is < BoersenSparGrenzen.MinTage or > BoersenSparGrenzen.MaxTage)
                throw new BoersenFehler($"Der Zeitraum einer Grenze muss zwischen {BoersenSparGrenzen.MinTage} und {BoersenSparGrenzen.MaxTage} Tagen liegen");
            var abstand = Zahl(g["abstand"], "Abstand der Grenze", pflicht: false, positiv: false) ?? 0;
            if (abstand is < 0 or > 90) throw new BoersenFehler("Der Abstand einer Grenze muss zwischen 0 und 90 Prozent liegen");
            aus.Add(new BoersenSparGrenze { Art = art, Tage = (int)Math.Round(tage), Abstand = Math.Round(abstand, 2) });
        }
        return aus;
    }

    /// <summary>Der eigene Rhythmus in Stunden: 15 Minuten bis ein Jahr.</summary>
    private static double? SparTaktLesen(JsonNode? knoten, bool pflicht)
    {
        var t = Zahl(knoten, "Rhythmus", pflicht: pflicht);
        if (t is < .25 or > 8784) throw new BoersenFehler("Der Rhythmus muss zwischen 15 Minuten und 366 Tagen liegen");
        return t;
    }

    private static double? GeduldLesen(JsonNode? knoten)
    {
        var g = Zahl(knoten, "Wartezeit", pflicht: false, positiv: false);
        if (g is < 0 or > 60) throw new BoersenFehler("Die Wartezeit muss zwischen 0 und 60 Monaten liegen");
        return g;
    }

    /// <summary>Nur fertige Tageskerzen: Die von heute steht erst morgen fest.</summary>
    private static List<Kerze> FertigeTage(IEnumerable<Kerze> k)
    {
        var heute = Math.Floor(BoersenKurse.Jetzt() / 86400);
        return k.Where(x => x.Close > 0 && x.Open > 0 && x.Low > 0 && Math.Floor(x.Ts / 86400) < heute).ToList();
    }

    private static string GrenzeText(BoersenSparGrenze g)
    {
        var x = g.Abstand.ToString("0.##", CultureInfo.GetCultureInfo("de-DE"));
        return g.Art switch
        {
            "ueber" => g.Abstand > 0 ? $"mindestens {x} % über dem {g.Tage}-Tage-Durchschnitt" : $"über dem {g.Tage}-Tage-Durchschnitt",
            "tief" => g.Abstand > 0 ? $"höchstens {x} % über dem {g.Tage}-Tage-Tief" : $"am {g.Tage}-Tage-Tief",
            "hoch" => $"mindestens {x} % unter dem {g.Tage}-Tage-Hoch",
            _ => g.Abstand > 0 ? $"mindestens {x} % unter dem {g.Tage}-Tage-Durchschnitt" : $"unter dem {g.Tage}-Tage-Durchschnitt",
        };
    }

    /// <summary>Immer nur eine Auto-Suche zugleich, damit die Website daneben flüssig bleibt.</summary>
    private static readonly SemaphoreSlim SparplanSperre = new(1, 1);

    /// <summary>
    /// Rückblick auf alten Kursen: Sparplan mit Grenzen gegen denselben Sparplan ohne. Mit „auto“ sucht der
    /// Server die Grenzen selbst und vergleicht nur auf dem letzten Drittel, das die Suche nie gesehen hat.
    /// </summary>
    public async Task<object> SparplanTestAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var rate = Pflicht(d["amount"], "Sparrate");
        if (rate is < 1 or > 1e9) throw new BoersenFehler("Die Sparrate muss mindestens 1 betragen");
        var auto = Wahr(d, "auto") ?? false;
        var grenzen = GrenzenLesen(d["grenzen"]) ?? [];
        if (!auto && grenzen.Count == 0) throw new BoersenFehler("Bitte zuerst eine Grenze anlegen");
        var alle = auto || (Wahr(d, "alle") ?? true);
        var geduld = GeduldLesen(d["geduld"]) ?? 6;
        var jahre = Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 10;
        if (jahre is < 1 or > 20) throw new BoersenFehler("Der Zeitraum muss zwischen 1 und 20 Jahren liegen");
        if (auto && jahre < 3) throw new BoersenFehler("Für die Suche sind mindestens 3 Jahre nötig");
        var plan = new BoersenSparplan { Interval = Text(d, "interval") is "weekly" or "takt" ? Text(d, "interval")! : "monthly" };
        plan.Takt = SparTaktLesen(d["takt"], pflicht: plan.Interval == "takt") ?? 0;
        plan.Day = Math.Clamp((int)(Zahl(d["day"], "Tag", pflicht: false) ?? 1), 1, plan.Interval == "weekly" ? 5 : 28);

        BoersenFortschritt.Starten(nutzer, 1, "Sparplan", "Kurse holen");
        var laengste = auto ? BoersenSparGrenzen.SuchTage[^1] : grenzen.Max(g => g.Tage);
        var morgen = Math.Floor(BoersenKurse.Jetzt() / 86400) * 86400 + 86400;
        List<Kerze> k;
        BoersenMeta meta;
        try { (k, meta) = await BoersenKurse.VerlaufAsync(sym, morgen - (jahre * 365.25 + laengste + 10) * 86400, morgen, "1d", ttl: 3600); }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        k = FertigeTage(k);
        if (k.Count == 0) throw new BoersenFehler("Für dieses Wertpapier gibt es keine Tageskurse");
        // Los geht es erst, wenn die längste Grenze einen Wert hat
        var von = k.FindIndex(x => x.Ts >= Math.Max(morgen - jahre * 365.25 * 86400, k[0].Ts + laengste * 86400.0));
        if (von < 0 || k.Count - von < (auto ? 500 : 120))
            throw new BoersenFehler("Für diese Zeiträume gibt es bei diesem Wertpapier zu wenig Kursgeschichte");

        // Wie lange am Tag gehandelt wird, sagen die Stundenkurse – nötig für Takte unter einem Tag
        var stundenTag = 24.0;
        if (plan.Interval == "takt" && plan.Takt < 24 && meta.Type != "CRYPTOCURRENCY")
        {
            var h = FertigeTage((await BoersenKurse.VerlaufAsync(sym, morgen - 30 * 86400.0, morgen, "60m", ttl: 3600)).Kerzen);
            stundenTag = h.Count == 0 ? 8 : h.Count / (double)h.Select(x => (long)(x.Ts / 86400)).Distinct().Count();
        }
        var faellig = Termine(plan, k, stundenTag);
        var fx = await BoersenKurse.FxAsync(meta.Currency, s.Settings.Currency);
        var e = s.Settings;
        var kosten = new BoersenSparGrenzen.Kosten(e.FeePct / 100, Math.Max(e.FeeMin, e.FeeFixed), 0);
        double? glueck = null;
        var gesucht = von;
        if (auto)
        {
            const int proben = 300;
            await SparplanSperre.WaitAsync();
            try
            {
                BoersenFortschritt.Starten(nutzer, proben + 1, "Sparplan", "Grenzen suchen und auf Glück prüfen");
                var f = await Task.Run(() => BoersenSparGrenzen.Suchen(k, faellig, von, rate, geduld, kosten, proben,
                    Math.Clamp(Environment.ProcessorCount / 4, 1, 48), () => BoersenFortschritt.Schritt(nutzer, "Grenzen suchen und auf Glück prüfen")));
                (grenzen, glueck, von) = ([.. f.Grenzen], f.Glueck, f.Grenze);
            }
            finally { SparplanSperre.Release(); }
        }

        var passt = BoersenSparGrenzen.Zusammen(k, grenzen, alle);
        var mit = BoersenSparGrenzen.Spielen(k, faellig, passt, von, k.Count, rate, geduld, kosten);
        var ohne = BoersenSparGrenzen.Spielen(k, faellig, null, von, k.Count, rate, geduld, kosten);
        // Hängt das Ergebnis am Starttag? Jeden Monat neu anfangen und ein Jahr lang sparen.
        int fenster = 0, besser = 0;
        for (var ab = k[von].Ts; ab + 365 * 86400 <= k[^1].Ts; ab += 30.44 * 86400)
        {
            var a = k.FindIndex(x => x.Ts >= ab);
            var b = k.FindIndex(x => x.Ts >= ab + 365 * 86400);
            if (b < 0) b = k.Count;
            fenster++;
            if (BoersenSparGrenzen.Spielen(k, faellig, passt, a, b, rate, geduld, kosten).Endwert
                > BoersenSparGrenzen.Spielen(k, faellig, null, a, b, rate, geduld, kosten).Endwert) besser++;
        }
        object L(BoersenSparGrenzen.Lauf l) => new
        {
            endwert = l.Endwert, eingezahlt = l.Eingezahlt, kaeufe = l.Kaeufe, gebuehren = l.Gebuehren,
            kaufkurs = l.Kaufkurs * fx, wartegeld = l.Wartegeld, laengste = l.LaengsteWartezeit,
        };
        return new
        {
            symbol = sym, name = meta.Name, waehrung = e.Currency, auto, alle, geduld,
            grenzen, texte = grenzen.Select(GrenzeText), gesuchtAb = k[gesucht].Ts, von = k[von].Ts, bis = k[^1].Ts,
            vergleiche = BoersenSparGrenzen.Raster.Length, glueck = glueck * 100,
            bestanden = auto && glueck <= .05 && mit.Endwert > ohne.Endwert,
            mit = L(mit), ohne = L(ohne), fenster, besser,
            heute = GrenzenStand(k, grenzen, alle, fx).Zeilen, heutePasst = passt[^1],
        };
    }

    /// <summary>Wie viele Sparraten mit jeder Tageskerze fällig werden – nach demselben Kalender wie der laufende Plan.</summary>
    /// <param name="stundenTag">Handelsstunden am Tag; zählt nur bei einem Takt unter einem Tag.</param>
    internal static int[] Termine(BoersenSparplan plan, IReadOnlyList<Kerze> k, double stundenTag = 24)
    {
        var aus = new int[k.Count];
        if (k.Count == 0) return aus;
        if (plan.Interval == "takt")
        {
            // Wie der laufende Plan: Fällt der Termin in die Schließzeit, folgt EINE Rate zur Öffnung.
            double dran = k[0].Ts, rest = 0;
            for (var i = 0; i < aus.Length; i++)
                if (plan.Takt >= 24 || stundenTag < 24 && plan.Takt >= stundenTag)
                {
                    if (Math.Floor(dran / 86400) > Math.Floor(k[i].Ts / 86400)) continue;
                    aus[i] = 1;
                    dran += plan.Takt * 3600;
                    if (dran <= k[i].Ts) dran = k[i].Ts + plan.Takt * 3600;
                }
                else if (stundenTag < 24) aus[i] = 1 + (int)Math.Floor((stundenTag - 1e-9) / plan.Takt);
                else { rest += 24 / plan.Takt; aus[i] = (int)Math.Floor(rest + 1e-9); rest -= aus[i]; }
            return aus;
        }
        var naechster = NaechsterTermin(plan, k[0].Ts);
        for (var i = 0; i < aus.Length; i++)
            while (Math.Floor(naechster / 86400) <= Math.Floor(k[i].Ts / 86400))
            {
                aus[i]++;
                naechster = NaechsterTermin(plan, naechster);
            }
        return aus;
    }

    /// <summary>Stand jeder Grenze auf der letzten fertigen Tageskerze, in Spielwährung.</summary>
    private static (bool Passt, List<BoersenSparStand> Zeilen) GrenzenStand(List<Kerze> k, IReadOnlyList<BoersenSparGrenze> grenzen, bool alle, double fx)
    {
        var zeilen = grenzen.Select(g =>
        {
            var linie = k.Count == 0 ? double.NaN : BoersenSparGrenzen.Linie(k, g.Art, g.Tage)[^1];
            var da = !double.IsNaN(linie);
            return new BoersenSparStand
            {
                Text = GrenzeText(g), Kurs = k.Count == 0 ? 0 : k[^1].Close * fx,
                Schwelle = da ? BoersenSparGrenzen.Schwelle(g.Art, linie, g.Abstand) * fx : null,
                Passt = da && BoersenSparGrenzen.Passt(g.Art, k[^1].Close, linie, g.Abstand),
            };
        }).ToList();
        return (zeilen.Count > 0 && (alle ? zeilen.All(z => z.Passt) : zeilen.Any(z => z.Passt)), zeilen);
    }
}
