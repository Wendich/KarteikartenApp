// Vorlesen per Browser-Sprachausgabe (SpeechSynthesis) – kein Server, keine Kosten.
(function () {
    if (!("speechSynthesis" in window)) {
        document.querySelectorAll(".vorlesen-knopf").forEach(b => b.classList.add("d-none"));
        return;
    }
    function sprechen(text, sprache, knopf) {
        const ss = window.speechSynthesis;
        const lief = ss.speaking;
        ss.cancel();
        if (lief && knopf && knopf.dataset.aktiv) { knopf.dataset.aktiv = ""; return; }
        if (!text || !text.trim()) return;
        const u = new SpeechSynthesisUtterance(text);
        u.lang = sprache || document.documentElement.lang || "de";
        u.onerror = ev => { if (ev.error !== "canceled" && ev.error !== "interrupted") alert(ev.error === "synthesis-unavailable" || ev.error === "language-unavailable" ? "Vorlesen nicht möglich: Dein Browser hat keine passende Sprachausgabe-Stimme." : "Vorlesen fehlgeschlagen: " + ev.error); };
        if (knopf) {
            knopf.dataset.aktiv = "1";
            u.onend = () => { knopf.dataset.aktiv = ""; };
        }
        ss.speak(u);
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
