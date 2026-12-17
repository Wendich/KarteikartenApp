// Vergroessern mit Upscaler.js (ESRGAN-slim auf TensorFlow.js), als zweite Methode neben
// Real-ESRGAN aus der ONNX-Reihe.
//
// Warum zwei Wege fuer dieselbe Sache? Sie sind nicht gleich: Real-ESRGAN holt mehr heraus
// und erfindet dabei auch mehr (Haut wird glatt, Strukturen werden „erfunden“). ESRGAN-slim
// ist zurueckhaltender und bleibt naeher am Original – fuer Dokumente, Plaene und alles,
// wo erfundene Struktur stoert, ist das die bessere Wahl.
//
// Upscaler.js zerlegt das Bild selbst in Kacheln und meldet den Fortschritt. Dadurch gehen
// auch grosse Bilder, ohne dass der Speicher ueberlaeuft.
(function () {
    'use strict';

    const wurzel = document.getElementById('fotoretten');
    if (!wurzel || !window.FotoRetten) return;
    const FR = window.FotoRetten;
    const knopf = wurzel.querySelector('.fr-upscaler');
    if (!knopf) return;

    let rechner = null;

    async function rechnerHolen() {
        if (rechner) return rechner;
        const ordner = `${FR.dateiPfad}/upscaler`;
        // Reihenfolge zaehlt: TensorFlow zuerst, dann das Standardmodell, dann Upscaler.js –
        // die UMD-Fassung erwartet die beiden vorherigen als globale Namen.
        await FR.skriptLaden(`${ordner}/tf.min.js`);
        await FR.skriptLaden(`${ordner}/default-model.min.js`);
        await FR.skriptLaden(`${ordner}/upscaler.min.js`);

        // Das Modell wird hier von Hand beschrieben statt ueber das Modellpaket geladen:
        // dessen Pfad zeigt sonst auf ein fremdes CDN, und von dort darf nichts kommen.
        // Die Werte stehen so im Paket @upscalerjs/esrgan-slim (Bauart „rdn“).
        rechner = new window.Upscaler({
            model: {
                // Der Pfad MUSS unter _internals stehen – oben drueber ignoriert Upscaler.js
                // ihn und bricht mit „A valid path to a model JSON file must be provided“ ab.
                _internals: {
                    path: `${ordner}/x4/model.json`,
                    name: '@upscalerjs/esrgan-slim',
                    version: '1.0.0'
                },
                scale: 4,
                modelType: 'layers',
                inputRange: [0, 255],
                outputRange: [0, 255],
                meta: { architecture: 'rdn' }
            }
        });
        return rechner;
    }

    knopf.addEventListener('click', async () => {
        if (!FR.hatBild()) return;
        const quelle = FR.leinwand();
        // Vier mal so lang und vier mal so hoch heisst sechzehn mal so viele Bildpunkte.
        // Ab einer gewissen Groesse bringt das nichts mehr und dauert nur.
        if (quelle.width * quelle.height > 4_000_000) {
            FR.sagen('Das Bild ist dafür schon zu groß. Schneide erst zu, was du brauchst.');
            return;
        }
        const erstesMal = !rechner;
        FR.arbeitAn(erstesMal
            ? 'Lade TensorFlow und das Modell (2,4 MB, nur beim ersten Mal) …'
            : 'Vergrößere …');
        try {
            const werk = await rechnerHolen();
            const begonnen = performance.now();
            const ergebnis = await werk.upscale(quelle, {
                output: 'base64',
                patchSize: 128,
                padding: 6,
                progress: anteil => FR.arbeitAn(`Vergrößere … ${Math.round(anteil * 100)} %`)
            });
            const bild = new Image();
            await new Promise((erfuellen, ablehnen) => {
                bild.onload = erfuellen;
                bild.onerror = () => ablehnen(new Error('Das Ergebnis liess sich nicht lesen.'));
                bild.src = ergebnis;
            });
            const neu = FR.neueLeinwand(bild.width, bild.height);
            neu.getContext('2d').drawImage(bild, 0, 0);
            const sekunden = ((performance.now() - begonnen) / 1000).toFixed(1);
            FR.anwenden(neu, `Sanft vergrößert auf ${bild.width} × ${bild.height} in ${sekunden} Sekunden.`);
        } catch (fehler) {
            FR.sagen('Das hat nicht geklappt: ' + (fehler?.message || fehler));
        } finally {
            FR.arbeitAus();
        }
    });
})();
