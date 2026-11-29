// BlueprintHub PC-Brücke
// Verbindet den eigenen PC mit der KI in LibreChat (blueprinthub.org). Die Brücke holt Aufträge per
// HTTPS ab (keine offenen Ports), arbeitet nur im gewählten Arbeitsordner und fragt vor jeder
// Dateiänderung und jedem Befehl nach: [j]a, [n]ein oder [s]itzung (alles bis zum Beenden erlauben).

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BlueprintHub.PcBruecke;

internal static partial class Programm
{
    private const string Version = "1.1.0";
    private static readonly string[] Uebersprungen = [".git", "node_modules", "bin", "obj", ".venv", "venv", "__pycache__", ".idea", ".vs", "target", "dist", "build"];
    private static readonly bool IstWindows = RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private static readonly StringComparison PfadVergleich = IstWindows ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    private static string Wurzel = "";
    private static bool AllesErlaubt;

    private sealed class BrueckenFehler(string text) : Exception(text);

    // ------------------------------------------------------------------ Start

    private static async Task<int> Main(string[] args)
    {
        try { Console.OutputEncoding = Encoding.UTF8; Console.InputEncoding = Encoding.UTF8; } catch { }
        try
        {
            return await StartenAsync(args);
        }
        catch (Exception fehler)
        {
            Farbe(ConsoleColor.Red, "Fehler: " + fehler.Message);
            Pause();
            return 1;
        }
    }

    private static async Task<int> StartenAsync(string[] args)
    {
        string? server = null, ordner = null;
        var neu = false;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--server" when i + 1 < args.Length: server = args[++i]; break;
                case "--ordner" when i + 1 < args.Length: ordner = args[++i]; break;
                case "--neu": neu = true; break;
                case "--version": Console.WriteLine(Version); return 0;
                case "-h" or "--hilfe" or "--help":
                    Console.WriteLine("blueprinthub-pc-bruecke [--ordner PFAD] [--neu] [--server URL]\n"
                        + "  --ordner  Arbeitsordner, in dem die KI arbeiten darf\n"
                        + "  --neu     Schlüssel neu eingeben\n"
                        + "  --server  Standard: https://blueprinthub.org");
                    return 0;
                default:
                    if (ordner is null && !args[i].StartsWith('-')) { ordner = args[i]; break; }
                    throw new BrueckenFehler("Unbekannte Option: " + args[i]);
            }
        }

        Farbe(ConsoleColor.Cyan, $"BlueprintHub PC-Brücke {Version}");
        var konfig = Konfig.Laden();
        server = (server ?? konfig.Server ?? "https://blueprinthub.org").TrimEnd('/');
        if (!server.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            && !server.StartsWith("http://127.0.0.1", StringComparison.Ordinal)
            && !server.StartsWith("http://localhost", StringComparison.Ordinal))
            throw new BrueckenFehler("Der Server muss per https:// erreichbar sein.");

        // Nur eine Brücke pro PC: zwei Fenster würden sich beim Server gegenseitig ablösen.
        using var sperre = EinzigeInstanz();

        if (neu || string.IsNullOrWhiteSpace(konfig.Schluessel))
            konfig.Schluessel = SchluesselAbfragen(server, null);
        else
            Console.WriteLine("Gespeicherter Schlüssel wird verwendet (neu eingeben: --neu).");

        if (ordner is null)
        {
            var vorschlag = Directory.Exists(konfig.LetzterOrdner) ? konfig.LetzterOrdner! : Environment.CurrentDirectory;
            Console.WriteLine();
            Console.WriteLine("Die KI darf nur Dateien in einem Arbeitsordner lesen und ändern (z. B. dein Projektordner).");
            Console.WriteLine("Gibt es den Ordner noch nicht, wird er auf Wunsch angelegt.");
            Console.Write($"Arbeitsordner für die KI (Enter = {vorschlag}): ");
            var eingabe = (Console.ReadLine() ?? "").Trim().Trim('"');
            ordner = eingabe.Length == 0 ? vorschlag : eingabe;
        }
        if (ordner.StartsWith('~'))
            ordner = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + ordner[1..];
        Wurzel = Path.TrimEndingDirectorySeparator(Path.GetFullPath(ordner));
        if (Path.GetPathRoot(Wurzel) is { } laufwerk && Path.TrimEndingDirectorySeparator(laufwerk).Equals(Wurzel, PfadVergleich))
            throw new BrueckenFehler("Bitte einen Projektordner wählen, nicht das ganze Laufwerk.");
        if (!Directory.Exists(Wurzel))
        {
            if (File.Exists(Wurzel))
                throw new BrueckenFehler("Das ist eine Datei, kein Ordner: " + Wurzel);
            const string hinweis = "Die KI darf nur in diesem Arbeitsordner Dateien lesen und ändern. "
                + "Gib einen vorhandenen Projektordner an oder lege ihn vorher an, z. B. mit: mkdir -p ";
            if (Console.IsInputRedirected)
                throw new BrueckenFehler($"Ordner existiert nicht: {Wurzel}\n{hinweis}\"{Wurzel}\"");
            Console.WriteLine();
            Farbe(ConsoleColor.Yellow, $"Der Ordner {Wurzel} existiert noch nicht.");
            Console.Write("Jetzt anlegen? [J/n] ");
            var antwort = (Console.ReadLine() ?? "").Trim();
            if (antwort.Length > 0 && !antwort.StartsWith('j') && !antwort.StartsWith('J') && !antwort.StartsWith('y') && !antwort.StartsWith('Y'))
                throw new BrueckenFehler($"Ordner existiert nicht: {Wurzel}\n{hinweis}\"{Wurzel}\"");
            Directory.CreateDirectory(Wurzel);
            Farbe(ConsoleColor.Green, "Ordner angelegt.");
        }

        konfig.Server = server;
        konfig.LetzterOrdner = Wurzel;
        konfig.Speichern();

        return await VerbindenAsync(server, konfig);
    }

    private static string SchluesselAbfragen(string server, string? grund)
    {
        if (Console.IsInputRedirected)
            throw new BrueckenFehler((grund ?? "Kein Schlüssel gespeichert.") + " Starte die Brücke in einem Terminal, um einen Schlüssel einzugeben.");
        Console.WriteLine();
        if (grund is not null) Farbe(ConsoleColor.Yellow, grund);
        Console.WriteLine($"Schlüssel erzeugen oder anzeigen: {server}/Konto/PcBruecke");
        while (true)
        {
            Console.Write("Schlüssel einfügen: ");
            var eingabe = (Console.ReadLine() ?? throw new BrueckenFehler("Eingabe beendet.")).Trim().Trim('"', '\'');
            if (eingabe.StartsWith("bhpc_", StringComparison.Ordinal) && eingabe.Length >= 30 && !eingabe.Any(char.IsWhiteSpace))
                return eingabe;
            Farbe(ConsoleColor.DarkYellow, "Das sieht nicht nach einem PC-Brücken-Schlüssel aus (beginnt mit bhpc_). Bitte erneut einfügen.");
        }
    }

    private static FileStream EinzigeInstanz()
    {
        var datei = Path.Combine(Path.GetDirectoryName(Konfig.Datei())!, "pc-bruecke.lock");
        Directory.CreateDirectory(Path.GetDirectoryName(datei)!);
        try
        {
            return new FileStream(datei, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException)
        {
            throw new BrueckenFehler("Die PC-Brücke läuft auf diesem PC bereits in einem anderen Fenster. "
                + "Nutze das offene Fenster oder beende es (Strg+C) und starte dann neu.");
        }
    }

    /// <summary>Kurze, lesbare Fehlerursache aus einer Serverantwort (JSON-Feld „fehler“ oder HTML-Titel).</summary>
    private static async Task<string> UrsacheAsync(HttpResponseMessage antwort)
    {
        string text;
        try { text = await antwort.Content.ReadAsStringAsync(); } catch (Exception e) when (e is HttpRequestException or IOException) { return ""; }
        try
        {
            if (JsonNode.Parse(text) is JsonObject o && Text(o["fehler"]) is { Length: > 0 } f) return f;
        }
        catch (JsonException) { }
        var titel = System.Text.RegularExpressions.Regex.Match(text, @"<title>\s*(.*?)\s*</title>",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
        if (titel.Success) return WebUtility.HtmlDecode(titel.Groups[1].Value);
        return Kuerzen(text.Trim().ReplaceLineEndings(" "), 160);
    }

    private static async Task<int> VerbindenAsync(string server, Konfig konfig)
    {
        var sitzung = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(75) };
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", konfig.Schluessel);
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"BlueprintHub-PC-Bruecke/{Version}");

        var anmeldung = new JsonObject
        {
            ["sitzung"] = sitzung,
            ["system"] = RuntimeInformation.OSDescription,
            ["ordner"] = Wurzel,
            ["shell"] = IstWindows ? "Windows PowerShell" : (File.Exists("/bin/bash") ? "bash" : "sh"),
            ["version"] = Version
        }.ToJsonString();

        Console.WriteLine();
        Farbe(ConsoleColor.Yellow, $"Arbeitsordner: {Wurzel}");
        Console.WriteLine("Die KI darf hier lesen. Dateiänderungen und Befehle werden vorher angezeigt und brauchen dein OK.");
        Console.WriteLine("Achtung: Befehle laufen mit deinen Rechten und können auch außerhalb des Ordners wirken – genau hinsehen!");
        Console.WriteLine("Beenden mit Strg+C oder durch Schließen des Fensters.");
        Console.WriteLine();

        var verbunden = false;
        var fehlerGemeldet = false;
        string? letzteMeldung = null;
        var fehlversuche = 0;

        // Meldet Verbindungsprobleme: jede neue Ursache sofort, eine anhaltende etwa alle fünf Minuten.
        void Stoerung(string meldung)
        {
            verbunden = false;
            fehlerGemeldet = true;
            fehlversuche++;
            if (meldung != letzteMeldung || fehlversuche % 20 == 0)
                Farbe(ConsoleColor.DarkYellow, $"{DateTime.Now:HH:mm:ss} {meldung} Neuer Versuch läuft … (Beenden mit Strg+C)");
            letzteMeldung = meldung;
        }
        TimeSpan Wartezeit() => TimeSpan.FromSeconds(Math.Min(15, 2 + fehlversuche * 2));

        while (true)
        {
            HttpResponseMessage antwort;
            var abfrageStart = Stopwatch.StartNew();
            try
            {
                antwort = await http.PostAsync(server + "/pc-bruecke/api/abholen",
                    new StringContent(anmeldung, Encoding.UTF8, "application/json"));
            }
            catch (Exception fehler) when (fehler is HttpRequestException or TaskCanceledException)
            {
                Stoerung($"Keine Verbindung zu {server} ({fehler.Message}).");
                await Task.Delay(Wartezeit());
                continue;
            }

            using (antwort)
            {
                switch (antwort.StatusCode)
                {
                    case HttpStatusCode.Unauthorized:
                        // Typisch: Auf der Website wurde ein neuer Schlüssel erzeugt. Direkt nach dem neuen fragen,
                        // statt zu beenden und einen weiteren Neustart zu verlangen.
                        verbunden = false;
                        http.DefaultRequestHeaders.Authorization = null;
                        konfig.Schluessel = SchluesselAbfragen(server,
                            "Der gespeicherte Schlüssel gilt nicht mehr (auf der Website neu erzeugt oder widerrufen).");
                        konfig.Speichern();
                        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", konfig.Schluessel);
                        letzteMeldung = null;
                        continue;
                    case HttpStatusCode.Conflict:
                        throw new BrueckenFehler("Eine andere PC-Brücke deines Kontos hat die Verbindung übernommen "
                            + "(neu gestartet oder auf einem anderen PC). Dieses Fenster kann geschlossen werden.");
                    case HttpStatusCode.TooManyRequests:
                        Stoerung("Zu viele Anfragen, kurze Pause.");
                        await Task.Delay(10000);
                        continue;
                    case HttpStatusCode.NoContent:
                    case HttpStatusCode.OK:
                        if (!verbunden)
                            Farbe(ConsoleColor.Green, fehlerGemeldet
                                ? "● Wieder verbunden."
                                : "● Verbunden. In LibreChat unter dem Eingabefeld bei den MCP-Servern „Mein PC“ aktivieren.");
                        verbunden = true;
                        fehlerGemeldet = false;
                        letzteMeldung = null;
                        fehlversuche = 0;
                        break;
                    default:
                        var ursache = await UrsacheAsync(antwort);
                        Stoerung($"Server antwortet mit {(int)antwort.StatusCode}{(ursache.Length > 0 ? ": " + ursache : "")}.");
                        await Task.Delay(Wartezeit());
                        continue;
                }
                if (antwort.StatusCode == HttpStatusCode.NoContent)
                {
                    // Normalerweise hält der Server die Anfrage bis zu 25 s offen; antwortet ein Proxy sofort, nicht hämmern.
                    if (abfrageStart.Elapsed < TimeSpan.FromSeconds(1)) await Task.Delay(1000);
                    continue;
                }

                JsonObject? auftrag;
                try { auftrag = JsonNode.Parse(await antwort.Content.ReadAsStringAsync()) as JsonObject; }
                catch (JsonException) { auftrag = null; }
                if (auftrag is null)
                {
                    Stoerung("Unerwartete Antwort vom Server (kein Auftrag).");
                    await Task.Delay(Wartezeit());
                    continue;
                }
                var id = Text(auftrag?["id"]) ?? "";
                var werkzeug = Text(auftrag?["werkzeug"]) ?? "";
                var argumente = auftrag?["argumente"] as JsonObject ?? new JsonObject();

                bool ok;
                string text;
                try
                {
                    text = await AusfuehrenAsync(werkzeug, argumente);
                    ok = true;
                }
                catch (BrueckenFehler fehler)
                {
                    text = fehler.Message;
                    ok = false;
                    Farbe(ConsoleColor.DarkGray, "  → " + fehler.Message);
                }
                catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException
                    or ArgumentException or NotSupportedException or System.ComponentModel.Win32Exception)
                {
                    text = "Fehler: " + fehler.Message;
                    ok = false;
                    Farbe(ConsoleColor.DarkGray, "  → " + text);
                }

                var meldung = new JsonObject
                {
                    ["sitzung"] = sitzung, ["id"] = id, ["ok"] = ok, ["text"] = Kuerzen(text, 60_000)
                }.ToJsonString();
                for (var versuch = 0; versuch < 3; versuch++)
                {
                    try
                    {
                        using var r = await http.PostAsync(server + "/pc-bruecke/api/ergebnis",
                            new StringContent(meldung, Encoding.UTF8, "application/json"));
                        if (r.StatusCode == HttpStatusCode.Conflict)
                            throw new BrueckenFehler("Eine andere PC-Brücke deines Kontos hat die Verbindung übernommen.");
                        break;
                    }
                    catch (Exception fehler) when (fehler is HttpRequestException or TaskCanceledException)
                    {
                        await Task.Delay(2000);
                    }
                }
            }
        }
    }

    // ------------------------------------------------------------------ Werkzeuge

    private static async Task<string> AusfuehrenAsync(string werkzeug, JsonObject a)
    {
        switch (werkzeug)
        {
            case "pc_info":
                return $"System: {RuntimeInformation.OSDescription}; Arbeitsordner: {Wurzel}; "
                    + $"Shell: {(IstWindows ? "Windows PowerShell" : "bash")}";
            case "ordner_auflisten":
                return Auflisten(Text(a["pfad"]), Wahr(a["rekursiv"]));
            case "datei_lesen":
                return Lesen(Pflicht(a, "pfad"), Zahl(a["ab_zeile"]) ?? 1, Zahl(a["zeilen"]) ?? 200);
            case "datei_suchen":
                return Suchen(Pflicht(a, "text"), Text(a["pfad"]));
            case "datei_schreiben":
                return Schreiben(Pflicht(a, "pfad"), Text(a["inhalt"]) ?? throw new BrueckenFehler("inhalt fehlt."));
            case "datei_ersetzen":
                return Ersetzen(Pflicht(a, "pfad"), Text(a["alt"]) ?? throw new BrueckenFehler("alt fehlt."),
                    Text(a["neu"]) ?? throw new BrueckenFehler("neu fehlt."));
            case "befehl_ausfuehren":
                return await BefehlAsync(Pflicht(a, "befehl"), Text(a["arbeitsverzeichnis"]),
                    Math.Clamp(Zahl(a["timeout_sekunden"]) ?? 120, 1, 1800));
            default:
                throw new BrueckenFehler("Unbekanntes Werkzeug: " + werkzeug);
        }
    }

    private static string Pfad(string? eingabe)
    {
        var voll = string.IsNullOrWhiteSpace(eingabe)
            ? Wurzel
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(Wurzel, eingabe.Trim())));
        if (!ImOrdner(voll))
            throw new BrueckenFehler($"Zugriff verweigert: {eingabe} liegt außerhalb des Arbeitsordners {Wurzel}.");
        // Symbolische Links dürfen nicht aus dem Arbeitsordner herausführen.
        for (var teil = voll; teil.Length > Wurzel.Length; teil = Path.GetDirectoryName(teil) ?? Wurzel)
        {
            FileSystemInfo? info = Directory.Exists(teil) ? new DirectoryInfo(teil) : File.Exists(teil) ? new FileInfo(teil) : null;
            if (info?.LinkTarget is null)
                continue;
            var ziel = info.ResolveLinkTarget(true)?.FullName;
            if (ziel is null || !ImOrdner(Path.TrimEndingDirectorySeparator(ziel)))
                throw new BrueckenFehler($"Zugriff verweigert: {eingabe} ist ein Link nach außerhalb des Arbeitsordners.");
        }
        return voll;
    }

    private static bool ImOrdner(string pfad)
        => pfad.Equals(Wurzel, PfadVergleich)
           || pfad.StartsWith(Wurzel + Path.DirectorySeparatorChar, PfadVergleich);

    private static string Relativ(string pfad)
    {
        var r = Path.GetRelativePath(Wurzel, pfad);
        return IstWindows ? r.Replace('\\', '/') : r;
    }

    private static string Auflisten(string? pfad, bool rekursiv)
    {
        var ordner = Pfad(pfad);
        if (!Directory.Exists(ordner))
            throw new BrueckenFehler("Ordner nicht gefunden: " + (pfad ?? "."));
        Farbe(ConsoleColor.DarkGray, $"[lesen] Ordner {Relativ(ordner)}{(rekursiv ? " (rekursiv)" : "")}");
        var zeilen = new List<string>();
        var warteschlange = new Queue<string>([ordner]);
        var abgeschnitten = false;
        while (warteschlange.Count > 0 && !abgeschnitten)
        {
            var aktuell = warteschlange.Dequeue();
            IEnumerable<FileSystemInfo> eintraege;
            try { eintraege = new DirectoryInfo(aktuell).EnumerateFileSystemInfos().OrderBy(e => e is FileInfo).ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList(); }
            catch (UnauthorizedAccessException) { continue; }
            foreach (var e in eintraege)
            {
                if (zeilen.Count >= 400) { abgeschnitten = true; break; }
                if (e is DirectoryInfo d)
                {
                    var ignoriert = Uebersprungen.Contains(d.Name, StringComparer.OrdinalIgnoreCase);
                    zeilen.Add(Relativ(d.FullName) + "/" + (rekursiv && ignoriert ? " (übersprungen)" : ""));
                    if (rekursiv && !ignoriert && d.LinkTarget is null)
                        warteschlange.Enqueue(d.FullName);
                }
                else if (e is FileInfo f)
                    zeilen.Add($"{Relativ(f.FullName)}  ({f.Length} B)");
            }
            if (!rekursiv) break;
        }
        if (zeilen.Count == 0) return "(leer)";
        return string.Join('\n', zeilen) + (abgeschnitten ? "\n… (gekürzt, max. 400 Einträge)" : "");
    }

    private static bool IstBinaer(string datei)
    {
        using var s = File.OpenRead(datei);
        var puffer = new byte[8192];
        var n = s.Read(puffer, 0, puffer.Length);
        return Array.IndexOf(puffer, (byte)0, 0, n) >= 0;
    }

    private static string Lesen(string pfad, int ab, int anzahl)
    {
        var datei = Pfad(pfad);
        if (!File.Exists(datei)) throw new BrueckenFehler("Datei nicht gefunden: " + pfad);
        if (new FileInfo(datei).Length > 20 * 1024 * 1024) throw new BrueckenFehler("Datei ist größer als 20 MB.");
        if (IstBinaer(datei)) throw new BrueckenFehler("Binärdatei – kann nicht als Text gelesen werden.");
        ab = Math.Max(1, ab);
        anzahl = Math.Clamp(anzahl, 1, 600);
        Farbe(ConsoleColor.DarkGray, $"[lesen] {Relativ(datei)} ab Zeile {ab}");
        var sb = new StringBuilder();
        var nr = 0;
        var gesamt = 0;
        foreach (var zeile in File.ReadLines(datei))
        {
            nr++;
            gesamt = nr;
            if (nr < ab || nr >= ab + anzahl || sb.Length > 50_000) continue;
            sb.Append(nr.ToString().PadLeft(5)).Append("| ").Append(Kuerzen(zeile, 1000)).Append('\n');
        }
        if (gesamt == 0) return "(leere Datei)";
        sb.Append($"[Zeilen {ab}–{Math.Min(gesamt, ab + anzahl - 1)} von {gesamt}]");
        return sb.ToString();
    }

    private static string Suchen(string text, string? pfad)
    {
        var ordner = Pfad(pfad);
        if (!Directory.Exists(ordner)) throw new BrueckenFehler("Ordner nicht gefunden: " + (pfad ?? "."));
        Farbe(ConsoleColor.DarkGray, $"[lesen] Suche nach „{Kuerzen(text, 60)}“ in {Relativ(ordner)}");
        var treffer = new List<string>();
        var ordnerListe = new Stack<string>([ordner]);
        while (ordnerListe.Count > 0 && treffer.Count < 100)
        {
            var aktuell = ordnerListe.Pop();
            try
            {
                foreach (var d in Directory.EnumerateDirectories(aktuell))
                    if (!Uebersprungen.Contains(Path.GetFileName(d), StringComparer.OrdinalIgnoreCase)
                        && new DirectoryInfo(d).LinkTarget is null)
                        ordnerListe.Push(d);
                foreach (var f in Directory.EnumerateFiles(aktuell))
                {
                    if (new FileInfo(f).Length > 2 * 1024 * 1024 || IstBinaer(f)) continue;
                    var nr = 0;
                    foreach (var zeile in File.ReadLines(f))
                    {
                        nr++;
                        if (zeile.Contains(text, StringComparison.OrdinalIgnoreCase))
                        {
                            treffer.Add($"{Relativ(f)}:{nr}: {Kuerzen(zeile.Trim(), 200)}");
                            if (treffer.Count >= 100) break;
                        }
                    }
                    if (treffer.Count >= 100) break;
                }
            }
            catch (Exception e) when (e is UnauthorizedAccessException or IOException) { }
        }
        return treffer.Count == 0 ? "Keine Treffer." : string.Join('\n', treffer) + (treffer.Count >= 100 ? "\n… (max. 100 Treffer)" : "");
    }

    private static string Schreiben(string pfad, string inhalt)
    {
        var datei = Pfad(pfad);
        if (Directory.Exists(datei)) throw new BrueckenFehler("Das ist ein Ordner: " + pfad);
        var vorhanden = File.Exists(datei);
        var vorschau = string.Join('\n', inhalt.Split('\n').Take(20).Select(z => "  + " + Kuerzen(z.TrimEnd('\r'), 160)));
        var zeilenAnzahl = inhalt.Count(c => c == '\n') + 1;
        Bestaetigen($"Datei {(vorhanden ? "ÜBERSCHREIBEN" : "erstellen")}: {Relativ(datei)} ({zeilenAnzahl} Zeilen, {Encoding.UTF8.GetByteCount(inhalt)} B)",
            vorschau + (zeilenAnzahl > 20 ? $"\n  … ({zeilenAnzahl - 20} weitere Zeilen)" : ""));
        Directory.CreateDirectory(Path.GetDirectoryName(datei)!);
        File.WriteAllText(datei, inhalt, new UTF8Encoding(false));
        Farbe(ConsoleColor.DarkGray, "  → gespeichert");
        return $"{(vorhanden ? "Überschrieben" : "Erstellt")}: {Relativ(datei)} ({zeilenAnzahl} Zeilen).";
    }

    private static string Ersetzen(string pfad, string alt, string neu)
    {
        var datei = Pfad(pfad);
        if (!File.Exists(datei)) throw new BrueckenFehler("Datei nicht gefunden: " + pfad);
        if (alt.Length == 0) throw new BrueckenFehler("alt darf nicht leer sein.");
        var bytes = File.ReadAllBytes(datei);
        var bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        if (text.Contains("\r\n") && !alt.Contains('\r'))
        {
            alt = alt.Replace("\n", "\r\n");
            neu = neu.Replace("\r\n", "\n").Replace("\n", "\r\n");
        }
        var anzahl = Vorkommen(text, alt);
        if (anzahl == 0) throw new BrueckenFehler("alt wurde in der Datei nicht gefunden (Leerzeichen/Einrückung exakt übernehmen; vorher datei_lesen).");
        if (anzahl > 1) throw new BrueckenFehler($"alt kommt {anzahl}-mal vor – mehr umgebenden Text angeben, damit es eindeutig ist.");
        var stelle = text.IndexOf(alt, StringComparison.Ordinal);
        var zeile = text[..stelle].Count(c => c == '\n') + 1;
        static string Zeilen(string s, string p) => string.Join('\n', s.Replace("\r", "").Split('\n').Take(25).Select(z => p + Kuerzen(z, 160)));
        Bestaetigen($"Datei ändern: {Relativ(datei)} (ab Zeile {zeile})", Zeilen(alt, "  - ") + "\n" + Zeilen(neu, "  + "));
        var ergebnis = text[..stelle] + neu + text[(stelle + alt.Length)..];
        var ausgabe = new UTF8Encoding(bom);
        File.WriteAllText(datei, ergebnis, ausgabe);
        Farbe(ConsoleColor.DarkGray, "  → gespeichert");
        return $"Geändert: {Relativ(datei)} ab Zeile {zeile}.";
    }

    private static int Vorkommen(string text, string suche)
    {
        var n = 0;
        for (var i = text.IndexOf(suche, StringComparison.Ordinal); i >= 0; i = text.IndexOf(suche, i + suche.Length, StringComparison.Ordinal))
            n++;
        return n;
    }

    private static async Task<string> BefehlAsync(string befehl, string? verzeichnis, int sekunden)
    {
        var arbeitsordner = Pfad(verzeichnis);
        if (!Directory.Exists(arbeitsordner)) throw new BrueckenFehler("Arbeitsverzeichnis nicht gefunden: " + verzeichnis);
        // sudo (auch indirekt über yay/paru/makepkg) fragt im Fenster der Brücke nach dem Passwort. Dafür bekommt der
        // Befehl das Terminal als Eingabe, sonst bleibt die Eingabe geschlossen (keine hängenden Rückfragen).
        var imTerminal = !IstWindows && !Console.IsInputRedirected && SudoBefehl().IsMatch(befehl);
        if (imTerminal) sekunden = Math.Max(sekunden, 300);
        Bestaetigen($"Befehl ausführen in {Relativ(arbeitsordner)} (max. {sekunden} s):", "  $ " + befehl.Replace("\n", "\n    "));
        if (imTerminal)
            Farbe(ConsoleColor.Yellow, "  Fragt sudo nach deinem Passwort, gib es hier ein. Es bleibt auf deinem PC (nicht an KI oder Server).\n"
                + "  Rückfragen wie [J/n] beantwortest du ebenfalls hier.");

        var psi = new ProcessStartInfo
        {
            WorkingDirectory = arbeitsordner,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = !imTerminal,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };
        if (IstWindows)
        {
            psi.FileName = "powershell.exe";
            var skript = "$OutputEncoding = [Console]::OutputEncoding = [Text.Encoding]::UTF8; $ProgressPreference = 'SilentlyContinue'\n" + befehl;
            foreach (var teil in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-EncodedCommand",
                         Convert.ToBase64String(Encoding.Unicode.GetBytes(skript)) })
                psi.ArgumentList.Add(teil);
        }
        else
        {
            psi.FileName = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add(befehl);
        }
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_PAGER"] = "cat";
        psi.Environment["PAGER"] = "cat";

        var ausgabe = new StringBuilder();
        var angezeigt = 0;
        void Zeile(string? z)
        {
            if (z is null) return;
            lock (ausgabe)
            {
                if (ausgabe.Length < 4_000_000) ausgabe.Append(z).Append('\n');
                if (angezeigt++ < 200) Farbe(ConsoleColor.DarkGray, "  │ " + z);
                else if (angezeigt == 202) Farbe(ConsoleColor.DarkGray, "  │ … (weitere Ausgabe nur an die KI)");
            }
        }

        using var prozess = new Process { StartInfo = psi };
        prozess.OutputDataReceived += (_, e) => Zeile(e.Data);
        prozess.ErrorDataReceived += (_, e) => Zeile(e.Data);
        var uhr = Stopwatch.StartNew();
        prozess.Start();
        if (!imTerminal) prozess.StandardInput.Close();
        prozess.BeginOutputReadLine();
        prozess.BeginErrorReadLine();
        var zeitUeberschritten = false;
        using (var frist = new CancellationTokenSource(TimeSpan.FromSeconds(sekunden)))
        {
            try { await prozess.WaitForExitAsync(frist.Token); }
            catch (OperationCanceledException)
            {
                zeitUeberschritten = true;
                try { prozess.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                await prozess.WaitForExitAsync();
            }
        }
        prozess.WaitForExit();
        string text;
        lock (ausgabe) text = ausgabe.ToString();
        if (text.Length > 12_000)
            text = text[..2_000] + $"\n… ({text.Length - 12_000} Zeichen ausgelassen) …\n" + text[^10_000..];
        var kopf = zeitUeberschritten
            ? $"Abgebrochen nach {sekunden} s (Zeitlimit)."
            : $"Exit-Code: {prozess.ExitCode} (Dauer {uhr.Elapsed.TotalSeconds:0.0} s)";
        Farbe(prozess.ExitCode == 0 && !zeitUeberschritten ? ConsoleColor.DarkGray : ConsoleColor.DarkYellow, "  → " + kopf);
        return kopf + "\n" + (text.Length == 0 ? "(keine Ausgabe)" : text);
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"(?<![\w./-])(sudo|yay|paru|makepkg)(?![\w-])")]
    private static partial System.Text.RegularExpressions.Regex SudoBefehl();

    // ------------------------------------------------------------------ Bestätigung

    private static void Bestaetigen(string titel, string details)
    {
        Console.WriteLine();
        if (AllesErlaubt)
        {
            Farbe(ConsoleColor.Cyan, "[für diese Sitzung erlaubt] " + titel);
            Farbe(ConsoleColor.Gray, details);
            return;
        }
        try { Console.Beep(); } catch { }
        Farbe(ConsoleColor.Cyan, "━━━ Anfrage der KI ━━━");
        Farbe(ConsoleColor.White, titel);
        Farbe(ConsoleColor.Gray, details);
        while (true)
        {
            Console.Write("Erlauben? [j]a / [n]ein / [s]itzung – alles bis zum Beenden erlauben: ");
            var eingabe = (Console.ReadLine() ?? "n").Trim().ToLowerInvariant();
            switch (eingabe)
            {
                case "j" or "ja" or "y" or "yes":
                    return;
                case "s" or "sitzung":
                    Console.Write("Wirklich ALLE weiteren Änderungen und Befehle ohne Rückfrage erlauben? [j/n]: ");
                    if ((Console.ReadLine() ?? "").Trim().ToLowerInvariant() is "j" or "ja")
                    {
                        AllesErlaubt = true;
                        Farbe(ConsoleColor.Yellow, "Sitzungsfreigabe aktiv – gilt bis die Brücke beendet wird.");
                        return;
                    }
                    continue;
                case "n" or "nein":
                    Console.Write("Hinweis an die KI (optional, Enter = keiner): ");
                    var hinweis = (Console.ReadLine() ?? "").Trim();
                    throw new BrueckenFehler("Der Nutzer hat diese Aktion abgelehnt."
                        + (hinweis.Length > 0 ? " Hinweis des Nutzers: " + hinweis : " Frage nach, was stattdessen gewünscht ist."));
            }
        }
    }

    // ------------------------------------------------------------------ Hilfen

    private static string? Text(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    private static bool Wahr(JsonNode? n) => n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : Text(n) is "true");
    private static int? Zahl(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        return int.TryParse(Text(n), out var t) ? t : null;
    }
    private static string Pflicht(JsonObject a, string name)
        => Text(a[name]) is { Length: > 0 } s ? s : throw new BrueckenFehler(name + " fehlt.");
    private static string Kuerzen(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    private static void Farbe(ConsoleColor farbe, string text)
    {
        var vorher = Console.ForegroundColor;
        Console.ForegroundColor = farbe;
        Console.WriteLine(text);
        Console.ForegroundColor = vorher;
    }

    private static void Pause()
    {
        if (!IstWindows || Console.IsInputRedirected) return;
        Console.WriteLine("Enter zum Schließen …");
        Console.ReadLine();
    }

    private sealed class Konfig
    {
        public string? Schluessel;
        public string? Server;
        public string? LetzterOrdner;

        public static string Datei()
        {
            var basis = IstWindows
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BlueprintHub")
                : Path.Combine(Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x
                    ? x : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config"), "blueprinthub");
            return Path.Combine(basis, "pc-bruecke.json");
        }

        public static Konfig Laden()
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(Datei())) is JsonObject o)
                    return new Konfig { Schluessel = Text(o["schluessel"]), Server = Text(o["server"]), LetzterOrdner = Text(o["ordner"]) };
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            return new Konfig();
        }

        public void Speichern()
        {
            var datei = Datei();
            Directory.CreateDirectory(Path.GetDirectoryName(datei)!);
            var inhalt = new JsonObject { ["schluessel"] = Schluessel, ["server"] = Server, ["ordner"] = LetzterOrdner }.ToJsonString();
            var optionen = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                optionen.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var schreiber = new StreamWriter(datei, new UTF8Encoding(false), optionen))
                schreiber.Write(inhalt);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(datei, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }
}
