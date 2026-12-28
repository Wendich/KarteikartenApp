'use strict';
/* Börsenspiel – die Vergleichszeile unter allen Ergebnissen: alle Kurse zusammen, über die ganze eingestellte Zeitspanne nur gehalten (Services/Boerse/BoersenTendenz.cs). */
window.tendenz = (() => {
  const TAG = 86400, stand = new Map();   // je Stelle: { schluessel, erg, ts, laeuft }
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x)} %`, klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const tag = t => new Date(t * 1000).toLocaleDateString('de-DE', { timeZone: 'UTC' });

  function text(s) {
    const e = s?.erg;
    if (!e) return s?.fehler ? `<span class="muted">Alle Kurse zusammen nur gehalten: gerade nicht abrufbar.</span>` : '<span class="muted">Alle Kurse zusammen nur gehalten: wird gerechnet …</span>';
    if (!e.zahl) return `<span class="muted">Alle Kurse zusammen nur gehalten: ${e.offen ? 'wird gerechnet …' : 'für diese Zeitspanne gibt es keine Kurse.'}</span>`;
    const rest = [e.zahl > 1 ? `${nf(0).format(e.gestiegen)} gestiegen, ${nf(0).format(e.zahl - e.gestiegen)} nicht` : '', e.offen ? `${nf(0).format(e.offen)} fehlen noch` : '', e.ohne ? `${nf(0).format(e.ohne)} ohne Kurse über die ganze Zeit` : ''].filter(Boolean).join(' · ');
    const von = e.vonSpaet - e.von > 7 * TAG ? `ab ${tag(e.von)} oder später, je nach Lauf,` : `vom ${tag(e.von)}`;
    return `${e.schnitt > 0 ? '▲' : e.schnitt < 0 ? '▼' : '■'} ${e.zahl > 1 ? `Alle ${nf(0).format(e.zahl)} Kurse zusammen` : 'Dieser Kurs'}, nur gehalten: <b class="${klasse(e.schnitt)}">${proz(e.schnitt)}</b>
      <span class="muted">${von} bis ${tag(e.bis)}, die ganze Zeitspanne${rest ? ` · ${rest}` : ''}</span>`;
  }
  const malen = id => document.querySelectorAll('[data-td]').forEach(e => { if (e.dataset.td === id) e.innerHTML = text(stand.get(id)); });

  async function holen(id, werte) {
    const s = stand.get(id);
    s.laeuft = true;
    try {
      for (let runde = 0; runde < 20; runde++) {
        s.erg = await api.post('/api/tendenz', { werte }); s.fehler = false;
        malen(id);
        if (!s.erg.offen || !document.querySelector(`[data-td="${CSS.escape(id)}"]`)) break;
        await new Promise(f => setTimeout(f, 15000));
      }
    } catch { s.fehler = true; malen(id); }
    s.laeuft = false; s.ts = Date.now();
  }

  /// werte: { symbol, von, bis } in Sekunden oder fertig „Kürzel|Tag|Tag“ vom Server. id = die Stelle auf der Seite.
  /// Wächst ein Lauf, bleibt die alte Zahl stehen und wird höchstens einmal in der Minute erneuert.
  function zeile(id, werte) {
    if (!kann('tendenz')) return '';
    const w = [...new Set((werte || []).map(x => (typeof x === 'string' ? x : x.bis > x.von ? `${x.symbol}|${Math.floor(x.von / TAG)}|${Math.floor(x.bis / TAG)}` : '')).filter(Boolean))];
    if (!w.length) return '';
    const schluessel = w.join(), alt = stand.get(id);
    if (alt?.schluessel !== schluessel || alt.fehler) {
      const waechst = alt?.erg && w.some(x => alt.schluessel.includes(x));
      if (!alt || !alt.laeuft && (!(waechst || alt.fehler) || Date.now() - alt.ts > 60000)) {
        stand.set(id, { schluessel, erg: waechst ? alt.erg : null, ts: 0 });
        holen(id, w);
      } else if (!waechst && alt.laeuft) {   // anderer Lauf gewählt, während der alte noch rechnet
        stand.set(id, { schluessel, erg: null, ts: 0 });
        holen(id, w);
      }
    }
    return `<p class="tendenz" data-td="${esc(id)}" title="In jeden Kurs am ersten Tag gleich viel Geld, bis zum letzten Tag nichts getan, ohne Gebühren. „Nur halten“ in den Tabellen zählt dagegen nur den Prüfteil am Ende.">${text(stand.get(id))}</p>`;
  }
  const jahre = (symbol, j, ende) => ({ symbol, von: ende - j * 365 * TAG, bis: ende });
  return { zeile, jahre };
})();
