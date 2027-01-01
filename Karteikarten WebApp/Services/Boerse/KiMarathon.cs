using System.Runtime.InteropServices;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Reiter „KI-Handel“ (bis 01.01.2027 „KI-Marathon“ im Reiter „Live KI Training“): Die KI handelt mit Spielgeld auf alten Tageskursen, je Aktie für sich, ab 2024. Diese Zeit hat bei ihrem
/// Lernen und ihrer Auswahl nie mitgezählt. Gerechnet wird aus den abgelegten Tagesschätzungen (<see cref="KiPruefen"/> beschreibt sie), das dauert
/// Sekunden und braucht die Grafikkarte nicht. Kein Agent und kein Fonds nutzt das.
/// <para>Verglichen wird zweimal: mit Halten und mit Halten bei gleich viel Geld im Markt. Nur das zweite zeigt, ob die KI etwas kann. Wer weniger Geld im
/// Markt hat, verliert in schlechten Zeiten immer weniger und gewinnt in guten immer weniger.</para>
/// </summary>
public sealed partial class BoersenSpiel
{
    private sealed record KiRegel(string Id, string Name, string Text, bool Ki);
    private static readonly KiRegel[] KiRegeln =
    [
        new("ruhe", "Weniger bei Unruhe", "Erwartet sie mehr Unruhe als üblich, ist weniger Geld im Markt. Dieselbe Regel wie im Geldtest.", true),
        new("sturm", "Bei Sturm raus", "Alles im Markt. Erwartet sie über 30 % mehr Unruhe als üblich, geht alles raus.", true),
        new("gleichmass", "Gleiches Risiko", "So viel Geld im Markt, dass rund 20 % Schwankung im Jahr herauskommen. Unruhige Aktien bekommen dauerhaft weniger.", true),
        new("trend", "Unruhe und Trend", "Wie „Weniger bei Unruhe“, aber nur, solange der Kurs über seinem Schnitt aus 200 Tagen liegt.", true),
        new("nurtrend", "Nur Trend, ohne KI", "Alles im Markt, solange der Kurs über seinem Schnitt aus 200 Tagen liegt. Zum Vergleich.", false),
    ];
    private sealed record KiPapier(string Symbol, string Name, bool Fremd, List<Kerze> Kerzen, double[] Schaetzung, double[] Schnitt200);
    private sealed record KiLauf(double Ertrag, double Rueckschlag, double ImMarkt, int Handel, double Gebuehren);

    private static readonly Lock KiSchloss = new();
    private static readonly (string Stand, Dictionary<string, KiPapier> Papiere)?[] _kiPapiere = [null, null];   // Aktien, Krypto

    /// <summary>Kurse und Schätzungen aller Aktien, die die KI kennt. Neu gelesen, sobald es eine neue Fassung des Meisters gibt.</summary>
    private static Dictionary<string, KiPapier> KiPapiere(bool krypto)
    {
        var stand = KiTraining.SchaetzungVon(krypto ? "-EUR" : "")?.ToJsonString() ?? throw new BoersenFehler("Die KI hat noch keine Schätzungen abgelegt. Starte das Training und warte auf den ersten Meister.");
        lock (KiSchloss)
        {
            if (_kiPapiere[krypto ? 1 : 0] is { } da && da.Stand == stand) return da.Papiere;
            var bekannt = new Dictionary<string, (string Name, bool Fremd)>();
            if ((krypto ? KiKrypto.Lesen("prognosen.json") : KiTraining.Lesen("prognosen.json"))?["liste"] is JsonArray liste)
                foreach (var x in liste.OfType<JsonObject>()) if (x["s"]?.GetValue<string>() is { } s) bekannt[krypto ? s + "-EUR" : s] = (x["n"]?.GetValue<string>() ?? s, x["fremd"]?.GetValue<bool>() ?? false);
            var papiere = bekannt.AsParallel().Select(b =>
            {
                try
                {
                    if (KiTraining.Schaetzung(b.Key) is not { } reihe) return null;
                    var kerzen = krypto ? KiKrypto.Tage(b.Key[..^4], KiUnbekanntAb / 86400 - 730) : KiKerzen(b.Key);
                    var (schnitt, summe) = (new double[kerzen.Count], 0.0);
                    for (var i = 0; i < kerzen.Count; i++)
                    {
                        summe += kerzen[i].Close - (i >= 200 ? kerzen[i - 200].Close : 0);
                        schnitt[i] = i >= 199 ? summe / 200 : 0;
                    }
                    return kerzen.Count < 250 ? null : new KiPapier(b.Key, b.Value.Name, b.Value.Fremd, kerzen, reihe, schnitt);
                }
                catch (IOException) { return null; }   // wird gerade neu geholt
            }).OfType<KiPapier>().ToDictionary(x => x.Symbol);
            _kiPapiere[krypto ? 1 : 0] = (stand, papiere);
            return papiere;
        }
    }

    /// <summary>Aktie oder Münze, je nach Kürzel aus der passenden KI. BTC-USD und BTC-EUR sind dieselbe Münze.</summary>
    private static KiPapier? KiPapierVon(string symbol) => !KiKrypto.IstKrypto(symbol) ? KiPapiere(false).GetValueOrDefault(symbol)
        : KiKrypto.Muenze(symbol) is { } m ? KiPapiere(true).GetValueOrDefault(m + "-EUR") : null;

    /// <summary>Tageskurse seit 2022 aus dem Ordner des KI-Trainings. Dieselben Kurse, aus denen die Schätzungen entstanden sind.</summary>
    private static List<Kerze> KiKerzen(string symbol)
    {
        var z = MemoryMarshal.Cast<byte, double>(File.ReadAllBytes(Path.Combine(KiTraining.Ordner, "kurse", symbol + ".v6")));
        var ab = KiUnbekanntAb / 86400 - 730;
        var k = new List<Kerze>();
        for (var i = 0; i + 6 <= z.Length; i += 6) if (z[i] >= ab && z[i + 4] > 0) k.Add(new Kerze(z[i] * 86400, z[i + 1], z[i + 2], z[i + 3], z[i + 4]));
        return k;
    }

    /// <summary>Wie viel Geld nach dieser Regel im Markt sein soll, von 0 bis 1.</summary>
    private static double KiAnteil(string regel, double lage, double schwankung, bool trend) => regel switch
    {
        "sturm" => lage > 1.3 ? 0 : 1,
        "gleichmass" => Math.Clamp(20 / schwankung, 0.1, 1),
        "trend" => trend ? Math.Clamp(1 / lage, 0.1, 1) : 0,
        "nurtrend" => trend ? 1 : 0,
        _ => Math.Clamp(1 / lage, 0.1, 1),
    };

    /// <summary>
    /// Eine Aktie durchspielen: einmal je Woche nachsehen, umschichten erst ab 10 Punkten Unterschied. Die Schätzung steht am Abend fest, gehandelt wird
    /// zum Schlusskurs des <b>nächsten</b> Tages. Mit <paramref name="fest"/> bleibt immer derselbe Anteil im Markt.
    /// </summary>
    private static KiLauf KiSpielen(BoersenStand s, KiPapier p, int von, string regel, double start, double? fest = null, BoersenHandelsBuch? buch = null, int? bis = null)
    {
        double geld = start, menge = 0, gebuehren = 0, spitze = start, rueck = 0, imMarkt = 0, gesehen = double.MinValue;
        var (handel, z, r) = (0, 0, p.Schaetzung);
        var ende = bis ?? p.Kerzen.Count;
        for (var i = von; i < ende; i++)
        {
            var (kurs, gestern) = (p.Kerzen[i].Close, Math.Floor(p.Kerzen[i - 1].Ts / 86400));
            while (z + 5 < r.Length && r[z + 3] <= gestern) z += 3;
            var wert = geld + menge * kurs;
            if (gestern - gesehen >= 7 && (fest is not null || r[z] <= gestern && gestern - r[z] <= 7))
            {
                gesehen = gestern;
                var soll = fest ?? KiAnteil(regel, r[z + 1], r[z + 2], p.Kerzen[i - 1].Close > p.Schnitt200[i - 1]);
                var ist = wert > 0 ? menge * kurs / wert : 0;
                // Ganz raus oder zum ersten Mal rein gilt auch bei weniger als 10 Punkten
                if (Math.Abs(soll - ist) > 0.1 || soll == 0 && ist > 0 || ist == 0 && soll > 0)
                {
                    var betrag = wert * soll - menge * kurs;
                    var grund = regel == "nurtrend" ? (soll > 0 ? "Kurs über dem 200-Tage-Schnitt" : "Kurs unter dem 200-Tage-Schnitt")
                        : $"KI: {(r[z + 1] > 1.18 ? "unruhiger als üblich" : r[z + 1] < 0.85 ? "ruhiger als üblich" : "wie üblich")}, {Math.Round(soll * 100)} % im Markt";
                    if (betrag > 0)
                    {
                        betrag = Math.Min(betrag, geld - Gebuehr(s, Math.Min(betrag, geld)));
                        var g = Gebuehr(s, betrag);
                        if (betrag > g) { (geld, menge, gebuehren) = (geld - betrag - g, menge + betrag / kurs, gebuehren + g); handel++; buch?.Kauf(0, i, kurs, betrag, grund); }
                    }
                    else if (-betrag > Gebuehr(s, -betrag))
                    {
                        var g = Gebuehr(s, -betrag);
                        buch?.Verkauf(0, i, kurs, -betrag, -betrag / (menge * kurs) * 100, grund);
                        (geld, menge, gebuehren) = (geld - betrag - g, soll == 0 ? 0 : menge + betrag / kurs, gebuehren + g);
                        handel++;
                    }
                }
            }
            wert = geld + menge * kurs;
            imMarkt += wert > 0 ? menge * kurs / wert : 0;
            spitze = Math.Max(spitze, wert);
            rueck = Math.Max(rueck, (spitze - wert) / spitze * 100);
        }
        return new((geld + menge * p.Kerzen[ende - 1].Close - start) / start * 100, rueck, imMarkt / (ende - von), handel, gebuehren);
    }

    /// <summary>Der erste Handelstag des Zeitraums. null, wenn es zu wenige Kurse oder für den Anfang keine Schätzung gibt.</summary>
    private static int? KiBeginn(KiPapier p, double ab)
    {
        var von = p.Kerzen.FindIndex(k => k.Ts >= ab);
        return von < 201 || p.Kerzen.Count - von < 30 || p.Schaetzung[0] > p.Kerzen[von].Ts / 86400 ? null : von;
    }

    /// <summary>Der Tag nach dem neuesten Kurs dieser KI. Von hier zählen die letzten zwei Monate, in Rangliste, Kursbild und Abschnitten gleich.</summary>
    private static DateTimeOffset KiEnde(bool krypto) => DateTimeOffset.FromUnixTimeSeconds((long)KiPapiere(krypto).Values.Max(p => p.Kerzen[^1].Ts)).AddDays(1);

    private static (double Ab, string Regel, double Start) KiMarathonLesen(JsonObject d)
    {
        var regel = Text(d, "regel") is { } r && KiRegeln.Any(x => x.Id == r) ? r : KiRegeln[0].Id;
        var heute = DateTimeOffset.UtcNow;
        var ab = Text(d, "zeit") switch { "2monate" => double.NaN, "jahr" => heute.AddYears(-1).ToUnixTimeSeconds(), "2025" => new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), _ => KiUnbekanntAb };
        var start = Zahl(d["start"], "Startgeld", pflicht: false) ?? 10000;
        if (start is < 100 or > 10_000_000) throw new BoersenFehler("Startgeld: 100 bis 10.000.000");
        return (ab, regel, start);
    }

    /// <summary>
    /// Dieselbe Regel in jedem Zwei-Monats-Abschnitt seit 2024, rückwärts ab dem neuesten Kurs. Ein einzelner Abschnitt ist Glückssache, weil fast alle Werte
    /// gemeinsam steigen oder fallen. Deshalb kommt die Schwankung aus den Abschnitten und nicht aus den Werten.
    /// </summary>
    private static object KiAbschnitte(BoersenStand s, KiPapier[] papiere, string regel, double start, DateTimeOffset ende)
    {
        List<(double Ab, double Bis)> zeiten = [];
        for (var i = 0; ende.AddMonths(-2 * (i + 1)).ToUnixTimeSeconds() >= KiUnbekanntAb; i++) zeiten.Add((ende.AddMonths(-2 * (i + 1)).ToUnixTimeSeconds(), ende.AddMonths(-2 * i).ToUnixTimeSeconds()));
        var liste = zeiten.AsParallel().AsOrdered().Select(z =>
        {
            var l = papiere.Select(p =>
            {
                var (von, bis) = (p.Kerzen.FindIndex(k => k.Ts >= z.Ab), p.Kerzen.FindLastIndex(k => k.Ts < z.Bis) + 1);
                if (von < 201 || bis - von < 30 || p.Schaetzung[0] > p.Kerzen[von].Ts / 86400) return null;
                var ki = KiSpielen(s, p, von, regel, start, bis: bis);
                return new { Ki = ki.Ertrag, Halten = KiSpielen(s, p, von, "", start, 1, bis: bis).Ertrag, Gleich = ki.ImMarkt < 0.005 ? 0 : KiSpielen(s, p, von, "", start, ki.ImMarkt, bis: bis).Ertrag };
            }).Where(x => x is not null).Select(x => x!).ToArray();
            return l.Length == 0 ? null : new { ab = z.Ab, bis = z.Bis - 86400, zahl = l.Length, ki = l.Average(x => x.Ki), halten = l.Average(x => x.Halten), gleich = l.Average(x => x.Gleich) };
        }).Where(x => x is not null).Select(x => x!).ToArray();
        static object Mitte(double[] x)
        {
            var m = x.Length > 0 ? x.Average() : 0;
            return new { mitte = m, unsicher = x.Length < 3 ? (double?)null : 2 * Math.Sqrt(x.Sum(y => (y - m) * (y - m)) / (x.Length - 1) / x.Length), besser = x.Count(y => y > 0) };
        }
        return new { liste, halten = Mitte([.. liste.Select(x => x.ki - x.halten)]), gleich = Mitte([.. liste.Select(x => x.ki - x.gleich)]) };
    }

    /// <summary>Was die Regel nach dem letzten Kurs verlangt: Anteil des Geldes im Markt in Prozent. null, wenn die Schätzung zu alt ist.</summary>
    private static double? KiJetzt(KiPapier p, string regel)
    {
        var (r, letzte) = (p.Schaetzung, p.Kerzen[^1]);
        return letzte.Ts / 86400 - r[^3] > 7 ? null : Math.Round(KiAnteil(regel, r[^2], r[^1], letzte.Close > p.Schnitt200[^1]) * 100);
    }

    /// <summary>Alle Aktien einer Liste mit allen Regeln. Die Rangliste zeigt die gewählte Regel, die Übersicht alle nebeneinander.</summary>
    public async Task<object> KiMarathonAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var (ab, regel, start) = KiMarathonLesen(d);
        var liste = Text(d, "liste") is { Length: > 0 } l ? l : "alle";
        var (name, werte) = liste is "alle" or "krypto" ? (liste == "alle" ? "Alle Aktien der KI" : "Alle Kryptowährungen der KI", KiPapiere(liste == "krypto").Keys.Select(x => (Symbol: x, Name: "")).ToList()) : IndexLesen(liste);
        var ende = KiEnde(werte.Count > 0 && werte.All(w => KiKrypto.IstKrypto(w.Symbol)));
        if (double.IsNaN(ab)) ab = ende.AddMonths(-2).ToUnixTimeSeconds();
        var papiere = werte.Select(w => KiPapierVon(w.Symbol) is { } p ? w.Name.Length > 0 ? p with { Name = w.Name } : p : null).OfType<KiPapier>().DistinctBy(x => x.Symbol)
            .Select(p => (P: p, Von: KiBeginn(p, ab))).Where(x => x.Von is not null).ToArray();
        if (papiere.Length == 0) throw new BoersenFehler("Aus dieser Liste kennt die KI kein Wertpapier. " + KiTraining.Kennt);
        var zeilen = papiere.AsParallel().AsOrdered().Select(x =>
        {
            var halten = KiSpielen(s, x.P, x.Von!.Value, "", start, 1);
            return (x.P, Halten: halten, Laeufe: KiRegeln.Select(r =>
            {
                var ki = KiSpielen(s, x.P, x.Von.Value, r.Id, start);
                return (Ki: ki, Gleich: ki.ImMarkt < 0.005 ? new KiLauf(0, 0, 0, 0, 0) : KiSpielen(s, x.P, x.Von.Value, "", start, ki.ImMarkt));
            }).ToArray());
        }).ToArray();

        object Schnitt(int nr, bool? fremd)
        {
            var z = zeilen.Where(x => fremd is null || x.P.Fremd == fremd).ToArray();
            if (z.Length == 0) return new { zahl = 0 };
            var abstand = z.Select(x => x.Laeufe[nr].Ki.Ertrag - x.Laeufe[nr].Gleich.Ertrag).ToArray();
            var mitte = abstand.Average();
            return new
            {
                zahl = z.Length, ertrag = z.Average(x => x.Laeufe[nr].Ki.Ertrag), halten = z.Average(x => x.Halten.Ertrag), gleich = z.Average(x => x.Laeufe[nr].Gleich.Ertrag),
                rueck = z.Average(x => x.Laeufe[nr].Ki.Rueckschlag), haltenRueck = z.Average(x => x.Halten.Rueckschlag), gleichRueck = z.Average(x => x.Laeufe[nr].Gleich.Rueckschlag),
                imMarkt = z.Average(x => x.Laeufe[nr].Ki.ImMarkt) * 100, handel = z.Average(x => (double)x.Laeufe[nr].Ki.Handel),
                besser = z.Count(x => x.Laeufe[nr].Ki.Ertrag > x.Halten.Ertrag) * 100.0 / z.Length, besserGleich = abstand.Count(x => x > 0) * 100.0 / z.Length, mitte,
            };
        }
        var gewaehlt = Array.FindIndex(KiRegeln, x => x.Id == regel);
        return new
        {
            liste = name, regel, start, von = papiere.Min(x => x.P.Kerzen[x.Von!.Value].Ts), bis = papiere.Max(x => x.P.Kerzen[^1].Ts), ohne = werte.Count - papiere.Length, fassung = KiTraining.SchaetzungVon(papiere[0].P.Symbol),
            abschnitte = Text(d, "zeit") == "2monate" ? KiAbschnitte(s, [.. papiere.Select(x => x.P)], regel, start, ende) : null,
            regeln = KiRegeln.Select((r, nr) => new { r.Id, r.Name, r.Text, r.Ki, alle = Schnitt(nr, null), fremd = Schnitt(nr, true) }).ToArray(),
            zeilen = zeilen.Select(x => (x.P, x.Halten, L: x.Laeufe[gewaehlt])).Select(x => new
            {
                s = x.P.Symbol, n = x.P.Name, fremd = x.P.Fremd, ertrag = Math.Round(x.L.Ki.Ertrag, 2), halten = Math.Round(x.Halten.Ertrag, 2), gleich = Math.Round(x.L.Gleich.Ertrag, 2),
                rueck = Math.Round(x.L.Ki.Rueckschlag, 1), haltenRueck = Math.Round(x.Halten.Rueckschlag, 1), imMarkt = Math.Round(x.L.Ki.ImMarkt * 100), handel = x.L.Ki.Handel,
                jetzt = KiJetzt(x.P, regel), lage = Math.Round(x.P.Schaetzung[^2], 2),
            }).ToArray(),
        };
    }

    /// <summary>Eine Aktie der Rangliste mit Kursbild und jedem Kauf und Verkauf.</summary>
    public async Task<object> KiMarathonBildAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var (ab, regel, start) = KiMarathonLesen(d);
        var krypto = Text(d, "liste") is { } l && l != "alle" && (l == "krypto" || IndexLesen(l).Werte.All(w => KiKrypto.IstKrypto(w.Symbol)));
        if (double.IsNaN(ab)) ab = KiEnde(krypto).AddMonths(-2).ToUnixTimeSeconds();
        if (KiPapierVon(Text(d, "symbol") ?? "") is not { } p || KiBeginn(p, ab) is not { } von) throw new BoersenFehler("Für diese Aktie und diese Zeit hat die KI keine Schätzung");
        var buch = new BoersenHandelsBuch();
        var ki = KiSpielen(s, p, von, regel, start, buch: buch);
        return new { ertrag = ki.Ertrag, halten = KiSpielen(s, p, von, "", start, 1).Ertrag, ki.Handel, ki.Gebuehren, ende = start * (1 + ki.Ertrag / 100), diagramm = buch.Zeigen([(p.Symbol, p.Name, p.Kerzen)], von, von) };
    }
}
