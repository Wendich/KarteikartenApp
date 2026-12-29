'use strict';
/* Takte und Zeitspannen für Marathon und Live, damit beide dasselbe anbieten. Der Server kennt sie in BoersenMarathon.Takte und MindestJahre. */
window.bhTakt = (() => {
  const reihe = (bis, h, eins, viele) => Array.from({ length: bis }, (_, i) => [`${i + 1}${h}`, i ? `${i + 1} ${viele}` : eins]);
  const namen = [...reihe(12, 'h', '1 Stunde', 'Stunden'), ...reihe(10, 'd', '1 Tag', 'Tage'), ['1wk', '1 Woche']];
  const alt = ['4h', '12h', '1d', '2d', '1wk'];   // mehr kennt ein Server vor dem 27.12.2026 nicht
  /// Kürzeste Spanne in Monaten
  const ab = t => (t === '1wk' ? 36 : t.endsWith('d') ? Math.min(36, Math.max(6, parseInt(t, 10) * 6)) : 6);
  const MONATE = [6, 7, 8, 9, 10, 11, 12, 15, 18, 21, 24, 30, 36, 42, 48, 60, 72, 84, 96, 108, 120];
  const id = m => String(+(m / 12).toFixed(4));
  return {
    namen, ab, id,
    liste: () => (kann('taktfein') ? namen : namen.filter(x => alt.includes(x[0]))),
    /// Stundenkurse reichen 590 Tage zurück
    bis: t => (t.endsWith('h') ? 19 : 120),
    spannen(t) { return MONATE.filter(m => m >= ab(t) && m <= this.bis(t)).map(id); },
    zeitName(z) { const m = Math.round(z * 12); return m === 12 ? 'Letztes Jahr' : m % 6 || m < 12 ? `Letzte ${m} Monate` : `Letzte ${String(m / 12).replace('.', ',')} Jahre`; },
  };
})();

/* Börsenspiel – Reiter „Marathon“ (Services/Boerse/BoersenMarathon.cs): ein großer Startknopf wie beim Speedtest, dann
   rechnet der Server stundenlang Aktie um Aktie auf beiden CPUs. Die Seite zeigt nur den Stand; sie darf zu sein. */
(() => {
  const ziel = () => $('#v-marathon');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const uhrzeit = s => { s = Math.max(0, Math.round(s)); return `${Math.floor(s / 3600)}:${String(Math.floor(s / 60) % 60).padStart(2, '0')}:${String(s % 60).padStart(2, '0')}`; };
  let st = null, uhr = null, offen = false, holt = false, ordnung = 'neu', bereich = 'lauf', indizes = [];
  let gezeigt = 0, dazu = false;   // welcher von zwei Marathons zu sehen ist, und ob das Formular für einen zweiten offen steht
  const anlegen = new Set();   // Zeilen, aus denen gerade ein Fonds wird (ältere rechnet der Server dafür nach)
  const auf_ = new Set();   // aufgeklappte Aktien im Verlauf
  const wahl = { stunden: '5', liste: 'alle', staerke: '8-12', grundstock: '50', takt: 'wechsel', jahre: '0', laenge: 'beides', quote: '5', duelle: '1', kimix: '0' };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-marathon') || '{}')); } catch { /* Vorgaben */ }
  // Bis zum 27.12.2026 hieß „Voll“ hier „2-2“ (wenige große Rechnungen). Gemerkt lief das unbemerkt mit 4 statt 20 Instanzen weiter.
  if (!['8-12', '4-6', '20-0', '0-20', '10-0', '0-10'].includes(wahl.staerke)) wahl.staerke = '8-12';

  function tacho() {
    const l = st.lauf, an = l?.aktiv, rest = an ? (l.pausiert ? l.rest : l.ende - st.jetzt) : 0;
    const anteil = an ? Math.max(0, Math.min(100, 100 * (1 - rest / Math.max(1, l.ende - l.beginn)))) : 0;
    return `<div class="ma-ring${an ? ' an' : ''}" style="--p:${anteil}">
      ${l?.pausiert ? `<div class="ma-mitte"><b style="font-size:34px">Pause</b><span>noch ${uhrzeit(rest)}</span></div>`
        : an ? `<div class="ma-mitte"><span class="muted">Aktien je Stunde</span><b>${nf(0).format(st.tempo)}</b>
          <span>noch ${uhrzeit(rest)}</span></div>`
        : `<button type="button" class="ma-los" id="maStart"${st.fremd ? ' disabled' : ''}>START</button>`}</div>`;
  }
  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-ma="${id}">${werte.map(([w, t]) =>
    `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;

  /// Zu wenige Aktien für die Duelle
  const kleineListe = () => { const i = indizes.find(x => x.id === wahl.liste); return !!i && !!st?.mindestens && i.anzahl < st.mindestens; };
  window.eigeneIndizes.beiAenderung(() => { indizes = []; if (offen) holen(); });

  const LAENGE = { kurz: 'kurz', beides: 'kurz und lang', lang: 'lang' };
  const felder = mitDauer => `<div class="ma-felder">
        ${mitDauer ? feld('stunden', 'Dauer', [['1', '1 Stunde'], ['3', '3 Stunden'], ['5', '5 Stunden'], ['8', '8 Stunden'], ['12', '12 Stunden'], ['24', '24 Stunden']]) : ''}
        ${feld('liste', 'Aktien', [['alle', 'Alle Indizes gemischt'], ...indizes.map(i => [i.id, `${i.name} – ${i.anzahl}`])])}
        ${feld('takt', 'Takt', [['wechsel', '12 Stunden und 1 Tag im Wechsel'], ...window.bhTakt.liste()])}
        ${feld('jahre', 'Zeitspanne', [['0', 'Passend zum Takt'], ...window.bhTakt.spannen(wahl.takt).map(z => [z, window.bhTakt.zeitName(z)])])}
        ${feld('laenge', 'Rechenlänge', [['beides', 'Kurz und lang vergleichen'], ['kurz', 'Nur kurz (viele Aktien)'], ['lang', 'Nur lang (wenige Aktien)']])}
        ${feld('quote', 'Wie oft handeln', [['5', 'Selten (bis 5 je 100 Takte)'], ['15', 'Mittel (bis 15)'], ['0', 'Egal']])}
        ${feld('grundstock', 'Grundstock halten', [['0', 'aus'], ['50', '50 %'], ['75', '75 %']])}
        ${kann('live') ? feld('duelle', 'Dazulernen', [['1', 'Meister gegen Herausforderer (halbe Kraft)'], ['0', 'Aus']]) : ''}
        ${kann('kimix') ? feld('kimix', 'KI', [['0', 'Aus'], ['1', 'In allen Kombinationen prüfen']]) : ''}
        ${feld('staerke', 'Was rechnet', [['8-12', 'Voll: 8 Kauf + 12 Tief'], ['4-6', 'Halb: 4 Kauf + 6 Tief'], ['20-0', 'Nur Kauftraining (20 zugleich)'], ['0-20', 'Nur Tiefentraining (20 zugleich)'],
          ...(kann('halbeplaetze') ? [['10-0', 'Nur Kauftraining, halb (10 zugleich)'], ['0-10', 'Nur Tiefentraining, halb (10 zugleich)']] : [])])}</div>
      <div class="btns" style="justify-content:center">${window.eigeneIndizes.knopf()}</div>
      ${kleineListe() && wahl.duelle === '1' ? `<p class="muted" style="text-align:center">„Meister gegen Herausforderer“ braucht mindestens ${st.mindestens} Aktien und bleibt bei dieser Liste aus.</p>` : ''}
      <p class="muted" style="text-align:center">Kursdaten in Stunden gibt es nur für rund zwei Jahre, 4- und 12-Stunden-Takte werden deshalb gekürzt.
        „Lang“ rechnet beim Kauftraining 800 statt 40 Runden, beim Tiefentraining 3.000 statt 40.
        ${kann('kimix') && wahl.kimix === '1' ? `Mit KI wird jede Aktie achtmal gerechnet, immer mit demselben Seed: mit und ohne KI-Schätzung als Wissen, dazu vier Arten, bei Unruhe zu bremsen.
          Es treten nur Aktien und Kryptowährungen an, die die KI kennt. Der Prüfteil sollte nach Januar 2024 beginnen, davor kannte sie die Kurse schon.`
          : 'Jede Aktie bekommt drei Versuche: normales Raster, feines Raster und noch einmal das normale mit anderem Seed.'}</p>`;

  const dazuFormular = () => `<div class="zl-form"><h3>Zweiten Marathon dazunehmen</h3>
      <p class="muted">Er rechnet neben dem laufenden. Bei voller Stärke bekommt jeder die Hälfte der Rechenleistung, der laufende wird also etwa halb so schnell. Angefangene Aktien rechnet er vorher noch fertig.</p>
      ${felder(true)}<div class="btns" style="justify-content:center"><button type="button" class="btn primary" id="maDazu">Dazu starten</button></div></div>`;

  function kopf() {
    const l = st.lauf;
    if (l?.pausiert) return `<p class="muted" style="text-align:center">Du kannst die Einstellungen ändern. Sie gelten ab dem Fortsetzen; fertige Versuche bleiben erhalten.</p>
      ${felder(false)}
      <div class="btns" style="justify-content:center"><button type="button" class="btn primary" id="maWeiter">Fortsetzen</button>
        <button type="button" class="btn ghost" id="maStopp">Abbrechen</button></div>`;
    if (l?.aktiv) return `<div class="cards ma-karten">
        <div class="card"><div class="l">Aktien mit Ergebnis</div><div class="v">${nf(0).format(st.fertig)}</div></div>
        <div class="card"><div class="l">Trainings gerechnet</div><div class="v">${nf(0).format(st.laeufe)}</div></div>
        <div class="card"><div class="l">Auslastung des Servers</div><div class="v">${nf(0).format(st.last)} %</div></div>
        <div class="card"><div class="l">Ende</div><div class="v">${new Date(l.ende * 1000).toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit' })}</div><div class="s muted">${esc(l.listenName)}</div></div></div>
      <p class="muted" style="text-align:center">${l.arten.map(x => `${esc(x.takt)} über ${nf(0, 2).format(x.jahre)} Jahre`).join(' und ')} · ${l.kiMix ? '8 KI-Kombinationen' : '3 Versuche'} je Aktie · rechnet ${LAENGE[l.laenge] || ''}
        · Handel ${l.quote > 0 ? `bis ${nf(0).format(l.quote)} je 100 Takte` : 'ohne Grenze'} · Grundstock ${l.grundstock > 0 ? `${nf(0).format(l.grundstock)} %` : 'aus'}</p>
      ${l.duelle ? `<p class="muted" style="text-align:center">Jede zweite Instanz rechnet Meister gegen Herausforderer. <button type="button" class="btn ghost small" id="maLive">Live ansehen</button></p>` : ''}
      ${st.warten > 0 ? `<p class="muted">Der Kursdienst bremst. Bis dahin rechnet der Marathon mit den Kursen, die schon da sind.</p>` : ''}
      <div class="ma-laufend">${st.laufend.map(x => `<div>${kursLink(x.symbol, x.name)}
        <span class="muted">${x.tief ? 'Tiefentraining' : 'Kauftraining'} · ${esc(x.taktName)}</span>
        <div class="ma-balken"><i style="width:${Math.max(2, x.stand?.prozent || 0)}%"></i></div>
        <small class="muted">${nf(0).format(x.stand?.prozent || 0)} % · ${esc(x.stand?.was || 'startet')}</small></div>`).join('')}</div>
      <div class="btns" style="justify-content:center"><button type="button" class="btn" id="maPause">Pause</button>
        <button type="button" class="btn ghost" id="maStopp">Abbrechen</button></div>
      <p class="muted" style="text-align:center"><small>Zum Ändern der Einstellungen erst auf Pause drücken.</small></p>`;
    return `${st.fremd ? '<p class="muted" style="text-align:center">Gerade läuft der Marathon eines anderen Spielers.</p>' : ''}
      ${felder(true)}
      <p class="muted" style="text-align:center">Läuft auf dem Server weiter, auch wenn du die Seite schließt.</p>`;
  }

  function auswertung() {
    const g = st.gruppen.filter(x => x.zahl > 0);
    if (!g.length) return bereichWahl();
    const mitFair = g.some(x => Number.isFinite(x.fair));
    return `${bereichWahl()}<div class="panel"><div class="panel-head"><h2>Auswertung</h2><span class="muted">${nf(0).format(g[0].zahl)} Aktien gerechnet${
        st.fehler ? ` · ${nf(0).format(st.fehler)} ohne Ergebnis` : ''}</span></div>
      ${window.tendenz.zeile('marathon', st.kurse)}
      <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Läufe</th><th class="r">Training</th><th class="r">Nur halten</th><th class="r">Unterschied</th>
        <th class="r" title="Die Hälfte der Läufe liegt darüber, die Hälfte darunter">Mittlerer Lauf</th><th class="r">Besser als Halten</th>${mitFair ? '<th class="r">Gegen gleich viel</th>' : ''}</tr>
        ${g.map(x => `<tr><td><b>${esc(x.name)}</b></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.training)}">${proz(x.training)}</td>
          <td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(x.training - x.halten)}"><b>${proz(x.training - x.halten)}</b></td>
          <td class="r ${klasse(x.mitte)}">${proz(x.mitte)}</td><td class="r">${nf(0).format(x.besser)} %</td>${mitFair ? `<td class="r ${klasse(x.fair)}"${x.fairZahl ? ` title="Aus ${nf(0).format(x.fairZahl)} Läufen"` : ''}>${Number.isFinite(x.fair) ? proz(x.fair) : '–'}</td>` : ''}</tr>`).join('')}</table></div>
      ${(() => { const E = window.erklaerung, n = g.reduce((s, x) => s + x.zahl, 0), m = k => g.reduce((s, x) => s + x[k] * x.zahl, 0) / n, a = m('training'), b = m('halten'), ff = g.filter(x => Number.isFinite(x.fair)), fn = ff.reduce((s, x) => s + (x.fairZahl || x.zahl), 0), f = fn ? ff.reduce((s, x) => s + x.fair * (x.fairZahl || x.zahl), 0) / fn : NaN; return E.kasten([
        E.ertrag('Training', a, 'Gewinn oder Verlust mit dem, was beim Training gelernt wurde, in einer Zeit, die es nicht kannte. Hier der Schnitt aller Läufe.'), E.halten(b), E.differenz('Unterschied', a, b, 'Training'),
        E.punkt('Mittlerer Lauf', null, 'Die Hälfte der Läufe war besser, die Hälfte schlechter. Ein einzelner Ausreißer verzerrt diese Zahl nicht.'), E.punkt('Besser als Halten', `${nf(0).format(m('besser'))} %`, 'So viele von 100 Läufen brachten mehr als Halten.', m('besser') > 50 ? 'Mehr als die Hälfte lag vorn.' : 'Die meisten lagen nicht vorn.'), E.fair(f),
      ], E.fazit(a, b, f)); })()}
      <small class="hint">Alles aus dem Prüfteil. Hier zählt der Durchschnitt über viele Aktien, nicht die beste einzelne. Lange Läufe und feinere Raster stehen darunter getrennt.</small></div>${zweitTafel()}${kiTafel()}${mehrfach()}${langesRechnen()}${rasterTafel()}`;
  }

  function bereichWahl() {
    if (!st.lauf || !st.gesamt) return '';
    const k = (id, t) => `<button type="button" class="btn ghost small${bereich === id ? ' gewaehlt' : ''}" data-ma-bereich="${id}">${t}</button>`;
    return `<div class="btns" style="margin:0 0 10px">${k('lauf', 'Nur dieser Marathon')}${k('alle', 'Alle bisherigen')}</div>`;
  }

  const BREMSE = { aus: 'keine Bremse', klein: 'kauft kleiner bei Unruhe', kein: 'kauft nicht bei Unruhe', raus: 'verkauft bei Unruhe' };
  const kiName = v => { const [, w, b] = v.split('-'); return ` · KI: ${[w === '1' ? 'als Wissen' : '', b === 'aus' ? '' : BREMSE[b]].filter(Boolean).join(', ')}`; };
  function kiTafel() {
    const k = st.ki;
    if (!k) return '';
    // Je Training treten 16 Fassungen an. Zwei Fehlerbreiten schafft dabei leicht eine durch Glück, deshalb erst ab drei.
    const sicher = (z, g) => z.art !== 'ohne' && g.aktien >= 30 && Math.abs(z.plus) > 3 * z.fehler;
    const gut = k.gruppen.flatMap(g => g.zeilen.filter(z => sicher(z, g) && z.plus > 0).map(z => ({ g, z })));
    const wer = z => (z.art === 'ohne' ? 'Ohne KI' : z.art === 'allein' ? 'KI allein, ohne Training' : [z.wissen ? 'KI als Wissen' : '', z.bremse === 'aus' ? '' : BREMSE[z.bremse]].filter(Boolean).join(' + '));
    return `<div class="panel"><div class="panel-head"><h2>KI in allen Kombinationen</h2><span class="muted">${nf(0).format(k.zahl)} fertige Läufe${k.offen > 0 ? `, ${nf(0).format(k.offen)} noch nicht vollständig` : ''}${k.alt > 0 ? `, ${nf(0).format(k.alt)} nicht gewertet, weil die KI die Kurse schon kannte` : ''} · Meister in Fassung ${esc(k.fassung)}</span></div>
      ${!k.zahl ? '<p class="muted">Die Tabelle erscheint, sobald eine Aktie mit allen acht Kombinationen fertig ist.</p>' : `<p style="margin-top:0"><b>${gut.length ? `${gut.length === 1 ? 'Eine Kombination hilft' : `${gut.length} Kombinationen helfen`} nachweisbar.` : k.gruppen.some(g => g.aktien >= 30) ? 'Bisher hilft keine Kombination nachweisbar.' : 'Noch zu wenige Aktien für ein Urteil, nötig sind mindestens 30 je Tabelle.'}</b></p>
      ${k.gruppen.map(g => `<h3 class="probe-h3">${g.tief ? 'Tiefentraining' : 'Kauftraining'}, ${g.ruhig ? 'nur Aktien, bei denen die KI Ruhe erwartete' : 'alle Aktien'} <span class="muted">(${nf(0).format(g.aktien)} Aktien, Halten ${proz(g.halten)})</span></h3>
        <div class="table-wrap"><table class="tbl"><tr><th>Fassung</th><th class="r">Abstand zum Halten</th><th class="r">Besser als Halten</th><th class="r">Gegen „Ohne KI“</th></tr>
        ${[...g.zeilen].sort((a, b) => (a.art === 'ohne' ? -1 : b.art === 'ohne' ? 1 : b.plus - a.plus)).map(z => `<tr><td><b>${wer(z)}</b></td><td class="r ${klasse(z.abstand)}">${proz(z.abstand)}</td><td class="r">${nf(0).format(z.besser)} %</td>
          <td class="r ${sicher(z, g) ? klasse(z.plus) : ''}">${z.art === 'ohne' ? '–' : `${sicher(z, g) ? '<b>' : ''}${proz(z.plus)}${sicher(z, g) ? '</b>' : ''} <span class="muted">± ${nf(1, 1).format(3 * z.fehler)}</span>`}</td></tr>`).join('')}</table></div>`).join('')}
      <small class="hint">Verlässlich ist ein Vorsprung erst, wenn er größer ist als die Zahl hinter dem ±. Sie ist hier strenger als sonst, weil viele Fassungen antreten und eine davon leicht durch Glück vorn liegt.
        Als Fonds gibt es diese Ergebnisse nicht.</small>`}</div>`;
  }

  function zweitTafel() {
    const m = st.zweit;
    if (!m) return '';
    const z = (name, x) => `<tr><td><b>${name}</b></td><td class="r ${klasse(x)}"><b>${proz(x)}</b></td></tr>`;
    return `<div class="panel"><div class="panel-head"><h2>Zweite Prüfung</h2><span class="muted">Die letzten 2 Monate, beim Aussuchen verschlossen</span></div>
      <p style="margin-top:0"><b>${nf(0).format(m.bestaetigt)} von ${nf(0).format(m.zahl)} Aktien bestätigt.</b> Bestätigt heißt: besser als Halten und auch besser als gleich viel Geld gehalten.</p>
      <div class="table-wrap"><table class="tbl"><tr><th>Bester Versuch je Aktie</th><th class="r">Abstand zum Halten</th></tr>
        ${z('Im Prüfteil, nach dem ausgesucht wurde', m.vorher)}${z('Danach, in den letzten 2 Monaten', m.nachher)}${z('Zum Vergleich: alle Versuche in den letzten 2 Monaten', m.alle)}</table></div>
      <small class="hint">Die zweite Zeile ist die ehrlichste. Liegt sie nicht über der dritten, hat das Aussuchen nichts gebracht. Auch „bestätigt“ kann Glück sein, ein Teil besteht immer durch Zufall.</small></div>`;
  }

  function mehrfach() {
    const m = st.mehrfach;
    if (!m) return '';
    const z = (name, x, text) => `<tr><td><b>${name}</b><br><span class="muted">${text}</span></td><td class="r ${klasse(x)}"><b>${proz(x)}</b></td></tr>`;
    return `<div class="panel"><div class="panel-head"><h2>Hilft es, den besten Versuch zu nehmen?</h2><span class="muted">${nf(0).format(m.zahl)} Aktien, im Schnitt ${nf(0, 1).format(m.versuche)} Versuche</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Welcher Versuch zählt</th><th class="r">Abstand zum Halten</th></tr>
        ${z('Der erste', m.erster, 'ohne Auswahl')}
        ${z('Der beste im Lernteil', m.lernteil, 'so könntest du wirklich auswählen, denn der Lernteil ist vorher bekannt')}
        ${z('Der beste im Prüfteil', m.bester, 'steht so im Verlauf, lässt sich aber erst hinterher wissen')}</table></div>
      <small class="hint">Liegt nur die letzte Zeile vorn, war es Glück.</small></div>`;
  }

  function langesRechnen() {
    if (!st.lang.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Lohnt sich langes Rechnen?</h2><span class="muted">Dieselbe Aktie, derselbe Seed, einmal kurz und einmal lang</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th></th><th class="r">Aktien</th><th class="r">Kurz: Abstand zum Halten</th><th class="r">Lang: Abstand zum Halten</th><th class="r">Mittlere Änderung</th><th class="r">Lang besser</th><th class="r">Lang schlechter</th></tr>
        ${st.lang.map(x => `<tr><td><b>${esc(x.name)}</b></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.kurz)}">${proz(x.kurz)}</td>
          <td class="r ${klasse(x.lang)}">${proz(x.lang)}</td><td class="r ${klasse(x.mitte)}"><b>${proz(x.mitte)}</b></td><td class="r">${nf(0).format(x.besser)} %</td><td class="r">${nf(0).format(x.schlechter)} %</td></tr>`).join('')}</table></div>
      <small class="hint">Aussagekräftig wird das erst ab rund 100 Aktien.</small></div>`;
  }

  function rasterTafel() {
    const r = st.raster || [];
    if (!r.length) return '';
    return `<div class="panel"><div class="panel-head"><h2>Hilft ein feineres Raster?</h2><span class="muted">Immer dieselbe Aktie gegen ihren ersten Versuch</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Versuch</th><th class="r">Aktien</th><th class="r">Abstand zum Halten</th><th class="r">Erster Versuch</th><th class="r">Gegen den ersten</th></tr>
        ${r.map(x => `<tr><td><b>${esc(x.name)}</b> <span class="muted">${nf(0, 2).format(x.weite)}</span></td><td class="r">${nf(0).format(x.zahl)}</td><td class="r ${klasse(x.unterschied)}"><b>${proz(x.unterschied)}</b></td>
          <td class="r ${klasse(x.normal)}">${proz(x.normal)}</td><td class="r ${klasse(x.plus)}">${proz(x.plus)} <span class="muted">± ${nf(1, 1).format(2 * x.fehler)}</span></td></tr>`).join('')}</table></div>
      <small class="hint">Verlässlich ist ein Vorsprung erst, wenn er größer ist als die Zahl hinter dem ±. „Anderer Seed“ zeigt, wie viel allein der Zufall ausmacht.</small></div>`;
  }

  const TAKT = Object.fromEntries(window.bhTakt.namen.map(([id, n]) => [n, id]));
  const ART = { normal: '', wieder: ' · anderer Seed', lang: ' · lang', kontrolle: ' · Kontrolle' };
  const kennung = z => ({ ts: z.ts, symbol: z.symbol, tief: +z.tief, versuch: z.versuch, weite: z.weite, seed: z.seed });
  /// Für „Als Index“ und „Als Fonds“ (eigeneindizes.js)
  const papier = z => ({ s: z.symbol, n: z.name || z.symbol, f: { weg: '/api/marathon/alsfonds', d: kennung(z) } });
  /// Abstand zum Halten je Monat, zusammengezählt und geteilt. Ergebnisse von vor dem 28.12.2026 haben keine Monate.
  const jeMonat = z => (z.monate?.length ? z.monate.reduce((a, x) => a + x, 0) / z.monate.length : null);
  const monatZelle = z => { const m = jeMonat(z); return m === null ? '<td class="r muted" title="Die Monate gibt es erst bei neuen Läufen">–</td>' : `<td class="r ${klasse(m)}" title="Abstand zum Halten, neuester zuerst: ${esc(z.monate.map(proz).join(', '))}"><b>${proz(m)}</b><br><span class="muted">besser in ${z.monate.filter(x => x > 0).length} von ${z.monate.length}</span></td>`; };
  /// Die zweite Prüfung über die letzten 2 Monate, die beim Aussuchen nicht zählten
  const zweitZelle = (b, warum) => (b ? `<td class="r" title="${esc(`Letzte 2 Monate: ${proz(b.pruef)}, nur halten ${proz(b.halten)}, gegen gleich viel gehalten ${proz(b.fair)}, ${b.handel} Handel`)}"><b class="${b.ok ? 'pos' : 'neg'}">${b.ok ? '✓ bestätigt' : '✗ nicht bestätigt'}</b><br><span class="muted">${proz(b.abstand)}</span></td>` : `<td class="r muted" title="${warum}">–</td>`);
  const zeile = (z, knopf, unter) => `<tr${unter ? ' class="fonds-unter"' : ''}><td class="muted">${unter ? dt(z.ts) : `${z.fehler ? '' : window.papierWahl.kasten('marathon', papier(z))}${dt(z.ts)}`}</td>
      <td>${unter ? `<span class="muted">↳ anderer Versuch</span>` : `${kursLink(z.symbol, z.name)}<br><span class="muted">${esc(z.symbol)}</span>${knopf ? `<br>${knopf}` : ''}`}</td>
      <td class="muted">${z.tief ? 'Tief' : 'Kauf'} · ${esc(z.taktName)}${z.versuch === 'fein' ? ` · Raster ${nf(0, 2).format(z.weite)}` : z.versuch.startsWith('ki-') ? kiName(z.versuch) : ART[z.versuch] || ''}<br>${nf(0, 1).format(z.jahre)} Jahre · ${nf(0).format(z.sekunden)} s</td>
      ${z.fehler ? `<td colspan="7" class="muted" style="white-space:normal">${esc(z.fehler)}</td>` : `<td class="r ${klasse(z.pruef)}"><b>${proz(z.pruef)}</b></td>
      <td class="r ${klasse(z.halten)}">${proz(z.halten)}</td><td class="r ${klasse(z.pruef - z.halten)}"><b>${proz(z.pruef - z.halten)}</b></td>${monatZelle(z)}${zweitZelle(z.zwei, 'Gibt es bei neuen Läufen ab etwa 1 Jahr Zeitraum')}<td class="r ${klasse(z.fair)}">${Number.isFinite(z.fair) ? proz(z.fair) : '–'}</td><td class="r">${nf(0).format(z.handel)}</td>`}
      <td class="r">${unter || z.fehler ? '' : `<button type="button" class="btn ghost small" data-ma-pruef="${esc(z.symbol)}" data-n="${esc(z.name || z.symbol)}" data-t="${esc(z.taktName)}" data-j="${z.jahre}">Auf Zeitspanne prüfen</button>${kann('liveindex') ? ` <button type="button" class="btn ghost small" data-ma-live="${esc(z.symbol)}" data-n="${esc(z.name || z.symbol)}" data-w="${TAKT[z.taktName] || ''}|${z.jahre}">Live verbessern</button>` : ''}${kann('marathonfonds') && !z.versuch.startsWith('ki-') ? ` <button type="button" class="btn ghost small" data-ma-fonds="${esc(JSON.stringify({ ts: z.ts, symbol: z.symbol, tief: +z.tief, versuch: z.versuch, weite: z.weite, seed: z.seed }))}"${anlegen.has(`${z.symbol}|${z.ts}`) ? ' disabled' : ''}>${anlegen.has(`${z.symbol}|${z.ts}`) ? 'Wird angelegt …' : 'Als Fonds anlegen'}</button>` : ''}`}${z.fehler || !kann('handelsbild') ? '' : ` <button type="button" class="btn ghost small" data-ma-bild="${esc(JSON.stringify({ ts: z.ts, symbol: z.symbol, tief: +z.tief, versuch: z.versuch, weite: z.weite, seed: z.seed }))}" data-n="${esc(z.name || z.symbol)}" title="Rechnet dieses Ergebnis nach und zeigt, wann wie viel verkauft wurde">Diagramm</button>`}</td></tr>`;

  function verlauf() {
    if (!st.zeilen.length) return st.lauf?.aktiv && !st.lauf.pausiert ? `<div class="panel"><div class="panel-head"><h2>Verlauf</h2></div>
      <p class="muted">Noch kein Ergebnis aus diesem Marathon. Eine Aktie erscheint, sobald ihr erster Versuch fertig ist.${st.lauf.laenge === 'lang' || st.lauf.takt === '4h'
        ? ' Langes Rechnen im 4-Stunden-Takt braucht dafür einige Minuten, im Tiefentraining auch mehr als zehn.' : ''}${st.gesamt ? ' Frühere Ergebnisse stehen unter „Alle bisherigen“.' : ''}</p></div>` : '';
    const k = (id, t) => `<button type="button" class="btn ghost small${ordnung === id ? ' gewaehlt' : ''}" data-ma-ord="${id}">${t}</button>`;
    return `<div class="panel"><div class="panel-head"><h2>Verlauf</h2><span class="muted">Liegt auf dem Server und muss nicht geleert werden</span></div>
      <div class="btns" style="margin-bottom:8px">${k('neu', 'Neueste zuerst')}${k('unterschied', 'Abstand zum Halten ↓')}${k('monat', 'Schnitt je Monat ↓')}${k('zweit', 'Bestätigte zuerst')}${k('fair', 'Gegen gleich viel ↓')}${window.papierWahl.oberste('marathon', 'Marathon', st.zeilen.filter(x => !x.erste.fehler).map(x => papier(x.erste)), true)}</div>
      ${window.papierWahl.leiste('marathon', 'Marathon', true)}
      <p class="muted" style="margin:0 0 8px">Jede Aktie steht nur einmal da, mit ihrem besten Versuch aus Kauf- und Tiefentraining. Die Auswertung oben zählt immer den ersten: Wer hinterher den besten heraussucht, zählt Glück mit.</p>
      ${(() => { const E = window.erklaerung; return E.kasten([E.punkt('Wertsteigerung', null, 'Gewinn oder Verlust mit dem Training, in einer Zeit, die es nicht kannte.'), E.punkt('Nur halten', null, 'Du kaufst am ersten Tag und machst danach nichts.'), E.punkt('Unterschied', null, 'Wertsteigerung minus Nur halten. Plus heißt besser als Halten, Minus schlechter.'),
        E.punkt('Schnitt je Monat', null, 'Derselbe Unterschied, für jeden Monat einzeln gerechnet und dann gemittelt. „besser in 3 von 4“ heißt: In drei von vier Monaten lag das Training vorn.'), E.punkt('Zweite Prüfung', null, 'Noch ein Test an den letzten 2 Monaten, die in keiner anderen Spalte zählen. „Bestätigt“ heißt: besser als Halten und auch besser als gleich viel gehalten.'),
        E.punkt('Gegen gleich viel', null, 'Vergleich mit Halten, bei dem genauso viel Geld in der Aktie steckt. Zeigt, ob die Zeitpunkte gut waren.'), E.handel()], 'Vertrauen verdient am ehesten eine Aktie, bei der Unterschied, „Gegen gleich viel“ und die zweite Prüfung alle im Plus sind.'); })()}
      <div class="table-wrap"><table class="tbl"><tr><th>Gerechnet</th><th>Wertpapier</th><th>Training</th><th class="r">Wertsteigerung</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th class="r">Schnitt je Monat</th><th class="r">Zweite Prüfung</th><th class="r">Gegen gleich viel</th><th class="r">Handel</th><th></th></tr>
        ${st.zeilen.map(({ erste: z, weitere, versuche }) => {
          const id = z.symbol, zu = !auf_.has(id);
          return zeile(z, weitere.length ? `<button type="button" class="btn ghost small" data-ma-auf="${esc(id)}" aria-expanded="${!zu}">${zu ? '▸' : '▾'} bester von ${versuche || weitere.length + 1} Versuchen</button>` : '')
            + (zu ? '' : weitere.map(x => zeile(x, '', true)).join(''));
        }).join('')}</table></div>
      ${st.zahl > st.zeilen.length ? `<small class="hint">Gezeigt werden 100 von ${nf(0).format(st.zahl)} Aktien. In der CSV-Datei stehen alle.</small>` : ''}
      <div class="btns" style="margin-top:12px"><button type="button" class="btn ghost" id="maCsv">Alle als CSV speichern</button>
        ${st.lauf?.aktiv ? '' : '<button type="button" class="btn ghost" id="maLeer">Leeren</button>'}</div></div>`;
  }

  function zeichnen() {
    if (!st) { ziel().innerHTML = '<div class="panel"><p class="muted">Lädt …</p></div>'; return; }
    ziel().innerHTML = `<div class="panel ma">${window.laufVerlauf.umschalter(st, l => `${l.listenName}${l.pausiert ? ' (Pause)' : ''}`, dazu)}${dazu ? dazuFormular() : ''}${tacho()}${window.autoPruefen.feld('marathon', st.lauf?.beginn || 0)}${kopf()}</div>${auswertung()}${verlauf()}${window.laufVerlauf.html('marathon')}`;
    ziel().querySelectorAll('[data-ma]').forEach(s => s.onchange = () => {
      wahl[s.dataset.ma] = s.value;
      const neu = s.dataset.ma === 'takt' || s.dataset.ma === 'kimix' || s.dataset.ma === 'liste' || s.dataset.ma === 'duelle';
      if (neu && wahl.jahre !== '0' && !window.bhTakt.spannen(wahl.takt).includes(wahl.jahre)) wahl.jahre = '0';   // die Spanne passt nicht zum neuen Takt
      try { localStorage.setItem('bh-marathon', JSON.stringify(wahl)); } catch { /* voll */ }
      if (neu) { s.blur(); zeichnen(); }
    });
    ziel().querySelectorAll('[data-zl]').forEach(b => b.onclick = () => { gezeigt = +b.dataset.zl; dazu = false; bereich = 'lauf'; holen(); });
    ziel().querySelectorAll('[data-zl-dazu]').forEach(b => b.onclick = () => { dazu = !dazu; zeichnen(); });
    ziel().querySelectorAll('[data-ma-ord]').forEach(b => b.onclick = () => { ordnung = b.dataset.maOrd; holen(); });
    ziel().querySelectorAll('[data-ma-pruef]').forEach(b => b.onclick = () => window.zeitspannePruefen({
      papiere: [{ symbol: b.dataset.maPruef, name: b.dataset.n }], jahre: +b.dataset.j, takt: TAKT[b.dataset.t], taktName: b.dataset.t, woher: 'aus dem Marathon' }));
    ziel().querySelectorAll('[data-ma-live]').forEach(b => b.onclick = () => { const [takt, jahre] = b.dataset.w.split('|'); window.liveAktie(b.dataset.maLive, b.dataset.n, takt, jahre); });
    ziel().querySelectorAll('[data-ma-bild]').forEach(b => b.onclick = () => window.handelsbild.fenster(b.dataset.n, () => api.post('/api/marathon/diagramm', JSON.parse(b.dataset.maBild)),
      r => `Dieses Ergebnis noch einmal gerechnet: ${proz(r.pruef)} im Prüfteil.`));
    ziel().querySelectorAll('[data-ma-fonds]').forEach(b => b.onclick = async () => {
      const z = JSON.parse(b.dataset.maFonds), id = `${z.symbol}|${z.ts}`;
      anlegen.add(id); b.disabled = true; b.textContent = 'Wird angelegt …';
      try {
        const f = await api.post('/api/marathon/alsfonds', z);
        await refresh();
        const b = st.zeilen.flatMap(x => [x.erste, ...x.weitere]).find(x => x.symbol === z.symbol && x.ts === z.ts && x.seed === z.seed)?.zwei;
        toast(`${f.name} angelegt`, (b ? `Zweite Prüfung: ${b.ok ? 'bestätigt' : 'nicht bestätigt'}. ` : '') + 'Er liegt im Reiter „Eigene Fonds“. Gekauft wurde noch nichts.', 'ok');
      } catch (e) { toast('Nicht angelegt', e.message, 'err'); }
      anlegen.delete(id);
      if (offen) zeichnen();
    });
    ziel().querySelectorAll('[data-ma-bereich]').forEach(b => b.onclick = () => { bereich = b.dataset.maBereich; holen(); });
    ziel().querySelectorAll('[data-ma-auf]').forEach(b => b.onclick = () => { auf_.delete(b.dataset.maAuf) || auf_.add(b.dataset.maAuf); zeichnen(); });
    const tun = (id, was) => { const b = $('#' + id); if (b) b.onclick = async () => { b.disabled = true; try { await was(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(); }; };
    const auswahl = () => {
      const [kauf, tief] = wahl.staerke.split('-').map(Number);
      return { stunden: +wahl.stunden, liste: wahl.liste, kauf, tief, grundstock: +wahl.grundstock, takt: wahl.takt, jahre: +wahl.jahre, laenge: wahl.laenge, quote: +wahl.quote, duelle: kleineListe() ? 0 : +wahl.duelle, kiMix: +wahl.kimix };
    };
    if ($('#maLive')) $('#maLive').onclick = () => window.liveWie(st.lauf);
    tun('maStart', () => { bereich = 'lauf'; return api.post('/api/marathon/starten', auswahl()); });
    tun('maDazu', async () => {
      await api.post('/api/marathon/starten', { ...auswahl(), dazu: 1 });
      dazu = false; bereich = 'lauf';
      const s = await api.get('/api/marathon/stand');
      gezeigt = Math.max(...window.laufVerlauf.laufende(s).map(l => l.beginn));
      toast('Zweiter Marathon gestartet', 'Beide teilen sich jetzt die Rechenleistung.', 'ok');
    });
    tun('maPause', async () => {
      dazu = false;
      await api.post('/api/marathon/pausieren', { lauf: st.lauf.beginn });
      // Die Felder zeigen, womit er gerade lief, nicht eine alte Auswahl aus diesem Browser.
      Object.assign(wahl, alsWahl(st.lauf));
    });
    tun('maWeiter', () => api.post('/api/marathon/fortsetzen', { ...auswahl(), lauf: st.lauf.beginn }));
    tun('maStopp', async () => { const l = st.lauf; if (await fragen(`Den Marathon „${l.listenName}“ abbrechen? Die Ergebnisse bleiben erhalten.`)) await api.post('/api/marathon/stoppen', { lauf: l.beginn }); });
    tun('maLeer', async () => { if (await fragen('Alle Ergebnisse des Marathons löschen?')) await api.post('/api/marathon/leeren', {}); });
    tun('maCsv', async () => {
      const z = (await api.get('/api/marathon/alle')).zeilen, k = v => String(v ?? '').replace('.', ',');
      const text = [['Gerechnet', 'Kürzel', 'Name', 'Training', 'Takt', 'Jahre', 'Wertsteigerung %', 'Nur halten %', 'Unterschied', 'Schnitt je Monat', 'Zweite Prüfung', 'Lernteil %', 'Handel', 'Gebühren %', 'Seed', 'Versuch', 'Raster', 'Fehler'],
        ...z.map(x => [new Date(x.ts * 1000).toLocaleString('de-DE'), x.symbol, x.name, x.tief ? 'Tief' : 'Kauf', x.taktName, k(x.jahre), k(x.pruef), k(x.halten), k(x.pruef - x.halten), k(jeMonat(x)?.toFixed(2)), x.zwei ? (x.zwei.ok ? 'bestätigt' : 'nicht bestätigt') : '', k(x.lern), x.handel, k(x.gebuehr), x.seed, x.versuch, k(x.weite), x.fehler || ''])]
        .map(r => r.map(f => `"${String(f).replace(/"/g, '""')}"`).join(';')).join('\r\n');
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob(['\ufeff' + text], { type: 'text/csv' })); a.download = 'marathon.csv'; a.click(); URL.revokeObjectURL(a.href);
    });
  }

  const alsWahl = l => ({ liste: l.liste, takt: l.takt, jahre: String(l.jahre), laenge: l.laenge, quote: String(l.quote), grundstock: String(l.grundstock), duelle: l.duelle ? '1' : '0', kimix: l.kiMix ? '1' : '0', staerke: `${l.kauf}-${l.tief}` });
  window.laufVerlauf.anmelden('marathon', {
    offen: 'Jede Aktie zählt einmal, mit ihrem ersten Versuch. Spätere Versuche mitzuzählen hieße, Glück mitzuzählen.',
    async zeilen(k) {
      const z = (await api.get('/api/marathon/alle')).zeilen.filter(x => (x.lauf ? x.lauf === k.ts : x.ts >= k.ts && x.ts <= (k.ende || Infinity)) && !x.fehler), erste = z.filter(x => x.versuch === 'normal');
      return [...new Map((erste.length ? erste : z).slice().reverse().map(x => [x.symbol, x])).values()].reverse().map(x => ({ symbol: x.symbol, name: x.name, f: papier(x).f, info: `${x.tief ? 'Tief' : 'Kauf'} · ${x.taktName} · ${nf(0, 1).format(x.jahre)} Jahre`, von: x.ts - x.jahre * 365 * 86400, bis: x.ts, ertrag: x.pruef, halten: x.halten, handel: x.handel }));
    },
    laden(k) {
      const an = window.laufVerlauf.laufende(st);
      // Ein pausierter Marathon ginge sonst mit fremden Einstellungen weiter.
      if (an.length && (!kann('zweiterlauf') || an.length > 1 || an[0].pausiert)) { toast('Ergebnis geladen', an.length > 1 ? 'Die Einstellungen bleiben, wie sie sind, weil schon zwei Marathons laufen.' : 'Die Einstellungen bleiben, wie sie sind, weil gerade ein Marathon läuft oder pausiert.', 'ok'); return; }
      dazu = an.length > 0;
      Object.assign(wahl, k.einst);
      try { localStorage.setItem('bh-marathon', JSON.stringify(wahl)); } catch { /* voll */ }
      zeichnen();
      toast('Geladen', dazu ? 'Gerade läuft ein Marathon. Mit „Dazu starten“ oben rechnet dieser zusätzlich.' : 'Ergebnis und Einstellungen sind wieder da. Die Dauer stellst du oben selbst ein.', 'ok');
    },
  });

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      if (!indizes.length) indizes = (await api.get('/api/agent/reihe/indizes')).indizes || [];
      if (wahl.liste.startsWith('eigen-') && !indizes.some(i => i.id === wahl.liste)) wahl.liste = 'alle';   // gelöscht oder geändert
      st = await api.get(`/api/marathon/stand?ordnung=${ordnung}&bereich=${bereich}&lauf=${gezeigt}`);
      if (!window.laufVerlauf.laufende(st).length || window.laufVerlauf.laufende(st).length > 1) dazu = false;
      for (const l of st.beide || (st.lauf ? [st.lauf] : [])) window.laufVerlauf.lauf('marathon', l, { titel: l.listenName || 'Marathon', takt: window.bhTakt.namen.find(x => x[0] === l.takt)?.[1] || '12 Stunden und 1 Tag im Wechsel', zeit: +l.jahre ? window.bhTakt.zeitName(l.jahre) : 'Zeitspanne passend zum Takt', einst: alsWahl(l) });
      // Nicht neu zeichnen, während jemand eine Auswahlliste offen hat
      if (offen && !ziel().contains(document.activeElement?.closest('select, [data-pw-zahl]'))) zeichnen();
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
