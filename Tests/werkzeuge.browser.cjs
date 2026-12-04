// Werkzeuge: alle Seiten ohne JS-Fehler, eigene Reiter für Taschenrechner/QR-Code/Glücksrad, neue Werkzeuge.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5113';
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const kontext = await browser.newContext({ viewport: { width: 1440, height: 1000 }, permissions: ['clipboard-read', 'clipboard-write'] });
    const p = await kontext.newPage();
    const fehler = [];
    p.on('pageerror', e => fehler.push(e.message));
    const laden = async url => {
        let r = await p.goto(base + url);
        if (r.status() === 429) { await new Promise(s => setTimeout(s, 61000)); r = await p.goto(base + url); }
        assert.equal(r.status(), 200, url);
    };
    try {
        // Übersicht: Werkzeuge mit eigenem Reiter stehen nicht im Menü.
        await laden('/werkzeuge');
        const menue = (await p.locator('header .dropdown-menu').first().innerText());
        for (const name of ['Taschenrechner', 'QR-Code-Generator', 'Glücksrad']) assert(!menue.includes(name), 'Noch im Menü: ' + name);
        for (const name of ['Datumsrechner', 'Stoppuhr', 'Texte vergleichen', 'Gruppen einteilen']) assert(menue.includes(name), 'Fehlt im Menü: ' + name);
        const slugs = await p.locator('main a[href^="/werkzeuge/"], .container a[href^="/werkzeuge/"]').evaluateAll(a => [...new Set(a.map(x => x.getAttribute('href')))]);
        assert(slugs.length >= 20, 'Zu wenige Werkzeuge: ' + slugs.length);

        // Eigene Reiter: genau einer aktiv, „Werkzeuge“ nicht.
        for (const [slug, reiter] of [['rechner', 'Taschenrechner'], ['qr', 'QR-Code'], ['gluecksrad', 'Glücksrad']]) {
            await laden('/');
            await p.locator('#nav-' + slug).click();
            await p.waitForURL(new RegExp('/werkzeuge/' + slug + '$'));
            const aktiv = await p.locator('header .nav-tab.active').allInnerTexts();
            assert.equal(aktiv.length, 1, slug + ': ' + aktiv.join('|'));
            assert.match(aktiv[0], new RegExp(reiter));
        }
        console.log('OK: Taschenrechner, QR-Code und Glücksrad haben eigene Reiter, das Menü enthält die neuen Werkzeuge.');

        // Jedes Werkzeug lädt ohne JS-Fehler.
        for (const url of slugs) {
            await laden(url);
            await p.waitForTimeout(150);
        }
        assert.deepEqual(fehler, []);
        console.log(`OK: ${slugs.length} Werkzeuge laden ohne JS-Fehler.`);

        // Datumsrechner
        await laden('/werkzeuge/datum');
        await p.locator('#dt-von').fill('2026-12-01');
        await p.locator('#dt-bis').fill('2026-12-15');
        assert.equal(await p.locator('#dt-tage').innerText(), 'noch 14 Tage');
        assert.match(await p.locator('#dt-details').innerText(), /2 Wochen und 0 Tage · 10 Werktage/);
        await p.locator('#dt-start').fill('2026-12-04');
        await p.locator('#dt-plus').fill('1');
        await p.locator('#dt-werktage').check();
        assert.match(await p.locator('#dt-ergebnis').innerText(), /Montag, 7\. Dezember 2026/);
        console.log('OK: Datumsrechner (Tage, Werktage, Datum plus Werktage).');

        // Stoppuhr & Timer
        await laden('/werkzeuge/stoppuhr');
        await p.locator('#su-start').click();
        await p.waitForTimeout(1200);
        await p.locator('#su-runde').click();
        await p.locator('#su-start').click();
        assert.match(await p.locator('#su-anzeige').innerText(), /^00:01,\d\d$/);
        assert.equal(await p.locator('#su-runden li').count(), 1);
        await p.locator('#ti-min').fill('0');
        await p.locator('#ti-sek').fill('1');
        await p.locator('#ti-start').click();
        await p.locator('#ti-anzeige').filter({ hasText: 'Zeit ist um!' }).waitFor({ timeout: 5000 });
        console.log('OK: Stoppuhr mit Runde, Timer läuft ab.');

        // Texte vergleichen
        await laden('/werkzeuge/textvergleich');
        await p.locator('#tv-a').fill('eins\nzwei\ndrei');
        await p.locator('#tv-b').fill('eins\nZwei\ndrei\nvier');
        assert.match(await p.locator('#tv-zusammenfassung').innerText(), /2 Zeilen hinzugefügt · 🟥 1 Zeilen entfernt/);
        await p.locator('#tv-gross').check();
        assert.match(await p.locator('#tv-zusammenfassung').innerText(), /1 Zeilen hinzugefügt · 🟥 0 Zeilen entfernt/);
        console.log('OK: Texte vergleichen.');

        // Gruppen einteilen: 8 Namen in 3 Gruppen -> 3/3/2, jeder genau einmal.
        await laden('/werkzeuge/gruppen');
        await p.locator('#gr-zahl').fill('3');
        await p.locator('#gr-los').click();
        const gruppen = await p.locator('.gruppe-ergebnis').allInnerTexts();
        assert.equal(gruppen.length, 3);
        const namen = (await p.locator('.gruppe-ergebnis li').allInnerTexts()).sort();
        assert.deepEqual(namen, ['Anna', 'Ben', 'Clara', 'David', 'Emma', 'Felix', 'Greta', 'Hannes']);
        await p.locator('label[for="gr-art-groesse"]').click();
        await p.locator('#gr-zahl').fill('4');
        await p.locator('#gr-los').click();
        assert.equal(await p.locator('.gruppe-ergebnis').count(), 2);
        console.log('OK: Gruppen einteilen (Anzahl und Gruppengröße).');

        // Navigation passt auf breite Bildschirme in eine Zeile, mobil ohne Überlauf.
        await laden('/');
        const hoehe = await p.locator('header nav').evaluate(n => n.getBoundingClientRect().height);
        console.log('Navigationshöhe bei 1440 px: ' + Math.round(hoehe) + ' px');
        await p.setViewportSize({ width: 390, height: 844 });
        assert(await p.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth + 1), 'Mobil horizontaler Überlauf.');
        await p.setViewportSize({ width: 1440, height: 1000 });
        await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/werkzeuge-nav.png', clip: { x: 0, y: 0, width: 1440, height: 200 } });
        assert.deepEqual(fehler, []);
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
