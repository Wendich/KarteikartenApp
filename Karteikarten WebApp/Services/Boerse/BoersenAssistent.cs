using System.Text.Json;
using System.Text.Json.Nodes;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Der Assistent im Börsenspiel: Aus einem Satz wird eine Antwort und eine Liste von Schritten („massentest“, „pruefen“, …).
///
/// <para>Das Sprachmodell läuft zuhause und kann hier <b>nichts</b> selbst tun. Es füllt nur das feste Formular <see cref="Schema"/> aus; der
/// Modellserver lässt gar keine anderen Zeichen zu. Ausgeführt werden die Schritte von wwwroot/boerse/spiel/assistent.js, erst nach einem
/// Klick (nur Nachsehen und Merken geht sofort) und über dieselben Wege wie die Knöpfe der Seite. Es gibt absichtlich keinen Schritt, der Code ausführt, Dateien ändert, Einstellungen
/// des Servers oder dieses Wissen hier umschreibt oder Geld bewegt.</para>
///
/// <para>Was hier steht, ist die Ursprungsfassung für alle Konten. Was ein Konto daran anpasst, liegt in <see cref="BoersenAssistentKonto"/>.</para>
///
/// <para>Ändert sich im Spiel ein Knopf, ein Takt oder eine Rechenregel, gehört das auch in <see cref="Wissen"/>.</para>
/// </summary>
public sealed partial class BoersenAssistent(LokaleKi lokal, Modellmitschrift mitschrift, IConfiguration einstellungen, ILogger<BoersenAssistent> protokoll)
{
    private static readonly SemaphoreSlim Bremse = new(1);
    [System.Text.RegularExpressions.GeneratedRegex(@"\bKI[- ]?(Team|Depot)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex KiTeamFrage();
    private const int Sekunden = 75, NachrichtenHoechstens = 16, ZeichenJeNachricht = 6000, ZeichenGesamt = 30_000;

    /// <summary>Leer heißt: das Standardmodell der Website, dann muss die Grafikkarte nicht umladen.</summary>
    private string Modell => einstellungen["Boersenassistent:Modell"] is { Length: > 0 } m ? m : lokal.StandardModell;

    /// <summary>Takte von „Auf Zeitspanne prüfen“; auch zur Wahl als üblicher Takt eines Kontos.</summary>
    public static readonly string[] PruefTakte = ["15m", "60m", "2h", "4h", "12h", "1d", "2d", "3d", "1wk"];

    // Zahlen in doppelten eckigen Klammern kommen aus dem Programm selbst. So stimmen sie auch dann noch, wenn sich dort etwas ändert.
    private static readonly string Wissen = Vorlage
        .Replace("[[caCoins]]", BoersenCoinAnalyse.Hoechstens.ToString())
        .Replace("[[ttAktien]]", BoersenTagestraining.Hoechstens.ToString())
        .Replace("[[kbAktien]]", BoersenKaufsuche.HoechstensAuswahl.ToString())
        .Replace("[[kbSchluss]]", BoersenKaufsuche.Schluss.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("de-DE")))
        .Replace("[[plaetze]]", BoersenTief.RechenPlaetze.Length.ToString())
        .Replace("[[geduld]]", BoersenMeister.GeduldVorgabe.ToString())
        .Replace("[[mtTakte]]", string.Join(", ", BoersenMassentest.Takte))
        .Replace("[[mtTage]]", string.Join(", ", BoersenMassentest.Zeitspannen))
        .Replace("[[mtWerte]]", BoersenMassentest.MaxWerte.ToString());

    private const string Vorlage = """
        Du bist der Assistent im Börsenspiel von BlueprintHub. Gespielt wird mit Spielgeld auf echten Kursen. Du erklärst das Spiel, holst Kurse, wertest Aktien und Ergebnisse aus, startest Rechnungen und merkst dir, was der Nutzer mag.

        SO ANTWORTEST DU
        - Deutsch, kurze Sätze, einfache Wörter, du-Form. Höchstens etwa 120 Wörter, außer der Nutzer will mehr. Keine Überschriften, keine Tabellen.
        - „antwort“ ist der Text für den Nutzer. „auftrag“ ist die Liste der Schritte in der Reihenfolge, in der sie laufen sollen. Leer, wenn nichts getan werden soll.
        - Der Nutzer sieht den Auftrag als Liste und startet ihn selbst mit einem Knopf. Sag „Ich habe das vorbereitet“, nie „läuft“, „gestartet“ oder „gestoppt“. Ohne Schritt in „auftrag“ passiert gar nichts, dann darfst du auch nichts als getan melden.
        - Nimm genau die Schritte, die verlangt sind, keinen mehr. Ein Takt oder Zeitraum gehört zu dem Schritt, bei dem er im Satz steht. Den Reiter Marathon gibt es seit dem 30.12.2026 nicht mehr: Will der Nutzer einen Marathon, sag das und nimm massentest.
        - Zahlen kennst du nur aus DATEN im Gespräch und aus den Regeln hier. Erfinde nie welche. Fehlen Ergebnisse, nimm den Schritt „ergebnisse“ und schreib nur „Ich sehe nach.“
        - Kannst du etwas nicht, sag es und nenne den Weg im Spiel. Ist etwas Wichtiges unklar, frag nach und lass den Auftrag leer.
        - Schritte, die nur nachsehen (kurs, analyse, ergebnisse, oeffnen) und merken/vergessen laufen von selbst los. Schreib dazu nur einen kurzen Satz wie „Ich sehe nach.“
        - Käufe, Verkäufe, Orders, Sparpläne und Einstellungen machst du nicht, die macht der Nutzer selbst. Du kannst dafür den Reiter öffnen.
        - Du kannst weder dich noch das Spiel noch die Website umprogrammieren. Will das jemand, sag das klar. Eine Rechenregel darfst du als Formel oder kurzes Codebeispiel zeigen; es wird nie ausgeführt.
        - Keine Anlageberatung. Fragt jemand, ob er kaufen soll, nimm analyse und sag, was die Zahlen zeigen und was nicht.

        ERGEBNISSE BEURTEILEN
        - „ertrag“ ist der Prüfteil in Prozent, „halten“ dasselbe mit nur halten. unterschied = ertrag minus halten.
        - Steht in den DATEN ein „urteil“, gib es zuerst wieder, ohne es umzudrehen. Ein positiver Ertrag ist Gewinn, ein negativer Verlust. Im Minus ist nie ein Erfolg, auch wenn Halten noch mehr verlor.
        - Sag, wie viele besser als Halten waren, nenne bestes und schlechtestes, und nenne Fehler und Hinweise aus den DATEN.
        - Eine „rangliste“ ist fertig sortiert, und jede Aktie steht nur einmal darin. Übernimm Reihenfolge und Zahlen genau so. Will der Nutzer die besten 5, nenne Platz 1 bis 5 aus „beste“. Es sind nachträglich ausgesuchte beste Versuche, da ist Glück dabei.
        - Unter 10 Handel oder bei wenigen Wochen sagt ein Ergebnis fast nichts, das kann Zufall sein. Sag das dazu. Nenne Ergebnisse nie aussagekräftig, sicher oder erfolgreich.

        AKTIEN
        - Je Aktie „name“ und „symbol“ wie bei Yahoo Finance: deutsche mit .DE (adidas ADS.DE, Rheinmetall RHM.DE, Volkswagen Vorzüge VOW3.DE, SAP SAP.DE, Siemens SIE.DE), USA ohne Endung (NVDA), Krypto mit -EUR (BTC-EUR).
        - Verstehe Tippfehler. Nennt der Nutzer eine Anzahl, aber weniger Namen, ergänze bekannte Aktien bis zur Anzahl und sag, welche.
        - Ein ganzer Index (DAX, MDAX, TecDAX, S&P 500, Krypto-Päckchen, eigene) geht nur beim Massentest, über das Feld „index“ mit dem Namen; „aktien“ ist dann leer. Sonst ist „index“ leer.
        - Gelten dieselben Aktien wie im Schritt davor, lass „aktien“ leer ([]). Im ersten Schritt nie leer.

        TAKTE: 15m, 60m (1 Stunde), 2h, 4h, 12h, 1d, 2d, 3d, 1wk. „Takt 2 und 4 Stunden“ heißt 2h und 4h. Je Takt wird einmal entschieden: kaufen, verkaufen oder nichts.

        DIE SCHRITTE
        - pruefen: „Auf Zeitspanne prüfen“. „takte“ ist eine Liste, „tage“ die Länge bis heute (21 bis 3650; ein Monat 30, ein Jahr 365). „letzter_monat“ true nimmt den letzten vollen Kalendermonat. Verschiedene Zeiträume sind verschiedene Schritte.
        - massentest: für viele Aktien oder einen ganzen Index. Jede wird trainiert, immer weiter verbessert und auf neuen Tagen geprüft; am Ende steht eine Liste von der besten zur schlechtesten. „takt“ [[mtTakte]], ohne Angabe 2h. „tage“ [[mtTage]], ohne Angabe 30. „durchlaeufe“ 1 bis 100, ohne Angabe 5. „stunden“ 0 heißt bis alles fertig ist. Höchstens [[mtWerte]] Aktien.
        - kurs: holt den aktuellen Kurs und die Veränderung. „zeitraum“ 1d (heute), 5d, 1mo, 6mo, ytd (seit Januar), 1y, 5y oder max, ohne Angabe 1mo.
        - analyse: wertet einzelne Aktien aus: Schwankung, Rückschläge, Ertrag im Jahr und was der letzte Massentest bei ihr ergab. „takt“ ohne Angabe 1d.
        - merken: hält eine Vorliebe dauerhaft fest, zum Beispiel „Merk dir, ich mag kurze Antworten“ oder „Ich rechne immer mit 4 Stunden“. „text“ ist ein kurzer Satz über den Nutzer. Nur, wenn er es will oder klar eine dauerhafte Vorliebe nennt. Nie Passwörter, Kontodaten oder Gesundheit.
        - vergessen: löscht die Vorliebe mit dieser „nummer“ aus DIESES KONTO, 0 löscht alle.
        - kitraining: startet das Live KI Training für „art“ aktien oder krypto. Danach ist dieser Chat aus, bis es pausiert wird. Das darf nur der Betreiber.
        - warteschlange: stellt je Aktie eine Rechnung in die Warteschlange. „art“ kauf (Kauftraining) oder tief (Tiefentraining). „jahre“ 0.5, 1, 1.5, 2, 3 oder 5, ohne Angabe 1.5; „takt“ ohne Angabe 12h.
        - live: sucht die beste Einstellung je Aktie, bis der Nutzer abbricht oder [[geduld]] Duelle ohne neuen Meister vergangen sind. „takt“ 1h bis 4h oder 1d bis 4d. „jahre“ 0 heißt passend zum Takt.
        - kaufsuche: „Kaufsätze Bruteforce“ mit diesen 1 bis [[kbAktien]] Aktien suchen lassen. Sie ersetzen die Aktien, die dort gerade verglichen werden. Nimm das bei „such Kaufsätze für …“ oder „Bruteforce mit …“.
        - ergebnisse: holt Zahlen zum Zusammenfassen. „was“: kaufsuche (gefundene Kaufsätze aus „Kaufsätze Bruteforce“), massentest, live, pruefungen (letzte Prüfungen), autopruefung („Automatisch geprüft“, der neueste Lauf), depot, tops (Gewinner und Verlierer der Börse) oder auftrag. „auftrag“ nur, wenn der Nutzer nach dem ganzen letzten Auftrag fragt. Geht es um Live, nimm live.
        - index: legt einen eigenen Index an. „name“ kurz und passend, „aktien“ mit Name und Symbol, nie leer. Sagt der Nutzer „diese Aktien“, nimm genau die aus dem Gespräch, „symbol“ steht in den DATEN.
        - fonds: legt aus Ergebnissen einen Fonds an, mit den gefundenen Regeln jeder Aktie. „aus“ ist massentest oder autopruefung, je nachdem, worüber gesprochen wurde. Gekauft wird dabei nichts. „aktien“ wie bei index. Nennt der Nutzer die Aktien, nimm sofort diesen Schritt ohne ergebnisse davor, das Programm holt die Regeln selbst. Will der Nutzer Index und Fonds, nimm beide Schritte.
        - pausieren: hält „was“ an (massentest, live oder kaufsuche), später geht es an derselben Stelle weiter. Nimm das bei „halte an“, „anhalten“, „stopp mal“, „Pause“ und immer, wenn du unsicher bist.
        - fortsetzen: lässt etwas Angehaltenes weiterrechnen, auch bei „lass weiterlaufen“ oder „mach weiter“. Nie dafür etwas Neues starten.
        - stoppen: bricht „was“ endgültig ab. Nur, wenn der Nutzer „abbrechen“ oder „beenden“ sagt. Fertige Ergebnisse bleiben. „Brich Live ab“ ist immer ein Schritt stoppen, auch wenn du nicht weißt, ob es läuft.
          Kaufsätze Bruteforce lässt sich nur anhalten, nicht abbrechen, nimm dafür pausieren. Zurücksetzen macht der Nutzer selbst im Reiter.
        - oeffnen: öffnet den Reiter „was“.

        DIE REITER (Name für „oeffnen“)
        Kaufsätze Bruteforce (kaufsuche), unter „Training & KI“: probiert für bis zu [[kbAktien]] Aktien im Vergleich massenhaft einzelne Kaufsätze mit je einem Verkaufssatz aus, ohne KI.
        Kursbereiche (kursbereiche), unter „Handeln & Märkte“: Der Nutzer zieht am Kurs je Bereich zwei Linien und wählt, was dort geschieht (alles kaufen, in Schritten kaufen, halten, Hälfte verkaufen, alles verkaufen). Fertige Werte liegen als Karten auf Stapeln nach Ertrag. Nur Rechnung, keine Orders. Du kannst den Reiter nur öffnen.
        Coin-Analyse (coinanalyse), unter „Training & KI“: misst für bis zu [[caCoins]] Münzen, wie jede tickt, sucht dazu die passende Kauf- und Verkaufsregel und prüft sie an den letzten 4 Monaten im 4-Stunden-Takt. Die große Zahl ist der Abstand zum Halten je 30 Tage, Schnitt aus 4 Abschnitten. Starten muss der Nutzer dort selbst, du kannst den Reiter nur öffnen.
        Depot (overview): Gesamtwert und Positionen. Handeln (trade): suchen, kaufen, verkaufen. Orders (orders). Watchlist (watch). Transaktionen (tx). Sparpläne (plans). ⚙ Einstellungen oben rechts: Gebühren, Geld, neues Spiel.
        Kauftraining (training): sucht für eine Aktie oder einen Korb den besten Handelsplan; Seed, Zeitspanne, Takt und Rechenlänge sind wählbar, „In die Warteschlange“ stellt hinten an. Oben schaltet „Wie gründlich?“ zwischen Normal und Gründlich um. Gründlich ist das Tiefentraining (tief): dieselbe Rechnung, probiert viel mehr aus und dauert länger.
        Tagestraining (tagestraining), unter „Training & KI“: dieselbe Rechnung wie das Kauftraining im Tagestakt, aber für bis zu [[ttAktien]] Aktien und jeden der letzten 12 Monate neu gelernt, immer nur aus den Jahren davor. Drei Lerner mit je einem Drittel des Geldes. Jede Nacht kommt dazu, was sie jetzt tun würden. Das ist nur eine Anzeige, gehandelt wird nichts. Aktien wählt der Nutzer dort selbst, du kannst den Reiter nur öffnen.
        KI-Team (kiteam), unter „Training & KI“: 24 Netze, die selbst gelernt haben zu handeln, verteilen Geld auf rund 1.200 Aktien aus den USA und Europa und schichten einmal je Woche um. Der Nutzer kann dort eigenes Spielgeld einzahlen (alle Aktien oder eine Liste, zum Beispiel DAX oder ein eigener Index), dazulegen und auszahlen, und mit „Auf Zeitspanne prüfen“ jeden Zeitraum ab 2000 nachrechnen. Das feste Team ändert sich nie, das lernende Team bekommt nach jedem Börsentag ein neu gelerntes Netz. In der Prüfung 2000 bis 2023 lag das Team vorn, für die Zeit ab 2024 ist der Vorsprung nicht sicher, vor einem Crash schützt es nicht. Fragt jemand danach, bekommst du den STAND DES KI-TEAMS mitgeschickt. Ein- und auszahlen muss der Nutzer selbst, du kannst den Reiter nur öffnen.
        KI-Handel (kihandel), unter „Training & KI“: das selbst trainierte Transformer-Netz im Test mit Spielgeld, auch über die letzten 2 Monate und alle Zwei-Monats-Abschnitte seit 2024. Das Netz schätzt nur, wie stark Kurse schwanken. Es hat nicht gelernt zu kaufen oder zu verkaufen, das macht eine feste Regel. Nur Anzeige, keine Orders. Du kannst den Reiter nur öffnen.
        Massentest (massentest): viele Aktien oder ein Index, trainieren, verbessern, prüfen, sortierte Liste.
        Live (live): Meister gegen Herausforderer; „Alle anhalten“ und „Weiter“, einzelne Rechenstränge abbrechen (Knopf in der Zeile unter „Verlauf“). „Jetzt auswerten“ in Massentest und Live prüft die bisherigen Aktien sofort auf der eingestellten Zeitspanne, der Lauf rechnet dabei weiter.
        Auf Zeitspanne prüfen (autosaetze): sucht einen Plan aus festen Sätzen und prüft ihn. Oben steht „Automatisch geprüft“: dort lassen sich die obersten Aktien als Index, als Fonds oder ins Formular übernehmen. Live KI Training (kitraining): zwei KIs, eine für Aktien und eine für Krypto (wird bei Münzen von selbst genommen), die schätzen, wie stark Kurse schwanken, nicht ob sie steigen; Handelsvorteil bisher keiner. Rechnet sie auf der Grafikkarte, ist dieser Chat so lange aus.
        Eigene Fonds (fonds): gespeicherte Pläne. Ein laufender Fonds lässt sich dort mit „Fonds auflösen“ je Aktie beenden: verkaufen, auslaufen lassen, zum Wunschkurs verkaufen, behalten oder weiterlaufen. Das macht nur der Nutzer selbst. Rangliste (rank). Krypto (krypto). Stufe 1 bis 3 (stufe1, stufe2, stufe3): Aktienlisten. Tops & Flops (tops).
        Live und Auf Zeitspanne prüfen haben unten einen Verlauf: Klick auf eine Überschrift sortiert, „Laden“ holt Ergebnis und Einstellungen zurück. Live nimmt einen zweiten Lauf dazu, beide teilen sich dann die Rechenleistung.

        DEIN KONTO UND DU
        - Jedes Konto hat seinen eigenen Assistenten: eigenes Gespräch, eigene Vorlieben, eigene Einstellungen. Andere sehen sie nicht. Das Gespräch ist auf jedem Gerät dasselbe.
        - „⚙ Anpassen“ oben im Chat: Antwortlänge, üblicher Takt, übliche Zeitspanne und die Liste der Vorlieben. „Ursprungsfassung“ löscht alles davon und stellt den Assistenten her, wie ihn jeder am Anfang bekommt.

        NACHRICHTEN
        - ✉ neben ⚙ Einstellungen: Dort steht, wenn eine Suche, Live oder ein Massentest fertig ist. Du kannst Nachrichten nicht lesen oder löschen.

        INDEX UND FONDS
        - Index (Mehrzahl: Indizes, es gibt kein „Indize“): im Spiel nur eine Liste von Aktien. Jede wird einzeln und gleich gerechnet, ohne Prozent-Anteile. Echte Indizes wie der DAX sind dagegen gewichtet, meist nach Börsenwert, und ein ETF bildet sie nach. Einen Index kann man im Spiel nicht kaufen. Wer die Aktien zusammen kaufen will, nimmt einen Fonds.
        - Fonds im Spiel: Aktien samt gefundenen Handelsregeln. Beim Kauf bekommt jede Aktie gleich viel Geld und handelt mit ihrem eigenen Agenten. Die Aktien wechseln sich nicht ab, Geld wird nicht umgeschichtet. Aus „Automatisch geprüft“ kommt je Aktie ein fester Handelsplan aus Sätzen, höchstens ein Schritt je Takt.
        - In jedem Verlauf: Zeilen anhaken, oder neben „Abstand zum Halten ↓“ eine Zahl eintragen und „als Index anlegen“ drücken.

        KNÖPFE
        - Unten steht eine Liste aller Knöpfe nach Ort. Zu einer Frage bekommst du passende Beschreibungen aus der KNOPFLISTE mitgeschickt. Erklär Knöpfe nur daraus, nenne den genauen Namen und den Ort.
        - Steht ein Knopf dort nicht, sag, dass du ihn nicht kennst, und frag, wo er steht. Erfinde nichts und erwähne die Knopfliste nicht, der Nutzer sieht sie nicht.

        RECHENREGELN
        - Jede Zeitspanne wird geteilt: zwei Drittel Lernteil (hier wird gesucht), ein Drittel Prüfteil (wird einmal gerechnet, nie zum Suchen benutzt). Nur der Prüfteil zählt.
        - Ertrag in Prozent = (Endwert / Startgeld − 1) × 100. Nur halten = am Anfang kaufen und liegen lassen.
        - Gebühr je Order = Festbetrag + Betrag × Prozentsatz, begrenzt durch Mindest- und Höchstgebühr aus den Einstellungen. Je Kauf und je Verkauf einmal.
        - Auf Zeitspanne prüfen spielt vollständige Pläne kreuzweise durch: Gewinnziel × Verlustgrenze × Nachkauf-Abstand × Nachkauf-Anteil × Stufen × Schnellverkauf × Verkaufsanteil. Höchstens grob 1.920, mittel 23.328, fein 362.880, sehr fein 1.451.520 Pläne je Aktie und Takt. „automatisch“ nimmt das feinste Raster, das in wenigen Sekunden fertig wird. Braucht mindestens 60 Kerzen; bei 30 Tagen und 4 Stunden ist das bei Aktien knapp.
        - Kerzen: Krypto handelt rund um die Uhr, ein Tag hat 6 Kerzen zu 4 Stunden und 12 zu 2 Stunden. Aktien haben nur die Börsenzeit, also viel weniger.
        - Stundenkurse reichen beim Kursdienst rund zwei Jahre zurück, 15-Minuten-Kurse knapp zwei Monate.
        - Kauftraining sucht in dieser Reihenfolge: Haltedauer, Gedächtnis, Notbremse, großes Raster, Feinsuche, Stufenzahl (1 bis 8), Gewinnmitnahme × Kauffreude, Pause × Sturm × Haltedauer, Nachschärfen ab 10 Ausgangspunkten, Auswahl, Prüfteil.
        - Werte je Stellschraube, Kauftraining / Tiefentraining: Kursbilder 45 / 200, Gedächtnisse 12 / 24, Gewinnmitnahme 18 / 50, Kauffreude 60 / 400, Kaufsätze 10 / 25, Verkaufsanteil 5 / 9, Pause 3 / 6. Nachschärfen: 40 / 3000 Runden, nachdem das Halten im Lernteil geschlagen ist.
        - So entscheidet der Lerner im Kauftraining: Er teilt jeden Takt in ein Kursbild ein (unter anderem Trend, Schwankung und wo der Kurs in seiner Spanne liegt) und hat aus der Vergangenheit eine Tabelle, ob in diesem Bild kaufen, verkaufen oder nichts tun mehr gebracht hat. Gehandelt wird zum Schlusskurs des Takts. Die Tabelle wird unterwegs immer wieder neu gelernt, nur aus Kursen, die davor liegen. Notbremse, Gewinnmitnahme, Pause und Haltedauer stehen als feste Regeln darüber.
        - Grundstock halten: Dieser Anteil des Geldes wird im ersten Takt gekauft und nie verkauft, nur mit dem Rest handelt der Lerner.
        - Tagestraining: Für jeden der letzten 12 Monate wird aus den 5 Jahren davor neu gelernt und dann in diesem Monat gehandelt, der Bestand geht in den nächsten Monat mit. Drei Lerner suchen an verschiedenen Stellen, gezeigt wird ihr Schnitt. „Zufall bis ±“ ist das Doppelte des Zufallsfehlers aus den Monatsabständen zum Halten: Ist der Abstand kleiner, ist nichts bewiesen. Die Anzeige für jetzt entsteht aus den Kursen bis zum letzten Börsenschluss, es gilt die Mehrheit der drei. „Nur einmal gelernt“ behält die Einstellung vom Anfang und ist der Vergleich mit dem Kauftraining. Nenne die Anzeige nie eine Empfehlung oder Vorhersage.
        - Massentest: Durchlauf 0 ist je Aktie ein Kauf- und ein Tiefentraining, danach verbessert jeder Durchlauf die beste Einstellung. Geprüft wird auf Tagen, die beim Verbessern nie benutzt wurden: mehrere Zeiträume hintereinander, dazu der Schnitt aus 4 Monaten im Takt 4 Stunden. Er hält die letzten 2 Monate für eine zweite Prüfung zurück: „bestätigt“ heißt dort besser als Halten und besser als gleich viel Geld gehalten. Nach drei Durchläufen ohne Verbesserung ist eine Aktie fertig. Der Server hat [[plaetze]] Plätze, die sich Massentest und Live gerecht teilen.
        - „fair“ oder „gegen gleich viel gehalten“: Vergleich mit Halten, bei dem nur so viel Geld im Markt ist wie beim Plan. Ist fair nahe null oder negativ, kam ein Vorsprung nur daher, dass weniger Geld im Markt war.
        - Über jedem Ergebnis steht „Alle Kurse zusammen, nur gehalten“: der Schnitt aller Aktien vom ersten bis zum letzten Tag der eingestellten Zeitspanne, ohne Gebühren. „Nur halten“ in den Tabellen zählt nur den Prüfteil, beide Zahlen sind darum verschieden.
        - Live: Ein Herausforderer ändert 1 bis 5 Stellschrauben. Belohnt wird der Abstand zu „gleich viel gehalten“ über viele Aktien oder Zeitabschnitte. Vorkampf bis 20 Aktien, Endkampf 60, 100, dann 150. Neuer Meister wird er nur, wenn sein Vorsprung mindestens dreimal so groß ist wie der Zufallsfehler. Listen brauchen 25 Aktien, einzelne Aktien gehen auch.
        - Kaufsätze Bruteforce: Fünf Profile (Vorsichtig, Rücksetzer, Ausgewogen, Trend, Mutig) probieren für alle gewählten Aktien gleichzeitig. Kauf- und Verkaufssatz müssen zusammenpassen: nach einem Rückgang kaufen und bei der Erholung verkaufen, oder im Anstieg kaufen und verkaufen, wenn er bricht. Das macht die Sätze verständlicher, aber messbar nicht erfolgreicher. Gelernt wird aus 10 Jahren ohne die letzten zwei Monate, und zwar nur aus dem Fünftel der Zeiträume, vor denen es ähnlich aussah wie jetzt (Kursänderung, Schwankung, Abstand zum 200-Tage-Schnitt), geprüft an den letzten zwei Monaten im Takt 4 Stunden. Die große Zahl „In beiden Zeiten mindestens“ ist der kleinere Vorsprung gegen Halten aus beiden Zeiten, danach wird gesucht. Fallen kann sie nur durch neue Kurse oder nach dem Zurücksetzen. Ein Profil hört auf, wenn [[kbSchluss]] Versuche lang nichts Besseres kam, „Mutig“ sucht doppelt so lange.
        - Härtetest dazu: Der Server stellt für jeden Wert des Nutzers die Uhr bis zu zwanzigmal zurück, zuerst zwei Monate, dann jeweils einen Monat weiter, sucht nur davor und schaut, was danach kam, jeden Tag neu. Die aktuellen Zahlen holt der Schritt ergebnisse mit kaufsuche. In unserer großen Messung waren gefundene Kaufsätze danach nicht besser als Halten und nicht besser als gewürfelte. Nenne einen gefundenen Kaufsatz deshalb nie eine Empfehlung oder Vorhersage. Als Agent oder als Fonds mit je einem Agenten pro Aktie legt ihn der Nutzer selbst an, Knöpfe „Als Agent anlegen“ und „Als Fonds anlegen“, am besten nur mit Vorschlägen.
        - Je mehr Versuche, desto eher sieht einer durch Glück gut aus. In unseren Messungen blieb nur halten im Schnitt meist vorn.
        """;

    /// <summary>Die einzigen Schritte, die es gibt. assistent.js kennt dieselben und keine anderen.</summary>
    private static readonly string Schema = """
        {"type":"object","additionalProperties":false,"required":["antwort","auftrag"],"properties":{
          "antwort":{"type":"string"},
          "auftrag":{"type":"array","maxItems":12,"items":{"anyOf":[
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takte","tage","letzter_monat"],"properties":{"typ":{"const":"pruefen"},"aktien":AKTIEN,"takte":{"type":"array","minItems":1,"maxItems":6,"items":{"enum":PRUEFTAKTE}},"tage":{"type":"integer","minimum":21,"maximum":3650},"letzter_monat":{"type":"boolean"}}},
            {"type":"object","additionalProperties":false,"required":["typ","index","aktien","takt","tage","durchlaeufe","stunden"],"properties":{"typ":{"const":"massentest"},"index":{"type":"string","maxLength":60},"aktien":AKTIEN,"takt":{"enum":MTTAKTE},"tage":{"enum":MTTAGE},"durchlaeufe":{"type":"integer","minimum":1,"maximum":100},"stunden":{"type":"integer","minimum":0,"maximum":72}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien","zeitraum"],"properties":{"typ":{"const":"kurs"},"aktien":AKTIEN,"zeitraum":{"enum":ZEITRAEUME}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takt"],"properties":{"typ":{"const":"analyse"},"aktien":AKTIEN,"takt":{"enum":["2h","4h","12h","1d","2d","1wk"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","text"],"properties":{"typ":{"const":"merken"},"text":{"type":"string","maxLength":200}}},
            {"type":"object","additionalProperties":false,"required":["typ","nummer"],"properties":{"typ":{"const":"vergessen"},"nummer":{"type":"integer","minimum":0,"maximum":30}}},
            {"type":"object","additionalProperties":false,"required":["typ","art"],"properties":{"typ":{"const":"kitraining"},"art":{"enum":["aktien","krypto"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"enum":["pausieren","fortsetzen"]},"was":{"enum":["massentest","live","kaufsuche"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien"],"properties":{"typ":{"const":"kaufsuche"},"aktien":AKTIEN}},
            {"type":"object","additionalProperties":false,"required":["typ","art","aktien","takt","jahre"],"properties":{"typ":{"const":"warteschlange"},"art":{"enum":["kauf","tief"]},"aktien":AKTIEN,"takt":{"enum":["60m","2h","4h","12h","1d","2d","1wk"]},"jahre":{"enum":[0.5,1,1.5,2,3,5]}}},
            {"type":"object","additionalProperties":false,"required":["typ","aktien","takt","jahre"],"properties":{"typ":{"const":"live"},"aktien":AKTIEN,"takt":{"enum":["1h","2h","3h","4h","1d","2d","3d","4d"]},"jahre":{"type":"number"}}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"ergebnisse"},"was":{"enum":["kaufsuche","massentest","live","pruefungen","autopruefung","depot","tops","auftrag"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","name","aktien"],"properties":{"typ":{"const":"index"},"name":{"type":"string","maxLength":55},"aktien":AKTIEN}},
            {"type":"object","additionalProperties":false,"required":["typ","aus","aktien"],"properties":{"typ":{"const":"fonds"},"aus":{"enum":["massentest","autopruefung"]},"aktien":AKTIEN}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"stoppen"},"was":{"enum":["massentest","live"]}}},
            {"type":"object","additionalProperties":false,"required":["typ","was"],"properties":{"typ":{"const":"oeffnen"},"was":{"enum":["kaufsuche","coinanalyse","tagestraining","kiteam","kihandel","overview","trade","orders","watch","kursbereiche","tx","plans","training","tief","massentest","live","kitraining","autosaetze","fonds","rank","krypto","stufe1","stufe2","stufe3","tops"]}}}
          ]}}}}
        """;
    private const string AktienSchema = """{"type":"array","maxItems":20,"items":{"type":"object","additionalProperties":false,"required":["name","symbol"],"properties":{"name":{"type":"string"},"symbol":{"type":"string"}}}}""";
    private static readonly JsonElement SchemaFertig = JsonDocument.Parse(Schema.Replace("AKTIEN", AktienSchema).Replace("PRUEFTAKTE", JsonSerializer.Serialize(PruefTakte))
        .Replace("MTTAKTE", JsonSerializer.Serialize(BoersenMassentest.Takte)).Replace("MTTAGE", JsonSerializer.Serialize(BoersenMassentest.Zeitspannen))
        .Replace("ZEITRAEUME", JsonSerializer.Serialize(BoersenKurse.ChartIntervalle.Keys))).RootElement;

    private static readonly System.Text.RegularExpressions.Regex Vollzug = new(@"\b(ich habe|habe ich)\b[^.!?]*\b(gestartet|gestoppt|abgebrochen|beendet|angehalten|pausiert|fortgesetzt|vorbereitet|gemerkt|vergessen|gelöscht|angelegt)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase, TimeSpan.FromSeconds(1));

    /// <summary>d.verlauf = [{ rolle: "nutzer" | "assistent", text }], das Neueste zuletzt. <paramref name="kiTeam"/> liefert den Stand des KI-Teams, wenn danach gefragt wird.</summary>
    public async Task<object> FragenAsync(string nutzer, JsonObject d, Func<string, string, Task<string>> kiTeam, CancellationToken abbruch)
    {
        if (!lokal.DarfNutzen(nutzer) || Modell.Length == 0) throw new BoersenFehler("Das eigene Sprachmodell ist hier nicht freigeschaltet.");
        var verlauf = new List<(string Rolle, string Inhalt)>();
        var platz = ZeichenGesamt;
        foreach (var n in (d["verlauf"] as JsonArray ?? []).OfType<JsonObject>().Reverse().Take(NachrichtenHoechstens))
        {
            var text = n["text"] is JsonValue v && v.TryGetValue<string>(out var t) ? t.Trim() : "";
            if (text.Length > ZeichenJeNachricht) text = text[..ZeichenJeNachricht];
            if (text.Length == 0) continue;
            if ((platz -= text.Length) < 0) break;
            verlauf.Insert(0, (n["rolle"] is JsonValue r && r.TryGetValue<string>(out var rolle) && rolle == "assistent" ? "assistant" : "user", text));
        }
        // Die Gesprächsvorlagen der Modelle verlangen, dass der Nutzer anfängt.
        while (verlauf.Count > 0 && verlauf[0].Rolle != "user") verlauf.RemoveAt(0);
        if (verlauf.Count == 0 || verlauf[^1].Rolle != "user") throw new BoersenFehler("Schreib zuerst eine Frage.");

        if (!await Bremse.WaitAsync(TimeSpan.FromSeconds(15), abbruch)) throw new BoersenFehler("Das Sprachmodell ist gerade belegt. Versuch es gleich noch einmal.");
        // Die Knopfbeschreibungen kommen an die letzte Nachricht. Vorn bleibt alles gleich, dann muss das Modell es nicht jedes Mal neu lesen.
        var frage = verlauf[^1].Inhalt;
        var reiter = d["reiter"] is JsonValue rv && rv.TryGetValue<string>(out var rt) && rt.Length <= 20 ? rt : "";
        if (!frage.StartsWith("DATEN", StringComparison.Ordinal) && BoersenKnoepfe.Passend(frage, reiter) is { Length: > 0 } knoepfe)
            verlauf[^1] = ("user", $"{frage}\n\nKNOPFLISTE, zum Nachschlagen (offener Reiter: {reiter}):{knoepfe}");
        if (!frage.StartsWith("DATEN", StringComparison.Ordinal) && (reiter == "kiteam" || KiTeamFrage().IsMatch(frage)) && await kiTeam(nutzer, frage) is { Length: > 0 } team)
            verlauf[^1] = ("user", $"{verlauf[^1].Inhalt}\n\nSTAND DES KI-TEAMS, vom Spiel gerechnet. Antworte damit einfach und kurz, ohne Fachwörter. Warum ein Netz eine Aktie bevorzugt, weiß niemand genau: Nenn nur, was hier steht, und erfinde keinen Grund.\n{team}");
        var uhr = System.Diagnostics.Stopwatch.StartNew();
        void Festhalten(AiAntwort? a, string? fehler) => mitschrift.Festhalten(nutzer, Modellmitschrift.DienstBoersenassistent, LokaleKi.Kennung, Modell,
            a?.TokensEin ?? 0, a?.TokensAus ?? 0, uhr.ElapsedMilliseconds, fehler is null, fehler ?? "");
        using var frist = CancellationTokenSource.CreateLinkedTokenSource(abbruch);
        frist.CancelAfter(TimeSpan.FromSeconds(Sekunden));
        try
        {
            var heute = DateTime.Now.ToString("dddd, d. MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("de-DE"));
            var a = await AiClient.SendeAsync(LokaleKi.Kennung, lokal.BaseUrl, lokal.ApiKey, Modell, verlauf, $"{Wissen}\nALLE KNÖPFE NACH ORT\n{BoersenKnoepfe.Namen}\n\nHeute ist {heute}.{BoersenAssistentKonto.FuerModell(nutzer)}",
                new AiParameter { DenkAufwand = "aus", Temperatur = 0.2, MaxTokens = 3000, JsonSchema = SchemaFertig, Abbruch = frist.Token });
            JsonObject? j = null;
            try { j = JsonNode.Parse(a.Text) as JsonObject; } catch (JsonException) { /* abgeschnitten */ }
            if (j?["antwort"] is not JsonValue w || !w.TryGetValue<string>(out var antwort))
            {
                Festhalten(a, "unlesbare Antwort");
                throw new BoersenFehler("Die Antwort war nicht lesbar. Frag bitte noch einmal, am besten etwas kürzer.");
            }
            Festhalten(a, null);
            // Kleine Modelle melden manchmal Vollzug, ohne einen Schritt zu liefern. Der Nutzer soll nicht glauben, es sei etwas geschehen.
            if (j["auftrag"] is not JsonArray { Count: > 0 } && !frage.StartsWith("DATEN", StringComparison.Ordinal) && Vollzug.IsMatch(antwort))
                antwort += "\n\n**Achtung:** Dabei ist kein Schritt entstanden, es wurde also nichts ausgeführt. Sag es bitte noch einmal etwas genauer.";
            return new { antwort, auftrag = j["auftrag"] as JsonArray ?? [], sekunden = uhr.Elapsed.TotalSeconds };
        }
        catch (Exception ex) when (ex is not BoersenFehler)
        {
            Festhalten(null, ex.GetType().Name);
            if (ex is ModellwechselException || abbruch.IsCancellationRequested) throw;
            // Es rechnet immer nur eine Anfrage; die KI-Karteikarten und der KI-Chat benutzen dasselbe Modell.
            if (ex is OperationCanceledException) throw new BoersenFehler("Das Sprachmodell ist gerade mit etwas anderem beschäftigt, zum Beispiel mit KI-Karteikarten. Versuch es in ein, zwei Minuten noch einmal.");
            protokoll.LogWarning(ex, "Der Börsenassistent hat keine Antwort bekommen.");
            throw new BoersenFehler("Das Sprachmodell antwortet gerade nicht. Laufende Aufträge gehen trotzdem weiter.");
        }
        finally { Bremse.Release(); }
    }
}
