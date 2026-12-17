// OpenCV-Werkzeuge von „Foto retten“: Scan geraderuecken, entzerren, lokaler Kontrast,
// Staub entfernen.
//
// Das sind die Dinge, die sich mit der blossen Leinwand nicht vernuenftig machen lassen
// und die trotzdem NICHTS erfinden – es ist Rechnung, kein Modell. Dafuer kostet opencv.js
// beim ersten Klick rund 13 MB. Deshalb wird die Bibliothek erst geladen, wenn jemand einen
// dieser Knoepfe drueckt, und danach vom Browser zwischengespeichert.
//
// Wichtig bei OpenCV im Browser: Jede Mat muss von Hand wieder freigegeben werden
// (.delete()), sonst laeuft der WebAssembly-Speicher nach wenigen Bildern voll. Darum hat
// jede Funktion hier ein try/finally mit einer Aufraeumliste.
(function () {
    'use strict';

    const wurzel = document.getElementById('fotoretten');
    if (!wurzel || !window.FotoRetten) return;
    const FR = window.FotoRetten;

    let cvBereit = null;

    function cvLaden() {
        if (cvBereit) return cvBereit;
        cvBereit = FR.skriptLaden(`${FR.dateiPfad}/opencv/opencv.js`).then(async () => {
            // opencv.js ist fertig GELADEN, bevor es fertig IST – sein WebAssembly wird erst
            // danach uebersetzt. Und je nach Bauart meldet es das verschieden:
            //   • aeltere: window.cv ist das Modul, man haengt sich an onRuntimeInitialized
            //   • neuere:  window.cv ist ein Versprechen, auf das man wartet
            // Beides abdecken, sonst haengt der Knopf bei der einen oder anderen Fassung.
            const roh = window.cv;
            if (!roh) throw new Error('opencv.js hat sich nicht angemeldet.');
            if (typeof roh.then === 'function') return await roh;
            if (roh.Mat) return roh;
            return await new Promise((erfuellen, ablehnen) => {
                const wecker = setTimeout(
                    () => ablehnen(new Error('OpenCV meldet sich nicht – bitte Seite neu laden.')),
                    120000);
                roh.onRuntimeInitialized = () => { clearTimeout(wecker); erfuellen(roh); };
            });
        });
        return cvBereit;
    }

    /** Fuehrt die Arbeit aus und raeumt danach jede angelegte Mat wieder weg. */
    function mitAufraeumen(arbeit) {
        const muell = [];
        const merke = mat => { muell.push(mat); return mat; };
        try {
            return arbeit(merke);
        } finally {
            for (const mat of muell) { try { mat.delete(); } catch { /* schon weg */ } }
        }
    }

    function zuLeinwand(cv, mat) {
        const l = FR.neueLeinwand(mat.cols, mat.rows);
        cv.imshow(l, mat);
        return l;
    }

    // ---------------------------------------------------------------- Gerade ruecken

    // Sucht die langen geraden Linien im Bild (Hough) und nimmt den MITTLEREN Winkel der
    // fast waagerechten. Der Mittelwert waere anfaellig fuer einzelne Ausreisser wie eine
    // Dachschraege; der Median trifft das, woran das Auge die Schraeglage festmacht:
    // Tischkante, Blattrand, Horizont.
    function geradeRuecken(cv) {
        return mitAufraeumen(merke => {
            const bild = merke(cv.imread(FR.leinwand()));
            const grau = merke(new cv.Mat());
            cv.cvtColor(bild, grau, cv.COLOR_RGBA2GRAY);
            const kanten = merke(new cv.Mat());
            cv.Canny(grau, kanten, 60, 180, 3, false);

            const linien = merke(new cv.Mat());
            const mindestLaenge = Math.max(40, Math.round(Math.min(bild.cols, bild.rows) * 0.25));
            cv.HoughLinesP(kanten, linien, 1, Math.PI / 180, 80, mindestLaenge, 10);
            if (linien.rows === 0) throw new Error('Keine geraden Linien gefunden – das Bild bleibt, wie es ist.');

            const winkel = [];
            for (let i = 0; i < linien.rows; i++) {
                const x1 = linien.data32S[i * 4], y1 = linien.data32S[i * 4 + 1];
                const x2 = linien.data32S[i * 4 + 2], y2 = linien.data32S[i * 4 + 3];
                let w = Math.atan2(y2 - y1, x2 - x1) * 180 / Math.PI;
                if (w < -90) w += 180;
                if (w > 90) w -= 180;
                // Senkrechte Linien um 90 Grad zurueckdrehen, damit sie mitzaehlen.
                if (Math.abs(w) > 45) w -= Math.sign(w) * 90;
                if (Math.abs(w) <= 20) winkel.push(w);
            }
            if (winkel.length === 0) throw new Error('Nichts gefunden, woran sich eine Schräglage festmachen ließe.');

            winkel.sort((a, b) => a - b);
            const dreh = winkel[Math.floor(winkel.length / 2)];
            if (Math.abs(dreh) < 0.15) throw new Error('Das Bild steht schon gerade.');

            const mitte = new cv.Point(bild.cols / 2, bild.rows / 2);
            const matrix = merke(cv.getRotationMatrix2D(mitte, dreh, 1));
            const ziel = merke(new cv.Mat());
            // Randpunkte fortschreiben statt schwarz fuellen – so entstehen keine
            // schwarzen Ecken, die man hinterher wegschneiden muesste.
            cv.warpAffine(bild, ziel, matrix, new cv.Size(bild.cols, bild.rows),
                cv.INTER_CUBIC, cv.BORDER_REPLICATE, new cv.Scalar());
            return { leinwand: zuLeinwand(cv, ziel), text: `Um ${dreh.toFixed(2)}° geradegerückt.` };
        });
    }

    // ---------------------------------------------------------------- Lokaler Kontrast

    // CLAHE arbeitet nicht am ganzen Bild, sondern in Kacheln: jede Ecke bekommt den
    // Kontrast, den sie braucht. Genau das Richtige fuer ein Foto, das in der Mitte
    // ausgebleicht und am Rand noch dunkel ist. Angewandt nur auf die HELLIGKEIT (Lab),
    // damit die Farben bleiben, wie sie sind.
    function lokalerKontrast(cv) {
        return mitAufraeumen(merke => {
            const bild = merke(cv.imread(FR.leinwand()));
            const lab = merke(new cv.Mat());
            cv.cvtColor(bild, lab, cv.COLOR_RGBA2RGB);
            cv.cvtColor(lab, lab, cv.COLOR_RGB2Lab);
            const kanaele = merke(new cv.MatVector());
            cv.split(lab, kanaele);
            const helligkeit = merke(kanaele.get(0));
            const clahe = new cv.CLAHE(2.0, new cv.Size(8, 8));
            try {
                clahe.apply(helligkeit, helligkeit);
            } finally {
                clahe.delete();
            }
            kanaele.set(0, helligkeit);
            cv.merge(kanaele, lab);
            const ziel = merke(new cv.Mat());
            cv.cvtColor(lab, ziel, cv.COLOR_Lab2RGB);
            return { leinwand: zuLeinwand(cv, ziel), text: 'Lokaler Kontrast angehoben.' };
        });
    }

    // ---------------------------------------------------------------- Staub entfernen

    // Ein Medianfilter ueber das ganze Bild wuerde alles matschig machen. Darum wird der
    // Median nur DORT genommen, wo ein Punkt stark von seiner Nachbarschaft abweicht –
    // also bei Staubkoernern und einzelnen hellen Punkten vom Scanner. Alles andere bleibt
    // Bildpunkt fuer Bildpunkt unveraendert.
    function staubEntfernen(cv, schwelle) {
        return mitAufraeumen(merke => {
            const bild = merke(cv.imread(FR.leinwand()));
            const rgb = merke(new cv.Mat());
            cv.cvtColor(bild, rgb, cv.COLOR_RGBA2RGB);
            const median = merke(new cv.Mat());
            cv.medianBlur(rgb, median, 3);

            const a = rgb.data, m = median.data;
            const grenze = schwelle ?? 24;
            let getauscht = 0;
            for (let p = 0; p < a.length; p += 3) {
                const abstand = Math.abs(a[p] - m[p]) + Math.abs(a[p + 1] - m[p + 1]) + Math.abs(a[p + 2] - m[p + 2]);
                if (abstand < grenze) continue;
                a[p] = m[p]; a[p + 1] = m[p + 1]; a[p + 2] = m[p + 2];
                getauscht++;
            }
            const anteil = (getauscht / (a.length / 3) * 100).toFixed(2);
            return { leinwand: zuLeinwand(cv, rgb), text: `${getauscht} Störpunkte ersetzt (${anteil} % des Bildes).` };
        });
    }


    // ---------------------------------------------------------------- Entzerren

    // Vier Ecken antippen, und der Plan steht gerade von vorn. Das ist das, was „Gerade
    // ruecken“ NICHT kann: dort wird nur gedreht, hier wird die Schraegsicht wirklich
    // herausgerechnet (Homographie). Fuer abfotografierte Blaetter, Plaene und Tafeln.
    //
    // Die vier Punkte werden RELATIV gemerkt (0 bis 1 vom Bild), nicht in Bildschirmpunkten.
    // So stimmen sie auch noch, wenn das Fenster zwischendurch schmaler wird, und das
    // Umrechnen auf die volle Aufloesung ist eine Multiplikation.
    let eckenLaufen = false;

    function entzerrenStarten() {
        if (eckenLaufen) return;
        eckenLaufen = true;
        const buehne = FR.buehne();
        const anzeige = FR.anzeige();

        // Startlage: ein Rechteck mit etwas Abstand zum Rand. Von dort zieht man die
        // Punkte auf die echten Ecken – das ist auf dem Handy sicherer als blindes Tippen,
        // und Tippen geht trotzdem: der naechstgelegene Punkt springt zum Finger.
        const anfang = () => [
            { x: 0.12, y: 0.12 }, { x: 0.88, y: 0.12 },
            { x: 0.88, y: 0.88 }, { x: 0.12, y: 0.88 }
        ];
        let ecken = anfang();

        const huelle = document.createElement('div');
        huelle.className = 'fr-ecken';

        const netz = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
        netz.setAttribute('class', 'fr-ecken-netz');
        netz.setAttribute('viewBox', '0 0 100 100');
        netz.setAttribute('preserveAspectRatio', 'none');
        const vieleck = document.createElementNS('http://www.w3.org/2000/svg', 'polygon');
        // Ohne non-scaling-stroke waere die Linie verzerrt mitskaliert: senkrecht duenn,
        // waagerecht dick. So bleibt sie ueberall gleich stark.
        vieleck.setAttribute('vector-effect', 'non-scaling-stroke');
        netz.appendChild(vieleck);
        huelle.appendChild(netz);

        const griffe = ecken.map(() => {
            const g = document.createElement('div');
            g.className = 'fr-ecke';
            huelle.appendChild(g);
            return g;
        });

        const leiste = document.createElement('div');
        leiste.className = 'fr-ecken-leiste';
        const uebernehmen = document.createElement('button');
        uebernehmen.type = 'button';
        uebernehmen.className = 'btn btn-sm btn-primary';
        uebernehmen.textContent = 'Übernehmen';
        const zurueck = document.createElement('button');
        zurueck.type = 'button';
        zurueck.className = 'btn btn-sm btn-outline-light';
        zurueck.textContent = 'Zurücksetzen';
        const abbrechen = document.createElement('button');
        abbrechen.type = 'button';
        abbrechen.className = 'btn btn-sm btn-outline-light';
        abbrechen.textContent = 'Abbrechen';
        leiste.append(uebernehmen, zurueck, abbrechen);
        huelle.appendChild(leiste);
        buehne.appendChild(huelle);

        function zeichnen() {
            vieleck.setAttribute('points', ecken.map(p => `${p.x * 100},${p.y * 100}`).join(' '));
            ecken.forEach((p, i) => {
                griffe[i].style.left = (p.x * 100) + '%';
                griffe[i].style.top = (p.y * 100) + '%';
            });
        }
        zeichnen();
        FR.sagen('Zieh die vier Punkte auf die Ecken des Blattes – oder tippe die Ecken an.');

        let zieht = -1;

        function stelle(e) {
            const platz = anzeige.getBoundingClientRect();
            return {
                x: Math.max(0, Math.min(1, (e.clientX - platz.left) / platz.width)),
                y: Math.max(0, Math.min(1, (e.clientY - platz.top) / platz.height)),
                platz
            };
        }

        huelle.addEventListener('pointerdown', e => {
            if (e.target.closest('.fr-ecken-leiste')) return;
            const ziel = stelle(e);
            // Der naechste Punkt gewinnt – gemessen in Bildschirmpunkten, nicht in
            // Bruchteilen, sonst zaehlt bei einem breiten Bild die Hoehe zu stark.
            let beste = 0, kuerzeste = Infinity;
            ecken.forEach((p, i) => {
                const dx = (p.x - ziel.x) * ziel.platz.width;
                const dy = (p.y - ziel.y) * ziel.platz.height;
                const abstand = dx * dx + dy * dy;
                if (abstand < kuerzeste) { kuerzeste = abstand; beste = i; }
            });
            zieht = beste;
            ecken[zieht] = { x: ziel.x, y: ziel.y };
            zeichnen();
            huelle.setPointerCapture(e.pointerId);
        });

        huelle.addEventListener('pointermove', e => {
            if (zieht < 0) return;
            const ziel = stelle(e);
            ecken[zieht] = { x: ziel.x, y: ziel.y };
            zeichnen();
        });

        huelle.addEventListener('pointerup', () => { zieht = -1; });
        huelle.addEventListener('pointercancel', () => { zieht = -1; });

        const beenden = () => { huelle.remove(); eckenLaufen = false; };

        zurueck.addEventListener('click', () => { ecken = anfang(); zeichnen(); });
        abbrechen.addEventListener('click', () => { beenden(); FR.sagen(''); });

        uebernehmen.addEventListener('click', async () => {
            const gewaehlt = ecken.slice();
            beenden();
            const erstesMal = !cvBereit;
            FR.arbeitAn(erstesMal
                ? 'Lade die Rechenbibliothek (13 MB, nur beim ersten Mal) …'
                : 'Entzerren …');
            try {
                const cv = await cvLaden();
                const { leinwand, text } = entzerren(cv, gewaehlt);
                FR.anwenden(leinwand, text);
            } catch (fehler) {
                FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                FR.arbeitAus();
            }
        });
    }

    // Bringt die vier Punkte in die Reihenfolge links oben, rechts oben, rechts unten,
    // links unten. Ohne das wuerde ein vertauschtes Paar das Bild spiegeln oder falten –
    // und vertauscht wird schnell etwas, wenn man die Punkte kreuz und quer zieht.
    function eckenOrdnen(punkte) {
        const nachOben = punkte.slice().sort((a, b) => a.y - b.y);
        const oben = nachOben.slice(0, 2).sort((a, b) => a.x - b.x);
        const unten = nachOben.slice(2).sort((a, b) => a.x - b.x);
        return [oben[0], oben[1], unten[1], unten[0]];
    }

    function entzerren(cv, relative) {
        return mitAufraeumen(merke => {
            const quelle = FR.leinwand();
            const e = eckenOrdnen(relative).map(p => ({ x: p.x * quelle.width, y: p.y * quelle.height }));
            const strecke = (a, b) => Math.hypot(a.x - b.x, a.y - b.y);

            // Zielgroesse: die laengere der beiden gegenueberliegenden Kanten. Nimmt man die
            // kuerzere, wirft man die Aufloesung weg, die auf der naeheren Seite noch da ist.
            const breite = Math.round(Math.max(strecke(e[0], e[1]), strecke(e[3], e[2])));
            const hoehe = Math.round(Math.max(strecke(e[0], e[3]), strecke(e[1], e[2])));
            if (breite < 16 || hoehe < 16) throw new Error('Die vier Punkte liegen zu dicht beieinander.');
            if (breite > 12000 || hoehe > 12000) throw new Error('Das Ergebnis würde zu groß.');

            const bild = merke(cv.imread(quelle));
            const von = merke(cv.matFromArray(4, 1, cv.CV_32FC2,
                [e[0].x, e[0].y, e[1].x, e[1].y, e[2].x, e[2].y, e[3].x, e[3].y]));
            const nach = merke(cv.matFromArray(4, 1, cv.CV_32FC2,
                [0, 0, breite, 0, breite, hoehe, 0, hoehe]));
            const matrix = merke(cv.getPerspectiveTransform(von, nach));
            const ziel = merke(new cv.Mat());
            cv.warpPerspective(bild, ziel, matrix, new cv.Size(breite, hoehe),
                cv.INTER_CUBIC, cv.BORDER_REPLICATE, new cv.Scalar());
            return {
                leinwand: zuLeinwand(cv, ziel),
                text: `Entzerrt auf ${breite} × ${hoehe} Bildpunkte – jetzt von vorn gesehen.`
            };
        });
    }

    // ---------------------------------------------------------------- Knoepfe

    const taten = {
        'geraderuecken': geradeRuecken,
        'kontrast': lokalerKontrast,
        'staub': staubEntfernen
    };

    wurzel.querySelectorAll('.fr-opencv').forEach(knopf => {
        knopf.addEventListener('click', async () => {
            if (!FR.hatBild()) return;
            // Entzerren geht einen anderen Weg: erst muss der Besucher vier Ecken setzen.
            if (knopf.dataset.opencv === 'entzerren') { entzerrenStarten(); return; }
            const tat = taten[knopf.dataset.opencv];
            if (!tat) return;
            const erstesMal = !cvBereit;
            FR.arbeitAn(erstesMal
                ? 'Lade die Rechenbibliothek (13 MB, nur beim ersten Mal) …'
                : knopf.textContent.trim() + ' …');
            try {
                const cv = await cvLaden();
                const { leinwand, text } = tat(cv);
                FR.anwenden(leinwand, text);
            } catch (fehler) {
                FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                FR.arbeitAus();
            }
        });
    });
})();
