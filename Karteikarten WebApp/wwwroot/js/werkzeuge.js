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

    };

    const f = werkzeuge[wurzel.dataset.tool];
    if (f) f();
})();
