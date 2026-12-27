using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Feine Krypto-Kurse von Binance für die Trainings. Der gewöhnliche Kursdienst reicht bei Stundenkursen nur 700 Tage zurück, Binance je nach Münze bis 2020.
/// Gerechnet wird das Paar gegen USDT (dort wird gehandelt, die Euro-Paare stehen oft stundenlang still) mal dem Eurokurs derselben Stunde.
/// Geschlossene Kerzen ändern sich nicht mehr und liegen deshalb dauerhaft in ~/.local/share/blueprinthub/krypto-kurse; geholt wird nur, was fehlt.
/// Die Agenten im Spiel bleiben beim gewöhnlichen Kursdienst.
/// </summary>
internal static class BoersenKrypto
{
    internal static bool An = true;
    private const string Basis = "https://data-api.binance.vision/api/v3/klines";
    /// <summary>Am 27.12.2026 geprüft: dieselbe Münze wie beim Kursdienst, reger Handel gegen USDT.</summary>
    private static readonly HashSet<string> Muenzen = [.. ("BTC ETH BNB XRP SOL TRX ZEC DOGE LINK ADA XLM BCH LTC UNI AVAX HBAR SHIB QNT AAVE ALGO DOT ICP ETC CAKE ATOM DASH FIL VET RAY STX CRV XTZ LUNC FET GNO "
        + "RUNE GRT AR DCR IOTA THETA TWT BAT").Split(' ')];
    private static readonly HttpClient Netz = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static readonly SemaphoreSlim Zugleich = new(6, 6);
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Sperren = new();
    private static readonly string Ordner = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share", "blueprinthub", "krypto-kurse");
    /// <summary>Ab hier gibt es den Eurokurs.</summary>
    private static readonly double Anfang = new DateTimeOffset(2020, 1, 4, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();

    private static (string Name, double Sek, int Tage)? Fein(string intervall) => intervall switch { "60m" => ("1h", 3600, 2500), "15m" => ("15m", 900, 700), "5m" => ("5m", 300, 240), _ => null };
    private static string? Muenze(string sym) => An && sym.EndsWith("-EUR") && sym[..^4].TrimEnd("0123456789".ToCharArray()) is var m && Muenzen.Contains(m) ? m : null;

    /// <summary>Derselbe Takt mit der längeren Reichweite, wenn es feine Kurse zu diesem Wertpapier gibt.</summary>
    internal static BoersenTakt.Info Takt(BoersenTakt.Info takt, string sym) => Muenze(sym) is not null && Fein(takt.Intervall) is { } f ? takt with { MaxTageZurueck = f.Tage } : takt;

    /// <summary>Wie BoersenKurse.VerlaufAsync. Antwortet Binance nicht, springt der gewöhnliche Kursdienst ein, so weit er reicht.</summary>
    internal static async Task<(List<Kerze> Kerzen, BoersenMeta Meta)> VerlaufAsync(string sym, double von, double bis, string intervall)
    {
        if (Muenze(sym) is not { } muenze || Fein(intervall) is not { } f) return await BoersenKurse.VerlaufAsync(sym, von, bis, intervall);
        try
        {
            var paare = await Task.WhenAll(ReiheAsync(muenze + "USDT", f.Name, f.Sek, f.Tage), ReiheAsync("EURUSDT", f.Name, f.Sek, f.Tage));
            var euro = paare[1].ToDictionary(k => k.Ts, k => k.Close);
            var aus = new List<Kerze>();
            double kurs = 0;
            foreach (var k in paare[0])
            {
                if (euro.TryGetValue(k.Ts, out var e) && e > 0) kurs = e;
                if (kurs > 0 && k.Ts >= von && k.Ts + f.Sek <= bis + 1) aus.Add(new(k.Ts, k.Open / kurs, k.High / kurs, k.Low / kurs, k.Close / kurs));
            }
            if (aus.Count < 100) throw new InvalidDataException("zu wenige Kerzen");
            var ende = Math.Floor(bis / 86400) * 86400;
            return (aus, (await BoersenKurse.VerlaufAsync(sym, ende - 20 * 86400, ende, "1d")).Meta);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidDataException or IOException or FormatException)
        { return await BoersenKurse.VerlaufAsync(sym, Math.Max(von, BoersenKurse.Jetzt() - (intervall == "60m" ? 700 : 55) * 86400.0), bis, intervall); }
    }

    /// <summary>Alle geschlossenen Kerzen eines Paars, so weit wie erlaubt.</summary>
    private static async Task<List<Kerze>> ReiheAsync(string paar, string name, double sek, int tage)
    {
        var datei = Path.Combine(Ordner, $"{paar}_{name}.f64");
        var sperre = Sperren.GetOrAdd(datei, _ => new(1, 1));
        await sperre.WaitAsync();
        try
        {
            var da = File.Exists(datei) ? Lesen(await File.ReadAllBytesAsync(datei)) : [];
            var jetzt = BoersenKurse.Jetzt();
            var ab = da.Count > 0 ? da[^1].Ts + sek : Math.Max(Anfang, Math.Floor((jetzt - tage * 86400.0) / 86400) * 86400);
            if (ab + sek > jetzt) return da;
            var stuecke = new List<Task<List<Kerze>>>();
            for (var t = ab; t + sek <= jetzt; t += 1000 * sek) stuecke.Add(HolenAsync(paar, name, sek, t, jetzt));
            var neu = da.Concat((await Task.WhenAll(stuecke)).SelectMany(x => x)).DistinctBy(k => k.Ts).OrderBy(k => k.Ts).ToList();
            Directory.CreateDirectory(Ordner);
            var daneben = $"{datei}.{Environment.ProcessId}";
            await File.WriteAllBytesAsync(daneben, Schreiben(neu));
            File.Move(daneben, datei, overwrite: true);
            return neu;
        }
        finally { sperre.Release(); }
    }

    private static async Task<List<Kerze>> HolenAsync(string paar, string name, double sek, double ab, double jetzt)
    {
        await Zugleich.WaitAsync();
        try
        {
            using var doc = JsonDocument.Parse(await Netz.GetByteArrayAsync($"{Basis}?symbol={paar}&interval={name}&limit=1000&startTime={(long)ab * 1000}&endTime={(long)(ab + 1000 * sek) * 1000 - 1}"));
            static double Z(JsonElement x) => double.Parse(x.GetString()!, CultureInfo.InvariantCulture);
            return [.. doc.RootElement.EnumerateArray().Select(k => new Kerze(k[0].GetInt64() / 1000, Z(k[1]), Z(k[2]), Z(k[3]), Z(k[4]))).Where(k => k.Ts + sek <= jetzt && k.Close > 0)];
        }
        finally { Zugleich.Release(); }
    }

    private static byte[] Schreiben(List<Kerze> k)
    {
        var z = new double[k.Count * 5];
        for (var i = 0; i < k.Count; i++) (z[i * 5], z[i * 5 + 1], z[i * 5 + 2], z[i * 5 + 3], z[i * 5 + 4]) = (k[i].Ts, k[i].Open, k[i].High, k[i].Low, k[i].Close);
        return System.Runtime.InteropServices.MemoryMarshal.AsBytes(z.AsSpan()).ToArray();
    }

    private static List<Kerze> Lesen(byte[] roh)
    {
        var z = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, double>(roh);
        var aus = new List<Kerze>(z.Length / 5);
        for (var i = 0; i + 4 < z.Length; i += 5) aus.Add(new(z[i], z[i + 1], z[i + 2], z[i + 3], z[i + 4]));
        return aus;
    }
}
