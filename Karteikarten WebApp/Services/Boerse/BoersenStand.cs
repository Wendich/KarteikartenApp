namespace Karteikarten_WebApp.Services.Boerse;

// Spielstand eines Nutzers im Börsenspiel. Wird als JSON in der Tabelle „BoersenDepots“ gespeichert.
// Die (englischen) Feldnamen entsprechen genau den Namen, die wwwroot/boerse/app.js erwartet.
// Zeiten sind Unix-Sekunden (double), Beträge in der Spielwährung (settings.currency).

public sealed class BoersenEinstellungen
{
    public string Currency { get; set; } = "EUR";
    public double FeeFixed { get; set; } = 1.0;
    public double FeePct { get; set; }
    public double FeeMin { get; set; }

    /// <summary>
    /// Höchstgebühr je Order; 0 heißt: keine. Jede deutsche Direktbank hat eine – ING deckelt
    /// bei 69,90 €, comdirect bei 59,90 €, Consorsbank bei 69,00 €. Ohne diesen Deckel rechnete
    /// das Spiel bei großen Orders deutlich zu teuer: 0,25 % von 100 000 € wären 250 € statt 70.
    /// </summary>
    public double FeeMax { get; set; }
    public bool Fractional { get; set; } = true;
    public bool AfterHours { get; set; }
    /// <summary>Name in Rangliste und Gruppen (leer = Benutzername).</summary>
    public string? PlayerName { get; set; }
    /// <summary>In der öffentlichen Rangliste erscheinen (freiwillig, Vorgabe aus).</summary>
    public bool Ranking { get; set; }
}

/// <summary>Sparplan: kauft regelmäßig für einen festen Betrag (inkl. Gebühr) ein Wertpapier.</summary>
public sealed class BoersenSparplan
{
    public string Id { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public double Amount { get; set; }
    /// <summary>„monthly“, „weekly“ oder „takt“ (alle <see cref="Takt"/> Stunden).</summary>
    public string Interval { get; set; } = "monthly";
    /// <summary>Nur bei „takt“: Abstand der Käufe in Stunden (Uhrzeit, nicht Börsenzeit).</summary>
    public double Takt { get; set; }
    /// <summary>Monatlich: Tag 1–28; wöchentlich: 1 = Montag … 5 = Freitag.</summary>
    public int Day { get; set; } = 1;
    public bool Active { get; set; } = true;
    public double Created { get; set; }
    public double Next { get; set; }
    public double? LastRun { get; set; }
    public string? LastNote { get; set; }
    public int Runs { get; set; }

    // ── Grenzen (BoersenSparGrenzen.cs). Ohne Grenzen kauft der Plan wie immer sofort. ──
    public List<BoersenSparGrenze> Grenzen { get; set; } = [];
    /// <summary>true: Alle Grenzen müssen passen, false: eine genügt.</summary>
    public bool Alle { get; set; } = true;
    /// <summary>Nach so vielen Monaten wird trotzdem gekauft; 0 = nie.</summary>
    public double Geduld { get; set; } = 6;
    /// <summary>Raten, die noch auf passende Kurse warten. Das Geld bleibt im Guthaben und ist nicht reserviert.</summary>
    public double Angespart { get; set; }
    public double AngespartSeit { get; set; }
    /// <summary>Wann die Grenzen das nächste Mal geprüft werden.</summary>
    public double Pruefen { get; set; }
    /// <summary>„Jetzt ausführen“: einmal kaufen, ohne auf die Grenzen zu achten.</summary>
    public bool Sofort { get; set; }
    /// <summary>Auskunft: Stand der Grenzen bei der letzten Prüfung.</summary>
    public List<BoersenSparStand> Stand { get; set; } = [];
}

/// <summary>Wie eine Grenze bei der letzten Prüfung stand (Kurse in Spielwährung).</summary>
public sealed class BoersenSparStand
{
    public string Text { get; set; } = "";
    public double Kurs { get; set; }
    public double? Schwelle { get; set; }
    public bool Passt { get; set; }
}

/// <summary>Ein Vorschlag des KI-Agenten, der auf die Bestätigung des Nutzers wartet (Betriebsart „ask“).</summary>
public sealed class BoersenAgentVorschlag
{
    public string Id { get; set; } = "";
    public double Ts { get; set; }
    /// <summary>Verfällt zu diesem Zeitpunkt, weil sich der Kurs weiterbewegt.</summary>
    public double Until { get; set; }
    /// <summary>„buy“ oder „sell“.</summary>
    public string Side { get; set; } = "buy";
    public double Qty { get; set; }
    /// <summary>Kurs in der Spielwährung, bei dem der Vorschlag entstand.</summary>
    public double Price { get; set; }
    /// <summary>Einsatz in der Spielwährung (nur beim Kauf, inkl. Gebühr).</summary>
    public double Amount { get; set; }
    /// <summary>Wie viel Prozent des eigenen Bestands verkauft werden sollen (nur beim Verkauf).</summary>
    public double Anteil { get; set; } = 100;
    /// <summary>Der Satz, aus dem der Vorschlag entstanden ist.</summary>
    public string Satz { get; set; } = "";
    public string Reason { get; set; } = "";
}

/// <summary>Eine Zeile im Tagebuch des KI-Agenten.</summary>
public sealed class BoersenAgentNotiz
{
    public double Ts { get; set; }
    /// <summary>„buy“, „sell“, „ask“, „skip“ oder „info“ – nur zum Einfärben.</summary>
    public string Kind { get; set; } = "info";
    public string Text { get; set; } = "";
}

/// <summary>
/// Einstellungen des Lern-Agenten (Services/Boerse/BoersenLernAgent.cs). Das gelernte Modell selbst
/// steht hier NICHT – es wird aus dem Kursverlauf immer wieder neu gelernt und liegt nur im
/// Arbeitsspeicher. Gespeichert werden nur die Einstellungen und, zum Nachlesen, der letzte Stand.
/// </summary>
public sealed class BoersenLernen
{
    /// <summary>Nur wenn das an ist, bildet der Agent eine Zuversicht und Sätze darüber greifen.</summary>
    public bool Aktiv { get; set; }
    /// <summary>„regression“ (gewichtete Merkmale) oder „nachbarn“ (ähnlichste Lagen von früher).</summary>
    public string Verfahren { get; set; } = "regression";
    /// <summary>Wie viele Takte vorausgeschaut wird, ob das Ziel erreicht wird (1–60).</summary>
    public int Horizont { get; set; } = 5;
    /// <summary>Welcher Anstieg in Prozent innerhalb des Horizonts als Erfolg zählt.</summary>
    public double Ziel { get; set; } = 2;
    /// <summary>Wie viele Takte Vergangenheit gelernt werden (60–4000).</summary>
    public int Lernfenster { get; set; } = 500;
    /// <summary>Nur beim Verfahren „nachbarn“: wie viele ähnliche Lagen befragt werden.</summary>
    public int Nachbarn { get; set; } = 25;
    /// <summary>Im Probelauf: alle so viele Takte wird das Modell neu gelernt und mitgeschoben.</summary>
    public int NeuAlle { get; set; } = 20;

    // Nur zum Nachlesen in der Oberfläche
    /// <summary>Zuletzt geschätzte Zuversicht in Prozent.</summary>
    public double? Stand { get; set; }
    /// <summary>Wann zuletzt gelernt wurde.</summary>
    public double? Gelernt { get; set; }
    /// <summary>Wie viele Proben im letzten Lernfenster lagen.</summary>
    public int Proben { get; set; }
    /// <summary>Anteil der Proben, bei denen das Ziel erreicht wurde (Grundrate, in Prozent).</summary>
    public double Grundrate { get; set; }
    /// <summary>Treffgenauigkeit im eigenen Lernfenster – sagt nichts über die Zukunft.</summary>
    public double Treffgenauigkeit { get; set; }
    /// <summary>Warum gerade nicht gelernt werden kann.</summary>
    public string? Hinweis { get; set; }
}

/// <summary>
/// Einstellungen des Q-Lerners (Services/Boerse/BoersenQAgent.cs). Die gelernte Tabelle selbst steht
/// hier nicht – sie wird aus dem Kursverlauf immer wieder neu gelernt und liegt nur im Arbeitsspeicher.
/// </summary>
public sealed class BoersenQLernen
{
    /// <summary>Wie viele Takte Vergangenheit durchgespielt werden (60–4000).</summary>
    public int Lernfenster { get; set; } = 500;
    /// <summary>Wie oft das Lernfenster beim Lernen durchlaufen wird (10–1000).</summary>
    public int Episoden { get; set; } = 150;
    /// <summary>Im Probelauf: alle so viele Takte wird neu gelernt und mitgeschoben.</summary>
    public int NeuAlle { get; set; } = 20;

    /// <summary>
    /// Wie viele Takte weit der Lerner vorausplant. Daraus kommt die Abzinsung (γ = 1 − 1/H).
    /// 0 heißt: die alte feste 0,95, also 20 Takte – so bleiben gespeicherte Agenten bei dem,
    /// was sie gelernt haben, bis sie neu trainiert werden.
    /// </summary>
    public int Weitblick { get; set; }
    /// <summary>true: lernt mit den 200 Kursbildern des Tiefentrainings statt mit 45.</summary>
    public bool Fein { get; set; }
    /// <summary>true: mischt das gemeinsame Wissen aus vielen Aktien dazu (BoersenGrundwissen).</summary>
    public bool Wissen { get; set; }

    // Nur zum Nachlesen in der Oberfläche
    public double? Gelernt { get; set; }
    /// <summary>Wie viele der 360 Lagen beim Lernen überhaupt vorkamen.</summary>
    public int Lagen { get; set; }
    /// <summary>Wie viele Lernschritte der letzte Durchgang hatte.</summary>
    public int Schritte { get; set; }
    /// <summary>Die zuletzt erkannte Lage in Worten.</summary>
    public string? Lage { get; set; }
    /// <summary>Die zuletzt empfohlene Handlung: halten, kaufen oder verkaufen.</summary>
    public string? Aktion { get; set; }
    /// <summary>Die drei Q-Werte zur zuletzt erkannten Lage (halten, kaufen, verkaufen).</summary>
    public double[]? Werte { get; set; }
    /// <summary>Wie oft diese Lage beim Lernen vorkam – bei 0 fehlt ihm die Erfahrung.</summary>
    public int Besuche { get; set; }
    public string? Hinweis { get; set; }
}

/// <summary>
/// Eine Regel des KI-Agenten, geschrieben als deutscher Satz („wenn der Kurs aktuell über 5 Prozent
/// plus steht, verkaufen“). <c>BoersenAgentSatz.Lesen</c> übersetzt den Satz in diese Felder;
/// gespeichert wird beides, damit der Nutzer seinen eigenen Wortlaut wiederfindet.
/// </summary>
public sealed class BoersenAgentRegel
{
    public string Id { get; set; } = "";
    /// <summary>Der Satz, wie der Nutzer ihn geschrieben hat.</summary>
    public string Satz { get; set; } = "";
    /// <summary>So hat der Agent den Satz verstanden – in einem geraden Satz zum Gegenlesen.</summary>
    public string Klartext { get; set; } = "";
    /// <summary>„buy“ oder „sell“.</summary>
    public string Side { get; set; } = "sell";
    /// <summary>Woran gemessen wird: tag, zeitraum, einstand, bezug, letzterkauf, kurs, hoch52, tief52.</summary>
    public string Mass { get; set; } = "einstand";
    /// <summary>
    /// Bei <c>Mass = "zeitraum"</c>: die Länge des Zeitraums in Sekunden („in den letzten 3 Tagen“).
    /// Gemessen wird dann die Kursdifferenz zwischen dem Kurs von damals und dem jetzigen.
    /// </summary>
    public double Fenster { get; set; }
    /// <summary>true: der Kurs muss über der Schwelle liegen, false: darunter.</summary>
    public bool Hoch { get; set; } = true;
    /// <summary>Prozentsatz oder – bei <see cref="Absolut"/> – ein Kurs in der Spielwährung.</summary>
    public double Wert { get; set; }
    /// <summary>true: <see cref="Wert"/> ist ein fester Kurs, kein Prozentsatz.</summary>
    public bool Absolut { get; set; }
    /// <summary>Verkauf: wie viel Prozent des eigenen Bestands (100 = alles).</summary>
    public double Anteil { get; set; } = 100;
    /// <summary>Kauf: fester Einsatz statt des allgemeinen Einsatzes je Stufe.</summary>
    public double? Einsatz { get; set; }
    /// <summary>
    /// Kauf: Einsatz als Prozentsatz des eigenen Bestands dieses Agenten, zum aktuellen Kurs
    /// bewertet („nachkaufen von 50 Prozent des Bestands“). Hält er noch nichts, gilt der
    /// Einsatz je Stufe – sonst käme die erste Stufe nie zustande.
    /// </summary>
    public double? EinsatzAnteil { get; set; }
    public bool Aktiv { get; set; } = true;
    /// <summary>Wie oft dieser Satz schon gegriffen hat.</summary>
    public int Treffer { get; set; }
    public double? Zuletzt { get; set; }
    /// <summary>
    /// Zuletzt gemessener Wert in Prozent (nur bei <c>tag</c> und <c>zeitraum</c>) – damit in der
    /// Tabelle steht, wie weit der Satz gerade von seiner Schwelle entfernt ist. Reine Anzeige.
    /// </summary>
    public double? Stand { get; set; }
}

/// <summary>
/// KI-Agent: kauft und verkauft ein Wertpapier selbsttätig nach Schwellen („Bemaßungen“), die der
/// Nutzer einstellt. Alles wird vom Bezugskurs aus gemessen, den der Nutzer beim Speichern einpegelt.
/// In der Betriebsart „ask“ handelt der Agent nicht selbst, sondern legt einen Vorschlag vor.
/// </summary>
public sealed class BoersenAgent
{
    public string Id { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    /// <summary>Einsatz je Kaufstufe in der Spielwährung, Gebühr eingeschlossen.</summary>
    public double Amount { get; set; }
    /// <summary>
    /// Die Sätze, nach denen der Agent handelt. Verkaufssätze haben immer Vorrang vor Kaufsätzen;
    /// innerhalb einer Seite gilt der erste Satz, der greift.
    /// </summary>
    public List<BoersenAgentRegel> Regeln { get; set; } = [];

    /// <summary>
    /// Der Lern-Agent: bildet aus dem bisherigen Kursverlauf eine Zuversicht, über die sich dann
    /// wieder Sätze schreiben lassen („Kaufen, wenn die Zuversicht über 60 Prozent liegt“).
    /// </summary>
    public BoersenLernen Lernen { get; set; } = new();

    /// <summary>
    /// Wie viel Prozent des Bestands ein Verkauf höchstens umfasst, wenn der Satz selbst nichts
    /// anderes sagt (1–100). Gilt auch für den Q-Lerner, der keine Sätze benutzt. 99 heißt also:
    /// Es bleibt immer ein Rest liegen. Bleibt weniger als ein Zwanzigstel übrig, gilt die Runde
    /// trotzdem als beendet – sonst wäre der Agent mit gezogenen Stufen blockiert.
    /// </summary>
    public double VerkaufAnteil { get; set; } = 100;

    /// <summary>
    /// Betriebsart der Entscheidung: „saetze“ (Vorgabe) oder „q“ – dann entscheidet der Q-Lerner,
    /// und von den Sätzen bleiben nur die Verkaufssätze als Notbremse aktiv.
    /// </summary>
    public string Art { get; set; } = "saetze";

    /// <summary>
    /// Der Takt, in dem der Lerner dieses Agenten denkt: „1d“, „60m“, „4h“ … Leer heißt Tagestakt,
    /// und genau das sind alle Agenten, die es vor dem 25.12.2026 schon gab – für sie ändert sich
    /// nichts. Gesetzt wird er beim Kauf eines Fonds, aus dem Takt des Trainings; nur wenn beide
    /// gleich sind, bedeutet ein Lernfenster von 2400 Takten hier dasselbe wie dort.
    /// </summary>
    public string Takt { get; set; } = "";

    /// <summary>Einstellungen des Q-Lerners.</summary>
    public BoersenQLernen Q { get; set; } = new();

    /// <summary>
    /// Kauffreude des Q-Lerners, 0 bis 100 (Vorgabe 0 = unverändert). Ein Daumen auf der Waagschale
    /// von „kaufen“, wenn er sonst gar nicht handeln würde – erklärt in <c>BoersenQAgent.Beste</c>.
    /// Verkaufen behält Vorrang. Wirkt nur in der Betriebsart „q“.
    /// </summary>
    public double KaufFreude { get; set; }

    // Die drei festen Bemaßungen von früher. Sie werden nur noch gelesen: alte Spielstände ohne
    // Sätze bekommen daraus beim ersten Laden ihre drei Sätze (BoersenAgentSatz.Nachruesten).
    /// <summary>Alt: kaufen, sobald der Kurs um so viel Prozent unter den Bezugskurs fällt.</summary>
    public double BuyDropPct { get; set; } = 3;
    /// <summary>Alt: verkaufen, sobald der Kurs um so viel Prozent über dem eigenen Einstand liegt.</summary>
    public double TakeProfitPct { get; set; } = 6;
    /// <summary>Alt: verkaufen, sobald der Kurs um so viel Prozent unter den Einstand fällt. 0 = aus.</summary>
    public double StopLossPct { get; set; } = 10;
    /// <summary>Wie oft der Agent höchstens nachkauft, bevor er auf den Verkauf wartet (1–10).</summary>
    public int MaxSteps { get; set; } = 3;
    /// <summary>„auto“ = handelt selbst, „ask“ = schlägt nur vor.</summary>
    public string Mode { get; set; } = "ask";
    public bool Active { get; set; } = true;

    /// <summary>Eingepegelter Bezugskurs in der Spielwährung: Grundlage der ersten Kaufschwelle.</summary>
    public double RefPrice { get; set; }
    /// <summary>Wann zuletzt eingepegelt wurde.</summary>
    public double RefAt { get; set; }
    /// <summary>Kurs des letzten eigenen Kaufs – Grundlage der Schwelle fuer die nächste Stufe.</summary>
    public double? LastBuyPrice { get; set; }
    /// <summary>Stücke, die dieser Agent selbst hält (nie mehr verkaufen als das).</summary>
    public double HeldQty { get; set; }
    /// <summary>Was diese Stücke gekostet haben, Gebühr eingeschlossen.</summary>
    public double HeldCost { get; set; }
    /// <summary>Wie viele Kaufstufen in der laufenden Runde schon gezogen sind.</summary>
    public int Steps { get; set; }

    /// <summary>
    /// Pause nach einem Ausstieg, in Börsentagen: So lange kauft der Agent dieses Wertpapier nicht
    /// wieder, nachdem er ganz ausgestiegen ist. 0 = aus. Gedacht gegen das Zurückspringen in einen
    /// noch fallenden Kurs – das Kauftraining misst den passenden Wert aus dem Kursverlauf.
    /// Ein Teilverkauf löst keine Pause aus; er ist kein Ausstieg.
    /// </summary>
    public int PauseTage { get; set; }
    /// <summary>Wann der letzte vollständige Ausstieg war (0 = keiner). Grundlage der Pause.</summary>
    public double PauseAb { get; set; }

    /// <summary>
    /// Kaufspanne, unteres Ende: Unter diesem Kurs wird <b>nicht</b> gekauft (0 = aus).
    ///
    /// Ein Halteseil über dem Lerner, wie die Notbremse und die Pause – kein Rat, sondern ein
    /// Verbot. Gedacht gegen das Greifen ins fallende Messer: Der Lerner sieht einen billigen Kurs
    /// und will nachkaufen, aber unterhalb eines bestimmten Punktes will der Mensch nicht mehr
    /// mitgehen, weil dann etwas anderes passiert ist als ein gewöhnlicher Rücksetzer.
    ///
    /// Gilt nur fürs Kaufen. Verkaufen bleibt immer erlaubt – eine Sperre, die auch den Ausstieg
    /// blockiert, wäre genau in dem Moment im Weg, in dem die Notbremse gebraucht wird.
    /// </summary>
    /// <summary>
    /// Der höchste Kurs, seit dieser Agent zuletzt eingestiegen ist – der Bezug für eine
    /// nachgezogene Notbremse („Mass = hochkauf“). 0 heißt: hält gerade nichts. Wird im Motorlauf
    /// geführt und beim vollständigen Ausstieg zurückgesetzt, sonst hinge die Bremse der nächsten
    /// Runde noch am Hoch der vorigen und löste sofort aus.
    /// </summary>
    public double HighSinceBuy { get; set; }

    /// <summary>
    /// Wie sich das Geld über die vier Stufen verteilt – siehe <see cref="BoersenStufen.Profile"/>.
    /// Leer oder „gleich“ heißt: jede Stufe gleich groß, so wie es vor dem 25.12.2026 das Einzige
    /// war. Gesetzt wird es aus dem Kauftraining, das die Profile durchprobiert.
    /// </summary>
    public string Stufenprofil { get; set; } = "";

    /// <summary>
    /// Nur Auskunft für die Anzeige: Was die <b>nächste</b> Stufe kosten soll. Bei gleichen Stufen
    /// ist das immer der Einsatz; bei einem Profil wächst oder fällt es mit der Stufe.
    /// </summary>
    public double NaechsteStufe => Math.Round(BoersenStufen.Einsatz(Stufenprofil, Steps, Amount, MaxSteps, KursAbstand, HeldCost), 2);

    /// <summary>Wie viel Prozent der Kurs bei der letzten Entscheidung unter dem Schnitt der letzten 20 Takte stand (BoersenStufen.Abstand).</summary>
    public double KursAbstand { get; set; }

    /// <summary>
    /// Wie weit die Lageklassen seines Q-Lerners gezogen werden (siehe <c>BoersenQAgent.Grundlagen</c>).
    /// 1 heißt: ungefähr gleich volle Klassen, gemessen an der Bewegung dieses Papiers. Kleiner ist
    /// feiner, größer gröber. Das Kauftraining sucht den Wert mit.
    ///
    /// <para>Der Vorgabewert 1 gilt auch für Agenten, die vor dem 25.12.2026 angelegt wurden –
    /// absichtlich: Bis dahin stand das Raster in festen Prozentzahlen, die bei feinen Takten und
    /// ruhigen Papieren ein Drittel des Lageraums tot gelegt haben. Das war ein Fehler, keine
    /// Einstellung, und er wird auch für bestehende Agenten behoben. Sie lernen beim nächsten Mal
    /// einmal neu.</para>
    /// </summary>
    public double RasterWeite { get; set; } = 1;

    /// <summary>
    /// Mindesthaltedauer in Takten: So lange nach einem Kauf wird nicht freiwillig verkauft.
    /// Die Notbremse gilt weiter – ein Schutz, der auf einen Termin wartet, wäre keiner.
    /// 0 heißt: keine.
    /// </summary>
    public int MindestHalten { get; set; }

    /// <summary>
    /// Sturmwarnung: Ab diesem Vielfachen der üblichen Bewegung des Papiers gilt ein Takt als
    /// Sturm. 0 heißt: keine Warnung. Gemessen am Papier selbst, nicht in festen Prozenten.
    /// </summary>
    public double SturmFaktor { get; set; }

    /// <summary>Im Sturm auch aussteigen, statt nur nicht einzusteigen.</summary>
    public bool SturmRaus { get; set; }

    /// <summary>Kaufsatz neben dem Q-Lerner, mit fertiger Prozentzahl (BoersenKaufSatz); leer = keiner.</summary>
    public string KaufSatz { get; set; } = "";

    /// <summary>
    /// Zeitpunkt des letzten Kaufs als Unix-Sekunde – Bezugspunkt für <see cref="MindestHalten"/>.
    /// Als Zeit gespeichert und nicht als Taktnummer, weil der Agent keine fortlaufende Taktnummer
    /// führt und ein Taktwechsel die Nummerierung sonst stillschweigend verschöbe.
    /// </summary>
    public double LetzterKaufZeit { get; set; }

    /// <summary>
    /// Nur bei Satz-Agenten aus einem Fonds: So viele Sekunden liegen mindestens zwischen zwei Schritten, und sie setzen nie mehr ein, als
    /// vom Anteil ihrer Aktie übrig ist. So rechnet auch die Prüfung (MischSpielen); der Motor läuft alle 20 Sekunden und zöge sonst alle Stufen auf einmal. 0 = aus.
    /// </summary>
    public double TaktPause { get; set; }
    public double LetzterVerkaufZeit { get; set; }

    /// <summary>
    /// Nur Auskunft: „sehr viel“, „viel“, „wie üblich“, „wenig“, „sehr wenig“ – gemessen daran,
    /// was eine gleich große Stufe kosten würde. Genau die Frage, die ein Mensch stellt, wenn er
    /// den Agenten ansieht: Setzt er gerade viel?
    /// </summary>
    public string NaechsteStufeWort =>
        BoersenStufen.Groessenwort(BoersenStufen.Verhaeltnis(Stufenprofil, Steps, MaxSteps)
            * BoersenStufen.Kursfaktor(BoersenStufen.ProfilOder(Stufenprofil).Kurs, KursAbstand));

    public double KaufAb { get; set; }
    /// <summary>
    /// Kaufspanne, oberes Ende: Über diesem Kurs wird <b>nicht</b> gekauft (0 = aus). Gegen das
    /// Hinterherlaufen: Was schon gelaufen ist, wird nicht mehr nachgekauft. Gilt nur fürs Kaufen.
    /// </summary>
    public double KaufBis { get; set; }
    /// <summary>
    /// Ob der Kurs beim letzten Durchlauf außerhalb der Kaufspanne lag. Nur dafür da, den Übergang
    /// einmal ins Tagebuch zu schreiben statt alle 20 Sekunden erneut.
    /// </summary>
    public bool KaufGesperrt { get; set; }

    /// <summary>
    /// Gehört dieser Agent zu einem Fonds, steht hier dessen Id – sonst null. Nur eine Zuordnung:
    /// Der Agent handelt genauso wie jeder andere, die Kennung bündelt ihn nur in der Anzeige und
    /// macht ihn mit einem Griff wieder abschaltbar.
    /// </summary>
    public string? FondsId { get; set; }
    /// <summary>Läuft aus: kauft nicht mehr, verkauft nach seinen Regeln und verschwindet, sobald er nichts mehr hält (BoersenSpielFondsAufloesen.cs).</summary>
    public bool Auslaufen { get; set; }

    /// <summary>
    /// Bis wann der Motor diesen Agenten geprüft hat (Unix-Sekunden, 0 = noch nie). Liegt das nach
    /// einem Neustart lange zurück, war der Server aus, und die Zeit dazwischen wird nachgeholt.
    /// </summary>
    public double GeprueftBis { get; set; }

    // ── Nur bei Art „risiko“ (Bestand nach Risiko, BoersenRisiko.cs) ──
    /// <summary>Der Topf, aus dem dieser Agent wirtschaftet. Amount ist bei ihm nur die Größe der nächsten Order.</summary>
    public double Topf { get; set; }
    /// <summary>Welchen Einbruch des Topfes der Nutzer verkraftet, in Prozent.</summary>
    public double MaxEinbruch { get; set; }
    /// <summary>Auskunft: der zuletzt berechnete Zielbestand in Prozent des Topfes.</summary>
    public double SollAnteil { get; set; }
    /// <summary>Auskunft: die zuletzt gemessene Jahresschwankung in Prozent.</summary>
    public double JahresSchwankung { get; set; }
    public string? RisikoHinweis { get; set; }
    /// <summary>Bis dahin kein neuer Vorschlag: Der Nutzer hat den letzten verworfen.</summary>
    public double RisikoRuheBis { get; set; }

    // ── Nur bei Art „paket“ (aus „Kaufsätze Bruteforce“, BoersenSpielPaket.cs); der Topf steht in Topf ──
    public SuchPaket? Paket { get; set; }
    /// <summary>Das Paket in Worten, für die Anzeige.</summary>
    public PaketWorte? PaketText { get; set; }
    /// <summary>Bis zu dieser Kerze ist schon entschieden: je Kerze nur einmal, wie in der Suche.</summary>
    public double PaketBis { get; set; }
    /// <summary>Wann der erste Kauf der laufenden Runde war (0 = hält nichts).</summary>
    public double RundeSeit { get; set; }

    public double Created { get; set; }
    public double? LastRun { get; set; }
    public string? LastNote { get; set; }
    public int Buys { get; set; }
    public int Sells { get; set; }
    /// <summary>Summe aller abgeschlossenen Runden dieses Agenten in der Spielwährung.</summary>
    public double Realized { get; set; }
    public List<BoersenAgentVorschlag> Pending { get; set; } = [];
    /// <summary>
    /// Eigene Orders, die noch offen sind (Börse zu). Sobald eine ausgeführt ist, trägt
    /// <c>AgentNachtragen</c> sie in HeldQty/HeldCost nach – sonst würde der Agent sie nie bemerken.
    /// </summary>
    public List<string> OpenOrders { get; set; } = [];
    public List<BoersenAgentNotiz> Log { get; set; } = [];
}

/// <summary>Die Sätze eines Paket-Agenten zum Lesen.</summary>
public sealed record PaketWorte(string KaufRegel, string[] Kauf, string VerkaufRegel, string[] Verkauf, string Betrag);

/// <summary>
/// Ein Fonds: das im Kauftraining antrainierte Kaufverhalten, aufgehoben und durchnummeriert.
///
/// Er ist eine <b>Aufzeichnung</b>, kein Handelnder: Ein Fonds kauft nichts und taucht im Motor
/// nirgends auf. Er hält fest, welche Wertpapiere zusammen trainiert wurden, welche Einstellung
/// jeder Lerner dabei bekommen hat, nach welcher Regel umgeschichtet wurde und was dabei
/// herauskam – damit man es später wiederfindet, vergleicht und daraus Agenten anlegen kann.
/// Gegenstücke: Services/Boerse/BoersenSpielFonds.cs und wwwroot/boerse/spiel/fonds.js.
/// </summary>
public sealed class BoersenFonds
{
    /// <summary>Das Stufenprofil aus dem Training – leer heißt gleich große Stufen.</summary>
    public string Stufenprofil { get; set; } = "";

    /// <summary>Die Lageeinteilung aus dem Training (siehe <see cref="BoersenAgent.RasterWeite"/>).</summary>
    public double RasterWeite { get; set; } = 1;

    /// <summary>Mindesthaltedauer in Takten, die der Fonds an seine Agenten weitergibt.</summary>
    public int MindestHalten { get; set; }

    /// <summary>Sturmwarnung, die der Fonds an seine Agenten weitergibt.</summary>
    public double SturmFaktor { get; set; }

    /// <summary>Im Sturm aussteigen – gilt für alle Agenten des Fonds.</summary>
    public bool SturmRaus { get; set; }

    /// <summary>
    /// Die im Training gefundene Kauffreude, 0 bis 100. Sie gehört zur Einstellung wie die
    /// Notbremse: Die Zahlen im Fonds sind MIT ihr entstanden. Fehlte sie beim Aufheben, bekäme
    /// der Agent eine andere Regel als die, die geprüft wurde, und die ausgewiesene Prüfzahl
    /// gälte für etwas, das so nie gelaufen ist.
    /// </summary>
    public double KaufFreude { get; set; }

    /// <summary>
    /// Ein zweiter Satz aus dem Training: die Gewinnmitnahme. Leer heißt keine. Er steht neben
    /// der Notbremse und nicht an ihrer Stelle – die eine begrenzt den Verlust, die andere nimmt
    /// den Gewinn mit, und das Training entscheidet getrennt über beide.
    /// </summary>
    public string Satz2 { get; set; } = "";

    public string Id { get; set; } = "";
    /// <summary>Die laufende Nummer. Zählt immer eins hoch, auch wenn dazwischen gelöscht wurde.</summary>
    public int Nummer { get; set; }
    public string Name { get; set; } = "";
    public double Created { get; set; }
    /// <summary>„einzel“ (ein Wertpapier) oder „korb“ (mehrere mit Umschichtung).</summary>
    public string Art { get; set; } = "einzel";

    public string Takt { get; set; } = "1d";
    public string TaktName { get; set; } = "";
    public double Von { get; set; }
    public double Bis { get; set; }
    public int TakteLernen { get; set; }
    public int TaktePruefen { get; set; }
    public string Waehrung { get; set; } = "EUR";

    public double Start { get; set; }
    public double Einsatz { get; set; }
    public int Stufen { get; set; }
    public double Verlust { get; set; }
    public double VerkaufAnteil { get; set; }
    /// <summary>Der Satz, der die Notbremse beschreibt – derselbe Wortlaut wie beim Agenten.</summary>
    public string Satz { get; set; } = "";

    /// <summary>Nur beim Korb: welche Umschichtung gewonnen hat.</summary>
    public string? Umschichtung { get; set; }
    public string? UmschichtungName { get; set; }
    public string? UmschichtungErklaerung { get; set; }

    public List<BoersenFondsPapier> Papiere { get; set; } = [];
    public BoersenFondsZahlen? Lern { get; set; }
    public BoersenFondsZahlen? Pruefung { get; set; }
    public string? Notiz { get; set; }
    /// <summary>Wie oft aus diesem Fonds schon Agenten angelegt wurden.</summary>
    public int Angelegt { get; set; }

    // ── Der gekaufte Fonds ──
    // Ein Fonds kann gekauft werden: Dann legt das Spiel für jedes seiner Wertpapiere einen Agenten
    // mit der antrainierten Einstellung an, und die handeln ab da von selbst. Der Fonds selbst
    // handelt weiterhin nicht – er ist die Klammer um diese Agenten.
    /// <summary>Läuft der Fonds gerade, hat also eigene Agenten im Spiel?</summary>
    public bool Laeuft { get; set; }
    /// <summary>Wann er gekauft wurde.</summary>
    public double Gestartet { get; set; }
    /// <summary>Wie viel Geld beim Kauf eingeplant wurde (Summe über alle Papiere und Stufen).</summary>
    public double EinsatzLive { get; set; }
    /// <summary>„auto“ (handelt selbst) oder „ask“ (schlägt nur vor).</summary>
    public string Modus { get; set; } = "ask";
    /// <summary>Die Agenten, die zu diesem Fonds gehören.</summary>
    public List<string> AgentIds { get; set; } = [];

    /// <summary>Nur bei Art „gemeinsam“: die eingefrorene Tabelle und ihr Mitlauf (BoersenSpielMitlauf.cs).</summary>
    public BoersenFondsGemeinsam? Gemeinsam { get; set; }
}

/// <summary>Der gemeinsame Lerner eines Fonds. Nach dem Speichern ändert sich nur noch der Mitlauf.</summary>
public sealed class BoersenFondsGemeinsam
{
    public string Index { get; set; } = "";
    /// <summary>Ab hier zählt der Mitlauf: der Augenblick des Speicherns.</summary>
    public double Eingefroren { get; set; }
    /// <summary>Bis hier reicht der Zufallstest; vorher wird kein p-Wert gezeigt.</summary>
    public double PruefBis { get; set; }
    /// <summary>Beginn und p-Wert der Endprüfung aus dem Training.</summary>
    public double PruefAb { get; set; }
    public double PWert { get; set; }
    public int Weitblick { get; set; }
    /// <summary>Die Q-Tabelle, Zeile für Zeile. Geht nicht an die Oberfläche.</summary>
    public double[] Q { get; set; } = [];
    public int[] Besuche { get; set; } = [];
    public BoersenMitlauf? Mitlauf { get; set; }
}

/// <summary>Was der eingefrorene Lerner seit dem Speichern getan hätte.</summary>
public sealed class BoersenMitlauf
{
    public double Stand { get; set; }
    public double Bis { get; set; }
    /// <summary>0 heißt: seit dem Speichern gab es noch keine neuen Kurse.</summary>
    public int Takte { get; set; }
    public double Ertrag { get; set; }
    public double Halten { get; set; }
    public double Gebuehren { get; set; }
    public double Marktzeit { get; set; }
    public int Handel { get; set; }
    public double? PWert { get; set; }
    public List<string> Fehlend { get; set; } = [];
    public List<BoersenMitlaufPapier> Papiere { get; set; } = [];
}

public sealed class BoersenMitlaufPapier
{
    public string Symbol { get; set; } = "";
    public double Ertrag { get; set; }
    public double Halten { get; set; }
    public int Handel { get; set; }
    /// <summary>War er zuletzt investiert?</summary>
    public bool Drin { get; set; }
}

/// <summary>Ein Wertpapier in einem Fonds samt der Einstellung, die das Training dafür fand.</summary>
public sealed class BoersenFondsPapier
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string Einstellung { get; set; } = "";
    /// <summary>Nur beim gemeinsamen Lerner: die eingefrorenen Klassengrenzen dieses Papiers.</summary>
    public double[] Grenzen { get; set; } = [];
    /// <summary>Aus dem Kursverlauf abgeleitet statt aus der festen Liste.</summary>
    public bool Abgeleitet { get; set; }
    public int Lernfenster { get; set; }
    public int Episoden { get; set; }

    /// <summary>Der Weitblick dieses Papiers – 0 heißt: die alte feste Abzinsung 0,95.</summary>
    public int Weitblick { get; set; }
    /// <summary>Kaufsatz neben dem Lerner, mit fertiger Prozentzahl (BoersenKaufSatz); leer = keiner.</summary>
    public string KaufSatz { get; set; } = "";
    /// <summary>Fester Handelsplan aus „Auf Zeitspanne prüfen“ statt eines Lerners; leer = Lerner. Beim Kauf wird daraus ein Agent mit genau diesen Sätzen.</summary>
    public List<string> Saetze { get; set; } = [];
    /// <summary>Nur im Fonds aus „Kaufsätze Bruteforce“: das gefundene Satzpaar. Beim Kauf wird daraus ein Agent der Art „paket“ (BoersenSpielPaket.cs).</summary>
    public SuchPaket? Paket { get; set; }
    /// <summary>Dasselbe in Worten, für die Anzeige.</summary>
    public PaketWorte? PaketText { get; set; }
    /// <summary>true: im Tiefentraining entstanden, also mit 200 Kursbildern gelernt.</summary>
    public bool Fein { get; set; }
    /// <summary>true: mischt das gemeinsame Wissen aus vielen Aktien dazu (BoersenGrundwissen).</summary>
    public bool Wissen { get; set; }
    public int NeuAlle { get; set; }
    /// <summary>Was dieses Papier im Prüfteil eingebracht oder gekostet hat.</summary>
    public double Beitrag { get; set; }
    /// <summary>Anteil der Takte, in denen es im Depot lag.</summary>
    public double HaltAnteil { get; set; }
    /// <summary>Gemessene Jahresschwankung und die dazu passende Verlustgrenze (nur zum Nachlesen).</summary>
    public double Schwankung { get; set; }
    public double VerlustVorschlag { get; set; }
    /// <summary>Nur im zusammengestellten Fonds: die eigenen Regeln dieses Papiers (Takt, Notbremse, Stufen, Raster …). Sie gelten statt der des Fonds.</summary>
    public BoersenFonds? Regeln { get; set; }
    /// <summary>Pause nach einem Ausstieg, in Takten – aus der Kurs-Analyse dieses Papiers.</summary>
    public int Pause { get; set; }
    /// <summary>Vom Nutzer festgelegt, wie dieses Papier gehandelt wird; null = wie trainiert (BoersenSpielFondsHandeln.cs).</summary>
    public BoersenFondsHandeln? Eigen { get; set; }
}

/// <summary>Eigene Handelsweise eines Papiers im Fonds.</summary>
public sealed class BoersenFondsHandeln
{
    /// <summary>„q“ = der Lerner entscheidet, die Sätze verkaufen nur; „saetze“ = allein die Sätze.</summary>
    public string Art { get; set; } = "q";
    public List<string> Saetze { get; set; } = [];
}

/// <summary>Was ein Abschnitt (Lernteil oder Prüfteil) ergeben hat.</summary>
public sealed class BoersenFondsZahlen
{
    public double Endwert { get; set; }
    public double Ertrag { get; set; }
    public double Halten { get; set; }
    public double HaltenErtrag { get; set; }
    public double Rueckschlag { get; set; }
    public int Kaeufe { get; set; }
    public int Verkaeufe { get; set; }
    public int Notbremsen { get; set; }
    public int Umschichtungen { get; set; }
}

/// <summary>
/// Eine gespeicherte Vorlage: die Einstellung eines Agenten ohne den Agenten selbst. Damit lässt
/// sich dieselbe Einstellung später wieder in den Dialog oder in den Probelauf laden – auch für
/// ein anderes Wertpapier. Gehalten wird nur, was der Nutzer eingestellt hat; nichts Gelerntes.
/// </summary>
public sealed class BoersenVorlage
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public double Created { get; set; }
    /// <summary>Die Art, wie sie in der Oberfläche heißt: „saetze“, „q“ oder „lernen“.</summary>
    public string Typ { get; set; } = "saetze";
    public List<string> Saetze { get; set; } = [];
    public double Amount { get; set; } = 100;
    public int MaxSteps { get; set; } = 3;
    public double VerkaufAnteil { get; set; } = 100;
    /// <summary>„auto“ oder „ask“.</summary>
    public string Mode { get; set; } = "ask";
    public BoersenLernen Lernen { get; set; } = new();
    public BoersenQLernen Q { get; set; } = new();
    /// <summary>Startguthaben des Probelaufs bzw. des Kauftrainings (0 = nicht gespeichert).</summary>
    public double Start { get; set; }
    /// <summary>Selbst festgelegte Beträge je Stufe („eigen:500;1000“) – leer heißt: mit Startguthaben gerechnet.</summary>
    public string Stufenprofil { get; set; } = "";
    /// <summary>Takt des Probelaufs, mit dem sie entstanden ist („1d“).</summary>
    public string? Takt { get; set; }
    /// <summary>Zeitraum des Probelaufs als Datum „2024-01-31“ – nur zum Wiederholen desselben Laufs.</summary>
    public string? Von { get; set; }
    public string? Bis { get; set; }
    /// <summary>Wertpapier, an dem sie entstanden ist (nur als Vorschlag beim Laden).</summary>
    public string? Symbol { get; set; }
    public string? SymbolName { get; set; }
    /// <summary>
    /// Bei einem Korb (Kauftraining mit mehreren Wertpapieren) die ganze Liste – sonst leer.
    /// <see cref="Symbol"/> bleibt daneben stehen und hält das erste davon fest, damit eine
    /// Korb-Vorlage auch dort noch etwas sagt, wo nur ein Wertpapier gemeint sein kann.
    /// </summary>
    public List<string> Symbole { get; set; } = [];
    /// <summary>Ergebnis des Probelaufs beim Speichern, reine Notiz („+34,2 %, nur halten +12,0 %“).</summary>
    public string? Notiz { get; set; }
}

/// <summary>Gutgeschriebene Dividende (am Ex-Tag, ohne Steuern).</summary>
public sealed class BoersenDividende
{
    public double Ts { get; set; }
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public double Qty { get; set; }
    public double PerShare { get; set; }
    public string? Currency { get; set; }
    public double Fx { get; set; } = 1;
    public double Amount { get; set; }
}

public sealed class BoersenEinzahlung
{
    public double Ts { get; set; }
    public double Amount { get; set; }
    public string Note { get; set; } = "";
}

public sealed class BoersenPosition
{
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    public double Qty { get; set; }
    public double Cost { get; set; }
    public double Opened { get; set; }
}

public sealed class BoersenAnhang
{
    public double? Sl { get; set; }
    public string SlMode { get; set; } = "price";
    public double? Tp { get; set; }
    public string TpMode { get; set; } = "price";
}

public sealed class BoersenOrder
{
    public string Id { get; set; } = "";
    public double Created { get; set; }
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Currency { get; set; }
    public string Side { get; set; } = "buy";
    public string Type { get; set; } = "market";
    public double Qty { get; set; }
    public double? Limit { get; set; }
    public double? Stop { get; set; }
    public double? TrailPct { get; set; }
    public double? TrailRef { get; set; }
    public double? ValidUntil { get; set; }
    public BoersenAnhang? Attach { get; set; }
    public string? Oco { get; set; }
    public string? Parent { get; set; }
    public string Status { get; set; } = "open";
    public double Reserved { get; set; }
    public double LastChecked { get; set; }
    public bool Triggered { get; set; }
    public double? TriggeredAt { get; set; }
    public string? Reason { get; set; }
    public double? FilledPrice { get; set; }
    public double? ClosedAt { get; set; }
    /// <summary>Von einem Sparplan erzeugt (Id des Plans).</summary>
    public string? Plan { get; set; }
    /// <summary>Von einem KI-Agenten erzeugt (Id des Agenten).</summary>
    public string? Agent { get; set; }
}

public sealed class BoersenTransaktion
{
    public string Id { get; set; } = "";
    public double Ts { get; set; }
    public string OrderId { get; set; } = "";
    public string Symbol { get; set; } = "";
    public string Name { get; set; } = "";
    public string Side { get; set; } = "";
    public string Type { get; set; } = "";
    public double Qty { get; set; }
    public double Price { get; set; }
    public string? Currency { get; set; }
    public double Fx { get; set; } = 1;
    public double Gross { get; set; }
    public double Fee { get; set; }
    public double Total { get; set; }
    public double? Realized { get; set; }
}

public sealed class BoersenStand
{
    public int Version { get; set; } = 1;
    public double Created { get; set; }
    public BoersenEinstellungen Settings { get; set; } = new();
    public double Cash { get; set; }
    public List<BoersenEinzahlung> Deposits { get; set; } = [];
    public Dictionary<string, BoersenPosition> Positions { get; set; } = [];
    public List<BoersenOrder> Orders { get; set; } = [];
    public List<BoersenTransaktion> Transactions { get; set; } = [];
    public List<string> Watchlist { get; set; } = [];
    /// <summary>Depotwert-Verlauf als [Zeit, Wert].</summary>
    public List<double[]> History { get; set; } = [];
    public List<BoersenSparplan> Plans { get; set; } = [];
    public List<BoersenAgent> Agents { get; set; } = [];
    /// <summary>Gespeicherte Einstellungen zum Wiederverwenden (Reiter „KI-Agent“).</summary>
    public List<BoersenVorlage> Vorlagen { get; set; } = [];
    /// <summary>Karten des Reiters „Kursbereiche“ (BoersenSpielBereiche.cs)</summary>
    public List<BoersenBereichKarte> Bereiche { get; set; } = [];
    /// <summary>Geld, das das KI-Team verwaltet (BoersenSpielKiTeam.cs).</summary>
    public List<KiTeamDepot> KiDepots { get; set; } = [];
    /// <summary>Die gespeicherten Fonds aus dem Kauftraining (BoersenSpielFonds.cs).</summary>
    public List<BoersenFonds> Fonds { get; set; } = [];
    /// <summary>
    /// Die zuletzt vergebene Fondsnummer. Steht hier und wird nicht aus der Liste errechnet, damit
    /// die Nummern auch nach dem Löschen weiterzählen statt wieder frei zu werden – sonst hätten
    /// zwei verschiedene Fonds nacheinander dieselbe Nummer.
    /// </summary>
    public int FondsZaehler { get; set; }
    /// <summary>Wann der gemeinsame Lerner seine Endprüfung benutzt hat (BoersenSpielGemeinsam.cs).
    /// Eine zweite Prüfung auf denselben Monaten ist keine unberührte mehr.</summary>
    public List<double> Endpruefungen { get; set; } = [];
    public List<BoersenDividende> Dividends { get; set; } = [];
    /// <summary>Je Symbol: bis zu welchem Ex-Tag Dividenden schon geprüft sind.</summary>
    public Dictionary<string, double> DivChecked { get; set; } = [];
}
