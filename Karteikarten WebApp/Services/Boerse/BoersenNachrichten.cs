using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Nachrichtenspeicher des Börsenspiels (Knopf neben den Einstellungen, nachrichten.js): was der Server zu melden hat, auch wenn die Seite zu ist, etwa „Suche fertig“.
/// Je Konto eine Datei mit den letzten <see cref="Hoechstens"/> Nachrichten. Kurze Hinweise der Oberfläche liegen nicht hier, sondern im Browser.
/// </summary>
public static class BoersenNachrichten
{
    private const int Hoechstens = 200;
    /// <param name="Reiter">Kennung des Reiters, den ein Klick öffnet; leer = keiner</param>
    /// <param name="Art">ok, err oder leer, wie bei den Meldungen am Bildschirmrand</param>
    public sealed record Nachricht(long Nr, long Ts, string Titel, string Text, string Art, string Reiter);
    public sealed class Ablage
    {
        public string Nutzer { get; set; } = "";
        public long Letzte { get; set; }
        /// <summary>Bis zu dieser Nummer ist alles gelesen.</summary>
        public long Gelesen { get; set; }
        public List<Nachricht> Liste { get; set; } = [];
    }

    public static string Ordner { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "boersen-nachrichten");
    private static readonly Lock Schloss = new();
    private static readonly Dictionary<string, Ablage> Konten = [];

    private static string Datei(string nutzer) => Path.Combine(Ordner, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(nutzer)))[..24].ToLowerInvariant() + ".json");
    private static Ablage Holen(string nutzer)
    {
        if (Konten.TryGetValue(nutzer, out var a)) return a;
        try { if (File.Exists(Datei(nutzer)) && JsonSerializer.Deserialize<Ablage>(File.ReadAllBytes(Datei(nutzer))) is { } da && da.Nutzer == nutzer) a = da; }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { /* unlesbar: dann mit einer leeren Liste weiter */ }
        // Die Zeit als Anfang: Ginge die Datei verloren, wären neue Nummern sonst kleiner als die, die der Browser schon kennt.
        return Konten[nutzer] = a ?? new Ablage { Nutzer = nutzer, Letzte = Jetzt, Gelesen = Jetzt };
    }
    private static long Jetzt => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    private static void Sichern(Ablage a)
    {
        try
        {
            Directory.CreateDirectory(Ordner);
            File.WriteAllBytes(Datei(a.Nutzer) + ".neu", JsonSerializer.SerializeToUtf8Bytes(a));
            File.Move(Datei(a.Nutzer) + ".neu", Datei(a.Nutzer), overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* bleibt im Speicher, der nächste Versuch kommt mit der nächsten Nachricht */ }
    }

    public static void Senden(string nutzer, string titel, string text, string art = "", string reiter = "")
    {
        if (nutzer.Length == 0) return;
        lock (Schloss)
        {
            var a = Holen(nutzer);
            a.Liste.Add(new(++a.Letzte, Jetzt, titel, text, art, reiter));
            if (a.Liste.Count > Hoechstens) a.Liste.RemoveRange(0, a.Liste.Count - Hoechstens);
            Sichern(a);
        }
    }
    public static object Stand(string nutzer)
    {
        lock (Schloss) return Holen(nutzer) is var a ? new { konto = Path.GetFileNameWithoutExtension(Datei(nutzer))[..8], gelesen = a.Gelesen, letzte = a.Letzte, liste = Enumerable.Reverse(a.Liste).ToArray() } : null!;
    }
    /// <param name="d">„bis“: Nummer der neuesten Nachricht, die auf der Seite stand. Was danach kam, bleibt ungelesen.</param>
    public static object Lesen(string nutzer, JsonObject d) => Aendern(nutzer, d, (a, bis) => a.Gelesen = Math.Max(a.Gelesen, bis));
    public static object Leeren(string nutzer, JsonObject d) => Aendern(nutzer, d, (a, bis) => { a.Liste.RemoveAll(x => x.Nr <= bis); a.Gelesen = Math.Max(a.Gelesen, bis); });
    private static object Aendern(string nutzer, JsonObject d, Action<Ablage, long> was)
    {
        if (d["bis"] is not JsonValue v || !v.TryGetValue<long>(out var bis)) throw new BoersenFehler("Es fehlt, bis zu welcher Nachricht");
        lock (Schloss)
        {
            var a = Holen(nutzer);
            was(a, Math.Min(bis, a.Letzte));
            Sichern(a);
        }
        return new { ok = true };
    }
    /// <summary>Das Konto gibt es nicht mehr.</summary>
    public static void Entfernen(string nutzer)
    {
        lock (Schloss)
        {
            Konten.Remove(nutzer);
            try { File.Delete(Datei(nutzer)); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
