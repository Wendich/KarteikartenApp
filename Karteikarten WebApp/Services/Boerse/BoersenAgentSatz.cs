using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Übersetzt deutsche Sätze in Regeln des KI-Agenten – „wenn der Kurs aktuell über 5 Prozent plus
/// steht, verkaufen“ wird zu einer Regel, die der Motor Durchlauf für Durchlauf prüft.
///
/// Es ist bewusst kein Sprachmodell im Spiel: Der Satz wird nach festen Wörtern durchsucht, und
/// der Agent schreibt in <see cref="BoersenAgentRegel.Klartext"/> zurück, wie er ihn verstanden hat.
/// Der Nutzer liest gegen, bevor etwas gehandelt wird. Vier Dinge stehen in jedem Satz:
///
///   1. Was tun      – kaufen oder verkaufen
///   2. Woran messen – Einstand, Bezugskurs, letzter Kauf, Tagesveränderung, ein frei gewählter
///                     Zeitraum („in den letzten 3 Tagen“), Jahreshoch/-tief oder ein fester Kurs
///   3. Wohin        – über/plus oder unter/minus
///   4. Wie viel     – Prozent oder ein Kurs; beim Verkauf zusätzlich der Anteil („die Hälfte“),
///                     beim Kauf der Einsatz („für 200 Euro“) oder ein Anteil des eigenen
///                     Bestands („nachkaufen von 50 Prozent des Bestands“)
/// </summary>
public static partial class BoersenAgentSatz
{
    /// <summary>Höchstens so viele Sätze je Agent – mehr liest niemand mehr gegen.</summary>
    public const int MaxRegeln = 8;
    public const int MaxLaenge = 160;

    /// <summary>Sätze, die sicher gelesen werden – stehen auch so in der Oberfläche.</summary>
    public static readonly string[] Beispiele =
    [
        "Wenn der Kurs aktuell über 5 Prozent plus steht, verkaufen",
        "Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt",
        "Verkaufen, wenn der Kurs 10 Prozent unter dem Einstand liegt",
        "Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt",
        "Kaufen, wenn der Kurs 3 Prozent unter dem Bezugskurs liegt",
        "Wenn der Kurs heute 4 Prozent minus macht, kaufen",
        "Verkaufen, wenn der Kurs in den letzten 3 Tagen um 5 Prozent gestiegen ist",
        "Kaufen, wenn der Kurs in den letzten 2 Wochen um 10 Prozent gefallen ist",
        "Kaufen, wenn der Kurs in der letzten Stunde 2 Prozent verliert",
        "Die Hälfte verkaufen, wenn der Kurs 12 Prozent über dem Einstand liegt",
        "Für 200 Euro kaufen, wenn der Kurs 15 Prozent unter dem Jahreshoch liegt",
        "Nachkaufen von 50 Prozent des Bestands, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt",
        "Verkaufen, wenn der Kurs in den letzten 3 Stunden um 2 Prozent gestiegen ist",
        "Wenn im Zeitraum von 3 Stunden 2 Prozent plus, verkaufen",
        "Verkaufen, wenn der Kurs über 180 liegt",
        "Kaufen, wenn der Kurs unter 120 fällt",
        "Kaufen, wenn die Zuversicht über 60 Prozent liegt",
        "Verkaufen, wenn die Zuversicht unter 40 Prozent liegt",
    ];

    // ───────────────────────────── Wörterbuch ─────────────────────────────

    [GeneratedRegex(@"\b(verkauf\w*|abstoss\w*|aussteig\w*|glattstell\w*|raus)\b")]
    private static partial Regex Verkaufen();

    [GeneratedRegex(@"\b(kauf|kaufe|kaufen|kauft|kaufst|nachkauf\w*|zukauf\w*|einsteig\w*|aufstock\w*)\b")]
    private static partial Regex Kaufen();

    [GeneratedRegex(@"\b(ueber|oberhalb|hoeher|steigt|steigen|gestiegen|plus|zulegt|gewinn\w*|mehr als)\b|\+")]
    private static partial Regex Hoch();

    [GeneratedRegex(@"\b(unter|unterhalb|niedriger|tiefer|faellt|fallen|gefallen|minus|verliert|verlust\w*|einbricht|absackt|weniger als)\b|(?<!\w)-\s*\d")]
    private static partial Regex Tief();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(?:prozent|%)")]
    private static partial Regex Prozent();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)")]
    private static partial Regex IrgendeineZahl();

    [GeneratedRegex(@"\b(?:fuer|mit|einsatz(?:\s*von)?)\s*(\d+(?:[.,]\d+)?)\s*(?:euro|eur|dollar|usd|franken|chf|€|\$)?(?!\s*(?:prozent|%))")]
    private static partial Regex Einsatz();

    [GeneratedRegex(@"(\d+(?:[.,]\d+)?)\s*(?:prozent|%)\s*(?:des|vom|der)\s*(?:bestand\w*|position|stuecke|anteile)")]
    private static partial Regex AnteilProzent();

    /// <summary>
    /// „in den letzten 3 Tagen“, „seit 2 Wochen“, „innerhalb von 30 Minuten“, „in der letzten Stunde“,
    /// „im Zeitraum von drei Stunden“, „über einen Zeitraum von 2 Tagen“.
    /// </summary>
    [GeneratedRegex(@"\b(?:in|im|seit|binnen|innerhalb|waehrend|ueber)\b\s*(?:(?:einen|einem|eine|den|dem)\s+)?(?:zeitraum\s+)?(?:von\s+)?(?:den|der|dem|des|einer|einem|eine|ein)?\s*(?:letzten|letzte|vergangenen|vorigen)?\s*(\d+(?:[.,]\d+)?|einer|einem|eine|ein|zwei|drei|vier|fuenf|sechs|sieben|acht|neun|zehn|elf|zwoelf)?\s*(sekunden|sekunde|minuten|minute|stunden|stunde|tagen|tage|tag|wochen|woche|monaten|monate|monat|jahren|jahre|jahr)\b")]
    private static partial Regex Zeitfenster();

    /// <summary>Zahlwörter, wie sie in „in zwei Wochen“ vorkommen.</summary>
    private static readonly Dictionary<string, double> Zahlwoerter = new()
    {
        ["einer"] = 1, ["einem"] = 1, ["eine"] = 1, ["ein"] = 1, ["zwei"] = 2, ["drei"] = 3, ["vier"] = 4,
        ["fuenf"] = 5, ["sechs"] = 6, ["sieben"] = 7, ["acht"] = 8, ["neun"] = 9, ["zehn"] = 10,
        ["elf"] = 11, ["zwoelf"] = 12,
    };

    /// <summary>Wie viele Sekunden eine Einheit hat (Monat = 30 Tage, Jahr = 365 Tage).</summary>
    private static readonly Dictionary<string, double> Einheiten = new()
    {
        ["sekunde"] = 1, ["sekunden"] = 1, ["minute"] = 60, ["minuten"] = 60, ["stunde"] = 3600, ["stunden"] = 3600,
        ["tag"] = 86400, ["tage"] = 86400, ["tagen"] = 86400,
        ["woche"] = 604800, ["wochen"] = 604800, ["monat"] = 2592000, ["monate"] = 2592000, ["monaten"] = 2592000,
        ["jahr"] = 31536000, ["jahre"] = 31536000, ["jahren"] = 31536000,
    };

    /// <summary>Kürzester und längster Zeitraum, den der Kursdienst hergibt.</summary>
    public const double MinFenster = 300;
    public const double MaxFenster = 1095 * 86400.0;

    /// <summary>„3 Tagen“, „einer Stunde“ – für den Klartext und die Oberfläche.</summary>
    public static string FensterText(double sekunden)
    {
        (double teiler, string ein, string viele) = sekunden switch
        {
            < 3600 => (60, "einer Minute", "Minuten"),
            < 86400 => (3600, "einer Stunde", "Stunden"),
            < 604800 => (86400, "einem Tag", "Tagen"),
            < 2592000 when sekunden % 604800 == 0 => (604800, "einer Woche", "Wochen"),
            < 31536000 when sekunden % 2592000 == 0 => (2592000, "einem Monat", "Monaten"),
            < 31536000 => (86400, "einem Tag", "Tagen"),
            _ when sekunden % 31536000 == 0 => (31536000, "einem Jahr", "Jahren"),
            _ => (86400, "einem Tag", "Tagen"),
        };
        var n = sekunden / teiler;
        return Math.Abs(n - 1) < 1e-9 ? ein : $"{n.ToString("0.##", CultureInfo.GetCultureInfo("de-DE"))} {viele}";
    }

    /// <summary>
    /// Dasselbe als Zeitangabe mit Artikel: „den letzten 3 Stunden“, „der letzten Stunde“,
    /// „dem letzten Tag“ – damit im Klartext nicht „in den letzten einer Stunde“ steht.
    /// </summary>
    public static string FensterTextLetzte(double sekunden)
    {
        var text = FensterText(sekunden);
        if (text.StartsWith("einer ", StringComparison.Ordinal)) return "der letzten " + text[6..];
        if (text.StartsWith("einem ", StringComparison.Ordinal)) return "dem letzten " + text[6..];
        return "den letzten " + text;
    }

    /// <summary>Woran gemessen wird – die Reihenfolge ist die Rangfolge im Satz.</summary>
    private static readonly (string Mass, string[] Woerter)[] Masse =
    [
        ("zuversicht", ["zuversicht", "zuversichtlich", "vertrauen", "sicherheit", "wahrscheinlichkeit", "prognose", "lernagent", "das modell", "die ki", "modellwert"]),
        ("einstand", ["einstand", "einstiegskurs", "einstiegspreis", "kaufkurs", "kaufpreis", "einkaufspreis", "einkaufskurs", "gekauft habe", "im plus", "im minus", "gewinn", "verlust"]),
        ("letzterkauf", ["letzten kauf", "letzter kauf", "letzte kauf", "letzten nachkauf", "letzten einstieg", "vorigen kauf", "letzte stufe", "letzten stufe"]),
        // Muss **vor** „hoch52“ stehen: Dort steht das Wort „hoechstkurs“ allein, hier mit „seit“.
        // Stünde hoch52 zuerst, bekäme „höchster Kurs seit dem Einstieg“ das Jahreshoch – eine
        // Bremse, die dann nie greift, weil das Jahreshoch über dem eigenen Einstieg liegt.
        // „seit dem einstand“ steht hier **nicht**: Das Wort „einstand“ träfe eine Zeile weiter oben
        // zuerst, der Satz bekäme das falsche Maß und niemand sähe warum.
        ("hochkauf", ["seit dem einstieg", "seit dem kauf", "hoechsten kurs seit",
            "hoechstkurs seit", "hoechststand seit", "nachgezogen", "nachziehen", "trailing"]),
        ("bezug", ["bezugskurs", "startkurs", "ausgangskurs", "eingepegelt", "pegelkurs", "pegel"]),
        ("hoch52", ["jahreshoch", "52-wochen-hoch", "52 wochen hoch", "hoechststand", "allzeithoch", "hoechstkurs"]),
        ("tief52", ["jahrestief", "52-wochen-tief", "52 wochen tief", "tiefststand", "tiefstkurs"]),
        ("tag", ["tagesveraenderung", "tagesgewinn", "tagesverlust", "seit gestern", "am tag", "heute", "aktuell", "tageskurs", "vortag", "schlusskurs von gestern"]),
    ];

    /// <summary>Für die Oberfläche: wie das Maß in einem Satz heißt.</summary>
    public static string MassName(string mass) => mass switch
    {
        "tag" => "Tagesveränderung",
        "zeitraum" => "Veränderung im Zeitraum",
        "zuversicht" => "Zuversicht des Lern-Agenten",
        "einstand" => "eigener Einstand",
        "bezug" => "Bezugskurs",
        "letzterkauf" => "letzter eigener Kauf",
        "hochkauf" => "Höchstkurs seit dem Einstieg",
        "hoch52" => "52-Wochen-Hoch",
        "tief52" => "52-Wochen-Tief",
        _ => "fester Kurs",
    };

    // ───────────────────────────── Lesen ─────────────────────────────

    /// <summary>Kleinschreiben, Umlaute auflösen, Satzzeichen zu Leerzeichen – damit die Wortlisten greifen.</summary>
    private static string Glaetten(string satz)
    {
        var b = new StringBuilder(satz.Length + 8);
        foreach (var z in satz.ToLowerInvariant())
            b.Append(z switch
            {
                'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'ß' => "ss",
                '%' => " % ",
                '+' => " + ",
                '–' or '—' or '−' => " - ",
                ',' => ",",
                '.' => ".",
                _ => char.IsLetterOrDigit(z) || z is '-' or '.' or ',' or '€' or '$' ? z.ToString() : " ",
            });
        return WhiteSpace().Replace(b.ToString(), " ").Trim();
    }

    [GeneratedRegex(@"\s+")] private static partial Regex WhiteSpace();

    private static double Zahl(string s) =>
        double.Parse(s.Replace(".", "").Replace(",", "."), CultureInfo.InvariantCulture);

    /// <summary>Position des ersten Treffers oder int.MaxValue.</summary>
    private static int Stelle(Regex r, string text)
    {
        var m = r.Match(text);
        return m.Success ? m.Index : int.MaxValue;
    }

    /// <summary>
    /// Liest einen Satz. Wirft <see cref="BoersenFehler"/> mit einer Erklärung, wenn etwas fehlt –
    /// der Nutzer bekommt sie wörtlich zu sehen.
    /// </summary>
    public static BoersenAgentRegel Lesen(string? satz)
    {
        var roh = (satz ?? "").Trim();
        if (roh.Length == 0) throw new BoersenFehler("Der Satz ist leer");
        if (roh.Length > MaxLaenge) throw new BoersenFehler($"Der Satz ist zu lang (höchstens {MaxLaenge} Zeichen) – lieber zwei kurze Sätze");
        var n = Glaetten(roh);

        // 1. Kaufen oder verkaufen? Es gilt das Wort, das zuerst im Satz steht.
        var sv = Stelle(Verkaufen(), n);
        var sk = Stelle(Kaufen(), n);
        if (sv == int.MaxValue && sk == int.MaxValue)
            throw new BoersenFehler("Im Satz steht nicht, was der Agent tun soll – schreibe „kaufen“ oder „verkaufen“ hinein");
        var seite = sv <= sk ? "sell" : "buy";

        var regel = new BoersenAgentRegel { Satz = roh, Side = seite };

        // 2. Anteil und Einsatz zuerst herausnehmen, damit ihre Zahlen nicht als Schwelle gelten.
        var rest = n;
        if (seite == "sell")
        {
            var am = AnteilProzent().Match(rest);
            if (am.Success)
            {
                regel.Anteil = Math.Clamp(Zahl(am.Groups[1].Value), 1, 100);
                rest = rest.Remove(am.Index, am.Length);
            }
            else if (rest.Contains("haelfte")) regel.Anteil = 50;
            else if (rest.Contains("drittel")) regel.Anteil = rest.Contains("zwei drittel") ? 66.67 : 33.33;
            else if (rest.Contains("viertel")) regel.Anteil = rest.Contains("drei viertel") ? 75 : 25;
            else regel.Anteil = 100;
        }
        else
        {
            // Zuerst der Anteil am eigenen Bestand („von 50 Prozent des Bestands“) – er ist die
            // genauere Angabe und seine Zahl darf nicht als Schwelle durchgehen.
            var am = AnteilProzent().Match(rest);
            if (am.Success)
            {
                var anteil = Zahl(am.Groups[1].Value);
                if (anteil is < 1 or > 500)
                    throw new BoersenFehler("Beim Nachkaufen muss der Anteil des Bestands zwischen 1 und 500 Prozent liegen");
                regel.EinsatzAnteil = anteil;
                rest = rest.Remove(am.Index, am.Length);
            }
            var em = Einsatz().Match(rest);
            if (em.Success)
            {
                var betrag = Zahl(em.Groups[1].Value);
                if (betrag is < 1 or > 1e9) throw new BoersenFehler("Der Einsatz im Satz muss zwischen 1 und 1.000.000.000 liegen");
                regel.Einsatz = Math.Round(betrag, 2);
                rest = rest.Remove(em.Index, em.Length);
            }
        }

        // 3. Steht ein Zeitraum im Satz („in den letzten 3 Tagen“)? Dann wird die Kursdifferenz über
        //    genau diesen Zeitraum gemessen – und die Zahl des Zeitraums darf nicht als Schwelle gelten.
        double fenster = 0;
        var zm = Zeitfenster().Match(rest);
        if (zm.Success)
        {
            var anzahlText = zm.Groups[1].Value;
            var anzahl = anzahlText.Length == 0 ? 1
                : Zahlwoerter.TryGetValue(anzahlText, out var zw) ? zw
                : Zahl(anzahlText);
            fenster = anzahl * Einheiten[zm.Groups[2].Value];
            if (fenster < MinFenster)
                throw new BoersenFehler("Der Zeitraum ist zu kurz – mindestens 5 Minuten, denn feinere Kurse gibt es nicht");
            if (fenster > MaxFenster)
                throw new BoersenFehler("Der Zeitraum ist zu lang – höchstens 3 Jahre");
            rest = rest.Remove(zm.Index, zm.Length);
        }

        // 4. Woran wird gemessen? Ein Zeitraum schlägt alles, ein ausdrückliches Wort schlägt „heute/aktuell“.
        string? mass = null;
        if (fenster > 0) mass = "zeitraum";
        else
            foreach (var (name, woerter) in Masse)
            {
                if (woerter.Any(w => rest.Contains(w, StringComparison.Ordinal))) { mass = name; break; }
            }

        // 5. Prozent oder fester Kurs?
        var pm = Prozent().Match(rest);
        if (pm.Success)
        {
            regel.Wert = Zahl(pm.Groups[1].Value);
            regel.Absolut = false;
            // Ohne Bezugswort misst ein Verkauf gegen den eigenen Einstand, ein Kauf gegen den
            // letzten eigenen Kauf (und, solange nichts gehalten wird, gegen den Bezugskurs).
            regel.Mass = mass ?? (seite == "sell" ? "einstand" : "letzterkauf");
            if (regel.Wert is <= 0 or > 500)
                throw new BoersenFehler("Der Prozentwert im Satz muss zwischen 0,1 und 500 liegen");
            if (regel.Mass == "zuversicht" && regel.Wert >= 100)
                throw new BoersenFehler("Die Zuversicht liegt zwischen 0 und 100 Prozent");
        }
        else
        {
            var zahl = IrgendeineZahl().Match(rest);
            if (!zahl.Success)
                throw new BoersenFehler("Im Satz fehlt die Zahl – zum Beispiel „5 Prozent“ oder „über 180“");
            regel.Wert = Zahl(zahl.Groups[1].Value);
            regel.Absolut = true;
            regel.Mass = "kurs";
            if (regel.Wert <= 0) throw new BoersenFehler("Der Kurs im Satz muss größer als 0 sein");
            if (mass is "zeitraum")
                throw new BoersenFehler("Ein Zeitraum braucht einen Prozentwert – zum Beispiel „in den letzten 3 Tagen um 5 Prozent“");
            if (mass is "zuversicht")
                throw new BoersenFehler("Die Zuversicht ist ein Prozentwert – zum Beispiel „wenn die Zuversicht über 60 Prozent liegt“");
            if (mass is not null and not "tag")
                throw new BoersenFehler($"„{MassName(mass)}“ und ein fester Kurs passen nicht zusammen – schreibe entweder einen Prozentwert oder nur den Kurs");
        }

        // 6. Über oder unter? Ohne Richtungswort: Verkauf nach oben, Kauf nach unten.
        var sh = Stelle(Hoch(), rest);
        var st = Stelle(Tief(), rest);
        // Ohne Richtungswort ergibt die Vorgabe von selbst das Gemeinte: „kaufen … Jahreshoch“
        // meint unter dem Hoch, „verkaufen … Jahrestief“ über dem Tief.
        regel.Hoch = sh == int.MaxValue && st == int.MaxValue ? seite == "sell" : sh < st;

        regel.Fenster = regel.Mass == "zeitraum" ? fenster : 0;
        regel.Id = Guid.NewGuid().ToString("N")[..8];
        regel.Klartext = Erklaeren(regel);
        return regel;
    }

    /// <summary>Liest eine ganze Liste und sagt, in welcher Zeile es hakt.</summary>
    public static List<BoersenAgentRegel> LesenAlle(IEnumerable<string> saetze, bool pflicht = true)
    {
        var aus = new List<BoersenAgentRegel>();
        var nr = 0;
        foreach (var s in saetze)
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            nr++;
            if (aus.Count >= MaxRegeln) throw new BoersenFehler($"Höchstens {MaxRegeln} Sätze je Agent");
            try { aus.Add(Lesen(s)); }
            catch (BoersenFehler f) { throw new BoersenFehler($"Satz {nr} („{s.Trim()}“): {f.Message}"); }
        }
        if (!pflicht) return aus;        // Q-Lerner: Sätze sind dort nur die Notbremse
        if (aus.Count == 0) throw new BoersenFehler("Schreibe dem Agenten mindestens einen Satz – zum Beispiel: " + Beispiele[0]);
        if (!aus.Any(r => r.Side == "sell"))
            throw new BoersenFehler("Es fehlt ein Satz zum Verkaufen – sonst kauft der Agent nur und steigt nie aus");
        return aus;
    }

    // ───────────────────────────── Zurückerklären ─────────────────────────────

    private static string Pct(double x) => x.ToString("0.##", CultureInfo.GetCultureInfo("de-DE"));

    /// <summary>Der Satz, wie der Agent ihn verstanden hat – zum Gegenlesen.</summary>
    public static string Erklaeren(BoersenAgentRegel r)
    {
        var was = r.Side == "sell"
            ? (r.Anteil >= 99.95 ? "Verkauft alles" : $"Verkauft {Pct(r.Anteil)} Prozent des eigenen Bestands")
            : r.EinsatzAnteil is double ea
                ? $"Kauft für {Pct(ea)} Prozent des eigenen Bestands nach (vor dem ersten Kauf: Einsatz je Stufe)"
                : r.Einsatz is double e ? $"Kauft für {Pct(e)} je Stufe" : "Kauft eine Stufe";
        var wohin = r.Hoch ? "über" : "unter";
        var wann = r.Mass switch
        {
            "tag" => $"die Tagesveränderung bei {(r.Hoch ? "+" : "−")}{Pct(r.Wert)} Prozent oder {(r.Hoch ? "darüber" : "darunter")} steht",
            "zeitraum" => $"der Kurs in {FensterTextLetzte(r.Fenster)} um {Pct(r.Wert)} Prozent oder mehr {(r.Hoch ? "gestiegen" : "gefallen")} ist",
            "zuversicht" => $"die Zuversicht des Lern-Agenten {(r.Hoch ? "über" : "unter")} {Pct(r.Wert)} Prozent liegt (dafür muss das Lernen eingeschaltet sein)",
            "kurs" => $"der Kurs {wohin} {Pct(r.Wert)} liegt",
            "einstand" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem eigenen Einstand liegt",
            "bezug" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem Bezugskurs liegt",
            "letzterkauf" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem letzten eigenen Kauf liegt (vor dem ersten Kauf: {wohin} dem Bezugskurs)",
            "hochkauf" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem höchsten Kurs seit dem Einstieg liegt "
                + "(die Bremse wird mitgezogen, solange der Kurs steigt; vor dem ersten Kauf gilt der Einstand)",
            "hoch52" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem 52-Wochen-Hoch liegt",
            "tief52" => $"der Kurs {Pct(r.Wert)} Prozent {wohin} dem 52-Wochen-Tief liegt",
            _ => $"der Kurs {Pct(r.Wert)} Prozent {wohin} liegt",
        };
        return $"{was}, sobald {wann}.";
    }

    // ───────────────────────────── Alte Spielstände ─────────────────────────────

    /// <summary>
    /// Agenten aus der Zeit vor den Sätzen bekommen ihre drei Bemaßungen als Sätze – Wortlaut und
    /// Verhalten bleiben damit gleich, nur steht es jetzt lesbar da.
    /// </summary>
    public static void Nachruesten(BoersenAgent a)
    {
        // Nur Satz-Agenten: Ein Lerner ohne Notbremse hat absichtlich keine Sätze und bekam hier bis zum 29.12.2026 beim Neustart drei fremde.
        if (a.Regeln.Count > 0 || a.Art != "saetze") return;
        var saetze = new List<string>
        {
            $"Verkaufen, wenn der Kurs {Pct(a.TakeProfitPct)} Prozent über dem Einstand liegt",
        };
        if (a.StopLossPct > 0)
            saetze.Add($"Verkaufen, wenn der Kurs {Pct(a.StopLossPct)} Prozent unter dem Einstand liegt");
        saetze.Add($"Kaufen, wenn der Kurs {Pct(a.BuyDropPct)} Prozent unter dem letzten Kauf liegt");
        foreach (var s in saetze)
        {
            try { a.Regeln.Add(Lesen(s)); }
            catch (BoersenFehler) { /* kann nicht vorkommen, die Sätze stehen hier */ }
        }
    }

    /// <summary>Beim Laden eines Spielstands: alle Agenten auf Sätze bringen.</summary>
    public static BoersenStand? Nachruesten(BoersenStand? s)
    {
        if (s is null) return null;
        foreach (var a in s.Agents) Nachruesten(a);
        return s;
    }
}
