const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5109';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
    try {
        await context.addInitScript(() => {
            window.testAudioContexts = [];
            const NativeAudioContext = window.AudioContext;
            window.AudioContext = new Proxy(NativeAudioContext, {
                construct(target, args) {
                    const instance = Reflect.construct(target, args);
                    window.testAudioContexts.push(instance);
                    return instance;
                }
            });
        });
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
        await child.waitForFunction(() => window.testAudioContexts.length > 0);
        await frame.locator('#sound').click();
        await frame.locator('#audio-status').filter({ hasText: 'Soundeffekte eingeschaltet' }).waitFor();
        await child.waitForFunction(() => window.testAudioContexts.some(instance => instance.state === 'running'));
        assert.equal(await frame.locator('#sound').getAttribute('aria-pressed'), 'true');
        await frame.locator('#fullscreen').click();
        await child.waitForFunction(() => document.fullscreenElement?.id === 'spielansicht');
        assert.equal(await frame.locator('#sound').isVisible(), true);
        await frame.locator('#sound').click();
        await frame.locator('#audio-status').filter({ hasText: 'Ton ausgeschaltet' }).waitFor();
        assert.equal(await frame.locator('#sound').getAttribute('aria-pressed'), 'false');
        await frame.locator('#sound').click();
        await frame.locator('#audio-status').filter({ hasText: 'Soundeffekte eingeschaltet' }).waitFor();
        await child.waitForFunction(() => window.testAudioContexts.some(instance => instance.state === 'running'));
        await frame.locator('#fullscreen').click();
        await child.waitForFunction(() => document.fullscreenElement === null);
        assert.deepEqual(errors, []);
        console.log('OK: Echte SDL-Audioausgabe wird per Nutzerklick freigegeben, läuft im Vollbild weiter und lässt sich dort stumm- und wieder einschalten.');
    } finally {
        await context.close();
        await browser.close();
    }
})().catch(error => { console.error(error); process.exitCode = 1; });
