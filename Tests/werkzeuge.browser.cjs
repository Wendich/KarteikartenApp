// Werkzeuge: alle Seiten ohne JS-Fehler, eigene Reiter für Taschenrechner/QR-Code/Glücksrad,
// das Aufklappmenü „Werkzeuge“ ganz unten und das Werkzeug „Sonnenzeiten“.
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
        // Vier Werkzeuge; drei mit eigenem Reiter, dazu das Aufklappmenü „Werkzeuge“ ganz unten. Kein Info-Reiter links.
        await laden('/werkzeuge');
        const kopf = p.locator('header');
        assert.equal(await kopf.locator('.navbar-nav').getByRole('link', { name: /Info/ }).count(), 0, 'Info & Wiki darf nicht mehr links stehen.');
        const slugs = await p.locator('main a[href^="/werkzeuge/"]').evaluateAll(a => [...new Set(a.map(x => x.getAttribute('href')))]);
        assert.deepEqual(slugs.sort(), ['/werkzeuge/gluecksrad', '/werkzeuge/lernplan', '/werkzeuge/qr', '/werkzeuge/rechner', '/werkzeuge/sonne']);
        for (const weg of ['passwort', 'pomodoro', 'subnetz', 'datum'])
            assert.equal((await p.goto(base + '/werkzeuge/' + weg)).status(), 404, weg + ' muss gelöscht sein.');

        // Das Menü „Werkzeuge“ steht als letzter Eintrag in der Leiste und listet alle Werkzeuge.
        await laden('/');
        const reiterTexte = (await kopf.locator('.navbar-nav .nav-tab').allInnerTexts()).map(t => t.trim());
        assert.equal(reiterTexte[reiterTexte.length - 1], '🧰 Werkzeuge', 'Werkzeuge-Menü muss ganz unten stehen: ' + reiterTexte.join('|'));
        await p.locator('#nav-werkzeuge').click();
        const menueWerkzeuge = kopf.locator('#nav-werkzeuge ~ .dropdown-menu');
        await menueWerkzeuge.waitFor({ state: 'visible' });
        const werkzeugEintraege = (await menueWerkzeuge.locator('.dropdown-item').allInnerTexts()).map(t => t.trim());
        assert.deepEqual(werkzeugEintraege, ['Alle Werkzeuge', '🧮 Wissenschaftlicher Taschenrechner', '▦ QR-Code-Generator',
            '🎡 Glücksrad & Zufallszahl', '☀️ Sonnenzeiten: Aufgang, Untergang, Taglänge'], werkzeugEintraege.join('|'));
        await menueWerkzeuge.getByRole('link', { name: /Sonnenzeiten/ }).click();
        await p.waitForURL(/\/werkzeuge\/sonne$/);
        const aktivSonne = await p.locator('header .nav-tab.active').allInnerTexts();
        assert.deepEqual(aktivSonne.map(t => t.trim()), ['🧰 Werkzeuge'], 'Auf /werkzeuge/sonne darf nur das Werkzeuge-Menü aktiv sein.');
        console.log('OK: Aufklappmenü „Werkzeuge“ ganz unten mit allen vier Werkzeugen.');

        for (const [slug, reiter] of [['rechner', 'Taschenrechner'], ['qr', 'QR-Code'], ['gluecksrad', 'Glücksrad']]) {
            await laden('/');
            await p.locator('#nav-' + slug).click();
            await p.waitForURL(new RegExp('/werkzeuge/' + slug + '$'));
            const aktiv = await p.locator('header .nav-tab.active').allInnerTexts();
            assert.equal(aktiv.length, 1, slug + ': ' + aktiv.join('|'));
            assert.match(aktiv[0], new RegExp(reiter));
            await p.waitForTimeout(150);
        }
        assert.deepEqual(fehler, []);
        console.log('OK: Taschenrechner, QR-Code und Glücksrad jeweils als eigener Reiter ohne JS-Fehler.');

        // Werkzeug „Sonnenzeiten“: feste Koordinaten und ein festes Datum müssen feste Zeiten ergeben.
        // Eigener Kontext mit fester Zeitzone, Standort und Zwischenablage, damit die Uhrzeiten vergleichbar sind.
        const sonneKontext = await browser.newContext({
            viewport: { width: 1440, height: 1000 }, locale: 'de-DE', timezoneId: 'Europe/Berlin',
            geolocation: { latitude: 53.5503, longitude: 9.9920 }, permissions: ['geolocation', 'clipboard-read', 'clipboard-write']
        });
        const ps = await sonneKontext.newPage();
        const sonneFehler = [];
        ps.on('pageerror', e => sonneFehler.push(e.message));
        try {
            assert.equal((await ps.goto(base + '/werkzeuge/sonne?breite=48.02&laenge=11.58&tag=2026-12-21')).status(), 200);
            const ergebnis = await ps.locator('#sonne-ergebnis').innerText();
            assert.match(ergebnis, /Sonnenaufgang\s+08:00/, ergebnis);
            assert.match(ergebnis, /Sonnenuntergang\s+16:22/, ergebnis);
            assert.match(ergebnis, /8 h 21 min \(502 Minuten\)/, ergebnis);
            assert.match(ergebnis, /gleich \(=\), Sonnenwende/, ergebnis);      // Sonnenwende: kaum Unterschied zum Vortag
            assert.match(ergebnis, /07:24 bis 16:59/, ergebnis);                 // bürgerliche Dämmerung
            assert.match(ergebnis, /Europe\/Berlin/, ergebnis);

            // Jahresextreme: früheste Untergänge im Dezember, längster Tag im Juni.
            const extreme = await ps.locator('#sonne-extreme').innerText();
            assert.match(extreme, /Frühester Sonnenuntergang 2026\s+16:20 am \d+\. Dezember 2026/, extreme);
            assert.match(extreme, /Längster Tag 2026\s+16 h 02 min am \d+\. Juni 2026/, extreme);
            assert.match(extreme, /Kürzester Tag 2026\s+8 h 21 min am \d+\. Dezember 2026/, extreme);

            // Anleitung, Definitionen, Rechenweg, Code und Einbindung: fünf Kästen, der Code vollständig und kopierbar.
            assert.equal(await ps.locator('details.sonne-kasten').count(), 5);
            const text = el => ps.locator(el).evaluate(e => e.textContent);   // geschlossene <details> haben keinen innerText
            const python = await text('#sonne-code-python');
            assert.match(python, /def ereignisse\(tag, breite, laenge, winkel=AUFGANG\)/, 'Python-Skript fehlt.');
            assert.match(python, /--nachtmodus/);
            assert.match(await text('#sonne-code-schalter'), /nachtmodus\.sh/);
            assert.match(await text('#sonne-code-cron'), /\*\/10 \* \* \* \*/);
            await ps.locator('details.sonne-kasten').nth(3).locator('summary').click();
            await ps.locator('.sonne-kopieren').first().click();
            await ps.locator('.sonne-kopieren').first().getByText('Kopiert', { exact: false }).waitFor({ timeout: 3000 })
                .catch(async () => assert.match(await ps.locator('.sonne-kopieren').first().innerText(), /Kopiert/));
            assert.equal((await ps.evaluate(() => navigator.clipboard.readText())).includes('def ereignisse'), true, 'Zwischenablage ohne Code.');

            // „Mein Standort“ übernimmt die Koordinaten des Browsers und rechnet neu (Hamburg: 08:34 bis 16:01).
            await ps.locator('#sonne-standort').click();
            await ps.waitForFunction(() => document.getElementById('sonne-breite').value.startsWith('53.5'), null, { timeout: 5000 });
            const hamburg = await ps.locator('#sonne-ergebnis').innerText();
            assert.match(hamburg, /Sonnenaufgang\s+08:34/, hamburg);
            assert.match(hamburg, /Sonnenuntergang\s+16:01/, hamburg);

            // Koordinatenpaar aus einer Karte einfügen: eine Zahl pro Feld.
            await ps.evaluate(() => navigator.clipboard.writeText('48.137154, 11.576124'));
            await ps.locator('#sonne-breite').click();
            await ps.keyboard.press('Control+A');
            await ps.keyboard.press('Control+V');
            await ps.waitForFunction(() => document.getElementById('sonne-laenge').value.startsWith('11.57'), null, { timeout: 5000 });
            assert.equal(await ps.locator('#sonne-breite').inputValue(), '48.137154');

            // Polarnacht darf keinen Fehler und kein NaN zeigen.
            await ps.goto(base + '/werkzeuge/sonne?breite=78.22&laenge=15.65&tag=2026-12-21');
            const polar = await ps.locator('#sonne-ergebnis').innerText();
            assert.match(polar, /Polarnacht/, polar);
            assert.doesNotMatch(polar, /NaN|Invalid/, polar);
            assert.ok(await ps.locator('#sonne-fehler.d-none').count() === 1, 'Polarnacht ist kein Fehler.');

            assert.deepEqual(sonneFehler, []);
            await ps.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/sonne.png', fullPage: false });
            console.log('OK: Sonnenzeiten rechnen richtig (21.12.2026: 08:00/16:22, 8 h 21), Standort, Einfügen, Code und Polarnacht.');
        } finally {
            await sonneKontext.close();
        }

        // Gäste: Info als kleiner Knopf rechts.
        await laden('/');
        await kopf.getByRole('link', { name: 'ℹ️ Info', exact: true }).click();
        await p.waitForURL(/\/info$/i);

        // Angemeldet: Konto-Sachen und Info & Wiki im ausklappbaren Menü „Einstellungen“.
        await laden('/konto/registrieren');
        const passwort = require('node:crypto').randomBytes(24).toString('hex');
        await p.locator('#Benutzername').fill('werkzeuge-' + Date.now().toString(36));
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');
        await laden('/');
        const menue = p.locator('#einstellungen-menue');
        assert(!(await menue.isVisible()), 'Einstellungen müssen eingeklappt starten.');
        await p.locator('#einstellungen-knopf').click();
        await menue.waitFor({ state: 'visible' });
        await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/einstellungen.png', clip: { x: 0, y: 0, width: 1440, height: 420 } });
        const eintraege = (await menue.locator('.dropdown-item').allInnerTexts()).map(t => t.trim());
        assert.deepEqual(eintraege, ['🔒 Passwort ändern', '🤖 KI & API-Schlüssel', '🖥️ PC-Brücke', '🔑 Wiederherstellungscode',
            '🚪 Abmelden', '🗑️ Konto löschen', 'ℹ️ Info & Wiki']);
        await menue.getByRole('link', { name: 'ℹ️ Info & Wiki' }).click();
        await p.waitForURL(/\/info$/i);
        await p.locator('#einstellungen-knopf').click();
        await menue.getByRole('link', { name: '🔒 Passwort ändern' }).click();
        await p.waitForURL(/\/konto\/passwortaendern$/i);
        await p.locator('#einstellungen-knopf').click();
        await menue.getByRole('button', { name: '🚪 Abmelden' }).click();
        await p.waitForURL(/\/konto\/login/i);
        assert.equal(await p.locator('#einstellungen-knopf').count(), 0, 'Nach dem Abmelden kein Einstellungsmenü.');
        console.log('OK: Einstellungen ausklappbar (Passwort … Konto löschen, Info & Wiki ganz unten), Abmelden funktioniert.');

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
