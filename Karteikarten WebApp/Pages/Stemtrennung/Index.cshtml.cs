using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Karteikarten_WebApp.Pages.Stemtrennung;

/// <summary>
/// Anleitung: einen Song am eigenen Rechner in einzelne Spuren (Stems) zerlegen – wahlweise mit
/// BS-Roformer (Gesang/Instrumental) oder einem der vier Demucs-Modelle (bis zu sechs Spuren).
/// Die Seite rechnet nichts; sie beschreibt audio-separator auf dem eigenen Linux-Rechner
/// (CachyOS/Arch mit fish). Alle Befehle stehen als Text in diesem Model, damit im Razor-Markup
/// kein Zeichen umgeschrieben werden muss. Die Modellauswahl bedient wwwroot/js/stemtrennung.js.
/// </summary>
public class IndexModel : PageModel
{
    /// <summary>Ein wählbares Modell: Dateiname für --model_filename und die Spuren, die herauskommen.</summary>
    /// <param name="Datei">Dateiname, wie audio-separator ihn erwartet.</param>
    /// <param name="Slug">Kurzkennung für Dateinamen (Schreibtisch-Symbol).</param>
    /// <param name="Kurz">Name in der Auswahl.</param>
    /// <param name="Knapp">Kurzname für Dateinamen und das Schreibtisch-Symbol.</param>
    /// <param name="Spuren">Spuren in der Ausgabe; in Klammern der englische Name im Dateinamen.</param>
    /// <param name="Hinweis">Wofür das Modell taugt.</param>
    /// <param name="Dauer">Grobe Rechenzeit je Song auf der CPU.</param>
    public record Modell(string Datei, string Slug, string Kurz, string Knapp, string[] Spuren, string Hinweis, string Dauer);

    /// <summary>Die Auswahl auf der Seite. Das erste Modell ist voreingestellt.</summary>
    public static readonly Modell[] Modelle =
    [
        new("model_bs_roformer_ep_317_sdr_12.9755.ckpt", "roformer", "BS-Roformer – Gesang + Instrumental",
            "BS-Roformer",
            ["Gesang (Vocals)", "Instrumental (Instrumental)"],
            "Trennt nur Gesang und Rest, das aber sehr sauber. Richtig, wenn du ein Playback oder eine reine Gesangsspur brauchst.",
            "einige Minuten je Song"),
        new("htdemucs_ft.yaml", "htdemucs-ft", "Demucs 4 feingetunt – beste Qualität",
            "Demucs 4 ft",
            ["Gesang (Vocals)", "Schlagzeug (Drums)", "Bass (Bass)", "Rest (Other)"],
            "Beste Qualität der vier Demucs-Modelle. Es sind vier Modelle hintereinander, deshalb rechnet es etwa viermal so lange wie das normale Demucs 4.",
            "etwa viermal so lange wie Demucs 4"),
        new("htdemucs.yaml", "htdemucs", "Demucs 4 Standard – schneller",
            "Demucs 4",
            ["Gesang (Vocals)", "Schlagzeug (Drums)", "Bass (Bass)", "Rest (Other)"],
            "Dieselben vier Spuren wie das feingetunte Modell, nur schneller und etwas gröber. Gut zum Ausprobieren.",
            "einige Minuten je Song"),
        new("htdemucs_6s.yaml", "htdemucs-6s", "Demucs 4 mit sechs Spuren",
            "Demucs 6 Spuren",
            ["Gesang (Vocals)", "Schlagzeug (Drums)", "Bass (Bass)", "Gitarre (Guitar)", "Klavier (Piano)", "Rest (Other)"],
            "Sechs Spuren statt vier. Gitarre und besonders Klavier gelingen deutlich weniger zuverlässig als die vier Hauptspuren – zum Mitüben reicht es meist, für eine Veröffentlichung oft nicht.",
            "einige Minuten je Song"),
        new("hdemucs_mmi.yaml", "hdemucs-mmi", "Demucs 3 (MMI) – älter",
            "Demucs 3 MMI",
            ["Gesang (Vocals)", "Schlagzeug (Drums)", "Bass (Bass)", "Rest (Other)"],
            "Das ältere Hybrid-Demucs, auf einem größeren Datensatz trainiert. Beim Bass gelegentlich angenehmer als Demucs 4 – zum Vergleichen gedacht.",
            "einige Minuten je Song")
    ];

    /// <summary>Schritt 1: die beiden Ordner auf dem Schreibtisch.</summary>
    public const string Ordner = """
        set D (xdg-user-dir DESKTOP)
        mkdir -p $D/Stems-rein $D/Stems-raus
        """;

    /// <summary>Schritt 2: uv, ffmpeg und audio-separator in eigener Python-Umgebung.</summary>
    public const string Installieren = """
        sudo pacman -S --needed uv ffmpeg
        uv venv --python 3.12 --clear ~/stems
        uv pip install --python ~/stems/bin/python "audio-separator[cpu]"
        """;

    /// <summary>Schritt 2: fehlendes Modul audioread direkt nachinstallieren.</summary>
    public const string Audioread = """
        uv pip install --python ~/stems/bin/python audioread
        """;

    /// <summary>
    /// Schritt 3: das Startskript in einem Durchgang anlegen. Es nimmt den Modellnamen als
    /// ersten Aufrufwert; ohne Angabe nimmt es BS-Roformer.
    /// </summary>
    public const string Skript = """
        mkdir -p ~/bin
        printf '%s\n' '#!/bin/bash' \
        'D="$(xdg-user-dir DESKTOP)"' \
        'M="${1:-model_bs_roformer_ep_317_sdr_12.9755.ckpt}"' \
        'mkdir -p "$D/Stems-rein" "$D/Stems-raus"' \
        'shopt -s nullglob nocaseglob' \
        'DATEIEN=("$D"/Stems-rein/*.{wav,mp3,flac,m4a,ogg})' \
        'if [ ${#DATEIEN[@]} -eq 0 ]; then' \
        '  echo "Keine Dateien in $D/Stems-rein"' \
        '  read -p "Enter zum Schliessen"; exit 1' \
        'fi' \
        'for f in "${DATEIEN[@]}"; do' \
        '  echo "=== $(basename "$f") mit $M ==="' \
        '  ~/stems/bin/audio-separator "$f" --model_filename "$M" --output_dir "$D/Stems-raus"' \
        'done' \
        'echo "Fertig. Ergebnisse in $D/Stems-raus"' \
        'read -p "Enter zum Schliessen"' > ~/bin/stems-trennen.sh
        chmod +x ~/bin/stems-trennen.sh
        """;

    /// <summary>Vorlage für den Startbefehl; {DATEI} wird von stemtrennung.js ersetzt.</summary>
    public const string StartenVorlage = "~/bin/stems-trennen.sh {DATEI}";

    /// <summary>Vorlage für das Schreibtisch-Symbol; {DATEI}, {KURZ} und {SLUG} ersetzt stemtrennung.js.</summary>
    public const string SymbolVorlage = """
        set D (xdg-user-dir DESKTOP)
        printf '%s\n' '[Desktop Entry]' 'Type=Application' 'Name=Stems trennen ({KURZ})' \
        "Exec=$HOME/bin/stems-trennen.sh {DATEI}" 'Icon=audio-x-generic' 'Terminal=true' \
        > $D/stems-trennen-{SLUG}.desktop
        chmod +x $D/stems-trennen-{SLUG}.desktop
        """;

    /// <summary>Welche Modelle die eigene Fassung von audio-separator wirklich kennt.</summary>
    public const string ModelleListen = """
        ~/stems/bin/audio-separator --list_models | grep -i -e demucs -e roformer
        """;

    /// <summary>Welche Demucs-Schalter die eigene Fassung kennt.</summary>
    public const string DemucsHilfe = """
        ~/stems/bin/audio-separator --help | grep -i -e demucs -e single_stem -e output_format
        """;

    /// <summary>Nur eine einzige Spur erzeugen (spart Zeit und Platz).</summary>
    public const string EinzelneSpur = """
        ~/stems/bin/audio-separator (xdg-user-dir DESKTOP)/Stems-rein/song.mp3 \
          --model_filename htdemucs_ft.yaml --single_stem Vocals \
          --output_dir (xdg-user-dir DESKTOP)/Stems-raus
        """;

    /// <summary>Ausgabeformat von FLAC auf WAV umstellen (nur einmal ausführen).</summary>
    public const string FormatWav = """
        sed -i 's|--output_dir|--output_format WAV --output_dir|' ~/bin/stems-trennen.sh
        """;

    /// <summary>Fehler „No module named …“: alle bekannten Nachzügler auf einmal.</summary>
    public const string FehlerModule = """
        uv pip install --python ~/stems/bin/python audioread librosa soundfile onnxruntime
        """;

    /// <summary>Fehler: Skript startet gar nicht.</summary>
    public const string FehlerRecht = """
        chmod +x ~/bin/stems-trennen.sh
        bash ~/bin/stems-trennen.sh
        """;

    /// <summary>Fehler: Dateien werden nicht gefunden.</summary>
    public const string FehlerOrdner = """
        ls -la (xdg-user-dir DESKTOP)/Stems-rein
        """;

    /// <summary>Schritt 0: Reste früherer Versuche entfernen (nur bei Neuanlauf nötig).</summary>
    public const string Aufraeumen = """
        rm -rf ~/stems ~/bin/stems-trennen.sh
        rm -f (xdg-user-dir DESKTOP)/stems-trennen*.desktop
        rm -rf ~/.cache/audio-separator ~/.cache/uv
        """;

    /// <summary>Schritt 0: Reste des früher benutzten Demucs-Pakets.</summary>
    public const string AufraeumenDemucs = """
        rm -rf ~/stems-out ~/.cache/torch/hub/checkpoints
        """;
}
