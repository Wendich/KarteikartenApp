# Schnapsen (66)

Eigene Umsetzung in C# nach den Regeln und der KI-Idee von **OMerkel/schnapsen** (https://github.com/OMerkel/schnapsen, Stand 35d21ba, 20.10.2026).
Lizenz des Originals: **MIT** (siehe LICENSE, Copyright (c) 2026 Oliver Merkel). Das Original ist eine reine Browser-App ohne Netzwerk-Mehrspieler;
hier gibt es zusätzlich Räume mit Einladungscode (SignalR) und Bots in drei Stufen. Zu Grunde liegen doc/regeln.md und src/ai/ai-manager.js des Originals.
Räume erhalten automatisch den Namen `Schnapsen-Tisch-{Code}`; Name und sechsstelliger Einladungscode werden im Warteraum und im Spiel angezeigt und bleiben beim Wiederverbinden erhalten.

## Regeln (wie in doc/regeln.md)
- 20 Karten, je 5 Karten, offene Atout-Karte unter dem Talon, der Nicht-Geber spielt aus.
- Offener Talon: keine Zwänge. Zugedreht oder leer: Farb-, Stich- und Atoutzwang.
- Heirat (König + Ober): 20, im Atout 40 Augen, nur als Ausspieler; danach muss König oder Ober dieser Farbe gespielt werden. Die Augen zählen ab dem ersten eigenen Stich.
- Tausch des Atout-Unters gegen die offene Atout-Karte, wenn mindestens zwei verdeckte Karten im Talon liegen.
- 66 ansagen als Ausspieler vor dem Ausspielen: richtig = 2 Spielpunkte (3, wenn der Gegner keinen Stich hat), falsch = Gegner bekommt 2 (3, wenn der Fehlende keinen Stich hat).
- Wer zudreht und keine 66 erreicht, verliert. Ohne Ansage gewinnt der letzte Stich einen Spielpunkt. Die Partie geht bis 7 Spielpunkte.

Abweichung: Hat der Gewinner des letzten Stichs danach mindestens 66 Augen, gilt das als rechtzeitige Ansage (nach dem letzten Stich gibt es keinen Zeitpunkt mehr, um zu sagen),
sonst würde ein Zudreher trotz 66 verlieren.

## Bots (SchnapsenBots.cs)
Bots kennen nur ihre eigene Hand und öffentliche Informationen (gespielte Karten, angesagte Heiraten, offene Atout-Karte).
- **Leicht**: zufällige zulässige Karte, kein Tausch, keine Heirat, kein Zudrehen (sagt nur 66 an).
- **Mittel**: tauscht, sagt Heiraten an, sticht billig, wirft niedrige Karten ab.
- **Schwer**: wie Mittel, hält Heiraten zusammen; bei zugedrehtem oder leerem Talon rechnet er den Rest über 24 zufällig ausgewürfelte Gegnerhände exakt durch und entscheidet auch, ob er zudreht.

Messung (ganze Partien bis 7, Sitze abwechselnd): Mittel schlägt Leicht in 99 %, Schwer schlägt Mittel in 67 % (1500 Partien) und Leicht in 96 %.
Die Durchrechnung kennt die Gegnerkarten und ist daher zu optimistisch; deshalb dreht „Schwer“ erst ab einem sehr hohen erwarteten Gewinn zu.

## Kartenbilder
Ordner wwwroot/spiele/schnapsen/karten/: Die 20 Kartenmotive stammen aus dem Schafkopf-Spiel von mkre/Schafkopf (GPL-3.0; die Herkunft der Motive ist dort nicht dokumentiert)
und wurden als WebP mit transparentem Hintergrund neu gerendert. Der Kartenrücken (ruecken.svg und ruecken.webp) ist eigens gezeichnet.
Die Kartengrafiken von OMerkel (CC BY-NC-SA 4.0) werden nicht verwendet.
