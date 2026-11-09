const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');

(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const base = process.env.TEST_URL || 'http://127.0.0.1:5107';
    const context = await browser.newContext({ acceptDownloads: true });
    try {
        const page = await context.newPage();
        for (const route of ['/spiele', '/spiele/uno', '/spiele/schnapsen', '/spiele/schafkopf', '/spiele/schafkopf/spiel']) {
            const response = await context.request.get(base + route);
            assert.equal(response.status(), 200, route);
            assert.equal(new URL(response.url()).pathname.includes('/konto/'), false, route);
        }
        console.log('OK: Alle bestehenden Spiele sind ohne Anmeldung erreichbar.');
        await page.goto(base);
        await page.locator('#gastkarten-status').filter({ hasText: 'Lokale Karten geladen' }).waitFor();
        assert.match(await page.getByRole('note').innerText(), /keine Serverkopie/);
        const posts = [];
        page.on('request', request => {
            if (request.method() === 'POST') posts.push(request.url());
        });
        await page.locator('#gastkarten-frage').fill('<img src=x onerror=alert(1)> Testfrage');
        await page.locator('#gastkarten-antwort').fill('Antwort 42');
        await page.getByRole('button', { name: 'Karte speichern', exact: true }).click();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        await page.reload();
        await page.locator('#gastkarten-liste h3').waitFor();
        assert.equal(await page.locator('#gastkarten-liste img').count(), 0);
        await page.getByRole('button', { name: 'Antwort zeigen', exact: true }).click();
        await page.getByText('Antwort 42', { exact: true }).waitFor({ state: 'visible' });
        await page.getByRole('button', { name: 'Bearbeiten', exact: true }).click();
        await page.locator('#gastkarten-antwort').fill('Bearbeitete Antwort');
        await page.getByRole('button', { name: 'Karte speichern', exact: true }).click();
        await page.reload();
        await page.getByRole('button', { name: 'Antwort zeigen', exact: true }).click();
        await page.getByText('Bearbeitete Antwort', { exact: true }).waitFor({ state: 'visible' });
        const downloadPromise = page.waitForEvent('download');
        await page.getByRole('button', { name: 'Sicherung herunterladen' }).click();
        const download = await downloadPromise;
        const exported = JSON.parse(await fs.readFile(await download.path(), 'utf8'));
        assert.equal(exported.length, 1);
        assert.equal(exported[0].antwort, 'Bearbeitete Antwort');
        page.on('dialog', dialog => dialog.accept());
        await page.getByRole('button', { name: 'Alle Karten löschen' }).click();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '0');
        await page.locator('#gastkarten-import').setInputFiles({
            name: 'sicherung.json', mimeType: 'application/json', buffer: Buffer.from(JSON.stringify(exported))
        });
        await page.locator('#gastkarten-liste h3').waitFor();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        await page.locator('#gastkarten-import').setInputFiles({
            name: 'ungueltig.json', mimeType: 'application/json', buffer: Buffer.from('[{"frage":"","antwort":"x"}]')
        });
        await page.locator('#gastkarten-status').filter({ hasText: 'Ungültige Sicherung' }).waitFor();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        await page.locator('#gastkarten-import').setInputFiles({
            name: 'zu-viele.json', mimeType: 'application/json',
            buffer: Buffer.from(JSON.stringify(Array.from({ length: 1001 }, () => ({ frage: 'Frage', antwort: 'Antwort' }))))
        });
        await page.locator('#gastkarten-status').filter({ hasText: 'Ungültige Sicherung' }).waitFor();
        assert.equal(await page.locator('#gastkarten-anzahl').innerText(), '1');
        assert.deepEqual(posts, []);
        console.log('OK: Gastkarten erstellen, bearbeiten, lernen, Reload, Export/Import, Loeschen, Validierung, kein HTML und keine Server-POSTs.');

        const other = await context.newPage();
        await other.goto(base);
        await other.locator('#gastkarten-liste h3').waitFor();
        await other.evaluate(() => localStorage.removeItem('blueprinthub-gastkarten-v1'));
        await page.locator('#gastkarten-status').filter({ hasText: 'anderen Tab' }).waitFor();
        assert.equal(await page.locator('#gastkarten-form button[type=submit]').isDisabled(), true);
        await other.close();
        console.log('OK: Andere Tabs koennen alte Karten nach Browserdaten-Loeschung nicht wiederherstellen.');

        const blocked = await browser.newContext();
        try {
            await blocked.addInitScript(() => {
                Storage.prototype.setItem = () => { throw new DOMException('Quota exceeded', 'QuotaExceededError'); };
            });
            const p = await blocked.newPage();
            await p.goto(base);
            await p.locator('#gastkarten-frage').fill('Nicht speichern');
            await p.locator('#gastkarten-antwort').fill('Fehler sichtbar');
            await p.getByRole('button', { name: 'Karte speichern', exact: true }).click();
            await p.locator('#gastkarten-status').filter({ hasText: 'Speichern fehlgeschlagen' }).waitFor();
            assert.equal(await p.locator('#gastkarten-anzahl').innerText(), '0');
            assert.equal(await p.locator('#gastkarten-frage').inputValue(), 'Nicht speichern');
            console.log('OK: Voller/gesperrter Speicher zeigt Fehler, ohne Erfolg vorzutaueschen oder Eingabe zu verlieren.');
        } finally {
            await blocked.close();
        }
        const corrupt = await browser.newContext();
        try {
            await corrupt.addInitScript(() => {
                localStorage.setItem('blueprinthub-gastkarten-v1', '{ungueltig');
            });
            const p = await corrupt.newPage();
            await p.goto(base);
            await p.locator('#gastkarten-status').filter({ hasText: 'konnten nicht gelesen' }).waitFor();
            await p.locator('#gastkarten-frage').fill('Neue Frage');
            await p.locator('#gastkarten-antwort').fill('Neue Antwort');
            await p.getByRole('button', { name: 'Karte speichern', exact: true }).click();
            assert.equal(await p.evaluate(() => localStorage.getItem('blueprinthub-gastkarten-v1')), '{ungueltig');
            console.log('OK: Beschaedigte Browserdaten werden nicht still ueberschrieben.');
        } finally {
            await corrupt.close();
        }
        const account = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
        try {
            const p = await account.newPage();
            await p.goto(base + '/konto/registrieren');
            const password = require('node:crypto').randomBytes(24).toString('hex');
            await p.locator('#Benutzername').fill('gasttest-' + Date.now());
            await p.locator('#Passwort').fill(password);
            await p.locator('#PasswortWiederholung').fill(password);
            await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
            await p.waitForURL('**/konto/wiederherstellungscode');
            await p.goto(base);
            assert.equal(new URL(p.url()).pathname, '/');
            await p.locator('#stapel-anlegen-form').waitFor();
            assert.equal(await p.locator('header').getByRole('link', { name: 'Meine Stapel', exact: true }).count(), 0);
            await p.getByRole('heading', { name: 'Meine Stapel', exact: false }).waitFor();
            await p.getByRole('button', { name: 'Anwenden', exact: true }).click();
            assert.equal(new URL(p.url()).searchParams.get('ansicht'), 'stapel');
            await p.locator('#stapel-anlegen-form').getByRole('link', { name: 'Abbrechen', exact: true }).click();
            assert.equal(new URL(p.url()).searchParams.get('ansicht'), 'stapel');
            console.log('OK: Angemeldete Startseite vereint Anlegen und Meine Stapel; Filter und Abbrechen bleiben erreichbar.');
        } finally {
            await account.close();
        }
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
