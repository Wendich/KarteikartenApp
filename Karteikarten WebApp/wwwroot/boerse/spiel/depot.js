'use strict';
/* Börsenspiel – Reiter „Depot“.

   Von oben nach unten: Wert und Kurve, daneben die Rechnung „Einsatz + Gewinne = Gesamtwert“, dann die Depot-Karte
   (Fläche = Wert, Farbe = Gewinn) neben der Aufteilung (extras.js), die Positionen und die Fonds.

   Diese Datei wird vor app.js geladen, damit renderOverview() beim ersten Spielstand schon da ist. Sie greift erst in
   ihren Funktionen auf die Hilfen aus app.js zu ($, S, money, …), auf oberster Ebene geht das noch nicht. */

const depotMerken = (k, v) => { try { localStorage.setItem('boerse-depot-' + k, JSON.stringify(v)); } catch { /* privates Fenster */ } };
const depotGemerkt = (k, sonst) => { try { return JSON.parse(localStorage.getItem('boerse-depot-' + k)) ?? sonst; } catch { return sonst; } };

const DEPOT = {
  tage: depotGemerkt('tage', 0),                         // Zeitraum der Kurve, 0 = alles
  farbe: depotGemerkt('farbe', 'heute'),                 // Depot-Karte: heute | gesamt
  sort: depotGemerkt('sort', { k: 'wert', auf: false }),
  offen: new Set(depotGemerkt('offen', [])),             // aufgeklappte Fonds
  ruhen: depotGemerkt('ruhen', false),                   // „Aufgehobene Fonds“ aufgeklappt
  suche: '', bereit: false,
};

/* Dieselbe Münze gibt es beim Kursdienst in Euro und in Dollar (SOL-EUR, SOL-USD). Gekauft und verkauft wird je Kürzel, denn Agenten und Orders
   hängen daran. Im Depot steht darüber eine Summenzeile. */
const muenze = p => /^(.+)-(EUR|USD)$/.exec(p.symbol)?.[1] || null;
const muenzName = p => p.name.replace(/ (EUR|USD)$/, '');

/// Schreibt nur, wenn sich etwas geändert hat. Der Stand kommt alle zehn Sekunden neu; sonst verlöre die Tastatur jedes Mal ihren Platz.
function depotSetzen(el, html) {
  if (el._html === html) return;
  const f = el.contains(document.activeElement) ? document.activeElement.dataset.fk : null;
  el.innerHTML = html; el._html = html;
  if (f) [...el.querySelectorAll('[data-fk]')].find(x => x.dataset.fk === f)?.focus({ preventScroll: true });
}

/* ───────── Rechnen ───────── */
/// „Heute“ je Wertpapier. Dieselbe Rechnung wie BoersenSpiel.TagesAenderung auf dem Server, damit die Zeilen zur Zahl oben passen.
function depotHeute() {
  const mitternacht = new Date(S.now * 1000).setHours(0, 0, 0, 0) / 1000, je = new Map();
  for (const t of S.transactions) if (t.ts >= S.now - 36 * 3600) je.set(t.symbol, [...(je.get(t.symbol) || []), t]);
  return p => {
    const q = p.quote || {};
    if (q.priceBase == null || q.prevClose == null) return null;
    const beginn = q.start != null && q.start <= S.now ? q.start : mitternacht;
    let kauf = 0, verkauf = 0, geld = 0;
    for (const t of je.get(p.symbol) || []) {
      if (t.ts < beginn) continue;
      if (t.side === 'buy') { kauf += t.qty; geld -= t.gross; } else { verkauf += t.qty; geld += t.gross; }
    }
    return p.qty * q.priceBase + geld - Math.max(0, p.qty - kauf + verkauf) * q.prevClose * (q.fx ?? 1);
  };
}

/// Positionen mit allem, wonach sortiert und gefiltert wird. Eine Münze in zwei Währungen ist ein Eintrag mit zwei Teilen.
function depotEintraege() {
  const heute = depotHeute(), g = new Map(), fonds = new Map((S.fonds || []).map(f => [f.id, f.name])), halter = new Map();
  for (const a of S.agents || []) {
    if (!(a.heldQty > 1e-9)) continue;
    halter.set(a.symbol, (halter.get(a.symbol) || new Set()).add(fonds.get(a.fondsId) || 'Agent'));
  }
  for (const p of S.positions) {
    const k = muenze(p) || p.symbol;
    g.set(k, [...(g.get(k) || []), { ...p, heute: heute(p), halter: [...(halter.get(p.symbol) || [])] }]);
  }
  return [...g.values()].map(teile => {
    const su = f => teile.reduce((s, p) => s + (p[f] || 0), 0), wert = su('value'), kosten = su('cost');
    const tag = teile.some(p => p.heute != null) ? su('heute') : null;
    return {
      teile, wert, kosten, heute: tag, qty: su('qty'), anteil: su('weight'), gv: wert - kosten,
      gvPct: kosten ? (wert - kosten) / kosten * 100 : 0,
      kurs: teile[0].quote?.changePct ?? null,
      heutePct: teile.length === 1 ? teile[0].quote?.changePct ?? null : tag != null && wert - tag > 0 ? tag / (wert - tag) * 100 : null,
      name: teile.length > 1 ? muenzName(teile[0]) : teile[0].name,
    };
  });
}

/// Verlauf im gewählten Zeitraum samt Gewinn an jeder Stelle. Ein- und Auszahlungen zählen nicht als Gewinn.
function depotVerlauf() {
  const alle = S.history, ab = S.now - DEPOT.tage * 86400;
  const i = DEPOT.tage ? alle.findIndex(p => p[0] >= ab) : 0;
  const ganz = !DEPOT.tage || i <= 0;                    // das Spiel ist jünger als der Zeitraum
  const punkte = ganz ? alle : alle.slice(i - 1);        // ab dem letzten Stand davor
  const start = punkte[0];
  const eingezahlt = bis => S.deposits.reduce((s, d) => s + (d.ts <= bis && (ganz || d.ts > start[0]) ? d.amount : 0), 0);
  return {
    punkte, ganz,
    gewinn(p) {
      const basis = (ganz ? 0 : start[1]) + eingezahlt(p[0]), g = p[1] - basis;
      return { g, pct: basis > 0 ? g / basis * 100 : 0 };
    },
    jetzt() {
      if (ganz) return { g: S.pnl, pct: S.pnlPct };
      return this.gewinn([S.now, S.total]);
    },
  };
}

/* ───────── Kopf: Wert, Kurve, Rechnung ───────── */
const DEPOT_ZEIT = { 1: 'in 24 Stunden', 7: 'in 7 Tagen', 30: 'in 30 Tagen', 365: 'in 12 Monaten' };
function depotKopf(neu) {
  const v = depotVerlauf(), jetzt = v.jetzt(), kurve = $('#histChart');
  const zeigen = p => {
    const x = p ? v.gewinn(p) : jetzt;
    $('#dkWert').textContent = money(p ? p[1] : S.total);
    $('#dkDelta').innerHTML = `<b class="${cls(x.g)}">${signed(x.g)} (${pct(x.pct)})</b> <span class="muted">${
      p ? 'bis ' + dt(p[0]) : v.ganz ? 'seit Spielbeginn' : DEPOT_ZEIT[DEPOT.tage]}</span>`;
  };
  // Wer gerade mit der Maus auf der Kurve steht, soll seine Stelle nicht verlieren.
  if (neu || !kurve.querySelector('.chart-tip:not(.hidden)')) {
    lineChart(kurve, v.punkte, {
      fmtY: (w, d) => nf(Math.min(d, 2)).format(w) + ' ' + cs(base()), color: jetzt.g >= 0 ? 'var(--green)' : 'var(--red)',
      empty: 'Der Verlauf wird alle 5 Minuten aufgezeichnet', bei: zeigen,
    });
    zeigen(null);
  }
  const vortag = S.positionsValue - S.dayChange;
  $('#dkHeute').innerHTML = `Heute <b class="${cls(S.dayChange)}">${signed(S.dayChange)}${vortag > 0 ? ` (${pct(S.dayChange / vortag * 100)})` : ''}</b>`;

  const div = S.dividendsTotal || 0, kt = S.kiTeamGewinn || 0, rest = S.pnl - S.unrealized - S.realized - div - kt;
  const zeile = (l, w, k = '', hilfe = '') => `<div class="${k}"${hilfe ? ` title="${esc(hilfe)}"` : ''}><dt>${l}</dt><dd>${w}</dd></div>`;
  const farbig = w => `<span class="${cls(w)}">${signed(w)}</span>`;
  const angelegt = S.total > 0 ? Math.max(0, Math.min(100, S.positionsValue / S.total * 100)) : 0;
  depotSetzen($('#dkBilanz'), `<h2>So setzt es sich zusammen</h2><dl>
      ${zeile('Eingezahlt', money(S.netDeposits))}
      ${zeile('Offene Positionen', farbig(S.unrealized), '', 'Gewinn oder Verlust auf das, was jetzt im Depot liegt. Kaufgebühren sind abgezogen.')}
      ${zeile('Verkauftes', farbig(S.realized), '', `Gewinn oder Verlust aus Verkäufen. Gebühren insgesamt: ${money(S.fees)}`)}
      ${zeile('Dividenden', farbig(div))}
      ${S.kiTeam || Math.abs(kt) >= 0.01 ? zeile('KI-Team', farbig(kt), '', 'Gewinn oder Verlust des Geldes, das du dem KI-Team gegeben hast. Nachgerechnet nach jedem Börsentag.') : ''}
      ${Math.abs(rest) >= 0.01 ? zeile('Sonstiges', farbig(rest)) : ''}
      ${zeile('Gesamtwert', money(S.total), 'summe')}
    </dl>
    <div class="dk-balken" role="img" aria-label="${nf(0).format(angelegt)} % angelegt"><i style="width:${angelegt.toFixed(1)}%"></i></div>
    <dl>
      ${zeile('Angelegt', `${money(S.positionsValue)} <small>${nf(0).format(angelegt)} %</small>`)}
      ${S.kiTeam ? zeile('Davon beim KI-Team', money(S.kiTeam)) : ''}
      ${S.reserved > 0.005 ? zeile('Für Orders reserviert', money(S.reserved)) : ''}
      ${zeile('Frei verfügbar', money(S.available))}
    </dl>`);
}

/* ───────── Depot-Karte ─────────
   Die Marktkarte der Börsenseiten, nur mit dem eigenen Depot: Man sieht mit einem Blick, was viel wiegt und was sich bewegt.
   Die Kacheln legt das übliche Verfahren „squarified treemap“: Zeile um Zeile, solange sie dadurch quadratischer werden. */
function depotKacheln(werte, B, H) {
  const ges = werte.reduce((s, w) => s + w, 0), aus = [];
  if (!(ges > 0)) return aus;
  const fl = werte.map(w => w / ges * B * H);
  let x = 0, y = 0, b = B, h = H, i = 0;
  const schief = (reihe, s, kurz) => Math.max(kurz * kurz * reihe[0] / (s * s), s * s / (kurz * kurz * reihe[reihe.length - 1]));
  while (i < fl.length) {
    const kurz = Math.min(b, h), reihe = [fl[i]];
    let s = fl[i], n = i + 1;
    while (n < fl.length && schief([...reihe, fl[n]], s + fl[n], kurz) <= schief(reihe, s, kurz)) { reihe.push(fl[n]); s += fl[n]; n++; }
    const dick = s / kurz;
    let lauf = 0;
    for (const f of reihe) {
      const lang = f / dick;
      aus.push(b >= h ? { x, y: y + lauf, b: dick, h: lang } : { x: x + lauf, y, b: lang, h: dick });
      lauf += lang;
    }
    if (b >= h) { x += dick; b -= dick; } else { y += dick; h -= dick; }
    i = n;
  }
  return aus;
}
function depotKarte(liste) {
  const el = $('#dkKarte'), da = liste.filter(e => e.wert > 0).sort((a, b) => b.wert - a.wert);
  $('#dkKartePanel').hidden = !da.length;
  if (!da.length) return;
  const B = el.clientWidth || 600, H = el.clientHeight || 300, voll = DEPOT.farbe === 'heute' ? 3 : 20;
  const k = depotKacheln(da.map(e => e.wert), B, H);
  depotSetzen(el, da.map((e, i) => {
    const w = DEPOT.farbe === 'heute' ? e.heutePct : e.gvPct, r = k[i], st = w == null ? 0 : Math.min(1, Math.abs(w) / voll);
    const farbe = w == null || Math.abs(w) < 0.005 ? 'var(--panel2)' : `rgba(${w > 0 ? '34,197,94' : '240,82,82'},${(0.12 + 0.4 * st).toFixed(2)})`;
    const groesse = r.b < 46 || r.h < 26 ? 'leer' : r.b < 92 || r.h < 48 ? 'klein' : r.b > 190 && r.h > 110 ? 'gross' : '';
    const text = `${e.name}: ${money(e.wert)}, ${DEPOT.farbe === 'heute' ? 'heute' : 'seit Kauf'} ${pct(w)}`;
    const kurz = e.teile[0].symbol.replace(/[.-][A-Z]+$/, '');
    return `<button type="button" class="kachel ${groesse}" data-sym="${esc(e.teile[0].symbol)}" data-fk="${esc(e.teile[0].symbol)}" title="${esc(text)}" aria-label="${esc(text)}"
      style="left:${(r.x / B * 100).toFixed(2)}%;top:${(r.y / H * 100).toFixed(2)}%;width:${(r.b / B * 100).toFixed(2)}%;height:${(r.h / H * 100).toFixed(2)}%;background-color:${farbe}">${
      groesse === 'leer' ? '' : `<b>${esc(groesse === 'klein' ? kurz : e.name)}</b><span>${pct(w)}</span>`}</button>`;
  }).join(''));
}

/* ───────── Positionen ───────── */
const DEPOT_SPALTEN = [
  ['name', 'Wertpapier', '', e => e.name.toLowerCase()],
  ['kurs', 'Kurs', 'r breit', e => e.kurs],
  ['qty', 'Stück', 'r breit', e => e.qty],
  ['wert', 'Wert', 'r', e => e.wert],
  ['heute', 'Heute', 'r breit', e => e.heute],
  ['gv', 'Gewinn', 'r', e => e.gv],
];
function depotPositionen(liste) {
  const { k, auf } = DEPOT.sort, wert = (DEPOT_SPALTEN.find(s => s[0] === k) || DEPOT_SPALTEN[3])[3];
  const wort = DEPOT.suche.trim().toLowerCase();
  const passt = e => !wort || e.name.toLowerCase().includes(wort)
    || e.teile.some(p => p.symbol.toLowerCase().includes(wort) || p.halter.some(h => h.toLowerCase().includes(wort)));
  const zeigen = liste.filter(passt).sort((a, b) => {
    const x = wert(a), y = wert(b);
    if (x == null || y == null) return (x == null) - (y == null);   // ohne Kurs immer ans Ende
    return (typeof x === 'string' ? x.localeCompare(y, 'de') : x - y) * (auf ? 1 : -1) || b.wert - a.wert;
  });
  $('#posSuche').hidden = liste.length < 8 && !wort;
  $('#posInfo').textContent = !liste.length ? '' : wort ? `${zeigen.length} von ${liste.length}` : String(liste.length);

  const geld = (w, p) => w == null ? '<span class="muted">–</span>' : `<span class="${cls(w)}">${signed(w)}</span>${p == null ? '' : `<div class="sub ${cls(w)}">${pct(p)}</div>`}`;
  const anteil = a => `<div class="sub"><span class="weight"><i style="width:${Math.min(100, a).toFixed(1)}%"></i></span>${nf(1).format(a)} %</div>`;
  const marken = h => h.slice(0, 3).map(x => `<span class="dk-marke">${esc(x)}</span>`).join('')
    + (h.length > 3 ? `<span class="dk-marke" title="${esc(h.slice(3).join(', '))}">+${h.length - 3}</span>` : '');
  const zeile = (p, e, teil) => {
    const q = p.quote || {}, s = esc(p.symbol);
    return `<tr class="click${teil ? ' fonds-unter' : ''}" data-sym="${s}">
      <td${teil ? ' class="ein"' : ''}><button type="button" class="dk-name" data-fk="n${s}">${esc(p.name)}</button><div class="sub">${s} ${marken(p.halter)}</div></td>
      <td class="r breit">${px(q.price, q.currency)}<div class="sub ${cls(q.changePct)}">${q.price == null ? 'kein Kurs' : pct(q.changePct)}</div></td>
      <td class="r breit">${qf(p.qty)}<div class="sub" title="Durchschnittlicher Kaufpreis samt Gebühren">Ø ${money(p.avg)}</div></td>
      <td class="r"><b>${money(p.value)}</b>${anteil(p.weight)}</td>
      <td class="r breit">${geld(p.heute)}</td>
      <td class="r">${geld(p.pnl, p.pnlPct)}</td>
      <td class="breit"><div class="acts"><button type="button" class="btn ghost small dk-kauf" data-act="buy" data-fk="k${s}" aria-label="${esc(p.name)} kaufen">Kaufen</button><button type="button" class="btn ghost small dk-verkauf" data-act="sell" data-fk="v${s}" aria-label="${esc(p.name)} verkaufen">Verkaufen</button></div></td></tr>`;
  };
  const rows = zeigen.map(e => e.teile.length === 1 ? zeile(e.teile[0], e) : `<tr class="fonds-zeile">
      <td><div class="name">${esc(e.name)} zusammen</div><div class="sub">${e.teile.map(p => esc(p.symbol)).join(' + ')}</div></td>
      <td class="r breit">${px(e.wert / e.qty, base())}</td>
      <td class="r breit">${qf(e.qty)}<div class="sub">Ø ${money(e.kosten / e.qty)}</div></td>
      <td class="r"><b>${money(e.wert)}</b>${anteil(e.anteil)}</td>
      <td class="r breit">${geld(e.heute)}</td>
      <td class="r">${geld(e.gv, e.gvPct)}</td><td class="breit"></td></tr>${e.teile.map(p => zeile(p, e, true)).join('')}`).join('');

  const kopf = `<thead><tr>${DEPOT_SPALTEN.map(([id, name, kl]) => `<th class="${kl}"${id === k ? ` aria-sort="${auf ? 'ascending' : 'descending'}"` : ''}><button type="button" class="dk-sort" data-sort="${id}" data-fk="s${id}">${name}<i aria-hidden="true">${id === k ? (auf ? '▲' : '▼') : ''}</i></button></th>`).join('')}<th class="breit"></th></tr></thead>`;
  const su = f => zeigen.reduce((s, e) => s + (e[f] || 0), 0), kosten = su('kosten');
  const fuss = zeigen.length > 1 ? `<tfoot><tr><td>${wort ? 'Summe der Auswahl' : 'Summe'}</td><td class="breit"></td><td class="breit"></td><td class="r">${money(su('wert'))}</td>
      <td class="r breit" title="Ohne Wertpapiere, die heute ganz verkauft wurden">${geld(su('heute'))}</td><td class="r">${geld(su('gv'), kosten ? su('gv') / kosten * 100 : null)}</td><td class="breit"></td></tr></tfoot>` : '';
  depotSetzen($('#posTable'), rows ? `${kopf}<tbody>${rows}</tbody>${fuss}`
    : wort ? `<tbody><tr class="empty-row"><td>Keine Position passt zu „${esc(DEPOT.suche.trim())}“.</td></tr></tbody>`
      : `<tbody><tr class="empty-row"><td>Dein Depot ist noch leer. Du hast ${money(S.available)} zum Anlegen.<br><button type="button" class="btn" data-erstes>Wertpapier suchen</button></td></tr></tbody>`);
}

/* ───────── Fonds ─────────
   Ein Fonds besitzt nichts: Seine Agenten kaufen auf deinen Namen, und die Stücke stehen oben bei den Positionen – dort mit
   dem Namen des Fonds als Marke. Hier steht die Klammer darum. Gezählt wird, was die Agenten selbst führen (heldQty, heldCost).
   Ein Klick auf die Zeile öffnet den Fonds (fonds.js → fondsOeffnen), der Pfeil klappt seine Wertpapiere auf. */
function depotFonds() {
  const alle = S.fonds || [], laufen = alle.filter(f => f.laeuft);
  const ruhen = alle.filter(f => !f.laeuft).sort((a, b) => b.nummer - a.nummer);
  const zeilen = laufen.map(f => {
    const ag = (S.agents || []).filter(a => a.fondsId === f.id), je = new Map();
    let gebucht = 0, warten = 0;
    for (const a of ag) {
      gebucht += a.realized || 0; warten += (a.pending || []).length;
      if (!(a.heldQty > 1e-9)) continue;
      // In der Spielwährung wie heldCost. Mit dem Dollarkurs stünde bei Papieren in Dollar ein falscher Gewinn.
      const kurs = S.quotes?.[a.symbol]?.priceBase, v = je.get(a.symbol) || { name: a.name, qty: 0, kosten: 0, wert: 0 };
      v.qty += a.heldQty; v.kosten += a.heldCost || 0; v.wert += kurs != null ? a.heldQty * kurs : a.heldCost || 0;
      je.set(a.symbol, v);
    }
    const teile = [...je].sort((a, b) => b[1].wert - a[1].wert);
    const wert = teile.reduce((s, x) => s + x[1].wert, 0), kosten = teile.reduce((s, x) => s + x[1].kosten, 0);
    const gv = wert - kosten + gebucht, offen = DEPOT.offen.has(f.id), id = esc(f.id);
    return `<tr class="click" data-fonds="${id}">
      <td><div class="dk-fonds"><button type="button" class="iconbtn" data-klapp="${id}" data-fk="p${id}" aria-expanded="${offen}" aria-label="Wertpapiere von ${esc(f.name)} ${offen ? 'zuklappen' : 'aufklappen'}">▸</button>
        <div><button type="button" class="dk-name" data-fk="f${id}">${esc(f.name)}</button><div class="sub">${f.modus === 'auto' ? 'handelt selbst' : 'schlägt nur vor'}, seit ${dt(f.gestartet, false)}${
          warten ? ` <span class="dk-marke warten">${warten} ${warten === 1 ? 'Vorschlag wartet' : 'Vorschläge warten'}</span>` : ''}</div></div></div></td>
      <td class="r breit">${teile.length} von ${(f.papiere || []).length || ag.length}<div class="sub">gekauft</div></td>
      <td class="r breit">${money(f.einsatzLive)}</td>
      <td class="r"><b>${money(wert)}</b></td>
      <td class="r breit ${cls(gebucht)}">${signed(gebucht)}</td>
      <td class="r ${cls(gv)}"><b>${signed(gv)}</b></td></tr>`
      + (!offen ? '' : teile.map(([sym, v]) => `<tr class="click fonds-unter" data-sym="${esc(sym)}">
        <td class="ein"><button type="button" class="dk-name" data-fk="u${id}${esc(sym)}">${esc(v.name || sym)}</button><div class="sub">${esc(sym)}</div></td>
        <td class="r breit">${qf(v.qty)}<div class="sub">Stück</div></td><td class="r breit">${money(v.kosten)}</td><td class="r">${money(v.wert)}</td><td class="breit"></td>
        <td class="r ${cls(v.wert - v.kosten)}">${signed(v.wert - v.kosten)}</td></tr>`).join('')
        || '<tr class="fonds-unter"><td class="ein muted" colspan="6">Noch nichts gekauft. Die Agenten warten auf ein Kaufsignal.</td></tr>');
  }).join('');

  // Aufgehobene Fonds besitzen nichts. Ihre Zahlen kommen aus dem Prüfteil des Trainings, deshalb stehen sie zugeklappt am Ende.
  const proz = v => v == null ? '–' : (v > 0 ? '+' : '') + nf(1).format(v) + ' %';
  const ruheZeilen = ruhen.map(f => {
    const pr = f.pruefung, pa = f.papiere || [], gegen = pr ? pr.ertrag - pr.haltenErtrag : null;
    return `<tr class="click" data-fonds="${esc(f.id)}">
      <td><button type="button" class="dk-name" data-fk="r${esc(f.id)}">${esc(f.name)}</button><div class="sub">${pa.length === 1 ? esc(pa[0].name || pa[0].symbol) : pa.length + ' Wertpapiere'}, Takt ${esc(f.taktName || f.takt)}</div></td>
      <td class="r breit">${dt(f.created, false)}</td>
      <td class="r breit">${money(f.start, f.waehrung)}</td>
      <td class="r ${pr ? cls(pr.ertrag) : 'muted'}">${proz(pr?.ertrag)}</td>
      <td class="r ${gegen == null ? 'muted' : cls(gegen)}">${proz(gegen)}</td></tr>`;
  }).join('');

  depotSetzen($('#fondsLauf'), `${laufen.length ? `<div class="panel">
      <div class="panel-head"><h2>Laufende Fonds <span class="dk-zahl">${laufen.length}</span></h2></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Fonds</th><th class="r breit">Papiere</th><th class="r breit">Eingeplant</th><th class="r">Im Depot</th><th class="r breit">Aus Verkäufen</th><th class="r">Gewinn</th></tr>${zeilen}</table></div>
      <small class="hint">Die Stücke der Fonds sind oben bei den Positionen schon mitgezählt.</small></div>` : ''}
    ${ruhen.length ? `<details class="panel dk-ruhen"${DEPOT.ruhen ? ' open' : ''}><summary data-fk="ruhen"><h2>Aufgehobene Fonds <span class="dk-zahl">${ruhen.length}</span></h2><span class="muted">handeln nicht</span></summary>
      <div class="table-wrap"><table class="tbl"><tr><th>Fonds</th><th class="r breit">Aufgehoben</th><th class="r breit">Startguthaben</th><th class="r">Prüfteil</th><th class="r">Gegen Halten</th></tr>${ruheZeilen}</table></div>
      <small class="hint">Die Prozente stammen aus dem Prüfteil des Trainings, also aus alten Kursen. Zum Ansehen, Kaufen oder Löschen auf die Zeile klicken.</small></details>` : ''}`);
}

/* ───────── Zeichnen und Bedienen ───────── */
/// neu = auch die Kurve neu zeichnen, wenn gerade die Maus darauf steht (anderer Zeitraum, andere Fenstergröße)
function renderOverview(neu = false) {
  if (!DEPOT.bereit) depotBedienen();
  const liste = depotEintraege();
  depotKopf(neu);
  depotKarte(liste);
  depotPositionen(liste);
  depotFonds();
}

function depotBedienen() {
  DEPOT.bereit = true;
  const wahl = (sel, attr, feld, um) => {
    const malen = () => $$(sel + ' button').forEach(b => {
      const an = um(b.dataset[attr]) === DEPOT[feld];
      b.classList.toggle('on', an); b.setAttribute('aria-pressed', an);
    });
    $(sel).addEventListener('click', e => {
      const b = e.target.closest('button'); if (!b) return;
      DEPOT[feld] = um(b.dataset[attr]); depotMerken(feld, DEPOT[feld]); malen(); renderOverview(true);
    });
    malen();
  };
  wahl('#histRange', 'r', 'tage', Number);
  wahl('#dkFarbe', 'f', 'farbe', String);
  $('#posSuche').addEventListener('input', e => { DEPOT.suche = e.target.value; depotPositionen(depotEintraege()); });
  // Ein Zuhörer für alles: Die Zeilen werden ersetzt, er bleibt.
  $('#v-overview').addEventListener('click', e => {
    const auf = s => e.target.closest(s);
    const sort = auf('[data-sort]')?.dataset.sort;
    if (sort) {
      // Zahlen beginnen mit der größten, Namen mit A; der zweite Klick dreht um.
      DEPOT.sort = { k: sort, auf: DEPOT.sort.k === sort ? !DEPOT.sort.auf : sort === 'name' };
      depotMerken('sort', DEPOT.sort); depotPositionen(depotEintraege()); return;
    }
    const klapp = auf('[data-klapp]')?.dataset.klapp;
    if (klapp) {
      if (!DEPOT.offen.delete(klapp)) DEPOT.offen.add(klapp);
      depotMerken('offen', [...DEPOT.offen]); depotFonds(); return;
    }
    if (auf('[data-erstes]')) { handelStart(); $('#search').focus(); return; }
    const sym = auf('[data-sym]')?.dataset.sym, act = auf('[data-act]')?.dataset.act;
    if (sym) { openSymbol(sym, act); return; }
    const fonds = auf('tr[data-fonds]')?.dataset.fonds;
    if (fonds) { if (window.fondsOeffnen) window.fondsOeffnen(fonds); else setView('fonds'); }
  });
  // „toggle“ steigt nicht auf, deshalb beim Hinuntergehen abfangen.
  $('#fondsLauf').addEventListener('toggle', e => {
    if (!e.target.matches('.dk-ruhen') || e.target.open === DEPOT.ruhen) return;
    DEPOT.ruhen = e.target.open; depotMerken('ruhen', DEPOT.ruhen);
  }, true);
}
