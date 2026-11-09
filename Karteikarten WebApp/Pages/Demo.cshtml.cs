using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Karteikarten_WebApp.Data;
using Karteikarten_WebApp.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Pages;

[AllowAnonymous]
[EnableRateLimiting("demo")]
[RequestSizeLimit(512 * 1024)]
public sealed class DemoModel : PageModel
{
    private const string CookieName = "karteikarten-demo";
    private static readonly TimeSpan SpeicherDauer = TimeSpan.FromHours(24);
    private static readonly JsonSerializerOptions JsonOptionen = new(JsonSerializerDefaults.Web);
    private readonly AppDbContext _db;

    public DemoModel(AppDbContext db)
    {
        _db = db;
    }

    public void OnGet()
    {
        KeinCache();
    }

    public async Task<IActionResult> OnGetLadenAsync()
    {
        KeinCache();
        var jetzt = DateTime.UtcNow;
        await _db.DemoSpeicherungen.Where(d => d.Ablauf <= jetzt).ExecuteDeleteAsync();

        var tokenHash = TokenHash(DemoToken());
        var speicherung = await _db.DemoSpeicherungen.FindAsync(tokenHash);
        if (speicherung is null)
            return new JsonResult(new DemoAntwort(Beispielkarten, jetzt));

        speicherung.Ablauf = jetzt.Add(SpeicherDauer);
        await _db.SaveChangesAsync();
        return new JsonResult(new DemoAntwort(Deserialisieren(speicherung.KartenJson), speicherung.Geaendert));
    }

    public async Task<IActionResult> OnPostSpeichernAsync([FromBody] DemoAnfrage? anfrage)
    {
        KeinCache();
        if (!TryDemoToken(out var token))
        {
            return BadRequest(new { fehler = "Für die Synchronisierung müssen notwendige Cookies erlaubt sein. Die lokale Browserkopie bleibt verfügbar." });
        }

        if (anfrage?.Karten is null || anfrage.Karten.Count > 100
            || anfrage.Karten.Any(k => k is null
                || string.IsNullOrWhiteSpace(k.Frage)
                || k.Frage.Length > 300
                || k.Antwort is null
                || k.Antwort.Length > 1500))
        {
            return BadRequest(new { fehler = "Bitte gib höchstens 100 Karten mit einer Frage bis 300 und einer Antwort bis 1.500 Zeichen ein." });
        }

        var karten = anfrage.Karten
            .Select(k => new DemoKarte(k.Frage.Trim(), k.Antwort.Trim()))
            .ToList();
        var jetzt = DateTime.UtcNow;
        var tokenHash = TokenHash(token);
        var speicherung = await _db.DemoSpeicherungen.FindAsync(tokenHash);
        if (speicherung is null)
        {
            speicherung = new DemoSpeicherung { TokenHash = tokenHash };
            _db.DemoSpeicherungen.Add(speicherung);
        }

        speicherung.KartenJson = JsonSerializer.Serialize(karten, JsonOptionen);
        speicherung.Geaendert = jetzt;
        speicherung.Ablauf = jetzt.Add(SpeicherDauer);
        await _db.SaveChangesAsync();

        return new JsonResult(new DemoAntwort(karten, jetzt));
    }

    private string DemoToken()
    {
        if (!TryDemoToken(out var token))
        {
            token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        }

        Response.Cookies.Append(CookieName, token, new CookieOptions
        {
            HttpOnly = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Strict,
            IsEssential = true,
            MaxAge = SpeicherDauer,
            Path = "/"
        });

        return token;
    }

    private bool TryDemoToken(out string token)
    {
        var gueltig = Request.Cookies.TryGetValue(CookieName, out var cookieToken)
            && cookieToken.Length == 64
            && cookieToken.All(Uri.IsHexDigit);
        token = gueltig ? cookieToken! : "";
        return gueltig;
    }

    private static string TokenHash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private void KeinCache() => Response.Headers.CacheControl = "no-store";

    private static List<DemoKarte> Deserialisieren(string json) =>
        JsonSerializer.Deserialize<List<DemoKarte>>(json, JsonOptionen) ?? new();

    private static readonly List<DemoKarte> Beispielkarten =
    [
        new("Was ist aktives Erinnern?", "Wissen ohne Vorlage aus dem Gedächtnis abzurufen, statt es nur erneut zu lesen."),
        new("Was bedeutet Spaced Repetition?", "Lernstoff in wachsenden zeitlichen Abständen zu wiederholen."),
        new("Wie wird aus einer Notiz eine gute Lernkarte?", "Eine klare Frage stellen und die Antwort auf einen einzelnen Gedanken begrenzen."),
        new("Was ist eine Zelle?", "Die kleinste strukturelle und funktionelle Einheit eines Lebewesens."),
        new("Welche Aufgabe hat der Zellkern?", "Er enthält den größten Teil der Erbinformation und steuert viele Vorgänge der Zelle."),
        new("Was machen Mitochondrien?", "Sie stellen der Zelle Energie in Form von ATP bereit."),
        new("Was ist Photosynthese?", "Pflanzen nutzen Lichtenergie, um aus Wasser und Kohlenstoffdioxid Zucker und Sauerstoff zu bilden."),
        new("Welches Gas nehmen Pflanzen bei der Photosynthese auf?", "Kohlenstoffdioxid (CO₂)."),
        new("Was ist ein Ökosystem?", "Das Zusammenspiel einer Lebensgemeinschaft mit ihrem Lebensraum."),
        new("Was bedeutet Biodiversität?", "Die Vielfalt des Lebens auf Ebene der Arten, Gene und Ökosysteme."),
        new("Was ist ein Säugetier?", "Ein Wirbeltier, dessen Weibchen ihre Jungen mit Milch aus den Milchdrüsen ernähren."),
        new("Welche Aufgabe haben rote Blutkörperchen?", "Sie transportieren vor allem Sauerstoff mithilfe des Hämoglobins."),
        new("Was ist die Einheit der Kraft?", "Newton (N)."),
        new("Wie lautet die Formel für die Geschwindigkeit?", "Geschwindigkeit = zurückgelegte Strecke geteilt durch benötigte Zeit."),
        new("Wie lautet die Formel für die Dichte?", "Dichte = Masse geteilt durch Volumen."),
        new("Was besagt das Trägheitsprinzip?", "Ein Körper bleibt in Ruhe oder in gleichförmiger Bewegung, wenn keine resultierende Kraft auf ihn wirkt."),
        new("Was ist elektrische Stromstärke?", "Die elektrische Ladung, die pro Zeit durch einen Leiterquerschnitt fließt."),
        new("Was ist die Einheit der elektrischen Spannung?", "Volt (V)."),
        new("Was passiert mit Wasser bei 100 °C unter Normaldruck?", "Es siedet und geht vom flüssigen in den gasförmigen Zustand über."),
        new("Was ist Schall?", "Eine mechanische Welle, die sich in einem Stoff wie Luft, Wasser oder Festkörpern ausbreitet."),
        new("Wie schnell ist Licht im Vakuum ungefähr?", "Etwa 300.000 Kilometer pro Sekunde."),
        new("Wie lautet der Satz des Pythagoras?", "In einem rechtwinkligen Dreieck gilt: a² + b² = c², wobei c die Hypotenuse ist."),
        new("Wie berechnet man den Flächeninhalt eines Rechtecks?", "Länge mal Breite."),
        new("Wie berechnet man den Flächeninhalt eines Dreiecks?", "Grundseite mal Höhe geteilt durch zwei."),
        new("Wie viel Grad hat ein rechter Winkel?", "90 Grad."),
        new("Was ist eine Primzahl?", "Eine natürliche Zahl größer als 1, die genau zwei positive Teiler hat: 1 und sich selbst."),
        new("Was ist der Durchschnitt (arithmetisches Mittel)?", "Die Summe aller Werte geteilt durch die Anzahl der Werte."),
        new("Was bedeutet Prozent?", "Prozent bedeutet „von hundert“; 1 % entspricht einem Hundertstel."),
        new("Wie wandelt man einen Bruch in eine Dezimalzahl um?", "Zähler durch Nenner teilen."),
        new("Was ist der Umfang eines Kreises?", "U = 2 · π · r, wobei r der Radius ist."),
        new("Wie viele Kontinente gibt es nach dem üblichen Sieben-Kontinente-Modell?", "Sieben: Afrika, Antarktika, Asien, Europa, Nordamerika, Südamerika und Australien/Ozeanien."),
        new("Was ist die Hauptstadt von Frankreich?", "Paris."),
        new("Welcher Fluss fließt durch Wien, Bratislava, Budapest und Belgrad?", "Die Donau."),
        new("Welcher ist der flächenmäßig größte Ozean?", "Der Pazifische Ozean."),
        new("Auf welchem Kontinent liegt die Sahara?", "In Afrika."),
        new("Was bezeichnet der Äquator?", "Die gedachte Linie bei 0° geografischer Breite, die die Erde in Nord- und Südhalbkugel teilt."),
        new("Was ist eine Demokratie?", "Eine Staatsform, in der politische Herrschaft vom Volk ausgeht und durch Wahlen und Regeln legitimiert wird."),
        new("Was bedeutet Gewaltenteilung?", "Die Aufteilung staatlicher Macht auf Gesetzgebung, Regierung/Verwaltung und Rechtsprechung."),
        new("Was ist eine Verfassung?", "Die grundlegende Rechtsordnung eines Staates."),
        new("Was ist Inflation?", "Ein anhaltender Anstieg des allgemeinen Preisniveaus, durch den Geld an Kaufkraft verliert."),
        new("Was ist Angebot und Nachfrage?", "Ein Marktmodell: Angebot beschreibt verkaufsbereite Mengen, Nachfrage die gewünschten Kaufmengen."),
        new("Was ist ein Substantiv?", "Ein Wort, das Lebewesen, Dinge, Orte oder abstrakte Begriffe bezeichnet und im Deutschen meist großgeschrieben wird."),
        new("Was ist ein Verb?", "Ein Wort, das typischerweise eine Handlung, einen Vorgang oder einen Zustand ausdrückt."),
        new("Was ist ein Adjektiv?", "Ein Wort, das Eigenschaften oder Merkmale bezeichnet und oft ein Substantiv näher beschreibt."),
        new("Was ist ein Synonym?", "Ein Wort mit gleicher oder ähnlicher Bedeutung wie ein anderes Wort."),
        new("Was ist ein Antonym?", "Ein Wort mit gegensätzlicher Bedeutung zu einem anderen Wort."),
        new("Was ist ein Hauptsatz?", "Ein Satz, dessen finite Verbform im Deutschen normalerweise an zweiter Stelle steht."),
        new("Was ist ein Nebensatz?", "Ein grammatisch untergeordneter Satz; im Deutschen steht das finite Verb häufig am Ende."),
        new("Was ist eine Metapher?", "Ein sprachliches Bild, bei dem ein Ausdruck übertragen und nicht wörtlich gemeint verwendet wird."),
        new("Was ist eine Zusammenfassung?", "Eine kurze, sachliche Wiedergabe der wichtigsten Aussagen eines Textes in eigenen Worten.")
    ];

    public sealed record DemoKarte(string Frage, string Antwort);
    public sealed record DemoAnfrage(List<DemoKarte>? Karten);
    public sealed record DemoAntwort(List<DemoKarte> Karten, DateTime Gespeichert);
}
