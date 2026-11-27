using Karteikarten_WebApp.Models;

namespace Karteikarten_WebApp.Services;

/// <summary>Basis-URL und Schlüssel, mit denen eine Chat-Anfrage tatsächlich ausgeführt wird.</summary>
public sealed record KiZugang(string Anbieter, string BaseUrl, string ApiKey);

/// <summary>
/// Zugang zum selbst gehosteten Sprachmodell („Zuhause gehostet“).
///
/// Das Modell läuft auf demselben Rechner wie die WebApp, aber auf dem anderen
/// NUMA-Knoten. Erreichbar ist es nur über eine Adresse im eigenen Netz – und
/// genau solche Ziele sperrt <see cref="AiClient"/> sonst bewusst ab, damit
/// niemand den Server über eine selbst eingetragene Basis-URL als Sprungbrett
/// ins Heimnetz benutzt (SSRF).
///
/// Deshalb kommen Basis-URL und Schlüssel bei diesem Anbieter <b>immer</b> aus
/// der Serverkonfiguration und niemals aus der Datenbank oder dem Formular.
/// Ein manipulierter Datensatz kann den Server so auf kein anderes Ziel lenken.
///
/// Zusätzlich ist der Anbieter nur für ausdrücklich genannte Konten
/// freigeschaltet: Die Registrierung auf blueprinthub.org steht jedem offen,
/// und die Grafikkarte hat nur einen Rechenplatz.
/// </summary>
public sealed class LokaleKi
{
    /// <summary>Kennung des Anbieters in Datenbank und Formular.</summary>
    public const string Kennung = "lokal";

    /// <summary>Beschriftung in der Oberfläche.</summary>
    public const string Anzeigename = "Zuhause gehostet";

    private readonly HashSet<string> _benutzer;
    private readonly string _schluessel;
    private readonly string? _schluesselDatei;
    private readonly ILogger<LokaleKi> _protokoll;

    public LokaleKi(IConfiguration konfiguration, ILogger<LokaleKi> protokoll)
    {
        _protokoll = protokoll;
        var abschnitt = konfiguration.GetSection("LokaleKi");

        BaseUrl = (abschnitt["BaseUrl"] ?? "").Trim().TrimEnd('/');
        StandardModell = (abschnitt["Modell"] ?? "").Trim();
        _schluessel = (abschnitt["Schluessel"] ?? "").Trim();
        _schluesselDatei = string.IsNullOrWhiteSpace(abschnitt["SchluesselDatei"])
            ? null
            : abschnitt["SchluesselDatei"]!.Trim();

        // Groß-/Kleinschreibung zählt: „adm“ und „ADM“ sind zwei verschiedene Konten.
        _benutzer = new HashSet<string>(
            abschnitt.GetSection("Benutzer").Get<string[]>() ?? Array.Empty<string>(),
            StringComparer.Ordinal);

        // „AlleKonten“: jedes angemeldete Konto darf das Modell nutzen.
        AlleKonten = abschnitt.GetValue("AlleKonten", false);

        // Ohne Freigabeliste (und ohne „AlleKonten“) bleibt die Funktion aus – im Zweifel lieber gesperrt.
        Eingerichtet = abschnitt.GetValue("Aktiv", false)
            && BaseUrl.Length > 0
            && (AlleKonten || _benutzer.Count > 0);

        if (Eingerichtet)
            protokoll.LogInformation("Eigenes Sprachmodell aktiv: {Url}, freigeschaltet für {Freigabe}.",
                BaseUrl, AlleKonten ? "alle Konten" : _benutzer.Count + " Konto/Konten");
    }

    /// <summary>true, wenn jedes angemeldete Konto das eigene Modell nutzen darf.</summary>
    public bool AlleKonten { get; }

    /// <summary>true, wenn der Server ein eigenes Modell anbietet.</summary>
    public bool Eingerichtet { get; }

    /// <summary>Basis-URL des eigenen Modells, z. B. http://127.0.0.1:8080/v1.</summary>
    public string BaseUrl { get; }

    /// <summary>Vorschlag für das Modellfeld (leer = frei lassen).</summary>
    public string StandardModell { get; }

    /// <summary>Gehört dieser Anbieter zum eigenen Modell?</summary>
    public static bool IstLokal(string? anbieter)
        => string.Equals(anbieter, Kennung, StringComparison.Ordinal);

    /// <summary>Darf dieses Konto das eigene Modell benutzen?</summary>
    public bool DarfNutzen(string? benutzername)
        => Eingerichtet && !string.IsNullOrEmpty(benutzername)
            && (AlleKonten || _benutzer.Contains(benutzername));

    /// <summary>
    /// Der Schlüssel des eigenen Modells. Wird bei jedem Zugriff frisch gelesen,
    /// damit ein neu erzeugter Schlüssel ohne Neustart der WebApp wirkt.
    /// </summary>
    public string ApiKey
    {
        get
        {
            if (_schluesselDatei is null)
                return _schluessel;
            try
            {
                return File.ReadAllText(_schluesselDatei).Trim();
            }
            catch (Exception ex)
            {
                _protokoll.LogWarning(ex, "Schlüsseldatei {Datei} nicht lesbar.", _schluesselDatei);
                return _schluessel;
            }
        }
    }

    /// <summary>
    /// Liefert die Zugangsdaten für ein Profil. Bei fremden Anbietern bleibt alles
    /// wie hinterlegt; beim eigenen Modell kommen Adresse und Schlüssel vom Server.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// Wenn das Profil auf das eigene Modell zeigt, das Konto dafür aber nicht
    /// freigeschaltet ist.
    /// </exception>
    public KiZugang Zugang(ApiProfil profil, string? benutzername, string? ersatzSchluessel = null)
    {
        if (!IstLokal(profil.Anbieter))
        {
            var schluessel = !string.IsNullOrWhiteSpace(profil.ApiKey)
                ? profil.ApiKey
                : ersatzSchluessel ?? "";
            return new KiZugang(profil.Anbieter, profil.BaseUrl, schluessel);
        }

        if (!DarfNutzen(benutzername))
            throw new InvalidOperationException(
                "Das eigene Sprachmodell ist für dieses Konto nicht freigeschaltet.");

        return new KiZugang(Kennung, BaseUrl, ApiKey);
    }
}
