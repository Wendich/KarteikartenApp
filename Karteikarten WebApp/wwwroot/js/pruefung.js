(function () {
    const daten = document.getElementById("pruefung-daten");
    if (!daten) return;
    const alle = JSON.parse(daten.textContent);
    const $ = id => document.getElementById(id);
    let karten, index, richtig, fehler, umgekehrt, bewertet, notengrenzen;

    const norm = s => s.toLowerCase().normalize("NFKD").replace(/[\u0300-\u036f]/g, "")
        .replace(/[^\p{L}\p{N}]+/gu, " ").trim();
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
        const ok = norm($("p-antwort").value) === norm(antwort(k)) && norm(antwort(k)) !== "";
        $("p-antwort").disabled = true;
        $("p-pruefen").disabled = true;
        $("p-loesung").textContent = antwort(k);
        $("p-urteil").textContent = ok ? "✅ Richtig" : "❌ Leider falsch";
        $("p-urteil").className = "fw-bold mb-1 " + (ok ? "text-success" : "text-danger");
        $("p-richtig").classList.toggle("d-none", ok);
        $("p-ergebnis").classList.remove("d-none");
        if (ok) richtig++; else fehler.push({ k, gegeben: $("p-antwort").value });
        $("p-stand").textContent = richtig + " richtig";
        $("p-weiter").focus();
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
    $("p-weiter").addEventListener("click", () => { index++; naechste(); });
    $("e-nochmal").addEventListener("click", () => zeige("pruefung-start"));
})();
