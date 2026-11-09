using System.Security.Cryptography;

namespace Karteikarten_WebApp.Services;

/// <summary>Einmaliger Wiederherstellungscode für Konten ohne E-Mail-Adresse.</summary>
public static class Wiederherstellung
{
    private const string Zeichen = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    public static string NeuerCode()
    {
        var c = new char[16];
        for (var i = 0; i < c.Length; i++)
            c[i] = Zeichen[RandomNumberGenerator.GetInt32(Zeichen.Length)];
        var s = new string(c);
        return $"{s[..4]}-{s[4..8]}-{s[8..12]}-{s[12..]}";
    }

    public static string Normalisieren(string? code) =>
        new((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    public static string Hashen(string code) => PasswortHasher.Hashen(Normalisieren(code));

    public static bool Pruefen(string? code, string gespeichert) =>
        !string.IsNullOrEmpty(gespeichert) && Normalisieren(code).Length > 0
        && PasswortHasher.Pruefen(Normalisieren(code), gespeichert);
}
