using System.Net.Http.Headers;
using System.Diagnostics;
using System.Text.Json;

namespace Karteikarten_WebApp.Services;

public sealed class ModellwechselException(string nachricht, Exception? inner = null)
    : InvalidOperationException(nachricht, inner);

public static class ModellBetrieb
{
    private static readonly SemaphoreSlim Aufnahme = new(1, 1);
    private static readonly string Ordner =
        Environment.GetEnvironmentVariable("BLUEPRINTHUB_MODEL_SWITCH_STATE_DIR")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".local", "share", "blueprinthub", "modellwechsel");
    private static readonly bool Automatisch =
        Environment.GetEnvironmentVariable("BLUEPRINTHUB_AUTO_MODEL_SWITCH") == "1";

    public static async Task AnfordernAsync(HttpMessageInvoker client, string baseUrl,
        string apiKey, string modell, CancellationToken abbruch = default)
    {
        var ziel = modell switch
        {
            // Kurznamen wie in deploy/server/modellwechsel.py (MODELS); es ist immer genau eines geladen.
            "unsloth/Qwen3.5-35B-A3B-GGUF:Q6_K" => "qwen35b",
            "unsloth/Devstral-Small-2-24B-Instruct-2512-GGUF:Q4_K_M" => "devstral24b",
            "ggml-org/gpt-oss-120b-GGUF:MXFP4" => "gptoss120b",
            "unsloth/gemma-4-26B-A4B-it-GGUF:UD-Q3_K_XL" => "gemma26b",
            // Die drei Grossen von der neuen M.2. Zwei davon sind groesser als der
            // Arbeitsspeicher und werden beim Rechnen von der SSD nachgeladen – ein Wechsel
            // dorthin dauert entsprechend lange (siehe "ladefrist" in modellwechsel.py).
            "unsloth/Qwen3-235B-A22B-Instruct-2507-GGUF:UD-Q3_K_XL" => "qwen235b",
            "unsloth/Kimi-K2-Thinking-GGUF:UD-Q2_K_XL" => "kimi1t",
            "unsloth/Qwen3.8-2.4T-A95B-GGUF:UD-Q1_0" => "qwen38",
            _ => null
        };
        if (!Automatisch || ziel is null)
        {
            return;
        }
        await StatusPruefenAsync(abbruch);
        if (await IstGeladenAsync(client, baseUrl, apiKey, modell, abbruch))
        {
            return;
        }
        abbruch.ThrowIfCancellationRequested();
        var manager = Environment.GetEnvironmentVariable("BLUEPRINTHUB_MODEL_MANAGER_SCRIPT")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "KI-Ordner", "Karteikarten App", "deploy", "server", "modellwechsel.py");
        if (!File.Exists(manager))
        {
            throw new ModellwechselException("Der automatische Modellwechsel ist nicht installiert.");
        }
        var start = new ProcessStartInfo("python3")
        {
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(manager)
        };
        start.ArgumentList.Add(manager);
        start.ArgumentList.Add("wechsel");
        start.ArgumentList.Add(ziel);
        using var prozess = Process.Start(start)
            ?? throw new ModellwechselException("Der Modellwechsel konnte nicht gestartet werden.");
        // Ein begonnener Wechsel muss auch nach einem Browser-Abbruch konsistent fertig werden.
        await prozess.WaitForExitAsync();
        if (prozess.ExitCode != 0)
        {
            throw new ModellwechselException(
                "Der Modellwechsel wurde verweigert oder ist fehlgeschlagen. "
                + "Laufende Chats zuerst beenden und danach erneut versuchen.");
        }
        if (!await IstGeladenAsync(client, baseUrl, apiKey, modell, abbruch))
        {
            throw new ModellwechselException("Der Modellwechsel meldet nicht das angeforderte Modell.");
        }
    }

    public static async Task<IDisposable> FreigabeAsync(CancellationToken abbruch = default)
    {
        await StatusPruefenAsync(abbruch);
        await Aufnahme.WaitAsync(abbruch);
        FileStream? sperre = null;
        try
        {
            await StatusPruefenAsync(abbruch);
            if (!OperatingSystem.IsLinux())
            {
                throw new ModellwechselException("Die lokale Modellwechsel-Sperre benoetigt Linux.");
            }
            Directory.CreateDirectory(Ordner, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            sperre = new FileStream(Path.Combine(Ordner, "intake.lock"), FileMode.OpenOrCreate,
                FileAccess.ReadWrite, FileShare.ReadWrite);
            // POSIX-Bytebereichssperre: der Python-Modellmanager verwendet fcntl.lockf.
            sperre.Lock(0, 1);
            await StatusPruefenAsync(abbruch);
            return new Freigabe(sperre);
        }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException or JsonException)
        {
            sperre?.Dispose();
            Aufnahme.Release();
            throw new ModellwechselException(
                "Der Modellwechsel laeuft oder seine Sperre ist nicht verfuegbar. Spaeter erneut versuchen.", fehler);
        }
        catch
        {
            sperre?.Dispose();
            Aufnahme.Release();
            throw;
        }
    }

    private static async Task StatusPruefenAsync(CancellationToken abbruch)
    {
        // Entweder Sprachmodell oder Live KI Training: sofort sagen, woran es liegt, statt auf die Karte zu warten.
        if (Boerse.KiTraining.Karte() is not null)
        {
            throw new ModellwechselException("Die Grafikkarte rechnet gerade für das Live KI Training. "
                + "Das Sprachmodell ist wieder da, sobald das Training pausiert wird.");
        }
        string text;
        try
        {
            text = await File.ReadAllTextAsync(Path.Combine(Ordner, "wechsel.json"), abbruch);
        }
        catch (FileNotFoundException)
        {
            return;
        }
        catch (DirectoryNotFoundException)
        {
            return;
        }
        catch (Exception fehler) when (fehler is IOException or UnauthorizedAccessException)
        {
            throw new ModellwechselException("Der Steuerstatus des Modellwechsels ist nicht lesbar.", fehler);
        }
        try
        {
            using var daten = JsonDocument.Parse(text);
            if (daten.RootElement.ValueKind != JsonValueKind.Object
                || !daten.RootElement.TryGetProperty("phase", out var phase)
                || phase.ValueKind != JsonValueKind.String
                || phase.GetString() is not ("bereit" or "erfolgreich"))
            {
                throw new ModellwechselException("Das lokale Modell wird gerade gewechselt. Danach erneut versuchen.");
            }
        }
        catch (JsonException fehler)
        {
            throw new ModellwechselException("Der Steuerstatus des Modellwechsels ist ungueltig.", fehler);
        }
    }

    public static async Task<bool> IstGeladenAsync(HttpMessageInvoker client, string baseUrl,
        string apiKey, string modell, CancellationToken abbruch = default)
    {
        using var zeitlimit = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        zeitlimit.CancelAfter(TimeSpan.FromSeconds(10));
        using var anfrage = new HttpRequestMessage(HttpMethod.Get, baseUrl.TrimEnd('/') + "/models");
        anfrage.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        using var antwort = await client.SendAsync(anfrage, zeitlimit.Token);
        antwort.EnsureSuccessStatusCode();
        using var strom = await antwort.Content.ReadAsStreamAsync(zeitlimit.Token);
        using var daten = await JsonDocument.ParseAsync(strom, cancellationToken: zeitlimit.Token);
        if (daten.RootElement.ValueKind != JsonValueKind.Object
            || !daten.RootElement.TryGetProperty("data", out var liste) || liste.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Modellserver liefert keine gueltige Modellliste.");
        }
        var modelle = new HashSet<string>(StringComparer.Ordinal);
        foreach (var eintrag in liste.EnumerateArray())
        {
            if (eintrag.ValueKind != JsonValueKind.Object
                || !eintrag.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String)
            {
                throw new JsonException("Modellserver liefert eine ungueltige Modell-ID.");
            }
            var name = id.GetString();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new JsonException("Modellserver liefert eine leere Modell-ID.");
            }
            modelle.Add(name);
        }
        if (modelle.Count == 0)
        {
            throw new JsonException("Modellserver hat noch kein Modell geladen.");
        }
        return modelle.Contains(modell);
    }

    private sealed class Freigabe(FileStream sperre) : IDisposable
    {
        private int _beendet;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _beendet, 1) != 0)
            {
                return;
            }
            sperre.Dispose();
            Aufnahme.Release();
        }
    }
}
