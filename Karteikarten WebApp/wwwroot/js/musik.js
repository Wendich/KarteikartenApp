// Seite /musik: Beschreibung und Liedtext eingeben, auf dem Server rechnen lassen, Lied abholen.
//
// Ablauf: Einstellungen abschicken, danach alle zwei Sekunden den Stand abfragen. Gerechnet
// wird als Hintergrundauftrag, weil Cloudflare jede Anfrage nach 100 Sekunden abbricht
// (Services/Musik/MusikAuftraege.cs).
//
// Links steht der Verlauf: alle noch vorhandenen Lieder des Kontos mit Datum und Uhrzeit.
// Ein Klick darauf holt den Stand und zeigt das Lied rechts wieder an.
//
// Wichtig beim Ton: ein <audio>, das man aus der Seite entfernt, spielt im Browser weiter
// (es hängt dann nur noch im Speicher). Jede Stelle, die die Liste räumt oder die Seite
// verlässt, muss die Abspieler deshalb vorher anhalten – dieselbe Lehre wie bei der
// Rhythmus-Separierung, siehe tonLoesen().
(function () {
    var formular = document.getElementById('musik-formular');
    if (!formular) return;

    var beschreibung = document.getElementById('musik-beschreibung');
    var dauerfeld = document.getElementById('musik-dauer');
    var dauertext = document.getElementById('musik-dauer-text');
    var schrittefeld = document.getElementById('musik-schritte');
    var schrittetext = document.getElementById('musik-schritte-text');
    var startwertfeld = document.getElementById('musik-startwert');
    var zufaelligfeld = document.getElementById('musik-zufaellig');
    var schaetzungfeld = document.getElementById('musik-schaetzung');
    var losknopf = document.getElementById('musik-los');
    var abbruchknopf = document.getElementById('musik-abbrechen');
    var fehlerfeld = document.getElementById('musik-fehler');

    var arbeit = document.getElementById('musik-arbeit');
    var balken = document.getElementById('musik-balken');
    var schrittfeld = document.getElementById('musik-schritt');
    var arbeithinweis = document.getElementById('musik-arbeit-hinweis');
    var ergebniszeit = document.getElementById('musik-ergebniszeit');
    var stueckliste = document.getElementById('musik-stuecke');
    var leer = document.getElementById('musik-leer');
    var verlaufFeld = document.getElementById('musik-verlauf');
    var verlaufLeer = document.getElementById('musik-verlauf-leer');

    var auftrag = null;    // Kennung des laufenden Auftrags
    var angezeigt = null;  // Kennung des Auftrags, dessen Lied rechts steht (null = der laufende)
    var takt = null;       // Zeitgeber für die Standabfrage

    function zeige(element, sichtbar) { if (element) element.classList.toggle('d-none', !sichtbar); }
    function leeren(element) { while (element.firstChild) element.removeChild(element.firstChild); }

    function fehler(text) {
        fehlerfeld.textContent = text || '';
        zeige(fehlerfeld, !!text);
    }

    // ---- Ton: nur einer gleichzeitig, und Ruhe beim Verlassen der Seite -------------------

    function abspieler() { return stueckliste.querySelectorAll('audio'); }

    function tonAnhalten() {
        abspieler().forEach(function (a) { if (!a.paused) a.pause(); });
    }

    // Hält an und löst die Quelle: nur so hört ein entferntes <audio> wirklich auf.
    function tonLoesen() {
        abspieler().forEach(function (a) {
            a.pause();
            a.removeAttribute('src');
            try { a.load(); } catch (e) { /* macht nichts */ }
        });
    }

    function stueckeRaeumen() {
        tonLoesen();
        leeren(stueckliste);
    }

    window.addEventListener('pagehide', function (ev) {
        if (ev && ev.persisted) tonAnhalten(); else tonLoesen();
    });
    document.addEventListener('visibilitychange', function () {
        if (document.hidden) tonAnhalten();
    });

    // ---- Einstellungen: Anzeigen und Schätzung -------------------------------------------

    function zeitText(sekunden) {
        var m = Math.floor(sekunden / 60);
        var s = Math.round(sekunden % 60);
        return m + ':' + (s < 10 ? '0' : '') + s;
    }

    // Dieselbe gemessene Rechnung wie auf dem Server (Services/Musik/MusikModelle.cs):
    // 60 s Laden + Schritte × (6,35 s + 0,0575 s je Sekunde Musik).
    function schaetzung() {
        var dauer = Number(dauerfeld.value) || 0;
        var schritte = Number(schrittefeld.value) || 0;
        return 60 + schritte * (6.35 + 0.0575 * dauer);
    }

    function einstellungenZeigen() {
        dauertext.textContent = zeitText(Number(dauerfeld.value) || 0);
        schrittetext.textContent = schrittefeld.value;
        var stark = schaetzungfeld.querySelector('strong');
        if (stark) stark.textContent = 'etwa ' + zeitText(schaetzung()) + ' Minuten';
    }

    dauerfeld.addEventListener('input', einstellungenZeigen);
    schrittefeld.addEventListener('input', einstellungenZeigen);
    zufaelligfeld.addEventListener('change', function () {
        startwertfeld.disabled = zufaelligfeld.checked;
        if (zufaelligfeld.checked) startwertfeld.value = '';
    });
    einstellungenZeigen();

    // ---- Verlauf links --------------------------------------------------------------------

    function standKurz(stand) {
        if (stand === 'fertig') return 'fertig';
        if (stand === 'laeuft') return 'rechnet';
        if (stand === 'wartet') return 'wartet';
        if (stand === 'fehler') return 'Fehler';
        return 'abgebrochen';
    }

    function verlaufMarkieren() {
        verlaufFeld.querySelectorAll('button').forEach(function (knopf) {
            knopf.classList.toggle('active', knopf.dataset.id === (angezeigt || auftrag));
        });
    }

    function verlaufZeigen(eintraege) {
        leeren(verlaufFeld);
        zeige(verlaufLeer, eintraege.length === 0);
        eintraege.forEach(function (e) {
            var knopf = document.createElement('button');
            knopf.type = 'button';
            knopf.className = 'btn btn-outline-secondary btn-sm text-start musik-eintrag';
            knopf.dataset.id = e.id;

            var oben = document.createElement('span');
            oben.className = 'd-block fw-semibold text-truncate';
            oben.textContent = e.titel;
            var mitte = document.createElement('span');
            mitte.className = 'd-block';
            mitte.textContent = e.datum + ' · ' + e.uhrzeit;
            var unten = document.createElement('span');
            unten.className = 'd-block text-truncate opacity-75';
            unten.textContent = standKurz(e.stand) + ' · ' + e.laenge + ' · ' + e.modell;

            knopf.appendChild(oben);
            knopf.appendChild(mitte);
            knopf.appendChild(unten);
            knopf.addEventListener('click', function () { eintragZeigen(e.id); });
            verlaufFeld.appendChild(knopf);
        });
        verlaufMarkieren();
    }

    function verlaufLaden() {
        return fetch(location.pathname + '?handler=Verlauf', { headers: { 'Accept': 'application/json' } })
            .then(function (a) { return a.ok ? a.json() : null; })
            .then(function (d) { if (d && d.eintraege) verlaufZeigen(d.eintraege); })
            .catch(function () { /* der Verlauf ist kein Grund für eine Fehlermeldung */ });
    }

    function eintragZeigen(id) {
        fetch(location.pathname + '?handler=Stand&id=' + encodeURIComponent(id),
            { headers: { 'Accept': 'application/json' } })
            .then(function (a) { return a.ok ? a.json() : null; })
            .then(function (stand) {
                if (!stand || stand.fehler) return;
                angezeigt = id;
                if (stand.stuecke && stand.stuecke.length) {
                    stueckeZeigen(stand);
                } else {
                    stueckeRaeumen();
                    zeige(leer, true);
                    zeige(ergebniszeit, false);
                }
                verlaufMarkieren();
            })
            .catch(function () { /* nichts */ });
    }

    // ---- Ergebnis rechts ------------------------------------------------------------------

    function stueckeZeigen(stand) {
        stueckeRaeumen();
        zeige(leer, false);
        ergebniszeit.textContent = 'Erzeugt am ' + stand.datum + ' um ' + stand.uhrzeit
            + ' · ' + stand.laenge + ' · ' + stand.modell;
        zeige(ergebniszeit, true);

        stand.stuecke.forEach(function (s) {
            var kasten = document.createElement('div');
            kasten.className = 'musik-stueck';

            var kopf = document.createElement('div');
            kopf.className = 'd-flex justify-content-between align-items-center gap-2 mb-1';
            var name = document.createElement('span');
            name.className = 'fw-semibold';
            name.textContent = s.name + ' (' + s.mb + ' MB)';
            var holen = document.createElement('a');
            holen.className = 'btn btn-sm btn-outline-primary';
            holen.href = location.pathname + '?handler=Datei&id=' + encodeURIComponent(stand.id) + '&nr=' + s.nr;
            holen.setAttribute('download', s.dateiname);
            holen.textContent = '⬇️ Herunterladen';
            kopf.appendChild(name);
            kopf.appendChild(holen);

            var ton = document.createElement('audio');
            ton.controls = true;
            ton.preload = 'none';
            ton.className = 'w-100';
            ton.src = location.pathname + '?handler=Datei&id=' + encodeURIComponent(stand.id) + '&nr=' + s.nr;
            // Immer nur einer spielt – sonst klingt alles durcheinander.
            ton.addEventListener('play', function () {
                abspieler().forEach(function (a) { if (a !== ton && !a.paused) a.pause(); });
            });

            kasten.appendChild(kopf);
            kasten.appendChild(ton);
            stueckliste.appendChild(kasten);
        });
    }

    function arbeitZeigen(stand) {
        zeige(arbeit, true);
        schrittfeld.textContent = stand.schritt || '…';
        var prozent = typeof stand.prozent === 'number' ? stand.prozent : -1;
        balken.style.width = (prozent < 0 ? 5 : prozent) + '%';
        balken.setAttribute('aria-valuenow', String(prozent < 0 ? 0 : prozent));
        arbeithinweis.textContent = 'Geschätzt etwa ' + stand.schaetzung
            + ' Minuten für ' + stand.laenge + ' Musik.';
    }

    function standZeigen(stand) {
        var laufender = stand.id === auftrag;
        var zeigen = angezeigt === null ? laufender : angezeigt === stand.id;

        if (laufender) {
            var offen = stand.stand === 'wartet' || stand.stand === 'laeuft';
            zeige(abbruchknopf, offen);
            losknopf.disabled = offen;
            if (offen) {
                arbeitZeigen(stand);
                zeige(leer, false);
            } else {
                zeige(arbeit, false);
                losknopf.disabled = false;
            }
            if (stand.stand === 'fehler' || stand.stand === 'abgebrochen') {
                fehler(stand.fehler || 'Die Erzeugung ist fehlgeschlagen.');
                takten(false);
                auftrag = null;
                verlaufLaden();
                if (window.grafikkarteJetzt) window.grafikkarteJetzt();
                return;
            }
            if (stand.stand === 'fertig') {
                takten(false);
                auftrag = null;
                verlaufLaden();
                if (window.grafikkarteJetzt) window.grafikkarteJetzt();
            }
        }

        if (zeigen && stand.stuecke && stand.stuecke.length) {
            angezeigt = stand.id;
            stueckeZeigen(stand);
        }
        verlaufMarkieren();
    }

    // ---- Standabfrage ---------------------------------------------------------------------

    function standHolen() {
        if (!auftrag) return;
        fetch(location.pathname + '?handler=Stand&id=' + encodeURIComponent(auftrag),
            { headers: { 'Accept': 'application/json' } })
            .then(function (a) { return a.ok ? a.json() : null; })
            .then(function (stand) {
                if (!stand) return;
                if (stand.fehler && !stand.id) {
                    fehler(stand.fehler);
                    takten(false);
                    auftrag = null;
                    return;
                }
                standZeigen(stand);
            })
            .catch(function () { /* beim nächsten Takt wieder */ });
    }

    function takten(an) {
        if (takt) { clearInterval(takt); takt = null; }
        if (an) { standHolen(); takt = setInterval(standHolen, 2000); }
    }

    // ---- Abschicken und Abbrechen ---------------------------------------------------------

    formular.addEventListener('submit', function (ev) {
        ev.preventDefault();
        fehler('');
        if ((beschreibung.value || '').trim().length < 3) {
            fehler('Bitte beschreibe in ein paar Worten, wie das Lied klingen soll.');
            beschreibung.focus();
            return;
        }

        var daten = new FormData(formular);
        daten.set('zufaellig', zufaelligfeld.checked ? 'true' : 'false');
        if (zufaelligfeld.checked) daten.delete('startwert');
        losknopf.disabled = true;

        var token = formular.querySelector('input[name="__RequestVerificationToken"]');
        fetch(location.pathname + '?handler=Starten', {
            method: 'POST',
            headers: { 'RequestVerificationToken': token ? token.value : '', 'Accept': 'application/json' },
            body: daten
        })
            .then(function (a) { return a.json().then(function (d) { return { ok: a.ok, d: d }; }); })
            .then(function (antwort) {
                if (!antwort.ok || antwort.d.fehler) {
                    fehler(antwort.d.fehler || 'Der Auftrag wurde nicht angenommen.');
                    losknopf.disabled = false;
                    return;
                }
                auftrag = antwort.d.id;
                angezeigt = null;
                stueckeRaeumen();
                zeige(ergebniszeit, false);
                standZeigen(antwort.d);
                takten(true);
                verlaufLaden();
                if (window.grafikkarteJetzt) window.grafikkarteJetzt();
            })
            .catch(function () {
                fehler('Der Server war nicht erreichbar. Bitte noch einmal versuchen.');
                losknopf.disabled = false;
            });
    });

    abbruchknopf.addEventListener('click', function () {
        if (!auftrag) return;
        var token = formular.querySelector('input[name="__RequestVerificationToken"]');
        fetch(location.pathname + '?handler=Abbrechen&id=' + encodeURIComponent(auftrag), {
            method: 'POST',
            headers: { 'RequestVerificationToken': token ? token.value : '', 'Accept': 'application/json' }
        }).catch(function () { /* der Stand zeigt es ohnehin */ });
    });

    // ---- Start ----------------------------------------------------------------------------

    verlaufLaden();
    // Ein Auftrag, der beim Laden der Seite noch läuft: weitermachen, wo es war.
    var offenerAuftrag = formular.dataset.auftrag;
    if (offenerAuftrag) {
        auftrag = offenerAuftrag;
        takten(true);
    }
})();
