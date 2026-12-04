// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

// Gäste teilen sich die Anfragegrenze pro IP (30/Minute). Alle Tests kommen von 127.0.0.1:
// Bei 429 bis zum nächsten Zeitfenster warten und die Anfrage einmal wiederholen.
async function ohneBremse(anfrage) {
    const antwort = await anfrage();
    if (antwort.status() !== 429) return antwort;
    await new Promise(resolve => setTimeout(resolve, 61000));
    return anfrage();
}

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5186';
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const owner = await browser.newContext();
    const stranger = await browser.newContext();
    try {
        const page = await owner.newPage();
        const errors = [];
        page.on('pageerror', e => errors.push(e.message));
        assert.equal((await ohneBremse(() => owner.request.get(base + '/notizen/index'))).status(), 200);
        assert.equal((await page.goto(base + '/notizen/neu')).status(), 200);
        assert.equal(await page.locator('#editor').count(), 1);
        assert.equal((await page.goto(base + '/notizen/bearbeiten')).status(), 200);
        assert.match(await page.getByRole('note').innerText(), /Browser gebunden/);
        const cookie = (await owner.cookies()).find(c => c.name === 'Notizen.Gastbesitz');
        assert(cookie && cookie.httpOnly && cookie.sameSite === 'Lax' && cookie.value.length === 64);
        assert(!(await owner.cookies()).some(c => c.name.includes('AspNetCore.Cookies')));
        await page.locator('#Notiz_Titel').fill('Browser-Gastnotiz');
        await page.locator('#editor').fill('Toolbar-Probe');
        await page.locator('#editor').evaluate(el => {
            const range = document.createRange();
            range.selectNodeContents(el);
            const selection = window.getSelection();
            selection.removeAllRanges();
            selection.addRange(range);
        });
        await page.locator('[data-cmd="bold"]').click();
        assert(await page.locator('#editor b, #editor strong').count() > 0);
        await page.locator('[data-cmd="formatBlock"][data-val="h2"]').click();
        assert.equal(await page.locator('#editor h2').count(), 1);
        await page.locator('[data-cmd="formatBlock"][data-val="p"]').click();
        await page.locator('[data-aktion="checkliste"]').click();
        assert.equal(await page.locator('#editor ul.checkliste').count(), 1);

        // Erstes Autospeichern verzögern: ein Submit darf keine zweite neue Notiz erzeugen.
        let begonnen;
        const start = new Promise(resolve => begonnen = resolve);
        await page.route('**/*handler=Autospeichern', async route => {
            const response = await route.fetch();
            begonnen();
            await new Promise(resolve => setTimeout(resolve, 750));
            await route.fulfill({ response });
        });
        await start;
        await page.locator('#speichernWeiter').click();
        await page.waitForURL(/\/notizen\/bearbeiten\/\d+$/i);
        await page.unroute('**/*handler=Autospeichern');
        const id = Number(new URL(page.url()).pathname.split('/').pop());
        assert(id > 0);
        await page.locator('#teilenLink').waitFor({ state: 'visible' }).catch(async error => {
            console.error('Editorzustand:', page.url(), (await page.locator('body').innerText()).slice(-2000), errors);
            throw error;
        });
        console.log('OK: Gasteditor, Fett/Absatz/Checkliste und Speichern während erstem Autosave.');

        // Checklisten-Click erzeugt kein input-Event, muss aber alleine autospeichern.
        const auto = page.waitForResponse(r => r.url().includes('handler=Autospeichern') && r.request().method() === 'POST');
        await page.locator('#editor ul.checkliste > li').click({ position: { x: 1, y: 5 } });
        assert.equal(await page.locator('#editor li.erledigt').count(), 1);
        assert.equal((await auto).status(), 200);
        await page.reload();
        assert.equal(await page.locator('#editor li.erledigt').count(), 1);
        await ohneBremse(() => page.goto(base + '/notizen'));
        assert.equal(await page.locator('.stretched-link-titel').count(), 1);
        await page.getByRole('link', { name: /Archiv/ }).click();
        assert.match(await page.locator('.alert-warning').filter({ hasText: 'Archiv ist leer' }).innerText(), /Archiv ist leer/);
        await ohneBremse(() => page.goto(base + '/notizen/bearbeiten/' + id));
        assert.equal((await ohneBremse(() => stranger.request.get(base + '/notizen/bearbeiten/' + id))).status(), 404);
        assert.equal((await ohneBremse(() => stranger.request.get(base + '/notizen/bearbeiten/' + id + '?handler=Exportieren'))).status(), 404);
        console.log('OK: Checklisten-Autosave, Aktiv-/Archiv-Reiter und fremde ID/Export gesperrt.');

        await page.locator('#teilenLink').click();
        assert.equal(await page.locator('#fr2').count(), 0);
        const csrf = await page.locator('form').first().locator('input[name="__RequestVerificationToken"]').inputValue();
        const ungueltig = await ohneBremse(() => owner.request.post(base + '/notizen/teilen/' + id + '?handler=Speichern', {
            form: { __RequestVerificationToken: csrf, Freigabe: '1', Beschreibung: 'Test mit manipulierter Laufzeit', AblaufTage: '91' }
        }));
        assert.match(await ungueltig.text(), /zwischen 1 und 90 Tagen/);
        assert.equal((await owner.request.post(base + '/notizen/bearbeiten/' + id + '?handler=Autospeichern', {
            form: { 'Notiz.Id': String(id), 'Notiz.Titel': 'CSRF-Angriff' }
        })).status(), 400);
        await page.locator('#Beschreibung').fill('Browser-Test mit sicherer Linkfreigabe');
        await page.locator('#fr1').check();
        await page.locator('#AblaufTage').fill('1');
        await page.getByRole('button', { name: 'Speichern', exact: true }).click();
        await page.locator('#linkFeld').waitFor();
        const link = await page.locator('#linkFeld').inputValue();
        assert.match(link, /\/notizen\/geteilt\/[a-f0-9]{64}$/);
        const viewer = await stranger.newPage();
        assert.equal((await viewer.goto(link)).status(), 200);
        assert.match(await viewer.locator('.notiz-editor').innerText(), /von Gast/);
        assert.equal(await viewer.getByRole('link', { name: '✏️ Bearbeiten', exact: true }).count(), 0);
        const downloadPromise = page.waitForEvent('download');
        await ohneBremse(() => page.goto(base + '/notizen/bearbeiten/' + id));
        await page.getByRole('link', { name: '⬇️ Als Text', exact: true }).click();
        assert.match((await downloadPromise).suggestedFilename(), /\.txt$/);
        assert.deepEqual(errors, []);
        console.log('OK: Serverseitige 90-Tage-Grenze, CSRF, Ein-Tages-Link, Nur-Lese-Ansicht und Textexport ohne JS-Fehler.');
    } finally {
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
