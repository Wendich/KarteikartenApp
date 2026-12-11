using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services;
using Karteikarten_WebApp.Services.Musik;

namespace Karteikarten_WebApp.Pages.Musik;

/// <summary>
/// Reiter „Musik erzeugen“: Beschreibung und Liedtext eingeben, der Server rechnet mit
/// ACE-Step 1.5 XL auf der Grafikkarte ein Lied und liefert es zum Anhören und Herunterladen.
///
/// Aufbau wie bei der Rhythmus-Separierung: links der Verlauf mit Datum und Uhrzeit, in der
/// Mitte die Einstellungen, rechts Fortschritt und Ergebnis. Gerechnet wird in
/// <see cref="MusikAuftraege"/> als Hintergrundauftrag, weil Cloudflare jede Anfrage nach
/// 100 Sekunden abbricht; die Seite fragt alle zwei Sekunden den Stand ab (wwwroot/js/musik.js).
///
/// Die Grafikkarte: während ein Lied entsteht, muss das Sprachmodell von der Karte. Das
/// erledigt deploy/acestep/musiklauf.sh, und das Band oben auf allen KI-Reitern
/// (Pages/Shared/_Grafikkarte.cshtml) sagt jederzeit, wofür die Karte gerade benutzt wird.
///
/// Mit „Wie viele Lieder nacheinander?“ gehen bis zu <see cref="MusikAuftraege.HoechstReihe"/>
/// Auftraege mit denselben Einstellungen in die Schlange; sie rechnen nacheinander, weil es nur
/// eine Karte gibt.
///
/// Sicherheit: nur angemeldet, je Konto eine Reihe gleichzeitig, Tagesgrenze, Längen- und
/// Textgrenzen, und die Dateien eines Auftrags gehören nur seinem Konto.
/// </summary>
public class IndexModel(MusikAuftraege auftraege, Grafikkarte karte) : PageModel
{
    public MusikAuftraege Dienst { get; } = auftraege;
    public Grafikkarte Karte { get; } = karte;

    /// <summary>Höchstlänge eines Liedes in Minuten, für die Anzeige.</summary>
    public int HoechstMinuten => (int)(Dienst.HoechstSekunden / 60);

    /// <summary>Stunden, die fertige Lieder liegen bleiben.</summary>
    public int AufbewahrenStunden => (int)Dienst.Aufbewahren.TotalHours;

    /// <summary>Ein laufender oder fertiger Auftrag, damit die Seite nach dem Neuladen weitermacht.</summary>
    public MusikAuftraege.Auftrag? Laufend { get; private set; }

    // Nur die hier erzeugten Lieder: Coverversionen und Abschnitte stehen auf dem
    // Reiter „Lied umbauen“, obwohl beide Reiter dieselbe Warteschlange benutzen.
    // Bei einer Reihe ist der aelteste offene der, der gerade rechnet – nicht der letzte,
    // der noch wartet. Laeuft nichts, bleibt der neueste fuer die Anzeige des Ergebnisses.
    public void OnGet()
        => Laufend = Dienst.AeltesterOffener(User.Identity?.Name, MusikAuftraege.Aufgabe.Neu)
            ?? Dienst.Neuester(User.Identity?.Name, MusikAuftraege.Aufgabe.Neu);

    /// <summary>Der Verlauf für die Spalte links, der neueste oben.</summary>
    public IActionResult OnGetVerlauf()
        => new JsonResult(new { eintraege = Dienst.Verlauf(User.Identity!.Name!, MusikAuftraege.Aufgabe.Neu).Select(VerlaufEintrag) });

    private static object VerlaufEintrag(MusikAuftraege.Auftrag auftrag) => new
    {
        id = auftrag.Kennung,
        datum = Datum(auftrag.Erstellt),
        uhrzeit = Uhrzeit(auftrag.Erstellt),
        titel = auftrag.Titel,
        modell = auftrag.Modell.Name,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        laenge = Laenge(auftrag.Dauer),
        stuecke = auftrag.Stuecke.Count,
        offen = auftrag.Status is MusikAuftraege.Stand.Wartet or MusikAuftraege.Stand.Laeuft
    };

    private static string Datum(DateTime utc) => utc.ToLocalTime().ToString("dd.MM.yyyy");
    private static string Uhrzeit(DateTime utc) => utc.ToLocalTime().ToString("HH:mm");

    /// <summary>Sekunden als „3:18“ – für Längen und Schätzungen.</summary>
    private static string Laenge(double sekunden)
        => $"{(int)(sekunden / 60)}:{(int)Math.Round(sekunden % 60):00}";

    /// <summary>Nimmt die Einstellungen an und stellt den Auftrag in die Schlange.</summary>
    public IActionResult OnPostStarten(string? modell, string? beschreibung, string? text,
        double? dauer, int? schritte, int? startwert, bool? zufaellig, string? format,
        string? sprache, int? anzahl)
    {
        var benutzer = User.Identity!.Name!;

        if (!Dienst.Verfuegbar)
            return Fehler("Die Musikerzeugung ist auf diesem Server gerade nicht eingerichtet.");
        if (Dienst.Offen(benutzer))
            return Fehler("Für dein Konto läuft schon ein Lied. Bitte warte, bis es fertig ist.");
        if (Dienst.TagesgrenzeErreicht(benutzer))
            return Fehler("Du hast heute schon viele Lieder erzeugt. Bitte versuche es morgen wieder.");

        var gewaehlt = MusikModelle.Finden(modell) ?? MusikModelle.Alle[0];

        var beschreibungText = (beschreibung ?? "").Trim();
        if (beschreibungText.Length < 3)
            return Fehler("Bitte beschreibe in ein paar Worten, wie das Lied klingen soll.");
        if (beschreibungText.Length > 512)
            beschreibungText = beschreibungText[..512];

        var liedtext = (text ?? "").Trim();
        if (liedtext.Length > 4096)
            return Fehler("Der Liedtext ist zu lang (höchstens 4096 Zeichen).");

        var laenge = Math.Clamp(dauer ?? 120, 10, Dienst.HoechstSekunden);
        var rechenschritte = Math.Clamp(schritte ?? gewaehlt.SchritteVorgabe,
            gewaehlt.SchritteMin, gewaehlt.SchritteMax);

        // Lieber hier absagen als nach einer halben Stunde abbrechen – das ist die Lehre aus der
        // Spurtrennung. Die Schätzung steckt in MusikModelle und stammt aus Messungen auf
        // genau dieser Karte.
        var schaetzung = MusikModelle.SchaetzungSekunden(laenge, rechenschritte);
        if (schaetzung > Dienst.ZeitgrenzeMinuten * 60)
            return Fehler($"Das wären etwa {Laenge(schaetzung)} Rechenzeit, und nach "
                + $"{Dienst.ZeitgrenzeMinuten} Minuten wird abgebrochen. Nimm ein kürzeres Lied "
                + "oder weniger Rechenschritte.");

        var dateiformat = MusikModelle.Formate.Any(f => f.Slug == format) ? format! : "mp3";
        var gesang = MusikModelle.Sprachen.Any(s => s.Slug == sprache) ? sprache! : "de";
        var zufall = zufaellig ?? true;
        var wert = Math.Clamp(startwert ?? 0, 0, int.MaxValue);

        // Mehrere Lieder nacheinander mit denselben Einstellungen. Mehr als die Tagesgrenze
        // noch zulässt wird nicht angenommen – jedes Lied zählt einzeln.
        var wieViele = Math.Clamp(anzahl ?? 1, 1, MusikAuftraege.HoechstReihe);
        wieViele = Math.Max(1, Math.Min(wieViele, Dienst.FreiHeute(benutzer)));

        var auftrag = Dienst.Starten(benutzer, gewaehlt, beschreibungText, liedtext,
            laenge, rechenschritte, wert, zufall || wert <= 0, dateiformat, gesang);

        // Bei festem Startwert wird hochgezählt, sonst käme jedes Mal dasselbe Lied heraus.
        for (var i = 1; i < wieViele; i++)
        {
            var weiterWert = wert <= 0 ? wert : (int)Math.Min(int.MaxValue, (long)wert + i);
            Dienst.Starten(benutzer, gewaehlt, beschreibungText, liedtext,
                laenge, rechenschritte, weiterWert, zufall || wert <= 0, dateiformat, gesang);
        }
        return new JsonResult(Stand(auftrag, wieViele));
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
        => new JsonResult(new { abgebrochen = Dienst.AlleAbbrechen(User.Identity!.Name!, MusikAuftraege.Aufgabe.Neu) });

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
        offene = Dienst.OffeneAnzahl(auftrag.Benutzer, MusikAuftraege.Aufgabe.Neu),
        naechste = Dienst.AeltesterOffener(auftrag.Benutzer, MusikAuftraege.Aufgabe.Neu)?.Kennung,
        id = auftrag.Kennung,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        schritt = auftrag.Status == MusikAuftraege.Stand.Wartet && Dienst.Warteplatz(auftrag) > 0
            ? $"Wartet in der Schlange – Platz {Dienst.Warteplatz(auftrag)}"
            : auftrag.Schritt,
        prozent = auftrag.Prozent,
        fehler = auftrag.Fehler,
        modell = auftrag.Modell.Name,
        titel = auftrag.Titel,
        laenge = Laenge(auftrag.Dauer),
        schaetzung = Laenge(auftrag.Schaetzung),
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

    private IActionResult Fehler(string text) => new JsonResult(new { fehler = text }) { StatusCode = 400 };
}
