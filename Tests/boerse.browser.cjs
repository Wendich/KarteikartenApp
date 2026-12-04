// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
// Prüft den Reiter „Börsenspiel“: Gäste haben keinen Zugang, ein Nutzer startet ein Spiel und kauft eine Aktie.
// Braucht Internet (Kurse von Yahoo Finance).
const { chromium, firefox } = require('playwright');
const assert = require('node:assert/strict');

(async () => {
    const base = process.env.TEST_URL || 'http://127.0.0.1:5311';
    const browser = process.env.TEST_BROWSER === 'firefox'
        ? await firefox.launch({ headless: true })
        : await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const fehler = [];
    try {
        // Gäste: kein Reiter, Seite führt zum Login, Schnittstelle liefert keine Daten.
        const gast = await (await browser.newContext()).newPage();
        await gast.goto(base + '/');
        assert.equal(await gast.locator('#nav-boerse').count(), 0, 'Gäste dürfen den Reiter nicht sehen.');
        await gast.goto(base + '/boerse');
        assert.match(new URL(gast.url()).pathname, /\/konto\/login/i, 'Ohne Anmeldung muss /boerse zum Login führen.');
        const api = await gast.request.get(base + '/boerse/api/state', { maxRedirects: 0 });
        assert.notEqual(api.status(), 200, 'Die Schnittstelle darf Gästen nichts liefern.');
        console.log('OK: Gäste haben keinen Zugang.');

        const kontext = await browser.newContext({ viewport: { width: 1400, height: 1000 } });
        const p = await kontext.newPage();
        p.on('pageerror', e => fehler.push('pageerror: ' + e.message));
        p.on('console', m => { if (m.type() === 'error') fehler.push('console: ' + m.text()); });
        const kennung = Date.now().toString(36);
        const passwort = 'Test-Passwort-' + kennung + '!';
        await p.goto(base + '/konto/registrieren');
        await p.locator('#Benutzername').fill('boerse-' + kennung);
        await p.locator('#Passwort').fill(passwort);
        await p.locator('#PasswortWiederholung').fill(passwort);
        await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p.waitForLoadState();

        await p.locator('#nav-boerse').click();
        await p.waitForURL(/\/boerse$/i);
        assert.match(await p.locator('header .nav-tab.active').innerText(), /Börsenspiel/);
        const spiel = p.frameLocator('#boerse-rahmen');

        // Erstes Öffnen: Willkommens-Fenster, Spiel mit 10.000 € starten.
        await spiel.locator('#startGame').click();
        await spiel.locator('#kpis').getByText('10.000,00 €').first().waitFor({ timeout: 20000 });
        console.log('OK: Spiel gestartet.');

        // Handel außerhalb der Börsenzeiten erlauben, damit der Kauf sofort ausgeführt wird.
        await spiel.locator('#btnSettings').click();
        await spiel.locator('#sAfter').check();
        await spiel.locator('#sFrac').uncheck();   // ganze Stücke – Krypto muss trotzdem in Bruchteilen gehen
        await spiel.locator('#saveSet').click();
        await spiel.locator('.toast', { hasText: 'Einstellungen gespeichert' }).waitFor();

        // SAP über die Schnellwahl öffnen und 2 Stück kaufen.
        await spiel.locator('#tabs button[data-view="trade"]').click();
        await spiel.locator('#quickPicks .chip', { hasText: 'SAP' }).click();
        await spiel.locator('#instHead h1').waitFor({ timeout: 30000 });
        await spiel.locator('#oQty').fill('2');
        await spiel.locator('#submitBtn').click();
        await spiel.locator('.toast', { hasText: 'Kauf ausgeführt' }).waitFor({ timeout: 30000 });

        await spiel.locator('#tabs button[data-view="overview"]').click();
        await spiel.locator('#posTable tr[data-sym="SAP.DE"]').waitFor();
        assert.match(await spiel.locator('#posTable tr[data-sym="SAP.DE"]').innerText(), /\b2\b/);
        console.log('OK: Kauf ausgeführt, Position im Depot.');
        // „Heute“ zählt gerade gekaufte Stücke erst ab dem Kaufpreis (nicht ab dem Vortagesschluss)
        const st = await (await p.request.get(base + '/boerse/api/state')).json();
        assert.ok(Math.abs(st.dayChange) < 5, 'Heute direkt nach dem Kauf muss fast 0 sein, ist ' + st.dayChange);
        console.log('OK: Heute nach frischem Kauf ≈ 0 (' + st.dayChange.toFixed(2) + ').');

        // Spielstand ist gespeichert: Nach Neuladen ist die Position noch da.
        await p.reload();
        await p.frameLocator('#boerse-rahmen').locator('#posTable tr[data-sym="SAP.DE"]').waitFor({ timeout: 20000 });

        // Neue Reiter: Krypto, Stufe 1–3, Tops & Flops.
        const s2 = p.frameLocator('#boerse-rahmen');
        await s2.locator('#tabs button[data-view="krypto"]').click();
        await s2.locator('#kryptoTable tr[data-s="BTC-EUR"]').waitFor({ timeout: 30000 });
        assert.match(await s2.locator('#kryptoTable tr[data-s]').first().innerText(), /Bitcoin/, 'Bitcoin muss oben stehen.');
        assert.match(await s2.locator('#kryptoTable tr').first().innerText(), /Ø Monat[\s\S]*vor 9 M\./i);
        await s2.locator('#kryptoTable tr[data-s="BTC-EUR"]').click();
        await s2.locator('#instHead h1').waitFor({ timeout: 30000 });
        await s2.locator('#oQty').fill('0,001');
        await s2.locator('#submitBtn').click();
        await s2.locator('.toast', { hasText: 'Kauf ausgeführt' }).last().waitFor({ timeout: 30000 });
        console.log('OK: Bitcoin in Bruchteilen gekauft, obwohl Bruchstücke ausgeschaltet sind.');
        await s2.locator('#tabs button[data-view="krypto"]').click();
        console.log('OK: Krypto-Reiter nach Marktkapitalisierung.');

        await s2.locator('#tabs button[data-view="stufe1"]').click();
        for (const name of ['DAX 40', 'S&P 500', 'Nasdaq 100', 'Dow Jones 30', 'Euro Stoxx 50'])
            await s2.locator('#v-stufe1 summary', { hasText: name }).waitFor();
        await s2.locator('#v-stufe1 details[data-id="dax"] summary').click();
        await s2.locator('#v-stufe1 details[data-id="dax"] tr[data-s="SAP.DE"]').waitFor();
        assert.match(await s2.locator('#v-stufe1 details[data-id="dax"] tr').first().innerText(), /Ø Monat[\s\S]*Kurs[\s\S]*3 Tage[\s\S]*vor 3 M\.[\s\S]*vor 6 M\.[\s\S]*vor 9 M\./i);
        assert.equal(await s2.locator('#v-stufe1 details[data-id="dax"] tr[data-s]').count(), 40, 'DAX muss 40 Werte zeigen.');
        await s2.locator('#v-stufe1 details[data-id="dax"] .markt-filter').fill('siemens');
        assert.ok(await s2.locator('#v-stufe1 details[data-id="dax"] tr[data-s]').count() <= 3, 'Filter muss eingrenzen.');
        await s2.locator('#v-stufe1 details[data-id="dax"] tr[data-s="SIE.DE"]').click();
        await s2.locator('#instHead h1').waitFor({ timeout: 30000 });
        console.log('OK: Stufe 1 aufklappbar, Klick öffnet Wert zum Handeln.');
        // Zurück-Knopf: zurück in Stufe 1, DAX weiterhin aufgeklappt
        assert.match(await s2.locator('#btnBack').innerText(), /Zurück zu Stufe 1/);
        await s2.locator('#btnBack').click();
        await s2.locator('#v-stufe1.on details[data-id="dax"][open] tr[data-s="SIE.DE"]').waitFor();
        // Nochmal „Handeln“ bei offenem Wert → zur Suche
        await s2.locator('#tabs button[data-view="trade"]').click();
        await s2.locator('#instHead h1').waitFor({ timeout: 30000 });
        await s2.locator('#tabs button[data-view="trade"]').click();
        await s2.locator('#tradeEmpty:not(.hidden)').waitFor();
        console.log('OK: Zurück-Knopf und erneuter Reiter-Klick.');
        await s2.locator('#tabs button[data-view="orders"]').click();
        assert.match(await s2.locator('#pastOrders').innerText(), /Bezahlt .*€/, 'Info-Spalte bei ausgeführten Orders.');
        for (const [stufe, name] of [['stufe2', 'MDAX 50'], ['stufe3', 'Russell 2000']]) {
            await s2.locator(`#tabs button[data-view="${stufe}"]`).click();
            await s2.locator(`#v-${stufe} summary`, { hasText: name }).waitFor();
        }

        await s2.locator('#tabs button[data-view="tops"]').click();
        await s2.locator('#topsInfo').filter({ hasText: /Aktien aus allen Indizes/ }).waitFor({ timeout: 30000 });
        const tops = await (await p.request.get(base + '/boerse/api/tops')).json();
        assert.ok(Array.isArray(tops.tops) && Array.isArray(tops.flops));
        console.log('OK: Tops & Flops antwortet (' + tops.anzahl + ' Aktien bisher geladen).');

        // Ungültiges Kürzel wird abgelehnt.
        const falsch = await p.request.get(base + '/boerse/api/quote?s=' + encodeURIComponent('../x'));
        assert.equal(falsch.status(), 400);

        assert.deepEqual(fehler, [], 'Keine JavaScript-Fehler erwartet.');
        console.log('Börsenspiel: alle Prüfungen bestanden');
    } catch (e) {
        console.error(e);
        if (fehler.length) console.error(fehler.join('\n'));
        process.exitCode = 1;
    } finally {
        await browser.close();
    }
})();
