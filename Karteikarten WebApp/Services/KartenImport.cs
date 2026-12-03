using System.Text;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>Gemeinsame Abläufe für den Karten-Import (CSV, Quizlet-PDF, Stapel-Neuanlage).</summary>
public static class KartenImport
{
    public sealed record Ergebnis(int Importiert, int DuplikateUebersprungen);

    /// <summary>Normalisiert Text für den Duplikatvergleich (Trim + Unicode-Normalform).</summary>
    public static string Normalisieren(string wert) => wert.Trim().Normalize(NormalizationForm.FormC);

    /// <summary>Singular/Plural für Statusmeldungen.</summary>
    public static string KartenText(int anzahl) => anzahl == 1 ? "Karte" : "Karten";

    /// <summary>Satz über übersprungene Duplikate für Statusmeldungen (leer, wenn keine).</summary>
    public static string DuplikateSatz(int duplikate) =>
        duplikate > 0
            ? $" {duplikate} identische {KartenText(duplikate)} übersprungen."
            : "";

    /// <summary>Lädt die vorhandenen (Vorderseite, Rückseite)-Paare eines Stapels für den Duplikatvergleich.</summary>
    public static async Task<HashSet<(string Vorderseite, string Rueckseite)>> BekannteKartenLadenAsync(AppDbContext db, int stapelId)
    {
        var karten = await db.Karten
            .Where(k => k.StapelId == stapelId)
            .Select(k => new { k.Inhalt!.Vorderseite, k.Inhalt.Rueckseite })
            .ToListAsync();
        return karten
            .Select(k => (Vorderseite: Normalisieren(k.Vorderseite), Rueckseite: Normalisieren(k.Rueckseite)))
            .ToHashSet();
    }

    public sealed record CsvErgebnis(int Importiert, int DuplikateUebersprungen, int BilderGeladen, int BilderFehler);

    /// <summary>
    /// Fügt einem Stapel Karten aus einer CSV-Datei hinzu (Duplikate werden übersprungen).
    /// Mit <paramref name="bildLaden"/> werden die Bild-Adressen aus Spalte 3 und 4 heruntergeladen;
    /// die Funktion liefert den lokalen Pfad oder null, wenn es nicht geklappt hat.
    /// </summary>
    public static async Task<CsvErgebnis> CsvHinzufuegenAsync(AppDbContext db, int stapelId, IEnumerable<CsvKarte> zeilen,
        Func<string, Task<string?>>? bildLaden)
    {
        var bekannt = await BekannteKartenLadenAsync(db, stapelId);
        int importiert = 0, duplikate = 0, bilderGeladen = 0, bilderFehler = 0;

        async Task<string> BildAsync(string? adresse)
        {
            if (bildLaden is null || string.IsNullOrWhiteSpace(adresse))
                return "";
            var pfad = await bildLaden(adresse);
            if (pfad is null)
            {
                bilderFehler++;
                return "";
            }
            bilderGeladen++;
            return pfad;
        }

        foreach (var zeile in zeilen)
        {
            var schluessel = (Vorderseite: Normalisieren(zeile.Vorderseite), Rueckseite: Normalisieren(zeile.Rueckseite));
            if (!bekannt.Add(schluessel))
            {
                duplikate++;
                continue;
            }

            db.Karten.Add(new Karte
            {
                StapelId = stapelId,
                Vorderseite = zeile.Vorderseite,
                Rueckseite = zeile.Rueckseite,
                BildVorderseite = await BildAsync(zeile.BildVorderseite),
                BildRueckseite = await BildAsync(zeile.BildRueckseite),
                Box = 1,
                NaechsteFaelligkeit = DateTime.Now,
                Erstellt = DateTime.Now
            });
            importiert++;
        }
        await db.SaveChangesAsync();

        return new CsvErgebnis(importiert, duplikate, bilderGeladen, bilderFehler);
    }

    /// <summary>Zusatzsätze über Duplikate und Bilder für die Meldung nach einem CSV-Import.</summary>
    public static string CsvZusatz(CsvErgebnis e)
    {
        var text = DuplikateSatz(e.DuplikateUebersprungen);
        if (e.BilderGeladen > 0)
            text += $" 🖼️ {e.BilderGeladen} Bilder übernommen.";
        if (e.BilderFehler > 0)
            text += $" ⚠️ {e.BilderFehler} Bilder konnten nicht geladen werden (Adresse nicht erreichbar oder kein unterstütztes Format) – die Karten wurden trotzdem angelegt.";
        return text;
    }

    /// <summary>Liest eine hochgeladene CSV-Datei als Text (UTF-8, BOM wird erkannt).</summary>
    public static async Task<string> CsvTextLesenAsync(IFormFile datei)
    {
        using var reader = new StreamReader(datei.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync();
    }

    /// <summary>
    /// Fügt einem Stapel Karten ohne Bilder hinzu; identische Paare (vorhanden oder doppelt in der Eingabe)
    /// werden übersprungen. Speichert am Ende einmal.
    /// </summary>
    public static async Task<Ergebnis> KartenHinzufuegenAsync(AppDbContext db, int stapelId, IEnumerable<(string Vorne, string Hinten)> paare)
    {
        var bekannt = await BekannteKartenLadenAsync(db, stapelId);
        var importiert = 0;
        var duplikate = 0;

        foreach (var (vorne, hinten) in paare)
        {
            var schluessel = (Vorderseite: Normalisieren(vorne), Rueckseite: Normalisieren(hinten));
            if (!bekannt.Add(schluessel))
            {
                duplikate++;
                continue;
            }

            db.Karten.Add(new Karte
            {
                StapelId = stapelId,
                Vorderseite = vorne,
                Rueckseite = hinten,
                Box = 1,
                NaechsteFaelligkeit = DateTime.Now,
                Erstellt = DateTime.Now
            });
            importiert++;
        }
        await db.SaveChangesAsync();

        return new Ergebnis(importiert, duplikate);
    }
}
