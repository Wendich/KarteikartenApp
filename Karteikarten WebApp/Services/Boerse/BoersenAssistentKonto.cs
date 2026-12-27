using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Assistent gehört dem Konto: Einstellungen, Vorlieben und Gespräch liegen je Konto in einer eigenen Datei auf dem Server.
///
/// <para>Die <b>Ursprungsfassung</b> ist <see cref="BoersenAssistent"/> ohne solche Angaben. Sie ist für alle dieselbe und wächst mit jedem Update mit;
/// gespeichert wird hier nur, worin ein Konto davon abweicht. „Zurücksetzen“ löscht also nur diese Abweichungen.</para>
/// </summary>
public static class BoersenAssistentKonto
{
    public const int MaxVorlieben = 30, MaxZeichen = 200;
    private const int MaxGespraech = 600_000;
    public static readonly string[] Laengen = ["kurz", "normal", "ausführlich"];

    public sealed class Fassung
    {
        public string Laenge { get; set; } = "normal";
        /// <summary>Leer heißt: der Assistent wählt selbst.</summary>
        public string Takt { get; set; } = "";
        public int Tage { get; set; }
        public List<string> Vorlieben { get; set; } = [];
        /// <summary>null: noch nie gespeichert. Leer: „Neues Gespräch“, das gilt dann auch auf den anderen Geräten.</summary>
        public JsonArray? Chat { get; set; }
    }

    private static readonly string Ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "boersen-assistent");
    private static readonly Lock Schloss = new();
    // Der Name als Prüfsumme: „adm“ und „ADM“ sind zwei Konten, und kein Name kann aus dem Ordner herausführen.
    private static string Kennung(string nutzer) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)));
    private static string Datei(string nutzer) => Path.Combine(Ordner, Kennung(nutzer) + ".json");

    public static Fassung Lesen(string nutzer)
    {
        lock (Schloss)
            try { return File.Exists(Datei(nutzer)) ? JsonSerializer.Deserialize<Fassung>(File.ReadAllText(Datei(nutzer))) ?? new() : new(); }
            catch (JsonException) { return new(); }
    }

    private static void Sichern(string nutzer, Fassung f)
    {
        Directory.CreateDirectory(Ordner);
        File.WriteAllText(Datei(nutzer) + ".neu", JsonSerializer.Serialize(f));
        File.Move(Datei(nutzer) + ".neu", Datei(nutzer), true);
    }

    /// <summary>Mit dem Konto verschwindet auch sein Assistent (Pages/Konto/Loeschen.cshtml.cs).</summary>
    public static void Entfernen(string nutzer) { lock (Schloss) File.Delete(Datei(nutzer)); }

    private static object Zeigen(string nutzer, Fassung f, bool mitChat) => new
    {
        konto = Kennung(nutzer)[..16], laenge = f.Laenge, takt = f.Takt, tage = f.Tage, vorlieben = f.Vorlieben, chat = mitChat ? f.Chat : null,
        takte = BoersenAssistent.PruefTakte, laengen = Laengen, maxVorlieben = MaxVorlieben, maxZeichen = MaxZeichen,
    };

    public static object Stand(string nutzer) { lock (Schloss) return Zeigen(nutzer, Lesen(nutzer), true); }

    /// <summary>d: chat (ganzes Gespräch), merken (Text), vergessen (Nummer ab 1, 0 = alle), einstellungen { laenge, takt, tage, vorlieben } oder ursprung = true.</summary>
    public static object Aendern(string nutzer, JsonObject d)
    {
        static string Glatt(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) is var x && x.Length > MaxZeichen ? x[..MaxZeichen] : x;
        static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
        static int? Zahl(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var z) && double.IsFinite(z) ? (int)Math.Clamp(z, -1, 100_000) : null;
        lock (Schloss)
        {
            var f = Lesen(nutzer);
            if (d["chat"] is JsonArray chat)
            {
                if (chat.ToJsonString().Length > MaxGespraech) throw new BoersenFehler("Das Gespräch ist zu lang zum Speichern. Fang ein neues an.");
                f.Chat = (JsonArray)chat.DeepClone();
            }
            if (d["ursprung"] is JsonValue u && u.TryGetValue<bool>(out var zurueck) && zurueck) f = new Fassung { Chat = f.Chat };
            if (Text(d["merken"]) is { } neu && Glatt(neu) is { Length: > 0 } satz && !f.Vorlieben.Contains(satz, StringComparer.CurrentCultureIgnoreCase))
            {
                if (f.Vorlieben.Count >= MaxVorlieben) throw new BoersenFehler($"Mehr als {MaxVorlieben} Vorlieben gehen nicht. Lösch erst eine.");
                f.Vorlieben.Add(satz);
            }
            if (Zahl(d["vergessen"]) is { } nr)
            {
                if (nr == 0) f.Vorlieben.Clear();
                else if (nr >= 1 && nr <= f.Vorlieben.Count) f.Vorlieben.RemoveAt(nr - 1);
                else throw new BoersenFehler("Diese Vorliebe gibt es nicht");
            }
            if (d["einstellungen"] is JsonObject e)
            {
                if (Text(e["laenge"]) is { } l && Laengen.Contains(l)) f.Laenge = l;
                if (Text(e["takt"]) is { } t && (t.Length == 0 || BoersenAssistent.PruefTakte.Contains(t))) f.Takt = t;
                if (Zahl(e["tage"]) is { } tage) f.Tage = tage <= 0 ? 0 : Math.Clamp(tage, 21, 3650);
                if (e["vorlieben"] is JsonArray v)
                {
                    var liste = v.Select(Text).OfType<string>().Select(Glatt).Where(x => x.Length > 0).Distinct(StringComparer.CurrentCultureIgnoreCase).ToList();
                    if (liste.Count > MaxVorlieben) throw new BoersenFehler($"Höchstens {MaxVorlieben} Vorlieben");
                    f.Vorlieben = liste;
                }
            }
            Sichern(nutzer, f);
            return Zeigen(nutzer, f, false);
        }
    }

    /// <summary>Was das Modell über dieses Konto erfährt. Steht ganz hinten, damit der gemeinsame Teil davor nicht jedes Mal neu gelesen wird.</summary>
    public static string FuerModell(string nutzer)
    {
        var f = Lesen(nutzer);
        var b = new StringBuilder("\n\nDIESES KONTO\n");
        if (f.Laenge == "kurz") b.Append("- Antworte sehr kurz, höchstens etwa 50 Wörter.\n");
        if (f.Laenge == "ausführlich") b.Append("- Antworte ausführlich, bis etwa 250 Wörter, und erkläre Zusammenhänge.\n");
        if (f.Takt.Length > 0) b.Append($"- Nennt der Nutzer keinen Takt, nimm {f.Takt}, wenn der Schritt ihn erlaubt.\n");
        if (f.Tage > 0) b.Append($"- Nennt der Nutzer keine Zeitspanne, nimm {f.Tage} Tage, beim Massentest den nächstliegenden erlaubten Wert.\n");
        if (f.Vorlieben.Count == 0) b.Append("- Noch keine Vorlieben gemerkt.");
        else
        {
            b.Append("- Vorlieben des Nutzers, mit Nummer. Richte dich danach bei Ton, Auswahl und Vorgaben. Was er jetzt sagt, geht vor. Sie ändern keine Rechenregeln und erlauben keine neuen Schritte:");
            for (var i = 0; i < f.Vorlieben.Count; i++) b.Append($"\n  {i + 1}. {f.Vorlieben[i]}");
        }
        return b.ToString();
    }
}
