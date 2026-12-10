// Reiter „Rhythmus-Separierung“: Lied hochladen, auf dem Server trennen lassen, Spuren abholen.
//
// Die Trennung braucht audio-separator und ffmpeg auf dem Rechner. Fehlt das, prüft der Test
// nur, dass die Seite das sauber sagt statt zu zerbrechen (wie bei den Wetterdaten).
// Der echte Durchlauf nimmt ein selbst erzeugtes Stück von wenigen Sekunden.
//
// Geprüft wird außerdem der Verlauf links (Datum und Uhrzeit), die Warteschlange darunter
// (mehrere Lieder auf einmal aufgeben, Reihenfolge, Herausnehmen) und dass der Ton wirklich
// aufhört: ein aus der Seite entferntes <audio> spielt im Browser sonst weiter.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

// Ein kurzes Stück als WAV (44,1 kHz, 16 Bit, stereo) – Bass, Ton und etwas Rauschen.
function wavErzeugen(sekunden) {
    const rate = 44100, kanaele = 2, bits = 16;
    const bloecke = rate * sekunden;
    const daten = Buffer.alloc(bloecke * kanaele * 2);
    for (let i = 0; i < bloecke; i++) {
        const t = i / rate;
        const wert = 0.3 * Math.sin(2 * Math.PI * 80 * t)
            + 0.2 * Math.sin(2 * Math.PI * 440 * t)
            + 0.1 * Math.sin(2 * Math.PI * 660 * t);
        const ganz = Math.max(-1, Math.min(1, wert)) * 32000;
        daten.writeInt16LE(ganz, i * 4);
        daten.writeInt16LE(ganz, i * 4 + 2);
    }
    const kopf = Buffer.alloc(44);
    kopf.write('RIFF', 0);
    kopf.writeUInt32LE(36 + daten.length, 4);
    kopf.write('WAVE', 8);
    kopf.write('fmt ', 12);
    kopf.writeUInt32LE(16, 16);
    kopf.writeUInt16LE(1, 20);
    kopf.writeUInt16LE(kanaele, 22);
    kopf.writeUInt32LE(rate, 24);
    kopf.writeUInt32LE(rate * kanaele * bits / 8, 28);
    kopf.writeUInt16LE(kanaele * bits / 8, 32);
    kopf.writeUInt16LE(bits, 34);
    kopf.write('data', 36);
    kopf.writeUInt32LE(daten.length, 40);
    return Buffer.concat([kopf, daten]);
}

// Kontoseiten teilen sich die Login-Grenze (10 Anfragen / 5 Minuten pro IP). Dieser Test läuft
// als letzter im Prüflauf, deshalb ist die Grenze oft schon ausgeschöpft: dann warten.
async function kontoSeite(seite, adresse) {
    for (let i = 0; i < 7; i++) {
        const antwort = await seite.goto(adresse);
        if (!antwort || antwort.status() !== 429) return;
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
        // Ohne Anmeldung gibt es die Seite nicht.
        await p.goto(base + '/stemtrennung');
        assert.match(new URL(p.url()).pathname, /\/konto\/login/i, 'Die Trennung darf nur angemeldet erreichbar sein.');

        const passwort = crypto.randomBytes(24).toString('hex');
        await kontoSeite(p, base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('stems-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');

        await p.goto(base + '/stemtrennung');
        assert.equal(await p.locator('#stem-formular').count(), 1, 'Das Formular fehlt.');
        assert.equal(await p.locator('#stem-modell option').count(), 5, 'Es sollen fünf Modelle wählbar sein.');
        assert.equal(await p.locator('#stem-format option').count(), 3, 'Drei Ausgabeformate.');
        assert.match(await p.locator('#stem-spuren').innerText(), /Gesang/);
        assert.equal(await p.locator('#stem-verlauf').count(), 1, 'Die Spalte „Verlauf“ fehlt.');

        const bereit = await p.locator('#stem-arbeitsflaeche').getAttribute('data-verfuegbar');
        if (bereit !== 'ja') {
            assert.equal(await p.locator('#stem-nicht-da').count(), 1,
                'Ohne eingerichtete Trennung muss ein Hinweis stehen.');
            assert.ok(await p.locator('#stem-start').isDisabled(), 'Ohne Einrichtung darf man nicht starten können.');
            console.log('HINWEIS: audio-separator/ffmpeg nicht eingerichtet – nur der Hinweis wurde geprüft.');
            assert.deepEqual(fehler, []);
            return;
        }

        // Eine Textdatei mit Audio-Endung wird am Inhalt erkannt und abgelehnt.
        await p.locator('#stem-datei').setInputFiles({
            name: 'kein-lied.mp3', mimeType: 'audio/mpeg', buffer: Buffer.from('Das ist nur Text, kein Lied.')
        });
        await p.locator('#stem-start').click();
        await p.waitForSelector('#stem-fehler:not(.d-none)', { timeout: 30000 });
        assert.match(await p.locator('#stem-fehler').innerText(), /keine Audiodatei|nicht angenommen/i);

        // Ein echtes (kurzes) Stück läuft durch: Fortschritt, dann zwei Spuren.
        await p.locator('#stem-modell').selectOption('roformer');
        await p.locator('#stem-format').selectOption('mp3');
        await p.locator('#stem-datei').setInputFiles({
            name: 'Testlied ' + kennung + '.wav', mimeType: 'audio/wav', buffer: wavErzeugen(4)
        });
        await p.locator('#stem-start').click();

        await p.waitForSelector('#stem-arbeit:not(.d-none)', { timeout: 15000 });
        await p.waitForFunction(() => {
            const s = document.getElementById('stem-schritt');
            return s && !/hochgeladen/i.test(s.textContent);
        }, null, { timeout: 60000 });

        await p.waitForSelector('#stem-ergebnis:not(.d-none)', { timeout: 15 * 60 * 1000 });
        const spuren = await p.locator('#stem-spur' + 'liste .stem-spur').count();
        assert.equal(spuren, 2, 'BS-Roformer liefert Gesang und Instrumental: ' + spuren);
        assert.match(await p.locator('#stem-spurliste').innerText(), /Gesang/);
        assert.match(await p.locator('#stem-spurliste').innerText(), /Instrumental/);

        // Die fertige Spur lässt sich holen – und nur vom eigenen Konto.
        const adresse = await p.locator('#stem-spurliste a').first().getAttribute('href');
        const geholt = await p.request.get(new URL(adresse, base).toString());
        assert.equal(geholt.status(), 200, 'Die Spur ließ sich nicht herunterladen.');
        assert.ok((await geholt.body()).length > 1000, 'Die geholte Spur ist verdächtig klein.');

        const fremd = await browser.newContext();
        const fremdSeite = await fremd.newPage();
        const fremdAntwort = await fremdSeite.request.get(new URL(adresse, base).toString());
        assert.ok(fremdAntwort.status() === 404 || fremdAntwort.status() === 302 || fremdAntwort.url().includes('login'),
            'Fremde dürfen die Spur nicht bekommen (Status ' + fremdAntwort.status() + ').');

        // Verlauf links: ein Eintrag mit Datum, Uhrzeit und Liedname – und er steht wirklich
        // links neben der Einspeisung.
        await p.waitForSelector('#stem-verlauf .stem-eintrag', { timeout: 20000 });
        const eintrag = p.locator('#stem-verlauf .stem-eintrag').first();
        // Der fertige Eintrag am Namen festgehalten: die Warteschlangen-Prüfung weiter unten
        // legt weitere Einträge oben drauf, danach wäre .first() ein abgebrochenes Lied.
        const fertigEintrag = p.locator('#stem-verlauf .stem-eintrag')
            .filter({ hasText: 'Testlied' }).first();
        const eintragText = await eintrag.innerText();
        assert.match(eintragText, /\d{2}\.\d{2}\.\d{4}/, 'Im Verlauf fehlt das Datum: ' + eintragText);
        assert.match(eintragText, /\d{2}:\d{2}/, 'Im Verlauf fehlt die Uhrzeit: ' + eintragText);
        assert.match(eintragText, /Testlied/, 'Im Verlauf fehlt der Name des Liedes: ' + eintragText);
        assert.match(eintragText, /Spuren/, 'Im Verlauf fehlt die Zahl der Spuren: ' + eintragText);

        const kastenVerlauf = await p.locator('#stem-verlauf').boundingBox();
        const kastenEinspeisung = await p.locator('#stem-formular').boundingBox();
        assert.ok(kastenVerlauf.x + kastenVerlauf.width <= kastenEinspeisung.x + 1,
            'Der Verlauf muss links neben der Einspeisung stehen.');

        // Warteschlange: zwei Lieder auf einmal aufgeben. Gerechnet wird eines nach dem
        // anderen, beide müssen aber sofort unter dem Verlauf stehen - mit Platznummer und
        // einem Knopf zum Herausnehmen. Gewartet wird hier nicht aufs Rechnen: geprüft wird
        // die Schlange selbst, danach werden beide wieder herausgenommen.
        await p.locator('#stem-modell').selectOption('roformer');
        await p.locator('#stem-datei').setInputFiles([
            { name: 'Schlange A ' + kennung + '.wav', mimeType: 'audio/wav', buffer: wavErzeugen(2) },
            { name: 'Schlange B ' + kennung + '.wav', mimeType: 'audio/wav', buffer: wavErzeugen(2) }
        ]);
        await p.locator('#stem-start').click();

        await p.waitForSelector('#stem-schlange-karte:not(.d-none)', { timeout: 60000 });
        await p.waitForFunction(() => document.querySelectorAll('#stem-schlange li').length === 2,
            null, { timeout: 60000 });

        const schlangeText = await p.locator('#stem-schlange').innerText();
        assert.match(schlangeText, /Schlange A/, 'Das erste Lied fehlt in der Schlange: ' + schlangeText);
        assert.match(schlangeText, /Schlange B/, 'Das zweite Lied fehlt in der Schlange: ' + schlangeText);
        assert.equal(await p.locator('#stem-schlange-zahl').innerText(), '2',
            'Die Schlange muss zwei Lieder zählen.');

        // Die Reihenfolge ist die der Auswahl: A wird zuerst gerechnet, steht also oben.
        const erstesInSchlange = await p.locator('#stem-schlange li').first().innerText();
        assert.match(erstesInSchlange, /Schlange A/,
            'Oben in der Schlange muss das Lied stehen, das als Nächstes fertig wird: ' + erstesInSchlange);

        // Sie steht unter dem Verlauf, nicht daneben.
        const kastenSchlange = await p.locator('#stem-schlange-karte').boundingBox();
        assert.ok(kastenSchlange.y >= kastenVerlauf.y + kastenVerlauf.height - 1,
            'Die Warteschlange muss unter dem Verlauf stehen.');
        assert.ok(kastenSchlange.x + kastenSchlange.width <= kastenEinspeisung.x + 1,
            'Die Warteschlange gehört in die linke Spalte.');

        // Herausnehmen: das zweite Lied wieder aus der Schlange, dann das erste.
        await p.locator('#stem-schlange li').last().locator('button.btn-outline-danger').click();
        await p.waitForFunction(() => document.querySelectorAll('#stem-schlange li').length === 1,
            null, { timeout: 20000 });
        assert.match(await p.locator('#stem-schlange').innerText(), /Schlange A/,
            'Herausgenommen wurde das falsche Lied.');

        await p.locator('#stem-schlange li').first().locator('button.btn-outline-danger').click();
        // Nicht waitForSelector('.d-none'): das wartet auf Sichtbarkeit, und genau die ist weg.
        await p.waitForFunction(
            () => document.getElementById('stem-schlange-karte').classList.contains('d-none'),
            null, { timeout: 60000 });

        // Danach steht wieder ein fertiges Ergebnis rechts, damit die Tonprüfung unten greift.
        await fertigEintrag.click();
        await p.waitForSelector('#stem-ergebnis:not(.d-none)', { timeout: 20000 });

        // Ton: es darf immer nur eine Spur laufen.
        await p.evaluate(async () => {
            const alle = document.querySelectorAll('#stem-spurliste audio');
            window.__alterAbspieler = alle[0];
            for (const ton of alle) ton.muted = true;
            await alle[0].play();
            await alle[1].play();
        });
        const gleichzeitig = await p.evaluate(() => Array.prototype.filter.call(
            document.querySelectorAll('#stem-spurliste audio'), a => !a.paused).length);
        assert.equal(gleichzeitig, 1, 'Es dürfen nicht zwei Spuren gleichzeitig laufen: ' + gleichzeitig);

        // Wird die Liste neu aufgebaut (Klick im Verlauf), muss der alte Abspieler schweigen.
        // Ein aus der Seite entferntes <audio> spielt im Browser sonst unhörbar weiter.
        await fertigEintrag.click();
        await p.waitForFunction(
            () => document.querySelector('#stem-spurliste audio') !== window.__alterAbspieler,
            null, { timeout: 15000 });
        assert.equal(await p.evaluate(() => window.__alterAbspieler.paused), true,
            'Der alte Abspieler läuft weiter, obwohl die Spurliste neu aufgebaut wurde.');
        assert.match(await p.locator('#stem-ergebniszeit').innerText(), /\d{2}:\d{2}/,
            'Im Ergebnis fehlt die Uhrzeit der Trennung.');

        // Und wenn die Seite in den Hintergrund geht, ist ebenfalls Ruhe.
        await p.evaluate(async () => {
            const ton = document.querySelector('#stem-spurliste audio');
            ton.muted = true;
            await ton.play();
        });
        assert.equal(await p.evaluate(() => Array.prototype.some.call(
            document.querySelectorAll('#stem-spurliste audio'), a => !a.paused)), true,
            'Der Abspieler ließ sich nicht starten.');
        await p.evaluate(() => {
            Object.defineProperty(document, 'hidden', { configurable: true, get: () => true });
            document.dispatchEvent(new Event('visibilitychange'));
        });
        assert.equal(await p.evaluate(() => Array.prototype.every.call(
            document.querySelectorAll('#stem-spurliste audio'), a => a.paused)), true,
            'Beim Verlassen der Seite muss der Ton aufhören.');

        await p.screenshot({ path: (process.env.TEST_ARTIFACTS || '/tmp') + '/stems.png', fullPage: false });
        assert.deepEqual(fehler, []);
        console.log('OK: Upload geprüft, Trennung gerechnet, zwei Spuren geliefert, Verlauf mit Datum'
            + ' und Uhrzeit, Warteschlange mit zwei Liedern unter dem Verlauf samt Herausnehmen,'
            + ' Ton hört auf, Zugriff nur fürs eigene Konto.');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
