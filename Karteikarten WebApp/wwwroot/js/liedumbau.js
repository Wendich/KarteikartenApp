// Seite /liedumbau: eigenes Lied hochladen, auf dem Server umbauen lassen, Ergebnis abholen.
//
// Drei Aufgaben (Pages/Liedumbau/Index.cshtml.cs): Coverversion, Abschnitt neu und
// „neues Lied im selben Stil“. Welche Felder sichtbar sind, hängt an der Wahl.
//
// Ablauf wie auf /musik: abschicken, danach alle zwei Sekunden den Stand abfragen –
// gerechnet wird als Hintergrundauftrag, weil Cloudflare jede Anfrage nach 100 Sekunden
// abbricht. Hochgeladen wird per XMLHttpRequest, damit es einen echten Hochlade-Fortschritt
// gibt (die Datei darf bis 50 MB groß sein).
//
// Die Länge des hochgeladenen Liedes liest der Browser selbst aus der Datei (<audio>), damit
// die Zeitschätzung schon vor dem Hochladen stimmt. Der Server misst sie danach mit ffprobe
// noch einmal – darauf verlassen wir uns, nicht auf die Angabe des Browsers.
//
// Wichtig beim Ton: ein <audio>, das man aus der Seite entfernt, spielt im Browser weiter.
// Jede Stelle, die die Liste räumt oder die Seite verlässt, hält die Abspieler vorher an.
(function () {
    var formular = document.getElementById('umbau-formular');
    if (!formular) return;

    var dateifeld = document.getElementById('umbau-datei');
    var dateiinfo = document.getElementById('umbau-dateiinfo');
    var beschreibung = document.getElementById('umbau-beschreibung');
    var vorlagenfeld = document.getElementById('umbau-vorlagen');
    var vorlagenhinweis = document.getElementById('umbau-vorlagen-hinweis');
    var bereich = document.getElementById('umbau-bereich');
    var vonfeld = document.getElementById('umbau-von');
    var bisfeld = document.getElementById('umbau-bis');
    var stilkasten = document.getElementById('umbau-stil');
    var anzahlfeld = document.getElementById('umbau-anzahl');
    var dauerfeld = document.getElementById('umbau-dauer');
    var dauertext = document.getElementById('umbau-dauer-text');
    var schrittefeld = document.getElementById('umbau-schritte');
    var schrittetext = document.getElementById('umbau-schritte-text');
    var startwertfeld = document.getElementById('umbau-startwert');
    var zufaelligfeld = document.getElementById('umbau-zufaellig');
    var schaetzungfeld = document.getElementById('umbau-schaetzung');
    var losknopf = document.getElementById('umbau-los');
    var abbruchknopf = document.getElementById('umbau-abbrechen');
    var alleAbbruchknopf = document.getElementById('umbau-alle-abbrechen');
    var fehlerfeld = document.getElementById('umbau-fehler');

    var arbeit = document.getElementById('umbau-arbeit');
    var balken = document.getElementById('umbau-balken');
    var schrittfeld = document.getElementById('umbau-schritt');
    var arbeithinweis = document.getElementById('umbau-arbeit-hinweis');
    var ergebniszeit = document.getElementById('umbau-ergebniszeit');
    var stueckliste = document.getElementById('umbau-stuecke');
    var leer = document.getElementById('umbau-leer');
    var verlaufFeld = document.getElementById('umbau-verlauf');
    var verlaufLeer = document.getElementById('umbau-verlauf-leer');

    var auftrag = null;      // Kennung des laufenden Auftrags
    var angezeigt = null;    // Kennung des Auftrags, dessen Ergebnis rechts steht
    var takt = null;         // Zeitgeber für die Standabfrage
    var quelleDauer = 0;     // Länge der gewählten Datei in Sekunden (vom Browser gelesen)

    function zeige(element, sichtbar) { if (element) element.classList.toggle('d-none', !sichtbar); }
    function leeren(element) { while (element.firstChild) element.removeChild(element.firstChild); }

    function fehler(text) {
        fehlerfeld.textContent = text || '';
        zeige(fehlerfeld, !!text);
    }

    function aufgabe() {
        var gewaehlt = formular.querySelector('input[name="aufgabe"]:checked');
        return gewaehlt ? gewaehlt.value : 'cover';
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
            a.load();
        });
    }

    function stueckeRaeumen() {
        tonLoesen();
        leeren(stueckliste);
    }

    window.addEventListener('pagehide', function () { tonLoesen(); });
    document.addEventListener('visibilitychange', function () {
        if (document.hidden) tonAnhalten();
    });

    // ---- Zeiten und Schätzung -------------------------------------------------------------

    function zeitText(sekunden) {
        var m = Math.floor(sekunden / 60);
        var s = Math.round(sekunden % 60);
        return m + ':' + (s < 10 ? '0' : '') + s;
    }

    // Dieselbe gemessene Rechnung wie auf dem Server (Services/Musik/MusikModelle.cs):
    //   neues Lied  60 s Laden + Schritte × (6,35 s + 0,0575 s je Sekunde Musik)
    //   Umbau       25 s Laden + Schritte × (1,40 s + 0,0546 s je Sekunde Musik)
    // Der Umbau ist billiger, weil ACE-Step dafür das Textmodell überspringt (gemessene
    // Rechenzeiten: Quelle 20 s → 21,0 s, 60 s → 37,2 s, 120 s → 61,5 s, 300 s → 142,7 s).
    function schaetzung() {
        var schritte = Number(schrittefeld.value) || 0;
        if (aufgabe() === 'stilvorlage') {
            return 60 + schritte * (6.35 + 0.0575 * (Number(dauerfeld.value) || 0));
        }
        return 25 + schritte * (1.40 + 0.0546 * quelleDauer);
    }

    function anzahl() {
        return Math.max(1, Number(anzahlfeld && anzahlfeld.value) || 1);
    }

    function einstellungenZeigen() {
        var art = aufgabe();
        zeige(bereich, art === 'abschnitt');
        zeige(stilkasten, art === 'stilvorlage');
        schrittetext.textContent = schrittefeld.value;
        dauertext.textContent = zeitText(Number(dauerfeld.value) || 0);

        var stark = schaetzungfeld.querySelector('strong');
        if (!stark) return;
        if (art !== 'stilvorlage' && quelleDauer <= 0) {
            stark.textContent = 'erst nach der Wahl des Liedes';
        } else {
            // Mehrere Lieder rechnen nacheinander, die Zeiten addieren sich also.
            var wieViele = anzahl();
            stark.textContent = 'etwa ' + zeitText(schaetzung() * wieViele) + ' Minuten'
                + (wieViele > 1 ? ' für ' + wieViele + ' Lieder' : '');
        }
    }

    // Länge der gewählten Datei im Browser lesen – nur für die Anzeige und die Schätzung.
    function dateiPruefen() {
        quelleDauer = 0;
        dateiinfo.textContent = '';
        var datei = dateifeld.files && dateifeld.files[0];
        if (!datei) { einstellungenZeigen(); return; }

        var adresse = URL.createObjectURL(datei);
        var ton = document.createElement('audio');
        ton.preload = 'metadata';
        ton.addEventListener('loadedmetadata', function () {
            quelleDauer = isFinite(ton.duration) ? ton.duration : 0;
            URL.revokeObjectURL(adresse);
            if (quelleDauer > 0) {
                dateiinfo.textContent = 'Gewählt: ' + datei.name + ' · ' + zeitText(quelleDauer)
                    + ' · ' + (datei.size / 1024 / 1024).toFixed(1) + ' MB';
                if (bisfeld && !bisfeld.value) bisfeld.placeholder = 'bis zum Ende (' + Math.floor(quelleDauer) + ')';
                if (vonfeld) vonfeld.max = Math.max(0, Math.floor(quelleDauer) - 1);
                if (bisfeld) bisfeld.max = Math.ceil(quelleDauer);
            }
            einstellungenZeigen();
        });
        ton.addEventListener('error', function () {
            URL.revokeObjectURL(adresse);
            dateiinfo.textContent = 'Gewählt: ' + datei.name
                + ' · ' + (datei.size / 1024 / 1024).toFixed(1) + ' MB';
            einstellungenZeigen();
        });
        ton.src = adresse;
    }

    dateifeld.addEventListener('change', dateiPruefen);
    schrittefeld.addEventListener('input', einstellungenZeigen);
    dauerfeld.addEventListener('input', einstellungenZeigen);
    if (anzahlfeld) anzahlfeld.addEventListener('change', einstellungenZeigen);
    formular.querySelectorAll('input[name="aufgabe"]').forEach(function (knopf) {
        knopf.addEventListener('change', einstellungenZeigen);
    });
    zufaelligfeld.addEventListener('change', function () {
        startwertfeld.disabled = zufaelligfeld.checked;
        if (zufaelligfeld.checked) startwertfeld.value = '';
    });
    einstellungenZeigen();

    // ---- Vorlagen für „Wie soll es klingen?“ ----------------------------------------------
    // Die Tags sind keine eigene Liste, sondern nur eine andere Ansicht des Textfeldes:
    // eingeschaltet ist ein Tag genau dann, wenn sein Text im Feld steht. Dadurch bleibt das
    // Feld die einzige Wahrheit – auch wenn von Hand getippt, geändert oder gelöscht wird.
    var HOECHSTZEICHEN = 512;   // wie Pages/Liedumbau/Index.cshtml.cs es abschneidet
    var vorlagentext = vorlagenhinweis ? vorlagenhinweis.textContent : '';   // zum Zurücksetzen

    function vorlagen() {
        return vorlagenfeld ? Array.prototype.slice.call(
            vorlagenfeld.querySelectorAll('.umbau-vorlage')) : [];
    }

    // Überzählige Kommas und Leerzeichen weg, Zeilenumbrüche des Nutzers bleiben stehen.
    function kommasAufraeumen(wert) {
        return wert
            .replace(/[ \t]*,(?:[ \t]*,)+[ \t]*/g, ', ')
            .replace(/^[\s,]+/, '')
            .replace(/[ \t,]+$/, '')
            .replace(/[ \t]{2,}/g, ' ');
    }

    function vorlagenMarkieren() {
        var wert = beschreibung.value;
        vorlagen().forEach(function (tag) {
            var an = wert.indexOf(tag.dataset.text) >= 0;
            tag.classList.toggle('active', an);
            tag.setAttribute('aria-pressed', an ? 'true' : 'false');
        });
    }

    function vorlageSchalten(tag) {
        var text = tag.dataset.text || '';
        var wert = beschreibung.value;

        if (wert.indexOf(text) >= 0) {
            wert = kommasAufraeumen(wert.split(text).join(''));
        } else {
            var neuerWert = kommasAufraeumen(wert ? wert + ', ' + text : text);
            if (neuerWert.length > HOECHSTZEICHEN) {
                if (vorlagenhinweis) {
                    vorlagenhinweis.textContent = 'Das Feld ist voll (höchstens '
                        + HOECHSTZEICHEN + ' Zeichen). Nimm erst einen Stichpunkt weg.';
                }
                return;
            }
            wert = neuerWert;
        }

        beschreibung.value = wert;
        if (vorlagenhinweis) vorlagenhinweis.textContent = vorlagentext;   // „Feld ist voll“ weg
        vorlagenMarkieren();
    }

    if (vorlagenfeld) {
        vorlagen().forEach(function (tag) {
            tag.addEventListener('click', function () { vorlageSchalten(tag); });
        });
        beschreibung.addEventListener('input', vorlagenMarkieren);
        vorlagenMarkieren();
    }

    // ---- Verlauf links --------------------------------------------------------------------

    function standKurz(stand) {
        if (stand === 'fertig') return 'fertig';
        if (stand === 'laeuft') return 'rechnet';
        if (stand === 'wartet') return 'wartet';
        if (stand === 'fehler') return 'Fehler';
        return 'abgebrochen';
    }

    function verlaufMarkieren() {
        // Nur die Eintraege selbst (die haben eine Kennung), nicht die Abbruchkreuze.
        verlaufFeld.querySelectorAll('button[data-id]').forEach(function (knopf) {
            knopf.classList.toggle('active', knopf.dataset.id === (angezeigt || auftrag));
        });
    }

    function verlaufZeigen(eintraege) {
        leeren(verlaufFeld);
        zeige(verlaufLeer, eintraege.length === 0);
        eintraege.forEach(function (e) {
            var knopf = document.createElement('button');
            knopf.type = 'button';
            knopf.className = 'btn btn-outline-secondary btn-sm text-start umbau-eintrag';
            knopf.dataset.id = e.id;

            var oben = document.createElement('span');
            oben.className = 'd-block fw-semibold text-truncate';
            oben.textContent = e.titel;
            var mitte = document.createElement('span');
            mitte.className = 'd-block';
            mitte.textContent = e.datum + ' · ' + e.uhrzeit;
            var unten = document.createElement('span');
            unten.className = 'd-block text-truncate opacity-75';
            unten.textContent = e.aufgabe + ' · ' + standKurz(e.stand) + ' · ' + e.laenge;

            knopf.appendChild(oben);
            knopf.appendChild(mitte);
            knopf.appendChild(unten);
            knopf.addEventListener('click', function () { eintragZeigen(e.id); });

            // Ein offener Auftrag laesst sich einzeln aus der Schlange nehmen. Der Knopf steht
            // neben dem Eintrag, nicht darin: ein Knopf in einem Knopf ist kein gueltiges HTML.
            if (!e.offen) {
                verlaufFeld.appendChild(knopf);
                return;
            }
            var zeile = document.createElement('div');
            zeile.className = 'd-flex align-items-stretch gap-1';
            knopf.classList.add('flex-grow-1');
            knopf.style.minWidth = '0';
            var weg = document.createElement('button');
            weg.type = 'button';
            weg.className = 'btn btn-outline-danger btn-sm umbau-eintrag';
            weg.title = 'Diesen Auftrag abbrechen';
            weg.setAttribute('aria-label', 'Auftrag abbrechen');
            weg.textContent = '✕';
            weg.addEventListener('click', function () { abbrechen(e.id); });
            zeile.appendChild(knopf);
            zeile.appendChild(weg);
            verlaufFeld.appendChild(zeile);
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
        ergebniszeit.textContent = stand.aufgabe + ' · ' + stand.datum + ' um ' + stand.uhrzeit
            + ' · ' + stand.laenge + (stand.abschnitt ? ' · Abschnitt ' + stand.abschnitt : '');
        zeige(ergebniszeit, true);

        stand.stuecke.forEach(function (s) {
            var kasten = document.createElement('div');
            kasten.className = 'umbau-stueck';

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
        var offene = typeof stand.offene === 'number' ? stand.offene : 1;
        arbeithinweis.textContent = 'Geschätzt etwa ' + stand.schaetzung + ' Minuten · '
            + stand.aufgabe + ' · ' + stand.laenge
            + (offene > 1 ? ' · noch ' + (offene - 1) + ' danach in der Schlange' : '');
    }

    function standZeigen(stand) {
        var laufender = stand.id === auftrag;
        var zeigen = angezeigt === null ? laufender : angezeigt === stand.id;
        var naechstesZeigen = false;

        if (laufender) {
            var offen = stand.stand === 'wartet' || stand.stand === 'laeuft';
            zeige(abbruchknopf, offen);
            // „Ganze Reihe abbrechen“ nur, wenn ueberhaupt mehr als eines offen ist.
            if (alleAbbruchknopf) {
                zeige(alleAbbruchknopf, offen && (stand.offene || 0) > 1);
            }
            losknopf.disabled = offen;
            if (offen) {
                arbeitZeigen(stand);
                zeige(leer, false);
            } else {
                zeige(arbeit, false);
                losknopf.disabled = false;
            }
            // Mehrere Lieder aus einer Vorlage: ist eines fertig, hängt sich die Anzeige an
            // das nächste noch offene. Welches das ist, sagt der Server („naechste“) – die
            // Seite muss sich dafür nichts merken und findet die Reihe auch nach dem
            // Neuladen wieder.
            var weiter = stand.naechste && stand.naechste !== stand.id ? stand.naechste : null;
            if (stand.stand === 'fehler' || stand.stand === 'abgebrochen') {
                fehler(stand.fehler || 'Der Umbau ist fehlgeschlagen.');
                auftrag = weiter;
                angezeigt = weiter ? null : angezeigt;
                if (!weiter) takten(false);
                verlaufLaden();
                if (window.grafikkarteJetzt) window.grafikkarteJetzt();
                return;
            }
            if (stand.stand === 'fertig') {
                auftrag = weiter;
                // Das fertige Lied steht gleich rechts (unten in dieser Funktion). Danach
                // wieder auf „nichts gewählt“ stellen, damit auch das nächste der Reihe von
                // selbst erscheint, sobald es fertig ist.
                naechstesZeigen = weiter !== null;
                if (!weiter) takten(false);
                verlaufLaden();
                if (window.grafikkarteJetzt) window.grafikkarteJetzt();
            }
        }

        if (zeigen && stand.stuecke && stand.stuecke.length) {
            angezeigt = stand.id;
            stueckeZeigen(stand);
        }
        if (naechstesZeigen) angezeigt = null;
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

        if (!dateifeld.files || !dateifeld.files[0]) {
            fehler('Bitte ein Lied auswählen, mit dem gearbeitet werden soll.');
            dateifeld.focus();
            return;
        }
        if ((beschreibung.value || '').trim().length < 3) {
            fehler(aufgabe() === 'abschnitt'
                ? 'Bitte beschreibe in ein paar Worten, was an dieser Stelle entstehen soll.'
                : 'Bitte beschreibe in ein paar Worten, wie es klingen soll.');
            beschreibung.focus();
            return;
        }
        if (aufgabe() === 'abschnitt' && bisfeld.value
            && Number(bisfeld.value) <= Number(vonfeld.value || 0)) {
            fehler('Der Abschnitt muss nach seinem Anfang enden.');
            bisfeld.focus();
            return;
        }

        var daten = new FormData(formular);
        daten.set('zufaellig', zufaelligfeld.checked ? 'true' : 'false');
        if (zufaelligfeld.checked) daten.delete('startwert');
        losknopf.disabled = true;
        zeige(arbeit, true);
        schrittfeld.textContent = 'Lied wird hochgeladen …';
        balken.style.width = '2%';
        arbeithinweis.textContent = '';
        zeige(leer, false);

        var token = formular.querySelector('input[name="__RequestVerificationToken"]');
        // XMLHttpRequest statt fetch: nur so gibt es einen echten Hochlade-Fortschritt.
        var anfrage = new XMLHttpRequest();
        anfrage.open('POST', location.pathname + '?handler=Starten');
        anfrage.setRequestHeader('RequestVerificationToken', token ? token.value : '');
        anfrage.setRequestHeader('Accept', 'application/json');
        anfrage.upload.addEventListener('progress', function (ev) {
            if (!ev.lengthComputable) return;
            var anteil = Math.round(ev.loaded / ev.total * 100);
            balken.style.width = Math.max(2, anteil) + '%';
            schrittfeld.textContent = 'Lied wird hochgeladen … ' + anteil + ' %';
        });
        anfrage.addEventListener('load', function () {
            var antwort = null;
            try { antwort = JSON.parse(anfrage.responseText); } catch (e) { antwort = null; }
            if (anfrage.status < 200 || anfrage.status > 299 || !antwort || antwort.fehler) {
                // 413 und 401/403 kommen ohne JSON: zu grosse Anfrage, oder die Anmeldung ist
                // abgelaufen. Ohne diese Faelle stuende hier nur „nicht angenommen“.
                var grund = (antwort && antwort.fehler)
                    || (anfrage.status === 413
                        ? 'Die Datei ist zu groß. Wandle sie vorher in MP3 um '
                          + '(eine WAV-Datei ist etwa zehnmal so groß).'
                        : anfrage.status === 401 || anfrage.status === 403
                            ? 'Die Anmeldung ist abgelaufen. Bitte die Seite neu laden.'
                            : anfrage.status === 429
                                ? 'Zu viele Anfragen in kurzer Zeit. Bitte kurz warten.'
                                : 'Der Auftrag wurde nicht angenommen (Antwort '
                                  + anfrage.status + ').');
                fehler(grund);
                zeige(arbeit, false);
                losknopf.disabled = false;
                return;
            }
            auftrag = antwort.id;
            angezeigt = null;
            stueckeRaeumen();
            zeige(ergebniszeit, false);
            if (antwort.gestartet > 1 && antwort.gestartet < anzahl()) {
                // Mehr als die Tagesgrenze erlaubt wurde nicht angenommen.
                fehler('Es sind ' + antwort.gestartet + ' Lieder in der Schlange – mehr erlaubt '
                    + 'deine Tagesgrenze heute nicht.');
            }
            standZeigen(antwort);
            takten(true);
            verlaufLaden();
            if (window.grafikkarteJetzt) window.grafikkarteJetzt();
        });
        anfrage.addEventListener('error', function () {
            fehler('Der Server war nicht erreichbar. Bitte noch einmal versuchen.');
            zeige(arbeit, false);
            losknopf.disabled = false;
        });
        anfrage.send(daten);
    });

    // Abbrechen: einer, oder die ganze Reihe. Der Stand zeigt das Ergebnis ohnehin beim
    // naechsten Takt, darum braucht hier nichts auf die Antwort zu warten.
    function abbrechen(id) {
        var token = formular.querySelector('input[name="__RequestVerificationToken"]');
        var adresse = id
            ? location.pathname + '?handler=Abbrechen&id=' + encodeURIComponent(id)
            : location.pathname + '?handler=AlleAbbrechen';
        return fetch(adresse, {
            method: 'POST',
            headers: { 'RequestVerificationToken': token ? token.value : '', 'Accept': 'application/json' }
        }).then(function () { verlaufLaden(); })
            .catch(function () { /* der Stand zeigt es ohnehin */ });
    }

    abbruchknopf.addEventListener('click', function () {
        if (auftrag) abbrechen(auftrag);
    });

    if (alleAbbruchknopf) {
        alleAbbruchknopf.addEventListener('click', function () { abbrechen(null); });
    }

    // ---- Start ----------------------------------------------------------------------------

    verlaufLaden();
    // Ein Auftrag, der beim Laden der Seite noch läuft: weitermachen, wo es war.
    var offenerAuftrag = formular.dataset.auftrag;
    if (offenerAuftrag) {
        auftrag = offenerAuftrag;
        takten(true);
    }
})();
