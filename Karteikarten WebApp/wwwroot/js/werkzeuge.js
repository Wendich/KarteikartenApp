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
        notenschnitt() {
            const box = $("noten-zeilen");
            function zeile() {
                const d = document.createElement("div");
                d.className = "input-group mb-2";
                d.innerHTML = '<span class="input-group-text">Note</span><input class="form-control note" inputmode="decimal">' +
                    '<span class="input-group-text">Gewicht</span><input class="form-control gew" inputmode="decimal" value="1">';
                d.addEventListener("input", rechne);
                box.appendChild(d);
            }
            function rechne() {
                let s = 0, g = 0;
                box.querySelectorAll(".input-group").forEach(d => {
                    const n = parseFloat(d.querySelector(".note").value.replace(",", "."));
                    const w = parseFloat(d.querySelector(".gew").value.replace(",", "."));
                    if (isFinite(n) && isFinite(w) && w > 0) { s += n * w; g += w; }
                });
                $("noten-ergebnis").textContent = g ? fmt(s / g, 2) : "–";
            }
            for (let i = 0; i < 4; i++) zeile();
            $("noten-neu").addEventListener("click", zeile);
        },

        schulnoten() {
            const zeilen = $("sn-zeilen");
            const profil = $("sn-profil");
            const skala = $("sn-skala");
            const haupt = $("sn-haupt");
            const neben = $("sn-neben");
            const status = $("sn-speicherstatus");
            const formelBereich = $("sn-formel-bereich");
            const formel = $("sn-formel");
            const schluessel = "blueprinthub-schulnoten-profile";
            let aktiveSkala = skala.value;
            const standard = {
                grundschule: { skala: "noten", haupt: 1, neben: 1, formel: "gesamt" },
                hauptschule: { skala: "noten", haupt: 2, neben: 1, formel: "gesamt" },
                realschule: { skala: "noten", haupt: 2, neben: 1, formel: "gesamt" },
                gymnasium: { skala: "punkte", haupt: 2, neben: 1, formel: "gesamt" },
                fos: { skala: "punkte", haupt: 2, neben: 1, formel: "gesamt" },
                custom: { skala: "noten", haupt: 1, neben: 1, formel: "gesamt" },
            };
            let profile = { ...standard };
            let speicherVerfuegbar = true;

            function laden() {
                try {
                    const gespeichert = JSON.parse(localStorage.getItem(schluessel) || "{}");
                    profil.value = Object.prototype.hasOwnProperty.call(standard, gespeichert.aktiv)
                        ? gespeichert.aktiv
                        : "custom";
                    for (const [name, wert] of Object.entries(standard)) {
                        const kandidat = gespeichert[name];
                        if (kandidat && ["noten", "punkte"].includes(kandidat.skala)
                            && Number.isFinite(Number(kandidat.haupt)) && Number(kandidat.haupt) > 0
                            && Number.isFinite(Number(kandidat.neben)) && Number(kandidat.neben) > 0) {
                            profile[name] = {
                                skala: kandidat.skala,
                                haupt: Number(kandidat.haupt),
                                neben: Number(kandidat.neben),
                                formel: typeof kandidat.formel === "string" && kandidat.formel.trim()
                                    ? kandidat.formel.slice(0, 240)
                                    : wert.formel,
                            };
                        } else {
                            profile[name] = { ...wert };
                        }
                    }
                } catch {
                    speicherVerfuegbar = false;
                }
            }

            function speichern() {
                if (!speicherVerfuegbar) return;
                try {
                    profile[profil.value].formel = formel.value.trim() || "gesamt";
                    localStorage.setItem(schluessel, JSON.stringify({ ...profile, aktiv: profil.value }));
                    status.textContent = "Profileinstellungen werden nur in diesem Browser gespeichert.";
                } catch {
                    speicherVerfuegbar = false;
                    status.textContent = "Browserspeicher nicht verfügbar; Einstellungen gelten nur bis zum Schließen dieser Seite.";
                }
            }

            function notenEingetragen() {
                return [...zeilen.querySelectorAll(".sn-note")].some(input => input.value !== "");
            }

            function setzeSkala(neu, bestaetigen) {
                if (neu === aktiveSkala) return true;
                if (bestaetigen && notenEingetragen()
                    && !window.confirm("Die Notenskala ändert sich. Vorhandene Noten/Punkte werden gelöscht. Fortfahren?")) {
                    return false;
                }
                if (notenEingetragen()) {
                    zeilen.querySelectorAll(".sn-note").forEach(input => { input.value = ""; });
                }
                skala.value = neu;
                aktiveSkala = neu;
                aktualisiereNotenfelder();
                return true;
            }

            function aktualisiereNotenfelder() {
                const punkte = skala.value === "punkte";
                zeilen.querySelectorAll(".sn-note").forEach(input => {
                    input.min = punkte ? "0" : "1";
                    input.max = punkte ? "15" : "6";
                    input.step = "0.1";
                    input.placeholder = punkte ? "0–15" : "1–6";
                });
            }

            function zeile() {
                const tr = document.createElement("tr");
                tr.innerHTML = '<td><input class="form-control sn-fach" maxlength="60" placeholder="z. B. Mathematik"></td>' +
                    '<td><select class="form-select sn-art"><option value="haupt">Hauptfach</option><option value="neben">Nebenfach</option></select></td>' +
                    '<td><input class="form-control sn-note" type="number" step="0.1"></td>' +
                    '<td><input class="form-control sn-gewicht" type="number" min="0.01" step="0.1" value="1"></td>' +
                    '<td><button type="button" class="btn btn-sm btn-outline-danger sn-entfernen" aria-label="Zeile entfernen">×</button></td>';
                tr.addEventListener("input", rechne);
                tr.addEventListener("change", rechne);
                tr.querySelector(".sn-entfernen").addEventListener("click", () => { tr.remove(); rechne(); });
                zeilen.appendChild(tr);
                aktualisiereNotenfelder();
            }

            function ladeProfil(name) {
                const einstellungen = profile[name];
                haupt.value = einstellungen.haupt;
                neben.value = einstellungen.neben;
                formel.value = einstellungen.formel || "gesamt";
                formelBereich.classList.toggle("d-none", name !== "custom");
                if (!setzeSkala(einstellungen.skala, true)) {
                    einstellungen.skala = skala.value;
                }
                speichern();
                rechne();
            }

            function werteSpeichern() {
                const hauptWert = Number(haupt.value);
                const nebenWert = Number(neben.value);
                if (Number.isFinite(hauptWert) && hauptWert > 0) profile[profil.value].haupt = hauptWert;
                if (Number.isFinite(nebenWert) && nebenWert > 0) profile[profil.value].neben = nebenWert;
                profile[profil.value].skala = skala.value;
                profile[profil.value].formel = formel.value.trim() || "gesamt";
                speichern();
            }

            function berechneFormel(ausdruck, variablen) {
                ausdruck = ausdruck.trim();
                const tokens = [];
                const tokenizer = /\s*(?:(\d+(?:[.,]\d+)?)|([a-zA-Z_][a-zA-Z0-9_]*)|([()+*/-]))/gy;
                let position = 0;
                while (position < ausdruck.length) {
                    tokenizer.lastIndex = position;
                    const treffer = tokenizer.exec(ausdruck);
                    if (!treffer) throw new Error("Ungültiges Zeichen in der Formel an Position " + (position + 1) + ".");
                    position = tokenizer.lastIndex;
                    if (treffer[1]) tokens.push({ typ: "zahl", wert: Number(treffer[1].replace(",", ".")) });
                    else if (treffer[2]) tokens.push({ typ: "name", wert: treffer[2].toLocaleLowerCase("de-DE") });
                    else tokens.push({ typ: treffer[3], wert: treffer[3] });
                }

                let cursor = 0;
                function faktor() {
                    const token = tokens[cursor++];
                    if (!token) throw new Error("In der Formel fehlt ein Wert.");
                    if (token.typ === "+") return faktor();
                    if (token.typ === "-") return -faktor();
                    if (token.typ === "(") {
                        const wert = ausdruckWert();
                        if (tokens[cursor++]?.typ !== ")") throw new Error("Eine schließende Klammer fehlt.");
                        return wert;
                    }
                    if (token.typ === "zahl") return token.wert;
                    if (token.typ === "name") {
                        if (!Object.prototype.hasOwnProperty.call(variablen, token.wert))
                            throw new Error("Unbekannte Formelvariable: " + token.wert + ".");
                        return variablen[token.wert];
                    }
                    throw new Error("In der Formel wird eine Zahl, Variable oder Klammer erwartet.");
                }
                function produkt() {
                    let wert = faktor();
                    while (tokens[cursor]?.typ === "*" || tokens[cursor]?.typ === "/") {
                        const operator = tokens[cursor++].typ;
                        const rechts = faktor();
                        if (operator === "/" && rechts === 0) throw new Error("Division durch 0 ist nicht erlaubt.");
                        wert = operator === "*" ? wert * rechts : wert / rechts;
                    }
                    return wert;
                }
                function ausdruckWert() {
                    let wert = produkt();
                    while (tokens[cursor]?.typ === "+" || tokens[cursor]?.typ === "-") {
                        const operator = tokens[cursor++].typ;
                        const rechts = produkt();
                        wert = operator === "+" ? wert + rechts : wert - rechts;
                    }
                    return wert;
                }
                if (!tokens.length) throw new Error("Bitte eine Formel eingeben.");
                const ergebnis = ausdruckWert();
                if (cursor !== tokens.length) throw new Error("Unerwarteter Ausdruck am Ende der Formel.");
                if (!Number.isFinite(ergebnis)) throw new Error("Die Formel ergibt keinen gültigen Zahlenwert.");
                return ergebnis;
            }

            function rechne() {
                $("sn-ergebnis-label").textContent = profil.value === "custom" ? "Endnote nach Formel:" : "Gewichteter Schnitt:";
                const punkte = skala.value === "punkte";
                const min = punkte ? 0 : 1;
                const max = punkte ? 15 : 6;
                const hauptFaktor = Number(haupt.value);
                const nebenFaktor = Number(neben.value);
                const fachDaten = new Map();
                const fachVariablen = new Map();
                const belegteVariablen = new Map();
                let fehler = "";

                if (!Number.isFinite(hauptFaktor) || hauptFaktor <= 0
                    || !Number.isFinite(nebenFaktor) || nebenFaktor <= 0) {
                    fehler = "Haupt- und Nebenfach-Faktoren müssen größer als 0 sein.";
                }

                zeilen.querySelectorAll("tr").forEach(tr => {
                    const fach = tr.querySelector(".sn-fach").value.trim();
                    const art = tr.querySelector(".sn-art").value;
                    const notenFeld = tr.querySelector(".sn-note");
                    const gewichtFeld = tr.querySelector(".sn-gewicht");
                    if (!fach && !notenFeld.value) return;

                    const note = notenFeld.value === "" ? NaN : Number(notenFeld.value);
                    const gewicht = gewichtFeld.value === "" ? NaN : Number(gewichtFeld.value);
                    if (!fach || !Number.isFinite(note) || note < min || note > max) {
                        fehler ||= "Bitte für jede ausgefüllte Zeile Fach und eine gültige Note/Punktzahl eintragen.";
                        return;
                    }
                    if (!Number.isFinite(gewicht) || gewicht <= 0) {
                        fehler ||= "Das Gewicht jeder Einzelnote muss größer als 0 sein.";
                        return;
                    }
                    const id = fach.toLocaleLowerCase("de-DE") + "\u0000" + art;
                    const daten = fachDaten.get(id) || { fach, art, summe: 0, gewichte: 0 };
                    daten.summe += note * gewicht;
                    daten.gewichte += gewicht;
                    fachDaten.set(id, daten);
                });

                $("sn-fehler").textContent = fehler;
                const ergebnisBox = $("sn-fach-ergebnisse");
                leeren(ergebnisBox);
                if (fehler || fachDaten.size === 0) {
                    $("sn-ergebnis").textContent = "–";
                    return;
                }

                let summe = 0;
                let faktorsumme = 0;
                let hauptSumme = 0;
                let hauptAnzahl = 0;
                let nebenSumme = 0;
                let nebenAnzahl = 0;
                const tabelle = document.createElement("table");
                tabelle.className = "table table-sm";
                const kopf = tabelle.createTHead().insertRow();
                ["Fach", "Fachart", "Fachnote", "Fachfaktor", "Formelvariable"].forEach(text => {
                    const th = document.createElement("th");
                    th.textContent = text;
                    kopf.appendChild(th);
                });
                const tbody = tabelle.createTBody();
                fachDaten.forEach(daten => {
                    const fachnote = daten.summe / daten.gewichte;
                    const faktor = daten.art === "haupt" ? hauptFaktor : nebenFaktor;
                    summe += fachnote * faktor;
                    faktorsumme += faktor;
                    if (daten.art === "haupt") {
                        hauptSumme += fachnote;
                        hauptAnzahl++;
                    } else {
                        nebenSumme += fachnote;
                        nebenAnzahl++;
                    }
                    const fachVariable = daten.fach.normalize("NFD").replace(/[\u0300-\u036f]/g, "")
                        .toLocaleLowerCase("en").replace(/[^a-z0-9]+/g, "_").replace(/^_+|_+$/g, "") || "fach";
                    const bisherigesFach = belegteVariablen.get(fachVariable);
                    if (bisherigesFach && (bisherigesFach.fach !== daten.fach || bisherigesFach.art !== daten.art)) {
                        fehler = "Die Fachnamen „" + bisherigesFach.fach + "“ und „" + daten.fach
                            + "“ erzeugen dieselbe Formelvariable „" + fachVariable + "“. Bitte einen Namen ändern.";
                    }
                    belegteVariablen.set(fachVariable, daten);
                    fachVariablen.set(fachVariable, fachnote);
                    const tr = tbody.insertRow();
                    [daten.fach, daten.art === "haupt" ? "Hauptfach" : "Nebenfach", fmt(fachnote, 2), fmt(faktor, 2), fachVariable]
                        .forEach(text => { tr.insertCell().textContent = text; });
                });
                ergebnisBox.appendChild(tabelle);
                const formelVariablen = { gesamt: summe / faktorsumme, ...Object.fromEntries(fachVariablen) };
                if (hauptAnzahl) formelVariablen.hauptfach = hauptSumme / hauptAnzahl;
                if (nebenAnzahl) formelVariablen.nebenfach = nebenSumme / nebenAnzahl;
                const variablenText = [
                    "gesamt = standardmäßig nach Haupt-/Nebenfach-Faktoren gewichteter Schnitt",
                    hauptAnzahl ? "hauptfach = Mittelwert der Hauptfächer" : null,
                    nebenAnzahl ? "nebenfach = Mittelwert der Nebenfächer" : null,
                    ...[...fachVariablen.keys()].map(name => name + " = Fachnote"),
                ].filter(Boolean);
                $("sn-formel-variablen").textContent = "Verfügbare Variablen: " + variablenText.join("; ") + ".";

                if (fehler) {
                    $("sn-fehler").textContent = fehler;
                    $("sn-ergebnis").textContent = "–";
                    return;
                }

                let endnote;
                try {
                    endnote = profil.value === "custom"
                        ? berechneFormel(formel.value, formelVariablen)
                        : formelVariablen.gesamt;
                } catch (e) {
                    $("sn-fehler").textContent = e.message;
                    $("sn-ergebnis").textContent = "–";
                    return;
                }
                $("sn-fehler").textContent = "";
                $("sn-ergebnis").textContent = fmt(endnote, 2) + (punkte ? " Punkte" : " (1 = beste Note)");
            }

            laden();
            zeilen.addEventListener("input", rechne);
            profil.addEventListener("change", () => ladeProfil(profil.value));
            formel.addEventListener("input", () => { werteSpeichern(); rechne(); });
            skala.addEventListener("change", () => {
                if (!setzeSkala(skala.value, true)) skala.value = aktiveSkala;
                werteSpeichern();
                rechne();
            });
            [haupt, neben].forEach(input => {
                input.addEventListener("input", () => { werteSpeichern(); rechne(); });
            });
            $("sn-neu").addEventListener("click", () => { zeile(); rechne(); });
            $("sn-reset").addEventListener("click", () => {
                leeren(zeilen);
                for (let i = 0; i < 4; i++) zeile();
                rechne();
            });

            ladeProfil(profil.value);
            for (let i = 0; i < 4; i++) zeile();
            if (!speicherVerfuegbar) status.textContent = "Browserspeicher nicht verfügbar; Profileinstellungen gelten nur bis zum Schließen dieser Seite.";
            rechne();
        },

        pomodoro() {
            let phase = "lern", rest = 0, timer = null, runden = 0;
            const dauer = () => (phase === "lern" ? parseInt($("pomo-lern").value) || 25 : parseInt($("pomo-pause").value) || 5) * 60;
            const anzeige = () => {
                $("pomo-zeit").textContent = String(Math.floor(rest / 60)).padStart(2, "0") + ":" + String(rest % 60).padStart(2, "0");
                $("pomo-modus").textContent = phase === "lern" ? "Lernen" : "Pause";
                document.title = $("pomo-zeit").textContent + " – " + $("pomo-modus").textContent;
            };
            function ton() {
                try {
                    const c = new (window.AudioContext || window.webkitAudioContext)();
                    const o = c.createOscillator();
                    o.connect(c.destination);
                    o.frequency.value = 880;
                    o.start();
                    o.stop(c.currentTime + 0.5);
                } catch { }
            }
            function tick() {
                if (--rest <= 0) {
                    ton();
                    if (phase === "lern") { runden++; $("pomo-runden").textContent = runden; }
                    phase = phase === "lern" ? "pause" : "lern";
                    rest = dauer();
                }
                anzeige();
            }
            function stopp() { clearInterval(timer); timer = null; $("pomo-start").textContent = "Start"; }
            $("pomo-start").addEventListener("click", () => {
                if (timer) return stopp();
                if (!rest) rest = dauer();
                timer = setInterval(tick, 1000);
                $("pomo-start").textContent = "Pause";
            });
            $("pomo-reset").addEventListener("click", () => { stopp(); phase = "lern"; rest = dauer(); anzeige(); });
            ["pomo-lern", "pomo-pause"].forEach(id => $(id).addEventListener("change", () => { if (!timer) { rest = dauer(); anzeige(); } }));
            rest = dauer(); anzeige();
        },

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
                    ctx.font = "600 " + schrift + "px system-ui, sans-serif";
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

        rechnen() {
            const a = () => {
                $("p-wert").textContent = fmt(zahl("p-a") / 100 * zahl("p-b"));
                $("p-satz").textContent = zahl("p-d") ? fmt(zahl("p-c") / zahl("p-d") * 100) + " %" : "–";
                const A = zahl("d-a"), B = zahl("d-b"), C = zahl("d-c");
                $("d-x").textContent = A ? fmt($("d-anti").checked ? A * B / C : B / A * C) : "–";
            };
            wurzel.addEventListener("input", a);
            wurzel.addEventListener("change", a);
        },

        einheiten() {
            const T = {
                "Länge": { Millimeter: 0.001, Zentimeter: 0.01, Meter: 1, Kilometer: 1000, Zoll: 0.0254, Fuß: 0.3048, Meile: 1609.344 },
                "Gewicht": { Gramm: 1, Kilogramm: 1000, Tonne: 1e6, Unze: 28.349523125, Pfund: 453.59237 },
                "Volumen": { Milliliter: 0.001, Liter: 1, "Kubikmeter": 1000, Gallone_US: 3.785411784 },
                "Datenmenge": { Bit: 0.125, Byte: 1, KB: 1000, MB: 1e6, GB: 1e9, TB: 1e12, KiB: 1024, MiB: 1048576, GiB: 1073741824 },
                "Temperatur": { "°C": 1, "°F": 1, "K": 1 },
            };
            const fuell = (sel, liste) => { leeren(sel); liste.forEach(k => sel.add(new Option(k.replace("_", " "), k))); };
            fuell($("e-art"), Object.keys(T));
            function art() {
                const k = Object.keys(T[$("e-art").value]);
                fuell($("e-von"), k); fuell($("e-nach"), k);
                $("e-nach").selectedIndex = Math.min(1, k.length - 1);
                rechne();
            }
            function rechne() {
                const w = zahl("e-wert"), von = $("e-von").value, nach = $("e-nach").value;
                let r;
                if ($("e-art").value === "Temperatur") {
                    const c = von === "°F" ? (w - 32) * 5 / 9 : von === "K" ? w - 273.15 : w;
                    r = nach === "°F" ? c * 9 / 5 + 32 : nach === "K" ? c + 273.15 : c;
                } else {
                    const t = T[$("e-art").value];
                    r = w * t[von] / t[nach];
                }
                $("e-ergebnis").textContent = fmt(r, 8) + " " + nach.replace("_", " ");
            }
            $("e-art").addEventListener("change", art);
            ["e-wert", "e-von", "e-nach"].forEach(id => $(id).addEventListener("input", rechne));
            art();
        },

        zaehler() {
            $("z-text").addEventListener("input", () => {
                const t = $("z-text").value;
                const w = (t.match(/\S+/g) || []).length;
                $("z-zeichen").textContent = t.length;
                $("z-ohne").textContent = t.replace(/\s/g, "").length;
                $("z-woerter").textContent = w;
                $("z-saetze").textContent = (t.match(/[^.!?]+[.!?]+|[^.!?]+$/g) || []).filter(s => s.trim()).length;
                const min = w / 200;
                $("z-lesezeit").textContent = min < 1 ? "< 1 Min" : Math.round(min) + " Min";
            });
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

        bildkonverter() {
            $("b-los").addEventListener("click", async () => {
                const f = $("b-datei").files[0];
                if (!f) { $("b-status").textContent = "Bitte ein Bild wählen."; return; }
                try {
                    const bmp = await createImageBitmap(f);
                    const c = document.createElement("canvas");
                    c.width = bmp.width; c.height = bmp.height;
                    const ctx = c.getContext("2d");
                    const typ = $("b-format").value;
                    if (typ === "image/jpeg") { ctx.fillStyle = "#fff"; ctx.fillRect(0, 0, c.width, c.height); }
                    ctx.drawImage(bmp, 0, 0);
                    c.toBlob(b => {
                        if (!b || b.type !== typ) { $("b-status").textContent = "Dieses Format wird vom Browser nicht unterstützt."; return; }
                        const ext = typ.split("/")[1].replace("jpeg", "jpg");
                        speichern(b, f.name.replace(/\.[^.]+$/, "") + "." + ext);
                        $("b-status").textContent = "Fertig: " + Math.round(b.size / 1024) + " KB";
                    }, typ, parseFloat($("b-qualitaet").value));
                } catch { $("b-status").textContent = "Das Bild konnte nicht gelesen werden."; }
            });
        },

        pdf() {
            const status = t => $("pdf-status").textContent = t;
            const lesen = f => f.arrayBuffer();
            $("pdf-merge").addEventListener("click", async () => {
                const dateien = [...$("pdf-merge-dateien").files];
                if (dateien.length < 2) return status("Bitte mindestens zwei PDFs wählen.");
                try {
                    const ziel = await PDFLib.PDFDocument.create();
                    for (const f of dateien) {
                        const q = await PDFLib.PDFDocument.load(await lesen(f));
                        (await ziel.copyPages(q, q.getPageIndices())).forEach(s => ziel.addPage(s));
                    }
                    speichern(new Blob([await ziel.save()], { type: "application/pdf" }), "zusammengefuegt.pdf");
                    status("Fertig.");
                } catch { status("Mindestens eine Datei ist kein lesbares PDF (verschlüsselt?)."); }
            });
            $("pdf-split").addEventListener("click", async () => {
                const f = $("pdf-split-datei").files[0];
                if (!f) return status("Bitte ein PDF wählen.");
                try {
                    const q = await PDFLib.PDFDocument.load(await lesen(f));
                    const max = q.getPageCount(), idx = [];
                    for (const teil of $("pdf-split-seiten").value.split(",")) {
                        const m = teil.trim().match(/^(\d+)(?:\s*-\s*(\d+))?$/);
                        if (!m) return status("Ungültige Seitenangabe: " + teil.trim());
                        const von = +m[1], bis = +(m[2] || m[1]);
                        if (von < 1 || bis > max || von > bis) return status("Seiten müssen zwischen 1 und " + max + " liegen.");
                        for (let i = von; i <= bis; i++) idx.push(i - 1);
                    }
                    if (!idx.length) return status("Bitte Seiten angeben.");
                    const ziel = await PDFLib.PDFDocument.create();
                    (await ziel.copyPages(q, idx)).forEach(s => ziel.addPage(s));
                    speichern(new Blob([await ziel.save()], { type: "application/pdf" }), "auszug.pdf");
                    status("Fertig.");
                } catch { status("Die Datei ist kein lesbares PDF (verschlüsselt?)."); }
            });
        },

        subnetz() {
            const v4 = s => { const p = s.split("."); if (p.length !== 4 || p.some(x => !/^\d{1,3}$/.test(x) || +x > 255)) return null; return p.reduce((a, x) => a * 256n + BigInt(x), 0n); };
            const v4s = n => [24n, 16n, 8n, 0n].map(s => String((n >> s) & 255n)).join(".");
            function v6(s) {
                if ((s.match(/::/g) || []).length > 1 || !/^[0-9a-f:]+$/i.test(s)) return null;
                const [k, l] = s.split("::");
                const a = k ? k.split(":") : [], b = l !== undefined && l ? l.split(":") : [];
                if (l === undefined && a.length !== 8) return null;
                if (l !== undefined && a.length + b.length > 7) return null;
                const teile = l === undefined ? a : [...a, ...Array(8 - a.length - b.length).fill("0"), ...b];
                if (teile.some(x => !/^[0-9a-f]{1,4}$/i.test(x))) return null;
                return teile.reduce((n, x) => n * 65536n + BigInt("0x" + x), 0n);
            }
            const v6s = n => {
                const t = [...Array(8)].map((_, i) => ((n >> BigInt(16 * (7 - i))) & 0xffffn).toString(16));
                let best = [-1, 0], cur = [-1, 0];
                t.forEach((x, i) => { if (x === "0") { if (cur[0] < 0) cur = [i, 1]; else cur[1]++; if (cur[1] > best[1]) best = [...cur]; } else cur = [-1, 0]; });
                if (best[1] < 2) return t.join(":");
                return t.slice(0, best[0]).join(":") + "::" + t.slice(best[0] + best[1]).join(":");
            };
            const bin = (n, bits) => n.toString(2).padStart(bits, "0").replace(/(.{8})(?!$)/g, "$1.");
            $("s-los").addEventListener("click", () => {
                const tb = $("s-tabelle").tBodies[0];
                leeren(tb); $("s-fehler").textContent = "";
                const m = $("s-eingabe").value.trim().match(/^([^/\s]+)(?:\/(\d{1,3}))?$/);
                if (!m) { $("s-fehler").textContent = "Format: Adresse/Präfix"; return; }
                const ist6 = m[1].includes(":");
                const bits = ist6 ? 128 : 32, B = BigInt(bits);
                const adr = ist6 ? v6(m[1]) : v4(m[1]);
                const pre = m[2] === undefined ? bits : +m[2];
                if (adr === null || pre > bits) { $("s-fehler").textContent = "Ungültige Adresse oder ungültiger Präfix."; return; }
                const host = B - BigInt(pre), voll = (1n << B) - 1n;
                const maske = (voll << host) & voll;
                const netz = adr & maske, bc = netz | (voll ^ maske);
                const s = n => ist6 ? v6s(n) : v4s(n);
                const anz = 1n << host;
                const zeilen = [["Adresse", s(adr)], ["Präfix", "/" + pre]];
                if (!ist6) zeilen.push(["Subnetzmaske", s(maske)], ["Wildcard", s(voll ^ maske)]);
                zeilen.push(["Netzadresse", s(netz)]);
                if (!ist6) zeilen.push(["Broadcast", s(bc)]);
                else zeilen.push(["Letzte Adresse", s(bc)]);
                if (!ist6) {
                    const nutz = pre >= 31 ? anz : anz - 2n;
                    zeilen.push(["Erster Host", s(pre >= 31 ? netz : netz + 1n)], ["Letzter Host", s(pre >= 31 ? bc : bc - 1n)], ["Nutzbare Hosts", String(nutz)]);
                    zeilen.push(["Adresse (binär)", bin(adr, 32)], ["Maske (binär)", bin(maske, 32)]);
                } else zeilen.push(["Adressen im Netz", String(anz)]);
                zeilen.forEach(([k, v]) => {
                    const tr = tb.insertRow();
                    tr.insertCell().textContent = k;
                    const td = tr.insertCell(); td.textContent = v; td.style.fontFamily = "monospace";
                });
            });
        },

        zahlensysteme() {
            const felder = { "n-dez": 10, "n-bin": 2, "n-okt": 8, "n-hex": 16 };
            const ziffern = { 10: /^\d+$/, 2: /^[01]+$/, 8: /^[0-7]+$/, 16: /^[0-9a-f]+$/i };
            const parse = (s, b) => [...s].reduce((n, c) => n * BigInt(b) + BigInt(parseInt(c, 16)), 0n);
            Object.entries(felder).forEach(([id, basis]) => $(id).addEventListener("input", () => {
                $("n-fehler").textContent = "";
                const t = $(id).value.trim().replace(/\s/g, "");
                if (!t) { Object.keys(felder).forEach(k => { if (k !== id) $(k).value = ""; }); return; }
                if (!ziffern[basis].test(t)) { $("n-fehler").textContent = "Ungültige Ziffern für diese Basis."; return; }
                const n = parse(t, basis);
                Object.entries(felder).forEach(([k, b]) => { if (k !== id) $(k).value = n.toString(b).toUpperCase(); });
            }));
        },

        base64() {
            const bytes = s => new TextEncoder().encode(s);
            $("x-kodieren").addEventListener("click", () => {
                $("x-fehler").textContent = "";
                $("x-ausgabe").value = btoa(String.fromCharCode(...bytes($("x-eingabe").value)));
            });
            $("x-dekodieren").addEventListener("click", () => {
                $("x-fehler").textContent = "";
                try {
                    const b = atob($("x-eingabe").value.trim().replace(/-/g, "+").replace(/_/g, "/"));
                    $("x-ausgabe").value = new TextDecoder("utf-8", { fatal: true }).decode(Uint8Array.from(b, c => c.charCodeAt(0)));
                } catch { $("x-fehler").textContent = "Kein gültiges Base64 (oder kein UTF-8-Text)."; }
            });
        },

        json() {
            const los = abstand => {
                try {
                    $("j-ausgabe").value = JSON.stringify(JSON.parse($("j-eingabe").value), null, abstand);
                    $("j-status").textContent = "✅ Gültiges JSON";
                    $("j-status").className = "mb-2 text-success";
                } catch (e) {
                    $("j-ausgabe").value = "";
                    $("j-status").textContent = "❌ " + e.message;
                    $("j-status").className = "mb-2 text-danger";
                }
            };
            $("j-format").addEventListener("click", () => los(2));
            $("j-mini").addEventListener("click", () => los(0));
        },

        hash() {
            const algos = ["SHA-1", "SHA-256", "SHA-384", "SHA-512"];
            async function rechne() {
                const daten = new TextEncoder().encode($("h-eingabe").value);
                leeren($("h-ausgabe"));
                for (const a of algos) {
                    const h = [...new Uint8Array(await crypto.subtle.digest(a, daten))].map(b => b.toString(16).padStart(2, "0")).join("");
                    const d = document.createElement("div");
                    d.className = "mb-2";
                    const l = document.createElement("div"); l.className = "small text-muted"; l.textContent = a;
                    const c = document.createElement("code"); c.style.wordBreak = "break-all"; c.textContent = h;
                    d.append(l, c);
                    $("h-ausgabe").appendChild(d);
                }
            }
            if (!window.crypto || !crypto.subtle) { $("h-ausgabe").textContent = "Dafür ist eine sichere Verbindung (HTTPS) nötig."; return; }
            $("h-eingabe").addEventListener("input", rechne);
            rechne();
        },

        passwort() {
            const GRUPPEN = [
                ["pw-gross", "ABCDEFGHIJKLMNOPQRSTUVWXYZ"],
                ["pw-klein", "abcdefghijklmnopqrstuvwxyz"],
                ["pw-ziffern", "0123456789"],
                ["pw-sonder", "!#$%&()*+,-./:;<=>?@[]^_{|}~"]
            ];
            const VERWECHSELBAR = /[0Ol1I]/g;

            // Gleichverteilte Ganzzahl in [0, n) ohne Modulo-Verzerrung (wie in gluecksrad()).
            function zufall(n) {
                const grenze = 4294967296 - (4294967296 % n), wert = new Uint32Array(1);
                do crypto.getRandomValues(wert); while (wert[0] >= grenze);
                return wert[0] % n;
            }

            function laenge() {
                const n = parseInt($("pw-laenge").value, 10);
                return isFinite(n) ? Math.min(64, Math.max(8, n)) : 16;
            }

            // Gewählte Gruppen, bei Bedarf ohne verwechselbare Zeichen.
            function gruppen() {
                const eindeutig = $("pw-eindeutig").checked;
                return GRUPPEN.filter(([id]) => $(id).checked)
                    .map(([, zeichen]) => eindeutig ? zeichen.replace(VERWECHSELBAR, "") : zeichen);
            }

            function erzeugen() {
                const n = laenge(), g = gruppen();
                $("pw-laenge").value = n;
                $("pw-regler").value = n;
                $("pw-meldung").textContent = "";
                if (!g.length) {
                    $("pw-ausgabe").value = "";
                    $("pw-staerke").textContent = "";
                    $("pw-hinweis").textContent = "Bitte mindestens eine Zeichengruppe wählen.";
                    $("pw-kopieren").disabled = true;
                    return;
                }
                $("pw-hinweis").textContent = "";
                $("pw-kopieren").disabled = false;
                const vorrat = g.join("");
                // Aus jeder gewählten Gruppe ein Zeichen, der Rest aus dem ganzen Vorrat, dann mischen (Fisher-Yates).
                const zeichen = g.map(z => z[zufall(z.length)]);
                while (zeichen.length < n) zeichen.push(vorrat[zufall(vorrat.length)]);
                for (let i = zeichen.length - 1; i > 0; i--) {
                    const j = zufall(i + 1);
                    [zeichen[i], zeichen[j]] = [zeichen[j], zeichen[i]];
                }
                $("pw-ausgabe").value = zeichen.join("");
                const bit = Math.round(n * Math.log2(vorrat.length));
                const urteil = bit < 60 ? "schwach" : bit < 80 ? "mittel" : bit < 100 ? "stark" : "sehr stark";
                $("pw-staerke").textContent = `Stärke: ${bit} Bit (${n} Zeichen aus ${vorrat.length} möglichen) – ${urteil}`;
            }

            async function kopieren() {
                const feld = $("pw-ausgabe");
                if (!feld.value) return;
                try {
                    await navigator.clipboard.writeText(feld.value);
                    $("pw-meldung").textContent = "Kopiert";
                } catch {
                    feld.select();
                    $("pw-meldung").textContent = "Bitte markiertes Passwort mit Strg+C kopieren.";
                }
            }

            $("pw-laenge").addEventListener("change", erzeugen);
            $("pw-regler").addEventListener("input", () => { $("pw-laenge").value = $("pw-regler").value; erzeugen(); });
            ["pw-gross", "pw-klein", "pw-ziffern", "pw-sonder", "pw-eindeutig"].forEach(id => $(id).addEventListener("change", erzeugen));
            $("pw-neu").addEventListener("click", erzeugen);
            $("pw-kopieren").addEventListener("click", kopieren);
            erzeugen();
        },

        regex() {
            function lauf() {
                $("r-fehler").textContent = "";
                const out = $("r-treffer"); leeren(out);
                if (!$("r-muster").value) return;
                let re;
                try { re = new RegExp($("r-muster").value, $("r-flags").value.replace(/[^dgimsuy]/g, "")); }
                catch (e) { $("r-fehler").textContent = e.message; return; }
                const text = $("r-text").value;
                const treffer = re.global ? [...text.matchAll(re)] : [text.match(re)].filter(Boolean);
                const k = document.createElement("div");
                k.className = "mb-2"; k.textContent = treffer.length + " Treffer";
                out.appendChild(k);
                treffer.slice(0, 200).forEach(m => {
                    const d = document.createElement("div");
                    const c = document.createElement("code"); c.textContent = m[0];
                    d.append("Position " + m.index + ": ", c);
                    if (m.length > 1) d.append("  Gruppen: " + m.slice(1).map(g => g === undefined ? "–" : g).join(" | "));
                    out.appendChild(d);
                });
            }
            ["r-muster", "r-flags", "r-text"].forEach(id => $(id).addEventListener("input", lauf));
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

        datum() {
            const tag = 86400000;
            const heute = new Date(); heute.setHours(0, 0, 0, 0);
            const iso = d => d.getFullYear() + "-" + String(d.getMonth() + 1).padStart(2, "0") + "-" + String(d.getDate()).padStart(2, "0");
            const lesen = id => { const v = $(id).value; if (!v) return null; const [j, m, t] = v.split("-").map(Number); return new Date(j, m - 1, t); };
            const deutsch = d => d.toLocaleDateString("de-DE", { weekday: "long", day: "numeric", month: "long", year: "numeric" });
            const werktage = (a, b) => { let n = 0; const d = new Date(a); while (d < b) { d.setDate(d.getDate() + 1); const w = d.getDay(); if (w !== 0 && w !== 6) n++; } return n; };
            $("dt-von").value = iso(heute);
            const pruefung = new Date(heute); pruefung.setDate(pruefung.getDate() + 30);
            $("dt-bis").value = iso(pruefung);
            $("dt-start").value = iso(heute);
            function zeitraum() {
                const a = lesen("dt-von"), b = lesen("dt-bis");
                if (!a || !b) { $("dt-tage").textContent = "–"; $("dt-details").textContent = ""; return; }
                // Math.round gleicht Sommer-/Winterzeit aus.
                const tage = Math.round((b - a) / tag);
                const betrag = Math.abs(tage);
                $("dt-tage").textContent = (tage < 0 ? "vor " : tage === 0 ? "" : "noch ") + betrag + (betrag === 1 ? " Tag" : " Tage");
                const [x, y] = tage < 0 ? [b, a] : [a, b];
                $("dt-details").textContent = Math.floor(betrag / 7) + " Wochen und " + (betrag % 7) + " Tage · " +
                    werktage(x, y) + " Werktage (Mo–Fr) · Ziel: " + deutsch(b);
            }
            function verschieben() {
                const a = lesen("dt-start"), n = parseInt($("dt-plus").value, 10);
                if (!a || !isFinite(n) || Math.abs(n) > 100000) { $("dt-ergebnis").textContent = "–"; return; }
                const d = new Date(a);
                if ($("dt-werktage").checked) {
                    let rest = Math.abs(n); const schritt = n < 0 ? -1 : 1;
                    while (rest > 0) { d.setDate(d.getDate() + schritt); if (d.getDay() !== 0 && d.getDay() !== 6) rest--; }
                } else d.setDate(d.getDate() + n);
                $("dt-ergebnis").textContent = deutsch(d);
            }
            ["dt-von", "dt-bis"].forEach(id => $(id).addEventListener("input", zeitraum));
            ["dt-start", "dt-plus", "dt-werktage"].forEach(id => $(id).addEventListener("input", verschieben));
            zeitraum(); verschieben();
        },

        stoppuhr() {
            const zwei = n => String(n).padStart(2, "0");
            const format = ms => { const s = Math.floor(ms / 1000); const h = Math.floor(s / 3600);
                return (h ? h + ":" : "") + zwei(Math.floor(s / 60) % 60) + ":" + zwei(s % 60) + "," + zwei(Math.floor(ms / 10) % 100); };
            // Stoppuhr: Zeit aus Date.now() statt gezählter Ticks, damit sie im Hintergrund-Tab nicht nachgeht.
            let start = 0, bisher = 0, uhr = null, letzteRunde = 0;
            const anzeigen = () => { $("su-anzeige").textContent = format(bisher + (uhr ? Date.now() - start : 0)); };
            $("su-start").addEventListener("click", () => {
                if (uhr) { bisher += Date.now() - start; clearInterval(uhr); uhr = null; $("su-start").textContent = "Weiter"; $("su-runde").disabled = true; anzeigen(); return; }
                start = Date.now(); uhr = setInterval(anzeigen, 31); $("su-start").textContent = "Stopp"; $("su-runde").disabled = false;
            });
            $("su-runde").addEventListener("click", () => {
                const jetzt = bisher + Date.now() - start;
                const li = document.createElement("li");
                li.textContent = format(jetzt - letzteRunde) + " (gesamt " + format(jetzt) + ")";
                $("su-runden").appendChild(li); letzteRunde = jetzt;
            });
            $("su-reset").addEventListener("click", () => {
                clearInterval(uhr); uhr = null; bisher = 0; letzteRunde = 0; leeren($("su-runden"));
                $("su-start").textContent = "Start"; $("su-runde").disabled = true; anzeigen();
            });

            let ende = 0, rest = 0, timer = null;
            const tiFormat = ms => { const s = Math.ceil(ms / 1000); return zwei(Math.floor(s / 60)) + ":" + zwei(s % 60); };
            const eingabe = () => (Math.max(0, parseInt($("ti-min").value, 10) || 0) * 60 + Math.min(59, Math.max(0, parseInt($("ti-sek").value, 10) || 0))) * 1000;
            const signal = () => {
                try {
                    const c = new (window.AudioContext || window.webkitAudioContext)();
                    [0, 0.35, 0.7].forEach(t => { const o = c.createOscillator(); const g = c.createGain(); o.frequency.value = 880;
                        o.connect(g); g.connect(c.destination); g.gain.setValueAtTime(0.25, c.currentTime + t);
                        o.start(c.currentTime + t); o.stop(c.currentTime + t + 0.2); });
                } catch (e) { /* kein Ton möglich */ }
            };
            const tick = () => {
                rest = Math.max(0, ende - Date.now());
                $("ti-anzeige").textContent = tiFormat(rest);
                document.title = rest > 0 ? "⏳ " + tiFormat(rest) + " – Timer" : "⏰ Zeit ist um!";
                if (rest === 0) { clearInterval(timer); timer = null; $("ti-start").textContent = "Start"; $("ti-anzeige").textContent = "Zeit ist um!"; signal(); }
            };
            ["ti-min", "ti-sek"].forEach(id => $(id).addEventListener("input", () => { if (!timer) { rest = 0; $("ti-anzeige").textContent = tiFormat(eingabe()); } }));
            $("ti-start").addEventListener("click", () => {
                if (timer) { clearInterval(timer); timer = null; rest = Math.max(0, ende - Date.now()); $("ti-start").textContent = "Weiter"; return; }
                const dauer = rest > 0 ? rest : eingabe();
                if (dauer <= 0) return;
                ende = Date.now() + dauer; timer = setInterval(tick, 200); tick(); $("ti-start").textContent = "Pause";
            });
            $("ti-reset").addEventListener("click", () => {
                clearInterval(timer); timer = null; rest = 0; $("ti-start").textContent = "Start";
                $("ti-anzeige").textContent = tiFormat(eingabe()); document.title = "Stoppuhr & Timer";
            });
        },

        textvergleich() {
            const MAX = 3000;
            function vergleichen() {
                const roh = id => $(id).value.replace(/\r/g, "").split("\n");
                let a = roh("tv-a"), b = roh("tv-b");
                const aus = $("tv-ergebnis"); leeren(aus);
                if (a.length > MAX || b.length > MAX) { $("tv-zusammenfassung").textContent = "Höchstens " + MAX + " Zeilen je Text."; return; }
                const schluessel = $("tv-gross").checked ? z => z.trim().toLowerCase() : z => z;
                const ka = a.map(schluessel), kb = b.map(schluessel);
                // Längste gemeinsame Teilfolge (LCS) über die Zeilen.
                const n = a.length, m = b.length, t = Array.from({ length: n + 1 }, () => new Uint16Array(m + 1));
                for (let i = n - 1; i >= 0; i--) for (let j = m - 1; j >= 0; j--)
                    t[i][j] = ka[i] === kb[j] ? t[i + 1][j + 1] + 1 : Math.max(t[i + 1][j], t[i][j + 1]);
                let i = 0, j = 0, plus = 0, minus = 0;
                const zeile = (text, art) => {
                    const span = document.createElement("span");
                    span.textContent = (art === "+" ? "+ " : art === "-" ? "− " : "  ") + text + "\n";
                    if (art === "+") span.style.background = "rgba(25,135,84,.2)";
                    if (art === "-") span.style.background = "rgba(220,53,69,.2)";
                    aus.appendChild(span);
                };
                while (i < n || j < m) {
                    if (i < n && j < m && ka[i] === kb[j]) { zeile(b[j], " "); i++; j++; }
                    else if (j < m && (i >= n || t[i][j + 1] >= t[i + 1][j])) { zeile(b[j], "+"); j++; plus++; }
                    else { zeile(a[i], "-"); i++; minus++; }
                }
                $("tv-zusammenfassung").textContent = plus + minus === 0 ? "✓ Die Texte sind gleich."
                    : "🟩 " + plus + " Zeilen hinzugefügt · 🟥 " + minus + " Zeilen entfernt";
            }
            ["tv-a", "tv-b", "tv-gross"].forEach(id => $(id).addEventListener("input", vergleichen));
            vergleichen();
        },

        gruppen() {
            let letzte = [];
            const zufall = n => { const x = new Uint32Array(1); crypto.getRandomValues(x); return x[0] % n; };
            $("gr-los").addEventListener("click", () => {
                const namen = $("gr-namen").value.split("\n").map(z => z.trim()).filter(Boolean);
                const box = $("gr-ergebnis"); leeren(box);
                const zahl = Math.max(1, parseInt($("gr-zahl").value, 10) || 1);
                if (namen.length === 0) return;
                for (let i = namen.length - 1; i > 0; i--) { const k = zufall(i + 1); [namen[i], namen[k]] = [namen[k], namen[i]]; }
                const anzahl = document.getElementById("gr-art-groesse").checked
                    ? Math.max(1, Math.ceil(namen.length / zahl)) : Math.min(zahl, namen.length);
                letzte = Array.from({ length: anzahl }, () => []);
                // Reihum verteilen: Gruppen unterscheiden sich höchstens um eine Person.
                namen.forEach((name, k) => letzte[k % anzahl].push(name));
                letzte.forEach((gruppe, k) => {
                    const spalte = document.createElement("div"); spalte.className = "col-sm-6";
                    const karte = document.createElement("div"); karte.className = "card card-body gruppe-ergebnis";
                    const titel = document.createElement("div"); titel.className = "fw-bold mb-1";
                    titel.textContent = "Gruppe " + (k + 1) + " (" + gruppe.length + ")";
                    const liste = document.createElement("ul"); liste.className = "mb-0";
                    gruppe.forEach(n => { const li = document.createElement("li"); li.textContent = n; liste.appendChild(li); });
                    karte.append(titel, liste); spalte.appendChild(karte); box.appendChild(spalte);
                });
                $("gr-kopieren").disabled = false;
            });
            $("gr-kopieren").addEventListener("click", () => {
                const text = letzte.map((g, k) => "Gruppe " + (k + 1) + ": " + g.join(", ")).join("\n");
                navigator.clipboard?.writeText(text).then(() => { $("gr-kopieren").textContent = "✓ Kopiert"; });
            });
        },
    };

    const f = werkzeuge[wurzel.dataset.tool];
    if (f) f();
})();
