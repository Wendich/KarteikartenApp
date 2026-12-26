using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Karteikarten_WebApp.Services.Boerse;

/// Das heutige Schnell-Training, aufgerufen im echten Code der Website (kein Nachbau). Die Schritte
/// sind dieselben wie in TrainingAsync; nur die Kurse kommen aus einem vergangenen Zeitfenster.
static class Alt
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    static readonly Type T = typeof(BoersenSpiel);
    static readonly object Spiel = RuntimeHelpers.GetUninitializedObject(T);
    static readonly Type TG = T.GetNestedType("TrainingGrundlage", F)!, TS = T.GetNestedType("TrainingStellung", F)!;
    static object? Ruf(string name, params object?[] a) => T.GetMethod(name, F)!.Invoke(Spiel, a);
    static readonly JsonSerializerOptions Js = new() { NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    public static BoersenStand Stand()
    {
        var s = new BoersenStand();
        s.Settings.FeeFixed = 1; s.Settings.FeePct = 0; s.Settings.FeeMin = 5; s.Settings.FeeMax = 0;
        s.Settings.Fractional = true;
        return s;
    }
    public static void Kerne(int n) =>
        T.Assembly.GetTypes().First(t => t.Name == "MischLast").GetProperty("Kerne", F)!.SetValue(null, n);

    public static JsonNode Rechnen(string sym, List<Kerze> kerzen, BoersenMeta meta, int beginn, double start, double rechenzeit, string taktName = "1d")
    {
        var s = Stand();
        var takt = BoersenTakt.Lesen(taktName);
        const int stufen = 4;
        var einsatz = Math.Round(start / stufen, 2);
        var grenze = beginn + (kerzen.Count - beginn) * 2 / 3;
        var g = Activator.CreateInstance(TG, true)!;
        void Setze(string n, object? v) => TG.GetProperty(n, F)!.SetValue(g, v);
        Setze("S", s); Setze("Sym", sym); Setze("Start", start); Setze("Einsatz", einsatz); Setze("Takt", takt);
        Setze("Kerzen", kerzen); Setze("Meta", meta); Setze("Beginn", beginn); Setze("Grenze", grenze);
        Setze("Grund", BoersenQAgent.Grundlagen(kerzen));
        Setze("Analyse", BoersenKursAnalyse.Rechnen(kerzen, beginn, grenze, takt, 5 / einsatz, einsatz, 1, 0));
        var e = TS.GetConstructors()[0].Invoke([15.0, 100.0, 0, 0.0, "auto", rechenzeit, false, 0.0, stufen, 1.0]);
        Ruf("TrainingLernen", g, "auto");
        var ged = Ruf("TrainingWaehlen", g, e);
        var br = Ruf("TrainingBremsen", g, e, ged, 0);
        var st = Ruf("TrainingStufenSuche", g, e, br, 0);
        return JsonSerializer.SerializeToNode(Ruf("TrainingAuswerten", g, e, ged, br, st), Js)!;
    }
}
