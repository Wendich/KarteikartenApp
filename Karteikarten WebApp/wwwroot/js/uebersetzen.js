// Übersetzen beim Anlegen und Bearbeiten einer Karte (Endpunkt /uebersetzer/text).
//
// Ein Knopf mit der Klasse "uebersetzen-knopf" füllt ein Feld aus dem anderen:
//   data-quelle        = CSS-Auswahl des Feldes, aus dem übersetzt wird
//   data-ziel          = CSS-Auswahl des Feldes, in das geschrieben wird
//   data-sprache-quelle / data-sprache-ziel = CSS-Auswahl der beiden Sprachauswahlen
//   data-hinweis       = CSS-Auswahl des Kastens für Meldungen
//
// Steht in einer der beiden Auswahlen „Automatisch erkennen“, geht es nicht: Zum Übersetzen
// muss feststehen, aus welcher Sprache in welche. Dann sagt der Knopf das, statt zu raten.
(function () {
    let dienstLaeuft = true;

    function melden(kasten, text, art) {
        if (!kasten) return;
        kasten.textContent = "";
        if (!text) return;
        const zeile = document.createElement("div");
        zeile.className = "alert alert-" + (art || "secondary") + " py-1 px-2 mb-0 small";
        zeile.textContent = text;
        kasten.appendChild(zeile);
    }

    async function uebersetzen(knopf) {
        const quelle = document.querySelector(knopf.dataset.quelle);
        const ziel = document.querySelector(knopf.dataset.ziel);
        const kasten = document.querySelector(knopf.dataset.hinweis);
        const spracheQuelle = document.querySelector(knopf.dataset.spracheQuelle);
        const spracheZiel = document.querySelector(knopf.dataset.spracheZiel);
        if (!quelle || !ziel || !spracheQuelle || !spracheZiel) return;

        const von = spracheQuelle.value;
        const nach = spracheZiel.value;
        if (von === "auto" || nach === "auto") {
            melden(kasten, "Bitte oben für beide Seiten eine Sprache einstellen – „Automatisch erkennen“ reicht zum Übersetzen nicht.", "warning");
            return;
        }
        if (von === nach) {
            melden(kasten, "Beide Seiten stehen auf derselben Sprache.", "warning");
            return;
        }
        if (!quelle.value.trim()) {
            melden(kasten, "Im Ausgangsfeld steht noch nichts.", "secondary");
            return;
        }
        if (ziel.value.trim() && !confirm("Das andere Feld ist nicht leer. Soll es durch die Übersetzung ersetzt werden?"))
            return;

        knopf.disabled = true;
        melden(kasten, "Wird übersetzt …", "secondary");
        try {
            const antwort = await fetch("/uebersetzer/text", {
                method: "POST",
                headers: { "Content-Type": "application/json" },
                body: JSON.stringify({ text: quelle.value, von: von, nach: nach })
            });
            if (antwort.status === 503) {
                dienstLaeuft = false;
                melden(kasten, "Die Übersetzung läuft auf dem Server gerade nicht.", "warning");
                return;
            }
            if (antwort.status === 429) {
                melden(kasten, "Zu viele Übersetzungen in kurzer Zeit. Bitte kurz warten.", "warning");
                return;
            }
            if (!antwort.ok) {
                melden(kasten, "Die Übersetzung hat nicht geklappt (Fehler " + antwort.status + ").", "warning");
                return;
            }
            const daten = await antwort.json();
            ziel.value = daten.text;
            ziel.dispatchEvent(new Event("input", { bubbles: true }));
            melden(kasten, daten.ueberEnglisch
                ? "Übersetzt – diese Richtung läuft über Englisch und ist dadurch etwas ungenauer. Bitte nachsehen."
                : "Übersetzt. Bitte kurz nachsehen, ob es passt.", "success");
        } catch (fehler) {
            melden(kasten, "Die Übersetzung war nicht erreichbar.", "warning");
        } finally {
            knopf.disabled = false;
        }
    }

    document.addEventListener("click", function (e) {
        const knopf = e.target.closest(".uebersetzen-knopf");
        if (!knopf) return;
        e.preventDefault();
        if (!dienstLaeuft) {
            melden(document.querySelector(knopf.dataset.hinweis), "Die Übersetzung läuft auf dem Server gerade nicht.", "warning");
            return;
        }
        uebersetzen(knopf);
    });
})();
