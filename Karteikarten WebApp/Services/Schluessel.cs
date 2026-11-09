namespace Karteikarten_WebApp.Services;

/// <summary>Hilfen für API-Schlüssel, die vom Browser mitgeschickt werden.</summary>
public static class Schluessel
{
    private const int MaxLaenge = 500;

    /// <summary>Entfernt Leerzeichen und begrenzt die Länge (Schlüssel sind kurz).</summary>
    public static string Bereinigen(string? schluessel)
    {
        var s = (schluessel ?? "").Trim();
        return s.Length > MaxLaenge ? s[..MaxLaenge] : s;
    }
}
