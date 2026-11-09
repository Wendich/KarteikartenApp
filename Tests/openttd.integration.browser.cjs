const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const path = require('node:path');
const { promisify } = require('node:util');
const execFile = promisify(require('node:child_process').execFile);

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const artifacts = process.env.TEST_ARTIFACTS;
    assert.ok(artifacts, 'TEST_ARTIFACTS muss ein separates Testverzeichnis sein.');
    await fs.mkdir(artifacts, { recursive: true });
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext({ acceptDownloads: true, viewport: { width: 1440, height: 1100 } });
    try {
        const page = await context.newPage();
        page.setDefaultTimeout(60000);
        page.on('dialog', dialog => dialog.accept());
        const errors = [];
        const external = [];
        page.on('pageerror', error => errors.push(error.message));
        page.on('request', request => {
            if (request.frame() !== page.mainFrame()
                && new URL(request.url()).origin !== new URL(base).origin) external.push(request.url());
        });
        await page.goto(base + '/spiele/openttd');
        const frame = page.frameLocator('iframe');
        await frame.locator('#start').click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        let child = page.frames().find(item => item.url().endsWith('/spiele/openttd/spiel.html'));
        await child.waitForFunction(() => document.title === 'OpenTTD 15.3');
        const saveRoot = '/home/web_user/.openttd/save/';

        async function command(text) {
            await frame.locator('#canvas').click({ position: { x: 4, y: 4 } });
            await page.keyboard.press('Escape');
            await page.waitForTimeout(100);
            await page.keyboard.press('Backquote');
            await page.waitForTimeout(500);
            await page.keyboard.type(text, { delay: 50 });
            await page.keyboard.press('Enter');
            await child.evaluate(() => new Promise(resolve =>
                requestAnimationFrame(() => requestAnimationFrame(resolve))));
        }
        async function waitForSave(name) {
            try {
                await child.waitForFunction(path => window.Module.FS.analyzePath(path).exists, saveRoot + name);
            } catch (error) {
                await frame.locator('#canvas').screenshot({ path: path.join(artifacts, 'failure.png') });
                throw error;
            }
        }

        // newgame schließt die Konsole; die weiteren Befehle öffnen sie jeweils erneut.
        await command('newgame 1234567');
        await command('save blueprint-original');
        await waitForSave('blueprint-original.sav');
        await frame.locator('#refresh').click();
        await frame.locator('#saves').selectOption('blueprint-original.sav');
        const downloadPromise = page.waitForEvent('download');
        await frame.locator('#export').click();
        const download = await downloadPromise;
        const originalPath = path.join(artifacts, 'browser-export.sav');
        await download.saveAs(originalPath);
        const original = await fs.readFile(originalPath);
        assert.ok(original.length > 1000, 'Ein echter Spielstand muss vorhanden sein.');
        assert.equal(original.subarray(0, 4).toString('ascii'), 'OTTX');

        await frame.locator('#import').setInputFiles({
            name: 'pc-import.sav', mimeType: 'application/octet-stream', buffer: original
        });
        await frame.locator('#status').filter({ hasText: 'lokal importiert' }).waitFor();
        await page.reload();
        await frame.locator('#start').click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        child = page.frames().find(item => item.url().endsWith('/spiele/openttd/spiel.html'));
        await child.waitForFunction(() => document.title === 'OpenTTD 15.3');
        assert.equal(await frame.locator('#saves option[value="pc-import.sav"]').count(), 1);
        assert.deepEqual(await child.evaluate(path => [...window.Module.FS.readFile(path)], saveRoot + 'pc-import.sav'), [...original]);
        await command('load pc-import.sav');
        await command('save blueprint-loaded');
        await waitForSave('blueprint-loaded.sav');
        await frame.locator('#refresh').click();
        await frame.locator('#saves').selectOption('blueprint-loaded.sav');
        const loadedPromise = page.waitForEvent('download');
        await frame.locator('#export').click();
        const loaded = await loadedPromise;
        const loadedPath = path.join(artifacts, 'browser-reloaded.sav');
        await loaded.saveAs(loadedPath);
        await frame.locator('#canvas').screenshot({ path: path.join(artifacts, 'openttd-game.png') });
        assert.deepEqual(errors, []);
        assert.deepEqual(external, []);
        console.log('OK: Echte Welt erzeugt, über UI exportiert/importiert, bytegleich nach Reload wiedergefunden, nativ im WASM geladen und erneut gespeichert.');

        if (process.env.OPENTTD_NATIVE) {
            for (const filename of [originalPath, loadedPath]) {
                const { stdout, stderr } = await execFile(process.env.OPENTTD_NATIVE,
                    ['-q', filename, '-x', '-X', '-c', path.join(artifacts, 'native.cfg')],
                    { timeout: 20000, env: { ...process.env, HOME: artifacts } });
                assert.doesNotMatch(stdout + stderr, /Failed to load|Error loading|invalid savegame/i);
                console.log(`OK: Native OpenTTD-Prüfung ${path.basename(filename)}:\n${stdout}${stderr}`);
            }
        } else {
            console.log('SKIP: Native PC-Prüfung; OPENTTD_NATIVE wurde nicht gesetzt.');
        }
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
