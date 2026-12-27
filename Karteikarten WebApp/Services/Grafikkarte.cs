using System.Text.Json;

namespace Karteikarten_WebApp.Services;

/// <summary>
/// „Was macht die Grafikkarte gerade?“ – eine Auskunft für alle KI-Reiter.
///
/// Der Server hat genau eine Radeon VII mit 16 GB. Darauf passt entweder das Sprachmodell
/// (LibreChat, KI-Karteikarten, Notiz-KI), die Musikerzeugung oder das Live KI Training – nie zwei davon. Die
/// Spurtrennung rechnet dagegen nur auf dem Prozessor und steht niemandem im Weg.
/// Damit sich niemand wundert, warum ein Chat gerade wartet, zeigt jeder KI-Reiter ein
/// Band mit dem aktuellen Grund.
///
/// Woher die Angaben kommen:
///  * grafikkarte.json im Datenordner von ACE-Step – schreibt deploy/acestep/musiklauf.sh,
///    solange es die Karte hat (und löscht sie am Ende, auch bei Abbruch).
///  * wechsel.json im Zustandsordner des Modellwechsels – schreibt deploy/server/modellwechsel.py.
///  * die laufenden Aufträge der Musikerzeugung und der Spurtrennung aus dem Arbeitsspeicher.
/// </summary>
public sealed class Grafikkarte(IConfiguration einstellungen, Musik.MusikAuftraege musik,
    Stems.StemAuftraege stems)
{
    /// <param name="Zustand">frei, musik, uebergabe, wechsel oder sprachmodell.</param>
    /// <param name="Prozent">Fortschritt der Musikerzeugung, oder -1.</param>
    /// <param name="VramText">Fertiger Satz zum Anzeigen, oder leer, wenn der Treiber schweigt.</param>
    /// <param name="VramProzent">Anteil des belegten Grafikspeichers, oder -1.</param>
    public sealed record Stand(string Zustand, string Symbol, string Titel, string Text,
        int Prozent, bool Spurtrennung, long? VramMib, long? VramGesamtMib,
        string VramText, int VramProzent);

    private static readonly Dictionary<string, string> Sprachmodelle = new()
    {
        ["qwen35b"] = "Qwen 3.5 35B",
        ["devstral24b"] = "Devstral Small 2 24B",
        ["gptoss120b"] = "gpt-oss-120b",
        ["gemma26b"] = "Gemma 4 26B",
    };

    private readonly string _musikStand = Path.Combine(
        einstellungen.GetSection("Musik")["Daten"]
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "acestep"),
        "grafikkarte.json");

    private readonly string _wechselStand = Path.Combine(
        Environment.GetEnvironmentVariable("BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "modellwechsel"),
        "wechsel.json");

    public Stand Jetzt()
    {
        var trennung = stems.IrgendwoLaeuft;
        var lauf = musik.Laufend;
        var musikStand = Lesen(_musikStand);

        // 1. Die Musikerzeugung hat die Karte (oder gibt sie gerade ab).
        if (musikStand is not null || lauf is not null)
        {
            var zustand = musikStand?["zustand"]?.GetValue<string>() ?? "musik";
            var prozent = lauf?.Prozent ?? -1;
            var text = zustand switch
            {
                "uebergabe" => "Das Sprachmodell wird entladen, damit Platz für die Musik ist.",
                "rueckgabe" => "Die Musik ist fertig, das Sprachmodell wird wieder geladen.",
                _ => lauf is null
                    ? "Es wird Musik erzeugt."
                    : $"Es wird Musik erzeugt ({lauf.Schritt.TrimEnd('…', ' ')})."
            };
            return Neu(zustand == "musik" ? "musik" : "uebergabe", "🎼",
                zustand == "musik" ? "Musik wird erzeugt" : "Die Karte wird übergeben",
                text + " Chats und KI-Karteikarten müssen so lange warten.", prozent, trennung);
        }

        // 2. Das Live KI Training hat die Karte (Services/Boerse/KiTraining.cs).
        if (Boerse.KiTraining.Karte() is { } ki)
            return ki is "training"
                ? Neu("musik", "📈", "Live KI Training läuft",
                    "Eine KI lernt aus Aktienkursen. Das Sprachmodell ist so lange entladen; Chats und KI-Karteikarten gehen wieder, "
                    + "sobald das Training im Börsenspiel pausiert wird.", -1, trennung)
                : Neu("uebergabe", "📈", "Die Karte wird übergeben", ki == "rueckgabe"
                    ? "Das Live KI Training macht Pause, das Sprachmodell wird wieder geladen."
                    : "Das Sprachmodell wird für das Live KI Training entladen.", -1, trennung);

        // 3. Ein Modellwechsel läuft.
        var wechsel = Lesen(_wechselStand);
        var phase = wechsel?["phase"]?.GetValue<string>();
        if (wechsel is not null && phase is not ("bereit" or "erfolgreich"))
            return Neu("wechsel", "🔄", "Das Sprachmodell wird gewechselt",
                "Ein anderes Sprachmodell wird geladen. Das dauert ein paar Minuten.", -1, trennung);

        // 4. Ein Sprachmodell ist geladen – der Normalfall.
        var kurz = wechsel?["aktiv"]?.GetValue<string>();
        if (kurz is not null)
            return Neu("sprachmodell", "🧠", "Sprachmodell geladen",
                $"Auf der Karte liegt {Sprachmodelle.GetValueOrDefault(kurz, kurz)}. "
                + "Musik erzeugen heißt: dieses Modell wird kurz entladen.", -1, trennung);

        return Neu("frei", "💤", "Grafikkarte frei",
            "Gerade rechnet niemand auf der Karte.", -1, trennung);
    }

    private Stand Neu(string zustand, string symbol, string titel, string text, int prozent, bool trennung)
    {
        if (trennung)
            text += " Die Rhythmus-Separierung läuft nebenher weiter – sie rechnet nur auf dem Prozessor.";
        var (belegt, gesamt) = Vram();
        var (vramText, vramProzent) = VramSatz(zustand, belegt, gesamt);
        return new Stand(zustand, symbol, titel, text, prozent, trennung, belegt, gesamt,
            vramText, vramProzent);
    }

    /// <summary>
    /// Der Satz unter dem Band. In Gigabyte statt MiB, mit freiem Rest und Anteil, und mit dem
    /// Hinweis, wer den Speicher gerade hält – „12,0 von 16,0 GB belegt“ allein lässt sonst
    /// jeden rätseln, warum die Karte im Leerlauf drei Viertel voll ist (es ist das
    /// Sprachmodell, das dort dauerhaft liegt).
    /// </summary>
    private static (string Text, int Prozent) VramSatz(string zustand, long? belegtMib, long? gesamtMib)
    {
        if (belegtMib is not { } belegt || gesamtMib is not { } gesamt || gesamt <= 0)
            return ("", -1);
        var de = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        var anteil = (int)Math.Round(belegt * 100.0 / gesamt);
        var wer = zustand switch
        {
            "musik" when Boerse.KiTraining.Karte() is null => " – davon hat die Musikerzeugung das meiste",
            "uebergabe" => " – die Karte wird gerade geräumt",
            "sprachmodell" => " – davon hält das Sprachmodell das meiste",
            _ => ""
        };
        var text = $"Grafikspeicher: {(belegt / 1024.0).ToString("N1", de)} von "
                   + $"{(gesamt / 1024.0).ToString("N1", de)} GB belegt ({anteil} %), "
                   + $"{((gesamt - belegt) / 1024.0).ToString("N1", de)} GB frei{wer}.";
        return (text, Math.Clamp(anteil, 0, 100));
    }

    private static System.Text.Json.Nodes.JsonObject? Lesen(string pfad)
    {
        try
        {
            if (!File.Exists(pfad))
                return null;
            return System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(pfad))?.AsObject();
        }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException
                                           or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Belegter und gesamter Grafikspeicher in MiB, direkt vom Treiber. Rein zur Anzeige:
    /// misslingt es, bleibt die Zahl einfach weg.
    /// </summary>
    private static (long? Belegt, long? Gesamt) Vram()
    {
        try
        {
            foreach (var karte in Directory.EnumerateDirectories("/sys/class/drm", "card*"))
            {
                var gesamt = Path.Combine(karte, "device", "mem_info_vram_total");
                var belegt = Path.Combine(karte, "device", "mem_info_vram_used");
                if (!File.Exists(gesamt) || !File.Exists(belegt))
                    continue;
                if (long.TryParse(File.ReadAllText(gesamt).Trim(), out var g)
                    && long.TryParse(File.ReadAllText(belegt).Trim(), out var b))
                    return (b / 1024 / 1024, g / 1024 / 1024);
            }
        }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException)
        {
            // Dann eben ohne Zahl.
        }
        return (null, null);
    }
}
