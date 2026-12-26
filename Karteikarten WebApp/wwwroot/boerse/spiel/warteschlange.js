'use strict';
/* Börsenspiel – Warteschlange für Kauftraining und Tiefentraining: mehrere Rechnungen, auch mehrere
   Einstellungen für dieselbe Aktie, laufen nacheinander. Jedes Training hat seine eigene Schlange, und
   beide laufen nebeneinander (Kauftraining auf CPU 1, Tiefentraining auf CPU 2).

   Die Schlange lebt in diesem Browser-Tab: Er muss offen bleiben. Nach dem Neuladen steht sie noch da
   (sessionStorage), geht aber erst auf „Weiter“ wieder los; die ausführlichen Ergebnisse sind dann weg.

   o = { schluessel, ziel (Element), frei() → darf jetzt gerechnet werden?, sperren(an), balken(e) → Adresse
         des Fortschritts, rechnen(e) → Ergebnis, kurz(r) → { text, gut }, zeigen(r, e) } */
window.warteschlange = o => {
  const MAX = 50;
  const voll = new Map();              // id → ganzes Ergebnis, nur im Arbeitsspeicher
  let liste = [], an = true, laeuft = false, prozent = null;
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
    const STAND = { wartet: () => '<span class="muted">wartet</span>', fehler: e => `<span class="neg">${esc(e.kurz)}</span>`,
      laeuft: () => `<b>rechnet${prozent == null ? ' …' : ` … ${nf(0).format(prozent)} %`}</b>`,
      fertig: e => `<span class="${e.gut ? 'pos' : ''}">${esc(e.kurz)}</span>` };
    o.ziel.innerHTML = `<div class="panel">
      <div class="panel-head"><h2>Warteschlange</h2><span class="muted">${wartend()} ${wartend() === 1 ? 'wartet' : 'warten'} · ${
        liste.filter(e => e.stand === 'fertig').length} fertig${an ? '' : ' · angehalten'}</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Wertpapier</th><th>Einstellung</th><th>Stand</th><th></th></tr>
        ${liste.map(e => `<tr><td><b>${esc(e.name)}</b></td><td class="muted" style="white-space:normal">${esc(e.text)}</td>
          <td data-stand="${esc(e.id)}" style="white-space:normal">${STAND[e.stand](e)}</td>
          <td class="r">${voll.has(e.id) ? `<button type="button" class="btn ghost small" data-zeig="${esc(e.id)}">Ansehen</button> ` : ''}${
            e.stand === 'laeuft' ? '' : `<button type="button" class="btn ghost small" data-weg="${esc(e.id)}" aria-label="${esc(e.name)} aus der Warteschlange nehmen">✕</button>`}</td></tr>`).join('')}
      </table></div>
      <div class="btns links" style="margin-top:10px">
        ${wartend() ? `<button type="button" class="btn small" data-tun="an">${an ? 'Anhalten' : 'Weiter'}</button>` : ''}
        ${liste.some(e => e.stand === 'fertig' || e.stand === 'fehler') ? '<button type="button" class="btn ghost small" data-tun="auf">Fertige entfernen</button>' : ''}</div>
      <small class="hint" style="display:block;margin-top:8px">Diese Seite muss offen bleiben. Je mehr Rechnungen, desto eher sieht
        eine davon nur durch Glück gut aus.</small></div>`;
    o.ziel.querySelectorAll('[data-zeig]').forEach(b => b.onclick = () => o.zeigen(voll.get(b.dataset.zeig), liste.find(e => e.id === b.dataset.zeig)));
    o.ziel.querySelectorAll('[data-weg]').forEach(b => b.onclick = () => { liste = liste.filter(e => e.id !== b.dataset.weg); voll.delete(b.dataset.weg); zeichnen(); });
    o.ziel.querySelectorAll('[data-tun]').forEach(b => b.onclick = () => {
      if (b.dataset.tun === 'an') { an = !an; zeichnen(); weiter(); return; }
      liste = liste.filter(e => { const weg = e.stand === 'fertig' || e.stand === 'fehler'; if (weg) voll.delete(e.id); return !weg; });
      zeichnen();
    });
  }

  async function weiter() {
    if (laeuft || !an) return;
    const e = liste.find(x => x.stand === 'wartet');
    if (!e) return;
    // Läuft gerade eine von Hand gestartete Rechnung, wartet die Schlange, bis sie fertig ist.
    if (!o.frei()) { setTimeout(weiter, 1000); return; }
    laeuft = true; prozent = null; e.stand = 'laeuft';
    o.sperren(true);
    zeichnen();
    const uhr = setInterval(async () => {
      try { prozent = (await api.get(o.balken(e)))?.stand?.prozent ?? prozent; } catch { return; }
      const f = o.ziel.querySelector(`[data-stand="${e.id}"]`);
      if (laeuft && f && e.stand === 'laeuft' && prozent != null) f.innerHTML = `<b>rechnet … ${nf(0).format(prozent)} %</b>`;
    }, 1000);
    try {
      const r = await o.rechnen(e);
      const k = o.kurz(r);
      e.stand = 'fertig'; e.kurz = k.text; e.gut = k.gut;
      voll.set(e.id, r);
    } catch (f) { e.stand = 'fehler'; e.kurz = f.message; }
    clearInterval(uhr);
    laeuft = false;
    o.sperren(false);
    zeichnen();
    if (wartend()) weiter();
    else toast('Warteschlange fertig', 'Alle Rechnungen sind durch.', 'ok');
  }

  zeichnen();
  return {
    /// Eine Rechnung hinten anstellen: { name, text, anfrage }
    dazu(e) {
      if (liste.length >= MAX) { toast('Warteschlange voll', `Mehr als ${MAX} Einträge gehen nicht – erst fertige entfernen.`, 'err'); return; }
      liste.push({ ...e, id: Math.random().toString(36).slice(2, 12) || 'a', stand: 'wartet' });
      toast('In der Warteschlange', `${e.name}: ${e.text}`, 'ok');
      zeichnen();
      weiter();
    },
  };
};
