using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services.Noten;
using Karteikarten_WebApp.Services.Stems;

namespace Karteikarten_WebApp.Pages.Noten;

/// <summary>
/// Reiter „Noten erkennen“: Der Nutzer lädt eine Aufnahme hoch, der Server schreibt die
/// gespielten Noten als MIDI-Datei heraus (Basic Pitch, siehe <see cref="NotenAuftraege"/>).
///
/// Steht in der Leiste direkt über der Rhythmus-Separierung, weil beides zusammengehört:
/// erst ein Lied in Spuren zerlegen, dann je Spur die Noten erkennen.
///
/// Handler statt Minimal-API – wie bei der Spurtrennung: Razor Pages prüfen das CSRF-Token
/// automatisch, <c>app.UseAntiforgery()</c> gibt es in dieser Anwendung nicht.
///
/// Die Prüfung der hochgeladenen Datei kommt aus <see cref="StemPruefung"/>: derselbe Inhalt,
/// dieselben Formate, dieselbe Längengrenze – es gibt keinen Grund, das zweimal zu schreiben.
/// </summary>
[RequestSizeLimit(70 * 1024 * 1024)]
public class IndexModel(NotenAuftraege auftraege) : PageModel
{
    public NotenAuftraege Dienst { get; } = auftraege;

    /// <summary>Höchstgröße in Megabyte, für die Anzeige.</summary>
    public int HoechstMb => (int)(Dienst.HoechstBytes / 1024 / 1024);

    /// <summary>Höchstlänge in Minuten, für die Anzeige.</summary>
    public int HoechstMinuten => (int)(Dienst.HoechstSekunden / 60);

    /// <summary>Stunden, die fertige MIDI-Dateien liegen bleiben.</summary>
    public int AufbewahrenStunden => (int)Dienst.Aufbewahren.TotalHours;

    /// <summary>Ein laufender oder fertiger Auftrag, damit die Seite nach dem Neuladen weitermacht.</summary>
    public NotenAuftraege.Auftrag? Laufend { get; private set; }

    public void OnGet()
        => Laufend = Dienst.Offene(User.Identity?.Name).FirstOrDefault()
            ?? Dienst.Neuester(User.Identity?.Name);

    /// <summary>Nimmt die Datei entgegen, prüft sie und stellt den Auftrag in die Schlange.</summary>
    public async Task<IActionResult> OnPostStartenAsync(IFormFile? datei, string? umfang,
        double? anschlag, double? tonschwelle, double? mindestlaenge)
    {
        var benutzer = User.Identity!.Name!;

        if (!Dienst.Verfuegbar)
            return Fehler("Die Notenerkennung ist auf diesem Server gerade nicht eingerichtet.");
        if (Dienst.SchlangeVoll(benutzer))
            return Fehler($"In deiner Warteschlange stehen schon {Dienst.SchlangeJeKonto} Aufnahmen. "
                + "Warte, bis eine fertig ist.");
        if (Dienst.TagesgrenzeErreicht(benutzer))
            return Fehler("Du hast heute schon viele Aufnahmen umgesetzt. Bitte versuche es morgen wieder.");
        if (Dienst.FreieGb() < 5)
            return Fehler("Auf dem Server ist gerade zu wenig Platz. Bitte später noch einmal versuchen.");

        if (datei is null || datei.Length == 0)
            return Fehler("Bitte eine Audiodatei auswählen.");
        if (datei.Length > Dienst.HoechstBytes)
            return Fehler($"Die Datei ist größer als {HoechstMb} MB.");

        var endung = Path.GetExtension(datei.FileName).ToLowerInvariant();
        if (!StemPruefung.Endungen.Contains(endung))
            return Fehler("Dieses Dateiformat wird nicht angenommen. Erlaubt sind z. B. MP3, WAV, FLAC, M4A, MP4 und OGG.");

        // Die Regler kommen aus dem Formular und werden hier in ihre Grenzen gezwungen:
        // Werte außerhalb machen bei Basic Pitch keinen Sinn.
        var gewaehlt = NotenVorgaben.Finden(umfang);
        var anschlagWert = Begrenzen(anschlag ?? NotenVorgaben.AnschlagVorgabe, 0.05, 0.95);
        var tonschwelleWert = Begrenzen(tonschwelle ?? NotenVorgaben.TonschwelleVorgabe, 0.05, 0.95);
        var laengeWert = Begrenzen(mindestlaenge ?? NotenVorgaben.MindestlaengeVorgabe, 10, 2000);

        // Ab hier liegt die Datei auf der Platte – unter einem selbst erzeugten Namen in einem
        // eigenen Ordner. Der Name des Nutzers wird nur angezeigt, nie im Dateisystem benutzt.
        var ordner = Dienst.NeuerOrdner();
        var ziel = Path.Combine(ordner, "eingabe" + endung);
        try
        {
            await using (var strom = System.IO.File.Create(ziel))
                await datei.CopyToAsync(strom, HttpContext.RequestAborted);
        }
        catch (Exception)
        {
            return OrdnerVerwerfen(ordner, "Die Datei ließ sich nicht speichern.");
        }

        // Inhalt prüfen, nicht die Endung: Kopfbytes und danach ffprobe (Tonspur? Länge?).
        await using (var lesen = System.IO.File.OpenRead(ziel))
        {
            var kopf = new byte[16];
            var gelesen = await lesen.ReadAsync(kopf, HttpContext.RequestAborted);
            if (gelesen < 12 || !StemPruefung.KopfPasst(kopf.AsSpan(0, gelesen)))
                return OrdnerVerwerfen(ordner, "Das sieht nicht nach einer Audiodatei aus.");
        }

        var geprueft = await StemPruefung.MitFfprobeAsync(ziel, Dienst.HoechstSekunden, HttpContext.RequestAborted);
        if (!geprueft.Gut)
            return OrdnerVerwerfen(ordner, geprueft.Fehler);

        var auftrag = Dienst.Starten(benutzer, ordner, ziel, gewaehlt,
            anschlagWert, tonschwelleWert, laengeWert, Dateiname(datei.FileName), geprueft.Sekunden);
        return new JsonResult(Stand(auftrag));
    }

    /// <summary>Stand eines Auftrags; die Seite fragt ihn alle zwei Sekunden ab.</summary>
    public IActionResult OnGetStand(string? id)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        return auftrag is null
            ? new JsonResult(new { fehler = "Diesen Auftrag gibt es nicht (mehr)." }) { StatusCode = 404 }
            : new JsonResult(Stand(auftrag));
    }

    /// <summary>Bricht die eigene laufende Erkennung ab.</summary>
    public IActionResult OnPostAbbrechen(string? id)
        => new JsonResult(new { abgebrochen = Dienst.Abbrechen(id, User.Identity!.Name!) });

    /// <summary>Alle noch vorhandenen Aufträge dieses Kontos, für die Spalte links.</summary>
    public IActionResult OnGetVerlauf()
        => new JsonResult(new
        {
            eintraege = Dienst.Verlauf(User.Identity!.Name!).Select(Stand),
            schlangePlaetze = Dienst.SchlangeJeKonto
        });

    /// <summary>Gibt die fertige MIDI-Datei heraus – nur dem Konto, dem der Auftrag gehört.</summary>
    public IActionResult OnGetDatei(string? id)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        if (auftrag is null || auftrag.MidiPfad.Length == 0 || !System.IO.File.Exists(auftrag.MidiPfad))
            return NotFound();
        return PhysicalFile(auftrag.MidiPfad, "audio/midi", auftrag.MidiName);
    }

    /// <summary>Der Stand eines Auftrags als einfaches Objekt für die Seite.</summary>
    private object Stand(NotenAuftraege.Auftrag auftrag) => new
    {
        id = auftrag.Kennung,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        schritt = auftrag.Status == NotenAuftraege.Stand.Wartet && Dienst.Warteplatz(auftrag) > 0
            ? $"Wartet in der Schlange – Platz {Dienst.Warteplatz(auftrag)}"
            : auftrag.Schritt,
        fehler = auftrag.Fehler,
        datei = auftrag.Anzeigename,
        umfang = auftrag.Umfang.Name,
        datum = auftrag.Erstellt.ToLocalTime().ToString("dd.MM.yyyy"),
        uhrzeit = auftrag.Erstellt.ToLocalTime().ToString("HH:mm"),
        offen = auftrag.Status is NotenAuftraege.Stand.Wartet or NotenAuftraege.Stand.Laeuft,
        fertig = auftrag.Status == NotenAuftraege.Stand.Fertig,
        noten = auftrag.Noten,
        tiefste = auftrag.Tiefste,
        hoechste = auftrag.Hoechste,
        dateiname = auftrag.MidiName,
        kb = Math.Round(auftrag.Bytes / 1024.0, 1),
        laenge = Laenge(auftrag.Sekunden)
    };

    /// <summary>Spielzeit als „3:07 Minuten“.</summary>
    private static string Laenge(double sekunden)
        => sekunden <= 0 ? "" : $"{(int)(sekunden / 60)}:{(int)Math.Round(sekunden % 60):00} Minuten";

    private static double Begrenzen(double wert, double von, double bis)
        => double.IsNaN(wert) ? von : Math.Clamp(wert, von, bis);

    private IActionResult Fehler(string text) => new JsonResult(new { fehler = text }) { StatusCode = 400 };

    private IActionResult OrdnerVerwerfen(string ordner, string text)
    {
        try { if (Directory.Exists(ordner)) Directory.Delete(ordner, recursive: true); } catch { /* egal */ }
        return Fehler(text);
    }

    /// <summary>Macht aus dem Namen des Nutzers einen harmlosen Anzeigenamen (max. 80 Zeichen).</summary>
    private static string Dateiname(string roh)
    {
        var name = Path.GetFileName(roh ?? "");
        var sauber = new string(name.Where(z => !char.IsControl(z) && z != '"' && z != '\\' && z != '/').ToArray());
        if (sauber.Length > 80) sauber = sauber[^80..];
        return string.IsNullOrWhiteSpace(sauber) ? "Aufnahme" : sauber;
    }
}
