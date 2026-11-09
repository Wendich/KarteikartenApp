// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

async function reihenfolge(page, anlegen, oeffentlich, eigene) {
    const positionen = await Promise.all([anlegen, oeffentlich, eigene].map(selector =>
        page.locator(selector).evaluate(element => {
            const rect = element.getBoundingClientRect();
            return { oben: rect.top, unten: rect.bottom };
        })));
    assert(positionen[0].unten <= positionen[1].oben, 'Anlegen muss vollständig oberhalb der öffentlichen Suche stehen.');
    assert(positionen[1].unten <= positionen[2].oben, 'Eigene Inhalte müssen unterhalb der öffentlichen Suche stehen.');
    assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1),
        'Die zusammengefasste Seite darf nicht horizontal überlaufen.');
}

async function navigation(page, aktiv) {
    const header = page.locator('header');
    assert.equal(await header.getByRole('link', { name: '📇 Karteikarten', exact: true }).count(), 1);
    assert.equal(await header.getByRole('link', { name: '📝 Notizen', exact: true }).count(), 1);
    assert.equal(await header.getByRole('link', { name: /Meine Stapel|Öffentliche/ }).count(), 0);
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
        await reihenfolge(page, '#karteikarten-anlegen', '#oeffentliche-karten', '#meine-karten');
        await page.locator('#gastkarten-frage').fill('Lokale Frage ' + kennung);
        await page.locator('#gastkarten-antwort').fill('Lokale Antwort');
        await page.getByRole('button', { name: 'Karte speichern', exact: true }).click();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        await page.locator('#OeffentlichQ').fill('nicht-vorhanden-' + kennung);
        await page.locator('#oeffentliche-karten button[type=submit]').click();
        assert.match(await page.locator('#oeffentliche-karten-ergebnisse').innerText(), /Keine Stapel/);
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
        await reihenfolge(p, '#karteikarten-anlegen', '#oeffentliche-karten', '#meine-stapel');
        const stapelName = 'Eigener Stapel ' + kennung;
        await p.locator('#Stapel_Name').fill(stapelName);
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
        await p.goto(base + '/?OeffentlichQ=' + kennung);
        assert.match(await p.locator('#oeffentliche-karten-ergebnisse').innerText(), new RegExp(stapelName));
        assert.match(await p.locator('#meine-stapel').innerText(), new RegExp(stapelName));
        await p.locator('#Q').fill('keine-eigene-übereinstimmung');
        await p.getByRole('button', { name: 'Anwenden', exact: true }).click();
        assert.equal(new URL(p.url()).searchParams.get('OeffentlichQ'), kennung);
        assert.match(await p.locator('#meine-stapel').innerText(), /Keine Stapel für diese Filter/);
        assert.match(await p.locator('#oeffentliche-karten-ergebnisse').innerText(), new RegExp(stapelName));
        await p.setViewportSize({ width: 390, height: 844 });
        await reihenfolge(p, '#karteikarten-anlegen', '#oeffentliche-karten', '#meine-stapel');
        await p.setViewportSize({ width: 1440, height: 1000 });
        console.log('OK: Angemeldete Startseite, eingebettetes Stapelanlegen, CSV-Karten, Veröffentlichung und unabhängige eigene Suche.');

        await p.goto(base + '/notizen');
        const notizName = 'Öffentliche Notiz ' + kennung;
        await p.locator('#Notiz_Titel').fill(notizName);
        await p.locator('#editor').fill('Öffentlicher Notizinhalt aus dem zusammengefassten Reiter.');
        await p.locator('#speichernWeiter').click();
        await p.waitForURL(/\/notizen\/bearbeiten\/\d+$/i);
        await p.locator('#teilenLink').click();
        await p.locator('#Beschreibung').fill('Öffentlicher Testinhalt für die zusammengefasste Notizensuche.');
        await p.locator('#fr2').check();
        // Stapel haben keine Gruppen mehr; für die öffentliche Notiz wird die erste Gruppe hier angelegt.
        await p.locator('#NeueGruppe').fill('Testgruppe ' + kennung);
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
