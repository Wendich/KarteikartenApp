# KI-LANDKARTE: So ist die Website BlueprintHub aufgebaut

Diese Datei ist für eine KI ohne Vorwissen. Lies sie einmal ganz, bevor du etwas änderst.
Danach liest du nur noch die Dateien, die für die Aufgabe nötig sind (Kontext ist knapp).
Stimmt hier etwas nicht mehr mit den Dateien überein, gelten die Dateien. Sag es dem Nutzer.

## 1. Was ist BlueprintHub?

Eine deutschsprachige Lern- und Werkzeug-Website (https://blueprinthub.org):
Karteikarten, Notizen, Browser-Werkzeuge, Webspiele, Community, KI-Chat.

Technik in einem Satz: ASP.NET Core 10 mit Razor Pages (C#), Datenbank SQLite über
Entity Framework Core, Oberfläche mit Bootstrap 5.3 (vom CDN), eigenes JavaScript ohne Framework.

Alle Namen im Code sind DEUTSCH (Stapel, Karte, Notiz, Benutzer, Loeschen, Bearbeiten).
Umlaute in Datei- und Klassennamen werden ausgeschrieben: ae, oe, ue, ss (z. B. `Loeschen.cshtml`).
Neue Namen und alle Texte für Besucher schreibst du ebenfalls auf Deutsch.

## 2. Ordner im Arbeitsordner ~/bh-entwicklung

```
~/bh-entwicklung/
├── Karteikarten WebApp/      ← DIE WEBSITE (hier passiert fast jede Änderung)
├── Tests/                    ← Browser-Tests (*.browser.cjs), Python-Tests, Spiele.Regression (C#)
├── entwicklung.sh            ← bauen / testen / prüfen (siehe Abschnitt 7)
├── PcBruecke/                ← Programm der PC-Brücke selbst. NICHT ändern.
├── deploy/                   ← Server-Betrieb (LibreChat, Modelle, Backup). NICHT ändern,
│                               außer der Nutzer verlangt es ausdrücklich.
├── KI-LANDKARTE.md           ← diese Datei
└── *.sh (start-*, backup-usb.sh, pruefen.sh)  ← Startskripte. NICHT ändern.
```

Achtung: Der Ordnername „Karteikarten WebApp“ enthält ein Leerzeichen.
In Befehlen immer in Anführungszeichen setzen: `"Karteikarten WebApp/Pages/Index.cshtml"`.

## 3. Der Ordner „Karteikarten WebApp“

| Ordner / Datei | Inhalt |
|---|---|
| `Program.cs` | Start der App (~1000 Zeilen): Dienste, Sicherheit (CSP), Anmeldung, Datenbank-Angleichung, Routen, Spiele-Hubs. Nur gezielt mit ab_zeile/zeilen lesen. |
| `Pages/` | Alle Seiten. Jede Seite = 2 Dateien: `Name.cshtml` (HTML) + `Name.cshtml.cs` (C#-Logik). |
| `Pages/Shared/_Layout.cshtml` | Rahmen jeder Seite: Seitenleiste links (ab 1200 px fest; oben Name + Beta, darunter aufklappbare „Einstellungen“ `#einstellungen-menue`, darunter die Reiter; schmaler: Leiste oben mit Menü-Knopf), Fußzeile, eingebundene CSS/JS. Body-Klasse `schmale-seite` (Inhalt max. 56rem) bzw. `breite-seite` (Spiele, Chats). |
| `Pages/Shared/_*.cshtml` | Wiederverwendbare Teilstücke (Partials), z. B. `_StapelAnlegen.cshtml`. |
| `Pages/Shared/_StapelAnlegenTabs.cshtml` | Reiter beim Anlegen eines Stapels (Startseite und /stapel/neu): Manuell, Quizlet-PDF, CSV, KI-Karteikarten (KI nur mit Freigabe). |
| `Models/` | Datenklassen = Datenbanktabellen (Stapel, Karte, Notiz, Benutzer, Chat, Artikel …). |
| `Data/AppDbContext.cs` | Liste aller Tabellen (`DbSet<…>`). |
| `Data/DatenbankSchema.cs` | Ergänzt fehlende Spalten beim Start (siehe Abschnitt 6). |
| `Data/Vokabelsets/`, `Data/Tools/` | Mitgelieferte Daten (Vokabeln, Schafkopf-Regeln). |
| `Services/` | Hilfsklassen mit Logik, die mehrere Seiten nutzen (siehe unten). |
| `Spiele/` | Spiellogik in C# (Schafkopf, Schnapsen, Uno) und `SpielKatalog.cs`. |
| `wwwroot/` | Statische Dateien, die der Browser direkt lädt. |
| `wwwroot/css/site.css` | Das eine eigene Stylesheet der Seite. |
| `wwwroot/js/` | Eigenes JavaScript (eine Datei je Bereich, siehe unten). |
| `wwwroot/spiele/` | Fertige Spiel-Dateien (Blockerino, Uno …). Nicht von Hand ändern. |
| `wwwroot/lib/` | Fremdbibliotheken. Nie ändern. |
| `App_Data/` | Downloads der PC-Brücke (nicht in Git). Nie ändern. |
| `appsettings*.json` | Einstellungen. Nicht ändern (Produktion hat eigene Werte). |
| `bin/`, `obj/`, `karteikarten.db*` | Vom Bauen bzw. Laufen erzeugt. Nie ändern, nie committen. |
| `NOTIZEN.md` | Beschreibung des Notizen-Bereichs (Gäste, Teilen, Reiter). |

### Seiten (Pages) und ihre Adressen

Die Adresse ergibt sich aus dem Pfad, klein geschrieben: `Pages/Stapel/Detail.cshtml` → `/stapel/detail`.
`Index.cshtml` ist die Startseite des Ordners: `Pages/Notizen/Index.cshtml` → `/notizen`.

| Ordner | Bereich |
|---|---|
| `Pages/Index.cshtml` | Startseite `/` = Reiter „Karteikarten“ (Stapel anlegen, öffentliche und eigene Stapel). |
| `Pages/Stapel/` | Stapel: Neu, Bearbeiten, Detail, Loeschen, Drucken, Gruppen, Pruefung, Uebersetzen. |
| `Pages/Karten/` | Einzelne Karteikarten: Neu, Bearbeiten, Loeschen. |
| `Pages/KartenKi/` | Reiter „KI-Karteikarten“: Karten per Chat mit Qwen erzeugen und als neuen Stapel speichern; mit `?stapelId=…` zu einem bestehenden Stapel hinzufügen (Knopf auf der Stapel-Seite). |
| `Pages/Lernen/` | Lernmodus (eigene und öffentliche Stapel). |
| `Pages/Suche/` | „🔎 Suche“ `/suche`: eine Suche über alle eigenen Karten und Notizen, sinngemäß und wörtlich zugleich. Siehe Abschnitt „Semantische Suche“. |
| `Pages/Karten/Foto.cshtml` | „📷 Foto einlesen“ `/karten/foto?stapelId=…`: Bild hochladen, Text erkennen, durchsehen, Karten anlegen. Siehe Abschnitt „Texterkennung“. |
| `Pages/Lernstatistik/` | „📊 Lern-Statistik“ `/lernstatistik`: Lerntage als Kachelgrafik, Gruppenverteilung, Fälligkeiten der nächsten sieben Tage, zähe Karten. Kein Reiter in der Leiste – verlinkt von der Startseite und aus dem Lernmodus. |
| `Pages/Notizen/` | Notizen: Editor (`_Editor.cshtml`), Teilen, Verlauf, PDF, KI-Erstellung. Auch für Gäste. Neue Notizen starten braun (`Notiz.Farbe = "braun"`). Bleibt das Titelfeld leer, setzt `TitelErgaenzenAsync` den Vorschlag „Notiz N“ ein (N = Zahl der eigenen Notizen + 1, zaehlt weiter, falls der Name vergeben ist); derselbe Text steht als Platzhalter im Feld. Bilder: Knopf 🖼️, Einfügen aus der Zwischenablage und Hineinziehen, Handler `OnPostBildHochladen`; Auswahl zeigt `#bildLeiste` (links/mitte/rechts, drei Größen, entfernen) und `#bildGriff` (Ecke ziehen → `width` in Prozent). Beide liegen **außerhalb** des `contenteditable`, sonst stünden sie mit in der Notiz.
Vor dem Hochladen (Dateifeld und Hineinziehen, **nicht** beim Einfügen aus der Zwischenablage)
öffnet `wwwroot/js/bild-zuschneiden.js` ein kleines Fenster zum Zuschneiden und Drehen; derselbe
Editor steckt hinter dem Knopf ✂️ in der Bildleiste und tauscht dann das Bild aus. `HtmlBereinigung` lässt `img` nur mit `src` unterhalb `/uploads/` durch. |
| `Pages/Werkzeuge/` | ALLE Werkzeuge auf einer Seite `/werkzeuge/<slug>`. |
| `Pages/Spiele/` | Webspiele, je Spiel ein Unterordner. Ohne Anmeldung spielbar. |
| `Pages/Nachrichten/` | Reiter „Nachrichten“ `/nachrichten?quelle=<slug>`: Schlagzeilen der gewählten Quelle aus deren RSS-Feed (Quellenliste in `Index.cshtml.cs`, Lesen in `Services/NachrichtenFeeds.cs`). Ohne Anmeldung. |
| `Pages/FotoRetten/` | Reiter „🖼️ Foto retten“ `/fotoretten`: automatische Bildrestaurierung, rechnet im Browser des Besuchers (ONNX). Ohne Anmeldung, auch für Gäste. Siehe Abschnitt „Foto retten“. |
| `Pages/BildBearbeiten/` | Reiter „✏️ Bild bearbeiten“ `/bildbearbeiten`: Rahmenseite für PhotoCraft, aufgebaut wie `Pages/Daw/`. Nur Rahmen, kein Layout. |
| `Pages/Plaene/` | Reiter „📐 Pläne“ `/plaene`: Planbibliothek (Übersicht mit Suche) und `/plaene/betrachter?haus=…` (ein Bauwerk zum Hineinzoomen). Ohne Anmeldung. Siehe Abschnitt „Pläne“. |
| `Pages/Universum/` | Reiter „🌌 Universum“ `/universum`: Linksammlung (Photopea und andere im Browser, LibreOffice und andere zum Herunterladen). Nur Verweise, nichts eingebettet. |
| `Pages/Heute/` | Nur noch Weiterleitung von `/heute` auf `/wetter` (der Reiter „Heute“ ist dort aufgegangen). |
| `Pages/Wetter/` | Reiter „Wetter“ `/wetter`: Datum, Warnungen, Jetzt, Radar, Sonne, Tagesliste, Stundendiagramm, Trend. Ohne Anmeldung. |
| `Pages/Musik/` | Reiter „Musik erzeugen“ `/musik`: Beschreibung und Liedtext eingeben, der Server erzeugt daraus ein Lied (ACE-Step 1.5 XL auf der Grafikkarte). Nur angemeldet. |
| `Pages/Liedumbau/` | Reiter „Lied umbauen“ `/liedumbau`: eigenes Lied hochladen und daraus etwas Neues machen – Coverversion, einzelnen Abschnitt neu erzeugen oder ein neues Lied im selben Stil. Nur angemeldet. |
| `Pages/Noten/` | Reiter „Noten erkennen“ `/noten`: Aufnahme hochladen, der Server erkennt die gespielten Töne und gibt eine MIDI-Datei zurück (Basic Pitch, nur CPU). Nur angemeldet. |
| `Pages/Stemtrennung/` | Reiter „Rhythmus-Separierung“ `/stemtrennung`: Lied hochladen, der Server zerlegt es in Spuren. Nur angemeldet. |
| `Pages/Daw/` | Reiter „openDAW“ `/daw`: Rahmenseite ohne Layout für die selbst gehostete Musikwerkstatt. Nur angemeldet. |
| `Pages/DawWolke/` | Reiter „openDAW-Sicherung“ `/dawwolke`: Token erzeugen, gesicherte Projekte sehen und als `.odb`-Bündel oder ZIP herunterladen. Nur angemeldet. |
| (kein Ordner) | `/manuals`: die Handbücher von openDAW, ausgeliefert aus `~/.local/share/blueprinthub/opendaw/manuals`. Nur angemeldet (außer `/manuals/fonts/…`). |
| `Pages/Himmel/` | Reiter „Himmelskalender“ `/himmel`: Finsternisse und Sternschnuppen mit Datum + Linksammlung (alles in `Index.cshtml.cs`). Ohne Anmeldung. |
| `Pages/Community/` | Chat-Kanäle, Profil, Entdecken, Sicherheit. |
| `Pages/ApiChat/` | KI-Chat mit eigenem API-Schlüssel. |
| `Pages/Konto/` | Login, Registrieren, Passwort, KI-Einstellungen, PC-Brücke, Konto löschen. Sicherheitskritisch. |
| `Pages/Statistik/` | Besucherstatistik (Umami), nur für ADM. Siehe Abschnitt „Besucherstatistik“. |
| `Pages/Info.cshtml` | „Info & Wiki“. |
| `Pages/Impressum`, `Privacy`, `Nutzungsbedingungen` | Rechtstexte. Nur auf ausdrücklichen Wunsch ändern. |
| `Pages/Taschenrechner/` | Nur noch Weiterleitung auf `/werkzeuge/rechner`. |

Standard: Jede Seite verlangt Anmeldung. Ausnahmen (ohne Anmeldung) stehen in `Program.cs`
bei `AddRazorPages` als `AllowAnonymousToPage(...)` bzw. `AllowAnonymousToFolder("/Spiele")`.
Soll eine neue Seite für Gäste offen sein, dort eine Zeile ergänzen.

### Wichtige Services

| Datei | Aufgabe |
|---|---|
| `Wetter.cs` | Wetterdaten je Ort (siehe Abschnitt „Wetter“). |
| `WerkzeugTexte.cs` | Erklärtexte und FAQ unter jedem Werkzeug. |
| `PlanBibliothek.cs` | Reiter „Pläne“: liest `plaene.json` neben den Bildern (gemerkt bis sich die Datei ändert), Suche und Ortsfilter. |
| `KartenKi.cs` | KI-Karteikarten: Vorlage-Felder (`AnfrageAusFeldern`), Anweisung an Qwen, Token-Grenze pro Kartenzahl, Modell Gemma 4 26B (`gemma26b`, ganz auf der GPU), Auslesen der Zeilen „Vorderseite :: Rückseite“ (max. 300). |
| `KartenQuellen.cs` | Online-Quellen der KI-Karteikarten: Wikidata (Fakten-Paare per SPARQL), Wiktionary (Vokabelprüfung, Zwischenspeicher), Tatoeba (Beispielsätze). |
| `KartenKiAuftraege.cs` | KI-Karteikarten laufen als Hintergrund-Auftrag (Cloudflare bricht Anfragen nach 100 s ab); die Seite fragt per `kartenki.js` alle 5 s nach. |
| `Pages/Shared/_KartenKiFelder.cshtml` | Vorlage-Felder mit fester Beschriftung, Beispiele nur als Platzhalter. |
| `KartenImport.cs`, `KartenCsv.cs`, `QuizletPdf.cs` | Karten importieren (CSV, Quizlet-PDF). CSV-Import für neue und bestehende Stapel: `KartenImport.CsvHinzufuegenAsync`. |
| `InhaltPflege.cs`, `BildSpeicher.cs` | Bilder/Inhalte speichern und aufräumen. |
| `HtmlBereinigung.cs` | Entfernt gefährliches HTML aus Nutzereingaben. Immer benutzen, nie umgehen. |
| `NotizZugriff.cs`, `NotizVerlauf.cs`, `NotizText.cs` | Notizen: Besitz (auch Gäste, Übernahme ins Konto beim Anmelden), Versionen, Text. |
| `NotizBildSpeicher.cs` | Bilder im Notiztext: `wwwroot/uploads/notizen/<SHA-256 des Kontos>/`, 5 MB je Bild, 100 MB je Konto (Ordnergröße), Kopfbytes werden geprüft. Nur mit Konto. |
| `LernFortschritt.cs` | Lernserie und Tagesprotokoll. |
| `Models/Fsrs.cs` | Die Wiederholungsrechnung (FSRS-5). Siehe Abschnitt „FSRS-Lernplanung“. |
| `AnkiPaket.cs`, `AnkiImport.cs` | Anki-Pakete (.apkg) schreiben und lesen. Siehe Abschnitt „Anki-Paket“. |
| `Vereinfachung/Vereinfachung.cs` | Text in einfache Sprache umschreiben (eigenes Sprachmodell). Endpunkt `/vereinfachen/text`. |
| `Ocr/Texterkennung.cs` | Text aus Foto oder Scan lesen (Tesseract als eigener Prozess). |
| `Semantik/Einbettungsdienst.cs` | Fragt den Einbettungsdienst (127.0.0.1:8099) nach Bedeutungs-Vektoren. |
| `Semantik/SemantikIndex.cs` | Hintergrunddienst, der den Suchindex aktuell hält. |
| `Semantik/SemantikTexte.cs` | Legt fest, welcher Text je Karte/Notiz eingebettet wird (und dessen Prüfsumme). |
| `GruppenDienst.cs` | Gruppen-Auswahl in Stapel-Formularen. |
| `VokabelSets.cs` | Mitgelieferte Vokabelsets. |
| `PasswortHasher.cs`, `KontoIdentitaet.cs`, `Wiederherstellung.cs`, `Schluessel.cs` | Anmeldung und Schlüssel. Sicherheitskritisch. |
| `Modellmitschrift.cs` | Hält fest, wer wann das Sprachmodell benutzt hat – ohne Gesprächsinhalte. Ansicht `/statistik/modellnutzung` (nur ADM). Siehe Abschnitt „Modell-Mitschrift“. |
| `AiClient.cs`, `LokaleKi.cs`, `ModellBetrieb.cs`, `LibreChat*.cs`, `WebSuche.cs` | KI-Anbindung. Nur auf ausdrücklichen Wunsch ändern. |
| `LibreChatEntwicklung.cs` | Hängt deine Arbeitsanweisung (deploy/librechat/arbeitsprompt-website-entwicklung.txt, eingebettet) unsichtbar an Chats der Konten test/adm, sobald Werkzeuge der PC-Brücke dabei sind. `LibreChatModell.DenkaufwandSetzen` stellt gpt-oss immer auf „high“. Nur auf ausdrücklichen Wunsch ändern. |
| `PcBruecke.cs` | Die Brücke, über die du arbeitest. Nicht ändern. |
| `Musik/MusikAuftraege.cs`, `Musik/MusikModelle.cs` | Musikerzeugung **und** Umbau: eine Warteschlange für beide Reiter (immer nur ein Lied), Aufruf von `deploy/acestep/musiklauf.sh`, Fortschritt aus `@FORTSCHRITT`-Zeilen; `MusikModelle` hält die **gemessene** Zeitrechnung (60 s Laden + Schritte × (6,35 s + 0,0575 s je Sekunde Musik)). |
| `Noten/NotenAuftraege.cs`, `Noten/NotenVorgaben.cs` | Notenerkennung: Warteschlange, ffmpeg-Vorbereitung und Aufruf von `deploy/noten/noten.py`; `NotenVorgaben` hält die Tonumfänge der Auswahl. |
| `DawWolke.cs` | openDAW-Sicherung: openDAWs Protokoll „Custom Server“ in C#, Dateien im Ordner des angemeldeten Kontos; dazu Projektliste und `.odb`-Bündel für die Seite. |
| `Sprachausgabe/Sprachausgabe.cs`, `Sprachausgabe/Stimmen.cs` | Vorlesen mit der Servicestimme: ruft `deploy/piper/sprechen.py` auf (Piper, nur CPU), vier Stimmen (de/en/es/fr), Ergebnisse im Zwischenspeicher. Endpunkt `/vorlesen/ton`. |
| `Sprachpruefung/Sprachpruefung.cs` | Rechtschreibung und Grammatik: fragt LanguageTool auf 127.0.0.1:8097, räumt die Antwort auf. Endpunkt `/sprachpruefung/pruefen`. |
| `Uebersetzer/Uebersetzer.cs` | Übersetzen zwischen de/en/es/fr: ruft `deploy/uebersetzer/uebersetzen.py` auf (OPUS-MT, nur CPU). Endpunkt `/uebersetzer/text`, ganze Stapel über `/stapel/uebersetzen`. |
| `Grafikkarte.cs` | „Wofür wird die Grafikkarte gerade benutzt?“ für das Band auf allen KI-Reitern (`Pages/Shared/_Grafikkarte.cshtml`, Auskunft `/grafikkarte/stand`). |
| `Umami*.cs` | Besucherstatistik. |

### JavaScript in wwwroot/js

| Datei | Wofür |
|---|---|
| `site.js` | Auf jeder Seite: Dunkelmodus, Karten umdrehen, allgemeine Helfer. |
| `werkzeuge.js` | Logik aller Werkzeuge im Objekt `const werkzeuge = { … }`. |
| `sonne-rechnung.js` | Sonnenstand (NOAA) als `window.BH_SONNE`; genutzt von `werkzeuge.js` und `wetter.js`. |
| `wetter.js` | Seite `/wetter`: Daten holen, Stundendiagramm (SVG), Radarband, Tagesliste. |
| `noten.js` | Seite `/noten`: Datei hochladen (XHR mit Fortschritt), Stand alle 2 s abfragen, Verlauf links, MIDI-Datei anbieten. |
| `stemtrennung.js` | Seite `/stemtrennung`: Datei hochladen (XHR mit Fortschritt), Stand alle 2 s abfragen, Spuren anzeigen, Verlauf links, Ton anhalten beim Verlassen. |
| `musik.js` | Seite `/musik`: Einstellungen abschicken, Stand alle 2 s abfragen, Zeitschätzung mitrechnen, Verlauf links, Lieder anhören und holen, Ton anhalten beim Verlassen. |
| `liedumbau.js` | Seite `/liedumbau`: Datei per XHR hochladen (mit Fortschritt), Felder je Aufgabe umschalten, Länge der Datei im Browser lesen (nur für die Schätzung), Stil-Vorlagen als Tags ein- und ausschalten, sonst wie `musik.js`. |
| `grafikkarte.js` | Das Band auf den KI-Reitern: holt `/grafikkarte/stand` alle 5 s nach (nur solange der Reiter sichtbar ist). |
| `gastkarten.js` | Karteikarten für Gäste (im Browser gespeichert). |
| `pruefung.js` | Prüfungsmodus eines Stapels. |
| `kartenki.js` | KI-Karteikarten: Knopf sperren und Warte-Hinweis, solange Qwen arbeitet (alle Formulare mit Klasse `kk-chat-form`). |
| `oeffentlich-lernen.js` | Lernen öffentlicher Stapel. |
| `vokabel-autocomplete.js` | Vorschläge beim Eintippen von Vokabeln. |
| `vorlesen.js` | Knöpfe `.vorlesen-knopf`: holt den Ton vom Server (`/vorlesen/ton`), sonst Stimme des Browsers. |
| `sprachpruefung.js` | Knöpfe `.sprachpruefung-knopf`: prüft ein Feld, zeigt die Funde und setzt Vorschläge ein (auch im Notizen-Editor). |
| `uebersetzen.js` | Knöpfe `.uebersetzen-knopf` bei den Kartenfeldern: füllt die eine Seite aus der anderen. |
| `vereinfachen.js` | Knöpfe `.vereinfachen-knopf`: schreibt Markierung oder ganzen Text in einfache Sprache um; der Vorschlag muss erst mit „Übernehmen“ eingesetzt werden. |
| `bild-zuschneiden.js` | `window.BildZuschneiden.oeffnen(datei)` → Versprechen auf die fertige Datei (oder `null` bei Abbruch): kleines Fenster zum Zuschneiden und Drehen vor dem Hochladen in eine Notiz. Rechnet auf einer Leinwand, lädt nichts nach. Unverändert heißt: dieselbe Datei kommt zurück, damit ein JPG nicht ohne Not neu kodiert wird. Zu große Ergebnisse gehen stufenweise auf JPEG und zuletzt auf weniger Bildpunkte, damit die 5-MB-Grenze von `NotizBildSpeicher` hält. |
| `planbetrachter.js` | Seite `/plaene/betrachter`: Planblatt zum Zoomen und Schieben (CSS-`transform`, kein Fremdcode), Blättern mit Tasten und Vorschaustreifen, Vollbild. Die Bilder stehen als JSON in `<script id="planDaten">`. |
| `demo.js`, `datei-text.js`, `api-keys.js`, `passwort-anzeigen.js`, `umami-statistik.js` | Kleine Einzelaufgaben, Name sagt es. |

## 4. Wie eine Seite aufgebaut ist (Vorbild zum Nachbauen)

`Pages/Stapel/Loeschen.cshtml.cs` (gekürzt):
```csharp
namespace Karteikarten_WebApp.Pages.Stapel;

public class LoeschenModel : PageModel
{
    private readonly AppDbContext _db;
    public LoeschenModel(AppDbContext db) { _db = db; }

    public Models.Stapel? Stapel { get; set; }

    public async Task<IActionResult> OnGetAsync(int id)
    {
        Stapel = await _db.Stapel
            .FirstOrDefaultAsync(s => s.Id == id && s.UserId == User.Identity!.Name!);
        if (Stapel is null) return NotFound();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(int id) { … RedirectToPage("/Index"); }
}
```
`Pages/Stapel/Loeschen.cshtml` beginnt mit:
```
@page "{id:int}"
@model Karteikarten_WebApp.Pages.Stapel.LoeschenModel
@{ ViewData["Title"] = "Stapel löschen"; }
<div class="container my-4"> … Bootstrap-HTML … </div>
```
Regeln daraus:
- Namespace = `Karteikarten_WebApp.` + Ordnerpfad mit Punkten (`Pages.Stapel`).
- `OnGet…` zeigt an, `OnPost…` speichert. Formulare mit `method="post"` (Schutz-Token setzt Razor selbst).
- BESITZ PRÜFEN: Daten eines Nutzers immer mit `UserId == User.Identity!.Name!` filtern.
  Sonst kann jeder fremde Stapel sehen oder löschen.
- Der Seitenrahmen kommt automatisch aus `_Layout.cshtml` (über `_ViewStart.cshtml`).

## 5. Häufige Aufgaben: welche Dateien?

| Aufgabe | Dateien |
|---|---|
| Text oder Aussehen einer Seite ändern | `Pages/<Bereich>/<Seite>.cshtml`, ggf. `wwwroot/css/site.css` |
| Eintrag in der Seitenleiste (Navigation) oder Fußzeile | `Pages/Shared/_Layout.cshtml` |
| Neues Werkzeug | genau die 4 Stellen aus dem Arbeitsprompt + Browser-Test (Vorbild „pomodoro“, „gluecksrad“) |
| Werkzeug-Erklärtext / FAQ | `Services/WerkzeugTexte.cs` |
| Neues Webspiel in der Übersicht | Eintrag in `Spiele/SpielKatalog.cs` + Seite in `Pages/Spiele/<Name>/` |
| Neue Seite | `Pages/<Bereich>/<Name>.cshtml` + `.cshtml.cs` nach Vorbild einer Nachbarseite |
| Neues Feld in einer Tabelle | `Models/<Klasse>.cs` + Spalte in `Program.cs` nachziehen (Abschnitt 6) |
| Neue Tabelle | Klasse in `Models/`, `DbSet` in `Data/AppDbContext.cs`, Anlage-SQL in `Program.cs` beim Start (Vorbild suchen: `datei_suchen "CREATE TABLE IF NOT EXISTS"`) |
| Fehler auf einer Seite | erst die `.cshtml.cs` der Seite, dann die genutzten Services |

## 6. Datenbank (wichtig, sonst gehen Daten kaputt)

- Die Datenbank wird mit `EnsureCreated()` angelegt. Es gibt KEINE EF-Migrationen.
  Nie `dotnet ef migrations` benutzen.
- Kommt ein neues Feld zu einer bestehenden Klasse in `Models/`, fehlt die Spalte in der
  laufenden Datenbank. Deshalb in `Program.cs` beim Start ergänzen, wie die vorhandenen Zeilen:
  `DatenbankSchema.SpalteErgaenzen(db, "Stapel", "GruppeId", "INTEGER NULL");`
  Neue Spalten immer `NULL` erlaubt oder mit `DEFAULT …`, damit alte Zeilen gültig bleiben.
- Nie Spalten oder Tabellen löschen oder umbenennen. Nie die Datei `karteikarten.db` anfassen.
  Tests laufen mit eigener Test-Datenbank.

## 7. Sicherheit und Technik-Grenzen

- Content-Security-Policy (in `Program.cs`): Skripte nur von der eigenen Seite und
  `cdn.jsdelivr.net`. Keine anderen CDNs, keine externen Schriften oder Bibliotheken einbinden.
- Werkzeuge: kein `<script>`, kein `onclick` im HTML, alles in `wwwroot/js/werkzeuge.js`.
- Nutzer-HTML immer über `HtmlBereinigung` säubern. In Razor `@Html.Raw(...)` nur für bereits
  gesäuberten Inhalt.
- Keine Schlüssel, Passwörter oder Tokens in Code, URLs, Logs oder Fehlermeldungen (auch nicht in
  Fehlertexten, die Besucher sehen).
- Anmeldung, Zugriffsrechte, Besitz von Daten je Nutzer und API-Schlüssel sind sicherheitskritisch:
  dort besonders vorsichtig ändern und nichts lockern.
- Ein JavaScript-Syntaxfehler legt die ganze Seite lahm. `bash entwicklung.sh bauen` prüft das.

## 8. Bauen und testen (Kurzfassung, Einzelheiten im Arbeitsprompt)

```
bash entwicklung.sh bauen                                  # kompilieren + JS-Syntax prüfen
dotnet run --project Tests/Spiele.Regression -c Release    # Regressionstests (C#)
bash entwicklung.sh pruefen                                # Testserver Port 5311 + Browser-Tests
bash entwicklung.sh pruefen spiele | python                # zusätzliche Testgruppen
```
Browser-Tests liegen in `Tests/<name>.browser.cjs` und werden in `entwicklung.sh` in
`GRUPPE_STANDARD=(…)` eingetragen. Vorbild: `Tests/gluecksrad.browser.cjs`.

**Wichtig – wann etwas live geht:** Die ausgelieferte Version enthält nur die DLLs. Die statischen
Dateien (`wwwroot`: JS, CSS, HTML) liefert die laufende Website **direkt aus dem Hauptzweig**
`/home/confiuszius/KI-Ordner/Karteikarten App/Karteikarten WebApp/wwwroot/` aus – nachzulesen in
`ContentRoots` in `Karteikarten WebApp.staticwebassets.runtime.json` der laufenden Version. Das
heißt: Ein `git merge --ff-only` auf `main` macht **jede JS- und CSS-Änderung sofort live, ohne
Deploy**; C#-Änderungen brauchen dagegen `bash entwicklung.sh deploy`. Deshalb nie einen halbfertigen
Oberflächen-Umbau nach `main` bringen – und bei einer Änderung, die beides betrifft, zuerst
deployen, dann mergen.

## 9. Vorgehen bei jeder Aufgabe (Merkliste)

1. Aufgabe in eigenen Worten wiederholen. Unklar? Nachfragen.
2. Mit `datei_suchen` die betroffenen Dateien finden (Tabelle in Abschnitt 5 hilft).
   Zuerst die zuständige Seite, das Model und den Service lesen, dann Nachbardateien als Vorbild.
3. Eine konkrete Vermutung aufschreiben („Der Fehler entsteht in X, weil Y“) und eine gezielte
   Prüfung dafür wählen (Test, Build, bestimmte Seite), statt wild zu ändern.
4. Kleinste vollständige Änderung mit `datei_ersetzen`. Danach bauen, testen, bei Grün committen.
5. Kurz berichten: welche Dateien, welche Tests, Commit-Hash und was noch nicht geht oder offen ist.

## 10. Grundsätze (aus der ersten Projektanleitung .github/agents/karteikarten-app.agent.md)

- Nur das ändern, was die Aufgabe verlangt. Kein „Aufräumen“ oder Umbauen nebenbei.
- Fremde Änderungen nie überschreiben: Zeigt `git status` Änderungen, die nicht von dir sind,
  den Nutzer fragen, bevor du diese Dateien anfasst.
- Vorhandene Muster beibehalten (Razor Pages, Services, Models, Datenzugriff wie im Nachbarcode).
- Tests: passende vorhandene Tests ergänzen oder anpassen (Ordner `Tests/`). Kein neues
  Test-Framework einführen.
- Schemaänderungen erhalten immer die vorhandenen Nutzerdaten (Abschnitt 6).

## Kategorien und öffentliche Karteikarten (Stand Dezember 2026)
- **Kategorien** = Modell `Gruppe` (Tabelle Gruppen, Feld `Stapel.GruppeId`). In der Oberfläche heißen sie „Kategorie“.
  Standard-Kategorien „Deutsch - Englisch/Französisch/Spanisch“ (`GruppenDienst.StandardNamen`) stehen immer in der Auswahl (Wert `std:<Name>`) und werden beim Speichern für den Benutzer angelegt.
  Jeder neue Stapel braucht eine (manuell, PDF, CSV, KI-Speichern, Bearbeiten). Auswahl über `_GruppeAuswahl`
  (Präfix für eindeutige Ids: `m-`, `pdf-`, `csv-`, `kk-`). Verwaltung: `/Stapel/Gruppen` („Kategorien verwalten“).
  Kopien öffentlicher Stapel übernehmen den Kategorienamen (`GruppenDienst.FindenOderAnlegenAsync`).
- **Git-Abgleich** (`deploy/git-abgleich.sh`, läuft am Ende von `backup-usb.sh`): spult `~/bh-entwicklung` auf main vor
  (nur wenn sauber) und schiebt main + entwicklung zu GitHub (nie --force). Test: `py:git_abgleich_test`.
- **Börse Zusatzfunktionen** (`wwwroot/boerse/spiel/extras.js`): Aufteilung (Kreisdiagramm), Dividenden-Tabelle,
  Reiter „Sparpläne“ und „Rangliste & Gruppen“ (Reiter „KI-Agent“ liegt in `agent.js`, siehe unten). Server: Sparpläne/Dividenden in `BoersenSpiel` (Motor, alle 20 s bzw.
  Dividenden stündlich, Yahoo `events=div`, Gutschrift am Ex-Tag), Rangliste/Gruppen in `BoersenGemeinschaft`
  (Tabelle `BoersenGruppen`, JSON). Rangliste nur mit Einwilligung (`settings.ranking`); Gruppenwertung „seit Beitritt“.
- **Börse „Heute“** (`BoersenSpiel.TagesAenderung`): seit Sitzungsbeginn; heute gekaufte Stücke ab Kaufpreis, verkaufte bis Verkaufspreis.
- **Karteikarten aus Notiz** (`Pages/Notizen/KartenErstellen`): Trennzeichen automatisch (`NotizText.TrennerErkennen`),
  Ziel-Auswahl zeigt ALLE Kategorien (auch leere und Standard-Kategorien) mit ihren Stapeln; Werte `s:Id` (Stapel),
  `g:Id`/`std:Name` (neuer Stapel in Kategorie), `neu` (neue Kategorie). Karten sind vor dem Speichern bearbeitbar;
  gespeichert wird über `KartenImport.KartenHinzufuegenAsync` (Duplikate werden übersprungen). Test: `kartenki`.
- **Meine Stapel** (Startseite) sind nach Kategorie gruppiert, Filter `?Kategorie=<Id>`.
- **Öffentliche Karteikarten** haben einen eigenen Reiter: `Pages/Karten/Oeffentlich` (nutzt `Notizen.OeffentlichModel`,
  Suche auch nach Kategorienamen). `/?OeffentlichQ=` leitet dorthin um.
- **KI-Karteikarten speichern**: Name startet leer, muss neu sein (kein vorhandener eigener Stapelname), Kategorie Pflicht.

## Werkzeuge (Stand Dezember 2026)
- Vier Werkzeuge: `rechner`, `qr`, `gluecksrad`, `sonne` (alle in `IndexModel.Alle`), URLs `/werkzeuge/<slug>`.
  Jedes hat einen eigenen Reiter in der Leiste (`IndexModel.EigeneReiter`, „☀️ Sonnenaufgang“ als letzter).
  KEIN Werkzeuge-Menü – es war kurz da und wurde auf Wunsch wieder entfernt; der Browser-Test prüft, dass es fehlt.
  Die Übersicht `/werkzeuge` gibt es weiter (Sitemap, Suchmaschinen), sie ist nur nicht mehr verlinkt;
  `werkzeugeAktiv` sorgt dort dafür, dass nicht ersatzweise „Karteikarten“ leuchtet.
- **Lernplan gelöscht** (Seite, Verweise auf Startseite und Werkzeug-Übersicht). `LernFortschritt.cs` bleibt,
  das ist die Lernserie und hat damit nichts zu tun. Der „Lernplan“ in `Pages/Notizen/KiErstellen` ist eine
  KI-Notizart und bleibt ebenfalls.
- **Werkzeug „Sonnenzeiten“** (`/werkzeuge/sonne`): Sonnenauf-/-untergang, Taglänge mit Trend (+/−/= mit Totbereich
  30 s), drei Dämmerungsstufen, Sonnenhöhe jetzt, Jahresextreme. Ort per `navigator.geolocation`, Tippen oder
  eingefügtem Koordinatenpaar; gemerkt in localStorage `sonne-ort` und in der Adresse (`?breite=&laenge=&tag=`).
  Rechnung nach NOAA **doppelt vorhanden**: `werkzeuge.js` (Funktion `sonne`) für die Anzeige und
  `Services/SonneCode.cs` (Python-Skript als Text zum Kopieren/Herunterladen) – **beide gleich halten**.
  Auf der Seite fünf aufklappbare Kästen (`details.sonne-kasten`): Anleitung, Winkel-Definitionen, Rechenweg mit
  Quellen, `sonne.py`, Einbindung per cron. CSS dafür am Ende von `site.css` (`.sonne-kasten`, `.sonne-code`).
- **Ausnahme in der Sicherheitskopfzeile:** `Permissions-Policy` erlaubt `geolocation=(self)` nur auf
  `/werkzeuge/sonne`, überall sonst bleibt alles gesperrt. Ohne diese Ausnahme blockt Chromium die Standortabfrage.
- Konto-Knöpfe (Passwort ändern … Konto löschen) und ganz unten „Info & Wiki“ liegen im Menü „⚙️ Einstellungen“
  (`#einstellungen-knopf`, `#einstellungen-menue`); Gäste haben rechts einen kleinen „ℹ️ Info“-Knopf.
- Browser-Test `Tests/werkzeuge.browser.cjs` prüft Reiter, gelöschte Werkzeuge (404) und das Einstellungsmenü.

## Wetter (Stand Dezember 2026)
- **Ein** Reiter **„🌦️ Wetter“** `/wetter`, ohne Anmeldung und in der Sitemap. Er steht in
  `_Layout.cshtml` bewusst **direkt unter den Nachrichten**. Der frühere Reiter „Heute“ ist darin
  aufgegangen (Dezember 2026, auf Wunsch des Nutzers); `/heute` ist nur noch eine dauerhafte
  Weiterleitung auf `/wetter` (Ort aus der Adresse bleibt erhalten) und steht nicht mehr in der Sitemap.
- Reihenfolge auf der Seite = Wichtigkeit: Datum + KW, Ort, Warnungen, „jetzt“ mit Station,
  Regenradar neben Sonne, Tagesliste, dann erst Stundendiagramm, Trend und Querverweise.
- **Eine Datenquelle für beide Seiten:** `Services/Wetter.cs` holt alles von
  [Bright Sky](https://brightsky.dev), einer freien Schnittstelle auf die offenen Daten des DWD –
  Punktvorhersage MOSMIX (stündlich, ~10 Tage), Messwerte der nächsten Station, amtliche DWD-Warnungen
  und Regenradar (RADOLAN, 5-Minuten-Schritte). Kein Schlüssel nötig. Dazu Open-Meteo für den groben
  Trend ab Tag 11 (anderes Modell, auf der Seite ausdrücklich so gekennzeichnet; deren kostenlose
  Nutzung gilt nur für nicht-gewerbliche Zwecke).
  **Nicht** die WarnWetter-App-Schnittstelle benutzen: die ist nicht offiziell freigegeben.
- Zwischenspeicher wie bei den Nachrichten: 10 Minuten je Ort (auf drei Nachkommastellen gerundet),
  bei Ausfall bleibt der letzte Stand mit Hinweis stehen. Die fünf Abfragen laufen parallel;
  fehlt eine, fehlt nur ihr Teil.
- Schnittstelle `/wetter/daten?breite=&laenge=` (anonym, Ratenbegrenzung „wetter“, 40/min je IP,
  `Cache-Control: public, max-age=120`). Die Seiten holen sie per `fetch` – der Ort bleibt im Browser
  (localStorage `sonne-ort`, gemeinsam mit dem Werkzeug „Sonnenaufgang“) und in der Adresse.
- `wetter.js` zeichnet nur, was an Containern da ist (`w-jetzt`,
  `w-diagramm`, `w-tage`, `w-trend`, `w-radar`, `w-sonne`, …). Die Stunden werden nach **Ortszeit**
  zu Tagen gebündelt, vergangene Tage fliegen raus.
- **Diagramm:** zwei übereinanderliegende Flächen mit gemeinsamer Zeitachse (Temperaturlinie oben,
  Niederschlagsbalken unten) – ausdrücklich KEINE zweite y-Achse im selben Bild. Farben
  `--viz-temp`/`--viz-regen` in `site.css`, je ein Wert für hell und dunkel, geprüft auf Kontrast
  und Farbfehlsichtigkeit. Dazu Fadenkreuz mit Hinweisfeld, Höchst-/Tiefstwert direkt beschriftet
  und dieselben Zahlen als aufklappbare Tabelle.
- Die Seiten brauchen Internet. `Tests/wetter.browser.cjs` prüft deshalb zweigleisig: mit Daten das
  ganze Diagramm, ohne Daten nur, dass ein Hinweis statt eines Fehlers erscheint.
- `Permissions-Policy` erlaubt `geolocation=(self)` zusätzlich auf `/wetter`.

## Nachrichten und Himmelskalender (Stand Dezember 2026)
- Zwei reine Link-Seiten, beide ohne Anmeldung (`AllowAnonymousToPage` in `Program.cs`) und in der Sitemap.
- `Pages/Nachrichten/Index.cshtml.cs`: Array `Alle` = die Reiter über der Meldungsliste, Gruppe `Nachrichten`
  (tagesschau, ZDFheute, Deutschlandfunk, DW, NZZ) oder `Wissenschaft` (Spektrum, wissenschaft.de, scinexx,
  ingenieur.de, Trends der Zukunft, heise, Golem). Neue Quelle = eine Zeile
  `new("slug", "Name", "Feed-URL", "Webseite", "Text", Gruppe)`; die erste Zeile ist die Voreinstellung.
  Dazu `Streams` für die drei Livestreams (phoenix wurde entfernt).
- **Aufbau der Seite** (seit Dezember 2026, alles in `Pages/Nachrichten/Index.cshtml`):
  `#nachrichten-bereich` umfasst oben die Tafel `.infasivview` und darunter die Bühne
  `.sechseck-buehne`. Alles Weitere steht darunter ausserhalb davon, damit der Vollbildmodus
  nur diese beiden Teile mitnimmt.
- **Ladegewicht der Seite (gemessen am 22.12.2026)**: ein Besuch kostete **rund 700 kB**.
  Davon waren **414 kB allein das Hintergrundbild** (59 Prozent) und **165 kB dreimal dieselbe
  Seite** - einmal echt und zweimal als vorgeladene Nachbarzeitung. Kompression ist **nicht**
  das Problem: Cloudflare liefert die 187 kB HTML als 55 kB zstd aus (Caddy steht mit
  `encode zstd gzip` bereit, laeuft aber nicht; oeffentlich geht alles durch den
  Cloudflare-Tunnel auf 127.0.0.1:5000). Behoben wurde beides:
  1. **Das Bild in drei Groessen** (siehe unten): auf dem Handy 45 statt 414 kB.
  2. **Das Vorladen holt nur noch das Tafelstueck**: `Pages/Nachrichten/_Tafel.cshtml`, geliefert
     ueber `?teil=tafel` in `OnGetAsync` (`return Partial("_Tafel", this)`). Vorher zog
     `tafelHolen()` die **ganze** Nachbarseite mit Kopf, Fuss, 70 kB Stilblock und 47 kB Skript
     und warf alles bis auf `#nachrichten-tafel` weg - zweimal je Besuch. Den Seitentitel traegt
     das Stueck als `data-titel` mit, denn ein `<title>` hat es nicht; er kommt aus
     `IndexModel.Seitentitel`, damit Seite und Teilstueck denselben nennen.
  **Merke:** wer am Aufbau der Tafel etwas aendert, aendert `_Tafel.cshtml` - in `Index.cshtml`
  steht an ihrer Stelle nur noch `<partial name="_Tafel" model="Model" />`.
- **Zur Laufzeit** wurden am selben Tag zwei Bremsen geloest: `zylinderLegen()` dreht nur noch,
  was im Bild liegt oder knapp daneben (jede gedrehte Meldung kostet den Browser eine eigene
  Ebene im Bildspeicher; dreissig davon waren auf dem Handy der Hauptgrund fuers Ruckeln -
  Schranke ist neun Zehntel der Fensterhoehe, und zwar **im Fluss UND nach der Drehung**, weil
  eine starke Woelbung ein Stueck von weit unten wieder heranholt). Und das Rauschen des
  CRT-Terminals wandert jetzt per `transform` statt per `background-position`: das erledigt die
  Grafikkarte, waehrend eine Hintergrundverschiebung zehnmal in der Sekunde den ganzen Schirm
  neu zeichnen liess.
- **Hintergrund**: `wwwroot/images/hubble-ultra-deep-field.webp` (2400 x 2400, 405 kB) liegt
  hinter der Tafel, der Buehne, dem Sternenlauf-Feld und dem Vollbildrand, jeweils mit einem
  dunklen Verlauf darueber (Tafel .58, Buehne .25, Sternenlauf .45, Vollbild .35), damit die
  gelbe Schrift lesbar bleibt. Das Bild ist das Hubble Ultra Deep Field (NASA, ESA und
  S. Beckwith (STScI) sowie das HUDF-Team), der Nachweis steht unten auf der Seite. Die
  Vorlage war eine 115-MB-TIFF-Datei und liegt bewusst **nicht** im Projekt; umgerechnet wurde
  mit `ffmpeg -vf scale=2400:2400:flags=lanczos -c:v libwebp -quality 78`.
  **Seit 22.12.2026 in drei Groessen**, nach Fensterbreite gestaffelt im Stilblock von
  `Index.cshtml`: bis 768 Punkte `-800.webp` (45 kB), bis 1600 `-1200.webp` (81 kB), darueber
  die volle Fassung (414 kB). Die kleinen sind aus der grossen gerechnet
  (`-quality 76`); dass dabei ein zweites Mal verlustbehaftet umgerechnet wird, faellt bei
  halber Kantenlaenge und unter dem Schleier `rgba(4, 4, 10, .5)` nicht auf. Der Grund ist
  nicht nur die Leitung: 2400 x 2400 x 4 Byte sind **23 MB Punktraster im Speicher**, auf dem
  Handy der groesste Posten der ganzen Seite. Gebraucht wird das nie - ausserhalb des
  Vollbilds ist die Flaeche hoechstens 900 Punkte breit.
- **„Infasivview“**: eine einzige schwarze Tafel oben, die beides zusammenfasst. Oben das
  Wischband mit allen zwoelf Quellen (echte Links mit `aria-current`, `rotateX(17deg)`,
  `scroll-snap`), darunter durch eine duenne Linie getrennt die Schalter fuer die vier
  Ansichten und den Vollbildmodus. Die gewaehlte Quelle wird vom Skript ueber `scrollLeft`
  mittig gehalten (beim Aufbau, bei `resize` und bei `load`). Der Sternenhimmel liegt **einmal** hinter dem ganzen Fenster
  (`#nachrichten-bereich`, `overflow: hidden` + `border-radius`); Tafel und Meldungsflaeche legen
  darueber nur denselben Schleier `rgba(4, 4, 10, .5)`. Dadurch laeuft das Bild ohne Kante durch und
  oben steht ein Objekt statt zweier Kaesten. Die Tafel klebt
  **nicht** am Fensterrand (`position: relative`): mit `sticky` bliebe sie beim Scrollen der
  Seite stehen und der Meldungsstrom schoebe sich dahinter. Sie gehoert zum Fenster und
  wandert mit ihm.
- **Sechseckiger Stab**: `.sechseck-buehne` beschneidet (`overflow: hidden`), darin liegt
  `.sechseck-rahmen` nur mit `perspective` – bewusst zwei Elemente, weil Beschnitt und
  Fluchtpunkt auf demselben Element in manchen Browsern Aerger machen. Darin `.sechseck`
  mit `transform-style: preserve-3d` und sechs `.sechseck-seite` auf
  `rotateY(var(--seite) * 60deg) translateZ(var(--tiefe)) rotateX(var(--neigung, 15deg))`
  bei `transform-origin: 50% 100%`: jede Flaeche steht mit der Unterkante auf dem Boden und
  lehnt sich nach hinten, wodurch der Stab durch den Fluchtpunkt nach oben spitz zulaeuft.
  `--tiefe` ist der Abstand der Flaechen von der Achse, vom Skript als `Breite / 2 * Wurzel(3)`
  gesetzt (regelmaessiges Sechseck), bei jeder Groessenaenderung neu. Hoehe der Buehne
  genau eine Bildschirmhoehe: `#nachrichten-bereich` ist `min(100svh - 1.5rem, 64rem)` hoch,
  die Buehne nimmt mit `flex: 1 1 auto` den Rest unter der Tafel. Das gilt in beiden
  Betriebsarten, im Vollbild gibt `inset: 0` die Hoehe vor. Die Flaechen sind genau so hoch
  wie die Buehne (`inset: 0`) - die frueheren 106 Prozent gegen den Streifen, den die Neigung
  oben laesst, haben die oberste Meldung abgeschnitten. Tafel und Buehne haengen ohne Fuge aneinander (`gap: 0`, Rundungen
  oben bzw. unten abgeflacht). Die Tafel selbst hat keinen Rahmen und keine graue Flaeche mehr,
  nur `rgba(4, 4, 10, .72)` als Schleier ueber dem Sternenfeld, und keinen Quellenkopf: der
  Name steht schon im Band darueber.
- **Kein Ueberblenden beim Drehen** (nur `visibility`): eine Opacity-Ueberblendung erzeugt
  waehrend der Drehung ein Doppelbild. Stattdessen ist die Neigung auf 3 Grad zurueckgenommen,
  dann ueberlappen sich die oberen Ecken zweier benachbarter Flaechen kaum noch (bei Rechtecken
  statt Trapezen laesst sich das nicht ganz vermeiden; ein Trapez wuerde den Text an den oberen
  Ecken abschneiden). Drehdauer `.45s`, `will-change: transform`, Aufraeumen nach 480 ms.
  Die Flaechen sind unten buendig und `height: 106%`, weil die Neigung sie optisch staucht -
  sonst bleibt oben ein schwarzer Streifen stehen.
- **Pfeile**: eigene Leiste `#pfeil-leiste`, `position: fixed` auf `top: 70vh`, also 20 Prozent
  der **Bildschirm**hoehe unter der Mitte - an der Buehne haengend waeren sie bei deren Laenge
  zwei Bildschirme weit unten. Ein `IntersectionObserver` blendet sie aus, sobald die Buehne
  aus dem Bild ist.
- **Nur die Nachbarn im Voraus**: Nach `load` holt das Skript die Zeitung links und die rechts
  daneben per `fetch`, liest sie mit `DOMParser` und legt nur `#nachrichten-tafel` in die Map
  `tafeln` (Skripte laufen dabei nicht mit, DOMParser markiert sie als nicht ausfuehrbar; das
  `id` wird am Klon entfernt, damit es im Dokument nur einmal vorkommt, die Klasse
  `nachrichten-tafel` bleibt als Haken fuer CSS). `nachbarnFuellen()` legt sie auf die
  Flaechen `seite ± 1`. Eine weiter entfernte Quelle wird beim Klick geholt und erst dann
  gedreht; einmal geholt, bleibt sie gemerkt. Frueher wurden alle zwoelf vorgeladen - das kostete
  elf Seitenabrufe je Besucher und ist bewusst zurueckgenommen.
- **Nur die vordere Flaeche ist sichtbar** (`.sechseck-seite { visibility: hidden }`, Klasse
  `ist-sichtbar` am vorderen und waehrend der Drehung am Zielfeld). Ohne das stehen die
  Nachbarflaechen als graue Trapeze links und rechts im Bild **und schlucken das Scrollen**,
  weil sie die Mitte ueberlappen. `.sechseck-inhalt` hat deshalb auch kein
  `overscroll-behavior: contain` mehr: am Ende der Liste soll die Seite normal weiterscrollen.
- **Quellenwechsel ohne Neuladen**: Klick auf Band oder Pfeil wird abgefangen, die fertige
  Tafel kommt aus der Map auf die Flaeche, die nach vorn gedreht wird, danach `--winkel` um
  `Schritt * 60deg` weiter. Der Schritt ist der kuerzeste Weg im Ring der zwoelf Quellen,
  deshalb hoechstens 180 Grad. Anschliessend werden Band, Pfeile, `document.title` und per
  `history.pushState` die Adresse nachgezogen. Ist eine Quelle noch nicht geladen, bleibt es
  beim gewoehnlichen Link. Ohne JavaScript ebenso.
- **Mausrad und Rechtsklick**: Das Rad gehoert allein dem Scrollen in den Meldungen. Gewechselt
  wird per `contextmenu` auf der Buehne - rechte Haelfte vor, linke zurueck. Ueber dem Band oben
  schiebt das Rad das Band seitwaerts.
- **Handy-Modus**: Der Knopf `#vollbild-knopf` setzt `.ist-vollbild` auf `#nachrichten-bereich`
  (`position: fixed; inset: 0`), sperrt das Scrollen des Rumpfes und laesst die Buehne den Rest
  der Hoehe fuellen. Darin bleiben **nur Zeitungsband und Tafel**: Ansichtsschalter
  (`.infasivview-leiste` (steht **ueber** dem Band, linksbuendig: ganz links der Vollbildknopf, daneben die fuenf Ansichten)), Quellenkopf (`.tafel-kopf`) und Hinweiszeile sind ausgeblendet, zum
  Beenden gibt es `#vollbild-schliessen` oben rechts, dazu Escape. **Die Seite oeffnet im
  Vollbild**; wer es schliesst, bekommt es nicht wieder vorgesetzt (`localStorage`,
  `karteikarten-nachrichten-vollbild`). Die Schrift waechst dort mit der Fensterbreite:
  `font-size: clamp(1rem, calc(.5rem + .625vw), 2rem)` auf `.infasivview` und
  `.sechseck-inhalt` - 16 px bei 1280, 32 px bei 3840 Bildpunkten, also genau das, was auf
  einem 32-Zoll-Schirm 200 Prozent Browserzoom entspricht. Damit das durchschlaegt, haengen
  die Groessen in der Tafel an `em` und nicht an `rem` (Bootstraps `.small` ist bereits `em`). **Achtung:** `.nachrichten-bereich`
  traegt `position: relative` aus dem eigenen Stilblock und *nicht* Bootstraps Hilfsklasse
  `position-relative` - die hat `!important` und wuerde das `position: fixed` des Vollbilds
  ueberstimmen (genau dieser Fehler hat den Vollbildmodus einmal lahmgelegt). Im Sternenlauf fuellt die
  Tafel das Bild (Hoehenkette `.sechseck-inhalt` -> `.nachrichten-tafel` -> `.meldungen-buehne`,
  alle auf 100 Prozent, sonst greift die Prozenthoehe nicht). Bewusst kein `requestFullscreen`: das kann iOS auf dem
  iPhone fuer beliebige Elemente nicht.
- **Sechs Anzeigemodi**: `liste` (Vorgabe), `zylinder`, `sternenlauf`, `roehre`, `blockroehre`
  (Knopf „Block“), `terminal`. Die **Sternenroehre ist am 22.12.2026 entfernt** worden; ein
  gemerkter Modusname, den es nicht mehr gibt, faellt in `ansichtAnwenden()` auf `liste`
  zurueck. Die Meldungen
  stehen **nur einmal** im HTML; umgeschaltet wird allein `data-ansicht` an `.meldungen-buehne`,
  den Rest macht CSS. Die Wahl liegt in `localStorage` unter `karteikarten-nachrichten-ansicht`
  und wird nach jedem Trommelwechsel erneut auf die frische Tafel angewandt.
  `sternenlauf` ist der Star-Wars-Vorspann **ohne Animation**: die Buehne steht still und gibt
  mit `perspective: 34rem` die Flucht vor, die Ebene darin ist mit `rotateX(33deg)` gekippt und
  wird in sich gescrollt. Flacher oder steiler: nur diese beiden Werte plus das `padding` der
  Ebene aendern. Das Feld fuellt die ganze Tafel (`height: 100%` ueber die Kette
  `.sechseck-inhalt` -> `.nachrichten-tafel` -> `.meldungen-buehne`, Innenabstand dann 0).
  **Vorlauf** (22.12.2026): der Platz vor der ersten Meldung, damit der Strom anlaeuft statt
  fertig dazustehen. Bewusst am Listenanfang (`margin-top` der `.meldungen-liste`) und nicht am
  `padding` der Ebene: leer sein soll der Weg zur ersten Meldung, nicht die Anzeige darueber.
  Ausgangswert war `min(9.5em, 58vh)`, rund zwei Meldungen; der Nutzer hat auf die **Haelfte**
  gekuerzt, `[data-ansicht="sternenlauf"] .meldungen-liste { margin-top: min(4.75em, 29vh) }`.
  **Merke:** beide Zahlen immer im selben Verhaeltnis aendern, sonst springt der
  Vorlauf zwischen Handy und PC. Der Zylinder hat seinen eigenen Vorlauf, der steht im Skript
  in Bildpunkten (siehe dort).
  **Merke:** Fluchtpunkt und Winkel haengen an der Hoehe des Feldes. Als es noch
  `min(58vh, 34rem)` hoch war, passten 26rem und 38 Grad; bei ueber 300vh liefe die Schrift
  damit schon nach zwei Meldungen zum Punkt zusammen.
- **`zylinder` (22.12.2026)**: steht seit diesem Tag an der Stelle des frueheren `zeitung`
  (Text in Spalten, Georgia) - der Nutzer wollte dafuer "ein weiteres Fenster". Es ist der
  Sternenlauf, aber **nicht** als eine schraege Ebene, sondern als **liegende Walze**: jede
  Meldung ist ein eigenes Brett auf einem waagerechten Zylinder. Die Meldung in der Mitte
  des Fensters sitzt auf dem Scheitel, steht flach vor dem Leser und ist am groessten; nach
  oben und unten drehen sich die Meldungen um die Achse weg, ruecken nach hinten und werden
  kleiner. Gerechnet wird das im Skript (`zylinderLegen`, siehe unten) - der Winkel haengt am
  Scrollstand, und den kennt CSS nicht.
  **Der Fluchtpunkt (`perspective: 40rem`, `perspective-origin: 50% 50%`) gehoert an
  `.meldungen-ebene` und nicht an die Buehne.** `perspective` wirkt nur auf die
  **unmittelbaren** Kinder; die gedrehten `li` haengen an der Ebene ueber die Liste, die
  dafuer `transform-style: preserve-3d` traegt. Stand er eine Stufe zu hoch, blieb die
  Drehung ein blosses Zusammenquetschen ohne Tiefe - die Meldungen oben und unten waren
  **nicht** kleiner, und genau darum geht es hier. Genau dieser Fehler war beim ersten
  Versuch drin.
  Die Farben kommen vom Sternenlauf: die gelben Regeln stehen jetzt auf
  `[data-ansicht="sternenlauf"], [data-ansicht="zylinder"]`. Der Name faengt bewusst **nicht**
  mit `stern` an und endet **nicht** auf `roehre`, damit er weder die gekippte Ebene noch das
  Glas ungefragt erbt.
- **`roehre` (Dezember 2026)**: ein Fallout-Terminal. **Es gibt darin keine Maske mehr**
  (seit 22.12.2026, Endstand). Die Woelbung macht allein die Walze `zylinderLegen()` weiter
  unten, also eine wirkliche Drehung im Raum. Weg sind damit auch `glasMaske()`,
  `--roehre-glas` und jedes `mask-image`.
  `.meldungen-ebene` traegt ein leichtes Flimmern. Alle
  Farben haengen an vier Variablen ganz oben in der Regel: `--phosphor` (als `R, G, B` **ohne**
  `rgb()`, damit `rgba(var(--phosphor), x)` geht), `--roehre-grund`, `--roehre-tief`,
  `--roehre-dunkel`. **Die Woelbung stellt der Nutzer selbst ein**: Schieber `#roehre-woelbung`
  in der Ansichtsleiste, sichtbar nur bei `[data-ansicht="roehre"]` (das setzt
  `ansichtAnwenden()` am Bereich). Er steuert allein die Walze, siehe `walzenWerte()`.
  **Seit 22.12.2026 reicht er von -20 bis 20 PROZENT**, und der Wert des Schiebers IST
  der Prozentsatz. Vorher ging er von -26 bis 26 und die Anzeige zeigte die **Haelfte**
  davon, also hoechstens 13 Prozent - der Nutzer wollte plus/minus 20. Gerechnet wird
  unveraendert `anteil = wert / 20`, `radius = hoehe * (1,05 + 1,2 * (1 - |anteil|))`,
  unter 8 Prozent Betrag flach. **Minus** woelbt nach innen, man sieht in die Bildroehre
  hinein; **Plus** nach aussen wie ein Fernseher. Aus dem **Betrag** kommt auch
  `--roehre-einzug`, der Innenabstand der Schrift (`0,2 + Betrag * 0,0715` rem, auf die
  neue Spanne umgerechnet).
  **Ein Schieber, zwei gemerkte Werte** (Vorgaben **+15** fuer die Roehre, **-17** fuer den
  Block): `WOELBUNG_VORGABEN`, `woelbungFuer(modus)`, Speicherplatz
  `karteikarten-nachrichten-woelbung-<modus>`. Welcher Wert gilt, haengt an
  `aktuelleAnsicht`; `woelbungZeigen()` stellt Schieber, Anzeige und Einzug nach jedem
  Ansichts- und Trommelwechsel neu, `woelbungSetzen()` nimmt den Zug am Schieber entgegen
  und schreibt ihn **nur der gerade gewaehlten Roehre** gut.
  **Merke - der ganze Weg am 22.12.2026, damit ihn niemand nochmal geht:** Eine Maske
  schneidet nur weg, sie biegt nichts. (1) Maske an der Buehne, fast schwarzes Gehaeuse
  dahinter - Schwarz aus Schwarz, "keine Woelbung zu erkennen". (2) Mittelgraues Gehaeuse -
  sichtbar, aber "der graue Rahmen soll weg". (3) Kein Gehaeuse, Kante per `drop-shadow`
  nachgezeichnet - wieder ein Rahmen, "das durch die Woelbung gesteuerte Fenster ist
  unerwuenscht". (4) Maske mit weicher Kante auf der Schrift - "die Seiten der Meldungen sind
  ausgegraut". (5) Maske nur noch oben und unten - "blendet einfach nur die Ecken aus".
  (6) **Endstand:** gar keine Maske, sondern `zylinderLegen()` - eine echte Drehung im Raum.
  Wer wieder zum Maskieren greift, faengt von vorn an.
  Seit 22.12.2026 **Bernstein** (`255, 176, 40`) statt Phosphorgruen: gegen den
  fast schwarzen Schirm liest es sich besser, und Bernsteinmonitore gab es damals genauso.
  Die gruenen Werte stehen als Kommentar daneben, Umstellen sind vier Zeilen.
  **Schrift der geraden Roehre seit 22.12.2026: IBM Plex Mono im Schnitt 500** (SIL OFL,
  14 + 13 kB, selbst gehostet in `wwwroot/fonts/ibm-plex-mono-500-latin.woff2` und
  `-latin-ext.woff2`, `@font-face` in `site.css` mit `unicode-range`). Sie ist fuer
  Bildschirme gezeichnet - offene Punzen, unterscheidbare Null, Eins und I - und kraeftig
  genug, dass sie auf dem geschlossenen Schirm bei jeder Groesse klar steht. Dazu
  `letter-spacing: .012em` statt der `.035em` der Ebene (die gelten der Ersatzschrift des
  Geraets) und ein engerer `text-shadow`. Auf `.meldung-titel` steht
  `font-weight: 500 !important` gegen Bootstraps `fw-semibold`, damit der Browser nichts
  nachbildet. **Kein Fettschnitt**: der Unterschied zwischen Meldung und Beitext kommt ueber
  die Helligkeit.
  Hier standen nacheinander VT323 (DEC-Terminal, `1.3em` noetig) und Share Tech Mono - beide
  zu duennstrichig, sie verschwammen unter dem Leuchtschein mit dem Hintergrund. **Share Tech
  Mono ist am 22.12.2026 ganz gegangen**, mit `@font-face` und `.woff2`-Datei: sie trug nur
  noch die Sternenroehre, und die gibt es nicht mehr.
  Die Kopf- und Fusszeilen (`.roehre-kopf`, `.roehre-fuss`) stehen **im** Rollbereich, damit
  keine feste Hoehe eingerechnet werden muss, und sind sonst `display: none`.
  **Zwischen den Meldungen eine volle Leerzeile** (22.12.2026): `margin-bottom: 1.45em` auf
  `[data-ansicht="roehre"] .meldungen-liste > li`, das letzte auf 0. 1,45em ist genau der
  `line-height` der Ebene; in em und nicht in rem, damit es mit der Lupe mitwaechst.
  **Die Retro-Optik** steckt an vier Stellen, alle am 22.12.2026 auf Wunsch verstaerkt:
  (1) das waagerechte Zeilenraster im `.meldungen-schleier`, 2 Punkte klar / 1 Punkt dunkel,
  Deckung `.34` (von `.24` herauf; viel weiter frisst es die Unterlaengen).
  (2) **neu** eine senkrechte Streifenmaske im selben Schleier, 1 von 3 Punkten mit `.1`
  Deckung - wie die Schlitzmaske eines Trinitron. Waagerechte Zeilen allein sehen nach
  Fernseher aus, erst das Kreuzmuster sieht nach Monitor aus. Schwach halten, sonst flirrt es.
  (3) **neu** das wandernde Band: `.meldungen-schleier::after`, 30 Prozent hoch, startet um
  seine eigene Hoehe ueber dem Bild und laeuft in 7,5 s durch (`roehre-bandlauf`, `433%` =
  130 Prozent Schirmhoehe geteilt durch 30 Prozent Bandhoehe - wird die Hoehe geaendert, muss
  diese Zahl mit).
  (4) **neu** eine warme Schliere unter jedem Buchstaben (dritter `text-shadow`,
  `0 .045em .06rem rgba(255,94,0,.3)`), wie bei leicht verstellter Konvergenz. Bewusst nach
  unten und nicht zur Seite, damit die Buchstabenkante seitlich scharf bleibt.
  Dazu flimmert es etwas haeufiger und tiefer. Alles Bewegte haengt in
  `prefers-reduced-motion`, das Band wird dort ganz ausgeblendet.
- **Die Woelbung der Roehre (`zylinderLegen`, 22.12.2026)**: die einzige Woelbung, die es
  noch gibt. Dieselbe Funktion traegt `zylinder`, `roehre` und `blockroehre`; sie dreht
  jedes Stueck (`.meldungen-liste > li`, `.roehre-kopf`, `.roehre-fuss`) einzeln um eine
  waagerechte Achse auf halber Fensterhoehe. Geometrie: eine Meldung, die im ungedrehten
  Fluss `s` Punkte unter der Mitte steht, liegt um `theta = s / R` herum; ihr Platz ist
  `y = R*sin(theta)`, `z = k*R*(cos(theta)-1)`, gekippt um `-k*theta`. `k = 1` woelbt nach
  vorn (Zylinder: Rand kleiner), `k = -1` nach innen (Roehre: Rand kommt entgegen, man sieht
  **in** die Bildroehre). Verschoben wird nur um `y - s`, weil die Meldung im Fluss schon bei
  `s` steht. `offsetTop`/`offsetHeight` sind dafuer genau richtig: sie liefern die Lage
  **ohne** die Drehung, sonst beisst sich die Rechnung in den Schwanz.
  Die **Richtung der Roehre kommt aus dem Vorzeichen des Woelbungsschiebers**, die Staerke aus
  seinem Betrag (`radius = hoehe * (1.05 + 1.2 * (1 - |anteil|))`, flach ab `|anteil| < 0.08`).
  **Der Zylinder hat seinen eigenen Schieber `#zylinder-neigung`** (`data-fuer="zylinder"`,
  sichtbar nur bei `[data-ansicht="zylinder"]`, gemerkt unter
  `karteikarten-nachrichten-zylinder-winkel`, 0 bis 60 Grad, Vorgabe **39**). Er gibt **den
  Winkel am Rand des Fensters** vor und nicht den Radius - das ist die Groesse, die man
  wirklich sieht. Die Vorgabe war bis zum 22.12.2026 **34** (der alte feste Radius
  `hoehe * 0,85`); der Nutzer wollte 39, und weil ein gemerkter Wert die Vorgabe sonst
  ueberstimmt haette, heisst der Schluessel seither `...-zylinder-winkel` statt
  `...-zylinder-neigung`. **Merke:** jede Aenderung einer Vorgabe, die schon einmal im
  `localStorage` gelandet ist, braucht einen neuen Schluesselnamen, sonst sieht sie
  niemand. Eine Meldung am Rand steht eine halbe Fensterhoehe von der Mitte weg, und
  diese Strecke ist auf dem Zylinder die Bogenlaenge, also
  `radius = (hoehe / 2) / (grad im Bogenmass)`; unter 2 Grad bleibt es flach. Die 34 Grad sind
  genau der fruehere feste Wert `radius = hoehe * 0.85`, damit sich ohne Zutun nichts aendert.
  Der **Vorlauf des Zylinders** steht ebenfalls im Skript, in Bildpunkten, weil er an der
  Fensterhoehe haengt: oben `hoehe * 0.24` (ein Drittel des urspruenglichen 0,72 - der Nutzer
  wollte ihn kuerzer), unten unveraendert `hoehe * 0.55`. Das untere ist **kein** Vorlauf,
  sondern der Platz, den die letzte Meldung braucht, um noch auf den Scheitel zu kommen.
  **Zwei Fallen, beide schon hineingetreten:** (1) `perspective` gehoert an die
  `.meldungen-ebene`, nicht an die Buehne (siehe `zylinder` oben). (2) Nach innen gewoelbt
  waechst ein Stueck ins Unendliche, je naeher es dem Fluchtpunkt kommt - weit ausserhalb des
  Bildes kam so der **zehnfache** Massstab heraus. Deshalb `z` bei drei Zehnteln der
  Fluchtpunktweite abfangen (`getComputedStyle(ebene).perspective`); im sichtbaren Bereich
  greift die Schranke nie.
  Gerechnet wird in `requestAnimationFrame`, angestossen von einem `scroll`-Horcher in der
  **Fangphase** an `document` (ein inneres Feld laesst `scroll` nicht aufsteigen, und die
  Ebenen werden beim Trommelwechsel ausgetauscht), dazu `resize`, `document.fonts.ready`,
  jeder Schieberzug und jedes `ansichtAnwenden()`.
- **`blockroehre` - der Knopf heisst „Block“ (22.12.2026)**: ein **Klon der Roehre ohne eine
  einzige doppelte Zeile**. Er steht da, wo bis zu diesem Tag die Sternenroehre stand.
  Moeglich macht das der Name: er **endet auf `roehre`**, und seit dem Umbau stehen **alle**
  Regeln der Roehre auf `[data-ansicht$="roehre"]` - vorher war ein Teil auf dem genauen Wert
  `[data-ansicht="roehre"]`, weil sich die Sternenroehre sonst Dinge geholt haette, die ihr
  nicht zustanden. Mit deren Wegfall ist die Unterscheidung hinfaellig geworden, und aus dem
  Familienselektor wird der Bauplan fuer den Zwilling.
  **Der einzige Unterschied zwischen beiden ist der Woelbungswert**: die Roehre steht ab Werk
  auf **+15 Prozent** (nach aussen wie ein Fernseher), der Block auf **-17** (nach innen, man
  sieht in die Bildroehre hinein) - so hat der Nutzer sie eingestellt, die Namen sagen also
  nichts ueber die Richtung. **Ein Schieber in der Leiste, zwei gemerkte Werte**:
  `WOELBUNG_VORGABEN = { roehre: 15, blockroehre: -17 }`, gemerkt unter
  `karteikarten-nachrichten-woelbung-<modus>`, nachgeschlagen von `woelbungFuer(modus)`, und
  welcher gilt, haengt an `aktuelleAnsicht` (schreibt `ansichtAnwenden()`). `woelbungZeigen()`
  stellt Schieber, Anzeige und `--roehre-einzug` nach jedem Ansichts- und Trommelwechsel neu.
  **Achtung:** jeder weitere Modusname, der auf `roehre` endet, ist damit automatisch noch ein
  Klon - gewollt bei einem dritten Bildschirm, eine Falle bei allem anderen. Umgekehrt steht
  der Sternenlauf seit dem 22.12.2026 wieder auf seinem **genauen** Namen statt auf
  `^="stern"`: ein Anfangsvergleich mit nur noch einem Treffer ist eine Falle ohne Nutzen.
- **`terminal` - der CRT-Terminal-Reiter (22.12.2026)**: steht in der Leiste als letzter
  und ist der einzige Modus, der ein wirkliches **Geraet** nachstellt statt einer
  Form. Vorbild ist der **plane** Flat-Square-Schirm (Sony Trinitron FD, IBM 3278):
  **ausdruecklich ohne Woelbung** - die Tiefe kommt allein aus Licht (Eckvignette 35 %,
  Innenschatten, Glasreflex 4 %). Wer hier eine Walze oder eine Maske einbaut, nimmt dem Modus
  genau das, wofuer er da ist. Der Name faengt bewusst **nicht** mit `stern` an und endet
  **nicht** auf `roehre`, erbt also weder die gekippte Ebene noch Glas und Farbe der Roehre;
  alles steht fuer sich im eigenen Abschnitt von `Pages/Nachrichten/Index.cshtml`.
  - **Farbe:** P3-Bernstein `#ffb000` auf `#140c02`, dazu **ein** roter Alarmton
    (`--crt-alarm: #ff2d16`), sonst nichts Buntes. `--phosphor` heisst wie in der Roehre und
    steht ohne `rgb()` davor - so nutzt das Terminal den Blockcursor `.roehre-cursor` und den
    Fuss `.roehre-fuss` unveraendert mit.
  - **Raster:** Schrift fest **16 px**, Zeile `--crt-zeile: 1.25em` = 20 px, Spalte **80 ch**.
    Alle Abstaende sind Vielfache von `--crt-zeile`, alle Breiten Vielfache von `ch`. Die Lupe
    der uebrigen Ansichten (`clamp` auf `.sechseck-inhalt`) ist hier ueberschrieben; ab 2560 px
    Fensterbreite wird `--crt-skala` **ganzzahlig** auf 2 verdoppelt - so wird eine Bitmapschrift
    groesser, und nur so bleibt das Raster ganzzahlig. Schrift ist **IBM Plex Mono 500** (schon
    selbst gehostet); eine echte Bitmapschrift waere eine weitere Datei aus fremder Quelle.
  - **Logzeilen** `[Datum] SEVERITY > Titel`, vom Server gesetzt (`.log-praefix` mit
    `.log-datum`, `.log-stufe`, `.log-pfeil`), in allen anderen Ansichten `display: none`.
    Die Stufe haengt **allein am Alter** der Meldung und nicht an ihrem Text: unter 90 Minuten
    `ALERT` (rot), unter 8 Stunden `WARN`, sonst `INFO`. Das Praefix ist genau **23 Zeichen**
    breit, darum `padding-left: 23ch` und `text-indent: -23ch`; **wer am Datumsformat dreht,
    muss die 23 mitaendern.** Unter 48 rem faellt `.log-datum` weg und es sind 8 Zeichen -
    beide Zahlen gehoeren zusammen. Beitext und zweite Zeitangabe sind hier aus: ein Protokoll
    zeigt den Eintrag, nicht den Aufsatz dazu.
  - **Die zehn Effektschichten**, in dieser Reihenfolge und an diesen Stellen: Phosphor-Bloom und
    chromatische Aberration ±0,4 px als `text-shadow` an der Ebene; Scanlines mit 3-px-Periode
    (ab `min-resolution: 2dppx` **4 px**), Aperture Grille 8 %, Vignette 35 % und Glasreflex 4 %
    als vier Lagen im `background` des `.meldungen-schleier`; Rauschen 3 % bei 10 fps als
    `feTurbulence`-Datenadresse im `::before` (`steps(1)`, zehn Stellungen je Sekunde);
    Netzfrequenz-Rollbalken im `::after`; Flackern 0,97-1,0 (`crt-flackern`) und 1-px-V-Hold-
    Sprung (`crt-vhold`, **`steps(1)` ist Pflicht**, sonst wackelt es statt zu springen) als
    zwei Animationen an der Ebene. Alles Ueberlagerte: `pointer-events: none` + `aria-hidden`.
    **Kein Canvas** - der Text bleibt gewoehnliches, markierbares DOM.
  - **Im Skript** steht nur, was CSS nicht kann: der **Rollbalken** alle **7-12 s** gewuerfelt
    (Klasse `rollt`, 1250 ms Laufzeit - die Zahl steht doppelt, in CSS und Skript), der
    **Hochlauf** unter **900 ms** und **einmal je Sitzung** (`sessionStorage`,
    `karteikarten-nachrichten-crt-hochlauf`, Klasse `laeuft-hoch`; die 900 ms stehen ebenfalls
    doppelt), und der **Netzschalter** `.crt-schalter` in der umgekehrten Statusleiste
    `.crt-leiste` (Klasse `crt-ist-aus`: das Bild faellt in einen Strich zusammen). Der Schalter
    haengt als **ein** Horcher am Dokument, nicht an jedem Knopf - beim Trommelwechsel haengen
    mehrere Kopien der Tafel im Dokument. Der Aus-Zustand wird bewusst **nicht** gemerkt.
  - Bei `prefers-reduced-motion` ist alles Bewegte aus: Flackern, Sprung, Rauschen, Rollbalken
    und Hochlauf. Das Bild selbst bleibt vollstaendig.
- **Eine Meldung je Rollschritt (22.12.2026)**: In **allen** Ansichten springt der
  Meldungsstrom von Meldung zu Meldung statt frei zu rollen - ein Griff ins Mausrad, ein
  Tastendruck (Pfeil hoch/runter, Bild hoch/runter, Leertaste, `j`/`k`), eine Meldung.
  Drei Teile im Skript:
  - `rollerVon(b)` sagt, **wer ueberhaupt rollt**: in der Liste `.sechseck-inhalt` (die
    Meldungen stehen im Fluss der Seite), in allen uebrigen Ansichten `.meldungen-ebene`
    in sich selbst. Diese Unterscheidung ist die haeufigste Fehlerquelle an dieser Stelle.
  - `bezugsAnteil(modus)` sagt, **wo eine Meldung einrastet**: `0` (oben) in Liste und
    CRT-Terminal, `0.5` (**Mitte**) in allem Uebrigen - Zylinder, Sternenlauf, Roehre, Block.
    Die Mitte ist dort kein Geschmack, sondern Geometrie: die Achse der Walze liegt auf
    halber Fensterhoehe, die Meldung **auf dem Scheitel ist die ungedrehte** - und genau
    die soll man lesen. Im Stilblock steht dieselbe Fallunterscheidung noch einmal als
    `scroll-snap-align`, und zwar **genauso herum**: `center` fuer alle, `start` nur fuer
    Liste und Terminal. Wer eine aendert, muss die andere mitaendern, sonst zieht der
    Browser die Meldung hinter dem Skript wieder weg.
  - `schrittScrollen()` sucht die Meldung am Bezugspunkt und faehrt die naechste an.
    Eine gemeinsame Sperre (`schrittErlaubt`) fuer Rad (230 ms) und Tastatur (120 ms):
    ein Zeigergeraet schickt sonst ein Dutzend Ereignisse je Wisch.
  **scroll-snap steht seit 22.12.2026 auf `mandatory`** (vorher `proximity`): mit proximity
  rastete der Browser nur ein, wenn er ohnehin dicht daneben stehenblieb, und am Finger lag
  der Text deshalb meist zwischen zwei Meldungen. Dazu `scroll-snap-stop: always`, sonst
  fliegt ein Wisch mit Schwung ueber mehrere Meldungen und „eine Meldung je Scrollbewegung“
  gaelte nur fuer Rad und Tastatur. **`.halt-anfang` ist die Bedingung dafuer**: ein leeres
  Element ganz oben im Rollfeld mit `scroll-snap-align: center`. Es mittig zu stellen verlangte
  einen negativen Rollstand, der auf Null gekappt wird - damit ist Null ein gueltiger
  Haltepunkt und der **Vorlauf** bleibt stehen, den mandatory sonst sofort weggerissen haette.
  **Wer `.halt-anfang` entfernt, nimmt den Vorlauf mit.**
- **Nur laengs rollen (22.12.2026)**: `.sechseck-inhalt` und `.meldungen-ebene` tragen
  `overflow-x: hidden` und `touch-action: pan-y pinch-zoom`. Ohne das rutschte auf dem Handy in
  Roehre und Block die Meldungsspalte bei einem schraegen Wisch seitlich weg: die Meldungen
  sind raeumlich gedreht, und was dem Leser entgegenkommt, wird durch den Fluchtpunkt breiter
  als das Fenster - damit wurde das Rollfeld quer rollbar. Das Zoomen mit zwei Fingern bleibt
  erlaubt (`pan-y` allein wuerde es mit abschalten), und der Wisch quer zum Zeitungswechsel
  merkt nichts davon: den wertet das Skript selbst aus, nicht der Browser.
- **Am Ende der Zeitung weiter: die naechste rechts (22.12.2026)**. Steht der Strom auf der
  **letzten** Meldung **und** ist der Rollbereich unten angekommen, loest ein weiterer
  Schritt nach unten `weiter(1)` aus. Beide Bedingungen zusammen, sonst springt eine lange
  letzte Meldung zu frueh. Die Sperre danach ist mit 900 ms **laenger als die Drehung der
  Trommel** (480 ms), sonst rutscht der Strom gleich in die uebernaechste Zeitung.
  Nach oben gibt es das **nicht**: der Nutzer hat nur die Richtung nach rechts gewollt.
- **Wischen auf dem Handy (22.12.2026)**: quer ueber die Buehne gewischt wechselt die
  Zeitung, nach links gewischt holt die rechte herein - wie beim Blaettern durch Bilder.
  `touchstart`/`touchend` an `#sechseck-buehne`, beide **passiv**: laengs wird nichts
  abgefangen, dort rollt der Browser weiter. Erkannt wird ab 60 Punkten Weg, nur wenn er
  mindestens das 1,6fache der Hoehe betraegt und die Geste unter 700 ms dauert. Danach
  steht 400 ms lang `gewischt` - sonst blaettert der Klick, den manche Geraete nach einem
  Wisch noch hinterherschicken, ein zweites Mal.
- **Erst messen, dann schreiben (`masseHolen`, 22.12.2026)**: `zylinderLegen()` hat frueher
  in EINER Schleife abwechselnd gelesen (`offsetTop`) und geschrieben (`style.transform`).
  Jedes Lesen nach einem Schreiben zwingt den Browser zu einer sofortigen Neuberechnung des
  Layouts - bei dreissig Meldungen dreissigmal je Bild. Daher kam das **Wippen beim schnellen
  Scrollen**: die Drehung hing dem Scrollstand hinterher. Jetzt liegen die Lagen in einem
  Zwischenspeicher (`masse`, eine WeakMap je Ebene), und die Schleife **schreibt nur noch**.
  `masseVerwerfen()` erhoeht einen Stand, damit alles neu gemessen wird; das ist faellig bei
  Fenster- und Vollbildwechsel, Ansichtswechsel, Schieberzug, Schriftankunft und jeder
  Aenderung des Zylinder-Vorlaufs. **Wer in diese Schleife wieder eine Abfrage einer Lage
  schreibt, holt das Wippen zurueck.**
- **Verstreute Buchstaben beim Vollbildwechsel (behoben 22.12.2026)**: Der Wechsel aendert die
  Hoehe des Rollfelds, **ohne dass am Fenster ein `resize` anfaellt**. Wurde waehrend des
  Umbruchs gerechnet, war die Hoehe kurz winzig, der Walzenradius damit auch, und jeder
  Winkel lief in die Begrenzung `GRENZE` - alle Meldungen landeten uebereinander in der
  Mitte, und danach kam nichts mehr, was das richtiggestellt haette. Zwei Haken dagegen:
  `vollbild()` verwirft die Lagen und rechnet zweimal (sofort und im naechsten Bild), und an
  **jedem** `.meldungen-ebene` haengt ein `ResizeObserver` (`wacheSetzen()`, gesetzt in
  `ansichtAnwenden()`), der jede Groessenaenderung auffaengt - gleich, wodurch sie kommt.
- `Index.cshtml.cs` liefert zusaetzlich `Vorherige`/`Naechste` fuer die beiden Pfeile; sie laufen
  am Ende der Liste rundum. Die Pfeile sitzen auf `top: 70%` der Buehne, also 20 Prozent
  unter deren Mitte.
- **Kein iframe:** tagesschau, ZDF, DW, Deutschlandfunk und NZZ verbieten das Einbetten
  (`X-Frame-Options`/`frame-ancestors`). Deshalb liest `Services/NachrichtenFeeds.cs` den offiziellen
  RSS-/Atom-Feed (RSS 2.0 und Atom, Vergleich über `Name.LocalName`), räumt HTML aus den Texten und legt das
  Ergebnis in einen gemeinsamen `ConcurrentDictionary`-Zwischenspeicher. Antwortet ein Anbieter nicht,
  bleibt der alte Stand stehen bzw. die Seite zeigt einen Hinweis – nie eine Fehlerseite.
- **Wie die Anbieter geschont werden (22.12.2026)** – vier Dinge greifen ineinander, alle in
  `Services/NachrichtenFeeds.cs` und `Services/NachrichtenWaermer.cs`:
  1. **Es fragt immer nur einer.** Je Adresse ein `Eintrag` mit eigener `SemaphoreSlim`. Oeffnen
     zwei Besucher gleichzeitig dieselbe Zeitung, holt einer und der andere bekommt dasselbe
     Ergebnis. Vorher gingen zwei Anfragen hinaus.
  2. **Bedingungsabruf.** `ETag` und `Last-Modified` werden gemerkt und als `If-None-Match` bzw.
     `If-Modified-Since` mitgeschickt. Hat sich nichts getan, antwortet der Anbieter mit **304**
     und schickt den Feed gar nicht erst – ein paar Kopfzeilen statt hundert Kilobyte.
  3. **Wir hoeren auf den Anbieter.** Nennt er `Cache-Control: max-age`, gilt seine Frist, solange
     sie laenger ist als unsere 10 Minuten (`Ttl`), hoechstens aber eine Stunde. Antwortet er
     gar nicht, bekommt er zwei Minuten Ruhe (`Strafpause`) statt bei jedem Seitenaufruf ein
     neues Anklopfen.
  4. **Warmgehalten wird nur, was jemand liest.** `NachrichtenWaermer` (ein `BackgroundService`,
     angemeldet in `Program.cs`) sieht **alle 8 Sekunden genau einen** faelligen Feed nach:
     den am laengsten nicht geprueften unter denen, die in den letzten **zwei Stunden** jemand
     geoeffnet hat (`WarmDauer`), und auch den nur, wenn er aelter als **5 Minuten** ist
     (`WarmFrist`). **Warum nicht einfach alle Feeds alle fuenf Minuten?** Die Seite kennt rund
     **vierzig** Quellen, und die meisten sieht an einem Tag niemand an. Alle im Takt abzufragen
     hiesse, die Anbieter **staerker** zu belasten als heute. So kostet eine ungelesene Quelle
     gar nichts, und mehr als siebeneinhalb Anfragen je Minute koennen insgesamt nie hinausgehen –
     einzeln nacheinander, nie im Schub. Dass die Seite schneller aufgeht, ist der Nebeneffekt.
- `Pages/Himmel/Index.cshtml.cs`: `Finsternisse` (festes Datum, Quelle timeanddate.de) + `Stroeme` (Sternschnuppen,
  jedes Jahr gleiches Datum, Jahr wird in `OnGet` berechnet). `OnGet` blendet Vergangenes aus und zeigt die nächsten 10
  Termine. Darunter die Liste `Seiten` mit Astronomie-Webseiten.
- Alle externen Links mit `target="_blank" rel="noopener noreferrer"`; es werden keine fremden Inhalte eingebettet
  (keine iframes, kein CSP-Problem).

## Designs / Hintergrundfarben (Stand Dezember 2026)
- Knopf `#theme-toggle` (neben dem Namen im Einstellungen-Bereich der Seitenleiste) wechselt reihum: dunkel → 10 Farben nach Farbton sortiert (`window.BH_FARBEN` im Kopf von
  `_Layout.cshtml`) → wieder dunkel. KEIN heller/weißer Modus mehr; Standard ohne Auswahl = „Blau“ (`BH_STANDARD_FARBE` 476fcc). Logik in `site.js`; gespeichert in localStorage `karteikarten-farbe`
  (`karteikarten-theme` bleibt light/dark, damit der Taschenrechner-Rahmen mitwechselt).
- `BH_FARBE_ANWENDEN` wählt per WCAG-Kontrast schwarze oder weiße Schrift (`data-farbe="hell|dunkel"`, passendes
  Bootstrap-Thema); CSS am Ende von `site.css`. Test `Tests/farben.browser.cjs` misst den Kontrast je Farbe (≥ 4,5:1).
- Standard-Leiste #0a58ca (statt Bootstrap-Blau), Umriss-Knöpfe in Dunkel/Hell angepasst: alle Designs ≥ 4,5:1 (Test prüft streng).

## Börsenspiel (Stand Dezember 2026)
- Reiter „📈 Börsenspiel“ (`#nav-boerse`, nur angemeldet) → `Pages/Boerse/Index` bettet `wwwroot/boerse/spiel/index.html` als iframe ein
  (eigenes JS/CSS: `app.js`, `style.css`; aus dem Python-Börsenspiel übernommen). Paper-Trading mit Kursen von Yahoo Finance.
- Server: `Services/Boerse/` – `BoersenKurse.cs` (Yahoo-Abfragen, gemeinsamer Zwischenspeicher, Pause bei HTTP 429),
  `BoersenSpiel.cs` (Depot je Nutzer (Krypto immer in Bruchstücken), Orders: Market/Limit/Stop/Stop-Limit/Trailing/OCO, Stop-Loss/Take-Profit-Anhang),
  `BoersenMotor` prüft alle 20 s offene Orders aller Nutzer, `BoersenStand.cs` = JSON-Spielstand (Feldnamen wie in app.js).
- Speicher: Tabelle `BoersenDepots` (UserId, Daten = JSON, Geaendert); Konto löschen entfernt sie (`VergessenAsync` + DELETE).
- Schnittstelle `/boerse/api/*` in `Program.cs` (Ratenbegrenzung „boerse“, POST nur als JSON). Test: `Tests/boerse.browser.cjs`
- `index.html` des Spiels wird über `BoersenSeite.cs` mit `?v=<hash>` an js/css ausgeliefert (Cloudflare-Zwischenspeicher).
- Röhrenmonitor um das Spiel: `Pages/Boerse/Index.cshtml`, `wwwroot/css/roehrenmonitor.css`, `wwwroot/js/roehrenmonitor.js` (Tasten Retro, Zeilen, Hell, Vollbild, Ein/Aus).
  Ab 1000 px Breite der freigestellte Monitor `wwwroot/images/roehrenmonitor.webp`, darunter die gezeichnete Fassung. Retro (Standard) = SVG-Filter `#phosphor` + `boerse/spiel/roehre.css`
  (Bernstein, IBM Plex Mono 500; Grünphosphor mit VGA-Pixelschrift am 28.12.2026 auf Wunsch abgelöst); Zeilen und Vignette zeichnet ein WebGL-Schleier. Den Inhalt wölbt der SVG-Filter `#woelbung`
  passend zur Öffnung im Bild (`BOGEN`, ausgemessen: 8 und 9 Bildpunkte). Nicht stärker wölben: Klicks rechnet der Browser nicht mit um, jetzt sind es in den Ecken rund 10 Punkte.
- Reiter „Depot“: `wwwroot/boerse/spiel/depot.js` (`renderOverview`; wird **vor** `app.js` geladen, seit 27.12.2026): Gesamtwert mit Kurve je Zeitraum, Rechnung
  „So setzt es sich zusammen“, Depot-Karte (Kacheln, Fläche = Wert), Positionen (sortieren, filtern, Fonds als Marke), Fonds. Merkt sich die Auswahl in localStorage `boerse-depot-*`.
- **Reiter „Kaufsätze Bruteforce“** (28.12.2026, hieß bis 29.12.2026 „Live KI Kaufsätze“; es rechnet keine KI; Können `kaufsuche`, seit 30.12.2026 in der Gruppe „Training & KI“): `BoersenKaufsuche.cs` (Dienst, `GET /kaufsuche`, `POST /kaufsuche/aktie`, `/pause`, `/zuruecksetzen`, `/agent`), `BoersenKaufsucheSatz.cs` (Sätze, Profile, Rechnung), `kaufsuche.js`.
  Läuft von selbst; Pausenknopf seit 29.12.2026 (`POST /kaufsuche/pause`, `Ablage.Pausiert`, übersteht Neustarts), Kurse und Anzeige bleiben dabei frisch; unabhängig von „Training & KI“ (keine Rechenplätze, kein `BoersenKaufSatz`). Der **Härtetest** läuft mit (`BoersenKaufsucheHaerte.cs`, seit 29.12.2026): eigener Faden, je Wert zwanzigmal zurück (61 Tage, dann je einen Monat weiter), `HaerteVersuche` je Profil, bis 24 Fäden, jeder Wert alle 20 Stunden neu, gespeichert als `*.haerte.json` neben dem Suchstand; ruht bei Pause. Alle gewählten Aktien (bis zu sechs, `Auswahl`) rechnen **gleichzeitig**, je Aktie fünf Fäden im Website-Prozess (einer je Profil), dazu reihum ein Depotwert, zusammen höchstens 35 (Wunsch vom 29.12.2026). Nach jedem `Stueck` macht die Aktie ihr `Werk.Bild` fertig, solange ihre Fäden stehen; nie in den Stand einer rechnenden Aktie hineinsehen. Alle `RundeSek` kommen Kurse, Auswahl und der nächste Depotwert dran. Die Seite fragt alle drei Sekunden (`TAKT`). Ein Versuch ist seit dem Abend des 29.12.2026 **ein einzelner Kaufsatz mit einem Verkaufssatz** (`SuchProfil.JeSeite` = 1, seit `Fassung` 4, Wunsch; davor drei und drei, der alte Stand liegt als `*.json.fassung3` daneben), 31 Satzarten, fein gestuft (Viertelprozent, 64 Tagesstufen). `SuchMarkt` rechnet weiter bis zu drei je Seite (`Plaetze`), für die bekannten Regeln und alte Agenten; dort gibt es `KaufAb`/`VerkaufAb`: neun Verknüpfungen der drei Sätze (`SuchMarkt.Gilt`: einer, zwei, alle, „Satz n und einer der anderen“, „Satz n oder beide anderen“); verkauft wird immer alles, Verkaufen geht vor. Gezeigt wird je Aktie das beste. Es muss in der Hälfte der Zeiträume kaufen, und beide Sätze müssen gebraucht werden. `Ablage.Fassung` erhöhen, wenn alte Sätze nicht mehr passen. Sagt keine Kurse voraus.
  Gelernt wird aus 10 Jahren ohne die letzten 61 Tage (jede Woche ein Zeitraum von 61 Tagen mit neuem Startgeld, Note = Ertrag minus „immer den **mittleren Anteil aller Lernzeiträume** gehalten“; nie den Anteil des einzelnen Zeitraums nehmen, das schenkte Rücksetzer-Käufen selbst bei gemischten Kursen 2–3 Punkte), geprüft an den letzten 61 Tagen im 4-Stunden-Takt.
  Nach `JeSuche` Sätzen (bei der gewählten Aktie wenige Minuten) fängt jedes Profil ganz von vorn an; `Bester` bleibt über alle Suchen. Gesucht wird **der Reihe nach** (`Lauf`, `SuchProfil.Ablauf`): jede Stelle grob, dann fein, dann beide Sätze zugleich und alle Einstellungen; bringt nichts davon mehr etwas, wird der Optimalbereich (`Umkreis`) vollständig durchgerechnet, dann kommt ein Sprung oder ein neuer Anfang. Kaufsätze kommen nur aus `Kern` des Profils.
  **Selbst-Stopp** (Wunsch): Eine Aktie ist fertig (`Aktie.Fertig`), wenn alle fünf Profile `Schluss` Versuche lang nichts Besseres fanden und die Optimalbereiche durch sind. Sind alle fertig, ruht die Suche und schickt eine Nachricht; „Nochmal suchen“ (`Konto.Nochmal`) startet die gewählten neu. Unabhängig von der Pause des Nutzers.
  **Treffer** (Wunsch): Ist ein Kaufsatz beim Lernen und in den letzten zwei Monaten besser als Halten, schaut die Suche rundherum besonders weit (`Spuer`, `SuchProfil.Weit`, höchstens die halbe Zeit). Er wurde **nach** den zwei Prüfmonaten ausgesucht, sein Plus dort ist deshalb kein Beweis; das muss überall dabeistehen. Gezeigt und je Aktie ausgesucht wird nach `Treffer.Wert` = kleinere Zahl aus Lernen und letzten zwei Monaten (Wunsch: groß steht die Zahl, nach der gesucht wird); ohne Treffer das beste Paket beim Lernen. „Mutig“ hat `Geduld` 2 und sucht doppelt so lange weiter.
  **Nur passende Paare** (01.01.2027, Wunsch, `Fassung` 5, `SuchProfil.Passend`, `Zusammen`): nach einem Rückgang kaufen → bei Erholung oder nach fester Zeit verkaufen; im Anstieg kaufen → verkaufen, wenn er bricht, oder nach fester Zeit; Monatswechsel → feste Zeit oder Gewinnziel. Neue Satzarten in die Listen dort eintragen, sonst passen sie zu nichts. Gilt nicht für die Coin-Analyse und nicht für schon angelegte Agenten (`Gueltig`).
  Gemessen an 59 Aktien, je zehn Zeitpunkte, 80.000 Versuche je Profil, Punkte in den zwei Monaten danach gegen Halten: bisher −0,8 ± 0,5, passende Paare −1,0 ± 0,7, Nachbarwerte mitbewertet −1,1 ± 0,6, beides −1,0 ± 0,6, gewürfelt etwa −0,2. Kein Unterschied gesichert; die Nachbarwerte sind deshalb nicht eingebaut.
  **Nur aus ähnlichen Zeiten lernen** (01.01.2027, Wunsch „stärker auf die letzten zwei Monate eingehen“, `Fassung` 6, `SuchMarkt.Aehnliche`, nur mit `aehnlich: true`, also nicht in der Coin-Analyse): `Fenster` = das Fünftel von `Alle`, vor dem Kursänderung und Schwankung der zwei Monate davor und der Abstand zum 200-Tage-Schnitt am ähnlichsten waren. Gemessen an 59 Aktien × 20 Zeitpunkten, danach gegen Halten: alle Zeiten −0,7 ± 0,6, ähnlichste 40 % −0,9 ± 0,5, ähnlichste 20 % −0,5 ± 0,5, letzte zwei Monate doppelt gewichtet −0,6 ± 0,5, nur sie −0,7 ± 0,5, 40 % und doppelt −0,5 ± 0,5, gewürfelt −0,2. Nichts gesichert. Doppelte Gewichtung verworfen: zeigt +20 für die letzten zwei Monate und hält nicht.
  **Härtetest seit 01.01.2027**: 20 Zeitpunkte im Monatsabstand (T = 0 ist die Suche von vor zwei Monaten, auf der Seite eigens gezeigt), Vergleich mit 20 gewürfelten Paaren je Profil; benachbarte Zeitpunkte überschneiden sich und zählen für die Unsicherheit als einer.
  `SuchProfil.Vorlagen` = zwölf bekannte Handelsregeln (je drei Sätze): Maßstab auf der Seite.
  **Härtetest 29.12.2026, Einzelsätze** (24 Aktien, 8 Zeitpunkte über knapp vier Jahre; Zahlen fest in `kaufsuche.js`, `HAERTE`; nach Änderungen an der Suche neu messen): beim Lernen +3,1; in zwei völlig unbekannten Monaten danach −0,5 ± 0,7, Treffer −0,2 ± 0,5 (in den Prüfmonaten +6,3), gewürfelt −0,3 ± 0,1. Dreierpakete vorher genauso. Buchregeln an rund 1.167 Aktien: keine verlässlich besser.
  **Agent aus einem Paket** (Können `paketagent`, Art `paket`, `BoersenSpielPaket.cs`): entscheidet mit `SuchMarkt.Entscheiden` auf der letzten fertigen Kerze, je Kerze einmal; muss immer dasselbe tun wie `Spielen`. Wird nach einer Auszeit nicht nachgeholt. Zurücksetzen löscht `Profile`, nie Auswahl, Pause oder Agenten.
  **Fonds aus den Paketen** (Können `paketfonds`, `POST /kaufsuche/fonds`, `PaketFondsAsync` in `BoersenSpielPaket.cs`, Wunsch): je verglichener Aktie das beste Satzpaar in `BoersenFondsPapier.Paket`, die Agenten (Art `paket`, mit `FondsId`) starten im selben Schritt, alles oder nichts. Geld gleich verteilt, keine Umschichtung. `HaltenErtrag` ist hier „mit gleich viel Geld gehalten“ wie in der Suche. Nach dem Anhalten kauft `FondsKaufenAsync` ihn über `PaketFondsStartenAsync` neu. „Wie soll er handeln?“, Kaufspanne und Bearbeiten (außer Name) gibt es bei ihm nicht. Karte: `fonds.js` → `kartePaket`.
  Stundenkurse reichen nur rund zwei Jahre zurück, davor sind es Tageskerzen. Je Konto eine Datei in `~/.local/share/blueprinthub/kaufsuche` (`Boerse:KaufsucheOrdner`). Dazu der Kreis „Was du besitzt“.
- **Reiter „Kursbereiche“** (31.12.2026, Können `kursbereiche`, Gruppe „Handeln & Märkte“): `BoersenSpielBereiche.cs` (`GET /bereiche`, `GET /bereiche/kurs`, `POST /bereiche/probe`, `/speichern`, `/loeschen`), `kursbereiche.js`. Bereiche mit Ober- und Untergrenze am Kurs, je Bereich ein Verhalten; Karten in `BoersenStand.Bereiche`, vier Stapel nach Ertrag. Entschieden wird am Tagesschluss, gehandelt zur nächsten Eröffnung. Jede Änderung der Bereiche setzt `Seit` neu. Keine Orders.
- **Reiter „Coin-Analyse“** (30.12.2026, Können `coinanalyse`, Gruppe „Training & KI“): `BoersenCoinAnalyse.cs` (`GET /coinanalyse`, `POST /coinanalyse/starten`, `/abbrechen`), `coinanalyse.js`. Je Münze (höchstens 6, nacheinander, rund 3 s) Schwankung, Rückgang und Muster messen, dazu passende Kauf- und Verkaufsregeln mit `SuchMarkt`/`SuchProfil` aus der Kaufsatz-Suche durchprobieren und die beste an 4 mal 30 Tagen prüfen. Große Zahl = Summe der vier Abstände zum Halten ÷ 4.
  Die letzten 120 Tage sieht die Suche nie (eigener `SuchMarkt`, der davor endet). Ausgesucht wird nach „Timing“ (Ertrag minus gleich viel Geld gehalten), nicht nach dem Abstand zum Halten: Sonst gewänne in fallenden Märkten, wer wenig anlegt. Nullprobe mit gemischten Kursen (7 Münzen × 3): Timing +0,6 ± 2,6. Stand nur im Speicher, letztes Ergebnis im Browser (`boerse-coinanalyse`).
- **Reiter „Tagestraining“** (01.01.2027, Können `tagestraining`, Gruppe „Training & KI“): `BoersenTagestraining.cs` (Dienst, `GET /tagestraining`, `POST /tagestraining/aktien`), `BoersenSpielTagestraining.cs` (ein Schritt im Rechenprogramm, Art `tagestraining`), `tagestraining.js`. Höchstens 6 Werte je Konto, nur Tagestakt.
  Für jeden der letzten 12 Monate lernt es neu aus den 5 Jahren davor und handelt dann in diesem Monat; der Bestand geht weiter (`TagesBestand`, alles im Verhältnis zum letzten Kurs, damit Splits nichts verfälschen; `TrainingSpielen(bestand:)`). Drei Seeds, gezeigt wird der Schnitt. Danach „heute“: gelernt bis zum vorletzten Schluss, entschieden am letzten (`MessPruefAb` unendlich). **Kein zweiter Rechenkern:** Die Suche ist die des Kauftrainings, neue Stellschrauben gelten automatisch.
  Fertige Monate werden nie neu gerechnet (`~/.local/share/blueprinthub/tagestraining`, `Boerse:TagestrainingOrdner`); täglich kommen nur der laufende Monat und „heute“ dazu, ab 00:20 Weltzeit. Ändert sich die Rechnung grundlegend, die Dateien dort wegräumen. Nur Anzeige, keine Orders.
- **Nachrichtenspeicher** (Können `nachrichten`, 29.12.2026): Knopf neben „Einstellungen“, `nachrichten.js`. `BoersenNachrichten.Senden(nutzer, titel, text, art, reiter)` legt eine Nachricht je Konto ab (`~/.local/share/blueprinthub/boersen-nachrichten`, höchstens 200; `GET /nachrichten`, `POST /nachrichten/gelesen`, `/leeren`). Absender: Kaufsätze Bruteforce, Live, Massentest. Die kurzen Meldungen (`toast`) merkt sich nur der Browser.
- Reiterleiste: Gruppen `data-gruppe` oben, ihre Reiter in `[data-teil]` darunter (`index.html`, `app.js` → `reiterZeigen`). Ein neuer Reiter gehört in eine Gruppe.
- Reiter Krypto / Stufe 1–3 / Tops & Flops: Oberfläche `wwwroot/boerse/spiel/markt.js`; Index-Mitglieder in `indizes.json`
  (erzeugt mit `python3 deploy/boerse/indizes_erzeugen.py [ids]` aus Wikipedia, alle paar Monate neu). Server `BoersenMarkt.cs`:
  holt im Hintergrund alle ~2400 Kurse gesammelt (Yahoo spark 1y/1d → Kurs, Tag, 3 Tage, Ø Monat, vor 3/6/9 Monaten; 20 je Anfrage, ~1/s), nur wenn jemand die Reiter in den
  letzten 30 min geöffnet hat, alle 15 min; Krypto-Rangliste von CoinGecko (10 min Zwischenspeicher). API `/markt`, `/tops`, `/krypto`.
  (Gruppe „spiele“, braucht Internet).
- **Wo welcher Text steht** (Reiter „KI-Agent“): **Jede Erklärung genau einmal.** Die Aufteilung:
  *Übersichtstabelle* ganz oben = was man jeder Art mitgibt und was sie selbst entscheidet (das
  Nötige zum Wählen); *Anleitung* `#agentAnleitung` = die Reihenfolge zum Ausprobieren mit
  Startwerten; *Hilfe* `#agentHilfe` = jedes Feld, jeder Satzbaustein, jede Rechnung, einmal und
  vollständig; *Dialog* (`agent.js`) = nur handlungsnaher Text („was gehört in dieses Feld“), **keine
  Erklärung der Verfahren**. `TYPEN[].info` sagt deshalb nur, was zu tun ist, `TYPEN[].kurz` steht auf
  der Karte und im Probelauf. Prüfen lässt sich das mit einem Satzvergleich über `index.html`,
  `agent.js` und `training.js` (normalisierte Sätze ab 45 Zeichen, Mehrfachvorkommen suchen) – zuletzt
  blieb genau ein bewusster Treffer: die Lernteil/Prüfteil-Teilung, die beide Reiter je für sich
  erklären.
- **Die drei Agenten-Arten** (`TYPEN` und `typVon()` in `agent.js`): Im Datenmodell gibt es nur zwei
  Schalter – `art` (`saetze` oder `q`) und `lernen.aktiv`. Für den Nutzer sind das **drei getrennte
  Agenten**, und `typVon()` ist die einzige Stelle, die zwischen beiden Welten übersetzt:
  `q` → **Q-Lerner**, `lernen.aktiv` → **Lern-Agent**, sonst **Satz-Agent**. Jede Stelle, die wissen
  will, womit sie es zu tun hat (Dialog, Tabelle, Probelauf), fragt `typVon()` – **nie selbst `art`
  abfragen**, sonst hat ein Fenster eine andere Meinung über denselben Agenten als das nächste.
  Im Dialog wählt man die Art zuoberst (`#agTypWahl`), danach ist nur noch ihr Block sichtbar
  (`typSetzen()`), und „Antrainieren“ zeigt nur die zwei Rechnungen, die dazu gehören. Das Satzfeld
  gibt es **genau einmal**: `#agSatzBlock` wird per `appendChild` in den Block der aktiven Art
  geschoben, damit nie zwei Fassungen derselben Sätze herumliegen.
- **Einfache Zahlen statt Sätze** (`SATZBAU`, `satzSetzen`, `satzHolen` in `agent.js`): Die beiden
  Lerner brauchen nur zwei, drei Schwellen (Q: Notbremse; Lern: Kaufschwelle, Gewinnziel,
  Verlustgrenze). Die Oberfläche schreibt daraus **ganz normale Sätze ins Textfeld** und liest sie
  von dort auch wieder zurück – kein verstecktes Zweitfeld. `satzSetzen` ersetzt nur die eigenen
  Zeilen und lässt fremde Sätze stehen; `satzHolen` erkennt auch die alte Schreibweise „unter **dem**
  Einstand“. Vor dem Speichern prüft `fehltWas()` in der Sprache der gewählten Art („Trage bei
  ‚Kaufen ab Zuversicht‘ eine Zahl ein“) – sonst meldete der Server nur „Schreibe dem Agenten
  mindestens einen Satz“, und wer einen Lern-Agenten baut, sucht dann ein Satzfeld, das er gar nicht
  braucht.
- **Reiter „KI-Agent“ entfernt (27.12.2026, Wunsch des Nutzers).** Vorschläge, „Laufende Agenten“ und Tagebuch stehen unten im Reiter
  „Eigene Fonds“ (`#agentPanel`, `agent.js`), denn Fonds handeln über Agenten. Übersicht, Anleitung, Hilfe, Probelauf-Formular und „+ Neuer Agent“
  sind weg, ebenso `window.probelaufFuellen`; `setView('agent')` führt zu „Eigene Fonds“. Server und Route `/agent/probelauf` sind unverändert.
  Was unten noch von diesem Reiter steht, beschreibt den Server oder den alten Stand.
- Früherer Reiter **„KI-Agent“** (`wwwroot/boerse/spiel/agent.js`, Server `Services/Boerse/BoersenSpielAgent.cs`,
  Satzübersetzer `Services/Boerse/BoersenAgentSatz.cs`, Probelauf `Services/Boerse/BoersenSpielProbelauf.cs`,
  alle `partial class BoersenSpiel`): handelt EIN Wertpapier nach **Sätzen, die der Nutzer schreibt** –
  kein Sprachmodell, sondern ein fester Wortschatz, der jeden Satz in eine `BoersenAgentRegel` übersetzt
  und ihn in `Klartext` zurückerklärt („So verstehe ich das“, API `/boerse/api/agent/saetze`).
  Ein Satz hat vier Teile: kaufen/verkaufen · woran gemessen wird (`Mass`: `einstand`, `bezug`,
  `letzterkauf`, `tag` = Tagesveränderung, `zeitraum` = Kursdifferenz über einen frei gewählten Zeitraum
  (`Fenster` in Sekunden, 5 min bis 3 Jahre, „in den letzten 3 Tagen um 5 Prozent“),
  `zuversicht` = Wert des Lern-Agenten, `hoch52`, `tief52`, `kurs` = fester Kurs) · über oder unter
  (`Hoch`) · Prozent oder Kurs; beim Verkauf zusätzlich `Anteil` („die Hälfte“), beim Kauf `Einsatz`
  („für 200 Euro“). Höchstens 8 Sätze je Agent. **Verkaufssätze haben Vorrang**, innerhalb einer Seite
  gilt der erste Satz (`AgentSchritt` → `RegelGrund`); der auslösende Satz steht wörtlich im Tagebuch.
  `RefPrice` wird beim Anlegen eingepegelt und nach vollständigem Verkauf neu gesetzt; Teilverkäufe
  lassen die Runde weiterlaufen. `MaxSteps` begrenzt die Nachkäufe wie bisher.
  Betriebsart `ask` (Vorgabe) legt nur einen Vorschlag vor (30 min gültig, `Pending`), `auto` handelt selbst.
  Eigene Buchhaltung: der Agent verkauft nie mehr Stücke, als er selbst gekauft hat; `AgentNachtragen`
  hält sie mit der echten Position in Deckung und bucht Orders nach, die erst zur Börsenöffnung liefen
  (`OpenOrders`). Solange eine eigene Order offen ist oder ein Vorschlag wartet, legt er nichts Neues an.
  Höchstens 10 Agenten, einer je Wertpapier. Alles liegt im JSON-Spielstand (`BoersenStand.Agents`),
  keine Schemaänderung; **alte Agenten ohne Sätze** bekommen beim Laden aus ihren drei alten Prozentfeldern
  drei Sätze (`BoersenAgentSatz.Nachruesten`, aufgerufen in `BoersenSpiel.EintragAsync`/`AlleLadenAsync`).
  API: `/boerse/api/agent` (Felder u. a. `saetze`, `art`, `lernen`, `q`), `/agent/loeschen`,
  `/agent/pegeln`, `/agent/vorschlag`, `/agent/saetze`, `/agent/probelauf`. Läuft im selben Motor wie die Sparpläne (alle 20 s, `AgentenAusfuehrenAsync`).
- **Lern-Agent** (`Services/Boerse/BoersenLernAgent.cs`, Einstellungen `BoersenAgent.Lernen`): bildet aus
  den Kerzen bis zum jetzigen Takt sechs Merkmale (Rendite 1/5/20 Takte, Schwankungsbreite, Lage in der
  60-Takte-Spanne, Abstand zum 20er-Schnitt) und lernt an der eigenen Vergangenheit, wie oft danach das
  Ziel (`Ziel` Prozent innerhalb von `Horizont` Takten) erreicht wurde. Ergebnis ist die **Zuversicht**
  0–100, über die der Nutzer Sätze schreibt. Zwei Verfahren: `regression` (logistische Regression mit
  Gradientenabstieg, Gewichte sind ablesbar) und `nachbarn` (k-nächste genormte Lagen).
  **Rollendes Lernen ohne Blick in die Zukunft:** Das Lernfenster endet `Horizont` Takte vor dem
  Entscheidungstakt, es werden nur Proben mit damals schon bekanntem Ausgang gelernt. Live wird auf
  Tageskerzen gelernt (`BoersenKurse.TageskerzenAsync`, stündlich neu, Modelle im statischen
  `LernModelle`-Speicher, NIE im Spielstand); im Probelauf alle `NeuAlle` Takte neu.
  Der Probelauf stellt der Trefferquote der Signale die **Grundrate** gegenüber und nennt die Spanne,
  in der die Zuversicht lag – ohne diese Gegenrechnung ist die Trefferquote wertlos.
- **Q-Lerner** (`Services/Boerse/BoersenQAgent.cs`, Einstellungen `BoersenAgent.Q`, aktiv bei
  `BoersenAgent.Art == "q"`): eigene Agenten-Art – tabellarisches Q-Learning statt Vorhersage. Die Lage
  wird in 360 Klassen eingeteilt (Trend 5 × Schwankung 3 × Lage in der Spanne 3 × hält/hält nicht ×
  Gewinnklasse 4); zu jeder Lage drei Q-Werte für halten/kaufen/verkaufen. Gelernt wird durch
  Durchspielen des Lernfensters (ε-greedy von 0,35 auf 0,03, α 0,1, γ 0,95), **Belohnung ist die
  Wertänderung des Depots abzüglich der Gebühren des Spielstands** – dadurch lernt er Handelskosten von
  selbst. Das Lernfenster endet beim Takt vor der Entscheidung; im Probelauf wird mit `weiter:` nach-
  statt neugelernt (höchstens 60 Durchgänge je Lauf, sonst zu langsam – ein voller Durchgang ≈ 350 ms).
  Kennt er eine Lage nicht (`Besuche == 0`), hält er. Im Q-Betrieb wirken von den Sätzen nur die
  **Verkaufssätze als Notbremse** (`AgentSchritt` prüft sie zuerst), Kaufsätze ruhen; Einsatz je Stufe
  und `MaxSteps` gelten weiter. Tagebuch und Vorschläge nennen die erkannte Lage und die drei Q-Werte.
  Die Tabellen liegen im statischen `QModelle`-Speicher, nie im Spielstand.
- **Einsatz eines Kaufsatzes** (`AgentEinsatz` in `BoersenSpielAgent.cs`, von Motor und Probelauf
  genutzt): fester Betrag (`BoersenAgentRegel.Einsatz`, „für 200 Euro kaufen“), Anteil des eigenen
  Bestands (`EinsatzAnteil`, 1–500 %, „nachkaufen von 50 Prozent des Bestands“, bewertet mit
  `HeldQty * Kurs`) oder sonst `BoersenAgent.Amount`. Ohne Bestand greift immer `Amount`, sonst käme
  die erste Stufe nie zustande.
- **Q-Profile** (`QPROFILE` in `agent.js`): vier fertige Einstellungen, auf echten SOL-USD-Kursen
  seit 2021 durchgerechnet (Rechenstand war ein eigenes Konsolenprogramm, das `BoersenQAgent`
  einbindet und die Probelauf-Schleife nachspielt; 34 rollende Halbjahre im Tagestakt, 23 Fenster
  im Stundentakt). Ergebnis in Kürze: Der Q-Lerner **senkt das Risiko, statt den Ertrag zu steigern**
  – Rückschlag 13–19 % statt 78 % beim Halten, aber die großen Haussen nimmt er nicht mit. Im
  **Stundentakt verliert fast jede Einstellung**, weil die Gebühr je Handel den Vorteil auffrisst.
  Werden die Profile geändert, die Zahlen im Text mit ändern – sie stehen auch in der
  Einstellungs-Übersicht in `index.html`.
- **Automatik im Kauftraining** (`Services/Boerse/BoersenSpielAutomatik.cs`,
  `POST /boerse/api/agent/automatik`, Können `automatik`, seit 25.12.2026): probiert die
  Stellschrauben einmal durch und rechnet dann mit der besten ein gewöhnliches Kauftraining.
  **Raster:** Notbremse 8/15/25/40 × Verkaufsanteil 100/60/30 × Pause keine/aus den Kursen ×
  Kauffreude 0/15/30/50 = 96 Einstellungen (48, wenn die Analyse keine Pause vorschlägt).
  **Nicht gesucht** werden Zeitraum, Takt, Startguthaben und Einsatz – das ist Absicht und steht
  auch so in der Oberfläche: Beim Suchen käme immer dasselbe heraus, nämlich der Zeitraum mit dem
  besten Kursverlauf und der volle Einsatz. Das Gedächtnis steht ebenfalls nicht im Raster; jede
  Rasterzeile läuft mit zwei festen Gedächtnissen (dem mittleren und dem aus den Kursen
  abgeleiteten), das bessere zählt, und das richtige Gedächtnis sucht am Ende das gewöhnliche
  Training. Kosten: ~192 `TrainingSpielen`-Läufe auf dem Lernteil, parallel über `MischLast.Kerne`,
  plus ein volles Training. **Der Prüfteil bleibt ehrlich**, weil das Raster ihn nie anfasst – er
  wird genau einmal berührt, vom abschließenden `TrainingAsync`. Die Rückgabe ist
  `{ art, automatik{versuche, gewaehlt, liste, hinweise, …}, training }`; `training` ist ein
  unverändertes Kauftraining-Ergebnis, das die Oberfläche durch `zeigen()` schickt. Nur für ein
  einzelnes Papier.
- **Automatik für den Korb** (`KorbAutomatikAsync` in derselben Datei,
  `POST /boerse/api/agent/korbautomatik`, seit 25.12.2026): dasselbe Raster, nur dass in jeder Zeile
  zusätzlich die **vier Umschichtungen** gegeneinander antreten und die beste zählt. Am Ende läuft
  ein gewöhnliches `KorbTrainingAsync` mit der Siegereinstellung und allen Gedächtnissen.

  **Warum das bezahlbar ist:** Das Teure am Korb sind die Q-Tabellen, und die hängen von **keiner**
  Stellschraube ab – nur von Papier und Gedächtnis. Deshalb lernt `KorbLernen` sie **einmal**
  (`KorbGrundlage.Tabellen` ist ein `ConcurrentDictionary` mit `Lazy`), und jede Rasterzeile ist
  danach nur noch Durchspielen. Zusätzlich läuft das Raster mit **zwei** Gedächtnissen je Papier
  statt mit allen: dafür gibt es `TrainingKandidaten(…, knapp: true)`, durchgereicht von
  `KorbLernen(…, knapp)` und `KorbWaehlen(…, knapp)`.

  **Das Raster dünnt mit der Korbgröße aus**, weil jede Zeile alle Papiere durchrechnet: ab 3
  Papieren nur noch Kauffreude 0/30, ab 5 zusätzlich Verkaufsanteil 100/60. Notbremse und Pause
  bleiben immer vollständig. So bleibt die Rechenzeit ungefähr die eines einzelnen Papiers – ohne
  das liefe der Knopfdruck bei sechs Papieren in die Zeitüberschreitung statt in ein Ergebnis. Die
  Oberfläche sagt im Ergebnis, dass und wie ausgedünnt wurde.

  Oberfläche: derselbe Knopf in `training.js` (`#trAuto`), der beim Korb nur anders beschriftet ist;
  das Ergebnis geht durch `korbZeigen()` statt `zeigen()`, und in der Tafel steht in der letzten
  Spalte die **Umschichtung** statt des Gedächtnisses (`automatik.korb` sagt, welche Form es ist).
- **Kauffreude** (`BoersenAgent.KaufFreude`, 0–100, Vorgabe 0; wirkt in `BoersenQAgent.Beste`, seit
  25.12.2026): ein Daumen auf der Waagschale von „kaufen“. Hintergrund: Der Lerner rechnet die
  Gebühr mit; in feinen Takten oder bei kleinen Stufen kostet ein Hin und Zurück mehr, als der Kurs
  in mehreren Takten zurücklegt – dann lernt er, gar nicht zu handeln, und der ganze Abschnitt
  bleibt ohne einen einzigen Handel. 0 ändert nichts. 100 heißt „kaufen, solange er nicht verkaufen
  will“. Dazwischen zählt, wie knapp „kaufen“ hinter dem Sieger liegt, **gemessen in Anteilen der
  Spanne dieser Lage** (bester minus schlechtester Q-Wert) – dadurch bedeutet dieselbe Zahl bei
  jedem Papier und Takt dasselbe. **Verkaufen behält Vorrang**, auch bei 100. Durchgereicht als
  optionaler Parameter in `Entscheiden` und `Handlung` (beide über `Zug`/`Einstieg`); gesetzt aus
  `TrainingSpielen`/`BoersenKorbLauf` (Rumpffeld `kauffreude`), aus dem Agenten (`a.KaufFreude`, im
  Spielstand, über `/boerse/api/agent`) und im Probelauf. Der Mischer-Lerner lässt sie bei 0 – er
  sucht andere Dinge. Oberfläche: Feld 10 im Kauftraining, im Verlauf mit angezeigt und in der
  CSV mit ausgegeben; „Übernehmen“ und „Probelauf“ geben sie mit, sonst handelte der echte Agent
  anders als das Training, das ihn empfohlen hat. **Ehrlich bleiben:** keine bessere Einsicht,
  sondern eine Übersteuerung – das steht auch in der Oberfläche neben dem Feld.
- **Nachkaufen in Stufen** (`BoersenQAgent.Zug`/`Einstieg`, seit 25.12.2026): Der Q-Lerner lernt in
  `Lernen` in einer Welt mit **genau einer Position** – ganz drin oder ganz draußen. „Kaufen,
  während ich schon halte“ ist dort nie geübt; dieser Eintrag der Tabelle wird nur von zufälligen
  Neugier-Zügen gestreift, bei denen gar nichts passiert, und liegt am Ende etwa gleichauf mit
  „halten“. Welcher gewinnt, entschied damit Rauschen – **in der Praxis wurde ein Papier einmal
  gekauft (eine Stufe = ein Viertel des Geldes) und danach nur noch verkauft**, genau wie es ein
  Nutzer am 25.12.2026 in der Kurve sah. Deshalb fragt die Entscheidung fürs Kaufen **immer** die
  Lage „kein Bestand“ (`Einstieg`) – die ist gut gelernt –, und zwar auch dann, wenn schon etwas
  im Depot liegt. Verkaufen hat Vorrang: Sagt die wirkliche Lage „verkaufen“, wird nicht
  nachgekauft. Die Stufen sind damit ausdrücklich eine Regel **über** dem Lerner, wie Notbremse und
  Pause: Er sagt *ob*, die Stufen sagen *wie viel*.

  **Eine Stelle, nicht zwei.** Bis zum 25.12.2026 gab es dafür eine zweite öffentliche Frage
  (`WillRein`), die jeder Läufer neben `Entscheiden` stellen und selbst mit „hält“ und „will nicht
  verkaufen“ verknüpfen musste – leicht zu vergessen und an jeder Stelle anders geschrieben.
  Jetzt steckt die Regel in `Zug`, das hinter `Entscheiden` **und** `Handlung` sitzt: `Aktion == 1`
  heißt „kaufen oder nachkaufen“. `WillRein` und der Parameter `qWillRein` in `AgentSchritt` sind
  deshalb weg; der Motor, der Probelauf, das Kauftraining, der Korb und der Mischer-Lerner
  fragen alle nur noch einmal. Im Tagebuch des Agenten steht weiterhin „nachkaufen, Stufe x von y“,
  wenn er schon hält – unterschieden wird dort nur noch der Text, nicht mehr die Entscheidung.
  Ausgenommen bleibt die **Sperre der Rotation** – sie ist gegen Hin und Her gebaut und bleibt
  auch fürs Nachkaufen zu.
- **Verkaufsanteil** (`BoersenAgent.VerkaufAnteil`, 1–100, Vorgabe 100): gilt, wenn der Satz selbst
  keinen Anteil nennt – und für den Q-Lerner, der ohne Sätze entscheidet. Ein Satz mit eigenem
  Anteil (`Regel.Anteil < 100`) hat Vorrang. **Wichtig:** Nach jedem Verkauf, der weniger als
  `RundenRest` (5 %) übrig lässt, gilt die Runde als beendet (`Steps = 0`, neu eingepegelt), auch
  wenn noch Stücke liegen – sonst bliebe ein Agent mit „99 Prozent verkaufen“ mit gezogenen Stufen
  für immer stehen. Dieselbe Regel in `BoersenSpielProbelauf` und `BoersenSpielTraining`.
  **Die Stufen folgen dem Bestand** (25.12.2026): Bleibt nach einem Teilverkauf mehr liegen, wird
  `Steps` anteilig verkleinert (halber Bestand → halbe Stufen, abgerundet). Vorher blieben die
  Stufen stehen, und ein Papier, das einmal alle gezogen und danach einen Teil verkauft hatte,
  konnte bis zum Ende der Runde **nie wieder nachkaufen** – sein Handel endete mitten im Zeitraum,
  im Korb blieb sein Geld außerdem liegen, wo es gerade war. Gilt an allen sechs Stellen, die
  Stufen führen: echter Agent (`AgentVerkaufBuchen`), `BoersenSpielProbelauf`,
  `BoersenSpielTraining`, `BoersenSpielMischer`, `BoersenSpielAntrainieren`, `BoersenKorbLauf`. Die
  5-Prozent-Regel bleibt daneben bestehen: Sie beendet die **Runde** (Pause, neuer Bezugskurs), die
  anteiligen Stufen betreffen nur das Nachkaufen.
- **Satzbaukasten** (`agent.js`, `baukasten`/`bauSatz`): Pflichtfelder je Maß, daraus wird der Satz
  erzeugt, den `BoersenAgentSatz.Lesen` sicher versteht – damit niemand den Wortschatz auswendig lernen
  muss. Dazu der Abschnitt „Alle Einstellungen im Überblick“ im Reiter (`index.html`, `#agentHilfe`):
  eine Tabelle je Agent mit jeder Einstellung und ihrer Wirkung. **Bei Änderungen an Einstellungen
  dort nachziehen.**
- **Takt / Aktualisierungsrate** (`Services/Boerse/BoersenTakt.cs`): **eine** Stelle für Probelauf,
  Kauftraining und Antrainieren. `BoersenTakt.Lesen` kennt die festen Abstände des Kursdienstes
  (5m, 15m, 60m, 1d, 1wk, 1mo) **und eigene Zahlen**: `"4h"` = alle vier Stunden (1–72), `"3d"` = alle
  drei Börsentage (1–90). Solche Takte baut `BoersenTakt.Buendeln` aus mehreren Kerzen zusammen
  (Eröffnung der ersten, Schluss der letzten, Hoch/Tief aus allen) – **vom Ende her gezählt**, damit das
  jüngste Bündel vollständig ist und das angebrochene am Anfang wegfällt. `Info` liefert `Intervall`
  (was beim Kursdienst geholt wird), `Buendel`, `KalenderSek` (für den Vorlauf der Lerner),
  `MaxTageZurueck`, `MaxLernen` und `Tagesliste` (welche Kandidatenliste passt); `Fein` heißt „feiner
  als ein Börsentag“ und entscheidet über Uhrzeiten in der Anzeige und über die Gebührenwarnung.
  Gebündelt werden **Kerzen, nicht Kalenderzeit** – bei Aktien ist „alle 4 Stunden“ deshalb knapp
  zweimal am Tag. Oberfläche: `taktFeld`/`taktWert`/`taktVerdrahten`/`taktSetzen` in `agent.js`
  (Auswahlfeld plus Zahlenfeld für die eigene Zahl), Chips in `training.js`.
  **Reichweite** (wie weit der Kursdienst im jeweiligen Takt zurückreicht) steht an zwei Stellen und
  muss zusammen geändert werden: `MaxTageZurueck` in `BoersenTakt.cs` (55 / 700 / unbegrenzt) und
  `taktReichweite()` in `agent.js`. Die Oberfläche rechnet damit **alles** aus: den Zusatz in der
  Takt-Auswahl („– nur die letzten rund 55 Tage“, `reichweiteText`), das Ausgrauen der
  Zeitraum-Knöpfe und die Hinweiszeile `#pbZeitraumInfo` darunter. **Zeitraum-Knöpfe setzen keinen
  Takt mehr** (`ZEITRAEUME` ohne vierten Eintrag): Takt und Zeitraum sind zwei Fragen, und solange
  beide in einem Knopf steckten, gab es für Takte ohne Knopf (etwa „alle 15 Minuten“) keinen Weg.
  Reicht ein angeklickter Zeitraum weiter zurück als der Takt, wird der Takt mitgestellt (60m bzw.
  1d) statt den Nutzer in die Fehlermeldung des Servers laufen zu lassen; dieselbe Vorprüfung sitzt
  vor „Antrainieren“.
- **Rechenlast der Mischer** (`MischLast` in `BoersenSpielMischer.cs`): **eine Stelle für alle drei.**
  `Kerne` = **16** (nicht alle 192!), dazu je Mischer ein Budget je Kern, aus dem sich das Raster
  ergibt. Eingemessen, nicht hergeleitet. Warum 16: dieselbe Arbeitsmenge auf 4/16/64/192 Kernen
  gemessen – Satz-Mischer 4,8/1,7/0,53/0,27 s, Q-Mischer 1,3/0,60/0,32/0,21 s, **Lern-Mischer
  6,6/5,3/3,2/4,1 s** (auf allen Kernen also wieder langsamer als auf einem Drittel). Die Lerner
  legen beim Lernen unablässig winzige Felder an; das Aufräumen dieses Speichers ist eine gemeinsame
  Engstelle, die kein Kern mehr beschleunigt. 16 Kerne kosten bei den Lernern deshalb fast nichts und
  lassen Website und lokale Modelle in Ruhe. Gemessene Laufzeiten mit den eingestellten Budgets:
  Satz 0,4–1,9 s (46 700 bis 2,9 Mio Pläne), Q 0,7–2,9 s (11 520 bis 34 560), Lern 1,0–5,9 s
  (46 080 bis 1,47 Mio). **Bei Änderungen an den Rastern hier nachmessen**, sonst wartet der Nutzer
  minutenlang.
- **Satz-Mischer** (`Services/Boerse/BoersenSpielMischer.cs`, Betriebsart `mix` von „Antrainieren“):
  mischt **alles** kreuzweise durch, was ein Satz-Agent hat – Gewinnziel, Verlustgrenze (auch „aus“),
  Nachkauf-Abstand, Messlatte (letzter Kauf **oder** Bezugskurs), Nachkauf-Einsatz (fest **oder**
  Anteil des Bestands), Schnellverkauf nach einem Anstieg im Zeitraum, Stufenzahl und Verkaufsanteil.
  Vier Raster (`sehr fein` ≈ 2,9 Mio Pläne, `fein` ≈ 726 000, `mittel` ≈ 46 700, `grob` ≈ 3 800);
  genommen wird das feinste, dessen Aufwand (`Pläne × Takte × 2`) in das Budget passt
  (`MischLast`, siehe oben). Die Pläne stehen nie alle im Speicher: `MischRaster.Plan(i)` rechnet den Plan aus seiner
  laufenden Nummer aus (Stellenwertsystem), gespeichert wird nur `MischPunkt` je Plan, und statt zu
  sortieren wird in drei linearen Durchgängen ausgewählt (plus eine Top-100-Liste mit Untergrenze).
  **Gegen das Einbilden:** zusätzlich zum Prüfteil wird der Lernteil gedrittelt und jeder Plan in
  jedem Drittel einzeln gemessen; **empfohlen wird der mit dem besten schlechtesten Drittel**, nicht
  der mit dem größten Ertrag. Dazu die Gemeinsamkeiten der 100 besten Pläne („84 von 100“) und der
  höchste gleichzeitig eingesetzte Betrag (`MaxImMarkt`), weil Pläne mit mehr Stufen mehr Geld
  einsetzen. `MischSaetze` erzeugt die fertigen Sätze; **jede erzeugte Satzform ist gegen
  `BoersenAgentSatz.Lesen` gegengeprüft** (25 Sätze, Zeitraum-Wortlaut ausgeschrieben: „den letzten
  24 Stunden“ statt „dem letzten Tag“). Gemessen: 2,9 Mio Pläne auf 190 Kernen in 0,7 s (2 Jahre
  Tagestakt) bis 4,0 s (2 Jahre Stundentakt).
- **„Auto-Sätze“ heißt seit 27.12.2026 „Auf Zeitspanne prüfen“** (Datei, Reiter-Kennung und Können weiter `autosaetze`). Nimmt bis zu 20 Aktien:
  Ein Paket läuft Aktie für Aktie durch dieselbe Route und zeigt eine Tabelle mit Durchschnitt. Knöpfe in den Verläufen von Kauf- und Tiefentraining,
  Live und auf der Fondskarte rufen `window.zeitspannePruefen({ papiere, takt, von, bis, jahre })` (früher `autoSaetzeFuellen`).
  Übernommen werden Aktien, Takt und Zeitraum, nicht die gefundene Trainingseinstellung.
- **Reiter „Auto-Sätze“** (`wwwroot/boerse/spiel/autosaetze.js`, Reiter `autosaetze`, seit
  25.12.2026): der Satz-Mischer als **eigener Reiter**. Vorher steckte er als Knopf im
  Antrainieren-Kasten *innerhalb* des Agenten-Dialogs – man musste erst einen Agenten anlegen, um
  Sätze für ihn zu suchen. Eigenes Formular (Wertpapier, Zeitraum, Takt, Einsatz je Stufe,
  Schrittweite), ruft dieselbe Route `/boerse/api/agent/antrainieren` mit `art: "mix"`. Stufenzahl
  und Verkaufsanteil werden **nicht** abgefragt: Die sucht der Mischer selbst. Ergebnis: die drei
  Vorlagen mit ausgeschriebenen Sätzen, „was die hundert besten gemeinsam haben“, die zwölf besten
  Pläne, dazu je Vorlage „Als Agenten anlegen“ (POST `/boerse/api/agent`, `art: "saetze"`,
  `mode: "ask"`) und „Im Probelauf nachrechnen“ (`window.probelaufFuellen` aus `agent.js`).
  Sichtbar nur mit `kann('autosaetze')`. **Wählbare Schrittweite** (neu): `raster` im Rumpf
  („grob“ / „mittel“ / „fein“ / „sehr fein“, leer = selbst wählen). Gröber als die selbstgewählte
  geht immer, feiner nur bis zum **Achtfachen** des Budgets – sonst wartet der Nutzer Minuten. Das
  Ergebnis nennt in `raster`, was wirklich gerechnet wurde, und in `rasterListe` alle Stufen mit
  ihrer Planzahl.
- **Wenn gar nicht gehandelt wurde** (25.12.2026, `BoersenSpielKorb` und `BoersenSpielTraining`):
  Der verwirrendste Fall ist ein Lernteil mit **null Handel** – dann steht bei allen Einstellungen
  bzw. allen vier Umschichtungen dasselbe Ergebnis (das unangetastete Startguthaben, „+0,0 %“), und
  „gewählt“ ist die erste nur, weil bei Gleichstand die erste gewinnt. Früher las sich das wie ein
  Ergebnis mit Sieger, und beim Korb wurde sogar gefolgert, das Umschichten habe nichts gebracht.
  Jetzt sagt die Warnung es beim Namen und nennt den Grund mit Zahlen aus der Kurs-Analyse
  (`KostenInTakten`, `EinsatzMindestens`): Ein Hin und Zurück kostet bei dem Einsatz je Stufe so
  viel, wie der Kurs erst in N gewöhnlichen Takten zurücklegt – gröberer Takt oder mehr Geld je
  Stufe. Die Folgerungen „im Markt unter 25 %“ und „Jedem sein Topf hat gewonnen“ werden in diesem
  Fall unterdrückt. In der Oberfläche setzt `abschnitt()` in `training.js` zusätzlich einen roten
  Satz über die Karten.
- **Mischer der beiden Lerner** (`Services/Boerse/BoersenSpielMischerLerner.cs`, Betriebsarten
  `qmix` und `lernmix`): dasselbe für Q-Lerner und Lern-Agenten. **Der Trick, der das bezahlbar
  macht:** Was ein Lerner lernt, hängt nur an den Kursen und an seinen eigenen Einstellungen – nicht
  daran, mit wie vielen Stufen oder welchem Verkaufsanteil man das Gelernte danach benutzt. Deshalb
  zweigeteilt: **Lernpfad** (teuer, einmal je Einstellung) und **Nutzung** (fast umsonst, viele je
  Pfad).
  `qmix`: `QPfadSpielen` lernt einmal je Pfad und lässt **alle 120 Nutzungen** (Stufen ×
  Verkaufsanteil × Notbremse) im Gleichschritt durch die Takte laufen – je Takt eine Entscheidung je
  Nutzung, weil deren Bestand ein anderer ist. 288 Pfade (Lernfenster × Durchgänge × NeuAlle) ×
  120 = 34 560 Pläne, vier Rasterstufen (288/96/42/8 Pfade), gemessen 0,8–2,3 s.
  `lernmix`: `ZuversichtReihe` erzeugt je Pfad **eine Zahl pro Takt**; darauf laufen 2880 Nutzungen
  (Kaufschwelle × Gewinnziel × Verlustgrenze × Stufen × Verkaufsanteil) über das normale
  `MischSpielen` mit `signal`-Parameter. Bis 512 Pfade × 2880 = 1,47 Mio Pläne; **fünf**
  Rasterstufen (512/256/108/32/16 Pfade), weil ein Pfad je nach Verfahren und Fenster von
  Millisekunden bis Sekunden kostet und das Budget sonst ungenutzt bliebe – die Nutzungen bleiben auf
  jeder Stufe vollständig, sie sind billig, gespart wird an den Pfaden. Gemessen 1,0–5,9 s. Die Reihen werden aufgehoben (bis 20 Mio Werte), sonst müssten die drei Vorlagen am
  Ende neu lernen – das war der teuerste Einzelposten. Pfade laufen **teuerste zuerst**, sonst
  wartet das Ende allein auf den langsamsten.
  **Zwei Beschleunigungen im Unterbau, beide verhaltensgleich:** `BoersenQAgent.Grundlagen` rechnet
  den kursabhängigen Teil der Lage **einmal je Kursreihe** vor statt bei jedem Lernschritt zweimal
  (10× schneller, gemessen bei gleichem Ergebnis: gleiche Schritte, gleiche Lagen; `Lernen`,
  `Entscheiden` und `TrainingSpielen` nehmen sie als optionalen Parameter `grund`, `Handlung` ist
  die feldfreie Kurzform für Massenrechnungen). `BoersenLernAgent.Lernen(..., schnell: true)` lässt
  die Treffgenauigkeit im eigenen Lernfenster weg – reine Anzeige, aber bei „ähnlichste Lagen“ das
  Vielfache des Lernens selbst (bis 52× schneller).
- **Antrainieren** (`Services/Boerse/BoersenSpielAntrainieren.cs`, Route
  `/boerse/api/agent/antrainieren`, Oberfläche im Agenten-Dialog `#agTrainBox` in `agent.js`):
  rechnet **Vorschläge für die Felder** und ändert nichts. Sechs Betriebsarten – drei Mischer, die
  ganze **Vorlagen** liefern (Einstellungen **und** Stufen **und** Verkaufsanteil **und** Sätze, dazu
  „Im Probelauf nachrechnen“), und drei schnelle Teilrechnungen:
  `mix` (der Satz-Mischer oben), `qmix`, `lernmix`,
  `saetze` (560 Kombinationen aus Gewinnziel × Nachkauf-Abstand × Verlustgrenze, gespielt von
  `SatzSpielen` – eine eigene schlanke Schleife ohne Parser, inhaltlich die drei Standardsätze;
  liefert „bestes Ergebnis“ und „ruhigste unter den guten“ als fertige Sätze),
  `q` (die Kandidaten des Kauftrainings über `TrainingSpielen`) und
  `lernen` (96 Einstellungen; bewertet wird der **Vorsprung der Trefferquote vor der Grundrate** auf
  dem Prüfteil, höchstens 400 Stichproben, weil „ähnlichste Lagen“ je Schätzung das ganze
  Lernfenster durchläuft; liefert auch die Zuversichts-Schwelle als Satz).
  Überall dieselbe Teilung in zwei Drittel Lernteil und ein Drittel Prüfteil wie beim
  Kauftraining.
- **Bestand nach Risiko** (seit 26.12.2026, Können `risiko`; im Reiter Kauftraining die
  voreingestellte Auswahl): bestimmt **wie viel** gehalten wird, nicht wann gekauft wird.
  `BoersenRisiko.cs` = Rechenkern (Schwankung, Ziel, Auftrag, Durchspielen), `BoersenSpielRisiko.cs` =
  `POST /boerse/api/agent/risiko` (`RisikoAsync`, ändert nichts) und `RisikoSchritt` für den laufenden
  Agenten, `risiko.js` = Umschalter `#rkKopf` und Formular `#rkFlaeche`; Klasse `risiko-an` an
  `#v-training` blendet das alte Training aus. Agenten haben `Art = "risiko"` mit `Topf`, `MaxEinbruch`,
  `SollAnteil`, `RisikoRuheBis` (`BoersenStand.cs`); `Amount` und `VerkaufAnteil` setzt bei ihnen
  `RisikoSchritt` vor jeder Order. Kein Nachholen nach Ausfällen, denn das Ziel hängt nur an jetzt.
  **`BoersenRisiko.Faktor` nicht nach Gefühl ändern:** Er ist geeicht
  (`benchmarks/07-zielbestand`, Aufruf `-- risiko`); `-- agent <datei>` spielt den Agenten durch.
- **Warteschlange** (`warteschlange.js`) für Kauftraining und Tiefentraining: nur im Browser-Tab, je Training eine
  eigene; Einträge in `sessionStorage`, ganze Ergebnisse nur im Arbeitsspeicher. Beide Trainings bauen ihre Anfrage in
  `anfrage()`, damit Knopf und Schlange dasselbe schicken.
- **Assistent** im Börsenspiel (`Services/Boerse/BoersenAssistent.cs`, `assistent.js`, Können `assistent`, Route `/assistent`): Chat, der das Spiel erklärt, Aufträge
  zusammenstellt und Ergebnisse zusammenfasst. Das eigene Sprachmodell füllt nur ein festes Formular aus (`Schema` → `AiParameter.JsonSchema`), ausgeführt wird im Browser,
  und zwar nur, was in `SCHRITTE` steht. **Absicht des Nutzers: Es darf sich nicht selbst umprogrammieren.** Kein Schritt führt Code aus, ändert Einstellungen oder bewegt Geld.
  Neue Schritte in `Schema`, `Wissen` und `SCHRITTE` zugleich eintragen. **Ändert sich ein Reiter, Takt, Raster oder eine Rechenregel, gehört das auch in `Wissen`.**
  **Alle Knöpfe** mit Ort und Beschreibung stehen in `BoersenKnoepfe.cs`: Wer einen Knopf hinzufügt, umbenennt oder entfernt, ändert dort die Zeile. Alle Namen gehen immer mit,
  Beschreibungen nur passend zur Frage (`Passend`), weil das Modell nur rund 200 Tokens je Sekunde liest.
  **Je Konto** (`BoersenAssistentKonto.cs`, Route `/assistent/konto`): Gespräch, Vorlieben (Schritte `merken`/`vergessen`) und Einstellungen („⚙ Anpassen“) liegen je Konto in
  `~/.local/share/blueprinthub/boersen-assistent/<Prüfsumme des Namens>.json` und verschwinden mit dem Konto. Die **Ursprungsfassung** ist `Vorlage` in `BoersenAssistent.cs`, für alle gleich;
  gespeichert werden nur Abweichungen. Grenzen und Takte in `[[…]]` und im `Schema` kommen aus dem Programm. Schritte mit `sofort` (Kurs, Analyse, Ergebnisse, Merken) laufen ohne Klick und auch neben einem Auftrag.
  Der Auftrag liegt in `localStorage` (`bh-assistent-auftrag-<Konto>`) und geht nach dem Neuladen weiter. Zahlen rechnet `kurzfassung()` aus, das Modell formuliert nur.
  Kaufsätze Bruteforce (seit 29.12.2026): Schritt `kaufsuche` (ersetzt die Auswahl, hebt eine Pause auf), `pausieren`/`fortsetzen`/`ergebnisse`/`oeffnen` mit `was` = `kaufsuche`. Zurücksetzen und Agent anlegen kann er absichtlich nicht. Den Härtetest liest er aus `haerte` in der Antwort, das Urteil dazu aus `window.kaufHaerte`.
  Modell: das Standardmodell, anders über `Boersenassistent:Modell`. Bei einem Trainingslauf auf der Grafikkarte antwortet der Chat nicht.
- **Vollbild** im Börsenspiel (`vollbild.js`, Knopf `#btnVollbild`): echtes Vollbild des Rahmens; wo der Browser es nicht
  kann (iPhone), legt sich der Rahmen über die ganze Webseite. Klasse `vollbild` an `<html>` hebt die Breitengrenze auf.
- **Tiefentraining** (Können `tiefkauf`, Ansicht `#v-tief`, Schalter „Gründlich“ im Kauftraining): **dieselbe Rechnung wie das Kauftraining, nur gründlicher** – kein
  eigener Rechenkern (der alte, `BoersenTrainer2.cs`, ist gelöscht). Seite: `tief.js` lädt `index.html?tief=1` in einen
  Rahmen, also dasselbe Formular samt Vorlagen; Abweichungen stehen bei `TIEF` in `app.js`/`training.js`. Neue
  Stellschrauben des Kauftrainings gibt es damit automatisch auch hier.
  **Laufzeit der Rechenprogramme:** Microsofts .NET aus `~/.local/share/blueprinthub/dotnet/aktuell` (`deploy/boerse/dotnet_holen.sh`, läuft beim Deploy mit), weil die Ubuntu-Fassung
  mit „Internal CLR error“ abstürzte. Stürzt ein Rechenprogramm ab (Code 134/139), fängt `BoersenTief.Starten` bis zu zweimal neu an, ohne schon Gemeldetes doppelt zu zählen.
  Server: `BoersenTief.cs` startet die App ein zweites Mal als Rechenprogramm (`--tiefentraining`, `taskset` + `nice`)
  auf CPU 2 (`/sys/devices/system/node/node1`), dadurch liegt auch der **Arbeitsspeicher auf Knoten 2** und seine
  Speicherbereinigung hält die Website nicht an. Höchstens zwei zugleich, weitere warten. `BoersenTief.Wahl(kauf, tief)`
  wählt überall die längere Werteliste. 200 statt 45 Kursbilder (`BoersenGrenzen.Fein`, 1600 statt 360 Lagen); `Fein` muss
  an jedem gespeicherten Modell mitwandern, sonst passt die Tabelle nicht zu den Kursbildern.
- **Rechenlänge** (Können `runden`, Feld `#trRunden`): Runden nach dem ersten Schlagen des Haltens. Vorgabe Kauf 40
  (800 war im Prüfteil von 40 Aktien 4,3 Punkte schlechter), Tief 3000 (rund 4 min, 12 GB Speicher). Nach Runden statt
  Minuten, damit derselbe Seed dasselbe ergibt. `BoersenWahl.Auffuellen` hält immer zehn Ausgangspunkte.
- **Massentest** (`BoersenMassentest.cs`, `massentest.js`, Können `massentest`, Routen `/massentest/*`, 27.12.2026): Durchlauf 0 = Kauf- und Tiefentraining je Aktie, danach je Durchlauf
  3 bis 16 Versuche rund um die beste Einstellung, dann eine Prüfung. Nach jedem zweiten und nach dem letzten rechnet die KI mit (`KiTeil`, `BoersenKi`), mit eigener Wertung.
  Massentest und Live teilen sich die 40 Plätze (20 mal vier Kerne, jeder doppelt) gerecht (`BoersenTief.PlatzNehmenAsync`): Wer am wenigsten rechnet, bekommt den nächsten freien. Trainings enden `Tage` vor `Lauf.Bis`, die Prüfung nimmt genau diese Tage (`MessPruefTage`): Das Verbessern darf sie nie sehen.
  Seit dem Abend des 27.12.2026 besteht eine Prüfung aus `Teile` aufeinanderfolgenden Zeiträumen (Vorgabe 6 mal 30 Tage), jeder eine eigene Rechnung (`Pruefplan`), dazu Nummer `Teile` = die letzten 4 Monate im 4-Stunden-Takt (`MitVier`), angezeigt als Schnitt der vier einzelnen Monate (`Vier.Einzeln`, seit 28.12.2026; ältere Prüfungen rechnet der Lauf von selbst nach). Zweite Prüfung (`BoersenZweitpruefung.cs`, 28.12.2026): Die letzten 61 Tage zählen beim Aussuchen nicht. Es ist Prüfung Nummer `Teile + 1` (`Lauf.Sperre`). Alle Versuche enden `PruefTage` vorher, das deckt beides ab.
  `Geduld`: nach so vielen Durchläufen ohne Verbesserung ist eine Aktie fertig. `Fair` = Abstand zu „gleich viel Geld im Markt, aber gehalten“ (`gleichViel` in `BoersenSpielTraining.cs`), auch bei beiden Trainern.
  Je Lauf eine Datei in `~/.local/share/blueprinthub/massentest`. Jeder Lauf steht auch im Verlauf von „Auf Zeitspanne prüfen“ (`laufVerlauf.nachtragen`, Kennung `mt-…`).
- **Live** (`BoersenMeister.cs`, `live.js`, Können `live`, Routen `/live/*`): „Meister gegen Herausforderer“, läuft bis zum Abbrechen oder bis `Geduld` (40) Duelle je Aktie und Takt keinen neuen Meister brachten, und nach
  einem Neustart weiter. Eine Arena je Nutzer, Takt, Aktienliste und Zeitspanne (`ZeitLesen`: leer, „3“ Jahre oder „von_bis“; `/live/alsfonds` rechnet eine Aktie mit dem Meister als Fonds) (jeder Index ab 25 Aktien hat
  einen eigenen Meister, neue beginnen beim Meister von „alle“), Stand in `marathon/meister.json`. Verlauf (letzte 1000 Vergleiche je Arena) sortiert der Server: `/live/stand?ordnung=&wer=&positiv=`; Übergabe an „Auf Zeitspanne prüfen“ mit genauem Endtag. Ein Herausforderer ändert 1–2 Stellschrauben
  Den nächsten Herausforderer schlägt `BoersenMeister.Vorschlagen` vor (rechnet alle Duelle zusammen, ändert 1 bis 5 Schrauben, meidet Ähnliches). `/live/pruefen` rechnet den Meister auf einer
  gewünschten Zeitspanne; „Auf Zeitspanne prüfen“ (`autosaetze.js`, `A.live`) ruft das neben der eigenen Satzsuche auf. Deren Pläne messen den Rückgang seit 27.12.2026 am 52-Wochen-Hoch.
- **Live anhalten** (Können `livestrang`): `/live/pausieren`, `/live/fortsetzen` (`alle` schaltet abgebrochene Stränge wieder ein), `/live/strang` bricht einen Rechenstrang ab (`Lauf.Aus`, seine Aktie
  bleibt für andere offen). „Jetzt auswerten“ (`autopruefen.js`, `data-ap-jetzt`) prüft in Massentest und Live die bisherigen Aktien, ohne den Lauf zu beenden.
- **Kauffreude:** `KaufFreuden` (kurz, für Raster und Kreuzungen) und `KaufFreudenFein` (60 / tief 400 Werte an 5 / 10 Einstellungen) stehen in `BoersenSpielKorb.cs`. Massentest und Live benutzen Kauf- und Tiefentraining, Änderungen dort wirken also überall.
- **Kaufsätze neben dem Q-Lerner** (`BoersenKaufSatz.cs`): 10 im Kauf-, 25 im Tiefentraining, `d["kaufSaetze"]=false` schaltet sie aus. Training, Korb und echter Agent
  (`BoersenAgent.KaufSatz`, bei Fonds je Papier) fragen `Anwenden`. Im Training stehen sie als Vielfache der üblichen Bewegung, bei Fonds und Agent mit fertiger Prozentzahl (negative Stärke).
  (Liste `Schrauben`), beide rechnen dieselbe Aktie mit demselben Seed (Auftrag `duell` in `BoersenTief`). Vorkampf 20 Aktien, Endkampf 60/100/150
  andere (einzelne Aktie `aktie:SYM`: ihre 16 letzten Halbjahre statt Aktien, das neueste nur als Kontrolle; kleiner Index: ein Drittel, dann alle übrigen bis zu dreimal, gewertet je Aktie); Titel nur ab dreifachem Standardfehler. Vorschläge per Thompson-Auswahl. Der Grundstock ist keine Stellschraube: Er zöge jedes Ergebnis zum Halten hin.
- **Ausgedünnt am 30.12.2026** (Wunsch des Nutzers): Reiter Marathon, Index-Reihe (`reihe.js`, gemeinsamer Lerner) und „Zufällige Aktien“ im Kauftraining gibt es nicht mehr,
  der **Massentest** macht das. Nicht wieder einbauen. Das Tiefentraining ist kein eigener Reiter, sondern der Schalter „Normal / Gründlich“ (`#tiefeWahl`, `tief.js`) über dem Kauftraining;
  intern bleibt die Ansicht `tief`. Der Ordner `~/.local/share/blueprinthub/marathon` **bleibt**: Live legt dort `meister.json` und `kurse/` ab, die alten Ergebnisse (`.jsonl`) liegen daneben.
  `BoersenArten.cs` (Takte, Mindestjahre, Trainingsanfrage) und `BoersenSpielIndizes.cs` (`/agent/reihe/indizes`) sind die gemeinsamen Reste.
- **Takte in Live**: 1 bis 12 Stunden, 1 bis 10 Tage, 1 Woche (`BoersenArten.Takte`, `MindestJahre`; Oberfläche `bhTakt` in live.js,
  beide gleich halten). Einzelne Aktie im Live: `BoersenMeister.AktieHoechstens`. Jeder Prüfabschnitt braucht dort 30 Kurse (`MindestKurse`, in live.js `genugKurse`)
  und zielt auf mindestens 4 Handel (`MindestHandel`).
- **Vergleichszeile „alle Kurse zusammen nur gehalten“** (28.12.2026, Können `tendenz`): `BoersenTendenz.cs` (`POST /tendenz`) und `tendenz.js`, eingebaut in Massentest, Live, Kauf- und Tiefentraining, Auf Zeitspanne prüfen, Automatisch geprüft und geladene Läufe. Zählt die ganze Zeitspanne, nicht nur den Prüfteil.
- **„So haben sich die Aktien entwickelt“** in Auf Zeitspanne prüfen (28.12.2026, Können `entwicklung`): `BoersenEntwicklung.cs` (`POST /entwicklung`) und `entwicklung.js`. Zählt vom ersten Tag bis zum jetzigen Kurs, nicht nur bis zum Ende der Prüfung.
- **„Kurz gesagt“** in Auf Zeitspanne prüfen (29.12.2026, Können `lage`): `BoersenLage.cs` (`POST /lage`) und `kurzfazit.js`. Ein Punkt je „über dem 200-Tage-Durchschnitt“ und „höher als vor einem Jahr“. Gemessen an 1.164 Aktien ab 2014, sechs Monate später: in jeder Lage 60 von 100 im Plus, mehr als 20 % Verlust bei 8/9/11 von 100 (günstig/gemischt/ungünstig). Regel und Zahlen gehören zusammen, nie einzeln ändern.
- **„Was die Zahlen bedeuten“** (29.12.2026): `erklaerung.js`, je Zahl ein Stichpunkt mit „Das heißt: …“ aus dem echten Wert und ein Fazit. Eingebaut in Automatisch geprüft, Live, Massentest und geladenen Läufen. Neue Zahlen dort bitte ebenso erklären.
- **Live, Belohnung** (28.12.2026): `BoersenMeister.Punkte` zählt den Abstand zu „gleich viel gehalten“ statt zum Halten. `Ablage.Fair` merkt sich die einmalige Umstellung. `VierMonate` ist nur Anzeige.
- **Live, Bündel** (27.12.2026): `BoersenMeister.Buendeln` stellt höchstens in jedem fünften Duell einen Herausforderer auf, der von jeder Schraube den
  Wert mit den besten Ergebnissen aus allen Duellen trägt. `Ausgemustert` = Werte, die nicht mehr antreten (Raster 0,35 und 0,6); sie bleiben in `Schrauben`, weil alte Duelle sie enthalten.
- **Gemeinsames Wissen** (`BoersenGrundwissen.cs`, Können `wissen`, Feld `#trWissen`, Schraube `wissen` in Live, aus): eine Q-Tabelle aus 240 Aktien, nur mit Kursen
  vor dem Quartal, in dem der Lerner beginnt. Je Marktlage gemischt mit der eigenen Tabelle (`Mischen`). Gilt ab 4 Stunden je Takt. Die Tabellen liegen in
  `kitraining/grundwissen` (darf gelöscht werden, wird neu gelernt); wer am Lernen etwas ändert, erhöht `Fassung`.
- **Durchschnitt über mehrere Seeds**: `seedSchnitt` in training.js, über dem Verlauf, sobald dieselbe Rechnung mit zwei Seeds vorliegt.
- **Live KI Training** (Reiter `kitraining`, 27.12.2026): `Services/Boerse/KiTraining.cs` steuert, `deploy/boerse/kitraining/kilauf.py` tauscht
  Sprachmodell gegen Training (nie beides), `trainieren.py` rechnet im Abbild `mixa3607/pytorch-gfx906` auf der Radeon VII. Kleine Transformer,
  bei null trainiert, 1.210 Aktien seit 2005 (USA, Europa); der Meister ist der Durchschnitt aus höchstens 8 Netzen. Schätzt Schwankung und
  Bereich für 5 und 20 Tage, **nicht die Richtung**; Agenten und Trainings nutzen das nicht. Lernen bis 2021, Auswahl 2022/23, Test ab 2024
  und an 15 % nie gesehenen Aktien. Läuft als eigener Dienst `blueprinthub-kitraining` (systemd-run) und überlebt deshalb einen Deploy.
  Alles in `~/.local/share/blueprinthub/kitraining` (stand.pt jede Minute, `halt` = sichern und aufhören, `wunsch.json` = soll laufen).
  Musik bekommt die Karte über `PlatzMachenAsync` und gibt sie danach zurück. Starten und Pausieren dürfen nur die Betreiberkonten.
  Eingaben sind in `EXTRA` (trainieren.py) schaltbar, an sind vix, volumen und termine; ändert sich die Auswahl, fängt das Lernen neu an und der alte Stand wird als
  `stand.pt.alt-…` aufgehoben. Kurse liegen als `.v6` (Tag, Eröffnung, Hoch, Tief, Schluss, Umsatz). Der Tag wird mit plus 3 Stunden
  gebildet, sonst sähe die KI bei Währungen in die Zukunft. `eingaben_messen.py` misst, ob eine Eingabe hilft.
- **Was trainiert wird** (27.12.2026): `POST /ki/starten` verlangt `art` = `aktien` oder `krypto`; `kilauf.py` bekommt sie als `KI_ART` und nimmt bei Krypto den Ordner `kikrypto/stand`. Die Sperre
  `kikrypto/sperre` trennt Training und nächtliche Schätzung.
- **Krypto-KI** (`KiKrypto.cs`, Können `kikrypto`, 27.12.2026): zweite KI für Münzen. `KiTraining.Schaetzung(symbol, kerzen)` nimmt bei `…-EUR`/`…-USD` von selbst sie, sonst die Aktien-KI;
  wer irgendwo eine Schätzung braucht, ruft nur das auf. Mit Kerzen wird am Preis geprüft, ob es dieselbe Münze ist. Alles in `~/.local/share/blueprinthub/kikrypto` (`kurse` = Vier-Stunden-Kerzen
  von Binance, `stand` = Meister und Schätzungen). Jede Nacht nach 0:10 Uhr Weltzeit startet der Dienst `blueprinthub-kikrypto` `deploy/boerse/kitraining/krypto_taeglich.sh`: Kurse holen,
  dann `trainieren.py --nur-schaetzen` mit `KI_ART=krypto` auf vier Prozessorkernen, ohne Grafikkarte. Agenten nutzen sie nicht (Geldtest: schlechter als Halten).
- **Live KI Training auf einem Mietrechner**: `deploy/boerse/kitraining/vast.sh` (verbinden, hin, start, test, stand, halt, her). Ein Stand von
  dort geht immer erst durch `stand_pruefen.py` und wird nur mit `weights_only=True` geladen. Nie auf beiden Rechnern zugleich weiterlernen.
  `vast.sh hin kurse` schickt nur Kurse und Programm zum Messen. `lernen_messen.py` misst ein Lernverfahren, `lernen_runde.py` viele auf allen Karten.
  Netze, die selbst handeln, lernen über die Warteschlange `reihe.py` (`vast.sh handeln dazu/start/stand/her`): je Netz ein Auftrag, Langes zuerst.
  `handeln_gross.py` = Handels-KI (Transformer), `evolution.py` = Evolutions-KI (genetischer Algorithmus). Volles Halten ist Start und Maß, geprüft an 2012 bis
  2023, „-gemischt“ ist die Gegenprobe. `auswerten.py` zeigt es je Aktie (fallend bis steigend, wie lange investiert).
  `pleiten.py` prüft streng: abgestürzte Aktien nicht bevorzugen, Obergrenze je Aktie, erfundene Pleiten, auch für Teams aus mehreren Fassungen.
  `kurse_lang.py` holt Kurse ab 1990. Wörter im Ordnernamen (`-lang`, `-geduld`, `-sicher` …) schalten Kurse und Regeln, erklärt am Anfang von `reihe.py`. Ergebnisse in `~/.local/share/blueprinthub/kitraining/handeln/`. Das beste Team daraus führt das Depot im Reiter „KI-Team“.
  Sieger aus 75: nur die letzten 16 Tage sehen (`kurz`), zwei Beispiele überblenden (`misch`), 2 Lagen zu 192, siehe `aufbau` in trainieren.py.
  Drüben weiterlernen und zwischendurch abholen: `hin laufend`, `start`, dann beliebig oft `her` (hier muss dafür Pause sein).
- **Die KI in „Auf Zeitspanne prüfen“**: `KiPruefung.cs` spielt den Prüfteil mit den Tagesschätzungen des Meisters (Ordner `schaetzung`,
  geschrieben von `tagesschaetzungen` in trainieren.py). Dieselbe Regel wie der Geldtest: einmal je Woche, umschichten ab 10 Punkten.
- **Reiter „KI-Handel“** (01.01.2027, vorher „KI-Marathon“ unter Live KI Training; `KiMarathon.cs`, `kimarathon.js`, Können `kihandel`, Routen `/ki/marathon` und `/ki/marathon/diagramm`):
  Spielgeld auf alten Tageskursen ab 2024, je Wertpapier für sich, aus den abgelegten Schätzungen. Das Netz schätzt nur die Schwankung, **kaufen und verkaufen hat es nie gelernt**, das machen
  fünf feste Regeln (`KiRegeln`). Vorgabe „Letzte 2 Monate“, gezählt ab dem neuesten Kurs (`KiEnde`), dazu alle Zwei-Monats-Abschnitte seit 2024 (`KiAbschnitte`); der Zufallsfehler kommt aus den
  Abschnitten, nicht aus den Aktien, weil die gemeinsam schwanken. „Jetzt im Markt“ ist nur eine Anzeige. Ergebnis 27.12.2026, 1.144 Aktien: Halten +57,6 %, beste KI-Regel +46,0 %. Kein Agent nutzt das.
- **Versuch: ein Netz, das selbst handelt** (01.01.2027, `handeln_lernen.py`, Start `KI_PROGRAMM=handeln_lernen.py kilauf.py`): lernt direkt am Ertrag, wie viel Geld je Aktie im Markt sein soll.
  Kleiner Vorsprung gegen gleich viel Geld, aber die Regel „mehr anlegen, wenn der Markt unter seinem 50-Tage-Schnitt liegt“ ist besser und volles Halten liegt vorn. Auf der Website nicht eingebaut.
- **Reiter „KI-Team“** (02.01.2027; `deploy/boerse/kitraining/team.py`, `kiteam.js`, Können `kiteam`, Route `/ki/team`): 24 Netze (je zwölf `stark-64-klein` und `stark-128-klein`), die selbst
  handeln gelernt haben, führen ein gemeinsames Depot mit 10.000 € Spielgeld, halb USA, halb Europa. Alle fünf Handelstage ein neuer Beschluss, gehandelt zum nächsten Schlusskurs, 0,25 % je Handel.
  Sicherungen: über 50 % Gefallene nie bevorzugen, höchstens 5 % je Aktie und Region. `KiTraining.TeamRechnenAsync` startet nach jedem Kursabruf `team_taeglich.sh` (Dienst `blueprinthub-kiteam`,
  vier Kerne, zehn Sekunden). Alles in `kitraining/team`: `beschluesse.json` **nie ändern oder löschen**, daran hängt der ehrliche Test; `anzeige.json` entsteht jedes Mal neu;
  `rueckblick.json` (ab 2024 mit `netze-2024`) entsteht nur mit `team_taeglich.sh rueckblick`. Geprüft 2000 bis 2023: +1,0 ± 0,3 Punkte je zwei Monate gegen Halten, ab 2024 bei gleichem Risiko nicht bewiesen.
- **KI-Team: eigenes Geld, Zeitspanne, Lernen** (02.01.2027): `BoersenKiTeam.cs` rechnet ein Depot für beliebige Listen, Zeiträume und Buchungen (dieselbe Rechnung wie `fuehren` in `team.py`,
  Änderungen immer an beiden Stellen). Dateien: `team/verlauf-US.bin`/`-EU.bin` (Kurse und Wochenentscheidungen 2000 bis 31.12.2026, einmalig mit `team.py verlauf …`), `team/kurse-….bin` (täglich).
  `BoersenSpielKiTeam.cs`: Ein- und Auszahlen (`/ki/team/einzahlen`, `/auszahlen`, `/depots`), gespeichert werden nur die Buchungen (`KiDepots` im Stand), der Wert wird nach jedem Börsentag neu
  gerechnet und zählt zum Gesamtwert (`KiTeamWert`). Gehandelt wird zum nächsten Schlusskurs, ab 15 Uhr Weltzeit erst am Folgetag. `/ki/team/pruefen`: Zeitspanne ab 2000, verglichen mit Halten und
  mit „gleich verteilt ohne KI“ (nimmt auch spätere Börsengänge auf, sonst wäre der Vergleich in langen Zeiträumen unfair).
  Lernendes Team: `team_lernen.py` (Dienst `blueprinthub-kiteam-lernen`, acht Kerne, eine bis fünf Stunden) lernt nach jedem Börsentag ein Netz und ersetzt das älteste in `team/netze-lernend`; Buch in
  `team/lernen.json`, Entscheidungen in `beschluesse-lernend.json` (**nie ändern**). Abschalten: Ordner `netze-lernend` umbenennen. Der Assistent bekommt den Stand über `KiTeamFuerGemmaAsync`.
- **Aktien-KI schätzt jeden Börsentag neu** (01.01.2027): `KiTraining.TaeglichSchaetzenAsync` holt nach 22:15 Uhr Weltzeit die Kurse und startet dann `aktien_taeglich.sh` als Dienst
  `blueprinthub-kiaktien` auf vier Prozessorkernen. Die Sperre `kitraining/sperre` trennt das vom Training (`stand_sperre` in `kilauf.py`).
- **KI in Kauf- und Tiefentraining, nur im Massentest** (`BoersenKi.cs`): Wissen (die KI-Erwartung ersetzt die Schwankung im Kursbild) und Bremse (aus, klein, kein, raus ab
  1,3facher Unruhe). Ohne Schalter bleibt jede Rechnung unverändert; Fonds daraus sind gesperrt.
- **Sofortige Verlustgrenze** (`BoersenBremse.cs`, Können `bremsesofort`, Feld `bremseSofort`): Die Bremse greift mitten im Takt am Tiefstkurs statt erst zum Schlusskurs. Gilt im Kauf- und
  Tiefentraining für ein einzelnes Wertpapier und in „Auf Zeitspanne prüfen“, nicht im Korb. Standard aus: 27.12.2026 an 24 Aktien und 24 Münzen, 1d und 4h, kein belegbarer Unterschied.
- **Feine Krypto-Kurse von Binance** (`BoersenKrypto.cs`): Stundenkurse für 43 Münzen bis 2020 zurück (USDT-Paar mal Eurokurs derselben Stunde), dauerhaft in
  `~/.local/share/blueprinthub/krypto-kurse`. Nur für Trainings und „Auf Zeitspanne prüfen“; fällt Binance aus, springt der gewöhnliche Kursdienst ein.
- **Endlose Messreihe auf dem Mietrechner** (`lernen_dauernd.py`): sucht auf der zweiten Karte weiter nach besseren Lernverfahren. Verlauf in `lern/geschichte.txt`, Ende mit einer Datei `lern/halt`.
- **Automatisch abfertigen** (`wwwroot/boerse/spiel/autopruefen.js`): Haken neben jedem Startknopf (Kauf, Tief, Live, Massentest; dort eigene Werte und von Anfang an eingeschaltet, `EIGEN`). Endet der Lauf, gehen seine Aktien von selbst
  durch „Auf Zeitspanne prüfen“ (Vorgabe 1,5 Stunden, 1,5 Jahre, wählbar nach Differenz positiv/negativ). Läuft im Browser, Stand in localStorage, Ergebnis oben im Reiter „Auf Zeitspanne prüfen“.
  1,5 Stunden gibt es so weit zurück nur bei Krypto von Binance; Aktien nehmen 2 Stunden.
- **Verlauf ganzer Läufe** (`wwwroot/boerse/spiel/verlauf.js`): Tabelle in „Auf Zeitspanne prüfen“ und Live, sortierbar per Klick auf die Überschrift, „Laden“ holt Ergebnis und
  Einstellungen zurück. Liegt in IndexedDB (`bh-verlauf`) des Browsers, höchstens 100 Prüfungen und je 50 Läufe. Live wird bei jeder Standabfrage nachgetragen.
- **Zwei Läufe zugleich** (Können `zweiterlauf`): Live (`Ablage.Zweiter`) nimmt mit `dazu: 1` je einen zweiten Lauf desselben Spielers dazu. `BoersenMeister.Anteil` teilt
  die 20 Plätze, `Dran` sagt je Spur, ob sie rechnen darf. Endet einer, rückt der andere nach (`Aufruecken`) und bekommt alles. Läufe werden über `beginn` angesprochen.
- **Aus einem Verlauf übernehmen** (`window.papierWahl` in `eigeneindizes.js`, Können `papierwahl` für Fonds): Haken je Zeile und „Die obersten N als Index / als Fonds“ in allen Verläufen.
  Der Index ist nur eine Liste. Der Fonds holt je Ergebnis die Regeln (`/massentest/alsfonds` und `/live/alsfonds` mit `nurRegeln`, im Training aus der Verlaufszeile) und stellt sie mit
  `/agent/fonds/zusammen` zusammen (`BoersenSpielFonds.FondsZusammenAsync`): Jedes Papier trägt eigene Regeln in `BoersenFondsPapier.Regeln`, der Kauf nimmt diese statt der des Fonds.
- **Eigene Indizes und Krypto-Päckchen** (`BoersenIndizes.cs`, `eigeneindizes.js`, Können `eigeneindizes`): `krypto-indizes.json` (fünf Zehnerpäckchen nach Marktwert,
  erzeugt mit `deploy/boerse/krypto_indizes.py`, alle paar Monate neu laufen lassen) und selbst zusammengestellte je Spieler in
  `~/.local/share/blueprinthub/boersen-indizes/eigene.json`. Stehen in Massentest, Live und KI-Marathon zur Wahl, zählen aber nicht zu „alle“.
  Andere Aktien in einem eigenen Index ergeben eine neue Kennung, die alte bleibt lesbar (`Weg`), damit ein laufender Massentest nicht durcheinanderkommt. Live braucht für
  einen gemeinsamen Meister 80 Werte; Listen bis 30 laufen dort als Gruppe, jeder Wert mit eigenem Meister.
- **Plätze teilen**: Massentest und Live nehmen ihre Plätze über `BoersenTief.PlatzNehmen`: erst freie, sonst den mit den wenigsten Rechnungen.
- **Live, jede Aktie nur einmal**: `Stand(einmal)` in BoersenMeister.cs, Knopf in live.js. Der CSV-Export enthält weiter jeden Lauf.
- **Fonds aus „Automatisch geprüft“** (27.12.2026, Können `satzfonds`): Dort gibt es kein Q-Modell, der Fonds trägt je Aktie den festen Plan in `BoersenFondsPapier.Saetze`
  (`autopruefen.js`, `fondsVon`; ältere Läufe suchen den Plan neu). Der Kauf legt daraus Satz-Agenten mit `BoersenAgent.TaktPause` an: ein Schritt je Takt, nie mehr als der Rest
  des eigenen Anteils, kleine Reste gehen mit raus. So rechnet `MischSpielen`. Nachgespielt an 11 Papieren: ohne Schnellverkauf-Satz bei Aktien gleich, mit ihm weicht es ab
  (die Prüfung zählt Kerzen, der Agent echte Stunden).
- **Auf Zeitspanne prüfen, fester Betrag** (27.12.2026): Mit `startgeld` hat jeder Plan denselben Gesamtbetrag, geteilt durch seine Stufen
  (`MischVorschlag(fest)`); auch der Meister aus Live rechnet damit. Sein Seed hängt dort nur an Aktie und Takt, die Zahl bleibt also gleich.
- **Auswertung aufklappbar**: `klappbar` in training.js macht nach dem Zeichnen aus jedem `.probe-kopf` (fette Überschrift zuerst) und jeder
  `.probe-h3` ein `<details>` und merkt sich offene Blöcke (localStorage `bh-training-klapp`). Neue Blöcke genauso aufbauen, dann klappen sie mit.
- **Kursdiagramm mit Verkaufslinien** (Können `handelsbild`): `BoersenHandelsBuch.cs` schreibt beim Sieger jeden Kauf und Verkauf mit
  (`diagramm` in der Antwort von Einzeltraining, Korb, „Auf Zeitspanne prüfen“ und Live-Prüfung), `handelsbild.js` zeichnet es mit
  TradingView Lightweight Charts (`wwwroot/lib/lightweight-charts`, Apache 2.0; Hinweis und Link müssen bleiben). Nie in der Suche
  mitschreiben.
- **„In Live verbessern“** im Verlauf beider Trainer: `inLive` in training.js → `liveAktie` in live.js → `BoersenMeister.AusErgebnis` (rundet auf die Werte der Schrauben). Mehrere angehakte Zeilen oder ein Korb
  werden eine Gruppe „aktie:A,B,C“ (`alleInLive` → `liveAktien`, Server `BoersenMeister.Aktien`, höchstens 30): ein Lauf, aber je Aktie eine eigene Arena mit eigenem Meister (`Teile`).
- **„Zum Ende kommen“**: `BoersenTief.BeendenAsync` → `BoersenFortschritt.SollEnden`; die Suche hört nach der laufenden Runde auf, der Prüfteil wird normal gerechnet.
- **Verlauf und Warteschlange** im Browser: höchstens 1000 bzw. 50 Einträge; fertige machen in der Schlange von selbst Platz.
- **Prüfstand** (`benchmarks/10-pruefstand`): `feld.py` rechnet Varianten für 40 Aktien und 10 Körbe in vier getrennten
  Prüfzeiträumen, `auswerten.py` vergleicht mit Halten, 200-Tage-Regel und Zufall. Probieren nur auf der Liste
  `entwicklung`; `bestaetigung` bekommt einmal, was dort gewinnt. Schalter: `BoersenVersuch` (auf der Website immer 0).
  Ergebnis 27.12.2026: Löcher im Raster füllen, feinere Tief-Korb-Listen und 200-Tage-Regel über dem Lerner sind
  gemessen und **nicht** bestätigt. Vom Raster zählt „Lage in der Spanne“ am meisten; die Rasterweite bringt kaum etwas.
- **Kein Blick in den Prüfteil:** `BoersenQAgent.Grundlagen(…, messBis)` misst die übliche Schwankung nur am Lernteil.
  Jeder neue Aufrufer eines Trainings muss `messBis` mitgeben.
- **Lagen:** 360 Fächer (Tief 1600), davon erreichbar 180 (800): `LagenMoeglich`. Angezeigt wird die erreichbare Zahl.
- **Startguthaben und Einsatz im Training** (seit 26.12.2026): immer genau die eingestellten, die Suche ändert sie nicht
  (`HoehenFaktoren` = nur 1). Vorher wuchs das Startguthaben mit der gesuchten Höhe mit und wich im Bericht ab.
- **Eigene Beträge je Stufe** (Können `eigenestufen`, beide Trainings): Haken „Mit Startguthaben rechnen“ aus →
  `stufenBetraege` in der Anfrage. `EigeneStufen(d)` setzt Startguthaben und Einsatz auf die Summe; Zahl und Verteilung
  werden dann nicht gesucht. Das Profil heißt `eigen:500;1000;2500` und wandert so in Fonds, Agenten und Vorlagen
  (`BoersenStufen.ProfilOder`). `auswahl.schritte` zählt, was je Rechenschritt gerechnet wurde.
- **Kauffreude und Handelsquote** (Können `handelsquote`, beide Trainings): Kauffreude „ausprobieren“ oder fest
  (`freudeFest`). `quoteVon`/`quoteBis` = Käufe plus Verkäufe je 100 Takte im Lernteil; `TrainingStellung.Nah` lässt
  bei der Auswahl nur Passendes antreten, sonst das Nächstliegende. `quoteZiel` im Ergebnis sagt, ob es gelang.
- **Stufenzahl** (Können `stufenwahl`, beide Trainings): „ausprobieren“ (1–8, `StufenKreuz`: Zahl × Verteilung × Notbremse)
  oder fest (`stufenZahlFest`). `stufenVergleich` zeigt je Zahl das beste Ergebnis im Lernteil.
- **Reihenfolge der Suche** (seit 26.12.2026): Haltedauer (`HaltenZuerst`, bis 126 Tage) → Gedächtnis → Notbremse → großes Raster → Feinsuche → Stufenzahl →
  Gewinnmitnahme × Kauffreude → Pause × Sturm × Haltedauer → Nachschärfen von zehn Ausgangspunkten → Auswahl → Prüfteil.
  Ein Gedächtnis immer samt Weitblick vergleichen (`Zu(z)`). Im Korb gehören die Tabellen zur Stufenzahl der Zeile,
  und die Umschichtung wird am Ende mit der gefundenen Einstellung noch einmal verglichen.
- **Was die Schritte taugen** (gemessen 26.12.2026, 64 Aktien, 12 Schritte in 10 zufälligen Reihenfolgen): Der Lerner nimmt vom Anstieg und
  vom Rückgang gleich viel mit (je rund 30–36 %), hat also kein Zeitgefühl. Lern- und Prüfteil hängen je Schritt kaum zusammen.
  Nur die Haltedauer half, und zwar früh gesucht. Darum: zuerst, länger, und bei Gleichstand gewinnt längeres Halten (`Abw`).
  Gegen den alten Stand: einzelne Aktien +2,1 (±1,5) Punkte, Körbe +4,5 (4h) und +9,5 (Tag). Ohne Nutzen getestet: glätten, schlechtestes
  Drittel, nur wechseln wenn alle Drittel besser sind, Hürde für Kauffreude und Betrag nach Kurs.
- **„Nur der Stärkste“ kann nicht mehr gewinnen** (`KorbWaehlen`, seit 26.12.2026), steht aber weiter in der Tabelle. Gemessen an 24 Körben
  aus je 5 Aktien, zwei Takte: Sie gewann den Lernteil jedes Mal und brachte im Prüfteil −5,5 % (4h, 2 J.) und −7,4 % (Tag, 5 J.). Ohne sie
  −2,8 % und +2,8 %, schlechtester Korb −46 → −21 %. Halten: +1,7 % und +15,0 %. Eine Zwischenprüfung im Lernteil sagte nichts voraus.
- **Nachschärfen** (`NachStarts` = 10, `BoersenWahl.Startpunkte`): vom Sieger und den Besten verschiedener Voreinstellungen aus,
  Runden ohne Doppelte (Regel: „Suchen, bis das Halten geschlagen ist“); einzelne Werte und Mischungen aus zwei bis vier Stellschrauben.
  `Aufraeumen` wirft die dabei gelernten Tabellen weg, sonst wären es viele GB.
- **Starteinstellungen** (Formular beider Trainings, `STAND_FASSUNG` 3): Takt 12 Stunden, 1,5 Jahre, Handelsquote „selten“, Grundstock 50 %,
  sonst wie bisher. Jede Einstellung einzeln gemessen (Kauftraining, 54 Aktien und Körbe, 4h und Tag), die Sieger an 64 frischen geprüft:
  12 Stunden gegen 1 Stunde +3,4 (±1,4), frisch +1,2 (±2,2); „selten“ +2,4 (±1,7), frisch +1,5 (±1,1). **Verworfen:** Verlustgrenze 40 %
  (erst +2,4, frisch −0,2). Ohne klaren Nutzen: Charakter, Stufenzahl fest, Pause aus, Kauffreude aus, Betrag nach Kurs aus, immer alles verkaufen.
  Nur halten blieb im Schnitt bei jedem Takt vorn. Mischkörbe aus Börsen verschiedener Zeitzonen haben bei 12h zu wenige gemeinsame Takte.
- **Fassungsvergleich im Tiefentraining** (26 Körbe, 4h, sechs ausgelieferte Fassungen): Kein Rechenschritt ging verloren. „Nur der Stärkste“
  erlaubt gegen verboten: erste 14 Körbe +6,4 (±3,2), 12 neue +0,1 (±3,7), im Kauftraining schadete er. Derselbe Korb brachte damit je nach
  Seed +26,9 oder −3,1 %. Einzelne Bestwerte sagen hier nichts.
- **Grundstock** (Können `grundstock` für Körbe, `grundstockeinzel` für einzelne Aktien, 0–90 %): `BoersenKorbLauf.Spielen(grundstock)` kauft den Anteil im ersten Takt gleich
  verteilt und verkauft ihn nie; der Lerner sucht und handelt mit dem Rest (`LernerStart`). Warnungen und Fonds beurteilen nur den Lerner.
  Beim einzelnen Papier rechnet alles mit `TrainingGrundlage.Start` = Geld des Lerners; `StartGanz` und der Grundstock kommen erst in
  `TrainingAuswerten` (`MitGrundstock`) dazu. Hälften, Zufallstest und Gebührengrenze betreffen dort nur den Lerner.
  135 Fälle mit einzelnen Aktien, 50 % gegen 0 %: +4,9 (±3,7), Median +1,1, im Minus 50 → 55.
  Prüfteil, 24 Körbe: 4h/2 J. 0 % −2,6 · 50 % −0,9 · 75 % +0,3 · nur halten +1,7; Tag/5 J. +5,5 · +8,9 · +12,6 · +15,0.
- **Warteschlange** (`warteschlange.js`): Ist der Server weg (502, 52x, abgerissene Antwort), wartet sie und stellt den Auftrag bis zu
  dreimal neu an, statt alle folgenden scheitern zu lassen. Fehler haben „Nochmal“. „Zufällige Aktien“ (`zufallAnstellen` in
  `training.js`) zieht 1 bis 50 Aktien aus `indizes.json` und stellt je Aktie ein eigenes Training an.
- **Menge nach Kurs** (Können `kursstufen`, `verkaufsuche`): Kaufbetrag und Verkaufsanteil hängen am Abstand zum Schnitt der letzten
  20 Takte (`BoersenStufen.Abstand/Kursfaktor`). Die Stärken stehen in der Profilkennung: `steigend~kurs20~verk-10`, immer über
  `MitKurs`/`MitVerkauf` bauen. Der Agent merkt sich `KursAbstand`. Den Verkaufsanteil sucht das Training selbst (`VerkaufKreuz`),
  das Feld dafür gibt es nicht mehr. Die Notbremse verkauft immer alles.
- **Sparpläne mit Grenzen** (seit 26.12.2026, Können `spargrenzen`): `BoersenSparGrenzen.cs` = Rechenkern
  (Durchschnitt, Tief, Hoch je Zeitraum in Kalendertagen; Durchspielen; Auto-Suche), `BoersenSpielSparplan.cs` =
  `POST /boerse/api/sparplan/test` und das Lesen der Eingaben, `spargrenzen.js` = Abschnitt im Dialog aus
  `extras.js`. Der laufende Plan (`SparplaeneAusfuehrenAsync` in `BoersenSpiel.cs`) prüft alle 30 Minuten auf
  der letzten fertigen Tageskerze; nicht gekaufte Raten stehen in `Angespart` (Geld bleibt im Guthaben).
  Fehlt `grenzen` in der Anfrage, bleiben die Grenzen des Plans. Rhythmus `takt` (Können `sparfein`): alle `Takt`
  Stunden (0,25 bis 8784, Uhrzeit), bei geschlossener Börse eine Rate zur Öffnung, zählt beim Ändern der Rate
  weiter. `Geduld` ist in Monaten zu 30,44 Tagen gespeichert, die Seite zeigt Tage. Messung: `benchmarks/09-sparplan-grenzen`.
- **Kauftraining** (hieß bis 26.12.2026 „Schnell-Training“, kurz „Kauf-Training“; `Services/Boerse/BoersenSpielTraining.cs`, Route `/boerse/api/agent/training`,
  Oberfläche `wwwroot/boerse/spiel/training.js`, eigener Reiter `#v-training`): der einfache Modus.
  Acht Felder (Wertpapier, Zeitraum, **Takt 60m/4h/12h/1d/2d/1wk**, Startguthaben, Einsatz, Verlustgrenze,
  Verkaufsanteil, Charakter); der Rest
  wird gesucht. Der Zeitraum wird geteilt: **zwei Drittel Lernteil**, auf dem alle acht
  Kandidaten laufen und die beste nach Endwert gewinnt (`TrainingKandidatenTag` bzw.
  `TrainingKandidatenStunde` – im Stundentakt gelten **ganz andere Werte**: langes Gedächtnis,
  wenig Handel, sonst frisst die Gebühr alles), und **ein Drittel Prüfteil**, auf
  dem nur die Gewinnerin einmal läuft – diese Zahl ist die ehrliche. Fällt sie ab, liefert die
  Antwort eine `warnung`. `TrainingSpielen` ist eine schlanke eigene Schleife (kein `AgentSchritt`):
  Q-Lerner entscheidet, die Verlustgrenze ist direkt eingebaut und hat Vorrang – inhaltlich dasselbe
  wie der Satz, den „Als echten Agenten übernehmen“ danach anlegt (Betriebsart `q`, Modus `ask`).
  Weil `TrainingSpielen` eben **nicht** der echte Agent ist, gibt es unter dem Ergebnis zwei Knöpfe
  „Im Probelauf nachrechnen“ (`probelauf()` in `training.js`): Sie geben Wertpapier, Lernfenster,
  Durchgänge, Einsatz, Stufen, Verkaufsanteil, Notbremsen-Satz, Takt und Zeitraum über
  `window.probelaufFuellen` an den Probelauf im Reiter „KI-Agent“ – einmal nur der **Prüfteil**
  (ab `grenze`, die ehrliche Probe) und einmal der ganze Zeitraum. **Kein zweites Formular im
  Kauftraining:** Der Probelauf steht einmal in `agent.js`, von dort geht es weiter zu „Agent
  anlegen“ und „als Vorlage speichern“. Weichen die Zahlen ab, gilt der Probelauf (echter
  `AgentSchritt` statt schlanker Nachbildung). **Vorlagen** gibt es dort ebenfalls (Zeile oben im
  Formular, Knopf unter dem Ergebnis): Gespeichert wird die gefundene Einstellung, sobald ein
  Ergebnis zum gewählten Wertpapier vorliegt (mit Lernfenster, Durchgängen und dem Prüfteil als
  Notiz), sonst der Stand der Felder; geladen wird nur, was es im Kauftraining gibt
  (Wertpapier, Takt, Geld, Notbremse, Verkaufsanteil, Jahre aus dem Zeitraum der Vorlage) –
  Lernfenster und Durchgänge sucht es wieder selbst.
- **Pause nach dem Ausstieg** (gemessen in `BoersenKursAnalyse` als `PauseTakte`, angewandt in
  `TrainingSpielen`, `BoersenKorbLauf` (`KorbPapier.Pause`), `BoersenSpielProbelauf` und im echten
  Agenten (`BoersenAgent.PauseTage`/`PauseAb`, Sperre in `AgentSchritt`)): Nach einem **vollständigen**
  Ausstieg wird das Papier so viele Takte nicht wieder gekauft. Ein Teilverkauf löst sie nicht aus
  (sonst wäre das Nachkaufen in Stufen blockiert), und beim Korb löst das Umschichten sie nicht aus
  (sonst läge das Depot in bar). Die Pause ist eine Regel **über** dem Lerner wie die Notbremse: Er
  lernt nicht mit ihr. Gemessen wird sie an Rückschlag-Episoden gegen das **laufende Zwischenhoch**
  (nicht gegen ein kurzes Fenster – ein langsamer Abstieg reißt in zehn Takten keine Schwelle):
  Median der Takte vom Reißen der Grenze bis zum Tief, gedeckelt auf 2 × Dip-Fenster, kein Vorschlag
  unter drei Episoden. Jedes Trainingsergebnis liefert dazu zwei Zahlen: `frueh` (wie oft er nach
  einem Ausstieg in einen noch fallenden Kurs zurückkaufte, gemessen am Lauf **ohne** Pause) und
  `gegenprobe` (dieselbe Einstellung mit der jeweils anderen Pause, auf dem Lernteil).
- **Einen Fonds kaufen** (`FondsKaufenAsync`/`FondsStoppenAsync`, Routen `/boerse/api/agent/fonds/kaufen`
  und `/fonds/stoppen`, Oberfläche in `fonds.js` → `kaufBlock`/`fondsKaufen`, Tafel „Laufende Fonds“
  im Depot in `app.js` → `fondsZeile`): Kaufen heißt, je Wertpapier des Fonds **einen Agenten** mit
  der antrainierten Einstellung anzulegen (`BoersenAgent.FondsId` ist die Klammer). Der Fonds selbst
  handelt weiterhin nicht – jede Order läuft durch den gewöhnlichen Agentenweg, damit es keinen
  zweiten Handelspfad im Motor gibt. **Entweder alle oder keiner**: Ist für ein Papier schon ein
  Agent da oder fehlt ein Kurs, wird gar nicht gestartet. Anhalten entfernt die Agenten, verkauft
  aber **nichts** – die Stücke gehören dem Spieler. Ein laufender Fonds lässt sich nicht löschen,
  sonst blieben seine Agenten als Waisen zurück. Nur aus dem Tagestakt (`BoersenAgent` lernt live
  immer auf Tageskerzen).
- **Einen Fonds auflösen** (01.01.2027, Können `fondsaufloesen`, `POST /agent/fonds/aufloesen`, `BoersenSpielFondsAufloesen.cs`, Fenster `aufloesenZeigen` in `fonds.js`): je Agent `verkaufen`
  (mit Anteil), `auslaufen`, `ziel` (Limit-Order), `behalten` oder `weiter`. Auslaufend (`BoersenAgent.Auslaufen`) heißt: Kaufschritte werden im Motor und beim Nachholen verworfen, und sobald
  nichts mehr gehalten wird, entfernt `AuslaufenPruefen` den Agenten und schickt eine Nachricht. Ohne Agenten läuft der Fonds nicht mehr. Auch „Anhalten“ streicht jetzt offene Orders der Agenten.
- **Einen Fonds wiederfinden** (seit 25.12.2026): Ein aufgehobener Fonds stand früher allein im
  Reiter „Fonds“ – wer einen angelegt hatte, fand ihn vom Depot aus nicht wieder. Jetzt an drei
  Stellen: (1) Im **Depot** zeigt `app.js` → `fondsZeile` neben „Laufende Fonds“ auch eine Tafel
  „Aufgehobene Fonds“ mit Prüfteil-Ertrag und Abstand zum Halten. (2) Die **Suchleiste** unter
  „Handeln“ bringt eigene Fonds über den Wertpapieren (`app.js` → `fondsTreffer`); gesucht wird im
  Browser über Name, Nummer und die Wertpapiere des Fonds, ohne Anfrage an den Kursdienst, und
  deshalb sofort. (3) Beide springen über `window.fondsOeffnen(id)` in den Reiter und scrollen zur
  Karte (`id="fonds-<id>"`). **Wichtig bleibt:** Ein Fonds besitzt nichts. Die Zahlen in beiden
  Tafeln sind Prüfteil-Zahlen aus der Vergangenheit, kein Guthaben – das steht auch darunter.
- **Fonds in die Auto-Sätze übernehmen** (`fonds.js` → `zuAutoSaetzen`, `autosaetze.js` →
  `window.autoSaetzeFuellen`, seit 25.12.2026): Je Wertpapier ein Knopf auf der Fondskarte.
  Übernommen werden **nur** Wertpapier, Zeitraum und Takt – also das, worauf trainiert wurde, damit
  auf denselben Kursen gesucht wird und die Ergebnisse vergleichbar sind. Die Einstellung des Fonds
  wird **nicht** übernommen: Ein Fonds hält das Kaufverhalten eines Q-Lerners fest, die Auto-Sätze
  suchen ausgeschriebene Sätze – das sind zwei verschiedene Dinge. Zeitraum und Takt kennen dort nur
  feste Stufen; gerundet wird auf die nächstgelegene, und ein Takt, den es dort nicht gibt (etwa
  Monatskerzen), bleibt stehen und wird im Hinweis genannt. **Gestartet wird nicht von selbst** –
  der Einsatz je Stufe gehört dem Nutzer, und die Suche kostet Rechenzeit.
- **Fonds** (`Services/Boerse/BoersenSpielFonds.cs`, Reiter `wwwroot/boerse/spiel/fonds.js`,
  Routen `/boerse/api/agent/fonds`, `/fonds/loeschen`, `/fonds/angelegt`): das im Kauftraining
  antrainierte Kaufverhalten, aufgehoben und **durchnummeriert** („Fonds 1“, „Fonds 2“ …). Der
  Zähler `BoersenStand.FondsZaehler` steht im Spielstand und wird **nicht** aus der Liste
  errechnet, damit Nummern nach dem Löschen nicht wieder frei werden. Ein Fonds hält Wertpapiere,
  je Papier die gefundene Q-Einstellung, die gewonnene Umschichtung, Takt, Zeitraum, Geld und die
  Zahlen aus Lern- und Prüfteil fest. **Er handelt nicht** – keine Spur im Motor, kein Bestand; er
  ist eine Aufzeichnung zum Vergleichen. Die Zahlen kommen aus dem Trainingsergebnis, das die
  Oberfläche zurückschickt (gerechnet wird damit nichts, aber alles wird geprüft und begrenzt).
  „Agenten anlegen“ legt **einen Agenten je Wertpapier** an und läuft bewusst über den gewöhnlichen
  Weg `/boerse/api/agent`, damit die Prüfungen nicht an zwei Stellen stehen; nur aus dem Tagestakt,
  weil der Agent im Spiel immer auf Tageskerzen lernt. Angelegte Agenten **schichten nicht um** und
  bekommen alle dieselbe Stufengröße – das entspricht „Jedem sein Topf“, und genau das sagt die
  Oberfläche auch. Vergleichstabelle im Reiter sortiert nach **Abstand zum Halten**, nicht nach
  Ertrag.
- **Korb-Training** (`Services/Boerse/BoersenSpielKorb.cs` holt die Kurse und ordnet an,
  `Services/Boerse/BoersenKorbLauf.cs` rechnet, Route `/boerse/api/agent/korbtraining`): dasselbe
  Kauftraining, aber mit **zwei bis sechs Wertpapieren gleichzeitig** und einem gemeinsamen
  Geld. Jedes Papier behält seinen eigenen Q-Lerner (der entscheidet *wann*), dazu kommt die Frage,
  die es bei einem Papier nicht gibt: **wohin das Geld geht**, wenn mehrere kaufen wollen, und ob
  Geld aus einem Verkauf beim selben Papier liegen bleibt. Vier Umschichtungen treten gegeneinander
  an: „Jedem sein Topf“ (getrennte Töpfe, keine Umschichtung – der Maßstab), „Gemeinsame Kasse“
  (eine Kasse, Höchstanteil doppelter gleicher Anteil), „nach Ruhe gewichtet“ (Stufengröße umgekehrt
  zur gemessenen Schwankung – die einzige Stelle, an der die Kurs-Analyse direkt ins Geld eingreift)
  und „Nur der Stärkste“ (Rotation nach dem Lauf der letzten 20 Takte).
  **Übergewicht abschmelzen** (25.12.2026, `UeberTol` = 15 %): Der Höchstanteil wurde bis dahin nur
  beim *Kauf* geprüft – ein Papier, das danach stark stieg, wuchs über jede Grenze hinaus, und die
  Gewichtung zwischen den Papieren wurde nie wieder zurechtgerückt. Jetzt wird in jedem Takt, was
  mehr als 15 Prozent über der Grenze liegt, auf die Grenze zurückverkauft (`abgeschmolzen` zählt
  das); das Geld steht im selben Takt den anderen zur Verfügung. Ausgenommen: „Jedem sein Topf“
  (dort ist Nicht-Umschichten der Maßstab) und „Nur der Stärkste“ (Grenze 1,0). Ein sofortiger
  Rückkauf ist nicht möglich, weil die Kaufprüfung dieselbe Grenze zieht.
  **Was `umschichtungen` zählt** (25.12.2026 geändert): jeden Kauf, der ganz oder zum Teil aus Geld
  bezahlt wurde, das beim Verkauf eines *anderen* Papiers frei geworden ist (`herkunft[]` rechnet
  die Kasse anteilig zu, `umgeschichtet` ist die Summe). Vorher wurde nur die Rotation gezählt, und
  bei den beiden Kassen-Regeln stand in der Oberfläche „kein Geld verschoben“, obwohl ständig
  welches verschoben wurde. Die Rotation zählt jetzt **nicht** mehr beim Verkauf – sonst stünde
  dieselbe Verschiebung zweimal drin. Ablauf: gemeinsame Zeitachse
  aus der **Schnittmenge der Zeitfächer** (seit 25.12.2026, vorher: der rohen Zeitstempel – siehe
  unten) → je Papier Analyse und Kandidatensuche auf dem Lernteil →
  je Papier die Q-Tabellen **einmal** entlang der Achse mitschieben und als Schnappschüsse aufheben
  (sie hängen nur an den Kursen, deshalb lernt keine Strategie zweimal dasselbe) → alle Strategien
  auf dem Lernteil → die beste einmal über den Prüfteil. Verglichen wird mit „gleich verteilt kaufen
  und liegen lassen“. **Ein Korb ist kein Agent**: Im Spiel gehört jeder Agent zu genau einem
  Wertpapier; übernehmbar ist nur die Einstellung je Papier. `BoersenKorbLauf` ist bewusst ohne
  Spielstand, Datenbank und Kursdienst gebaut (die Gebühr kommt als `Func<double,double>` herein),
  damit sich die Geldrechnung für sich allein nachrechnen lässt – mit selbstgebauten Q-Tabellen, die
  immer kaufen oder immer verkaufen, wurde genau das geprüft (Gelderhaltung, Stufengrenze, Gebühren
  auf den Cent, Schwelle der Notbremse von beiden Seiten, Obergrenze gegen Klumpen, Teilverkäufe).
  Oberfläche: Feld 1 des Kauftrainings nimmt eine **Liste** von Papieren (`T.papiere`,
  `korbZeigen()` in `training.js`); bei einem Papier läuft unverändert `TrainingAsync`.
- **Gemeinsame Zeitachse des Korbs: Fächer statt Zeitstempel** (25.12.2026): Verglichen wird der
  Zeitabschnitt, nicht die Sekunde. Jeder Markt hat seine eigene Uhrzeit – die Tageskerze einer
  deutschen Aktie trägt 07:00 UTC, die einer amerikanischen 13:30, die einer Kryptowährung 00:00.
  Auf die Sekunde genau schneiden sich solche Reihen **nie**, und vorher kam dann „zu wenige
  gemeinsame Handelstage“, obwohl beide an genau denselben Tagen gehandelt wurden. Fachbreite:
  bei feinen Takten `takt.KalenderSek`, sonst mindestens ein Kalendertag; mehrere Kerzen in einem
  Fach → die letzte gilt (ersetzt das frühere `GroupBy(k => k.Ts)`). Auch `beginn` wird in Fächern
  bestimmt, sonst verschöbe sich der Start je nach Börsenzeit um Stunden. Übrig bleibt nur, was
  wirklich auseinanderliegt: Wochenenden bei Kryptowährung neben Aktie und die paar Feiertage. Die
  Fehlermeldung nennt jetzt zusätzlich **das Papier mit der kürzesten Reihe**, statt den Nutzer
  blind probieren zu lassen.
- **Verlauf im Kauftraining** (`training.js`, `verlauf*`, seit 25.12.2026): Steht im Ergebnis unter dem Lernteil
  (`#trVerlaufPlatz`, `verlaufEinordnen`), ohne Ergebnis über der Warteschlange. Jede gerechnete
  Runde – einzeln wie Korb – landet in einer Liste unter dem Formular, neueste oben, mit
  Wertsteigerung des Prüfteils, „nur halten“ im selben Zeitraum und dem Unterschied in
  Prozentpunkten (klein darunter der geschönte Lernteil). „Werte laden“ legt die Einstellungen
  zurück ins Formular, dazu CSV, Kopieren und Leeren. Gebaut wie der Verlauf im Taschenrechner
  (`wwwroot/werkzeuge/rechner/app.js`) und wie dieser im `localStorage`
  (`boerse-training-verlauf`, letzte 40) – eine Arbeitsnotiz, kein Teil des Spielstands; wer ein
  Ergebnis aufheben will, nimmt weiterhin „Als Fonds aufheben“.
- **Die Gebühr, mit der gelernt wird** (`GebuehrAnteil(s, betrag)` in `BoersenSpielAgent.cs`): Der
  Q-Lerner lernt nur dann, dass Hin und Her Geld kostet, wenn man ihm die **wirkliche Gebühr seiner
  eigenen Stufe** gibt. Der Parameter ist deshalb Pflicht und muss der Einsatz je Stufe sein – nicht
  der Gesamteinsatz, nicht ein fester Probebetrag. Früher stand dort fest 1000; bei fünf Papieren
  mit 10.000 Einsatz (Stufe 500) hielt der Lerner Handeln für halb so teuer und handelte gemessen
  doppelt so oft. Bei fester Gebühr je Handel ist das der Unterschied zwischen Plus und Minus.
- **Kurs-Analyse** (`Services/Boerse/BoersenKursAnalyse.cs`, eigene Route
  `/boerse/api/agent/kursanalyse`, außerdem in jeder Trainingsantwort als `analyse`): misst am
  Kursverlauf **eines** Wertpapiers die Eigenschaften, die nachwirken, und leitet daraus Startwerte
  ab. Gemessen: mittlere Bewegung je Takt (Median des Betrags) und Jahresschwankung; die Tiefe der
  gewöhnlichen Gegenbewegung (für **jeden** Takt der tiefste Rückfall in den nächsten zehn
  Börsentagen, daraus die Quantile 75 % und 90 %); die Gebührenlast in „Takten gewöhnlicher
  Bewegung“; das Trendmaß (Varianzverhältnis über 5 Takte, >1,15 Trend, <0,85 Rückkehr zum Mittel);
  und wie weit zurück die Schwankung noch zur heutigen passt (Blockvergleich, Grenze ×0,5 bis ×2).
  Abgeleitet: **Verlustgrenze = Dip90** (hinter dem Gewöhnlichen, vor dem Außergewöhnlichen),
  **Lernfenster** aus der passenden Vergangenheit (geklammert auf 80–500 bzw. 400–3000, also auf
  das, wofür `TrainingKurseAsync` ohnehin Vorlauf holt), **Durchgänge** als Richtwert „rund 20 000
  gelernte Takte“, Mindest-Einsatz je Stufe und ein Rat zum Takt, wenn ein Hin und Zurück mehr als
  1,5 Takte Bewegung kostet. **Rendite und Aufwärtsanteil werden angezeigt, gehen aber in keine
  abgeleitete Zahl ein** – die Rendite ist die eine Größe, die sich nicht fortschreiben lässt;
  Schwankung dagegen schon (Volatilitätsclusterung). Gerechnet wird **nur auf dem Lernteil**, sonst
  wäre die Zahl des Prüfteils nichts mehr wert. Die abgeleiteten Einstellungen ersetzen die acht
  festen Kandidaten nicht, sondern treten als drei weitere (abgeleitet, ×0,6, ×1,6) gegen sie an und
  sind überall mit ★ markiert (`Abgeleitet` am Kandidaten, `abgeleitetGewonnen` in der Antwort).
  Oberfläche: Knopf „Erst die Kurse ansehen“ und `analyseBlock()` in `training.js`, Erklärung in
  `index.html` unter „4. Kauftraining“. Geprüft mit einem Rechenprüfstand auf erzeugten Reihen
  (ruhig/unruhig/Trend/Rückkehr/Phasenwechsel/Gebühren/Grenzfälle) – siehe Commit.
- **Probelauf auf alte Kurse** (`BoersenSpielProbelauf.cs`, API `/boerse/api/agent/probelauf`): lässt
  dieselben Sätze über einen frei gewählten vergangenen Zeitraum laufen (`BoersenKurse.VerlaufAsync`
  mit `period1`/`period2`; Takt über `BoersenTakt` – 5m/15m/60m und eigene Stundenzahlen nur für die
  jüngste Vergangenheit, 1d/1wk/1mo und eigene Tageszahlen beliebig weit zurück). Der Knopf
  **„Probelauf“ in der Agententabelle** übernimmt einen angelegten Agenten **vollständig**: Sätze,
  Einsatz, Stufen, Verkaufsanteil, Betriebsart und die Einstellungen beider Lerner (`probeUebernehmen`
  in `agent.js`); das Startguthaben wird so gewählt, dass alle Stufen bezahlbar sind.
  **Kein Blick in die Zukunft:** je Takt wird ein `Kurs`-Schnappschuss nur aus den Kerzen 0..i gebaut
  (Schlusskurs, Tagesveränderung gegen den letzten Schluss eines früheren Tages, 52-Wochen-Hoch/-Tief
  aus dem gesehenen Fenster, Zeitraum-Vergleichskurse per Binärsuche nur in den gesehenen Kerzen),
  damit entscheidet derselbe `AgentSchritt` wie im Ernstfall; gehandelt wird zum Schlusskurs desselben
  Takts. Vor dem gewählten Zeitraum wird so viel Vorlauf geladen, wie der längste Zeitraum-Satz und der
  Lern-Agent brauchen; darin wird nur geschaut, nicht gehandelt. Ergebnis: Endwert, Rendite gegen „nur halten“, größter Rückschlag,
  Treffer je Satz, jeder einzelne Handel mit Begründung, Depotkurve. Ändert und speichert nichts.
- **Rückweg aus dem Probelauf** (`probeHerkunft`, `probeAgent()`, `probeZuAgent()`, `probeAktionen()`
  in `agent.js`): Der Probelauf war eine Sackgasse – der Dialog ist zu, das Ergebnis steht am Ende
  einer langen Seite, die eingestellten Werte stecken nur in den Feldern. Jetzt gibt jede Stelle, die
  `probeFuellen()` aufruft, ein `herkunft`-Päckchen mit (`{id, mode, active}`), und dieselbe
  Knopfleiste steht **zweimal**: unter dem Formular und unter dem Ergebnis. „Agent mit diesen Werten
  anlegen“ öffnet `agentDialog()` mit allem, was im Probelauf steht; sitzt schon ein Agent auf diesem
  Wertpapier (es gibt nur einen je Papier), ändert der Knopf **diesen**, statt einen zweiten
  anzulegen, den der Server ohnehin ablehnen würde.
- **Vorlagen** (`Services/Boerse/BoersenSpielVorlagen.cs`, API `/boerse/api/agent/vorlage` und
  `…/vorlage/loeschen`, Modell `BoersenVorlage` in `BoersenStand.cs`, Oberfläche: Abschnitt
  „Vorlagen“ in `agent.js`): eine gespeicherte **Einstellung ohne Agenten** – Art, Sätze, Einsatz,
  Stufen, Verkaufsanteil, Betriebsart, beide Lerner, dazu Takt, Zeitraum und das Ergebnis des
  Probelaufs als Notiz. Liegt im **Spielstand** (`s.Vorlagen`, kommt mit `/state` als `vorlagen`
  mit), nicht im Browser: Eine Vorlage entsteht meist nach einem Lauf, der gerechnet hat, und darf
  nicht am Gerät hängen. Höchstens 40; **gleicher Name überschreibt**, damit nicht zehn ähnliche
  entstehen. Nichts Gelerntes wird mitgespeichert (`Stand`, `Gelernt`, `Lage`, `Werte` werden
  geleert), und `Lernen.Aktiv` richtet sich immer nach `Typ`. Die Zeile `vorlagenZeile(praefix)`
  steht an drei Stellen („ag“ im Dialog, „pb“ im Probelauf, „tr“ im Kauftraining); **was eine
  Vorlage dort füllt und was gelesen wird, hinterlegt jede Seite selbst** in
  `VORLAGEN[praefix] = { lesen, anwenden }` – deshalb muss keine andere Stelle wissen, wie die
  Felder der jeweiligen Seite heißen. Für Reiter außerhalb von `agent.js` ist das Nötige unter
  `window.vorlagen` ausgelegt (`moeglich`, `zeile`, `verdrahten`, `alle`, `speichern`, `schwelle`);
  `schwelle(saetze, art)` liest eine Schwelle über `SATZBAU` aus fertigen Sätzen, damit niemand
  anfängt, Sätze mit einem eigenen Suchmuster zu zerlegen. Solange `/state` kein Feld `vorlagen`
  liefert (Oberfläche schon live, Serverteil noch nicht ausgeliefert), bleibt die Zeile überall weg
  statt Knöpfe anzubieten, die nur eine Fehlermeldung bringen.
- **„Kann der Server das schon?“** (`BoersenSpiel.Koennen`, im Spielstand als `koennen`, in `app.js`
  die Hilfe `kann(name)`): **wwwroot geht mit dem Merge auf `main` sofort live, der Serverteil erst
  mit `entwicklung.sh deploy`.** In diesem Zwischenraum darf die Seite keine Knöpfe zeigen, hinter
  denen noch nichts steht – sie fragt deshalb nach, statt zu raten (`kann('vorlagen')`,
  `kann('kursanalyse')`, `kann('korbtraining')`, `kann('fonds')`, `kann('seeds')`). Neue
  Namen dort eintragen,
  sobald eine Oberfläche sie braucht; alte nie entfernen.

## Rhythmus-Separierung / Spurtrennung (Stand Dezember 2026)
- Reiter **„🎚️ Rhythmus-Separierung“** `/stemtrennung`, in `_Layout.cshtml` **direkt unter LibreChat**,
  **nur angemeldet**, nicht in der Sitemap. Der Server trennt wirklich: hochladen → prüfen → rechnen →
  Spuren anhören und herunterladen. **Drei Spalten**: ganz links der Verlauf (alle noch
  vorhandenen Trennungen des Kontos mit Datum und Uhrzeit, `col-lg-3`), in der Mitte die
  Einspeisung (`col-lg-4`), rechts Fortschritt und Ausgabe (`col-lg-5`).
- **Dienst** `Services/Stems/`:
  - `StemModelle.cs` – die fünf wählbaren Modelle (BS-Roformer, htdemucs_ft, htdemucs, htdemucs_6s,
    hdemucs_mmi), die deutschen Spurnamen (Vocals→Gesang …) und die drei Ausgabeformate.
  - `StemPruefung.cs` – prüft den **Inhalt**, nicht die Endung: Kopfbytes (RIFF/fLaC/OggS/ftyp/ID3 …)
    und danach `ffprobe` (Tonspur vorhanden? Länge?).
  - `StemAuftraege.cs` – Warteschlange (`SemaphoreSlim(1)`, immer nur ein Lied gleichzeitig),
    startet `audio-separator` als eigenen Prozess mit `nice -n 10` und `taskset`, leerer Umgebung,
    `CUDA_VISIBLE_DEVICES=""` (die Grafikkarte gehört dem Sprachmodell), Zeitgrenze 45 min.
    Der Fortschritt kommt aus den tqdm-Prozentzahlen der Programmausgabe; htdemucs_ft zählt vier Durchgänge.
    `StemAufraeumer` (BackgroundService) räumt alle 15 min und beim Start auf.
- **Grenzen** (Abschnitt `Stems` in appsettings, Standard im Code): 50 MB, 12 Minuten, 6 Stunden
  Aufbewahrung, 20 Aufträge je Konto und Tag, je Konto nur ein Auftrag gleichzeitig, Abbruch unter 5 GB
  freiem Plattenplatz. Kerne `32-47,128-143`, 16 Threads (Website = NUMA 0, Sprachmodell = CPUs 48–95).
- **Handler statt Minimal-API** (`Pages/Stemtrennung/Index.cshtml.cs`): `OnPostStartenAsync` (Upload),
  `OnGetStand`, `OnGetDatei`, `OnPostAbbrechen`, `OnGetVerlauf`. Grund: Razor Pages prüfen das CSRF-Token automatisch,
  `app.UseAntiforgery()` gibt es hier nicht. Klassenattribut `[RequestSizeLimit]` hebt die 30-MB-Grenze an.
  Dateien bekommt nur das Konto, dem der Auftrag gehört.
- **Auf der Platte**: Arbeitsordner `~/.local/share/blueprinthub/stems-arbeit/<Zufall>/` (Eingabe heißt
  immer `eingabe.<endung>`, nie der Name des Nutzers), Modelle in `stems-modelle`, Programm in
  `stems-umgebung`. Entwicklung nutzt `/tmp/blueprinthub-dev/stems-arbeit` (appsettings.Development.json),
  damit ein Testserver nie die Dateien der Produktion anfasst.
- **Einrichtung**: `bash deploy/stems/einrichten.sh` (Umgebung + alle fünf Modelle vorladen).
  Einmalig mit Root nötig: `sudo apt install -y ffmpeg`. Python **3.10**, weil `diffq` (über demucs)
  nur dafür fertige Pakete hat und der Server keinen C-Compiler besitzt.
- **Verlauf** (seit Dezember 2026): `StemAuftraege.Verlauf(benutzer)` liefert alle Aufträge des
  Kontos, der neueste zuerst; `OnGetVerlauf` macht daraus JSON mit **Datum und Uhrzeit**
  (`ToLocalTime()`, einmal im PageModel formatiert – nicht noch einmal im Browser). Die Seite holt
  ihn beim Laden und nach jedem beendeten Auftrag. Ein Klick zeigt die Spuren rechts wieder an;
  `angezeigt` merkt sich dabei, welcher Auftrag rechts steht, damit ein laufender Auftrag die
  Anzeige nicht überschreibt. Weiter zurück als die 6 Stunden Aufbewahrung kann der Verlauf nicht
  reichen – Aufträge leben nur im Arbeitsspeicher.
- **Ton muss aufhören** (`stemtrennung.js`, `tonLoesen`/`tonAnhalten`): ein `<audio>`, das man aus
  der Seite **entfernt, spielt im Browser weiter** – es hängt dann nur noch im Speicher und niemand
  kann es anhalten. Die Spurliste wird deshalb nie mit `leeren()` geräumt, sondern mit
  `spurenRaeumen()` (erst anhalten und `src` lösen, dann entfernen). Dazu `pagehide` und
  `visibilitychange` (Reiter gewechselt, Fenster verkleinert, Desktop-App verlassen) und:
  es spielt immer nur **eine** Spur, wer anfängt hält die anderen an.
- Ganz unten auf der Seite steht zugeklappt weiter die Anleitung für den eigenen Rechner;
  ihre Befehlstexte sind Konstanten im PageModel, Kopier-Knöpfe über `[data-kopieren]` in `site.js`.
- Test `Tests/stems.browser.cjs` (Gruppe „standard“): ohne Einrichtung nur der Hinweis, sonst
  Upload-Prüfung (Textdatei mit .mp3 fliegt raus), echter Durchlauf mit einem selbst erzeugten
  4-Sekunden-WAV, zwei Spuren, Download nur fürs eigene Konto. Dazu der Verlauf (Datum, Uhrzeit,
  Liedname, und er steht wirklich links neben der Einspeisung) und der Ton: nur einer spielt, ein
  entfernter Abspieler schweigt, und beim Verstecken der Seite hört alles auf.

## openDAW (Stand Dezember 2026)
- Reiter **„🎛️ openDAW“** direkt **über** der Rhythmus-Separierung, nur angemeldet, öffnet mit
  `target="_blank"` ein eigenes Fenster. Eine DAW braucht den ganzen Bildschirm.
- `Pages/Daw/Index.cshtml` ist die Rahmenseite: **`Layout = null`** und nur eigenes CSS, dazu eine
  schmale Leiste (Rhythmus-Separierung, Quelltext, zurück) und darunter `/daw/app/` im iframe.
  Kein Bootstrap – das kommt von cdn.jsdelivr.net und würde unter `require-corp` blockiert.
- **Cross-Origin-Isolation ist Pflicht**: openDAW braucht `SharedArrayBuffer`, den gibt der Browser
  nur auf einer isolierten Seite frei. Deshalb setzt eine Middleware in `Program.cs` auf **jeder**
  Antwort unter `/daw` die drei Kopfzeilen (`Services/OpenDawDienst.cs`):
  COOP `same-origin`, COEP `require-corp`, CORP `cross-origin`. Fehlt eine, bleibt die Engine stumm.
  Der Test prüft direkt `window.crossOriginIsolated`.
- **Eigene Sicherheitsrichtlinie für `/daw`**: die Hausregel der Website verbietet jedes Einbetten
  (`frame-ancestors 'none'`) und erlaubt nur `default-src 'self'`. Damit bliebe der iframe leer und
  die Anwendung stumm. Der Block für `/daw` in `Program.cs` setzt daher eigene Werte:
  `frame-ancestors 'self'`, `X-Frame-Options: SAMEORIGIN`, dazu `blob:`, `'unsafe-eval'` und
  `'wasm-unsafe-eval'` (WebAssembly und Plugins), `worker-src blob:` und
  `Permissions-Policy` mit `microphone=(self)`, `midi=(self)`. Gilt **nur** unterhalb von `/daw`.
- **Ausgeliefert** wird ein fertiger Build aus `~/.local/share/blueprinthub/opendaw/app`
  (nicht im Git, Einstellung `OpenDaw:Ordner`). Dazu: eigener `ContentTypeProvider` (`.wasm`,
  `.onnx`) und ein SPA-Rückfall auf `index.html`, weil es den Vite-Entwicklungsserver hier nicht gibt.
- **Anmeldung**: alles unter `/daw` verlangt ein Konto – **außer** `/daw/app/models/…` und
  `/daw/app/fonts/…`, weil openDAW beides mit `credentials: "omit"` holt (`ModelStore.ts`,
  `lib/dom/src/fonts.ts`). Ohne diese zwei Ausnahmen antwortet die Anmeldeseite, und der Browser
  meldet „Invalid font data“ bzw. lädt kein Modell. Beides steht ohnehin frei im Netz.
- **AGPL-3.0**: Wer die Anwendung über das Netz benutzt, hat Anspruch auf den Quelltext samt
  unserer Änderungen. Deshalb liegt `quelltext.tar.gz` neben dem Build und die Leiste bietet ihn an
  (`OnGetQuelltext`). Dieses Angebot nicht entfernen.
- **Sicherung ins Konto** (`/dawwolke`, `Services/DawWolke.cs`, Dezember 2026): openDAW legt
  Projekte sonst nur in den privaten Dateispeicher des Browsers (OPFS, `projects/v1/<uuid>/`) –
  also an einen Browser auf einem Rechner. openDAW bringt dafür selbst „Backup & Sync → Custom
  Server“ mit und liefert eine PHP-Vorlage; diese Seite kann kein PHP, deshalb ist das Protokoll
  in C# nachgebaut. Wichtige Punkte:
  * Endpunkt **`/dawwolke/opendaw.php`** – der Name ist Pflicht, openDAW hängt ihn selbst an
    (`CustomServerDialogs.tsx`, `withFileName`). Aktionen: `alive`, `exists`, `download`, `list`
    (GET) und `delete`, `upload`, `chunk`, `commit` (POST). Angemeldet wird mit dem Kopf
    `X-OpenDAW-Token`, nicht mit dem Anmelde-Plätzchen; gespeichert ist nur der SHA-256-Hash
    (Tabelle `DawWolkeSchluessel`, einer je Konto, wie bei der PC-Brücke).
  * Dateien liegen als **`<Pfad>.bin`**, Ordner als Ordner, unter
    `~/.local/share/blueprinthub/daw-wolke/<Kontonummer>/` (Einstellung `DawWolke:Ordner`,
    Platz `DawWolke:KontingentMb`, Vorgabe 2 GB). `list` gibt die Namen **ohne** `.bin` zurück –
    openDAW sucht darin nach `project.od` und `meta.json`.
  * Pfadregeln wie in der PHP-Vorlage: keine leeren Stücke, keins darf mit einem Punkt beginnen
    (sonst käme man an `.tmp` und `.sessions`), höchstens 200 Zeichen, keine Sonderzeichen.
  * Die Seite liest den Katalog `projects/index.json` und baut für den Download ein
    `.odb`-Bündel (ZIP mit `version`, `uuid` als 16 rohe Bytes, `project.od`, `meta.json`,
    `image.bin`). **Samples sind nicht im Bündel**: in der Sicherung liegen sie als
    `samples/<uuid>.wav`, im Bündel erwartet openDAW je Sample einen Ordner mit `audio.wav`,
    `peaks.bin` und `meta.json` – `peaks.bin` lässt sich auf dem Server nicht berechnen.
  * Die Kennung wird **der Reihe nach** in Bytes umgerechnet (`uuid.ts`, `UUID.parse`);
    `Guid.ToByteArray` würde die ersten drei Felder umdrehen.
  * Der Testserver bekommt in `entwicklung.sh` seinen eigenen Ordner
    (`DawWolke__Ordner="$LAUF/daw-wolke"`), der mit der Test-Datenbank geleert wird – die
    Kontonummern beginnen sonst wieder bei 1 und würden auf echte Ordner zeigen.
- **Bauen**: `bash deploy/opendaw/einrichten.sh`. Das Skript holt den Quelltext und macht alle
  Änderungen selbst – jede ist im Skript begründet und liegt im Quellpaket bei:
  1. `vite.config.ts`: Auslieferungspfad `/daw/app/` statt `/`. **Achtung:** der Pfad steht fest
     im Quelltext, weil turbo eigene Umgebungsvariablen nicht an die Aufgaben durchreicht
     (strenger Umgebungsmodus, `globalEnv` in `turbo.json`) – `OPENDAW_BASE` allein genügt nicht.
  2. Modelladressen in `packages/lib/inference/src/tasks/` → `/daw/app/models/…` (SHA-256-Prüfung
     bleibt, es ist dieselbe Datei), dazu `registry.test.ts`.
  3. Alle Adressen der Klangbibliothek → eigener Server: `OpenWclapAPI` (`/daw/app/wclaps`),
     `OpenSoundfontAPI` (`/daw/app/soundfonts`), `OpenPresetAPI` + `CommunityAPI`
     (`/daw/app/community`), `OpenSampleAPI` (`/daw/app/samples`). Besucherzähler abgeschaltet.
  4. `build-info.json` und die Schriften holte openDAW von der **Wurzel** (`/build-info.json`,
     `/fonts/…`), ebenso Bilder (`/images/…`) und die Sponsorenliste. Alle nehmen jetzt den
     Auslieferungspfad. Fehlt `build-info.json`, bricht `boot.ts` ab und die Seite bleibt leer –
     das ist der erste Verdacht bei „leerer DAW“.
  5. **Der Router**: `packages/lib/jsx/src/routes.ts` verglich seine Routen (`/`, `/preferences`,
     …) direkt mit `location.pathname`. Bei uns steht dort `/daw/app/…`, also zeigte openDAW nur
     seine eigene große **404**. `routeInnen`/`routeAussen` rechnen den Pfad an genau einer Stelle
     um, `LocalLink` benutzt dieselbe Umrechnung für das `href`-Attribut. **Die Basis darf nicht
     festgeschrieben werden**: dieselbe Bibliothek benutzen die Handbücher unter `/manuals`, und
     dort darf nichts vorangestellt werden. `RouteBasis()` liest sie deshalb aus `location`.
  6. `ui/manuals.ts` (`openManual`): die Gerätemenüs geben ihren Handbuchpfad **ohne** führenden
     Schrägstrich an (`manuals/devices/audio/delay`). Bei openDAW liegt die Anwendung unter `/`,
     da stimmt das; bei uns wäre es `/daw/app/manuals/…`. Jetzt wird ein `/` vorangesetzt.
  Danach lädt es die ONNX-Modelle (~580 MB), spiegelt Plugins und Bibliothek, baut und packt den
  Quelltext. `CI=true` darf beim Bauen **nicht** gesetzt sein, sonst setzt Vite einen falschen Pfad.
- **Voraussetzungen auf dem Server**: Node ≥ 23 (liegt unter `~/.local/share/blueprinthub/node`),
  Rust über rustup mit `wasm32-unknown-unknown` + nightly/rust-src, **und ein C-Compiler**
  (`build-essential`): die Build-Skripte von `libm`/`compiler_builtins` werden für den Host gebaut.
  Ohne Compiler bricht `@opendaw/studio-core-wasm` mit „linker `cc` not found“ ab.
- **WebCLAP-Plugins** (`deploy/opendaw/plugins-spiegeln.py`): zwölf Plugins liegen bei uns, zu
  sehen im WebCLAP-Gerät unter *Load Plugin → Cloud → Ordner → Name* (96 MB):
  Basics (Signalsmith), ZL Inflator, Prism, Spectral Stretch, TapElectric, ZL Loudness Match,
  Six Sines, Pro54, OB-Xf, Odin2, Surge XT, coopiano. Dateiform: `<uuid>.wclap` (gepackt, ohne
  `.gz` im Namen) plus `index.json` daneben. **Die UUID nie ändern** – daran erkennt openDAW ein
  Plugin in alten Projekten. Lizenz- und Quellenangaben stehen im Katalog und zeigt die Oberfläche
  an (MIT, GPL-3.0, AGPL-3.0). `.wclap` braucht einen Eintrag im `ContentTypeProvider`.
- **Klangbibliothek** (`deploy/opendaw/bibliothek-spiegeln.py`): gespiegelt sind 7 Soundfonts
  (109 MB, CC0/GPLv3) und 98 Presets (CC-BY-SA-4.0 / CC0-1.0, darunter die Kategorie *Keys*).
  **Nicht** gespiegelt sind die ~1756 Samples (~3 GB, **keine Lizenzangabe** im Katalog) sowie
  Gemeinschafts-Skripte und -Plugins (fremder Programmcode); dafür liegen leere Kataloge, damit die
  Oberfläche eine leere Liste zeigt statt einer Fehlermeldung. Eigene Dateien lassen sich jederzeit
  von der Festplatte hineinziehen – genau dafür ist die Rhythmus-Separierung daneben.
- **Warum gespiegelt und nicht durchgelassen**: `assets.opendaw.studio` schickt
  `access-control-allow-origin` **nur** für `https://opendaw.studio`. Von unserer Adresse aus blockt
  der Browser jede Anfrage dorthin, gleich welche Richtlinie wir setzen. Entweder liegt es bei uns,
  oder es gibt es nicht. Deshalb auch: Soundfonts heißen nur nach ihrer UUID (**ohne Endung**) und
  Presets enden auf `.odp` – die Auslieferung unter `/daw/app` braucht daher
  `ServeUnknownFileTypes = true`, sonst fängt der SPA-Rückfall sie ab und liefert `index.html`.
- **Zwei fremde Adressen bleiben erlaubt**, beide auf der Infoseite und beide ohne Anmeldedaten:
  `api.github.com` (Liste der Mitwirkenden) und `avatars.githubusercontent.com` (deren Bilder,
  GitHub erlaubt sie ausdrücklich für fremde Seiten). Die Nennung der Urheber gehört zur AGPL.
- Noch offen: Tempoerkennung (TempoCNN müsste erst mit TensorFlow nach ONNX gewandelt werden).
  Die Online-Dienste von openDAW (Wettbewerbe, Musik teilen, gemeinsame Räume, SoundCloud) laufen
  weiter gegen `api.opendaw.studio` und funktionieren hier nicht – lokales Arbeiten ist unberührt.
- **Handbücher unter `/manuals`** (seit Dezember 2026): eine eigene kleine Anwendung im selben
  Quelltext (`packages/app/manual`). Der Pfad ist **nicht frei gewählt** – openDAW verweist in sich
  fest auf `/manuals/…`: das Fragezeichen im Seitenkopf, „Visit … Manual“ in jedem Gerätemenü, die
  Hinweise in der Fußzeile („High output latency“ → `/manuals/latency`), die Kacheln auf der
  Startseite. Liegen die Handbücher dort, stimmen all diese Verweise von selbst; jede andere Stelle
  hätte hunderte Änderungen am Quelltext bedeutet. Pfade und Ordner: `OpenDawDienst.HandbuchPfad`
  und `HandbuchOrdner` (`…/opendaw/manuals`), kopiert am Ende von `einrichten.sh`.
  - Jede Seite liegt **zweimal** da: als fertiges HTML (`latency.html`, für den ersten Aufruf) und
    als Markdown (`latency.md`), das die Anwendung beim Weiterklicken selbst nachlädt
    (`ManualPage.tsx`). `.md` braucht einen Eintrag im `ContentTypeProvider`.
  - Die Adressen haben **keine Endung** (`/manuals/latency`), auf der Platte liegt `latency.html`.
    Beim Entwickeln macht das ein Vite-Plugin, im Betrieb eine eigene Middleware in `Program.cs`.
    Unbekannte Seiten bleiben 404 (kein SPA-Rückfall wie unter `/daw/app`).
  - **Eigene Sicherheitsrichtlinie**: keine Isolation nötig (kein `SharedArrayBuffer`), aber auch
    nichts von fremden Servern – also `script-src 'self'`, ohne die CDN-Freigabe der Hausregel,
    `frame-ancestors 'none'`. Steht in `Program.cs` direkt hinter dem Block für `/daw`.
  - **Anmeldung** wie unter `/daw`, Ausnahme nur `/manuals/fonts/…` (`credentials: "omit"`).
  - Die Leiste der Rahmenseite zeigt „📖 Handbuch“ mit `target="manuals"` – demselben Fenster,
    das openDAW selbst benutzt.
- Test `Tests/opendaw.browser.cjs` (Gruppe „standard“): Anmeldepflicht, Reiterfolge, die drei
  Kopfzeilen, `crossOriginIsolated`, SPA-Rückfall, `build-info.json`, Modell, Plugin-Katalog samt
  einem echten `.wclap`, Soundfont ohne Endung, Presets, die leeren Kataloge und das Quellpaket –
  alles vom eigenen Server. Dazu prüft er, dass die Arbeitsfläche erscheint (**nicht** die
  404-Seite) und dass die drei Schriften geladen sind; ohne Build nur der Hinweis. Für die
  Handbücher: Anmeldepflicht, Startseite, `/manuals/latency` und eine verschachtelte Geräteseite,
  das Markdown daneben, 404 bei Unbekanntem, der Verweis in der Leiste und ein echter Klick im
  Handbuch (er darf **nicht** nach `/daw/app/manuals/…` führen).

## Foto retten, Bild bearbeiten, Universum (Stand 17. Dezember 2026)

Drei Reiter in der Gruppe „Bilder & Software“ der Seitenleiste. Der Grundgedanke dahinter:
**Ein Programm kann sich jeder selbst herunterladen – was nur der Server kann, ist einen guten
Start mit vielen Dateien mitliefern.** Danach ist entschieden, was gehostet und was verlinkt wird.

### 🖼️ Foto retten (`/fotoretten`)
- `Pages/FotoRetten/`, `Services/FotoRettenDienst.cs`, `wwwroot/js/fotoretten.js`.
- **Nichts wird hochgeladen.** Laufzeit (onnxruntime-web) und Modelle (ONNX) liegen auf dem
  Server, gerechnet wird im Browser des Besuchers. Deshalb keine Warteschlange, keine
  Kernbegrenzung, keine Grenze für gleichzeitige Nutzer – der Server liefert nur Dateien aus.
- Dateien außerhalb von Git in `~/.local/share/blueprinthub/fotoretten`
  (`laufzeit/`, `modelle/`, `modelle.json`), Einstellung `FotoRetten:Ordner`.
  Ausgeliefert unter `/fotoretten/dateien` mit einem Tag Zwischenspeicher.
- **`modelle.json` steuert alles**: Welche Schritte es gibt, welche Datei dazugehört und wie
  sie zu füttern ist (Bildgröße, Wertebereich, Art der Ausgabe). Ein Modell austauschen oder
  nachjustieren geht damit **ohne** JavaScript-Änderung. Fehlt eine Datei, fehlt der Knopf.
- **CSP**: `/fotoretten` bekommt in der Hausregel zusätzlich `'wasm-unsafe-eval'` und
  `worker-src 'self' blob:` – ohne beides lässt der Browser kein WebAssembly übersetzen.
- Fünf Schritte, alle eingerichtet (zusammen 398 MB):

  | Schritt | Modell | Lizenz |
  |---|---|---|
  | Kratzer | Microsoft-Kratzererkennung → MI-GAN (zwei Stufen) | MIT |
  | Rauschen | SCUNet (`color_real_psnr`) | Apache-2.0 |
  | Vergrößern | Real-ESRGAN general x4v3 | BSD-3 |
  | Gesichter | RestoreFormer++ (int8) | Apache-2.0 |
  | Einfärben | DDColor tiny | Apache-2.0 |

- **GFPGAN und CodeFormer fehlen mit Absicht** – trotz Apache-Etikett hängen sie an NVIDIA-
  bzw. S-Lab-Bedingungen, beide nur nicht kommerziell. RestoreFormer++ kann dasselbe unter
  Apache-2.0. Aus demselben Grund **kein LaMa**: die Gewichte `big-lama` stehen unter
  CC BY-NC-SA, auch wenn einzelne Weiterverteiler sie als Apache ausweisen. MI-GAN ist MIT
  und kommt vom Autor selbst.
- **Die Werte in `modelle.json` sind gemessen, nicht geraten**: Name, Datentyp und Form jedes
  Ein- und Ausgangs stehen in der ONNX-Datei selbst und wurden dort ausgelesen. Daher weiß die
  Seite z. B., dass die Kratzererkennung **ein Graustufenbild** will (`[1,1,h,w]`), MI-GAN
  **uint8** statt float, RestoreFormer++ seinen Bildausgang `2701` nennt und SCUNet Kanten
  braucht, die durch 64 teilbar sind.
- Besonderheit Einfärben: DDColor liefert nur die beiden Farbkanäle in 512×512 zurück. Das
  JavaScript zieht sie weich auf die volle Größe und setzt sie mit der **Original-Helligkeit**
  zusammen (sRGB↔Lab im Browser gerechnet) – so bleibt jedes Korn des alten Fotos erhalten.
- **Drei Knopfgruppen, bewusst in dieser Reihenfolge** – harmlos oben, erfindend unten:

  | Gruppe | Knöpfe | Datei | Lädt nach |
  |---|---|---|---|
  | Gerade & klar | drehen, zuschneiden, Tonwerte, Weißabgleich, nachschärfen | `fotoretten-werkzeuge.js` | **nichts** |
  | Scan retten | gerade rücken, **entzerren**, lokaler Kontrast, Staub entfernen | `fotoretten-opencv.js` | opencv.js, 13 MB |
  | Automatisch | die fünf Modelle + „Vergrößern (sanft)“ | `fotoretten.js`, `fotoretten-upscaler.js` | Modelle bzw. 2,4 MB |

- Die ersten beiden Gruppen **erfinden nichts** – es ist Rechnung. Das steht auch so an der
  Gruppenüberschrift, damit niemand „Gesichter schärfen“ für eine Wiederherstellung hält.
- Die handfesten Werkzeuge gehen **auch ohne eingerichtete Modelle**. Der Warnhinweis oben auf
  der Seite sagt das ausdrücklich, sonst hält man die ganze Seite für kaputt.
- **Erweiterbar über `window.FotoRetten`** (in `fotoretten.js`): `leinwand()`, `anwenden()`,
  `arbeitAn/aus()`, `sagen()`, `skriptLaden()`, `neueLeinwand()`. Zusatzwerkzeuge fassen die
  Leinwand nur hierüber an, damit „Schritt zurück“ und „Original zeigen“ weiter stimmen.
- **Nichts wird im Voraus geladen.** Jede große Datei kommt erst beim Klick auf ihren Knopf.
  Wer nur zuschneidet, lädt kein einziges Megabyte.
- Bei OpenCV muss jede `Mat` von Hand freigegeben werden, sonst läuft der WebAssembly-Speicher
  nach wenigen Bildern voll – dafür gibt es `mitAufraeumen()` mit `try/finally`.
- Warum zwei Vergrößerungen: Real-ESRGAN (ONNX) holt mehr heraus und erfindet mehr;
  ESRGAN-slim (Upscaler.js) bleibt näher am Original – besser für Dokumente und Pläne.
- **Kratzererkennung läuft auf „wasm“, nicht auf der Grafikkarte** (seit 17.12.2026, in
  `modelle.json` als `"rechner": ["wasm"]` beim Schritt selbst, nicht nur beim Füllen). Ihre
  Gewichte sind **fp16** – 71,7 MB der 71,9 MB der Datei; jedes andere Modell hier ist fp32
  oder int8. Halbgenaue Zahlen rechnet WebGPU nur mit der Zusatzfähigkeit `shader-f16`, die
  viele Grafikkarten und Browser nicht haben. Fehlt sie, bleibt
  `InferenceSession.create` im Inneren von onnxruntime-web hängen: kein Fehler, kein Ergebnis,
  auf der Seite stand endlos „Das Modell wird vorbereitet …“. Zusätzlich hat `sitzungHolen` in
  `fotoretten.js` jetzt eine **Frist von 120 s** (`mitFrist`) und versucht es danach ohne
  Grafikkarte noch einmal – damit kann kein Schritt mehr endlos hängen.
- **🔲 Entzerren** (`fotoretten-opencv.js`): vier Punkte liegen über dem Bild, man zieht sie
  auf die Ecken des Blattes (oder tippt eine Ecke an – der nächstgelegene Punkt springt hin),
  dann rechnet `warpPerspective` die Schrägsicht heraus. Die Punkte werden **relativ**
  gemerkt (0–1), damit sie auch nach einer Fensteränderung stimmen; `eckenOrdnen()` sortiert
  sie vor dem Rechnen auf links oben → rechts oben → rechts unten → links unten, sonst
  spiegelt oder faltet ein vertauschtes Paar das Bild. Zielgröße ist jeweils die **längere**
  der gegenüberliegenden Kanten, damit die Auflösung der näheren Seite erhalten bleibt.
  Unterschied zu „Gerade rücken“: dort wird nur gedreht, hier die Perspektive korrigiert.
- **🪄 Gegenstand entfernen** (`fotoretten-sam.js`): SlimSAM über transformers.js sucht den
  Umriss zu angetippten Stellen, MI-GAN füllt die Stelle – dasselbe Modell wie beim
  Kratzerfüllen, angesprochen über `FotoRetten.stelleErsetzen()`. Das Bild wird einmal
  „verstanden“ (Einbettung, teuer), jeder weitere Tipp kostet dann fast nichts.
  SlimSAM quantisiert: 13 MB statt 54. Rechtsklick nimmt etwas aus der Auswahl heraus.
- **TIFF, HEIC, AVIF öffnen** (`fotoretten-formate.js`): wasm-vips, aber nur als Türöffner –
  es springt erst an, wenn `createImageBitmap` die Datei nicht lesen kann. Rechnet CMYK nach
  sRGB um (Druckvorstufen-Scans) und verkleinert über 8000 Punkte Kantenlänge beim Öffnen.
  Angemeldet über `FotoRetten.umwandlerSetzen()`.
- **Kreuzherkunfts-Isolation**: `/fotoretten` sendet COOP/COEP (siehe `Program.cs`). Ohne sie
  rechnet onnxruntime-web mit **einem** Faden – gemessen 20,7 s statt 6,0 s für die
  Kratzererkennung – und wasm-vips startet gar nicht. Das hängt daran, dass
  `cdn.jsdelivr.net` eine CORP-Kopfzeile sendet; eine zweite fremde Quelle im Layout ohne
  CORP würde auf dieser Seite stumm bleiben.
- **Stolperfallen, alle einmal hineingetreten** (17.12.2026, nach dem ersten echten Einsatz):
  - Die Seite stand hinter der Anmeldung. Razor Pages verlangt hier grundsätzlich ein Konto;
    Gästeseiten müssen in `Program.cs` mit `AllowAnonymousToPage` eingetragen werden. Das gilt
    für jede neue öffentliche Seite.
  - `post_process_masks` von transformers.js liefert einen **Tensor**, kein Bild: Form
    `[1, 3, Höhe, Breite]`, und die drei Vorschläge liegen **hintereinander**, nicht
    verschränkt. Verschränkt gelesen kommt eine leere Auswahl heraus.
  - Upscaler.js will den Modellpfad unter `_internals.path`, nicht oben im Objekt.
  - opencv.js meldet sich je nach Bauart als Versprechen oder über
    `onRuntimeInitialized` – beides abfangen.
  - transformers.js braucht **seine eigene** onnxruntime-Fassung (1.31.0-dev gegen unsere
    1.31.1), deshalb der eigene Ordner `transformers/ort/`.
- **Ladegrößen stehen auf den Knöpfen**, und beim Laden zählt die Anzeige die Megabyte mit.
  Kratzer entfernen ist 99 MB (72 Erkennung + 27 Füllen), Einfärben 116 MB – ohne Anzeige
  sieht der erste Klick wie ein Absturz aus. WebGPU wird nur angefordert, wenn der Browser
  es kennt, sonst lädt die Rechenbibliothek 29 MB statt 15 für nichts.
- Einrichten: `bash deploy/fotoretten/einrichten.sh`. Das Skript holt onnxruntime-web aus npm
  (kein CDN) und die Modelle über die Hugging-Face-Schnittstelle und schreibt `modelle.json`.

### ✏️ Bild bearbeiten (`/bildbearbeiten`)
- `Pages/BildBearbeiten/`, `Services/PhotoCraftDienst.cs`. Fertiger Build aus
  `~/.local/share/blueprinthub/photocraft/app` (Einstellung `PhotoCraft:Ordner`), Rahmenseite
  ohne Layout, iframe auf `/bildbearbeiten/app/`.
- Warum PhotoCraft und nicht miniPaint: Es ist der einzige selbst hostbare Browser-Editor mit
  echten Reparaturwerkzeugen (Bereichsreparatur-Pinsel, Reparaturpinsel, Ausbessern,
  Inhaltsbasiert verschieben) und mit PSD. Lizenz MIT oder Apache-2.0 – **keine**
  Offenlegungspflicht wie bei openDAW, aber der Lizenztext muss mit (`lizenz.txt`, dazu
  `LICENSE-*`, `NOTICE` und `ATTRIBUTION.md` neben der Anwendung).
- **Das Paket bringt eine `HOSTING.md` mit – sie ist die Vorgabe, nicht openDAW.** Vier Punkte
  weichen deshalb bewusst von `/daw` ab:
  1. **Keine COOP/COEP.** PhotoCraft benutzt keinen SharedArrayBuffer. Wer sie trotzdem setzt,
     handelt sich nur CORP-Pflichten für jede Datei ein.
  2. **Kein Rückfall auf `index.html`.** Fehlende Dateien sollen 404 ergeben, sonst verdeckt
     der Rückfall eine unvollständige Einrichtung. **Aber `UseDefaultFiles` braucht es
     trotzdem** (seit 17.12.2026): Der iframe zeigt auf `/bildbearbeiten/app/`, also auf einen
     Ordner. `UseStaticFiles` liefert für einen Ordner nichts aus, die Anfrage fiel in die
     Razor-Pipeline und endete bei der Anmeldung (angemeldet: 404) – im Rahmen blieb eine
     leere Fläche. `UseDefaultFiles` schreibt nur diesen einen Pfad auf `index.html` um; alles
     andere ergibt weiter 404. Dazu eine Umleitung von `/bildbearbeiten/app` auf denselben
     Pfad mit Schrägstrich.
  3. **`ServeUnknownFileTypes = true`** mit `application/octet-stream`. Die WebAssembly kommt
     als `app/*.part-aa` – eine Endung, die kein Server kennt. Ohne das antwortet ASP.NET mit
     404 und nichts startet. Unverändert ausliefern ist richtig: die Teile sind schon gepackt,
     die Seite packt sie selbst wieder aus.
  4. **Zwischenspeicher gemischt**: ewig für Dateien mit Prüfsumme im Namen, `no-cache` für
     `index.html`, `app/photocraft-web.js` und `app/parts.txt`.
- Die zwei Fragen von vorher sind **geklärt** (HOSTING.md, Fassung 0.24.6): Öffnen läuft über
  den Dateiauswahl-Dialog des Browsers, Speichern und Exportieren als Download – alles auf dem
  Gerät des Besuchers, kein Speicher auf dem Server. Und ohne WebGPU weicht die Anwendung auf
  WebGL2 aus, `?webgl` erzwingt das. **Aber: keine Absturzsicherung, kein Zwischenspeichern.**
  Wer die Seite neu lädt, verliert seine Arbeit – das gehört auf die Seite geschrieben.
- Einrichten: `bash deploy/photocraft/einrichten.sh` (holt `photocraft-web-*.zip` der neuesten
  Veröffentlichung, entpackt mit Python, falls `unzip` fehlt – auf diesem Server fehlt es).

### 🌌 Universum (`/universum`)
- `Pages/Universum/` – eine reine Linksammlung, die Einträge stehen als Listen im Seitenmodell.
- Zwei Teile: „Im Browser nutzen“ (zuerst **Photopea**) und „PC einrichten – quelloffene
  Software“ (zuerst **LibreOffice**).
- **Nichts wird eingebettet**, nur verlinkt – wie im Nachrichtenreiter. Ein eingebetteter
  Fremddienst würde die IP jedes Besuchers schon beim Seitenaufruf abfließen lassen und die
  CSP aufweichen. Alle Verweise mit `target="_blank" rel="noopener noreferrer"` und immer auf
  die offizielle Projektseite, nie auf einen Weiterverteiler.
- Photopea steht oben, weil es als einziger Dienst seiner Art kostenlos, ohne Konto und ohne
  Hochladen arbeitet („never leave your device“). Es ist nicht quelloffen – das steht dabei.

## Große Modelle von der M.2 (Stand 17. Dezember 2026)

- Auf `/srv/models` (eigene 2-TB-M.2) liegen drei sehr große Modelle. Eingebunden in
  `deploy/server/modellwechsel.py` (MODELS), `Services/ModellBetrieb.cs` (Kurzname je
  Modell-ID) und `deploy/librechat/librechat.yaml`.
  | Kurzname | Modell | Größe | in LibreChat? |
  |---|---|---|---|
  | `qwen235b` | Qwen3-235B-A22B Instruct 2507, UD-Q3_K_XL | 97 GiB | ja |
  | `kimi1t` | Kimi K2 Thinking 1T-A32B, UD-Q2_K_XL | 360 GiB | ja |
  | `qwen38` | Qwen3.8 2.4T-A95B, UD-Q1_0 | 370 GiB | **nein** |
- **Qwen3.8 läuft auf diesem Server nicht, und ein neueres Abbild ändert das nicht.** Die
  Datei benutzt den ggml-Datentyp **66**. Das Abbild `rocm-633` lehnt ihn ab
  (`invalid ggml type 66. should be in [0, 44)`), das am selben Tag gebaute `rocm-727`
  (llama.cpp Bau 13436) kennt ihn als Nummer, aber ohne Umsetzung
  (`type 66 ((null)) … not a multiple of block size (0)`) – beides selbst ausprobiert.
  Unsloth nennt den Typ **Q1_0** (UD-IQ1_XXXS, 1,1875 Bit) und verlangt dafür den eigenen
  Zweig `iq1-narrow` (github.com/unslothai/llama.cpp, PR 61), der nicht im offiziellen
  llama.cpp steckt. Für die **Radeon VII (gfx906)** gibt es nur fremde Abbilder
  (`mxxm/llama-cpp-gfx906`, weil AMD gfx906 fallen gelassen hat); niemand baut daraus den
  Unsloth-Zweig. Dazu nennt Unsloth **mindestens 450 GB Arbeitsspeicher** – der Server hat
  152 GB. Qwen3-235B und Kimi K2 benutzen nur bekannte Datentypen (nachgeprüft). Wer es
  trotzdem versuchen will, braucht ein anderes Quantisat (UD-IQ1_S, 508 GB, Standardtypen).
- **Das Abbild nicht leichtfertig wechseln.** `validate()` bindet `~/rocblas-633/library` in
  den Container – eine rocBLAS-Bibliothek passend zu ROCm 6.3.3. Ein ROCm-7-Abbild bräuchte
  auch eine neue rocBLAS; `IMAGE` ist absichtlich eine Prüfsumme, keine Marke.
- **Kimi und Qwen3.8 sind größer als der ganze Arbeitsspeicher** (152 GB). llama.cpp bildet
  die Datei in den Speicher ein (mmap) und holt beim Rechnen nur die gebrauchten Teile von der
  SSD. Das geht nur, weil je Token wenige Experten aktiv sind, kostet aber Tempo.
- **Qwen3-235B läuft (17.12.2026, vom Betreiber bestätigt: „läuft gut in einer noch angenehm
  langsamen Geschwindigkeit").** Geladen in gut 2 Minuten, 235 093 634 560 Parameter,
  Kontext 16384 von möglichen 262144, `-ngl 99 -ncmoe 94 -t 24`. **Grafikspeicher im Leerlauf
  nur 8,7 GB von 17,2 GB** – rechnerisch wäre also Platz für etwa acht weitere Expertenlagen
  auf der Karte (kleineres `ncmoe`) oder mehr Kontext. Vorsicht bei der Auslegung: Bei den
  anderen Modellen füllte sich der Grafikspeicher während langer Eingaben ohnehin auf ~17,1 GB
  (Speicherpool), die 8,5 GB sind also nicht sicher frei. Vor einer Änderung messen.
- Alle drei stehen auf `"mems": "0,1"`, allen Experten auf der CPU und **Kontext 16384** – bei
  Kimi K2 sind das weiterhin **Schätzungen aus den GGUF-Kopfdaten, nicht gemessen**. Nach dem ersten gelungenen
  Laden gehören die wirklichen Werte dorthin, der bisherige Satz nach `frueher` (sonst
  verweigert der Wechsler den Neustart), und die Kontextgröße muss in `librechat.yaml`
  (`tokenConfig`) dieselbe sein.
- **`ladefrist` und `test_timeout`** sind neu je Modell einstellbar: Die üblichen 20 Minuten
  bis „bereit" und 300 s für die Testantwort reichen bei zweistelligen Gigabyte von der SSD
  nicht (qwen235b 40 min, kimi1t und qwen38 90 min).
- **Prüfmanifest:** `modellwechsel.py` verlangt neben der GGUF ein `manifest.json` im
  Modellordner. Die drei kamen nicht über `modelle-herunterladen.py`, sondern über
  `~/.local/share/blueprinthub/modelle-laden/laden.sh`. `deploy/server/manifest-aus-liste.py`
  macht aus dessen `<name>.json` dasselbe Manifest (`--alle`, `--pruefen`).
- **Ein gescheiterter Wechsel sperrt nicht mehr die ganze KI.** Vorher schrieb der Rückfall
  immer `"phase": "fehlgeschlagen"` in `wechsel.json`, und `ModellBetrieb.StatusPruefenAsync`
  weist bei jeder Phase außer `bereit`/`erfolgreich` **jede** Anfrage ab – auch die an das
  alte Modell, das sauber wieder lief. Jetzt prüft `rueckfall_bestaetigen()` nach, ob das alte
  Modell wirklich wieder antwortet (kurze Frist von 300 s, es lief ja eben noch), und
  vermerkt dann `bereit`. Besteht es die Prüfung nicht, bleibt es bei `fehlgeschlagen`.
  Zum Lösen von Hand: `python3 deploy/server/modellwechsel.py neustart`.

## Pläne – Planbibliothek und Planbetrachter (Stand 17. Dezember 2026)

- `Pages/Plaene/Index.cshtml` (Übersicht), `Pages/Plaene/Betrachter.cshtml` (ein Bauwerk),
  `Services/PlanBibliothek.cs`, `wwwroot/js/planbetrachter.js`, CSS-Block `.plan-*` am Ende
  von `site.css`. Ohne Anmeldung (`AllowAnonymousToPage` für beide Seiten in `Program.cs`).
  Der Betrachter läuft auf der **breiten** Seite (`breiteSeite` im `_Layout`), sonst wäre ein
  Grundriss in der 56rem-Spalte unlesbar.
- **Woher die Pläne kommen:** Historic American Buildings Survey (HABS) der Library of
  Congress, geholt über **Wikimedia Commons**. Die Blätter sind Werke der US-Bundesregierung
  und gemeinfrei. Nicht über loc.gov: deren Schnittstelle liegt hinter einem
  Cloudflare-Schutz und weist automatische Abfragen mit 403 ab (geprüft 17.12.2026).
- **Warum HABS und nichts anderes:** Es ist die einzige große Sammlung, in der zu jedem
  Bauwerk **Pläne und Fotos desselben Hauses** liegen – und die Dateinamen auf Commons sind so
  regelmäßig, dass sich beides automatisch zusammenfinden lässt:
  `<Name>, <Adresse>, <Ort>, <Kreis>, <ST> HABS <Kennung> (sheet 3 of 17).tif` für ein Blatt,
  derselbe Anfang plus laufender Nummer für eine Aufnahme. Ein Aufruf von
  `list=allimages&aiprefix=…` liefert deshalb alles zu einem Haus auf einmal.
- **Einrichten:** `bash deploy/plaene/einrichten.sh` (ruft `deploy/plaene/holen.py`). Vorgabe
  36 Bauwerke, 8 Blätter und 3 Aufnahmen je Bauwerk, rund 450 MB. Argumente: `--anzahl`,
  `--blaetter`, `--fotos`, `--staaten`, `--breite`, `--pause`. Ein zweiter Lauf lädt nur, was
  fehlt. Commons rechnet die TIFF-Scans selbst in JPEG um (`iiurlwidth`), wir laden also keine
  100-MB-TIFFs. **Eine Sekunde Pause zwischen den Aufrufen ist Pflicht** – mit 0,2 s antwortet
  Commons nach kurzer Zeit mit 429; das Skript gibt bei 429 nach `Retry-After` nach.
- **Wo die Dateien liegen:** `~/.local/share/blueprinthub/plaene` (Einstellung `Plaene:Ordner`),
  mit `bilder/habs/<schluessel>/` und `plaene.json`. **Nicht in Git** – wie „Foto retten“ und
  PhotoCraft. Ausgeliefert unter `/plaene/bilder` mit 30 Tagen Zwischenspeicher. Fehlt der
  Ordner, zeigt die Seite einen Hinweis statt einer Fehlermeldung.
- **plaene.json** hat `sammlungen` (heute nur `habs`: Name, Herausgeber, Lizenz, Text) und
  `gebaeude` (Schlüssel, Name, Ort, Landkreis, Bundesstaat, Adresse, Kennung, Datierung,
  Beteiligte, Lizenz, `vorschau`, `blaetter[]`, `fotos[]`). Dass `sammlungen` eine Liste von
  Sammlungen ist und kein fester Eintrag, ist Absicht: TU Berlin (CC0), Swiss Dwellings und
  buildingSMART (beide CC BY 4.0) sind geprüft und könnten später danebengestellt werden.
- **Der Betrachter** rechnet nichts auf dem Server. `planbetrachter.js` setzt
  `transform: translate(...) scale(...)` auf das `<img>`; Ziehen über Zeigerereignisse (Maus
  und Finger in einem Weg), zwei Finger zoomen, Mausrad zoomt um den Zeiger herum, Doppelklick
  wechselt zwischen „ganz zeigen“ und dreifach. `?blatt=7` ist teilbar und wird beim Blättern
  nachgezogen.

## Musik erzeugen (Stand 11. Dezember 2026)

- Reiter **„🎼 Musik erzeugen“** `/musik`, in `_Layout.cshtml` **direkt über** der
  Rhythmus-Separierung (`musikAktiv`, `#nav-musik`). Nur angemeldet (globale Fallback-Policy).
- Aufbau wie die Spurtrennung: links Verlauf mit Datum und Uhrzeit, Mitte die Einstellungen,
  rechts Fortschritt und Ergebnis. Gerechnet wird als Hintergrundauftrag, weil Cloudflare jede
  Anfrage nach 100 s abbricht; `musik.js` fragt alle 2 s `?handler=Stand` ab.
- **Modell:** ACE-Step 1.5 **XL-Turbo** (4 Mrd.), 8 Rechenschritte. Die beiden anderen
  XL-Fassungen stehen in `MusikModelle.Spaeter` – sie bräuchten 32–64 Schritte und damit ein
  Vielfaches der Zeit; eingerichtet sind ihre Modelldateien nicht.
- **Gemessen auf dieser Karte** (Radeon VII, gfx906, 16 GB, bfloat16): 60 s Musik in 78,5 s,
  180 s Musik in 133,6 s, VRAM-Spitze 13,8 GB. Ein längeres Lied entsteht also schneller als
  es dauert. Daraus kommt die Schätzung in `MusikModelle.SchaetzungSekunden`; was über der
  Zeitgrenze (`Musik:ZeitgrenzeMinuten`, Vorgabe 45) liegt, wird **vorher** abgelehnt statt
  nach einer halben Stunde abgebrochen – die Lehre aus der Spurtrennung.
- **Sporadisches Brummen – darum rechnet erzeugen.py nach**: dieselben Einstellungen liefern
  meist Musik, manchmal eine Datei, in der fast alle Energie unter 100 Hz liegt. Beim Umbau
  eines hochgeladenen Liedes war es am 11.12.2026 etwa **jedes zweite** Ergebnis. Gemessen:
  erster Lauf 100 % unter 100 Hz, zweiter Lauf mit neuem Startwert 60 % unter / 12 % über
  500 Hz und einwandfrei – es hängt also am **Startwert**, nicht an der Aufgabe. `erzeugen.py`
  prüft deshalb jedes Ergebnis selbst (`klang_messen`: Energieanteile per rfft) und rechnet bis
  zu **viermal** mit neuem Startwert neu, statt den Auftrag scheitern zu lassen. Nur wenn alle
  vier brummen, steht in `ergebnis.json` `ok:false` samt `meldung`, und die Website zeigt genau
  diese Meldung (`MeldungAusErgebnis`). **Die Zeitgrenze kennt den Faktor**: `Schaetzung * 5`,
  mindestens 8 Minuten – sonst stirbt der Lauf mitten im dritten Versuch.
- **Abbrechen**: „Dieses Lied abbrechen“ für den laufenden Auftrag, „Ganze Reihe abbrechen“
  (`?handler=AlleAbbrechen` → `AlleAbbrechen(benutzer, arten…)`) sobald mehr als einer offen
  ist, und im Verlauf links hat jeder offene Eintrag ein ✕ (`?handler=Abbrechen&id=…`).
  Das ✕ steht **neben** dem Eintrag, nicht darin: ein Knopf in einem Knopf wäre kein gültiges
  HTML. `verlaufMarkieren` greift darum nur `button[data-id]`.
- **Ohne Tagesgrenze**: die Konten **ADM** und **test** (`MusikAuftraege.KontoOhneTagesgrenze`,
  `FreiHeute` gibt für sie `int.MaxValue`). Für alle anderen gilt `Musik:ProTag` (12).
- **Mehrere Lieder nacheinander** (Feld „Wie viele Lieder nacheinander?“, `#musik-anzahl`,
  höchstens `MusikAuftraege.HoechstReihe` = 10, zusätzlich gedeckelt durch `FreiHeute` aus der
  Tagesgrenze `Musik:ProTag`, Vorgabe 12). Bei festem Startwert wird für jedes weitere Lied um
  eins hochgezählt, sonst käme jedes Mal dasselbe heraus. Die Seite merkt sich die Reihe
  **nicht**: der Stand liefert `offene` (wie viele noch warten) und `naechste` (ältester offener
  Auftrag dieses Reiters), daran hängt sich die Anzeige weiter – das überlebt auch ein Neuladen
  (`OnGet` folgt `AeltesterOffener`). Genauso auf „Lied umbauen“.
- **Die Karte reicht nur für eines:** Sprachmodell *oder* Musik. `deploy/acestep/musiklauf.sh`
  hält den llama-Container an, rechnet und startet ihn in jedem Fall wieder (`trap`, auch bei
  Abbruch). Währenddessen steht der Grund in `grafikkarte.json`, und das Band
  `Pages/Shared/_Grafikkarte.cshtml` zeigt ihn auf `/musik`, `/stemtrennung` und `/kartenki`
  (Auskunft `/grafikkarte/stand`, nachgeführt von `grafikkarte.js`). Den Satz zum
  **Grafikspeicher** schreibt der Server fertig (`Grafikkarte.VramSatz`): Gigabyte statt MiB,
  Anteil, freier Rest und wer ihn hält – „12,1 von 16,0 GB belegt (75 %), 3,9 GB frei – davon
  hält das Sprachmodell das meiste.“ Dazu ein schmaler Balken. Gemessen wird direkt am Treiber
  (`/sys/class/drm/card*/device/mem_info_vram_used`), bei jeder Abfrage neu. Die Spurtrennung rechnet
  nur auf dem Prozessor und läuft nebenher weiter.
- **`deploy/acestep/`** (eigenes Docker-Abbild `blueprinthub/acestep:gfx906`, 11,9 GB):
  `einrichten.sh` holt Quelltext, baut das Abbild und lädt ~30 GB Modelldateien nach
  `~/.local/share/blueprinthub/acestep/checkpoints`; `erzeugen.py` läuft im Abbild und schreibt
  `@FORTSCHRITT`-Zeilen und `ergebnis.json`; `pakete.txt` ist die festgeschriebene Paketliste.
  Drei Fallen, alle im Dockerfile vermerkt: **`pip` nur mit `--no-deps`** (sonst tauscht es das
  ROCm-PyTorch gegen eine NVIDIA-Fassung und die Karte ist weg), **`ACESTEP_ROCM_DTYPE=bfloat16`**
  (mit float16 liefert die Karte reine NaN) und **ffmpeg im Abbild** (ohne läuft alles durch und
  scheitert erst beim Speichern als MP3).
- Browser-Test `Tests/musik.browser.cjs` (Gruppe `standard`) prüft alles bis zum Druck auf
  „Lied erzeugen“: Anmeldepflicht, Formular, Band samt Auskunft, die Zeitschätzung, die Wahl
  der Anzahl samt vervielfachter Schätzung und die Grenzen des Servers. Er erzeugt **absichtlich kein Lied** – dafür müsste das Sprachmodell
  jedes Mal von der Karte.

## Lied umbauen (Stand 12. Dezember 2026)

- Reiter **„🎹 Lied umbauen“** `/liedumbau`, in `_Layout.cshtml` zwischen „Musik erzeugen“
  und der Rhythmus-Separierung (`umbauAktiv`, `#nav-liedumbau`). Nur angemeldet.
- Drei Aufgaben, alle mit **XL-Turbo** (die Modell-Tabelle von ACE-Step 1.5 führt für Turbo
  „Refer audio“, „Cover“ und „Repaint“ als möglich; **„Extract“, „Lego“ und „Complete“ nicht** –
  die bräuchten die Basis-Fassung mit 32–64 Schritten):
  - **Coverversion** (`cover`): Melodie und Aufbau bleiben, Stil und Stimme kommen aus der
    Beschreibung. Länge und Liedtext steuern den Gesang; die Länge ist die des Ausgangsliedes
    („duration is locked to the source audio“).
  - **Abschnitt neu** (`repaint`, `repainting_start`/`_end`): nur der Bereich von–bis wird neu
    erzeugt. Gemessen: außerhalb bleibt das Lied gleich (Unterschied 0,03–0,04), innerhalb ist
    es komplett neu (0,27).
  - **Neues Lied im selben Stil** (`text2music` + `reference_audio`): das hochgeladene Lied ist
    nur Stilvorbild. Einen Schieber „Stärke der Vorlage“ gab es bis 11.12.2026; er wirkte nicht,
    weil ACE-Step `audio_cover_strength` bei `text2music` selbst auf 1,0 zurücksetzt
    (`_neutralize_cover_only_params` in `generate_music_request.py`, Issue #1271). Deshalb
    entfernt – nicht wieder einbauen, solange ACE-Step das so macht.
- **Gemessene Rechenzeiten** (8 Schritte): Quelle 20 s → 21,0 s, 60 s → 37,2 s, 120 s → 61,5 s,
  300 s → 142,7 s. Also je Rechenschritt 1,40 s + 0,0546 s je Sekunde Musik, dazu 25 s Laden.
  Cover und Abschnitt sind damit **rund dreimal billiger** als ein neues Lied gleicher Länge:
  ACE-Step überspringt für sie das Textmodell (`DIRECT_CONDITIONING_TASKS` in
  `acestep/inference.py`), `erzeugen.py` lädt es deshalb gar nicht erst.
- **Grafikspeicher:** das Einlesen des Ausgangsliedes kostet extra. Eine 120-Sekunden-Quelle
  starb zuerst an „CUDA out of memory“ (2,4 GB wollten hinein, 2,0 GB waren frei, 2,4 GB lagen
  in Bruchstücken). Seit `PYTORCH_CUDA_ALLOC_CONF=expandable_segments:True` im Dockerfile läuft
  auch die vollen fünf Minuten (Spitze 14,79 GB von 16).
- **Stil-Vorlagen zum Anklicken** (seit 12.12.2026) unter dem Feld „Wie soll es klingen?“:
  20 kurze Schilder (`MusikModelle.Stilvorlagen`, `#umbau-vorlagen`, `.umbau-vorlage`), vom
  Akustikgitarren-Stichpunkt bis Lo-Fi. Anklicken hängt den Text ans Feld, noch einmal
  anklicken nimmt ihn weg; mehrere mischen sich mit Komma, frei Getipptes bleibt stehen.
  Es gibt **keine eigene Liste im Skript**: eingeschaltet ist ein Schild genau dann, wenn sein
  Text im Feld steht (`indexOf`), und `input` am Textfeld hält die Markierung nach. Deshalb darf
  **kein Vorlagentext in einem anderen enthalten sein** – sonst leuchtet das falsche Schild.
  Gedeckelt auf die 512 Zeichen, die `Index.cshtml.cs` abschneidet (11 Vorlagen passen zugleich);
  ist es voll, sagt das der Hinweis unter den Schildern statt still abzuschneiden.
- **Mehrere Lieder nacheinander** aus einer Vorlage (Feld „Wie viele Lieder nacheinander?“,
  `#umbau-anzahl`, höchstens `MusikAuftraege.HoechstReihe` = 10, weiter gedeckelt durch
  `FreiHeute` aus der Tagesgrenze). Jeder Auftrag braucht seinen **eigenen Ordner**, weil darin
  `auftrag.json` und die Ausgabe liegen – die Vorlage wird deshalb kopiert. Bei festem Startwert
  wird für jedes weitere Lied um eins hochgezählt, sonst käme jedes Mal dasselbe heraus.
  Die Seite merkt sich die Reihe **nicht**: der Stand liefert `offene` (wie viele noch warten)
  und `naechste` (ältester offener Auftrag des Kontos auf diesem Reiter), und daran hängt sich
  die Anzeige weiter – das überlebt auch ein Neuladen (`OnGet` folgt `AeltesterOffener`).
- **Eine Warteschlange für beide Reiter** (`MusikAuftraege`), weil es nur eine Karte gibt; die
  **Verläufe sind getrennt** (`Verlauf(benutzer, arten…)`, `Neuester(benutzer, arten…)`).
- Hochgeladene Dateien werden am **Inhalt** geprüft, nicht an der Endung: `StemPruefung`
  (geteilt mit der Rhythmus-Separierung) – Kopfbytes, dann ffprobe für Tonspur und Länge.
  Grenzen: `Musik:HoechstMb` (50) und `Musik:HoechstMinuten` (5).
- Browser-Test `Tests/liedumbau.browser.cjs` (Gruppe `standard`) prüft Anmeldepflicht,
  Formular, das Umschalten der Felder je Aufgabe, die Wahl der Anzahl samt vervielfachter
  Schätzung, die Stil-Vorlagen (an, mischen, aus, von Hand getippt), die Dateiprüfung,
  die Abschnittsgrenzen und die getrennten Verläufe. Er rechnet **absichtlich nichts** – dafür müsste das Sprachmodell
  jedes Mal von der Karte.

## Besucherstatistik (Umami, Stand 11. Dezember 2026)

- **Umami 3.4.1** als Container auf diesem Server (`deploy/umami/`), Zugangsdaten in
  `~/.config/blueprinthub/umami.json` (Abschnitt „Umami“, von Program.cs mitgelesen).
  Seite `/statistik` – **nur für das Konto ADM** (`StatistikZugriff.IstAdm`, 403 für alle
  anderen). Erfasst wird im Browser durch `wwwroot/js/umami-statistik.js`, das nur den
  **Namen der Seite** an `/statistik/erfassen` schickt; der Server leitet an Umami weiter
  (`UmamiDienst.ErfassenAsync`).
- **Erfasst werden nur Seiten aus `StatistikSeiten.Erlaubt`** – eine Positivliste, kein
  Filter. Seit 11.12.2026 sind **`/musik` und `/liedumbau`** dabei; weitergegeben wird auch
  dort nur der Name der Seite, nie eine Beschreibung, ein Liedtext oder eine Datei. Kein
  Erfassen bei DNT/GPC, nicht für ADM, nicht auf fremden Domains.
- **Diese API-Typen sind in Umami 3.4 geprüft** (am laufenden Dienst durchprobiert):
  `stats` (mit `comparison` für den Zeitraum davor), `pageviews?unit=day|hour`, und
  `metrics?type=` **path, referrer, browser, os, device, country, region, city, entry, exit,
  event, title**. **`url` und `host` gibt es dort nicht** (400). Deshalb holt der Dienst die
  Aufschlüsselungen einzeln und **weich** (`WeichLesenAsync`): fällt eine aus, bleibt ihre
  Liste leer, statt den ganzen Bericht umzubringen.
- Die Seite zeigt: Aufrufe, Besucher, Besuche (je mit Vergleich zum Zeitraum davor), Seiten je
  Besuch, Absprungrate, Ø Besuchsdauer, den **Verlauf** je Tag (bei „1 Tag“ je Stunde) mit
  Balken, dazu Bereiche, Einstiegs- und Ausstiegsseiten, Herkunft, Länder, Geräte,
  Betriebssysteme und Browser.
- **Städte und Regionen zeigt die Seite bewusst nicht**, obwohl Umami sie kennt: bei
  Besucherzahlen im einstelligen Bereich kommt eine Stadt einer Namensnennung nahe.
- Test `Tests/umami.browser.cjs` (eigene Gruppe, `bash entwicklung.sh pruefen umami`) stellt
  einen eigenen Umami-Ersatz samt eigener Test-App auf, **beide auf freien Ports**. Früher
  standen dort feste Ports (Umami-Ersatz 3000, App 5108); das ging nicht mehr, seit das echte
  Umami die 3000 hält (`EADDRINUSE`), und eine stehengebliebene Test-App auf 5108 führte dazu,
  dass der nächste Lauf stillschweigend mit der falschen App redete. Darum zusätzlich: ein
  Fehler **innerhalb** des Ersatzes wird gemerkt und am Ende gemeldet, nicht geworfen – sonst
  stirbt der Prozess, ohne seine Test-App zu beenden.
- Dass der Port frei wählbar ist, musste `UmamiOptionen.Gueltig` erlauben: die Prüfung verlangt
  weiterhin `http://127.0.0.1/` (**nur die Schleifenadresse** – das ist die Zusage, dass die
  Zahlen den Server nie verlassen), aber **keinen festen Port 3000** mehr.

## Vorlesen / Sprachausgabe (Stand Dezember 2026)
- **Kein eigener Reiter.** Die 🔊-Knöpfe stehen im **Lernmodus** (`Pages/Lernen/Index.cshtml`,
  „Frage“ und „Antwort“) und im **Prüfungsmodus** (`Pages/Stapel/Pruefung.cshtml`). Beide Seiten
  verlangen Anmeldung, der Endpunkt ebenso.
- **Zwei Stimmen hintereinander:** `wwwroot/js/vorlesen.js` fragt zuerst den Server
  (`POST /vorlesen/ton`, JSON `{text, sprache}` → WAV). Antwortet der mit **503**
  („nicht eingerichtet“), fragt die Seite ihn nicht wieder und liest wie früher mit der
  Sprachausgabe des Browsers vor (SpeechSynthesis). Der Besucher sieht nie einen Fehler.
  Bei 429 (Ratenbegrenzung „vorlesen“, 60/min je Konto) übernimmt der Browser nur dieses eine Mal.
- **Sprache kommt von der Karte:** `Karte.SpracheVorne` / `SpracheHinten` (de, en, es, fr, auto)
  stecken schon in der Tabelle – sie waren bisher nur für die Vokabelvorschläge da. Im Lernmodus
  setzt die Razor-Seite daraus `data-sprache` je Knopf (bei „Rückseite zuerst“ vertauscht),
  im Prüfungsmodus liefert `KartenJson()` die Felder `sv`/`sr` mit und `pruefung.js` setzt sie je
  Frage. `auto` und alles Unbekannte spricht die deutsche Stimme.
- **Dienst** `Services/Sprachausgabe/`:
  - `Stimmen.cs` – die vier Stimmen (`de_DE-thorsten-high`, `en_US-lessac-high`,
    `es_ES-davefx-medium`, `fr_FR-siwis-medium`), die erste ist die Rückfallstimme.
    Die Namen müssen zu `deploy/piper/einrichten.sh` passen.
  - `Sprachausgabe.cs` – ruft `deploy/piper/sprechen.py` als eigenen Prozess auf (`nice -n 5`,
    `taskset`, leere Umgebung, Grafikkarte abgeschaltet), Text über die **Standardeingabe**.
    Höchstens zwei Sprechvorgänge gleichzeitig (`SemaphoreSlim`), Zeitgrenze 60 s.
- **Zwischenspeicher**: `~/.local/share/blueprinthub/piper-zwischenspeicher/<2 Zeichen>/<sha256>.wav`,
  Schlüssel ist Stimme + Tempo + Text. Beim Lernen kommen dieselben Karten immer wieder, deshalb
  ist der zweite Klick sofort da. Wird der Ordner größer als 500 MB, fliegt das am längsten nicht
  Gehörte heraus (geprüft nach je 100 neuen Dateien).
- **Warum nicht `python -m piper`:** Piper legt seine ONNX-Sitzung mit allen Kernen an – gemessen
  **3 min 47 s Rechenzeit für 4 s Ton** auf diesem Server (144 Fäden), neben Website, Sprachmodell
  `sprechen.py` baut die Sitzung selbst und begrenzt sie auf `--faeden` (Standard 8):
  derselbe Satz braucht dann **0,8 s Wanduhr und 3,2 s Rechenzeit**.
- **Grenzen** (Abschnitt `Sprachausgabe` in appsettings, Standard im Code): 1200 Zeichen je Aufruf
  (~80 s Ton), Kerne `32-47,128-143` (Knoten 0, wie die Spurtrennung – Knoten 1 gehört dem
  Sprachmodell), 8 Fäden, Tempo 1.0, 500 MB Zwischenspeicher.
- **CSP**: die Hausregel hat jetzt `media-src 'self' blob: data:`. Ohne sie gälte `default-src
  'self'`, und der Browser dürfte den Ton nicht als Blob abspielen.
- **Einrichtung**: `bash deploy/piper/einrichten.sh` (Python-Umgebung mit `piper-tts`, vier Stimmen
  ~340 MB, Probelauf je Stimme). Python **3.12**, weil `onnxruntime` dafür fertige Pakete hat.
  Kein Root, keine Grafikkarte, kein Dauerdienst – nur ein kurzer Prozess je Klick.

## Rechtschreib- und Grammatikprüfung (Stand Dezember 2026)
- **Kein eigener Reiter.** Knöpfe „🔍 Rechtschreibung prüfen“ stehen unter beiden Feldern in
  `Pages/Karten/Neu.cshtml` und `Pages/Karten/Bearbeiten.cshtml` sowie in der Werkzeugleiste des
  Notizen-Editors (`Pages/Notizen/_Editor.cshtml`). Grund für die Karten: Ein Tippfehler auf einer
  Karteikarte wird mitgelernt.
- **Eigener Dienst, nicht die Website:** LanguageTool 6.6 läuft als Benutzerdienst
  `blueprinthub-sprachpruefung` auf **127.0.0.1:8097**, mit eigener Java-Laufzeit unter
  `~/.local/share/blueprinthub/java` (Temurin 21, ohne Root, wie Node daneben). Belegt rund
  1,5 GB Arbeitsspeicher, keine Grafikkarte. `Services/Sprachpruefung/Sprachpruefung.cs` ist nur
  das Bindeglied: Text hin, Antwort aufräumen, zurück an die Seite.
- **Im Editor ist das Feld kein Textfeld**, sondern `contenteditable`. `sprachpruefung.js` baut den
  Text deshalb aus den Textknoten zusammen und merkt sich, welcher Knoten an welcher Stelle
  beginnt; ein Vorschlag wird über einen `Range` genau dort eingesetzt. Reicht ein Fund über eine
  Absatzgrenze, bleibt der Hinweis stehen, aber ohne Einsetzen-Knopf.
- **Nur angemeldet** (wie das Vorlesen): In `_Editor.cshtml` sind Knopf und Skript in
  `@User.Identity?.IsAuthenticated` eingepackt, weil Gäste sonst beim Prüfen die Anmeldeseite
  bekämen. Der Knopf im Editor hat **bewusst nicht** die Klasse `tb` – alle `tb`-Knöpfe laufen im
  Editor-Skript in den `execCommand`-Zweig.
- **Weggelassene Regeln** (`Uebergehen` in appsettings): `UPPERCASE_SENTENCE_START`,
  `PUNCTUATION_PARAGRAPH_END`, `WHITESPACE_RULE`. Eine Karte ist oft nur „das Haus“ – kein Satz,
  also weder mit großem Anfang noch mit Punkt am Ende. Ohne diese Liste meldet LanguageTool auf
  jeder zweiten Karte etwas, das nicht falsch ist.
- **Sprache**: aus der Auswahl „Sprachen für Vokabelvorschläge“ derselben Seite
  (de→de-DE, en→en-US, es, fr); `auto` lässt LanguageTool raten, und die Antwort sagt, als welche
  Sprache geprüft wurde. Ohne fastText ist das Raten grob – bei einzelnen Vokabeln also lieber
  die Sprache einstellen.
- **Grenzen**: 12000 Zeichen je Prüfung (auch `maxTextLength` in `server.properties`),
  Ratenbegrenzung „sprachpruefung“ 40/min je Konto, Zeitgrenze 30 s. Fällt der Dienst aus, merkt
  sich der Dienst das eine Minute lang und die Seite sagt „läuft gerade nicht“ – der Text bleibt
  unverändert, nie eine Fehlerseite.
- **Was es nicht kann:** Verwechslungen wie „das/dass“ brauchen die n-Gramm-Daten (mehrere GB),
  die bewusst nicht geladen sind. Tippfehler und viele Grammatikregeln findet es auch so.
- **Einrichtung**: `bash deploy/sprachpruefung/einrichten.sh` (Java, LanguageTool,
  `server.properties`, Dienst einschalten, Probelauf in allen vier Sprachen). Der erste Aufruf je
  Sprache lädt deren Regeln (Deutsch ~7 s), danach rund 0,9 s je Prüfung.

## Übersetzer (Stand Dezember 2026)
- **Zwei Stellen:** Knöpfe „🌍 In die Rückseite / Vorderseite übersetzen“ unter den Feldern in
  `Pages/Karten/Neu.cshtml` und `Bearbeiten.cshtml`, und die Seite **`/stapel/uebersetzen`**
  (Verweis auf `Pages/Stapel/Detail.cshtml`), die aus einem Stapel einen **neuen** in einer anderen
  Sprache macht. Der ursprüngliche Stapel wird nie verändert.
- **Kein Sprachmodell, keine Grafikkarte:** CTranslate2 mit den OPUS-MT-Modellen von Helsinki,
  so gepackt, wie Argos Open Tech sie ausliefert (dieselben Pakete wie LibreTranslate). Gemessen:
  Modell laden 0,13 s, rund 30 ms je kurzem Text, 120 Texte in 1,8 s. Die KI-Karteikarten müssten
  dafür erst das große Modell wechseln – deshalb bewusst ein eigener, kleiner Weg.
- **Nur Paare mit Englisch**: Argos liefert de↔en, en↔es, en↔fr. Deutsch↔Spanisch und
  Deutsch↔Französisch laufen deshalb **über Englisch** (zwei Durchgänge in einem Lauf,
  `uebersetzen.py` macht das selbst). `Uebersetzer.UeberEnglisch(von, nach)` sagt es, und Seite wie
  Knopf schreiben es dem Benutzer hin – zwei Durchgänge sind spürbar ungenauer.
- **Spanisch→Englisch bewusst in Fassung 1.0**: Das neuere Paket 1.9 bringt statt eines
  SentencePiece-Modells eine BPE-Datei von subword-nmt mit, die sich damit nicht lesen lässt.
  Steht so in `deploy/uebersetzer/einrichten.sh`.
- **Wortstücke werden von Hand zusammengefügt** (`zusammenfuegen` in `uebersetzen.py`), nicht mit
  `SentencePieceProcessor.decode`: Bei en→fr 1.9 kennt das mitgelieferte Tokenizer-Modell die
  Stücke der Zielsprache nicht und gab „Le▁crayon“ zurück.
- **Ein Lauf für alles**: Die Seite schickt alle Texte eines Stapels in einem einzigen
  Prozessaufruf (JSON-Array über die Standardeingabe, JSON-Array zurück, gleiche Reihenfolge).
  So wird das Modell nur einmal geladen.
- **Grenzen** (Abschnitt `Uebersetzer` in appsettings, Standard im Code): 1000 Zeichen je Text,
  600 Texte je Lauf (= 300 Karten mit beiden Seiten), 120000 Zeichen gesamt, Zeitgrenze **90 s**
  (Cloudflare bricht bei 100 s ab – lieber eigene Meldung), Kerne `32-47,128-143`, 4 Fäden,
  Ratenbegrenzung „uebersetzer“ 60/min je Konto.
- **Beim Speichern** benutzt `Uebersetzen.cshtml.cs` dieselben Bausteine wie die KI-Karteikarten:
  `GruppenDienst.AufloesenAsync` (Kategorie ist Pflicht), neuer `Stapel`, dann
  `KartenImport.KartenHinzufuegenAsync`. Bilder und Lernstand werden nicht mitkopiert; das steht
  auch auf der Seite.
- **Einrichtung**: `bash deploy/uebersetzer/einrichten.sh` (Umgebung mit CTranslate2 und
  SentencePiece, sechs Sprachpakete ~660 MB, Probelauf in allen sechs Richtungen mit Deutsch).
  Kein Root, kein PyTorch.

## Noten erkennen (Stand Dezember 2026)
- Reiter **„🎼 Noten erkennen“** `/noten`, in `_Layout.cshtml` **direkt über der
  Rhythmus-Separierung** (`notenAktiv`, `#nav-noten`), **nur angemeldet**, nicht in der Sitemap.
  Die beiden gehören zusammen: erst ein Lied in Spuren zerlegen, dann je Spur die Noten erkennen.
  Audio kann man nur anhören, Noten kann man ändern.
- **Dienst** `Services/Noten/`:
  - `NotenVorgaben.cs` – die fünf Tonumfänge der Auswahl (alles, Klavier, Gesang, Bass, Gitarre)
    als Hertz-Grenzen und die Vorgabewerte der drei Regler. Der Tonumfang ist der wirksamste
    Hebel gegen Unsinn: Ein Klavierstück hat keine Töne unter A0.
  - `NotenAuftraege.cs` – Warteschlange (`SemaphoreSlim(1)`), zwei Prozesse je Auftrag:
    **ffmpeg** macht aus der Datei eine einkanalige WAV mit 22050 Hz (genau damit rechnet Basic
    Pitch, also keine Formatfragen mehr), dann **deploy/noten/noten.py**. Beide mit `nice -n 10`,
    `taskset`, leerer Umgebung und abgeschalteter Grafikkarte. Das Ergebnis kommt aus der Zeile
    `@ERGEBNIS {…}` der Programmausgabe. `NotenAufraeumer` räumt beim Start und alle 15 min.
- **Basic Pitch ohne TensorFlow:** Das Paket verlangt laut seinen Angaben `tensorflow<2.15.1`,
  wofür es nur Pakete bis Python 3.11 gibt. Gebraucht wird es nicht – das Modell liegt im Paket
  auch als **ONNX (0,22 MB)**, und `ICASSP_2022_MODEL_PATH` zeigt von selbst darauf, sobald
  onnxruntime da ist. Deshalb installiert `einrichten.sh` erst `--no-deps basic-pitch` und dann
  die wirklich nötigen Pakete (inklusive `mir_eval`, das `basic_pitch.note_creation` importiert).
- **Fäden begrenzen, sonst 144:** `noten.py` ersetzt die ONNX-Sitzung von Basic Pitch durch eine
  eigene mit `intra_op_num_threads` (wie `deploy/piper/sprechen.py`), und der Dienst setzt
  zusätzlich `OMP/OPENBLAS/MKL/NUMEXPR/NUMBA_NUM_THREADS` – die Rechenbibliotheken von numpy
  nehmen sonst ebenfalls alle Kerne.
- **Gemessen** auf diesem Server: Lied von 3 Minuten → **3,3 s Wanduhr**, 22,6 s Rechenzeit,
  1399 Noten. Fünf erzeugte Töne C4–G4 kommen als genau diese fünf Noten wieder heraus (das ist
  auch der Probelauf von `einrichten.sh`).
- **Grenzen** (Abschnitt `Noten` in appsettings, Standard im Code): 60 MB, 20 Minuten, 6 Stunden
  Aufbewahrung, 40 Aufträge je Konto und Tag, 10 in der eigenen Schlange, Zeitgrenze 15 min,
  Kerne `32-47,128-143`, 8 Fäden. Entwicklung nutzt `/tmp/blueprinthub-dev/noten-arbeit`
  (appsettings.Development.json) – **wichtig**, weil `BeimStartLeeren()` den Arbeitsordner leert
  und ein Testserver sonst die Aufträge der Produktion wegräumt.
- **Handler statt Minimal-API** (`Pages/Noten/Index.cshtml.cs`): `OnPostStartenAsync`, `OnGetStand`,
  `OnGetVerlauf`, `OnGetDatei`, `OnPostAbbrechen` – wie bei der Spurtrennung, weil Razor Pages das
  CSRF-Token selbst prüfen. Die Dateiprüfung kommt aus `StemPruefung` (Kopfbytes + ffprobe);
  dieselben Formate, dieselbe Längengrenze, kein zweiter Satz Code.
- **Kein Grafikkarten-Band** auf der Seite (anders als Musik und Spurtrennung): Es wird nichts auf
  der Grafikkarte gerechnet.
- **Einrichtung**: `bash deploy/noten/einrichten.sh`. Braucht ffmpeg (ist für die Spurtrennung
  ohnehin da), sonst kein Root und keine Grafikkarte. Belegt rund 520 MB Umgebung.

## FSRS-Lernplanung (Stand 14. Dezember 2026)

- Die fünf Leitner-Boxen planen die Wiederholungen **nicht mehr**. Das macht `Models/Fsrs.cs`
  (FSRS-5, die 19 Standardgewichte unverändert aus dem offiziellen Projekt, MIT-Lizenz).
  Die Formeln dort **nicht** anpassen – sie sind auf echten Wiederholungsdaten angepasst worden.
- Je Karte kommen drei Spalten dazu (`Karten.Stabilitaet` REAL, `Karten.Schwierigkeit` REAL,
  `Karten.Aussetzer` INTEGER; nachgezogen in `Program.cs` über `DatenbankSchema.SpalteErgaenzen`).
  **Stabilität** = Tage, bis die Erinnerung auf 90 % fällt = Abstand bis zur nächsten Abfrage.
  **Schwierigkeit** = 1 (leicht) bis 10 (zäh). **Aussetzer** = wie oft eine schon sitzende Karte
  wieder mit „Nochmal“ bewertet wurde (nur für die Statistik).
- `Karten.Box` bleibt und wird weiter überall angezeigt, ist aber nur noch die **Ablesung** des
  Lernstands: `KarteGruppe.BoxAusStabilitaet` (< 2 Tage → 1 … ab 60 Tagen → 5). Umgekehrt setzt
  `KarteGruppe.StabilitaetFuerBox` die Stabilität, wenn jemand von Hand einsortiert (Lernmodus
  oder Karte bearbeiten). **Beide Tabellen müssen zueinander passen**, sonst springt eine Karte
  direkt nach dem Einsortieren in eine andere Gruppe.
- `KarteGruppe.Bewerten` und `TageFuerBox` gibt es nicht mehr; es darf nur einen Zeitplan geben.
- Gerechnete Abstände bei immer „Gut“: 3 → 11 → 35 → 102 → 272 Tage. Ein „Nochmal“ nach langer
  Stabilität fällt nicht auf null zurück, sondern z. B. von 677 auf 12 Tage.
- „Nochmal“ macht die Karte sofort wieder fällig (die Website kennt keine Lernschritte wie Anki);
  gerechnet wird der Lernstand trotzdem nach FSRS.
- Der Lernmodus zeigt unter den Knöpfen den Stand der Karte an (`IndexModel.Lernstand`).

## Tippfehler in der Prüfung (Stand 14. Dezember 2026)

- `wwwroot/js/pruefung.js` vergleicht nicht mehr nur auf Gleichheit: Weicht die Antwort nur um
  wenige Buchstaben ab (Levenshtein-Abstand, Funktion `abstand`), zählt sie als richtig mit dem
  Hinweis „Fast richtig“. Erlaubt sind 0 Fehler bis 4 Zeichen, 1 Fehler ab 5, 2 ab 12 Zeichen
  (`erlaubteFehler`) – bewusst streng, weil kurze Wörter sonst in andere Wörter kippen (Haus/Maus).
- Gegenstück zum vorhandenen Knopf „Trotzdem als richtig werten“ ist der neue Knopf
  `#p-falsch` („Doch als falsch werten“); er erscheint nur bei einem durchgewinkten Tippfehler.

## Lern-Statistik (Stand 14. Dezember 2026)

- Seite `/lernstatistik` (`Pages/Lernstatistik/`), nur Anzeige, ändert nichts.
- Kachelgrafik = ein Jahr Lerntage aus `Lernprotokolle`; die Spalten sind echte Wochen, weil das
  CSS-Raster sieben feste Zeilen hat und spaltenweise füllt (`.lern-heatmap` am Ende von
  `site.css`, fünf Farbstufen hell/dunkel).
- Dazu: Verteilung auf die Lern-Gruppen, Fälligkeiten der nächsten sieben Tage (überfällige
  zählen zu „heute“) und die zehn zähesten Karten (erst nach `Aussetzer`, dann `Schwierigkeit`).
- Verlinkt von `Pages/Index.cshtml` (neben der Lernserie) und aus dem Lernmodus.

## Anki-Paket: Export und Import (Stand 14. Dezember 2026)

- Es gibt jetzt **drei** Wege zu Anki, alle auf der Stapelseite unter „Importieren & Exportieren“:
  die alte Textdatei (`KartenCsv.AnkiExportieren`, nur Text), das neue **Paket**
  (`Services/AnkiPaket.cs`, `.apkg` mit Stapelname, Bildern und Lernstand) und den **Import**
  (`Services/AnkiImport.cs`).
- Ein `.apkg` ist ein ZIP mit der SQLite-Datei `collection.anki2`, einer Datei `media`
  (JSON: Nummer → Dateiname) und den Bildern, die im Archiv nur `0`, `1`, `2` … heißen.
  Geschrieben wird Ankis altes Schema 11; das heutige Anki liest es weiterhin.
- **Grenze, die der Nutzer kennen muss:** Neuere Anki-Fassungen packen die Sammlung als
  `collection.anki21b` (zstd). Das kann .NET nicht auspacken. Der Import sagt dann, man solle in
  Anki den Haken „Unterstützung für ältere Anki-Versionen“ setzen. Keine zstd-Bibliothek
  nachziehen, ohne dass der Nutzer es ausdrücklich will.
- Import: Feld 1 → Vorderseite, Feld 2 → Rückseite, weitere Felder hinten angehängt; Lückentexte
  `{{c1::…}}` werden zu ihrem Klartext, `[sound:…]` fällt weg. Der **Lernstand von Anki wird
  nicht übernommen** (Ankis Zeitplan passt nicht zu unserem) – die Karten starten als neu.
- Zwei Einstiege: neuer Stapel über den Reiter „🧠 Anki-Paket importieren“
  (`Pages/Shared/_StapelAnlegenTabs.cshtml`, Handler `OnPostAnkiImportAsync` in `Stapel/Neu`)
  oder in einen vorhandenen Stapel (`OnPostAnkiImportierenAsync` in `Stapel/Detail`).
  Beide reichen die Karten durch `KartenImport.CsvHinzufuegenAsync` (Duplikatprüfung inklusive).

## Einfache Sprache (Stand 14. Dezember 2026)

- Knopf „💬 Einfache Sprache“ im Notizen-Editor neben „🔍 Rechtschreibung“. Schreibt die
  Markierung um, oder die ganze Notiz, wenn nichts markiert ist.
- `Services/Vereinfachung/Vereinfachung.cs` → Endpunkt `/vereinfachen/text` → `wwwroot/js/vereinfachen.js`.
- Anders als Vorlesen, Rechtschreibprüfung und Übersetzer braucht das **das Sprachmodell**:
  benutzt wird das Standardmodell aus `appsettings` (`LokaleKi.Modell`) und dieselbe Freigabe wie
  der KI-Chat (`LokaleKi.DarfNutzen`). Knopf und Skript erscheinen nur für freigeschaltete Konten.
- Liegt gerade ein anderes Modell auf der Grafikkarte, lädt der Server erst um – das dauert. Die
  Seite sagt es dazu; das Band „Wofür wird die Grafikkarte gerade benutzt?“ zeigt es an.
- Der Vorschlag wird **nie** von selbst eingesetzt: Er steht im Kasten unter dem Editor, bis
  jemand auf „Übernehmen“ drückt (eingesetzt wird mit `execCommand("insertText")`, damit das
  Rückgängigmachen des Browsers weiter funktioniert).


## Eigene Fonds in allen Suchfeldern (25. Dezember 2026)

Der Nutzer fand seine Fonds „im Auto-Modus“ nicht. Richtig: Nur die Suche unter **Handeln** kannte
die eigenen Fonds (`fondsTreffer` in `app.js`), die drei anderen Suchfelder fragten ausschließlich
`/api/search`, also den Marktdienst. Ein Fonds aus dem Kauftraining steht dort nie.

`fondsTreffer` ist jetzt `window.fondsTreffer` und wird geteilt. Die Treffer kommen **sofort**,
ohne Anfrage – die Fonds stecken schon im geladenen Spielstand – und stehen über den Wertpapieren.

Ein Fonds bedeutet aber in jedem Feld etwas anderes, und das darf nicht vereinheitlicht werden:

* **Kauftraining, Feld 1** (`training.js`): Ein Klick trägt **alle** Wertpapiere des Fonds ein
  und übernimmt Takt und Zeitraum. Das ist der Sinn – denselben Korb noch einmal durchrechnen,
  etwa mit der Automatik. Doppelte werden vorher herausgefiltert, sonst meldete `papierDazu` für
  jedes schon eingetragene Papier einzeln „Schon dabei“: fünf rote Meldungen für einen Klick.
* **Auto-Sätze, Feld 1** (`autosaetze.js`): Dort wird **ein** Papier gebraucht, weil Auto-Sätze die
  Kurse eines Papiers lesen. Ein Fonds klappt deshalb zu seinen Wertpapieren auf; die Auswahl geht
  durch `window.autoSaetzeFuellen` – denselben Eingang wie der Knopf „Zu den Auto-Sätzen“ im Fonds.

`S` ist ein `let` auf oberster Ebene von `app.js` und damit aus den anderen klassischen Skripten
sichtbar; `app.js` steht in `index.html` vor ihnen.


## Die Notbremse von 1,1 Prozent – vier Fehler auf einmal (25. Dezember 2026)

Ein Lauf des Nutzers: Lernteil +148,8 %, Prüfteil −50,5 %, **Notbremse 1,1 %** bei Papieren, die
26 bis 105 Prozent im Jahr schwanken. 105 Auslösungen im Lernteil, 51 im Prüfteil – bei 187 bzw.
82 Verkäufen. Die Bremse hat also mehr verkauft als die Lerner. Vier Ursachen, alle hausgemacht:

1. **`BremsWeiten` hatte nur einen festen Boden von 1 Prozent.** Auf Stundenkerzen ist 1 Prozent
   bei einem Papier mit 105 % Jahresschwankung weniger als eine halbe gewöhnliche Bewegung – die
   Bremse greift dann bei jedem normalen Zappeln. Jetzt gilt als Boden für alle **abgeleiteten**
   Weiten `3 × SchwankungTakt`, dieselbe Zahl, die ohnehin als engster sinnvoller Kandidat drinsteht.
   Die **eigene Eingabe des Nutzers bleibt unberührt** – wer 1 Prozent will, bekommt 1 Prozent.
2. **`KorbFeinSuche` maß am ruhigsten Papier.** Die Begründung im Kommentar widersprach sich selbst:
   Am ruhigsten gemessen kommen die *engsten* Weiten heraus, und die gelten dann für alle. Jetzt
   wird am **unruhigsten** Papier gemessen – eine Bremse für den ganzen Korb muss dessen Zappeln
   aushalten.
3. **Die Automatik gab ihren eigenen Fund als „Vorgabe“ weiter.** Eine Abwärtsspirale: Automatik
   findet eng, Training sucht davon wieder 0,6× und gibt noch enger heraus. Dazu kommt, dass die
   Vorgabe der **Anker der Sparsamkeitsregel** ist – steht dort ein gefundener Wert, schützt die
   Regel den falschen. Der Korb gibt jetzt `startVerlust`/`startAnteil` weiter, also die Eingabe
   des Menschen; das Training sucht ohnehin selbst.
4. **Es gab keine Grenze für die Zahl der Auslösungen.** Neu `BoersenWahl.Reisswolf`: Hat die
   Notbremse **mehr als die Hälfte aller Verkäufe** ausgelöst, ist sie die Strategie und nicht die
   Sicherung. Solche Einstellungen stehen weiter in der Tabelle (mit „⚠ Reißwolf“), können aber
   nicht mehr gewinnen – über `WaehlenOhneReisswolf`, das nur dann wieder alle zulässt, wenn es
   keine saubere Einstellung gibt.


## Warum der Lernteil immer besser aussieht – und was dagegen hilft (25. Dezember 2026)

Der Nutzer fragte, warum der Lernteil prächtig aussieht und der Prüfteil nicht, und ob es nicht
umgekehrt sein müsste. **Nein** – der Lernteil kann gar nicht schlechter aussehen, weil auf ihm
ausgesucht wird. Aber die **Größe** des Abstands war unser Fehler, nicht seiner.

Sein Beispiel: Lernteil +375,9 %, Prüfteil −38,9 %. Die Bremsensuche hatte 6,7 % gewählt, weil sie
auf dem Lernteil mit +375,9 gegen +373,9 der eingestellten 40 % vorn lag – **zwei Punkte von
dreihundertsechsundsiebzig**. Im Prüfteil griff die enge Bremse fünfmal und kostete 39 %.

Drei Regeln stehen deshalb jetzt in `BoersenWahl.cs`, und beide Trainings benutzen sie:

1. **Rauschmarge** (`Marge`): 2 % des besten Ergebnisses, mindestens ein halber Prozentpunkt. Was
   enger beieinanderliegt, ist kein Unterschied.
2. **Im Zweifel das Zahmere** (`Abweichung`, `Waehlen`): Innerhalb der Marge gewinnt nicht die
   größte Zahl, sondern die kleinste Abweichung von dem, was ohne Suche gälte. Eine **engere**
   Bremse zählt dabei doppelt so weit weg wie eine weitere – sie greift öfter, und jedes Greifen
   kostet Geld. Damit das überhaupt greifen kann, wird die eingestellte Bremse in
   `TrainingStufenSuche` **erzwungen** in die Basis aufgenommen, auch wenn sie nicht unter die
   besten drei kam.
3. **Gegenprobe in der zweiten Hälfte** (`Streng`): Jede Einstellung läuft zusätzlich über die
   zweite Hälfte des Lernteils allein; gewertet wird die **schlechtere** der beiden Zahlen. Wer über
   das Ganze glänzt, dort aber nicht, hat einen glücklichen Abschnitt über den Rest gemittelt. Der
   Prüfteil darf dafür nicht herhalten – er wäre dann kein unabhängiger Abschnitt mehr.

Die Suchtabelle zeigt jetzt **beide** Zahlen, die strenge fett. Sonst widerspräche die Liste der
Wahl, statt sie zu erklären.

**Neue Warnung**, weil sie im Beispiel die eigentliche Ursache war: Fällt „im Markt“ vom Lernteil
zum Prüfteil auf unter ein Drittel (dort 80,9 % → 6,4 %), vergleicht man zwei verschiedene Dinge.
Die Prüfzahl misst dann fast nur die wenigen Einstiege, bei denen die Bremse zuschlug.


## Was das Kauftraining jetzt sucht – vollständig (25. Dezember 2026)

Gestaffelt, nicht als Kreuzprodukt: Gedächtnisse → die besten drei bekommen die Bremsensuche →
die besten drei davon die große Suche → Feinsuche am Scheitelpunkt. Der Prüfteil wird genau
einmal gerechnet und nie zur Auswahl benutzt.

| Was | Werte | kostet Neulernen? |
|---|---|---|
| Gedächtnis (Lernfenster, Episoden) | 12 feste + 3 aus den Kursen | ja |
| Notbremse: Form und Weite | fest / nachgezogen × 7 Weiten | nein |
| Verkaufsanteil | 2 | nein |
| Stufenprofil | 6 | nein |
| Einsatzhöhe | 0,5× bis 2× | **ja** (Gebühr) |
| **Lageraster-Weite** | 0,6 / 1 / 1,6 | **ja** (andere Lagen) |
| **Gewinnmitnahme** | keine + 3 Ziele × 2 Anteile | nein |
| **Stufenzahl** | 2 / 3 / 4 / 6 (nur Feinsuche) | ja (Gebühr) |
| **Pause, Kauffreude** | je 3–4 (nur Feinsuche) | nein |

### Gebühren und Handelsquote (25. Dezember 2026)

Beide Trainings zählen jetzt, **was der Handel selbst gekostet hat** (`TrainingLauf.Gebuehren`,
`KorbLauf.Gebuehren`) und weisen es aus: Summe, Anteil am Startguthaben, Schnitt je Ausführung.

**Die Handelsquote ist die Zahl der AUSFÜHRUNGEN je 100 Takte** – Käufe plus Verkäufe, denn jede
einzelne kostet Gebühr. „Umgeschichtet“ beim Korb ist **keine** zusätzliche Gebühr, sondern eine
Teilmenge der Käufe: die, die aus dem Geld eines Verkaufs bezahlt wurden. Eine nackte Zahl wie
„698 Handel“ ist unvergleichbar; erst je 100 Takte wird daraus eine Größe.

### Sturmwarnung (`SturmFaktor`, `SturmRaus`) – der Krisenfilter

**Was sie ist:** Übersteigt die 20-Takte-Schwankung eines Papiers das Vielfache seiner **eigenen**
üblichen Bewegung (`Grenzen.Schwankung`, derselbe Median, aus dem auch das Lageraster kommt), gilt
der Takt als Sturm. Dann wird nicht eingestiegen – und bei `SturmRaus` auch ausgestiegen.
Fünf Varianten in `SturmVarianten`, mitgesucht in der Feinsuche, kostet kein Neulernen.

**Was sie NICHT ist, und das ist der Punkt:** Sie schneidet keine Krisen aus den Kursen. Der
Lerner lernt weiter **auch** aus ihnen, er handelt in ihnen nur nicht. Krisen aus den Kursdaten zu
entfernen wäre das Gegenteil von hilfreich, aus zwei Gründen:

1. Der Lerner wüsste dann gar nicht, was eine Krise ist, und träfe die erste mit echtem Geld.
2. Aus dem **Prüfteil** verschwänden die schweren Stellen ebenfalls – er prüfte dann nichts mehr.
   Ein Prüfteil ohne schwere Stellen ist genau die Überanpassung, gegen die der ganze Rest gebaut
   ist (`BoersenWahl`, die Gegenprobe auf der zweiten Lernteil-Hälfte, die Reißwolf-Regel).

Deshalb zählt sie mit **0,3** als Abweichung (`Abw`): Sie sagt voraus, dass auf Unruhe Verlust
folgt. Das stimmt oft, aber nicht immer – die stärksten Erholungen beginnen mitten im Sturm. Sie
muss sich gegen „keine“ beweisen. Die Oberfläche warnt ausdrücklich, wenn im **Prüfteil kein
einziger Sturm** vorkam: Dann hat sich die Warnung nur im Lernteil bewährt.

Im Korb misst **jedes Papier für sich** – es kann gut sein, dass nur eines stürmt.
Die Notbremse bleibt davon unberührt; sie steht über allem.

### Mindesthaltedauer (`MindestHalten`)

Die direkteste Bremse gegen Gebühren: Nach einem Kauf wird N Takte lang nicht **freiwillig**
verkauft. Unterschied zur Pause: Die Pause verzögert nur den **Wiedereinstieg**, die Haltedauer
kürzt die Zahl der **Runden** selbst.

- **Die Notbremse gilt weiter.** Ein Schutz, der auf einen Termin wartet, wäre keiner.
- Die **Gewinnmitnahme wartet mit** – sie ist eine Wahl, kein Schutz.
- Im Korb gilt sie auch fürs **Umschichten**, sonst räumte die Rotation das Papier im nächsten
  Takt wieder aus und die Dauer bremste gar nichts.
- Die Werte kommen aus dem **Takt**, nicht aus dem Bauch (`HaltePlan`): 0, etwa ein Tag, drei Tage,
  zwei Wochen. „10 Takte“ wäre im Stundentakt eineinhalb Tage und im Wochentakt zehn Wochen.
- Der laufende Agent merkt sich `LetzterKaufZeit` als **Unix-Sekunde**, nicht als Taktnummer: Er
  führt keine fortlaufende Nummer, und ein Taktwechsel verschöbe sie stillschweigend.
- Auch sie zählt als Abweichung – bei gleichem Ergebnis gewinnt die Regel **ohne** Fessel.

**Die Stellschrauben gegen Gebühren, von der stärksten zur schwächsten:** gröberer Takt →
Mindesthaltedauer → weniger Stufen (jede Stufe ist ein eigener Kauf) → Kauffreude aus.

**Die Kauffreude wird gegen NULL gemessen**, nicht gegen die Eingabe (`Abweichung + KaufFreude/100`
in beiden Trainings). Sie ist ausdrücklich eine Übersteuerung des Lerners, und jeder Handel, den
sie zusätzlich auslöst, kostet Gebühr – sie muss sich gegen „aus“ beweisen, nicht nur gegen das,
was zufällig im Formular stand. In `KorbFein` heißt `KaufFreude = -1` „die eingestellte“, damit 0
(„aus“) ein eigener, suchbarer Wert bleiben kann.

**Die Automatik dünnt die Kauffreude nicht mehr aus.** Die Kürzung auf 0 und 30 ab drei Papieren
stammte aus der Zeit, als das Raster zusätzlich über vier Verlustgrenzen und zwei Verkaufsanteile
lief (32 Zeilen). Seit beide in der Feinsuche stecken, ist das **vollständige** Raster aus Pause
und Kauffreude mit acht Zeilen kürzer als das gekürzte von früher.

**Was Neulernen kostet, steht in der Feinsuche** – sonst vervielfachte es die ganze Suche. Was
nichts kostet, darf ins grobe Raster.

### Die Gewinnmitnahme (`Mitnahme`, `MitnahmeVarianten`)

Bis heute gab es nur einen Stopp nach unten, nie ein Ziel nach oben – unsymmetrisch. Die Ziele
kommen aus den Kursen (4, 8, 15 × `SchwankungTakt`), je einmal halb und ganz verkaufen, und immer
tritt **„keine“** mit an: Eine Gewinnmitnahme deckelt den Gewinn und hilft nur, wenn der Kurs
danach wirklich zurückkommt. Sie wird **vor** der Notbremse geprüft, damit das Ergebnis nicht an
der Reihenfolge der Zeilen hängt. Übertragen wird sie als **zweiter Satz** (`BoersenFonds.Satz2`),
in der Form, die `BoersenAgentSatz` dokumentiert – Anteil vorn.

### Reihenfolge im Schnell-Manager: erst die Zahl, dann die Erklärung (25. Dezember 2026)

Beide Ergebnisansichten (`zeigen` und `korbZeigen` in `training.js`) zeigen jetzt **zuerst den
Prüfteil, dann den Lernteil**, und erst darunter den gewählten Satz, die Erklärblöcke
(`auswahlBlock`, `weitblickBlock`, `bremsBlock`, `sturmBlock`, `haltenBlock`, `mitnahmeBlock`,
`stufenBlock`, `rasterBlock`, `fruehBlock`, `pauseVergleich`) und die Tabellen.

Der Prüfteil steht **vor** dem Lernteil, weil er die Zahl ist, die zählt – der Lernteil ist
geschönt und nur als Vergleich interessant.

Dazu: `#trVerlauf` steht jetzt **unter** `#trErgebnis` statt darüber, die Automatik-Tafel wird mit
`beforeend` statt `afterbegin` angehängt, und `zumErgebnis()` scrollt nach jedem fertigen Lauf
dorthin.

### Nach einem Verlust stand der Lerner still (25. Dezember 2026)

`TrainingSpielen` verlangte für jede Stufe den vollen Betrag. Seit der Einsatz immer das ganze
Startguthaben ist, fehlte der nach einem Verlust: bei einer Stufe fiel jeder weitere Kauf aus, bei
mehreren die letzte. Jetzt wird mit dem Rest gekauft (mit Bestand erst ab einer Viertelstufe). Das
Korb-Training konnte das schon. Unverändert feste Beträge haben der Agent im Spiel, Probelauf,
Mischer und Antrainieren.

### Ein gemeinsamer Lerner für den ganzen Index (25. Dezember 2026)

**Seit dem 30.12.2026 entfernt**, es entstehen keine neuen mehr. Schon gespeicherte Fonds laufen weiter mit (`BoersenSpielMitlauf.cs`, Rest von `BoersenGemeinsamLerner.cs`).

* **Anlass:** 33 einzelne Lerner im Stundentakt: Lernteil im Schnitt +21 %, Prüfteil −3 %, p im Schnitt 0,58.
* **Eine Q-Tabelle für alle.** Die Lernrate sinkt mit den Besuchen; mit den festen 0,1 aus
  `BoersenQAgent.Lernen` zählen nur rund die letzten zehn Fälle je Lage, mehr Daten wären wirkungslos.
* **Lernen 50 %, Auswahl 25 %, Endprüfung 25 %, für alle am selben Datum geschnitten.** Auch die
  Klassengrenzen kommen nur aus Kursen vor dem Schnitt. Nur sechs Einstellungen stehen zur Wahl.
* **Zufallstest für die Gruppe:** Alle Marktzeiten werden um denselben Bruchteil verschoben, weil
  Aktien eines Index zusammen laufen. Auf erfundenen Kursen ohne Muster schlug er in 1 von 40
  Läufen an, mit eingebautem Muster in 40 von 40.
* **`BoersenStand.Endpruefungen`** merkt sich jede Endprüfung; ab der zweiten warnt die Oberfläche.
* **Als Fonds speichern und mitlaufen lassen** (`BoersenSpielMitlauf.cs`, Fähigkeit `mitlauf`):
  `/agent/reihe/alsfonds` legt einen Fonds der Art `gemeinsam` an, mit Tabelle, Klassengrenzen je
  Papier und Startzeit. `/agent/fonds/mitlauf` (POST startet, GET Stand) rechnet nach, was er seitdem
  auf abgeschlossenen neuen Kerzen getan hätte. Keine Agenten, kein Spielgeld (höchstens 100 Agenten je Konto,
  `MaxAgenten`; ihre Kurse holt der Motor gesammelt). Der Zufallstest läuft erst nach 90 Tagen und nur über diese 90 Tage. Kaufen und
  Bearbeiten weist der Server ab. Nur Takt `60m` und `1d`. Die Tabelle geht nicht an die Oberfläche
  (`ZustandAsync` leert sie in der Kopie).

### Massenabfertigung: ein ganzer Index durch die Automatik (25. Dezember 2026)

**Seit dem 30.12.2026 entfernt, der Massentest ersetzt sie.** Geblieben ist `/agent/reihe/indizes` (`BoersenSpielIndizes.cs`).

Die Mitgliederlisten gab es **schon**: `wwwroot/boerse/spiel/indizes.json`, 24 Indizes von DAX 40
bis Stoxx Europe 600, erzeugt mit `deploy/boerse/indizes_erzeugen.py` und bisher nur vom
Marktüberblick genutzt.

**Warum im Hintergrund und nicht in der Anfrage.** Ein Automatik-Lauf braucht eine halbe bis eine
Minute, der DAX 40 also eine gute halbe Stunde. Davor sitzt der Cloudflare-Tunnel mit seiner
100-Sekunden-Grenze — eine Reihe könnte nie in einer Antwort zurückkommen, auch nicht mit dem
Rieseln aus `BoerseLang`. Also: Die Anfrage startet nur, `Task.Run` rechnet weiter, die Seite holt
alle drei Sekunden den Stand. Das überlebt ein Neuladen; beim nächsten Öffnen des Reiters ist die
laufende Reihe wieder da.

Weitere Entscheidungen:

* **Ein Papier, das scheitert, beendet nichts.** In jedem Index stecken Werte, für die der
  Kursdienst im gewählten Takt zu wenig hergibt. Sie kommen mit ihrem Grund in die Liste, die
  Reihe läuft weiter, und unter der Tafel steht, wie viele es waren.
* **1,5 Sekunden Pause zwischen den Papieren.** Vierzig Abrufe in Folge sind der sicherste Weg zu
  einer Sperre beim Kursdienst, und danach scheitern alle restlichen.
* **Die Einstellungen kommen aus einer Quelle.** `window.trAutomatikEinstellungen()` in
  `training.js`; `reihe.js` greift das Formular nicht selbst ab. Sonst liefe die Reihe irgendwann
  mit anderen Werten als der Einzellauf, und man verglich Unvergleichbares.
* **Die Rangliste warnt vor sich selbst.** Vierzig Papiere durchzurechnen und das beste zu nehmen
  heißt, aus vierzig Zufallszahlen die größte zu ziehen: Das Beste aus N Versuchen liegt allein
  durch Glück rund √(2·ln N) Streuungen über dem Mittel. Darum steht neben dem Ertrag immer der
  Abstand zum Halten, und der Hinweis unter der Tafel sagt es ausdrücklich.
* `VERLAUF_MAX` von 40 auf **250**, sonst räumt eine einzige DAX-Reihe den ganzen Verlauf leer.

### Neue Vorgabe: Stundentakt über 1,5 Jahre (25. Dezember 2026)

**Vom Nutzer gewünscht als „Stunde über 2 Jahre“ — das geht nicht**, und zwar aus einem Grund, der
nicht zu umgehen ist: `BoersenTakt` gibt `60m` ein `MaxTageZurueck` von **700** Tagen. Zwei Jahre
sind 730, mit dem Sicherheitsrand der Takt-Suche 760. Die Daten existieren schlicht nicht.
Gesetzt wurde deshalb das Nächstbeste, das trägt: **`takt: '60m'`, `jahre: 1.5`** (578 Tage, passt),
rund **3000 Takte** statt der rund 500 aus zwei Jahren im Tagestakt. Neue Zeitraum-Stufe
**1,5 Jahre**, weil es zwischen 1 und 2 nichts gab.

**Zwei Dinge, ohne die die Vorgabe wirkungslos geblieben wäre:**

1. **Der gespeicherte Formularstand hätte sie überschrieben.** `standLaden()` stellte Takt und
   Zeitraum wieder her — ausgerechnet bei denen, die das Kauftraining schon benutzt haben und
   deshalb auf 2 Jahre / Tagestakt standen. Neu: `STAND_FASSUNG = 2`. Ein Stand ohne diese Nummer
   gibt Takt und Zeitraum **nicht** mehr zurück; Wertpapiere und alle übrigen Felder bleiben.

2. **Die Takt-Suche hätte sie sofort wieder überstimmt.** `BoersenWahl.Waehlen` behält nur
   Kandidaten im Umkreis einer Marge um den **besten** Lernteil-Ertrag, und die liegt bei rund
   1,5 Prozentpunkten (`Marge`: |bester| × 0,02 × geeicht). Ein überangepasster Tagestakt mit
   +90 % schlägt damit einen Stundentakt mit +20 %, **ehe** der vorhandene Wurzel-Abzug für wenige
   Takte überhaupt greift — der entscheidet nur zwischen Gleichauf-Läufen. Genau so kam der
   DAX-Lauf zu seinen Tages- bis Wochentakten.

   Neu daher eine **harte Untergrenze vor der Wahl**: `StoffUntergrenze = 1500` nutzbare Takte
   (≈ 1000 im Lernteil ≈ 3 Beobachtungen je möglichem Fach). Es ist eine **Vorauswahl, kein
   Verbot** — gibt kein Kandidat so viel her (etwa fünf Jahre im Tagestakt), wird wie bisher unter
   allen gewählt, und ein Hinweis sagt es. Die Hinweise aus der Takt-Suche stehen jetzt voran
   (eigene Liste `taktHinweise`, weil `hinweise` erst später entsteht).

### Der eigentliche Befund: weniger Beobachtungen als Fächer (25. Dezember 2026)

**Aus dem ersten DAX-40-Lauf mit dem neuen Zufallstest**, 24 Wertpapiere. Die Zahlen beantworten
die Frage, warum nichts trägt — und widerlegen zugleich meinen eigenen Gebührenverdacht vom selben
Tag: Die Gebühren lagen bei **0,62 %** im Schnitt. Daran lag es nicht.

**Die Rechnung.** Die Q-Tabelle hat `BoersenQAgent.Lagen` = 5 × 3 × 3 × 2 × 4 = **360 Fächer**.
Aus dem Lauf:

| Takt | Prüfteil | Lernteil ≈ | Beobachtungen je Fach |
|---|---:|---:|---:|
| 1 Tag | 169 | 338 | **0,94** |
| 2 Tage | 85 | 170 | 0,47 |
| 3 Tage | 57 | 114 | 0,32 |
| 4 Tage | 43 | 86 | 0,24 |
| 5 Tage | 34 | 68 | **0,19** |

**Weniger als eine Beobachtung je Fach, im besten Fall.** Damit ist jede Q-Tabelle Auswendiglernen.
Genau das zeigen die Daten: Lernteil +92,9 % → Prüfteil −9,8 % (Infineon), +71,0 → −0,6 (Deutsche
Bank), +69,5 → −9,4 (Commerzbank), +61,3 → −1,6 (BASF). Und „ratlos in 15,2 %“ im Schnitt ist das
direkte Symptom.

**Die Falle dahinter:** `BoersenSpielAutomatik` lässt bei der Takt-Suche jeden Takt aus, dessen
Kursdienst-Reichweite kürzer ist als der Zeitraum (`jahre * 365 + 30 > MaxTageZurueck`). Wer **zwei
Jahre** wählt, schließt damit **alle feinen Takte aus** und bekommt nur Tages- bis Wochenkerzen —
also genau die Takte, in denen der Stoff nicht reicht. Der vorhandene Wurzel-Abzug für wenige Takte
mildert das, kann es aber nicht heilen, weil alle verbliebenen Kandidaten zu dünn sind.

Deshalb neu: **`Datenlage()`** in `BoersenSpielProbe.cs`, angezeigt **vor** den beiden
Nachbeurteilungen, weil sie beide erklärt. Zeigt Lernteil-Takte, besuchte Lagen (nicht alle 360 —
der Markt besucht sie nie gleichmäßig), Beobachtungen je Lage und die nötige Taktzahl für zehn
Beobachtungen. Dazu die zwei Wege: längerer Zeitraum im selben Takt (im Tagestakt 8–10 Jahre) oder
feinerer Takt über kürzere Zeit (1 Stunde über 1,5 Jahre ≈ 3000 Takte) — plus der ausdrückliche
Hinweis auf die Falle. Die Massenabfertigung stellt dieselbe Warnung **über** die Rangliste.

### Zufallstest war bei wenigen Spannen entartet (25. Dezember 2026)

**Im selben Lauf aufgefallen.** Bei einer einzigen Marktzeit-Spanne gibt es nur zwei Arten, sie und
ihre beiden Lücken umzustellen. Die 200 Proben lieferten dann 200 Kopien von zwei Ergebnissen, und
daraus wurde „p = 1,00 · 0. Perzentil“ — eine Gewissheit, die auf zwei Fällen beruhte. Betroffen
waren **8 von 24** Wertpapieren (Handel 2 oder 3), **darunter eines der beiden, die „bestanden“
hatten** (BASF, 3 Handel, p = 0,01). Nach Abzug bleibt **1 von 24** statt 2 — bei 1,2 erwarteten
also nichts.

`ZufallsVergleich` liefert ab sofort unter vier Spannen `zuWenig = true` mit Begründung statt einer
Zahl. Ab vier Spannen gibt es 4! × 5! = 2880 Anordnungen; dann sind 200 Proben eine echte
Stichprobe.

### Zweite Meinung: Zufallstest und Gebühren-Schmerzgrenze (25. Dezember 2026)

**Vom Nutzer gewünscht**, nach Recherche gemeinsam ausgewählt: A und B gebaut, **neben** dem
bisherigen Urteil, nicht an seiner Stelle. C (entwerteter Sharpe / PBO) folgt später.
`Services/Boerse/BoersenSpielProbe.cs`, Anzeige in `training.js` (`probeBlock`).

**Warum überhaupt.** Der Vergleich mit „nur halten“ sagt, ob am Ende mehr Geld da war. Er sagt
nicht, **woher** es kam. Ein Lerner, der die halbe Zeit im Markt stand, verdient in einem
steigenden Markt Geld, ohne etwas zu wissen – und verliert gegen „nur halten“, ohne etwas falsch
gemacht zu haben. Beides sieht in der alten Zahl gleich aus.

**A – Zufalls-Gegenspieler mit gleicher Marktzeit** (Monte-Carlo-Permutationstest, 200 Proben).
Seit 27.12.2026 wandert mit jeder Spanne auch der Anteil mit, den der Lerner je Takt im Markt hatte (`anteile`). Vorher steckte
der Zufallshändler sofort alles hinein und gewann bei steigenden Kursen schon dadurch; ältere p-Werte sind deshalb zu schlecht.

Gewürfelt wird **nicht die Handelsrichtung**, sondern die **Reihenfolge der Zeitabschnitte**. Das
ist der entscheidende Konstruktionspunkt, und die Recherche hat die erste Idee gekippt: Die
Richtungs-Variante ist bei Nur-Kaufen-Systemen nachweislich blind, weil der Aufwärtstrend in der
Mischung erhalten bleibt (gemeldete Fehlalarmquote 5,3 % statt 5 %). Beim Mischen der Abschnitte
bleiben Anzahl und Dauer Stück für Stück erhalten, nur ihre Lage ändert sich – der Zufallshändler
frisst also denselben Trend.

Die **Gebühren werden gleich gemacht**, nicht nur ähnlich: Der Zufallshändler zahlt genau den
Gebührenbetrag des Lerners, gleichmäßig auf seine Spannen verteilt. Sonst gewänne er allein
dadurch, dass er seltener handelt (der Lerner steigt über mehrere Stufen ein).

Fester Würfel-Startwert (`Random(20261225)`): Ein Perzentil, das bei jedem Neuladen wackelt, lädt
dazu ein, so lange neu zu rechnen, bis es gefällt – also genau die Überanpassung, die der Test
aufdecken soll.

Dafür schreibt `TrainingSpielen` auf Wunsch die **Marktzeit-Spannen** mit (neuer Parameter
`spannen`, im Raster null, damit dort nichts angelegt wird).

**B – Gebühren-Schmerzgrenze.** Derselbe Prüfteil bei zwölf Gebührenhöhen von 0 bis 50 je Handel;
gesucht ist die Stelle, an der der Vorsprung auf null fällt, linear zwischen den Stützpunkten
geschätzt. Neuer Parameter `gebuehrErsatz` in `TrainingSpielen`. Der Lerner wird dabei **nicht neu
gelernt** – die Frage lautet „was kostet dieses Verhalten bei anderen Gebühren“, nicht „wie
verhielte er sich, wenn Handeln billiger wäre“.

**Dabei nötig geworden:** Der Prüfteil lernte seine Tabellen bisher selbst (`modelle = null`). Bei
dreizehn Läufen wäre das dreizehnmal dieselbe Arbeit gewesen. Sie werden jetzt einmal vorab
gelernt (`pruefModelle`) und an alle Läufe gereicht. Das Lernen hat einen festen Startwert
(`Random(12345)`), die Kurve ist also eine echte Gebührenkurve und kein Rauschen – geprüft, bevor
gebaut.

**Die Massenabfertigung nutzt A mit:** `pWert` und `perzentil` je Zeile, eigene Spalte, dritte
Sortierung **„Zufallstest ↑“** (kleinster p-Wert zuerst) und in der Übersicht „bestanden x von y,
bei reinem Zufall wären es rund z“. Das ist die einzige Ordnung, die nach **Können** sortiert statt
nach Ergebnis – vierzig Papiere nach rohem Ertrag zu sortieren liefert die glücklichsten.

**Nebenbei behoben:** Der Prüfbericht verwies noch auf „Feld 5“, das am selben Tag entfallen war.

### Fonds direkt löschen (25. Dezember 2026)

**Vom Nutzer gewünscht.** Den Knopf gab es schon — aber ganz unten in der Karte, hinter dem
vollständigen Kaufbogen und hinter bis zu sechs „Auto-Sätze“-Knöpfen. Bei einem Korb aus sechs
Papieren musste man dafür an der halben Seite vorbeiscrollen. Jetzt steht **✕ Löschen** oben rechts
im Kopf jeder Karte und als ✕ in jeder Zeile der Vergleichstafel; der alte Knopf unten bleibt, wer
ihn kennt, soll ihn nicht neu suchen.

Zwei Dinge dabei mitgemacht:

* **Ein laufender Fonds wird jetzt vorher abgefangen**, statt erst vom Server zurückgewiesen zu
  werden. Die Meldung nennt, wie viele Agenten noch für ihn handeln, und sagt, was zu tun ist.
* **Die Rückfrage sagt, was wirklich verschwindet**: die Aufzeichnung (welche Papiere zusammen
  trainiert wurden, welche Einstellung jeder Lerner bekam, was im Prüfteil herauskam) — und was
  nicht: Depot, Geld und alle Agenten, die nicht zu diesem Fonds gehören. Ein Fonds besitzt nichts.

### „Unterschied fast 95 Prozent im Minus“ nach der ersten DAX-Reihe (25. Dezember 2026)

**Vom Nutzer gemeldet**, gleich nach der ersten Massenabfertigung. Zwei eigene Fehler und eine
echte Ursache.

**Eigener Fehler 1: Die Spalte „Handel“ stand bei jedem Wertpapier auf null.** `ZeileLesen` las
`pruefung.handel` — ein Feld, das es nicht gibt. Der Prüfteil liefert `kaeufe` und `verkaeufe`
getrennt. Das sah aus, als hätte der Lerner nie gehandelt, und verdeckte zugleich die Zahl, an der
die wahre Ursache abzulesen ist. Jetzt `kaeufe + verkaeufe`.

**Eigener Fehler 2: Die Reihe schickte vier Felder weniger als ein Einzellauf** — `stufen`,
`rasterWeite`, `jagd`, `jagdZiel`. Damit rechnete sie mit anderen Einstellungen als ein Einzellauf
desselben Papiers, also genau dem Vergleich, für den sie gedacht ist. Alle vier gehen jetzt mit,
client- wie serverseitig.

**Die echte Ursache liegt bei den Gebühren**, und sie ist nachgemessen, nicht geraten: Im
Spielstand steht `feeFixed = 1`, `feePct = 0`, **`feeMin = 5`** — also **5 € auf jeden Handel,
egal wie klein**. `GebuehrAnteil` rechnet das auf den Einsatz **je Stufe** um, und die Automatik
probiert `AutoStufen = [1, 2, 4, 8]`. Bei acht Stufen handelt der Lerner mit einem Achtel des
Einsatzes und zahlt dieselben 5 €, der Gebührenanteil verachtfacht sich also gegenüber einer Stufe.
`GebuehrAnteil` deckelt erst bei 5 % **je Handel** — ab einem Einsatz von 100 € oder weniger je
Stufe kostet jeder Handel ein Zwanzigstel des Einsatzes.

Damit man das nicht wieder erraten muss, liefert die Reihe jetzt drei Diagnosezahlen je Zeile
(`gebuehrAnteil`, `unbekanntAnteil`, `takte`), zeigt Gebühren und Taktzahl als eigene Spalten und
schreibt neben einen Unterschied unter −5 Prozentpunkten die **stärkste** Ursache: „Gebühren x %“,
„ratlos in x %“ oder „Markt lief davon“. Über der Tafel steht eine Übersicht über alle Zeilen mit
derselben Unterscheidung — eine schlechte Zeile ist Pech, vierzig schlechte sind eine Ursache.

### Sortieren im Verlauf und bei den Fonds (25. Dezember 2026)

Beide Listen behalten „neueste zuerst“ als Grundordnung und bekommen Knöpfe: **Wertsteigerung ↓**,
**Abstand zum Halten ↓**, **Nur positive**.

Bei den Fonds steckt die eigentliche Frage darin, **welche** Wertsteigerung gemeint ist — ein Fonds
hat zwei, und sie meinen Verschiedenes: ein laufender den echten Gewinn seit dem Kauf, ein noch
nicht gekaufter nur den Prüfteil aus dem Training, also eine Rückrechnung. Beide wortlos in eine
Spalte zu werfen wäre ein stiller Vergleich von Rückrechnung mit Wirklichkeit. Deshalb nennt jede
Karte beim Sortieren, welche der beiden Zahlen sie an diese Stelle gebracht hat, und über der Liste
steht es noch einmal.

**Dabei gefunden und mitbehoben:** Der Filter hätte auch das Nachschlagen nach Kennung getroffen —
`liste().find(x => x.id === id)` stand an zehn Stellen, darunter Kaufen, Stoppen und Bearbeiten.
Mit eingeschaltetem Filter hätten diese Knöpfe ins Leere gelaufen, auch die im Reiter „Handeln“,
der denselben Kaufbogen zeigt und vom Filter nichts weiß. Alle zehn gehen jetzt über `alle()`,
ungefiltert.

### Totraum in der Ladeanzeige (25. Dezember 2026)

**Vom Nutzer gemeldet.** Zwei Ursachen, und die zweite war keine Schönheitsfrage:

1. `Starten()` setzte `Was = abschnitt`, der Balken zeigte also „Kauftraining:
   Kauftraining“ bei 0 Prozent, solange die Kurse geholt wurden — und das dauert. `Starten`
   nimmt jetzt einen Text für den ersten Schritt („Kurse holen und ausmessen“), und die Oberfläche
   setzt den Abschnitt nur davor, wenn er etwas anderes sagt.
2. **`Abschnitt()` stieg aus, wenn es noch keinen Stand gab.** Die Automatik rief `Starten` nur bei
   eingeschalteter Takt-Suche — ohne sie hatte sie über den **ganzen** Lauf keinen Fortschritt,
   nicht bloß am Anfang. `Abschnitt()` legt jetzt selbst einen Stand an, und die Automatik meldet
   sich ab dem ersten Augenblick.

Dazu fragt der Balken **sofort** statt erst nach einer Sekunde — die erste Sekunde war garantiert
leer, und genau sie sieht man am Anfang am deutlichsten.

### Fonds bearbeiten (25. Dezember 2026)

**Vom Nutzer gewünscht.** `FondsBearbeitenAsync` in `BoersenSpielFonds.cs`, Endpunkt
`/agent/fonds/bearbeiten`, Knopf „Bearbeiten“ je Fondskarte mit aufklappbarem Formular.
Fähigkeit `fondsbearbeiten` in `BoersenSpiel.Koennen`.

**Löschen gab es schon** — serverseitig samt der richtigen Weigerung bei laufenden Fonds, und der
Knopf stand auch in der Oberfläche. Es fehlte nur das Bearbeiten.

Drei Gruppen, und die Grenzen sind der eigentliche Inhalt dieser Arbeit:

1. **Immer änderbar:** Name, Notiz, Verkaufsanteil, Kauffreude, Mindesthaltedauer, Sturmwarnung,
   Modus. Das sind Dinge, die ein Agent bei jedem Takt ohnehin neu liest. Sie werden im selben
   Zug **in die laufenden Agenten geschrieben** — sonst stünde im Fonds etwas anderes als das,
   wonach gehandelt wird, und das wäre schlimmer als gar keine Änderung.
2. **Nur vor dem Kauf:** Startguthaben, Einsatz, Stufenzahl, Rasterweite, Stufenprofil — und
   **die Verlustgrenze**. Die ersten stecken in offenen Positionen bzw. in den gelernten
   Tabellen. Die Verlustgrenze ist der interessante Fall: Beim Agenten ist sie keine Zahl,
   sondern eine **Regel** (`BoersenAgentSatz`, aus `f.Satz` gelesen), die ihre Treffer mitzählt
   und im Reiter „KI-Agent“ von Hand geändert worden sein kann. Sie zu überschreiben würfe beides
   weg; sie *nicht* zu überschreiben ließe den Fonds über seine eigenen Agenten lügen. Ein klares
   Nein ist besser als beides. (Das war ein Fehler im ersten Entwurf: Dort stand die Verlustgrenze
   in Gruppe 1, und die Agentennotiz behauptete eine Änderung, die gar nicht stattfand.)
3. **Nie änderbar:** die Wertpapiere. An ihnen hängen die Zahlen aus dem Training; tauscht man
   eines aus, stünden darüber weiter die Zahlen eines Laufs, der es nie gesehen hat. Für eine
   andere Mischung gibt es „Ins Kauftraining laden“.

Der Server weist eine Anfrage, die ein gesperrtes Feld enthält, **zurück**, statt es still zu
verschlucken; die Oberfläche schickt es bei laufenden Fonds gar nicht erst mit.

### „Wie soll er handeln?“ (29. Dezember 2026, Können `fondshandeln`)

**Vom Nutzer gewünscht.** Je Wertpapier eines Fonds entscheidet der Lerner (Sätze nur zum Verkaufen) oder allein eigene Sätze. Steht in
`BoersenFondsPapier.Eigen`, null = wie trainiert; das Antrainierte bleibt daneben erhalten. Server: `BoersenSpielFondsHandeln.cs`
(`Handelsweise` ist die eine Stelle, die sagt, was gilt; der Kauf fragt sie auch), GET/POST `/agent/fonds/handeln`. Oberfläche: `fonds.js` →
`handelnZeigen`, Satzfeld und Baukasten über `window.satzHelfer` aus `agent.js`. Laufende Agenten ändern sich sofort mit, aber nur die
mitgeschickten Papiere. Eigene Sätze machen höchstens einen Schritt je Takt, höchstens einen Tag Wartezeit (`SchrittPause`).
Eingefrorene Fonds (`Gemeinsam`) sind gesperrt.

### „Kaufspanne nach unten muss größer 0 sein“ – zum vierten Mal dieselbe Falle (25. Dezember 2026)

**Vom Nutzer gemeldet**, der Fondskauf scheiterte im Normalfall. `Zahl(..., pflicht: false)` prüft
`positiv` **vor** jeder eigenen Bereichsprüfung, die danach im Code steht — eine 0 fliegt also
raus, obwohl die Zeile zwei weiter ausdrücklich „0 = aus“ erlaubt.

Das war heute schon bei Mindesthaltedauer, Sturmwarnung, Rasterweite und Weitblick so. Damit es
nicht ein fünftes Mal kommt, hier die Regel zum Nachgreifen:

> **Steht hinter dem `Zahl(...)`-Aufruf ein `?? 0`, dann ist 0 ein gültiger Wert — und dann MUSS
> `positiv: false` dabeistehen.**

Danach abgesucht, zwei Fundorte, beide behoben:

* `BoersenSpielFonds.cs` – `kaufAbProz` und `kaufBisProz` (der gemeldete Fehler).
* `BoersenSpielVorlagen.cs` – `startGeld`. Das hätte **„Jetzige Werte als Vorlage speichern“** bei
  leerem Startguthaben-Feld getroffen; die Prüfung dahinter fängt erst unter 0 an, 0 ist also
  gewollt.

Übrig bleibt nur `BoersenKurse.cs:285` (`regularMarketPrice`), und das ist ein anderer Fall: Dort
wird die Antwort des Kursdienstes gelesen, kein Nutzerfeld, und ein Kurs von 0 wäre tatsächlich
ein Fehler.

### Hat Solana einen Vorteil? Teils – aber nicht im Kauftraining (25. Dezember 2026)

**Vom Nutzer vermutet**, und die Vermutung trifft etwas Echtes, nur an anderer Stelle:

* **Der Reiter „KI-Agent“** hat vier fertige Profile (`QPROFILE` in `agent.js`), deren Lernfenster
  und Durchgänge aus Probeläufen auf **SOL-USD seit 2021** stammen (34 rollende Halbjahre im
  Tagestakt). Sie heißen auch so: „Solana – vorsichtig“, „Solana – ausgewogen“. Diese Profile an
  Solana zu messen heißt, sie an den Kursen zu messen, auf die sie eingestellt wurden. Der
  Hilfetext in `index.html` sagt das jetzt dazu, statt es nur als Vorteil zu verkaufen.
* **Das Kauftraining benutzt sie nicht.** `TrainingKandidatenTag` / `-Stunde` ist eine
  neutrale Leiter („kurzes/mittleres/langes Gedächtnis“), für jedes Papier dieselbe, und es wird
  jedes Mal von vorn gelernt — das Training **speichert nichts** je Papier.

Was Solana im Kauftraining trotzdem bevorteilt, ist baulich und hat mit Einstellungen nichts
zu tun: **Krypto handelt rund um die Uhr.** Im gemeldeten Lauf ergab Bechtle im 11-Stunden-Takt
über 359 Tage **206 Takte** (also 6,3 Handelsstunden je Tag); Solana ergäbe bei 24 Stunden rund
**783** — fast das Vierfache. Mehr Takte heißt mehr gelernte Lagen, heißt weniger „Lagen ohne
Erfahrung“ im Prüfteil, heißt: Der Lerner hat dort überhaupt eine Meinung. Dazu erlaubt Krypto
Bruchstücke (`BoersenSpiel.cs`: `if (q.Type == "CRYPTOCURRENCY") bruchstuecke = true;`), der
Einsatz geht also glatt auf.

**Was das nicht erklärt:** einen Vorsprung gegenüber bloßem Halten. Mehr Daten lassen den Lerner
häufiger handeln und kompetenter aussehen; sie schenken ihm keinen Sieg über Kaufen und
Liegenlassen.

### „Takt mitsuchen“ von Haus aus an (25. Dezember 2026)

Der Takt war an jedem bisher gerechneten Papier die wirksamste einzelne Stellschraube: Im
gemeldeten Lauf lagen zwischen bestem und schlechtestem Takt **25 Prozentpunkte** (+24,8 % bei
17 Stunden gegen −0,7 % bei 1 Stunde) — mehr, als jede andere Schraube ausmacht. Wer ihn nicht
mitsucht, rät ihn. Kostet etwa die dreifache Rechenzeit; abschalten geht weiterhin.

### „Wieso nur so wenige Handel?“ – Lagen ohne Erfahrung (25. Dezember 2026)

**Vom Nutzer gefragt.** Antwort: In einer Marktlage, die beim Lernen nie vorkam, tut der Lerner
nichts — und zwar nicht, weil Nichtstun sich gelohnt hätte, sondern weil er keine Meinung hat.
Das steht so im Code: `BoersenQAgent.Einstieg` lässt eine unbesuchte Lage nie als Kaufsignal
gelten, und `Zug` verlangt für einen Verkauf ausdrücklich `m.Besuche[lage] > 0`. `Beste()` fängt
bei Handlung 0 (= halten) an und wechselt nur bei *echt* größerem Q-Wert; bei lauter Nullen bleibt
es bei halten.

Im Lernteil kommt das kaum vor — dort stammen die Lagen aus denselben Kursen. Im Prüfteil oft. Im
gemeldeten Lauf standen nur 118 der 360 Lagen überhaupt zur Verfügung, und die Handelsquote fiel
von 43 je 100 Takte (Lernteil) auf 4,3 (Prüfteil) — **ein Zehntel**.

**Gemessen statt behauptet:** `BoersenQAgent.HandlungMitKenntnis` meldet jetzt mit, ob die
befragte Zeile je besucht wurde; `TrainingLauf.UnbekannteLagen` zählt sie. Im Bericht steht eine
Karte „Lagen ohne Erfahrung“ und ein Satz, der die geringe Handelszahl einordnet — er trennt
ausdrücklich die beiden Fälle: *ratlos* (hoher Anteil unbekannter Lagen) gegen *er wollte nicht*
(niedriger Anteil). Dazu die Mechanik: Bei einer Stufe gibt es je Runde genau einen Kauf, und ein
Verkaufsanteil unter 100 % braucht mehrere Verkäufe zum vollständigen Ausstieg — „1 Kauf,
2 Verkäufe“ ist dann eine einzige Runde.

Abhilfe, die der Text nennt: längerer Zeitraum, gröberer Takt oder **kleinere** Rasterweite (die
fasst mehr Marktzustände zu derselben Lage zusammen, sodass weniger unbekannt bleiben).

### Warum die Automatik so lange lud – sie lernte 160-mal dasselbe (25. Dezember 2026)

**Vom Nutzer gefragt**, und die Antwort war nicht „zu viele Zeilen“, sondern eine fehlende
Zwischenspeicherung.

Das Automatik-Raster hat nach den Erweiterungen von heute 4 Notbremsen × 5 Verkaufsanteile ×
2 Pausen × 4 Kauffreuden × 4 Stufenzahlen = **640 Zeilen** (heute früh waren es 96), jede mal rund
neun Gedächtnisse — und für **jede einzelne** wurde von vorn gelernt. Lernen ist mit Abstand der
teuerste Teil.

Dabei hängen die Tabellen nur an zwei Dingen: am Gedächtnis und an der Gebühr, und die Gebühr
hängt allein am Betrag je Stufe. **Notbremse, Verkaufsanteil, Pause und Kauffreude ändern an der
Gebühr nichts** — sie greifen erst beim Spielen, auf fertigen Tabellen. Von 5.760 Lernläufen
bleiben damit 4 Einsatzhöhen × 9 Gedächtnisse = **36**. `AutoGrundlage` hat jetzt denselben
`_tabellen`-Zwischenspeicher, den `TrainingGrundlage` und `KorbGrundlage` längst haben.

**Es fällt dabei nichts weg und nichts wird ungenauer.** Der Korb war nie betroffen: Seine
Automatik teilt eine einzige `KorbGrundlage` über alle Rasterzeilen und nutzt deren Speicher schon.

### Abgeschmückt: Kauffreude × Gewinnmitnahme (25. Dezember 2026)

Die einzige Stelle, an der wirklich etwas weggenommen wurde. Beide sind reine Durchläufe, aber
zusammen 7 × 19 = **133 Varianten je gelernter Tabelle** — und sie haben wenig miteinander zu tun:
Die Kauffreude entscheidet, ob überhaupt **eingestiegen** wird, die Gewinnmitnahme, wann
**ausgestiegen** wird. Jetzt läuft die Kauffreude über alles, womit sie zusammenhängt (Gedächtnis,
Notbremse, Stufenprofil, Einsatzhöhe, Rasterweite), und die 19 Gewinnmitnahmen laufen einmal bei
der eingestellten Kauffreude: 7 + 19 = 26 statt 133, also rund **fünfmal weniger** Durchläufe bei
unveränderter Abdeckung jeder einzelnen Stellschraube.

### Der letzte Stand überlebt das Neuladen (25. Dezember 2026)

`standSichern` / `standLaden` in `training.js`, Schlüssel `bh-training-stand` im localStorage.
Gemerkt werden die Wertpapiere, Zeitraum, Takt, Charakter und **jedes** Eingabefeld des Formulars
— letztere allgemein über ihre id, damit später hinzukommende Felder von selbst mitwandern.

Bewusst **nicht** gemerkt: das Suchfeld (ein halb getippter Name samt alter Trefferliste hilft
niemandem) und die Ergebnisse (sie gehören zu Kursen, die beim nächsten Laden schon andere sind;
eine alte Zahl über einem neuen Formular wäre schlimmer als gar keine). Beim Laden wird geprüft
statt geglaubt — im localStorage kann auch etwas von einer älteren Fassung stehen.

### Das Urteil steht jetzt auf dem Mittelwert (25. Dezember 2026)

Umsetzung des Benchmark-Funds von eben. Statt „in b von k Fenstern besser als Halten“ rechnet
`BoersenSpielWeiter.cs` jetzt den **Mittelwert des Mehrertrags** über die Fenster, dazu aus deren
Streuung den **Messfehler** (Streuung ÷ √k) und das Verhältnis beider. Das Urteil staffelt sich
daran: unter 1 Messfehler heißt „kein Unterschied“, ab 2 heißt es etwas. Das Abzählen steht
weiterhin als Nebensatz da, zur Einordnung.

Feld 10 ist von Haus aus auf **„an, und mit mehreren Einteilungen prüfen“** vorausgewählt.

**Gesamturteil über alle acht Einteilungen** (`gesamtUrteil` in `training.js`): Gefragt war, „das
Beste zu ermitteln“. Die beste Einteilung *auszusuchen* gibt es weiterhin nicht – die Fensterzahl
ist keine Stellschraube des Agenten, sondern die Einstellung des Messgeräts. Stattdessen werden
alle acht **zusammengelegt**: ein Schnitt, dazu die Spanne zwischen ihnen. Als Fehlermaß dient
ausdrücklich die Spanne *zwischen* den Einteilungen und nicht die Summe ihrer inneren Fehler – die
acht sehen dieselben Kurse, nur anders geschnitten, sind also nicht unabhängig, und sie wie
unabhängige zu behandeln würde Genauigkeit erfinden. Kippt das Vorzeichen zwischen den
Einteilungen, sagt das Gesamturteil genau das: Das Urteil hing an der Einteilung.

Dazu reicht die Oberfläche jetzt den **ganzen** gefundenen Agenten an die Prüfung weiter
(Kauffreude, Rasterweite, Stufenzahl, Profil, Mitnahme, Haltedauer, Sturm, Bremsbezug, Pause) –
der Serverteil dafür kam im Schritt davor, die Oberfläche schickte es noch nicht mit.

### „Sitzung abgelaufen“ war Cloudflare, nicht die Anmeldung (25. Dezember 2026)

**Vom Nutzer gemeldet**, und die Ursache lag nicht dort, wo die Meldung hinzeigte.

Vor der Anwendung steht ein **Cloudflare-Tunnel** (`blueprinthub-tunnel.service`, `cloudflared`;
Caddy und nginx laufen nicht). Cloudflare bricht jede Anfrage ab, die nach **100 Sekunden** noch
keine Antwort *begonnen* hat — Fehler 524, zurück kommt eine HTML-Seite. `antwortLesen` in
`app.js` sah „kein JSON“ und meldete „Sitzung abgelaufen – bitte die Seite neu laden und
anmelden“. Angemeldet war der Nutzer die ganze Zeit; der Server rechnete nur noch.

Ausgelöst hat es die Arbeit von heute selbst: Der Korb mit fünf Papieren lief nach der
Kauffreude-Kreuzung (×7), der Stufenzahl-Spalte (×4) und den breiteren Verkaufsanteilen (×1,7)
weit über die 100 Sekunden.

**Die Lösung ist kein höheres Zeitlimit** — das lässt sich bei Cloudflare nicht stellen —,
sondern `BoerseLang` in `Program.cs`: Kopfzeilen sofort raus, und solange gerechnet wird, alle
zehn Sekunden ein **Leerzeichen**. Eine begonnene Antwort läuft nicht in die 100 Sekunden, und
führende Leerzeichen sind in JSON erlaubt. Die fünf langen Endpunkte (training, automatik,
weitertraining, korbtraining, korbautomatik) gehen darüber.

**Der Preis:** Sobald das erste Byte draußen ist, lässt sich der Statuscode nicht mehr ändern.
Fehler kommen dort mit **200** und einem `error`-Feld; `antwortLesen` prüft jetzt beides. Ein
Namenskonflikt besteht nicht — kein Ergebnis trägt selbst ein `error`-Feld.

Nebenbei: Meine eigenen Deploys haben seine laufenden Aufträge mehrfach abgeschossen (jeder
Deploy startet den Dienst neu). Das ist unvermeidlich, aber es erklärt einen Teil der Abbrüche.

### Die Stufenzahl galt nur halb (25. Dezember 2026)

Nachtrag zum Formularfeld von vorhin: `TrainingStufen = 4` stand noch an sechs Stellen, an denen
die **eingegebene** Zahl gelten muss. Die Folge war ein Lauf, der sich selbst widersprach – wer 2
eintrug, bekam eine Gebührenschätzung für halbe Stufen und ein Spiel mit Vierteln.

* `KorbGrundlage.TeilEinsatz` teilte durch 4, während die Kursanalyse im selben Lauf schon mit der
  Eingabe rechnete. Die Klasse hat jetzt ein `Stufen`-Feld, das beim Anlegen gesetzt wird.
* Drei weitere Korb-Stellen rechneten den Betrag je Stufe mit der 4 aus (`g.Stufen`, bzw. beim
  Ergebnis `x.F.Stufen`, weil dort die **gefundene** Zahl gilt).
* **`TrainingLernteil` wog die Gedächtnisse mit vier Stufen ab.** `g.Einsatz` ist der Betrag *je
  Stufe* und schon mit der Eingabe gerechnet – bei einer Eingabe von 2 kamen also doppelt so viele
  Euro in den Markt wie gewollt, und das Gedächtnis wurde unter Bedingungen ausgesucht, unter denen
  danach nie gehandelt wurde. Das war der schwerste der sechs.
* Zwei Rückfallwerte in `TrainingAuswerten` fielen auf 4 statt auf die Eingabe zurück.

### Takt-Listen anderswo nachgezogen (25. Dezember 2026)

`agent.js` entschied mit `/^(2h|4h|12h|2d|3d)$/`, ob der Hinweis „gezählt werden Kerzen, nicht
Uhrzeit“ erscheint. Seit der Takt-Leiter fehlte er genau bei den neuen Halbstundenstufen. Jetzt
umgekehrt gefragt: Alles, was **keine Grundkerze** ist (`5m|15m|60m|1d|1wk|1mo`), entsteht durch
Zusammenfassen und bekommt den Hinweis.

`autosaetze.js` kannte sechs Takte, jetzt zehn (15m, 60m, 2h, 4h, 12h, 1d, 2d, 3d, 1wk, 1mo). Die
halben Stunden stehen dort bewusst **nicht**: Sie entstehen aus 15-Minuten-Kerzen, die es nur für
knapp zwei Monate gibt – zu wenig Geschichte für einen Satz, der dauerhaft laufen soll. Die Liste
meldete einen unbekannten Takt schon vorher als Anmerkung, verschluckte ihn also nicht.

### Feld 5 „Wie viel Geld darf er einsetzen?“ ist entfallen (25. Dezember 2026)

Es war fast immer dieselbe Zahl wie das Startguthaben, und die Einsatzhöhe sucht das Training
ohnehin selbst (Faktor 0,4–2,0). Das Feld war nur der **Anker** dieser Suche. Jetzt ist der Anker
Vollgas: `einsatz = start`, und die Suche darf von dort heruntergehen.

**Vollgas ist nicht immer das Beste** – wer alles im Markt hat, hat nichts für den nächsten
Rücksetzer –, aber genau das ist die Frage, die die Suche beantwortet, und besser als eine Zahl
von Hand. Der gefundene Betrag steht im Bericht und geht in Fonds und Agent mit; ins Formular wird
er nicht mehr zurückgeschrieben, weil es dort kein Feld mehr gibt.

Die Felder sind neu durchnummeriert (1–10 statt 1–11).

### Die Kauffreude läuft kreuz und quer (25. Dezember 2026)

Sie stand bisher im `umfeld`: erst den Sieger suchen, dann an ihm die Kauffreuden durchprobieren.
Das findet nur, was zu einer **bereits gewählten** Einstellung passt – dabei ändert die Kauffreude,
*wann überhaupt* gekauft wird, also auch, welche Notbremse und welche Einsatzhöhe sinnvoll sind.

Jetzt läuft das ganze Grobraster **einmal je Kauffreude** (`GrobRaster` in einer Schleife über
`KaufFreuden`). Das kostet Laufzeit, aber **kein zusätzliches Lernen**: Die Kauffreude ändert die
Gebühr nicht, also auch nicht die Q-Tabellen – sie werden wiederverwendet. Es sind reine
Durchläufe, davon siebenmal so viele.

### Stufenzahl im Automatik-Raster, Verkaufsanteil verbreitert (25. Dezember 2026)

`AutoStufen = [1, 2, 4, 8]` ist eine neue Spalte in beiden Automatik-Rastern. Nicht die ganze
Leiter 1–8: Jede Stufenzahl ändert den Betrag je Stufe und damit die Gebühr, also muss für jede neu
gelernt werden – das ist die teuerste Spalte. Vier Werte spannen den Bereich auf, die
Zwischenwerte sucht danach die Feinsuche. Der Gesamteinsatz bleibt dabei gleich; nur seine
Aufteilung ändert sich. Der Sieger reicht seine Stufenzahl an das Abschlusstraining weiter.

`BremsAnteile` gab **zwei** Verkaufsanteile zurück – nach `benchmarks/04-raster.py` das gröbste
Gitter im ganzen Programm (rund ein Drittel Rasterverlust). Jetzt sechs: der eingestellte plus
100/80/60/40/25. `AutoVerkaufAnteil` ebenso von drei auf fünf.

### Stufenzahl und Rasterweite im Formular (25. Dezember 2026)

Beide waren vorher nicht eingebbar: `TrainingStufen = 4` war eine **Konstante**, die Rasterweite
startete fest bei 1. Jetzt liest `StellungLesen` `stufen` (1–8) und `rasterWeite` (0,2–4).

**Es sind Startwerte, keine Festlegungen.** Die Suche probiert weiter die ganze Leiter durch; was
eingetragen ist, wird zum **Anker der Sparsamkeitsregel**: `Abw` misst jetzt
`|z.Weite − e.RasterWeite|` statt `|z.Weite − 1|` und zusätzlich `|z.Stufen − e.Stufen| / 8`. Und
die Weiten im Grobraster sind **Vielfache** der eingestellten, keine absoluten Zahlen – bei der
Vorgabe 1 bleibt alles wie vorher.

### Gewichte: welche Stellschraube den Prüfteil trägt (25. Dezember 2026)

`Gewichte()` in `BoersenSpielTraining.cs` rechnet die `GewichteProbe = 24` besten Zeilen auf der
**ersten Hälfte** des Prüfteils nach und teilt sie je Stellschraube am Mittelwert: große Werte
gegen kleine. Der Unterschied der Durchschnitte ist das „Gewicht“.

**Warum nicht auf dem ganzen Prüfteil:** Weil er dann keiner mehr wäre. Wer alle Einstellungen auf
der Zahl nachrechnet, die hinterher das Urteil sein soll, hat sie verbraucht. Es ist dieselbe
Teilung wie bei der Jagd (`PruefMitte`), und sie ist genau dafür da.

Die Liste ist eine **Rangfolge, kein Rezept**: 24 Punkte, Unterschiede von ein, zwei Punkten
entstehen von selbst. Stehen alle Gewichte nahe null, liegt es an keiner einzelnen Schraube.

### Die Automatik übernahm die falschen Werte (25. Dezember 2026)

`autoUebernehmen` schrieb den **Raster-Sieger** ins Formular. Das Raster findet aber nur vier
Stellschrauben – Notbremse, Verkaufsanteil, Pause, Kauffreude –, und danach läuft das
abschließende Training mit **voller Feinsuche**, die Notbremse, Verkaufsanteil, Kauffreude und
**Einsatzhöhe** oft noch einmal ändert.

Oben stand deshalb etwas anderes, als das Ergebnis darunter sagte: **Wer auf „Training starten“
drückte, bekam nicht heraus, was er gerade gelesen hatte.** Jetzt haben die Werte des
Abschlusstrainings Vorrang, die Einsatzhöhe wird mit übernommen, und eine vom Training gefundene
Pause in Takten landet im Zahlenfeld statt in „keine/aus den Kursen“.

Beim Korb heißt `einsatz` schon die Summe über alle Papiere, beim einzelnen Papier ist es der
Betrag je Stufe und `gesamt` die Summe – der Aufrufer bringt beides auf `gesamt`.

Dazu: Die `KAUFFREUDE`-Liste im Formular kannte nur 0/15/30/50/100, das Suchgitter aber
0/8/15/22/30/40/50. Ein gefundenes 8, 22 oder 40 ließ sich nicht zurückschreiben und verschwand
lautlos. **Wer ein Suchgitter ändert, muss die Auswahlliste daneben mitziehen.**

### Korb schrumpfte das Startguthaben – behoben (25. Dezember 2026)

Das Einzeltraining lässt das Startguthaben mit der Einsatzhöhe **wachsen**, aber nicht
**schrumpfen** (`StufenStart`: `faktor <= 1 ? g.Start : g.Start * faktor`). Nach oben muss es
mitwachsen, sonst ließe sich eine große Stufe gar nicht bezahlen; nach unten gibt es keinen
solchen Grund.

Der Korb multiplizierte dagegen in **beide** Richtungen (`start = start * fein.Faktor`). Bei einem
gefundenen Faktor von 0,66 stand im Bericht deshalb ein Startguthaben von „6.614,06 €“, obwohl
10.000 € eingetippt waren – **und bei jedem Lauf ein anderes**, weil der Faktor jedes Mal ein
anderer war. Jetzt gilt im Korb dieselbe Regel.

### `#trFaecher` wurde nie geleert (25. Dezember 2026)

Die Tafel der mehrfachen Einteilungen blieb nach einem Lauf stehen – sie war die einzige der vier
Ergebnisflächen ohne Aufräumen. Danach las man die Meldung des **alten** Laufs über dem neuen
Ergebnis, im schlimmsten Fall ein „Abgebrochen“, obwohl gerade alles durchgelaufen war. Jetzt
leeren alle drei Starter (`starten`, `korbStarten`, Automatik) `#trFaecher` **und**
`#trAnalyseErgebnis`, ehe sie anlaufen.

Dazu: `weiterAnfrage` schickte `r.einsatz * r.stufen` statt des gemeldeten `r.gesamt`. Nach der
Einsatzhöhen-Suche und dem Runden war das nicht immer dasselbe, und ein Cent zu viel brach die
Prüfung mit „Der Einsatz muss mindestens 4 betragen …“ ab. Jetzt `r.gesamt`, am Startguthaben
gedeckelt, und eine Wache gegen den Fall, dass zuletzt ein Korb gerechnet wurde.

### Die Taktleser-Regex muss vier Ziffern können (25. Dezember 2026)

`EigeneZahl()` in `BoersenTakt.cs` hatte `\d{1,3}`. Die Taktleiter geht bis 18,5 Stunden, und das
sind **1110 Minuten** – vier Ziffern. `1050m` und `1110m` fielen durch und warfen „Takt: 5m, 15m,
60m …“.

**Schlimmer als der Tippfehler war, wo er wirkte:** Die Automatik liest ihre Kandidatenliste ein,
*bevor* sie in den abgefangenen Teil kommt. Ein einziger unlesbarer Eintrag riss deshalb die ganze
Takt-Suche mit sich, statt bloß sich selbst auszulassen. Jetzt `\d{1,4}`, **und** der `Lesen`-Aufruf
in der Kandidatenschleife steht in einem `try`: Ein kaputter Eintrag landet in `ausgelassen`.

### Falle: `Zahl(..., pflicht: false)` wirft bei 0 (25. Dezember 2026)

`Zahl()` in `BoersenSpiel.cs` hat **`positiv: true` als Vorgabe**. `pflicht: false` erlaubt nur,
dass das Feld ganz fehlt – steht eine **0** darin, wirft es „muss größer 0 sein“.

Das traf sechs Felder, in denen 0 „aus“ heißt und völlig normal ist: `mindestHalten`,
`sturmFaktor`, `rasterWeite` (in Fonds **und** Agent) sowie `weitblick`. Folge: **„Als Fonds
aufheben“ und „Als Agent übernehmen“ scheiterten immer dann, wenn die Suche keine Haltedauer und
keine Sturmwarnung gefunden hatte – also im Normalfall.** Die Oberfläche schickt dort `|| 0`.

Wer ein Feld hinzufügt, in dem 0 ein gültiger Wert ist, muss **`positiv: false`** setzen.

### Kauffreude ging beim Aufheben verloren – behoben (25. Dezember 2026)

`BoersenFonds` hatte **kein** Feld `KaufFreude`, und weder `fondsAufheben()` noch `uebernehmen()`
schickten eine mit. Jeder aufgehobene Fonds und jeder daraus angelegte Agent kam deshalb mit
Kauffreude 0 heraus – **auch wenn die Suche eine gefunden hatte**. Die im Fonds ausgewiesene
Prüfzahl galt damit für eine Regel, die der Agent nie bekam.

Alles andere wurde längst mitgenommen (`Stufenprofil`, `RasterWeite`, `MindestHalten`,
`SturmFaktor`, `SturmRaus`, `Satz2`) – die Kauffreude war schlicht vergessen worden. Jetzt steht
sie in `BoersenFonds.KaufFreude`, wird in `FondsAsync` gelesen und an den Agenten durchgereicht.

**Diese Fehlerklasse ist hier schon zweimal aufgetreten** (zuvor beim Prüflauf ohne
Mindesthaltedauer): Eine neue Stellschraube wird gebaut und an die Suche angeschlossen, aber nicht
an jeden Weg, auf dem die Einstellung das Training verlässt. Wer eine hinzufügt, muss **alle vier**
Wege nachziehen: Prüflauf, Fonds, Agent, Anzeige.

### Jagd und „Mehrmals rückwirkend prüfen“ sind entfernt (26. Dezember 2026)

Beides wurde gemessen und taugte nichts; bitte nicht wieder einbauen.

- **Jagd** (24 Aktien): Ihr Fund kam in 23 von 24 Fällen gar nicht im Ergebnis an. Mit eingebauter Auswahl war die
  ungesehene zweite Hälfte schlechter: +0,7 % statt +2,3 %.
- **Mehrmals rückwirkend** (32 Aktien, 4h und Tagestakt): Ein gutes Urteil sagte über das nächste Fenster nichts
  (Korrelation −0,20 und +0,08). Übernommen wurde daraus ohnehin nichts.

Die beiden Hälften des Prüfteils (`TrainingGrundlage.PruefMitte`) werden weiter gerechnet und gezeigt.

### Suchen, bis das Halten geschlagen ist (Wunsch des Nutzers, seit dem 27. Dezember 2026)

Beide Trainings, Aktie und Korb. „Im Plus“ (`Plus`, `StufenZeile.Vorsprung`, im Korb `vorsprung`) heißt: Endwert über dem Halten im
ganzen Lernteil **und** in mindestens zwei seiner drei Drittel. `Nachschaerfrunden` sucht bis zu `SuchRunden` = 400 Runden, bis es
so eine Einstellung gibt, und dann noch `NachRunden` = 40 Runden nur von solchen aus (`Beginnen`, `Bester`). Gibt es welche, gewinnt eine davon.
Ergebnis: `auswahl.plus` (erreicht, ab, runden). Runden zählen, nie Zeit, sonst wären Seeds nicht wiederholbar.

**Der Prüfteil darf nie Teil der Abbruchbedingung werden**, sonst ist seine Zahl keine Prüfung mehr. Er kann weiter unter dem Halten liegen.

Gemessen im Prüfteil gegen die festen 40 Runden: Kauftraining **+3,1 (±1,3)**, 125 Vergleiche; Tief +1,5 (±1,4), 64. Der Gewinn
kommt fast ganz von einzelnen Aktien im Tagestakt (+8,4 ±3,9), Körbe rund 0. 200 statt 40 Runden nach dem Plus: +0,4 (±1,3) und −1,9 (±2,6),
deshalb bleibt es bei 40. Halten war im Tagestakt weiterhin besser (einzeln 18,9 gegen 11,5 %, Körbe 15,0 gegen 4,9 %).

**Gemessen und verworfen: mehrere Einstellungen handeln gemeinsam.** Die Sieger der zehn Ausgangspunkte teilen sich das Geld, 185 Fälle im
Kauftraining, davon 57 frisch: −2,7 Punkte (±1,2) gegen den einen Sieger. Ohne die Mindestgebühr von 5 € wären es +0,4 (±1,2), also auch nichts.

**Meldungen im Tiefentraining** zeigt die Hauptseite (`toast` in app.js): Der Rahmen reicht unten aus dem Bild.

### Das Training rechnet feste 40 Runden, keine einstellbare Zeit (seit dem Abend des 26. Dezember 2026)

Den Regler „Wie lange soll gerechnet werden?“ (`rechenzeit`) gibt es nicht mehr; ein mitgeschicktes `rechenzeit` wird
ignoriert. Seit dem 27. Dezember 2026 gelten die 40 Runden ab dem Plus, siehe oben. Gemessen im Prüfteil gegen die Suche ohne Nachschärfen
(248 Vergleiche, Kauf und Tief, 4h und Tag, Aktien und Körbe): 4 Runden +0,5 (±0,6), **40 Runden +2,5 (±1,3)**, 200 Runden
−0,1 (±1,6, nur einzelne Aktien im Kauftraining). Länger rechnen hebt nur noch den Lernteil.
`TrainingStellung.Voll = false` heißt „gar nicht nachschärfen“ (innere Proben der Automatik).
`BoersenFortschritt.Teil` lässt den Balken die Runden zählen.
Seit 27.12.2026 bekommt das Nachschärfen 15 bis 99 % des Balkens (`schaerft`), und Automatiken teilen ihn auf (`bis`): Das
Raster zählt jede Einstellung, vorher stand die Korb-Automatik minutenlang auf 0. Andere Anfragen löschen den Stand einer
laufenden Rechnung nicht mehr (`Laeuft`). Die Automatik reicht jetzt auch Runden und Rasterweite weiter.

**Seeds** (Können `seeds`): `seed` = „4711“ (Rundenzahl nach der Regel oben) oder „4711-35“ (genau 35 Runden). Derselbe Seed ist exakt wiederholbar; darum
darf die Rundengröße nie vom Tempo abhängen. Ohne Angabe würfelt `SeedLesen` einen. `SeedGebiet`: acht Gebiete aus
Notbremse × Raster × Stufen, `(seed - 1) % 8`; fünf der zehn Ausgangspunkte bleiben darin. Das Formular stellt auf Wunsch
mehrere fortlaufende Seeds in die Warteschlange.

**Hier stand zuerst das Gegenteil, und es war falsch.** Der erste Entwurf zog ein Fenster um die
bisherige Spitze immer enger zusammen. Nachgemessen (`benchmarks/05-nachschaerfen.py`):

| Verfahren | Läufe | erreicht von 4,00 | daneben |
|---|---:|---:|---:|
| nur Grobraster | 20 | 3,15 | 7 % |
| enges Fenster, 3 Runden | 28 | 3,22 | 6 % |
| enges Fenster, 9 Runden | 41 | **3,22** | 6 % |
| dichteres Gitter, 5 Runden | 82 | 3,38 | 3 % |
| dichteres Gitter, 7 Runden | 274 | **3,48** | **1 %** |

Das enge Fenster steht bei 3,22 und rührt sich nicht mehr: Es glaubt seinem ersten Treffer, und
war der nur Rauschen, sucht es den Rest der Zeit an der falschen Stelle weiter.

**Kein Widerspruch zu „mehr Durchprobieren macht den Prüfteil schlechter".** Dort ging es um
voneinander unabhängige Strategien – mehr Würfe heißen dort nur mehr Gelegenheiten, Rauschen für
Können zu halten. Hier sind es Stützstellen auf einer stetigen Kurve: Zwischen zwei guten Werten
liegt wieder ein guter.

### Die Suchgitter, verdoppelt (25. Dezember 2026)

Gemessen wurde der **Rasterverlust**: wie viel vom erreichbaren Gewinn danebengeht, weil das
Gitter das Optimum nicht trifft (`benchmarks/04-raster.py`). Unter rund 7 % lohnt kein feineres
Gitter – dort ist die Messung selbst ungenauer als das Raster.

| Stellschraube | vorher | Verlust | jetzt | Verlust |
|---|---:|---:|---:|---:|
| Rasterweite | 3 | **25 %** | 7 | 4 % |
| Gewinnmitnahme | 3 × 2 | **25 %** | 6 × 3 | 4 % |
| Kauffreude | 3 | **25 %** | 6 | 4 % |
| Stufenzahl | 4 | 13 % | 7 | 3,5 % |
| Haltedauer | 4 | 13 % | 7 | 3,5 % |
| Einsatzhöhe | 5 | 7,7 % | 9 | 2,1 % |
| Sturmwarnung | 5 | 7,7 % | 10 | 2 % |
| Bremsweite | 7 | 3,6 % | 7 | unverändert – reicht schon |
| Stufenprofil | 6 | 5,1 % | 6 | unverändert – reicht schon |

### Kerne: 48 statt 16 (25. Dezember 2026)

`MischLast.Kerne` von 16 auf 48. Die Maschine hat 192, aber mehr wäre **nicht** besser: Der
Lern-Mischer wird auf 192 Kernen wieder langsamer (3,2 s auf 64, 4,1 s auf 192), weil er
unablässig kleine Felder anlegt und das Aufräumen dieses Speichers eine gemeinsame Engstelle ist.
Der Q-Lerner – der beim Kauftraining die Zeit frisst – geht von 16 auf 64 Kernen von 0,60 s
auf 0,32 s herunter; 48 liegt noch im lohnenden Bereich.

### Fortschrittsbalken (25. Dezember 2026)

`BoersenFortschritt.cs`: ein Stand je Nutzer im Arbeitsspeicher, `GET /api/agent/fortschritt`
liest ihn, die Seite fragt jede Sekunde nach. `BoerseAusfuehren` räumt ihn nach jedem POST auf,
auch im Fehlerfall – bei GET nicht, sonst löschte sich der Balken beim Hinsehen.

### Die Takt-Leiter: jede halbe Stunde von 0,5 bis 18,5 (25. Dezember 2026)

`BoersenTakt.Lesen` nimmt jetzt **Kommastunden** (`0,5h`, `1,5h`) und **Minutentakte** (`30m`,
`90m`, `210m`). Die Automatik probiert 47 Takte durch: jede halbe Stunde von 0,5 bis 18,5, dazu
1d, 2d, 3d, 4d, 5d, 1wk, 10d, 14d, 21d, 1mo.

**Ganze und halbe Stunden sind nicht gleich weit zu gebrauchen**, und das ist kein Schönheits-
fehler, sondern eine Eigenschaft der Kursquelle:

| | gebündelt aus | Verlauf | Takte auf vollem Verlauf |
|---|---|---:|---:|
| ganze Stunden (`3h`) | Stundenkerzen | 700 Tage | 1h: 6856 … 18h: 380 |
| halbe Stunden (`90m`) | Viertelstundenkerzen | **55 Tage** | 0,5h: 1077 … 18,5h: **29** |

Über 2,5 Stunden ergeben halbe Schritte zu wenige Takte zum Lernen und fallen in der Suche mit
Grund heraus. Von 37 Halbstundenstufen sind auf vollem Verlauf **21** brauchbar.

**Die Kalenderzeit der Minutentakte kommt aus der STUNDE, nicht aus der Grundkerze.** Die festen
Einträge sind verschieden geeicht: `15m` rechnet mit 222 Sekunden Kalenderzeit je Minute, `60m`
mit 205,8. Nähme man die Grundkerze, hieße ein Takt aus sechs Viertelstundenkerzen „1,6 Stunden“
statt 1,5 – und eine Halbstundenleiter wäre keine. Die Bündelung bleibt unberührt, sie zählt
Kerzen; nur Benennung und Umrechnung in Tage hängen daran.

**Auch die Takt-Wahl geht jetzt durch `BoersenWahl.Waehlen`.** Vorher gewann schlicht der höchste
Ertrag – die naive Regel, die in `benchmarks/02` am schlechtesten abschneidet, und mit 47 Takten
statt 6 wiegt sie schwerer. Die Abweichung hat zwei Teile: der eingestellte Takt gewinnt bei
Gleichstand, und bei gleichem Ertrag gewinnt der Takt mit **mehr Takten im Lernteil** – dessen
Zahl ist besser gemessen, denn das Rauschen fällt mit deren Wurzel (`1 − √(takte/meiste)`).

### Die Belohnung ist logarithmisch (25. Dezember 2026) – der größte Fund

`BoersenQAgent` belohnte den **schlichten** Prozentschritt: `(nachher − vorher) / vorher × 100`.
Ein Q-Lerner maximiert die **Summe** seiner Belohnungen – und die Summe schlichter Prozentschritte
ist nicht das Endvermögen. Jetzt: `ln(nachher / vorher) × 100`, denn Σ ln(W₁/W₀) = ln(W_Ende/W_Start).
Damit heißt „Summe der Belohnungen maximieren“ wortwörtlich „am Ende das meiste Geld haben“.

Nachgemessen (`benchmarks/01-belohnung.py`), drei Wege über zwölf Takte:

| Weg | alte Belohnung | neue Belohnung | wirklich |
|---|---:|---:|---:|
| ruhig: +1 % zwölfmal | 12,0 | 11,9 | **+12,7 %** |
| mittel: +6 %/−4 % wechselnd | 12,0 | 10,5 | **+11,0 %** |
| wild: +50 %/−38 % wechselnd | **72,0** | −43,5 | **−35,3 %** |

Der wilde Weg sah unter der alten Belohnung mit Abstand am besten aus und verliert in Wirklichkeit
ein Drittel des Geldes. Die neue Spalte stimmt mit der Wirklichkeit überein – das ist der Punkt.
Bei reinem Rauschen ohne Trend sah die alte Belohnung eine Null, wo der wahre Erwartungswert
negativ ist; der Fehler wächst mit der Schwankung.

### Warum mehr Durchprobieren den Prüfteil SCHLECHTER macht (25. Dezember 2026)

Die wichtigste Einsicht dieses Tages, und sie läuft der Erwartung zuwider. Mehr Suchrichtungen
machen den Lernteil besser und den Prüfteil **schlechter**: Jede neue Richtung ist eine weitere
Gelegenheit, Rauschen zu treffen. Das Beste aus *N* rein zufälligen Versuchen liegt im Schnitt
um √(2·ln N) Streuungen über dem Mittel – bei 30 Kandidaten Faktor 2,6, bei 1000 Faktor 3,7.

**Mehr Rechenzeit hilft nur, wenn sie ins Prüfen geht statt in noch mehr Kandidaten.**
Zwei Änderungen, beide in diese Richtung:

1. **`BoersenWahl.Marge(bester, kandidaten)`** wächst jetzt mit √(2·ln N), geeicht so, dass
   30 Kandidaten weiter 2 % ergeben. Bei 1000 Kandidaten sind es 2,9 %, bei 10 000 3,3 %.
   Die Steigerung ist bewusst moderat – das ist die theoretisch richtige Form, nicht ein Regler.
2. **`BoersenWahl.Mittlerer` / `Streng(ganz, d1, d2, d3)`**: Der Lernteil wird in drei
   aufeinanderfolgende Drittel geteilt, gewertet wird der **mittlere** Wert. Eine Einstellung muss
   in mindestens zwei von drei Abschnitten taugen.
   - **Nicht der schlechteste**: Der wählt zuverlässig die Einstellung, die am wenigsten handelt –
     in einem schlechten Abschnitt ist Nichtstun immer am besten.
   - **Nicht der Durchschnitt**: Ein einziger glücklicher Abschnitt mit +300 % zieht jeden
     Durchschnitt nach oben, und genau die Einstellung soll verlieren.
   - Kosten: rund **ein Drittel** mehr Rechenzeit, nicht das Doppelte (1 + 3·⅓ statt 1 + ½ an
     durchgerechneter Länge).

### Wohin die Rechenzeit gehört – nachgemessen

`benchmarks/03-wohin-die-rechenzeit.py`, 800 Durchgänge je Zeile, **gleicher Aufwand** in beiden
Spalten:

| Aufwand | A: mehr Kandidaten | B: längerer Lernteil |
|---|---|---|
| 1× | 2,77 Prüfteil, 16 % negativ | 2,68 Prüfteil, 18 % negativ |
| 4× | 2,81 Prüfteil, 16 % negativ | 4,62 Prüfteil, **4 %** negativ |
| 16× | 3,35 Prüfteil, 13 % negativ | **6,89** Prüfteil, **0 %** negativ |

**Mehr Suchrichtungen bringen fast nichts; mehr Takte im Lernteil bringen alles.** Das Rauschen
fällt mit der Wurzel aus der Zahl der Takte. Die Oberfläche rechnet dem Nutzer deshalb aus, wie
viele Takte er für eine belastbare Aussage bräuchte (`rat()` in `training.js`), und nennt die zwei
Wege dahin: längerer Zeitraum oder feinerer Takt.

Und der Vergleich der Auswahlregeln selbst (`benchmarks/02-auswahlregeln.py`, 1500 Kandidaten):

| Regel | Lernteil | Prüfteil | Lücke | negativ |
|---|---:|---:|---:|---:|
| naiv: bester Ertrag | 41,73 | 2,34 | 39,39 | 21 % |
| alt: Hälfte + 2 % | 32,75 | 2,63 | 30,12 | 20 % |
| neu: Drittel + √(2·ln N) | 29,84 | **3,03** | **26,81** | **14 %** |

### Die ehrliche Messlatte ist „nur halten“, nicht die Null

Ein **negativer** Prüfteil ist kein Versagen, wenn der Markt gefallen ist; ein **positiver** ist
kein Erfolg, wenn Nichtstun mehr gebracht hätte. Die Oberfläche fällt dieses Urteil jetzt
ausdrücklich (`urteil(a)` in `training.js`) statt es dem Auge zu überlassen.

Dazu wird die **gemessene Unsicherheit** gezeigt: Die Spanne dreier Werte ist im Schnitt 1,69
Streuungen breit, der Mittelwert aus dreien streut um √3 weniger – daraus `± x Punkte`. Ist diese
Unsicherheit größer als das Ergebnis, steht das ausdrücklich da: Dann ist die Einstellung von
„tut gar nichts“ nicht zu unterscheiden, und ein negativer Prüfteil ist genau das Erwartbare.

### Höchstgebühr je Order (`FeeMax`, 25. Dezember 2026)

Das Spiel kannte Fix, Prozent und Mindestgebühr – aber **keinen Deckel**, und jede deutsche
Direktbank hat einen: ING 69,90 €, comdirect 59,90 €, Consorsbank 69,00 €. Ohne ihn rechnete das
Spiel bei großen Orders weit zu teuer (0,25 % von 100 000 € wären 250 € statt 70) und der Lerner
mied große Orders aus einem Grund, den es in Wirklichkeit nicht gibt.

### Ordergebühren-Einstellungen (25. Dezember 2026)

Die drei Felder trugen keine Einheit. Jetzt: „Fix pro Order (€)“, „Prozentual (% vom
Ordervolumen)“, „Mindestgebühr (€)“, jeweils mit einem Satz, was das heißt. Die Vorlagen nennen
im Tooltip echte Anbieter (Stand Dezember 2026) und ein gerechnetes Beispiel zeigt live, was eine
**abgeschlossene Runde** kostet – Kauf und Verkauf, denn die Gebühr fällt zweimal an.

### Der Weitblick – die Abzinsung kommt aus dem Takt (25. Dezember 2026)

Die Abzinsung wird nicht mehr als `0.95` hingeschrieben, sondern aus dem **Weitblick** gerechnet:
`AbzinsungAus(H) = 1 − 1/H`. 0,95 war genau H = 20 Takte – und „20 Takte“ heißt im Stundentakt
zwei Handelstage und im Wochentakt fünf Monate. Dieselbe Zahl, völlig verschiedene Absichten.

`WeitblickAus(taktSek)` zielt auf **zehn Handelstage Kalenderzeit**, geklammert auf 8…80 Takte:

| Takt | H roh | H geklammert | Abzinsung | alt (H = 20) | neu |
|---|---:|---:|---:|---:|---:|
| 5 Minuten | 1090 | 80 | 0,9875 | 0,2 Tage | 0,7 Tage |
| 15 Minuten | 363 | 80 | 0,9875 | 0,6 Tage | 2,2 Tage |
| 1 Stunde | 98 | 80 | 0,9875 | 2,0 Tage | 8,2 Tage |
| 1 Tag | 10 | 10 | 0,9000 | 20,0 Tage | 10,0 Tage |
| 1 Woche | 2 | 8 | 0,8750 | 100 Tage | 40 Tage |
| 1 Monat | 0 | 8 | 0,8750 | 435 Tage | 174 Tage |

**Die Klammer greift überall außer im Tagestakt** – das Zeitziel bestimmt also nur dort direkt.
Nach oben, weil ein Lerner mit sehr weitem Blick weit mehr Episoden bräuchte, als hier gelernt
werden; nach unten, weil er sonst den Ausgang eines Geschäfts gar nicht mehr sieht.

**Verordnet wird nichts.** Jedes Gedächtnis tritt **zweimal** an: mit dem abgeleiteten Weitblick
und mit der alten festen 20. Der Lernteil entscheidet. Das verdoppelt den Lernschritt – den
teuersten des ganzen Trainings –, war mir aber lieber, als eine Umstellung zu behaupten, deren
Nutzen ich nicht belegen kann. Im Korb darf jedes Papier seinen eigenen Weitblick haben.

**Der Weitblick gehört in jeden Tabellenschlüssel** (`_tabellen`, `_lernteil`, der Agentenschlüssel
`q|…|w{H}`): Eine Tabelle, die mit anderer Abzinsung gelernt wurde, ist eine andere Tabelle.
`BoersenQLernen.Weitblick = 0` heißt „die alte feste 0,95“ – so bleiben gespeicherte Agenten bei
dem, was sie gelernt haben, bis sie neu trainiert werden.

### Noch offen

`Lernrate 0.1` und die Neugier (0,35 → 0,03) in `BoersenQAgent` sind weiter fest.


## Das Korb-Training sucht dasselbe (25. Dezember 2026)

Nachgezogen, was das Einzel-Training schon konnte: Notbremse (fest oder nachgezogen, sieben
Weiten), Verkaufsanteil, Stufenprofil und Einsatzhöhe, danach die Feinsuche um den Scheitelpunkt.
`KorbFeinSuche` läuft **nach der Wahl der Umschichtung**, auf der gewählten Umschichtung – nicht
vorher, sonst wären es vier Suchen übereinander auf demselben Lernteil.

Zwei Dinge, die dabei falsch gewesen wären:

* **Eine Bremse für den ganzen Korb**, nicht je Papier: Die Papiere teilen sich Kasse und
  Umschichtung; eine Bremse je Papier wäre eine andere Strategie. Gemessen wird am **ruhigsten**
  Papier, damit die engste Bremse nicht schon am zappeligsten reißt.
* **Nach Höhe gruppiert rechnen**, nicht in einem großen `Parallel.For`: Die Tabellen hängen an der
  Höhe und stehen in einem Feld von `KorbPapier` (kein record, also kein `with`). Sie innerhalb der
  Schleife umzustellen wäre ein Wettlauf, bei dem ein Lauf mit den Tabellen einer fremden Höhe
  rechnet – und niemand sieht es der Zahl an. Am Ende werden sie auf die Gewinnerhöhe zurückgestellt,
  sonst liefe der Prüfteil mit fremden Tabellen.

**Die Automatik hat die Feinsuche jetzt auch** (auf Wunsch des Nutzers freigegeben). Damit mussten
**Verlustgrenze und Verkaufsanteil aus dem äußeren Raster heraus**: Die Feinsuche überschreibt
beide, also kämen alle vier Verlustgrenzen derselben Pause auf dasselbe Ergebnis – das Raster wäre
achtmal so lang und seine Spalten sagten nichts. Übrig bleiben Pause und Kauffreude, die einzigen
beiden, die die Feinsuche nicht anfasst; in den Spalten „Notbremse“ und „Verkaufsanteil“ steht
seither das **Gefundene**. Die Ausdünnung des Verkaufsanteils bei vielen Papieren ist damit
hinfällig und entfernt.


## Das Kauftraining sucht jetzt viel mehr (25. Dezember 2026)

Drei Dinge waren vorher gesetzt, obwohl sie messbar sind. Jetzt werden sie gesucht:

1. **Die Notbremse.** Woran sie hängt – am Einstand (fest) oder am Höchstkurs seit dem Einstieg
   (nachgezogen) – und wie weit sie weg ist: aus der Vorgabe (0,6×/1×/1,6×) und aus den Kursen
   (`Dip75`, `Dip90`, 3× und 6× `SchwankungTakt`). Eine Bremse enger als das normale Zappeln des
   Papiers reißt beim Zappeln; diese Zahlen müssen aus den Kursen kommen.
2. **Das Stufenprofil** (`BoersenStufen.Profile`): sechs Verteilungen desselben Geldes über die
   vier Stufen. Die Gewichte summieren sich **immer auf 4** – sonst gewänne das Profil, das am
   meisten Geld in den Markt schiebt, und das wäre eine Tautologie.
3. **Die Einsatzhöhe** (0,5× bis 2× der Eingabe). Hier wird **je Höhe neu gelernt**: An der Höhe
   hängt die Gebühr, und der Lerner richtet sein ganzes Verhalten danach. Deshalb steht der
   Einsatz im Schlüssel von `TrainingGrundlage.Tabellen`.

Danach eine **Feinsuche um den Scheitelpunkt**: Höhe und Bremsweite noch einmal mit ±15 % und
±30 % rund um den besten Wert. Ein grobes Raster trifft das Optimum nie genau, nur die Gegend.

**Gesucht wird gestaffelt**, nicht als volles Kreuzprodukt: alle Gedächtnisse → die besten 3
bekommen die Bremsensuche → die besten 3 davon die Profil- und Höhensuche. Je mehr auf demselben
Lernteil durchprobiert wird, desto eher passt das Beste nur zur Vergangenheit.

**Der Prüfteil bleibt unberührt.** Er wird genau einmal gerechnet, mit der gefundenen Einstellung,
und nie zur Auswahl benutzt. Würde man suchen, bis der Prüfteil im Plus steht, wäre er ein zweiter
Lernteil und seine Zahl wertlos.

**Übertragbar gemacht:** Der echte Agent kennt das Maß `hochkauf` (`BoersenAgent.HighSinceBuy`,
im Motorlauf geführt, beim vollständigen Ausstieg zurückgesetzt) und `BoersenAgent.Stufenprofil`;
`AgentEinsatz` fragt `BoersenStufen.Einsatz(profil, Steps, Amount)`. `NaechsteStufe` und
`NaechsteStufeWort` sagen der Oberfläche, ob gerade viel auf der nächsten Stufe steht.


## Mehrere Agenten auf demselben Wertpapier (25. Dezember 2026)

„Je Wertpapier kann nur einer handeln“ war ein **Geländer, keine Notwendigkeit**. Der Motor rechnet
längst je Agent: Beim Verkauf gilt `Math.Min(eigene Stücke, frei im Depot)` – `a.HeldQty` ist die
Obergrenze, ein Agent kann die Stücke eines anderen gar nicht anfassen. Entfernt an vier Stellen
(`BoersenSpielAgent.cs`, `BoersenSpielFonds.cs`, zweimal `fonds.js`); aus der Fehlermeldung wurde
ein Hinweis, damit niemand aus Versehen einen zweiten anlegt, wo er den ersten ändern wollte.
`MaxAgenten` von 10 auf 30, weil ein Korb aus fünf Papieren zweimal gekauft schon zehn sind.

**Im Depot** fasst `fondsBestandZeilen()` zusammen, welcher Teil einer Position zu welchem Fonds
gehört – zum Aufklappen, Zustand in `localStorage` unter `boerse-fonds-offen`. Gezählt wird, was
die Agenten selbst führen (`heldQty`, `heldCost`), **nicht** geschätzt: Jeder Agent weiß, was er
gekauft und bezahlt hat. Ein eigener Kurs für „Fonds 1“ wird nicht erfunden; der Wert ist die Summe
der Stücke zum jeweiligen Börsenkurs.


## Eigene Fonds kauft man unter „Handeln“ (25. Dezember 2026)

Ein Suchtreffer unter „Handeln“ muss zum Kaufen führen – bei einer Aktie wie bei einem eigenen
Fonds. Bis hierher sprang der Fondstreffer in den Reiter „Eigene Fonds“; der Nutzer wollte kaufen
und landete in einem anderen Teil des Programms, wo er den Bogen erst wiederfinden musste.

**Jetzt** steht derselbe Kaufbogen in „Handeln“, in `#tradeFonds`. Gefüllt wird er von
`window.fondsKaufbogen(id, ziel)` aus `fonds.js` – **derselbe** `kaufBlock`, keine Abschrift: zwei
Formulare für dieselbe Sache wären zwei Stellen zum Vergessen. Die Knöpfe macht `verdrahten(wo)`
lebendig, das jetzt einen Behälter bekommt statt fest `#v-fonds` zu nehmen.

**Was ein Fondskauf ist, bleibt unverändert:** je Wertpapier ein Agent mit der antrainierten
Einstellung. Es gibt **kein** Papier „Fonds 1“ mit eigenem Kurs. Das wäre eine Erfindung – das
Depot zeigte dann einen Wert, den an keiner Börse jemand zahlt.


## Agenten denken im Takt ihres Fonds (25. Dezember 2026)

Bis hierher lernte **jeder** Agent auf Tageskerzen (`TageskerzenAsync`). Ein Fonds aus einem
feineren Takt war deshalb nicht kaufbar: Ein Lernfenster von 2400 Stunden-Takten hätte beim Agenten
2400 Börsentage geheißen – zehn Jahre statt vier Monaten. Da das Kauftraining seit dem
24.12.2026 die Takte selbst durchprobiert und fast immer einen feinen wählt, baute die Automatik
zuverlässig Fonds, die niemand kaufen konnte. Im Depot des Nutzers waren vier von fünf so.

**Der Takt steckte nie im Rhythmus, nur im Lernstoff.** Der Motor (`BoersenMotor`) läuft alle 20
Sekunden und fragt jeden Agenten; der Takt sagt bloß, wie grob der Lerner die Welt sieht. Deshalb
war der Umbau klein:

* `BoersenKurse.TaktkerzenAsync(sym, takt)` – die Kursreihe im Takt. Beim Tagestakt wörtlich
  dasselbe wie vorher, gebündelte Tagestakte („3 Tage“) bündeln die zwischengespeicherte Reihe,
  nur feine Takte holen eine eigene (Stundenkerzen: rund zwei Jahre, 6550 Stück).
* `BoersenAgent.Takt` – leer heißt Tagestakt. **Alle Agenten von vorher sind leer**, für sie
  ändert sich nichts.
* `QModellAsync` und `ZuversichtAsync` nehmen den Takt, und er steht im Schlüssel des
  Modellspeichers – sonst bekäme ein umgestellter Agent das Modell des alten Takts.
* `Haltbar(takt)` statt `ModellGueltig`: In feinen Takten ist das Modell nach einer Stunde alt.
  Zwischen zehn Minuten und einer Stunde.
* `TaktOder(...)` liest den Takt nachsichtig – ein kaputter Spielstand darf den Motor nicht für
  alle anhalten.
* Die Pause nach dem Ausstieg zählt in Takten statt in Börsentagen. **Nebenbei repariert:** Der
  Kalenderweg rechnete mit `TagSek * 7/5`, aber `TagSek` zählt die Wochenenden schon mit – die
  Pause dauerte dort rund vierzig Prozent zu lang.
* `/api/agent` nimmt jetzt `takt`; das Kauftraining gibt ihn beim Übernehmen mit.

**Was bleibt:** Der Kursdienst reicht in feinen Takten weniger weit zurück. Passt das Lernfenster
nicht in die verfügbaren Kerzen, steht das als Hinweis am Agenten – nicht stumm.


## Auto-Sätze: Zeitraum mit Datum (25. Dezember 2026)

Feld 2 der Auto-Sätze kannte nur feste Stufen – halbes Jahr, 1, 2, 3, 5 Jahre –, und **alle enden
heute**. Für die Übernahme eines eigenen Fonds war das falsch: Ein Training vom Februar bis
Dezember wurde auf „letztes Jahr“ gerundet, also auf einen ganz anderen Abschnitt. Verglichen
wurden dann zwei Verfahren auf zwei verschiedenen Kursreihen, und das Ergebnis sagte nichts.

**Jetzt** stehen neben den Stufen zwei Datumsfelder (`asVon`, `asBis`). Sind beide gesetzt, gilt
der eigene Zeitraum und die Stufen sind aus; eine Stufe anzuklicken löscht die Daten wieder. Zwei
Zeiträume gleichzeitig gibt es nicht, und still den einen gewinnen zu lassen wäre schlimmer als ihn
zu löschen.

**Serverseite** (`BoersenSpielAntrainieren.cs`): `vonDatum` und `bisDatum` im Format `yyyy-MM-dd`,
gelesen von `DatumLesen` – ein unleserliches Datum gibt `null` und wird nicht stillschweigend zu
„heute“. Der Endtag zählt ganz mit (`bd.AddDays(1)`), mindestens 21 Tage Abstand, höchstens zehn
Jahre zurück. **Wichtig:** `frueheste` misst ab *jetzt*, nicht ab `bis` – wie weit der Kursdienst
zurückreicht, hängt am Abrufzeitpunkt, nicht am gewünschten Ende. Stünde dort `bis.AddDays(...)`,
dürfte man mit einem „bis“ in der Vergangenheit scheinbar beliebig weit zurück und bekäme leere
Kurse.

**Die Übernahme aus dem Fonds** (`fonds.js` → `zuAutoSaetzen` → `autoSaetzeFuellen`) gibt jetzt
`von` und `bis` des Fonds mit und setzt die Datumsfelder genau. Nur wenn die Zeitstempel fehlen,
wird wie früher auf eine Stufe gerundet.


## Zwei Dinge hießen „Fonds“ (25. Dezember 2026)

Das Börsenspiel benutzte dasselbe Wort für zwei völlig verschiedene Sachen:

* **Fonds als Wertpapier** – ETFs und klassische Investmentfonds, an einer Börse zu kaufen.
* **Fonds im Spiel** – ein aufgehobenes Kauftraining, ein selbst zusammengestellter Korb aus
  Q-Lernern. Besitzt nichts, handelt nicht.

Ein Nutzer wollte das Erste und landete beim Zweiten; die Suche nach dem Reiter und dem Kaufknopf
hat über eine Stunde gekostet, und zwei Fehlersuchen gingen in die falsche Richtung.

**Das Erste ging schon immer.** `Suchtypen` in `BoersenKurse.cs` lässt `ETF` und `MUTUALFUND` seit
jeher durch, `SymbolMuster` erlaubt Kürzel wie `0P00000G7B.F`, und drei der Schnellwahl-Knöpfe
waren bereits ETFs. Nachgemessen am 25.12.2026: Die Suche findet Fonds über den Namen **und über
die ISIN** (`IE00B4L5Y983` → `IWDA.L`). Es fehlte **kein Stück Technik** – es fehlte das Wort.
In der Suchzeile stand „Aktie, ETF, Krypto“, und „Fonds“ war vom Reiter belegt.

**Geändert:** Die Suchzeile nennt Fonds beim Namen, die leere Handeln-Ansicht erklärt den
Unterschied, die Schnellwahl hat vier Fonds-Knöpfe vorn (drei ETFs, ein Investmentfonds), und der
Reiter heißt **„Eigene Fonds“** – mit einem Satz gleich oben, der auf „Handeln“ verweist.

**Merke:** Wenn eine Funktion da ist und trotzdem niemand sie findet, zuerst die Wörter prüfen,
nicht den Code. Und kein Wort für zwei Dinge vergeben, von denen der Nutzer eines erwartet.


## Wo etwas Erwartetes fehlt, muss stehen warum (25. Dezember 2026)

Ein Fonds lässt sich nur kaufen, wenn er im **Tagestakt** gerechnet wurde – ein Agent im laufenden
Spiel schaut einmal am Tag nach, und ein Lernfenster von 2000 Takten hieße im Stundentakt etwas
ganz anderes als im Tagestakt. Die Regel ist richtig. Falsch war, wie sie sich zeigte:
`kaufBlock()` in `fonds.js` gab für einen Fonds aus einem anderen Takt einfach `''` zurück. Der
Kaufbogen fehlte **ersatzlos**, und die Begründung stand ganz unten, hinter einer langen Tabelle.
Ein Nutzer hat den Reiter gefunden und trotzdem nicht kaufen können, ohne zu sehen warum.

**Jetzt** steht an genau der Stelle, an der sonst der Kaufbogen stünde, ein Kasten mit dem Grund
und einem Knopf **„Mit Tagestakt neu rechnen“** – der lädt dieselben Papiere und denselben
Zeitraum ins Kauftraining und stellt den Takt auf „1 Tag“
(`window.trainingFuellen(f, tagestakt)`). In der Vergleichstafel oben steht außerdem je Zeile
„nicht kaufbar – kein Tagestakt“, und wenn **keiner** kaufbar ist, sagt das ein Satz unter der
Tafel.

**Merke:** Eine Stelle, an der etwas Erwartetes fehlt, muss sagen was fehlt und was zu tun ist.
Fehlt sie kommentarlos, sucht der Mensch den Fehler bei sich. Dasselbe Muster wie beim Reiter
darunter – beide am selben Tag von demselben Nutzer gemeldet.


## Reiter dürfen nicht an einem Skript hängen (25. Dezember 2026)

Die Reiter **Auto-Sätze** und **Fonds** standen im Markup auf `display:none` und wurden erst von
ihrem eigenen Skript eingeblendet, sobald der Server die Fähigkeit meldet. Der Grund war ein
Übergang: `wwwroot` geht mit dem Merge sofort live, der Serverteil erst beim Deploy, und dazwischen
hätte dort ein Reiter gestanden, der nichts speichern kann.

Dieser Übergang ist lange vorbei, und die Konstruktion hatte einen Preis: Stolpert das Skript aus
irgendeinem Grund, bleibt der Reiter **unauffindbar** – ohne Fehlermeldung, ohne Hinweis. Ein
Nutzer hat am 25.12.2026 genau danach gesucht. Beide stehen jetzt von Anfang an im Markup;
ausgeblendet werden sie nur noch, wenn `kann(...)` wirklich false ist.

**Merke:** Etwas, das der Nutzer sonst nicht findet, nicht hinter einem Skript verstecken, das
beim Laden auch scheitern kann. Sichtbar voreinstellen und bei Bedarf ausblenden, nicht umgekehrt.

Dazu kam ein zweiter Grund, warum man den Reiter übersieht: Die Leiste hat inzwischen **fünfzehn**
Einträge und lief in einer Zeile. `overflow-x: auto` machte sie erreichbar, aber bei überlagerten
Rollbalken ohne sichtbaren Hinweis, dass rechts noch etwas ist. Sie darf jetzt umbrechen
(`flex-wrap: wrap`) – lieber zwei Zeilen als ein unsichtbarer Reiter.


## Kaufspanne: zwei Kurse, zwischen denen überhaupt gekauft wird (25. Dezember 2026)

`BoersenAgent.KaufAb` und `BoersenAgent.KaufBis` (0 = aus) sind **feste Kurse**, kein Prozentwert.
Liegt der Kurs darunter oder darüber, wird nicht gekauft – weder vom Q-Lerner noch von einem
Kaufsatz. **Verkaufen bleibt überall erlaubt**; eine Sperre, die den Ausstieg mitblockiert, stünde
genau dann im Weg, wenn die Notbremse greifen muss. Durchgesetzt wird das an einer Stelle,
`AgentSchritt` in `BoersenSpielAgent.cs`, genau wie die Pause: `darf = false` für die Kaufseite,
plus dieselbe Bedingung am Q-Zweig.

**Eingegeben wird in Prozent, gespeichert in Kursen.** Ein Fonds hat bis zu sechs Papiere mit ganz
verschiedenen Kursen – ein gemeinsamer Euro-Betrag wäre dort sinnlos. `FondsKaufenAsync` nimmt
`kaufAbProz` und `kaufBisProz` und rechnet sie je Papier am **Einpegel-Kurs** (`RefPrice`, der Kurs
im Augenblick des Fondskaufs) in zwei feste Kurse um. Die stehen danach im Tagebuch des Agenten,
sind also nachlesbar. Verlässt der Kurs die Spanne, schreibt der Motor das **einmal** ins Tagebuch
und merkt sich das in `KaufGesperrt` – sonst stünde dort alle 20 Sekunden derselbe Satz.

**Das Kauftraining kennt die Spanne nicht.** Seine Zahlen sind ohne sie gerechnet; sie ist ein
Halteseil fürs laufende Spiel, keine Stellschraube, die mittrainiert würde. Das steht auch so unter
dem Eingabefeld.

**Vom Training direkt zu Agenten:** Im Korb-Ergebnis gibt es „Aufheben und Agenten anlegen“, im
Einzel-Ergebnis „Aufheben und mit Kaufspanne anlegen“ (`fondsAufheben(korb, direkt)` in
`training.js`). Beide heben den Fonds auf und springen in dessen Kaufbogen – **gekauft wird dort
nicht von selbst**. Betrag, Handelsart und Spanne gehören dem Nutzer; ein Knopf im
Trainingsergebnis, der Geld ausgibt, wäre eine böse Überraschung. Die Knöpfe erscheinen nur im
Tagestakt, denn ein Agent im Spiel schaut einmal am Tag nach.


## Korb: warum „Nur der Stärkste“ nicht mehr automatisch gewinnt (25. Dezember 2026)

Ein Nutzer meldete ein Korb-Ergebnis, das nicht stimmen konnte: „Nur der Stärkste“ gewann die
Auswahl mit **+120 %** im Lernteil, lag dabei aber nur **20 %** der Takte überhaupt im Markt –
gegen +97 % bei **89 %** Zeit im Markt. Im Prüfteil verlor die Regel dann 10,9 %, während bloßes
Halten +3,6 % gebracht hätte. Dahinter steckten **zwei** Dinge, beide inzwischen behoben.

**1. Ein Loch zwischen Ausstieg und Einstieg** (`BoersenKorbLauf.cs`, Abschnitt 4). Der Ausstieg
verkaufte das gehaltene Papier, sobald ein anderes vorbeigezogen war; der Einstieg verlangte für
das neue aber ein echtes Kaufsignal seines Lerners. Trafen beide nicht im selben Takt zusammen,
war das Geld draußen und kam nicht wieder hinein – die Regel stand in bar, ohne dass das jemand
entschieden hätte. Bei fünf Papieren wechselt die Führung ständig, also passierte das dauernd.
Jetzt wird nur umgeschichtet, wenn der Platz danach auch besetzt werden kann; sonst bleibt das
bisherige Papier liegen. Das fügt **keinen** Handel hinzu, es lässt nur die aus, die ins Leere
führen.

**2. Die Auswahl verglich Unvergleichbares** (`BoersenSpielKorb.cs`, `KorbWaehlen`). Sie nahm
schlicht den höchsten Endwert. Die Umschichtungen können aber verschieden oft im Markt liegen:
„Gemeinsame Kasse“ und „Jedem sein Topf“ halten alle Papiere gleichzeitig, „Nur der Stärkste“
immer nur eines. Wessen Ertrag aus einem Fünftel der Takte stammt, dessen Zahl schwankt um ein
Vielfaches stärker – und wer aus mehreren Zahlen die höchste nimmt, erwischt verlässlich die mit
dem meisten Zufall darin. Jetzt tritt eine Umschichtung nur an, wenn sie **mindestens halb so oft
im Markt lag wie die fleißigste**. Die Schwelle ist bewusst relativ: Liegen alle niedrig, bleibt
das Feld vollständig und die bisherige Warnung greift. Ausgeschlossene verschwinden nicht, sie
stehen weiter in der Tabelle, dort als „außer Konkurrenz“ gekennzeichnet, und ein Hinweis sagt
warum. Der Fix sitzt in `KorbWaehlen` und wirkt damit für das Korb-Training **und** die
Korb-Automatik.

**Merke:** „im Markt“ ist der Anteil der Takte, in denen *irgendein* Papier gehalten wurde
(`BoersenKorbLauf.cs`, `imMarktTakte`) – eine ehrliche Zahl. Stehen zwei Regeln mit sehr
verschiedenen Werten nebeneinander, sind ihre Erträge keine vergleichbaren Größen.


## Zwischenspeicher: warum eine Änderung sofort zu sehen ist (Stand 25. Dezember 2026)

**Das Börsenspiel hat das längst gelöst, und zwar richtig:**
`Services/Boerse/BoersenSeite.cs` liefert `wwwroot/boerse/spiel/index.html` nicht roh aus, sondern
hängt an jede eigene Datei die Prüfsumme ihres Inhalts (`app.js?v=1a2b3c4d…`). Eine geänderte Datei
ist damit eine neue Adresse und sofort da, ganz gleich, was Zwischenspeicher sonst täten. **Dort
also nichts von Hand versionieren** – das zerstört nur die Prüfsumme, weil der reguläre Ausdruck in
`BoersenSeite` nur Verweise *ohne* Anhängsel trifft.

**Für den Rest von `wwwroot` gibt es das nicht.** Eine Seite lädt dort schlicht `vereinfachen.js`;
ohne `Cache-Control` schickt ASP.NET nur ETag und Last-Modified, und Cloudflare setzt dann seine
eigene Vorgabe für Programmtext ein. Deshalb setzt `Program.cs` beim letzten `UseStaticFiles`
(wwwroot) für `.js`, `.css`, `.html`, `.htm` und `.json` ein `public, no-cache`. Das heißt nicht
„nicht aufheben“, sondern „vor dem Benutzen nachfragen“: Der Browser behält die Datei und schickt
ihr ETag mit; ist sie unverändert, kommt ein 304 ohne Inhalt zurück.

Alles andere bleibt **ohne** eigene Kopfzeile, also wie immer. Eine pauschale Dauer wäre falsch:
Unter `wwwroot/uploads` liegen Bilder, die Nutzer selbst austauschen, und die hingen dann fest.

**Cloudflare muss mitspielen, und tut es seit dem 25.12.2026.** Die Kopfzeile des Servers allein
genügte nicht: Im Cloudflare-Konto überschrieb **Caching → Configuration → Browser Cache TTL** sie
mit vier Stunden. Diese Einstellung steht jetzt auf **„Respect Existing Headers“**. Nachgemessen am
selben Tag: `curl -I` auf eine `.js` liefert `cache-control: public, no-cache`, und eine Rückfrage
mit `If-None-Match` beantwortet der Server mit **304** ohne Inhalt. Wer die Einstellung wieder
zurückdreht, bekommt das alte Verhalten zurück.

**Merke beim Prüfen nach einer Auslieferung:** `curl` auf `https://blueprinthub.org/…` geht über
Cloudflare; `cf-cache-status: HIT` heißt, die Antwort kommt aus dem Zwischenspeicher und sagt über
den neuen Stand nichts. Beim Börsenspiel kommt dazu, dass der Browser die Datei **nie** unter der
schlichten Adresse holt, sondern unter `…?v=<Prüfsumme>` – eine veraltete Antwort auf
`training.js` ohne Anhängsel bedeutet dort also gar nichts. Im Zweifel die Datei auf der Platte
ansehen (`KI-Ordner/Karteikarten App/Karteikarten WebApp/wwwroot/…`), die ist sofort live.


## Modell-Mitschrift: wer benutzt das Sprachmodell?

**Warum.** Das eigene Modell hat **einen** Rechenplatz. Wenn es belegt ist, warten alle anderen.
Der Zugangsdienst davor (`deploy/server/modellzugang.py`) schreibt absichtlich nichts mit – er
sieht ohnehin nur einen gemeinsamen Schlüssel und kein Konto. Wer das Modell benutzt, weiß
deshalb nur die Webapp selbst, und zwar an den Stellen, an denen sie es ruft.

**Was festgehalten wird.** Konto, Zeitpunkt, Funktion, Anbieter, Modellname, Tokens, Dauer und
ob es geklappt hat. **Keine Gesprächsinhalte** – weder Frage noch Antwort. So steht es auch in
der Datenschutzerklärung (`Pages/Privacy.cshtml`, Abschnitt 6).

**Die Teile:**

- `Models/Modellnutzung.cs` – eine Zeile je Anfrage. Tabelle `Modellnutzungen`, in `Program.cs`
  von Hand angelegt (wie bei allen später dazugekommenen Tabellen), zwei Indizes auf `Zeitpunkt`
  und `(Benutzer, Zeitpunkt)`.
- `Services/Modellmitschrift.cs` – der Schreiber. `Festhalten(…)` kehrt **sofort** zurück und legt
  die Zeile in eine begrenzte Warteschlange (2000 Plätze, bei Überlauf fällt die neueste Zeile
  weg); ein einziger Hintergrundfaden schreibt sie in die Datenbank. Darum bremst die Mitschrift
  keine Anfrage und zwei Fäden schreiben nie gleichzeitig in SQLite. Geht das Schreiben schief,
  landet das im Protokoll – die KI-Funktion läuft weiter.
- **Master-Cockpit** (30.12.2026, `/statistik/cockpit`, nur ADM und test, `StatistikZugriff.DarfCockpit`; „adm“ ist ein anderes Konto): `Pages/Statistik/Cockpit.cshtml`, `wwwroot/js/cockpit.js`, `Services/Cockpit.cs`. Zeigt alle laufenden Arbeiten, Grafikkarte, Auslastung, zuletzt benutzte Bereiche je Konto und die letzten Modellaufrufe. Jeder lange Dienst hat eine Methode `Cockpit()`, die `CockpitZeile`n liefert, ohne Inhalte; neue Dienste in `CockpitSammler` eintragen.
  `Anwesenheit` merkt sich höchstens 24 Stunden im Arbeitsspeicher; der Reiter des Börsenspiels kommt über die Kopfzeile `X-Reiter` bei `/api/state`. Neue Reiter auch in `Anwesenheit.Reiter` eintragen. Mehr festhalten heißt: Datenschutzerklärung, Abschnitt 4b, mit ändern.
- `Pages/Statistik/Modellnutzung.cshtml` – die Ansicht unter `/statistik/modellnutzung`,
  nur für ADM (`StatistikZugriff.IstAdm`). Zeitraum und Konto wählbar; zeigt je Konto den letzten
  Zugriff, die Anzahl, die Rechenzeit und wofür, dazu eine Aufstellung je Funktion und die
  letzten 200 Zeilen.

**Wer sich meldet** (jede Stelle, die wirklich ein Sprachmodell ruft):

| Stelle | Dienst-Name in der Mitschrift |
|---|---|
| `Pages/ApiChat/Index.cshtml.cs` (Antwort) | `Chat` |
| `Pages/ApiChat/Index.cshtml.cs` (Dateirunden) | `Chat-Datei` – eine Zeile **je Runde**, jede belegt den Rechenplatz |
| `Services/LibreChatModell.cs` (Weiterleitung `/internal/librechat/qwen/v1/chat/completions`) | `LibreChat` |
| `Pages/KartenKi/Index.cshtml.cs` | `Karteikarten-KI` – Kartenschreiben und der kurze Wikidata-Planungsschritt |
| `Pages/Notizen/KiErstellen.cshtml.cs` | `Notiz-KI` |
| `Services/Vereinfachung/Vereinfachung.cs` | `Einfache Sprache` |
| `Services/Boerse/BoersenFirma.cs` | `Börse: Firmentafel` |

Kommt eine neue KI-Funktion dazu, gehört dort ein `Festhalten(…)` hin – sonst fehlt sie in der
Ansicht. Die Namen stehen als Konstanten in `Modellmitschrift`.

**Grenzen, ehrlich benannt:**

- Bei LibreChat und bei der Karteikarten-KI gibt es **keine Tokenzahlen**. Beide streamen die
  Antwort durch; die Webapp liest sie unterwegs nicht mit, nur Konto, Zeitpunkt und Dauer stehen fest.
- Wer das Modell unter Umgehung der Webapp anspricht (direkt am Zugangsdienst mit dem Schlüssel),
  taucht nicht auf. Das ist Absicht: Dort gibt es kein Konto.
- Vorlesen, Rechtschreibprüfung, Übersetzer, Texterkennung und die semantische Suche benutzen
  **kein** Sprachmodell und stehen deshalb nicht drin.

**Einstellungen** (`appsettings.json`, Abschnitt `Modellmitschrift`): `Aktiv` (Standard `true`)
schaltet das Mitschreiben ab; `TageAufheben` (Standard 90) sagt, wie lange die Zeilen bleiben –
0 oder weniger heißt „nie löschen“. Aufgeräumt wird höchstens alle sechs Stunden, nebenbei beim
Schreiben. Beim Löschen eines Kontos gehen die Zeilen mit (`Pages/Konto/Loeschen.cshtml.cs`).

## Texterkennung / Foto einlesen (Stand 14. Dezember 2026)

- Seite `/karten/foto?stapelId=…`, verlinkt auf der Stapelseite unter „Importieren & Exportieren“.
- **Zwei Schritte mit Absicht:** Erst Bild → Text (Knopf „Text erkennen“), dann Text → Karten
  (Knopf „Karten anlegen“). Dazwischen steht der erkannte Text in einem Textfeld und lässt sich
  verbessern. Texterkennung liest nie fehlerfrei; ohne diesen Zwischenschritt entstünden Karten
  mit „1“ statt „l“, die niemand mehr findet.
- `Services/Ocr/Texterkennung.cs` startet `/usr/bin/tesseract <datei> stdout -l deu --psm 3`
  über `nice`/`taskset` auf den Kernen von Knoten 0 (wie Übersetzer und Vorlesen), mit
  Zeitgrenze und Bremse. Danach werden Trennstriche am Zeilenende zusammengezogen.
- Zerlegt wird je Zeile am gewählten Trennzeichen (`FotoModel.Zerlegen`, Vorgabe `::`).
- **Tesseract gehört nicht zur WebApp.** `Verfuegbar` prüft, ob das Programm da ist, und
  `SpracheVorhanden` fragt `tesseract --list-langs` ab; fehlt etwas, bleibt die Seite erreichbar
  und nennt `bash deploy/ocr/einrichten.sh`. Das Skript prüft und zeigt den apt-Befehl, mit
  `--installieren` führt es ihn aus (braucht das Passwort des Nutzers).
- Einstellungen in appsettings unter `Texterkennung`.

## Semantische Suche (Stand 14. Dezember 2026)

- Seite `/suche`: eine Suche über alle eigenen Karteikarten und Notizen. **Immer beide Wege
  nebeneinander** – sinngemäß über Vektoren und wörtlich über `LIKE`. So findet die Seite auch,
  was noch nicht im Index steht, und bleibt bei abgeschaltetem Dienst brauchbar.
- Der Dienst: `deploy/einbettung/` (Python + ONNX Runtime, Modell multilingual-e5-small als
  ONNX, 384 Zahlen je Text, nur CPU) läuft als Benutzerdienst `blueprinthub-einbettung` auf
  127.0.0.1:8099 – genau wie die Rechtschreibprüfung. Einrichten:
  `bash deploy/einbettung/einrichten.sh`.
- Das Modell braucht die Vorsilben `query:` (Frage) und `passage:` (Inhalt). Deshalb hat jede
  Anfrage ein Feld `art`; ohne diese Unterscheidung wird es spürbar schlechter.
- Gespeichert wird in der Tabelle `Einbettungen` (Art, FremdId, Hash, Vektor als BLOB). Der
  **Hash des eingebetteten Textes** entscheidet, ob neu gerechnet werden muss – deshalb müssen
  Hintergrunddienst und Suchseite denselben Text bauen, und deshalb gibt es `SemantikTexte`.
- `SemantikIndex` ist ein `BackgroundService`: alle drei Minuten, höchstens 200 Einträge je
  Durchgang, räumt verwaiste Zeilen weg und schläft weiter, wenn der Dienst nicht antwortet.
  Nichts davon blockiert das Speichern einer Karte.
- **Wichtig für das Verständnis der Zahlen (nachgemessen):** Die Ähnlichkeiten dieses Modells
  liegen eng beieinander – eine passende Karte bekommt rund 0,85, eine völlig fremde noch 0,75.
  Zwei nackte Wörter gegeneinander taugen gar nicht („Zellteilung“ ~ „Mitose“ 0,77, aber
  „Zellteilung“ ~ „Fahrradkette“ 0,80). Deshalb sortiert die Suche nach **Rangfolge**: Untergrenze
  0,80, und angezeigt wird nur, was höchstens 0,05 hinter dem besten Treffer liegt. Aus demselben
  Grund steht an den Treffern kein Prozentwert, sondern nur „sinngemäß“ (der Wert im Tooltip).
- Die gekürzte Modelldatei (int8, 118 MB) wurde gegen die volle (470 MB) gemessen: gleiche Werte
  bis auf die dritte Stelle, knapp doppelt so schnell. Deshalb ist sie die Voreinstellung.
- Einstellungen in appsettings unter `Semantik`.

## Agenten holen eine Auszeit des Servers nach (25. Dezember 2026)

`Services/Boerse/BoersenSpielNachholen.cs`. `BoersenAgent.GeprueftBis` merkt sich, bis wann der Motor
den Agenten geprüft hat (mindestens alle zehn Minuten gespeichert). Liegt das nach dem Start über
30 Minuten zurück, spielt `AgentenNachholenAsync` die Zeit dazwischen nach und bucht echte Käufe und
Verkäufe mit dem damaligen Zeitpunkt. Bis das geklappt hat, handelt dieser Agent nicht live.

* **Kein Kurs aus der Zukunft:** entschieden wird auf der letzten fertigen Kerze, gekauft zur
  Eröffnung der nächsten; Modelle lernen nur aus Kerzen, die damals fertig waren (`LueckeLernen`).
* `AgentEntscheiden` (BoersenSpielAgent.cs) ist die eine Stelle für live und Nachholen.
* `Uhr()` statt `BoersenKurse.Jetzt()` in allem, was für einen Agenten bucht – sonst trägt das
  Nachgeholte die heutige Zeit.
* Geprüft wird je Stundenkerze, nicht alle 20 Sekunden. Nur Betriebsart „auto“; angehaltene Agenten
  holen nichts nach. Minutentakte reichen beim Kursdienst nur 55 Tage zurück.
