// Speichert API-Schlüssel nur im Browser (localStorage), getrennt pro Benutzerkonto.
// Der Server bekommt einen Schlüssel nur dann, wenn "Auf Server speichern" aktiv ist
// oder er für genau eine Anfrage mitgeschickt wird (Chat, KI-Notiz).
(function () {
    var user = document.body.getAttribute('data-user') || '';

    function name(n) { return 'kk.' + user + '.' + n; }

    window.KkKeys = {
        name: name,
        get: function (n) {
            try { return localStorage.getItem(name(n)) || ''; } catch (e) { return ''; }
        },
        set: function (n, wert) {
            try {
                if (wert) localStorage.setItem(name(n), wert);
                else localStorage.removeItem(name(n));
            } catch (e) { }
        }
    };

    // Chat und KI-Notiz: Schlüssel des gewählten Zugangs beim Absenden mitsenden.
    document.querySelectorAll('form').forEach(function (form) {
        var profil = form.querySelector('[name="ProfilId"]');
        var feld = form.querySelector('[name="ClientApiKey"]');
        if (!profil || !feld) return;
        form.addEventListener('submit', function () {
            feld.value = window.KkKeys.get('profil.' + profil.value);
            var web = form.querySelector('[name="ClientWebSucheKey"]');
            if (web) web.value = window.KkKeys.get('websuche');
        });
    });
})();
