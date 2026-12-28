'use strict';
/* Börsenspiel – Reiter „Kauftraining“: der einfache Modus des KI-Agenten.
   Sechs Felder, ein Knopf – die Einstellungen des Q-Lerners sucht der Server selbst
   (Services/Boerse/BoersenSpielTraining.cs) und prüft sie auf einem Abschnitt, den die
   Auswahl nicht gesehen hat.

   Ein Wertpapier oder mehrere: Stehen in Feld 1 zwei bis sechs Papiere, läuft nicht das
   Einzel-Training, sondern das Korb-Training (Services/Boerse/BoersenSpielKorb.cs). Dann kommt zur
   Frage „wann kaufen“ die zweite dazu: wohin das Geld geht, wenn mehrere gleichzeitig kaufen
   wollen – die Umschichtung. Die Felder sind dieselben, nur das Ergebnis sieht anders aus.
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, parseNum, toast, refresh, setView,
   base, cs, nf, dt, S). */
(() => {
  const T = {
    papiere: [{ symbol: 'SOL-USD', name: 'Solana USD' }],
    // Vorgabe seit dem 26.12.2026: 12 Stunden über 1,5 Jahre, dazu Handelsquote „selten“. Gemessen an gut 100
    // Aktien und Körben, siehe KI-LANDKARTE.md („Starteinstellungen“). Vorher Stundentakt.
    jahre: 1.5, charakter: 'auto', takt: '12h',
    laeuft: false, ergebnis: null, korb: null,
  };
  /// Das erste (bei einem Papier: das einzige) der gewählten Wertpapiere.
  const erstes = () => T.papiere[0] || null;
  /// Mehr als eines gewählt – dann läuft das Korb-Training.
  const mehrere = () => T.papiere.length > 1;
  /// So viele Wertpapiere passen in einen Korb (gleicher Wert in BoersenKorbLauf.MaxKorb).
  const MAX_KORB = 6;

  // Der Takt ist die Aktualisierungsrate: so oft wird der Agent gefragt. Takte, die es beim
  // Kursdienst nicht gibt („4 Stunden“, „3 Tage“), setzt der Server aus kleineren Kerzen zusammen
  // (Services/Boerse/BoersenTakt.cs). Noch feinere Zahlen gibt es im Probelauf und beim Antrainieren.
  const TAKTE = [
    ['60m', '1 Stunde', 'Reicht rund 700 Tage zurück; ab 2 Jahren fällt dieser Takt aus der Suche. Hier wird am '
      + 'häufigsten gehandelt, und jeder Handel kostet Gebühr. Im Vergleich schnitt er schlechter ab als 12 Stunden.'],
    ['4h', '4 Stunden', 'Vier Stundenkerzen zu einer zusammengefasst. Reicht rund zwei Jahre zurück. '
      + 'Deutlich weniger Handel als im Stundentakt, aber immer noch viel mehr als im Tagestakt.'],
    ['12h', '12 Stunden', 'Die Vorgabe, zusammen mit 1,5 Jahren: im Vergleich der beste Takt. Zwölf Stundenkerzen zu '
      + 'einer zusammengefasst, reicht rund zwei Jahre zurück. Für einen Korb aus Aktien verschiedener Börsen, zum '
      + 'Beispiel deutsch und amerikanisch, nimm 1 Tag: Dort passen die Handelszeiten sonst nicht zusammen.'],
    ['1d', '1 Tag', 'So lernt der Agent auch im laufenden Spiel. Beliebig weit zurück. Empfohlen.'],
    ['2d', '2 Tage', 'Je zwei Tageskerzen zu einer zusammengefasst: halb so viele Entscheidungen, '
      + 'halb so viele Gebühren. Beliebig weit zurück.'],
    ['1wk', '1 Woche', 'Einmal die Woche. Für lange Zeiträume und sehr ruhige Agenten.'],
  ];
  /* Genau die Einstellungen, die ein einzelner Automatik-Lauf auch schickt – nach außen gegeben
     für die Massenabfertigung (reihe.js). Absichtlich dieselbe Quelle statt einer zweiten Abschrift
     im anderen Modul: Sonst liefe die Reihe irgendwann mit anderen Werten als der Einzellauf, und
     man verglich Zahlen, die nicht vergleichbar sind. Das Wertpapier fehlt hier bewusst – das
     setzt die Reihe je Durchgang selbst. */
  window.trAutomatikEinstellungen = () => ({
    jahre: T.jahre,
    takt: T.takt === 'eigen' ? taktEigen() : T.takt,
    takte: !!$('#trTakteSuchen')?.checked,
    ...geldFelder(), ...handelFelder(),
    ...(kann('grundstockeinzel') && $('#trGrundstock') ? { grundstock: Math.min(90, Math.max(0, parseNum($('#trGrundstock').value) || 0)) } : {}),
    // Diese vier fehlten zuerst, und damit lief die Reihe mit ANDEREN Einstellungen als ein
    // Einzellauf desselben Papiers – genau der Vergleich, für den sie gedacht ist.
    rasterWeite: rasterWert(),
  });

  /* Ein Wertpapier von außen ins Formular setzen – gebraucht von der Rangliste der Reihe. */
  window.trPapierSetzen = (symbol, name) => {
    if (!symbol) return;
    T.papiere = [{ symbol, name: name || symbol }];
    waehlen();
  };

  /* ───────── Der Fortschrittsbalken ─────────
     Die Rechnung ist eine einzige lange Anfrage; der Browser wartet, bis sie durch ist. Damit
     dabei nicht nur ein Spinner kreiselt, fragt der Balken nebenher beim Server nach, wo dessen
     Rechnung steht (Services/Boerse/BoersenFortschritt.cs). Fällt die Abfrage aus, verschwindet
     nur der Balken – die Rechnung selbst merkt davon nichts. */
  let balkenUhr = null;
  const endetGleich = b => { if (b) { b.disabled = true; b.textContent = 'Kommt zum Ende …'; } };
  /// Bricht nichts ab: Der Server hört auf zu suchen und rechnet das Ergebnis mit dem aus, was er hat (BoersenTief.BeendenAsync).
  async function beenden(knopf, lauf) {
    if (knopf) knopf.disabled = true;
    try { await api.post('/api/agent/beenden', lauf ? { lauf } : {}); endetGleich(knopf); return true; }
    catch (e) { if (knopf) knopf.disabled = false; toast('Das ging gerade nicht', e.message, 'err'); return false; }
  }
  function balkenAn(wohin, was) {
    const ziel = $(wohin);
    if (!ziel) return;
    const t0 = Date.now();
    ziel.innerHTML = `<div class="panel">
      <p id="fbWas" class="muted">${esc(was)}</p>
      <div style="height:10px;border-radius:5px;background:var(--rand,#2a2a2a);overflow:hidden">
        <div id="fbBalken" style="height:100%;width:0;border-radius:5px;background:var(--gut,#4caf50);
          transition:width .4s ease"></div></div>
      <p id="fbZeit" class="muted" style="margin:6px 0 0;font-size:.85em"></p>
      ${kann('beenden') ? `<div class="btns links" style="margin-top:10px"><button type="button" class="btn" id="fbEnde" title="Hört auf zu suchen und wertet das Beste aus, was bis jetzt gefunden ist">Zum Ende kommen</button></div>` : ''}</div>`;
    if ($('#fbEnde')) $('#fbEnde').onclick = () => beenden($('#fbEnde'), TIEF ? 'einzel' : '');
    clearInterval(balkenUhr);
    const tick = async () => {
      let st = null;
      try { st = (await api.get('/api/agent/fortschritt' + (TIEF ? '?tief=einzel' : '')))?.stand; } catch { /* egal */ }
      const lief = Math.round((Date.now() - t0) / 1000);
      const zeit = $('#fbZeit');
      if (!zeit) return;
      if (st) {
        const b = $('#fbBalken');
        if (b) b.style.width = `${Math.max(2, st.prozent)}%`;
        const w = $('#fbWas');
        // Den Abschnitt nur davorsetzen, wenn er nicht dasselbe sagt wie der Schritt – sonst stand
        // hier „Kauftraining: Kauftraining“.
        if (w) w.textContent = st.was && st.was !== st.abschnitt
          ? `${st.abschnitt}: ${st.was}` : (st.abschnitt || st.was || '');
        if (st.endet) endetGleich($('#fbEnde'));
        zeit.textContent = `Schritt ${st.schritt} von ${st.gesamt}`
          + ` · ${lief} s gelaufen`
          + (st.restSekunden >= 0 ? ` · noch etwa ${st.restSekunden} s` : '');
      } else {
        // Noch kein Stand gemeldet (oder schon abgeräumt): wenigstens die Zeit zeigen.
        zeit.textContent = `${lief} s gelaufen`;
      }
    };
    // Sofort einmal fragen, nicht erst nach einer Sekunde: Die erste Sekunde war bisher garantiert
    // leer, und genau sie sieht man am Anfang am deutlichsten.
    tick();
    // Nicht öfter: Mit einer Abfrage je Sekunde und Rechnung sperrte der Server die ganze Seite („Zu viele Anfragen“).
    balkenUhr = setInterval(tick, 3000);
  }
  function balkenAus() { clearInterval(balkenUhr); balkenUhr = null; }

  /* ───────── Eigener Takt in Stunden ─────────
     Der Server nimmt Stunden nur ganzzahlig („3h“), weil er sie dann aus Stundenkerzen bündeln
     kann. Halbe Stunden muss er aus Viertelstundenkerzen bauen, und die heißen dort in Minuten
     („90m“). Beides rechnet diese Funktion um, damit der Nutzer schlicht „1,5“ eintippen kann. */
  /* Nach dem Rechnen ans Ergebnis springen. Der Bericht ist lang, und bis eben musste man nach
     einem fertigen Lauf erst an Verlauf, Automatik-Tafel und Erklärblöcken vorbeiscrollen, ehe die
     Zahl kam, auf die man gewartet hat. 'start' statt 'center', damit die Überschrift oben steht. */
  function zumErgebnis() {
    const z = $('#trErgebnis');
    if (z) requestAnimationFrame(() => z.scrollIntoView({ behavior: 'smooth', block: 'start' }));
  }

  /// Startwerte für Stufenzahl und Rasterweite. Beide werden mitgesucht; das hier ist der Anker.
  function stufenWert() {
    const v = parseInt($('#trStufen')?.value, 10);
    return Number.isFinite(v) ? Math.min(8, Math.max(1, v)) : 4;
  }

  /* ───────── Geld: Startguthaben oder eigene Beträge je Stufe ─────────
     Haken an: ein Betrag, das Training sucht Zahl und Größe der Stufen. Haken aus: Jede Stufe hat ihren
     festen Betrag, das Geld ist ihre Summe und wird nicht mehr verteilt (BoersenSpielTraining.EigeneStufen). */
  const STUFEN_IDS = ['A', 'B', 'C', 'D', 'E', 'F', 'G', 'H'].map(x => 'trStufe' + x);
  const eigeneStufen = () => !!$('#trGuthabenAn') && !$('#trGuthabenAn').checked;
  const stufenFrei = () => !!$('#trStufenArt') && $('#trStufenArt').value !== 'fest';
  /// „ausprobieren“ schickt vier als Ausgangspunkt der Suche, „fest“ genau die eingestellte Zahl.
  const stufenFelder = () => !$('#trStufenArt') ? { stufen: stufenWert() }
    : { stufen: stufenFrei() ? 4 : stufenWert(), stufenZahlFest: !stufenFrei() };
  /// Betrag nach Kurs: „auto“ probiert aus, eine Zahl gilt fest (0 = aus). Gegenstück: BoersenStufen.MitKurs.
  const KURSSTUFEN = [['auto', 'ausprobieren – der beste gewinnt (Vorgabe)'], ['0', 'aus – der Kurs spielt keine Rolle'],
    ['10', 'bei niedrigem Kurs etwas mehr'], ['20', 'bei niedrigem Kurs deutlich mehr'], ['40', 'bei niedrigem Kurs viel mehr'],
    ['-10', 'bei hohem Kurs etwas mehr'], ['-20', 'bei hohem Kurs deutlich mehr'], ['-40', 'bei hohem Kurs viel mehr']];
  const kursWahl = () => $('#trKursStufen') ? ($('#trKursStufen').value || 'auto') : '0';
  const kursFelder = () => !$('#trKursStufen') ? {} : { ...(kann('verkaufsuche') ? { verkaufSuchen: true, verkaufAnteil: 100 } : {}), kursStufen: kursWahl() === 'auto' ? 'auto' : +kursWahl() };
  const kursFaktor = (staerke, abstand) => Math.min(2.5, Math.max(0.25, 1 + staerke * abstand / 100));
  const stufenBetraege = () => STUFEN_IDS.slice(0, stufenWert()).map(id => parseNum($('#' + id).value) || 0);
  /// Grundstock: So viel Prozent werden am Anfang gekauft und nie verkauft.
  const grundstockGeht = () => mehrere() ? kann('grundstock') : kann('grundstockeinzel');
  const grundstock = () => !$('#trGrundstock') || !grundstockGeht() ? 0 : Math.min(90, Math.max(0, parseNum($('#trGrundstock').value) || 0));
  function grundstockZeigen(geld) {
    const feld = $('#trGrundstockFeld');
    if (!feld) return;
    feld.style.display = grundstockGeht() ? '' : 'none';
    const g = grundstock(), kern = geld * g / 100;
    $('#trGrundstockHinweis').innerHTML = g > 0
      ? `<b>${money(kern)}</b> werden am ersten Tag ${mehrere() ? 'gleich verteilt ' : ''}gekauft und liegen gelassen. Mit den übrigen <b>${money(geld - kern)}</b>
         handelt der Lerner${eigeneStufen() ? ', deine Stufen werden dafür im selben Verhältnis kleiner' : ''}. 0 schaltet den Grundstock aus, höchstens 90.`
      : 'Aus: Der Lerner handelt mit dem ganzen Geld.';
  }
  function geldFelder() {
    if (!eigeneStufen()) return { start: parseNum($('#trStart').value), einsatz: parseNum($('#trStart').value), ...stufenFelder(), ...kursFelder() };
    const b = stufenBetraege(), summe = Math.round(b.reduce((a, x) => a + x, 0) * 100) / 100;
    return { start: summe, einsatz: summe, stufen: b.length, stufenBetraege: b, ...kursFelder() };
  }
  function geldZeigen() {
    if (!$('#trGuthabenAn')) return;
    const eigen = eigeneStufen(), n = stufenWert();
    $('#trGuthabenFeld').style.display = eigen ? 'none' : '';
    $('#trStufenFeld').style.display = eigen ? '' : 'none';
    STUFEN_IDS.forEach((id, i) => { $('#' + id).closest('.field').style.display = i < n ? '' : 'none'; });
    $$('#trStufenFeld [data-weg]').forEach(x => { x.style.display = n > 1 ? '' : 'none'; });
    $('#trStufeDazu').style.display = n < 8 ? '' : 'none';
    $('#trStufenZahlFeld').style.display = eigen ? 'none' : '';
    if ($('#trKursHinweis')) {
      const w = kursWahl(), basis = eigen ? stufenBetraege()[0] : 1000;
      $('#trKursHinweis').innerHTML = w === 'auto'
        ? (eigen ? 'Bei eigenen Beträgen bleibt das <b>aus</b>, damit deine Zahlen gelten. Wähle hier eine Stärke, wenn sie sich nach dem Kurs richten sollen.'
          : `Probiert ${TIEF ? 12 : 6} Stärken mit jeder Stufenzahl und jeder Verteilung und dazu „aus“.`)
        : w === '0' ? 'Der Betrag hängt nur von der Stufe ab.'
        : `Gemessen am Durchschnitt der letzten 20 Takte. Beispiel: Aus ${money(basis)} werden 5 % darunter ${money(basis * kursFaktor(+w, 5))} und 5 % darüber ${money(basis * kursFaktor(+w, -5))}. Alle Stufen zusammen kosten nie mehr als vorgesehen.`;
    }
    $('#trStufenSumme').textContent = `Zusammen ${money(geldFelder().start)}` + (mehrere() ? ', beim Korb gleichmäßig auf die Wertpapiere verteilt' : '');
    grundstockZeigen(geldFelder().start || 0);
    $('#trStufenHinweis').innerHTML = eigen ? 'So viele Stufen haben oben einen eigenen Betrag. <b>Fest</b>: Das Training ändert weder Zahl noch Beträge.'
      : !$('#trStufenArt') ? STUFEN_HINWEIS
      : stufenFrei() ? 'Eine Stufe heißt: alles auf einmal kaufen. Mehr Stufen heißen: nach und nach. Das Training probiert <b>jede Zahl von 1 bis 8</b> mit jeder Verteilung und mehreren Notbremsen. Im Ergebnis steht, wie jede abschnitt.'
      : 'Es wird <b>nur diese Zahl</b> gerechnet. Wie sich das Geld auf die Stufen verteilt, sucht das Training weiter.';
    if ($('#trStufenArt')) {
      $('#trStufenArt').style.display = eigen ? 'none' : '';
      $('#trStufen').style.display = !eigen && stufenFrei() ? 'none' : '';
    }
  }
  const STUFEN_HINWEIS = `Auf so viele Stufen wird der Einsatz verteilt – er kauft
              gestaffelt nach. Eine Stufe heißt: alles auf einmal, und die Gebühr fällt genau
              einmal an. <b>Startwert, kein Festwert</b>: Die Suche probiert 1 bis 8 durch, und
              bei Gleichstand gewinnt deine Zahl.`;
  /// Stellt das Formular auf das um, womit eine Vorlage, ein Fonds oder ein früherer Lauf gerechnet hat.
  function geldSetzen(start, profil) {
    if (start > 0) $('#trStart').value = inNum(start);
    if (!$('#trGuthabenAn')) return;
    const [grund, kurs] = String(profil || '').split('~kurs').map(x => x.split('~')[0]);
    const b = grund.startsWith('eigen:') ? grund.slice(6).split(';').map(Number).filter(x => x > 0).slice(0, 8) : [];
    $('#trGuthabenAn').checked = !b.length;
    if (b.length) { $('#trStufen').value = String(b.length); b.forEach((x, i) => { $('#' + STUFEN_IDS[i]).value = inNum(x); }); if ($('#trKursStufen')) kursSetzen(kurs || 0); }
    geldZeigen();
  }

  /// Eine Stärke aus einem Ergebnis ins Feld; das Tiefentraining findet auch Werte, die nicht in der Liste stehen.
  function kursSetzen(w) {
    const feld = $('#trKursStufen');
    if (!feld) return;
    if (![...feld.options].some(o => o.value === String(w))) feld.add(new Option(`Stärke ${w}`, String(w)));
    feld.value = String(w);
  }

  function stufeDazu() {
    const n = stufenWert();
    if (n >= 8) return;
    $('#' + STUFEN_IDS[n]).value = $('#' + STUFEN_IDS[n - 1]).value;
    $('#trStufen').value = String(n + 1);
    geldZeigen(); standSichern();
  }
  function stufeWeg(i) {
    const n = stufenWert();
    if (n <= 1) return;
    for (let k = i; k < n - 1; k++) $('#' + STUFEN_IDS[k]).value = $('#' + STUFEN_IDS[k + 1]).value;
    $('#trStufen').value = String(n - 1);
    geldZeigen(); standSichern();
  }
  /// Vom Startguthaben zu eigenen Stufen: mit gleichen Teilen davon anfangen, statt mit fremden Zahlen.
  function eigeneBeginnen() {
    const n = stufenWert(), ganz = parseNum($('#trStart').value) || 10000;
    STUFEN_IDS.forEach(id => { $('#' + id).value = inNum(Math.floor(ganz / n * 100) / 100); });
    $('#trGuthabenAn').checked = false;
    geldZeigen(); standSichern();
  }

  function rasterWert() {
    const v = parseFloat(($('#trRaster')?.value || '1').replace(',', '.'));
    return Number.isFinite(v) && v > 0 ? Math.min(4, Math.max(0.2, v)) : 1;
  }

  /* Takte wie „4d“ oder „7h“ stehen nicht in der festen Liste, kommen aber mit übernommenen Fonds
     herein. Der Server rechnet sie; hier bekommen sie einen eigenen Knopf (siehe waehlen). */
  const taktBekannt = t => TAKTE.some(x => x[0] === t);
  const taktGueltig = t => taktBekannt(t) || t === '1mo' || /^\d{1,4}([.,]\d{1,3})?(m|h|d)$/.test(t || '');
  const taktName = t => t === '1mo' ? '1 Monat'
    : t.replace(/m$/, ' Minuten').replace(/h$/, ' Stunden').replace(/d$/, ' Tage');
  function taktEigen() {
    const roh = ($('#trTaktEigen')?.value || '').replace(',', '.').trim();
    const h = parseFloat(roh);
    if (!(h > 0)) return '1d';
    // Auf die nächste halbe Stunde, denn nur die lässt sich aus den Kerzen sauber bauen.
    const halbe = Math.max(0.5, Math.min(18.5, Math.round(h * 2) / 2));
    return Number.isInteger(halbe) ? `${halbe}h` : `${Math.round(halbe * 60)}m`;
  }
  function taktWort(k) {
    if (k === '1d') return '1 Tag';
    const h = k.endsWith('h') ? parseFloat(k) : parseFloat(k) / 60;
    const reichweite = Number.isInteger(h)
      ? 'aus Stundenkerzen, reicht rund zwei Jahre zurück'
      : 'aus Viertelstundenkerzen, reicht nur 55 Tage zurück';
    return `${nf(0, 1).format(h)} Stunden (${reichweite})`;
  }

  /// Nur aus dem Tagestakt lässt sich die Einstellung in einen echten Agenten übernehmen.
  const TAKT_UEBERNEHMBAR = '1d';

  const CHARAKTER = [
    ['auto', 'Selbst suchen', 'Lässt alle Gedächtnisse antreten, vom kurzen bis zum langen, und nimmt das beste. Empfohlen.'],
    ['vorsichtig', 'Vorsichtig', 'Langes Gedächtnis, handelt seltener – im Test die kleinsten Einbrüche.'],
    ['ausgewogen', 'Ausgewogen', 'Mittleres Gedächtnis – im Test der beste mittlere Ertrag.'],
    ['mutig', 'Mutig', 'Kurzes Gedächtnis, reagiert schnell – große Ausschläge nach oben wie unten.'],
  ];
  // Kauffreude: ein Daumen auf der Waagschale von „kaufen“. Gegenstück: BoersenQAgent.Beste.
  // Die Liste muss das Suchgitter abdecken (0, 8, 15, 22, 30, 40, 50 – siehe KaufFreuden in
  // BoersenSpielKorb.cs). Fehlte ein gefundener Wert hier, ließe er sich nicht ins Formular
  // zurückschreiben und verschwände lautlos.
  const KAUFFREUDE = [
    [0, 'aus – er kauft nur, wenn er es selbst für richtig hält'],
    [8, 'kaum – nur, wenn „kaufen“ ganz dicht hinter „halten“ liegt'],
    [15, 'ein wenig – auch, wenn „kaufen“ knapp hinter „halten“ liegt'],
    [22, 'etwas mehr – auch bei gut einem Fünftel Rückstand'],
    [30, 'mittel – auch, wenn es ein knappes Drittel zurückliegt'],
    [40, 'deutlich – auch bei zwei Fünfteln Rückstand'],
    [50, 'hoch – auch, wenn „kaufen“ nur halb so gut aussieht'],
    [100, 'immer dabei – kaufen, solange er nicht verkaufen will'],
  ];
  /* Handelsquote: Käufe plus Verkäufe je 100 Takte, [von, bis], 0 bei „bis“ = nach oben offen. */
  const QUOTEN = [['egal', 'egal – es zählt nur das Ergebnis', 0, 0], ['selten', 'selten – höchstens 5 je 100 Takte (Vorgabe)', 0, 5],
    ['mittel', 'mittel – 5 bis 15 je 100 Takte', 5, 15], ['oft', 'oft – 15 bis 30 je 100 Takte', 15, 30],
    ['sehroft', 'sehr oft – mindestens 30 je 100 Takte', 30, 0], ['eigen', 'eigene Spanne', 0, 0]];
  /* 1,5 Jahre ist am 25.12.2026 dazugekommen, und zwar aus einem handfesten Grund: Der
     Stundentakt reicht beim Kursdienst nur 700 Tage zurück. Zwei Jahre sind 730 – damit fällt
     er aus der Takt-Suche heraus (BoersenSpielAutomatik prüft jahre * 365 + 30 <= MaxTageZurueck),
     und übrig bleiben Tages- bis Wochenkerzen. Genau dort reicht der Stoff aber nicht: Zwei Jahre
     im Tagestakt sind rund 500 Börsentage für eine Q-Tabelle mit 180 Fächern.
     1,5 Jahre braucht 578 Tage, passt also, und gibt im Stundentakt rund 3000 Takte. */
  const JAHRE = [[0.5, 'Letztes halbes Jahr'], [1, 'Letztes Jahr'], [1.5, 'Letzte 1,5 Jahre'],
    [2, 'Letzte 2 Jahre'], [3, 'Letzte 3 Jahre'], [5, 'Letzte 5 Jahre']];

  /// Wie viele Werte je Stellschraube antreten: links Kauftraining, rechts Tiefentraining (BoersenTief.Wahl im Server)
  const MEHR = [['Kursbilder', 45, 200], ['Feste Gedächtnisse (Lernfenster × Durchgänge)', 12, 24], ['Weitblick', 'bis 2', 'bis 4'],
    ['Abstände der Notbremse', 'bis 7', 'bis 14'], ['Verkaufsanteil', 5, 9], ['Rasterweite (beim Korb 7 und 9)', 13, 17], ['Beste Notbremsen, die ins große Raster kommen', 9, 18],
    ['Gewinnmitnahme', 18, 50], ['Kauffreude', 60, 400], ['Kaufsätze', 10, 25], ['Mindesthaltedauer', 'bis 13', 'bis 22'], ['Pause', 3, 6], ['Stufenzahl', 8, 8], ['Notbremsen je Stufenzahl und Verteilung', 3, 7], ['Betrag nach Kurs (Stärken)', 7, 13], ['Nachschärfen: Ausgangspunkte', 10, 10], ['Nachschärfen: Runden, sobald das Halten geschlagen ist', 'wie eingestellt', 'wie eingestellt']];

  /// Wie lange nachgeschärft wird, in Runden: Nur so ergibt derselbe Seed immer dasselbe.
  const RUNDEN = [[40, 'Kurz – 40 Runden'], [800, 'Mittel – 800 Runden'], [3000, 'Lang – 3.000 Runden'], [6000, 'Sehr lang – 6.000 Runden']].filter(x => TIEF || x[0] <= 3000);   // Das Kauftraining rechnet im Programm der Website, dort fehlt der Speicher
  const RUNDEN_VOR = TIEF ? 3000 : 40;

  const p1 = x => nf(1, 1).format(x);
  // Zwei Nachkommastellen – für die Rastergrenzen, die bei feinen Takten unter 1 Prozent liegen.
  const p2 = x => nf(2, 2).format(x || 0);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');

  function aufbauen() {
    const ziel = $('#v-training');
    if (!ziel || ziel.dataset.fertig) return;
    ziel.dataset.fertig = '1';
    ziel.innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>${TRAINING}</h2>
        <span class="muted">Der einfache Weg zu einem <b>Q-Lerner</b> – fünf Felder, den Rest sucht das Programm</span></div>
      ${TIEF ? `<p class="muted" style="margin:0 0 14px"><b>Dieselbe Rechnung wie im Kauftraining, nur gründlicher:</b>
        Der Lerner unterscheidet <b>200 statt 45 Kursbilder</b>, und jede Stellschraube wird mit mehr Werten
        durchprobiert – Pause, Sturmwarnung, Haltedauer und Kauffreude dazu in jeder Kombination. Gerechnet wird auf
        der zweiten CPU, auch gleichzeitig mit dem Kauftraining.</p>
        <details class="lernbox" style="margin:0 0 14px"><summary>Was wird mehr ausprobiert?</summary>
          <div class="table-wrap"><table class="tbl">
            <tr><th>Stellschraube</th><th class="r">Kauftraining</th><th class="r">Tiefentraining</th></tr>
            ${MEHR.map(([a, b, c]) => `<tr><td>${a}</td><td class="r">${b}</td><td class="r">${c}</td></tr>`).join('')}</table></div>
          <small class="hint">Die 200 Kursbilder: 5 Stufen, was der Kurs zuletzt tat × 4, wie unruhig er ist × 5, wo er
            zwischen Tief und Hoch steht × 2, ob er über oder unter seinem langen Durchschnitt liegt.
            <b>Mehr Bilder heißt auch weniger Beispiele je Bild</b>, und mehr Versuche heißt mehr Zufallstreffer. Es
            zählt deshalb wie immer nur der Prüfteil.</small></details>` : ''}
      <p class="muted" style="margin:0 0 14px">Du gibst Wertpapier, Geld und eine Verlustgrenze an. Das Programm
        <b>misst zuerst den Kursverlauf dieses Papiers aus</b> und leitet daraus eigene Einstellungen ab; die treten
        gegen feste an. Alle laufen auf alten Kursen, die beste gewinnt – und wird danach auf einem
        <b>Abschnitt geprüft, den die Auswahl nicht gesehen hat</b>. Nur diese zweite Zahl ist ehrlich: Die erste sagt
        nur, wie gut sich eine Einstellung die Vergangenheit merken konnte.</p>
      ${kann('korbtraining') ? `<p class="muted" style="margin:0 0 14px"><b>Mehrere Wertpapiere auf einmal:</b>
        Trag in Feld 1 einfach zwei bis ${MAX_KORB} Papiere ein. Dann bekommt jedes seinen eigenen Lerner, und
        zusätzlich wird die <b>Umschichtung</b> gesucht – die Regel dafür, wohin das Geld geht, wenn mehrere
        gleichzeitig kaufen wollen, und ob Geld aus einem Verkauf bei diesem Papier liegen bleibt oder einem
        anderen zugutekommt. Alles wird über denselben Zeitraum zusammengezählt.</p>` : ''}

      <form id="trForm" autocomplete="off" onsubmit="return false">
        ${window.vorlagen?.moeglich() ? window.vorlagen.zeile('tr') : ''}
        <label class="field"><span>1. Wertpapier – oder mehrere für einen Korb</span>
          <div class="search-box">
            <input id="trSuche" type="search" placeholder="Wertpapier oder eigener Fonds – Name, Kürzel, ISIN oder Fondsnummer" autocomplete="off">
            <div class="search-results" id="trTreffer"></div>
          </div>
          <small class="hint" id="trFondsTipp" style="display:none">Du kannst hier auch einen deiner
            <b>eigenen Fonds</b> suchen – nach Name, Fondsnummer oder einem seiner Wertpapiere. Ein Klick
            trägt alle seine Wertpapiere ein und übernimmt Takt und Zeitraum. Damit rechnest du denselben
            Korb noch einmal durch, zum Beispiel mit der Automatik. Der Fonds selbst bleibt unberührt.</small>
          <div class="korb-liste" id="trListe"></div>
          <small class="hint" id="trGewaehlt"></small></label>

        <label class="field"><span>2. Welcher Zeitraum soll durchgespielt werden?</span>
          <div class="chips links" id="trJahre">${JAHRE.map(([j, n]) =>
            `<button type="button" class="chip" data-j="${j}">${esc(n)}</button>`).join('')}</div>
          <small class="hint" id="trJahreInfo"></small></label>

        <label class="field"><span>3. Wie oft soll er gefragt werden? (Takt)</span>
          <div class="chips links" id="trTakt">${TAKTE.map(([w, n]) =>
            `<button type="button" class="chip" data-t="${w}">${esc(n)}</button>`).join('')}
            <button type="button" class="chip" data-t="eigen">eigene Zahl</button></div>
          <div id="trTaktEigenZeile" style="display:none;margin:6px 0 0">
            <label class="field"><span>Takt in Stunden (Komma erlaubt)</span>
              <input id="trTaktEigen" type="text" inputmode="decimal" value="1,5" style="max-width:10em">
              <small class="muted">Halbe Stunden ab 0,5 – also 0,5 · 1 · 1,5 · 2 … bis 18,5.
                <b>Ganze Stunden reichen rund zwei Jahre zurück, halbe nur 55 Tage</b>: Ganze werden
                aus Stundenkerzen gebündelt, halbe aus Viertelstundenkerzen, und von denen hebt der
                Kursdienst weniger auf. Über 2,5 Stunden ergeben halbe Schritte deshalb zu wenige
                Takte zum Lernen.</small></label>
          </div>
          <small class="hint" id="trTaktInfo"></small></label>

        ${kann('eigenestufen') ? `<label class="zeile" style="margin:0 0 6px"><input type="checkbox" id="trGuthabenAn" checked>
          <span><b>4. Mit Startguthaben rechnen</b> – ausschalten, um jede Stufe selbst festzulegen</span></label>` : ''}
        <div id="trGuthabenFeld"><div class="row2">
          <label class="field"><span>${kann('eigenestufen') ? '' : '4. '}Startguthaben</span>
            <div class="input-row"><input id="trStart" type="text" inputmode="decimal" value="10000">
              <span class="unit">${esc(cs(base()))}</span></div></label></div>
        <small class="hint" style="display:block;margin:-6px 0 8px">Das ganze Startguthaben wird eingesetzt. Wie es sich
          auf die Stufen verteilt, sucht das Training.</small>
        ${kann('eigenestufen') ? '<button type="button" class="btn small ghost" id="trEigeneStufen" style="margin:0 0 10px">＋ Eigene Stufen festlegen</button>' : ''}</div>
        ${kann('eigenestufen') ? `<div id="trStufenFeld" style="display:none">
          <div style="display:grid;grid-template-columns:repeat(auto-fill,minmax(130px,1fr));gap:0 10px">
            ${STUFEN_IDS.map((id, i) => `<div class="field"><span>Stufe ${i + 1}
              <button type="button" class="btn small ghost" data-weg="${i}" title="Stufe ${i + 1} entfernen" aria-label="Stufe ${i + 1} entfernen" style="padding:0 7px">×</button></span>
              <div class="input-row"><input id="${id}" type="text" inputmode="decimal" value="2500" aria-label="Betrag Stufe ${i + 1}">
                <span class="unit">${esc(cs(base()))}</span></div></div>`).join('')}</div>
          <button type="button" class="btn small" id="trStufeDazu" style="margin:0 0 10px">＋ Stufe hinzufügen</button>
          <small class="hint" style="display:block;margin:-6px 0 8px"><b id="trStufenSumme"></b>. Mehr als das wird nie
            eingesetzt. Nach einem Verlust kauft er mit dem, was davon übrig ist. Bis zu 8 Stufen sind möglich.</small></div>` : ''}
        ${kann('grundstock') ? `<label class="field" id="trGrundstockFeld"><span>Grundstock halten</span>
          <div class="input-row"><input id="trGrundstock" type="text" inputmode="decimal" value="50"><span class="unit">% des Geldes</span></div>
          <small class="muted" id="trGrundstockHinweis"></small></label>` : ''}
        <div class="row2">
          <label class="field" id="trStufenZahlFeld"><span>Stufenzahl</span>
            ${kann('stufenwahl') ? `<select id="trStufenArt"><option value="auto">ausprobieren – 1 bis 8 Stufen (Vorgabe)</option>
              <option value="fest">feste Zahl</option></select>` : ''}
            <input id="trStufen" type="number" min="1" max="8" step="1" value="4">
            <small class="muted" id="trStufenHinweis">${STUFEN_HINWEIS}</small></label>
          ${kann('kursstufen') ? `<label class="field"><span>Kaufbetrag nach aktuellem Kurs</span>
            <select id="trKursStufen">${KURSSTUFEN.map(([w, n]) => `<option value="${w}">${esc(n)}</option>`).join('')}</select>
            <small class="muted" id="trKursHinweis"></small></label>` : ''}
        </div>

        <div class="row2">
          <label class="field"><span>5. Verlustgrenze (Notbremse)</span>
            <div class="input-row"><input id="trVerlust" type="text" inputmode="decimal" value="15">
              <span class="unit">%</span></div>
            <small class="hint">Fällt der Kurs so weit unter seinen Einstand, wird verkauft – egal was der Lerner meint.</small>
            ${kann('bremsesofort') ? `<span class="as-ki"><input type="checkbox" id="trBremseSofort"> <span><b>Verlustgrenze sofort auslösen</b><br>
              <small class="muted">Verkauft mitten im Takt, sobald der Tiefstkurs die Grenze berührt, statt erst zum Schlusskurs. In der Messung war das im Schnitt nicht besser. Gilt nur bei einem einzelnen Wertpapier.</small></span></span>` : ''}</label>
          ${kann('verkaufsuche') ? `<div class="field"><span>6. Wie viel beim Verkaufen</span>
            <div class="probe-kopf" style="margin:0"><b>Wird ausprobiert.</b> Das Training testet ${TIEF ? 18 : 10} Anteile von ${TIEF ? 10 : 15} bis 100 % des Bestands,
              dazu jeweils, ob der Anteil vom aktuellen Kurs abhängen soll. Das beste Ergebnis gewinnt.</div>
            <input id="trVerkaufAnteil" type="hidden" value="100"></div>` : `<label class="field"><span>6. Beim Verkaufen höchstens</span>
            <div class="input-row"><input id="trVerkaufAnteil" type="text" inputmode="decimal" value="100">
              <span class="unit">% des Bestands</span></div>
            <small class="hint">100 heißt: ganz raus. 99 heißt: Es bleibt immer ein Rest liegen – die Runde gilt
              trotzdem als beendet, er darf also wieder von vorn kaufen.</small></label>`}
        </div>

        <div class="row2">
          ${kann('pause') ? `<label class="field"><span>7. Pause nach dem Ausstieg</span>
            <div class="input-row">
              <select id="trPauseArt" style="flex:1">
                <option value="0">aus – er darf sofort wieder kaufen</option>
                <option value="-1" selected>aus den Kursen berechnen</option>
                <option value="n">eigene Zahl</option>
              </select>
              <input id="trPause" type="text" inputmode="numeric" value="10" style="max-width:5.5rem;display:none">
              <span class="unit" id="trPauseEinheit" style="display:none">Takte</span></div>
            <small class="hint">Ist er ganz ausgestiegen, wartet er so viele Takte, bevor er dasselbe Papier
              wieder kauft. Gegen das Zurückspringen in einen noch fallenden Kurs. „Berechnen“ misst, wie lange
              dieses Papier nach einem Rückschlag gewöhnlich weiter fällt.</small></label>` : ''}
          <label class="field"><span>${kann('pause') ? '8.' : '7.'} Charakter</span>
            <select id="trCharakter">${CHARAKTER.map(([w, n]) => `<option value="${w}">${esc(n)}</option>`).join('')}</select>
            <small class="hint" id="trCharakterInfo"></small></label>
        </div>

        <div class="row2">
          <label class="field"><span>${kann('pause') ? '9.' : '8.'} Kauffreude</span>
            <select id="trKaufFreude">${kann('handelsquote') ? `<option value="auto">ausprobieren – ${TIEF ? 20 : 12} Werte von 0 bis 100, der beste gewinnt (Vorgabe)</option>` : ''}${
              KAUFFREUDE.map(([w, n]) => `<option value="${kann('handelsquote') ? 'f' : ''}${w}">${kann('handelsquote') ? `fest ${w}: ` : ''}${esc(n)}</option>`).join('')}</select>
            <small class="hint">Gegen den Fall „hier wurde gar nicht gehandelt“. Der Lerner rechnet die
              Gebühr mit; in feinen Takten oder bei kleinen Stufen kostet ein Hin und Zurück mehr, als der
              Kurs in mehreren Takten zurücklegt – dann ist Nichtstun für ihn das einzig Richtige, und du
              siehst einen Abschnitt ohne einen einzigen Handel. Hier legst du den Daumen auf die
              Waagschale: Wie knapp darf „kaufen“ hinter dem Sieger liegen, damit trotzdem gekauft wird?
              Gemessen in Anteilen der Spanne dieser Lage, also unabhängig von Papier und Takt.
              <b>Verkaufen behält immer Vorrang.</b></small></label>
          ${kann('handelsquote') ? `<label class="field"><span>Handelsquote: Wie oft soll er handeln?</span>
            <select id="trQuote">${QUOTEN.map(([w, n]) => `<option value="${w}"${w === 'selten' ? ' selected' : ''}>${esc(n)}</option>`).join('')}</select>
            <div class="input-row" id="trQuoteEigen" style="display:none;margin-top:6px">
              <input id="trQuoteVon" type="text" inputmode="decimal" value="5"><span class="unit">bis</span>
              <input id="trQuoteBis" type="text" inputmode="decimal" value="15"><span class="unit">je 100 Takte</span></div>
            <small class="hint">Gezählt werden Käufe und Verkäufe zusammen. Es gewinnt die beste Einstellung, die im Lernteil in
              dieser Spanne liegt. Gibt es keine, gilt die nächstliegende, und das steht dann im Ergebnis. Im Prüfteil kann die
              Quote abweichen. <b>Öfter handeln kostet mehr Gebühren.</b></small></label>` : ''}
          <label class="field"><span>Was das nicht ist</span>
            <div class="probe-kopf" style="margin:0">Keine bessere Einsicht, sondern eine
              <b>Übersteuerung</b>. Jeder Handel kostet weiter Gebühr, und die zahlt der Ertrag. Wollte der
              Lerner bei „aus“ nicht handeln, hatte er dafür meistens recht – vergleich das Ergebnis also
              immer mit dem bei „aus“. Der Verlauf unten hält beide nebeneinander fest.</div></label>
        </div>

        <div class="row2">
          <label class="field"><span>Rasterweite</span>
            <input id="trRaster" type="number" min="0.2" max="4" step="0.05" value="1">
            <small class="muted">Wie fein der Lerner den Markt einteilt. 1 heißt: die Grenzen
              liegen dort, wo dieses Papier sie selbst hinlegt. Kleiner heißt feiner, größer
              gröber. Auch das ein Startwert – gesucht wird um ihn herum.</small></label>
          ${kann('wissen') ? `<label class="field"><span>Gemeinsames Wissen</span>
            <select id="trWissen"><option value="nein" selected>aus, lernt nur aus dieser Aktie</option><option value="ja">an, lernt auch aus vielen anderen</option></select>
            <small class="muted">Mischt dazu, was der Lerner aus 240 anderen Aktien weiß. In der letzten Messung an 40 Aktien brachte das keinen
              Vorteil (−1,7 ± 1,6 Punkte). Zum Ausprobieren, gilt ab 4 Stunden je Takt.</small></label>` : ''}
        </div>
        ${kann('runden') ? `<label class="field"><span>Wie lange soll gerechnet werden?</span>
          <select id="trRunden">${RUNDEN.map(([z, t]) => `<option value="${z}"${z === RUNDEN_VOR ? ' selected' : ''}>${t}${z === RUNDEN_VOR ? ' (Vorgabe)' : ''}</option>`).join('')}</select>
          <small class="muted">So viele Runden sucht das Training weiter, sobald es das Halten im Lernteil geschlagen hat. Steht hinter
            dem Seed eine Rundenzahl, gilt die.</small></label>` : ''}
        ${kann('seeds') ? `<div class="row2" style="margin-top:8px">
          <label class="field"><span>Seed</span>
            <div class="input-row"><input id="trSeed" type="text" maxlength="16" placeholder="leer = jedes Mal ein neuer">
              <button type="button" class="btn ghost small" id="trSeedLeer">Leeren</button></div>
            <small class="muted">Der Seed legt fest, wo das Training zusätzlich sucht. Es gibt acht Gebiete. Trägst du den
              vollen Seed eines Ergebnisses ein, zum Beispiel <b>4711-35</b>, kommt bei gleichen Einstellungen und Kursen dasselbe heraus.
              Die Zahl hinter dem Strich sind die Runden des Nachschärfens.</small></label>
          <label class="field"><span>Seeds je Klick in die Warteschlange</span>
            <input id="trSeedZahl" type="number" min="1" max="24" step="1" value="1" style="max-width:6em">
            <small class="muted">Bei 8 kommt jedes Gebiet einmal dran.</small></label>
        </div>` : ''}
        ${kann('automatik') ? `<label class="zeile" id="trTakteZeile" style="margin:6px 0 0">
          <!-- Von Haus aus an (25.12.2026): Der Takt war an jedem bisher gerechneten Papier die
               wirksamste einzelne Stellschraube - zwischen bestem und schlechtestem Takt lagen im
               gemeldeten Lauf 25 Prozentpunkte, mehr als jede andere Schraube ausmacht. Wer ihn
               nicht mitsucht, raet ihn. Dafuer dauert es etwa dreimal so lange; abschalten laesst
               es sich hier weiterhin. -->
          <input type="checkbox" id="trTakteSuchen" checked>
          <span>Takt mitsuchen</span></label>
        <small class="hint" style="margin:0 0 8px"><b>Probiert jede halbe Stunde von 0,5 bis 18,5
          durch</b>, dazu die Tagesstufen bis zum Monat – 47 Takte. Welche davon antreten,
          entscheidet dein Zeitraum: Was der Kursdienst nicht über die ganze Strecke hergibt,
          fällt heraus und steht hinterher unter „ausgelassen“. Bei einem Jahreslauf bleiben die
          ganzen Stunden und die Tagesstufen, bei einem Monatslauf fast alle.
          <b>Das dauert entsprechend lange.</b></small>
        <small class="hint" id="trTakteInfo" style="margin:0 0 8px"></small>` : ''}
        <div class="btns">
          ${kann('kursanalyse') ? '<button class="btn ghost" id="trAnalyse">Erst die Kurse ansehen</button>' : ''}
          ${kann('automatik') ? '<button class="btn ghost" id="trAuto">Automatik: alles durchprobieren</button>' : ''}
          <button class="btn big" id="trStart2">Training starten</button>
          ${window.autoPruefen.feld(TIEF ? 'tief' : 'kauf')}
        </div>
        <div class="btns">
          <button type="button" class="btn ghost small" id="trReihen">+ Training in die Warteschlange</button>
          ${kann('automatik') ? '<button type="button" class="btn ghost small" id="trReihenAuto">+ Automatik in die Warteschlange</button>' : ''}
        </div>
        <small class="hint">In der Warteschlange laufen mehrere Rechnungen nacheinander, auch dieselbe Aktie mit anderen
          Werten.</small>
        <div class="row2" style="margin-top:8px">
          <label class="field"><span>Zufällige Aktien: wie viele?</span>
            <input id="trZufallZahl" type="number" min="1" max="50" step="1" value="5"></label>
          <label class="field"><span>Aus welcher Liste?</span>
            <select id="trZufallListe"><option value="dax">DAX 40</option></select></label>
        </div>
        <div class="btns"><button type="button" class="btn ghost small" id="trZufall">🎲 Zufällige Aktien in die Warteschlange</button>${window.eigeneIndizes.knopf()}</div>
        <small class="hint">Jede gezogene Aktie bekommt ein eigenes Training mit den Einstellungen von oben. Deine Auswahl in Feld 1
          bleibt, wie sie ist.</small>
        ${kann('automatik') ? `<small class="hint"><b>Automatik</b> probiert die Stellschrauben einmal
          durch – Notbremse, Verkaufsanteil, Pause, Kauffreude und <b>Stufenzahl</b> in allen
          Kombinationen – und rechnet
          dann mit der besten ein gewöhnliches Training. Beim <b>Korb</b> treten in jeder dieser Einstellungen
          zusätzlich die vier Umschichtungen gegeneinander an; das Raster läuft dort mit zwei Gedächtnissen je
          Papier statt mit allen, sonst dauerte es ein Vielfaches. Den <b>Takt</b> sucht sie auf Wunsch mit –
          siehe den Schalter „Takt mitsuchen“ über den Knöpfen. <b>Nicht</b> gesucht werden Zeitraum,
          Startguthaben und Einsatz: Die müssen von dir kommen, denn beim Suchen käme immer dasselbe
          heraus – der Zeitraum, in dem der Kurs am besten lief, und der volle Einsatz. Das wäre kein
          Ergebnis, sondern ein Blick in den Rückspiegel. Dauert länger als ein einzelnes Training.</small>`
          : ''}
        ${kann('kursanalyse') ? `<small class="hint">„Erst die Kurse ansehen“ misst, wie dieses Papier sich
          bewegt, und schlägt daraus Startwerte vor – vor allem die Verlustgrenze. Das Training rechnet diese
          Analyse ohnehin mit; vorher gefragt, kannst du die Werte aber noch ändern.</small>` : ''}
      </form>
    </div>
    <div id="trAnalyseErgebnis"></div>
    <div id="trErgebnis"></div>
    <!-- Massenabfertigung über einen ganzen Index (reihe.js) -->
    <div id="trReihe"></div>
    <!-- Der Verlauf wandert unter den Lernteil, sobald ein Ergebnis dasteht (verlaufEinordnen). Ganz unten die Warteschlange. -->
    <div id="trVerlauf"></div>
    <div id="trSchlange"></div>`;

    if (window.risikoEinbauen && !TIEF) window.risikoEinbauen();   // Umschalter „Bestand nach Risiko“ (risiko.js)
    // Erst den letzten Stand zurückholen, dann zeichnen – sonst zeichnete waehlen() die
    // Vorgabe-Papiere und würde gleich darauf überschrieben.
    standLaden();
    waehlen();
    verlaufZeichnen();
    // Die Massenabfertigung baut sich selbst auf und holt dabei den Stand einer eventuell noch
    // laufenden Reihe – die läuft auf dem Server weiter, auch über ein Neuladen hinweg.
    if (typeof window.reiheAufbauen === 'function' && !TIEF) window.reiheAufbauen();
    // Jede Änderung im Formular wird gemerkt. Ein eigener Lauscher auf dem ganzen Kasten statt
    // einer Zeile je Feld: So fallen später hinzukommende Felder von selbst mit hinein.
    const kasten = $('#trForm') || ziel;
    // Beim Tippen im Suchfeld nicht bei jedem Buchstaben schreiben – dort wird ohnehin nichts
    // gemerkt, und ein Schreibzugriff je Tastendruck ist unnötig.
    const merken = e => { if (e.target && e.target.id !== 'trSuche') standSichern(); };
    kasten.addEventListener('change', merken);
    kasten.addEventListener('input', merken);
    let timer;
    $('#trSuche').oninput = e => {
      clearTimeout(timer);
      const q = e.target.value.trim();
      if (!q) { $('#trTreffer').innerHTML = ''; return; }
      // Die eigenen Fonds sofort, ohne auf den Kursdienst zu warten: Sie stecken schon im
      // geladenen Spielstand. Sie stehen oben, weil es die eigenen Sachen sind.
      const eigene = (window.fondsTreffer ? window.fondsTreffer(q) : []).map(f => {
        const papiere = f.papiere || [];
        return `<div class="sr" data-fonds="${esc(f.id)}"><div>
          <div class="n">${esc(f.name)}</div>
          <div class="muted">${papiere.length === 1 ? esc(papiere[0].name || papiere[0].symbol)
            : papiere.length + ' Wertpapiere'} · Takt ${esc(f.taktName || f.takt)}</div></div>
          <div class="m">Eigener Fonds<br>alle übernehmen</div></div>`;
      }).join('');
      if (eigene) $('#trTreffer').innerHTML = eigene;
      timer = setTimeout(async () => {
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          $('#trTreffer').innerHTML = eigene + (r.length
            ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div>
                <div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
            : (eigene ? '' : '<div class="sr muted">Nichts gefunden</div>'));
          $$('#trTreffer .sr[data-s]').forEach(el => el.onclick = () => {
            papierDazu(el.dataset.s, el.dataset.n);
            $('#trTreffer').innerHTML = ''; $('#trSuche').value = '';
          });
          fondsVerdrahten();
        } catch (err) { $('#trTreffer').innerHTML = eigene + `<div class="sr neg">${esc(err.message)}</div>`; fondsVerdrahten(); }
      }, 280);
      fondsVerdrahten();
    };

    /* Einen eigenen Fonds als Korb übernehmen: alle seine Wertpapiere ins Feld 1, dazu sein
       Takt und sein Zeitraum. Genau das ist der Sinn der Sache – die Automatik rechnet dann
       denselben Korb noch einmal durch, nur mit allen Stellschrauben. Der Fonds selbst wird
       dabei nicht angefasst. */
    function fondsVerdrahten() {
      $$('#trTreffer .sr[data-fonds]').forEach(el => el.onclick = () => {
        const f = (S?.fonds || []).find(x => String(x.id) === el.dataset.fonds);
        $('#trTreffer').innerHTML = ''; $('#trSuche').value = '';
        if (!f) return;
        const vorher = T.papiere.length;
        // Doppelte vorher heraus, sonst meldete papierDazu für jedes schon eingetragene Papier
        // einzeln „Schon dabei“ – bei fünf Papieren fünf rote Meldungen für einen Klick.
        (f.papiere || []).filter(p => !T.papiere.some(x => x.symbol === p.symbol))
          .forEach(p => papierDazu(p.symbol, p.name));
        if (f.takt) T.takt = f.takt;
        // Den Zeitraum des Fonds so genau wie möglich: Die Jahre sind nur die grobe Stufe, die
        // Tagesgenauigkeit kommt aus den beiden Zeitstempeln, falls der Fonds sie mitbringt.
        if (f.von && f.bis) {
          const jahre = Math.max(0.5, (f.bis - f.von) / (365 * 86400));
          const stufen = [0.5, 1, 2, 3, 5];
          T.jahre = stufen.reduce((a, b) => Math.abs(b - jahre) < Math.abs(a - jahre) ? b : a, 2);
        }
        waehlen();
        const dazu = T.papiere.length - vorher;
        toast('Fonds übernommen', dazu
          ? `${f.name}: ${dazu} Wertpapier${dazu === 1 ? '' : 'e'} eingetragen, Takt ${f.taktName || f.takt}`
          : `${f.name}: alle Wertpapiere standen schon im Feld`, 'ok');
      });
    }

    $$('#trJahre .chip').forEach(b => b.onclick = () => { T.jahre = +b.dataset.j; waehlen(); });
    $$('#trTakt .chip').forEach(b => b.onclick = () => { T.takt = b.dataset.t; waehlen(); });
    if ($('#trTaktEigen')) $('#trTaktEigen').oninput = waehlen;

    $('#trCharakter').onchange = () => { T.charakter = $('#trCharakter').value; waehlen(); };
    if ($('#trPauseArt')) $('#trPauseArt').onchange = pauseFeld;
    pauseFeld();
    if ($('#trGuthabenAn')) {
      $('#trGuthabenAn').onchange = () => { geldZeigen(); standSichern(); };
      ['trStufen', ...STUFEN_IDS].forEach(id => $('#' + id).addEventListener('input', geldZeigen));
      $('#trEigeneStufen').onclick = eigeneBeginnen;
      $('#trStufeDazu').onclick = stufeDazu;
      $$('#trStufenFeld [data-weg]').forEach(b => b.onclick = () => stufeWeg(+b.dataset.weg));
    }
    if ($('#trKursStufen')) $('#trKursStufen').onchange = () => { geldZeigen(); standSichern(); };
    if ($('#trGrundstock')) ['#trGrundstock', '#trStart'].forEach(id => $(id).addEventListener('input', () => grundstockZeigen(geldFelder().start || 0)));
    if ($('#trStufenArt')) $('#trStufenArt').onchange = () => { geldZeigen(); standSichern(); };
    geldZeigen();
    if ($('#trQuote')) $('#trQuote').onchange = () => { quoteZeigen(); standSichern(); };
    quoteZeigen();
    $('#trStart2').onclick = starten;
    if ($('#trAuto')) $('#trAuto').onclick = automatik;
    schlangeBauen();
    $('#trReihen').onclick = () => anstellen(false);
    zufallListen();
    $('#trZufall').onclick = zufallAnstellen;
    if ($('#trSeedLeer')) $('#trSeedLeer').onclick = () => { $('#trSeed').value = ''; };
    if ($('#trReihenAuto')) $('#trReihenAuto').onclick = () => anstellen(true);
    if ($('#trTakteSuchen')) $('#trTakteSuchen').onchange = waehlen;
    if ($('#trAnalyse')) $('#trAnalyse').onclick = analysieren;
    vorlagenVerdrahten();
  }

  /* Zeigt das Zahlenfeld nur bei „eigene Zahl“ und gibt den gewählten Wert zurück.
     0 = aus, -1 = der Server nimmt, was die Kurs-Analyse gemessen hat. */
  function pauseFeld() {
    const art = $('#trPauseArt');
    if (!art) return;
    const eigen = art.value === 'n';
    $('#trPause').style.display = eigen ? '' : 'none';
    $('#trPauseEinheit').style.display = eigen ? '' : 'none';
  }
  /// Der Wert aus Feld 9 (0–100). Fehlt das Feld, ist die Kauffreude aus.
  const kaufFreude = () => Math.max(0, Math.min(100, +String($('#trKaufFreude')?.value ?? 0).replace('f', '') || 0));
  /// Kauffreude und Handelsquote für die Anfrage. „auto“ probiert alle Kauffreuden aus, sonst gilt die gewählte fest.
  function handelFelder() {
    const wissen = $('#trWissen')?.value === 'ja' ? { wissen: true } : {};
    if (!$('#trQuote')) return { kauffreude: kaufFreude(), ...wissen };
    const w = $('#trQuote').value, q = QUOTEN.find(x => x[0] === w) || QUOTEN[0];
    const zahl = id => Math.max(0, parseNum($(id).value) || 0);
    return { ...wissen, kauffreude: kaufFreude(), freudeFest: $('#trKaufFreude').value !== 'auto',
      quoteVon: w === 'eigen' ? zahl('#trQuoteVon') : q[2], quoteBis: w === 'eigen' ? zahl('#trQuoteBis') : q[3] };
  }
  function quoteZeigen() {
    if (!$('#trQuote')) return;
    // Ein gemerktes Formular von früher kennt „auto“ noch nicht; ohne das bliebe das Feld leer und hieße „fest 0“.
    if (!$('#trKaufFreude').value) $('#trKaufFreude').value = 'auto';
    if (!$('#trQuote').value) $('#trQuote').value = 'selten';
    $('#trQuoteEigen').style.display = $('#trQuote').value === 'eigen' ? '' : 'none';
  }
  function quoteBlock(r) {
    const q = r.quoteZiel;
    if (!q) return '';
    const spanne = q.bis > 0 ? `${p1(q.von)} bis ${p1(q.bis)}` : `mindestens ${p1(q.von)}`;
    return `<p class="${q.erreicht ? 'muted' : 'neg'}" style="margin:8px 0 0"><b>Handelsquote:</b> gewünscht ${spanne} je 100 Takte,
      im Lernteil ${p1(q.lern)}, im Prüfteil ${p1(r.pruefung.quote)}.${q.erreicht ? '' : ' <b>Keine Einstellung lag in deiner Spanne</b> – gewählt wurde unter denen, die ihr am nächsten kommen.'}</p>`;
  }

  function pauseWert() {
    const art = $('#trPauseArt');
    if (!art) return 0;
    if (art.value === 'n') return Math.max(0, Math.round(parseNum($('#trPause').value) || 0));
    return +art.value;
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
        const r = !mehrere() && T.ergebnis && T.ergebnis.symbol === erstes()?.symbol ? T.ergebnis : null;
        const verlust = parseNum($('#trVerlust').value) || 15;
        const geld = geldFelder(), gesamt = geld.start || 10000;
        const heute = new Date().toISOString().slice(0, 10);
        return {
          typ: 'q',
          saetze: [r ? r.satz : `Verkaufen, wenn der Kurs ${inNum(verlust)} Prozent unter dem Einstand liegt`],
          amount: r ? r.einsatz : Math.max(1, Math.round(gesamt / geld.stufen * 100) / 100),
          maxSteps: r ? r.stufen : geld.stufen,
          verkaufAnteil: parseNum($('#trVerkaufAnteil').value),
          start: geld.start,
          stufenprofil: geld.stufenBetraege ? 'eigen:' + geld.stufenBetraege.join(';') + (+geld.kursStufen ? '~kurs' + geld.kursStufen : '') : '',
          mode: 'ask',
          q: r ? { lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle, weitblick: r.gewaehlt.weitblick || 0, fein: !!r.gewaehlt.fein, wissen: !!r.gewaehlt.wissen } : undefined,
          takt: T.takt === 'eigen' ? taktEigen() : T.takt,
          von: r ? vDatum(r.von) : new Date(Date.now() - T.jahre * 365.25 * 86400000).toISOString().slice(0, 10),
          bis: r ? vDatum(r.bis) : heute,
          symbol: erstes()?.symbol, symbolName: erstes()?.name,
          symbole: T.papiere.map(x => x.symbol),
          notiz: r ? `${TRAINING} ${r.gewaehlt.name}: Prüfteil ${proz(r.pruefung.ertrag)}, `
            + `nur halten ${proz(r.pruefung.haltenErtrag)}` : null,
        };
      },
      v => {
        // Eine Korb-Vorlage bringt ihre ganze Liste mit, eine gewöhnliche nur ein Papier.
        if (Array.isArray(v.symbole) && v.symbole.length > 1) {
          T.papiere = v.symbole.slice(0, MAX_KORB).map(sy =>
            T.papiere.find(x => x.symbol === sy) || { symbol: sy, name: sy });
        } else if (v.symbol) {
          T.papiere = [{ symbol: v.symbol, name: v.symbolName || v.symbol }];
        }
        if (v.takt === 'eigen' || taktGueltig(v.takt)) T.takt = v.takt;
        if (v.von && v.bis) {
          const jahre = (Date.parse(v.bis) - Date.parse(v.von)) / 31557600000;
          T.jahre = JAHRE.map(x => x[0]).reduce((a, b) => (Math.abs(b - jahre) < Math.abs(a - jahre) ? b : a));
        }
        // Der Einsatz kommt nicht mehr aus der Vorlage: Er ist immer das volle Startguthaben.
        // Die Stufenzahl dagegen schon – sie ist seit heute ein eigenes Feld.
        if (v.maxSteps > 0 && $('#trStufen')) $('#trStufen').value = String(Math.min(8, Math.max(1, v.maxSteps)));
        geldSetzen(v.start, v.stufenprofil);
        const verlust = window.vorlagen.schwelle(v.saetze, 'verlust');
        if (verlust > 0) $('#trVerlust').value = inNum(verlust);
        if (v.verkaufAnteil > 0) $('#trVerkaufAnteil').value = inNum(v.verkaufAnteil);
        waehlen();
      });
  }

  /* Ein Wertpapier zur Liste legen. Dasselbe zweimal gibt es nicht, und mehr als MAX_KORB
     bekommt der Server ohnehin nicht gerechnet – dann lieber hier sagen, warum. */
  function papierDazu(symbol, name) {
    if (!symbol) return;
    if (T.papiere.some(x => x.symbol === symbol)) {
      toast('Schon dabei', `${name || symbol} steht bereits in der Liste`, 'err');
      return;
    }
    if (T.papiere.length >= 1 && !kann('korbtraining')) {
      // Oberfläche ist sofort live, der Serverteil erst nach der nächsten Auslieferung.
      T.papiere = [{ symbol, name: name || symbol }];
      waehlen();
      return;
    }
    if (T.papiere.length >= MAX_KORB) {
      toast('Zu viele', `Mehr als ${MAX_KORB} Wertpapiere kann ein Korb nicht – erst eines herausnehmen`, 'err');
      return;
    }
    T.papiere.push({ symbol, name: name || symbol });
    waehlen();
  }

  /* ───────── Der letzte Stand überlebt das Neuladen ─────────

     Bis zum 25.12.2026 stand nach jedem F5 wieder Solana im Feld, und alle eingetragenen Papiere
     waren weg. Das ist beim Kauftraining besonders ärgerlich: Ein Korb aus fünf Papieren ist
     Tipparbeit, und das Neuladen passiert schon deshalb oft, weil ein langer Lauf abgebrochen ist.

     Gemerkt wird im Browser (localStorage), nicht im Spielstand: Es ist eine Arbeitsnotiz dieses
     Rechners, kein Teil des Depots. Gespeichert werden die Papiere, Zeitraum, Takt und Charakter
     sowie jedes Eingabefeld des Formulars – letztere allgemein über ihre id, damit später
     hinzukommende Felder von selbst mitwandern und niemand daran denken muss.

     Ergebnisse werden NICHT gemerkt. Sie gehören zu Kursen, die beim nächsten Laden schon wieder
     andere sind; eine alte Zahl über einem neuen Formular wäre schlimmer als gar keine. */
  const STAND_SCHLUESSEL = TIEF ? 'bh-tief-stand' : 'bh-training-stand';
  /// Hochzählen, wenn eine neue Vorgabe auch bei Leuten ankommen soll, die schon einen
  /// gespeicherten Stand haben. 3 = 12 Stunden über 1,5 Jahre und Handelsquote „selten“ (26.12.2026).
  const STAND_FASSUNG = 3;

  function standSichern() {
    try {
      const felder = {};
      $$('#trForm input, #trForm select').forEach(el => {
        if (!el.id || !el.id.startsWith('tr')) return;
        felder[el.id] = el.type === 'checkbox' ? !!el.checked : el.value;
      });
      // Das Suchfeld nicht: Ein halb getippter Name beim nächsten Laden wieder im Feld zu haben,
      // samt der Trefferliste von vorgestern, hilft niemandem.
      delete felder.trSuche;
      localStorage.setItem(STAND_SCHLUESSEL, JSON.stringify({
        fassung: STAND_FASSUNG, rundenVor: RUNDEN_VOR,
        papiere: T.papiere, jahre: T.jahre, takt: T.takt, charakter: T.charakter, felder,
      }));
    } catch { /* Speicher voll oder gesperrt – dann eben nur für diese Sitzung */ }
  }

  function standLaden() {
    let v;
    try { v = JSON.parse(localStorage.getItem(STAND_SCHLUESSEL) || 'null'); } catch { return; }
    if (!v || typeof v !== 'object') return;
    if (Array.isArray(v.papiere)) {
      // Geprüft statt geglaubt: Im localStorage kann alles Mögliche stehen, auch von einer
      // älteren Fassung. Was nicht wie ein Wertpapier aussieht, fliegt still heraus.
      const sauber = v.papiere
        .filter(x => x && typeof x.symbol === 'string' && x.symbol && x.symbol.length < 40)
        .slice(0, MAX_KORB)
        .map(x => ({ symbol: x.symbol, name: typeof x.name === 'string' && x.name ? x.name : x.symbol }));
      if (sauber.length) T.papiere = sauber;
    }
    /* Einmalige Umstellung auf die neue Vorgabe: Takt, Zeitraum und Handelsquote werden aus einem alten Stand
       nicht übernommen, sonst bekäme sie niemand zu sehen, der das Training schon benutzt hat. Alles andere
       bleibt, und danach merkt sich der Stand auch diese drei wieder. */
    const neueFassung = v.fassung === STAND_FASSUNG;
    if (neueFassung && typeof v.jahre === 'number' && v.jahre > 0 && v.jahre <= 10) T.jahre = v.jahre;
    if (neueFassung && typeof v.takt === 'string' && v.takt) T.takt = v.takt;
    if (typeof v.charakter === 'string' && v.charakter) T.charakter = v.charakter;
    if (v.felder && typeof v.felder === 'object') {
      for (const [id, wert] of Object.entries(v.felder)) {
        if (!/^tr[A-Za-z]+$/.test(id) || (!neueFassung && id === 'trQuote')) continue;
        if (id === 'trRunden' && v.rundenVor !== RUNDEN_VOR && !TIEF) continue;   // einmalig: die alte Vorgabe 800 nicht übernehmen
        const el = $('#' + id);
        if (!el) continue;
        if (el.type === 'checkbox') el.checked = !!wert;
        else if (typeof wert === 'string') {
          // Bei einer Auswahlliste nur setzen, was es dort wirklich gibt – sonst steht das Feld
          // nach einer Änderung an den Optionen leer da.
          if (el.tagName !== 'SELECT' || [...el.options].some(o => o.value === wert)) el.value = wert;
        }
      }
    }
  }

  function papierWeg(symbol) {
    T.papiere = T.papiere.filter(x => x.symbol !== symbol);
    waehlen();
  }

  function listeZeichnen() {
    const l = $('#trListe');
    if (!l) return;
    l.innerHTML = T.papiere.length
      ? T.papiere.map(x => `<span class="korb-papier"><b>${esc(x.name)}</b>
          <span class="muted">${esc(x.symbol)}</span>
          <button type="button" class="weg" data-weg="${esc(x.symbol)}"
            title="${esc(x.name)} herausnehmen">×</button></span>`).join('')
      : '<span class="muted">Noch nichts gewählt – oben suchen</span>';
    $$('#trListe .weg').forEach(b => b.onclick = () => papierWeg(b.dataset.weg));
  }

  function waehlen() {
    listeZeichnen();
    geldZeigen();
    standSichern();
    $('#trGewaehlt').textContent = !erstes()
      ? 'Noch nichts gewählt'
      : mehrere()
        ? `${T.papiere.length} Wertpapiere – es läuft das Korb-Training: Jedes bekommt seinen eigenen Lerner, `
          + 'und gesucht wird zusätzlich die richtige Umschichtung zwischen ihnen.'
        : `Gewählt: ${erstes().name} (${erstes().symbol}). Ein zweites Papier dazu, und es wird ein Korb.`;
    if ($('#trFondsTipp')) $('#trFondsTipp').style.display = (S?.fonds || []).length ? '' : 'none';
    if ($('#trAnalyse')) $('#trAnalyse').style.display = mehrere() ? 'none' : '';
    if ($('#trStart2')) $('#trStart2').textContent = mehrere() ? 'Korb-Training starten' : 'Training starten';
    // Die Automatik gibt es auch für den Korb. Dort kostet sie mehr, weil in jeder Rasterzeile
    // zusätzlich die vier Umschichtungen antreten – deshalb der deutlichere Hinweis.
    if ($('#trAuto')) {
      $('#trAuto').disabled = !erstes() || T.laeuft;
      $('#trAuto').textContent = mehrere()
        ? 'Automatik: alles durchprobieren (Korb)'
        : 'Automatik: alles durchprobieren';
    }
    // Den Takt sucht nur die Einzel-Automatik mit: Beim Korb müsste jedes Papier in jedem Takt
    // eigene Kurse und eigene Q-Tabellen bekommen, das wäre ein Vielfaches davon.
    if ($('#trTakteZeile')) {
      $('#trTakteZeile').style.display = mehrere() ? 'none' : '';
      $('#trTakteInfo').style.display = mehrere() ? 'none' : '';
      // Welche Takte überhaupt antreten können, hängt am Zeitraum: Im Stunden-Bereich reicht der
      // Kursdienst nur rund zwei Jahre zurück. Dieselbe Grenze wie im Server (BoersenTakt.MaxTageZurueck).
      const kurz = T.jahre * 365 + 30 <= 700;
      const dabei = TAKTE.filter(t => kurz || !/h$|^60m$/.test(t[0])).map(t => t[1]);
      $('#trTakteInfo').innerHTML = $('#trTakteSuchen') && $('#trTakteSuchen').checked
        ? `Es treten an: ${dabei.map(esc).join(', ')}. Erst entscheidet ein grobes Raster je Takt, `
          + 'welcher gewinnt, dann läuft auf dem Sieger das volle Raster. Das dauert etwa dreimal so '
          + 'lange wie eine Automatik ohne Takt-Suche.'
          + (kurz ? '' : ' Die Stunden-Takte bleiben draußen: Dort reicht der Kursdienst nur rund zwei '
            + 'Jahre zurück, sie hätten einen kürzeren Prüfteil als die übrigen und wären nicht '
            + 'vergleichbar. Stell den Zeitraum auf zwei Jahre oder weniger, wenn du sie mithaben willst.')
        : 'Aus: Es wird nur der oben gewählte Takt gerechnet.';
    }
    $$('#trJahre .chip').forEach(b => b.classList.toggle('on', +b.dataset.j === T.jahre));
    if (T.takt !== 'eigen' && !taktBekannt(T.takt)) {
      let b = $('#trTakt [data-fonds-takt]');
      if (!b) {
        b = document.createElement('button');
        b.type = 'button'; b.className = 'chip'; b.dataset.fondsTakt = '1';
        b.onclick = () => { T.takt = b.dataset.t; waehlen(); };
        $('#trTakt').append(b);
      }
      b.dataset.t = T.takt; b.textContent = taktName(T.takt);
    }
    $$('#trTakt .chip').forEach(b => b.classList.toggle('on', b.dataset.t === T.takt));
    if ($('#trTaktEigenZeile')) $('#trTaktEigenZeile').style.display = T.takt === 'eigen' ? '' : 'none';
    $('#trTaktInfo').textContent = T.takt === 'eigen'
      ? `Daraus wird: ${taktWort(taktEigen())}`
      : (TAKTE.find(x => x[0] === T.takt) || [])[2] || '';
    $('#trJahreInfo').textContent = /h$|^60m$/.test(T.takt) && T.jahre > 1.8
      ? 'In Stunden-Takten gibt es nur rund zwei Jahre Kurse, bei vielen Kryptowährungen über sechs – der Zeitraum wird dann von selbst gekürzt.'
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
    if (belegt()) return;
    if (!erstes()) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    T.laeuft = true;
    $('#trAnalyse').disabled = true;
    $('#trAnalyseErgebnis').innerHTML = '<div class="panel"><p class="muted">Die Kurse werden geholt und '
      + 'ausgemessen …</p></div>';
    try {
      const r = await api.post('/api/agent/kursanalyse', {
        symbol: erstes().symbol, jahre: T.jahre, takt: T.takt === 'eigen' ? taktEigen() : T.takt,
        einsatz: geldFelder().einsatz,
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
      balkenAus();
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
        ${karte('Fällt nach dem Rückschlag noch',
          a.pauseEpisoden < 3 ? '–' : `${nf(0).format(a.pauseTakte)} Takte`,
          a.pauseEpisoden < 3
            ? `nur ${nf(0).format(a.pauseEpisoden)} Rückschläge – zu wenige zum Messen`
            : `${nf(0).format(a.pauseEpisoden)} Rückschläge, schlimmster Fall ${nf(0).format(a.pauseMaxTakte)}`)}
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
        <tr><td>Pause nach dem Ausstieg</td>
          <td class="r">${a.pauseTakte > 0 ? nf(0).format(a.pauseTakte) + ' Takte' : 'keine'}</td>
          <td class="muted">Feld 8 – so lange fiel der Kurs nach einem Rückschlag im Mittel noch weiter.</td></tr>
        ${a.einsatzMindestens > 0 ? `<tr><td>Einsatz je Stufe mindestens</td>
          <td class="r">${money(a.einsatzMindestens, base())}</td>
          <td class="muted">Darunter wiegt die feste Gebühr über ein halbes Prozent.</td></tr>` : ''}
      </table></div>
      ${a.taktRat ? `<p class="neg" style="font-weight:600">⚠ ${esc(a.taktRat)}</p>` : ''}
      ${mitKnopf ? `<div class="btns"><button class="btn" id="trAnalyseNehmen">Verlustgrenze
        ${p1(a.verlust)} %${a.pauseTakte > 0 ? ` und Pause ${nf(0).format(a.pauseTakte)} Takte` : ''}
        übernehmen</button></div>` : ''}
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
      if (a.pauseTakte > 0 && $('#trPauseArt')) {
        $('#trPauseArt').value = 'n';
        $('#trPause').value = String(a.pauseTakte);
        pauseFeld();
      }
      toast('Übernommen', `Verlustgrenze ${p1(a.verlust)} %`
        + (a.pauseTakte > 0 ? `, Pause ${a.pauseTakte} Takte` : '') + ' – jetzt das Training starten', 'ok');
      $('#trVerlust').scrollIntoView({ behavior: 'smooth', block: 'center' });
    };
  }

  /// Automatik: Das Raster läuft auf dem Server (BoersenSpielAutomatik.cs), hier wird nur gezeigt,
  /// was herauskam – und die Siegereinstellung ins Formular geschrieben, damit man sie von Hand
  /// nachrechnen, verändern oder übernehmen kann.
  async function automatik() {
    if (belegt()) return;
    if (!erstes()) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
    const korb = mehrere();
    const takteSuchen = !korb && !!($('#trTakteSuchen') && $('#trTakteSuchen').checked);
    T.laeuft = true;
    $('#trStart2').disabled = true;
    $('#trAuto').disabled = true;
    $('#trAnalyseErgebnis').innerHTML = '';
    balkenAn('#trErgebnis', korb
      ? `Die Korb-Automatik läuft: Erst werden die Lerner aller ${T.papiere.length} Papiere angelernt, `
        + 'dann rund hundert Einstellungen durchgespielt – jede mit allen vier Umschichtungen –, und zum '
        + 'Schluss das eigentliche Korb-Training mit der besten davon.'
      : takteSuchen
        ? 'Die Automatik läuft mit Takt-Suche: 47 Takte treten mit einem groben Raster gegeneinander an – '
          + 'jede halbe Stunde von 0,5 bis 18,5 und die Tagesstufen bis zum Monat. Jeder braucht eigene '
          + 'Kurse und eigene Q-Tabellen. Was der Kursdienst nicht hergibt, fällt unterwegs heraus. '
          + 'Danach läuft auf dem Sieger das volle Raster. Das dauert einige Minuten.'
          : 'Die Automatik läuft – rund hundert Einstellungen werden auf dem Lernteil durchgespielt, '
            + 'danach das eigentliche Training mit der besten davon.');
    try {
      const q = anfrage(true);
      const r = await api.post(q.pfad, q.body);
      if (korb) { T.korb = r.training; korbZeigen(r.training); }
      else { T.ergebnis = r.training; zeigen(r.training); }
      zumErgebnis();
      // Ans Ende, nicht an den Anfang: Die Automatik-Tafel erklärt, WIE gesucht wurde – das ist
      // die Frage danach, nicht die zuerst. Oben steht jetzt der Prüfteil.
      $('#trErgebnis').insertAdjacentHTML('beforeend', autoPanel(r.automatik));
      klappbar($('#trErgebnis > .panel:last-child'));
      // Hat die Automatik den Takt mitgesucht, steht jetzt der gefundene oben im Formular – sonst
      // zeigte es weiter den alten an, und ein Nachrechnen von Hand ergäbe etwas anderes.
      if (r.automatik && r.automatik.takt && r.automatik.takt !== T.takt) {
        T.takt = r.automatik.takt;
        waehlen();
      }
      // Beim Korb heißt „einsatz“ schon die Summe über alle Papiere, beim einzelnen Papier ist
      // es der Betrag je Stufe und „gesamt“ die Summe. Hier wird beides auf „gesamt“ gebracht,
      // denn das Formularfeld fragt nach der Summe.
      autoUebernehmen(r.automatik.gewaehlt,
        korb ? { ...r.training, gesamt: r.training.einsatz } : r.training);
      verlaufMerken(r.training, korb, true);
    } catch (e) {
      $('#trErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      balkenAus();
      T.laeuft = false;
      $('#trStart2').disabled = false;
      $('#trAuto').disabled = false;
    }
  }

  /// Die gefundene Einstellung ins Formular schreiben. Nur die vier gesuchten Felder – Zeitraum,
  /// Takt, Startguthaben und Einsatz bleiben, wie der Nutzer sie gesetzt hat.
  /* Was nach einem Automatik-Lauf oben im Formular landet.

     @param g  der Sieger des Rasters – Notbremse, Verkaufsanteil, Pause, Kauffreude
     @param t  das ABSCHLIESSENDE Training. Seine Werte haben Vorrang, und das ist der Punkt:
               Das Raster findet nur vier Stellschrauben, danach sucht die Feinsuche weiter und
               ändert die Notbremse, den Verkaufsanteil, die Kauffreude und die Einsatzhöhe oft
               noch einmal. Bis eben stand deshalb oben der Raster-Sieger, während das Ergebnis
               darunter mit anderen Zahlen entstanden war – wer auf „Training starten“ drückte,
               bekam etwas anderes heraus als das, was er gerade gelesen hatte. */
  function autoUebernehmen(g, t) {
    if (!g && !t) return;
    const w = t || g;                                  // was gilt, wenn beide etwas sagen
    $('#trVerlust').value = inNum(w.verlust ?? g.verlust);
    $('#trVerkaufAnteil').value = inNum(w.verkaufAnteil ?? g.verkaufAnteil);
    const kf = t ? (t.kaufFreude ?? 0) : g.kauffreude;
    if (!$('#trQuote') && $('#trKaufFreude') && KAUFFREUDE.some(x => x[0] === kf)) $('#trKaufFreude').value = String(kf);
    // Die Einsatzhöhe sucht das Training mit. Ohne sie im Formular ließe sich das Ergebnis von
    // Hand nicht wiederholen – und genau das ist der Sinn der Übernahme.
    // Die Einsatzhöhe wird NICHT mehr zurückgeschrieben: Es gibt kein Feld mehr dafür, und der
    // Anker ist jetzt immer das volle Startguthaben. Der gefundene Betrag steht im Bericht und
    // geht in den Fonds und den Agenten mit.
    // Stufenzahl und Rasterweite sucht das Training ebenfalls – auch sie gehören ins Formular,
    // sonst ließe sich der Lauf von Hand nicht wiederholen.
    if (t && $('#trStufen') && t.stufen > 0) $('#trStufen').value = String(t.stufen);
    if (t && $('#trRaster') && t.raster && t.raster.weite > 0)
      $('#trRaster').value = inNum(t.raster.weite);
    const art = $('#trPauseArt');
    if (art) {
      // Das Raster kennt nur „keine“ und „aus den Kursen“. Das Training kann eine eigene
      // Taktzahl gefunden haben – die bekommt dann das Zahlenfeld.
      // Hat das Training keine Pause gemeldet, gilt weiter, was das Raster gefunden hat –
      // undefined darf hier nicht als „null Takte“ durchgehen.
      const pt = t && t.pause != null ? t.pause : null;
      if (pt > 0 && $('#trPause')) { art.value = 'n'; $('#trPause').value = String(Math.round(pt)); }
      else if (pt === 0) art.value = '0';
      else art.value = g && g.pause < 0 ? '-1' : '0';
      pauseFeld();
    }
  }

  /// Die Tafel über dem gewöhnlichen Ergebnis: was probiert wurde, was gewann, wie knapp.
  function autoPanel(a) {
    if (!a) return '';
    const pauseText = z => z.pause < 0
      ? `aus den Kursen (${nf(0).format(z.pauseTakte)})`
      : (z.pause > 0 ? `${nf(0).format(z.pause)} Takte` : 'keine');
    const zeile = (z, i) => `<tr${i === 0 ? ' style="font-weight:600"' : ''}>
      <td>${i + 1}</td>
      <td>${p1(z.verlust)} %</td>
      <td>${p1(z.verkaufAnteil)} %</td>
      <td>${esc(pauseText(z))}</td>
      <td>${nf(0).format(z.kauffreude)}</td>
      <td class="${z.ertrag >= 0 ? 'pos' : 'neg'}">${z.ertrag >= 0 ? '+' : ''}${p1(z.ertrag)} %</td>
      <td>${nf(0).format(z.handel)}</td>
      <td class="muted">${esc(z.gedaechtnis)}</td></tr>`;
    const liste = a.liste || [];
    const oben = liste.slice(0, 12);
    const unten = liste.length > 13 ? liste[liste.length - 1] : null;
    // Beim Korb steht in der letzten Spalte nicht das Gedächtnis, sondern die Umschichtung, die
    // in dieser Zeile gewonnen hat – das Gedächtnis wird dort je Papier einzeln gewählt.
    const letzteSpalte = a.korb ? 'Umschichtung' : 'Gedächtnis';
    // Die Vorrunde der Takte: nur wenn der Takt mitgesucht wurde. Sie steht über dem Hauptraster,
    // weil sie die frühere Entscheidung ist – erst der Takt, dann die Stellschrauben darin.
    const taktTafel = !a.takteGesucht || !(a.takte || []).length ? '' : `
      <h3 class="probe-h3">Welcher Takt am besten war</h3>
      <div class="table-wrap" style="margin:0 0 10px"><table class="tbl">
        <thead><tr><th>Takt</th><th>Bester Lernteil</th><th>Handel</th><th>Takte</th><th>Zeitraum</th></tr></thead>
        <tbody>${a.takte.map(t => `<tr${t.takt === a.takt ? ' style="font-weight:600"' : ''}>
          <td>${esc(t.name)}${t.takt === a.takt ? ' ✓' : ''}</td>
          <td class="${t.ertrag >= 0 ? 'pos' : 'neg'}">${t.ertrag >= 0 ? '+' : ''}${p1(t.ertrag)} %</td>
          <td>${nf(0).format(t.handel)}</td>
          <td>${nf(0).format(t.takteZahl)}</td>
          <td class="muted">${nf(0).format(t.tage)} Tage</td></tr>`).join('')}</tbody>
      </table></div>
      <small class="hint" style="display:block;margin:0 0 12px">Das ist die <b>grobe</b> Vorrunde, mit der
        allein der Takt entschieden wurde – nicht das Ergebnis. Die Spalte „Zeitraum“ muss bei allen
        ungefähr gleich sein, sonst wäre der Vergleich schief.${
        (a.ausgelassen || []).length ? ` Nicht angetreten: ${a.ausgelassen.map(esc).join(', ')}.` : ''}</small>`;
    return `
    <div class="panel">
      <div class="panel-head"><h2>Automatik: ${nf(0).format(a.versuche)} Einstellungen durchprobiert${
        a.korb ? ` · Korb aus ${nf(0).format(a.papiere)} Papieren` : ''}${
        a.takteGesucht ? ` · Takt „${esc(a.taktName || '')}“ gesucht` : ''}</h2>
        <span class="muted">gesucht auf dem Lernteil</span></div>
      ${taktTafel}
      <div class="probe-kopf">
        <b>Gewonnen hat:</b> Notbremse ${p1(a.gewaehlt.verlust)} %, Verkauf von je
        ${p1(a.gewaehlt.verkaufAnteil)} % des Bestands, Pause ${esc(pauseText(a.gewaehlt))},
        Kauffreude ${nf(0).format(a.gewaehlt.kauffreude)}${
          a.korb && a.gewaehlt.umschichtung ? `, Umschichtung „${esc(a.gewaehlt.umschichtung)}“` : ''
        } – auf dem Lernteil
        ${a.gewaehlt.ertrag >= 0 ? '+' : ''}${p1(a.gewaehlt.ertrag)} % bei
        ${nf(0).format(a.gewaehlt.handel)} Handelsvorgängen.<br>
        Oben im Formular stehen jetzt die Werte des abschließenden Trainings –
        also die, mit denen das Ergebnis unten entstanden ist, samt der gefundenen Einsatzhöhe.
        Damit lässt sich der Lauf von Hand wiederholen – du kannst sie von Hand nachrechnen oder weiterdrehen.
      </div>
      <h3 class="probe-h3">Alle durchprobierten Einstellungen</h3>
      ${(a.hinweise || []).map(h => `<p class="muted" style="margin:0 0 8px">${esc(h)}</p>`).join('')}
      <div class="table-wrap"><table class="tbl">
        <thead><tr><th>#</th><th>Notbremse</th><th>Verkaufsanteil</th><th>Pause</th><th>Kauffreude</th>
          <th>Lernteil</th><th>Handel</th><th>${letzteSpalte}</th></tr></thead>
        <tbody>
          ${oben.map(zeile).join('')}
          ${unten ? `<tr><td colspan="8" class="muted">… ${nf(0).format(liste.length - 13)} weitere …</td></tr>
            ${zeile(unten, liste.length - 1)}` : ''}
        </tbody>
      </table></div>
      <small class="hint">Das sind <b>Lernteil</b>-Zahlen: Sie sagen, welche Einstellung in der
        Vergangenheit am besten passte, nicht was sie einbringt. Was sie wert ist, steht unten im
        Prüfteil des Trainings – und der wurde genau einmal angefasst.</small>
    </div>`;
  }

  /// Der eingetragene Seed, „4711“ oder „4711-35“; leer heißt: jedes Mal ein neuer.
  const seedWert = () => ($('#trSeed')?.value || '').replace(/\s/g, '');

  /// Was die Felder gerade sagen, als fertige Anfrage – für die Knöpfe und für die Warteschlange.
  function anfrage(auto) {
    const korb = mehrere();
    const body = {
      ...(korb ? { symbole: T.papiere.map(x => x.symbol) } : { symbol: erstes().symbol }),
      jahre: T.jahre, takt: T.takt === 'eigen' ? taktEigen() : T.takt,
      ...geldFelder(), ...handelFelder(), rasterWeite: rasterWert(),
      ...(seedWert() ? { seed: seedWert() } : {}),
      ...(kann('runden') && $('#trRunden') ? { runden: parseInt($('#trRunden').value, 10) || RUNDEN_VOR } : {}),
      ...(grundstockGeht() ? { grundstock: grundstock() } : {}),
      ...(!korb && $('#trBremseSofort')?.checked ? { bremseSofort: true } : {}),
    };
    if (auto) { if (!korb) body.takte = !!$('#trTakteSuchen')?.checked; }
    else Object.assign(body, { charakter: T.charakter, verlust: parseNum($('#trVerlust').value),
      verkaufAnteil: kann('verkaufsuche') ? 100 : parseNum($('#trVerkaufAnteil').value), pause: pauseWert() });
    return { korb, auto, body, pfad: '/api/agent/' + (korb ? 'korb' : '') + (auto ? 'automatik' : 'training'),
      // Was der Verlauf aus dem Formular braucht – bis die Schlange drankommt, steht dort längst etwas anderes.
      form: { jahre: T.jahre, charakter: T.charakter, pauseArt: $('#trPauseArt') ? $('#trPauseArt').value : '0',
        pauseEigen: Math.max(0, Math.round(parseNum($('#trPause')?.value) || 0)) } };
  }

  /* ───────── Warteschlange (warteschlange.js) ───────── */
  let schlange = null, ausSchlange = false;
  /// Läuft schon etwas? Sagt es dann auch, statt den Knopf wortlos zu übergehen.
  function belegt() {
    if (T.laeuft) toast('Es läuft schon eine Rechnung', ausSchlange ? 'Die Warteschlange rechnet gerade. Neue Läufe bitte hinten anstellen.' : 'Bitte warten, bis sie fertig ist.', 'err');
    return T.laeuft;
  }
  function schlangeBauen() {
    if (!window.warteschlange) return;
    schlange = window.warteschlange({
      schluessel: TIEF ? 'bh-schlange-tief' : 'bh-schlange-kauf', gleichzeitig: TIEF ? 2 : 1, ziel: $('#trSchlange'),
      frei: () => !T.laeuft,
      sperren: an => { T.laeuft = ausSchlange = an; $('#trStart2').disabled = an; if ($('#trAuto')) $('#trAuto').disabled = an || !erstes(); },
      balken: e => '/api/agent/fortschritt' + (TIEF ? '?tief=' + e.id : ''),
      beenden: e => (kann('beenden') ? beenden(null, TIEF ? e.id : '') : false),
      rechnen: async e => {
        const q = e.anfrage, r = await api.post(q.pfad, TIEF ? { ...q.body, lauf: e.id } : q.body);
        verlaufMerken(q.auto ? r.training : r, q.korb, q.auto, q.form);
        return r;
      },
      kurz: r => {
        const t = r.training || r;
        return { gut: t.pruefung.ertrag > t.pruefung.haltenErtrag, text: `Prüfteil ${proz(t.pruefung.ertrag)}, nur halten ${proz(t.pruefung.haltenErtrag)}` };
      },
      zeigen: (r, e) => {
        if (T.laeuft && !ausSchlange) { toast('Bitte warten', 'Gerade läuft eine Rechnung von Hand.', 'err'); return; }
        const t = r.training || r;
        ['#trAnalyseErgebnis'].forEach(id => { if ($(id)) $(id).innerHTML = ''; });
        if (e.anfrage.korb) { T.korb = t; korbZeigen(t); } else { T.ergebnis = t; zeigen(t); }
        if (r.automatik) { $('#trErgebnis').insertAdjacentHTML('beforeend', autoPanel(r.automatik)); klappbar($('#trErgebnis > .panel:last-child')); }
        zumErgebnis();
      },
    });
  }
  /* ───────── Zufällige Aktien ─────────
     Gezogen wird aus indizes.json, derselben Liste wie bei der Massenabfertigung. */
  let indexListen = null;
  async function indizesHolen() {
    if (!indexListen) {
      const r = await fetch('indizes.json', { credentials: 'same-origin' });
      if (!r.ok) throw new Error('Die Aktienlisten sind gerade nicht erreichbar');
      const gross = (await r.json()).indizes;
      const dazu = await window.eigeneIndizes.holen().catch(() => ({ krypto: [], eigene: [] }));
      // Krypto und eigene stehen zur Wahl, zählen aber nicht zu „Alle Listen zusammen“
      indexListen = [...dazu.eigene, ...dazu.krypto].map(i => ({ ...i, extra: true })).concat(gross);
    }
    return indexListen;
  }
  async function zufallListen() {
    const wahl = $('#trZufallListe');
    let gemerkt = 'dax';
    try { gemerkt = JSON.parse(localStorage.getItem(STAND_SCHLUESSEL) || '{}').felder?.trZufallListe || 'dax'; } catch { /* dann DAX */ }
    try {
      const alle = await indizesHolen();
      wahl.innerHTML = '<option value="alle">Alle Listen zusammen</option>' + alle.map(i =>
        `<option value="${esc(i.id)}">${esc(i.name)}</option>`).join('');
      wahl.value = gemerkt === 'alle' || alle.some(i => i.id === gemerkt) ? gemerkt : 'dax';
    } catch { /* bleibt beim DAX; der Knopf meldet den Fehler */ }
  }
  window.eigeneIndizes.beiAenderung(() => { indexListen = null; if ($('#trZufallListe')) zufallListen(); });
  async function zufallAnstellen() {
    const knopf = $('#trZufall'), id = $('#trZufallListe').value;
    const zahl = Math.min(50, Math.max(1, Math.round(parseNum($('#trZufallZahl').value) || 1)));
    $('#trZufallZahl').value = zahl;
    knopf.disabled = true;
    try {
      const alle = await indizesHolen();
      // Manche Aktie steht in mehreren Listen: je Kürzel nur einmal in den Topf.
      const topf = [...new Map(alle.filter(i => id === 'alle' ? !i.extra : i.id === id).flatMap(i => i.werte)).entries()];
      for (let i = topf.length - 1; i > 0; i--) { const j = Math.floor(Math.random() * (i + 1)); [topf[i], topf[j]] = [topf[j], topf[i]]; }
      const gezogen = topf.slice(0, zahl), vorher = T.papiere;
      let drin = 0;
      try {
        // Die Anfrage liest das Formular; für jeden Eintrag steht dort kurz nur die gezogene Aktie.
        for (const [symbol, name] of gezogen) {
          T.papiere = [{ symbol, name: name || symbol }];
          if (!anstellen(false, true)) break;
          drin++;
        }
      } finally { T.papiere = vorher; }
      if (drin) toast('In der Warteschlange', `${drin} zufällige Aktie${drin === 1 ? '' : 'n'}: ${gezogen.slice(0, Math.min(drin, 6)).map(x => x[1] || x[0]).join(', ')}${drin > 6 ? ` und ${drin - 6} weitere` : ''}`, 'ok');
    } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); }
    finally { knopf.disabled = false; }
  }

  /// Für den Assistenten: je Aktie einen Eintrag, alles andere wie im Formular eingestellt. „marke“ findet die Einträge später wieder.
  window.trAnstellen = {
    bereit: () => { if (S?.koennen) aufbauen(); return !!schlange; },
    dazu(papiere, { takt, jahre, marke }) {
      const vorher = [T.papiere, T.takt, T.jahre];
      let drin = 0;
      try {
        for (const p of papiere) {
          [T.papiere, T.takt, T.jahre] = [[p], takt, jahre];
          const q = anfrage(false);
          if (kann('seeds')) q.body.seed = seedWert() || String(1 + Math.floor(Math.random() * 900000));
          if (schlange.dazu({ name: p.name, anfrage: q, marke, text: `Training, Takt ${(TAKTE.find(x => x[0] === takt) || [])[1] || taktName(takt)}, ${nf(0, 1).format(jahre)} Jahre, vom Assistenten` }, true) === false) break;
          drin++;
        }
      } finally { [T.papiere, T.takt, T.jahre] = vorher; }
      return drin;
    },
  };

  /// true, wenn alles in der Schlange steht. „still“ lässt die Einzelmeldungen weg.
  function anstellen(auto, still = false) {
    if (!erstes()) { toast('Bitte ein Wertpapier wählen', '', 'err'); return false; }
    const q = anfrage(auto), b = q.body;
    const takt = q.auto && b.takte ? 'Takt wird gesucht' : 'Takt ' + ((TAKTE.find(x => x[0] === b.takt) || [])[1] || taktName(b.takt));
    // Mehrere Seeds: fortlaufende Zahlen, denn benachbarte Seeds suchen in verschiedenen Gebieten.
    const zahl = $('#trSeedZahl') ? Math.min(24, Math.max(1, Math.round(parseNum($('#trSeedZahl').value) || 1))) : 1;
    if (seedWert() && !/^\d{1,9}(-\d{1,5})?$/.test(seedWert())) { toast('Der Seed muss eine Zahl sein', 'Zum Beispiel 4711', 'err'); return false; }
    const erster = parseInt(seedWert(), 10) || 1 + Math.floor(Math.random() * 900000);
    for (let i = 0; i < zahl; i++) {
      const seed = zahl === 1 && seedWert() ? seedWert() : String(erster + i);
      const qi = kann('seeds') ? { ...q, body: { ...b, seed } } : q;
      if (schlange.dazu({ name: T.papiere.map(x => x.name).join(', '), anfrage: qi,
      text: [auto ? 'Automatik' : 'Training', takt, `${nf(0, 1).format(b.jahre)} Jahre`, `${b.stufen} Stufen`,
        ...(auto ? [] : [`Notbremse ${nf(0, 1).format(b.verlust)} %`]),
        ...(b.runden ? [`${nf(0).format(b.runden)} Runden`] : []),
        ...(b.grundstock > 0 ? [`Grundstock ${nf(0, 1).format(b.grundstock)} %`] : []),
        ...(kann('seeds') ? [`Seed ${seed}`] : [])].join(' · ') }, still) === false) return false;
    }
    return true;
  }

  async function starten() {
    if (belegt()) return false;
    if (!erstes()) { toast('Bitte ein Wertpapier wählen', '', 'err'); return false; }
    if (mehrere()) return await korbStarten();
    T.laeuft = true;
    let fertig = false;
    $('#trStart2').disabled = true;
    // Alte Tafeln weg, ehe die neue Rechnung anläuft – sonst stehen Meldungen des letzten Laufs
    // über dem neuen Ergebnis.
    if ($('#trAnalyseErgebnis')) $('#trAnalyseErgebnis').innerHTML = '';
    balkenAn('#trErgebnis', `Das Training läuft – es sucht `
      + 'so lange, bis eine Einstellung das Halten im Lernteil schlägt, und schärft dort weiter nach. Das kann einige Minuten dauern.');
    try {
      const q = anfrage(false);
      const r = await api.post(q.pfad, q.body);
      T.ergebnis = r;
      zeigen(r);
      zumErgebnis();
      verlaufMerken(r, false);
      fertig = true;
    } catch (e) {
      $('#trErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
    } finally {
      balkenAus();
      T.laeuft = false;
      $('#trStart2').disabled = false;
    }
    return fertig;
  }

  /* ───────── Korb: mehrere Wertpapiere auf einmal ─────────
     Der Server (Services/Boerse/BoersenSpielKorb.cs) gibt jedem Papier seinen eigenen Q-Lerner und
     probiert darüber vier Umschichtungs-Regeln aus: getrennte Töpfe, gemeinsame Kasse, gemeinsame
     Kasse nach Ruhe gewichtet, und „nur der Stärkste“. Die beste aus dem Lernteil läuft einmal über
     den Prüfteil. Hier wird nur angezeigt. */
  async function korbStarten() {
    T.laeuft = true;
    $('#trStart2').disabled = true;
    $('#trAnalyseErgebnis').innerHTML = '';
    balkenAn('#trErgebnis', `Das Korb-Training läuft: ${T.papiere.length} Kursverläufe werden geholt `
      + 'und ausgemessen, jedes Papier bekommt seinen Lerner, danach treten vier Umschichtungs-Regeln '
      + `gegeneinander an. Es sucht, bis eine Einstellung das Halten im Lernteil schlägt, und schärft dort weiter nach. Das kann einige Minuten dauern.`);
    try {
      const q = anfrage(false);
      const r = await api.post(q.pfad, q.body);
      T.korb = r;
      korbZeigen(r);
      zumErgebnis();
      verlaufMerken(r, true);
      return true;
    } catch (e) {
      $('#trErgebnis').innerHTML = `<div class="panel"><p class="neg">${esc(e.message)}</p></div>`;
      return false;
    } finally {
      balkenAus();
      T.laeuft = false;
      $('#trStart2').disabled = false;
    }
  }

  /// Grundstock und Lerner getrennt: Sonst sähe man nicht, wer das Ergebnis getragen hat.
  function grundstockBlock(r) {
    const g = r.grundstock;
    if (!g) return '';
    const p = g.pruefung, l = g.lern, d = p.lernerErtrag - p.kernErtrag;
    const zeile = (name, geld, a, b, c) => `<tr><td><b>${name}</b></td><td class="r">${money(geld, r.waehrung)}</td>
      <td class="r ${klasse(a)}">${proz(a)}</td><td class="r ${klasse(b)}"><b>${proz(b)}</b></td><td class="r">${money(c, r.waehrung)}</td></tr>`;
    return `<h3 class="probe-h3">Grundstock und Lerner getrennt</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th></th><th class="r">Geld am Anfang</th><th class="r">Lernteil</th><th class="r">Prüfteil</th><th class="r">Prüfteil, am Ende</th></tr>
        ${zeile(`Grundstock (${nf(0, 1).format(g.prozent)} %), gekauft und liegen gelassen`, g.geld, l.kernErtrag, p.kernErtrag, p.kernEnde)}
        ${zeile('Lerner', g.lerner, l.lernerErtrag, p.lernerErtrag, p.lernerEnde)}
        ${zeile('Zusammen', r.start, r.lern.ertrag, r.pruefung.ertrag, r.pruefung.endwert)}
      </table></div>
      <p class="${d > 0.5 ? 'pos' : d < -0.5 ? 'neg' : 'muted'}" style="font-weight:600;margin:8px 0 4px">${d > 0.5
        ? `Der Lerner war im Prüfteil ${p1(d)} Punkte besser als der Grundstock.`
        : d < -0.5 ? `Der Lerner war im Prüfteil ${p1(-d)} Punkte schlechter als der Grundstock. Mit mehr Grundstock wäre mehr herausgekommen.`
        : 'Lerner und Grundstock lagen im Prüfteil gleichauf.'}</p>
      <small class="hint">Handel, Gebühren, „Im Markt“ und alle Tabellen weiter unten betreffen nur den Lerner. Für den Grundstock
        kamen einmalig ${money(g.gebuehren, r.waehrung)} Kaufgebühr dazu, sie ist in den Zahlen schon abgezogen.</small>`;
  }

  function korbZeigen(r) {
    const namen = r.papiere.map(x => x.name || x.symbol);
    const um = a => karte('Im Markt', p1(a.imMarkt) + ' %',
      a.imMarkt < 25 ? 'der Takte – der Rest lag in bar' : 'der Takte lag etwas im Depot',
      a.imMarkt < 25 ? 'neg' : '')
      + karte('Umgeschichtet', nf(0).format(a.umschichtungen),
        a.umschichtungen
          ? `zusammen ${money(a.umgeschichtet, r.waehrung)} aus einem Papier in ein anderes`
          : 'kein Geld von einem Papier ins andere')
      + (a.abgeschmolzen
        ? karte('Übergewicht abgeschmolzen', nf(0).format(a.abgeschmolzen),
          'zu groß gewordenes Papier zurechtgerückt')
        : '');
    $('#trErgebnis').innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Korb-Ergebnis: ${r.papiere.length} Wertpapiere</h2>
        <span class="muted">Takt ${esc(r.taktName)} · ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>
      <p class="muted" style="margin:0 0 12px">${namen.map(x => esc(x)).join(' · ')}</p>
      ${window.tendenz.zeile('korb', r.papiere.map(x => ({ symbol: x.symbol, von: r.von, bis: r.bis })))}

      ${r.hinweis ? `<p class="muted" style="margin:0 0 12px"><b>Zu Zeitraum und Takt:</b> ${esc(r.hinweis)}</p>` : ''}

      ${abschnitt('Prüfteil – diese Zahl zählt', r.pruefung, r,
        `Die letzten ${nf(0).format(r.taktePruefen)} Takte. Hier lief <b>nur</b> die ausgesuchte Umschichtung mit den
         ausgesuchten Lernern, einmal, auf einem Abschnitt, den keine Auswahl gesehen hat.`, um(r.pruefung))}

      ${abschnitt('Lernteil – hier wurde ausgesucht', r.lern, r,
        `Die ersten ${nf(0).format(r.takteLernen)} gemeinsamen Takte (je ${esc(r.taktName)}). Auf diesem Abschnitt
         wurden sowohl die Einstellung jedes Lerners als auch die Umschichtung ausgesucht – diese Zahl ist deshalb
         <b>doppelt geschönt</b>.`, um(r.lern))}

      ${window.handelsbild.platz(r.diagramm, 'trHandelsbild')}

      <div id="trVerlaufPlatz"></div>

      ${grundstockBlock(r)}

      ${r.warnung ? `<p class="neg klapp-halt" style="font-weight:600">⚠ ${esc(r.warnung)}</p>` : ''}
    <!-- Die Erklärungen stehen bewusst UNTER den Zahlen: Wer das Ergebnis sucht, soll es sofort sehen. -->
      <div class="probe-kopf">
        <b>Gewählt wurde die Umschichtung „${esc(r.gewaehlt.name)}“</b> – ${esc(r.gewaehlt.erklaerung)}<br>
        Startguthaben ${money(r.start, r.waehrung)}, davon höchstens ${money(r.einsatz, r.waehrung)} ${r.grundstock ? 'für den Lerner' : 'im Markt'},
        ${r.stufen} Stufen je Papier, Notbremse ${esc(r.bremse ? r.bremse.name : p1(r.verlust) + ' % unter dem Einstand')}${
          r.verkaufAnteil < 100 ? `, Verkauf von je ${p1(r.verkaufAnteil)} % des Bestands` : ''}${
          r.freudeFest ? `. <b>Kauffreude ${nf(0).format(r.kaufFreude)}</b>, von dir fest eingestellt` : r.kaufFreude > 0 ? `. <b>Kauffreude ${nf(0).format(r.kaufFreude)}</b> – eine Übersteuerung des
          Lerners; sie hat sich in der Suche gegen „aus“ durchgesetzt, und zwar deutlich: Bei Gleichstand
          hätte „aus“ gewonnen` : '. <b>Kauffreude aus</b> – durchprobiert wurden auch höhere Werte bis 100, keiner war besser'}.
      </div>

      ${quoteBlock(r)}
      ${auswahlBlock(r)}
      ${weitblickBlock(r)}
      ${bremsBlock(r)}
      ${sturmBlock(r)}
      ${haltenBlock(r)}
      ${mitnahmeBlock(r)}
      ${kaufSatzBlock(r)}
      ${stufenBlock(r)}
      ${rasterBlock(r)}


      ${(r.punkte || []).length > 2 ? `<h3 class="probe-h3">Der Korb im Prüfteil</h3>
        <p class="muted" style="margin:-6px 0 8px">Der zusammengezählte Wert aller Papiere und des Geldes, das
          gerade nicht im Markt steht.</p>
        <div class="chart" id="trKorbChart" style="height:240px"></div>` : ''}

      <h3 class="probe-h3">Die Umschichtungen im Vergleich (Lernteil)</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Umschichtung</th><th class="r">Ertrag</th><th class="r">im Markt</th>
          <th class="r">Rückschlag</th><th class="r">Handel</th><th class="r">umgeschichtet</th></tr>
        ${r.strategien.map(x => `<tr${x.gewaehlt ? ' class="gewaehlt"' : ''}${
          x.ausserKonkurrenz ? ' style="opacity:.6"' : ''}>
          <td><b>${esc(x.name)}</b>${x.gewaehlt ? ' ✓' : ''}${
            x.ausserKonkurrenz ? ' <span class="muted">(außer Konkurrenz)</span>' : ''
          }<br><span class="muted">${esc(x.erklaerung)}</span></td>
          <td class="r ${klasse(x.ertrag)}">${proz(x.ertrag)}</td>
          <td class="r ${x.imMarkt < 25 ? 'neg' : ''}">${p1(x.imMarkt)} %<br>
            <span class="muted">der Zeit</span></td>
          <td class="r">${p1(x.rueckschlag)} %</td>
          <td class="r">${nf(0).format(x.handel)}</td>
          <td class="r">${nf(0).format(x.umschichtungen)}
            ${x.umgeschichtet ? `<br><span class="muted">${money(x.umgeschichtet, r.waehrung)}</span>` : ''}
            ${x.abgeschmolzen ? `<br><span class="muted">${nf(0).format(x.abgeschmolzen)}× abgeschmolzen</span>` : ''}
          </td></tr>`).join('')}
      </table></div>
      <small class="hint" style="display:block;margin-bottom:8px"><b>Umgeschichtet</b> zählt jeden Kauf,
        der ganz oder zum Teil aus Geld bezahlt wurde, das beim Verkauf eines <i>anderen</i> Papiers frei
        geworden ist – bei der gemeinsamen Kasse passiert das Umschichten nämlich nicht beim Verkauf,
        sondern erst beim nächsten Kauf. „Abgeschmolzen“ heißt: Ein Papier war über seinen Höchstanteil
        hinausgewachsen und wurde auf ihn zurückgestutzt. Bei „Jedem sein Topf“ steht hier immer eine
        Null – dort bleibt das Geld bei seinem Papier, das ist ja der Vergleichsmaßstab.</small>
      ${r.strategien.some(x => x.ausserKonkurrenz) ? `<small class="hint" style="display:block;margin-bottom:8px">
        <b>„Außer Konkurrenz“</b> heißt: steht nur zum Vergleich da und kann nicht gewinnen. Das gilt
        immer für „Nur der Stärkste“, weil dort alles in einem Papier steckt, und für jede Umschichtung, die weniger
        als halb so oft im Markt lag wie die fleißigste. Solche Zahlen schwanken am stärksten: Im Lernteil liegen
        sie deshalb oft vorn, im Prüfteil fallen sie durch.</small>` : ''}
      <small class="hint"><b>„Im Markt“ ist die wichtigste Spalte.</b> Sie sagt, in wie vielen Takten überhaupt
        etwas im Depot lag. Eine Regel, die meist in bar liegt, kann weder gewinnen noch verlieren – in einem
        fallenden Abschnitt gewinnt sie trotzdem, weil Nichtstun dort am wenigsten kostet. Liegen alle Regeln
        niedrig, wollten die <i>Lerner</i> kaum kaufen; dann hilft kein Umschichten, sondern ein gröberer Takt
        oder ein anderes Wertpapier. Liegen die Zeilen dicht beieinander, ist die Wahl zwischen ihnen Zufall.</small>

      <h3 class="probe-h3">Was die einzelnen Papiere beigetragen haben (Prüfteil)</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Wertpapier</th><th>Gefundene Einstellung</th><th class="r">Beitrag</th>
          <th class="r">im Depot</th><th class="r">Schwankung</th><th class="r">Vorschlag Notbremse</th></tr>
        ${r.papiere.map(x => `<tr>
          <td><b>${esc(x.name || x.symbol)}</b><br><span class="muted">${esc(x.symbol)}</span></td>
          <td>${x.einstellung.abgeleitet ? '★ ' : ''}${esc(x.einstellung.name)}<br>
            <span class="muted">Lernfenster ${nf(0).format(x.einstellung.lernfenster)} Takte,
            ${nf(0).format(x.einstellung.episoden)} Durchgänge${x.einstellung.weitblick
              ? ' · Weitblick ' + nf(0).format(x.einstellung.weitblick) : ''}</span></td>
          <td class="r ${klasse(x.beitrag)}">${signed(x.beitrag, v => money(v, r.waehrung))}</td>
          <td class="r">${p1(x.haltAnteil)} %<br><span class="muted">der Zeit</span></td>
          <td class="r">${x.analyse?.schwankungJahr ? nf(0).format(x.analyse.schwankungJahr) + ' %' : '–'}<br>
            <span class="muted">im Jahr</span></td>
          <td class="r">${x.analyse?.verlust ? p1(x.analyse.verlust) + ' %' : '–'}</td></tr>`).join('')}
      </table></div>
      <small class="hint">★ heißt: Lernfenster aus dem Kursverlauf dieses Papiers abgeleitet. Der Beitrag ist
        das, was dieses Papier im Prüfteil eingebracht oder gekostet hat – Gebühren eingerechnet. Die Spalte
        „Vorschlag Notbremse“ zeigt, welche Verlustgrenze zu <i>diesem</i> Papier passen würde; gehandelt wurde
        mit deiner einen Grenze von ${p1(r.verlust)} % für alle.${r.grundstock ? ' Der Grundstock ist hier nicht enthalten.' : ''}</small>

      ${r.papiere.some(x => x.analyse?.takte) ? `<details class="lernbox" style="margin-top:14px">
        <summary><b>Was die Kurse sagen</b> – jedes Papier einzeln ausgemessen</summary>
        ${r.papiere.filter(x => x.analyse?.takte).map(x => `<h3 class="probe-h3">${esc(x.name || x.symbol)}</h3>
          ${analyseBlock(x.analyse, false)}`).join('')}
      </details>` : ''}

      <h3 class="probe-h3">Was du damit anfangen kannst</h3>
      <p class="muted" style="margin:-6px 0 10px">Ein Korb lässt sich <b>nicht</b> als ein Agent anlegen: Im Spiel
        gehört jeder Agent zu genau einem Wertpapier. Was du übernehmen kannst, ist die gefundene Einstellung je
        Papier – lege für jedes einen eigenen Agenten an. Die Umschichtung selbst bleibt deine Entscheidung; das
        Ergebnis sagt dir, ob sie sich bei diesen Papieren überhaupt gelohnt hätte. Am ehrlichsten liest du die
        Tabelle so: Erst schauen, ob der Prüfteil „nur halten“ geschlagen hat, dann erst auf den Ertrag.</p>
      ${r.grundstock ? `<p class="muted" style="margin:0 0 10px"><b>Der Grundstock geht nicht mit in den Fonds.</b> Ein Fonds besteht aus Agenten,
        und die handeln. Er bekommt deshalb nur das Geld und die Zahlen des Lerners (${money(r.grundstock.lerner, r.waehrung)}). Den Grundstock
        kaufst du selbst: ${money(r.grundstock.geld / r.papiere.length, r.waehrung)} je Wertpapier, danach liegen lassen.</p>` : ''}
      <div class="btns">
        ${kann('fonds') ? '<button class="btn" id="trKorbFonds">Als Fonds aufheben</button>' : ''}
        ${kann('fonds') && kann('fondskaufen') && r.takt === TAKT_UEBERNEHMBAR
          ? '<button class="btn" id="trKorbFondsAgenten">Aufheben und Agenten anlegen</button>' : ''}
        ${window.vorlagen?.moeglich() ? '<button class="btn ghost" id="trKorbVorlage">Als Vorlage speichern</button>' : ''}
      </div>
      <small class="hint">„Als Fonds aufheben“ legt das Ergebnis durchnummeriert im Reiter <b>Fonds</b> ab –
        mit allen Zahlen, zum Vergleichen. <b>„Aufheben und Agenten anlegen“</b> tut dasselbe und bringt dich
        gleich zum Kaufbogen dieses Fonds: Dort legst du Betrag, Handelsart und die Kaufspanne fest, und erst
        dein Druck auf „Fonds kaufen“ legt für jedes Papier einen Agenten an. Geld wird also nicht von diesem
        Knopf ausgegeben.${r.takt !== TAKT_UEBERNEHMBAR ? ` Dieses Ergebnis ist im Takt „${esc(r.taktName || r.takt)}“
        gerechnet – daraus lassen sich keine Agenten anlegen, denn ein Agent im Spiel schaut einmal am Tag
        nach. Dafür brauchst du einen Lauf im Tagestakt.` : ''} Die <b>Vorlage</b> hält
        dagegen nur die Einstellungen fest, damit du denselben Korb neu rechnen kannst.</small>
    </div>`;

    klappbar($('#trErgebnis > .panel'));
    window.handelsbild.zeigen($('#trHandelsbild'), r.diagramm, { waehrung: r.waehrung, grundstock: !!r.grundstock });
    const el = $('#trKorbChart');
    // Zugeklappt hat das Bild keine Breite, dann wird es beim Aufklappen gezeichnet.
    const korbBild = () => {
      if (!el?.clientWidth) return;
      lineChart(el, (r.punkte || []).map(pt => [pt[0], pt[1]]), {
        ref: r.start,
        fmtY: (v, d) => nf(Math.min(d, 2), Math.min(d, 2)).format(v) + ' ' + cs(r.waehrung),
        empty: 'Keine Punkte',
      });
    };
    korbBild();
    el?.closest('details')?.addEventListener('toggle', korbBild);
    if ($('#trKorbFonds')) $('#trKorbFonds').onclick = () => fondsAufheben(true);
    if ($('#trKorbFondsAgenten')) $('#trKorbFondsAgenten').onclick = () => fondsAufheben(true, true);
    if ($('#trKorbVorlage')) {
      $('#trKorbVorlage').onclick = () => window.vorlagen.speichern('tr',
        { notiz: `Korb aus ${r.papiere.length} Papieren, Umschichtung „${r.gewaehlt.name}“: `
            + `Prüfteil ${proz(r.pruefung.ertrag)}, nur halten ${proz(r.pruefung.haltenErtrag)}` });
    }
  }

  const karte = (titel, wert, unten, cls = '') =>
    `<div class="probe-karte"><div class="t">${esc(titel)}</div><div class="v ${cls}">${wert}</div>
     <div class="sub">${unten}</div></div>`;

  /* Welche Zahl die Handelsquote bestimmt: die Zahl der AUSFÜHRUNGEN, also Käufe plus Verkäufe.
     Jede einzelne kostet Gebühr. „Umgeschichtet“ beim Korb ist keine zusätzliche Gebühr, sondern
     eine Teilmenge der Käufe – nämlich die, die aus dem Geld eines Verkaufs bezahlt wurden.
     Die Quote je 100 Takte macht zwei Läufe erst vergleichbar: 698 Handel sagen allein nichts. */
  /* Wieso handelt er so selten?

     Die häufigste Antwort steht nicht in den Gebühren, sondern in den Lagen: Der Lerner kennt 180
     Marktlagen, hat beim Lernen aber nur die gesehen, die im Lernteil vorkamen. Eine Lage ohne
     Erfahrung zählt für ihn weder als Kauf- noch als Verkaufssignal – er tut dann nichts, nicht
     weil Nichtstun sich gelohnt hätte, sondern weil er keine Meinung hat. Im Prüfteil ist dieser
     Anteil oft viel höher als im Lernteil, und genau das erklärt den Einbruch der Handelszahl. */
  function wenigHandelSatz(a) {
    if (!a.takte) return '';
    const anteil = a.unbekanntAnteil || 0;
    const wenig = a.quote < 8;
    if (anteil < 15 && !wenig) return '';
    const teile = [];
    if (anteil >= 15) teile.push(`In <b>${p1(anteil)} %</b> der Takte
      (${nf(0).format(a.unbekannt)} von ${nf(0).format(a.takte)}) stand der Markt in einer Lage, die
      beim Lernen <b>nie vorkam</b>. Dort tut er nichts – nicht weil Abwarten sich gelohnt hätte,
      sondern weil er zu dieser Lage keine Erfahrung hat. Eine unbekannte Lage zählt weder als
      Kauf- noch als Verkaufssignal.`);
    if (wenig && anteil < 15) teile.push(`Die Handelszahl ist niedrig, aber nicht aus Ratlosigkeit:
      Nur ${p1(anteil)} % der Takte lagen in einer Lage ohne Erfahrung. Er wollte schlicht nicht
      handeln.`);
    if (wenig) teile.push(`Dazu kommt die Mechanik: Bei <b>einer</b> Stufe gibt es je Runde genau
      einen Kauf, und ein Verkaufsanteil unter 100 % braucht mehrere Verkäufe, um ganz
      herauszukommen. „1 Kauf, 2 Verkäufe“ ist dann eine einzige vollständige Runde.`);
    if (anteil >= 15) teile.push(`Dagegen hilft: ein <b>längerer Zeitraum</b> (mehr Lagen werden
      gelernt), ein <b>gröberer Takt</b>, oder eine <b>kleinere Rasterweite</b> – die fasst mehr
      Marktzustände zu derselben Lage zusammen, sodass weniger davon unbekannt bleiben.`);
    return `<p class="muted" style="margin:8px 0 0"><b>Wieso so wenige Handel?</b>
      ${teile.join(' ')}</p>`;
  }

  function gebuehrenSatz(a, r) {
    if (!a.takte || !(a.kaeufe + a.verkaeufe)) return '';
    const anteil = a.gebuehrenAnteil || 0;
    return `<p class="muted" style="margin:8px 0 0"><b>Deine Handelsquote</b> ist die Zahl der
      <b>Ausführungen</b> – Käufe plus Verkäufe, denn jede einzelne kostet Gebühr. Hier
      ${nf(0).format(a.kaeufe + a.verkaeufe)} auf ${nf(0).format(a.takte)} Takte, also
      ${p1(a.quote)} je 100 Takte. ${a.umschichtungen !== undefined ? `„Umgeschichtet“ ist <b>keine</b> zusätzliche Gebühr,
      sondern eine Teilmenge der Käufe: die, die aus dem Geld eines Verkaufs bezahlt wurden. ` : ''}
      Zusammen sind ${money(a.gebuehren, r.waehrung)} an Gebühren geflossen, das sind
      <b>${p2(anteil)} %</b> deines Startguthabens${anteil >= 20
        ? ` – <b class="neg">das ist der eigentliche Gegner dieses Laufs.</b> Bei dieser Quote muss die
          Regel erst ${p2(anteil)} % verdienen, bevor überhaupt etwas übrig bleibt`
        : anteil >= 5 ? ' – spürbar, aber nicht beherrschend' : ' – vernachlässigbar'}.
      ${anteil >= 5 ? `Die Stellschrauben dagegen, von der stärksten zur schwächsten:
        <b>ein gröberer Takt</b> (Feld „Takt“, oder „Takte suchen“ – er halbiert die Quote
        schlagartig), <b>die Mindesthaltedauer</b>, <b>weniger Stufen</b> (jede Stufe ist ein
        eigener Kauf) und <b>Kauffreude auf aus</b>. Alle vier werden mitgesucht.` : ''}</p>`;
  }

  /* Das Urteil über den Prüfteil. Es wird oft falsch gefällt, und zwar in beide Richtungen:
     Eine negative Zahl ist kein Versagen, wenn der Markt gefallen ist – und eine positive ist
     kein Erfolg, wenn Nichtstun mehr gebracht hätte. Die einzige ehrliche Messlatte ist
     „nur halten“ über denselben Abschnitt. */
  function urteil(a) {
    if (!a || a.ertrag == null || a.haltenErtrag == null) return '';
    const d = a.ertrag - a.haltenErtrag;
    const schlaegtHalten = d > 0.5;
    if (a.ertrag < 0 && schlaegtHalten) {
      return `<p class="pos" style="font-weight:600;margin:10px 0 0">Minus, aber besser als
        Nichtstun: Der Markt ist in diesem Abschnitt um ${p1(Math.abs(a.haltenErtrag))} %
        <b>gefallen</b>, dein Lerner hat ${p1(Math.abs(a.ertrag))} % verloren und damit
        ${p1(d)} Punkte besser abgeschnitten als einfach halten. <b>Das ist ein Erfolg</b> – in
        einem fallenden Markt ist weniger zu verlieren die ganze Aufgabe.</p>`;
    }
    if (a.ertrag < 0) {
      return `<p class="neg" style="font-weight:600;margin:10px 0 0">Minus, und Nichtstun wäre
        besser gewesen: Halten hätte ${proz(a.haltenErtrag)} ergeben, dein Lerner
        ${proz(a.ertrag)} – also ${p1(Math.abs(d))} Punkte schlechter. <b>Diese Einstellung
        taugt nicht.</b> Nimm sie nicht in Betrieb; rechne lieber einen anderen Zeitraum oder
        einen gröberen Takt.</p>`;
    }
    if (!schlaegtHalten) {
      return `<p class="neg" style="font-weight:600;margin:10px 0 0">Plus, aber Nichtstun wäre
        besser gewesen: Halten hätte ${proz(a.haltenErtrag)} ergeben. Eine grüne Zahl allein
        sagt nichts – die Messlatte ist immer „nur halten“, und die ist hier gerissen.</p>`;
    }
    return `<p class="pos" style="font-weight:600;margin:10px 0 0">Besser als Nichtstun:
      ${proz(a.ertrag)} gegen ${proz(a.haltenErtrag)} beim bloßen Halten, also ${p1(d)} Punkte
      Vorsprung. <b>Das ist die Zahl, die zählt.</b></p>`;
  }

  /* Jeder Block der Auswertung wird aufklappbar: Kästen (.probe-kopf, beginnen mit einer fetten Überschrift) und alles unter einer
     Zwischenüberschrift (.probe-h3). Welche offen waren, merkt sich der Browser, auch für das nächste Ergebnis. */
  const KLAPP = 'bh-training-klapp', OFFEN = ['Wann wie viel verkauft wurde', 'Was du damit anfangen kannst'];
  function klappbar(kasten) {
    if (!kasten) return;
    let stand = {};
    try { stand = JSON.parse(localStorage.getItem(KLAPP)) || {}; } catch { /* Vorgaben */ }
    const name = t => t.replace(/[★✓]/g, '').replace(/\d[\d.,]*/g, '').split(/[:–„(,]/)[0].replace(/\s+/g, ' ').trim();
    const huelle = (vor, kopf, titel) => {
      const d = document.createElement('details'), s = document.createElement('summary');
      d.className = 'lernbox klapp'; d.dataset.klapp = name(titel); d.open = OFFEN.includes(d.dataset.klapp);
      s.append(...kopf); d.append(s); vor.before(d);
      return d;
    };
    for (const x of kasten.querySelectorAll(':scope > .probe-kopf, :scope > .klapp-text')) {
      const b = x.firstElementChild;
      if (b?.tagName !== 'B') continue;
      huelle(x, [b], b.textContent).append(x);
      const rest = x.firstChild;
      if (rest?.nodeType === 3) rest.data = rest.data.replace(/^\s*[–:]\s*/, '');
      x.style.margin = '0';
    }
    for (const h of kasten.querySelectorAll(':scope > .probe-h3')) {
      const teile = [];
      for (let n = h.nextSibling; n && !(n.nodeType === 1 && n.matches('.probe-h3, details, .btns, .panel, .klapp-halt, #trVerlaufPlatz')); n = n.nextSibling) teile.push(n);
      huelle(h, [...h.childNodes], h.textContent).append(...teile);
      h.remove();
    }
    const alle = [...kasten.querySelectorAll('details.lernbox')];
    for (const d of alle) {
      d.classList.add('klapp');
      const k = d.dataset.klapp ||= name(d.querySelector('summary').textContent);
      if (k in stand) d.open = stand[k];
      d.addEventListener('toggle', () => {
        if (stand[k] === d.open) return;
        // Neu lesen: Das Panel der Automatik führt seinen eigenen Stand
        try { stand = JSON.parse(localStorage.getItem(KLAPP)) || {}; } catch { /* leer */ }
        stand[k] = d.open;
        try { localStorage.setItem(KLAPP, JSON.stringify(stand)); } catch { /* voll */ }
      });
    }
    const leiste = document.createElement('div');
    leiste.className = 'btns klapp-leiste';
    for (const [t, auf] of [['Alles aufklappen', true], ['Alles zuklappen', false]]) {
      const b = document.createElement('button');
      b.type = 'button'; b.className = 'btn ghost small'; b.textContent = t;
      b.onclick = () => alle.forEach(d => { d.open = auf; });
      leiste.append(b);
    }
    kasten.querySelector('.panel-head').after(leiste);
  }

  function abschnitt(titel, a, r, hinweis, extra = '') {
    // „Nur halten“ legt das ganze Startguthaben an. Darf der Lerner weniger einsetzen, kann er in
    // einem steigenden Markt gar nicht mitkommen – das muss dastehen, sonst hält man das für
    // Versagen des Lerners.
    // Beim Korb ist „einsatz“ schon die Summe für alle Papiere, beim einzelnen der Betrag je Stufe.
    const imMarkt = Array.isArray(r.papiere) ? r.einsatz : r.einsatz * r.stufen;
    const wenigerGeld = imMarkt < (r.grundstock ? r.grundstock.lerner : r.start) * 0.999;
    // Gar nicht gehandelt: Dann sind die Karten unten kein Ergebnis, sondern das unangetastete
    // Startguthaben. Ohne diesen Satz liest man „+0,0 %“ als Leistung und den „Unterschied zum
    // Halten“ als Urteil über den Lerner – dabei sagt er nur, wohin der Markt gelaufen ist.
    const nichts = (a.kaeufe || 0) + (a.verkaeufe || 0) === 0;
    const pruef = titel.startsWith('Prüfteil');
    return `<details class="lernbox klapp" data-klapp="${pruef ? 'Prüfteil' : 'Lernteil'}"${pruef ? ' open' : ''}><summary>${esc(titel)}
        <span class="klapp-kurz">${money(r.start, r.waehrung)} → ${money(a.endwert, r.waehrung)} <b class="${klasse(a.ertrag)}">${proz(a.ertrag)}</b> · nur halten ${proz(a.haltenErtrag)}</span></summary>
      ${nichts ? `<p class="neg" style="font-weight:600;margin:-6px 0 10px">
        Hier wurde <b>gar nicht gehandelt</b> – das Geld ${r.grundstock ? 'des Lerners ' : ''}lag den ganzen Abschnitt in bar. Die Zahlen
        unten sind deshalb kein Ergebnis, sondern nur ${r.grundstock ? 'der Grundstock und ' : ''}das unangetastete Startguthaben, und
        „Unterschied zum Halten“ sagt nichts über den Lerner, sondern nur, wohin der Markt gelaufen
        ist.</p>` : ''}
      ${pruef ? urteil(a) : ''}
      <details class="lernbox klapp" data-klapp="Zahlen${pruef ? 'Pruef' : 'Lern'}" open><summary>Die Zahlen im Überblick</summary>
      <div class="probe-karten">
        ${karte('Aus ' + money(r.start, r.waehrung) + ' wurden', money(a.endwert, r.waehrung),
          proz(a.ertrag), klasse(a.ertrag))}
        ${karte('Nur halten hätte ergeben', money(a.halten, r.waehrung), proz(a.haltenErtrag), klasse(a.haltenErtrag))}
        ${karte('Unterschied zum Halten', proz(a.ertrag - a.haltenErtrag), 'Prozentpunkte', klasse(a.ertrag - a.haltenErtrag))}
        ${Number.isFinite(a.gleichViel) ? karte('Gegen gleich viel gehalten', proz(a.ertrag - a.gleichViel), `Im Schnitt waren ${nf(0).format(a.imMarkt * 100)} % des Geldes im Markt. So viel brachte das Kaufen und Verkaufen selbst.`, klasse(a.ertrag - a.gleichViel)) : ''}
        ${karte('Größter Rückschlag', p1(a.rueckschlag) + ' %', 'zwischendurch im Minus')}
        ${karte('Handel', nf(0).format(a.kaeufe + a.verkaeufe), `${a.kaeufe} Käufe, ${a.verkaeufe} Verkäufe`)}
        ${a.takte ? karte('Handelsquote', p1(a.quote) + ' je 100 Takte',
          `${nf(0).format(a.kaeufe + a.verkaeufe)} Ausführungen auf ${nf(0).format(a.takte)} Takte`,
          a.quote >= 20 ? 'neg' : a.quote >= 8 ? '' : 'pos') : ''}
        ${a.gebuehren ? karte('Gebühren', money(a.gebuehren, r.waehrung),
          `${p2(a.gebuehrenAnteil)} % des Startguthabens`,
          a.gebuehrenAnteil >= 20 ? 'neg' : a.gebuehrenAnteil >= 5 ? '' : 'pos') : ''}
        ${a.gebuehren && (a.kaeufe + a.verkaeufe) > 0
          ? karte('Je Ausführung', money(a.gebuehren / (a.kaeufe + a.verkaeufe), r.waehrung),
            'Gebühr im Schnitt') : ''}
        ${a.unbekanntAnteil > 0 ? karte('Lagen ohne Erfahrung',
          p1(a.unbekanntAnteil) + ' %',
          `${nf(0).format(a.unbekannt)} von ${nf(0).format(a.takte)} Takten nie gelernt`,
          a.unbekanntAnteil >= 50 ? 'neg' : a.unbekanntAnteil >= 20 ? '' : 'pos') : ''}
        ${karte('Notbremse gezogen', nf(0).format(a.notbremsen), a.notbremsen ? 'Verlustgrenze hat gegriffen' : 'nie nötig')}
        ${r.pause > 0 ? karte('Pause nach dem Ausstieg', `${nf(0).format(r.pause)} Takte`,
          a.pausiert ? `hat ${nf(0).format(a.pausiert)} Käufe verhindert` : 'hat nie gegriffen') : ''}
        ${extra}
      </div></details>
      <details class="lernbox klapp" data-klapp="Erklaerung${pruef ? 'Pruef' : 'Lern'}"><summary>Erklärung zu diesen Zahlen</summary>
      <p class="muted" style="margin:0 0 10px">${hinweis}${wenigerGeld
        ? ` <b>Zum Vergleich:</b> „Nur halten“ legt das <i>ganze</i> Startguthaben von
          ${money(r.start, r.waehrung)} an, dein Lerner hatte aber nur ${money(imMarkt, r.waehrung)}
          im Markt. Allein dadurch kann er in einem steigenden Markt nicht mitkommen. Seit dem
          25.12.2026 gibt es dafür keine Eingabe mehr – der Einsatz ist immer das volle
          Startguthaben. Bleibt hier trotzdem etwas übrig, lag es daran, dass sich der Betrag nicht
          glatt in ganze Aktien teilen ließ.`
        : ''}</p>
      ${gebuehrenSatz(a, r)}
      ${wenigHandelSatz(a)}</details>
      ${pruef ? haelftenSatz(r) + datenlageBlock(r) + probeBlock(r) + gewichteBlock(r) : ''}</details>`;
  }

  /* Welche Stellschraube den Prüfteil trägt. Gemessen auf der ERSTEN Hälfte des Prüfteils –
     die zweite bleibt das Urteil und wird dafür nie angefasst. */
  /* ───────── Die zwei Nachbeurteilungen (Server: BoersenSpielProbe.cs) ─────────

     Sie stehen NEBEN dem bisherigen Urteil, nicht an seiner Stelle. Der Grund: Erst wenn beide
     nebeneinander stehen, sieht man, wo sie auseinanderlaufen – und genau das ist die Auskunft.
     Ein Lauf, der „schlägt das Halten um 8 Prozentpunkte“ sagt und zugleich „lag im Mittelfeld der
     Zufallshändler“, hat nichts gekonnt; er stand nur zur richtigen Zeit im Markt. Das wäre mit
     nur einer der beiden Zahlen unsichtbar. */
  /* Die Datenlage steht VOR den beiden Nachbeurteilungen, weil sie sie erklärt. Hatte der Lerner
     weniger Beobachtungen als Fächer in seiner Tabelle, dann sind ein glänzender Lernteil und ein
     schwacher Prüfteil keine zwei Befunde, sondern einer – und jede weitere Zahl ist Deutung von
     Rauschen. Wer das erst unten liest, hat oben schon falsche Schlüsse gezogen. */
  function datenlageBlock(r) {
    const d = r.datenlage;
    if (!d) return '';
    const farbe = d.stufe === 'schlecht' ? 'neg' : d.stufe === 'duenn' ? '' : 'pos';
    return `<details class="lernbox klapp" data-klapp="Datenlage" style="border-left:3px solid var(--${
      d.stufe === 'schlecht' ? 'schlecht,#e05555' : d.stufe === 'duenn' ? 'rand,#888' : 'gut,#4caf50'})">
      <summary>Hatte er überhaupt genug Stoff?
        <b class="${farbe}">${nf(1).format(d.jeLage)} Beobachtungen je Marktlage</b></summary>
      <p class="muted" style="margin:0 0 6px">${esc(d.satz)}</p>
      <div class="table-wrap"><table class="tbl">
        <tr><td>Takte im Lernteil</td><td class="r"><b>${nf(0).format(d.lernTakte)}</b></td></tr>
        <tr><td>davon verschiedene Marktlagen gesehen</td>
          <td class="r">${nf(0).format(d.lagen)} <span class="muted">von ${
            nf(0).format(d.moeglich)} möglichen</span></td></tr>
        <tr><td>Beobachtungen je Lage</td>
          <td class="r ${farbe}"><b>${nf(2).format(d.jeLage)}</b></td></tr>
        <tr><td>Takte im Prüfteil</td><td class="r">${nf(0).format(d.pruefTakte)}</td></tr>
      </table></div>
      ${d.stufe !== 'gut' ? `<p class="muted" style="margin:8px 0 0;font-size:.9em">
        <b>Was helfen würde.</b> Für etwa zehn Beobachtungen je Lage bräuchte der Lernteil rund
        <b>${nf(0).format(d.noetig)} Takte</b> statt ${nf(0).format(d.lernTakte)}. Zwei Wege dorthin:
        ein <b>längerer Zeitraum</b> im selben Takt (im Tagestakt heißt das acht bis zehn Jahre), oder
        ein <b>feinerer Takt</b> über kürzere Zeit – eine Stunde über anderthalb Jahre gibt rund
        dreitausend Takte. Achtung, das hängt zusammen: Wer zwei Jahre oder mehr einstellt,
        <b>schließt die feinen Takte automatisch aus</b>, weil der Kursdienst sie nicht so weit
        zurück liefert. Dann bleiben nur Tages- und Wochenkerzen – und genau dort ist der Stoff zu
        dünn. Der dritte Weg ist eine <b>größere Rasterweite</b>: Sie zieht die Lagen breiter, der
        Lerner unterscheidet weniger Fälle und sieht jeden davon öfter.</p>` : ''}
    </details>`;
  }

  function probeBlock(r) {
    const z = r.zufall;
    const gg = r.gebuehrGrenze;
    if (!z && !gg) return '';
    return `<details class="lernbox klapp" data-klapp="Zweite Meinung">
      <summary><b>Zweite Meinung: taugte das Kaufverhalten?</b></summary>
      ${r.grundstock ? '<p class="muted">Hier zählt nur der Lerner, ohne Grundstock.</p>' : ''}
      ${!z
        ? `<p class="muted">Der Lerner war im Prüfteil nie im Markt – es gibt kein Kaufverhalten,
           das sich beurteilen ließe.</p>`
        : z.zuWenig
          ? `<p class="muted"><b>A – Zufallstest nicht gerechnet.</b> ${esc(z.satz)}</p>`
          : zufallTeil(z)}
      ${gg ? gebuehrTeil(gg) : ''}
    </details>`;
  }

  function zufallTeil(z) {
    // Die Farbe richtet sich nach dem p-Wert, nicht nach dem Ertrag: Ein hoher Ertrag mit p = 0,6
    // ist kein guter Lauf, sondern ein glücklicher.
    const farbe = z.pWert <= 0.05 ? 'pos' : z.pWert <= 0.2 ? '' : 'neg';
    return `<p style="margin:0 0 8px"><b>A – Gegen ${nf(0).format(z.proben)} Zufallshändler mit
      genau derselben Marktzeit.</b> Sie kaufen ${nf(0).format(z.segmente)}-mal wie er, halten
      Spanne für Spanne gleich lang, haben Takt für Takt gleich viel Geld im Markt und zahlen zusammen dieselben Gebühren –
      nur zu gewürfelten Zeitpunkten. Der Lerner stand
      <b>${nf(1).format(z.marktzeit)} %</b> der Zeit im Markt.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th></th><th class="r">Ertrag im Prüfteil</th></tr>
        <tr class="gewaehlt"><td><b>Der Lerner</b></td>
          <td class="r ${klasse(z.agentErtrag)}"><b>${proz(z.agentErtrag)}</b></td></tr>
        <tr><td>Zufall, bester von ${nf(0).format(z.proben)}</td>
          <td class="r ${klasse(z.bestErtrag)}">${proz(z.bestErtrag)}</td></tr>
        <tr><td>Zufall, Mittelwert</td>
          <td class="r ${klasse(z.mittelErtrag)}">${proz(z.mittelErtrag)} <span class="muted">±
            ${nf(2).format(z.streuung)}</span></td></tr>
        <tr><td>Zufall, schlechtester</td>
          <td class="r ${klasse(z.schlechtErtrag)}">${proz(z.schlechtErtrag)}</td></tr>
      </table></div>
      <p style="margin:8px 0 0"><b class="${farbe}">${nf(1).format(z.perzentil)}. Perzentil ·
        p = ${nf(3).format(z.pWert)}</b></p>
      <p class="muted" style="margin:4px 0 0">${esc(z.urteil)}</p>
      <p class="muted" style="margin:6px 0 0;font-size:.9em">Gewürfelt wird hier nicht die
        Handelsrichtung, sondern die <b>Reihenfolge der Zeitabschnitte</b>. Das ist Absicht: Die
        einfachere Bauart ist bei einem Lerner, der nur kaufen und verkaufen kann, nachweislich
        blind – in einem steigenden Markt bleibt der Trend in der Mischung erhalten, und der Test
        bescheinigt Können, wo keines ist. So frisst der Zufallshändler denselben Trend wie der
        Lerner, und übrig bleibt nur der Unterschied in den Zeitpunkten. Der Würfel hat einen
        festen Startwert: Derselbe Lauf gibt dasselbe Urteil, damit man nicht so lange neu rechnen
        kann, bis es gefällt.</p>`;
  }

  function gebuehrTeil(gg) {
    const p = gg.punkte || [];
    return `<p style="margin:14px 0 8px"><b>B – Wo kippt es wegen der Gebühren?</b>
      Derselbe Prüfteil, derselbe Lerner, dieselben Entscheidungen – nur die Gebühr je Handel wird
      verändert. Du zahlst gerade <b>${nf(2).format(gg.echteGebuehr)}</b> je Handel.</p>
      ${gg.traegtNie
        ? '<p class="neg" style="margin:0 0 8px"><b>Schon bei kostenlosem Handel liegt er hinten.</b> '
          + 'An den Gebühren liegt es hier also nicht – die Regel selbst trägt nicht.</p>'
        : gg.traegtImmer
          ? '<p class="pos" style="margin:0 0 8px"><b>Der Vorsprung trägt bis 50 je Handel.</b> '
            + 'Gebühren sind bei dieser Einstellung kein Thema.</p>'
          : gg.grenze !== null && gg.grenze !== undefined
            ? `<p style="margin:0 0 8px"><b class="${gg.grenze > gg.echteGebuehr ? 'pos' : 'neg'}"
                >Die Schmerzgrenze liegt bei ${nf(2).format(gg.grenze)} je Handel.</b> ${
                gg.grenze > gg.echteGebuehr
                  ? `Du zahlst ${nf(2).format(gg.echteGebuehr)} – der Vorsprung hält, aber du weißt
                     jetzt, wie viel Luft bleibt.`
                  : `Du zahlst ${nf(2).format(gg.echteGebuehr)}, also mehr. <b>Der Vorsprung ist von
                     den Gebühren aufgezehrt</b>, nicht von der Regel.`}</p>`
            : ''}
      <div class="table-wrap"><table class="tbl">
        <tr><th class="r">Gebühr je Handel</th><th class="r">Lerner</th><th class="r">Nur halten</th>
          <th class="r">Vorsprung</th></tr>
        ${p.map(x => `<tr${Math.abs(x.gebuehr - gg.echteGebuehr) < 0.01 ? ' class="gewaehlt"' : ''}>
          <td class="r">${nf(2).format(x.gebuehr)}${
            Math.abs(x.gebuehr - gg.echteGebuehr) < 0.01 ? ' <b>← deine</b>' : ''}</td>
          <td class="r ${klasse(x.ertrag)}">${proz(x.ertrag)}</td>
          <td class="r muted">${proz(x.halten)}</td>
          <td class="r ${klasse(x.vorsprung)}"><b>${proz(x.vorsprung)}</b></td></tr>`).join('')}
      </table></div>
      <small class="hint">Der Lerner wird dabei <b>nicht neu gelernt</b>. Seine Tabellen sind unter
        deiner echten Gebühr entstanden und bleiben, wie sie sind. Die Frage lautet „was kostet
        dieses Verhalten bei anderen Gebühren“ – nicht „wie verhielte er sich, wenn Handeln
        billiger wäre“. Das wäre eine andere Rechnung, und eine viel teurere.</small>`;
  }

  function gewichteBlock(r) {
    const gw = r && r.gewichte;
    if (!gw || !gw.length) return '';
    const z = x => `${x >= 0 ? '+' : ''}${nf(2).format(x)}`;
    const staerkste = Math.abs(gw[0].gewicht);
    return `<details class="lernbox" style="margin-top:8px">
      <summary><b>Welche Stellschraube den Prüfteil trägt</b> – die ${nf(0).format(gw[0].n)} besten
        Einstellungen auf der ersten Hälfte des Prüfteils nachgerechnet</summary>
      <p class="muted" style="margin-top:0">Jede Zeile teilt diese ${nf(0).format(gw[0].n)}
        Einstellungen am Mittelwert der betreffenden Schraube: die mit dem größeren Wert gegen die
        mit dem kleineren. <b>Gewicht</b> ist der Unterschied der beiden Durchschnitte in
        Prozentpunkten – positiv heißt: mehr davon war besser.</p>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Stellschraube</th><th class="r">kleinere Hälfte</th><th class="r">größere Hälfte</th>
          <th class="r">Gewicht</th></tr>
        ${gw.map(x => `<tr${Math.abs(x.gewicht) === staerkste ? ' style="font-weight:600"' : ''}>
          <td>${esc(x.name)}</td>
          <td class="r ${klasse(x.klein)}">${z(x.klein)} %</td>
          <td class="r ${klasse(x.gross)}">${z(x.gross)} %</td>
          <td class="r ${klasse(x.gewicht)}">${z(x.gewicht)}</td></tr>`).join('')}
      </table></div>
      <p class="muted"><b>Das ist kein Rezept, sondern eine Rangfolge.</b> Es sind
        ${nf(0).format(gw[0].n)} Punkte; Unterschiede von ein, zwei Punkten entstehen dabei
        ständig von selbst. Brauchbar ist die Reihenfolge – welche Schraube überhaupt etwas
        bewegt –, nicht der Zahlenwert. Stehen alle Gewichte nahe null, liegt es an keiner
        einzelnen Schraube, sondern am Papier, am Takt oder am Zeitraum; dann hilft kein
        Nachstellen, sondern ein anderer Lauf.</p>
      <p class="muted"><b>Warum nicht auf dem ganzen Prüfteil?</b> Weil er dann keiner mehr wäre.
        Wer alle Einstellungen auf der Zahl nachrechnet, die hinterher das Urteil sein soll, hat
        sie verbraucht. Deshalb läuft das hier auf der ersten Hälfte, und das Urteil oben steht
        auf der zweiten, die davon nichts gesehen hat.</p>
    </details>`;
  }

  /* Die beiden Hälften des Prüfteils nebeneinander. Das ist die ehrlichste Auskunft im ganzen
     Bericht: Zwei Hälften desselben Prüfteils, dieselbe Einstellung – wenn die auseinanderlaufen,
     hängt das Ergebnis am Zeitraum und nicht an der Einstellung. */
  function haelftenSatz(r) {
    const h = r && r.haelften;
    if (!h) return '';
    const kl = x => x >= 0 ? 'pos' : 'neg';
    const z = x => `${x >= 0 ? '+' : ''}${nf(2).format(x)} %`;
    let satz;
      satz = h.einig
        ? `Beide Hälften zeigen in dieselbe Richtung – das Ergebnis hängt nicht an einer einzelnen
           Stelle im Kursverlauf.`
        : `<b>Die beiden Hälften widersprechen sich.</b> Dieselbe Einstellung, zwei
           aufeinanderfolgende Zeiträume, zwei verschiedene Vorzeichen: Der Gesamtwert oben ist
           dann eher Zufall als Können.`;
    return `<details class="lernbox klapp" data-klapp="Hälften"><summary>Die beiden Hälften des Prüfteils
        <span class="klapp-kurz"><b class="${kl(h.suchErtrag)}">${z(h.suchErtrag)}</b> und <b class="${kl(h.schlussErtrag)}">${z(h.schlussErtrag)}</b></span></summary>
      ${r.grundstock ? '<p class="muted" style="margin:0 0 8px">Die beiden Hälften des Prüfteils, nur der Lerner ohne Grundstock:</p>' : ''}
      <div class="karten">
        <div class="karte"><span>Erste Hälfte</span>
          <b class="${kl(h.suchErtrag)}">${z(h.suchErtrag)}</b>
          <small>nur halten: ${z(h.suchHalten)} · ${nf(0).format(h.suchTakte)} Takte</small></div>
        <div class="karte"><span>Zweite Hälfte</span>
          <b class="${kl(h.schlussErtrag)}">${z(h.schlussErtrag)}</b>
          <small>nur halten: ${z(h.schlussHalten)} · ${nf(0).format(h.schlussTakte)} Takte</small></div>
      </div>
      <p class="muted" style="margin:8px 0 0">${satz}</p></details>`;
  }

  // Dieselbe Einstellung mit der jeweils anderen Pause – das ist die einzige ehrliche Art zu sagen,
  // ob die Pause bei diesem Papier etwas bringt.
  // „Ist er zu früh wieder eingestiegen?“ – gemessen am Lauf ohne Pause: Wie oft stand der Kurs
  // nach einem Rückkauf noch tiefer, und wie viel tiefer. Das ist der eigentliche Grund für Feld 8.
  function fruehBlock(r) {
    const f = r.frueh;
    if (!f || !f.ausstiege) return '';
    const quote = f.zuFrueh / f.ausstiege * 100;
    const schlimm = quote >= 60 && f.mittel >= 1.5;
    return `<p class="klapp-text ${schlimm ? 'neg' : 'muted'}" style="margin:10px 0 0">
      <b>Ist er zu früh wieder eingestiegen?</b> ${f.ausGegenprobe
        ? 'Gemessen am Lauf <i>ohne</i> Pause – mit Pause wäre die Frage ja schon beantwortet. '
        : ''}Nach ${nf(0).format(f.ausstiege)} vollständigen Ausstiegen kaufte er im Mittel
      ${nf(1, 1).format(f.abstand)} Takte später zurück.
      ${f.zuFrueh === 0
        ? 'In keinem Fall fiel der Kurs danach noch tiefer – hier war nichts verfrüht, eine Pause braucht es nicht.'
        : `In <b>${nf(0).format(f.zuFrueh)} von ${nf(0).format(f.ausstiege)}</b> Fällen
           (${nf(0).format(quote)} %) stand der Kurs in den ${nf(0).format(f.fenster)} Takten danach noch
           <b>${p1(f.mittel)} %</b> tiefer, im schlimmsten Fall ${p1(f.schlimmst)} %.
           ${schlimm
             ? 'Das ist genau das Muster, gegen das die Pause gebaut ist: Er kauft in einen Kurs zurück, der noch fällt.'
             : 'Das ist wenig – so dringend ist eine Pause hier nicht.'}`}</p>`;
  }

  function pauseVergleich(r) {
    const g = r.gegenprobe;
    if (!g) return '';
    const mit = r.pause > 0;
    const unterschied = (r.grundstock?.lern.lernerErtrag ?? r.lern.ertrag) - g.ertrag;
    return `<p class="klapp-text ${g.besser ? 'neg' : 'pos'}" style="margin:10px 0 0">
      <b>Gegenprobe zur Pause:</b> Dieselbe Einstellung ${mit ? 'ohne' : 'mit'} Pause
      ${mit ? '' : `(${nf(0).format(g.pause)} Takte) `}hätte im Lernteil ${proz(g.ertrag)} ergeben –
      ${Math.abs(unterschied) < 0.05
        ? 'also praktisch dasselbe. Die Pause macht hier keinen Unterschied.'
        : g.besser
          ? `also ${p1(Math.abs(unterschied))} Prozentpunkte <b>mehr</b>. Die Pause
             ${mit ? 'kostet hier mehr, als sie bringt – stell Feld 8 auf „aus“.'
                   : 'würde hier helfen – stell Feld 8 auf „berechnen“.'}`
          : `also ${p1(Math.abs(unterschied))} Prozentpunkte <b>weniger</b>. Die Pause
             ${mit ? 'hat sich hier gelohnt.' : 'würde hier nichts bringen – lass Feld 8 auf „aus“.'}`}
      <span class="muted">Gerechnet auf dem Lernteil, nicht auf dem Prüfteil: Der Prüfteil darf keine
      Entscheidung sehen, sonst ist er keine Prüfung mehr.</span></p>`;
  }

  /* ───────── Was die Notbremse geworden ist ─────────
     Sie wird seit dem 25.12.2026 mitgesucht: woran sie hängt (am Einstand wie bisher oder am
     Höchstkurs seit dem Einstieg) und wie weit sie weg ist. Die Zeile ohne Bremse steht nur zum
     Vergleich da und war nie wählbar – ohne sie wüsste niemand, ob die Bremse überhaupt etwas
     nützt oder bloß Geld kostet. */
  function bremsBlock(r) {
    const b = r.bremse;
    if (!b) return '';
    const zeilen = (r.bremsen || []).slice(0, 14);
    const ohne = (r.bremsen || []).find(z => z.vergleich);
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Notbremse: ${esc(b.name)}</b>${b.woher ? ` <span class="muted">– die Zahl kommt aus: ${esc(b.woher)}</span>` : ''}
      ${b.geaendert
        ? `<p class="muted" style="margin:8px 0 0">Das ist <b>nicht</b>, was du eingestellt hast
            (${p1(b.vorgabe)} % unter dem Einstand). Beide Formen wurden auf dem Lernteil
            durchprobiert, und diese stand dort besser da. ${b.nachgezogen
              ? 'Eine <b>nachgezogene</b> Bremse hängt am höchsten Kurs seit dem Einstieg: Sie wandert mit nach oben und sichert, was schon verdient ist. Eine feste Grenze unter dem Einstand steht still, während der Kurs läuft – ein Gewinn kann vollständig zerrinnen, ohne dass sie je greift.'
              : 'Die Form bleibt wie gewohnt, nur der Abstand ist ein anderer.'}</p>`
        : '<p class="muted" style="margin:8px 0 0">Das ist genau, was du eingestellt hast – die Suche hat nichts Besseres gefunden.</p>'}
      ${ohne ? `<p class="muted" style="margin:8px 0 0"><b>Ohne jede Bremse</b> wären es
        ${proz(ohne.ertrag)} geworden, bei einem Rückschlag von ${p1(ohne.rueckschlag)} %. Diese Zeile
        ist nur zum Vergleich: Du hast eine Verlustgrenze eingestellt, und sie dir stillschweigend
        wegzunehmen wäre eine Anmaßung.</p>` : ''}
      ${zeilen.length ? `<div class="table-wrap" style="margin-top:10px"><table class="tbl eng">
        <tr><th>Notbremse</th><th>Gedächtnis</th><th class="r">Verkauf</th><th class="r">Ertrag</th>
          <th class="r">Rückschlag</th><th class="r">Käufe</th><th class="r">Bremsungen</th></tr>
        ${zeilen.map(z => `<tr class="${z.gewaehlt ? 'on' : ''}${z.vergleich ? ' muted' : ''}">
          <td>${z.gewaehlt ? '★ ' : ''}${esc(z.name)}${z.vergleich ? ' <span class="muted">(nur Vergleich)</span>' : ''}
            <div class="sub">${esc(z.woher || '')}</div></td>
          <td>${esc(z.gedaechtnis)}</td>
          <td class="r">${p1(z.verkaufAnteil)} %</td>
          <td class="r ${klasse(z.ertrag)}">${proz(z.ertrag)}</td>
          <td class="r">${p1(z.rueckschlag)} %</td>
          <td class="r">${nf(0).format(z.kaeufe)}</td>
          <td class="r">${nf(0).format(z.notbremsen)}</td></tr>`).join('')}
      </table></div>
      <small class="hint">Alle Zahlen aus dem <b>Lernteil</b> – dort wurde gesucht, sie sind also geschönt.
        Was zählt, steht weiter unten im Prüfteil. Je mehr durchprobiert wird, desto eher passt das Beste
        nur zur Vergangenheit; deshalb wird die Bremse nur über den drei besten Gedächtnissen gesucht und
        nicht über allen.</small>` : ''}
    </div>`;
  }

  /* ───────── Wie viel Geld auf welche Stufe ─────────
     Vier Stufen gab es immer, aber sie waren immer gleich groß – eine Entscheidung, die nie
     jemand getroffen hat. Jetzt verteilt ein Profil dasselbe Geld anders, und die Höhe selbst
     wird mitgesucht. Die vier Beträge stehen ausdrücklich da: „viel auf die nächste Stufe“ ist
     sonst ein Gefühl und keine Zahl. */
  /* ───────── Gewinnmitnahme ─────────
     Die Gegenrichtung zur Notbremse, und bis zum 25.12.2026 gab es sie gar nicht: Der Lerner
     konnte nur über den Verlust aus einer Position geworfen werden, nie über den Gewinn. */
  /* ───────── Mindesthaltedauer ─────────
     Die direkteste Stellschraube gegen Gebühren: Sie kürzt die Zahl der Runden selbst, während
     die Pause nur den Wiedereinstieg verzögert. Die Notbremse hält sie nie auf. */
  /* ───────── Sturmwarnung ─────────
     Der Krisenfilter. Wichtig und leicht misszuverstehen: Er schneidet die Krisen NICHT aus den
     Kursen heraus. Der Lerner lernt weiter auch aus ihnen – er handelt in ihnen nur nicht mehr.
     Würde man sie herausschneiden, wüsste er gar nicht, was eine Krise ist, und der Prüfteil
     prüfte nichts mehr, weil auch aus ihm die schweren Stellen verschwunden wären. */
  /* ───────── Weitblick ─────────
     Die Abzinsung des Q-Lerners, aber in einer Einheit, die etwas bedeutet. „0,95“ sagt
     niemandem etwas; „er plant 20 Takte voraus“ schon – und dann sieht man sofort, dass das im
     Stundentakt zwei Handelstage und im Wochentakt fünf Monate sind. */
  /* ───────── Wie streng ausgewählt wurde ─────────
     Die Antwort auf „warum ist der Prüfteil so oft negativ, obwohl so viel durchprobiert wird?“.
     Die Richtung ist umgekehrt, als man denkt: Mehr Kandidaten machen den Lernteil besser und den
     Prüfteil schlechter. Jede neue Suchrichtung ist eine weitere Gelegenheit, Rauschen zu treffen.
     Deshalb wächst die Rauschmarge mit √(2·ln N) mit, und deshalb wird jede Einstellung auf drei
     Abschnitten geprüft statt nur auf dem Ganzen. */
  function auswahlBlock(r) {
    const a = r.auswahl;
    if (!a || !a.kandidaten) return '';
    const spreizung = a.ganz - a.gewertet;
    const dr = a.drittel && a.drittel.length === 3 ? a.drittel : null;
    const sch = a.schritte || [], summe = k => sch.reduce((n, x) => n + x[k], 0);
    const takte = r.takteLernen || 0;
    const plus = a.plus ? `<div class="probe-kopf" style="margin-top:12px"><b>${a.plus.erreicht
      ? `Halten im Lernteil geschlagen${a.plus.ab > 0 ? `, nach ${nf(0).format(a.plus.ab)} Suchrunden` : ', schon in der Grundsuche'}`
      : 'Halten im Lernteil nicht geschlagen'}</b>
      <p class="muted" style="margin:6px 0 0">${a.plus.erreicht
        ? `Danach hat das Training noch ${nf(0).format(a.plus.runden - a.plus.ab)} Runden nur von solchen Einstellungen aus weitergesucht.`
        : `Auch nach ${nf(0).format(a.plus.runden)} Runden gab es keine solche Einstellung. Bei diesem Papier war Halten im Lernteil die bessere Wahl.`}
        Es zählt nur, wer im ganzen Lernteil und in mindestens zwei seiner drei Drittel vorn liegt. <b>Der Prüfteil bleibt dabei zu:</b>
        Suchte das Training so lange, bis auch er im Plus steht, wäre die Zahl keine Prüfung mehr.</p></div>` : '';
    return `${plus}${a.seed ? `<div class="probe-kopf" style="margin-top:12px"><b>Seed ${esc(a.seed)}</b>
      <button type="button" class="btn ghost small" onclick="document.getElementById('trSeed').value='${esc(a.seed)}'">Ins Formular eintragen</button>
      <p class="muted" style="margin:6px 0 0">Sein Gebiet: ${esc(a.seedGebiet)}. Dort sucht die Hälfte des Nachschärfens, die andere Hälfte sucht überall.
        Vergleichst du mehrere Seeds, liegt der beste auch durch Glück vorn.</p></div>` : ''}${sch.length ? `<div class="probe-kopf" style="margin-top:12px">
      <b>Was gerechnet wurde: ${nf(0).format(summe('laeufe'))} Durchläufe</b>
      <div class="table-wrap" style="margin-top:8px"><table class="tbl eng">
        <tr><th>Schritt</th><th class="r">Einstellungen</th><th class="r">Durchläufe</th></tr>
        ${sch.map(x => `<tr><td>${esc(x.was)}</td><td class="r">${nf(0).format(x.einstellungen)}</td><td class="r">${nf(0).format(x.laeufe)}</td></tr>`).join('')}
        <tr><td><b>Zusammen</b></td><td class="r"><b>${nf(0).format(summe('einstellungen'))}</b></td><td class="r"><b>${nf(0).format(summe('laeufe'))}</b></td></tr></table></div>
      <p class="muted" style="margin:8px 0 0">Ein Durchlauf spielt den Lernteil (${nf(0).format(takte)} Takte) oder eines seiner Drittel
        durch und trifft <b>in jedem Takt eine Entscheidung</b>. Die ${nf(0).format(a.bilder)} Kursbilder sind keine Rechnungen, sondern
        die Marktlagen, die er dabei unterscheidet.${a.kandidaten && r.papiere ? ' Beim Korb gilt das für alle Papiere gemeinsam.' : ''}</p>
      ${(a.startpunkte || []).length ? `<p style="margin:12px 0 4px"><b>Nachgeschärft von ${a.startpunkte.length} Voreinstellungen aus</b></p>
      <div class="table-wrap"><table class="tbl eng"><tr><th>Ausgangspunkt</th><th class="r">Versuche</th><th class="r">Vorher</th><th class="r">Nachher</th></tr>
        ${a.startpunkte.map(x => `<tr><td>${esc(x.name)}</td><td class="r">${nf(0).format(x.versuche)}</td><td class="r">${proz(x.vorher)}</td><td class="r">${proz(x.nachher)}</td></tr>`).join('')}</table></div>
      <p class="muted" style="margin:6px 0 0">Die Prozente stammen aus dem <b>Lernteil</b>: der schlechtere Wert aus dem Ganzen und dem mittleren Drittel. Ob es
        wirklich hilft, sagt nur der Prüfteil.</p>` : ''}</div>` : ''}
    <div class="probe-kopf" style="margin-top:12px">
      <b>Wie streng ausgewählt wurde</b>
      <p class="muted" style="margin:8px 0 0">Es sind <b>${nf(0).format(a.kandidaten)} Einstellungen</b>
      angetreten. Das klingt gut, wirkt aber in die unerwartete Richtung: <b>Je mehr antreten, desto
      weiter liegt der Sieger allein durch Glück vorn.</b> Wer tausendmal würfelt, hat irgendwann
      eine Sechserreihe – und übernimmt sie in die Zukunft, wenn er sie für Können hält.</p>
      <p class="muted" style="margin:8px 0 0">Deshalb muss ein Vorsprung mindestens
      <b>${p1(a.marge)} Prozentpunkte</b> betragen, damit er überhaupt zählt; alles darunter gilt als
      gleichauf, und dann gewinnt die zahmere Einstellung. Bei nur dreißig Kandidaten wären es
      ${p1(a.margeAlt)} Punkte – die Marge wächst mit der Zahl der Versuche mit.</p>
      <p class="muted" style="margin:8px 0 0">Ausgewählt wurde nicht nach dem Gesamtergebnis
      (<b>${proz(a.ganz)}</b>), sondern nach der strengen Zahl <b>${proz(a.gewertet)}</b>: dem
      schlechteren Wert aus dem ganzen Lernteil und dem <b>mittleren seiner drei Abschnitte</b>.
      Eine Einstellung muss also in mindestens zwei von drei Abschnitten taugen.
      ${dr ? `Die drei Abschnitte einzeln: <b>${dr.map(x => proz(x)).join(' · ')}</b>.` : ''}
      ${spreizung > 20
        ? ` <b class="neg">Der Abstand von ${p1(spreizung)} Punkten ist groß</b> – das schöne
            Gesamtergebnis hängt an einem einzelnen guten Stück. Beide Zahlen sagen nicht,
            was im Prüfteil herauskommt: Dort bleibt nach so vielen Versuchen meist nichts davon übrig.`
        : ' Beide liegen nah beieinander, das Ergebnis trägt also über den ganzen Lernteil.'}</p>
      ${dr ? (() => {
        // Wie unsicher die Zahl wirklich ist, aus den Abschnitten selbst geschätzt: Die Spanne
        // von drei Werten ist im Schnitt 1,69 Streuungen breit, und der Mittelwert aus dreien
        // streut noch einmal um √3 weniger. Das ist eine Messung, keine Annahme.
        const spanne = Math.max(...dr) - Math.min(...dr);
        const unsicher = spanne / 1.69 / Math.sqrt(3);
        return `<p class="muted" style="margin:8px 0 0"><b>Und so unsicher ist die Zahl wirklich:</b>
          Die drei Abschnitte liegen ${p1(spanne)} Punkte auseinander. Daraus geschätzt schwankt
          das Ergebnis dieser Einstellung um rund <b>± ${p1(unsicher)} Punkte</b>, je nachdem,
          welchen Zeitraum man erwischt. ${unsicher > Math.abs(a.gewertet)
            ? `<b class="neg">Diese Unsicherheit ist größer als das Ergebnis selbst</b> – die
               Einstellung ist von „tut gar nichts“ nicht sicher zu unterscheiden. Ein negativer
               Prüfteil ist dann kein Widerspruch, sondern genau das, was eine so unsichere Zahl
               erwarten lässt.`
            : 'Das Ergebnis ist größer als die Unsicherheit, der Vorsprung ist also belastbar.'}</p>
          ${rat(r, unsicher, a.gewertet)}`;
      })() : ''}
    </div>`;
  }

  /* Der einzige Rat, der die Unsicherheit wirklich senkt – und er ist nachgemessen.
     In einer Monte-Carlo-Probe mit 800 Durchgängen je Zeile brachte der sechzehnfache
     Rechenaufwand, in MEHR EINSTELLUNGEN gesteckt, den Prüfteil von 2,77 auf 3,35 und die Quote
     negativer Läufe von 16 auf 13 Prozent. Derselbe Aufwand, in einen LÄNGEREN LERNTEIL gesteckt,
     brachte ihn von 2,68 auf 6,89 und die negative Quote von 18 auf 0 Prozent.
     Das Rauschen fällt mit der Wurzel aus der Zahl der Takte – vier Mal so viele Takte halbieren
     die Unsicherheit. Mehr Suchrichtungen tun das nicht, sie erhöhen sie. */
  function rat(r, unsicher, ergebnis) {
    const takte = r.takteLernen || 0;
    if (!takte) return '';
    // Wie viele Takte es bräuchte, damit die Unsicherheit unter das halbe Ergebnis fällt.
    const ziel = Math.abs(ergebnis) / 2;
    if (!(unsicher > ziel) || !(ziel > 0)) {
      return `<p class="muted" style="margin:8px 0 0">Der Lernteil ist mit
        ${nf(0).format(takte)} Takten lang genug für diese Aussage.</p>`;
    }
    const faktor = Math.pow(unsicher / ziel, 2);
    const noetig = Math.ceil(takte * faktor / 100) * 100;
    return `<p class="muted" style="margin:8px 0 0"><b>Was wirklich hilft – und es ist nicht mehr
      Durchprobieren:</b> Das Rauschen fällt mit der Wurzel aus der Zahl der Takte. Dein Lernteil
      hat <b>${nf(0).format(takte)} Takte</b>; für eine belastbare Aussage bräuchte es rund
      <b>${nf(0).format(noetig)}</b> – also etwa das ${p1(faktor)}-fache.</p>
      <p class="muted" style="margin:8px 0 0">Zwei Wege dahin: einen <b>längeren Zeitraum</b>
      wählen, oder einen <b>feineren Takt</b> (aus Tagen Stunden machen bringt rund das Zehnfache
      an Takten – rechne dann aber mit deutlich mehr Gebühren, siehe oben).
      <b>Noch mehr Einstellungen durchzuprobieren hilft hier nicht</b>: Das macht den Lernteil
      schöner und den Prüfteil schlechter, weil jede weitere Suchrichtung eine weitere Gelegenheit
      ist, Rauschen zu treffen.</p>`;
  }

  function weitblickBlock(r) {
    const w = r.weitblick;
    if (!w) return '';
    if (w.jePapier) {
      return `<div class="probe-kopf" style="margin-top:12px">
        <b>Weitblick: ${w.gesucht ? 'je Papier gesucht' : nf(0).format(w.fest) + ' Takte'}</b>
        <p class="muted" style="margin:8px 0 0">So weit plant der Lerner voraus. Daraus kommt die
        Abzinsung – früher war sie fest 0,95, und das heißt <b>immer ${nf(0).format(w.fest)} Takte</b>,
        bei diesem Takt also rund ${p1(w.festTage)} Tage. ${w.gesucht
          ? `Jetzt tritt der aus dem Takt abgeleitete Wert von <b>${nf(0).format(w.ausTakt)} Takten</b>
             (rund ${p1(w.tage)} Tage) dagegen an – je Papier, denn sie sind verschieden unruhig.
             Welcher gewonnen hat, steht unten bei jedem Papier.`
          : 'Bei diesem Takt kommt der abgeleitete Wert auf dieselbe Zahl, es gab also nichts zu wählen.'}</p>
      </div>`;
    }
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Weitblick: ${nf(0).format(w.takte)} Takte (rund ${p1(w.tage)} Tage)</b>
      <p class="muted" style="margin:8px 0 0">So weit plant der Lerner voraus; daraus kommt die
      Abzinsung <b>${p2(w.abzinsung * 100)} %</b>. Ein Gewinn, der erst in ${nf(0).format(w.takte)}
      Takten kommt, zählt für ihn noch rund ein Drittel so viel wie einer sofort.</p>
      <p class="muted" style="margin:8px 0 0">${w.abgeleitetGewonnen
        ? `Das ist der <b>aus dem Takt abgeleitete</b> Wert. Er hat sich gegen die alte feste Zahl
           von ${nf(0).format(w.fest)} Takten durchgesetzt, die bei diesem Takt
           ${p1(w.festTage)} Tage bedeutet hätte.`
        : `Das ist die <b>alte feste Zahl</b> (Abzinsung 0,95). Der aus dem Takt abgeleitete Wert von
           ${nf(0).format(w.ausTakt)} Takten (${p1(w.tage)} Tage) trat an und war nicht besser –
           bei diesem Papier bleibt es also dabei.`}</p>
      ${w.geklammert ? `<p class="muted" style="margin:8px 0 0">Der abgeleitete Wert ist
        <b>angestoßen</b>: Gerechnet wird auf etwa zwei Wochen Kalenderzeit, aber der Weitblick ist
        auf 8 bis 80 Takte begrenzt. Nach oben, weil ein Lerner mit sehr weitem Blick weit mehr
        Durchgänge bräuchte, als hier gelernt werden. Nach unten, weil er sonst den Ausgang eines
        Geschäfts gar nicht mehr sieht. Im feinen Takt greift deshalb immer die obere Grenze, im
        Wochen- und Monatstakt immer die untere.</p>` : ''}
    </div>`;
  }

  function sturmBlock(r) {
    const w = r.sturm;
    if (!w) return '';
    if (!(w.faktor > 0)) {
      return `<div class="probe-kopf" style="margin-top:12px">
        <b>Sturmwarnung: keine</b>
        <p class="muted" style="margin:8px 0 0">Durchprobiert wurden vier Stufen – ab der
        1,5-fachen, doppelten und dreifachen üblichen Bewegung, teils nur ohne Einstieg, teils mit
        Ausstieg. <b>Keine war besser.</b> Das ist der häufige Fall und kein Versehen: Eine
        Sturmwarnung sagt voraus, dass auf Unruhe Verlust folgt. Das stimmt oft, aber nicht immer –
        die stärksten Erholungen beginnen mitten im Sturm, und wer dann draußen steht, verpasst sie.</p>
      </div>`;
    }
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Sturmwarnung: ${esc(w.name)}</b>
      <p class="muted" style="margin:8px 0 0">„Hohe Schwankung“ heißt bei jedem Papier etwas
      anderes, deshalb wird sie <b>an jedem Papier selbst</b> gemessen${w.jePapier
        ? ' – jedes hat seine eigene Grenze, es kann also gut sein, dass nur eines stürmt. Beim '
          + `unruhigsten sind ${p2(w.ueblich)} % Bewegung je Takt üblich, dort gilt alles über `
          + `<b>${p2(w.grenze)} %</b> als Sturm`
        : `: Üblich sind hier <b>${p2(w.ueblich)} %</b> Bewegung je Takt, als Sturm gilt alles über `
          + `<b>${p2(w.grenze)} %</b>`}. ${w.raus
        ? 'Dann wird ausgestiegen und bis zur Beruhigung nicht wieder eingestiegen.'
        : 'Dann wird nicht mehr eingestiegen; was schon gehalten wird, bleibt liegen.'}</p>
      <p class="muted" style="margin:8px 0 0">Im <b>Lernteil</b> galten
      ${nf(0).format(w.lernTakte)} Takte als Sturm (${p1(w.lernAnteil)} %), das hat
      ${nf(0).format(w.lernKaeufe)} Käufe verhindert${w.lernAusstiege
        ? ` und ${nf(0).format(w.lernAusstiege)} mal zum Ausstieg geführt` : ''}.
      Im <b>Prüfteil</b> ${nf(0).format(w.pruefTakte)} Takte (${p1(w.pruefAnteil)} %),
      ${nf(0).format(w.pruefKaeufe)} verhinderte Käufe${w.pruefAusstiege
        ? `, ${nf(0).format(w.pruefAusstiege)} Ausstiege` : ''}.
      ${w.pruefTakte === 0 ? `<b class="neg"> Achtung: Im Prüfteil gab es keinen einzigen Sturm.</b>
        Dann ist die Warnung dort nie geprüft worden – sie hat sich nur im Lernteil bewährt.` : ''}</p>
      <p class="muted" style="margin:8px 0 0"><b>Sie schneidet keine Krisen aus den Kursen.</b>
      Der Lerner lernt weiter auch aus ihnen, er handelt in ihnen nur nicht. Krisen aus den Kursen
      zu entfernen wäre das Gegenteil von hilfreich: Er wüsste dann gar nicht, was eine Krise ist,
      und der Prüfteil prüfte nichts mehr, weil auch aus ihm die schweren Stellen verschwunden wären.</p>
    </div>`;
  }

  function haltenBlock(r) {
    const h = r.halten;
    if (!h) return '';
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Mindesthaltedauer: ${h.takte > 0
        ? `${nf(0).format(h.takte)} Takte${h.tage ? ` (rund ${p1(h.tage)} Tage)` : ''}`
        : 'keine'}</b>
      ${h.takte > 0 ? `<p class="muted" style="margin:8px 0 0">Nach einem Kauf wird
        ${nf(0).format(h.takte)} Takte lang nicht verkauft, auch wenn der Lerner es möchte.
        <b>Die Notbremse gilt weiter</b> – ein Schutz, der auf einen Termin wartet, wäre keiner.
        Die Gewinnmitnahme wartet dagegen mit, sie ist eine Wahl und kein Schutz.
        Das ist die direkteste Bremse gegen Gebühren: Sie kürzt die Zahl der Runden selbst,
        während die Pause nur den Wiedereinstieg verzögert.</p>`
      : `<p class="muted" style="margin:8px 0 0">Durchprobiert wurden auch ein halber Tag, ein, zwei, dreieinhalb,
        sieben, vierzehn und einundzwanzig Tage – <b>keine war besser</b>. Bei diesem Papier kostet das Warten mehr, als
        es an Gebühren spart.</p>`}
    </div>`;
  }

  /// Der Kaufsatz neben dem Lerner (BoersenKaufSatz im Server); ältere Ergebnisse haben keinen.
  function kaufSatzBlock(r) {
    const k = r.kaufSatz;
    if (!k) return '';
    const liste = k.vergleich || [];
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Kaufsatz: ${k.satz ? esc(k.jePapier ? 'gefunden' : k.satz) : 'keiner'}</b>
      <p class="muted" style="margin:8px 0 0">${k.satz
        ? 'Trifft der Satz zu und der Lerner will nur abwarten, wird trotzdem eine Stufe gekauft. Will er verkaufen, gilt das. Pause, Sturmwarnung und Notbremse gehen vor.'
        : `${nf(0).format(k.getestet || 0)} Kaufsätze wurden neben dem Lerner probiert, keiner war deutlich besser als der Lerner allein.`}</p>
      ${k.jePapier ? `<ul class="mix-gemeinsam">${k.jePapier.map(x => `<li><b>${esc(x.symbol)}</b>: ${esc(x.satz)}</li>`).join('')}</ul>` : ''}
      ${liste.length ? `<details class="lernbox" style="margin-top:8px"><summary>Alle ${nf(0).format(k.getestet)} Kaufsätze im Vergleich</summary>
        <div class="table-wrap"><table class="tbl"><tr><th>Kaufsatz</th><th class="r">Einstellungen</th><th class="r">Beste im Lernteil, streng</th></tr>
        ${liste.map(x => `<tr${x.gewaehlt ? ' class="gewaehlt"' : ''}><td style="white-space:normal">${x.gewaehlt ? '★ ' : ''}${x.satz ? esc(x.satz) : 'ohne Kaufsatz, nur der Lerner'}</td>
          <td class="r">${nf(0).format(x.einstellungen)}</td><td class="r ${klasse(x.streng)}">${proz(x.streng)}</td></tr>`).join('')}</table></div>
        <small class="hint">Bei Gleichstand gewinnt der Lerner ohne Kaufsatz: Eine Regel mehr muss sich beweisen.</small></details>` : ''}
    </div>`;
  }

  function mitnahmeBlock(r) {
    const m = r.mitnahme;
    if (!m) return '';
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Gewinnmitnahme: ${esc(m.name)}</b>
      ${m.prozent > 0 ? `<p class="muted" style="margin:8px 0 0">Steigt der Kurs ${p1(m.prozent)} %
        über den Einstand, werden ${p1(m.anteil)} % des Bestands verkauft – <b>ohne dass der Lerner
        gefragt wird</b>, genau wie bei der Notbremse, nur in die andere Richtung. Die Weite kommt aus:
        ${esc(m.woher)}. Im Lernteil hat sie ${nf(0).format(m.lern || 0)} mal gegriffen, im Prüfteil
        ${nf(0).format(m.pruef || 0)} mal.</p>
        <p class="muted" style="margin:8px 0 0"><b>Eine Gewinnmitnahme deckelt den Gewinn.</b> Sie hilft
        nur, wenn der Kurs nach dem Ziel wirklich zurückkommt; läuft er weiter, hast du zu früh verkauft.
        Deshalb tritt in der Suche immer auch „keine“ an – und gewinnt oft.</p>`
      : `<p class="muted" style="margin:8px 0 0">Durchprobiert wurden achtzehn Ziele (2,5 · 4 · 6 · 9 · 13
        und 19 × die übliche Bewegung je Takt, jedes davon mit einem Drittel, der Hälfte und ganz
        verkaufen) – <b>keines war besser als gar
        keines</b>. Eine Gewinnmitnahme deckelt den Gewinn: Sie hilft nur, wenn der Kurs nach dem Ziel
        wirklich zurückkommt. Hier lief er offenbar weiter.</p>`}
    </div>`;
  }

  function stufenBlock(r) {
    if (!r.stufenBetraege || !r.stufenBetraege.length) return '';
    const b = r.stufenBetraege;
    const gleich = b.reduce((a, x) => a + x, 0) / b.length;
    const eigen = String(r.stufenProfil || '').startsWith('eigen:');
    const zeilen = (r.stufenSuche || []).slice(0, 14);
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>${nf(0).format(r.stufenZahl || r.stufen || 4)} Stufen: ${esc(r.stufenProfilName || 'alle gleich groß')}</b>
      ${r.stufenZahlFest && !eigen ? '<div class="sub">Die Zahl der Stufen hast du fest eingestellt.</div>' : ''}
      ${(r.stufenZahl || 4) !== 4 && !eigen && !r.stufenVergleich ? `<div class="sub">Auch die <b>Zahl</b> der Stufen wurde gesucht – du hattest
        vier (das war bis heute fest verdrahtet). Weniger, größere Stufen sparen Gebühr; mehr, kleinere
        steigen behutsamer ein. Der Gesamteinsatz ist derselbe geblieben.</div>` : ''}
      <div class="probe-karten" style="margin-top:10px">
        ${b.map((x, i) => karte(`Stufe ${i + 1}`, money(x, r.waehrung),
          Math.abs(x / gleich - 1) < 0.01 ? 'wie eine gleiche Stufe'
            : `${nf(2, 2).format(x / gleich)}× einer gleichen Stufe`,
          x / gleich >= 1.25 ? 'pos' : x / gleich <= 0.8 ? 'neg' : '')).join('')}
      </div>
      ${r.kursStaerke ? `<p style="margin:10px 0 4px"><b>Der Betrag richtet sich nach dem Kurs.</b> Oben steht der Grundbetrag, hier die erste Stufe:</p>
        <div class="table-wrap"><table class="tbl eng"><tr><th>Kurs gegenüber dem Schnitt der letzten 20 Takte</th><th class="r">Stufe 1</th></tr>
        ${[10, 5, 2, 0, -2, -5, -10].map(x => `<tr><td>${x > 0 ? `${x} % darunter` : x < 0 ? `${-x} % darüber` : 'genau darauf'}</td><td class="r">${money(Math.min(b[0] * kursFaktor(r.kursStaerke, x), b.reduce((a, y) => a + y, 0)), r.waehrung)}</td></tr>`).join('')}</table></div>` : ''}
      ${(r.verkaufVergleich || []).length > 1 ? `<p style="margin:12px 0 4px"><b>Beim Verkaufen: ${p1(r.verkaufAnteil)} % des Bestands${
          r.verkaufStaerke ? `, bei ${r.verkaufStaerke > 0 ? 'hohem' : 'niedrigem'} Kurs mehr` : ', egal wo der Kurs steht'}</b></p>
        ${r.verkaufStaerke ? `<p class="muted" style="margin:0 0 6px">5 % über dem Schnitt der letzten 20 Takte verkauft er ${p1(Math.min(100, r.verkaufAnteil * kursFaktor(r.verkaufStaerke, 5)))} %,
          5 % darunter ${p1(Math.min(100, r.verkaufAnteil * kursFaktor(r.verkaufStaerke, -5)))} %. Die Notbremse verkauft immer alles.</p>` : ''}
        <div class="table-wrap"><table class="tbl eng"><tr><th>Beste Verkaufsregeln</th><th class="r">Getestete Einstellungen</th><th class="r">Beste im Lernteil</th></tr>
        ${r.verkaufVergleich.map(x => { const da = x.anteil === r.verkaufAnteil && x.staerke === (r.verkaufStaerke || 0),
            n = `${p1(x.anteil)} %, ${x.staerke === 0 ? 'fest' : `bei ${x.staerke > 0 ? 'hohem' : 'niedrigem'} Kurs mehr, Stärke ${Math.abs(x.staerke)}`}`;
          return `<tr><td>${da ? `<b>${n} – gewählt</b>` : n}</td><td class="r">${nf(0).format(x.einstellungen)}</td><td class="r">${x.ertrag > 0 ? '+' : ''}${p1(x.ertrag)} %</td></tr>`; }).join('')}</table></div>` : ''}
      ${(r.kursVergleich || []).length > 1 ? `<div class="table-wrap" style="margin-top:10px"><table class="tbl eng">
        <tr><th>Betrag nach Kurs</th><th class="r">Getestete Einstellungen</th><th class="r">Beste im Lernteil</th></tr>
        ${r.kursVergleich.map(x => { const da = x.staerke === (r.kursStaerke || 0), n = x.staerke === 0 ? 'aus' : `${x.staerke > 0 ? 'niedriger' : 'hoher'} Kurs mehr, Stärke ${Math.abs(x.staerke)}`;
          return `<tr><td>${da ? `<b>${n} – gewählt</b>` : n}</td><td class="r">${nf(0).format(x.einstellungen)}</td><td class="r">${x.ertrag > 0 ? '+' : ''}${p1(x.ertrag)} %</td></tr>`; }).join('')}</table></div>` : ''}
      ${(r.stufenVergleich || []).length > 1 ? `<div class="table-wrap" style="margin-top:10px"><table class="tbl eng">
        <tr><th>Stufenzahl</th><th class="r">Getestete Einstellungen</th><th class="r">Beste im Lernteil</th></tr>
        ${r.stufenVergleich.map(x => { const da = x.zahl === (r.stufenZahl || r.stufen);
          return `<tr><td>${da ? `<b>${x.zahl} – gewählt</b>` : x.zahl}</td><td class="r">${nf(0).format(x.einstellungen)}</td><td class="r">${x.ertrag > 0 ? '+' : ''}${p1(x.ertrag)} %</td></tr>`; }).join('')}</table></div>
        <p class="muted" style="margin:6px 0 0">Gewählt wird nicht einfach der höchste Wert, sondern was in allen Abschnitten des Lernteils hielt.</p>` : ''}
      <p class="muted" style="margin:10px 0 0">${esc(r.stufenErklaerung || '')}
        Zusammen sind es ${money(b.reduce((a, x) => a + x, 0), r.waehrung)}${eigen ? '.' : ` – <b>genauso viel wie bei
        vier gleichen Stufen</b>. Verglichen wurden nur Verteilungen desselben Geldes; sonst gewönne
        immer die, die am meisten in den Markt schiebt, und das wäre keine Erkenntnis.`}</p>
      <p class="muted" style="margin:8px 0 0"><b>Der Agent weiß das später.</b> Bei ihm steht, was die
        nächste Stufe kostet und ob das viel ist; im Tagebuch steht es bei jedem Kauf dazu.</p>
      ${zeilen.length ? `<div class="table-wrap" style="margin-top:10px"><table class="tbl eng">
        <tr><th>Verteilung</th><th class="r">je Stufe</th><th>Notbremse</th><th class="r">ganzer Lernteil</th>
          <th class="r">danach gewertet</th><th class="r">Rückschlag</th><th class="r">Käufe</th></tr>
        ${zeilen.map(z => `<tr class="${z.gewaehlt ? 'on' : ''}">
          <td>${z.gewaehlt ? '★ ' : ''}${esc(z.profilName)}${z.fein ? ' <span class="muted">(Feinsuche)</span>' : ''}
            ${z.reisswolf ? ' <span class="neg" title="Die Notbremse hat mehr als die Hälfte aller Verkäufe ausgelöst – kann nicht gewinnen">⚠ Reißwolf</span>' : ''}
            <div class="sub">${esc(z.gedaechtnis)}</div></td>
          <td class="r">${money(z.einsatz, r.waehrung)}
            <div class="sub">${nf(0).format(z.stufenZahl || 4)} Stufen${
              z.rasterWeite && Math.abs(z.rasterWeite - 1) > 0.01
                ? ' · Raster ' + nf(2, 2).format(z.rasterWeite) : ''}${
              z.mitnahme && z.mitnahme !== 'keine' ? ' · ' + esc(z.mitnahme) : ''}${
              z.pause ? ' · Pause ' + nf(0).format(z.pause) : ''}${
              z.kaufFreude > 0 ? ' · Kauffreude ' + nf(0).format(z.kaufFreude) : ''}${
              z.kaufSatz ? ' · ' + esc(z.kaufSatz) : ''}${
              z.halten > 0 ? ' · hält ' + nf(0).format(z.halten) + ' Takte' : ''}${
              z.sturm && z.sturm !== 'keine' ? ' · Sturmwarnung' : ''}</div></td>
          <td>${esc(z.bremse)}</td>
          <td class="r muted">${proz(z.ertrag)}</td>
          <td class="r ${klasse(z.streng)}"><b>${proz(z.streng)}</b></td>
          <td class="r">${p1(z.rueckschlag)} %</td>
          <td class="r">${nf(0).format(z.kaeufe)}</td></tr>`).join('')}
      </table></div>
      <small class="hint"><b>Gewertet wird die rechte Zahl</b>, nicht die linke: Jede Einstellung wurde
        viermal durchgespielt – einmal über den ganzen Lernteil und einmal über jedes seiner
        <b>drei Drittel</b> –, von den Dritteln zählt der mittlere Wert, und gegen den ganzen Lernteil
        gewinnt der schlechtere. Eine Einstellung muss also in mindestens zwei von drei Dritteln taugen.
        Wer nur über das Ganze glänzt, hat einen einzelnen glücklichen Abschnitt erwischt und ihn über
        den Rest gemittelt; genau die Einstellung fällt im Prüfteil durch. Und wenn mehrere dicht
        beieinanderliegen, gewinnt nicht die größte Zahl, sondern die, die am wenigsten von deiner
        eigenen Eingabe abweicht – wie dicht „dicht“ ist, steht oben unter „Wie streng ausgewählt
        wurde“: Die Marge wächst mit der Zahl der Kandidaten – ein Vorsprung von zwei Punkten bei dreihundert ist kein Können,
        sondern Zufall, und eine engere Notbremse kostet echtes Geld, sobald sie greift. Deshalb steht
        oben manchmal nicht die Zeile mit dem größten Wert. <b>„⚠ Reißwolf“</b> heißt: Die Notbremse hat
        dort mehr als die Hälfte aller Verkäufe ausgelöst – dann ist sie nicht die Sicherung, sondern die
        Strategie, und jedes Auslösen verkauft zum schlechten Kurs und zahlt zweimal Gebühr. Solche Zeilen
        können nicht gewinnen, egal wie gut ihre Zahl aussieht. Die mit „Feinsuche“ stammen aus dem engeren
        Abtasten rund um den besten Wert. Alle Zahlen aus dem <b>Lernteil</b> und deshalb geschönt.</small>` : ''}
    </div>`;
  }

  /* ───────── Das Lageraster ─────────
     Der Q-Lerner sieht den Markt nicht als Kurs, sondern als eine von 360 Lagen. Wo die Grenzen
     zwischen diesen Lagen liegen, war bis zum 25.12.2026 in festen Prozentzahlen verdrahtet – und
     damit für Stundenkerzen einer ruhigen Aktie völlig falsch: Die Schwankungsklasse lag dann
     IMMER gleich, ein Drittel des Lageraums war tot. Jetzt liegen die Grenzen dort, wo dieses
     Papier sie selbst hinlegt. Die Zahl, an der man es nachprüft, ist „erkannte Lagen“. */
  function rasterBlock(r) {
    const x = r.raster;
    if (!x) return '';
    const lagen = x.moeglich || 180;
    const anteil = x.lagen ? x.lagen / lagen : 0;
    return `<div class="probe-kopf" style="margin-top:12px">
      <b>Wie fein er den Markt sieht</b>
      <div class="probe-karten" style="margin-top:10px">
        ${karte('Erkannte Lagen', `${nf(0).format(x.lagen || 0)} von ${nf(0).format(lagen)}`,
          anteil >= 0.4 ? 'gut unterschieden' : anteil >= 0.2 ? 'brauchbar' : 'sehr wenig',
          anteil >= 0.4 ? 'pos' : anteil < 0.2 ? 'neg' : '')}
        ${karte('Rasterweite', nf(2, 2).format(x.weite || 1),
          Math.abs((x.weite || 1) - 1) < 0.01 ? 'gleich volle Klassen'
            : (x.weite || 1) < 1 ? 'feiner als üblich' : 'gröber als üblich')}
        ${karte('Übliche Bewegung', p2(x.schwankung) + ' %', 'je Takt, gemessen')}
        ${karte('Trend-Grenzen', '±' + p2(x.trend1) + ' / ±' + p2(x.trend2) + ' %', 'über 5 Takte')}
      </div>
      <p class="muted" style="margin:10px 0 0">Der Lerner sieht den Markt nicht als Kurs, sondern als
        eine von ${nf(0).format(lagen)} <b>Lagen</b> – aus Trend, Schwankung, Lage in der Spanne und dem Stand der eigenen
        Position. Wo die Grenzen zwischen diesen Lagen liegen, stand früher in festen Prozentzahlen.
        Die passten zu Tageskerzen einer gewöhnlichen Aktie und sonst nirgends: Bei einem Papier, das
        sich ${p2(x.schwankung)} % je Takt bewegt, lag „Schwankung unter 1 %“ immer zu – das Merkmal war
        dann keine Auskunft mehr, sondern eine Konstante, und ein Drittel des Lageraums war tot.
        ${x.fest ? '<b>Hier konnte nicht gemessen werden</b> (zu wenig Verlauf), es gilt noch das alte feste Raster.'
          : 'Jetzt liegen die Grenzen dort, wo dieses Papier sie selbst hinlegt, und die Klassen sind ungefähr gleich voll.'}</p>
      <p class="muted" style="margin:8px 0 0"><b>„Erkannte Lagen“ ist die Zahl, an der du es nachprüfst.</b>
        Sie sagt, wie viele der ${nf(0).format(lagen)} Lagen beim Lernen überhaupt vorkamen. Steht dort eine sehr kleine
        Zahl, hat er fast alles über einen Kamm geschoren – dann hilft eine kleinere Rasterweite,
        ein gröberer Takt oder ein längerer Zeitraum.</p>
    </div>`;
  }

  function zeigen(r) {
    const g = r.gewaehlt;
    $('#trErgebnis').innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Ergebnis für ${esc(r.name || r.symbol)}</h2>
        <span class="muted">${esc(r.symbol)} · Takt ${esc(r.taktName)} · ${dt(r.von, false)} bis ${dt(r.bis, false)}</span></div>
      ${window.tendenz.zeile('training', [{ symbol: r.symbol, von: r.von, bis: r.bis }])}

      ${r.hinweis ? `<p class="muted" style="margin:0 0 12px"><b>Zum Zeitraum und Takt:</b> ${esc(r.hinweis)}</p>` : ''}

      ${abschnitt('Prüfteil – diese Zahl zählt', r.pruefung, r,
        `Die letzten ${nf(0).format(r.taktePruefen)} Takte (je ${esc(r.taktName)}). Hier lief <b>nur</b> die ausgesuchte Einstellung,
         einmal. Die Auswahl kannte diesen Abschnitt nicht – so nah kommt man der Wirklichkeit.`)}

      ${abschnitt('Lernteil – hier wurde ausgesucht', r.lern, r,
        `Die ersten ${nf(0).format(r.takteLernen)} Takte (je ${esc(r.taktName)}). Auf diesem Abschnitt wurden alle Einstellungen
         ausprobiert, deshalb ist diese Zahl <b>geschönt</b>: Die beste von vielen sieht immer gut aus.`)}

      ${window.handelsbild.platz(r.diagramm, 'trHandelsbild')}

      <div id="trVerlaufPlatz"></div>

      ${grundstockBlock(r)}

      ${r.warnung ? `<p class="neg klapp-halt" style="font-weight:600">⚠ ${esc(r.warnung)}</p>` : ''}

      <div class="probe-kopf" style="margin-top:14px">
        <b>Gewählt wurde: ${esc(g.name)}${r.abgeleitetGewonnen ? ' ★' : ''}</b> – Lernfenster ${nf(0).format(g.lernfenster)} Takte,
        ${nf(0).format(g.episoden)} Durchgänge. Einsatz ${money(r.einsatz, r.waehrung)} je Stufe,
        ${r.stufen} Stufen, Notbremse ${esc(r.bremse ? r.bremse.name : p1(r.verlust) + ' % unter dem Einstand')}${
          r.verkaufAnteil < 100 ? `, Verkauf von je ${p1(r.verkaufAnteil)} % des Bestands` : ''}${
          r.pause > 0 ? `, Pause von ${nf(0).format(r.pause)} Takten nach dem Ausstieg (rund
            ${nf(0).format(r.pauseTage)} Kalendertage)` : ''}.
      </div>

      ${quoteBlock(r)}
      ${auswahlBlock(r)}
      ${weitblickBlock(r)}
      ${bremsBlock(r)}
      ${sturmBlock(r)}
      ${haltenBlock(r)}
      ${mitnahmeBlock(r)}
      ${kaufSatzBlock(r)}
      ${stufenBlock(r)}
      ${rasterBlock(r)}
      ${fruehBlock(r)}
      ${pauseVergleich(r)}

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

      ${kann('korbtraining') ? `<p class="muted" style="margin:14px 0 0">Noch ein Wertpapier in Feld 1 dazu,
        und das Training rechnet den <b>Korb</b>: beide Lerner zusammen, dazu die Frage, wie zwischen ihnen
        umgeschichtet wird.</p>` : ''}

      ${r.grundstock ? `<p class="muted" style="margin:12px 0 0"><b>Der Grundstock geht nicht mit in Agent und Fonds.</b> Sie bekommen
        nur das Geld des Lerners (${money(r.grundstock.lerner, r.waehrung)}). Den Grundstock kaufst du selbst: ${money(r.grundstock.geld, r.waehrung)}, danach liegen lassen.</p>` : ''}
      <div class="btns" style="margin-top:14px">
        <button class="btn ghost" id="trNochmal">Noch einmal rechnen</button>
        ${kann('fonds') ? '<button class="btn ghost" id="trFonds">Als Fonds aufheben</button>' : ''}
        ${kann('fonds') && kann('fondskaufen') && r.taktTag
          ? '<button class="btn ghost" id="trFondsAgenten">Aufheben und mit Kaufspanne anlegen</button>' : ''}
        ${window.vorlagen?.moeglich() ? '<button class="btn ghost" id="trVorlage">Als Vorlage speichern</button>' : ''}
        ${r.taktTag
          ? '<button class="btn" id="trUebernehmen">Als echten Agenten übernehmen</button>'
          : '<button class="btn" id="trTagesTakt">Mit Tagestakt neu rechnen</button>'}
      </div>
      <small class="hint">${r.taktTag
        ? 'Übernehmen legt einen Agenten an, der <b>nur Vorschläge macht</b> – handeln darf er erst, '
          + 'wenn du das unter „Eigene Fonds“ bei „Laufende Agenten“ umstellst. Den Umweg über einen Fonds brauchst du nur, wenn '
          + 'du eine <b>Kaufspanne</b> setzen willst – zwei Kurse, zwischen denen überhaupt gekauft werden '
          + 'darf; die gibt es nur dort.'
        : `Übernehmen geht nur aus dem Tagestakt: Der Agent im laufenden Spiel lernt immer auf Tageskerzen. `
          + `Ein Lernfenster von ${nf(0).format(r.gewaehlt.lernfenster)} Takten wären dort `
          + `${nf(0).format(r.gewaehlt.lernfenster)} Börsentage statt „${esc(r.taktName)}“ – also etwas ganz `
          + `anderes. Die anderen Takte sind zum Ausprobieren da.`}</small>
    </div>`;
    klappbar($('#trErgebnis > .panel'));
    window.handelsbild.zeigen($('#trHandelsbild'), r.diagramm, { waehrung: r.waehrung, grundstock: !!r.grundstock });
    $('#trNochmal').onclick = starten;

    if ($('#trFonds')) $('#trFonds').onclick = () => fondsAufheben(false);
    if ($('#trFondsAgenten')) $('#trFondsAgenten').onclick = () => fondsAufheben(false, true);
    if ($('#trVorlage')) $('#trVorlage').onclick = () => window.vorlagen.speichern('tr');
    if ($('#trUebernehmen')) $('#trUebernehmen').onclick = uebernehmen;
    if ($('#trTagesTakt')) $('#trTagesTakt').onclick = () => {
      T.takt = TAKT_UEBERNEHMBAR;
      waehlen();
      starten();
    };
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
        // Ohne die Kauffreude handelte der echte Agent anders als das Training, das ihn empfohlen hat.
        kauffreude: r.kaufFreude ?? 0,
        // Und ohne den Takt hieße das Lernfenster beim Agenten etwas anderes als hier: 800 Takte
        // im Stundentraining sind rund vier Monate, 800 Börsentage wären gut drei Jahre.
        takt: r.takt || '1d',
        // Und das Stufenprofil: Ohne es setzte der Agent gleichmäßig, obwohl die Zahl oben mit
        // einer ganz anderen Verteilung über die vier Stufen erzielt wurde.
        stufenprofil: r.stufenProfil || 'gleich',
        // Die gefundene Lageeinteilung muss mit: Eine Tabelle, die mit anderen Lagegrenzen
        // gelernt wurde, meint eine andere Marktlage.
        rasterWeite: r.raster?.weite || 1,
        // Die Gewinnmitnahme als zweiter Satz – sie steht neben der Notbremse, nicht an ihrer Stelle.
        satz2: r.mitnahme?.satz || '',
        mindestHalten: r.halten?.takte || 0,
        sturmFaktor: r.sturm?.faktor || 0,
        sturmRaus: !!r.sturm?.raus,
        // Die Kauffreude gehört dazu wie die Notbremse: Die Zahlen oben sind MIT ihr entstanden.
        // Sie fehlte hier, und deshalb kam jeder aufgehobene Fonds mit Kauffreude 0 heraus –
        // also mit einer anderen Regel als der, die geprüft wurde.
        kauffreude: r.kaufFreude ?? 0,
        kaufSatz: r.kaufSatz?.id || '',
        q: { lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle, weitblick: r.gewaehlt.weitblick || 0, fein: !!r.gewaehlt.fein, wissen: !!r.gewaehlt.wissen },
      });
      toast('Agent angelegt', `${r.name || r.symbol} – er macht ab jetzt Vorschläge`, 'ok');
      await refresh();
      setView('agent');
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  /* ───────── Fonds ─────────
     Das Ergebnis eines Trainings aufheben: durchnummeriert, im Reiter „Fonds“ (fonds.js), im
     Spielstand (Services/Boerse/BoersenSpielFonds.cs). Hier wird nur zusammengetragen, was dort
     stehen soll – gerechnet wird nichts Neues, der Fonds hält genau die Zahlen fest, die du
     gerade siehst.

     Eine Umrechnung gibt es doch: „Einsatz“ heißt im Fonds immer *je Stufe und Papier*, weil ein
     Agent im Spiel genau das als seinen Einsatz bekommt. Im Formular steht dagegen die Summe für
     alle Papiere zusammen. */
  /// Was ein Fonds über ein Ergebnis wissen muss: fürs Aufheben und für jede Zeile im Verlauf
  function fondsDaten(r, korb) {
    // Die Agenten eines Fonds handeln nur; der Grundstock bleibt draußen, also auch aus Geld und Zahlen.
    const gs = r.grundstock;
    const zahlen = a => Object.fromEntries(['endwert', 'ertrag', 'halten', 'haltenErtrag', 'rueckschlag', 'kaeufe', 'verkaeufe', 'notbremsen', 'umschichtungen'].map(f => [f, a[f] || 0]));
    const nurLerner = (a, t) => !gs ? a : { ...a, endwert: t.lernerEnde, ertrag: t.lernerErtrag, rueckschlag: t.lernerRueckschlag,
      halten: gs.lerner * (1 + a.haltenErtrag / 100) };
    const papiere = korb
      ? r.papiere.map(x => ({
        symbol: x.symbol, name: x.name, einstellung: x.einstellung.name,
        abgeleitet: !!x.einstellung.abgeleitet,
        lernfenster: x.einstellung.lernfenster, episoden: x.einstellung.episoden,
        weitblick: x.einstellung.weitblick || 0, fein: TIEF, wissen: !!r.wissen,
        neuAlle: x.einstellung.neuAlle,
        beitrag: x.beitrag, haltAnteil: x.haltAnteil,
        schwankung: x.analyse?.schwankungJahr || 0, verlustVorschlag: x.analyse?.verlust || 0,
        pause: x.einstellung.pause || 0, kaufSatz: x.einstellung.kaufSatz || '',
      }))
      : [{
        symbol: r.symbol, name: r.name, einstellung: r.gewaehlt.name,
        abgeleitet: !!r.abgeleitetGewonnen,
        lernfenster: r.gewaehlt.lernfenster, episoden: r.gewaehlt.episoden, neuAlle: r.gewaehlt.neuAlle, weitblick: r.gewaehlt.weitblick || 0, fein: !!r.gewaehlt.fein, wissen: !!r.gewaehlt.wissen,
        beitrag: 0, haltAnteil: 0,
        schwankung: r.analyse?.schwankungJahr || 0, verlustVorschlag: r.analyse?.verlust || 0,
        pause: r.pause || 0, kaufSatz: r.kaufSatz?.id || '',
      }];
    // Im Korb ist „einsatz“ die Summe für alle, im Einzel-Training schon der Betrag je Stufe.
    const jeStufe = korb
      ? r.einsatz / Math.max(1, papiere.length * r.stufen)
      : r.einsatz;
    return {
      art: korb ? 'korb' : 'einzel',
      takt: r.takt, von: r.von, bis: r.bis,
      takteLernen: r.takteLernen, taktePruefen: r.taktePruefen,
      start: gs ? gs.lerner : r.start, einsatz: Math.round(jeStufe * 100) / 100, stufen: r.stufen,
      verlust: r.verlust, verkaufAnteil: r.verkaufAnteil, satz: r.satz,
      stufenprofil: r.stufenProfil || 'gleich',
      // Die gefundene Lageeinteilung muss mit: Eine Tabelle, die mit anderen Lagegrenzen
      // gelernt wurde, meint eine andere Marktlage.
      rasterWeite: r.raster?.weite || 1,
      // Die Gewinnmitnahme als zweiter Satz – sie steht neben der Notbremse, nicht an ihrer Stelle.
      satz2: r.mitnahme?.satz || '',
      mindestHalten: r.halten?.takte || 0,
      sturmFaktor: r.sturm?.faktor || 0,
      sturmRaus: !!r.sturm?.raus,
      // Die Kauffreude gehört dazu wie die Notbremse: Die Zahlen oben sind MIT ihr entstanden.
      // Sie fehlte hier, und deshalb kam jeder aufgehobene Fonds mit Kauffreude 0 heraus –
      // also mit einer anderen Regel als der, die geprüft wurde.
      kauffreude: r.kaufFreude ?? 0,
      umschichtung: korb ? r.gewaehlt.id : null,
      umschichtungName: korb ? r.gewaehlt.name : null,
      umschichtungErklaerung: korb ? r.gewaehlt.erklaerung : null,
      papiere,
      lern: zahlen(nurLerner(r.lern, gs?.lern)), pruefung: zahlen(nurLerner(r.pruefung, gs?.pruefung)),
      notiz: korb
        ? `Korb aus ${papiere.length} Papieren, Umschichtung „${r.gewaehlt.name}“${gs
          ? `. Nur der Lerner-Teil; dazu gehört ein Grundstock von ${money(gs.geld, r.waehrung)}, den du selbst kaufst und liegen lässt` : ''}`
        : `Einzel-Training ${r.gewaehlt.name}${gs
          ? `. Nur der Lerner-Teil; dazu gehört ein Grundstock von ${money(gs.geld, r.waehrung)}, den du selbst kaufst und liegen lässt` : ''}`,
    };
  }
  /// @param direkt true: nach dem Aufheben gleich zum Kaufbogen dieses Fonds springen. Gekauft
  ///        wird dort **nicht** von selbst – Betrag, Handelsart und Kaufspanne gehören dem Nutzer,
  ///        und ein Knopf im Trainingsergebnis, der Geld ausgibt, wäre eine böse Überraschung.
  async function fondsAufheben(korb, direkt = false) {
    const r = korb ? T.korb : T.ergebnis;
    if (!r) return;
    const knopf = $(direkt ? (korb ? '#trKorbFondsAgenten' : '#trFondsAgenten')
      : (korb ? '#trKorbFonds' : '#trFonds'));
    if (knopf) knopf.disabled = true;
    try {
      const a = await api.post('/api/agent/fonds', fondsDaten(r, korb));
      await refresh();
      if (TIEF) await window.parent.refresh();
      if (direkt && window.fondsOeffnen) {
        toast(`${a.name} aufgehoben`, 'Unten im Kaufbogen Betrag, Handelsart und Kaufspanne festlegen', 'ok');
        (TIEF ? window.parent : window).fondsOeffnen(a.id);
      } else {
        toast(`${a.name} aufgehoben`, 'Im Reiter „Fonds“ liegt er zum Vergleichen bereit', 'ok');
        if (await fragen(`${a.name} ist angelegt. Jetzt zum Reiter „Fonds“ wechseln?`)) setView('fonds');
      }
    } catch (e) {
      toast('Fehler', e.message, 'err');
    } finally {
      if (knopf) knopf.disabled = false;
    }
  }

  /* ───────── Verlauf: was schon gerechnet wurde ─────────
     Gebaut wie der Verlauf im Taschenrechner (wwwroot/werkzeuge/rechner): Jede Rechnung bleibt
     stehen, die neueste oben, zum Wiederverwenden anklicken. In jeder Zeile steht gleich das,
     worum es geht – was der Lerner im Prüfteil gebracht hat und was bloßes Halten gebracht hätte,
     beides in Prozent, dazu der Unterschied in Prozentpunkten.

     Warum überhaupt: Nach dem dritten Lauf weiß niemand mehr, was der erste ergeben hat. Ohne
     diese Liste vergleicht man aus dem Gedächtnis – und erinnert sich vor allem an die guten Zahlen.

     Die Liste liegt im Browser (localStorage), nicht im Spielstand. Sie ist eine Arbeitsnotiz; ein
     Ergebnis, das wirklich bleiben soll, gehört mit „Als Fonds aufheben“ in den Reiter „Fonds“. */
  const VERLAUF_SCHLUESSEL = 'boerse-training-verlauf' + (TIEF ? '-tief' : '');
  // 250 statt 40: Seit es die Massenabfertigung gibt, kann ein einziger Nachmittag mehr als
  // vierzig Läufe erzeugen, und dann fiele die eigene Arbeit von gestern sofort heraus.
  const VERLAUF_MAX = 1000, VERLAUF_ZEIGEN = 100;   // alle zu zeichnen machte die Seite bei jedem neuen Ergebnis träge
  let vlAlle = false;

  let verlauf = [];
  try {
    const roh = JSON.parse(localStorage.getItem(VERLAUF_SCHLUESSEL) || '[]');
    // Nur vollständige Zeilen – an einer halben Zeile würde das Zeichnen scheitern und mit ihm der
    // ganze Reiter.
    if (Array.isArray(roh)) verlauf = roh.filter(e => e && e.pruef && e.lern && Array.isArray(e.papiere));
  } catch { verlauf = []; }

  function verlaufSichern() {
    // Ist der Speicher des Browsers voll, fallen die ältesten heraus, statt dass ab da nichts mehr gespeichert wird.
    for (let i = 0; i < 6; i++) {
      try { localStorage.setItem(VERLAUF_SCHLUESSEL, JSON.stringify(verlauf)); return; }
      catch { if (verlauf.length < 20) return; verlauf = verlauf.slice(Math.ceil(verlauf.length / 4)); }
    }
  }

  /* Ein fertiges Ergebnis in den Verlauf legen. Gerechnet wird hier nichts: Es werden genau die
     Zahlen festgehalten, die oben im Ergebnis stehen. */
  /// @param form Formularwerte von damals, wenn die Rechnung aus der Warteschlange kommt
  function verlaufMerken(r, korb, auto, form = anfrage(!!auto).form) {
    if (!r || !r.pruefung || !r.lern) return;
    verlauf.push({
      ts: Math.floor(Date.now() / 1000),
      korb: !!korb,
      auto: !!auto,
      papiere: (korb ? r.papiere : [{ symbol: r.symbol, name: r.name }])
        .map(x => ({ symbol: x.symbol, name: x.name || x.symbol })),
      takt: r.takt, taktName: r.taktName, jahre: form.jahre, charakter: form.charakter,
      von: r.von, bis: r.bis, waehrung: r.waehrung,
      start: r.start, stufenprofil: r.stufenProfil || '', grundstock: r.grundstock?.prozent || 0,
      // „Einsatz“ meint im Korb schon die Summe für alle Papiere, im Einzel-Training den Betrag je
      // Stufe. Im Formular steht beides Mal die Summe – also hier gleich umrechnen.
      imMarkt: korb ? r.einsatz : r.einsatz * r.stufen,
      verlust: r.verlust, verkaufAnteil: r.verkaufAnteil,
      kaufFreude: r.kaufFreude ?? 0, freudeFest: !!r.freudeFest, stufenFest: !!r.stufenZahlFest, kursFest: !!r.kursFest, kursStaerke: r.kursStaerke || 0, stufenZahl: r.stufenZahl || r.stufen || 4, quoteZiel: r.quoteZiel || null,
      pauseArt: form.pauseArt, pauseEigen: form.pauseEigen, seed: r.auswahl?.seed || '',
      einstellung: r.gewaehlt?.name || '',
      raster: r.raster?.weite || 0, haltenTakte: r.halten?.takte ?? null, wissen: !!(r.gewaehlt?.wissen || r.wissen),   // für „In Live verbessern“
      lern: { ertrag: r.lern.ertrag, haltenErtrag: r.lern.haltenErtrag },
      pruef: { ertrag: r.pruefung.ertrag, haltenErtrag: r.pruefung.haltenErtrag },
      fonds: fondsDaten(r, korb),   // die Regeln, damit die Zeile später noch ein Fonds werden kann
    });
    if (verlauf.length > VERLAUF_MAX) verlauf = verlauf.slice(-VERLAUF_MAX);
    verlaufSichern();
    verlaufZeichnen();
    window.autoPruefen.sammeln(TIEF ? 'tief' : 'kauf', verlauf.at(-1).papiere, r.pruefung.ertrag - r.pruefung.haltenErtrag, () => T.laeuft);
  }

  function verlaufZeile(e, i) {
    const unterschied = e.pruef.ertrag - e.pruef.haltenErtrag;
    const namen = e.papiere.map(x => x.name || x.symbol);
    return `<tr>
      <td>${kann('livemehrere') ? `<input type="checkbox" data-vwahl="${i}" aria-label="${esc(namen[0] || '')} auswählen"${vlWahl.has(e) ? ' checked' : ''} style="width:auto;margin:0 6px 0 0">` : ''}${dt(e.ts)}<br><span class="muted">${e.korb ? 'Korb · ' : ''}${e.auto ? 'Automatik · ' : ''}${esc(e.einstellung || '–')}${
        e.kaufFreude > 0 ? ` · Kauffreude ${nf(0).format(e.kaufFreude)}` : ''}${e.grundstock > 0 ? ` · Grundstock ${nf(0, 1).format(e.grundstock)} %` : ''}${e.wissen ? ' · gemeinsames Wissen' : ''}${e.seed ? ` · Seed ${esc(e.seed)}` : ''}</span></td>
      <td title="${esc(namen.join(', '))}">${namen.length === 1 && e.papiere[0].symbol ? kursLink(e.papiere[0].symbol, namen[0]) : `<b>${esc(namen[0] || '–')}</b>`}${namen.length > 1
        ? `<br><span class="muted">+ ${esc(e.papiere.slice(1).map(x => x.symbol).join(', '))}</span>`
        : `<br><span class="muted">${esc(e.papiere[0]?.symbol || '')}</span>`}</td>
      <td class="muted">${esc(e.taktName || e.takt || '')}<br>${dt(e.von, false)}–${dt(e.bis, false)}</td>
      <td class="r ${klasse(e.pruef.ertrag)}" data-t="Wertsteigerung"><b>${proz(e.pruef.ertrag)}</b><br>
        <span class="muted">Lernteil ${proz(e.lern.ertrag)}</span></td>
      <td class="r ${klasse(e.pruef.haltenErtrag)}" data-t="Nur halten">${proz(e.pruef.haltenErtrag)}<br>
        <span class="muted">Lernteil ${proz(e.lern.haltenErtrag)}</span></td>
      <td class="r ${klasse(unterschied)}" data-t="Unterschied"><b>${proz(unterschied)}</b><br>
        <span class="muted">Prozentpunkte</span></td>
      <td class="r"><button type="button" class="btn ghost small" data-vl="${i}">Werte laden</button>
        <button type="button" class="btn ghost small" data-vz="${i}" title="${e.papiere.length > 1 ? 'Alle Aktien dieser Zeile' : 'Diese Aktie'} mit Takt und Zeitraum übernehmen">Auf Zeitspanne prüfen</button>
        ${!kann('liveergebnis') ? '' : e.papiere.length > 1
          ? `<select class="btn ghost small" data-vlive="${i}" aria-label="Aktien des Korbs in Live verbessern"><option value="">In Live verbessern …</option>${kann('livemehrere') ? `<option value="alle">Alle ${e.papiere.length} gemeinsam</option>` : ''}${e.papiere.map((x, n) => `<option value="${n}">${esc(x.name || x.symbol)}</option>`).join('')}</select>`
          : `<button type="button" class="btn ghost small" data-vlive="${i}" title="Aktie, Takt, Zeitspanne und die gefundene Einstellung in den Live-Modus übernehmen">In Live verbessern</button>`}
        <button type="button" class="btn ghost small" data-vw="${i}" title="Diese Zeile löschen">✕</button></td>
    </tr>`;
  }

  /* ───────── Sortieren und Filtern im Verlauf ─────────
     Die Grundordnung bleibt „neueste zuerst“ – der Verlauf ist zuerst ein Protokoll. Auf
     Knopfdruck lässt er sich aber nach dem Ertrag ordnen, und dann ist er eine Rangliste der
     eigenen Läufe. Der Filter „nur positive“ versteckt dabei nichts, was man nicht sieht: Die
     Zahl darüber nennt immer, wie viele Zeilen ausgeblendet sind. */
  let vlSortierung = 'neu';     // neu | pruef | unterschied
  let vlNurPositive = false;
  const vlWahl = new Set();     // angehakte Zeilen, für „Gemeinsam in Live verbessern“

  function verlaufGeordnet() {
    let paare = verlauf.map((e, i) => ({ e, i }));
    if (vlNurPositive) paare = paare.filter(p => p.e.pruef.ertrag > 0);
    if (vlSortierung === 'pruef') paare.sort((a, b) => b.e.pruef.ertrag - a.e.pruef.ertrag);
    else if (vlSortierung === 'unterschied')
      paare.sort((a, b) => (b.e.pruef.ertrag - b.e.pruef.haltenErtrag)
        - (a.e.pruef.ertrag - a.e.pruef.haltenErtrag));
    else paare.reverse();
    return paare;
  }

  /* Der Verlauf steht im Ergebnis direkt unter dem Lernteil, ohne Ergebnis über der Warteschlange. Jedes neue
     Ergebnis überschreibt #trErgebnis und nähme den Kasten mit; der Beobachter setzt ihn sofort wieder ein. */
  let vlKasten = null;
  function verlaufEinordnen() {
    if (!vlKasten) {
      vlKasten = $('#trVerlauf');
      if (!vlKasten) return;
      new MutationObserver(verlaufEinordnen).observe($('#trErgebnis'), { childList: true });
    }
    const platz = $('#trVerlaufPlatz');
    if (platz) { if (vlKasten.parentNode !== platz) platz.append(vlKasten); }
    else if (vlKasten.nextElementSibling !== $('#trSchlange')) $('#trSchlange').before(vlKasten);
  }

  /* Dieselbe Rechnung mit mehreren Seeds. Zwischen dem besten und dem schlechtesten Seed lagen in 148 gemessenen Fällen
     im Mittel 25 Punkte, und der beste im Lernteil war danach nicht besser als irgendeiner. Ehrlich ist nur der Durchschnitt. */
  function seedSchnitt() {
    const g = new Map();
    for (const e of verlauf) {
      if (!e.seed) continue;
      const k = JSON.stringify([e.papiere.map(x => x.symbol), e.takt, e.jahre, dt(e.bis, false), e.charakter, e.start, e.grundstock || 0, !!e.wissen, !!e.auto, e.pauseArt,
        e.freudeFest ? e.kaufFreude : null, e.stufenFest ? e.stufenZahl : null, e.kursFest ? e.kursStaerke : null, e.quoteZiel || null]);
      if (!g.has(k)) g.set(k, new Map());
      g.get(k).set(e.seed, e);
    }
    const mittel = x => x.reduce((a, b) => a + b, 0) / x.length;
    const zeilen = [...g.values()].filter(x => x.size > 1).slice(-5).reverse().map(x => {
      const l = [...x.values()], e = l[0], w = l.map(y => y.pruef.ertrag), m = mittel(w), h = mittel(l.map(y => y.pruef.haltenErtrag));
      return `<tr><td><b>${esc(e.papiere.map(y => y.name || y.symbol).join(', '))}</b><br><span class="muted">${esc(e.taktName || e.takt || '')} · ${nf(0).format(l.length)} Seeds${e.wissen ? ' · gemeinsames Wissen' : ''}</span></td>
        <td class="r ${klasse(m)}" data-t="Durchschnitt"><b>${proz(m)}</b></td><td class="r" data-t="Von bis">${proz(Math.min(...w))} bis ${proz(Math.max(...w))}</td>
        <td class="r ${klasse(h)}" data-t="Nur halten">${proz(h)}</td></tr>`;
    });
    return zeilen.length ? `<h3 style="margin:4px 0">Durchschnitt über mehrere Seeds</h3>
      <p class="muted" style="margin:0 0 6px">Der Seed ist Zufall, sein bestes Ergebnis auch. Verlass dich auf den Durchschnitt, nicht auf den besten Lauf.</p>
      <div class="table-wrap" style="margin-bottom:12px"><table class="tbl"><tr><th>Wertpapier</th><th class="r">Durchschnitt</th><th class="r">Von bis</th><th class="r">Nur halten</th></tr>${zeilen.join('')}</table></div>` : '';
  }

  function verlaufZeichnen() {
    verlaufEinordnen();
    const ziel = vlKasten;
    if (!ziel) return;
    if (!verlauf.length) { ziel.innerHTML = ''; return; }
    const zeilen = verlaufGeordnet();
    const versteckt = verlauf.length - zeilen.length;
    ziel.innerHTML = `<div class="panel">
      <div class="panel-head"><h2>Verlauf</h2>
        <span class="muted">${nf(0).format(verlauf.length)}
          ${verlauf.length === 1 ? 'Rechnung' : 'Rechnungen'} · ${
            vlSortierung === 'pruef' ? 'größte Wertsteigerung zuerst'
            : vlSortierung === 'unterschied' ? 'größter Abstand zum Halten zuerst'
            : 'neueste zuerst'}${versteckt > 0
              ? ` · ${nf(0).format(versteckt)} ausgeblendet` : ''}</span></div>
      <p class="muted" style="margin:0 0 10px">Jede Zeile ist ein gerechnetes Training. Groß steht der
        <b>Prüfteil</b> – die Zahl, die zählt –, klein darunter der geschönte Lernteil. Daneben, was
        <b>nur halten</b> im selben Zeitraum ergeben hätte: Erst der Vergleich sagt, ob der Lerner etwas
        gekonnt hat oder nur in einem steigenden Markt saß. „Werte laden“ legt die Einstellungen einer
        Zeile zurück ins Formular.</p>
      <div class="btns" style="margin-bottom:8px">
        <button type="button" class="btn ghost small${vlSortierung === 'neu' ? ' gewaehlt' : ''}"
          data-vs="neu" title="Die Grundordnung: zuletzt gerechnet zuerst">Neueste zuerst</button>
        <button type="button" class="btn ghost small${vlSortierung === 'pruef' ? ' gewaehlt' : ''}"
          data-vs="pruef" title="Nach dem Prüfteil, größter Ertrag zuerst">Wertsteigerung ↓</button>
        <button type="button" class="btn ghost small${vlSortierung === 'unterschied' ? ' gewaehlt' : ''}"
          data-vs="unterschied" title="Nach dem Vorsprung gegenüber bloßem Halten">Abstand zum Halten ↓</button>
        ${window.papierWahl.oberste(TIEF ? 'tief' : 'kauf', TRAINING, zeilen.flatMap(z => wahlPapiere(z.e)), true)}
        <button type="button" class="btn ghost small${vlNurPositive ? ' gewaehlt' : ''}"
          data-vp="1" title="Nur Läufe mit positivem Prüfteil">Nur positive</button>
      </div>
      ${seedSchnitt()}
      <div id="trWahlLeiste" class="btns links" style="margin-bottom:8px"></div>
      <div class="table-wrap vl-liste"><table class="tbl vl">
        <tr class="vl-kopf"><th>Gerechnet</th><th>Wertpapier</th><th>Takt und Zeitraum</th>
          <th class="r">Wertsteigerung</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th></th></tr>
        ${(vlAlle ? zeilen : zeilen.slice(0, VERLAUF_ZEIGEN)).map(z => verlaufZeile(z.e, z.i)).join('')}
      </table></div>
      ${!vlAlle && zeilen.length > VERLAUF_ZEIGEN ? `<button type="button" class="btn ghost small" id="trVerlaufAlle" style="margin-top:8px">Alle ${nf(0).format(zeilen.length)} zeigen</button>` : ''}
      <div class="btns" style="margin-top:12px">
        <button type="button" class="btn ghost" id="trVerlaufCsv">Als CSV speichern</button>
        <button type="button" class="btn ghost" id="trVerlaufKopie">Kopieren</button>
        <button type="button" class="btn ghost" id="trVerlaufLeer">Verlauf leeren</button>
      </div>
      <small class="hint">Der Verlauf liegt nur in diesem Browser und nur für dieses Gerät – er ist eine
        Arbeitsnotiz, kein Teil des Spielstands. Es bleiben die letzten ${nf(0).format(VERLAUF_MAX)}
        Rechnungen stehen, ältere fallen von selbst heraus.</small>
    </div>`;

    if ($('#trVerlaufAlle')) $('#trVerlaufAlle').onclick = () => { vlAlle = true; verlaufZeichnen(); };
    $$('#trVerlauf [data-vs]').forEach(b => b.onclick = () => {
      vlSortierung = b.dataset.vs;
      verlaufZeichnen();
    });
    const vlPos = $('#trVerlauf [data-vp]');
    if (vlPos) vlPos.onclick = () => { vlNurPositive = !vlNurPositive; verlaufZeichnen(); };
    $$('#trVerlauf [data-vl]').forEach(b => b.onclick = () => verlaufLaden(verlauf[+b.dataset.vl]));
    $$('#trVerlauf [data-vz]').forEach(b => b.onclick = () => {
      const e = verlauf[+b.dataset.vz];
      (TIEF ? window.parent : window).zeitspannePruefen({ papiere: e.papiere, jahre: e.jahre, takt: e.takt, taktName: e.taktName, von: e.von, bis: e.bis, woher: 'aus dem Verlauf' });
    });
    $$('#trVerlauf [data-vlive]').forEach(b => {
      if (b.tagName === 'SELECT') b.onchange = () => { const e = verlauf[+b.dataset.vlive]; if (b.value === 'alle') alleInLive([e]); else if (b.value !== '') inLive(e, +b.value); b.value = ''; };
      else b.onclick = () => inLive(verlauf[+b.dataset.vlive], 0);
    });
    $$('#trVerlauf [data-vwahl]').forEach(b => b.onchange = () => { const e = verlauf[+b.dataset.vwahl]; if (b.checked) vlWahl.add(e); else vlWahl.delete(e); wahlLeiste(); });
    wahlLeiste();
    $$('#trVerlauf [data-vw]').forEach(b => b.onclick = () => {
      vlWahl.delete(verlauf[+b.dataset.vw]);
      verlauf.splice(+b.dataset.vw, 1);
      verlaufSichern();
      verlaufZeichnen();
    });
    $('#trVerlaufCsv').onclick = () => {
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob(['\ufeff' + verlaufCsv()], { type: 'text/csv' }));
      a.download = TRAINING.toLowerCase() + '-verlauf.csv';
      a.click();
      URL.revokeObjectURL(a.href);
    };
    $('#trVerlaufKopie').onclick = async () => {
      try {
        await navigator.clipboard.writeText(verlaufCsv());
        toast('Verlauf kopiert', 'Lässt sich in eine Tabelle einfügen', 'ok');
      } catch { toast('Kopieren ging nicht', 'Dieser Browser erlaubt es hier nicht – nimm „Als CSV speichern“.', 'err'); }
    };
    $('#trVerlaufLeer').onclick = async () => {
      if (!await fragen(`Alle ${verlauf.length} Zeilen des Verlaufs löschen?`)) return;
      verlauf = [];
      vlWahl.clear();
      verlaufSichern();
      verlaufZeichnen();
    };
  }

  /* Dasselbe wie in der Tabelle, nur als Datei – mit Semikolon und Komma als Dezimalzeichen, damit
     eine deutsche Tabellenkalkulation es ohne Nachfragen richtig liest. */
  /// Ein Ergebnis in den Live-Modus. Der Server rundet auf die Werte, die Live kennt (BoersenMeister.AusErgebnis).
  const liveSeite = () => (TIEF ? window.parent : window);
  function inLive(e, n) {
    const x = e.papiere[n], w = fuerLive(e);
    liveSeite().liveAktie(x.symbol, x.name || x.symbol, w.takt, e.jahre, w.werte, `${TRAINING}, ${dt(e.ts)}, Prüfteil ${proz(e.pruef.ertrag)}`);
  }
  /// Mehrere Zeilen auf einmal: alle Aktien in einem Lauf, jede behält ihre eigene Einstellung. Live rechnet nur in einem Takt, es gilt der häufigste.
  function alleInLive(zeilen) {
    const papiere = [...new Map(zeilen.flatMap(e => e.papiere).map(x => [x.symbol, x])).values()];
    if (papiere.length > 30) { toast('Zu viele Aktien', `Gemeinsam gehen höchstens 30, gewählt sind ${papiere.length}.`, 'err'); return; }
    const w = zeilen.map(e => ({ e, ...fuerLive(e) }));
    const haeufigster = l => [...l.reduce((m, v) => m.set(v, (m.get(v) || 0) + 1), new Map())].sort((a, b) => b[1] - a[1])[0][0];
    const takt = haeufigster(w.map(x => x.takt)), jahre = haeufigster(w.filter(x => x.takt === takt).map(x => x.e.jahre));
    // Jedes Ergebnis tritt nur bei seinen eigenen Aktien an.
    const werte = w.map(x => ({ ...x.werte, symbole: x.e.papiere.map(p => p.symbol) }));
    liveSeite().liveAktien(papiere, takt, jahre, werte, zeilen.length === 1 ? `${TRAINING}, Korb vom ${dt(zeilen[0].ts)}, Prüfteil ${proz(zeilen[0].pruef.ertrag)}` : `${zeilen.length} Ergebnisse aus dem ${TRAINING}`);
    if (new Set(w.map(x => `${x.takt}|${x.e.jahre}`)).size > 1) toast('Verschiedene Takte oder Zeitspannen', 'Live rechnet alle Aktien gleich. Übernommen wurde, was am häufigsten vorkam.', 'info');
  }
  /// Jede Aktie einer Zeile mit ihren Regeln. Aus einem Korb werden einzelne Papiere; Zeilen von vor dem 27.12.2026 haben keine Regeln.
  function wahlPapiere(e) {
    return e.papiere.map(x => {
      const p = e.fonds?.papiere?.find(q => q.symbol === x.symbol);
      return { s: x.symbol, n: x.name || x.symbol, ...(p ? { f: { daten: { ...e.fonds, papiere: [p], art: 'einzel' } } } : {}) };
    });
  }
  /// Die Leiste über der Tabelle; nur sie wird beim Anhaken neu gezeichnet.
  function wahlLeiste() {
    const z = $('#trWahlLeiste');
    if (!z || !kann('livemehrere')) return;
    for (const e of vlWahl) if (!verlauf.includes(e)) vlWahl.delete(e);
    const n = new Set([...vlWahl].flatMap(e => e.papiere.map(x => x.symbol))).size;
    z.innerHTML = n ? `<button type="button" class="btn small" data-wl="live">${n === 1 ? '1 Aktie' : `${n} Aktien gemeinsam`} in Live verbessern</button>
      ${kann('eigeneindizes') ? '<button type="button" class="btn ghost small" data-wl="index">Als Index anlegen</button>' : ''}${kann('papierwahl') ? '<button type="button" class="btn ghost small" data-wl="fonds">Als Fonds</button>' : ''}
      <button type="button" class="btn ghost small" data-wl="weg">Auswahl aufheben</button>` : '<span class="muted">Hake mehrere Zeilen an: gemeinsam in Live verbessern, als Index oder als Fonds anlegen.</span>';
    z.querySelectorAll('[data-wl]').forEach(b => b.onclick = () => {
      if (b.dataset.wl === 'live') { alleInLive([...vlWahl]); return; }
      if (b.dataset.wl === 'index') { window.papierWahl.alsIndex([...vlWahl].flatMap(wahlPapiere), TRAINING); return; }
      if (b.dataset.wl === 'fonds') { window.papierWahl.alsFonds([...vlWahl].flatMap(wahlPapiere)); return; }
      vlWahl.clear();
      $$('#trVerlauf [data-vwahl]').forEach(x => { x.checked = false; });
      wahlLeiste();
    });
  }
  function fuerLive(e) {
    const takt = /^\d+m$/.test(e.takt) ? `${Math.max(1, Math.round(parseInt(e.takt, 10) / 60))}h` : e.takt;
    const jeTag = takt.endsWith('h') ? 8.5 / parseInt(takt, 10) : takt === '1wk' ? 0.2 : 1 / (parseInt(takt, 10) || 1);
    const runden = +String(e.seed || '').split('-')[1] || 0;
    return { takt, werte: {
      tief: TIEF, wissen: !!e.wissen, auto: e.auto, charakter: e.charakter || 'auto', stufen: e.stufenZahl, kursStaerke: e.kursStaerke || 0, freude: e.kaufFreude || 0,
      ...(e.raster ? { raster: e.raster } : {}), ...(e.haltenTakte != null ? { haltenTage: e.haltenTakte / jeTag } : {}),
      ...(runden ? { runden } : {}), quote: e.quoteZiel?.bis || 0,
    } };
  }

  function verlaufCsv() {
    const kopf = ['Gerechnet', 'Art', 'Wertpapiere', 'Takt', 'Von', 'Bis', 'Gewaehlte Einstellung',
      'Startguthaben', 'Hoechstens im Markt', 'Waehrung', 'Verlustgrenze %', 'Kauffreude',
      'Wertsteigerung Pruefteil %', 'Nur halten Pruefteil %', 'Unterschied Prozentpunkte',
      'Wertsteigerung Lernteil %', 'Nur halten Lernteil %'];
    const z = v => (v == null ? '' : String(v).replace('.', ','));
    const d = ts => new Date(ts * 1000).toLocaleDateString('de-DE');
    const zeilen = verlauf.slice().reverse().map(e => [
      new Date(e.ts * 1000).toLocaleString('de-DE'),
      e.korb ? 'Korb' : 'Einzel',
      e.papiere.map(x => `${x.name} (${x.symbol})`).join(' | '),
      e.taktName || e.takt || '',
      d(e.von), d(e.bis),
      e.einstellung || '',
      z(e.start), z(e.imMarkt), e.waehrung || '', z(e.verlust), z(e.kaufFreude ?? 0),
      z(e.pruef.ertrag.toFixed(2)), z(e.pruef.haltenErtrag.toFixed(2)),
      z((e.pruef.ertrag - e.pruef.haltenErtrag).toFixed(2)),
      z(e.lern.ertrag.toFixed(2)), z(e.lern.haltenErtrag.toFixed(2)),
    ]);
    return [kopf, ...zeilen].map(r => r.map(c => `"${String(c).replace(/"/g, '""')}"`).join(';')).join('\n');
  }

  /* Eine Zeile zurück ins Formular – wie das Anklicken einer Rechnung im Taschenrechner. Gerechnet
     wird dabei nichts; das Training startet erst auf Knopfdruck, damit man vorher noch etwas ändern
     kann. Lernfenster und Durchgänge stehen bewusst nicht drin: Die sucht das Training wieder selbst. */
  function verlaufLaden(e) {
    if (!e) return;
    T.papiere = e.papiere.slice(0, MAX_KORB).map(x => ({ symbol: x.symbol, name: x.name || x.symbol }));
    if (taktGueltig(e.takt)) T.takt = e.takt;
    if (JAHRE.some(x => x[0] === e.jahre)) T.jahre = e.jahre;
    if (e.charakter && CHARAKTER.some(x => x[0] === e.charakter)) T.charakter = e.charakter;
    if ($('#trStufenArt')) {
      $('#trStufenArt').value = e.stufenFest ? 'fest' : 'auto';
      if (e.stufenZahl > 0) $('#trStufen').value = String(e.stufenZahl);
    }
    if ($('#trKursStufen')) { if (e.kursFest) kursSetzen(e.kursStaerke || 0); else $('#trKursStufen').value = 'auto'; }
    if ($('#trGrundstock')) $('#trGrundstock').value = inNum(e.grundstock || 0);
    if ($('#trWissen')) $('#trWissen').value = e.wissen ? 'ja' : 'nein';
    geldSetzen(e.start, e.stufenprofil);
    // Der Vorschlag „so viel im Markt“ geht nicht mehr in ein Einsatzfeld – es gibt keines
    // mehr. Er steht weiter im Analysetext.
    void e;
    if (e.verlust > 0) $('#trVerlust').value = inNum(e.verlust);
    if (e.verkaufAnteil > 0) $('#trVerkaufAnteil').value = inNum(e.verkaufAnteil);
    if ($('#trQuote')) {
      const w = e.freudeFest ? 'f' + (e.kaufFreude ?? 0) : 'auto', z = e.quoteZiel;
      // Gefundene Werte liegen seit dem 27.12.2026 auch zwischen den Stufen der Liste.
      if (![...$('#trKaufFreude').options].some(o => o.value === w)) $('#trKaufFreude').add(new Option(`${nf(0, 2).format(e.kaufFreude)} (gefunden)`, w));
      $('#trKaufFreude').value = w;
      $('#trQuote').value = !z ? 'egal' : (QUOTEN.find(x => x[0] !== 'egal' && x[2] === z.von && x[3] === z.bis && x[0] !== 'eigen') || ['eigen'])[0];
      if (z) { $('#trQuoteVon').value = inNum(z.von); $('#trQuoteBis').value = inNum(z.bis); }
      quoteZeigen();
    } else if ($('#trKaufFreude') && KAUFFREUDE.some(x => x[0] === (e.kaufFreude ?? 0)))
      $('#trKaufFreude').value = String(e.kaufFreude ?? 0);
    const art = $('#trPauseArt');
    if (art && e.pauseArt != null) {
      art.value = e.pauseArt;
      if (e.pauseArt === 'n' && e.pauseEigen > 0) $('#trPause').value = String(e.pauseEigen);
      pauseFeld();
    }
    waehlen();
    $('#trStart2').scrollIntoView({ behavior: 'smooth', block: 'center' });
    toast('Werte übernommen', 'Sie stehen im Formular – unten auf „Training starten“', 'ok');
  }

  /* Einen Fonds zurück ins Formular legen – aufgerufen aus fonds.js. */
  /// @param tagestakt true: nicht den Takt des Fonds übernehmen, sondern den Tagestakt. Für den
  ///        Weg aus der Sackgasse „dieser Fonds ist im Stundentakt gerechnet und lässt sich
  ///        deshalb nicht kaufen“ – sonst müsste der Nutzer den Takt von Hand umstellen und käme
  ///        beim nächsten Versuch genau dort wieder heraus.
  window.trainingFuellen = (f, tagestakt = false, still = false) => {
    if (!f) return;
    T.papiere = (f.papiere || []).slice(0, MAX_KORB).map(x => ({ symbol: x.symbol, name: x.name || x.symbol }));
    if (tagestakt) T.takt = TAKT_UEBERNEHMBAR;
    else if (taktGueltig(f.takt)) T.takt = f.takt;
    if (f.von && f.bis) {
      const jahre = (f.bis - f.von) / 31557600;
      T.jahre = JAHRE.map(x => x[0]).reduce((a, b) => (Math.abs(b - jahre) < Math.abs(a - jahre) ? b : a));
    }
    setView('training');
    aufbauen();
    if (window.risikoModus) window.risikoModus(false);    // ein Fonds gehört zum alten Verfahren
    if ($('#trGrundstock')) $('#trGrundstock').value = '0';   // ein Fonds enthält nie einen Grundstock
    geldSetzen(f.start, f.stufenprofil);
    const imMarkt = f.einsatz * f.stufen * Math.max(1, (f.papiere || []).length);
    void imMarkt;
    if (f.verlust > 0) $('#trVerlust').value = inNum(f.verlust);
    if (f.verkaufAnteil > 0) $('#trVerkaufAnteil').value = inNum(f.verkaufAnteil);
    waehlen();
    // „still“ im Ein-Klick-Weg: Dort rechnet gleich jemand weiter, und „unten auf Training starten“
    // wäre dann eine Anweisung an den Nutzer, die ins Leere geht.
    if (!still) toast(`${f.name} geladen`, tagestakt
      ? 'Takt auf „1 Tag“ gestellt – unten auf „Training starten“, dann lässt er sich kaufen'
      : 'Die Werte stehen im Formular – unten auf „Training starten“', 'ok');
  };

  /* Ein Fonds aus einem feinen Takt in einen kaufbaren verwandeln – in einem Klick.

     Warum es das gibt: Das Kauftraining probiert die Takte selbst durch und wählt den
     ertragreichsten. Das sind fast immer die feinen, weil dort mehr Bewegung drin ist. Gekauft
     werden kann ein Fonds aber nur, wenn sein Takt zu dem passt, in dem die Agenten laufen – sonst
     hieße ein Lernfenster von 2400 Stunden-Takten plötzlich 2400 Börsentage. Die Automatik baute
     also zuverlässig Fonds, die hinterher niemand kaufen konnte, und der Weg heraus waren sechs
     Handgriffe: laden, Takt stellen, rechnen, aufheben, öffnen, kaufen.

     Hier sind es zwei Klicks: dieser und der Kauf. Gerechnet wird wirklich neu – dasselbe Ergebnis
     kann dabei nicht herauskommen, denn im gröberen Takt fällt viel weniger Gebühr an und der Kurs
     läuft je Takt viel weiter. Deshalb entsteht ein **neuer** Fonds; der alte bleibt, damit beide
     nebeneinander stehen und man sieht, was der Taktwechsel gekostet oder gebracht hat. */
  window.trainingNeuRechnen = async (f, takt) => {
    if (!f) return;
    if (T.laeuft) { toast('Es läuft schon eine Rechnung', 'Bitte warten, bis sie fertig ist.', 'err'); return; }
    window.trainingFuellen(f, true, true);
    if (takt && TAKTE.some(x => x[0] === takt)) { T.takt = takt; waehlen(); }
    const mehrPapiere = T.papiere.length > 1;
    toast('Wird neu gerechnet', `${f.name} im Takt „${
      (TAKTE.find(x => x[0] === T.takt) || ['', T.takt])[1]}“ – das dauert einen Moment`, 'ok');
    const geklappt = mehrPapiere ? await korbStarten() : await starten();
    if (!geklappt) {
      toast('Nicht gerechnet', 'Die Rechnung ist nicht durchgelaufen – der Grund steht im Ergebnisfeld.', 'err');
      return;
    }
    await fondsAufheben(mehrPapiere, true);
  };

  window.trainingAnzeigen = v => { if (v === 'training') aufbauen(); };
})();
