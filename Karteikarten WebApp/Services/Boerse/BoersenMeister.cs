using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Meister gegen Herausforderer: sucht laufend die beste Einstellung des Trainings über viele Aktien hinweg.
///
/// <para>Der Meister ist die beste bisher gefundene Einstellung („Rechenstrang“). Ein Herausforderer ändert daran ein oder zwei
/// Stellschrauben. Beide rechnen dieselbe Aktie mit demselben Seed. Verglichen wird im Prüfteil gegen „gleich viel gehalten“: Halten mit
/// genau so viel Geld im Markt (<see cref="Punkte"/>). Bis zum 28.12.2026 zählte der Abstand zum Halten, und bei fallenden Kursen gewann, wer wenig kaufte.</para>
///
/// <para><b>Zwei Runden, damit nicht das Glück gewinnt.</b> Der Vorkampf (20 Aktien) siebt nur aus. Über den Titel entscheidet allein der
/// Endkampf auf anderen Aktien, und dort muss der Vorsprung dreimal so groß sein wie seine Unsicherheit. Wer endlos sucht, prüft
/// Hunderte Herausforderer: Mit der üblichen Grenze von zwei gewänne etwa jede Stunde einer durch Zufall.</para>
///
/// <para><b>Eine einzelne Aktie</b> (Liste „aktie:SAP.DE“) hat nur einen Kursverlauf. Statt vieler Aktien treten dort ihre letzten 16 Halbjahre
/// an, jedes mit eigenem Lernteil davor und ohne Überschneidung der Prüfteile. Das neueste Halbjahr bleibt außen vor und dient nur
/// als Kontrolle: Wer endlos auf demselben Abschnitt sucht, findet sonst nur dessen Zufälle. Unter 7 Jahren werden die Abschnitte kürzer
/// (<see cref="AbschnittTage"/>), gelernt wird trotzdem immer im ganzen Jahr davor. Mehrere Aktien („aktie:RHM.DE,SAP.DE“) rechnen
/// in einem Lauf, aber jede hat ihre eigene Arena und damit ihren eigenen Meister (<see cref="Teile"/>).</para>
///
/// <para>Gerechnet wird im Reiter „Live“ (bis zum Abbrechen, <see cref="ExecuteAsync"/>).
/// Beide spielen an derselben Arena je Nutzer, Aktienliste und Takt weiter; jeder Index hat also seinen eigenen Meister. Oberfläche: wwwroot/boerse/spiel/live.js.</para>
/// </summary>
public sealed class BoersenMeister(BoersenSpiel spiel, IConfiguration konfiguration, ILogger<BoersenMeister> logger) : BackgroundService
{
    // ───────────────────────────── Der Rechenstrang ─────────────────────────────

    /// <summary>Die Stellschrauben und ihre Werte; der erste ist der Ausgangspunkt (das gewöhnliche Training).
    /// Der Grundstock fehlt mit Absicht: Er zieht jedes Ergebnis zum Halten hin und gewänne, ohne etwas zu können.</summary>
    private static readonly (string Id, string Name, (string Wert, string Text)[] Werte)[] Schrauben =
    [
        ("art", "Training", [("kauf", "Kauftraining"), ("tief", "Tiefentraining")]),
        ("suche", "Suche", [("automatik", "Automatik"), ("auto", "alle Charaktere"), ("vorsichtig", "vorsichtig"), ("ausgewogen", "ausgewogen"), ("mutig", "mutig")]),
        ("raster", "Raster", [("1", "normal (1)"), ("0.35", "sehr fein (0,35)"), ("0.6", "fein (0,6)"), ("1.5", "grob (1,5)"), ("2", "sehr grob (2)")]),
        ("stufen", "Stufen", [("0", "werden gesucht"), ("1", "1 Stufe"), ("2", "2 Stufen"), ("4", "4 Stufen"), ("8", "8 Stufen")]),
        ("betrag", "Kaufbetrag", [("auto", "wird gesucht"), ("0", "immer gleich")]),
        ("quote", "Handel", [("5", "bis 5 je 100 Takte"), ("2", "bis 2 je 100 Takte"), ("10", "bis 10 je 100 Takte"), ("20", "bis 20 je 100 Takte"), ("0", "ohne Grenze")]),
        ("runden", "Nachschärfen", [("40", "40 Runden"), ("10", "10 Runden"), ("120", "120 Runden"), ("300", "300 Runden")]),
        // Beide steuern, wie lange das Geld im Markt ist. Die Haltedauer half in der Messung vom 26.12.2026 als einziger Suchschritt für sich allein.
        ("halten", "Mindestens halten", [("0", "wird gesucht"), ("20", "20 Tage"), ("60", "60 Tage"), ("120", "120 Tage")]),
        ("freude", "Kauffreude", [("suche", "wird gesucht"), ("0", "aus"), ("30", "mittel (30)"), ("100", "hoch (100)")]),
        ("saetze", "Kaufsätze", [("ja", "werden probiert"), ("nein", "aus")]),
        ("wissen", "Gelernt aus", [("nein", "nur dieser Aktie"), ("ja", "dieser und vielen anderen Aktien")]),
    ];

    /// <summary>Diese Werte tritt keiner mehr an (27.12.2026): Die feinen Raster lagen in 371 Vergleichen im Schnitt 1,0 und 2,8 Punkte zurück.
    /// In <see cref="Schrauben"/> stehen sie weiter, weil alte Duelle sie enthalten.</summary>
    private static bool Ausgemustert(string id, string wert) => id == "raster" && (wert is "0.35" or "0.6")
        // 405 Duelle bis zum 27.12.2026: „vorsichtig“ −2,8 ±1,0 Punkte, Wissen aus anderen Aktien −2,3 ±0,8. Alle übrigen Werte blieben näher an null.
        || id == "suche" && wert == "vorsichtig" || id == "wissen" && wert == "ja";

    public static Dictionary<string, string> Ausgang => Schrauben.ToDictionary(x => x.Id, x => x.Werte[0].Wert);
    private static string Kennung(Dictionary<string, string> s) => string.Join('|', Schrauben.Select(x => s.GetValueOrDefault(x.Id, x.Werte[0].Wert)));

    /// <summary>So viele Handel soll ein Prüfteil mindestens haben. Bis zum 27.12.2026 gab es keine Untergrenze: Bei einer Aktie über 1,5 Jahre hatten 181 von
    /// 228 Prüfungen höchstens zwei Handel. Einmal kaufen und liegen lassen ist aber fast dasselbe wie Halten, da lässt sich nichts vergleichen.</summary>
    private const double MindestHandel = 4;
    /// <summary>So viele Kurse braucht ein Prüfabschnitt einer einzelnen Aktie mindestens.</summary>
    private const int MindestKurse = 30;
    /// <summary>Ungefähr so viele Kurse liegen in diesen Kalendertagen (5 von 7 Tagen offen, je 8,5 Stunden).</summary>
    private static double Kurse(string takt, double tage) => tage * 5 / 7 / (takt == "1wk" ? 5 : int.Parse(takt[..^1])) * (takt.EndsWith('h') ? 8.5 : 1);

    /// <summary>Der Strang als Anfrage an das Training.</summary>
    /// <param name="pruefTage">Länge des Prüfteils, wenn er kein Drittel ist.</param>
    internal static (JsonObject D, bool Tief, bool Automatik) Anfrage(JsonObject strang, string symbol, string takt, double jahre, int seed, int pruefTage = 0)
    {
        string W(string id) => (string?)strang[id] ?? Ausgang[id];
        double Z(string id) => double.Parse(W(id), System.Globalization.CultureInfo.InvariantCulture);
        var stufen = Z("stufen");
        var d = new JsonObject
        {
            ["symbol"] = symbol, ["takt"] = takt, ["takte"] = false, ["jahre"] = jahre, ["start"] = 10000.0, ["einsatz"] = 10000.0,
            ["stufen"] = stufen > 0 ? stufen : 4.0, ["stufenZahlFest"] = stufen > 0, ["rasterWeite"] = Z("raster"), ["verkaufSuchen"] = true,
            ["quoteVon"] = 0.0, ["quoteBis"] = Z("quote"), ["runden"] = Z("runden"), ["grundstock"] = 0.0,
            ["seed"] = seed.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        // Die Spanne für die Handelsquote beginnt bei MindestHandel und wächst mit der Schraube „Handel“ nach oben, damit deren Werte auch bei wenigen Kursen verschieden bleiben.
        var von = Math.Min(50, 100 * MindestHandel / Math.Max(1, Kurse(takt, pruefTage > 0 ? pruefTage : jahre * 365 / 3)));
        (d["quoteVon"], d["quoteBis"]) = (von, Z("quote") > 0 ? Math.Max(Z("quote"), von * (1.5 + Z("quote") / 5)) : 0.0);
        d["kursStufen"] = W("betrag") == "auto" ? "auto" : 0.0;
        var automatik = W("suche") == "automatik";
        if (!automatik) (d["charakter"], d["verlust"], d["verkaufAnteil"], d["pause"], d["kauffreude"]) = (W("suche"), 15.0, 100.0, -1.0, 0.0);
        if (Z("halten") > 0) d["haltenAb"] = Z("halten");
        if (W("freude") != "suche") (d["kauffreude"], d["freudeFest"]) = (Z("freude"), true);
        if (W("saetze") == "nein") d["kaufSaetze"] = false;
        if (W("wissen") == "ja") d["wissen"] = true;
        return (d, W("art") == "tief", automatik);
    }

    /// <summary>
    /// Ein Trainingsergebnis als Strang (Knopf „In Live verbessern“ im Verlauf). Jede Schraube kennt nur feste Werte, darum gilt der nächstliegende.
    /// Was das Ergebnis nicht verrät oder was weit neben allen Werten liegt, bleibt beim Ausgangswert, wird also gesucht.
    /// </summary>
    internal static Dictionary<string, string> AusErgebnis(JsonObject d)
    {
        double? Z(string f) => d[f] is JsonValue v && v.TryGetValue<double>(out var x) && double.IsFinite(x) ? x : null;
        bool J(string f) => d[f] is JsonValue v && v.TryGetValue<bool>(out var x) && x;
        var s = Ausgang;
        // Verglichen wird im Verhältnis: 60 liegt näher an 40 als an 120. Ein feines Raster wird zu 1, feinere treten nicht mehr an.
        void Nah(string id, double? wert)
        {
            if (wert is not > 0) return;
            s[id] = Schrauben.First(x => x.Id == id).Werte.Select(w => w.Wert).Where(w => !Ausgemustert(id, w) && double.Parse(w, System.Globalization.CultureInfo.InvariantCulture) > 0)
                .MinBy(w => Math.Abs(Math.Log(double.Parse(w, System.Globalization.CultureInfo.InvariantCulture) / wert.Value)))!;
        }
        if (J("tief")) s["art"] = "tief";
        if (J("wissen")) s["wissen"] = "ja";
        var charakter = d["charakter"] is JsonValue c && c.TryGetValue<string>(out var ch) ? ch : "";
        if (!J("auto")) s["suche"] = Schrauben.First(x => x.Id == "suche").Werte.Any(w => w.Wert == charakter) ? charakter : "auto";
        Nah("raster", Z("raster"));
        Nah("stufen", Z("stufen"));
        Nah("runden", Z("runden"));
        if (Z("quote") is { } q) { if (q > 0) Nah("quote", q); else s["quote"] = "0"; }
        if (Z("kursStaerke") is 0) s["betrag"] = "0";
        if (Z("haltenTage") is >= 10 and var h) Nah("halten", h);   // darunter liegt keiner der festen Werte in der Nähe
        if (Z("freude") is { } f) s["freude"] = f < 10 ? "0" : f is >= 20 and <= 45 ? "30" : f >= 80 ? "100" : "suche";
        return s;
    }

    // ───────────────────────────── Die Arena ─────────────────────────────

    /// <param name="Zurueck">So viele Tage vor dem Rechentag endeten die Kurse; -1 = nicht festgehalten (vor dem 27.12.2026).</param>
    public sealed record Paar(long Ts, string Symbol, string Name, double Meister, double Gegner, double Halten, int Nr = 0, double Jahre = 0, int Zurueck = -1, int HandelMeister = -1, int HandelGegner = -1, double? FairMeister = null, double? FairGegner = null,
        // Abstand des Meisters zum Halten je Monat des Prüfteils, der neueste zuerst; nur zur Ansicht, belohnt wird er nicht
        double[]? Monate = null);
    public sealed record Duell(long Ts, int Nr, Dictionary<string, string> Gegner, Dictionary<string, string> Meister, bool Endkampf, int Paare, double Vorsprung, double Fehler, bool Sieg);

    /// <summary>Ein Meister mit seinem laufenden Duell, je Nutzer, Aktienliste und Takt.</summary>
    public sealed class Arena
    {
        public string Takt { get; set; } = "";
        public string Liste { get; set; } = "alle";
        public string ListenName { get; set; } = "Alle Indizes";
        /// <summary>Die gewählte Zeitspanne (<see cref="ZeitLesen"/>). Jede hat ihren eigenen Meister, sonst mischten sich verschiedene Kurse.</summary>
        public string Zeit { get; set; } = "";
        /// <summary>Wie viele Aktien die Liste hat. Danach richtet sich die Länge der Kämpfe.</summary>
        public int Groesse { get; set; } = 1000;
        /// <summary>Die Aktien des Vorkampfs; im Endkampf kommen sie nicht vor.</summary>
        public HashSet<string> Vorher { get; set; } = [];
        /// <summary>Aktien ohne genug Kurse in diesem Duell.</summary>
        public HashSet<string> Fehlt { get; set; } = [];
        /// <summary>Der wievielte Zwischenstand des Endkampfs als Nächstes kommt.</summary>
        public int Runde { get; set; }
        /// <summary>Nur bei einer einzelnen Aktie: der Meister (und die Ausgangseinstellung als Gegner) im neuesten Halbjahr.</summary>
        public List<Paar> Kontrolle { get; set; } = [];
        public Dictionary<string, string> Meister { get; set; } = Ausgang;
        public long Seit { get; set; }
        public int Titel { get; set; }
        /// <summary>Ergebnisse des Meisters seit dem Titelgewinn, also ohne die, mit denen er ausgesucht wurde.</summary>
        public int MeisterZahl { get; set; }
        public double MeisterSumme { get; set; }
        public double MeisterQuadrat { get; set; }
        public int MeisterBesser { get; set; }
        public Dictionary<string, string>? Gegner { get; set; }
        /// <summary>Übernommene Ergebnisse, die noch als Herausforderer drankommen.</summary>
        public List<Dictionary<string, string>> Wartend { get; set; } = [];
        /// <summary>Die Nummer des letzten Duells mit dem Bündel (<see cref="Buendeln"/>); 0 = noch keines.</summary>
        public int BuendelNr { get; set; }
        /// <summary>Alle Duelle dieses Nutzers, auch die der anderen Listen. Setzt <see cref="ArenaHolen"/>.</summary>
        [System.Text.Json.Serialization.JsonIgnore] public Func<IEnumerable<Duell>>? Alle { get; set; }
        public int Nr { get; set; }
        public bool Endkampf { get; set; }
        public List<Paar> Paare { get; set; } = [];
        public HashSet<string> Gesehen { get; set; } = [];
        public List<Duell> Verlauf { get; set; } = [];
        public List<Paar> Letzte { get; set; } = [];
        public int Gesamt { get; set; }
    }

    public const int Vorkampf = 20, Mindestens = 25;
    /// <summary>Zwischenstände des Endkampfs. Dort wird entschieden, dazwischen nicht: Wer nach jeder Aktie nachsieht, findet leichter Zufallssieger.</summary>
    private static readonly int[] EndkampfStaende = [60, 100, 150];
    public const double Grenze = 3;
    /// <summary>Dieselbe Strenge bei wenigen Aktien: Deren Streuung ist selbst nur grob bekannt, also muss der Vorsprung größer sein (t-Verteilung).</summary>
    private static double GrenzeFuer(int n)
    {
        double z = Grenze, f = Math.Max(1, n - 1);
        return z + (Math.Pow(z, 3) + z) / (4 * f) + (5 * Math.Pow(z, 5) + 16 * Math.Pow(z, 3) + 3 * z) / (96 * f * f);
    }

    // ── Eine einzelne Aktie ──
    private const string Aktie = "aktie:";
    /// <summary>So viele einzelne Aktien gehen höchstens zusammen; darüber gibt es die Indizes.</summary>
    private const int AktienHoechstens = 30;
    /// <summary>Die Aktien einer Liste „aktie:…“, immer gleich geordnet, damit dieselbe Gruppe wiedererkannt wird.</summary>
    private static string[] Aktien(string liste)
    {
        string[] x = [.. liste[Aktie.Length..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => BoersenKurse.SymbolPruefen(x)).Distinct().Order(StringComparer.Ordinal)];
        return x.Length == 0 ? throw new BoersenFehler("Bitte mindestens eine Aktie wählen")
            : x.Length > AktienHoechstens ? throw new BoersenFehler($"Zusammen gehen höchstens {AktienHoechstens} Aktien. Für mehr nimm einen Index.") : x;
    }
    /// <summary>Die Listen mit eigenem Meister: bei einer Gruppe je Aktie eine, sonst die Liste selbst.</summary>
    private static string[] Teile(string liste) => liste.StartsWith(Aktie) && liste.Contains(',') ? [.. Aktien(liste).Select(x => Aktie + x)] : [liste];
    private const int Halbjahre = 16, HalbjahrTage = 183, Kontrollen = 6, MindestTeile = 8, MindestHalbjahre = 14, StundenTage = 590;   // 14 = 6 im Vorkampf + 8 im Endkampf
    /// <summary>
    /// So viele Jahre darf die Zeitspanne einer einzelnen Aktie höchstens haben, 0 = diesen Takt gibt es dort nicht. Vor jedem Prüfabschnitt
    /// liegen der Vorlauf und möglichst ein Jahr zum Lernen, und Stundenkurse reichen nur rund 700 Tage zurück. Über 4 Stunden hätten die Abschnitte zu
    /// wenige Kurse (<see cref="MindestKurse"/>), über 4 Tagen hätte das Lernjahr zu wenige Kerzen.
    /// </summary>
    private static double AktieHoechstens(string takt) => !int.TryParse(takt[..^1], out var n) ? 0 : takt.EndsWith('h') ? n <= 2 ? 1.5 : n <= 4 ? 1 : 0 : takt.EndsWith('d') && n <= 4 ? 20 : 0;

    /// <summary>Die Liste, wie sie antritt: die Aktien eines Index oder die Halbjahre einer Aktie („SAP.DE@183“ endet vor 183 Tagen).</summary>
    private (string Name, List<(string Symbol, string Name)> Werte) ListeLesen(string liste, Zeit zeit)
    {
        if (!liste.StartsWith(Aktie)) return spiel.IndexLesen(liste);
        var sym = Aktien(liste)[0];
        var (versatz, tage) = (AbschnittVersatz(zeit), AbschnittTage(zeit));
        var zahl = zeit.Von is { } von ? Math.Min(40, ((DateTime.UtcNow.Date - von).Days - versatz - tage) / tage) : tage < HalbjahrTage || zeit.Jahre <= 0 ? Halbjahre : (int)(zeit.Jahre * 2);
        return (sym, [.. Enumerable.Range(1, Math.Max(0, zahl)).Select(i => ($"{sym}@{i * tage}", tage == HalbjahrTage
            ? "Halbjahr bis " + DateTime.UtcNow.AddDays(-versatz - i * tage).ToString("MMM yyyy", Deutsch) : $"{tage} Tage bis {DateTime.UtcNow.AddDays(-versatz - i * tage).ToString("dd.MM.yyyy", Deutsch)}"))]);
    }
    private static readonly System.Globalization.CultureInfo Deutsch = System.Globalization.CultureInfo.GetCultureInfo("de-DE");

    // ── Die Zeitspanne ──
    /// <summary>Leer = passend zum Takt; „3“ = die letzten drei Jahre; „2019-01-01_2023-12-31“ = genau dieser Abschnitt.</summary>
    private sealed record Zeit(string Id, double Jahre, DateTime? Von, DateTime? Bis)
    {
        /// <summary>So viele Tage vor heute enden die Kurse. Gerechnet wird bis Mitternacht, der Endtag zählt also ganz mit.</summary>
        public int Zurueck => Bis is { } b ? Math.Max(0, (DateTime.UtcNow.Date - b).Days - 1) : 0;
    }

    private static Zeit ZeitLesen(string? s)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (string.IsNullOrEmpty(s) || s == "0") return new("", 0, null, null);
        if (double.TryParse(s, System.Globalization.NumberStyles.AllowDecimalPoint, inv, out var j) && j is >= 0.5 and <= 20) return new(j.ToString(inv), j, null, null);
        if (s.Split('_') is [var v, var b] && DateTime.TryParseExact(v, "yyyy-MM-dd", inv, default, out var von) && DateTime.TryParseExact(b, "yyyy-MM-dd", inv, default, out var bis))
        {
            if (bis > DateTime.UtcNow.Date) throw new BoersenFehler("Der Endtag liegt in der Zukunft");
            if (von >= bis) throw new BoersenFehler("„Von“ muss vor „bis“ liegen");
            return new(s, Math.Round(((bis - von).Days + 1) / 365.0, 3), von, bis);
        }
        throw new BoersenFehler("Diese Zeitspanne ist nicht lesbar");
    }

    /// <summary>
    /// So lang ist ein Prüfabschnitt einer einzelnen Aktie: ein Halbjahr, und wo davon keine 14 hineinpassen, ein Sechzehntel der Zeitspanne.
    /// Weniger Abschnitte gingen nicht, dann könnte kein Endkampf entschieden werden; überlappende wären nicht unabhängig.
    /// </summary>
    private static int AbschnittTage(Zeit z) => z.Jahre <= 0 || z.Jahre * 2 >= (z.Von is null ? MindestHalbjahre : MindestHalbjahre + 1.05) ? HalbjahrTage : Math.Max(1, (int)(z.Jahre * 365 / Halbjahre));

    /// <summary>Der neueste Abschnitt bleibt immer frei für die Kontrolle, auch wenn die Zeitspanne bis heute reicht.</summary>
    private static int AbschnittVersatz(Zeit z) => Math.Max(0, z.Zurueck - AbschnittTage(z));

    /// <summary>Zu kurze Spannen haben zu wenige Kerzen: Dann fiele jede Aktie aus, und die Suche liefe ins Leere.</summary>
    private static void ZeitPruefen(string liste, string takte, Zeit z, int werte)
    {
        if (liste.StartsWith(Aktie))
        {
            var eigener = takte == "wechsel" ? "1d" : takte;
            var (ab, hoechstens) = (BoersenArten.MindestJahre(eigener), AktieHoechstens(eigener));
            if (z.Id.Length > 0 && z.Jahre < ab - 0.01) throw new BoersenFehler($"Im Takt „{BoersenTakt.Lesen(eigener).Name}“ muss die Zeitspanne mindestens {Dauer(ab)} lang sein");
            if (eigener.EndsWith('h') && (z.Von is { } anfang ? (DateTime.UtcNow.Date - anfang).Days / 365.0 : z.Jahre) > hoechstens + 0.01)
                throw new BoersenFehler($"Bei einzelnen Aktien reichen die Kurse im Takt „{BoersenTakt.Lesen(eigener).Name}“ nur für die letzten {Dauer(hoechstens)}");
            if (Kurse(eigener, AbschnittTage(z)) < MindestKurse)
                throw new BoersenFehler($"Im Takt „{BoersenTakt.Lesen(eigener).Name}“ hätte ein Prüfabschnitt nur rund {Kurse(eigener, AbschnittTage(z)):0} Kurse, da wird kaum gehandelt. Nimm einen feineren Takt oder eine längere Zeitspanne.");
            if (werte < MindestHalbjahre) throw new BoersenFehler("In diese Zeitspanne passen zu wenige Prüfabschnitte. Nimm eine etwas längere.");
            return;
        }
        if (z.Id.Length == 0) return;
        if (z.Jahre > 10.01) throw new BoersenFehler("Mehr als 10 Jahre gehen nicht");
        foreach (var (takt, _) in ArtenFuer(liste, takte, z))
        {
            if (z.Jahre < BoersenArten.MindestJahre(takt) - 0.01) throw new BoersenFehler($"Im Takt „{BoersenTakt.Lesen(takt).Name}“ muss die Zeitspanne mindestens {Dauer(BoersenArten.MindestJahre(takt))} lang sein");
            if (takt.EndsWith('h') && z.Von is { } von && (DateTime.UtcNow.Date - von).Days > StundenTage)
                throw new BoersenFehler($"Stundenkurse gibt es erst ab {DateTime.UtcNow.Date.AddDays(-StundenTage).ToString("dd.MM.yyyy", Deutsch)}. Nimm einen späteren Anfang oder einen Takt ab 1 Tag.");
        }
    }

    /// <summary>Ganze und halbe Jahre als Jahre, alles dazwischen als Monate: „1,3 Jahre“ für 15 Monate wäre falsch gerundet.</summary>
    private static string Dauer(double jahre) => (int)Math.Round(jahre * 12) is var m && m >= 12 && m % 6 == 0 ? $"{(m / 12.0).ToString("0.#", Deutsch)} Jahre" : $"{m} Monate";

    private static string ZeitText(string liste, string takt, Zeit z)
    {
        if (z.Von is { } v && z.Bis is { } b) return $"{v.ToString("dd.MM.yyyy", Deutsch)} bis {b.ToString("dd.MM.yyyy", Deutsch)}";
        if (liste.StartsWith(Aktie)) return z.Jahre == 1 ? "letztes Jahr" : $"letzte {Dauer(z.Jahre > 0 ? z.Jahre : Halbjahre / 2.0)}";
        var jahre = ArtenFuer(liste, takt, z).Select(x => x.Jahre).FirstOrDefault();
        return z.Jahre == 1 ? "letztes Jahr" : z.Jahre > 0 ? $"letzte {Dauer(jahre)}" : $"je {Dauer(jahre)}{(takt.EndsWith('h') ? "" : ", Ende heute bis vor 3 Jahren")}";
    }

    /// <summary>Takte und Zeitraum. Bei einer Aktie 1,5 Jahre: Der Prüfteil ist das letzte Drittel, also genau ein Halbjahr.</summary>
    private static (string Takt, double Jahre)[] ArtenFuer(string liste, string takte, Zeit zeit) => !liste.StartsWith(Aktie) ? BoersenArten.Arten(takte, zeit.Jahre)
        : takte == "wechsel" ? [("1d", AktieJahre(zeit))] : AktieHoechstens(takte) > 0 ? [(takte, AktieJahre(zeit))] : [];
    private static double AktieJahre(Zeit z) => AbschnittTage(z) is var t && t < HalbjahrTage ? 1 + t / 365.0 : 1.5;

    private static int VorkampfLaenge(Arena a) => Math.Clamp(a.Groesse / 3, 6, Vorkampf);
    /// <summary>
    /// Die Zwischenstände für diese Liste. Ein kleiner Index hat keine 60 Aktien für den Endkampf: Dort treten alle übrigen an, und
    /// ist es noch offen, bis zu zweimal erneut mit anderen Seeds. Gewertet wird dann der Schnitt je Aktie (<see cref="Vorsprung"/>).
    /// </summary>
    private static int[] Staende(Arena a)
    {
        var rest = Math.Max(1, a.Groesse - a.Vorher.Count - a.Fehlt.Count);
        return rest >= EndkampfStaende[0] ? [.. EndkampfStaende.Where(x => x <= rest)] : [rest, rest * 2, rest * 3];
    }
    private static int Ziel(Arena a) => a.Endkampf ? Staende(a) is var s && a.Runde < s.Length ? s[a.Runde] : s[^1] : VorkampfLaenge(a);

    /// <summary>Wofür es Punkte gibt: der Abstand zu „gleich viel gehalten“. Paare von vor dem Abend des 27.12.2026 kennen nur den zum Halten.</summary>
    private static (double Meister, double Gegner) Punkte(Paar p) => p is { FairMeister: { } m, FairGegner: { } g } ? (m, g) : (p.Meister - p.Halten, p.Gegner - p.Halten);

    /// <summary>Jede Aktie der Arena mit der ganzen eingestellten Zeitspanne (BoersenTendenz). Eine einzelne Aktie hat viele Zeitabschnitte, zählt aber einmal über alle.</summary>
    private static string[] Kurse(Arena a)
    {
        var zeit = ZeitLesen(a.Zeit);
        var einzeln = a.Liste.StartsWith(Aktie);
        var sonst = einzeln ? 5 : ArtenFuer(a.Liste, a.Takt, zeit).Select(x => x.Jahre).FirstOrDefault();
        return [.. a.Letzte.GroupBy(x => x.Symbol.Split('@')[0]).Select(g =>
        {
            var x = g.Last();
            if (zeit is { Von: { } von, Bis: { } bis }) return BoersenTendenz.Kurz(g.Key, (von - DateTime.UnixEpoch).TotalSeconds, (bis - DateTime.UnixEpoch).TotalSeconds);
            var jahre = zeit.Jahre > 0 ? zeit.Jahre : !einzeln && x.Jahre > 0 ? x.Jahre : sonst > 0 ? sonst : 1.5;
            return BoersenTendenz.Kurz(g.Key, x.Ts - jahre * 365 * 86400, x.Ts);
        })];
    }

    /// <summary>Die letzten vier Kalendermonate des Meisters, der neueste zuerst: je Monat der Schnitt aller Rechnungen, die ihn enthalten. Null = noch keine.</summary>
    private static double?[]? VierMonate(Arena a)
    {
        var je = a.Letzte.Where(x => x.Ts >= a.Seit).Concat(a.Kontrolle).Where(x => x is { Monate: not null, Zurueck: >= 0 })
            .SelectMany(x => x.Monate!.Select((w, i) => (Monat: (int)Math.Round(x.Zurueck / 30.4) + i, Wert: Kappen(w)))).Where(x => x.Monat < 4).ToLookup(x => x.Monat, x => x.Wert);
        return je.Count == 0 ? null : [.. Enumerable.Range(0, 4).Select(i => je[i].Select(x => (double?)x).Average())];
    }

    /// <summary>Vorsprung des Herausforderers. Mehrere Rechnungen derselben Aktie zählen als eine: Sie sind nicht unabhängig.</summary>
    private static (double Mittel, double Fehler) Vorsprung(Arena a) =>
        Messen([.. a.Paare.GroupBy(x => x.Symbol).Select(g => g.Average(x => Kappen(Punkte(x).Gegner) - Kappen(Punkte(x).Meister)))]);

    public static (double Mittel, double Fehler) Messen(IReadOnlyCollection<double> x)
    {
        if (x.Count < 2) return (x.Count == 0 ? 0 : x.First(), 0);
        var m = x.Average();
        return (m, Math.Sqrt(x.Sum(y => (y - m) * (y - m)) / (x.Count - 1) / x.Count));
    }
    /// <summary>Gekappt, damit nicht eine einzelne Aktie mit +400 % das Duell entscheidet.</summary>
    private static double Kappen(double x) => Math.Clamp(x, -50, 50);

    private static readonly (string Id, string Wert)[] AlleWerte = [.. Schrauben.SelectMany(s => s.Werte.Select(w => (s.Id, w.Wert)))];
    private static int Platz(string id, Dictionary<string, string> strang) => Array.IndexOf(AlleWerte, (id, strang[id]));
    /// <summary>An wie vielen Schrauben sich zwei Stränge unterscheiden.</summary>
    private static int Entfernung(Dictionary<string, string> a, Dictionary<string, string> b) => Schrauben.Count(s => a[s.Id] != b[s.Id]);

    /// <summary>
    /// Was jeder Wert wert ist, aus allen Duellen gemeinsam geschätzt (Bayes-Regression: der Vorsprung ist die Summe der Unterschiede an den
    /// geänderten Schrauben), und daraus einmal gewürfelt. So sagt ein Duell mit fünf Änderungen über alle fünf etwas.
    /// Ohne <paramref name="wuerfel"/> kommt die Schätzung selbst heraus.
    /// </summary>
    private static double[] Schaetzen(IEnumerable<Duell> duelle, Random? wuerfel)
    {
        double Normal() => wuerfel is null ? 0 : Math.Sqrt(-2 * Math.Log(1 - wuerfel.NextDouble())) * Math.Cos(2 * Math.PI * wuerfel.NextDouble());
        var n = AlleWerte.Length;
        var (m, b) = (new double[n, n], new double[n]);
        for (var i = 0; i < n; i++) m[i, i] = 1 / 4.0;   // vorab: Ein Wert bringt selten mehr als ±4 Punkte
        foreach (var d in duelle)
        {
            var sicher = 1 / (Math.Max(0.25, d.Fehler * d.Fehler) + 1);   // +1: Schrauben wirken nicht genau unabhängig voneinander
            var x = Schrauben.Where(s => d.Gegner[s.Id] != d.Meister[s.Id]).SelectMany(s => new[] { (I: Platz(s.Id, d.Gegner), V: 1.0), (I: Platz(s.Id, d.Meister), V: -1.0) }).Where(p => p.I >= 0).ToArray();
            foreach (var p in x) { b[p.I] += p.V * d.Vorsprung * sicher; foreach (var q in x) m[p.I, q.I] += p.V * q.V * sicher; }
        }
        // Cholesky: m = L·Lᵀ, dann Mittelwert und Wurf in einem Rückwärtsschritt
        var l = new double[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j <= i; j++)
            {
                var sum = m[i, j];
                for (var k = 0; k < j; k++) sum -= l[i, k] * l[j, k];
                l[i, j] = i == j ? Math.Sqrt(Math.Max(1e-9, sum)) : sum / l[j, j];
            }
        var y = new double[n];
        for (var i = 0; i < n; i++) { var sum = b[i]; for (var k = 0; k < i; k++) sum -= l[i, k] * y[k]; y[i] = sum / l[i, i]; }
        for (var i = 0; i < n; i++) y[i] += Normal();
        for (var i = n - 1; i >= 0; i--) { var sum = y[i]; for (var k = i + 1; k < n; k++) sum -= l[k, i] * y[k]; y[i] = sum / l[i, i]; }
        return y;
    }

    /// <summary>
    /// Das Bündel: ein Herausforderer, der von jeder Schraube den Wert trägt, der über alle Listen hinweg am besten abschnitt. Einzeln sind diese
    /// Vorteile mit 1 bis 2 Punkten zu klein, um ein Duell zu gewinnen, zusammen vielleicht nicht. null, solange zu wenig Duelle da sind,
    /// das Bündel dem Meister gleicht oder hier schon dran war. Es kommt höchstens in jedem fünften Duell, sonst bliebe kein Platz zum Suchen.
    /// </summary>
    public static Dictionary<string, string>? Buendeln(Arena a, IReadOnlyCollection<Duell> duelle)
    {
        if (duelle.Count < 20 || a.BuendelNr > 0 && a.Nr + 1 - a.BuendelNr < 5) return null;
        var wert = Schaetzen(duelle, null);
        var neu = new Dictionary<string, string>(a.Meister);
        foreach (var s in Schrauben)
        {
            // Nur Werte, die sich schon in mehreren Duellen gezeigt haben. Der des Meisters bleibt, wenn keiner klar davor liegt.
            var bester = s.Werte.Select(w => w.Wert).Where(w => !Ausgemustert(s.Id, w) && duelle.Count(d => (d.Gegner[s.Id] == w) != (d.Meister[s.Id] == w)) >= 5)
                .Select(w => (Wert: w, Punkte: wert[Array.IndexOf(AlleWerte, (s.Id, w))])).OrderByDescending(x => x.Punkte).FirstOrDefault();
            if (bester.Wert is not null && bester.Punkte > Math.Max(0, wert[Platz(s.Id, a.Meister)]) + 0.1) neu[s.Id] = bester.Wert;
        }
        return Kennung(neu) == Kennung(a.Meister) || a.Verlauf.Any(x => Kennung(x.Gegner) == Kennung(neu)) ? null : neu;
    }

    /// <summary>
    /// Der nächste Herausforderer. Aus dem Wissen über jeden Wert wird gewürfelt (Thompson-Auswahl), dann gewinnt unter 300 Vorschlägen der mit
    /// der besten Summe aus Aussicht und Abstand zu allem, was schon dran war.
    ///
    /// <para>Bis zum 27.12.2026 änderte er nur eine oder zwei Schrauben. In 56 echten Duellen brachte das im Schnitt 1 bis 2 Punkte, die
    /// Ergebnisse streuen aber um 6 bis 17: Solche kleinen Schritte sind vom Zufall nicht zu unterscheiden, große schon.</para>
    /// </summary>
    public static Dictionary<string, string> Vorschlagen(Arena a, Random wuerfel)
    {
        // Ab und zu fordert die Ausgangseinstellung zurück: So fliegt ein Meister auf, der seinen Titel doch dem Glück verdankt.
        if (Kennung(a.Meister) != Kennung(Ausgang) && wuerfel.NextDouble() < 0.1) return Ausgang;
        var wert = Schaetzen(a.Verlauf, wuerfel);
        var zuletzt = a.Verlauf.Where(x => !x.Sieg).TakeLast(60).Select(x => x.Gegner).ToArray();
        Dictionary<string, string> bester = new(a.Meister);
        var hoechste = double.NegativeInfinity;
        for (var versuch = 0; versuch < 300; versuch++)
        {
            var neu = new Dictionary<string, string>(a.Meister);
            foreach (var s in Schrauben.OrderBy(_ => wuerfel.Next()).Take(1 + wuerfel.Next(5)))
            {
                var andere = s.Werte.Where(w => w.Wert != a.Meister[s.Id] && !Ausgemustert(s.Id, w.Wert)).ToArray();
                if (andere.Length > 0) neu[s.Id] = andere[wuerfel.Next(andere.Length)].Wert;
            }
            var neuheit = zuletzt.Length == 0 ? 3 : Math.Min(3, zuletzt.Min(x => Entfernung(x, neu)));
            if (neuheit == 0) continue;
            var punkte = Schrauben.Sum(s => wert[Platz(s.Id, neu)] - wert[Platz(s.Id, a.Meister)]) + neuheit;
            if (punkte > hoechste) (hoechste, bester) = (punkte, neu);
        }
        return bester;
    }

    /// <summary>Trägt ein Paar ein. true = das Duell ist entschieden, ein neues beginnt.</summary>
    public static bool Eintragen(Arena a, Paar p, long jetzt, Random wuerfel)
    {
        a.Gesamt++;
        a.Letzte.Add(p);
        if (a.Letzte.Count > 1000) a.Letzte.RemoveAt(0);
        var abstand = Kappen(Punkte(p).Meister);
        a.MeisterZahl++; a.MeisterSumme += abstand; a.MeisterQuadrat += abstand * abstand;
        if (p.Meister > p.Halten) a.MeisterBesser++;
        a.Paare.Add(p);
        return Entscheiden(a, jetzt, wuerfel);
    }

    /// <summary>Entscheidet das Duell, wenn genug Aktien da sind. Auch nach einem Ausfall nötig: Dann reicht vielleicht schon, was da ist.</summary>
    public static bool Entscheiden(Arena a, long jetzt, Random wuerfel)
    {
        var n = a.Paare.Count;
        if (n < 2 || n < Ziel(a)) return false;
        var (vorsprung, fehler) = Vorsprung(a);
        if (!a.Endkampf && vorsprung > 0)
        {
            // Der Vorkampf hat ausgesucht, seine Zahlen sind damit geschönt. Der Endkampf beginnt bei null, auf anderen Aktien.
            (a.Endkampf, a.Runde, a.Vorher) = (true, 0, [.. a.Paare.Select(x => x.Symbol)]);
            a.Paare.Clear();
            return false;
        }
        var teile = a.Paare.Select(x => x.Symbol).Distinct().Count();
        var sieg = a.Endkampf && teile >= MindestTeile && vorsprung > 0 && vorsprung >= GrenzeFuer(teile) * fehler;
        if (a.Endkampf && !sieg && a.Runde < Staende(a).Length - 1 && vorsprung > fehler) { a.Runde++; return false; }

        a.Verlauf.Add(new(jetzt, a.Nr, a.Gegner!, a.Meister, a.Endkampf, n, vorsprung, fehler, sieg));
        if (a.Verlauf.Count > 200) a.Verlauf.RemoveAt(0);
        if (sieg)
        {
            (a.Meister, a.Seit, a.MeisterZahl, a.MeisterSumme, a.MeisterQuadrat, a.MeisterBesser) = (a.Gegner!, jetzt, 0, 0, 0, 0);
            a.Titel++;
            a.Kontrolle.Clear();
        }
        NeuesDuell(a, wuerfel);
        return true;
    }

    private static void NeuesDuell(Arena a, Random wuerfel)
    {
        a.Wartend.RemoveAll(x => Kennung(x) == Kennung(a.Meister));
        Dictionary<string, string> gegner;
        if (a.Wartend.Count > 0) { gegner = a.Wartend[0]; a.Wartend.RemoveAt(0); }
        else if (Buendeln(a, [.. a.Alle?.Invoke() ?? a.Verlauf]) is { } buendel) (gegner, a.BuendelNr) = (buendel, a.Nr + 1);
        else gegner = Vorschlagen(a, wuerfel);
        (a.Gegner, a.Endkampf, a.Runde, a.Nr) = (gegner, false, 0, a.Nr + 1);
        a.Vorher.Clear();
        a.Fehlt.Clear();
        a.Paare.Clear();
        a.Gesehen.Clear();
    }

    // ───────────────────────────── Zustand ─────────────────────────────

    private sealed class Lauf
    {
        public string Nutzer { get; set; } = "";
        public bool Aktiv { get; set; }
        public long Beginn { get; set; }
        public string Liste { get; set; } = "alle";
        public string ListenName { get; set; } = "";
        public string Takt { get; set; } = "wechsel";
        public int Instanzen { get; set; } = 20;
        /// <summary>Angehalten: Es rechnet nichts, der Lauf bleibt aber bestehen, auch über einen Neustart.</summary>
        public bool Pausiert { get; set; }
        /// <summary>Nummern der Rechenstränge, die der Nutzer einzeln abgebrochen hat.</summary>
        public HashSet<int> Aus { get; set; } = [];
        public string Zeit { get; set; } = "";
        /// <summary>Warum er von selbst aufgehört hat.</summary>
        public string? Hinweis { get; set; }
        // Live-Stand und Endstand dieses Laufs
        public long Ende { get; set; }
        public int Zahl { get; set; }
        public double SummeMeister { get; set; }
        public double SummeGegner { get; set; }
        public double SummeHalten { get; set; }
        public int MeisterBesser { get; set; }
        public int GegnerBesser { get; set; }
        public int Duelle { get; set; }
        public int Titel { get; set; }
        /// <summary>Nach so vielen Duellen ohne neuen Meister hört der Lauf auf (je Aktie und Takt), 0 = nie. Bis zum 27.12.2026 gab es das nicht.</summary>
        public int Geduld { get; set; }
        public int OhneTitel { get; set; }
    }
    /// <summary>Steht auch im Wissen des Assistenten.</summary>
    public const int GeduldVorgabe = 40;
    /// <summary>Fair = gerechnet wird schon gegen „gleich viel gehalten“ (seit dem 28.12.2026).</summary>
    private sealed class Ablage { public bool Fair { get; set; } public Dictionary<string, string> Namen { get; set; } = []; public Dictionary<string, Dictionary<string, string>> Gruppen { get; set; } = []; public Lauf? Lauf { get; set; } public Lauf? Zweiter { get; set; } public Dictionary<string, Arena> Arenen { get; set; } = []; }
    private sealed record Laufend(string Nutzer, string Symbol, string Name, string Takt, string Liste, string Zeit, long Seit, bool Endkampf, string Balken, (Lauf Lauf, int Nummer)? Strang, CancellationTokenSource Stopp);

    private readonly string _ordner = konfiguration["Boerse:MarathonOrdner"] ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "marathon");
    private string Datei => Path.Combine(_ordner, "meister.json");
    private readonly Lock _schloss = new();
    private readonly SemaphoreSlim _start = new(0, 1);
    private readonly ConcurrentDictionary<string, Laufend> _laufend = new();
    private readonly Dictionary<string, CancellationTokenSource> _duelle = [];
    /// <summary>Aktie, Takt und Endtag, deren Kurse schon da sind: Damit geht es weiter, solange der Kursdienst bremst.</summary>
    private readonly ConcurrentDictionary<(string Symbol, string Takt, int Zurueck, string Zeit), string> _da = new();
    /// <summary>Arenen, bei denen das neueste Halbjahr nicht zu rechnen war. Dann eben ohne Kontrolle, statt es endlos zu versuchen.</summary>
    private readonly HashSet<string> _ohneKontrolle = [];
    /// <summary>Aktien einer Gruppe, deren Kursgeschichte nicht reicht. Die anderen rechnen ohne sie weiter.</summary>
    private readonly HashSet<string> _ohneKurse = [];
    private Ablage? _ablage;
    private readonly Dictionary<Lauf, CancellationTokenSource> _stopps = [];
    private DateTimeOffset _warteBis;

    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Beim ersten Zugriff von der Platte. Nur unter _schloss.</summary>
    private Ablage Alles
    {
        get
        {
            if (_ablage is not null) return _ablage;
            try { if (File.Exists(Datei)) _ablage = JsonSerializer.Deserialize<Ablage>(File.ReadAllText(Datei)); }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                logger.LogWarning(ex, "Meister: gespeicherter Stand unlesbar");
                try { File.Copy(Datei, Datei + ".kaputt", overwrite: true); } catch (IOException) { /* dann ohne Kopie */ }
            }
            _ablage ??= new();
            // Ältere Stränge kennen neue Schrauben noch nicht: Dort galt der Ausgangswert.
            foreach (var a in _ablage.Arenen.Values)
                foreach (var strang in a.Verlauf.SelectMany(x => new[] { x.Gegner, x.Meister }).Concat(a.Wartend).Append(a.Meister).Append(a.Gegner ?? []))
                    if (strang.Count > 0) foreach (var x in Schrauben) strang.TryAdd(x.Id, x.Werte[0].Wert);
            // Bis zum 27.12.2026 gab es nur einen Meister je Takt. Er gehört zu der Liste, mit der er gefunden wurde.
            foreach (var k in _ablage.Arenen.Keys.Where(x => !x.EndsWith(ArenaId("", _ablage.Arenen[x].Takt, _ablage.Arenen[x].Liste, _ablage.Arenen[x].Zeit))).ToArray())
            {
                var a = _ablage.Arenen[k];
                if (_ablage.Lauf is { } l) (a.Liste, a.ListenName) = (l.Liste, l.ListenName.Length > 0 ? l.ListenName : a.ListenName);
                _ablage.Arenen.Remove(k);
                _ablage.Arenen[$"{k}|{a.Liste}"] = a;
            }
            // Seit dem 28.12.2026 zählt „gegen gleich viel gehalten“. Die Meister bleiben, ihr laufendes Duell beginnt neu: Zwei Maße in einem Duell gingen nicht.
            if (!_ablage.Fair)
            {
                foreach (var a in _ablage.Arenen.Values)
                {
                    a.Gegner = null;
                    a.Kontrolle.Clear();   // rechnet sich von selbst neu, dann mit Monaten
                    var seine = a.Letzte.Where(x => x.Ts >= a.Seit && x.FairMeister is not null).ToArray();
                    (a.MeisterZahl, a.MeisterSumme, a.MeisterQuadrat, a.MeisterBesser) = (seine.Length, seine.Sum(x => Kappen(x.FairMeister!.Value)), seine.Sum(x => Math.Pow(Kappen(x.FairMeister!.Value), 2)), seine.Count(x => x.Meister > x.Halten));
                }
                _ablage.Fair = true;
            }
            // Ein Duell mit einem ausgemusterten Wert endet ohne Ergebnis, sobald die Liste wieder dran ist; ein wartender bekommt den Ausgangswert.
            foreach (var a in _ablage.Arenen.Values)
            {
                foreach (var x in a.Wartend) foreach (var s in Schrauben) if (Ausgemustert(s.Id, x[s.Id])) x[s.Id] = s.Werte[0].Wert;
                if (a.Gegner?.Any(x => Ausgemustert(x.Key, x.Value)) == true) a.Gegner = null;
                // Auch der Meister selbst, sonst erbt ihn jeder Herausforderer und das laufende Duell fiele bei jedem Neustart weg
                foreach (var s in Schrauben) if (Ausgemustert(s.Id, a.Meister[s.Id])) a.Meister[s.Id] = s.Werte[0].Wert;
            }
            return _ablage;
        }
    }

    private void Sichern()
    {
        try
        {
            Directory.CreateDirectory(_ordner);
            File.WriteAllText(Datei + ".neu", JsonSerializer.Serialize(Alles));
            File.Move(Datei + ".neu", Datei, overwrite: true);
        }
        catch (IOException ex) { logger.LogWarning(ex, "Meister: Stand nicht gespeichert"); }
    }

    private static string ArenaId(string nutzer, string takt, string liste, string zeit) => $"{nutzer}|{takt}|{liste}{(zeit.Length > 0 ? "|" + zeit : "")}";

    private Arena ArenaHolen(string nutzer, string takt, string liste, string zeit, string name, int groesse)
    {
        var id = ArenaId(nutzer, takt, liste, zeit);
        if (!Alles.Arenen.TryGetValue(id, out var a))
        {
            Alles.Arenen[id] = a = new() { Takt = takt, Liste = liste, Zeit = zeit, Seit = Jetzt };
            // Eine neue Arena beginnt bei dem, was dieselbe Liste oder alle Aktien schon gefunden haben, und wird von dort aus angepasst.
            if ((Alles.Arenen.GetValueOrDefault(ArenaId(nutzer, takt, liste, "")) is { } eigen && eigen != a ? eigen : Alles.Arenen.GetValueOrDefault(ArenaId(nutzer, takt, "alle", ""))) is { } vorbild && vorbild != a) a.Meister = new(vorbild.Meister);
        }
        // Bei einer Aktie steht hier nur das Kürzel; ihr Name kam beim Starten mit.
        (a.ListenName, a.Groesse) = (!liste.StartsWith(Aktie) ? name : Laeufe.FirstOrDefault(l => l.Liste == liste) is { } l ? l.ListenName : Alles.Namen.GetValueOrDefault(name, name), groesse);
        a.Alle ??= () => Alles.Arenen.Where(x => x.Key.StartsWith(nutzer + "|", StringComparison.Ordinal)).SelectMany(x => x.Value.Verlauf);
        if (a.Gegner is null) NeuesDuell(a, Random.Shared);
        return a;
    }

    // ───────────────────────────── Für die Seite ─────────────────────────────

    public object Starten(string nutzer, JsonObject d)
    {
        string T(string f, string sonst) => d[f] is JsonValue w && w.TryGetValue<string>(out var x) ? x : sonst;
        var (liste, takt) = (T("liste", "alle"), T("takt", "wechsel"));
        var instanzen = d["instanzen"] is JsonValue i && i.TryGetValue<double>(out var z) && double.IsFinite(z) ? (int)Math.Clamp(z, 1, 20) : 20;
        // Die Vorgabe für eine einzelne Aktie sind acht Jahre, so weit reichen Stundenkurse nicht.
        var zeit = ZeitLesen(T("zeit", "") is { Length: > 0 } gewaehlt ? gewaehlt : liste.StartsWith(Aktie) && takt.EndsWith('h') ? takt is "1h" or "2h" ? "0.5" : "1" : "");
        var aktie = liste.StartsWith(Aktie);
        // Die Namen der Aktien für die Anzeige; die Liste selbst kennt nur Kürzel.
        if (aktie && Aktien(liste) is var gruppe && d["namen"] is JsonObject namen)
            lock (_schloss) foreach (var s in gruppe) if (namen[s] is JsonValue nv && nv.TryGetValue<string>(out var n1) && n1.Length is > 0 and <= 80) Alles.Namen[s] = n1;
        var (name, werte) = ListeLesen(liste, zeit);
        if (aktie) (liste, name) = (Aktie + string.Join(',', Aktien(liste)), T("name", name) is { Length: > 0 and <= 80 } n ? n : name);
        // Vorkampf und Endkampf brauchen verschiedene Aktien, sonst prüft sich der Sieger an sich selbst.
        if (!aktie && werte.Count < Mindestens) throw new BoersenFehler($"Für den Live-Modus braucht die Liste mindestens {Mindestens} Aktien");
        if (ArtenFuer(liste, takt, zeit).Length == 0) throw new BoersenFehler(aktie
            ? "Bei einzelnen Aktien gehen 1 bis 4 Stunden und 1 bis 4 Tage. Sonst gibt es zu wenige Kurse zum Lernen und Prüfen"
            : "Diesen Takt gibt es im Live-Modus nicht");
        ZeitPruefen(liste, takt, zeit, werte.Count);
        lock (_schloss)
        {
            var dazu = d["dazu"] is JsonValue dz && dz.TryGetValue<double>(out var ja) && ja > 0;
            if (Alles.Lauf is { Aktiv: true } l)
            {
                if (l.Nutzer != nutzer) throw new BoersenFehler("Gerade läuft der Live-Modus eines anderen Spielers");
                if (!dazu) throw new BoersenFehler("Der Live-Modus läuft schon");
                if (Alles.Zweiter is { Aktiv: true }) throw new BoersenFehler("Es laufen schon zwei. Brich erst einen ab.");
                // Beide säßen sonst am selben Duell und zählten sich die Ergebnisse doppelt.
                if (l.Zeit == zeit.Id && Teile(l.Liste).Intersect(Teile(liste)).Any() && ArtenFuer(l.Liste, l.Takt, zeit).Select(x => x.Takt).Intersect(ArtenFuer(liste, takt, zeit).Select(x => x.Takt)).Any())
                    throw new BoersenFehler("Genau das rechnet schon. Nimm andere Aktien, einen anderen Takt oder eine andere Zeitspanne.");
            }
            else { _ohneKurse.Clear(); Alles.Zweiter = null; }
            var neuer = new Lauf { Nutzer = nutzer, Aktiv = true, Beginn = Math.Max(Jetzt, (Alles.Lauf?.Beginn ?? 0) + 1), Liste = liste, ListenName = name, Takt = takt, Zeit = zeit.Id, Instanzen = instanzen,
                Geduld = d["geduld"] is JsonValue gd && gd.TryGetValue<double>(out var geduldig) && double.IsFinite(geduldig) ? (int)Math.Clamp(geduldig, 0, 1000) : GeduldVorgabe };
            if (Alles.Lauf is { Aktiv: true }) Alles.Zweiter = neuer; else Alles.Lauf = neuer;
            var teile = Teile(liste);
            if (teile.Length > 1) { if (!Alles.Gruppen.TryGetValue(nutzer, out var meine)) Alles.Gruppen[nutzer] = meine = []; meine[liste] = name; }
            // Ergebnisse aus dem Verlauf treten der Reihe nach als Erste an, jedes nur bei seiner Aktie. Sie müssen den Meister schlagen wie jeder andere: Ihr guter Prüfteil war nur einer.
            var ergebnisse = d["ergebnisse"] is JsonArray viele ? viele.OfType<JsonObject>().Take(200).ToArray() : d["ergebnis"] is JsonObject eines ? [eines] : [];
            bool Fuer(JsonObject e, string teil) => teile.Length == 1 || e["symbole"] is JsonArray sy && sy.Any(x => x is JsonValue v && v.TryGetValue<string>(out var s) && Aktie + s == teil);
            if (takt != "wechsel" && ergebnisse.Length > 0) foreach (var teil in teile)
            {
                var a = ArenaHolen(nutzer, takt, teil, zeit.Id, aktie ? teil[Aktie.Length..] : name, werte.Count);
                var neue = ergebnisse.Where(e => Fuer(e, teil)).Select(AusErgebnis).Where(x => Kennung(x) != Kennung(a.Meister)).ToArray();
                if (neue.Length > 0)
                {
                    // Ein Bündel, das noch nichts gerechnet hat, darf nach den Ergebnissen gleich wieder antreten
                    if (a.BuendelNr == a.Nr && a.Runde == 0 && a.Vorher.Count == 0 && a.Paare.Count == 0) a.BuendelNr = 0;
                    a.Wartend = [.. neue.Concat(a.Wartend).DistinctBy(Kennung)];
                    NeuesDuell(a, Random.Shared);
                }
            }
            Sichern();
        }
        Wecken();
        return new { ok = true };
    }

    public object Stoppen(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, d["lauf"] is JsonValue w && w.TryGetValue<double>(out var b) ? (long)b : 0) is not { Aktiv: true } l) return new { ok = true };
            (l.Aktiv, l.Ende) = (false, Jetzt);
            Aufruecken();
            Sichern();
            _stopps.GetValueOrDefault(l)?.Cancel();
        }
        return new { ok = true };
    }

    /// <summary>Hält alle Rechenstränge sofort an. Angefangene Vergleiche verfallen, Meister, Duelle und fertige Vergleiche bleiben.</summary>
    public object Pausieren(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, LaufNummer(d)) is not { Aktiv: true, Pausiert: false } l) return new { ok = true };
            l.Pausiert = true;
            Sichern();
            _stopps.GetValueOrDefault(l)?.Cancel();
        }
        return new { ok = true };
    }

    /// <summary>Macht nach dem Anhalten weiter. Mit „alle“ rechnen auch die einzeln abgebrochenen Stränge wieder.</summary>
    public object Fortsetzen(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Meiner(nutzer, LaufNummer(d)) is not { Aktiv: true } l) throw new BoersenFehler("Dieser Lauf ist schon zu Ende");
            l.Pausiert = false;
            if (d["alle"] is JsonValue w && w.TryGetValue<double>(out var ja) && ja > 0) l.Aus.Clear();
            Sichern();
        }
        Wecken();
        return new { ok = true };
    }

    /// <summary>Bricht einen Rechenstrang ab und lässt ihn aus. Seine Aktie darf ein anderer noch einmal rechnen, damit im Duell nichts fehlt.</summary>
    public object StrangAbbrechen(string nutzer, JsonObject d)
    {
        var id = d["strang"] is JsonValue w && w.TryGetValue<string>(out var s) ? s : "";
        lock (_schloss)
        {
            // Schon fertig: Dann rechnet der Strang inzwischen etwas anderes, das wollte niemand abbrechen.
            if (!_laufend.TryGetValue(id, out var x) || x.Nutzer != nutzer || x.Strang is not { } strang) return new { ok = true, schonFertig = true };
            strang.Lauf.Aus.Add(strang.Nummer);
            Sichern();
            try { x.Stopp.Cancel(); } catch (ObjectDisposedException) { /* gerade fertig geworden */ }
        }
        return new { ok = true };
    }

    private static long LaufNummer(JsonObject d) => d["lauf"] is JsonValue w && w.TryGetValue<double>(out var b) ? (long)b : 0;

    /// <summary>Vergisst Meister und Wissen einer Aktienliste.</summary>
    public object Leeren(string nutzer, JsonObject d)
    {
        lock (_schloss)
        {
            if (Laeufe.Any(l => l.Aktiv && l.Nutzer == nutzer) || _laufend.Values.Any(x => x.Nutzer == nutzer))
                throw new BoersenFehler("Es wird noch gerechnet. Brich den Live-Modus erst ab.");
            var liste = d["liste"] is JsonValue w && w.TryGetValue<string>(out var x1) ? x1 : "";
            var zeit = d["zeit"] is JsonValue w2 && w2.TryGetValue<string>(out var x2) ? x2 : "";
            var teile = Teile(liste);
            foreach (var k in Alles.Arenen.Where(x => teile.Any(t => x.Key == ArenaId(nutzer, x.Value.Takt, t, zeit))).Select(x => x.Key).ToArray()) Alles.Arenen.Remove(k);
            Sichern();
        }
        return new { ok = true };
    }

    /// <summary>Rechnet eine Aktie mit dem Meister dieser Arena bis heute und legt sie als Fonds an. Ein Versuch, kein Aussuchen.</summary>
    public async Task<object> AlsFondsAsync(string nutzer, JsonObject d, CancellationToken ende)
    {
        string T(string f) => d[f] is JsonValue w && w.TryGetValue<string>(out var x) ? x : "";
        var symbol = BoersenKurse.SymbolPruefen(T("symbol"));
        var (r, name, titel, seed) = await RechnenAsync(nutzer, d, symbol, 0, 0, ende);
        var fonds = (JsonObject)r["fonds"]!.DeepClone();
        fonds["notiz"] = $"Aus dem Live-Modus, {(titel > 0 ? "Meister" : "Ausgangseinstellung")} von {name}, Seed {seed}. Einmal neu gerechnet bis heute.";
        if (d["nurRegeln"] is not null) return new { fonds };
        return await spiel.FondsAsync(nutzer, fonds);
    }

    /// <summary>„Auf Zeitspanne prüfen“ mit dem Meister: dieselbe Aktie, dieselbe Zeitspanne, aber mit seiner Einstellung statt mit eigenen Sätzen.</summary>
    public async Task<object> PruefenAsync(string nutzer, JsonObject d, CancellationToken ende)
    {
        string T(string f) => d[f] is JsonValue w && w.TryGetValue<string>(out var x) ? x : "";
        var zeit = ZeitLesen(T("spanne"));
        var (r, name, titel, seed) = await RechnenAsync(nutzer, d, BoersenKurse.SymbolPruefen(T("symbol")), zeit.Jahre, zeit.Zurueck, ende, true);
        var p = r["fonds"]!["pruefung"]!;
        return new { von = (double)r["fonds"]!["von"]!, bis = (double)r["fonds"]!["bis"]!, meister = titel > 0 ? $"Meister von {name}" : $"Ausgangseinstellung von {name}", seed, pruef = (double)p["ertrag"]!, halten = (double)p["haltenErtrag"]!, handel = (int)p["kaeufe"]! + (int)p["verkaeufe"]!,
            rueckschlag = (double)p["rueckschlag"]!, gebuehren = (double)p["gebuehrenAnteil"]!, diagramm = r["diagramm"], grundstock = r["grundstock"] };
    }

    /// <summary>Eine Aktie einmal mit dem jetzigen Meister der genannten Arena; jahre 0 = die Länge der Arena.</summary>
    private async Task<(JsonNode R, string Name, int Titel, int Seed)> RechnenAsync(string nutzer, JsonObject d, string symbol, double jahre, int zurueck, CancellationToken ende, bool pruefen = false)
    {
        string T(string f) => d[f] is JsonValue w && w.TryGetValue<string>(out var x) ? x : "";
        Dictionary<string, string> meister; string takt, name; int titel;
        lock (_schloss)
        {
            var a = Alles.Arenen.GetValueOrDefault(ArenaId(nutzer, T("takt"), T("liste"), T("zeit"))) ?? throw new BoersenFehler("Diesen Meister gibt es nicht mehr");
            (meister, takt, name, titel) = (new(a.Meister), a.Takt, a.ListenName, a.Titel);
            if (jahre <= 0) jahre = Math.Min(10, ArtenFuer(a.Liste, a.Takt, ZeitLesen(a.Zeit)).Select(x => x.Jahre).First());
        }
        // Beim Prüfen soll dieselbe Eingabe immer dieselbe Zahl ergeben: Der Start hängt dann nur an Aktie und Takt.
        var seed = pruefen ? 1 + (int)(symbol.Concat(takt).Aggregate(17u, (h, z) => h * 31 + z) % 899_999) : Random.Shared.Next(1, 900_000);
        var geld = pruefen && d["startgeld"] is JsonValue g && g.TryGetValue<double>(out var b) && b is >= 100 and <= 1e9 ? b : 10000;
        var r = await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(nutzer), new()
        {
            ["symbol"] = symbol, ["takt"] = takt, ["jahre"] = jahre, ["seed"] = seed, ["zurueck"] = zurueck, ["startgeld"] = geld, ["meister"] = new JsonObject(meister.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value))),
        }, Path.Combine(_ordner, "kurse"), true, -1, "live|einzeln|" + nutzer, ende, "meisterfonds");
        return (r, name, titel, seed);
    }

    private static object[] Zeigen(Dictionary<string, string> s, Dictionary<string, string>? gegen) => [.. Schrauben.Select(x => new
    {
        id = x.Id, name = x.Name, wert = x.Werte.FirstOrDefault(w => w.Wert == s.GetValueOrDefault(x.Id)).Text ?? s.GetValueOrDefault(x.Id),
        neu = gegen is not null && gegen.GetValueOrDefault(x.Id) != s.GetValueOrDefault(x.Id),
        vorher = gegen is null ? null : x.Werte.FirstOrDefault(w => w.Wert == gegen.GetValueOrDefault(x.Id)).Text,
    })];

    /// <param name="liste">Welche Liste die Seite gerade ausgewählt hat. Läuft etwas, gilt dessen Liste.</param>
    /// <param name="ordnung">Wie der Verlauf geordnet ist: neu, pruef (Wertsteigerung) oder unterschied (Abstand zum Halten).</param>
    /// <param name="wer">Wessen Ergebnis dabei zählt: meister oder gegner.</param>
    /// <param name="einmal">Je Aktie nur die oberste Zeile dieser Ordnung. Nicht bei einer einzelnen Aktie, dort sind die Zeilen ihre Zeitabschnitte.</param>
    public object Stand(string nutzer, string? liste = null, string? ordnung = null, string? wer = null, bool positiv = false, string? zeit = null, bool alle = false, bool einmal = false, long beginn = 0)
    {
        double Wert(Paar p) => wer == "gegner" ? p.Gegner : p.Meister;
        IEnumerable<Paar> Geordnet(Arena a)
        {
            var z = a.Letzte.AsEnumerable().Reverse().Where(x => !positiv || Wert(x) > 0);
            z = ordnung == "pruef" ? z.OrderByDescending(Wert) : ordnung == "unterschied" ? z.OrderByDescending(x => Wert(x) - x.Halten) : z;
            return einmal && (!a.Liste.StartsWith(Aktie) || Teile(liste ?? "alle").Length > 1) ? z.DistinctBy(x => x.Symbol.Split('@')[0]) : z;
        }
        IEnumerable<Duell> Duelle(Arena a)
        {
            var z = a.Verlauf.AsEnumerable().Reverse().Where(x => !positiv || x.Vorsprung > 0);
            return ordnung is "pruef" or "unterschied" ? z.OrderByDescending(x => x.Vorsprung) : z;
        }
        lock (_schloss)
        {
            var lauf = Alles.Lauf;
            var meiner = Meiner(nutzer, beginn);
            // Was der andere Lauf rechnet, steht nur bei ihm.
            var anderer = meiner is { Aktiv: true } && !alle ? Laeufe.FirstOrDefault(x => x.Aktiv && x.Nutzer == nutzer && !ReferenceEquals(x, meiner)) : null;
            // Der Verlauf fragt mit „alle“ auch nach einem beendeten Lauf, während ein anderer rechnet: Dann gilt die gefragte Liste.
            if (meiner is { Aktiv: true } && !(alle && beginn > 0 && meiner.Beginn != beginn)) (liste, zeit) = (meiner.Liste, meiner.Zeit);
            zeit ??= "";
            var teile = Teile(liste ?? "alle");
            var gruppen = Alles.Gruppen.GetValueOrDefault(nutzer) ?? [];
            var eigene = Alles.Arenen.Where(x => x.Key == ArenaId(nutzer, x.Value.Takt, x.Value.Liste, x.Value.Zeit)).Select(x => x.Value).ToArray();
            var rechnet = _laufend.Values.Where(x => x.Nutzer == nutzer).ToArray();
            return new
            {
                jetzt = Jetzt, fremd = lauf is { Aktiv: true } && lauf.Nutzer != nutzer,
                beide = Laeufe.Where(x => x.Nutzer == nutzer).Select(x => new { x.Aktiv, x.Beginn, x.Ende, x.Liste, x.ListenName, x.Zeit, x.Takt, x.Instanzen, x.Pausiert }).ToArray(),
                lauf = meiner is null ? null : new { meiner.Aktiv, meiner.Beginn, meiner.Liste, meiner.ListenName, meiner.Zeit, meiner.Takt, meiner.Instanzen, meiner.Pausiert, aus = meiner.Aus.Count, meiner.Hinweis, meiner.Ende,
                    stand = meiner.Zahl == 0 ? null : new { meiner.Zahl, meister = meiner.SummeMeister / meiner.Zahl, gegner = meiner.SummeGegner / meiner.Zahl, halten = meiner.SummeHalten / meiner.Zahl,
                        meiner.MeisterBesser, meiner.GegnerBesser, meiner.Duelle, meiner.Titel } },
                warten = Math.Max(0, (_warteBis - DateTimeOffset.UtcNow).TotalSeconds),
                grenze = Grenze, mindestens = Mindestens,
                zeiten = eigene.Where(x => teile.Contains(x.Liste)).Select(x => x.Zeit).Distinct().ToArray(),
                listen = eigene.Select(x => x.Liste).Distinct().ToArray(),
                aktien = eigene.Where(x => x.Liste.StartsWith(Aktie) && !x.Liste.Contains(',')).Select(x => new { x.Liste, x.ListenName }).DistinctBy(x => x.Liste).Concat(gruppen.Select(x => new { Liste = x.Key, ListenName = x.Value })).ToArray(),
                arenen = eigene.Where(x => anderer is null || !Zustaendig(anderer, x)).Where(x => teile.Contains(x.Liste) && x.Zeit == zeit && (teile.Length == 1 || meiner is not { Aktiv: true } || x.Takt == meiner.Takt) || rechnet.Any(y => y.Liste == x.Liste && y.Takt == x.Takt && y.Zeit == x.Zeit))
                    .OrderBy(x => !teile.Contains(x.Liste)).ThenBy(x => x.Takt, StringComparer.Ordinal).ThenBy(x => x.ListenName, StringComparer.Ordinal).Select(a =>
                {
                    var (vorsprung, fehler) = Vorsprung(a);
                    var mittel = a.MeisterZahl > 0 ? a.MeisterSumme / a.MeisterZahl : 0;
                    return new
                    {
                        takt = a.Takt, taktName = BoersenTakt.Lesen(a.Takt).Name, a.Liste, a.ListenName, a.Zeit, zeitText = ZeitText(a.Liste, a.Takt, ZeitLesen(a.Zeit)), a.Seit, a.Titel, a.Gesamt,
                        meister = Zeigen(a.Meister, Ausgang),
                        abstand = new
                        {
                            zahl = a.MeisterZahl, mittel, besser = a.MeisterZahl > 0 ? 100.0 * a.MeisterBesser / a.MeisterZahl : 0,
                            fehler = a.MeisterZahl > 1 ? Math.Sqrt(Math.Max(0, a.MeisterQuadrat / a.MeisterZahl - mittel * mittel) / (a.MeisterZahl - 1)) : 0,
                        },
                        duell = a.Gegner is null ? null : new
                        {
                            a.Nr, a.Endkampf, buendel = a.BuendelNr == a.Nr, paare = a.Paare.Count, grenze = GrenzeFuer(Math.Max(MindestTeile, a.Paare.Select(x => x.Symbol).Distinct().Count())), ziel = Ziel(a), staende = Staende(a), vorkampf = VorkampfLaenge(a),
                            vorsprung, fehler, gegner = Zeigen(a.Gegner, a.Meister),
                        },
                        laufend = rechnet.Where(x => x.Liste == a.Liste && x.Takt == a.Takt && x.Zeit == a.Zeit).OrderBy(x => x.Seit).Select(x =>
                        {
                            var zwischen = BoersenTief.Zwischen.GetValueOrDefault(x.Balken);
                            return new { strang = x.Strang is null ? null : x.Balken[(x.Balken.IndexOf('|') + 1)..], x.Symbol, x.Name, x.Seit, x.Endkampf, stand = BoersenFortschritt.Lesen(x.Balken), meister = (double?)zwischen?["meister"], halten = (double?)zwischen?["halten"] };
                        }).ToArray(),
                        letzte = Geordnet(a).Take(alle ? int.MaxValue : Math.Max(15, 100 / teile.Length)).ToArray(), letzteZahl = a.Letzte.Count, letztePositiv = a.Letzte.Count(x => Wert(x) > 0), jahre = ArtenFuer(a.Liste, a.Takt, ZeitLesen(a.Zeit)).Select(x => x.Jahre).FirstOrDefault(),
                        verlauf = Duelle(a).Take(Math.Max(8, 40 / teile.Length)).Select(x => new { x.Ts, x.Nr, x.Endkampf, x.Paare, x.Vorsprung, x.Fehler, x.Sieg, gegner = Zeigen(x.Gegner, x.Meister) }).ToArray(),
                        wartend = a.Wartend.Count,
                        aktie = a.Liste.StartsWith(Aktie), abschnittTage = a.Liste.StartsWith(Aktie) && AbschnittTage(ZeitLesen(a.Zeit)) is var kurz && kurz < HalbjahrTage ? kurz : 0, kontrolle = a.Kontrolle.Count == 0 ? null : new
                        {
                            zahl = a.Kontrolle.Count, meister = a.Kontrolle.Average(x => x.Meister), ausgang = a.Kontrolle.Average(x => x.Gegner), halten = a.Kontrolle.Average(x => x.Halten),
                        },
                        siege = a.Verlauf.Count(x => x.Sieg), duelle = a.Verlauf.Count, ohneTitel = a.Verlauf.AsEnumerable().Reverse().TakeWhile(x => !x.Sieg).Count(),
                        kurse = Kurse(a),   // für die Vergleichszeile „alle Kurse zusammen nur gehalten“
                        // Beides nur zur Ansicht
                        haltenAbstand = a.Letzte.Where(x => x.Ts >= a.Seit).Select(x => (double?)Kappen(x.Meister - x.Halten)).Average(), vier = VierMonate(a),
                    };
                }).ToArray(),
            };
        }
    }

    // ───────────────────────────── Die Arbeit ─────────────────────────────

    private void Wecken() { if (_start.CurrentCount == 0) try { _start.Release(); } catch (SemaphoreFullException) { /* schon geweckt */ } }

    protected override async Task ExecuteAsync(CancellationToken ende)
    {
        await Task.Yield();
        // Kurse gelten einen Tag; ältere räumt jeder Start weg.
        try { if (Directory.Exists(Path.Combine(_ordner, "kurse"))) foreach (var x in Directory.EnumerateFiles(Path.Combine(_ordner, "kurse"))) if (File.GetLastWriteTimeUtc(x) < DateTime.UtcNow.AddDays(-2)) File.Delete(x); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* beim nächsten Start */ }
        bool weiter;
        lock (_schloss) weiter = Laeufe.Any(x => x.Aktiv);
        var arbeiten = new List<Task>();
        try
        {
            // Nach einem Neustart erst die Seite hochkommen lassen, dann weiterrechnen.
            if (weiter) { await Task.Delay(9000, ende); Wecken(); }
            while (!ende.IsCancellationRequested)
            {
                await _start.WaitAsync(ende);
                arbeiten.RemoveAll(x => x.IsCompleted);
                lock (_schloss)
                    foreach (var l in Laeufe)
                        if (l.Aktiv && !l.Pausiert && !_stopps.ContainsKey(l))
                        {
                            var stopp = _stopps[l] = CancellationTokenSource.CreateLinkedTokenSource(ende);
                            arbeiten.Add(Task.Run(() => LaufenAsync(l, stopp), CancellationToken.None));
                        }
            }
        }
        catch (OperationCanceledException) { }
        finally { await Task.WhenAll(arbeiten); }
    }

    private async Task LaufenAsync(Lauf lauf, CancellationTokenSource stopp)
    {
        try
        {
            // Von hinten, also zuerst CPU 2: Bei halber Kraft bleibt die CPU der Website frei.
            await Task.WhenAll(Enumerable.Range(0, lauf.Instanzen).Select(async n =>
            {
                await Task.Delay(n * 700, stopp.Token);
                while (true)
                {
                    // Rechnet ein zweiter mit, setzt die Hälfte der Spuren aus, jeweils nach ihrem angefangenen Vergleich.
                    if (Dran(lauf, n)) await DuelleAsync(lauf.Nutzer, lauf.Liste, lauf.Takt, lauf.Zeit, BoersenTief.RechenPlaetze.Length - 1 - n, long.MaxValue, stopp.Token, () => Dran(lauf, n), (lauf, n));
                    await Task.Delay(1500, stopp.Token);
                }
            }));
        }
        catch (OperationCanceledException) { /* abgebrochen oder Neustart */ }
        catch (Exception ex) { logger.LogError(ex, "Live-Modus abgebrochen"); lock (_schloss) (lauf.Aktiv, lauf.Ende) = (false, Jetzt); }
        await stopp.CancelAsync();   // nach einem Fehler sollen auch die übrigen Spuren aufhören
        lock (_schloss)
        {
            _stopps.Remove(lauf);
            Aufruecken();
            Sichern();
            if (lauf is { Aktiv: true, Pausiert: false }) Wecken();   // fortgesetzt, ehe das Anhalten fertig war
        }
    }

    /// <summary>So viele der 20 Plätze bekommt ein Lauf, wenn ein anderer mitrechnet: mindestens die Hälfte, mehr nur, wenn der andere sie nicht braucht.</summary>
    internal static int Anteil(int eigene, int andere) => andere <= 0 ? eigene : Math.Min(eigene, Math.Max(10, 20 - andere));
    private bool Dran(Lauf lauf, int nummer) { lock (_schloss) return !lauf.Aus.Contains(nummer) && nummer < Anteil(lauf.Instanzen, Laeufe.FirstOrDefault(x => x.Aktiv && !x.Pausiert && !ReferenceEquals(x, lauf)) is { } x ? x.Instanzen - x.Aus.Count : 0); }

    internal IEnumerable<CockpitZeile> Cockpit()
    {
        lock (_schloss)
            return [.. Laeufe.Where(l => l.Aktiv).Select(l => new CockpitZeile("⚔️", "Live: Meister gegen Herausforderer", l.Nutzer, l.Pausiert ? $"{l.ListenName}, angehalten" : $"{l.ListenName}, {_laufend.Values.Count(x => ReferenceEquals(x.Strang?.Lauf, l))} Rechnungen gleichzeitig, {l.Duelle} Duelle", Seit: l.Beginn, Zustand: l.Pausiert ? "pause" : "laeuft"))];
    }
    /// <summary>Der erste und, wenn einer dazugenommen wurde, der zweite Lauf. Nur unter _schloss, wie die drei darunter.</summary>
    private Lauf[] Laeufe => [.. new[] { Alles.Lauf, Alles.Zweiter }.OfType<Lauf>()];
    /// <summary>Endet der erste, rückt der zweite nach. Der beendete bleibt dahinter sichtbar.</summary>
    private void Aufruecken() { if (Alles.Lauf is not { Aktiv: true } && Alles.Zweiter is { Aktiv: true }) (Alles.Lauf, Alles.Zweiter) = (Alles.Zweiter, Alles.Lauf); }
    private Lauf? Meiner(string nutzer, long beginn) { var meine = Laeufe.Where(x => x.Nutzer == nutzer).ToArray(); return meine.FirstOrDefault(x => x.Beginn == beginn) ?? meine.FirstOrDefault(); }
    /// <summary>Rechnet dieser Lauf an dieser Arena?</summary>
    private static bool Zustaendig(Lauf l, Arena a) => l.Zeit == a.Zeit && Teile(l.Liste).Contains(a.Liste) && ArtenFuer(l.Liste, l.Takt, ZeitLesen(l.Zeit)).Any(x => x.Takt == a.Takt);

    /// <summary>Eine Spur: rechnet ein Paar nach dem anderen, bis <paramref name="bis"/> oder bis zum Abbruch.</summary>
    private async Task DuelleAsync(string nutzer, string ganze, string takte, string spanne, int platz, long bis, CancellationToken ende, Func<bool>? weiter, (Lauf Lauf, int Nummer)? strang)
    {
        var zeit = ZeitLesen(spanne);
        var aktie = ganze.StartsWith(Aktie);
        var teile = Teile(ganze).Select(x => (Liste: x, Gelesen: ListeLesen(x, zeit))).ToArray();
        var arten = ArtenFuer(ganze, takte, zeit);
        var spur = Guid.NewGuid().ToString("N");
        for (var i = Random.Shared.Next(arten.Length); Jetzt < bis && weiter?.Invoke() != false; i++)
        {
            ende.ThrowIfCancellationRequested();
            var (takt, jahre) = arten[i % arten.Length];
            // Bei einer Gruppe ist die Aktie dran, an der gerade am wenigsten gerechnet wird, bei Gleichstand die mit den wenigsten Ergebnissen.
            var teil = teile[0];
            if (teile.Length > 1) lock (_schloss)
            {
                var offen = teile.Where(x => !_ohneKurse.Contains(x.Liste)).ToArray();
                if (offen.Length == 0) return;
                teil = offen.OrderBy(x => _laufend.Values.Count(y => y.Nutzer == nutzer && y.Liste == x.Liste)).ThenBy(x => Alles.Arenen.GetValueOrDefault(ArenaId(nutzer, takt, x.Liste, zeit.Id))?.Gesamt ?? 0).First();
            }
            var (liste, (listenName, werte)) = teil;
            var gruppe = aktie ? Aktien(liste) : [];
            var bremst = _warteBis > DateTimeOffset.UtcNow;
            var (kontrolle, leer) = (false, false);
            using var eigener = new CancellationTokenSource();   // der Knopf „Abbrechen“ an diesem Strang
            string symbol, name; int zurueck, nr; Dictionary<string, string> meister, gegner; CancellationToken duell;
            lock (_schloss)
            {
                var a = ArenaHolen(nutzer, takt, liste, zeit.Id, listenName, werte.Count);
                bool Frei(string s) => !a.Gesehen.Contains(s) && !a.Fehlt.Contains(s) && !(a.Endkampf && a.Vorher.Contains(s));
                // Wer eine Zeitspanne wählt, bekommt genau sie. Sonst: Tageskurse reichen weit zurück, darum verschiedene Endtage, sonst gewinnt nur, was zur Börse der letzten Monate passt.
                zurueck = zeit.Id.Length > 0 && !aktie ? zeit.Zurueck : aktie || takt.EndsWith('h') ? 0 : 365 * Random.Shared.Next(4);
                (symbol, name) = ("", "");
                if (bremst)
                {
                    var da = _da.Where(x => x.Key.Takt == takt && x.Key.Zeit == zeit.Id && Frei(x.Key.Symbol) && werte.Any(w => w.Symbol == x.Key.Symbol)).ToArray();
                    if (da.Length > 0) { var x = da[Random.Shared.Next(da.Length)]; (symbol, name, zurueck) = (x.Key.Symbol, x.Value, x.Key.Zurueck); }
                }
                else
                {
                    var frei = werte.Where(x => Frei(x.Symbol)).ToArray();
                    // Alle dran gewesen: noch eine Runde mit anderen Seeds. Fehlen auch dann alle, war es wohl der Kursdienst.
                    if (frei.Length == 0) { a.Gesehen.Clear(); frei = [.. werte.Where(x => Frei(x.Symbol))]; }
                    if (frei.Length == 0) { a.Fehlt.Clear(); leer = true; } else (symbol, name) = frei[Random.Shared.Next(frei.Length)];
                }
                (nr, meister, gegner) = (a.Nr, a.Meister, a.Gegner!);
                // Die Kontrolle geht reihum durch die Aktien, jede mindestens einmal.
                int Kontrolliert(string s) => a.Kontrolle.Count(x => x.Symbol == s + "@0") + _laufend.Values.Count(x => x.Liste == liste && x.Zeit == zeit.Id && x.Takt == takt && x.Nutzer == nutzer && x.Symbol == s + "@0");
                var pruefbar = gruppe.Where(s => !_ohneKontrolle.Contains(ArenaId(nutzer, takt, liste, zeit.Id) + "|" + s)).ToArray();
                if (!bremst && pruefbar.Length > 0 && gruppe.Sum(Kontrolliert) < Math.Max(Kontrollen, pruefbar.Length) && pruefbar.MinBy(Kontrolliert) is { } dran)
                    (kontrolle, symbol, name, gegner) = (true, dran + "@0", "Kontrolle, " + (AbschnittTage(zeit) is var tage && tage < HalbjahrTage ? $"neueste {tage} Tage" : "neuestes Halbjahr"), Ausgang);
                else if (symbol.Length > 0) a.Gesehen.Add(symbol);
                var id = ArenaId(nutzer, takt, liste, zeit.Id);
                if (!_duelle.TryGetValue(id, out var quelle)) _duelle[id] = quelle = new();
                duell = quelle.Token;
                if (symbol.Length > 0) _laufend[spur] = new(nutzer, symbol, name, takt, liste, zeit.Id, Jetzt, a.Endkampf, "duell|" + spur, strang, eigener);
            }
            if (symbol.Length == 0) { await Task.Delay(leer ? 30_000 : 1000, ende); continue; }
            // Ist das Duell vorher entschieden, wird der Rest abgebrochen statt umsonst fertig gerechnet.
            // Die Kontrolle gehört zum Meister, nicht zum Duell.
            using var beides = CancellationTokenSource.CreateLinkedTokenSource(ende, eigener.Token, kontrolle ? CancellationToken.None : duell);
            if (aktie) zurueck = kontrolle ? 0 : AbschnittVersatz(zeit) + int.Parse(symbol[(symbol.IndexOf('@') + 1)..]);
            try
            {
                static JsonObject Obj(Dictionary<string, string> s) => new(s.Select(x => KeyValuePair.Create(x.Key, (JsonNode?)x.Value)));
                var d = new JsonObject
                {
                    ["symbol"] = symbol.Split('@')[0], ["takt"] = takt, ["jahre"] = jahre, ["seed"] = Random.Shared.Next(1, 900_000), ["zurueck"] = zurueck,
                    ["meister"] = Obj(meister), ["gegner"] = Obj(gegner),
                };
                if (aktie && AbschnittTage(zeit) is var kurz && kurz < HalbjahrTage) d["pruefTage"] = kurz;
                var r = await BoersenTief.ImProgramm(await spiel.EinstellungenAsync(nutzer), d, Path.Combine(_ordner, "kurse"), true, platz, "duell|" + spur, beides.Token, "duell");
                if (!kontrolle) _da[(symbol, takt, zurueck, zeit.Id)] = name;
                var p = new Paar(Jetzt, symbol, name, (double)r["meister"]!, (double)r["gegner"]!, (double)r["halten"]!, nr, jahre, zurueck, (int)r["handelMeister"]!, (int)r["handelGegner"]!, (double?)r["fairMeister"], (double?)r["fairGegner"], r["monate"]?.Deserialize<double[]>());
                if (kontrolle) lock (_schloss)
                {
                    var a = ArenaHolen(nutzer, takt, liste, zeit.Id, listenName, werte.Count);
                    // Hat der Meister inzwischen gewechselt, gehört das Ergebnis dem alten.
                    if (Kennung(a.Meister) == Kennung(meister)) { a.Kontrolle.Add(p); Sichern(); }
                }
                else Abschluss(a =>
                {
                    var titel = a.Titel;
                    var fertig = Eintragen(a, p, Jetzt, Random.Shared);
                    if (Laeufe.FirstOrDefault(x => x.Aktiv && x.Nutzer == nutzer && x.Liste == ganze && x.Zeit == zeit.Id && x.Takt == takte) is { } l)
                    {
                        l.Zahl++;
                        (l.SummeMeister, l.SummeGegner, l.SummeHalten) = (l.SummeMeister + p.Meister, l.SummeGegner + p.Gegner, l.SummeHalten + p.Halten);
                        if (p.Meister > p.Halten) l.MeisterBesser++;
                        if (p.Gegner > p.Halten) l.GegnerBesser++;
                        if (fertig) l.Duelle++;
                        l.Titel += a.Titel - titel;
                        l.OhneTitel = a.Titel > titel ? 0 : l.OhneTitel + (fertig ? 1 : 0);
                        if (l.Geduld > 0 && l.OhneTitel >= l.Geduld * teile.Length * arten.Length)
                        {
                            (l.Aktiv, l.Ende, l.Hinweis) = (false, Jetzt, $"Von selbst fertig: Nach {l.OhneTitel} Duellen gab es keinen neuen Meister. Mehr Rechnen ändert daran kaum noch etwas.");
                            BoersenNachrichten.Senden(l.Nutzer, $"Live ist fertig: {l.ListenName}", $"Nach {l.OhneTitel} Duellen gab es keinen neuen Meister. Live hat von selbst aufgehört.", "ok", "live");
                            _ = Task.Run(() => { lock (_schloss) _stopps.GetValueOrDefault(l)?.Cancel(); }, CancellationToken.None);
                        }
                    }
                    return fertig;
                });
            }
            catch (OperationCanceledException) when (!ende.IsCancellationRequested)
            {
                // Duell entschieden: weiter mit dem nächsten. Von Hand abgebrochen: Die Aktie bleibt für die anderen Stränge offen.
                if (eigener.IsCancellationRequested && !kontrolle) lock (_schloss)
                    if (ArenaHolen(nutzer, takt, liste, zeit.Id, listenName, werte.Count) is var a && a.Nr == nr) a.Gesehen.Remove(symbol);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Eine Aktie ohne genug Kurse zählt für beide nicht. Der Bremse des Kursdienstes weichen alle Spuren kurz aus.
                var bremse = ex.Message.Contains("Kursdienst bremst") || ex.Message.Contains("nicht erreichbar");
                if (kontrolle) { if (!bremse) lock (_schloss) _ohneKontrolle.Add(ArenaId(nutzer, takt, liste, zeit.Id) + "|" + symbol.Split('@')[0]); }
                else Abschluss(a =>
                {
                    if (bremse) { a.Gesehen.Remove(symbol); return false; }
                    a.Fehlt.Add(symbol);
                    if (aktie && werte.Count - a.Fehlt.Count < MindestHalbjahre && Laeufe.FirstOrDefault(x => x.Aktiv && x.Nutzer == nutzer && x.Liste == ganze && x.Zeit == zeit.Id && x.Takt == takte) is { } l)
                    {
                        if (teile.Length > 1 && teile.Any(x => x.Liste != liste && !_ohneKurse.Contains(x.Liste)))
                        {
                            if (_ohneKurse.Add(liste)) l.Hinweis = $"{(l.Hinweis is { } bisher ? bisher + " " : "")}{a.ListenName} rechnet nicht mit, dafür gibt es zu wenig Kursgeschichte.";
                            a.Fehlt.Clear();
                            a.Gesehen.Clear();
                            return false;
                        }
                        (l.Aktiv, l.Ende, l.Hinweis) = (false, Jetzt, $"{l.ListenName} hat zu wenig Kursgeschichte: Nötig sind mindestens {MindestHalbjahre} {(AbschnittTage(zeit) < HalbjahrTage ? "Prüfabschnitte" : "Halbjahre")} mit gut einem Jahr zum Lernen davor. Nimm eine kürzere Zeitspanne, einen späteren Anfang oder eine ältere Aktie.");
                        a.Fehlt.Clear();
                        a.Gesehen.Clear();
                        _ = Task.Run(() => { lock (_schloss) _stopps.GetValueOrDefault(l)?.Cancel(); }, CancellationToken.None);
                        return false;
                    }
                    return Entscheiden(a, Jetzt, Random.Shared);
                });
                if (bremse) _warteBis = DateTimeOffset.UtcNow.AddSeconds(60);
                else if (ex is not BoersenFehler) logger.LogWarning(ex, "Meister: {Symbol} fehlgeschlagen", symbol);
                await Task.Delay(500, ende);
            }
            finally { _laufend.TryRemove(spur, out _); }

            // Trägt etwas ins laufende Duell ein. Ist es damit entschieden, werden die übrigen Rechnungen dazu abgebrochen.
            void Abschluss(Func<Arena, bool> tun)
            {
                lock (_schloss)
                {
                    var a = ArenaHolen(nutzer, takt, liste, zeit.Id, listenName, werte.Count);
                    if (a.Nr != nr) return;
                    if (tun(a))
                    {
                        var id = ArenaId(nutzer, takt, liste, zeit.Id);
                        var alt = _duelle[id];
                        _duelle[id] = new();
                        // Nicht unter dem Schloss abbrechen: Die anderen Spuren laufen sonst sofort in es hinein.
                        _ = Task.Run(alt.Cancel, CancellationToken.None);
                    }
                    Sichern();
                }
            }
        }
    }
}
