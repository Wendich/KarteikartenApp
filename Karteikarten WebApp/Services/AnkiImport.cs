using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Liest ein Anki-Paket (<c>.apkg</c>) und macht daraus Karteikarten – das Gegenstück zu
/// <see cref="AnkiPaket"/>.
///
/// Ein Paket ist ein ZIP-Archiv mit einer SQLite-Datenbank darin. Gelesen werden nur die
/// Notizen: Feld 1 wird zur Vorderseite, Feld 2 zur Rückseite. Bilder aus dem Archiv werden
/// mitgenommen, der Lernstand bewusst nicht – er gehört zu Ankis eigenem Zeitplan und würde
/// hier falsche Fälligkeiten erzeugen. Die Karten starten deshalb als neu.
///
/// <b>Grenze, die der Benutzer kennen muss:</b> Das heutige Anki packt die Datenbank auf Wunsch
/// mit „zstd“ zusammen (Datei <c>collection.anki21b</c>). Dieses Verfahren kann .NET nicht
/// auspacken, und eine Bibliothek dafür nachzuziehen wäre für diesen einen Zweck zu viel.
/// Deshalb sagt der Import in diesem Fall klar, was zu tun ist: beim Export in Anki den Haken
/// „Unterstützung für ältere Anki-Versionen“ setzen. Dann liegt die Datenbank wieder offen im
/// Archiv und alles funktioniert.
/// </summary>
public static class AnkiImport
{
    /// <summary>Höchstgröße des hochgeladenen Pakets (20 MB wie beim PDF-Import).</summary>
    public const long MaxBytes = 20 * 1024 * 1024;

    /// <summary>Höchstzahl Karten aus einem Paket.</summary>
    public const int MaxKarten = 5000;

    /// <summary>Höchstzahl Bilder, die aus einem Paket übernommen werden.</summary>
    private const int MaxBilder = 500;

    /// <summary>Höchstlänge einer Karten-Seite (wie beim CSV-Import).</summary>
    private const int MaxZeichenSeite = 2000;

    /// <summary>Das Ergebnis eines gelesenen Pakets.</summary>
    /// <param name="StapelName">Name des Stapels aus dem Paket (Vorschlag für neue Stapel).</param>
    /// <param name="Karten">Die gefundenen Karten, Bildfelder bereits als lokale Web-Pfade.</param>
    /// <param name="Bilder">Wie viele Bilder übernommen wurden.</param>
    /// <param name="Hinweis">Zusätzlicher Hinweis für den Benutzer, oder null.</param>
    public sealed record Ergebnis(string StapelName, List<CsvKarte> Karten, int Bilder, string? Hinweis);

    /// <summary>Trennzeichen zwischen den Feldern einer Anki-Notiz.</summary>
    private const char Feldtrenner = '\u001f';

    /// <summary>
    /// Liest das Paket. Wirft <see cref="InvalidOperationException"/> mit einem Text, den man
    /// dem Benutzer zeigen kann, wenn die Datei nicht brauchbar ist.
    /// </summary>
    public static async Task<Ergebnis> LesenAsync(Stream paket, IWebHostEnvironment umgebung,
        CancellationToken abbruch = default)
    {
        // Erst auf die Platte: ZipArchive und SQLite brauchen beide eine Datei, in der sie
        // springen können – ein hochgeladener Datenstrom ist dafür nicht immer geeignet.
        var archivDatei = Path.Combine(Path.GetTempPath(), "apkg-" + Guid.NewGuid().ToString("N") + ".zip");
        var datenbankDatei = Path.ChangeExtension(archivDatei, ".anki2");
        try
        {
            await using (var ziel = File.Create(archivDatei))
                await paket.CopyToAsync(ziel, abbruch);

            using var archiv = OeffneArchiv(archivDatei);

            // --- Datenbank herausholen ------------------------------------------------------
            var eintrag = archiv.GetEntry("collection.anki2")
                          ?? archiv.GetEntry("collection.anki21");
            if (eintrag is null)
            {
                if (archiv.GetEntry("collection.anki21b") is not null)
                    throw new InvalidOperationException(
                        "Dieses Paket ist mit dem neuen, zusammengepackten Format gespeichert und lässt "
                        + "sich hier nicht öffnen. Exportiere es in Anki noch einmal und setze dabei den "
                        + "Haken „Unterstützung für ältere Anki-Versionen“ – dann klappt der Import.");
                throw new InvalidOperationException(
                    "In der Datei steckt keine Anki-Sammlung. Ist es wirklich eine .apkg-Datei?");
            }

            await using (var quelle = eintrag.Open())
            await using (var ziel = File.Create(datenbankDatei))
                await quelle.CopyToAsync(ziel, abbruch);

            // --- Bilderverzeichnis lesen ----------------------------------------------------
            // media: JSON der Form {"0":"bild.jpg"} – Nummer im Archiv → echter Dateiname.
            var medien = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var medienEintrag = archiv.GetEntry("media");
            var medienLesbar = true;
            if (medienEintrag is not null)
            {
                try
                {
                    await using var strom = medienEintrag.Open();
                    using var leser = new StreamReader(strom, Encoding.UTF8);
                    var roh = await leser.ReadToEndAsync(abbruch);
                    var verzeichnis = JsonSerializer.Deserialize<Dictionary<string, string>>(roh);
                    if (verzeichnis is not null)
                        foreach (var (nummer, name) in verzeichnis)
                            medien[name] = nummer;   // Dateiname → Eintrag im Archiv
                }
                catch (Exception ex) when (ex is JsonException or InvalidDataException)
                {
                    // Neuere Pakete legen das Verzeichnis nicht mehr als JSON ab.
                    medienLesbar = false;
                }
            }

            // --- Notizen lesen ----------------------------------------------------------------
            var (stapelName, felder) = SammlungLesen(datenbankDatei);

            var karten = new List<CsvKarte>();
            var bilderGesamt = 0;
            var bilderUebersprungen = false;
            var bilderFehlen = false;

            foreach (var zeile in felder)
            {
                if (karten.Count >= MaxKarten)
                    break;

                var teile = zeile.Split(Feldtrenner);
                var (vorne, bilderVorne) = Textfeld(teile.Length > 0 ? teile[0] : "");
                var (hinten, bilderHinten) = Textfeld(teile.Length > 1 ? teile[1] : "");

                // Manche Notiztypen haben mehr als zwei Felder; der Rest bliebe sonst unter den
                // Tisch gefallen. Er wird an die Rückseite gehängt, damit nichts verloren geht.
                for (var i = 2; i < teile.Length; i++)
                {
                    var (weiter, weitereBilder) = Textfeld(teile[i]);
                    if (weiter.Length == 0)
                        continue;
                    hinten = hinten.Length == 0 ? weiter : hinten + "\n" + weiter;
                    bilderHinten.AddRange(weitereBilder);
                }

                if (vorne.Length == 0 && hinten.Length == 0)
                    continue;

                async Task<string> BildAsync(List<string> namen)
                {
                    foreach (var name in namen)
                    {
                        if (bilderGesamt >= MaxBilder)
                        {
                            bilderUebersprungen = true;
                            return "";
                        }
                        if (!medien.TryGetValue(name, out var nummer))
                        {
                            bilderFehlen = true;
                            continue;
                        }
                        var bildEintrag = archiv.GetEntry(nummer);
                        if (bildEintrag is null)
                        {
                            bilderFehlen = true;
                            continue;
                        }
                        await using var strom = bildEintrag.Open();
                        var pfad = await BildSpeicher.SpeichereDatenAsync(strom, name, umgebung, abbruch);
                        if (pfad is null)
                        {
                            bilderFehlen = true;
                            continue;
                        }
                        bilderGesamt++;
                        return pfad;   // Eine Karte hat Platz für ein Bild je Seite.
                    }
                    return "";
                }

                karten.Add(new CsvKarte(
                    Kuerzen(vorne),
                    Kuerzen(hinten),
                    medienLesbar ? await BildAsync(bilderVorne) : "",
                    medienLesbar ? await BildAsync(bilderHinten) : ""));
            }

            if (karten.Count == 0)
                throw new InvalidOperationException(
                    "In dem Paket stecken keine Karten, die sich übernehmen ließen.");

            // --- Hinweise sammeln ---------------------------------------------------------------
            var hinweise = new List<string>();
            if (felder.Count > MaxKarten)
                hinweise.Add($"Das Paket enthält {felder.Count} Notizen – übernommen wurden die ersten {MaxKarten}.");
            if (!medienLesbar)
                hinweise.Add("Die Bilder des Pakets ließen sich nicht zuordnen (neues Anki-Format) – "
                    + "die Karten wurden ohne Bilder angelegt.");
            if (bilderUebersprungen)
                hinweise.Add($"Es wurden höchstens {MaxBilder} Bilder übernommen.");
            else if (bilderFehlen)
                hinweise.Add("Einzelne Bilder fehlten im Paket oder hatten ein Format, "
                    + "das hier nicht erlaubt ist.");

            return new Ergebnis(stapelName, karten, bilderGesamt,
                hinweise.Count > 0 ? string.Join(" ", hinweise) : null);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try { File.Delete(archivDatei); } catch { /* Aufräumen darf scheitern */ }
            try { File.Delete(datenbankDatei); } catch { /* dito */ }
        }
    }

    /// <summary>Öffnet das Archiv und macht aus einer kaputten Datei eine lesbare Meldung.</summary>
    private static ZipArchive OeffneArchiv(string datei)
    {
        try
        {
            return ZipFile.OpenRead(datei);
        }
        catch (InvalidDataException)
        {
            throw new InvalidOperationException(
                "Die Datei ließ sich nicht öffnen. Ein Anki-Paket ist ein ZIP-Archiv – "
                + "vielleicht ist die Datei beim Herunterladen beschädigt worden.");
        }
    }

    /// <summary>
    /// Liest Stapelnamen und die Feldzeilen aller Notizen aus der Sammlung.
    /// Die Tabellen <c>notes</c> und <c>cards</c> gibt es in jeder Fassung von Ankis Schema;
    /// der Stapelname steht je nach Alter entweder als JSON in <c>col.decks</c> oder in einer
    /// eigenen Tabelle <c>decks</c>. Beides wird versucht, sonst bleibt es beim Ersatznamen.
    /// </summary>
    private static (string StapelName, List<string> Felder) SammlungLesen(string datei)
    {
        using var verbindung = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = datei,
            Mode = SqliteOpenMode.ReadOnly
        }.ToString());

        try
        {
            verbindung.Open();
        }
        catch (SqliteException)
        {
            throw new InvalidOperationException(
                "Die Sammlung im Paket ließ sich nicht lesen. Exportiere sie in Anki noch einmal "
                + "mit dem Haken „Unterstützung für ältere Anki-Versionen“.");
        }

        var felder = new List<string>();
        try
        {
            using var befehl = verbindung.CreateCommand();
            befehl.CommandText = "SELECT flds FROM notes ORDER BY id;";
            using var leser = befehl.ExecuteReader();
            while (leser.Read())
                felder.Add(leser.IsDBNull(0) ? "" : leser.GetString(0));
        }
        catch (SqliteException)
        {
            throw new InvalidOperationException(
                "In der Sammlung stehen keine Notizen an der erwarteten Stelle. "
                + "Stammt die Datei wirklich aus Anki?");
        }

        return (StapelNameLesen(verbindung), felder);
    }

    /// <summary>Der Name des Stapels mit den meisten Karten, so gut er sich finden lässt.</summary>
    private static string StapelNameLesen(SqliteConnection verbindung)
    {
        long? haeufigsteId = null;
        try
        {
            using var befehl = verbindung.CreateCommand();
            befehl.CommandText = "SELECT did FROM cards GROUP BY did ORDER BY COUNT(*) DESC LIMIT 1;";
            var wert = befehl.ExecuteScalar();
            if (wert is not null && wert != DBNull.Value)
                haeufigsteId = Convert.ToInt64(wert);
        }
        catch (SqliteException)
        {
            // Ohne Kartentabelle bleibt es beim Ersatznamen.
        }

        // Neueres Schema: eigene Tabelle.
        if (haeufigsteId is { } id)
        {
            try
            {
                using var befehl = verbindung.CreateCommand();
                befehl.CommandText = "SELECT name FROM decks WHERE id = $id;";
                befehl.Parameters.AddWithValue("$id", id);
                if (befehl.ExecuteScalar() is string name && name.Length > 0)
                    return Saeubern(name);
            }
            catch (SqliteException)
            {
                // Tabelle gibt es in alten Sammlungen nicht – weiter mit der JSON-Spalte.
            }
        }

        // Altes Schema: alle Stapel als JSON in einer Spalte.
        try
        {
            using var befehl = verbindung.CreateCommand();
            befehl.CommandText = "SELECT decks FROM col LIMIT 1;";
            if (befehl.ExecuteScalar() is string roh && roh.Length > 2)
            {
                using var baum = JsonDocument.Parse(roh);
                string? ersatz = null;
                foreach (var stapel in baum.RootElement.EnumerateObject())
                {
                    if (!stapel.Value.TryGetProperty("name", out var nameWert))
                        continue;
                    var name = nameWert.GetString() ?? "";
                    if (name.Length == 0)
                        continue;
                    if (haeufigsteId is { } gesucht
                        && stapel.Name == gesucht.ToString(System.Globalization.CultureInfo.InvariantCulture))
                        return Saeubern(name);
                    // „Default“ ist Ankis leerer Standardstapel – nur als letzte Wahl.
                    if (ersatz is null && !name.Equals("Default", StringComparison.OrdinalIgnoreCase))
                        ersatz = name;
                }
                if (ersatz is not null)
                    return Saeubern(ersatz);
            }
        }
        catch (Exception ex) when (ex is SqliteException or JsonException)
        {
            // Dann eben der Ersatzname.
        }

        return "Anki-Import";
    }

    /// <summary>Stapelname aufräumen: Unterstapel („Oben::Unten“) werden zu „Oben – Unten“.</summary>
    private static string Saeubern(string name)
    {
        var sauber = name.Replace("\u001f", "::").Replace("::", " – ").Trim();
        return sauber.Length == 0 ? "Anki-Import" : (sauber.Length > 120 ? sauber[..120] : sauber);
    }

    private static string Kuerzen(string text)
        => text.Length > MaxZeichenSeite ? text[..MaxZeichenSeite] : text;

    private static readonly Regex BildMarke = new("<img[^>]*?src\\s*=\\s*[\"']([^\"']+)[\"'][^>]*>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Umbruch = new("<(br|/p|/div|/li|/tr|/h[1-6])\\s*/?>",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Marken = new("<[^>]+>", RegexOptions.CultureInvariant);
    private static readonly Regex Klammertext = new(@"\{\{c\d+::(.*?)(?:::[^}]*)?\}\}",
        RegexOptions.CultureInvariant | RegexOptions.Singleline);
    private static readonly Regex Ton = new(@"\[sound:[^\]]*\]", RegexOptions.CultureInvariant);
    private static readonly Regex VieleUmbrueche = new(@"\n{3,}", RegexOptions.CultureInvariant);

    /// <summary>
    /// Macht aus einem Anki-Feld (HTML) einfachen Text und sammelt die Bildnamen ein.
    /// Lückentexte („{{c1::Antwort}}“) werden zu ihrem Inhalt, Tonmarken fallen weg – diese
    /// App kennt beides nicht.
    /// </summary>
    private static (string Text, List<string> Bilder) Textfeld(string feld)
    {
        var bilder = new List<string>();
        if (string.IsNullOrEmpty(feld))
            return ("", bilder);

        var text = feld;

        foreach (Match treffer in BildMarke.Matches(text))
        {
            var name = System.Net.WebUtility.HtmlDecode(treffer.Groups[1].Value).Trim();
            // Nur Dateinamen aus dem Archiv, keine Verweise ins Internet und keine Pfade.
            if (name.Length > 0 && !name.Contains("://", StringComparison.Ordinal)
                && name.IndexOfAny(new[] { '/', '\\' }) < 0)
                bilder.Add(name);
        }

        text = BildMarke.Replace(text, " ");
        text = Ton.Replace(text, " ");
        text = Klammertext.Replace(text, "$1");
        text = Umbruch.Replace(text, "\n");
        text = Marken.Replace(text, "");
        text = System.Net.WebUtility.HtmlDecode(text);
        text = text.Replace('\u00a0', ' ').ReplaceLineEndings("\n");

        // Leerzeichen je Zeile zusammenfassen, Leerzeilen begrenzen.
        var zeilen = text.Split('\n')
            .Select(z => Regex.Replace(z, @"[ \t]+", " ").Trim());
        text = VieleUmbrueche.Replace(string.Join("\n", zeilen), "\n\n").Trim();

        return (text, bilder);
    }
}
