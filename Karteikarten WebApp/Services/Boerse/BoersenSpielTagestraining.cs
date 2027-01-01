using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Was ein Lerner im Tagestraining von einem Abschnitt in den nächsten mitnimmt. Alles im Verhältnis zum letzten Schlusskurs,
/// damit ein Aktiensplit zwischen zwei Rechnungen nichts verfälscht.
/// </summary>
public sealed class TagesBestand
{
    /// <summary>Anteil seines Geldes, der im Markt steckt, 0 bis 1.</summary>
    public double Anteil { get; set; }
    /// <summary>Einstand je Stück geteilt durch den letzten Kurs.</summary>
    public double Einstand { get; set; }
    /// <summary>Höchster Kurs seit dem Einstieg geteilt durch den letzten Kurs, für die nachgezogene Notbremse.</summary>
    public double Hoechst { get; set; }
    /// <summary>Takte seit dem letzten Kauf, für die Mindesthaltedauer.</summary>
    public int SeitKauf { get; set; }
    /// <summary>Takte, die nach einem Ausstieg noch gewartet wird.</summary>
    public int Pause { get; set; }
}

/// <summary>Ein Handel im Tagestraining.</summary>
public sealed record TagesHandel(long Ts, bool Kauf, double Kurs, string Grund);

/// <summary>Was ein Lerner in einem Abschnitt gemacht hat. Ertrag und Anteil in Prozent, Weg = Wert nach jedem Takt (Anfang = 1).</summary>
public sealed record TagesLerner(double Ertrag, double ImMarkt, TagesBestand Bestand, TagesHandel[] Handel, double[] Weg);

/// <summary>Ein Abschnitt: mehrere Lerner auf denselben Kursen. Halten ist die Kursänderung seit dem letzten Schluss davor, in Prozent.</summary>
public sealed record TagesSchritt(string Name, string Waehrung, double Halten, long Letzter, double Kurs, long[] Zeiten, double[] Kurse, TagesLerner[] Lerner);

/// <summary>
/// Ein Schritt des Tagestrainings (BoersenTagestraining): lernen bis zu einem Zeitpunkt, danach handeln. Die Suche ist Schritt für Schritt die
/// des Kauftrainings, es gibt keinen zweiten Rechenkern. Neu ist nur, dass der Bestand aus dem vorigen Abschnitt weitergeht.
/// Läuft nur im eigenen Rechenprogramm, denn es stellt dort die Uhr (<see cref="MessEnde"/>).
/// </summary>
public sealed partial class BoersenSpiel
{
    /// <summary>Gelernt wird aus so vielen Jahren vor jedem Abschnitt.</summary>
    internal const double TagesLernjahre = 5;

    /// <param name="d">symbol; seeds; bestand je Seed oder leer; ab = Beginn des Abschnitts (0 = nur die letzte Kerze); bisTs = Ende</param>
    internal async Task<object> TagesschrittAsync(string nutzer, JsonObject d)
    {
        var (ab, bis) = (d["ab"]!.GetValue<long>(), d["bisTs"]!.GetValue<long>());
        MessEnde = DateTimeOffset.FromUnixTimeSeconds(bis);
        MessPruefAb = ab > 0 ? ab : double.PositiveInfinity;
        var seeds = d["seeds"]!.AsArray().Select(x => x!.GetValue<int>()).ToArray();
        var bestand = d["bestand"] as JsonArray;
        TagesSchritt? aus = null;
        var lerner = new List<TagesLerner>();
        for (var n = 0; n < seeds.Length; n++)
        {
            var b = bestand is not null && n < bestand.Count ? bestand[n].Deserialize<TagesBestand>(JsonSerializerOptions.Web) ?? new() : new();
            (aus, var l) = await TagesLernerAsync(nutzer, (string)d["symbol"]!, TagesLernjahre + (ab > 0 ? (bis - ab) / 86400.0 / 365 : 0), seeds[n], b);
            lerner.Add(l);
        }
        return aus! with { Lerner = [.. lerner] };
    }

    private async Task<(TagesSchritt, TagesLerner)> TagesLernerAsync(string nutzer, string symbol, double jahre, int seed, TagesBestand bestand)
    {
        var d = BoersenArten.Frage(symbol, "1d", jahre, 5, 0, seed);
        d["runden"] = 40.0;
        BoersenGrundwissen.Lesen(d);
        BoersenKi.Lesen(d);
        BoersenBremse.Lesen(d);
        var e = StellungLesen(d);
        var g = await TrainingLadenAsync(nutzer, d);
        TrainingLernen(g, e.Charakter);
        HaltenZuerst(g, e);
        var pause = e.PauseEin < 0 ? g.Analyse.PauseTakte : e.PauseEin;
        var zeilen = TrainingStufenSuche(g, e, TrainingBremsen(g, e, TrainingWaehlen(g, e), pause), pause);
        if (zeilen.Length == 0) throw new BoersenFehler("Für diese Aktie fand die Suche keine Einstellung");

        // Nur der Sieger, einmal über den Abschnitt, mit allem, was zu seinem Paket gehört (wie in TrainingAuswerten).
        var z = zeilen[0];
        var (k, von, grund) = (g.Kerzen, g.Grenze, g.Raster(z.Weite));
        var anteile = new double[k.Count - von];
        var weg = new List<(int Takt, double Wert)>();
        var buch = new BoersenHandelsBuch();
        var lauf = TrainingSpielen(g.S, k, von, k.Count, z.Q, g.Start, Math.Round(z.Einsatz, 2), z.Stufen, z.Bremse.Prozent > 0 ? z.Bremse.Prozent : e.Verlust,
            g.Meta.Type ?? "", g.Takt.MaxLernen, z.VerkaufAnteil > 0 ? z.VerkaufAnteil : e.VerkaufAnteil, grund, z.Pause, g.Analyse.DipTakte, z.KaufFreude, null, z.Bremse.Bezug, z.Profil,
            z.Mitnahme.Prozent, z.Mitnahme.Anteil, z.Halten, z.SturmFaktor, z.SturmRaus, verlauf: weg, anteile: anteile,
            satzTrifft: g.Saetze.Fuer(z.KaufSatz), satzNur: BoersenKaufSatz.Nur(z.KaufSatz), buch: buch, bestand: bestand);
        var schritt = new TagesSchritt(g.Meta.Name ?? symbol, g.S.Settings.Currency, (k[^1].Close / k[von - 1].Close - 1) * 100, (long)k[^1].Ts, k[^1].Close,
            [.. weg.Select(x => (long)k[x.Takt].Ts)], [.. weg.Select(x => k[x.Takt].Close)], []);
        return (schritt, new((lauf.Endwert / g.Start - 1) * 100, anteile.Average() * 100, bestand,
            [.. buch.Liste.Select(x => new TagesHandel((long)k[x.Takt].Ts, x.Kauf, Math.Round(x.Kurs, 4), x.Grund))], [.. weg.Select(x => Math.Round(x.Wert / g.Start, 6))]));
    }
}
