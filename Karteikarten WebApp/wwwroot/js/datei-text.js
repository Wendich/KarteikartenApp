// Liest .txt/.md/.pdf lokal im Browser und trägt den Text ins Textfeld ein.
(function () {
    const eingabe = document.getElementById("datei-text");
    const feld = document.getElementById("Text");
    const status = document.getElementById("datei-status");
    if (!eingabe || !feld) return;

    const laden = src => new Promise((ok, fehler) => {
        const s = document.createElement("script");
        s.src = src; s.onload = ok; s.onerror = fehler;
        document.head.appendChild(s);
    });

    async function pdfText(datei) {
        if (!window.pdfjsLib) {
            await laden("/lib/pdfjs/pdf.min.js");
            await laden("/lib/pdfjs/pdf.worker.min.js");
        }
        const pdf = await pdfjsLib.getDocument({ data: await datei.arrayBuffer() }).promise;
        const seiten = [];
        for (let i = 1; i <= pdf.numPages; i++) {
            const inhalt = await (await pdf.getPage(i)).getTextContent();
            seiten.push(inhalt.items.map(x => x.str + (x.hasEOL ? "\n" : "")).join(" "));
        }
        return seiten.join("\n\n");
    }

    eingabe.addEventListener("change", async () => {
        const datei = eingabe.files[0];
        if (!datei) return;
        status.textContent = "Lese Datei …";
        try {
            const istPdf = /\.pdf$/i.test(datei.name) || datei.type === "application/pdf";
            let text = istPdf ? await pdfText(datei) : await datei.text();
            text = text.replace(/[ \t]+\n/g, "\n").trim();
            if (!text) { status.textContent = "In der Datei wurde kein Text gefunden (gescanntes PDF?)."; return; }
            const max = parseInt(feld.getAttribute("maxlength"), 10) || 20000;
            const gekuerzt = text.length > max;
            feld.value = text.slice(0, max);
            status.textContent = gekuerzt
                ? "Text auf " + max + " Zeichen gekürzt."
                : text.length + " Zeichen übernommen.";
        } catch {
            status.textContent = "Die Datei konnte nicht gelesen werden.";
        }
    });
})();
