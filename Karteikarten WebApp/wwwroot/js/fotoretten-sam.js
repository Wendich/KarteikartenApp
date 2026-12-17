// „Gegenstand antippen und entfernen“.
//
// Zwei Modelle arbeiten zusammen, beide schon auf dem Server:
//   1. SlimSAM (Apache-2.0) ueber transformers.js – du tippst auf etwas, es liefert den
//      genauen Umriss. SlimSAM ist die abgespeckte Fassung von Metas „Segment Anything“:
//      14 MB statt gut 350 MB, bei kaum schlechteren Umrissen.
//   2. MI-GAN – fuellt die markierte Stelle mit passender Umgebung. Das ist dasselbe Modell,
//      das beim Kratzerentfernen die Risse zuschuettet; angesprochen ueber
//      FotoRetten.stelleErsetzen().
//
// Der teure Teil ist der erste: das Bild einmal „verstehen“ (Einbettung). Das passiert
// einmal je Bild. Jeder weitere Tipp kostet danach nur Sekundenbruchteile, weil nur noch
// der kleine Entschluesseler rechnet.
(function () {
    'use strict';

    const wurzel = document.getElementById('fotoretten');
    if (!wurzel || !window.FotoRetten) return;
    const FR = window.FotoRetten;
    const knopf = wurzel.querySelector('.fr-sam');
    if (!knopf) return;

    let werkzeug = null;        // { t, modell, verarbeiter }
    let einbettung = null;      // zum gerade gezeigten Bild
    let einbettungFuer = null;  // auf welche Leinwand sie sich bezieht
    let laeuft = false;

    async function werkzeugHolen() {
        if (werkzeug) return werkzeug;
        const basis = `${FR.dateiPfad}/transformers`;
        // transformers.js ist ein ES-Modul; deshalb import() statt eines script-Elements.
        const t = await import(`${basis}/transformers.min.js`);

        // Nichts aus dem Netz nachladen: Alles liegt auf unserem Server.
        t.env.allowRemoteModels = false;
        t.env.allowLocalModels = true;
        t.env.localModelPath = basis + '/';
        // Eigener Ordner, nicht laufzeit/: transformers.js bringt seine eigene Fassung der
        // Rechenbibliothek mit und braucht genau die dazu passenden WebAssembly-Dateien.
        t.env.backends.onnx.wasm.wasmPaths = `${basis}/ort/`;
        t.env.backends.onnx.wasm.numThreads = self.crossOriginIsolated
            ? Math.min(4, navigator.hardwareConcurrency || 2) : 1;

        const name = 'Xenova/slimsam-77-uniform';
        // dtype „q8“ waehlt die quantisierten Dateien – 13 MB statt 54 MB.
        // device „wasm“ ausdruecklich: sonst kann transformers.js den WebGPU-Bau der
        // Rechenbibliothek anfordern, und der ist noch einmal 29 MB gross.
        const modell = await t.SamModel.from_pretrained(name, { dtype: 'q8', device: 'wasm' });
        const verarbeiter = await t.AutoProcessor.from_pretrained(name);
        werkzeug = { t, modell, verarbeiter };
        return werkzeug;
    }

    /** Das Bild einmal „verstehen“. Teuer, deshalb gemerkt, solange das Bild gleich bleibt. */
    async function einbettungHolen() {
        const bildLeinwand = FR.leinwand();
        if (einbettung && einbettungFuer === bildLeinwand) return einbettung;
        const { t, modell, verarbeiter } = await werkzeugHolen();
        const roh = await t.RawImage.fromURL(bildLeinwand.toDataURL('image/png'));
        const eingaben = await verarbeiter(roh);
        const werte = await modell.get_image_embeddings(eingaben);
        einbettung = { eingaben, werte };
        einbettungFuer = bildLeinwand;
        return einbettung;
    }

    /**
     * Fragt SAM nach dem Umriss zu den angetippten Stellen.
     * „stellen“ sind Anteile von 0 bis 1, damit sie von der Anzeigegroesse unabhaengig sind.
     */
    async function umrissHolen(stellen) {
        const { t, modell, verarbeiter } = await werkzeugHolen();
        const { eingaben, werte } = await einbettungHolen();
        const umgerechnet = eingaben.reshaped_input_sizes[0];

        const punkte = stellen.map(s => [s.x * umgerechnet[1], s.y * umgerechnet[0]]);
        const marken = stellen.map(s => BigInt(s.dazu ? 1 : 0));
        const eingabePunkte = new t.Tensor('float32', punkte.flat(Infinity), [1, 1, punkte.length, 2]);
        const eingabeMarken = new t.Tensor('int64', marken, [1, 1, marken.length]);

        const ausgabe = await modell({ ...werte, input_points: eingabePunkte, input_labels: eingabeMarken });
        const masken = await verarbeiter.post_process_masks(
            ausgabe.pred_masks, eingaben.original_sizes, eingaben.reshaped_input_sizes);

        // SAM liefert drei Vorschlaege (grob, mittel, fein) mit je einer Gueteschaetzung.
        // Der beste wird genommen.
        const guete = ausgabe.iou_scores.data;
        let beste = 0;
        for (let i = 1; i < guete.length; i++) if (guete[i] > guete[beste]) beste = i;

        // post_process_masks gibt einen TENSOR zurueck, kein Bild: Form [1, 3, Hoehe, Breite],
        // Wahrheitswerte, und die drei Vorschlaege liegen HINTEREINANDER, nicht verschraenkt.
        // (Nachgemessen: planar gelesen deckt sich die Maske auf die Zehntelprozent genau mit
        // dem Gegenstand, verschraenkt gelesen kam Unsinn heraus.)
        const maske = masken[0];
        const [, , hoehe, breite] = maske.dims;
        const flaeche = hoehe * breite;
        const l = FR.neueLeinwand(breite, hoehe);
        const ctx = l.getContext('2d');
        const daten = ctx.createImageData(breite, hoehe);
        let treffer = 0;
        for (let p = 0; p < flaeche; p++) {
            if (!maske.data[beste * flaeche + p]) continue;
            treffer++;
            daten.data[p * 4] = 255;
            daten.data[p * 4 + 1] = 255;
            daten.data[p * 4 + 2] = 255;
            daten.data[p * 4 + 3] = 255;
        }
        ctx.putImageData(daten, 0, 0);
        return { leinwand: l, treffer, anteil: treffer / flaeche, guete: guete[beste] };
    }

    // ---------------------------------------------------------------- Bedienung

    function modusStarten() {
        if (laeuft) return;
        laeuft = true;
        const buehne = FR.buehne();
        const anzeige = FR.anzeige();
        const stellen = [];
        let letzterUmriss = null;

        const huelle = document.createElement('div');
        huelle.className = 'fr-tippen';

        // Vorschau des Umrisses, deckungsgleich ueber dem Bild.
        const vorschau = document.createElement('canvas');
        vorschau.className = 'fr-tippen-umriss';
        huelle.appendChild(vorschau);

        const leiste = document.createElement('div');
        leiste.className = 'fr-schnitt-leiste';
        const entfernen = document.createElement('button');
        entfernen.type = 'button';
        entfernen.className = 'btn btn-sm btn-primary';
        entfernen.textContent = 'Entfernen';
        entfernen.disabled = true;
        const zurueck = document.createElement('button');
        zurueck.type = 'button';
        zurueck.className = 'btn btn-sm btn-outline-light';
        zurueck.textContent = 'Punkt zurück';
        zurueck.disabled = true;
        const abbrechen = document.createElement('button');
        abbrechen.type = 'button';
        abbrechen.className = 'btn btn-sm btn-outline-light';
        abbrechen.textContent = 'Abbrechen';
        leiste.append(entfernen, zurueck, abbrechen);
        huelle.appendChild(leiste);
        buehne.appendChild(huelle);

        const beenden = () => { huelle.remove(); laeuft = false; };

        function umrissZeichnen(umriss) {
            vorschau.width = anzeige.clientWidth;
            vorschau.height = anzeige.clientHeight;
            const ctx = vorschau.getContext('2d');
            ctx.clearRect(0, 0, vorschau.width, vorschau.height);
            if (umriss) {
                ctx.globalAlpha = 0.45;
                ctx.drawImage(umriss.leinwand, 0, 0, vorschau.width, vorschau.height);
                ctx.globalAlpha = 1;
            }
            // Die angetippten Stellen als Punkte darueber.
            for (const s of stellen) {
                ctx.beginPath();
                ctx.arc(s.x * vorschau.width, s.y * vorschau.height, 6, 0, Math.PI * 2);
                ctx.fillStyle = s.dazu ? '#3ddc84' : '#ff6b6b';
                ctx.strokeStyle = '#000';
                ctx.lineWidth = 2;
                ctx.fill();
                ctx.stroke();
            }
        }

        async function auffrischen() {
            if (stellen.length === 0) {
                letzterUmriss = null;
                umrissZeichnen(null);
                entfernen.disabled = true;
                zurueck.disabled = true;
                return;
            }
            FR.arbeitAn(werkzeug ? 'Suche den Umriss …' : 'Lade das Modell (14 MB, nur beim ersten Mal) …');
            try {
                letzterUmriss = await umrissHolen(stellen);
                umrissZeichnen(letzterUmriss);
                entfernen.disabled = letzterUmriss.treffer === 0;
                zurueck.disabled = false;
                FR.sagen(letzterUmriss.treffer === 0
                    ? 'Dort wurde nichts erkannt. Tippe genauer in den Gegenstand hinein.'
                    : `Umriss gefunden (Güte ${(letzterUmriss.guete * 100).toFixed(0)} %). `
                      + 'Noch ein Tipp vergrößert die Auswahl, Rechtsklick nimmt etwas weg.');
            } catch (fehler) {
                FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                FR.arbeitAus();
                // Die Leiste gehoert zum Werkzeug, nicht zur Seite – sie bleibt bedienbar.
                entfernen.disabled = !letzterUmriss || letzterUmriss.treffer === 0;
                zurueck.disabled = stellen.length === 0;
                abbrechen.disabled = false;
            }
        }

        huelle.addEventListener('contextmenu', e => e.preventDefault());

        huelle.addEventListener('pointerdown', async e => {
            if (e.target.closest('.fr-schnitt-leiste')) return;
            const platz = anzeige.getBoundingClientRect();
            stellen.push({
                x: (e.clientX - platz.left) / platz.width,
                y: (e.clientY - platz.top) / platz.height,
                // Rechte Maustaste nimmt etwas aus der Auswahl heraus.
                dazu: e.button !== 2
            });
            await auffrischen();
        });

        zurueck.addEventListener('click', async () => { stellen.pop(); await auffrischen(); });
        abbrechen.addEventListener('click', () => { beenden(); FR.sagen(''); });

        entfernen.addEventListener('click', async () => {
            if (!letzterUmriss) return;
            beenden();
            FR.arbeitAn('Fülle die Stelle …');
            try {
                const neu = await FR.stelleErsetzen(letzterUmriss.leinwand);
                FR.anwenden(neu, 'Gegenstand entfernt und die Stelle aufgefüllt. '
                    + 'Das Übrige des Bildes ist unverändert geblieben.');
            } catch (fehler) {
                FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            } finally {
                FR.arbeitAus();
            }
        });

        FR.sagen('Tippe auf den Gegenstand, der verschwinden soll.');
    }

    knopf.addEventListener('click', () => {
        if (!FR.hatBild()) return;
        modusStarten();
    });
})();
