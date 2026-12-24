'use strict';
/* Börsenspiel – Reiter „Schnell-Training“: der einfache Modus des KI-Agenten.
   Sechs Felder, ein Knopf – die Einstellungen des Q-Lerners sucht der Server selbst
   (Services/Boerse/BoersenSpielTraining.cs) und prüft sie auf einem Abschnitt, den die
   Auswahl nicht gesehen hat.
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, parseNum, toast, refresh, setView,
   base, cs, nf, dt, S). */
(() => {
  const T = {
    symbol: 'SOL-USD', name: 'Solana USD', jahre: 2, charakter: 'auto', takt: '1d',
    laeuft: false, ergebnis: null,
  };

  // Der Takt ist die Aktualisierungsrate: so oft wird der Agent gefragt. Takte, die es beim
  // Kursdienst nicht gibt („4 Stunden“, „3 Tage“), setzt der Server aus kleineren Kerzen zusammen
  // (Services/Boerse/BoersenTakt.cs). Noch feinere Zahlen gibt es im Probelauf und beim Antrainieren.
  const TAKTE = [
    ['60m', '1 Stunde', 'Reicht nur rund zwei Jahre zurück. Es wird viel öfter gehandelt – und jeder Handel '
      + 'kostet Gebühr. In meinen Messungen hat im Stundentakt keine Einstellung verlässlich Geld verdient, '
      + 'sie haben nur den Rückschlag klein gehalten.'],
    ['4h', '4 Stunden', 'Vier Stundenkerzen zu einer zusammengefasst. Reicht rund zwei Jahre zurück. '
      + 'Deutlich weniger Handel als im Stundentakt, aber immer noch viel mehr als im Tagestakt.'],
    ['12h', '12 Stunden', 'Zwölf Stundenkerzen zu einer zusammengefasst – etwa zweimal am Tag bei '
      + 'Kryptowährungen. Reicht rund zwei Jahre zurück.'],
    ['1d', '1 Tag', 'So lernt der Agent auch im laufenden Spiel. Beliebig weit zurück. Empfohlen.'],
    ['2d', '2 Tage', 'Je zwei Tageskerzen zu einer zusammengefasst: halb so viele Entscheidungen, '
      + 'halb so viele Gebühren. Beliebig weit zurück.'],
    ['1wk', '1 Woche', 'Einmal die Woche. Für lange Zeiträume und sehr ruhige Agenten.'],
  ];
  /// Nur aus dem Tagestakt lässt sich die Einstellung in einen echten Agenten übernehmen.
  const TAKT_UEBERNEHMBAR = '1d';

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
        <span class="muted">Der einfache Weg zu einem <b>Q-Lerner</b> – sechs Felder, den Rest sucht das Programm</span></div>
      <p class="muted" style="margin:0 0 14px">Du gibst Wertpapier, Geld und eine Verlustgrenze an. Das Programm
        <b>misst zuerst den Kursverlauf dieses Papiers aus</b> und leitet daraus eigene Einstellungen ab; die treten
        gegen acht feste an. Alle laufen auf alten Kursen, die beste gewinnt – und wird danach auf einem
        <b>Abschnitt geprüft, den die Auswahl nicht gesehen hat</b>. Nur diese zweite Zahl ist ehrlich: Die erste sagt
        nur, wie gut sich eine Einstellung die Vergangenheit merken konnte.</p>

      <form id="trForm" autocomplete="off" onsubmit="return false">
        ${window.vorlagen?.moeglich() ? window.vorlagen.zeile('tr') : ''}
        <label class="field"><span>1. Wertpapier</span>
          <div class="search-box">
            <input id="trSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. Solana" autocomplete="off">
            <div class="search-results" id="trTreffer"></div>
          </div>
          <small class="hint" id="trGewaehlt"></small></label>

        <label class="field"><span>2. Welcher Zeitraum soll durchgespielt werden?</span>
          <div class="chips links" id="trJahre">${JAHRE.map(([j, n]) =>
            `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="trJahreInfo"></small></label>

        <label class="field"><span>3. Wie oft soll er gefragt werden? (Takt)</span>
          <div class="chips links" id="trTakt">${TAKTE.map(([w, n]) =>
            `<button type="button" class="chip" data-t="${w}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="trTaktInfo"></small></label>

        <div class="row2">
          <label class="field"><span>4. Startguthaben</span>
            <div class="input-row"><input id="trStart" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div></label>
          <label class="field"><span>5. Wie viel Geld darf er einsetzen?</span>
            <div class="input-row"><input id="trEinsatz" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div>
            <small class="hint">Wird auf vier Stufen verteilt, er kauft also gestaffelt nach.</small></label>
        </div>

        <div class="row2">
          <label class="field"><span>6. Verlustgrenze (Notbremse)</span>
            <div class="input-row"><input id="trVerlust" type="text" inputmode="decimal" value="15">
              <span class="unit">%</span></div>
            <small class="hint">Fällt der Kurs so weit unter seinen Einstand, wird verkauft – egal was der Lerner meint.</small></label>
          <label class="field"><span>7. Beim Verkaufen höchstens</span>
            <div class="input-row"><input id="trVerkaufAnteil" type="text" inputmode="decimal" value="100">
              <span class="unit">% des Bestands</span></div>
            <small class="hint">100 heißt: ganz raus. 99 heißt: Es bleibt immer ein Rest liegen – die Runde gilt
              trotzdem als beendet, er darf also wieder von vorn kaufen.</small></label>
        </div>

        <div class="row2">
          <label class="field"><span>8. Charakter</span>
            <select id="trCharakter">${CHARAKTER.map(([w, n]) => `<option value="${w}">${esc(n)}</option>`).join('')}</select>
            <small class="hint" id="trCharakterInfo"></small></label>
        </div>

        <div class="btns">
          ${kann('kursanalyse') ? '<button class="btn ghost" id="trAnalyse">Erst die Kurse ansehen</button>' : ''}
          <button class="btn big" id="trStart2">Training starten</button>
        </div>
        ${kann('kursanalyse') ? `<small class="hint">„Erst die Kurse ansehen“ misst, wie dieses Papier sich
          bewegt, und schlägt daraus Startwerte vor – vor allem die Verlustgrenze. Das Training rechnet diese
          Analyse ohnehin mit; vorher gefragt, kannst du die Werte aber noch ändern.</small>` : ''}
      </form>
    </div>
    <div id="trAnalyseErgebnis"></div>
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
    $$('#trTakt .chip').forEach(b => b.onclick = () => { T.takt = b.dataset.t; waehlen(); });
    $('#trCharakter').onchange = () => { T.charakter = $('#trCharakter').value; waehlen(); };
    $('#trStart2').onclick = starten;
    if ($('#trAnalyse')) $('#trAnalyse').onclick = analysieren;
    vorlagenVerdrahten();
  }

  /* ───────── Vorlagen ─────────
     Dieselben Vorlagen wie im Agenten-Dialog und im Probelauf; die Zeile und der Server dazu stehen
     in agent.js (window.vorlagen). Gespeichert wird die *gefundene* Einstellung, sobald ein Ergebnis
     zum gewählten Wertpapier vorliegt – sonst das, was in den Feldern steht. Geladen wird
     umgekehrt nur, was es hier gibt: Wertpapier, Takt, Geld, Notbremse, Verkaufsanteil und (aus dem
     Zeitraum der Vorlage) die Jahre. Lernfenster und Durchgänge sucht das Training wieder selbst. */
  const vDatum = ts => new Date(ts * 1000).toISOString().slice(0, 10);

  function vorlagenVerdrahten() {
    if (!window.vorlagen?.moeglich()) return;
    window.vorlagen.verdrahten('tr',
      () => {
        // Das Ergebnis zählt nur, wenn es zu dem gehört, was gerade oben steht.
        const r = T.ergebnis && T.ergebnis.symbol === T.symbol ? T.ergebnis : null;
        const verlust = parseNum($('#trVerlust').value) || 15;
        const gesamt = parseNum($('#trEinsatz').value) || 10000;
        const heute = new Date().toISOString().slice(0, 10);
        return {
          typ: 'q',
          saetze: [r ? r.satz : `Verkaufen, wenn der Kurs ${inNum(verlust)} Prozent unter dem Einstand liegt`],
          amount: r ? r.einsatz : Math.max(1, Math.round(gesamt / 4 * 100) / 100),
          maxSteps: r ? r.stufen : 4,
          verkaufAnteil: parseNum($('#trVerkaufAnteil').value),
          start: parseNum($('#trStart').value),
          mode: 'ask',
          q: r ? { lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle } : undefined,
          takt: T.takt,
          von: r ? vDatum(r.von) : new Date(Date.now() - T.jahre * 365.25 * 86400000).toISOString().slice(0, 10),
          bis: r ? vDatum(r.bis) : heute,
          symbol: T.symbol, symbolName: T.name,
          notiz: r ? `Schnell-Training ${r.gewaehlt.name}: Prüfteil ${proz(r.pruefung.ertrag)}, `
            + `nur halten ${proz(r.pruefung.haltenErtrag)}` : null,
        };
      },
      v => {
        if (v.symbol) { T.symbol = v.symbol; T.name = v.symbolName || v.symbol; }
        if (v.takt && TAKTE.some(x => x[0] === v.takt)) T.takt = v.takt;
        if (v.von && v.bis) {
          const jahre = (Date.parse(v.bis) - Date.parse(v.von)) / 31557600000;
          T.jahre = JAHRE.map(x => x[0]).reduce((a, b) => (Math.abs(b - jahre) < Math.abs(a - jahre) ? b : a));
        }
        if (v.start > 0) $('#trStart').value = inNum(v.start);
        if (v.amount > 0 && v.maxSteps > 0) $('#trEinsatz').value = inNum(v.amount * v.maxSteps);
        const verlust = window.vorlagen.schwelle(v.saetze, 'verlust');
        if (verlust > 0) $('#trVerlust').value = inNum(verlust);
        if (v.verkaufAnteil > 0) $('#trVerkaufAnteil').value = inNum(v.verkaufAnteil);
        waehlen();
      });
  }

  function waehlen() {
    $('#trGewaehlt').textContent = T.symbol ? `Gewählt: ${T.name} (${T.symbol})` : 'Noch nichts gewählt';
    $$('#trJahre .chip').forEach(b => b.classList.toggle('on', +b.dataset.j === T.jahre));
    $$('#trTakt .chip').forEach(b => b.classList.toggle('on', b.dataset.t === T.takt));
    $('#trTaktInfo').textContent = (TAKTE.find(x => x[0] === T.takt) || [])[2] || '';
    $('#trJahreInfo').textContent = /h$|^60m$/.test(T.takt) && T.jahre > 1.8
      ? 'In Stunden-Takten gibt es nur rund zwei Jahre Kurse – der Zeitraum wird dann von selbst gekürzt.'
      : 'Die ersten zwei Drittel sind der Lernteil, das letzte Drittel der Prüfteil.';
    $('#trCharakter').value = T.charakter;
    $('#trCharakterInfo').textContent = (CHARAKTER.find(c => c[0] === T.charakter) || [])[2] || '';
  }

  /* ───────── Kurs-Analyse ─────────
     Misst am Kursverlauf die Eigenschaften, die wirklich nachwirken – Schwankungsbreite, Tiefe der
     gewöhnlichen Gegenbewegung, Gebührenlast – und leitet daraus Startwerte ab. Gerechnet wird auf
     dem Server (Services/Boerse/BoersenKursAnalyse.cs) und nur auf dem Lernteil; der Prüfteil
     bleibt ungesehen, sonst wäre seine Zahl nichts mehr wert. */
  async function analysieren() {
    if (T.laeuft) return;
    if (!T.symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    T.laeuft = true;
    $('#trAnalyse').disabled = true;
    $('#trAnalyseErgebnis').innerHTML = '<div class="panel"><p class="muted">Die Kurse werden geholt und '
      + 'ausgemessen …</p></div>';
    try {
      const r = await api.post('/api/agent/kursanalyse', {
        symbol: T.symbol, jahre: T.jahre, takt: T.takt, einsatz: parseNum($('#trEinsatz').value),
      });
      T.analyse = r;
      $('#trAnalyseErgebnis').innerHTML = `<div class="panel">
        <div class="panel-head"><h2>Was die Kurse sagen</h2>
          <span class="muted">${esc(r.name || r.symbol)} · Takt ${esc(r.taktName)} ·
            ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>
        ${r.hinweis ? `<p class="muted"><b>Zum Zeitraum:</b> ${esc(r.hinweis)}</p>` : ''}
        ${analyseBlock(r.analyse, true)}
      </div>`;
      analyseVerdrahten(r.analyse);
      $('#trAnalyseErgebnis').scrollIntoView({ behavior: 'smooth', block: 'start' });
    } catch (e) {
      $('#trAnalyseErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      T.laeuft = false;
      $('#trAnalyse').disabled = false;
    }
  }

  /* Der Inhalt des Kastens – einmal für den eigenen Knopf, einmal im Ergebnis des Trainings. */
  function analyseBlock(a, mitKnopf) {
    if (!a || !a.takte) return '<p class="muted">Für diesen Zeitraum gibt es zu wenige Kurse für eine Analyse.</p>';
    const t = a.trendmass;
    return `
      <div class="probe-karten">
        ${karte('Bewegung je Takt', p1(a.schwankungTakt) + ' %', `aufs Jahr ${nf(0).format(a.schwankungJahr)} % Schwankung`)}
        ${karte('Gewöhnliche Gegenbewegung', p1(a.dip75) + ' %',
          `in ${a.dipTakte} Takten; in 9 von 10 Fällen bis ${p1(a.dip90)} %`)}
        ${karte('Tiefste Gegenbewegung', p1(a.dipMax) + ' %', 'im angeschauten Abschnitt')}
        ${karte('Gebühr je Kauf', nf(2, 2).format(a.gebuehrAnteil) + ' %',
          a.kostenInTakten < 0.1 ? 'fällt kaum ins Gewicht'
            : `ein Hin und Zurück = ${nf(2, 2).format(a.kostenInTakten)} Takte Bewegung`,
          a.kostenInTakten > 1.5 ? 'neg' : '')}
        ${karte('Trendmaß', nf(2, 2).format(t),
          t > 1.15 ? 'Bewegungen setzen sich fort' : t < 0.85 ? 'es kehrt zum Mittel zurück' : 'weder noch – Zufall')}
        ${karte('Passende Vergangenheit', nf(0).format(a.regimeTakte) + ' Takte',
          'so weit zurück schwankt es wie heute')}
        ${karte('Takte mit Plus', p1(a.aufwaertsAnteil) + ' %',
          `Kurs selbst ${proz(a.jahresertrag)} im Jahr`, klasse(a.jahresertrag))}
      </div>
      <h3 class="probe-h3">Was daraus folgt</h3>
      <ul class="mix-gemeinsam">${a.begruendung.map(z => `<li>${esc(z)}</li>`).join('')}</ul>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Vorschlag</th><th class="r">Wert</th><th>Wofür</th></tr>
        <tr><td><b>Verlustgrenze</b></td><td class="r"><b>${p1(a.verlust)} %</b></td>
          <td class="muted">Feld 6 – die einzige Zahl, die du hier wirklich falsch setzen kannst.</td></tr>
        <tr><td>Lernfenster</td><td class="r">${nf(0).format(a.lernfenster)} Takte</td>
          <td class="muted">Sucht das Training selbst – diese Zahl tritt als zusätzlicher Kandidat an.</td></tr>
        <tr><td>Durchgänge</td><td class="r">${nf(0).format(a.episoden)}</td>
          <td class="muted">Gehört zum abgeleiteten Lernfenster.</td></tr>
        ${a.einsatzMindestens > 0 ? `<tr><td>Einsatz je Stufe mindestens</td>
          <td class="r">${money(a.einsatzMindestens, base())}</td>
          <td class="muted">Darunter wiegt die feste Gebühr über ein halbes Prozent.</td></tr>` : ''}
      </table></div>
      ${a.taktRat ? `<p class="neg" style="font-weight:600">⚠ ${esc(a.taktRat)}</p>` : ''}
      ${mitKnopf ? `<div class="btns"><button class="btn" id="trAnalyseNehmen">Verlustgrenze
        ${p1(a.verlust)} % übernehmen</button></div>` : ''}
      <small class="hint">Abgeleitet wird nur aus Eigenschaften, die erfahrungsgemäß nachwirken – Schwankung,
        Gegenbewegung, Gebühr. <b>Aus der Rendite wird nichts abgeleitet</b>: Sie ist die eine Größe, die sich
        aus der Vergangenheit gerade nicht fortschreiben lässt. Die Vorschläge sind ein guter Anfang, kein
        Versprechen – geprüft werden sie erst im Prüfteil des Trainings.</small>`;
  }

  function analyseVerdrahten(a) {
    const b = $('#trAnalyseNehmen');
    if (!b || !a) return;
    b.onclick = () => {
      $('#trVerlust').value = inNum(a.verlust);
      toast('Übernommen', `Verlustgrenze ${p1(a.verlust)} % – jetzt das Training starten`, 'ok');
      $('#trVerlust').scrollIntoView({ behavior: 'smooth', block: 'center' });
    };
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
        symbol: T.symbol, jahre: T.jahre, charakter: T.charakter, takt: T.takt,
        start: parseNum($('#trStart').value), einsatz: parseNum($('#trEinsatz').value),
        verlust: parseNum($('#trVerlust').value),
        verkaufAnteil: parseNum($('#trVerkaufAnteil').value),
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
        <span class="muted">${esc(r.symbol)} · Takt ${esc(r.taktName)} · ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>

      ${r.hinweis ? `<p class="muted" style="margin:0 0 12px"><b>Zum Zeitraum und Takt:</b> ${esc(r.hinweis)}</p>` : ''}

      <div class="probe-kopf">
        <b>Gewählt wurde: ${esc(g.name)}${r.abgeleitetGewonnen ? ' ★' : ''}</b> – Lernfenster ${nf(0).format(g.lernfenster)} Takte,
        ${nf(0).format(g.episoden)} Durchgänge. Einsatz ${money(r.einsatz, r.waehrung)} je Stufe,
        ${r.stufen} Stufen, Notbremse bei ${p1(r.verlust)} % Verlust${
          r.verkaufAnteil < 100 ? `, Verkauf von je ${p1(r.verkaufAnteil)} % des Bestands` : ''}.
      </div>

      ${abschnitt('Lernteil – hier wurde ausgesucht', r.lern, r,
        `Die ersten ${nf(0).format(r.takteLernen)} Takte (je ${esc(r.taktName)}). Auf diesem Abschnitt wurden alle Einstellungen
         ausprobiert, deshalb ist diese Zahl <b>geschönt</b>: Die beste von acht sieht immer gut aus.`)}

      ${abschnitt('Prüfteil – diese Zahl zählt', r.pruefung, r,
        `Die letzten ${nf(0).format(r.taktePruefen)} Takte (je ${esc(r.taktName)}). Hier lief <b>nur</b> die ausgesuchte Einstellung,
         einmal. Die Auswahl kannte diesen Abschnitt nicht – so nah kommt man der Wirklichkeit.`)}

      ${r.warnung ? `<p class="neg" style="font-weight:600">⚠ ${esc(r.warnung)}</p>` : ''}

      ${r.analyse ? `<details class="lernbox" style="margin-top:14px" id="trAnalyseBox">
        <summary><b>Was die Kurse sagen</b> – gemessen am Lernteil, daraus die Startwerte</summary>
        <p class="muted" style="margin-top:0">${r.abgeleitetGewonnen
          ? 'Gewonnen hat eine <b>aus diesen Kursen abgeleitete</b> Einstellung (★) – die Ableitung war hier also '
            + 'besser als die festen Vorgaben.'
          : 'Gewonnen hat eine der <b>festen</b> Einstellungen; die abgeleiteten (★ in der Liste) lagen dahinter. '
            + 'Das kommt vor – die Ableitung ist eine begründete Schätzung, kein Treffer auf den Punkt.'}
          ${Math.abs(r.verlust - r.analyse.verlust) > Math.max(2, r.analyse.verlust * 0.3)
            ? `<b>Deine Verlustgrenze von ${p1(r.verlust)} % weicht deutlich vom Vorschlag
               ${p1(r.analyse.verlust)} % ab</b> – ${r.verlust < r.analyse.verlust
                 ? 'so eng greift sie bei ganz gewöhnlichen Gegenbewegungen.'
                 : 'so weit lässt sie große Verluste zu, bevor sie etwas tut.'}`
            : ''}</p>
        ${analyseBlock(r.analyse, false)}
      </details>` : ''}

      <details class="lernbox" style="margin-top:14px">
        <summary>Alle ${nf(0).format((r.alle || []).length)} Einstellungen im Lernteil</summary>
        <div class="table-wrap"><table class="tbl">
          <tr><th>Einstellung</th><th class="r">Lernfenster</th><th class="r">Durchgänge</th>
            <th class="r">Ertrag</th><th class="r">Rückschlag</th><th class="r">Handel</th></tr>
          ${(r.alle || []).map((x, i) => `<tr${i === 0 ? ' class="gewaehlt"' : ''}>
            <td>${x.abgeleitet ? '★ ' : ''}${esc(x.name)}${i === 0 ? ' ✓' : ''}</td>
            <td class="r">${nf(0).format(x.lernfenster)}</td><td class="r">${nf(0).format(x.episoden)}</td>
            <td class="r ${klasse(x.ertrag)}">${proz(x.ertrag)}</td><td class="r">${p1(x.rueckschlag)} %</td>
            <td class="r">${nf(0).format(x.handel)}</td></tr>`).join('')}
        </table></div>
        <small class="hint">★ heißt: aus dem Kursverlauf dieses Wertpapiers abgeleitet, nicht aus der festen
          Liste. Liegen die oberen Zeilen dicht beieinander, ist die Wahl zwischen ihnen Zufall – dann nimm
          lieber die mit dem kleineren Rückschlag.</small>
      </details>

      <h3 class="probe-h3">Die gefundenen Werte nachrechnen</h3>
      <p class="muted" style="margin:-6px 0 10px">Das Training rechnet schnell und deshalb mit einer schlanken
        Nachbildung. Der <b>Probelauf</b> im Reiter „KI-Agent“ nimmt dieselben Werte und lässt den
        <b>richtigen Agenten</b> darüberlaufen – mit jedem einzelnen Handel. Dort kannst du den Zeitraum auch
        verschieben und aus dem Ergebnis heraus den Agenten anlegen.</p>
      <div class="btns">
        <button class="btn" id="trProbePruef">Prüfteil im Probelauf nachrechnen</button>
        <button class="btn ghost" id="trProbeAlles">Ganzen Zeitraum nachrechnen</button>
      </div>
      <small class="hint"><b>Nimm den Prüfteil</b> – diesen Abschnitt hat die Auswahl nie gesehen. Weichen die
        Zahlen vom Prüfteil oben ab, gilt die aus dem Probelauf: Sie stammt aus der genaueren Rechnung.</small>

      <div class="btns" style="margin-top:14px">
        <button class="btn ghost" id="trNochmal">Noch einmal rechnen</button>
        ${window.vorlagen?.moeglich() ? '<button class="btn ghost" id="trVorlage">Als Vorlage speichern</button>' : ''}
        ${r.taktTag
          ? '<button class="btn" id="trUebernehmen">Als echten Agenten übernehmen</button>'
          : '<button class="btn" id="trTagesTakt">Mit Tagestakt neu rechnen</button>'}
      </div>
      <small class="hint">${r.taktTag
        ? 'Übernehmen legt einen Agenten an, der <b>nur Vorschläge macht</b> – handeln darf er erst, '
          + 'wenn du das im Reiter „KI-Agent“ umstellst.'
        : `Übernehmen geht nur aus dem Tagestakt: Der Agent im laufenden Spiel lernt immer auf Tageskerzen. `
          + `Ein Lernfenster von ${nf(0).format(r.gewaehlt.lernfenster)} Takten wären dort `
          + `${nf(0).format(r.gewaehlt.lernfenster)} Börsentage statt „${esc(r.taktName)}“ – also etwas ganz `
          + `anderes. Die anderen Takte sind zum Ausprobieren da.`}</small>
    </div>`;
    $('#trNochmal').onclick = starten;
    if ($('#trVorlage')) $('#trVorlage').onclick = () => window.vorlagen.speichern('tr');
    $('#trProbePruef').onclick = () => probelauf(true);
    $('#trProbeAlles').onclick = () => probelauf(false);
    if ($('#trUebernehmen')) $('#trUebernehmen').onclick = uebernehmen;
    if ($('#trTagesTakt')) $('#trTagesTakt').onclick = () => {
      T.takt = TAKT_UEBERNEHMBAR;
      waehlen();
      starten();
    };
  }

  /* Dieselben Werte in den Probelauf des Reiters „KI-Agent“ geben. Dort steht das Formular schon –
     ein zweites hier wäre dieselbe Sache ein zweites Mal, mit allen Gelegenheiten, auseinanderzulaufen.
     Die Felder füllt agent.js über window.probelaufFuellen und wechselt selbst den Reiter. */
  function probelauf(nurPruefteil) {
    const r = T.ergebnis;
    if (!r) return;
    if (!window.probelaufFuellen) { toast('Noch nicht bereit', 'Bitte die Seite einmal neu laden.', 'err'); return; }
    window.probelaufFuellen({
      symbol: r.symbol, name: r.name,
      saetze: [r.satz],                       // die Notbremse – im Q-Betrieb der einzige wirksame Satz
      amount: r.einsatz, maxSteps: r.stufen, verkaufAnteil: r.verkaufAnteil, start: r.start,
      von: nurPruefteil ? r.grenze : r.von, bis: r.bis, takt: r.takt,
      art: 'q',
      q: { lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle },
    });
    toast('Werte in den Probelauf übernommen',
      (nurPruefteil ? 'Nur der Prüfteil' : 'Der ganze Zeitraum') + ' – unten auf „Probelauf starten“ drücken', 'ok');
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
        verkaufAnteil: r.verkaufAnteil,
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
