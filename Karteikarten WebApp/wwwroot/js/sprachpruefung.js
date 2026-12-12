// Rechtschreib- und Grammatikprüfung (Endpunkt /sprachpruefung/pruefen, dahinter LanguageTool).
//
// Ein Knopf mit der Klasse "sprachpruefung-knopf" prüft ein Feld:
//   data-ziel          = CSS-Auswahl des Feldes (textarea, input oder contenteditable)
//   data-ausgabe       = CSS-Auswahl des Kastens, in dem die Funde stehen sollen
//   data-sprache       = festes Sprachkürzel (de, en, es, fr, auto)   – oder:
//   data-sprache-feld  = CSS-Auswahl eines <select>, aus dem die Sprache kommt
//
// Alle Texte werden mit textContent gesetzt, nie mit innerHTML: Der Inhalt einer Karte oder
// Notiz gehört dem Nutzer und darf die Seite nicht verändern können.
(function () {
    let dienstLaeuft = true;

    const artFarbe = {
        "Rechtschreibung": "text-bg-danger",
        "Grammatik": "text-bg-warning",
        "Zeichensetzung": "text-bg-secondary",
        "Stil": "text-bg-info",
        "Doppelt": "text-bg-secondary"
    };

    /** true, wenn das Feld ein einfaches Textfeld ist (dann geht alles über .value). */
    const istEinfach = el => el && (el.tagName === "TEXTAREA" || el.tagName === "INPUT");

    // ---- Text aus einem contenteditable-Bereich ------------------------------------------
    // Die Fundstellen von LanguageTool sind Zeichenpositionen im geschickten Text. Damit sich
    // ein Vorschlag später genau dort einsetzen lässt, wird beim Einsammeln gemerkt, welcher
    // Textknoten an welcher Stelle beginnt. Zwischen Absätzen steht ein Zeilenumbruch, der zu
    // keinem Knoten gehört – Funde, die über so eine Lücke reichen, lassen sich nicht
    // automatisch ersetzen (der Hinweis bleibt, nur ohne Knopf).
    function stuecke(wurzel) {
        const liste = [];
        let text = "";
        let letzterBlock = null;
        const laeufer = document.createTreeWalker(wurzel, NodeFilter.SHOW_TEXT | NodeFilter.SHOW_ELEMENT);
        let knoten;
        while ((knoten = laeufer.nextNode())) {
            if (knoten.nodeType === Node.ELEMENT_NODE) {
                if (knoten.tagName === "BR" && text.length > 0 && !text.endsWith("\n")) text += "\n";
                continue;
            }
            const block = knoten.parentElement && knoten.parentElement.closest("p,div,li,h1,h2,h3,h4,blockquote,td,th");
            if (letzterBlock && block !== letzterBlock && text.length > 0 && !text.endsWith("\n")) text += "\n";
            letzterBlock = block;
            if (!knoten.data) continue;
            liste.push({ knoten: knoten, von: text.length, laenge: knoten.data.length });
            text += knoten.data;
        }
        return { text: text, stuecke: liste };
    }

    /** Welcher Textknoten steht an Position pos? null, wenn dort eine Absatzlücke ist. */
    function stueckAn(liste, pos) {
        for (const s of liste)
            if (pos >= s.von && pos < s.von + s.laenge) return s;
        return null;
    }

    function textLesen(feld) {
        if (istEinfach(feld)) return { text: feld.value, stuecke: null };
        return stuecke(feld);
    }

    /** Setzt den Vorschlag ein. Gibt true zurück, wenn es geklappt hat. */
    function ersetzen(feld, zustand, fund, ersatz) {
        if (istEinfach(feld)) {
            const t = feld.value;
            if (t.substr(fund.von, fund.laenge) !== fund.text) return false;   // Feld hat sich geändert
            feld.value = t.slice(0, fund.von) + ersatz + t.slice(fund.von + fund.laenge);
        } else {
            const anfang = stueckAn(zustand.stuecke, fund.von);
            const ende = stueckAn(zustand.stuecke, fund.von + fund.laenge - 1);
            if (!anfang || !ende) return false;
            const bereich = document.createRange();
            bereich.setStart(anfang.knoten, fund.von - anfang.von);
            bereich.setEnd(ende.knoten, fund.von + fund.laenge - ende.von);
            if (bereich.toString() !== fund.text) return false;
            bereich.deleteContents();
            bereich.insertNode(document.createTextNode(ersatz));
            feld.normalize();
        }
        // Damit Zeichenzähler, Autospeichern und „ungespeichert“-Hinweis es mitbekommen.
        feld.dispatchEvent(new Event("input", { bubbles: true }));
        return true;
    }

    // ---- Anzeige --------------------------------------------------------------------------
    function hinweis(kasten, text, art) {
        kasten.textContent = "";
        const zeile = document.createElement("div");
        zeile.className = "alert alert-" + (art || "secondary") + " py-2 mb-0 small";
        zeile.textContent = text;
        kasten.appendChild(zeile);
    }

    function anzeigen(kasten, feld, zustand, daten) {
        kasten.textContent = "";
        if (!daten.funde.length) {
            hinweis(kasten, "Keine Fehler gefunden" + (daten.sprache ? " (geprüft als " + daten.sprache + ")." : "."), "success");
            return;
        }

        const kopf = document.createElement("div");
        kopf.className = "small text-muted mb-1";
        kopf.textContent = daten.funde.length === 1 ? "1 Hinweis" : daten.funde.length + " Hinweise";
        if (daten.sprache) kopf.textContent += " – geprüft als " + daten.sprache;
        kasten.appendChild(kopf);

        const liste = document.createElement("ul");
        liste.className = "list-group list-group-flush";
        kasten.appendChild(liste);

        daten.funde.forEach(function (fund) {
            const eintrag = document.createElement("li");
            eintrag.className = "list-group-item px-0 py-2";

            const oben = document.createElement("div");
            oben.className = "d-flex gap-2 align-items-baseline flex-wrap";
            const schild = document.createElement("span");
            schild.className = "badge " + (artFarbe[fund.art] || "text-bg-secondary");
            schild.textContent = fund.art;
            oben.appendChild(schild);
            const stelle = document.createElement("strong");
            stelle.textContent = "„" + fund.text + "“";
            oben.appendChild(stelle);
            eintrag.appendChild(oben);

            const was = document.createElement("div");
            was.className = "small mt-1";
            was.textContent = fund.nachricht;
            eintrag.appendChild(was);

            if (fund.vorschlaege.length) {
                const knoepfe = document.createElement("div");
                knoepfe.className = "d-flex gap-1 flex-wrap mt-1";
                fund.vorschlaege.forEach(function (vorschlag) {
                    const knopf = document.createElement("button");
                    knopf.type = "button";
                    knopf.className = "btn btn-sm btn-outline-primary py-0";
                    knopf.textContent = vorschlag;
                    knopf.title = "Einsetzen";
                    knopf.addEventListener("click", function () {
                        if (!ersetzen(feld, zustand, fund, vorschlag)) {
                            hinweis(kasten, "Der Text hat sich seit der Prüfung geändert – bitte noch einmal prüfen.", "warning");
                            return;
                        }
                        // Alles hinter der Stelle verschiebt sich um den Längenunterschied.
                        const verschub = vorschlag.length - fund.laenge;
                        daten.funde.forEach(function (f) { if (f.von > fund.von) f.von += verschub; });
                        daten.funde = daten.funde.filter(function (f) { return f !== fund; });
                        if (!istEinfach(feld)) zustand = textLesen(feld);
                        anzeigen(kasten, feld, zustand, daten);
                    });
                    knoepfe.appendChild(knopf);
                });
                eintrag.appendChild(knoepfe);
            }
            liste.appendChild(eintrag);
        });
    }

    // ---- Knopf ------------------------------------------------------------------------------
    async function pruefen(knopf) {
        const feld = document.querySelector(knopf.dataset.ziel);
        const kasten = document.querySelector(knopf.dataset.ausgabe);
        if (!feld || !kasten) return;

        let sprache = knopf.dataset.sprache || "auto";
        if (knopf.dataset.spracheFeld) {
            const wahl = document.querySelector(knopf.dataset.spracheFeld);
            if (wahl && wahl.value) sprache = wahl.value;
        }

        const zustand = textLesen(feld);
        if (!zustand.text.trim()) {
            hinweis(kasten, "Es steht noch nichts im Feld.", "secondary");
            return;
        }

        knopf.disabled = true;
        hinweis(kasten, "Wird geprüft …", "secondary");
        try {
            const antwort = await fetch("/sprachpruefung/pruefen", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ text: zustand.text, sprache: sprache })
            });
            if (antwort.status === 503) {
                dienstLaeuft = false;
                hinweis(kasten, "Die Rechtschreibprüfung läuft auf dem Server gerade nicht. Dein Text bleibt unverändert.", "warning");
                return;
            }
            if (antwort.status === 429) {
                hinweis(kasten, "Zu viele Prüfungen in kurzer Zeit. Bitte kurz warten.", "warning");
                return;
            }
            if (!antwort.ok) {
                hinweis(kasten, "Die Prüfung hat nicht geklappt (Fehler " + antwort.status + ").", "warning");
                return;
            }
            anzeigen(kasten, feld, zustand, await antwort.json());
        } catch (fehler) {
            hinweis(kasten, "Die Prüfung war nicht erreichbar. Dein Text bleibt unverändert.", "warning");
        } finally {
            knopf.disabled = false;
        }
    }

    document.addEventListener("click", function (e) {
        const knopf = e.target.closest(".sprachpruefung-knopf");
        if (!knopf) return;
        e.preventDefault();
        if (!dienstLaeuft) {
            const kasten = document.querySelector(knopf.dataset.ausgabe);
            if (kasten) hinweis(kasten, "Die Rechtschreibprüfung läuft auf dem Server gerade nicht.", "warning");
            return;
        }
        pruefen(knopf);
    });
})();
