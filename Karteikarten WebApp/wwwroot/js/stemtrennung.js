// Seite /stemtrennung: Lied hochladen, auf dem Server trennen lassen, Spuren abholen.
//
// Ablauf: Datei per XMLHttpRequest hochladen (damit es einen echten Hochlade-Fortschritt gibt),
// danach alle zwei Sekunden den Stand abfragen. Gerechnet wird als Hintergrundauftrag, weil
// Cloudflare jede Anfrage nach 100 Sekunden abbricht (Services/Stems/StemAuftraege.cs).
(function () {
    var flaeche = document.getElementById('stem-arbeitsflaeche');
    if (!flaeche) return;

    var formular = document.getElementById('stem-formular');
    var dateifeld = document.getElementById('stem-datei');
    var ablage = document.getElementById('stem-ablage');
    var dateiname = document.getElementById('stem-dateiname');
    var modellwahl = document.getElementById('stem-modell');
    var modellhinweis = document.getElementById('stem-modellhinweis');
    var spurvorschau = document.getElementById('stem-spuren');
    var startknopf = document.getElementById('stem-start');
    var abbruchknopf = document.getElementById('stem-abbrechen');

    var fehlerfeld = document.getElementById('stem-fehler');
    var leer = document.getElementById('stem-leer');
    var arbeit = document.getElementById('stem-arbeit');
    var arbeitstitel = document.getElementById('stem-arbeitstitel');
    var balken = document.getElementById('stem-balken');
    var schrittfeld = document.getElementById('stem-schritt');
    var schrittliste = document.getElementById('stem-schrittliste');
    var ergebnis = document.getElementById('stem-ergebnis');
    var ergebnistitel = document.getElementById('stem-ergebnistitel');
    var spurliste = document.getElementById('stem-spurliste');

    var auftrag = null;      // Kennung des laufenden Auftrags
    var takt = null;         // Zeitgeber für die Standabfrage

    function zeige(element, sichtbar) { element.classList.toggle('d-none', !sichtbar); }

    function fehler(text) {
        fehlerfeld.textContent = text;
        zeige(fehlerfeld, !!text);
    }

    function leeren(element) { while (element.firstChild) element.removeChild(element.firstChild); }

    function schrittMarkieren(name) {
        var reihenfolge = ['hochladen', 'pruefen', 'rechnen', 'fertig'];
        var stelle = reihenfolge.indexOf(name);
        Array.prototype.forEach.call(schrittliste.children, function (punkt, i) {
            punkt.classList.toggle('fw-semibold', i === stelle);
            punkt.classList.toggle('text-decoration-line-through', i < stelle);
        });
    }

    function balkenSetzen(prozent, unbestimmt) {
        balken.style.width = (prozent < 0 ? 100 : prozent) + '%';
        balken.textContent = prozent >= 0 ? prozent + ' %' : '';
        balken.classList.toggle('progress-bar-animated', unbestimmt || prozent < 100);
        balken.parentElement.setAttribute('aria-valuenow', prozent < 0 ? 0 : prozent);
    }

    // ---- Modellauswahl: Hinweis und erwartete Spuren -------------------------------------

    function modellZeigen() {
        var gewaehlt = modellwahl.options[modellwahl.selectedIndex];
        if (!gewaehlt) return;
        modellhinweis.textContent = gewaehlt.getAttribute('data-hinweis') || '';
        spurvorschau.textContent = gewaehlt.getAttribute('data-spuren') || '';
    }
    modellwahl.addEventListener('change', modellZeigen);
    modellZeigen();

    // ---- Datei wählen, auch per Ziehen ----------------------------------------------------

    function dateiZeigen() {
        var datei = dateifeld.files && dateifeld.files[0];
        dateiname.textContent = datei
            ? datei.name + ' · ' + (datei.size / 1024 / 1024).toFixed(1) + ' MB'
            : '';
    }
    dateifeld.addEventListener('change', dateiZeigen);

    ['dragenter', 'dragover'].forEach(function (name) {
        ablage.addEventListener(name, function (ev) {
            ev.preventDefault();
            ablage.classList.add('stem-ablage-aktiv');
        });
    });
    ['dragleave', 'drop'].forEach(function (name) {
        ablage.addEventListener(name, function (ev) {
            ev.preventDefault();
            ablage.classList.remove('stem-ablage-aktiv');
        });
    });
    ablage.addEventListener('drop', function (ev) {
        if (!ev.dataTransfer || !ev.dataTransfer.files || !ev.dataTransfer.files.length) return;
        dateifeld.files = ev.dataTransfer.files;
        dateiZeigen();
    });

    // ---- Hochladen und Auftrag starten ----------------------------------------------------

    formular.addEventListener('submit', function (ev) {
        ev.preventDefault();
        fehler('');
        if (!dateifeld.files || !dateifeld.files.length) { fehler('Bitte zuerst ein Lied auswählen.'); return; }

        startknopf.disabled = true;
        zeige(leer, false);
        zeige(ergebnis, false);
        zeige(arbeit, true);
        arbeitstitel.textContent = dateifeld.files[0].name;
        schrittMarkieren('hochladen');
        schrittfeld.textContent = 'Wird hochgeladen …';
        balkenSetzen(0, false);

        var anfrage = new XMLHttpRequest();
        anfrage.open('POST', formular.action || (location.pathname + '?handler=Starten'));
        anfrage.upload.addEventListener('progress', function (e) {
            if (!e.lengthComputable) return;
            balkenSetzen(Math.round(e.loaded / e.total * 100), false);
            if (e.loaded >= e.total) {
                schrittMarkieren('pruefen');
                schrittfeld.textContent = 'Datei wird geprüft …';
                balkenSetzen(-1, true);
            }
        });
        anfrage.addEventListener('load', function () {
            var antwort = {};
            try { antwort = JSON.parse(anfrage.responseText); } catch (e) { /* unerwartete Antwort */ }
            if (anfrage.status !== 200 || !antwort.id) {
                abschluss(antwort.fehler || 'Das hat nicht geklappt. Bitte noch einmal versuchen.');
                return;
            }
            auftrag = antwort.id;
            standZeigen(antwort);
            beobachten();
        });
        anfrage.addEventListener('error', function () {
            abschluss('Die Verbindung zum Server ist abgebrochen.');
        });
        anfrage.send(new FormData(formular));
    });

    function abschluss(text) {
        startknopf.disabled = false;
        zeige(arbeit, false);
        if (!auftrag) zeige(leer, true);
        if (text) fehler(text);
    }

    // ---- Stand abfragen -------------------------------------------------------------------

    function beobachten() {
        if (takt) clearInterval(takt);
        takt = setInterval(standHolen, 2000);
    }

    function standHolen() {
        if (!auftrag) return;
        fetch(location.pathname + '?handler=Stand&id=' + encodeURIComponent(auftrag), {
            headers: { 'Accept': 'application/json' }
        }).then(function (antwort) {
            if (!antwort.ok) throw new Error('weg');
            return antwort.json();
        }).then(standZeigen).catch(function () {
            clearInterval(takt);
            abschluss('Der Auftrag ist nicht mehr da. Bitte noch einmal starten.');
            auftrag = null;
        });
    }

    function standZeigen(stand) {
        schrittfeld.textContent = stand.schritt || '';
        if (stand.stand === 'wartet') {
            schrittMarkieren('pruefen');
            balkenSetzen(-1, true);
        } else if (stand.stand === 'laeuft') {
            schrittMarkieren('rechnen');
            balkenSetzen(stand.prozent, stand.prozent < 0);
        } else if (stand.stand === 'fertig') {
            if (takt) clearInterval(takt);
            schrittMarkieren('fertig');
            balkenSetzen(100, false);
            spurenZeigen(stand);
            auftrag = null;
            startknopf.disabled = false;
        } else {
            if (takt) clearInterval(takt);
            auftrag = null;
            abschluss(stand.fehler || stand.schritt || 'Abgebrochen.');
        }
    }

    // ---- Ergebnisse -----------------------------------------------------------------------

    function spurenZeigen(stand) {
        zeige(arbeit, false);
        zeige(leer, false);
        zeige(ergebnis, true);
        ergebnistitel.textContent = stand.datei + ' · ' + stand.modell;
        leeren(spurliste);

        (stand.spuren || []).forEach(function (spur) {
            var adresse = location.pathname + '?handler=Datei&id=' + encodeURIComponent(stand.id) + '&nr=' + spur.nr;
            var kasten = document.createElement('div');
            kasten.className = 'stem-spur border rounded p-2 mb-2';

            var kopf = document.createElement('div');
            kopf.className = 'd-flex justify-content-between align-items-center gap-2 mb-1';
            var name = document.createElement('span');
            name.className = 'fw-semibold';
            name.textContent = spur.name;
            var holen = document.createElement('a');
            holen.className = 'btn btn-sm btn-outline-primary';
            holen.href = adresse;
            holen.setAttribute('download', spur.dateiname);
            holen.textContent = '⬇ ' + spur.mb + ' MB';
            kopf.append(name, holen);

            var ton = document.createElement('audio');
            ton.controls = true;
            ton.preload = 'none';
            ton.className = 'w-100';
            ton.src = adresse;

            kasten.append(kopf, ton);
            spurliste.appendChild(kasten);
        });
    }

    // ---- Abbrechen ------------------------------------------------------------------------

    abbruchknopf.addEventListener('click', function () {
        if (!auftrag) return;
        var token = formular.querySelector('input[name="__RequestVerificationToken"]');
        fetch(location.pathname + '?handler=Abbrechen&id=' + encodeURIComponent(auftrag), {
            method: 'POST',
            headers: { 'RequestVerificationToken': token ? token.value : '' }
        }).catch(function () { /* der Stand meldet es ohnehin */ });
    });

    // ---- Nach dem Neuladen an einen offenen Auftrag anknüpfen ------------------------------

    var offen = flaeche.getAttribute('data-laufend');
    if (offen) {
        auftrag = offen;
        zeige(leer, false);
        zeige(arbeit, true);
        startknopf.disabled = true;
        standHolen();
        beobachten();
    }
})();
