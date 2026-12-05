// Nur gegen einen eigens gestarteten Testserver mit separater SQLite-Datenbank ausführen.
// Prüft: Gastnotizen werden bei Registrierung/Anmeldung ins Konto übernommen,
// und der Wiederherstellungscode setzt das Passwort zurück (alter Code danach ungültig).
const { chromium } = require('playwright');
const assert = require('node:assert/strict');

const base = process.env.TEST_URL || 'http://127.0.0.1:5186';
const name = 'test' + Date.now().toString(36);
const pw1 = 'Erstes-Passwort-123';
const pw2 = 'Zweites-Passwort-456';

// Kontoseiten teilen sich die Login-Grenze (10 Anfragen / 5 Minuten pro IP): bei 429 warten.
async function kontoSeite(page, pfad) {
    for (let i = 0; i < 7; i++) {
        const antwort = await page.goto(base + pfad);
        if (antwort.status() !== 429) return;
        await new Promise(r => setTimeout(r, 60000));
    }
    throw new Error('Ratenlimit endet nicht: ' + pfad);
}

async function gastnotizAnlegen(page, titel) {
    await page.goto(base + '/notizen/bearbeiten');
    await page.locator('#Notiz_Titel').fill(titel);
    await page.locator('#editor').fill('Inhalt ' + titel);
    await page.locator('#speichernWeiter').click();
    await page.waitForURL(/\/notizen\/bearbeiten\/\d+$/i);
}

async function abmelden(page) {
    await page.evaluate(() => {
        const f = [...document.querySelectorAll('form')].find(f => /abmelden/i.test(f.action));
        f.submit();
    });
    await page.waitForURL(/\/konto\/login/i);
}

(async () => {
    const browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const ctx = await browser.newContext();
    const page = await ctx.newPage();
    try {
        // 1. Als Gast Notiz anlegen, dann registrieren -> Notiz gehört dem Konto.
        await gastnotizAnlegen(page, 'Gast-A');
        await kontoSeite(page, '/konto/registrieren');
        await page.locator('#Benutzername').fill(name);
        await page.locator('#Passwort').fill(pw1);
        await page.locator('#PasswortWiederholung').fill(pw1);
        await page.getByRole('button', { name: 'Registrieren', exact: true }).click();
        await page.waitForURL(/wiederherstellungscode/i);
        assert.match(await page.content(), /1 Gastnotiz aus diesem Browser wurde/);
        const code1 = (await page.locator('#wcode').innerText()).trim();
        assert.match(code1, /^[A-Z2-9]{4}(-[A-Z2-9]{4}){3}$/);
        assert(!(await ctx.cookies()).some(c => c.name === 'Notizen.Gastbesitz'), 'Gast-Cookie muss weg sein');
        await page.goto(base + '/notizen');
        assert.match(await page.content(), /Gast-A/);

        // 2. Abmelden, neue Gastnotiz, anmelden -> wird ebenfalls übernommen.
        await abmelden(page);
        await gastnotizAnlegen(page, 'Gast-B');
        await page.goto(base + '/notizen');
        assert.doesNotMatch(await page.content(), /Gast-A/, 'Gast sieht Kontonotiz nicht');
        await kontoSeite(page, '/konto/login');
        await page.locator('#Benutzername').fill(name);
        await page.locator('#Passwort').fill(pw1);
        await page.getByRole('button', { name: 'Anmelden', exact: true }).click();
        await page.waitForLoadState();
        assert.match(await page.content(), /1 Gastnotiz aus diesem Browser wurde/);
        await page.goto(base + '/notizen');
        const html = await page.content();
        assert.match(html, /Gast-A/);
        assert.match(html, /Gast-B/);

        // 3. Fremder Browser: dessen Gastnotiz darf NICHT beim Login eines anderen landen.
        const fremd = await browser.newContext();
        const fp = await fremd.newPage();
        await gastnotizAnlegen(fp, 'Fremd-C');
        await fremd.close();
        await page.goto(base + '/notizen');
        assert.doesNotMatch(await page.content(), /Fremd-C/);

        // 4. Wiederherstellungscode: falscher Code scheitert, richtiger setzt Passwort zurück.
        await abmelden(page);
        await kontoSeite(page, '/konto/passwortzuruecksetzen');
        await page.locator('#Benutzername').fill(name);
        await page.locator('#Code').fill('AAAA-BBBB-CCCC-DDDD');
        await page.locator('#NeuesPasswort').fill(pw2);
        await page.locator('#PasswortWiederholung').fill(pw2);
        await page.getByRole('button', { name: 'Passwort zurücksetzen' }).click();
        assert.match(await page.content(), /Wiederherstellungscode ist falsch/);

        await page.locator('#Code').fill(code1.toLowerCase().replace(/-/g, ' ')); // Schreibweise egal
        await page.locator('#NeuesPasswort').fill(pw2);
        await page.locator('#PasswortWiederholung').fill(pw2);
        await page.getByRole('button', { name: 'Passwort zurücksetzen' }).click();
        await page.waitForURL(/wiederherstellungscode/i);
        const code2 = (await page.locator('#wcode').innerText()).trim();
        assert.notEqual(code2, code1);

        // Alter Code ist verbraucht, altes Passwort geht nicht mehr, neues schon.
        await abmelden(page);
        await kontoSeite(page, '/konto/passwortzuruecksetzen');
        await page.locator('#Benutzername').fill(name);
        await page.locator('#Code').fill(code1);
        await page.locator('#NeuesPasswort').fill(pw1);
        await page.locator('#PasswortWiederholung').fill(pw1);
        await page.getByRole('button', { name: 'Passwort zurücksetzen' }).click();
        assert.match(await page.content(), /Wiederherstellungscode ist falsch/);

        await kontoSeite(page, '/konto/login');
        await page.locator('#Benutzername').fill(name);
        await page.locator('#Passwort').fill(pw1);
        await page.getByRole('button', { name: 'Anmelden', exact: true }).click();
        assert.match(await page.content(), /Passwort ist falsch/);
        await page.locator('#Passwort').fill(pw2);
        await page.getByRole('button', { name: 'Anmelden', exact: true }).click();
        await page.waitForLoadState();
        await page.goto(base + '/notizen');
        assert.match(await page.content(), /Gast-B/);

        console.log('OK: Gastnotiz-Übernahme und Wiederherstellungscode funktionieren.');
    } finally {
        await browser.close();
    }
})().catch(e => { console.error(e); process.exit(1); });
