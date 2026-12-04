// KI-Karteikarten (/kartenki). Nur gegen einen eigens gestarteten Testserver ausführen.
// Standard: Testserver ohne eigenes Modell -> Reiter unsichtbar, Seite meldet fehlende Freigabe.
// KARTENKI_ECHT=1: Testserver mit LokaleKi (Qwen) -> echte Erstellung, Speichern als Stapel, Stapel-Seite.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5311';
    const echt = process.env.KARTENKI_ECHT === '1';
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const gast = await browser.newContext();
    const konto = await browser.newContext();
    const fehler = [];
    try {
        const g = await gast.newPage();
        g.on('pageerror', e => fehler.push(e.message));
        await g.goto(base + '/');
        assert.equal(await g.getByRole('link', { name: /KI-Karteikarten/ }).count(), 0, 'Gäste dürfen den Reiter nicht sehen.');
        await g.goto(base + '/kartenki');
        assert.match(new URL(g.url()).pathname, /\/konto\/login/i, 'Ohne Anmeldung muss /kartenki zum Login führen.');
        console.log('OK: Gäste sehen keinen Reiter und werden zum Login geleitet.');

        const p = await konto.newPage();
        p.on('pageerror', e => fehler.push(e.message));
        const kennung = crypto.randomBytes(4).toString('hex');
        const passwort = crypto.randomBytes(24).toString('hex');
        await p.goto(base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('kartenki-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');

        // Neuer Stapel: Reiter Manuell, Quizlet-PDF, CSV (+ KI nur mit Freigabe).
        await p.goto(base + '/stapel/neu');
        const anlegeReiter = (await p.locator('.stapel-tabs .nav-link').allInnerTexts()).map(t => t.trim());
        const erwartet = ['✏️ Manuell anlegen', '📄 Quizlet-PDF importieren', '📊 CSV importieren'];
        assert.deepEqual(anlegeReiter.slice(0, 3), erwartet, 'Reiter beim Anlegen: ' + anlegeReiter.join(' | '));
        assert.equal(anlegeReiter.length, echt ? 4 : 3, 'KI-Reiter nur mit Freigabe: ' + anlegeReiter.join(' | '));

        // CSV-Import als neuer Stapel (Name leer -> Dateiname, Duplikat wird übersprungen).
        await p.locator('#tab-csv').click();
        await p.locator('#csv-neu-datei').setInputFiles({
            name: 'Vokabeln Obst.csv', mimeType: 'text/csv',
            buffer: Buffer.from('Vorderseite;Rueckseite\nApfel;apple\nBirne;pear\n"Kirsche, rot";cherry\nApfel;apple\n', 'utf8')
        });
        await p.locator('#csv-GruppeWahl').selectOption('neu');
        await p.locator('#csv-NeueGruppe').fill('Deutsch - Englisch ' + kennung);
        await p.getByRole('button', { name: /Stapel aus CSV erstellen/ }).click();
        await p.waitForURL(/\/stapel\/detail\/\d+$/i);
        assert.match(await p.locator('h1').first().innerText(), /Vokabeln Obst/);
        assert.match(await p.locator('.alert-info').first().innerText(), /mit 3 Karten aus der CSV-Datei angelegt\. 1 identische Karte übersprungen/);
        const csvText = await p.locator('body').innerText();
        for (const v of ['Apfel', 'Birne', 'Kirsche, rot', 'cherry'])
            assert(csvText.includes(v), 'CSV-Karte fehlt: ' + v);
        const csvStapelUrl = p.url();
        assert.equal(await p.locator('#ki-karten-knopf').count(), echt ? 1 : 0, 'KI-Knopf im Stapel nur mit Freigabe.');
        console.log('OK: Reiter beim Anlegen stimmen, CSV-Import legt einen neuen Stapel an.');

        // Fehlerfall: leere Datei bleibt im CSV-Reiter mit Hinweis.
        await p.goto(base + '/stapel/neu');
        await p.locator('#tab-csv').click();
        await p.locator('#csv-neu-datei').setInputFiles({ name: 'leer.csv', mimeType: 'text/csv', buffer: Buffer.from('\n', 'utf8') });
        await p.locator('#csv-GruppeWahl').selectOption({ index: 1 });
        await p.getByRole('button', { name: /Stapel aus CSV erstellen/ }).click();
        await p.waitForLoadState();
        assert.match(await p.locator('.alert-warning').first().innerText(), /CSV-Datei auswählen|keine Karten gefunden/);
        assert.equal(await p.locator('#tab-csv').getAttribute('aria-selected'), 'true', 'Nach Fehler muss der CSV-Reiter offen sein.');
        console.log('OK: Fehlerhafte CSV wird mit Hinweis im CSV-Reiter abgelehnt.');

        // Karteikarten aus Notiz: alle Kategorien mit Stapeln sichtbar, Karten bearbeitbar, Duplikat übersprungen.
        await p.goto(base + '/notizen/neu');
        await p.locator('#Notiz_Titel').fill('Obst Vokabeln Notiz');
        await p.locator('#editor').evaluate(el => {
            el.innerHTML = '<p>Überschrift ohne Trenner</p><p>Apfel = apple</p><p>Pflaume = plum</p><p>Traube = grap</p><p>Zitrone = lemon</p>';
            el.dispatchEvent(new Event('input', { bubbles: true }));
        });
        await p.locator('#speichernWeiter').click();
        await p.waitForURL(/\/notizen\/bearbeiten\/\d+$/i);
        const notizId = p.url().match(/(\d+)$/)[1];
        await p.goto(base + '/notizen/kartenerstellen/' + notizId);
        assert.match(await p.locator('#Trenner option:checked').innerText(), /Automatisch.*Frage = Antwort/);
        assert.match(await p.locator('#erkannt-anzahl').innerText(), /^4 Karten/);
        const gruppenLabels = await p.locator('#Ziel optgroup').evaluateAll(gs => gs.map(g => g.label));
        assert(gruppenLabels.some(l => l.includes('Deutsch - Englisch ' + kennung)), 'Eigene Kategorie fehlt: ' + gruppenLabels.join(' | '));
        assert(gruppenLabels.length >= 3, 'Auch leere/Standard-Kategorien müssen erscheinen: ' + gruppenLabels.join(' | '));
        const csvId = csvStapelUrl.match(/(\d+)$/)[1];
        await p.locator('#Ziel').selectOption('s:' + csvId);
        assert(await p.locator('#neuer-stapel-block').isHidden(), 'Bei vorhandenem Stapel kein Namensfeld.');
        await p.locator('textarea[name="Hinten"]').nth(2).fill('grape');      // Tippfehler korrigieren
        await p.locator('.paar-auswahl').nth(3).uncheck();                    // Zitrone weglassen
        assert.match(await p.locator('#karten-zaehler').innerText(), /3 von 4/);
        assert.match(await p.locator('#erstellen').innerText(), /3 Karten zum Stapel hinzufügen/);
        await p.locator('#erstellen').click();
        await p.waitForURL(new RegExp('/stapel/detail/' + csvId + '$', 'i'));
        assert.match(await p.locator('.alert-info').first().innerText(), /2 Karten aus der Notiz .* 1 waren schon im Stapel/);
        const nachNotiz = await p.locator('body').innerText();
        assert(nachNotiz.includes('grape') && nachNotiz.includes('plum') && !nachNotiz.includes('lemon'));

        // Neuer Stapel in neuer Kategorie
        await p.goto(base + '/notizen/kartenerstellen/' + notizId);
        await p.locator('#Ziel').selectOption('neu');
        assert(await p.locator('#neue-kategorie-block').isVisible());
        await p.locator('#NeuerGruppenName').fill('Obst ' + kennung);
        await p.locator('#NeuerStapelName').fill('Obst aus Notiz');
        await p.locator('#erstellen').click();
        await p.waitForURL(/\/stapel\/detail\/\d+$/i);
        assert.match(await p.locator('h1').first().innerText(), /Obst aus Notiz/);
        assert.match(await p.locator('.alert-info').first().innerText(), /4 Karten aus der Notiz/);
        await p.goto(base + '/notizen/kartenerstellen/' + notizId);
        const neueLabels = await p.locator('#Ziel optgroup').evaluateAll(gs => gs.map(g => g.label));
        assert(neueLabels.some(l => l.includes('Obst ' + kennung) && l.includes('1 Stapel')), 'Neue Kategorie fehlt: ' + neueLabels.join(' | '));
        console.log('OK: Karten aus Notiz – alle Kategorien sichtbar, bearbeiten, vorhandener und neuer Stapel.');

        await p.goto(base + '/');

        if (!echt) {
            assert.equal(await p.getByRole('link', { name: /KI-Karteikarten/ }).count(), 0,
                'Ohne eigenes Modell darf der Reiter nicht erscheinen.');
            assert.equal((await p.goto(base + '/kartenki')).status(), 200);
            assert.match(await p.locator('.alert-warning').innerText(), /nicht freigeschaltet/);
            assert.equal(await p.locator('#kk-chat').count(), 0);
            // Auch für einen bestehenden Stapel gesperrt; fremde/unbekannte Stapel gibt es nicht.
            assert.equal((await p.goto(base + '/kartenki?stapelId=' + csvStapelUrl.split('/').pop())).status(), 200);
            assert.match(await p.locator('.alert-warning').innerText(), /nicht freigeschaltet/);
            assert.equal((await p.goto(base + '/kartenki?stapelId=999999999')).status(), 404);
            assert.deepEqual(fehler, []);
            console.log('OK: Konto ohne Freigabe sieht keinen Reiter und bekommt einen Hinweis.');
            return;
        }

        // Reiter steht direkt neben „Karteikarten“.
        const reiter = await p.locator('#hauptnavigation .nav-tab').allInnerTexts();
        const i = reiter.findIndex(t => /Karteikarten/.test(t) && !/KI/.test(t));
        assert(i >= 0 && /KI-Karteikarten/.test(reiter[i + 1]), 'Reiter nicht neben Karteikarten: ' + reiter.join(' | '));
        await p.getByRole('link', { name: /KI-Karteikarten/ }).click();
        await p.waitForURL(/\/kartenki$/i);
        // Vorlage: feste Beschriftungen, Beispiele nur als Platzhalter, die beim Anklicken verschwinden.
        const titel = (await p.locator('.kk-feld-titel').allInnerTexts()).map(t => t.trim());
        assert.deepEqual(titel.slice(0, 4), ['Anzahl Karteikarten:', 'Vorderseite (Sprache):', 'Rückseite (Sprache):', 'Themengebiet:']);
        assert.equal(await p.locator('#KiThema').inputValue(), '', 'Themengebiet muss leer sein.');
        assert.match(await p.locator('#KiThema').getAttribute('placeholder'), /Tiere im Zoo/);
        const platzhalterFarbe = () => p.locator('#KiThema').evaluate(el => getComputedStyle(el, '::placeholder').color);
        assert.notEqual(await platzhalterFarbe(), 'rgba(0, 0, 0, 0)', 'Beispiel muss vor dem Anklicken sichtbar sein.');
        await p.locator('#KiThema').click();
        assert.equal(await platzhalterFarbe(), 'rgba(0, 0, 0, 0)', 'Beispiel muss beim Anklicken verschwinden.');
        console.log('OK: Vorlage mit festen Beschriftungen, Beispiele verschwinden beim Anklicken.');

        await p.locator('#KiAnzahl').fill('8');
        await p.locator('#KiThema').fill('Obst');
        await p.locator('#kk-senden').click();
        await p.locator('#kk-abholen').waitFor({ state: 'visible', timeout: 30000 });
        console.log('OK: Auftrag läuft im Hintergrund, die Seite wartet mit Hinweis.');

        // Seite verlassen und zurückkommen: Reiter zeigt ⏳, Warte-Anzeige erscheint wieder.
        await p.goto(base + '/');
        if (await p.locator('#kk-abholen').count() === 0) {
            const nav = await p.getByRole('link', { name: /KI-Karteikarten/ }).innerText();
            const zurueck = await p.goto(base + '/kartenki');
            assert.equal(zurueck.status(), 200);
            assert((await p.locator('#kk-abholen').count()) === 1 || (await p.locator('#kk-speichern').count()) === 1,
                'Nach dem Zurückkommen fehlt der laufende Auftrag.');
            assert.match(await p.locator('#kk-verlauf').innerText(), /Themengebiet: Obst/);
            console.log('OK: Nach dem Verlassen der Seite ist der Auftrag wieder da (Reiter: ' + nav.trim() + ').');
        }
        await p.locator('#kk-speichern').waitFor({ state: 'visible', timeout: 600000 });
        const zeilen = await p.locator('table tbody tr').count();
        assert(zeilen >= 6 && zeilen <= 8, 'Unerwartete Kartenzahl: ' + zeilen);
        console.log(`OK: Die KI hat ${zeilen} Karteikarten erstellt.`);

        // Nachbessern im Chat.
        await p.locator('#Eingabe').fill('Füge noch 2 Karten hinzu.');
        await p.locator('#kk-senden').click();
        await p.waitForFunction(n => !document.getElementById('kk-abholen')
            && document.getElementById('kk-speichern')
            && document.querySelectorAll('table tbody tr').length > n
            && document.querySelectorAll('#kk-verlauf .bg-primary').length === 2, zeilen, { timeout: 600000 });
        const danach = await p.locator('table tbody tr').count();
        const vorne = (await p.locator('table tbody tr td:nth-child(2)').allInnerTexts()).map(t => t.trim());
        console.log(`OK: Nachbessern im Chat ergibt ${danach} Karteikarten.`);

        // Name ist leer und muss neu sein: ein vorhandener Stapelname wird abgelehnt, die Karten bleiben.
        assert.equal(await p.locator('#StapelName').inputValue(), '', 'Name muss leer starten.');
        await p.locator('#kk-GruppeWahl').selectOption({ index: 1 });
        await p.locator('#StapelName').fill('Vokabeln Obst');
        await p.getByRole('button', { name: /Stapel speichern/ }).click();
        await p.locator('#kk-name-fehler').waitFor();
        assert.match(await p.locator('#kk-name-fehler').innerText(), /schon einen Stapel „Vokabeln Obst“/);
        assert.equal(await p.locator('table tbody tr').count(), danach, 'Karten müssen nach dem Fehler erhalten bleiben.');
        console.log('OK: Vorhandener Stapelname wird abgelehnt, ein neuer Name ist Pflicht.');
        const name = 'KI-Obst ' + kennung;
        await p.locator('#StapelName').fill(name);
        await p.locator('#kk-GruppeWahl').selectOption({ index: 1 });
        await p.getByRole('button', { name: /Stapel speichern/ }).click();
        await p.waitForURL(/\/stapel\/detail\/\d+$/i);
        assert.match(await p.locator('h1').first().innerText(), new RegExp(name));
        await p.goto(base + '/');
        assert.match(await p.locator('#meine-stapel').innerText(), new RegExp('Deutsch - Englisch ' + kennung + '[\\s\\S]*' + name));
        await p.goBack();
        const body = await p.locator('body').innerText();
        for (const v of vorne)
            assert(body.includes(v), 'Karte fehlt auf der Stapel-Seite: ' + v);
        assert.deepEqual(fehler, []);
        console.log(`OK: Stapel „${name}“ mit ${vorne.length} Karteikarten gespeichert und angezeigt.`);

        // KI-Reiter beim Anlegen eines neuen Stapels führt in den KI-Chat.
        await p.goto(base + '/stapel/neu');
        await p.locator('#tab-ki').click();
        assert.equal(await p.locator('#bereich-ki .kk-feld-titel').count(), 5);
        await p.locator('#KiAnzahl').fill('3');
        await p.locator('#KiThema').fill('Farben');
        await p.locator('#ki-neu-form [data-kk-knopf]').click();
        await p.waitForURL(/\/kartenki/i, { timeout: 600000 });
        await p.locator('#kk-speichern').waitFor({ state: 'visible', timeout: 600000 });
        assert.match(await p.locator('#kk-speichern').innerText(), /Name des neuen Stapels/);
        console.log(`OK: KI-Reiter beim Anlegen erstellt ${await p.locator('table tbody tr').count()} Karteikarten.`);

        // Bestehender Stapel: KI-Knopf fügt Karten zum CSV-Stapel hinzu.
        await p.goto(csvStapelUrl);
        await p.locator('#ki-karten-knopf').click();
        await p.waitForURL(/\/kartenki\?stapelId=\d+$/i);
        assert.match(await p.locator('.alert-info').innerText(), /Vokabeln Obst.*bisher 3 Karten/s);
        assert.equal(await p.locator('#KiThema').inputValue(), 'Vokabeln Obst', 'Stapelname als Themengebiet erwartet.');
        await p.locator('#KiAnzahl').fill('4');
        await p.locator('#KiThema').fill('Gemüse');
        await p.locator('#kk-senden').click();
        await p.locator('#kk-speichern').waitFor({ state: 'visible', timeout: 600000 });
        const neuVorne = (await p.locator('table tbody tr td:nth-child(2)').allInnerTexts()).map(t => t.trim());
        await p.getByRole('button', { name: /Zum Stapel „Vokabeln Obst“ hinzufügen/ }).click();
        await p.waitForURL(csvStapelUrl);
        assert.match(await p.locator('.alert-info').first().innerText(), /zum Stapel hinzugefügt/);
        const stapelText = await p.locator('body').innerText();
        for (const v of ['Apfel', ...neuVorne])
            assert(stapelText.includes(v), 'Karte fehlt im bestehenden Stapel: ' + v);
        assert.deepEqual(fehler, []);
        console.log(`OK: KI hat ${neuVorne.length} Karteikarten zum bestehenden Stapel hinzugefügt.`);

        // Live-Anzeige und Abbrechen: 300 Karten starten, nach den ersten Karten abbrechen.
        await p.goto(base + '/kartenki');
        await p.locator('#KiAnzahl').fill('300');
        await p.locator('#KiThema').fill('Alltagswortschatz');
        await p.locator('#KiQuelleWikidata').uncheck();
        await p.locator('#KiQuelleWiktionary').uncheck();
        await p.locator('#kk-senden').click();
        await p.waitForFunction(() => document.querySelectorAll('#kk-live tr').length >= 5, null, { timeout: 600000 });
        const live = await p.locator('#kk-live tr').count();
        assert.match(await p.locator('#kk-live-anzahl').innerText(), /^\d+$/);
        await p.locator('#kk-abbrechen').click();
        await p.locator('#kk-speichern').waitFor({ state: 'visible', timeout: 60000 });
        const behalten = await p.locator('table tbody tr').count();
        assert(behalten >= live && behalten < 300, `Nach Abbruch ${behalten} Karten (live waren ${live}).`);
        assert.equal(await p.locator('#kk-pruefung').count(), 0, 'Ohne Wiktionary keine Prüfzeile.');
        assert.deepEqual(fehler, []);
        console.log(`OK: Karten erscheinen live (${live}), Abbrechen behält ${behalten} Karten.`);
    } finally {
        await gast.close();
        await konto.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
