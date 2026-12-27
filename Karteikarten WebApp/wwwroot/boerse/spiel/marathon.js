'use strict';
/* Börsenspiel – Reiter „Marathon“ (Services/Boerse/BoersenMarathon.cs): ein großer Startknopf wie beim Speedtest, dann
   rechnet der Server stundenlang Aktie um Aktie auf beiden CPUs. Die Seite zeigt nur den Stand; sie darf zu sein. */
(() => {
  const ziel = () => $('#v-marathon');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const uhrzeit = s => { s = Math.max(0, Math.round(s)); return `${Math.floor(s / 3600)}:${String(Math.floor(s / 60) % 60).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; };
  let st = null, uhr = null, offen = false, holt = false, ordnung = 'neu', indizes = [];
  const wahl = { stunden: '5', liste: 'alle', staerke: '2-2', grundstock: '50' };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-marathon') || '{}')); } catch { /* Vorgaben */ }

  function tacho() {
    const l = st.lauf, an = l?.aktiv;
    const anteil = an ? Math.min(100, 100 * (st.jetzt - l.beginn) / Math.max(1, l.ende - l.beginn)) : 0;
    return `<div class="ma-ring${an ? ' an' : ''}" style="--p:${anteil}">
      ${an ? `<div class="ma-mitte"><span class="muted">Aktien je Stunde</span><b>${nf(0).format(st.tempo)}</b>
          <span>noch ${uhrzeit(l.ende - st.jetzt)}</span></div>`
        : `<button type="button" class="ma-los" id="maStart"${st.fremd ? ' disabled' : ''}>START</button>`}</div>`;
  }
  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-ma="${id}">${werte.map(([w, t]) =>
    `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;

  function kopf() {
    const l = st.lauf;
    if (l?.aktiv) return `<div class="cards ma-karten">
        <div class="card"><div class="l">Aktien fertig</div><div class="v">${nf(0).format(st.fertig)}</div></div>
        <div class="card"><div class="l">Trainings gerechnet</div><div class="v">${nf(0).format(st.laeufe)}</div></div>
        <div class="card"><div class="l">Auslastung des Servers</div><div class="v">${nf(0).format(st.last)} %</div></div>
        <div class="card"><div class="l">Ende</div><div class="v">${new Date(l.ende * 1000).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' })}</div><div class="s muted">${esc(l.listenName)}</div></div></div>
      ${st.warten > 0 ? `<p class="muted">Der Kursdienst bremst. Bis dahin rechnet der Marathon mit den Kursen, die schon da sind.</p>` : ''}
      <div class="ma-laufend">${st.laufend.map(x => `<div><b>${esc(x.name || x.symbol)}</b>
        <span class="muted">${x.tief ? 'Tiefentraining' : 'Kauftraining'} · ${esc(x.taktName)}</span>
        <div class="ma-balken"><i style="width:${Math.max(2, x.stand?.prozent || 0)}%"></i></div>
        <small class="muted">${nf(0).format(x.stand?.prozent || 0)} % · ${esc(x.stand?.was || 'startet')}</small></div>`).join('')}</div>
      <div class="btns" style="justify-content:center"><button type="button" class="btn ghost" id="maStopp">Anhalten</button></div>`;
    return `${st.fremd ? '<p class="muted" style="text-align:center">Gerade läuft der Marathon eines anderen Spielers.</p>' : ''}
      <div class="ma-felder">
        ${feld('stunden', 'Dauer', [['1', '1 Stunde'], ['3', '3 Stunden'], ['5', '5 Stunden'], ['8', '8 Stunden'], ['12', '12 Stunden'], ['24', '24 Stunden']])}
        ${feld('liste', 'Aktien', [['alle', 'Alle Indizes gemischt'], ...indizes.map(i => [i.id, `${i.name} – ${i.anzahl}`])])}
        ${feld('staerke', 'Was rechnet', [['2-2', 'Beide CPUs voll: 2 Kauf + 2 Tief'], ['1-1', 'Halb: 1 Kauf + 1 Tief'], ['2-0', 'Nur Kauftraining'], ['0-2', 'Nur Tiefentraining']])}
        ${feld('grundstock', 'Grundstock halten', [['0', 'aus'], ['50', '50 %'], ['75', '75 %']])}</div>
      <p class="muted" style="text-align:center">Läuft auf dem Server weiter, auch wenn du die Seite schließt. Automatikmodus, abwechselnd
        12 Stunden über 1,5 Jahre und 1 Tag über 5 Jahre. Liegt das Training nicht vor dem Halten, folgen zwei feinere Raster.</p>`;
  }

  function auswertung() {
    const g = st.gruppen.filter(x => x.zahl > 0);
    if (!g.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Auswertung</h2><span class="muted">${nf(0).format(st.gesamt - st.fehler)} Ergebnisse${
        st.fehler ? ` · ${nf(0).format(st.fehler)} ohne Ergebnis` : ''}</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Läufe</th><th class="r">Training</th><th class="r">Nur halten</th><th class="r">Unterschied</th>
        <th class="r" title="Die Hälfte der Läufe liegt darüber, die Hälfte darunter">Mittlerer Lauf</th><th class="r">Besser als Halten</th></tr>
        ${g.map(x => `<tr><td><b>${esc(x.name)}</b></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.training)}">${proz(x.training)}</td>
          <td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(x.training - x.halten)}"><b>${proz(x.training - x.halten)}</b></td>
          <td class="r ${klasse(x.mitte)}">${proz(x.mitte)}</td><td class="r">${nf(0).format(x.besser)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Alles aus dem Prüfteil. Hier zählt der Durchschnitt über viele Aktien, nicht die beste einzelne. Nachversuche mit feinerem Raster stehen darunter getrennt.</small></div>${nachversuche()}`;
  }

  function nachversuche() {
    if (!st.nach.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Hilft ein feineres Raster?</h2><span class="muted">Nur Aktien, bei denen der erste Versuch hinter dem Halten lag</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Nachversuch</th><th class="r">Läufe</th><th class="r">Erster Versuch</th><th class="r">Unterschied jetzt</th><th class="r">Jetzt im Plus</th></tr>
        ${st.nach.map(x => `<tr><td><b>${x.versuch === 'fein' ? `Raster ${nf(0, 2).format(x.weite)}` : 'Kontrolle: Raster 1, anderer Seed'}</b></td><td class="r">${nf(0).format(x.zahl)}</td>
          <td class="r ${klasse(x.erster)}">${proz(x.erster)}</td><td class="r ${klasse(x.unterschied)}"><b>${proz(x.unterschied)}</b></td><td class="r">${nf(0).format(x.besser)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Ein feineres Raster hilft nur, wenn es besser abschneidet als die Kontrolle. Besser als der erste Versuch wird man schon durch neues Würfeln.</small></div>`;
  }

  function verlauf() {
    if (!st.zeilen.length) return '';
    const k = (id, t) => `<button type="button" class="btn ghost small${ordnung === id ? ' gewaehlt' : ''}" data-ma-ord="${id}">${t}</button>`;
    return `<div class="panel"><div class="panel-head"><h2>Verlauf</h2><span class="muted">Liegt auf dem Server und muss nicht geleert werden</span></div>
      <div class="btns" style="margin-bottom:8px">${k('neu', 'Neueste zuerst')}${k('unterschied', 'Abstand zum Halten ↓')}</div>
      <div class="table-wrap"><table class="tbl"><tr><th>Gerechnet</th><th>Wertpapier</th><th>Training</th><th class="r">Wertsteigerung</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Handel</th></tr>
        ${st.zeilen.map(z => `<tr><td class="muted">${dt(z.ts)}</td><td><b>${esc(z.name || z.symbol)}</b><br><span class="muted">${esc(z.symbol)}</span></td>
          <td class="muted">${z.tief ? 'Tief' : 'Kauf'} · ${esc(z.taktName)}${z.versuch === 'fein' ? ` · Raster ${nf(0, 2).format(z.weite)}` : z.versuch === 'kontrolle' ? ' · Kontrolle' : ''}<br>${nf(0, 1).format(z.jahre)} Jahre · ${nf(0).format(z.sekunden)} s</td>
          ${z.fehler ? `<td colspan="4" class="muted" style="white-space:normal">${esc(z.fehler)}</td>` : `<td class="r ${klasse(z.pruef)}"><b>${proz(z.pruef)}</b></td>
          <td class="r ${klasse(z.halten)}">${proz(z.halten)}</td><td class="r ${klasse(z.pruef - z.halten)}"><b>${proz(z.pruef - z.halten)}</b></td><td class="r">${nf(0).format(z.handel)}</td>`}</tr>`).join('')}</table></div>
      ${st.gesamt > st.zeilen.length ? `<small class="hint">Gezeigt werden 100 von ${nf(0).format(st.gesamt)}. In der CSV-Datei stehen alle.</small>` : ''}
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
    const tun = (id, was) => { const b = $('#' + id); if (b) b.onclick = async () => { b.disabled = true; try { await was(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(); }; };
    tun('maStart', () => {
      const [kauf, tief] = wahl.staerke.split('-').map(Number);
      return api.post('/api/marathon/starten', { stunden: +wahl.stunden, liste: wahl.liste, kauf, tief, grundstock: +wahl.grundstock });
    });
    tun('maStopp', () => api.post('/api/marathon/stoppen', {}));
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
      st = await api.get('/api/marathon/stand?ordnung=' + ordnung);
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
