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
        await p.goto(base + '/');

        if (!echt) {
            assert.equal(await p.getByRole('link', { name: /KI-Karteikarten/ }).count(), 0,
                'Ohne eigenes Modell darf der Reiter nicht erscheinen.');
            assert.equal((await p.goto(base + '/kartenki')).status(), 200);
            assert.match(await p.locator('.alert-warning').innerText(), /nicht freigeschaltet/);
            assert.equal(await p.locator('#kk-chat').count(), 0);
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
        const vorlage = await p.locator('#Eingabe').inputValue();
        for (const teil of ['Anzahl', 'Vorderseite', 'Rückseite', 'Themengebiet'])
            assert(vorlage.includes(teil), 'Vorlage ohne ' + teil);

        await p.locator('#Eingabe').fill('Anzahl Karteikarten: 8\nVorderseite (Sprache): Deutsch\nRückseite (Sprache): Englisch\nThemengebiet: Obst');
        await p.locator('#kk-senden').click();
        await p.locator('#kk-speichern').waitFor({ state: 'visible', timeout: 600000 });
        const zeilen = await p.locator('table tbody tr').count();
        assert(zeilen >= 6 && zeilen <= 8, 'Unerwartete Kartenzahl: ' + zeilen);
        console.log(`OK: Qwen hat ${zeilen} Karteikarten erstellt.`);

        // Nachbessern im Chat.
        await p.locator('#Eingabe').fill('Füge noch 2 Karten hinzu.');
        await p.locator('#kk-senden').click();
        await p.waitForFunction(n => document.querySelectorAll('table tbody tr').length > n
            && document.querySelectorAll('#kk-verlauf .bg-primary').length === 2, zeilen, { timeout: 600000 });
        const danach = await p.locator('table tbody tr').count();
        const vorne = (await p.locator('table tbody tr td:nth-child(2)').allInnerTexts()).map(t => t.trim());
        console.log(`OK: Nachbessern im Chat ergibt ${danach} Karteikarten.`);

        const name = 'KI-Obst ' + kennung;
        await p.locator('#StapelName').fill(name);
        await p.getByRole('button', { name: /Stapel ansehen/ }).click();
        await p.waitForURL(/\/stapel\/detail\/\d+$/i);
        assert.match(await p.locator('h1').first().innerText(), new RegExp(name));
        const body = await p.locator('body').innerText();
        for (const v of vorne)
            assert(body.includes(v), 'Karte fehlt auf der Stapel-Seite: ' + v);
        assert.deepEqual(fehler, []);
        console.log(`OK: Stapel „${name}“ mit ${vorne.length} Karteikarten gespeichert und angezeigt.`);
    } finally {
        await gast.close();
        await konto.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
