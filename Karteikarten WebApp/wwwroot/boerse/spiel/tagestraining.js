'use strict';
/* Börsenspiel – Reiter „Tagestraining“ (Services/Boerse/BoersenTagestraining.cs): Für jeden der letzten zwölf Monate lernt der Server neu, nur aus den Jahren davor, und handelt dann in diesem Monat.
   Dazu jeden Tag, was die drei Lerner jetzt täten. Gehandelt wird hier nichts, alle Zahlen kommen fertig vom Server. */
(() => {
  let stand = null, offen = false, uhr = 0, holt = false, fokus = '', suchUhr = 0, suchNr = 0, fehler = '';
  const ziel = () => $('#v-tagestraining');
  const z1 = x => nf(1, 1).format(Math.abs(x) < .05 ? 0 : x), proz = x => `${x >= .05 ? '+' : ''}${z1(x)} %`, pkt = x => `${x >= .05 ? '+' : ''}${z1(x)}`, farbe = x => (Math.abs(x) < .05 ? '' : cls(x));
  const tag = ts => new Date(ts * 1000).toLocaleDateString('de-DE', { timeZone: 'UTC' }), monat = ts => new Date(ts * 1000).toLocaleDateString('de-DE', { month: 'long', year: 'numeric', timeZone: 'UTC' });
  const WAS = { kaufen: ['Kaufen', 'pos'], verkaufen: ['Verkaufen', 'neg'], halten: ['Behalten', ''], abwarten: ['Abwarten', ''], uneinig: ['Uneinig', 'muted'] };
  const wort = s => `<b class="${WAS[s.was][1]}">${WAS[s.was][0]}</b>`;
  const einig = s => { const n = s.stimmen.filter(x => x === s.was).length; return n ? `${n} von ${s.stimmen.length}` : s.stimmen.map(x => WAS[x][0]).join(', '); };

  const rahmen = () => `<div class="panel"><div class="panel-head"><h2>Tagestraining</h2><span class="muted" id="ttStand"></span></div>
      <p class="pg-text">Wie das Kauftraining, aber immer aktuell: Für <b>jeden der letzten 12 Monate</b> lernt der Server neu, nur aus den Kursen davor, und handelt dann in diesem Monat. So entstehen zwölf Prüfungen statt einer. Danach lernt er mit den neuesten Kursen und zeigt, was er <b>jetzt</b> tun würde. Das passiert jede Nacht von selbst.</p>
      <div class="ks-wahl"><label class="field" style="position:relative"><span>Aktie dazunehmen</span><input id="ttSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="ttTreffer" class="ks-treffer"></div></label><div class="chips ks-chips" id="ttChips"></div></div></div>
    <div id="ttErgebnis"></div>`;

  function tabelle(l) {
    return `<div class="panel"><div class="panel-head"><h2>Was die Lerner jetzt tun würden</h2><span class="muted">Klick zeigt die Einzelheiten</span></div><div class="table-wrap"><table class="tbl"><thead><tr><th>Aktie</th><th>Jetzt</th><th class="r">Einig</th><th class="r">Letzte 12 Monate</th><th class="r">Nur halten</th><th class="r">Monate besser</th></tr></thead><tbody>${l.map(w => {
      const s = w.signale[0], e = w.ergebnis;
      return `<tr><td><button type="button" class="btn ghost small" data-fokus="${esc(w.symbol)}" aria-pressed="${w.symbol === fokus}">${w.symbol === fokus ? '✓ ' : ''}${esc(w.name)}</button></td><td>${s ? wort(s) : '–'}</td><td class="r">${s ? einig(s) : '–'}</td><td class="r ${e ? farbe(e.lerner) : ''}"><b>${e ? proz(e.lerner) : '–'}</b></td><td class="r">${e ? proz(e.halten) : '–'}</td><td class="r">${e ? `${e.besser} von ${e.monate.length}` : '–'}</td></tr>${w.rechnet || w.fehler ? `<tr><td colspan="6" class="${w.rechnet ? 'muted' : 'neg'}" style="white-space:normal">${w.rechnet ? `${Math.round(w.anteil * 100)} % · ${esc(w.gerade)}` : esc(w.fehler)}</td></tr>` : ''}`;
    }).join('')}</tbody></table></div></div>`;
  }

  /* Zwei Linien auf einer Achse: der Schnitt der Lerner und nur halten, beide in Prozent seit dem Anfang. */
  function bild(k) {
    const W = 900, H = 240, L = 48, U = 22, alle = k.flatMap(p => [p[1], p[2]]), lo = Math.min(0, ...alle), hi = Math.max(0, ...alle), sp = hi - lo || 1;
    const x = i => L + i * (W - L - 8) / Math.max(1, k.length - 1), y = v => 8 + (hi - v) * (H - U - 16) / sp;
    const linie = (n, farbe, strich) => `<polyline fill="none" stroke="${farbe}" stroke-width="2" ${strich ? 'stroke-dasharray="6 4"' : ''} points="${k.map((p, i) => `${x(i).toFixed(1)},${y(p[n]).toFixed(1)}`).join(' ')}"/>`;
    const achse = v => `<line x1="${L}" x2="${W - 8}" y1="${y(v)}" y2="${y(v)}" stroke="currentColor" opacity=".25"/><text x="${L - 6}" y="${y(v) + 4}" text-anchor="end" font-size="11" fill="currentColor">${nf(0).format(v)} %</text>`;
    return `<svg viewBox="0 0 ${W} ${H}" style="width:100%;display:block" role="img" aria-label="Verlauf: Lerner ${proz(k.at(-1)[1])}, nur halten ${proz(k.at(-1)[2])}">${[...new Set([lo, 0, hi])].map(achse).join('')}${linie(2, 'currentColor', true)}${linie(1, 'var(--green)')}<text x="${L}" y="${H - 4}" font-size="11" fill="currentColor">${tag(k[0][0])}</text><text x="${W - 8}" y="${H - 4}" text-anchor="end" font-size="11" fill="currentColor">${tag(k.at(-1)[0])}</text></svg>
      <small class="hint"><b style="color:var(--green)">━</b> Schnitt der Lerner · <b>╍</b> nur halten</small>`;
  }

  const punkt = (titel, wert, heisst) => `<li style="margin-bottom:10px"><b>${titel}:</b> ${wert}<br><span class="muted">Das heißt: ${heisst}</span></li>`;
  function urteil(e) {
    if (e.monate.length < 6 || e.unsicher == null) return ['Noch zu wenige Monate', '', 'Für ein Urteil sind mindestens sechs Monate nötig.'];
    if (e.abstand > e.unsicher) return ['Besser als Halten', 'pos', 'Der Vorsprung ist größer als die übliche Schwankung der Monate. Ein gutes Zeichen, aber kein Beweis für die Zukunft.'];
    if (e.abstand < -e.unsicher) return ['Halten war besser', 'neg', 'Der Rückstand ist größer als die übliche Schwankung der Monate. Den Anzeigen für heute würde ich hier nicht folgen.'];
    return ['Kein klarer Unterschied', '', 'Der Abstand zum Halten ist so klein, dass er Zufall sein kann. Die Anzeige für heute ist dann nur ein Hinweis.'];
  }

  function einzeln(w) {
    const e = w.ergebnis, s = w.signale[0];
    if (!e && !s) return '';
    const u = e && urteil(e);
    return `<div class="panel"><div class="panel-head"><h2>${esc(w.name)}</h2><span class="muted">${s ? `Schlusskurs vom ${tag(s.ts)}` : ''}</span></div>
      ${s ? `<div class="ca-gross">${wort(s)}<span>${s.was === 'uneinig' ? `Die Lerner sind sich nicht einig: ${einig(s)}` : `${einig(s)} Lernern sagen das`}<br><span class="muted">${w.bestand == null ? '' : w.bestand < 1 ? 'Sie halten gerade nichts.' : `Sie haben gerade ${nf(0).format(w.bestand)} % ihres Geldes in der Aktie.`}</span></span></div>` : ''}
      ${u ? `<p class="pg-text"><b class="${u[1]}">${u[0]}.</b> ${u[2]}</p>` : ''}
      ${e ? `<ul class="ca-liste">
        ${punkt('Jeden Monat neu gelernt', `<b class="${farbe(e.lerner)}">${proz(e.lerner)}</b> in ${e.monate.length} Monaten, einzeln ${e.einzeln.map(proz).join(', ')}`, Math.max(...e.einzeln) - Math.min(...e.einzeln) > 15 ? 'Die drei Lerner liegen weit auseinander. Viel davon ist Zufall.' : 'Die drei Lerner kommen auf ähnliche Ergebnisse.')}
        ${punkt('Nur halten', proz(e.halten), e.halten > e.lerner ? 'Kaufen und liegen lassen hätte mehr gebracht.' : 'Die Lerner waren im Endwert vorn.')}
        ${punkt('Mit gleich viel Geld gehalten', proz(e.fair), Math.abs(e.lerner - e.fair) < 1 ? 'Die Zeitpunkte zum Kaufen und Verkaufen machten fast keinen Unterschied.' : e.lerner > e.fair ? 'Die Zeitpunkte zum Kaufen und Verkaufen haben etwas gebracht.' : 'Die Zeitpunkte haben nichts gebracht. Ein Unterschied zum Halten kommt nur daher, dass weniger Geld in der Aktie war.')}
        ${e.einmal == null ? '' : punkt('Nur einmal gelernt, wie im Kauftraining', proz(e.einmal), e.lerner > e.einmal ? 'Das monatliche Neulernen war hier besser.' : 'Das monatliche Neulernen hat hier nicht geholfen.')}
      </ul>${e.kurve.length > 1 ? bild(e.kurve) : ''}` : ''}</div>
    ${e ? `<div class="panel"><div class="panel-head"><h2>Monat für Monat</h2><span class="muted">im Schnitt ${pkt(e.abstand)} Punkte gegen Halten${e.unsicher == null ? '' : `, Zufall bis ± ${z1(e.unsicher)}`}</span></div><div class="table-wrap"><table class="tbl"><thead><tr><th>Monat</th><th class="r">Lerner</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Geld in der Aktie</th><th class="r">Handel</th></tr></thead><tbody>${[...(e.laufend ? [{ ...e.laufend, jetzt: true }] : []), ...[...e.monate].reverse()].map(m => `<tr><td>${monat(m.ab)}${m.jetzt ? ' <span class="muted">läuft noch</span>' : ''}</td><td class="r">${proz(m.lerner)}</td><td class="r">${proz(m.halten)}</td><td class="r ${farbe(m.lerner - m.halten)}"><b>${pkt(m.lerner - m.halten)}</b></td><td class="r">${nf(0).format(m.imMarkt)} %</td><td class="r">${m.handel}</td></tr>`).join('')}</tbody></table></div>
      <small class="hint">Gerechnet im Tagestakt mit deinen Gebühren. Jeder der drei Lerner hat gleich viel Geld und nimmt seinen Bestand in den nächsten Monat mit. „Handel“ zählt alle drei zusammen.</small></div>` : ''}
    ${w.signale.length > 1 ? `<div class="panel"><div class="panel-head"><h2>Frühere Anzeigen</h2><span class="muted">so sind sie ausgegangen</span></div><div class="table-wrap"><table class="tbl"><thead><tr><th>Tag</th><th>Anzeige</th><th class="r">Einig</th><th class="r">Kurs</th><th class="r">Seitdem</th></tr></thead><tbody>${w.signale.map((x, i) => `<tr><td>${tag(x.ts)}</td><td>${wort(x)}</td><td class="r">${einig(x)}</td><td class="r">${money(x.kurs, w.waehrung)}</td><td class="r">${i ? proz((s.kurs / x.kurs - 1) * 100) : '–'}</td></tr>`).join('')}</tbody></table></div></div>` : ''}
    <p class="warn">Das ist eine Anzeige, hier wird nichts gekauft oder verkauft. Niemand kann Kurse sicher vorhersagen, auch diese Rechnung nicht.</p>`;
  }

  function zeichnen() {
    if (!offen) return;
    if (!$('#ttChips')) ziel().innerHTML = rahmen();
    const l = stand?.werte || [], rechnet = l.some(w => w.rechnet);
    if (!l.some(w => w.symbol === fokus)) fokus = l[0]?.symbol || '';
    $('#ttStand').textContent = rechnet ? 'rechnet gerade' : l.length && l.every(w => w.stand === stand.heute) ? 'alles aktuell' : '';
    $('#ttChips').innerHTML = l.map(w => `<button type="button" class="chip an" data-weg="${esc(w.symbol)}" title="Herausnehmen">✕ ${esc(w.name)}</button>`).join('');
    $('#ttErgebnis').innerHTML = fehler && !stand ? `<div class="panel"><p class="neg" style="margin:0">${esc(fehler)}</p></div>` : !stand ? '' : !stand.bereit ? '<div class="panel"><p class="muted" style="margin:0">Der Server startet gerade.</p></div>'
      : !l.length ? `<div class="panel"><p class="muted" style="margin:0">Nimm oben bis zu ${stand.hoechstens} Aktien dazu. Das erste Mal dauert einige Minuten, weil zwölf Monate nachgerechnet werden. Danach geht es jede Nacht schnell.</p></div>`
      : tabelle(l) + einzeln(l.find(w => w.symbol === fokus));
  }

  async function holen() {
    if (holt) return;
    holt = true;
    try { const neu = await api.get('/api/tagestraining'), anders = JSON.stringify(neu) !== JSON.stringify(stand); stand = neu; fehler = ''; if (anders || !$('#ttChips')) zeichnen(); }
    catch (e) { fehler = e.message; if (!stand) zeichnen(); }
    finally { holt = false; }
    clearTimeout(uhr);
    if (offen) uhr = setTimeout(holen, !stand?.bereit || stand.werte.some(w => w.rechnet) ? 3000 : 60000);
  }
  async function setzen(aktien) {
    try { await api.post('/api/tagestraining/aktien', { aktien }); } catch (e) { toast('Tagestraining', e.message, 'err'); }
    await holen();
  }
  const auswahl = () => (stand?.werte || []).map(({ symbol, name }) => ({ symbol, name }));
  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr, el = $('#ttTreffer');
    if (q.trim().length < 2) { el.innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      try {
        const r = await api.get('/api/search?q=' + encodeURIComponent(q.trim()));
        if (nr === suchNr) el.innerHTML = r.slice(0, 8).map(x => `<button type="button" data-dazu="${esc(x.symbol)}" data-name="${esc(x.name)}"><b>${esc(x.name)}</b> <span class="muted">${esc(x.symbol)}</span></button>`).join('') || '<span class="muted">Nichts gefunden</span>';
      } catch (e) { if (nr === suchNr) el.innerHTML = `<span class="neg">${esc(e.message)}</span>`; }
    }, 300);
  }

  ziel().addEventListener('input', e => { if (e.target.id === 'ttSuche') suchen(e.target.value); });
  ziel().addEventListener('keydown', e => { if (e.target.id === 'ttSuche' && e.key === 'Enter') { e.preventDefault(); $('#ttTreffer button')?.click(); } });
  ziel().addEventListener('click', async e => {
    const dazu = e.target.closest('[data-dazu]'), weg = e.target.closest('[data-weg]'), f = e.target.closest('[data-fokus]');
    if (f) { fokus = f.dataset.fokus; zeichnen(); }
    else if (dazu && stand) {
      const { dazu: symbol, name } = dazu.dataset, l = auswahl();
      $('#ttSuche').value = ''; $('#ttTreffer').innerHTML = ''; fokus = symbol;
      if (!l.some(x => x.symbol === symbol)) await setzen([...l, { symbol, name }]); else zeichnen();
    } else if (weg) {
      const w = stand.werte.find(x => x.symbol === weg.dataset.weg);
      if (w && await fragen(`${w.name} herausnehmen? Die Ergebnisse dieser Aktie werden gelöscht.`)) await setzen(auswahl().filter(x => x.symbol !== w.symbol));
    }
  });
  window.tagestrainingAnzeigen = v => {
    const reiter = $('#tabs [data-view=tagestraining]');
    if (!reiter || !kann('tagestraining') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'tagestraining';
    if (auf === offen) return;
    offen = auf; clearTimeout(uhr);
    if (auf) { zeichnen(); holen(); }
  };
})();
