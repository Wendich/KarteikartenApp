// ### AUSBAUSTAND 2026-10-24-A (Bilder, Umdreh-Animation, Scroll-Fix) ###
// Bitte Details unter https://learn.microsoft.com/aspnet/core/client-side/bundling-and-minification
// nachlesen.
console.log('Karteikarten-App: Ausbaustand 2026-10-24-A geladen');

// Design-Knopf: jeder Klick wechselt zum nächsten Design – dunkel, dann die Hintergrundfarben
// aus BH_FARBEN (_Layout.cshtml). Einen hellen (weißen) Modus gibt es nicht mehr; Standard ist „Blau“.
// Auswahl browserweit merken. „karteikarten-theme“ bleibt light/dark (je nach Farbe),
// damit eingebettete Seiten (Taschenrechner) passend mitwechseln.
(function () {
    var knopf = document.getElementById('theme-toggle');
    if (!knopf) return;

    var wurzel = document.documentElement;
    var farben = window.BH_FARBEN || [];
    var designs = [{ id: 'dark', name: 'Dunkel', symbol: '🌙' }]
        .concat(farben.map(function (f) { return { id: f.id, name: f.name, symbol: '🎨' }; }));

    function aktuell() {
        // Die gerade angezeigte Farbe steht im Stil der Seite (gesetzt von BH_FARBE_ANWENDEN).
        var farbe = wurzel.style.getPropertyValue('--seiten-farbe').replace('#', '').trim();
        if (farbe && farben.some(function (f) { return f.id === farbe; })) return farbe;
        return 'dark';
    }

    function aktualisiereKnopf() {
        var i = designs.findIndex(function (d) { return d.id === aktuell(); });
        var jetzt = designs[Math.max(0, i)];
        var naechstes = designs[(Math.max(0, i) + 1) % designs.length];
        knopf.textContent = jetzt.symbol;
        knopf.setAttribute('data-design', jetzt.id);
        knopf.title = 'Design: ' + jetzt.name + ' – klicken für ' + naechstes.name;
        knopf.setAttribute('aria-label', knopf.title);
    }

    knopf.addEventListener('click', function () {
        var i = designs.findIndex(function (d) { return d.id === aktuell(); });
        var neu = designs[(Math.max(0, i) + 1) % designs.length];
        var thema;
        if (neu.id === 'dark') {
            window.BH_FARBE_ANWENDEN && window.BH_FARBE_ANWENDEN(null);
            thema = 'dark';
            wurzel.setAttribute('data-bs-theme', thema);
        } else {
            thema = window.BH_FARBE_ANWENDEN(neu.id);
        }
        try {
            localStorage.setItem('karteikarten-theme', thema);
            if (neu.id === 'dark') localStorage.removeItem('karteikarten-farbe');
            else localStorage.setItem('karteikarten-farbe', neu.id);
        } catch (e) { /* Die Umschaltung bleibt auch ohne Speicher verfügbar. */ }
        aktualisiereKnopf();
    });

    aktualisiereKnopf();
})();

// Nachricht in die Zwischenablage kopieren (Button neben jeder Chat-Nachricht).
function kopiereNachricht(btn) {
    var box = btn.closest('.nachricht');
    var inhalt = box ? box.querySelector('.inhalt') : null;
    var text = inhalt ? inhalt.textContent : '';

    if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(function () {
            var orig = btn.textContent;
            btn.textContent = '✓ Kopiert';
            setTimeout(function () {
                btn.textContent = orig;
            }, 1500);
        }).catch(function () {
            fallbackKopieren(text, btn);
        });
    } else {
        fallbackKopieren(text, btn);
    }
}

function fallbackKopieren(text, btn) {
    var ta = document.createElement('textarea');
    ta.value = text;
    ta.style.position = 'fixed';
    ta.style.opacity = '0';
    document.body.appendChild(ta);
    ta.select();
    try {
        document.execCommand('copy');
    } catch (e) { /* ignorieren */ }
    document.body.removeChild(ta);
}

// Modell-Auswahl als Reiter unter der Schreibezeile im AI-Chat.
(function () {
    var hidden = document.getElementById('ProfilId');
    var modelSelect = document.getElementById('ModellSelect');
    var tabs = document.querySelectorAll('.modell-tab');
    if (!hidden || tabs.length === 0) return;

    function setModelSelect(value) {
        if (!modelSelect || !value) return;
        var opt = Array.prototype.find.call(modelSelect.options, function (o) { return o.value === value; });
        if (!opt) {
            opt = document.createElement('option');
            opt.value = value;
            opt.textContent = value;
            modelSelect.appendChild(opt);
        }
        modelSelect.value = value;
    }

    function aktiviere(id) {
        hidden.value = id;
        tabs.forEach(function (t) {
            var aktiv = t.getAttribute('data-profil') === String(id);
            t.classList.toggle('aktiv', aktiv);
            if (aktiv) setModelSelect(t.getAttribute('data-model'));
        });
    }

    tabs.forEach(function (t) {
        t.addEventListener('click', function () {
            aktiviere(t.getAttribute('data-profil'));
        });
    });
})();

// Enter = Senden im AI-Chat (Shift+Enter für Zeilenumbruch).
(function () {
    var textarea = document.getElementById('NeueNachricht');
    if (!textarea) return;

    textarea.addEventListener('keydown', function (e) {
        if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) {
            e.preventDefault();
            var form = textarea.closest('form');
            if (form) form.requestSubmit();
        }
    });
})();

// Chat (AI + Community): unten bleiben statt zum Seitenanfang zu springen.
//
// Die eigentliche Lösung steckt im CSS: Die Liste .nachrichten ist als
// "flex-direction: column-reverse" aufgebaut und die neueste Nachricht steht
// im HTML zuerst. Dadurch liegt der Scroll-Nullpunkt unten – der Browser zeigt
// nach jedem Neuladen von sich aus das Ende an, ganz ohne JavaScript.
// Dieser Block ist nur noch ein Sicherheitsnetz (z. B. wenn ein alter Stand
// des Stylesheets im Browser-Cache liegt).
(function () {
    var box = document.querySelector('.nachrichten');
    if (!box) return;

    // Browser daran hindern, eine alte Scroll-Position wiederherzustellen.
    if ('scrollRestoration' in history) history.scrollRestoration = 'manual';

    function nachUnten() {
        // Bei column-reverse ist 0 das untere Ende, sonst scrollHeight.
        var umgekehrt = window.getComputedStyle(box).flexDirection === 'column-reverse';
        box.scrollTop = umgekehrt ? 0 : box.scrollHeight;
    }

    function fertig() {
        nachUnten();
        // Nachgeladene Bilder (Bildersuche) verschieben die Liste nachträglich.
        setTimeout(nachUnten, 100);
        setTimeout(nachUnten, 500);

        var bilder = box.querySelectorAll('img');
        for (var i = 0; i < bilder.length; i++) {
            if (!bilder[i].complete) {
                bilder[i].addEventListener('load', nachUnten);
                bilder[i].addEventListener('error', nachUnten);
            }
        }
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', fertig);
    } else {
        fertig();
    }
    window.addEventListener('load', fertig);
})();

// Lernmodus: Karteikarte umdrehen (Animation statt Seiten-Neuladen).
// Die Karte lässt sich beliebig oft hin- und herdrehen.
//
// Zwei getrennte Klassen steuern das:
//   .aufgedeckt    – wechselt bei jedem Umdrehen (steuert nur die Drehung)
//   .schon-gesehen – wird beim ersten Umdrehen gesetzt und bleibt stehen.
//                    Dadurch verschwinden die Einstufen-Knöpfe nicht wieder,
//                    wenn man noch einmal auf die Frageseite zurückdreht.
//
// Ohne JavaScript bleibt der Knopf ein normales Formular und der Server
// liefert die aufgedeckte Karte – dann eben ohne Animation.
(function () {
    var bereich = document.querySelector('.lern-bereich');
    // Die öffentliche Stapel-Seite hat ein eigenes Skript (sonst würde die Karte doppelt gedreht).
    if (!bereich || bereich.id === 'oe-bereich') return;

    var karte = bereich.querySelector('.karte-innen');

    function umdrehen() {
        // toggle statt add – sonst wäre die Karte nur einmal drehbar.
        bereich.classList.toggle('aufgedeckt');
        bereich.classList.add('schon-gesehen');

        if (karte) {
            var zeigtAntwort = bereich.classList.contains('aufgedeckt');
            karte.setAttribute('aria-pressed', zeigtAntwort ? 'true' : 'false');
            karte.setAttribute('title', zeigtAntwort ? 'Antippen: zurück zur Frage' : 'Antippen: Antwort zeigen');
        }
    }

    var knopf = bereich.querySelector('.btn-aufdecken');
    if (knopf) {
        knopf.addEventListener('click', function (e) {
            e.preventDefault();   // kein Server-Rundweg nötig
            umdrehen();
        });
    }

    if (karte) {
        karte.addEventListener('click', umdrehen);

        // Mit der Tastatur bedienbar machen (Tab + Enter/Leertaste).
        karte.setAttribute('role', 'button');
        karte.setAttribute('tabindex', '0');
        karte.setAttribute('aria-pressed', bereich.classList.contains('aufgedeckt') ? 'true' : 'false');
        karte.addEventListener('keydown', function (e) {
            if (e.key === 'Enter' || e.code === 'Space' || e.key === ' ') {
                e.preventDefault();
                umdrehen();
            }
        });
    }

    // Tasten 1–4 bewerten die Karte, sobald sie aufgedeckt wurde.
    document.addEventListener('keydown', function (e) {
        if (!bereich.classList.contains('schon-gesehen')) return;
        var tag = document.activeElement ? document.activeElement.tagName : '';
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') return;
        var b = bereich.querySelector('[data-taste="' + e.key + '"]');
        if (b) { e.preventDefault(); b.click(); }
    });

    // Leertaste dreht die Karte um – außer man tippt gerade in ein Feld oder
    // hat die Karte selbst im Fokus (sonst würde sie sich doppelt drehen).
    document.addEventListener('keydown', function (e) {
        if (e.code !== 'Space' && e.key !== ' ') return;

        var ziel = document.activeElement;
        if (ziel === karte) return;

        var tag = ziel ? ziel.tagName : '';
        if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT' || tag === 'BUTTON') return;
        if (ziel && ziel.isContentEditable) return;

        e.preventDefault();
        umdrehen();
    });
})();

// Karten-Bilder auf Karteikartenformat (3:2) bringen, bevor sie hochgeladen
// werden. Das Zuschneiden/Einpassen macht der Browser über ein Canvas; das
// Ergebnis landet als Daten-URL in einem versteckten Feld und wird serverseitig
// gespeichert. Ohne JavaScript wird einfach die Originaldatei hochgeladen.
(function () {
    var ZIEL_BREITE = 1200;   // 3:2 – klassisches Karteikartenformat
    var ZIEL_HOEHE = 800;
    var QUALITAET = 0.85;

    var felder = document.querySelectorAll('[data-bild-feld]');
    if (felder.length === 0) return;

    Array.prototype.forEach.call(felder, function (feld) {
        var datei = feld.querySelector('[data-bild-datei]');
        var modus = feld.querySelector('[data-bild-modus]');
        var daten = feld.querySelector('[data-bild-daten]');
        var rahmen = feld.querySelector('[data-bild-rahmen]');
        var vorschau = feld.querySelector('[data-bild-vorschau]');
        if (!datei || !daten || !vorschau) return;

        function zeige(quelle) {
            vorschau.src = quelle;
            if (rahmen) rahmen.classList.remove('d-none');
        }

        function verstecke() {
            vorschau.removeAttribute('src');
            if (rahmen) rahmen.classList.add('d-none');
        }

        function verarbeite() {
            var f = datei.files && datei.files[0];
            if (!f) {
                daten.value = '';
                verstecke();
                return;
            }

            var art = modus ? modus.value : 'contain';
            if (art === 'original') {
                daten.value = '';           // Server nimmt dann die Originaldatei
                zeige(URL.createObjectURL(f));
                return;
            }

            var bild = new Image();
            bild.onload = function () {
                try {
                    var flaeche = document.createElement('canvas');
                    flaeche.width = ZIEL_BREITE;
                    flaeche.height = ZIEL_HOEHE;

                    var stift = flaeche.getContext('2d');
                    stift.fillStyle = '#ffffff';   // JPEG kennt keine Transparenz
                    stift.fillRect(0, 0, ZIEL_BREITE, ZIEL_HOEHE);

                    // "cover" = formatfüllend (Ränder werden abgeschnitten),
                    // "contain" = ganz sichtbar (weiße Ränder bleiben).
                    var faktor = (art === 'cover')
                        ? Math.max(ZIEL_BREITE / bild.width, ZIEL_HOEHE / bild.height)
                        : Math.min(ZIEL_BREITE / bild.width, ZIEL_HOEHE / bild.height);

                    var breite = bild.width * faktor;
                    var hoehe = bild.height * faktor;
                    stift.drawImage(bild, (ZIEL_BREITE - breite) / 2, (ZIEL_HOEHE - hoehe) / 2, breite, hoehe);

                    var ergebnis = flaeche.toDataURL('image/jpeg', QUALITAET);
                    daten.value = ergebnis;
                    zeige(ergebnis);
                } catch (e) {
                    // z. B. zu wenig Speicher bei sehr großen Bildern
                    // → Originaldatei hochladen lassen.
                    daten.value = '';
                    zeige(URL.createObjectURL(f));
                } finally {
                    URL.revokeObjectURL(bild.src);
                }
            };

            bild.onerror = function () {
                daten.value = '';
                verstecke();
            };

            bild.src = URL.createObjectURL(f);
        }

        datei.addEventListener('change', verarbeite);
        if (modus) modus.addEventListener('change', verarbeite);
    });
})();

// ### AUSBAUSTAND 2026-10-25-A: Parameter-Panel im AI-Chat ###
(function () {
    var panel = document.getElementById('parameter-panel');
    if (!panel) return;

    // Auf-/Zugeklappt-Zustand merken.
    try {
        if (localStorage.getItem('parameterPanelOffen') === '1') panel.open = true;
        panel.addEventListener('toggle', function () {
            localStorage.setItem('parameterPanelOffen', panel.open ? '1' : '0');
        });
    } catch (e) { /* localStorage nicht verfügbar */ }

    // Regler <-> Zahlenfeld synchron halten.
    panel.querySelectorAll('.parameter-slider').forEach(function (regler) {
        var feld = document.getElementById(regler.getAttribute('data-ziel'));
        if (!feld) return;
        regler.addEventListener('input', function () { feld.value = regler.value; });
        feld.addEventListener('input', function () {
            var wert = parseFloat(feld.value.replace(',', '.'));
            if (!isNaN(wert)) regler.value = wert;
        });
    });

    // Vorlagen für den System-Prompt.
    var prompt = document.getElementById('SystemPrompt');
    panel.querySelectorAll('.vorlage-btn').forEach(function (b) {
        b.addEventListener('click', function () {
            if (prompt) prompt.value = b.getAttribute('data-vorlage') || '';
        });
    });

    // Standardwerte wiederherstellen.
    var reset = document.getElementById('parameter-zuruecksetzen');
    if (reset) {
        reset.addEventListener('click', function () {
            var aus = document.getElementById('denk-aus');
            if (aus) aus.checked = true;
            ['Temperatur', 'TopP'].forEach(function (id) {
                var f = document.getElementById(id);
                if (f) f.value = '';
            });
            var setze = function (id, wert) { var el = document.getElementById(id); if (el) el.value = wert; };
            setze('MaxTokens', '4096');
            setze('VerlaufLimit', '0');
            setze('Ausfuehrlichkeit', '');
        });
    }

    // Hinweis passend zum gewählten Modell.
    var hinweis = document.getElementById('parameter-hinweis');
    var modell = document.getElementById('ModellSelect');
    function aktualisiere() {
        if (!hinweis || !modell) return;
        var m = (modell.value || '').toLowerCase();
        if (m.indexOf('claude') === 0) {
            hinweis.textContent = 'Claude: Denkaufwand = Extended Thinking (Budget 1.024–32.000 Tokens). Bei aktivem Denken werden Temperatur und Top-P ignoriert.';
        } else if (/^o\d/.test(m) || m.indexOf('gpt-5') === 0) {
            hinweis.textContent = 'OpenAI-Reasoning-Modell: Denkaufwand = reasoning_effort. Temperatur und Top-P werden von diesem Modell nicht unterstützt.';
        } else {
            hinweis.textContent = 'Dieses Modell hat keine Denkfunktion – der Denkaufwand wird ignoriert. Temperatur und Top-P wirken.';
        }
    }
    if (modell) modell.addEventListener('change', aktualisiere);
    document.querySelectorAll('.modell-tab').forEach(function (t) {
        t.addEventListener('click', function () { setTimeout(aktualisiere, 0); });
    });
    aktualisiere();
})();

// Kopier-Knöpfe über Befehlskästen (z. B. Seite „Rhythmus-Separierung vom Gesang“).
// Der Knopf trägt data-kopieren="#id" und zeigt auf den Block mit dem Text.
// Kein Inline-Skript, damit die Content-Security-Policy nichts blocken muss.
document.addEventListener('click', function (ev) {
    var knopf = ev.target.closest ? ev.target.closest('[data-kopieren]') : null;
    if (!knopf) return;
    var ziel = document.querySelector(knopf.getAttribute('data-kopieren'));
    if (!ziel) return;
    var text = ziel.textContent;
    var zurueck = function () {
        var alt = knopf.textContent;
        knopf.textContent = '✓ Kopiert';
        setTimeout(function () { knopf.textContent = alt; }, 1500);
    };
    if (navigator.clipboard && navigator.clipboard.writeText) {
        navigator.clipboard.writeText(text).then(zurueck).catch(function () { fallbackKopieren(text, knopf); });
    } else {
        fallbackKopieren(text, knopf);
    }
});
