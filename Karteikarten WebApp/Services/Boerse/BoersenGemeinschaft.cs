using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Karteikarten_WebApp.Data;
using Microsoft.EntityFrameworkCore;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>Ein Mitglied einer Börsen-Gruppe. Gewertet wird ab <see cref="Beigetreten"/> (Gruppen-Wertung „seit Beitritt“).</summary>
public sealed class BoersenMitglied
{
    public string Nutzer { get; set; } = "";
    public double Beigetreten { get; set; }
}

/// <summary>Börsen-Gruppe (Wettbewerb unter Freunden). Gespeichert als JSON in der Tabelle „BoersenGruppen“.</summary>
public sealed class BoersenGruppe
{
    public string Id { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Beschreibung { get; set; } = "";
    public string Besitzer { get; set; } = "";
    public double Erstellt { get; set; }
    /// <summary>Optionales Ende: danach wird mit dem Stand zum Ende gewertet.</summary>
    public double? Ende { get; set; }
    /// <summary>Neue Mitglieder dürfen beitreten (auch nachträglich).</summary>
    public bool Offen { get; set; } = true;
    /// <summary>In der Liste „Offene Gruppen“ für alle sichtbar (sonst nur mit Code).</summary>
    public bool Auffindbar { get; set; }
    /// <summary>„beitritt“ = Rendite seit Beitritt (fair für Nachzügler), „gesamt“ = Rendite seit Spielbeginn.</summary>
    public string Wertung { get; set; } = "beitritt";
    public List<BoersenMitglied> Mitglieder { get; set; } = [];
}

/// <summary>Öffentliche Rangliste (freiwillig) und Gruppen mit eigener Wertung.</summary>
public sealed class BoersenGemeinschaft(IServiceScopeFactory scopes, BoersenSpiel spiel)
{
    public const int MaxMitglieder = 200;
    public const int MaxEigeneGruppen = 10;
    public const int MaxGruppenProNutzer = 30;
    private const int NameMax = 40;
    private const int BeschreibungMax = 300;
    private const string CodeZeichen = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";   // ohne 0/O, 1/I

    private readonly ConcurrentDictionary<string, BoersenGruppe> _gruppen = new();
    private readonly SemaphoreSlim _sperre = new(1, 1);
    private bool _geladen;
    private (double Ts, long Stand, List<BoersenSpiel.SpielerDaten> Liste)? _spieler;

    // ───────────────────────────── Speicher ─────────────────────────────

    private async Task LadenAsync()
    {
        if (_geladen) return;
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var daten in await db.Database.SqlQueryRaw<string>(@"SELECT ""Daten"" AS ""Value"" FROM ""BoersenGruppen""").ToListAsync())
            if (JsonSerializer.Deserialize<BoersenGruppe>(daten, BoersenSpiel.Json) is { } g)
                _gruppen[g.Id] = g;
        _geladen = true;
    }

    private async Task SpeichernAsync(BoersenGruppe g)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var json = JsonSerializer.Serialize(g, BoersenSpiel.Json);
        var jetzt = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO ""BoersenGruppen"" (""Id"", ""Daten"", ""Geaendert"") VALUES ({g.Id}, {json}, {jetzt})
            ON CONFLICT(""Id"") DO UPDATE SET ""Daten"" = excluded.""Daten"", ""Geaendert"" = excluded.""Geaendert""");
    }

    private async Task EntfernenAsync(string id)
    {
        _gruppen.TryRemove(id, out _);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlInterpolatedAsync($@"DELETE FROM ""BoersenGruppen"" WHERE ""Id"" = {id}");
    }

    /// <summary>Alle Änderungen laufen nacheinander (wenige, kleine Vorgänge).</summary>
    private async Task<T> ExklusivAsync<T>(Func<Task<T>> aktion)
    {
        await _sperre.WaitAsync();
        try { await LadenAsync(); return await aktion(); }
        finally { _sperre.Release(); }
    }

    // ───────────────────────────── Hilfen ─────────────────────────────

    private static string NeuerCode() =>
        new(Enumerable.Range(0, 8).Select(_ => CodeZeichen[RandomNumberGenerator.GetInt32(CodeZeichen.Length)]).ToArray());

    /// <summary>Kennung eines Mitglieds nach außen, ohne den Benutzernamen zu verraten.</summary>
    private static string MitgliedKennung(string gruppe, string nutzer) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(gruppe + "\n" + nutzer)))[..12].ToLowerInvariant();

    private static string? Text(JsonObject d, string name) =>
        d[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool? Wahr(JsonObject d, string name) =>
        d[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    private static string Bereinigen(string? s, int max, string feld, bool pflicht)
    {
        s = System.Text.RegularExpressions.Regex.Replace((s ?? "").Trim(), @"[\r\n\t]+", " ");
        if (pflicht && s.Length == 0) throw new BoersenFehler($"{feld} fehlt");
        if (s.Length > max) throw new BoersenFehler($"{feld} darf höchstens {max} Zeichen haben");
        return s;
    }

    private static void EinstellungenLesen(BoersenGruppe g, JsonObject d)
    {
        if (d.ContainsKey("name")) g.Name = Bereinigen(Text(d, "name"), NameMax, "Gruppenname", pflicht: true);
        if (d.ContainsKey("beschreibung")) g.Beschreibung = Bereinigen(Text(d, "beschreibung"), BeschreibungMax, "Beschreibung", pflicht: false);
        if (Wahr(d, "offen") is bool o) g.Offen = o;
        if (Wahr(d, "auffindbar") is bool a) g.Auffindbar = a;
        if (Text(d, "wertung") is "beitritt" or "gesamt") g.Wertung = Text(d, "wertung")!;
        if (d.ContainsKey("ende"))
        {
            if (d["ende"] is null || (d["ende"] is JsonValue lv && lv.TryGetValue<string>(out var leer) && string.IsNullOrWhiteSpace(leer)))
                g.Ende = null;
            else if (d["ende"] is JsonValue v && v.TryGetValue<double>(out var ende))
            {
                if (ende < g.Erstellt) throw new BoersenFehler("Das Ende liegt vor der Gründung der Gruppe");
                if (ende > BoersenKurse.Jetzt() + 5 * 365 * 86400.0) throw new BoersenFehler("Das Ende liegt zu weit in der Zukunft");
                g.Ende = ende;
            }
            else throw new BoersenFehler("Ungültiges Enddatum");
        }
    }

    private BoersenGruppe EigeneGruppe(string nutzer, string? id) =>
        id is not null && _gruppen.TryGetValue(id, out var g) && g.Besitzer == nutzer
            ? g : throw new BoersenFehler("Gruppe nicht gefunden oder du bist nicht der Gründer");

    private async Task<List<BoersenSpiel.SpielerDaten>> SpielerAsync()
    {
        var jetzt = BoersenKurse.Jetzt();
        var stand = Interlocked.Read(ref spiel.RanglistenStand);
        if (_spieler is { } c && jetzt - c.Ts < 30 && c.Stand == stand) return c.Liste;
        var liste = await spiel.AlleSpielerAsync();
        _spieler = (jetzt, stand, liste);
        return liste;
    }

    // ───────────────────────────── Rangliste ─────────────────────────────

    public async Task<object> RanglisteAsync(string nutzer, string? zeitraum)
    {
        var jetzt = BoersenKurse.Jetzt();
        var von = zeitraum switch { "woche" => jetzt - 7 * 86400, "monat" => jetzt - 30 * 86400, _ => 0 };
        var spieler = await SpielerAsync();
        var ich = spieler.FirstOrDefault(s => s.Nutzer == nutzer);
        var wertung = spieler.Where(s => s.Rangliste || s.Nutzer == nutzer)
            .Select(s => (S: s, E: s.Ergebnis(von, jetzt)))
            .OrderByDescending(x => x.E.Prozent).ThenBy(x => x.S.Erstellt)
            .ToList();
        var oeffentlich = wertung.Where(x => x.S.Rangliste).ToList();
        int? meinRang = ich?.Rangliste == true ? oeffentlich.FindIndex(x => x.S.Nutzer == nutzer) + 1 : null;
        return new
        {
            zeitraum = zeitraum is "woche" or "monat" ? zeitraum : "gesamt",
            anzahl = oeffentlich.Count,
            dabei = ich?.Rangliste ?? false,
            meinRang,
            mein = ich is null ? null : (object)new { name = ich.Name, pct = ich.Ergebnis(von, jetzt).Prozent, gewinn = ich.Ergebnis(von, jetzt).Gewinn },
            liste = oeffentlich.Take(100).Select((x, i) => new
            {
                rang = i + 1, name = x.S.Name, pct = x.E.Prozent, gewinn = x.E.Gewinn, ich = x.S.Nutzer == nutzer,
                seit = x.S.Erstellt,
            }),
        };
    }

    // ───────────────────────────── Gruppen ─────────────────────────────

    public Task<object> GruppenAsync(string nutzer) => ExklusivAsync<object>(async () =>
    {
        var spieler = (await SpielerAsync()).ToDictionary(s => s.Nutzer);
        var jetzt = BoersenKurse.Jetzt();
        var meine = _gruppen.Values.Where(g => g.Mitglieder.Any(m => m.Nutzer == nutzer))
            .OrderBy(g => g.Erstellt)
            .Select(g =>
            {
                var bis = Math.Min(jetzt, g.Ende ?? jetzt);
                var mitglieder = g.Mitglieder
                    .Select(m =>
                    {
                        var sp = spieler.GetValueOrDefault(m.Nutzer);
                        var e = sp is null ? (0.0, 0.0) : sp.Ergebnis(g.Wertung == "gesamt" ? 0 : m.Beigetreten, bis);
                        return new
                        {
                            id = MitgliedKennung(g.Id, m.Nutzer), name = sp?.Name ?? m.Nutzer, beigetreten = m.Beigetreten,
                            pct = e.Item2, gewinn = e.Item1, ich = m.Nutzer == nutzer, gruender = m.Nutzer == g.Besitzer,
                            aktiv = sp is not null,
                        };
                    })
                    .OrderByDescending(m => m.pct).ToList();
                return new
                {
                    id = g.Id, name = g.Name, beschreibung = g.Beschreibung, code = g.Code, erstellt = g.Erstellt, ende = g.Ende,
                    beendet = g.Ende is double en && en <= jetzt, offen = g.Offen, auffindbar = g.Auffindbar, wertung = g.Wertung,
                    gruender = g.Besitzer == nutzer, max = MaxMitglieder,
                    mitglieder = mitglieder.Select((m, i) => new { rang = i + 1, m.id, m.name, m.beigetreten, m.pct, m.gewinn, m.ich, m.gruender, m.aktiv }),
                };
            }).ToList();
        var offen = _gruppen.Values
            .Where(g => g.Auffindbar && g.Offen && !(g.Ende <= jetzt) && !g.Mitglieder.Any(m => m.Nutzer == nutzer) && g.Mitglieder.Count < MaxMitglieder)
            .OrderByDescending(g => g.Mitglieder.Count).Take(50)
            .Select(g => new { id = g.Id, name = g.Name, beschreibung = g.Beschreibung, anzahl = g.Mitglieder.Count, ende = g.Ende, wertung = g.Wertung });
        return new { meine, offen };
    });

    public Task<object> GruendenAsync(string nutzer, JsonObject d) => ExklusivAsync<object>(async () =>
    {
        if (!await spiel.HatSpielAsync(nutzer)) throw new BoersenFehler("Starte zuerst ein Spiel");
        if (_gruppen.Values.Count(g => g.Besitzer == nutzer) >= MaxEigeneGruppen)
            throw new BoersenFehler($"Du kannst höchstens {MaxEigeneGruppen} Gruppen gründen");
        if (_gruppen.Values.Count(g => g.Mitglieder.Any(m => m.Nutzer == nutzer)) >= MaxGruppenProNutzer)
            throw new BoersenFehler($"Du bist schon in {MaxGruppenProNutzer} Gruppen");
        var jetzt = BoersenKurse.Jetzt();
        var g = new BoersenGruppe { Id = Guid.NewGuid().ToString("N")[..12], Code = NeuerCode(), Besitzer = nutzer, Erstellt = jetzt };
        if (!d.ContainsKey("name")) throw new BoersenFehler("Gruppenname fehlt");
        EinstellungenLesen(g, d);
        g.Mitglieder.Add(new BoersenMitglied { Nutzer = nutzer, Beigetreten = jetzt });
        _gruppen[g.Id] = g;
        await SpeichernAsync(g);
        return new { id = g.Id, code = g.Code };
    });

    /// <summary>Beitreten mit Code (jede offene Gruppe) oder mit Id (nur auffindbare offene Gruppen) – auch nach dem Start.</summary>
    public Task<object> BeitretenAsync(string nutzer, JsonObject d) => ExklusivAsync<object>(async () =>
    {
        if (!await spiel.HatSpielAsync(nutzer)) throw new BoersenFehler("Starte zuerst ein Spiel");
        var code = (Text(d, "code") ?? "").Trim().ToUpperInvariant().Replace(" ", "").Replace("-", "");
        var id = Text(d, "id");
        var g = code.Length > 0
            ? _gruppen.Values.FirstOrDefault(x => x.Code == code) ?? throw new BoersenFehler("Keine Gruppe mit diesem Code gefunden")
            : (id is not null && _gruppen.TryGetValue(id, out var x2) && x2.Auffindbar ? x2 : throw new BoersenFehler("Gruppe nicht gefunden"));
        if (g.Mitglieder.Any(m => m.Nutzer == nutzer)) throw new BoersenFehler("Du bist schon in dieser Gruppe");
        if (!g.Offen) throw new BoersenFehler("Diese Gruppe nimmt gerade keine neuen Mitglieder auf");
        if (g.Ende is double ende && ende <= BoersenKurse.Jetzt()) throw new BoersenFehler("Diese Gruppe ist schon beendet");
        if (g.Mitglieder.Count >= MaxMitglieder) throw new BoersenFehler("Die Gruppe ist voll");
        if (_gruppen.Values.Count(x => x.Mitglieder.Any(m => m.Nutzer == nutzer)) >= MaxGruppenProNutzer)
            throw new BoersenFehler($"Du bist schon in {MaxGruppenProNutzer} Gruppen");
        g.Mitglieder.Add(new BoersenMitglied { Nutzer = nutzer, Beigetreten = BoersenKurse.Jetzt() });
        await SpeichernAsync(g);
        return new { id = g.Id, name = g.Name };
    });

    public Task<object> VerlassenAsync(string nutzer, string? id) => ExklusivAsync<object>(async () =>
    {
        if (id is null || !_gruppen.TryGetValue(id, out var g) || g.Mitglieder.RemoveAll(m => m.Nutzer == nutzer) == 0)
            throw new BoersenFehler("Gruppe nicht gefunden");
        await NachAustrittAsync(g, nutzer);
        return new { ok = true };
    });

    /// <summary>Gründer weg → das am längsten dabei gewesene Mitglied übernimmt; leere Gruppe wird gelöscht.</summary>
    private async Task NachAustrittAsync(BoersenGruppe g, string nutzer)
    {
        if (g.Mitglieder.Count == 0) { await EntfernenAsync(g.Id); return; }
        if (g.Besitzer == nutzer) g.Besitzer = g.Mitglieder.OrderBy(m => m.Beigetreten).First().Nutzer;
        await SpeichernAsync(g);
    }

    public Task<object> EinstellungenAsync(string nutzer, JsonObject d) => ExklusivAsync<object>(async () =>
    {
        var g = EigeneGruppe(nutzer, Text(d, "id"));
        var kopie = JsonSerializer.Deserialize<BoersenGruppe>(JsonSerializer.Serialize(g, BoersenSpiel.Json), BoersenSpiel.Json)!;
        EinstellungenLesen(kopie, d);   // erst prüfen, dann übernehmen
        EinstellungenLesen(g, d);
        await SpeichernAsync(g);
        return new { ok = true };
    });

    public Task<object> NeuerCodeAsync(string nutzer, string? id) => ExklusivAsync<object>(async () =>
    {
        var g = EigeneGruppe(nutzer, id);
        g.Code = NeuerCode();
        await SpeichernAsync(g);
        return new { code = g.Code };
    });

    public Task<object> MitgliedEntfernenAsync(string nutzer, string? id, string? mitglied) => ExklusivAsync<object>(async () =>
    {
        var g = EigeneGruppe(nutzer, id);
        var m = g.Mitglieder.FirstOrDefault(x => MitgliedKennung(g.Id, x.Nutzer) == mitglied && x.Nutzer != nutzer)
            ?? throw new BoersenFehler("Mitglied nicht gefunden");
        g.Mitglieder.Remove(m);
        await SpeichernAsync(g);
        return new { ok = true };
    });

    public Task<object> LoeschenAsync(string nutzer, string? id) => ExklusivAsync<object>(async () =>
    {
        var g = EigeneGruppe(nutzer, id);
        await EntfernenAsync(g.Id);
        return new { ok = true };
    });

    /// <summary>Beim Löschen eines Kontos: aus allen Gruppen austreten.</summary>
    public async Task NutzerEntfernenAsync(string nutzer) => await ExklusivAsync<object>(async () =>
    {
        foreach (var g in _gruppen.Values.ToList())
            if (g.Mitglieder.RemoveAll(m => m.Nutzer == nutzer) > 0)
                await NachAustrittAsync(g, nutzer);
        _spieler = null;
        return new { ok = true };
    });
}
