// Farbspiel (UNO-Art): Client für den SignalR-Hub /spiele/uno/hub. Alle Texte werden per textContent gesetzt.
(function () {
    'use strict';

    var wurzel = document.getElementById('uno');
    if (!wurzel) return;

    var el = function (id) { return document.getElementById(id); };
    var token = sessionStorage.getItem('uno-token');
    var zustand = null;
    var empfangenAm = 0;
    var offeneFarbwahl = null;

    var verbindung = new signalR.HubConnectionBuilder()
        .withUrl('/spiele/uno/hub')
        .withAutomaticReconnect()
        .build();

    // ---------- Hilfen ----------

    function meldung(text) {
        var box = el('uno-meldung');
        box.textContent = text;
        box.classList.remove('d-none');
        clearTimeout(meldung.timer);
        meldung.timer = setTimeout(function () { box.classList.add('d-none'); }, 6000);
    }

    function ansicht(name) {
        ['start', 'lobby', 'spiel'].forEach(function (a) {
            el('ansicht-' + a).classList.toggle('d-none', a !== name);
        });
        el('uno-laden').classList.add('d-none');
        var rauminfo = el('uno-rauminfo');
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

    var FARBEN = { rot: 'Rot', gelb: 'Gelb', gruen: 'Grün', blau: 'Blau' };
    var STUFEN = { leicht: 'leicht', mittel: 'mittel', schwer: 'schwer' };

    function symbol(karte) {
        switch (karte.wert) {
            case 'plus2': return '+2';
            case 'plus4': return '+4';
            case 'richtung': return '⇄';
            case 'aussetzen': return '⛔';
            case 'farbwahl': return '★';
            default: return karte.wert;
        }
    }

    function kartenText(karte) {
        var farbe = karte.farbe ? FARBEN[karte.farbe] + ' ' : '';
        switch (karte.wert) {
            case 'plus2': return farbe + '+2';
            case 'plus4': return 'Farbwahl +4';
            case 'richtung': return farbe + 'Richtungswechsel';
            case 'aussetzen': return farbe + 'Aussetzen';
            case 'farbwahl': return 'Farbwahl';
            default: return farbe + karte.wert;
        }
    }

    function kartenElement(karte, tag) {
        var d = neu(tag || 'div', 'uno-karte ' + (karte.farbe ? 'f-' + karte.farbe : 'f-joker'));
        d.appendChild(neu('span', 'ecke o', symbol(karte)));
        d.appendChild(neu('span', 'mitte', symbol(karte)));
        d.appendChild(neu('span', 'ecke u', symbol(karte)));
        d.title = kartenText(karte);
        d.setAttribute('aria-label', kartenText(karte));
        return d;
    }

    function spielerName(z, id) {
        for (var i = 0; i < z.spieler.length; i++) if (z.spieler[i].id === id) return z.spieler[i].name;
        return '';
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
                weg.addEventListener('click', function () { senden('BotEntfernen', s.id); });
                li.appendChild(weg);
            }
            liste.appendChild(li);
        });
        el('lobby-host').classList.toggle('d-none', !z.istHost);
        el('lobby-warten').classList.toggle('d-none', z.istHost);
        el('uno-starten').disabled = z.spieler.length < z.minSpieler;
        el('bot-neu').disabled = z.spieler.length >= z.maxSpieler;
    }

    function zeichneSpiel(z) {
        var chips = el('spiel-spieler');
        leeren(chips);
        z.spieler.forEach(function (s) {
            var fertig = s.platz > 0;
            var c = neu('span', 'uno-chip' + (s.amZug ? ' amzug' : '') + (s.getrennt ? ' getrennt' : '') + (fertig ? ' fertig' : ''));
            c.appendChild(neu('span', '', (s.bot ? '🤖 ' : '') + s.name + (s.id === z.meineId ? ' (du)' : '')));
            c.appendChild(neu('span', 'anzahl', fertig ? '🏁 ' + s.platz + '.' : String(s.hand)));
            if (fertig) c.title = s.name + ' ist fertig (' + s.platz + '. Platz)';
            chips.appendChild(c);
        });

        var top = el('spiel-top');
        leeren(top);
        if (z.top) top.appendChild(kartenElement(z.top));
        var punkt = el('spiel-farbe');
        punkt.className = 'uno-farbpunkt' + (z.farbe ? ' f-' + z.farbe : '');
        punkt.title = z.farbe ? 'Aktuelle Farbe: ' + FARBEN[z.farbe] : '';
        el('spiel-richtung').textContent = z.richtung === 1 ? '↻' : '↺';

        var ich = null;
        z.spieler.forEach(function (s) { if (s.id === z.meineId) ich = s; });
        var amZug = !!(ich && ich.amZug) && z.phase === 'spiel';

        var hand = el('spiel-hand');
        leeren(hand);
        z.hand.forEach(function (karte, index) {
            var spielbar = z.spielbar[index];
            var k = kartenElement(karte, spielbar ? 'button' : 'div');
            if (spielbar) {
                k.type = 'button';
                k.classList.add('spielbar');
                k.addEventListener('click', function () { karteLegen(index, karte); });
            }
            hand.appendChild(k);
        });

        var ziehen = el('spiel-ziehen');
        ziehen.disabled = !amZug;
        el('spiel-ziehen-text').textContent = z.kannPassen ? 'Passen' : (z.zuZiehen > 0 ? z.zuZiehen + ' Karten ziehen' : 'Ziehen');
        el('spiel-uno').classList.toggle('d-none', z.unoRestMs === null || z.unoRestMs === undefined);

        var log = el('spiel-log');
        leeren(log);
        z.log.slice().reverse().forEach(function (zeile) { log.appendChild(neu('li', '', zeile)); });

        var ende = el('spiel-ende');
        if (z.phase === 'ende') {
            var name = z.gewinnerId ? spielerName(z, z.gewinnerId) : '';
            var meinPlatz = ich ? ich.platz : 0;
            el('ende-titel').textContent = z.gewinnerId === z.meineId ? '🎉 Du hast gewonnen!' : (meinPlatz > 0 ? 'Du wirst ' + meinPlatz + '.' : (name ? name + ' hat gewonnen' : 'Das Spiel ist zu Ende'));
            var rang = el('ende-liste');
            leeren(rang);
            z.spieler.filter(function (s) { return s.platz > 0; }).sort(function (a, b) { return a.platz - b.platz; }).forEach(function (s) {
                rang.appendChild(neu('li', 'list-group-item d-flex justify-content-between' + (s.id === z.meineId ? ' fw-bold' : ''), s.platz + '. ' + (s.bot ? '🤖 ' : '') + s.name));
            });
            ende.classList.remove('d-none');
        } else {
            ende.classList.add('d-none');
        }
        if (!amZug) schliesseFarbwahl();
        statusAktualisieren();
    }

    function statusAktualisieren() {
        var z = zustand;
        if (!z || z.phase !== 'spiel') return;
        var vergangen = Date.now() - empfangenAm;
        var aktuell = null;
        z.spieler.forEach(function (s) { if (s.amZug) aktuell = s; });
        var status = el('spiel-status');
        var selbst = null;
        z.spieler.forEach(function (s) { if (s.id === z.meineId) selbst = s; });
        if (selbst && selbst.platz > 0) {
            status.textContent = 'Du bist fertig (' + selbst.platz + '. Platz). Schau den anderen zu.';
        } else if (aktuell && aktuell.id === z.meineId) {
            var rest = z.zugRestMs === null || z.zugRestMs === undefined ? '' : ' (' + Math.max(0, Math.ceil((z.zugRestMs - vergangen) / 1000)) + ' s)';
            status.textContent = (z.kannPassen ? 'Du hast gezogen: lege die markierte Karte oder passe' : (z.zuZiehen > 0 ? 'Du musst ' + z.zuZiehen + ' Karten ziehen oder mit +2/+4 kontern' : 'Du bist dran')) + rest;
        } else if (aktuell) {
            status.textContent = aktuell.name + ' ist dran …';
        }
        if (z.unoRestMs !== null && z.unoRestMs !== undefined) {
            var uno = el('spiel-uno');
            uno.textContent = 'UNO! (' + Math.max(0, Math.ceil((z.unoRestMs - vergangen) / 1000)) + ' s)';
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

    function schliesseFarbwahl() {
        offeneFarbwahl = null;
        el('farbwahl').classList.add('d-none');
    }

    function karteLegen(index, karte) {
        if (karte.art === 'joker') {
            offeneFarbwahl = index;
            el('farbwahl').classList.remove('d-none');
            return;
        }
        senden('Legen', index, null);
    }

    Array.prototype.forEach.call(document.querySelectorAll('#farbwahl [data-farbe]'), function (knopf) {
        knopf.addEventListener('click', function () {
            if (offeneFarbwahl === null) return;
            var index = offeneFarbwahl;
            schliesseFarbwahl();
            senden('Legen', index, knopf.getAttribute('data-farbe'));
        });
    });
    el('farbwahl-abbrechen').addEventListener('click', schliesseFarbwahl);

    function name() {
        var wert = el('uno-name').value.trim();
        try { localStorage.setItem('uno-name', wert); } catch (e) { }
        return wert;
    }

    el('uno-erstellen').addEventListener('click', function () { senden('RaumErstellen', name()); });
    el('uno-beitreten').addEventListener('click', function () { senden('Beitreten', el('uno-code').value.trim(), name()); });
    el('uno-code').addEventListener('keydown', function (e) { if (e.key === 'Enter') el('uno-beitreten').click(); });
    el('bot-neu').addEventListener('click', function () { senden('BotHinzufuegen', el('bot-stufe').value); });
    el('uno-starten').addEventListener('click', function () { senden('Starten'); });
    el('spiel-ziehen').addEventListener('click', function () { senden('Ziehen'); });
    el('spiel-uno').addEventListener('click', function () { senden('UnoRufen'); });
    el('ende-neu').addEventListener('click', function () { senden('ZurueckZurLobby'); });
    el('lobby-verlassen').addEventListener('click', function () { senden('Verlassen'); });
    el('ende-verlassen').addEventListener('click', function () { senden('Verlassen'); });

    el('lobby-link').addEventListener('click', function () {
        if (!zustand) return;
        var link = window.location.origin + '/spiele/uno?raum=' + encodeURIComponent(zustand.code);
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
        sessionStorage.setItem('uno-token', t);
    });
    verbindung.on('SitzungUngueltig', function () {
        sessionStorage.removeItem('uno-token');
        token = null;
        zustand = null;
        ansicht('start');
    });
    verbindung.on('Entfernt', function () {
        sessionStorage.removeItem('uno-token');
        token = null;
        zustand = null;
        schliesseFarbwahl();
        ansicht('start');
    });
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
    try { gespeicherterName = localStorage.getItem('uno-name') || ''; } catch (e) { }
    el('uno-name').value = gespeicherterName;
    var raumAusLink = wurzel.getAttribute('data-raum');
    if (raumAusLink) el('uno-code').value = raumAusLink;

    verbindung.start().then(function () {
        if (token) {
            return verbindung.invoke('Wiederverbinden', token);
        }
        ansicht('start');
        if (raumAusLink) el('uno-name').focus();
    }).catch(function () {
        el('uno-laden').textContent = 'Die Verbindung zum Server ist fehlgeschlagen. Bitte lade die Seite neu.';
    });
})();
