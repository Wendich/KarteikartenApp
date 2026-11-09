const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');

const fixture = `
(() => {
    const root = '/home/web_user/.openttd/save';
    const stored = localStorage.getItem('openttd-test-files');
    const files = new Map(stored ? JSON.parse(stored) : [[root + '/autosave/test.sav', [79, 84, 84, 88, 1, 2, 3, 4]]]);
    window.testSyncError = false;
    window.testSyncActive = 0;
    window.testMaxSync = 0;
    window.testAudioError = false;
    window.testAudioEnabled = false;
    window.Module.openttdSetAudioEnabled = async enabled => {
        if (window.testAudioError) throw new Error('Audioausgabe ist gesperrt.');
        window.testAudioEnabled = enabled;
    };
    window.Module.FS = {
        files,
        mkdirTree() {},
        readdir(path) {
            return ['.', '..', ...new Set([...files.keys()].filter(name => name.startsWith(path + '/'))
                .map(name => name.slice(path.length + 1).split('/')[0]))];
        },
        stat(path) {
            if (files.has(path)) return { mode: 1, size: files.get(path).length };
            if ([...files.keys()].some(name => name.startsWith(path + '/'))) return { mode: 2, size: 0 };
            throw new Error('Datei fehlt');
        },
        isDir: mode => mode === 2,
        isFile: mode => mode === 1,
        analyzePath: path => ({ exists: files.has(path) }),
        readFile: path => new Uint8Array(files.get(path)),
        writeFile: (path, bytes) => files.set(path, [...bytes]),
        syncfs(populate, callback) {
            window.testSyncActive++;
            window.testMaxSync = Math.max(window.testMaxSync, window.testSyncActive);
            setTimeout(() => {
                window.testSyncActive--;
                if (window.testSyncError) callback(new Error('Simulierter Speicherfehler'));
                else {
                    localStorage.setItem('openttd-test-files', JSON.stringify([...files]));
                    callback(null);
                }
            }, 10);
        }
    };
    window.Module.onRuntimeInitialized();
})();
`;

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext({ acceptDownloads: true });
    try {
        await context.route('**/spiele/openttd/engine/buildinfo.txt', route =>
            route.fulfill({ contentType: 'text/plain', body: 'OpenTTD-UI-Testversion' }));
        await context.route(/\/spiele\/openttd\/engine\/openttd\.js(?:\?.*)?$/, route =>
            route.fulfill({ contentType: 'text/javascript', body: fixture }));
        const page = await context.newPage();
        const messages = [];
        page.on('console', message => {
            if (message.type() === 'error') messages.push(message.text());
        });
        page.on('dialog', dialog => dialog.accept());
        const engineRequests = [];
        page.on('request', request => {
            if (request.url().includes('/engine/')) engineRequests.push(request.url());
        });
        const response = await page.goto(base + '/spiele');
        assert.equal(response.status(), 200);
        await page.getByRole('button', { name: 'Anleitung' }).first().click();
        await page.locator('#anleitung-openttd').getByText('OpenTTD-Wiki: Tutorial').waitFor();
        await page.locator('#anleitung-openttd').getByRole('button', { name: 'Schließen', exact: true }).last().click();
        await page.getByRole('link', { name: 'OpenTTD', exact: false }).first().click();
        await page.waitForURL('**/spiele/openttd');
        const frame = page.frameLocator('iframe');
        await frame.getByRole('button', { name: 'Spiel starten', exact: true }).waitFor();
        assert.equal(engineRequests.length, 0, 'Engine darf nicht vor dem Klick heruntergeladen werden');
        assert.equal(await frame.locator('#import').isDisabled(), true);
        await frame.locator('#start').click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        assert.equal(engineRequests.length, 2);
        assert.equal(await frame.locator('#saves option').count(), 1);
        let child = page.frames().find(item => item.url().endsWith('/spiele/openttd/spiel.html'));
        const childResponse = await context.request.get(base + '/spiele/openttd/spiel.html');
        const csp = childResponse.headers()['content-security-policy'];
        assert.match(csp, /'wasm-unsafe-eval'/);
        assert.doesNotMatch(csp, /'unsafe-eval'/);
        assert.equal(childResponse.headers()['x-frame-options'], 'SAMEORIGIN');
        const outerResponse = await context.request.get(base + '/spiele/openttd');
        assert.match(outerResponse.headers()['content-security-policy'], /frame-src 'self' blob:/);
        const rootResponse = await context.request.get(base + '/');
        assert.doesNotMatch(rootResponse.headers()['content-security-policy'], /wasm-unsafe-eval/);
        assert.equal(rootResponse.headers()['x-frame-options'], 'DENY');
        console.log('OK: Gastzugriff, Katalog/Anleitung, Lazy-Start und nur lokal gelockerte WASM-CSP.');

        const downloadPromise = page.waitForEvent('download');
        await frame.locator('#export').click();
        const download = await downloadPromise.catch(async error => {
            console.error({ status: await frame.locator('#status').innerText(), messages });
            throw error;
        });
        const bytes = await fs.readFile(await download.path());
        assert.deepEqual([...bytes], [79, 84, 84, 88, 1, 2, 3, 4]);
        assert.equal(download.suggestedFilename(), 'test.sav');
        const uploads = [];
        page.on('request', request => {
            if (request.method() === 'POST') uploads.push(request.url());
        });
        const imported = { name: 'mein-spiel.sav', mimeType: 'application/octet-stream', buffer: bytes };
        await frame.locator('#import').setInputFiles(imported);
        await frame.locator('#status').filter({ hasText: 'lokal importiert' }).waitFor();
        await frame.locator('#import').setInputFiles(imported);
        await frame.locator('#status').filter({ hasText: 'mein-spiel-1.sav' }).waitFor();
        assert.equal(await frame.locator('#saves option').count(), 3);
        assert.deepEqual(uploads, []);
        await page.reload();
        await frame.locator('#start').click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        child = page.frames().find(item => item.url().endsWith('/spiele/openttd/spiel.html'));
        assert.equal(await frame.locator('#saves option').count(), 3);
        console.log('OK: Export ist bytegenau, Import überschreibt nicht, kein Server-Upload und Reload-Persistenz.');

        for (const invalid of [
            { name: 'leer.sav', buffer: Buffer.alloc(0), message: 'nicht leere .sav-Datei' },
            { name: 'kein-spiel.txt', buffer: bytes, message: 'nicht leere .sav-Datei' },
            { name: 'fremd.sav', buffer: Buffer.from('not-a-savegame'), message: 'keinen unterstützten' },
            { name: 'alt.sav', buffer: Buffer.from('OTTD12345678'), message: 'LZO-Spielstände werden nicht unterstützt' }
        ]) {
            await frame.locator('#import').setInputFiles({
                name: invalid.name, buffer: invalid.buffer, mimeType: 'application/octet-stream'
            });
            await frame.locator('#status').filter({ hasText: invalid.message }).waitFor();
            assert.equal(await frame.locator('#saves option').count(), 3);
        }
        // Prüft die echte Größenabfrage ohne eine 128-MiB-Testdatei allozieren zu müssen.
        async function sizeBoundary(size) {
            await child.evaluate(size => {
                const file = new File([new Uint8Array([79, 84, 84, 88, 1, 2, 3, 4])], 'grenze.sav');
                Object.defineProperty(file, 'size', { value: size });
                const input = document.getElementById('import');
                Object.defineProperty(input, 'files', { configurable: true, value: [file] });
                input.dispatchEvent(new Event('change'));
            }, size);
        }
        await sizeBoundary(128 * 1024 * 1024 + 1);
        await frame.locator('#status').filter({ hasText: 'nicht leere .sav-Datei' }).waitFor();
        assert.equal(await frame.locator('#saves option').count(), 3);
        await sizeBoundary(128 * 1024 * 1024);
        await frame.locator('#status').filter({ hasText: 'lokal importiert' }).waitFor();
        assert.equal(await frame.locator('#saves option').count(), 4);
        await child.evaluate(() => { delete document.getElementById('import').files; });
        console.log('OK: Leere/falsche Dateien abgelehnt, 128-MiB-Grenze exakt geprüft.');

        await frame.locator('#sound').click();
        assert.equal(await frame.locator('#sound').getAttribute('aria-pressed'), 'true');
        assert.equal(await child.evaluate(() => window.testAudioEnabled), true);
        assert.equal(await frame.locator('#sound').innerText(), 'Stummschalten');
        await frame.locator('#sound').click();
        assert.equal(await child.evaluate(() => window.testAudioEnabled), false);
        assert.equal(await frame.locator('#sound').getAttribute('aria-pressed'), 'false');
        await child.evaluate(() => { window.testAudioError = true; });
        await frame.locator('#sound').click();
        await frame.locator('#audio-status').filter({ hasText: 'Audioausgabe ist gesperrt' }).waitFor();
        assert.equal(await frame.locator('#audio-status').getAttribute('data-error'), 'true');
        assert.equal(await frame.locator('#sound').getAttribute('aria-pressed'), 'false');
        assert.equal(await frame.locator('#sound').isEnabled(), true);
        console.log('OK: Ton ein/aus über expliziten Klick, blockierte Audioausgabe meldet Fehler statt falschen Erfolg.');

        await child.evaluate(() => {
            document.getElementById('spielansicht').requestFullscreen = () =>
                Promise.reject(new Error('Vollbild ist gesperrt'));
        });
        await frame.locator('#fullscreen').click();
        await frame.locator('#status').filter({ hasText: 'Vollbild ist nicht verfügbar' }).waitFor();
        assert.equal(await frame.locator('#status').getAttribute('data-error'), 'true');
        assert.equal(await frame.locator('#export').isEnabled(), true);
        console.log('OK: Vom Browser abgelehntes Vollbild wird sichtbar gemeldet, ohne das laufende Spiel oder den Export zu sperren.');

        const other = await context.newPage();
        await other.goto(base + '/spiele/openttd/spiel.html');
        await other.locator('#start').click();
        await other.locator('#status').filter({ hasText: 'anderen Tab' }).waitFor();
        assert.equal(await other.locator('#start').isEnabled(), true);
        await other.close();

        await child.evaluate(async () => {
            await Promise.all(Array.from({ length: 5 }, () =>
                new Promise(resolve => window.Module.FS.syncfs(false, resolve))));
        });
        assert.equal(await child.evaluate(() => window.testMaxSync), 1);
        await child.evaluate(() => { window.testSyncError = true; });
        await frame.locator('#import').setInputFiles({
            name: 'nicht-gesichert.sav', mimeType: 'application/octet-stream', buffer: bytes
        });
        await frame.locator('#status').filter({ hasText: 'nur vorläufig' }).waitFor();
        assert.equal(await frame.locator('#status').getAttribute('data-error'), 'true');
        assert.equal(await frame.locator('#export').isEnabled(), true);
        console.log('OK: Zweiter Tab gesperrt, IDBFS synchronisiert seriell, Speicherfehler explizit mit Exportmöglichkeit.');
        await page.close();

        const failedContext = await browser.newContext();
        try {
            await failedContext.route('**/engine/buildinfo.txt', route =>
                route.fulfill({ contentType: 'text/plain', body: 'OpenTTD-UI-Testversion' }));
            await failedContext.route(/\/engine\/openttd\.js(?:\?.*)?$/, route => route.abort());
            const failed = await failedContext.newPage();
            await failed.goto(base + '/spiele/openttd/spiel.html');
            await failed.locator('#start').click();
            await failed.locator('#status').filter({ hasText: 'nicht geladen' }).waitFor();
            assert.equal(await failed.locator('#import').isDisabled(), true);
            assert.equal(await failed.locator('#export').isDisabled(), true);
        } finally {
            await failedContext.close();
        }
        console.log('OK: Fehlende Spieldateien erzeugen eine sichtbare Fehlermeldung statt falscher Spielbereitschaft.');
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
