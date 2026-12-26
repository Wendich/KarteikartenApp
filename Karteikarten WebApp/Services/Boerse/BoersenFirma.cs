using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services.Boerse;

// Firmentexte im Börsenspiel: Wer ist das Unternehmen, und wie läuft es gerade?
//
// ───── Woher die Angaben kommen ─────
// Das ist die wichtigste Frage bei dieser Funktion, denn ein Sprachmodell, das nach „Warum ist der
// Kurs gefallen?“ gefragt wird und nichts weiß, denkt sich etwas aus, das gut klingt. Deshalb steht
// hier dreierlei streng getrennt:
//
//   1. **Das Profil** – was die Firma macht. Handgeschrieben, in Data/boerse-firmen.json, mit
//      Datum versehen. Ändert sich selten, und wenn, dann durch einen Menschen.
//   2. **Die Zahlen** – Kurs, Veränderung über Woche/Monat/Jahr, die größten Tagessprünge mit
//      Datum, Abstand zum Jahreshoch. Die rechnet der Server aus den Kursen aus, die er ohnehin
//      hat. Das Modell bekommt sie fertig und darf keine eigenen erfinden.
//   3. **Die Schlagzeilen** – echte Meldungen zu genau diesem Wertpapier, aus dem Nachrichtenfeed
//      des Kursdienstes (Titel, Datum, Anriss, Link). Das ist die einzige erlaubte Tatsachenquelle
//      für das „warum“.
//
// Das Modell darf aus 2 und 3 einen Zusammenhang herstellen und sonst nichts. Findet es keinen,
// soll es das sagen – „die Meldungen erklären die Bewegung nicht“ ist eine richtige Antwort und
// allemal besser als eine erfundene Begründung. Jeder Stichpunkt im Ergebnis trägt deshalb seine
// Herkunft: gerechnet, aus einer Meldung, oder ausdrücklich eine Vermutung.
//
// ───── Warum ein eigenes, geteiltes Verzeichnis ─────
// Ein Firmentext gehört nicht zu einem Spielstand: SAP ist für jeden Spieler dieselbe Firma, und
// die Grafikkarte hat nur einen Rechenplatz. Deshalb eine eigene Tabelle (ein Satz je Symbol), die
// sich alle teilen. Wer aktualisiert, arbeitet für alle mit.
//
// ───── Welches Modell ─────
// Das geladene Standardmodell des Servers (gemma26b). Die großen Modelle liegen auf der M.2 und
// müssten erst eingewechselt werden – das dauert Minuten und blockiert jeden anderen KI-Dienst der
// Seite. Für „aus Zahlen und zehn Schlagzeilen sechs Stichpunkte machen“ reicht das kleine Modell
// bei weitem; der Rechercheaufwand steuert nicht das Modell, sondern wie viel Material es bekommt
// und wie lange es nachdenken darf.
//
// Gegenstücke: Program.cs (Routen /boerse/api/firma…), wwwroot/boerse/spiel/firma.js.
public sealed class BoersenFirma(
    IServiceScopeFactory scopes,
    LokaleKi lokal,
    Modellmitschrift mitschrift,
    IConfiguration konfiguration,
    ILogger<BoersenFirma> protokoll)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>Nur ein Lauf auf einmal – die Grafikkarte hat einen Rechenplatz.</summary>
    private static readonly SemaphoreSlim Bremse = new(1, 1);

    /// <summary>Wie lange ein Text als frisch gilt (Stunden). Danach bietet die Seite das Auffrischen an.</summary>
    public const double FrischStunden = 12;

    private const int MaxZeitleiste = 60;
    private const int MaxStichpunkte = 10;

    private static Dictionary<string, FirmaSeite>? _seed;
    private static readonly Lock SeedSchloss = new();

    // ───────────────────────────── Zustand ─────────────────────────────

    /// <summary>Kann der Server diese Funktion überhaupt? (Eigenes Modell eingerichtet.)</summary>
    public bool Verfuegbar => lokal.Eingerichtet && Modell.Length > 0;

    /// <summary>Darf dieses Konto auffrischen? Lesen darf jeder.</summary>
    public bool DarfNutzen(string? benutzer) => Verfuegbar && lokal.DarfNutzen(benutzer);

    /// <summary>Das Modell für diese Funktion – aus der Konfiguration, sonst das Standardmodell.</summary>
    private string Modell
    {
        get
        {
            var eigen = (konfiguration["Boerse:FirmaModell"] ?? "").Trim();
            return eigen.Length > 0 ? eigen : lokal.StandardModell;
        }
    }

    // ───────────────────────────── Lesen ─────────────────────────────

    /// <summary>
    /// Der ganze Bogen zu einem Wertpapier: Profil (handgeschrieben), Zahlen (gerechnet),
    /// Lage und Zeitleiste (vom Modell, falls schon einmal aufgefrischt).
    /// </summary>
    public async Task<object> BogenAsync(string symbol, string waehrung, string? benutzer)
    {
        var sym = BoersenKurse.SymbolPruefen(symbol);
        var gespeichert = await LesenAsync(sym);
        var seite = Seed(sym);
        BoersenMeta? meta = null;
        FirmaZahlen? zahlen = null;
        try
        {
            meta = await BoersenKurse.MetaAsync(sym);
            zahlen = await ZahlenAsync(sym, meta);
        }
        catch (Exception ex)
        {
            protokoll.LogDebug(ex, "Keine Kurszahlen für {Symbol}.", sym);
        }

        return Antwort(sym, meta, seite, gespeichert, zahlen, benutzer);
    }

    /// <summary>Den Text auffrischen: Zahlen und Schlagzeilen holen, das Modell befragen, ablegen.</summary>
    public async Task<object> AuffrischenAsync(string symbol, string? aufwand, string waehrung,
        string? benutzer, CancellationToken abbruch)
    {
        var sym = BoersenKurse.SymbolPruefen(symbol);
        if (!Verfuegbar)
            throw new BoersenFehler("Auf diesem Server ist kein eigenes Sprachmodell eingerichtet.");
        if (!DarfNutzen(benutzer))
            throw new BoersenFehler("Das eigene Sprachmodell ist für dieses Konto nicht freigeschaltet.");

        var stufe = Aufwandstufe.Lesen(aufwand);
        var meta = await BoersenKurse.MetaAsync(sym);
        var zahlen = await ZahlenAsync(sym, meta);
        var meldungen = await MeldungenAsync(sym, stufe.Meldungen, abbruch);
        var seite = Seed(sym);
        var alt = await LesenAsync(sym);

        if (!await Bremse.WaitAsync(TimeSpan.FromSeconds(2), abbruch))
            throw new BoersenFehler("Das Sprachmodell arbeitet gerade an einem anderen Auftrag – "
                + "gleich noch einmal versuchen.");
        FirmaDaten neu;
        var stoppuhr = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
            frist.CancelAfter(TimeSpan.FromSeconds(stufe.Sekunden));

            var auftrag = Auftrag(sym, meta, seite, zahlen, meldungen, alt);
            var antwort = await AiClient.SendeAsync(
                LokaleKi.Kennung, lokal.BaseUrl, lokal.ApiKey, Modell,
                [("user", auftrag)], Anweisung,
                new AiParameter
                {
                    DenkAufwand = stufe.Denken,
                    Temperatur = 0.2,
                    MaxTokens = stufe.Tokens,
                });

            neu = Auswerten(antwort.Text, meldungen, alt, stufe, Modell);
            mitschrift.Festhalten(benutzer, Modellmitschrift.DienstBoerse, LokaleKi.Kennung, Modell,
                antwort.TokensEin, antwort.TokensAus, stoppuhr.ElapsedMilliseconds);
        }
        catch (OperationCanceledException) when (!abbruch.IsCancellationRequested)
        {
            mitschrift.Festhalten(benutzer, Modellmitschrift.DienstBoerse, LokaleKi.Kennung, Modell,
                dauerMs: stoppuhr.ElapsedMilliseconds, erfolg: false, hinweis: "Zeitgrenze");
            throw new BoersenFehler($"Das Modell hat länger als {stufe.Sekunden} Sekunden gebraucht. "
                + "Versuch es mit einem kleineren Rechercheaufwand.");
        }
        catch (BoersenFehler)
        {
            throw;
        }
        catch (Exception ex)
        {
            protokoll.LogWarning(ex, "Firmentext für {Symbol} ist schiefgegangen.", sym);
            mitschrift.Festhalten(benutzer, Modellmitschrift.DienstBoerse, LokaleKi.Kennung, Modell,
                dauerMs: stoppuhr.ElapsedMilliseconds, erfolg: false, hinweis: ex.GetType().Name);
            throw new BoersenFehler("Das Sprachmodell hat nicht geantwortet. Läuft es gerade?");
        }
        finally
        {
            Bremse.Release();
        }

        neu.Symbol = sym;
        neu.Name = meta.Name;
        await SchreibenAsync(sym, meta.Name, neu);
        return Antwort(sym, meta, seite, neu, zahlen, benutzer);
    }

    // ───────────────────────────── Die Antwort an die Oberfläche ─────────────────────────────

    private object Antwort(string sym, BoersenMeta? meta, FirmaSeite? seite, FirmaDaten? d,
        FirmaZahlen? zahlen, string? benutzer) => new
        {
            symbol = sym,
            name = meta?.Name ?? d?.Name ?? seite?.Name ?? sym,
            typ = meta?.Type,
            boerse = meta?.Exchange,
            waehrung = meta?.Currency,
            // Handgeschrieben, mit Datum – damit niemand ein zwei Jahre altes Profil für heute hält.
            profil = seite?.Profil ?? [],
            treiber = seite?.Treiber ?? [],
            achtung = seite?.Achtung,
            profilStand = seite?.Stand,
            zahlen,
            lage = d?.Lage ?? [],
            lageStand = d?.LageStand ?? 0,
            lageModell = d?.LageModell,
            lageAufwand = d?.LageAufwand,
            zeitleiste = d?.Zeitleiste ?? [],
            quellen = d?.Quellen ?? [],
            frisch = d is not null && BoersenKurse.Jetzt() - d.LageStand < FrischStunden * 3600,
            kannAuffrischen = DarfNutzen(benutzer),
            verfuegbar = Verfuegbar,
            modell = Verfuegbar ? Modell : null,
        };

    // ───────────────────────────── Zahlen aus den Kursen ─────────────────────────────

    /// <summary>
    /// Was sich aus den Kursen selbst ablesen lässt. Nichts davon kommt vom Modell – diese Zahlen
    /// sind der Boden, auf dem der Text steht.
    /// </summary>
    public static async Task<FirmaZahlen?> ZahlenAsync(string sym, BoersenMeta meta)
    {
        var kerzen = await BoersenKurse.TageskerzenAsync(sym);
        if (kerzen.Count < 5) return null;
        var jetzt = kerzen[^1];
        var kurs = jetzt.Close;
        if (kurs <= 0) return null;

        double? Vor(int tage)
        {
            var ziel = jetzt.Ts - tage * 86400.0;
            for (var i = kerzen.Count - 1; i >= 0; i--)
                if (kerzen[i].Ts <= ziel) return kerzen[i].Close > 0 ? kerzen[i].Close : null;
            return null;
        }
        static double? Proz(double jetztKurs, double? damals)
            => damals is double d && d > 0 ? Math.Round((jetztKurs / d - 1) * 100, 1) : null;

        // Die größten Tagessprünge der letzten 120 Börsentage – die Tage, an denen etwas passiert
        // ist. Genau sie soll das Modell mit den Meldungen zusammenbringen.
        var spruenge = new List<FirmaSprung>();
        var von = Math.Max(1, kerzen.Count - 120);
        for (var i = von; i < kerzen.Count; i++)
        {
            var vorher = kerzen[i - 1].Close;
            if (vorher <= 0 || kerzen[i].Close <= 0) continue;
            var p = (kerzen[i].Close / vorher - 1) * 100;
            if (Math.Abs(p) >= 3)
                spruenge.Add(new FirmaSprung
                {
                    Datum = DateTimeOffset.FromUnixTimeSeconds((long)kerzen[i].Ts).ToString("yyyy-MM-dd"),
                    Ts = kerzen[i].Ts,
                    Prozent = Math.Round(p, 1),
                    Kurs = Math.Round(kerzen[i].Close, 2),
                });
        }
        var groesste = spruenge.OrderByDescending(x => Math.Abs(x.Prozent)).Take(8)
            .OrderByDescending(x => x.Ts).ToList();

        // Schwankung: mittlere Tagesbewegung der letzten 60 Tage, aufs Jahr gerechnet.
        var r = new List<double>();
        for (var i = Math.Max(1, kerzen.Count - 60); i < kerzen.Count; i++)
            if (kerzen[i - 1].Close > 0 && kerzen[i].Close > 0)
                r.Add(Math.Log(kerzen[i].Close / kerzen[i - 1].Close));
        var mittel = r.Count > 1 ? r.Average() : 0;
        var sigma = r.Count > 1 ? Math.Sqrt(r.Sum(x => (x - mittel) * (x - mittel)) / (r.Count - 1)) : 0;

        var hoch = meta.W52h ?? kerzen.TakeLast(260).Max(k => k.High);
        var tief = meta.W52l ?? kerzen.TakeLast(260).Min(k => k.Low > 0 ? k.Low : double.MaxValue);

        return new FirmaZahlen
        {
            Kurs = Math.Round(kurs, 2),
            Waehrung = meta.Currency,
            Stand = jetzt.Ts,
            Tag = Proz(kurs, kerzen.Count > 1 ? kerzen[^2].Close : null),
            Woche = Proz(kurs, Vor(7)),
            Monat = Proz(kurs, Vor(30)),
            Quartal = Proz(kurs, Vor(91)),
            Halbjahr = Proz(kurs, Vor(182)),
            Jahr = Proz(kurs, Vor(365)),
            DreiJahre = Proz(kurs, Vor(1095)),
            Hoch52 = hoch > 0 ? Math.Round(hoch, 2) : null,
            Tief52 = tief is > 0 and < double.MaxValue ? Math.Round(tief, 2) : null,
            AbstandHoch = hoch > 0 ? Math.Round((kurs / hoch - 1) * 100, 1) : 0,
            AbstandTief = tief is > 0 and < double.MaxValue ? Math.Round((kurs / tief - 1) * 100, 1) : 0,
            SchwankungJahr = Math.Round(sigma * Math.Sqrt(252) * 100, 1),
            Spruenge = groesste,
        };
    }

    // ───────────────────────────── Schlagzeilen ─────────────────────────────

    /// <summary>
    /// Meldungen zu genau diesem Wertpapier. Der Kursdienst führt je Symbol einen Nachrichtenfeed;
    /// gelesen wird er über den gewöhnlichen Feed-Leser (Services/NachrichtenFeeds.cs) – der hat
    /// schon Zwischenspeicher, Haltbarkeit und Rücksicht auf den Anbieter eingebaut.
    /// </summary>
    private static async Task<List<FirmaQuelle>> MeldungenAsync(string sym, int anzahl, CancellationToken ct)
    {
        var url = "https://feeds.finance.yahoo.com/rss/2.0/headline?s="
            + Uri.EscapeDataString(sym) + "&region=DE&lang=de-DE";
        try
        {
            var liste = await NachrichtenFeeds.HolenAsync(url, anzahl, ct);
            return [.. liste.Select(x => new FirmaQuelle
            {
                Titel = Kurz(x.Titel, 200),
                Text = Kurz(x.Text, 400),
                Link = x.Link,
                Ts = x.Zeit?.ToUnixTimeSeconds() ?? 0,
                Datum = x.Zeit?.ToString("yyyy-MM-dd") ?? "",
            })];
        }
        catch (Exception)
        {
            return [];
        }
    }

    // ───────────────────────────── Der Auftrag ans Modell ─────────────────────────────

    private const string Anweisung = """
        Du bist ein nüchterner Börsenredakteur. Du schreibst für jemanden, der ein Börsenspiel spielt
        und wissen will, was bei einer Firma gerade los ist.

        Eiserne Regeln:
        1. Du erfindest nichts. Du benutzt ausschließlich die Zahlen und Meldungen, die im Auftrag
           stehen. Kein Wissen von außerhalb, keine Schätzungen, keine Kursziele.
        2. Jede Zahl, die du schreibst, steht wörtlich im Auftrag.
        3. Erklären die Meldungen eine Kursbewegung nicht, dann schreibst du genau das. „Die
           vorliegenden Meldungen erklären den Rückgang nicht" ist eine gute Antwort.
        4. Kein Rat, keine Empfehlung, kein „könnte interessant sein". Du beschreibst, was war.
        5. Deutsch, knapp, ganze Sätze. Keine Werbesprache, keine Ausrufezeichen.

        Antworte in genau diesem Format, ohne Vorrede und ohne Nachwort:

        LAGE
        - Ein Stichpunkt, ein Satz oder zwei, mit Zahl.
        - (vier bis sechs Stichpunkte; der erste sagt, wie der Kurs gelaufen ist, die weiteren warum
          oder warum man es nicht weiß)

        ZEITLEISTE
        JJJJ-MM-TT | Kurze Überschrift | + oder - oder 0 | Ein Satz, was passiert ist.
        (nur Ereignisse, die in den Meldungen stehen oder ein Kurssprung aus der Liste; höchstens
        acht Zeilen; neueste zuerst; + heißt kurstreibend, - heißt belastend, 0 heißt unklar)
        """;

    private static string Auftrag(string sym, BoersenMeta meta, FirmaSeite? seite, FirmaZahlen? z,
        List<FirmaQuelle> meldungen, FirmaDaten? alt)
    {
        var b = new StringBuilder();
        b.AppendLine($"WERTPAPIER: {meta.Name} ({sym}), Börse {meta.Exchange}, Währung {meta.Currency}.");
        if (seite is not null && seite.Profil.Count > 0)
        {
            b.AppendLine();
            b.AppendLine("WAS DIE FIRMA MACHT (Hintergrund, nicht wiederholen):");
            foreach (var p in seite.Profil) b.AppendLine("- " + p);
        }
        if (z is not null)
        {
            b.AppendLine();
            b.AppendLine("KURSZAHLEN (gerechnet, verlässlich):");
            b.AppendLine($"- Kurs heute: {Zahl(z.Kurs)} {z.Waehrung}");
            void Zeile(string was, double? wert)
            {
                if (wert is double v) b.AppendLine($"- {was}: {(v >= 0 ? "+" : "")}{Zahl(v, 1)} Prozent");
            }
            Zeile("Heute gegenüber gestern", z.Tag);
            Zeile("Letzte Woche", z.Woche);
            Zeile("Letzter Monat", z.Monat);
            Zeile("Letzte drei Monate", z.Quartal);
            Zeile("Letztes halbes Jahr", z.Halbjahr);
            Zeile("Letztes Jahr", z.Jahr);
            Zeile("Letzte drei Jahre", z.DreiJahre);
            if (z.Hoch52 is double h)
                b.AppendLine($"- 52-Wochen-Hoch: {Zahl(h)} {z.Waehrung}, davon ist der Kurs "
                    + $"{Zahl(Math.Abs(z.AbstandHoch), 1)} Prozent entfernt");
            if (z.Tief52 is double t)
                b.AppendLine($"- 52-Wochen-Tief: {Zahl(t)} {z.Waehrung}, darüber liegt der Kurs "
                    + $"{Zahl(z.AbstandTief, 1)} Prozent");
            b.AppendLine($"- Schwankung aufs Jahr gerechnet: {Zahl(z.SchwankungJahr, 0)} Prozent");
            if (z.Spruenge.Count > 0)
            {
                b.AppendLine();
                b.AppendLine("GRÖSSTE TAGESSPRÜNGE (Datum, Veränderung gegenüber dem Vortag):");
                foreach (var s in z.Spruenge)
                    b.AppendLine($"- {s.Datum}: {(s.Prozent >= 0 ? "+" : "")}{Zahl(s.Prozent, 1)} Prozent "
                        + $"auf {Zahl(s.Kurs)} {z.Waehrung}");
            }
        }
        b.AppendLine();
        if (meldungen.Count > 0)
        {
            b.AppendLine("MELDUNGEN ZU DIESEM WERTPAPIER (die einzige erlaubte Quelle für das „warum“):");
            foreach (var m in meldungen)
            {
                b.AppendLine($"- [{(m.Datum.Length > 0 ? m.Datum : "ohne Datum")}] {m.Titel}");
                if (m.Text.Length > 0) b.AppendLine($"  {m.Text}");
            }
        }
        else
        {
            b.AppendLine("MELDUNGEN: keine gefunden. Schreib das in die Lage hinein und beschränke dich "
                + "auf die Kurszahlen.");
        }
        if (alt is { Zeitleiste.Count: > 0 })
        {
            b.AppendLine();
            b.AppendLine("SCHON BEKANNTE EREIGNISSE (nicht wiederholen, nur Neues aufnehmen):");
            foreach (var e in alt.Zeitleiste.Take(10))
                b.AppendLine($"- {e.Datum}: {e.Titel}");
        }
        b.AppendLine();
        b.AppendLine($"Heute ist der {DateTime.UtcNow:yyyy-MM-dd}.");
        return b.ToString();
    }

    // ───────────────────────────── Die Antwort auswerten ─────────────────────────────

    /// <summary>
    /// Das Modell antwortet in Zeilen, nicht in JSON: Ein 35-Milliarden-Modell verhaspelt sich bei
    /// JSON regelmäßig an einem Komma, und dann wäre die ganze Antwort verloren. Zeilen lassen sich
    /// nachsichtig lesen – was nicht passt, wird übergangen.
    /// </summary>
    private static FirmaDaten Auswerten(string text, List<FirmaQuelle> meldungen, FirmaDaten? alt,
        Aufwandstufe stufe, string modell)
    {
        var lage = new List<string>();
        var neue = new List<FirmaEreignis>();
        var abschnitt = "";
        foreach (var roh in (text ?? "").Split('\n'))
        {
            var zeile = roh.Trim();
            if (zeile.Length == 0) continue;
            var oben = zeile.ToUpperInvariant().TrimEnd(':', '#', '*', ' ').TrimStart('#', '*', ' ');
            if (oben is "LAGE" or "ZEITLEISTE") { abschnitt = oben; continue; }

            if (abschnitt == "LAGE")
            {
                var p = zeile.TrimStart('-', '•', '*', ' ').Trim();
                if (p.Length > 3 && lage.Count < MaxStichpunkte) lage.Add(Kurz(p, 400));
            }
            else if (abschnitt == "ZEITLEISTE")
            {
                var teile = zeile.TrimStart('-', '•', '*', ' ').Split('|');
                if (teile.Length < 3) continue;
                var datum = teile[0].Trim();
                if (!DateOnly.TryParseExact(datum, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var tag)) continue;
                var wirkung = teile.Length > 2 ? teile[2].Trim() : "0";
                neue.Add(new FirmaEreignis
                {
                    Datum = datum,
                    Ts = new DateTimeOffset(tag.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds(),
                    Titel = Kurz(teile[1].Trim(), 160),
                    Wirkung = wirkung.StartsWith('+') ? "+" : wirkung.StartsWith('-') ? "-" : "0",
                    Text = Kurz(teile.Length > 3 ? string.Join("|", teile.Skip(3)).Trim() : "", 400),
                    Quelle = meldungen.FirstOrDefault(m => m.Datum == datum)?.Link,
                });
            }
        }

        if (lage.Count == 0)
            throw new BoersenFehler("Das Modell hat nichts Brauchbares geliefert. Noch einmal versuchen – "
                + "oder mit mehr Rechercheaufwand.");

        // Die Zeitleiste wächst: Neues kommt dazu, Bekanntes bleibt stehen. Gleiches Datum und
        // gleiche Überschrift gelten als dasselbe Ereignis.
        var zusammen = new List<FirmaEreignis>(neue);
        foreach (var e in alt?.Zeitleiste ?? [])
            if (!zusammen.Any(x => x.Datum == e.Datum && Gleich(x.Titel, e.Titel)))
                zusammen.Add(e);

        return new FirmaDaten
        {
            Lage = lage,
            LageStand = BoersenKurse.Jetzt(),
            LageModell = modell,
            LageAufwand = stufe.Name,
            Zeitleiste = [.. zusammen.OrderByDescending(x => x.Ts).Take(MaxZeitleiste)],
            Quellen = [.. meldungen.Take(12)],
        };
    }

    private static bool Gleich(string a, string b)
        => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    private static string Zahl(double x, int stellen = 2)
        => x.ToString("N" + stellen, CultureInfo.GetCultureInfo("de-DE"));

    private static string Kurz(string? s, int max)
    {
        s = (s ?? "").Replace('\r', ' ').Replace('\n', ' ').Trim();
        return s.Length <= max ? s : s[..max].TrimEnd() + "…";
    }

    // ───────────────────────────── Ablage ─────────────────────────────

    private async Task<FirmaDaten?> LesenAsync(string sym)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var satz = await db.BoersenFirmen.AsNoTracking().FirstOrDefaultAsync(x => x.Symbol == sym);
        if (satz is null) return null;
        try { return JsonSerializer.Deserialize<FirmaDaten>(satz.Daten, Json); }
        catch { return null; }
    }

    private async Task SchreibenAsync(string sym, string name, FirmaDaten d)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var satz = await db.BoersenFirmen.FirstOrDefaultAsync(x => x.Symbol == sym);
        if (satz is null)
        {
            satz = new BoersenFirmaSatz { Symbol = sym };
            db.BoersenFirmen.Add(satz);
        }
        satz.Name = name;
        satz.Daten = JsonSerializer.Serialize(d, Json);
        satz.Geaendert = DateTime.UtcNow;
        await db.SaveChangesAsync();
    }

    // ───────────────────────────── Das handgeschriebene Profil ─────────────────────────────

    /// <summary>
    /// Die Profile liegen als Datei bei der Anwendung (Data/boerse-firmen.json) und nicht in der
    /// Datenbank: Sie sind Teil des Programms, werden von Hand gepflegt und sollen bei jeder
    /// Auslieferung mitkommen – nicht von einem Lauf des Sprachmodells überschrieben werden können.
    /// </summary>
    private static FirmaSeite? Seed(string sym)
    {
        if (_seed is null)
        {
            lock (SeedSchloss)
            {
                if (_seed is null)
                {
                    var pfad = Path.Combine(AppContext.BaseDirectory, "Data", "boerse-firmen.json");
                    try
                    {
                        _seed = File.Exists(pfad)
                            ? JsonSerializer.Deserialize<Dictionary<string, FirmaSeite>>(
                                File.ReadAllText(pfad), Json) ?? []
                            : [];
                    }
                    catch
                    {
                        _seed = [];
                    }
                }
            }
        }
        return _seed.GetValueOrDefault(sym);
    }

    // ───────────────────────────── Rechercheaufwand ─────────────────────────────

    /// <summary>
    /// Der Rechercheaufwand steuert <b>nicht</b> das Modell, sondern wie viel Material es bekommt
    /// und wie lange es nachdenken darf. Ein Modellwechsel würde Minuten dauern und jeden anderen
    /// KI-Dienst der Seite blockieren – das wäre kein Knopf mehr, sondern ein Termin.
    /// </summary>
    public sealed record Aufwandstufe(string Name, string Denken, int Tokens, int Meldungen, int Sekunden)
    {
        public static Aufwandstufe Lesen(string? name) => name switch
        {
            "kurz" => new("kurz", "aus", 700, 6, 120),
            "gruendlich" => new("gruendlich", "mittel", 2400, 20, 420),
            _ => new("mittel", "niedrig", 1400, 12, 240),
        };

        public static readonly string[] Namen = ["kurz", "mittel", "gruendlich"];
    }
}

// ───────────────────────────── Datensätze ─────────────────────────────

/// <summary>Das handgeschriebene Profil aus Data/boerse-firmen.json.</summary>
public sealed class FirmaSeite
{
    public string Name { get; set; } = "";
    /// <summary>Wann das Profil geschrieben wurde, etwa „Mai 2026“ – gehört in die Anzeige.</summary>
    public string Stand { get; set; } = "";
    /// <summary>Was die Firma macht.</summary>
    public List<string> Profil { get; set; } = [];
    /// <summary>Was ihren Kurs erfahrungsgemäß bewegt.</summary>
    public List<string> Treiber { get; set; } = [];
    /// <summary>Eine Besonderheit, die man kennen sollte – oder null.</summary>
    public string? Achtung { get; set; }
}

/// <summary>Was vom Sprachmodell kommt und in der Datenbank steht.</summary>
public sealed class FirmaDaten
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Lage { get; set; } = [];
    public double LageStand { get; set; }
    public string? LageModell { get; set; }
    public string? LageAufwand { get; set; }
    public List<FirmaEreignis> Zeitleiste { get; set; } = [];
    public List<FirmaQuelle> Quellen { get; set; } = [];
}

/// <summary>Ein Eintrag der absteigenden Zeitleiste.</summary>
public sealed class FirmaEreignis
{
    public string Datum { get; set; } = "";
    public double Ts { get; set; }
    public string Titel { get; set; } = "";
    public string Text { get; set; } = "";
    /// <summary>„+“ kurstreibend, „-“ belastend, „0“ unklar.</summary>
    public string Wirkung { get; set; } = "0";
    public string? Quelle { get; set; }
}

/// <summary>Eine Meldung, die dem Modell vorlag.</summary>
public sealed class FirmaQuelle
{
    public string Titel { get; set; } = "";
    public string Text { get; set; } = "";
    public string Link { get; set; } = "";
    public string Datum { get; set; } = "";
    public double Ts { get; set; }
}

/// <summary>Ein großer Tagessprung – Datum und Höhe.</summary>
public sealed class FirmaSprung
{
    public string Datum { get; set; } = "";
    public double Ts { get; set; }
    public double Prozent { get; set; }
    public double Kurs { get; set; }
}

/// <summary>Alles, was der Server selbst aus den Kursen rechnet.</summary>
public sealed class FirmaZahlen
{
    public double Kurs { get; set; }
    public string Waehrung { get; set; } = "";
    public double Stand { get; set; }
    public double? Tag { get; set; }
    public double? Woche { get; set; }
    public double? Monat { get; set; }
    public double? Quartal { get; set; }
    public double? Halbjahr { get; set; }
    public double? Jahr { get; set; }
    public double? DreiJahre { get; set; }
    public double? Hoch52 { get; set; }
    public double? Tief52 { get; set; }
    public double AbstandHoch { get; set; }
    public double AbstandTief { get; set; }
    public double SchwankungJahr { get; set; }
    public List<FirmaSprung> Spruenge { get; set; } = [];
}
