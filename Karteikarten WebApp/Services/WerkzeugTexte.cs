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
        ["notenschnitt"] = T("EducationalApplication", new[]
        {
            "Der Notendurchschnitt-Rechner bildet aus mehreren Noten einen gewichteten Durchschnitt. Du trägst jede Note mit ihrer Gewichtung ein, zum Beispiel Klausur doppelt und Mitarbeit einfach, und siehst sofort das Ergebnis. Leere Zeilen werden ignoriert.",
            "So funktioniert es: Jede Note wird mit ihrer Gewichtung multipliziert, alle Produkte werden addiert und durch die Summe der Gewichte geteilt. Ohne unterschiedliche Gewichte entspricht das dem normalen Mittelwert. Das Ergebnis gilt für das deutsche Notensystem von 1 bis 6, bei dem kleinere Werte besser sind.",
            "Nützlich ist das Werkzeug vor Zeugnissen und für Studium und Ausbildung. Die Berechnung läuft in deinem Browser, deine Noten werden nicht gespeichert und nicht hochgeladen."
        },
            Q("Wie berechne ich einen gewichteten Notendurchschnitt?", "Multipliziere jede Note mit ihrer Gewichtung, addiere die Ergebnisse und teile durch die Summe aller Gewichte."),
            Q("Wird zwischen 1,4 und 1,5 gerundet?", "Der Rechner zeigt den genauen Wert. Wie gerundet wird, legt deine Schule oder Hochschule fest, meist auf eine Nachkommastelle."),
            Q("Speichert die Seite meine Noten?", "Nein. Alles wird nur im Browser berechnet und nicht an einen Server gesendet.")),

        ["schulnoten"] = T("EducationalApplication", new[]
        {
            "Mit dem Schulnoten-Werkzeug verwaltest du Fächer mit Haupt- und Nebenfach-Gewichtung. Du kannst klassische Noten von 1 bis 6 oder Oberstufenpunkte von 0 bis 15 verwenden und aus Profilen für Grundschule, Hauptschule, Realschule, Gymnasium und FOS oder eigenen Regeln wählen.",
            "Für Hauptfächer und Nebenfächer stellst du je einen Faktor ein, zum Beispiel doppelt für Hauptfächer. Der Gesamtschnitt wird daraus gewichtet berechnet. Bei „Eigene Regeln“ legst du die Formel für die Endnote selbst fest.",
            "So siehst du früh, wo sich eine Verbesserung am meisten lohnt. Alle Berechnungen passieren lokal in deinem Browser."
        },
            Q("Kann ich Oberstufenpunkte statt Noten verwenden?", "Ja. Du kannst zwischen Noten von 1 bis 6 und Punkten von 0 bis 15 wählen."),
            Q("Was bedeutet Hauptfach-Gewichtung?", "Hauptfächer zählen im Durchschnitt stärker, meist doppelt. Die Gewichtung kannst du je Fach anpassen."),
            Q("Sind die Ergebnisse offiziell?", "Nein. Es ist eine Orientierungshilfe. Verbindlich sind immer die Regeln deiner Schule.")),

        ["pomodoro"] = T("EducationalApplication", new[]
        {
            "Der Pomodoro-Timer unterstützt dich beim konzentrierten Lernen: Du arbeitest in festen Phasen, meist 25 Minuten, und machst danach eine kurze Pause. Ein Signalton meldet jeden Wechsel.",
            "Die Pomodoro-Technik hilft gegen Aufschieben, weil sich eine einzelne Phase überschaubar anfühlt. Nach vier Phasen folgt traditionell eine längere Pause von 15 bis 30 Minuten. Die Längen von Lern- und Pausenphase kannst du anpassen.",
            "Lass die Seite einfach in einem Tab geöffnet. Der Timer läuft im Browser, es wird nichts übertragen."
        },
            Q("Wie lange dauert ein Pomodoro?", "Klassisch 25 Minuten Arbeit und 5 Minuten Pause. Du kannst beides einstellen."),
            Q("Was ist nach vier Durchgängen?", "Dann macht man eine längere Pause, zum Beispiel 15 bis 30 Minuten."),
            Q("Funktioniert der Timer im Hintergrund?", "Ja, solange der Tab geöffnet bleibt. Manche Browser bremsen Hintergrund-Tabs leicht, das Signal kann dann wenige Sekunden später kommen.")),

        ["rechnen"] = T("UtilitiesApplication", new[]
        {
            "Dieses Werkzeug löst die häufigsten Prozentaufgaben: Prozentwert, Prozentsatz und Grundwert berechnen sowie Dreisatz-Aufgaben lösen. Du gibst zwei bekannte Werte ein und erhältst den dritten.",
            "Die Grundformel lautet: Prozentwert = Grundwert × Prozentsatz ÷ 100. Daraus lassen sich die anderen beiden Größen ableiten. Beim Dreisatz wird ein bekanntes Verhältnis auf einen neuen Wert übertragen, zum Beispiel „5 Stück kosten 12 €, was kosten 8 Stück?“.",
            "Ideal für Rabatte, Mehrwertsteuer, Schulaufgaben und Alltagsrechnungen. Alles wird direkt im Browser gerechnet."
        },
            Q("Wie berechne ich Prozent von einem Wert?", "Grundwert mal Prozentsatz geteilt durch 100. 20 % von 150 sind 150 × 20 ÷ 100 = 30."),
            Q("Wie rechne ich einen Rabatt aus?", "Rechne den Prozentwert aus und ziehe ihn vom Preis ab. Bei 25 % auf 80 € sind das 20 €, der neue Preis ist 60 €."),
            Q("Was ist ein Dreisatz?", "Ein Verfahren, bei dem du aus einem bekannten Verhältnis auf einen neuen Wert schließt, in drei Schritten.")),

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

        ["einheiten"] = T("UtilitiesApplication", new[]
        {
            "Der Einheitenumrechner wandelt Längen, Gewichte, Volumen, Temperaturen und Datenmengen ineinander um. Du wählst die Größe, gibst einen Wert ein, wählst Ausgangs- und Zieleinheit und siehst das Ergebnis direkt.",
            "Bei Datenmengen wird zwischen dezimalen Einheiten (KB, MB, GB mit Faktor 1000) und binären Einheiten (KiB, MiB, GiB mit Faktor 1024) unterschieden. Das erklärt, warum eine Festplatte im Betriebssystem kleiner erscheint als auf der Verpackung. Temperaturen lassen sich zwischen Celsius, Fahrenheit und Kelvin umrechnen, bei Längen und Gewichten sind auch Zoll, Fuß, Meile, Unze und Pfund dabei.",
            "Das Werkzeug eignet sich für Schule, Studium, Küche und Technik. Die Berechnung läuft vollständig lokal."
        },
            Q("Was ist der Unterschied zwischen MB und MiB?", "1 MB sind 1.000.000 Byte, 1 MiB sind 1.048.576 Byte. Die binären Einheiten rechnen mit 1024."),
            Q("Wie rechne ich Celsius in Fahrenheit um?", "Multipliziere mit 1,8 und addiere 32. 20 °C sind 68 °F."),
            Q("Werden die Werte gespeichert?", "Nein, alle Umrechnungen laufen nur im Browser.")),

        ["zaehler"] = T("UtilitiesApplication", new[]
        {
            "Der Zeichen- und Wortzähler zeigt dir beim Tippen oder Einfügen sofort die Anzahl der Zeichen, Wörter und Sätze sowie die geschätzte Lesezeit.",
            "Das hilft bei Hausarbeiten mit Vorgabe, bei Texten mit Zeichenlimit wie Bewerbungen, Social-Media-Beiträgen oder Meta-Beschreibungen und bei Vorträgen, deren Länge du abschätzen willst. Zeichen werden mit und ohne Leerzeichen gezählt.",
            "Dein Text bleibt in deinem Browser und wird nicht an einen Server gesendet."
        },
            Q("Zählt der Zähler Leerzeichen mit?", "Ja, und die Zahl ohne Leerzeichen wird zusätzlich ausgewiesen."),
            Q("Wie wird die Lesezeit berechnet?", "Aus der Wortanzahl, bei einer durchschnittlichen Lesegeschwindigkeit von etwa 200 Wörtern pro Minute."),
            Q("Ist mein Text privat?", "Ja. Er wird nur lokal verarbeitet.")),

        ["qr"] = T("UtilitiesApplication", new[]
        {
            "Der QR-Code-Generator erstellt aus einem Text oder Link einen QR-Code, den du als PNG-Bild speichern kannst. Das ist praktisch für Flyer, Visitenkarten, Präsentationen oder zum schnellen Teilen eines Links mit dem Handy.",
            "Gib einfach die Adresse oder den Text ein, der Code entsteht sofort. Teste ihn vor dem Drucken mit der Kamera deines Handys. Für eine zuverlässige Erkennung sollte der Code mindestens etwa 2 × 2 Zentimeter groß sein und hohen Kontrast haben.",
            "Die Erzeugung passiert im Browser, deine Inhalte werden nicht hochgeladen. Der Dienst ist kostenlos und ohne Konto nutzbar."
        },
            Q("Verfällt ein QR-Code?", "Nein. Der Code enthält den Inhalt direkt. Nur wenn er auf eine Webseite zeigt, die verschwindet, führt er ins Leere."),
            Q("Darf ich den Code kommerziell nutzen?", "Ja, die erzeugten Bilder darfst du frei verwenden."),
            Q("Welche Größe ist sinnvoll?", "Für Drucksachen etwa 2 × 2 cm oder größer, mit dunklem Code auf hellem Grund.")),

        ["bildkonverter"] = T("MultimediaApplication", new[]
        {
            "Der Bildkonverter wandelt Bilder zwischen PNG, JPG und WebP um. Du wählst eine Datei aus, bestimmst das Zielformat und lädst das Ergebnis herunter.",
            "PNG eignet sich für Grafiken mit scharfen Kanten und Transparenz, JPG für Fotos mit kleiner Dateigröße, WebP erreicht oft die kleinsten Dateien bei guter Qualität. Bei JPG und WebP kannst du die Qualität einstellen, um Dateigröße und Bild gegeneinander abzuwägen.",
            "Die Umwandlung geschieht ausschließlich in deinem Browser. Deine Bilder werden nirgendwohin hochgeladen."
        },
            Q("Welches Format ist das beste?", "Für Fotos meist JPG oder WebP, für Logos und Screenshots PNG."),
            Q("Geht Transparenz verloren?", "Bei der Umwandlung nach JPG ja, weil JPG keine Transparenz kennt. PNG und WebP behalten sie."),
            Q("Werden meine Bilder hochgeladen?", "Nein, die Umwandlung läuft lokal im Browser.")),

        ["pdf"] = T("BusinessApplication", new[]
        {
            "Mit diesem Werkzeug fügst du mehrere PDF-Dateien zu einer zusammen oder extrahierst einzelne Seiten in eine neue Datei. So bereitest du Unterlagen für Bewerbungen, Abgaben oder Archive vor.",
            "Wähle die Dateien aus, lege die Reihenfolge fest und starte. Beim Teilen gibst du die gewünschten Seiten an, zum Beispiel 1-3 oder 2,5,8. Die neue Datei lädst du direkt herunter.",
            "Es findet kein Upload statt. Die PDFs werden in deinem Browser verarbeitet, deshalb eignet sich das Werkzeug auch für vertrauliche Dokumente."
        },
            Q("Wie füge ich PDFs zusammen?", "Dateien auswählen, Reihenfolge festlegen und zusammenfügen. Die neue Datei wird heruntergeladen."),
            Q("Kann ich einzelne Seiten herausziehen?", "Ja. Gib die Seitenzahlen oder Bereiche an, zum Beispiel 1-3,7."),
            Q("Ist das sicher für vertrauliche Unterlagen?", "Die Dateien verlassen deinen Browser nicht, es gibt keinen Upload.")),

        ["subnetz"] = T("DeveloperApplication", new[]
        {
            "Der Subnetzrechner berechnet aus einer IP-Adresse mit CIDR-Präfix, zum Beispiel 192.168.1.0/24, alle wichtigen Werte: Netzadresse, Broadcast-Adresse, Subnetzmaske, erste und letzte nutzbare Adresse sowie die Anzahl der Hosts. Er unterstützt IPv4 und IPv6.",
            "Das CIDR-Präfix gibt an, wie viele Bits der Adresse zum Netzanteil gehören. Bei /24 sind es 24 Bit, damit gibt es 256 Adressen, von denen 254 für Geräte nutzbar sind, weil Netz- und Broadcast-Adresse reserviert sind. Je kleiner das Präfix, desto größer das Netz.",
            "Das Werkzeug ist ideal für Netzwerktechnik in Ausbildung und Studium, für Prüfungen wie CCNA und für die Planung von Heim- und Firmennetzen."
        },
            Q("Wie viele Hosts hat ein /24-Netz?", "Es gibt 256 Adressen, davon 254 nutzbare Hosts. Netzadresse und Broadcast sind reserviert."),
            Q("Was bedeutet CIDR?", "Classless Inter-Domain Routing. Das Präfix nach dem Schrägstrich nennt die Zahl der Netzbits."),
            Q("Kann ich auch IPv6 berechnen?", "Ja, der Rechner unterstützt IPv4 und IPv6.")),

        ["zahlensysteme"] = T("EducationalApplication", new[]
        {
            "Der Zahlensystem-Rechner wandelt Zahlen zwischen Dual (binär), Oktal, Dezimal und Hexadezimal um. Du gibst den Wert in einem System ein und siehst ihn sofort in allen anderen.",
            "Computer rechnen im Dualsystem mit nur 0 und 1. Hexadezimal fasst jeweils vier Bit zu einer Ziffer von 0 bis F zusammen und ist deshalb in der Informatik beliebt, zum Beispiel bei Farbwerten, Speicheradressen und MAC-Adressen. Beispiel: Dezimal 255 ist dual 11111111 und hexadezimal FF.",
            "Das Werkzeug hilft beim Lernen und beim Prüfen eigener Rechnungen in Informatik, Elektrotechnik und Ausbildung."
        },
            Q("Wie wandle ich dezimal in dual um?", "Teile die Zahl wiederholt durch 2 und notiere die Reste, von unten nach oben gelesen ergeben sie die Dualzahl."),
            Q("Was bedeutet hexadezimal?", "Ein System zur Basis 16 mit den Ziffern 0 bis 9 und A bis F."),
            Q("Warum nutzt man Hex in der Informatik?", "Weil eine Hexziffer genau vier Bit darstellt und Werte kompakter lesbar sind als lange Binärzahlen.")),

        ["base64"] = T("DeveloperApplication", new[]
        {
            "Base64 ist ein Verfahren, um beliebige Daten als Text aus 64 sicheren Zeichen darzustellen. Dieses Werkzeug kodiert Text nach Base64 und dekodiert Base64 zurück in lesbaren Text.",
            "Base64 wird zum Beispiel in E-Mails, in Datenadressen (data-URLs), in JSON-Webtokens und bei der Übertragung von Binärdaten über textbasierte Protokolle verwendet. Wichtig: Base64 ist eine Kodierung und keine Verschlüsselung. Jeder kann den Inhalt zurückwandeln, es schützt keine Geheimnisse.",
            "Umlaute und Sonderzeichen werden als UTF-8 verarbeitet. Die Umwandlung läuft lokal in deinem Browser."
        },
            Q("Ist Base64 eine Verschlüsselung?", "Nein. Es ist nur eine Darstellung der Daten und jederzeit umkehrbar."),
            Q("Warum endet Base64 oft mit =?", "Das Gleichheitszeichen füllt die Länge auf ein Vielfaches von vier Zeichen auf."),
            Q("Funktionieren Umlaute?", "Ja, Text wird als UTF-8 kodiert und dekodiert.")),

        ["json"] = T("DeveloperApplication", new[]
        {
            "Der JSON-Formatter prüft JSON auf Fehler, formatiert es übersichtlich mit Einrückung oder verdichtet es auf eine Zeile. So findest du fehlende Kommas oder Klammern schnell.",
            "JSON ist das häufigste Austauschformat für Web-APIs und Konfigurationsdateien. Schlüssel und Texte müssen in doppelten Anführungszeichen stehen, Kommentare und nachgestellte Kommas sind nicht erlaubt. Der Formatter meldet dir, wo die Syntax bricht.",
            "Deine Daten bleiben im Browser. Das ist wichtig, wenn du mit Zugangsdaten oder internen Daten arbeitest."
        },
            Q("Warum ist mein JSON ungültig?", "Häufige Ursachen sind einfache statt doppelte Anführungszeichen, nachgestellte Kommas oder fehlende Klammern."),
            Q("Wozu dient das Verdichten?", "Es entfernt Leerzeichen und Zeilenumbrüche und spart Platz, etwa für Übertragungen."),
            Q("Werden meine Daten gesendet?", "Nein, die Prüfung läuft lokal.")),

        ["hash"] = T("SecurityApplication", new[]
        {
            "Der Hash-Rechner berechnet aus einem Text den Hashwert mit SHA-1, SHA-256, SHA-384 oder SHA-512. Ein Hash ist ein eindeutiger Fingerabdruck der Eingabe mit fester Länge.",
            "Schon eine winzige Änderung am Text ergibt einen völlig anderen Hash, und aus dem Hash lässt sich der Text nicht zurückrechnen. Hashes dienen zur Prüfung der Integrität von Dateien und Daten. SHA-1 gilt als unsicher und sollte nur noch zum Vergleich genutzt werden, SHA-256 und länger sind der aktuelle Standard.",
            "Für das Speichern von Passwörtern reichen einfache Hashes nicht, dafür braucht man spezielle Verfahren mit Salt wie bcrypt oder Argon2. Die Berechnung hier läuft lokal in deinem Browser."
        },
            Q("Kann man einen Hash umkehren?", "Nein. Ein Hash ist eine Einwegfunktion und lässt sich nicht zurückrechnen."),
            Q("Welcher Hash ist heute sicher?", "SHA-256 oder länger. SHA-1 gilt als unsicher."),
            Q("Kann ich damit Passwörter speichern?", "Besser nicht. Für Passwörter nutzt man langsame Verfahren mit Salt, etwa bcrypt oder Argon2.")),

        ["passwort"] = T("SecurityApplication", new[]
        {
            "Der Passwort-Generator erstellt zufällige Passwörter mit 8 bis 64 Zeichen. Du wählst, ob Großbuchstaben, Kleinbuchstaben, Ziffern und Sonderzeichen vorkommen sollen. Aus jeder gewählten Gruppe ist mindestens ein Zeichen enthalten.",
            "Die Stärke wird in Bit angegeben: Länge mal Logarithmus zur Basis 2 der Anzahl möglicher Zeichen. Jedes zusätzliche Bit verdoppelt die Zahl der Möglichkeiten. Ab etwa 80 Bit gilt ein Passwort als stark. Mit der Option für verwechselbare Zeichen fallen 0, O, l, 1 und I weg, damit sich das Passwort leichter abtippen lässt.",
            "Der Zufall kommt aus crypto.getRandomValues, dem kryptografisch sicheren Zufallsgenerator deines Browsers. Die Passwörter werden nur in deinem Browser erzeugt, nicht gespeichert und nicht übertragen."
        },
            Q("Wie lang sollte ein Passwort sein?", "Mindestens 12, besser 16 Zeichen. Länge bringt mehr Sicherheit als zusätzliche Sonderzeichen."),
            Q("Was bedeutet die Angabe in Bit?", "Sie misst, wie viele Möglichkeiten ein Angreifer durchprobieren müsste. 80 Bit sind rund 1,2 Quadrillionen Möglichkeiten, eine Zahl mit 25 Stellen."),
            Q("Wird mein Passwort gespeichert?", "Nein. Es entsteht nur im Browser und verschwindet, sobald du die Seite verlässt. Zum Aufbewahren eignet sich ein Passwortmanager wie Bitwarden oder KeePass.")),

        ["regex"] = T("DeveloperApplication", new[]
        {
            "Mit dem Regex-Tester prüfst du reguläre Ausdrücke live. Du gibst das Muster und einen Testtext ein und siehst sofort alle Treffer hervorgehoben. Mit Flags wie g (alle Treffer) oder i (Groß-/Kleinschreibung ignorieren) steuerst du die Suche.",
            "Reguläre Ausdrücke beschreiben Textmuster, zum Beispiel \\d{4} für vier Ziffern, [A-Z] für Großbuchstaben oder ^ und $ für Anfang und Ende. Mit Klammern bildest du Gruppen, um Teile eines Treffers herauszuziehen. Das Werkzeug nutzt die Regex-Engine von JavaScript, einzelne Funktionen können sich daher von anderen Sprachen wie Python oder PHP unterscheiden.",
            "Der Test läuft komplett lokal, dein Text wird nicht übertragen."
        },
            Q("Was bedeutet \\d in einem regulären Ausdruck?", "Eine Ziffer von 0 bis 9."),
            Q("Wie finde ich alle Treffer?", "Trage das Flag g ein, dann werden alle Vorkommen markiert."),
            Q("Gelten die Muster auch in Python oder PHP?", "Meist ja, aber Details wie Lookbehind oder benannte Gruppen können abweichen.")),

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
