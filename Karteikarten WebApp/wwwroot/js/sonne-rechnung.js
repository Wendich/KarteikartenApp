// Sonnenstand nach dem Verfahren der NOAA: Auf- und Untergang, Dämmerung, Höhe, Taglänge.
// Wird vom Werkzeug „Sonnenaufgang“ (werkzeuge.js) und von der Seite „Heute“ (heute.js) benutzt.
// Dieselbe Rechnung steht als Python-Skript in Services/SonneCode.cs – beim Ändern alle anpassen.
(function () {
    const GRAD = Math.PI / 180;
    const TAG_MS = 86400000;

    // Julianischer Tag für 0 Uhr UTC eines Zeitpunkts in Millisekunden.
    const jultag = ms => ms / TAG_MS + 2440587.5;

    // Deklination (Grad) und Zeitgleichung (Minuten) zum julianischen Tag.
    function sonnenstand(jd) {
        const t = (jd - 2451545) / 36525;
        const l0 = (280.46646 + t * (36000.76983 + t * 0.0003032)) % 360;
        const m = 357.52911 + t * (35999.05029 - 0.0001537 * t);
        const e = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        const mr = m * GRAD;
        const mitte = Math.sin(mr) * (1.914602 - t * (0.004817 + 0.000014 * t))
            + Math.sin(2 * mr) * (0.019993 - 0.000101 * t) + Math.sin(3 * mr) * 0.000289;
        const omega = (125.04 - 1934.136 * t) * GRAD;
        const laenge = (l0 + mitte - 0.00569 - 0.00478 * Math.sin(omega)) * GRAD;
        const eps0 = 23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60;
        const eps = (eps0 + 0.00256 * Math.cos(omega)) * GRAD;
        const y = Math.tan(eps / 2) ** 2;
        const l0r = l0 * GRAD;
        return {
            dek: Math.asin(Math.sin(eps) * Math.sin(laenge)) / GRAD,
            zgl: 4 / GRAD * (y * Math.sin(2 * l0r) - 2 * e * Math.sin(mr)
                + 4 * e * y * Math.sin(mr) * Math.cos(2 * l0r)
                - 0.5 * y * y * Math.sin(4 * l0r) - 1.25 * e * e * Math.sin(2 * mr))
        };
    }

    // Auf- und Untergang als Zeitpunkte; null, wenn die Sonne den Winkel an diesem Tag nicht kreuzt.
    function ereignisse(tagMs, breite, laenge, winkel) {
        const { dek, zgl } = sonnenstand(jultag(tagMs) + 0.5);
        const mittag = 720 - 4 * laenge - zgl;
        const br = breite * GRAD, dk = dek * GRAD;
        const teiler = Math.cos(br) * Math.cos(dk);
        const zeit = min => new Date(tagMs + min * 60000);
        if (Math.abs(teiler) < 1e-12) return { auf: null, unter: null, mittag: zeit(mittag) };
        const cosH = (Math.cos((90 - winkel) * GRAD) - Math.sin(br) * Math.sin(dk)) / teiler;
        if (!isFinite(cosH) || cosH < -1 || cosH > 1) return { auf: null, unter: null, mittag: zeit(mittag) };
        const h = 4 * Math.acos(cosH) / GRAD;
        return { auf: zeit(mittag - h), unter: zeit(mittag + h), mittag: zeit(mittag) };
    }

    // Höhe der Sonnenmitte über dem Horizont in Grad (ohne Lichtbrechung).
    function hoehe(zeitpunkt, breite, laenge) {
        const ms = zeitpunkt.getTime();
        const { dek, zgl } = sonnenstand(jultag(ms));
        const minuten = (ms - Date.UTC(zeitpunkt.getUTCFullYear(), zeitpunkt.getUTCMonth(), zeitpunkt.getUTCDate())) / 60000;
        const stundenwinkel = ((minuten + zgl + 4 * laenge) / 4 - 180) * GRAD;
        const br = breite * GRAD, dk = dek * GRAD;
        return Math.asin(Math.sin(br) * Math.sin(dk) + Math.cos(br) * Math.cos(dk) * Math.cos(stundenwinkel)) / GRAD;
    }

    // Taglänge in Sekunden; am Polartag 86400, in der Polarnacht 0.
    function taglaenge(tagMs, breite, laenge, winkel) {
        const w = winkel === undefined ? -0.833 : winkel;
        const e = ereignisse(tagMs, breite, laenge, w);
        if (e.auf && e.unter) return (e.unter - e.auf) / 1000;
        return hoehe(e.mittag, breite, laenge) > w ? 86400 : 0;
    }

    window.BH_SONNE = {
        AUFGANG: -0.833,          // Oberrand der Sonne am Horizont, Lichtbrechung eingerechnet
        NACHT: -6,                // bürgerliche Dämmerung
        TAG_MS, ereignisse, hoehe, taglaenge
    };
})();
