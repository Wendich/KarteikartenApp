'use strict';
/* Börsenspiel – automatisch abfertigen: Endet ein Kauf- oder Tiefentraining, eine Index-Reihe, ein Marathon oder ein Live-Lauf, gehen seine
   Aktien von selbst durch „Auf Zeitspanne prüfen“. Der Haken steht neben jedem Startknopf (feld), die Ergebnisse oben im Reiter
   „Auf Zeitspanne prüfen“ (zeichnen). Gerechnet wird mit derselben Adresse wie dort, das Formular des Nutzers bleibt unberührt.

   Alles liegt in localStorage: Marathon und Live laufen auf dem Server weiter, auch wenn die Seite zu ist. Abgefertigt wird dann beim
   nächsten Öffnen. navigator.locks sorgt dafür, dass bei mehreren offenen Tabs nur einer rechnet.

   Das Tiefentraining ist dieselbe Seite in einem Rahmen: Dort gibt es nur den Haken, gerechnet wird in der Hauptseite. */
window.autoPruefen = (() => {
  const WAHL = 'bh-autopruefen', LAEUFE = 'bh-autopruefen-laeufe', MAX_AKTIEN = 100, MAX_LAEUFE = 10;
  const NAME = { kauf: 'Kauftraining', tief: 'Tiefentraining', reihe: 'Index-Reihe', marathon: 'Marathon', live: 'Live', massentest: 'Massentest' };
  const TAKTE = [['60m', '1 Stunde'], ['90m', '1,5 Stunden'], ['2h', '2 Stunden'], ['4h', '4 Stunden'], ['12h', '12 Stunden'], ['1d', '1 Tag']];
  const TAG = 1 / 365, VIER = 'm4', JAHRE = [[VIER, 'Letzte 4 Monate einzeln, Durchschnitt'], [String(30 * TAG), '30 Tage'], [String(91 * TAG), '3 Monate'], ['0.5', '6 Monate'], ['1', '1 Jahr'], ['1.5', '1,5 Jahre'], ['2', '2 Jahre'], ['3', '3 Jahre']];
  const DIFFERENZ = [['beide', 'positive und negative'], ['positiv', 'nur positive'], ['negativ', 'nur negative']];
  const haupt = () => (TIEF ? window.parent : window);
  const lesen = (k, sonst) => { try { return JSON.parse(localStorage.getItem(k)) ?? sonst; } catch { return sonst; } };
  const schreiben = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); return true; } catch { return false; } };
  /// Seit dem 28.12.2026 ist der Schnitt aus 4 einzelnen Monaten voreingestellt. Eine ältere gemerkte Zeitspanne gilt nicht mehr, eine neu gewählte schon.
  /// Der Massentest hat eigene Werte und ist von Anfang an eingeschaltet (Wunsch des Nutzers): Durchschnitt der letzten 4 Monate, Takt 4 Stunden.
  const EIGEN = { massentest: { takt: '4h', jahre: VIER, differenz: 'beide' } };
  const wahlFuer = typ => { const w = wahl(); return EIGEN[typ] ? { ...w, ...EIGEN[typ], ...w.eigen?.[typ], an: { [typ]: true, ...w.an } } : w; };
  const wahl = () => { const w = lesen(WAHL, {}); if (!w.v4) { delete w.jahre; w.v4 = 1; } return { takt: '90m', jahre: VIER, differenz: 'beide', an: {}, erledigt: {}, ...w }; };
  const aendern = f => { const w = wahl(); f(w); schreiben(WAHL, w); };
  const laeufe = () => { const l = lesen(LAEUFE, []); return Array.isArray(l) ? l : []; };
  const allein = (name, f) => (navigator.locks ? navigator.locks.request(name, f) : f());
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x || 0)} %`;
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');

  /* ───────── Der Haken neben dem Startknopf ───────── */
  const auswahl = (id, titel, werte, w) => `<label>${titel} <select data-ap="${id}">${werte.map(([k, t]) => `<option value="${k}"${String(w[id]) === k ? ' selected' : ''}>${t}</option>`).join('')}</select></label>`;
  /// beginn: welcher Lauf gerade gezeigt wird. Nur mit ihm gibt es „Jetzt auswerten“.
  function feld(typ, beginn = 0) {
    if (!kann('autosaetze') || typ === 'massentest' && !kann('massentestauto')) return '';
    const w = wahlFuer(typ), an = !!w.an[typ];
    return `<div class="ap" data-ap-feld="${typ}" data-ap-beginn="${beginn}"><label class="ap-haken"><input type="checkbox" data-ap-an="${typ}"${an ? ' checked' : ''}> <b>Danach automatisch auf Zeitspanne prüfen</b></label>
      ${an || beginn ? `<div class="ap-wahl">${auswahl('takt', 'Takt', TAKTE, w)}${auswahl('jahre', 'Zeitspanne', JAHRE, w)}${auswahl('differenz', 'Differenz zum Halten', DIFFERENZ, w)}</div>
        <small class="muted">${w.takt === '90m' ? '1,5 Stunden gibt es nur für viele Kryptowährungen über so lange Zeit. Aktien rechnen mit 2 Stunden. ' : ''}${w.jahre === VIER ? 'Jeder der letzten 4 Monate zählt einzeln, gezeigt wird ihr Durchschnitt. ' : ''}${+w.jahre < 0.5 ? 'So kurze Zeiträume sagen wenig, bei Aktien fehlen mit 4 Stunden und mehr oft die Kurse. ' : ''}${typ === 'live' && an ? 'Startet von selbst, sobald du Live abbrichst. ' : ''}${
          !an ? '' : typ === 'kauf' || typ === 'tief' ? 'Diese Seite muss offen bleiben.' : 'Ist die Seite dann zu, geht es beim nächsten Öffnen los.'}</small>` : ''}
      ${beginn ? `<button type="button" class="btn small" data-ap-jetzt title="Nimmt die Aktien, die bis jetzt ein Ergebnis haben. Der Lauf rechnet weiter.">Jetzt auswerten</button> ` : ''}${laeufe().length ? '<button type="button" class="btn ghost small" data-ap-zeigen>Ergebnisse ansehen</button>' : ''}</div>`;
  }
  const felderNeu = () => document.querySelectorAll('[data-ap-feld]').forEach(e => { e.outerHTML = feld(e.dataset.apFeld, +e.dataset.apBeginn); });

  document.addEventListener('change', async e => {
    const { ap, apAn } = e.target.dataset || {};
    if (!ap && !apAn) return;
    e.stopPropagation();
    const wert = apAn ? e.target.checked : e.target.value, typ = e.target.closest('[data-ap-feld]')?.dataset.apFeld;
    e.target.blur();   // Marathon und Live zeichnen sich nicht neu, solange ein Feld den Fokus hat
    if (ap) aendern(w => { if (EIGEN[typ]) w.eigen = { ...w.eigen, [typ]: { ...w.eigen?.[typ], [ap]: wert } }; else w[ap] = wert; });
    else {
      aendern(w => { w.an[apAn] = wert; });
      // Was schon vorher zu Ende war, wird nicht nachträglich abgefertigt. Ein Lauf, der gerade rechnet, dagegen schon.
      if (wert && STAND[apAn]) try {
        const fertig = (await STAND[apAn]()).filter(l => l && !l.aktiv).map(kennung);
        if (fertig.length) erledigen(apAn, fertig);
      } catch { aendern(w => { w.an[apAn] = false; }); toast('Gerade nicht möglich', 'Der Server antwortet nicht. Bitte gleich noch einmal anhaken.', 'err'); }
    }
    felderNeu();
  }, true);
  document.addEventListener('click', e => { if (e.target.closest?.('[data-ap-zeigen]')) { e.preventDefault(); haupt().setView('autosaetze'); haupt().scrollTo(0, 0); } });

  /// „Jetzt auswerten“: dieselbe Prüfung wie am Ende, nur mit den Ergebnissen bis jetzt
  document.addEventListener('click', async e => {
    const b = e.target.closest?.('[data-ap-jetzt]');
    if (!b) return;
    const { apFeld: typ, apBeginn } = b.closest('[data-ap-feld]').dataset;
    b.disabled = true;
    try {
      const l = (await STAND[typ]()).find(x => x?.beginn === +apBeginn);
      if (!l) throw new Error('Diesen Lauf gibt es nicht mehr.');
      if (dazu(typ, `${l.listenName || ''}${l.aktiv ? ' (Zwischenstand)' : ''}`, await ZEILEN[typ](l))) { setView('autosaetze'); window.scrollTo(0, 0); }
    } catch (f) { toast('Nicht ausgewertet', f.message, 'err'); }
    b.disabled = false;
  });

  /* ───────── Ein Lauf ist zu Ende ───────── */
  /// Beginn der Läufe, die schon abgefertigt sind. Marathon und Live können zwei zugleich haben.
  const erledigt = typ => [].concat(wahl().erledigt[typ] ?? []), erledigen = (typ, neu) => aendern(w => { w.erledigt[typ] = [...new Set([...[].concat(w.erledigt[typ] ?? []), ...neu])].slice(-20); });
  /// Ein Massentest lässt sich nach dem Ende weiter verbessern: Dann zählt das neue Ende als neuer Lauf.
  const kennung = l => l.kennung ?? l.beginn;
  /// Alle Läufe dieses Reiters, auch der letzte beendete
  const STAND = {
    marathon: async () => { const s = await api.get('/api/marathon/stand?bereich=lauf'); return s.beide || [s.lauf]; },
    live: async () => { const s = await api.get('/api/live/stand'); return s.beide || [s.lauf]; },
    massentest: async () => {
      if (!kann('massentestauto')) return [];
      // Massentests, die schon vor dem Schalter fertig waren, werden nicht nachträglich geprüft.
      if (!wahl().massentestSeit) aendern(w => { w.massentestSeit = Math.floor(Date.now() / 1000); });
      const seit = wahl().massentestSeit;
      return (await api.get('/api/massentest/laeufe')).laeufe.map(l => ({ ...l, kennung: `${l.beginn}-${l.ende}`, alt: l.ende < seit }));
    },
    reihe: async () => { const s = await api.get('/api/agent/reihe/stand'); return s?.da ? [{ ...s }] : []; },
  };
  /// Alle Ergebnisse dieses Laufs: { symbol, name, diff }
  const ZEILEN = {
    marathon: async l => (await api.get('/api/marathon/alle')).zeilen.filter(x => (x.lauf ? x.lauf === l.beginn : x.ts >= l.beginn) && !x.fehler && !String(x.versuch).startsWith('ki-')).map(x => ({ symbol: x.symbol, name: x.name, diff: x.pruef - x.halten })),
    live: async l => (await api.get(`/api/live/stand?liste=${encodeURIComponent(l.liste)}&zeit=${encodeURIComponent(l.zeit || '')}&alle=1&lauf=${l.beginn}`)).arenen
      .flatMap(a => a.letzte.filter(x => x.ts >= l.beginn).map(x => ({ symbol: x.symbol.split('@')[0], name: a.aktie ? a.listenName : x.name, diff: x.meister - x.halten }))),
    massentest: async l => (await api.get(`/api/massentest/stand?beginn=${l.beginn}`)).lauf.werte.filter(x => Number.isFinite(x.ertrag) && Number.isFinite(x.halten)).map(x => ({ symbol: x.symbol, name: x.name, diff: x.ertrag - x.halten })),
    reihe: async l => l.zeilen.filter(x => !x.fehler).map(x => ({ symbol: x.symbol, name: x.name, diff: x.unterschied })),
  };

  /// Mehrere Versuche derselben Aktie zählen im Schnitt: Den besten herauszusuchen hieße, Glück mitzuzählen.
  function dazu(typ, titel, zeilen) {
    const w = wahlFuer(typ), je = new Map();
    for (const z of zeilen) if (z.symbol && Number.isFinite(z.diff)) { const x = je.get(z.symbol); if (x) { x.summe += z.diff; x.n++; } else je.set(z.symbol, { symbol: z.symbol, name: z.name || z.symbol, summe: z.diff, n: 1 }); }
    let p = [...je.values()].map(x => ({ symbol: x.symbol, name: x.name, diff: x.summe / x.n }));
    const alle = p.length;
    if (w.differenz === 'positiv') p = p.filter(x => x.diff > 0);
    if (w.differenz === 'negativ') p = p.filter(x => x.diff < 0);
    p.sort((a, b) => (w.differenz === 'negativ' ? a.diff - b.diff : b.diff - a.diff));
    const passend = p.length;
    // „beide“ mit zu vielen Aktien: vom oberen und vom unteren Ende gleich viele
    if (passend > MAX_AKTIEN) p = w.differenz === 'beide' ? [...p.slice(0, MAX_AKTIEN / 2), ...p.slice(-MAX_AKTIEN / 2)] : p.slice(0, MAX_AKTIEN);
    if (!p.length) { toast(`${NAME[typ]}: nichts zu prüfen`, alle ? `Keine der ${alle} Aktien hatte eine ${w.differenz === 'positiv' ? 'positive' : 'negative'} Differenz zum Halten.` : 'Der Lauf hat noch kein Ergebnis.', 'ok'); return false; }
    const neu = { id: Math.random().toString(36).slice(2), typ, titel, ts: Math.floor(Date.now() / 1000), takt: w.takt, jahre: w.jahre === VIER ? 1 : +w.jahre, ...(w.jahre === VIER ? { monate: 4 } : {}), differenz: w.differenz, geld: +localStorage.getItem('bh-zeitspanne-geld') || 10000, alle, passend, papiere: p, ergebnisse: [], fertig: false };
    if (!schreiben(LAEUFE, [neu, ...laeufe()].slice(0, MAX_LAEUFE))) { toast('Nicht geprüft', 'Der Speicher des Browsers ist voll.', 'err'); return false; }
    offen = neu.id;
    toast('Wird automatisch geprüft', `${NAME[typ]}: ${p.length} ${p.length === 1 ? 'Aktie' : 'Aktien'}. Das Ergebnis steht im Reiter „Auf Zeitspanne prüfen“.`, 'ok');
    zeichnen(); felderNeu(); rechnen();
    return true;
  }

  async function nachsehen() {
    if (!S?.initialized) return;   // nicht angemeldet oder noch nicht geladen
    if (laeufe().some(x => !x.fertig)) rechnen();   // nach dem Neuladen geht ein angefangener Lauf weiter
    const an = Object.keys(STAND).filter(t => wahlFuer(t).an[t]);
    if (!an.length) return;
    await allein('bh-autopruefen-ende', async () => {
      for (const typ of an) try { for (const l of await STAND[typ]()) {
        if (!l || l.aktiv || l.alt || !l.beginn || erledigt(typ).includes(kennung(l)) || !wahlFuer(typ).an[typ]) continue;
        const z = await ZEILEN[typ](l);
        erledigen(typ, [kennung(l)]);
        dazu(typ, l.listenName || l.indexName || '', z);
      } } catch { /* Neustart des Servers: beim nächsten Mal */ }
    });
  }

  /// Von den beiden Trainern nach jedem fertigen Lauf. Abgegeben wird erst, wenn nichts mehr rechnet, eine Warteschlange also als Ganzes.
  const topf = { kauf: [], tief: [] }, uhren = {};
  function sammeln(typ, papiere, diff, rechnet) {
    if (!wahl().an[typ]) return;
    topf[typ].push(...papiere.map(x => ({ symbol: x.symbol, name: x.name, diff })));
    clearInterval(uhren[typ]);
    uhren[typ] = setInterval(() => {
      if (rechnet()) return;
      clearInterval(uhren[typ]);
      const z = topf[typ].splice(0);
      if (z.length && wahl().an[typ]) dazu(typ, new Set(z.map(x => x.symbol)).size === 1 ? z[0].name : '', z);
    }, 2000);
  }

  /* ───────── Rechnen: eine Aktie nach der anderen ───────── */
  const schlaf = s => new Promise(f => setTimeout(f, s * 1000));
  /// Halbe Stunden reichen beim Kursdienst nur 55 Tage zurück. Nur Binance (Euro-Paare) hat mehr, sonst gilt der nächste Stundentakt.
  async function eine(l, p) {
    // Unter einem halben Jahr rechnet der Server nur mit genauen Tagen
    const tag = t => new Date(t).toISOString().slice(0, 10), heute = Date.now(), kurz = l.jahre < 0.5 ? { vonDatum: tag(heute - l.jahre * 365 * 86400000), bisDatum: tag(heute) } : { vonDatum: null, bisDatum: null };
    const holen = takt => api.post('/api/agent/antrainieren', { art: 'mix', symbol: p.symbol, jahre: Math.max(0.5, l.jahre), takt, ...kurz, startgeld: l.geld, ki: false, bremseSofort: false,
      amount: l.geld / 8, maxSteps: 4, verkaufAnteil: 100, raster: null });
    if (l.takt !== '90m') return holen(l.takt);
    if (!p.symbol.endsWith('-EUR')) return holen('2h');
    let r = null;
    try { r = await holen('90m'); } catch (e) { if (e.unterbrochen || e instanceof TypeError) throw e; }
    return r && !r.hinweis ? r : holen('2h');
  }
  /// Der gefundene Plan als Fonds mit einer Aktie: feste Sätze statt eines Lerners. Zusammengesetzt wird in papierWahl.
  const alsFonds = (r, v) => {
    const zahlen = (ertrag, halten, rueckschlag, handel, kaeufe, notbremsen) => ({ ertrag, haltenErtrag: halten, endwert: r.start * (1 + ertrag / 100), halten: r.start * (1 + halten / 100), rueckschlag, kaeufe: kaeufe ?? handel, verkaeufe: handel - (kaeufe ?? handel), notbremsen });
    return { art: 'einzel', takt: r.takt, von: r.von, bis: r.bis, takteLernen: r.takteLernen, taktePruefen: r.taktePruefen, start: r.start, einsatz: v.einsatz, stufen: v.stufen, verlust: v.verlust, verkaufAnteil: v.verkaufAnteil,
      papiere: [{ symbol: r.symbol, name: r.name || r.symbol, einstellung: 'Fester Handelsplan', saetze: v.saetze }],
      lern: zahlen(v.lernErtrag, r.haltenLern, v.lernRueckschlag, v.lernHandel, v.lernKaeufe, v.lernNotbremsen), pruefung: zahlen(v.pruefErtrag, r.haltenPruef, v.pruefRueckschlag, v.pruefHandel, v.pruefKaeufe, v.pruefNotbremsen) };
  };
  const neuester = () => laeufe()[0];
  /// Holt zu einer Aktie dieses Laufs den Plan als Fonds. Ältere Läufe haben ihn nicht gespeichert, dann wird er mit heutigen Kursen neu gesucht.
  const fondsVon = (l = neuester()) => async p => {
    const x = l?.ergebnisse.find(y => y.symbol === p.s && !y.fehler);
    if (!x) throw new Error('Nicht in dieser automatischen Prüfung');
    if (x.fonds) return x.fonds;
    const r = await eine(l, { symbol: p.s, name: p.n }), v = r.ergebnis?.empfohlen;
    if (!v) throw new Error('Kein Plan gefunden');
    return alsFonds(r, v);
  };
  let rechnet = false;
  async function rechnen() {
    if (rechnet || TIEF) return;
    rechnet = true;
    try {
      await allein('bh-autopruefen-rechnen', async () => {
        for (let pech = 0; ;) {
          const l = laeufe().find(x => !x.fertig);
          if (!l) break;
          const p = l.papiere[l.ergebnisse.length];
          let e = null;
          if (p) try {
            const r = await eine(l, p), v = r.ergebnis?.empfohlen;
            // Geprüft wird das letzte Drittel: Bei einem Jahr sind das genau die letzten 4 Monate.
            const m = l.monate && v?.monate?.length ? v.monate : null, schnitt = f => m.reduce((a, x) => a + f(x), 0) / m.length;
            e = v ? { ...p, takt: r.takt, taktName: r.taktName, ertrag: m ? schnitt(x => x.ertrag) : v.pruefErtrag, halten: m ? schnitt(x => x.halten) : r.haltenPruef, ...(m ? { monate: m.map(x => +(x.ertrag - x.halten).toFixed(2)) } : {}), handel: v.pruefHandel, tage: Math.round((r.bis - r.von) / 86400), fonds: alsFonds(r, v) } : { ...p, fehler: 'Kein Plan gefunden' };
          } catch (f) {
            // Neustart des Servers: dieselbe Aktie noch einmal, höchstens fünf Minuten lang
            if ((f.unterbrochen || f instanceof TypeError) && ++pech < 60) { await schlaf(5); continue; }
            e = { ...p, fehler: f.message || 'Kein Ergebnis' };
          }
          pech = 0;
          // Neu lesen: Inzwischen kann der Lauf angehalten oder gelöscht sein, oder ein neuer dazugekommen.
          const alle = laeufe(), x = alle.find(y => y.id === l.id);
          if (!x || x.fertig) continue;
          if (e) x.ergebnisse.push(e);
          if (x.ergebnisse.length >= x.papiere.length) {
            x.fertig = true;
            const g = x.ergebnisse.filter(y => !y.fehler);
            toast('Automatische Prüfung fertig', `${NAME[x.typ]}: ${g.filter(y => y.ertrag > y.halten).length} von ${g.length} besser als Halten`, 'ok');
          }
          if (!schreiben(LAEUFE, alle)) { toast('Automatische Prüfung angehalten', 'Der Speicher des Browsers ist voll.', 'err'); break; }
          zeichnen();
        }
      });
    } finally { rechnet = false; }
  }

  /* ───────── Die Ergebnisse, oben in „Auf Zeitspanne prüfen“ ───────── */
  let offen = null, filter = 'alle', versaeumt = false;
  const papier = x => ({ s: x.symbol, n: x.name || x.symbol });
  function zeichnen() {
    const ziel = document.getElementById('asAuto');
    if (!ziel) return;
    const alle = laeufe(), l = alle.find(x => x.id === offen) || alle[0];
    if (!l) { ziel.innerHTML = ''; return; }
    // Wer gerade eine Zahl eintippt oder einen Lauf wählt, soll das Feld nicht verlieren. Danach wird nachgeholt.
    if (ziel.contains(document.activeElement?.closest('select, [data-pw-zahl]'))) { versaeumt = true; return; }
    versaeumt = false;
    const gut = l.ergebnisse.filter(x => !x.fehler), d = x => x.ertrag - x.halten, mittel = f => gut.reduce((a, x) => a + f(x), 0) / Math.max(1, gut.length);
    const zeilen = l.ergebnisse.filter(x => filter === 'alle' || (!x.fehler && (filter === 'positiv' ? d(x) > 0 : d(x) < 0)))
      .sort((a, b) => (a.fehler ? 1 : 0) - (b.fehler ? 1 : 0) || (a.fehler ? 0 : filter === 'negativ' ? d(a) - d(b) : d(b) - d(a)));
    /// Dieselbe Spanne und derselbe Takt wie hier; rechneten die Aktien verschieden, gilt der häufigste Takt.
    const insFormular = papiere => {
      const wer = new Set(papiere.map(x => x.s)), x = gut.filter(y => wer.has(y.symbol)), wie = t => x.filter(y => y.takt === t).length, t = x.slice().sort((a, b) => wie(b.takt) - wie(a.takt))[0];
      window.zeitspannePruefen({ papiere: x.sort((a, b) => papiere.findIndex(p => p.s === a.symbol) - papiere.findIndex(p => p.s === b.symbol)), jahre: l.jahre, ...(l.jahre < 0.5 ? { von: Date.now() / 1000 - l.jahre * 365 * 86400, bis: Date.now() / 1000 } : {}), takt: t?.takt, taktName: t?.taktName, woher: 'aus der automatischen Prüfung' });
    };
    const fonds = kann('satzfonds') && fondsVon(l);
    const oben = zeilen.filter(x => !x.fehler).map(papier), titel = 'Automatisch geprüft';
    const zahl = { alle: l.ergebnisse.length, positiv: gut.filter(x => d(x) > 0).length, negativ: gut.filter(x => d(x) < 0).length };
    const knopf = (id, t) => `<button type="button" class="btn ghost small${filter === id ? ' gewaehlt' : ''}" data-ap-filter="${id}">${t} (${zahl[id]})</button>`;
    /// Je Zahl ein Stichpunkt mit Schluss, aus dem Schnitt der gezeigten Aktien
    const erklaert = () => {
      if (!gut.length) return '';
      const E = window.erklaerung, a = mittel(x => x.ertrag), b = mittel(x => x.halten), wo = NAME[l.typ] || 'Lauf', v = gut.filter(x => Number.isFinite(x.diff)), vorher = v.reduce((s, x) => s + x.diff, 0) / v.length, je = l.monate ? 'im Schnitt nach einem Monat ' : '';
      return E.kasten([
        v.length && E.punkt(`Differenz im ${esc(wo)}`, vorher, `So viel besser oder schlechter als Halten war die Aktie vorher im Reiter „${esc(wo)}“. Das ist die Zahl von vor dieser Prüfung.`,
          vorher <= 0 ? 'Schon dort war Halten im Schnitt besser.' : a - b > 0.5 ? 'Der Vorsprung hat sich in der Prüfung bestätigt.' : 'Der Vorsprung hat sich in der Prüfung nicht bestätigt.'),
        E.ertrag('Prüfung', a, `So viel Gewinn oder Verlust brachte ein neu gesuchter Handelsplan, und zwar in ${l.monate ? 'Monaten' : 'einer Zeit'}, die er beim Suchen nicht kannte.`, je),
        E.halten(b, je), E.differenz('Differenz', a, b), E.besser(gut.filter(x => d(x) > 0).length, gut.length), E.handel(),
      ], E.fazit(a, b)) + `<small class="hint">Alle Zahlen im Schnitt über ${gut.length === 1 ? 'diese Aktie' : `${gut.length} Aktien`}${l.monate ? ' und je Monat' : ''}.</small>`;
    };
    const name = x => `${NAME[x.typ] || ''}${x.titel ? `, ${x.titel}` : ''} · ${dt(x.ts)}`;
    ziel.innerHTML = `<div class="panel"><div class="panel-head"><h2>Automatisch geprüft</h2><span class="muted">${l.fertig ? `${l.ergebnisse.length} von ${l.papiere.length} geprüft` : `rechnet ${esc(l.papiere[l.ergebnisse.length]?.name || '')} · ${l.ergebnisse.length} von ${l.papiere.length} fertig`}</span></div>
      ${alle.length > 1 ? `<p style="margin-top:0"><select data-ap-lauf aria-label="Welcher Lauf">${alle.map(x => `<option value="${esc(x.id)}"${x === l ? ' selected' : ''}>${esc(name(x))}</option>`).join('')}</select></p>` : `<p class="muted" style="margin-top:0">${esc(name(l))}</p>`}
      ${l.passend > l.papiere.length ? `<p class="muted">Von ${l.passend} passenden Aktien werden ${l.papiere.length} geprüft, die mit der größten Differenz.</p>` : ''}
      ${gut.length ? `<p>Im Schnitt${l.monate ? ' je Monat' : ''} <b class="${klasse(mittel(x => x.ertrag))}">${proz(mittel(x => x.ertrag))}</b>, nur halten ${proz(mittel(x => x.halten))}. Differenz <b class="${klasse(mittel(d))}">${proz(mittel(d))}</b>, besser als Halten: ${zahl.positiv} von ${gut.length}.</p>` : ''}
      ${window.tendenz.zeile('auto', gut.map(x => window.tendenz.jahre(x.symbol, l.monate ? l.monate / 12 : l.jahre, l.ts)))}
      ${erklaert()}
      <div class="btns" style="margin-bottom:8px">${knopf('alle', 'Alle')}${knopf('positiv', 'Differenz positiv')}${knopf('negativ', 'Differenz negativ')}${window.papierWahl.oberste('auto', titel, oben, fonds, insFormular)}</div>
      ${oben.length ? window.papierWahl.leiste('auto', titel, fonds) : ''}
      <div class="table-wrap"><table class="tbl"><tr><th>Wertpapier</th><th class="r">Differenz im ${esc(NAME[l.typ] || 'Lauf')}</th><th class="r">Prüfung</th><th class="r">Nur halten</th><th class="r">Differenz</th><th class="r">Handel</th><th></th></tr>
        ${zeilen.map(x => `<tr><td>${x.fehler ? '' : window.papierWahl.kasten('auto', papier(x))}${kursLink(x.symbol, x.name)}<br><span class="muted">${esc(x.symbol)}${x.taktName ? ` · ${esc(x.taktName)}, ${nf(0).format(x.tage)} Tage` : ''}</span></td><td class="r ${klasse(x.diff)}">${proz(x.diff)}</td>
          ${x.fehler ? `<td colspan="5" class="muted" style="white-space:normal">${esc(x.fehler)}</td>` : `<td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r ${klasse(d(x))}"${x.monate ? ` title="Differenz je Monat, neuester zuerst: ${esc(x.monate.map(proz).join(', '))}"` : ''}><b>${proz(d(x))}</b>${x.monate ? `<br><span class="muted">besser in ${x.monate.filter(y => y > 0).length} von ${x.monate.length}</span>` : ''}</td>
          <td class="r">${x.handel ? nf(0).format(x.handel) : 'keiner'}</td><td class="r"><button type="button" class="btn ghost small" data-ap-einzel="${esc(x.symbol)}">Ins Formular</button></td>`}</tr>`).join('')}</table></div>
      <div class="btns links" style="margin-top:10px">${l.fertig ? '' : '<button type="button" class="btn small" data-ap-halt>Anhalten</button>'}<button type="button" class="btn ghost small" data-ap-weg>Diesen Lauf löschen</button></div>
      <small class="hint">${l.monate ? 'Alle Zahlen sind der Durchschnitt der letzten 4 Monate: jeder Monat einzeln, zusammengezählt und durch 4 geteilt. Gesucht wird der Plan in den 8 Monaten davor.' : 'Gezählt wird nur das letzte Drittel der Zeitspanne.'}
        Aus dem Lauf davor kommt nur die Auswahl der Aktien. Hatte er mehrere Versuche je Aktie, steht hier ihr Schnitt.</small></div>`;
    const alles = (s, f) => ziel.querySelectorAll(s).forEach(f);
    alles('[data-ap-filter]', b => { b.onclick = () => { filter = b.dataset.apFilter; zeichnen(); }; });
    alles('[data-ap-lauf]', b => { b.onchange = () => { offen = b.value; window.papierWahl.leeren('auto'); b.blur(); zeichnen(); }; });
    alles('[data-ap-einzel]', b => { b.onclick = () => insFormular([{ s: b.dataset.apEinzel }]); });
    alles('[data-ap-halt]', b => { b.onclick = () => { schreiben(LAEUFE, laeufe().map(x => (x.id === l.id ? { ...x, fertig: true } : x))); zeichnen(); }; });
    alles('[data-ap-weg]', b => { b.onclick = () => { schreiben(LAEUFE, laeufe().filter(x => x.id !== l.id)); zeichnen(); felderNeu(); }; });
  }

  // Erst nach dem Klick neu zeichnen, sonst verschwände der Knopf unter dem Mauszeiger.
  document.addEventListener('focusout', e => { if (versaeumt && e.target.closest?.('#asAuto')) setTimeout(zeichnen, 400); });
  // Haken und Ergebnisse gelten für alle offenen Tabs und für den Rahmen des Tiefentrainings.
  window.addEventListener('storage', e => { if (e.key === WAHL || e.key === LAEUFE) { if (!document.activeElement?.closest('[data-ap-feld] select')) felderNeu(); if (e.key === LAEUFE) zeichnen(); } });
  if (!TIEF) {
    setInterval(nachsehen, 10000);
    setTimeout(nachsehen, 4000);
  }
  return { feld, sammeln: (...a) => (TIEF ? window.parent.autoPruefen?.sammeln(...a) : sammeln(...a)), zeichnen, neuester, fondsVon };
})();
