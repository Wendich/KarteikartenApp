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
        // Nur noch drei Werkzeuge, jedes mit eigenem Reiter; kein Werkzeuge-Menü und kein Info-Reiter links.
        await laden('/werkzeuge');
        const kopf = p.locator('header');
        assert.equal(await kopf.getByRole('button', { name: /Werkzeuge/ }).count() + await kopf.getByRole('link', { name: /🧰 Werkzeuge/ }).count(), 0, 'Werkzeuge-Menü muss weg sein.');
        assert.equal(await kopf.locator('.navbar-nav').getByRole('link', { name: /Info/ }).count(), 0, 'Info & Wiki darf nicht mehr links stehen.');
        const slugs = await p.locator('main a[href^="/werkzeuge/"]').evaluateAll(a => [...new Set(a.map(x => x.getAttribute('href')))]);
        assert.deepEqual(slugs.sort(), ['/werkzeuge/gluecksrad', '/werkzeuge/lernplan', '/werkzeuge/qr', '/werkzeuge/rechner']);
        for (const weg of ['passwort', 'pomodoro', 'subnetz', 'datum'])
            assert.equal((await p.goto(base + '/werkzeuge/' + weg)).status(), 404, weg + ' muss gelöscht sein.');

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
        console.log('OK: Nur Taschenrechner, QR-Code und Glücksrad, jeweils als eigener Reiter ohne JS-Fehler.');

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
