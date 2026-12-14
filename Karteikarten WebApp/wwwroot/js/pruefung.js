(function () {
    const daten = document.getElementById("pruefung-daten");
    if (!daten) return;
    const alle = JSON.parse(daten.textContent);
    const $ = id => document.getElementById(id);
    let karten, index, richtig, fehler, umgekehrt, bewertet, notengrenzen;

    const norm = s => s.toLowerCase().normalize("NFKD").replace(/[\u0300-\u036f]/g, "")
        .replace(/[^\p{L}\p{N}]+/gu, " ").trim();

    // Tippfehler-Erkennung: Levenshtein-Abstand = wie viele einzelne Buchstaben man ändern,
    // einfügen oder löschen müsste, damit aus der Eingabe die Lösung wird. "Huas"/"Haus" = 2
    // (zwei Buchstaben vertauscht), "Hasu"/"Haus" = 2, "Hau"/"Haus" = 1.
    // Gerechnet wird nur mit zwei Zeilen statt der ganzen Tabelle – das reicht und bleibt kurz.
    // Die Schleife bricht ab, sobald der Abstand die erlaubte Grenze ohnehin überschreitet.
    function abstand(a, b, grenze) {
        if (a === b) return 0;
        if (Math.abs(a.length - b.length) > grenze) return grenze + 1;
        let vorige = Array.from({ length: b.length + 1 }, (_, i) => i);
        for (let i = 1; i <= a.length; i++) {
            const zeile = [i];
            let kleinstes = i;
            for (let j = 1; j <= b.length; j++) {
                const kosten = a[i - 1] === b[j - 1] ? 0 : 1;
                zeile[j] = Math.min(zeile[j - 1] + 1, vorige[j] + 1, vorige[j - 1] + kosten);
                if (zeile[j] < kleinstes) kleinstes = zeile[j];
            }
            if (kleinstes > grenze) return grenze + 1;
            vorige = zeile;
        }
        return vorige[b.length];
    }

    // Wie viele Tippfehler darf eine Antwort dieser Länge haben? Bewusst streng: Bei kurzen
    // Wörtern ist ein einziger Buchstabe oft schon ein anderes Wort (Haus/Maus), deshalb gibt
    // es Nachsicht erst ab fünf Zeichen und zwei Fehler erst bei langen Antworten.
    const erlaubteFehler = laenge => laenge >= 12 ? 2 : laenge >= 5 ? 1 : 0;
    const zeige = id => ["pruefung-start", "pruefung-frage", "pruefung-ende"]
        .forEach(x => $(x).classList.toggle("d-none", x !== id));

    function grenzenLesen() {
        const felder = [1, 2, 3, 4, 5].map(n => $("p-note-" + n));
        const werte = felder.map(f => f.value === "" ? NaN : Number(f.value));
        const fehler = $("p-noten-fehler");
        if (werte.some(w => !Number.isInteger(w) || w < 0 || w > 100)) {
            fehler.textContent = "Bitte für jede Note eine ganze Zahl zwischen 0 und 100 eingeben.";
            return null;
        }
        if (werte.some((w, i) => i > 0 && werte[i - 1] <= w)) {
            fehler.textContent = "Die Mindestgrenzen müssen von Note 1 bis Note 5 streng absteigend sein.";
            return null;
        }
        fehler.textContent = "";
        return werte;
    }

    function note(p) {
        const grenze = notengrenzen.findIndex(wert => p >= wert);
        return grenze < 0 ? 6 : grenze + 1;
    }
    const frage = k => umgekehrt ? k.r : k.v;
    const antwort = k => umgekehrt ? k.v : k.r;

    function start() {
        notengrenzen = grenzenLesen();
        if (!notengrenzen) return;
        karten = alle.slice();
        if ($("p-mischen").checked)
            for (let i = karten.length - 1; i > 0; i--) {
                const j = Math.floor(Math.random() * (i + 1));
                [karten[i], karten[j]] = [karten[j], karten[i]];
            }
        umgekehrt = $("p-umgekehrt").checked;
        index = 0; richtig = 0; fehler = [];
        zeige("pruefung-frage");
        naechste();
    }

    function naechste() {
        if (index >= karten.length) return ende();
        bewertet = false;
        $("p-zaehler").textContent = "Frage " + (index + 1) + " von " + karten.length;
        $("p-stand").textContent = richtig + " richtig";
        $("p-balken").style.width = (index * 100 / karten.length) + "%";
        $("p-text").textContent = frage(karten[index]);
        // Der Vorlese-Knopf soll die Sprache der gezeigten Seite kennen (vorlesen.js).
        const vorleser = document.querySelector("#pruefung-frage .vorlesen-knopf");
        if (vorleser) vorleser.dataset.sprache = (umgekehrt ? karten[index].sr : karten[index].sv) || "auto";
        $("p-antwort").value = "";
        $("p-antwort").disabled = false;
        $("p-pruefen").disabled = false;
        $("p-ergebnis").classList.add("d-none");
        $("p-antwort").focus();
    }

    function pruefen(e) {
        e.preventDefault();
        if (bewertet) return;
        bewertet = true;
        const k = karten[index];
        const gegeben = norm($("p-antwort").value);
        const soll = norm(antwort(k));
        const genau = gegeben === soll && soll !== "";
        // Nicht genau getroffen? Dann zählt ein kleiner Tippfehler trotzdem als richtig – die
        // richtige Schreibweise steht daneben, und mit „Doch als falsch werten“ lässt sich das
        // umdrehen, wenn es in Wahrheit ein anderes Wort war.
        const grenze = erlaubteFehler(soll.length);
        const fast = !genau && soll !== "" && gegeben !== ""
            && grenze > 0 && abstand(gegeben, soll, grenze) <= grenze;
        const ok = genau || fast;
        $("p-antwort").disabled = true;
        $("p-pruefen").disabled = true;
        $("p-loesung").textContent = antwort(k);
        $("p-urteil").textContent = genau ? "✅ Richtig"
            : fast ? "✅ Fast richtig – zählt als richtig, achte auf die Schreibweise"
            : "❌ Leider falsch";
        $("p-urteil").className = "fw-bold mb-1 " + (ok ? "text-success" : "text-danger");
        $("p-richtig").classList.toggle("d-none", ok);
        $("p-falsch").classList.toggle("d-none", !fast);
        $("p-ergebnis").classList.remove("d-none");
        if (ok) richtig++; else fehler.push({ k, gegeben: $("p-antwort").value });
        $("p-stand").textContent = richtig + " richtig";
        $("p-weiter").focus();
    }

    // Gegenstück zu „Trotzdem als richtig werten“: Eine als Tippfehler durchgewinkte Antwort
    // doch noch als falsch zählen (dann landet sie auch in der Fehlerliste am Ende).
    function alsFalsch() {
        if (richtig > 0) richtig--;
        fehler.push({ k: karten[index], gegeben: $("p-antwort").value });
        $("p-urteil").textContent = "❌ Als falsch gewertet";
        $("p-urteil").className = "fw-bold mb-1 text-danger";
        $("p-falsch").classList.add("d-none");
        $("p-stand").textContent = richtig + " richtig";
    }

    function alsRichtig() {
        const f = fehler.pop();
        if (f) richtig++;
        $("p-urteil").textContent = "✅ Als richtig gewertet";
        $("p-urteil").className = "fw-bold mb-1 text-success";
        $("p-richtig").classList.add("d-none");
        $("p-stand").textContent = richtig + " richtig";
    }

    function ende() {
        const p = Math.round(richtig * 100 / karten.length);
        $("e-prozent").textContent = p + " %  (" + richtig + " / " + karten.length + ")";
        $("e-note").textContent = "Note " + note(p);
        const box = $("e-fehler");
        box.textContent = "";
        if (fehler.length) {
            const h = document.createElement("h3");
            h.className = "h5"; h.textContent = "Nochmal anschauen:";
            box.appendChild(h);
            const ul = document.createElement("ul");
            fehler.forEach(f => {
                const li = document.createElement("li");
                li.textContent = frage(f.k) + " → " + antwort(f.k);
                ul.appendChild(li);
            });
            box.appendChild(ul);
        }
        zeige("pruefung-ende");
    }

    $("p-los").addEventListener("click", start);
    $("p-form").addEventListener("submit", pruefen);
    $("p-richtig").addEventListener("click", alsRichtig);
    $("p-falsch").addEventListener("click", alsFalsch);
    $("p-weiter").addEventListener("click", () => { index++; naechste(); });
    $("e-nochmal").addEventListener("click", () => zeige("pruefung-start"));
})();
