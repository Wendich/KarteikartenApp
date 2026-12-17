// Kleiner Zuschneide- und Dreh-Editor für Bilder, die in eine Notiz kommen.
//
// Rechnet alles im Browser auf einer Leinwand – keine Bibliothek, kein Server, kein Modell.
// Gedacht für den Alltag: das abfotografierte Blatt hat Tischkante und Daumen mit drauf, und
// das Handy hat es quer gespeichert. Beides ist hier in zwei Klicks weg, bevor das Bild
// überhaupt hochgeladen wird. Was nicht hochgeladen wird, belegt auch keinen Speicherplatz.
//
// Benutzung:
//     window.BildZuschneiden.oeffnen(datei).then(function (fertig) {
//         if (fertig) hochladen(fertig);   // null heißt: abgebrochen
//     });
//
// Rührt der Benutzer nichts an, kommt die ORIGINALDATEI unverändert zurück. Das ist Absicht:
// ein JPG neu zu kodieren kostet Bildqualität, auch wenn sich nichts geändert hat.
(function () {
    'use strict';

    // Muss zur Serverseite passen: NotizBildSpeicher.MaxBytes.
    const HOECHSTGROESSE = 5 * 1024 * 1024;

    function neueLeinwand(breite, hoehe) {
        const l = document.createElement('canvas');
        l.width = breite;
        l.height = hoehe;
        return l;
    }

    /** Lädt die Datei in eine Leinwand – über createImageBitmap, sonst über ein Bild-Element. */
    async function leinwandAusDatei(datei) {
        let bild, aufraeumen = null;
        if (window.createImageBitmap) {
            bild = await createImageBitmap(datei);
        } else {
            const adresse = URL.createObjectURL(datei);
            aufraeumen = () => URL.revokeObjectURL(adresse);
            bild = await new Promise((erfuellen, ablehnen) => {
                const b = new Image();
                b.onload = () => erfuellen(b);
                b.onerror = () => ablehnen(new Error('Das Bild ließ sich nicht öffnen.'));
                b.src = adresse;
            });
        }
        const l = neueLeinwand(bild.width, bild.height);
        l.getContext('2d').drawImage(bild, 0, 0);
        if (bild.close) bild.close();
        if (aufraeumen) aufraeumen();
        return l;
    }

    function alsBlob(leinwand, typ, guete) {
        return new Promise(erfuellen => leinwand.toBlob(erfuellen, typ, guete));
    }

    /**
     * Macht aus der Leinwand eine Datei, die der Server auch annimmt.
     * PNG bleibt PNG (Bildschirmfotos und Striche sehen so am besten aus), alles andere wird
     * JPEG. Wird es zu groß, geht es stufenweise auf JPEG und zuletzt auf weniger Bildpunkte –
     * lieber ein etwas kleineres Bild als eine abgelehnte Datei.
     */
    async function alsDatei(leinwand, grundname, quelltyp) {
        const pngBevorzugt = quelltyp === 'image/png';
        let blob = pngBevorzugt
            ? await alsBlob(leinwand, 'image/png')
            : await alsBlob(leinwand, 'image/jpeg', 0.92);

        if (blob && blob.size > HOECHSTGROESSE && pngBevorzugt) {
            blob = await alsBlob(leinwand, 'image/jpeg', 0.9);
        }
        let arbeit = leinwand;
        for (let runde = 0; blob && blob.size > HOECHSTGROESSE && runde < 4; runde++) {
            const faktor = Math.sqrt(HOECHSTGROESSE / blob.size) * 0.95;
            const kleiner = neueLeinwand(
                Math.max(1, Math.round(arbeit.width * faktor)),
                Math.max(1, Math.round(arbeit.height * faktor)));
            kleiner.getContext('2d').drawImage(arbeit, 0, 0, kleiner.width, kleiner.height);
            arbeit = kleiner;
            blob = await alsBlob(arbeit, 'image/jpeg', 0.88);
        }
        if (!blob) throw new Error('Das Bild ließ sich nicht umwandeln.');

        const endung = blob.type === 'image/png' ? '.png' : '.jpg';
        const name = (grundname || 'bild').replace(/\.[^.]+$/, '') + endung;
        try {
            return new File([blob], name, { type: blob.type });
        } catch (keinFile) {
            // Ältere Browser kennen den File-Konstruktor nicht – FormData nimmt auch einen
            // Blob, der Name wird dort getrennt mitgegeben.
            blob.name = name;
            return blob;
        }
    }

    function knopf(text, klasse, titel) {
        const k = document.createElement('button');
        k.type = 'button';
        k.className = 'btn btn-sm ' + klasse;
        k.textContent = text;
        if (titel) k.title = titel;
        return k;
    }

    /**
     * Öffnet den Editor. Liefert ein Versprechen auf die einzufügende Datei –
     * oder auf null, wenn abgebrochen wurde.
     */
    function oeffnen(datei) {
        return new Promise(async (erfuellen) => {
            let arbeit;
            try {
                arbeit = await leinwandAusDatei(datei);
            } catch (fehler) {
                // Kann der Browser das Bild nicht öffnen, soll der Server es trotzdem
                // bekommen – vielleicht kann er mehr als wir hier.
                erfuellen(datei);
                return;
            }

            let veraendert = false;

            const hinter = document.createElement('div');
            hinter.className = 'bz-hinter';
            hinter.setAttribute('role', 'dialog');
            hinter.setAttribute('aria-modal', 'true');
            hinter.setAttribute('aria-label', 'Bild zuschneiden und drehen');

            const kasten = document.createElement('div');
            kasten.className = 'bz-kasten';

            const kopf = document.createElement('div');
            kopf.className = 'bz-kopf';
            kopf.textContent = 'Zuschneiden und drehen';

            const buehne = document.createElement('div');
            buehne.className = 'bz-buehne';
            const anzeige = document.createElement('canvas');
            anzeige.className = 'bz-leinwand';
            const schnitt = document.createElement('div');
            schnitt.className = 'bz-schnitt';
            const rahmen = document.createElement('div');
            rahmen.className = 'bz-rahmen';
            rahmen.hidden = true;
            schnitt.appendChild(rahmen);
            buehne.append(anzeige, schnitt);

            const hinweis = document.createElement('p');
            hinweis.className = 'bz-hinweis';
            hinweis.setAttribute('role', 'status');
            hinweis.setAttribute('aria-live', 'polite');

            const leiste = document.createElement('div');
            leiste.className = 'bz-leiste';
            const links = knopf('↺ Links', 'btn-outline-secondary', 'Eine Vierteldrehung nach links');
            const rechts = knopf('↻ Rechts', 'btn-outline-secondary', 'Eine Vierteldrehung nach rechts');
            const schneiden = knopf('✂️ Zuschneiden', 'btn-outline-secondary', 'Alles außerhalb des Rahmens wegschneiden');
            const neuAnfangen = knopf('↩️ Zurücksetzen', 'btn-outline-secondary', 'Wieder das Bild, wie es war');
            const luecke = document.createElement('span');
            luecke.className = 'bz-luecke';
            const abbrechen = knopf('Abbrechen', 'btn-outline-secondary');
            const einfuegen = knopf('Einfügen', 'btn-primary');
            schneiden.disabled = true;
            neuAnfangen.disabled = true;
            leiste.append(links, rechts, schneiden, neuAnfangen, luecke, abbrechen, einfuegen);

            kasten.append(kopf, buehne, hinweis, leiste);
            hinter.appendChild(kasten);
            document.body.appendChild(hinter);

            let auswahl = null;   // der aufgezogene Rahmen, in Anzeigepunkten

            function zeigen() {
                anzeige.width = arbeit.width;
                anzeige.height = arbeit.height;
                anzeige.getContext('2d').drawImage(arbeit, 0, 0);
                rahmenWeg();
                hinweis.textContent = arbeit.width + ' × ' + arbeit.height + ' Bildpunkte. '
                    + 'Zieh einen Rahmen auf, wenn du etwas wegschneiden willst.';
                neuAnfangen.disabled = !veraendert;
            }

            function rahmenWeg() {
                auswahl = null;
                rahmen.hidden = true;
                schneiden.disabled = true;
            }

            zeigen();

            // ---- Rahmen aufziehen -------------------------------------------------
            let startX = 0, startY = 0, zieht = false;

            schnitt.addEventListener('pointerdown', e => {
                const platz = anzeige.getBoundingClientRect();
                startX = e.clientX - platz.left;
                startY = e.clientY - platz.top;
                zieht = true;
                // Erst auf Null setzen: sonst blitzt der Rahmen vom letzten Mal auf.
                auswahl = { links: startX, oben: startY, breite: 0, hoehe: 0 };
                rahmen.style.left = startX + 'px';
                rahmen.style.top = startY + 'px';
                rahmen.style.width = '0px';
                rahmen.style.height = '0px';
                rahmen.hidden = false;
                schneiden.disabled = true;
                schnitt.setPointerCapture(e.pointerId);
            });

            schnitt.addEventListener('pointermove', e => {
                if (!zieht) return;
                const platz = anzeige.getBoundingClientRect();
                const x = Math.max(0, Math.min(platz.width, e.clientX - platz.left));
                const y = Math.max(0, Math.min(platz.height, e.clientY - platz.top));
                auswahl = {
                    links: Math.min(startX, x), oben: Math.min(startY, y),
                    breite: Math.abs(x - startX), hoehe: Math.abs(y - startY)
                };
                rahmen.style.left = auswahl.links + 'px';
                rahmen.style.top = auswahl.oben + 'px';
                rahmen.style.width = auswahl.breite + 'px';
                rahmen.style.height = auswahl.hoehe + 'px';
                schneiden.disabled = auswahl.breite < 8 || auswahl.hoehe < 8;
            });

            // Ein bloßer Klick ohne Ziehen ist kein Rahmen – sonst bliebe ein
            // unsichtbarer Nullrahmen stehen und würde das ganze Bild abdunkeln.
            const ziehenAus = () => {
                zieht = false;
                if (!auswahl || auswahl.breite < 8 || auswahl.hoehe < 8) rahmenWeg();
            };
            schnitt.addEventListener('pointerup', ziehenAus);
            schnitt.addEventListener('pointercancel', ziehenAus);

            // ---- Werkzeuge --------------------------------------------------------
            function drehen(grad) {
                const quer = grad === 90 || grad === 270;
                const neu = neueLeinwand(quer ? arbeit.height : arbeit.width,
                                         quer ? arbeit.width : arbeit.height);
                const ctx = neu.getContext('2d');
                ctx.translate(neu.width / 2, neu.height / 2);
                ctx.rotate(grad * Math.PI / 180);
                ctx.drawImage(arbeit, -arbeit.width / 2, -arbeit.height / 2);
                arbeit = neu;
                veraendert = true;
                zeigen();
            }

            links.addEventListener('click', () => drehen(270));
            rechts.addEventListener('click', () => drehen(90));

            schneiden.addEventListener('click', () => {
                if (!auswahl) return;
                // Der Rahmen liegt in Anzeigegröße; gerechnet wird in voller Auflösung,
                // damit nicht die Verkleinerung auf dem Bildschirm das Ergebnis bestimmt.
                const platz = anzeige.getBoundingClientRect();
                const faktor = arbeit.width / platz.width;
                const b = Math.max(1, Math.round(auswahl.breite * faktor));
                const h = Math.max(1, Math.round(auswahl.hoehe * faktor));
                const neu = neueLeinwand(b, h);
                neu.getContext('2d').drawImage(arbeit,
                    Math.round(auswahl.links * faktor), Math.round(auswahl.oben * faktor), b, h,
                    0, 0, b, h);
                arbeit = neu;
                veraendert = true;
                zeigen();
            });

            neuAnfangen.addEventListener('click', async () => {
                try {
                    arbeit = await leinwandAusDatei(datei);
                    veraendert = false;
                    zeigen();
                } catch (fehler) {
                    hinweis.textContent = 'Das Original ließ sich nicht noch einmal laden.';
                }
            });

            // ---- Schließen --------------------------------------------------------
            function schliessen(ergebnis) {
                document.removeEventListener('keydown', aufTaste, true);
                hinter.remove();
                erfuellen(ergebnis);
            }

            function aufTaste(e) {
                if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); schliessen(null); }
            }
            document.addEventListener('keydown', aufTaste, true);

            abbrechen.addEventListener('click', () => schliessen(null));

            einfuegen.addEventListener('click', async () => {
                if (!veraendert) { schliessen(datei); return; }
                einfuegen.disabled = true;
                hinweis.textContent = 'Wird fertig gemacht …';
                try {
                    schliessen(await alsDatei(arbeit, datei.name, datei.type));
                } catch (fehler) {
                    einfuegen.disabled = false;
                    hinweis.textContent = 'Das hat nicht geklappt: ' + (fehler && fehler.message || fehler);
                }
            });

            einfuegen.focus();
        });
    }

    window.BildZuschneiden = { oeffnen };
})();
