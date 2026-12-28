'use strict';
/* Börsenspiel – Reiter „Live KI Kaufsätze“ (Services/Boerse/BoersenKaufsuche.cs): Für bis zu sechs gewählte Aktien, nebeneinander verglichen, probieren fünf Profile auf dem Server ohne Pause
   massenhaft Kaufsätze aus. Gelernt wird aus zehn Jahren ohne die letzten zwei Monate, geprüft an diesen zwei Monaten im 4-Stunden-Takt.
   Die Seite zeigt nur den Stand und holt ihn alle zehn Sekunden neu; einen Schalter gibt es absichtlich nicht. Farben sind für Farbenblinde geprüft. */
(() => {
  const FARBE = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'];
  const TAG = 86400, SICHTBAR = 7;
  /// alles = Antwort des Servers. st = dasselbe mit den Werten der Aktie, deren Einzelheiten unten stehen (fokus). wunsch = neue Auswahl, bis der Server sie zeigt.
  let alles = null, wunsch = null, fokus = '', st = null, offen = false, holt = false, uhr = 0, fehler = '', wahl = +(localStorage.getItem('boerse-kaufsuche-profil') || 2), satz = '', stueck = null, alle = false, suchUhr = 0, suchNr = 0;
  const ziel = () => $('#v-kaufsuche'), zahl = Number.isFinite;
  const eur = x => money(x, base(), 0), p1 = x => (zahl(x) ? `${x > 0.049 ? '+' : ''}${nf(1, 1).format(x)} %` : '–'), punkte = x => `${x > 0.049 ? '+' : ''}${nf(1, 1).format(Math.abs(x) < .05 ? 0 : x)}`, farbe = x => (Math.abs(x) < .05 ? '' : cls(x));
  const datum = ts => new Date(ts * 1000).toLocaleDateString('de-DE');
  const wann = ts => { const s = Math.max(0, st.jetzt - ts); return s < 90 ? 'gerade eben' : s < 5400 ? `vor ${Math.round(s / 60)} Min` : s < 2 * TAG ? `vor ${Math.round(s / 3600)} Std` : `vor ${Math.round(s / TAG)} Tagen`; };
  const profilJetzt = () => st.profile[wahl], satzJetzt = () => profilJetzt().saetze.find(x => x.text === satz) || profilJetzt().saetze[0];

  /* ───────── Aktie wählen ───────── */
  /// Steht einmal fest da und wird nicht neu gezeichnet, sonst verlöre man beim Tippen alle zehn Sekunden das Feld.
  const rahmen = () => `<div class="panel"><div class="panel-head"><h2 id="ksTitel">Live KI Kaufsätze</h2><span class="pg-live" id="ksLive" role="status"></span></div>
      <p class="pg-text" id="ksText"></p>
      <div class="ks-wahl"><label class="field" style="position:relative"><span>Aktie dazunehmen</span><input id="ksSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="ksTreffer" class="ks-treffer"></div></label>
        <div class="chips ks-chips" id="ksChips"></div></div></div>
      <div id="ksVergleich"></div>      <div id="ksProfile"></div><div id="ksLauf"></div><div id="ksSatz"></div><div id="ksListe"></div><div id="ksSuchen"></div><div id="ksAlle"></div><div id="ksEnde"></div><div id="ksBesitz"></div>`;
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
    if (bleibt || !drin) { fokus = symbol; satz = ''; }
    if (drin && bleibt) { sicht(); zeichnen(); return; }
    if (drin && vorher.length === 1) return toast('Live KI Kaufsätze', 'Eine Aktie muss ausgewählt bleiben. Nimm erst eine andere dazu.', 'err');
    if (!drin && vorher.length >= hoechstens()) return toast('Live KI Kaufsätze', `Höchstens ${hoechstens()} Aktien nebeneinander. Nimm erst eine heraus.`, 'err');
    const liste = drin ? vorher.filter(x => x.symbol !== symbol) : [...vorher, { symbol, name }], meiner = wunsch = { liste, bis: Date.now() + 30000 };
    sicht(); zeichnen();
    try { await api.post('/api/kaufsuche/aktie', { aktien: liste }); for (const t of [2000, 5000, 8000]) setTimeout(holen, t); }
    catch (e) { if (wunsch === meiner) wunsch = null; sicht(); zeichnen(); toast('Live KI Kaufsätze', e.message, 'err'); }
  }
  /// Setzt st auf die Aktie im Fokus. Eine gerade erst gewählte hat noch keine Zahlen.
  function sicht() {
    if (!alles) { st = null; return; }
    const l = auswahl();
    if (!l.some(x => x.symbol === fokus)) { fokus = l[0]?.symbol || ''; satz = ''; }
    const a = (alles.aktien || []).find(x => x.symbol === fokus) || { ...l.find(x => x.symbol === fokus), bereit: false, hinweis: alles.hinweis || 'Die Kurse werden geholt.' };
    st = { ...alles, ...a };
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
  const kursPlus = a => a.profile.find(p => p.saetze.length)?.saetze[0].pruefen.halten ?? (a.kurve.at(-1)[1] / a.kurve[0][1] - 1) * 100;
  function vergleich() {
    const l = verglichen(), da = l.filter(a => a.bereit), namen = da[0]?.profile || [];
    const zelle = (a, i, beste) => {
      const b = a.profile[i].saetze[0];
      if (!b) return '<td class="muted">sucht noch</td>';
      const k = b.pruefen.kaeufe.length;
      return `<td class="${a.symbol === fokus && i === wahl ? 'ks-hier' : ''}"><button type="button" class="ks-zelle" data-fokus="${esc(a.symbol)}" data-profil="${i}" data-fk="vg-${i}-${esc(a.symbol)}">
        <span>${k ? `<b class="${farbe(b.pruefen.fair)}">${punkte(b.pruefen.fair)} Punkte</b>` : '<b class="muted">kein Kauf</b>'}${beste === a ? ' <span class="ks-beste">am besten</span>' : ''}</span>
        <span>${esc(b.text)}</span><small class="muted">${k ? `Ertrag ${p1(b.pruefen.ertrag)}, ${k} ${k === 1 ? 'Kauf' : 'Käufe'}` : 'traf in zwei Monaten nie zu'}${b.jetzt ? ' · <span class="ks-jetzt">trifft jetzt zu</span>' : ''}</small></button></td>`;
    };
    return `<div class="panel"><div class="panel-head"><h2>${l.length} Aktien im Vergleich</h2><span class="muted">Geprüft an den letzten zwei Monaten</span></div>
      ${da.length ? `<div class="chart ks-vbild" id="ksVbild"></div><p class="hint">Kurs in Prozent, gerechnet ab dem ersten möglichen Kauf zu Beginn der zwei Monate.</p>` : ''}
      <div class="table-wrap"><table class="tbl ks-vergleich"><thead><tr><th>Profil</th>${l.map(a => `<th><span class="ks-punkt" style="background:${a.farbe}"></span>${esc(a.name)}<div class="sub">${a.bereit ? `Kurs <span class="${farbe(kursPlus(a))}">${p1(kursPlus(a))}</span>` : esc(a.hinweis)}</div></th>`).join('')}</tr></thead><tbody>
        ${namen.map((p, i) => {
          const mit = da.filter(a => a.profile[i].saetze[0]?.pruefen.kaeufe.length), fair = a => a.profile[i].saetze[0].pruefen.fair, beste = mit.length > 1 ? mit.reduce((x, y) => (fair(y) > fair(x) ? y : x)) : null;
          return `<tr><th scope="row">${i + 1} ${esc(p.name)}</th>${l.map(a => (a.bereit ? zelle(a, i, beste) : '<td class="muted">–</td>')).join('')}</tr>`;
        }).join('')}</tbody></table></div>
      <p class="hint">Die Punkte sind um den Kurs bereinigt, deshalb lassen sich steigende und fallende Aktien vergleichen. Klick auf ein Feld zeigt darunter die Einzelheiten.</p></div>`;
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

  /* ───────── Profile ───────── */
  function profile() {
    return `<div class="panel"><div class="panel-head"><h2>${esc(st.name)}: fünf Profile, geprüft an den letzten zwei Monaten</h2><span class="muted">Kurs in dieser Zeit: <b class="${farbe(gehalten())}">${p1(gehalten())}</b></span></div>
      <p class="pg-text">Die große Zahl ist <b>um den Kurs bereinigt</b>: Plus heißt, der Kaufsatz war besser als genauso viel Geld, das die ganze Zeit in der Aktie lag, auch wenn der Kurs gefallen ist.</p>
      <div class="pg-profile" role="group" aria-label="Profil wählen">${st.profile.map((p, i) => {
        const b = p.saetze[0];
        return `<button type="button" data-pg="${i}" data-fk="pg${i}" class="${i === wahl ? 'on' : ''}" aria-pressed="${i === wahl}" title="${esc(p.info)}"><span class="pg-name">${i + 1} ${esc(p.name)}</span>
          ${!b ? '<b>sucht noch</b>' : `${b.pruefen.kaeufe.length ? `<b class="${farbe(b.pruefen.fair)}">${punkte(b.pruefen.fair)} Punkte</b><span>Ertrag ${p1(b.pruefen.ertrag)}, Kurs ${p1(b.pruefen.halten)}</span>` : `<b class="muted">kein Kauf</b><span>Kurs ${p1(b.pruefen.halten)}</span>`}
            <span class="muted">${b.pruefen.kaeufe.length} ${b.pruefen.kaeufe.length === 1 ? 'Kauf' : 'Käufe'}${b.jetzt ? ' · <span class="ks-jetzt">trifft jetzt zu</span>' : ''}</span>`}
          <small class="muted">${nf(0).format(st.versuche[i])} probiert${st.laufend ? `, Suche ${st.laufend[i].nr}` : ''}${b ? `<br>neuer Bester ${wann(p.seit)}` : ''}</small></button>`;
      }).join('')}</div></div>`;
  }
  const gehalten = () => { const k = st.kurve; return st.profile.find(p => p.saetze.length)?.saetze[0].pruefen.halten ?? (k.at(-1)[1] / k[0][1] - 1) * 100; };

  /* ───────── Was gerade läuft ───────── */
  function lauf() {
    const l = st.laufend?.[wahl], p = profilJetzt();
    if (!l) return '';
    const rest = st.sucheDauer === undefined ? Math.max(1, Math.round((1 - l.anteil) * st.jeSuche / st.jeRunde * st.pause / 60)) : Math.max(1, Math.round((1 - l.anteil) * st.sucheDauer / 60)), art = p.vorsicht ? ' im schlechtesten Viertel' : '';
    const erg = x => (zahl(x) ? `<b class="${farbe(x)}">${punkte(x)} Punkte</b>${art}` : '<span class="muted">kauft zu selten, verworfen</span>');
    return `<div class="panel"><div class="panel-head"><h2>Das läuft gerade: Profil ${wahl + 1}, Suche ${l.nr}</h2><span class="muted">${st.sucheDauer === 0 ? '' : `Frischer Anfang in etwa ${rest} Min`}</span></div>
      <div class="ks-balken" role="img" aria-label="${nf(0).format(l.anteil * 100)} % dieser Suche"><i style="width:${(l.anteil * 100).toFixed(1)}%"></i></div>
      <dl class="ks-lauf">
        ${l.zuletzt ? `<div><dt>Zuletzt probiert</dt><dd>${esc(l.zuletzt.text)} ${erg(l.zuletzt.note)}</dd></div>` : ''}
        ${l.bester ? `<div><dt>Bester dieser Suche</dt><dd>${esc(l.bester.text)} ${erg(l.bester.note)}</dd></div>` : ''}
        ${p.saetze[0] ? `<div><dt>Bester von allen</dt><dd>${erg(p.saetze[0].note)}, gefunden ${wann(p.seit)}. Er steht darunter.</dd></div>` : ''}
      </dl></div>`;
  }
  function suchenListe() {
    const p = profilJetzt(), l = p.suchen || [];
    return `<div class="panel"><div class="panel-head"><h2>Die letzten Suchen von Profil ${wahl + 1}</h2><span class="muted">Jede fängt ganz von vorn an, nach ${nf(0).format(st.jeSuche)} Sätzen kommt die nächste</span></div>
      ${l.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Suche</th><th>Bester Satz dieser Suche</th><th class="r">Gelernt</th><th class="r">Geprüft: bereinigt</th></tr></thead><tbody>${l.map(x => `<tr><td>Nr. ${x.nr}<div class="sub">${wann(x.ts)}</div></td>
        <td class="ks-text">${esc(x.text)}</td><td class="r ${farbe(x.note)}">${punkte(x.note)}</td><td class="r ${x.kaeufe ? farbe(x.fair) : ''}">${x.kaeufe ? punkte(x.fair) : 'kein Kauf'}</td></tr>`).join('')}</tbody></table></div>` : '<p class="muted">Die erste Suche läuft noch.</p>'}</div>`;
  }

  /* ───────── Ein Satz: Zahlen und Käufe ───────── */
  function satzTafel() {
    const p = profilJetzt(), s = satzJetzt();
    if (!s) return `<div class="panel"><h2 style="margin-top:0">${esc(p.name)}</h2><p class="muted">Dieses Profil hat noch keinen passenden Kaufsatz gefunden und sucht weiter.</p></div>`;
    const l = s.lernen, q = s.pruefen, zeile = (n, a, b, hilfe, f = p1) => `<tr><td title="${esc(hilfe)}">${n}</td><td class="r">${f(a)}</td><td class="r"><b>${f(b)}</b></td></tr>`;
    const bunt = x => `<span class="${farbe(x)}">${p1(x)}</span>`;
    return `<div class="panel"><div class="panel-head"><h2>Profil ${wahl + 1}: ${esc(p.name)}${s === p.saetze[0] ? ', bester Satz' : `, Satz ${p.saetze.indexOf(s) + 1}`}</h2><span class="muted">${s.jetzt ? '<b class="ks-jetzt">Trifft jetzt gerade zu</b>' : 'Trifft gerade nicht zu'}</span></div>
      <p class="pg-satz">${esc(s.text)}</p>
      <div class="chart pg-bild" id="ksBild"></div>
      <p class="hint">Kurs der letzten zwei Monate${st.feinAb ? ' im 4-Stunden-Takt' : ' (für dieses Papier gibt es nur Tageskurse)'}. Jedes Dreieck ist ein Kauf dieses Satzes.</p>
      <div class="table-wrap"><table class="tbl ks-zahlen"><thead><tr><th></th><th class="r">Gelernt<div class="sub">Schnitt aus ${nf(0).format(st.zeitraeume)} Zeiträumen</div></th><th class="r">Geprüft<div class="sub">letzte zwei Monate</div></th></tr></thead><tbody>
        ${zeile('Ertrag mit diesem Satz', l.ertrag, q.ertrag, `Startgeld ${eur(st.startgeld)}, nur Käufe, am Ende zum Kurs bewertet, Gebühren abgezogen`, bunt)}
        ${zeile('Sofort alles gekauft', l.halten, q.halten, 'Das ganze Startgeld am ersten Tag, ohne Gebühren', bunt)}
        ${zeile('Geld angelegt', l.imMarkt, q.imMarkt, 'So viel vom Startgeld steckte im Mittel in der Aktie', x => `${nf(0).format(x)} %`)}
        ${zeile('<b>Bereinigt: Vorsprung durch den Zeitpunkt</b>', l.fair, q.fair, 'Punkte mehr als mit genauso viel Geld, das die ganze Zeit in der Aktie lag. Danach wird ausgesucht.', x => `<span class="${farbe(x)}">${punkte(x)} Punkte</span>`)}
      </tbody></table></div></div>`;
  }
  function bild() {
    const el = $('#ksBild'), k = st.kurve, s = satzJetzt();
    if (!el || !s || k.length < 2) return;
    const B = el.clientWidth || 700, H = el.clientHeight || 320, rechts = 70, oben = 14, unten = 24, a = k[0][0], e = k.at(-1)[0];
    const w = k.map(x => x[1]).concat(s.pruefen.kaeufe.map(x => x.kurs)); let lo = Math.min(...w), hi = Math.max(...w); const luft = (hi - lo || hi * .02) * .1; lo -= luft; hi += luft;
    const X = t => 8 + (t - a) / (e - a) * (B - rechts - 8), Y = v => oben + (hi - v) / (hi - lo) * (H - oben - unten);
    let g = '';
    for (let i = 0; i <= 4; i++) { const v = lo + (hi - lo) * i / 4, t = a + (e - a) * i / 4; g += `<line x1="8" x2="${B - rechts}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--border)"/><text x="${B - rechts + 8}" y="${Y(v) + 4}" fill="var(--muted)" font-size="11">${px(v)}</text>
      <text x="${X(t)}" y="${H - 6}" fill="var(--muted)" font-size="11" text-anchor="${i === 0 ? 'start' : i === 4 ? 'end' : 'middle'}">${new Date(t * 1000).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' })}</text>`; }
    el.innerHTML = `<svg viewBox="0 0 ${B} ${H}" role="img" aria-label="Kurs der letzten zwei Monate mit ${s.pruefen.kaeufe.length} Käufen">${g}
      <path d="${k.map((p, i) => `${i ? 'L' : 'M'}${X(p[0]).toFixed(1)} ${Y(p[1]).toFixed(1)}`).join('')}" fill="none" stroke="${FARBE[0]}" stroke-width="2" stroke-linejoin="round"/>
      <line class="cx" y1="${oben}" y2="${H - unten}" stroke="var(--muted)" stroke-dasharray="3 3" visibility="hidden"/>
      ${s.pruefen.kaeufe.map(c => { const x = X(c.ts), y = Y(c.kurs); return `<path d="M${x.toFixed(1)} ${(y + 3).toFixed(1)}l7 13h-14Z" fill="${FARBE[1]}" stroke="var(--panel)" stroke-width="1.5"/>`; }).join('')}</svg><div class="chart-tip hidden"></div>`;
    const svg = $('svg', el), tip = $('.chart-tip', el), cx = $('.cx', el);
    svg.onpointermove = svg.onpointerdown = ev => {
      const r = svg.getBoundingClientRect(), t = a + ((ev.clientX - r.left) * B / r.width - 8) / (B - rechts - 8) * (e - a);
      const p = k.reduce((x, y) => (Math.abs(y[0] - t) < Math.abs(x[0] - t) ? y : x)), x = X(p[0]) * r.width / B, da = s.pruefen.kaeufe.filter(c => Math.abs(X(c.ts) - X(p[0])) < 8);
      tip.innerHTML = `${dt(p[0])}<br><b>${px(p[1])}</b> <span class="${cls(p[1] - k[0][1])}">${pct((p[1] / k[0][1] - 1) * 100)}</span>${da.map(c => `<br>Kauf für ${eur(c.betrag)} zu ${px(c.kurs)}`).join('')}`;
      cx.setAttribute('x1', X(p[0])); cx.setAttribute('x2', X(p[0])); cx.setAttribute('visibility', 'visible'); tip.classList.remove('hidden');
      tip.style.left = `${x > r.width / 2 ? Math.max(0, x - tip.offsetWidth - 12) : x + 12}px`; tip.style.top = '4px';
    };
    svg.onpointerleave = svg.onpointercancel = () => { tip.classList.add('hidden'); cx.setAttribute('visibility', 'hidden'); };
  }

  /* ───────── Bestenliste ───────── */
  function liste() {
    const p = profilJetzt(), an = satzJetzt();
    if (!p.saetze.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Beste Kaufsätze von Profil ${wahl + 1}</h2><span class="muted">Bester gefunden ${wann(p.seit)}</span></div>
      <div class="table-wrap"><table class="tbl"><thead><tr><th>Kaufsatz</th><th class="r" title="${p.vorsicht ? 'Vorsprung im schlechtesten Viertel der Zeiträume' : 'Mittlerer Vorsprung durch den Zeitpunkt'}. Danach ist sortiert.">Gelernt${p.vorsicht ? ', schlechtestes Viertel' : ''}</th><th class="r">Geprüft: bereinigt</th><th class="r">Geprüft: Ertrag</th><th class="r">Käufe</th></tr></thead><tbody>
        ${p.saetze.map((s, i) => `<tr class="click${s === an ? ' pg-an' : ''}" data-satz="${i}"><td class="ks-text"><button type="button" class="pg-link" data-fk="satz${i}">${esc(s.text)}</button>${s.jetzt ? ' <b class="ks-jetzt">trifft jetzt zu</b>' : ''}</td>
          <td class="r ${farbe(s.note)}">${punkte(s.note)}</td><td class="r ${farbe(s.pruefen.fair)}">${s.pruefen.kaeufe.length ? punkte(s.pruefen.fair) : '–'}</td><td class="r ${farbe(s.pruefen.ertrag)}">${p1(s.pruefen.ertrag)}</td><td class="r">${s.pruefen.kaeufe.length}</td></tr>`).join('')}</tbody></table></div></div>`;
  }
  /// Der beste Satz jedes Profils bei jeder Aktie: Erst viele Aktien zeigen, ob ein Profil etwas kann oder bei einer nur Glück hatte.
  function alleWerte() {
    const l = st.uebersicht, da = l.filter(x => x.profile), zelle = c => (!c ? '<td class="r">–</td>' : `<td class="r ${c.kaeufe ? farbe(c.fair) : 'muted'}">${c.kaeufe ? punkte(c.fair) : 'kein Kauf'}${c.jetzt ? '<div class="sub ks-jetzt">trifft jetzt zu</div>' : ''}</td>`);
    const spalte = i => da.map(x => x.profile[i]).filter(c => c?.kaeufe);
    return `<div class="panel"><div class="panel-head"><h2>Alle deine Werte: geprüft an den letzten zwei Monaten</h2><span class="muted">Klick auf eine Zeile nimmt die Aktie in den Vergleich</span></div>
      <p class="pg-text">Bereinigte Punkte des besten Satzes je Profil. Die ausgewählten Aktien sind öfter dran, dazwischen kommen die anderen reihum.${da.length < l.length ? ` Bisher sind ${da.length} von ${l.length} fertig.` : ''}</p>
      <div class="table-wrap"><table class="tbl"><thead><tr><th>Wert</th><th class="r">Kurs</th>${st.profile.map((p, i) => `<th class="r">${i + 1} ${esc(p.name)}</th>`).join('')}</tr></thead><tbody>
        ${l.map(x => `<tr class="click${auswahl().some(y => y.symbol === x.symbol) ? ' pg-an' : ''}" data-dazu="${esc(x.symbol)}" data-name="${esc(x.name)}"><td><button type="button" class="pg-link" data-fk="alle-${esc(x.symbol)}">${esc(x.name)}</button></td>${
          x.profile ? `<td class="r ${farbe(x.halten)}">${p1(x.halten)}</td>${x.profile.map(zelle).join('')}` : `<td colspan="6" class="muted">${esc(x.hinweis || 'kommt noch dran')}</td>`}</tr>`).join('')}</tbody>
        ${da.length > 1 ? `<tfoot><tr><td><b>Schnitt</b></td><td class="r">${p1(da.reduce((s, x) => s + x.halten, 0) / da.length)}</td>${st.profile.map((_, i) => { const c = spalte(i), m = c.reduce((s, x) => s + x.fair, 0) / c.length; return c.length ? `<td class="r"><b class="${farbe(m)}">${punkte(m)}</b><div class="sub">${c.filter(x => x.fair > 0).length} von ${c.length} im Plus</div></td>` : '<td class="r">–</td>'; }).join('')}</tr></tfoot>` : ''}</table></div></div>`;
  }
  function ende() {
    const l = st.profile.flatMap(p => p.saetze), mit = l.filter(s => s.pruefen.kaeufe.length), gut = mit.filter(s => s.pruefen.fair > 0).length;
    return `<div class="panel"><div class="panel-head"><h2>Halten die gelernten Sätze, was sie versprechen?</h2><span class="muted">Aktualisiert sich von selbst</span></div>
      <p class="pg-text"><b>${gut} von ${mit.length}</b> der besten Sätze, die in den letzten zwei Monaten gekauft haben, waren dort besser als genauso viel Geld, das einfach in der Aktie lag.
        ${mit.length ? `Bei reinem Zufall wäre es ungefähr die Hälfte.` : ''} Zwei Monate einer einzigen Aktie sind wenig: Auch viele gute Sätze können Glück sein, weil sie oft an denselben Tagen kaufen.</p>
      <p class="hint">Gelernt aus Kursen vom ${datum(st.lernVon)} bis ${datum(st.lernBis)}. ${st.feinAb ? `4-Stunden-Kurse gibt es erst ab ${datum(st.feinAb)}, davor sind es Tageskurse.` : 'Für dieses Papier gibt es nur Tageskurse.'}
        Jeder Satz hat höchstens zwei Bedingungen mit runden Zahlen und muss in mindestens der Hälfte aller Zeiträume gekauft haben, damit er nicht nur zu wenigen alten Tagen passt. Verkauft wird nie, dein Depot bleibt unberührt. Dividenden zählen nicht mit.</p></div>`;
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
  function zeichnen() {
    if (!S?.initialized) return;
    if (!$('#ksChips')) ziel().innerHTML = rahmen();
    const da = !!st?.bereit, l = alles ? auswahl() : [], summe = (alles?.aktien || []).flatMap(x => x.versuche || []).reduce((a, b) => a + b, 0);
    setzen('#ksTitel', l.length ? `Live KI Kaufsätze: ${l.length > 1 ? `${l.length} Aktien` : esc(l[0].name)}` : 'Live KI Kaufsätze');
    setzen('#ksLive', summe ? `<i></i>Läuft immer · ${nf(0).format(summe)} Kaufsätze probiert` : '');
    setzen('#ksText', da ? `Tippe die Aktien an, die du vergleichen willst, höchstens ${hoechstens()}. ${st.tempo ? `${st.instanzen} Instanzen, eine je Profil, probieren ohne Pause rund ${nf(0).format(Math.round(st.tempo / 1000) * 1000)} Sätze je Sekunde.` : `Alle ${st.pause} Sekunden probiert jedes Profil ${nf(0).format(st.jeRunde)} aus.`} Gelernt wird aus den letzten 10 Jahren <b>ohne die letzten zwei Monate</b>, geprüft wird an genau diesen zwei Monaten.`
      : `<span class="${fehler ? 'neg' : ''}">${esc(fehler || st?.hinweis || 'Wird geladen …')}</span>`);
    setzen('#ksChips', chips()); setzen('#ksBesitz', kreis());
    if (!$('#ksVbild .chart-tip:not(.hidden)')) { setzen('#ksVergleich', l.length > 1 ? vergleich() : ''); vergleichBild(); }
    if (!da) { for (const x of ['#ksProfile', '#ksLauf', '#ksSatz', '#ksListe', '#ksSuchen', '#ksAlle', '#ksEnde']) setzen(x, ''); return; }
    if (!st.profile[wahl]) wahl = 2;
    setzen('#ksProfile', profile()); setzen('#ksLauf', lauf());
    // Wer gerade mit der Maus im Bild steht, soll seine Stelle nicht verlieren.
    if (!$('#ksBild .chart-tip:not(.hidden)')) { setzen('#ksSatz', satzTafel()); bild(); }
    setzen('#ksListe', liste()); setzen('#ksSuchen', st.laufend ? suchenListe() : ''); setzen('#ksAlle', st.uebersicht ? alleWerte() : ''); setzen('#ksEnde', ende());
  }
  ziel().addEventListener('input', e => { if (e.target.id === 'ksSuche') suchen(e.target.value); });
  ziel().addEventListener('keydown', e => { if (e.target.id === 'ksSuche' && e.key === 'Enter') { e.preventDefault(); $('#ksTreffer button')?.click(); } });
  ziel().addEventListener('click', e => {
    const n = q => e.target.closest(q), a = n('[data-aktie]'), d = n('[data-dazu]'), f = n('[data-fokus]'), b = n('[data-pg]'), z = n('[data-satz]'), sym = n('[data-sym]'), t = n('[data-stueck], [data-zeile]');
    if (a) waehlen(a.dataset.aktie, a.dataset.name, !!n('#ksTreffer'));
    else if (d) waehlen(d.dataset.dazu, d.dataset.name, true);
    else if (f) { fokus = f.dataset.fokus; satz = ''; wahl = +f.dataset.profil; localStorage.setItem('boerse-kaufsuche-profil', wahl); sicht(); zeichnen(); $('#ksProfile').scrollIntoView?.({ behavior: 'smooth', block: 'start' }); }
    else if (b) { wahl = +b.dataset.pg; satz = ''; localStorage.setItem('boerse-kaufsuche-profil', wahl); zeichnen(); }
    else if (z) { satz = profilJetzt().saetze[+z.dataset.satz].text; zeichnen(); }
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
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 10000); }
  };
})();
