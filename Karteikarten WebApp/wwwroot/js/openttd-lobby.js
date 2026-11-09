(() => {
    'use strict';
    const element = id => document.getElementById('openttd-' + id);
    const frame = element('frame');
    const lobby = element('lobby');
    const game = element('spielbereich');
    const invitation = element('einladung');
    const name = element('name');
    const code = element('code');
    const create = element('erstellen');
    const join = element('beitreten');
    const refresh = element('aktualisieren');
    const single = element('alleine');
    const multi = element('mehrspieler');
    const status = element('lobby-status');
    const list = element('raeume');
    const link = element('link');
    const large = element('gross');
    let mode = 'single';
    let busy = false;
    let available = false;
    let full = false;
    let invalidInvite = false;
    let polling;

    function report(text, error = false) {
        status.textContent = text;
        status.classList.toggle('text-danger', error);
    }

    function controls() {
        create.disabled = busy || !available || full;
        join.disabled = busy;
        refresh.disabled = busy;
        name.disabled = busy;
        code.disabled = busy;
        single.disabled = busy;
        multi.disabled = busy;
        list.querySelectorAll('button').forEach(button => { button.disabled = busy; });
    }

    async function api(path, options) {
        const response = await fetch('/spiele/openttd/raeume' + path, {
            credentials: 'omit', signal: AbortSignal.timeout(45000), ...options
        });
        if (!(response.headers.get('content-type') || '').includes('json')) {
            throw new Error(`Der Spielserver hat keine gültige Antwort geliefert (HTTP ${response.status}).`);
        }
        const body = await response.json();
        if (!response.ok) throw new Error(body.detail || body.title || `Spielserver-Fehler (HTTP ${response.status}).`);
        return body;
    }

    function playerName() {
        const value = name.value.trim();
        if (!/^[\p{L}\p{N} _.-]{1,30}$/u.test(value)) {
            name.focus();
            throw new Error('Bitte einen Spielernamen mit 1–30 Buchstaben, Ziffern, Leerzeichen oder _.- eingeben.');
        }
        return value;
    }

    function roomInfo(room) {
        if (!room || !/^\d{6}$/.test(room.code) || typeof room.name !== 'string'
            || !Number.isInteger(room.verbindungen) || room.verbindungen < 0) {
            throw new Error('Der Spielserver hat unvollständige Raumdaten geliefert.');
        }
        return room;
    }

    function stopGame() {
        const ui = frame.contentWindow?.BlueprintOpenTtdUi;
        if (ui?.istGestartet() && !window.confirm('Das laufende Spiel wird geschlossen. Hast du im Spiel gespeichert und deinen Spielstand exportiert? Ohne Export kann die Welt verloren gehen. Jetzt wechseln?')) {
            return false;
        }
        ui?.verlassen();
        frame.src = 'about:blank';
        return true;
    }

    function buttons() {
        single.setAttribute('aria-pressed', String(mode === 'single'));
        multi.setAttribute('aria-pressed', String(mode !== 'single'));
        single.className = 'btn ' + (mode === 'single' ? 'btn-primary' : 'btn-outline-primary');
        multi.className = 'btn ' + (mode !== 'single' ? 'btn-primary' : 'btn-outline-primary');
    }

    function startRoom(room, nickname) {
        roomInfo(room);
        if (!stopGame()) return;
        invalidInvite = false;
        clearInterval(polling);
        mode = 'game';
        lobby.hidden = true;
        game.hidden = false;
        invitation.hidden = false;
        element('raum-titel').textContent = `Ausgewählter Raum: ${room.name} · Code ${room.code}`;
        const invite = new URL('/spiele/openttd', location.origin);
        invite.searchParams.set('raum', room.code);
        link.value = invite.href;
        history.replaceState(null, '', invite);
        const src = `/spiele/openttd/spiel.html?raum=${room.code}#name=${encodeURIComponent(nickname)}`;
        frame.src = src;
        large.href = src;
        buttons();
    }

    async function action(run) {
        if (busy) return;
        busy = true;
        controls();
        try {
            await run();
        } catch (error) {
            console.error('OpenTTD-Raumaktion fehlgeschlagen:', error);
            report(error instanceof Error ? error.message : 'Die Raumaktion ist fehlgeschlagen.', true);
        } finally {
            busy = false;
            controls();
        }
    }

    async function refreshRooms() {
        const data = await api('');
        if (typeof data.verfuegbar !== 'boolean' || !Array.isArray(data.raeume) || data.maxRaeume !== 3) {
            throw new Error('Der Spielserver hat eine ungültige Raumübersicht geliefert.');
        }
        const rooms = data.raeume.map(roomInfo);
        available = data.verfuegbar;
        full = rooms.length >= data.maxRaeume;
        list.replaceChildren();
        for (const room of rooms) {
            const item = document.createElement('li');
            item.className = 'list-group-item d-flex justify-content-between align-items-center gap-2';
            const title = document.createElement('span');
            title.textContent = `${room.name} · ${room.verbindungen} aktive Verbindungen`;
            const button = document.createElement('button');
            button.type = 'button';
            button.className = 'btn btn-sm btn-outline-primary';
            button.textContent = 'Beitreten';
            button.addEventListener('click', () => action(async () => {
                const nickname = playerName();
                const current = await api('/' + room.code);
                startRoom(current, nickname);
            }));
            item.append(title, button);
            list.append(item);
        }
        if (rooms.length === 0) {
            const item = document.createElement('li');
            item.className = 'list-group-item text-muted';
            item.textContent = 'Noch keine Räume. Erstelle den ersten Raum für deine Freunde.';
            list.append(item);
        }
        report(invalidInvite ? 'Der Einladungslink enthält keinen gültigen sechsstelligen Raumcode.'
            : !available ? data.hinweis || 'Der OpenTTD-Spielserver ist noch nicht verfügbar.'
            : full ? 'Alle drei Räume sind belegt. Du kannst einem bestehenden Raum beitreten.'
                : `${rooms.length} von 3 Räumen belegt.`, invalidInvite || !available);
        controls();
    }

    function showLobby() {
        if (mode === 'lobby') return;
        if (!stopGame()) return;
        mode = 'lobby';
        lobby.hidden = false;
        game.hidden = true;
        invitation.hidden = true;
        large.href = '/spiele/openttd/spiel.html';
        buttons();
        action(refreshRooms);
        clearInterval(polling);
        polling = setInterval(() => {
            if (mode === 'lobby' && document.visibilityState === 'visible') action(refreshRooms);
        }, 30000);
    }

    single.addEventListener('click', () => {
        if (mode === 'single' || !stopGame()) return;
        clearInterval(polling);
        mode = 'single';
        invalidInvite = false;
        lobby.hidden = true;
        invitation.hidden = true;
        game.hidden = false;
        frame.src = '/spiele/openttd/spiel.html';
        large.href = frame.src;
        const url = new URL(location.href);
        url.searchParams.delete('raum');
        history.replaceState(null, '', url);
        buttons();
    });
    multi.addEventListener('click', showLobby);
    element('verlassen').addEventListener('click', showLobby);
    refresh.addEventListener('click', () => action(refreshRooms));
    create.addEventListener('click', () => action(async () => {
        const nickname = playerName();
        report('Die gemeinsame Welt wird erstellt. Das kann einige Sekunden dauern …');
        const room = await api('', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: '{}' });
        startRoom(room, nickname);
    }));
    element('raum-form').addEventListener('submit', event => {
        event.preventDefault();
        action(async () => {
            const nickname = playerName();
            const value = code.value.trim();
            if (!/^\d{6}$/.test(value)) {
                code.focus();
                throw new Error('Bitte einen sechsstelligen Raumcode eingeben.');
            }
            invalidInvite = false;
            const room = await api('/' + value);
            startRoom(room, nickname);
        });
    });
    element('link-kopieren').addEventListener('click', async () => {
        try {
            await navigator.clipboard.writeText(link.value);
            element('raum-status').textContent = 'Einladungslink kopiert. Freunde können ohne Anmeldung beitreten.';
        } catch (error) {
            console.error('OpenTTD-Einladung konnte nicht kopiert werden:', error);
            link.focus();
            link.select();
            element('raum-status').textContent = 'Automatisches Kopieren nicht möglich. Der Link ist markiert; kopiere ihn selbst.';
        }
    });
    const invited = new URL(location.href).searchParams.get('raum');
    if (invited !== null) {
        showLobby();
        if (/^\d{6}$/.test(invited)) code.value = invited;
        else {
            invalidInvite = true;
            report('Der Einladungslink enthält keinen gültigen sechsstelligen Raumcode.', true);
        }
    }
})();
