// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
// Prüft den eingebetteten wissenschaftlichen Taschenrechner im Werkzeuge-Reiter.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

// Tippt einen Ausdruck ein, bestätigt mit Enter und liefert das angezeigte Ergebnis.
async function rechnen(rahmen, ausdruck) {
    const feld = rahmen.locator('#expr');
    await feld.fill('');
    await feld.type(ausdruck);
    await feld.press('Enter');
    await rahmen.locator('#result.final').waitFor({ timeout: 5000 });
    return (await rahmen.locator('#result').innerText()).trim();
}

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5311';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const kontext = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    const fehler = [];
    try {
        const page = await kontext.newPage();
        page.on('pageerror', e => fehler.push('pageerror: ' + e.message));
        page.on('console', m => { if (m.type() === 'error') fehler.push('console: ' + m.text()); });

        // Der Rechner muss über den Werkzeuge-Reiter erreichbar sein.
        assert.equal((await page.goto(base + '/werkzeuge')).status(), 200);
        const karte = page.getByRole('link', { name: /Wissenschaftlicher Taschenrechner/ });
        assert.equal(await karte.count(), 1, 'Der Rechner muss in der Werkzeuge-Übersicht stehen.');
        assert.equal(await page.locator('header').getByRole('link', { name: /🧮 Taschenrechner/ }).count(), 0,
            'Der alte eigene Reiter darf nicht mehr in der Navigation stehen.');
        await page.locator('header .nav-tab.dropdown-toggle', { hasText: 'Werkzeuge' }).click();
        assert.equal(await page.locator('header .dropdown-menu').getByRole('link', { name: /Wissenschaftlicher Taschenrechner/ }).count(), 1,
            'Der Rechner muss im Werkzeuge-Aufklappmenü stehen.');
        await page.keyboard.press('Escape');

        // Alte Links müssen dauerhaft auf das Werkzeug umleiten.
        const umleitung = await page.goto(base + '/taschenrechner');
        assert.equal(umleitung.status(), 200);
        assert.match(page.url(), /\/werkzeuge\/rechner$/, 'Alte Taschenrechner-Links müssen umgeleitet werden.');

        const rahmenElement = page.locator('#rechner-rahmen');
        await rahmenElement.waitFor();
        const rahmen = page.frameLocator('#rechner-rahmen');
        await rahmen.locator('#keys .k').first().waitFor({ timeout: 10000 });

        // Grundrechenarten, implizite Multiplikation und Winkelfunktionen in Grad.
        assert.equal(await rechnen(rahmen, '2+3*4'), '14');
        assert.equal(await rechnen(rahmen, '3(4+1)'), '15');
        assert.equal(await rechnen(rahmen, 'sin(30)'), '0.5');
        assert.equal(await rechnen(rahmen, '2^10'), '1024');

        // Eigene Funktionen bleiben über mehrere Rechnungen hinweg gültig.
        await rechnen(rahmen, 'f(x) = x^2 + 1');
        assert.equal(await rechnen(rahmen, 'f(3)'), '10');

        // Fehlermeldungen erscheinen auf Deutsch statt als Absturz.
        const feld = rahmen.locator('#expr');
        await feld.fill('');
        await feld.type('2+');
        await feld.press('Enter');
        const meldung = (await rahmen.locator('#result').innerText()).trim();
        assert.match(meldung, /unvollständig/i, 'Fehlermeldungen müssen deutsch sein, erhalten: ' + meldung);

        // Tastenfeld und Verlauf.
        await rahmen.getByRole('button', { name: 'Alles löschen' }).click();
        assert.equal((await rahmen.locator('#result').innerText()).trim(), '0');
        assert(await rahmen.locator('#history li').count() >= 4, 'Rechnungen müssen im Verlauf stehen.');
        await rahmen.getByRole('button', { name: 'Verlauf löschen' }).click();
        assert.equal(await rahmen.locator('#history li').count(), 0, 'Der Verlauf muss leerbar sein.');

        // Die Werkzeugreiter im Rechner sind deutsch beschriftet und schaltbar.
        for (const name of ['Funktionsplot', 'Matrizen', 'Statistik', 'Gleichungen', 'Einheiten', 'Zahlensysteme']) {
            assert.equal(await rahmen.getByRole('tab', { name, exact: true }).count(), 1, 'Reiter fehlt: ' + name);
        }
        await rahmen.getByRole('tab', { name: 'Zahlensysteme', exact: true }).click();
        await rahmen.locator('#b-out').waitFor();
        assert.match(await rahmen.locator('#b-out').innerText(), /11111111/, 'Zahlensysteme müssen 255 umrechnen.');

        await rahmen.getByRole('tab', { name: 'Statistik', exact: true }).click();
        await rahmen.getByRole('button', { name: 'Berechnen' }).click();
        assert.match(await rahmen.locator('#s-out').innerText(), /Mittelwert/, 'Statistik muss deutsche Beschriftungen zeigen.');

        // Der Rahmen wächst mit dem Inhalt, damit es keinen zweiten Scrollbalken gibt.
        await page.waitForFunction(() => {
            const el = document.getElementById('rechner-rahmen');
            return el && el.getBoundingClientRect().height > 520;
        }, null, { timeout: 10000 });
        assert(await page.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1),
            'Die Werkzeugseite darf nicht horizontal überlaufen.');

        // Das Thema der Hauptseite muss sich auf den Rechner übertragen.
        const themaVorher = await rahmen.locator(':root').getAttribute('data-theme');
        await page.locator('#theme-toggle').first().click();
        await page.waitForTimeout(400);
        const themaNachher = await rahmen.locator(':root').getAttribute('data-theme');
        assert.notEqual(themaVorher, themaNachher, 'Der Rechner muss das Thema der Seite übernehmen.');

        assert.deepEqual(fehler, [], 'Es darf keine Skriptfehler geben (auch keine CSP-Verstöße).');
        console.log('Taschenrechner-Test erfolgreich.');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
