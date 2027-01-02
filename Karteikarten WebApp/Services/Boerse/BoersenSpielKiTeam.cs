using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Geld aus dem Spiel, das das KI-Team verwaltet. Gespeichert werden nur die Buchungen, der Wert wird nach jedem Börsentag aus Kursen und Entscheidungen neu gerechnet (BoersenKiTeam.cs).</summary>
public sealed class KiTeamDepot
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Die Aktien zur Zeit der ersten Einzahlung; leer = alle, die das Team kennt.</summary>
    public List<string> Symbole { get; set; } = [];
    /// <summary>„fest“ oder „lernend“ (<see cref="BoersenKiTeam.Teams"/>).</summary>
    public string Team { get; set; } = "fest";
    /// <summary>Je Region der Teil jeder Einzahlung. Wird bei der ersten Einzahlung festgelegt.</summary>
    public Dictionary<string, double> Teile { get; set; } = [];
    public double Erstellt { get; set; }
    public List<KiTeamBuchung> Buchungen { get; set; } = [];
    /// <summary>Wert samt Geld, das noch auf den nächsten Börsenschluss wartet.</summary>
    public double Wert { get; set; }
    /// <summary>Gewinn nach Gebühren, auch der schon ausgezahlte.</summary>
    public double Gewinn { get; set; }
    public double GewinnHalten { get; set; }
    public bool Beendet { get; set; }
}

public sealed class KiTeamBuchung
{
    public double Ts { get; set; }
    /// <summary>Gehandelt wird am ersten Börsentag nach diesem Tag (Tage seit 1970).</summary>
    public int Tag { get; set; }
    /// <summary>Einzahlung über 0. Bei einer Auszahlung 0, der Betrag steht dann in <see cref="Ausgezahlt"/>.</summary>
    public double Betrag { get; set; }
    public double Anteil { get; set; }
    public double? Ausgezahlt { get; set; }
}

public sealed partial class BoersenSpiel
{
    private const int KiDepotsHoechstens = 10;
    private DateTime _kiTeamStand;

    private static double KiTeamWert(BoersenStand s) => s.KiDepots.Where(d => !d.Beendet).Sum(d => d.Wert);

    /// <summary>Wie ein echter Fonds: Gehandelt wird zu einem Schlusskurs, den beim Buchen noch niemand kennt. Ab 15 Uhr Weltzeit zählt deshalb erst der nächste Tag.</summary>
    private static int KiBuchungstag() => (int)Math.Floor(BoersenKurse.Jetzt() / 86400) - (DateTime.UtcNow.Hour >= 15 ? 0 : 1);

    private static (BoersenKiTeam.Region R, int[] Wahl, double Teil)[] KiRegionen(KiTeamDepot d)
    {
        var menge = d.Symbole.Count > 0 ? d.Symbole.ToHashSet() : null;
        return [.. BoersenKiTeam.Regionen().Where(r => d.Teile.GetValueOrDefault(r.Name) > 0)
            .Select(r => (r, r.Symbole.Select((s, j) => (s, j)).Where(x => menge is null || menge.Contains(x.s)).Select(x => x.j).ToArray(), d.Teile[r.Name]))];
    }

    private static BoersenKiTeam.Lauf[] KiRechnen(KiTeamDepot d) =>
        [.. KiRegionen(d).Select(x => BoersenKiTeam.Fuehren(x.R, x.Wahl, d.Team, [.. d.Buchungen.Select(b => new BoersenKiTeam.Buchung(b.Tag, b.Betrag * x.Teil, b.Anteil))]))];

    /// <summary>Wert und Gewinn neu rechnen. Zurück: was jetzt fertig ausgezahlt ist und aufs Guthaben gehört.</summary>
    private static double KiAuffrischen(KiTeamDepot d, BoersenKiTeam.Lauf[] l)
    {
        double wert = l.Sum(x => x.Wert), frei = 0;
        for (var i = 0; i < d.Buchungen.Count; i++)
        {
            var b = d.Buchungen[i];
            if (b.Betrag > 0) wert += l.Where(x => x.Ausgefuehrt[i].Tag == 0).Sum(x => b.Betrag * d.Teile[x.Region.Name]);
            else if (b.Ausgezahlt is null)
            {
                if (l.All(x => x.Ausgefuehrt[i].Tag > 0)) { b.Ausgezahlt = Math.Round(l.Sum(x => x.Ausgefuehrt[i].Betrag), 2); frei += b.Ausgezahlt.Value; if (b.Anteil >= 1) d.Beendet = true; }
                else wert += l.Sum(x => x.Ausgefuehrt[i].Betrag);   // die eine Region ist verkauft, die andere noch nicht: Das Geld gehört solange noch zum Depot
            }
        }
        d.Wert = d.Beendet ? 0 : Math.Round(wert, 2);
        d.Gewinn = Math.Round(d.Wert + d.Buchungen.Sum(b => (b.Ausgezahlt ?? 0) - b.Betrag), 2);
        d.GewinnHalten = Math.Round(BoersenKiTeam.Zusammen(l) is { Count: > 0 } k ? k[^1][2] : 0, 2);
        return frei;
    }

    /// <summary>Vom Motor: Gibt es neue Kurse, rechnet jedes Depot nach und Auszahlungen kommen aufs Guthaben.</summary>
    private async Task KiTeamNachrechnenAsync()
    {
        if (!BoersenKiTeam.Bereit || BoersenKiTeam.Stand is var stand && stand == _kiTeamStand) return;
        foreach (var (nutzer, e) in _cache)
        {
            (string, long)? auftrag = null;
            List<(string Name, double Betrag)> fertig = [];
            lock (e)
            {
                if (e.Stand is not { } s || e.Geloescht || !s.KiDepots.Any(d => !d.Beendet)) continue;
                foreach (var d in s.KiDepots.Where(d => !d.Beendet))
                    if (KiAuffrischen(d, KiRechnen(d)) is > 0 and var frei) { s.Cash += frei; fertig.Add((d.Name, frei)); }
                auftrag = Vormerken(e);
            }
            if (auftrag is { } a) await SchreibenAsync(nutzer, e, a);
            foreach (var (name, betrag) in fertig) BoersenNachrichten.Senden(nutzer, "KI-Team: Auszahlung ist da", $"{Fmt(betrag)} aus „{name}“ sind auf deinem Guthaben.", "ok", "kiteam");
        }
        _kiTeamStand = stand;
    }

    public async Task<object> KiTeamEinzahlenAsync(string nutzer, JsonObject d)
    {
        var (e, _) = await SpielAsync(nutzer);
        var betrag = Math.Round(Pflicht(d["betrag"], "Betrag"), 2);
        if (betrag < 10) throw new BoersenFehler("Mindestens 10");
        if (betrag > 1e12) throw new BoersenFehler("Betrag ist zu groß");
        var tag = KiBuchungstag();
        KiTeamDepot? neu = null;
        if (Text(d, "depot") is not { Length: > 0 } id)
        {
            id = "";
            var team = Text(d, "team") is "lernend" ? "lernend" : "fest";
            var liste = Text(d, "liste") is { Length: > 0 } x ? x : "alle";
            var (name, werte) = liste == "alle" ? ("Alle Aktien", []) : IndexLesen(liste);
            var teile = BoersenKiTeam.Aufteilen(liste == "alle" ? null : werte.Select(w => w.Symbol), int.MaxValue, team);
            neu = new KiTeamDepot
            {
                Id = Guid.NewGuid().ToString("N")[..10], Name = name, Team = team, Symbole = [.. werte.Select(w => w.Symbol)], Erstellt = BoersenKurse.Jetzt(), Teile = teile.ToDictionary(y => y.R.Name, y => y.Teil),
            };
        }
        (string, long) auftrag;
        lock (e)
        {
            var s = e.Stand!;
            var frei = s.Cash - ReserviertesGeld(s);
            if (betrag > frei + 0.005)
            {
                if (Wahr(d, "auffuellen") != true) throw new BoersenFehler($"Dein freies Guthaben reicht nicht: {Fmt(frei)} {s.Settings.Currency}. Setz den Haken bei „Fehlendes Geld neu einzahlen“, dann geht jeder Betrag.");
                var fehlt = Math.Round(betrag - Math.Max(frei, 0), 2);
                s.Cash += fehlt;
                s.Deposits.Add(new BoersenEinzahlung { Ts = BoersenKurse.Jetzt(), Amount = fehlt, Note = "Einzahlung für das KI-Team" });
            }
            var depot = neu ?? s.KiDepots.FirstOrDefault(x => x.Id == id && !x.Beendet) ?? throw new BoersenFehler("Dieses KI-Depot gibt es nicht mehr");
            if (depot.Buchungen.Any(b => b.Anteil >= 1)) throw new BoersenFehler("Dieses KI-Depot wird gerade aufgelöst");
            if (depot.Buchungen.Count >= 500) throw new BoersenFehler("Dieses KI-Depot hat zu viele Buchungen. Leg ein neues an.");
            if (neu is not null)
            {
                if (s.KiDepots.Count(x => !x.Beendet) >= KiDepotsHoechstens) throw new BoersenFehler($"Höchstens {KiDepotsHoechstens} KI-Depots zur gleichen Zeit");
                s.KiDepots.Add(neu);
            }
            s.Cash -= betrag;
            depot.Buchungen.Add(new KiTeamBuchung { Ts = BoersenKurse.Jetzt(), Tag = tag, Betrag = betrag });
            KiAuffrischen(depot, KiRechnen(depot));
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        try { await SchnappschussAsync(nutzer, e, erzwingen: true); } catch (KursdienstPause) { }
        return await KiTeamDepotsAsync(nutzer);
    }

    /// <summary>Ein Teil (betrag) oder alles. Verkauft wird zum nächsten Schlusskurs, deshalb ist der Betrag nur ungefähr.</summary>
    public async Task<object> KiTeamAuszahlenAsync(string nutzer, JsonObject d)
    {
        var (e, _) = await SpielAsync(nutzer);
        var alles = Wahr(d, "alles") == true;
        var betrag = alles ? 0 : Pflicht(d["betrag"], "Betrag");
        (string, long) auftrag;
        lock (e)
        {
            var s = e.Stand!;
            var depot = s.KiDepots.FirstOrDefault(x => x.Id == Text(d, "depot") && !x.Beendet) ?? throw new BoersenFehler("Dieses KI-Depot gibt es nicht mehr");
            if (depot.Buchungen.Any(b => b.Betrag == 0 && b.Ausgezahlt is null)) throw new BoersenFehler("Hier läuft schon eine Auszahlung. Sie ist nach dem nächsten Börsentag fertig.");
            var l = KiRechnen(depot);
            if (alles && l.All(x => x.TageDabei == 0))
            {
                // Noch nichts gekauft: Das Geld kommt sofort und ohne Gebühr zurück.
                s.Cash += depot.Buchungen.Sum(b => b.Betrag);
                s.KiDepots.Remove(depot);
            }
            else
            {
                if (!alles && betrag > depot.Wert * .99) throw new BoersenFehler($"In diesem KI-Depot sind {Fmt(depot.Wert)}. Für den ganzen Betrag nimm „Alles auszahlen“.");
                depot.Buchungen.Add(new KiTeamBuchung { Ts = BoersenKurse.Jetzt(), Tag = KiBuchungstag(), Anteil = alles ? 1 : betrag / depot.Wert / (1 - BoersenKiTeam.Kosten) });
            }
            auftrag = Vormerken(e);
        }
        await SchreibenAsync(nutzer, e, auftrag);
        try { await SchnappschussAsync(nutzer, e, erzwingen: true); } catch (KursdienstPause) { }
        return await KiTeamDepotsAsync(nutzer);
    }

    public async Task<object> KiTeamDepotsAsync(string nutzer)
    {
        var e = await EintragAsync(nutzer);
        KiTeamDepot[] depots;
        double frei;
        string waehrung;
        lock (e)
        {
            if (e.Stand is not { } s) return new { spiel = false };
            depots = System.Text.Json.JsonSerializer.Deserialize<KiTeamDepot[]>(System.Text.Json.JsonSerializer.Serialize(s.KiDepots))!;
            (frei, waehrung) = (s.Cash - ReserviertesGeld(s), s.Settings.Currency);
        }
        return new
        {
            spiel = true, frei, waehrung, bereit = BoersenKiTeam.Bereit, verlauf = BoersenKiTeam.VerlaufDa,
            depots = !BoersenKiTeam.Bereit ? [] : depots.OrderBy(d => d.Beendet).ThenByDescending(d => d.Erstellt).Take(20).Select(d =>
            {
                var l = KiRechnen(d);
                return (object)new
                {
                    d.Id, d.Name, d.Team, d.Erstellt, d.Wert, d.Gewinn, d.GewinnHalten, d.Beendet, eingezahlt = d.Buchungen.Sum(b => b.Betrag), gebuehren = l.Sum(x => x.Gebuehren), tage = l.Max(x => x.TageDabei),
                    zahl = d.Symbole.Count, wartet = d.Buchungen.Where((b, i) => l.Any(x => x.Ausgefuehrt[i].Tag == 0)).Sum(b => b.Betrag), auszahlung = d.Buchungen.Any(b => b.Betrag == 0 && b.Ausgezahlt is null),
                    kurve = BoersenKiTeam.Zusammen(l).Select(k => new[] { k[0], Math.Round(k[1], 2), Math.Round(k[2], 2) }),
                    buchungen = d.Buchungen.AsEnumerable().Reverse().Take(30).Select(b => new { b.Ts, b.Betrag, b.Ausgezahlt, b.Anteil }),
                    aktien = l.SelectMany(x => x.Wahl.Select((j, i) => new { s = x.Region.Symbole[j], n = BoersenKiTeam.NameVon(x.Region.Symbole[j]), g = Math.Round(x.Geld[i], 2), w = Math.Round(x.Wunsch[i], 2), p = x.Einstand[i] > 1e-9 ? Math.Round((x.Geld[i] / x.Einstand[i] - 1) * 100, 1) : (double?)null }))
                        .Where(x => x.g > 0).OrderByDescending(x => x.g).Take(30),
                };
            }).ToArray(),
        };
    }

    /// <summary>„Auf Zeitspanne prüfen“: dasselbe Team in alten Jahren. Jede Woche entschieden dort Netze, die nur ältere Kurse kannten.</summary>
    public async Task<object> KiTeamPruefenAsync(string nutzer, JsonObject d)
    {
        await SpielAsync(nutzer);
        if (!BoersenKiTeam.VerlaufDa) throw new BoersenFehler("Die alten Jahre werden gerade noch vorbereitet. Versuch es in einer halben Stunde noch einmal.");
        static int TagLesen(string? t, string name) => DateOnly.TryParseExact(t, "yyyy-MM-dd", out var x) ? x.DayNumber - new DateOnly(1970, 1, 1).DayNumber : throw new BoersenFehler($"{name}: Datum fehlt");
        var (von, bis) = (TagLesen(Text(d, "von"), "Von"), TagLesen(Text(d, "bis"), "Bis"));
        if (von < 10957) throw new BoersenFehler("Die Prüfung geht frühestens ab dem 1. Januar 2000");
        if (bis - von < 60) throw new BoersenFehler("Nimm mindestens zwei Monate, kürzer ist es reiner Zufall");
        var start = Zahl(d["start"], "Startgeld", pflicht: false) ?? 10000;
        if (start is < 100 or > 1e12) throw new BoersenFehler("Startgeld: mindestens 100");
        var liste = Text(d, "liste") is { Length: > 0 } y ? y : "alle";
        var (listenName, werte) = liste == "alle" ? ("Alle Aktien", []) : IndexLesen(liste);
        var teile = BoersenKiTeam.Aufteilen(liste == "alle" ? null : werte.Select(w => w.Symbol), von + 7, "fest");
        return await Task.Run(() =>
        {
            BoersenKiTeam.Lauf[] Rechnen(bool gleich) => [.. teile.AsParallel().AsOrdered().Select(x =>
            {
                // Erste Entscheidung im Zeitraum, gekauft wird am Handelstag danach
                var b = x.R.Beschluesse["fest"];
                var i = b.FindIndex(z => z.Tag >= von);
                return i < 0 ? null : BoersenKiTeam.Fuehren(x.R, x.Wahl, "fest", [new(b[i].Tag, start * x.Teil)], bis, gleich);
            }).OfType<BoersenKiTeam.Lauf>().Where(x => x.TageDabei > 0)];
            var (l, ohneKi) = (Rechnen(false), Rechnen(true));
            var k = BoersenKiTeam.Zusammen(l).Zip(BoersenKiTeam.Zusammen(ohneKi), (x, y) => (Tag: (int)x[0], Ki: start + x[1], Halten: start + x[2], Gleich: start + y[1])).ToList();
            if (k.Count < 30) throw new BoersenFehler("In diesem Zeitraum gibt es zu wenige Börsentage");
            k.Insert(0, (k[0].Tag - 1, start, start, start));
            static double Tief(IEnumerable<double> x) { double hoch = 0, t = 0; foreach (var v in x) { hoch = Math.Max(hoch, v); t = Math.Max(t, 1 - v / hoch); } return Math.Round(t * 100, 1); }
            static double Plus(double a, double b) => Math.Round((b / a - 1) * 100, 2);
            object Zeile(int a, int b) => new { ab = k[a].Tag, bis = k[b].Tag, ki = Plus(k[a].Ki, k[b].Ki), halten = Plus(k[a].Halten, k[b].Halten), gleich = Plus(k[a].Gleich, k[b].Gleich) };
            // Vorsprung je zwei Monate mit dem doppelten Fehler aus den Abschnitten
            object Vorsprung(Func<(int Tag, double Ki, double Halten, double Gleich), double> gegen)
            {
                var v = Enumerable.Range(0, (k.Count - 1) / 42).Select(i => (A: k[i * 42], B: k[i * 42 + 42])).Select(x => Plus(x.A.Ki, x.B.Ki) - Plus(gegen(x.A), gegen(x.B))).ToArray();
                var mitte = v.Length > 0 ? v.Average() : 0;
                return new { mitte = Math.Round(mitte, 2), unsicher = v.Length < 3 ? (double?)null : Math.Round(2 * Math.Sqrt(v.Sum(x => (x - mitte) * (x - mitte)) / (v.Length - 1) / v.Length), 2), vorn = v.Count(x => x > 0), zahl = v.Length };
            }
            int Jahr(int i) => DateTime.UnixEpoch.AddDays(k[i].Tag).Year;
            var jahre = new List<object>();
            for (int a = 0, i = 1; i < k.Count; i++) if (i == k.Count - 1 || Jahr(i + 1) != Jahr(i)) { jahre.Add(Zeile(a, i)); a = i; }
            var aktien = l.SelectMany(x => x.Wahl.Select((j, i) => new
            {
                s = x.Region.Symbole[j], n = BoersenKiTeam.NameVon(x.Region.Symbole[j]), kurs = Math.Round((x.Kurs[i] - 1) * 100, 1), ki = Math.Round(x.Gewinn[i], 2), halten = Math.Round(x.GewinnHalten[i], 2),
                viel = Math.Round(x.Ueber[i] * 100 / x.TageDabei), dabei = x.GewinnHalten[i] != 0,
            })).Where(x => x.dabei || x.ki != 0).ToArray();
            (string Name, double Von, double Bis)[] arten = [("Stark gefallen, über 20 %", -101, -20), ("Etwas gefallen", -20, 0), ("Etwas gestiegen, bis 20 %", 0, 20), ("Stark gestiegen, über 20 %", 20, double.MaxValue)];
            var schritt = Math.Max(1, k.Count / 600.0);
            return (object)new
            {
                liste = listenName, start, von = k[0].Tag, bis = k[^1].Tag, zahl = aktien.Count(x => x.dabei), ki = Math.Round(k[^1].Ki, 2), halten = Math.Round(k[^1].Halten, 2), tief = Tief(k.Select(x => x.Ki)), tiefHalten = Tief(k.Select(x => x.Halten)),
                gebuehren = Math.Round(l.Sum(x => x.Gebuehren), 2), handel = l.Sum(x => x.Handel), jahre,
                gleich = Math.Round(k[^1].Gleich, 2), tiefGleich = Tief(k.Select(x => x.Gleich)), gegenHalten = Vorsprung(x => x.Halten), gegenGleich = Vorsprung(x => x.Gleich),
                kurve = Enumerable.Range(0, (int)(k.Count / schritt)).Select(i => k[(int)(i * schritt)]).Append(k[^1]).Select(x => new[] { x.Tag, Math.Round(x.Ki, 2), Math.Round(x.Halten, 2), Math.Round(x.Gleich, 2) }),
                gruppen = arten.Select(a => (a.Name, L: aktien.Where(x => x.dabei && x.kurs >= a.Von && x.kurs < a.Bis).ToArray())).Append((Name: "Erst später dazugekommen", L: aktien.Where(x => !x.dabei).ToArray())).Where(a => a.L.Length > 0).Select(a => new { name = a.Name, zahl = a.L.Length, ki = Math.Round(a.L.Sum(x => x.ki), 2), halten = Math.Round(a.L.Sum(x => x.halten), 2), viel = a.L.Length > 0 ? Math.Round(a.L.Average(x => x.viel)) : 0, plus = a.L.Count(x => x.ki > 0) }),
                aktien,
            };
        });
    }

    /// <summary>Der Stand in wenigen Sätzen für das Sprachmodell. Nennt die Frage eine Aktie, steht sie dabei.</summary>
    public async Task<string> KiTeamFuerGemmaAsync(string nutzer, string frage)
    {
        if (!BoersenKiTeam.Bereit || KiTraining.Lesen("team/anzeige.json") is not JsonObject a) return "";
        static double Z(JsonNode? n) => n?.GetValue<double>() ?? 0;
        static string Tag(double t) => DateTime.UnixEpoch.AddDays(t).ToString("dd.MM.yyyy");
        var t = new System.Text.StringBuilder();
        var tage = (a["kurve"] as JsonArray)?.Count - 1 ?? 0;
        t.AppendLine($"Muster-Depot seit {Tag(Z(a["kurve"]?[0]?[0]))}, gestartet mit 10.000 €: Team {Fmt(Z(a["wert"]))} €, nur halten {Fmt(Z(a["halten"]))} €, Gebühren {Fmt(Z(a["kosten"]))} €, {tage} Börsentage. {(tage < 120 ? "Unter 120 Börsentagen ist jeder Unterschied Zufall." : "")}");
        foreach (var r in (a["regionen"] as JsonArray ?? []).OfType<JsonObject>())
            t.AppendLine($"{((string?)r["region"] == "US" ? "USA" : "Europa")}: letzte Entscheidung nach dem Kurs vom {Tag(Z(r["beschluss"]))}, {(r["offen"]?.GetValue<bool>() == true ? "wird zum nächsten Börsenschluss gehandelt" : $"neue Entscheidung in {Z(r["noch"])} Börsentagen")}.");
        static string Aktie(JsonObject x) => $"{(string?)x["n"]} das {Fmt(x["w"]!.GetValue<double>(), 1)}-Fache{(x["p"] is { } p ? $" (seit Kauf {Fmt(p.GetValue<double>(), 1)} %)" : "")}";
        var aktien = (a["aktien"] as JsonArray ?? []).OfType<JsonObject>().ToArray();
        t.AppendLine("Die Lieblinge (Vielfaches des üblichen Betrags): " + string.Join("; ", aktien.OrderByDescending(x => Z(x["w"])).Take(8).Select(Aktie)));
        t.AppendLine("Am wenigsten Geld: " + string.Join("; ", aktien.Where(x => Z(x["w"]) > 0).OrderBy(x => Z(x["w"])).Take(5).Select(Aktie)));
        var worte = frage.Split([' ', ',', '.', '?', '!', '"', '„', '“'], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 4).ToArray();
        var genannt = aktien.Where(x => ((string?)x["n"] ?? "").Split(' ', ',') is var n && worte.Any(w => n[0].Equals(w, StringComparison.OrdinalIgnoreCase)) || worte.Any(w => w.Equals((string?)x["s"], StringComparison.OrdinalIgnoreCase))).Take(5).ToArray();
        if (genannt.Length > 0) t.AppendLine("In der Frage genannt: " + string.Join("; ", genannt.Select(Aktie)));
        foreach (var w in (a["wechsel"] as JsonArray ?? []).OfType<JsonObject>())
            t.AppendLine($"Zuletzt umgeschichtet am {Tag(Z(w["tag"]))}: gekauft {string.Join(", ", (w["kauf"] as JsonArray ?? []).Take(5).Select(x => (string?)x?["n"]))}; verkauft {string.Join(", ", (w["verkauf"] as JsonArray ?? []).Take(5).Select(x => (string?)x?["n"]))}.");
        if (a["lernend"] is JsonObject le) t.AppendLine($"Lernendes Team: {Fmt(Z(le["wert"]))} €, {(KiTraining.Lesen("team/lernen.json") as JsonArray)?.Count ?? 0} Netze neu gelernt.");
        var e = await EintragAsync(nutzer);
        lock (e)
        {
            var depots = e.Stand?.KiDepots.Where(d => !d.Beendet).ToArray() ?? [];
            t.AppendLine(depots.Length == 0 ? "Der Nutzer hat dem Team noch kein eigenes Geld gegeben." : "Eigenes Geld des Nutzers beim Team:");
            foreach (var d in depots)
                t.AppendLine($"- „{d.Name}“, {(d.Team == "lernend" ? "lernendes" : "festes")} Team: eingezahlt {Fmt(d.Buchungen.Sum(b => b.Betrag))}, Wert {Fmt(d.Wert)}, Gewinn {Fmt(d.Gewinn)}, nur halten {Fmt(d.GewinnHalten)} {e.Stand!.Settings.Currency}.");
        }
        return t.ToString();
    }
}
