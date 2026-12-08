// Alle Werkzeuge laufen vollständig im Browser.
(function () {
    const wurzel = document.getElementById("werkzeug");
    if (!wurzel) return;
    const $ = id => document.getElementById(id);
    const zahl = id => { const v = parseFloat($(id).value.replace(",", ".")); return isFinite(v) ? v : NaN; };
    const fmt = (n, stellen = 6) => isFinite(n) ? String(+n.toFixed(stellen)).replace(".", ",") : "–";
    const speichern = (blob, name) => {
        const a = document.createElement("a");
        a.href = URL.createObjectURL(blob);
        a.download = name;
        a.click();
        setTimeout(() => URL.revokeObjectURL(a.href), 5000);
    };
    const leeren = el => { while (el.firstChild) el.removeChild(el.firstChild); };

    const werkzeuge = {
        gluecksrad() {
            const canvas = $("rad-canvas"), ctx = canvas.getContext("2d");
            const MAX_BESCHRIFTET = 36, MAX_SPANNE = 100000, MAX_EINTRAEGE = 200, SPEICHER = "gluecksrad-eintraege";
            const FARBEN = [["#e63946", "#fff"], ["#f4a261", "#000"], ["#2a9d8f", "#fff"], ["#e9c46a", "#000"],
                ["#457b9d", "#fff"], ["#90be6d", "#000"], ["#9b5de5", "#fff"], ["#f15bb5", "#000"],
                ["#264653", "#fff"], ["#00bbf9", "#000"]];
            let winkel = 0, dreht = false, gezogeneZahlen = new Set(), entfernteZeilen = [];
            const verlauf = [];

            // Gleichverteilte Ganzzahl in [0, n) ohne Modulo-Verzerrung (Verwerfungsverfahren).
            function zufall(n) {
                const grenze = 4294967296 - (4294967296 % n), wert = new Uint32Array(1);
                do crypto.getRandomValues(wert); while (wert[0] >= grenze);
                return wert[0] % n;
            }

            const listenModus = () => $("rad-modus-liste").checked;
            const zeilen = () => $("rad-text").value.split(/\r?\n/).map(z => z.trim()).filter(Boolean);

            // Ziehbare Werte: Zahlen von–bis bzw. Listeneinträge (ohne bereits gezogene, falls entfernt wird).
            function topf() {
                if (listenModus()) {
                    const liste = zeilen();
                    return liste.length > MAX_EINTRAEGE
                        ? { fehler: "Höchstens " + MAX_EINTRAEGE + " Einträge." }
                        : liste.length ? { werte: liste } : { fehler: "Bitte mindestens einen Eintrag eingeben." };
                }
                const von = parseInt($("rad-min").value, 10), bis = parseInt($("rad-max").value, 10);
                if (!Number.isFinite(von) || !Number.isFinite(bis)) return { fehler: "Bitte zwei ganze Zahlen eingeben." };
                if (von > bis) return { fehler: "„Von“ muss kleiner oder gleich „Bis“ sein." };
                if (bis - von + 1 > MAX_SPANNE) return { fehler: "Höchstens " + MAX_SPANNE.toLocaleString("de-DE") + " Zahlen im Bereich." };
                const werte = [];
                for (let z = von; z <= bis; z++) if (!gezogeneZahlen.has(z)) werte.push(String(z));
                return werte.length ? { werte } : { fehler: "Alle Zahlen wurden gezogen. „Zurücksetzen“ beginnt neu." };
            }

            // Felder auf dem Rad: bei sehr vielen Werten nur bunte Felder ohne Beschriftung.
            function felder(t) {
                if (!t.werte) return [null, null, null, null, null, null, null, null];
                return t.werte.length <= MAX_BESCHRIFTET ? t.werte : new Array(12).fill(null);
            }

            function zeichnen() {
                const t = topf(), f = felder(t), n = f.length, schritt = 2 * Math.PI / n;
                const groesse = canvas.clientWidth || 420, dpr = window.devicePixelRatio || 1;
                if (canvas.width !== Math.round(groesse * dpr)) canvas.width = canvas.height = Math.round(groesse * dpr);
                ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
                ctx.clearRect(0, 0, groesse, groesse);
                const mitte = groesse / 2, radius = mitte - 6;
                const vorder = getComputedStyle(document.body).getPropertyValue("--bs-body-color").trim() || "#212529";
                const schrift = Math.max(10, Math.min(18, Math.floor(radius * 2.6 / n), Math.floor(radius / 9)));
                for (let i = 0; i < n; i++) {
                    const [farbe, textFarbe] = t.werte ? FARBEN[i % FARBEN.length] : ["#adb5bd", "#000"];
                    ctx.beginPath();
                    ctx.moveTo(mitte, mitte);
                    ctx.arc(mitte, mitte, radius, winkel + i * schritt, winkel + (i + 1) * schritt);
                    ctx.closePath();
                    ctx.fillStyle = farbe;
                    ctx.fill();
                    ctx.strokeStyle = "rgba(255,255,255,.7)";
                    ctx.lineWidth = 1.5;
                    ctx.stroke();
                    if (f[i] === null) continue;
                    ctx.save();
                    ctx.translate(mitte, mitte);
                    ctx.rotate(winkel + (i + 0.5) * schritt);
                    ctx.fillStyle = textFarbe;
                    ctx.font = "600 " + schrift + "px \"Times New Roman\", Times, serif";
                    ctx.textAlign = "right";
                    ctx.textBaseline = "middle";
                    const text = f[i].length > 18 ? f[i].slice(0, 17) + "…" : f[i];
                    ctx.fillText(text, radius - 10, 0, radius * 0.72);
                    ctx.restore();
                }
                ctx.beginPath();
                ctx.arc(mitte, mitte, radius * 0.1, 0, 2 * Math.PI);
                ctx.fillStyle = vorder;
                ctx.fill();
                // Zeiger oben, zeigt zur Radmitte.
                ctx.beginPath();
                ctx.moveTo(mitte - 13, 0);
                ctx.lineTo(mitte + 13, 0);
                ctx.lineTo(mitte, 28);
                ctx.closePath();
                ctx.fillStyle = vorder;
                ctx.fill();
                $("rad-hinweis").textContent = t.fehler || (t.werte.length + (t.werte.length === 1 ? " Möglichkeit" : " Möglichkeiten"));
                $("rad-drehen").disabled = dreht || !t.werte;
            }

            function verlaufZeigen() {
                const ol = $("rad-historie");
                leeren(ol);
                verlauf.forEach(w => { const li = document.createElement("li"); li.textContent = w; ol.appendChild(li); });
            }

            function fertig(wert) {
                dreht = false;
                $("rad-einstellungen").disabled = false;
                $("rad-ergebnis").textContent = wert;
                verlauf.unshift(wert);
                if (verlauf.length > 10) verlauf.pop();
                verlaufZeigen();
                if ($("rad-entfernen").checked) {
                    if (listenModus()) {
                        const liste = $("rad-text").value.split(/\r?\n/);
                        const stelle = liste.findIndex(z => z.trim() === wert);
                        if (stelle >= 0) { entfernteZeilen.push(liste[stelle]); liste.splice(stelle, 1); }
                        $("rad-text").value = liste.join("\n");
                        merken();
                    } else {
                        gezogeneZahlen.add(parseInt(wert, 10));
                    }
                }
                zeichnen();
            }

            function drehen() {
                const t = topf();
                if (dreht || !t.werte) return;
                const index = zufall(t.werte.length), wert = t.werte[index];
                const f = felder(t), n = f.length, schritt = 2 * Math.PI / n;
                // Bei unbeschrifteten Feldern ist das Zielfeld egal, das Ergebnis steht im Text.
                const feld = f[0] === null ? zufall(n) : index;
                const versatz = (zufall(1000) / 1000 - 0.5) * 0.8;
                // Der Zeiger steht bei -90°: Endwinkel so wählen, dass die Feldmitte (± Versatz) darunter liegt.
                let ziel = -Math.PI / 2 - (feld + 0.5 + versatz) * schritt;
                const umdrehung = 2 * Math.PI;
                ziel -= Math.floor((ziel - winkel) / umdrehung) * umdrehung;
                ziel += umdrehung * (4 + zufall(3));
                $("rad-ergebnis").textContent = "…";
                if (window.matchMedia("(prefers-reduced-motion: reduce)").matches) {
                    winkel = ziel % umdrehung;
                    return fertig(wert);
                }
                dreht = true;
                $("rad-drehen").disabled = true;
                $("rad-einstellungen").disabled = true;
                const start = winkel, dauer = 3000 + zufall(2001), beginn = performance.now();
                function bild(jetzt) {
                    const p = Math.min(1, (jetzt - beginn) / dauer);
                    winkel = start + (ziel - start) * (1 - Math.pow(1 - p, 3));
                    zeichnen();
                    if (p < 1) requestAnimationFrame(bild);
                    else { winkel %= umdrehung; fertig(wert); }
                }
                requestAnimationFrame(bild);
            }

            function merken() { try { localStorage.setItem(SPEICHER, $("rad-text").value); } catch { } }

            function modusZeigen() {
                $("rad-zahl-box").hidden = listenModus();
                $("rad-liste-box").hidden = !listenModus();
                zeichnen();
            }

            try { const alt = localStorage.getItem(SPEICHER); if (alt) $("rad-text").value = alt; } catch { }
            document.querySelectorAll("input[name=rad-modus]").forEach(r => r.addEventListener("change", modusZeigen));
            ["rad-min", "rad-max"].forEach(id => $(id).addEventListener("input", () => { gezogeneZahlen.clear(); zeichnen(); }));
            $("rad-text").addEventListener("input", () => { merken(); zeichnen(); });
            $("rad-drehen").addEventListener("click", drehen);
            $("rad-zuruecksetzen").addEventListener("click", () => {
                if (dreht) return;
                gezogeneZahlen.clear();
                if (entfernteZeilen.length) {
                    const rest = $("rad-text").value.replace(/\s+$/, "");
                    $("rad-text").value = (rest ? rest + "\n" : "") + entfernteZeilen.join("\n");
                    entfernteZeilen = [];
                    merken();
                }
                verlauf.length = 0;
                verlaufZeigen();
                $("rad-ergebnis").textContent = " ";
                zeichnen();
            });
            window.addEventListener("resize", () => { if (!dreht) zeichnen(); });
            modusZeigen();
        },

        qr() {
            const zeichne = () => {
                const t = $("qr-text").value;
                leeren($("qr-bild"));
                if (!t) return;
                const q = qrcode(0, "M");
                q.addData(t);
                q.make();
                const img = document.createElement("img");
                img.src = q.createDataURL(8, 4);
                img.alt = "QR-Code";
                img.id = "qr-img";
                $("qr-bild").appendChild(img);
            };
            $("qr-text").addEventListener("input", zeichne);
            $("qr-speichern").addEventListener("click", () => {
                const img = $("qr-img");
                if (!img) return;
                const c = document.createElement("canvas");
                c.width = img.naturalWidth; c.height = img.naturalHeight;
                c.getContext("2d").drawImage(img, 0, 0);
                c.toBlob(b => speichern(b, "qr-code.png"), "image/png");
            });
        },

        rechner() {
            const rahmen = $("rechner-rahmen");
            if (!rahmen) return;
            const wurzelEl = document.documentElement;
            const themaSenden = () => {
                const thema = wurzelEl.getAttribute("data-bs-theme") === "light" ? "light" : "dark";
                if (rahmen.contentWindow) rahmen.contentWindow.postMessage({ typ: "thema", wert: thema }, location.origin);
            };
            rahmen.addEventListener("load", themaSenden);
            new MutationObserver(themaSenden).observe(wurzelEl, { attributes: true, attributeFilter: ["data-bs-theme"] });
            // Der Rechner meldet seine Höhe, damit der Rahmen ohne zweiten Scrollbalken auskommt.
            window.addEventListener("message", e => {
                if (e.origin !== location.origin || e.source !== rahmen.contentWindow) return;
                if (e.data && e.data.typ === "rechner-hoehe") rahmen.style.height = Math.max(520, e.data.hoehe) + "px";
            });
        },

        // Sonnenzeiten: Aufgang, Untergang, Taglänge, Dämmerung – Verfahren der NOAA.
        // Dieselbe Rechnung steckt in Services/SonneCode.cs (Python) – beim Ändern beide anpassen.
        sonne() {
            const GRAD = Math.PI / 180;
            const AUFGANG = -0.833;              // Oberrand der Sonne am Horizont, Lichtbrechung eingerechnet
            const NACHT = -6;                    // bürgerliche Dämmerung: ab hier gilt es als dunkel
            const TOTBEREICH = 30;               // Sekunden Unterschied, unter denen die Taglänge als gleich gilt
            const DAEMMERUNG = [["Bürgerliche Dämmerung (−6°)", -6], ["Nautische Dämmerung (−12°)", -12], ["Astronomische Dämmerung (−18°)", -18]];
            const SPEICHER = "sonne-ort";
            const TAG_MS = 86400000;

            // Julianischer Tag für 0 Uhr UTC eines Kalendertages.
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
            function taglaenge(tagMs, breite, laenge) {
                const e = ereignisse(tagMs, breite, laenge, AUFGANG);
                if (e.auf && e.unter) return (e.unter - e.auf) / 1000;
                return hoehe(e.mittag, breite, laenge) > AUFGANG ? 86400 : 0;
            }

            const uhr = d => d ? d.toLocaleTimeString("de-DE", { hour: "2-digit", minute: "2-digit" }) : "—";
            const datum = d => d.toLocaleDateString("de-DE", { day: "numeric", month: "long", year: "numeric" });
            const dauer = s => Math.floor(s / 3600) + " h " + String(Math.floor((s % 3600) / 60)).padStart(2, "0") + " min";
            // Mitternacht UTC des eingegebenen Kalendertages (die Rechnung arbeitet in UTC).
            const tagAusFeld = () => {
                const teile = ($("sonne-tag").value || "").split("-").map(Number);
                return teile.length === 3 && teile.every(isFinite) ? Date.UTC(teile[0], teile[1] - 1, teile[2]) : NaN;
            };
            const heuteIso = () => {
                const j = new Date();
                return [j.getFullYear(), String(j.getMonth() + 1).padStart(2, "0"), String(j.getDate()).padStart(2, "0")].join("-");
            };

            function reihe(ziel, name, wert, gross) {
                const z = document.createElement("div");
                z.className = "d-flex justify-content-between gap-3 py-1 border-bottom" + (gross ? " fs-5 fw-semibold" : "");
                const a = document.createElement("span");
                a.textContent = name;
                const b = document.createElement("span");
                b.className = "text-end";
                b.textContent = wert;
                z.append(a, b);
                ziel.appendChild(z);
            }

            function fehlerZeigen(text) {
                const box = $("sonne-fehler");
                box.textContent = text || "";
                box.classList.toggle("d-none", !text);
            }

            function rechnen() {
                const breite = zahl("sonne-breite"), laenge = zahl("sonne-laenge"), tagMs = tagAusFeld();
                const ziel = $("sonne-ergebnis"), extreme = $("sonne-extreme");
                leeren(ziel);
                leeren(extreme);
                if (!isFinite(breite) || !isFinite(laenge) || breite < -90 || breite > 90 || laenge < -180 || laenge > 180) {
                    fehlerZeigen("Bitte einen Breitengrad zwischen −90 und 90 und einen Längengrad zwischen −180 und 180 eingeben.");
                    return;
                }
                if (!isFinite(tagMs)) { fehlerZeigen("Bitte ein Datum wählen."); return; }
                fehlerZeigen("");

                const e = ereignisse(tagMs, breite, laenge, AUFGANG);
                const dauerHeute = taglaenge(tagMs, breite, laenge);
                const unterschied = dauerHeute - taglaenge(tagMs - TAG_MS, breite, laenge);
                const trend = unterschied > TOTBEREICH ? "zunehmend (+)" : unterschied < -TOTBEREICH ? "abnehmend (−)" : "gleich (=), Sonnenwende";

                const kopf = document.createElement("div");
                kopf.className = "text-muted small mb-2";
                kopf.textContent = datum(new Date(tagMs)) + " · " + breite.toFixed(4) + " / " + laenge.toFixed(4)
                    + " · Zeiten in " + (Intl.DateTimeFormat().resolvedOptions().timeZone || "Ortszeit deines Geräts");
                ziel.appendChild(kopf);

                if (e.auf && e.unter) {
                    reihe(ziel, "Sonnenaufgang", uhr(e.auf), true);
                    reihe(ziel, "Sonnenuntergang", uhr(e.unter), true);
                } else {
                    reihe(ziel, dauerHeute === 0 ? "Polarnacht" : "Mitternachtssonne",
                        dauerHeute === 0 ? "Die Sonne geht heute nicht auf" : "Die Sonne geht heute nicht unter", true);
                }
                reihe(ziel, "Taglänge", dauer(dauerHeute) + " (" + Math.round(dauerHeute / 60) + " Minuten)");
                reihe(ziel, "Gegenüber gestern", (unterschied >= 0 ? "+" : "−") + Math.abs(Math.round(unterschied)) + " Sekunden · " + trend);
                reihe(ziel, "Höchststand (wahrer Mittag)", uhr(e.mittag) + " · " + hoehe(e.mittag, breite, laenge).toFixed(1).replace(".", ",") + "° hoch");
                for (const [name, winkel] of DAEMMERUNG) {
                    const d = ereignisse(tagMs, breite, laenge, winkel);
                    reihe(ziel, name, d.auf && d.unter ? uhr(d.auf) + " bis " + uhr(d.unter) : "an diesem Tag nicht");
                }
                if ($("sonne-tag").value === heuteIso()) {
                    const jetzt = new Date(), h = hoehe(jetzt, breite, laenge);
                    reihe(ziel, "Jetzt (" + uhr(jetzt) + ")", h.toFixed(1).replace(".", ",") + "° hoch · "
                        + (h < NACHT ? "dunkel, Nachtmodus" : h < AUFGANG ? "Dämmerung" : "Tag"));
                }

                // Jahresextreme: nach der Uhr am Ort, Sommerzeit also eingerechnet.
                const jahr = new Date(tagMs).getUTCFullYear();
                let fruehAuf = null, spaetAuf = null, fruehUnter = null, spaetUnter = null, kuerzester = null, laengster = null;
                for (let t = Date.UTC(jahr, 0, 1); t < Date.UTC(jahr + 1, 0, 1); t += TAG_MS) {
                    const tag = ereignisse(t, breite, laenge, AUFGANG);
                    const laengeTag = taglaenge(t, breite, laenge);
                    if (!kuerzester || laengeTag < kuerzester.wert) kuerzester = { wert: laengeTag, tag: t };
                    if (!laengster || laengeTag > laengster.wert) laengster = { wert: laengeTag, tag: t };
                    if (!tag.auf || !tag.unter) continue;
                    // Auf die Sekunde vergleichen, sonst gewinnt bei gerundeten Minuten der erste von mehreren gleichen Tagen.
                    const aufMin = tag.auf.getHours() * 3600 + tag.auf.getMinutes() * 60 + tag.auf.getSeconds();
                    const unterMin = tag.unter.getHours() * 3600 + tag.unter.getMinutes() * 60 + tag.unter.getSeconds();
                    if (!fruehAuf || aufMin < fruehAuf.min) fruehAuf = { min: aufMin, zeit: tag.auf };
                    if (!spaetAuf || aufMin > spaetAuf.min) spaetAuf = { min: aufMin, zeit: tag.auf };
                    if (!fruehUnter || unterMin < fruehUnter.min) fruehUnter = { min: unterMin, zeit: tag.unter };
                    if (!spaetUnter || unterMin > spaetUnter.min) spaetUnter = { min: unterMin, zeit: tag.unter };
                }
                if (fruehAuf) {
                    reihe(extreme, "Frühester Sonnenaufgang " + jahr, uhr(fruehAuf.zeit) + " am " + datum(fruehAuf.zeit));
                    reihe(extreme, "Spätester Sonnenaufgang " + jahr, uhr(spaetAuf.zeit) + " am " + datum(spaetAuf.zeit));
                    reihe(extreme, "Frühester Sonnenuntergang " + jahr, uhr(fruehUnter.zeit) + " am " + datum(fruehUnter.zeit));
                    reihe(extreme, "Spätester Sonnenuntergang " + jahr, uhr(spaetUnter.zeit) + " am " + datum(spaetUnter.zeit));
                }
                reihe(extreme, "Längster Tag " + jahr, dauer(laengster.wert) + " am " + datum(new Date(laengster.tag)));
                reihe(extreme, "Kürzester Tag " + jahr, dauer(kuerzester.wert) + " am " + datum(new Date(kuerzester.tag)));
                const hinweis = document.createElement("p");
                hinweis.className = "text-muted mt-2 mb-0";
                hinweis.textContent = "Die Extreme stehen nach der Uhr, Sommerzeit also eingerechnet. "
                    + "Deshalb liegt der früheste Sonnenuntergang vor der Wintersonnenwende, der späteste Sonnenaufgang erst danach.";
                extreme.appendChild(hinweis);

                try {
                    localStorage.setItem(SPEICHER, JSON.stringify({ breite, laenge }));
                    const url = new URL(location.href);
                    url.searchParams.set("breite", breite);
                    url.searchParams.set("laenge", laenge);
                    history.replaceState(null, "", url);
                } catch { /* privater Modus: dann eben ohne Merken */ }
            }

            // Ein eingefügtes Koordinatenpaar („48.137154, 11.576124“) auf beide Felder verteilen.
            function paarEinfuegen(text) {
                const zahlen = (text || "").match(/-?\d+(?:[.,]\d+)?/g);
                if (!zahlen || zahlen.length < 2) return false;
                $("sonne-breite").value = zahlen[0].replace(",", ".");
                $("sonne-laenge").value = zahlen[1].replace(",", ".");
                return true;
            }

            for (const id of ["sonne-breite", "sonne-laenge"]) {
                $(id).addEventListener("input", rechnen);
                $(id).addEventListener("paste", ev => {
                    const text = ev.clipboardData && ev.clipboardData.getData("text");
                    if (/[,;\s]/.test(text || "") && paarEinfuegen(text)) {
                        ev.preventDefault();
                        rechnen();
                    }
                });
            }
            $("sonne-tag").addEventListener("change", rechnen);
            $("sonne-standort").addEventListener("click", () => {
                if (!navigator.geolocation) { fehlerZeigen("Dieser Browser kennt keine Standortabfrage. Bitte die Zahlen eintippen."); return; }
                const knopf = $("sonne-standort");
                knopf.disabled = true;
                fehlerZeigen("");
                navigator.geolocation.getCurrentPosition(
                    pos => {
                        knopf.disabled = false;
                        $("sonne-breite").value = pos.coords.latitude.toFixed(4);
                        $("sonne-laenge").value = pos.coords.longitude.toFixed(4);
                        rechnen();
                    },
                    () => {
                        knopf.disabled = false;
                        fehlerZeigen("Der Standort war nicht zu bekommen. Bitte im Browser erlauben oder die Zahlen eintippen.");
                    },
                    { timeout: 10000, maximumAge: 600000 });
            });

            // Code kopieren und als Datei speichern.
            for (const knopf of wurzel.querySelectorAll(".sonne-kopieren")) {
                knopf.addEventListener("click", async () => {
                    const text = $(knopf.dataset.ziel).textContent;
                    const ursprung = knopf.textContent;
                    try {
                        await navigator.clipboard.writeText(text);
                        knopf.textContent = "Kopiert ✓";
                    } catch {
                        knopf.textContent = "Kopieren ging nicht – bitte von Hand markieren";
                    }
                    setTimeout(() => { knopf.textContent = ursprung; }, 2500);
                });
            }
            for (const knopf of wurzel.querySelectorAll(".sonne-laden")) {
                knopf.addEventListener("click", () => {
                    const text = $(knopf.dataset.ziel).textContent;
                    speichern(new Blob([text], { type: "text/plain;charset=utf-8" }), knopf.dataset.name);
                });
            }

            // Ort aus der Adresse, sonst der zuletzt benutzte, sonst die Voreinstellung aus dem HTML.
            const adresse = new URLSearchParams(location.search);
            if (adresse.has("breite") && adresse.has("laenge")) {
                $("sonne-breite").value = adresse.get("breite");
                $("sonne-laenge").value = adresse.get("laenge");
            } else {
                try {
                    const gemerkt = JSON.parse(localStorage.getItem(SPEICHER) || "null");
                    if (gemerkt && isFinite(gemerkt.breite) && isFinite(gemerkt.laenge)) {
                        $("sonne-breite").value = gemerkt.breite;
                        $("sonne-laenge").value = gemerkt.laenge;
                    }
                } catch { /* unlesbarer Speicher: Voreinstellung behalten */ }
            }
            $("sonne-tag").value = adresse.get("tag") || heuteIso();
            rechnen();
        },

    };

    const f = werkzeuge[wurzel.dataset.tool];
    if (f) f();
})();
