/*
 * Planbetrachter (Reiter „📐 Pläne“, Seite /plaene/betrachter).
 *
 * Zeigt ein Planblatt zum Hineinzoomen und Verschieben und blättert durch die Blätter und
 * Aufnahmen eines Hauses. Ohne Fremdbibliothek: Ein Bild in einem Kasten, verschoben und
 * vergrößert mit einer CSS-Transformation – das ist flüssig, weil der Browser es auf der
 * Grafikkarte macht, und es sind keine 200 KB Zusatzcode nötig.
 *
 * Die Blätter und Aufnahmen stehen als JSON in <script id="planDaten"> auf der Seite; die
 * Seite selbst kommt aus Pages/Plaene/Betrachter.cshtml.
 */
(function () {
    'use strict';

    const buehne = document.getElementById('planBuehne');
    const bild = document.getElementById('planBild');
    const datenFeld = document.getElementById('planDaten');
    if (!buehne || !bild || !datenFeld) return;

    let daten;
    try {
        daten = JSON.parse(datenFeld.textContent || '{}');
    } catch (fehler) {
        console.error('Planbetrachter: Die Bilddaten der Seite sind unlesbar.', fehler);
        return;
    }
    const blaetter = daten.blaetter || [];
    const fotos = daten.fotos || [];
    if (blaetter.length === 0) return;

    const standFeld = document.getElementById('planStand');
    const quelleFeld = document.getElementById('planQuelle');
    const ladeFeld = document.getElementById('planLaedt');
    const herunterladen = document.getElementById('planHerunterladen');

    const KLEINSTE = 0.05;
    const GROESSTE = 12;

    // Welches Bild gerade zu sehen ist: Art („blatt“ oder „foto“) und Platz in seiner Liste.
    let art = 'blatt';
    let platz = 0;
    // Darstellung: Maßstab und Verschiebung in Bildschirmpunkten.
    let masstab = 1, xVersatz = 0, yVersatz = 0;
    let eingepasst = true;

    // Beim ersten Aufbau steht schon ein Blatt im HTML – welches, verrät die Adresszeile.
    const ausAdresse = Number(new URLSearchParams(location.search).get('blatt') || '1');
    if (Number.isFinite(ausAdresse) && ausAdresse >= 1 && ausAdresse <= blaetter.length) {
        platz = ausAdresse - 1;
    }

    function liste() { return art === 'foto' ? fotos : blaetter; }
    function aktuell() { return liste()[platz]; }

    // ---------------------------------------------------------------- Darstellen

    function anwenden() {
        bild.style.transform = `translate(${xVersatz}px, ${yVersatz}px) scale(${masstab})`;
    }

    /** Maßstab, bei dem das ganze Bild in den Kasten passt. */
    function einpassMasstab() {
        const kasten = buehne.getBoundingClientRect();
        const b = bild.naturalWidth || 1, h = bild.naturalHeight || 1;
        if (!kasten.width || !kasten.height) return 1;
        return Math.min(kasten.width / b, kasten.height / h);
    }

    function einpassen() {
        masstab = einpassMasstab();
        const kasten = buehne.getBoundingClientRect();
        xVersatz = (kasten.width - bild.naturalWidth * masstab) / 2;
        yVersatz = (kasten.height - bild.naturalHeight * masstab) / 2;
        eingepasst = true;
        anwenden();
    }

    /**
     * Zoomt um einen festen Punkt des Kastens herum – der Punkt unter dem Mauszeiger soll
     * dort bleiben, wo er ist. Ohne das wandert beim Zoomen immer die Mitte weg.
     */
    function zoomen(faktor, punktX, punktY) {
        const neu = Math.min(GROESSTE, Math.max(KLEINSTE, masstab * faktor));
        if (neu === masstab) return;
        const kasten = buehne.getBoundingClientRect();
        const zx = punktX === undefined ? kasten.width / 2 : punktX;
        const zy = punktY === undefined ? kasten.height / 2 : punktY;
        xVersatz = zx - (zx - xVersatz) * (neu / masstab);
        yVersatz = zy - (zy - yVersatz) * (neu / masstab);
        masstab = neu;
        eingepasst = false;
        anwenden();
    }

    // ---------------------------------------------------------------- Bild wechseln

    function beschriftungSetzen() {
        const eintrag = aktuell();
        if (standFeld) standFeld.textContent = eintrag.text || '';
        if (quelleFeld && eintrag.quelle) {
            quelleFeld.href = eintrag.quelle;
            quelleFeld.textContent = art === 'foto'
                ? 'diese Aufnahme bei Wikimedia Commons'
                : 'dieses Blatt bei Wikimedia Commons';
        }
        if (herunterladen) {
            herunterladen.href = eintrag.gross;
            herunterladen.textContent = art === 'foto' ? '⬇ Aufnahme speichern' : '⬇ Blatt speichern';
        }
        bild.alt = eintrag.text || '';
    }

    function auswahlZeigen() {
        document.querySelectorAll('[data-plan-blatt]').forEach((knopf) => {
            knopf.classList.toggle('ausgewaehlt',
                art === 'blatt' && Number(knopf.dataset.planBlatt) === platz);
        });
        document.querySelectorAll('[data-plan-foto]').forEach((knopf) => {
            knopf.classList.toggle('ausgewaehlt',
                art === 'foto' && Number(knopf.dataset.planFoto) === platz);
        });
    }

    function adresseNachziehen() {
        // Nur bei Blättern: Ein Verweis auf „Blatt 7“ soll teilbar sein. Für Aufnahmen gibt
        // es keine eigene Adresse – sie gehören zum selben Haus.
        if (art !== 'blatt') return;
        const adresse = new URL(location.href);
        adresse.searchParams.set('blatt', String(platz + 1));
        history.replaceState(null, '', adresse.toString());
    }

    function zeigen(neueArt, neuerPlatz) {
        const ziel = neueArt === 'foto' ? fotos : blaetter;
        if (ziel.length === 0) return;
        art = neueArt;
        platz = (neuerPlatz + ziel.length) % ziel.length;
        const eintrag = aktuell();

        if (ladeFeld) ladeFeld.hidden = false;
        bild.src = eintrag.gross;
        beschriftungSetzen();
        auswahlZeigen();
        adresseNachziehen();
    }

    function blaettern(richtung) {
        zeigen(art, platz + richtung);
    }

    // ---------------------------------------------------------------- Bedienung

    bild.addEventListener('load', () => {
        if (ladeFeld) ladeFeld.hidden = true;
        einpassen();
    });
    bild.addEventListener('error', () => {
        if (ladeFeld) {
            ladeFeld.hidden = false;
            ladeFeld.textContent = 'Dieses Bild lässt sich nicht laden.';
        }
    });

    // Ziehen mit Maus und Finger über Zeigerereignisse – ein Weg für beides.
    let zieht = false, startX = 0, startY = 0, startVersatzX = 0, startVersatzY = 0;
    const zeiger = new Map();
    let fingerAbstand = 0;

    buehne.addEventListener('pointerdown', (e) => {
        zeiger.set(e.pointerId, { x: e.clientX, y: e.clientY });
        if (zeiger.size === 1) {
            zieht = true;
            startX = e.clientX; startY = e.clientY;
            startVersatzX = xVersatz; startVersatzY = yVersatz;
            buehne.setPointerCapture(e.pointerId);
            buehne.classList.add('zieht');
        } else if (zeiger.size === 2) {
            zieht = false;
            const [a, b] = [...zeiger.values()];
            fingerAbstand = Math.hypot(a.x - b.x, a.y - b.y);
        }
    });

    buehne.addEventListener('pointermove', (e) => {
        if (!zeiger.has(e.pointerId)) return;
        zeiger.set(e.pointerId, { x: e.clientX, y: e.clientY });

        if (zeiger.size === 2) {
            // Zwei Finger: Abstand steuert den Maßstab, Mitte den Zoompunkt.
            const [a, b] = [...zeiger.values()];
            const abstand = Math.hypot(a.x - b.x, a.y - b.y);
            if (fingerAbstand > 0 && abstand > 0) {
                const kasten = buehne.getBoundingClientRect();
                zoomen(abstand / fingerAbstand,
                    (a.x + b.x) / 2 - kasten.left, (a.y + b.y) / 2 - kasten.top);
            }
            fingerAbstand = abstand;
            e.preventDefault();
            return;
        }

        if (!zieht) return;
        xVersatz = startVersatzX + (e.clientX - startX);
        yVersatz = startVersatzY + (e.clientY - startY);
        eingepasst = false;
        anwenden();
        e.preventDefault();
    });

    function zeigerWeg(e) {
        zeiger.delete(e.pointerId);
        if (zeiger.size < 2) fingerAbstand = 0;
        if (zeiger.size === 0) {
            zieht = false;
            buehne.classList.remove('zieht');
        }
    }
    buehne.addEventListener('pointerup', zeigerWeg);
    buehne.addEventListener('pointercancel', zeigerWeg);
    buehne.addEventListener('pointerleave', zeigerWeg);

    buehne.addEventListener('wheel', (e) => {
        e.preventDefault();
        const kasten = buehne.getBoundingClientRect();
        // deltaMode 1 = zeilenweise (Firefox), sonst punktweise.
        const schritt = e.deltaMode === 1 ? e.deltaY * 16 : e.deltaY;
        zoomen(Math.exp(-schritt / 500), e.clientX - kasten.left, e.clientY - kasten.top);
    }, { passive: false });

    buehne.addEventListener('dblclick', (e) => {
        const kasten = buehne.getBoundingClientRect();
        if (eingepasst) zoomen(3, e.clientX - kasten.left, e.clientY - kasten.top);
        else einpassen();
    });

    document.querySelectorAll('[data-plan]').forEach((knopf) => {
        knopf.addEventListener('click', () => {
            switch (knopf.dataset.plan) {
                case 'zurueck': blaettern(-1); break;
                case 'weiter': blaettern(1); break;
                case 'kleiner': zoomen(1 / 1.4); break;
                case 'groesser': zoomen(1.4); break;
                case 'einpassen': einpassen(); break;
                case 'vollbild': vollbild(); break;
            }
        });
    });

    document.querySelectorAll('[data-plan-blatt]').forEach((knopf) => {
        knopf.addEventListener('click', () => zeigen('blatt', Number(knopf.dataset.planBlatt)));
    });
    document.querySelectorAll('[data-plan-foto]').forEach((knopf) => {
        knopf.addEventListener('click', () => zeigen('foto', Number(knopf.dataset.planFoto)));
    });

    function vollbild() {
        if (document.fullscreenElement) {
            document.exitFullscreen();
        } else if (buehne.requestFullscreen) {
            buehne.requestFullscreen().catch((fehler) => {
                console.warn('Planbetrachter: Vollbild geht hier nicht.', fehler);
            });
        }
    }
    document.addEventListener('fullscreenchange', () => {
        // Der Kasten hat jetzt eine andere Größe – neu einpassen, sonst klebt das Bild in
        // einer Ecke.
        window.setTimeout(einpassen, 50);
    });

    document.addEventListener('keydown', (e) => {
        // Nicht dazwischenfunken, während jemand in ein Feld schreibt.
        const ziel = e.target;
        if (ziel && (ziel.tagName === 'INPUT' || ziel.tagName === 'TEXTAREA' || ziel.isContentEditable)) return;
        if (e.ctrlKey || e.altKey || e.metaKey) return;

        switch (e.key) {
            case 'ArrowLeft': blaettern(-1); e.preventDefault(); break;
            case 'ArrowRight': blaettern(1); e.preventDefault(); break;
            case '+': case '=': zoomen(1.4); e.preventDefault(); break;
            case '-': case '_': zoomen(1 / 1.4); e.preventDefault(); break;
            case '0': einpassen(); e.preventDefault(); break;
            case 'f': case 'F': vollbild(); e.preventDefault(); break;
        }
    });

    let messUhr = 0;
    window.addEventListener('resize', () => {
        window.clearTimeout(messUhr);
        // Nur nachführen, solange niemand selbst gezoomt hat – sonst reißt man ihm die
        // Ansicht unter den Händen weg.
        messUhr = window.setTimeout(() => { if (eingepasst) einpassen(); }, 150);
    });

    // Erster Aufbau: Das Bild steht schon im HTML, aber vielleicht ist es schon geladen.
    beschriftungSetzen();
    auswahlZeigen();
    if (bild.complete && bild.naturalWidth > 0) einpassen();
})();
