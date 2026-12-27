using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

// Der Takt („Aktualisierungsrate“): wie oft der KI-Agent im Probelauf, im Kauftraining und
// beim Antrainieren gefragt wird. Eine Stelle für alle drei, damit überall dieselben Takte gelten.
//
// ───── Woher die Takte kommen ─────
// Der Kursdienst (Yahoo) liefert nur ein paar feste Kerzenabstände: 5m, 15m, 60m, 1d, 1wk, 1mo.
// Alles dazwischen wird hier selbst gebaut, indem mehrere Kerzen zu einer zusammengefasst werden
// („gebündelt“): „alle 4 Stunden“ sind vier Stundenkerzen, „alle 3 Tage“ drei Tageskerzen. Die
// zusammengefasste Kerze öffnet mit der ersten, schließt mit der letzten und nimmt Hoch und Tief
// aus allen – genau so, wie eine Börse eine größere Kerze bilden würde.
//
// ───── Was dabei zu beachten ist ─────
// Gebündelt werden Kerzen, nicht Kalenderzeit. Bei Kryptowährungen (durchgehender Handel) sind
// „4 Stunden“ deshalb wirklich vier Uhrzeit-Stunden. Bei Aktien dauert ein Börsentag nur rund
// sechseinhalb Stunden – „alle 4 Stunden“ heißt dort also knapp zweimal am Tag, und ein Bündel
// kann über Nacht reichen. Das ist kein Fehler, sondern die einzige ehrliche Umrechnung ohne
// erfundene Kurse für die Nacht.
//
// Gezählt wird vom Ende her: Das jüngste Bündel ist immer vollständig, ein angebrochenes Bündel
// fällt ganz am Anfang weg. Sonst wäre die letzte Kerze eine halbe und das Ergebnis geschönt.

public static partial class BoersenTakt
{
    /// <summary>
    /// Ein Takt. <paramref name="Buendel"/> ist die Zahl der Kerzen des Kursdienstes, die zu einem
    /// Takt zusammengefasst werden (1 = unverändert übernehmen).
    /// </summary>
    /// <param name="KalenderSek">
    /// Wie viel Kalenderzeit ein Takt im Schnitt verbraucht – Nächte und Wochenenden eingerechnet.
    /// Nötig, um den Vorlauf der Lerner (in Takten) in einen Zeitraum umzurechnen.
    /// </param>
    /// <param name="MaxLernen">Wie oft ein Lerner in einem Durchlauf höchstens neu lernen darf.</param>
    /// <param name="Tagesliste">true: Für diesen Takt passen die Kandidaten des Tagestakts.</param>
    public readonly record struct Info(
        string Schluessel, string Name, string Intervall, int Buendel,
        double KalenderSek, int MaxTageZurueck, int MaxLernen, bool Tagesliste)
    {
        /// <summary>Feiner als ein Börsentag – dann gehört zu jedem Zeitpunkt auch eine Uhrzeit.</summary>
        public bool Fein => KalenderSek < TagSek;
    }

    /// <summary>Kalenderzeit eines Börsentags in Sekunden (Wochenenden und Feiertage eingerechnet).</summary>
    public const double TagSek = 120_960;
    /// <summary>Kalenderzeit einer Börsenstunde in Sekunden.</summary>
    public const double StundeSek = 12_350;

    /// <summary>Wie lange ein Takt dauert, solange die Börse offen ist. KalenderSek zählt bei feinen Takten die Nächte mit; ab einem Tag passt sie
    /// ohne das Wochenende.</summary>
    public static double SekundenJeTakt(string schluessel)
    {
        var t = Lesen(schluessel);
        return t.Intervall switch { "5m" => 300, "15m" => 900, "30m" => 1800, "60m" or "1h" => 3600, "90m" => 5400, _ => 0 } is > 0 and var s ? s * (double)t.Buendel : t.KalenderSek * 0.7;
    }

    /// <summary>Die festen Takte des Kursdienstes.</summary>
    private static readonly Dictionary<string, Info> Feste = new()
    {
        ["5m"] = new("5m", "5 Minuten", "5m", 1, 1_110, 55, 40, false),
        ["15m"] = new("15m", "15 Minuten", "15m", 1, 3_330, 55, 40, false),
        ["60m"] = new("60m", "1 Stunde", "60m", 1, StundeSek, 700, 40, false),
        ["1d"] = new("1d", "1 Tag", "1d", 1, TagSek, 100_000, 60, true),
        ["1wk"] = new("1wk", "1 Woche", "1wk", 1, 604_800, 100_000, 60, true),
        ["1mo"] = new("1mo", "1 Monat", "1mo", 1, 2_629_800, 100_000, 60, true),
    };

    /// <summary>Höchstens so viele Stunden dürfen zu einem Takt zusammengefasst werden.</summary>
    public const int MaxStunden = 72;
    /// <summary>Höchstens so viele Tage dürfen zu einem Takt zusammengefasst werden.</summary>
    public const int MaxTage = 90;

    /// <summary>
    /// Höchstens so viele Minuten dürfen zu einem Takt zusammengefasst werden. 1200 sind zwanzig
    /// Stunden – genug für die Halbstundenleiter bis 18,5 Stunden. Die eigentliche Grenze ist
    /// ohnehin eine andere: Viertelstundenkerzen gibt es nur 55 Tage weit zurück, und ein Takt
    /// von 18,5 Stunden ergibt darin keine dreißig Takte. Solche Stufen fallen in der Suche von
    /// selbst heraus, mit Grund.
    /// </summary>
    public const int MaxMinuten = 1_200;

    // Vier Stellen vor dem Komma, nicht drei: Die Taktleiter geht bis 18,5 Stunden, und das sind
    // 1110 Minuten. Mit drei Stellen fielen „1050m“ und „1110m“ durch – und weil die Automatik
    // ihre Kandidatenliste einliest, BEVOR sie in den abgefangenen Teil kommt, riss das die ganze
    // Takt-Suche mit sich, mit der Meldung „Takt: 5m, 15m, 60m …“.
    [GeneratedRegex(@"^(\d{1,4}(?:[.,]\d{1,3})?)\s*(m|h|d)$", RegexOptions.IgnoreCase)]
    private static partial Regex EigeneZahl();

    /// <summary>
    /// Liest einen Takt-Schlüssel: einen festen („1d“, „60m“) oder eine eigene Zahl („4h“ = alle
    /// vier Stunden, „3d“ = alle drei Tage). Leer heißt Tagestakt.
    /// </summary>
    public static Info Lesen(string? schluessel)
    {
        var s = (schluessel ?? "").Trim().ToLowerInvariant();
        if (s.Length == 0) s = "1d";
        if (Feste.TryGetValue(s, out var fest)) return fest;

        var m = EigeneZahl().Match(s);
        // Kommazahlen sind erlaubt, damit der Takt in Stunden angegeben werden kann: „0,5h“ sind
        // dreißig Minuten, „1,5h“ neunzig. Punkt und Komma gelten beide.
        if (!m.Success || !double.TryParse(m.Groups[1].Value.Replace(',', '.'),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var zahl) || !(zahl > 0))
            throw new BoersenFehler("Takt: 5m, 15m, 60m, 1d, 1wk, 1mo – oder eine eigene Zahl wie „0,5h“, „4h“ oder „3d“");
        var einheit = m.Groups[2].Value.ToLowerInvariant();

        // ── Stunden mit Komma werden in Minuten umgerechnet ──
        // Ganze Stunden bleiben Stundentakte: Für sie liefert der Kursdienst Stundenkerzen und
        // damit 700 Tage Verlauf. Halbe Stunden gibt es nur aus Viertelstundenkerzen, und die
        // reichen bloß 55 Tage zurück. Das ist kein Schönheitsfehler, sondern die Grenze, bis zu
        // der sich ein halbstündiger Takt überhaupt prüfen lässt.
        if (einheit == "h" && Math.Abs(zahl - Math.Round(zahl)) > 1e-9)
        {
            var minuten = (int)Math.Round(zahl * 60);
            if (minuten % 5 != 0)
                throw new BoersenFehler("Stundentakte in Schritten von fünf Minuten – also 0,25h, 0,5h, 0,75h, 1h …");
            return Lesen($"{minuten}m");
        }

        var n = (int)Math.Round(zahl);
        if (n < 1) throw new BoersenFehler("Der Takt muss größer als null sein");

        // ── Zwischentakte in Minuten ──
        // Gebündelt aus den feinsten Kerzen, die der Kursdienst liefert: 30m sind zwei
        // 15-Minuten-Kerzen, 45m sind drei, 10m zwei Fünfminutenkerzen. Welche Grundlage
        // genommen wird, entscheidet die größere, die glatt aufgeht – je weniger Kerzen
        // gebündelt werden, desto weniger Abfall fällt am Anfang an.
        if (einheit == "m")
        {
            if (Feste.TryGetValue($"{n}m", out var fm)) return fm;
            if (n > MaxMinuten)
                throw new BoersenFehler($"Höchstens {MaxMinuten} Minuten – für größere Abstände den Takt in Stunden angeben");
            // 60 Minuten und Vielfache davon sind Stundentakte, die gibt es schon.
            if (n % 60 == 0) return Lesen($"{n / 60}h");
            var (basis, basisSek) = n % 15 == 0 ? (15, 3_330.0) : n % 5 == 0 ? (5, 1_110.0) : (0, 0.0);
            if (basis == 0)
                throw new BoersenFehler("Minutentakte nur in Schritten von 5 Minuten – etwa 10m, 30m, 45m, 90m");
            // Benannt wird in Stunden, sobald es sich lohnt: „1,5 Stunden“ liest sich besser
            // als „90 Minuten“, und der Nutzer stellt den Takt in Stunden ein.
            var name = n >= 60
                ? $"{(n / 60.0).ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("de-DE"))} Stunden"
                : $"{n} Minuten";
            // ── Die Kalenderzeit kommt aus der STUNDE, nicht aus der Grundkerze ──
            // Die festen Einträge sind verschieden geeicht: 15m rechnet mit 222 Sekunden
            // Kalenderzeit je Minute, 60m mit 205,8 – das eine unterstellt gut neun
            // Börsenstunden am Tag, das andere knapp zehn. Nähme man die Grundkerze, hieße ein
            // Takt aus sechs Viertelstundenkerzen „1,6 Stunden“ statt 1,5, und eine
            // Halbstundenleiter wäre keine. Die Bündelung bleibt davon unberührt – sie zählt
            // Kerzen, nicht Sekunden. Nur die Benennung und die Umrechnung in Tage hängen daran,
            // und dafür ist die Stunde der richtige Maßstab.
            _ = basisSek;
            return new($"{n}m", name, $"{basis}m", n / basis, StundeSek * n / 60.0, 55, 40, false);
        }

        if (einheit == "h")
        {
            if (n == 1) return Feste["60m"];
            if (n > MaxStunden)
                throw new BoersenFehler($"Höchstens {MaxStunden} Stunden – für größere Abstände den Takt in Tagen angeben");
            return new($"{n}h", $"{n} Stunden", "60m", n, StundeSek * n, 700, 40, StundeSek * n >= TagSek);
        }

        if (n == 1) return Feste["1d"];
        if (n > MaxTage)
            throw new BoersenFehler($"Höchstens {MaxTage} Tage – für größere Abstände den Takt „1 Woche“ oder „1 Monat“ wählen");
        return new($"{n}d", $"{n} Tage", "1d", n, TagSek * n, 100_000, 60, true);
    }

    /// <summary>
    /// Fasst je <paramref name="n"/> Kerzen zu einer zusammen. Vom Ende her gezählt: Das jüngste
    /// Bündel ist vollständig, ein angebrochenes fällt am Anfang weg.
    /// </summary>
    public static List<Kerze> Buendeln(List<Kerze> kerzen, int n)
    {
        if (n <= 1 || kerzen.Count < n) return kerzen;
        var rest = kerzen.Count % n;
        var aus = new List<Kerze>((kerzen.Count - rest) / n);
        for (var i = rest; i + n <= kerzen.Count; i += n)
        {
            double hoch = kerzen[i].High, tief = kerzen[i].Low;
            for (var j = i + 1; j < i + n; j++)
            {
                if (kerzen[j].High > hoch) hoch = kerzen[j].High;
                if (kerzen[j].Low < tief) tief = kerzen[j].Low;
            }
            var letzte = kerzen[i + n - 1];
            aus.Add(new Kerze(letzte.Ts, kerzen[i].Open, hoch, tief, letzte.Close, letzte.Pseudo));
        }
        return aus;
    }
}
