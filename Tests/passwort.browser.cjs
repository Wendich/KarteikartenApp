// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
// Prüft das Werkzeug „Passwort-Generator“.
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5311';
    const istFirefox = process.env.TEST_BROWSER === 'firefox';
    const browser = istFirefox
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const kontext = await browser.newContext({ viewport: { width: 1280, height: 900 } });
    if (!istFirefox) await kontext.grantPermissions(['clipboard-read', 'clipboard-write'], { origin: base });
    const fehler = [];
    try {
        const page = await kontext.newPage();
        page.on('pageerror', e => fehler.push('pageerror: ' + e.message));
        page.on('console', m => { if (m.type() === 'error') fehler.push('console: ' + m.text()); });

        assert.equal((await page.goto(base + '/werkzeuge')).status(), 200);
        assert.equal(await page.getByRole('link', { name: /Passwort-Generator/ }).count(), 1,
            'Der Passwort-Generator muss in der Werkzeuge-Übersicht stehen.');
        assert.equal((await page.goto(base + '/werkzeuge/passwort')).status(), 200);
        await page.locator('#pw-ausgabe').waitFor();

        const pw = () => page.inputValue('#pw-ausgabe');
        const setzen = async (id, an) => { if (an) await page.check(id); else await page.uncheck(id); };

        // Beim Öffnen: sofort ein Passwort mit Vorgabelänge 16.
        assert.equal((await pw()).length, 16);

        // Längen 8 und 64 exakt, 3 und 100 werden begrenzt.
        for (const [eingabe, erwartet] of [['8', 8], ['64', 64], ['3', 8], ['100', 64], ['', 16]]) {
            await page.fill('#pw-laenge', eingabe);
            await page.dispatchEvent('#pw-laenge', 'change');
            assert.equal((await pw()).length, erwartet, `Länge ${eingabe || '(leer)'}`);
            assert.equal(await page.inputValue('#pw-laenge'), String(erwartet));
        }

        // Alle Gruppen: jede kommt in jedem Passwort vor (auch bei Länge 8).
        await page.fill('#pw-laenge', '8');
        await page.dispatchEvent('#pw-laenge', 'change');
        for (let i = 0; i < 50; i++) {
            await page.click('#pw-neu');
            const p = await pw();
            assert.equal(p.length, 8);
            assert.match(p, /[A-Z]/); assert.match(p, /[a-z]/); assert.match(p, /[0-9]/); assert.match(p, /[^A-Za-z0-9]/);
        }

        // Nur Ziffern und Großbuchstaben: keine abgewählten Gruppen.
        await setzen('#pw-klein', false); await setzen('#pw-sonder', false);
        for (let i = 0; i < 50; i++) {
            await page.click('#pw-neu');
            const p = await pw();
            assert.match(p, /^[A-Z0-9]{8}$/, p);
            assert.match(p, /[A-Z]/); assert.match(p, /[0-9]/);
        }

        // Verwechselbare Zeichen weglassen: nie 0 O l 1 I.
        await setzen('#pw-klein', true); await setzen('#pw-sonder', true); await setzen('#pw-eindeutig', true);
        await page.fill('#pw-laenge', '64');
        await page.dispatchEvent('#pw-laenge', 'change');
        for (let i = 0; i < 50; i++) {
            await page.click('#pw-neu');
            assert.doesNotMatch(await pw(), /[0Ol1I]/);
        }
        await setzen('#pw-eindeutig', false);

        // Stärke: nur Kleinbuchstaben, Länge 16 → 16 · log2(26) ≈ 75 Bit.
        await setzen('#pw-gross', false); await setzen('#pw-ziffern', false); await setzen('#pw-sonder', false);
        await page.fill('#pw-laenge', '16');
        await page.dispatchEvent('#pw-laenge', 'change');
        assert.match(await pw(), /^[a-z]{16}$/);
        assert.match(await page.locator('#pw-staerke').innerText(), /\b75 Bit\b/);

        // Keine Gruppe: Hinweis, kein Passwort, Kopieren gesperrt.
        await setzen('#pw-klein', false);
        assert.equal(await pw(), '');
        assert.match(await page.locator('#pw-hinweis').innerText(), /mindestens eine Zeichengruppe/);
        assert.ok(await page.locator('#pw-kopieren').isDisabled());

        // Regler stellt die Länge ein.
        await setzen('#pw-klein', true);
        await page.locator('#pw-regler').fill('20');
        assert.equal((await pw()).length, 20);
        assert.equal(await page.inputValue('#pw-laenge'), '20');

        // Kopieren (Zwischenablage nur in Chromium prüfbar).
        await page.click('#pw-kopieren');
        if (!istFirefox) {
            await page.locator('#pw-meldung', { hasText: 'Kopiert' }).waitFor({ timeout: 5000 });
            assert.equal(await page.evaluate(() => navigator.clipboard.readText()), await pw());
        }

        assert.deepEqual(fehler, [], 'Keine JavaScript-Fehler erwartet.');
        console.log('Passwort-Generator: alle Prüfungen bestanden');
    } catch (e) {
        console.error(e);
        if (fehler.length) console.error(fehler.join('\n'));
        process.exitCode = 1;
    } finally {
        await browser.close();
    }
})();
