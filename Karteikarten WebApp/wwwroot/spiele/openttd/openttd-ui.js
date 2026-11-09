/* BlueprintHub OpenTTD browser shell – GPL-2.0-or-later. */
(() => {
    'use strict';
    const root = '/home/web_user/.openttd/save';
    const engine = '/spiele/openttd/engine/';
    const maxImport = 128 * 1024 * 1024;
    const element = id => document.getElementById(id);
    const start = element('start');
    const status = element('status');
    const canvas = element('canvas');
    const saves = element('saves');
    const importInput = element('import');
    const refresh = element('refresh');
    const exportButton = element('export');
    const fullscreen = element('fullscreen');
    const sound = element('sound');
    let audioEnabled = false;
    let audioBusy = false;
    const room = new URL(location.href).searchParams.get('raum');
    const player = new URLSearchParams(location.hash.slice(1)).get('name') || 'Spieler';
    let phase = 'idle';
    let busy = false;
    let fileSystem;
    window.BlueprintOpenTtdUi = Object.freeze({
        istGestartet: () => phase === 'ready' || phase === 'loading',
        verlassen: () => { phase = 'leaving'; controls(); }
    });

    function report(message, error = false) {
        status.textContent = message;
        status.dataset.error = String(error);
    }

    function controls() {
        const disabled = phase !== 'ready' || busy;
        refresh.disabled = disabled;
        importInput.disabled = disabled;
        saves.disabled = disabled || saves.options.length === 0;
        exportButton.disabled = disabled || !saves.value;
        fullscreen.disabled = phase !== 'ready' || !document.fullscreenEnabled;
        sound.disabled = phase !== 'ready' || audioBusy;
    }

    function failed(message) {
        phase = 'failed';
        report(message + ' Lade die Seite neu, um es erneut zu versuchen.', true);
        controls();
    }

    function listSaves() {
        const previous = saves.value;
        const files = [];
        function visit(directory, prefix = '') {
            for (const name of fileSystem.readdir(directory)) {
                if (name === '.' || name === '..') continue;
                const path = directory + '/' + name;
                const relative = prefix + name;
                const stat = fileSystem.stat(path);
                if (fileSystem.isDir(stat.mode)) visit(path, relative + '/');
                else if (fileSystem.isFile(stat.mode) && /\.sav$/i.test(name)) {
                    files.push({ name: relative, size: stat.size });
                }
            }
        }
        fileSystem.mkdirTree(root);
        visit(root);
        files.sort((a, b) => a.name.localeCompare(b.name, 'de'));
        saves.replaceChildren();
        for (const file of files) {
            const option = document.createElement('option');
            option.value = file.name;
            option.textContent = `${file.name} (${(file.size / 1024).toLocaleString('de-DE', { maximumFractionDigits: 1 })} KiB)`;
            saves.append(option);
        }
        if (files.some(file => file.name === previous)) saves.value = previous;
        controls();
        return files.length;
    }

    function selectedPath() {
        const parts = saves.value.split('/');
        if (!saves.value || parts.some(part => !part || part === '.' || part === '..')
            || saves.value.includes('\\') || !/\.sav$/i.test(saves.value)) {
            throw new Error('Bitte einen gültigen Spielstand aus der Liste auswählen.');
        }
        return root + '/' + saves.value;
    }

    async function operation(action) {
        if (phase !== 'ready' || busy) return;
        busy = true;
        controls();
        try {
            await action();
        } catch (error) {
            console.error('OpenTTD-Dateiaktion fehlgeschlagen:', error);
            report(error instanceof Error ? error.message : 'Die Dateiaktion ist fehlgeschlagen.', true);
        } finally {
            busy = false;
            controls();
        }
    }

    function runtimeReady() {
        try {
            fileSystem = window.Module.FS;
            if (!fileSystem) throw new Error('Die Spielversion stellt keinen Dateizugriff bereit.');
            if (room) {
                for (const filename of ['openttd.cfg', 'private.cfg']) {
                    const path = '/home/web_user/.openttd/' + filename;
                    let config = fileSystem.analyzePath(path).exists
                        ? fileSystem.readFile(path, { encoding: 'utf8' }) : '';
                    const section = /^(\[network\][^\n]*\n)([\s\S]*?)(?=^\[|(?![\s\S]))/mi;
                    if (section.test(config)) {
                        config = config.replace(section, (_, header, body) => header
                            + body.replace(/^client_name\s*=.*\r?\n?/gmi, '')
                            + (body && !body.endsWith('\n') ? '\n' : '') + `client_name = ${player}\n`);
                    } else config += `\n[network]\nclient_name = ${player}\n`;
                    fileSystem.writeFile(path, config);
                }
            }
            // Auch interne Spiel-Speichervorgänge laufen über diese eine IDBFS-Warteschlange.
            const originalSync = fileSystem.syncfs.bind(fileSystem);
            const queue = [];
            let syncing = false;
            function nextSync() {
                if (syncing || queue.length === 0) return;
                syncing = true;
                const { populate, callback } = queue.shift();
                originalSync(populate, error => {
                    syncing = false;
                    if (error) report('Browserspeicherung fehlgeschlagen. Exportiere deinen Spielstand als Datei.', true);
                    try { callback(error); } finally { nextSync(); }
                });
            }
            fileSystem.syncfs = (populate, callback) => {
                queue.push({ populate, callback });
                nextSync();
            };
            phase = 'ready';
            const count = listSaves();
            report(room
                ? `Spiel bereit. OpenTTD verbindet sich mit Raum ${room}; wähle oder gründe danach ein Unternehmen.`
                : `Spiel bereit. ${count} lokale Spielstände gefunden. Zum Spielen ins Spielfeld klicken.`);
            canvas.focus();
            controls();
        } catch (error) {
            console.error('OpenTTD-Initialisierung fehlgeschlagen:', error);
            failed('Der lokale Spielstandspeicher konnte nicht geöffnet werden.');
        }
    }

    async function launch() {
        phase = 'loading';
        start.disabled = true;
        report('OpenTTD wird geladen. Der erste Start kann etwas dauern …');
        let version;
        try {
            const response = await fetch(engine + 'buildinfo.txt', {
                cache: 'no-store', credentials: 'omit', signal: AbortSignal.timeout(15000)
            });
            if (!response.ok) throw new Error('Das Spielpaket ist nicht vollständig verfügbar.');
            const info = await response.text();
            if (!info.trim()) throw new Error('Die Versionsinformation des Spielpakets fehlt.');
            const hash = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(info));
            version = [...new Uint8Array(hash)].map(byte => byte.toString(16).padStart(2, '0')).join('');
        } catch (error) {
            console.error('OpenTTD-Version konnte nicht geprüft werden:', error);
            failed(error instanceof Error ? error.message : 'Die Spielversion konnte nicht geprüft werden.');
            return;
        }
        const asset = path => engine + path + '?build=' + version;
        window.Module = {
            canvas,
            locateFile: asset,
            onRuntimeInitialized: runtimeReady,
            onAbort: reason => failed('Das Spiel wurde abgebrochen: ' + String(reason)),
            setStatus: message => {
                if (phase === 'loading') report(message ? 'OpenTTD lädt: ' + message : 'OpenTTD startet …');
            },
            print: message => console.info('OpenTTD:', message),
            printErr: message => console.error('OpenTTD:', message)
        };
        if (room) {
            const socket = new URL(`/spiele/openttd/raeume/${room}/socket`, location.origin);
            socket.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
            window.Module.arguments = ['-n', '127.0.0.1:3979'];
            window.Module.blueprintHub = { spielerName: player, socketUrl: socket.href };
            window.Module.openttdRoomWebSocketUrl = socket.href;
        }
        const script = document.createElement('script');
        script.src = asset('openttd.js');
        script.addEventListener('error', () => failed('Die Spieldateien konnten nicht geladen werden.'));
        document.body.append(script);
    }

    start.addEventListener('click', () => {
        if (phase !== 'idle') return;
        if (!window.WebAssembly || !window.indexedDB || !navigator.locks) {
            report('Dieser Browser unterstützt den benötigten lokalen Spielspeicher nicht. Bitte aktuelles Firefox oder Chrome verwenden.', true);
            return;
        }
        start.disabled = true;
        navigator.locks.request('blueprinthub-openttd', { ifAvailable: true }, async lock => {
            if (!lock) {
                report('OpenTTD läuft bereits in einem anderen Tab. Schließe ihn zuerst und starte dann hier erneut.', true);
                start.disabled = false;
                return;
            }
            if (room) {
                phase = 'checking';
                report('Der Mehrspielerraum wird geprüft …');
                try {
                    const response = await fetch('/spiele/openttd/raeume/' + room, {
                        credentials: 'omit', signal: AbortSignal.timeout(15000)
                    });
                    if (!response.ok) throw new Error('Der Raum ist nicht mehr verfügbar oder der Spielserver antwortet nicht.');
                    const info = await response.json();
                    if (info.code !== room) throw new Error('Der Spielserver hat einen anderen Raum zurückgegeben.');
                } catch (error) {
                    console.error('OpenTTD-Raumprüfung fehlgeschlagen:', error);
                    failed(error instanceof Error ? error.message : 'Der Raum konnte nicht geprüft werden.');
                    return;
                }
            }
            await launch();
            return new Promise(() => {});
        }).catch(error => {
            console.error('OpenTTD-Tab-Sperre fehlgeschlagen:', error);
            failed('Der exklusive Zugriff auf die lokalen Spielstände ist fehlgeschlagen.');
        });
    });

    refresh.addEventListener('click', () => operation(() => {
        report(`${listSaves()} lokale Spielstände gefunden. Zum Exportieren eine Datei auswählen.`);
    }));
    saves.addEventListener('change', controls);
    exportButton.addEventListener('click', () => operation(() => {
        const path = selectedPath();
        const bytes = fileSystem.readFile(path);
        if (!bytes.length) throw new Error('Der Spielstand ist leer und kann nicht exportiert werden.');
        const url = URL.createObjectURL(new Blob([bytes], { type: 'application/octet-stream' }));
        const anchor = document.createElement('a');
        anchor.href = url;
        anchor.download = saves.value.split('/').pop();
        document.body.append(anchor);
        anchor.click();
        anchor.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60000);
        report('Der Spielstand wurde zum Herunterladen bereitgestellt. Bewahre die .sav-Datei sicher auf.');
    }));

    importInput.addEventListener('change', () => {
        const file = importInput.files[0];
        importInput.value = '';
        if (!file) return;
        operation(async () => {
            if (!/\.sav$/i.test(file.name) || file.size === 0 || file.size > maxImport) {
                throw new Error('Bitte eine nicht leere .sav-Datei bis 128 MiB auswählen.');
            }
            const original = file.name.replace(/[/\\\u0000-\u001f\u007f]/g, '_').slice(-180);
            const stem = original.slice(0, -4) || 'spielstand';
            let name = stem + '.sav';
            for (let suffix = 1; fileSystem.analyzePath(root + '/' + name).exists; suffix++) {
                name = `${stem}-${suffix}.sav`;
            }
            const bytes = new Uint8Array(await file.arrayBuffer());
            const format = String.fromCharCode(...bytes.subarray(0, 4));
            if (format === 'OTTD') {
                throw new Error('LZO-Spielstände werden nicht unterstützt. Bitte am PC mit LZMA oder zlib neu speichern.');
            }
            if (bytes.length < 8 || !['OTTX', 'OTTZ', 'OTTN'].includes(format)) {
                throw new Error('Die Datei hat keinen unterstützten OpenTTD-Spielstandkopf. Bitte eine gültige .sav-Datei auswählen.');
            }
            fileSystem.writeFile(root + '/' + name, bytes);
            listSaves();
            saves.value = name;
            await new Promise((resolve, reject) => fileSystem.syncfs(false, error => error
                ? reject(new Error('Die Datei ist nur vorläufig im Spiel verfügbar: Browserspeicherung fehlgeschlagen. Exportiere sie vor dem Schließen.'))
                : resolve()));
            report(`„${name}“ lokal importiert. Jetzt im Spiel „Spiel laden“ öffnen. OpenTTD prüft dort Format und Version.`);
        });
    });

    fullscreen.addEventListener('click', async () => {
        try {
            if (document.fullscreenElement) await document.exitFullscreen();
            else await element('spielansicht').requestFullscreen();
            canvas.focus();
        } catch (error) {
            console.error('OpenTTD-Vollbild fehlgeschlagen:', error);
            report('Vollbild ist nicht verfügbar. Verwende alternativ die größere Ansicht auf der Spielseite.', true);
        }
    });
    document.addEventListener('fullscreenchange', () => {
        fullscreen.textContent = document.fullscreenElement ? 'Vollbild verlassen' : 'Vollbild';
        requestAnimationFrame(() => window.dispatchEvent(new Event('resize')));
    });
    sound.addEventListener('click', async () => {
        if (phase !== 'ready' || audioBusy) return;
        audioBusy = true;
        controls();
        const audioStatus = element('audio-status');
        try {
            if (typeof window.Module.openttdSetAudioEnabled !== 'function') {
                throw new Error('Das Spielpaket unterstützt noch keinen Ton. Bitte die Seite neu laden.');
            }
            const enabled = !audioEnabled;
            await window.Module.openttdSetAudioEnabled(enabled);
            audioEnabled = enabled;
            sound.textContent = enabled ? 'Stummschalten' : 'Ton aktivieren';
            sound.setAttribute('aria-pressed', String(enabled));
            audioStatus.textContent = enabled ? 'Soundeffekte eingeschaltet.' : 'Ton ausgeschaltet.';
            audioStatus.dataset.error = 'false';
        } catch (error) {
            console.error('OpenTTD-Audio konnte nicht umgeschaltet werden:', error);
            audioStatus.textContent = error instanceof Error ? error.message : 'Ton konnte nicht aktiviert werden.';
            audioStatus.dataset.error = 'true';
        } finally {
            audioBusy = false;
            controls();
            canvas.focus();
        }
    });
    canvas.addEventListener('contextmenu', event => event.preventDefault());
    window.addEventListener('beforeunload', event => {
        if (phase !== 'ready' && phase !== 'loading') return;
        event.preventDefault();
        event.returnValue = '';
    });
    if (room !== null) {
        if (!/^\d{6}$/.test(room) || !/^[\p{L}\p{N} _.-]{1,30}$/u.test(player)) {
            start.disabled = true;
            failed('Ungültiger Raumcode oder Spielername im Link.');
        } else {
            element('modus').hidden = false;
            element('modus').textContent = `Mehrspielerraum ${room} · Spielername: ${player}`;
            element('speicher-hinweis').textContent = 'Die gemeinsame Welt läuft vorübergehend auf dem Server und verschwindet nach 10 Minuten ohne Verbindung oder beim Serverneustart. Vor dem Verlassen im Spiel speichern und als .sav-Datei exportieren. Lokale Sicherungen sind nicht mit einem Benutzerkonto verknüpft. Soundeffekte über „Ton aktivieren“ einschalten; ohne Hintergrundmusik.';
            start.textContent = 'Raum beitreten und Spiel starten';
        }
    }
})();
