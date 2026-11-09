// Passwort anzeigen/verbergen: kleiner Schalter an jedem Passwortfeld.
(function () {
    document.querySelectorAll('input[type="password"]').forEach(function (feld) {
        if (feld.closest('.passwort-feld')) return;

        var huelle = document.createElement('div');
        huelle.className = 'passwort-feld';
        feld.parentNode.insertBefore(huelle, feld);
        huelle.appendChild(feld);

        var knopf = document.createElement('button');
        knopf.type = 'button';
        knopf.className = 'passwort-anzeigen';
        huelle.appendChild(knopf);

        function setze(sichtbar) {
            feld.type = sichtbar ? 'text' : 'password';
            knopf.textContent = sichtbar ? '🙈' : '👁';
            knopf.setAttribute('aria-pressed', sichtbar ? 'true' : 'false');
            knopf.setAttribute('aria-label', sichtbar ? 'Passwort verbergen' : 'Passwort anzeigen');
            knopf.title = sichtbar ? 'Passwort verbergen' : 'Passwort anzeigen';
        }

        knopf.addEventListener('click', function () {
            setze(feld.type === 'password');
            feld.focus();
        });
        // Vor dem Absenden wieder verbergen, damit nichts sichtbar im Browser-Verlauf stehen bleibt.
        if (feld.form) feld.form.addEventListener('submit', function () { setze(false); });
        setze(false);
    });
})();
