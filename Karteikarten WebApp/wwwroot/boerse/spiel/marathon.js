'use strict';
/* Börsenspiel – Reiter „Marathon“ (Services/Boerse/BoersenMarathon.cs): ein großer Startknopf wie beim Speedtest, dann
   rechnet der Server stundenlang Aktie um Aktie auf beiden CPUs. Die Seite zeigt nur den Stand; sie darf zu sein. */
(() => {
  const ziel = () => $('#v-marathon');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const uhrzeit = s => { s = Math.max(0, Math.round(s)); return `${Math.floor(s / 3600)}:${String(Math.floor(s / 60) % 60).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; };
  let st = null, uhr = null, offen = false, holt = false, ordnung = 'neu', bereich = 'lauf', indizes = [];
  const anlegen = new Set();   // Zeilen, aus denen gerade ein Fonds wird (ältere rechnet der Server dafür nach)
  const auf_ = new Set();   // aufgeklappte Aktien im Verlauf
  const wahl = { stunden: '5', liste: 'alle', staerke: '8-12', grundstock: '50', takt: 'wechsel', jahre: '0', laenge: 'beides', quote: '5', nachversuche: '1', versuche: '3', duelle: '1' };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-marathon') || '{}')); } catch { /* Vorgaben */ }
  // Bis zum 27.12.2026 hieß „Voll“ hier „2-2“ (wenige große Rechnungen). Gemerkt lief das unbemerkt mit 4 statt 20 Instanzen weiter.
  if (!['8-12', '4-6', '20-0', '0-20'].includes(wahl.staerke)) wahl.staerke = '8-12';

  function tacho() {
    const l = st.lauf, an = l?.aktiv, rest = an ? (l.pausiert ? l.rest : l.ende - st.jetzt) : 0;
    const anteil = an ? Math.max(0, Math.min(100, 100 * (1 - rest / Math.max(1, l.ende - l.beginn)))) : 0;
    return `<div class="ma-ring${an ? ' an' : ''}" style="--p:${anteil}">
      ${l?.pausiert ? `<div class="ma-mitte"><b style="font-size:34px">Pause</b><span>noch ${uhrzeit(rest)}</span></div>`
        : an ? `<div class="ma-mitte"><span class="muted">Aktien je Stunde</span><b>${nf(0).format(st.tempo)}</b>
          <span>noch ${uhrzeit(rest)}</span></div>`
        : `<button type="button" class="ma-los" id="maStart"${st.fremd ? ' disabled' : ''}>START</button>`}</div>`;
  }
  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-ma="${id}">${werte.map(([w, t]) =>
    `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;

  const LAENGE = { kurz: 'kurz', beides: 'kurz und lang', lang: 'lang' };
  const felder = mitDauer => `<div class="ma-felder">
        ${mitDauer ? feld('stunden', 'Dauer', [['1', '1 Stunde'], ['3', '3 Stunden'], ['5', '5 Stunden'], ['8', '8 Stunden'], ['12', '12 Stunden'], ['24', '24 Stunden']]) : ''}
        ${feld('liste', 'Aktien', [['alle', 'Alle Indizes gemischt'], ...indizes.map(i => [i.id, `${i.name} – ${i.anzahl}`])])}
        ${feld('takt', 'Takt', [['wechsel', '12 Stunden und 1 Tag im Wechsel'], ['4h', '4 Stunden'], ['12h', '12 Stunden'], ['1d', '1 Tag'], ['2d', '2 Tage'], ['1wk', '1 Woche']])}
        ${feld('jahre', 'Zeitspanne', [['0', 'Passend zum Takt'], ['1', '1 Jahr'], ['1.5', '1,5 Jahre'], ['2', '2 Jahre'], ['3', '3 Jahre'], ['5', '5 Jahre'], ['10', '10 Jahre']])}
        ${feld('versuche', 'Versuche je Aktie', [['1', '1 Versuch'], ['3', '3 Versuche'], ['5', '5 Versuche'], ['10', '10 Versuche']])}
        ${feld('laenge', 'Rechenlänge', [['beides', 'Kurz und lang vergleichen'], ['kurz', 'Nur kurz (viele Aktien)'], ['lang', 'Nur lang (wenige Aktien)']])}
        ${feld('quote', 'Wie oft handeln', [['5', 'Selten (bis 5 je 100 Takte)'], ['15', 'Mittel (bis 15)'], ['0', 'Egal']])}
        ${feld('grundstock', 'Grundstock halten', [['0', 'aus'], ['50', '50 %'], ['75', '75 %']])}
        ${feld('nachversuche', 'Nach einem Minus', [['1', 'Feinere Raster versuchen'], ['0', 'Weiter zur nächsten Aktie']])}
        ${kann('live') ? feld('duelle', 'Dazulernen', [['1', 'Meister gegen Herausforderer (halbe Kraft)'], ['0', 'Aus']]) : ''}
        ${feld('staerke', 'Was rechnet', [['8-12', 'Voll: 8 Kauf + 12 Tief'], ['4-6', 'Halb: 4 Kauf + 6 Tief'], ['20-0', 'Nur Kauftraining (20 zugleich)'], ['0-20', 'Nur Tiefentraining (20 zugleich)']])}</div>
      <p class="muted" style="text-align:center">Kursdaten in Stunden gibt es nur für rund zwei Jahre, 4- und 12-Stunden-Takte werden deshalb gekürzt.
        „Lang“ rechnet beim Kauftraining 800 statt 40 Runden, beim Tiefentraining 3.000 statt 40.</p>`;

  function kopf() {
    const l = st.lauf;
    if (l?.pausiert) return `<p class="muted" style="text-align:center">Du kannst die Einstellungen ändern. Sie gelten ab dem Fortsetzen; angefangene Aktien rechnet der Marathon neu.</p>
      ${felder(false)}
      <div class="btns" style="justify-content:center"><button type="button" class="btn primary" id="maWeiter">Fortsetzen</button>
        <button type="button" class="btn ghost" id="maStopp">Abbrechen</button></div>`;
    if (l?.aktiv) return `<div class="cards ma-karten">
        <div class="card"><div class="l">Aktien mit Ergebnis</div><div class="v">${nf(0).format(st.fertig)}</div></div>
        <div class="card"><div class="l">Trainings gerechnet</div><div class="v">${nf(0).format(st.laeufe)}</div></div>
        <div class="card"><div class="l">Auslastung des Servers</div><div class="v">${nf(0).format(st.last)} %</div></div>
        <div class="card"><div class="l">Ende</div><div class="v">${new Date(l.ende * 1000).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' })}</div><div class="s muted">${esc(l.listenName)}</div></div></div>
      <p class="muted" style="text-align:center">${l.arten.map(x => `${esc(x.takt)} über ${nf(0, 1).format(x.jahre)} Jahre`).join(' und ')} · ${l.versuche > 1 ? `${l.versuche} Versuche je Aktie` : '1 Versuch je Aktie'} · rechnet ${LAENGE[l.laenge] || ''}
        · Handel ${l.quote > 0 ? `bis ${nf(0).format(l.quote)} je 100 Takte` : 'ohne Grenze'} · Grundstock ${l.grundstock > 0 ? `${nf(0).format(l.grundstock)} %` : 'aus'}</p>
      ${l.duelle ? `<p class="muted" style="text-align:center">Jede zweite Instanz rechnet Meister gegen Herausforderer. <button type="button" class="btn ghost small" id="maLive">Live ansehen</button></p>` : ''}
      ${st.warten > 0 ? `<p class="muted">Der Kursdienst bremst. Bis dahin rechnet der Marathon mit den Kursen, die schon da sind.</p>` : ''}
      <div class="ma-laufend">${st.laufend.map(x => `<div>${kursLink(x.symbol, x.name)}
        <span class="muted">${x.tief ? 'Tiefentraining' : 'Kauftraining'} · ${esc(x.taktName)}</span>
        <div class="ma-balken"><i style="width:${Math.max(2, x.stand?.prozent || 0)}%"></i></div>
        <small class="muted">${nf(0).format(x.stand?.prozent || 0)} % · ${esc(x.stand?.was || 'startet')}</small></div>`).join('')}</div>
      <div class="btns" style="justify-content:center"><button type="button" class="btn" id="maPause">Pause</button>
        <button type="button" class="btn ghost" id="maStopp">Abbrechen</button></div>
      <p class="muted" style="text-align:center"><small>Zum Ändern der Einstellungen erst auf Pause drücken.</small></p>`;
    return `${st.fremd ? '<p class="muted" style="text-align:center">Gerade läuft der Marathon eines anderen Spielers.</p>' : ''}
      ${felder(true)}
      <p class="muted" style="text-align:center">Läuft auf dem Server weiter, auch wenn du die Seite schließt.</p>`;
  }

  function auswertung() {
    const g = st.gruppen.filter(x => x.zahl > 0);
    if (!g.length) return bereichWahl();
    return `${bereichWahl()}<div class="panel"><div class="panel-head"><h2>Auswertung</h2><span class="muted">${nf(0).format(g[0].zahl)} Aktien gerechnet${
        st.fehler ? ` · ${nf(0).format(st.fehler)} ohne Ergebnis` : ''}</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Läufe</th><th class="r">Training</th><th class="r">Nur halten</th><th class="r">Unterschied</th>
        <th class="r" title="Die Hälfte der Läufe liegt darüber, die Hälfte darunter">Mittlerer Lauf</th><th class="r">Besser als Halten</th></tr>
        ${g.map(x => `<tr><td><b>${esc(x.name)}</b></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.training)}">${proz(x.training)}</td>
          <td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(x.training - x.halten)}"><b>${proz(x.training - x.halten)}</b></td>
          <td class="r ${klasse(x.mitte)}">${proz(x.mitte)}</td><td class="r">${nf(0).format(x.besser)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Alles aus dem Prüfteil. Hier zählt der Durchschnitt über viele Aktien, nicht die beste einzelne. Lange Läufe und Nachversuche stehen darunter getrennt.</small></div>${mehrfach()}${langesRechnen()}${nachversuche()}`;
  }

  function bereichWahl() {
    if (!st.lauf || !st.gesamt) return '';
    const k = (id, t) => `<button type="button" class="btn ghost small${bereich === id ? ' gewaehlt' : ''}" data-ma-bereich="${id}">${t}</button>`;
    return `<div class="btns" style="margin:0 0 10px">${k('lauf', 'Nur dieser Marathon')}${k('alle', 'Alle bisherigen')}</div>`;
  }

  function mehrfach() {
    const m = st.mehrfach;
    if (!m) return '';
    const z = (name, x, text) => `<tr><td><b>${name}</b><br><span class="muted">${text}</span></td><td class="r ${klasse(x)}"><b>${proz(x)}</b></td></tr>`;
    return `<div class="panel"><div class="panel-head"><h2>Hilft es, den besten Versuch zu nehmen?</h2><span class="muted">${nf(0).format(m.zahl)} Aktien, im Schnitt ${nf(0, 1).format(m.versuche)} Versuche</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Welcher Versuch zählt</th><th class="r">Abstand zum Halten</th></tr>
        ${z('Der erste', m.erster, 'ohne Auswahl')}
        ${z('Der beste im Lernteil', m.lernteil, 'so könntest du wirklich auswählen, denn der Lernteil ist vorher bekannt')}
        ${z('Der beste im Prüfteil', m.bester, 'steht so im Verlauf, lässt sich aber erst hinterher wissen')}</table></div>
      <small class="hint">Liegt nur die letzte Zeile vorn, war es Glück.</small></div>`;
  }

  function langesRechnen() {
    if (!st.lang.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Lohnt sich langes Rechnen?</h2><span class="muted">Dieselbe Aktie, derselbe Seed, einmal kurz und einmal lang</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Aktien</th><th class="r">Kurz: Abstand zum Halten</th><th class="r">Lang: Abstand zum Halten</th><th class="r">Mittlere Änderung</th><th class="r">Lang besser</th><th class="r">Lang schlechter</th></tr>
        ${st.lang.map(x => `<tr><td><b>${esc(x.name)}</b></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.kurz)}">${proz(x.kurz)}</td>
          <td class="r ${klasse(x.lang)}">${proz(x.lang)}</td><td class="r ${klasse(x.mitte)}"><b>${proz(x.mitte)}</b></td><td class="r">${nf(0).format(x.besser)} %</td><td class="r">${nf(0).format(x.schlechter)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Aussagekräftig wird das erst ab rund 100 Aktien.</small></div>`;
  }

  function nachversuche() {
    if (!st.nach.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Hilft ein feineres Raster?</h2><span class="muted">Nur Aktien, bei denen der erste Versuch hinter dem Halten lag</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Nachversuch</th><th class="r">Läufe</th><th class="r">Erster Versuch</th><th class="r">Unterschied jetzt</th><th class="r">Jetzt im Plus</th></tr>
        ${st.nach.map(x => `<tr><td><b>${x.versuch === 'fein' ? `Raster ${nf(0, 2).format(x.weite)}` : 'Kontrolle: Raster 1, anderer Seed'}</b></td><td class="r">${nf(0).format(x.zahl)}</td>
          <td class="r ${klasse(x.erster)}">${proz(x.erster)}</td><td class="r ${klasse(x.unterschied)}"><b>${proz(x.unterschied)}</b></td><td class="r">${nf(0).format(x.besser)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Ein feineres Raster hilft nur, wenn es besser abschneidet als die Kontrolle. Besser als der erste Versuch wird man schon durch neues Würfeln.</small></div>`;
  }

  const TAKT = { '4 Stunden': '4h', '12 Stunden': '12h', '1 Tag': '1d', '2 Tage': '2d', '1 Woche': '1wk' };
  const ART = { normal: '', wieder: ' · anderer Seed', lang: ' · lang', kontrolle: ' · Kontrolle' };
  const zeile = (z, knopf, unter) => `<tr${unter ? ' class="fonds-unter"' : ''}><td class="muted">${unter ? '' : dt(z.ts)}</td>
      <td>${unter ? `<span class="muted">↳ ${z.versuch === 'normal' ? 'erster Versuch' : 'weiterer Versuch'}</span>` : `${kursLink(z.symbol, z.name)}<br><span class="muted">${esc(z.symbol)}</span>${knopf ? `<br>${knopf}` : ''}`}</td>
      <td class="muted">${z.tief ? 'Tief' : 'Kauf'} · ${esc(z.taktName)}${z.versuch === 'fein' ? ` · Raster ${nf(0, 2).format(z.weite)}` : ART[z.versuch] || ''}<br>${nf(0, 1).format(z.jahre)} Jahre · ${nf(0).format(z.sekunden)} s</td>
      ${z.fehler ? `<td colspan="4" class="muted" style="white-space:normal">${esc(z.fehler)}</td>` : `<td class="r ${klasse(z.pruef)}"><b>${proz(z.pruef)}</b></td>
      <td class="r ${klasse(z.halten)}">${proz(z.halten)}</td><td class="r ${klasse(z.pruef - z.halten)}"><b>${proz(z.pruef - z.halten)}</b></td><td class="r">${nf(0).format(z.handel)}</td>`}
      <td class="r">${unter || z.fehler ? '' : `<button type="button" class="btn ghost small" data-ma-pruef="${esc(z.symbol)}" data-n="${esc(z.name || z.symbol)}" data-t="${esc(z.taktName)}" data-j="${z.jahre}">Auf Zeitspanne prüfen</button>${kann('liveindex') ? ` <button type="button" class="btn ghost small" data-ma-live="${esc(z.symbol)}" data-n="${esc(z.name || z.symbol)}">Live verbessern</button>` : ''}${kann('marathonfonds') ? ` <button type="button" class="btn ghost small" data-ma-fonds="${esc(JSON.stringify({ ts: z.ts, symbol: z.symbol, tief: +z.tief, versuch: z.versuch, weite: z.weite, seed: z.seed }))}"${anlegen.has(`${z.symbol}|${z.ts}`) ? ' disabled' : ''}>${anlegen.has(`${z.symbol}|${z.ts}`) ? 'Wird angelegt …' : 'Als Fonds anlegen'}</button>` : ''}`}</td></tr>`;

  function verlauf() {
    if (!st.zeilen.length) return st.lauf?.aktiv && !st.lauf.pausiert ? `<div class="panel"><div class="panel-head"><h2>Verlauf</h2></div>
      <p class="muted">Noch kein Ergebnis aus diesem Marathon. Eine Aktie erscheint, sobald ihr erster Versuch fertig ist.${st.lauf.laenge === 'lang' || st.lauf.takt === '4h'
        ? ' Langes Rechnen im 4-Stunden-Takt braucht dafür einige Minuten, im Tiefentraining auch mehr als zehn.' : ''}${st.gesamt ? ' Frühere Ergebnisse stehen unter „Alle bisherigen“.' : ''}</p></div>` : '';
    const k = (id, t) => `<button type="button" class="btn ghost small${ordnung === id ? ' gewaehlt' : ''}" data-ma-ord="${id}">${t}</button>`;
    return `<div class="panel"><div class="panel-head"><h2>Verlauf</h2><span class="muted">Liegt auf dem Server und muss nicht geleert werden</span></div>
      <div class="btns" style="margin-bottom:8px">${k('neu', 'Neueste zuerst')}${k('unterschied', 'Abstand zum Halten ↓')}</div>
      <p class="muted" style="margin:0 0 8px">Gezeigt wird der beste Versuch je Aktie. Die Auswertung oben zählt immer den ersten: Wer hinterher den besten heraussucht, zählt Glück mit.</p>
      <div class="table-wrap"><table class="tbl"><tr><th>Gerechnet</th><th>Wertpapier</th><th>Training</th><th class="r">Wertsteigerung</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Handel</th><th></th></tr>
        ${st.zeilen.map(({ erste: z, weitere }) => {
          const id = `${z.symbol}|${z.tief}|${z.ts}`, zu = !auf_.has(id);
          return zeile(z, weitere.length ? `<button type="button" class="btn ghost small" data-ma-auf="${esc(id)}" aria-expanded="${!zu}">${zu ? '▸' : '▾'} bester von ${weitere.length + 1} Versuchen</button>` : '')
            + (zu ? '' : weitere.map(x => zeile(x, '', true)).join(''));
        }).join('')}</table></div>
      ${st.zahl > st.zeilen.length ? `<small class="hint">Gezeigt werden 100 von ${nf(0).format(st.zahl)} Aktien. In der CSV-Datei stehen alle.</small>` : ''}
      <div class="btns" style="margin-top:12px"><button type="button" class="btn ghost" id="maCsv">Alle als CSV speichern</button>
        ${st.lauf?.aktiv ? '' : '<button type="button" class="btn ghost" id="maLeer">Leeren</button>'}</div></div>`;
  }

  function zeichnen() {
    if (!st) { ziel().innerHTML = '<div class="panel"><p class="muted">Lädt …</p></div>'; return; }
    ziel().innerHTML = `<div class="panel ma">${tacho()}${kopf()}</div>${auswertung()}${verlauf()}`;
    ziel().querySelectorAll('[data-ma]').forEach(s => s.onchange = () => {
      wahl[s.dataset.ma] = s.value;
      try { localStorage.setItem('bh-marathon', JSON.stringify(wahl)); } catch { /* voll */ }
    });
    ziel().querySelectorAll('[data-ma-ord]').forEach(b => b.onclick = () => { ordnung = b.dataset.maOrd; holen(); });
    ziel().querySelectorAll('[data-ma-pruef]').forEach(b => b.onclick = () => window.zeitspannePruefen({
      papiere: [{ symbol: b.dataset.maPruef, name: b.dataset.n }], jahre: +b.dataset.j, takt: TAKT[b.dataset.t], taktName: b.dataset.t, woher: 'aus dem Marathon' }));
    ziel().querySelectorAll('[data-ma-live]').forEach(b => b.onclick = () => window.liveAktie(b.dataset.maLive, b.dataset.n));
    ziel().querySelectorAll('[data-ma-fonds]').forEach(b => b.onclick = async () => {
      const z = JSON.parse(b.dataset.maFonds), id = `${z.symbol}|${z.ts}`;
      anlegen.add(id); b.disabled = true; b.textContent = 'Wird angelegt …';
      try {
        const f = await api.post('/api/marathon/alsfonds', z);
        await refresh();
        toast(`${f.name} angelegt`, 'Er liegt im Reiter „Eigene Fonds“. Gekauft wurde noch nichts.', 'ok');
      } catch (e) { toast('Nicht angelegt', e.message, 'err'); }
      anlegen.delete(id);
      if (offen) zeichnen();
    });
    ziel().querySelectorAll('[data-ma-bereich]').forEach(b => b.onclick = () => { bereich = b.dataset.maBereich; holen(); });
    ziel().querySelectorAll('[data-ma-auf]').forEach(b => b.onclick = () => { auf_.delete(b.dataset.maAuf) || auf_.add(b.dataset.maAuf); zeichnen(); });
    const tun = (id, was) => { const b = $('#' + id); if (b) b.onclick = async () => { b.disabled = true; try { await was(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(); }; };
    const auswahl = () => {
      const [kauf, tief] = wahl.staerke.split('-').map(Number);
      return { stunden: +wahl.stunden, liste: wahl.liste, kauf, tief, grundstock: +wahl.grundstock, takt: wahl.takt, jahre: +wahl.jahre, laenge: wahl.laenge, quote: +wahl.quote, nachversuche: +wahl.nachversuche, versuche: +wahl.versuche, duelle: +wahl.duelle };
    };
    if ($('#maLive')) $('#maLive').onclick = () => setView('live');
    tun('maStart', () => { bereich = 'lauf'; return api.post('/api/marathon/starten', auswahl()); });
    tun('maPause', async () => {
      await api.post('/api/marathon/pausieren', {});
      // Die Felder zeigen, womit er gerade lief, nicht eine alte Auswahl aus diesem Browser.
      const l = st.lauf;
      Object.assign(wahl, { liste: l.liste, takt: l.takt, jahre: String(l.jahre), laenge: l.laenge, quote: String(l.quote), grundstock: String(l.grundstock), nachversuche: l.nachversuche ? '1' : '0', versuche: String(l.versuche || 1), duelle: l.duelle ? '1' : '0', staerke: `${l.kauf}-${l.tief}` });
    });
    tun('maWeiter', () => api.post('/api/marathon/fortsetzen', auswahl()));
    tun('maStopp', async () => { if (await fragen('Den Marathon abbrechen? Die Ergebnisse bleiben erhalten.')) await api.post('/api/marathon/stoppen', {}); });
    tun('maLeer', async () => { if (await fragen('Alle Ergebnisse des Marathons löschen?')) await api.post('/api/marathon/leeren', {}); });
    tun('maCsv', async () => {
      const z = (await api.get('/api/marathon/alle')).zeilen, k = v => String(v ?? '').replace('.', ',');
      const text = [['Gerechnet', 'Kürzel', 'Name', 'Training', 'Takt', 'Jahre', 'Wertsteigerung %', 'Nur halten %', 'Unterschied', 'Lernteil %', 'Handel', 'Gebühren %', 'Seed', 'Versuch', 'Raster', 'Fehler'],
        ...z.map(x => [new Date(x.ts * 1000).toLocaleString('de-DE'), x.symbol, x.name, x.tief ? 'Tief' : 'Kauf', x.taktName, k(x.jahre), k(x.pruef), k(x.halten), k(x.pruef - x.halten), k(x.lern), x.handel, k(x.gebuehr), x.seed, x.versuch, k(x.weite), x.fehler || ''])]
        .map(r => r.map(f => `"${String(f).replace(/"/g, '""')}"`).join(';')).join('\r\n');
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob(['\ufeff' + text], { type: 'text/csv' })); a.download = 'marathon.csv'; a.click(); URL.revokeObjectURL(a.href);
    });
  }

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      if (!indizes.length) indizes = (await api.get('/api/agent/reihe/indizes')).indizes || [];
      st = await api.get(`/api/marathon/stand?ordnung=${ordnung}&bereich=${bereich}`);
      // Nicht neu zeichnen, während jemand eine Auswahlliste offen hat
      if (offen && !ziel().contains(document.activeElement?.closest('select'))) zeichnen();
    } catch { /* Neustart oder Aussetzer: beim nächsten Mal wieder */ }
    finally { holt = false; }
  }

  window.marathonAnzeigen = v => {
    const reiter = $('#tabs [data-view=marathon]');
    if (!reiter || !kann('marathon') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'marathon';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 4000); }
  };
})();
