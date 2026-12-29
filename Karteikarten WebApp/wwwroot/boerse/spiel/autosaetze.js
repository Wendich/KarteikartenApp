'use strict';
/* Börsenspiel – Reiter „Auf Zeitspanne prüfen“ (früher „Auto-Sätze“): eine Aktie oder ein ganzes Paket über eine
   Zeitspanne durchspielen und dabei Sätze für den KI-Agenten erzeugen lassen. Jeder Verlauf (Kauf- und Tiefentraining,
   Index-Reihe, Marathon, eigene Fonds) übergibt per Knopf an window.zeitspannePruefen. Ein Paket läuft Aktie für Aktie.

   Du sagst Wertpapier, Zeitraum, Takt und wie viel Geld insgesamt da ist. Jeder Plan bekommt genau diesen Betrag. Der Server
   (Services/Boerse/BoersenSpielMischer.cs, Betriebsart „mix“) probiert daraufhin *vollständige
   Pläne* durch – Gewinnziel, Verlustgrenze, Nachkauf-Abstand, Messlatte,
   Schnellverkauf, Stufenzahl und Verkaufsanteil, alles kreuzweise. Nicht geraten, sondern in
   festen Schrittweiten abgeschritten: vier Raster von „grob“ (ein paar tausend Pläne) bis
   „sehr fein“ (knapp drei Millionen). Am Ende stehen drei fertige Vorlagen mit ausgeschriebenen
   Sätzen, wie sie der Agent versteht.

   Das gab es schon, aber versteckt: als Knopf im Antrainieren-Kasten *innerhalb* des
   Agenten-Dialogs – man musste also erst einen Agenten anlegen, um Sätze für ihn zu suchen.
   Hier steht es für sich.

   Ehrlich bleiben, wie überall im Spiel: Die Vorlage mit dem größten Ertrag ist die, die am
   ehesten nur die Vergangenheit auswendig gelernt hat. Empfohlen wird deshalb die, die in jedem
   Drittel des Lernteils bestanden hat, und beurteilt wird am Prüfteil, den die Auswahl nie
   gesehen hat.

   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, parseNum, toast, refresh, setView, base,
   cs, nf, dt, S). */
(() => {
  const PAKET_MAX = 20;
  const A = { geld: +localStorage.getItem('bh-zeitspanne-geld') || 10000, papiere: [], ergebnisse: [], halt: false, jahre: 2, takt: '1d', raster: '', laeuft: false, ergebnis: null,
    // Aus dem Live übernommen: { liste, takt, zeit, name }. Dann rechnet sein Meister jede Aktie mit.
    live: null,
    // Die trainierte KI aus „Live KI Training“ rechnet dieselbe Zeit mit
    ki: localStorage.getItem('bh-zeitspanne-ki') !== '0', sofort: false,
    // Eigener Zeitraum mit Datum. Beide leer = aus, dann gelten die festen Stufen oben.
    vonDatum: '', bisDatum: '',
    // Takt eines übernommenen Fonds, den die feste Liste nicht hat (z. B. „4d“ oder „7h“) – bekommt
    // dann einen eigenen Knopf: [Schlüssel, Name].
    fondsTakt: null };
  /// Ein Unix-Zeitstempel (Sekunden) als „2025-03-17“ – die Schreibweise, die <input type="date"> will.
  const alsDatum = ts => !(ts > 0) ? '' : new Date(ts * 1000).toISOString().slice(0, 10);
  const eigenerZeitraum = () => !!(A.vonDatum && A.bisDatum);

  const JAHRE = [[0.5, 'Letztes halbes Jahr'], [1, 'Letztes Jahr'], [1.5, 'Letzte 1,5 Jahre'], [2, 'Letzte 2 Jahre'],
    [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre'], [10, 'Letzte 10 Jahre']];
  // Sechs Takte waren es bis zum 25.12.2026; es fehlten die, die das Kauftraining längst
  // kennt. Die halben Stunden (30m, 90m, …) stehen bewusst NICHT hier: Sie entstehen aus
  // 15-Minuten-Kerzen, und die gibt es nur für die letzten knapp zwei Monate – für einen Satz,
  // der dauerhaft laufen soll, ist das zu wenig Geschichte. Wer sie braucht, nimmt das
  // Kauftraining mit eigener Zahl.
  const TAKTE = [['15m', '15 Minuten'], ['60m', '1 Stunde'], ['2h', '2 Stunden'],
    ['4h', '4 Stunden'], ['12h', '12 Stunden'], ['1d', '1 Tag'], ['2d', '2 Tage'],
    ['3d', '3 Tage'], ['1wk', '1 Woche'], ['1mo', '1 Monat']];
  const takte = () => A.fondsTakt ? [...TAKTE, A.fondsTakt] : TAKTE;
  /// Dieselben Schreibweisen, die BoersenTakt.Lesen auf dem Server versteht.
  const taktGueltig = t => /^\d{1,4}([.,]\d{1,3})?(m|h|d)$/.test(t);
  const RASTER = [
    ['', 'automatisch – das feinste, das in ein paar Sekunden durchläuft'],
    ['grob', 'grob – sofort fertig'],
    ['mittel', 'mittel'],
    ['fein', 'fein'],
    ['sehr fein', 'sehr fein – dauert am längsten'],
  ];

  const p1 = x => nf(1, 1).format(x ?? 0);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');
  const karte = (titel, wert, unten, cls = '') =>
    `<div class="probe-karte"><div class="t">${esc(titel)}</div><div class="v ${cls}">${wert}</div>
     <div class="sub">${unten}</div></div>`;

  function aufbauen() {
    const ziel = $('#v-autosaetze');
    if (!ziel || ziel.dataset.fertig) return;
    ziel.dataset.fertig = '1';
    ziel.innerHTML = `
    <div id="asAuto"></div>
    <div class="panel">
      <div class="panel-head"><h2>Auf Zeitspanne prüfen</h2>
        <span class="muted">Eine Aktie oder ein ganzes Paket</span></div>
      <p style="margin:0 0 10px">Aktien kommen aus der Suche oder mit dem Knopf <b>„Auf Zeitspanne prüfen“</b> aus jedem Verlauf hierher.
        Für jede sucht das Programm einen Handelsplan und testet ihn danach an Kursen, die es noch nicht kannte.${kann('lage') ? ' Unter <b>„Kurz gesagt“</b> steht dann, wie die Aktie gerade dasteht und was die Prüfung ergeben hat.' : ''}</p>
      <details style="margin:0 0 14px"><summary class="muted">Was wird dabei ausprobiert?</summary>
      <p class="muted">Gesucht wird in den ersten zwei Dritteln der Zeitspanne, getestet im letzten Drittel. Aus einem Training kommen nur Aktien, Takt und Zeitspanne.
        Aus dem <b>Live</b> kommt der Meister mit und wird auf derselben Zeitspanne geprüft.</p>
      <p class="muted" style="margin:0 0 14px">Der Agent handelt nach Sätzen, die du schreibst. Hier schreibt
        sie das Programm: Es spielt <b>vollständige Pläne</b> auf alten Kursen durch – Gewinnziel,
        Verlustgrenze, Nachkauf-Abstand, Schnellverkauf nach einem Anstieg, Stufenzahl und Verkaufsanteil, alles kreuzweise
        miteinander. Die Werte werden dabei in <b>festen Schrittweiten</b> abgeschritten; wie eng, bestimmst
        du unten. Heraus kommen drei fertige Vorlagen mit ausgeschriebenen Sätzen.</p></details>

      <form id="asForm" autocomplete="off" onsubmit="return false">
        <label class="field"><span>1. Wertpapiere</span>
          <div class="search-box">
            <input id="asSuche" type="search" placeholder="Wertpapier oder eigener Fonds – Name, Kürzel, ISIN oder Fondsnummer" autocomplete="off">
            <div class="search-results" id="asTreffer"></div>
          </div>
          <small class="hint">Deine <b>eigenen Fonds</b> findest du hier ebenfalls – nach Name, Fondsnummer
            oder einem ihrer Wertpapiere. Sie bringen Takt und genauen Zeitraum des Fonds mit. Bis zu ${PAKET_MAX} Aktien sind möglich.</small></label>
        <div id="asLive"></div>
        <div id="asGewaehlt" class="chips links" style="margin:-6px 0 14px"></div>

        <label class="field"><span>2. Welcher Zeitraum soll durchgespielt werden?</span>
          <div class="chips links" id="asJahre">${JAHRE.map(([j, n]) =>
            `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div>
          <div class="input-row" style="margin-top:8px">
            <span class="unit">oder genau von</span>
            <input id="asVon" type="date" style="max-width:10rem">
            <span class="unit">bis</span>
            <input id="asBis" type="date" style="max-width:10rem">
            <button type="button" class="btn ghost small" id="asDatumWeg">zurück zu den Stufen</button>
          </div>
          <small class="hint" id="asZeitraumInfo"></small>
          <small class="hint">Die ersten zwei Drittel sind der Lernteil – dort wird gesucht. Das letzte
            Drittel ist der Prüfteil, den die Auswahl nie zu sehen bekommt.</small></label>

        <label class="field"><span>3. Takt</span>
          <div class="chips links" id="asTakt"></div>
          <small class="hint" id="asTaktInfo"></small></label>

        <div class="row2">
          <label class="field"><span>4. Wie viel Geld insgesamt?</span>
            <div class="input-row"><input id="asGeld" type="text" inputmode="decimal" value="${esc(String(A.geld).replace('.', ','))}">
              <span class="unit">${esc(cs(base()))} je Aktie</span></div>
            <small class="hint">Diesen Betrag bekommt jeder Plan, das Halten und der Meister aus dem Live. Dazu kommt nur Gewinn, der wieder eingesetzt wird.
              Das Programm sucht nur noch, auf wie viele gleich große Käufe (1 bis 8) er verteilt wird.</small></label>

          <label class="field"><span>5. Wie eng sollen die Schritte sein?</span>
            <select id="asRaster">${RASTER.map(([w, n]) =>
              `<option value="${esc(w)}" ${w === A.raster ? 'selected' : ''}>${esc(n)}</option>`).join('')}</select>
            <small class="hint">Je enger das Raster, desto mehr Zwischenwerte werden ausprobiert – und desto
              eher ist der beste Plan einer, der nur zufällig zur Vergangenheit passt. „Automatisch“ nimmt
              das feinste Raster, das auf den 16 zugeteilten Kernen in Sekunden durchläuft; ein von Hand
              gewähltes feineres wird nur genommen, solange es nicht ausufert.</small></label>
        </div>

        ${kann('kipruefen') ? `<label class="as-ki"><input type="checkbox" id="asKi"${A.ki ? ' checked' : ''}> <span><b>Die trainierte KI mitprüfen</b><br>
          <small class="muted">Aus „Live KI Training“. Rechnet sie mit unruhigen Wochen, ist weniger Geld im Markt.${kann('kikrypto') ? ' Kryptowährungen bekommen von selbst die Krypto-KI.' : ''}</small></span></label>` : ''}
        ${kann('bremsesofort') ? `<label class="as-ki"><input type="checkbox" id="asBremse"${A.sofort ? ' checked' : ''}> <span><b>Verlustgrenze sofort auslösen</b><br>
              <small class="muted">Verkauft mitten im Takt, sobald der Tiefstkurs die Grenze berührt, statt erst zum Schlusskurs. In der Messung war das im Schnitt nicht besser.</small></span></label>` : ''}
        <div class="btns"><button class="btn big" id="asStart">Prüfen</button>
          <button type="button" class="btn ghost" id="asHalt" hidden>Anhalten</button></div>
      </form>
    </div>
    ${window.laufVerlauf.html('pruef')}
    <div id="asEntwicklung"></div>
    <div id="asKurz"></div>
    <div id="asPaket"></div>
    <div id="asErgebnis"></div>`;
    window.autoPruefen.zeichnen();

    waehlen();
    let timer, suche = 0;
    $('#asSuche').oninput = e => {
      clearTimeout(timer);
      const nr = ++suche;
      const q = e.target.value.trim();
      if (!q) { $('#asTreffer').innerHTML = ''; return; }
      // Die eigenen Fonds stecken schon im geladenen Spielstand – sofort da, ohne Anfrage.
      // Ein Fonds steht als Ganzes da und darunter mit jedem seiner Papiere.
      const eigene = (window.fondsTreffer ? window.fondsTreffer(q) : []).flatMap(f =>
        ((f.papiere || []).length > 1 ? [`<div class="sr" data-s="*" data-fonds="${esc(f.id)}"><div><div class="n">${esc(f.name)}</div>
            <div class="muted">alle ${f.papiere.length} Wertpapiere · Takt ${esc(f.taktName || f.takt)}</div></div>
            <div class="m">Eigener Fonds<br>als Paket</div></div>`] : []).concat((f.papiere || []).map(pp => `<div class="sr" data-s="${esc(pp.symbol)}" data-n="${esc(pp.name || pp.symbol)}"
            data-fonds="${esc(f.id)}"><div>
            <div class="n">${esc(pp.name || pp.symbol)}</div>
            <div class="muted">aus „${esc(f.name)}“ · Takt ${esc(f.taktName || f.takt)}</div></div>
            <div class="m">Eigener Fonds<br>mit Zeitraum</div></div>`))).join('');
      if (eigene) $('#asTreffer').innerHTML = eigene;
      const verdrahten = () => {
        $$('#asTreffer .sr[data-s]').forEach(el => el.onclick = () => {
          // Eine noch laufende Suche darf die Liste nach der Auswahl nicht wieder aufklappen.
          clearTimeout(timer); suche++;
          const f = el.dataset.fonds ? (S?.fonds || []).find(x => String(x.id) === el.dataset.fonds) : null;
          $('#asTreffer').innerHTML = ''; $('#asSuche').value = '';
          if (f) {
            // Derselbe Weg wie der Knopf im Fonds – ein Eingang, eine Regel.
            window.zeitspannePruefen({
              papiere: el.dataset.s === '*' ? f.papiere : [{ symbol: el.dataset.s, name: el.dataset.n }],
              jahre: A.jahre, takt: f.takt, taktName: f.taktName, von: f.von, bis: f.bis,
              woher: `aus deinem Fonds „${f.name}“`,
            });
            return;
          }
          if (A.papiere.length >= PAKET_MAX) { toast('Das Paket ist voll', `Höchstens ${PAKET_MAX} Aktien`, 'err'); return; }
          if (!A.papiere.some(x => x.symbol === el.dataset.s)) A.papiere.push({ symbol: el.dataset.s, name: el.dataset.n });
          waehlen();
        });
      };
      verdrahten();
      timer = setTimeout(async () => {
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          if (nr !== suche) return;
          $('#asTreffer').innerHTML = eigene + (r.length
            ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div>
                <div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div>
                <div class="m">${esc(x.type)}</div></div>`).join('')
            : (eigene ? '' : '<div class="sr muted">Nichts gefunden</div>'));
          verdrahten();
        } catch (err) { if (nr !== suche) return; $('#asTreffer').innerHTML = eigene + `<div class="sr neg">${esc(err.message)}</div>`; verdrahten(); }
      }, 280);
    };

    // Eine feste Stufe anzuklicken hebt den eigenen Zeitraum auf: Zwei Zeiträume gleichzeitig
    // gibt es nicht, und still den einen gewinnen zu lassen wäre schlimmer als ihn zu löschen.
    $$('#asJahre .chip').forEach(b => b.onclick = () => {
      A.jahre = +b.dataset.j; A.vonDatum = ''; A.bisDatum = '';
      $('#asVon').value = ''; $('#asBis').value = '';
      waehlen();
    });
    $('#asVon').onchange = () => { A.vonDatum = $('#asVon').value; waehlen(); };
    $('#asBis').onchange = () => { A.bisDatum = $('#asBis').value; waehlen(); };
    $('#asDatumWeg').onclick = () => {
      A.vonDatum = ''; A.bisDatum = '';
      $('#asVon').value = ''; $('#asBis').value = '';
      waehlen();
    };
    $('#asRaster').onchange = () => { A.raster = $('#asRaster').value; };
    $('#asStart').onclick = starten;
    $('#asHalt').onclick = () => { A.halt = true; $('#asHalt').disabled = true; };
  }

  /// Die Aktien im Formular mit ihrer Zeitspanne für das Bild darunter
  function entwicklungZeigen() {
    const jetzt = Date.now() / 1000, tag = s => Date.parse(`${s}T00:00:00Z`) / 1000;
    window.entwicklung.zeigen({ papiere: A.papiere.slice(), ...(eigenerZeitraum() ? { von: tag(A.vonDatum), bis: Math.min(jetzt, tag(A.bisDatum) + 86399) } : { von: jetzt - A.jahre * 365.25 * 86400, bis: jetzt }) });
  }
  function waehlen() {
    entwicklungZeigen();
    window.kurzfazit.zeigen(A.papiere, A.laeuft ? [] : A.ergebnisse);
    $('#asGewaehlt').innerHTML = A.papiere.length
      ? A.papiere.map((x, i) => `<button type="button" class="chip on" data-as-weg="${i}" title="Entfernen">${esc(x.name || x.symbol)} ✕</button>`).join('')
        + (A.papiere.length > 1 ? '<button type="button" class="chip" data-as-weg="alle">Alle entfernen</button>' : '')
      : '<small class="hint">Noch nichts gewählt</small>';
    $$('#asGewaehlt [data-as-weg]').forEach(b => b.onclick = () => {
      if (b.dataset.asWeg === 'alle') A.papiere = []; else A.papiere.splice(+b.dataset.asWeg, 1);
      waehlen();
    });
    if (!A.laeuft) $('#asStart').textContent = A.papiere.length > 1 ? `${A.papiere.length} Aktien prüfen` : 'Prüfen';
    $$('#asJahre .chip').forEach(b =>
      b.classList.toggle('on', !eigenerZeitraum() && +b.dataset.j === A.jahre));
    if ($('#asZeitraumInfo')) {
      const tage = eigenerZeitraum()
        ? Math.round((new Date(A.bisDatum) - new Date(A.vonDatum)) / 86400000) : 0;
      $('#asZeitraumInfo').innerHTML = !eigenerZeitraum()
        ? (A.vonDatum || A.bisDatum
          ? '<b class="neg">Es fehlt noch ein Datum</b> – solange beide nicht gesetzt sind, gilt die '
            + 'angeklickte Stufe darüber.'
          : 'Die Stufen enden immer heute. Brauchst du genau den Zeitraum eines Trainings – etwa um '
            + 'einen übernommenen Fonds auf denselben Kursen zu vergleichen –, trag ihn hier mit Datum ein.')
        : tage < 21
          ? `<b class="neg">Zu kurz: ${nf(0).format(tage)} Tage.</b> Zwischen „von“ und „bis“ müssen `
            + 'mindestens drei Wochen liegen, sonst bleibt nach dem Vorlauf nichts zum Prüfen übrig.'
          : `<b>Eigener Zeitraum: ${nf(0).format(tage)} Tage</b> – die festen Stufen darüber sind damit `
            + 'aus. Der Endtag zählt ganz mit. In feinen Takten reicht der Kursdienst nur rund zwei Jahre '
            + 'zurück; liegt dein „von“ davor, wird gekürzt und das steht im Ergebnis.';
    }
    if ($('#asLive')) {
      $('#asLive').innerHTML = A.live ? `<p style="margin:0 0 10px">Mitgeprüft wird der <b>Meister aus dem Live: ${esc(A.live.name)}</b> <button type="button" class="btn ghost small" id="asLiveWeg">Ohne ihn</button></p>` : '';
      if ($('#asLiveWeg')) $('#asLiveWeg').onclick = () => { A.live = null; waehlen(); };
    }
    // Jedes Mal neu gezeichnet, weil der Takt eines übernommenen Fonds dazukommen kann.
    $('#asTakt').innerHTML = takte().map(([w, n]) =>
      `<button type="button" class="chip${w === A.takt ? ' on' : ''}" data-t="${esc(w)}">${esc(n)}</button>`).join('');
    $$('#asTakt .chip').forEach(b => b.onclick = () => { A.takt = b.dataset.t; waehlen(); });
    $('#asTaktInfo').textContent = /[hm]$/.test(A.takt)
      ? (/h$|^60m$/.test(A.takt) ? 'In Stunden-Takten gibt es nur rund zwei Jahre Kurse (bei vielen Kryptowährungen über sechs), und'
        : 'In Minuten-Takten gibt es nur knapp zwei Monate Kurse, und')
        + ' jeder Handel kostet Gebühr. Die gefundenen '
        + 'Sätze laufen im Spiel trotzdem auf Tageskursen – zum Ausprobieren gedacht.'
      : 'Der Agent im Spiel schaut einmal am Tag nach. Zum Übernehmen passt der Tagestakt am besten.';
  }

  async function starten() {
    if (A.laeuft) return;
    if (!A.papiere.length) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    const geld = parseNum($('#asGeld').value);
    if (!(geld >= 100)) { toast('Betrag fehlt', 'Mindestens 100', 'err'); return; }
    A.geld = geld;
    if ($('#asKi')) A.ki = $('#asKi').checked;
    A.sofort = !!$('#asBremse')?.checked;
    const ki = A.ki && kann('kipruefen');
    try { localStorage.setItem('bh-zeitspanne-ki', A.ki ? '1' : '0'); } catch { /* voll */ }
    try { localStorage.setItem('bh-zeitspanne-geld', geld); } catch { /* voll */ }
    const papiere = A.papiere.slice();
    const paket = papiere.length > 1;
    // Einmal festhalten: Wer während eines langen Pakets am Formular dreht, soll keine gemischten Ergebnisse bekommen.
    const auftrag = {
      art: 'mix', jahre: A.jahre, takt: A.takt,
      vonDatum: eigenerZeitraum() ? A.vonDatum : null,
      bisDatum: eigenerZeitraum() ? A.bisDatum : null,
      startgeld: geld, ki, bremseSofort: A.sofort, amount: geld / 8, maxSteps: 4, verkaufAnteil: 100, raster: A.raster || null,
    };
    // Der Meister kennt nur seinen eigenen Takt.
    const live = A.live && A.live.takt === A.takt ? A.live : null;
    if (A.live && !live) toast('Ohne Meister', 'Er gilt nur für seinen Takt. Geprüft wird nur die eigene Suche.', 'err');
    A.mitMeister = !!live;
    A.laeuft = true; A.halt = false; A.ergebnisse = [];
    const ts = Math.floor(Date.now() / 1000), kopf = {
      id: `pruef-${Date.now()}`, typ: 'pruef', ts, fertig: true, takt: takte().find(x => x[0] === A.takt)?.[1] || A.takt,
      titel: papiere.length <= 2 ? papiere.map(x => x.name || x.symbol).join(', ') : `${papiere[0].name || papiere[0].symbol} und ${papiere.length - 1} weitere`,
      zeit: auftrag.vonDatum ? `${[auftrag.vonDatum, auftrag.bisDatum].map(x => x.split('-').reverse().join('.')).join(' bis ')}` : JAHRE.find(x => x[0] === A.jahre)?.[1] || '',
      einst: { papiere, jahre: A.jahre, takt: A.takt, fondsTakt: A.fondsTakt, vonDatum: auftrag.vonDatum || '', bisDatum: auftrag.bisDatum || '', geld, raster: A.raster, ki: A.ki, sofort: A.sofort, live },
    };
    window.kurzfazit.zeigen(papiere, []);
    $('#asStart').disabled = true;
    $('#asHalt').hidden = !paket; $('#asHalt').disabled = false;
    $('#asPaket').innerHTML = '';
    $('#asErgebnis').innerHTML = paket ? '' : `<div class="panel"><p class="muted">Rechnet … Das dauert meist ein bis sechs Sekunden.</p></div>`;
    try {
      for (const p of papiere) {
        if (A.halt) break;
        A.gerade = p;
        if (paket) paketZeigen(papiere, p);
        try {
          // Beides zugleich: die eigene Plansuche und, wenn die Aktie aus dem Live kommt, sein Meister
          const [r, m] = await Promise.allSettled([api.post('/api/agent/antrainieren', { ...auftrag, symbol: p.symbol }),
            live ? api.post('/api/live/pruefen', { symbol: p.symbol, liste: live.liste, takt: live.takt, zeit: live.zeit, startgeld: geld, spanne: auftrag.vonDatum ? `${auftrag.vonDatum}_${auftrag.bisDatum}` : String(auftrag.jahre) }) : null]);
          const e = { ...p, r: r.value, fehler: r.reason?.message, m: m.value || undefined, mFehler: m.reason?.message, geld };
          A.ergebnisse.push(e);
          if (!paket) {
            if (e.r) { A.ergebnis = e.r; zeigen(e.r); } else $('#asErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.fehler)}</p></div>`;
            if (live) { $('#asPaket').innerHTML = meisterZeigen(e); window.handelsbild.zeigen($('#asBild-meister'), e.m?.diagramm); }
          }
        } catch (e) { A.ergebnisse.push({ ...p, fehler: e.message }); }
        // Nach jeder Aktie: So geht auch ein halbes Paket beim Neuladen nicht verloren.
        if (A.ergebnisse.some(x => x.r || x.m)) window.laufVerlauf.speichern(kopf, A.ergebnisse.map(x => {
          const v = x.r?.ergebnis?.empfohlen, z = live ? x.m && [x.m.pruef, x.m.halten, x.m.handel] : v && [v.pruefErtrag, x.r.haltenPruef, v.pruefHandel];
          return { symbol: x.symbol, name: x.name || x.symbol, ertrag: z?.[0], halten: z?.[1], handel: z?.[2], ...(x.r ? { von: x.r.von, bis: x.r.bis } : {}) };
        }), { ergebnisse: A.ergebnisse.slice(), mitMeister: !!live });
      }
      if (paket) paketZeigen(papiere, null);
    } finally {
      A.laeuft = false;
      $('#asStart').disabled = false; $('#asHalt').hidden = true;
      waehlen();
      if (kann('lage') && A.ergebnisse.some(x => x.r)) $('#asKurz').scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  }

  const ohneHandel = 'Kein Handel: In diesem Abschnitt traf nie eine Kaufregel zu. Das Geld blieb liegen, deshalb 0 %.';
  const wurde = (start, prozent) => start * (1 + prozent / 100);
  const plusGeld = (x, w) => (x >= 0.005 ? '+' : '') + money(x, w);
  /// Dieselben drei Karten wie im Kauf- und Tiefentraining: Endbetrag mit Gewinn, nur halten, Unterschied
  const geldKarten = (start, plan, halten, w) => {
    const gewinn = wurde(start, plan) - start, d = wurde(start, plan) - wurde(start, halten);
    return karte('Aus ' + money(start, w) + ' wurden', money(start + gewinn, w), `${gewinn < 0 ? 'Verlust' : 'Gewinn'} ${plusGeld(gewinn, w)} (${proz(plan)})`, klasse(plan))
      + karte('Nur halten hätte ergeben', money(wurde(start, halten), w), proz(halten), klasse(halten))
      + karte('Unterschied zum Halten', plusGeld(d, w), `${proz(plan - halten)}, in Prozentpunkten`, klasse(plan - halten));
  };
  /// Was der Meister aus dem Live auf dieser Zeitspanne geschafft hat
  function meisterZeigen(x) {
    if (!x.m) return `<div class="panel"><h2>Meister aus dem Live</h2><p class="neg">${esc(x.mFehler || 'Kein Ergebnis')}</p></div>`;
    const m = x.m;
    return `<div class="panel"><div class="panel-head"><h2>${esc(m.meister)}</h2><span class="muted">${esc(x.name || x.symbol)} · ${new Date(m.von * 1000).toLocaleDateString('de-DE')} bis ${new Date(m.bis * 1000).toLocaleDateString('de-DE')} · einmal gerechnet, Seed ${nf(0).format(m.seed)}</span></div>
      <h4 class="probe-h3">Prüfteil – diese Zahl zählt</h4>
      <div class="probe-karten">${geldKarten(x.geld, m.pruef, m.halten, base())}
        ${karte('Größter Rückschlag', `${p1(m.rueckschlag)} %`, 'zwischendurch im Minus')}
        ${karte('Handel', nf(0).format(m.handel), `Gebühren ${p1(m.gebuehren)} %`)}</div>
      ${m.handel ? '' : `<p class="muted">${ohneHandel}</p>`}
      ${window.handelsbild.platz(m.diagramm, 'asBild-meister')}
      <small class="hint">Das ist die Einstellung aus dem Live. Die Vorschläge darunter sind eine eigene Suche nach Sätzen für einen Agenten. Der Zufallsstart ist ein anderer als im Live, die Zahl kann darum abweichen. Beim Wiederholen bleibt sie gleich.</small></div>`;
  }

  /// Die trainierte KI auf dem Prüfteil: nur sie, ohne die Sätze darunter
  function kiZeigen(r) {
    const k = r.ki;
    if (!k) return '';
    if (k.fehler) return `<div class="panel"><h2>Die trainierte KI</h2><p class="muted" style="margin-bottom:0">${esc(k.fehler)}</p></div>`;
    const w = r.waehrung, start = r.start, datum = t => new Date(t * 1000).toLocaleDateString('de-DE'), weniger = k.haltenRueckschlag - k.rueckschlag;
    return `<div class="panel"><div class="panel-head"><h2>Die trainierte KI</h2><span class="muted">${datum(k.von)} bis ${datum(k.bis)}${k.fassung ? ` · Meister Fassung ${nf(0).format(k.fassung.nr)}` : ''}</span></div>
      <p style="margin-top:0"><b>${k.ertrag > k.halten ? 'Mehr als mit Halten' : 'Weniger als mit Halten'}, ${(k.ertrag > k.halten) === (weniger > .5) ? 'und' : 'aber'} der größte Rückschlag war ${Math.abs(weniger) <= .5 ? 'etwa gleich' : weniger > 0 ? `um ${p1(weniger)} Punkte kleiner` : `um ${p1(-weniger)} Punkte größer`}.</b></p>
      ${k.bekannt ? '<p class="neg"><b>Mit Vorsicht:</b> Ein Teil dieser Zeit liegt vor 2024. Daran wurde die KI ausgesucht, die Zahl ist also geschönt.</p>' : ''}
      <div class="probe-karten">${geldKarten(start, k.ertrag, k.halten, w)}
        ${karte('Größter Rückschlag', `${p1(k.rueckschlag)} %`, `nur halten ${p1(k.haltenRueckschlag)} %`)}
        ${karte('Geld im Markt', `${nf(0).format(k.imMarkt)} %`, 'im Durchschnitt')}
        ${karte('Handel', nf(0).format(k.handel), `Gebühren ${money(k.gebuehren, w)}`)}</div>
      ${window.handelsbild.platz(k.diagramm, 'asBild-ki')}
      <small class="hint">Sie schätzt nur, wie stark der Kurs schwankt, nicht ob er steigt. Einmal je Woche wird nachgesehen und erst ab 10 Punkten Unterschied gehandelt. Gerechnet auf demselben letzten Drittel wie die Vorschläge.</small></div>`;
  }

  // Sortieren wie im Verlauf von Kauftraining und Live
  const ord = { nach: 'neu', positiv: false };
  try { Object.assign(ord, JSON.parse(localStorage.getItem('bh-zeitspanne-ordnung') || '{}')); } catch { /* Vorgaben */ }

  const zeitraum = r => [r.grenze, r.bis].map(t => new Date(t * 1000).toLocaleDateString('de-DE')).join(' bis ');

  /* Das Paket: eine Zeile je Aktie und der Durchschnitt. Gezählt wird nur der Prüfteil des empfohlenen Plans. */
  function paketZeigen(papiere, gerade) {
    window.entwicklung.prueftAb(A.ergebnisse.find(x => x.r)?.r.grenze);
    // Kommt das Paket aus dem Live, zählt der Meister; die eigene Suche steht in einer Spalte daneben.
    const mm = A.mitMeister, e = x => x.r?.ergebnis?.empfohlen, hat = x => !!(mm ? x.m : e(x));
    const gut = A.ergebnisse.filter(hat);
    const plan = x => (mm ? x.m.pruef : e(x).pruefErtrag), halten = x => (mm ? x.m.halten : x.r.haltenPruef), handel = x => (mm ? x.m.handel : e(x).pruefHandel);
    const ki = x => (x.r?.ki && !x.r.ki.fehler ? x.r.ki : null), mitKi = A.ergebnisse.filter(ki), kk = A.ergebnisse.some(x => x.r?.ki);
    const kiSchnitt = f => mitKi.reduce((a, x) => a + ki(x)[f], 0) / Math.max(1, mitKi.length);
    const mittel = f => gut.reduce((a, x) => a + f(x), 0) / Math.max(1, gut.length);
    const zelle = x => `<td class="r ${klasse(x)}">${proz(x)}</td>`;
    const w = (!mm && gut[0]?.r.waehrung) || base(), start = x => (mm ? x.geld : x.r.ergebnis.start);
    const ende = x => wurde(start(x), plan(x)), endeHalten = x => wurde(start(x), halten(x)), summe = f => gut.reduce((a, x) => a + f(x), 0);
    // Betrag oben, Prozent darunter
    const geld = (betrag, prozent) => `<td class="r ${klasse(prozent)}"><b>${betrag}</b><br><small>${proz(prozent)}</small></td>`;
    // Ohne Plan gibt es keine Zahl: Solche Zeilen stehen beim Sortieren unten. Der Durchschnitt zählt immer alle Aktien.
    const rang = x => (!hat(x) ? -Infinity : ord.nach === 'pruef' ? plan(x) : plan(x) - halten(x));
    const zeilen = A.ergebnisse.map((x, i) => ({ x, i })).reverse().filter(({ x }) => !ord.positiv || (hat(x) && plan(x) > 0));
    if (ord.nach !== 'neu') zeilen.sort((a, b) => (rang(a.x) === rang(b.x) ? 0 : rang(b.x) > rang(a.x) ? 1 : -1));
    const versteckt = A.ergebnisse.length - zeilen.length;
    const knopf = (id, t, titel) => `<button type="button" class="btn ghost small${ord.nach === id ? ' gewaehlt' : ''}" data-as-ord="${id}" title="${titel}">${t}</button>`;
    $('#asPaket').innerHTML = `<div class="panel">
      <div class="panel-head"><h2>Ergebnis des Pakets${mm ? ' mit dem Meister aus dem Live' : ''}</h2><span class="muted">${gerade
        ? `rechnet ${esc(gerade.name || gerade.symbol)} · ${A.ergebnisse.length} von ${papiere.length} fertig`
        : `${A.ergebnisse.length} von ${papiere.length} Aktien geprüft`}${versteckt ? ` · ${versteckt} ausgeblendet` : ''}</span></div>
      ${window.tendenz.zeile('paket', A.ergebnisse.filter(x => x.r).map(x => ({ symbol: x.symbol, von: x.r.von, bis: x.r.bis })))}
      ${gut.length > 1 ? `<div class="probe-karten" style="margin-bottom:10px">${geldKarten(summe(start), mittel(plan), mittel(halten), w)}
        ${karte('Besser als Halten', `${gut.filter(x => plan(x) > halten(x)).length} von ${gut.length}`, `je Aktie ${money(start(gut[0]), w)} Startgeld`)}</div>` : ''}
      <div class="btns" style="margin-bottom:8px">${knopf('neu', 'Neueste zuerst', 'Zuletzt geprüft zuerst')}${knopf('pruef', 'Wertsteigerung ↓', 'Größter Ertrag im Prüfteil zuerst')}${knopf('unterschied', 'Abstand zum Halten ↓', 'Größter Vorsprung gegenüber bloßem Halten zuerst')}
        <button type="button" class="btn ghost small${ord.positiv ? ' gewaehlt' : ''}" data-as-positiv title="Nur Aktien mit positivem Prüfteil">Nur positive</button>
        ${window.papierWahl.oberste('pruefung', 'Prüfung', zeilen.map(({ x }) => ({ s: x.symbol, n: x.name || x.symbol })))}</div>
      ${window.papierWahl.leiste('pruefung', 'Prüfung')}
      <div class="table-wrap"><table class="tbl"><tr><th>Wertpapier</th><th class="r">Endbetrag</th><th class="r">Nur halten</th>
          <th class="r">Unterschied</th><th class="r">Handel</th>${mm ? '<th class="r">Eigene Suche</th>' : ''}${kk ? '<th class="r">Trainierte KI</th>' : ''}<th></th></tr>
        ${zeilen.map(({ x, i }) => `<tr><td>${window.papierWahl.kasten('pruefung', { s: x.symbol, n: x.name || x.symbol })}<b>${esc(x.name || x.symbol)}</b><br><span class="muted">${esc(x.symbol)}</span></td>
          ${hat(x) ? `${geld(money(ende(x), w), plan(x))}${geld(money(endeHalten(x), w), halten(x))}${geld(plusGeld(ende(x) - endeHalten(x), w), plan(x) - halten(x))}<td class="r"${handel(x) ? '' : ` title="${ohneHandel}"`}>${handel(x) ? nf(0).format(handel(x)) : 'keiner'}</td>
            ${mm ? (e(x) ? zelle(e(x).pruefErtrag) : '<td class="r">–</td>') : ''}${kk ? (ki(x) ? geld(money(wurde(x.r.start, ki(x).ertrag), w), ki(x).ertrag) : `<td class="r" title="${esc(x.r?.ki?.fehler || '')}">–</td>`) : ''}<td class="r">${e(x) ? `<button type="button" class="btn ghost small" data-as-einzel="${i}">Plan ansehen</button>` : ''}</td>`
            : `<td colspan="${(mm ? 6 : 5) + (kk ? 1 : 0)}" class="muted" style="white-space:normal">${esc((mm && x.mFehler) || x.fehler || 'Kein Plan gefunden')}</td>`}</tr>`).join('')}
        ${gut.length > 1 ? `<tr class="gewaehlt"><td><b>Alle ${gut.length} zusammen</b></td>${geld(money(summe(ende), w), mittel(plan))}${geld(money(summe(endeHalten), w), mittel(halten))}${geld(plusGeld(summe(ende) - summe(endeHalten), w), mittel(plan) - mittel(halten))}
          <td colspan="${(mm ? 3 : 2) + (kk ? 1 : 0)}" class="muted">besser als Halten: ${gut.filter(x => plan(x) > halten(x)).length} von ${gut.length}</td></tr>` : ''}</table></div>
      ${mitKi.length ? `<p><b>Die trainierte KI</b> kam bei ${mitKi.length} ${mitKi.length === 1 ? 'Aktie' : 'Aktien'} im Schnitt auf <b class="${klasse(kiSchnitt('ertrag'))}">${proz(kiSchnitt('ertrag'))}</b>, Halten auf ${proz(kiSchnitt('halten'))}.
        Größter Rückschlag im Schnitt ${p1(kiSchnitt('rueckschlag'))} % statt ${p1(kiSchnitt('haltenRueckschlag'))} %.${mitKi.some(x => ki(x).bekannt) ? ' Ein Teil der Zeit liegt vor 2024 und ist deshalb geschönt.' : ''}</p>` : ''}
      ${(() => { const f = mm ? [] : gut.filter(x => Number.isFinite(e(x)?.pruefImMarkt)); if (!f.length) return ''; const m = g => f.reduce((a, x) => a + g(x), 0) / f.length, d = m(x => plan(x) - halten(x) * e(x).pruefImMarkt); return `<p><b>Gegen gleich viel gehalten: <span class="${klasse(d)}">${proz(d)}</span>.</b> So viel besser oder schlechter waren die Pläne als Halten mit gleich viel Geld im Markt (im Schnitt ${nf(0).format(100 * m(x => e(x).pruefImMarkt))} %). Nur das zeigt, ob die Zeitpunkte gut gewählt waren.</p>`; })()}
      ${gut.length && !mm ? `<p><b>Gezählt wird nur ${zeitraum(gut[0].r)}</b>, das letzte Drittel deiner Zeitspanne. Die Zeit davor diente der Suche.
        ${gut.length > 1 ? `In dieser Zeit fielen <b>${gut.filter(x => halten(x) < 0).length} von ${gut.length}</b> Werten auch ohne jeden Handel. Ob ein Plan taugt, zeigt deshalb der Unterschied zum Halten, nicht das Vorzeichen.` : ''}</p>`
        : '<small class="hint">Alle Zahlen stammen aus dem letzten Drittel der Zeitspanne, das die Suche nicht gesehen hat.</small>'}</div>`;
    const ordnen = neu => { Object.assign(ord, neu); try { localStorage.setItem('bh-zeitspanne-ordnung', JSON.stringify(ord)); } catch { /* voll */ } paketZeigen(papiere, A.laeuft ? A.gerade : null); };
    $$('#asPaket [data-as-ord]').forEach(b => b.onclick = () => ordnen({ nach: b.dataset.asOrd }));
    $$('#asPaket [data-as-positiv]').forEach(b => b.onclick = () => ordnen({ positiv: !ord.positiv }));
    $$('#asPaket [data-as-einzel]').forEach(b => b.onclick = () => { A.ergebnis = A.ergebnisse[+b.dataset.asEinzel].r; zeigen(A.ergebnis); });
  }

  /* Eine Vorlage: die Zahlen, die fertigen Sätze und die zwei Knöpfe darunter. */
  function vorlage(titel, v, id, empfohlen, r) {
    if (!v) return '';
    const w = r.waehrung, start = r.ergebnis.start;
    return `<h3 class="probe-h3">${empfohlen ? '★ ' : ''}${esc(titel)}</h3>
      <p class="muted" style="margin:0 0 6px">${esc(v.warum)}</p>
      <h4 class="probe-h3">Prüfteil – diese Zahl zählt</h4>
      <div class="probe-karten">
        ${geldKarten(start, v.pruefErtrag, r.haltenPruef, w)}
        ${karte('Größter Rückschlag', `${p1(v.pruefRueckschlag)} %`, 'zwischendurch im Minus')}
        ${karte('Handel', nf(0).format(v.pruefHandel), 'Käufe und Verkäufe')}
      </div>
      ${v.pruefHandel ? '' : `<p class="muted" style="margin:8px 0 0">${ohneHandel}</p>`}
      ${window.handelsbild.platz(v.diagramm, 'asBild-' + id)}
      <h4 class="probe-h3">Lernteil – hier wurde ausgesucht</h4>
      <div class="probe-karten">
        ${geldKarten(start, v.lernErtrag, r.haltenLern, w)}
        ${karte('Größter Rückschlag', `${p1(v.lernRueckschlag)} %`, 'zwischendurch im Minus')}
        ${karte('Handel', nf(0).format(v.lernHandel), 'Käufe und Verkäufe')}
      </div>
      <h4 class="probe-h3">Der Plan</h4>
      <div class="probe-karten">
        ${karte('Schlechtestes Drittel', proz(v.schlechtestesDrittel),
          v.schlechtesterAbstand == null ? 'jedes Drittel des Lernteils einzeln' : `gegen Halten mindestens ${proz(v.schlechtesterAbstand)} in jedem Drittel`, klasse(v.schlechtestesDrittel))}
        ${karte('Gewinnziel', p1(v.ziel) + ' %', v.verlust > 0 ? `Verlustgrenze ${p1(v.verlust)} %` : 'keine Verlustgrenze')}
        ${karte('Nachkauf ab', p1(v.nachkauf) + ' % tiefer',
          v.aufHoch ? 'gemessen am 52-Wochen-Hoch' : v.aufLetztenKauf ? 'gemessen am letzten Kauf' : 'gemessen am Bezugskurs')}
        ${karte('Käufe bis alles investiert ist', nf(0).format(v.stufen), `je ${money(v.einsatz ?? r.einsatz, w)}, höchstens ${money(v.maxImMarkt, w)} gleichzeitig im Markt`)}
        ${karte('Verkauf', nf(0).format(v.verkaufAnteil) + ' %',
          v.verkaufAnteil >= 100 ? 'immer der ganze Bestand' : 'ein Rest bleibt liegen')}
        ${v.schnell ? karte('Schnellverkauf', esc(v.schnell), 'nach einem raschen Anstieg') : ''}
      </div>
      ${v.saetze?.length
        ? `<div class="satz-deutung" style="margin-top:8px">${v.saetze.map(x => `<div>${esc(x)}</div>`).join('')}</div>`
        : '<p class="muted" style="margin:8px 0 0">Keine Sätze – dieser Plan handelt gar nicht.</p>'}
      <div class="btns links">
        <button type="button" class="btn small" data-as-agent="${id}">Als Agenten anlegen</button>
      </div>`;
  }

  function zeigen(r) {
    window.entwicklung.prueftAb(r.grenze);
    const e = r.ergebnis;
    const g = e.gleich || {};
    $('#asErgebnis').innerHTML = `${kiZeigen(r)}
    <div class="panel">
      <div class="panel-head"><h2>Vorschläge für ${esc(r.name || r.symbol)}</h2>
        <span class="muted">${esc(r.symbol)} · Takt ${esc(r.taktName)} · ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>
      ${window.tendenz.zeile('pruefung', [{ symbol: r.symbol, von: r.von, bis: r.bis }])}

      <details style="margin:0 0 12px"><summary class="muted">Technische Angaben zur Rechnung</summary><p class="muted"><b>${nf(0).format(e.gerechnet)} vollständige Pläne</b> im Raster
        „${esc(e.raster)}“ auf ${nf(0).format(e.kerne)} Kernen durchgespielt, in
        ${nf(1, 1).format(e.dauerMs / 1000)} Sekunden. Jeder mit ${money(e.start, r.waehrung)}. Lernteil ${nf(0).format(r.takteLernen)} Takte,
        Prüfteil ${nf(0).format(r.taktePruefen)} Takte. „Nur halten“ hätte ${proz(r.haltenLern)} im Lernteil
        und ${proz(r.haltenPruef)} im Prüfteil gebracht.${A.raster && e.raster !== A.raster
          ? ` <b>Hinweis:</b> Gerechnet wurde im Raster „${esc(e.raster)}“ statt im gewünschten
             „${esc(A.raster)}“ – das hätte hier zu lange gedauert.` : ''}</p></details>

      ${r.hinweis ? `<p class="muted" style="margin:0 0 12px">${esc(r.hinweis)}</p>` : ''}

      ${vorlage('Empfohlen', e.empfohlen, 'empfohlen', true, r)}
      ${g.besteGleichEmpfohlen
        ? '<p class="muted" style="margin-top:14px">Die Vorlage mit dem größten Ertrag ist dieselbe.</p>'
        : vorlage('Größter Ertrag im Lernteil', e.besteErtrag, 'beste', false, r)}
      ${g.ruhigGleichEmpfohlen
        ? '<p class="muted" style="margin-top:14px">Die ruhigste Vorlage ist ebenfalls dieselbe.</p>'
        : vorlage('Die ruhigste', e.ruhigste, 'ruhig', false, r)}

      <h3 class="probe-h3">Was die hundert besten Pläne gemeinsam haben</h3>
      <p class="muted" style="margin:-6px 0 8px">Das ist oft die nützlichere Auskunft als ein einzelner
        Sieger: Worin sich die guten Pläne einig sind, ist eher eine Eigenschaft dieses Wertpapiers als
        ein Zufall.</p>
      <ul class="mix-gemeinsam">${(e.gemeinsam || []).map(x => `<li>${esc(x)}</li>`).join('')}</ul>

      <h3 class="probe-h3">Die zwölf besten Pläne</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th class="r">Ziel</th><th class="r">Verlustgrenze</th><th class="r">Nachkauf</th>
          <th>gemessen an</th><th class="r">Stufen</th><th class="r">Verkauf</th>
          <th class="r">Ertrag</th><th class="r">schlecht. Drittel</th><th class="r">Rückschlag</th></tr>
        ${(e.tabelle || []).map((x, i) => `<tr${i === 0 ? ' class="gewaehlt"' : ''}>
          <td class="r">${p1(x.ziel)} %</td>
          <td class="r">${x.verlust > 0 ? p1(x.verlust) + ' %' : '–'}</td>
          <td class="r">${p1(x.nachkauf)} %${x.anteil > 0 ? `<br><span class="muted">${nf(0).format(x.anteil)} % des Bestands</span>` : ''}</td>
          <td class="muted">${x.aufHoch ? '52-Wochen-Hoch' : x.aufLetztenKauf ? 'letzter Kauf' : 'Bezugskurs'}</td>
          <td class="r">${nf(0).format(x.stufen)}</td>
          <td class="r">${nf(0).format(x.verkaufAnteil)} %</td>
          <td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td>
          <td class="r ${klasse(x.schlechtestesDrittel)}">${proz(x.schlechtestesDrittel)}</td>
          <td class="r">${p1(x.rueckschlag)} %</td></tr>`).join('')}
      </table></div>
      <small class="hint">Alle Zahlen dieser Tabelle stammen aus dem <b>Lernteil</b> – auf ihm wurde
        gesucht, sie sind also geschönt. Liegen die Zeilen dicht beieinander, ist die Reihenfolge zwischen
        ihnen Zufall; nimm dann die mit dem besten schlechtesten Drittel oder dem kleinsten Rückschlag.
        Die ehrliche Zahl steht oben bei den Vorlagen unter „Prüfteil“.</small>
    </div>`;

    window.handelsbild.zeigen($('#asBild-ki'), r.ki?.diagramm, { waehrung: r.waehrung });
    for (const [id, v] of [['empfohlen', e.empfohlen], ['beste', e.besteErtrag], ['ruhig', e.ruhigste]]) window.handelsbild.zeigen($('#asBild-' + id), v?.diagramm, { waehrung: r.waehrung });
    $$('#asErgebnis [data-as-agent]').forEach(b => b.onclick = () => anlegen(b.dataset.asAgent));
    $('#asErgebnis').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  const holen = id => {
    const e = A.ergebnis?.ergebnis;
    if (!e) return null;
    return id === 'beste' ? e.besteErtrag : id === 'ruhig' ? e.ruhigste : e.empfohlen;
  };

  async function anlegen(id) {
    const r = A.ergebnis;
    const v = holen(id);
    if (!r || !v) return;
    if (!v.saetze?.length) { toast('Nichts anzulegen', 'Dieser Plan handelt gar nicht.', 'err'); return; }
    try {
      await api.post('/api/agent', {
        symbol: r.symbol,
        saetze: v.saetze,
        amount: v.einsatz ?? r.einsatz,
        maxSteps: v.stufen,
        verkaufAnteil: v.verkaufAnteil,
        art: 'saetze',
        mode: 'ask',
        active: true,
      });
      await refresh();
      toast('Agent angelegt', `${r.name || r.symbol} – er macht ab jetzt Vorschläge`, 'ok');
      setView('agent');
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  /* Von außen füllen – aus jedem Verlauf und aus dem Reiter „Eigene Fonds“. Nimmt eine Aktie oder ein Paket.

     Übernommen werden Wertpapiere, Zeitraum und Takt. Bringt der Fonds seine zwei Zeitstempel mit
     (von/bis), wird der Zeitraum **genau** übernommen – das ist der Sinn der Übung: Nur auf
     denselben Kursen sind die Ergebnisse vergleichbar. Vorher gab es hier nur die festen Stufen,
     und ein Training vom Februar bis Dezember wurde auf „letztes Jahr“ gerundet, also auf einen
     ganz anderen Abschnitt, der bis heute reichte. Fehlen die Zeitstempel, bleibt es beim Runden.

     Steht der Takt des Fonds nicht in der festen Liste (z. B. „4d“ oder „7h“ aus der Automatik),
     bekommt er einen eigenen Knopf. Nur ein unlesbarer Takt wird abgelehnt, und das wird gesagt. Gestartet wird nicht von selbst: Der Betrag gehört
     dem Nutzer, und die Suche kostet Rechenzeit. */
  window.zeitspannePruefen = ({ papiere = [], jahre, takt, taktName, von, bis, woher, live } = {}) => {
    if (!kann('autosaetze')) { toast('Noch nicht da', 'Der Reiter „Auf Zeitspanne prüfen“ fehlt auf diesem Server.', 'err'); return; }
    if (A.laeuft) { toast('Hier läuft noch eine Prüfung', 'Bitte warte, bis sie fertig ist, oder halte sie an.', 'err'); return; }
    const neu = papiere.filter(x => x?.symbol).slice(0, PAKET_MAX).map(x => ({ symbol: x.symbol, name: x.name || x.symbol }));
    if (!neu.length) { toast('Kein Wertpapier', 'Hier ist keines gespeichert.', 'err'); return; }
    aufbauen();
    A.papiere = neu; A.ergebnisse = [];
    A.live = live && kann('livepruefen') ? live : null;

    const anmerkungen = [];
    if (papiere.length > PAKET_MAX) anmerkungen.push(`nur die ersten ${PAKET_MAX} Aktien`);
    A.vonDatum = '';
    A.bisDatum = '';
    if (von > 0 && bis > von) {
      A.vonDatum = alsDatum(von);
      A.bisDatum = alsDatum(bis);
      anmerkungen.push(`Zeitraum genau übernommen: ${A.vonDatum} bis ${A.bisDatum}`);
    } else if (jahre > 0) {
      const naechste = JAHRE.map(x => x[0]).reduce((a, b) =>
        Math.abs(b - jahre) < Math.abs(a - jahre) ? b : a);
      if (Math.abs(naechste - jahre) > 0.26)
        anmerkungen.push(`Zeitraum auf ${JAHRE.find(x => x[0] === naechste)[1].toLowerCase()} gerundet`);
      A.jahre = naechste;
    }
    if (takt === '1h') takt = '60m';   // so heißt die Stunde hier
    if (takt) {
      if (TAKTE.some(x => x[0] === takt)) A.takt = takt;
      else if (taktGueltig(takt)) { A.fondsTakt = [takt, taktName || takt]; A.takt = takt; }
      else anmerkungen.push(`den Takt „${takt}“ gibt es hier nicht – es bleibt bei „${
        (takte().find(x => x[0] === A.takt) || ['', A.takt])[1]}“`);
    }

    setView('autosaetze');
    if ($('#asVon')) $('#asVon').value = A.vonDatum;
    if ($('#asBis')) $('#asBis').value = A.bisDatum;
    waehlen();
    $('#asErgebnis').innerHTML = ''; $('#asPaket').innerHTML = '';
    const el = $('#v-autosaetze');
    if (el) el.scrollIntoView({ behavior: 'smooth', block: 'start' });
    const was = neu.length > 1 ? `${neu.length} Aktien` : neu[0].name;
    toast('Übernommen', `${was}${woher ? ` ${woher}` : ''}${anmerkungen.length ? ' – ' + anmerkungen.join('; ') : ''}. Unten auf „Prüfen“ drücken.`, 'ok');
  };

  /// Einen Eintrag aus dem Verlauf zurückholen: Formular und Ergebnis, ohne neu zu rechnen
  window.laufVerlauf.anmelden('pruef', {
    laden(k, { daten, zeilen }) {
      if (k.offen) {   // die besten 20 Aktien des Massentests im Kursbild
        const z = (zeilen || []).filter(x => x.bis > x.von && Number.isFinite(x.ertrag)).sort((a, b) => (b.ertrag - b.halten) - (a.ertrag - a.halten)), t = z.slice(0, PAKET_MAX);
        if (t.length) window.entwicklung.zeigen({ papiere: t.map(x => ({ symbol: x.symbol, name: x.name })), von: Math.min(...t.map(x => x.von)), bis: Math.max(...t.map(x => x.bis)), hinweis: `Aus „${k.titel}“${z.length > t.length ? `: die ${t.length} Aktien mit dem größten Abstand zum Halten von ${z.length}` : ''}` });
      }
      if (k.offen) return true;   // ein Massentest: Seine Ergebnisse stehen als Tabelle unter dem Verlauf, das Formular bleibt
      if (A.laeuft) { toast('Hier läuft noch eine Prüfung', 'Bitte warte, bis sie fertig ist, oder halte sie an.', 'err'); return false; }
      const e = k.einst;
      Object.assign(A, { ...e, papiere: e.papiere.slice(), ergebnisse: daten.ergebnisse, mitMeister: daten.mitMeister, ergebnis: null });
      $('#asVon').value = A.vonDatum; $('#asBis').value = A.bisDatum; $('#asRaster').value = A.raster;
      $('#asGeld').value = String(A.geld).replace('.', ',');
      if ($('#asKi')) $('#asKi').checked = A.ki;
      if ($('#asBremse')) $('#asBremse').checked = A.sofort;
      waehlen();
      $('#asPaket').innerHTML = ''; $('#asErgebnis').innerHTML = '';
      const x = A.ergebnisse[0];
      if (e.papiere.length > 1) { paketZeigen(e.papiere, null); $('#asPaket').scrollIntoView({ behavior: 'smooth', block: 'start' }); }
      else {
        if (daten.mitMeister) { $('#asPaket').innerHTML = meisterZeigen(x); window.handelsbild.zeigen($('#asBild-meister'), x.m?.diagramm); }
        if (x.r) { A.ergebnis = x.r; zeigen(x.r); } else $('#asErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(x.fehler || 'Kein Ergebnis')}</p></div>`;
      }
      toast('Geladen', `Stand vom ${dt(k.ts)}. Mit „Prüfen“ rechnest du mit denselben Einstellungen neu.`, 'ok');
    },
  });

  window.autoSaetzeAnzeigen = v => {
    // Den Reiter gibt es erst, wenn der Server die wählbare Schrittweite kennt – wwwroot ist sofort
    // live, der Serverteil erst nach dem Deploy.
    const tab = $('#autoSaetzeTab');
    if (tab) tab.style.display = kann('autosaetze') ? '' : 'none';
    if (v === 'autosaetze') aufbauen();
  };
})();
