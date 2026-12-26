'use strict';
/* Börsenspiel – Reiter „Tiefentraining“ (hieß zuerst „Schnelltrainer 2“, dann „Faster“; daher der Dateiname).

   200 Kursbilder und 384 Vergleiche je Takt, im Auto-Modus auf 16 bis 50 Takten in
   einer wählbaren Spanne. Eingabe in Börsenstunden mit Komma oder in Minuten; zum Server gehen Stunden. Rechenkern: Services/Boerse/BoersenTrainer2.cs,
   Abruf: BoersenSpielTrainer2.cs, Messung: benchmarks/08-trainer2.
   Eigenes Modul, teilt mit training.js nur die Fortschrittsabfrage des Servers.
   Der Reiter bleibt versteckt, bis der Server ihn kennt (kann('tiefentraining')). */
(() => {
  const R = { symbol: null, name: null, auto: true, einheit: 'h', jahre: 2, broker: 't212', laeuft: false };
  const BROKER = [['t212', 'Trading 212 – günstigster'], ['ibkr', 'Interactive Brokers'], ['spiel', 'Gebühren aus dem Spiel']];
  // Dieselbe Auswahl wie im Kauftraining (JAHRE in training.js)
  const JAHRE = [[0.5, 'Letztes halbes Jahr'], [1, 'Letztes Jahr'], [1.5, 'Letzte 1,5 Jahre'],
    [2, 'Letzte 2 Jahre'], [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre']];
  const p0 = x => nf(0).format(x ?? 0), p1 = x => nf(1, 1).format(x ?? 0), p2 = x => nf(2, 2).format(x ?? 0);
  const st = x => nf(0, 2).format(x) + ' h';
  const mal = () => (R.einheit === 'min' ? 60 : 1);              // Anzeige je Stunde
  const takte = x => (R.einheit === 'min' ? p0(x * 60) + ' min' : st(x));
  const lies = id => parseNum($(id).value) / mal();               // immer Stunden
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');

  window.trainer2Anzeigen = v => {
    const da = kann('tiefentraining');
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
      <div class="panel-head"><h2>Tiefentraining</h2><span class="muted">200 Kursbilder und 384 Vergleiche je Takt</span></div>
      <p class="muted" style="margin:0 0 14px">Teilt jeden Moment in eines von 200 Kursbildern ein und lernt, nach
        welchen es besser weiterging als üblich. Die beste Einstellung wird auf Kursen geprüft, die sie nie gesehen hat.
        Es rechnet auf der zweiten CPU und kann neben dem Kauftraining laufen.</p>
      <details style="margin:0 0 14px"><summary>Die vier Fragen hinter den 200 Kursbildern</summary>
        <div class="table-wrap"><table class="tbl"><tr><th>Frage</th><th class="r">Stufen</th></tr>
          <tr><td>Was tat der Kurs zuletzt? (sehr schwach bis sehr stark)</td><td class="r">5</td></tr>
          <tr><td>Wie unruhig waren die letzten 20 Kerzen?</td><td class="r">4</td></tr>
          <tr><td>Wo steht er zwischen Tief und Hoch des Rückblicks?</td><td class="r">5</td></tr>
          <tr><td>Zeigt der große Trend auf- oder abwärts?</td><td class="r">2</td></tr>
          <tr><td>5 × 4 × 5 × 2</td><td class="r"><b>200</b></td></tr></table></div></details>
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
        <div class="field" id="t2JahreFeld"${kann('fasterzeit') ? '' : ' style="display:none"'}><span>4. Welcher Zeitraum soll durchgespielt werden?</span>
          <div class="chips links" id="t2Jahre">${JAHRE.map(([j, n]) =>
            `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="t2JahreHinweis"></small></div>
        <div class="field"><span>5. Takt: Wie oft wird nachgesehen?</span>
          <div class="chips links" id="t2Modus">
            <button type="button" class="chip" data-a="1">Auto – mehrere Takte vergleichen</button>
            <button type="button" class="chip" data-a="0">Selbst angeben</button></div>
          <div class="chips links" id="t2Einheit" style="margin-top:8px">
            <button type="button" class="chip" data-u="h">in Stunden</button>
            <button type="button" class="chip" data-u="min">in Minuten</button></div>
          <div class="input-row" id="t2TaktFeld" style="margin-top:8px;max-width:19rem">
            <input id="t2Takt" type="text" inputmode="decimal" value="2,5" aria-label="Takt">
            <span class="unit t2Einh">Stunden</span></div>
          <div id="t2Spanne" style="display:grid;grid-template-columns:repeat(auto-fit,minmax(11rem,1fr));gap:12px;margin-top:8px">
            <label class="field" style="margin:0"><span>Wie viele Takte? (16 bis 50)</span>
              <div class="input-row"><input id="t2Anzahl" type="text" inputmode="numeric" value="16">
                <span class="unit">Takte</span></div></label>
            <label class="field" style="margin:0"><span>Kleinster Takt</span>
              <div class="input-row"><input id="t2Von" type="text" inputmode="decimal" value="1">
                <span class="unit t2Einh">Stunden</span></div></label>
            <label class="field" style="margin:0"><span>Größter Takt</span>
              <div class="input-row"><input id="t2Bis" type="text" inputmode="decimal" value="72">
                <span class="unit t2Einh">Stunden</span></div></label></div>
          <small class="hint" id="t2TaktHinweis"></small></div>
        <div class="field"><span>6. Mit wessen Kosten rechnen?</span>
          <div class="chips links" id="t2Broker">${BROKER.map(([w, n]) =>
            `<button type="button" class="chip" data-b="${w}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="t2BrokerHinweis"></small></div>
        <div class="btns"><button type="button" class="btn big" id="t2Start">Training starten</button>
          <button type="button" class="btn ghost" id="t2Reihen">+ In die Warteschlange</button></div>
        <small class="hint">In der Warteschlange laufen mehrere Rechnungen nacheinander, auch dieselbe Aktie mit anderen Werten.</small>
      </form>
    </div>
    <div id="t2Schlange"></div>
    <div id="t2Ergebnis"></div>`;
    $$('#t2Modus .chip').forEach(b => b.onclick = () => { R.auto = b.dataset.a === '1'; zeichnen(); });
    $$('#t2Jahre .chip').forEach(b => b.onclick = () => { R.jahre = +b.dataset.j; zeichnen(); });
    $$('#t2Einheit .chip').forEach(b => b.onclick = () => {
      if (b.dataset.u === R.einheit) return;
      const alt = ['#t2Takt', '#t2Von', '#t2Bis'].map(id => [id, lies(id)]);
      R.einheit = b.dataset.u;
      // Umrechnen statt leeren: aus 2,5 Stunden werden 150 Minuten
      for (const [id, h] of alt) if (h > 0) $(id).value = String(+(h * mal()).toFixed(R.einheit === 'min' ? 0 : 3)).replace('.', ',');
      zeichnen();
    });
    ['#t2Takt', '#t2Von', '#t2Bis', '#t2Anzahl'].forEach(id => { $(id).oninput = zeichnen; });
    $$('#t2Broker .chip').forEach(b => b.onclick = () => { R.broker = b.dataset.b; zeichnen(); });
    $('#t2Start').onclick = rechnen;
    schlangeBauen();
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
    $('#t2Spanne').style.display = R.auto ? 'grid' : 'none';
    $$('#t2Einheit .chip').forEach(b => b.classList.toggle('on', b.dataset.u === R.einheit));
    $$('.t2Einh').forEach(x => { x.textContent = R.einheit === 'min' ? 'Minuten' : 'Stunden'; });
    $$('#t2Jahre .chip').forEach(b => b.classList.toggle('on', +b.dataset.j === R.jahre));
    $('#t2JahreHinweis').textContent = 'Auf den ersten zwei Dritteln wird gesucht, auf dem letzten geprüft. ' + (R.jahre > 2
      ? 'So weit zurück gibt es nur Tageskurse: Der kürzeste Takt ist dann ein Börsentag (Xetra rund 9 Stunden, USA 7, Krypto 24).'
      : R.jahre === 2 ? 'Stundenkurse gibt es nur für rund 700 Tage, davon geht bei Aktien ein Teil als Vorlauf ab. Der genaue Zeitraum steht im Ergebnis.' : '');
    const fehler = eingabeFehler();
    const kurz = R.jahre <= 2 && lies(R.auto ? '#t2Von' : '#t2Takt') < 1
      ? ' Achtung: Unter einer Stunde gibt es nur 55 Tage Kurse, dann ist das ganze Ergebnis viel unsicherer.' : '';
    $('#t2TaktHinweis').textContent = fehler || (R.auto
      ? `Zusammen ${p0(parseNum($('#t2Anzahl').value) * 384)} Vergleiche. Möglich sind ${takte(0.25)} bis ${takte(72)}, gleichmäßig verteilt: alle ${takte((lies('#t2Bis') - lies('#t2Von')) / (parseNum($('#t2Anzahl').value) - 1))} ein Takt.`
      : `Möglich sind ${takte(0.25)} bis ${takte(200)}.`) + (fehler ? '' : ' Gezählt wird Börsenzeit: Ein Aktientag hat auf Xetra rund 9 Stunden, Krypto 24.' + kurz);
    $('#t2TaktHinweis').classList.toggle('neg', !!fehler);
    $('#t2BrokerHinweis').textContent = {
      t212: 'Keine Provision, 0,15 % beim Währungstausch. Schnittstelle vorhanden, aber noch Testfassung. Stand 26.12.2026.',
      ibkr: '0,05 % je Order, mindestens 1,25 € (gestaffelter Tarif, deutsche Aktien; Börsenentgelte von wenigen Cent fehlen). Stand 26.12.2026.',
      spiel: 'So, wie sie in deinen Spieleinstellungen stehen.' }[R.broker]
      + ' Dazu immer 0,05 % je Order für den Abstand zwischen Kauf- und Verkaufskurs (Annahme).';
  }

  /// Was an den Taktfeldern nicht stimmt, als Satz – oder ''.
  function eingabeFehler() {
    if (!R.auto) {
      const t = lies('#t2Takt');
      return t >= 0.25 && t <= 200 ? '' : `Der Takt muss zwischen ${takte(0.25)} und ${takte(200)} liegen.`;
    }
    const n = parseNum($('#t2Anzahl').value), von = lies('#t2Von'), bis = lies('#t2Bis');
    if (!(Number.isInteger(n) && n >= 16 && n <= 50)) return 'Die Anzahl der Takte muss eine ganze Zahl von 16 bis 50 sein.';
    if (!(von >= 0.25 && bis <= 72)) return `Die Takte müssen zwischen ${takte(0.25)} und ${takte(72)} liegen.`;
    if (!(bis > von)) return 'Der größte Takt muss über dem kleinsten liegen.';
    const platz = Math.round(bis * 60) - Math.round(von * 60) + 1;
    return platz >= n ? '' : `In diese Spanne passen nur ${platz} Takte (mindestens eine Minute Abstand).`;
  }

  /* Der Ladebalken fragt den Server, bei welchem Schritt er wirklich steht. */
  let uhr = null;
  function balken(lauf) {
    const t0 = Date.now();
    $('#t2Ergebnis').innerHTML = `<div class="panel">
      <p id="t2Was" style="margin:0 0 8px">Kurse werden geholt …</p>
      <div id="t2Balken" role="progressbar" aria-label="Fortschritt" aria-valuemin="0" aria-valuemax="100" aria-valuenow="0"
        style="height:14px;border-radius:7px;background:var(--panel2);border:1px solid var(--border);overflow:hidden">
        <div style="height:100%;width:0;background:var(--accent);transition:width .3s ease"></div></div>
      <p id="t2Zeit" class="muted" style="margin:6px 0 0"></p></div>`;
    const tick = async () => {
      let s = null;
      try { s = (await api.get('/api/agent/fortschritt?tief=' + lauf))?.stand; } catch { /* nur die Anzeige */ }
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

  const anfrage = () => ({ symbol: R.symbol, topf: parseNum($('#t2Topf').value), einbruch: parseNum($('#t2Einbruch').value),
    broker: R.broker, jahre: R.jahre, auto: R.auto,
    ...(R.auto ? { anzahl: parseNum($('#t2Anzahl').value), von: lies('#t2Von'), bis: lies('#t2Bis') } : { takt: lies('#t2Takt') }) });

  /// Warteschlange (warteschlange.js). Der Server rechnet zwei Läufe zugleich: Von Hand starten geht daneben.
  function schlangeBauen() {
    const schlange = window.warteschlange({
      schluessel: 'bh-schlange-tief', ziel: $('#t2Schlange'), frei: () => true, sperren: () => {},
      balken: e => '/api/agent/fortschritt?tief=' + e.id,
      rechnen: e => api.post('/api/agent/trainer2', { lauf: e.id, ...e.anfrage }),
      kurz: r => ({ gut: r.bestanden, text: `${r.bestanden ? 'Probe bestanden' : 'Nicht besser als Zufall'}: ${proz(r.pruefen.ertrag)}, gleich viel halten ${proz(r.gleich)}` }),
      zeigen: r => { if (R.laeuft) toast('Bitte warten', 'Gerade läuft eine Rechnung von Hand.', 'err'); else zeigen(r); },
    });
    $('#t2Reihen').onclick = () => {
      if (!R.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const fehler = eingabeFehler();
      if (fehler) { toast('Takt prüfen', fehler, 'err'); return; }
      const a = anfrage();
      schlange.dazu({ name: R.name, anfrage: a, text: [a.auto ? `${p0(a.anzahl)} Takte von ${takte(a.von)} bis ${takte(a.bis)}` : `Takt ${takte(a.takt)}`,
        `${nf(0, 1).format(a.jahre)} Jahre`, `Einbruch ${nf(0, 1).format(a.einbruch)} %`, BROKER.find(b => b[0] === a.broker)[1].split(' – ')[0]].join(' · ') });
    };
  }

  async function rechnen() {
    if (R.laeuft) return;
    if (!R.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    const fehler = eingabeFehler();
    if (fehler) { toast('Takt prüfen', fehler, 'err'); return; }
    R.laeuft = true;
    $('#t2Start').disabled = true;
    const lauf = Math.random().toString(36).slice(2, 12) || 'a';   // eigener Balken je Lauf
    balken(lauf);
    try {
      const r = await api.post('/api/agent/trainer2', { lauf, ...anfrage() });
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

  const zeit = r => (r.tageweise ? `${p0(r.rueck)} Börsentage` : st(r.rueck));
  /// Die drei Schwellen in Worten
  const DEUTLICH = { 0: 'überhaupt', 0.5: 'etwas', 1: 'deutlich' };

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
        ? 'Die beste Einstellung hat die Glücksprobe bestanden und war auch auf unbekannten Kursen besser als gleich viel zu halten. Das ist ein Hinweis, kein Beweis: Bei vielen geprüften Papieren besteht ab und zu eines aus Glück.'
        : 'Die beste Einstellung sieht im Rückblick gut aus, hält der Prüfung aber nicht stand. <b>Handle nicht danach.</b> Sinnvoller ist „Bestand nach Risiko“ im Kauftraining.'}</p>
      ${r.hinweis ? `<p class="muted" style="margin:0 0 12px"><b>Hinweis:</b> ${esc(r.hinweis)}</p>` : ''}
      <div class="probe-karten">
        ${karte('Gewählter Takt', takte(r.takt), `${R.einheit === 'min' ? st(r.takt) : p0(r.takt * 60) + ' min'} · ${wieOft}`)}
        ${karte('Vergleiche', p0(r.vergleiche), `und ${p0(r.proben)} Glücksproben`)}
        ${karte('Glück allein', p1(r.glueck) + ' %', 'so oft findet die Suche ebenso Gutes auf gemischten Kursen; gut wären höchstens 5 %')}
      </div>
      <h3 class="probe-h3">Die beste Einstellung</h3>
      <p style="margin:-4px 0 0">Rückblick ${zeit(r)}. Gekauft wird, wenn ein Kursbild ${DEUTLICH[r.schwelle]} besser war als üblich, verkauft, wenn es
        ${DEUTLICH[r.schwelle]} schlechter war. ${r.stopp ? `Notverkauf bei ${p0(r.stopp)} % Verlust.` : 'Ohne Notverkauf.'}
        Je Kauf derzeit etwa ${money(r.order, w)}.</p>

      <h3 class="probe-h3">Die Kursbilder</h3>
      <p style="margin:-4px 0 8px"><b>Zuletzt:</b> ${esc(r.jetzt.text)}. Nach der Tabelle: <b>${esc(r.jetzt.rat)}</b>${r.bestanden ? '' : ', aber die Tabelle hat die Probe nicht bestanden'}.
        ${p0(r.gesehen)} von ${p0(r.bilder)} Kursbildern kamen im Lernteil vor.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Beste und schlechteste Kursbilder</th><th class="r">Kerzen</th><th class="r">danach im Schnitt</th><th class="r">Note</th></tr>
        ${[...r.beste, ...[...r.schlechteste].reverse()].map(b => `<tr><td>${esc(b.text)}</td><td class="r">${p0(b.kerzen)}</td>
          <td class="r ${klasse(b.danach)}">${b.danach >= 0 ? '+' : ''}${p2(b.danach)} %</td><td class="r ${klasse(b.note)}">${b.note >= 0 ? '+' : ''}${p1(b.note)}</td></tr>`).join('')}
      </table></div>
      <small class="hint" style="display:block;margin-top:8px">„Danach“ meint den nächsten Takt. Die Note vergleicht mit dem Üblichen;
        seltene Kursbilder lehnen sich an ähnliche an. Bilder unter zehn Kerzen fehlen hier.</small>

      <h3 class="probe-h3">Auf unbekannten Kursen</h3>
      <p class="muted" style="margin:-6px 0 8px">${dt(r.grenze, false)} bis ${dt(r.bis, false)}, mit Kosten, ohne Dividenden${r.fremd ? ' und ohne Wechselkursschwankung' : ''}.
        Gesucht wurde nur vom ${dt(r.von, false)} bis dahin, dort waren es ${proz(r.lernen.ertrag)}.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th></th><th class="r">Ertrag</th><th class="r">größter Einbruch</th><th class="r">investiert</th><th class="r">Handel</th></tr>
        ${zeile('Tiefentraining', r.pruefen, true)}
        ${zeile('Gleich viel einfach halten', { ertrag: r.gleich, investiert: r.pruefen.investiert })}
        ${zeile('Alles halten', { ...r.halten, investiert: 100 })}
      </table></div>

      <h3 class="probe-h3">${r.auto ? 'Die Takte im Vergleich' : 'Lohnt sich dieser Takt?'}</h3>
      <p class="muted" style="margin:-6px 0 8px">Je kürzer der Takt, desto kleiner die Bewegung, aus der die Kosten verdient werden müssen.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Takt</th><th class="r">übliche Bewegung</th><th class="r">Kaufen + Verkaufen kostet</th>
          <th class="r">Anteil der Kosten</th><th class="r">Handel (Lernteil)</th><th class="r">Bewertung</th></tr>
        ${r.takte.map(t => `<tr${t.takt === r.takt ? ' class="gewaehlt"' : ''}><td>${takte(t.takt)}</td>
          <td class="r">${p2(t.bewegung)} %</td><td class="r">${p2(t.kosten)} %</td>
          <td class="r ${t.kosten > t.bewegung / 2 ? 'neg' : ''}">${p0(100 * t.kosten / t.bewegung)} %</td>
          <td class="r">${t.handel == null ? '–' : p0(t.handel)}</td>
          <td class="r">${t.punkte == null ? 'nur Kosten' : p2(t.punkte)}</td></tr>`).join('')}
      </table></div>
      <small class="hint" style="display:block;margin-top:8px">Bewertung: Vorsprung im Lernteil vor gleich viel Halten, abzüglich
        Schwankung. Liegen die Werte dicht beieinander, ist der gewählte Takt Zufall.</small>
    </div>`;
    $('#t2Ergebnis').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }
})();
