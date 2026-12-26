'use strict';
/* Börsenspiel – Reiter „Schnelltrainer 2“.

   Vier nachlesbare Kaufregeln, 384 Vergleiche je Takt, im Auto-Modus auf 16 Takten. Der Takt wird
   nur in Börsenstunden angegeben, auch mit Komma. Rechenkern: Services/Boerse/BoersenTrainer2.cs,
   Abruf: BoersenSpielTrainer2.cs, Messung: benchmarks/08-trainer2.
   Eigenes Modul, teilt mit training.js nur die Fortschrittsabfrage des Servers.
   Der Reiter bleibt versteckt, bis der Server ihn kennt (kann('trainer2')). */
(() => {
  const R = { symbol: null, name: null, auto: true, broker: 't212', laeuft: false };
  const BROKER = [['t212', 'Trading 212 – günstigster'], ['ibkr', 'Interactive Brokers'], ['spiel', 'Gebühren aus dem Spiel']];
  const p0 = x => nf(0).format(x ?? 0), p1 = x => nf(1, 1).format(x ?? 0), p2 = x => nf(2, 2).format(x ?? 0);
  const st = x => nf(0, 2).format(x) + ' h';
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');

  window.trainer2Anzeigen = v => {
    const da = kann('trainer2');
    const reiter = $('#tabs [data-view="trainer2"]');
    if (reiter) reiter.hidden = !da;
    if (v !== 'trainer2') return;
    if (da) aufbauen(); else setView('training');
  };

  function aufbauen() {
    const v = $('#v-trainer2');
    if (!v || v.dataset.fertig) return;
    v.dataset.fertig = '1';
    v.innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Schnelltrainer 2</h2><span class="muted">384 Vergleiche je Takt</span></div>
      <p class="muted" style="margin:0 0 14px">Probiert vier einfache Kaufregeln in vielen Einstellungen durch, prüft die beste
        auf Kursen, die sie nie gesehen hat, und sagt dir, ob sie besser war als Glück.</p>
      <form id="t2Form" autocomplete="off" onsubmit="return false">
        <div class="field"><span>1. Wertpapier</span>
          <div class="search-box" style="margin-bottom:6px">
            <input id="t2Suche" type="search" placeholder="Name, Kürzel oder ISIN" autocomplete="off">
            <div class="search-results" id="t2Treffer"></div></div>
          <small class="hint" id="t2Gewaehlt"></small></div>
        <div class="row2">
          <label class="field"><span>2. Topf für dieses Papier</span>
            <div class="input-row"><input id="t2Topf" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div></label>
          <label class="field"><span>3. Welchen Einbruch hältst du aus?</span>
            <div class="input-row"><input id="t2Einbruch" type="text" inputmode="decimal" value="20">
              <span class="unit">% des Topfes</span></div>
            <small class="hint">Daraus folgt, wie viel bei einem Kauf investiert wird.</small></label>
        </div>
        <div class="field"><span>4. Takt: Wie oft wird nachgesehen?</span>
          <div class="chips links" id="t2Modus">
            <button type="button" class="chip" data-a="1">Auto – 16 Takte vergleichen</button>
            <button type="button" class="chip" data-a="0">Selbst angeben</button></div>
          <div class="input-row" id="t2TaktFeld" style="margin-top:8px;max-width:19rem">
            <input id="t2Takt" type="text" inputmode="decimal" value="2,5" aria-label="Takt in Stunden">
            <span class="unit">Stunden</span></div>
          <small class="hint" id="t2TaktHinweis"></small></div>
        <div class="field"><span>5. Mit wessen Kosten rechnen?</span>
          <div class="chips links" id="t2Broker">${BROKER.map(([w, n]) =>
            `<button type="button" class="chip" data-b="${w}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="t2BrokerHinweis"></small></div>
        <div class="btns"><button type="button" class="btn big" id="t2Start">Training starten</button></div>
      </form>
    </div>
    <div id="t2Ergebnis"></div>`;
    $$('#t2Modus .chip').forEach(b => b.onclick = () => { R.auto = b.dataset.a === '1'; zeichnen(); });
    $$('#t2Broker .chip').forEach(b => b.onclick = () => { R.broker = b.dataset.b; zeichnen(); });
    $('#t2Start').onclick = rechnen;
    suchfeld();
    zeichnen();
  }

  function suchfeld() {
    let timer, nr = 0;
    $('#t2Suche').oninput = e => {
      clearTimeout(timer);
      const meine = ++nr, q = e.target.value.trim();
      if (!q) { $('#t2Treffer').innerHTML = ''; return; }
      timer = setTimeout(async () => {
        let html;
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          html = r.length ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div>
            <div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div>
            <div class="m">${esc(x.type)}</div></div>`).join('') : '<div class="sr muted">Nichts gefunden</div>';
        } catch (err) { html = `<div class="sr neg">${esc(err.message)}</div>`; }
        if (meine !== nr) return;
        $('#t2Treffer').innerHTML = html;
        $$('#t2Treffer .sr[data-s]').forEach(el => el.onclick = () => {
          nr++;
          R.symbol = el.dataset.s; R.name = el.dataset.n;
          $('#t2Treffer').innerHTML = ''; $('#t2Suche').value = '';
          zeichnen();
        });
      }, 280);
    };
  }

  function zeichnen() {
    $('#t2Gewaehlt').innerHTML = R.symbol ? `Gewählt: <b>${esc(R.name)}</b> (${esc(R.symbol)})` : 'Noch nichts gewählt – oben suchen';
    $$('#t2Modus .chip').forEach(b => b.classList.toggle('on', (b.dataset.a === '1') === R.auto));
    $$('#t2Broker .chip').forEach(b => b.classList.toggle('on', b.dataset.b === R.broker));
    $('#t2TaktFeld').style.display = R.auto ? 'none' : '';
    $('#t2TaktHinweis').textContent = R.auto
      ? 'Von 1 bis 72 Börsenstunden, zusammen 6.144 Vergleiche auf rund zwei Jahren Kursen.'
      : 'Mit Komma, von 0,25 bis 200. Gezählt werden Börsenstunden: Ein Aktientag hat auf Xetra rund 9, Krypto 24. '
        + 'Unter einer Stunde gibt es nur 55 Tage Kurse, das Ergebnis ist dann viel unsicherer.';
    $('#t2BrokerHinweis').textContent = {
      t212: 'Keine Provision, 0,15 % beim Währungstausch. Schnittstelle vorhanden, aber noch Testfassung. Stand 26.12.2026.',
      ibkr: '0,05 % je Order, mindestens 1,25 € (gestaffelter Tarif, deutsche Aktien; Börsenentgelte von wenigen Cent fehlen). Stand 26.12.2026.',
      spiel: 'So, wie sie in deinen Spieleinstellungen stehen.' }[R.broker]
      + ' Dazu immer 0,05 % je Order für den Abstand zwischen Kauf- und Verkaufskurs (Annahme).';
  }

  /* Der Ladebalken fragt den Server, bei welchem Schritt er wirklich steht. */
  let uhr = null;
  function balken() {
    const t0 = Date.now();
    $('#t2Ergebnis').innerHTML = `<div class="panel">
      <p id="t2Was" style="margin:0 0 8px">Kurse werden geholt …</p>
      <div id="t2Balken" role="progressbar" aria-label="Fortschritt" aria-valuemin="0" aria-valuemax="100" aria-valuenow="0"
        style="height:14px;border-radius:7px;background:var(--panel2);border:1px solid var(--border);overflow:hidden">
        <div style="height:100%;width:0;background:var(--accent);transition:width .3s ease"></div></div>
      <p id="t2Zeit" class="muted" style="margin:6px 0 0"></p></div>`;
    const tick = async () => {
      let s = null;
      try { s = (await api.get('/api/agent/fortschritt'))?.stand; } catch { /* nur die Anzeige */ }
      const b = $('#t2Balken');
      if (!b || !R.laeuft) return;
      const lief = Math.round((Date.now() - t0) / 1000);
      if (!s) { $('#t2Zeit').textContent = `${lief} s`; return; }
      b.firstElementChild.style.width = s.prozent + '%';
      b.setAttribute('aria-valuenow', Math.round(s.prozent));
      $('#t2Was').textContent = s.was;
      $('#t2Zeit').textContent = `${p0(s.prozent)} % · ${lief} s` + (s.restSekunden > 0 ? ` · noch etwa ${s.restSekunden} s` : '');
    };
    clearInterval(uhr);
    tick();
    uhr = setInterval(tick, 500);
  }

  async function rechnen() {
    if (R.laeuft) return;
    if (!R.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    const takt = parseNum($('#t2Takt').value);
    if (!R.auto && !(takt >= 0.25 && takt <= 200)) { toast('Takt prüfen', 'Bitte 0,25 bis 200 Stunden angeben, zum Beispiel 2,5', 'err'); return; }
    R.laeuft = true;
    $('#t2Start').disabled = true;
    balken();
    try {
      const r = await api.post('/api/agent/trainer2', { symbol: R.symbol, topf: parseNum($('#t2Topf').value),
        einbruch: parseNum($('#t2Einbruch').value), auto: R.auto, takt: R.auto ? null : takt, broker: R.broker });
      R.laeuft = false;
      zeigen(r);
    } catch (e) {
      $('#t2Ergebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      R.laeuft = false;
      clearInterval(uhr);
      $('#t2Start').disabled = false;
    }
  }

  const REGEL = {
    Trend: r => `Kaufen, wenn der Kurs über seinem Durchschnitt der letzten ${st(r.rueck)} liegt; verkaufen, wenn er darunter fällt.`,
    Schwung: r => `Kaufen, wenn der Kurs höher steht als vor ${st(r.rueck)}; verkaufen, wenn er tiefer steht.`,
    Ausbruch: r => `Kaufen nahe dem Hoch der letzten ${st(r.rueck)}; verkaufen, wenn er in die untere Hälfte der Spanne fällt.`,
    Rücksetzer: r => `Kaufen, wenn der Kurs deutlich unter seinen Durchschnitt der letzten ${st(r.rueck)} gefallen ist; verkaufen, sobald er ihn wieder erreicht.`,
  };

  function zeigen(r) {
    const w = r.waehrung;
    const zeile = (n, x, fett) => `<tr${fett ? ' class="gewaehlt"' : ''}><td>${n}</td>
      <td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td>
      <td class="r">${x.einbruch == null ? '–' : p1(x.einbruch) + ' %'}</td>
      <td class="r">${p0(x.investiert)} %</td><td class="r">${x.handel == null ? '–' : p0(x.handel)}</td></tr>`;
    const amTag = r.stundenTag / r.takt;
    const wieOft = amTag >= 1.5 ? `rund ${p0(amTag)}-mal am Börsentag` : amTag >= 0.7 ? 'etwa einmal am Börsentag' : `etwa alle ${nf(0, 1).format(1 / amTag)} Börsentage`;
    const karte = (t, v, u) => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${u}</div></div>`;
    $('#t2Ergebnis').innerHTML = `<div class="panel">
      <div class="panel-head"><h2>${esc(r.name || r.symbol)}: <span class="${r.bestanden ? 'pos' : 'neg'}">${
        r.bestanden ? 'Probe bestanden' : 'Nicht besser als Zufall'}</span></h2><span class="muted">${esc(r.symbol)}</span></div>
      <p style="margin:0 0 12px">${r.bestanden
        ? 'Die beste Regel hat die Glücksprobe bestanden und war auch auf unbekannten Kursen besser als gleich viel zu halten. Das ist ein Hinweis, kein Beweis: Bei vielen geprüften Papieren besteht ab und zu eines aus Glück.'
        : 'Die beste Regel sieht im Rückblick gut aus, hält der Prüfung aber nicht stand. <b>Handle nicht danach.</b> Sinnvoller ist „Bestand nach Risiko“ im Schnell-Training.'}</p>
      <div class="probe-karten">
        ${karte('Gewählter Takt', st(r.takt), wieOft)}
        ${karte('Vergleiche', p0(r.vergleiche), `und ${p0(r.proben)} Glücksproben`)}
        ${karte('Glück allein', p1(r.glueck) + ' %', 'so oft findet die Suche ebenso Gutes auf gemischten Kursen; gut wären höchstens 5 %')}
      </div>
      <h3 class="probe-h3">Die beste Regel: ${esc(r.regel)}</h3>
      <p style="margin:-4px 0 0">${REGEL[r.regel](r)} ${r.stopp ? `Notverkauf bei ${p0(r.stopp)} % Verlust.` : 'Ohne Notverkauf.'}
        Je Kauf derzeit etwa ${money(r.order, w)}.</p>

      <h3 class="probe-h3">Auf unbekannten Kursen</h3>
      <p class="muted" style="margin:-6px 0 8px">${dt(r.grenze, false)} bis ${dt(r.bis, false)}, mit Kosten, ohne Dividenden${r.fremd ? ' und ohne Wechselkursschwankung' : ''}.
        Gesucht wurde nur davor, dort waren es ${proz(r.lernen.ertrag)}.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th></th><th class="r">Ertrag</th><th class="r">größter Einbruch</th><th class="r">investiert</th><th class="r">Handel</th></tr>
        ${zeile('Schnelltrainer 2', r.pruefen, true)}
        ${zeile('Gleich viel einfach halten', { ertrag: r.gleich, investiert: r.pruefen.investiert })}
        ${zeile('Alles halten', { ...r.halten, investiert: 100 })}
      </table></div>

      <h3 class="probe-h3">${r.auto ? 'Die Takte im Vergleich' : 'Lohnt sich dieser Takt?'}</h3>
      <p class="muted" style="margin:-6px 0 8px">Je kürzer der Takt, desto kleiner die Bewegung, aus der die Kosten verdient werden müssen.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Takt</th><th class="r">übliche Bewegung</th><th class="r">Kaufen + Verkaufen kostet</th>
          <th class="r">Anteil der Kosten</th><th class="r">Handel (Lernteil)</th><th class="r">Bewertung</th></tr>
        ${r.takte.map(t => `<tr${t.takt === r.takt ? ' class="gewaehlt"' : ''}><td>${st(t.takt)}</td>
          <td class="r">${p2(t.bewegung)} %</td><td class="r">${p2(t.kosten)} %</td>
          <td class="r ${t.kosten > t.bewegung / 2 ? 'neg' : ''}">${p0(100 * t.kosten / t.bewegung)} %</td>
          <td class="r">${t.handel == null ? '–' : p0(t.handel)}</td>
          <td class="r">${t.punkte == null ? 'nur Kosten' : p2(t.punkte)}</td></tr>`).join('')}
      </table></div>
      <small class="hint" style="display:block;margin-top:8px">Bewertung: Vorsprung im Lernteil vor gleich viel Halten, abzüglich
        Schwankung. Liegen die Werte dicht beieinander, ist der gewählte Takt Zufall.
        ${r.auto ? 'Takte unter einer Stunde treten nicht an, weil es für sie nur 55 Tage Kurse gibt.' : ''}</small>
    </div>`;
    $('#t2Ergebnis').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
})();
