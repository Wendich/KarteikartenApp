// Real SDL callbacks + nonzero OpenSFX PCM caused by a native game UI click.
// No fake context, oscillator, test sound, or native test-only entry point.
const assert = require('node:assert/strict');
const http = require('node:http');
const fs = require('node:fs');
const path = require('node:path');
const { chromium, firefox } = require('playwright');
const root = path.resolve(__dirname, '../Karteikarten WebApp/wwwroot/spiele/openttd/engine');
const harness = `
window.errors = [];
window.Module = {
  arguments: ['-g'], canvas: document.getElementById('canvas'),
  locateFile: name => '/engine/' + name,
  printErr: message => errors.push(String(message)), setStatus: () => {},
  onAbort: message => { window.aborted = String(message); },
  onRuntimeInitialized: () => {
    window.ready = true;
    Module.openttdSetAudioEnabled(true).then(
      () => { window.earlyResult = { rejected: false }; },
      error => { window.earlyResult = { rejected: error instanceof Error, code: error.code }; }
    );
  }
};
document.getElementById('enable').onclick = async () => {
  window.audioResult = await Module.openttdSetAudioEnabled(true);
};
document.getElementById('mute').onclick = async () => {
  window.audioResult = await Module.openttdSetAudioEnabled(false);
};
// Observe the real gate without changing its signal or destination.
const createGain = AudioContext.prototype.createGain;
AudioContext.prototype.createGain = function () {
  const gain = createGain.call(this);
  window.realGain = gain;
  return gain;
};
const early = setInterval(() => {
  if (!Module.openttdAudioContext) return;
  clearInterval(early);
  Module.openttdSetAudioEnabled(true).then(
    result => { window.blockedResult = { rejected: false, result }; },
    error => { window.blockedResult = { rejected: error instanceof Error, code: error.code, state: error.state }; }
  );
}, 25);
`;
const server = http.createServer((req, res) => {
  res.setHeader('Content-Security-Policy', "default-src 'none'; script-src 'self' 'wasm-unsafe-eval'; connect-src 'self'; style-src 'none'; img-src 'self' data:");
  if (req.url === '/') {
    res.setHeader('Content-Type', 'text/html');
    res.end('<!doctype html><button id="enable">Ton aktivieren</button><button id="mute">Stumm</button><br><canvas id="canvas" tabindex="0" width="1024" height="768"></canvas><script src="/harness.js"></script><script src="/engine/openttd.js"></script>');
  } else if (req.url === '/harness.js') {
    res.setHeader('Content-Type', 'application/javascript');
    res.end(harness);
  } else if (/^\/engine\/openttd\.(js|wasm|data)$/.test(req.url)) {
    res.setHeader('Content-Type', req.url.endsWith('.js') ? 'application/javascript' : req.url.endsWith('.wasm') ? 'application/wasm' : 'application/octet-stream');
    fs.createReadStream(path.join(root, path.basename(req.url))).pipe(res);
  } else res.writeHead(404).end();
});
(async () => {
  let browser;
  try {
    await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
    const origin = `http://127.0.0.1:${server.address().port}`;
    browser = process.env.TEST_BROWSER === 'firefox'
      ? await firefox.launch({ headless: true })
      : await chromium.launch({ executablePath: '/usr/bin/chromium', headless: true,
        args: ['--autoplay-policy=document-user-activation-required'] });
    const context = await browser.newContext({ viewport: { width: 1200, height: 1000 } });
    const page = await context.newPage();
    const errors = [], external = [];
    page.on('pageerror', err => errors.push(err.message));
    page.on('request', req => { if (!req.url().startsWith(origin + '/')) external.push(req.url()); });
    await page.goto(origin);
    // Do not grant Playwright's synthetic evaluate activation while SDL starts.
    await page.waitForTimeout(10000);
    await page.waitForFunction(() => window.aborted || (window.ready && Module.openttdAudioContext), null, { timeout: 90000 });
    assert.equal(await page.evaluate(() => window.aborted), undefined);
    assert.deepEqual(await page.evaluate(() => window.earlyResult), { rejected: true, code: 'not-ready' });
    await page.waitForTimeout(5000);
    assert.equal(await page.evaluate(() => realGain.gain.value), 0, 'Initially muted even if SDL auto-resumes');
    const installed = await page.evaluate(() => {
      const sdl = Module.SDL2;
      window.pcm = { callbacks: 0, rawPeak: 0, outputPeak: 0 };
      const original = sdl.audio.scriptProcessorNode.onaudioprocess;
      sdl.audio.scriptProcessorNode.onaudioprocess = function (event) {
        original.call(this, event);
        pcm.callbacks++;
        for (let c = 0; c < event.outputBuffer.numberOfChannels; c++) {
          for (const sample of event.outputBuffer.getChannelData(c)) pcm.rawPeak = Math.max(pcm.rawPeak, Math.abs(sample));
        }
      };
      const analyser = sdl.audioContext.createAnalyser();
      analyser.fftSize = 256;
      realGain.connect(analyser);
      const samples = new Float32Array(analyser.fftSize);
      setInterval(() => {
        analyser.getFloatTimeDomainData(samples);
        for (const sample of samples) pcm.outputPeak = Math.max(pcm.outputPeak, Math.abs(sample));
      }, 5);
      return {
        sameContext: Module.openttdAudioContext === sdl.audioContext,
        soundSize: Module.FS.stat('/baseset/opensfx-1.0.3/opensfx.cat').size
      };
    });
    assert.equal(installed.sameContext, true);
    assert.ok(installed.soundSize > 1000000);
    // No browser activation yet: API may time out, but must never claim success.
    // Called by harness timer: Playwright page.evaluate itself grants activation!
    await page.waitForFunction(() => window.blockedResult);
    const blocked = await page.evaluate(() => window.blockedResult);
    assert.deepEqual(blocked, { rejected: true, code: 'blocked', state: 'suspended' }, 'Autoplay policy rejects non-gesture activation');
    assert.equal(await page.evaluate(() => realGain.gain.value), 0);
    async function toggle(id) {
      await page.evaluate(() => { window.audioResult = null; });
      await page.locator(id).click();
      await page.waitForFunction(() => window.audioResult !== null);
      return page.evaluate(() => window.audioResult);
    }
    async function nativeClick() {
      await page.waitForTimeout(250);
      await page.evaluate(() => { pcm.callbacks = 0; pcm.rawPeak = 0; pcm.outputPeak = 0; });
      // Native pause toolbar button: OpenTTD SndClickBeep -> SND_15_BEEP.
      await page.locator('#canvas').click({ position: { x: 15, y: 10 } });
      await page.waitForTimeout(450);
      return page.evaluate(() => ({ ...pcm }));
    }
    assert.deepEqual(await toggle('#enable'), { enabled: true, muted: false, state: 'running' });
    const audible = await nativeClick();
    assert.ok(audible.callbacks > 0 && audible.rawPeak > 0.0001, JSON.stringify(audible));
    assert.ok(audible.outputPeak > 0.0001, 'Real post-gain PCM: ' + JSON.stringify(audible));
    assert.equal((await toggle('#mute')).muted, true);
    const muted = await nativeClick();
    assert.ok(muted.callbacks > 0 && muted.rawPeak > 0.0001, 'Native sound still generated while gated');
    assert.equal(muted.outputPeak, 0, 'Post-gain samples must be silent');
    assert.equal((await toggle('#enable')).enabled, true);
    const restored = await nativeClick();
    assert.ok(restored.rawPeak > 0.0001 && restored.outputPeak > 0.0001);
    assert.deepEqual(errors, []);
    assert.deepEqual(external, []);
    console.log(JSON.stringify({ result: 'PASS', browser: process.env.TEST_BROWSER || 'chromium', blocked, audible, muted, restored }));
    await context.close();
  } finally {
    if (browser) await browser.close();
    await new Promise(resolve => server.close(resolve));
  }
})().catch(err => { console.error(err); process.exitCode = 1; });
