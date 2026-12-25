namespace Karteikarten_WebApp.Services.Boerse;

// Die gemeinsame Zeitachse mehrerer Wertpapiere (Korb-Training).
//
// ───── Die Aufgabe ─────
// Umschichten heißt: am selben Tag das eine verkaufen und das andere kaufen. Dafür müssen die
// Kerzen aller Papiere zueinander passen. Auf die Sekunde genau passen sie nie: Die Tageskerze
// trägt die Uhrzeit, zu der *ihre* Börse aufmacht – SAP 08:00 UTC, Apple 14:30, Bitcoin 00:00,
// Sydney sogar 23:00 UTC des Vortags. Verglichen wird deshalb nicht der Zeitpunkt, sondern das
// Fach, in das er fällt: bei Tageskerzen der **Kalendertag am Ort der Börse**, bei Wochen- und
// Monatskerzen die Woche und der Monat dort, bei feineren Kerzen die laufende Stunde,
// Viertelstunde oder fünf Minuten.
//
// ───── Was hier schon einmal schiefging ─────
// In der ersten Fassung (25.12.2026, wenige Stunden live) war das Fach so breit wie
// BoersenTakt.KalenderSek. Das ist aber nicht die Länge einer Kerze, sondern die Zeit, die ein
// Takt *im Schnitt* verbraucht, Nächte und Wochenenden eingerechnet: 1,4 Tage beziehungsweise 3,4
// Stunden. Zwei Tage fielen in dasselbe Fach, einer davon verschwand wortlos – im Tagestakt jeder
// fünfte, im Stundentakt sechs von zehn. Deshalb: das Fach ist so lang wie die Kerze, sonst nichts.
//
// ───── Reihenfolge ─────
// Erst angleichen, dann bündeln. „Alle 3 Tage“ fasst je drei Kerzen zusammen, von hinten gezählt;
// bei zwei Papieren mit verschiedenen Feiertagen gingen die Dreiergruppen sonst auseinander.
public static class BoersenZeitachse
{
    /// <summary>Die Zeitzone einer Börse („Europe/Berlin“). Unbekannt oder leer: UTC.</summary>
    public static TimeZoneInfo Zone(string? name) =>
        name is { Length: > 0 } && TimeZoneInfo.TryFindSystemTimeZoneById(name, out var z) ? z : TimeZoneInfo.Utc;

    /// <summary>
    /// Die Nummer des Fachs, in das ein Zeitpunkt fällt. <paramref name="intervall"/> ist der
    /// Kerzenabstand des Kursdienstes (<c>BoersenTakt.Info.Intervall</c>), nicht der gebündelte Takt.
    /// </summary>
    public static long Fach(double ts, string intervall, TimeZoneInfo zone)
    {
        switch (intervall)
        {
            case "5m": return (long)Math.Floor(ts / 300);
            case "15m": return (long)Math.Floor(ts / 900);
            case "60m": return (long)Math.Floor(ts / 3600);
        }
        var dort = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds((long)ts), zone);
        if (intervall == "1mo") return dort.Year * 12L + dort.Month;
        long tag = DateOnly.FromDateTime(dort.DateTime).DayNumber;
        // Der 1.1.0001 war ein Montag – die Woche beginnt damit von selbst am Montag.
        return intervall == "1wk" ? tag / 7 : tag;
    }

    /// <summary>
    /// Bringt mehrere Kursreihen auf die Fächer, die sie gemeinsam haben. Liegen in einem Fach
    /// mehrere Kerzen (etwa die laufende neben der angefangenen), werden sie zu einer
    /// zusammengefasst – verloren geht dabei nichts.
    /// </summary>
    /// <returns>
    /// Die angeglichenen Reihen (alle gleich lang, gleiche Stelle = gleiches Fach), je Papier die
    /// Zahl seiner eigenen Fächer und wie viele Fächer in der gemeinsamen Zeitspanne entfielen.
    /// </returns>
    public static (List<Kerze>[] Reihen, int[] Eigene, int Entfallen) Angleichen(
        IReadOnlyList<(IReadOnlyList<Kerze> Kerzen, string? Zone)> papiere, string intervall)
    {
        var nachFach = new Dictionary<long, Kerze>[papiere.Count];
        for (var p = 0; p < papiere.Count; p++)
        {
            var zone = Zone(papiere[p].Zone);
            var faecher = nachFach[p] = new Dictionary<long, Kerze>(papiere[p].Kerzen.Count);
            foreach (var k in papiere[p].Kerzen)
            {
                if (k.Close <= 0) continue;
                var f = Fach(k.Ts, intervall, zone);
                faecher[f] = faecher.TryGetValue(f, out var da)
                    ? new Kerze(k.Ts, da.Open, Math.Max(da.High, k.High), Math.Min(da.Low, k.Low), k.Close, k.Pseudo)
                    : k;
            }
        }

        var gemeinsam = new HashSet<long>(nachFach[0].Keys);
        for (var p = 1; p < nachFach.Length; p++) gemeinsam.IntersectWith(nachFach[p].Keys);
        var achse = gemeinsam.Order().ToArray();

        // Entfallen zählt nur innerhalb der gemeinsamen Spanne: Dass ein Papier weiter zurückreicht
        // als das andere, ist kein unterschiedlicher Handelstag.
        var entfallen = achse.Length == 0 ? 0
            : nachFach.Max(d => d.Keys.Count(f => f >= achse[0] && f <= achse[^1])) - achse.Length;
        return ([.. nachFach.Select(d => achse.Select(f => d[f]).ToList())],
            [.. nachFach.Select(d => d.Count)], entfallen);
    }
}
