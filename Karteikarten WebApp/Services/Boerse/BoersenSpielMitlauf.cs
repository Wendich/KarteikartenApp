using System.Collections.Concurrent;
using System.Text.Json;

namespace Karteikarten_WebApp.Services.Boerse;

// Einen eingefrorenen gemeinsamen Lerner auf neuen Kursen mitlaufen lassen. Neue solche Fonds gibt es seit dem 30.12.2026 nicht mehr,
// sie entstanden in der entfernten Index-Reihe. Die schon gespeicherten laufen hier weiter mit.
//
// ───── Warum hier keine Agenten entstehen ─────
// Ein Index hat 40 Papiere, das Spiel erlaubt 100 Agenten, und der Motor prüft jeden alle
// 20 Sekunden. Der Mitlauf braucht das nicht: Tabelle, Klassengrenzen und Startzeit stehen
// seit dem Speichern fest. Was der Lerner seitdem getan hätte, lässt sich deshalb jederzeit
// nachrechnen und kommt immer gleich heraus. Das Geld im Spiel bleibt unberührt.
//
// ───── Warum der Zufallstest 90 Tage wartet ─────
// Wer jeden Tag nachsieht und beim ersten guten p-Wert aufhört, findet immer irgendwann einen.
// Darum steht das Prüfdatum beim Speichern fest, und gerechnet wird genau auf diesen 90 Tagen.
public sealed partial class BoersenSpiel
{
    private const int MitlaufTage = 90, MaxGemeinsamPapiere = 100;

    private sealed class MitlaufStand
    {
        public int Fertig, Gesamt;
        public volatile bool Aktiv = true;
        public string? Fehler;
    }

    private static readonly ConcurrentDictionary<string, MitlaufStand> Mitlaeufe = new();

    private static BoersenGrenzen GrenzenLesen(double[] g) => new(g[0], g[1], g[2], g[3], g[4], g[5], g[6], g[7] > 0);

    /// <summary>Nachrechnen, was der eingefrorene Lerner seit dem Speichern getan hätte. Läuft im Hintergrund.</summary>
    public async Task<object> MitlaufStartenAsync(string nutzer, string? id)
    {
        var (e, s) = await SpielAsync(nutzer);
        BoersenFonds f;
        lock (e) f = s.Fonds.FirstOrDefault(x => x.Id == id && x.Gemeinsam is not null)
            ?? throw new BoersenFehler("Fonds nicht gefunden");
        var neu = new MitlaufStand { Gesamt = f.Papiere.Count };
        var gilt = Mitlaeufe.AddOrUpdate(f.Id, neu, (_, alt) => alt.Aktiv ? alt : neu);
        if (gilt == neu) _ = Task.Run(() => MitlaufRechnenAsync(nutzer, e, s, f, neu));
        return MitlaufStandLesen(f.Id);
    }

    public object MitlaufStandLesen(string? id) =>
        id is not null && Mitlaeufe.TryGetValue(id, out var m)
            ? new { aktiv = m.Aktiv, fertig = m.Fertig, gesamt = m.Gesamt, fehler = m.Fehler }
            : new { aktiv = false, fertig = 0, gesamt = 0, fehler = (string?)null };

    private async Task MitlaufRechnenAsync(string nutzer, Eintrag e, BoersenStand s, BoersenFonds f, MitlaufStand stand)
    {
        try
        {
            var g = f.Gemeinsam!;
            var takt = BoersenTakt.Lesen(f.Takt);
            var jetzt = BoersenKurse.Jetzt();
            // Die laufende Kerze ist noch nicht fertig; ihr Schlusskurs ändert sich noch.
            var fertigBis = jetzt - (f.Takt == "60m" ? 3600 : 86400);
            // Genug Vorlauf, um die Marktlage am ersten Takt zu erkennen, mit Luft für Feiertage.
            var holenAb = g.Eingefroren - (BoersenQAgent.Vorlauf + 60) * takt.KalenderSek;

            var papiere = new List<BoersenGemeinsamLerner.Papier>();
            var grenzen = new List<BoersenGrenzen>();
            var fehlend = new List<string>();
            foreach (var p in f.Papiere)
            {
                try
                {
                    var (kerzen, _) = await BoersenKurse.VerlaufAsync(p.Symbol, holenAb, jetzt, takt.Intervall);
                    kerzen = kerzen.Where(k => k.Ts <= fertigBis).ToList();
                    var ab = kerzen.FindIndex(k => k.Ts >= g.Eingefroren);
                    if (ab >= 0 && ab < BoersenQAgent.Vorlauf) fehlend.Add(p.Symbol);
                    else if (ab >= 0 && kerzen.Count - ab >= 2)
                    {
                        // „AuswahlAb“ dient hier als Ende des 90-Tage-Fensters für den Zufallstest.
                        var ende = kerzen.FindIndex(k => k.Ts >= g.PruefBis);
                        papiere.Add(new(p.Symbol, kerzen, ab, ende < 0 ? kerzen.Count : ende, ab));
                        grenzen.Add(GrenzenLesen(p.Grenzen));
                    }
                }
                catch (Exception ex) when (ex is BoersenFehler or ArgumentException
                    or InvalidOperationException or HttpRequestException or JsonException)
                {
                    fehlend.Add(p.Symbol);
                }
                stand.Fertig++;
                await Task.Delay(1500);         // Atempause für den Kursdienst, wie in der Reihe
            }

            var m = new BoersenMitlauf { Stand = jetzt, Fehlend = fehlend };
            if (papiere.Count > 0)
            {
                var tabelle = new BoersenQModell { Q = TabelleLesen(g.Q), Besuche = [.. g.Besuche] };
                var einstellung = new BoersenGemeinsamLerner.Einstellung(g.Weitblick, f.MindestHalten);
                var (laeufe, pWert) = BoersenGemeinsamLerner.Mitlaufen(papiere, grenzen, tabelle, einstellung,
                    f.Start, x => Gebuehr(s, x), mitTest: jetzt >= g.PruefBis);
                m.Bis = papiere.Max(p => p.Kerzen[^1].Ts);
                m.Takte = papiere.Max(p => p.Kerzen.Count - p.EndeAb);
                m.Ertrag = Math.Round(laeufe.Average(l => l.Ertrag), 2);
                m.Halten = Math.Round(laeufe.Average(l => l.Halten), 2);
                m.Gebuehren = Math.Round(laeufe.Average(l => l.GebuehrAnteil), 2);
                m.Marktzeit = Math.Round(laeufe.Average(l => l.Marktzeit), 1);
                m.Handel = laeufe.Sum(l => l.Handel);
                m.PWert = pWert is double w ? Math.Round(w, 4) : null;
                m.Papiere = laeufe.Select((l, i) => new BoersenMitlaufPapier
                {
                    Symbol = papiere[i].Symbol, Ertrag = Math.Round(l.Ertrag, 2), Halten = Math.Round(l.Halten, 2),
                    Handel = l.Handel, Drin = l.Drin.Length > 0 && l.Drin[^1],
                }).ToList();
            }
            else if (fehlend.Count > 0)
                throw new BoersenFehler("Für kein Wertpapier gab es Kurse. Versuch es später noch einmal.");

            (string, long) auftrag;
            lock (e)
            {
                if (e.Stand != s || !s.Fonds.Contains(f)) return;      // inzwischen gelöscht
                g.Mitlauf = m;
                auftrag = Vormerken(e);
            }
            await SchreibenAsync(nutzer, e, auftrag);
        }
        catch (Exception ex) when (ex is BoersenFehler or KursdienstPause) { stand.Fehler = ex.Message; }
        catch (Exception ex)
        {
            stand.Fehler = "Die Rechnung ist abgebrochen: " + ex.Message;
            logger.LogError(ex, "Mitlauf von {Fonds} für {Nutzer} abgebrochen", f.Name, nutzer);
        }
        finally { stand.Aktiv = false; }
    }

    private static double[,] TabelleLesen(double[] flach)
    {
        var q = new double[BoersenQAgent.Lagen, BoersenQAgent.Aktionen];
        if (flach.Length != q.Length) throw new BoersenFehler("Die gespeicherte Tabelle passt nicht mehr zu diesem Lerner");
        Buffer.BlockCopy(flach, 0, q, 0, flach.Length * sizeof(double));
        return q;
    }
}
