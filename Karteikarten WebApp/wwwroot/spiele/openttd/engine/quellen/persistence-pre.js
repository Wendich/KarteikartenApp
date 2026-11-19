/* Local integration supplement, GPL-2.0-only.
 * Registered after upstream pre.js: preRun callbacks execute in reverse order.
 * Callbacks stay optional for the embedding UI.
 * Refuse to run or write back an empty profile after an IDBFS restore failure.
 */
Module.arguments = Module.arguments || [];
Module.preRun = Module.preRun || [];
/* SDL 2.28.4 creates Module.SDL2 itself. Native sound-driver initialization
 * invokes this hook synchronously, before the first audio callback.
 * A real gain gate keeps output muted even if SDL's auto-resume hook runs.
 * Never create a substitute/silent AudioContext to report success. */
(function () {
  var context = null;
  var gain = null;
  var generation = 0;
  function failure(code) {
    var messages = {
      'not-ready': 'OpenTTD: Sound ist noch nicht bereit. Bitte erneut versuchen.',
      'blocked': 'OpenTTD: Ton konnte nicht aktiviert werden. Bitte erneut auf Ton aktivieren klicken.',
      'unavailable': 'OpenTTD: Audioausgabe ist nicht verfügbar.'
    };
    var error = new Error(messages[code]);
    error.code = code;
    error.state = context ? context.state : 'unavailable';
    return error;
  }
  Module['openttdAudioContext'] = null;
  Module['openttdInitializeAudio'] = function () {
    var sdl = Module['SDL2'];
    if (!sdl || !sdl.audioContext || !sdl.audio || !sdl.audio.scriptProcessorNode) return;
    if (context === sdl.audioContext && gain) return;
    context = sdl.audioContext;
    gain = context.createGain();
    gain.gain.value = 0;
    sdl.audio.scriptProcessorNode.disconnect();
    sdl.audio.scriptProcessorNode.connect(gain);
    gain.connect(context.destination);
    Module['openttdAudioContext'] = context;
  };
  Module['openttdSetAudioEnabled'] = async function (enable) {
    var request = ++generation;
    /* onRuntimeInitialized precedes native main. Re-check actual SDL readiness
     * on demand, but never invent a context or resolve before initialization. */
    if (!context || !gain) Module['openttdInitializeAudio']();
    if (!context || !gain) {
      throw failure('not-ready');
    }
    /* Close the gate first, including on rejected/timed-out resume requests. */
    gain.gain.value = 0;
    if (!enable) return { enabled: false, muted: true, state: context.state };
    if (context.state === 'closed') {
      throw failure('unavailable');
    }
    var timer;
    try {
      /* Invoke resume before yielding so the caller's user activation survives.
       * Some browsers leave the promise pending rather than rejecting it. */
      await Promise.race([
        context.resume(),
        new Promise(function (_, reject) {
          timer = setTimeout(function () { reject(new Error('blocked')); }, 1500);
        })
      ]);
    } catch (_) {
      throw failure('blocked');
    } finally {
      clearTimeout(timer);
    }
    if (request !== generation || context.state !== 'running') {
      throw failure('blocked');
    }
    gain.gain.value = 1;
    return { enabled: true, muted: false, state: context.state };
  };
})();
/* Direct join uses a fixed logical native address. Only its TCP stream can be
 * routed to an explicitly selected same-origin room. No public proxy, arbitrary
 * destination, content service, UDP discovery or credential-bearing URL. */
Module['openttdResolveWebSocketUrl'] = function (host, port, proto) {
  function denied() {
    /* EACCES = 2 in the pinned Emscripten/WASI errno ABI. */
    throw new FS.ErrnoError(2);
  }
  if (host !== '127.0.0.1' || Number(port) !== 3979 || proto !== 'tcp') denied();
  var configured = Module['openttdRoomWebSocketUrl'];
  if (typeof configured !== 'string' || !configured) denied();
  var endpoint;
  try {
    endpoint = new URL(configured, location.origin);
  } catch (_) {
    denied();
  }
  var expectedProtocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  if (endpoint.protocol === location.protocol) endpoint.protocol = expectedProtocol;
  if (endpoint.protocol !== expectedProtocol || endpoint.host !== location.host ||
      endpoint.username || endpoint.password || endpoint.search || endpoint.hash ||
      !/^\/spiele\/openttd\/raeume\/[0-9]{6}\/socket$/.test(endpoint.pathname)) denied();
  return endpoint.href;
};
[
  'onWarningFs', 'onExit', 'onBootstrap', 'onBootstrapFailed',
  'onBootstrapReload'
].forEach(function (name) {
  if (typeof Module[name] !== 'function') Module[name] = function () {};
});
Module.preRun.push(function () {
  function disableSurvey(path) {
    var before = FS.analyzePath(path).exists ? FS.readFile(path, { encoding: 'utf8' }) : '';
    var newline = before.includes('\r\n') ? '\r\n' : '\n';
    var found = false;
    /* Preserve unrelated sections/values verbatim, including their line endings.
     * Update all network sections so even duplicate legacy entries cannot opt in. */
    var after = before.replace(/^([ \t]*\[network\][^\r\n]*(?:\r?\n|$))([\s\S]*?)(?=^[ \t]*\[|(?![\s\S]))/gmi, function (_, header, body) {
      found = true;
      var setting = /^[ \t]*participate_survey[ \t]*=[^\r\n]*/gmi;
      if (setting.test(body)) {
        body = body.replace(setting, 'participate_survey = no');
      } else {
        if (!header.endsWith('\n')) header += newline;
        body = 'participate_survey = no' + newline + body;
      }
      return header + body;
    });
    if (!found) {
      after += (after && !after.endsWith('\n') ? newline : '') + '[network]' + newline + 'participate_survey = no' + newline;
    }
    if (after !== before) FS.writeFile(path, after);
  }
  var originalSyncfs = FS.syncfs;
  var restored = false;
  var blocked = false;
  FS.syncfs = function (populate, callback) {
    if (blocked || (!populate && !restored)) {
      var error = new Error('OpenTTD: persistenter Speicher nicht sicher geladen; Schreiben gesperrt.');
      if (callback) callback(error);
      return;
    }
    originalSyncfs.call(FS, populate, function (err) {
      if (populate && err) {
        blocked = true;
        var message = 'OpenTTD: Browser-Spielstände konnten nicht geladen werden. Start und Speichern wurden zum Schutz vorhandener Daten gesperrt.';
        if (Module.printErr) Module.printErr(message);
        if (Module.setStatus) Module.setStatus(message);
        if (Module.onAbort) Module.onAbort(message);
        /* Intentionally retain the upstream syncfs run dependency. */
        return;
      }
      if (populate) {
        restored = true;
        var config = '/home/web_user/.openttd/openttd.cfg';
        if (!FS.analyzePath(config).exists) {
          FS.writeFile(config, '[misc]\nlanguage = german.lng\n');
        }
        /* Upstream network_private_settings.ini: ask / no / yes.
         * LoadFromConfig migrates pre-private.cfg profiles from openttd.cfg,
         * so enforce only this preference in both representations. */
        disableSurvey(config);
        disableSurvey('/home/web_user/.openttd/private.cfg');
      }
      if (err) {
        if (Module.printErr) Module.printErr('OpenTTD: Persistieren des Spielstands fehlgeschlagen.');
        if (typeof Module.onPersistenceError === 'function') Module.onPersistenceError(err);
      }
      if (callback) callback(err);
    });
  };
});
