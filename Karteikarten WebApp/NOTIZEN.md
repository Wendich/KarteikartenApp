# Notizen ohne Konto

Es gibt kein separates Paste-/Wastebin-Tool. Gäste nutzen den bestehenden Editor
unter `/notizen/bearbeiten` und ihre Übersicht unter `/notizen`.
`/notizen/neu` ist ein zusätzlicher direkter Einstieg in denselben Editor;
`/notizen/index` führt ebenfalls zur Übersicht. Beide funktionieren ohne Konto.

## Zusammengefasste Reiter

Die Hauptnavigation enthält einen Reiter **Karteikarten** und einen Reiter
**Notizen**, keine getrennten Einträge für eigene Stapel oder öffentliche Inhalte.
Beide Seiten haben dieselbe feste Reihenfolge:

1. Oben anlegen: auf `/` das Stapelformular für Konten beziehungsweise der lokale
   Karteneditor für Gäste; auf `/notizen` der vollständige Notizeditor.
2. Darunter öffentliche Inhalte suchen und nach Gruppen anzeigen: auf `/`
   ausschließlich Karteikarten, auf `/notizen` ausschließlich Notizen.
3. Ganz unten die eigenen Stapel/lokalen Karten beziehungsweise eigenen Notizen
   einschließlich bisheriger Filter, Ordner, Archiv und Aktionen.

Öffentliche Suche (`OeffentlichQ`, maximal 100 Zeichen) und eigene Suche (`Q`)
sind getrennt. Das erste automatische Speichern im eingebetteten Notizeditor
bleibt auf der Übersicht, statt deren URL auf eine einzelne Notiz umzuschreiben.
„Speichern“ öffnet wie zuvor den Einzelnotizeditor, „Fertig“ lädt die Übersicht
mit der aktualisierten eigenen Liste. Die Formulare verwenden weiterhin die
bisherigen Anlege-/Speicherhandler samt Validierung und Besitzprüfung.

`/?ansicht=stapel`, `/stapel/neu`, `/notizen/bearbeiten` und `/notizen/neu`
bleiben kompatibel. `/notizen/oeffentlich` bleibt für bestehende Links als
gemeinsame öffentliche Übersicht erreichbar und verlinkt auf die neuen Bereiche.

## Bedienung

1. Titel und Text eingeben. Nach fünf Sekunden ohne Änderung wird automatisch
   gespeichert; „Speichern“ bleibt im Editor, „Fertig“ öffnet die Übersicht.
2. „Teilen“ öffnen, eine kurze Beschreibung eingeben, „Nur mit Link“ und eine
   Laufzeit von **1 bis 90 Tagen** wählen (Vorgabe: sieben Tage).
3. Freigabe speichern und den Leselink kopieren.

Die Laufzeit beginnt mit dem Speichern der Freigabe. Erneutes Speichern kann sie
bewusst verlängern. „Privat“ widerruft den Link; „Neuen Link erzeugen“ widerruft den
alten Token, verändert aber nicht den Ablaufzeitpunkt. Ein abgelaufener Link wird
erst durch erneutes Speichern der Freigabe wieder nutzbar.

**Wichtig:** Gastbesitz ist browsergebunden, kein Konto. Das HttpOnly-Cookie läuft
90 Tage nach seiner Erstellung ab. Löschen der Cookies, Browserwechsel oder das
Schließen einer privaten Browsersitzung kann den Bearbeitungszugriff verlieren
lassen. Der Warnhinweis erscheint in Übersicht, Editor und Freigabeformular.
Wichtige Texte über die vorhandenen HTML-/Text-Exporte sichern. Registrieren, Anmelden und
Passwort-Zurücksetzen übernehmen die Gastnotizen dieses Browsers automatisch ins Konto
(`NotizZugriff.GastnotizenUebernehmenAsync`): UserId wird gesetzt, GastBesitzHash und
OrdnerId geleert, das Gast-Cookie gelöscht und eine Meldung angezeigt. Angemeldete Nutzer können eine aktive
geteilte Notiz mit der vorhandenen Kopierfunktion als eigene private Kopie sichern.
Ein Leselink ersetzt niemals die Besitz-Capability. Heruntergeladene Kopien bleiben
auch nach Widerruf/Ablauf beim Empfänger.

Für Gäste verfügbar: Texteditor mit Toolbar/Checkliste, Schlagwörter, Farben,
Anheften, Aktiv-/Archivansicht, Duplizieren, Löschen, Export, Drucken und Linkfreigabe.
PDF-Upload, Ordner, KI, Karteikartenerstellung und Versionsverlauf bleiben
kontogebunden und werden für Gäste ausgeblendet.
Gastnotizen können nicht öffentlich gelistet werden.

## Routen und Besitzgrenzen

Zusätzlich zu den bereits anonymen `/notizen/geteilt/{token}` und
`/notizen/oeffentlich` sind genau folgende Razor Pages anonym zugelassen:

| Page | Zugriffe |
|---|---|
| `/Notizen/Index` | Neuer Editor, öffentliche Notizen und getrennte eigene Liste; Anheften, Archivieren, Duplizieren prüfen weiterhin den Besitzer. Ordner-POSTs benötigen ein Konto. |
| `/Notizen/Bearbeiten/{id?}` | Neu, Bearbeiten, Autospeichern, Export und eigene PDFs prüfen den Besitzer; Gast-PDF-Uploads sind gesperrt. |
| `/Notizen/Teilen/{id}` | Alle Freigabehandler prüfen den Besitzer. Für Gäste ausschließlich privat/per Link. |
| `/Notizen/Loeschen/{id}` | GET und POST prüfen den Besitzer. |

Alle übrigen Notizseiten bleiben durch die bestehende Standardautorisierung geschützt.
POSTs behalten den Razor-Pages-Antiforgery-Schutz. Die neu geöffneten Seiten verwenden
die vorhandene `api`-Ratenbegrenzung (30 Anfragen/Minute pro Konto bzw. IP) und
`Cache-Control: no-store`. Viele Nutzer hinter derselben IP teilen dieses Limit.

`NotizZugriff` erzeugt 32 kryptographisch zufällige Bytes als Besitz-Cookie
`Notizen.Gastbesitz` (HttpOnly, SameSite=Lax, hostgebunden, Path=/, bei HTTPS Secure).
Produktiv muss wie bisher HTTPS verwendet werden. In der Datenbank wird nur der
SHA-256-Hash gespeichert, nicht der Cookie-Rohwert. Gäste erhalten **keinen**
Authentifizierungs-Cookie/Principal und keine erfundene Benutzerkennung:

- Gast: `UserId == ""`, `GastBesitzHash` entspricht der Cookie-Capability.
- Konto: `UserId` entspricht dem angemeldeten Namen, `GastBesitzHash == ""`.
- Ohne gültige Capability liefert die Gastbesitzabfrage keine Zeile, auch keine
  ältere Notiz mit leerer `UserId`. Kenntnis einer Notiz-ID oder eines Lesetokens
  gewährt keinerlei Änderungsrechte.

Freigabetokens bestehen unabhängig davon aus 32 zufälligen Bytes. Der gemeinsame
Lader der geteilten Seite prüft `FreigabeBis` in UTC **vor** HTML-, PDF- und
Kopierzugriff. Fehlender Ablauf bei Gastnotizen wird abgelehnt. Alte unbefristete
Kontofreigaben bleiben kompatibel; neu gespeicherte Freigaben sind auf 90 Tage
begrenzt. Ungültige/abgelaufene/widerrufene Links liefern 404.

Geteiltes HTML wird weiterhin mit `HtmlBereinigung` positivlistenbasiert bereinigt;
auch Speichern, Editoranzeige und HTML-Export werden nun bereinigt. Der gemeinsame
Freigabelader setzt `no-store`, `Referrer-Policy: no-referrer` und einen
Suchmaschinen-Ausschlussheader. Öffentliche Liste und Sitemap schließen Gastnotizen
und abgelaufene Freigaben zusätzlich explizit aus.

## Schema und Betrieb

Das vorhandene `EnsureCreated`-/`DatenbankSchema.SpalteErgaenzen`-Verfahren ergänzt
beim nächsten regulären Appstart additiv:

- `Notizen.GastBesitzHash TEXT NOT NULL DEFAULT ''` mit Index;
- `Notizen.FreigabeBis TEXT NULL`.

Bestehende Zeilen und Eigentümer werden nicht umgeschrieben. Es gibt keine
automatische Löschung der Inhalte nach Ablauf eines Leselinks oder Besitz-Cookies.
Linkablauf ist eine Zugriffssperre, keine Löschfrist. Verlorene Gast-Capabilities
können nicht zurückgesetzt werden; es gibt keinen Wiederherstellungs-/Transferdienst.
Gastinhalte sind ebenso wie Kontonotizen serverseitig gespeichert, nicht nur lokal.

## Validierung

```bash
dotnet build "Karteikarten WebApp/Karteikarten WebApp.csproj"
dotnet run --project Tests/Spiele.Regression/Spiele.Regression.csproj
```

`Tests/Spiele.Regression/NotizenRegression.cs` verwendet ausschließlich eine
SQLite-In-Memory-Datenbank. Geprüft werden Capability-/Kontotrennung, Besitzerfilter
der Handler, Laufzeitvalidierung, Tokenrotation, Sanitizing, PDF-Ablauf,
öffentliche Gastlistensperre und additive, wiederholbare Schemaergänzung.

Browserprüfung (vorhandener Chromium und separat installiertes `playwright`):

```bash
# Eigener Testserver, niemals die Produktionsdatenbank:
ConnectionStrings__DefaultConnection='Data Source=/tmp/notizen-browser-test.db' \
ASPNETCORE_ENVIRONMENT=Development \
dotnet run --no-launch-profile --project "Karteikarten WebApp/Karteikarten WebApp.csproj" \
  --urls http://127.0.0.1:5186

# In einem zweiten Terminal:
TEST_URL=http://127.0.0.1:5186 node Tests/notizen.browser.cjs
```

Der Browsertest erzeugt Testnotizen. Er prüft Toolbaraktionen, Checklisten-Autosave
ohne input-Ereignis, einen normalen Submit während des ersten Autosaves, Reiter,
fremde IDs/Exporte, manipulierte Ablaufzeit über 90 Tage, Antiforgery-Schutz,
Freigabeformular, anonyme Nur-Lese-Ansicht und Textexport.
Zwischen wiederholten Läufen ggf. eine Minute für die Ratenbegrenzung warten.

`Tests/navigation.browser.cjs` prüft zusätzlich die zusammengefasste Navigation,
die tatsächliche vertikale Reihenfolge auf Desktop und Mobilgeräten, beide
eingebetteten Anlegeformulare, getrennte öffentliche Suchergebnisse, unabhängige
eigene Filter und das Autospeichern ohne URL-Wechsel. Er benötigt ebenfalls
einen isolierten Testserver; `TEST_BROWSER=firefox` wählt Firefox statt Chromium.

Die Editoroberfläche bleibt ein `contenteditable`-/`execCommand`-Editor nach
vorhandenem Muster. Die Regression wurde mit Chromium geprüft, nicht mit jedem
Mobil-/Desktopbrowser. Es gibt keine Zusammenführung gleichzeitiger Änderungen
aus mehreren Tabs; wie bisher gewinnt der zuletzt gespeicherte Stand.
