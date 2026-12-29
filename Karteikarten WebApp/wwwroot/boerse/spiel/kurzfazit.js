'use strict';
/* Börsenspiel – „Kurz gesagt“ in „Auf Zeitspanne prüfen“: Wie steht die Aktie heute da, was hat die Prüfung ergeben und wie wurde gerechnet?
   Die Lage kommt vom Server (Services/Boerse/BoersenLage.cs), alles Übrige aus dem Ergebnis der Prüfung (autosaetze.js). */
window.kurzfazit = (() => {
  // Gemessen am 29.12.2026: 1.164 Aktien, jeden Monat seit 2014, 165.973 Fälle. Von 100 Aktien in dieser Lage waren sechs Monate später
  // so viele im Plus / mehr als 20 % im Minus. Index = Punkte. Die Aktienliste ist die heutige, Pleitefirmen fehlen also.
  const PLUS = [60, 60, 60], ABSTURZ = [11, 9, 8];
  const WORT = ['Eher ungünstig', 'Gemischt', 'Eher günstig'], FARBE = ['neg', '', 'pos'];
  const gemerkt = new Map();   // Kürzel → { zeit, x }
  let papiere = [], ergebnisse = [], nr = 0, fehler = '';
  const p1 = x => nf(1, 1).format(Math.abs(x)), proz = x => `${x > 0 ? '+' : x < 0 ? '−' : ''}${p1(x)} %`, klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : '');
  const tag = t => new Date(t * 1000).toLocaleDateString('de-DE');
  const lage = s => gemerkt.get(s)?.x, name = x => esc(x.name || x.symbol);
  const plan = s => { const r = ergebnisse.find(x => x.symbol === s)?.r, v = r?.ergebnis?.empfohlen; return v ? { r, v, d: v.pruefErtrag - r.haltenPruef } : null; };

  function zeigen(neu, fertig) {
    papiere = neu.slice(); ergebnisse = fertig || [];
    if (!kann('lage') || !$('#asKurz')) return;
    const meine = ++nr, fehlt = papiere.filter(x => !(Date.now() - gemerkt.get(x.symbol)?.zeit < 600000)).map(x => x.symbol);
    fehler = '';
    zeichnen(fehlt.length > 0);
    if (fehlt.length) setTimeout(async () => {
      if (meine !== nr) return;
      try { for (const x of (await api.post('/api/lage', { symbole: fehlt })).aktien) gemerkt.set(x.symbol, { zeit: Date.now(), x }); } catch (e) { fehler = e.message; }
      if (meine === nr) zeichnen(false);
    }, 700);
  }

  const warum = l => {
    const a = `${p1(l.schnitt)} % ${l.schnitt > 0 ? 'über' : 'unter'} seinem Durchschnitt der letzten 200 Börsentage`, b = `${p1(l.jahr)} % ${l.jahr > 0 ? 'höher' : 'tiefer'} als vor einem Jahr`;
    return `Der Kurs liegt ${a} ${l.punkte === 1 ? 'aber' : 'und'} ${b}.${Math.min(Math.abs(l.schnitt), Math.abs(l.jahr)) < 2 ? ' Das ist knapp und kann schnell kippen.' : ''}`;
  };
  /// Was die Einschätzung wert ist: steht immer dabei, damit niemand eine Vorhersage daraus liest
  const wert = l => (l.krypto ? '<p>Wie viel diese Einschätzung bei Kryptowährungen wert ist, wurde nicht gemessen.</p>'
    : `<p><b>Das ist keine Vorhersage.</b> Von 100 Aktien in dieser Lage waren sechs Monate später rund ${PLUS[l.punkte]} im Plus, in ${l.punkte === 2 ? 'ungünstiger' : 'günstiger'} Lage genauso viele.
      Mehr als 20 % verloren hatten ${ABSTURZ[l.punkte]} von 100, in ${l.punkte === 2 ? `ungünstiger Lage ${ABSTURZ[0]}` : `günstiger Lage ${ABSTURZ[2]}`}.</p>`);

  function eine(x, laedt) {
    const l = lage(x.symbol), p = plan(x.symbol);
    const kopf = !l ? `<p class="muted">${laedt ? 'Aktuelle Kurse werden geholt …' : esc(fehler || 'Keine aktuellen Kurse')}</p>`
      : l.fehler ? `<p>Für ${name(x)} gibt es keine Einschätzung: ${esc(l.fehler)}.</p>`
        : `<p class="kf-urteil ${FARBE[l.punkte]}">${WORT[l.punkte]}</p><p>${warum(l)} ${l.rueck < -1 ? `In den letzten ${l.rueckJahre > 1 ? `${l.rueckJahre} Jahren` : 'zwölf Monaten'} fiel er zwischendurch um bis zu ${p1(l.rueck)} %. Damit musst du wieder rechnen.` : ''}</p>${wert(l)}`;
    return `<h3>Lohnt es sich gerade, ${name(x)} zu kaufen?</h3>${kopf}${p ? `<h3>Mit dem Plan handeln oder nur halten?</h3>${planSatz(p)}` : ''}`;
  }
  function planSatz({ r, v, d }) {
    const geld = z => money(r.start * (1 + z / 100), r.waehrung);
    if (!v.pruefHandel) return `<p><b>Kein Ergebnis:</b> Der Plan hat im Prüfteil nie gekauft. Nur halten hätte ${proz(r.haltenPruef)} gebracht.</p>`;
    return `<p><b>${d > 1 ? 'Der Plan war besser' : d < -1 ? 'Nur halten war besser' : 'Beides war etwa gleich gut'}.</b> Aus ${money(r.start, r.waehrung)} wurden mit dem Plan ${geld(v.pruefErtrag)}, mit Halten ${geld(r.haltenPruef)}.
      ${d > 1 ? 'Das ist nur ein einziger Zeitabschnitt und kann Zufall sein.' : d < -1 ? 'Wenn du kaufst, spricht hier nichts für den Plan.' : 'Halten macht weniger Arbeit.'}</p>`;
  }

  function viele(laedt) {
    const z = papiere.map(x => ({ x, l: lage(x.symbol), p: plan(x.symbol) })).sort((a, b) => (b.l?.punkte ?? -1) - (a.l?.punkte ?? -1)), da = z.filter(y => y.l?.punkte >= 0), mitPlan = z.filter(y => y.p?.v.pruefHandel);
    const zahl = n => da.filter(y => y.l.punkte === n).length, zelle = v => `<td class="r ${klasse(v)}">${proz(v)}</td>`, besser = mitPlan.filter(y => y.p.d > 0).length;
    return `<h3>Welche Aktien stehen gerade gut da?</h3>
      ${laedt ? '<p class="muted">Aktuelle Kurse werden geholt …</p>' : fehler ? `<p class="neg">${esc(fehler)}</p>` : `<p><b>Eher günstig: ${zahl(2)}, gemischt: ${zahl(1)}, eher ungünstig: ${zahl(0)}.</b></p>`}
      <div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th>Lage gerade</th><th class="r">Gegen den Durchschnitt<br>von 200 Tagen</th><th class="r">Gegen vor<br>einem Jahr</th><th class="r">Größter Rückschlag<br>in 3 Jahren</th>${mitPlan.length ? '<th class="r">Plan gegen Halten<br>im Prüfteil</th>' : ''}</tr>
      ${z.map(({ x, l, p }) => `<tr><td><b>${name(x)}</b></td>${l?.punkte >= 0 ? `<td class="${FARBE[l.punkte]}"><b>${WORT[l.punkte]}</b></td>${zelle(l.schnitt)}${zelle(l.jahr)}<td class="r">${proz(l.rueck)}</td>` : `<td colspan="4" class="muted">${esc(l?.fehler || (laedt ? '…' : 'Keine aktuellen Kurse'))}</td>`}${mitPlan.length ? (p?.v.pruefHandel ? zelle(p.d) : `<td class="r muted">${p ? 'kein Handel' : '–'}</td>`) : ''}</tr>`).join('')}</table></div>
      <p><b>Das ist keine Vorhersage.</b> Sechs Monate später waren in jeder Lage rund ${PLUS[2]} von 100 Aktien im Plus. Mehr als 20 % verloren hatten aus günstiger Lage ${ABSTURZ[2]} von 100, aus ungünstiger ${ABSTURZ[0]}.${da.some(y => y.l.krypto) ? ' Für Kryptowährungen wurde das nicht gemessen.' : ''}</p>
      ${mitPlan.length ? `<h3>Mit den Plänen handeln oder nur halten?</h3><p><b>Bei ${besser} von ${mitPlan.length} Aktien war der Plan besser als Halten.</b> ${besser * 2 > mitPlan.length ? 'Das ist nur ein einziger Zeitabschnitt und kann Zufall sein.' : 'Im Ganzen spricht das für einfaches Halten.'}</p>` : ''}`;
  }

  function rechenweg() {
    const p = papiere.map(x => plan(x.symbol)).find(Boolean);
    if (!p) return '';
    const { r } = p, e = r.ergebnis, je = papiere.length > 1;
    return `<h3>So wurde ${je ? 'bei jeder Aktie ' : ''}gerechnet</h3><ol class="kf-schritte">
      <li><b>Suchen:</b> Mit den Kursen vom ${tag(r.von)} bis ${tag(r.grenze)} hat das Programm ${nf(0).format(e.gerechnet)} Handelspläne durchgespielt, jeden mit ${money(r.start, r.waehrung)}. Ein Plan legt fest, wann gekauft und wann verkauft wird.</li>
      <li><b>Auswählen:</b> Genommen wurde der Plan, der auch in seinem schwächsten Abschnitt am besten mit bloßem Halten mithielt.</li>
      <li><b>Prüfen:</b> Diesen Plan hat es vom ${tag(r.grenze)} bis ${tag(r.bis)} getestet, mit Kursen, die es beim Suchen nicht kannte. Nur dieses Ergebnis zählt, Gebühren sind abgezogen.</li></ol>`;
  }

  function zeichnen(laedt) {
    const z = $('#asKurz');
    if (!papiere.length) { z.innerHTML = ''; return; }
    const ts = Math.max(0, ...papiere.map(x => lage(x.symbol)?.ts || 0));
    z.innerHTML = `<div class="panel kf"><div class="panel-head"><h2>Kurz gesagt</h2>${ts ? `<span class="muted">Kurse vom ${tag(ts)}</span>` : ''}</div>
      ${papiere.length > 1 ? viele(laedt) : eine(papiere[0], laedt)}${rechenweg()}
      <details><summary class="muted">Woher kommt die Einschätzung?</summary><p class="muted">Zwei Fragen: Liegt der Kurs über seinem Durchschnitt der letzten 200 Börsentage? Liegt er höher als vor einem Jahr? Zweimal ja heißt eher günstig, einmal gemischt, keinmal eher ungünstig.
        Was danach geschah, wurde an 1.164 Aktien seit 2014 gezählt. Firmen, die pleitegingen, fehlen darin, die Zahlen sind also etwas zu freundlich. Nachrichten und Geschäftszahlen fließen nicht ein.</p></details></div>`;
  }
  return { zeigen };
})();
