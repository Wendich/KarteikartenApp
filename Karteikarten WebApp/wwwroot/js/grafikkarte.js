// Das Band „Wofür wird die Grafikkarte gerade benutzt?“ – auf jedem Reiter, der KI benutzt.
//
// Der Server hat eine einzige Radeon VII mit 16 GB. Darauf passt entweder das Sprachmodell
// (LibreChat, KI-Karteikarten, Notiz-KI) oder die Musikerzeugung – nie beides. Ohne diesen
// Hinweis wundert sich jeder, warum ein Chat gerade wartet.
//
// Den ersten Stand liefert der Server mit der Seite (Pages/Shared/_Grafikkarte.cshtml), damit
// nichts flackert; hier wird nur nachgeführt. Im Hintergrund wird nicht gefragt – ein Reiter,
// den niemand ansieht, muss den Server nicht beschäftigen.
(function () {
    var band = document.getElementById('grafikkarte-band');
    if (!band) return;

    var symbol = document.getElementById('grafikkarte-symbol');
    var titel = document.getElementById('grafikkarte-titel');
    var text = document.getElementById('grafikkarte-text');
    var vram = document.getElementById('grafikkarte-vram');
    var vramBalken = document.getElementById('grafikkarte-vram-balken');
    var vramInnen = document.getElementById('grafikkarte-vram-balken-innen');
    var balken = document.getElementById('grafikkarte-balken');
    var innen = document.getElementById('grafikkarte-balken-innen');

    var farben = {
        musik: 'alert-primary',
        uebergabe: 'alert-warning',
        wechsel: 'alert-warning',
        frei: 'alert-light',
        sprachmodell: 'alert-secondary'
    };
    var alleFarben = ['alert-primary', 'alert-warning', 'alert-light', 'alert-secondary'];
    var takt = null;

    function zeigen(stand) {
        if (!stand || !stand.zustand) return;
        band.dataset.zustand = stand.zustand;
        alleFarben.forEach(function (f) { band.classList.remove(f); });
        band.classList.add(farben[stand.zustand] || 'alert-secondary');
        if (symbol) symbol.textContent = stand.symbol || '';
        if (titel) titel.textContent = stand.titel || '';
        if (text) text.textContent = stand.text || '';
        // Den Satz schreibt der Server (Services/Grafikkarte.cs), damit Seite und
        // Nachfuehrung nicht zweimal dasselbe formatieren.
        if (vram) vram.textContent = stand.vramText || '';
        var vramProzent = typeof stand.vramProzent === 'number' ? stand.vramProzent : -1;
        if (vramBalken) {
            vramBalken.classList.toggle('d-none', vramProzent < 0);
            if (stand.vramText) vramBalken.setAttribute('aria-label', stand.vramText);
        }
        if (vramInnen && vramProzent >= 0) vramInnen.style.width = vramProzent + '%';
        var prozent = typeof stand.prozent === 'number' ? stand.prozent : -1;
        if (balken) balken.classList.toggle('d-none', prozent < 0);
        if (innen && prozent >= 0) {
            innen.style.width = prozent + '%';
            innen.setAttribute('aria-valuenow', String(prozent));
        }
    }

    function holen() {
        fetch('/grafikkarte/stand', { headers: { 'Accept': 'application/json' } })
            .then(function (a) { return a.ok ? a.json() : null; })
            .then(zeigen)
            .catch(function () { /* beim nächsten Takt wieder */ });
    }

    function takten(an) {
        if (takt) { clearInterval(takt); takt = null; }
        if (an) { holen(); takt = setInterval(holen, 5000); }
    }

    document.addEventListener('visibilitychange', function () { takten(!document.hidden); });
    window.addEventListener('pagehide', function () { takten(false); });
    takten(!document.hidden);

    // Die Musikseite stößt eine Abfrage an, sobald sich dort etwas tut.
    window.grafikkarteJetzt = holen;
})();
