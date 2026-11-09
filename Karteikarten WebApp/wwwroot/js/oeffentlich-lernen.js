// Lernmodus für öffentliche Stapel ohne Konto. Der Fortschritt liegt nur im Browser (localStorage).
(function () {
    var wurzel = document.getElementById('oe-lernen');
    if (!wurzel) return;

    // Die Karten kommen blockweise (erster Block direkt im Seitentext, weitere per Nachladen).
    var karten = JSON.parse(wurzel.dataset.karten);
    var gesamt = parseInt(wurzel.dataset.gesamt, 10) || karten.length;
    var VORLADEN = 15;      // Nachladen, wenn höchstens so viele fällige Karten im Speicher übrig sind
    var laedt = false;
    var ladeFehler = false;
    var schluessel = 'oeffentlich-lernen-' + wurzel.dataset.stapel;
    var TAGE = [0, 1, 3, 7, 14];
    var bereich = document.getElementById('oe-bereich');
    var innen = bereich.querySelector('.karte-innen');
    var stand = {};
    var umgekehrt = false;
    var aktuell = null;
    var zuletzt = null;
    var ueben = false;

    try { stand = JSON.parse(localStorage.getItem(schluessel) || '{}') || {}; } catch (e) { stand = {}; }
    function speichern() { try { localStorage.setItem(schluessel, JSON.stringify(stand)); } catch (e) { } }
    function zustand(k) { return stand[k.id] || { box: 1, faellig: 0, n: 0 }; }

    function setzeSeite(textId, bildId, text, bild) {
        document.getElementById(textId).textContent = text || '';
        var img = document.getElementById(bildId);
        if (bild) { img.src = bild; img.classList.remove('d-none'); } else { img.classList.add('d-none'); }
    }

    // Zähler gelten für den ganzen Stapel: Karten ohne gespeicherten Stand sind noch nie gelernt und damit fällig.
    function zaehlerAktualisieren() {
        var jetzt = Date.now();
        var ids = Object.keys(stand);
        var faelligBekannt = ids.filter(function (id) { return stand[id].faellig <= jetzt; }).length;
        var gelernt = ids.filter(function (id) { return stand[id].n > 0 && stand[id].faellig > jetzt; }).length;
        var ungesehen = Math.max(0, gesamt - ids.length);
        document.getElementById('oe-zaehler').textContent = (ungesehen + faelligBekannt) + ' fällig · ' + gesamt + ' Karten gesamt';
        document.getElementById('oe-balken').style.width = Math.min(100, gelernt * 100 / gesamt) + '%';
    }

    function nachladen() {
        if (laedt || ladeFehler || karten.length >= gesamt) return;
        laedt = true;
        var letzte = karten.length ? karten[karten.length - 1].id : 0;
        fetch(wurzel.dataset.url + '&nach=' + letzte, { headers: { 'Accept': 'application/json' } })
            .then(function (r) { if (!r.ok) throw new Error(r.status); return r.json(); })
            .then(function (neu) {
                laedt = false;
                if (neu.length) karten = karten.concat(neu); else gesamt = karten.length;
                // Eine angezeigte Karte nicht mitten im Lernen austauschen.
                if (aktuell) zaehlerAktualisieren(); else zeigeNaechste();
            })
            .catch(function () {
                laedt = false; ladeFehler = true;
                alert('Weitere Karten konnten nicht geladen werden. Bitte lade die Seite neu.');
                if (!aktuell) zeigeNaechste();
            });
    }

    function zeigeNaechste() {
        var jetzt = Date.now();
        var faellig = karten.filter(function (k) { return zustand(k).faellig <= jetzt; });
        zaehlerAktualisieren();

        // Nichts fällig, aber der Besucher will trotzdem üben: alle Karten zur Auswahl stellen.
        var kandidaten = faellig.length === 0 && ueben ? karten.slice() : faellig;
        var auswahl = kandidaten.length > 1 ? kandidaten.filter(function (k) { return k.id !== zuletzt; }) : kandidaten;
        auswahl.sort(function (a, b) { return zustand(a).faellig - zustand(b).faellig; });
        aktuell = auswahl[0] || null;

        if (faellig.length <= VORLADEN) nachladen();

        document.getElementById('oe-laedt').classList.toggle('d-none', !(laedt && !aktuell));
        document.getElementById('oe-fertig').classList.toggle('d-none', !!aktuell || laedt);
        bereich.classList.toggle('d-none', !aktuell);
        if (!aktuell) return;

        bereich.classList.remove('aufgedeckt', 'schon-gesehen');
        var v = umgekehrt ? [aktuell.h, aktuell.bh] : [aktuell.v, aktuell.bv];
        var h = umgekehrt ? [aktuell.v, aktuell.bv] : [aktuell.h, aktuell.bh];
        setzeSeite('oe-text-v', 'oe-bild-v', v[0], v[1]);
        setzeSeite('oe-text-h', 'oe-bild-h', h[0], h[1]);
    }

    function umdrehen() {
        if (!aktuell) return;
        bereich.classList.toggle('aufgedeckt');
        bereich.classList.add('schon-gesehen');
    }

    function bewerten(b) {
        if (!aktuell || !bereich.classList.contains('schon-gesehen')) return;
        var z = zustand(aktuell);
        var box = z.box, faellig;
        if (b === 1) { box = 1; faellig = Date.now(); }
        else if (b === 2) { faellig = Date.now() + (box === 1 ? 10 * 60000 : TAGE[box - 1] * 43200000); }
        else {
            box = Math.min(5, box + (b === 4 ? 2 : 1));
            faellig = Date.now() + Math.max(TAGE[box - 1], b === 4 ? 4 : 0) * 86400000;
        }
        stand[aktuell.id] = { box: box, faellig: faellig, n: z.n + 1 };
        speichern();
        zuletzt = aktuell.id;
        zeigeNaechste();
    }

    document.getElementById('oe-aufdecken').addEventListener('click', umdrehen);
    innen.addEventListener('click', umdrehen);
    Array.prototype.forEach.call(bereich.querySelectorAll('[data-b]'), function (btn) {
        btn.addEventListener('click', function () { bewerten(parseInt(btn.dataset.b, 10)); });
    });
    document.getElementById('oe-umgekehrt').addEventListener('change', function (e) {
        umgekehrt = e.target.checked; zeigeNaechste();
    });
    document.getElementById('oe-reset').addEventListener('click', function () {
        if (!confirm('Fortschritt für diesen Stapel zurücksetzen?')) return;
        stand = {}; speichern(); zuletzt = null; zeigeNaechste();
    });
    document.getElementById('oe-ueben').addEventListener('click', function () {
        ueben = true; zuletzt = null; zeigeNaechste();
    });
    // „Lernen starten“ springt zur Karte und blendet sie bei der ersten Frage nicht aus.
    var start = document.getElementById('oe-start');
    if (start) start.addEventListener('click', function (e) {
        e.preventDefault();
        var ziel = aktuell ? bereich : document.getElementById('oe-fertig');
        ziel.scrollIntoView({ behavior: 'smooth', block: 'center' });
    });
    document.addEventListener('keydown', function (e) {
        var tag = document.activeElement ? document.activeElement.tagName : '';
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
        if (e.key === ' ') { e.preventDefault(); umdrehen(); }
        else if (e.key >= '1' && e.key <= '4') { bewerten(parseInt(e.key, 10)); }
    });

    zeigeNaechste();
})();
