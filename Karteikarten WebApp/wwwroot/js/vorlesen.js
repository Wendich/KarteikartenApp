// Vorlesen: zuerst mit der Stimme vom eigenen Server (Piper, Endpunkt /vorlesen/ton),
// und nur wenn die nicht kann, mit der Sprachausgabe des Browsers (SpeechSynthesis).
//
// Warum in dieser Reihenfolge: Die Serverstimme klingt auf jedem Gerät gleich, kennt die
// Sprache der Karte (de, en, es, fr) und ist auch auf Handys da, die gar keine eigene Stimme
// mitbringen. Ist die Sprachausgabe auf dem Server nicht eingerichtet, antwortet der Endpunkt
// mit 503 – dann übernimmt der Browser, genau wie früher, und der Besucher merkt nichts.
(function () {
    const browserKann = "speechSynthesis" in window;
    let serverKann = true;          // bis der Server 503 sagt
    let schonGewarnt = false;       // nur eine Meldung, wenn gar nichts geht

    const ton = new Audio();
    let tonAdresse = "";            // Blob-Adresse des gerade geladenen Tons
    let aktiverKnopf = null;        // der Knopf, der gerade spricht

    function knopfFrei(knopf) {
        if (knopf) { knopf.dataset.aktiv = ""; knopf.disabled = false; }
    }

    function anhalten() {
        if (browserKann) window.speechSynthesis.cancel();
        if (!ton.paused) ton.pause();
        ton.currentTime = 0;
        knopfFrei(aktiverKnopf);
        aktiverKnopf = null;
    }

    ton.addEventListener("ended", anhalten);
    ton.addEventListener("error", anhalten);

    // Beim Verlassen der Seite still sein (sonst spricht der Ton im Hintergrund weiter).
    window.addEventListener("pagehide", anhalten);

    /** Serverstimme. Gibt true zurück, wenn gesprochen wird, sonst false (dann ist der Browser dran). */
    async function serverSprechen(text, sprache, knopf) {
        if (!serverKann) return false;
        if (knopf) knopf.disabled = true;
        try {
            const antwort = await fetch("/vorlesen/ton", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ text: text, sprache: sprache || "" })
            });
            if (antwort.status === 503) {
                // Auf diesem Server nicht eingerichtet: gar nicht erst wieder fragen.
                serverKann = false;
                return false;
            }
            if (!antwort.ok) return false;      // z. B. 429: diesmal der Browser, später wieder der Server

            const blob = await antwort.blob();
            if (tonAdresse) URL.revokeObjectURL(tonAdresse);
            tonAdresse = URL.createObjectURL(blob);
            ton.src = tonAdresse;
            aktiverKnopf = knopf || null;
            if (knopf) { knopf.dataset.aktiv = "1"; knopf.disabled = false; }
            await ton.play();
            return true;
        } catch (fehler) {
            return false;                        // Netz weg, Ton blockiert: der Browser versucht es
        } finally {
            if (knopf) knopf.disabled = false;
        }
    }

    /** Stimme des Browsers – der Rückfall von früher. */
    function browserSprechen(text, sprache, knopf) {
        if (!browserKann) {
            if (!schonGewarnt) {
                schonGewarnt = true;
                alert("Vorlesen ist gerade nicht möglich: Der Server kann es nicht und dein Browser hat keine Sprachausgabe.");
            }
            return;
        }
        const ss = window.speechSynthesis;
        const u = new SpeechSynthesisUtterance(text);
        u.lang = sprache && sprache !== "auto" ? sprache : (document.documentElement.lang || "de");
        u.onerror = ev => {
            knopfFrei(knopf);
            if (ev.error !== "canceled" && ev.error !== "interrupted")
                alert(ev.error === "synthesis-unavailable" || ev.error === "language-unavailable"
                    ? "Vorlesen nicht möglich: Dein Browser hat keine passende Sprachausgabe-Stimme."
                    : "Vorlesen fehlgeschlagen: " + ev.error);
        };
        if (knopf) {
            knopf.dataset.aktiv = "1";
            aktiverKnopf = knopf;
            u.onend = () => { knopfFrei(knopf); aktiverKnopf = null; };
        }
        ss.speak(u);
    }

    /**
     * Liest den Text vor. sprache ist das Sprachkürzel der Kartenseite (de, en, es, fr, auto).
     * Ein zweiter Klick auf denselben Knopf hält an.
     */
    async function sprechen(text, sprache, knopf) {
        const liefSchon = knopf && knopf.dataset.aktiv;
        anhalten();
        if (liefSchon) return;                   // derselbe Knopf noch einmal = aus
        if (!text || !text.trim()) return;

        if (await serverSprechen(text, sprache, knopf)) return;
        browserSprechen(text, sprache, knopf);
    }

    window.kartenVorlesen = sprechen;

    document.addEventListener("click", function (e) {
        const knopf = e.target.closest(".vorlesen-knopf");
        if (!knopf) return;
        e.preventDefault();
        e.stopPropagation();
        const ziel = document.querySelector(knopf.dataset.vorlesen);
        sprechen(ziel ? (ziel.innerText || ziel.textContent) : "", knopf.dataset.sprache, knopf);
    });
})();
