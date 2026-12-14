// Text in einfache Sprache umschreiben (Endpunkt /vereinfachen/text, dahinter das eigene
// Sprachmodell).
//
// Ein Knopf mit der Klasse "vereinfachen-knopf" schreibt ein Feld um:
//   data-ziel     = CSS-Auswahl des Feldes (textarea, input oder contenteditable)
//   data-ausgabe  = CSS-Auswahl des Kastens, in dem der Vorschlag erscheint
//
// Ist im Feld etwas markiert, wird nur die Markierung umgeschrieben, sonst der ganze Text.
// Der Vorschlag ersetzt nichts von selbst: Er steht erst im Kasten, und „Übernehmen“ setzt
// ihn ein. Alle Texte werden mit textContent gesetzt, nie mit innerHTML – der Inhalt gehört
// dem Nutzer und darf die Seite nicht verändern können.
(function () {
    const istEinfach = el => el && (el.tagName === "TEXTAREA" || el.tagName === "INPUT");

    /** Die Markierung, falls sie ganz innerhalb des Ziels liegt. */
    function markierung(ziel) {
        if (istEinfach(ziel)) {
            const von = ziel.selectionStart, bis = ziel.selectionEnd;
            if (typeof von === "number" && bis > von)
                return { text: ziel.value.slice(von, bis), von, bis };
            return null;
        }
        const auswahl = window.getSelection();
        if (!auswahl || auswahl.rangeCount === 0 || auswahl.isCollapsed) return null;
        const bereich = auswahl.getRangeAt(0);
        if (!ziel.contains(bereich.commonAncestorContainer)) return null;
        const text = bereich.toString();
        return text.trim().length > 0 ? { text, bereich: bereich.cloneRange() } : null;
    }

    function ganzerText(ziel) {
        return istEinfach(ziel) ? ziel.value : (ziel.innerText || "");
    }

    /** Vorschlag einsetzen – in die Markierung, sonst an die Stelle des ganzen Textes. */
    function einsetzen(ziel, stelle, text) {
        ziel.focus();
        if (istEinfach(ziel)) {
            if (stelle) {
                ziel.setRangeText(text, stelle.von, stelle.bis, "end");
            } else {
                ziel.value = text;
            }
            // Von Hand melden: setRangeText und value lösen kein input-Ereignis aus.
            ziel.dispatchEvent(new Event("input", { bubbles: true }));
            return;
        }

        const auswahl = window.getSelection();
        auswahl.removeAllRanges();
        if (stelle && stelle.bereich) {
            auswahl.addRange(stelle.bereich);
        } else {
            const alles = document.createRange();
            alles.selectNodeContents(ziel);
            auswahl.addRange(alles);
        }
        // insertText statt innerHTML: Das bleibt im Rückgängig-Verlauf des Browsers und
        // kann keine Auszeichnungen einschleusen.
        document.execCommand("insertText", false, text);
    }

    function kasten(ausgabe) {
        ausgabe.textContent = "";
        ausgabe.classList.remove("d-none");
    }

    function hinweis(ausgabe, text, art) {
        kasten(ausgabe);
        const zeile = document.createElement("div");
        zeile.className = "alert alert-" + (art || "secondary") + " py-2 mb-0";
        zeile.textContent = text;
        ausgabe.appendChild(zeile);
    }

    function vorschlagZeigen(ausgabe, ziel, stelle, text) {
        kasten(ausgabe);

        const rahmen = document.createElement("div");
        rahmen.className = "card card-body py-2";

        const titel = document.createElement("div");
        titel.className = "small text-muted mb-1";
        titel.textContent = stelle
            ? "Vorschlag in einfacher Sprache (ersetzt die Markierung):"
            : "Vorschlag in einfacher Sprache (ersetzt den ganzen Text):";
        rahmen.appendChild(titel);

        const inhalt = document.createElement("div");
        inhalt.style.whiteSpace = "pre-wrap";
        inhalt.textContent = text;
        rahmen.appendChild(inhalt);

        const knoepfe = document.createElement("div");
        knoepfe.className = "d-flex flex-wrap gap-2 mt-2";

        const uebernehmen = document.createElement("button");
        uebernehmen.type = "button";
        uebernehmen.className = "btn btn-sm btn-success";
        uebernehmen.textContent = "Übernehmen";
        uebernehmen.addEventListener("click", function () {
            einsetzen(ziel, stelle, text);
            hinweis(ausgabe, "Übernommen.", "success");
        });

        const verwerfen = document.createElement("button");
        verwerfen.type = "button";
        verwerfen.className = "btn btn-sm btn-outline-secondary";
        verwerfen.textContent = "Verwerfen";
        verwerfen.addEventListener("click", function () {
            ausgabe.textContent = "";
            ausgabe.classList.add("d-none");
        });

        knoepfe.appendChild(uebernehmen);
        knoepfe.appendChild(verwerfen);
        rahmen.appendChild(knoepfe);
        ausgabe.appendChild(rahmen);
    }

    async function umschreiben(knopf) {
        const ziel = document.querySelector(knopf.dataset.ziel);
        const ausgabe = document.querySelector(knopf.dataset.ausgabe);
        if (!ziel || !ausgabe) return;

        // Die Markierung VOR dem Klick merken: Das Anklicken des Knopfes kann sie aufheben.
        const stelle = knopf._stelle || null;
        knopf._stelle = null;
        const text = (stelle ? stelle.text : ganzerText(ziel)).trim();
        if (text.length === 0) {
            hinweis(ausgabe, "Es ist noch kein Text da, der sich umschreiben ließe.", "secondary");
            return;
        }

        const beschriftung = knopf.textContent;
        knopf.disabled = true;
        knopf.textContent = "⏳ Schreibt um …";
        hinweis(ausgabe, "Das Sprachmodell schreibt den Text um. Das dauert einen Moment – "
            + "länger, wenn gerade ein anderes Modell auf der Grafikkarte liegt.", "info");

        try {
            const antwort = await fetch("/vereinfachen/text", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ text })
            });

            if (antwort.status === 429) {
                hinweis(ausgabe, "Zu viele Anfragen hintereinander. Bitte kurz warten.", "warning");
            } else if (antwort.status === 503) {
                hinweis(ausgabe, "Das eigene Sprachmodell ist gerade nicht erreichbar oder für "
                    + "dieses Konto nicht freigeschaltet.", "warning");
            } else if (antwort.status === 400) {
                const daten = await antwort.json().catch(() => ({}));
                hinweis(ausgabe, daten.fehler || "Der Text ließ sich so nicht umschreiben.", "warning");
            } else if (!antwort.ok) {
                hinweis(ausgabe, "Das Umschreiben ist fehlgeschlagen (Fehler " + antwort.status + ").", "warning");
            } else {
                const daten = await antwort.json();
                if (daten.text) {
                    vorschlagZeigen(ausgabe, ziel, stelle, daten.text);
                } else {
                    hinweis(ausgabe, "Das Modell hat nichts zurückgegeben.", "warning");
                }
            }
        } catch (fehler) {
            hinweis(ausgabe, "Keine Verbindung zum Server.", "warning");
        } finally {
            knopf.disabled = false;
            knopf.textContent = beschriftung;
        }
    }

    document.querySelectorAll(".vereinfachen-knopf").forEach(function (knopf) {
        const ziel = document.querySelector(knopf.dataset.ziel);
        if (ziel) {
            // Beim Drücken der Maustaste steht die Markierung noch – danach ist sie weg.
            knopf.addEventListener("mousedown", function () { knopf._stelle = markierung(ziel); });
            knopf.addEventListener("keydown", function (e) {
                if (e.key === "Enter" || e.key === " ") knopf._stelle = markierung(ziel);
            });
        }
        knopf.addEventListener("click", function () { umschreiben(knopf); });
    });
})();
