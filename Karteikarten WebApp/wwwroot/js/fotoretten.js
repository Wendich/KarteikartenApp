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

    function arbeitAn(text) {
        laufText.textContent = text;
        lauf.hidden = false;
        wurzel.querySelectorAll('button').forEach(k => { k.dataset.vorherGesperrt = k.disabled ? '1' : ''; k.disabled = true; });
    }

    function arbeitAus() {
        lauf.hidden = true;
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

    async function bildLaden(datei) {
        if (!datei || !datei.type.startsWith('image/')) {
            sagen('Das war kein Bild. Bitte JPG, PNG oder WEBP.');
            return;
        }
        dateiName = (datei.name || 'foto').replace(/\.[^.]+$/, '');
        try {
            const bild = await createImageBitmap(datei);
            original = leinwandAus(bild);
            aktuell = leinwandAus(bild);
            verlauf.length = 0;
            bild.close?.();
            zeigen(aktuell);
            ablage.hidden = true;
            arbeit.hidden = false;
            knopfZurueck.disabled = true;
            sagen(`Geladen: ${aktuell.width} × ${aktuell.height} Bildpunkte.`);
        } catch (fehler) {
            sagen('Das Bild liess sich nicht oeffnen.');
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
        zeigen(aktuell);
        knopfZurueck.disabled = verlauf.length === 0;
        sagen('Ein Schritt zurueckgenommen.');
    });

    // Gedrueckt halten zeigt das Original – zum Vergleichen.
    ['mousedown', 'touchstart'].forEach(n => knopfOriginal.addEventListener(n, e => {
        e.preventDefault();
        if (original) zeigen(original);
    }));
    ['mouseup', 'mouseleave', 'touchend'].forEach(n => knopfOriginal.addEventListener(n, () => {
        if (aktuell) zeigen(aktuell);
    }));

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

    function ortLaden() {
        if (ortGeladen) return ortGeladen;
        ortGeladen = new Promise((erfuellen, ablehnen) => {
            const skript = document.createElement('script');
            skript.src = `${dateiPfad}/laufzeit/ort.min.js`;
            skript.onload = () => {
                // Die .wasm-Dateien liegen neben ort.min.js, nicht im Wurzelverzeichnis.
                window.ort.env.wasm.wasmPaths = `${dateiPfad}/laufzeit/`;
                // Hoechstens vier Faeden: mehr bringt im Browser kaum etwas und belastet
                // schwache Geraete unnoetig.
                window.ort.env.wasm.numThreads = Math.min(4, navigator.hardwareConcurrency || 2);
                erfuellen(window.ort);
            };
            skript.onerror = () => ablehnen(new Error('Die Rechenbibliothek fehlt auf dem Server.'));
            document.head.appendChild(skript);
        });
        return ortGeladen;
    }

    async function beschreibungenLaden() {
        if (beschreibungen) return beschreibungen;
        const antwort = await fetch(`${dateiPfad}/modelle.json`);
        if (!antwort.ok) throw new Error('Die Modellliste fehlt auf dem Server.');
        beschreibungen = await antwort.json();
        return beschreibungen;
    }

    async function sitzungHolen(ort, datei) {
        if (sitzungen.has(datei)) return sitzungen.get(datei);
        // WebGPU ist schneller, fehlt aber in manchen Browsern – WASM faengt das ab.
        const sitzung = await ort.InferenceSession.create(`${dateiPfad}/modelle/${datei}`, {
            executionProviders: ['webgpu', 'wasm'],
            graphOptimizationLevel: 'all'
        });
        sitzungen.set(datei, sitzung);
        return sitzung;
    }

    // ---------------------------------------------------------------- Umrechnen Bild <-> Tensor

    function abmessungen(quelle, eingang) {
        let breite = quelle.width, hoehe = quelle.height;
        const hoechst = eingang.hoechstkante || 0;
        if (hoechst > 0 && Math.max(breite, hoehe) > hoechst) {
            const faktor = hoechst / Math.max(breite, hoehe);
            breite = Math.round(breite * faktor);
            hoehe = Math.round(hoehe * faktor);
        }
        if (eingang.breite && eingang.hoehe) return { breite: eingang.breite, hoehe: eingang.hoehe };
        const teiler = eingang.teiler || 1;
        if (teiler > 1) {
            breite = Math.max(teiler, Math.round(breite / teiler) * teiler);
            hoehe = Math.max(teiler, Math.round(hoehe / teiler) * teiler);
        }
        return { breite, hoehe };
    }

    // Bildpunkte -> Float32 in der Form [1, Kanäle, Höhe, Breite].
    function zuTensor(ort, bildDaten, eingang) {
        const { data, width: b, height: h } = bildDaten;
        const minusEins = eingang.bereich === '-1..1';
        const grau = eingang.farbe === 'grau';
        const kanaele = grau ? 1 : 3;
        const werte = new Float32Array(kanaele * b * h);
        for (let i = 0, p = 0; i < data.length; i += 4, p++) {
            if (grau) {
                const g = (0.299 * data[i] + 0.587 * data[i + 1] + 0.114 * data[i + 2]) / 255;
                werte[p] = minusEins ? g * 2 - 1 : g;
            } else {
                for (let k = 0; k < 3; k++) {
                    const wert = data[i + k] / 255;
                    werte[k * b * h + p] = minusEins ? wert * 2 - 1 : wert;
                }
            }
        }
        return new ort.Tensor('float32', werte, [1, kanaele, h, b]);
    }

    // [1, 3, H, B] -> Leinwand. „bereich“ sagt, wie die Zahlen gemeint sind.
    function ausTensor(tensor, ausgang) {
        const [, kanaele, h, b] = tensor.dims;
        const werte = tensor.data;
        const minusEins = ausgang.bereich === '-1..1';
        const l = document.createElement('canvas');
        l.width = b; l.height = h;
        const ctx = l.getContext('2d', { willReadFrequently: true });
        const bildDaten = ctx.createImageData(b, h);
        for (let p = 0; p < b * h; p++) {
            for (let k = 0; k < 3; k++) {
                const roh = werte[(kanaele === 1 ? 0 : k) * b * h + p];
                const wert = minusEins ? (roh + 1) / 2 : roh;
                bildDaten.data[p * 4 + k] = Math.max(0, Math.min(255, Math.round(wert * 255)));
            }
            bildDaten.data[p * 4 + 3] = 255;
        }
        ctx.putImageData(bildDaten, 0, 0);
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
        const daten = klein.getContext('2d').getImageData(0, 0, breite, hoehe);

        const sitzung = await sitzungHolen(ort, plan.dateien[0]);
        const eingabeName = eingang.name || sitzung.inputNames[0];
        const eingaben = {};
        eingaben[eingabeName] = zuTensor(ort, daten, eingang);
        const ergebnis = await sitzung.run(eingaben);
        const ausgabe = ergebnis[ausgang.name || sitzung.outputNames[0]];

        if (ausgang.art === 'maske') {
            // Der zweite Durchgang fuellt die gefundenen Stellen auf (Kratzer entfernen).
            if (plan.dateien.length < 2) throw new Error('Zum Fuellen fehlt das zweite Modell.');
            const fuellSitzung = await sitzungHolen(ort, plan.dateien[1]);
            const fuellEingaben = {};
            fuellEingaben[fuellSitzung.inputNames[0]] = zuTensor(ort, daten, eingang);
            fuellEingaben[fuellSitzung.inputNames[1]] = ausgabe;
            const gefuellt = await fuellSitzung.run(fuellEingaben);
            return ausTensor(gefuellt[fuellSitzung.outputNames[0]], plan.fuellen || ausgang);
        }

        return ausTensor(ausgabe, ausgang);
    }

    wurzel.querySelectorAll('.fr-schritt').forEach(knopf => {
        knopf.addEventListener('click', async () => {
            if (!bereit) { sagen('Auf diesem Server ist noch kein Modell eingerichtet.'); return; }
            const schluessel = knopf.dataset.schritt;
            arbeitAn(`${knopf.textContent.trim()} – das kann beim ersten Mal etwas dauern, die Modelldatei wird geladen.`);
            try {
                const begonnen = performance.now();
                const neu = await schrittLaufen(schluessel);
                verlauf.push(aktuell);
                aktuell = neu;
                zeigen(aktuell);
                const sekunden = ((performance.now() - begonnen) / 1000).toFixed(1);
                sagen(`Fertig in ${sekunden} Sekunden. Jetzt ${aktuell.width} × ${aktuell.height} Bildpunkte.`);
            } catch (fehler) {
                sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                arbeitAus();
            }
        });
    });
})();
