// Wetterseite: Reiter „Wetter“ direkt unter den Nachrichten (der frühere Reiter „Heute“ ist
// darin aufgegangen), Datum mit Kalenderwoche, Stundendiagramm, Tabelle, Regenradar und Sonnenzeiten.
// Die Wetterdaten kommen von außen (DWD über Bright Sky). Fehlt das Internet, prüft der Test
// nur, dass die Seite sauber einen Hinweis zeigt statt zu zerbrechen.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5113';
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const kontext = await browser.newContext({
        viewport: { width: 1440, height: 1000 }, locale: 'de-DE', timezoneId: 'Europe/Berlin',
        geolocation: { latitude: 53.5503, longitude: 9.9920 }, permissions: ['geolocation']
    });
    const p = await kontext.newPage();
    const fehler = [];
    p.on('pageerror', e => fehler.push(e.message));

    try {
        // Der Reiter steht an der verabredeten Stelle: „Wetter“ unmittelbar unter den Nachrichten.
        assert.equal((await p.goto(base + '/')).status(), 200);
        const reiter = (await p.locator('header .navbar-nav .nav-tab').allInnerTexts()).map(t => t.trim());
        assert.ok(!reiter.some(r => r.includes('Heute')), 'Der Reiter „Heute“ ist im Wetter aufgegangen: ' + reiter.join('|'));
        const iWetter = reiter.indexOf('🌦️ Wetter'), iNachrichten = reiter.indexOf('📰 Nachrichten');
        assert.ok(iWetter >= 0 && iWetter === iNachrichten + 1, 'Wetter muss direkt unter den Nachrichten stehen: ' + reiter.join('|'));
        await p.locator('#nav-wetter').click();
        await p.waitForURL(/\/wetter/);
        const aktiv = (await p.locator('header .nav-tab.active').allInnerTexts()).map(t => t.trim());
        assert.deepEqual(aktiv, ['🌦️ Wetter']);

        // Wetterbericht für feste Koordinaten.
        assert.equal((await p.goto(base + '/wetter?breite=48.1374&laenge=11.5755')).status(), 200);
        await p.waitForFunction(() => {
            const j = document.getElementById('w-jetzt'), f = document.getElementById('w-fehler');
            return (j && !j.textContent.includes('werden geholt')) || (f && !f.classList.contains('d-none'));
        }, null, { timeout: 30000 });

        const abrufGelungen = await p.locator('#w-diagramm svg').count() > 0;
        if (!abrufGelungen) {
            assert.equal(await p.locator('#w-fehler:not(.d-none)').count(), 1, 'Ohne Daten muss ein Hinweis stehen.');
            console.log('HINWEIS: Keine Wetterdaten erreichbar – nur der Ausfall-Hinweis wurde geprüft.');
        } else {
            // Diagramm: Temperaturlinie, Achsen, mindestens sieben wählbare Tage.
            assert.equal(await p.locator('#w-diagramm svg polyline.wetter-linie').count(), 1, 'Temperaturlinie fehlt.');
            assert.ok(await p.locator('#w-tagwahl button').count() >= 7, 'Weniger als sieben Tage zur Auswahl.');
            assert.match(await p.locator('#w-jetzt').innerText(), /°C/);
            assert.match(await p.locator('#w-station').innerText(), /MOSMIX/);

            // Die Tabelle zeigt dieselben Stunden wie das Diagramm.
            const zeilen = await p.locator('#w-tabelle tbody tr').count();
            assert.ok(zeilen >= 20 && zeilen <= 25, 'Stundentabelle hat ' + zeilen + ' Zeilen.');

            // Ein anderer Tag lässt sich wählen und zeichnet neu.
            const ersteZusammenfassung = await p.locator('#w-diagramm p').innerText();
            await p.locator('#w-tagwahl button').nth(3).click();
            await p.waitForTimeout(200);
            assert.notEqual(await p.locator('#w-diagramm p').innerText(), ersteZusammenfassung, 'Tagwechsel ändert nichts.');
            assert.equal(await p.locator('#w-tagwahl button.btn-primary').count(), 1);

            // Fadenkreuz und Hinweisfeld beim Überfahren.
            await p.locator('#w-diagramm svg rect[fill="transparent"]').nth(10).hover();
            await p.waitForTimeout(150);
            assert.match(await p.locator('.wetter-hinweis').innerText(), /Uhr/);

            // Tagesliste, Trend und Sonne sind gefüllt; Datum und Kalenderwoche stehen im Kopf
            // (das kam vom früheren Reiter „Heute“).
            assert.ok(await p.locator('#w-tage > div').count() >= 7, 'Tagesliste zu kurz.');
            assert.match(await p.locator('#w-sonne').innerText(), /Taglänge/);
            assert.match(await p.locator('#w-sonne').innerText(), /Sonnenaufgang|Polarnacht|Mitternachtssonne/);
            assert.match(await p.locator('#w-datum').innerText(), /KW \d+/);
            assert.match(await p.locator('#w-radar').innerText(), /Niederschlag|Radar|Kein/);
            // Wichtiges zuerst: Warnungen und „jetzt“ stehen über Tagesliste und Stundendiagramm.
            const oben = await p.locator('#w-jetzt').boundingBox();
            const liste = await p.locator('#w-tage').boundingBox();
            const diagramm = await p.locator('#w-diagramm').boundingBox();
            assert.ok(oben.y < liste.y && liste.y < diagramm.y, 'Reihenfolge: jetzt, nächste Tage, Stundendiagramm.');
            await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/wetter.png', fullPage: false });
            console.log('OK: Wetterbericht mit Stundendiagramm, Tabelle, Tagesliste, Radar und Sonne.');
        }

        // Alte Lesezeichen auf /heute landen samt Ort im Wetterreiter.
        assert.equal((await p.goto(base + '/heute?breite=48.1374&laenge=11.5755')).status(), 200);
        assert.match(new URL(p.url()).pathname, /^\/wetter$/i, 'Von /heute muss es auf /wetter weitergehen.');
        assert.equal(await p.locator('#w-breite').inputValue(), '48.1374', 'Der Ort aus der alten Adresse fehlt.');

        // Ungültige Koordinaten: Hinweis statt Absturz.
        await p.goto(base + '/wetter?breite=999&laenge=999');
        await p.waitForSelector('#w-fehler:not(.d-none)', { timeout: 15000 });

        // Die Schnittstelle weist Unsinn ab.
        assert.equal((await p.request.get(base + '/wetter/daten?breite=999&laenge=0')).status(), 400);

        assert.deepEqual(fehler, []);
        console.log('OK: Weiterleitung von /heute, Fehlerbehandlung und Schnittstelle.');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
