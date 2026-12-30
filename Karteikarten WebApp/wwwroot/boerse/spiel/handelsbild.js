/* Kursdiagramm mit senkrechten Linien: wann das Training wie viel verkauft hat (rot) und gekauft hat (grün).
   Gezeichnet mit „Lightweight Charts“ von TradingView (Apache 2.0, liegt in /lib/lightweight-charts). Die Bibliothek wird erst
   geladen, wenn das erste Diagramm gebraucht wird. Die Daten schreibt BoersenHandelsBuch.cs. */
'use strict';
window.handelsbild = (() => {
  const LIB = '/lib/lightweight-charts/lightweight-charts-5.4.0.js';
  let laden = null, nr = 0;
  const bibliothek = () => window.LightweightCharts ? Promise.resolve(window.LightweightCharts) : laden ||= new Promise((ja, nein) => {
    const s = document.createElement('script');
    s.src = LIB;
    s.onload = () => ja(window.LightweightCharts);
    s.onerror = () => { laden = null; s.remove(); nein(new Error('Das Diagramm konnte nicht geladen werden')); };
    document.head.appendChild(s);
  });
  const farbe = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();
  const offen = new Map();   // Diagramme, die noch auf der Seite stehen
  const aufraeumen = () => { for (const [el, c] of offen) if (!el.isConnected) { c.remove(); offen.delete(el); } };
  const datum = (ts, uhr) => new Date(ts * 1000).toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', ...(uhr ? { hour: '2-digit', minute: '2-digit' } : {}) });

  /// Der Platz im Ergebnis. Leer, wenn der Server noch kein Diagramm mitschickt.
  const platz = (d, id) => (d?.papiere?.length ? `<h3 class="probe-h3">Wann wie viel verkauft wurde</h3><div class="hb" id="${id}"></div>` : '');

  /// Mehrere Handel im selben Takt werden zu einer Linie
  function linien(handel) {
    const m = new Map();
    for (const h of handel) {
      const k = `${h.ts}|${h.kauf}`, x = m.get(k);
      if (x) { x.betrag += h.betrag; x.teile.push(h); } else m.set(k, { ts: h.ts, kauf: h.kauf, betrag: h.betrag, teile: [h] });
    }
    return [...m.values()].sort((a, b) => a.ts - b.ts);
  }

  /// Zeichnet die senkrechten Linien und ihre Beschriftung über den Kurs
  function linienZeichner(zustand) {
    let chart = null, neu = () => {};
    const maler = { draw(ziel) {
      ziel.useBitmapCoordinateSpace(({ context: c, bitmapSize: g, horizontalPixelRatio: hr, verticalPixelRatio: vr }) => {
        const x = ts => { const p = chart.timeScale().timeToCoordinate(ts); return p === null ? null : Math.round(p * hr); };
        c.save();
        const gx = x(zustand.grenze);
        if (gx !== null) {
          c.strokeStyle = zustand.farben.grau; c.lineWidth = Math.max(1, Math.round(hr)); c.setLineDash([2 * vr, 4 * vr]);
          c.beginPath(); c.moveTo(gx, 0); c.lineTo(gx, g.height); c.stroke();
        }
        const gross = 11 * vr;
        c.font = `600 ${gross}px system-ui, sans-serif`; c.textBaseline = 'middle';
        // Erst die Käufe, dann die Verkäufe: Die Verkäufe sollen obenauf liegen.
        for (const kauf of [true, false]) {
          if (!(kauf ? zustand.kaeufe : zustand.verkaeufe)) continue;
          const f = kauf ? zustand.farben.gruen : zustand.farben.rot;
          let letzte = -1e9;
          for (const l of zustand.linien) {
            if (l.kauf !== kauf) continue;
            const px = x(l.ts);
            if (px === null || px < -20 || px > g.width + 20) continue;
            const an = zustand.an === l;
            c.strokeStyle = f; c.globalAlpha = an ? 1 : kauf ? 0.45 : 0.85;
            c.lineWidth = Math.max(1, Math.round((an ? 3 : kauf ? 1 : 1.5) * hr));
            c.setLineDash(kauf ? [5 * vr, 4 * vr] : []);
            c.beginPath(); c.moveTo(px, 0); c.lineTo(px, g.height); c.stroke();
            // Beschriftung nur, wo Platz ist. Beim Hineinzoomen kommen die übrigen dazu.
            if (!zustand.betraege || (!an && px - letzte < 16 * hr)) continue;
            letzte = px;
            const text = `${kauf ? '+' : '−'}${zustand.geld(l.betrag)}${!kauf && l.teile.length === 1 ? ` · ${nf(0).format(l.teile[0].anteil)} %` : ''}`;
            c.save();
            c.globalAlpha = 1;
            c.translate(px + 8 * hr, kauf ? g.height - 6 * vr : 6 * vr);
            c.rotate(-Math.PI / 2);
            c.textAlign = kauf ? 'left' : 'right';
            const breit = c.measureText(text).width, ab = kauf ? 0 : -breit;
            c.fillStyle = zustand.farben.flaeche; c.globalAlpha = 0.8;
            c.fillRect(ab - 2 * vr, -gross * 0.6, breit + 4 * vr, gross * 1.2);
            c.globalAlpha = 1; c.fillStyle = f; c.fillText(text, 0, 0);
            c.restore();
          }
        }
        c.restore();
      });
    } };
    const ansicht = [{ zOrder: () => 'top', renderer: () => maler }];
    return { attached(p) { chart = p.chart; neu = p.requestUpdate; }, detached() { chart = null; neu = () => {}; }, updateAllViews() {}, paneViews: () => (chart ? ansicht : []), neu: () => neu() };
  }

  /// el: das leere Element aus platz(); d: „diagramm“ aus der Antwort; opt: { waehrung, grundstock }
  async function zeigen(el, d, opt = {}) {
    if (!el || !d?.papiere?.length) return;
    aufraeumen();
    const w = opt.waehrung || base(), id = `hb${++nr}`;
    const z = { nr: 0, verkaeufe: true, kaeufe: true, betraege: true, bereich: 'pruef' };
    const knopf = (k, t, titel) => `<button type="button" class="btn ghost small" data-hb="${k}" title="${titel}">${t}</button>`;
    el.innerHTML = `
      ${d.papiere.length > 1 ? `<div class="btns hb-leiste"><label class="muted" for="${id}w">Wertpapier</label><select id="${id}w">${d.papiere.map((p, i) => `<option value="${i}">${esc(p.name || p.symbol)} (${nf(0).format(p.handel.filter(h => !h.kauf).length)} Verkäufe)</option>`).join('')}</select></div>` : ''}
      <div class="btns hb-leiste">${knopf('pruef', 'Prüfteil', 'Der Abschnitt, der zählt')}${knopf('alles', 'Ganzer Zeitraum', 'Lernteil und Prüfteil')}
        ${knopf('verkaeufe', '<i class="hb-strich rot"></i>Verkäufe', 'Rote Linien ein- und ausblenden')}${knopf('kaeufe', '<i class="hb-strich gruen"></i>Käufe', 'Grüne Linien ein- und ausblenden')}${knopf('betraege', 'Beträge', 'Beschriftung ein- und ausblenden')}</div>
      <div class="hb-bild"><p class="muted">Diagramm wird geladen …</p></div>
      <p class="hb-info" aria-live="polite"></p>
      <small class="hint">Mausrad oder zwei Finger: vergrößern, ziehen: verschieben. Die Prozentzahl sagt, welcher Teil des Bestands verkauft wurde. Die gepunktete graue Linie ist der Beginn des Prüfteils, dort fängt das Training wieder mit dem Startgeld an.
        ${opt.grundstock ? 'Der Grundstock steht nicht im Bild: Er wird am Anfang gekauft und nie verkauft.' : ''}
        TradingView Lightweight Charts™, Copyright © 2026 TradingView, Inc. <a href="https://www.tradingview.com/" target="_blank" rel="noopener">tradingview.com</a></small>`;
    const bild = $('.hb-bild', el), info = $('.hb-info', el);
    let L;
    try { L = await bibliothek(); } catch (e) { bild.innerHTML = `<p class="neg">${esc(e.message)}</p>`; return; }
    if (!bild.isConnected) return;
    bild.innerHTML = '';
    z.farben = { rot: farbe('--red'), gruen: farbe('--green'), grau: farbe('--muted'), flaeche: farbe('--panel') };
    z.geld = v => money(v, w).replace(/,00(?=\D*$)/, '');
    const rand = farbe('--border');
    const fein = p => p.kurse.length > 1 && (p.kurse.at(-1)[0] - p.kurse[0][0]) / p.kurse.length < 80000;
    const chart = L.createChart(bild, {
      autoSize: true,
      layout: { background: { color: 'transparent' }, textColor: z.farben.grau, attributionLogo: true },
      grid: { vertLines: { visible: false }, horzLines: { color: rand } },
      rightPriceScale: { borderColor: rand, scaleMargins: { top: 0.12, bottom: 0.12 } },
      timeScale: { borderColor: rand, minBarSpacing: 0.05 },
      crosshair: { mode: L.CrosshairMode.Normal },
      // Seite scrollen geht vor: Senkrechtes Wischen gehört am Handy der Seite.
      handleScroll: { vertTouchDrag: false },
      localization: { locale: 'de-DE', priceFormatter: v => nf(2, pdig(v)).format(v), timeFormatter: ts => datum(ts, fein(d.papiere[z.nr])) },
    });
    offen.set(bild, chart);
    const reihe = chart.addSeries(L.AreaSeries, { lineColor: farbe('--accent'), topColor: 'rgba(79,140,255,.22)', bottomColor: 'rgba(79,140,255,0)', lineWidth: 2, priceLineVisible: false });
    const zeichner = linienZeichner(z);
    reihe.attachPrimitive(zeichner);

    const satz = l => {
      const p = d.papiere[z.nr], h = l.teile;
      return `<b class="${l.kauf ? 'pos' : 'neg'}">${l.kauf ? 'Gekauft' : 'Verkauft'} am ${datum(l.ts, fein(p))}: ${z.geld(l.betrag)}</b> bei Kurs ${nf(2, pdig(h[0].kurs)).format(h[0].kurs)}`
        + (l.kauf ? '' : ` · ${h.map(x => `${nf(0, 1).format(x.anteil)} % des Bestands${x.grund ? `, Grund: ${esc(x.grund)}` : ''}`).join(' · ')}`);
    };
    const uebersicht = () => {
      const h = d.papiere[z.nr].handel.filter(x => z.bereich === 'alles' || x.pruef), v = h.filter(x => !x.kauf), k = h.length - v.length;
      info.innerHTML = `${z.bereich === 'alles' ? 'Im ganzen Zeitraum' : 'Im Prüfteil'}: ${v.length ? `<b>${nf(0).format(v.length)} ${v.length === 1 ? 'Verkauf' : 'Verkäufe'}</b> für zusammen ${z.geld(v.reduce((s, x) => s + x.betrag, 0))}` : '<b>kein Verkauf</b>'}, ${nf(0).format(k)} ${k === 1 ? 'Kauf' : 'Käufe'}. <span class="muted">Fahr über eine Linie oder tippe sie an, dann steht hier mehr dazu.</span>`;
    };
    const ausschnitt = () => {
      const p = d.papiere[z.nr], n = p.kurse.length, ab = z.bereich === 'pruef' ? Math.max(0, p.kurse.findIndex(x => x[0] >= d.grenze)) : 0;
      chart.timeScale().setVisibleLogicalRange({ from: ab - 1, to: n });
    };
    const knoepfe = () => el.querySelectorAll('[data-hb]').forEach(b => {
      const k = b.dataset.hb, an = k === 'pruef' || k === 'alles' ? z.bereich === k : z[k];
      b.classList.toggle('gewaehlt', an); b.setAttribute('aria-pressed', an);
    });
    const papier = () => {
      const p = d.papiere[z.nr];
      z.linien = linien(p.handel); z.an = null; z.grenze = d.grenze;
      // Die Bibliothek verlangt streng aufsteigende Zeiten.
      let vor = -Infinity;
      reihe.setData(p.kurse.filter(x => x[0] > vor && (vor = x[0], true)).map(([time, value]) => ({ time, value })));
      chart.timeScale().applyOptions({ timeVisible: fein(p) });
      ausschnitt(); uebersicht();
    };
    chart.subscribeCrosshairMove(e => {
      let naechste = null, abstand = 9;
      if (e.point) for (const l of z.linien) {
        if (!(l.kauf ? z.kaeufe : z.verkaeufe)) continue;
        const px = chart.timeScale().timeToCoordinate(l.ts), a = px === null ? 99 : Math.abs(px - e.point.x) + (l.kauf ? 0.5 : 0);
        if (a < abstand) { abstand = a; naechste = l; }
      }
      if (naechste === z.an) return;
      z.an = naechste;
      if (naechste) info.innerHTML = satz(naechste); else uebersicht();
      zeichner.neu();
    });
    el.querySelectorAll('[data-hb]').forEach(b => b.onclick = () => {
      const k = b.dataset.hb;
      if (k === 'pruef' || k === 'alles') { z.bereich = k; ausschnitt(); uebersicht(); } else z[k] = !z[k];
      knoepfe(); zeichner.neu();
    });
    if ($(`#${id}w`)) $(`#${id}w`).onchange = e => { z.nr = +e.target.value; papier(); };
    knoepfe(); papier();
    // In einem verborgenen Reiter ist das Bild null Pixel breit, dann gilt der Ausschnitt erst beim Aufklappen.
    if (!bild.clientWidth) { const o = new ResizeObserver(() => { if (bild.clientWidth) { o.disconnect(); requestAnimationFrame(ausschnitt); } }); o.observe(bild); }
  }

  /// Massentest und Live heben die einzelnen Handel nicht auf. Hier wird nachgerechnet und in einem Fenster gezeigt.
  async function fenster(titel, holen, hinweis) {
    modal(`<h2>${esc(titel)}</h2><p id="hbText">Wird gerechnet, das dauert meist unter einer Minute …</p><div class="hb" id="hbFenster"></div><div class="btns"><button type="button" class="btn" data-close>Schließen</button></div>`);
    const text = $('#hbText'), ziel = $('#hbFenster');
    try {
      const r = await holen();
      if (!r.diagramm) throw new Error('Der Server hat kein Diagramm geschickt');
      // Inzwischen geschlossen oder ein anderes Fenster offen: nichts mehr zeichnen
      if (!text.isConnected || $('#modalBg').classList.contains('hidden')) return;
      text.innerHTML = hinweis(r);
      await zeigen(ziel, r.diagramm, { grundstock: r.grundstock });
    } catch (e) { text.innerHTML = `<span class="neg">${esc(e.message)}</span>`; }
  }
  return { platz, zeigen, fenster, bibliothek };
})();
