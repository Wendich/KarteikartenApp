const { chromium } = require('playwright');
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs/promises');
const os = require('node:os');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const crypto = require('node:crypto');

(async () => {
    const root = path.resolve(__dirname, '..');
    const app = path.join(root, 'Karteikarten WebApp');
    const temporary = await fs.mkdtemp(path.join(os.tmpdir(), 'blueprinthub-umami-test-'));
    // Einen freien Port holen, statt die 5108 festzuschreiben: bliebe aus einem
    // abgebrochenen Lauf eine Test-App stehen, redete der naechste Lauf mit der falschen App
    // und lief in Zeitgrenzen, statt den Grund zu nennen.
    const freierPort = async () => {
        const horcher = http.createServer();
        await new Promise(resolve => horcher.listen(0, '127.0.0.1', resolve));
        const port = horcher.address().port;
        await new Promise(resolve => horcher.close(resolve));
        return port;
    };
    const base = 'http://127.0.0.1:' + await freierPort();
    const website = '8a2388e4-91ca-4c04-83e2-56246b173bd7';
    const sends = [];
    let mode = 'ok';
    const stubFehler = [];
    const stub = http.createServer(async (req, res) => {
      try {
        const chunks = [];
        for await (const chunk of req) chunks.push(chunk);
        const body = chunks.length ? JSON.parse(Buffer.concat(chunks).toString()) : null;
        // Nur Grundlage zum Zerlegen des Pfades – der echte Port steht in stubUrl.
        const url = new URL(req.url, 'http://127.0.0.1');
        res.setHeader('Content-Type', 'application/json');
        if (url.pathname === '/api/send') {
            sends.push({ body, headers: req.headers });
            res.end('{}');
            return;
        }
        if (url.pathname === '/api/auth/login') {
            assert.deepEqual(body, { username: 'test-statistik', password: 'synthetic-test-password' });
            if (mode === 'offline') {
                res.writeHead(503).end('{}');
            } else {
                res.end(JSON.stringify({ token: 'synthetic-test-token' }));
            }
            return;
        }
        assert.equal(req.headers.authorization, 'Bearer synthetic-test-token');
        assert.ok(url.pathname.startsWith('/api/websites/' + website + '/'));
        const start = Number(url.searchParams.get('startAt'));
        const end = Number(url.searchParams.get('endAt'));
        assert.ok(start > 0 && end > start);
        if (url.pathname.endsWith('/stats')) {
            // „comparison“ ist der gleich lange Zeitraum davor – daraus macht die Seite
            // „▲ 100 % gegenueber den 30 Tagen davor“.
            res.end(JSON.stringify(mode === 'malformed' ? { visitors: 1 } :
                { pageviews: 42, visitors: 12, visits: 17, bounces: 4, totaltime: 123,
                  comparison: { pageviews: 21, visitors: 6, visits: 9, bounces: 2, totaltime: 60 } }));
            return;
        }
        // Die Zeitreihe: Umami gibt zwei Listen zurueck, „pageviews“ und „sessions“.
        if (url.pathname.endsWith('/pageviews')) {
            assert.ok(['day', 'hour'].includes(url.searchParams.get('unit')),
                'Die Zeitreihe muss stunden- oder tageweise abgefragt werden.');
            res.end(JSON.stringify({
                pageviews: [{ x: '2026-12-10T00:00:00Z', y: 25 }, { x: '2026-12-11T00:00:00Z', y: 17 }],
                sessions: [{ x: '2026-12-10T00:00:00Z', y: 9 }, { x: '2026-12-11T00:00:00Z', y: 8 }]
            }));
            return;
        }
        // Nur diese Auswertungen darf die Seite abfragen – alles Weitere (Stadt, Region)
        // waere bei so kleinen Zahlen schon fast eine Namensnennung.
        const beispiel = {
            path: '/', entry: '/', exit: '/info', referrer: 'duckduckgo.com',
            browser: 'Chrome', os: 'Linux', device: 'desktop', country: 'DE'
        };
        const typ = url.searchParams.get('type');
        assert.ok(Object.hasOwn(beispiel, typ), 'Unerwartete Auswertung: ' + typ);
        res.end(JSON.stringify([{ x: beispiel[typ], y: 42 }]));
      } catch (fehler) {
        // Gemerkt und am Ende gemeldet – hier geworfen wuerde es den Prozess umbringen,
        // bevor das finally die Test-App beendet.
        stubFehler.push(req.url + ': ' + fehler.message);
        if (!res.writableEnded) res.writeHead(500).end('{}');
      }
    });
    let child;
    let browser;
    const output = [];
    try {
        await new Promise((resolve, reject) => {
            stub.once('error', reject);
            // Port 0 = einen freien nehmen. Fest auf 3000 ging nicht: dort lauscht auf
            // diesem Server das echte Umami, der Test scheiterte dann an EADDRINUSE.
            stub.listen(0, '127.0.0.1', resolve);
        });
        const stubUrl = 'http://127.0.0.1:' + stub.address().port + '/';
        child = spawn('dotnet', ['bin/Debug/net10.0/Karteikarten WebApp.dll'], {
            cwd: app,
            env: {
                ...process.env, ASPNETCORE_ENVIRONMENT: 'Development', ASPNETCORE_URLS: base,
                ConnectionStrings__DefaultConnection: 'Data Source=' + path.join(temporary, 'test.sqlite'),
                Umami__Aktiv: 'true', Umami__BasisUrl: stubUrl,
                Umami__Domain: '127.0.0.1', Umami__WebsiteId: website,
                Umami__Benutzername: 'test-statistik', Umami__Passwort: 'synthetic-test-password'
            },
            stdio: ['ignore', 'pipe', 'pipe']
        });
        child.stdout.on('data', data => output.push(data.toString()));
        child.stderr.on('data', data => output.push(data.toString()));
        for (let i = 0; ; i++) {
            try {
                const response = await fetch(base);
                if (response.ok) break;
            } catch (error) {
                if (child.exitCode !== null || i >= 60) throw new Error('Testapp nicht bereit: ' + output.join(''));
            }
            if (i >= 60) throw new Error('Testapp-Startzeit überschritten.');
            await new Promise(resolve => setTimeout(resolve, 500));
        }
        browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });

        // Der Link „Statistiken“ steht im eingeklappten Menue „Einstellungen“. Verborgene
        // Elemente zaehlt Playwright nicht mit, darum erst aufklappen – sonst stand hier
        // immer 0, auch fuer ADM.
        const statistikLinks = async (seite) => {
            const knopf = seite.locator('#einstellungen-knopf');
            if (await knopf.count() === 1 && !await seite.locator('#einstellungen-menue').isVisible()) {
                await knopf.click();
                await seite.locator('#einstellungen-menue').waitFor({ state: 'visible' });
            }
            return await seite.getByRole('link', { name: 'Statistiken', exact: true }).count();
        };
        const guest = await browser.newContext();
        const page = await guest.newPage();
        const erfasst = page.waitForResponse(r => r.url().endsWith('/statistik/erfassen') && r.status() === 204);
        await page.goto(base + '/?q=geheimerSuchtext#geheimesFragment');
        await erfasst;
        assert.equal(await statistikLinks(page), 0, 'Ein Gast darf den Link nicht sehen.');
        assert.equal(sends.length, 1);
        assert.deepEqual(sends[0].body, {
            type: 'event',
            payload: {
                website, hostname: '127.0.0.1', url: '/', title: 'Karteikarten anlegen',
                ip: '127.0.0.1', userAgent: await page.evaluate(() => navigator.userAgent)
            }
        });
        assert.equal(sends[0].headers.cookie, undefined);
        for (const route of ['/notizen/neu', '/notizen/geteilt/secret-token', '/konto/login']) {
            await page.goto(base + route);
            assert.equal(await page.locator('script[src*="umami-statistik"]').count(), 0, route);
        }
        const anon = await guest.request.get(base + '/statistik', { maxRedirects: 0 });
        assert.equal(anon.status(), 302);
        assert.match(anon.headers().location, /konto\/login/i);
        const before = sends.length;
        const send = async (data, extra = {}) => guest.request.post(base + '/statistik/erfassen', {
            headers: { Origin: base, ...extra }, data
        });
        assert.equal((await send({ seite: '/notizen/geteilt/secret-token' })).status(), 400);
        assert.equal((await send({ seite: '/?q=privat' })).status(), 400);
        assert.equal((await send({ seite: '/' }, { Origin: 'https://fremde-seite.example' })).status(), 403);
        assert.equal((await send({ seite: '/' }, { DNT: '1' })).status(), 204);
        assert.equal((await send({ seite: '/' }, { 'Sec-GPC': '1' })).status(), 204);
        assert.equal(sends.length, before);
        assert.equal((await send({ seite: '/', inhalt: 'x'.repeat(2048) })).status(), 413);
        const chunkStatus = await new Promise((resolve, reject) => {
            const req = http.request(base + '/statistik/erfassen', {
                method: 'POST', headers: { Origin: base, 'Content-Type': 'application/json', 'Transfer-Encoding': 'chunked' }
            }, res => {
                res.resume();
                res.on('end', () => resolve(res.statusCode));
            });
            req.on('error', reject);
            req.end(JSON.stringify({ seite: '/', inhalt: 'x'.repeat(2048) }));
        });
        assert.equal(chunkStatus, 413);
        // Die beiden Musikreiter sind erlaubt – weitergegeben wird nur der Name der Seite,
        // nie eine Beschreibung, ein Liedtext oder eine hochgeladene Datei.
        for (const [seite, titel] of [['/musik', 'Musik erzeugen'], ['/liedumbau', 'Lied umbauen']]) {
            assert.equal((await send({ seite })).status(), 204,
                'Die Seite soll erfasst werden dürfen: ' + seite);
            assert.equal(sends.at(-1).body.payload.url, seite);
            assert.equal(sends.at(-1).body.payload.title, titel);
        }

        await send({ seite: '/spiele/uno', token: 'privat', ip: 'spoofed', title: 'privater Titel' });
        assert.equal(sends.at(-1).body.payload.url, '/spiele/uno');
        assert.equal(sends.at(-1).body.payload.title, 'Farbspiel');
        assert.equal(JSON.stringify(sends.at(-1)).includes('spoofed'), false);
        assert.equal(JSON.stringify(sends.at(-1)).includes('privater Titel'), false);
        console.log('OK: Nur erlaubte Seiten; keine Inhalte, Querys, Fragmente, Tokens oder Cookies. Origin, DNT/GPC und Größenlimit geprüft.');

        const dnt = await browser.newContext();
        await dnt.addInitScript(() => Object.defineProperty(navigator, 'doNotTrack', { get: () => '1' }));
        const dntPage = await dnt.newPage();
        const dntRequests = [];
        dntPage.on('request', r => { if (r.url().endsWith('/statistik/erfassen')) dntRequests.push(r.url()); });
        await dntPage.goto(base);
        await dntPage.waitForLoadState('networkidle');
        assert.equal(dntRequests.length, 0);
        await dnt.close();
        console.log('OK: Browser mit Do Not Track sendet keine Statistik-Anfrage.');

        async function account(name) {
            const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } });
            const p = await context.newPage();
            await p.goto(base + '/konto/registrieren');
            const password = crypto.randomBytes(24).toString('hex');
            await p.locator('#Benutzername').fill(name);
            await p.locator('#Passwort').fill(password);
            await p.locator('#PasswortWiederholung').fill(password);
            await p.getByRole('button', { name: 'Registrieren', exact: true }).click();
            await p.waitForURL('**/konto/wiederherstellungscode');
            return { context, p };
        }
        for (const name of ['normaler-testnutzer', 'adm']) {
            const { context, p } = await account(name);
            const response = await p.goto(base + '/statistik');
            assert.equal(response.status(), 403, name);
            assert.equal((await p.content()).includes('synthetic-test-token'), false);
            await p.goto(base + '/stapel/neu');
            assert.equal(await statistikLinks(p), 0, 'Nur ADM darf den Link sehen: ' + name);
            await context.close();
        }
        const { context: admin, p } = await account('ADM');
        const success = await p.goto(base + '/statistik?tage=30');
        assert.equal(success.status(), 200);
        await p.getByRole('heading', { name: 'Website-Statistiken', exact: true }).waitFor();
        assert.match(await p.locator('main').innerText(), /42/);

        // Die erweiterte Auswertung: Vergleich mit dem Zeitraum davor, Zeitreihe und alle
        // Aufschluesselungen. Staedte und Regionen stehen absichtlich nicht dabei.
        const tafel = await p.locator('main').innerText();
        assert.match(tafel, /▲\s*100 % gegenüber den 30 Tagen davor/,
            'Der Vergleich mit dem Zeitraum davor fehlt.');
        assert.match(tafel, /Seiten je Besuch/);
        assert.match(tafel, /Absprungrate/);
        assert.match(tafel, /10\.12\.2026/, 'Der Verlauf zeigt keine Tage.');
        for (const titel of ['Verlauf', 'Einstiegsseiten', 'Ausstiegsseiten',
                             'Woher die Besucher kamen', 'Länder', 'Geräte',
                             'Betriebssysteme', 'Browser']) {
            assert.equal(await p.getByRole('heading', { name: titel, exact: true }).count(), 1,
                'Abschnitt fehlt: ' + titel);
        }
        for (const verboten of ['Städte', 'Regionen']) {
            assert.equal(await p.getByRole('heading', { name: verboten, exact: true }).count(), 0,
                'Dieser Abschnitt soll es nicht geben: ' + verboten);
        }
        assert.equal(await statistikLinks(p), 1, 'ADM fehlt der Link zur Statistik.');
        assert.equal(await p.locator('script[src*="umami-statistik"]').count(), 0);
        assert.match((await admin.request.get(base + '/statistik')).headers()['cache-control'], /no-store/);
        assert.equal((await admin.request.get(base + '/statistik?tage=999')).status(), 400);
        for (const secret of ['synthetic-test-token', 'synthetic-test-password', 'test-statistik']) {
            assert.equal((await p.content()).includes(secret), false);
        }
        mode = 'offline';
        assert.equal((await p.goto(base + '/statistik')).status(), 503);
        await p.getByRole('alert').filter({ hasText: 'nicht erreichbar' }).waitFor();
        mode = 'malformed';
        assert.equal((await p.goto(base + '/statistik')).status(), 503);
        await admin.close();
        await guest.close();
        assert.deepEqual(stubFehler, [], 'Der Umami-Ersatz hat etwas Unerwartetes bekommen.');
        console.log('OK: Ausschließlich ADM zugelassen; Datenform, No-Store, Fehlerstatus und keine Zugangsdaten im HTML geprüft.');
    } finally {
        if (browser) await browser.close();
        if (child && child.exitCode === null) {
            const ended = once(child, 'exit');
            child.kill('SIGTERM');
            await ended;
        }
        if (stub.listening) await new Promise(resolve => stub.close(resolve));
        await fs.rm(temporary, { recursive: true, force: true });
    }
})().catch(error => {
    console.error(error);
    process.exitCode = 1;
});
