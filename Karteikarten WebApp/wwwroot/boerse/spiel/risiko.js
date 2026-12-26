'use strict';
/* Börsenspiel – „Bestand nach Risiko“ im Reiter Schnell-Training.

   Fragt nicht, WANN gekauft werden soll, sondern WIE VIEL man halten kann, ohne mehr als den
   genannten Einbruch zu riskieren. Rechenregeln: Services/Boerse/BoersenRisiko.cs, Abruf:
   BoersenSpielRisiko.cs. Warum es das gibt, steht in benchmarks/07-zielbestand/ERGEBNISSE.txt:
   Die Kaufzeitpunkte des alten Trainings waren dort nicht besser als gewürfelte.

   Dieses Modul setzt sich über das alte Formular (training.js) und blendet es je nach Auswahl aus.
   Kennt der Server das Verfahren noch nicht (kann('risiko')), bleibt alles, wie es war.
   Nutzt die Hilfen aus app.js. */
(() => {
  const R = { symbol: null, name: null, jahre: 5, laeuft: false, ergebnis: null };
  const JAHRE = [[1, 'Letztes Jahr'], [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre'], [10, 'Letzte 10 Jahre']];
  const STUFEN = [[10, 'wenig – 10 %'], [20, 'mittel – 20 %'], [30, 'viel – 30 %'], [50, 'sehr viel – 50 %']];
  const p0 = x => nf(0).format(x ?? 0);
  const p1 = x => nf(1, 1).format(x ?? 0);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');
  const lesen = () => { try { return localStorage.getItem('boerse-verfahren'); } catch { return null; } };

  /// Zwischen neuem und altem Verfahren umschalten. merken=false, wenn nur ein Fonds geladen wird.
  function modus(neu, merken = true) {
    const v = $('#v-training');
    if (!v || !$('#rkKopf')) return;
    v.classList.toggle('risiko-an', neu);
    $$('#rkKopf [data-rk]').forEach(b => b.classList.toggle('on', (b.dataset.rk === 'neu') === neu));
    $('#rkAltHinweis').style.display = neu ? 'none' : '';
    if (merken) try { localStorage.setItem('boerse-verfahren', neu ? 'neu' : 'alt'); } catch { /* privat */ }
  }
  window.risikoModus = neu => modus(neu, false);

  window.risikoEinbauen = () => {
    const v = $('#v-training');
    if (!v || $('#rkKopf') || !kann('risiko')) return;
    v.insertAdjacentHTML('afterbegin', `
    <div class="panel" id="rkKopf">
      <div class="panel-head"><h2>Welches Verfahren?</h2></div>
      <div class="chips links">
        <button type="button" class="chip" data-rk="neu">Bestand nach Risiko – empfohlen</button>
        <button type="button" class="chip" data-rk="alt">Bisheriges Training (sucht Zeitpunkte)</button>
      </div>
      <p class="muted" id="rkAltHinweis" style="margin:10px 0 0"><b>Gut zu wissen:</b> Die Kaufzeitpunkte
        dieses Trainings waren in unserer Messung bisher <b>nicht besser als Zufall</b> (40 DAX-Aktien und
        14 Kryptowährungen, Prüfabschnitte seit Ende 2018). Automatik und Korb wurden dabei nicht geprüft.</p>
    </div>
    <div id="rkFlaeche">
      <div class="panel">
        <div class="panel-head"><h2>Bestand nach Risiko</h2>
          <span class="muted">wie viel halten – nicht, wann kaufen</span></div>
        <p class="muted" style="margin:0 0 14px">Du sagst, welchen zwischenzeitlichen Verlust du aushältst.
          Das Programm misst, wie stark das Papier schwankt, und rechnet aus, wie viel du davon halten kannst.
          Der Rest bleibt als Guthaben liegen. Vorhersagen macht es keine.</p>
        <form id="rkForm" autocomplete="off" onsubmit="return false">
          <div class="field"><span>1. Wertpapier</span>
            <div class="search-box" style="margin-bottom:6px">
              <input id="rkSuche" type="search" placeholder="Name, Kürzel oder ISIN" autocomplete="off">
              <div class="search-results" id="rkTreffer"></div>
            </div>
            <small class="hint" id="rkGewaehlt"></small></div>
          <div class="row2">
            <label class="field"><span>2. Topf für dieses Papier</span>
              <div class="input-row"><input id="rkTopf" type="text" inputmode="decimal" value="10000">
                <span class="unit">${esc(cs(base()))}</span></div>
              <small class="hint">So viel Geld ist insgesamt dafür da. Gekauft wird meist nur ein Teil davon.</small></label>
            <div class="field"><span>3. Welchen Einbruch hältst du aus?</span>
              <div class="input-row"><input id="rkEinbruch" type="text" inputmode="decimal" value="20" aria-label="Verkraftbarer Einbruch in Prozent">
                <span class="unit">% des Topfes</span></div>
              <div class="chips links" id="rkStufen">${STUFEN.map(([w, n]) =>
                `<button type="button" class="chip" data-e="${w}">${esc(n)}</button>`).join('')}</div>
              <small class="hint" id="rkEuro"></small></div>
          </div>
          <div class="field"><span>4. Zum Vergleich zurückrechnen über</span>
            <div class="chips links" id="rkJahre">${JAHRE.map(([w, n]) =>
              `<button type="button" class="chip" data-j="${w}">${esc(n)}</button>`).join('')}</div></div>
          <div class="btns"><button type="button" class="btn big" id="rkStart">Bestand ausrechnen</button></div>
        </form>
      </div>
      <div id="rkErgebnis"></div>
    </div>`);

    $$('#rkKopf [data-rk]').forEach(b => b.onclick = () => modus(b.dataset.rk === 'neu'));
    $$('#rkStufen .chip').forEach(b => b.onclick = () => { $('#rkEinbruch').value = b.dataset.e; zeichnen(); });
    $$('#rkJahre .chip').forEach(b => b.onclick = () => { R.jahre = +b.dataset.j; zeichnen(); });
    $('#rkEinbruch').oninput = zeichnen;
    $('#rkTopf').oninput = zeichnen;
    $('#rkStart').onclick = rechnen;
    suchfeld();
    zeichnen();
    modus(lesen() !== 'alt', false);
  };

  function suchfeld() {
    let timer, nr = 0;
    $('#rkSuche').oninput = e => {
      clearTimeout(timer);
      const meine = ++nr, q = e.target.value.trim();
      if (!q) { $('#rkTreffer').innerHTML = ''; return; }
      timer = setTimeout(async () => {
        let html;
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          html = r.length ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div>
            <div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div>
            <div class="m">${esc(x.type)}</div></div>`).join('') : '<div class="sr muted">Nichts gefunden</div>';
        } catch (err) { html = `<div class="sr neg">${esc(err.message)}</div>`; }
        if (meine !== nr) return;                      // inzwischen weitergetippt oder gewählt
        $('#rkTreffer').innerHTML = html;
        $$('#rkTreffer .sr[data-s]').forEach(el => el.onclick = () => {
          nr++;
          R.symbol = el.dataset.s; R.name = el.dataset.n;
          $('#rkTreffer').innerHTML = ''; $('#rkSuche').value = '';
          zeichnen();
        });
      }, 280);
    };
  }

  function zeichnen() {
    $('#rkGewaehlt').innerHTML = R.symbol
      ? `Gewählt: <b>${esc(R.name)}</b> (${esc(R.symbol)})` : 'Noch nichts gewählt – oben suchen';
    const e = parseNum($('#rkEinbruch').value), t = parseNum($('#rkTopf').value);
    $$('#rkStufen .chip').forEach(b => b.classList.toggle('on', +b.dataset.e === e));
    $$('#rkJahre .chip').forEach(b => b.classList.toggle('on', +b.dataset.j === R.jahre));
    $('#rkEuro').textContent = e > 0 && t > 0
      ? `Das heißt: Aus ${money(t)} dürfen zwischendurch ${money(t * (1 - Math.min(e, 100) / 100))} werden.` : '';
  }

  async function rechnen() {
    if (R.laeuft) return;
    if (!R.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    R.laeuft = true;
    $('#rkStart').disabled = true;
    $('#rkErgebnis').innerHTML = '<div class="panel"><p class="muted">Kurse werden geholt und durchgerechnet …</p></div>';
    try {
      R.ergebnis = await api.post('/api/agent/risiko', {
        symbol: R.symbol, topf: parseNum($('#rkTopf').value), einbruch: parseNum($('#rkEinbruch').value), jahre: R.jahre,
      });
      zeigen(R.ergebnis);
    } catch (e) {
      $('#rkErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      R.laeuft = false;
      $('#rkStart').disabled = false;
    }
  }

  const URTEIL = {
    klein: r => ['Topf zu klein', 'neg', `Schon beim ersten Kauf gingen mehr als 2 % für die Gebühr drauf
      (${money(r.gebuehr, r.waehrung)} bei ${money(r.betrag, r.waehrung)}). Nimm einen größeren Topf oder lass es.`],
    vorsicht: r => ['Vorsicht', 'neg', `Bei diesem Papier hielt die Grenze früher oft nicht. Rechne mit mehr
      als ${p0(r.einbruch)} % Einbruch oder stell einen kleineren Wert ein.`],
    halten: () => ['Einfach halten', 'pos', `Das Papier schwankt so wenig, dass du den ganzen Topf investieren
      kannst. Mehr als „kaufen und liegen lassen“ ist hier nicht nötig.`],
    begrenzen: r => [`${p0(r.ziel)} % investieren, Rest liegen lassen`, '', `Mit dem ganzen Topf wäre mehr
      Einbruch möglich, als du aushalten willst.`],
  };

  function zeigen(r) {
    const w = r.waehrung, [titel, farbe, text] = URTEIL[r.urteil](r), pr = r.probe;
    const zeile = (n, x, fett) => `<tr${fett ? ' class="gewaehlt"' : ''}><td>${n}</td>
      <td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td>
      <td class="r ${x.einbruch > r.einbruch ? 'neg' : ''}">${p1(x.einbruch)} %</td>
      <td class="r">${p0(x.investiert)} %</td><td class="r">${p0(x.handel)}</td>
      <td class="r">${money(x.gebuehren, w)}</td></tr>`;
    const karte = (t, v, u) => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${u}</div></div>`;
    $('#rkErgebnis').innerHTML = `<div class="panel">
      <div class="panel-head"><h2>${esc(r.name || r.symbol)}: <span class="${farbe}">${titel}</span></h2>
        <span class="muted">${esc(r.symbol)}</span></div>
      <p style="margin:0 0 12px">${text}</p>
      <div class="probe-karten">
        ${karte('Zielbestand', money(r.betrag, w), `${p0(r.ziel)} % von ${money(r.topf, w)}`)}
        ${karte('Das sind etwa', `${qf(r.stueck)} Stück`, `beim letzten Kurs ${px(r.kurs, w)}, Gebühr ${money(r.gebuehr, w)}`)}
        ${karte('Schwankung', `${p0(r.schwankung)} %`, 'im Jahr, gemessen an den letzten Monaten')}
      </div>

      <h3 class="probe-h3">Wie wäre es gelaufen?</h3>
      <p class="muted" style="margin:-6px 0 8px">${dt(r.von, false)} bis ${dt(r.bis, false)}, mit deinen Gebühren, ohne Dividenden.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th></th><th class="r">Ertrag</th><th class="r">größter Einbruch</th><th class="r">investiert</th>
          <th class="r">Handel</th><th class="r">Gebühren</th></tr>
        ${zeile('Bestand nach Risiko', r.risiko, true)}
        ${zeile('Nur halten', r.halten)}
        ${zeile('Zur Hälfte investiert halten', r.halb)}
      </table></div>

      <h3 class="probe-h3">Hätte deine Grenze gehalten?</h3>
      <p style="margin:-4px 0 0">${pr.anzahl
        ? `Nachgerechnet für ${p0(pr.anzahl)} mögliche Einstiege, je ein Jahr lang: Die ${p0(r.einbruch)} % wurden
           <b>${p0(pr.gerissen)}-mal überschritten</b>, im schlimmsten Fall waren es ${p1(pr.schlimmster)} %.
           Beim Halten des ganzen Topfes: ${p0(pr.haltenGerissen)}-mal, schlimmstenfalls ${p1(pr.haltenSchlimmster)} %.`
        : 'Dafür ist die Kursgeschichte dieses Papiers zu kurz.'}</p>
      <small class="hint" style="display:block;margin-top:8px"><b>Die Grenze gilt für ein Jahr.</b> Über mehrere
        Jahre können sich Verluste aneinanderreihen; darum kann die Zahl in der Tabelle oben höher sein.</small>
      <small class="hint" style="display:block;margin-top:8px"><b>Was du erwarten darfst:</b> kleinere Einbrüche und
        wenige Handel – aber in guten Jahren auch weniger Ertrag als „nur halten“. Die Grenze ist eine
        Richtgröße, keine Garantie: Bei einem plötzlichen Absturz kann es mehr werden.</small>

      ${r.urteil === 'klein' ? '' : `<div class="btns links" style="margin-top:14px">
        <select id="rkMode" aria-label="Handelsweise" style="max-width:19rem">
          <option value="ask">schlägt vor, ich bestätige</option>
          <option value="auto">handelt selbst</option></select>
        <button type="button" class="btn" id="rkAnlegen">Als Agenten anlegen</button></div>
      <small class="hint">Der Agent kauft den Zielbestand und passt ihn nur an, wenn er deutlich daneben liegt –
        in der Messung waren das bei DAX-Aktien zwei bis drei Handel im Jahr.</small>`}
    </div>`;
    if ($('#rkAnlegen')) $('#rkAnlegen').onclick = () => anlegen(r);
    $('#rkErgebnis').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  async function anlegen(r) {
    const mode = $('#rkMode').value;
    $('#rkAnlegen').disabled = true;
    try {
      await api.post('/api/agent', {
        symbol: r.symbol, art: 'risiko', topf: r.topf, einbruch: r.einbruch, amount: r.topf, maxSteps: 1, mode, active: true,
      });
      toast('Agent angelegt', `${r.name || r.symbol} – ${mode === 'auto' ? 'er handelt ab jetzt selbst' : 'er macht ab jetzt Vorschläge'}`, 'ok');
      await refresh();
      setView('agent');
    } catch (e) {
      $('#rkAnlegen').disabled = false;
      toast('Fehler', e.message, 'err');
    }
  }
})();
