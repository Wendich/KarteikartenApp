const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    try {
        const page = await context.newPage();
        page.setDefaultTimeout(45000);
        page.on('dialog', dialog => dialog.accept());
        const errors = [];
        page.on('pageerror', error => errors.push(error.message));
        await page.goto(base + '/spiele/openttd');
        const frame = page.frameLocator('#openttd-frame');
        await frame.locator('#start').click();
        await frame.locator('#status').filter({ hasText: 'Spiel bereit' }).waitFor();
        const child = page.frames().find(item => item.url().endsWith('/spiele/openttd/spiel.html'));
        const aligned = () => {
            const canvas = document.getElementById('canvas');
            const rect = canvas.getBoundingClientRect();
            return Math.abs(canvas.width - rect.width) <= 1 && Math.abs(canvas.height - rect.height) <= 1
                && canvas.width > 1000 && canvas.height > 320;
        };
        await child.waitForFunction(aligned);
        const original = await child.evaluate(() => ({
            width: document.getElementById('canvas').width, height: document.getElementById('canvas').height
        }));
        await frame.locator('#fullscreen').click();
        await child.waitForFunction(() => document.fullscreenElement?.id === 'spielansicht');
        await child.waitForFunction(aligned);
        const full = await child.evaluate(() => {
            const stage = document.getElementById('spielansicht').getBoundingClientRect();
            const canvas = document.getElementById('canvas');
            const controls = document.querySelector('.spiel-steuerung').getBoundingClientRect();
            return {
                stageWidth: stage.width, stageHeight: stage.height, viewportWidth: innerWidth, viewportHeight: innerHeight,
                width: canvas.width, height: canvas.height, controlsHeight: controls.height
            };
        });
        assert.ok(Math.abs(full.stageWidth - full.viewportWidth) <= 1);
        assert.ok(Math.abs(full.stageHeight - full.viewportHeight) <= 1);
        assert.ok(Math.abs(full.height + full.controlsHeight - full.viewportHeight) <= 2);
        assert.ok(full.height > original.height, `Canvas muss tatsächlich wachsen: ${JSON.stringify({ original, full })}`);
        assert.equal(await frame.locator('#fullscreen').innerText(), 'Vollbild verlassen');
        await frame.locator('#fullscreen').click();
        await child.waitForFunction(() => document.fullscreenElement === null);
        await child.waitForFunction(aligned);
        await child.waitForFunction(height => document.getElementById('canvas').height === height, original.height);
        assert.equal(await frame.locator('#fullscreen').innerText(), 'Vollbild');
        await page.setViewportSize({ width: 1100, height: 900 });
        await child.waitForFunction(() => {
            const canvas = document.getElementById('canvas');
            return canvas.width < 1100 && Math.abs(canvas.width - canvas.getBoundingClientRect().width) <= 1;
        });
        assert.deepEqual(errors, []);
        console.log('OK: Echtes SDL-Spielfeld folgt der Browsergröße, Vollbild füllt den Bildschirm mit passender Renderauflösung, Verlassen stellt Größe wieder her.');
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
