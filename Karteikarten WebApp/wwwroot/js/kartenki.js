// KI-Karteikarten: Während Qwen arbeitet, den Knopf sperren und einen Hinweis zeigen,
// und den Chatverlauf ans Ende scrollen.
(function () {
    var chat = document.getElementById('kk-chat');
    if (chat) {
        chat.addEventListener('submit', function () {
            var knopf = document.getElementById('kk-senden');
            var warten = document.getElementById('kk-warten');
            if (knopf) knopf.disabled = true;
            if (warten) warten.classList.remove('d-none');
        });
    }

    var verlauf = document.getElementById('kk-verlauf');
    var vorschau = document.getElementById('kk-speichern');
    if (vorschau) {
        vorschau.scrollIntoView({ block: 'nearest' });
    } else if (verlauf) {
        verlauf.scrollIntoView({ block: 'end' });
    }
})();
