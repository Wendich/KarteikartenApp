using System.Collections.Concurrent;
using System.Runtime.InteropServices;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Grundwissen für die Q-Lerner von Kauf- und Tiefentraining: eine Tabelle, die aus Hunderten Aktien gemeinsam gelernt wurde. Eine einzelne Aktie
/// hat nur wenige Hundert Takte, damit merkt sich ihr Lerner vor allem Zufälle. Mit Grundwissen fängt er nicht bei null an.
///
/// <para><b>Kein Blick in die Zukunft:</b> Die Tabelle kennt nur Kurse vor dem Quartal, in dem der Abschnitt des Lerners beginnt. Das muss für
/// <b>alle</b> Aktien gelten, nicht nur für die eigene, denn sie steigen und fallen zusammen.</para>
///
/// <para>Die Kurse sind die Tageskurse, die KiTraining.cs jeden Tag holt. Fehlen sie, lernt jede Aktie wie bisher für sich. Belohnt wird in der
/// üblichen Bewegung der jeweiligen Aktie; deshalb passt die Tabelle auf jede andere, sobald man sie mit deren Bewegung malnimmt.</para>
///
/// <para><b>Was es bringt</b> (27.12.2026, Abstand zu denselben Rechnungen ohne): Tagestakt +1,9 ±2,5 Punkte an 36 Aktien, +2,7 ±2,0 an 40 neuen,
/// 4 Stunden +0,9 ±0,65 an 100 Aktien. Immer dieselbe Richtung, aber klein und nicht sicher. Deshalb ein Schalter, der aus ist. Damit nur
/// anzufangen und dann allein weiterzulernen war schlechter (−2,7 ±1,8): Das Weiterlernen überschreibt es.</para>
/// </summary>
internal static class BoersenGrundwissen
{
    private const int Aktien = 240, Jahre = 10, Durchgaenge = 12;
    /// <summary>So viele eigene Fälle einer Lage wiegen so viel wie das gemeinsame Wissen.</summary>
    private const double Gewicht = 200;
    /// <summary>So viele Aktien müssen es mindestens sein, sonst bleibt es beim Eigenen.</summary>
    private const int Mindestens = 200;

    private static readonly AsyncLocal<bool> Gewollt = new();
    /// <summary>Gilt für das Training, das gerade rechnet; andere Rechnungen daneben merken nichts davon.</summary>
    internal static bool An => Gewollt.Value;
    /// <summary>Am Anfang jedes Trainings. Ohne Angabe bleibt, was der Aufrufer (die Automatik) schon gewählt hat.</summary>
    internal static void Lesen(System.Text.Json.Nodes.JsonObject d)
    {
        if (d["wissen"] is System.Text.Json.Nodes.JsonValue w && w.TryGetValue<bool>(out var an)) Gewollt.Value = an && Dateien().Length >= Mindestens;
    }

    private static readonly ConcurrentDictionary<(int Bis, int Buendel, int Weitblick, int Gebuehr, int Weite, bool Fein), Lazy<BoersenQModell?>> Tabellen = new();
    private static readonly Lock KursSchloss = new();
    private static ((string Symbol, List<Kerze> Kerzen)[] Werte, DateTime Stand) _kurse = ([], default);

    /// <summary>Einmal gelesen gelten die Kurse eine Woche. Fehlten sie, wird beim nächsten Mal wieder nachgesehen.</summary>
    private static (string Symbol, List<Kerze> Kerzen)[] Kurse()
    {
        lock (KursSchloss)
        {
            if (_kurse.Werte.Length < Mindestens || DateTime.UtcNow - _kurse.Stand > TimeSpan.FromDays(7)) _kurse = (KurseLesen(), DateTime.UtcNow);
            return _kurse.Werte;
        }
    }

    /// <summary>Das Grundwissen in den Einheiten dieser Aktie; null, wenn es nicht gewünscht ist oder keines da ist.</summary>
    internal static BoersenQModell? Fuer(IReadOnlyList<Kerze> k, BoersenGrundlage grund, int von, BoersenQLernen q, double gebuehrAnteil)
    {
        if (!grund.Grenzen.Wissen || grund.Fest || !(grund.Schwankung > 0) || von <= 0 || von >= k.Count) return null;
        var tag = DateTimeOffset.FromUnixTimeSeconds((long)k[von].Ts).UtcDateTime;
        var bis = (int)(new DateTime(tag.Year, (tag.Month - 1) / 3 * 3 + 1, 1, 0, 0, 0, DateTimeKind.Utc) - DateTime.UnixEpoch).TotalDays;
        // Fünf Handelstage je sieben Kalendertage. Für 4 Stunden gilt die Tabelle aus Tageskursen, so ist es gemessen. Feiner nicht: Der Anstieg
        // wächst mit der Zeit, die Schwankung nur mit ihrer Wurzel, dort überschätzte die Tabelle das Halten um das Drei- bis Zehnfache.
        var tage = (k[^1].Ts - k[0].Ts) / 86400 / Math.Max(1, k.Count - 1) * 5 / 7;
        if (tage < 0.3) return null;
        // Über 8 Tage je Takt blieben aus zehn Jahren zu wenige Takte zum Lernen
        var buendel = Math.Clamp((int)Math.Round(tage), 1, 8);
        // Was ein Handel kostet, gemessen an der üblichen Bewegung. Grob gerundet: Das Nachschärfen probiert Tausende Werte.
        var gebuehr = (int)Math.Round(4 * Math.Log2(Math.Clamp(gebuehrAnteil * 100 / grund.Schwankung, 0.005, 5)));
        var weite = new[] { 35, 50, 70, 100, 140, 200 }.MinBy(w => Math.Abs(Math.Log(w / 100.0 / Math.Max(0.05, grund.Weite))));
        var schluessel = (bis, buendel, q.Weitblick > 0 ? q.Weitblick : BoersenQAgent.WeitblickFest, gebuehr, weite, grund.Grenzen.Fein);
        var m = Tabellen.GetOrAdd(schluessel, s => new(() => Holen(s, () => Lernen(s.Bis, s.Buendel, s.Weitblick, Math.Pow(2, s.Gebuehr / 4.0), s.Weite / 100.0, s.Fein)))).Value;
        if (m is null) return null;
        var eigen = new double[m.Q.GetLength(0), BoersenQAgent.Aktionen];
        for (var l = 0; l < eigen.GetLength(0); l++) for (var a = 0; a < BoersenQAgent.Aktionen; a++) eigen[l, a] = m.Q[l, a] * grund.Schwankung;
        return new() { Q = eigen, Besuche = m.Besuche, Grenzen = grund.Grenzen };
    }

    /// <summary>
    /// Mischt je Lage: Hat die Aktie sie selbst oft erlebt, zählt das Eigene, sonst das Gemeinsame. Jeder Durchgang sieht dieselben Takte
    /// wieder, deshalb zählen die Besuche je Durchgang, auch die beim Weiterlernen. Weitergelernt wird immer mit der eigenen, ungemischten Tabelle.
    /// </summary>
    internal static BoersenQModell Mischen(BoersenQModell eigen, BoersenQModell? alle)
    {
        if (alle is null) return eigen;
        var q = (double[,])eigen.Q.Clone();
        var besuche = (int[])eigen.Besuche.Clone();
        for (var l = 0; l < besuche.Length; l++)
        {
            if (alle.Besuche[l] == 0) continue;
            var faelle = besuche[l] / (double)Math.Max(1, eigen.Gesamt);
            var anteil = faelle / (faelle + Gewicht);
            for (var a = 0; a < BoersenQAgent.Aktionen; a++) q[l, a] = anteil * q[l, a] + (1 - anteil) * alle.Q[l, a];
            besuche[l] = Math.Max(besuche[l], 1);   // Das Gemeinsame kennt die Lage, also handelt er in ihr. „Lagen“ zählt weiter nur die selbst erlebten
        }
        return new() { Q = q, Besuche = besuche, Eigen = eigen, Episoden = eigen.Episoden, Gesamt = eigen.Gesamt, Schritte = eigen.Schritte, Lagen = eigen.Lagen, Gelernt = eigen.Gelernt, Grenzen = eigen.Grenzen };
    }

    /// <summary>
    /// Liegt die Tabelle schon auf der Platte, wird sie gelesen, sonst gelernt und abgelegt. Jede Rechnung ist ein eigenes Programm und lernte sonst
    /// alles neu. Sie hängt nur an Kursen vor ihrem Stichtag und an der Auswahl der Aktien, veraltet also nicht.
    /// Wer am Lernen etwas ändert, erhöht <see cref="Fassung"/>.
    /// </summary>
    private static BoersenQModell? Holen((int Bis, int Buendel, int Weitblick, int Gebuehr, int Weite, bool Fein) s, Func<BoersenQModell?> lernen)
    {
        var ordner = Path.Combine(KiTraining.Ordner, "grundwissen");
        var auswahl = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('|', Dateien().Select(x => x.Symbol)))))[..8];
        var datei = Path.Combine(ordner, $"{Fassung}-{auswahl}-{s.Bis}-{s.Buendel}-{s.Weitblick}-{s.Gebuehr}-{s.Weite}{(s.Fein ? "-fein" : "")}.tab");
        var lagen = BoersenQAgent.LagenZahl(s.Fein);
        var (q, besuche) = (new double[lagen, BoersenQAgent.Aktionen], new int[lagen]);
        var qRoh = MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref q[0, 0], q.Length));
        var bRoh = MemoryMarshal.AsBytes(besuche.AsSpan());
        try
        {
            if (File.Exists(datei) && File.ReadAllBytes(datei) is var roh && roh.Length == qRoh.Length + bRoh.Length)
            {
                roh.AsSpan(0, qRoh.Length).CopyTo(qRoh);
                roh.AsSpan(qRoh.Length).CopyTo(bRoh);
                return new() { Q = q, Besuche = besuche, Episoden = Durchgaenge, Lagen = besuche.Count(b => b > 0) };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* dann neu lernen */ }
        if (lernen() is not { } m) return null;
        try
        {
            Directory.CreateDirectory(ordner);
            var neu = $"{datei}.{Environment.ProcessId}.neu";
            File.WriteAllBytes(neu, [.. MemoryMarshal.AsBytes(MemoryMarshal.CreateSpan(ref m.Q[0, 0], m.Q.Length)), .. MemoryMarshal.AsBytes(m.Besuche.AsSpan())]);
            File.Move(neu, datei, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* dann eben beim nächsten Mal */ }
        return m;
    }
    private const int Fassung = 1;

    /// <summary>Eine feste, vom Alphabet unabhängige Auswahl, für jeden Lauf dieselbe.</summary>
    private static (string Datei, string Symbol)[] Dateien()
    {
        var ordner = Path.Combine(KiTraining.Ordner, "kurse");
        if (!Directory.Exists(ordner)) return [];
        return [.. Directory.EnumerateFiles(ordner, "*.v6").Select(f => (Datei: f, Symbol: Path.GetFileNameWithoutExtension(f))).Where(x => x.Symbol[0] != '^' && !x.Symbol.Contains('='))
            .OrderBy(x => Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(x.Symbol))), StringComparer.Ordinal).Take(Aktien)];
    }

    private static (string, List<Kerze>)[] KurseLesen() =>
        [.. Dateien().Select(x =>
            {
                byte[] roh;
                try { roh = File.ReadAllBytes(x.Datei); } catch (IOException) { roh = []; }   // wird gerade neu geholt
                var z = MemoryMarshal.Cast<byte, double>(roh);
                var k = new List<Kerze>(z.Length / 6);
                for (var i = 0; i + 6 <= z.Length; i += 6) if (z[i + 4] > 0) k.Add(new Kerze(z[i] * 86400, z[i + 1], z[i + 2], z[i + 3], z[i + 4]));
                return (x.Symbol, k);
            }).Where(x => x.k.Count > 0)];

    /// <summary>Eine Tabelle aus allen Aktien. Die Lernrate sinkt mit den Besuchen, sonst zählten nur die letzten zehn Fälle je Lage.</summary>
    private static BoersenQModell? Lernen(int bis, int buendel, int weitblick, double gebuehr, double weite, bool fein)
    {
        var ab = bis - Jahre * 365;
        var papiere = Kurse().Select(p => BoersenTakt.Buendeln([.. p.Kerzen.Where(k => k.Ts / 86400 >= ab && k.Ts / 86400 < bis)], buendel))
            .Where(k => k.Count > BoersenQAgent.Vorlauf + 200)
            .Select(k => (K: k, G: BoersenQAgent.Grundlagen(k, weite, fein, wissenWunsch: false))).Where(x => !x.G.Fest).ToArray();
        if (papiere.Length < Mindestens) return null;
        var lagen = BoersenQAgent.LagenZahl(fein);
        var (q, zuege) = (new double[lagen, BoersenQAgent.Aktionen], new int[lagen, BoersenQAgent.Aktionen]);
        var abzinsung = BoersenQAgent.AbzinsungAus(weitblick);
        var zufall = new Random(12345);
        int Beste(int l) => q[l, 1] > q[l, 0] ? q[l, 2] > q[l, 1] ? 2 : 1 : q[l, 2] > q[l, 0] ? 2 : 0;
        for (var runde = 0; runde < Durchgaenge; runde++)
        {
            var neugier = 0.35 - 0.32 * runde / (Durchgaenge - 1.0);
            zufall.Shuffle(papiere);
            foreach (var (k, g) in papiere)
            {
                var (haelt, einstand) = (false, 0.0);
                var anteil = Math.Min(0.05, gebuehr * g.Schwankung / 100);
                for (var i = BoersenQAgent.Vorlauf; i < k.Count - 1; i++)
                {
                    double kurs = k[i].Close, naechster = k[i + 1].Close;
                    if (BoersenQAgent.Lage(g, i, haelt, haelt ? (kurs / einstand - 1) * 100 : 0) is not int lage) continue;
                    var zug = zufall.NextDouble() < neugier ? zufall.Next(BoersenQAgent.Aktionen) : Beste(lage);
                    var lohn = 0.0;
                    if (zug == 1 && !haelt) (haelt, einstand, lohn) = (true, kurs * (1 + anteil), Math.Log(1 - anteil) * 100);
                    else if (zug == 2 && haelt) (haelt, lohn) = (false, Math.Log(1 - anteil) * 100);
                    // Ein Datenfehler des Kursdienstes (Sprung um die Hälfte) soll nicht die ganze Tabelle verbiegen
                    if (haelt) lohn += Math.Clamp(Math.Log(naechster / kurs) * 100, -40, 40);
                    var zukunft = BoersenQAgent.Lage(g, i + 1, haelt, haelt ? (naechster / einstand - 1) * 100 : 0) is int nl ? q[nl, Beste(nl)] : 0;
                    var rate = Math.Max(0.001, 1 / Math.Pow(1 + ++zuege[lage, zug], 0.65));
                    q[lage, zug] += rate * (lohn / g.Schwankung + abzinsung * zukunft - q[lage, zug]);
                }
            }
        }
        var besuche = Enumerable.Range(0, lagen).Select(l => zuege[l, 0] + zuege[l, 1] + zuege[l, 2]).ToArray();
        return new BoersenQModell { Q = q, Besuche = besuche, Episoden = Durchgaenge, Lagen = besuche.Count(b => b > 0) };
    }
}
