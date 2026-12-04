// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
// Prüft das Werkzeug „Glücksrad & Zufallszahl“.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5311';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    // Ohne Animation: Das Ergebnis steht sofort fest, der Test bleibt schnell.
    const kontext = await browser.newContext({ viewport: { width: 1280, height: 900 }, reducedMotion: 'reduce' });
    const fehler = [];
    try {
        const page = await kontext.newPage();
        page.on('pageerror', e => fehler.push('pageerror: ' + e.message));
        page.on('console', m => { if (m.type() === 'error') fehler.push('console: ' + m.text()); });

        assert.equal((await page.goto(base + '/werkzeuge')).status(), 200);
        // Eigener Reiter in der oberen Leiste.
        await page.locator('header').getByRole('link', { name: '🎡 Glücksrad', exact: true }).click();
        await page.waitForURL(/\/werkzeuge\/gluecksrad$/);
        assert.match(await page.locator('header .nav-tab.active').innerText(), /Glücksrad/);
        await page.locator('#rad-canvas').waitFor();
        assert.match(await page.locator('#rad-hinweis').innerText(), /10 Möglichkeiten/);

        // Zahlenmodus: Bereich 3–5, ohne Zurücklegen kommt jede Zahl genau einmal.
        await page.fill('#rad-min', '3');
        await page.fill('#rad-max', '5');
        await page.check('#rad-entfernen');
        const gezogen = [];
        for (let i = 0; i < 3; i++) {
            await page.click('#rad-drehen');
            gezogen.push((await page.locator('#rad-ergebnis').innerText()).trim());
        }
        assert.deepEqual([...gezogen].sort(), ['3', '4', '5'], 'Ohne Zurücklegen muss jede Zahl genau einmal kommen.');
        assert.ok(await page.locator('#rad-drehen').isDisabled(), 'Leerer Topf: Drehen muss gesperrt sein.');
        assert.equal(await page.locator('#rad-historie li').count(), 3);

        await page.click('#rad-zuruecksetzen');
        assert.equal(await page.locator('#rad-historie li').count(), 0);
        assert.ok(await page.locator('#rad-drehen').isEnabled());

        // Ungültiger Bereich wird gemeldet statt gezogen.
        await page.fill('#rad-min', '9');
        await page.fill('#rad-max', '2');
        assert.match(await page.locator('#rad-hinweis').innerText(), /kleiner oder gleich/);
        assert.ok(await page.locator('#rad-drehen').isDisabled());

        // Listenmodus: gezogener Eintrag verschwindet aus der Liste und kommt mit Zurücksetzen wieder.
        await page.click('label[for=rad-modus-liste]');
        await page.fill('#rad-text', 'Apfel\nBirne');
        await page.click('#rad-drehen');
        const erster = (await page.locator('#rad-ergebnis').innerText()).trim();
        assert.ok(['Apfel', 'Birne'].includes(erster), 'Ergebnis muss aus der Liste stammen: ' + erster);
        assert.equal((await page.inputValue('#rad-text')).trim(), erster === 'Apfel' ? 'Birne' : 'Apfel');
        await page.click('#rad-zuruecksetzen');
        assert.deepEqual((await page.inputValue('#rad-text')).split('\n').sort(), ['Apfel', 'Birne']);

        // Mit Zurücklegen: viele Ziehungen, beide Einträge müssen vorkommen.
        await page.uncheck('#rad-entfernen');
        const gesehen = new Set();
        for (let i = 0; i < 30 && gesehen.size < 2; i++) {
            await page.click('#rad-drehen');
            gesehen.add((await page.locator('#rad-ergebnis').innerText()).trim());
        }
        assert.equal(gesehen.size, 2, 'Beide Einträge müssen gezogen werden können.');
        assert.ok(await page.locator('#rad-historie li').count() <= 10, 'Verlauf höchstens 10 Einträge.');

        assert.deepEqual(fehler, [], 'Keine JavaScript-Fehler erwartet.');
        console.log('Glücksrad: alle Prüfungen bestanden');
    } catch (e) {
        console.error(e);
        if (fehler.length) console.error(fehler.join('\n'));
        process.exitCode = 1;
    } finally {
        await browser.close();
    }
})();
