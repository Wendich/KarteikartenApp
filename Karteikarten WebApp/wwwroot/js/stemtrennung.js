// Seite /stemtrennung: Lied hochladen, auf dem Server trennen lassen, Spuren abholen.
//
// Ablauf: Datei per XMLHttpRequest hochladen (damit es einen echten Hochlade-Fortschritt gibt),
// danach alle zwei Sekunden den Stand abfragen. Gerechnet wird als Hintergrundauftrag, weil
// Cloudflare jede Anfrage nach 100 Sekunden abbricht (Services/Stems/StemAuftraege.cs).
//
// Links steht der Verlauf: alle noch vorhandenen Trennungen des Kontos mit Datum und Uhrzeit.
// Ein Klick darauf holt den Stand und zeigt die Spuren rechts wieder an. Darunter die
// Warteschlange: man kann mehrere Lieder auf einmal aufgeben, gerechnet wird eines nach dem
// anderen. Beide Listen kommen aus derselben Abfrage (?handler=Verlauf) und werden nur neu
// gezeichnet, wenn sich wirklich etwas geändert hat.
//
// Wichtig beim Ton: ein <audio>, das man aus der Seite entfernt, spielt im Browser weiter
// (es hängt dann nur noch im Speicher). Jede Stelle, die die Spurliste räumt oder die Seite
// verlässt, muss die Abspieler deshalb vorher anhalten – siehe tonLoesen().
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
    var dauerfeld = document.getElementById('stem-dauer');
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
    var ergebniszeit = document.getElementById('stem-ergebniszeit');
    var spurliste = document.getElementById('stem-spurliste');
    var verlaufFeld = document.getElementById('stem-verlauf');
    var verlaufLeer = document.getElementById('stem-verlauf-leer');
    var schlangeKarte = document.getElementById('stem-schlange-karte');
    var schlangeFeld = document.getElementById('stem-schlange');
    var schlangeZahl = document.getElementById('stem-schlange-zahl');

    var auftrag = null;      // Kennung des laufenden Auftrags
    var angezeigt = null;    // Kennung des Auftrags, dessen Spuren rechts stehen (null = der laufende)
    var takt = null;         // Zeitgeber für die Standabfrage
    var schlange = [];       // offene Aufträge, ältester zuerst – die Warteschlange
    var plaetze = 1;         // wie viele das Konto gleichzeitig haben darf (sagt der Server)
    var hochladend = false;  // solange noch Dateien hochgehen, gehört der Startknopf dem Upload
    var letzteListe = '';    // Fingerabdruck der Listen, damit nicht alle zwei Sekunden neu gezeichnet wird

    function zeige(element, sichtbar) { element.classList.toggle('d-none', !sichtbar); }

    function fehler(text) {
        fehlerfeld.textContent = text;
        zeige(fehlerfeld, !!text);
    }

    function leeren(element) { while (element.firstChild) element.removeChild(element.firstChild); }

    // ---- Ton: nur einer gleichzeitig, und Ruhe beim Verlassen der Seite -------------------

    function abspieler() { return spurliste.querySelectorAll('audio'); }

    // Hält alle Abspieler an, die Stelle im Lied bleibt erhalten.
    function tonAnhalten() {
        Array.prototype.forEach.call(abspieler(), function (ton) {
            try { ton.pause(); } catch (e) { /* schon weg */ }
        });
    }

    // Hält an und löst die Quelle. Nötig, bevor ein Abspieler aus der Seite entfernt wird:
    // ein abgetrenntes <audio> spielt sonst weiter, und niemand kann es noch anhalten.
    function tonLoesen() {
        Array.prototype.forEach.call(abspieler(), function (ton) {
            try {
                ton.pause();
                ton.removeAttribute('src');
                ton.load();
            } catch (e) { /* schon weg */ }
        });
    }

    // Spurliste räumen – immer hierüber, nie mit leeren() allein.
    function spurenRaeumen() {
        tonLoesen();
        leeren(spurliste);
    }

    // Beim Weggehen ist Schluss: Seitenwechsel, Fenster zu, oder nur noch im Hintergrund
    // (Reiter gewechselt, Fenster verkleinert, Desktop-App verlassen).
    window.addEventListener('pagehide', function (ev) {
        if (ev && ev.persisted) tonAnhalten(); else tonLoesen();
    });
    document.addEventListener('visibilitychange', function () {
        if (document.hidden) tonAnhalten();
    });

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

    // ---- Verlauf links: alle Trennungen des Kontos mit Datum und Uhrzeit ------------------

    function standKurz(eintrag) {
        if (eintrag.stand === 'fertig') return eintrag.spuren + (eintrag.spuren === 1 ? ' Spur' : ' Spuren');
        if (eintrag.stand === 'laeuft') return 'läuft gerade …';
        if (eintrag.stand === 'wartet') return 'wartet …';
        if (eintrag.stand === 'abgebrochen') return 'abgebrochen';
        return 'hat nicht geklappt';
    }

    function verlaufMarkieren() {
        var dran = angezeigt || auftrag;
        Array.prototype.forEach.call(verlaufFeld.children, function (knopf) {
            knopf.classList.toggle('active', knopf.getAttribute('data-id') === dran);
        });
    }

    function verlaufZeigen(eintraege) {
        leeren(verlaufFeld);
        zeige(verlaufLeer, eintraege.length === 0);
        eintraege.forEach(function (eintrag) {
            var knopf = document.createElement('button');
            knopf.type = 'button';
            knopf.className = 'stem-eintrag btn btn-sm btn-outline-secondary text-start w-100 mb-2';
            knopf.setAttribute('data-id', eintrag.id);

            var zeit = document.createElement('span');
            zeit.className = 'd-block fw-semibold';
            zeit.textContent = eintrag.datum + ' · ' + eintrag.uhrzeit + ' Uhr';
            var name = document.createElement('span');
            name.className = 'd-block text-truncate';
            name.title = eintrag.datei;
            name.textContent = eintrag.datei;
            var unten = document.createElement('span');
            // Nicht text-body-secondary: auf dem hellen, angeklickten Knopf wäre es unlesbar.
            unten.className = 'd-block text-truncate opacity-75';
            unten.textContent = standKurz(eintrag) + ' · ' + eintrag.modell;

            knopf.append(zeit, name, unten);
            knopf.addEventListener('click', function () { eintragZeigen(eintrag.id); });
            verlaufFeld.appendChild(knopf);
        });
        verlaufMarkieren();
    }

    function verlaufLaden() {
        return fetch(location.pathname + '?handler=Verlauf', {
            headers: { 'Accept': 'application/json' }
        }).then(function (antwort) {
            if (!antwort.ok) throw new Error('weg');
            return antwort.json();
        }).then(function (antwort) {
            var eintraege = antwort.eintraege || [];
            plaetze = antwort.schlangePlaetze || 1;
            // Der Verlauf kommt neueste zuerst; die Schlange soll umgekehrt stehen, damit oben
            // das Lied steht, das als Nächstes fertig wird.
            schlange = eintraege.filter(function (e) { return e.offen; }).slice().reverse();
            listenZeigen(eintraege);
        }).catch(function () { /* der Verlauf ist nur Beigabe, die Seite läuft ohne ihn */ });
    }

    // Zeichnet Verlauf und Schlange, aber nur wenn sich etwas geändert hat: sonst würde die
    // Abfrage alle zwei Sekunden die Knöpfe neu bauen und unter dem Mauszeiger wegziehen.
    function listenZeigen(eintraege) {
        // Der Startknopf hängt absichtlich nicht am Fingerabdruck unten: er muss auch dann
        // wieder freigegeben werden, wenn sich an den Listen nichts geändert hat – etwa wenn
        // eine Datei schon bei der Prüfung abgelehnt wurde und also gar kein Auftrag entstand.
        if (!hochladend) startknopf.disabled = schlange.length >= plaetze;

        var abdruck = eintraege.map(function (e) {
            return e.id + ':' + e.stand + ':' + e.spuren + ':' + e.platz;
        }).join('|');
        if (abdruck === letzteListe) return;
        letzteListe = abdruck;
        verlaufZeigen(eintraege);
        schlangeZeigen();
    }

    // ---- Warteschlange unter dem Verlauf -------------------------------------------------

    function schlangeZeigen() {
        leeren(schlangeFeld);
        zeige(schlangeKarte, schlange.length > 0);
        schlangeZahl.textContent = schlange.length ? String(schlange.length) : '';

        schlange.forEach(function (eintrag) {
            var zeile = document.createElement('li');
            zeile.className = 'd-flex align-items-center gap-2 mb-2';

            // Platz 0 heißt: wird gerade gerechnet. Die Zahl ist die Stelle in der Schlange
            // des ganzen Servers, nicht nur der eigenen – deshalb kann sie größer sein als
            // die Zahl der eigenen Lieder.
            var platz = document.createElement('span');
            platz.className = 'badge flex-shrink-0 ' + (eintrag.platz === 0 ? 'text-bg-primary' : 'text-bg-secondary');
            platz.textContent = eintrag.platz === 0 ? '▶' : String(eintrag.platz);
            platz.title = eintrag.platz === 0
                ? 'Wird gerade gerechnet.'
                : 'Platz ' + eintrag.platz + ' in der Schlange des Servers.';

            var name = document.createElement('button');
            name.type = 'button';
            name.className = 'btn btn-link btn-sm p-0 text-start text-truncate flex-grow-1';
            name.textContent = eintrag.datei;
            name.title = eintrag.datei + ' · ' + eintrag.modell;
            name.addEventListener('click', function () { eintragZeigen(eintrag.id); });

            var weg = document.createElement('button');
            weg.type = 'button';
            weg.className = 'btn btn-sm btn-outline-danger py-0 px-1 flex-shrink-0';
            weg.textContent = '✕';
            weg.setAttribute('aria-label', 'Dieses Lied aus der Warteschlange nehmen');
            weg.title = eintrag.platz === 0 ? 'Laufende Trennung abbrechen' : 'Aus der Schlange nehmen';
            weg.addEventListener('click', function () { abbrechen(eintrag.id); });

            zeile.append(platz, name, weg);
            schlangeFeld.appendChild(zeile);
        });
    }

    function abbrechen(id) {
        var marke = formular.querySelector('input[name="__RequestVerificationToken"]');
        return fetch(location.pathname + '?handler=Abbrechen&id=' + encodeURIComponent(id), {
            method: 'POST',
            headers: { 'RequestVerificationToken': marke ? marke.value : '' }
        }).then(verlaufLaden).catch(function () { /* der Stand meldet es ohnehin */ });
    }

    // Ein Klick im Verlauf: Stand holen und rechts zeigen.
    function eintragZeigen(id) {
        fehler('');
        fetch(location.pathname + '?handler=Stand&id=' + encodeURIComponent(id), {
            headers: { 'Accept': 'application/json' }
        }).then(function (antwort) {
            if (!antwort.ok) throw new Error('weg');
            return antwort.json();
        }).then(function (stand) {
            angezeigt = id;
            standZeigen(stand);
            verlaufMarkieren();
        }).catch(function () {
            fehler('Diesen Eintrag gibt es nicht mehr.');
            verlaufLaden();
        });
    }

    // ---- Modellauswahl: Hinweis und erwartete Spuren -------------------------------------

    // Was das Modell kostet, steht jetzt vor dem Hochladen da – vorher erfuhr man erst nach
    // einer Stunde, dass es nicht reicht. Beide Zahlen kommen gemessen vom Server.
    function minuten(sekunden) {
        var m = Math.floor(sekunden / 60), s = Math.round(sekunden % 60);
        return m + ':' + (s < 10 ? '0' : '') + s;
    }

    function modellZeigen() {
        var gewaehlt = modellwahl.options[modellwahl.selectedIndex];
        if (!gewaehlt) return;
        modellhinweis.textContent = gewaehlt.getAttribute('data-hinweis') || '';
        spurvorschau.textContent = gewaehlt.getAttribute('data-spuren') || '';

        var faktor = parseFloat(gewaehlt.getAttribute('data-faktor'));
        var hoechst = parseInt(gewaehlt.getAttribute('data-hoechst'), 10);
        if (!dauerfeld || !isFinite(faktor) || !isFinite(hoechst)) return;
        dauerfeld.textContent = 'Rechenzeit etwa das ' + faktor.toString().replace('.', ',')
            + '-fache der Spielzeit – ein Lied von 3 Minuten also ungefähr '
            + minuten(180 * faktor) + ' Minuten. Höchstens ' + minuten(hoechst) + ' Minuten Lied.';
        dauerfeld.className = faktor >= 5 ? 'small mb-1 text-warning-emphasis fw-semibold' : 'small mb-1 text-muted';
    }
    modellwahl.addEventListener('change', modellZeigen);
    modellZeigen();

    // ---- Datei wählen, auch per Ziehen ----------------------------------------------------

    // Die Grenze des Servers (Stems:HoechstMb). Eine Datei darueber nimmt der Server nicht an,
    // und ueber dem Groessenlimit der Anfrage bricht sie sogar ohne Begruendung ab - darum
    // sagt die Seite es schon bei der Wahl.
    function hoechstBytes() {
        var wert = parseInt(dateifeld.getAttribute('data-hoechst-bytes'), 10);
        return isFinite(wert) && wert > 0 ? wert : 0;
    }

    function zuGross(datei) {
        var grenze = hoechstBytes();
        return grenze > 0 && datei.size > grenze;
    }

    function grenzeText() {
        return 'Die Datei ist größer als '
            + (dateifeld.getAttribute('data-hoechst-mb') || '50') + ' MB.';
    }

    function dateiZeigen() {
        var dateien = dateifeld.files;
        if (!dateien || !dateien.length) { dateiname.textContent = ''; return; }
        var bytes = 0, zuGrosse = [];
        for (var i = 0; i < dateien.length; i++) {
            bytes += dateien[i].size;
            if (zuGross(dateien[i])) zuGrosse.push(dateien[i].name);
        }
        var mb = (bytes / 1024 / 1024).toFixed(1);
        dateiname.textContent = dateien.length === 1
            ? dateien[0].name + ' · ' + mb + ' MB'
            : dateien.length + ' Lieder · ' + mb + ' MB zusammen';
        if (zuGrosse.length) {
            dateiname.textContent += ' – ' + grenzeText()
                + ' Zu groß: ' + zuGrosse.join(', ')
                + '. Wandle sie vorher in MP3 um (eine WAV-Datei ist etwa zehnmal so groß).';
            dateiname.classList.add('text-danger');
        } else {
            dateiname.classList.remove('text-danger');
        }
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
        var dateien = dateifeld.files ? Array.prototype.slice.call(dateifeld.files) : [];
        if (!dateien.length) { fehler('Bitte zuerst ein Lied auswählen.'); return; }

        hochladend = true;
        startknopf.disabled = true;
        angezeigt = null;      // ab jetzt zeigt die rechte Spalte wieder den laufenden Auftrag
        spurenRaeumen();       // alte Spuren samt Abspielern weg, sonst spielen sie weiter
        zeige(leer, false);
        zeige(ergebnis, false);
        zeige(arbeit, true);
        nacheinanderHochladen(dateien, 0, []);
    });

    // Jede Datei wird einzeln hochgeladen und einzeln in die Schlange gestellt – nacheinander,
    // nicht gleichzeitig: so bleibt die Reihenfolge die, in der man sie ausgewählt hat, und ein
    // abgelehntes Lied hält die anderen nicht auf.
    function nacheinanderHochladen(dateien, nr, schiefgegangen) {
        if (nr >= dateien.length) {
            hochladend = false;
            dateifeld.value = '';
            dateiZeigen();
            if (schiefgegangen.length) fehler(schiefgegangen.join(' '));
            if (!auftrag && !schlange.length) { zeige(arbeit, false); zeige(leer, true); }
            verlaufLaden();
            beobachten();
            return;
        }

        var datei = dateien[nr];
        if (zuGross(datei)) {
            // Gar nicht erst hochladen: der Server bricht die Anfrage sonst am Groessenlimit
            // ab, und das kommt ohne Begruendung zurueck.
            schiefgegangen.push('„' + datei.name + '“: ' + grenzeText()
                + ' Wandle sie vorher in MP3 um.');
            nacheinanderHochladen(dateien, nr + 1, schiefgegangen);
            return;
        }
        arbeitstitel.textContent = dateien.length > 1
            ? datei.name + ' (' + (nr + 1) + ' von ' + dateien.length + ')'
            : datei.name;
        schrittMarkieren('hochladen');
        schrittfeld.textContent = 'Wird hochgeladen …';
        balkenSetzen(0, false);

        // FormData wird hier selbst gebaut, weil nur eine der gewählten Dateien hineingehört.
        // Die Fälschungsmarke muss deshalb von Hand mit – sie steckt nicht mehr automatisch drin.
        var daten = new FormData();
        daten.append('datei', datei);
        daten.append('modell', modellwahl.value);
        var formatwahl = document.getElementById('stem-format');
        if (formatwahl) daten.append('format', formatwahl.value);
        var marke = formular.querySelector('input[name="__RequestVerificationToken"]');
        if (marke) daten.append('__RequestVerificationToken', marke.value);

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
                // 413 und 302 kommen ohne JSON: zu grosse Anfrage, oder die Anmeldung ist
                // abgelaufen und der Server hat auf die Anmeldeseite geschickt.
                var grund = antwort.fehler
                    || (anfrage.status === 413
                        ? grenzeText() + ' Wandle sie vorher in MP3 um.'
                        : anfrage.status === 401 || anfrage.status === 403
                            ? 'Die Anmeldung ist abgelaufen. Bitte die Seite neu laden.'
                            : anfrage.status === 429
                                ? 'Zu viele Anfragen in kurzer Zeit. Bitte kurz warten.'
                                : 'Das hat nicht geklappt (Antwort ' + anfrage.status + ').');
                schiefgegangen.push('„' + datei.name + '“: ' + grund);
            } else if (!auftrag) {
                // Das erste angenommene Lied bekommt die rechte Spalte.
                auftrag = antwort.id;
                standZeigen(antwort);
            }
            nacheinanderHochladen(dateien, nr + 1, schiefgegangen);
        });
        anfrage.addEventListener('error', function () {
            schiefgegangen.push('„' + datei.name + '“: Die Verbindung zum Server ist abgebrochen.');
            nacheinanderHochladen(dateien, nr + 1, schiefgegangen);
        });
        anfrage.send(daten);
    }

    // Der Fortschrittsbereich rechts.
    function arbeitZeigen(stand) {
        zeige(leer, false);
        zeige(ergebnis, false);
        zeige(arbeit, true);
        if (stand && stand.datei) arbeitstitel.textContent = stand.datei;
    }

    // ---- Stand abfragen -------------------------------------------------------------------

    function beobachten() {
        if (takt) clearInterval(takt);
        takt = setInterval(taktSchlag, 2000);
    }

    function aufhoeren() {
        if (takt) { clearInterval(takt); takt = null; }
    }

    // Ein Schlag: erst die beiden Listen holen – sie sagen, was überhaupt noch offen ist –,
    // danach der Fortschritt des Auftrags, der rechts gezeigt wird. Ist der fertig, übernimmt
    // das nächste Lied der Schlange, damit die Abfrage ohne Zutun weiterläuft. Steht nichts
    // mehr offen, hört der Takt von selbst auf.
    function taktSchlag() {
        verlaufLaden().then(function () {
            if (!auftrag && schlange.length) auftrag = schlange[0].id;
            if (!auftrag && !hochladend) { aufhoeren(); return; }
            if (auftrag) standHolen();
        });
    }

    function standHolen() {
        if (!auftrag) return;
        fetch(location.pathname + '?handler=Stand&id=' + encodeURIComponent(auftrag), {
            headers: { 'Accept': 'application/json' }
        }).then(function (antwort) {
            if (!antwort.ok) throw new Error('weg');
            return antwort.json();
        }).then(standZeigen).catch(function () {
            auftrag = null;
            fehler('Der Auftrag ist nicht mehr da. Bitte noch einmal starten.');
            verlaufLaden();
        });
    }

    // Zeigt einen Stand rechts an. Er kommt entweder vom laufenden Auftrag (Abfrage alle zwei
    // Sekunden) oder von einem Klick im Verlauf. Gezeigt wird nur, was gerade gemeint ist: wer
    // links einen alten Eintrag angeklickt hat, behält ihn, während hinten weitergerechnet wird.
    function standZeigen(stand) {
        var laufender = stand.id === auftrag;
        var zeigen = angezeigt === null ? laufender : angezeigt === stand.id;
        var fertig = stand.stand === 'fertig';
        var erledigt = fertig || stand.stand === 'fehler' || stand.stand === 'abgebrochen';

        // Beide Listen laufen über den Takt mit (taktSchlag holt sie alle zwei Sekunden), hier
        // wird nur vermerkt, dass dieser Auftrag durch ist. Ob der Takt weiterläuft und ob der
        // Startknopf freigegeben wird, entscheiden taktSchlag und listenZeigen.
        if (laufender && erledigt) auftrag = null;
        if (!zeigen) {
            verlaufMarkieren();
            return;
        }

        schrittfeld.textContent = stand.schritt || '';
        if (stand.stand === 'wartet') {
            arbeitZeigen(stand);
            schrittMarkieren('pruefen');
            balkenSetzen(-1, true);
        } else if (stand.stand === 'laeuft') {
            arbeitZeigen(stand);
            schrittMarkieren('rechnen');
            balkenSetzen(stand.prozent, stand.prozent < 0);
        } else if (fertig) {
            schrittMarkieren('fertig');
            balkenSetzen(100, false);
            spurenZeigen(stand);
        } else {
            spurenRaeumen();
            zeige(arbeit, false);
            zeige(ergebnis, false);
            zeige(leer, false);
            fehler(stand.fehler || stand.schritt || 'Abgebrochen.');
        }
        verlaufMarkieren();
    }

    // ---- Ergebnisse -----------------------------------------------------------------------

    function spurenZeigen(stand) {
        angezeigt = stand.id;
        zeige(arbeit, false);
        zeige(leer, false);
        zeige(ergebnis, true);
        ergebnistitel.textContent = stand.datei + ' · ' + stand.modell;
        ergebniszeit.textContent = stand.datum
            ? 'Getrennt am ' + stand.datum + ' um ' + stand.uhrzeit + ' Uhr'
            : '';
        spurenRaeumen();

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

            // Nur einer spielt: wer anfängt, hält die anderen an.
            ton.addEventListener('play', function () {
                Array.prototype.forEach.call(abspieler(), function (anderer) {
                    if (anderer === ton) return;
                    try { anderer.pause(); } catch (e) { /* schon weg */ }
                });
            });

            kasten.append(kopf, ton);
            spurliste.appendChild(kasten);
        });
    }

    // ---- Abbrechen ------------------------------------------------------------------------

    abbruchknopf.addEventListener('click', function () {
        if (auftrag) abbrechen(auftrag);
    });

    // ---- Nach dem Neuladen an einen offenen Auftrag anknüpfen ------------------------------

    verlaufLaden();

    var offen = flaeche.getAttribute('data-laufend');
    if (offen) {
        auftrag = offen;
        zeige(leer, false);
        zeige(arbeit, true);
        standHolen();
        beobachten();
    }
})();
