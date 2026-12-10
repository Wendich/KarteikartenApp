// Reiter „openDAW“: eigene Rahmenseite unter /daw mit der selbst gehosteten Anwendung.
//
// Wichtig ist vor allem die Cross-Origin-Isolation: ohne die drei Kopfzeilen gibt der Browser
// SharedArrayBuffer nicht frei und die Audio-Engine startet nicht. Das prüft dieser Test direkt.
// Ist openDAW auf dem Rechner noch nicht gebaut, wird nur der Hinweis geprüft.
// Dazu die Handbücher unter /manuals: openDAW verweist in sich fest auf diesen Pfad.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

async function kontoSeite(seite, adresse) {
    for (let i = 0; i < 7; i++) {
        const antwort = await seite.goto(adresse);
        if (!antwort || antwort.status() !== 429) return antwort;
        await new Promise(r => setTimeout(r, 60000));
    }
    throw new Error('Ratenlimit endet nicht: ' + adresse);
}

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5113';
    const browser = await chromium.launch({
        executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true
    });
    const kontext = await browser.newContext({ viewport: { width: 1440, height: 1000 }, locale: 'de-DE' });
    const p = await kontext.newPage();
    const fehler = [];
    p.on('pageerror', e => fehler.push(e.message));
    const kennung = crypto.randomBytes(6).toString('hex');

    try {
        // Ohne Anmeldung kommt niemand an die DAW.
        await p.goto(base + '/daw');
        assert.match(new URL(p.url()).pathname, /\/konto\/login/i, 'openDAW muss Anmeldung verlangen.');
        const direkt = await p.request.get(base + '/daw/app/index.html', { maxRedirects: 0 });
        assert.ok(direkt.status() === 302 || direkt.status() === 404,
            'Auch die Dateien dürfen ohne Anmeldung nicht herausgehen (Status ' + direkt.status() + ').');

        // Die Handbücher liegen unter /manuals. Ob sie gebaut sind, verrät die Schrift: sie ist
        // das Einzige, was ohne Anmeldung herausgeht (openDAW holt sie mit credentials: "omit").
        const schrift = await p.request.fetch(base + '/manuals/fonts/rubik-400.woff2', { method: 'HEAD' });
        const handbuchDa = schrift.status() === 200;
        if (handbuchDa) {
            const ohneAnmeldung = await p.request.get(base + '/manuals/', { maxRedirects: 0 });
            assert.equal(ohneAnmeldung.status(), 302,
                'Die Handbücher dürfen ohne Anmeldung nicht herausgehen.');
        } else {
            console.log('HINWEIS: Die Handbücher sind auf diesem Rechner nicht gebaut.');
        }

        const passwort = crypto.randomBytes(24).toString('hex');
        await kontoSeite(p, base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('daw-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');

        // Der Reiter steht direkt über „Musik erzeugen“ und damit über der Rhythmus-Separierung.
        await p.goto(base + '/');
        const reiter = (await p.locator('header .navbar-nav .nav-tab').allInnerTexts()).map(t => t.trim());
        const iDaw = reiter.findIndex(t => t.includes('openDAW'));
        const iMusik = reiter.findIndex(t => t.includes('Musik erzeugen'));
        const iUmbau = reiter.findIndex(t => t.includes('Lied umbauen'));
        const iStem = reiter.findIndex(t => t.includes('Rhythmus-Separierung'));
        assert.ok(iDaw >= 0 && iMusik === iDaw + 1 && iUmbau === iMusik + 1 && iStem === iUmbau + 1,
            'Die Musikwerkstatt muss in dieser Reihenfolge stehen – openDAW, Musik erzeugen, '
            + 'Lied umbauen, Rhythmus-Separierung: ' + reiter.join('|'));
        assert.equal(await p.locator('#nav-daw').getAttribute('target'), '_blank',
            'openDAW soll in einem eigenen Fenster aufgehen.');

        // Die Rahmenseite: Kopfzeilen, Leiste, Quelltext-Angebot (AGPL).
        const antwort = await p.goto(base + '/daw');
        assert.equal(antwort.status(), 200);
        const kopf = antwort.headers();
        assert.equal(kopf['cross-origin-opener-policy'], 'same-origin');
        assert.equal(kopf['cross-origin-embedder-policy'], 'require-corp');
        assert.equal(kopf['cross-origin-resource-policy'], 'cross-origin');
        assert.match(await p.locator('.daw-leiste').innerText(), /Quelltext/,
            'Das Quelltext-Angebot der AGPL fehlt.');
        assert.match(await p.locator('.daw-leiste').innerText(), /Rhythmus-Separierung/);
        if (handbuchDa) {
            const verweis = p.locator('.daw-leiste a[href="/manuals/"]');
            assert.equal(await verweis.count(), 1, 'Der Verweis auf das Handbuch fehlt in der Leiste.');
            assert.equal(await verweis.getAttribute('target'), 'manuals',
                'Das Handbuch soll dasselbe Fenster benutzen wie openDAW selbst.');
        }

        // Ohne die Kopfzeilen wäre das false – dann liefe openDAW nicht.
        assert.equal(await p.evaluate(() => window.crossOriginIsolated), true,
            'Die Seite ist nicht cross-origin-isoliert.');

        // Die Handbücher: angemeldet erreichbar, unter genau dem Pfad, auf den openDAW verweist.
        if (handbuchDa) {
            const start = await p.request.get(base + '/manuals/');
            assert.equal(start.status(), 200, 'Die Startseite der Handbücher fehlt.');
            assert.match(await start.text(), /openDAW/, 'Die Startseite der Handbücher ist leer.');
            assert.doesNotMatch(start.headers()['content-security-policy'] || '', /jsdelivr/,
                'Die Handbücher brauchen keine fremde Quelle in der Sicherheitsrichtlinie.');

            // Adressen ohne Endung: auf der Platte liegt latency.html.
            for (const pfad of ['/manuals/latency', '/manuals/devices/audio/delay']) {
                const seite = await p.request.get(base + pfad);
                assert.equal(seite.status(), 200, 'Handbuchseite fehlt: ' + pfad);
                assert.match(await seite.text(), /<main|<script/, 'Handbuchseite ist leer: ' + pfad);
            }
            // Beim Weiterklicken lädt die Anwendung das Markdown selbst nach.
            const markdown = await p.request.get(base + '/manuals/latency.md');
            assert.equal(markdown.status(), 200, 'Das Markdown der Handbuchseite fehlt.');
            assert.match(markdown.headers()['content-type'] || '', /markdown/,
                'Das Markdown kommt mit falschem Inhaltstyp.');
            assert.equal((await p.request.get(base + '/manuals/gibt-es-nicht')).status(), 404,
                'Eine unbekannte Handbuchseite muss 404 sein.');

            // Im Browser: die Seite muss ihren Text zeigen (nicht „Page not found“), und ein
            // Klick darin darf nicht nach /daw/app/manuals/… führen – dieselbe Umrechnung der
            // Routen gilt für die Anwendung, nicht für die Handbücher.
            const hb = await kontext.newPage();
            const hbFehler = [];
            hb.on('pageerror', e => hbFehler.push(e.message));
            await hb.goto(base + '/manuals/latency');
            await hb.waitForTimeout(3000);
            const text = await hb.evaluate(() => document.body.innerText || '');
            assert.ok(!/Page not found/i.test(text), 'Das Handbuch zeigt „Page not found“.');
            assert.match(text, /latency/i, 'Der Text der Handbuchseite fehlt.');
            const ziel = await hb.locator('a[href^="/manuals/"]').first().getAttribute('href');
            assert.ok(ziel && ziel.startsWith('/manuals/'),
                'Die Verweise im Handbuch zeigen nicht auf /manuals/: ' + ziel);
            await hb.locator('a[href^="/manuals/"]').first().click();
            await hb.waitForTimeout(2000);
            assert.ok(new URL(hb.url()).pathname.startsWith('/manuals/'),
                'Ein Klick im Handbuch führt heraus: ' + hb.url());
            const schriften = await hb.evaluate(() =>
                Array.from(document.fonts).filter(f => f.status === 'loaded').length);
            assert.ok(schriften >= 1, 'Die Schrift des Handbuchs lädt nicht.');
            assert.deepEqual(hbFehler, [], 'Das Handbuch meldet Fehler.');
            await hb.close();
        }

        const gebaut = await p.locator('iframe.daw-rahmen').count() === 1;
        if (!gebaut) {
            assert.match(await p.locator('.daw-hinweis').innerText(), /noch nicht eingerichtet/);
            console.log('HINWEIS: openDAW ist auf diesem Rechner nicht gebaut – nur der Hinweis wurde geprüft.');
            assert.deepEqual(fehler, []);
            return;
        }

        // Die Anwendung selbst: Dateien kommen mit denselben Kopfzeilen und laufen an.
        const seite = await p.request.get(base + '/daw/app/');
        assert.equal(seite.status(), 200);
        assert.equal(seite.headers()['cross-origin-embedder-policy'], 'require-corp');
        assert.match(await seite.text(), /<script|<div/, 'Die Anwendung liefert keine Seite aus.');

        // Unbekannte Unterpfade beantwortet index.html (sonst 404 bei Direktaufrufen).
        const tief = await p.request.get(base + '/daw/app/irgendein/unterpfad');
        assert.equal(tief.status(), 200, 'Der SPA-Rückfall fehlt.');

        // Das Modell liegt auf dem eigenen Server (sonst holt openDAW es von außen).
        const modell = await p.request.fetch(base + '/daw/app/models/htdemucs/v4/model.onnx', { method: 'HEAD' });
        assert.equal(modell.status(), 200, 'Das Stem-Modell wird nicht selbst ausgeliefert.');

        // build-info.json muss unter dem Auslieferungspfad liegen: fehlt sie, bricht
        // openDAW beim Start ab und zeigt nur eine leere Seite.
        const bauinfo = await p.request.get(base + '/daw/app/build-info.json');
        assert.equal(bauinfo.status(), 200, 'build-info.json fehlt – openDAW startet dann nicht.');

        // Der Plugin-Katalog („Cloud“ im WebCLAP-Gerät) kommt vom eigenen Server.
        const katalog = await p.request.get(base + '/daw/app/wclaps/index.json');
        assert.equal(katalog.status(), 200, 'Der Plugin-Katalog fehlt.');
        const inhalt = await katalog.json();
        const plugins = (inhalt.folders || []).flatMap(o => o.wclaps || []);
        assert.ok(plugins.length >= 12, 'Es sind weniger als zwölf Plugins im Katalog: ' + plugins.length);
        for (const name of ['Basics', 'ZL Inflator', 'Prism', 'Six Sines', 'Pro54', 'OB-Xf',
            'Odin2', 'Surge XT', 'coopiano']) {
            assert.ok(plugins.some(w => w.name === name), 'Plugin fehlt im Katalog: ' + name);
        }
        assert.ok(plugins.every(w => String(w.url || '').startsWith('/daw/app/wclaps/')),
            'Ein Plugin zeigt noch auf einen fremden Server.');
        assert.ok(plugins.every(w => w.license), 'Bei einem Plugin fehlt die Lizenzangabe.');

        // Und ein Plugin-Paket lässt sich wirklich laden (eigene Endung, eigener MIME-Typ).
        const eines = plugins.find(w => w.name === 'Basics');
        const paket = await p.request.fetch(base + '/daw/app/wclaps/' + eines.uuid + '.wclap',
            { method: 'HEAD' });
        assert.equal(paket.status(), 200, 'Das Plugin-Paket wird nicht ausgeliefert.');
        assert.ok(Number(paket.headers()['content-length']) > 10000,
            'Das Plugin-Paket ist zu klein.');

        // Klangbibliothek vom eigenen Server: Soundfonts (ohne Dateiendung!) und Presets.
        const sfKatalog = await p.request.get(base + '/daw/app/soundfonts/index.json');
        assert.equal(sfKatalog.status(), 200, 'Der Soundfont-Katalog fehlt.');
        const sfs = ((await sfKatalog.json()).folders || []).flatMap(o => o.soundfonts || []);
        assert.ok(sfs.length >= 7, 'Zu wenige Soundfonts: ' + sfs.length);
        const sfDatei = await p.request.fetch(base + '/daw/app/soundfonts/' + sfs[0].uuid,
            { method: 'HEAD' });
        assert.equal(sfDatei.status(), 200, 'Soundfonts ohne Endung werden nicht ausgeliefert.');
        assert.ok(Number(sfDatei.headers()['content-length']) > 100000,
            'Die Soundfont-Datei ist zu klein – vermutlich antwortet der SPA-Rückfall.');

        const prKatalog = await p.request.get(base + '/daw/app/community/presets/index.json');
        assert.equal(prKatalog.status(), 200, 'Der Preset-Katalog fehlt.');
        const presets = (await prKatalog.json()).presets || [];
        assert.ok(presets.length >= 90, 'Zu wenige Presets: ' + presets.length);
        const prDatei = await p.request.fetch(base + '/daw/app/community/presets/' + presets[0].url,
            { method: 'HEAD' });
        assert.equal(prDatei.status(), 200, 'Die Preset-Datei fehlt.');

        // Leere Kataloge statt Fehlermeldungen, wo wir nichts spiegeln dürfen.
        for (const pfad of ['/daw/app/samples/index.json',
            '/daw/app/community/scripts/index.json', '/daw/app/community/wclaps/index.json']) {
            assert.equal((await p.request.get(base + pfad)).status(), 200,
                'Leerer Katalog fehlt: ' + pfad);
        }

        // Die Anwendung muss ihre Arbeitsfläche zeigen, nicht ihre eigene 404-Seite:
        // openDAWs Router vergleicht seine Routen mit location.pathname (bei uns /daw/app/…).
        const rahmen = p.frames().find(f => f.url().includes('/daw/app'));
        assert.ok(rahmen, 'Der openDAW-Rahmen fehlt.');
        await p.waitForTimeout(12000);
        const sichtbar = await rahmen.evaluate(() => document.body.innerText || '');
        assert.ok(!/^\s*404/m.test(sichtbar) && !sichtbar.includes('\n404\n'),
            'openDAW zeigt seine 404-Seite – der Router kennt den Auslieferungspfad nicht.');
        assert.match(sichtbar, /BPM/, 'Die Transportleiste von openDAW fehlt.');
        const schriften = await rahmen.evaluate(() =>
            Array.from(document.fonts).filter(f => f.status === 'loaded').length);
        assert.ok(schriften >= 3, 'Die Schriften laden nicht (holt openDAW ohne Anmeldedaten).');

        // Das Quellpaket der AGPL lässt sich wirklich herunterladen.
        const quelle = await p.request.fetch(base + '/daw?handler=Quelltext', { method: 'HEAD' });
        assert.equal(quelle.status(), 200, 'Das Quellpaket fehlt.');

        await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/opendaw.png', fullPage: false });
        console.log('OK: openDAW isoliert ausgeliefert, Modelle, Plugins, Handbücher und Quelltext'
            + ' vom eigenen Server.');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
