using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// „Bestand nach Risiko“ im Schnell-Training: die Rechnung für die Oberfläche (risiko.js) und der
// Schritt des laufenden Agenten. Die Regeln selbst und ihre Begründung stehen in BoersenRisiko.cs.
public sealed partial class BoersenSpiel
{
    /// <summary>Rechnet den Zielbestand aus und stellt ihn „nur halten“ gegenüber. Verändert nichts.</summary>
    public async Task<object> RisikoAsync(string nutzer, JsonObject d)
    {
        var (_, s) = await SpielAsync(nutzer);
        var sym = BoersenKurse.SymbolPruefen(Text(d, "symbol"));
        var topf = Pflicht(d["topf"], "Topf");
        if (topf is < 100 or > 1e9) throw new BoersenFehler("Der Topf muss mindestens 100 betragen");
        var einbruch = Pflicht(d["einbruch"], "Verkraftbarer Einbruch");
        if (einbruch is < 3 or > 80) throw new BoersenFehler("Der verkraftbare Einbruch muss zwischen 3 und 80 Prozent liegen");
        var jahre = Math.Clamp(Zahl(d["jahre"], "Zeitraum", pflicht: false) ?? 5, 1, 10);

        // Auf ganze Tage gerundet, damit der Zwischenspeicher greift. Immer elf Jahre: Die
        // Jahresprobe unten braucht so viel Geschichte wie möglich, egal welcher Zeitraum gewählt ist.
        var morgen = Math.Floor(BoersenKurse.Jetzt() / 86400) * 86400 + 86400;
        List<Kerze> kerzen;
        BoersenMeta meta;
        try { (kerzen, meta) = await BoersenKurse.VerlaufAsync(sym, morgen - 11 * 365.25 * 86400, morgen, "1d", ttl: 3600); }
        catch (ArgumentException ex) { throw new BoersenFehler(ex.Message); }
        kerzen = kerzen.Where(k => k.Close > 0).ToList();
        if (kerzen.Count < BoersenRisiko.Vorlauf + 120)
            throw new BoersenFehler("Für dieses Wertpapier gibt es noch zu wenig Kursgeschichte – nötig ist rund ein Jahr");

        var fx = await BoersenKurse.FxAsync(meta.Currency, s.Settings.Currency);
        double Geb(double x) => Gebuehr(s, x);
        var schwankung = BoersenRisiko.Schwankung(kerzen);
        var von = Math.Max(BoersenRisiko.Vorlauf, kerzen.FindIndex(k => k.Ts >= kerzen[^1].Ts - jahre * 365.25 * 86400));
        object Lauf(double? fest)
        {
            var l = BoersenRisiko.Spielen(kerzen, schwankung, von, kerzen.Count, topf, einbruch, Geb, fest);
            return new { ertrag = l.Ertrag, einbruch = l.Einbruch, handel = l.Handel, gebuehren = l.Gebuehren, investiert = l.Investiert };
        }

        // ── Jahresprobe: Wie oft wäre die Grenze gerissen, wäre man an irgendeinem Quartal eingestiegen? ──
        int proben = 0, gerissen = 0, haltenGerissen = 0;
        double schlimmster = 0, haltenSchlimmster = 0;
        for (var ab = kerzen[BoersenRisiko.Vorlauf].Ts; ab + 365 * 86400 <= kerzen[^1].Ts; ab += 91 * 86400)
        {
            var a = kerzen.FindIndex(k => k.Ts >= ab);
            var b = kerzen.FindIndex(k => k.Ts >= ab + 365 * 86400);
            if (b < 0) b = kerzen.Count;
            var r = BoersenRisiko.Spielen(kerzen, schwankung, a, b, topf, einbruch, Geb).Einbruch;
            var h = BoersenRisiko.Spielen(kerzen, schwankung, a, b, topf, einbruch, Geb, 1).Einbruch;
            proben++;
            if (r > einbruch) gerissen++;
            if (h > einbruch) haltenGerissen++;
            schlimmster = Math.Max(schlimmster, r);
            haltenSchlimmster = Math.Max(haltenSchlimmster, h);
        }

        var ziel = BoersenRisiko.Ziel(schwankung[^1], einbruch);
        var kauf = BoersenRisiko.Auftrag(topf, 0, ziel, Geb);
        var kurs = kerzen[^1].Close * fx;
        // „klein“: Die Gebühr fräße schon beim ersten Kauf mehr als 2 Prozent.
        var urteil = kauf <= 0 ? "klein"
            : proben >= 4 && gerissen > proben * 0.2 ? "vorsicht"
            : ziel >= 0.999 ? "halten" : "begrenzen";

        return new
        {
            symbol = sym, name = meta.Name, waehrung = s.Settings.Currency, topf, einbruch, urteil,
            von = kerzen[von].Ts, bis = kerzen[^1].Ts,
            schwankung = schwankung[^1] * 100, ziel = ziel * 100, betrag = ziel * topf, kurs,
            stueck = kauf > 0 ? AgentStueck(s, kauf, kurs, meta.Type ?? "") : 0,
            gebuehr = Geb(ziel * topf),
            risiko = Lauf(null), halten = Lauf(1), halb = Lauf(0.5),
            probe = new { anzahl = proben, gerissen, schlimmster, haltenGerissen, haltenSchlimmster },
        };
    }

    /// <summary>
    /// Was der Risiko-Agent jetzt täte. Schreibt die Größe der Order in <c>Amount</c> (Kauf) oder
    /// <c>VerkaufAnteil</c> (Verkauf) – von dort nehmen sie der Motor und der Vorschlag. Aufruf unter lock(e).
    /// </summary>
    private static (string Seite, string Grund, BoersenAgentRegel? Regel)? RisikoSchritt(
        BoersenStand s, BoersenAgent a, double kurs, List<Kerze>? kerzen, int index, string typ, double zeit)
    {
        if (kerzen is null || index < BoersenRisiko.Vorlauf || index >= kerzen.Count)
        {
            a.RisikoHinweis = kerzen is null ? "Tageskurse gerade nicht verfügbar" : "Zu wenig Kursgeschichte für die Schwankung";
            return null;
        }
        var w = s.Settings.Currency;
        var schwankung = BoersenRisiko.Schwankung(kerzen)[index];
        var ziel = BoersenRisiko.Ziel(schwankung, a.MaxEinbruch);
        a.SollAnteil = Math.Round(ziel * 100, 1);
        a.JahresSchwankung = Math.Round(schwankung * 100, 1);
        a.RisikoHinweis = null;

        var bestand = a.HeldQty * kurs;
        var topf = a.Topf + a.Realized - a.HeldCost + bestand;   // was der Topf heute wert ist
        var auftrag = BoersenRisiko.Auftrag(topf, bestand, ziel, x => Gebuehr(s, x));
        if (auftrag == 0)
        {
            if (bestand <= 0) a.RisikoHinweis = "Der Topf ist zu klein: Die Gebühr läge über 2 Prozent des Kaufs";
            return null;
        }
        if (zeit < a.RisikoRuheBis)
        {
            a.RisikoHinweis = "Vorschlag verworfen – der nächste kommt frühestens nach einer Woche";
            return null;
        }
        var ganze = !s.Settings.Fractional && typ != "CRYPTOCURRENCY";
        var lage = $"Schwankung {Fmt(schwankung * 100, 0)} % im Jahr → Zielbestand {Fmt(ziel * 100, 0)} % von {Fmt(topf)} {w}, "
            + $"gehalten werden {Fmt(topf > 0 ? bestand / topf * 100 : 0, 0)} %";
        if (auftrag < 0)
        {
            if (ganze && -auftrag < kurs)
            {
                a.RisikoHinweis = "Etwas zu viel Bestand, aber weniger als ein ganzes Stück";
                return null;
            }
            a.VerkaufAnteil = Math.Clamp(-auftrag / bestand * 100, 1, 100);
            return ("sell", $"{lage} → verringern", null);
        }
        // Abgerundet, damit der Betrag nie um einen halben Cent über dem freien Guthaben liegt
        var frei = Math.Max(0, s.Cash - ReserviertesGeld(s));
        var betrag = Math.Floor(Math.Min(auftrag, frei) * 100) / 100;
        if (betrag < 1 || Gebuehr(s, betrag) > betrag * (bestand > 0 ? .005 : .02))
        {
            a.RisikoHinweis = $"Zu wenig freies Guthaben: {Fmt(auftrag)} {w} nötig, {Fmt(frei)} {w} frei";
            return null;
        }
        if (AgentStueck(s, betrag, kurs, typ) <= 0)
        {
            a.RisikoHinweis = "Der Zielbestand reicht nicht für ein weiteres ganzes Stück";
            return null;
        }
        a.Amount = betrag;
        return ("buy", $"{lage} → aufstocken", null);
    }
}
