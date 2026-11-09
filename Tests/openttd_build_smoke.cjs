// Real engine-only smoke check. Uses the existing optional Playwright install.
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');
const root = path.resolve(__dirname, '../Karteikarten WebApp/wwwroot/spiele/openttd/engine');
const policy = "default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; connect-src 'self'; style-src 'none'; img-src 'self' data:";
const harness = `
window.errors = [];
window.Module = {
  arguments: location.search === '?load'
    ? ['-g', '/home/web_user/.openttd/save/imported.sav']
    : location.search === '?network' ? ['-n', '127.0.0.1:3979'] : ['-g'],
  openttdRoomWebSocketUrl: location.search === '?network'
    ? '/spiele/openttd/raeume/123456/socket' : undefined,
  canvas: document.getElementById('canvas'),
  locateFile: name => '/engine/' + name,
  printErr: message => window.errors.push(String(message)),
  onAbort: message => { window.aborted = String(message); },
  onRuntimeInitialized: () => { window.ready = true; },
  setStatus: () => {}
};
if (location.search === '?fail') {
  IDBFactory.prototype.open = function () {
    window.syncAttempts = (window.syncAttempts || 0) + 1;
    throw new Error('simulated IndexedDB failure');
  };
}`;
const server = http.createServer((req, res) => {
  res.setHeader('Content-Security-Policy', policy);
  const url = new URL(req.url, 'http://localhost');
  if (url.pathname === '/') {
    res.setHeader('Content-Type', 'text/html');
    res.end('<!doctype html><canvas id="canvas" tabindex="0" width="1024" height="768"></canvas><script src="/harness.js"></script><script src="/engine/openttd.js"></script>');
  } else if (url.pathname === '/harness.js') {
    res.setHeader('Content-Type', 'application/javascript');
    res.end(harness);
  } else if (/^\/engine\/openttd\.(js|wasm|data)$/.test(url.pathname)) {
    const extension = path.extname(url.pathname);
    res.setHeader('Content-Type', { '.js': 'application/javascript', '.wasm': 'application/wasm', '.data': 'application/octet-stream' }[extension]);
    fs.createReadStream(path.join(root, path.basename(url.pathname))).pipe(res);
  } else {
    res.writeHead(404).end();
  }
});
(async () => {
  let browser;
  try {
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const origin = `http://127.0.0.1:${server.address().port}`;
    browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || '/usr/bin/chromium', headless: true });
    const context = await browser.newContext();
    const page = await context.newPage();
    const pageErrors = [];
    const external = [];
    page.on('pageerror', err => pageErrors.push(err.message));
    await context.route('**/*', route => {
      if (!route.request().url().startsWith(origin + '/')) {
        external.push(route.request().url());
        return route.abort();
      }
      return route.continue();
    });
    await page.goto(origin);
    await page.waitForFunction(() => window.ready || window.aborted, null, { timeout: 90000 });
    assert.equal(await page.evaluate(() => window.aborted), undefined);
    await page.waitForTimeout(3000);
    await page.locator('canvas').click({ position: { x: 10, y: 100 } });
    await page.keyboard.press('Backquote');
    await page.waitForTimeout(500);
    await page.keyboard.type('save engine-smoke', { delay: 50 });
    await page.keyboard.press('Enter');
    try {
      await page.waitForFunction(() => Module.FS.analyzePath('/home/web_user/.openttd/save/engine-smoke.sav').exists, null, { timeout: 30000 });
    } catch (error) {
      console.error(await page.evaluate(() => ({ errors: window.errors, saves: Module.FS.readdir('/home/web_user/.openttd/save') })));
      await page.screenshot({ path: '/tmp/openttd-engine-smoke.png' });
      throw error;
    }
    const nativeSave = await page.evaluate(async () => {
      const bytes = Module.FS.readFile('/home/web_user/.openttd/save/engine-smoke.sav');
      Module.FS.writeFile('/home/web_user/.openttd/save/imported.sav', bytes);
      const digest = Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))).map(v => v.toString(16).padStart(2, '0')).join('');
      return { size: bytes.length, magic: String.fromCharCode(...bytes.slice(0, 4)), sha256: digest };
    });
    assert.ok(nativeSave.size > 10000, 'A real generated world must produce a substantial save');
    assert.ok(['OTTX', 'OTTZ', 'OTTN'].includes(nativeSave.magic));
    const state = await page.evaluate(async () => {
      const fs = Module.FS;
      const config = fs.readFile('/home/web_user/.openttd/openttd.cfg', { encoding: 'utf8' });
      const privateConfig = fs.readFile('/home/web_user/.openttd/private.cfg', { encoding: 'utf8' });
      const sample = Array.from(document.querySelector('canvas').getContext('2d').getImageData(0, 0, 640, 480).data);
      fs.mkdirTree('/home/web_user/.openttd/save/autosave');
      fs.writeFile('/home/web_user/.openttd/save/autosave/engine-smoke.bin', new Uint8Array([0, 127, 128, 255]));
      // Mark an existing profile to verify that the default config never overwrites it.
      fs.writeFile('/home/web_user/.openttd/openttd.cfg', '[misc]\nlanguage = english.lng\n[network]\nparticipate_survey = ask\n[version]\nini_version = 7\n');
      fs.writeFile('/home/web_user/.openttd/private.cfg', '; Keep this comment\r\n[network]\r\nclient_name = SurveyTest\r\nparticipate_survey = yes\r\n');
      await new Promise((resolve, reject) => fs.syncfs(false, err => err ? reject(err) : resolve()));
      return {
        config, privateConfig, german: fs.stat('/lang/german.lng').size,
        english: fs.stat('/lang/english.lng').size,
        graphics: fs.stat('/baseset/opengfx-7.1/ogfx1_base.grf').size,
        rendered: sample.some((v, i) => i % 4 !== 3 && v !== 0),
        errors: window.errors
      };
    });
    assert.match(state.config, /language\s*=\s*german.lng/);
    assert.match(state.config, /\[network\]\nparticipate_survey = no\n/);
    assert.equal(state.privateConfig, '[network]\nparticipate_survey = no\n');
    assert.ok(state.german && state.english && state.graphics);
    assert.ok(state.rendered, 'The actual SDL canvas must contain rendered pixels');
    await page.goto(origin + '/?load');
    await page.waitForFunction(() => window.ready || window.aborted, null, { timeout: 90000 });
    assert.equal(await page.evaluate(() => window.aborted), undefined);
    const restored = await page.evaluate(async () => {
      const bytes = Module.FS.readFile('/home/web_user/.openttd/save/imported.sav');
      const digest = Array.from(new Uint8Array(await crypto.subtle.digest('SHA-256', bytes))).map(v => v.toString(16).padStart(2, '0')).join('');
      return {
        bytes: Array.from(Module.FS.readFile('/home/web_user/.openttd/save/autosave/engine-smoke.bin')),
        config: Module.FS.readFile('/home/web_user/.openttd/openttd.cfg', { encoding: 'utf8' }),
        privateConfig: Module.FS.readFile('/home/web_user/.openttd/private.cfg', { encoding: 'utf8' }),
        importedSaveSha256: digest
      };
    });
    assert.deepEqual(restored.bytes, [0, 127, 128, 255]);
    assert.match(restored.config, /language\s*=\s*english.lng/);
    assert.equal(restored.config, '[misc]\nlanguage = english.lng\n[network]\nparticipate_survey = no\n[version]\nini_version = 7\n');
    assert.equal(restored.privateConfig, '; Keep this comment\r\n[network]\r\nclient_name = SurveyTest\r\nparticipate_survey = no\r\n');
    assert.equal(restored.importedSaveSha256, nativeSave.sha256);
    await page.waitForTimeout(3000);
    await page.locator('canvas').click({ position: { x: 10, y: 100 } });
    await page.keyboard.press('Backquote');
    await page.waitForTimeout(500);
    await page.keyboard.type('save engine-after-import', { delay: 50 });
    await page.keyboard.press('Enter');
    await page.waitForFunction(() => Module.FS.analyzePath('/home/web_user/.openttd/save/engine-after-import.sav').exists, null, { timeout: 30000 });
    const policyChecks = await page.evaluate(() => {
      const resolve = Module.openttdResolveWebSocketUrl;
      const previous = Module.openttdRoomWebSocketUrl;
      function denied(host, port, proto, url) {
        Module.openttdRoomWebSocketUrl = url;
        try { resolve(host, port, proto); return false; }
        catch (error) { return error.errno === 2; }
      }
      const room = '/spiele/openttd/raeume/123456/socket';
      const checks = [
        denied('127.0.0.1', 3979, 'tcp', undefined),
        denied('external.example', 3979, 'tcp', room),
        denied('127.0.0.1', 3980, 'tcp', room),
        denied('127.0.0.1', 3979, 'udp', room),
        denied('content.openttd.org', 3978, 'tcp', room),
        denied('127.0.0.1', 3979, 'tcp', 'wss://external.example' + room),
        denied('127.0.0.1', 3979, 'tcp', room + '?token=forbidden'),
        denied('127.0.0.1', 3979, 'tcp', room + '#fragment'),
        denied('127.0.0.1', 3979, 'tcp', '/another/socket'),
        denied('127.0.0.1', 3979, 'tcp', 'ws://user:pass@' + location.host + room)
      ];
      Module.openttdRoomWebSocketUrl = room;
      const allowed = resolve('127.0.0.1', 3979, 'tcp');
      Module.openttdRoomWebSocketUrl = previous;
      return { checks, allowed, subprotocol: Module.websocket.subprotocol };
    });
    assert.ok(policyChecks.checks.every(Boolean), 'Only the explicitly selected same-origin room TCP stream is permitted');
    assert.equal(policyChecks.allowed, origin.replace('http:', 'ws:') + '/spiele/openttd/raeume/123456/socket');
    assert.equal(policyChecks.subprotocol, null);
    const socketUrls = [];
    let receivePacket;
    const firstPacket = new Promise(resolve => { receivePacket = resolve; });
    await page.routeWebSocket(/.*/, socket => {
      socketUrls.push(socket.url());
      socket.onMessage(message => receivePacket(Buffer.from(message)));
    });
    await page.goto(origin + '/?network');
    let timer;
    const packet = await Promise.race([
      firstPacket,
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('Native direct join did not send a WebSocket packet')), 30000); })
    ]).finally(() => clearTimeout(timer));
    assert.ok(packet.length >= 3, 'The actual native network client must send a binary packet');
    assert.equal(packet.readUInt16LE(0), packet.length, 'Native initial packet framing must be intact');
    assert.deepEqual(socketUrls, [policyChecks.allowed]);
    await page.goto(origin + '/?fail');
    await page.waitForFunction(() => window.aborted, null, { timeout: 90000 });
    assert.match(await page.evaluate(() => window.aborted), /gesperrt/);
    assert.equal(await page.evaluate(() => Boolean(window.ready)), false);
    assert.equal(await page.evaluate(() => window.syncAttempts), 1);
    const blocked = await page.evaluate(() => new Promise(resolve => Module.FS.syncfs(false, err => resolve(Boolean(err)))));
    assert.equal(blocked, true);
    assert.equal(await page.evaluate(() => window.syncAttempts), 1, 'No write reaches IDBFS after restore failure');
    assert.deepEqual(pageErrors, []);
    assert.deepEqual(external, [], 'Single-player startup must not need external services');
    console.log(JSON.stringify({ result: 'PASS', csp: policy, nativeSave, state, restored, directJoin: { socketUrls, firstPacketBytes: packet.length, policyChecks }, idbfsFailure: 'start and writes blocked', pageErrors, external }, null, 2));
  } finally {
    if (browser) await browser.close();
    await new Promise(resolve => server.close(resolve));
  }
})().catch(err => { console.error(err); process.exitCode = 1; });
