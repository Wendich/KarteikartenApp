// Schnapsen (66): Client für den SignalR-Hub /spiele/schnapsen/hub. Alle Texte werden per textContent gesetzt.
(function () {
    'use strict';

    var wurzel = document.getElementById('sn');
    if (!wurzel) return;

    var el = function (id) { return document.getElementById(id); };
    var token = sessionStorage.getItem('schnapsen-token');
    var zustand = null;
    var empfangenAm = 0;

    var verbindung = new signalR.HubConnectionBuilder()
        .withUrl('/spiele/schnapsen/hub')
        .withAutomaticReconnect()
        .build();

    var FARBEN = { eichel: 'Eichel', gras: 'Gras', herz: 'Herz', schellen: 'Schellen' };
    var SYMBOLE = { eichel: '🌰', gras: '🍃', herz: '❤️', schellen: '🔔' };
    var STUFEN = { leicht: 'leicht', mittel: 'mittel', schwer: 'schwer' };
    var BILD = '/spiele/schnapsen/karten/';

    // ---------- Hilfen ----------

    function meldung(text) {
        var box = el('sn-meldung');
        box.textContent = text;
        box.classList.remove('d-none');
        clearTimeout(meldung.timer);
        meldung.timer = setTimeout(function () { box.classList.add('d-none'); }, 6000);
    }

    function ansicht(name) {
        ['start', 'lobby', 'spiel'].forEach(function (a) {
            el('ansicht-' + a).classList.toggle('d-none', a !== name);
        });
        el('sn-laden').classList.add('d-none');
        var rauminfo = el('sn-rauminfo');
        rauminfo.classList.toggle('d-none', name === 'start');
        rauminfo.textContent = name !== 'start' && zustand
            ? zustand.raumName + ' · Raumcode: ' + zustand.code : '';
    }

    function senden(methode) {
        var args = Array.prototype.slice.call(arguments, 1);
        return verbindung.invoke.apply(verbindung, [methode].concat(args)).catch(function () {
            meldung('Die Aktion konnte nicht gesendet werden. Bitte versuche es noch einmal.');
        });
    }

    function leeren(knoten) {
        while (knoten.firstChild) knoten.removeChild(knoten.firstChild);
    }

    function neu(tag, klasse, text) {
        var e = document.createElement(tag);
        if (klasse) e.className = klasse;
        if (text !== undefined) e.textContent = text;
        return e;
    }

    function kartenBild(id, beschreibung, klasse) {
        var img = neu('img', 'sn-karte' + (klasse ? ' ' + klasse : ''));
        img.src = BILD + id + '.webp';
        img.alt = beschreibung;
        img.title = beschreibung;
        img.draggable = false;
        return img;
    }

    function ruecken(klasse) {
        return kartenBild('ruecken', 'Verdeckte Karte', klasse);
    }

    function spielerNach(z, id) {
        for (var i = 0; i < z.spieler.length; i++) if (z.spieler[i].id === id) return z.spieler[i];
        return null;
    }

    // ---------- Darstellung ----------

    function zeichneLobby(z) {
        el('lobby-code').textContent = z.code;
        var liste = el('lobby-spieler');
        leeren(liste);
        z.spieler.forEach(function (s) {
            var li = neu('li', 'list-group-item d-flex justify-content-between align-items-center');
            var links = neu('span');
            links.appendChild(neu('span', '', (s.bot ? '🤖 ' : '👤 ') + s.name));
            if (s.bot) links.appendChild(neu('span', 'badge text-bg-secondary ms-2', STUFEN[s.stufe] || ''));
            if (s.host) links.appendChild(neu('span', 'badge text-bg-primary ms-2', 'Gastgeber'));
            if (s.id === z.meineId) links.appendChild(neu('span', 'badge text-bg-light border ms-2', 'du'));
            if (s.getrennt) links.appendChild(neu('span', 'badge text-bg-warning ms-2', 'getrennt'));
            li.appendChild(links);
            if (s.bot && z.istHost) {
                var weg = neu('button', 'btn btn-sm btn-outline-danger', '✕');
                weg.type = 'button';
                weg.title = 'Bot entfernen';
                weg.setAttribute('aria-label', 'Bot ' + s.name + ' entfernen');
                weg.addEventListener('click', function () { senden('BotEntfernen'); });
                li.appendChild(weg);
            }
            liste.appendChild(li);
        });
        el('lobby-host').classList.toggle('d-none', !z.istHost);
        el('lobby-warten').classList.toggle('d-none', z.istHost);
        el('sn-starten').disabled = z.spieler.length < 2;
        el('lobby-botzeile').classList.toggle('d-none', z.spieler.length >= 2);
    }

    function zeichneTalon(z) {
        var talon = el('sn-talon');
        leeren(talon);
        if (z.offeneAtout && !z.zugedreht) {
            talon.appendChild(kartenBild(z.offeneAtout.id, 'Offene Atout-Karte: ' + z.offeneAtout.text, 'atout'));
        }
        if (z.talonVersteckt > 0) {
            talon.appendChild(ruecken('stapel s3'));
            if (z.talonVersteckt > 1) talon.appendChild(ruecken('stapel s2'));
            if (z.talonVersteckt > 2) talon.appendChild(ruecken('stapel'));
            talon.appendChild(neu('span', 'anzahl', String(z.talonVersteckt)));
        } else if (z.offeneAtout && !z.zugedreht) {
            // Nur noch die offene Atout-Karte liegt da.
        }
        if (z.zugedreht) {
            var von = spielerNach(z, z.zugedrehtVonId);
            talon.appendChild(neu('span', 'zu', 'zugedreht' + (von ? ' von ' + von.name : '')));
        }
        var info = el('sn-atoutinfo');
        leeren(info);
        info.appendChild(neu('div', 'gross', z.atout ? SYMBOLE[z.atout] : ''));
        info.appendChild(neu('div', '', z.atout ? 'Atout: ' + FARBEN[z.atout] : ''));
    }

    function zeichneStich(z) {
        var stich = el('sn-stich');
        leeren(stich);
        z.stich.forEach(function (e) {
            var s = spielerNach(z, e.spielerId);
            var platz = neu('div', 'platz');
            platz.appendChild(kartenBild(e.karte.id, e.karte.text));
            platz.appendChild(neu('span', '', s ? s.name : ''));
            stich.appendChild(platz);
        });
    }

    function zeichneAktionen(z, amZug) {
        var box = el('sn-aktionen');
        leeren(box);
        if (z.phase !== 'hand' || !amZug) return;
        function knopf(text, klasse, aktion, titel) {
            var b = neu('button', 'btn btn-sm ' + klasse, text);
            b.type = 'button';
            if (titel) b.title = titel;
            b.addEventListener('click', aktion);
            box.appendChild(b);
        }
        if (z.kannTauschen) knopf('🔄 Atout-Unter tauschen', 'btn-outline-primary', function () { senden('Tauschen'); }, 'Unter der Atout-Farbe gegen die offene Atout-Karte tauschen');
        z.heiraten.forEach(function (h) {
            knopf('💍 Heirat ' + FARBEN[h.farbe] + ' (' + h.punkte + ')', 'btn-outline-success', function () { senden('Heirat', h.farbe); }, 'König und Ober ansagen, danach eine der beiden Karten ausspielen');
        });
        if (z.kannZudrehen) knopf('🔒 Zudrehen', 'btn-outline-warning', function () {
            if (confirm('Talon zudrehen? Danach gilt Farb-, Stich- und Atoutzwang, und du musst selbst 66 Augen erreichen.')) senden('Zudrehen');
        }, 'Der Talon wird nicht mehr gezogen');
        if (z.kann66) knopf('✅ 66 ansagen', z.meineAugen >= 66 ? 'btn-success' : 'btn-outline-danger', function () {
            if (z.meineAugen >= 66 || confirm('Du hast erst ' + z.meineAugen + ' Augen. Eine falsche Ansage verliert die Hand. Trotzdem ansagen?')) senden('Sagen66');
        }, 'Als Ausspieler ansagen, wenn du mindestens 66 Augen hast');
    }

    function zeichneSpiel(z) {
        var ich = spielerNach(z, z.meineId);
        var gegner = z.spieler.filter(function (s) { return s.id !== z.meineId; })[0];
        var amZug = !!(ich && ich.amZug) && z.phase === 'hand';

        var gk = el('sn-gegner');
        leeren(gk);
        gk.className = 'sn-spielerinfo' + (gegner && gegner.amZug ? ' amzug' : '');
        if (gegner) {
            gk.appendChild(neu('span', 'name', (gegner.bot ? '🤖 ' : '👤 ') + gegner.name + (gegner.bot ? ' (' + (STUFEN[gegner.stufe] || '') + ')' : '') + (gegner.getrennt ? ' – getrennt' : '')));
            gk.appendChild(neu('span', 'small text-muted ms-2', gegner.stiche + ' Stich' + (gegner.stiche === 1 ? '' : 'e')));
        }
        el('sn-punkte').textContent = 'Du ' + (ich ? ich.spielpunkte : 0) + ' : ' + (gegner ? gegner.spielpunkte : 0) + ' Gegner · Ziel ' + z.zielPunkte;

        var gh = el('sn-gegnerhand');
        leeren(gh);
        for (var i = 0; i < (gegner ? gegner.handkarten : 0); i++) gh.appendChild(ruecken('sn-gegnerkarte'));

        zeichneTalon(z);
        zeichneStich(z);
        zeichneAktionen(z, amZug);

        var hand = el('sn-hand');
        leeren(hand);
        z.hand.forEach(function (karte, index) {
            var spielbar = z.spielbar[index];
            var b = neu('button', 'sn-kartenknopf' + (spielbar ? ' spielbar' : ''));
            b.type = 'button';
            b.disabled = !spielbar;
            b.setAttribute('aria-label', karte.text + (spielbar ? ' spielen' : ''));
            b.appendChild(kartenBild(karte.id, karte.text));
            if (spielbar) b.addEventListener('click', function () { senden('Spielen', index); });
            hand.appendChild(b);
        });

        el('sn-augen').textContent = 'Deine Augen: ' + z.meineAugen + (z.meineVorgemerkt > 0 ? ' (+' + z.meineVorgemerkt + ' Heirat, zählt ab dem ersten Stich)' : '');

        var log = el('sn-log');
        leeren(log);
        z.log.slice().reverse().forEach(function (zeile) { log.appendChild(neu('li', '', zeile)); });

        var ende = el('sn-ende');
        if (z.phase === 'handende' || z.phase === 'partieende') {
            var partie = z.phase === 'partieende';
            var gewonnen = z.gewinnerId === z.meineId;
            el('ende-titel').textContent = partie
                ? (z.partieSiegerId === z.meineId ? '🏆 Du gewinnst die Partie!' : '😕 ' + ((spielerNach(z, z.partieSiegerId) || {}).name || 'Der Gegner') + ' gewinnt die Partie')
                : (gewonnen ? '🎉 Hand gewonnen' : 'Hand verloren');
            el('ende-text').textContent = (z.ergebnisText || '') + (z.ergebnisPunkte ? ' (+' + z.ergebnisPunkte + ')' : '');
            el('ende-augen').textContent = 'Augen: du ' + z.meineAugen + ' · Gegner ' + (z.gegnerAugen === null || z.gegnerAugen === undefined ? '?' : z.gegnerAugen)
                + ' · Spielpunkte: du ' + (ich ? ich.spielpunkte : 0) + ' · Gegner ' + (gegner ? gegner.spielpunkte : 0);
            el('ende-weiter').textContent = partie ? '🔁 Neue Partie' : '▶ Nächste Hand';
            ende.classList.remove('d-none');
        } else {
            ende.classList.add('d-none');
        }
        statusAktualisieren();
    }

    function statusAktualisieren() {
        var z = zustand;
        if (!z || z.phase !== 'hand') return;
        var vergangen = Date.now() - empfangenAm;
        var status = el('sn-status');
        var am = z.spieler.filter(function (s) { return s.amZug; })[0];
        if (am && am.id === z.meineId) {
            var rest = z.zugRestMs === null || z.zugRestMs === undefined ? '' : ' (' + Math.max(0, Math.ceil((z.zugRestMs - vergangen) / 1000)) + ' s)';
            var text;
            if (z.heiratFarbe) text = 'Heirat angesagt: spiele König oder Ober in ' + FARBEN[z.heiratFarbe] + ' aus';
            else if (z.stich.length === 0) text = 'Du bist dran: spiele aus';
            else text = 'Du bist dran: bediene den Stich' + (z.zugedreht || z.talonVersteckt === 0 && !z.offeneAtout ? ' (Farb-, Stich- und Atoutzwang)' : '');
            status.textContent = text + rest;
        } else if (am) {
            status.textContent = am.name + ' ist dran …';
        }
    }

    function zeichne() {
        var z = zustand;
        if (!z) return;
        if (z.phase === 'lobby') {
            ansicht('lobby');
            zeichneLobby(z);
        } else {
            ansicht('spiel');
            zeichneSpiel(z);
        }
    }

    // ---------- Aktionen ----------

    function name() {
        var wert = el('sn-name').value.trim();
        try { localStorage.setItem('schnapsen-name', wert); } catch (e) { }
        return wert;
    }

    el('sn-bot').addEventListener('click', function () { senden('GegenBot', name(), el('sn-stufe').value); });
    el('sn-erstellen').addEventListener('click', function () { senden('RaumErstellen', name()); });
    el('sn-beitreten').addEventListener('click', function () { senden('Beitreten', el('sn-code').value.trim(), name()); });
    el('sn-code').addEventListener('keydown', function (e) { if (e.key === 'Enter') el('sn-beitreten').click(); });
    el('bot-neu').addEventListener('click', function () { senden('BotHinzufuegen', el('bot-stufe').value); });
    el('sn-starten').addEventListener('click', function () { senden('Starten'); });
    el('ende-weiter').addEventListener('click', function () { senden('Weiter'); });
    el('lobby-verlassen').addEventListener('click', function () { senden('Verlassen'); });
    el('sn-verlassen').addEventListener('click', function () {
        if (confirm('Das Spiel wirklich verlassen? Die Partie endet dann.')) senden('Verlassen');
    });
    el('ende-verlassen').addEventListener('click', function () { senden('Verlassen'); });

    el('lobby-link').addEventListener('click', function () {
        if (!zustand) return;
        var link = window.location.origin + '/spiele/schnapsen?raum=' + encodeURIComponent(zustand.code);
        var knopf = el('lobby-link');
        var fertig = function () { knopf.textContent = '✓ Kopiert'; };
        if (navigator.clipboard && navigator.clipboard.writeText) {
            navigator.clipboard.writeText(link).then(fertig, function () { window.prompt('Einladungslink:', link); });
        } else {
            window.prompt('Einladungslink:', link);
        }
    });

    // ---------- Nachrichten vom Server ----------

    verbindung.on('Zustand', function (z) {
        zustand = z;
        empfangenAm = Date.now();
        zeichne();
    });
    verbindung.on('Sitzung', function (t) {
        token = t;
        sessionStorage.setItem('schnapsen-token', t);
    });
    function zurueckZumStart() {
        sessionStorage.removeItem('schnapsen-token');
        token = null;
        zustand = null;
        el('sn-ende').classList.add('d-none');
        ansicht('start');
    }
    verbindung.on('SitzungUngueltig', zurueckZumStart);
    verbindung.on('Entfernt', zurueckZumStart);
    verbindung.on('Fehler', meldung);

    verbindung.onreconnected(function () {
        if (token) verbindung.invoke('Wiederverbinden', token);
    });
    verbindung.onclose(function () {
        meldung('Die Verbindung wurde getrennt. Bitte lade die Seite neu.');
    });

    setInterval(statusAktualisieren, 500);

    // ---------- Start ----------

    var gespeicherterName = '';
    try { gespeicherterName = localStorage.getItem('schnapsen-name') || ''; } catch (e) { }
    el('sn-name').value = gespeicherterName;
    var raumAusLink = wurzel.getAttribute('data-raum');
    if (raumAusLink) el('sn-code').value = raumAusLink;

    verbindung.start().then(function () {
        if (token) return verbindung.invoke('Wiederverbinden', token);
        ansicht('start');
        if (raumAusLink) el('sn-name').focus();
    }).catch(function () {
        el('sn-laden').textContent = 'Die Verbindung zum Server ist fehlgeschlagen. Bitte lade die Seite neu.';
    });
})();
