'use strict';
/* Börsenspiel – „So haben sich die Aktien entwickelt“ in „Auf Zeitspanne prüfen“: jede übernommene Aktie vom ersten Tag der Zeitspanne bis zum
   jetzigen Kurs nur gehalten, dazu der Durchschnitt (Services/Boerse/BoersenEntwicklung.cs). Gezeichnet mit derselben Bibliothek wie handelsbild.js. */
window.entwicklung = (() => {
  // Zwei hervorgehobene Linien, für Farbenblinde geprüft; alle übrigen Aktien bleiben grau.
  const BLAU = '#4f8cff', GELB = '#c98500', GRAU = 'rgba(139,151,166,.42)', TAG = 86400;
  const BEREICH = [['alles', 'Ganze Zeit', 0], ['90', '3 Monate', 90], ['30', '1 Monat', 30], ['7', '1 Woche', 7]];
  const SPALTEN = [['name', 'Aktie'], ['anfang', 'Kurs am Anfang'], ['jetzt', 'Kurs jetzt'], ['halten', 'Nur gehalten bis jetzt'], ['monat', 'Letzter Monat'], ['hoch', 'Höchster Stand'], ['tief', 'Tiefster Stand'], ['rueck', 'Größter Rückschlag']];
  let auftrag = null, d = null, fehler = '', schluessel = '', uhr = 0, nr = 0, an = '', bereich = 'alles', ordnung = ['halten', -1], grenze = 0, chart = null, reihen = new Map(), schnitt = null, L = null, marker = null;
  const zahl = Number.isFinite, proz = x => (zahl(x) ? `${x > 0 ? '+' : ''}${nf(1, 1).format(x)} %` : '–'), klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : '');
  const tag = t => new Date(t * 1000).toLocaleDateString('de-DE'), kurs = (v, w) => money(v, w, pdig(v));
  const name = s => auftrag?.papiere.find(x => x.symbol === s)?.name || s;
  const ziel = () => $('#asEntwicklung'), genau = () => d.schritt < TAG;
  /// Der letzte Wert bis zu diesem Zeitpunkt: Nachts hat eine Aktie keinen eigenen Punkt, eine Kryptowährung schon.
  function wertBei(p, t) {
    let a = 0, b = p.length - 1, x = null;
    while (a <= b) { const m = (a + b) >> 1; if (p[m][0] <= t) { x = p[m][1]; a = m + 1; } else b = m - 1; }
    return x;
  }

  /// Senkrechte Linien: Beginn des Prüfteils und Ende der Prüfung
  function markenZeichner() {
    let c = null, neu = () => {};
    const marken = () => [[grenze, 'Prüfteil ab hier'], [d && d.bis < d.jetzt - 3 * TAG ? d.bis : 0, 'Prüfung endet']].filter(x => x[0]);
    const maler = { draw: z => z.useBitmapCoordinateSpace(({ context: g, bitmapSize: s, horizontalPixelRatio: hr, verticalPixelRatio: vr }) => {
      const punkte = (schnitt || [...reihen.values()][0])?.data() || [];
      for (const [ts, text] of marken()) {
        const p = punkte.find(x => x.time >= ts), x = p ? c.timeScale().timeToCoordinate(p.time) : null;
        if (x === null) continue;
        g.save(); g.strokeStyle = g.fillStyle = '#8b97a6'; g.lineWidth = Math.max(1, Math.round(hr)); g.setLineDash([2 * vr, 4 * vr]);
        g.beginPath(); g.moveTo(Math.round(x * hr), 0); g.lineTo(Math.round(x * hr), s.height); g.stroke();
        const rechts = x * hr > s.width * 0.75;
        g.font = `${11 * vr}px system-ui, sans-serif`; g.textAlign = rechts ? 'right' : 'left'; g.fillText(text, (x + (rechts ? -6 : 6)) * hr, 14 * vr); g.restore();
      }
    }) };
    const ansicht = [{ zOrder: () => 'bottom', renderer: () => maler }];
    return { attached(p) { c = p.chart; neu = p.requestUpdate; }, detached() { c = null; neu = () => {}; }, updateAllViews() {}, paneViews: () => (c ? ansicht : []), neu: () => neu() };
  }

  /* ───────── Holen ───────── */
  /// { papiere: [{symbol, name}], von, bis }. Wird bei jeder Änderung am Formular gerufen und wartet, bis es ruhig ist.
  function zeigen(neu) {
    if (!kann('entwicklung') || !ziel()) return;
    const k = neu?.papiere?.length && neu.bis > neu.von ? `${neu.papiere.map(x => x.symbol)}|${Math.floor(neu.von / TAG)}|${Math.floor(neu.bis / TAG)}` : '';
    if (k === schluessel) return;
    schluessel = k; clearTimeout(uhr); nr++;
    grenze = 0;
    if (!k) { auftrag = d = null; weg(); ziel().innerHTML = ''; return; }
    if (d) $('.en-inhalt', ziel())?.classList.add('en-alt'); else ziel().innerHTML = '<div class="panel"><h2>So haben sich die Aktien entwickelt</h2><p class="muted">Kurse werden geholt …</p></div>';
    uhr = setTimeout(() => holen(neu, nr), 700);
  }
  async function holen(neu, meine) {
    try {
      const r = await api.post('/api/entwicklung', { symbole: neu.papiere.map(x => x.symbol), von: neu.von, bis: neu.bis });
      if (meine !== nr) return;
      auftrag = neu; d = r; fehler = ''; bereich = 'alles';
      if (!d.aktien.some(x => x.symbol === an)) an = d.aktien.length === 1 ? d.aktien[0].symbol : '';
      await zeichnen();
    } catch (e) {
      if (meine !== nr) return;
      schluessel = ''; d = null; weg();
      if (ziel()) ziel().innerHTML = `<div class="panel"><h2>So haben sich die Aktien entwickelt</h2><p class="neg">${esc(e.message)}</p></div>`;
    }
  }
  /// Bei vielen Aktien liegen mehrere Stunden in einem Punkt. Die angeklickte bekommt ihre Stundenkurse nach.
  async function verfeinern(s) {
    const x = d.aktien.find(y => y.symbol === s);
    if (!x || !x.fein || x.genau || d.schritt <= 3600) return;
    x.genau = true;
    try {
      const alt = d, r = await api.post('/api/entwicklung', { symbole: [s], von: d.von, bis: d.bis });
      if (alt !== d || !r.aktien[0]) return;
      x.punkte = r.aktien[0].punkte; reihen.get(s)?.setData(daten(x.punkte));
    } catch { x.genau = false; }
  }

  /* ───────── Zeichnen ───────── */
  const daten = p => p.map(([time, value]) => ({ time, value }));
  function weg() { chart?.remove(); chart = schnitt = marker = null; reihen = new Map(); }
  function karten() {
    const z = d.aktien.filter(x => !x.spaeter), g = [...d.aktien].sort((a, b) => b.halten - a.halten), k = (t, w, u, c = '') => `<div class="card"><div class="l">${t}</div><div class="v ${c}">${w}</div><div class="s muted">${u}</div></div>`;
    if (d.aktien.length === 1) {
      const x = g[0];
      return k('Nur gehalten bis jetzt', proz(x.halten), `${kurs(x.anfang, x.waehrung)} → ${kurs(x.jetzt, x.waehrung)}`, klasse(x.halten)) + k('Vom Höchststand entfernt', proz(x.vomHoch), `Höchststand am ${tag(x.hochTs)}`, klasse(x.vomHoch))
        + k('Größter Rückschlag', proz(x.rueck), 'vom vorigen Hoch bis zum Tief danach', klasse(x.rueck)) + k('Letzter Monat', proz(x.monat), `letzte Woche ${proz(x.woche)}`, klasse(x.monat));
    }
    const mitte = z.length ? z.reduce((a, x) => a + x.halten, 0) / z.length : NaN;
    return k(`Alle ${z.length} zusammen, nur gehalten`, proz(mitte), 'in jede gleich viel Geld, bis jetzt', klasse(mitte)) + k('Gestiegen', `${d.aktien.filter(x => x.halten > 0).length} von ${d.aktien.length}`, 'seit dem ersten Tag')
      + k('Beste Aktie', proz(g[0].halten), esc(name(g[0].symbol)), klasse(g[0].halten)) + k('Schwächste Aktie', proz(g.at(-1).halten), esc(name(g.at(-1).symbol)), klasse(g.at(-1).halten));
  }
  function tabelle() {
    const [was, r] = ordnung, wert = x => (was === 'name' ? name(x.symbol).toLowerCase() : x[was] ?? -Infinity), ende = d.bis < d.jetzt - 3 * TAG;
    const z = [...d.aktien].sort((a, b) => (was === 'name' ? wert(a).localeCompare(wert(b), 'de') : wert(a) - wert(b)) * r);
    const p = (x, u = '') => `<td class="r ${klasse(x)}">${proz(x)}${u ? `<br><small class="muted">${u}</small>` : ''}</td>`;
    return `<div class="table-wrap"><table class="tbl"><tr>${SPALTEN.map(([id, t], i) => `<th${i ? ' class="r"' : ''} aria-sort="${was !== id ? 'none' : r > 0 ? 'ascending' : 'descending'}"><button type="button" class="lv-sort" data-en-ord="${id}">${t}${was === id ? (r > 0 ? ' ↑' : ' ↓') : ''}</button></th>`).join('')}</tr>
      ${z.map(x => `<tr${x.symbol === an ? ' class="gewaehlt"' : ''}><td><button type="button" class="btn ghost small" data-en-an="${esc(x.symbol)}" aria-pressed="${x.symbol === an}" title="Im Bild hervorheben">${esc(name(x.symbol))}</button><br><small class="muted">${esc(x.symbol)}${x.spaeter ? ` · erst ab ${tag(x.ab)}, zählt nicht zum Durchschnitt` : ''}</small></td>
        <td class="r">${kurs(x.anfang, x.waehrung)}<br><small class="muted">${tag(x.ab)}</small></td><td class="r">${kurs(x.jetzt, x.waehrung)}<br><small class="muted">${tag(x.letzte)}</small></td>
        <td class="r ${klasse(x.halten)}"><b>${proz(x.halten)}</b>${ende ? `<br><small class="muted">bis Prüfungsende ${proz(x.bisEnde)}</small>` : ''}</td>${p(x.monat, `Woche ${proz(x.woche)}`)}${p(x.hoch, tag(x.hochTs))}${p(x.tief, tag(x.tiefTs))}${p(x.rueck)}</tr>`).join('')}</table></div>`;
  }
  function ruhe() {
    const x = d.aktien.find(y => y.symbol === an);
    $('.en-info', ziel()).innerHTML = x ? `<b>${esc(name(an))}</b>: jetzt ${kurs(x.jetzt, x.waehrung)}, seit dem ${tag(x.ab)} <b class="${klasse(x.halten)}">${proz(x.halten)}</b>, vom Höchststand ${proz(x.vomHoch)} entfernt.${x.bester ? ` Stärkster Tag ${proz(x.bester.wert)} am ${tag(x.bester.ts)}, schwächster ${proz(x.schlechtester.wert)} am ${tag(x.schlechtester.ts)}.` : ''}`
      : 'Fahr über das Bild für die Werte an einem Tag. Ein Klick auf eine Linie oder einen Namen in der Tabelle hebt die Aktie hervor.';
  }
  function faerben() {
    const allein = d.aktien.length === 1;
    for (const [s, r] of reihen) r.applyOptions(s === an ? { color: allein ? BLAU : GELB, lineWidth: 2, lastValueVisible: true, title: allein ? '' : name(s) } : { color: GRAU, lineWidth: 1, lastValueVisible: false, title: '' });
    if (reihen.has(an) && schnitt) reihen.get(an).setSeriesOrder(reihen.size);   // zuletzt gezeichnet, also obenauf
  }
  function ausschnitt() {
    const t = BEREICH.find(x => x[0] === bereich)[2], ts = chart.timeScale();
    if (!t) ts.fitContent(); else ts.setVisibleRange({ from: Math.max(d.von, d.jetzt - t * TAG), to: Math.max(...d.aktien.map(x => x.punkte.at(-1)[0])) });
  }
  function waehle(s) { an = s === an && d.aktien.length > 1 ? '' : s; faerben(); ruhe(); unten(); if (an) verfeinern(an); }
  function unten() {
    const e = $('.en-tabelle', ziel());
    e.innerHTML = tabelle();
    e.querySelectorAll('[data-en-an]').forEach(b => { b.onclick = () => waehle(b.dataset.enAn); });
    e.querySelectorAll('[data-en-ord]').forEach(b => { b.onclick = () => { const id = b.dataset.enOrd; ordnung = [id, ordnung[0] === id ? -ordnung[1] : id === 'name' ? 1 : -1]; unten(); }; });
  }
  async function zeichnen() {
    weg();
    const el = ziel(), ohne = d.fehler.length ? `<p class="muted">Ohne Kurse: ${d.fehler.map(x => `${esc(name(x.symbol))} (${esc(x.text)})`).join(', ')}</p>` : '';
    if (!el) return;
    if (!d.aktien.length) { el.innerHTML = `<div class="panel"><h2>So haben sich die Aktien entwickelt</h2>${ohne}</div>`; schluessel = ''; return; }
    const mehrere = d.schnitt.length > 0;
    el.innerHTML = `<div class="panel"><div class="panel-head"><h2>So ${d.aktien.length > 1 ? 'haben sich die Aktien' : `hat sich ${esc(name(d.aktien[0].symbol))}`} entwickelt</h2><span class="muted">nur gehalten, ${tag(d.von)} bis jetzt${d.aktien.some(x => x.fein) ? ', mit Stundenkursen' : ', mit Tageskursen'}</span></div>
      <div class="en-inhalt">${auftrag.hinweis ? `<p class="muted">${esc(auftrag.hinweis)}</p>` : ''}<div class="cards ma-karten">${karten()}</div>${ohne}
      <div class="btns hb-leiste">${BEREICH.filter(x => !x[2] || d.von < d.jetzt - x[2] * TAG).map(([id, t]) => `<button type="button" class="btn ghost small" data-en-zeit="${id}">${t}</button>`).join('')}
        ${mehrere ? `<span class="en-legende"><i style="background:${BLAU}"></i>Durchschnitt</span><span class="en-legende"><i style="background:${GELB}"></i>angeklickte Aktie</span><span class="en-legende"><i style="background:#8b97a6"></i>übrige</span>` : ''}</div>
      <div class="hb-bild en-bild"></div><p class="hb-info en-info" aria-live="polite"></p>
      <div class="en-tabelle"></div>
      <small class="hint">Alle Prozente zählen ab dem ersten Tag, ohne Gebühren und ohne Dividenden. Mausrad oder zwei Finger: vergrößern, ziehen: verschieben.
        TradingView Lightweight Charts™, Copyright © 2026 TradingView, Inc. <a href="https://www.tradingview.com/" target="_blank" rel="noopener">tradingview.com</a></small></div></div>`;
    unten(); ruhe();
    const bild = $('.en-bild', el), meine = nr;
    try { L = await window.handelsbild.bibliothek(); } catch (e) { bild.innerHTML = `<p class="neg">${esc(e.message)}</p>`; return; }
    if (meine !== nr || !bild.isConnected) return;
    const stil = getComputedStyle(document.documentElement), f = n => stil.getPropertyValue(n).trim();
    chart = L.createChart(bild, {
      autoSize: true, layout: { background: { color: 'transparent' }, textColor: f('--muted'), attributionLogo: true },
      grid: { vertLines: { visible: false }, horzLines: { color: f('--border') } }, rightPriceScale: { borderColor: f('--border'), scaleMargins: { top: 0.1, bottom: 0.08 } },
      timeScale: { borderColor: f('--border'), minBarSpacing: 0.02, timeVisible: genau() }, crosshair: { mode: L.CrosshairMode.Normal, horzLine: { visible: false, labelVisible: false } }, handleScroll: { vertTouchDrag: false },
      localization: { locale: 'de-DE', priceFormatter: proz, timeFormatter: ts => new Date(ts * 1000).toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', ...(genau() ? { hour: '2-digit', minute: '2-digit' } : {}) }) },
    });
    const linie = o => chart.addSeries(L.LineSeries, { priceLineVisible: false, crosshairMarkerVisible: false, ...o });
    for (const x of d.aktien) { const r = linie({ color: GRAU, lineWidth: 1, lastValueVisible: false }); r.setData(daten(x.punkte)); reihen.set(x.symbol, r); }
    if (mehrere) { schnitt = linie({ color: BLAU, lineWidth: 3, title: 'Durchschnitt' }); schnitt.setData(daten(d.schnitt)); }
    const erste = schnitt || reihen.values().next().value;
    erste.createPriceLine({ price: 0, color: '#8b97a6', lineWidth: 1, lineStyle: L.LineStyle.Dashed, axisLabelVisible: false, title: '' });
    marker = markenZeichner(); erste.attachPrimitive(marker);
    faerben();
    const knoepfe = () => el.querySelectorAll('[data-en-zeit]').forEach(b => { const j = b.dataset.enZeit === bereich; b.classList.toggle('gewaehlt', j); b.setAttribute('aria-pressed', j); });
    el.querySelectorAll('[data-en-zeit]').forEach(b => { b.onclick = () => { bereich = b.dataset.enZeit; ausschnitt(); knoepfe(); }; });
    knoepfe(); ausschnitt();

    const naechste = e => {
      let best = null, abstand = 24;
      for (const x of d.aktien) { const w = wertBei(x.punkte, e.time), y = w === null ? null : reihen.get(x.symbol).priceToCoordinate(w), a = y === null ? 99 : Math.abs(y - e.point.y); if (a < abstand) { abstand = a; best = { x, w }; } }
      return best;
    };
    chart.subscribeCrosshairMove(e => {
      if (!e.point || !e.time) { ruhe(); return; }
      const n = naechste(e), g = d.aktien.find(x => x.symbol === an), teil = (t, w, farbe) => `<span class="en-legende"><i style="background:${farbe}"></i><b class="${klasse(w)}">${proz(w)}</b> ${esc(t)}</span>`;
      const kursDann = x => { const w = wertBei(x.punkte, e.time); return w === null ? '' : ` (Kurs ${kurs(x.anfang * (1 + w / 100), x.waehrung)})`; };
      $('.en-info', el).innerHTML = `<b>${new Date(e.time * 1000).toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', ...(genau() ? { hour: '2-digit', minute: '2-digit' } : {}) })}</b> ${mehrere ? teil('Durchschnitt', wertBei(d.schnitt, e.time), BLAU) : ''}${g ? teil(name(g.symbol) + kursDann(g), wertBei(g.punkte, e.time), mehrere ? GELB : BLAU) : ''}${n && n.x !== g ? teil(name(n.x.symbol) + kursDann(n.x), n.w, '#8b97a6') : ''}`;
    });
    chart.subscribeClick(e => { const n = e.point && e.time ? naechste(e) : null; if (n && d.aktien.length > 1) waehle(n.x.symbol); });
    if (an) verfeinern(an);
    if (!bild.clientWidth) { const o = new ResizeObserver(() => { if (bild.clientWidth) { o.disconnect(); requestAnimationFrame(() => chart && ausschnitt()); } }); o.observe(bild); }
  }
  return { zeigen, prueftAb: ts => { if (ts > 0 && ts !== grenze) { grenze = ts; marker?.neu(); } } };
})();
