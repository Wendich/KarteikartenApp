// ### AUSBAUSTAND 2026-10-24-A ###
using System.Text;
using Karteikarten_WebApp.Models;

namespace Karteikarten_WebApp.Services;

/// <summary>Eine eingelesene CSV-Zeile: Texte plus optionale Bild-Adressen.</summary>
public record CsvKarte(string Vorderseite, string Rueckseite, string BildVorderseite, string BildRueckseite);

/// <summary>
/// CSV-Import und -Export für Karteikarten. Das Format ist Quizlet-kompatibel:
/// eine Karte pro Zeile, Vorder- und Rückseite getrennt durch Komma, Semikolon
/// oder Tabulator (das Trennzeichen wird beim Import automatisch erkannt).
/// Optional folgen zwei weitere Spalten mit Bild-Adressen (Vorderseite, Rückseite).
/// Felder mit Sonderzeichen stehen in doppelten Anführungszeichen (RFC 4180).
/// </summary>
public static class KartenCsv
{
    /// <summary>
    /// Baut den CSV-Text für den Export (mit Kopfzeile). Die beiden Bild-Spalten
    /// werden nur angehängt, wenn mindestens eine Karte ein Bild hat – so bleiben
    /// reine Text-Stapel weiterhin direkt Quizlet-tauglich.
    /// </summary>
    /// <param name="karten">Die zu exportierenden Karten.</param>
    /// <param name="basisUrl">
    /// Optionale Basisadresse (z. B. "https://localhost:5199"), die den lokalen
    /// Bildpfaden vorangestellt wird, damit die Bilder auch außerhalb erreichbar sind.
    /// </param>
    public static string Exportieren(IEnumerable<Karte> karten, string? basisUrl = null)
    {
        var liste = karten.ToList();
        var mitBildern = liste.Any(k => !string.IsNullOrWhiteSpace(k.BildVorderseite)
                                     || !string.IsNullOrWhiteSpace(k.BildRueckseite));

        var sb = new StringBuilder();
        sb.Append(mitBildern
            ? "Vorderseite,Rueckseite,BildVorderseite,BildRueckseite\r\n"
            : "Vorderseite,Rueckseite\r\n");

        foreach (var k in liste)
        {
            sb.Append(Feld(k.Vorderseite));
            sb.Append(',');
            sb.Append(Feld(k.Rueckseite));
            if (mitBildern)
            {
                sb.Append(',');
                sb.Append(Feld(MitBasis(k.BildVorderseite, basisUrl)));
                sb.Append(',');
                sb.Append(Feld(MitBasis(k.BildRueckseite, basisUrl)));
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Stellt lokalen Bildpfaden die Basisadresse voran (falls vorhanden).</summary>
    private static string MitBasis(string? bild, string? basisUrl)
    {
        if (string.IsNullOrWhiteSpace(bild))
            return "";
        if (string.IsNullOrWhiteSpace(basisUrl))
            return bild;
        if (bild.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            bild.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return bild;
        return basisUrl.TrimEnd('/') + bild;
    }

    /// <summary>Feld bei Bedarf in Anführungszeichen setzen (RFC 4180).</summary>
    private static string Feld(string? wert)
    {
        wert ??= "";
        if (wert.Contains('"') || wert.Contains(',') || wert.Contains(';') ||
            wert.Contains('\t') || wert.Contains('\n') || wert.Contains('\r'))
        {
            return "\"" + wert.Replace("\"", "\"\"") + "\"";
        }
        return wert;
    }

    /// <summary>
    /// Liest eine CSV-Datei ein und liefert die Karten. Spalte 1 = Vorderseite,
    /// Spalte 2 = Rückseite, optional Spalte 3 = Bild der Vorderseite und
    /// Spalte 4 = Bild der Rückseite. Erkennt Komma, Semikolon und Tabulator
    /// automatisch und überspringt eine eventuelle Kopfzeile.
    /// Enthält eine Zeile nur drei Spalten und die dritte sieht nach einer
    /// Bildadresse aus, wird sie als Bild der Vorderseite verstanden.
    /// </summary>
    public static List<CsvKarte> Parsen(string text)
    {
        // Anki-Kopfzeilen (z. B. "#separator:tab", "#html:false") überspringen.
        text = System.Text.RegularExpressions.Regex.Replace(text, @"^#(separator|html|guid column|notetype column|deck column|tags column|notetype|deck|tags):[^\r\n]*(\r?\n|$)", "", System.Text.RegularExpressions.RegexOptions.Multiline);
        var zeilen = Zerteile(text);
        var ergebnis = new List<CsvKarte>();

        foreach (var zeile in zeilen)
        {
            if (zeile.Count == 0)
                continue;

            var vorne = zeile[0].Trim();
            var hinten = zeile.Count > 1 ? zeile[1].Trim() : "";
            var bildVorne = zeile.Count > 2 ? zeile[2].Trim() : "";
            var bildHinten = zeile.Count > 3 ? zeile[3].Trim() : "";

            if (vorne.Length == 0 && hinten.Length == 0 && bildVorne.Length == 0 && bildHinten.Length == 0)
                continue;

            // Felder, die offensichtlich keine Bildadresse sind, ignorieren
            // (z. B. Quizlet-Exporte mit zusätzlichen Spalten).
            if (bildVorne.Length > 0 && !SiehtNachBildAus(bildVorne))
                bildVorne = "";
            if (bildHinten.Length > 0 && !SiehtNachBildAus(bildHinten))
                bildHinten = "";

            ergebnis.Add(new CsvKarte(vorne, hinten, bildVorne, bildHinten));
        }

        // Kopfzeile überspringen (eigener Export oder Dateien mit Titelzeile).
        if (ergebnis.Count > 0 && IstKopfzeile(ergebnis[0]))
            ergebnis.RemoveAt(0);

        return ergebnis;
    }

    /// <summary>Grobe Prüfung: http(s)-Adresse oder lokaler Pfad auf eine Bilddatei.</summary>
    private static bool SiehtNachBildAus(string wert)
    {
        if (wert.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            wert.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return true;
        return wert.StartsWith("/uploads/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Erkennt eine Kopfzeile an typischen Begriffen (deutsch + Quizlet/englisch).</summary>
    private static bool IstKopfzeile(CsvKarte erste)
    {
        var v = erste.Vorderseite.ToLowerInvariant();
        var r = erste.Rueckseite.ToLowerInvariant();
        string[] vorneBegriffe = { "vorderseite", "term", "begriff", "frage", "front" };
        string[] hintenBegriffe = { "rueckseite", "rückseite", "definition", "antwort", "back" };
        return vorneBegriffe.Any(b => v.Contains(b)) || hintenBegriffe.Any(b => r.Contains(b));
    }

    /// <summary>Zerteilt den Text zeilen- und feldweise (Zustandsmaschine für Anführungszeichen).</summary>
    private static List<List<string>> Zerteile(string text)
    {
        var trenner = ErkenneTrennzeichen(text);

        var zeilen = new List<List<string>>();
        var zeile = new List<string>();
        var feld = new StringBuilder();
        var inAnfuehrung = false;
        var amFeldAnfang = true;

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];

            if (inAnfuehrung)
            {
                if (c == '"')
                {
                    // Doppeltes Anführungszeichen = ein literales "
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        feld.Append('"');
                        i++;
                    }
                    else
                    {
                        inAnfuehrung = false;
                    }
                }
                else
                {
                    feld.Append(c);
                }
            }
            else if (c == '"' && amFeldAnfang)
            {
                inAnfuehrung = true;
                amFeldAnfang = false;
            }
            else if (c == trenner)
            {
                zeile.Add(feld.ToString());
                feld.Clear();
                amFeldAnfang = true;
            }
            else if (c == '\r')
            {
                // ignorieren (Windows-Zeilenenden)
            }
            else if (c == '\n')
            {
                zeile.Add(feld.ToString());
                feld.Clear();
                zeilen.Add(zeile);
                zeile = new List<string>();
                amFeldAnfang = true;
            }
            else
            {
                feld.Append(c);
                if (c != ' ')
                    amFeldAnfang = false;
            }
        }

        if (feld.Length > 0 || zeile.Count > 0)
        {
            zeile.Add(feld.ToString());
            zeilen.Add(zeile);
        }

        return zeilen;
    }

    /// <summary>
    /// Sucht in der ersten Zeile (außerhalb von Anführungszeichen) das häufigste
    /// Trennzeichen. Quizlet nutzt Tabulator, Excel oft Semikolon, wir Komma.
    /// </summary>
    private static char ErkenneTrennzeichen(string text)
    {
        var komma = 0;
        var semikolon = 0;
        var tab = 0;
        var inAnfuehrung = false;

        foreach (var c in text)
        {
            if (c == '"')
                inAnfuehrung = !inAnfuehrung;
            else if (c == '\n' && !inAnfuehrung)
                break;
            else if (!inAnfuehrung)
            {
                if (c == ',') komma++;
                else if (c == ';') semikolon++;
                else if (c == '\t') tab++;
            }
        }

        if (tab > 0 && tab >= komma && tab >= semikolon) return '\t';
        if (semikolon > komma) return ';';
        return ',';
    }

    /// <summary>Exportiert als Anki-Textdatei (Tabulator, Anführungszeichen bei Sonderzeichen).</summary>
    public static string AnkiExportieren(IEnumerable<Karte> karten)
    {
        static string Feld(string w)
        {
            w ??= "";
            return w.IndexOfAny(new[] { '\t', '\n', '\r', '"' }) >= 0
                ? "\"" + w.Replace("\"", "\"\"") + "\""
                : w;
        }
        var sb = new System.Text.StringBuilder();
        sb.Append("#separator:tab\n#html:false\n");
        foreach (var k in karten)
            sb.Append(Feld(k.Vorderseite)).Append('\t').Append(Feld(k.Rueckseite)).Append('\n');
        return sb.ToString();
    }
}
