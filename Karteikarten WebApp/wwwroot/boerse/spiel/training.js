'use strict';
/* Börsenspiel – Reiter „Schnell-Training“: der einfache Modus des KI-Agenten.
   Sechs Felder, ein Knopf – die Einstellungen des Q-Lerners sucht der Server selbst
   (Services/Boerse/BoersenSpielTraining.cs) und prüft sie auf einem Abschnitt, den die
   Auswahl nicht gesehen hat.
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, parseNum, toast, refresh, setView,
   base, cs, nf, dt, S). */
(() => {
  const T = {
    symbol: 'SOL-USD', name: 'Solana USD', jahre: 2, charakter: 'auto',
    laeuft: false, ergebnis: null,
  };

  const CHARAKTER = [
    ['auto', 'Selbst suchen', 'Probiert alle acht Einstellungen durch und nimmt die beste. Empfohlen.'],
    ['vorsichtig', 'Vorsichtig', 'Langes Gedächtnis, handelt seltener – im Test die kleinsten Einbrüche.'],
    ['ausgewogen', 'Ausgewogen', 'Mittleres Gedächtnis – im Test der beste mittlere Ertrag.'],
    ['mutig', 'Mutig', 'Kurzes Gedächtnis, reagiert schnell – große Ausschläge nach oben wie unten.'],
  ];
  const JAHRE = [[0.5, 'Letztes halbes Jahr'], [1, 'Letztes Jahr'], [2, 'Letzte 2 Jahre'], [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre']];

  const p1 = x => nf(1, 1).format(x);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');

  function aufbauen() {
    const ziel = $('#v-training');
    if (!ziel || ziel.dataset.fertig) return;
    ziel.dataset.fertig = '1';
    ziel.innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Schnell-Training</h2>
        <span class="muted">Der einfache Weg zum KI-Agenten – sechs Felder, den Rest sucht das Programm</span></div>
      <p class="muted" style="margin:0 0 14px">Du gibst Wertpapier, Geld und eine Verlustgrenze an. Das Programm spielt
        acht verschiedene Einstellungen des Q-Lerners auf alten Kursen durch, nimmt die beste – und prüft sie danach auf
        einem <b>Abschnitt, den die Auswahl nicht gesehen hat</b>. Nur diese zweite Zahl ist ehrlich: Die erste sagt nur,
        wie gut sich eine Einstellung die Vergangenheit merken konnte.</p>

      <form id="trForm" autocomplete="off" onsubmit="return false">
        <label class="field"><span>1. Wertpapier</span>
          <div class="search-box">
            <input id="trSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. Solana" autocomplete="off">
            <div class="search-results" id="trTreffer"></div>
          </div>
          <small class="hint" id="trGewaehlt"></small></label>

        <label class="field"><span>2. Welcher Zeitraum soll durchgespielt werden?</span>
          <div class="chips links" id="trJahre">${JAHRE.map(([j, n]) =>
            `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div>
          <small class="hint">Immer im Tagestakt – genauso lernt der Agent später im Spiel.</small></label>

        <div class="row2">
          <label class="field"><span>3. Startguthaben</span>
            <div class="input-row"><input id="trStart" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div></label>
          <label class="field"><span>4. Wie viel Geld darf er einsetzen?</span>
            <div class="input-row"><input id="trEinsatz" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div>
            <small class="hint">Wird auf vier Stufen verteilt, er kauft also gestaffelt nach.</small></label>
        </div>

        <div class="row2">
          <label class="field"><span>5. Verlustgrenze (Notbremse)</span>
            <div class="input-row"><input id="trVerlust" type="text" inputmode="decimal" value="15">
              <span class="unit">%</span></div>
            <small class="hint">Fällt der Kurs so weit unter seinen Einstand, wird verkauft – egal was der Lerner meint.</small></label>
          <label class="field"><span>6. Charakter</span>
            <select id="trCharakter">${CHARAKTER.map(([w, n]) => `<option value="${w}">${esc(n)}</option>`).join('')}</select>
            <small class="hint" id="trCharakterInfo"></small></label>
        </div>

        <div class="btns"><button class="btn big" id="trStart2">Training starten</button></div>
      </form>
    </div>
    <div id="trErgebnis"></div>`;

    waehlen();
    let timer;
    $('#trSuche').oninput = e => {
      clearTimeout(timer);
      const q = e.target.value.trim();
      if (!q) { $('#trTreffer').innerHTML = ''; return; }
      timer = setTimeout(async () => {
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          $('#trTreffer').innerHTML = r.length
            ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div>
                <div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
            : '<div class="sr muted">Nichts gefunden</div>';
          $$('#trTreffer .sr[data-s]').forEach(el => el.onclick = () => {
            T.symbol = el.dataset.s; T.name = el.dataset.n;
            $('#trTreffer').innerHTML = ''; $('#trSuche').value = '';
            waehlen();
          });
        } catch (err) { $('#trTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
      }, 280);
    };

    $$('#trJahre .chip').forEach(b => b.onclick = () => { T.jahre = +b.dataset.j; waehlen(); });
    $('#trCharakter').onchange = () => { T.charakter = $('#trCharakter').value; waehlen(); };
    $('#trStart2').onclick = starten;
  }

  function waehlen() {
    $('#trGewaehlt').textContent = T.symbol ? `Gewählt: ${T.name} (${T.symbol})` : 'Noch nichts gewählt';
    $$('#trJahre .chip').forEach(b => b.classList.toggle('on', +b.dataset.j === T.jahre));
    $('#trCharakter').value = T.charakter;
    $('#trCharakterInfo').textContent = (CHARAKTER.find(c => c[0] === T.charakter) || [])[2] || '';
  }

  async function starten() {
    if (T.laeuft) return;
    if (!T.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    T.laeuft = true;
    $('#trStart2').disabled = true;
    $('#trErgebnis').innerHTML = `<div class="panel"><p class="muted">Das Training läuft – acht Einstellungen werden
      durchgespielt. Das dauert ein paar Sekunden.</p></div>`;
    try {
      const r = await api.post('/api/agent/training', {
        symbol: T.symbol, jahre: T.jahre, charakter: T.charakter,
        start: parseNum($('#trStart').value), einsatz: parseNum($('#trEinsatz').value),
        verlust: parseNum($('#trVerlust').value),
      });
      T.ergebnis = r;
      zeigen(r);
    } catch (e) {
      $('#trErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      T.laeuft = false;
      $('#trStart2').disabled = false;
    }
  }

  const karte = (titel, wert, unten, cls = '') =>
    `<div class="probe-karte"><div class="t">${esc(titel)}</div><div class="v ${cls}">${wert}</div>
     <div class="sub">${unten}</div></div>`;

  function abschnitt(titel, a, r, hinweis) {
    return `<h3 class="probe-h3">${esc(titel)}</h3>
      <p class="muted" style="margin:-6px 0 10px">${hinweis}</p>
      <div class="probe-karten">
        ${karte('Aus ' + money(r.start, r.waehrung) + ' wurden', money(a.endwert, r.waehrung),
          proz(a.ertrag), klasse(a.ertrag))}
        ${karte('Nur halten hätte ergeben', money(a.halten, r.waehrung), proz(a.haltenErtrag), klasse(a.haltenErtrag))}
        ${karte('Unterschied zum Halten', proz(a.ertrag - a.haltenErtrag), 'Prozentpunkte', klasse(a.ertrag - a.haltenErtrag))}
        ${karte('Größter Rückschlag', p1(a.rueckschlag) + ' %', 'zwischendurch im Minus')}
        ${karte('Handel', nf(0).format(a.kaeufe + a.verkaeufe), `${a.kaeufe} Käufe, ${a.verkaeufe} Verkäufe`)}
        ${karte('Notbremse gezogen', nf(0).format(a.notbremsen), a.notbremsen ? 'Verlustgrenze hat gegriffen' : 'nie nötig')}
      </div>`;
  }

  function zeigen(r) {
    const g = r.gewaehlt;
    $('#trErgebnis').innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Ergebnis für ${esc(r.name || r.symbol)}</h2>
        <span class="muted">${esc(r.symbol)} · Tagestakt · ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>

      <div class="probe-kopf">
        <b>Gewählt wurde: ${esc(g.name)}</b> – Lernfenster ${nf(0).format(g.lernfenster)} Takte,
        ${nf(0).format(g.episoden)} Durchgänge. Einsatz ${money(r.einsatz, r.waehrung)} je Stufe,
        ${r.stufen} Stufen, Notbremse bei ${p1(r.verlust)} % Verlust.
      </div>

      ${abschnitt('Lernteil – hier wurde ausgesucht', r.lern, r,
        `Die ersten ${nf(0).format(r.takteLernen)} Börsentage. Auf diesem Abschnitt wurden alle Einstellungen
         ausprobiert, deshalb ist diese Zahl <b>geschönt</b>: Die beste von acht sieht immer gut aus.`)}

      ${abschnitt('Prüfteil – diese Zahl zählt', r.pruefung, r,
        `Die letzten ${nf(0).format(r.taktePruefen)} Börsentage. Hier lief <b>nur</b> die ausgesuchte Einstellung,
         einmal. Die Auswahl kannte diesen Abschnitt nicht – so nah kommt man der Wirklichkeit.`)}

      ${r.warnung ? `<p class="neg" style="font-weight:600">⚠ ${esc(r.warnung)}</p>` : ''}

      <details class="lernbox" style="margin-top:14px">
        <summary>Alle acht Einstellungen im Lernteil</summary>
        <div class="table-wrap"><table class="tbl">
          <tr><th>Einstellung</th><th class="r">Lernfenster</th><th class="r">Durchgänge</th>
            <th class="r">Ertrag</th><th class="r">Rückschlag</th><th class="r">Handel</th></tr>
          ${(r.alle || []).map((x, i) => `<tr${i === 0 ? ' class="gewaehlt"' : ''}><td>${esc(x.name)}${i === 0 ? ' ✓' : ''}</td>
            <td class="r">${nf(0).format(x.lernfenster)}</td><td class="r">${nf(0).format(x.episoden)}</td>
            <td class="r ${klasse(x.ertrag)}">${proz(x.ertrag)}</td><td class="r">${p1(x.rueckschlag)} %</td>
            <td class="r">${nf(0).format(x.handel)}</td></tr>`).join('')}
        </table></div>
        <small class="hint">Liegen die oberen Zeilen dicht beieinander, ist die Wahl zwischen ihnen Zufall –
          dann nimm lieber die mit dem kleineren Rückschlag.</small>
      </details>

      <div class="btns" style="margin-top:14px">
        <button class="btn ghost" id="trNochmal">Noch einmal rechnen</button>
        <button class="btn" id="trUebernehmen">Als echten Agenten übernehmen</button>
      </div>
      <small class="hint">Übernehmen legt einen Agenten an, der <b>nur Vorschläge macht</b> – handeln darf er erst,
        wenn du das im Reiter „KI-Agent“ umstellst.</small>
    </div>`;
    $('#trNochmal').onclick = starten;
    $('#trUebernehmen').onclick = uebernehmen;
  }

  async function uebernehmen() {
    const r = T.ergebnis;
    if (!r) return;
    try {
      await api.post('/api/agent', {
        symbol: r.symbol,
        saetze: [r.satz],
        amount: r.einsatz,
        maxSteps: r.stufen,
        mode: 'ask',
        active: true,
        art: 'q',
        q: { lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle },
      });
      toast('Agent angelegt', `${r.name || r.symbol} – er macht ab jetzt Vorschläge`, 'ok');
      await refresh();
      setView('agent');
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  window.trainingAnzeigen = v => { if (v === 'training') aufbauen(); };
})();
