'use strict';
/* Börsenspiel – Frontend */

const $ = (s, el = document) => el.querySelector(s);
const $$ = (s, el = document) => [...el.querySelectorAll(s)];
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

/* Tiefentraining: Der Reiter zeigt diese Seite noch einmal in einem Rahmen mit „?tief=1“ (tief.js). So hat es
   dieselben Felder, Vorlagen und Auswertungen wie das Kauftraining, aber eigene Werte und eine eigene
   Warteschlange, und beide rechnen nebeneinander. */
const TIEF = new URLSearchParams(location.search).get('tief') === '1' && window.parent !== window;
const TRAINING = TIEF ? 'Tiefentraining' : 'Kauftraining';
if (TIEF) document.documentElement.classList.add('tief');

// Die Schnittstelle liegt auf BlueprintHub unter /boerse/api (nur angemeldet, siehe Program.cs).
/// Ein Fehler, der nicht an der Anfrage liegt: Der Server war kurz weg. Die Warteschlange versucht es dann von selbst noch einmal.
const unterbrochen = text => Object.assign(new Error(text), { unterbrochen: true });
async function antwortLesen(r) {
  if (r.status === 429) throw new Error('Zu viele Anfragen – bitte kurz warten');
  // 520–527 kommen von Cloudflare, nicht von uns: 524 heißt „die Anwendung hat 100 Sekunden lang
  // nicht geantwortet“. Das als „Sitzung abgelaufen“ zu melden war falsch und hat in die Irre
  // geführt – angemeldet war man die ganze Zeit, der Server rechnete nur noch. Lange Läufe halten
  // die Leitung seit dem 25.12.2026 mit Leerzeichen offen (BoerseLang in Program.cs); bleibt
  // trotzdem einer hängen, soll wenigstens dastehen, woran es lag.
  if (r.status >= 520 && r.status <= 527)
    throw unterbrochen('Der Server war nicht erreichbar oder hat zu lange nicht geantwortet – bitte noch einmal versuchen');
  if (r.status === 504 || r.status === 502)
    throw unterbrochen('Der Server hat zu lange gebraucht oder wurde gerade neu gestartet – bitte noch einmal versuchen');
  const typ = r.headers.get('Content-Type') || '';
  if (r.redirected || !typ.includes('application/json')) throw new Error('Sitzung abgelaufen – bitte die Seite neu laden und anmelden');
  let j;
  // Startet der Server mitten in einer Rechnung neu, bricht die Antwort ab und ist kein vollständiges JSON.
  try { j = await r.json(); } catch { throw unterbrochen('Die Verbindung ist mitten in der Rechnung abgerissen, meist durch einen Neustart des Servers'); }
  // Lange Läufe antworten immer mit 200: Sobald das erste Byte draußen ist, lässt sich der
  // Statuscode nicht mehr ändern. Deshalb zählt hier auch ein error-Feld in einer 200er-Antwort.
  if (!r.ok || (j && typeof j.error === 'string')) throw new Error(j.error || r.statusText);
  return j;
}
const api = {
  // Lesen darf man gefahrlos wiederholen: Ein Neustart des Servers dauert nur Sekunden.
  async get(p) {
    for (const pause of p.includes('/fortschritt') ? [0] : [1500, 4000, 0]) {
      try { return await antwortLesen(await fetch('/boerse' + p, { credentials: 'same-origin' })); }
      catch (e) {
        if (!pause || !(e.unterbrochen || e instanceof TypeError)) throw e;
        await new Promise(f => setTimeout(f, pause));
      }
    }
  },
  async post(p, b) {
    // „lauf“ hält die Fortschrittsbalken mehrerer Tiefentrainings auseinander (Services/Boerse/BoersenTief.cs).
    if (TIEF && p.startsWith('/api/agent/')) b = { lauf: 'einzel', ...b, tief: true };
    return antwortLesen(await fetch('/boerse' + p, { method: 'POST', credentials: 'same-origin', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(b || {}) }));
  },
};

/* ───────── Formatierung ───────── */
const NF = {};
const nf = (a, b = a) => (NF[a + '_' + b] ||= new Intl.NumberFormat('de-DE', { minimumFractionDigits: a, maximumFractionDigits: b }));
const base = () => S?.settings?.currency || 'EUR';
/* Kann der laufende Server das schon? Die Oberfläche aus wwwroot ist sofort live, der Serverteil
   erst nach der nächsten Auslieferung (siehe BoersenSpiel.Koennen). Dazwischen bleiben Knöpfe weg,
   hinter denen noch nichts steht, statt eine irreführende Fehlermeldung zu zeigen. */
const kann = n => (S?.koennen || []).includes(n);
const CURSYM = { EUR: '€', USD: '$', GBP: '£', CHF: 'CHF', JPY: '¥' };
const cs = c => CURSYM[c] || c || '';
function money(v, c = base(), d = 2) { if (v == null || isNaN(v)) return '–'; return nf(d, d).format(v) + ' ' + cs(c); }
function pdig(v) { const a = Math.abs(v); return a < 1 ? 4 : a < 10 ? 3 : 2; }
function px(v, c) { if (v == null || isNaN(v)) return '–'; const d = pdig(v); return nf(2, d).format(v) + (c ? ' ' + cs(c) : ''); }
const signed = (v, f = money) => (v > 0 ? '+' : '') + f(v);
const pct = v => v == null || isNaN(v) ? '–' : (v > 0 ? '+' : '') + nf(2, 2).format(v) + ' %';
const cls = v => v > 0.00001 ? 'pos' : v < -0.00001 ? 'neg' : '';
const qf = v => nf(0, 6).format(v);
// Deutsche Schreibweise: „10.000“ und „1.234,5“ – Punkte als Tausendertrennzeichen.
const parseNum = s => { if (s == null) return NaN; s = String(s).trim().replace(/\s/g, ''); if (!s) return NaN; if (s.includes(',') || /^-?\d{1,3}(\.\d{3})+$/.test(s)) s = s.replace(/\./g, '').replace(',', '.'); return Number(s); };
const inNum = v => (v == null || isNaN(v)) ? '' : String(+v.toFixed(pdig(v) + 1)).replace('.', ',');
function dt(ts, withTime = true) {
  if (!ts) return '–';
  const d = new Date(ts * 1000);
  return d.toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: '2-digit' }) + (withTime ? ' ' + d.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' }) : '');
}
const TYPE = { market: 'Market', limit: 'Limit', stop: 'Stop', stoplimit: 'Stop-Limit', trailing: 'Trailing-Stop', oco: 'OCO' };
const STATUS = { open: 'Offen', filled: 'Ausgeführt', cancelled: 'Gestrichen', expired: 'Abgelaufen', rejected: 'Abgelehnt' };
const typeName = o => {
  if (o.parent) return o.type === 'limit' ? 'Take-Profit' : o.type === 'trailing' ? 'Trailing-Stop-Loss' : 'Stop-Loss';
  if (o.side === 'buy' && o.type === 'stop') return 'Stop-Buy';
  if (o.side === 'sell' && o.type === 'stop') return 'Stop-Loss';
  return TYPE[o.type] + (o.oco ? ' (OCO)' : '');
};

/* ───────── Toasts ───────── */
function toast(title, body = '', kind = '') {
  // Der Rahmen des Tiefentrainings reicht unten aus dem Bild. Dort säße die Meldung unsichtbar oder angeschnitten,
  // deshalb zeigt sie die Hauptseite.
  if (TIEF && typeof window.parent.toast === 'function') { window.parent.toast(title, body, kind); return; }
  const el = document.createElement('div');
  el.className = 'toast ' + kind;
  el.innerHTML = `<b>${esc(title)}</b><span>${esc(body)}</span>`;
  $('#toasts').appendChild(el);
  setTimeout(() => el.remove(), kind === 'err' ? 8000 : 6000);
}

/* ───────── Rückfragen ─────────
   Ersatz für confirm() und prompt(): Die Fenster des Browsers vertragen sich nicht mit dem Vollbild, man sah sie erst
   nach dem Verkleinern. Ein <dialog> liegt immer obenauf, auch über einem schon offenen Fenster des Spiels. */
function rueckfrage(text, vorgabe = null) {
  // Aus dem Rahmen des Tiefentrainings zeigt sie die Hauptseite, aus demselben Grund wie die Meldungen.
  if (TIEF && typeof window.parent.rueckfrage === 'function') return window.parent.rueckfrage(text, vorgabe);
  return new Promise(fertig => {
    const d = document.createElement('dialog'), feld = vorgabe !== null;
    d.className = 'rueckfrage';
    d.innerHTML = `<form method="dialog"><p id="rfText">${esc(text)}</p>
      ${feld ? `<input name="wert" autocomplete="off" aria-labelledby="rfText" value="${esc(vorgabe)}">` : ''}
      <div class="btns"><button type="button" class="btn ghost" data-nein>Abbrechen</button>
        <button class="btn" value="ja"${feld ? '' : ' autofocus'}>${feld ? 'OK' : 'Ja'}</button></div></form>`;
    d.setAttribute('aria-labelledby', 'rfText');
    d.querySelector('[data-nein]').onclick = () => d.close('');
    // Esc soll nur die Rückfrage schließen, nicht auch das Fenster darunter.
    d.addEventListener('keydown', e => { if (e.key === 'Escape') e.stopPropagation(); });
    d.addEventListener('close', () => {
      const ja = d.returnValue === 'ja', wert = feld ? d.querySelector('input').value : null;
      d.remove();
      fertig(feld ? (ja ? wert : null) : ja);
    });
    document.body.appendChild(d);
    d.showModal();
    if (feld) d.querySelector('input').select();
  });
}
const fragen = text => rueckfrage(text);
const eingeben = (text, vorgabe = '') => rueckfrage(text, String(vorgabe ?? ''));

/* ───────── Zustand ───────── */
let S = null;
let view = TIEF ? 'training' : localStorage.getItem('boerse-view') || 'overview';
if (view === 'agent') view = 'fonds';
if (view === 'trainer2') view = 'tief';   // so hieß der Reiter bis zum 26.12.2026
let histDays = 0;
const T = { symbol: localStorage.getItem('boerse-sym') || null, quote: null, range: '1d', chart: null, side: 'buy', unit: 'qty' };
let seenTx = null;

let ladeUhr = 0;
async function refresh() {
  try {
    S = await api.get('/api/state');
  } catch (e) {
    console.error(e);
    // Beim ersten Laden stünde sonst zehn Sekunden lang eine leere Seite ohne jede Erklärung da.
    if (!S && !ladeUhr) {
      if (!TIEF) toast('Das Laden hat nicht geklappt', `${e.message} Neuer Versuch in 5 Sekunden.`, 'err');
      ladeUhr = setTimeout(() => { ladeUhr = 0; refresh(); }, 5000);
    }
    return;
  }
  if (!S.initialized) { if (!TIEF) showNewGame(true); return; }
  if (!TIEF) checkFills();
  renderHeader();
  renderView();
}

function checkFills() {
  const ids = new Set(S.transactions.map(t => t.id));
  if (seenTx) {
    for (const t of S.transactions) {
      if (!seenTx.has(t.id)) {
        toast((t.side === 'buy' ? 'Kauf' : 'Verkauf') + ' ausgeführt',
          `${t.name}: ${qf(t.qty)} Stk. zu ${px(t.price, t.currency)}` + (t.realized != null ? ` · G/V ${signed(t.realized)}` : ''), 'ok');
      }
    }
    const rej = S.orders.filter(o => o.status === 'rejected' && o.closedAt > (S.now - 40));
    for (const o of rej) if (!seenRej.has(o.id)) { seenRej.add(o.id); toast('Order abgelehnt', `${o.name}: ${o.reason}`, 'err'); }
  }
  seenTx = ids;
}
const seenRej = new Set();

/* ───────── Kopfzeile & Navigation ───────── */
function renderHeader() {
  $('#kpis').innerHTML = [
    ['Gesamtwert', money(S.total)],
    ['Gewinn/Verlust', `<span class="${cls(S.pnl)}" title="${esc(pnlErklaerung())}">${signed(S.pnl)}<small>${pct(S.pnlPct)}</small></span>`],
    ['Heute', `<span class="${cls(S.dayChange)}" title="Wertänderung seit Börsenbeginn heute. Heute gekaufte Stücke zählen ab dem Kaufpreis, heute verkaufte bis zum Verkaufspreis. Ohne Gebühren.">${signed(S.dayChange)}</span>`],
    ['Verfügbar', money(S.available)],
  ].map(([l, v]) => `<div class="kpi"><span class="l">${l}</span><span class="v">${v}</span></div>`).join('')
    + (S.rateLimit ? `<div class="kpi"><span class="l">Kursdienst</span><span class="v" style="color:var(--yellow);font-size:13px">⏸ Pause ${S.rateLimit} s – zeige letzte Kurse</span></div>` : '');
  const n = S.orders.filter(o => o.status === 'open').length;
  $('#openCount').textContent = n || '';
  $('#unitAmtBtn').textContent = cs(base());
  if (window.agentBadge) window.agentBadge();   // Zahl der offenen Agenten-Vorschläge am Reiter
}

// Woraus sich Gewinn/Verlust zusammensetzt (Tooltip in der Kopfzeile)
function pnlErklaerung() {
  const rest = S.pnl - S.unrealized - S.realized - (S.dividendsTotal || 0);
  return `Gesamtwert ${money(S.total)} − Einsatz ${money(S.netDeposits)} = ${signed(S.pnl)}\n`
    + `davon offene Positionen ${signed(S.unrealized)} (inkl. Kaufgebühren)\n`
    + `davon realisiert ${signed(S.realized)} (verkaufte Positionen)`
    + (S.dividendsTotal ? `\ndavon Dividenden ${signed(S.dividendsTotal)}` : '')
    + (Math.abs(rest) >= 0.01 ? `\nRest ${signed(rest)}` : '')
    + `\nGebühren insgesamt: ${money(S.fees)}`;
}

function setView(v) {
  // Im Rahmen gibt es nur das Training; alles andere öffnet die Hauptseite – mit frischem Stand.
  if (TIEF && v !== 'training') { window.parent.refresh(); window.parent.setView(v); return; }
  if (v === 'agent') v = 'fonds';   // den Reiter „KI-Agent“ gibt es seit dem 27.12.2026 nicht mehr
  const wechsel = v !== view;
  if (wechsel) scrollPos[view] = window.scrollY;
  view = v; if (!TIEF) localStorage.setItem('boerse-view', v);
  $$('#tabs button').forEach(b => b.classList.toggle('on', b.dataset.view === v));
  $$('.view').forEach(s => s.classList.toggle('on', s.id === 'v-' + v));
  if (S?.initialized) renderView();
  if (v === 'trade' && T.symbol && !T.quote && S?.initialized) openSymbol(T.symbol);
  if (window.marktAnzeigen) window.marktAnzeigen(v);   // Reiter Krypto / Stufe 1–3 / Tops & Flops (markt.js)
  if (wechsel) scrollWieder(scrollPos[v] || 0);
}
// Klick auf einen Reiter: dieser Reiter so, wie man ihn verlassen hat. Nochmal „Handeln“ bei offenem Wert → zur Suche.
$$('#tabs button').forEach(b => b.onclick = () => {
  NAV.length = 0;
  if (b.dataset.view === 'trade' && view === 'trade' && T.symbol) handelStart();
  else setView(b.dataset.view);
});

/* ───────── Zurück-Navigation ───────── */
const NAV = [];          // vorherige Menüs: { view, scroll } oder { sym } (vorher geöffneter Wert)
const scrollPos = {};    // Scrollposition je Reiter
const VIEW_NAME = { overview: 'Depot', trade: 'Handeln', orders: 'Orders', watch: 'Watchlist', tx: 'Transaktionen', plans: 'Sparpläne', training: 'Kauftraining', tief: 'Tiefentraining', marathon: 'Marathon', massentest: 'Massentest', live: 'Live', kitraining: 'Live KI Training', autosaetze: 'Auf Zeitspanne prüfen', fonds: 'Eigene Fonds', rank: 'Rangliste',
  krypto: 'Krypto', stufe1: 'Stufe 1', stufe2: 'Stufe 2', stufe3: 'Stufe 3', tops: 'Tops & Flops' };
// Inhalte (z. B. Indexlisten) bauen sich teils erst nach dem Laden auf → kurz danach nochmal scrollen
function scrollWieder(y) { requestAnimationFrame(() => window.scrollTo(0, y)); setTimeout(() => { if (Math.abs(window.scrollY - y) > 2) window.scrollTo(0, y); }, 450); }
function zurueckText() {
  const z = NAV[NAV.length - 1];
  $('#btnBack').textContent = '← Zurück' + (!z ? ' zur Suche' : z.sym ? ' zu ' + (z.name || z.sym) : ' zu ' + VIEW_NAME[z.view]);
}
function handelStart() {
  T.symbol = null; T.quote = null; localStorage.removeItem('boerse-sym');
  $('#tradeMain').classList.add('hidden'); $('#tradeFonds').classList.add('hidden');
  $('#backBar').classList.add('hidden'); $('#tradeEmpty').classList.remove('hidden');
  if (view !== 'trade') setView('trade');
  window.scrollTo(0, 0);
}
function zurueck() {
  const z = NAV.pop();
  if (!z) { handelStart(); return; }
  if (z.sym) { openSymbol(z.sym, undefined, false); return; }
  scrollPos[z.view] = z.scroll;
  setView(z.view);
}
$('#btnBack').onclick = zurueck;
document.addEventListener('keydown', e => {
  if (e.key !== 'Escape' || view !== 'trade' || !T.symbol || !$('#modalBg').classList.contains('hidden')) return;
  if (e.target.closest('input, select, textarea')) return;
  zurueck();
});

function renderView() {
  if (view === 'overview') renderOverview();
  else if (view === 'trade') renderTradeSide();
  else if (view === 'orders') renderOrders();
  else if (view === 'watch') renderWatch();
  else if (view === 'tx') renderTx();
  if (window.extrasAnzeigen) window.extrasAnzeigen(view);   // Sparpläne, Rangliste, Aufteilung, Dividenden (extras.js)
  if (window.agentAnzeigen) window.agentAnzeigen(view);     // Agenten unter „Eigene Fonds“ (agent.js)
  if (window.marathonAnzeigen) window.marathonAnzeigen(view); // Reiter Marathon (marathon.js)
  if (window.massentestAnzeigen) window.massentestAnzeigen(view); // Reiter Massentest (massentest.js)
  if (window.liveAnzeigen) window.liveAnzeigen(view); // Reiter Live (live.js)
  if (window.kiAnzeigen) window.kiAnzeigen(view); // Reiter Live KI Training (kitraining.js)
  if (window.tiefAnzeigen) window.tiefAnzeigen(view); // Reiter Tiefentraining (tief.js)
  if (window.trainingAnzeigen) window.trainingAnzeigen(view); // Reiter Kauftraining (training.js)
  if (window.fondsAnzeigen) window.fondsAnzeigen(view);     // Reiter Fonds (fonds.js)
  if (window.autoSaetzeAnzeigen) window.autoSaetzeAnzeigen(view); // Reiter „Auf Zeitspanne prüfen“ (autosaetze.js)
}

/* ───────── Chart (SVG) ───────── */
function lineChart(el, pts, opt = {}) {
  el.innerHTML = '';
  if (!pts || pts.length < 2) { el.innerHTML = `<div class="nodata">${opt.empty || 'Noch keine Daten'}</div>`; return; }
  const W = el.clientWidth || 600, H = el.clientHeight || 260;
  const padL = 8, padT = 12, padB = 24;
  const xs = pts.map(p => p[0]), ys = pts.map(p => p[1]);
  let lo = Math.min(...ys), hi = Math.max(...ys);
  const span0 = (hi - lo) || Math.abs(hi) * 0.02 || 1;
  const levels = (opt.levels || []).filter(l => l.value != null && !isNaN(l.value) && l.value > lo - span0 * 1.5 && l.value < hi + span0 * 1.5);
  if (opt.ref != null) levels.push({ value: opt.ref, color: '#8b97a6', label: 'Vortag', dash: '2 4' });
  for (const l of levels) { lo = Math.min(lo, l.value); hi = Math.max(hi, l.value); }
  const span = (hi - lo) || span0; lo -= span * 0.06; hi += span * 0.06;
  const yd = Math.max(0, Math.min(4, Math.ceil(-Math.log10((hi - lo) / 4)) + 1));
  const fy = v => opt.fmtY ? opt.fmtY(v, yd) : nf(yd, yd).format(v);
  const padR = Math.max(58, Math.max(fy(lo).length, fy(hi).length) * 6.6 + 14);
  const x0 = xs[0], x1 = xs[xs.length - 1];
  // gleichmäßige Abstände nach Index (vermeidet Lücken über Nacht/Wochenende)
  const X = i => padL + (i / (pts.length - 1)) * (W - padL - padR);
  const Y = v => padT + (1 - (v - lo) / (hi - lo)) * (H - padT - padB);
  const first = opt.ref ?? ys[0];
  const up = ys[ys.length - 1] >= first;
  const col = opt.color || (up ? 'var(--green)' : 'var(--red)');
  const d = pts.map((p, i) => (i ? 'L' : 'M') + X(i).toFixed(1) + ' ' + Y(p[1]).toFixed(1)).join('');
  const area = d + `L${X(pts.length - 1).toFixed(1)} ${H - padB}L${X(0).toFixed(1)} ${H - padB}Z`;
  const gid = 'g' + Math.random().toString(36).slice(2);
  // Achsen
  let grid = '';
  for (let i = 0; i <= 4; i++) {
    const v = lo + (hi - lo) * i / 4, y = Y(v);
    grid += `<line x1="${padL}" x2="${W - padR}" y1="${y}" y2="${y}" stroke="var(--border)" stroke-width="1"/>`;
    grid += `<text x="${W - padR + 6}" y="${y + 4}" fill="var(--muted)" font-size="11">${fy(v)}</text>`;
  }
  const span_s = x1 - x0;
  const fmtX = t => {
    const d = new Date(t * 1000);
    if (span_s < 2 * 86400) return d.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' });
    if (span_s < 400 * 86400) return d.toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' });
    return d.toLocaleDateString('de-DE', { month: '2-digit', year: '2-digit' });
  };
  const seen = new Set();
  for (let i = 0; i < 5; i++) {
    const idx = Math.round(i * (pts.length - 1) / 4);
    if (seen.has(idx) || (pts.length < 5 && i > 0 && i < 4)) continue; seen.add(idx);
    const anchor = i === 0 ? 'start' : i === 4 ? 'end' : 'middle';
    grid += `<text x="${X(idx)}" y="${H - 6}" fill="var(--muted)" font-size="11" text-anchor="${anchor}">${fmtX(xs[idx])}</text>`;
  }
  let lv = '';
  for (const l of levels) {
    const y = Y(l.value);
    lv += `<line x1="${padL}" x2="${W - padR}" y1="${y}" y2="${y}" stroke="${l.color}" stroke-dasharray="${l.dash || '6 4'}" stroke-width="1.3"/>`;
    if (l.label !== 'Vortag') lv += `<rect x="${W - padR + 2}" y="${y - 9}" width="${padR - 4}" height="18" rx="4" fill="${l.color}"/><text x="${W - padR + 6}" y="${y + 4}" fill="#0d1117" font-size="11" font-weight="700">${nf(2, pdig(l.value)).format(l.value)}</text>`;
  }
  el.innerHTML = `<svg viewBox="0 0 ${W} ${H}" preserveAspectRatio="none">
    <defs><linearGradient id="${gid}" x1="0" x2="0" y1="0" y2="1"><stop offset="0" stop-color="${col}" stop-opacity=".28"/><stop offset="1" stop-color="${col}" stop-opacity="0"/></linearGradient></defs>
    ${grid}<path d="${area}" fill="url(#${gid})"/><path d="${d}" fill="none" stroke="${col}" stroke-width="2" stroke-linejoin="round"/>${lv}
    <line class="cx" y1="${padT}" y2="${H - padB}" stroke="var(--muted)" stroke-dasharray="3 3" visibility="hidden"/>
    <circle class="cd" r="4" fill="${col}" stroke="var(--panel)" stroke-width="2" visibility="hidden"/>
  </svg><div class="chart-tip hidden"></div>`;
  const svg = $('svg', el), tip = $('.chart-tip', el), cx = $('.cx', el), cd = $('.cd', el);
  svg.onmousemove = e => {
    const r = svg.getBoundingClientRect();
    const mx = (e.clientX - r.left) * W / r.width;
    let i = Math.round((mx - padL) / (W - padL - padR) * (pts.length - 1));
    i = Math.max(0, Math.min(pts.length - 1, i));
    const p = pts[i];
    cx.setAttribute('x1', X(i)); cx.setAttribute('x2', X(i)); cx.setAttribute('visibility', 'visible');
    cd.setAttribute('cx', X(i)); cd.setAttribute('cy', Y(p[1])); cd.setAttribute('visibility', 'visible');
    const ch = (p[1] - ys[0]) / ys[0] * 100;
    tip.innerHTML = `${dt(p[0], span_s < 400 * 86400)}<br><b>${opt.fmtY ? opt.fmtY(p[1], 2) : nf(2, pdig(p[1])).format(p[1])}</b> <span class="${cls(ch)}">${pct(ch)}</span>`;
    tip.classList.remove('hidden');
    const tx = X(i) * r.width / W;
    tip.style.left = Math.min(Math.max(tx - tip.offsetWidth / 2, 0), r.width - tip.offsetWidth) + 'px';
    tip.style.top = '0px';
  };
  svg.onmouseleave = () => { tip.classList.add('hidden'); cx.setAttribute('visibility', 'hidden'); cd.setAttribute('visibility', 'hidden'); };
}

/* ───────── Depot ───────── */
/* ───────── Was im Depot zu welchem Fonds gehört ─────────
   Ein Fonds besitzt nichts: Seine Agenten kaufen auf deinen Namen, und im Depot steht eine
   Position je Wertpapier – egal, wie viele Agenten daran beteiligt sind. Wer zwei Fonds auf
   dasselbe Papier laufen lässt (seit 25.12.2026 erlaubt), sieht dort trotzdem eine Zeile.

   Diese Zeilen sagen, welcher Teil davon zu welchem Fonds gehört. Gezählt wird, was seine Agenten
   selbst führen (heldQty, heldCost) – das ist genau, denn jeder Agent weiß, was er gekauft und
   bezahlt hat. Ein eigener Kurs für „Fonds 1“ wird **nicht** erfunden: Der Wert ist die Summe der
   Stücke zum jeweiligen Börsenkurs, nichts anderes. */
const FONDS_OFFEN = new Set((() => {
  try { return JSON.parse(localStorage.getItem('boerse-fonds-offen') || '[]'); } catch { return []; }
})());

/* Dieselbe Münze gibt es beim Kursdienst in Euro und in Dollar (SOL-EUR, SOL-USD). Gekauft und verkauft wird je Kürzel, denn Agenten und Orders
   hängen daran. Im Depot steht darüber eine Summenzeile. */
const muenze = p => /^(.+)-(EUR|USD)$/.exec(p.symbol)?.[1] || null;
const muenzName = p => p.name.replace(/ (EUR|USD)$/, '');
function depotGruppen() {
  const g = new Map();
  for (const p of S.positions) { const k = muenze(p) || p.symbol; g.set(k, [...(g.get(k) || []), p]); }
  return [...g.values()].sort((a, b) => b.reduce((s, p) => s + p.value, 0) - a.reduce((s, p) => s + p.value, 0));
}

function fondsBestandZeilen() {
  const laufen = (S?.fonds || []).filter(f => f.laeuft);
  if (!laufen.length) return '';
  // In der Spielwährung: heldCost ist es auch. Mit dem Dollarkurs stünde bei Papieren in Dollar ein falscher Gewinn.
  const kurs = sym => (S?.positions || []).find(p => p.symbol === sym)?.quote?.priceBase ?? null;
  const gesamt = S?.positionsValue || 0;

  return laufen.map(f => {
    const ag = (S?.agents || []).filter(a => a.fondsId === f.id);
    // Je Wertpapier zusammenzählen: Ein Fonds kann mehrere Agenten auf demselben Papier haben.
    const je = new Map();
    for (const a of ag) {
      if (!(a.heldQty > 1e-9)) continue;
      const v = je.get(a.symbol) || { name: a.name, qty: 0, cost: 0 };
      v.qty += a.heldQty; v.cost += a.heldCost || 0;
      je.set(a.symbol, v);
    }
    const stuecke = [...je.entries()];
    const wert = stuecke.reduce((su, [sym, v]) => su + (kurs(sym) != null ? v.qty * kurs(sym) : v.cost), 0);
    const einstand = stuecke.reduce((su, [, v]) => su + v.cost, 0);
    const gv = wert - einstand;
    const offen = FONDS_OFFEN.has(f.id);
    const anteil = gesamt > 0 ? (wert / gesamt) * 100 : 0;

    const kopf = `<tr class="click fonds-zeile" data-fbestand="${esc(f.id)}"
        title="Anklicken: die Wertpapiere dieses Fonds ein- und ausklappen">
      <td><div class="name">${offen ? '▾' : '▸'} ${esc(f.name)}</div>
        <div class="sub">Eigener Fonds · ${ag.length} Agent${ag.length === 1 ? '' : 'en'} ·
          ${stuecke.length} von ${(f.papiere || []).length} Papieren gekauft</div></td>
      <td class="r muted">–</td>
      <td class="r muted">–</td>
      <td class="r muted">–</td>
      <td class="r"><b>${money(wert)}</b></td>
      <td><span class="weight"><i style="width:${Math.min(100, anteil).toFixed(1)}%"></i></span>${nf(1, 1).format(anteil)} %</td>
      <td class="r ${cls(gv)}">${signed(gv)}<div class="sub ${cls(gv)}">${
        einstand > 0 ? pct((gv / einstand) * 100) : '–'}</div></td>
      <td></td></tr>`;

    if (!offen) return kopf;
    const unten = stuecke.length
      ? stuecke.map(([sym, v]) => {
        const k = kurs(sym);
        const w = k != null ? v.qty * k : v.cost;
        const g = w - v.cost;
        return `<tr class="click fonds-unter" data-sym="${esc(sym)}">
          <td style="padding-left:28px"><div class="name">${esc(v.name || sym)}</div>
            <div class="sub">${esc(sym)} · gehört zu ${esc(f.name)}</div></td>
          <td class="r">${qf(v.qty)}</td>
          <td class="r">${money(v.qty > 0 ? v.cost / v.qty : 0)}</td>
          <td class="r">${k == null ? '–' : px(k, base())}</td>
          <td class="r">${money(w)}</td>
          <td class="muted">–</td>
          <td class="r ${cls(g)}">${signed(g)}</td>
          <td></td></tr>`;
      }).join('')
      : `<tr class="fonds-unter"><td colspan="8" class="muted" style="padding-left:28px">
          Noch nichts gekauft – die Agenten warten auf ein Kaufsignal ihrer Lerner.</td></tr>`;
    return kopf + unten;
  }).join('');
}

function renderOverview() {
  const c = [
    ['Gesamtwert', money(S.total), `Depot ${money(S.positionsValue)} · Cash ${money(S.cash)}`],
    ['Gewinn / Verlust gesamt', `<span class="${cls(S.pnl)}">${signed(S.pnl)}</span>`, `<span class="${cls(S.pnl)}">${pct(S.pnlPct)}</span> auf ${money(S.netDeposits)} Einsatz`],
    ['Heute', `<span class="${cls(S.dayChange)}">${signed(S.dayChange)}</span>`, `${pct(S.positionsValue ? S.dayChange / (S.positionsValue - S.dayChange) * 100 : 0)} auf das Depot`],
    ['Unrealisiert', `<span class="${cls(S.unrealized)}">${signed(S.unrealized)}</span>`, 'offene Positionen'],
    ['Realisiert', `<span class="${cls(S.realized)}">${signed(S.realized)}</span>`, `Gebühren bezahlt: ${money(S.fees)}`],
    ['Dividenden', `<span class="${cls(S.dividendsTotal)}">${signed(S.dividendsTotal || 0)}</span>`, S.dividends?.length ? `${S.dividends.length} Ausschüttung${S.dividends.length > 1 ? 'en' : ''}, zuletzt ${dt(S.dividends[0].ts, false)}` : 'noch keine Ausschüttung'],
    ['Verfügbares Geld', money(S.available), S.reserved > 0.005 ? `${money(S.reserved)} für offene Kauforders reserviert` : 'nichts reserviert'],
  ];
  $('#cards').innerHTML = c.map(([l, v, s]) => `<div class="card"><div class="l">${l}</div><div class="v">${v}</div><div class="s muted">${s}</div></div>`).join('');

  let h = S.history;
  if (histDays) { const from = S.now - histDays * 86400; h = h.filter(p => p[0] >= from); }
  lineChart($('#histChart'), h, { fmtY: (v, d) => nf(Math.min(d, 2), Math.min(d, 2)).format(v) + ' ' + cs(base()), color: S.pnl >= 0 ? 'var(--green)' : 'var(--red)', empty: 'Der Verlauf wird alle 5 Minuten aufgezeichnet' });

  const gruppen = depotGruppen();
  $('#posInfo').textContent = gruppen.length ? `${gruppen.length} Position${gruppen.length > 1 ? 'en' : ''}` : '';

  const zeile = (p, teil) => {
    const q = p.quote || {};
    return `<tr class="click${teil ? ' fonds-unter' : ''}" data-sym="${esc(p.symbol)}">
      <td${teil ? ' style="padding-left:28px"' : ''}><div class="name">${esc(p.name)}</div><div class="sub">${esc(p.symbol)} · ${esc(q.exchange || '')}</div></td>
      <td class="r">${qf(p.qty)}</td>
      <td class="r">${money(p.avg)}</td>
      <td class="r">${px(q.price, q.currency)}<div class="sub ${cls(q.changePct)}">${pct(q.changePct)}</div></td>
      <td class="r"><b>${money(p.value)}</b></td>
      <td><span class="weight"><i style="width:${Math.min(100, p.weight).toFixed(1)}%"></i></span>${nf(1, 1).format(p.weight)} %</td>
      <td class="r ${cls(p.pnl)}">${signed(p.pnl)}<div class="sub ${cls(p.pnl)}">${pct(p.pnlPct)}</div></td>
      <td><div class="acts"><button class="btn small buy" data-act="buy">Kaufen</button><button class="btn small sell" data-act="sell">Verkaufen</button></div></td>
    </tr>`;
  };
  const rows = gruppen.map(g => {
    if (g.length === 1) return zeile(g[0]);
    const su = f => g.reduce((s, p) => s + p[f], 0), qty = su('qty'), cost = su('cost'), wert = su('value'), gv = wert - cost, anteil = su('weight');
    return `<tr class="fonds-zeile"><td><div class="name">${esc(muenzName(g[0]))} zusammen</div><div class="sub">${g.map(p => esc(p.symbol)).join(' + ')}</div></td>
      <td class="r"><b>${qf(qty)}</b></td><td class="r">${money(cost / qty)}</td><td class="r">${px(wert / qty, base())}</td><td class="r"><b>${money(wert)}</b></td>
      <td><span class="weight"><i style="width:${Math.min(100, anteil).toFixed(1)}%"></i></span>${nf(1, 1).format(anteil)} %</td>
      <td class="r ${cls(gv)}">${signed(gv)}<div class="sub ${cls(gv)}">${pct(cost ? gv / cost * 100 : 0)}</div></td><td></td></tr>${g.map(p => zeile(p, true)).join('')}`;
  }).join('');
  $('#posTable').innerHTML = `<tr><th>Wertpapier</th><th class="r">Stück</th><th class="r">Ø Einstand</th><th class="r">Kurs</th><th class="r">Wert</th><th>Anteil</th><th class="r">G/V</th><th></th></tr>`
    + fondsBestandZeilen()
    + (rows || `<tr class="empty-row"><td colspan="8">Noch keine Positionen – unter „Handeln“ das erste Wertpapier kaufen.</td></tr>`);
  bindSymRows('#posTable');
  $$('#posTable tr[data-fbestand]').forEach(tr => tr.onclick = () => {
    const id = tr.dataset.fbestand;
    if (FONDS_OFFEN.has(id)) FONDS_OFFEN.delete(id); else FONDS_OFFEN.add(id);
    try { localStorage.setItem('boerse-fonds-offen', JSON.stringify([...FONDS_OFFEN])); } catch { /* egal */ }
    renderOverview();
  });
  fondsZeile();
}

/* Fonds im Depot – zwei Tafeln.

   Ein Fonds ist kein Wertpapier: In der Positionsliste darüber stehen die einzelnen Stücke, die
   seine Agenten gekauft haben. Diese Tafeln sind die Klammer darum.

   1. „Laufende Fonds“ – die gekauften, gefüllt aus den Agenten, die ihre Kennung tragen (fondsId).
   2. „Aufgehobene Fonds“ – die, die nur gespeichert sind und (noch) nicht handeln. Die standen
      früher allein im Reiter „Fonds“ und waren vom Depot aus nicht zu sehen; wer einen angelegt
      hatte, fand ihn hier nicht wieder.

   Ein Klick auf eine Zeile springt in den Reiter „Fonds“ zu genau diesem Fonds
   (fonds.js → window.fondsOeffnen). */
function fondsZeile() {
  const ziel = $('#fondsLauf');
  if (!ziel) return;
  const alle = S?.fonds || [];
  const laufen = alle.filter(f => f.laeuft);
  const ruhen = alle.filter(f => !f.laeuft).slice().sort((a, b) => b.nummer - a.nummer);
  if (!laufen.length && !ruhen.length) { ziel.innerHTML = ''; return; }
  const zeilen = laufen.map(f => {
    const ag = (S.agents || []).filter(a => a.fondsId === f.id);
    let wert = 0, einstand = 0, gebucht = 0, drin = 0, warten = 0;
    for (const a of ag) {
      const k = S.quotes?.[a.symbol]?.priceBase ?? null;
      if (a.heldQty > 0) { drin++; wert += k ? a.heldQty * k : a.heldCost; }
      einstand += a.heldCost || 0;
      gebucht += a.realized || 0;
      warten += (a.pending || []).length;
    }
    const gv = wert - einstand + gebucht;
    return `<tr class="click" data-fonds="${esc(f.id)}">
      <td><div class="name">${esc(f.name)}</div>
        <div class="sub">${ag.length} Agent${ag.length === 1 ? '' : 'en'} ·
          ${f.modus === 'auto' ? 'handelt selbst' : 'schlägt nur vor'} · seit ${dt(f.gestartet, false)}</div></td>
      <td class="r">${drin} / ${ag.length}<div class="sub">im Markt</div></td>
      <td class="r">${money(f.einsatzLive)}<div class="sub">eingeplant</div></td>
      <td class="r"><b>${money(wert)}</b><div class="sub">Einstand ${money(einstand)}</div></td>
      <td class="r ${cls(gebucht)}">${signed(gebucht)}<div class="sub">abgerechnet</div></td>
      <td class="r ${cls(gv)}"><b>${signed(gv)}</b></td>
      <td class="r">${warten ? `<span class="neg">${warten} Vorschläge</span>` : '–'}</td>
    </tr>`;
  }).join('');
  // Die aufgehobenen: Sie besitzen nichts und kosten nichts – gezeigt wird deshalb, was sie im
  // Prüfteil geleistet haben, und zwar der Abstand zum bloßen Halten. Das ist die ehrliche Zahl.
  // signed() schreibt Geld; hier geht es um Prozent – deshalb eine eigene kleine Schreibweise.
  const proz = v => (v > 0 ? '+' : '') + nf(1, 1).format(v) + ' %';
  const ruheZeilen = ruhen.map(f => {
    const pr = f.pruefung;
    const papiere = f.papiere || [];
    const gegenHalten = pr ? pr.ertrag - pr.haltenErtrag : null;
    return `<tr class="click" data-fonds="${esc(f.id)}">
      <td><div class="name">${esc(f.name)}</div>
        <div class="sub">${papiere.length === 1 ? esc(papiere[0].name || papiere[0].symbol)
          : papiere.length + ' Wertpapiere'} · Takt ${esc(f.taktName || f.takt)} ·
          aufgehoben ${dt(f.created, false)}</div></td>
      <td class="r">${papiere.length}</td>
      <td class="r">${money(f.start, f.waehrung)}<div class="sub">im Training</div></td>
      <td class="r ${pr ? cls(pr.ertrag) : 'muted'}">${pr ? proz(pr.ertrag) : '–'}
        <div class="sub">Prüfteil</div></td>
      <td class="r ${gegenHalten === null ? 'muted' : cls(gegenHalten)}">${
        gegenHalten === null ? '–' : proz(gegenHalten)}<div class="sub">gegen Halten</div></td>
      <td class="r muted">${f.angelegt ? f.angelegt + '×' : '–'}<div class="sub">angelegt</div></td>
    </tr>`;
  }).join('');

  ziel.innerHTML = `
  ${laufen.length ? `<div class="panel">
    <div class="panel-head"><h2>Laufende Fonds</h2>
      <span class="muted">${laufen.length} Fonds · angelegt im Kauftraining</span></div>
    <div class="table-wrap"><table class="tbl">
      <tr><th>Fonds</th><th class="r">Papiere</th><th class="r">Geld</th><th class="r">im Depot</th>
        <th class="r">abgerechnet</th><th class="r">G/V</th><th class="r">offen</th></tr>
      ${zeilen}
    </table></div>
    <small class="hint">Ein Fonds besitzt nichts: Seine Agenten kaufen auf deinen Namen, die Stücke stehen
      oben bei den Positionen. Diese Tafel fasst nur zusammen, was zu welchem Fonds gehört. Zum Anhalten
      oder Nachsehen auf die Zeile klicken.</small>
  </div>` : ''}
  ${ruhen.length ? `<div class="panel">
    <div class="panel-head"><h2>Aufgehobene Fonds</h2>
      <span class="muted">${ruhen.length} gespeichert · handeln nicht</span></div>
    <div class="table-wrap"><table class="tbl">
      <tr><th>Fonds</th><th class="r">Papiere</th><th class="r">Startguthaben</th><th class="r">Prüfteil</th>
        <th class="r">gegen Halten</th><th class="r">Agenten</th></tr>
      ${ruheZeilen}
    </table></div>
    <small class="hint">Diese Fonds sind Aufzeichnungen aus dem Kauftraining: Sie besitzen nichts und
      kaufen nichts, sie kosten also auch nichts. Die Zahlen sind <b>Prüfteil</b>-Zahlen aus der
      Vergangenheit, kein Guthaben. Auf die Zeile klicken, um sie anzusehen, zu kaufen oder zu löschen.</small>
  </div>` : ''}`;
  $$('#fondsLauf tr[data-fonds]').forEach(tr => tr.onclick = () =>
    (window.fondsOeffnen ? window.fondsOeffnen(tr.dataset.fonds) : setView('fonds')));
}
function bindSymRows(sel) {
  $$(sel + ' tr[data-sym]').forEach(tr => tr.onclick = e => {
    const act = e.target.closest('[data-act]')?.dataset.act;
    if (act === 'rmwatch') { e.stopPropagation(); api.post('/api/watchlist', { symbol: tr.dataset.sym, action: 'remove' }).then(refresh); return; }
    openSymbol(tr.dataset.sym, act === 'sell' ? 'sell' : act === 'buy' ? 'buy' : undefined);
  });
}
$$('#histRange button').forEach(b => b.onclick = () => {
  $$('#histRange button').forEach(x => x.classList.toggle('on', x === b));
  histDays = +b.dataset.r; renderOverview();
});

/* ───────── Suche ───────── */
let searchTimer = null, searchSel = -1, searchItems = [], searchLaeuft = false;
$('#search').addEventListener('input', e => {
  clearTimeout(searchTimer);
  const q = e.target.value.trim();
  if (q.length < 1) { $('#searchResults').innerHTML = ''; return; }
  // Die eigenen Fonds stehen schon im Browser – die sofort zeigen, statt auf den Kursdienst zu warten.
  searchItems = [];
  searchLaeuft = true;
  renderSearch();
  searchTimer = setTimeout(async () => {
    try {
      searchItems = await api.get('/api/search?q=' + encodeURIComponent(q));
      searchSel = -1; searchLaeuft = false; renderSearch();
    } catch (err) {
      searchItems = [];
      searchLaeuft = false;
      renderSearch();
      $('#searchResults').insertAdjacentHTML('beforeend',
        `<div class="sr"><span class="neg">${esc(err.message)}</span></div>`);
    }
  }, 280);
});
$('#search').addEventListener('keydown', e => {
  if (e.key === 'ArrowDown') { searchSel = Math.min(searchItems.length - 1, searchSel + 1); renderSearch(); e.preventDefault(); }
  else if (e.key === 'ArrowUp') { searchSel = Math.max(0, searchSel - 1); renderSearch(); e.preventDefault(); }
  else if (e.key === 'Enter') {
    const it = searchItems[Math.max(0, searchSel)];
    if (it) pick(it.symbol); else if (e.target.value.trim()) pick(e.target.value.trim().toUpperCase());
  } else if (e.key === 'Escape') { $('#searchResults').innerHTML = ''; }
});
document.addEventListener('click', e => { if (!e.target.closest('.search-box')) $('#searchResults').innerHTML = ''; });
/* Eigene Fonds, die zum Suchwort passen – nach Name, Nummer oder einem ihrer Wertpapiere.
   Sie stehen über den Wertpapieren, weil es die eigenen Sachen sind und weil man sonst gar nicht
   auf die Idee käme, hier nach ihnen zu suchen. Gesucht wird im Browser, im schon geladenen
   Spielstand – dafür braucht es keine Anfrage an den Kursdienst. */
function eigeneFondsSuchen(q) {
  const n = (q || '').trim().toLowerCase();
  if (!n) return [];
  return (S?.fonds || []).filter(f =>
    (f.name || '').toLowerCase().includes(n)
    || String(f.nummer) === n
    || (f.papiere || []).some(p => (p.symbol || '').toLowerCase().includes(n)
      || (p.name || '').toLowerCase().includes(n)))
    .slice()
    .sort((a, b) => b.nummer - a.nummer)
    .slice(0, 5);
}
/* Dieselbe Suche brauchen auch das Kauftraining und die Auto-Sätze – dort gibt es eigene
   Suchfelder, und wer einen Fonds gebaut hat, sucht ihn dort genauso wie unter „Handeln“. */
// Ohne den gemeinsamen Lerner: Dessen Wertpapiere sind ein ganzer Index und passen in keinen Korb.
// Die Funktion darf NICHT selbst fondsTreffer heißen: Eine Funktion auf oberster Ebene ist dasselbe
// wie window.fondsTreffer – sie überschriebe sich und riefe sich endlos selbst auf.
window.fondsTreffer = q => eigeneFondsSuchen(q).filter(f => f.art !== 'gemeinsam');

function renderSearch() {
  const fonds = eigeneFondsSuchen($('#search').value);
  const fondsZeilen = fonds.map(f => {
    const papiere = f.papiere || [];
    return `<div class="sr" data-fonds="${esc(f.id)}"><div>
      <div class="n">${esc(f.name)}</div>
      <div class="muted">${papiere.length === 1 ? esc(papiere[0].name || papiere[0].symbol)
        : papiere.length + ' Wertpapiere'} · Takt ${esc(f.taktName || f.takt)}</div></div>
      <div class="m">Eigener Fonds<br>${f.art === 'gemeinsam' ? 'Mitlauf ansehen' : f.laeuft ? 'läuft schon' : 'kaufen'}</div></div>`;
  }).join('');
  const wertpapiere = searchItems.length ? searchItems.map((r, i) =>
    `<div class="sr ${i === searchSel ? 'sel' : ''}" data-s="${esc(r.symbol)}"><div><div class="n">${esc(r.name)}</div><div class="muted">${esc(r.symbol)}</div></div><div class="m">${esc(r.type)}<br>${esc(r.exchange)}</div></div>`).join('')
    : (searchLaeuft ? '<div class="sr muted">Sucht Wertpapiere …</div>'
      : (fonds.length ? '' : '<div class="sr muted">Nichts gefunden</div>'));
  $('#searchResults').innerHTML = fondsZeilen + wertpapiere;
  $$('#searchResults .sr[data-s]').forEach(el => el.onclick = () => pick(el.dataset.s));
  $$('#searchResults .sr[data-fonds]').forEach(el => el.onclick = () => {
    $('#searchResults').innerHTML = ''; $('#search').value = '';
    fondsHandeln(el.dataset.fonds);
  });
}
function pick(sym) { $('#searchResults').innerHTML = ''; $('#search').value = ''; openSymbol(sym); }

/* Einen eigenen Fonds hier in „Handeln“ öffnen – mit seinem Kaufbogen, an Ort und Stelle.

   Bis zum 25.12.2026 sprang der Treffer in den Reiter „Eigene Fonds“. Das war gut gemeint und
   falsch: Wer in der Handelssuche nach seinem Fonds sucht, will ihn kaufen. Stattdessen landete er
   in einem anderen Teil des Programms und musste dort den Bogen erst wiederfinden. Ein Suchtreffer
   unter „Handeln“ muss zum Kaufen führen, so wie bei jeder Aktie auch.

   Gekauft wird weiterhin, was ein Fonds ist: je Wertpapier ein Agent mit der antrainierten
   Einstellung. Es gibt kein Papier „Fonds 1“ mit einem eigenen Kurs – das wäre eine Erfindung, und
   das Depot zeigte dann einen Wert, den niemand an einer Börse bekäme. */
function fondsHandeln(id) {
  if (view !== 'trade') setView('trade');
  $('#tradeEmpty').classList.add('hidden');
  $('#tradeMain').classList.add('hidden');
  const ziel = $('#tradeFonds');
  ziel.classList.remove('hidden');
  if (!window.fondsKaufbogen || !window.fondsKaufbogen(id, ziel)) {
    ziel.innerHTML = `<div class="panel"><p class="muted">Diesen Fonds gibt es nicht mehr –
      vielleicht wurde er gelöscht. Im Reiter <b>Eigene Fonds</b> stehen die vorhandenen.</p></div>`;
  }
  $('#backBar').classList.remove('hidden'); zurueckText();
  window.scrollTo(0, 0);
}

// Die ersten vier sind Fonds – drei ETFs und ein klassischer Investmentfonds. Sie stehen vorn und
// heißen hier ausdrücklich „Fonds“, weil ein Nutzer lange gesucht hat, wo man Fonds kauft: Das Wort
// war im Spiel vom Reiter „Eigene Fonds“ belegt (aufgehobene Trainings), und in der Suchzeile stand
// nur „Aktie, ETF, Krypto“. Gehandelt werden sie wie jede Aktie, es brauchte nie etwas Eigenes.
const QUICK = [['EUNL.DE', 'Fonds: MSCI World'], ['VWCE.DE', 'Fonds: FTSE All-World'], ['SXR8.DE', 'Fonds: S&P 500'], ['0P00000G7B.F', 'Fonds: DWS Top Dividende'], ['SAP.DE', 'SAP'], ['SIE.DE', 'Siemens'], ['ALV.DE', 'Allianz'], ['RHM.DE', 'Rheinmetall'], ['AAPL', 'Apple'], ['NVDA', 'Nvidia'], ['MSFT', 'Microsoft'], ['TSLA', 'Tesla'], ['BTC-EUR', 'Bitcoin']];
$('#quickPicks').innerHTML = QUICK.map(([s, n]) => `<button class="chip" data-s="${s}">${n}</button>`).join('');
$$('#quickPicks .chip').forEach(c => c.onclick = () => openSymbol(c.dataset.s));

/* ───────── Handeln ───────── */
// Bruchstücke: laut Einstellung – Kryptowährungen immer (wie beim Server, BoersenSpiel.OrderAsync).
const bruch = () => !!S?.settings?.fractional || T.quote?.type === 'CRYPTOCURRENCY';
/* Ein Name, der zur Kursseite der Aktie führt. Im Rahmen des Tiefentrainings öffnet sie die Hauptseite. */
const kursLink = (sym, name) => `<button type="button" class="kurs-link" data-kurs="${esc(sym)}" title="Kursseite öffnen">${esc(name || sym)}</button>`;
document.addEventListener('click', e => {
  const b = e.target.closest?.('[data-kurs]');
  if (b) (TIEF ? window.parent : window).openSymbol(b.dataset.kurs);
});

async function openSymbol(sym, side, merken = true) {
  if (merken) {
    if (view !== 'trade') NAV.push({ view, scroll: window.scrollY });
    else if (T.symbol && T.symbol !== sym) NAV.push({ sym: T.symbol, name: T.quote?.name });
    if (NAV.length > 30) NAV.shift();
  }
  T.symbol = sym; localStorage.setItem('boerse-sym', sym);
  if (side) setSide(side);
  if (view !== 'trade') setView('trade');
  $('#tradeEmpty').classList.add('hidden');
  $('#tradeFonds').classList.add('hidden');
  $('#tradeMain').classList.remove('hidden');
  $('#backBar').classList.remove('hidden'); zurueckText();
  window.scrollTo(0, 0);
  $('#instHead').innerHTML = `<div class="muted">Lade ${esc(sym)} …</div>`;
  T.quote = null; T.chart = null;
  ['oLimit', 'oStop'].forEach(id => $('#' + id).value = '');
  try {
    T.quote = await api.get('/api/quote?s=' + encodeURIComponent(sym));
  } catch (e) {
    $('#instHead').innerHTML = `<div class="neg">${esc(e.message)}</div>`; return;
  }
  prefillPrices();
  renderInst();
  loadChart();
  renderTradeSide();
  updateTicket();
  // Firmentafel: Profil, Zahlen, Lage und Zeitleiste (firma.js). Lädt für sich, damit das
  // Handelsfenster nicht darauf wartet.
  window.firmaAnzeigen?.(sym);
}

function renderInst() {
  const q = T.quote; if (!q || !S?.initialized) return;
  const inWatch = S?.watchlist?.some(w => w.symbol === q.symbol);
  const pos = S?.positions?.find(p => p.symbol === q.symbol);
  const conv = q.currency !== base() ? `<div class="muted">≈ ${money(q.priceBase)}</div>` : '';
  $('#instHead').innerHTML = `
    <div>
      <h1>${esc(q.name)} <button class="iconbtn ${inWatch ? 'on' : ''}" id="starBtn" title="${inWatch ? 'Von Watchlist entfernen' : 'Zur Watchlist'}">${inWatch ? '★' : '☆'}</button>
        <button class="btn ghost small" id="planBtn" title="Regelmäßig automatisch kaufen">🔁 Sparplan</button></h1>
      <div class="meta">${esc(q.symbol)} · ${esc(q.exchange)} · ${esc(q.type)} · ${esc(q.currency)}</div>
      <div class="mkt ${q.open ? 'open' : ''}">${q.open ? 'Börse offen' : 'Börse geschlossen'}${q.time ? ' · Kurs von ' + dt(q.time) : ''}</div>
      ${pos ? `<div class="holding">Im Depot: <b>${qf(pos.qty)} Stk.</b> · Ø ${money(pos.avg)} · <span class="${cls(pos.pnl)}">${signed(pos.pnl)} (${pct(pos.pnlPct)})</span></div>` : ''}
    </div>
    <div class="px">
      <div class="big">${px(q.price, q.currency)}</div>
      <div class="chg ${cls(q.change)}">${signed(q.change, v => px(v))} (${pct(q.changePct)})</div>
      ${conv}
      ${q.w52l ? `<div class="muted" style="font-size:12px">52W: ${px(q.w52l)} – ${px(q.w52h)}</div>` : ''}
    </div>`;
  $('#starBtn').onclick = async () => {
    await api.post('/api/watchlist', { symbol: q.symbol, action: inWatch ? 'remove' : 'add' });
    await refresh(); renderInst();
  };
  $('#planBtn').onclick = () => window.sparplanDialog?.({ symbol: q.symbol, name: q.name });
  $$('#ticket .cur').forEach(e => e.textContent = cs(q.currency));
}

async function loadChart() {
  if (!T.symbol) return;
  const sym = T.symbol, rng = T.range;
  try {
    const c = await api.get(`/api/chart?s=${encodeURIComponent(sym)}&range=${rng}`);
    if (sym !== T.symbol || rng !== T.range) return;
    T.chart = c; drawPriceChart();
  } catch (e) { $('#priceChart').innerHTML = `<div class="nodata">${esc(e.message)}</div>`; }
}
function drawPriceChart() {
  if (!T.chart) return;
  const q = T.quote, levels = [], legend = [];
  const pos = S?.positions?.find(p => p.symbol === T.symbol);
  if (pos && q) { levels.push({ value: pos.avg / q.fx, color: '#4f8cff' }); legend.push(['#4f8cff', 'Ø Einstand']); }
  for (const o of (S?.orders || [])) {
    if (o.status !== 'open' || o.symbol !== T.symbol) continue;
    const col = o.side === 'buy' ? '#22c55e' : '#f05252';
    if (o.stop != null) levels.push({ value: o.stop, color: col });
    if (o.limit != null) levels.push({ value: o.limit, color: col, dash: '2 3' });
  }
  if (levels.length > (pos ? 1 : 0)) legend.push(['#22c55e', 'Kauforders'], ['#f05252', 'Verkaufsorders']);
  const tk = ticketValues();
  if (tk.stop) levels.push({ value: tk.stop, color: '#f5b942' });
  if (tk.limit) levels.push({ value: tk.limit, color: '#f5b942', dash: '2 3' });
  if (tk.stop || tk.limit) legend.push(['#f5b942', 'Neue Order']);
  let pts = T.chart.points;
  if (T.range === '1d' && q && pts.length && q.open) pts = pts.concat([[q.time || S.now, q.price]]);
  lineChart($('#priceChart'), pts, { ref: T.chart.prevClose ?? undefined, levels, empty: 'Keine Kursdaten für diesen Zeitraum' });
  $('#chartLegend').innerHTML = legend.map(([c, l]) => `<span><i style="border-color:${c}"></i>${l}</span>`).join('');
}
$$('#chartRange button').forEach(b => b.onclick = () => {
  $$('#chartRange button').forEach(x => x.classList.toggle('on', x === b));
  T.range = b.dataset.r; loadChart();
});

function renderTradeSide() {
  if (!S?.initialized) return;
  if (!T.symbol) {
    // Steht hier gerade ein Fondsbogen, bleibt er stehen – er gehört zu keinem Symbol, und ihn
    // wegzuräumen hieße, dem Nutzer das Formular unter den Händen wegzunehmen.
    if (!$('#tradeFonds').classList.contains('hidden')) return;
    $('#tradeEmpty').classList.remove('hidden'); $('#tradeMain').classList.add('hidden');
    $('#backBar').classList.add('hidden'); return;
  }
  if (!T.quote) return;
  renderInst();
  const os = S.orders.filter(o => o.status === 'open' && o.symbol === T.symbol);
  $('#symOrders').innerHTML = orderRows(os, true, false);
  bindOrderActs('#symOrders');
  const tx = S.transactions.filter(t => t.symbol === T.symbol);
  $('#symTx').innerHTML = txRows(tx, false);
  drawPriceChart();
  updateTicket();
}

/* Order-Ticket */
const TYPES = {
  buy: [
    ['market', 'Market (billigst)', 'Sofort zum aktuellen Kurs kaufen. Bei geschlossener Börse zur nächsten Eröffnung.'],
    ['limit', 'Limit', 'Kaufen, sobald der Kurs auf oder unter das Limit fällt – nie teurer als das Limit.'],
    ['stop', 'Stop-Buy (Start-Kauf)', 'Kaufen, sobald der Kurs auf oder über den Stop steigt (z. B. bei Ausbruch nach oben). Ausführung zum nächsten Kurs.'],
    ['stoplimit', 'Stop-Limit-Buy', 'Wird der Stop erreicht, entsteht eine Limit-Order – kauft nur bis zum Limit.'],
    ['trailing', 'Trailing-Stop-Buy', 'Der Stop folgt dem Kurs nach unten im festen %-Abstand. Kauft, wenn der Kurs vom Tief um X % steigt.'],
  ],
  sell: [
    ['market', 'Market (bestens)', 'Sofort zum aktuellen Kurs verkaufen. Bei geschlossener Börse zur nächsten Eröffnung.'],
    ['limit', 'Limit / Take-Profit', 'Verkaufen, sobald der Kurs auf oder über das Limit steigt – nie billiger als das Limit.'],
    ['stop', 'Stop-Loss', 'Verkaufen, sobald der Kurs auf oder unter den Stop fällt. Ausführung zum nächsten Kurs (auch darunter möglich).'],
    ['stoplimit', 'Stop-Limit-Sell', 'Wird der Stop erreicht, entsteht eine Limit-Verkaufsorder – verkauft nur ab dem Limit.'],
    ['trailing', 'Trailing-Stop-Loss', 'Der Stop zieht mit steigendem Kurs im %-Abstand nach oben und sichert so Gewinne.'],
    ['oco', 'OCO: Stop-Loss + Take-Profit', 'Zwei Orders gleichzeitig. Wird eine ausgeführt, wird die andere automatisch gestrichen.'],
  ],
};
function setSide(side) {
  T.side = side;
  $$('#sideSeg button').forEach(b => b.classList.toggle('on', b.dataset.side === side));
  const prev = $('#oType').value;
  $('#oType').innerHTML = TYPES[side].map(([v, l]) => `<option value="${v}">${l}</option>`).join('');
  $('#oType').value = TYPES[side].some(t => t[0] === prev) ? prev : 'market';
  prefillPrices();
  updateTicket();
}
$$('#sideSeg button').forEach(b => b.onclick = () => setSide(b.dataset.side));
$('#oType').onchange = () => { prefillPrices(true); updateTicket(); };
$$('#unitSeg button').forEach(b => b.onclick = () => {
  T.unit = b.dataset.u;
  $$('#unitSeg button').forEach(x => x.classList.toggle('on', x === b));
  $('#oQty').value = ''; updateTicket();
});
$('#oValid').onchange = () => { $('#oValidDate').classList.toggle('hidden', $('#oValid').value !== 'date'); };
['oQty', 'oLimit', 'oStop', 'oTrail', 'slVal', 'tpVal', 'slOn', 'tpOn', 'slMode', 'tpMode'].forEach(id => $('#' + id).addEventListener('input', () => { updateTicket(); drawPriceChart(); }));

function prefillPrices(force) {
  const q = T.quote; if (!q) return;
  const t = $('#oType').value, p = q.price, buy = T.side === 'buy';
  const r = v => +v.toFixed(pdig(v));
  const setIf = (id, v) => { if (force || !$('#' + id).value) $('#' + id).value = inNum(r(v)); };
  if (t === 'limit') setIf('oLimit', buy ? p * 0.98 : p * 1.05);
  if (t === 'stop') setIf('oStop', buy ? p * 1.02 : p * 0.92);
  if (t === 'stoplimit') { setIf('oStop', buy ? p * 1.02 : p * 0.92); setIf('oLimit', buy ? p * 1.03 : p * 0.91); }
  if (t === 'oco') { setIf('oStop', p * 0.92); setIf('oLimit', p * 1.15); }
}

function freeQty(sym) {
  const pos = S.positions.find(p => p.symbol === sym);
  if (!pos) return 0;
  const groups = {};
  for (const o of S.orders) if (o.status === 'open' && o.side === 'sell' && o.symbol === sym) { const g = o.oco || o.id; groups[g] = Math.max(groups[g] || 0, o.qty); }
  return Math.max(0, pos.qty - Object.values(groups).reduce((a, b) => a + b, 0));
}

function ticketValues() {
  const t = $('#oType').value;
  const v = { type: t, stop: null, limit: null, trail: null };
  if (['stop', 'stoplimit', 'oco'].includes(t)) v.stop = parseNum($('#oStop').value) || null;
  if (['limit', 'stoplimit', 'oco'].includes(t)) v.limit = parseNum($('#oLimit').value) || null;
  if (t === 'trailing') v.trail = parseNum($('#oTrail').value) || null;
  return v;
}

function refPrice() {
  const q = T.quote, v = ticketValues(), buy = T.side === 'buy';
  if (!q) return null;
  if (v.type === 'limit') return v.limit;
  if (v.type === 'stop') return v.stop;
  if (v.type === 'stoplimit') return buy ? Math.max(v.stop || 0, v.limit || 0) : v.limit;
  if (v.type === 'trailing') return q.price * (1 + (buy ? 1 : -1) * (v.trail || 0) / 100);
  if (v.type === 'oco') return v.limit;
  return q.price;
}

function computeQty() {
  const raw = parseNum($('#oQty').value);
  if (isNaN(raw) || raw <= 0) return 0;
  if (T.unit === 'qty') return raw;
  const rp = refPrice(); if (!rp) return 0;
  let q = raw / (rp * T.quote.fx);
  q = bruch() ? Math.floor(q * 1e6) / 1e6 : Math.floor(q);
  return q;
}
function fee(amount) {
  const s = S.settings;
  const g = Math.max(s.feeFixed + amount * s.feePct / 100, s.feeMin || 0);
  return s.feeMax > 0 ? Math.min(g, s.feeMax) : g;   // jede Direktbank deckelt nach oben
}

function updateTicket() {
  if (!S?.initialized || !T.quote) return;
  const q = T.quote, t = $('#oType').value, buy = T.side === 'buy', v = ticketValues();
  const info = TYPES[T.side].find(x => x[0] === t);
  $('#typeHint').textContent = info ? info[2] : '';
  $('#fStop').classList.toggle('hidden', !['stop', 'stoplimit', 'oco'].includes(t));
  $('#fLimit').classList.toggle('hidden', !['limit', 'stoplimit', 'oco'].includes(t));
  $('#fTrail').classList.toggle('hidden', t !== 'trailing');
  $('#fAttach').classList.toggle('hidden', !buy);
  $('#lblStop').textContent = t === 'oco' ? 'Stop-Loss bei' : buy ? 'Stop (kaufen ab)' : 'Stop (verkaufen bei)';
  $('#lblLimit').textContent = t === 'oco' ? 'Take-Profit bei' : buy ? (t === 'stoplimit' ? 'Limit (maximal zahlen)' : 'Limit (maximal zahlen)') : 'Limit (mindestens erhalten)';
  const rel = (val) => val ? `${pct((val - q.price) / q.price * 100)} zum aktuellen Kurs` : '';
  $('#stopHint').textContent = rel(v.stop);
  $('#limitHint').textContent = rel(v.limit);
  $('#trailHint').textContent = v.trail ? `Start-Stop bei ${px(q.price * (1 + (buy ? 1 : -1) * v.trail / 100), q.currency)}` : '';
  // %-Schnellwahl
  $$('#ticket .quick.pct').forEach(el => {
    const steps = [-10, -5, -2, -1, 1, 2, 5, 10];
    el.innerHTML = steps.map(s => `<button type="button" data-p="${s}">${s > 0 ? '+' : ''}${s} %</button>`).join('');
    $$('button', el).forEach(b => b.onclick = () => { const v2 = q.price * (1 + b.dataset.p / 100); $('#' + el.dataset.target).value = inNum(+v2.toFixed(pdig(v2))); updateTicket(); drawPriceChart(); });
  });
  // Mengen-Schnellwahl
  const qq = $('#qtyQuick');
  if (buy) {
    const avail = S.available;
    const opts = T.unit === 'amt' ? [100, 500, 1000, 5000].filter(x => x < avail).map(x => [nf(0, 0).format(x) + ' ' + cs(base()), x]) : [];
    opts.push(['25 %', 'p25'], ['50 %', 'p50'], ['Max', 'p100']);
    qq.innerHTML = opts.map(([l, val]) => `<button type="button" data-v="${val}">${l}</button>`).join('');
  } else {
    qq.innerHTML = ['25 %', '50 %', 'Alle'].map((l, i) => `<button type="button" data-v="s${[25, 50, 100][i]}">${l}</button>`).join('');
  }
  $$('button', qq).forEach(b => b.onclick = () => {
    const val = b.dataset.v, rp = refPrice() || q.price;
    if (val.startsWith('p')) {
      const f = +val.slice(1) / 100;
      let budget = S.available * f;
      budget = Math.max(0, budget - fee(budget)) / (1 + S.settings.feePct / 100) * (T.side === 'buy' && t === 'market' ? 0.995 : 1);
      if (T.unit === 'amt') $('#oQty').value = nf(2, 2).format(Math.floor(budget * 100) / 100).replace(/\./g, '');
      else { let n = budget / (rp * q.fx); n = bruch() ? Math.floor(n * 1e4) / 1e4 : Math.floor(n); $('#oQty').value = String(n).replace('.', ','); }
    } else if (val.startsWith('s')) {
      const f = +val.slice(1) / 100, free = freeQty(q.symbol);
      let n = free * f; n = bruch() ? Math.floor(n * 1e6) / 1e6 : Math.floor(n);
      if (f === 1) n = free;
      if (T.unit === 'amt') { T.unit = 'qty'; $$('#unitSeg button').forEach(x => x.classList.toggle('on', x.dataset.u === 'qty')); }
      $('#oQty').value = String(+n.toFixed(6)).replace('.', ',');
    } else {
      $('#oQty').value = String(val);
    }
    updateTicket();
  });

  const qty = computeQty();
  const rp = refPrice();
  if (T.unit === 'amt') $('#qtyHint').textContent = qty ? `≈ ${qf(qty)} Stück` : (bruch() ? '' : 'Nur ganze Stücke – Betrag reicht ggf. nicht für 1 Stück');
  else $('#qtyHint').textContent = !buy ? `Frei verfügbar: ${qf(freeQty(q.symbol))} Stk.` : '';
  const gross = qty * (rp || 0) * q.fx;
  const f = qty ? fee(gross) : 0;
  const lines = [];
  lines.push([t === 'market' ? 'Kurswert (ca.)' : 'Kurswert zum ' + (t === 'stop' ? 'Stop' : t === 'trailing' ? 'Start-Stop' : 'Limit'), money(gross)]);
  lines.push(['Gebühr', money(f)]);
  if (buy) {
    lines.push(['Gesamt', money(gross + f), 'tot']);
    lines.push(['Verfügbar', money(S.available)]);
    lines.push(['Danach verfügbar', `<span class="${S.available - gross - f < 0 ? 'neg' : ''}">${money(S.available - gross - f)}</span>`]);
  } else {
    lines.push(['Erlös', money(gross - f), 'tot']);
    const pos = S.positions.find(p => p.symbol === q.symbol);
    if (pos && qty) { const r = gross - f - pos.avg * qty; lines.push(['Gewinn/Verlust (ca.)', `<span class="${cls(r)}">${signed(r)}</span>`]); }
  }
  $('#summary').innerHTML = lines.map(([l, v, c]) => `<div class="${c || ''}"><span>${l}</span><span>${v}</span></div>`).join('');

  // Warnungen
  const w = [];
  if (!q.open && !S.settings.afterHours) w.push('Börse ist geschlossen – die Order wird ab der nächsten Öffnung geprüft.');
  if (q.open === false && S.settings.afterHours) w.push('Börse geschlossen – Handel außerhalb der Handelszeiten ist aktiv: Ausführung zum letzten Kurs.');
  if (t === 'stop' && v.stop && (buy ? v.stop <= q.price : v.stop >= q.price)) w.push(`Stop liegt ${buy ? 'unter' : 'über'} dem aktuellen Kurs – die Order wird sofort ausgelöst.`);
  if (t === 'limit' && v.limit && (buy ? v.limit >= q.price : v.limit <= q.price)) w.push(`Limit ist sofort erreichbar – Ausführung zum aktuellen Kurs (${px(q.price, q.currency)}).`);
  if (buy && $('#slOn').checked && $('#slMode').value === 'price' && parseNum($('#slVal').value) >= (rp || q.price)) w.push('Stop-Loss liegt über dem Kaufkurs.');
  if (buy && $('#tpOn').checked && $('#tpMode').value === 'price' && parseNum($('#tpVal').value) <= (rp || q.price)) w.push('Take-Profit liegt unter dem Kaufkurs.');
  if (!buy && freeQty(q.symbol) <= 0) w.push('Keine freien Stücke im Depot (evtl. durch offene Verkaufsorders gebunden).');
  $('#warn').innerHTML = w.map(esc).join('<br>');
  $('#warn').classList.toggle('hidden', !w.length);

  const sb = $('#submitBtn');
  sb.className = 'btn big ' + (buy ? 'buy' : 'sell');
  sb.textContent = (buy ? 'Kaufen' : 'Verkaufen') + (qty ? ` · ${qf(qty)} Stk.` : '') + (t !== 'market' ? ' (' + (TYPES[T.side].find(x => x[0] === t)?.[1].split(' (')[0].split(':')[0]) + ')' : '');
  sb.disabled = !qty;
}

$('#submitBtn').onclick = async () => {
  const q = T.quote; if (!q) return;
  const v = ticketValues(), buy = T.side === 'buy';
  const body = { symbol: q.symbol, side: T.side, type: v.type, qty: computeQty() };
  if (v.limit) body.limit = v.limit;
  if (v.stop) body.stop = v.stop;
  if (v.trail) body.trailPct = v.trail;
  const val = $('#oValid').value;
  if (val === 'day') { const d = new Date(); d.setHours(23, 59, 59, 0); body.validUntil = d.getTime() / 1000; }
  if (val === 'date') {
    const s = $('#oValidDate').value; if (!s) { toast('Bitte Datum wählen', '', 'err'); return; }
    const d = new Date(s + 'T23:59:59'); body.validUntil = d.getTime() / 1000;
  }
  if (buy) {
    if ($('#slOn').checked) { body.sl = parseNum($('#slVal').value); body.slMode = $('#slMode').value; }
    if ($('#tpOn').checked) { body.tp = parseNum($('#tpVal').value); body.tpMode = $('#tpMode').value; }
  }
  const sb = $('#submitBtn'); sb.disabled = true;
  try {
    const r = await api.post('/api/order', body);
    const st = r.orders.map(o => o.status);
    if (st.includes('filled')) { /* Toast kommt über checkFills */ }
    else if (st.includes('rejected')) toast('Order abgelehnt', r.orders.find(o => o.reason)?.reason || '', 'err');
    else toast('Order angelegt', `${typeName({ ...body, oco: v.type === 'oco' })} für ${q.name}` + (r.marketOpen ? '' : ' – Börse geschlossen, Prüfung ab Öffnung'), '');
    $('#oQty').value = '';
    await refresh();
    T.quote = await api.get('/api/quote?s=' + encodeURIComponent(q.symbol)).catch(() => T.quote);
    renderTradeSide();
  } catch (e) { toast('Fehler', e.message, 'err'); }
  finally { sb.disabled = false; updateTicket(); }
};

/* ───────── Orders ───────── */
function orderRows(list, open, showName = true) {
  if (!list.length) return `<tr class="empty-row"><td colspan="10">${open ? 'Keine offenen Orders' : 'Noch keine Orders'}</td></tr>`;
  const head = `<tr><th>Erstellt</th>${showName ? '<th>Wertpapier</th>' : ''}<th>Art</th><th>Typ</th><th class="r">Stück</th><th class="r">Stop / Limit</th>${open ? '<th class="r">Aktuell</th><th class="r">Abstand</th><th>Gültig bis</th><th></th>' : '<th>Status</th><th class="r">Ausgeführt</th><th>Info</th>'}</tr>`;
  return head + list.map(o => {
    const q = S.quotes[o.symbol] || {};
    const lv = [o.stop != null ? 'S ' + px(o.stop, o.currency) : '', o.limit != null ? 'L ' + px(o.limit, o.currency) : ''].filter(Boolean).join('<br>') || (o.type === 'market' ? 'Market' : '–');
    const trig = o.type === 'limit' ? o.limit : o.type === 'stoplimit' && o.triggered ? o.limit : o.stop;
    const dist = trig && q.price ? (trig - q.price) / q.price * 100 : null;
    const trail = o.type === 'trailing' ? `<div class="sub">${nf(0, 2).format(o.trailPct)} % Abstand</div>` : '';
    const trg = (o.type === 'stoplimit' && o.triggered ? '<div class="sub">Stop ausgelöst</div>' : '') + (open && o.type === 'market' && !q.open ? '<div class="sub">wartet auf Börsenöffnung</div>' : '');
    return `<tr>
      <td>${dt(o.created)}</td>
      ${showName ? `<td class="click-sym" data-s="${esc(o.symbol)}" style="cursor:pointer"><div class="name">${esc(o.name)}</div><div class="sub">${esc(o.symbol)}</div></td>` : ''}
      <td><span class="tag ${o.side}">${o.side === 'buy' ? 'Kauf' : 'Verkauf'}</span></td>
      <td>${typeName(o)}${trail}${trg}</td>
      <td class="r">${qf(o.qty)}</td>
      <td class="r">${lv}</td>
      ${open ? `<td class="r">${px(q.price, q.currency)}</td>
        <td class="r">${dist == null ? '–' : pct(dist)}</td>
        <td>${o.validUntil ? dt(o.validUntil) : 'Widerruf'}</td>
        <td><div class="acts">${o.type !== 'market' ? `<button class="btn small ghost" data-edit="${o.id}">Ändern</button>` : ''}<button class="btn small danger" data-cancel="${o.id}">Streichen</button></div></td>`
      : `<td><span class="tag ${o.status}">${STATUS[o.status]}</span></td>
        <td class="r">${o.filledPrice != null ? px(o.filledPrice, o.currency) : '–'}<div class="sub">${o.closedAt ? dt(o.closedAt) : ''}</div></td>
        <td class="muted info">${orderInfo(o)}</td>`}
    </tr>`;
  }).join('');
}
// Info zur erledigten Order: Ausführung mit Betrag, Gebühr und Gewinn – sonst der Grund
function orderInfo(o) {
  if (o.status === 'filled') {
    const t = S.transactions.find(x => x.orderId === o.id);
    if (!t) return '';
    const teile = [(t.side === 'buy' ? 'Bezahlt ' : 'Erlös ') + money(t.total)];
    if (t.fee) teile.push('Gebühr ' + money(t.fee));
    if (t.realized != null) teile.push(`<span class="${cls(t.realized)}">G/V ${signed(t.realized)}</span>`);
    return (o.plan ? '🔁 Sparplan · ' : o.agent ? '🤖 KI-Agent · ' : '') + teile.join(' · ');
  }
  if (o.reason) return esc(o.reason);
  if (o.plan && o.status === 'open') return '🔁 Sparplan – wird zur Börsenöffnung ausgeführt';
  if (o.agent && o.status === 'open') return '🤖 KI-Agent – wird zur Börsenöffnung ausgeführt';
  return { cancelled: 'Von dir gestrichen', expired: 'Gültigkeit abgelaufen', rejected: 'Abgelehnt' }[o.status] || '';
}
function bindOrderActs(sel) {
  $$(sel + ' [data-cancel]').forEach(b => b.onclick = async e => {
    e.stopPropagation();
    try { await api.post('/api/order/cancel', { id: b.dataset.cancel }); toast('Order gestrichen'); await refresh(); } catch (err) { toast('Fehler', err.message, 'err'); }
  });
  $$(sel + ' [data-edit]').forEach(b => b.onclick = e => { e.stopPropagation(); editOrder(S.orders.find(o => o.id === b.dataset.edit)); });
  $$(sel + ' .click-sym').forEach(td => td.onclick = () => openSymbol(td.dataset.s));
}
function renderOrders() {
  const open = S.orders.filter(o => o.status === 'open');
  const past = S.orders.filter(o => o.status !== 'open');
  $('#openOrders').innerHTML = orderRows(open, true);
  $('#pastOrders').innerHTML = orderRows(past.slice(0, 200), false);
  bindOrderActs('#openOrders'); bindOrderActs('#pastOrders');
}
function editOrder(o) {
  if (!o) return;
  const f = [];
  if (['stop', 'stoplimit'].includes(o.type)) f.push(['stop', 'Stop-Kurs', o.stop]);
  if (['limit', 'stoplimit'].includes(o.type)) f.push(['limit', 'Limit', o.limit]);
  if (o.type === 'trailing') f.push(['trailPct', 'Trailing-Abstand %', o.trailPct]);
  modal(`<h2>Order ändern</h2><p>${esc(o.name)} · ${typeName(o)} · ${qf(o.qty)} Stk.</p>
    ${f.map(([k, l, v]) => `<label class="field"><span>${l}</span><input data-k="${k}" type="text" inputmode="decimal" value="${inNum(v)}"></label>`).join('')}
    <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="saveEdit">Speichern</button></div>`);
  $('#saveEdit').onclick = async () => {
    const body = { id: o.id };
    $$('#modal input[data-k]').forEach(i => body[i.dataset.k] = parseNum(i.value));
    try { await api.post('/api/order/modify', body); closeModal(); toast('Order geändert'); refresh(); } catch (e) { toast('Fehler', e.message, 'err'); }
  };
}

/* ───────── Watchlist ───────── */
function renderWatch() {
  const rows = S.watchlist.map(q => {
    if (q.error) return `<tr data-sym="${esc(q.symbol)}" class="click"><td><div class="name">${esc(q.symbol)}</div></td><td colspan="4" class="muted">${esc(q.error)}</td><td><div class="acts"><button class="btn small danger" data-act="rmwatch">Entfernen</button></div></td></tr>`;
    const rng = q.w52h && q.w52l ? (q.price - q.w52l) / (q.w52h - q.w52l) * 100 : null;
    return `<tr class="click" data-sym="${esc(q.symbol)}">
      <td><div class="name">${esc(q.name)}</div><div class="sub">${esc(q.symbol)} · ${esc(q.exchange)}</div></td>
      <td class="r"><b>${px(q.price, q.currency)}</b>${q.currency !== base() ? `<div class="sub">${money(q.priceBase)}</div>` : ''}</td>
      <td class="r ${cls(q.changePct)}">${pct(q.changePct)}</td>
      <td>${rng != null ? `<span class="weight" title="52-Wochen-Spanne"><i style="width:${Math.max(2, Math.min(100, rng)).toFixed(0)}%"></i></span><span class="sub">${px(q.w52l)} – ${px(q.w52h)}</span>` : '–'}</td>
      <td><span class="mkt ${q.open ? 'open' : ''}">${q.open ? 'offen' : 'geschlossen'}</span></td>
      <td><div class="acts"><button class="btn small buy" data-act="buy">Kaufen</button><button class="btn small danger" data-act="rmwatch">Entfernen</button></div></td>
    </tr>`;
  }).join('');
  $('#watchTable').innerHTML = `<tr><th>Wertpapier</th><th class="r">Kurs</th><th class="r">Heute</th><th>52 Wochen</th><th>Börse</th><th></th></tr>` +
    (rows || '<tr class="empty-row"><td colspan="6">Watchlist ist leer</td></tr>');
  bindSymRows('#watchTable');
}

/* ───────── Transaktionen ───────── */
function txRows(list, showName = true) {
  if (!list.length) return '<tr class="empty-row"><td colspan="9">Noch keine Transaktionen</td></tr>';
  return `<tr><th>Datum</th>${showName ? '<th>Wertpapier</th>' : ''}<th>Art</th><th>Order</th><th class="r">Stück</th><th class="r">Kurs</th><th class="r">Gebühr</th><th class="r">Betrag</th><th class="r">Realisiert</th></tr>` +
    list.map(t => `<tr>
      <td>${dt(t.ts)}</td>
      ${showName ? `<td class="click-sym" data-s="${esc(t.symbol)}" style="cursor:pointer"><div class="name">${esc(t.name)}</div><div class="sub">${esc(t.symbol)}</div></td>` : ''}
      <td><span class="tag ${t.side}">${t.side === 'buy' ? 'Kauf' : 'Verkauf'}</span></td>
      <td>${TYPE[t.type] || t.type}</td>
      <td class="r">${qf(t.qty)}</td>
      <td class="r">${px(t.price, t.currency)}${t.fx !== 1 ? `<div class="sub">Devisenkurs ${nf(4, 4).format(t.fx)}</div>` : ''}</td>
      <td class="r">${money(t.fee)}</td>
      <td class="r ${t.side === 'buy' ? 'neg' : 'pos'}">${t.side === 'buy' ? '−' : '+'}${money(t.total)}</td>
      <td class="r ${cls(t.realized)}">${t.realized != null ? signed(t.realized) : ''}</td>
    </tr>`).join('');
}
function renderTx() {
  $('#txTable').innerHTML = txRows(S.transactions);
  bindOrderActs('#txTable');
  $('#depTable').innerHTML = `<tr><th>Datum</th><th>Art</th><th class="r">Betrag</th></tr>` +
    S.deposits.slice().reverse().map(d => `<tr><td>${dt(d.ts)}</td><td>${esc(d.note)}</td><td class="r ${cls(d.amount)}">${signed(d.amount)}</td></tr>`).join('');
}
$('#csvBtn').onclick = () => {
  const head = ['Datum', 'Symbol', 'Name', 'Art', 'Ordertyp', 'Stueck', 'Kurs', 'Waehrung', 'Devisenkurs', 'Kurswert', 'Gebuehr', 'Betrag', 'Realisiert'];
  const n = v => v == null ? '' : String(v).replace('.', ',');
  const rows = S.transactions.slice().reverse().map(t => [new Date(t.ts * 1000).toLocaleString('de-DE'), t.symbol, t.name, t.side === 'buy' ? 'Kauf' : 'Verkauf', TYPE[t.type], n(t.qty), n(t.price), t.currency, n(t.fx), n(t.gross.toFixed(2)), n(t.fee.toFixed(2)), n(t.total.toFixed(2)), t.realized != null ? n(t.realized.toFixed(2)) : '']);
  const csv = [head, ...rows].map(r => r.map(c => `"${String(c).replace(/"/g, '""')}"`).join(';')).join('\n');
  const a = document.createElement('a');
  a.href = URL.createObjectURL(new Blob(['﻿' + csv], { type: 'text/csv' }));
  a.download = 'boersenspiel-transaktionen.csv'; a.click();
};

/* ───────── Modals: Einstellungen & neues Spiel ───────── */
function modal(html, locked = false) {
  $('#modal').innerHTML = html;
  $('#modalBg').classList.remove('hidden');
  $('#modalBg').dataset.locked = locked ? '1' : '';
  $$('#modal [data-close]').forEach(b => b.onclick = closeModal);
}
function closeModal() { $('#modalBg').classList.add('hidden'); }
$('#modalBg').onclick = e => { if (e.target.id === 'modalBg' && !$('#modalBg').dataset.locked) closeModal(); };
document.addEventListener('keydown', e => { if (e.key === 'Escape' && !$('#modalBg').dataset.locked) closeModal(); });

/* ───────── Ordergebühren ─────────
   Die Vorlagen bilden den deutschen Markt zum Stand Dezember 2026 ab. Sie sind als Größenordnung
   gedacht, nicht als Angebot: Jeder dieser Anbieter staffelt nach Handelsplatz, Ordergröße und
   Aktionen, und das ändert sich laufend. Die Zahl, auf die es ankommt, steht jeweils dabei.
   [Name, fix, prozentual, mindestens, Erklärung] */
/* [Name, fix, prozentual, mindestens, höchstens, Erklärung] */
const FEE_PRESETS = [
  ['Neobroker', 1, 0, 0, 0,
    'Trade Republic: 1 € je Order über die automatisch gewählte Börse, 2 € bei selbst gewählter. '
    + 'Scalable Capital im Free Broker: 0,99 € über die hauseigene EIX, 1,99 € über gettex oder Xetra. '
    + 'Für kleine und mittlere Orders die günstigste reale Wahl.'],
  ['Flatrate', 0, 0, 0, 0,
    'Scalable „Prime+“: 4,99 € im Monat, dafür sind Orders ab 250 € über die EIX kostenlos. '
    + 'Lohnt sich ab etwa fünf bis zehn Orders im Monat. Für das Spiel heißt das 0 – den '
    + 'Monatsbeitrag musst du selbst gegenrechnen.'],
  ['Direktbank günstig', 4.9, 0.25, 4.9, 69.9,
    'ING: 4,90 € plus 0,25 %, mindestens 4,90 €, höchstens 69,90 €. Handelsplatzentgelt von '
    + '0 bis 14,90 € kommt je nach Börse dazu und ist hier NICHT enthalten.'],
  ['Direktbank', 4.9, 0.25, 9.9, 59.9,
    'comdirect: 4,90 € plus 0,25 %, mindestens 9,90 €, höchstens 59,90 €. Consorsbank liegt mit '
    + '4,95 € plus 0,25 %, mindestens 9,95 €, höchstens 69 € dicht daneben. Bei 1000 € Order sind '
    + 'das rund 9,90 € – gegenüber 1 € beim Neobroker das Zehnfache.'],
  ['Filialbank', 0, 1, 25, 0,
    'Sparkasse, Volksbank und ähnliche: rund 1 % vom Ordervolumen, mindestens etwa 25 €. '
    + 'Bei häufigem Handel der mit Abstand teuerste Weg.'],
];
function feeFields(s) {
  const w = (S?.settings?.currency) || 'EUR';
  const z = w === 'EUR' ? '€' : w === 'USD' ? '$' : w;
  return `<div class="presets">${FEE_PRESETS.map(([n, a, b, c, d, t]) =>
      `<button type="button" class="btn ghost small" data-fee="${a}|${b}|${c}|${d}" title="${esc(t)}">${n}</button>`).join('')}</div>
    <p class="muted" id="feeHinweis" style="margin:6px 0 10px;font-size:.85em">
      <b>Stand Dezember 2026, aus öffentlichen Vergleichsportalen – als Größenordnung, nicht als
      Angebot.</b> Die Quellen widersprechen sich in Details, und jeder Anbieter staffelt nach
      Handelsplatz, Ordergröße und Aktionen. Fahr mit der Maus über eine Vorlage, dann steht dort,
      wer gemeint ist und was nicht enthalten ist. Prüf die Zahlen beim Anbieter nach, bevor du
      danach handelst.<br>
      <b>Die Gebühr fällt bei jedem Kauf <i>und</i> jedem Verkauf an</b> – eine abgeschlossene Runde
      kostet sie also zweimal.</p>
    <div class="row2">
      <label class="field"><span>Fix pro Order (${z})</span>
        <input id="fFix" type="text" inputmode="decimal" value="${inNum(s.feeFixed) || '0'}">
        <small class="muted">Fester Betrag je Ausführung, unabhängig von der Ordergröße.
          1 ${z} bei 100 ${z} Einsatz ist 1 %, bei 10 000 ${z} sind es 0,01 %.</small></label>
      <label class="field"><span>Prozentual (% vom Ordervolumen)</span>
        <input id="fPct" type="text" inputmode="decimal" value="${inNum(s.feePct) || '0'}">
        <small class="muted">Anteil am gehandelten Betrag. 0,25 bedeutet 0,25 %, also
          25 ${z} bei 10 000 ${z}.</small></label>
      <label class="field"><span>Mindestgebühr (${z})</span>
        <input id="fMin" type="text" inputmode="decimal" value="${inNum(s.feeMin) || '0'}">
        <small class="muted">Untergrenze: Kommt aus Fix plus Prozent weniger heraus, wird dieser
          Betrag berechnet. 0 heißt: keine Untergrenze.</small></label>
      <label class="field"><span>Höchstgebühr (${z})</span>
        <input id="fMax" type="text" inputmode="decimal" value="${inNum(s.feeMax) || '0'}">
        <small class="muted">Obergrenze je Order. <b>Jede Direktbank hat eine</b> – ING 69,90 €,
          comdirect 59,90 €. Ohne sie rechnet das Spiel bei großen Orders viel zu teuer.
          0 heißt: keine Obergrenze.</small></label>
    </div>
    <p class="muted" id="feeBeispiel" style="margin:10px 0 0;font-size:.85em"></p>`;
}

/* Ein gerechnetes Beispiel sagt mehr als drei Felder: Was kostet eine Runde wirklich, und wie
   viel muss der Kurs steigen, damit sie sich überhaupt lohnt? */
function feeBeispiel() {
  const ziel = $('#feeBeispiel');
  if (!ziel) return;
  const fix = parseNum($('#fFix')?.value) || 0;
  const pct = parseNum($('#fPct')?.value) || 0;
  const min = parseNum($('#fMin')?.value) || 0;
  const w = (S?.settings?.currency) || 'EUR';
  const max = parseNum($('#fMax')?.value) || 0;
  const g = b => { const x = Math.max(fix + b * pct / 100, min); return max > 0 ? Math.min(x, max) : x; };
  const zeilen = [500, 2000, 10000, 50000].map(b => {
    const hin = g(b) + g(b);                       // Kauf und Verkauf
    return `${money(b, w)}: <b>${money(hin, w)}</b> hin und zurück (${nf(2, 2).format(hin / b * 100)} %)`;
  });
  ziel.innerHTML = `<b>Was eine abgeschlossene Runde kostet</b> – Kauf und Verkauf zusammen:<br>`
    + zeilen.join(' · ')
    + `<br>So viel muss der Kurs mindestens steigen, damit du bei null herauskommst.`;
}
function bindFeePresets() {
  $$('#modal [data-fee]').forEach(b => b.onclick = () => {
    const [a, p, m, x] = b.dataset.fee.split('|');
    $('#fFix').value = a.replace('.', ','); $('#fPct').value = p.replace('.', ',');
    $('#fMin').value = m.replace('.', ','); if ($('#fMax')) $('#fMax').value = (x || '0').replace('.', ',');
    feeBeispiel();
  });
  ['#fFix', '#fPct', '#fMin', '#fMax'].forEach(id => { const el = $(id); if (el) el.oninput = feeBeispiel; });
  feeBeispiel();
}
function showNewGame(first = false) {
  const s = S?.settings || { feeFixed: 1, feePct: 0, feeMin: 0, feeMax: 0, fractional: true, afterHours: false, currency: 'EUR' };
  modal(`<h2>${first ? 'Willkommen beim Börsenspiel' : 'Neues Spiel starten'}</h2>
    ${first ? '<p>Handle echte Aktien, ETFs und Kryptos mit Live-Kursen – mit Spielgeld.</p>' : '<p class="neg">Achtung: Depot, Orders und Verlauf werden zurückgesetzt. Die Watchlist bleibt.</p>'}
    <h3>Startkapital</h3>
    <div class="presets">${[1000, 10000, 50000, 100000, 1000000].map(v => `<button type="button" class="btn ghost small" data-cap="${v}">${nf(0, 0).format(v)}</button>`).join('')}</div>
    <div class="input-row"><input id="nCap" type="text" inputmode="decimal" value="10.000" style="flex:1;padding:9px 11px;border-radius:8px;border:1px solid var(--border);background:var(--panel2)">
      <select id="nCur" style="width:100px;padding:9px;border-radius:8px;border:1px solid var(--border);background:var(--panel2)">${['EUR', 'USD', 'CHF', 'GBP'].map(c => `<option ${c === s.currency ? 'selected' : ''}>${c}</option>`).join('')}</select></div>
    <h3>Ordergebühren</h3>${feeFields(s)}
    <h3>Optionen</h3>
    <label class="check"><input type="checkbox" id="nFrac" ${s.fractional ? 'checked' : ''}> Bruchstücke erlauben (z. B. 0,25 Aktien)</label>
    <div class="btns">${first ? '' : '<button class="btn ghost" data-close>Abbrechen</button>'}<button class="btn" id="startGame">Spiel starten</button></div>`, first);
  bindFeePresets();
  $$('#modal [data-cap]').forEach(b => b.onclick = () => $('#nCap').value = nf(0, 0).format(+b.dataset.cap));
  $('#startGame').onclick = async () => {
    try {
      await api.post('/api/new', { startCapital: parseNum($('#nCap').value), currency: $('#nCur').value, feeFixed: parseNum($('#fFix').value) || 0, feePct: parseNum($('#fPct').value) || 0, feeMin: parseNum($('#fMin').value) || 0, feeMax: parseNum($('#fMax')?.value) || 0, fractional: $('#nFrac').checked, afterHours: S?.settings?.afterHours || false });
      closeModal(); seenTx = null; T.quote = null; await refresh();
      toast('Spiel gestartet', `Startkapital ${money(S.cash)}`, 'ok');
      if (T.symbol && view === 'trade') openSymbol(T.symbol);
    } catch (e) { toast('Fehler', e.message, 'err'); }
  };
}
$('#btnSettings').onclick = () => {
  if (!S?.initialized) return;
  const s = S.settings;
  modal(`<h2>Einstellungen</h2>
    <h3>Ordergebühren</h3>${feeFields(s)}
    <h3>Handel</h3>
    <label class="check"><input type="checkbox" id="sFrac" ${s.fractional ? 'checked' : ''}> Bruchstücke erlauben</label><br>
    <label class="check"><input type="checkbox" id="sAfter" ${s.afterHours ? 'checked' : ''}> Handel außerhalb der Börsenzeiten erlauben (zum letzten Kurs – unrealistisch, aber praktisch abends)</label>
    <h3>Rangliste &amp; Gruppen</h3>
    <label class="field"><span>Spielername (leer = dein Benutzername)</span><input id="sName" type="text" maxlength="30" value="${esc(s.playerName || '')}" placeholder="${esc(S.playerName || '')}"></label>
    <label class="check"><input type="checkbox" id="sRank" ${s.ranking ? 'checked' : ''}> In der öffentlichen Rangliste erscheinen (Spielername und Rendite)</label>
    <p style="font-size:12px">In Gruppen sehen nur die Mitglieder deinen Spielernamen, deine Rendite und deinen Gewinn.</p>
        <h3>Ein- / Auszahlung</h3>
    <div class="input-row"><input id="cashAmt" type="text" inputmode="decimal" placeholder="Betrag in ${cs(base())}" style="flex:1;padding:9px 11px;border-radius:8px;border:1px solid var(--border);background:var(--panel2)">
      <button class="btn ghost" id="depBtn">Einzahlen</button><button class="btn ghost" id="wdBtn">Auszahlen</button></div>
    <p style="font-size:12px">Einzahlungen erhöhen dein Budget und zählen nicht als Gewinn.</p>
    <div class="btns" style="justify-content:space-between"><button class="btn danger" id="resetBtn">Neues Spiel …</button>
      <span><button class="btn ghost" data-close>Schließen</button> <button class="btn" id="saveSet">Speichern</button></span></div>`);
  bindFeePresets();
  $('#saveSet').onclick = async () => {
    try {
      await api.post('/api/settings', { feeFixed: parseNum($('#fFix').value) || 0, feePct: parseNum($('#fPct').value) || 0, feeMin: parseNum($('#fMin').value) || 0, feeMax: parseNum($('#fMax')?.value) || 0, fractional: $('#sFrac').checked, afterHours: $('#sAfter').checked, playerName: $('#sName').value, ranking: $('#sRank').checked });
      closeModal(); toast('Einstellungen gespeichert', '', 'ok'); refresh();
    } catch (e) { toast('Fehler', e.message, 'err'); }
  };
  const cash = async sign => {
    const a = parseNum($('#cashAmt').value);
    if (!(a > 0)) { toast('Bitte Betrag eingeben', '', 'err'); return; }
    try { await api.post('/api/cash', { amount: sign * a }); toast(sign > 0 ? 'Eingezahlt' : 'Ausgezahlt', money(a), 'ok'); $('#cashAmt').value = ''; refresh(); } catch (e) { toast('Fehler', e.message, 'err'); }
  };
  $('#depBtn').onclick = () => cash(1);
  $('#wdBtn').onclick = () => cash(-1);
  $('#resetBtn').onclick = () => showNewGame(false);
};

/* ───────── Start & Aktualisierung ───────── */
setView(view);
setSide('buy');
refresh().then(() => { if (view === 'trade' && T.symbol) openSymbol(T.symbol); });
// Der Rahmen des Tiefentrainings holt den Stand nur, solange er zu sehen ist.
setInterval(() => { if (!document.hidden && !(TIEF && !window.frameElement?.offsetParent)) refresh(); }, 10000);
setInterval(async () => {
  if (document.hidden || view !== 'trade' || !T.symbol || !T.quote) return;
  try {
    const q = await api.get('/api/quote?s=' + encodeURIComponent(T.symbol));
    if (q.symbol === T.symbol) { T.quote = q; renderInst(); drawPriceChart(); updateTicket(); }
  } catch { }
}, 10000);
setInterval(() => { if (!document.hidden && view === 'trade' && T.range === '1d') loadChart(); }, 60000);
window.addEventListener('resize', () => { if (view === 'overview' && S) renderOverview(); if (view === 'trade') drawPriceChart(); });
