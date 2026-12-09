// Wetterseite /wetter (der frühere Reiter „Heute“ ist darin aufgegangen).
// Die Daten kommen von /wetter/daten (Services/Wetter.cs, Quelle Deutscher Wetterdienst über Bright Sky).
// Gezeichnet wird nur, was auf der Seite vorhanden ist (Container-Ids w-jetzt, w-radar, w-diagramm …).
(function () {
    const $ = id => document.getElementById(id);
    if (!$("w-jetzt")) return;

    const SONNE = window.BH_SONNE;
    const SPEICHER = "sonne-ort";          // gleicher Ort wie im Werkzeug „Sonnenaufgang“
    const TAG_MS = 86400000;

    // Bright-Sky-Kennungen → Symbol und deutscher Text.
    const WETTER = {
        "clear-day": ["☀️", "klar"], "clear-night": ["🌙", "klar"],
        "partly-cloudy-day": ["⛅", "teils bewölkt"], "partly-cloudy-night": ["☁️", "teils bewölkt"],
        "cloudy": ["☁️", "bewölkt"], "fog": ["🌫️", "Nebel"], "wind": ["💨", "windig"],
        "rain": ["🌧️", "Regen"], "sleet": ["🌨️", "Schneeregen"], "snow": ["❄️", "Schnee"],
        "hail": ["🌨️", "Hagel"], "thunderstorm": ["⛈️", "Gewitter"]
    };
    const symbol = s => (WETTER[s] || ["·", "–"])[0];
    const zustand = s => (WETTER[s] || ["·", "unbekannt"])[1];

    const leeren = el => { while (el.firstChild) el.removeChild(el.firstChild); };
    const uhr = d => d.toLocaleTimeString("de-DE", { hour: "2-digit", minute: "2-digit" });
    const zahl = (n, k = 1) => n === null || n === undefined || !isFinite(n)
        ? "–" : n.toFixed(k).replace(".", ",").replace(/,0$/, "");
    const grad = n => n === null || n === undefined ? "–" : zahl(n, 1) + " °C";
    const tagName = d => d.toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long" });
    const istGleicherTag = (a, b) => a.toDateString() === b.toDateString();

    function el(tag, klasse, text) {
        const e = document.createElement(tag);
        if (klasse) e.className = klasse;
        if (text !== undefined) e.textContent = text;
        return e;
    }

    function zeile(ziel, name, wert) {
        const z = el("div", "d-flex justify-content-between gap-3 py-1 border-bottom");
        z.append(el("span", null, name), el("span", "text-end", wert));
        ziel.appendChild(z);
        return z;
    }

    // Kalenderwoche nach ISO 8601.
    function woche(d) {
        const t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
        t.setUTCDate(t.getUTCDate() + 4 - (t.getUTCDay() || 7));
        return Math.ceil(((t - Date.UTC(t.getUTCFullYear(), 0, 1)) / TAG_MS + 1) / 7);
    }

    // ---- Daten holen ------------------------------------------------------------------------

    let daten = null, tage = [], gewaehlt = 0;

    function ort() {
        const b = parseFloat(($("w-breite").value || "").replace(",", "."));
        const l = parseFloat(($("w-laenge").value || "").replace(",", "."));
        return { b, l, gueltig: isFinite(b) && isFinite(l) && b >= -90 && b <= 90 && l >= -180 && l <= 180 };
    }

    function fehler(text) {
        const box = $("w-fehler");
        box.textContent = text || "";
        box.classList.toggle("d-none", !text);
    }

    async function holen() {
        const o = ort();
        if (!o.gueltig) { fehler("Bitte Breitengrad (−90 bis 90) und Längengrad (−180 bis 180) eingeben."); return; }
        fehler("");
        $("w-jetzt").textContent = "Wetterdaten werden geholt …";
        try {
            const antwort = await fetch("/wetter/daten?breite=" + encodeURIComponent(o.b) + "&laenge=" + encodeURIComponent(o.l));
            if (!antwort.ok) throw new Error("HTTP " + antwort.status);
            daten = await antwort.json();
        } catch {
            daten = null;
            $("w-jetzt").textContent = "–";
            fehler("Die Wetterdaten sind gerade nicht erreichbar. Bitte später noch einmal versuchen.");
            return;
        }
        if (daten.hinweis) fehler(daten.hinweis);
        merken(o);
        tage = nachTagenGruppieren(daten.stunden || []);
        gewaehlt = 0;
        alleszeichnen();
    }

    function merken(o) {
        try {
            localStorage.setItem(SPEICHER, JSON.stringify({ breite: o.b, laenge: o.l }));
            const url = new URL(location.href);
            url.searchParams.set("breite", o.b);
            url.searchParams.set("laenge", o.l);
            history.replaceState(null, "", url);
        } catch { /* privater Modus: dann eben ohne Merken */ }
    }

    // Stunden nach Kalendertagen der Ortszeit bündeln (nicht nach UTC, sonst beginnt der Tag um 1 Uhr).
    function nachTagenGruppieren(stunden) {
        const karte = new Map();
        for (const s of stunden) {
            const d = new Date(s.z);
            if (isNaN(d)) continue;
            const schluessel = d.toLocaleDateString("sv-SE");       // ergibt JJJJ-MM-TT in Ortszeit
            if (!karte.has(schluessel)) karte.set(schluessel, []);
            karte.get(schluessel).push(Object.assign({ d }, s));
        }
        const heuteSchluessel = new Date().toLocaleDateString("sv-SE");
        return [...karte.entries()].filter(([schluessel]) => schluessel >= heuteSchluessel).map(([schluessel, liste]) => {
            const temps = liste.map(x => x.t).filter(x => x !== null && x !== undefined);
            const tags = liste.filter(x => x.d.getHours() >= 8 && x.d.getHours() <= 19);
            return {
                schluessel, datum: liste[0].d, liste,
                min: temps.length ? Math.min(...temps) : null,
                max: temps.length ? Math.max(...temps) : null,
                regen: liste.reduce((summe, x) => summe + (x.n || 0), 0),
                wahrscheinlich: Math.max(0, ...liste.map(x => x.p || 0)),
                wind: Math.max(0, ...liste.map(x => x.w || 0)),
                boe: Math.max(0, ...liste.map(x => x.b || 0)),
                sonne: liste.reduce((summe, x) => summe + (x.so || 0), 0) / 60,
                zustand: haeufigster((tags.length ? tags : liste).map(x => x.s))
            };
        });
    }

    function haeufigster(werte) {
        const zaehler = new Map();
        for (const w of werte) if (w) zaehler.set(w, (zaehler.get(w) || 0) + 1);
        let beste = null, anzahl = -1;
        // Niederschlag schlägt Bewölkung: ein Regentag heißt Regentag, auch wenn es nur drei Stunden regnet.
        const gewicht = s => (s === "thunderstorm" ? 6 : s === "snow" || s === "sleet" || s === "hail" ? 5 : s === "rain" ? 4 : 1);
        for (const [w, n] of zaehler) {
            const punkte = n * gewicht(w);
            if (punkte > anzahl) { anzahl = punkte; beste = w; }
        }
        return beste;
    }

    // ---- Darstellung ------------------------------------------------------------------------

    function alleszeichnen() {
        kopf();
        jetzt();
        warnungen();
        radar();
        tagwahl();
        diagramm();
        tagesliste();
        trend();
        sonne();
    }

    function kopf() {
        const ziel = $("w-datum");
        if (!ziel) return;
        const heute = new Date();
        ziel.textContent = heute.toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long", year: "numeric" })
            + " · KW " + woche(heute);
    }

    function jetzt() {
        const ziel = $("w-jetzt");
        if (!daten) return;
        leeren(ziel);

        // Messwert der Station, sonst die laufende Stunde aus der Vorhersage.
        const m = daten.jetzt;
        const laufend = (daten.stunden || []).find(s => Math.abs(new Date(s.z) - new Date()) < 1800000);
        const t = m && m.t !== null ? m.t : laufend ? laufend.t : null;
        const art = (m && m.zustand) || (laufend && laufend.s) || null;

        const kopfzeile = el("div", "d-flex align-items-center flex-wrap gap-3 mb-2");
        kopfzeile.append(el("span", "wetter-symbol", symbol(art)));
        kopfzeile.append(el("span", "display-5 fw-bold", grad(t)));
        kopfzeile.append(el("span", "fs-5", zustand(art)));
        ziel.appendChild(kopfzeile);

        const gitter = el("div", "row row-cols-2 row-cols-md-3 g-2 small");
        const feld = (name, wert) => {
            const spalte = el("div", "col");
            const kasten = el("div", "p-2 rounded wetter-feld");
            kasten.append(el("div", "text-muted", name), el("div", "fw-semibold", wert));
            spalte.appendChild(kasten);
            gitter.appendChild(spalte);
        };
        const wind = m && m.wind !== null ? m.wind : laufend ? laufend.w : null;
        const boe = m && m.boe !== null ? m.boe : laufend ? laufend.b : null;
        feld("Wind", wind === null ? "–" : zahl(wind, 0) + " km/h" + (boe ? " (Böen " + zahl(boe, 0) + ")" : ""));
        if (m) {
            feld("Luftfeuchte", m.feuchte === null ? "–" : m.feuchte + " %");
            feld("Luftdruck", m.druck === null ? "–" : zahl(m.druck, 0) + " hPa");
            feld("Sichtweite", m.sicht === null ? "–" : zahl(m.sicht / 1000, 1) + " km");
            feld("Regen letzte Stunde", m.regen60 === null ? "–" : zahl(m.regen60, 1) + " mm");
            feld("Bewölkung", m.wolken === null ? "–" : m.wolken + " %");
        }
        ziel.appendChild(gitter);

        const station = $("w-station");
        if (station) {
            const s = daten.station;
            const stand = m ? new Date(m.zeit) : null;
            station.textContent = s
                ? "Gemessen an der DWD-Station " + s.name
                  + (s.entfernung !== null ? " (" + zahl(s.entfernung, 1) + " km entfernt)" : "")
                  + (stand ? ", Stand " + uhr(stand) + " Uhr" : "")
                  + ". Vorhersage: MOSMIX-Punktvorhersage des DWD."
                : "Vorhersage: MOSMIX-Punktvorhersage des Deutschen Wetterdienstes.";
        }
    }

    function warnungen() {
        const ziel = $("w-warnungen");
        if (!ziel || !daten) return;
        leeren(ziel);
        const stufe = { minor: "alert-info", moderate: "alert-warning", severe: "alert-danger", extreme: "alert-danger" };
        for (const w of daten.warnungen || []) {
            const kasten = el("div", "alert " + (stufe[(w.schwere || "").toLowerCase()] || "alert-warning"));
            kasten.appendChild(el("div", "fw-semibold", "⚠️ " + w.titel));
            if (w.von || w.bis) {
                const von = w.von ? new Date(w.von) : null, bis = w.bis ? new Date(w.bis) : null;
                kasten.appendChild(el("div", "small", (von ? "von " + tagName(von) + ", " + uhr(von) + " Uhr" : "")
                    + (bis ? " bis " + tagName(bis) + ", " + uhr(bis) + " Uhr" : "")));
            }
            if (w.text) {
                const mehr = el("details", "small mt-1");
                mehr.appendChild(el("summary", null, "Was gemeldet wird"));
                mehr.appendChild(el("div", "mt-1", w.text));
                if (w.anweisung) mehr.appendChild(el("div", "mt-1 fw-semibold", w.anweisung));
                kasten.appendChild(mehr);
            }
            ziel.appendChild(kasten);
        }
    }

    // Regenradar: 5-Minuten-Schritte in Hundertstel Millimeter, nur die Zukunft ist interessant.
    function radar() {
        const ziel = $("w-radar");
        if (!ziel || !daten) return;
        leeren(ziel);
        const r = daten.radar;
        if (!r || !r.werte || !r.werte.length) { ziel.textContent = "Für diesen Ort liegt kein Radarbild vor (das Radar deckt Deutschland ab)."; return; }

        const start = new Date(r.start);
        const jetztMs = Date.now();
        const schritte = r.werte.map((wert, i) => ({ zeit: new Date(start.getTime() + i * 300000), wert }))
            .filter(s => s.zeit.getTime() > jetztMs - 300000);
        if (!schritte.length) { ziel.textContent = "Das Radarbild ist gerade nicht aktuell."; return; }

        const staerke = w => w * 0.12;                       // Hundertstel mm je 5 min → mm/h
        const erster = schritte.find(s => s.wert > 0);
        const satz = el("div", "mb-2");
        if (!erster) {
            satz.textContent = "Kein Niederschlag im Radar bis "
                + uhr(schritte[schritte.length - 1].zeit) + " Uhr.";
        } else {
            const staerkster = schritte.reduce((a, b) => b.wert > a.wert ? b : a);
            const wort = staerke(staerkster.wert) < 0.5 ? "leicht" : staerke(staerkster.wert) < 2.5 ? "mäßig" : "stark";
            satz.textContent = "Niederschlag ab etwa " + uhr(erster.zeit) + " Uhr, am stärksten gegen "
                + uhr(staerkster.zeit) + " Uhr (" + wort + ", etwa " + zahl(staerke(staerkster.wert), 1) + " mm/h).";
        }
        ziel.appendChild(satz);

        // Kleines Balkenband: ein Balken je 5 Minuten.
        const band = el("div", "radar-band");
        const hoechst = Math.max(...schritte.map(s => s.wert), 8);
        for (const s of schritte) {
            const balken = el("span", "radar-balken");
            balken.style.height = Math.max(2, Math.round(s.wert / hoechst * 26)) + "px";
            balken.title = uhr(s.zeit) + " Uhr: " + zahl(staerke(s.wert), 1) + " mm/h";
            if (s.wert === 0) balken.classList.add("radar-leer");
            band.appendChild(balken);
        }
        ziel.appendChild(band);
        const achse = el("div", "d-flex justify-content-between text-muted radar-achse");
        achse.append(el("span", null, uhr(schritte[0].zeit)), el("span", null, uhr(schritte[schritte.length - 1].zeit)));
        ziel.appendChild(achse);
    }

    function tagwahl() {
        const ziel = $("w-tagwahl");
        if (!ziel) return;
        leeren(ziel);
        const heute = new Date();
        tage.forEach((tag, i) => {
            const knopf = el("button", "btn btn-sm " + (i === gewaehlt ? "btn-primary" : "btn-outline-secondary"));
            knopf.type = "button";
            const morgen = new Date(heute.getTime() + TAG_MS);
            knopf.textContent = istGleicherTag(tag.datum, heute) ? "Heute"
                : istGleicherTag(tag.datum, morgen) ? "Morgen"
                : tag.datum.toLocaleDateString("de-DE", { weekday: "short", day: "numeric", month: "numeric" });
            knopf.addEventListener("click", () => { gewaehlt = i; tagwahl(); diagramm(); });
            ziel.appendChild(knopf);
        });
    }

    // ---- Diagramm: Temperaturlinie oben, Niederschlagsbalken darunter, gemeinsame Zeitachse ----

    const NS = "http://www.w3.org/2000/svg";
    const svgEl = (tag, attrs) => {
        const e = document.createElementNS(NS, tag);
        for (const k in attrs) e.setAttribute(k, attrs[k]);
        return e;
    };

    function diagramm() {
        const ziel = $("w-diagramm");
        if (!ziel) return;
        leeren(ziel);
        const tag = tage[gewaehlt];
        if (!tag) { ziel.textContent = "–"; return; }
        const stunden = tag.liste;

        const B = 760, H = 300, L = 40, R = 14;
        const tOben = 18, tUnten = 148, rOben = 188, rUnten = 252, achse = 268;
        const breite = B - L - R;
        const x = i => L + breite * (i + 0.5) / stunden.length;

        const temps = stunden.map(s => s.t).filter(t => t !== null && t !== undefined);
        const tMin = Math.floor(Math.min(...temps) - 1), tMax = Math.ceil(Math.max(...temps) + 1);
        const spanne = Math.max(1, tMax - tMin);
        const yT = t => tUnten - (t - tMin) / spanne * (tUnten - tOben);
        const nMax = Math.max(1, Math.ceil(Math.max(...stunden.map(s => s.n || 0)) * 2) / 2);
        const yN = n => rUnten - (n / nMax) * (rUnten - rOben);

        const svg = svgEl("svg", {
            viewBox: "0 0 " + B + " " + H, class: "wetter-svg", role: "img",
            "aria-label": "Temperatur und Niederschlag am " + tagName(tag.datum)
        });

        // Nacht hinterlegen (Sonnenauf- und -untergang aus der eigenen Rechnung).
        if (SONNE && daten) {
            const mitternacht = new Date(tag.datum.getFullYear(), tag.datum.getMonth(), tag.datum.getDate());
            const e = SONNE.ereignisse(Date.UTC(tag.datum.getFullYear(), tag.datum.getMonth(), tag.datum.getDate()),
                daten.breite, daten.laenge, SONNE.AUFGANG);
            const anteil = d => (d - mitternacht) / TAG_MS;
            const nacht = (von, bis) => {
                const x1 = L + breite * Math.max(0, Math.min(1, von)), x2 = L + breite * Math.max(0, Math.min(1, bis));
                if (x2 > x1) svg.appendChild(svgEl("rect", { x: x1, y: tOben, width: x2 - x1, height: tUnten - tOben, class: "wetter-nacht" }));
            };
            if (e.auf && e.unter) { nacht(0, anteil(e.auf)); nacht(anteil(e.unter), 1); }
            else if (SONNE.taglaenge(Date.UTC(tag.datum.getFullYear(), tag.datum.getMonth(), tag.datum.getDate()), daten.breite, daten.laenge) === 0) nacht(0, 1);
        }

        // Hilfslinien und Beschriftung der Temperaturachse.
        for (let i = 0; i <= 2; i++) {
            const wert = tMin + spanne * i / 2;
            const y = yT(wert);
            svg.appendChild(svgEl("line", { x1: L, y1: y, x2: B - R, y2: y, class: "wetter-gitter" }));
            const b = svgEl("text", { x: L - 6, y: y + 4, class: "wetter-achsentext", "text-anchor": "end" });
            b.textContent = zahl(wert, 0) + "°";
            svg.appendChild(b);
        }
        const nBeschriftung = svgEl("text", { x: L - 6, y: rUnten + 4, class: "wetter-achsentext", "text-anchor": "end" });
        nBeschriftung.textContent = "0";
        svg.appendChild(nBeschriftung);
        const nOben = svgEl("text", { x: L - 6, y: rOben + 10, class: "wetter-achsentext", "text-anchor": "end" });
        nOben.textContent = zahl(nMax, 1);
        svg.appendChild(nOben);
        svg.appendChild(svgEl("line", { x1: L, y1: rUnten, x2: B - R, y2: rUnten, class: "wetter-gitter" }));

        const titel1 = svgEl("text", { x: L, y: 12, class: "wetter-titel" });
        titel1.textContent = "Temperatur in °C";
        svg.appendChild(titel1);
        const titel2 = svgEl("text", { x: L, y: 180, class: "wetter-titel" });
        titel2.textContent = "Niederschlag in mm je Stunde";
        svg.appendChild(titel2);

        // Niederschlagsbalken.
        const balkenBreite = Math.max(3, breite / stunden.length - 3);
        stunden.forEach((s, i) => {
            if (!s.n) return;
            const y = yN(s.n);
            svg.appendChild(svgEl("rect", {
                x: x(i) - balkenBreite / 2, y, width: balkenBreite,
                height: Math.max(2, rUnten - y), rx: 2, class: "wetter-regen"
            }));
        });

        // Temperaturlinie.
        const punkte = stunden.map((s, i) => s.t === null || s.t === undefined ? null : x(i) + "," + yT(s.t)).filter(Boolean);
        if (punkte.length > 1)
            svg.appendChild(svgEl("polyline", { points: punkte.join(" "), class: "wetter-linie" }));

        // Höchst- und Tiefstwert direkt beschriften (nicht nur durch Farbe erkennbar).
        const beschrifte = (wert, suchen) => {
            const i = stunden.findIndex(s => s.t === wert);
            if (i < 0) return;
            svg.appendChild(svgEl("circle", { cx: x(i), cy: yT(wert), r: 4, class: "wetter-punkt" }));
            const t = svgEl("text", {
                x: Math.min(B - R - 20, Math.max(L + 14, x(i))), y: yT(wert) + (suchen === "max" ? -10 : 16),
                class: "wetter-wert", "text-anchor": "middle"
            });
            t.textContent = zahl(wert, 1) + "°";
            svg.appendChild(t);
        };
        if (temps.length) { beschrifte(Math.max(...temps), "max"); beschrifte(Math.min(...temps), "min"); }

        // Zeitachse alle drei Stunden.
        stunden.forEach((s, i) => {
            if (s.d.getHours() % 3 !== 0) return;
            const t = svgEl("text", { x: x(i), y: achse, class: "wetter-achsentext", "text-anchor": "middle" });
            t.textContent = String(s.d.getHours()).padStart(2, "0");
            svg.appendChild(t);
        });

        // „Jetzt“-Marke.
        const jetztZeit = new Date();
        if (istGleicherTag(tag.datum, jetztZeit)) {
            const i = (jetztZeit.getHours() + jetztZeit.getMinutes() / 60);
            const xj = L + breite * i / 24;
            svg.appendChild(svgEl("line", { x1: xj, y1: tOben, x2: xj, y2: rUnten, class: "wetter-jetzt" }));
        }

        // Berührungsfläche je Stunde für Fadenkreuz und Hinweisfeld.
        const kreuz = svgEl("line", { x1: 0, y1: tOben, x2: 0, y2: rUnten, class: "wetter-kreuz", style: "display:none" });
        svg.appendChild(kreuz);
        const hinweis = el("div", "wetter-hinweis");
        hinweis.style.display = "none";
        stunden.forEach((s, i) => {
            const feld = svgEl("rect", { x: x(i) - breite / stunden.length / 2, y: tOben, width: breite / stunden.length, height: rUnten - tOben, fill: "transparent" });
            const zeigen = () => {
                kreuz.setAttribute("x1", x(i));
                kreuz.setAttribute("x2", x(i));
                kreuz.style.display = "";
                hinweis.style.display = "";
                // Auf die andere Hälfte legen, damit es die Stelle nicht verdeckt, auf die man zeigt.
                const links = x(i) < B / 2;
                hinweis.style.left = links ? "auto" : "0";
                hinweis.style.right = links ? "0" : "auto";
                leeren(hinweis);
                hinweis.appendChild(el("div", "fw-semibold", uhr(s.d) + " Uhr · " + symbol(s.s) + " " + zustand(s.s)));
                hinweis.appendChild(el("div", null, grad(s.t)));
                hinweis.appendChild(el("div", null, "Niederschlag " + zahl(s.n || 0, 1) + " mm" + (s.p !== null && s.p !== undefined ? " · " + s.p + " % Wahrscheinlichkeit" : "")));
                hinweis.appendChild(el("div", null, "Wind " + zahl(s.w, 0) + " km/h" + (s.b ? " (Böen " + zahl(s.b, 0) + ")" : "")));
            };
            feld.addEventListener("mouseenter", zeigen);
            feld.addEventListener("touchstart", zeigen, { passive: true });
            svg.appendChild(feld);
        });
        svg.addEventListener("mouseleave", () => { kreuz.style.display = "none"; hinweis.style.display = "none"; });

        const rahmen = el("div", "wetter-rahmen");
        rahmen.append(svg, hinweis);
        ziel.appendChild(rahmen);

        const zusammenfassung = el("p", "small text-muted mt-2 mb-0",
            tagName(tag.datum) + ": " + symbol(tag.zustand) + " " + zustand(tag.zustand)
            + ", " + grad(tag.min) + " bis " + grad(tag.max)
            + ", Niederschlag " + zahl(tag.regen, 1) + " mm (Wahrscheinlichkeit bis " + tag.wahrscheinlich + " %)"
            + ", Wind bis " + zahl(tag.wind, 0) + " km/h"
            + (tag.boe ? ", Böen bis " + zahl(tag.boe, 0) + " km/h" : "")
            + ", Sonnenschein " + zahl(tag.sonne, 1) + " h.");
        ziel.appendChild(zusammenfassung);
        tabelle(tag);
    }

    function tabelle(tag) {
        const ziel = $("w-tabelle");
        if (!ziel) return;
        leeren(ziel);
        const t = el("table", "table table-sm table-striped small mb-0");
        const kopfzeile = el("tr");
        for (const name of ["Uhr", "Wetter", "Temperatur", "Niederschlag", "Wahrsch.", "Wind", "Böen"])
            kopfzeile.appendChild(el("th", null, name));
        t.appendChild(el("thead")).appendChild(kopfzeile);
        const koerper = el("tbody");
        for (const s of tag.liste) {
            const z = el("tr");
            z.appendChild(el("td", null, uhr(s.d)));
            z.appendChild(el("td", null, symbol(s.s) + " " + zustand(s.s)));
            z.appendChild(el("td", null, grad(s.t)));
            z.appendChild(el("td", null, zahl(s.n || 0, 1) + " mm"));
            z.appendChild(el("td", null, s.p === null || s.p === undefined ? "–" : s.p + " %"));
            z.appendChild(el("td", null, zahl(s.w, 0) + " km/h"));
            z.appendChild(el("td", null, s.b ? zahl(s.b, 0) + " km/h" : "–"));
            koerper.appendChild(z);
        }
        t.appendChild(koerper);
        ziel.appendChild(t);
    }

    function tagesliste() {
        const ziel = $("w-tage");
        if (!ziel) return;
        leeren(ziel);
        const heute = new Date();
        for (const tag of tage) {
            const z = el("div", "d-flex flex-wrap align-items-baseline gap-2 py-1 border-bottom");
            const name = istGleicherTag(tag.datum, heute) ? "Heute"
                : tag.datum.toLocaleDateString("de-DE", { weekday: "short", day: "numeric", month: "numeric" });
            z.appendChild(el("span", "fw-semibold wetter-tagname", name));
            z.appendChild(el("span", null, symbol(tag.zustand) + " " + zustand(tag.zustand)));
            z.appendChild(el("span", "ms-auto fw-semibold", grad(tag.max)));
            z.appendChild(el("span", "text-muted", grad(tag.min)));
            z.appendChild(el("span", "wetter-regenwert", "💧 " + zahl(tag.regen, 1) + " mm · " + tag.wahrscheinlich + " %"));
            z.appendChild(el("span", "text-muted", "💨 " + zahl(tag.wind, 0) + " km/h"));
            ziel.appendChild(z);
        }
    }

    function trend() {
        const ziel = $("w-trend");
        if (!ziel || !daten) return;
        leeren(ziel);
        const letzter = tage.length ? tage[tage.length - 1].schluessel : "";
        const weiter = (daten.trend || []).filter(t => t.d > letzter);
        if (!weiter.length) { ziel.textContent = "Für diesen Ort liegt kein längerer Trend vor."; return; }
        for (const t of weiter) {
            const d = new Date(t.d + "T12:00:00");
            const z = el("div", "d-flex flex-wrap align-items-baseline gap-2 py-1 border-bottom");
            z.appendChild(el("span", "fw-semibold wetter-tagname", d.toLocaleDateString("de-DE", { weekday: "short", day: "numeric", month: "numeric" })));
            z.appendChild(el("span", "ms-auto fw-semibold", grad(t.max)));
            z.appendChild(el("span", "text-muted", grad(t.min)));
            z.appendChild(el("span", "wetter-regenwert", "💧 " + zahl(t.n || 0, 1) + " mm" + (t.p !== null ? " · " + t.p + " %" : "")));
            ziel.appendChild(z);
        }
    }

    function sonne() {
        const ziel = $("w-sonne");
        if (!ziel || !SONNE || !daten) return;
        leeren(ziel);
        const jetztZeit = new Date();
        const tagMs = Date.UTC(jetztZeit.getFullYear(), jetztZeit.getMonth(), jetztZeit.getDate());
        const e = SONNE.ereignisse(tagMs, daten.breite, daten.laenge, SONNE.AUFGANG);
        const d = SONNE.ereignisse(tagMs, daten.breite, daten.laenge, SONNE.NACHT);
        const dauer = SONNE.taglaenge(tagMs, daten.breite, daten.laenge);
        const unterschied = dauer - SONNE.taglaenge(tagMs - TAG_MS, daten.breite, daten.laenge);
        if (e.auf && e.unter) {
            zeile(ziel, "Sonnenaufgang", uhr(e.auf) + " Uhr");
            zeile(ziel, "Sonnenuntergang", uhr(e.unter) + " Uhr");
        } else {
            zeile(ziel, dauer === 0 ? "Polarnacht" : "Mitternachtssonne", dauer === 0 ? "Die Sonne geht heute nicht auf" : "Die Sonne geht heute nicht unter");
        }
        zeile(ziel, "Taglänge", Math.floor(dauer / 3600) + " h " + String(Math.floor((dauer % 3600) / 60)).padStart(2, "0") + " min"
            + " (" + (unterschied > 30 ? "+" : unterschied < -30 ? "−" : "±")
            + Math.abs(Math.round(unterschied)) + " s gegenüber gestern)");
        if (d.auf && d.unter) zeile(ziel, "Hell genug (Dämmerung −6°)", uhr(d.auf) + " bis " + uhr(d.unter) + " Uhr");
        const hoch = SONNE.hoehe(jetztZeit, daten.breite, daten.laenge);
        zeile(ziel, "Sonnenhöhe jetzt", zahl(hoch, 1) + "°" + (hoch < SONNE.NACHT ? " – dunkel" : hoch < SONNE.AUFGANG ? " – Dämmerung" : ""));
    }

    // ---- Bedienung --------------------------------------------------------------------------

    function paarEinfuegen(text) {
        const zahlen = (text || "").match(/-?\d+(?:[.,]\d+)?/g);
        if (!zahlen || zahlen.length < 2) return false;
        $("w-breite").value = zahlen[0].replace(",", ".");
        $("w-laenge").value = zahlen[1].replace(",", ".");
        return true;
    }

    for (const id of ["w-breite", "w-laenge"]) {
        $(id).addEventListener("change", holen);
        $(id).addEventListener("paste", ev => {
            const text = ev.clipboardData && ev.clipboardData.getData("text");
            if (/[,;\s]/.test(text || "") && paarEinfuegen(text)) { ev.preventDefault(); holen(); }
        });
    }
    if ($("w-neu")) $("w-neu").addEventListener("click", holen);
    $("w-standort").addEventListener("click", () => {
        if (!navigator.geolocation) { fehler("Dieser Browser kennt keine Standortabfrage. Bitte die Zahlen eintippen."); return; }
        const knopf = $("w-standort");
        knopf.disabled = true;
        navigator.geolocation.getCurrentPosition(
            pos => {
                knopf.disabled = false;
                $("w-breite").value = pos.coords.latitude.toFixed(4);
                $("w-laenge").value = pos.coords.longitude.toFixed(4);
                holen();
            },
            () => { knopf.disabled = false; fehler("Der Standort war nicht zu bekommen. Bitte im Browser erlauben oder die Zahlen eintippen."); },
            { timeout: 10000, maximumAge: 600000 });
    });

    // Ort aus der Adresse, sonst der zuletzt benutzte, sonst die Voreinstellung aus dem HTML.
    const adresse = new URLSearchParams(location.search);
    if (adresse.has("breite") && adresse.has("laenge")) {
        $("w-breite").value = adresse.get("breite");
        $("w-laenge").value = adresse.get("laenge");
    } else {
        try {
            const gemerkt = JSON.parse(localStorage.getItem(SPEICHER) || "null");
            if (gemerkt && isFinite(gemerkt.breite) && isFinite(gemerkt.laenge)) {
                $("w-breite").value = gemerkt.breite;
                $("w-laenge").value = gemerkt.laenge;
            }
        } catch { /* unlesbarer Speicher: Voreinstellung behalten */ }
    }
    kopf();
    holen();
})();
