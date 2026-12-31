'use strict';
/* Börsenspiel – Reiter „Kursbereiche“ (Services/Boerse/BoersenSpielBereiche.cs): am Kurs einer Aktie oder Münze Bereiche mit Ober- und Untergrenze festlegen, je Bereich ein Verhalten wählen.
   Fertige Wertpapiere werden zu Karten und liegen je nach Ertrag auf einem Stapel. Gerechnet wird nur auf dem Server, die Seite zeichnet. Es entstehen keine Orders. */
(() => {
  const ARTEN = {
    kaufen: ['Alles kaufen', 'var(--green)', 'Alles freie Geld wird angelegt'],
    schritte: ['In Schritten kaufen', 'var(--accent)', 'Jeden Handelstag ein Zehntel des Startgelds'],
    halten: ['Halten', 'var(--muted)', 'Nichts kaufen und nichts verkaufen'],
    haelfte: ['Hälfte verkaufen', 'var(--yellow)', 'Einmal, sobald der Kurs in den Bereich kommt'],
    verkaufen: ['Alles verkaufen', 'var(--red)', 'Der ganze Bestand wird verkauft'],
  };
  const STAPEL = [
    ['Verlust', 'unter 0 %', 'var(--red)', x => x < 0], ['Kleiner Gewinn', '0 bis 5 %', 'var(--yellow)', x => x >= 0 && x < 5],
    ['Guter Gewinn', '5 bis 20 %', 'var(--accent)', x => x >= 5 && x < 20], ['Großer Gewinn', 'ab 20 %', 'var(--green)', x => x >= 20],
  ];
  const ZEIT = [[182, '6 Monate'], [365, '1 Jahr'], [730, '2 Jahre'], [1826, '5 Jahre']];
  const HOCH = 380, OBEN = 14, UNTEN = 26, LINKS = 8, MAX = 12;
  const ziel = () => $('#v-kursbereiche');
  /* wert: { symbol, name, currency, punkte, bereiche, seit }; bereiche ist der Entwurf, immer von unten nach oben sortiert und ohne Überschneidung */
  let offen = false, wert = null, bereiche = [], geaendert = false, tage = 365, probe = null, probeFehler = '', probeUhr = 0, probeNr = 0, ladeNr = 0;
  let karten = null, kartenFehler = '', kartenNr = 0, sicht = 'jahr', suchUhr = 0, suchNr = 0, mass = null, zieht = null;
  const oben = {}, gedreht = new Set();   // je Stapel: Nummer der obersten Karte; umgedrehte Karten

  const rund = x => +x.toPrecision(x >= 1000 ? 6 : 5), z1 = x => `${x > .049 ? '+' : ''}${nf(1, 1).format(Math.abs(x) < .05 ? 0 : x)} %`, farbe = x => (Math.abs(x) < .05 ? '' : cls(x));
  const tag = ts => new Date(ts * 1000).toLocaleDateString('de-DE');
  const sichtbar = () => { const ab = Date.now() / 1000 - tage * 86400, l = wert.punkte.filter(p => p[0] >= ab); return l.length > 1 ? l : wert.punkte; };
  const mal = (n, ein, viele) => `${n} ${n === 1 ? ein : viele}`;

  const rahmen = () => `<div class="panel"><div class="panel-head"><h2>Kursbereiche</h2></div>
      <p class="pg-text">Such eine Aktie oder Münze und lege am Kurs Bereiche fest. Jeder Bereich hat eine Obergrenze und eine Untergrenze, und du bestimmst, was dort passieren soll. Danach kommt die Karte je nach Ertrag auf einen Stapel.</p>
      <div class="ks-wahl"><label class="field" style="position:relative"><span>Aktie oder Münze suchen</span><input id="kbSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="kbTreffer" class="ks-treffer"></div></label><div class="chips ks-chips" id="kbOffen"></div></div></div>
    <div id="kbWerk"></div><div id="kbStapel"></div>`;

  /* ── Vorschläge: Depot und Watchlist ohne Karte ── */
  function vorschlaege() {
    const da = new Set((karten || []).map(x => x.symbol)), alle = new Map();
    for (const p of [...(S?.positions || []), ...(S?.watchlist || [])]) if (p?.symbol && !da.has(p.symbol)) alle.set(p.symbol, p.name || p.symbol);
    $('#kbOffen').innerHTML = karten && alle.size ? `<span class="muted" style="align-self:center">Noch ohne Karte:</span>${[...alle].slice(0, 14).map(([s, n]) => `<button type="button" class="chip${s === wert?.symbol ? ' an' : ''}" data-wert="${esc(s)}">${esc(n)}</button>`).join('')}` : '';
  }

  /* ── Werkbank ── */
  function werk() {
    if (!wert) { $('#kbWerk').innerHTML = ''; return; }
    $('#kbWerk').innerHTML = `<div class="panel"><div class="panel-head"><h2>${esc(wert.name)} <span class="muted">${esc(wert.symbol)}, zuletzt ${px(wert.punkte.at(-1)[1], wert.currency)}</span></h2>
        <div class="seg small" role="group" aria-label="Zeitraum">${ZEIT.map(([t, n]) => `<button type="button" data-tage="${t}" class="${t === tage ? 'on' : ''}" aria-pressed="${t === tage}">${n}</button>`).join('')}</div></div>
      <div class="kb-bild" id="kbBild"></div>
      <div class="kb-liste" id="kbListe"></div>
      <div class="kb-knoepfe"><button type="button" class="btn ghost" data-tun="neu">+ Bereich</button><button type="button" class="btn" data-tun="ablegen" id="kbAblegen"></button><button type="button" class="btn ghost" data-tun="zu">Schließen</button></div>
      <div id="kbProbe" aria-live="polite"></div></div>`;
    bild(); liste(); probeZeigen();
  }

  function bild() {
    const el = $('#kbBild');
    if (!el) return;
    const p = sichtbar(), W = el.clientWidth || 700, werte = p.map(x => x[1]);
    // Beim Ziehen bleibt der Maßstab stehen, sonst liefe die Linie unter dem Finger weg.
    if (!zieht || !mass) {
      const alle = [...werte, ...bereiche.flatMap(b => [b.unten, b.oben])], lo = Math.min(...alle), hi = Math.max(...alle), luft = (hi - lo || hi * .1) * .1;
      mass = { lo: Math.max(lo * .5, lo - luft), hi: hi + luft };
    }
    const { lo, hi } = mass, rechts = Math.max(64, px(hi).length * 7 + 14), X = i => LINKS + i / (p.length - 1) * (W - LINKS - rechts), Y = v => OBEN + (1 - (v - lo) / (hi - lo)) * (HOCH - OBEN - UNTEN), ende = W - rechts;
    mass.wert = y => lo + (1 - (y - OBEN) / (HOCH - OBEN - UNTEN)) * (hi - lo);
    const achse = [0, 1, 2, 3, 4].map(i => { const v = lo + (hi - lo) * i / 4; return `<line x1="${LINKS}" x2="${ende}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--border)"/><text x="${ende + 6}" y="${Y(v) + 4}">${px(v)}</text>`; }).join('');
    const zeiten = [0, .5, 1].map(a => { const i = Math.round(a * (p.length - 1)); return `<text x="${X(i)}" y="${HOCH - 7}" text-anchor="${a === 0 ? 'start' : a === 1 ? 'end' : 'middle'}">${tag(p[i][0])}</text>`; }).join('');
    const zonen = bereiche.map(b => { const h = Y(b.unten) - Y(b.oben); return `<rect x="${LINKS}" width="${ende - LINKS}" y="${Y(b.oben)}" height="${h}" fill="${ARTEN[b.art][1]}" opacity=".16"/>${h > 18 ? `<text class="kb-name" x="${LINKS + 8}" y="${Y(b.oben) + 15}" fill="${ARTEN[b.art][1]}">${ARTEN[b.art][0]}</text>` : ''}`; }).join('');
    const linien = bereiche.flatMap((b, i) => ['oben', 'unten'].map(k => { const y = Y(b[k]), c = ARTEN[b.art][1]; return `<g class="kb-linie" tabindex="0" role="slider" aria-orientation="vertical" data-nr="${i}" data-kante="${k}" aria-label="${k === 'oben' ? 'Obergrenze' : 'Untergrenze'} Bereich ${i + 1}, ${ARTEN[b.art][0]}" aria-valuenow="${b[k]}" aria-valuemin="0" aria-valuemax="${rund(hi)}" aria-valuetext="${px(b[k], wert.currency)}"><rect x="${LINKS}" y="${y - 11}" width="${W - LINKS}" height="22" fill="transparent"/><line x1="${LINKS}" x2="${ende}" y1="${y}" y2="${y}" stroke="${c}"/><rect class="kb-griff" x="${ende + 2}" y="${y - 10}" width="${rechts - 4}" height="20" rx="4" fill="${c}"/><text class="kb-wert" x="${ende + 7}" y="${y + 4}">${px(b[k])}</text></g>`; })).join('');
    // Käufe und Verkäufe der letzten Rechnung; die Zeiten stammen aus denselben Tageskursen.
    const stelle = new Map(p.map((x, i) => [x[0], i])), handel = (probe?.handel || []).filter(h => stelle.has(h[0])).map(([ts, k, kauf]) => { const x = X(stelle.get(ts)), y = Y(k); return `<path d="${kauf ? `M${x} ${y + 4}l5 9h-10z` : `M${x} ${y - 4}l5 -9h-10z`}" fill="var(${kauf ? '--green' : '--red'})" stroke="var(--panel)"/>`; }).join('');
    const fokus = document.activeElement?.closest?.('.kb-linie')?.dataset;
    el.innerHTML = `<svg viewBox="0 0 ${W} ${HOCH}" width="${W}" height="${HOCH}" role="group" aria-label="Kurs von ${esc(wert.name)} mit deinen Bereichen">${achse}${zeiten}${zonen}<path d="${p.map((x, i) => (i ? 'L' : 'M') + X(i).toFixed(1) + ' ' + Y(x[1]).toFixed(1)).join('')}" fill="none" stroke="var(--text)" stroke-width="1.8" stroke-linejoin="round"/>${handel}${linien}</svg>`;
    if (fokus) $(`.kb-linie[data-nr="${fokus.nr}"][data-kante="${fokus.kante}"]`, el)?.focus({ preventScroll: true });
  }

  function liste() {
    const el = $('#kbListe');
    if (!el) return;
    el.innerHTML = bereiche.length ? bereiche.map((b, i) => [b, i]).reverse().map(([b, i]) => `<div class="kb-zeile" style="--f:${ARTEN[b.art][1]}">
        <label class="field"><span>Untergrenze</span><input inputmode="decimal" data-nr="${i}" data-kante="unten" value="${esc(inNum(b.unten))}"></label>
        <label class="field"><span>Obergrenze</span><input inputmode="decimal" data-nr="${i}" data-kante="oben" value="${esc(inNum(b.oben))}"></label>
        <label class="field"><span>Was soll passieren?</span><select data-nr="${i}">${Object.entries(ARTEN).map(([k, a]) => `<option value="${k}"${k === b.art ? ' selected' : ''}>${a[0]}</option>`).join('')}</select></label>
        <span class="muted kb-was">${ARTEN[b.art][2]}</span><button type="button" class="btn ghost small" data-weg="${i}" aria-label="Bereich ${px(b.unten)} bis ${px(b.oben)} entfernen">Entfernen</button></div>`).join('')
      : '<p class="muted" style="margin:12px 0 0">Noch kein Bereich. „+ Bereich“ legt zwei Linien in den Kurs, die du verschieben kannst.</p>';
    const k = $('#kbAblegen');
    k.disabled = !bereiche.length || !geaendert;
    k.textContent = wert.seit ? (geaendert ? 'Karte ändern' : 'Karte liegt auf dem Stapel') : 'Karte ablegen';
  }

  function probeZeigen() {
    const el = $('#kbProbe');
    if (!el) return;
    if (!bereiche.length) { el.innerHTML = ''; return; }
    if (probeFehler) { el.innerHTML = `<p class="neg" style="margin:14px 0 0">${esc(probeFehler)}</p>`; return; }
    if (!probe) { el.innerHTML = '<p class="muted" style="margin:14px 0 0">Wird gerechnet …</p>'; return; }
    const r = probe, mehr = r.ertrag - r.halten;
    el.innerHTML = `<div class="ca-gross" style="margin-top:16px"><b class="${farbe(r.ertrag)}">${z1(r.ertrag)}</b><span>hätten diese Bereiche gebracht, vom ${tag(r.von)} bis ${tag(r.bis)}<br><span class="muted">Nur halten: ${z1(r.halten)}. ${Math.abs(mehr) < .05 ? 'Das ist gleich gut.' : `Deine Bereiche waren ${nf(1, 1).format(Math.abs(mehr))} Punkte ${mehr > 0 ? 'besser' : 'schlechter'}.`}</span></span></div>
      <p class="pg-text">${r.kaeufe ? `${mal(r.kaeufe, 'Kauf', 'Käufe')} und ${mal(r.verkaeufe, 'Verkauf', 'Verkäufe')}. An ${nf(0).format(r.imMarkt)} % der Tage war Geld angelegt, der größte Rückgang zwischendurch war ${nf(1, 1).format(r.rueckgang)} %.` : 'Es wurde nie gekauft. Der Kurs lag in dieser Zeit an keinem Tagesschluss in einem Kaufbereich, oder es gibt noch keinen.'}</p>
      <small class="hint">Gerechnet mit 10.000 Startgeld und deinen Gebühren. Es zählt der Kurs am Tagesschluss, gehandelt wird am nächsten Handelstag zur Eröffnung. Außerhalb der Bereiche passiert nichts.</small>
      <p class="warn">Du siehst den Verlauf beim Zeichnen schon, deshalb fällt diese Zahl fast immer zu gut aus. Ehrlicher ist der Ertrag „seit dem Zuordnen“ unten bei den Stapeln.</p>`;
  }

  function rechnen(sofort = false) {
    clearTimeout(probeUhr);
    const nr = ++probeNr;
    if (!wert || !bereiche.length) { probe = null; probeFehler = ''; probeZeigen(); return; }
    probeUhr = setTimeout(async () => {
      let r = null, fehler = '';
      try { r = await api.post('/api/bereiche/probe', { symbol: wert.symbol, tage, bereiche }); } catch (e) { fehler = e.message; }
      if (nr !== probeNr || !offen) return;
      probe = r; probeFehler = fehler; probeZeigen(); if (!zieht) bild();
    }, sofort ? 0 : 350);
  }
  function neu(alles = true) { geaendert = true; probe = null; probeFehler = ''; if (alles) { bild(); liste(); } probeZeigen(); rechnen(); }

  /// Eine Kante setzen. Sie bleibt zwischen ihrer eigenen Gegenkante und dem Nachbarbereich, so überschneidet sich nie etwas.
  function kante(i, k, v) {
    const b = bereiche[i], eng = (mass.hi - mass.lo) * .004;
    const [min, max] = k === 'oben' ? [b.unten + eng, bereiche[i + 1]?.unten ?? Infinity] : [bereiche[i - 1]?.oben ?? eng, b.oben - eng];
    // Erst runden, dann begrenzen: Sonst schöbe das Runden die Linie über den Nachbarn.
    b[k] = min > max ? b[k] : Math.min(max, Math.max(min, rund(v)));
  }
  function hinzu() {
    if (bereiche.length >= MAX) return toast('Kursbereiche', `Höchstens ${MAX} Bereiche je Wertpapier.`, 'err');
    // In die größte Lücke; der erste Bereich kommt in das untere Drittel des Kurses und heißt „kaufen“.
    const w = sichtbar().map(x => x[1]), lo = Math.min(...w), hi = Math.max(...w) > lo ? Math.max(...w) : lo * 1.1;
    let b;
    if (!bereiche.length) b = { unten: rund(lo), oben: rund(lo + (hi - lo) / 3), art: 'kaufen' };
    else {
      const grenzen = [Math.min(lo, bereiche[0].unten), ...bereiche.flatMap(x => [x.unten, x.oben]), Math.max(hi, bereiche.at(-1).oben)];
      let best = [0, 0];
      for (let i = 0; i < grenzen.length; i += 2) if (grenzen[i + 1] - grenzen[i] > best[1] - best[0]) best = [grenzen[i], grenzen[i + 1]];
      const weit = best[1] - best[0];
      if (weit < (hi - lo) * .03) return toast('Kursbereiche', 'Zwischen deinen Bereichen ist kein Platz mehr. Mach erst einen schmaler.', 'err');
      b = { unten: rund(best[0] + weit * .3), oben: rund(best[1] - weit * .1), art: best[0] >= bereiche.at(-1).oben ? 'verkaufen' : 'halten' };
    }
    bereiche = [...bereiche, b].sort((x, y) => x.unten - y.unten);
    neu();
  }

  async function oeffnen(symbol) {
    if (geaendert && !await fragen(`Die Bereiche für ${wert.name} sind noch nicht abgelegt. Trotzdem wechseln?`)) return;
    const nr = ++ladeNr;
    $('#kbSuche').value = ''; $('#kbTreffer').innerHTML = '';
    wert = null; geaendert = false; probe = null; probeFehler = ''; probeNr++;
    $('#kbWerk').innerHTML = '<div class="panel"><p class="muted" style="margin:0">Kurse werden geholt …</p></div>';
    try {
      const w = await api.get('/api/bereiche/kurs?symbol=' + encodeURIComponent(symbol));
      if (nr !== ladeNr) return;
      wert = w; bereiche = w.bereiche.map(b => ({ ...b })); mass = null;
      werk(); vorschlaege(); rechnen(true);
      $('#kbWerk').scrollIntoView({ block: 'nearest' });
    } catch (e) { if (nr === ladeNr) $('#kbWerk').innerHTML = `<div class="panel"><p class="neg" style="margin:0">${esc(e.message)}</p></div>`; }
  }
  async function schliessen() {
    if (geaendert && !await fragen('Die Bereiche sind noch nicht abgelegt. Trotzdem schließen?')) return;
    wert = null; bereiche = []; geaendert = false; probe = null; probeNr++; ladeNr++; werk(); vorschlaege();
  }
  async function ablegen() {
    const w = wert, k = $('#kbAblegen');
    k.disabled = true;
    try { await api.post('/api/bereiche/speichern', { symbol: w.symbol, bereiche }); } catch (e) { k.disabled = false; return toast('Kursbereiche', e.message, 'err'); }
    if (wert === w) { geaendert = false; wert = null; bereiche = []; probeNr++; werk(); }
    await kartenHolen();
    const c = karten?.find(x => x.symbol === w.symbol), s = c && stapelVon(c);
    if (s != null) { const l = karten.filter(x => stapelVon(x) === s); oben[s] = l.indexOf(c); stapel(); }
    toast('Karte abgelegt', `${w.name}: ${s != null && s < STAPEL.length ? `Stapel „${STAPEL[s][0]}“` : 'noch ohne Ergebnis'}`, 'ok');
    $('#kbStapel').scrollIntoView({ block: 'nearest' });
  }

  /* ── Stapel ── */
  const zahl = c => c[sicht], stapelVon = c => { const r = zahl(c); return r ? STAPEL.findIndex(s => s[3](r.ertrag)) : STAPEL.length; };
  function mini(c) {
    if (!c.bild || c.bild.length < 2) return '<div class="kb-mini"></div>';
    const lo = Math.min(...c.bild), hi = Math.max(...c.bild), Y = v => 58 - (Math.min(hi, Math.max(lo, v)) - lo) / (hi - lo || 1) * 56;
    return `<svg class="kb-mini" viewBox="0 0 200 60" preserveAspectRatio="none" aria-hidden="true">${c.bereiche.filter(b => b.oben > lo && b.unten < hi).map(b => `<rect x="0" width="200" y="${Y(b.oben)}" height="${Y(b.unten) - Y(b.oben)}" fill="${ARTEN[b.art][1]}" opacity=".22"/>`).join('')}<polyline points="${c.bild.map((v, i) => `${(i / (c.bild.length - 1) * 200).toFixed(1)},${Y(v).toFixed(1)}`).join(' ')}" fill="none" stroke="var(--text)" stroke-width="1.5" vector-effect="non-scaling-stroke"/></svg>`;
  }
  function karte(c) {
    const r = zahl(c);
    const vorn = `${mini(c)}<div class="kb-ertrag ${r ? farbe(r.ertrag) : ''}">${r ? z1(r.ertrag) : '–'}</div>
      <div class="muted">${c.fehler ? esc(c.fehler) : r ? `Nur halten ${z1(r.halten)}<br>${mal(r.kaeufe, 'Kauf', 'Käufe')}, ${mal(r.verkaeufe, 'Verkauf', 'Verkäufe')}` : 'Zählt ab dem nächsten Handelstag'}</div>`;
    const hinten = `<ul class="kb-regeln">${[...c.bereiche].reverse().map(b => `<li style="--f:${ARTEN[b.art][1]}"><b>${ARTEN[b.art][0]}</b><br>${px(b.unten)} bis ${px(b.oben, c.currency)}</li>`).join('')}</ul>${c.kurs ? `<div class="muted">Kurs jetzt ${px(c.kurs, c.currency)}</div>` : ''}`;
    return `<article class="kb-karte"><h4>${esc(c.name)}</h4><small class="muted">zugeordnet am ${tag(c.seit)}</small>${gedreht.has(c.symbol) ? hinten : vorn}
      <div class="kb-tun"><button type="button" class="btn ghost small" data-drehen="${esc(c.symbol)}">Umdrehen</button><button type="button" class="btn ghost small" data-wert="${esc(c.symbol)}">Bearbeiten</button><button type="button" class="btn ghost small" data-loeschen="${esc(c.symbol)}">Löschen</button></div></article>`;
  }
  function stapel() {
    const el = $('#kbStapel');
    if (!karten) { el.innerHTML = `<div class="panel"><p class="${kartenFehler ? 'neg' : 'muted'}" style="margin:0">${kartenFehler ? esc(kartenFehler) : 'Karten werden geholt …'}</p></div>`; return; }
    if (!karten.length) { el.innerHTML = '<div class="panel"><div class="panel-head"><h2>Deine Stapel</h2></div><p class="muted" style="margin:0">Noch keine Karten. Lege oben die Bereiche für dein erstes Wertpapier fest.</p></div>'; return; }
    const faecher = [...STAPEL, ['Noch ohne Ergebnis', '', 'var(--muted)']].map((s, i) => [s, i, karten.filter(c => stapelVon(c) === i)]).filter(([, i, l]) => i < STAPEL.length || l.length);
    el.innerHTML = `<div class="panel"><div class="panel-head"><h2>Deine Stapel <span class="muted">${mal(karten.length, 'Karte', 'Karten')}</span></h2><div class="seg small" role="group" aria-label="Ertrag, nach dem sortiert wird">${[['jahr', 'Letzte 12 Monate'], ['seitdem', 'Seit dem Zuordnen']].map(([k, n]) => `<button type="button" data-sicht="${k}" class="${k === sicht ? 'on' : ''}" aria-pressed="${k === sicht}">${n}</button>`).join('')}</div></div>
      <p class="muted" style="margin:0 0 14px">${sicht === 'jahr' ? 'Alle Karten über dieselben 12 Monate, damit sie vergleichbar sind. Das ist ein Rückblick und meist zu gut.' : 'Zählt erst ab dem Tag, an dem du die Bereiche abgelegt hast. Änderst du sie, beginnt es von vorn.'}</p>
      <div class="kb-stapel">${faecher.map(([s, i, l]) => { const nr = l.length ? (oben[i] || 0) % l.length : 0; return `<section style="--f:${s[2]}"><h3>${s[0]} <span class="muted">${s[1]}</span></h3>${l.length ? `<div class="kb-hauf" data-dick="${Math.min(3, l.length)}">${karte(l[nr])}</div><div class="kb-fuss"><span class="muted">${l.length > 1 ? `Karte ${nr + 1} von ${l.length}` : '1 Karte'}</span>${l.length > 1 ? `<button type="button" class="btn ghost small" data-naechste="${i}">Nächste</button>` : ''}</div>` : '<div class="kb-leer">Keine Karte</div>'}</section>`; }).join('')}</div></div>`;
  }
  async function kartenHolen() {
    const nr = ++kartenNr;
    try { const r = await api.get('/api/bereiche'); if (nr !== kartenNr) return; karten = r.karten; kartenFehler = ''; } catch (e) { if (nr !== kartenNr) return; kartenFehler = e.message; }
    stapel(); vorschlaege();
  }
  async function loeschen(symbol) {
    const c = karten.find(x => x.symbol === symbol);
    if (!await fragen(`Die Karte „${c?.name || symbol}“ mit ihren Bereichen löschen?`)) return;
    try { await api.post('/api/bereiche/loeschen', { symbol }); } catch (e) { return toast('Kursbereiche', e.message, 'err'); }
    // Liegt sie gerade auf der Werkbank, ist sie dort wieder ein ungespeicherter Entwurf.
    if (wert?.symbol === symbol) { wert.seit = null; geaendert = bereiche.length > 0; liste(); }
    kartenHolen();
  }

  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr, el = $('#kbTreffer');
    if (q.trim().length < 2) { el.innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      try {
        const r = await api.get('/api/search?q=' + encodeURIComponent(q.trim()));
        if (nr === suchNr) el.innerHTML = r.slice(0, 8).map(x => `<button type="button" data-wert="${esc(x.symbol)}"><b>${esc(x.name)}</b> <span class="muted">${esc(x.symbol)} ${esc(x.exchange || '')}</span></button>`).join('') || '<span class="muted">Nichts gefunden</span>';
      } catch (e) { if (nr === suchNr) el.innerHTML = `<span class="neg">${esc(e.message)}</span>`; }
    }, 300);
  }

  /* ── Bedienung ── */
  const z = ziel();
  z.addEventListener('input', e => { if (e.target.id === 'kbSuche') suchen(e.target.value); });
  z.addEventListener('change', e => {
    const f = e.target, i = +f.dataset.nr;
    if (f.dataset.nr === undefined) return;
    if (f.tagName === 'SELECT') bereiche[i].art = f.value;
    else { const v = parseNum(f.value); if (!(v > 0)) { liste(); return toast('Kursbereiche', 'Gib einen Kurs über 0 ein.', 'err'); } kante(i, f.dataset.kante, v); }
    neu();
  });
  z.addEventListener('pointerdown', e => {
    const g = e.target.closest('.kb-linie');
    if (!g || e.button) return;
    e.preventDefault(); g.focus({ preventScroll: true });
    zieht = { i: +g.dataset.nr, k: g.dataset.kante, id: e.pointerId, bewegt: false };
    // Am Rahmen festhalten, nicht an der Linie: Die wird bei jeder Bewegung neu gezeichnet.
    $('#kbBild').setPointerCapture(e.pointerId);
  });
  // Am Handy darf das Ziehen einer Linie nicht die Seite rollen.
  z.addEventListener('touchstart', e => { if (e.target.closest('.kb-linie')) e.preventDefault(); }, { passive: false });
  z.addEventListener('pointermove', e => {
    if (!zieht || e.pointerId !== zieht.id) return;
    if (!zieht.bewegt) { zieht.bewegt = true; probe = null; }
    kante(zieht.i, zieht.k, mass.wert(e.clientY - $('#kbBild').getBoundingClientRect().top));
    bild();
  });
  const los = e => { if (!zieht || e.pointerId !== zieht.id) return; const b = zieht.bewegt; zieht = null; if (b) neu(); };
  z.addEventListener('pointerup', los); z.addEventListener('pointercancel', los);
  z.addEventListener('keydown', e => {
    if (e.target.id === 'kbSuche' && e.key === 'Enter') { e.preventDefault(); $('#kbTreffer button')?.click(); return; }
    const g = e.target.closest('.kb-linie'), r = { ArrowUp: 1, ArrowDown: -1 }[e.key];
    if (!g || !r) return;
    e.preventDefault();
    const i = +g.dataset.nr, k = g.dataset.kante;
    kante(i, k, bereiche[i][k] + r * (mass.hi - mass.lo) * (e.shiftKey ? .05 : .01));
    neu();
  });
  z.addEventListener('click', e => {
    const d = e.target.closest('button')?.dataset;
    if (!d) return;
    if (d.wert) oeffnen(d.wert);
    else if (d.tage) { tage = +d.tage; mass = null; probe = null; werk(); rechnen(true); }
    else if (d.tun === 'neu') hinzu();
    else if (d.tun === 'ablegen') ablegen();
    else if (d.tun === 'zu') schliessen();
    else if (d.weg) { bereiche.splice(+d.weg, 1); neu(); }
    else if (d.sicht) { sicht = d.sicht; stapel(); }
    else if (d.drehen) { gedreht.has(d.drehen) ? gedreht.delete(d.drehen) : gedreht.add(d.drehen); stapel(); $(`[data-drehen="${CSS.escape(d.drehen)}"]`)?.focus({ preventScroll: true }); }
    else if (d.naechste) { oben[d.naechste] = (oben[d.naechste] || 0) + 1; stapel(); $(`[data-naechste="${d.naechste}"]`)?.focus({ preventScroll: true }); }
    else if (d.loeschen) loeschen(d.loeschen);
  });
  window.addEventListener('resize', () => { if (offen && wert && !zieht) bild(); });

  window.kursbereicheAnzeigen = v => {
    const reiter = $('#tabs [data-view=kursbereiche]');
    if (!reiter || !kann('kursbereiche') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'kursbereiche';
    if (auf === offen) return;
    offen = auf;
    if (!auf) return;
    if (!$('#kbStapel')) { ziel().innerHTML = rahmen(); stapel(); } else if (wert) { bild(); if (!probe) rechnen(true); }
    kartenHolen();
  };
})();
