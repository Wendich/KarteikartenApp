// KI-Karteikarten: Während Qwen arbeitet, den Knopf sperren und einen Hinweis zeigen,
// und den Chatverlauf ans Ende scrollen. Gilt für jedes Formular mit der Klasse „kk-chat-form“
// (Seite /kartenki und Reiter „KI-Karteikarten“ beim Anlegen eines Stapels).
(function () {
    document.querySelectorAll('form.kk-chat-form').forEach(function (formular) {
        if (formular.dataset.kkBereit) return;
        formular.dataset.kkBereit = '1';
        formular.addEventListener('submit', function () {
            var knopf = formular.querySelector('[data-kk-knopf]');
            var warten = formular.querySelector('[data-kk-warten]');
            if (knopf) knopf.disabled = true;
            if (warten) warten.classList.remove('d-none');
        });
    });

    // Hintergrund-Auftrag: alle 2 Sekunden nachfragen, neue Karten live anzeigen,
    // bei Fertig das Ergebnis abholen. „Abbrechen“ stoppt die KI, bisherige Karten bleiben.
    var abholen = document.getElementById('kk-abholen');
    if (abholen) {
        var beginn = Date.now();
        var zeit = document.getElementById('kk-zeit');
        var anzahl = document.getElementById('kk-live-anzahl');
        var tabelle = document.getElementById('kk-live');
        var url = abholen.getAttribute('data-stand-url');
        var gezeigt = 0;
        var uhr = setInterval(function () {
            var s = Math.round((Date.now() - beginn) / 1000);
            if (zeit) zeit.textContent = '(' + Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0') + ')';
        }, 1000);
        var zeile = function (nr, vorne, hinten) {
            var tr = document.createElement('tr');
            [String(nr), vorne, hinten].forEach(function (t, i) {
                var td = document.createElement('td');
                td.textContent = t;
                if (i === 0) td.className = 'text-muted';
                tr.appendChild(td);
            });
            tabelle.appendChild(tr);
        };
        var fragen = function () {
            fetch(url + '&ab=' + gezeigt, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                .then(function (r) { return r.ok ? r.json() : { stand: 'laeuft', karten: [] }; })
                .then(function (d) {
                    var schritt = document.getElementById('kk-schritt');
                    if (schritt && d.schritt) schritt.textContent = d.schritt;
                    (d.karten || []).forEach(function (k) { gezeigt++; if (tabelle) zeile(gezeigt, k.v, k.r); });
                    if (anzahl) anzahl.textContent = String(gezeigt);
                    if (d.stand === 'laeuft') { setTimeout(fragen, 2000); return; }
                    clearInterval(uhr);
                    abholen.submit();
                })
                .catch(function () { setTimeout(fragen, 5000); });
        };
        setTimeout(fragen, 1000);

        var abbrechen = document.getElementById('kk-abbrechen');
        if (abbrechen) {
            abbrechen.addEventListener('click', function () {
                abbrechen.disabled = true;
                abbrechen.textContent = 'Wird abgebrochen …';
                var daten = new FormData(abholen);
                fetch(abholen.getAttribute('data-abbrechen-url'), { method: 'POST', body: daten, credentials: 'same-origin' })
                    .catch(function () { abbrechen.disabled = false; });
            });
        }
    }

    var verlauf = document.getElementById('kk-verlauf');
    var vorschau = document.getElementById('kk-speichern');
    if (vorschau) {
        vorschau.scrollIntoView({ block: 'nearest' });
    } else if (verlauf) {
        verlauf.scrollIntoView({ block: 'end' });
    }
})();
