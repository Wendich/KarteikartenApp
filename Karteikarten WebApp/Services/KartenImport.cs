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
