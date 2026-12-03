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

    var verlauf = document.getElementById('kk-verlauf');
    var vorschau = document.getElementById('kk-speichern');
    if (vorschau) {
        vorschau.scrollIntoView({ block: 'nearest' });
    } else if (verlauf) {
        verlauf.scrollIntoView({ block: 'end' });
    }
})();
