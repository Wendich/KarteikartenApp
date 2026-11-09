const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const artifacts = process.env.TEST_ARTIFACTS;
    assert.ok(artifacts, 'TEST_ARTIFACTS muss ein separates Testverzeichnis sein.');
    await fs.mkdir(artifacts, { recursive: true });
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const contexts = [];
    try {
        const request = await browser.newContext();
        contexts.push(request);
        const created = await request.request.post(base + '/spiele/openttd/raeume', {
            headers: { Origin: base }, data: {}
        });
        assert.equal(created.status(), 201, await created.text());
        const room = await created.json();
        const pages = [];
        for (const nickname of ['Spieler-Eins', 'Spieler-Zwei']) {
            const context = await browser.newContext({ acceptDownloads: true, viewport: { width: 1440, height: 1100 } });
            contexts.push(context);
            const page = await context.newPage();
            page.setDefaultTimeout(60000);
            page.on('dialog', dialog => dialog.accept());
            const errors = [];
            page.on('pageerror', error => errors.push(error.message));
            await page.goto(base + '/spiele/openttd?raum=' + room.code);
            await page.locator('#openttd-name').fill(nickname);
            await page.locator('#openttd-beitreten').click();
            const frame = page.frameLocator('#openttd-frame');
            await frame.locator('#start').click();
            await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
            const child = page.frames().find(item => item.url().includes('/spiele/openttd/spiel.html'));
            await child.waitForFunction(() => document.title === 'OpenTTD 15.3');
            // Netzwerk-Handshake und gemeinsame Welt müssen vor dem Konsolenkommando laufen.
            await page.waitForTimeout(5000);
            await frame.locator('#canvas').screenshot({ path: path.join(artifacts, nickname + '-join.png') });
            pages.push({ page, frame, child, nickname, errors });
        }
        const info = await request.request.get(base + '/spiele/openttd/raeume/' + room.code);
        const state = await info.json();
        assert.ok(state.verbindungen >= 2, JSON.stringify(state));
        for (const { page, frame, child, nickname, errors } of pages) {
            await frame.locator('#canvas').click({ position: { x: 4, y: 4 } });
            await page.keyboard.press('Escape');
            await page.waitForTimeout(100);
            await page.keyboard.press('Backquote');
            await page.waitForTimeout(500);
            await page.keyboard.type('save multiplayer-' + nickname, { delay: 50 });
            await page.keyboard.press('Enter');
            try {
                await child.waitForFunction(name => window.Module.FS.analyzePath(
                    '/home/web_user/.openttd/save/multiplayer-' + name + '.sav').exists, nickname);
            } catch (error) {
                await frame.locator('#canvas').screenshot({ path: path.join(artifacts, nickname + '-failure.png') });
                throw error;
            }
            await frame.locator('#refresh').click();
            await frame.locator('#saves').selectOption('multiplayer-' + nickname + '.sav');
            const downloading = page.waitForEvent('download');
            await frame.locator('#export').click();
            const download = await downloading;
            const destination = path.join(artifacts, nickname + '.sav');
            await download.saveAs(destination);
            const bytes = await fs.readFile(destination);
            assert.equal(bytes.subarray(0, 4).toString('ascii'), 'OTTX');
            assert.ok(bytes.length > 1000);
            assert.deepEqual(errors, []);
        }
        console.log(`OK: Zwei getrennte Browserprofile sind im echten Raum ${room.code} verbunden und exportieren jeweils die gemeinsame Welt als .sav.`);
    } finally {
        await Promise.all(contexts.map(context => context.close()));
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
