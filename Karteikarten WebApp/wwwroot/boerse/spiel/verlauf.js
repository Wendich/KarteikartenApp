'use strict';
/* Börsenspiel – der Verlauf ganzer Läufe in „Auf Zeitspanne prüfen“, Marathon und Live: sortieren, wieder laden, löschen.
   Liegt in IndexedDB dieses Browsers, weil localStorage für die Ergebnisse zu klein ist. „kopf“ hält je Lauf eine kurze Zeile, „daten“ die Ergebnisse.
   Marathon und Live rechnen auf dem Server weiter, wenn die Seite zu ist. Ihr letzter Lauf wird beim nächsten Öffnen des Reiters nachgetragen (lauf).

   Jeder Reiter meldet sich mit anmelden(typ, { laden, zeilen, offen }) an und zeichnet html(typ) mit. Eine Ergebniszeile ist überall gleich:
   { symbol, name, info, ertrag, halten, handel }. */
window.laufVerlauf = (() => {
  const HOECHSTENS = { pruef: 100, marathon: 50, live: 50 }, KURZ = 8, ZEILEN = 200, WEG = 'bh-verlauf-weg';
  const reiter = {}, koepfe = new Map(), auf = {}, alleZeigen = {}, holt = new Set();
  const sortierung = {};   // je Reiter: { liste: [Spalte, absteigend], offen: [Spalte, absteigend] }
  const ordnung = typ => (sortierung[typ] ??= { liste: ['ts', true], offen: ['unterschied', true] });
  try { Object.assign(sortierung, JSON.parse(localStorage.getItem('bh-verlauf-ordnung') || '{}')); } catch { /* Vorgaben */ }
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`, klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const zahl = Number.isFinite;

  /* ───────── Speicher ───────── */
  let db = null, bereit = false, gewarnt = false;
  const oeffnen = () => (db ??= new Promise((ja, nein) => {
    const o = indexedDB.open('bh-verlauf', 1);
    o.onupgradeneeded = () => { o.result.createObjectStore('kopf', { keyPath: 'id' }); o.result.createObjectStore('daten'); };
    o.onsuccess = () => ja(o.result);
    o.onerror = () => nein(o.error);
  }));
  /// Alles in f gilt zusammen oder gar nicht. Was f zurückgibt, ist eine Anfrage, deren Ergebnis geliefert wird.
  const tun = async (art, f) => {
    const d = await oeffnen();
    return new Promise((ja, nein) => {
      const t = d.transaction(['kopf', 'daten'], art), r = f(t.objectStore('kopf'), t.objectStore('daten'));
      t.oncomplete = () => ja(r?.result);
      t.onerror = t.onabort = () => nein(t.error);
    });
  };
  const kanal = window.BroadcastChannel ? new BroadcastChannel('bh-verlauf') : null;
  async function einlesen() {
    try {
      const alle = await tun('readonly', k => k.getAll());
      koepfe.clear();
      for (const k of alle) koepfe.set(k.id, k);
      bereit = true;
    } catch { /* privates Fenster: dann ohne Verlauf */ }
    neuZeichnen();
  }
  if (kanal) kanal.onmessage = einlesen;   // ein anderer Tab hat etwas geändert

  const von = typ => [...koepfe.values()].filter(k => k.typ === typ).sort((a, b) => b.ts - a.ts);
  /// kopf: { id, typ, ts, titel, takt, zeit, einst, fertig }. zeilen fehlt, solange ein Lauf auf dem Server noch rechnet.
  async function speichern(kopf, zeilen, daten) {
    const g = (zeilen || []).filter(z => zahl(z.ertrag) && zahl(z.halten)), mittel = f => g.reduce((a, z) => a + z[f], 0) / g.length;
    const k = { ...kopf, zahl: g.length, ...(g.length ? { ertrag: mittel('ertrag'), halten: mittel('halten'), besser: g.filter(z => z.ertrag > z.halten).length } : {}) };
    const zuviel = [k, ...von(k.typ).filter(x => x.id !== k.id)].slice(HOECHSTENS[k.typ]);
    try {
      await tun('readwrite', (ks, ds) => {
        ks.put(k);
        if (zeilen) ds.put({ zeilen, daten }, k.id);
        for (const x of zuviel) { ks.delete(x.id); ds.delete(x.id); }
      });
      koepfe.set(k.id, k);
      for (const x of zuviel) koepfe.delete(x.id);
      kanal?.postMessage(1);
      neuZeichnen();
    } catch {
      if (!gewarnt) toast('Nicht im Verlauf gespeichert', 'Der Browser hat keinen Platz mehr oder ist im privaten Modus.', 'err');
      gewarnt = true;
    }
  }

  /* ───────── Marathon und Live: bei jeder Abfrage des Standes ───────── */
  const geloescht = () => { try { return JSON.parse(localStorage.getItem(WEG)) || []; } catch { return []; } };
  async function lauf(typ, l, kopf) {
    const id = `${typ}-${l?.beginn}`;
    if (!bereit || !l?.beginn || holt.has(id) || koepfe.get(id)?.fertig || geloescht().includes(id)) return;
    if (l.aktiv && koepfe.has(id)) return;
    holt.add(id);
    try {
      const k = { id, typ, ts: l.beginn, ...kopf, fertig: !l.aktiv, ...(l.aktiv ? {} : { ende: (typ === 'live' && l.ende) || Math.floor(Date.now() / 1000) }) };
      await speichern(k, l.aktiv ? null : await reiter[typ].zeilen(k));
    } catch { /* Neustart des Servers: beim nächsten Mal */ }
    finally { holt.delete(id); }
  }

  /* ───────── Zwei Läufe zugleich (Können „zweiterlauf“): Umschalter und Knopf für Marathon und Live ───────── */
  const laufende = st => (st?.beide || []).filter(l => l.aktiv);
  /// text(l) beschreibt einen Lauf. Die Knöpfe tragen data-zl (Beginn des Laufs) oder data-zl-dazu und werden vom Reiter verdrahtet.
  function umschalter(st, text, dazuOffen) {
    const z = laufende(st);
    if (!kann('zweiterlauf') || !z.length) return '';
    return `<div class="btns zl">${z.length > 1 ? z.map(l => `<button type="button" class="btn ghost small${l.beginn === st.lauf?.beginn && !dazuOffen ? ' gewaehlt' : ''}" data-zl="${l.beginn}">${esc(text(l))}</button>`).join('')
        : `<button type="button" class="btn ghost small${dazuOffen ? ' gewaehlt' : ''}" data-zl-dazu aria-expanded="${!!dazuOffen}">${dazuOffen ? 'Doch keinen dazunehmen' : '+ Zweiten Lauf dazunehmen'}</button>`}</div>
      ${z.length > 1 ? '<p class="muted zl-text">Beide teilen sich die Rechenleistung. Endet einer, bekommt der andere wieder alles.</p>' : ''}`;
  }

  /* ───────── Laden und löschen ───────── */
  async function laden(id) {
    const k = koepfe.get(id);
    if (!k) return;
    try {
      let d = await tun('readonly', (_, ds) => ds.get(id));
      if (!d) {   // rechnet noch, oder sein Ende wurde hier nie gesehen: dann bis zum Beginn des nächsten Laufs
        const naechster = von(k.typ).filter(x => x.ts > k.ts).at(-1);
        d = { zeilen: await reiter[k.typ].zeilen({ ...k, ende: k.ende || (naechster ? naechster.ts - 1 : Infinity) }) };
      }
      // Ältere Marathon-Einträge enthalten eine Aktie mehrmals: Es zählt ihr erstes Ergebnis.
      if (k.typ === 'marathon') d = { ...d, zeilen: d.zeilen.filter((x, i, z) => z.findIndex(y => y.symbol === x.symbol) === i) };
      auf[k.typ] = { id, zeilen: d.zeilen };
      if (reiter[k.typ].laden(k, d) === false) { delete auf[k.typ]; return; }
      neuZeichnen();
      document.querySelector(`[data-lv="${k.typ}"] .lv-offen`)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    } catch (e) { toast('Nicht geladen', e.message || 'Der Eintrag ist nicht lesbar.', 'err'); }
  }
  async function alsIndex(id) {
    try {
      const k = koepfe.get(id), z = (await tun('readonly', (_, ds) => ds.get(id)))?.zeilen || await reiter[k.typ].zeilen({ ...k, ende: k.ende || Infinity });
      if (!z.length) throw new Error('Dieser Lauf hat keine Ergebnisse.');
      window.papierWahl.alsIndex(sortiert(z, ['unterschied', true]).map(papier), NAME[k.typ]);
    } catch (e) { toast('Nicht übernommen', e.message || '', 'err'); }
  }
  async function loeschen(ids, frage) {
    if (!ids.length || !await fragen(frage)) return;
    try {
      await tun('readwrite', (ks, ds) => { for (const id of ids) { ks.delete(id); ds.delete(id); } });
      // Den letzten Lauf meldet der Server weiter: ohne diese Liste stünde er gleich wieder da.
      try { localStorage.setItem(WEG, JSON.stringify([...geloescht(), ...ids.filter(x => !x.startsWith('pruef-'))].slice(-200))); } catch { /* voll */ }
      for (const id of ids) { const t = koepfe.get(id)?.typ; koepfe.delete(id); if (auf[t]?.id === id) delete auf[t]; }
      kanal?.postMessage(1);
      neuZeichnen();
    } catch (e) { toast('Nicht gelöscht', e?.message || '', 'err'); }
  }

  /* ───────── Anzeige ───────── */
  const SPALTEN = {
    liste: [['ts', 'Wann'], ['titel', 'Was'], ['zahl', 'Ergebnisse', 1], ['ertrag', 'Wertsteigerung', 1], ['halten', 'Nur halten', 1], ['unterschied', 'Unterschied', 1]],
    offen: [['name', 'Wertpapier'], ['info', 'Einstellung'], ['ertrag', 'Wertsteigerung', 1], ['halten', 'Nur halten', 1], ['unterschied', 'Unterschied', 1], ['handel', 'Handel', 1]],
  };
  const wert = (x, s) => (s === 'unterschied' ? x.ertrag - x.halten : x[s]);
  /// Zeilen ohne Zahl stehen immer unten, egal in welcher Richtung.
  function sortiert(z, [s, ab]) {
    const fehlt = x => { const v = wert(x, s); return v == null || Number.isNaN(v) || v === ''; };
    return [...z].sort((a, b) => fehlt(a) - fehlt(b) || (fehlt(a) ? 0 : (ab ? -1 : 1) * (typeof wert(a, s) === 'string' ? wert(a, s).localeCompare(wert(b, s), 'de') : wert(a, s) - wert(b, s))));
  }
  const kopfzeile = (typ, was) => { const [s, ab] = ordnung(typ)[was]; return SPALTEN[was].map(([id, t, r]) => `<th${r ? ' class="r"' : ''} aria-sort="${s !== id ? 'none' : ab ? 'descending' : 'ascending'}"><button type="button" class="lv-sort" data-lv-sort="${was}|${id}" title="Danach sortieren">${t}${s === id ? (ab ? ' ↓' : ' ↑') : ''}</button></th>`).join(''); };
  const zahlen = x => (zahl(x.ertrag) && zahl(x.halten) ? `<td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(x.ertrag - x.halten)}"><b>${proz(x.ertrag - x.halten)}</b></td>` : '<td class="r">–</td><td class="r">–</td><td class="r">–</td>');

  const NAME = { marathon: 'Marathon', live: 'Live', pruef: 'Prüfung' };
  const papier = x => ({ s: x.symbol, n: x.name || x.symbol, ...(x.f ? { f: x.f } : {}) }), fonds = z => z.some(x => x.f);
  /// Die ganze Zeitspanne einer Zeile. Ältere Einträge kennen sie nur aus den Einstellungen oder aus dem Text („2 Jahre“).
  function spanne(k, x) {
    if (x.bis > x.von) return x;
    const e = k.einst || {}, tag = s => Date.parse(`${s}T12:00:00Z`) / 1000, [a, b] = e.vonDatum ? [e.vonDatum, e.bisDatum] : String(e.zeit || '').includes('_') ? e.zeit.split('_') : [];
    if (a && b) return { symbol: x.symbol, von: tag(a), bis: tag(b) };
    const jahre = +e.jahre || +e.zeit || parseFloat((/([\d,]+) Jahre?/.exec(x.info || '')?.[1] || '').replace(',', '.'));
    return jahre > 0 ? window.tendenz.jahre(x.symbol, jahre, k.ts) : null;
  }
  function offenerLauf(typ) {
    const k = koepfe.get(auf[typ]?.id);
    const text = k?.offen || reiter[typ].offen;   // ein Massentest bringt seinen Text selbst mit (k.offen)
    if (!k || !text) return '';
    const z = sortiert(auf[typ].zeilen, ordnung(typ).offen);
    const erklaert = () => {
      const g = z.filter(x => zahl(x.ertrag) && zahl(x.halten)), E = window.erklaerung, m = f => g.reduce((s, x) => s + x[f], 0) / g.length;
      return g.length ? E.kasten([E.ertrag('Wertsteigerung', m('ertrag'), 'Gewinn oder Verlust durch das Handeln, im Schnitt aller Zeilen.'), E.halten(m('halten')), E.differenz('Unterschied', m('ertrag'), m('halten'), 'Wertsteigerung'), E.besser(g.filter(x => x.ertrag > x.halten).length, g.length), E.handel()], E.fazit(m('ertrag'), m('halten'))) : '';
    };
    return `<div class="lv-offen"><div class="panel-head"><h3>Geladen: ${esc(k.titel)}, ${dt(k.ts)}</h3><button type="button" class="btn ghost small" data-lv-zu>Schließen</button></div>
      ${z.length ? `<p class="muted">${esc(text)}</p>${window.tendenz.zeile(`alt-${typ}`, z.map(x => spanne(k, x)).filter(Boolean))}${erklaert()}<div class="btns links" style="margin-bottom:8px">${window.papierWahl.oberste(`alt-${typ}`, NAME[typ], z.map(papier), fonds(z))}</div>${window.papierWahl.leiste(`alt-${typ}`, NAME[typ], fonds(z))}<div class="table-wrap"><table class="tbl"><tr>${kopfzeile(typ, 'offen')}</tr>
        ${z.slice(0, ZEILEN).map(x => `<tr><td>${window.papierWahl.kasten(`alt-${typ}`, papier(x))}${kursLink(x.symbol, x.name)}<br><span class="muted">${esc(x.symbol)}</span></td><td class="muted">${esc(x.info || '')}</td>${zahlen(x)}<td class="r">${x.handel >= 0 ? nf(0).format(x.handel) : '–'}</td></tr>`).join('')}</table></div>
        ${z.length > ZEILEN ? `<small class="hint">Gezeigt werden die ersten ${ZEILEN} von ${nf(0).format(z.length)} in dieser Reihenfolge.</small>` : ''}` : '<p class="muted">Dieser Lauf hat keine Ergebnisse, oder sie wurden auf dem Server geleert.</p>'}</div>`;
  }
  function innen(typ) {
    const alle = von(typ);
    if (!alle.length) return '';
    const z = sortiert(alle, ordnung(typ).liste), zeigen = alleZeigen[typ] ? z : z.slice(0, KURZ);
    return `<div class="panel"><div class="panel-head"><h2>${typ === 'pruef' ? 'Verlauf' : 'Frühere Läufe'}</h2><span class="muted">${nf(0).format(alle.length)} gespeichert, in diesem Browser</span></div>
      <p class="muted" style="margin-top:0">Ein Klick auf eine Überschrift sortiert, ein zweiter dreht die Reihenfolge um. „Laden“ holt Ergebnis und Einstellungen zurück.</p>
      <div class="table-wrap"><table class="tbl"><tr>${kopfzeile(typ, 'liste')}<th></th></tr>
        ${zeigen.map(k => `<tr${auf[typ]?.id === k.id ? ' class="gewaehlt"' : ''}><td class="muted">${dt(k.ts)}</td><td><b>${esc(k.titel)}</b><br><span class="muted">${esc([k.takt, k.zeit].filter(Boolean).join(' · '))}</span></td>
          <td class="r">${k.fertig || k.zahl ? `${nf(0).format(k.zahl)}${k.zahl > 1 ? `<br><small class="muted">${nf(0).format(k.besser)} besser als Halten</small>` : ''}` : '<span class="muted">noch offen</span>'}</td>${zahlen(k)}
          <td class="r"><button type="button" class="btn small" data-lv-laden="${esc(k.id)}">Laden</button>${kann('eigeneindizes') && (k.fertig || k.zahl) ? ` <button type="button" class="btn ghost small" data-lv-index="${esc(k.id)}" title="Alle Aktien dieses Laufs, beste zuerst. Vor dem Speichern kannst du welche entfernen.">Als Index</button>` : ''} <button type="button" class="btn ghost small" data-lv-weg="${esc(k.id)}">Löschen</button></td></tr>`).join('')}</table></div>
      <div class="btns links" style="margin-top:10px">${alle.length > KURZ ? `<button type="button" class="btn ghost small" data-lv-alle>${alleZeigen[typ] ? 'Weniger zeigen' : `Alle ${nf(0).format(alle.length)} zeigen`}</button>` : ''}
        <button type="button" class="btn ghost small" data-lv-leer>Verlauf leeren</button></div>${offenerLauf(typ)}</div>`;
  }
  /// Ein Massentest im Verlauf von „Auf Zeitspanne prüfen“: wird bei jedem neuen Ergebnis ersetzt, Gelöschtes kommt nicht zurück.
  async function nachtragen(kopf, zeilen) {
    if (!bereit || holt.has(kopf.id) || geloescht().includes(kopf.id)) return;
    const da = koepfe.get(kopf.id), g = zeilen.filter(z => zahl(z.ertrag) && zahl(z.halten)), summe = Math.round(100 * g.reduce((a, z) => a + z.ertrag, 0));
    if (!g.length || (da && da.summe === summe && da.zahl === g.length && da.fertig === kopf.fertig)) return;
    holt.add(kopf.id);
    try {
      await speichern({ ...kopf, summe }, zeilen);
      if (auf[kopf.typ]?.id === kopf.id) { auf[kopf.typ].zeilen = zeilen; neuZeichnen(); }
    } finally { holt.delete(kopf.id); }
  }
  const html = typ => `<div data-lv="${typ}">${innen(typ)}</div>`;
  const neuZeichnen = () => document.querySelectorAll('[data-lv]').forEach(e => { e.innerHTML = innen(e.dataset.lv); });

  document.addEventListener('click', e => {
    const b = e.target.closest?.('[data-lv] button'), typ = b?.closest('[data-lv]').dataset.lv, d = b?.dataset;
    if (!b) return;
    if (d.lvSort) {
      const [was, s] = d.lvSort.split('|'), o = ordnung(typ);
      o[was] = [s, o[was][0] === s ? !o[was][1] : !['titel', 'name', 'info'].includes(s)];   // Zahlen fangen groß an, Namen bei A
      try { localStorage.setItem('bh-verlauf-ordnung', JSON.stringify(sortierung)); } catch { /* voll */ }
      neuZeichnen();
      document.querySelector(`[data-lv="${typ}"] [data-lv-sort="${d.lvSort}"]`)?.focus({ preventScroll: true });
    } else if (d.lvLaden) { b.disabled = true; laden(d.lvLaden).finally(() => { b.disabled = false; }); }
    else if (d.lvIndex) alsIndex(d.lvIndex);
    else if (d.lvWeg) loeschen([d.lvWeg], 'Diesen Eintrag aus dem Verlauf löschen?');
    else if ('lvLeer' in d) loeschen(von(typ).map(k => k.id), 'Alle Einträge dieses Verlaufs löschen?');
    else if ('lvAlle' in d) { alleZeigen[typ] = !alleZeigen[typ]; neuZeichnen(); }
    else if ('lvZu' in d) { delete auf[typ]; neuZeichnen(); }
  });

  einlesen();
  /// Für den Assistenten: die Ergebniszeilen eines Laufs und die neuesten Einträge samt Zeilen
  const letzte = async (typ, n) => Promise.all(von(typ).slice(0, n).map(async kopf => ({ kopf, zeilen: (await tun('readonly', (_, ds) => ds.get(kopf.id)))?.zeilen || [] })));
  return { anmelden: (typ, r) => { reiter[typ] = r; }, speichern, nachtragen, lauf, html, laufende, umschalter, letzte, zeilen: (typ, k) => reiter[typ].zeilen(k) };
})();
