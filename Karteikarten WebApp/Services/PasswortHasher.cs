using System.Globalization;
using System.Security.Cryptography;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Erzeugt und prüft Passwort-Hashes (PBKDF2-SHA256 mit zufälligem Salt).
/// Keine Abhängigkeit von ASP.NET Identity.
///
/// Format seit 2026-12-15: <c>Runden:Salt:Hash</c>. Ältere Hashes haben nur
/// <c>Salt:Hash</c> und wurden mit 100.000 Runden erzeugt; sie bleiben gültig und
/// werden bei der nächsten erfolgreichen Anmeldung still auf die heutige
/// Rundenzahl gehoben (siehe <see cref="MussErneuertWerden"/>). Dadurch ändert
/// sich für vorhandene Konten nichts, ohne dass jemand sein Passwort neu setzen muss.
/// </summary>
public static class PasswortHasher
{
    /// <summary>Heutige Empfehlung des OWASP für PBKDF2-SHA256.</summary>
    private const int Iterationen = 600_000;

    /// <summary>Rundenzahl der Hashes im alten Format ohne Rundenangabe.</summary>
    private const int IterationenAlt = 100_000;

    public static string Hashen(string passwort)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(passwort, salt, Iterationen, HashAlgorithmName.SHA256, 32);
        return $"{Iterationen}:{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Pruefen(string passwort, string gespeichert)
    {
        if (!Zerlegen(gespeichert, out int runden, out byte[]? salt, out byte[]? erwartet))
            return false;

        byte[] tatsaechlich = Rfc2898DeriveBytes.Pbkdf2(passwort, salt!, runden, HashAlgorithmName.SHA256, erwartet!.Length);
        return CryptographicOperations.FixedTimeEquals(erwartet, tatsaechlich);
    }

    /// <summary>
    /// True, wenn der gespeicherte Hash nach heutiger Vorgabe zu schwach ist. Der
    /// Aufrufer darf ihn dann nach erfolgreicher Prüfung durch <see cref="Hashen"/>
    /// ersetzen – nur dort liegt das Passwort im Klartext vor.
    /// </summary>
    public static bool MussErneuertWerden(string gespeichert)
        => !Zerlegen(gespeichert, out int runden, out _, out _) || runden < Iterationen;

    private static bool Zerlegen(string gespeichert, out int runden, out byte[]? salt, out byte[]? hash)
    {
        runden = 0;
        salt = null;
        hash = null;
        var teile = (gespeichert ?? "").Split(':');
        try
        {
            if (teile.Length == 2)
            {
                runden = IterationenAlt;
                salt = Convert.FromBase64String(teile[0]);
                hash = Convert.FromBase64String(teile[1]);
            }
            else if (teile.Length == 3
                     && int.TryParse(teile[0], NumberStyles.None, CultureInfo.InvariantCulture, out runden)
                     && runden is >= 10_000 and <= 5_000_000)
            {
                salt = Convert.FromBase64String(teile[1]);
                hash = Convert.FromBase64String(teile[2]);
            }
            else
            {
                return false;
            }
        }
        catch (FormatException)
        {
            return false;
        }
        return salt.Length >= 8 && hash.Length >= 16;
    }
}
