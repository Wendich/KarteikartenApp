'use strict';
/* Börsenspiel – Reiter „Kaufsätze Bruteforce“ (Services/Boerse/BoersenKaufsuche.cs): Für bis zu sechs gewählte Aktien, nebeneinander verglichen, probieren fünf Profile auf dem Server ohne Pause
   massenhaft einzelne Kaufsätze mit je einem Verkaufssatz aus; gezeigt wird je Aktie das beste. Gelernt wird aus ähnlichen Zeiten der zehn Jahre ohne die letzten zwei Monate, geprüft an diesen zwei Monaten im 4-Stunden-Takt.
   Die Seite zeigt nur den Stand und holt ihn alle TAKT Millisekunden neu; anhalten lässt sich die Suche mit dem Pausenknopf, und sie hört von selbst auf, wenn nichts Besseres mehr kommt. Farben sind für Farbenblinde geprüft. */
(() => {
  const FARBE = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'];
  const TAG = 86400, SICHTBAR = 7, TAKT = 3000;
  /// alles = Antwort des Servers. st = dasselbe mit den Werten der Aktie, deren Einzelheiten unten stehen (fokus). wunsch = neue Auswahl, bis der Server sie zeigt.
  let alles = null, wunsch = null, pause = null, fokus = '', st = null, offen = false, holt = false, uhr = 0, fehler = '', wahl = -1, stueck = null, alle = false, suchUhr = 0, suchNr = 0;
  const ziel = () => $('#v-kaufsuche'), zahl = Number.isFinite;
  const eur = x => money(x, base(), 0), p1 = x => (zahl(x) ? `${x > 0.049 ? '+' : ''}${nf(1, 1).format(x)} %` : '–'), besser = x => (Math.abs(x) < .05 ? 'gleich gut' : `${nf(1, 1).format(Math.abs(x))} % ${x > 0 ? 'besser' : 'schlechter'}`), farbe = x => (Math.abs(x) < .05 ? '' : cls(x));
  const mio = x => `${nf(0, 1).format(x / 1e6)} Mio.`;
  const datum = ts => new Date(ts * 1000).toLocaleDateString('de-DE');
  const wann = ts => { const s = Math.max(0, st.jetzt - ts); return s < 90 ? 'gerade eben' : s < 5400 ? `vor ${Math.round(s / 60)} Min` : s < 2 * TAG ? `vor ${Math.round(s / 3600)} Std` : `vor ${Math.round(s / TAG)} Tagen`; };
  /// wahl = −1: das Profil mit dem besten Paket, sonst das angeklickte.
  const nummer = () => (wahl >= 0 ? wahl : Math.max(0, st.sieger)), profilJetzt = () => st.profile[nummer()], paketJetzt = () => profilJetzt().paket, siegerPaket = a => a.profile[a.sieger]?.paket;

  /* ───────── Aktie wählen ───────── */
  /// Steht einmal fest da und wird nicht neu gezeichnet, sonst verlöre man beim Tippen alle paar Sekunden das Feld.
  const rahmen = () => `<div class="panel"><div class="panel-head"><h2 id="ksTitel">Kaufsätze Bruteforce</h2><span class="ks-kopf"><span class="pg-live" id="ksLive" role="status"></span><button type="button" class="btn small ghost" id="ksNull" hidden>Zurücksetzen</button><button type="button" class="btn small" id="ksPause" hidden></button></span></div>
      <div class="ks-lade" id="ksLade" hidden><div class="ks-lade-kopf"><b id="ksProzent"></b><span id="ksLadeText"></span></div>
        <div class="ks-lade-bahn" id="ksBahn" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-label="Fortschritt dieser Suche"><i></i></div><div class="ks-lade-fuss"><span id="ksZaehler"></span><span id="ksRest"></span></div></div>
      <p class="pg-text" id="ksText"></p>
      <div class="ks-wahl"><label class="field" style="position:relative"><span>Aktie dazunehmen</span><input id="ksSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="ksTreffer" class="ks-treffer"></div></label>
        <div class="chips ks-chips" id="ksChips"></div></div></div>
      <div id="ksHaerte"></div><div id="ksVergleich"></div>      <div id="ksSatz"></div><div id="ksVarianten"></div><div id="ksBekannt"></div><div id="ksProfile"></div><div id="ksLauf"></div><div id="ksAlle"></div><div id="ksEnde"></div><div id="ksBesitz"></div>`;
  const auswahl = () => wunsch?.liste || (alles?.aktien || []).map(x => ({ symbol: x.symbol, name: x.name }));
  const hoechstens = () => alles?.hoechstens || 6;
  function chips() {
    const an = auswahl(), weg = new Set(an.map(x => x.symbol)), da = [...(alles?.uebersicht || []), ...(alles?.andere || [])].filter(x => !weg.has(x.symbol) && weg.add(x.symbol));
    const eigene = depotEintraege().filter(e => e.wert > 0).sort((a, b) => b.wert - a.wert).map(e => ({ symbol: e.teile[0].symbol, name: e.name })).filter(x => !weg.has(x.symbol));
    return [...an, ...[...da, ...eigene].slice(0, 24)].map((x, i) => `<button type="button" class="chip${i < an.length ? ' an' : ''}" data-aktie="${esc(x.symbol)}" data-name="${esc(x.name)}" data-fk="ks-${esc(x.symbol)}" aria-pressed="${i < an.length}">${i < an.length ? '✓ ' : ''}${esc(x.name)}</button>`).join('');
  }
  /// Nimmt eine Aktie in den Vergleich auf oder heraus. bleibt = nur aufnehmen und zeigen, nie herausnehmen.
  async function waehlen(symbol, name, bleibt) {
    const vorher = auswahl(), drin = vorher.some(x => x.symbol === symbol);
    $('#ksSuche').value = ''; $('#ksTreffer').innerHTML = '';
    if (bleibt || !drin) { fokus = symbol; wahl = -1; }
    if (drin && bleibt) { sicht(); zeichnen(); return; }
    if (drin && vorher.length === 1) return toast('Kaufsätze Bruteforce', 'Eine Aktie muss ausgewählt bleiben. Nimm erst eine andere dazu.', 'err');
    if (!drin && vorher.length >= hoechstens()) return toast('Kaufsätze Bruteforce', `Höchstens ${hoechstens()} Aktien nebeneinander. Nimm erst eine heraus.`, 'err');
    const liste = drin ? vorher.filter(x => x.symbol !== symbol) : [...vorher, { symbol, name }], meiner = wunsch = { liste, bis: Date.now() + 30000 };
    sicht(); zeichnen();
    try { await api.post('/api/kaufsuche/aktie', { aktien: liste }); for (const t of [2000, 5000, 8000]) setTimeout(holen, t); }
    catch (e) { if (wunsch === meiner) wunsch = null; sicht(); zeichnen(); toast('Kaufsätze Bruteforce', e.message, 'err'); }
  }
  /// Setzt st auf die Aktie im Fokus. Eine gerade erst gewählte hat noch keine Zahlen.
  function sicht() {
    if (!alles) { st = null; return; }
    const l = auswahl();
    if (!l.some(x => x.symbol === fokus)) { fokus = l[0]?.symbol || ''; wahl = -1; }
    const a = (alles.aktien || []).find(x => x.symbol === fokus) || { ...l.find(x => x.symbol === fokus), bereit: false, hinweis: alles.hinweis || 'Die Kurse werden geholt.' };
    st = { ...alles, ...a };
  }
  /// pause = eben geklickt, bis der Server es zeigt
  const haelt = () => pause?.an ?? !!alles?.pausiert, beendet = () => !!alles?.beendet && !pause, ruht = () => haelt() || beendet();
  /// Die gezeigte Aktie ist durchsucht
  const fertigJetzt = () => st.fertig > 0;
  async function pausieren() {
    const meine = pause = { an: !ruht(), bis: Date.now() + 20000 };
    zeichnen();
    try { await api.post('/api/kaufsuche/pause', { an: meine.an }); setTimeout(holen, 2500); }
    catch (e) { if (pause === meine) pause = null; zeichnen(); toast('Kaufsätze Bruteforce', e.message, 'err'); }
  }
  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr, el = $('#ksTreffer');
    if (q.trim().length < 2) { el.innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      try {
        const r = await api.get('/api/search?q=' + encodeURIComponent(q.trim()));
        if (nr === suchNr) el.innerHTML = r.slice(0, 8).map(x => `<button type="button" data-aktie="${esc(x.symbol)}" data-name="${esc(x.name)}"><b>${esc(x.name)}</b> <span class="muted">${esc(x.symbol)} · ${esc(x.exchange)}</span></button>`).join('') || '<span class="muted">Nichts gefunden</span>';
      } catch (e) { if (nr === suchNr) el.innerHTML = `<span class="neg">${esc(e.message)}</span>`; }
    }, 300);
  }

  /* ───────── Vergleich ───────── */
  const verglichen = () => auswahl().map((x, i) => ({ ...x, farbe: FARBE[i], ...((alles.aktien || []).find(y => y.symbol === x.symbol) || { bereit: false, hinweis: 'Die Kurse werden geholt.' }) }));
  /// Wie in der Prüfung: ab dem ersten möglichen Kauf, sonst stünden oben und unten verschiedene Zahlen.
  const kursPlus = a => siegerPaket(a)?.pruefen.halten ?? (a.kurve.at(-1)[1] / a.kurve[0][1] - 1) * 100;
  const signal = j => (j ? `<span class="ks-signal ${j === 'kaufen' ? 'pos' : 'neg'}">Jetzt: ${j}</span>` : '<span class="muted">Jetzt: nichts tun</span>');
  const anzahl = (n, e, m) => `${n} ${n === 1 ? e : m}`;
  const saetze = (l, zahlen) => `<ol class="ks-saetze${l.length === 1 ? ' einer' : ''}">${l.map(x => `<li>${esc(x.text)}${x.jetzt ? ' <b class="ks-jetzt">trifft jetzt zu</b>' : ''}${zahlen ? `<small class="muted">${x.geprueft ? `${x.geprueft}-mal in den letzten zwei Monaten` : 'in den letzten zwei Monaten nicht gebraucht'}</small>` : ''}</li>`).join('')}</ol>`;
  /// Ein Satz für sich braucht weder Nummer noch Verknüpfung; drei gibt es noch bei den bekannten Regeln.
  const verbund = (ab, l) => (l.length === 1 ? '' : `<div class="ks-regel">${REGEL[ab]}:</div>`), wenn = (ab, l) => (l.length === 1 ? '' : ` ${REGEL[ab]}`);
  const REGEL = ['', 'einer davon zutrifft', 'zwei davon zutreffen', 'alle drei zutreffen', ...[1, 2, 3].map(n => `Satz ${n} zutrifft und dazu einer der beiden anderen`), ...[1, 2, 3].map(n => `Satz ${n} allein zutrifft oder die beiden anderen zusammen`)];
  function vergleich() {
    const l = verglichen(), da = l.filter(a => a.bereit && siegerPaket(a)), beste = da.length > 1 ? da.reduce((x, y) => (siegerPaket(y).wert > siegerPaket(x).wert ? y : x)) : null;
    const reihe = (name, f, letzte) => `<tr><th scope="row">${name}</th>${l.map(a => `<td data-fokus="${esc(a.symbol)}" class="${a.symbol === fokus ? `ks-hier${letzte ? ' unten' : ''}` : ''}">${!a.bereit ? '–' : siegerPaket(a) ? f(siegerPaket(a), a) : `<span class="muted">${a.fertig ? 'nichts gefunden' : ruht() ? 'noch nichts' : 'sucht noch'}</span>`}</td>`).join('')}</tr>`;
    return `<div class="panel"><div class="panel-head"><h2>${l.length} Aktien im Vergleich</h2><span class="muted">Groß steht die Zahl, nach der gesucht wird</span></div>
      ${da.length && kann('paketfonds') ? `<div class="btns ks-knoepfe">${fondsKnopf()}</div>` : ''}
      ${l.some(a => a.bereit) ? `<div class="chart ks-vbild" id="ksVbild"></div><p class="hint">Kurs in Prozent, gerechnet ab dem ersten möglichen Kauf zu Beginn der zwei Monate.</p>` : ''}
      <div class="table-wrap"><table class="tbl ks-vergleich"><thead><tr><th></th>${l.map(a => `<th class="${a.symbol === fokus ? 'ks-hier oben' : ''}"><button type="button" class="ks-name" data-fokus="${esc(a.symbol)}" data-fk="vg-${esc(a.symbol)}" aria-pressed="${a.symbol === fokus}"><b><span class="ks-punkt" style="background:${a.farbe}"></span>${esc(a.name)}</b><span>${a.bereit ? `Kurs <span class="${farbe(kursPlus(a))}">${p1(kursPlus(a))}</span>` : esc(a.hinweis)}</span><span class="ks-zeigen">${a.symbol === fokus ? 'Einzelheiten stehen unten' : 'Einzelheiten zeigen'}</span></button></th>`).join('')}</tr></thead><tbody>
        ${reihe('In beiden Zeiten mindestens', (q, a) => `<b class="ks-gross ${farbe(q.wert)}">${besser(q.wert)}</b>${a === beste ? ' <span class="ks-beste">am besten</span>' : ''}<div class="sub">als Halten, Profil „${esc(a.profile[a.sieger].name)}“</div>`)}
        ${reihe('Ähnliche Zeiten davor', q => `<span class="${farbe(q.lernen.fair)}">${besser(q.lernen.fair)}</span>`)}
        ${reihe('Letzte zwei Monate', q => `<span class="${farbe(q.pruefen.fair)}">${besser(q.pruefen.fair)}</span>`)}
        ${alles.haerte ? reihe('Härtetest: danach', (q, a) => haerteZelle(a)) : ''}
        ${reihe('Ertrag in zwei Monaten', q => `<b class="${farbe(q.pruefen.ertrag)}">${p1(q.pruefen.ertrag)}</b><div class="sub">${q.pruefen.handel.length ? `${anzahl(q.pruefen.handel.filter(h => h.kauf).length, 'Kauf', 'Käufe')}, ${anzahl(q.pruefen.handel.filter(h => !h.kauf).length, 'Verkauf', 'Verkäufe')}` : 'nie gekauft'}</div>`)}
        ${reihe('Kaufen, wenn', q => verbund(q.kaufAb, q.kauf) + saetze(q.kauf))}
        ${reihe('Verkaufen, wenn', q => verbund(q.verkaufAb, q.verkauf) + saetze(q.verkauf))}
        ${reihe('Gerade', q => signal(q.jetzt), true)}</tbody></table></div>
      <p class="hint">Die umrahmte Aktie steht darunter mit allen Einzelheiten. Ein Klick auf eine andere Spalte wechselt. <b>Die große Zahl</b> ist die kleinere aus den ähnlichen Zeiten davor und den letzten zwei Monaten. Ein neuer Kaufsatz ersetzt den alten nur, wenn sie steigt. Fallen kann sie nur, wenn neue Kurse dazukommen. Weil genau danach gesucht wird, ist ein Plus kein Beweis für später. <b>Härtetest: danach</b> zeigt, was in den zwei Monaten <b>nach</b> ${alles.haerte?.punkte || 20} früheren Suchen herauskam. Die Zeilen darüber zeigen, wie gut der jetzige Satz zu Kursen passt, die die Suche schon kannte.</p></div>`;
  }
  function vergleichBild() {
    const el = $('#ksVbild'), l = alles?.aktien ? verglichen().filter(a => a.bereit && a.kurve.length > 1).map(a => { const start = a.kurve.at(-1)[1] / (1 + kursPlus(a) / 100); return { ...a, k: a.kurve.map(p => [p[0], (p[1] / start - 1) * 100]) }; }) : [];
    if (!el || !l.length) return;
    const B = el.clientWidth || 700, H = el.clientHeight || 280, rechts = 64, oben = 12, unten = 24, a = Math.min(...l.map(x => x.k[0][0])), e = Math.max(...l.map(x => x.k.at(-1)[0]));
    const w = l.flatMap(x => x.k.map(p => p[1])); let lo = Math.min(0, ...w), hi = Math.max(0, ...w); const luft = (hi - lo || 1) * .06; lo -= luft; hi += luft;
    const X = t => 8 + (t - a) / (e - a) * (B - rechts - 8), Y = v => oben + (hi - v) / (hi - lo) * (H - oben - unten);
    let g = `<line x1="8" x2="${B - rechts}" y1="${Y(0)}" y2="${Y(0)}" stroke="var(--muted)"/>`;
    for (let i = 0; i <= 4; i++) { const v = lo + (hi - lo) * i / 4, t = a + (e - a) * i / 4; g += `<line x1="8" x2="${B - rechts}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--border)"/><text x="${B - rechts + 8}" y="${Y(v) + 4}" fill="var(--muted)" font-size="11">${p1(v)}</text>
      <text x="${X(t)}" y="${H - 6}" fill="var(--muted)" font-size="11" text-anchor="${i === 0 ? 'start' : i === 4 ? 'end' : 'middle'}">${new Date(t * 1000).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' })}</text>`; }
    el.innerHTML = `<svg viewBox="0 0 ${B} ${H}" role="img" aria-label="Kursverlauf der ${l.length} Aktien in Prozent, die Endwerte stehen in der Tabelle darunter">${g}
      ${l.map(x => `<path d="${x.k.map((p, i) => `${i ? 'L' : 'M'}${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join('')}" fill="none" stroke="${x.farbe}" stroke-width="2" stroke-linejoin="round"/>`).join('')}
      <line class="cx" y1="${oben}" y2="${H - unten}" stroke="var(--muted)" stroke-dasharray="3 3" visibility="hidden"/></svg><div class="chart-tip hidden"></div>`;
    const svg = $('svg', el), tip = $('.chart-tip', el), cx = $('.cx', el);
    svg.onpointermove = svg.onpointerdown = ev => {
      const r = svg.getBoundingClientRect(), t = Math.min(e, Math.max(a, a + ((ev.clientX - r.left) * B / r.width - 8) / (B - rechts - 8) * (e - a))), x = X(t) * r.width / B;
      // Börsen haben verschiedene Zeiten: Je Aktie gilt der letzte Kurs bis zu dieser Stelle.
      tip.innerHTML = `${dt(t)}${l.map(q => { const p = q.k.filter(z => z[0] <= t).at(-1) || q.k[0]; return `<br><span class="ks-punkt" style="background:${q.farbe}"></span>${esc(q.name)} <b>${p1(p[1])}</b>`; }).join('')}`;
      cx.setAttribute('x1', X(t)); cx.setAttribute('x2', X(t)); cx.setAttribute('visibility', 'visible'); tip.classList.remove('hidden');
      tip.style.left = `${x > r.width / 2 ? Math.max(0, x - tip.offsetWidth - 12) : x + 12}px`; tip.style.top = '4px';
    };
    svg.onpointerleave = svg.onpointercancel = () => { tip.classList.add('hidden'); cx.setAttribute('visibility', 'hidden'); };
  }

  /* ───────── Kaufsatz und Verkaufssatz einer Aktie ───────── */
  function satzTafel() {
    const p = profilJetzt(), s = paketJetzt();
    if (!s) return `<div class="panel"><h2 style="margin-top:0">${esc(st.name)}</h2><p class="muted">${wahl >= 0 ? `Das Profil „${esc(p.name)}“ hat` : 'Die Suche hat'} hier noch keinen brauchbaren Kaufsatz gefunden${fertigJetzt() ? '. Die Suche ist hier fertig.' : ruht() ? '. Die Suche ist gerade pausiert.' : ' und probiert weiter.'}</p></div>`;
    const l = s.lernen, q = s.pruefen, zeile = (n, a, b, hilfe, f = p1) => `<tr><td title="${esc(hilfe)}">${n}</td><td class="r">${f(a)}</td><td class="r"><b>${f(b)}</b></td></tr>`;
    const bunt = x => `<span class="${farbe(x)}">${p1(x)}</span>`;
    return `<div class="panel"><div class="panel-head"><h2>${esc(st.name)}: ${nummer() === st.sieger ? 'der beste Kaufsatz' : `der Kaufsatz von „${esc(p.name)}“`}</h2>${signal(s.jetzt)}</div>
      ${lage()}
      <div class="ks-sechs"><div><h3>Kaufen, wenn${wenn(s.kaufAb, s.kauf)} …</h3>${saetze(s.kauf, true)}</div><div><h3>Alles verkaufen, wenn${wenn(s.verkaufAb, s.verkauf)} …</h3>${saetze(s.verkauf, true)}</div></div>
      <p class="pg-text">${esc(s.betrag)} Treffen Kauf und Verkauf zugleich zu, geht Verkaufen vor.${worte([...s.kauf, ...s.verkauf].map(x => x.text))}</p>
      ${kann('paketagent') ? `<div class="btns ks-knoepfe"><button type="button" class="btn" data-agent="${nummer()}" data-fk="ksAgent">Als Agent anlegen</button>${auswahl().length === 1 ? fondsKnopf() : ''}</div>` : ''}
      <div class="chart pg-bild" id="ksBild"></div>
      <p class="hint"><span class="ks-dreieck" style="color:${FARBE[1]}">▲</span> Kauf <span class="ks-dreieck" style="color:${FARBE[2]}">▼</span> Verkauf. Kurs der letzten zwei Monate${st.feinAb ? ' im 4-Stunden-Takt' : ' (für dieses Papier gibt es nur Tageskurse)'}.</p>
      <div class="table-wrap"><table class="tbl ks-zahlen"><thead><tr><th></th><th class="r">Ähnliche Zeiten davor<div class="sub">${nf(0).format(st.zeitraeume)} von ${nf(0).format(st.zeitraeumeAlle)} Zeiträumen aus 10 Jahren</div></th><th class="r">Letzte zwei Monate<div class="sub">beides zählt bei der Suche</div></th></tr></thead><tbody>
        ${zeile('Ertrag mit diesen Sätzen', l.ertrag, q.ertrag, `Startgeld ${eur(st.startgeld)}, am Ende zum Kurs bewertet, Gebühren abgezogen`, bunt)}
        ${zeile('Sofort alles gekauft und gehalten', l.halten, q.halten, 'Das ganze Startgeld am ersten Tag, ohne Gebühren', bunt)}
        ${zeile('Geld angelegt', l.imMarkt, q.imMarkt, 'So viel vom Startgeld steckte im Mittel in der Aktie', x => `${nf(0).format(x)} %`)}
        ${zeile('<b>Gegen Halten mit gleich viel Geld</b>', l.fair, q.fair, 'Unterschied im Ertrag, in Prozent vom Startgeld', x => `<span class="${farbe(x)}">${besser(x)}</span>`)}
      </tbody></table></div>
      <p class="hint">Verglichen wird damit, dass immer ${nf(0).format(l.imMarkt)} % des Geldes in der Aktie liegen. So viel legen diese Sätze im Schnitt an. Danach wird ausgesucht, damit nicht einfach gewinnt, wer am meisten kauft.</p></div>`;
  }
  function bild() {
    const el = $('#ksBild'), k = st.kurve, s = paketJetzt();
    if (!el || !s || k.length < 2) return;
    const handel = s.pruefen.handel, B = el.clientWidth || 700, H = el.clientHeight || 320, rechts = 70, oben = 18, unten = 28, a = k[0][0], e = k.at(-1)[0];
    const w = k.map(x => x[1]).concat(handel.map(x => x.kurs)); let lo = Math.min(...w), hi = Math.max(...w); const luft = (hi - lo || hi * .02) * .1; lo -= luft; hi += luft;
    const X = t => 8 + (t - a) / (e - a) * (B - rechts - 8), Y = v => oben + (hi - v) / (hi - lo) * (H - oben - unten);
    let g = '';
    for (let i = 0; i <= 4; i++) { const v = lo + (hi - lo) * i / 4, t = a + (e - a) * i / 4; g += `<line x1="8" x2="${B - rechts}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--border)"/><text x="${B - rechts + 8}" y="${Y(v) + 4}" fill="var(--muted)" font-size="11">${px(v)}</text>
      <text x="${X(t)}" y="${H - 6}" fill="var(--muted)" font-size="11" text-anchor="${i === 0 ? 'start' : i === 4 ? 'end' : 'middle'}">${new Date(t * 1000).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' })}</text>`; }
    // Käufe zeigen von unten auf den Kurs, Verkäufe von oben
    const marke = c => { const x = X(c.ts).toFixed(1), y = Y(c.kurs); return c.kauf ? `<path d="M${x} ${(y + 3).toFixed(1)}l7 13h-14Z" fill="${FARBE[1]}" stroke="var(--panel)" stroke-width="1.5"/>` : `<path d="M${x} ${(y - 3).toFixed(1)}l7 -13h-14Z" fill="${FARBE[2]}" stroke="var(--panel)" stroke-width="1.5"/>`; };
    el.innerHTML = `<svg viewBox="0 0 ${B} ${H}" role="img" aria-label="Kurs der letzten zwei Monate mit ${anzahl(handel.filter(h => h.kauf).length, 'Kauf', 'Käufen')} und ${anzahl(handel.filter(h => !h.kauf).length, 'Verkauf', 'Verkäufen')}">${g}
      <path d="${k.map((p, i) => `${i ? 'L' : 'M'}${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join('')}" fill="none" stroke="${FARBE[0]}" stroke-width="2" stroke-linejoin="round"/>
      <line class="cx" y1="${oben}" y2="${H - unten}" stroke="var(--muted)" stroke-dasharray="3 3" visibility="hidden"/>${handel.map(marke).join('')}</svg><div class="chart-tip hidden"></div>`;
    const svg = $('svg', el), tip = $('.chart-tip', el), cx = $('.cx', el);
    svg.onpointermove = svg.onpointerdown = ev => {
      const r = svg.getBoundingClientRect(), t = a + ((ev.clientX - r.left) * B / r.width - 8) / (B - rechts - 8) * (e - a);
      const p = k.reduce((x, y) => (Math.abs(y[0] - t) < Math.abs(x[0] - t) ? y : x)), x = X(p[0]) * r.width / B, da = handel.filter(c => Math.abs(X(c.ts) - X(p[0])) < 8);
      tip.innerHTML = `${dt(p[0])}<br><b>${px(p[1])}</b> <span class="${cls(p[1] - k[0][1])}">${pct((p[1] / k[0][1] - 1) * 100)}</span>${da.map(c => `<br><b>${c.kauf ? 'Kauf' : 'Verkauf'}</b> für ${eur(c.betrag)} zu ${px(c.kurs)}<br>weil ${c.saetze.map(i => esc((c.kauf ? s.kauf : s.verkauf)[i].text)).join(' und ')}`).join('')}`;
      cx.setAttribute('x1', X(p[0])); cx.setAttribute('x2', X(p[0])); cx.setAttribute('visibility', 'visible'); tip.classList.remove('hidden');
      tip.style.left = `${x > r.width / 2 ? Math.max(0, x - tip.offsetWidth - 12) : x + 12}px`; tip.style.top = '4px';
    };
    svg.onpointerleave = svg.onpointercancel = () => { tip.classList.add('hidden'); cx.setAttribute('visibility', 'hidden'); };
  }

  /* ───────── Wer sucht ───────── */
  function profile() {
    return `<div class="panel"><div class="panel-head"><h2>${esc(st.name)}: fünf Kaufsätze, jeder einzeln geprüft</h2><span class="muted">Jedes Profil hat seinen eigenen. Groß steht, wie viel besser als Halten er in beiden Zeiten mindestens war. Klick zeigt ein anderes Profil.</span></div>
      <div class="pg-profile" role="group" aria-label="Profil wählen">${st.profile.map((p, i) => {
        const b = p.paket;
        return `<button type="button" data-pg="${i}" data-fk="pg${i}" class="${i === nummer() ? 'on' : ''}" aria-pressed="${i === nummer()}" title="${esc(p.info)}"><span class="pg-name">${i + 1} ${esc(p.name)}${i === st.sieger ? ' <span class="ks-beste">vorn</span>' : ''}</span>
          ${b ? `<b class="${farbe(b.wert)}">${besser(b.wert)}</b><span>als Halten, mindestens</span><small class="muted">ähnliche Zeiten davor ${besser(b.lernen.fair)}, letzte zwei Monate ${besser(b.pruefen.fair)}</small><small>Kaufen, wenn ${esc(b.kauf[0].text)}. Verkaufen, wenn ${esc(b.verkauf[0].text)}.</small>` : `<b>${fertigJetzt() ? 'nichts gefunden' : ruht() ? 'noch nichts' : 'sucht noch'}</b>`}
          <small class="muted">${nf(0).format(st.versuche[i])} probiert, Suche ${st.laufend[i].nr}${b ? `<br>neuer Bester ${wann(p.seit)}` : ''}</small></button>`;
      }).join('')}</div></div>`;
  }
  function lauf() {
    const l = st.laufend[nummer()], p = profilJetzt(), rest = Math.max(1, Math.round((1 - l.anteil) * st.sucheDauer / 60)), art = p.vorsicht ? ' als Halten, im schlechtesten Viertel' : ' als Halten';
    const erg = x => (zahl(x) ? `<b class="${farbe(x)}">${besser(x)}</b>${art}` : '<span class="muted">verworfen: kauft zu selten, oder verkauft nie nach seinem Satz</span>'), d = l.dran;
    return `<div class="panel"><div class="panel-head"><h2>${fertigJetzt() ? `Fertig: „${esc(p.name)}“` : ruht() ? `Pausiert: „${esc(p.name)}“` : `Das probiert „${esc(p.name)}“ gerade`}</h2><span class="muted">${st.sucheDauer && !ruht() && !fertigJetzt() ? `Frischer Anfang in etwa ${rest} Min` : ''}</span></div>
      <p class="pg-text">Die Suche geht der Reihe nach vor: Sie nimmt sich einen Satz vor, probiert erst grobe, dann feine Abwandlungen, behält die beste und geht zum nächsten. Danach ändert sie Kauf- und Verkaufssatz zugleich und die Einstellungen (Betrag und Pause) gemeinsam. <b>Ist ein Kaufsatz in beiden Zeiten besser als Halten, sucht sie rund um ihn besonders weit</b>, mit bis zur Hälfte der Rechenzeit.${st.spuert ? ' Das macht sie gerade.' : ''} Hilft nichts davon mehr, rechnet sie den <b>Optimalbereich</b> ganz durch: alle Kombinationen, bei denen beide Sätze höchstens vier kleine Schritte und die Einstellungen einen daneben liegen. Danach beginnt sie an einer anderen Stelle neu, manchmal bei einer bekannten Handelsregel.${st.schluss ? ` <b>Von selbst hört sie auf</b>, wenn die Profile ${mio(st.schluss)} Versuche lang nichts Besseres finden, „Mutig“ sucht doppelt so lange.` : ''}</p>
      <div class="ks-balken" role="img" aria-label="${nf(0).format(l.anteil * 100)} % dieser Suche"><i style="width:${(l.anteil * 100).toFixed(1)}%"></i></div>
      <dl class="ks-lauf">
        ${d ? `<div><dt>Gerade dran</dt><dd><b>${STELLE[d.stelle]}</b>${d.fein ? ' in feinen Schritten' : ''}, Abwandlung ${d.nr} von ${d.von}: ${esc(d.text)}<br>${erg(d.note)}${zahl(d.basis) ? `. Bisher steht dort: ${esc(d.statt)}, ${erg(d.basis)}` : ''}</dd></div>` : ''}
        ${zahl(l.bester) ? `<div><dt>Bestes dieser Suche</dt><dd>${erg(l.bester)}</dd></div>` : ''}
        ${p.paket ? `<div><dt>Bestes von allen</dt><dd><b class="${farbe(p.paket.wert)}">${besser(p.paket.wert)}</b> als Halten, in beiden Zeiten mindestens, gefunden ${wann(p.seit)}</dd></div>` : ''}
      </dl>
      ${l.schritte.length ? `<h3>Letzte Verbesserungen in diesem Durchgang</h3><div class="table-wrap"><table class="tbl ks-umbruch"><thead><tr><th>Stelle</th><th>Vorher</th><th>Jetzt</th><th class="r">Beim Lernen</th></tr></thead><tbody>${l.schritte.map(x => `<tr><td>${STELLE[x.stelle]}</td><td class="muted">${esc(x.vorher)}</td><td>${esc(x.nachher)}</td><td class="r">${zahl(x.noteVorher) ? `${p1(x.noteVorher)} → ` : ''}<b class="${farbe(x.note)}">${p1(x.note)}</b></td></tr>`).join('')}</tbody></table></div>` : ''}</div>`;
  }
  /// Kurze Erklärung der Fachwörter, aber nur der, die gerade dastehen
  const WORTE = [[/RSI/, 'RSI: Zahl von 0 bis 100. Niedrig heißt, der Kurs ist zuletzt stark gefallen, hoch, er ist stark gestiegen.'], [/Bollinger/, 'Bollinger-Band: Schnitt plus oder minus die übliche Schwankung. Außerhalb ist der Kurs ungewöhnlich weit weg.'],
    [/MACD/, 'MACD: vergleicht einen kurzen mit einem langen Schnitt. Über der Signallinie nimmt der Schwung nach oben zu.'], [/Spanne/, 'Spanne: der Abstand zwischen dem tiefsten und dem höchsten Kurs dieser Tage.'], [/Tage-Schnitt/, 'Schnitt: der Durchschnittskurs der letzten Tage.']];
  const worte = l => WORTE.filter(([w]) => l.some(t => w.test(t))).map(([, t]) => `<br><span class="muted">${t}</span>`).join('');
  /// Einmal gemessen am 29.12.2026, keine laufende Zahl: Einzelsätze an 24 Aktien, 8 Zeitpunkte über knapp vier Jahre, 192 Prüfungen, danach = zwei Monate, die weder beim Lernen noch bei der Prüfung vorkamen (Notiz in KI-LANDKARTE.md). Nach Änderungen an der Suche neu messen.
  /// Der Server rechnet ihn laufend für die eigenen Werte. Auch der Assistent liest diese beiden Sätze.
  const pp = x => `${nf(1, 1).format(Math.abs(x))} %`;
  /// Ein Unterschied zählt erst, wenn er größer ist als die Unsicherheit (zwei Standardfehler).
  function haerteUrteil(h) {
    const z = h?.zahlen;
    if (!z) return null;
    if (h.pruefungen < 60) return { klar: 0, kurz: 'Noch zu wenige Prüfungen für ein Urteil', das: 'Das heißt: Warte, bis mehr gerechnet ist.' };
    const klar = z.danach > z.unsicher ? 1 : z.danach < -z.unsicher ? -1 : 0, mehr = z.danach - z.zufall > z.mehr;
    return {
      klar, kurz: klar > 0 ? 'Bisher waren die Kaufsätze auch danach besser als Halten' : klar < 0 ? 'Bisher waren die Kaufsätze danach schlechter als Halten' : 'Bisher kein klarer Unterschied zu Halten',
      das: klar > 0 ? (mehr ? 'Das heißt: Das Suchen hat bei deinen Aktien bisher geholfen. Sicher ist das für die nächsten Monate nicht.' : 'Das heißt: Gewürfelte Sätze waren aber ähnlich gut. Der Vorsprung kommt also nicht sicher vom Suchen.')
        : klar < 0 ? 'Das heißt: Wer danach gehandelt hätte, stünde schlechter da als mit einfachem Halten.'
          : `Das heißt: Der Abstand zu Halten ist kleiner als die Unsicherheit von ${pp(z.unsicher)}. Er kann reines Glück oder Pech sein.`,
    };
  }
  window.kaufHaerte = haerteUrteil;
  /// So ging es weiter, wenn man früher nach dem jeweils besten Kaufsatz dieser Aktie gehandelt hätte
  function haerteZelle(a) {
    const h = alles.haerte?.aktien?.find(x => x.symbol === a.symbol);
    return h ? `<span class="${farbe(h.danach)}">${besser(h.danach)}</span><div class="sub">im Schnitt, ${h.besser} von ${h.punkte}-mal besser</div>` : '<span class="muted">rechnet noch</span>';
  }
  /// Ein Balken je früherem Zeitpunkt, der Schnitt der Aktien im Vergleich. Der letzte ist die Suche von vor zwei Monaten: So gut liefen ihre Sätze in genau den letzten zwei Monaten.
  function haerteVerlauf(l) {
    if (!l?.length) return '';
    const B = 720, H = 170, M = 84, max = Math.max(1, ...l.map(x => Math.abs(x.danach))), b = B / Math.max(8, l.length), x0 = (B - b * l.length) / 2, y = v => v / max * 60, neu = l.find(x => x.t === 0);
    const wert = x => `Gesucht am ${datum(x.von)}, danach bis ${datum(x.bis)}: ${besser(x.danach)} als Halten, gewürfelte Sätze ${besser(x.zufall)}`;
    return `${neu ? `<h3>Die letzten zwei Monate</h3><p class="pg-text">Hättest du am ${datum(neu.von)} gesucht und danach gehandelt, wärst du bis ${datum(neu.bis)} <b class="${farbe(neu.danach)}">${besser(neu.danach)}</b> als mit Halten gefahren. Gewürfelte Sätze: ${besser(neu.zufall)}. Das ist nur eine Prüfung${neu.aktien > 1 ? ` mit ${neu.aktien} Aktien` : ''}, kein Beweis.</p>` : ''}
      <svg class="ks-haerte-bild" viewBox="0 0 ${B} ${H}" role="img" aria-label="So liefen die gefundenen Sätze nach ${l.length} früheren Suchen gegen Halten"><line x1="0" x2="${B}" y1="${M}" y2="${M}"/>
        ${l.map((x, i) => `<rect x="${(x0 + i * b + 3).toFixed(1)}" y="${(x.danach > 0 ? M - y(x.danach) : M).toFixed(1)}" width="${(b - 6).toFixed(1)}" height="${Math.max(1, y(Math.abs(x.danach))).toFixed(1)}" fill="${x.danach > 0 ? FARBE[2] : FARBE[1]}"${x.t ? ' opacity=".6"' : ''}><title>${wert(x)}</title></rect><text x="${(x0 + (i + .5) * b).toFixed(1)}" y="${(x.danach > 0 ? M - y(x.danach) - 5 : M + y(-x.danach) + 14).toFixed(1)}">${nf(1, 1).format(x.danach)}</text>`).join('')}</svg>
      <p class="hint">Jeder Balken ist eine frühere Suche, links ${datum(l[0].von)}, rechts ${datum(l[l.length - 1].von)}. Nach oben: In den zwei Monaten danach besser als Halten, nach unten: schlechter, in Prozent. Der kräftige Balken rechts sind die letzten zwei Monate. Ein Tipp auf einen Balken zeigt die Zahlen.</p>`;
  }
  /// Wonach die ähnlichen Zeiten ausgesucht wurden
  function lage() {
    const g = st.lage;
    if (!g) return '';
    const r = x => `${nf(1, 1).format(Math.abs(x))} %`;
    return `<p class="pg-text"><b>Die letzten zwei Monate von ${esc(st.name)}:</b> Der Kurs ist ${Math.abs(g.kurs) < .05 ? 'fast gleich geblieben' : `um ${r(g.kurs)} ${g.kurs > 0 ? 'gestiegen' : 'gefallen'}`}${zahl(g.schnitt) ? ` und liegt ${r(g.schnitt)} ${g.schnitt >= 0 ? 'über' : 'unter'} seinem 200-Tage-Schnitt` : ''}. An einem Tag bewegt er sich meist um rund ${r(g.tag)}, das ist ${g.ruhiger > 66 ? 'unruhiger als sonst' : g.ruhiger < 34 ? 'ruhiger als sonst' : 'ganz normal für ihn'}. <b>Das heißt:</b> Die Suche lernt nur aus den ${nf(0).format(st.zeitraeume)} von ${nf(0).format(st.zeitraeumeAlle)} früheren Zeiträumen, vor denen es am ähnlichsten aussah.</p>`;
  }
  function haertetest(h) {
    if (!h) return '';
    const w = h.wahl || h, z = w.zahlen, u = haerteUrteil(w), g = h.zahlen, kopf = (t, r) => `<div class="panel ks-haerte${u?.klar > 0 ? ' ks-haerte-gut' : ''}"><div class="panel-head"><h2>Härtetest: ${t}</h2><span class="muted">${r}</span></div>`;
    const lauf = h.laeuft ? `Rechnet gerade ${esc(h.laeuft)}, ${nf(0).format(h.anteil * 100)} %` : st.pausiert && w.werte < w.soll ? 'Angehalten, solange die Suche pausiert' : h.ts ? `Zuletzt gerechnet ${wann(h.ts)}` : 'Beginnt gleich';
    if (!z) return `${kopf('Wird gerade gerechnet', lauf)}<p class="pg-text">Der Server stellt für deine Aktien die Uhr ${h.punkte}-mal zurück, sucht nur in der Zeit davor und schaut dann, was danach kam. Die ersten Ergebnisse kommen in ein paar Minuten.</p></div>`;
    return `${kopf(u.kurz, lauf)}
      <div class="ks-haerte-zahlen"><div><b class="${farbe(z.danach)}">${besser(z.danach)}</b><span>als Halten waren die gefundenen Sätze in den zwei Monaten <b>danach</b>, Unsicherheit ± ${pp(z.unsicher)}</span></div>
        <div><b class="${farbe(z.zufall)}">${besser(z.zufall)}</b><span>waren zufällig gewürfelte Sätze</span></div>
        <div><b>${nf(0).format(z.besser)} von ${nf(0).format(w.pruefungen)}</b><span>Prüfungen waren danach besser als Halten</span></div>
        <div><b class="muted">${besser(z.vorher ?? Math.min(z.gelernt, z.zuletzt))}</b><span>standen dieselben Sätze <b>vorher</b> da, das ist die große Zahl unten</span></div></div>
      <p class="pg-text"><b>${u.das}</b></p>${haerteVerlauf(h.verlauf)}
      <p class="hint">Das ist der Schnitt der Aktien im Vergleich, ${w.werte} von ${w.soll} sind gerechnet, je Aktie mit bis zu ${h.punkte} früheren Zeitpunkten, jeweils einen Monat auseinander.${h.wahl && g && h.werte > w.werte ? ` Mit allen ${h.werte} gerechneten Werten, auch Krypto: vorher ${besser(g.vorher)}, danach ${besser(g.danach)}, Unsicherheit ± ${pp(g.unsicher)}.` : ''} Jeder Wert wird einmal am Tag neu gerechnet, dabei ändern sich die Zahlen etwas. Der Test probiert je Profil bis zu ${nf(0).format(h.versuche)} Satzpaare, die Suche oben mehr.</p>
      <details id="ksHaerteEinzel"${$('#ksHaerteEinzel')?.open ? ' open' : ''}><summary>Einzeln je Aktie</summary><div class="table-wrap"><table class="tbl"><thead><tr><th>Aktie</th><th class="r">Vorher gegen Halten</th><th class="r">Danach gegen Halten</th><th class="r">Davon letzte zwei Monate</th><th class="r">Gewürfelt</th><th class="r">Danach besser</th><th class="r">Gerechnet</th></tr></thead><tbody>${h.aktien.map(a => `<tr><td>${esc(a.name)}</td><td class="r muted">${besser(a.vorher ?? NaN)}</td><td class="r ${farbe(a.danach)}">${besser(a.danach)}</td>${zahl(a.letzte) ? `<td class="r ${farbe(a.letzte)}">${besser(a.letzte)}</td>` : '<td class="r muted">–</td>'}<td class="r ${farbe(a.zufall)}">${besser(a.zufall)}</td><td class="r">${a.besser} von ${a.punkte}</td><td class="r muted">${wann(a.ts)}</td></tr>`).join('')}</tbody></table></div><p class="hint">Eine einzelne Aktie hat nur bis zu ${h.punkte} Prüfungen, und benachbarte überschneiden sich. Das ist zu wenig für ein Urteil.</p></details></div>`;
  }
  /// Bekannte Handelsregeln, unverändert auf diese Aktie angewendet
  function bekannte() {
    if (!st.bekannte?.length) return '';
    const s = siegerPaket(st), plus = st.bekannte.filter(x => x.fair > 0).length;
    return `<div class="panel"><div class="panel-head"><h2>Bekannte Handelsregeln bei ${esc(st.name)}</h2><span class="muted">Unverändert, wie man sie aus Büchern kennt</span></div>
      <p class="pg-text">Sie bestehen aus je drei Sätzen. Die Suche probiert daraus auch je einen Kauf- und einen Verkaufssatz, die zusammenpassen. <b>Bekannt heißt nicht sicher:</b> An 1.167 Aktien war seit Ende 2013 keine dieser Regeln verlässlich besser als Halten. In den letzten zwei Monaten waren hier ${plus} von ${st.bekannte.length} besser als Halten.${s ? ` Zum Vergleich der gefundene Kaufsatz: in dieser Zeit ${besser(s.pruefen.fair)}.` : ''}</p>
      <div class="table-wrap"><table class="tbl ks-umbruch ks-bekannt"><thead><tr><th>Regel</th><th>Kaufen, wenn</th><th>Alles verkaufen, wenn</th><th class="r">Letzte zwei Monate gegen Halten</th><th class="r">Ähnliche Zeiten davor</th><th></th></tr></thead><tbody>${st.bekannte.map((x, i) => `<tr><td><b>${esc(x.name)}</b><div class="sub">${esc(x.info)}</div></td>
        ${[[x.kaufAb, x.kauf], [x.verkaufAb, x.verkauf]].map(([r, l]) => `<td>${REGEL[r]}:<ol class="ks-saetze">${l.map(t => `<li>${esc(t)}</li>`).join('')}</ol></td>`).join('')}
        <td class="r ${farbe(x.fair)}">${besser(x.fair)}<div class="sub">${anzahl(x.kaeufe, 'Kauf', 'Käufe')}</div></td><td class="r muted">${besser(x.gelernt)}</td><td>${kann('paketagent') ? `<button type="button" class="btn small ghost" data-agent="b${i}" data-fk="ksB${i}">Als Agent</button>` : ''}</td></tr>`).join('')}</tbody></table></div></div>`;
  }
  /// Fenster „Als Agent anlegen“. welches = Nummer des Profils oder b + Nummer der bekannten Regel. Angelegt wird genau das Paket, das gerade auf der Seite steht.
  function agentAnlegen(welches) {
    const b = welches[0] === 'b' ? st.bekannte[+welches.slice(1)] : null, q = b || st.profile[+welches]?.paket;
    if (!q) return;
    const { symbol, name } = st, frei = S.available ?? S.cash ?? 0, roh = q.roh, saetzeVon = l => l.map(x => `<li>${esc(x.text ?? x)}</li>`).join(''), pf = b ? b.fair : q.pruefen.fair;
    modal(`<h2>Agent für ${esc(name)} anlegen</h2>
      <p><b>Kaufen, wenn${wenn(q.kaufAb, q.kauf)}:</b></p><ol class="ks-saetze${q.kauf.length === 1 ? ' einer' : ''}">${saetzeVon(q.kauf)}</ol>
      <p><b>Alles verkaufen, wenn${wenn(q.verkaufAb, q.verkauf)}:</b></p><ol class="ks-saetze${q.verkauf.length === 1 ? ' einer' : ''}">${saetzeVon(q.verkauf)}</ol>
      <p class="muted">${esc(q.betrag)}</p>
      <label class="field"><span>Wie viel Geld bekommt er?</span><div class="input-row"><input id="kaTopf" type="text" inputmode="decimal" value="${inNum(Math.floor(Math.max(0, Math.min(10000, frei))))}"><span class="unit">${esc(cs(base()))}</span></div>
        <small class="hint">Verfügbar sind ${money(frei)}. <b id="kaJe"></b></small></label>
      <label class="field"><span>Darf er selbst handeln?</span><select id="kaModus"><option value="ask">Nur vorschlagen – du bestätigst jeden Handel</option><option value="auto">Selbst handeln – ohne Rückfrage</option></select></label>
      <p class="warn"><b>Vorsicht:</b> ${b ? 'Diese Regel war im Test an 1.167 Aktien nicht verlässlich besser als Halten.' : 'Gefundene Sätze waren im Härtetest danach nicht besser als gewürfelte.'} In den letzten zwei Monaten: ${besser(pf)} als Halten. Lass ihn am besten nur vorschlagen.</p>
      <p class="hint">Er schaut alle vier Stunden nach, genau wie die Suche.</p>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="kaOk">Agent anlegen</button></div>`);
    const je = () => { const t = parseNum($('#kaTopf').value); $('#kaJe').textContent = t > 0 ? `Je Kauf ${money(t * roh.teil)}.` : ''; };
    $('#kaTopf').oninput = je; je();
    $('#kaOk').onclick = async () => {
      const topf = parseNum($('#kaTopf').value), modus = $('#kaModus').value;
      if (!(topf > 0)) return toast('Betrag fehlt', 'Trag ein, wie viel Geld der Agent bekommt', 'err');
      if (modus === 'auto' && !await fragen('Diese Sätze waren im Test nicht verlässlich besser als Halten, und der Agent handelt dann ohne Rückfrage. Treffen die Kaufsätze gerade zu, kauft er in den nächsten Minuten. Wirklich so?')) return;
      try {
        const r = await api.post('/api/kaufsuche/agent', { symbol, paket: roh, topf, modus });
        closeModal(); await refresh();
        toast(`Agent für ${r.name} angelegt`, 'Er steht unter „Eigene Fonds“ bei den laufenden Agenten.', 'ok');
      } catch (e) { toast('Nicht angelegt', e.message, 'err'); }
    };
  }
  const fondsKnopf = () => (kann('paketfonds') ? '<button type="button" class="btn" data-fondsneu data-fk="ksFonds">Als Fonds anlegen</button>' : '');
  /// Fenster „Als Fonds anlegen“: je Aktie das beste Satzpaar, so wie es beim Öffnen auf der Seite steht. Fonds und Agenten entstehen in einem Schritt.
  function fondsAnlegen() {
    const alle = verglichen(), l = alle.filter(a => a.bereit && siegerPaket(a)).map(a => ({ symbol: a.symbol, name: a.name, profil: a.profile[a.sieger].name, von: a.lernVon, q: siegerPaket(a) })), fehlt = alle.filter(a => !l.some(x => x.symbol === a.symbol));
    if (!l.length) return toast('Noch nichts gefunden', 'Warte, bis die Suche für eine Aktie einen Kaufsatz hat.', 'err');
    const frei = Math.max(0, S.available ?? S.cash ?? 0), urteil = haerteUrteil(alles.haerte?.wahl || alles.haerte);
    modal(`<h2>Als Fonds anlegen</h2>
      <p>Der Fonds bekommt für jede Aktie einen eigenen Agenten. Der kauft und verkauft genau nach diesen Sätzen.</p>
      <div class="kf-liste">${l.map((x, i) => `<label class="kf-aktie"><input type="checkbox" data-kf="${i}" checked><span><b>${esc(x.name)}</b> <span class="${farbe(x.q.wert)}">${besser(x.q.wert)}</span> <span class="muted">als Halten, mindestens</span>
        <small>Kaufen, wenn${wenn(x.q.kaufAb, x.q.kauf)}: ${x.q.kauf.map(s => esc(s.text)).join('; ')}</small><small>Alles verkaufen, wenn${wenn(x.q.verkaufAb, x.q.verkauf)}: ${x.q.verkauf.map(s => esc(s.text)).join('; ')}</small></span></label>`).join('')}</div>
      ${fehlt.length ? `<p class="muted">Noch ohne Kaufsatz und deshalb nicht dabei: ${fehlt.map(x => esc(x.name)).join(', ')}.</p>` : ''}
      <label class="field"><span>Wie viel Geld bekommt der Fonds?</span><div class="input-row"><input id="kfGeld" type="text" inputmode="decimal" value="${inNum(Math.floor(Math.min(10000, frei)))}"><span class="unit">${esc(cs(base()))}</span></div>
        <small class="hint">Verfügbar sind ${money(frei)}. <b id="kfJe"></b></small></label>
      <label class="field"><span>Dürfen die Agenten selbst handeln?</span><select id="kfModus"><option value="ask">Nur vorschlagen – du bestätigst jeden Handel</option><option value="auto">Selbst handeln – ohne Rückfrage</option></select></label>
      <p class="warn"><b>Vorsicht:</b> Die Sätze wurden nach genau diesen Zahlen ausgesucht, sie sagen wenig über später.${urteil ? ` Härtetest: ${esc(urteil.kurz)}.` : ''} Lass die Agenten am besten nur vorschlagen.</p>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="kfOk"></button></div>`);
    const an = () => $$('#modal [data-kf]').filter(x => x.checked).map(x => l[+x.dataset.kf]);
    const je = () => {
      const n = an().length, t = parseNum($('#kfGeld').value);
      $('#kfJe').textContent = n && t > 0 ? `Je Aktie ${money(t / n)}, gleich verteilt.` : '';
      $('#kfOk').textContent = n ? `Fonds mit ${anzahl(n, 'Agent', 'Agenten')} anlegen` : 'Wähle eine Aktie'; $('#kfOk').disabled = !n;
    };
    $('#kfGeld').oninput = je; $$('#modal [data-kf]').forEach(x => (x.onchange = je)); je();
    $('#kfOk').onclick = async () => {
      const w = an(), betrag = parseNum($('#kfGeld').value), modus = $('#kfModus').value, knopf = $('#kfOk');
      if (!(betrag > 0)) return toast('Betrag fehlt', 'Trag ein, wie viel Geld der Fonds bekommt', 'err');
      if (modus === 'auto' && !await fragen(`${anzahl(w.length, 'Agent handelt', 'Agenten handeln')} dann ohne Rückfrage. Trifft ein Kaufsatz gerade zu, wird in den nächsten Minuten gekauft. Wirklich so?`)) return;
      const teil = t => ({ ertrag: t.ertrag, fair: t.fair, kaeufe: (t.handel || []).filter(h => h.kauf).length, verkaeufe: (t.handel || []).filter(h => !h.kauf).length });
      knopf.disabled = true;      // sonst legt ein Doppelklick zwei Fonds an
      try {
        const r = await api.post('/api/kaufsuche/fonds', { betrag, modus, von: Math.min(...w.map(x => x.von)), bis: alles.jetzt ?? Date.now() / 1000, papiere: w.map(x => ({ symbol: x.symbol, name: x.name, profil: x.profil, paket: x.q.roh, lernen: teil(x.q.lernen), pruefen: teil(x.q.pruefen) })) });
        closeModal(); await refresh();
        toast(`${r.name} läuft`, `${anzahl(r.agenten, 'Agent', 'Agenten')}, je Aktie ${money(r.jeAktie)}`, 'ok');
        window.fondsOeffnen?.(r.id);
      } catch (e) { knopf.disabled = false; toast('Nicht angelegt', e.message, 'err'); }
    };
  }
  /// Zähler und gefundene Pakete verwerfen, für die gezeigte Aktie oder alle
  function nullen() {
    const { symbol, name } = st;
    modal(`<h2>Suche zurücksetzen?</h2><p>Alle Zähler und die gefundenen Sätze werden gelöscht, die Suche fängt bei null an. <b>Das lässt sich nicht rückgängig machen.</b></p>
      <p class="muted">Deine Auswahl, schon angelegte Agenten und dein Depot bleiben.${haelt() ? ' Die Suche ist gerade pausiert und bleibt es auch.' : ''}</p>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn ghost" data-null="*">Alle Aktien</button><button class="btn" data-null="${esc(symbol)}">Nur ${esc(name)}</button></div>`);
    $$('#modal [data-null]').forEach(b => (b.onclick = async () => {
      try { await api.post('/api/kaufsuche/zuruecksetzen', { symbol: b.dataset.null }); closeModal(); toast('Zurückgesetzt', b.dataset.null === '*' ? 'Alle Aktien fangen bei null an' : `${name} fängt bei null an`, 'ok'); for (const t of [2000, 5000]) setTimeout(holen, t); }
      catch (e) { toast('Nicht zurückgesetzt', e.message, 'err'); }
    }));
  }
  const STELLE = ['Kaufsatz', 'Verkaufssatz', 'Betrag je Kauf', 'Pause', 'Beide Sätze zugleich', 'Zwei neue Satzarten zugleich', 'Alle Einstellungen zusammen', 'Optimalbereich'];
  /// Kauf- und Verkaufssatz und darunter dieselben Sätze eine Stufe daneben. Der andere bleibt jeweils gleich.
  function varianten() {
    if (!st.varianten?.length || nummer() !== st.sieger) return '';
    return `<div class="panel"><div class="panel-head"><h2>Dieselben Sätze, leicht abgewandelt</h2><span class="muted">Immer nur einer der beiden Sätze geändert</span></div>
      <p class="pg-text">Fett steht der gefundene Satz, darunter dieselbe Regel mit etwas anderen Zahlen. <b>Bleiben die Ergebnisse ähnlich, ist der Satz verlässlicher.</b> Bricht eines ein, war die genaue Zahl wohl nur Glück.</p>
      <div class="table-wrap"><table class="tbl ks-umbruch"><thead><tr><th>Satz</th><th></th><th class="r">Letzte zwei Monate</th><th class="r">Ähnliche Zeiten davor</th></tr></thead><tbody>${st.varianten.map(v => v.zeilen.map((x, i) => `<tr class="${i ? 'ks-neben' : 'ks-kern'}"><td>${i ? '' : STELLE[v.stelle]}</td><td>${esc(x.text)}</td><td class="r ${farbe(x.fair)}">${besser(x.fair)}</td><td class="r muted">${besser(x.gelernt)}</td></tr>`).join('')).join('')}</tbody></table></div></div>`;
  }

  /* ───────── Alle Werte ───────── */
  /// Das beste Paket jeder Aktie an den zwei Prüfmonaten: Erst viele Aktien zeigen, ob die Suche etwas kann oder bei einer nur Glück hatte.
  function alleWerte() {
    const l = st.uebersicht, da = l.filter(x => zahl(x.fair)), schnitt = f => da.reduce((s, x) => s + f(x), 0) / da.length, plus = da.filter(x => x.wert >= .05).length;
    const z = (x, t = p1(x)) => `<td class="r ${farbe(x)}">${t}</td>`;
    return `<div class="panel"><div class="panel-head"><h2>Alle deine Werte</h2><span class="muted">Klick auf eine Zeile nimmt die Aktie in den Vergleich</span></div>
      ${da.length > 1 ? `<p class="pg-text">Bei <b>${plus} von ${da.length}</b> Werten gibt es einen Kaufsatz, der in den ähnlichen Zeiten davor und in den letzten zwei Monaten besser war als Halten. Danach wird gesucht, fast überall ein Plus ist deshalb normal und kein Beweis.${da.length < l.length ? ` ${l.length - da.length} Werte ${ruht() ? 'fehlen noch' : 'kommen noch dran'}.` : ''}</p>` : ''}
      <div class="table-wrap"><table class="tbl"><thead><tr><th>Wert</th><th>Bestes Profil</th><th class="r">Kurs</th><th class="r">Ertrag</th><th class="r">In beiden Zeiten mindestens</th><th class="r">Letzte zwei Monate</th><th class="r">Ähnliche Zeiten davor</th><th class="r">Käufe / Verkäufe</th><th>Gerade</th></tr></thead><tbody>
        ${l.map(x => `<tr class="click${auswahl().some(y => y.symbol === x.symbol) ? ' pg-an' : ''}" data-dazu="${esc(x.symbol)}" data-name="${esc(x.name)}"><td><button type="button" class="pg-link" data-fk="alle-${esc(x.symbol)}">${esc(x.name)}</button></td>${
          zahl(x.fair) ? `<td>${esc(x.profil)}</td>${z(x.halten)}${z(x.ertrag)}${z(x.wert, `<b>${besser(x.wert)}</b>`)}${z(x.fair, besser(x.fair))}<td class="r muted">${besser(x.gelernt)}</td><td class="r">${x.kaeufe} / ${x.verkaeufe}</td><td>${signal(x.jetzt)}</td>` : `<td colspan="8" class="muted">${esc(x.hinweis || (x.fertig ? 'fertig, nichts gefunden' : ruht() ? 'noch nichts gefunden, Suche pausiert' : 'kommt noch dran'))}</td>`}</tr>`).join('')}</tbody>
        ${da.length > 1 ? `<tfoot><tr><td><b>Schnitt</b></td><td></td>${z(schnitt(x => x.halten))}${z(schnitt(x => x.ertrag))}<td></td>${z(schnitt(x => x.fair), besser(schnitt(x => x.fair)))}<td class="r muted">${besser(schnitt(x => x.gelernt))}</td><td></td><td></td></tr></tfoot>` : ''}</table></div></div>`;
  }
  function ende() {
    return `<p class="hint">Gelernt aus ähnlichen Zeiten zwischen dem ${datum(st.lernVon)} und dem ${datum(st.lernBis)}. ${st.feinAb ? `4-Stunden-Kurse gibt es erst ab ${datum(st.feinAb)}, davor sind es Tageskurse.` : 'Für dieses Papier gibt es nur Tageskurse.'}
      Ein Kaufsatz zählt nur, wenn er in mindestens der Hälfte aller Zeiträume kauft und auch der Verkaufssatz gebraucht wird. Dein Depot bleibt unberührt. Dividenden zählen nicht mit.</p>`;
  }

  /* ───────── Kreis: was man besitzt ───────── */
  /// Je Wert ein Stück, dieselbe Münze in Euro und Dollar zusammen. Kleine Werte und das freie Geld bekommen ein eigenes Stück.
  function besitz() {
    const liste = depotEintraege().filter(e => e.wert > 0).sort((a, b) => b.wert - a.wert).map(e => ({ ...e, sym: e.teile[0].symbol }));
    const summe = S.total, vorn = liste.length > SICHTBAR + 1 ? liste.slice(0, SICHTBAR) : liste, rest = liste.slice(vorn.length);
    const teile = vorn.map((e, i) => ({ id: e.sym, name: e.name, wert: e.wert, farbe: FARBE[i] }));
    if (rest.length) teile.push({ id: '_rest', name: `${rest.length} weitere Werte`, wert: rest.reduce((s, e) => s + e.wert, 0), farbe: '#6b7685' });
    if (S.cash > 0) teile.push({ id: '_geld', name: 'Freies Geld', wert: S.cash, farbe: '#aab4c0' });
    return { liste, teile, summe, vorn: vorn.length };
  }
  function kreis() {
    const b = besitz(), R = 100, r = 64;
    if (stueck && !b.teile.some(t => t.id === stueck)) stueck = null;
    let w = -Math.PI / 2;
    const punkt = (rad, a) => `${(rad * Math.cos(a)).toFixed(2)} ${(rad * Math.sin(a)).toFixed(2)}`;
    const stuecke = b.teile.map((t, i) => {
      const a = w, voll = Math.min(.99999, t.wert / b.summe) * 2 * Math.PI, e = w += voll, gross = voll > Math.PI ? 1 : 0, m = (a + e) / 2;
      const text = `${t.name}: ${money(t.wert)}, ${nf(1, 1).format(t.wert / b.summe * 100)} %`;
      return `<g class="pg-stueck${stueck === t.id ? ' on' : stueck ? ' blass' : ''}" data-stueck="${esc(t.id)}"><title>${esc(text)}</title>
        <path d="M${punkt(R, a)}A${R} ${R} 0 ${gross} 1 ${punkt(R, e)}L${punkt(r, e)}A${r} ${r} 0 ${gross} 0 ${punkt(r, a)}Z" fill="${t.farbe}"/>${voll > .22 ? `<text x="${(82 * Math.cos(m)).toFixed(1)}" y="${(82 * Math.sin(m) + 4).toFixed(1)}">${i + 1}</text>` : ''}</g>`;
    }).join('');
    const an = b.teile.find(t => t.id === stueck), nr = new Map(b.teile.map((t, i) => [t.id, i]));
    const marke = id => { const i = nr.get(id); return i === undefined ? '' : `<span class="pg-nr" style="background:${b.teile[i].farbe}">${i + 1}</span>`; };
    const zeilen = (alle ? b.liste : b.liste.slice(0, b.vorn)).map(e => `<tr class="click${stueck === e.sym ? ' pg-an' : ''}" data-zeile="${esc(e.sym)}">
      <td>${marke(e.sym)}<button type="button" class="pg-link name" data-sym="${esc(e.sym)}" title="Kursseite öffnen">${esc(e.name)}</button></td><td class="r">${money(e.wert)}</td><td class="r">${nf(1, 1).format(e.wert / b.summe * 100)} %</td>
      <td class="r ${cls(e.gv)}">${signed(e.gv)}<div class="sub">${p1(e.gvPct)}</div></td><td class="r ${cls(e.heutePct || 0)}">${p1(e.heutePct)}</td></tr>`).join('');
    const mehr = b.liste.length - b.vorn, restTeil = b.teile.find(t => t.id === '_rest');
    const summenzeile = (id, n, w) => `<tr class="click${stueck === id ? ' pg-an' : ''}" data-zeile="${id}"><td>${marke(id)}${n}</td><td class="r">${money(w)}</td><td class="r">${nf(1, 1).format(w / b.summe * 100)} %</td><td></td><td></td></tr>`;
    return `<div class="panel"><div class="panel-head"><h2>Was du besitzt</h2><span class="muted">${b.liste.length} ${b.liste.length === 1 ? 'Wert' : 'Werte'} und freies Geld</span></div>
      <div class="pg-besitz"><svg class="pg-kreis" viewBox="-104 -104 208 208" role="img" aria-label="Kreisdiagramm deines Depots, die Zahlen stehen in der Tabelle daneben">${stuecke}
        <text class="mitte klein" y="-14">${esc(an ? (an.name.length > 18 ? an.name.slice(0, 17) + '…' : an.name) : 'Gesamtwert')}</text><text class="mitte" y="6">${eur(an ? an.wert : b.summe)}</text>
        <text class="mitte klein" y="23">${an ? `${nf(1, 1).format(an.wert / b.summe * 100)} % vom Depot` : `${p1(S.pnlPct)} seit Beginn`}</text></svg>
      <div class="table-wrap"><table class="tbl"><thead><tr><th>Wert</th><th class="r">Jetzt</th><th class="r">Anteil</th><th class="r">Seit Kauf</th><th class="r">Heute</th></tr></thead>
        <tbody>${zeilen}${restTeil && !alle ? summenzeile('_rest', esc(restTeil.name), restTeil.wert) : ''}${S.cash > 0 ? summenzeile('_geld', 'Freies Geld', S.cash) : ''}</tbody></table>
        ${mehr > 0 ? `<button type="button" class="btn ghost small" id="pgAlle" data-fk="pgAlle">${alle ? 'Weniger zeigen' : `Alle ${b.liste.length} Werte zeigen`}</button>` : ''}</div></div></div>`;
  }

  /* ───────── Seite ───────── */
  const setzen = (id, html) => depotSetzen($(id), html);   // behält beim Neuzeichnen den Platz der Tastatur (depot.js)
  /// Ladebalken der gezeigten Aktie: alle Profile zusammen. Er läuft im selben Takt vom vorigen zum neuen echten Stand (so oft fragt die Seite nach) und rät nie voraus.
  let lade = null, ladeBild = 0;
  const RUHIG = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
  function ladebalken(da) {
    const box = $('#ksLade');
    box.hidden = !da;
    if (!da) { cancelAnimationFrame(ladeBild); lade = null; return; }
    // Profile, die schon fertig sind, bremsen den Balken nicht
    const offene = st.laufend.filter(x => !x.fertig), aktiv = offene.length ? offene : st.laufend, ziel = fertigJetzt() ? 1 : aktiv.reduce((a, l) => a + l.anteil, 0) / aktiv.length, gesamt = st.jeSuche * aktiv.length, fertig = fertigJetzt(), still = ruht() || fertig;
    box.classList.toggle('aus', still);
    $('#ksLadeText').textContent = fertig ? `${st.name} ist durchsucht, nichts Besseres mehr gefunden` : still ? `Pausiert bei ${st.name}` : `der laufenden Suche für ${st.name} geschafft`;
    $('#ksRest').textContent = fertig ? `Von selbst aufgehört ${wann(st.fertig)}` : still || !st.sucheDauer ? 'Bei 100 % beginnt eine frische Suche, das Beste bleibt' : `Frische Suche in etwa ${Math.max(1, Math.round((1 - ziel) * st.sucheDauer / 60))} Min, das Beste bleibt`;
    const malen = p => {
      $('#ksBahn').style.setProperty('--p', `${(p * 100).toFixed(3)}%`);
      $('#ksProzent').textContent = `${nf(1).format(p * 100)} %`;
      $('#ksZaehler').textContent = fertig ? `${nf(0).format(st.versuche.reduce((a, b) => a + b, 0))} Satzpaare probiert` : `${nf(0).format(Math.round(p * gesamt))} von ${nf(0).format(gesamt)} Satzpaaren`;
    };
    $('#ksBahn').setAttribute('aria-valuenow', Math.round(ziel * 100));
    if (lade?.symbol === st.symbol && lade.ziel === ziel && lade.still === still) return;
    // Andere Aktie, frische Suche oder zurückgesetzt: gleich dorthin springen statt rückwärts zu laufen
    const von = lade?.symbol === st.symbol && lade.p <= ziel ? lade.p : ziel, l = lade = { symbol: st.symbol, ziel, still, p: von }, start = performance.now();
    cancelAnimationFrame(ladeBild);
    if (RUHIG || still || von === ziel) { l.p = ziel; malen(ziel); return; }
    const schritt = jetzt => {
      if (lade !== l || !offen) return;
      const t = Math.min(1, Math.max(0, (jetzt - start) / TAKT));
      malen(l.p = von + (ziel - von) * t);
      if (t < 1) ladeBild = requestAnimationFrame(schritt);
    };
    malen(von); ladeBild = requestAnimationFrame(schritt);
  }
  function zeichnen() {
    if (!S?.initialized) return;
    if (!$('#ksChips')) ziel().innerHTML = rahmen();
    const da = !!st?.bereit && Array.isArray(st.laufend) && 'sieger' in st, l = alles ? auswahl() : [], summe = (alles?.aktien || []).flatMap(x => x.versuche || []).reduce((a, b) => a + b, 0);
    setzen('#ksTitel', l.length ? `Kaufsätze Bruteforce: ${l.length > 1 ? `${l.length} Aktien` : esc(l[0].name)}` : 'Kaufsätze Bruteforce');
    setzen('#ksLive', summe ? `<i${ruht() ? ' class="aus"' : ''}></i>${haelt() ? 'Pausiert' : beendet() ? 'Fertig' : 'Läuft'} · ${nf(0).format(summe)} Satzpaare probiert${!beendet() && alles.fertigZahl ? ` · ${alles.fertigZahl} von ${alles.werteZahl} Aktien fertig` : ''}` : '');
    setzen('#ksText', da ? `Tippe die Aktien an, die du vergleichen willst, höchstens ${hoechstens()}. ${haelt() ? '<b>Die Suche ist pausiert.</b> Was schon gefunden wurde, bleibt.' : beendet() ? '<b>Die Suche ist fertig und hat von selbst aufgehört</b>, es kam nichts Besseres mehr. „Nochmal suchen“ probiert für die ausgewählten Aktien weiter.' : st.tempo ? `${st.instanzen} Instanzen, eine je Aktie und Profil, rechnen gleichzeitig und ohne Unterbrechung rund ${nf(0).format(Math.round(st.tempo / 1000) * 1000)} Satzpaare je Sekunde, jedes ein Kaufsatz mit einem Verkaufssatz${st.satzarten ? ` aus ${st.satzarten} Satzarten` : ''}. <b>Beide müssen zusammenpassen</b>: nach einem Rückgang kaufen und bei der Erholung verkaufen, oder im Anstieg kaufen und verkaufen, wenn er bricht.` : ''} Gelernt wird aus den letzten 10 Jahren <b>ohne die letzten zwei Monate</b>, und zwar nur aus Zeiten, vor denen sich der Kurs ähnlich entwickelt hatte wie zuletzt. Dann zählt mit, wie es in genau diesen zwei Monaten lief.`
      : `<span class="${fehler ? 'neg' : ''}">${esc(fehler || st?.hinweis || 'Wird geladen …')}</span>`);
    const knopf = $('#ksPause'); knopf.hidden = !alles?.aktien; knopf.textContent = haelt() ? '▶ Weitersuchen' : beendet() ? '▶ Nochmal suchen' : '⏸ Pausieren';
    $('#ksNull').hidden = !da || !kann('paketagent');
    ladebalken(da); setzen('#ksHaerte', da ? haertetest(alles.haerte) : '');
    setzen('#ksChips', chips()); setzen('#ksBesitz', kreis());
    if (!$('#ksVbild .chart-tip:not(.hidden)')) { setzen('#ksVergleich', l.length > 1 ? vergleich() : ''); vergleichBild(); }
    if (!da) { for (const x of ['#ksSatz', '#ksVarianten', '#ksBekannt', '#ksProfile', '#ksLauf', '#ksAlle', '#ksEnde']) setzen(x, ''); return; }
    setzen('#ksVarianten', varianten()); setzen('#ksBekannt', bekannte()); setzen('#ksProfile', profile()); setzen('#ksLauf', lauf());
    // Wer gerade mit der Maus im Bild steht, soll seine Stelle nicht verlieren.
    if (!$('#ksBild .chart-tip:not(.hidden)')) { setzen('#ksSatz', satzTafel()); bild(); }
    setzen('#ksAlle', alleWerte()); setzen('#ksEnde', ende());
  }
  ziel().addEventListener('input', e => { if (e.target.id === 'ksSuche') suchen(e.target.value); });
  ziel().addEventListener('keydown', e => { if (e.target.id === 'ksSuche' && e.key === 'Enter') { e.preventDefault(); $('#ksTreffer button')?.click(); } });
  ziel().addEventListener('click', e => {
    const n = q => e.target.closest(q), a = n('[data-aktie]'), d = n('[data-dazu]'), f = n('[data-fokus]'), b = n('[data-pg]'), sym = n('[data-sym]'), t = n('[data-stueck], [data-zeile]');
    if (n('#ksPause')) pausieren();
    else if (n('#ksNull')) nullen();
    else if (n('[data-fondsneu]')) fondsAnlegen();
    else if (n('[data-agent]')) agentAnlegen(n('[data-agent]').dataset.agent);
    else if (a) waehlen(a.dataset.aktie, a.dataset.name, !!n('#ksTreffer'));
    else if (d) waehlen(d.dataset.dazu, d.dataset.name, true);
    else if (f) { fokus = f.dataset.fokus; wahl = -1; sicht(); zeichnen(); $('#ksSatz').scrollIntoView?.({ behavior: 'smooth', block: 'start' }); }
    else if (b) { wahl = +b.dataset.pg; zeichnen(); }
    else if (sym) openSymbol(sym.dataset.sym);
    else if (n('#pgAlle')) { alle = !alle; zeichnen(); }
    else if (t) { const id = t.dataset.stueck || t.dataset.zeile; stueck = stueck === id ? null : id; zeichnen(); }
  });

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      const neu = await api.get('/api/kaufsuche');
      alles = neu.aktien ? neu : { aktien: alles?.aktien, uebersicht: alles?.uebersicht, andere: alles?.andere, hinweis: neu.hinweis };
      if (wunsch && (Date.now() > wunsch.bis || wunsch.liste.map(x => x.symbol).join() === (alles.aktien || []).map(x => x.symbol).join())) wunsch = null;
      if (pause && (Date.now() > pause.bis || pause.an === !!alles.pausiert)) pause = null;
      fehler = ''; sicht();
    }
    catch (e) { if (!st) fehler = e.message; }   // mit einem alten Stand einfach weiter, es kommt gleich der nächste Versuch
    finally { holt = false; }
    if (offen) zeichnen();
  }
  let breite = 0;
  window.addEventListener('resize', () => { clearTimeout(breite); breite = setTimeout(() => { if (offen) zeichnen(); }, 200); });
  window.kaufsucheAnzeigen = v => {
    const reiter = $('#tabs [data-view=kaufsuche]');
    if (!reiter || !kann('kaufsuche') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'kaufsuche';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { lade = null; zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, TAKT); }
  };
})();
