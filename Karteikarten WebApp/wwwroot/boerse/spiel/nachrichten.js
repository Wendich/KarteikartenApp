'use strict';
/* Börsenspiel – Nachrichtenspeicher (Knopf neben „Einstellungen“). Zwei Quellen in einer Liste: Nachrichten des Servers (Services/Boerse/BoersenNachrichten.cs, z. B. „Suche fertig“, auch wenn die
   Seite zu war) und die kurzen Meldungen am Bildschirmrand (toast in app.js), die sonst nach Sekunden weg sind. Letztere merkt sich nur dieser Browser. Als neu zählen nur die vom Server. */
(() => {
  const knopf = $('#btnNachrichten'), HOECHSTENS = 100;
  let stand = null, offen = false, bekannt = 0, holt = false, neuAb = 0, vorab = [];
  if (!knopf || TIEF) return;

  /* ───────── Meldungen vom Bildschirmrand ───────── */
  const fach = () => `boerse-meldungen-${stand.konto}`;   // je Konto, falls sich zwei denselben Browser teilen
  const lesen = () => { try { const l = JSON.parse(localStorage.getItem(fach())); return Array.isArray(l) ? l : []; } catch { return []; } };
  const schreiben = l => { try { localStorage.setItem(fach(), JSON.stringify(l.slice(-HOECHSTENS))); } catch { /* Speicher voll oder gesperrt */ } };
  window.meldungMerken = (titel, text, art) => {
    const m = { ts: Math.floor(Date.now() / 1000), titel: String(titel), text: String(text ?? ''), art };
    if (!stand) { vorab = [...vorab, m].slice(-HOECHSTENS); return; }
    schreiben([...lesen(), m]);
    if (offen) zeichnen();
  };

  /* ───────── Anzeige ───────── */
  const neue = () => (stand ? stand.liste.filter(x => x.nr > stand.gelesen).length : 0);
  function zaehler() {
    const n = neue();
    knopf.innerHTML = `✉ Nachrichten${n ? ` <span class="na-zahl">${n > 99 ? '99+' : n}</span>` : ''}`;
    knopf.title = n ? `${n} neue ${n === 1 ? 'Nachricht' : 'Nachrichten'}` : 'Nachrichten';
  }
  const reiterDa = v => !!v && !!$(`#tabs [data-view="${CSS.escape(v)}"]:not([hidden])`);
  function zeichnen() {
    const ort = $('#naListe');
    if (!ort) { offen = false; return; }
    const l = [...stand.liste, ...lesen()].sort((a, b) => b.ts - a.ts);
    ort.innerHTML = l.map(x => `<li class="${x.art === 'ok' || x.art === 'err' ? x.art : ''}"><div class="na-kopf"><b>${esc(x.titel)}</b>${x.nr > neuAb ? '<span class="na-neu">neu</span>' : ''}<time>${dt(x.ts)}</time></div>
      ${x.text ? `<p>${esc(x.text)}</p>` : ''}${reiterDa(x.reiter) ? `<button type="button" class="btn ghost small" data-reiter="${esc(x.reiter)}">Ansehen</button>` : ''}</li>`).join('') || '<li class="leer">Noch keine Nachrichten. Hier steht, wenn eine lange Rechnung fertig ist, und jede Meldung, die kurz am Rand erscheint.</li>';
    $('#naLeeren').hidden = !l.length;
  }
  knopf.onclick = () => {
    if (!stand) return;
    neuAb = stand.gelesen;
    modal(`<h2>Nachrichten</h2><ul class="na-liste" id="naListe" tabindex="0" aria-label="Nachrichten, neueste zuerst"></ul>
      <div class="btns"><button type="button" class="btn ghost" id="naLeeren">Alle löschen</button><button class="btn" data-close>Schließen</button></div>`);
    offen = true; zeichnen(); gelesen();
    $('#naListe').onclick = e => { const b = e.target.closest('[data-reiter]'); if (b) { closeModal(); setView(b.dataset.reiter); } };
    $('#naLeeren').onclick = async () => {
      const bis = stand.letzte;
      try { await api.post('/api/nachrichten/leeren', { bis }); }
      catch (e) { toast('Nicht gelöscht', e.message, 'err'); return; }
      schreiben([]); stand.liste = stand.liste.filter(x => x.nr > bis); zaehler(); zeichnen();
    };
  };
  async function gelesen() {
    if (!neue()) return;
    stand.gelesen = stand.letzte; zaehler();
    try { await api.post('/api/nachrichten/gelesen', { bis: stand.letzte }); } catch { /* beim nächsten Öffnen wieder */ }
  }

  /* ───────── Holen ───────── */
  async function holen() {
    if (holt || document.hidden || !S?.initialized || !kann('nachrichten')) return;
    holt = true;
    try {
      const neu = await api.get('/api/nachrichten'), erstes = !stand;
      if (stand) neu.gelesen = Math.max(neu.gelesen, stand.gelesen);
      stand = neu;
      if (erstes) { if (vorab.length) schreiben([...lesen(), ...vorab]); vorab = []; knopf.hidden = false; }
      // Was gerade erst kam, auch kurz am Rand zeigen. Es liegt schon im Speicher, deshalb ohne es noch einmal zu merken.
      else for (const x of neu.liste.filter(x => x.nr > bekannt).slice(0, 3).reverse()) toast(x.titel, x.text, x.art, false);
      bekannt = neu.letzte;
      zaehler();
      if (offen && $('#naListe') && !$('#modalBg').classList.contains('hidden')) { zeichnen(); gelesen(); } else offen = false;
    } catch { /* gleich noch einmal */ }
    finally { holt = false; }
  }
  const anfang = setInterval(() => { if (stand) { clearInterval(anfang); setInterval(holen, 20000); } else holen(); }, 1500);
  document.addEventListener('visibilitychange', holen);
})();
