using Karteikarten_WebApp.Models;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// Sperrt ein Konto nach zu vielen Fehlversuchen – unabhängig davon, von wie
/// vielen IP-Adressen sie kommen. Die Ratenbremse "login" begrenzt nur je IP;
/// wer über viele Adressen verteilt probiert, läuft erst hier auf.
///
/// Gezählt wird je Konto innerhalb eines gleitenden Fensters: Liegt der letzte
/// Fehlversuch länger zurück, beginnt die Zählung von vorn, damit ein Tippfehler
/// vor Wochen nicht mitzählt. Nach <see cref="MaxFehlversuche"/> Versuchen ist das
/// Konto <see cref="Sperrdauer"/> lang gesperrt; in dieser Zeit wird das Passwort
/// gar nicht erst durchgerechnet, was auch die Rechenlast begrenzt.
///
/// Bewusste Einschränkung: Wer einen Benutzernamen kennt, kann ihn damit absichtlich
/// aussperren. Das ist der Preis der Sperre. Der Betreiber kann sie jederzeit per
/// SQL aufheben (siehe SICHERHEIT.md).
/// </summary>
public static class Anmeldesperre
{
    public const int MaxFehlversuche = 10;
    public static readonly TimeSpan Sperrdauer = TimeSpan.FromHours(5);
    public static readonly TimeSpan Zaehlfenster = TimeSpan.FromHours(1);

    /// <summary>True, wenn das Konto gerade gesperrt ist; <paramref name="bis"/> nennt das Ende.</summary>
    public static bool IstGesperrt(Benutzer? benutzer, out DateTime bis)
    {
        bis = default;
        if (benutzer?.GesperrtBis is not { } ende || ende <= DateTime.Now)
            return false;
        bis = ende;
        return true;
    }

    /// <summary>Zählt einen Fehlversuch und sperrt bei Erreichen der Grenze.</summary>
    public static void FehlversuchZaehlen(Benutzer benutzer)
    {
        var jetzt = DateTime.Now;
        if (benutzer.LetzterFehlversuch is not { } letzter || jetzt - letzter > Zaehlfenster)
            benutzer.Fehlversuche = 0;

        benutzer.Fehlversuche++;
        benutzer.LetzterFehlversuch = jetzt;
        if (benutzer.Fehlversuche >= MaxFehlversuche)
        {
            benutzer.GesperrtBis = jetzt + Sperrdauer;
            // Nach Ablauf der Sperre wieder bei null anfangen, nicht sofort erneut sperren.
            benutzer.Fehlversuche = 0;
        }
    }

    /// <summary>Setzt Zähler und Sperre zurück. True, wenn sich etwas geändert hat.</summary>
    public static bool Zuruecksetzen(Benutzer benutzer)
    {
        if (benutzer.Fehlversuche == 0 && benutzer.GesperrtBis is null && benutzer.LetzterFehlversuch is null)
            return false;
        benutzer.Fehlversuche = 0;
        benutzer.GesperrtBis = null;
        benutzer.LetzterFehlversuch = null;
        return true;
    }

    public static string Meldung(DateTime bis)
    {
        var rest = bis - DateTime.Now;
        var text = rest.TotalMinutes < 90
            ? $"{Math.Max(1, (int)Math.Ceiling(rest.TotalMinutes))} Minuten"
            : $"{Math.Ceiling(rest.TotalHours):0} Stunden";
        return $"Zu viele Fehlversuche. Dieses Konto ist noch etwa {text} lang gesperrt "
               + $"(bis {bis:HH:mm} Uhr).";
    }
}
