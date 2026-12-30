'use strict';
/* Börsenspiel – Reiter „Coin-Analyse“ (Services/Boerse/BoersenCoinAnalyse.cs): je Münze messen, wie sie tickt, dazu mit älteren Kursen die beste Regel suchen und sie an den letzten vier Monaten im
   4-Stunden-Takt prüfen, vier Abschnitte zu 30 Tagen. Große Zahl: Abstand zum Halten, zusammengezählt und durch 4. Der Server hält den Stand nur im Speicher, das letzte fertige Ergebnis liegt im Browser. */
(() => {
  const ABLAGE = 'boerse-coinanalyse', WAHL = 'boerse-coinwahl', COIN = /-(EUR|USD)$/;
  const lesen = (k, sonst) => { try { return JSON.parse(localStorage.getItem(k)) ?? sonst; } catch { return sonst; } };
  const merken = (k, x) => { try { localStorage.setItem(k, JSON.stringify(x)); } catch { /* voll oder gesperrt: dann eben nicht */ } };
  let stand = null, alt = lesen(ABLAGE, null), wahl = lesen(WAHL, [{ symbol: 'BTC-EUR', name: 'Bitcoin' }]), liste = [], offen = false, uhr = 0, holt = false, fokus = '', suchUhr = 0, suchNr = 0;
  const ziel = () => $('#v-coinanalyse'), hoechstens = () => stand?.hoechstens || 6;
  const z1 = x => nf(1, 1).format(x), pkt = x => `${x > .049 ? '+' : ''}${z1(Math.abs(x) < .05 ? 0 : x)}`, farbe = x => (Math.abs(x) < .05 ? '' : cls(x)), proz = x => `${pkt(x)} %`;
  const datum = ts => new Date(ts * 1000).toLocaleDateString('de-DE', { timeZone: 'UTC' }), kurz = ts => new Date(ts * 1000).toLocaleDateString('de-DE', { day: 'numeric', month: 'short', timeZone: 'UTC' });
  const URTEIL = {
    besser: ['War besser als Halten', 'pos'], gemischt: ['Etwas besser, aber nicht sicher', ''], weniger: ['Nur besser, weil weniger Geld drin war', ''],
    halten: ['Halten war besser', 'neg'], nie: ['Hat nie gekauft', ''], nichts: ['Nichts gefunden, Halten war besser', 'neg'],
  };

  const rahmen = () => `<div class="panel"><div class="panel-head"><h2>Coin-Analyse</h2></div>
      <p class="pg-text">Für jede Münze wird erst gemessen, wie sie tickt. Dann sucht der Server mit älteren Kursen die Regel, die am besten passt, und prüft sie an den <b>letzten 4 Monaten</b> im 4-Stunden-Takt. Diese 4 Monate sieht die Suche vorher nicht.</p>
      <div class="ks-wahl"><label class="field" style="position:relative"><span>Münze dazunehmen</span><input id="caSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="caTreffer" class="ks-treffer"></div></label><div class="chips ks-chips" id="caChips"></div></div>
      <div class="btns" style="margin-top:14px"><button type="button" class="btn" id="caStart"></button><button type="button" class="btn ghost" id="caStopp" hidden>Abbrechen</button></div>
      <div class="ks-lade" id="caLade" style="margin-top:16px" hidden><div class="ks-lade-kopf"><b id="caProzent"></b><span id="caSchritt" role="status"></span></div><div class="ks-lade-bahn" id="caBahn" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-label="Fortschritt der Analyse"><i></i></div></div></div>
    <div id="caErgebnis"></div>`;

  function kopf() {
    const an = new Set(wahl.map(x => x.symbol)), laeuft = !!stand?.laeuft;
    $('#caChips').innerHTML = [...wahl, ...liste.filter(x => !an.has(x.symbol))].slice(0, 26).map(x => `<button type="button" class="chip${an.has(x.symbol) ? ' an' : ''}" data-coin="${esc(x.symbol)}" data-name="${esc(x.name)}" aria-pressed="${an.has(x.symbol)}">${an.has(x.symbol) ? '✓ ' : ''}${esc(x.name)}</button>`).join('');
    const k = $('#caStart');
    k.disabled = laeuft || !wahl.length;
    k.textContent = laeuft ? 'Rechnet …' : !wahl.length ? 'Wähle eine Münze' : wahl.length === 1 ? `${wahl[0].name} analysieren` : `${wahl.length} Münzen analysieren`;
    $('#caStopp').hidden = $('#caLade').hidden = !laeuft;
    if (!laeuft) return;
    const p = Math.round(stand.anteil * 100);
    $('#caProzent').textContent = `${p} %`; $('#caSchritt').textContent = `${stand.gerade ? stand.gerade + ': ' : ''}${stand.schritt}`;
    $('#caBahn').style.setProperty('--p', `${p}%`); $('#caBahn').setAttribute('aria-valuenow', p);
  }

  const punkt = (titel, wert, heisst) => `<li style="margin-bottom:10px"><b>${titel}:</b> ${wert}<br><span class="muted">Das heißt: ${heisst}</span></li>`;
  const ART = {
    trend: ['Bewegungen setzen sich eher fort', 'Ausprobiert wurden nur Regeln, die kaufen, wenn der Kurs steigt.'],
    zurueck: ['Bewegungen kehren sich eher um', 'Ausprobiert wurden nur Regeln, die nach einem Rückgang kaufen.'],
    offen: ['Kein klares Muster', 'Was gestern war, sagt hier fast nichts über morgen. Deshalb wurden beide Arten von Regeln ausprobiert.'],
  };

  function vergleich(l) {
    return `<div class="panel"><div class="panel-head"><h2>Deine Münzen im Vergleich</h2><span class="muted">Klick zeigt die Einzelheiten</span></div><div class="table-wrap"><table class="tbl"><thead><tr><th>Münze</th><th class="r">Gegen Halten, je 30 Tage</th><th class="r">Regel</th><th class="r">Nur halten</th><th class="r">Abschnitte besser</th><th>Urteil</th></tr></thead><tbody>${l.map(c => !c.bereit
      ? `<tr><td><b>${esc(c.name)}</b></td><td colspan="5" class="muted" style="white-space:normal">${esc(c.hinweis)}</td></tr>`
      : `<tr><td><button type="button" class="btn ghost small" data-fokus="${esc(c.symbol)}" aria-pressed="${c.symbol === fokus}">${c.symbol === fokus ? '✓ ' : ''}${esc(c.name)}</button></td><td class="r ${c.regel ? farbe(c.regel.abstand) : ''}"><b>${c.regel ? pkt(c.regel.abstand) : '–'}</b></td><td class="r">${c.regel ? proz(c.regel.ertrag) : '–'}</td><td class="r">${proz(c.halten)}</td><td class="r">${c.regel ? `${c.regel.besser} von 4` : '–'}</td><td class="${URTEIL[c.urteil][1]}">${URTEIL[c.urteil][0]}</td></tr>`).join('')}</tbody></table></div></div>`;
  }

  function fazit(c) {
    const r = c.regel, g = c.gewuerfelt;
    if (!r) return 'Keine Regel war in den älteren Kursen besser als Halten. Dann ist Halten das beste Ergebnis.';
    const wuerfel = g ? ` Zum Vergleich: Von ${g.zahl} zufällig gewürfelten Regeln waren ${nf(0).format(g.schlechter)} % schlechter als diese.` : '';
    return ({
      besser: `Die Regel war in ${r.besser} von 4 Abschnitten besser als Halten, und das lag auch an den Zeitpunkten. Das ist ein gutes Zeichen, aber kein Beweis: Vier Monate sind kurz.`,
      gemischt: `Im Schnitt war die Regel besser als Halten, aber nicht deutlich genug. Das kann Glück gewesen sein.`,
      weniger: `Die Regel hatte oft kein Geld in der Münze. Das half, weil der Kurs fiel. Die Zeitpunkte zum Kaufen und Verkaufen waren nicht gut.`,
      halten: `Was in den älteren Kursen gut aussah, hat in den letzten 4 Monaten nicht funktioniert. Halten war besser.`,
      nie: `Die Kaufbedingung traf in den 4 Monaten nie zu. Der Abstand zeigt nur, wie der Kurs sich ohne dich bewegt hat.`,
    })[c.urteil] + wuerfel;
  }

  function einzeln(c) {
    const r = c.regel, t = c.tickt, [wort, ton] = URTEIL[c.urteil];
    const rechnung = r && `(${r.abschnitte.map(x => pkt(x.abstand)).join('  ')}) ÷ 4 = ${pkt(r.abstand)}`;
    return `<div class="panel"><div class="panel-head"><h2>${esc(c.name)}</h2><span class="muted">Stand ${datum(c.stand)}</span></div>
      <div class="ca-gross">${r ? `<b class="${farbe(r.abstand)}">${pkt(r.abstand)}</b><span>Prozentpunkte ${r.abstand >= 0 ? 'besser' : 'schlechter'} als Halten, je 30 Tage<br><span class="muted">${rechnung}</span></span>` : `<b>${proz(c.halten)}</b><span>je 30 Tage mit Halten</span>`}</div>
      <p class="pg-text"><b class="${ton}">${wort}.</b> ${fazit(c)}</p>
      ${r ? `<div class="table-wrap"><table class="tbl"><thead><tr><th>Abschnitt</th><th class="r">Regel</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Käufe</th><th class="r">Verkäufe</th></tr></thead><tbody>${r.abschnitte.map((x, i) => `<tr><td>${i + 1}. ${kurz(x.von)} bis ${kurz(x.bis - 1)}</td><td class="r">${proz(x.ertrag)}</td><td class="r">${proz(x.halten)}</td><td class="r ${farbe(x.abstand)}"><b>${pkt(x.abstand)}</b></td><td class="r">${x.kaeufe}</td><td class="r">${x.verkaeufe}</td></tr>`).join('')}
        <tr><td><b>Schnitt</b></td><td class="r"><b>${proz(r.ertrag)}</b></td><td class="r"><b>${proz(c.halten)}</b></td><td class="r ${farbe(r.abstand)}"><b>${pkt(r.abstand)}</b></td><td class="r">${r.abschnitte.reduce((s, x) => s + x.kaeufe, 0)}</td><td class="r">${r.abschnitte.reduce((s, x) => s + x.verkaeufe, 0)}</td></tr></tbody></table></div>
        <small class="hint">Jeder Abschnitt beginnt neu mit 10.000 und ohne Bestand. Deine Gebühren sind bei der Regel abgezogen. Was am Ende noch gehalten wird, zählt mit seinem Kurs.</small>` : ''}</div>
    ${r ? `<div class="panel"><div class="panel-head"><h2>Die beste gefundene Regel</h2></div><ul class="ca-liste"><li><b>Kaufen, wenn</b> ${esc(r.kaufen)}</li><li><b>Alles verkaufen, wenn</b> ${esc(r.verkaufen)}</li><li><b>Danach warten:</b> ${r.pause} ${r.pause === 1 ? 'Tag' : 'Tage'}</li></ul>
      <ul class="ca-liste">${punkt('In den älteren Kursen', `${pkt(r.gelernt.timing)} Punkte je 30 Tage durch gute Zeitpunkte, in den letzten 4 Monaten ${pkt(r.timing)}`, r.timing <= 0 ? 'Vom Vorsprung ist nichts übrig geblieben. Die Regel passte vor allem zur Vergangenheit.' : r.timing < r.gelernt.timing / 2 ? 'Vom Vorsprung ist weniger als die Hälfte übrig geblieben. Das ist normal, weil nach dem Besten gesucht wurde.' : 'Ein guter Teil des Vorsprungs hat sich gehalten.')}
      ${punkt('Geld in der Münze', `im Schnitt ${nf(0).format(r.gelernt.imMarkt)} % der Zeit`, 'Den Rest der Zeit liegt das Geld still. Fällt der Kurs, hilft das. Steigt er, kostet es.')}
      ${c.gewuerfelt ? punkt('Gewürfelte Regeln', `im Schnitt ${pkt(c.gewuerfelt.abstand)} gegen Halten`, c.gewuerfelt.abstand > 0 ? 'In diesen 4 Monaten war es leicht, besser als Halten zu sein. Das gelang sogar mit Zufall.' : 'Mit Zufall war Halten in diesen 4 Monaten nicht zu schlagen.') : ''}</ul></div>` : ''}
    <div class="panel"><div class="panel-head"><h2>So tickt ${esc(c.name)}</h2><span class="muted">gemessen von ${datum(c.lernVon)} bis ${datum(c.lernBis)}</span></div><ul class="ca-liste">
      ${punkt('Schwankung', `${nf(0).format(t.jahr)} % im Jahr`, t.jahr < 45 ? 'Für eine Münze ist das ruhig.' : t.jahr < 80 ? 'Das schwankt kräftig, für eine große Münze ist es normal.' : 'Das schwankt sehr stark. Große Verluste in kurzer Zeit sind normal.')}
      ${punkt('Normaler Rückgang', `in 9 von 10 Fällen höchstens ${z1(t.dip90)} % in den ${nf(0).format(t.dipTage)} Tagen nach einem Kauf, im schlimmsten Fall ${nf(0).format(t.dipMax)} %`, `Eine enge Verlustgrenze würde hier ständig auslösen. Ausprobiert wurden Grenzen von ${nf(0).format(t.eng)} bis ${nf(0).format(t.weit)} %.`)}
      ${punkt('Muster', ART[t.art][0], ART[t.art][1])}</ul>
      <small class="hint">${nf(0).format(c.probiert)} Regeln wurden ausprobiert, jede an ${c.zeitraeume} Zeiträumen zu 30 Tagen.</small></div>
    <div class="panel"><div class="panel-head"><h2>Kurs der letzten 4 Monate</h2></div><div class="chart" id="caKurve" style="height:240px"></div></div>
    <p class="warn">Das Ergebnis zeigt, was zuletzt funktioniert hätte. Es sagt nicht voraus, was die Münze als Nächstes macht.</p>`;
  }

  function ergebnis() {
    // Ein fertiger Server-Stand geht vor, sonst das zuletzt Aufgehobene. Während gerechnet wird, erscheinen fertige Münzen schon.
    const l = stand?.coins?.length ? stand.coins : stand?.laeuft ? [] : alt?.coins || [];
    const da = l.filter(x => x.bereit);
    if (!da.some(x => x.symbol === fokus)) fokus = da[0]?.symbol || '';
    const c = da.find(x => x.symbol === fokus);
    $('#caErgebnis').innerHTML = !l.length ? (stand?.laeuft ? '' : '<div class="panel"><p class="muted" style="margin:0">Wähle oben eine oder mehrere Münzen und starte die Analyse.</p></div>') : `${l.length > 1 || !c ? vergleich(l) : ''}${c ? einzeln(c) : ''}`;
    if (c) lineChart($('#caKurve'), c.kurve);
  }
  function zeichnen(alles = true) { if (!$('#caStart')) ziel().innerHTML = rahmen(); kopf(); if (alles) ergebnis(); }

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      const vorher = stand, neu = stand = await api.get('/api/coinanalyse');
      if (neu.da && !neu.laeuft && neu.coins.length && alt?.beginn !== neu.beginn) { alt = { beginn: neu.beginn, coins: neu.coins }; merken(ABLAGE, alt); }
      if (vorher?.laeuft && !neu.da) toast('Coin-Analyse', 'Der Server wurde neu gestartet. Starte die Analyse bitte noch einmal.', 'err');
      if (offen) zeichnen(!vorher || vorher.laeuft !== neu.laeuft || vorher.beginn !== neu.beginn || vorher.coins?.length !== neu.coins?.length);
    } catch (e) { if (offen && !stand) $('#caErgebnis').innerHTML = `<div class="panel"><p class="neg" style="margin:0">${esc(e.message)}</p></div>`; }
    finally { holt = false; }
    clearTimeout(uhr);
    if (offen && stand?.laeuft) uhr = setTimeout(holen, 1000);
  }
  async function starten() {
    $('#caStart').disabled = true;
    try { await api.post('/api/coinanalyse/starten', { coins: wahl }); fokus = ''; } catch (e) { toast('Coin-Analyse', e.message, 'err'); }
    await holen(); kopf();
  }
  function waehlen(symbol, name) {
    const drin = wahl.some(x => x.symbol === symbol);
    if (!drin && wahl.length >= hoechstens()) return toast('Coin-Analyse', `Höchstens ${hoechstens()} Münzen auf einmal. Nimm erst eine heraus.`, 'err');
    wahl = drin ? wahl.filter(x => x.symbol !== symbol) : [...wahl, { symbol, name }];
    merken(WAHL, wahl); $('#caSuche').value = ''; $('#caTreffer').innerHTML = ''; kopf();
  }
  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr, el = $('#caTreffer');
    if (q.trim().length < 2) { el.innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      try {
        const r = (await api.get('/api/search?q=' + encodeURIComponent(q.trim()))).filter(x => COIN.test(x.symbol));
        if (nr === suchNr) el.innerHTML = r.slice(0, 8).map(x => `<button type="button" data-coin="${esc(x.symbol)}" data-name="${esc(x.name)}"><b>${esc(x.name)}</b> <span class="muted">${esc(x.symbol)}</span></button>`).join('') || '<span class="muted">Keine Münze gefunden</span>';
      } catch (e) { if (nr === suchNr) el.innerHTML = `<span class="neg">${esc(e.message)}</span>`; }
    }, 300);
  }

  ziel().addEventListener('input', e => { if (e.target.id === 'caSuche') suchen(e.target.value); });
  ziel().addEventListener('keydown', e => { if (e.target.id === 'caSuche' && e.key === 'Enter') { e.preventDefault(); $('#caTreffer button')?.click(); } });
  ziel().addEventListener('click', async e => {
    const n = q => e.target.closest(q), c = n('[data-coin]'), f = n('[data-fokus]');
    if (n('#caStart')) starten();
    else if (n('#caStopp')) { try { await api.post('/api/coinanalyse/abbrechen', {}); } catch (x) { toast('Coin-Analyse', x.message, 'err'); } holen(); }
    else if (c) waehlen(c.dataset.coin, c.dataset.name);
    else if (f) { fokus = f.dataset.fokus; ergebnis(); }
  });
  window.coinAnalyseAnzeigen = v => {
    const reiter = $('#tabs [data-view=coinanalyse]');
    if (!reiter || !kann('coinanalyse') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'coinanalyse';
    if (auf === offen) return;
    offen = auf; clearTimeout(uhr);
    if (!auf) return;
    zeichnen(); holen();
    if (!liste.length) fetch('krypto-indizes.json').then(r => r.json()).then(d => { liste = d.indizes.slice(0, 2).flatMap(i => i.werte.map(([symbol, name]) => ({ symbol, name }))); if (offen) kopf(); }).catch(() => { /* dann bleibt die Suche */ });
  };
})();
