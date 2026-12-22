using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Karteikarten_WebApp.Services;

/// <summary>Eine einzelne Meldung aus einem Feed.</summary>
public record Schlagzeile(string Titel, string Link, string Text, DateTimeOffset? Zeit);

/// <summary>
/// Liest die offiziellen RSS-/Atom-Feeds der Nachrichten- und Wissenschaftsseiten.
/// Anbieter ohne Feed, die fuer Suchmaschinen eine Nachrichten-Sitemap veroeffentlichen
/// (Digg), werden ueber diese Karte gelesen: auch das ist eine offizielle,
/// maschinenlesbare Liste der neuesten Meldungen.
/// Die Seiten selbst lassen sich nicht einbetten (X-Frame-Options), deshalb zeigen wir
/// die Schlagzeilen hier und verlinken auf den Artikel beim Anbieter.
/// Zwischenspeicher für alle Besucher gemeinsam, damit die Anbieter nicht belastet werden.
/// </summary>
public static partial class NachrichtenFeeds
{
    /// <summary>
    /// Untere Schranke fuer die Haltbarkeit eines Standes: so lange wird ein Feed auf
    /// keinen Fall erneut abgerufen, auch wenn tausend Besucher die Seite oeffnen.
    /// Nennt der Anbieter selbst eine laengere Frist (Cache-Control: max-age), gilt seine.
    /// </summary>
    private const double Ttl = 600;              // 10 Minuten

    /// <summary>
    /// Takt, in dem der Warmhalter einen benutzten Feed nachsieht. Kuerzer als <see cref="Ttl"/>,
    /// weil dieser Blick dank Bedingungsabruf fast immer nur „304 unveraendert“ kostet: ein paar
    /// Kopfzeilen, kein Inhalt. Der Nutzer wollte fuenf Minuten.
    /// </summary>
    private const double WarmFrist = 300;        // 5 Minuten

    /// <summary>Wie lange ein Feed nach dem letzten Blick eines Besuchers warmgehalten wird.</summary>
    private const double WarmDauer = 7200;       // 2 Stunden

    /// <summary>Ruhe fuer einen Anbieter, der gerade nicht antwortet.</summary>
    private const double Strafpause = 120;       // 2 Minuten

    private const int MaxZeichen = 240;          // Länge der Kurzbeschreibung
    private const int AnrissGrenze = 200;        // darunter gilt die Beschreibung als blosser Einzeiler

    /// <summary>Kennung, mit der wir uns bei den Anbietern melden.</summary>
    private const string StandardKennung = "Mozilla/5.0 (kompatibler Feed-Leser)";

    /// <summary>
    /// Fuer Anbieter, die browseraehnliche Kennungen abweisen (It's FOSS, TechSpot):
    /// eine ehrliche Kennung ohne Browsername. Wird je Quelle eingetragen.
    /// </summary>
    public const string KennungOhneBrowser = ".NET/8.0 (Feed-Leser)";

    private static readonly HttpClient Http = ErzeugeClient();

    /// <summary>
    /// Was wir von einem Feed wissen. Ein Eintrag je Adresse, von allen Besuchern gemeinsam
    /// genutzt. Die Sperre sorgt dafuer, dass zwei gleichzeitige Besucher den Anbieter nicht
    /// zweimal fragen: einer holt, der andere wartet und nimmt dasselbe Ergebnis mit.
    /// </summary>
    private sealed class Eintrag
    {
        public double Ts;                               // zuletzt erfolgreich nachgesehen
        public List<Schlagzeile> Liste = new();
        public string ETag = "";                        // Kennung des Standes beim Anbieter
        public string Stand = "";                       // Last-Modified als Zeichenkette
        public double Gueltig = Ttl;                    // Haltbarkeit, mindestens Ttl
        public double Gesehen;                          // wann zuletzt jemand hierher sah
        public double Pause;                            // bis wann dieser Anbieter Ruhe hat
        public string Kennung = "";                     // eigene Kennung, falls noetig
        public Func<string, List<Schlagzeile>>? Zerlegen;
        public readonly SemaphoreSlim Sperre = new(1, 1);
    }

    private static readonly ConcurrentDictionary<string, Eintrag> Cache = new();

    private static HttpClient ErzeugeClient()
    {
        var c = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All })
        { Timeout = TimeSpan.FromSeconds(10) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(StandardKennung);
        c.DefaultRequestHeaders.Accept.ParseAdd("application/rss+xml, application/atom+xml, application/xml, text/xml");
        c.DefaultRequestHeaders.AcceptLanguage.ParseAdd("de,en-US;q=0.9,en;q=0.8");
        return c;
    }

    private static double Jetzt() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() / 1000.0;

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTags();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Leerraum();

    /// <summary>
    /// Holt die neuesten Meldungen eines Feeds. Leere Liste, wenn der Anbieter nicht antwortet.
    /// <paramref name="kennung"/> ueberschreibt die Kennung nur fuer diesen Feed; leer = Standard.
    /// </summary>
    public static Task<List<Schlagzeile>> HolenAsync(string feedUrl, int anzahl, CancellationToken ct = default,
        string kennung = "")
        => HolenAsync(feedUrl, Auswerten, anzahl, "", kennung, ct);

    /// <summary>
    /// Holt die neuesten Meldungen aus einer Nachrichten-Sitemap (Google-News-Format).
    /// <paramref name="thema"/> ist der Abschnitt in der Adresse, etwa „tech“ fuer
    /// https://digg.com/tech/… ; leer bedeutet: alle Abschnitte gemeinsam.
    /// Die Karte wird nur einmal geladen und dann von allen Abschnitten zugleich genutzt.
    /// </summary>
    public static Task<List<Schlagzeile>> HolenAusKarteAsync(string karteUrl, string thema, int anzahl,
        CancellationToken ct = default)
        => HolenAsync(karteUrl, AuswertenKarte, anzahl, thema, "", ct);

    private static async Task<List<Schlagzeile>> HolenAsync(string url, Func<string, List<Schlagzeile>> zerlegen,
        int anzahl, string thema, string kennung, CancellationToken ct)
    {
        var e = Cache.GetOrAdd(url, _ => new Eintrag());
        e.Gesehen = Jetzt();
        e.Zerlegen ??= zerlegen;
        e.Kennung = kennung;

        // Stand noch haltbar, oder der Anbieter hat gerade seine Ruhe: nichts abrufen.
        var jetzt = Jetzt();
        if (jetzt - e.Ts < e.Gueltig || jetzt < e.Pause)
            return Auswahl(e.Liste, thema, anzahl);

        await AuffrischenAsync(url, e, ct);
        return Auswahl(e.Liste, thema, anzahl);
    }

    /// <summary>
    /// Sieht einen Feed beim Anbieter nach. Drei Dinge halten die Last klein:
    /// <list type="number">
    /// <item>Nur einer fragt. Kommen zwei Besucher gleichzeitig, wartet der zweite an der
    /// Sperre und bekommt danach dasselbe Ergebnis, ohne eigenen Abruf.</item>
    /// <item>Bedingungsabruf. Wir schicken die Kennung des Standes mit, den wir schon haben
    /// (<c>If-None-Match</c> bzw. <c>If-Modified-Since</c>). Hat sich nichts getan, antwortet
    /// der Anbieter mit „304 unveraendert“ und schickt den Feed gar nicht erst.</item>
    /// <item>Wir hoeren auf den Anbieter. Nennt er in <c>Cache-Control</c> eine eigene Frist,
    /// gilt sie, solange sie laenger ist als unsere zehn Minuten.</item>
    /// </list>
    /// </summary>
    private static async Task AuffrischenAsync(string url, Eintrag e, CancellationToken ct)
    {
        var zerlegen = e.Zerlegen;
        if (zerlegen is null) return;

        try { if (!await e.Sperre.WaitAsync(TimeSpan.FromSeconds(12), ct)) return; }
        catch (OperationCanceledException) { return; }

        try
        {
            // Ein anderer war schneller und hat eben erst nachgesehen.
            if (Jetzt() - e.Ts < 20 || Jetzt() < e.Pause) return;

            // Eigene Nachricht statt GetStringAsync, damit die Kennung je Feed gesetzt werden kann.
            using var anfrage = new HttpRequestMessage(HttpMethod.Get, url);
            if (e.Kennung.Length > 0)
            {
                anfrage.Headers.UserAgent.Clear();
                anfrage.Headers.UserAgent.ParseAdd(e.Kennung);
            }
            if (e.ETag.Length > 0) anfrage.Headers.TryAddWithoutValidation("If-None-Match", e.ETag);
            else if (e.Stand.Length > 0) anfrage.Headers.TryAddWithoutValidation("If-Modified-Since", e.Stand);

            using var antwort = await Http.SendAsync(anfrage, ct);

            if (antwort.StatusCode == HttpStatusCode.NotModified)
            {
                // Nichts Neues - das ist der billigste Fall fuer beide Seiten.
                e.Ts = Jetzt();
                FristLesen(antwort, e);
                return;
            }

            antwort.EnsureSuccessStatusCode();
            // Manche Feeds beginnen mit einem Zeilenumbruch oder einem Steuerzeichen,
            // daran scheitert der XML-Leser sonst.
            var xml = (await antwort.Content.ReadAsStringAsync(ct)).Trim().TrimStart('\uFEFF');
            var liste = zerlegen(xml);
            if (liste.Count == 0) return;   // unbrauchbar: alten Stand behalten

            e.Liste = liste;
            e.Ts = Jetzt();
            e.ETag = antwort.Headers.ETag?.ToString() ?? "";
            e.Stand = antwort.Content.Headers.LastModified?.ToString("R") ?? "";
            FristLesen(antwort, e);
        }
        catch (Exception)
        {
            // Anbieter nicht erreichbar: alten Stand stehen lassen und ihn eine Weile
            // in Ruhe lassen, statt bei jedem Seitenaufruf erneut anzuklopfen.
            e.Pause = Jetzt() + Strafpause;
        }
        finally
        {
            e.Sperre.Release();
        }
    }

    /// <summary>Uebernimmt die Haltbarkeit, die der Anbieter selbst nennt - nie unter zehn Minuten.</summary>
    private static void FristLesen(HttpResponseMessage antwort, Eintrag e)
    {
        var frist = antwort.Headers.CacheControl?.MaxAge;
        e.Gueltig = frist is null ? Ttl : Math.Clamp(frist.Value.TotalSeconds, Ttl, 3600);
    }

    /// <summary>
    /// Sieht hoechstens EINEN benutzten Feed nach und meldet, ob einer dran war. Der
    /// Warmhalter (<see cref="NachrichtenWaermer"/>) ruft das im Takt von wenigen Sekunden,
    /// sodass die Abrufe gleichmaessig verteilt sind statt in Schueben zu kommen.
    /// „Benutzt“ heisst: jemand hat diese Zeitung in den letzten zwei Stunden angesehen.
    /// Die uebrigen rund dreissig Quellen kosten damit gar nichts.
    /// </summary>
    public static async Task<bool> EinenWarmhaltenAsync(CancellationToken ct)
    {
        var jetzt = Jetzt();
        string? faelligeUrl = null;
        Eintrag? faellig = null;
        var aeltester = double.MaxValue;

        foreach (var (url, e) in Cache)
        {
            if (e.Zerlegen is null) continue;
            if (jetzt - e.Gesehen > WarmDauer) continue;    // kalt: niemand sieht hin
            if (jetzt < e.Pause) continue;                  // Anbieter hat Ruhe
            if (jetzt - e.Ts < WarmFrist) continue;         // frisch genug
            if (e.Ts < aeltester) { aeltester = e.Ts; faellig = e; faelligeUrl = url; }
        }

        if (faellig is null || faelligeUrl is null) return false;
        await AuffrischenAsync(faelligeUrl, faellig, ct);
        return true;
    }

    /// <summary>Nimmt nur den gewuenschten Abschnitt und kuerzt auf die gewuenschte Anzahl.</summary>
    private static List<Schlagzeile> Auswahl(List<Schlagzeile> liste, string thema, int anzahl)
    {
        IEnumerable<Schlagzeile> gewaehlt = liste;
        if (thema.Length > 0)
            gewaehlt = liste.Where(s => s.Link.Contains("/" + thema + "/", StringComparison.OrdinalIgnoreCase));
        return gewaehlt.Take(anzahl).ToList();
    }

    /// <summary>Zerlegt RSS 2.0 und Atom. Die Namen werden ohne Namensraum verglichen.</summary>
    private static List<Schlagzeile> Auswerten(string xml)
    {
        var ergebnis = new List<Schlagzeile>();
        var dok = XDocument.Parse(xml);
        foreach (var eintrag in dok.Descendants().Where(e => e.Name.LocalName is "item" or "entry"))
        {
            var titel = Text(Kind(eintrag, "title"));
            var link = LinkLesen(eintrag);
            if (titel.Length == 0 || link.Length == 0) continue;

            var text = Text(Kind(eintrag, "description") ?? Kind(eintrag, "summary"));

            // Hacker News stellt in die Beschreibung nur einen Link mit dem Wort „Comments“.
            // Dann ist die Herkunft des Artikels die nuetzlichere Angabe, genau wie dort auf
            // der Seite. Eigene Beitraege („Ask HN“) zeigen auf Hacker News selbst: dann nichts.
            if (text == "Comments")
            {
                var herkunft = Herkunft(link);
                text = herkunft.Contains("ycombinator", StringComparison.OrdinalIgnoreCase) ? "" : herkunft;
            }
            else if (text.Length < AnrissGrenze)
            {
                // Etliche Feeds legen in die Beschreibung nur einen Einzeiler und den
                // eigentlichen Text in <content:encoded> (selfh.st, Dr. Windows, Kuketz)
                // oder in Atoms <content> (Flathub).
                var voll = Text(Kind(eintrag, "encoded") ?? Kind(eintrag, "content"));
                if (voll.Length > text.Length) text = voll;
            }

            if (text.Length > MaxZeichen) text = text[..MaxZeichen].TrimEnd() + " …";

            ergebnis.Add(new Schlagzeile(titel, link, text, ZeitLesen(eintrag)));
        }
        return ergebnis;
    }

    /// <summary>
    /// Zerlegt eine Nachrichten-Sitemap: je Eintrag die Adresse, der Titel und die Zeit.
    /// Eine Kurzbeschreibung steht dort nicht; die Liste zeigt dann nur Titel und Zeit.
    /// </summary>
    private static List<Schlagzeile> AuswertenKarte(string xml)
    {
        var ergebnis = new List<Schlagzeile>();
        var dok = XDocument.Parse(xml);
        foreach (var eintrag in dok.Descendants().Where(e => e.Name.LocalName == "url"))
        {
            var link = (Kind(eintrag, "loc")?.Value ?? "").Trim();
            // Titel und Zeit stehen eine Ebene tiefer, im Teil <news:news>.
            var titel = Text(Enkel(eintrag, "title"));
            if (titel.Length == 0 || !link.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;

            var zeit = ZeitWandeln(Enkel(eintrag, "publication_date")?.Value)
                       ?? ZeitWandeln(Kind(eintrag, "lastmod")?.Value);
            ergebnis.Add(new Schlagzeile(titel, link, "", zeit));
        }
        // Neueste zuerst; Eintraege ohne Zeit ans Ende.
        return ergebnis.OrderByDescending(s => s.Zeit ?? DateTimeOffset.MinValue).ToList();
    }

    private static XElement? Kind(XElement eltern, string name) =>
        eltern.Elements().FirstOrDefault(e => e.Name.LocalName == name);

    private static XElement? Enkel(XElement eltern, string name) =>
        eltern.Descendants().FirstOrDefault(e => e.Name.LocalName == name);

    /// <summary>Der Rechnername einer Adresse ohne „www.“, zum Beispiel „github.com“.</summary>
    private static string Herkunft(string link)
    {
        if (!Uri.TryCreate(link, UriKind.Absolute, out var adresse)) return "";
        var name = adresse.Host;
        return name.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? name[4..] : name;
    }

    /// <summary>RSS hat die Adresse im Elementtext, Atom im Attribut href.</summary>
    private static string LinkLesen(XElement eintrag)
    {
        foreach (var e in eintrag.Elements().Where(e => e.Name.LocalName == "link"))
        {
            var rel = (string?)e.Attribute("rel");
            if (rel is not null && rel != "alternate") continue;
            var wert = ((string?)e.Attribute("href") ?? e.Value).Trim();
            if (wert.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                || wert.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return wert;
        }
        return "";
    }

    private static DateTimeOffset? ZeitLesen(XElement eintrag)
    {
        foreach (var name in new[] { "pubDate", "published", "updated", "date" })
        {
            var zeit = ZeitWandeln(Kind(eintrag, name)?.Value);
            if (zeit is not null) return zeit;
        }
        return null;
    }

    /// <summary>Liest eine Zeitangabe; null, wenn sie fehlt oder unverstaendlich ist.</summary>
    private static DateTimeOffset? ZeitWandeln(string? rohwert)
    {
        rohwert = rohwert?.Trim();
        if (string.IsNullOrEmpty(rohwert)) return null;
        return DateTimeOffset.TryParse(rohwert, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var zeit) ? zeit : null;
    }

    /// <summary>Tags entfernen, Sonderzeichen auflösen, Leerraum zusammenfassen.</summary>
    private static string Text(XElement? e)
    {
        if (e is null) return "";
        var roh = WebUtility.HtmlDecode(e.Value) ?? "";
        roh = HtmlTags().Replace(roh, " ");
        roh = WebUtility.HtmlDecode(roh) ?? "";
        return Leerraum().Replace(roh, " ").Trim();
    }
}
