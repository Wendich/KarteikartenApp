'use strict';
/* Börsenspiel – Warteschlange für Kauftraining und Tiefentraining: mehrere Rechnungen, auch mehrere
   Einstellungen für dieselbe Aktie, laufen nacheinander. Jedes Training hat seine eigene Schlange, und
   beide laufen nebeneinander (Kauftraining auf CPU 1, Tiefentraining auf CPU 2).

   Die Schlange lebt in diesem Browser-Tab: Er muss offen bleiben. Nach dem Neuladen steht sie noch da
   (sessionStorage), geht aber erst auf „Weiter“ wieder los; die ausführlichen Ergebnisse sind dann weg.

   o = { schluessel, gleichzeitig (wie viele auf einmal), ziel (Element), frei() → darf jetzt gerechnet werden?, sperren(an), balken(e) → Adresse
         des Fortschritts, rechnen(e) → Ergebnis, beenden(e) → true, wenn die Suche jetzt abkürzt, kurz(r) → { text, gut }, zeigen(r, e) } */
window.warteschlange = o => {
  const MAX = 50;
  const voll = new Map();              // id → ganzes Ergebnis, nur im Arbeitsspeicher
  let liste = [], an = true, laufend = 0, serverWeg = false;
  const prozent = new Map();           // id → { p, was, rest }
  const dauer = s => s < 90 ? `${Math.max(1, Math.round(s))} s` : `${Math.round(s / 60)} min`;
  const rechnet = id => {
    const f = prozent.get(id);
    return `<b>rechnet …${f ? ` ${nf(0).format(f.p)} %` : ''}</b>${f ? `<br><small class="muted">${esc(f.was)}${
      f.rest > 0 ? ` · noch etwa ${dauer(f.rest)}` : ''}</small>` : ''}`;
  };
  try {
    const v = JSON.parse(sessionStorage.getItem(o.schluessel) || '[]');
    if (Array.isArray(v)) liste = v.filter(e => e && e.id && e.name && e.anfrage).slice(0, MAX);
  } catch { /* unlesbar – dann leer */ }
  for (const e of liste) if (e.stand === 'laeuft') e.stand = 'wartet';
  if (liste.some(e => e.stand === 'wartet')) an = false;

  const sichern = () => { try { sessionStorage.setItem(o.schluessel, JSON.stringify(liste)); } catch { /* voll */ } };
  const wartend = () => liste.filter(e => e.stand === 'wartet').length;

  function zeichnen() {
    sichern();
    if (!liste.length) { o.ziel.innerHTML = ''; return; }
    const STAND = { wartet: () => `<span class="muted">${serverWeg ? 'wartet auf den Server' : 'wartet'}</span>`, fehler: e => `<span class="neg">${esc(e.kurz)}</span>`,
      laeuft: e => rechnet(e.id),
      fertig: e => `<span class="${e.gut ? 'pos' : ''}">${esc(e.kurz)}</span>` };
    o.ziel.innerHTML = `<div class="panel">
      <div class="panel-head"><h2>Warteschlange</h2><span class="muted">${wartend()} ${wartend() === 1 ? 'wartet' : 'warten'} · ${
        liste.filter(e => e.stand === 'fertig').length} fertig${an ? serverWeg ? ' · wartet auf den Server' : '' : ' · angehalten'}</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Wertpapier</th><th>Einstellung</th><th>Stand</th><th></th></tr>
        ${liste.map(e => `<tr><td>${!e.anfrage.korb && e.anfrage.body?.symbol ? kursLink(e.anfrage.body.symbol, e.name) : `<b>${esc(e.name)}</b>`}</td><td class="muted" style="white-space:normal">${esc(e.text)}</td>
          <td data-stand="${esc(e.id)}" style="white-space:normal">${STAND[e.stand](e)}</td>
          <td class="r">${voll.has(e.id) ? `<button type="button" class="btn ghost small" data-zeig="${esc(e.id)}">Ansehen</button> ` : ''}${e.stand === 'fehler' ? `<button type="button" class="btn ghost small" data-neu="${esc(e.id)}">Nochmal</button> ` : ''}${
            e.stand === 'laeuft' ? (kann('beenden') && o.beenden ? `<button type="button" class="btn ghost small" data-ende="${esc(e.id)}"${e.endet ? ' disabled' : ''}>${e.endet ? 'Kommt zum Ende …' : 'Zum Ende kommen'}</button>` : '') : `<button type="button" class="btn ghost small" data-weg="${esc(e.id)}" aria-label="${esc(e.name)} aus der Warteschlange nehmen">✕</button>`}</td></tr>`).join('')}
      </table></div>
      <div class="btns links" style="margin-top:10px">
        ${wartend() ? `<button type="button" class="btn small" data-tun="an">${an ? 'Anhalten' : 'Weiter'}</button>` : ''}
        ${liste.some(e => e.stand === 'fertig' || e.stand === 'fehler') ? '<button type="button" class="btn ghost small" data-tun="auf">Fertige entfernen</button>' : ''}</div>
      <small class="hint" style="display:block;margin-top:8px">Diese Seite muss offen bleiben. Je mehr Rechnungen, desto eher sieht
        eine davon nur durch Glück gut aus.</small></div>`;
    o.ziel.querySelectorAll('[data-zeig]').forEach(b => b.onclick = () => o.zeigen(voll.get(b.dataset.zeig), liste.find(e => e.id === b.dataset.zeig)));
    o.ziel.querySelectorAll('[data-neu]').forEach(b => b.onclick = () => {
      const e = liste.find(x => x.id === b.dataset.neu);
      if (e) { e.stand = 'wartet'; e.versuche = 0; zeichnen(); weiter(); }
    });
    o.ziel.querySelectorAll('[data-ende]').forEach(b => b.onclick = async () => {
      const e = liste.find(x => x.id === b.dataset.ende);
      b.disabled = true;
      if (e && await o.beenden(e) && e.stand === 'laeuft') e.endet = true;
      zeichnen();
    });
    o.ziel.querySelectorAll('[data-weg]').forEach(b => b.onclick = () => { liste = liste.filter(e => e.id !== b.dataset.weg); voll.delete(b.dataset.weg); zeichnen(); });
    o.ziel.querySelectorAll('[data-tun]').forEach(b => b.onclick = () => {
      if (b.dataset.tun === 'an') { an = !an; zeichnen(); weiter(); return; }
      liste = liste.filter(e => { const weg = e.stand === 'fertig' || e.stand === 'fehler'; if (weg) voll.delete(e.id); return !weg; });
      zeichnen();
    });
  }

  /// Startet, was noch Platz hat. Einer rechnet, im Tiefentraining zwei.
  function weiter() {
    // Läuft gerade eine von Hand gestartete Rechnung, wartet die Schlange, bis sie fertig ist.
    if (an && !laufend && wartend() && !o.frei()) { setTimeout(weiter, 1000); return; }
    while (an && !serverWeg && laufend < (o.gleichzeitig || 1) && wartend()) rechnen(liste.find(x => x.stand === 'wartet'));
  }

  /// Hält die Schlange an, bis der Server wieder antwortet, höchstens fünf Minuten.
  async function warten() {
    if (serverWeg) return;
    serverWeg = true;
    toast('Server gerade nicht erreichbar', 'Die Warteschlange macht von selbst weiter, sobald er wieder da ist.', 'err');
    for (let i = 0; i < 100; i++) {
      await new Promise(f => setTimeout(f, 3000));
      try { await api.get('/api/state'); break; } catch { /* noch nicht da */ }
    }
    serverWeg = false;
    zeichnen();
    weiter();
  }

  async function rechnen(e) {
    laufend++; e.stand = 'laeuft'; e.endet = false; prozent.delete(e.id);
    o.sperren(true);
    zeichnen();
    const uhr = setInterval(async () => {
      let st;
      try { st = (await api.get(o.balken(e)))?.stand; } catch { return; }
      const f = o.ziel.querySelector(`[data-stand="${e.id}"]`);
      if (st?.prozent == null || !f || e.stand !== 'laeuft') return;
      prozent.set(e.id, { p: st.prozent, was: st.was || '', rest: st.restSekunden });
      f.innerHTML = rechnet(e.id);
    }, 3000);
    try {
      const r = await o.rechnen(e);
      const k = o.kurz(r);
      e.stand = 'fertig'; e.kurz = k.text; e.gut = k.gut;
      voll.set(e.id, r);
      if (voll.size > 15) voll.delete(voll.keys().next().value);   // jedes Ergebnis ist groß, sonst wird der Browser langsam
    } catch (f) {
      // Neustart des Servers: Der Auftrag kommt noch einmal dran, statt mit allen folgenden verloren zu gehen.
      const weg = f.unterbrochen || f instanceof TypeError;
      e.versuche = (e.versuche || 0) + 1;
      if (weg && e.versuche < 4) { e.stand = 'wartet'; warten(); }
      else { e.stand = 'fehler'; e.kurz = f.message; }
    }
    clearInterval(uhr);
    laufend--;
    if (!laufend) o.sperren(false);
    zeichnen();
    if (wartend()) weiter();
    else if (!laufend) toast('Warteschlange fertig', 'Alle Rechnungen sind durch.', 'ok');
  }

  zeichnen();
  return {
    /// Eine Rechnung hinten anstellen: { name, text, anfrage }
    dazu(e, still = false) {
      // Fertige zählen nicht mit: Der älteste fertige Eintrag macht Platz, sein Ergebnis steht weiter im Verlauf.
      while (liste.length >= MAX) {
        const i = liste.findIndex(x => x.stand === 'fertig');
        if (i < 0) break;
        voll.delete(liste[i].id); liste.splice(i, 1);
      }
      if (liste.length >= MAX) { toast('Warteschlange voll', `Mehr als ${MAX} Einträge gehen nicht – warte, bis eine fertig ist.`, 'err'); return false; }
      liste.push({ ...e, id: Math.random().toString(36).slice(2, 12) || 'a', stand: 'wartet' });
      if (!still) toast('In der Warteschlange', `${e.name}: ${e.text}`, 'ok');
      zeichnen();
      weiter();
    },
  };
};
