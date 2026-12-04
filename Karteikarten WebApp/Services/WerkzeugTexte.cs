namespace Karteikarten_WebApp.Services;

/// <summary>Erklärtexte und häufige Fragen für die Werkzeug-Seiten (sichtbarer Inhalt für Besucher und Suchmaschinen).</summary>
public static class WerkzeugTexte
{
    public record Frage(string F, string A);

    public record Text(string[] Absaetze, Frage[] Fragen, string Kategorie);

    public static Text? Fuer(string slug) => Alle.TryGetValue(slug, out var t) ? t : null;

    private static Text T(string kategorie, string[] absaetze, params Frage[] fragen) => new(absaetze, fragen, kategorie);

    private static Frage Q(string f, string a) => new(f, a);

    public static readonly Dictionary<string, Text> Alle = new()
    {
        ["rechner"] = T("UtilitiesApplication", new[]
        {
            "Der wissenschaftliche Taschenrechner versteht Ausdrücke so, wie man sie schreibt: 2π, 3(4+1) oder sin(30). Das Ergebnis erscheint schon beim Tippen, erst mit Enter wandert die Rechnung in den Verlauf. Von dort holst du sie mit einem Klick zurück.",
            "Neben den Grundrechenarten beherrscht er Winkelfunktionen in Grad, Bogenmaß und Gon, Logarithmen, Potenzen und Wurzeln, Fakultät, Betrag und Modulo sowie komplexe Zahlen und Bitoperationen. Konstanten wie π, e, φ, die Lichtgeschwindigkeit c oder die Avogadro-Konstante Nₐ sind hinterlegt. Eigene Variablen und Funktionen legst du mit a = 4 oder f(x) = x^2 + 1 an.",
            "In den Reitern darunter steckt mehr als ein Taschenrechner: ein Funktionsplotter mit Zoom und Kurvenverfolgung, Matrizenrechnung mit Determinante und Inverser, Statistik mit Mittelwert, Median, Standardabweichung und linearer Regression, ein Löser für Polynomnullstellen und lineare Gleichungssysteme sowie Umrechner für Einheiten und Zahlensysteme.",
            "Der Rechner läuft vollständig in deinem Browser. Es werden keine Eingaben übertragen, der Verlauf bleibt lokal gespeichert."
        },
            Q("Rechnet der Taschenrechner in Grad oder Bogenmaß?", "Beides. Über die Schalter DEG, RAD und GRAD stellst du das Winkelmaß um; die Anzeige oben links zeigt die aktuelle Einstellung."),
            Q("Kann ich eigene Funktionen definieren?", "Ja. Schreibe zum Beispiel f(x) = x^2 + 1 und drücke Enter. Danach liefert f(3) das Ergebnis 10."),
            Q("Wie übernehme ich ein früheres Ergebnis?", "Klicke die Zeile im Verlauf an, dann steht die Rechnung wieder im Eingabefeld. Mit ans rechnest du direkt mit dem letzten Ergebnis weiter."),
            Q("Werden meine Rechnungen gespeichert?", "Der Verlauf liegt nur in deinem Browser und wird nicht übertragen. Mit „Leeren“ löschst du ihn, mit „CSV“ lädst du ihn herunter.")),

        ["qr"] = T("UtilitiesApplication", new[]
        {
            "Der QR-Code-Generator erstellt aus einem Text oder Link einen QR-Code, den du als PNG-Bild speichern kannst. Das ist praktisch für Flyer, Visitenkarten, Präsentationen oder zum schnellen Teilen eines Links mit dem Handy.",
            "Gib einfach die Adresse oder den Text ein, der Code entsteht sofort. Teste ihn vor dem Drucken mit der Kamera deines Handys. Für eine zuverlässige Erkennung sollte der Code mindestens etwa 2 × 2 Zentimeter groß sein und hohen Kontrast haben.",
            "Die Erzeugung passiert im Browser, deine Inhalte werden nicht hochgeladen. Der Dienst ist kostenlos und ohne Konto nutzbar."
        },
            Q("Verfällt ein QR-Code?", "Nein. Der Code enthält den Inhalt direkt. Nur wenn er auf eine Webseite zeigt, die verschwindet, führt er ins Leere."),
            Q("Darf ich den Code kommerziell nutzen?", "Ja, die erzeugten Bilder darfst du frei verwenden."),
            Q("Welche Größe ist sinnvoll?", "Für Drucksachen etwa 2 × 2 cm oder größer, mit dunklem Code auf hellem Grund.")),

        ["gluecksrad"] = T("UtilitiesApplication", new[]
        {
            "Mit dem Glücksrad lost du eine Zufallszahl oder einen Eintrag aus einer eigenen Liste aus. Im Zahlenmodus legst du den Bereich fest, zum Beispiel 1 bis 10, im Listenmodus schreibst du einen Eintrag pro Zeile, etwa Namen für die Reihenfolge beim Vortrag.",
            "Jedes Feld hat exakt dieselbe Chance. Die Ziehung nutzt den kryptografischen Zufallsgenerator deines Browsers und vermeidet die Verzerrung, die bei einfachem Teilen mit Rest entstehen würde. Mit „Gezogene Einträge entfernen“ kommt jeder Wert nur einmal dran, „Zurücksetzen“ stellt alles wieder her.",
            "Die letzten zehn Ergebnisse siehst du in der Liste daneben. Alles läuft im Browser, deine Einträge werden nur lokal auf deinem Gerät gespeichert."
        },
            Q("Ist das Glücksrad wirklich fair?", "Ja. Jeder Eintrag hat dieselbe Wahrscheinlichkeit, gezogen wird mit crypto.getRandomValues ohne Modulo-Verzerrung."),
            Q("Kann ich verhindern, dass ein Name doppelt gezogen wird?", "Ja. Setze den Haken bei „Gezogene Einträge entfernen“. Mit „Zurücksetzen“ kommen alle Einträge zurück."),
            Q("Wie viele Einträge sind möglich?", "Bis zu 200 Einträge oder 100.000 Zahlen. Ab 37 Werten zeigt das Rad keine Beschriftung mehr, das Ergebnis steht darunter.")),
    };
}
