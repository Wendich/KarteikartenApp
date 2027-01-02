using System.Text;

namespace Karteikarten_WebApp.Services.Boerse;

/// <summary>
/// Alle Knöpfe und Felder des Börsenspiels mit Name, Ort und Beschreibung: das Nachschlagewerk des Assistenten (<see cref="BoersenAssistent"/>).
///
/// <para>Eine Zeile „# Name (Kennung)“ beginnt einen Bereich, danach steht je Zeile „Name | Beschreibung“. Gleiche Namen bekommen einen Zusatz, etwa „Abbrechen {Strang}“. <b>Wer im Spiel einen Knopf hinzufügt,
/// umbenennt oder entfernt, ändert auch die Zeile hier.</b></para>
///
/// <para>Das Modell liest nur rund 200 Tokens in der Sekunde. Darum bekommt es immer alle Namen (<see cref="Namen"/>), die Beschreibungen aber nur
/// zu den Knöpfen, die zur Frage passen (<see cref="Passend"/>).</para>
/// </summary>
public static class BoersenKnoepfe
{
    private sealed record Knopf(string Bereich, string Kennung, string Name, string Text);

    private const string Liste = """
        # Oben auf jeder Seite (oben)
        💬 Assistent | Öffnet und schließt diesen Chat. Am linken Rand ziehen macht ihn breiter oder schmaler, Doppelklick stellt ein Drittel ein.
        ⚙ Anpassen {Assistent} | Oben im Chat: Antwortlänge, üblicher Takt, übliche Zeitspanne und deine Vorlieben. Gilt nur für dein Konto.
        Ursprungsfassung {Assistent} | Unter „⚙ Anpassen“: löscht deine Vorlieben und Einstellungen. Das Gespräch bleibt.
        Neues Gespräch {Assistent} | Leert den Chat. Vorlieben bleiben.
        Senden, Auftrag abbrechen {Assistent} | Schickt die Frage ab. Abbrechen beendet den laufenden Auftrag, fertige Ergebnisse bleiben.
        ⛶ Vollbild | Zeigt das Börsenspiel auf dem ganzen Bildschirm, noch einmal klicken beendet es.
        ✉ Nachrichten | Neben den Einstellungen: alle Nachrichten mit Datum, etwa wenn eine Suche, Live oder ein Massentest fertig ist, dazu die kurzen Meldungen vom Bildschirmrand. Die Zahl zeigt neue. „Alle löschen“ leert die Liste.
        ⚙ Einstellungen | Öffnet Gebühren, Handelsregeln, Spielername, Einzahlen, Auszahlen und Neues Spiel.
        Kaufsätze Bruteforce | Reiter unter „Training & KI“ (hieß bis 29.12.2026 Live KI Kaufsätze, es rechnet aber keine KI, es wird nur massenhaft probiert): Für bis zu sechs Aktien im Vergleich probieren je fünf Profile auf dem Server gleichzeitig und ohne Pause einzelne Kaufsätze mit je einem Verkaufssatz aus, gelernt aus 10 Jahren, jeder einzeln geprüft an den letzten zwei Monaten im 4-Stunden-Takt. Hört von selbst auf, wenn nichts Besseres mehr kommt, und schickt dann eine Nachricht.
        Coin-Analyse | Reiter unter „Training & KI“: misst je Münze, wie sie tickt, sucht mit älteren Kursen die passende Regel und prüft sie an den letzten 4 Monaten im 4-Stunden-Takt.
        Tagestraining | Reiter unter „Training & KI“: lernt für jeden der letzten 12 Monate neu, prüft jeden Monat einzeln und zeigt jeden Tag, was die Lerner jetzt tun würden.
        Mein Depot | Gruppe mit den Reitern Depot, Orders, Transaktionen und Sparpläne.
        Handeln & Märkte | Gruppe mit den Reitern Handeln, Watchlist, Kursbereiche, Krypto, Stufe 1 bis 3 und Tops & Flops.
        Training & KI | Gruppe mit Kaufsätze Bruteforce, Coin-Analyse, Kauftraining, Tagestraining, KI-Team, KI-Handel, Massentest, Live, Live KI Training und Auf Zeitspanne prüfen. Öffnet den zuletzt benutzten Reiter.
        # Tasten am Röhrenmonitor unter dem Spiel (monitor)
        Zeilen {Monitor} | Schaltet die feinen Bildzeilen ein und aus.
        Hell {Monitor} | Helligkeit des Bildes: jeder Druck eine Stufe dunkler, danach wieder ganz hell.
        Retro {Monitor} | Bernsteinfarbener Bildschirm mit Terminalschrift, von Anfang an eingeschaltet, auch im Vollbild. Gewinne bleiben grün, Verluste rot. Ausgeschaltet gelten normale Farben und Schrift.
        Vollbild {Monitor} | Zeigt das Spiel ohne Monitor auf dem ganzen Bildschirm.
        Ein/Aus {Monitor} | Schaltet nur den Bildschirm ab. Das Spiel und alle Rechnungen laufen weiter.
        # Einstellungen (einstellungen)
        Fix pro Order | Fester Gebührenbetrag je Kauf und je Verkauf.
        Prozentual | Gebühr in Prozent vom Betrag der Order.
        Mindestgebühr und Höchstgebühr | Untere und obere Grenze der Gebühr je Order.
        Gebühren-Vorlagen | Knöpfe über den Feldern, tragen die Gebühren bekannter Anbieter ein.
        Bruchstücke erlauben | Erlaubt Teile einer Aktie, zum Beispiel 0,25 Stück.
        Handel außerhalb der Börsenzeiten erlauben | Führt Orders auch bei geschlossener Börse aus, zum letzten Kurs. Unrealistisch, aber praktisch.
        Spielername | Name in der Rangliste. Leer heißt: dein Benutzername.
        In der öffentlichen Rangliste erscheinen | Zeigt Spielername und Rendite allen Spielern.
        Einzahlen | Legt Spielgeld nach.
        Auszahlen | Nimmt Spielgeld heraus.
        Neues Spiel … | Fängt von vorn an, das alte Depot ist dann weg.
        Speichern {Einstellungen} | Übernimmt die Einstellungen.
        # Kaufsätze Bruteforce (kaufsuche)
        Pausieren, Weitersuchen {Kaufsätze} | Hält die Suche an und lässt sie weiterlaufen. Gefundene Sätze bleiben, die Pause gilt auch nach einem Neustart.
        Härtetest {Kaufsätze} | Läuft auf dem Server mit: Für jeden deiner Werte wird die Uhr zehnmal um zwei Monate zurückgestellt, nur davor gesucht und dann geschaut, ob die Sätze danach besser waren als Halten und als gewürfelte. Jeder Wert einmal am Tag neu. Agenten daraus besser nur vorschlagen lassen.
        Nochmal suchen {Kaufsätze} | Erscheint, wenn die Suche fertig ist: Sie probiert für die ausgewählten Aktien weiter.
        In beiden Zeiten mindestens {Kaufsätze} | Die große Zahl: der kleinere Vorsprung gegen Halten aus den 10 Jahren und den letzten zwei Monaten. Genau danach wird gesucht, sie fällt nur mit neuen Kursen. Kein Beweis für später: Im Härtetest waren solche Kaufsätze in den zwei Monaten danach nicht besser als Halten.
        Zurücksetzen {Kaufsätze} | Löscht probierte Satzpaare und gefundene Sätze, für eine Aktie oder alle. Auswahl, angelegte Agenten und Depot bleiben.
        Als Agent anlegen, Als Agent {Kaufsätze} | Macht aus den gezeigten Sätzen einen Agenten mit eigenem Geld, der genau danach handelt, alle vier Stunden. Er steht unter „Eigene Fonds“ bei den Agenten.
        Als Fonds anlegen {Kaufsätze} | Macht aus den gefundenen Sätzen der verglichenen Aktien einen eigenen Fonds und startet gleich je Aktie einen Agenten. Aktien per Haken abwählbar, das Geld wird gleich verteilt. Der Fonds steht unter „Eigene Fonds“ und lässt sich dort mit einem Klick anhalten.
        Bekannte Handelsregeln {Kaufsätze} | Zwölf Regeln aus Büchern (Connors, Turtles, Goldenes Kreuz, Bollinger, RSI, MACD, O’Neil, Jahrestrend, Stochastik, Weinstein, Rückkehr über den Schnitt, Monatswechsel), unverändert an der Aktie gerechnet.
        Aktie dazunehmen {Kaufsätze} | Sucht eine Aktie und nimmt sie in den Vergleich, höchstens sechs. Was für andere Aktien gefunden wurde, bleibt gespeichert.
        Deine Aktien {Kaufsätze} | Knöpfe mit deinen Werten: Klick nimmt eine Aktie in den Vergleich oder wieder heraus.
        Aktien im Vergleich {Kaufsätze} | Ab zwei Aktien: gemeinsames Kursbild und je Aktie eine Spalte mit ihrem Kauf- und ihrem Verkaufssatz. Klick auf einen Namen oder seine Spalte zeigt die Einzelheiten.
        1 Vorsichtig, 2 Rücksetzer, 3 Ausgewogen, 4 Trend, 5 Mutig | Zeigt das Profil. Alle fünf rechnen gleichzeitig, „Mutig“ sucht doppelt so lange weiter, bevor es aufhört.
        Dieselben Sätze, leicht abgewandelt {Kaufsätze} | Kaufsatz und Verkaufssatz mit etwas anderen Zahlen. Bleibt das Ergebnis ähnlich, ist er verlässlicher.
        Alle deine Werte {Kaufsätze} | Der beste Kaufsatz jedes Depotwerts, geprüft an den letzten zwei Monaten, mit Schnitt. Klick auf eine Zeile nimmt die Aktie in den Vergleich.
        Kreis „Was du besitzt“ | Klick auf ein Stück oder eine Zeile zeigt den Wert in der Mitte, noch ein Klick hebt es auf. Klick auf den Namen öffnet die Kursseite.
        Alle Werte zeigen | Klappt die kleinen Werte in der Tabelle neben dem Kreis auf.
        # Tagestraining (tagestraining)
        Aktie dazunehmen {Tagestraining} | Sucht ein Wertpapier und nimmt es auf, höchstens sechs. Der Server rechnet sofort los und danach jede Nacht von selbst.
        ✕ vor einer Aktie {Tagestraining} | Nimmt die Aktie heraus und löscht ihre Ergebnisse, nach Rückfrage.
        Was die Lerner jetzt tun würden {Tagestraining} | Je Aktie Kaufen, Verkaufen, Behalten, Abwarten oder Uneinig, dazu wie viele der drei Lerner das sagen. Gehandelt wird nichts. Klick auf den Namen zeigt die Einzelheiten.
        # Coin-Analyse (coinanalyse)
        Münze dazunehmen {Coin-Analyse} | Sucht eine Kryptowährung und wählt sie aus, höchstens sechs auf einmal.
        Analysieren {Coin-Analyse} | Misst jede gewählte Münze aus, sucht mit älteren Kursen die passende Regel und prüft sie an den letzten 4 Monaten. Dauert je Münze meist wenige Sekunden.
        Abbrechen {Coin-Analyse} | Bricht die laufende Analyse ab. Fertige Münzen bleiben stehen.
        Besser als Halten, je 30 Tage {Coin-Analyse} | Die große Zahl: Abstand zum Halten in vier Abschnitten zu 30 Tagen, zusammengezählt und durch 4 geteilt.
        # Depot (overview)
        1T, 1W, 1M, 1J, Alles {Depot} | Zeitraum der Kurve unter dem Gesamtwert. Der Gewinn darüber gilt für denselben Zeitraum. Mit der Maus auf der Kurve steht oben der Wert von damals.
        So setzt es sich zusammen | Rechnung: eingezahlt, offene Positionen, Verkauftes und Dividenden ergeben den Gesamtwert. Darunter angelegtes und freies Geld.
        Depot-Karte: Heute, Seit Kauf | Je größer die Fläche, desto mehr Geld steckt darin. Grün ist im Plus, Rot im Minus. Klick öffnet die Kursseite.
        Art, Börsenland, Einzelwerte | Wonach die Aufteilung des Depots gezeigt wird.
        Spaltenköpfe der Positionen | Klick sortiert nach dieser Spalte, noch einmal klicken dreht um.
        Name, Kürzel oder Fonds {Positionen filtern} | Suchfeld über den Positionen, erscheint ab 8 Positionen.
        Kaufen und Verkaufen je Position | Öffnet die Order für dieses Wertpapier. Am Handy die Position antippen.
        Wertpapier anklicken | Öffnet die Kursseite.
        Pfeil vor einem laufenden Fonds | Klappt seine Wertpapiere auf. Klick auf den Namen öffnet den Fonds.
        Aufgehobene Fonds | Zugeklappte Liste am Ende, Klick klappt sie auf.
        # Handeln (trade)
        Wertpapier suchen | Suche nach Name, Kürzel oder ISIN. Findet auch ETFs, Fonds, Krypto und deine eigenen Fonds.
        ← Zurück | Zurück zum vorherigen Menü, auch mit der Esc-Taste.
        ☆ / ★ Watchlist | Nimmt das Wertpapier in die Watchlist auf oder heraus.
        🔁 Sparplan | Regelmäßig automatisch kaufen: öffnet einen neuen Sparplan für dieses Wertpapier.
        1T, 5T, 1M, 6M, YTD, 1J, 5J, Max | Zeitraum der Kurskurve. YTD heißt seit Jahresbeginn.
        Kaufen / Verkaufen | Stellt die Order auf Kauf oder Verkauf um.
        Ordertyp | Market sofort, Limit ab einem Wunschkurs, Stop beim Erreichen eines Kurses, Stop-Limit beides zusammen, Trailing mit mitlaufendem Abstand, OCO Stop-Loss und Take-Profit zugleich.
        Stück / € | Menge in Stück oder als Geldbetrag eingeben.
        25 %, 50 %, Max (beim Verkauf: Alle) | Trägt diesen Anteil deines freien Geldes oder Bestands als Menge ein.
        −10 % bis +10 % | Setzt Stop- oder Limit-Kurs so weit unter oder über den aktuellen Kurs.
        Stop-Loss | Verkauft nach dem Kauf automatisch, wenn der Kurs zu weit fällt: in Prozent unter Kauf, als Kurs oder mitlaufend (Trailing).
        Take-Profit | Verkauft nach dem Kauf automatisch beim Gewinnziel. Zusammen mit Stop-Loss gilt: Wird eine ausgeführt, wird die andere gestrichen (OCO).
        Gültigkeit | Bis auf Widerruf, nur heute oder bis zu einem Datum.
        Kaufen {großer Knopf} | Gibt die Order ab. Der Knopf heißt beim Verkaufen „Verkaufen“.
        Text auffrischen {Firma} | Lässt das Sprachmodell Profil und Lage der Firma mit neuen Meldungen neu schreiben. Daneben steht, wie gründlich.
        Quellen | Klappt die benutzten Meldungen auf.
        # Orders (orders)
        Ändern | Ändert Kurs, Menge oder Gültigkeit einer offenen Order.
        Streichen | Löscht eine offene Order.
        # Watchlist (watch)
        Kaufen {Watchlist} | Öffnet die Kaufmaske.
        Entfernen | Nimmt das Wertpapier aus der Watchlist.
        # Kursbereiche (kursbereiche)
        Aktie oder Münze suchen {Kursbereiche} | Öffnet den Kurs. Darunter stehen als Knöpfe Werte aus Depot und Watchlist, die noch keine Karte haben.
        + Bereich {Kursbereiche} | Legt zwei neue Linien in den Kurs, eine Obergrenze und eine Untergrenze. Linien mit Maus, Finger oder Pfeiltasten verschieben oder den Kurs eintippen.
        Alles kaufen, In Schritten kaufen, Halten, Hälfte verkaufen, Alles verkaufen {Kursbereiche} | Das Verhalten, solange der Kurs im Bereich liegt. In Schritten heißt: jeden Handelstag ein Zehntel des Startgelds. Außerhalb aller Bereiche passiert nichts.
        Karte ablegen {Kursbereiche} | Speichert die Bereiche. Die Karte kommt je nach Ertrag auf einen Stapel. Es werden keine echten Orders ausgelöst.
        Letzte 12 Monate, Seit dem Zuordnen {Kursbereiche} | Welcher Ertrag die Karten sortiert. Seit dem Zuordnen ist die ehrlichere Zahl, weil man den Verlauf beim Zeichnen noch nicht kannte.
        Umdrehen, Nächste {Kursbereiche} | Zeigt die Rückseite der obersten Karte mit ihren Bereichen, oder legt sie nach hinten.
        # Transaktionen (tx)
        CSV exportieren | Speichert alle Käufe und Verkäufe als Tabelle.
        # Sparpläne (plans)
        + Neuer Sparplan | Legt einen Sparplan an: Wertpapier, Sparrate inklusive Gebühr, Rhythmus (monatlich, wöchentlich oder eigener Takt) und Tag.
        Jetzt ausführen | Kauft unabhängig vom Termin einmal sofort.
        Ändern {Sparplan} | Öffnet den Sparplan zum Bearbeiten.
        Löschen {Sparplan} | Beendet den Sparplan, gekaufte Stücke bleiben.
        + Grenze | Kauft nur, wenn der Kurs eine Bedingung erfüllt.
        Bei mehreren Grenzen | Es müssen alle passen, oder eine genügt.
        Spätestens kaufen nach | Kauft nach so vielen Tagen auch ohne passende Grenze. 0 heißt beliebig lange warten.
        Diese Grenzen übernehmen | Trägt die Vorschläge aus der Prüfung in den Sparplan ein.
        # Kauftraining und Tiefentraining (training, tief)
        Normal / Gründlich | Oben im Reiter Kauftraining: Gründlich ist das Tiefentraining, dieselbe Rechnung mit viel mehr Versuchen. Beide haben ein eigenes Formular, einen eigenen Verlauf und eine eigene Warteschlange und können zugleich rechnen.
        Bestand nach Risiko – empfohlen | Rechnet nicht, wann gekauft wird, sondern wie viel du halten kannst, ohne mehr als deinen genannten Einbruch zu riskieren.
        Bisheriges Training | Zeigt das Formular, das Kaufzeitpunkte sucht.
        Topf für dieses Papier | So viel Geld ist insgesamt da. Gekauft wird meist nur ein Teil davon.
        Welchen Einbruch hältst du aus? | Größter Verlust zwischendurch, nach dem der Bestand berechnet wird.
        Bestand ausrechnen | Startet die Rechnung nach Risiko.
        Als Agenten anlegen {Risiko} | Macht aus dem Ergebnis einen Agenten.
        1. Wertpapier | Eine Aktie, oder mehrere für einen Korb. × nimmt eine heraus.
        2. Welcher Zeitraum | Halbes Jahr bis 5 Jahre. Vorgabe 1,5 Jahre.
        3. Takt | Wie oft er entscheiden darf: 1 Stunde bis 1 Woche. Vorgabe 12 Stunden. „eigene Zahl“ nimmt Stunden mit Komma.
        Startguthaben | Mit diesem Geld wird gerechnet.
        ＋ Eigene Stufen festlegen | Eigener Betrag für jeden Nachkauf statt einer Suche. „＋ Stufe hinzufügen“ ergänzt eine, × entfernt eine.
        Grundstock halten | Dieser Anteil wird gleich am Anfang gekauft und nie verkauft, gehandelt wird nur der Rest. Vorgabe 50 %.
        Stufenzahl | In wie vielen Teilen gekauft wird: ausprobieren (1 bis 8) oder feste Zahl.
        Kaufbetrag nach aktuellem Kurs | Kauft mehr oder weniger, je nachdem wie hoch der Kurs gerade steht.
        5. Verlustgrenze (Notbremse) | Fällt der Kurs so weit unter den Einstand, wird verkauft, egal was der Lerner meint.
        Verlustgrenze sofort auslösen | Verkauft mitten im Takt, sobald der Tiefstkurs die Grenze berührt, statt erst zum Schlusskurs. War im Schnitt nicht besser.
        7. Pause nach dem Ausstieg | Wie lange er nach dem Verkauf nicht wieder kauft: aus, aus den Kursen berechnen oder eigene Zahl.
        Charakter | Fertige Voreinstellung, wie vorsichtig oder mutig er ist.
        Kauffreude | Wie schnell er kauft, 0 bis 100. „ausprobieren“ sucht den besten Wert. Hilft, wenn gar nicht gehandelt wurde.
        Handelsquote | Wie oft er handelt, je 100 Takte: egal, selten (bis 5, Vorgabe), mittel (5 bis 15), oft (15 bis 30), sehr oft (ab 30) oder eigene Spanne.
        Rasterweite | Wie fein der Lerner den Markt einteilt. 1 ist normal, kleiner ist feiner, größer gröber.
        Gemeinsames Wissen | Mischt dazu, was der Lerner aus 240 anderen Aktien weiß. Brachte in der Messung keinen Vorteil. Gilt ab 4 Stunden je Takt.
        Wie lange soll gerechnet werden? | Runden, die nach dem Schlagen des Haltens weitergesucht wird: 40, 800, 3.000, im Tiefentraining auch 6.000.
        Seed | Startzahl des Zufalls. Derselbe Seed ergibt dasselbe Ergebnis. „Leeren“ nimmt jedes Mal einen neuen.
        Seeds je Klick in die Warteschlange | Stellt dieselbe Aktie mehrmals mit verschiedenen Seeds an, höchstens 24.
        Erst die Kurse ansehen | Misst nur die Kurse aus und schlägt Startwerte vor, ohne zu trainieren.
        Automatik: alles durchprobieren | Sucht auch Charakter, Verlustgrenze und Pause selbst, auf Wunsch auch den Takt.
        Training starten | Rechnet sofort mit den eingestellten Werten.
        + Training in die Warteschlange | Stellt dieses Training hinten an.
        + Automatik in die Warteschlange | Stellt einen Automatik-Lauf hinten an.
        Zum Ende kommen | Hört auf zu suchen und wertet das Beste aus, was bis jetzt gefunden ist.
        Danach automatisch auf Zeitspanne prüfen | Haken neben dem Start: Prüft die Aktien nach dem Ende von selbst, mit Takt, Zeitspanne und Differenz daneben.
        # Ergebnis eines Trainings (training, tief)
        Noch einmal rechnen | Dieselben Einstellungen noch einmal.
        Mit Tagestakt neu rechnen | Dasselbe mit einer Entscheidung am Tag, also weniger Gebühren.
        Als Fonds aufheben | Speichert das Ergebnis unter „Eigene Fonds“. Gekauft wird noch nichts.
        Aufheben und mit Kaufspanne anlegen | Speichert als Fonds und legt gleich Agenten an.
        Als Vorlage speichern | Merkt sich die Einstellung für später.
        Als echten Agenten übernehmen | Der Agent handelt danach im Spiel mit dieser Einstellung.
        Werte laden | Verlauf: Holt die Einstellungen dieser Zeile ins Formular zurück.
        In Live verbessern | Gibt Aktie, Takt, Zeitspanne und Einstellung an Live weiter, dort wird weiter gesucht.
        Neueste zuerst, Wertsteigerung ↓, Abstand zum Halten ↓ | Sortiert den Verlauf: nach Zeit, nach Prüfteil oder nach Vorsprung gegenüber Halten.
        Nur positive | Zeigt nur Läufe mit positivem Prüfteil.
        Als CSV speichern, Kopieren, Verlauf leeren | Speichert, kopiert oder löscht den Verlauf.
        # Warteschlange (training, tief)
        Anhalten / Weiter {Warteschlange} | Hält die Schlange nach der laufenden Rechnung an oder setzt sie fort.
        Ansehen | Zeigt das ganze Ergebnis eines fertigen Eintrags.
        Nochmal | Rechnet einen gescheiterten Eintrag noch einmal.
        Fertige entfernen | Räumt fertige Einträge weg. Im Verlauf bleiben sie. ✕ nimmt einen einzelnen Eintrag heraus.
        # Massentest (massentest)
        START {Massentest} | Jede gewählte Aktie bekommt ein Kauf- und ein Tiefentraining, wird dann Durchlauf für Durchlauf verbessert und nach jedem Durchlauf geprüft. Rechnet auf dem Server, auch ohne offenen Browser.
        Was testen | Einzelne Aktien oder ein ganzer Index, auch eigene Indizes.
        Aktie dazunehmen | Sucht eine Aktie und nimmt sie in die Auswahl.
        Auf welcher Zeitspanne prüfen | 30 Tage bis 2 Jahre, in Stunden-Takten höchstens 6 Monate. Das Verbessern benutzt diese Tage nie.
        Wie oft verbessern | 1 bis 100 Durchläufe.
        Wie lange rechnen {Massentest} | Hört nach 1 Stunde bis 3 Tagen von selbst auf, auch wenn noch Durchläufe fehlen. „Weiter“ macht danach weiter.
        Leistung | 40, 20 oder 8 Rechnungen zugleich. Läuft Live mit, bekommt jeder den gleichen Anteil.
        KI-Schätzungen | Rechnet nach jedem zweiten Durchlauf und am Ende auch mit der Aktien- oder Krypto-KI und zeigt sie in einer eigenen Spalte.
        Anhalten / Weiter {Massentest} | Hält an und macht später an derselben Stelle weiter. In der Pause lassen sich Durchläufe, Leistung und KI ändern.
        Weiter verbessern | Verbessert einen fertigen Massentest weiter, mit so vielen Durchläufen wie eingestellt.
        Neuer Massentest | Öffnet das Formular mit der bisherigen Auswahl, für einen anderen Takt, eine andere Zeitspanne oder andere Aktien.
        Besser als Halten / Schlechter | Filtert die Liste. Oben steht immer die größte Differenz aus Wertsteigerung minus Halten.
        Wie viele davon | Prüft mehrere aufeinanderfolgende Zeiträume einzeln und zeigt den Durchschnitt. Keiner davon wird zum Verbessern benutzt.
        Zusätzlich 4 Monate prüfen | Prüft jede Aktie außerdem über die letzten 4 Monate im Takt 4 Stunden. Die Spalte „Schnitt aus 4 Monaten“ zählt die Abstände zum Halten der einzelnen Monate zusammen und teilt durch 4.
        Danach automatisch auf Zeitspanne prüfen {Massentest} | Von Anfang an eingeschaltet: Ist der Massentest fertig, wird für jede Aktie ein Plan gesucht und geprüft, voreingestellt mit dem Durchschnitt der letzten 4 Monate im Takt 4 Stunden. Beim Anhalten von Hand startet nichts. „Jetzt auswerten“ prüft sofort.
        Von selbst aufhören {Massentest} | Eine Aktie ist fertig, wenn drei Durchläufe hintereinander nichts Besseres fanden.
        Sortieren nach {Massentest} | Differenz, Name, Wertsteigerung, nur halten, gegen gleich viel gehalten, KI, Handel und mehr. Geht auch mit einem Klick auf die Spaltenüberschrift, ein zweiter dreht die Richtung um.
        Frühere Massentests | Holt einen älteren Massentest zurück. Er steht auch im Verlauf von „Auf Zeitspanne prüfen“.
        Zurück zum Ergebnis {Massentest} | Schließt das Formular und zeigt wieder den Massentest.
        # Live (live)
        Live starten | Sucht die beste Einstellung, bis du beendest oder es von selbst aufhört.
        Von selbst aufhören {Live} | Hört nach 40 Duellen ohne neuen Meister auf, bei mehreren Aktien entsprechend später. „Nein“ rechnet weiter, bis du beendest.
        Gegen gleich viel gehalten {Live} | Karte beim Meister und zugleich das, wonach Live belohnt: Vergleich mit Halten, bei dem nur so viel Geld im Markt ist wie beim Meister.
        Schnitt der letzten 4 Monate {Live} | Karte beim Meister: sein Abstand zum Halten in jedem der letzten 4 Monate, zusammengezählt und durch 4 geteilt. Nur zur Ansicht, belohnt wird danach nicht.
        Aktien {Live} | Eine Liste ab 25 Aktien, oder darunter eine einzelne Aktie suchen.
        Instanzen | Wie viele Rechenstränge zugleich: 20, 10 oder 4.
        Alle anhalten / Weiter | Hält alle Rechenstränge an, der Lauf bleibt bestehen. Angefangene Vergleiche verfallen, alles Fertige bleibt.
        Abbrechen {Strang} | In der Zeile einer laufenden Rechnung unter „Verlauf“: bricht nur diesen Rechenstrang ab. Er bleibt aus.
        Abgebrochene Stränge wieder starten | Schaltet einzeln abgebrochene Rechenstränge wieder ein.
        Live beenden | Beendet den Lauf. Meister und Duelle bleiben, später geht es dort weiter.
        + Zweiten Lauf dazunehmen / Dazu starten | Startet neben dem laufenden Live ein zweites. Beide teilen sich die Rechenleistung.
        Jetzt auswerten | In Live und Massentest: prüft die Aktien, die bis jetzt ein Ergebnis haben, sofort auf der eingestellten Zeitspanne und öffnet das Ergebnis. Der Lauf rechnet weiter.
        Alle als CSV speichern | Speichert alle Vergleiche als Tabelle.
        Diese Liste von vorn beginnen | Vergisst den Meister und alles Gelernte dieser Liste.
        Einzelne Vergleiche / Entschiedene Duelle | Schaltet den Verlauf um.
        Meister / Herausforderer | Wessen Ergebnis im Verlauf zählt.
        Jede Aktie nur einmal | Zeigt je Aktie nur eine Zeile.
        Die obersten Aktien auf Zeitspanne prüfen | Gibt die Aktien der gezeigten Reihenfolge als Paket weiter.
        # Auf Zeitspanne prüfen (autosaetze)
        Die obersten … ins Formular {Automatisch geprüft} | Zahl eintragen: Übernimmt so viele Aktien von oben mit Takt und Zeitspanne ins Formular darunter, höchstens 20. Mit Haken in den Zeilen geht es auch für einzelne Aktien.
        1. Wertpapiere | Bis zu 20 Aktien. „✕“ nimmt eine heraus, „Alle entfernen“ alle.
        2. Zeitraum | Letztes halbes Jahr bis letzte 10 Jahre, oder Von und Bis mit Datum (mindestens 21 Tage). „zurück zu den Stufen“ löscht das Datum.
        So haben sich die Aktien entwickelt | Bild und Tabelle unter dem Formular, sobald Aktien gewählt oder übernommen sind: jede Aktie vom ersten Tag der Zeitspanne bis zum jetzigen Kurs nur gehalten, dazu der Durchschnitt, höchster und tiefster Stand und größter Rückschlag. Ein Klick auf eine Linie oder einen Namen hebt die Aktie hervor.
        Kurz gesagt | Unter dem Bild, sobald Aktien gewählt sind: Wie steht die Aktie gerade da (eher günstig, gemischt, eher ungünstig), warum, und wie viel das wert ist. Nach der Prüfung auch, ob Plan oder Halten besser war und wie gerechnet wurde. Keine Vorhersage: Im Plus waren später in jeder Lage rund 60 von 100 Aktien.
        3. Takt {Prüfung} | 15 Minuten bis 1 Monat.
        4. Wie viel Geld insgesamt? | Jeder Plan bekommt genau diesen Betrag.
        5. Wie eng sollen die Schritte sein? | automatisch, grob, mittel, fein, sehr fein. Je enger, desto eher passt der beste Plan nur zufällig.
        Die trainierte KI mitprüfen | Rechnet mit der KI aus „Live KI Training“: Erwartet sie unruhige Wochen, ist weniger Geld im Markt. Kryptowährungen bekommen von selbst die Krypto-KI.
        Prüfen | Startet die Prüfung. „Anhalten“ hört nach der laufenden Aktie auf.
        Plan ansehen | Zeigt den gefundenen Plan mit seinen Sätzen.
        Als Agenten anlegen | Macht aus dem Plan einen Agenten, der im Spiel handelt.
        Ohne ihn | Rechnet ohne den Meister aus Live.
        Differenz positiv / Differenz negativ | Filtert die automatischen Prüfungen.
        Ins Formular | Übernimmt eine Aktie aus der automatischen Prüfung in das Formular.
        Diesen Lauf löschen | Löscht diese automatische Prüfung.
        # Verlauf in Live und Auf Zeitspanne prüfen (live, autosaetze)
        Spaltenüberschrift | Sortiert danach, ein zweiter Klick dreht die Reihenfolge um.
        Laden | Holt Ergebnis und Einstellungen eines früheren Laufs zurück, ohne neu zu rechnen.
        Als Index {Verlauf} | In der Zeile eines früheren Laufs: macht aus allen seinen Aktien einen eigenen Index. Vor dem Speichern kannst du den Namen ändern und Aktien entfernen.
        # Aktien aus einem Verlauf übernehmen (training, tief, massentest, live, autosaetze)
        Die obersten … als Index anlegen | Neben „Abstand zum Halten ↓“: Zahl eintragen, dann öffnet sich ein neuer Index mit so vielen Aktien von oben. Jede Aktie kommt nur einmal hinein. Es gilt die gerade gezeigte Reihenfolge. Gibt es auch unter „Automatisch geprüft“.
        Die obersten … als Fonds | Dasselbe als Fonds: Jede Aktie bringt ihre gefundenen Regeln mit, höchstens 20. Gekauft wird noch nichts. Unter „Automatisch geprüft“ nimmt der Fonds den gefundenen festen Handelsplan jeder Aktie mit. Im Formular von „Auf Zeitspanne prüfen“ gibt es den Knopf nicht. Beim Kauf bekommt jede Aktie einen eigenen Agenten mit gleichem Anteil am Geld, umgeschichtet wird nicht. Ein Index ist nur eine Liste und lässt sich nicht kaufen.
        Haken vor der Zeile | Wählt einzelne Aktien aus. Danach erscheinen „Als Index anlegen“, „Als Fonds“ und „Auswahl aufheben“.
        # Verlauf löschen in Live und Auf Zeitspanne prüfen (live, autosaetze)
        Löschen / Verlauf leeren | Löscht einen Eintrag oder alle. Der Verlauf liegt nur in diesem Browser.
        # KI-Team (kiteam)
        Geld einzahlen {KI-Team} | Gibt dem Team Geld aus deinem Spiel, für alle Aktien oder nur die einer Liste. Gekauft wird zum nächsten Börsenschluss, das kostet 0,25 %.
        Fehlendes Geld neu einzahlen {KI-Team} | Ist dein Guthaben kleiner als der Betrag, kommt der Rest als neue Einzahlung ins Spiel. So geht jeder Betrag.
        Festes Team / Lernendes Team | Wer dein Geld verwaltet. Das feste Team bleibt immer gleich. Beim lernenden ersetzt nach jedem Börsentag ein neu gelerntes Netz das älteste.
        Dazulegen {KI-Team} | Legt Geld zu einem bestehenden KI-Depot dazu.
        Teil auszahlen / Alles auszahlen {KI-Team} | Verkauft zum nächsten Börsenschluss. Das Geld ist danach auf deinem Guthaben. Ist noch nichts gekauft, kommt es sofort und ohne Gebühr zurück.
        Prüfen {KI-Team} | Auf Zeitspanne prüfen: rechnet nach, was das Team in einem Zeitraum ab 2000 gemacht hätte. In jedem Jahr entscheiden Netze, die nur ältere Kurse kannten. Zeigt Jahre, fallende und steigende Aktien getrennt und jede Aktie einzeln.
        Viel Geld drin {KI-Team} | Spalte: in wie viel Prozent der Zeit das Team einer Aktie mehr Geld gab als dem Durchschnitt.
        Gemma erklären lassen {KI-Team} | Öffnet den Assistenten, er erklärt den Stand des Teams und deines Geldes in einfachen Worten.
        So arbeitet das Team | Klappt die Regeln auf: wie oft umgeschichtet wird, was ein Handel kostet und welche Grenzen gelten.
        Aktie suchen {KI-Team} | Zeigt, wie viel Geld das Team einer Aktie gibt. Das 1-Fache ist so viel, als bekäme jede Aktie gleich viel.
        Alle … zeigen {KI-Team} | Zeigt alle Aktien statt nur der ersten 20.
        # KI-Handel (kihandel)
        Handeln lassen | Die trainierte KI handelt mit einer Regel auf alten Kursen: Weniger bei Unruhe, Bei Sturm raus, Gleiches Risiko, Unruhe und Trend, oder nur Trend ohne KI. Verglichen wird mit Halten. Geht mit Aktienlisten und Krypto-Listen.
        Zeitraum {KI-Handel} | Letzte 2 Monate, letzte 12 Monate, seit 2025 oder seit 2024. Bei „Letzte 2 Monate“ stehen alle früheren Zwei-Monats-Abschnitte daneben, damit man Glück von Können unterscheiden kann.
        Jetzt im Markt | Spalte der Rangliste: welchen Teil des Geldes die Regel nach dem letzten Kurs anlegen würde. Gekauft wird nichts.
        Nur Werte, die die KI beim Lernen nie gesehen hat | Ehrlichster Test, ob sie etwas Allgemeines gelernt hat.
        Kursbild | Zeigt den Verlauf einer Aktie mit der KI.
        # Live KI Training (kitraining)
        Aktien / Krypto | Schaltet zwischen den zwei KIs um. Beide schätzen jeden Tag neu.
        Aktien trainieren / Krypto trainieren | Antwort auf „Was soll trainiert werden?“, ohne sie startet nichts. Lässt die Grafikkarte diese KI lernen. So lange gehen Chat, Assistent und KI-Karteikarten nicht. Darf nur der Betreiber.
        Zu Krypto wechseln / Zu Aktien wechseln | Sichert die eine KI und lässt die andere weiterlernen.
        Pausieren | Hält das Training an, danach kommt das Sprachmodell zurück.
        Bisherige Herausforderer | Klappt frühere Versuche auf.
        KI-Handel öffnen | Springt zum Reiter „KI-Handel“, dort handelt die KI mit Spielgeld auf alten Kursen.
        # Eigene Fonds (fonds)
        Fonds kaufen / Agenten anlegen | Legt für jedes Wertpapier einen Agenten mit deinem Betrag an.
        Wie viel Geld soll der Fonds bekommen? | Betrag, der auf die Wertpapiere verteilt wird.
        Wie sollen die Agenten handeln? | Nur vorschlagen: du bestätigst jeden Handel. Selbst handeln: ohne Rückfrage.
        Kaufspanne | In welchem Kursbereich überhaupt gekauft werden darf, freiwillig.
        Fonds auflösen | Öffnet ein Fenster, in dem du je Aktie wählst: jetzt verkaufen (ganz oder ein Anteil in Prozent), auslaufen lassen (kauft nicht mehr, verkauft nach seinen Regeln und hört dann auf), zum Wunschkurs verkaufen, im Depot behalten oder im Fonds weiterlaufen lassen. Zeigt vorher, was der Verkauf ungefähr bringt. Auf Wunsch wird der Fonds danach gelöscht.
        Fonds anhalten | Entfernt die Agenten. Die gekauften Stücke bleiben im Depot.
        Seine Agenten ansehen | Springt zu den Agenten dieses Fonds.
        Alles zu diesem Fonds ansehen | Öffnet alle Zahlen und Einstellungen.
        Mitlauf auswerten | Rechnet nach, wie der Fonds seit dem Aufheben gelaufen wäre.
        Im Tagestakt neu rechnen | Dieselben Papiere und derselbe Zeitraum mit einer Entscheidung am Tag, als neuer Fonds.
        Ins Kauftraining laden | Holt Papiere und Einstellungen ins Formular.
        Wie soll er handeln? | Legt je Aktie fest, wer entscheidet: der Lerner (du gibst nur Verkaufssätze als Schutz mit) oder allein deine eigenen Kauf- und Verkaufssätze. Geht auch, während der Fonds läuft. „Für alle Aktien übernehmen“ kopiert die Regeln, „Wieder wie trainiert“ stellt das Alte her.
        Bearbeiten {Fonds} | Ändert Name, Verlustgrenze, Kauffreude, Haltedauer, Sturmwarnung, Geld und Stufen.
        Löschen {Fonds} | Löscht den Fonds.
        # Agenten, unter Eigene Fonds (fonds)
        Verwerfen | Lehnt einen Handelsvorschlag ab. Ein Vorschlag gilt 30 Minuten.
        Neu einpegeln | Setzt den Bezugskurs auf den aktuellen Kurs.
        Sätze ändern | Bearbeitet die Regeln des Agenten.
        Einbruch ändern | Bei Agenten nach Risiko: ändert den erlaubten Einbruch.
        Satz zusammenklicken / Satz übernehmen | Baut eine Regel aus Auswahlfeldern: was, woran gemessen, wie viel.
        Lernen einschalten | Der Agent bildet aus dem Kursverlauf selbst eine Zuversicht.
        ＋ Jetzige Werte als Vorlage speichern | Merkt sich die Werte unter einem Namen.
        # Rangliste & Gruppen (rank)
        Woche, Monat, Gesamt | Zeitraum der Rangliste.
        Mitmachen | Zeigt dich in der öffentlichen Rangliste.
        + Gruppe gründen | Eigene Rangliste mit Freunden: Name, Beschreibung, Wertung, Ende.
        Beitreten | Tritt mit einem Einladungscode oder einer offenen Gruppe bei. Gewertet wird ab dem Beitritt.
        Kopieren {Code} | Kopiert den Einladungscode.
        Neuen Code erzeugen | Der alte Einladungscode gilt dann nicht mehr.
        Gruppe verlassen, Gruppe löschen | Verlässt die Gruppe, oder löscht sie als Gründer.
        # Eigene Indizes, Fenster neben den Aktienlisten in Massentest und Live (massentest, live)
        Eigene Indizes … | Öffnet deine eigenen Aktienlisten.
        Neuer Index | Eigene Liste anlegen: Name, Aktien suchen, Kürzel einfügen oder eine fertige Liste übernehmen, dann Speichern.
        # Krypto, Stufe 1 bis 3, Tops & Flops (krypto, stufe1, stufe2, stufe3, tops)
        Liste aufklappen | Zeigt die Werte eines Index. Ein Klick auf einen Namen öffnet die Kursseite.
        """;

    private static readonly Knopf[] Alle = Lesen();
    private static readonly HashSet<string> Fuellwoerter = ["knopf", "knöpfe", "taste", "tasten", "macht", "machen", "heißt", "bitte", "kannst", "erklär", "erkläre", "welche", "welcher", "wofür", "einen", "einer", "eine", "nicht", "dieser", "diese",
        "wenn", "dann", "danach", "sowie", "auch", "oder", "über", "unter", "beim", "gibt", "aktie", "aktien", "sind", "wird", "werden", "kann", "soll", "mein", "meine", "meinen", "letzte", "letzten", "börsenspiel", "bedeutet"];

    /// <summary>So steht es auf dem Knopf. Der Zusatz in geschweiften Klammern unterscheidet nur gleichnamige in dieser Liste.</summary>
    private static string Anzeige(string name) => name.Split(" {")[0];

    private static Knopf[] Lesen()
    {
        var (aus, bereich, kennung) = (new List<Knopf>(), "", "");
        foreach (var z in Liste.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0))
            if (z.StartsWith("# ")) (bereich, kennung) = (z[2..z.LastIndexOf('(')].Trim(), z[(z.LastIndexOf('(') + 1)..^1]);
            else if (z.Split(" | ", 2) is [var name, var text]) aus.Add(new(bereich, kennung, name, text));
        return [.. aus];
    }

    /// <summary>Alle Namen, nach Ort geordnet. Bleibt immer gleich, damit der Modellserver es sich merken kann.</summary>
    public static readonly string Namen = string.Join("\n", Alle.GroupBy(x => x.Bereich).Select(g => $"{g.Key}: {string.Join("; ", g.Select(x => Anzeige(x.Name)))}"));

    /// <summary>Die Beschreibungen, die zur Frage passen, beste zuerst. Bei Gleichstand gewinnt der offene Reiter.</summary>
    public static string Passend(string frage, string reiter, int hoechstens = 12)
    {
        var worte = new string([.. frage.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 4 && !Fuellwoerter.Contains(w)).Select(w => w.Length > 7 ? w[..^2] : w.Length > 5 ? w[..^1] : w).Distinct().ToArray();
        if (worte.Length == 0) return "";
        var klein = frage.ToLowerInvariant();
        int Punkte(Knopf k)
        {
            var (name, ort, text) = (k.Name.ToLowerInvariant(), k.Bereich.ToLowerInvariant(), k.Text.ToLowerInvariant());
            var p = worte.Sum(w => (name.Contains(w) ? 6 : 0) + (text.Contains(w) ? 2 : 0));
            if (p == 0) return 0;
            // Der ganze Name steht in der Frage; „{Live}“ dahinter unterscheidet nur gleiche Namen.
            if (name.Split('{')[0].Trim(' ', '+', '…', '↓') is { Length: > 3 } ganz && klein.Contains(ganz)) p += 10;
            return p * 4 + (worte.Any(ort.Contains) ? 6 : 0) + (reiter.Length > 0 && k.Kennung.Split(", ").Contains(reiter) ? 3 : 0);
        }
        var gefunden = Alle.Select(k => (k, p: Punkte(k))).Where(x => x.p > 0).OrderByDescending(x => x.p).Take(hoechstens).ToArray();
        var b = new StringBuilder();
        foreach (var (k, _) in gefunden) b.Append($"\n- {k.Bereich} › {Anzeige(k.Name)}: {k.Text}");
        return b.ToString();
    }
}
