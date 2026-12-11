// Reiter „Musik erzeugen“: Beschreibung und Liedtext eingeben, der Server rechnet ein Lied.
//
// Was dieser Test NICHT tut: ein Lied erzeugen. Dafür müsste das Sprachmodell von der
// Grafikkarte (deploy/acestep/musiklauf.sh hält sie etwa zwei Minuten), und ein Prüflauf
// würde damit jedes Mal die laufenden Chats unterbrechen. Die ganze Kette ist von Hand
// nachgewiesen (30-Sekunden-Lied, MP3 480 kB, VRAM-Spitze 13,8 GB von 16).
//
// Geprüft wird daher alles bis zum Druck auf „Lied erzeugen“: die Anmeldepflicht, das
// Formular, das Band „Wofür wird die Grafikkarte gerade benutzt?“ samt seiner Auskunft,
// die gemessene Zeitschätzung im Browser und die Grenzen, die der Server zieht.
const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const crypto = require('node:crypto');

// Kontoseiten teilen sich die Login-Grenze (10 Anfragen / 5 Minuten pro IP).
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
        await p.goto(base + '/musik');
        assert.match(new URL(p.url()).pathname, /\/konto\/login/i,
            'Die Musikerzeugung darf nur angemeldet erreichbar sein.');

        const passwort = crypto.randomBytes(24).toString('hex');
        await kontoSeite(p, base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('musik-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForURL('**/konto/wiederherstellungscode');

        await p.goto(base + '/musik');

        // ---- Formular -------------------------------------------------------------------
        assert.equal(await p.locator('#musik-formular').count(), 1, 'Das Formular fehlt.');
        assert.equal(await p.locator('#musik-modell').getAttribute('value'), 'xl-turbo',
            'Eingerichtet ist nur XL-Turbo.');
        assert.equal(await p.locator('#musik-format option').count(), 3, 'Drei Dateiformate.');
        assert.equal(await p.locator('#musik-sprache option').count(), 8, 'Acht Gesangssprachen.');
        assert.equal(await p.locator('#musik-verlauf').count(), 1, 'Die Spalte „Verlauf“ fehlt.');
        assert.equal(await p.locator('#musik-stuecke audio').count(), 0, 'Noch kein Lied da.');

        // Der Startwert ist nur von Hand zu setzen, wenn „zufällig“ aus ist.
        assert.ok(await p.locator('#musik-startwert').isDisabled(), 'Startwert muss gesperrt starten.');
        await p.locator('#musik-zufaellig').uncheck();
        assert.ok(await p.locator('#musik-startwert').isEnabled(), 'Ohne „zufällig“ muss er frei sein.');
        await p.locator('#musik-zufaellig').check();

        // ---- Das Band „Wofür wird die Grafikkarte gerade benutzt?“ ----------------------
        assert.equal(await p.locator('#grafikkarte-band').count(), 1, 'Das Band fehlt.');
        const zustand = await p.locator('#grafikkarte-band').getAttribute('data-zustand');
        assert.match(zustand, /^(frei|musik|uebergabe|wechsel|sprachmodell)$/,
            'Unbekannter Zustand der Grafikkarte: ' + zustand);
        assert.ok((await p.locator('#grafikkarte-titel').innerText()).trim().length > 0,
            'Das Band sagt nicht, was los ist.');

        const auskunft = await p.request.get(base + '/grafikkarte/stand');
        assert.equal(auskunft.status(), 200, 'Die Auskunft /grafikkarte/stand antwortet nicht.');
        const stand = await auskunft.json();
        assert.match(stand.zustand, /^(frei|musik|uebergabe|wechsel|sprachmodell)$/);
        assert.equal(typeof stand.titel, 'string');

        // Ohne Anmeldung gibt die Auskunft nichts heraus.
        const fremd = await browser.newContext();
        const fremdAntwort = await fremd.request.get(base + '/grafikkarte/stand',
            { maxRedirects: 0 });
        assert.ok(fremdAntwort.status() === 302 || fremdAntwort.status() === 401,
            'Die Auskunft darf Fremden nicht antworten (Status ' + fremdAntwort.status() + ').');
        await fremd.close();

        // ---- Die gemessene Zeitschätzung ------------------------------------------------
        // 60 s Laden + Schritte × (6,35 s + 0,0575 s je Sekunde Musik), siehe MusikModelle.cs.
        // Vorgabe 120 s Musik und 8 Schritte: 60 + 8 × 13,25 = 166 s = 2:46.
        assert.match(await p.locator('#musik-schaetzung').innerText(), /2:46/,
            'Die Schätzung für die Vorgabewerte stimmt nicht: '
            + await p.locator('#musik-schaetzung').innerText());
        assert.equal((await p.locator('#musik-dauer-text').innerText()).trim(), '2:00');

        // Der Schieber geht nur bis 8. Höher kappt ACE-Step für XL-Turbo selbst
        // ("infer_steps 10 exceeds maximum 8, clamping to 8"), mehr wäre also nur
        // längere Wartezeit ohne jeden Unterschied im Klang.
        assert.equal(await p.locator('#musik-schritte').getAttribute('max'), '8',
            'Die Obergrenze der Rechenschritte ist nicht 8.');

        // Längeres Lied, weniger Schritte: 240 s und 4 Schritte = 60 + 4 × 20,15 = 140,6 s = 2:21.
        await p.locator('#musik-dauer').fill('240');
        await p.locator('#musik-dauer').dispatchEvent('input');
        await p.locator('#musik-schritte').fill('4');
        await p.locator('#musik-schritte').dispatchEvent('input');
        assert.equal((await p.locator('#musik-dauer-text').innerText()).trim(), '4:00');
        assert.match(await p.locator('#musik-schaetzung').innerText(), /2:2[01]/,
            'Die Schätzung führt die Schieber nicht nach: '
            + await p.locator('#musik-schaetzung').innerText());

        // ---- Mehrere Lieder nacheinander ------------------------------------------------
        // Dass die Reihe wirklich durchrechnet, steht hier nicht: dafür müsste das
        // Sprachmodell jedes Mal von der Karte. Geprüft wird das Feld und dass sich die
        // Schätzung vervielfacht – die Lieder rechnen nacheinander, nicht gleichzeitig.
        assert.equal(await p.locator('#musik-anzahl option').count(), 10,
            'Es sollen bis zu zehn Lieder zur Wahl stehen.');
        assert.equal(await p.locator('#musik-anzahl').inputValue(), '1',
            'Vorausgewählt ist ein Lied.');
        await p.locator('#musik-anzahl').selectOption('3');
        const dreimal = await p.locator('#musik-schaetzung').innerText();
        // 3 × 140,6 s = 421,8 s = 7:02.
        assert.match(dreimal, /7:0[12]/, 'Die Schätzung soll sich verdreifachen: ' + dreimal);
        assert.match(dreimal, /3 Lieder/, 'Es soll dastehen, für wie viele Lieder: ' + dreimal);
        await p.locator('#musik-anzahl').selectOption('1');
        assert.match(await p.locator('#musik-schaetzung').innerText(), /2:2[01]/,
            'Bei einem Lied muss die alte Schätzung wieder dastehen.');

        // Abbrechen: beide Knöpfe sind da und bleiben verborgen, solange nichts läuft.
        // „Ganze Reihe abbrechen“ erscheint erst, wenn mehr als ein Auftrag offen ist.
        assert.equal(await p.locator('#musik-abbrechen').count(), 1, 'Der Abbruchknopf fehlt.');
        assert.equal(await p.locator('#musik-alle-abbrechen').count(), 1,
            'Der Knopf für die ganze Reihe fehlt.');
        assert.ok(await p.locator('#musik-abbrechen').isHidden()
            && await p.locator('#musik-alle-abbrechen').isHidden(),
            'Ohne laufenden Auftrag darf kein Abbruchknopf stehen.');

        // ---- Die Grenzen des Servers ----------------------------------------------------
        const token = await p.locator('#musik-formular input[name="__RequestVerificationToken"]')
            .getAttribute('value');
        assert.ok(token, 'Dem Formular fehlt der Schutz gegen fremde Absender.');

        async function starten(felder) {
            const antwort = await p.request.post(base + '/musik?handler=Starten', {
                form: Object.assign({ __RequestVerificationToken: token }, felder)
            });
            return { status: antwort.status(), text: await antwort.text() };
        }

        const zuKurz = await starten({ beschreibung: 'ab', dauer: '60', schritte: '8' });
        assert.equal(zuKurz.status, 400, 'Eine leere Beschreibung muss abgelehnt werden.');
        assert.match(zuKurz.text, /beschreibe/i, zuKurz.text);

        const zuLang = await starten({
            beschreibung: 'ruhiger Synthwave', text: 'x'.repeat(5000), dauer: '60', schritte: '8'
        });
        assert.equal(zuLang.status, 400, 'Ein zu langer Liedtext muss abgelehnt werden.');
        assert.match(zuLang.text, /Liedtext ist zu lang/i, zuLang.text);

        // Abbrechen ohne Auftrag: beide Wege antworten ruhig mit „nichts abgebrochen“.
        const abbruchAntwort = await p.request.post(base + '/musik?handler=Abbrechen&id=gibtesnicht',
            { headers: { RequestVerificationToken: token } });
        assert.equal(abbruchAntwort.status(), 200, 'Abbrechen muss immer antworten.');
        assert.equal((await abbruchAntwort.json()).abgebrochen, false,
            'Ein fremder Auftrag darf sich nicht abbrechen lassen.');
        const reiheAntwort = await p.request.post(base + '/musik?handler=AlleAbbrechen',
            { headers: { RequestVerificationToken: token } });
        assert.equal(reiheAntwort.status(), 200, 'Den Reihenabbruch muss es geben.');
        assert.equal((await reiheAntwort.json()).abgebrochen, 0,
            'Ohne offene Aufträge sind es null.');

        // Der Verlauf ist leer und bleibt es – es wurde nichts angenommen.
        const verlauf = await (await p.request.get(base + '/musik?handler=Verlauf')).json();
        assert.deepEqual(verlauf.eintraege, [], 'Es darf kein Auftrag angelegt worden sein.');

        // ---- Eingerichtet oder nicht ----------------------------------------------------
        const bereit = await p.locator('#musik-arbeitsflaeche').getAttribute('data-verfuegbar');
        if (bereit === 'ja') {
            assert.ok(await p.locator('#musik-los').isEnabled(),
                'Eingerichtet, also muss der Knopf freigegeben sein.');
            assert.equal(await p.locator('#musik-nicht-da').count(), 0,
                'Eingerichtet, also darf kein Hinweis auf fehlende Einrichtung stehen.');
            console.log('HINWEIS: eingerichtet – es wurde absichtlich kein Lied gerechnet '
                + '(das Sprachmodell müsste dafür von der Karte).');
        } else {
            assert.equal(await p.locator('#musik-nicht-da').count(), 1,
                'Ohne Einrichtung muss ein Hinweis stehen.');
            assert.ok(await p.locator('#musik-los').isDisabled(),
                'Ohne Einrichtung darf man nicht starten können.');
            console.log('HINWEIS: ACE-Step ist hier nicht eingerichtet – '
                + 'nur der Hinweis wurde geprüft.');
        }

        // ---- Der Reiter steht über der Rhythmus-Separierung ------------------------------
        const reiter = await p.locator('#nav-musik').innerText();
        assert.match(reiter, /Musik erzeugen/);
        const reihenfolge = await p.evaluate(() => {
            const alle = Array.from(document.querySelectorAll('.navbar-nav a'));
            return [alle.findIndex(a => a.id === 'nav-musik'),
                    alle.findIndex(a => a.id === 'nav-stemtrennung')];
        });
        assert.ok(reihenfolge[0] >= 0 && reihenfolge[0] < reihenfolge[1],
            'Der Reiter „Musik erzeugen“ muss über der Rhythmus-Separierung stehen.');

        // Das Band steht auch auf den anderen KI-Reitern.
        await p.goto(base + '/stemtrennung');
        assert.equal(await p.locator('#grafikkarte-band').count(), 1,
            'Auf der Rhythmus-Separierung fehlt das Band.');
        await p.goto(base + '/kartenki');
        assert.equal(await p.locator('#grafikkarte-band').count(), 1,
            'Auf den KI-Karteikarten fehlt das Band.');

        assert.deepEqual(fehler, [], 'Fehler im Browser: ' + fehler.join(' | '));
        console.log('✓ musik');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
