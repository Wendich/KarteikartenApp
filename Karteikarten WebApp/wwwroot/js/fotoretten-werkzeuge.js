// Die handfesten Werkzeuge von „Foto retten“: drehen, zuschneiden, Tonwerte spreizen,
// Weissabgleich, nachschaerfen.
//
// Diese Datei laedt NICHTS nach – alles rechnet der Browser auf der Leinwand, die er
// ohnehin hat. Deshalb sind diese Knoepfe sofort da, auch wenn kein einziges KI-Modell
// eingerichtet ist, und deshalb koennen sie nichts erfinden: es ist reine Rechnung.
//
// Alles geht ueber window.FotoRetten (siehe fotoretten.js), damit „Schritt zurueck“ und
// „Original zeigen“ weiter stimmen.
(function () {
    'use strict';

    const wurzel = document.getElementById('fotoretten');
    if (!wurzel || !window.FotoRetten) return;
    const FR = window.FotoRetten;

    function punkteHolen(quelle) {
        return quelle.getContext('2d', { willReadFrequently: true })
            .getImageData(0, 0, quelle.width, quelle.height);
    }

    function ausPunkten(daten) {
        const l = FR.neueLeinwand(daten.width, daten.height);
        l.getContext('2d').putImageData(daten, 0, 0);
        return l;
    }

    // ---------------------------------------------------------------- Drehen

    function drehen(grad) {
        const alt = FR.leinwand();
        const quer = grad === 90 || grad === 270;
        const neu = FR.neueLeinwand(quer ? alt.height : alt.width, quer ? alt.width : alt.height);
        const ctx = neu.getContext('2d');
        ctx.translate(neu.width / 2, neu.height / 2);
        ctx.rotate(grad * Math.PI / 180);
        ctx.drawImage(alt, -alt.width / 2, -alt.height / 2);
        return neu;
    }

    // ---------------------------------------------------------------- Tonwerte spreizen

    // Sucht den dunkelsten und den hellsten wirklich vorkommenden Wert und zieht die
    // Helligkeit darauf auseinander. Gerechnet wird ueber die HELLIGKEIT, nicht je Farbkanal –
    // sonst verschiebt sich nebenbei die Farbe, und dafuer gibt es den Weissabgleich.
    // Je ein halbes Prozent oben und unten wird abgeschnitten, damit ein einzelner heller
    // Staubkorn-Punkt nicht die ganze Rechnung bestimmt.
    function tonwerte(anteil) {
        const daten = punkteHolen(FR.leinwand());
        const d = daten.data;
        const zaehler = new Uint32Array(256);
        for (let i = 0; i < d.length; i += 4) {
            zaehler[Math.round(0.299 * d[i] + 0.587 * d[i + 1] + 0.114 * d[i + 2])]++;
        }
        const punkte = d.length / 4;
        const rand = Math.max(1, Math.floor(punkte * (anteil ?? 0.005)));

        let unten = 0, summe = 0;
        while (unten < 255 && summe + zaehler[unten] < rand) { summe += zaehler[unten]; unten++; }
        let oben = 255; summe = 0;
        while (oben > 0 && summe + zaehler[oben] < rand) { summe += zaehler[oben]; oben--; }
        if (oben - unten < 8) throw new Error('Das Bild nutzt den Tonwertumfang schon aus.');

        // Tabelle einmal ausrechnen statt je Bildpunkt – spart bei grossen Bildern viel Zeit.
        const tabelle = new Uint8Array(256);
        for (let w = 0; w < 256; w++) {
            tabelle[w] = Math.max(0, Math.min(255, Math.round((w - unten) * 255 / (oben - unten))));
        }
        for (let i = 0; i < d.length; i += 4) {
            d[i] = tabelle[d[i]]; d[i + 1] = tabelle[d[i + 1]]; d[i + 2] = tabelle[d[i + 2]];
        }
        return { leinwand: ausPunkten(daten), text: `Tonwerte von ${unten}–${oben} auf 0–255 gespreizt.` };
    }

    // ---------------------------------------------------------------- Weissabgleich

    // „Grauwelt“: Die Annahme ist, dass sich alle Farben eines normalen Fotos im Mittel zu
    // Grau ausgleichen. Weicht ein Kanal im Mittel ab, liegt das am Farbstich – also wird
    // jeder Kanal auf den gemeinsamen Mittelwert gezogen. Bei alten, vergilbten Bildern
    // nimmt das den Gelbstich heraus, ohne irgendetwas zu erfinden.
    function weissabgleich() {
        const daten = punkteHolen(FR.leinwand());
        const d = daten.data;
        let sr = 0, sg = 0, sb = 0;
        for (let i = 0; i < d.length; i += 4) { sr += d[i]; sg += d[i + 1]; sb += d[i + 2]; }
        const punkte = d.length / 4;
        const mr = sr / punkte, mg = sg / punkte, mb = sb / punkte;
        const mitte = (mr + mg + mb) / 3;
        if (!mr || !mg || !mb) throw new Error('Das Bild ist zu dunkel fuer einen Weissabgleich.');

        const fr = mitte / mr, fg = mitte / mg, fb = mitte / mb;
        const tr = new Uint8Array(256), tg = new Uint8Array(256), tb = new Uint8Array(256);
        for (let w = 0; w < 256; w++) {
            tr[w] = Math.min(255, Math.round(w * fr));
            tg[w] = Math.min(255, Math.round(w * fg));
            tb[w] = Math.min(255, Math.round(w * fb));
        }
        for (let i = 0; i < d.length; i += 4) {
            d[i] = tr[d[i]]; d[i + 1] = tg[d[i + 1]]; d[i + 2] = tb[d[i + 2]];
        }
        const staerke = Math.round((Math.max(fr, fg, fb) / Math.min(fr, fg, fb) - 1) * 100);
        return { leinwand: ausPunkten(daten), text: `Farbstich um ${staerke} % ausgeglichen.` };
    }

    // ---------------------------------------------------------------- Nachschaerfen

    // Kastenunschaerfe, dreimal hintereinander angewandt. Das ergibt fast genau eine
    // Gauss-Unschaerfe, rechnet aber ein Vielfaches schneller, weil jede Zeile und jede
    // Spalte nur einmal durchlaufen wird (gleitende Summe).
    function weichzeichnen(quelle, breite, hoehe, radius) {
        let ein = quelle, aus = new Float32Array(quelle.length);
        for (let runde = 0; runde < 3; runde++) {
            for (let k = 0; k < 3; k++) kastenZeilen(ein, aus, breite, hoehe, radius, k);
            [ein, aus] = [aus, ein];
            for (let k = 0; k < 3; k++) kastenSpalten(ein, aus, breite, hoehe, radius, k);
            [ein, aus] = [aus, ein];
        }
        return ein;
    }

    function kastenZeilen(ein, aus, breite, hoehe, radius, kanal) {
        const fenster = radius * 2 + 1;
        for (let y = 0; y < hoehe; y++) {
            const zeile = y * breite * 3 + kanal;
            let summe = ein[zeile] * (radius + 1);
            for (let x = 1; x <= radius; x++) summe += ein[zeile + Math.min(x, breite - 1) * 3];
            for (let x = 0; x < breite; x++) {
                aus[zeile + x * 3] = summe / fenster;
                summe += ein[zeile + Math.min(x + radius + 1, breite - 1) * 3]
                       - ein[zeile + Math.max(x - radius, 0) * 3];
            }
        }
    }

    function kastenSpalten(ein, aus, breite, hoehe, radius, kanal) {
        const fenster = radius * 2 + 1, schritt = breite * 3;
        for (let x = 0; x < breite; x++) {
            const spalte = x * 3 + kanal;
            let summe = ein[spalte] * (radius + 1);
            for (let y = 1; y <= radius; y++) summe += ein[spalte + Math.min(y, hoehe - 1) * schritt];
            for (let y = 0; y < hoehe; y++) {
                aus[spalte + y * schritt] = summe / fenster;
                summe += ein[spalte + Math.min(y + radius + 1, hoehe - 1) * schritt]
                       - ein[spalte + Math.max(y - radius, 0) * schritt];
            }
        }
    }

    // Unscharfe Maske: Das Bild minus seine eigene unscharfe Fassung ergibt die Kanten.
    // Die werden wieder draufgerechnet. Die Schwelle sorgt dafuer, dass glatte Flaechen
    // (Himmel, Haut) in Ruhe gelassen werden – sonst schaerft man nur das Rauschen mit.
    function schaerfen(staerke, radius, schwelle) {
        const quelle = FR.leinwand();
        const daten = punkteHolen(quelle);
        const d = daten.data, breite = daten.width, hoehe = daten.height;
        const roh = new Float32Array(breite * hoehe * 3);
        for (let i = 0, p = 0; i < d.length; i += 4, p += 3) {
            roh[p] = d[i]; roh[p + 1] = d[i + 1]; roh[p + 2] = d[i + 2];
        }
        const weich = weichzeichnen(roh, breite, hoehe, radius ?? 2);
        for (let i = 0, p = 0; i < d.length; i += 4, p += 3) {
            for (let k = 0; k < 3; k++) {
                const kante = roh[p + k] - weich[p + k];
                if (Math.abs(kante) < (schwelle ?? 3)) continue;
                d[i + k] = Math.max(0, Math.min(255, Math.round(roh[p + k] + (staerke ?? 0.9) * kante)));
            }
        }
        return ausPunkten(daten);
    }

    // ---------------------------------------------------------------- Zuschneiden

    // Ein Rahmen zum Aufziehen, direkt ueber der Leinwand. Der Rahmen rechnet in
    // Anzeigegroesse; umgerechnet wird erst beim Uebernehmen, damit das Ergebnis auch bei
    // einem verkleinert dargestellten Bild punktgenau in voller Aufloesung schneidet.
    let schnittLaeuft = false;

    function zuschneidenStarten() {
        if (schnittLaeuft) return;
        schnittLaeuft = true;
        const buehne = FR.buehne();
        const anzeige = FR.anzeige();

        const huelle = document.createElement('div');
        huelle.className = 'fr-schnitt';
        const rahmen = document.createElement('div');
        rahmen.className = 'fr-schnitt-rahmen';
        rahmen.hidden = true;
        huelle.appendChild(rahmen);

        const leiste = document.createElement('div');
        leiste.className = 'fr-schnitt-leiste';
        const uebernehmen = document.createElement('button');
        uebernehmen.type = 'button';
        uebernehmen.className = 'btn btn-sm btn-primary';
        uebernehmen.textContent = 'Übernehmen';
        uebernehmen.disabled = true;
        const abbrechen = document.createElement('button');
        abbrechen.type = 'button';
        abbrechen.className = 'btn btn-sm btn-outline-secondary';
        abbrechen.textContent = 'Abbrechen';
        leiste.append(uebernehmen, abbrechen);
        huelle.appendChild(leiste);
        buehne.appendChild(huelle);

        FR.sagen('Ziehe mit der Maus oder dem Finger einen Rahmen auf.');

        let startX = 0, startY = 0, zieht = false;
        let kasten = null;   // in Anzeigegroesse

        const beenden = () => {
            huelle.remove();
            schnittLaeuft = false;
        };

        huelle.addEventListener('pointerdown', e => {
            if (e.target.closest('.fr-schnitt-leiste')) return;
            const platz = anzeige.getBoundingClientRect();
            startX = e.clientX - platz.left;
            startY = e.clientY - platz.top;
            zieht = true;
            // Erst auf Null setzen: sonst blitzt der Rahmen vom letzten Mal auf.
            kasten = { links: startX, oben: startY, breite: 0, hoehe: 0 };
            rahmen.style.left = startX + 'px';
            rahmen.style.top = startY + 'px';
            rahmen.style.width = '0px';
            rahmen.style.height = '0px';
            rahmen.hidden = false;
            uebernehmen.disabled = true;
            huelle.setPointerCapture(e.pointerId);
        });

        huelle.addEventListener('pointermove', e => {
            if (!zieht) return;
            const platz = anzeige.getBoundingClientRect();
            const x = Math.max(0, Math.min(platz.width, e.clientX - platz.left));
            const y = Math.max(0, Math.min(platz.height, e.clientY - platz.top));
            kasten = {
                links: Math.min(startX, x), oben: Math.min(startY, y),
                breite: Math.abs(x - startX), hoehe: Math.abs(y - startY)
            };
            rahmen.style.left = kasten.links + 'px';
            rahmen.style.top = kasten.oben + 'px';
            rahmen.style.width = kasten.breite + 'px';
            rahmen.style.height = kasten.hoehe + 'px';
            uebernehmen.disabled = kasten.breite < 8 || kasten.hoehe < 8;
        });

        // Ein bloßer Klick ohne Ziehen ist kein Rahmen – sonst bliebe ein unsichtbarer
        // Nullrahmen stehen und wuerde das ganze Bild abdunkeln.
        const ziehenAus = () => {
            zieht = false;
            if (!kasten || kasten.breite < 8 || kasten.hoehe < 8) {
                kasten = null;
                rahmen.hidden = true;
                uebernehmen.disabled = true;
            }
        };
        huelle.addEventListener('pointerup', ziehenAus);
        huelle.addEventListener('pointercancel', ziehenAus);

        uebernehmen.addEventListener('click', () => {
            const quelle = FR.leinwand();
            const platz = anzeige.getBoundingClientRect();
            const faktor = quelle.width / platz.width;
            const x = Math.round(kasten.links * faktor);
            const y = Math.round(kasten.oben * faktor);
            const b = Math.max(1, Math.round(kasten.breite * faktor));
            const h = Math.max(1, Math.round(kasten.hoehe * faktor));
            const neu = FR.neueLeinwand(b, h);
            neu.getContext('2d').drawImage(quelle, x, y, b, h, 0, 0, b, h);
            beenden();
            FR.anwenden(neu, `Zugeschnitten auf ${b} × ${h} Bildpunkte.`);
        });

        abbrechen.addEventListener('click', () => { beenden(); FR.sagen(''); });
    }

    // ---------------------------------------------------------------- Knoepfe

    const taten = {
        'drehen-links': () => ({ leinwand: drehen(270), text: 'Nach links gedreht.' }),
        'drehen-rechts': () => ({ leinwand: drehen(90), text: 'Nach rechts gedreht.' }),
        'tonwerte': () => tonwerte(),
        'weissabgleich': () => weissabgleich(),
        'schaerfen': () => ({ leinwand: schaerfen(), text: 'Nachgeschärft.' })
    };

    wurzel.querySelectorAll('.fr-werkzeug').forEach(knopf => {
        knopf.addEventListener('click', () => {
            if (!FR.hatBild()) return;
            const name = knopf.dataset.werkzeug;
            if (name === 'zuschneiden') { zuschneidenStarten(); return; }
            const tat = taten[name];
            if (!tat) return;
            try {
                const { leinwand, text } = tat();
                FR.anwenden(leinwand, text);
            } catch (fehler) {
                FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
            }
        });
    });
})();
