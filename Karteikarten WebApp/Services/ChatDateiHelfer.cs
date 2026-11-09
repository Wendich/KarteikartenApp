// ### AUSBAUSTAND 2026-10-26-A ###
using System.Text;
using System.Text.RegularExpressions;
using Karteikarten_WebApp.Models;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Hilfen rund um Dateien im AI-Chat:
/// <list type="bullet">
/// <item>Codeblöcke (```csv … ```) aus Antworten herauslösen und als Datei anbieten,</item>
/// <item>lange Listen (z. B. 700 Vokabeln) in Runden à 100 Einträgen erzeugen lassen,</item>
/// <item>Anhänge (Textdateien) prüfen.</item>
/// </list>
/// Hintergrund: Ein Sprachmodell liefert pro Antwort nur eine begrenzte Textmenge
/// und hört bei langen Listen meist nach 50–150 Zeilen auf. Deshalb wird eine
/// große Datei Stück für Stück erzeugt und dabei auf Doppelte geprüft.
/// </summary>
public static class ChatDateiHelfer
{
    /// <summary>Höchstzahl an Einträgen für einen Datei-Auftrag.</summary>
    public const int MaxEintraege = 2000;

    /// <summary>Einträge pro KI-Runde.</summary>
    public const int RundenGroesse = 100;

    /// <summary>Nach so vielen erfolglosen Runden in Folge wird abgebrochen.</summary>
    public const int MaxFehlversuche = 3;

    /// <summary>Maximale Größe eines Anhangs.</summary>
    public const long MaxAnhangBytes = 300 * 1024;

    /// <summary>Erlaubte Anhänge (reine Textformate).</summary>
    public static readonly string[] AnhangEndungen =
        { ".txt", ".csv", ".tsv", ".md", ".json", ".xml", ".html", ".htm", ".log", ".yaml", ".yml", ".ini", ".srt" };

    public static string AnhangAccept => string.Join(",", AnhangEndungen);

    /// <summary>Wählbare Dateiformate für Datei-Aufträge.</summary>
    public static readonly (string Wert, string Name)[] Formate =
    {
        ("karten", "CSV für Karteikarten (Vorderseite;Rückseite)"),
        ("csv", "CSV mit eigenen Spalten"),
        ("txt", "Textliste (ein Eintrag pro Zeile)"),
    };

    public static string FormatBereinigen(string? format)
        => format is "karten" or "csv" or "txt" ? format : "karten";

    public static string FormatName(string? format)
        => Formate.FirstOrDefault(f => f.Wert == format).Name ?? "CSV";

    // =====================================================================
    // Codeblöcke
    // =====================================================================

    /// <summary>Ein Codeblock aus einer KI-Antwort.</summary>
    public sealed record CodeBlock(int Nummer, string Sprache, string Inhalt, string Endung)
    {
        public int Zeilen => Inhalt.Length == 0 ? 0 : Inhalt.Count(c => c == '\n') + 1;
        public bool IstCsv => Endung is ".csv" or ".tsv";
    }

    /// <summary>
    /// Sucht alle ```-Blöcke. Ein nicht geschlossener letzter Block (Antwort wurde
    /// abgeschnitten) wird bis zum Textende übernommen.
    /// </summary>
    public static List<CodeBlock> CodeBloecke(string? text)
    {
        var liste = new List<CodeBlock>();
        if (string.IsNullOrEmpty(text))
            return liste;

        var pos = 0;
        while (pos < text.Length)
        {
            var start = text.IndexOf("```", pos, StringComparison.Ordinal);
            if (start < 0)
                break;

            var zeilenEnde = text.IndexOf('\n', start);
            if (zeilenEnde < 0)
                break;

            var sprache = text[(start + 3)..zeilenEnde].Trim();
            var leer = sprache.IndexOfAny(new[] { ' ', '\t' });
            if (leer > 0)
                sprache = sprache[..leer];
            sprache = sprache.ToLowerInvariant();

            var ende = text.IndexOf("```", zeilenEnde + 1, StringComparison.Ordinal);
            var inhalt = ende < 0 ? text[(zeilenEnde + 1)..] : text[(zeilenEnde + 1)..ende];
            inhalt = inhalt.TrimEnd('\r', '\n', ' ');

            if (inhalt.Length > 0)
                liste.Add(new CodeBlock(liste.Count + 1, sprache, inhalt, EndungFuer(sprache, inhalt)));

            if (ende < 0)
                break;
            pos = ende + 3;
        }

        return liste;
    }

    /// <summary>Dateiendung aus der Sprachangabe des Codeblocks (ersatzweise geraten).</summary>
    public static string EndungFuer(string sprache, string inhalt) => sprache switch
    {
        "csv" => ".csv",
        "tsv" => ".tsv",
        "json" => ".json",
        "md" or "markdown" => ".md",
        "html" or "htm" => ".html",
        "xml" => ".xml",
        "py" or "python" => ".py",
        "js" or "javascript" => ".js",
        "ts" or "typescript" => ".ts",
        "cs" or "csharp" or "c#" => ".cs",
        "java" => ".java",
        "sql" => ".sql",
        "css" => ".css",
        "yaml" or "yml" => ".yaml",
        "sh" or "bash" or "shell" => ".sh",
        "ps1" or "powershell" => ".ps1",
        "ini" => ".ini",
        _ => SiehtNachCsvAus(inhalt) ? ".csv" : ".txt"
    };

    /// <summary>Mindestens zwei Zeilen und fast alle enthalten dasselbe Trennzeichen.</summary>
    public static bool SiehtNachCsvAus(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var zeilen = text.Split('\n').Select(z => z.Trim()).Where(z => z.Length > 0).ToList();
        if (zeilen.Count < 2)
            return false;

        var grenze = zeilen.Count * 0.8;
        return zeilen.Count(z => z.Contains(';')) >= grenze
               || zeilen.Count(z => z.Contains('\t')) >= grenze
               || zeilen.Count(z => z.Contains(',')) >= grenze;
    }

    public static string MimeTyp(string endung) => endung switch
    {
        ".csv" => "text/csv; charset=utf-8",
        ".tsv" => "text/tab-separated-values; charset=utf-8",
        ".json" => "application/json; charset=utf-8",
        ".html" => "text/html; charset=utf-8",
        ".md" => "text/markdown; charset=utf-8",
        ".xml" => "application/xml; charset=utf-8",
        _ => "text/plain; charset=utf-8"
    };

    /// <summary>Text als Bytes – CSV/TXT mit BOM, damit Excel die Umlaute/Akzente (ñ, á …) richtig zeigt.</summary>
    public static byte[] AlsBytes(string text, string endung)
    {
        var daten = Encoding.UTF8.GetBytes(text);
        return endung is ".csv" or ".tsv" or ".txt"
            ? Encoding.UTF8.GetPreamble().Concat(daten).ToArray()
            : daten;
    }

    /// <summary>Sicherer Dateiname aus einem beliebigen Text, z. B. „700-spanisch-vokabeln.csv“.</summary>
    public static string DateiName(string? text, string endung)
    {
        var sb = new StringBuilder();
        foreach (var c in (text ?? "").Trim().ToLowerInvariant())
        {
            if (sb.Length >= 50)
                break;
            if (char.IsLetterOrDigit(c))
                sb.Append(c switch { 'ä' => "ae", 'ö' => "oe", 'ü' => "ue", 'ß' => "ss", _ => c.ToString() });
            else if (sb.Length > 0 && sb[^1] != '-')
                sb.Append('-');
        }

        var name = sb.ToString().Trim('-');
        if (name.Length == 0)
            name = "ki-datei";
        return name + endung;
    }

    // =====================================================================
    // Lange Listen in Runden erzeugen
    // =====================================================================

    /// <summary>Anweisung an die KI für eine Runde.</summary>
    public static string SystemPrompt(string format, bool mitKopfzeile)
    {
        const string basis =
            "Du erzeugst Datensätze für eine Datei, die automatisch weiterverarbeitet wird. " +
            "Antworte AUSSCHLIESSLICH mit Datenzeilen – keine Einleitung, keine Erklärungen, keine Nummerierung, " +
            "keine Aufzählungszeichen, keine Codeblöcke (```), keine Leerzeilen, kein Schlusssatz. ";

        return format switch
        {
            "txt" => basis + "Genau ein Eintrag pro Zeile.",
            "csv" => basis +
                     "Jede Zeile hat dieselben Spalten, Trennzeichen ist das Semikolon (;). " +
                     "Enthält ein Feld ein Semikolon, setze es in doppelte Anführungszeichen. " +
                     (mitKopfzeile
                         ? "Die ERSTE Zeile ist eine Kopfzeile mit sinnvollen Spaltennamen, danach folgen die Datenzeilen."
                         : "Gib KEINE Kopfzeile aus, nur Datenzeilen."),
            _ => basis +
                 "Jede Zeile ist eine Karteikarte mit genau zwei Feldern, getrennt durch ein Semikolon: Vorderseite;Rückseite. " +
                 "Gib KEINE Kopfzeile aus. Enthält ein Feld ein Semikolon, setze es in doppelte Anführungszeichen. " +
                 "Bei Vokabeln steht die Fremdsprache auf der Vorderseite, sofern der Nutzer nichts anderes verlangt."
        };
    }

    /// <summary>Auftrag für eine Runde inkl. Liste der schon vorhandenen Einträge.</summary>
    public static string RundenPrompt(string auftrag, int anzahl, int bisher, int ziel, IReadOnlyList<string> vorhanden)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Auftrag des Nutzers:");
        sb.AppendLine("\"\"\"");
        sb.AppendLine(auftrag.Length > 20000 ? auftrag[..20000] : auftrag);
        sb.AppendLine("\"\"\"");
        sb.AppendLine();
        sb.AppendLine($"Erzeuge jetzt genau {anzahl} NEUE Einträge (Einträge {bisher + 1} bis {bisher + anzahl} von insgesamt {ziel}).");

        if (vorhanden.Count > 0)
        {
            // Liste notfalls kürzen (die neuesten Einträge behalten).
            var liste = string.Join(", ", vorhanden);
            if (liste.Length > 15000)
                liste = "…" + liste[^15000..];

            sb.AppendLine("Diese Einträge gibt es bereits – wiederhole KEINEN davon, auch nicht in leicht veränderter Form:");
            sb.AppendLine(liste);
        }

        sb.AppendLine();
        sb.Append($"Gib jetzt genau {anzahl} Zeilen aus.");
        return sb.ToString();
    }

    private static readonly Regex Nummerierung = new(@"^\s*(?:\d{1,4}[.)]|[-*•–])\s+", RegexOptions.Compiled);

    /// <summary>
    /// Wertet die KI-Antwort einer Runde aus. Liefert ggf. die Kopfzeile (nur CSV,
    /// erste Runde) sowie die Zeilen jeweils mit einem Vergleichsschlüssel gegen Doppelte.
    /// </summary>
    public static (string? Kopf, List<(string Schluessel, string Zeile)> Zeilen) ZeilenAuswerten(
        string? antwort, string format, bool kopfErwartet)
    {
        string? kopf = null;
        var zeilen = new List<(string, string)>();
        if (string.IsNullOrWhiteSpace(antwort))
            return (kopf, zeilen);

        foreach (var roh in antwort.Replace("\r", "").Split('\n'))
        {
            var zeile = roh.Trim();
            if (zeile.Length == 0 || zeile.StartsWith("```"))
                continue;

            zeile = Nummerierung.Replace(zeile, "").Trim();
            if (zeile.Length == 0)
                continue;

            switch (format)
            {
                case "txt":
                    zeilen.Add((Normal(zeile), zeile));
                    break;

                case "csv":
                {
                    if (!zeile.Contains(';') && zeile.Contains('\t'))
                        zeile = string.Join(";", Zerlegen(zeile, '\t').Select(Feld));
                    if (!zeile.Contains(';'))
                        continue; // Fließtext statt Datenzeile

                    if (kopfErwartet && kopf is null)
                    {
                        kopf = zeile;
                        continue;
                    }

                    var felder = Zerlegen(zeile, ';');
                    zeilen.Add((Normal(felder[0]), zeile));
                    break;
                }

                default: // karten
                {
                    var felder = KartenFelder(zeile);
                    if (felder is null)
                        continue;

                    var (vorne, hinten) = felder.Value;
                    var v = vorne.ToLowerInvariant();
                    var h = hinten.ToLowerInvariant();
                    if (v.Contains("vorderseite") || h.Contains("rückseite") || h.Contains("rueckseite"))
                        continue; // Kopfzeile trotz Anweisung

                    zeilen.Add((Normal(vorne), Feld(vorne) + ";" + Feld(hinten)));
                    break;
                }
            }
        }

        return (kopf, zeilen);
    }

    /// <summary>Teilt eine Karteikarten-Zeile in Vorder- und Rückseite (mehrere Trennzeichen erlaubt).</summary>
    private static (string, string)? KartenFelder(string zeile)
    {
        List<string>? felder = null;
        if (zeile.Contains(';'))
            felder = Zerlegen(zeile, ';');
        else if (zeile.Contains('\t'))
            felder = Zerlegen(zeile, '\t');
        else
        {
            foreach (var trenner in new[] { " – ", " - ", " = ", " :: ", " → ", " -> " })
            {
                var pos = zeile.IndexOf(trenner, StringComparison.Ordinal);
                if (pos > 0)
                {
                    felder = new List<string> { zeile[..pos], zeile[(pos + trenner.Length)..] };
                    break;
                }
            }
        }

        if (felder is null || felder.Count < 2)
            return null;

        var vorne = felder[0].Trim();
        var hinten = string.Join("; ", felder.Skip(1).Select(f => f.Trim()).Where(f => f.Length > 0));
        if (vorne.Length == 0 || hinten.Length == 0)
            return null;

        return (vorne, hinten);
    }

    /// <summary>Zerlegt eine Zeile am Trennzeichen und beachtet Anführungszeichen.</summary>
    public static List<string> Zerlegen(string zeile, char trenner)
    {
        var felder = new List<string>();
        var feld = new StringBuilder();
        var inAnfuehrung = false;

        for (var i = 0; i < zeile.Length; i++)
        {
            var c = zeile[i];
            if (inAnfuehrung)
            {
                if (c == '"' && i + 1 < zeile.Length && zeile[i + 1] == '"')
                {
                    feld.Append('"');
                    i++;
                }
                else if (c == '"')
                    inAnfuehrung = false;
                else
                    feld.Append(c);
            }
            else if (c == '"' && feld.ToString().Trim().Length == 0)
            {
                feld.Clear();
                inAnfuehrung = true;
            }
            else if (c == trenner)
            {
                felder.Add(feld.ToString());
                feld.Clear();
            }
            else
                feld.Append(c);
        }

        felder.Add(feld.ToString());
        return felder;
    }

    /// <summary>CSV-Feld bei Bedarf in Anführungszeichen setzen.</summary>
    public static string Feld(string? wert)
    {
        wert = (wert ?? "").Trim();
        return wert.IndexOfAny(new[] { '"', ';', ',', '\t', '\n', '\r' }) >= 0
            ? "\"" + wert.Replace("\"", "\"\"") + "\""
            : wert;
    }

    private static string Normal(string text) => text.Trim().Trim('"').Trim().ToLowerInvariant();

    /// <summary>Erste Felder (bzw. Zeilen) der bisherigen Einträge – für den Doppelten-Abgleich.</summary>
    public static List<string> VorhandeneEintraege(ChatDatei datei)
    {
        var liste = new List<string>();
        if (string.IsNullOrEmpty(datei.Inhalt))
            return liste;

        foreach (var zeile in datei.Inhalt.Split('\n'))
        {
            if (zeile.Length == 0)
                continue;
            liste.Add(datei.Format == "txt" ? zeile.Trim() : Zerlegen(zeile, ';')[0].Trim());
        }
        return liste;
    }

    public static HashSet<string> Schluessel(IEnumerable<string> eintraege)
        => new(eintraege.Select(Normal), StringComparer.Ordinal);

    /// <summary>Kompletter Dateiinhalt (Kopfzeile + Daten, Windows-Zeilenenden für Excel).</summary>
    public static string GesamtText(ChatDatei datei)
    {
        var zeilen = string.IsNullOrEmpty(datei.Inhalt)
            ? new List<string>()
            : datei.Inhalt.Split('\n').Where(z => z.Length > 0).ToList();

        if (!string.IsNullOrWhiteSpace(datei.Kopf))
            zeilen.Insert(0, datei.Kopf);

        return string.Join("\r\n", zeilen) + "\r\n";
    }

    public static string Endung(ChatDatei datei) => Path.GetExtension(datei.Name) is { Length: > 0 } e ? e : ".csv";

    /// <summary>Text der Abschlussnachricht im Chat.</summary>
    public static string Zusammenfassung(ChatDatei datei)
    {
        var sb = new StringBuilder();
        if (datei.Anzahl >= datei.ZielAnzahl)
            sb.AppendLine($"✅ Datei „{datei.Name}“ ist fertig: {datei.Anzahl} Einträge ({FormatName(datei.Format)}).");
        else
        {
            sb.AppendLine($"⚠️ Datei „{datei.Name}“ erstellt, aber nur {datei.Anzahl} von {datei.ZielAnzahl} Einträgen.");
            if (!string.IsNullOrWhiteSpace(datei.LetzterFehler))
                sb.AppendLine("Grund: " + datei.LetzterFehler);
            sb.AppendLine("Tipp: Formuliere den Auftrag genauer oder sende ihn erneut mit einer kleineren Zielanzahl.");
        }

        sb.AppendLine($"Erzeugt in {datei.Runden} Runden, doppelte Einträge wurden automatisch entfernt.");

        var vorschau = datei.Inhalt.Split('\n').Where(z => z.Length > 0).Take(10).ToList();
        if (vorschau.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Vorschau (erste Zeilen):");
            if (!string.IsNullOrWhiteSpace(datei.Kopf))
                sb.AppendLine(datei.Kopf);
            foreach (var z in vorschau)
                sb.AppendLine(z);
            if (datei.Anzahl > vorschau.Count)
                sb.AppendLine($"… und {datei.Anzahl - vorschau.Count} weitere");
        }

        return sb.ToString().TrimEnd();
    }
}
