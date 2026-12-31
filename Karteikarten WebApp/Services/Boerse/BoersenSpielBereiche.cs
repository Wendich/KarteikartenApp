using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Ein Kursbereich zwischen zwei Linien, in der Währung des Wertpapiers. Art: siehe <see cref="BoersenSpiel.BereichArten"/></summary>
public sealed record BoersenBereich(double Unten, double Oben, string Art);

/// <summary>Eine Karte im Reiter „Kursbereiche“: ein Wertpapier mit seinen Bereichen.</summary>
public sealed class BoersenBereichKarte
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Wann die Bereiche zuletzt festgelegt wurden. Jede Änderung setzt das neu: Sonst zählten Tage mit, deren Kurse beim Zeichnen schon bekannt waren.</summary>
    public double Seit { get; set; }
    public List<BoersenBereich> Bereiche { get; set; } = [];
}

// Reiter „Kursbereiche“ (kursbereiche.js, Wunsch vom 31.12.2026): Der Nutzer legt am Kurs einer Aktie oder Münze Bereiche mit Ober- und Untergrenze fest und sagt je Bereich, was dort geschehen soll.
// Fertige Wertpapiere werden zu Karten und liegen je nach Ertrag auf einem von vier Stapeln. Es wird nur gerechnet, nie eine Order angelegt.
//
// Entschieden wird am Tagesschluss, gehandelt zur Eröffnung am nächsten Handelstag. So benutzt die Rechnung keinen Kurs, den man zum Zeitpunkt des Handels noch nicht kannte.
// Die Linien selbst zeichnet der Nutzer aber mit Blick auf den Verlauf, der Ertrag im Rückblick ist also zu schön. Deshalb gibt es daneben „seit dem Zuordnen“.
public sealed partial class BoersenSpiel
{
    private const int MaxBereiche = 12, MaxBereichKarten = 60, BereichTageMax = 1826;
    private const double BereichStart = 10000, BereichSchritt = 1000;
    /// <summary>kaufen = alles freie Geld, schritte = je Tag ein Zehntel des Startgelds, halten = nichts tun, haelfte = beim Eintritt einmal die Hälfte verkaufen, verkaufen = alles</summary>
    public static readonly string[] BereichArten = ["kaufen", "schritte", "halten", "haelfte", "verkaufen"];

    internal sealed record BereichErgebnis(double Von, double Bis, double Ertrag, double Halten, double Rueckgang, double ImMarkt, int Kaeufe, int Verkaeufe, List<double[]> Handel);

    /// <param name="ab">Erste Kerze, deren Schluss eine Entscheidung auslöst</param>
    /// <returns>null, solange danach noch kein Handelstag begonnen hat</returns>
    internal static BereichErgebnis? BereicheRechnen(IReadOnlyList<Kerze> k, int ab, IReadOnlyList<BoersenBereich> bereiche, Func<double, double> gebuehr)
    {
        if (ab < 0 || ab + 1 >= k.Count) return null;
        static double Auf(Kerze x) => x.Open > 0 ? x.Open : x.Close;
        double geld = BereichStart, stueck = 0, spitze = BereichStart, rueckgang = 0;
        int vorher = -1, drin = 0, kaeufe = 0, verkaeufe = 0;
        var handel = new List<double[]>();
        for (var i = ab + 1; i < k.Count; i++)
        {
            var schluss = k[i - 1].Close;
            var hier = -1;
            for (var b = 0; b < bereiche.Count && hier < 0; b++) if (schluss >= bereiche[b].Unten && schluss < bereiche[b].Oben) hier = b;
            var art = hier < 0 ? "halten" : bereiche[hier].Art;
            var kurs = Auf(k[i]);
            if (art is "kaufen" or "schritte" && geld >= 1)
            {
                var einsatz = art == "kaufen" ? geld : Math.Min(geld, BereichSchritt);
                if (einsatz - gebuehr(einsatz) is > 0 and var netto)
                {
                    stueck += netto / kurs; geld -= einsatz; kaeufe++;
                    handel.Add([k[i].Ts, kurs, 1]);
                }
            }
            else if (stueck > 0 && (art == "verkaufen" || art == "haelfte" && hier != vorher))
            {
                var menge = art == "verkaufen" ? stueck : stueck / 2;
                var brutto = menge * kurs;
                // Eine Gebühr über dem Erlös würde Geld aus dem Nichts abziehen; dann lohnt der Verkauf nicht.
                if (brutto - gebuehr(brutto) is > 0 and var erloes)
                {
                    geld += erloes; stueck = art == "verkaufen" ? 0 : stueck - menge; verkaeufe++;
                    handel.Add([k[i].Ts, kurs, 0]);
                }
            }
            vorher = hier;
            if (stueck > 0) drin++;
            var wert = geld + stueck * k[i].Close;
            spitze = Math.Max(spitze, wert);
            rueckgang = Math.Max(rueckgang, 1 - wert / spitze);
        }
        var halten = Math.Max(0, BereichStart - gebuehr(BereichStart)) / Auf(k[ab + 1]) * k[^1].Close;
        return new(k[ab + 1].Ts, k[^1].Ts, ((geld + stueck * k[^1].Close) / BereichStart - 1) * 100, (halten / BereichStart - 1) * 100, rueckgang * 100, 100.0 * drin / (k.Count - ab - 1), kaeufe, verkaeufe, handel);
    }

    /// <summary>Die Kerze, mit der ein Rückblick über so viele Tage beginnt</summary>
    private static int BereichAb(List<Kerze> k, double ts) => Math.Max(0, k.FindIndex(x => x.Ts >= ts));

    private static async Task<(List<Kerze> Kerzen, BoersenMeta Meta)> BereichKurseAsync(string symbol)
    {
        // Ganze Tage, damit alle Abfragen eines Tages denselben Eintrag im Zwischenspeicher treffen
        var morgen = Math.Floor(BoersenKurse.Jetzt() / 86400) * 86400 + 86400;
        return await BoersenKurse.VerlaufAsync(symbol, morgen - (BereichTageMax + 1) * 86400.0, morgen, "1d", ttl: 1800);
    }

    /// <summary>Sortiert und geprüft: 1 bis 12 Bereiche, die sich nicht überschneiden</summary>
    private static List<BoersenBereich> BereicheLesen(JsonNode? n)
    {
        var l = (n as JsonArray ?? []).OfType<JsonObject>().Select(x => new BoersenBereich(Pflicht(x["unten"], "Untergrenze"), Pflicht(x["oben"], "Obergrenze"), Text(x, "art") ?? "")).OrderBy(x => x.Unten).ToList();
        if (l.Count == 0) throw new BoersenFehler("Lege zuerst mindestens einen Bereich fest");
        if (l.Count > MaxBereiche) throw new BoersenFehler($"Höchstens {MaxBereiche} Bereiche je Wertpapier");
        if (l.Any(x => !BereichArten.Contains(x.Art))) throw new BoersenFehler("Unbekanntes Kaufverhalten");
        if (l.Any(x => !double.IsFinite(x.Oben) || x.Oben <= x.Unten)) throw new BoersenFehler("Die Obergrenze muss über der Untergrenze liegen");
        for (var i = 1; i < l.Count; i++) if (l[i].Unten < l[i - 1].Oben * (1 - 1e-9)) throw new BoersenFehler("Zwei Bereiche überschneiden sich");
        return l;
    }

    /// <summary>Kurse der letzten fünf Jahre für das Bild, dazu die gespeicherte Karte, falls es eine gibt</summary>
    public async Task<object> BereichKursAsync(string nutzer, string? symbol)
    {
        var (e, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(symbol);
        var (k, meta) = await BereichKurseAsync(sym);
        if (k.Count < 2) throw new BoersenFehler("Für dieses Wertpapier gibt es keine Tageskurse");
        BoersenBereichKarte? karte;
        lock (e) karte = s.Bereiche.FirstOrDefault(x => x.Symbol == sym);
        return new { symbol = sym, name = meta.Name, currency = meta.Currency, punkte = k.Select(x => new[] { x.Ts, x.Close }), bereiche = karte?.Bereiche ?? [], seit = karte?.Seit };
    }

    public async Task<object> BereichProbeAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var bereiche = BereicheLesen(d["bereiche"]);
        var tage = Math.Clamp(Pflicht(d["tage"], "Zeitraum"), 30, BereichTageMax);
        var (k, _) = await BereichKurseAsync(sym);
        return BereicheRechnen(k, BereichAb(k, BoersenKurse.Jetzt() - tage * 86400), bereiche, x => Gebuehr(s, x)) ?? throw new BoersenFehler("Zu wenige Kurse für diesen Zeitraum");
    }

    public async Task<object> BereichSpeichernAsync(string nutzer, JsonObject d)
    {
        var (e, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var bereiche = BereicheLesen(d["bereiche"]);
        var (_, meta) = await BereichKurseAsync(sym);
        (string, long) auftrag;
        lock (e)
        {
            if (e.Stand != s) throw new BoersenFehler("Spiel wurde inzwischen neu gestartet");
            var karte = s.Bereiche.FirstOrDefault(x => x.Symbol == sym);
            if (karte is null)
            {
                if (s.Bereiche.Count >= MaxBereichKarten) throw new BoersenFehler($"Höchstens {MaxBereichKarten} Karten. Lösche zuerst eine alte.");
                s.Bereiche.Add(karte = new BoersenBereichKarte { Symbol = sym });
            }
            karte.Name = meta.Name;
            if (!karte.Bereiche.SequenceEqual(bereiche)) (karte.Bereiche, karte.Seit) = (bereiche, BoersenKurse.Jetzt());
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        return new { ok = true };
    }

    public async Task BereichLoeschenAsync(string nutzer, string? symbol)
    {
        var (e, s) = await SpielAsync(nutzer);
        (string, long) auftrag;
        lock (e)
        {
            if (s.Bereiche.RemoveAll(x => x.Symbol == symbol) == 0) throw new BoersenFehler("Karte nicht gefunden");
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
    }

    /// <summary>Alle Karten mit beiden Erträgen: letzte 12 Monate und seit dem Zuordnen. Dieselben 12 Monate für alle, sonst wären die Stapel nicht vergleichbar.</summary>
    public async Task<object> BereichKartenAsync(string nutzer)
    {
        var (e, s) = await SpielAsync(nutzer);
        BoersenBereichKarte[] karten;
        lock (e) karten = [.. s.Bereiche.Select(x => new BoersenBereichKarte { Symbol = x.Symbol, Name = x.Name, Seit = x.Seit, Bereiche = x.Bereiche })];
        using var platz = new SemaphoreSlim(4);
        var aus = await Task.WhenAll(karten.Select(async x =>
        {
            await platz.WaitAsync();
            try
            {
                var (k, meta) = await BereichKurseAsync(x.Symbol);
                var ab = BereichAb(k, BoersenKurse.Jetzt() - 365 * 86400.0);
                object? Kurz(BereichErgebnis? r) => r is null ? null : new { r.Von, r.Bis, r.Ertrag, r.Halten, r.Rueckgang, r.Kaeufe, r.Verkaeufe };
                var bild = k.Skip(ab).ToArray();
                var weite = Math.Max(1, bild.Length / 60);
                return (object)new
                {
                    x.Symbol, x.Name, x.Seit, x.Bereiche, meta.Currency, kurs = k.Count > 0 ? k[^1].Close : (double?)null,
                    jahr = Kurz(BereicheRechnen(k, ab, x.Bereiche, b => Gebuehr(s, b))), seitdem = Kurz(BereicheRechnen(k, k.FindLastIndex(y => y.Ts <= x.Seit), x.Bereiche, b => Gebuehr(s, b))),
                    bild = bild.Where((_, i) => i % weite == 0 || i == bild.Length - 1).Select(y => y.Close),
                };
            }
            // Eine Aktie ohne Kurse darf die anderen Karten nicht mitreißen.
            catch (Exception ex) when (ex is KursdienstPause or HttpRequestException or TaskCanceledException or ArgumentException or InvalidOperationException or System.Text.Json.JsonException)
            { return new { x.Symbol, x.Name, x.Seit, x.Bereiche, fehler = "Gerade keine Kurse" }; }
            finally { platz.Release(); }
        }));
        return new { karten = aus };
    }
}
