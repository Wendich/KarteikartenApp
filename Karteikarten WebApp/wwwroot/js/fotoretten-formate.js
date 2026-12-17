// Öffnet Bildformate, die der Browser selbst nicht kann: TIFF, HEIC, AVIF, JPEG-XL.
//
// Dahinter steckt libvips, übersetzt nach WebAssembly (wasm-vips, MIT). libvips ist die
// Bibliothek, die fast jeder Bilderdienst im Netz benutzt; ihre Besonderheit ist, dass sie
// ein Bild nie ganz in den Speicher lädt, sondern in waagerechten Streifen durchschiebt.
// Deshalb geht hier auch ein 10.000 Punkte breiter Planscan, an dem der Browser sonst
// scheitert.
//
// Sie wird NUR geladen, wenn wirklich eine solche Datei kommt – rund 5 MB. Wer JPG lädt,
// merkt von dieser Datei nichts.
(function () {
    'use strict';

    if (!window.FotoRetten) return;
    const FR = window.FotoRetten;

    let vipsBereit = null;

    function vipsLaden() {
        if (vipsBereit) return vipsBereit;
        vipsBereit = FR.skriptLaden(`${FR.dateiPfad}/vips/vips.js`).then(() => window.Vips({
            // Die .wasm-Dateien liegen neben vips.js, nicht im Wurzelverzeichnis.
            locateFile: (datei) => `${FR.dateiPfad}/vips/${datei}`,
            // Ohne eigene Ausgabe in der Browserkonsole – Fehler kommen als Ausnahme zurück.
            print: () => { },
            printErr: () => { }
        }));
        return vipsBereit;
    }

    // Gibt einen PNG-Blob zurück, den jeder Browser anzeigen kann.
    async function umwandeln(datei) {
        const vips = await vipsLaden();
        const roh = new Uint8Array(await datei.arrayBuffer());
        let bild = null;
        try {
            bild = vips.Image.newFromBuffer(roh);

            // Scans sind oft riesig. Über 8000 Punkte Kantenlänge bringt im Browser nichts
            // mehr und kostet nur Speicher – also beim Öffnen schon maßvoll verkleinern.
            const groesste = Math.max(bild.width, bild.height);
            if (groesste > 8000) {
                const verkleinert = bild.resize(8000 / groesste);
                bild.delete();
                bild = verkleinert;
            }

            // Mehrseitige TIFFs (bei Plänen üblich): libvips lädt von sich aus nur die
            // erste Seite, und genau die wollen wir. Nichts weiter zu tun.

            // Scans aus der Druckvorstufe liegen oft in CMYK vor, manche TIFFs in Graustufen
            // mit 16 Bit. Ohne diese Umrechnung kommt beim Schreiben entweder ein Fehler
            // oder ein Bild mit vertauschten Farben heraus.
            if (bild.interpretation !== 'srgb') {
                const umgerechnet = bild.colourspace('srgb');
                bild.delete();
                bild = umgerechnet;
            }

            const png = bild.writeToBuffer('.png');
            return new Blob([png], { type: 'image/png' });
        } finally {
            // libvips rechnet in WebAssembly; was dort angelegt wird, muss von Hand weg,
            // sonst wächst der Speicher mit jedem geöffneten Bild.
            if (bild) { try { bild.delete(); } catch { /* schon weg */ } }
        }
    }

    FR.umwandlerSetzen(umwandeln);
})();
