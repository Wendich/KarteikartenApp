'use strict';
/* Börsenspiel – Reiter „Massentest“ (Services/Boerse/BoersenMassentest.cs): eine Aktie, mehrere oder ein ganzer Index. Jede bekommt ein Kauf- und ein
   Tiefentraining, danach verbessert der Server Durchlauf für Durchlauf ihre beste Einstellung und prüft sie jedes Mal auf den letzten Tagen.
   Diese Tage sieht das Verbessern nie. Gerechnet wird auf dem Server, die Seite darf zu sein.
   Jeder Lauf steht zusätzlich im Verlauf von „Auf Zeitspanne prüfen“ (laufVerlauf.nachtragen). */
(() => {
  const ziel = () => $('#v-massentest');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const dauer = s => { s = Math.max(0, Math.round(s)); return s < 90 ? `${s} s` : s < 5400 ? `${Math.round(s / 60)} min` : `${Math.floor(s / 3600)} h ${Math.floor(s / 60) % 60} min`; };
  const TAKTE = [['2h', '2 Stunden'], ['4h', '4 Stunden'], ['12h', '12 Stunden'], ['1d', '1 Tag'], ['2d', '2 Tage']];
  const TAGE = [['30', 'Letzte 30 Tage'], ['91', 'Letzte 3 Monate'], ['182', 'Letzte 6 Monate'], ['365', 'Letztes Jahr'], ['730', 'Letzte 2 Jahre']];
  const tageName = t => TAGE.find(x => +x[0] === +t)?.[1] || `Letzte ${t} Tage`;
  const LEISTUNG = [['40', 'Voll: 40 Rechnungen zugleich'], ['20', 'Halb: 20'], ['8', 'Wenig: 8']], KI = [['1', 'Rechnen nach jedem 2. Durchlauf mit'], ['0', 'Ohne KI']];
  const ZEIT = [['0', 'Bis alle Durchläufe fertig sind'], ['1', 'Höchstens 1 Stunde'], ['3', 'Höchstens 3 Stunden'], ['8', 'Höchstens 8 Stunden'], ['24', 'Höchstens 1 Tag'], ['72', 'Höchstens 3 Tage']];
  const EIGENE = 'auswahl', GEZEIGT = 200;
  const wahl = { liste: EIGENE, werte: [], takt: '2h', tage: '30', runden: '5', instanzen: '40', ki: '1', stunden: '0' };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-massentest') || '{}')); } catch { /* Vorgaben */ }
  if (!LEISTUNG.some(x => x[0] === wahl.instanzen) || !wahl.v2) Object.assign(wahl, { instanzen: '40', v2: 1 });   // „Voll“ war bis zum Abend des 27.12.2026 20
  if (!Array.isArray(wahl.werte)) wahl.werte = [];
  const merken = () => { try { localStorage.setItem('bh-massentest', JSON.stringify(wahl)); } catch { /* voll */ } };
  let st = null, indizes = [], offen = false, holt = false, uhr = null, gezeigt = 0, filter = 'alle', art = 'alle', suche = '', alle = false, neuAuf = false, suchNr = 0, suchUhr = null, neuWerte = null;
  window.eigeneIndizes.beiAenderung(() => { indizes = []; if (offen) holen(); });

  /* ───────── Das Echo beim Einschalten ───────── */
  /// Ringe laufen vom Knopf über den ganzen Schirm, jeder schwächer als der davor, und das Wort hallt nach. Hängt am body, das Neuzeichnen stört ihn also nicht.
  function echo(knopf, wort) {
    const r = knopf.getBoundingClientRect(), e = document.createElement('div');
    if (window.matchMedia('(prefers-reduced-motion: reduce)').matches) return;
    e.className = 'mt-echo'; e.setAttribute('aria-hidden', 'true');
    e.style.setProperty('--x', `${r.left + r.width / 2}px`); e.style.setProperty('--y', `${r.top + r.height / 2}px`);
    e.innerHTML = `<b class="mt-blitz"></b>${Array.from({ length: 7 }, (_, i) => `<i style="--i:${i}"></i>`).join('')}${Array.from({ length: 5 }, (_, i) => `<span style="--i:${i}">${esc(wort)}</span>`).join('')}`;
    document.body.append(e);
    setTimeout(() => e.remove(), 4200);
  }

  /* ───────── Auswahl ───────── */
  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-mt="${id}">${werte.map(([w, t]) => `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;
  /// Eigene Indizes zuerst: Unter allen Aktien- und Krypto-Listen fand sie niemand.
  function listenFeld() {
    const o = ([w, t]) => `<option value="${esc(w)}"${wahl.liste === w ? ' selected' : ''}>${esc(t)}</option>`, zeile = i => o([i.id, `${i.name} – ${i.anzahl}`]);
    const gruppe = (titel, z) => (z.length ? `<optgroup label="${titel}">${z.map(zeile).join('')}</optgroup>` : '');
    return `<label class="field"><span>Was testen</span><select data-mt="liste">${o([EIGENE, 'Einzelne Aktien, unten suchen'])}${gruppe('Deine Indizes', indizes.filter(i => i.stufe === 5))}${gruppe('Aktien', indizes.filter(i => i.stufe < 4))}${gruppe('Krypto', indizes.filter(i => i.stufe === 4))}</select></label>`;
  }
  const tageErlaubt = () => TAGE.filter(x => !wahl.takt.endsWith('h') || +x[0] <= 182);
  const zahlAktien = () => (wahl.liste === EIGENE ? wahl.werte.length : indizes.find(i => i.id === wahl.liste)?.anzahl || 0);
  function formular() {
    const n = zahlAktien();
    return `<div class="ma-felder">
        ${listenFeld()}
        <label class="field" style="position:relative"><span>Aktie dazunehmen</span><input id="mtSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="mtTreffer" class="li-treffer"></div></label>
        ${feld('tage', 'Auf welcher Zeitspanne prüfen', tageErlaubt())}
        ${feld('takt', 'Takt', TAKTE)}
        ${feld('runden', 'Wie oft verbessern', [['1', '1 Durchlauf'], ['3', '3 Durchläufe'], ['5', '5 Durchläufe'], ['10', '10 Durchläufe'], ['25', '25 Durchläufe'], ['100', '100 Durchläufe']])}
        ${feld('stunden', 'Wie lange rechnen', ZEIT)}
        ${feld('instanzen', 'Leistung', LEISTUNG)}
        ${feld('ki', 'KI-Schätzungen', KI)}</div>
      ${wahl.liste === EIGENE ? `<div class="mt-werte">${wahl.werte.map(([s, name]) => `<span class="mt-wert">${esc(name || s)} <button type="button" data-mt-weg="${esc(s)}" aria-label="${esc(name || s)} entfernen">×</button></span>`).join('') || '<span class="muted">Noch keine Aktie gewählt. Suche oben eine oder nimm links einen Index.</span>'}</div>` : ''}
      <div class="btns" style="justify-content:center">${window.eigeneIndizes.knopf()}</div>
      <p class="muted mt-text">${n ? `${nf(0).format(n)} ${n === 1 ? 'Aktie' : 'Aktien'}: ` : ''}Erst Kauf- und Tiefentraining, dann wird jede Aktie weiter verbessert. Nach jedem Durchlauf folgt eine Prüfung auf „${esc(tageName(wahl.tage))}“.
        Diese Tage kennt das Verbessern nicht. Läuft Live oder ein Marathon, teilen sie sich die Leistung zu gleichen Teilen.${+wahl.tage <= 30 ? ' <b>30 Tage sind kurz</b>, da entscheidet oft der Zufall.' : ''}${n > 100 ? ' Bei so vielen Aktien dauert schon der erste Durchlauf lange.' : ''}</p>`;
  }
  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr;
    if (q.trim().length < 2) { $('#mtTreffer').innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      let html;
      try {
        const r = await api.get('/api/search?q=' + encodeURIComponent(q.trim()));
        html = (Array.isArray(r) ? r : r.items || r.results || []).slice(0, 8).map(x => `<button type="button" data-mt-dazu="${esc(x.symbol)}" data-n="${esc(x.name || x.symbol)}">${esc(x.name || x.symbol)} <small class="muted">${esc(x.symbol)}</small></button>`).join('') || '<small class="muted">Nichts gefunden</small>';
      } catch (e) { html = `<small class="neg">${esc(e.message)}</small>`; }
      if (nr === suchNr && $('#mtTreffer')) $('#mtTreffer').innerHTML = html;
    }, 250);
  }

  /* ───────── Kopf ───────── */
  /// In der Pause änderbar. Takt und Zeitspanne nicht: Sonst stünden Zahlen von verschiedenen Tagen in einer Liste.
  function pausenFelder(l) {
    if (neuWerte?.beginn !== l.beginn) neuWerte = { beginn: l.beginn, runden: String(l.fertig ? Math.min(200, l.runden + 5) : l.runden), instanzen: String(l.instanzen), stunden: String(l.stunden || 0), ki: l.mitKi ? '1' : '0' };
    const f = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-mt-neu="${id}">${werte.map(([w, t]) => `<option value="${w}"${neuWerte[id] === w ? ' selected' : ''}>${t}</option>`).join('')}</select></label>`;
    const runden = [...new Set([+neuWerte.runden, l.runden, l.runden + 5, 3, 5, 10, 25, 50, 100, 200])].filter(x => x <= 200 && (l.fertig ? x > l.runden : x >= Math.max(1, l.durchlauf))).sort((a, b) => a - b);
    const leistung = LEISTUNG.some(x => x[0] === neuWerte.instanzen) ? LEISTUNG : [[neuWerte.instanzen, `${neuWerte.instanzen} Rechnungen zugleich`], ...LEISTUNG];
    return `<div class="ma-felder">${f('runden', 'Durchläufe insgesamt', runden.map(x => [String(x), `${x} ${x === 1 ? 'Durchlauf' : 'Durchläufe'}`]))}${f('stunden', 'Wie lange rechnen', ZEIT)}${f('instanzen', 'Leistung', leistung)}${f('ki', 'KI-Schätzungen', KI)}</div>
      <p class="muted mt-text">Das kannst du jetzt ändern, es gilt ab „Weiter“. Für einen anderen Takt, eine andere Zeitspanne oder andere Aktien nimm „Neuer Massentest“, deine Auswahl steht dort schon drin.</p>`;
  }
  function kopf() {
    const l = st.lauf, an = l?.aktiv;
    if (!l || neuAuf) return `<div class="ma-ring" style="--p:0"><button type="button" class="ma-los mt-los" id="mtStart"${st.fremd || st.laeuft ? ' disabled' : ''}>START</button></div>
      ${st.fremd ? '<p class="muted mt-text">Gerade läuft der Massentest eines anderen Spielers.</p>' : ''}${st.laeuft ? '<p class="muted mt-text">Es läuft schon ein Massentest. Halte ihn an, bevor du einen neuen startest.</p>' : ''}${formular()}
      ${l ? '<div class="btns" style="justify-content:center"><button type="button" class="btn ghost small" id="mtZurueck">Zurück zum Ergebnis</button></div>' : ''}`;
    const vorbei = an ? st.jetzt - l.beginn : 0, rest = an && l.prozent > 3 ? vorbei * (100 - l.prozent) / l.prozent : 0;
    return `<div class="ma-ring${an ? ' an mt-puls' : ''}" style="--p:${l.prozent}"><div class="ma-mitte"><span class="muted">${an ? l.durchlauf === 0 ? 'Erstes Training' : `Durchlauf ${l.durchlauf} von ${l.runden}` : l.fertig ? 'Fertig' : l.schluss && l.ende >= l.schluss ? 'Zeit abgelaufen' : 'Angehalten'}</span><b>${nf(0).format(l.prozent)} %</b>
        ${rest ? `<span>noch etwa ${dauer(rest)}</span>` : ''}</div></div>
      <p class="muted mt-text"><b>${esc(l.titel)}</b> · Takt ${esc(l.taktName)} · geprüft: ${esc(tageName(l.tage).toLowerCase())} · ${l.jeRunde} Versuche je Aktie und Durchlauf</p>
      ${an && l.schluss ? `<p class="muted mt-text">Hört spätestens um ${new Date(l.schluss * 1000).toLocaleString('de-DE', { weekday: 'short', hour: '2-digit', minute: '2-digit' })} Uhr auf.</p>` : ''}
      ${an && st.warten > 0 ? '<p class="muted mt-text">Der Kursdienst bremst, es geht gleich weiter.</p>' : ''}
      ${an && st.laufend?.length ? `<div class="ma-laufend">${st.laufend.map(x => `<div>${kursLink(x.symbol, x.name)}<span class="muted">${esc(x.was)}</span><div class="ma-balken"><i style="width:${Math.max(2, x.stand?.prozent || 0)}%"></i></div></div>`).join('')}</div>` : ''}
      ${an ? '' : pausenFelder(l)}
      <div class="btns" style="justify-content:center">${an ? '<button type="button" class="btn" id="mtHalt">Anhalten</button>'
        : `<button type="button" class="btn primary" id="mtWeiter"${st.laeuft || st.fremd ? ' disabled' : ''}>${l.fertig ? 'Weiter verbessern' : 'Weiter'}</button><button type="button" class="btn" id="mtNeu">Neuer Massentest</button>`}
        ${an ? '' : '<button type="button" class="btn ghost" id="mtLoeschen">Löschen</button>'}</div>
      ${an ? '<p class="muted mt-text"><small>Läuft auf dem Server weiter, auch wenn du die Seite schließt.</small></p>' : ''}`;
  }

  /* ───────── Die Liste ───────── */
  const geprueft = w => Number.isFinite(w.ertrag) && Number.isFinite(w.halten), diff = w => w.ertrag - w.halten;
  /// Der Weg der Differenz über die Durchläufe als kleine Linie, die gestrichelte ist „wie Halten“
  function weg(w) {
    const z = w.weg.filter(Number.isFinite);
    if (z.length < 2) return '<span class="muted">–</span>';
    const oben = Math.max(0, ...z), unten = Math.min(0, ...z), h = Math.max(0.1, oben - unten), y = v => 2 + 20 * (oben - v) / h;
    return `<svg class="mt-weg" viewBox="0 0 70 24" role="img" aria-label="Von ${proz(z[0])} auf ${proz(z.at(-1))}"><title>${z.map(proz).join(' → ')}</title><line x1="0" x2="70" y1="${y(0)}" y2="${y(0)}"/><polyline points="${z.map((v, i) => `${(2 + 66 * i / (z.length - 1)).toFixed(1)},${y(v).toFixed(1)}`).join(' ')}"/></svg>`;
  }
  const papier = w => ({ s: w.symbol, n: w.name || w.symbol, f: { weg: '/api/massentest/alsfonds', d: { beginn: st.lauf.beginn, symbol: w.symbol } } });
  const kiName = a => { const [w, b] = String(a).split('-'); return [w === '1' ? 'KI im Kursbild' : '', { klein: 'bei Unruhe kleiner kaufen', kein: 'bei Unruhe nicht kaufen', raus: 'bei Unruhe aussteigen' }[b] || ''].filter(Boolean).join(', '); };
  /// Verglichen wird nur, wo beides geprüft ist, sonst träten verschiedene Aktien gegeneinander an.
  function kiSatz(fertig) {
    const z = fertig.filter(w => w.ki), m = f => z.reduce((a, w) => a + f(w), 0) / z.length;
    if (!z.length) return '';
    const mit = m(w => diff(w.ki)), ohne = m(diff);
    return `<p>Mit KI-Schätzungen (${nf(0).format(z.length)} ${z.length === 1 ? 'Aktie' : 'Aktien'}): Differenz <b class="${klasse(mit)}">${proz(mit)}</b>, ohne KI bei denselben ${proz(ohne)}. ${mit > ohne + 0.5 ? 'Die KI lag hier vorn.' : mit < ohne - 0.5 ? 'Die KI lag hier hinten.' : 'Kein nennenswerter Unterschied.'}</p>`;
  }
  function liste() {
    const l = st.lauf;
    if (!l || neuAuf) return '';
    const fertig = l.werte.filter(geprueft).sort((a, b) => diff(b) - diff(a)), ohne = l.werte.filter(w => !geprueft(w) && w.fehler);
    const passt = w => (filter === 'alle' || (filter === 'positiv' ? diff(w) > 0 : diff(w) <= 0)) && (art === 'alle' || w.tief === (art === 'tief')) && (!suche || `${w.name} ${w.symbol}`.toLowerCase().includes(suche.toLowerCase()));
    const z = fertig.map((w, i) => ({ w, rang: i + 1 })).filter(x => passt(x.w)), zeigen = alle ? z : z.slice(0, GEZEIGT);
    const mittel = f => fertig.reduce((a, w) => a + f(w), 0) / Math.max(1, fertig.length), gut = fertig.filter(w => diff(w) > 0).length;
    if (!fertig.length) return `<p class="muted">${l.aktiv ? 'Noch keine Prüfung fertig. Eine Aktie erscheint hier, sobald Kauf- und Tiefentraining durch sind.' : 'Keine Aktie wurde geprüft.'}</p>${ohne.length ? fehlerText(ohne) : ''}`;
    return `<p>Im Schnitt über alle ${nf(0).format(fertig.length)} Aktien: <b class="${klasse(mittel(w => w.ertrag))}">${proz(mittel(w => w.ertrag))}</b>, nur halten ${proz(mittel(w => w.halten))}, Differenz <b class="${klasse(mittel(diff))}">${proz(mittel(diff))}</b>. Besser als Halten: ${gut} von ${fertig.length}.</p>${kiSatz(fertig)}
      <div class="btns links" style="margin-bottom:8px">${window.papierWahl.oberste('massentest', 'Massentest', z.map(x => papier(x.w)), true)}</div>${window.papierWahl.leiste('massentest', 'Massentest', true)}
      <div class="table-wrap"><table class="tbl"><tr><th class="r">Platz</th><th>Wertpapier</th><th class="r">Wertsteigerung</th><th class="r">Nur halten</th><th class="r" aria-sort="descending">Differenz ↓</th>${l.mitKi ? '<th class="r">Mit KI</th>' : ''}<th class="r">Handel</th><th>Je Durchlauf</th><th></th></tr>
        ${zeigen.map(({ w, rang }) => `<tr${rang <= 3 && diff(w) > 0 ? ' class="mt-vorn"' : ''}><td class="r"><b>${rang}</b></td><td>${window.papierWahl.kasten('massentest', papier(w))}${kursLink(w.symbol, w.name)}<br><span class="muted">${esc(w.symbol)} · ${w.tief ? 'Tief' : 'Kauf'}${w.verbessert ? ` · ${w.verbessert}× verbessert` : ''}</span></td>
          <td class="r ${klasse(w.ertrag)}"><b>${proz(w.ertrag)}</b></td><td class="r ${klasse(w.halten)}">${proz(w.halten)}</td><td class="r ${klasse(diff(w))}"><b>${proz(diff(w))}</b></td>${l.mitKi ? `<td class="r ${w.ki ? klasse(diff(w.ki)) : 'muted'}"${w.kiFehler ? ` title="${esc(w.kiFehler)}"` : w.ki ? ` title="${esc(kiName(w.ki.art))}"` : ''}>${w.ki ? proz(diff(w.ki)) : w.kiFehler ? 'unbekannt' : '–'}</td>` : ''}<td class="r">${w.handel ? nf(0).format(w.handel) : 'keiner'}</td><td>${weg(w)}</td>
          <td class="r"><button type="button" class="btn ghost small" data-mt-bild="${esc(w.symbol)}" data-n="${esc(w.name)}">Diagramm</button></td></tr>`).join('')}</table></div>
      ${z.length ? '' : '<p class="muted">Keine Aktie passt zu diesem Filter.</p>'}${z.length > zeigen.length ? `<div class="btns links" style="margin-top:8px"><button type="button" class="btn ghost small" data-mt-alle>Alle ${nf(0).format(z.length)} zeigen</button></div>` : ''}
      ${ohne.length ? fehlerText(ohne) : ''}
      <small class="hint">Differenz = Wertsteigerung minus nur halten, in Prozentpunkten.${l.mitKi ? ' „Mit KI“ ist dieselbe Differenz mit den Schätzungen der Aktien- oder Krypto-KI. Sortiert und als Fonds angelegt wird immer ohne KI, denn Fonds kennen die Schätzungen nicht.' : ''} Gezählt werden nur die Prüftage. Wer ganz oben steht, hatte trotzdem oft auch Glück: Aussagekräftiger ist der Schnitt über alle Aktien.</small>`;
  }
  const fehlerText = z => `<details class="muted" style="margin-top:10px"><summary>${z.length} ${z.length === 1 ? 'Aktie' : 'Aktien'} ohne Ergebnis</summary>${z.slice(0, 50).map(w => `<div>${esc(w.name)}: ${esc(w.fehler)}</div>`).join('')}</details>`;
  function listenKopf() {
    const l = st.lauf;
    if (!l || neuAuf) return '';
    const k = (was, wert, id, t) => `<button type="button" class="btn ghost small${wert === id ? ' gewaehlt' : ''}" data-mt-f="${was}|${id}">${t}</button>`;
    return `<div class="panel"><div class="panel-head"><h2>Die besten zuerst</h2><span class="muted">geprüft: ${esc(tageName(l.tage).toLowerCase())}, Takt ${esc(l.taktName)}</span></div>
      <div class="btns links" style="margin-bottom:10px">${k('filter', filter, 'alle', 'Alle')}${k('filter', filter, 'positiv', 'Besser als Halten')}${k('filter', filter, 'negativ', 'Schlechter')}
        <span style="width:10px"></span>${k('art', art, 'alle', 'Beide Trainings')}${k('art', art, 'kauf', 'Kauf')}${k('art', art, 'tief', 'Tief')}
        <input type="search" id="mtFilter" placeholder="Aktie suchen" aria-label="In der Liste suchen" value="${esc(suche)}" style="width:170px"></div><div id="mtListe">${liste()}</div></div>`;
  }
  const frueher = () => (st.laeufe.length > 1 ? `<div class="panel"><div class="panel-head"><h2>Frühere Massentests</h2></div><div class="btns links">${st.laeufe.map(x => `<button type="button" class="btn ghost small${x.beginn === st.lauf?.beginn && !neuAuf ? ' gewaehlt' : ''}" data-mt-lauf="${x.beginn}">${esc(x.titel)} · ${dt(x.beginn)}${x.aktiv ? ' · läuft' : ''}</button>`).join('')}</div></div>` : '');

  function listeNeu() { const e = $('#mtListe'); if (e) { e.innerHTML = liste(); listeVerdrahten(); } }
  function listeVerdrahten() {
    const e = $('#mtListe');
    if (!e) return;
    e.querySelectorAll('[data-mt-bild]').forEach(b => { b.onclick = () => { const beginn = st.lauf.beginn; window.handelsbild.fenster(b.dataset.n, () => api.post('/api/massentest/diagramm', { beginn, symbol: b.dataset.mtBild }), r => `Diese Prüfung noch einmal gerechnet: ${proz(r.pruef)} in den Prüftagen.`); }; });
    e.querySelectorAll('[data-mt-alle]').forEach(b => { b.onclick = () => { alle = true; listeNeu(); }; });
  }
  function zeichnen() {
    if (!st) { ziel().innerHTML = '<div class="panel"><p class="muted">Lädt …</p></div>'; return; }
    ziel().innerHTML = `<div class="panel ma">${kopf()}</div>${listenKopf()}${frueher()}`;
    listeVerdrahten();
    const alles = (s, f) => ziel().querySelectorAll(s).forEach(f), klick = (id, f) => { const b = $('#' + id); if (b) b.onclick = () => f(b); };
    alles('[data-mt]', s => { s.onchange = () => { wahl[s.dataset.mt] = s.value; if (!tageErlaubt().some(x => x[0] === wahl.tage)) wahl.tage = '182'; merken(); s.blur(); zeichnen(); }; });
    alles('[data-mt-weg]', b => { b.onclick = () => { wahl.werte = wahl.werte.filter(x => x[0] !== b.dataset.mtWeg); merken(); zeichnen(); }; });
    alles('[data-mt-f]', b => { b.onclick = () => { const [was, id] = b.dataset.mtF.split('|'); if (was === 'filter') filter = id; else art = id; zeichnen(); }; });
    alles('[data-mt-lauf]', b => { b.onclick = () => { gezeigt = +b.dataset.mtLauf; neuAuf = alle = false; holen(); window.scrollTo(0, 0); }; });
    if ($('#mtFilter')) $('#mtFilter').oninput = e => { suche = e.target.value; listeNeu(); };
    if ($('#mtSuche')) {
      $('#mtSuche').oninput = e => suchen(e.target.value);
      $('#mtTreffer').onclick = e => {
        const b = e.target.closest('[data-mt-dazu]');
        if (!b) return;
        if (!wahl.werte.some(x => x[0] === b.dataset.mtDazu)) wahl.werte.push([b.dataset.mtDazu, b.dataset.n]);
        wahl.liste = EIGENE; merken(); zeichnen(); $('#mtSuche')?.focus();
      };
    }
    const tun = async (b, f) => { b.disabled = true; try { await f(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(true); };
    klick('mtStart', b => {
      if (!zahlAktien()) { toast('Noch keine Aktie gewählt', 'Suche eine Aktie oder nimm einen Index.', 'err'); return; }
      echo(b, 'START');
      tun(b, async () => {
        const r = await api.post('/api/massentest/starten', { ...(wahl.liste === EIGENE ? { werte: wahl.werte } : { liste: wahl.liste }), takt: wahl.takt, tage: +wahl.tage, runden: +wahl.runden, instanzen: +wahl.instanzen, stunden: +wahl.stunden, ki: wahl.ki !== '0' });
        gezeigt = r.beginn; neuAuf = alle = false; suche = ''; filter = art = 'alle';
      });
    });
    klick('mtHalt', b => tun(b, () => api.post('/api/massentest/anhalten', {})));
    klick('mtWeiter', b => { echo(b, 'WEITER'); tun(b, () => api.post('/api/massentest/weiter', { beginn: st.lauf.beginn, runden: +neuWerte.runden, instanzen: +neuWerte.instanzen, stunden: +neuWerte.stunden, ki: neuWerte.ki !== '0' }).then(() => { neuWerte = null; })); });
    klick('mtNeu', () => {
      const l = st.lauf, index = indizes.find(i => i.name === l.titel);
      Object.assign(wahl, { takt: l.takt, tage: String(l.tage), instanzen: String(l.instanzen), stunden: String(l.stunden || 0), ki: l.mitKi ? '1' : '0' }, index ? { liste: index.id } : { liste: EIGENE, werte: l.werte.map(w => [w.symbol, w.name]) });
      neuAuf = true; merken(); zeichnen();
    });
    alles('[data-mt-neu]', s => { s.onchange = () => { neuWerte[s.dataset.mtNeu] = s.value; s.blur(); }; });
    klick('mtZurueck', () => { neuAuf = false; zeichnen(); });
    klick('mtLoeschen', b => tun(b, async () => { if (await fragen('Diesen Massentest mit allen Ergebnissen löschen?')) { await api.post('/api/massentest/loeschen', { beginn: st.lauf.beginn }); gezeigt = 0; } }));
  }

  /* ───────── Stand holen; jeder Lauf kommt auch in den Verlauf von „Auf Zeitspanne prüfen“ ───────── */
  function inVerlauf(l) {
    window.laufVerlauf.nachtragen({ id: `mt-${l.beginn}`, typ: 'pruef', ts: l.beginn, titel: `Massentest ${l.titel}`, takt: l.taktName, zeit: tageName(l.tage), einst: { massentest: l.beginn }, fertig: !l.aktiv,
      offen: 'Aus dem Massentest: die beste gefundene Einstellung je Aktie, geprüft auf Tagen, die beim Verbessern nicht vorkamen.' },
    l.werte.filter(geprueft).map(w => ({ symbol: w.symbol, name: w.name, info: `${w.tief ? 'Tief' : 'Kauf'} · ${l.taktName}`, ertrag: w.ertrag, halten: w.halten, handel: w.handel, f: { weg: '/api/massentest/alsfonds', d: { beginn: l.beginn, symbol: w.symbol } } })))
      .catch(() => { /* privates Fenster: dann ohne Verlauf */ });
  }
  async function holen(immer) {
    if (holt && !immer) return;
    holt = true;
    try {
      const frisch = offen && !indizes.length;   // die Auswahl war bis eben leer: auch dann neu zeichnen, wenn sie gerade offen ist
      if (frisch) indizes = (await api.get('/api/agent/reihe/indizes')).indizes || [];
      if (offen && wahl.liste !== EIGENE && !indizes.some(i => i.id === wahl.liste)) wahl.liste = EIGENE;   // gelöscht
      st = await api.get(`/api/massentest/stand?beginn=${gezeigt}`);
      if (st.lauf) inVerlauf(st.lauf);
      if (!offen) return;
      // Nicht neu zeichnen, während jemand tippt oder eine Auswahl offen hat; die Liste darunter geht weiter
      const f = ziel().contains(document.activeElement) && document.activeElement.closest('select, input');
      if (!f || frisch && f.dataset.mt) zeichnen(); else if (f.id === 'mtFilter') listeNeu();
    } catch { /* Neustart oder Aussetzer: beim nächsten Mal wieder */ }
    finally { holt = false; }
  }
  // Auch wenn ein anderer Reiter offen ist, soll der Verlauf nachkommen, solange einer rechnet.
  if (!TIEF) setInterval(() => { if (!offen && !document.hidden && S?.initialized && kann('massentest') && (!st || st.laeuft)) { gezeigt = 0; holen(); } }, 20000);

  window.massentestAnzeigen = v => {
    const reiter = $('#tabs [data-view=massentest]');
    if (!reiter || !kann('massentest') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'massentest';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 4000); }
  };
})();
