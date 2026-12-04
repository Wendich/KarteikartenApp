'use strict';
/* Börsenspiel – Reiter Krypto, Stufe 1–3 (Indizes zum Aufklappen) und Tops & Flops.
   Nutzt aus app.js: $, $$, esc, api, nf, pct, cls, openSymbol.
   Daten: indizes.json (Mitglieder, erzeugt mit deploy/boerse/indizes_erzeugen.py)
   und /boerse/api/markt | /tops | /krypto (Services/Boerse/BoersenMarkt.cs). */

const M = { indizes: null, kurse: {}, info: null, offen: new Set(JSON.parse(localStorage.getItem('boerse-offen') || '[]')),
            sort: {}, filter: {}, krypto: null, tops: null, gebaut: new Set() };
const MARKT_VIEWS = ['krypto', 'stufe1', 'stufe2', 'stufe3', 'tops'];

// Währung aus der Börsen-Endung des Yahoo-Symbols
const ENDUNG = { DE: '€', F: '€', PA: '€', AS: '€', MI: '€', MC: '€', BR: '€', HE: '€', IR: '€', LS: '€', VI: '€', AT: '€',
  L: 'p', SW: 'CHF', ST: 'SEK', CO: 'DKK', OL: 'NOK', WA: 'PLN', T: '¥', HK: 'HK$', KS: '₩', KQ: '₩', NS: '₹', TO: 'C$', AX: 'A$', SA: 'R$' };
function waehrung(sym) {
  if (sym.startsWith('^') || sym === 'FTSEMIB.MI') return 'Pkt.';
  if (sym.endsWith('-EUR')) return '€';
  const i = sym.lastIndexOf('.');
  return i < 0 ? '$' : (ENDUNG[sym.slice(i + 1)] || '');
}
const kurs = (v, sym) => v == null ? '–' : nf(2, Math.abs(v) < 1 ? 4 : 2).format(v) + '\u00a0' + waehrung(sym);
const pz = v => `<span class="${cls(v)}">${pct(v)}</span>`;
function standText(ts) {
  if (!ts) return '';
  return 'Stand ' + new Date(ts * 1000).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' }) + ' Uhr';
}
function ladeText(d) {
  if (d.laeuft) return `Kurse werden geladen … ${d.geladen} von ${d.gesamt}`;
  if (!d.stand) return 'Kurse werden gleich geladen (beim ersten Mal ein paar Minuten) …';
  return standText(d.stand) + ' · alle 15 Minuten neu';
}

/* ───────── Laden ───────── */
async function indizesLaden() {
  if (!M.indizes) M.indizes = (await (await fetch('indizes.json', { cache: 'no-cache' })).json()).indizes;
  return M.indizes;
}
async function marktLaden() {
  const d = await api.get('/api/markt' + (M.info?.stand ? '?stand=' + M.info.stand : ''));
  if (d.kurse) M.kurse = d.kurse;   // null = unverändert seit dem letzten Abruf
  M.info = d;
}
// Kurs von früher: grün, wenn der aktuelle Kurs darüber liegt (seitdem gestiegen), sonst rot; Prozent im Tooltip
function frueher(alt, jetzt, sym) {
  if (alt == null) return '<td class="r muted">–</td>';
  const p = jetzt != null && alt > 0 ? (jetzt / alt - 1) * 100 : null;
  return `<td class="r ${cls(p)}" title="${p == null ? '' : 'Seitdem ' + pct(p)}">${kurs(alt, sym)}</td>`;
}
const schnittTd = (v, sym) => `<td class="r muted" title="Durchschnitt der Schlusskurse der letzten 30 Tage">${kurs(v, sym)}</td>`;

/* ───────── Stufe 1–3 ───────── */
function stufeBauen(stufe) {
  const box = $(`.indizes[data-stufe="${stufe}"]`);
  box.innerHTML = M.indizes.filter(i => i.stufe === stufe).map(i => `
    <details data-id="${i.id}" ${M.offen.has(i.id) ? 'open' : ''}>
      <summary><span class="n">${esc(i.name)}</span><span class="muted">${i.werte.length} Werte</span><span class="stand" data-stand></span></summary>
      <div class="inhalt">
        ${i.hinweis ? `<p class="hinweis muted">${esc(i.hinweis)}</p>` : ''}
        <input class="markt-filter" type="search" placeholder="In ${esc(i.name)} filtern – Name oder Kürzel" autocomplete="off">
        <div class="table-wrap"><table class="tbl eng"></table></div>
      </div>
    </details>`).join('');
  $$('details', box).forEach(d => {
    const id = d.dataset.id;
    d.addEventListener('toggle', () => {
      d.open ? M.offen.add(id) : M.offen.delete(id);
      localStorage.setItem('boerse-offen', JSON.stringify([...M.offen]));
      if (d.open) indexTabelle(d);
    });
    $('.markt-filter', d).addEventListener('input', e => { M.filter[id] = e.target.value.trim().toLowerCase(); indexTabelle(d); });
  });
}
function stufeZeigen(stufe) {
  const box = $(`.indizes[data-stufe="${stufe}"]`);
  $(`#v-stufe${stufe} [data-info]`).textContent = M.info ? ladeText(M.info) + ' · Klick auf einen Wert öffnet ihn zum Handeln' : 'Lade Kurse …';
  $$('details', box).forEach(d => {
    const i = M.indizes.find(x => x.id === d.dataset.id);
    const k = M.kurse[i.symbol];
    $('[data-stand]', d).innerHTML = k ? `${kurs(k[0], i.symbol)} &nbsp; ${pz(k[1])} <small class="muted">heute</small> &nbsp; ${pz(k[2])} <small class="muted">3 Tage</small>` : '';
    if (d.open) indexTabelle(d);
  });
}
const SPALTEN = [['name', 'Name'], ['schnitt', 'Ø Monat', 'r'], ['preis', 'Kurs', 'r'], ['tag', 'Heute', 'r'], ['drei', '3 Tage', 'r'],
  ['m3', 'vor 3 M.', 'r'], ['m6', 'vor 6 M.', 'r'], ['m9', 'vor 9 M.', 'r']];
function indexTabelle(d) {
  const id = d.dataset.id;
  const i = M.indizes.find(x => x.id === id);
  const s = M.sort[id] || { k: 'name', auf: true };
  const f = M.filter[id] || '';
  let zeilen = i.werte.map(([sym, name]) => { const k = M.kurse[sym] || [];
    return { sym, name, preis: k[0], tag: k[1], drei: k[2], schnitt: k[3], m3: k[4], m6: k[5], m9: k[6] }; });
  if (f) zeilen = zeilen.filter(z => z.name.toLowerCase().includes(f) || z.sym.toLowerCase().includes(f));
  zeilen.sort((a, b) => {
    if (s.k === 'name') return (s.auf ? 1 : -1) * a.name.localeCompare(b.name, 'de');
    const x = a[s.k], y = b[s.k];
    if (x == null) return 1; if (y == null) return -1;
    return s.auf ? x - y : y - x;
  });
  const tbl = $('table', d);
  tbl.innerHTML = `<tr>${SPALTEN.map(([k, t, r]) => `<th class="sort ${r || ''} ${k === 'name' ? 'nm' : ''} ${s.k === k ? 'on' + (s.auf ? ' auf' : '') : ''}" data-k="${k}">${t}</th>`).join('')}</tr>`
    + (zeilen.length ? zeilen.map(z => `<tr class="click" data-s="${esc(z.sym)}">
        <td class="name">${esc(z.name)}<div class="sub">${esc(z.sym)}</div></td>
        ${schnittTd(z.schnitt, z.sym)}<td class="r"><b>${kurs(z.preis, z.sym)}</b></td><td class="r">${pz(z.tag)}</td><td class="r">${pz(z.drei)}</td>
        ${frueher(z.m3, z.preis, z.sym)}${frueher(z.m6, z.preis, z.sym)}${frueher(z.m9, z.preis, z.sym)}</tr>`).join('')
      : '<tr class="empty-row"><td colspan="8">Nichts gefunden</td></tr>');
  $$('th.sort', tbl).forEach(th => th.onclick = () => {
    const k = th.dataset.k;
    M.sort[id] = { k, auf: s.k === k ? !s.auf : k === 'name' };
    indexTabelle(d);
  });
  $$('tr[data-s]', tbl).forEach(tr => tr.onclick = () => openSymbol(tr.dataset.s));
}

/* ───────── Krypto ───────── */
function mrd(v) {
  if (v == null) return '–';
  return v >= 1e12 ? nf(2, 2).format(v / 1e12) + ' Bio. €' : v >= 1e9 ? nf(1, 1).format(v / 1e9) + ' Mrd. €' : nf(0, 0).format(v / 1e6) + ' Mio. €';
}
function kryptoZeigen() {
  const d = M.krypto;
  if (!d) { $('#kryptoTable').innerHTML = '<tr class="empty-row"><td>Lade …</td></tr>'; return; }
  $('#kryptoInfo').textContent = standText(d.stand) + ' · Quelle: CoinGecko';
  const f = ($('#kryptoFilter').value || '').trim().toLowerCase();
  const coins = d.coins.filter(c => !f || c.name.toLowerCase().includes(f) || c.kuerzel.toLowerCase().includes(f));
  $('#kryptoTable').innerHTML = '<tr><th class="r">#</th><th class="nm">Name</th><th class="r">Ø Monat</th><th class="r">Kurs</th><th class="r">24 Std.</th><th class="r">3 Tage</th>'
    + '<th class="r">vor 3 M.</th><th class="r">vor 6 M.</th><th class="r">vor 9 M.</th><th class="r">Marktwert</th></tr>'
    + (coins.length ? coins.map(c => `<tr class="${c.handelbar ? 'click' : 'aus'}" data-s="${esc(c.symbol)}" ${c.handelbar ? '' : 'title="Beim Kursdienst nicht handelbar"'}>
        <td class="r muted">${c.rang ?? ''}</td>
        <td class="name">${esc(c.name)}<div class="sub">${esc(c.kuerzel)}</div></td>
        ${schnittTd(c.schnitt, c.symbol)}
        <td class="r"><b>${c.preis == null ? '–' : nf(2, c.preis < 1 ? 6 : 2).format(c.preis) + '\u00a0€'}</b></td>
        <td class="r">${pz(c.tag)}</td><td class="r">${pz(c.drei)}</td>
        ${frueher(c.m3, c.preis, c.symbol)}${frueher(c.m6, c.preis, c.symbol)}${frueher(c.m9, c.preis, c.symbol)}
        <td class="r">${mrd(c.marktwert)}</td></tr>`).join('')
      : '<tr class="empty-row"><td colspan="10">Nichts gefunden</td></tr>');
  $$('#kryptoTable tr.click').forEach(tr => tr.onclick = () => openSymbol(tr.dataset.s));
}
$('#kryptoFilter').addEventListener('input', kryptoZeigen);

/* ───────── Tops & Flops (Sanduhr) ───────── */
function topsZeigen() {
  const d = M.tops, box = $('#sanduhr');
  if (!d) { box.innerHTML = '<div class="muted">Lade …</div>'; return; }
  $('#topsInfo').textContent = `${ladeText(d)} · ${d.anzahl} Aktien aus allen Indizes`;
  if (!d.tops.length && !d.flops.length) { box.innerHTML = '<div class="muted">Noch keine Kurse – sie werden gerade geladen.</div>'; return; }
  const n = 25, breite = r => 100 - (r - 1) * (48 / (n - 1));   // Platz 1 = 100 %, Platz 25 = 52 %
  const zeile = (z, r, art) => `<div class="zeile ${art}" data-s="${esc(z.symbol)}" style="width:${breite(r)}%" title="${esc(z.name)} · ${esc(z.index)}">
      <span class="rang">${r}.</span><span class="nm">${esc(z.name)}<small>${esc(z.index)}</small></span>
      <span class="px">${kurs(z.preis, z.symbol)}</span><span class="p ${cls(z.drei)}">${pct(z.drei)}</span></div>`;
  box.innerHTML = d.tops.map((z, i) => zeile(z, i + 1, 'top')).join('')
    + '<div class="hals">▲ Gewinner · 3 Handelstage · Verlierer ▼</div>'
    + d.flops.map((z, i) => ({ z, r: i + 1 })).reverse().map(({ z, r }) => zeile(z, r, 'flop')).join('');
  $$('.zeile', box).forEach(el => el.onclick = () => openSymbol(el.dataset.s));
}

/* ───────── Steuerung ───────── */
async function marktAktualisieren(v) {
  try {
    if (v === 'krypto') { M.krypto = await api.get('/api/krypto'); kryptoZeigen(); }
    else if (v === 'tops') { M.tops = await api.get('/api/tops'); topsZeigen(); }
    else {
      const stufe = +v.slice(-1);
      await indizesLaden();
      if (!M.gebaut.has(stufe)) { stufeBauen(stufe); M.gebaut.add(stufe); }
      stufeZeigen(stufe);
      await marktLaden();
      stufeZeigen(stufe);
    }
  } catch (e) { toast('Marktübersicht', e.message, 'err'); }
}
window.marktAnzeigen = v => { if (MARKT_VIEWS.includes(v)) marktAktualisieren(v); };
// Solange einer der Reiter offen ist: alle 30 s neu (beim ersten Laden zeigt das den Fortschritt)
setInterval(() => { if (!document.hidden && MARKT_VIEWS.includes(view)) marktAktualisieren(view); }, 30000);
window.marktAnzeigen(view);
