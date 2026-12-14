using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Karteikarten_WebApp.Models;
using Microsoft.Data.Sqlite;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Schreibt einen Stapel als echtes Anki-Paket (<c>.apkg</c>).
///
/// Unterschied zur schon vorhandenen Anki-Textdatei (<see cref="KartenCsv.AnkiExportieren"/>):
/// Die Textdatei enthält nur Vorder- und Rückseite. Ein Paket nimmt zusätzlich
///   • den Stapelnamen als Anki-Stapel mit,
///   • die Bilder der Karten,
///   • und den Lernstand – eine Karte, die hier seit 35 Tagen sitzt, kommt in Anki nicht
///     wieder bei null heraus, sondern mit 35 Tagen Abstand an.
///
/// Aufbau eines <c>.apkg</c>: ein ZIP-Archiv mit der SQLite-Datenbank <c>collection.anki2</c>,
/// einer Datei <c>media</c> (JSON: laufende Nummer → Dateiname) und den Bildern selbst, die
/// im Archiv nur <c>0</c>, <c>1</c>, <c>2</c> … heißen.
///
/// Benutzt wird das alte, einfache Datenbankschema 11. Das heutige Anki legt intern längst
/// anders ab, liest dieses Format beim Import aber weiterhin – genau dafür ist es gedacht.
/// Quelle für Schema und Felder: die Anki-Entwicklerdokumentation „Database Structure“.
/// </summary>
public static class AnkiPaket
{
    /// <summary>Höchstgröße eines mitgelieferten Bildes (größere werden ausgelassen).</summary>
    private const long HoechstBildBytes = 20 * 1024 * 1024;

    /// <summary>
    /// Baut das Paket im Arbeitsspeicher und gibt es als Bytefolge zurück.
    /// </summary>
    /// <param name="stapelName">Name des Stapels – wird der Name des Anki-Stapels.</param>
    /// <param name="karten">Die Karten, in der gewünschten Reihenfolge.</param>
    /// <param name="webRoot">Ordner wwwroot, um die Bilddateien zu finden. Leer = ohne Bilder.</param>
    public static byte[] Bauen(string stapelName, IReadOnlyList<Karte> karten, string webRoot)
    {
        var name = stapelName.Trim();
        if (name.Length == 0)
            name = "BlueprintHub";
        // Anki trennt Unterstapel mit "::" – im Namen hat das nichts zu suchen.
        name = name.Replace("::", "-");

        var jetzt = DateTimeOffset.Now;
        var jetztSekunden = jetzt.ToUnixTimeSeconds();
        var jetztMillisekunden = jetzt.ToUnixTimeMilliseconds();

        // Tag 0 der Sammlung: heute 0 Uhr. Anki rechnet die Fälligkeiten beim Import auf das
        // eigene Datum um, indem es den Unterschied der beiden Sammlungs-Anfänge abzieht.
        var tagNull = new DateTimeOffset(DateTime.Today, jetzt.Offset).ToUnixTimeSeconds();

        var modellId = jetztMillisekunden;
        var stapelId = jetztMillisekunden + 1;

        // Bilder einsammeln: Dateiname im Archiv ist die laufende Nummer, im Feld steht der
        // echte Dateiname. Jede Datei nur einmal, auch wenn mehrere Karten sie benutzen.
        var medien = new Dictionary<string, string>(StringComparer.Ordinal); // Dateiname → Pfad
        string? BildName(string webPfad)
        {
            if (string.IsNullOrWhiteSpace(webPfad) || string.IsNullOrEmpty(webRoot))
                return null;
            var relativ = webPfad.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var voll = Path.GetFullPath(Path.Combine(webRoot, relativ));
            // Nicht aus wwwroot herausführen lassen, egal was in der Datenbank steht.
            if (!voll.StartsWith(Path.GetFullPath(webRoot), StringComparison.Ordinal) || !File.Exists(voll))
                return null;
            var datei = new FileInfo(voll);
            if (datei.Length > HoechstBildBytes)
                return null;
            var dateiName = Path.GetFileName(voll);
            medien[dateiName] = voll;
            return dateiName;
        }

        string Feld(string text, string bildWebPfad)
        {
            var stueck = new StringBuilder();
            if (!string.IsNullOrEmpty(text))
                stueck.Append(System.Net.WebUtility.HtmlEncode(text).ReplaceLineEndings("<br>"));
            var bild = BildName(bildWebPfad);
            if (bild is not null)
            {
                if (stueck.Length > 0)
                    stueck.Append("<br>");
                stueck.Append("<img src=\"").Append(System.Net.WebUtility.HtmlEncode(bild)).Append("\">");
            }
            return stueck.ToString();
        }

        var datenbank = Path.Combine(Path.GetTempPath(),
            "anki-" + Guid.NewGuid().ToString("N") + ".anki2");
        try
        {
            using (var verbindung = new SqliteConnection(new SqliteConnectionStringBuilder
                   {
                       DataSource = datenbank,
                       Mode = SqliteOpenMode.ReadWriteCreate
                   }.ToString()))
            {
                verbindung.Open();
                SchemaAnlegen(verbindung);

                using (var befehl = verbindung.CreateCommand())
                {
                    befehl.CommandText = """
                        INSERT INTO col (id, crt, mod, scm, ver, dty, usn, ls,
                                         conf, models, decks, dconf, tags)
                        VALUES (1, $crt, $mod, $scm, 11, 0, 0, 0, $conf, $models, $decks, $dconf, '{}');
                        """;
                    befehl.Parameters.AddWithValue("$crt", tagNull);
                    befehl.Parameters.AddWithValue("$mod", jetztMillisekunden);
                    befehl.Parameters.AddWithValue("$scm", jetztMillisekunden);
                    befehl.Parameters.AddWithValue("$conf", Konfiguration(modellId, stapelId));
                    befehl.Parameters.AddWithValue("$models", Modell(modellId, stapelId, jetztSekunden));
                    befehl.Parameters.AddWithValue("$decks", Stapel(stapelId, name, jetztSekunden));
                    befehl.Parameters.AddWithValue("$dconf", StapelEinstellungen());
                    befehl.ExecuteNonQuery();
                }

                using var geschaeft = verbindung.BeginTransaction();
                using var notiz = verbindung.CreateCommand();
                notiz.CommandText = """
                    INSERT INTO notes (id, guid, mid, mod, usn, tags, flds, sfld, csum, flags, data)
                    VALUES ($id, $guid, $mid, $mod, -1, '', $flds, $sfld, $csum, 0, '');
                    """;
                using var karteBefehl = verbindung.CreateCommand();
                karteBefehl.CommandText = """
                    INSERT INTO cards (id, nid, did, ord, mod, usn, type, queue, due, ivl,
                                       factor, reps, lapses, left, odue, odid, flags, data)
                    VALUES ($id, $nid, $did, 0, $mod, -1, $type, $queue, $due, $ivl,
                            $factor, $reps, $lapses, 0, 0, 0, 0, '');
                    """;

                var nummer = 0;
                foreach (var karte in karten)
                {
                    var vorne = Feld(karte.Vorderseite, karte.BildVorderseite);
                    var hinten = Feld(karte.Rueckseite, karte.BildRueckseite);
                    if (vorne.Length == 0 && hinten.Length == 0)
                        continue;
                    // Anki duldet keine leere Vorderseite – sonst verschluckt der Import die Karte.
                    if (vorne.Length == 0)
                        vorne = "(ohne Vorderseite)";

                    var notizId = jetztMillisekunden + 1000 + nummer * 2;
                    var karteId = notizId + 1;
                    nummer++;

                    notiz.Parameters.Clear();
                    notiz.Parameters.AddWithValue("$id", notizId);
                    notiz.Parameters.AddWithValue("$guid", Kennung());
                    notiz.Parameters.AddWithValue("$mid", modellId);
                    notiz.Parameters.AddWithValue("$mod", jetztSekunden);
                    // Die Felder einer Notiz stehen in EINER Spalte, getrennt durch das
                    // Steuerzeichen 0x1F. Das ist kein Kniff von uns, sondern Ankis Format.
                    notiz.Parameters.AddWithValue("$flds", vorne + "\u001f" + hinten);
                    notiz.Parameters.AddWithValue("$sfld", NurText(vorne));
                    notiz.Parameters.AddWithValue("$csum", Pruefsumme(NurText(vorne)));
                    notiz.ExecuteNonQuery();

                    // Lernstand übertragen: eine nie bewertete Karte bleibt neu, sonst wird sie
                    // als Wiederholungskarte mit ihrem Abstand eingetragen.
                    var neu = karte.Wiederholungen == 0 || karte.Stabilitaet <= 0;
                    var abstand = Math.Max(1, (int)Math.Round(Fsrs.AbstandTage(karte.Stabilitaet)));
                    var faelligIn = Math.Max(0, (int)Math.Round(
                        (karte.NaechsteFaelligkeit.Date - DateTime.Today).TotalDays));

                    karteBefehl.Parameters.Clear();
                    karteBefehl.Parameters.AddWithValue("$id", karteId);
                    karteBefehl.Parameters.AddWithValue("$nid", notizId);
                    karteBefehl.Parameters.AddWithValue("$did", stapelId);
                    karteBefehl.Parameters.AddWithValue("$mod", jetztSekunden);
                    karteBefehl.Parameters.AddWithValue("$type", neu ? 0 : 2);
                    karteBefehl.Parameters.AddWithValue("$queue", neu ? 0 : 2);
                    karteBefehl.Parameters.AddWithValue("$due", neu ? nummer : faelligIn);
                    karteBefehl.Parameters.AddWithValue("$ivl", neu ? 0 : abstand);
                    // 2500 = Ankis Normalwert („250 %“). Ohne sinnvollen Wert rechnet Anki
                    // die erste Wiederholung sonst mit 0 weiter.
                    karteBefehl.Parameters.AddWithValue("$factor", neu ? 0 : 2500);
                    karteBefehl.Parameters.AddWithValue("$reps", karte.Wiederholungen);
                    karteBefehl.Parameters.AddWithValue("$lapses", karte.Aussetzer);
                    karteBefehl.ExecuteNonQuery();
                }

                geschaeft.Commit();
            }

            // Erst jetzt packen: Die Datenbankdatei muss vollständig geschrieben und
            // geschlossen sein, sonst landet ein halber Stand im Archiv.
            SqliteConnection.ClearAllPools();

            using var speicher = new MemoryStream();
            using (var archiv = new ZipArchive(speicher, ZipArchiveMode.Create, leaveOpen: true))
            {
                var eintrag = archiv.CreateEntry("collection.anki2", CompressionLevel.Optimal);
                using (var ziel = eintrag.Open())
                using (var quelle = File.OpenRead(datenbank))
                    quelle.CopyTo(ziel);

                var verzeichnis = new Dictionary<string, string>(StringComparer.Ordinal);
                var i = 0;
                foreach (var (dateiName, pfad) in medien)
                {
                    var nummer = i.ToString(CultureInfo.InvariantCulture);
                    verzeichnis[nummer] = dateiName;
                    var medienEintrag = archiv.CreateEntry(nummer, CompressionLevel.Optimal);
                    using (var ziel = medienEintrag.Open())
                    using (var quelle = File.OpenRead(pfad))
                        quelle.CopyTo(ziel);
                    i++;
                }

                var liste = archiv.CreateEntry("media", CompressionLevel.Optimal);
                using var schreiber = new StreamWriter(liste.Open(), new UTF8Encoding(false));
                schreiber.Write(JsonSerializer.Serialize(verzeichnis));
            }

            return speicher.ToArray();
        }
        finally
        {
            try { File.Delete(datenbank); } catch { /* Aufräumen darf scheitern */ }
        }
    }

    /// <summary>Das Datenbankschema 11, genau so wie Anki es erwartet.</summary>
    private static void SchemaAnlegen(SqliteConnection verbindung)
    {
        using var befehl = verbindung.CreateCommand();
        befehl.CommandText = """
            CREATE TABLE col (
                id integer primary key, crt integer not null, mod integer not null,
                scm integer not null, ver integer not null, dty integer not null,
                usn integer not null, ls integer not null, conf text not null,
                models text not null, decks text not null, dconf text not null,
                tags text not null
            );
            CREATE TABLE notes (
                id integer primary key, guid text not null, mid integer not null,
                mod integer not null, usn integer not null, tags text not null,
                flds text not null, sfld integer not null, csum integer not null,
                flags integer not null, data text not null
            );
            CREATE TABLE cards (
                id integer primary key, nid integer not null, did integer not null,
                ord integer not null, mod integer not null, usn integer not null,
                type integer not null, queue integer not null, due integer not null,
                ivl integer not null, factor integer not null, reps integer not null,
                lapses integer not null, left integer not null, odue integer not null,
                odid integer not null, flags integer not null, data text not null
            );
            CREATE TABLE revlog (
                id integer primary key, cid integer not null, usn integer not null,
                ease integer not null, ivl integer not null, lastIvl integer not null,
                factor integer not null, time integer not null, type integer not null
            );
            CREATE TABLE graves (
                usn integer not null, oid integer not null, type integer not null
            );
            CREATE INDEX ix_notes_usn on notes (usn);
            CREATE INDEX ix_cards_usn on cards (usn);
            CREATE INDEX ix_revlog_usn on revlog (usn);
            CREATE INDEX ix_cards_nid on cards (nid);
            CREATE INDEX ix_cards_sched on cards (did, queue, due);
            CREATE INDEX ix_revlog_cid on revlog (cid);
            CREATE INDEX ix_notes_csum on notes (csum);
            """;
        befehl.ExecuteNonQuery();
    }

    /// <summary>Der Notiztyp: zwei Felder, eine Kartenvorlage – wie Ankis „Einfach“.</summary>
    private static string Modell(long modellId, long stapelId, long jetzt) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [modellId.ToString(CultureInfo.InvariantCulture)] = new
            {
                id = modellId,
                name = "BlueprintHub",
                type = 0,
                mod = jetzt,
                usn = -1,
                sortf = 0,
                did = stapelId,
                tags = Array.Empty<string>(),
                vers = Array.Empty<string>(),
                flds = new object[]
                {
                    new { name = "Vorderseite", ord = 0, sticky = false, rtl = false, font = "Arial", size = 20, media = Array.Empty<string>() },
                    new { name = "Rückseite", ord = 1, sticky = false, rtl = false, font = "Arial", size = 20, media = Array.Empty<string>() }
                },
                tmpls = new object[]
                {
                    new
                    {
                        name = "Karte 1",
                        ord = 0,
                        qfmt = "{{Vorderseite}}",
                        afmt = "{{FrontSide}}\n\n<hr id=answer>\n\n{{Rückseite}}",
                        did = (object?)null,
                        bqfmt = "",
                        bafmt = "",
                        bfont = "",
                        bsize = 0
                    }
                },
                css = ".card {\n font-family: arial;\n font-size: 20px;\n text-align: center;\n color: black;\n background-color: white;\n}\n",
                latexPre = "\\documentclass[12pt]{article}\n\\special{papersize=3in,5in}\n\\usepackage[utf8]{inputenc}\n\\usepackage{amssymb,amsmath}\n\\pagestyle{empty}\n\\setlength{\\parindent}{0in}\n\\begin{document}\n",
                latexPost = "\\end{document}",
                latexsvg = false,
                // „req“ sagt Anki, welche Felder gefüllt sein müssen, damit die Vorlage eine
                // Karte ergibt: hier Feld 0 (die Vorderseite).
                req = new object[] { new object[] { 0, "any", new[] { 0 } } }
            }
        });

    /// <summary>Der eine Stapel, in den alles importiert wird.</summary>
    private static string Stapel(long stapelId, string name, long jetzt) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            [stapelId.ToString(CultureInfo.InvariantCulture)] = new
            {
                id = stapelId,
                name,
                mod = jetzt,
                usn = -1,
                lrnToday = new[] { 0, 0 },
                revToday = new[] { 0, 0 },
                newToday = new[] { 0, 0 },
                timeToday = new[] { 0, 0 },
                conf = 1,
                desc = "Aus blueprinthub.org exportiert.",
                dyn = 0,
                collapsed = false,
                browserCollapsed = false,
                extendNew = 10,
                extendRev = 50
            }
        });

    /// <summary>Ankis Standard-Stapeleinstellungen. Der Import ersetzt sie durch die eigenen.</summary>
    private static string StapelEinstellungen() =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["1"] = new
            {
                id = 1,
                name = "Default",
                mod = 0,
                usn = 0,
                maxTaken = 60,
                autoplay = true,
                timer = 0,
                replayq = true,
                @new = new { bury = false, delays = new[] { 1.0, 10.0 }, initialFactor = 2500, ints = new[] { 1, 4, 7 }, order = 1, perDay = 20 },
                rev = new { bury = false, ease4 = 1.3, ivlFct = 1.0, maxIvl = 36500, perDay = 200, hardFactor = 1.2 },
                lapse = new { delays = new[] { 10.0 }, leechAction = 1, leechFails = 8, minInt = 1, mult = 0.0 },
                dyn = false
            }
        });

    /// <summary>Sammlungs-Einstellungen. Für den Import sind nur gültige Werte wichtig.</summary>
    private static string Konfiguration(long modellId, long stapelId) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["nextPos"] = 1,
            ["estTimes"] = true,
            ["activeDecks"] = new[] { stapelId },
            ["sortType"] = "noteFld",
            ["timeLim"] = 0,
            ["sortBackwards"] = false,
            ["addToCur"] = true,
            ["curDeck"] = stapelId,
            ["newBury"] = true,
            ["newSpread"] = 0,
            ["dayLearnFirst"] = false,
            ["schedVer"] = 2,
            ["curModel"] = modellId.ToString(CultureInfo.InvariantCulture)
        });

    /// <summary>Eindeutige Kennung einer Notiz (Anki erkennt daran Doppelte beim Wiederimport).</summary>
    private static string Kennung()
    {
        Span<byte> zufall = stackalloc byte[8];
        RandomNumberGenerator.Fill(zufall);
        return Convert.ToBase64String(zufall).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>HTML wieder herausnehmen – für Sortierfeld und Prüfsumme.</summary>
    private static string NurText(string html) => System.Net.WebUtility.HtmlDecode(
        System.Text.RegularExpressions.Regex.Replace(html, "<[^>]+>", ""));

    /// <summary>
    /// Ankis Feld-Prüfsumme: die ersten acht Hexziffern des SHA-1 der Vorderseite als Zahl.
    /// Anki findet darüber doppelte Notizen.
    /// </summary>
    private static long Pruefsumme(string text)
    {
        var hash = SHA1.HashData(Encoding.UTF8.GetBytes(text));
        return long.Parse(Convert.ToHexString(hash)[..8], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }
}
