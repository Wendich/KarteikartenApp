(() => {
    const speicherSchluessel = "karteikarten-demo-v1";
    const kartenContainer = document.getElementById("demo-karten");
    const status = document.getElementById("demo-status");
    const form = document.getElementById("demo-form");
    const frageFeld = document.getElementById("demo-frage");
    const antwortFeld = document.getElementById("demo-antwort");
    const loeschenKnopf = document.getElementById("demo-loeschen");
    const anzahl = document.getElementById("demo-anzahl");
    const leerHinweis = document.getElementById("demo-leer");
    const antiforgeryToken = document.querySelector('input[name="__RequestVerificationToken"]')?.value;
    let karten = [];
    let gespeichert = 0;
    let saveQueue = Promise.resolve();

    const statusSetzen = text => {
        status.textContent = text;
    };

    const lokalLaden = () => {
        try {
            const daten = JSON.parse(localStorage.getItem(speicherSchluessel) || "null");
            const alter = daten ? Date.now() - Number(daten.gespeichert) : NaN;
            const gueltigeKarten = daten && Array.isArray(daten.karten)
                && daten.karten.length <= 100
                && daten.karten.every(karte => karte
                    && typeof karte.frage === "string"
                    && karte.frage.length <= 300
                    && typeof karte.antwort === "string"
                    && karte.antwort.length <= 1500);
            if (gueltigeKarten && Number.isFinite(alter) && alter >= 0 && alter < 24 * 60 * 60 * 1000) {
                return daten;
            }
            localStorage.removeItem(speicherSchluessel);
        } catch {
            statusSetzen("Lokaler Speicher ist nicht verfügbar; die Demo nutzt nur die Serverspeicherung.");
        }
        return null;
    };

    const lokalSpeichern = () => {
        gespeichert = Date.now();
        try {
            localStorage.setItem(speicherSchluessel, JSON.stringify({ karten, gespeichert }));
        } catch {
            statusSetzen("Der Browser konnte lokal nicht speichern. Die Serverspeicherung wird weiter versucht.");
        }
    };

    const rendern = () => {
        kartenContainer.replaceChildren();
        anzahl.textContent = String(karten.length);
        leerHinweis.classList.toggle("d-none", karten.length !== 0);

        karten.forEach((karte, index) => {
            const spalte = document.createElement("div");
            spalte.className = "col-md-6 col-xl-4";
            const artikel = document.createElement("article");
            artikel.className = "card h-100 demo-karte";
            const inhalt = document.createElement("div");
            inhalt.className = "card-body";
            const frage = document.createElement("h3");
            frage.className = "h5";
            frage.textContent = karte.frage;
            const antwort = document.createElement("p");
            antwort.className = "demo-antwort text-muted d-none";
            antwort.textContent = karte.antwort;
            const aktionen = document.createElement("div");
            aktionen.className = "d-flex gap-2 align-items-center";
            const aufdecken = document.createElement("button");
            aufdecken.type = "button";
            aufdecken.className = "btn btn-outline-primary btn-sm";
            aufdecken.textContent = "Antwort zeigen";
            aufdecken.setAttribute("aria-expanded", "false");
            aufdecken.addEventListener("click", () => {
                const offen = antwort.classList.toggle("d-none") === false;
                aufdecken.textContent = offen ? "Antwort verbergen" : "Antwort zeigen";
                aufdecken.setAttribute("aria-expanded", String(offen));
            });
            const entfernen = document.createElement("button");
            entfernen.type = "button";
            entfernen.className = "btn btn-outline-danger btn-sm";
            entfernen.textContent = "Löschen";
            entfernen.addEventListener("click", () => {
                karten.splice(index, 1);
                aendern();
            });
            aktionen.append(aufdecken, entfernen);
            inhalt.append(frage, antwort, aktionen);
            artikel.append(inhalt);
            spalte.append(artikel);
            kartenContainer.append(spalte);
        });
    };

    const serverSpeichern = () => {
        lokalSpeichern();
        const snapshot = { karten: [...karten], gespeichert };
        saveQueue = saveQueue.then(async () => {
            statusSetzen("Speichere lokal und auf dem Server …");
            const antwort = await fetch("?handler=Speichern", {
                method: "POST",
                headers: {
                    "Content-Type": "application/json",
                    RequestVerificationToken: antiforgeryToken
                },
                body: JSON.stringify(snapshot)
            });
            if (!antwort.ok) {
                const fehler = await antwort.json().catch(() => null);
                throw new Error(fehler?.fehler || "Serverspeicherung fehlgeschlagen.");
            }
            const daten = await antwort.json();
            statusSetzen("Lokal und auf dem Server gespeichert. Serverdaten werden nach 24 Stunden Inaktivität gelöscht.");
            const lokal = lokalLaden();
            if (lokal && lokal.gespeichert === snapshot.gespeichert) {
                gespeichert = Date.parse(daten.gespeichert);
                try {
                    localStorage.setItem(speicherSchluessel, JSON.stringify({ karten, gespeichert }));
                } catch {
                    statusSetzen("Auf dem Server gespeichert; lokaler Speicher ist nicht verfügbar.");
                }
            }
        }).catch(error => {
            statusSetzen(`${error.message} Die lokale Kopie bleibt im Browser erhalten.`);
        });
    };

    const aendern = () => {
        rendern();
        serverSpeichern();
    };

    form.addEventListener("submit", event => {
        event.preventDefault();
        if (karten.length >= 100) {
            statusSetzen("Die Demo ist auf 100 Karten begrenzt.");
            return;
        }
        karten.push({ frage: frageFeld.value.trim(), antwort: antwortFeld.value.trim() });
        frageFeld.value = "";
        antwortFeld.value = "";
        aendern();
        frageFeld.focus();
    });

    loeschenKnopf.addEventListener("click", () => {
        karten = [];
        aendern();
    });

    const starten = async () => {
        const lokal = lokalLaden();
        try {
            const antwort = await fetch("?handler=Laden", { headers: { Accept: "application/json" } });
            if (!antwort.ok) {
                throw new Error("Demo-Daten konnten nicht vom Server geladen werden.");
            }
            const server = await antwort.json();
            const serverZeit = Date.parse(server.gespeichert);
            if (lokal && lokal.gespeichert > serverZeit) {
                karten = lokal.karten;
            } else {
                karten = server.karten;
            }
            rendern();
            serverSpeichern();
        } catch {
            if (lokal) {
                karten = lokal.karten;
                rendern();
                statusSetzen("Offline: Die lokale Kopie wird angezeigt. Server-Synchronisierung folgt bei Verbindung.");
            } else {
                statusSetzen("Demo konnte nicht geladen werden. Bitte lade die Seite erneut.");
            }
        }
    };

    starten();
})();
