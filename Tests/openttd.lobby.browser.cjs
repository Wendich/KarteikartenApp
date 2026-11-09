const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext();
    let rooms = [];
    let creates = 0;
    let available = true;
    const room = number => ({ code: String(number), name: 'OpenTTD-Tisch-' + number, verbindungen: 0, erstelltAm: new Date().toISOString() });
    try {
        await context.route(/\/spiele\/openttd\/raeume(?:\/\d{6})?$/, route => {
            const request = route.request();
            const code = new URL(request.url()).pathname.split('/').pop();
            if (request.method() === 'POST') {
                creates++;
                const created = room(123456 + rooms.length);
                rooms.push(created);
                return route.fulfill({ status: 201, json: created });
            }
            if (code === 'raeume') {
                return route.fulfill({ json: { verfuegbar: available, hinweis: 'Spielserver ist nicht eingerichtet.', maxRaeume: 3, raeume: rooms } });
            }
            const found = rooms.find(item => item.code === code);
            return found ? route.fulfill({ json: found })
                : route.fulfill({ status: 404, json: { detail: 'Dieser Raum ist abgelaufen.' } });
        });
        await context.route('**/engine/buildinfo.txt', route => route.fulfill({ contentType: 'text/plain', body: 'lobby-test' }));
        await context.route(/\/engine\/openttd\.js(?:\?.*)?$/, route => route.fulfill({
            contentType: 'text/javascript',
            body: `window.Module.FS = {syncfs: (populate, callback) => callback(null), mkdirTree() {}, readdir: () => ['.', '..'], analyzePath: () => ({exists:false}), writeFile() {}}; window.Module.onRuntimeInitialized();`
        }));
        const page = await context.newPage();
        let dismiss = false;
        let dialogs = 0;
        page.on('dialog', dialog => {
            dialogs++;
            return dismiss ? dialog.dismiss() : dialog.accept();
        });
        await page.goto(base + '/spiele/openttd');
        await page.locator('#openttd-mehrspieler').click();
        await page.locator('#openttd-lobby-status').filter({ hasText: '0 von 3' }).waitFor();
        await page.locator('#openttd-erstellen').click();
        await page.locator('#openttd-lobby-status').filter({ hasText: 'Spielernamen' }).waitFor();
        assert.equal(creates, 0);
        await page.locator('#openttd-name').fill('<script>');
        await page.locator('#openttd-erstellen').click();
        assert.equal(creates, 0);
        await page.locator('#openttd-name').fill('Bär-1');
        await page.locator('#openttd-erstellen').click();
        await page.locator('#openttd-einladung').waitFor();
        assert.equal(creates, 1);
        assert.equal(await page.locator('#openttd-link').inputValue(), base + '/spiele/openttd?raum=123456');
        const src = new URL(await page.locator('#openttd-frame').getAttribute('src'), base);
        assert.equal(src.searchParams.has('name'), false);
        assert.equal(new URLSearchParams(src.hash.slice(1)).get('name'), 'Bär-1');

        const frame = page.frameLocator('#openttd-frame');
        await frame.getByRole('button', { name: 'Raum beitreten und Spiel starten' }).click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        const child = page.frames().find(item => item.url().includes('/spiele/openttd/spiel.html'));
        const settings = await child.evaluate(() => ({
            args: window.Module.arguments,
            name: window.Module.blueprintHub.spielerName,
            url: window.Module.blueprintHub.socketUrl
        }));
        assert.deepEqual(settings.args, ['-n', '127.0.0.1:3979']);
        assert.equal(settings.name, 'Bär-1');
        assert.equal(settings.url, base.replace(/^http/, 'ws') + '/spiele/openttd/raeume/123456/socket');
        console.log('OK: Gast-Raum erstellen, Nickname validieren, Einladung ohne Namensweitergabe, sicherer fester Raum-WebSocketvertrag.');

        dismiss = true;
        await page.locator('#openttd-verlassen').click();
        assert.equal(await page.locator('#openttd-einladung').isVisible(), true);
        dismiss = false;
        await page.locator('#openttd-verlassen').click();
        await page.locator('#openttd-lobby').waitFor();
        assert.equal(dialogs, 2, 'Moduswechsel darf nicht zwei Bestätigungen pro Aktion verlangen');
        await page.locator('#openttd-code').fill('999999');
        await page.locator('#openttd-beitreten').click();
        await page.locator('#openttd-lobby-status').filter({ hasText: 'abgelaufen' }).waitFor();
        rooms = [room(123456), room(234567), room(345678)];
        await page.locator('#openttd-aktualisieren').click();
        await page.locator('#openttd-lobby-status').filter({ hasText: 'drei Räume sind belegt' }).waitFor();
        assert.equal(await page.locator('#openttd-erstellen').isDisabled(), true);
        assert.equal(await page.locator('#openttd-beitreten').isEnabled(), true);
        console.log('OK: Exportwarnung beim Verlassen abbrechbar, Raumablauf sichtbar, drei belegte Räume lassen weitere Beitritte zu.');

        available = false;
        rooms = [];
        await page.locator('#openttd-aktualisieren').click();
        await page.locator('#openttd-lobby-status').filter({ hasText: 'nicht eingerichtet' }).waitFor();
        assert.equal(await page.locator('#openttd-erstellen').isDisabled(), true);
        await page.locator('#openttd-alleine').click();
        await frame.getByRole('button', { name: 'Spiel starten', exact: true }).waitFor();
        assert.equal(await page.locator('#openttd-lobby').isVisible(), false);
        assert.equal(new URL(page.url()).searchParams.has('raum'), false);
        available = true;
        rooms = [room(123456)];
        await page.goto(base + '/spiele/openttd?raum=123456');
        await page.locator('#openttd-lobby-status').filter({ hasText: '1 von 3' }).waitFor();
        assert.equal(await page.locator('#openttd-code').inputValue(), '123456');
        await page.goto(base + '/spiele/openttd?raum=ungueltig');
        await page.locator('#openttd-lobby-status').filter({ hasText: 'keinen gültigen' }).waitFor();
        assert.equal(await page.locator('#openttd-lobby-status').getAttribute('class'), 'text-danger');
        console.log('OK: Nicht eingerichteter Mehrspieler blockiert Einzelspieler nicht; gültige und ungültige Einladungen werden klar behandelt.');
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
