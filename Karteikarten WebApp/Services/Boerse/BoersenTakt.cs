using System.Text.RegularExpressions;

namespace Karteikarten_WebApp.Services.Boerse;

// Der Takt („Aktualisierungsrate“): wie oft der KI-Agent im Probelauf, im Schnell-Training und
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

    [GeneratedRegex(@"^(\d{1,3})\s*(h|d)$", RegexOptions.IgnoreCase)]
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
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var n) || n < 1)
            throw new BoersenFehler("Takt: 5m, 15m, 60m, 1d, 1wk, 1mo – oder eine eigene Zahl wie „4h“ oder „3d“");

        if (m.Groups[2].Value == "h")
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
