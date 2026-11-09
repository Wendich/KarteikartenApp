using Karteikarten_WebApp.Models;
using Karteikarten_WebApp.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Prüft die Absicherung des selbst gehosteten Sprachmodells („Zuhause gehostet“).
///
/// Der Anbieter ist der einzige, der auf eine Adresse im eigenen Netz zeigen darf.
/// Deshalb muss sichergestellt sein, dass er nur für ausdrücklich genannte Konten
/// arbeitet und seine Adresse ausschließlich aus der Serverkonfiguration nimmt.
/// </summary>
internal static class LokaleKiRegression
{
    public static void Ausfuehren()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("Eigenes Modell bleibt ohne Konfiguration abgeschaltet", OhneKonfigurationAus),
            ("Leere Benutzerliste schaltet das eigene Modell nicht frei", OhneBenutzerAus),
            ("Benutzernamen werden mit Gross-/Kleinschreibung verglichen", NamenSindExakt),
            ("Fremdes Konto bekommt keinen Zugang zum eigenen Modell", FremdesKontoAbgewiesen),
            ("Adresse und Schluessel kommen beim eigenen Modell vom Server", ServerBestimmtZugang),
            ("Schluesseldatei wird bei jedem Zugriff neu gelesen", SchluesselAusDatei),
            ("Fremde Anbieter behalten Adresse und Schluessel aus dem Profil", FremdeAnbieterUnberuehrt),
        };

        foreach (var (name, test) in tests)
        {
            test();
            Console.WriteLine($"OK: {name}");
        }
    }

    private static void Pruefe(bool bedingung, string text)
    {
        if (!bedingung) throw new InvalidOperationException(text);
    }

    private static LokaleKi Bauen(params (string Schluessel, string Wert)[] werte)
    {
        var konfiguration = new ConfigurationBuilder()
            .AddInMemoryCollection(werte.Select(w =>
                new KeyValuePair<string, string?>(w.Schluessel, w.Wert)))
            .Build();
        return new LokaleKi(konfiguration, NullLogger<LokaleKi>.Instance);
    }

    private static LokaleKi Standard(params string[] benutzer)
    {
        var werte = new List<(string, string)>
        {
            ("LokaleKi:Aktiv", "true"),
            ("LokaleKi:BaseUrl", "http://127.0.0.1:8080/v1"),
            ("LokaleKi:Modell", "testmodell"),
            ("LokaleKi:Schluessel", "serverschluessel")
        };
        for (var i = 0; i < benutzer.Length; i++)
            werte.Add(($"LokaleKi:Benutzer:{i}", benutzer[i]));
        return Bauen(werte.ToArray());
    }

    private static ApiProfil LokalesProfil() => new()
    {
        Anbieter = "lokal",
        BaseUrl = "http://169.254.169.254/latest/meta-data",
        ApiKey = "gefaelscht"
    };

    private static void OhneKonfigurationAus()
    {
        var ki = Bauen();
        Pruefe(!ki.Eingerichtet, "Ohne Konfiguration darf das eigene Modell nicht als eingerichtet gelten.");
        Pruefe(!ki.DarfNutzen("Confiusedhussler"), "Ohne Konfiguration darf niemand Zugang bekommen.");
    }

    private static void OhneBenutzerAus()
    {
        // Aktiv und erreichbar, aber ohne Freigabeliste: im Zweifel gesperrt.
        var ki = Standard();
        Pruefe(!ki.Eingerichtet, "Ohne Benutzerliste muss das eigene Modell gesperrt bleiben.");
        Pruefe(!ki.DarfNutzen("Confiusedhussler"), "Ohne Benutzerliste darf niemand Zugang bekommen.");
    }

    private static void NamenSindExakt()
    {
        // In der Datenbank sind "adm" und "ADM" zwei verschiedene Konten.
        var ki = Standard("ADM");
        Pruefe(ki.DarfNutzen("ADM"), "Das freigeschaltete Konto muss Zugang haben.");
        Pruefe(!ki.DarfNutzen("adm"), "Ein gleich geschriebenes Konto in anderer Schreibweise ist ein anderes Konto.");
        Pruefe(!ki.DarfNutzen("Adm"), "Gemischte Schreibweise darf nicht durchrutschen.");
    }

    private static void FremdesKontoAbgewiesen()
    {
        var ki = Standard("Confiusedhussler", "ADM");
        Pruefe(!ki.DarfNutzen("Chris112"), "Ein nicht genanntes Konto darf das eigene Modell nicht benutzen.");
        Pruefe(!ki.DarfNutzen(null), "Ohne Anmeldung gibt es keinen Zugang.");
        Pruefe(!ki.DarfNutzen(""), "Ein leerer Name darf nicht als Treffer gelten.");

        var abgewiesen = false;
        try
        {
            ki.Zugang(LokalesProfil(), "Chris112");
        }
        catch (InvalidOperationException)
        {
            abgewiesen = true;
        }
        Pruefe(abgewiesen, "Ein gespeichertes Profil darf die Freischaltung nicht umgehen.");
    }

    private static void ServerBestimmtZugang()
    {
        var ki = Standard("Confiusedhussler");
        var zugang = ki.Zugang(LokalesProfil(), "Confiusedhussler");

        Pruefe(zugang.BaseUrl == "http://127.0.0.1:8080/v1",
            "Die Adresse muss aus der Konfiguration stammen, nicht aus dem Profil.");
        Pruefe(zugang.ApiKey == "serverschluessel",
            "Der Schluessel muss aus der Konfiguration stammen, nicht aus dem Profil.");
        Pruefe(zugang.Anbieter == "lokal", "Der Anbieter muss erhalten bleiben.");
    }

    private static void SchluesselAusDatei()
    {
        var datei = Path.Combine(Path.GetTempPath(), $"lokale-ki-test-{Guid.NewGuid():N}.key");
        try
        {
            File.WriteAllText(datei, "ersterschluessel\n");
            var ki = Bauen(
                ("LokaleKi:Aktiv", "true"),
                ("LokaleKi:BaseUrl", "http://127.0.0.1:8080/v1"),
                ("LokaleKi:SchluesselDatei", datei),
                ("LokaleKi:Benutzer:0", "Confiusedhussler"));

            Pruefe(ki.ApiKey == "ersterschluessel", "Der Schluessel muss aus der Datei gelesen werden.");

            // Ein neuer Schluessel muss ohne Neustart der WebApp wirken.
            File.WriteAllText(datei, "zweiterschluessel\n");
            Pruefe(ki.ApiKey == "zweiterschluessel", "Ein geaenderter Schluessel muss sofort wirken.");

            File.Delete(datei);
            Pruefe(ki.ApiKey == "", "Eine fehlende Datei darf die App nicht zum Absturz bringen.");
        }
        finally
        {
            if (File.Exists(datei)) File.Delete(datei);
        }
    }

    private static void FremdeAnbieterUnberuehrt()
    {
        var ki = Standard("Confiusedhussler");
        var profil = new ApiProfil
        {
            Anbieter = "anthropic",
            BaseUrl = "https://api.anthropic.com/v1",
            ApiKey = "sk-profil"
        };

        var zugang = ki.Zugang(profil, "Confiusedhussler");
        Pruefe(zugang.BaseUrl == "https://api.anthropic.com/v1", "Fremde Adresse muss erhalten bleiben.");
        Pruefe(zugang.ApiKey == "sk-profil", "Der Schluessel aus dem Profil muss erhalten bleiben.");

        // Ohne Schluessel im Profil greift der nur im Browser gespeicherte.
        profil.ApiKey = "";
        var ausBrowser = ki.Zugang(profil, "Confiusedhussler", "sk-browser");
        Pruefe(ausBrowser.ApiKey == "sk-browser", "Der Browser-Schluessel muss einspringen.");

        // Auch ein nicht freigeschaltetes Konto darf fremde Anbieter weiter nutzen.
        var fremd = ki.Zugang(profil, "Chris112", "sk-browser");
        Pruefe(fremd.ApiKey == "sk-browser", "Fremde Anbieter brauchen keine Freischaltung.");
    }
}
