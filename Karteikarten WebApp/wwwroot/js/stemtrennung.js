// Seite /stemtrennung: Modellauswahl für die Spurtrennung (Stems).
// Je nach gewähltem Modell ändern sich die Spuren in der Ausgabe, der Startbefehl und das
// Schreibtisch-Symbol. Die Daten je Modell stehen als data-Attribute an den Auswahlknöpfen
// (Pages/Stemtrennung/Index.cshtml), die Textvorlagen in data-vorlage am Befehlskasten.
(function () {
    var wahl = document.getElementById('stem-wahl');
    if (!wahl) return;

    var hinweis = document.getElementById('stem-hinweis');
    var dauer = document.getElementById('stem-dauer');
    var ausgabe = document.getElementById('stem-ausgabe');
    var ausgabeModell = document.getElementById('stem-ausgabe-modell');
    var starten = document.getElementById('stem-starten');
    var symbol = document.getElementById('stem-symbol');

    function einsetzen(vorlage, modell) {
        return (vorlage || '')
            .split('{DATEI}').join(modell.value)
            .split('{KURZ}').join(modell.getAttribute('data-kurz'))
            .split('{SLUG}').join(modell.getAttribute('data-slug'));
    }

    function zeigen() {
        var modell = wahl.querySelector('input[name="stem-modell"]:checked');
        if (!modell) return;

        if (hinweis) hinweis.textContent = modell.getAttribute('data-hinweis') || '';
        if (dauer) dauer.textContent = modell.getAttribute('data-dauer') || '';
        if (ausgabeModell) ausgabeModell.textContent = modell.getAttribute('data-kurz') || '';

        if (ausgabe) {
            while (ausgabe.firstChild) ausgabe.removeChild(ausgabe.firstChild);
            (modell.getAttribute('data-spuren') || '').split(';').forEach(function (spur) {
                if (!spur) return;
                var punkt = document.createElement('li');
                punkt.textContent = spur;
                ausgabe.appendChild(punkt);
            });
        }

        [starten, symbol].forEach(function (kasten) {
            if (kasten && kasten.getAttribute('data-vorlage'))
                kasten.textContent = einsetzen(kasten.getAttribute('data-vorlage'), modell);
        });
    }

    wahl.addEventListener('change', zeigen);
    zeigen();
})();
