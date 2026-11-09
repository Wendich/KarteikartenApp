(() => {
    'use strict';
    const form = document.getElementById('gastkarten-form');
    if (!form) return;
    const el = id => document.getElementById('gastkarten-' + id);
    const schluessel = 'blueprinthub-gastkarten-v1';
    const maximum = 1000;
    let karten = [];
    let bearbeiten = null;
    let speicherFehler = false;

    const melden = (text, fehler = false) => {
        el('status').textContent = text;
        el('status').className = fehler ? 'text-danger fw-semibold' : 'text-success';
    };
    const gueltig = daten => Array.isArray(daten) && daten.length <= maximum &&
        daten.every(k => k && typeof k.frage === 'string' && k.frage.trim().length > 0 &&
            k.frage.length <= 300 && typeof k.antwort === 'string' &&
            k.antwort.trim().length > 0 && k.antwort.length <= 1500);

    function speichern(neu) {
        if (speicherFehler) {
            melden('Vorhandene Browserdaten konnten nicht gelesen werden. Sie werden nicht überschrieben. Prüfe die Browsereinstellungen und lade die Seite neu.', true);
            return false;
        }
        try {
            localStorage.setItem(schluessel, JSON.stringify(neu));
        } catch {
            melden('Speichern fehlgeschlagen: Browserspeicher gesperrt oder voll. Die Änderung wurde nicht gespeichert. Sichere vorhandene Karten per Download.', true);
            return false;
        }
        karten = neu;
        rendern();
        melden('In diesem Browser gespeichert. Bitte regelmäßig eine Sicherung herunterladen.');
        return true;
    }

    function zuruecksetzen() {
        bearbeiten = null;
        form.reset();
        el('formtitel').textContent = 'Neue Karte';
        el('abbrechen').classList.add('d-none');
    }

    function knopf(text, klasse, aktion) {
        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'btn btn-sm ' + klasse;
        button.textContent = text;
        button.addEventListener('click', aktion);
        return button;
    }

    function rendern() {
        el('anzahl').textContent = String(karten.length);
        el('leer').classList.toggle('d-none', karten.length > 0);
        el('liste').replaceChildren();
        karten.forEach((karte, index) => {
            const spalte = document.createElement('div');
            spalte.className = 'col-md-6 col-xl-4';
            const artikel = document.createElement('article');
            artikel.className = 'card h-100';
            const inhalt = document.createElement('div');
            inhalt.className = 'card-body';
            const frage = document.createElement('h3');
            frage.className = 'h5 text-break';
            frage.style.whiteSpace = 'pre-wrap';
            frage.textContent = karte.frage;
            const antwort = document.createElement('p');
            antwort.className = 'text-break d-none';
            antwort.style.whiteSpace = 'pre-wrap';
            antwort.textContent = karte.antwort;
            const aktionen = document.createElement('div');
            aktionen.className = 'd-flex flex-wrap gap-2';
            const zeigen = knopf('Antwort zeigen', 'btn-outline-primary', () => {
                const offen = !antwort.classList.toggle('d-none');
                zeigen.textContent = offen ? 'Antwort verbergen' : 'Antwort zeigen';
                zeigen.setAttribute('aria-expanded', String(offen));
            });
            zeigen.setAttribute('aria-expanded', 'false');
            aktionen.append(zeigen,
                knopf('Bearbeiten', 'btn-outline-secondary', () => {
                    bearbeiten = index;
                    el('frage').value = karte.frage;
                    el('antwort').value = karte.antwort;
                    el('formtitel').textContent = 'Karte bearbeiten';
                    el('abbrechen').classList.remove('d-none');
                    el('frage').focus();
                }),
                knopf('Löschen', 'btn-outline-danger', () => {
                    if (!confirm('Diese Karte wirklich löschen?')) return;
                    if (speichern(karten.filter((_, i) => i !== index))) zuruecksetzen();
                }));
            inhalt.append(frage, antwort, aktionen);
            artikel.append(inhalt);
            spalte.append(artikel);
            el('liste').append(spalte);
        });
    }

    form.addEventListener('submit', event => {
        event.preventDefault();
        const karte = { frage: el('frage').value.trim(), antwort: el('antwort').value.trim() };
        if (!gueltig([karte])) {
            melden('Bitte Frage (maximal 300 Zeichen) und Antwort (maximal 1.500 Zeichen) ausfüllen.', true);
            return;
        }
        if (bearbeiten === null && karten.length >= maximum) {
            melden('Maximal 1.000 lokale Karten möglich. Sichere deine Karten oder nutze ein Konto.', true);
            return;
        }
        const neu = karten.slice();
        if (bearbeiten === null) neu.push(karte);
        else neu[bearbeiten] = karte;
        if (speichern(neu)) {
            zuruecksetzen();
            el('frage').focus();
        }
    });
    el('abbrechen').addEventListener('click', zuruecksetzen);
    el('alle-loeschen').addEventListener('click', () => {
        if (confirm('Alle lokalen Karten endgültig löschen? Lade vorher eine Sicherung herunter.')) {
            if (speichern([])) zuruecksetzen();
        }
    });
    el('export').addEventListener('click', () => {
        const url = URL.createObjectURL(new Blob([JSON.stringify(karten, null, 2)], { type: 'application/json' }));
        const link = document.createElement('a');
        link.href = url;
        link.download = 'blueprinthub-karteikarten.json';
        link.click();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
    });
    el('import').addEventListener('change', async event => {
        const datei = event.target.files[0];
        if (!datei) return;
        try {
            if (datei.size > 8 * 1024 * 1024) throw new Error('Die Sicherung darf höchstens 8 MB groß sein.');
            let daten;
            try {
                daten = JSON.parse(await datei.text());
            } catch {
                throw new Error('Die Datei enthält keine lesbare JSON-Sicherung.');
            }
            if (!gueltig(daten)) throw new Error('Ungültige Sicherung: maximal 1.000 Karten mit Frage und Antwort erwartet.');
            if (karten.length && !confirm('Die Sicherung ersetzt alle lokalen Karten. Fortfahren?')) return;
            if (speichern(daten.map(k => ({ frage: k.frage.trim(), antwort: k.antwort.trim() })))) zuruecksetzen();
        } catch (error) {
            melden(error.message, true);
        } finally {
            event.target.value = '';
        }
    });

    window.addEventListener('storage', event => {
        if (event.key !== schluessel && event.key !== null) return;
        speicherFehler = true;
        form.querySelector('button[type="submit"]').disabled = true;
        melden('Die lokalen Karten wurden in einem anderen Tab geändert oder gelöscht. Lade diese Seite neu, bevor du weiterarbeitest; ungespeicherten Text vorher kopieren.', true);
    });
    try {
        const daten = JSON.parse(localStorage.getItem(schluessel) || '[]');
        if (!gueltig(daten)) throw new Error('Ungültige gespeicherte Karten.');
        karten = daten;
        rendern();
        melden('Lokale Karten geladen. Die Karten werden nicht an den Server gesendet.');
    } catch {
        speicherFehler = true;
        rendern();
        melden('Browserdaten konnten nicht gelesen werden. Vorhandene Daten werden nicht überschrieben. Prüfe deine Browsereinstellungen und lade die Seite neu.', true);
    }
})();
