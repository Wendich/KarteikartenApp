// Design-Knopf: dunkel, hell und 10 Hintergrundfarben durchklicken; Schrift muss überall gut lesbar sein.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5113';
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const p = await (await browser.newContext({ viewport: { width: 1440, height: 1000 } })).newPage();
    const fehler = [];
    p.on('pageerror', e => fehler.push(e.message));
    try {
        let r = await p.goto(base + '/');
        if (r.status() === 429) { await new Promise(s => setTimeout(s, 61000)); await p.goto(base + '/'); }

        // Kontrast nach WCAG; Hintergrund = erste nicht durchsichtige Fläche nach oben, Überlagerungen eingerechnet.
        const messen = () => p.evaluate(() => {
            const rgba = t => { const m = t.match(/[\d.]+/g).map(Number); return [m[0], m[1], m[2], m.length > 3 ? m[3] : 1]; };
            const lum = ([r, g, b]) => [r, g, b].map(v => { v /= 255; return v <= 0.03928 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); })
                .reduce((s, v, i) => s + v * [0.2126, 0.7152, 0.0722][i], 0);
            const hintergrund = el => {
                const schichten = [];
                for (let e = el; e; e = e.parentElement) {
                    const c = rgba(getComputedStyle(e).backgroundColor);
                    if (c[3] > 0) { schichten.push(c); if (c[3] >= 1) break; }
                }
                let farbe = [255, 255, 255];
                for (const [r, g, b, a] of schichten.reverse()) farbe = [r * a + farbe[0] * (1 - a), g * a + farbe[1] * (1 - a), b * a + farbe[2] * (1 - a)];
                return farbe;
            };
            const kontrastVon = el => {
                const a = lum(rgba(getComputedStyle(el).color)), b = lum(hintergrund(el));
                return +((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)).toFixed(2);
            };
            // Schlechtester Wert aller sichtbaren Umriss-Knöpfe direkt auf der Farbfläche (nicht in Karten).
            const knoepfe = [...document.querySelectorAll('main .btn[class*="btn-outline-"]:not(:disabled)')]
                .filter(b => b.offsetParent && !b.closest('.card, .alert, .modal'));
            const knopfMin = knoepfe.length ? Math.min(...knoepfe.map(kontrastVon)) : null;
            const minVon = sel => { const els = [...document.querySelectorAll(sel)].filter(e => e.offsetParent && e.textContent.trim());
                return els.length ? Math.min(...els.map(kontrastVon)) : null; };
            const kontrast = sel => {
                const el = document.querySelector(sel);
                if (!el) return null;
                const a = lum(rgba(getComputedStyle(el).color)), b = lum(hintergrund(el));
                return +((Math.max(a, b) + 0.05) / (Math.min(a, b) + 0.05)).toFixed(2);
            };
            return {
                design: document.getElementById('theme-toggle').getAttribute('data-design'),
                h1: kontrast('main h1'), text: kontrast('main p'), nav: minVon('header .nav-tab'),
                fuss: minVon('.footer a'), kopfKnopf: minVon('header .btn'),
                knopf: knopfMin, knopfAnzahl: knoepfe.length,
            };
        });

        const gesehen = [];
        for (let i = 0; i < 11; i++) {
            const m = await messen();
            gesehen.push(m.design);
            // Alle Designs (auch Dunkel) streng: Leiste, Kopfknöpfe und Umriss-Knöpfe eingeschlossen.
                for (const [teil, wert] of Object.entries(m))
                    if (typeof wert === 'number' && teil !== 'knopfAnzahl') assert(wert >= 4.5, `Design ${m.design}: ${teil} hat nur Kontrast ${wert}:1`);
            console.log(`  ${m.design.padEnd(7)} Überschrift ${m.h1}  Text ${m.text}  Leiste ${m.nav}  Kopfknöpfe ${m.kopfKnopf}  Knöpfe ${m.knopf} (${m.knopfAnzahl})  Fußzeile ${m.fuss}`);
            if (['476fcc', '00d5ff'].includes(m.design))
                await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + `/farbe-${m.design}.png` });
            await p.locator('#theme-toggle').click();
            // Maus weg und Übergangsanimation abwarten, sonst misst der Test Zwischenfarben.
            await p.mouse.move(700, 900);
            await p.evaluate(() => document.activeElement && document.activeElement.blur());
            await p.waitForTimeout(300);
        }
        // Standard ist Blau, einen hellen (weißen) Modus gibt es nicht mehr.
        assert.deepEqual(gesehen, ['476fcc', '27329b', 'dark', '7b2e2c', 'ac2020', 'bd8c61', 'a77f00', '123a12', '008793', '00d5ff', '1483cd']);
        assert.equal(await p.locator('#theme-toggle').getAttribute('data-design'), '476fcc', 'Nach der letzten Farbe wieder Blau.');
        console.log('OK: 11 Designs durchgeklickt (Start Blau, kein Hell), überall Kontrast ≥ 4,5:1.');

        // Auswahl bleibt nach dem Neuladen erhalten.
        for (let i = 0; i < 3; i++) await p.locator('#theme-toggle').click();
        await p.reload();
        assert.equal(await p.locator('#theme-toggle').getAttribute('data-design'), '7b2e2c');
        assert.equal(await p.evaluate(() => getComputedStyle(document.body).backgroundColor), 'rgb(123, 46, 44)');
        console.log('OK: Farbe bleibt nach dem Neuladen erhalten.');
        assert.deepEqual(fehler, []);
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
