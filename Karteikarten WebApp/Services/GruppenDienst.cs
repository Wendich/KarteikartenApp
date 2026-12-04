using System.Text.RegularExpressions;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Daten für die gemeinsame Kategorie-Auswahl (Stapel und öffentliche Notizen). <paramref name="Praefix"/> macht
/// die HTML-Ids eindeutig, wenn mehrere Formulare auf einer Seite die Auswahl enthalten.
/// </summary>
public record GruppeAuswahlModel(List<Gruppe> Gruppen, string? Wahl, string? NeuerName, string? Fehler = null, string Praefix = "");

/// <summary>Auswahl, Anlage und Pflege der Stapel-Gruppierungen eines Benutzers.</summary>
public static partial class GruppenDienst
{
    public const string NeuWert = "neu";

    /// <summary>Präfix für Standard-Kategorien, die der Benutzer noch nicht hat (Wert „std:Deutsch - Englisch“).</summary>
    public const string StandardPraefix = "std:";

    /// <summary>Kategorien, die immer zur Auswahl stehen, auch wenn der Benutzer sie noch nicht angelegt hat.</summary>
    public static IReadOnlyList<string> StandardNamen { get; } =
        VokabelSets.Alle.Select(s => s.GruppenName).Distinct().ToList();

    /// <summary>Alle Einträge der Auswahl: eigene Kategorien plus fehlende Standard-Kategorien, nach Name sortiert.</summary>
    public static List<(string Wert, string Name)> AuswahlEintraege(IEnumerable<Gruppe> gruppen)
    {
        var liste = gruppen.Select(g => (Wert: g.Id.ToString(), g.Name)).ToList();
        foreach (var n in StandardNamen)
            if (!liste.Any(e => Gleich(e.Name, n)))
                liste.Add((StandardPraefix + n, n));
        return liste.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    [GeneratedRegex("\\s+")]
    private static partial Regex Leerraum();

    public static string Bereinigen(string? name)
    {
        var n = Leerraum().Replace((name ?? "").Trim(), " ");
        return n.Length > Gruppe.NameMaxLaenge ? n[..Gruppe.NameMaxLaenge].TrimEnd() : n;
    }

    public static bool Gleich(string a, string b) =>
        string.Equals(a.Trim().Normalize(), b.Trim().Normalize(), StringComparison.CurrentCultureIgnoreCase);

    public static Task<List<Gruppe>> LadenAsync(AppDbContext db, string benutzer) =>
        db.Gruppen.Where(g => g.UserId == benutzer).OrderBy(g => g.Name).ToListAsync();

    /// <summary>
    /// Ermittelt die gewählte Gruppe (vorhandene Id oder „neu“ mit Namen). Eine neue Gruppe wird nur dem
    /// Kontext hinzugefügt und mit dem nächsten SaveChanges gespeichert. Ein gleichnamige Gruppe wird wiederverwendet.
    /// </summary>
    public static async Task<(Gruppe? Gruppe, string? Fehler)> AufloesenAsync(
        AppDbContext db, string benutzer, string? wahl, string? neuerName)
    {
        var vorhandene = await LadenAsync(db, benutzer);

        if (wahl is not null && wahl.StartsWith(StandardPraefix, StringComparison.Ordinal))
        {
            var std = StandardNamen.FirstOrDefault(n => Gleich(n, wahl[StandardPraefix.Length..]));
            if (std is null)
                return (null, "Bitte wähle eine Kategorie aus oder lege eine neue an.");
            wahl = NeuWert;
            neuerName = std;
        }

        if (wahl == NeuWert || (string.IsNullOrEmpty(wahl) && vorhandene.Count == 0))
        {
            var name = Bereinigen(neuerName);
            if (name.Length == 0)
                return (null, "Bitte einen Namen für die neue Kategorie eingeben.");

            var gefunden = vorhandene.FirstOrDefault(g => Gleich(g.Name, name));
            if (gefunden is not null)
                return (gefunden, null);
            if (vorhandene.Count >= Gruppe.MaxProBenutzer)
                return (null, $"Du kannst höchstens {Gruppe.MaxProBenutzer} Kategorien anlegen.");

            var neu = new Gruppe { UserId = benutzer, Name = name };
            db.Gruppen.Add(neu);
            return (neu, null);
        }

        if (int.TryParse(wahl, out var id) && vorhandene.FirstOrDefault(g => g.Id == id) is { } gewaehlt)
            return (gewaehlt, null);

        return (null, "Bitte wähle eine Kategorie aus oder lege eine neue an.");
    }

    /// <summary>Findet oder erzeugt eine Gruppe mit diesem Namen (für systemseitige Stapel und Kopien).</summary>
    public static async Task<Gruppe> FindenOderAnlegenAsync(AppDbContext db, string benutzer, string name)
    {
        name = Bereinigen(name);
        if (name.Length == 0)
            name = "Allgemein";
        var vorhandene = await LadenAsync(db, benutzer);
        var gefunden = vorhandene.FirstOrDefault(g => Gleich(g.Name, name));
        if (gefunden is not null)
            return gefunden;
        var neu = new Gruppe { UserId = benutzer, Name = name };
        db.Gruppen.Add(neu);
        return neu;
    }

    /// <summary>
    /// Einmalige Umstellung der früheren Freitext-Kategorie: Aus jeder Kategorie wird eine Gruppe,
    /// Stapel ohne Kategorie landen in „Allgemein“. Läuft bei jedem Start, tut aber nur etwas für Stapel ohne Gruppe.
    /// </summary>
    public static async Task AltbestandUmstellenAsync(AppDbContext db, ILogger log)
    {
        var ohne = await db.Stapel
            .Where(s => s.GruppeId == null && s.UserId != VokabelSets.SystemBenutzer)
            .ToListAsync();
        if (ohne.Count == 0)
            return;

        foreach (var nutzer in ohne.GroupBy(s => s.UserId))
        {
            var gruppen = await LadenAsync(db, nutzer.Key);
            foreach (var stapel in nutzer)
            {
                var name = Bereinigen(stapel.Kategorie);
                if (name.Length == 0)
                    name = "Allgemein";
                var gruppe = gruppen.FirstOrDefault(g => Gleich(g.Name, name));
                if (gruppe is null)
                {
                    gruppe = new Gruppe { UserId = nutzer.Key, Name = name };
                    db.Gruppen.Add(gruppe);
                    gruppen.Add(gruppe);
                }
                stapel.Gruppe = gruppe;
            }
        }
        await db.SaveChangesAsync();
        log.LogInformation("Gruppen: {Anzahl} bestehende Stapel wurden Gruppen zugeordnet.", ohne.Count);
    }
}
