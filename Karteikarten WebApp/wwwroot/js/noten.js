// Seite /noten („Noten erkennen“): Datei hochladen, Stand abfragen, MIDI-Datei anbieten.
//
// Aufbau wie bei der Rhythmus-Separierung (stemtrennung.js), nur schlanker: Basic Pitch gibt
// keinen Fortschritt her, es gibt also nur „wartet“, „läuft“ und „fertig“. Der Fortschrittsbalken
// zeigt deshalb nur das Hochladen – das dauert bei großen Dateien länger als das Rechnen selbst.
//
// Alle Texte werden mit textContent gesetzt: Dateinamen kommen vom Nutzer.
(function () {
    const $ = id => document.getElementById(id);
    const formular = $("n-form");
    if (!formular) return;

    let abfrage = null;          // laufender Zeitgeber
    let aktuelleId = "";

    function marke() {
        const feld = formular.querySelector('input[name="__RequestVerificationToken"]');
        return feld ? feld.value : "";
    }

    // ---- Regler und Auswahl ---------------------------------------------------------------
    const hinweise = (() => {
        const daten = $("n-umfang-hinweise");
        try { return daten ? JSON.parse(daten.textContent) : {}; } catch (e) { return {}; }
    })();

    $("n-umfang").addEventListener("change", function () {
        const hinweis = $("n-umfang-hinweis");
        if (hinweis) hinweis.textContent = hinweise[this.value] || "";
    });

    [["n-anschlag", "n-anschlag-wert", 2], ["n-tonschwelle", "n-tonschwelle-wert", 2],
     ["n-laenge", "n-laenge-wert", 0]].forEach(function ([regler, anzeige, stellen]) {
        const r = $(regler), a = $(anzeige);
        if (!r || !a) return;
        r.addEventListener("input", function () { a.textContent = Number(r.value).toFixed(stellen); });
    });

    // ---- Anzeige ----------------------------------------------------------------------------
    function fehlerZeigen(text) {
        $("n-fehler").textContent = text || "";
    }

    function standZeigen(daten) {
        const kasten = $("n-stand");
        kasten.textContent = "";
        const zeile = document.createElement("div");
        zeile.className = daten.stand === "fehler" ? "text-danger" : "text-muted";
        zeile.textContent = daten.datei + " – " + (daten.fehler || daten.schritt);
        kasten.appendChild(zeile);

        if (daten.offen) {
            const punkte = document.createElement("div");
            punkte.className = "spinner-border spinner-border-sm text-secondary mt-2";
            punkte.setAttribute("role", "status");
            kasten.appendChild(punkte);

            const abbrechen = document.createElement("button");
            abbrechen.type = "button";
            abbrechen.className = "btn btn-sm btn-outline-secondary ms-2";
            abbrechen.textContent = "Abbrechen";
            abbrechen.addEventListener("click", function () {
                fetch(location.pathname + "?handler=Abbrechen&id=" + encodeURIComponent(daten.id), {
                    method: "POST", headers: { "RequestVerificationToken": marke() }
                }).then(() => holen(daten.id));
            });
            kasten.appendChild(abbrechen);
        }

        ergebnisZeigen(daten);
    }

    function ergebnisZeigen(daten) {
        const kasten = $("n-ergebnis");
        kasten.textContent = "";
        if (!daten.fertig) return;

        if (!daten.noten) {
            const leer = document.createElement("div");
            leer.className = "alert alert-warning py-2 small mb-0";
            leer.textContent = "Es wurde keine einzige Note erkannt. Versuch es mit einem kleineren "
                + "Anschlag-Wert oder einem anderen Tonumfang.";
            kasten.appendChild(leer);
            return;
        }

        const zahlen = document.createElement("div");
        zahlen.className = "mb-2";
        zahlen.textContent = daten.noten + " Noten, von " + daten.tiefste + " bis " + daten.hoechste
            + (daten.laenge ? " · " + daten.laenge : "") + " · " + daten.kb + " kB";
        kasten.appendChild(zahlen);

        const holenKnopf = document.createElement("a");
        holenKnopf.className = "btn btn-success";
        holenKnopf.href = location.pathname + "?handler=Datei&id=" + encodeURIComponent(daten.id);
        holenKnopf.setAttribute("download", daten.dateiname);
        holenKnopf.textContent = "⬇️ " + daten.dateiname;
        kasten.appendChild(holenKnopf);

        const weiter = document.createElement("div");
        weiter.className = "form-text mt-2";
        weiter.textContent = "Geprüft als: " + daten.umfang + ". Die Datei lässt sich in openDAW, "
            + "MuseScore oder jedem anderen Notenprogramm öffnen.";
        kasten.appendChild(weiter);
    }

    function verlaufZeigen(eintraege) {
        const kasten = $("n-verlauf");
        kasten.textContent = "";
        if (!eintraege.length) {
            kasten.textContent = "Noch nichts da.";
            return;
        }
        const liste = document.createElement("div");
        liste.className = "list-group list-group-flush";
        eintraege.forEach(function (e) {
            const knopf = document.createElement("button");
            knopf.type = "button";
            knopf.className = "list-group-item list-group-item-action px-0 py-2 small"
                + (e.id === aktuelleId ? " fw-semibold" : "");
            const name = document.createElement("div");
            name.textContent = e.datei;
            const unten = document.createElement("div");
            unten.className = "text-muted";
            unten.textContent = e.datum + " " + e.uhrzeit + " · "
                + (e.fertig ? e.noten + " Noten" : e.stand === "fehler" ? "fehlgeschlagen" : e.schritt);
            knopf.appendChild(name);
            knopf.appendChild(unten);
            knopf.addEventListener("click", function () { aktuelleId = e.id; holen(e.id); verlaufHolen(); });
            liste.appendChild(knopf);
        });
        kasten.appendChild(liste);
    }

    // ---- Abfragen ------------------------------------------------------------------------
    function verlaufHolen() {
        fetch(location.pathname + "?handler=Verlauf", { headers: { "Accept": "application/json" } })
            .then(a => a.ok ? a.json() : null)
            .then(d => { if (d) verlaufZeigen(d.eintraege || []); })
            .catch(() => { /* beim nächsten Mal wieder */ });
    }

    function holen(id) {
        return fetch(location.pathname + "?handler=Stand&id=" + encodeURIComponent(id),
            { headers: { "Accept": "application/json" } })
            .then(a => a.ok ? a.json() : null)
            .then(function (daten) {
                if (!daten || daten.fehler && !daten.id) return;
                aktuelleId = daten.id;
                standZeigen(daten);
                if (daten.offen) {
                    starteAbfrage(daten.id);
                } else {
                    haltAbfrage();
                    verlaufHolen();
                }
            })
            .catch(() => { /* still */ });
    }

    function starteAbfrage(id) {
        haltAbfrage();
        abfrage = setInterval(() => holen(id), 2000);
    }

    function haltAbfrage() {
        if (abfrage) { clearInterval(abfrage); abfrage = null; }
    }

    // Nicht im Hintergrund weiterfragen, wenn der Reiter nicht sichtbar ist.
    document.addEventListener("visibilitychange", function () {
        if (document.hidden) haltAbfrage();
        else if (aktuelleId) holen(aktuelleId);
    });

    // ---- Hochladen ---------------------------------------------------------------------------
    formular.addEventListener("submit", function (e) {
        e.preventDefault();
        fehlerZeigen("");
        const datei = $("n-datei").files[0];
        if (!datei) { fehlerZeigen("Bitte eine Audiodatei auswählen."); return; }

        const daten = new FormData();
        daten.append("datei", datei, datei.name);
        daten.append("umfang", $("n-umfang").value);
        daten.append("anschlag", $("n-anschlag").value);
        daten.append("tonschwelle", $("n-tonschwelle").value);
        daten.append("mindestlaenge", $("n-laenge").value);
        daten.append("__RequestVerificationToken", marke());

        const balken = $("n-ladebalken"), inhalt = $("n-ladebalken-inhalt");
        balken.classList.remove("d-none");
        inhalt.style.width = "0";
        $("n-start").disabled = true;

        const anfrage = new XMLHttpRequest();
        anfrage.open("POST", location.pathname + "?handler=Starten");
        anfrage.upload.addEventListener("progress", function (ev) {
            if (ev.lengthComputable) inhalt.style.width = (ev.loaded * 100 / ev.total) + "%";
        });
        anfrage.addEventListener("load", function () {
            balken.classList.add("d-none");
            $("n-start").disabled = false;
            let antwort = null;
            try { antwort = JSON.parse(anfrage.responseText); } catch (f) { /* gleich Fehler */ }
            if (anfrage.status !== 200 || !antwort || !antwort.id) {
                fehlerZeigen(antwort && antwort.fehler ? antwort.fehler : "Das Hochladen hat nicht geklappt.");
                return;
            }
            aktuelleId = antwort.id;
            standZeigen(antwort);
            starteAbfrage(antwort.id);
            verlaufHolen();
        });
        anfrage.addEventListener("error", function () {
            balken.classList.add("d-none");
            $("n-start").disabled = false;
            fehlerZeigen("Das Hochladen wurde unterbrochen.");
        });
        anfrage.send(daten);
    });

    // ---- Start ---------------------------------------------------------------------------------
    verlaufHolen();
    const laufend = $("n-laufend");
    if (laufend) {
        try { holen(JSON.parse(laufend.textContent).id); } catch (e) { /* egal */ }
    }
})();
