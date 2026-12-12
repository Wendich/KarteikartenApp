// Reiter „Lied umbauen“: eigenes Lied hochladen, Coverversion, Abschnitt oder Stilvorlage.
//
// Was dieser Test NICHT tut: wirklich rechnen lassen. Dafür müsste das Sprachmodell von der
// Grafikkarte, und ein Prüflauf würde damit jedes Mal die laufenden Chats unterbrechen.
// Alle drei Aufgaben sind von Hand nachgewiesen (20-s-Quelle: Cover 21 s, Abschnitt 21 s;
// 120-s-Quelle: Cover 61,5 s, VRAM 14,64 GB von 16). Beim Abschnitt wurde gemessen, dass
// nur der angeforderte Bereich anders klingt (0–5 s: 0,039 Unterschied; 5–12 s: 0,272).
//
// Geprüft wird hier alles bis zum Druck auf „Umbauen“: Anmeldepflicht, Formular, die Wahl
// der Aufgabe samt umschaltender Felder, die Wahl „wie viele Lieder nacheinander“, die
// Vorlagen zum Anklicken, die Prüfung der Datei und die Grenzen des Servers.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

// Ein kurzes Stück als WAV (44,1 kHz, 16 Bit, stereo) – wie im Test der Spurtrennung.
function wavErzeugen(sekunden) {
    const rate = 44100, kanaele = 2, bits = 16;
    const bloecke = rate * sekunden;
    const daten = Buffer.alloc(bloecke * kanaele * 2);
    for (let i = 0; i < bloecke; i++) {
        const t = i / rate;
        const wert = 0.3 * Math.sin(2 * Math.PI * 80 * t) + 0.2 * Math.sin(2 * Math.PI * 440 * t);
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
        await p.goto(base + '/liedumbau');
        assert.match(new URL(p.url()).pathname, /\/konto\/login/i,
            'Der Umbau darf nur angemeldet erreichbar sein.');

        const passwort = crypto.randomBytes(24).toString('hex');
        await kontoSeite(p, base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('umbau-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');

        await p.goto(base + '/liedumbau');

        // ---- Formular und die drei Aufgaben ---------------------------------------------
        assert.equal(await p.locator('#umbau-formular').count(), 1, 'Das Formular fehlt.');
        assert.equal(await p.locator('#umbau-aufgaben input[name="aufgabe"]').count(), 3,
            'Es sollen drei Aufgaben zur Wahl stehen.');
        assert.ok(await p.locator('#umbau-aufgabe-cover').isChecked(),
            'Die Coverversion soll vorausgewählt sein.');
        assert.equal(await p.locator('#umbau-format option').count(), 3, 'Drei Dateiformate.');
        assert.equal(await p.locator('#umbau-sprache option').count(), 8, 'Acht Gesangssprachen.');
        assert.equal(await p.locator('#umbau-verlauf').count(), 1, 'Die Spalte „Verlauf“ fehlt.');
        assert.equal(await p.locator('#grafikkarte-band').count(), 1, 'Das Band fehlt.');

        // Ohne gewähltes Lied kann die Schätzung noch nichts sagen.
        assert.match(await p.locator('#umbau-schaetzung').innerText(), /erst nach der Wahl/i,
            'Ohne Lied darf keine Zahl behauptet werden: '
            + await p.locator('#umbau-schaetzung').innerText());

        // Die Felder schalten mit der Aufgabe um.
        assert.ok(await p.locator('#umbau-bereich').isHidden(), 'Von/Bis gehört nur zum Abschnitt.');
        assert.ok(await p.locator('#umbau-stil').isHidden(), 'Die Länge gehört nur zur Stilvorlage.');
        await p.locator('#umbau-aufgabe-abschnitt').check();
        assert.ok(await p.locator('#umbau-bereich').isVisible(), 'Beim Abschnitt fehlt Von/Bis.');
        assert.ok(await p.locator('#umbau-stil').isHidden(), 'Die Länge gehört nicht zum Abschnitt.');
        await p.locator('#umbau-aufgabe-stil').check();
        assert.ok(await p.locator('#umbau-stil').isVisible(), 'Bei der Stilvorlage fehlt die Länge.');
        assert.ok(await p.locator('#umbau-bereich').isHidden(), 'Von/Bis gehört nicht zur Stilvorlage.');
        // Bei der Stilvorlage steht die Länge fest, also rechnet die Schätzung schon jetzt:
        // 60 s Laden + 8 × (6,35 + 0,0575 × 120) = 166 s = 2:46.
        assert.match(await p.locator('#umbau-schaetzung').innerText(), /2:46/,
            'Die Schätzung der Stilvorlage stimmt nicht: '
            + await p.locator('#umbau-schaetzung').innerText());

        // ---- Mehrere Lieder nacheinander aus einer Vorlage ------------------------------
        // Dass die Reihe wirklich rechnet, steht hier nicht: dafuer muesste die Karte frei
        // werden. Geprueft wird das Feld und dass sich die Schaetzung mit der Anzahl
        // vervielfacht - die Lieder rechnen nacheinander, nicht gleichzeitig.
        assert.equal(await p.locator('#umbau-anzahl option').count(), 10,
            'Es sollen bis zu zehn Lieder zur Wahl stehen.');
        assert.equal(await p.locator('#umbau-anzahl').inputValue(), '1',
            'Vorausgewählt ist ein Lied.');
        await p.locator('#umbau-anzahl').selectOption('3');
        const dreimal = await p.locator('#umbau-schaetzung').innerText();
        // 3 × 166 s = 498 s = 8:18.
        assert.match(dreimal, /8:18/, 'Die Schätzung soll sich verdreifachen: ' + dreimal);
        assert.match(dreimal, /3 Lieder/, 'Es soll dastehen, für wie viele Lieder: ' + dreimal);
        await p.locator('#umbau-anzahl').selectOption('1');
        assert.match(await p.locator('#umbau-schaetzung').innerText(), /2:46/,
            'Bei einem Lied muss die alte Schätzung wieder dastehen.');

        // Abbrechen: beide Knöpfe sind da und bleiben verborgen, solange nichts läuft.
        assert.equal(await p.locator('#umbau-abbrechen').count(), 1, 'Der Abbruchknopf fehlt.');
        assert.equal(await p.locator('#umbau-alle-abbrechen').count(), 1,
            'Der Knopf für die ganze Reihe fehlt.');
        assert.ok(await p.locator('#umbau-abbrechen').isHidden()
            && await p.locator('#umbau-alle-abbrechen').isHidden(),
            'Ohne laufenden Auftrag darf kein Abbruchknopf stehen.');

        await p.locator('#umbau-aufgabe-cover').check();

        // ---- Vorlagen für „Wie soll es klingen?“ ---------------------------------------
        // Die Schilder sind nur eine andere Ansicht des Textfeldes: eingeschaltet ist eines
        // genau dann, wenn sein Text im Feld steht. Genau das wird hier nachgewiesen.
        const schilder = p.locator('#umbau-vorlagen .umbau-vorlage');
        assert.equal(await schilder.count(), 20, 'Es sollen 20 Vorlagen zur Wahl stehen.');
        assert.equal(await p.locator('#umbau-vorlagen .umbau-vorlage.active').count(), 0,
            'Am Anfang darf keine Vorlage eingeschaltet sein.');

        const ersterText = await schilder.nth(0).getAttribute('data-text');
        const zweiterText = await schilder.nth(1).getAttribute('data-text');
        assert.ok(ersterText && zweiterText, 'Den Schildern fehlt ihr Text.');

        // Anklicken übernimmt den Stichpunkt ins Feld.
        await schilder.nth(0).click();
        assert.equal(await p.locator('#umbau-beschreibung').inputValue(), ersterText,
            'Das Anklicken soll den Text ins Feld schreiben.');
        assert.ok(await schilder.nth(0).evaluate(e => e.classList.contains('active')),
            'Das angeklickte Schild soll eingeschaltet aussehen.');

        // Mehrere mischen sich, durch Komma getrennt.
        await schilder.nth(1).click();
        assert.equal(await p.locator('#umbau-beschreibung').inputValue(),
            ersterText + ', ' + zweiterText,
            'Zwei Vorlagen sollen mit Komma hintereinander stehen.');
        assert.equal(await p.locator('#umbau-vorlagen .umbau-vorlage.active').count(), 2,
            'Beide angeklickten Schilder sollen eingeschaltet sein.');

        // Noch einmal anklicken nimmt genau diesen Stichpunkt wieder weg.
        await schilder.nth(0).click();
        assert.equal(await p.locator('#umbau-beschreibung').inputValue(), zweiterText,
            'Das zweite Anklicken soll nur diesen Stichpunkt entfernen.');
        assert.ok(!await schilder.nth(0).evaluate(e => e.classList.contains('active')),
            'Das abgewählte Schild darf nicht mehr eingeschaltet aussehen.');

        // Von Hand getippt zählt genauso: leeres Feld heißt, nichts ist eingeschaltet.
        await p.locator('#umbau-beschreibung').fill('etwas ganz eigenes');
        assert.equal(await p.locator('#umbau-vorlagen .umbau-vorlage.active').count(), 0,
            'Wird der Text von Hand ersetzt, darf kein Schild eingeschaltet bleiben.');
        await p.locator('#umbau-beschreibung').fill('');

        // Der Reiter steht zwischen „Musik erzeugen“ und der Rhythmus-Separierung.
        const reihenfolge = await p.evaluate(() => {
            const alle = Array.from(document.querySelectorAll('.navbar-nav a'));
            return ['nav-musik', 'nav-liedumbau', 'nav-stemtrennung']
                .map(id => alle.findIndex(a => a.id === id));
        });
        assert.ok(reihenfolge[0] >= 0 && reihenfolge[0] < reihenfolge[1]
            && reihenfolge[1] < reihenfolge[2],
            'Reihenfolge: Musik erzeugen, Lied umbauen, Rhythmus-Separierung – war ' + reihenfolge);

        // ---- Die Grenzen des Servers ----------------------------------------------------
        const token = await p.locator('#umbau-formular input[name="__RequestVerificationToken"]')
            .getAttribute('value');
        assert.ok(token, 'Dem Formular fehlt der Schutz gegen fremde Absender.');

        // Die Antwort wird als JSON gelesen, nicht als Text: dort stehen Umlaute als
        // \u00E4 und ein Vergleich auf „auswählen“ ginge daneben.
        async function starten(felder, datei) {
            const multipart = Object.assign({ __RequestVerificationToken: token }, felder);
            if (datei) multipart.datei = datei;
            const antwort = await p.request.post(base + '/liedumbau?handler=Starten', { multipart });
            let gelesen = null;
            try { gelesen = await antwort.json(); } catch (e) { gelesen = null; }
            return { status: antwort.status(), text: gelesen && gelesen.fehler ? gelesen.fehler : await antwort.text() };
        }

        const ohneDatei = await starten({ aufgabe: 'cover', beschreibung: 'als Klavierstück' });
        assert.equal(ohneDatei.status, 400, 'Ohne Lied darf nichts angenommen werden.');
        assert.match(ohneDatei.text, /Lied auswählen/i, ohneDatei.text);

        const lied = { name: 'Testlied ' + kennung + '.wav', mimeType: 'audio/wav', buffer: wavErzeugen(4) };

        const ohneBeschreibung = await starten({ aufgabe: 'cover', beschreibung: 'ab' }, lied);
        assert.equal(ohneBeschreibung.status, 400, 'Ohne Beschreibung darf nichts angenommen werden.');
        assert.match(ohneBeschreibung.text, /beschreibe/i, ohneBeschreibung.text);

        // Eine Textdatei mit Audio-Endung wird am Inhalt erkannt und abgelehnt.
        const keinLied = await starten({ aufgabe: 'cover', beschreibung: 'als Klavierstück' },
            { name: 'kein-lied.mp3', mimeType: 'audio/mpeg', buffer: Buffer.from('Das ist nur Text.') });
        assert.equal(keinLied.status, 400, 'Eine Textdatei darf nicht durchgehen.');
        assert.match(keinLied.text, /keine Audiodatei|nicht angenommen/i, keinLied.text);

        // Abschnitt verkehrt herum: endet vor seinem Anfang.
        const verkehrt = await starten({
            aufgabe: 'abschnitt', beschreibung: 'ein Schlagzeugbruch', von: '3', bis: '1'
        }, lied);
        assert.equal(verkehrt.status, 400, 'Ein Abschnitt, der vorher endet, muss abgelehnt werden.');
        assert.match(verkehrt.text, /Abschnitt ist zu kurz/i, verkehrt.text);

        // Abbrechen ohne Auftrag: beide Wege antworten ruhig mit „nichts abgebrochen“.
        const abbruchAntwort = await p.request.post(base + '/liedumbau?handler=Abbrechen&id=gibtesnicht',
            { headers: { RequestVerificationToken: token } });
        assert.equal((await abbruchAntwort.json()).abgebrochen, false,
            'Ein fremder Auftrag darf sich nicht abbrechen lassen.');
        const reiheAntwort = await p.request.post(base + '/liedumbau?handler=AlleAbbrechen',
            { headers: { RequestVerificationToken: token } });
        assert.equal(reiheAntwort.status(), 200, 'Den Reihenabbruch muss es geben.');
        assert.equal((await reiheAntwort.json()).abgebrochen, 0,
            'Ohne offene Aufträge sind es null.');

        // Nichts davon darf einen Auftrag angelegt haben.
        const verlauf = await (await p.request.get(base + '/liedumbau?handler=Verlauf')).json();
        assert.deepEqual(verlauf.eintraege, [], 'Es darf kein Auftrag angelegt worden sein.');

        // ---- Eingerichtet oder nicht ----------------------------------------------------
        const bereit = await p.locator('#umbau-arbeitsflaeche').getAttribute('data-verfuegbar');
        if (bereit === 'ja') {
            assert.ok(await p.locator('#umbau-los').isEnabled(),
                'Eingerichtet, also muss der Knopf freigegeben sein.');
            assert.equal(await p.locator('#umbau-nicht-da').count(), 0,
                'Eingerichtet, also darf kein Hinweis auf fehlende Einrichtung stehen.');
            console.log('HINWEIS: eingerichtet – es wurde absichtlich nichts gerechnet '
                + '(das Sprachmodell müsste dafür von der Karte).');
        } else {
            assert.equal(await p.locator('#umbau-nicht-da').count(), 1,
                'Ohne Einrichtung muss ein Hinweis stehen.');
            assert.ok(await p.locator('#umbau-los').isDisabled(),
                'Ohne Einrichtung darf man nicht starten können.');
            console.log('HINWEIS: ACE-Step ist hier nicht eingerichtet – nur der Hinweis wurde geprüft.');
        }

        // Der Verlauf von „Musik erzeugen“ bleibt davon getrennt.
        const musikVerlauf = await (await p.request.get(base + '/musik?handler=Verlauf')).json();
        assert.deepEqual(musikVerlauf.eintraege, [],
            'Die beiden Reiter dürfen sich ihre Verläufe nicht vermischen.');

        assert.deepEqual(fehler, [], 'Fehler im Browser: ' + fehler.join(' | '));
        console.log('✓ liedumbau');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
