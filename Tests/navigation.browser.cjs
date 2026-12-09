// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

async function reihenfolge(page, ...selektoren) {
    const positionen = await Promise.all(selektoren.map(selector =>
        page.locator(selector).evaluate(element => {
            const rect = element.getBoundingClientRect();
            return { oben: rect.top, unten: rect.bottom };
        })));
    for (let i = 1; i < positionen.length; i++)
        assert(positionen[i - 1].unten <= positionen[i].oben, `${selektoren[i - 1]} muss oberhalb von ${selektoren[i]} stehen.`);
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1),
        'Die zusammengefasste Seite darf nicht horizontal überlaufen.');
}

async function navigation(page, aktiv) {
    const header = page.locator('header');
    assert.equal(await header.getByRole('link', { name: '📇 Karteikarten', exact: true }).count(), 1);
    assert.equal(await header.getByRole('link', { name: '📝 Notizen', exact: true }).count(), 1);
    assert.equal(await header.getByRole('link', { name: '🌍 Öffentliche Karteikarten', exact: true }).count(), 1);
    assert.equal(await header.getByRole('link', { name: /Meine Stapel/ }).count(), 0);
    assert.equal(await header.locator('.nav-tab.active').count(), 1);
    assert.match(await header.locator('.nav-tab.active').innerText(), aktiv);
}

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5113';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const gast = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const konto = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const fremd = await browser.newContext();
    const kennung = crypto.randomBytes(6).toString('hex');
    const fehler = [];
    try {
        const page = await gast.newPage();
        page.on('pageerror', error => fehler.push(error.message));
        assert.equal((await page.goto(base)).status(), 200);
        await navigation(page, /Karteikarten/);
        await reihenfolge(page, '#karteikarten-anlegen', '#meine-karten');
        assert.equal(await page.locator('#oeffentliche-karten-ergebnisse').count(), 0, 'Öffentliche Karten haben einen eigenen Reiter.');
        await page.locator('#gastkarten-frage').fill('Lokale Frage ' + kennung);
        await page.locator('#gastkarten-antwort').fill('Lokale Antwort');
        await page.getByRole('button', { name: 'Karte speichern', exact: true }).click();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        await page.locator('#nav-oeffentlich').click();
        await page.waitForURL(/\/karten\/oeffentlich/i);
        await navigation(page, /Öffentliche Karteikarten/);
        await page.locator('#Q').fill('nicht-vorhanden-' + kennung);
        await page.getByRole('button', { name: 'Suchen', exact: true }).click();
        assert.match(await page.locator('#oeffentliche-karten-ergebnisse').innerText(), /Keine Stapel/);
        await page.goto(base);
        await page.locator('#gastkarten-status').filter({ hasText: 'Lokale Karten geladen' }).waitFor();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        assert.equal(await page.locator('#oeffentliche-notizen-ergebnisse').count(), 0);

        assert.equal((await page.goto(base + '/notizen')).status(), 200);
        await navigation(page, /Notizen/);
        await reihenfolge(page, '#notizen-anlegen', '#oeffentliche-notizen', '#meine-notizen');
        assert.equal(await page.locator('#oeffentliche-karten-ergebnisse').count(), 0);
        await page.locator('#Notiz_Titel').fill('Gastnotiz ' + kennung);
        await page.locator('#editor').fill('Eingebetteter Editor mit automatischem Speichern.');
        await page.locator('label[for="farbe-rosa"]').click();
        await page.locator('#speicherStatus').filter({ hasText: 'Automatisch gespeichert' }).waitFor();
        const gastId = Number(await page.locator('#Notiz_Id').inputValue());
        assert(gastId > 0);
        assert.equal(new URL(page.url()).pathname, '/notizen', 'Autosave darf die Übersichts-URL nicht ändern.');
        assert.match(await page.locator('#editor').getAttribute('class'), /notiz-farbe-rosa/);
        await page.locator('#notizForm').getByRole('button', { name: '✔ Fertig', exact: true }).click();
        await page.locator('#meine-notizen .stretched-link-titel').filter({ hasText: kennung }).waitFor();
        assert.equal((await fremd.request.get(base + '/notizen/bearbeiten/' + gastId)).status(), 404);
        await page.setViewportSize({ width: 390, height: 844 });
        await reihenfolge(page, '#notizen-anlegen', '#oeffentliche-notizen', '#meine-notizen');
        console.log('OK: Gastnavigation, Reihenfolge, lokale Karten und eingebetteter Gasteditor mit Autosave ohne URL-Wechsel; mobil ohne Überlauf.');

        const p = await konto.newPage();
        p.on('pageerror', error => fehler.push(error.message));
        await p.goto(base + '/konto/registrieren');
        const passwort = crypto.randomBytes(24).toString('hex');
        await p.locator('#Benutzername').fill('navigation-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');
        await p.goto(base);
        assert.equal(new URL(p.url()).pathname, '/');
        await navigation(p, /Karteikarten/);
        await reihenfolge(p, '#karteikarten-anlegen', '#meine-stapel');

        // Reihenfolge der Reiter im angemeldeten Zustand (vom Nutzer so verlangt):
        // Börsenspiel, LibreChat, Rhythmus-Separierung, Community, Nachrichten, Wetter.
        const reiter = (await p.locator('header .navbar-nav .nav-tab').allInnerTexts()).map(s => s.trim());
        const stelle = name => {
            const i = reiter.findIndex(s => s.includes(name));
            assert(i >= 0, 'Reiter fehlt: ' + name + ' – vorhanden: ' + reiter.join('|'));
            return i;
        };
        const iBoerse = stelle('Börsenspiel'), iLibre = stelle('LibreChat'), iStem = stelle('Rhythmus-Separierung');
        const iCommunity = stelle('Community'), iNachrichten = stelle('Nachrichten'), iWetter = stelle('Wetter');
        assert.equal(iStem, iLibre + 1, 'Rhythmus-Separierung muss direkt unter LibreChat stehen: ' + reiter.join('|'));
        assert.equal(iWetter, iNachrichten + 1, 'Wetter muss direkt unter Nachrichten stehen: ' + reiter.join('|'));
        assert(iBoerse < iWetter && iCommunity < iWetter, 'Börsenspiel und Community müssen über dem Wetter stehen: ' + reiter.join('|'));
        assert(!reiter.some(s => s.includes('Heute')), 'Der Reiter „Heute“ ist im Wetter aufgegangen: ' + reiter.join('|'));

        // Die Anleitung zur Rhythmus-Separierung: Befehlskästen mit Kopier-Knopf.
        await p.locator('#nav-stemtrennung').click();
        await p.waitForURL(/\/stemtrennung/);
        await navigation(p, /Rhythmus-Separierung/);
        assert(await p.locator('.stem-kopieren').count() >= 8, 'Zu wenige Kopier-Knöpfe auf der Anleitung.');
        assert.match(await p.locator('#stem-skript').innerText(), /audio-separator "\$f" --model_filename "\$M" --output_dir/);
        assert.match(await p.locator('#stem-install').innerText(), /uv venv --python 3\.12/);

        // Modellauswahl: fünf Modelle, Ausgabe-Spuren und Befehle richten sich danach.
        assert.equal(await p.locator('input[name=stem-modell]').count(), 5, 'Es sollen fünf Modelle wählbar sein.');
        assert.equal(await p.locator('#stem-ausgabe li').count(), 2, 'BS-Roformer liefert zwei Spuren.');
        assert.match(await p.locator('#stem-starten').innerText(), /stems-trennen\.sh model_bs_roformer/);
        await p.locator('#stem-modell-htdemucs-6s').check();
        assert.equal(await p.locator('#stem-ausgabe li').count(), 6, 'Das Sechs-Spuren-Modell liefert sechs Spuren.');
        assert.match(await p.locator('#stem-ausgabe').innerText(), /Gitarre.*Klavier/s);
        assert.match(await p.locator('#stem-starten').innerText(), /stems-trennen\.sh htdemucs_6s\.yaml$/m);
        assert.match(await p.locator('#stem-symbol').innerText(), /stems-trennen\.sh htdemucs_6s\.yaml/);
        assert.match(await p.locator('#stem-symbol').innerText(), /stems-trennen-htdemucs-6s\.desktop/);
        await p.locator('#stem-modell-htdemucs-ft').check();
        assert.equal(await p.locator('#stem-ausgabe li').count(), 4, 'Demucs 4 liefert vier Spuren.');
        assert.match(await p.locator('#stem-hinweis').innerText(), /Beste Qualität/);
        console.log('OK: Reiterfolge angemeldet und Anleitung „Rhythmus-Separierung vom Gesang“ mit Modellauswahl.');
        await p.goto(base);
        const stapelName = 'Eigener Stapel ' + kennung;
        const kategorie = 'Deutsch - Spanisch ' + kennung;
        await p.locator('#Stapel_Name').fill(stapelName);
        // Ohne Kategorie kein Stapel: das Pflichtfeld verhindert das Absenden.
        await p.locator('#stapel-anlegen-form button[type=submit]').click();
        assert.equal(new URL(p.url()).pathname, '/', 'Stapel ohne Kategorie darf nicht angelegt werden.');
        // Die drei Sprach-Kategorien stehen auch einem neuen Konto zur Auswahl.
        const angeboten = await p.locator('#m-GruppeWahl option').allInnerTexts();
        for (const k of ['Deutsch - Englisch', 'Deutsch - Französisch', 'Deutsch - Spanisch'])
            assert(angeboten.some(t => t.includes(k)), 'Standard-Kategorie fehlt in der Auswahl: ' + k);
        await p.locator('#m-GruppeWahl').selectOption('neu');
        await p.locator('#m-NeueGruppe').fill(kategorie);
        await p.locator('#stapel-anlegen-form button[type=submit]').click();
        await p.waitForURL(/\/stapel\/detail\/\d+$/i);
        // Import und Export liegen in einem zusammengefassten Aufklappbereich.
        await p.evaluate(() => document.querySelector('details.import-export')?.setAttribute('open', ''));
        await p.locator('#csv-datei').setInputFiles({
            name: 'testkarten.csv', mimeType: 'text/csv',
            buffer: Buffer.from('Vorderseite;Rueckseite\n'
                + Array.from({ length: 10 }, (_, i) => `Testfrage-${kennung}-${i};Antwort-${i}`).join('\n'))
        });
        await p.locator('.csv-import-form button[type=submit]').click();
        await p.getByRole('button', { name: /Ganzen Stapel veröffentlichen/ }).waitFor({ state: 'visible' });
        await p.getByRole('button', { name: /Ganzen Stapel veröffentlichen/ }).click();
        // Öffentliche Karteikarten im eigenen Reiter, nach Kategorie einsortiert und nach Kategorie suchbar.
        await p.goto(base + '/karten/oeffentlich?Q=' + encodeURIComponent(kategorie));
        await navigation(p, /Öffentliche Karteikarten/);
        const oeffentlich = await p.locator('#oeffentliche-karten-ergebnisse').innerText();
        assert.match(oeffentlich, new RegExp(stapelName));
        assert.match(oeffentlich, new RegExp(kategorie));
        // Alte Links auf die öffentliche Suche der Startseite führen in den neuen Reiter.
        await p.goto(base + '/?OeffentlichQ=' + kennung);
        assert.match(new URL(p.url()).pathname, /\/karten\/oeffentlich/i);
        await p.goto(base);
        assert.equal(await p.locator('#oeffentliche-karten-ergebnisse').count(), 0);
        assert.match(await p.locator('#meine-stapel .kategorie-titel').first().innerText(), new RegExp(kategorie));
        assert.match(await p.locator('#meine-stapel').innerText(), new RegExp(stapelName));
        await p.locator('#Q').fill('keine-eigene-übereinstimmung');
        await p.getByRole('button', { name: 'Anwenden', exact: true }).click();
        assert.match(await p.locator('#meine-stapel').innerText(), /Keine Stapel für diese Filter/);
        await p.setViewportSize({ width: 390, height: 844 });
        await reihenfolge(p, '#karteikarten-anlegen', '#meine-stapel');
        await p.setViewportSize({ width: 1440, height: 1000 });
        console.log('OK: Stapel nur mit Kategorie, Meine Stapel nach Kategorien, öffentliche Karteikarten im eigenen Reiter.');

        await p.goto(base + '/notizen');
        const notizName = 'Öffentliche Notiz ' + kennung;
        await p.locator('#Notiz_Titel').fill(notizName);
        await p.locator('#editor').fill('Öffentlicher Notizinhalt aus dem zusammengefassten Reiter.');
        await p.locator('#speichernWeiter').click();
        await p.waitForURL(/\/notizen\/bearbeiten\/\d+$/i);
        await p.locator('#teilenLink').click();
        await p.locator('#Beschreibung').fill('Öffentlicher Testinhalt für die zusammengefasste Notizensuche.');
        await p.locator('#fr2').check();
        // Öffentliche Notizen nutzen dieselben Kategorien wie die Stapel.
        await p.locator('#GruppeWahl').selectOption({ label: '📁 ' + kategorie });
        await p.getByRole('button', { name: 'Speichern', exact: true }).click();
        await p.locator('#linkFeld').waitFor();
        await p.goto(base + '/notizen?OeffentlichQ=' + kennung);
        await navigation(p, /Notizen/);
        await reihenfolge(p, '#notizen-anlegen', '#oeffentliche-notizen', '#meine-notizen');
        assert.match(await p.locator('#oeffentliche-notizen-ergebnisse').innerText(), new RegExp(notizName));
        assert.equal(await p.locator('#oeffentliche-karten-ergebnisse').count(), 0);
        assert.equal(await p.locator('#meine-notizen .stretched-link-titel').filter({ hasText: notizName }).count(), 1);
        await p.locator('#Q').fill('keine-eigene-übereinstimmung');
        await p.locator('#meine-notizen button[type=submit]').filter({ hasText: 'Suchen' }).click();
        assert.equal(new URL(p.url()).searchParams.get('OeffentlichQ'), kennung);
        assert.match(await p.locator('#meine-notizen').innerText(), /Keine Notiz passt/);
        assert.match(await p.locator('#oeffentliche-notizen-ergebnisse').innerText(), new RegExp(notizName));
        await p.setViewportSize({ width: 390, height: 844 });
        await reihenfolge(p, '#notizen-anlegen', '#oeffentliche-notizen', '#meine-notizen');
        const oeffentlicherLeser = await fremd.newPage();
        await oeffentlicherLeser.goto(base + '/notizen?OeffentlichQ=' + kennung);
        assert.match(await oeffentlicherLeser.locator('#oeffentliche-notizen-ergebnisse').innerText(), new RegExp(notizName));
        assert.equal(await oeffentlicherLeser.locator('#meine-notizen .stretched-link-titel').count(), 0);
        assert.deepEqual(fehler, []);
        console.log('OK: Notiz im eingebetteten Editor erstellen, öffentlich teilen, getrennte öffentliche/eigene Suche und Besitzisolation; beide Reiter auf Desktop und Mobilgeräten.');
    } finally {
        await gast.close();
        await konto.close();
        await fremd.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
