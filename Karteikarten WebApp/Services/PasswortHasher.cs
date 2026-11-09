using System.Security.Cryptography;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Erzeugt und prüft Passwort-Hashes (PBKDF2 mit zufälligem Salt).
/// Keine Abhängigkeit von ASP.NET Identity.
/// </summary>
public static class PasswortHasher
{
    private const int Iterationen = 100_000;

    public static string Hashen(string passwort)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(passwort, salt, Iterationen, HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    public static bool Pruefen(string passwort, string gespeichert)
    {
        var teile = gespeichert.Split(':');
        if (teile.Length != 2)
            return false;

        byte[] salt = Convert.FromBase64String(teile[0]);
        byte[] erwartet = Convert.FromBase64String(teile[1]);
        byte[] tatsaechlich = Rfc2898DeriveBytes.Pbkdf2(passwort, salt, Iterationen, HashAlgorithmName.SHA256, 32);

        return CryptographicOperations.FixedTimeEquals(erwartet, tatsaechlich);
    }
}
