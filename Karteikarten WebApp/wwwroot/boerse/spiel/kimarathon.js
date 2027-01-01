'use strict';
/* Börsenspiel – Reiter „KI-Handel“ (Services/Boerse/KiMarathon.cs): Die KI handelt mit Spielgeld auf alten Kursen, je Aktie für sich. */
(() => {
  const z1 = x => nf(1, 1).format(Math.round((x || 0) * 10) / 10 || 0), proz = x => `${x > 0 ? '+' : ''}${z1(x)} %`, klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : ''), punkte = x => `${x > 0 ? '+' : ''}${z1(x)}`;
  const datum = ts => new Date(ts * 1000).toLocaleDateString('de-DE', { timeZone: 'UTC' });
  const REGELN = [['ruhe', 'Weniger bei Unruhe'], ['sturm', 'Bei Sturm raus'], ['gleichmass', 'Gleiches Risiko'], ['trend', 'Unruhe und Trend'], ['nurtrend', 'Nur Trend, ohne KI']];
  let erg = null, suche = '', ordnung = 'halten', nurFremd = false, alleZeigen = false, gesendet = null;

  function uebersicht() {
    const w = erg.regeln.find(x => x.id === erg.regel), a = w.alle, f = w.fremd, gut = a.mitte > 0 && a.besserGleich > 50 && (!f.zahl || f.mitte > 0);
    return `<p><b>${gut ? 'Die KI war hier besser als Halten mit gleich viel Geld im Markt.' : a.ertrag > a.halten ? 'Mehr als Halten, aber nicht durch Können der Regel.' : 'Halten hätte mehr gebracht.'}</b>
        ${esc(w.name)}: im Schnitt <b class="${klasse(a.ertrag)}">${proz(a.ertrag)}</b>, nur Halten <b class="${klasse(a.halten)}">${proz(a.halten)}</b>, Halten mit gleich viel Geld im Markt <b class="${klasse(a.gleich)}">${proz(a.gleich)}</b>.
        Bei ${nf(0).format(a.besser)} % davon schlug sie das Halten.${f.zahl && f.zahl < a.zahl ? ` Bei den ${nf(0).format(f.zahl)}, die sie nie gesehen hat: ${proz(f.ertrag)} gegen ${proz(f.halten)}.` : ''}</p>
      <h3 class="probe-h3">Alle Regeln im Vergleich</h3>
      <div class="table-wrap"><table class="tbl"><tr><th>Regel</th><th class="r">Ertrag</th><th class="r">Halten, gleich viel im Markt</th><th class="r">Größter Einbruch</th><th class="r">Geld im Markt</th><th class="r">Handel je Aktie</th></tr>
        <tr><td><b>Nur halten</b></td><td class="r ${klasse(a.halten)}">${proz(a.halten)}</td><td class="r">–</td><td class="r">${z1(a.haltenRueck)} %</td><td class="r">100 %</td><td class="r">1</td></tr>
        ${erg.regeln.map(r => `<tr><td>${r.id === erg.regel ? `<b>${esc(r.name)}</b>` : esc(r.name)}<br><small class="muted">${esc(r.text)}</small></td><td class="r ${klasse(r.alle.ertrag)}">${proz(r.alle.ertrag)}</td>
          <td class="r">${proz(r.alle.gleich)}<br><small class="${klasse(r.alle.mitte)}">${punkte(r.alle.mitte)} Punkte</small></td><td class="r">${z1(r.alle.rueck)} %</td><td class="r">${nf(0).format(r.alle.imMarkt)} %</td><td class="r">${nf(0).format(r.alle.handel)}</td></tr>`).join('')}</table></div>
      <small class="hint">Schnitt aus ${nf(0).format(a.zahl)} Wertpapieren, ${datum(erg.von)} bis ${datum(erg.bis)}, mit deinen Gebühren.${erg.ohne > 0 ? ` ${nf(0).format(erg.ohne)} fehlen, für sie gibt es keine Schätzung oder zu wenige Kurse.` : ''}
        In den Listen stehen nur Firmen, die heute noch im Index sind. Deshalb sieht Halten hier besser aus, als es damals war.</small>`;
  }

  /// Alle Zwei-Monats-Abschnitte seit 2024: Erst daran sieht man, ob die letzten zwei Monate Können oder Glück waren.
  function abschnitte() {
    const a = erg.abschnitte;
    if (!a?.liste?.length) return '';
    const h = a.halten, g = a.gleich, n = a.liste.length, sicher = h.unsicher != null && Math.abs(h.mitte) > h.unsicher;
    return `<h3 class="probe-h3">Glück oder Können? Alle Zwei-Monats-Abschnitte seit 2024</h3>
      <p><b>${!sicher ? 'Kein klarer Unterschied zum Halten.' : h.mitte > 0 ? 'Die Regel lag verlässlich vor dem Halten.' : 'Die Regel lag verlässlich hinter dem Halten.'}</b>
        Im Schnitt ${punkte(h.mitte)} Punkte je zwei Monate${h.unsicher != null ? `, Zufall bis ± ${z1(h.unsicher)}` : ''}. Besser war sie in ${h.besser} von ${n} Abschnitten.
        ${g.unsicher != null ? `Mit gleich viel Geld gehalten: ${punkte(g.mitte)} Punkte, Zufall bis ± ${z1(g.unsicher)}.` : ''}</p>
      <div class="table-wrap"><table class="tbl"><tr><th>Zeit</th><th class="r">KI-Regel</th><th class="r">Nur halten</th><th class="r">Unterschied</th></tr>
      ${a.liste.map((x, i) => `<tr><td>${i ? '' : '<b>Letzte 2 Monate</b><br>'}${datum(x.ab)} bis ${datum(x.bis)}</td><td class="r ${klasse(x.ki)}">${proz(x.ki)}</td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(x.ki - x.halten)}">${punkte(x.ki - x.halten)}</td></tr>`).join('')}</table></div>`;
  }

  function rangliste() {
    const s = suche.trim().toLowerCase(), wert = { halten: x => x.ertrag - x.halten, gleich: x => x.ertrag - x.gleich, ertrag: x => x.ertrag }[ordnung];
    const alle = erg.zeilen.filter(x => (!nurFremd || x.fremd) && (!s || x.s.toLowerCase().includes(s) || x.n.toLowerCase().includes(s))).sort((a, b) => wert(b) - wert(a));
    return `<div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th class="r">Jetzt im Markt</th><th class="r">KI</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Größter Einbruch</th><th></th></tr>
      ${(alleZeigen ? alle : alle.slice(0, 30)).map(x => `<tr><td>${kursLink(x.s, x.n)}${x.fremd ? '<br><small class="muted">nie gesehen</small>' : ''}</td><td class="r">${x.jetzt == null ? '–' : `<b>${nf(0).format(x.jetzt)} %</b><br><small class="muted">${erg.regel === 'nurtrend' ? 'ohne KI' : x.lage > 1.18 ? 'unruhig' : x.lage < .85 ? 'ruhig' : 'wie üblich'}</small>`}</td><td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td>
        <td class="r ${klasse(x.ertrag - x.halten)}">${punkte(x.ertrag - x.halten)}<br><small class="muted">${punkte(x.ertrag - x.gleich)} bei gleich viel im Markt</small></td><td class="r">${z1(x.rueck)} %<br><small class="muted">Halten ${z1(x.haltenRueck)} %</small></td>
        <td class="r"><button type="button" class="btn ghost small" data-km="${esc(x.s)}">Kursbild</button></td></tr>`).join('') || '<tr><td colspan="7" class="muted">Keine Aktie gefunden.</td></tr>'}</table></div>
      ${!alleZeigen && alle.length > 30 ? `<button type="button" class="btn ghost small" id="kmAlle" style="margin-top:8px">Alle ${nf(0).format(alle.length)} zeigen</button>` : ''}`;
  }

  function listeZeichnen() {
    $('#kmListe').innerHTML = rangliste();
    if ($('#kmAlle')) $('#kmAlle').onclick = () => { alleZeigen = true; listeZeichnen(); };
    $$('#kmListe [data-km]').forEach(b => b.onclick = () => {
      const x = erg.zeilen.find(y => y.s === b.dataset.km);
      window.handelsbild.fenster(x.n, () => api.post('/api/ki/marathon/diagramm', { ...gesendet, symbol: x.s }),
        r => `Die KI machte aus ${money(gesendet.start)} <b class="${klasse(r.ertrag)}">${money(r.ende)}</b> (${proz(r.ertrag)}) mit ${nf(0).format(r.handel)} Handel. Nur halten: ${proz(r.halten)}.`);
    });
  }

  function ergebnis() {
    $('#kmErgebnis').innerHTML = `${uebersicht()}${abschnitte()}<h3 class="probe-h3">Rangliste: ${esc(REGELN.find(x => x[0] === erg.regel)[1])}</h3>
      <small class="hint">„Jetzt im Markt“ ist der Teil des Geldes, den die Regel nach dem Kurs vom ${datum(erg.bis)} anlegen würde. Das ist eine Anzeige, gekauft wird nichts.</small>
      <div class="row2"><label class="field"><span>Aktie suchen</span><input id="kmSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel" value="${esc(suche)}"></label>
        <label class="field"><span>Reihenfolge</span><select id="kmOrdnung"><option value="halten">Abstand zum Halten</option><option value="gleich">Abstand bei gleich viel Geld im Markt</option><option value="ertrag">Ertrag</option></select></label></div>
      <label class="as-ki"><input type="checkbox" id="kmFremd"${nurFremd ? ' checked' : ''}><span>Nur Werte, die die KI beim Lernen nie gesehen hat</span></label><div id="kmListe"></div>`;
    $('#kmOrdnung').value = ordnung;
    $('#kmSuche').oninput = e => { suche = e.target.value; listeZeichnen(); };
    $('#kmOrdnung').onchange = e => { ordnung = e.target.value; listeZeichnen(); };
    $('#kmFremd').onchange = e => { nurFremd = e.target.checked; listeZeichnen(); };
    listeZeichnen();
  }

  async function aufbauen(el) {
    el.innerHTML = `<div class="panel"><div class="panel-head"><h2>KI-Handel</h2><span class="muted">Spielgeld auf alten Kursen</span></div>
      <p class="muted" style="margin-top:0">Unser selbst trainiertes Transformer-Netz im Test. Es hat gelernt, wie stark ein Kurs bald schwankt, nicht ob er steigt oder fällt.
        Wann gekauft und verkauft wird, entscheidet deshalb eine feste Regel, die seine Schätzung benutzt. Jedes Wertpapier wird einzeln gehandelt, Münzen mit der Krypto-KI. Kurse ab 2024 kannte das Netz beim Lernen nicht.</p>
      <div class="row2"><label class="field"><span>Aktien oder Krypto</span><select id="kmAktien"><option value="alle">Alle Aktien der KI</option>${kann('kikrypto') ? '<option value="krypto">Alle Kryptowährungen der KI</option>' : ''}</select></label>
        <label class="field"><span>Regel</span><select id="kmRegel">${REGELN.map(([i, n]) => `<option value="${i}">${n}</option>`).join('')}</select></label></div>
      <div class="row2"><label class="field"><span>Zeitraum</span><select id="kmZeit"><option value="2monate">Letzte 2 Monate</option><option value="2024">Seit Januar 2024</option><option value="2025">Seit Januar 2025</option><option value="jahr">Letzte 12 Monate</option></select></label>
        <label class="field"><span>Startgeld je Aktie</span><div class="input-row"><input id="kmStart" type="text" inputmode="decimal" value="10.000"><span class="unit">${esc(cs(base()))}</span></div></label></div>
      <div class="btns links"><button type="button" class="btn primary" id="kmLos">Handeln lassen</button></div><div id="kmErgebnis" style="margin-top:12px"></div></div>`;
    $('#kmLos').onclick = async () => {
      const b = $('#kmLos');
      b.disabled = true; b.textContent = 'Handelt …';
      try {
        gesendet = { liste: $('#kmAktien').value, regel: $('#kmRegel').value, zeit: $('#kmZeit').value, start: parseNum($('#kmStart').value) };
        erg = await api.post('/api/ki/marathon', gesendet);
        alleZeigen = false; ergebnis();
      } catch (e) { $('#kmErgebnis').innerHTML = `<p class="neg">${esc(e.message)}</p>`; }
      b.disabled = false; b.textContent = 'Handeln lassen';
    };
    $('#kmLos').click();   // das Ergebnis der letzten zwei Monate steht gleich da
    // Nur Listen, aus denen die KI gelernt hat (Listen in KiTraining.cs)
    try {
      const da = ['dax', 'mdax', 'tecdax', 'sdax', 'sp500', 'ndx', 'stoxx600'];
      for (const i of (await api.get('/api/agent/reihe/indizes')).indizes.filter(x => da.includes(x.id) || kann('kikrypto') && x.id.startsWith('krypto-') || x.id.startsWith('eigen-'))) $('#kmAktien').add(new Option(`${i.name} (${i.anzahl})`, i.id));
    } catch { /* dann bleibt „Alle“ */ }
  }

  let gebaut = false;
  window.kiHandelAnzeigen = v => {
    const reiter = $('#tabs [data-view="kihandel"]');
    if (TIEF || !reiter || !kann('kihandel')) return;
    reiter.hidden = false;
    if (v === 'kihandel' && !gebaut) { gebaut = true; aufbauen($('#v-kihandel')); }
  };
})();
