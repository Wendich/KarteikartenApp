using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

// Der gemeinsame Lerner im Spiel: Kurse aller Papiere eines Index holen, einmal rechnen lassen
// (BoersenGemeinsamLerner.cs) und das Ergebnis in denselben Stand legen, den auch die Reihe
// benutzt. Deshalb gelten Anhalten, Leeren, Neuladen und CSV hier ohne eine zweite Fassung.
public sealed partial class BoersenSpiel
{
    /// <summary>So viele Takte braucht ein Papier mindestens zum Lernen und in den beiden anderen Abschnitten.</summary>
    private const int GemeinsamLernTakte = 200, GemeinsamPruefTakte = 40;

    private async Task GemeinsamRechnenAsync(string nutzer, ReihenStand stand,
        List<(string Symbol, string Name)> werte, JsonObject vorlage)
    {
        try
        {
            var (e, s) = await SpielAsync(nutzer);
            var start = Pflicht(vorlage["start"], "Startguthaben");
            if (start is < 100 or > 1e9) throw new BoersenFehler("Das Startguthaben muss zwischen 100 und 1.000.000.000 liegen");
            var jahre = Math.Clamp(Zahl(vorlage["jahre"], "Zeitraum", pflicht: false) ?? 1.5, 0.5, 10);
            var takt = BoersenTakt.Lesen(Text(vorlage, "takt"));

            var geladen = new List<(string Symbol, string Name, List<Kerze> Kerzen, int Beginn)>();
            void Fehlt(string sym, string name, string grund)
            {
                lock (stand.Zeilen)
                    stand.Zeilen.Add(new ReihenZeile(sym, name, 0, 0, 0, 0, 0, 0, 0, 0, 0, -1, 0, 0, "", "", "", 0, grund));
            }
            foreach (var (sym, name) in werte)
            {
                if (stand.Abbruch) return;
                stand.Laeuft = sym;
                stand.LaeuftName = name;
                try
                {
                    var (kerzen, _, beginn, _, _) = await TrainingKurseAsync(s, sym, jahre, takt, 0);
                    geladen.Add((sym, name, kerzen, beginn));
                }
                catch (Exception ex) when (ex is BoersenFehler or ArgumentException or KursdienstPause
                    or InvalidOperationException or HttpRequestException or JsonException)
                {
                    Fehlt(sym, name, ex.Message);
                }
                stand.Geladen++;
                if (!stand.Abbruch) await Task.Delay(1500);     // Atempause für den Kursdienst, wie in der Reihe
            }
            if (stand.Abbruch) return;
            if (geladen.Count == 0) throw new BoersenFehler("Für kein Wertpapier dieses Index gab es Kurse");

            // Die Schnitte liegen für alle am selben Datum (Begründung in BoersenGemeinsamLerner.cs).
            var von = geladen.Min(x => x.Kerzen[x.Beginn].Ts);
            var bis = geladen.Max(x => x.Kerzen[^1].Ts);
            var auswahlAb = von + (bis - von) * 0.5;
            var endeAb = von + (bis - von) * 0.75;
            var papiere = new List<BoersenGemeinsamLerner.Papier>();
            var namen = new List<string>();
            foreach (var (sym, name, kerzen, beginn) in geladen)
            {
                var a = kerzen.FindIndex(k => k.Ts >= auswahlAb);
                var b = kerzen.FindIndex(k => k.Ts >= endeAb);
                if (a - beginn < GemeinsamLernTakte || b - a < GemeinsamPruefTakte || kerzen.Count - b < GemeinsamPruefTakte)
                {
                    Fehlt(sym, name, "zu wenige Kurse für Lernen, Auswahl und Endprüfung");
                    continue;
                }
                papiere.Add(new(sym, kerzen, beginn, a, b));
                namen.Add(name);
            }
            if (papiere.Count < 5)
                throw new BoersenFehler($"Nur {papiere.Count} Wertpapiere haben im Takt „{takt.Name}“ genug Kurse – für einen "
                    + "gemeinsamen Lerner braucht es mindestens 5. Nimm einen feineren Takt oder einen längeren Zeitraum.");

            stand.Laeuft = "";
            stand.LaeuftName = $"alle {papiere.Count} gemeinsam";
            var r = await Task.Run(() => BoersenGemeinsamLerner.Rechnen(papiere, start, x => Gebuehr(s, x)));

            // Eine Endprüfung zählt nur beim ersten Mal. Gemerkt wird sie im Spielstand, damit die
            // Zahl einen Neustart übersteht. Mitgezählt wird, was in den Prüfzeitraum hineinreicht,
            // auch bei anderen Indizes: Es sind dieselben Monate am selben Markt.
            int vorher;
            (string, long) auftrag;
            lock (e)
            {
                vorher = s.Endpruefungen.Count(t => t >= endeAb);
                s.Endpruefungen.Add(BoersenKurse.Jetzt());
                if (s.Endpruefungen.Count > 200) s.Endpruefungen.RemoveAt(0);
                auftrag = Vormerken(e);
            }
            await SchreibenAsync(nutzer, e, auftrag);

            stand.AlsFonds = GemeinsamAlsFonds(stand, r, papiere, namen, takt, start, s.Settings.Currency, von, endeAb, bis);
            lock (stand.Zeilen)
                for (var i = 0; i < papiere.Count; i++)
                {
                    var l = r.Laeufe[i];
                    stand.Zeilen.Add(new ReihenZeile(papiere[i].Symbol, namen[i],
                        Math.Round(l.Ertrag, 2), Math.Round(l.Halten, 2), Math.Round(l.Ertrag - l.Halten, 2), 0,
                        l.Handel, Math.Round(l.Rueckschlag, 2), Math.Round(l.GebuehrAnteil, 2), Math.Round(l.Unbekannt, 2),
                        papiere[i].Kerzen.Count - papiere[i].EndeAb, -1, 0, Math.Round(r.JeLage, 1),
                        "gemeinsamer Lerner", takt.Schluessel, takt.Name, 0, null));
                }
            stand.Gemeinsam = new
            {
                papiere = papiere.Count,
                von, auswahlAb, endeAb, bis,
                ertrag = Math.Round(r.Laeufe.Average(l => l.Ertrag), 2),
                halten = Math.Round(r.Laeufe.Average(l => l.Halten), 2),
                gebuehren = Math.Round(r.Laeufe.Average(l => l.GebuehrAnteil), 2),
                marktzeit = Math.Round(r.Laeufe.Average(l => l.Marktzeit), 1),
                zeitpunkte = Math.Round(r.Zeitpunkte, 2),
                zeitpunkteZufall = Math.Round(r.ZeitpunkteZufall, 2),
                pWert = Math.Round(r.PWert, 4),
                jeLage = Math.Round(r.JeLage, 0),
                frueherePruefungen = vorher,
                weitblick = r.Gewaehlt.Weitblick,
                mindestHalten = r.Gewaehlt.MindestHalten,
                auswahl = r.Auswahl.Select(x => new
                {
                    weitblick = x.E.Weitblick, mindestHalten = x.E.MindestHalten,
                    vorsprung = Math.Round(x.Vorsprung, 2), gewaehlt = x.E == r.Gewaehlt,
                }).ToArray(),
            };
        }
        catch (BoersenFehler ex) { stand.Fehler = ex.Message; }
        catch (Exception ex)
        {
            stand.Fehler = "Die Rechnung ist abgebrochen: " + ex.Message;
            logger.LogError(ex, "Gemeinsamer Lerner über {Index} für {Nutzer} abgebrochen", stand.IndexName, nutzer);
        }
        finally
        {
            stand.Aktiv = false;
            stand.Laeuft = "";
            stand.LaeuftName = "";
            stand.Ende = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }
    }
}
