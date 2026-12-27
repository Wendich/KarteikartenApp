'use strict';
/* Tasten des Röhrenmonitors um das Börsenspiel (Pages/Boerse/Index.cshtml, css/roehrenmonitor.css).
   Helligkeit und Zeilen merkt sich der Browser. Ausgeschaltet bleibt der Monitor nur bis zum nächsten Öffnen der Seite. */
(() => {
  const roehre = document.getElementById('roehre'), rahmen = document.getElementById('boerse-rahmen');
  if (!roehre || !rahmen) return;
  const taste = n => roehre.querySelector(`[data-taste="${n}"]`);
  const lesen = (k, sonst) => { try { return localStorage.getItem('roehre-' + k) ?? sonst; } catch { return sonst; } };
  const merken = (k, v) => { try { localStorage.setItem('roehre-' + k, v); } catch { /* privates Fenster */ } };

  const DUNKELSTE = 4;                       // Stufen zu je 14 %, das Bild bleibt also immer lesbar
  let dunkel = Math.min(DUNKELSTE, Math.max(0, Math.round(+lesen('dunkel', 0)) || 0));
  let zeilen = lesen('zeilen', '1') === '1', an = true;

  function zeigen() {
    roehre.style.setProperty('--abdunkeln', String(dunkel * 0.14));
    roehre.classList.toggle('zeilen', zeilen);
    roehre.classList.toggle('aus', !an);
    taste('zeilen').setAttribute('aria-pressed', String(zeilen));
    taste('netz').setAttribute('aria-pressed', String(an));
    for (const n of ['zeilen', 'vollbild']) taste(n).disabled = !an;
    taste('dunkler').disabled = !an || dunkel === DUNKELSTE;
    taste('heller').disabled = !an || dunkel === 0;
  }
  function schalten() {
    an = !an;
    roehre.classList.toggle('an', an);       // Einblenden nur nach dem Einschalten, nicht beim Laden der Seite
    zeigen();
  }
  const heller = d => { dunkel = Math.min(DUNKELSTE, Math.max(0, dunkel + d)); merken('dunkel', dunkel); zeigen(); };

  taste('zeilen').onclick = () => { zeilen = !zeilen; merken('zeilen', zeilen ? 1 : 0); zeigen(); };
  taste('dunkler').onclick = () => heller(1);
  taste('heller').onclick = () => heller(-1);
  taste('netz').onclick = schalten;
  document.getElementById('roehre-aus').onclick = schalten;
  // Den eigenen Knopf des Spiels drücken: Der kennt auch den Ersatz für Browser ohne Vollbild.
  taste('vollbild').onclick = () => rahmen.contentDocument?.getElementById('btnVollbild')?.click();
  zeigen();
})();
