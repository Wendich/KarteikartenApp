'use strict';
/* Börsenspiel – Reiter „Live KI 30 Tage Depot Prognose“ (Services/Boerse/BoersenPrognose.cs): Fünf Profile probieren auf dem Server ohne Pause
   Kaufsätze für das freie Geld aus. Die Seite zeigt nur den Stand und holt ihn alle zehn Sekunden neu; einen Schalter gibt es absichtlich nicht.
   Farben sind für Farbenblinde geprüft. Im Röhrenmonitor sind alle Linien gleichfarbig, deshalb hat jedes Profil auch Nummer und Strichart. */
(() => {
  const FARBE = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef', '#eb6263'];
  const STRICH = ['', '9 4', '2 4', '12 4 2 4', '5 3'];
  const TAG = 86400, SICHTBAR = 7;
  let st = null, offen = false, holt = false, uhr = 0, fehler = '', wahl = +(localStorage.getItem('boerse-prognose-profil') || 2), stueck = null, alle = false;
  const ziel = () => $('#v-prognose'), zahl = Number.isFinite;
  const eur = x => money(x, st.waehrung, 0), plus = x => signed(x, eur), p1 = x => (zahl(x) ? `${x > 0 ? '+' : ''}${nf(1, 1).format(x)} %` : '–');
  const datum = t => new Date(t * TAG * 1000).toLocaleDateString('de-DE', { timeZone: 'UTC' });
  const wann = ts => { const s = Math.max(0, st.jetzt - ts); return s < 90 ? 'gerade eben' : s < 5400 ? `vor ${Math.round(s / 60)} Min` : s < 2 * TAG ? `vor ${Math.round(s / 3600)} Std` : `vor ${Math.round(s / TAG)} Tagen`; };
  const name = s => (S.positions.find(p => p.symbol === s)?.name || s);
  const satzVon = i => st.rechnung.profile[i];

  /* ───────── Kopf und Profile ───────── */
  function kopf() {
    const r = st.rechnung, ohne = st.ohne.length ? `<p class="hint">Ohne Tageskurse, deshalb nicht dabei: ${esc(st.ohne.map(name).join(', '))}</p>` : '';
    return `<div class="panel"><div class="panel-head"><h2>Live KI 30 Tage Depot Prognose</h2><span class="pg-live" role="status"><i></i>Läuft immer · ${nf(0).format(st.versuche.reduce((a, b) => a + b, 0))} Kaufsätze probiert</span></div>
      <p class="pg-text">Was wird bis zum <b>${datum(r.tag + 30)}</b> aus deinem Depot? Alles, was du hast, wird gehalten. Dein freies Geld (${eur(r.frei)}) kauft nach dem besten Kaufsatz des Profils dazu.${r.reserviert > 1 ? ` Weitere ${eur(r.reserviert)} sind für offene Orders reserviert und bleiben liegen.` : ''}
        Durchgespielt an ${nf(0).format(r.starttage)} Starttagen des letzten Jahres.</p>
      ${r.frei < r.wert * .01 ? '<p class="pg-text"><b>Du hast fast kein freies Geld.</b> Deshalb kommt bei allen Profilen fast dasselbe heraus.</p>' : ''}${ohne}
      <div class="pg-profile" role="group" aria-label="Profil wählen">${r.profile.map((p, i) => {
        const e = p.band?.at(-1);
        return `<button type="button" data-pg="${i}" data-fk="pg${i}" class="${i === wahl ? 'on' : ''}" aria-pressed="${i === wahl}" title="${esc(p.info)}">
          <span class="pg-name"><svg width="26" height="8" aria-hidden="true"><line x1="0" x2="26" y1="4" y2="4" stroke="${FARBE[i]}" stroke-width="3" stroke-dasharray="${STRICH[i]}"/></svg>${i + 1} ${esc(p.name)}</span>
          ${e ? `<b>${eur(e[1])}</b><span class="${cls(e[1] - r.wert)}">${p1((e[1] / r.wert - 1) * 100)}</span>` : '<b>sucht noch</b>'}
          <small class="muted">${nf(0).format(st.versuche[i])} probiert</small></button>`;
      }).join('')}</div>
      <div class="chart pg-bild" id="pgBild"></div>
      <p class="hint">Links dein heutiges Depot, 30 Tage zurückgerechnet (ohne Ein- und Auszahlungen), rechts die Mitte aller Verläufe je Profil. Die Fläche gehört zum gewählten Profil: Acht von zehn Verläufen lagen darin. Grau: nichts dazukaufen.</p></div>`;
  }

  function profil() {
    const r = st.rechnung, p = satzVon(wahl);
    if (!p.band) return `<div class="panel"><h2>${esc(p.name)}</h2><p class="muted">Dieses Profil hat noch keinen passenden Kaufsatz gefunden und sucht weiter.</p></div>`;
    const [t, m, h] = p.band.at(-1), hm = r.halten.at(-1)[1], besser = p.probe - p.sofort;
    return `<div class="panel"><div class="panel-head"><h2>Profil ${wahl + 1}: ${esc(p.name)}</h2><span class="muted">${esc(p.info)}</span></div>
      <p class="pg-satz">${esc(p.satz)}</p>
      <dl class="pg-zahlen">
        <div><dt>Mitte in 30 Tagen</dt><dd>${eur(m)} <span class="${cls(m - r.wert)}">${plus(m - r.wert)}</span></dd></div>
        <div><dt>Acht von zehn Verläufen</dt><dd>${eur(t)} bis ${eur(h)}</dd></div>
        <div><dt>Gegenüber nichts kaufen</dt><dd class="${cls(m - hm)}">${plus(m - hm)}</dd></div>
        <div><dt>Bester Satz gefunden</dt><dd>${wann(p.seit)}</dd></div>
        <div><dt>Heute trifft er zu bei</dt><dd>${p.heute.length ? p.heute.map(s => `<button type="button" class="pg-link" data-sym="${esc(s)}">${esc(name(s))}</button>`).join(', ') : 'keinem deiner Werte'}</dd></div>
      </dl>
      <p class="pg-probe"><b>Gegenprobe an den letzten 90 Tagen, die bei der Suche nicht zählen:</b> Das freie Geld brachte mit diesem Satz im Schnitt <b class="${cls(p.probe)}">${p1(p.probe)}</b> je 30 Tage,
        sofort alles gleichmäßig gekauft <b class="${cls(p.sofort)}">${p1(p.sofort)}</b>. Der Satz war also ${Math.abs(besser) < .05 ? 'gleich gut' : `${nf(1, 1).format(Math.abs(besser))} Punkte ${besser > 0 ? 'besser' : 'schlechter'}`}. Im Mittel waren ${nf(0).format(p.imMarkt)} % des Geldes angelegt.
        Bei der Suche selbst kam er auf ${p1(p.note)}${p.vorsicht ? ' (schlechtestes Viertel)' : ''}.</p></div>`;
  }

  /* ───────── Kursbild: 30 Tage zurück, 30 Tage voraus ───────── */
  function bild() {
    const el = $('#pgBild'), r = st.rechnung;
    if (!el) return;
    const B = el.clientWidth || 700, H = el.clientHeight || 320, jetzt = S.now, rechts = B < 520 ? 58 : 84, unten = 24, oben = 20;
    const frueher = r.zurueck.map((v, i) => [jetzt + (i - 30) * TAG, v]);
    const X = t => 6 + (t + 30) / 60 * (B - rechts - 6), tage = p => (p[0] - jetzt) / TAG;
    const g = satzVon(wahl).band, reihen = r.profile.map(p => p.band?.map(x => x[1]) || null), halten = r.halten.map(x => x[1]);
    const w = [...frueher.map(p => p[1]), ...halten, ...reihen.filter(Boolean).flat(), ...(g ? g.flatMap(x => [x[0], x[2]]) : [])];
    let lo = Math.min(...w), hi = Math.max(...w); const l = (hi - lo || hi * .02 || 1) * .05; lo -= l; hi += l;
    const Y = v => oben + (hi - v) / (hi - lo) * (H - oben - unten), linie = (p, x) => p.map((v, i) => `${i ? 'L' : 'M'}${x(v, i).map(z => z.toFixed(1)).join(' ')}`).join('');
    const vor = p => linie(p, (v, i) => [X(i), Y(v)]);
    let gitter = '';
    for (let i = 0; i <= 4; i++) { const v = lo + (hi - lo) * i / 4; gitter += `<line x1="6" x2="${B - rechts}" y1="${Y(v)}" y2="${Y(v)}" stroke="var(--border)"/><text x="${B - rechts + 8}" y="${Y(v) + 4}" fill="var(--muted)" font-size="11">${B < 520 ? `${nf(0).format(v / 1000)} Tsd` : eur(v)}</text>`; }
    for (const t of [-30, -15, 0, 15, 30]) gitter += `<text x="${X(t)}" y="${H - 6}" fill="var(--muted)" font-size="11" text-anchor="${t === -30 ? 'start' : t === 30 ? 'end' : 'middle'}">${t ? new Date((jetzt + t * TAG) * 1000).toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit' }) : 'heute'}</text>`;
    el.innerHTML = `<svg viewBox="0 0 ${B} ${H}" role="img" aria-label="Depotwert der letzten 30 Tage und Prognose für die nächsten 30 Tage. Die Zahlen stehen in den Knöpfen darüber.">
      ${gitter}<line x1="${X(0)}" x2="${X(0)}" y1="${oben}" y2="${H - unten}" stroke="var(--muted)" stroke-dasharray="3 3"/>
      ${g ? `<path d="${vor(g.map(x => x[2]))}${g.map((_, i) => g.length - 1 - i).map(i => `L${X(i).toFixed(1)} ${Y(g[i][0]).toFixed(1)}`).join('')}Z" fill="${FARBE[wahl]}" opacity=".16"/>` : ''}
      ${frueher.length > 1 ? `<path d="${linie(frueher, p => [X(tage(p)), Y(p[1])])}" fill="none" stroke="var(--text)" stroke-width="2" stroke-linejoin="round"/>` : ''}
      <path d="${vor(halten)}" fill="none" stroke="var(--muted)" stroke-width="2"/>
      ${reihen.map((p, i) => [p, i]).filter(x => x[0]).sort((a, b) => (a[1] === wahl) - (b[1] === wahl)).map(([p, i]) => `<path d="${vor(p)}" fill="none" stroke="${FARBE[i]}" stroke-width="${i === wahl ? 3 : 1.8}" stroke-dasharray="${STRICH[i]}" stroke-linejoin="round"/>`).join('')}
      <line class="cx" y1="${oben}" y2="${H - unten}" stroke="var(--muted)" visibility="hidden"/></svg><div class="chart-tip hidden"></div>`;
    const svg = $('svg', el), tip = $('.chart-tip', el), cx = $('.cx', el);
    svg.onpointermove = svg.onpointerdown = e => {
      const b = svg.getBoundingClientRect(), t = Math.max(-30, Math.min(30, ((e.clientX - b.left) * B / b.width - 6) / (B - rechts - 6) * 60 - 30));
      const i = Math.round(t), kopf = `<b>${new Date((jetzt + (t > 0 ? i : t) * TAG) * 1000).toLocaleDateString('de-DE')}</b>`;
      if (t <= 0) {
        const p = frueher.reduce((a, q) => (!a || Math.abs(tage(q) - t) < Math.abs(tage(a) - t) ? q : a), null);
        if (!p) return;
        tip.innerHTML = `${kopf}<br>${eur(p[1])}`;
      } else tip.innerHTML = kopf + r.profile.map((p, n) => (p.band ? `<br>${n === wahl ? '<b>' : ''}${n + 1} ${esc(p.name)}: ${eur(p.band[i][1])}${n === wahl ? '</b>' : ''}` : '')).join('') + `<br>Nichts kaufen: ${eur(halten[i])}`;
      cx.setAttribute('x1', X(t > 0 ? i : t)); cx.setAttribute('x2', X(t > 0 ? i : t)); cx.setAttribute('visibility', 'visible');
      tip.classList.remove('hidden');
      const x = X(t) * b.width / B;
      tip.style.left = `${x > b.width / 2 ? Math.max(0, x - tip.offsetWidth - 12) : x + 12}px`; tip.style.top = '4px';
    };
    svg.onpointerleave = svg.onpointercancel = () => { tip.classList.add('hidden'); cx.setAttribute('visibility', 'hidden'); };
  }

  /* ───────── Kreis: was man besitzt ───────── */
  /// Je Wert ein Stück, dieselbe Münze in Euro und Dollar zusammen. Kleine Werte und das freie Geld bekommen ein eigenes Stück.
  function besitz() {
    const je = new Map(st.rechnung.werte.map(x => [x.symbol, x]));
    const liste = depotEintraege().filter(e => e.wert > 0).sort((a, b) => b.wert - a.wert).map(e => {
      const t = e.teile.map(p => je.get(p.symbol)).filter(x => x && zahl(x.mitte)), g = t.reduce((s, x) => s + x.wert, 0), mittel = f => (g > 0 ? t.reduce((s, x) => s + x[f] * x.wert, 0) / g : null);
      return { ...e, sym: e.teile[0].symbol, tief: mittel('tief'), mitte: mittel('mitte'), hoch: mittel('hoch') };
    });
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
      <td class="r ${cls(e.gv)}">${signed(e.gv)}<div class="sub">${p1(e.gvPct)}</div></td><td class="r ${cls(e.heutePct || 0)}">${p1(e.heutePct)}</td>
      <td class="r">${zahl(e.mitte) ? `<span class="${cls(e.mitte)}">${p1(e.mitte)}</span><div class="sub">${p1(e.tief)} bis ${p1(e.hoch)}</div>` : '–'}</td></tr>`).join('');
    const mehr = b.liste.length - b.vorn, restTeil = b.teile.find(t => t.id === '_rest');
    const summenzeile = (id, n, w) => `<tr class="click${stueck === id ? ' pg-an' : ''}" data-zeile="${id}"><td>${marke(id)}${n}</td><td class="r">${money(w)}</td><td class="r">${nf(1, 1).format(w / b.summe * 100)} %</td><td></td><td></td><td></td></tr>`;
    return `<div class="panel"><div class="panel-head"><h2>Was du besitzt</h2><span class="muted">${b.liste.length} ${b.liste.length === 1 ? 'Wert' : 'Werte'} und freies Geld</span></div>
      <div class="pg-besitz"><svg class="pg-kreis" viewBox="-104 -104 208 208" role="img" aria-label="Kreisdiagramm deines Depots, die Zahlen stehen in der Tabelle daneben">${stuecke}
        <text class="mitte klein" y="-14">${esc(an ? (an.name.length > 18 ? an.name.slice(0, 17) + '…' : an.name) : 'Gesamtwert')}</text><text class="mitte" y="6">${eur(an ? an.wert : b.summe)}</text>
        <text class="mitte klein" y="23">${an ? `${nf(1, 1).format(an.wert / b.summe * 100)} % vom Depot` : `${p1(S.pnlPct)} seit Beginn`}</text></svg>
      <div class="table-wrap"><table class="tbl"><thead><tr><th>Wert</th><th class="r">Jetzt</th><th class="r">Anteil</th><th class="r">Seit Kauf</th><th class="r">Heute</th><th class="r" title="Mitte aller 30-Tage-Abschnitte des letzten Jahres, darunter der Bereich, in dem acht von zehn lagen">Übliche 30 Tage</th></tr></thead>
        <tbody>${zeilen}${restTeil && !alle ? summenzeile('_rest', esc(restTeil.name), restTeil.wert) : ''}${S.cash > 0 ? summenzeile('_geld', 'Freies Geld', S.cash) : ''}</tbody></table>
        ${mehr > 0 ? `<button type="button" class="btn ghost small" id="pgAlle" data-fk="pgAlle">${alle ? 'Weniger zeigen' : `Alle ${b.liste.length} Werte zeigen`}</button>` : ''}</div></div></div>`;
  }

  /* ───────── Depot-Karte mit Prognose ───────── */
  function karte() {
    const da = besitz().liste, el = $('#pgKarte');
    if (!el || !da.length) return;
    const B = el.clientWidth || 600, H = el.clientHeight || 300, k = depotKacheln(da.map(e => e.wert), B, H);
    el.innerHTML = da.map((e, i) => {
      const q = k[i], w = e.mitte, farbe = !zahl(w) || Math.abs(w) < .05 ? 'var(--panel2)' : `rgba(${w > 0 ? '34,197,94' : '240,82,82'},${(.12 + .4 * Math.min(1, Math.abs(w) / 10)).toFixed(2)})`;
      const groesse = q.b < 46 || q.h < 26 ? 'leer' : q.b < 92 || q.h < 48 ? 'klein' : q.b > 190 && q.h > 110 ? 'gross' : '';
      const text = `${e.name}: ${money(e.wert)}, Mitte in 30 Tagen ${p1(w)}${zahl(w) ? `, acht von zehn zwischen ${p1(e.tief)} und ${p1(e.hoch)}` : ''}`;
      return `<button type="button" class="kachel ${groesse}" data-sym="${esc(e.sym)}" title="${esc(text)}" aria-label="${esc(text)}" style="left:${q.x / B * 100}%;top:${q.y / H * 100}%;width:${q.b / B * 100}%;height:${q.h / H * 100}%;background-color:${farbe}">${
        groesse === 'leer' ? '' : `<b>${esc(groesse === 'klein' ? e.sym.replace(/[.-][A-Z]+$/, '') : e.name)}</b><span>${p1(w)}</span>${groesse === 'gross' && zahl(w) ? `<span class="muted">${p1(e.tief)} bis ${p1(e.hoch)}</span>` : ''}`}</button>`;
    }).join('');
  }

  /* ───────── Auswertung ───────── */
  function auswertung() {
    const l = st.rechnung.rueckblicke, reif = l.filter(r => r.vergangen >= 30), los = l.filter(r => r.ist);
    const spalten = st.rechnung.profile.map((p, i) => {
      if (!reif.length) return '';
      const drin = reif.filter(r => r.ist[i] >= r.prognose[i].tief && r.ist[i] <= r.prognose[i].hoch).length, plusHalten = reif.reduce((s, r) => s + (r.ist[i] - r.istHalten) / r.wert * 100, 0) / reif.length;
      return `<tr><td>${i + 1} ${esc(p.name)}</td><td class="r">${drin} von ${reif.length}</td><td class="r ${cls(plusHalten)}">${p1(plusHalten)}</td></tr>`;
    }).join('');
    return `<div class="panel"><div class="panel-head"><h2>Auswertung: Was ist wirklich passiert?</h2><span class="muted">Wird stündlich mit neuen Kursen nachgerechnet</span></div>
      <p class="pg-text">Einmal am Tag wird die Prognose festgehalten und danach 30 Tage lang mit den echten Kursen verglichen. Gerechnet wird mit dem Depot von damals, spätere Käufe und Verkäufe zählen nicht.
        ${reif.length ? '' : l.length ? `Die erste ist am <b>${datum(l.at(-1).tag + 30)}</b> fertig.` : 'Die erste wird in den nächsten Minuten festgehalten.'}</p>
      ${reif.length ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Profil</th><th class="r">Lag im Bereich</th><th class="r">Gegen nichts kaufen</th></tr></thead><tbody>${spalten}</tbody></table></div>` : ''}
      ${los.length ? `<h3 class="unterkopf">Tag für Tag, Profil ${wahl + 1}: ${esc(satzVon(wahl).name)}</h3><div class="table-wrap"><table class="tbl"><thead><tr><th>Prognose vom</th><th class="r">Vergangen</th><th class="r">Depot damals</th><th class="r">Vorhergesagt nach 30 Tagen</th><th class="r">Bisher</th><th class="r">Nichts gekauft</th></tr></thead><tbody>
        ${los.slice(0, 40).map(r => { const p = r.prognose[wahl], v = r.ist[wahl]; return `<tr><td>${datum(r.tag)}</td><td class="r">${r.vergangen >= 30 ? 'fertig' : `${r.vergangen} von 30 Tagen`}</td><td class="r">${eur(r.wert)}</td>
          <td class="r">${eur(p.mitte)}<div class="sub">${eur(p.tief)} bis ${eur(p.hoch)}</div></td><td class="r ${cls(v - r.wert)}">${eur(v)}<div class="sub">${p1((v / r.wert - 1) * 100)}</div></td><td class="r">${eur(r.istHalten)}</td></tr>`; }).join('')}</tbody></table></div>` : ''}</div>`;
  }
  const funde = () => `<div class="panel"><div class="panel-head"><h2>Zuletzt gefundene Kaufsätze</h2><span class="muted">Alle ${st.pause} Sekunden probiert jedes Profil ${st.jeRunde} neue</span></div>
    ${st.funde.length ? `<ul class="pg-funde">${st.funde.map(f => `<li><span class="muted">${wann(f.ts)}</span><span><b>${f.profil + 1} ${esc(satzVon(f.profil).name)}:</b> ${esc(f.text)}</span></li>`).join('')}</ul>` : '<p class="muted">Noch keine.</p>'}</div>`;
  const ehrlich = () => `<p class="hint">Eine Prognose aus dem letzten Jahr stimmt nur, wenn die Kurse ähnlich weiterlaufen. Sie ist keine Vorhersage einzelner Tage und handelt nicht in deinem Depot. Dividenden zählen nicht mit, Gebühren schon.</p>`;

  /* ───────── Seite ───────── */
  function setzen(id, html) {
    const el = $(id);
    if (el._html === html) return false;
    // depotSetzen (depot.js) behält beim Neuzeichnen den Platz der Tastatur
    depotSetzen(el, html);
    return true;
  }
  function zeichnen() {
    if (!S?.initialized) return;
    if (!$('#pgKopf')) ziel().innerHTML = `<div id="pgKopf"></div><div id="pgProfil"></div><div id="pgBesitz"></div>
      <div class="panel" id="pgKartePanel"><div class="panel-head"><h2>Depot-Karte für 30 Tage</h2><span class="muted">Fläche: wie viel Geld darin steckt. Zahl: die Mitte der 30-Tage-Abschnitte im letzten Jahr.</span></div><div class="dk-karte" id="pgKarte"></div></div>
      <div id="pgAuswertung"></div><div id="pgFunde"></div><div id="pgEnde"></div>`;
    const da = !!st?.bereit;
    $('#pgKartePanel').hidden = !da;
    if (!da) {
      setzen('#pgKopf', `<div class="panel"><h2 style="margin-top:0">Live KI 30 Tage Depot Prognose</h2><p class="${fehler ? 'neg' : 'muted'}">${esc(fehler || st?.hinweis || 'Wird geladen …')}</p></div>`);
      for (const x of ['#pgProfil', '#pgBesitz', '#pgAuswertung', '#pgFunde', '#pgEnde']) setzen(x, '');
      return;
    }
    if (!satzVon(wahl)) wahl = 2;
    // Wer gerade mit der Maus im Bild steht, soll seine Stelle nicht verlieren.
    if (!$('#pgBild .chart-tip:not(.hidden)')) { setzen('#pgKopf', kopf()); bild(); }
    setzen('#pgProfil', profil()); setzen('#pgBesitz', kreis()); karte();
    setzen('#pgAuswertung', auswertung()); setzen('#pgFunde', funde()); setzen('#pgEnde', ehrlich());
  }
  ziel().addEventListener('click', e => {
    const b = e.target.closest('[data-pg]'), sym = e.target.closest('[data-sym]'), t = e.target.closest('[data-stueck], [data-zeile]');
    if (b) { wahl = +b.dataset.pg; localStorage.setItem('boerse-prognose-profil', wahl); zeichnen(); }
    else if (sym) openSymbol(sym.dataset.sym);
    else if (e.target.closest('#pgAlle')) { alle = !alle; zeichnen(); }
    else if (t) { const id = t.dataset.stueck || t.dataset.zeile; stueck = stueck === id ? null : id; zeichnen(); }
  });

  async function holen() {
    if (holt) return;
    holt = true;
    try { st = await api.get('/api/prognose'); fehler = ''; }
    catch (e) { if (!st) fehler = e.message; }   // mit einem alten Stand einfach weiter, es kommt gleich der nächste Versuch
    finally { holt = false; }
    if (offen) zeichnen();
  }
  let breite = 0;
  window.addEventListener('resize', () => { clearTimeout(breite); breite = setTimeout(() => { if (offen) zeichnen(); }, 200); });
  window.prognoseAnzeigen = v => {
    const reiter = $('#tabs [data-view=prognose]');
    if (!reiter || !kann('prognose') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'prognose';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 10000); }
  };
})();
