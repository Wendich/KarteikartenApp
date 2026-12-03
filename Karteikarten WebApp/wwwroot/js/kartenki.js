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

    // Hintergrund-Auftrag: alle 5 Sekunden nachfragen, bei Fertig das Ergebnis abholen.
    var abholen = document.getElementById('kk-abholen');
    if (abholen) {
        var beginn = Date.now();
        var zeit = document.getElementById('kk-zeit');
        var url = abholen.getAttribute('data-stand-url');
        var uhr = setInterval(function () {
            var s = Math.round((Date.now() - beginn) / 1000);
            if (zeit) zeit.textContent = '(' + Math.floor(s / 60) + ':' + String(s % 60).padStart(2, '0') + ')';
        }, 1000);
        var fragen = function () {
            fetch(url, { credentials: 'same-origin', headers: { 'Accept': 'application/json' } })
                .then(function (r) { return r.ok ? r.json() : { stand: 'laeuft' }; })
                .then(function (d) {
                    if (d.stand === 'laeuft') { setTimeout(fragen, 5000); return; }
                    clearInterval(uhr);
                    abholen.submit();
                })
                .catch(function () { setTimeout(fragen, 10000); });
        };
        setTimeout(fragen, 3000);
    }

    var verlauf = document.getElementById('kk-verlauf');
    var vorschau = document.getElementById('kk-speichern');
    if (vorschau) {
        vorschau.scrollIntoView({ block: 'nearest' });
    } else if (verlauf) {
        verlauf.scrollIntoView({ block: 'end' });
    }
})();
