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

        // Aufteilung im Depot (Kreisdiagramm)
        await s2.locator('#tabs button[data-view="overview"]').click();
        await s2.locator('#alloc svg.donut').waitFor();
        const legende = await s2.locator('#alloc .legende').innerText();
        assert.match(legende, /Aktien/); assert.match(legende, /Krypto/); assert.match(legende, /Bargeld/);
        await s2.locator('#allocMode button[data-m="region"]').click();
        assert.match(await s2.locator('#alloc .legende').innerText(), /Deutschland/);
        await s2.locator('#allocMode button[data-m="wert"]').click();
        assert.match(await s2.locator('#alloc .legende').innerText(), /SAP/);
        assert.match(await s2.locator('#cards').innerText(), /Dividenden/);
        console.log('OK: Aufteilung nach Art, Börsenland und Einzelwerten; Dividenden-Karte.');

        // Sparplan über den Knopf am Wertpapier anlegen, sofort ausführen, pausieren
        await s2.locator('#tabs button[data-view="trade"]').click();
        await s2.locator('#quickPicks .chip', { hasText: 'SAP' }).click();
        await s2.locator('#planBtn').click();
        await s2.locator('#plBetrag').fill('500');
        await s2.locator('#plTag').selectOption('15');
        await s2.locator('#plSpeichern').click();
        await s2.locator('.toast', { hasText: 'Sparplan angelegt' }).waitFor();
        await s2.locator('#v-plans.on #planTable tr[data-id]').waitFor();
        assert.match(await s2.locator('#planTable').innerText(), /SAP[\s\S]*500,00[\s\S]*monatlich am 15\./);
        await s2.locator('#planTable [data-act="jetzt"]').click();
        await s2.locator('.toast', { hasText: 'Sparplan ausgeführt' }).waitFor({ timeout: 30000 });
        const nachPlan = await (await p.request.get(base + '/boerse/api/state')).json();
        const planOrder = nachPlan.orders.find(o => o.plan);
        assert.ok(planOrder && planOrder.status === 'filled', 'Sparplan-Order muss ausgeführt sein: ' + JSON.stringify(planOrder));
        const planTx = nachPlan.transactions.find(t => t.orderId === planOrder.id);
        // Bruchstücke sind in diesem Test aus → nur ganze Stücke, Betrag inkl. Gebühr höchstens 500 €
        assert.ok(planTx.total <= 500.01 && planTx.total > 0 && Number.isInteger(planTx.qty), 'Sparrate: ' + planTx.total + ' / ' + planTx.qty);
        assert.equal(nachPlan.plans[0].runs, 1);
        await s2.locator('#planTable [data-act="toggle"]').click();
        await s2.locator('#planTable', { hasText: 'pausiert' }).waitFor();
        console.log('OK: Sparplan angelegt, sofort für ' + planTx.total.toFixed(2) + ' € ausgeführt, pausiert.');

        // Rangliste: freiwillig mitmachen
        await s2.locator('#tabs button[data-view="rank"]').click();
        await s2.locator('#rankJoin').click();
        await s2.locator('#rankTable tr.ich').waitFor({ timeout: 15000 });
        assert.match(await s2.locator('#rankTable tr.ich').innerText(), new RegExp('boerse-' + kennung));
        assert.match(await s2.locator('#rankInfo').innerText(), /Platz \d+ von \d+/);
        await s2.locator('#rankRange button[data-z="woche"]').click();
        await s2.locator('#rankTable tr.ich').waitFor();
        console.log('OK: Rangliste mit eigenem Platz.');

        // Gruppe gründen, zweiter Spieler tritt nachträglich per Code bei
        await s2.locator('#newGroupBtn').click();
        await s2.locator('#grName').fill('Stammtisch ' + kennung);
        await s2.locator('#grAuffindbar').check();
        await s2.locator('#grSpeichern').click();
        await s2.locator('.toast', { hasText: 'Gruppe gegründet' }).waitFor();
        const gruppe = s2.locator('#myGroups details.gruppe', { hasText: 'Stammtisch ' + kennung });
        await gruppe.waitFor();
        const code = (await gruppe.locator('code.code').innerText()).trim();
        assert.match(code, /^[A-Z2-9]{8}$/);

        const k2 = await browser.newContext();
        const p2 = await k2.newPage();
        const name2 = 'boerse2-' + kennung;
        await p2.goto(base + '/konto/registrieren');
        await p2.locator('#Benutzername').fill(name2);
        await p2.locator('#Passwort').fill(passwort);
        await p2.locator('#PasswortWiederholung').fill(passwort);
        await p2.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await p2.waitForLoadState();
        const post = (pfad, daten) => p2.request.post(base + '/boerse/api' + pfad, { data: daten });
        assert.equal((await post('/gruppe/beitreten', { code })).status(), 400, 'Ohne Spiel kein Beitritt.');
        assert.ok((await post('/new', { startCapital: 5000 })).ok());
        const offen = await (await p2.request.get(base + '/boerse/api/gruppen')).json();
        assert.ok(offen.offen.some(g => g.name === 'Stammtisch ' + kennung), 'Auffindbare Gruppe muss in „Offene Gruppen“ stehen.');
        const bei = await post('/gruppe/beitreten', { code: code.toLowerCase() });
        assert.ok(bei.ok(), 'Beitritt mit Code: ' + await bei.text());
        assert.equal((await post('/gruppe/beitreten', { code })).status(), 400, 'Doppelter Beitritt abgelehnt.');
        const fremd = await post('/gruppe/einstellungen', { id: (await bei.json()).id, name: 'Gekapert' });
        assert.equal(fremd.status(), 400, 'Nur der Gründer darf die Gruppe ändern.');

        await p.reload();   // Gruppenliste neu laden
        const s3 = p.frameLocator('#boerse-rahmen');
        const g3 = s3.locator('#myGroups details.gruppe', { hasText: 'Stammtisch ' + kennung });
        await g3.locator('tr', { hasText: name2 }).waitFor({ timeout: 15000 });
        assert.equal(await g3.locator('tr:has(td)').count(), 2);
        // Gründer entfernt das Mitglied
        p.on('dialog', d => d.accept());
        await g3.locator('[data-act="entfernen"]').click();
        await s3.locator('.toast', { hasText: 'Mitglied entfernt' }).waitFor();
        assert.equal(await g3.locator('tr:has(td)').count(), 1);
        // Wieder beitreten und Konto löschen → verschwindet aus der Gruppe
        assert.ok((await post('/gruppe/beitreten', { code })).ok(), 'Nach dem Entfernen erneut beitreten.');
        await p2.goto(base + '/konto/loeschen');
        await p2.locator('#Passwort').fill(passwort);
        await p2.locator('#Bestaetigung').fill('LÖSCHEN');
        await p2.getByRole('button', { name: 'Konto endgültig löschen' }).click();
        await p2.waitForLoadState();
        const nachLoeschen = await (await p.request.get(base + '/boerse/api/gruppen')).json();
        const meine = nachLoeschen.meine.find(g => g.name === 'Stammtisch ' + kennung);
        assert.equal(meine.mitglieder.length, 1, 'Gelöschtes Konto muss aus der Gruppe verschwinden.');
        await k2.close();
        console.log('OK: Gruppe gegründet, zweiter Spieler nachträglich per Code beigetreten, Rechte geprüft, entfernt.');

        // Bestand nach Risiko: rechnet einen Zielbestand aus und legt den passenden Agenten an.
        const risiko = d => p.request.post(base + '/boerse/api/agent/risiko', { data: d });
        const rr = await risiko({ symbol: 'SAP.DE', topf: 10000, einbruch: 20, jahre: 5 });
        assert.ok(rr.ok(), 'Bestand nach Risiko: ' + await rr.text());
        const rj = await rr.json();
        assert.ok(rj.ziel > 0 && rj.ziel <= 100, 'Zielbestand muss zwischen 0 und 100 Prozent liegen.');
        assert.equal((await risiko({ symbol: 'SAP.DE', topf: 10000, einbruch: 95 })).status(), 400, 'Unsinnige Grenze abgelehnt.');
        const ra = await p.request.post(base + '/boerse/api/agent',
            { data: { symbol: 'SAP.DE', art: 'risiko', topf: 10000, einbruch: 20, amount: 10000, maxSteps: 1, mode: 'ask', active: true } });
        assert.ok(ra.ok(), 'Risiko-Agent anlegen: ' + await ra.text());

        // Tiefentraining: 200 Kursbilder, 384 Vergleiche bei eigenem Takt mit Komma, 16-mal so viele im Auto-Modus.
        const t2 = async d => (await p.request.post(base + '/boerse/api/agent/trainer2',
            { data: { symbol: 'SAP.DE', topf: 10000, einbruch: 20, broker: 't212', ...d }, timeout: 120000 })).json();
        assert.equal((await t2({ auto: false, takt: 2.5 })).vergleiche, 384);
        const zwei = await Promise.all([t2({ auto: true, lauf: 'a1' }), t2({ auto: true, lauf: 'b2' })]);
        for (const z of zwei) { assert.equal(z.vergleiche, 6144); assert.equal(z.bilder, 200); assert.ok(z.jetzt.text); }
        assert.equal((await t2({ auto: true, anzahl: 50, von: 1.5, bis: 12.25 })).vergleiche, 19200);
        assert.equal((await t2({ auto: true, jahre: 5 })).tageweise, true);
        assert.ok((await t2({ auto: false, takt: 2.5, jahre: 3 })).error, 'Stundentakt über 3 Jahre abgelehnt.');
        assert.ok((await t2({ auto: true, anzahl: 51 })).error, 'Mehr als 50 Takte abgelehnt.');
        assert.ok((await t2({ auto: false, takt: 0.1 })).error, 'Zu kleiner Takt abgelehnt.');

        // Sparplan mit Grenzen: Rückblick, Anlegen, und Pausieren darf die Grenzen nicht löschen.
        const sp = (pfad, d) => p.request.post(base + '/boerse/api/sparplan' + pfad, { data: d, timeout: 120000 });
        const grenzen = [{ art: 'unter', tage: 180, abstand: 0 }, { art: 'hoch', tage: 365, abstand: 10 }];
        const spt = await (await sp('/test', { symbol: 'SAP.DE', amount: 100, jahre: 5, grenzen })).json();
        assert.equal(spt.heute.length, 2);
        assert.equal((await sp('', { symbol: 'SAP.DE', amount: 100, grenzen: [{ art: 'tief', tage: 2000 }] })).status(), 400);
        const spn = await (await sp('', { symbol: 'SAP.DE', amount: 100, grenzen, geduld: 3 })).json();
        await sp('', { id: spn.id, amount: 100, active: false });
        const spp = (await (await p.request.get(base + '/boerse/api/state')).json()).plans.find(x => x.id === spn.id);
        assert.equal(spp.grenzen.length, 2);
        assert.equal(spp.geduld, 3);
        // Eigener Takt: Ändern der Rate darf ihn nicht neu anstoßen
        const tk = await (await sp('', { symbol: 'SAP.DE', amount: 100, interval: 'takt', takt: 2.5 })).json();
        const tk2 = await (await sp('', { id: tk.id, amount: 120, interval: 'takt' })).json();
        assert.equal(tk2.next, tk.next);
        assert.equal((await sp('', { symbol: 'SAP.DE', amount: 100, interval: 'takt', takt: 0.1 })).status(), 400);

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
