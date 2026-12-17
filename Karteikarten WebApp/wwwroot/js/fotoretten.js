// „Foto retten“ (/fotoretten): Bildrestaurierung vollstaendig im Browser des Besuchers.
//
// Nichts wird hochgeladen. Die Rechenbibliothek (onnxruntime-web) und die Modelle kommen vom
// eigenen Server, gerechnet wird hier. Welche Modelle es gibt und wie sie zu fuettern sind,
// steht in modelle.json – nicht in dieser Datei. So laesst sich ein Modell austauschen oder
// nachjustieren, ohne JavaScript anzufassen. Siehe Services/FotoRettenDienst.cs.
//
// Aufbau einer Beschreibung in modelle.json:
//   "schritte": {
//     "vergroessern": {
//       "dateien": ["realesr-general-x4v3.onnx"],
//       "eingang":  { "bereich": "0..1", "teiler": 8, "hoechstkante": 1024 },
//       "ausgang":  { "art": "bild", "bereich": "0..1" }
//     }
//   }
// art: "bild" (Bild rein, Bild raus), "maske" (Bild rein, Schwarzweissmaske raus),
//      "farbe-ab" (Helligkeit rein, zwei Farbkanaele raus – zum Einfaerben),
//      "fuellen" (Bild + Maske rein, Bild raus – zum Schliessen von Kratzern).
(function () {
    'use strict';

    const wurzel = document.getElementById('fotoretten');
    if (!wurzel) return;

    const dateiPfad = wurzel.dataset.dateipfad || '/fotoretten/dateien';
    const bereit = wurzel.dataset.bereit === 'ja';

    const ablage = document.getElementById('fr-ablage');
    const dateiFeld = document.getElementById('fr-datei');
    const arbeit = document.getElementById('fr-arbeit');
    const leinwand = document.getElementById('fr-leinwand');
    const lauf = document.getElementById('fr-lauf');
    const laufText = document.getElementById('fr-lauf-text');
    const meldung = document.getElementById('fr-meldung');
    const knopfZurueck = document.getElementById('fr-zurueck');
    const knopfOriginal = document.getElementById('fr-original');
    const knopfNeu = document.getElementById('fr-neu');
    const knopfSpeichern = document.getElementById('fr-speichern');

    // Das Original bleibt unangetastet, damit „Original zeigen“ und „Schritt zurueck“ gehen.
    let original = null;      // Leinwand mit dem geladenen Bild
    let aktuell = null;       // Leinwand mit dem Stand nach allen Schritten
    const verlauf = [];       // frühere Staende, fuer „Schritt zurueck“
    let dateiName = 'foto';
    let beschreibungen = null; // Inhalt von modelle.json
    let ortGeladen = null;     // Versprechen auf die geladene Rechenbibliothek
    const sitzungen = new Map(); // Dateiname -> geladene Modellsitzung

    function sagen(text) { meldung.textContent = text || ''; }

    // arbeitAn darf mehrfach hintereinander kommen – der Fortschritt beim Vergroessern meldet
    // sich laufend neu. Beim ZWEITEN Aufruf waeren dann alle Knoepfe schon gesperrt, und
    // arbeitAus haette sie fuer immer gesperrt gelassen. Darum wird der Zustand nur beim
    // ersten Aufruf gemerkt.
    let arbeitetGerade = false;

    function arbeitAn(text) {
        laufText.textContent = text;
        lauf.hidden = false;
        if (arbeitetGerade) return;
        arbeitetGerade = true;
        wurzel.querySelectorAll('button').forEach(k => {
            k.dataset.vorherGesperrt = k.disabled ? '1' : '';
            k.disabled = true;
        });
    }

    function arbeitAus() {
        lauf.hidden = true;
        arbeitetGerade = false;
        wurzel.querySelectorAll('button').forEach(k => { if (k.dataset.vorherGesperrt !== '1') k.disabled = false; });
        knopfZurueck.disabled = verlauf.length === 0;
    }

    // ---------------------------------------------------------------- Bild laden und zeigen

    function leinwandAus(bild, breite, hoehe) {
        const l = document.createElement('canvas');
        l.width = breite || bild.width;
        l.height = hoehe || bild.height;
        l.getContext('2d', { willReadFrequently: true }).drawImage(bild, 0, 0, l.width, l.height);
        return l;
    }

    function zeigen(quelle) {
        leinwand.width = quelle.width;
        leinwand.height = quelle.height;
        leinwand.getContext('2d').drawImage(quelle, 0, 0);
    }

    // Formate, die jeder Browser kann. Alles andere laeuft ueber den Umwandler.
    let umwandler = null;

    async function bildLaden(datei) {
        if (!datei) return;
        const name = (datei.name || '').toLowerCase();
        const sondern = /\.(tiff?|heic|heif|avif|jxl)$/.test(name);
        if (!datei.type.startsWith('image/') && !sondern) {
            sagen('Das war kein Bild. Bitte JPG, PNG, WEBP – oder TIFF und HEIC.');
            return;
        }
        dateiName = (datei.name || 'foto').replace(/\.[^.]+$/, '');
        try {
            let bild;
            try {
                bild = await createImageBitmap(datei);
            } catch (nichtLesbar) {
                // TIFF kann kein Browser, HEIC nur Safari. Dafuer gibt es den Umwandler.
                if (!umwandler) throw nichtLesbar;
                sagen('Dieses Format kann dein Browser nicht – es wird umgewandelt …');
                bild = await createImageBitmap(await umwandler(datei));
            }
            original = leinwandAus(bild);
            aktuell = leinwandAus(bild);
            verlauf.length = 0;
            bild.close?.();
            zeigtOriginal = false;
            standZeigen();
            ablage.hidden = true;
            arbeit.hidden = false;
            knopfZurueck.disabled = true;
            sagen(`Geladen: ${aktuell.width} × ${aktuell.height} Bildpunkte.`);
        } catch (fehler) {
            sagen('Das Bild liess sich nicht oeffnen: ' + (fehler?.message || fehler));
        }
    }

    ablage.addEventListener('click', () => dateiFeld.click());
    ablage.addEventListener('keydown', e => {
        if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); dateiFeld.click(); }
    });
    dateiFeld.addEventListener('change', () => bildLaden(dateiFeld.files[0]));

    ['dragenter', 'dragover'].forEach(name => ablage.addEventListener(name, e => {
        e.preventDefault();
        ablage.classList.add('fr-ablage-aktiv');
    }));
    ['dragleave', 'drop'].forEach(name => ablage.addEventListener(name, e => {
        e.preventDefault();
        ablage.classList.remove('fr-ablage-aktiv');
    }));
    ablage.addEventListener('drop', e => bildLaden(e.dataTransfer?.files?.[0]));

    // Einfuegen aus der Zwischenablage – wie im Notizen-Editor.
    document.addEventListener('paste', e => {
        const eintrag = [...(e.clipboardData?.items || [])].find(i => i.type.startsWith('image/'));
        if (eintrag) bildLaden(eintrag.getAsFile());
    });

    knopfNeu.addEventListener('click', () => {
        original = aktuell = null;
        verlauf.length = 0;
        dateiFeld.value = '';
        arbeit.hidden = true;
        ablage.hidden = false;
        sagen('');
    });

    knopfZurueck.addEventListener('click', () => {
        const vorher = verlauf.pop();
        if (!vorher) return;
        aktuell = vorher;
        zeigtOriginal = false;
        standZeigen();
        knopfZurueck.disabled = verlauf.length === 0;
        sagen('Ein Schritt zurueckgenommen.');
    });

    // Umschalter zwischen Original und bearbeitetem Stand.
    //
    // Frueher musste man die Maustaste gedrueckt halten. Das hat niemand erraten – ein
    // normaler Klick liess das Bild nur kurz aufblitzen, und es sah aus, als sei der Knopf
    // kaputt. Jetzt schaltet ein Klick um und der Knopf sagt, was er als Naechstes tut.
    let zeigtOriginal = false;

    function umschalterAuffrischen() {
        knopfOriginal.textContent = zeigtOriginal ? '👁️ Bearbeitetes zeigen' : '👁️ Original zeigen';
        knopfOriginal.setAttribute('aria-pressed', zeigtOriginal ? 'true' : 'false');
        knopfOriginal.classList.toggle('active', zeigtOriginal);
    }

    /** Zeigt, was gerade gezeigt werden soll – Original oder Arbeitsstand. */
    function standZeigen() {
        const quelle = zeigtOriginal ? original : aktuell;
        if (quelle) zeigen(quelle);
        umschalterAuffrischen();
    }

    knopfOriginal.addEventListener('click', () => {
        if (!original || !aktuell) return;
        zeigtOriginal = !zeigtOriginal;
        standZeigen();
        sagen(zeigtOriginal
            ? 'Das ist das Original, wie du es geladen hast.'
            : 'Das ist dein bearbeiteter Stand.');
    });

    knopfSpeichern.addEventListener('click', () => {
        if (!aktuell) return;
        aktuell.toBlob(blob => {
            const verweis = document.createElement('a');
            verweis.href = URL.createObjectURL(blob);
            verweis.download = dateiName + '-gerettet.png';
            verweis.click();
            setTimeout(() => URL.revokeObjectURL(verweis.href), 10000);
        }, 'image/png');
    });

    // ---------------------------------------------------------------- Rechenbibliothek laden

    // Laedt eine Skriptdatei genau einmal nach, auch wenn mehrere Knoepfe sie brauchen.
    // Die grossen Sachen (Rechenbibliothek, OpenCV, TensorFlow) kommen so erst, wenn jemand
    // sie wirklich anklickt – wer nur zuschneiden will, laedt kein einziges Megabyte.
    const geladeneSkripte = new Map();
    function skriptLaden(adresse) {
        if (geladeneSkripte.has(adresse)) return geladeneSkripte.get(adresse);
        const versprechen = new Promise((erfuellen, ablehnen) => {
            const skript = document.createElement('script');
            skript.src = adresse;
            skript.onload = () => erfuellen();
            skript.onerror = () => ablehnen(new Error('Diese Datei fehlt auf dem Server: ' + adresse));
            document.head.appendChild(skript);
        });
        geladeneSkripte.set(adresse, versprechen);
        return versprechen;
    }

    function ortLaden() {
        if (ortGeladen) return ortGeladen;
        ortGeladen = new Promise((erfuellen, ablehnen) => {
            const skript = document.createElement('script');
            skript.src = `${dateiPfad}/laufzeit/ort.min.js`;
            skript.onload = () => {
                // Die .wasm-Dateien liegen neben ort.min.js, nicht im Wurzelverzeichnis.
                window.ort.env.wasm.wasmPaths = `${dateiPfad}/laufzeit/`;
                // Mehrere Faeden gibt es nur auf einer kreuzherkunfts-isolierten Seite
                // (SharedArrayBuffer). Ist sie es nicht, bringt ein hoeherer Wert nichts
                // ausser vergeblichen Versuchen – dann ehrlich auf einen Faden stellen.
                // Gemessen an der Kratzererkennung, 512 x 512: 1 Faden 20,7 s, 4 Faeden 6,0 s.
                window.ort.env.wasm.numThreads = self.crossOriginIsolated
                    ? Math.min(4, navigator.hardwareConcurrency || 2)
                    : 1;
                erfuellen(window.ort);
            };
            skript.onerror = () => ablehnen(new Error('Die Rechenbibliothek fehlt auf dem Server.'));
            document.head.appendChild(skript);
        });
        return ortGeladen;
    }

    // Hoechstdauer fuer das Vorbereiten eines Modells. Grosszuegig: das groesste Modell hier
    // ist 115 MB, und auf einem langsamen Rechner braucht das WASM-Vorbereiten seine Zeit.
    const VORBEREITEN_FRIST_MS = 120000;

    async function beschreibungenLaden() {
        if (beschreibungen) return beschreibungen;
        const antwort = await fetch(`${dateiPfad}/modelle.json`);
        if (!antwort.ok) throw new Error('Die Modellliste fehlt auf dem Server.');
        beschreibungen = await antwort.json();
        return beschreibungen;
    }

    /**
     * Laedt eine Modelldatei und meldet dabei laufend, wie weit sie ist.
     *
     * Der Grund: Die Modelle sind gross (die Kratzererkennung allein 72 MB). Ueberliesse man
     * das Laden der Rechenbibliothek, stuende nur „einen Moment“ da, und beim ersten Mal
     * sieht das aus wie ein Haenger. Mit Megabyte-Anzeige sieht man, dass etwas passiert.
     */
    async function modellHolen(datei) {
        const antwort = await fetch(`${dateiPfad}/modelle/${datei}`);
        if (!antwort.ok) throw new Error(`Das Modell ${datei} fehlt auf dem Server.`);
        const gesamt = Number(antwort.headers.get('content-length') || 0);
        if (!antwort.body || !gesamt) return new Uint8Array(await antwort.arrayBuffer());

        const mb = (zahl) => (zahl / 1048576).toFixed(0);
        const leser = antwort.body.getReader();
        const teile = [];
        let geladen = 0, zuletzt = 0;
        for (; ;) {
            const { done, value } = await leser.read();
            if (done) break;
            teile.push(value);
            geladen += value.length;
            // Nicht bei jedem Haeppchen die Anzeige anfassen – das bremst mehr als es nuetzt.
            const jetzt = performance.now();
            if (jetzt - zuletzt > 250) {
                zuletzt = jetzt;
                arbeitAn(`Lade das Modell: ${mb(geladen)} von ${mb(gesamt)} MB.`
                    + ' Beim nächsten Mal liegt es im Zwischenspeicher und ist sofort da.');
            }
        }
        const alles = new Uint8Array(geladen);
        let versatz = 0;
        for (const teil of teile) { alles.set(teil, versatz); versatz += teil.length; }
        return alles;
    }

    /**
     * Laesst ein Versprechen nach einer Frist scheitern, statt ewig offen zu bleiben.
     *
     * Gebraucht beim Vorbereiten eines Modells: Geht die Einrichtung der Grafikkarte im
     * Inneren der Rechenbibliothek schief, loest sich deren Versprechen manchmal weder ein
     * noch ab. Auf der Seite stand dann endlos „Das Modell wird vorbereitet …“, und nichts
     * geschah mehr – ohne Fehlermeldung, weil es gar keinen Fehler gab.
     */
    function mitFrist(versprechen, dauerMs, text) {
        let uhr;
        const frist = new Promise((_, ablehnen) => {
            uhr = setTimeout(() => ablehnen(new Error(text)), dauerMs);
        });
        return Promise.race([versprechen, frist]).finally(() => clearTimeout(uhr));
    }

    async function sitzungHolen(ort, datei, rechner) {
        if (sitzungen.has(datei)) return sitzungen.get(datei);

        // WebGPU nur anfordern, wenn der Browser es ueberhaupt kennt. Sonst laedt die
        // Rechenbibliothek ihren grossen WebGPU-Bau (29 MB) fuer nichts – der reine
        // WASM-Bau ist 15 MB. Einzelne Modelle vertragen WebGPU ohnehin nicht (MI-GAN
        // rechnet mit uint8, die Kratzererkennung hat fp16-Gewichte); fuer die steht in
        // modelle.json "rechner": ["wasm"].
        const werkzeuge = rechner || (navigator.gpu ? ['webgpu', 'wasm'] : ['wasm']);
        const bytes = await modellHolen(datei);

        const bauen = (liste) => {
            arbeitAn('Das Modell wird vorbereitet … Bei großen Modellen dauert das bis zu einer Minute.');
            return mitFrist(
                ort.InferenceSession.create(bytes, {
                    executionProviders: liste,
                    graphOptimizationLevel: 'all'
                }),
                VORBEREITEN_FRIST_MS,
                'Das Vorbereiten des Modells hat zu lange gedauert.');
        };

        let sitzung;
        try {
            sitzung = await bauen(werkzeuge);
        } catch (fehler) {
            // Ohne Grafikkarte gibt es nichts mehr, worauf wir ausweichen koennten.
            if (!werkzeuge.includes('webgpu')) throw fehler;
            console.warn('Foto retten: Mit der Grafikkarte ging es nicht, zweiter Anlauf ohne.', fehler);
            arbeitAn('Mit der Grafikkarte ging es nicht – zweiter Anlauf ohne sie …');
            sitzung = await bauen(['wasm']);
        }
        sitzungen.set(datei, sitzung);
        return sitzung;
    }

    // ---------------------------------------------------------------- Farbrechnung

    // sRGB <-> Lab (D65), gleiche Zahlen wie OpenCV. Gebraucht fuer das Einfaerben:
    // DDColor bekommt die Helligkeit und liefert nur die beiden Farbkanaele zurueck.
    function srgbZuLab(r, g, b) {
        const linear = v => { v /= 255; return v <= 0.04045 ? v / 12.92 : Math.pow((v + 0.055) / 1.055, 2.4); };
        const R = linear(r), G = linear(g), B = linear(b);
        let X = (R * 0.412453 + G * 0.357580 + B * 0.180423) / 0.950456;
        const Y = R * 0.212671 + G * 0.715160 + B * 0.072169;
        let Z = (R * 0.019334 + G * 0.119193 + B * 0.950227) / 1.088754;
        const bogen = t => t > 0.008856 ? Math.cbrt(t) : 7.787 * t + 16 / 116;
        const fx = bogen(X), fy = bogen(Y), fz = bogen(Z);
        return [116 * fy - 16, 500 * (fx - fy), 200 * (fy - fz)];
    }

    function labZuSrgb(L, a, b) {
        const fy = (L + 16) / 116, fx = fy + a / 500, fz = fy - b / 200;
        const zurueck = t => { const t3 = t * t * t; return t3 > 0.008856 ? t3 : (t - 16 / 116) / 7.787; };
        const X = zurueck(fx) * 0.950456, Y = zurueck(fy), Z = zurueck(fz) * 1.088754;
        const kanal = v => {
            v = v <= 0.0031308 ? 12.92 * v : 1.055 * Math.pow(v, 1 / 2.4) - 0.055;
            return Math.max(0, Math.min(255, Math.round(v * 255)));
        };
        return [
            kanal(X * 3.240479 + Y * -1.537150 + Z * -0.498535),
            kanal(X * -0.969256 + Y * 1.875992 + Z * 0.041556),
            kanal(X * 0.055648 + Y * -0.204043 + Z * 1.057311)
        ];
    }

    // ---------------------------------------------------------------- Umrechnen Bild <-> Tensor

    function abmessungen(quelle, eingang) {
        let breite = quelle.width, hoehe = quelle.height;
        if (eingang.breite && eingang.hoehe) return { breite: eingang.breite, hoehe: eingang.hoehe };
        const hoechst = eingang.hoechstkante || 0;
        if (hoechst > 0 && Math.max(breite, hoehe) > hoechst) {
            const faktor = hoechst / Math.max(breite, hoehe);
            breite = Math.round(breite * faktor);
            hoehe = Math.round(hoehe * faktor);
        }
        // Viele Netze falten das Bild mehrfach zusammen und brauchen deshalb Kantenlaengen,
        // die durch eine bestimmte Zahl teilbar sind – sonst passt am Ende nichts aufeinander.
        const teiler = eingang.teiler || 1;
        if (teiler > 1) {
            breite = Math.max(teiler, Math.ceil(breite / teiler) * teiler);
            hoehe = Math.max(teiler, Math.ceil(hoehe / teiler) * teiler);
        }
        return { breite, hoehe };
    }

    // Bildpunkte -> Tensor [1, Kanaele, Hoehe, Breite].
    //   farbe: "rgb" (Vorgabe) | "grau" (ein Kanal) | "grau-rgb" (Helligkeit auf drei Kanaele)
    //   typ:   "float32" (Vorgabe) | "uint8"
    //   bereich: "0..1" (Vorgabe) | "-1..1"   (nur bei float32)
    function zuTensor(ort, bildDaten, vorgabe) {
        const { data, width: b, height: h } = bildDaten;
        const farbe = vorgabe.farbe || 'rgb';
        const kanaele = farbe === 'grau' ? 1 : 3;
        const punkte = b * h;

        if (vorgabe.typ === 'uint8') {
            const werte = new Uint8Array(kanaele * punkte);
            for (let i = 0, p = 0; p < punkte; i += 4, p++) {
                for (let k = 0; k < kanaele; k++) werte[k * punkte + p] = data[i + k];
            }
            return new ort.Tensor('uint8', werte, [1, kanaele, h, b]);
        }

        const minusEins = vorgabe.bereich === '-1..1';
        const werte = new Float32Array(kanaele * punkte);
        for (let i = 0, p = 0; p < punkte; i += 4, p++) {
            if (farbe === 'grau') {
                const grau = (0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2]) / 255;
                werte[p] = minusEins ? grau * 2 - 1 : grau;
            } else if (farbe === 'grau-rgb') {
                // DDColor will ein graues RGB-Bild, das aus der Lab-Helligkeit zurueckgerechnet
                // ist – nicht den gewichteten Mittelwert. Der Unterschied ist sichtbar.
                const [L] = srgbZuLab(data[i], data[i + 1], data[i + 2]);
                const [r, g, bl] = labZuSrgb(L, 0, 0);
                const grau = [r, g, bl];
                for (let k = 0; k < 3; k++) {
                    const wert = grau[k] / 255;
                    werte[k * punkte + p] = minusEins ? wert * 2 - 1 : wert;
                }
            } else {
                for (let k = 0; k < 3; k++) {
                    const wert = data[i + k] / 255;
                    werte[k * punkte + p] = minusEins ? wert * 2 - 1 : wert;
                }
            }
        }
        return new ort.Tensor('float32', werte, [1, kanaele, h, b]);
    }

    // Tensor [1, 1|3, H, B] -> Leinwand.
    function ausTensor(tensor, vorgabe) {
        const [, kanaele, h, b] = tensor.dims;
        const werte = tensor.data;
        const istUint8 = vorgabe.typ === 'uint8';
        const minusEins = vorgabe.bereich === '-1..1';
        const punkte = b * h;
        const l = document.createElement('canvas');
        l.width = b; l.height = h;
        const ctx = l.getContext('2d', { willReadFrequently: true });
        const bildDaten = ctx.createImageData(b, h);
        for (let p = 0; p < punkte; p++) {
            for (let k = 0; k < 3; k++) {
                const roh = werte[(kanaele === 1 ? 0 : k) * punkte + p];
                let wert;
                if (istUint8) wert = roh;
                else wert = Math.round((minusEins ? (roh + 1) / 2 : roh) * 255);
                bildDaten.data[p * 4 + k] = Math.max(0, Math.min(255, wert));
            }
            bildDaten.data[p * 4 + 3] = 255;
        }
        ctx.putImageData(bildDaten, 0, 0);
        return l;
    }

    // Wahrscheinlichkeitskarte [1,1,H,B] -> Maske fuer das Fuellmodell.
    // MI-GAN erwartet uint8: 255 fuer „behalten“, 0 fuer „neu erfinden“.
    function zuMaske(ort, tensor, vorgabe) {
        const [, , h, b] = tensor.dims;
        const werte = tensor.data;
        const schwelle = vorgabe.schwelle ?? 0.5;
        const maske = new Uint8Array(b * h);
        for (let p = 0; p < b * h; p++) {
            const kratzer = werte[p] > schwelle;
            maske[p] = kratzer ? 0 : 255;
        }
        return new ort.Tensor('uint8', maske, [1, 1, h, b]);
    }

    // Die Maske als Bild: undurchsichtig, wo etwas ersetzt werden soll, sonst durchsichtig.
    // Damit laesst sich die Reparatur spaeter punktgenau ins grosse Bild einsetzen.
    function maskeAlsLeinwand(tensor, schwelle) {
        const [, , h, b] = tensor.dims;
        const werte = tensor.data;
        const l = document.createElement('canvas');
        l.width = b; l.height = h;
        const ctx = l.getContext('2d');
        const daten = ctx.createImageData(b, h);
        let treffer = 0;
        for (let p = 0; p < b * h; p++) {
            const loch = werte[p] > schwelle;
            if (loch) treffer++;
            daten.data[p * 4] = 255;
            daten.data[p * 4 + 1] = 255;
            daten.data[p * 4 + 2] = 255;
            daten.data[p * 4 + 3] = loch ? 255 : 0;
        }
        ctx.putImageData(daten, 0, 0);
        return { leinwand: l, treffer, anteil: treffer / (b * h) };
    }

    // Setzt die Reparatur NUR an den markierten Stellen ins Bild in voller Aufloesung ein.
    //
    // Das ist der Grund, warum „Kratzer entfernen“ das Bild nicht mehr verkleinert: Gerechnet
    // wird klein (das ist schnell), eingesetzt wird gross. Ueberall ausserhalb der Kratzer
    // bleibt das Original Bildpunkt fuer Bildpunkt unangetastet – bei einem typischen Scan
    // sind das ueber 98 Prozent des Bildes.
    function reparaturEinsetzen(gross, reparaturKlein, maskeKlein, weiche) {
        const b = gross.width, h = gross.height;
        const flicken = document.createElement('canvas');
        flicken.width = b; flicken.height = h;
        const fctx = flicken.getContext('2d');
        fctx.imageSmoothingQuality = 'high';
        fctx.drawImage(reparaturKlein, 0, 0, b, h);
        // „destination-in“ behaelt vom Flicken nur das, was unter der Maske liegt. Die leichte
        // Unschaerfe verbreitert die Maske ein wenig und macht den Uebergang weich, sonst
        // sieht man die Kante der Reparatur.
        fctx.globalCompositeOperation = 'destination-in';
        if (weiche > 0) fctx.filter = `blur(${weiche}px)`;
        fctx.drawImage(maskeKlein, 0, 0, b, h);

        const ziel = document.createElement('canvas');
        ziel.width = b; ziel.height = h;
        const zctx = ziel.getContext('2d');
        zctx.drawImage(gross, 0, 0);
        zctx.drawImage(flicken, 0, 0);
        return ziel;
    }

    // Ersetzt eine beliebige markierte Stelle durch passende Umgebung – dasselbe Modell wie
    // beim Kratzerfuellen (MI-GAN). „markierung“ ist eine Leinwand beliebiger Groesse, in der
    // alles mit Deckkraft ueber der Haelfte ersetzt werden soll.
    //
    // Gerechnet wird klein, eingesetzt wird gross: das Ergebnis hat immer die volle
    // Aufloesung des Ausgangsbildes, und ausserhalb der Markierung bleibt jeder Bildpunkt,
    // wie er war.
    async function stelleErsetzen(markierung) {
        if (!aktuell) throw new Error('Es ist kein Bild geladen.');
        const liste = await beschreibungenLaden();
        const plan = liste?.schritte?.kratzer;
        if (!plan || plan.dateien.length < 2) {
            throw new Error('Das Fuellmodell ist auf diesem Server nicht eingerichtet.');
        }
        const fuellen = plan.fuellen || {};
        const ort = await ortLaden();

        // Dieselbe Arbeitsgroesse wie beim Kratzerfuellen – MI-GAN ist darauf abgestimmt.
        const { breite, hoehe } = abmessungen(aktuell, plan.eingang || {});
        const klein = leinwandAus(aktuell, breite, hoehe);
        const daten = klein.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, breite, hoehe);

        // Die Markierung auf Arbeitsgroesse bringen und in die Form giessen, die MI-GAN
        // erwartet: ein Kanal, uint8, 0 wo etwas Neues hin soll.
        const maskeKlein = document.createElement('canvas');
        maskeKlein.width = breite; maskeKlein.height = hoehe;
        const mctx = maskeKlein.getContext('2d', { willReadFrequently: true });
        mctx.drawImage(markierung, 0, 0, breite, hoehe);
        const mdaten = mctx.getImageData(0, 0, breite, hoehe);
        const werte = new Uint8Array(breite * hoehe);
        let treffer = 0;
        for (let p = 0; p < werte.length; p++) {
            const loch = mdaten.data[p * 4 + 3] > 128;
            if (loch) treffer++;
            werte[p] = loch ? 0 : 255;
        }
        if (treffer === 0) throw new Error('Es ist nichts markiert.');

        const sitzung = await sitzungHolen(ort, plan.dateien[1], fuellen.rechner || ['wasm']);
        const eingaben = {};
        eingaben[sitzung.inputNames[0]] = zuTensor(ort, daten, fuellen.eingang || { typ: 'uint8' });
        eingaben[sitzung.inputNames[1]] = new ort.Tensor('uint8', werte, [1, 1, hoehe, breite]);
        const ergebnis = await sitzung.run(eingaben);
        const reparatur = ausTensor(ergebnis[sitzung.outputNames[0]], fuellen.ausgang || { typ: 'uint8' });

        const weiche = Math.max(1, Math.round(aktuell.width / Math.max(1, breite)));
        return reparaturEinsetzen(aktuell, reparatur, maskeKlein, weiche);
    }

    // DDColor liefert nur die beiden Farbkanaele in halber Groesse. Sie werden weich auf die
    // volle Groesse gezogen und mit der ORIGINAL-Helligkeit zusammengesetzt – so bleibt jedes
    // Korn des alten Fotos erhalten und nur die Farbe kommt vom Modell.
    function farbeAusAb(tensor, quelle) {
        const [, , th, tb] = tensor.dims;
        const ab = tensor.data;
        const w = quelle.width, h = quelle.height;
        const bild = quelle.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, w, h);
        const l = document.createElement('canvas');
        l.width = w; l.height = h;
        const ctx = l.getContext('2d');
        const ziel = ctx.createImageData(w, h);
        const flaeche = tb * th;

        for (let y = 0; y < h; y++) {
            const fy = Math.min(th - 1, Math.max(0, (y + 0.5) * th / h - 0.5));
            const y0 = Math.floor(fy), y1 = Math.min(th - 1, y0 + 1), gy = fy - y0;
            for (let x = 0; x < w; x++) {
                const fx = Math.min(tb - 1, Math.max(0, (x + 0.5) * tb / w - 0.5));
                const x0 = Math.floor(fx), x1 = Math.min(tb - 1, x0 + 1), gx = fx - x0;
                const i00 = y0 * tb + x0, i01 = y0 * tb + x1, i10 = y1 * tb + x0, i11 = y1 * tb + x1;
                const mischen = (versatz) => {
                    const o = versatz * flaeche;
                    const oben = ab[o + i00] * (1 - gx) + ab[o + i01] * gx;
                    const unten = ab[o + i10] * (1 - gx) + ab[o + i11] * gx;
                    return oben * (1 - gy) + unten * gy;
                };
                const p = (y * w + x) * 4;
                const [L] = srgbZuLab(bild.data[p], bild.data[p + 1], bild.data[p + 2]);
                const [r, g, b] = labZuSrgb(L, mischen(0), mischen(1));
                ziel.data[p] = r; ziel.data[p + 1] = g; ziel.data[p + 2] = b; ziel.data[p + 3] = 255;
            }
        }
        ctx.putImageData(ziel, 0, 0);
        return l;
    }

    // ---------------------------------------------------------------- Ein Schritt ausfuehren

    async function schrittLaufen(schluessel) {
        if (!aktuell) return;
        const liste = await beschreibungenLaden();
        const plan = liste?.schritte?.[schluessel];
        if (!plan) throw new Error('Fuer diesen Schritt fehlt die Beschreibung.');
        const ort = await ortLaden();
        const eingang = plan.eingang || {};
        const ausgang = plan.ausgang || {};

        const { breite, hoehe } = abmessungen(aktuell, eingang);
        const klein = leinwandAus(aktuell, breite, hoehe);
        const daten = klein.getContext('2d', { willReadFrequently: true }).getImageData(0, 0, breite, hoehe);

        const sitzung = await sitzungHolen(ort, plan.dateien[0], plan.rechner);
        const eingaben = {};
        eingaben[eingang.name || sitzung.inputNames[0]] = zuTensor(ort, daten, eingang);
        const ergebnis = await sitzung.run(eingaben);
        const ausgabe = ergebnis[ausgang.name || sitzung.outputNames[0]];

        if (ausgang.art === 'farbe-ab') return { leinwand: farbeAusAb(ausgabe, aktuell) };

        if (ausgang.art === 'maske') {
            if (plan.dateien.length < 2) throw new Error('Zum Fuellen fehlt das zweite Modell.');
            const fuellen = plan.fuellen || {};
            const maske = maskeAlsLeinwand(ausgabe, fuellen.schwelle ?? 0.5);

            // Nichts gefunden? Dann auch nichts anfassen. Vorher kam hier ein Bild heraus,
            // das genauso aussah wie das alte – das wirkt, als sei der Knopf kaputt.
            if (maske.treffer === 0) {
                return { leinwand: null, text: 'Keine Kratzer gefunden – das Bild bleibt, wie es war.' };
            }

            // Zweiter Durchgang: das Fuellmodell bekommt Bild und Maske und erfindet nur die
            // markierten Stellen neu.
            const fuellSitzung = await sitzungHolen(ort, plan.dateien[1], fuellen.rechner || ['wasm']);
            const fuellEingaben = {};
            fuellEingaben[fuellSitzung.inputNames[0]] = zuTensor(ort, daten, fuellen.eingang || { typ: 'uint8' });
            fuellEingaben[fuellSitzung.inputNames[1]] = zuMaske(ort, ausgabe, fuellen);
            const gefuellt = await fuellSitzung.run(fuellEingaben);
            const reparatur = ausTensor(gefuellt[fuellSitzung.outputNames[0]], fuellen.ausgang || { typ: 'uint8' });

            // Punktgenau ins grosse Bild einsetzen, statt das verkleinerte zurueckzugeben.
            const weiche = Math.max(1, Math.round(aktuell.width / Math.max(1, breite)));
            const ziel = reparaturEinsetzen(aktuell, reparatur, maske.leinwand, weiche);
            return {
                leinwand: ziel,
                text: `${maske.treffer} Punkte als Kratzer erkannt (${(maske.anteil * 100).toFixed(2)} % des Bildes) und ersetzt.`
                    + ' Der Rest des Bildes ist unverändert geblieben.'
            };
        }

        return { leinwand: ausTensor(ausgabe, ausgang) };
    }

    // ---------------------------------------------------------------- Schnittstelle

    // Die Zusatzwerkzeuge liegen in eigenen Dateien: fotoretten-werkzeuge.js (drehen,
    // zuschneiden, Tonwerte, Weissabgleich, schaerfen – ohne jede Bibliothek),
    // fotoretten-opencv.js und fotoretten-upscaler.js. Sie fassen die Leinwand nur hierueber
    // an, damit „Schritt zurueck“ und „Original zeigen“ immer weiter stimmen.
    window.FotoRetten = {
        dateiPfad,
        /** Die Leinwand mit dem aktuellen Stand. Nicht hineinschreiben – nur lesen. */
        leinwand: () => aktuell,
        hatBild: () => !!aktuell,
        /** Das sichtbare canvas-Element (fuer Werkzeuge, die darueber etwas einblenden). */
        anzeige: () => leinwand,
        buehne: () => wurzel.querySelector('.fr-buehne'),
        /** Neues Ergebnis uebernehmen und in den Verlauf legen. */
        anwenden(neueLeinwand, meldung) {
            if (!neueLeinwand) return;
            verlauf.push(aktuell);
            aktuell = neueLeinwand;
            zeigtOriginal = false;
            standZeigen();
            knopfZurueck.disabled = false;
            if (meldung) sagen(meldung);
        },
        arbeitAn, arbeitAus, sagen, skriptLaden,
        /** Ersetzt die markierte Stelle durch passende Umgebung (MI-GAN). */
        stelleErsetzen,
        /**
         * Meldet einen Umwandler fuer Formate an, die der Browser selbst nicht oeffnen kann
         * (TIFF, HEIC). Er bekommt die Datei und gibt einen Blob zurueck, den der Browser
         * versteht. Siehe fotoretten-formate.js.
         */
        umwandlerSetzen(fn) { umwandler = fn; },
        /** Eine leere Leinwand in der gewuenschten Groesse. */
        neueLeinwand(breite, hoehe) {
            const l = document.createElement('canvas');
            l.width = breite; l.height = hoehe;
            return l;
        }
    };

    wurzel.querySelectorAll('.fr-schritt').forEach(knopf => {
        knopf.addEventListener('click', async () => {
            if (!bereit) { sagen('Auf diesem Server ist noch kein Modell eingerichtet.'); return; }
            const schluessel = knopf.dataset.schritt;
            arbeitAn(`${knopf.textContent.trim()} …`);
            try {
                const begonnen = performance.now();
                const { leinwand: neu, text } = await schrittLaufen(schluessel) || {};
                const sekunden = ((performance.now() - begonnen) / 1000).toFixed(1);
                if (!neu) {
                    // Es gab nichts zu tun – dann auch keinen Schritt im Verlauf anlegen,
                    // sonst nimmt „Schritt zurück“ etwas zurueck, das nie passiert ist.
                    sagen(`${text || 'Nichts zu tun.'} (${sekunden} s)`);
                    return;
                }
                verlauf.push(aktuell);
                aktuell = neu;
                zeigtOriginal = false;
                standZeigen();
                sagen(text
                    ? `${text} (${sekunden} s)`
                    : `Fertig in ${sekunden} Sekunden. Jetzt ${aktuell.width} × ${aktuell.height} Bildpunkte.`);
            } catch (fehler) {
                sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                arbeitAus();
            }
        });
    });
})();
