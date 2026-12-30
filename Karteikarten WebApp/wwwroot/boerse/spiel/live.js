'use strict';
/* Takte und Zeitspannen für Live. Der Server kennt sie in BoersenArten.Takte und MindestJahre. */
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

/* Börsenspiel – Reiter „Live“ (Services/Boerse/BoersenMeister.cs): zeigt den besten bisher gefundenen Rechenstrang (den Meister)
   und das Duell, das gerade um seinen Platz läuft. Gerechnet wird auf dem Server bis zum Abbrechen; die Seite darf zu sein. */
(() => {
  const ziel = () => $('#v-live');
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');
  const dauer = s => { s = Math.max(0, Math.round(s)); return s < 3600 ? `${Math.floor(s / 60)} min ${s % 60} s` : `${Math.floor(s / 3600)} h ${Math.floor(s / 60) % 60} min`; };
  let st = null, uhr = null, offen = false, holt = false, indizes = [];
  const wahl = { liste: 'alle', takt: 'wechsel', instanzen: '20', geduld: '40', name: '', zeit: '', von: '', bis: '', monate: '18' };
  /// Ein Ergebnis aus dem Verlauf gilt nur für die Aktie, von der es stammt.
  const aktienZahl = () => (istAktie() ? wahl.liste.slice(6).split(',').length : 0);
  const ergebnis = () => (kann('liveergebnis') && wahl.ergebnis?.liste === wahl.liste ? wahl.ergebnis : null);
  const istAktie = () => wahl.liste.startsWith('aktie:');
  let suchNr = 0, suchUhr = null, welcher = 0, wunsch = false, dazu = false;   // welcher von zwei Läufen zu sehen ist, und ob das Formular für einen zweiten offen steht
  /// Läuft genau einer, kann eine übernommene Auswahl daneben starten.
  const dazuOeffnen = () => { wunsch = true; dazu = kann('zweiterlauf') && window.laufVerlauf.laufende(st).length === 1; return dazu; };
  const anlegen = new Set();   // Aktien, aus denen gerade ein Fonds wird
  const merken = () => { try { localStorage.setItem('bh-live', JSON.stringify(wahl)); } catch { /* voll */ } };
  /// Die gewählte Zeitspanne, wie der Server sie versteht: leer, „3“ (Jahre) oder „2019-01-01_2023-12-31“
  const zeitId = () => (!kann('livezeit') ? '' : wahl.zeit === 'monate' ? monateId(wahl.monate) : wahl.zeit !== 'genau' ? wahl.zeit : wahl.von && wahl.bis ? `${wahl.von}_${wahl.bis}` : '');
  /// 18 Monate und „1,5 Jahre“ sind dieselbe Zeitspanne und teilen sich den Meister.
  const monateId = window.bhTakt.id;
  const tagText = x => x.split('-').reverse().join('.');
  const zeitName = z => {
    if (z.includes('_')) return z.split('_').map(tagText).join(' bis ');
    return window.bhTakt.zeitName(z);
  };
  /// Kürzeste und längste Spanne in Monaten, wie BoersenMeister.ZeitPruefen sie zulässt; Stundenkurse reichen 590 Tage zurück
  const monateGrenzen = () => [window.bhTakt.ab(wahl.takt), window.bhTakt.bis(wahl.takt)];
  /// Eine einzelne Aktie: längste Spanne in Jahren je Takt, 0 = geht nicht (BoersenMeister.AktieHoechstens)
  const aktieBis = t => { const n = parseInt(t, 10); return t.endsWith('h') ? (!kann('taktfein') ? 0 : kann('liverahmen') ? (n <= 2 ? 1.5 : n <= 4 ? 1 : 0) : n <= 6 ? 1 : 0.5) : t.endsWith('d') && n <= (kann('taktfein') ? 4 : 2) ? 20 : 0; };
  /// Genug Kurse je Prüfabschnitt? Dieselbe Rechnung wie BoersenMeister.Kurse und MindestKurse
  const genugKurse = (t, jahre) => !kann('liverahmen') || (jahre < 7 ? Math.floor(jahre * 365 / 16) : 183) * 5 / 7 / parseInt(t, 10) * (t.endsWith('h') ? 8.5 : 1) >= 30;
  const zeitVorgaben = () => {
    if (istAktie()) {   // 8 Jahre sind die Vorgabe
      const ab = !kann('livekurz') ? 7 : window.bhTakt.ab(wahl.takt) / 12;
      return Array.from({ length: (aktieBis(wahl.takt) - ab) * 2 + 1 }, (_, i) => String(ab + i / 2)).filter(z => z !== '8' && genugKurse(wahl.takt, +z));
    }
    return window.bhTakt.spannen(wahl.takt);
  };
  const zeitWahl = () => {
    const vor = zeitVorgaben();
    // Dazu alles, was schon einen Meister hat, und die gerade gewählte Spanne
    const mehr = [...new Set([...(st.zeiten || []), wahl.zeit])].filter(z => z && z !== 'genau' && z !== 'monate' && !vor.includes(z));
    return [...(istAktie() && wahl.takt.endsWith('h') ? [] : [['', istAktie() ? 'Letzte 8 Jahre (16 Halbjahre)' : 'Passend zum Takt']]),
      ...vor.map(z => [z, zeitName(z) + (istAktie() && z >= 7 ? ` (${z * 2} Halbjahre)` : '')]), ...mehr.map(z => [z, zeitName(z)]),
      ...(istAktie() ? [] : [['monate', 'Eigene Zahl an Monaten …']]), ['genau', 'Genau von … bis …']];
  };
  /// Länge der Prüfabschnitte bei einer einzelnen Aktie, 0 = Halbjahre (BoersenMeister.AbschnittTage)
  const abschnitt = () => {
    const [von, bis] = zeitId().split('_'), jahre = bis ? ((Date.parse(bis) - Date.parse(von)) / 864e5 + 1) / 365 : +von;
    return istAktie() && jahre > 0 && jahre < (bis ? 7.525 : 7) ? Math.floor(jahre * 365 / 16) : 0;
  };
  /// Passt die Spanne nicht mehr zu Aktien oder Takt, gilt wieder die Vorgabe.
  const zeitAnpassen = () => {
    if (istAktie()) {
      if (wahl.zeit === 'genau' || wahl.zeit.includes('_')) return;
      const vor = zeitVorgaben(), stunden = wahl.takt.endsWith('h');   // Stundenkurse reichen nicht für die Vorgabe von 8 Jahren
      if (wahl.zeit && +wahl.zeit < +vor[0]) wahl.zeit = vor[0];
      if (!vor.includes(wahl.zeit)) wahl.zeit = stunden ? (+wahl.zeit > +vor.at(-1) ? vor.at(-1) : vor[0]) : '';
      return;
    }
    const [ab, bis] = monateGrenzen();
    if (wahl.zeit === 'monate') wahl.monate = String(Math.min(bis, Math.max(ab, Math.round(+wahl.monate) || 18)));
    else if (wahl.zeit !== 'genau' && !wahl.zeit.includes('_') && !zeitVorgaben().includes(wahl.zeit)
      && !(Math.round(wahl.zeit * 12) >= ab && Math.round(wahl.zeit * 12) <= bis)) wahl.zeit = '';
  };
  try { Object.assign(wahl, JSON.parse(localStorage.getItem('bh-live') || '{}')); } catch { /* Vorgaben */ }

  const feld = (id, titel, werte) => `<label class="field"><span>${titel}</span><select data-li="${id}">${werte.map(([w, t]) =>
    `<option value="${esc(w)}"${String(wahl[id]) === String(w) ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select></label>`;

  /// Krypto und eigene Indizes mit höchstens 30 Werten: zu klein für einen gemeinsamen Meister, deshalb bekommt jeder Wert seinen eigenen.
  const kleine = () => (kann('eigeneindizes') ? indizes.filter(i => i.stufe >= 4 && i.anzahl <= 30 && i.anzahl < (st?.mindestens || 80)) : []);
  async function kleineWaehlen(id) {
    try {
      const d = await window.eigeneIndizes.holen(), i = [...d.krypto, ...d.eigene].find(x => x.id === id);
      if (!i) throw new Error('Diesen Index gibt es nicht mehr');
      window.liveAktien(i.werte.map(([symbol, name]) => ({ symbol, name })), null, 0, null, null, i.name);
    } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); zeichnen(); }
  }
  window.eigeneIndizes.beiAenderung(() => { indizes = []; if (offen) holen(); });

  /// Die gewählte Aktie und alle, die schon einen Meister haben
  const aktienWahl = () => {
    const a = new Map((st.aktien || []).map(x => [x.liste, x.listenName]));
    if (istAktie() && !a.has(wahl.liste)) a.set(wahl.liste, wahl.name || wahl.liste.slice(6));
    return [...a].map(([id, n]) => [id, `${id.includes(',') ? 'Aktien' : 'Aktie'}: ${n}`]);
  };
  function waehlen(liste, name) {
    Object.assign(wahl, { liste, name: name || '' });
    if (istAktie() && !aktieBis(wahl.takt)) wahl.takt = '1d';
    zeitAnpassen();
    merken();
    document.activeElement?.blur?.();
    if (st) zeichnen();
    holen();
  }
  function suchen(q) {
    clearTimeout(suchUhr);
    const nr = ++suchNr, z = $('#liTreffer');
    if (q.trim().length < 2) { z.innerHTML = ''; return; }
    suchUhr = setTimeout(async () => {
      try {
        const r = await api.get('/api/search?q=' + encodeURIComponent(q.trim()));
        if (nr !== suchNr || !$('#liTreffer')) return;
        $('#liTreffer').innerHTML = (Array.isArray(r) ? r : r.items || r.results || []).slice(0, 8).map(x => `<button type="button" data-li-aktie="${esc(x.symbol)}" data-n="${esc(x.name || x.symbol)}">${esc(x.name || x.symbol)} <small class="muted">${esc(x.symbol)}</small></button>`).join('') || '<small class="muted">Nichts gefunden</small>';
        $('#liTreffer').querySelectorAll('[data-li-aktie]').forEach(b => b.onclick = () => waehlen('aktie:' + b.dataset.liAktie, b.dataset.n));
      } catch (e) { if (nr === suchNr && $('#liTreffer')) $('#liTreffer').innerHTML = `<small class="neg">${esc(e.message)}</small>`; }
    }, 250);
  }

  const ergebnisHinweis = () => ergebnis() ? `<p>${aktienZahl() > 1 ? 'Als erste Herausforderer treten an, jedes Ergebnis bei seiner Aktie' : [].concat(ergebnis().werte).length > 1 ? 'Als erste Herausforderer treten nacheinander an' : 'Als erster Herausforderer tritt an'}: <b>${esc(ergebnis().woher)}</b>. Wer den Meister klar schlägt, wird neuer Meister. <button type="button" class="btn ghost small" id="liOhne">Weglassen</button></p>` : '';
  const formular = () => `<div class="ma-felder">${feld('liste', 'Aktien', [...aktienWahl(), ['alle', 'Alle Indizes gemischt'], ...indizes.filter(i => i.anzahl >= (st.mindestens || 80)).map(i => [i.id, `${i.name} – ${i.anzahl}${(st.listen || []).includes(i.id) ? ' ✓' : ''}`]), ...kleine().map(i => ['klein:' + i.id, `${i.name} – ${i.anzahl}, jede für sich`])])}
        ${window.eigeneIndizes.knopf()}
        ${kann('liveindex') ? `<label class="field" style="position:relative"><span>Oder eine einzelne Aktie</span><input id="liSuche" type="search" placeholder="Name oder Kürzel" autocomplete="off"><div id="liTreffer" class="li-treffer"></div></label>` : ''}
        ${feld('takt', 'Takt', istAktie() ? window.bhTakt.liste().filter(x => aktieBis(x[0])) : [['wechsel', '12 Stunden und 1 Tag im Wechsel'], ...window.bhTakt.liste()])}
        ${kann('livezeit') ? feld('zeit', 'Zeitspanne', zeitWahl()) : ''}
        ${kann('livezeit') && wahl.zeit === 'genau' ? `<label class="field"><span>Von</span><input type="date" data-li-tag="von" value="${esc(wahl.von)}"></label><label class="field"><span>Bis</span><input type="date" data-li-tag="bis" value="${esc(wahl.bis)}"></label>` : ''}
        ${kann('livezeit') && wahl.zeit === 'monate' ? `<label class="field"><span>Monate (${monateGrenzen().join(' bis ')})</span><input type="number" step="1" min="${monateGrenzen()[0]}" max="${monateGrenzen()[1]}" data-li-tag="monate" value="${esc(wahl.monate)}"></label>` : ''}
        ${feld('instanzen', 'Instanzen', [['20', 'Voll: 20'], ['10', 'Halb: 10'], ['4', 'Wenig: 4']])}
        ${feld('geduld', 'Von selbst aufhören', [['40', 'Ja, nach 40 Duellen ohne neuen Meister'], ['0', 'Nein, bis ich beende']])}</div>
      ${kann('livezeit') ? `<p class="muted">${istAktie() ? (abschnitt() ? `Diese Zeitspanne wird in rund 16 Abschnitte von je ${abschnitt()} Tagen geteilt, jeder wird einzeln geprüft. Gelernt wird jeweils im Jahr davor${wahl.takt.endsWith('h') ? ', soweit die Stundenkurse reichen' : ''}. Die neuesten ${abschnitt()} Tage bleiben zur Kontrolle.${abschnitt() < 60 ? ' <b>In so kurzen Abschnitten wird selten gehandelt.</b> Ein klarer Sieger ist dann unwahrscheinlich, verlässlicher sind 5 Jahre und mehr.' : ''}` : 'In dieser Zeitspanne liegen die geprüften Halbjahre. Gelernt wird jeweils im Jahr davor.')
        : wahl.zeit ? 'Alle Aktien werden genau in dieser Zeitspanne verglichen: zwei Drittel zum Lernen, das letzte Drittel zählt. Eine einzige Zeitspanne heißt aber auch, der Meister passt vielleicht nur zu ihr.'
        : 'Bei Tageskursen wechseln die Abschnitte: Sie enden heute oder bis zu drei Jahre früher. So gewinnt nicht, was nur zur letzten Zeit passt.'}
        ${istAktie() && kann('liverahmen') ? 'Jeder Abschnitt braucht genug Kurse zum Handeln: 1 oder 2 Stunden gehen für ein halbes bis anderthalb Jahre, 3 und 4 Stunden für ein Jahr, 1 Tag ab zwei Jahren.' : ''}
        Jede Zeitspanne hat ihren eigenen Meister. Stundenkurse gibt es nur für die letzten rund 1,6 Jahre.</p>` : ''}`;
  const dazuFormular = () => `<div class="zl-form"><h3>Zweites Live dazunehmen</h3>
      <p class="muted">Es rechnet neben dem laufenden. Bei voller Stärke bekommt jedes die Hälfte der Rechenleistung, das laufende wird also etwa halb so schnell. Angefangene Vergleiche rechnet es vorher noch fertig.</p>
      ${formular()}${ergebnisHinweis()}<div class="btns"><button type="button" class="btn primary" id="liDazu">Dazu starten</button></div></div>`;
  const LI_NAME = l => `${l.listenName}, ${window.bhTakt.namen.find(x => x[0] === l.takt)?.[1] || 'Takt im Wechsel'}${l.pausiert ? ' (angehalten)' : ''}`;

  function kopf() {
    const l = st.lauf;
    if (l?.aktiv) return `<div class="panel"><div class="panel-head"><h2>${l.pausiert ? '' : '<i class="li-punkt"></i>'}Live</h2>
        <span class="muted">${l.pausiert ? '<b>angehalten</b> · begonnen vor' : 'läuft seit'} ${dauer(st.jetzt - l.beginn)} · ${esc(l.listenName)}${st.arenen[0]?.zeitText ? ` · ${esc(st.arenen[0].zeitText)}` : ''} · ${l.aus ? `${l.instanzen - l.aus} von ${l.instanzen}` : l.instanzen} Instanzen</span></div>
      ${window.laufVerlauf.umschalter(st, LI_NAME, dazu)}${dazu ? dazuFormular() : ''}
      ${st.warten > 0 ? '<p class="muted">Der Kursdienst bremst. Bis dahin geht es mit den Kursen weiter, die schon da sind.</p>' : ''}
      ${l.hinweis ? `<p class="muted">${esc(l.hinweis)}</p>` : ''}
      ${l.pausiert ? '<p class="muted">Es rechnet nichts. Meister, Duelle und fertige Vergleiche sind gespeichert.</p>' : ''}
      ${kann('livestrang') ? `<div class="btns">${l.pausiert ? '<button type="button" class="btn primary" id="liWeiter">Weiter</button>' : '<button type="button" class="btn" id="liPause" title="Angefangene Vergleiche verfallen, alles Fertige bleibt">Alle anhalten</button>'}
        ${l.aus ? `<button type="button" class="btn ghost" id="liAlleAn">${l.aus === 1 ? 'Den abgebrochenen Strang' : `Die ${l.aus} abgebrochenen Stränge`} wieder starten</button>` : ''}</div>` : ''}
      <div class="btns"><button type="button" class="btn ghost" id="liStopp">Live beenden</button>${window.autoPruefen.feld('live', l.beginn)}</div></div>`;
    const hinweis = l?.hinweis ? `<p class="neg">${esc(l.hinweis)}</p>` : '';
    const nebenbei = st.arenen.some(a => a.laufend.length);
    return `<div class="panel"><div class="panel-head"><h2>Live</h2><span class="muted">${nebenbei ? 'beendet, die letzten Rechnungen laufen aus' : 'steht still'}</span></div>
      ${hinweis}<p class="muted">Der Server sucht laufend die beste Einstellung, bis du abbrichst. Der <b>Meister</b> ist die beste bisher. Ein <b>Herausforderer</b>
        ändert daran etwas und rechnet dieselben Aktien. Nur wer klar besser ist, wird neuer Meister.
        Wählst du einen einzelnen Index, bekommt er seinen eigenen Meister. Später machst du dort weiter, wo du aufgehört hast.
        ${aktienZahl() > 1 ? `Deine ${aktienZahl()} Aktien rechnen zusammen, aber <b>jede bekommt ihre eigene Einstellung</b> und ihren eigenen Meister. Je mehr Aktien, desto länger dauert es für jede.` : istAktie() ? 'Bei einer einzelnen Aktie treten statt vieler Aktien verschiedene Abschnitte ihres Kursverlaufs an. Der neueste bleibt nur zur Kontrolle.' : ''}</p>
      ${formular()}
      <div class="btns"><button type="button" class="btn primary" id="liStart"${st.fremd ? ' disabled' : ''}>Live starten</button>${window.autoPruefen.feld('live', l?.beginn || 0)}
        ${st.arenen.length && !nebenbei ? '<button type="button" class="btn ghost" id="liLeer">Diese Liste von vorn beginnen</button>' : ''}</div>
      ${ergebnisHinweis()}
      ${st.fremd ? '<p class="muted">Gerade läuft der Live-Modus eines anderen Spielers.</p>' : ''}</div>`;
  }

  const strang = (teile, titel) => `<div class="li-strang" aria-label="${titel}">${teile.map(t => `<div class="${t.neu ? 'neu' : ''}"><small>${esc(t.name)}</small><b>${esc(t.wert)}</b></div>`).join('')}</div>`;
  const aenderung = teile => teile.filter(t => t.neu).map(t => `${esc(t.name)}: ${esc(t.vorher)} → <b>${esc(t.wert)}</b>`).join('<br>') || 'Ausgangseinstellung';

  /// Der Meister in den letzten 4 Monaten: Abstand zum Halten je Monat, zusammengezählt und geteilt. Nur zur Ansicht, belohnt wird er nicht.
  function vierKarte(v) {
    const z = (v || []).filter(Number.isFinite), m = z.reduce((a, x) => a + x, 0) / z.length;
    return `<div class="card" title="Abstand zum Halten, ${z.length ? `neuester Monat zuerst: ${v.map(x => (Number.isFinite(x) ? proz(x) : 'fehlt')).join(', ')}` : 'füllt sich, sobald Live wieder rechnet'}"><div class="l">Schnitt der letzten 4 Monate</div><div class="v ${z.length ? klasse(m) : ''}">${z.length ? proz(m) : '–'}</div>
      <div class="s muted">${z.length === 4 ? `besser in ${z.filter(x => x > 0).length} von 4, nur zur Ansicht` : z.length ? `erst ${z.length} von 4 Monaten da` : 'noch nicht gerechnet'}</div></div>`;
  }
  /// Je Zahl des Meisters ein Stichpunkt mit Schluss
  function meisterErklaert(a) {
    const E = window.erklaerung, m = a.abstand, k = a.kontrolle, v = (a.vier || []).filter(Number.isFinite), vm = v.reduce((s, x) => s + x, 0) / v.length;
    if (!m.zahl) return '';
    const unsicher = m.zahl > 1 && Math.abs(m.mittel) <= 2 * m.fehler;
    return E.kasten([
      E.punkt('Meister', null, 'Die beste Einstellung, die Live bis jetzt gefunden hat. Ein <b>Herausforderer</b> ist eine leicht geänderte Fassung, ein <b>Duell</b> der Vergleich zwischen beiden. Gewinnt der Herausforderer, wird er neuer Meister.'),
      E.punkt('Gegen gleich viel gehalten', m.mittel, `Vergleich mit Halten, bei dem genauso viel Geld in der Aktie steckt wie beim Meister. Danach wird ausgesucht.${m.zahl > 1 ? ' Die Zahl hinter ± sagt, wie ungenau der Wert noch ist.' : ''}`,
        unsicher ? 'Plus oder Minus steht noch nicht fest, der Wert kann Zufall sein.' : m.mittel > 0 ? 'Der Meister kaufte und verkaufte im Schnitt zu guten Zeitpunkten.' : 'Kaufen und Verkaufen brachte nichts.'),
      E.punkt('Besser als Halten', `${nf(0).format(m.besser)} %`, 'In so vielen von 100 Rechnungen brachte der Meister mehr als Halten.', m.besser > 50 ? 'Er lag öfter vorn als hinten.' : 'Er lag nicht öfter vorn als hinten.'),
      Number.isFinite(a.haltenAbstand) && E.punkt('Abstand zum Halten', a.haltenAbstand, 'Ertrag des Meisters minus Ertrag beim Halten. An anderen Stellen heißt dieselbe Zahl „Differenz“ oder „Unterschied“.', a.haltenAbstand > 0.5 ? 'Der Meister brachte mehr als Halten.' : a.haltenAbstand < -0.5 ? 'Halten brachte mehr als der Meister.' : 'Beides brachte fast dasselbe.'),
      v.length && E.punkt('Schnitt der letzten 4 Monate', vm, 'Derselbe Abstand zum Halten, für jeden Monat einzeln gerechnet und dann gemittelt.', `In ${v.filter(x => x > 0).length} von ${v.length} Monaten war der Meister besser als Halten.`),
      k && E.punkt('Kontrolle', k.meister, 'Ertrag des Meisters in der neuesten Zeit, die beim Aussuchen nie benutzt wurde. Das ist die ehrlichste Zahl.', `Nur halten brachte dort ${proz(k.halten)}, die Differenz ist ${proz(k.meister - k.halten)}.`),
    ], k ? E.fazit(k.meister, k.halten) : unsicher ? 'Noch zu unsicher für ein Urteil. Mit mehr Rechnungen wird es klarer.' : m.mittel > 0 ? 'Bis jetzt sieht der Meister gut aus. Sicher ist das erst, wenn es auch in neuer Zeit so bleibt.' : 'Bis jetzt hilft der Meister nicht.');
  }
  function arena(a) {
    const d = a.duell, m = a.abstand;
    const k = a.kontrolle;
    // Wie weit der Vorsprung auf dem Weg zum Titel ist: 100 % heißt, er ist groß genug gegenüber seiner Unsicherheit.
    const weg = d && d.endkampf && d.fehler > 0 ? Math.max(0, Math.min(100, 100 * d.vorsprung / ((d.grenze || st.grenze) * d.fehler))) : 0;
    return `<div class="panel"><div class="panel-head"><h2>Bester Rechenstrang – ${a.listenName ? `${esc(a.listenName)}, ` : ''}${esc(a.taktName)}</h2>${a.zeitText ? `<span class="muted">${esc(a.zeitText)}</span>` : ''}
        <span class="muted">${a.titel ? `Meister seit ${dt(a.seit)} · ${nf(0).format(a.titel)}. Titelwechsel` : 'noch die Ausgangseinstellung'}</span></div>
      ${strang(a.meister, 'Meister')}
      <div class="cards ma-karten">
        <div class="card" title="Danach wird belohnt: Halten mit genau so viel Geld im Markt, wie der Meister hatte"><div class="l">Gegen gleich viel gehalten</div><div class="v ${klasse(m.mittel)}">${m.zahl ? proz(m.mittel) : '–'}</div><div class="s muted">${m.zahl > 1 ? `± ${nf(1, 1).format(2 * m.fehler)}, ` : ''}${nf(0).format(m.zahl)} Rechnungen</div></div>
        <div class="card"><div class="l">Besser als Halten</div><div class="v">${m.zahl ? `${nf(0).format(m.besser)} %` : '–'}</div></div>
        ${Number.isFinite(a.haltenAbstand) ? `<div class="card"><div class="l">Abstand zum Halten</div><div class="v ${klasse(a.haltenAbstand)}">${proz(a.haltenAbstand)}</div><div class="s muted">nur zur Ansicht</div></div>` : ''}
        ${vierKarte(a.vier)}
        <div class="card"><div class="l">Duelle</div><div class="v">${nf(0).format(a.duelle)}</div><div class="s muted">${nf(0).format(a.siege)} gewonnen</div></div>
        <div class="card"><div class="l">Vergleiche gerechnet</div><div class="v">${nf(0).format(a.gesamt)}</div></div></div>
      ${meisterErklaert(a)}
      ${window.tendenz.zeile(`live-${arenaId(a)}`, a.kurse)}
      ${k ? `<p><b>Kontrolle ${a.abschnittTage ? `in den neuesten ${a.abschnittTage} Tagen` : 'im neuesten Halbjahr'}</b> (nie zum Aussuchen benutzt, ${k.zahl} Rechnungen): Meister <b class="${klasse(k.meister)}">${proz(k.meister)}</b>${a.titel ? `, Ausgangseinstellung <b class="${klasse(k.ausgang)}">${proz(k.ausgang)}</b>` : ''}, nur halten <b class="${klasse(k.halten)}">${proz(k.halten)}</b></p>` : ''}
      ${a.ohneTitel >= 40 ? `<p><b>Hier ist wohl nichts mehr zu holen:</b> Die letzten ${nf(0).format(a.ohneTitel)} Herausforderer haben den Meister nicht geschlagen. Du kannst Live beenden und die Leistung woanders nutzen.</p>` : ''}
      ${d ? `<h3>Herausforderer Nr. ${nf(0).format(d.nr)} · ${d.endkampf ? 'Endkampf' : 'Vorkampf'}</h3>${d.buendel ? '<p class="muted">Er trägt auf einmal alles, was in den bisherigen Duellen über alle Listen hinweg vorn lag.</p>' : ''}${a.wartend ? `<p class="muted">Danach ${a.wartend === 1 ? 'kommt noch 1 übernommenes Ergebnis' : `kommen noch ${nf(0).format(a.wartend)} übernommene Ergebnisse`} dran.</p>` : ''}
        ${strang(d.gegner, 'Herausforderer')}
        <p>${d.paare} von ${d.ziel} Rechnungen · Vorsprung <b class="${klasse(d.vorsprung)}">${d.paare ? proz(d.vorsprung) : '–'}</b>${d.fehler ? ` <span class="muted">± ${nf(1, 1).format(2 * d.fehler)}</span>` : ''}</p>
        <div class="ma-balken" title="Fortschritt"><i style="width:${100 * d.paare / d.ziel}%"></i></div>
        <small class="muted">${d.endkampf ? `Auf dem Weg zum Titel: ${nf(0).format(weg)} %. Entschieden wird nach ${(d.staende || [60, 100, 150]).join(', ').replace(/, (\d+)$/, ' oder $1')} Rechnungen.` : `Nach ${d.vorkampf || st.vorkampf} ${a.aktie ? 'Abschnitten' : 'Aktien'} geht es bei einem Vorsprung in den Endkampf mit anderen ${a.aktie ? 'Abschnitten' : 'Aktien'}.`}</small>` : ''}</div>`;
  }

  /// Mehrere Aktien: eine Zeile je Aktie, die Einzelheiten auf Knopfdruck.
  const offeneAktien = new Set();
  const arenaId = a => `${a.liste}|${a.takt}`;
  function gruppe() {
    return `<div class="panel"><div class="panel-head"><h2>Jede Aktie mit eigener Einstellung</h2><span class="muted">${[...new Set(st.arenen.map(a => esc(a.taktName)))].join(', ')}${st.arenen[0].zeitText ? ` · ${esc(st.arenen[0].zeitText)}` : ''}</span></div>
      ${window.tendenz.zeile('live-gruppe', st.arenen.flatMap(a => a.kurse || []))}
      <div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th>Ihr Meister</th><th class="r">Gegen gleich viel gehalten</th><th class="r">Kontrolle gegen Halten</th><th>Herausforderer</th><th></th></tr>
      ${st.arenen.map((a, i) => { const d = a.duell, k = a.kontrolle, um = k ? k.meister - k.halten : 0; return `<tr><td>${kursLink(a.liste.slice(6), a.listenName)}<br><span class="muted">${esc(a.liste.slice(6))}${st.arenen.some(b => b.takt !== a.takt) ? ` · ${esc(a.taktName)}` : ''}</span></td>
        <td style="white-space:normal">${aenderung(a.meister)}${a.titel ? `<br><small class="muted">${nf(0).format(a.titel)}. Titelwechsel</small>` : ''}</td>
        <td class="r ${klasse(a.abstand.mittel)}">${a.abstand.zahl ? `<b>${proz(a.abstand.mittel)}</b><br><small class="muted">${nf(0).format(a.abstand.zahl)} Rechnungen</small>` : '–'}</td>
        <td class="r ${klasse(um)}">${k ? proz(um) : '–'}</td>
        <td>${d ? `Nr. ${nf(0).format(d.nr)}, ${d.endkampf ? 'Endkampf' : 'Vorkampf'}<br><small class="muted">${d.paare} von ${d.ziel}${d.paare ? ` · Vorsprung ${proz(d.vorsprung)}` : ''}${a.wartend ? ` · danach noch ${a.wartend} übernommen` : ''}</small>` : '–'}</td>
        <td class="r"><button type="button" class="btn ghost small" data-li-auf="${i}">${offeneAktien.has(arenaId(a)) ? 'Zuklappen' : 'Ansehen'}</button></td></tr>`; }).join('')}</table></div></div>
      ${st.arenen.filter(a => offeneAktien.has(arenaId(a))).map(arena).join('')}`;
  }

  /// Alles, was gerechnet wurde, über alle gezeigten Takte: entschiedene Duelle oder jeder einzelne Vergleich.
  let ansicht = 'vergleiche';
  // Wie im Kauftraining. Geordnet wird auf dem Server über alles Gespeicherte; hier nur noch über die Takte hinweg.
  const ord = { nach: 'neu', wer: 'meister', positiv: false, einmal: true };
  const einmal = () => kann('liveeinmal') && ord.einmal && !st?.arenen.some(einzeln);
  try { Object.assign(ord, JSON.parse(localStorage.getItem('bh-live-ordnung') || '{}')); } catch { /* Vorgaben */ }
  const wert = x => (ord.wer === 'gegner' ? x.gegner : x.meister);
  const TAG = 86400, PAKET = 20;
  /// Was „Auf Zeitspanne prüfen“ bekommt: dieselben Kurse wie im Live, also auch deren Endtag. Ältere Zeilen kennen ihn nicht.
  function zeitspanne(a, x) {
    if (!a.aktie && a.zeit?.includes('_')) { const [von, bis] = a.zeit.split('_').map(t => Date.parse(`${t}T12:00:00Z`) / 1000); return { jahre: a.jahre, von, bis }; }
    const tage = x.zurueck >= 0 ? x.zurueck : x.symbol.includes('@') ? +x.symbol.split('@')[1] : -1, jahre = x.jahre || a.jahre || 1.5;
    if (!(tage >= 0)) return { jahre };
    const bis = Math.floor(x.ts / TAG) * TAG - tage * TAG - TAG / 2;
    return { jahre, von: bis - Math.round(jahre * 365) * TAG, bis };
  }
  const pruefen = (a, papiere, zeit) => window.zeitspannePruefen({ papiere, ...zeit, takt: a.takt, taktName: a.taktName, woher: 'aus dem Live', live: { liste: a.liste, takt: a.takt, zeit: a.zeit || '', name: `${a.listenName}, ${a.taktName}` } });
  const handel = n => (n >= 0 ? `<br><small class="muted">${n ? `${nf(0).format(n)} Handel` : 'kein Handel'}</small>` : '');
  /// Mehrere einzelne Aktien, jede mit eigenem Meister
  const istGruppe = () => new Set(st.arenen.map(a => a.liste)).size > 1 && st.arenen.every(a => a.aktie);
  const einzeln = a => a.aktie && !istGruppe();
  const zeilenName = (a, x) => (a.aktie ? `${istGruppe() ? `<b>${esc(a.listenName)}</b><br>` : ''}${esc(x.name)}` : `${kursLink(x.symbol, x.name)}<br><span class="muted">${esc(x.symbol)}</span>`);
  const papier = (a, x) => { const symbol = x.symbol.split('@')[0]; return { symbol, name: a.aktie ? a.listenName : x.name }; };
  /// Die obersten Aktien der gezeigten Reihenfolge als Paket. Ein Paket hat nur einen Takt und einen Zeitraum.
  function paket(z) {
    const a = z[0]?.a;
    if (!a) return null;
    const p = new Map();
    for (const q of z) if (q.a.takt === a.takt && q.a.liste === a.liste && q.a.zeit === a.zeit && p.size < PAKET) { const w = papier(q.a, q.x); if (!p.has(w.symbol)) p.set(w.symbol, w); }
    return { a, papiere: [...p.values()], zeit: a.zeit && !a.aktie ? zeitspanne(a, z[0].x) : { jahre: a.aktie ? (+a.zeit > 0 && +a.zeit < 5 ? +a.zeit : 5) : a.jahre || z[0].x.jahre || 1.5 } };
  }
  let gezeigt = [];
  const fondsId = (a, symbol) => [symbol, a.takt, a.liste, a.zeit || ''].join('|');
  const fondsKnopf = (a, p) => { const an = anlegen.has(fondsId(a, p.symbol)); return kann('livezeit') ? ` <button type="button" class="btn ghost small" data-li-fonds="${esc(JSON.stringify({ symbol: p.symbol, takt: a.takt, liste: a.liste, zeit: a.zeit || '' }))}" title="Rechnet die Aktie mit dem Meister neu, bis heute"${an ? ' disabled' : ''}>${an ? 'Wird gerechnet …' : 'Mit Meister als Fonds'}</button>` : ''; };
  const wahlPapier = (a, x) => { const p = papier(a, x); return { s: p.symbol, n: p.name, ...(kann('livezeit') ? { f: { weg: '/api/live/alsfonds', d: { symbol: p.symbol, takt: a.takt, liste: a.liste, zeit: a.zeit || '' } } } : {}) }; };
  function zusammen() {
    const l = st.lauf, s = l?.stand, E = window.erklaerung;
    if (!s) return '';
    const karte = (t, x, u) => `<div class="card"><div class="l">${t}</div><div class="v ${klasse(x)}">${proz(x)}</div><div class="s muted">${u}</div></div>`;
    return `<h3>${l.aktiv ? 'Live-Stand' : `Endstand${l.ende ? ` vom ${dt(l.ende)}` : ''}`} · ${esc(l.listenName)}</h3>
      <div class="cards ma-karten"><div class="card"><div class="l">Vergleiche fertig</div><div class="v">${nf(0).format(s.zahl)}</div><div class="s muted">${nf(0).format(s.duelle)} Duelle, ${nf(0).format(s.titel)} neue Meister</div></div>
        ${karte('Meister im Schnitt', s.meister, `${nf(0).format(100 * s.meisterBesser / s.zahl)} % besser als Halten`)}
        ${karte('Herausforderer im Schnitt', s.gegner, `${nf(0).format(100 * s.gegnerBesser / s.zahl)} % besser als Halten`)}
        ${karte('Nur halten', s.halten, 'dieselben Vergleiche')}</div>
      ${s.zahl ? E.kasten([
        E.ertrag('Meister', s.meister, 'Ertrag mit der besten bisher gefundenen Einstellung.'), E.ertrag('Herausforderer', s.gegner, 'Ertrag mit den leicht geänderten Einstellungen, die gegen den Meister antreten.'),
        E.halten(s.halten), E.differenz('Differenz des Meisters', s.meister, s.halten, 'Meister'),
        E.punkt('Unterschied', null, `Diese Spalte in der Tabelle ist dieselbe Rechnung für eine einzelne Zeile, im Moment für ${ord.wer === 'gegner' ? 'den Herausforderer' : 'den Meister'}.`),
      ], E.fazit(s.meister, s.halten)) : ''}`;
  }
  function verlauf() {
    if (!st.arenen.length) return '';
    const mehrere = new Set(st.arenen.map(a => a.takt)).size > 1, takt = a => (mehrere ? `<br><span class="muted">${esc(a.taktName)}</span>` : '');
    const rang = was => (ord.nach === 'neu' ? q => q.x.ts : was === 'verlauf' ? q => q.x.vorsprung : ord.nach === 'pruef' ? q => wert(q.x) : q => wert(q.x) - q.x.halten);
    const alle = was => st.arenen.flatMap(a => a[was].map(x => ({ a, x }))).filter(q => !ord.positiv || (was === 'verlauf' ? q.x.vorsprung : wert(q.x)) > 0)
      .sort((p, q) => rang(was)(q) - rang(was)(p)).slice(0, 100);
    /// Jede Aktie nur einmal, auch über zwei Takte hinweg: die oberste Zeile der gewählten Reihenfolge bleibt.
    const jeAktie = z => { const da = new Set(); return !einmal() ? z : z.filter(({ a, x }) => { const s = papier(a, x).symbol; return !da.has(s) && da.add(s); }); };
    const k = (id, t) => `<button type="button" class="btn ghost small${ansicht === id ? ' gewaehlt' : ''}" data-li-ansicht="${id}">${t}</button>`;
    const vergleiche = () => {
      const z = gezeigt = jeAktie(alle('letzte'));
      const l = st.arenen.flatMap(a => a.laufend.map(x => ({ a, x })));   // alle, sonst ließe sich nicht jeder Strang abbrechen
      return !z.length && !l.length ? `<p class="muted">${ord.positiv ? 'Keine Zeile ist im Plus.' : 'Noch nichts gerechnet.'}</p>`
        : `<div class="table-wrap"><table class="tbl"><tr><th>Gerechnet</th><th>Was</th><th class="r">Duell</th><th class="r">Meister</th><th class="r">Herausforderer</th><th class="r">Nur halten</th><th class="r">Unterschied</th><th>Stand</th><th></th></tr>
        ${l.map(({ a, x }) => {
          const halb = x.meister != null, p = Math.max(0, Math.min(100, x.stand?.prozent || 0));
          return `<tr class="fonds-unter"><td class="muted">seit ${dauer(st.jetzt - x.seit)}${takt(a)}</td><td>${zeilenName(a, x)}</td><td class="r">${a.duell?.nr || '–'}</td>
          <td class="r ${klasse(x.meister)}">${halb ? proz(x.meister) : `${nf(0).format(p)} %<br><small class="muted">rechnet</small>`}</td><td class="r">${halb ? `${nf(0).format(p)} %<br><small class="muted">rechnet</small>` : '<span class="muted">wartet</span>'}</td>
          <td class="r ${klasse(x.halten)}">${halb ? proz(x.halten) : '–'}</td><td class="r">–</td><td><i class="li-punkt"></i>live<div class="ma-balken"><i style="width:${(halb ? 50 : 0) + p / 2}%"></i></div></td><td class="r">${x.strang ? `<button type="button" class="btn ghost small" data-li-strang="${esc(x.strang)}" data-n="${esc(x.name)}" title="Bricht diesen Rechenstrang ab. Er bleibt aus, bis du ihn oben wieder startest.">Abbrechen</button>` : ''}</td></tr>`;
        }).join('')}
        ${z.map(({ a, x }, i) => `<tr><td class="muted">${einzeln(a) ? '' : window.papierWahl.kasten('live', wahlPapier(a, x))}${dt(x.ts)}${takt(a)}</td><td>${zeilenName(a, x)}</td><td class="r">${x.nr || '–'}</td>
          <td class="r ${klasse(x.meister)}">${proz(x.meister)}${handel(x.handelMeister)}</td><td class="r ${klasse(x.gegner)}">${proz(x.gegner)}${handel(x.handelGegner)}</td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(wert(x) - x.halten)}"><b>${proz(wert(x) - x.halten)}</b></td>
          <td><small class="muted">fertig, besser war:</small><br>${Math.abs(x.meister - x.gegner) < 0.05 ? 'beide gleich' : x.meister > x.gegner ? 'Meister' : '<b>Herausforderer</b>'}</td>
          <td class="r"><button type="button" class="btn ghost small" data-li-pruef="${i}">Auf Zeitspanne prüfen</button>${kann('handelsbild') ? ` <button type="button" class="btn ghost small" data-li-bild="${i}" title="Rechnet die Aktie mit dem jetzigen Meister und zeigt, wann wie viel verkauft wurde">Diagramm</button>` : ''}${einzeln(a) ? '' : fondsKnopf(a, papier(a, x))}</td></tr>`).join('')}</table></div>`;
    };
    const duelle = () => {
      const z = alle('verlauf');
      return !z.length ? `<p class="muted">${ord.positiv && st.arenen.some(a => a.duelle) ? 'Kein Herausforderer lag vorn.' : 'Noch kein Duell entschieden. Das erste steht hier, sobald der Vorkampf vorbei ist.'}</p>`
        : `<div class="table-wrap"><table class="tbl"><tr><th>Entschieden</th><th class="r">Duell</th><th>Was der Herausforderer anders machte</th><th class="r">Vergleiche</th><th class="r">Vorsprung</th><th>Ergebnis</th></tr>
        ${z.map(({ a, x }) => `<tr><td class="muted">${dt(x.ts)}${takt(a)}${istGruppe() ? `<br><b>${esc(a.listenName)}</b>` : ''}</td><td class="r">${x.nr}</td><td style="white-space:normal">${aenderung(x.gegner)}</td><td class="r">${x.paare}</td>
          <td class="r ${klasse(x.vorsprung)}">${proz(x.vorsprung)} <span class="muted">± ${nf(1, 1).format(2 * x.fehler)}</span></td>
          <td>${x.sieg ? '<b class="pos">neuer Meister</b>' : x.endkampf ? 'im Endkampf verloren' : 'im Vorkampf verloren'}</td></tr>`).join('')}</table></div>`;
    };
    const s = (id, t, titel) => `<button type="button" class="btn ghost small${ord.nach === id || (ansicht === 'duelle' && id !== 'neu' && ord.nach !== 'neu') ? ' gewaehlt' : ''}" data-li-ord="${id}" title="${titel}">${t}</button>`;
    const w = (id, t) => `<button type="button" class="btn ghost small${ord.wer === id ? ' gewaehlt' : ''}" data-li-wer="${id}">${t}</button>`;
    const duell = ansicht === 'duelle', tabelle = duell ? duelle() : vergleiche(), pk = duell ? null : paket(gezeigt);
    const zahl = duell ? 0 : st.arenen.reduce((n, a) => n + (a.letzteZahl ?? a.letzte.length), 0), positive = st.arenen.reduce((n, a) => n + (a.letztePositiv ?? 0), 0);
    const nach = { neu: 'neueste zuerst', pruef: 'größte Wertsteigerung zuerst', unterschied: 'größter Abstand zum Halten zuerst' };
    return `<div class="panel"><div class="panel-head"><h2>Verlauf</h2><span class="muted">${duell ? (ord.nach === 'neu' ? 'neueste zuerst' : 'größter Vorsprung zuerst')
        : `${nf(0).format(zahl)} Vergleiche gespeichert · ${nach[ord.nach]}${ord.positiv && zahl > positive ? ` · ${nf(0).format(zahl - positive)} ausgeblendet` : ''}`}</span></div>
      ${zusammen()}
      <div class="btns" style="margin-bottom:8px">${k('vergleiche', 'Einzelne Vergleiche')}${k('duelle', `Entschiedene Duelle (${nf(0).format(st.arenen.reduce((s, a) => s + a.duelle, 0))})`)}</div>
      <div class="btns" style="margin-bottom:8px">${s('neu', 'Neueste zuerst', 'Zuletzt gerechnet zuerst')}${duell ? s('unterschied', 'Vorsprung ↓', 'Größter Vorsprung des Herausforderers zuerst')
        : s('pruef', 'Wertsteigerung ↓', 'Größter Ertrag im Prüfteil zuerst') + s('unterschied', 'Abstand zum Halten ↓', 'Größter Vorsprung gegenüber bloßem Halten zuerst')}
        <button type="button" class="btn ghost small${ord.positiv ? ' gewaehlt' : ''}" data-li-positiv>Nur positive</button>
        ${!duell && kann('liveeinmal') && !st.arenen.some(einzeln) ? `<button type="button" class="btn ghost small${ord.einmal ? ' gewaehlt' : ''}" data-li-einmal title="Aus: jeder Lauf bekommt eine eigene Zeile">Jede Aktie nur einmal</button>` : ''}
        ${duell || st.arenen.some(einzeln) ? '' : window.papierWahl.oberste('live', 'Live', gezeigt.map(q => wahlPapier(q.a, q.x)), true)}</div>
      ${duell || !gezeigt.length || st.arenen.some(einzeln) ? '' : window.papierWahl.leiste('live', 'Live', true)}
      ${!duell && einmal() && ord.nach !== 'neu' ? '<small class="hint">Gezeigt wird je Aktie ihr bester Lauf. Der Beste aus vielen Läufen hatte oft auch Glück.</small>' : ''}
      ${duell ? '' : `<div class="btns" style="margin-bottom:8px"><span class="muted">Es zählt das Ergebnis vom</span>${w('meister', 'Meister')}${w('gegner', 'Herausforderer')}</div>`}
      ${pk ? `<div class="btns" style="margin-bottom:8px"><button type="button" class="btn ghost" id="liPaket">${pk.papiere.length === 1 ? esc(pk.papiere[0].name) : `Die obersten ${pk.papiere.length} Aktien`} auf Zeitspanne prüfen</button>${einzeln(pk.a) ? fondsKnopf(pk.a, pk.papiere[0]) : ''}${kann('livezeit') ? ' <button type="button" class="btn ghost" id="liCsv">Alle als CSV speichern</button>' : ''}</div>
      <small class="hint">${kann('livepruefen') ? 'Übertragen werden Aktie, Takt, Zeitraum und die Einstellung des Meisters. Daneben sucht die Prüfung eigene Sätze für einen Agenten.' : 'Übertragen werden Aktie, Takt und Zeitraum.'}</small>` : ''}
      ${tabelle}
      ${!duell && zahl > 100 && gezeigt.length === 100 ? '<small class="hint">Gezeigt werden die ersten 100 dieser Reihenfolge.</small>' : ''}</div>`;
  }

  function zeichnen() {
    if (!st) { ziel().innerHTML = '<div class="panel"><p class="muted">Lädt …</p></div>'; return; }
    ziel().innerHTML = `${kopf()}${istGruppe() ? gruppe() : st.arenen.map(arena).join('')}${verlauf()}${window.laufVerlauf.html('live')}${st.arenen.length ? `<p class="hint">Belohnt wird „gegen gleich viel gehalten“: der Abstand zu Halten mit genau so viel Geld im Markt. So gewinnt niemand nur, weil er bei fallenden Kursen wenig kauft. Gezählt werden nur Rechnungen nach dem Titelgewinn. Steht dort ein Minus,
      ist der Meister zwar die beste gefundene Einstellung, sein Kaufen und Verkaufen brachte aber nichts. Bei Stunden-Takten kommen alle Kurse aus denselben zwei Jahren, das kann in Zukunft anders aussehen.</p>` : ''}`;
    ziel().querySelectorAll('[data-li-auf]').forEach(b => b.onclick = () => { const id = arenaId(st.arenen[+b.dataset.liAuf]); if (!offeneAktien.delete(id)) offeneAktien.add(id); zeichnen(); });
    ziel().querySelectorAll('[data-zl]').forEach(b => b.onclick = () => { welcher = +b.dataset.zl; dazu = false; holen(); });
    ziel().querySelectorAll('[data-zl-dazu]').forEach(b => b.onclick = () => { dazu = !dazu; zeichnen(); });
    ziel().querySelectorAll('[data-li-ansicht]').forEach(b => b.onclick = () => { ansicht = b.dataset.liAnsicht; zeichnen(); });
    const ordnen = neu => { Object.assign(ord, neu); try { localStorage.setItem('bh-live-ordnung', JSON.stringify(ord)); } catch { /* voll */ } zeichnen(); holen(); };
    ziel().querySelectorAll('[data-li-ord]').forEach(b => b.onclick = () => ordnen({ nach: b.dataset.liOrd }));
    ziel().querySelectorAll('[data-li-wer]').forEach(b => b.onclick = () => ordnen({ wer: b.dataset.liWer }));
    ziel().querySelectorAll('[data-li-positiv]').forEach(b => b.onclick = () => ordnen({ positiv: !ord.positiv }));
    ziel().querySelectorAll('[data-li-einmal]').forEach(b => b.onclick = () => ordnen({ einmal: !ord.einmal }));
    const zeilen = gezeigt;
    ziel().querySelectorAll('[data-li-pruef]').forEach(b => b.onclick = () => { const { a, x } = zeilen[+b.dataset.liPruef]; pruefen(a, [papier(a, x)], zeitspanne(a, x)); });
    ziel().querySelectorAll('[data-li-bild]').forEach(b => b.onclick = () => {
      const { a, x } = zeilen[+b.dataset.liBild], p = papier(a, x), t = zeitspanne(a, x), tag = ts => new Date(ts * 1000).toISOString().slice(0, 10);
      window.handelsbild.fenster(p.name, () => api.post('/api/live/pruefen', { symbol: p.symbol, liste: a.liste, takt: a.takt, zeit: a.zeit || '', spanne: t.bis ? `${tag(t.von)}_${tag(t.bis)}` : String(t.jahre) }),
        r => `${esc(r.meister)}, neu gerechnet mit anderem Zufallsstart: ${proz(r.pruef)} im Prüfteil, nur halten ${proz(r.halten)}. Die Zahl kann darum von der Zeile im Verlauf abweichen.`);
    });
    if ($('#liPaket')) $('#liPaket').onclick = () => { const p = paket(zeilen); if (p) pruefen(p.a, p.papiere, p.zeit); };
    ziel().querySelectorAll('[data-li]').forEach(s => s.onchange = () => {
      if (s.dataset.li === 'liste' && s.value.startsWith('klein:')) { s.blur(); kleineWaehlen(s.value.slice(6)); return; }
      wahl[s.dataset.li] = s.value;
      merken();
      if (s.dataset.li === 'zeit' || s.dataset.li === 'takt') { if (s.dataset.li === 'takt' || wahl.zeit === 'monate') zeitAnpassen(); merken(); s.blur(); zeichnen(); holen(); }
      if (s.dataset.li === 'liste') { s.blur(); waehlen(s.value, (st.aktien || []).find(x => x.liste === s.value)?.listenName || (s.value === wahl.liste ? wahl.name : '')); }   // den Meister dieser Liste zeigen
    });
    ziel().querySelectorAll('[data-li-tag]').forEach(x => x.onchange = () => {
      wahl[x.dataset.liTag] = x.value;
      if (x.dataset.liTag === 'monate') { zeitAnpassen(); x.value = wahl.monate; holen(); }
      merken();
    });
    ziel().querySelectorAll('[data-li-fonds]').forEach(b => b.onclick = async () => {
      const d = JSON.parse(b.dataset.liFonds), id = [d.symbol, d.takt, d.liste, d.zeit].join('|');
      anlegen.add(id); b.disabled = true; b.textContent = 'Wird gerechnet …';
      try {
        const f = await api.post('/api/live/alsfonds', d);
        await refresh();
        toast(`${f.name} angelegt`, 'Er liegt im Reiter „Eigene Fonds“. Gekauft wurde noch nichts.', 'ok');
      } catch (e) { toast('Nicht angelegt', e.message, 'err'); }
      anlegen.delete(id);
      if (offen) zeichnen();
    });
    if ($('#liSuche')) $('#liSuche').oninput = e => suchen(e.target.value);
    const tun = (id, was) => { const b = $('#' + id); if (b) b.onclick = async () => { b.disabled = true; try { await was(); } catch (e) { toast('Das hat nicht geklappt', e.message, 'err'); } await holen(); }; };
    tun('liCsv', async () => {
      const s = await api.get(`/api/live/stand?${frage().replace('&einmal=1', '')}&alle=1&lauf=${st.lauf?.beginn || 0}`), k = v => String(v ?? '').replace('.', ',');
      const text = [['Gerechnet', 'Kürzel', 'Name', 'Takt', 'Zeitspanne', 'Duell', 'Meister %', 'Herausforderer %', 'Nur halten %', 'Handel Meister', 'Handel Herausforderer', 'Jahre', 'Endet Tage zurück'],
        ...s.arenen.flatMap(a => a.letzte.map(x => [new Date(x.ts * 1000).toLocaleString('de-DE'), x.symbol.split('@')[0], x.name, a.taktName, a.zeitText, x.nr || '', k(x.meister), k(x.gegner), k(x.halten), x.handelMeister >= 0 ? x.handelMeister : '', x.handelGegner >= 0 ? x.handelGegner : '', k(x.jahre || a.jahre), x.zurueck >= 0 ? x.zurueck : '']))]
        .map(r => r.map(f => `"${String(f).replace(/"/g, '""')}"`).join(';')).join('\r\n');
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob(['\ufeff' + text], { type: 'text/csv' })); a.download = 'live.csv'; a.click(); URL.revokeObjectURL(a.href);
    });
    const starten = async mehr => { if (kann('livezeit') && wahl.zeit === 'genau' && !zeitId()) throw new Error('Bitte „Von“ und „Bis“ ausfüllen.'); await api.post('/api/live/starten', { ...mehr, zeit: zeitId(), liste: wahl.liste, name: wahl.name || undefined, takt: wahl.takt, instanzen: +wahl.instanzen, geduld: +wahl.geduld, ...(ergebnis() ? { ergebnisse: [].concat(ergebnis().werte) } : {}), ...(istAktie() && wahl.namen ? { namen: wahl.namen } : {}) }); wahl.ergebnis = null; merken(); };
    tun('liStart', () => starten({}));
    tun('liDazu', async () => {
      await starten({ dazu: 1 });
      dazu = false;
      const s = await api.get('/api/live/stand');
      welcher = Math.max(...window.laufVerlauf.laufende(s).map(l => l.beginn));
      toast('Zweites Live gestartet', 'Beide teilen sich jetzt die Rechenleistung.', 'ok');
    });
    if ($('#liOhne')) $('#liOhne').onclick = () => { wahl.ergebnis = null; merken(); zeichnen(); };
    if ($('#liPause')) tun('liPause', () => api.post('/api/live/pausieren', { lauf: st.lauf.beginn }));
    if ($('#liWeiter')) tun('liWeiter', () => api.post('/api/live/fortsetzen', { lauf: st.lauf.beginn }));
    if ($('#liAlleAn')) tun('liAlleAn', () => api.post('/api/live/fortsetzen', { lauf: st.lauf.beginn, alle: 1 }));
    ziel().querySelectorAll('[data-li-strang]').forEach(b => b.onclick = async () => {
      b.disabled = true;
      try {
        const r = await api.post('/api/live/strang', { strang: b.dataset.liStrang });
        toast(r.schonFertig ? 'Schon fertig' : 'Strang abgebrochen', r.schonFertig ? `${b.dataset.n} war gerade fertig geworden.` : 'Er bleibt aus. Oben startest du ihn wieder.', 'ok');
      } catch (e) { toast('Nicht abgebrochen', e.message, 'err'); }
      holen();
    });
    tun('liStopp', async () => { const l = st.lauf; if (await fragen(`Live „${l.listenName}“ beenden? Meister und Duelle bleiben erhalten.`)) await api.post('/api/live/stoppen', { lauf: l.beginn }); });
    tun('liLeer', async () => { if (await fragen('Meister und Duelle dieser Aktienliste und Zeitspanne vergessen und von vorn beginnen?')) await api.post('/api/live/leeren', { liste: wahl.liste, zeit: zeitId() }); });
  }

  const frage = () => `liste=${encodeURIComponent(wahl.liste)}&zeit=${encodeURIComponent(zeitId())}&ordnung=${ord.nach}&wer=${ord.wer}${ord.positiv ? '&positiv=1' : ''}${kann('liveeinmal') && ord.einmal ? '&einmal=1' : ''}`;
  window.laufVerlauf.anmelden('live', {
    offen: 'Jede Zeile ist ein Vergleich. Gezählt wird, was der Meister dabei erreicht hat.',
    async zeilen(k) {
      const s = await api.get(`/api/live/stand?liste=${encodeURIComponent(k.einst.liste)}&zeit=${encodeURIComponent(k.einst.zeit)}&alle=1&lauf=${k.ts}`);
      return s.arenen.flatMap(a => a.letzte.filter(x => x.ts >= k.ts && x.ts <= (k.ende || Infinity))
        .map(x => ({ symbol: x.symbol.split('@')[0], name: a.aktie ? a.listenName : x.name, info: a.taktName, ertrag: x.meister, halten: x.halten, handel: x.handelMeister })));
    },
    laden(k, d) {
      if (st?.lauf?.aktiv && !dazuOeffnen()) { toast('Ergebnis geladen', 'Die Einstellungen bleiben, wie sie sind, weil Live gerade läuft.', 'ok'); return; }
      const { liste, name, takt, zeit, instanzen } = k.einst;
      Object.assign(wahl, { takt, zeit, instanzen, ergebnis: null });
      if (liste.startsWith('aktie:')) wahl.namen = Object.fromEntries(liste.slice(6).split(',').map(s => [s, d.zeilen.find(x => x.symbol === s)?.name || s]));
      waehlen(liste, name);
      toast('Geladen', dazu ? 'Live läuft gerade. Mit „Dazu starten“ oben rechnet diese Auswahl zusätzlich.' : 'Ergebnis und Einstellungen sind wieder da.', 'ok');
    },
  });

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      if (!indizes.length) indizes = (await api.get('/api/agent/reihe/indizes')).indizes || [];
      st = await api.get(`/api/live/stand?${frage()}&lauf=${welcher}`);
      if (wunsch) dazuOeffnen();   // beim Übernehmen war der Stand noch nicht oder nicht mehr aktuell
      wunsch = false;
      if (window.laufVerlauf.laufende(st).length !== 1) dazu = false;
      for (const l of st.beide || (st.lauf ? [st.lauf] : [])) window.laufVerlauf.lauf('live', l, { titel: l.listenName || 'Live', takt: window.bhTakt.namen.find(x => x[0] === l.takt)?.[1] || '12 Stunden und 1 Tag im Wechsel', zeit: l.zeit ? zeitName(l.zeit) : l.liste.startsWith('aktie:') ? 'Letzte 8 Jahre' : 'Zeitspanne passend zum Takt',
        einst: { liste: l.liste, name: l.listenName || '', takt: l.takt, zeit: l.zeit || '', instanzen: String(l.instanzen) } });
      if (offen && !ziel().contains(document.activeElement?.closest('select, input'))) zeichnen();
    } catch { /* Neustart oder Aussetzer: beim nächsten Mal wieder */ }
    finally { holt = false; }
  }

  /// Eine Aktie von woanders übernehmen (Knopf im Verlauf der Trainer)
  const spanne = jahre => (+jahre > 0 ? String(+jahre) : '');
  /// Mit ergebnis (aus dem Verlauf der beiden Trainer) tritt dessen Einstellung beim nächsten Start als erster Herausforderer an.
  window.liveAktie = (symbol, name, takt, jahre, ergebnis, woher) => window.liveAktien([{ symbol, name }], takt, jahre, ergebnis ? [ergebnis] : null, woher);
  /// Mehrere Aktien in einem Lauf, jede mit eigenem Meister. Geordnet wie auf dem Server (BoersenMeister.Aktien), sonst fände die Seite die Gruppe nicht.
  window.liveAktien = (papiere, takt, jahre, ergebnis, woher, titel) => {
    const namen = Object.fromEntries(papiere.map(x => [x.symbol, x.name || x.symbol])), kuerzel = Object.keys(namen).sort(), liste = 'aktie:' + kuerzel.join(',');
    const name = titel || (kuerzel.length <= 3 ? kuerzel.map(s => namen[s]).join(', ') : `${namen[kuerzel[0]]}, ${namen[kuerzel[1]]} und ${kuerzel.length - 2} weitere`);
    const wunsch = [takt, +jahre === 8 ? '' : spanne(jahre)];   // 8 Jahre sind dort die Vorgabe
    if (takt) Object.assign(wahl, { takt, zeit: wunsch[1] });
    wahl.ergebnis = ergebnis ? { liste, werte: ergebnis, woher } : null;
    wahl.namen = namen;
    dazuOeffnen();
    waehlen(liste, name.length > 80 ? `${kuerzel.length} Aktien` : name); setView('live'); window.scrollTo(0, 0);
    if (dazu && !ergebnis) toast('Live läuft gerade', 'Mit „Dazu starten“ rechnet diese Auswahl zusätzlich, beide teilen sich die Leistung.', 'ok');
    if (!ergebnis) return;
    const anders = wahl.takt !== wunsch[0] || wahl.zeit !== wunsch[1];
    toast('In Live übernommen', dazu ? 'Live läuft gerade. Mit „Dazu starten“ rechnet diese Auswahl zusätzlich, beide teilen sich die Leistung.' : st?.lauf?.aktiv ? 'Live läuft gerade. Brich es ab und starte es dann mit dieser Auswahl.'
      : anders ? `Takt oder Zeitspanne gab es für einzelne Aktien nicht, eingestellt ist jetzt: ${window.bhTakt.namen.find(x => x[0] === wahl.takt)?.[1] || wahl.takt}, ${wahl.zeit ? zeitName(wahl.zeit) : 'letzte 8 Jahre'}.`
      : 'Prüf die Einstellungen und drück auf „Live starten“.', 'ok');
  };
  window.liveAnzeigen = v => {
    const reiter = $('#tabs [data-view=live]');
    if (!reiter || !kann('live') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'live';
    if (auf === offen) return;
    offen = auf;
    clearInterval(uhr);
    if (auf) { zeichnen(); holen(); uhr = setInterval(() => { if (!document.hidden) holen(); }, 2000); }
  };
})();
