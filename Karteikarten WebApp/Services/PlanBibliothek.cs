using System.Text.Json;
using System.Text.Json.Serialization;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Die Planbibliothek hinter dem Reiter „📐 Pläne“: vermessene Architekturpläne fremder
/// Häuser, und zu jedem Haus die Aufnahmen desselben Baus.
///
/// Woher: Historic American Buildings Survey (HABS) der Library of Congress, geholt über
/// Wikimedia Commons mit deploy/plaene/einrichten.sh. Die Blätter sind Werke der
/// US-Bundesregierung und damit gemeinfrei; die Herkunft steht trotzdem an jedem Blatt.
///
/// Dasselbe Muster wie „Foto retten“ und PhotoCraft: Die Bilder liegen außerhalb des
/// Projekts (nicht in Git, einige hundert MB) und werden nur ausgeliefert. Fehlen sie,
/// zeigt die Seite einen Hinweis statt einer Fehlermeldung.
///
/// Das Verzeichnis (plaene.json) wird beim ersten Zugriff gelesen und gemerkt; ändert sich
/// die Datei, liest der nächste Zugriff sie neu. Ein Neustart ist dafür nicht nötig.
/// </summary>
public static class PlanBibliothek
{
    /// <summary>Die Seite selbst.</summary>
    public const string Pfad = "/plaene";

    /// <summary>Darunter liegen die Bilddateien (statisch, mit langem Zwischenspeicher).</summary>
    public const string BildPfad = "/plaene/bilder";

    /// <summary>Ordner mit „bilder/“ und „plaene.json“. Einstellbar über Plaene:Ordner.</summary>
    public static string Ordner(IConfiguration einstellungen)
        => einstellungen["Plaene:Ordner"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "plaene");

    public static string BilderOrdner(IConfiguration einstellungen)
        => Path.Combine(Ordner(einstellungen), "bilder");

    public static string VerzeichnisDatei(IConfiguration einstellungen)
        => Path.Combine(Ordner(einstellungen), "plaene.json");

    /// <summary>true, wenn auf diesem Server eine Bibliothek liegt.</summary>
    public static bool Verfuegbar(IConfiguration einstellungen)
        => File.Exists(VerzeichnisDatei(einstellungen));

    // ------------------------------------------------------------------ Datenform

    /// <summary>Ein Bild: Planblatt oder Aufnahme. Pfade sind relativ zu <see cref="BildPfad"/>.</summary>
    public sealed record Bild(
        string Datei,
        string Vorschau,
        int Breite,
        int Hoehe,
        string Quelle)
    {
        public Bild() : this("", "", 0, 0, "") { }

        /// <summary>Nummer des Blattes (bei Aufnahmen 0).</summary>
        public int Nummer { get; init; }

        /// <summary>Wie viele Blätter das Original insgesamt hat (0 = unbekannt).</summary>
        public int VonBlaettern { get; init; }

        public string Adresse => BildPfad + "/" + Datei;
        public string VorschauAdresse => BildPfad + "/" + Vorschau;

        /// <summary>Beschriftung für Vorschau und Alternativtext.</summary>
        public string Beschriftung => VonBlaettern > 0
            ? $"Blatt {Nummer} von {VonBlaettern}"
            : Nummer > 0 ? $"Blatt {Nummer}" : "Aufnahme";
    }

    /// <summary>Ein Bauwerk mit seinen Blättern und Aufnahmen.</summary>
    public sealed record Gebaeude(
        string Schluessel,
        string Sammlung,
        string Name,
        string Ort,
        string Bundesstaat)
    {
        public Gebaeude() : this("", "", "", "", "") { }

        public string Adresse { get; init; } = "";
        public string Landkreis { get; init; } = "";
        public string Land { get; init; } = "";
        public string Kennung { get; init; } = "";
        public string Datierung { get; init; } = "";
        public string Beteiligte { get; init; } = "";
        public string Lizenz { get; init; } = "";
        public string Vorschau { get; init; } = "";
        // Bewusst List<> und nicht IReadOnlyList<>: So ist ohne Nachdenken klar, dass
        // System.Text.Json die Liste selbst anlegen kann.
        public List<Bild> Blaetter { get; init; } = [];
        public List<Bild> Fotos { get; init; } = [];

        public string VorschauAdresse => BildPfad + "/" + Vorschau;

        /// <summary>„Vergennes, Vermont“ – was unter dem Namen steht.</summary>
        public string OrtZeile => string.Join(", ",
            new[] { Ort, Bundesstaat }.Where(t => !string.IsNullOrWhiteSpace(t)));

        /// <summary>Alles, worüber die Suche gehen soll.</summary>
        public string Suchtext => string.Join(" ",
            Name, Ort, Landkreis, Bundesstaat, Adresse, Kennung).ToLowerInvariant();
    }

    /// <summary>Woher eine Gruppe von Bauwerken stammt (heute nur HABS).</summary>
    public sealed record Sammlung(
        string Name,
        string Kurz,
        string Herausgeber,
        string Lizenz,
        string LizenzUrl,
        string Ueber,
        string Quelle)
    {
        public Sammlung() : this("", "", "", "", "", "", "") { }
    }

    public sealed record Verzeichnis(
        string Erzeugt,
        Dictionary<string, Sammlung> Sammlungen,
        List<Gebaeude> Gebaeude)
    {
        public Verzeichnis() : this("", new Dictionary<string, Sammlung>(), []) { }

        public static readonly Verzeichnis Leer = new();
    }

    // ------------------------------------------------------------------ Lesen und Merken

    private static readonly JsonSerializerOptions Regeln = new()
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private static readonly object Schloss = new();
    private static Verzeichnis? gemerkt;
    private static string gemerkterPfad = "";
    private static DateTime gemerkterStand;

    /// <summary>
    /// Das Verzeichnis, aus dem Zwischenspeicher. Wird die Datei neu geschrieben (ein zweiter
    /// Lauf des Einrichtskripts), merkt das der nächste Aufruf am Änderungsdatum.
    /// </summary>
    public static Verzeichnis Alles(IConfiguration einstellungen)
    {
        var datei = VerzeichnisDatei(einstellungen);
        DateTime stand;
        try
        {
            var angaben = new FileInfo(datei);
            if (!angaben.Exists) return Verzeichnis.Leer;
            stand = angaben.LastWriteTimeUtc;
        }
        catch (Exception)
        {
            return Verzeichnis.Leer;
        }

        lock (Schloss)
        {
            if (gemerkt is not null && gemerkterPfad == datei && gemerkterStand == stand)
                return gemerkt;
            try
            {
                using var strom = File.OpenRead(datei);
                var gelesen = JsonSerializer.Deserialize<Verzeichnis>(strom, Regeln) ?? Verzeichnis.Leer;
                gemerkt = gelesen;
                gemerkterPfad = datei;
                gemerkterStand = stand;
                return gelesen;
            }
            catch (Exception)
            {
                // Halb geschriebene oder kaputte Datei: lieber eine leere Bibliothek mit
                // Hinweis als eine Fehlerseite.
                return Verzeichnis.Leer;
            }
        }
    }

    /// <summary>Ein einzelnes Bauwerk, oder null.</summary>
    public static Gebaeude? Finden(IConfiguration einstellungen, string? schluessel)
        => string.IsNullOrWhiteSpace(schluessel)
            ? null
            : Alles(einstellungen).Gebaeude.FirstOrDefault(
                g => string.Equals(g.Schluessel, schluessel, StringComparison.OrdinalIgnoreCase));

    /// <summary>Suche über Name, Ort, Landkreis, Bundesstaat und Kennung, dazu ein Ortsfilter.</summary>
    public static IReadOnlyList<Gebaeude> Suchen(IConfiguration einstellungen, string? text, string? bundesstaat)
    {
        IEnumerable<Gebaeude> treffer = Alles(einstellungen).Gebaeude;

        if (!string.IsNullOrWhiteSpace(bundesstaat))
            treffer = treffer.Where(g => string.Equals(g.Bundesstaat, bundesstaat, StringComparison.OrdinalIgnoreCase));

        if (!string.IsNullOrWhiteSpace(text))
        {
            // Jedes Wort muss vorkommen, Reihenfolge egal – so findet „haus texas“ auch
            // „Sam Houston House, Huntsville, Texas“.
            var woerter = text.ToLowerInvariant()
                .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            treffer = treffer.Where(g => woerter.All(w => g.Suchtext.Contains(w, StringComparison.Ordinal)));
        }

        return treffer.ToList();
    }

    /// <summary>Alle Bundesstaaten, die in der Bibliothek vorkommen – für die Auswahlliste.</summary>
    public static IReadOnlyList<string> Bundesstaaten(IConfiguration einstellungen)
        => Alles(einstellungen).Gebaeude
            .Select(g => g.Bundesstaat)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b, StringComparer.CurrentCulture)
            .ToList();

    /// <summary>Die Sammlung eines Bauwerks (für Lizenz und Herkunft unter dem Plan).</summary>
    public static Sammlung? SammlungVon(IConfiguration einstellungen, Gebaeude gebaeude)
        => Alles(einstellungen).Sammlungen.TryGetValue(gebaeude.Sammlung, out var s) ? s : null;
}
