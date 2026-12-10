using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Karteikarten_WebApp.Services.Stems;

namespace Karteikarten_WebApp.Pages.Stemtrennung;

/// <summary>
/// Reiter „Rhythmus-Separierung“: der Nutzer lädt einen Song hoch, der Server zerlegt ihn in
/// Spuren und liefert sie zum Anhören und Herunterladen zurück.
///
/// Links der Verlauf (alle noch vorhandenen Trennungen des Kontos mit Datum und Uhrzeit),
/// daneben die Einspeisung (Datei, Modell, Format), rechts der Fortschritt und die Ergebnisse.
/// Gerechnet wird in <see cref="StemAuftraege"/> als Hintergrundauftrag, weil Cloudflare jede
/// Anfrage nach 100 Sekunden abbricht; die Seite fragt alle zwei Sekunden den Stand ab
/// (wwwroot/js/stemtrennung.js).
///
/// Sicherheit: nur angemeldet, Dateiinhalt wird geprüft (nicht die Endung), Größen- und
/// Längengrenze, je Konto ein Auftrag gleichzeitig und eine Tagesgrenze. Die Dateien eines
/// Auftrags gehören nur seinem Konto.
///
/// Ganz unten steht zusätzlich die Anleitung für den eigenen Rechner; ihre Befehlstexte stehen
/// als Konstanten hier, damit im Razor-Markup kein Zeichen umgeschrieben werden muss.
/// </summary>
[RequestSizeLimit(60 * 1024 * 1024)]
public class IndexModel(StemAuftraege auftraege) : PageModel
{
    public StemAuftraege Dienst { get; } = auftraege;

    /// <summary>Höchstgröße in Megabyte, für die Anzeige.</summary>
    public int HoechstMb => (int)(Dienst.HoechstBytes / 1024 / 1024);

    /// <summary>Höchstlänge in Minuten, für die Anzeige.</summary>
    public int HoechstMinuten => (int)(Dienst.HoechstSekunden / 60);

    /// <summary>Stunden, die fertige Spuren liegen bleiben.</summary>
    public int AufbewahrenStunden => (int)Dienst.Aufbewahren.TotalHours;

    /// <summary>Ein laufender oder fertiger Auftrag, damit die Seite nach dem Neuladen weitermacht.</summary>
    public StemAuftraege.Auftrag? Laufend { get; private set; }

    public void OnGet()
        => Laufend = Dienst.Offene(User.Identity?.Name).FirstOrDefault()
            ?? Dienst.Neuester(User.Identity?.Name);

    /// <summary>
    /// Der Verlauf für die Spalte links: alle noch vorhandenen Trennungen dieses Kontos mit
    /// Datum und Uhrzeit, die neueste oben. Die Seite holt ihn hiermit und nach jedem Auftrag
    /// neu (wwwroot/js/stemtrennung.js).
    /// </summary>
    public IActionResult OnGetVerlauf()
        => new JsonResult(new
        {
            eintraege = Dienst.Verlauf(User.Identity!.Name!).Select(VerlaufEintrag),
            schlangePlaetze = Dienst.SchlangeJeKonto
        });

    /// <summary>
    /// Ein Eintrag des Verlaufs. Die Zeit wird hier gesetzt, damit sie überall gleich aussieht.
    /// <c>platz</c> ist die Stelle in der Warteschlange des Servers: 0 heißt „wird gerade
    /// gerechnet“, 1 heißt „als Nächstes dran“. Bei erledigten Aufträgen ist es -1.
    /// </summary>
    private object VerlaufEintrag(StemAuftraege.Auftrag auftrag) => new
    {
        id = auftrag.Kennung,
        datum = Datum(auftrag.Erstellt),
        uhrzeit = Uhrzeit(auftrag.Erstellt),
        datei = auftrag.Anzeigename,
        modell = auftrag.Modell.Kurz,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        spuren = auftrag.Spuren.Count,
        offen = auftrag.Status is StemAuftraege.Stand.Wartet or StemAuftraege.Stand.Laeuft,
        platz = auftrag.Status switch
        {
            StemAuftraege.Stand.Laeuft => 0,
            StemAuftraege.Stand.Wartet => Dienst.Warteplatz(auftrag) + 1,
            _ => -1
        }
    };

    /// <summary>Datum in der Zeit des Servers (Europe/Berlin), wie überall auf der Seite.</summary>
    private static string Datum(DateTime utc) => utc.ToLocalTime().ToString("dd.MM.yyyy");

    /// <summary>Uhrzeit in der Zeit des Servers.</summary>
    private static string Uhrzeit(DateTime utc) => utc.ToLocalTime().ToString("HH:mm");

    /// <summary>Nimmt die Datei entgegen, prüft sie und stellt den Auftrag in die Schlange.</summary>
    public async Task<IActionResult> OnPostStartenAsync(IFormFile? datei, string? modell, string? format)
    {
        var benutzer = User.Identity!.Name!;

        if (!Dienst.Verfuegbar)
            return Fehler("Die Trennung ist auf diesem Server gerade nicht eingerichtet.");
        if (Dienst.SchlangeVoll(benutzer))
            return Fehler($"In deiner Warteschlange stehen schon {Dienst.SchlangeJeKonto} Lieder. "
                + "Warte, bis eines fertig ist, oder nimm eines aus der Schlange heraus.");
        if (Dienst.TagesgrenzeErreicht(benutzer))
            return Fehler("Du hast heute schon viele Lieder getrennt. Bitte versuche es morgen wieder.");
        if (Dienst.FreieGb() < 5)
            return Fehler("Auf dem Server ist gerade zu wenig Platz. Bitte später noch einmal versuchen.");

        var gewaehlt = StemModelle.Finden(modell);
        if (gewaehlt is null)
            return Fehler("Bitte ein Modell auswählen.");
        var dateiformat = format is not null && StemModelle.Formate.ContainsKey(format) ? format : "flac";

        if (datei is null || datei.Length == 0)
            return Fehler("Bitte eine Audiodatei auswählen.");
        if (datei.Length > Dienst.HoechstBytes)
            return Fehler($"Die Datei ist größer als {HoechstMb} MB.");

        var endung = Path.GetExtension(datei.FileName).ToLowerInvariant();
        if (!StemPruefung.Endungen.Contains(endung))
            return Fehler("Dieses Dateiformat wird nicht angenommen. Erlaubt sind z. B. MP3, WAV, FLAC, M4A, MP4 und OGG.");

        // Ab hier liegt die Datei auf der Platte – unter einem selbst erzeugten Namen in einem
        // eigenen Ordner. Der Name des Nutzers wird nur angezeigt, nie im Dateisystem benutzt.
        var ordner = Dienst.NeuerOrdner();
        var ziel = Path.Combine(ordner, "eingabe" + endung);
        try
        {
            await using (var strom = System.IO.File.Create(ziel))
                await datei.CopyToAsync(strom, HttpContext.RequestAborted);

            await using (var pruefen = System.IO.File.OpenRead(ziel))
            {
                var kopf = new byte[16];
                var gelesen = await pruefen.ReadAtLeastAsync(kopf, kopf.Length, throwOnEndOfStream: false);
                if (!StemPruefung.KopfPasst(kopf.AsSpan(0, gelesen)))
                    return OrdnerVerwerfen(ordner, "Das ist keine Audiodatei, auch wenn die Endung danach aussieht.");
            }

            var geprueft = await StemPruefung.MitFfprobeAsync(ziel, Dienst.HoechstSekunden, HttpContext.RequestAborted);
            if (!geprueft.Gut)
                return OrdnerVerwerfen(ordner, geprueft.Fehler);

            // Lieber hier absagen als nach einer Stunde abbrechen: BS-Roformer braucht das
            // Zehnfache der Spielzeit, da reicht die Zeitgrenze nur für kurze Lieder. Vorher
            // lief so ein Auftrag die volle Zeit und endete ohne eine einzige Spur.
            var schafftbar = Dienst.HoechstSekundenFuer(gewaehlt);
            if (geprueft.Sekunden > schafftbar)
                return OrdnerVerwerfen(ordner,
                    $"Für »{gewaehlt.Kurz}« ist dieses Lied zu lang: {MinutenText(geprueft.Sekunden)} bei "
                    + $"höchstens {MinutenText(schafftbar)}. Dieses Modell braucht etwa das "
                    + $"{gewaehlt.Faktor.ToString("0.#", System.Globalization.CultureInfo.CurrentCulture)}-fache "
                    + $"der Spielzeit, und nach {Dienst.ZeitgrenzeMinuten} Minuten wird abgebrochen. "
                    + "Nimm ein Demucs-Modell – die sind hier um ein Vielfaches schneller.");

            var auftrag = Dienst.Starten(benutzer, ordner, ziel, gewaehlt, dateiformat,
                Dateiname(datei.FileName), geprueft.Sekunden);
            return new JsonResult(Stand(auftrag));
        }
        catch (Exception)
        {
            return OrdnerVerwerfen(ordner, "Die Datei konnte nicht entgegengenommen werden.");
        }
    }

    /// <summary>Sekunden als „3:18 Minuten“ – für Meldungen an den Nutzer.</summary>
    private static string MinutenText(double sekunden)
        => $"{(int)(sekunden / 60)}:{(int)Math.Round(sekunden % 60):00} Minuten";

    /// <summary>Stand eines Auftrags; die Seite fragt ihn alle zwei Sekunden ab.</summary>
    public IActionResult OnGetStand(string? id)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        return auftrag is null
            ? new JsonResult(new { fehler = "Diesen Auftrag gibt es nicht (mehr)." }) { StatusCode = 404 }
            : new JsonResult(Stand(auftrag));
    }

    /// <summary>Bricht die eigene laufende Trennung ab.</summary>
    public IActionResult OnPostAbbrechen(string? id)
        => new JsonResult(new { abgebrochen = Dienst.Abbrechen(id, User.Identity!.Name!) });

    /// <summary>Gibt eine fertige Spur heraus – nur dem Konto, dem der Auftrag gehört.</summary>
    public IActionResult OnGetDatei(string? id, int nr)
    {
        var auftrag = Dienst.Holen(id, User.Identity!.Name!);
        var spur = auftrag?.Spuren.FirstOrDefault(s => s.Nr == nr);
        if (auftrag is null || spur is null || !System.IO.File.Exists(spur.Pfad))
            return NotFound();

        var typ = Path.GetExtension(spur.Pfad).ToLowerInvariant() switch
        {
            ".mp3" => "audio/mpeg",
            ".wav" => "audio/wav",
            _ => "audio/flac"
        };
        // enableRangeProcessing: der Abspieler im Browser springt sonst nicht in der Spur.
        var ergebnis = PhysicalFile(spur.Pfad, typ, spur.Dateiname);
        ergebnis.EnableRangeProcessing = true;
        return ergebnis;
    }

    /// <summary>Der Stand eines Auftrags als einfaches Objekt für die Seite.</summary>
    private object Stand(StemAuftraege.Auftrag auftrag) => new
    {
        id = auftrag.Kennung,
        stand = auftrag.Status.ToString().ToLowerInvariant(),
        schritt = auftrag.Status == StemAuftraege.Stand.Wartet && Dienst.Warteplatz(auftrag) > 0
            ? $"Wartet in der Schlange – Platz {Dienst.Warteplatz(auftrag)}"
            : auftrag.Schritt,
        prozent = auftrag.Prozent,
        fehler = auftrag.Fehler,
        modell = auftrag.Modell.Kurz,
        datei = auftrag.Anzeigename,
        datum = Datum(auftrag.Erstellt),
        uhrzeit = Uhrzeit(auftrag.Erstellt),
        spuren = auftrag.Spuren.Select(s => new
        {
            nr = s.Nr,
            name = s.Name,
            dateiname = s.Dateiname,
            mb = Math.Round(s.Bytes / 1024.0 / 1024, 1)
        })
    };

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
        return string.IsNullOrWhiteSpace(sauber) ? "Lied" : sauber;
    }

    /// <summary>Schritt 1: die beiden Ordner auf dem Schreibtisch.</summary>
    public const string Ordner = """
        set D (xdg-user-dir DESKTOP)
        mkdir -p $D/Stems-rein $D/Stems-raus
        """;

    /// <summary>Schritt 2: uv, ffmpeg und audio-separator in eigener Python-Umgebung.</summary>
    public const string Installieren = """
        sudo pacman -S --needed uv ffmpeg
        uv venv --python 3.12 --clear ~/stems
        uv pip install --python ~/stems/bin/python "audio-separator[cpu]"
        """;

    /// <summary>Schritt 2: fehlendes Modul audioread direkt nachinstallieren.</summary>
    public const string Audioread = """
        uv pip install --python ~/stems/bin/python audioread
        """;

    /// <summary>
    /// Schritt 3: das Startskript in einem Durchgang anlegen. Es nimmt den Modellnamen als
    /// ersten Aufrufwert; ohne Angabe nimmt es BS-Roformer.
    /// </summary>
    public const string Skript = """
        mkdir -p ~/bin
        printf '%s\n' '#!/bin/bash' \
        'D="$(xdg-user-dir DESKTOP)"' \
        'M="${1:-model_bs_roformer_ep_317_sdr_12.9755.ckpt}"' \
        'mkdir -p "$D/Stems-rein" "$D/Stems-raus"' \
        'shopt -s nullglob nocaseglob' \
        'DATEIEN=("$D"/Stems-rein/*.{wav,mp3,flac,m4a,ogg})' \
        'if [ ${#DATEIEN[@]} -eq 0 ]; then' \
        '  echo "Keine Dateien in $D/Stems-rein"' \
        '  read -p "Enter zum Schliessen"; exit 1' \
        'fi' \
        'for f in "${DATEIEN[@]}"; do' \
        '  echo "=== $(basename "$f") mit $M ==="' \
        '  ~/stems/bin/audio-separator "$f" --model_filename "$M" --output_dir "$D/Stems-raus"' \
        'done' \
        'echo "Fertig. Ergebnisse in $D/Stems-raus"' \
        'read -p "Enter zum Schliessen"' > ~/bin/stems-trennen.sh
        chmod +x ~/bin/stems-trennen.sh
        """;

    /// <summary>Vorlage für den Startbefehl; {DATEI} wird von stemtrennung.js ersetzt.</summary>
    public const string StartenVorlage = "~/bin/stems-trennen.sh {DATEI}";

    /// <summary>Vorlage für das Schreibtisch-Symbol; {DATEI}, {KURZ} und {SLUG} ersetzt stemtrennung.js.</summary>
    public const string SymbolVorlage = """
        set D (xdg-user-dir DESKTOP)
        printf '%s\n' '[Desktop Entry]' 'Type=Application' 'Name=Stems trennen ({KURZ})' \
        "Exec=$HOME/bin/stems-trennen.sh {DATEI}" 'Icon=audio-x-generic' 'Terminal=true' \
        > $D/stems-trennen-{SLUG}.desktop
        chmod +x $D/stems-trennen-{SLUG}.desktop
        """;

    /// <summary>Welche Modelle die eigene Fassung von audio-separator wirklich kennt.</summary>
    public const string ModelleListen = """
        ~/stems/bin/audio-separator --list_models | grep -i -e demucs -e roformer
        """;

    /// <summary>Welche Demucs-Schalter die eigene Fassung kennt.</summary>
    public const string DemucsHilfe = """
        ~/stems/bin/audio-separator --help | grep -i -e demucs -e single_stem -e output_format
        """;

    /// <summary>Nur eine einzige Spur erzeugen (spart Zeit und Platz).</summary>
    public const string EinzelneSpur = """
        ~/stems/bin/audio-separator (xdg-user-dir DESKTOP)/Stems-rein/song.mp3 \
          --model_filename htdemucs_ft.yaml --single_stem Vocals \
          --output_dir (xdg-user-dir DESKTOP)/Stems-raus
        """;

    /// <summary>Ausgabeformat von FLAC auf WAV umstellen (nur einmal ausführen).</summary>
    public const string FormatWav = """
        sed -i 's|--output_dir|--output_format WAV --output_dir|' ~/bin/stems-trennen.sh
        """;

    /// <summary>Fehler „No module named …“: alle bekannten Nachzügler auf einmal.</summary>
    public const string FehlerModule = """
        uv pip install --python ~/stems/bin/python audioread librosa soundfile onnxruntime
        """;

    /// <summary>Fehler: Skript startet gar nicht.</summary>
    public const string FehlerRecht = """
        chmod +x ~/bin/stems-trennen.sh
        bash ~/bin/stems-trennen.sh
        """;

    /// <summary>Fehler: Dateien werden nicht gefunden.</summary>
    public const string FehlerOrdner = """
        ls -la (xdg-user-dir DESKTOP)/Stems-rein
        """;

    /// <summary>Schritt 0: Reste früherer Versuche entfernen (nur bei Neuanlauf nötig).</summary>
    public const string Aufraeumen = """
        rm -rf ~/stems ~/bin/stems-trennen.sh
        rm -f (xdg-user-dir DESKTOP)/stems-trennen*.desktop
        rm -rf ~/.cache/audio-separator ~/.cache/uv
        """;

    /// <summary>Schritt 0: Reste des früher benutzten Demucs-Pakets.</summary>
    public const string AufraeumenDemucs = """
        rm -rf ~/stems-out ~/.cache/torch/hub/checkpoints
        """;
}
