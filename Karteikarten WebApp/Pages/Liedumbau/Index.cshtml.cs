using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;
using Karteikarten_WebApp.Services.Musik;
using Karteikarten_WebApp.Services.Stems;

namespace Karteikarten_WebApp.Pages.Liedumbau;

/// <summary>
/// Reiter „Lied umbauen“: ein eigenes Lied hochladen und daraus etwas Neues machen.
/// Drei Aufgaben, alle mit demselben Modell (XL-Turbo kann sie laut Modell-Tabelle
/// von ACE-Step 1.5 – „extract“, „lego“ und „complete“ dagegen nicht):
///
///  * <b>Coverversion</b> (cover): Melodie und Aufbau bleiben, Stil und Stimme kommen aus
///    der Beschreibung. Die Länge übernimmt das Ausgangslied.
///  * <b>Abschnitt neu</b> (repaint): nur der Bereich von–bis wird neu erzeugt.
///  * <b>Stilvorlage</b> (text2music + reference_audio): ein neues Lied im Stil des
///    hochgeladenen.
///
/// Mit „Wie viele Lieder“ gehen bis zu <see cref="MusikAuftraege.HoechstReihe"/> Aufträge aus
/// einer Vorlage in die Schlange; sie rechnen nacheinander, weil es nur eine Karte gibt.
///
/// Gerechnet wird in <see cref="MusikAuftraege"/> – dieselbe Warteschlange wie auf
/// „Musik erzeugen“, weil es nur eine Grafikkarte gibt. Die Verläufe sind getrennt.
///
/// Geprüft wird der Inhalt der Datei, nicht die Endung (<see cref="StemPruefung"/>, geteilt
/// mit der Rhythmus-Separierung). Nur angemeldet, Tagesgrenze, Größen- und Längengrenze;
/// die Dateien eines Auftrags gehören nur seinem Konto.
/// </summary>
[RequestSizeLimit(60 * 1024 * 1024)]
public class IndexModel(MusikAuftraege auftraege, Grafikkarte karte) : PageModel
{
    public MusikAuftraege Dienst { get; } = auftraege;
    public Grafikkarte Karte { get; } = karte;

    /// <summary>Die Aufgaben, die auf diesen Reiter gehören.</summary>
    private static readonly MusikAuftraege.Aufgabe[] Hiesige =
        [MusikAuftraege.Aufgabe.Cover, MusikAuftraege.Aufgabe.Abschnitt, MusikAuftraege.Aufgabe.Stilvorlage];

    public int HoechstMb => (int)(Dienst.HoechstBytes / 1024 / 1024);
    public int HoechstMinuten => (int)(Dienst.HoechstSekunden / 60);
    public int AufbewahrenStunden => (int)Dienst.Aufbewahren.TotalHours;

    /// <summary>Ein laufender oder fertiger Auftrag, damit die Seite nach dem Neuladen weitermacht.</summary>
    public MusikAuftraege.Auftrag? Laufend { get; private set; }

    /// <summary>
    /// Nach dem Neuladen hängt sich die Seite an den <b>ältesten</b> noch offenen Auftrag –
    /// bei einer Reihe ist das der, der gerade rechnet, nicht der letzte, der noch wartet.
    /// Läuft nichts, bleibt der neueste für die Anzeige des Ergebnisses.
    /// </summary>
    public void OnGet()
        => Laufend = Dienst.AeltesterOffener(User.Identity?.Name, Hiesige)
            ?? Dienst.Neuester(User.Identity?.Name, Hiesige);

    /// <summary>Der Verlauf für die Spalte links, der neueste oben.</summary>
    public IActionResult OnGetVerlauf()
        => new JsonResult(new { eintraege = Dienst.Verlauf(User.Identity!.Name!, Hiesige).Select(VerlaufEintrag) });

    private static object VerlaufEintrag(MusikAuftraege.Auftrag auftrag) => new
    {
        id = auftrag.Kennung,
        datum = Datum(auftrag.Erstellt),
        uhrzeit = Uhrzeit(auftrag.Erstellt),
        titel = auftrag.QuelleName.Length > 0 ? auftrag.QuelleName : auftrag.Titel,
        aufgabe = AufgabeName(auftrag.Art),
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        laenge = Laenge(auftrag.Dauer),
        stuecke = auftrag.Stuecke.Count,
        offen = auftrag.Status is MusikAuftraege.Stand.Wartet or MusikAuftraege.Stand.Laeuft
    };

    public static string AufgabeName(MusikAuftraege.Aufgabe art) => art switch
    {
        MusikAuftraege.Aufgabe.Cover => "Coverversion",
        MusikAuftraege.Aufgabe.Abschnitt => "Abschnitt neu",
        MusikAuftraege.Aufgabe.Stilvorlage => "Stilvorlage",
        _ => "Neues Lied"
    };

    private static string Datum(DateTime utc) => utc.ToLocalTime().ToString("dd.MM.yyyy");
    private static string Uhrzeit(DateTime utc) => utc.ToLocalTime().ToString("HH:mm");

    private static string Laenge(double sekunden)
        => $"{(int)(sekunden / 60)}:{(int)Math.Round(sekunden % 60):00}";

    /// <summary>Nimmt Datei und Einstellungen an und stellt den Auftrag in die Schlange.</summary>
    public async Task<IActionResult> OnPostStartenAsync(IFormFile? datei, string? aufgabe,
        string? beschreibung, string? text, int? schritte, int? startwert, bool? zufaellig,
        string? format, string? sprache, double? von, double? bis, double? dauer, int? anzahl)
    {
        var benutzer = User.Identity!.Name!;

        if (!Dienst.Verfuegbar)
            return Fehler("Die Musikerzeugung ist auf diesem Server gerade nicht eingerichtet.");
        if (Dienst.Offen(benutzer))
            return Fehler("Für dein Konto läuft schon ein Lied. Bitte warte, bis es fertig ist.");
        if (Dienst.TagesgrenzeErreicht(benutzer))
            return Fehler("Du hast heute schon viele Lieder erzeugt. Bitte versuche es morgen wieder.");
        if (Dienst.FreieGb() < 5)
            return Fehler("Auf dem Server ist gerade zu wenig Platz. Bitte später noch einmal versuchen.");

        var art = aufgabe switch
        {
            "cover" => MusikAuftraege.Aufgabe.Cover,
            "abschnitt" => MusikAuftraege.Aufgabe.Abschnitt,
            "stilvorlage" => MusikAuftraege.Aufgabe.Stilvorlage,
            _ => (MusikAuftraege.Aufgabe?)null
        } ?? MusikAuftraege.Aufgabe.Cover;

        var beschreibungText = (beschreibung ?? "").Trim();
        if (beschreibungText.Length < 3)
            return Fehler(art == MusikAuftraege.Aufgabe.Abschnitt
                ? "Bitte beschreibe in ein paar Worten, was an dieser Stelle entstehen soll."
                : "Bitte beschreibe in ein paar Worten, wie es klingen soll.");
        if (beschreibungText.Length > 512)
            beschreibungText = beschreibungText[..512];

        var liedtext = (text ?? "").Trim();
        if (liedtext.Length > 4096)
            return Fehler("Der Liedtext ist zu lang (höchstens 4096 Zeichen).");

        if (datei is null || datei.Length == 0)
            return Fehler("Bitte ein Lied auswählen, mit dem gearbeitet werden soll.");
        if (datei.Length > Dienst.HoechstBytes)
            return Fehler($"Die Datei ist größer als {HoechstMb} MB.");

        var endung = Path.GetExtension(datei.FileName).ToLowerInvariant();
        if (!StemPruefung.Endungen.Contains(endung))
            return Fehler("Dieses Dateiformat wird nicht angenommen. Erlaubt sind z. B. MP3, WAV, FLAC, M4A, MP4 und OGG.");

        var modell = MusikModelle.Alle[0];
        var rechenschritte = Math.Clamp(schritte ?? modell.SchritteVorgabe,
            modell.SchritteMin, modell.SchritteMax);
        var dateiformat = MusikModelle.Formate.Any(f => f.Slug == format) ? format! : "mp3";
        var gesang = MusikModelle.Sprachen.Any(s => s.Slug == sprache) ? sprache! : "de";
        var zufall = zufaellig ?? true;
        var wert = Math.Clamp(startwert ?? 0, 0, int.MaxValue);
        // Mehrere Lieder nacheinander aus derselben Vorlage. Mehr als die Tagesgrenze noch
        // zulässt wird nicht angenommen – jedes Lied zählt einzeln.
        var wieViele = Math.Clamp(anzahl ?? 1, 1, MusikAuftraege.HoechstReihe);
        wieViele = Math.Max(1, Math.Min(wieViele, Dienst.FreiHeute(benutzer)));

        // Ab hier liegt die Datei auf der Platte – unter einem selbst erzeugten Namen in einem
        // eigenen Ordner. Der Name des Nutzers wird nur angezeigt, nie im Dateisystem benutzt.
        var ordner = Dienst.NeuerOrdner();
        var ziel = Path.Combine(ordner, "quelle" + endung);
        try
        {
            await using (var strom = System.IO.File.Create(ziel))
                await datei.CopyToAsync(strom, HttpContext.RequestAborted);

            await using (var pruefen = System.IO.File.OpenRead(ziel))
            {
                var kopf = new byte[16];
                var gelesen = await pruefen.ReadAtLeastAsync(kopf, kopf.Length, throwOnEndOfStream: false);
                if (!StemPruefung.KopfPasst(kopf.AsSpan(0, gelesen)))
                    return Verwerfen(ordner, "Das ist keine Audiodatei, auch wenn die Endung danach aussieht.");
            }

            var geprueft = await StemPruefung.MitFfprobeAsync(ziel, Dienst.HoechstSekunden,
                HttpContext.RequestAborted);
            if (!geprueft.Gut)
                return Verwerfen(ordner, geprueft.Fehler);

            // Die Länge: bei Coverversion und Abschnitt die des Ausgangsliedes, bei der
            // Stilvorlage die gewünschte des neuen Liedes.
            var laenge = art == MusikAuftraege.Aufgabe.Stilvorlage
                ? Math.Clamp(dauer ?? 120, 10, Dienst.HoechstSekunden)
                : geprueft.Sekunden;

            var vonSekunde = 0.0;
            var bisSekunde = -1.0;
            if (art == MusikAuftraege.Aufgabe.Abschnitt)
            {
                vonSekunde = Math.Clamp(von ?? 0, 0, geprueft.Sekunden - 1);
                bisSekunde = bis is null or <= 0 ? geprueft.Sekunden : Math.Clamp(bis.Value, 0, geprueft.Sekunden);
                if (bisSekunde <= vonSekunde + 0.5)
                    return Verwerfen(ordner,
                        $"Der Abschnitt ist zu kurz: von {Laenge(vonSekunde)} bis {Laenge(bisSekunde)}. "
                        + $"Das Lied ist {Laenge(geprueft.Sekunden)} lang.");
            }

            // Lieber hier absagen als mitten im Lauf abbrechen – wie auf „Musik erzeugen“.
            var schaetzung = MusikModelle.SchaetzungSekunden(laenge, rechenschritte,
                mitTextmodell: art == MusikAuftraege.Aufgabe.Stilvorlage);
            if (schaetzung > Dienst.ZeitgrenzeMinuten * 60)
                return Verwerfen(ordner, $"Das wären etwa {Laenge(schaetzung)} Rechenzeit, und nach "
                    + $"{Dienst.ZeitgrenzeMinuten} Minuten wird abgebrochen. Nimm ein kürzeres Lied "
                    + "oder weniger Rechenschritte.");

            var auftrag = Dienst.StartenMitLied(benutzer, ordner, ziel, art, Dateiname(datei.FileName),
                geprueft.Sekunden, modell, beschreibungText, liedtext, rechenschritte, wert,
                zufall || wert <= 0, dateiformat, gesang, vonSekunde, bisSekunde, laenge);

            // Die weiteren Lieder der Reihe. Jeder Auftrag braucht seinen eigenen Ordner, weil
            // darin auftrag.json und die Ausgabe liegen – die Vorlage wird deshalb kopiert.
            // Bei festem Startwert wird hochgezählt, sonst käme jedes Mal dasselbe Lied heraus.
            var gestartet = 1;
            for (var i = 1; i < wieViele; i++)
            {
                string? weiterOrdner = null;
                try
                {
                    weiterOrdner = Dienst.NeuerOrdner();
                    var weiterZiel = Path.Combine(weiterOrdner, "quelle" + endung);
                    System.IO.File.Copy(ziel, weiterZiel);
                    var weiterWert = wert <= 0 ? wert : (int)Math.Min(int.MaxValue, (long)wert + i);
                    Dienst.StartenMitLied(benutzer, weiterOrdner, weiterZiel, art,
                        Dateiname(datei.FileName), geprueft.Sekunden, modell, beschreibungText,
                        liedtext, rechenschritte, weiterWert, zufall || wert <= 0, dateiformat,
                        gesang, vonSekunde, bisSekunde, laenge);
                    gestartet++;
                }
                catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException)
                {
                    // Das erste Lied läuft schon; der Rest der Reihe entfällt still.
                    if (weiterOrdner is not null)
                    {
                        try { Directory.Delete(weiterOrdner, recursive: true); }
                        catch (Exception weg) when (weg is IOException or UnauthorizedAccessException) { }
                    }
                    break;
                }
            }
            return new JsonResult(Stand(auftrag, gestartet));
        }
        catch (Exception)
        {
            return Verwerfen(ordner, "Die Datei konnte nicht entgegengenommen werden.");
        }
    }

    /// <summary>Stand eines Auftrags; die Seite fragt ihn alle zwei Sekunden ab.</summary>
    public IActionResult OnGetStand(string? id)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        return auftrag is null
            ? new JsonResult(new { fehler = "Diesen Auftrag gibt es nicht (mehr)." }) { StatusCode = 404 }
            : new JsonResult(Stand(auftrag));
    }

    /// <summary>Bricht das eigene laufende Lied ab.</summary>
    public IActionResult OnPostAbbrechen(string? id)
        => new JsonResult(new { abgebrochen = Dienst.Abbrechen(id, User.Identity!.Name!) });

    /// <summary>Bricht die ganze Reihe ab: alle noch offenen Aufträge dieses Reiters.</summary>
    public IActionResult OnPostAlleAbbrechen()
        => new JsonResult(new { abgebrochen = Dienst.AlleAbbrechen(User.Identity!.Name!, Hiesige) });

    /// <summary>Gibt ein fertiges Lied heraus – nur dem Konto, dem der Auftrag gehört.</summary>
    public IActionResult OnGetDatei(string? id, int nr)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        var stueck = auftrag is not null && nr >= 1 && nr <= auftrag.Stuecke.Count
            ? auftrag.Stuecke[nr - 1]
            : null;
        if (stueck is null || !System.IO.File.Exists(stueck.Pfad))
            return NotFound();

        var typ = Path.GetExtension(stueck.Pfad).ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            _ => "audio/flac"
        };
        // enableRangeProcessing: der Abspieler im Browser springt sonst nicht im Lied.
        var ergebnis = PhysicalFile(stueck.Pfad, typ, stueck.Dateiname);
        ergebnis.EnableRangeProcessing = true;
        return ergebnis;
    }

    /// <summary>
    /// Der Stand eines Auftrags als einfaches Objekt für die Seite. <paramref name="gestartet"/>
    /// steht nur in der Antwort auf das Abschicken: so viele Lieder wurden in die Schlange
    /// gestellt. „offene“ und „naechste“ halten die Anzeige bei einer Reihe am Laufen.
    /// </summary>
    private object Stand(MusikAuftraege.Auftrag auftrag, int gestartet = 1) => new
    {
        gestartet,
        offene = Dienst.OffeneAnzahl(auftrag.Benutzer, Hiesige),
        naechste = Dienst.AeltesterOffener(auftrag.Benutzer, Hiesige)?.Kennung,
        id = auftrag.Kennung,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        schritt = auftrag.Status == MusikAuftraege.Stand.Wartet && Dienst.Warteplatz(auftrag) > 0
            ? $"Wartet in der Schlange – Platz {Dienst.Warteplatz(auftrag)}"
            : auftrag.Schritt,
        prozent = auftrag.Prozent,
        fehler = auftrag.Fehler,
        aufgabe = AufgabeName(auftrag.Art),
        titel = auftrag.QuelleName.Length > 0 ? auftrag.QuelleName : auftrag.Titel,
        laenge = Laenge(auftrag.Dauer),
        schaetzung = Laenge(auftrag.Schaetzung),
        abschnitt = auftrag.Art == MusikAuftraege.Aufgabe.Abschnitt
            ? $"{Laenge(auftrag.Von)} bis {Laenge(auftrag.Bis)}"
            : "",
        datum = Datum(auftrag.Erstellt),
        uhrzeit = Uhrzeit(auftrag.Erstellt),
        stuecke = auftrag.Stuecke.Select((s, i) => new
        {
            nr = i + 1,
            name = s.Name,
            dateiname = s.Dateiname,
            mb = Math.Round(s.Bytes / 1024.0 / 1024, 1)
        })
    };

    /// <summary>Der Dateiname des Nutzers, nur zur Anzeige – ohne Pfad und gekürzt.</summary>
    private static string Dateiname(string name)
    {
        var kurz = Path.GetFileName(name ?? "");
        return kurz.Length <= 60 ? kurz : kurz[..59] + "…";
    }

    private IActionResult Verwerfen(string ordner, string text)
    {
        try { Directory.Delete(ordner, recursive: true); }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException) { /* später */ }
        return Fehler(text);
    }

    private IActionResult Fehler(string text) => new JsonResult(new { fehler = text }) { StatusCode = 400 };
}
