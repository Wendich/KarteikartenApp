'use strict';
/* Börsenspiel – der Assistent: ein Chat, der das Spiel erklärt, Aufträge zusammenstellt und Ergebnisse zusammenfasst (Können „assistent“).

   Das Sprachmodell (Services/Boerse/BoersenAssistent.cs) liefert nur Text und eine Liste von Schritten aus einem festen Formular. Was ein Schritt
   tut, steht allein hier in SCHRITTE: Es gibt keinen, der Code ausführt, Einstellungen ändert, etwas löscht oder Geld bewegt. Alles, was rechnet
   oder abbricht, startet erst nach einem Klick. Lesen, Reiter öffnen und Vorlieben merken geht sofort.

   Alles gehört zum Konto: Gespräch, Vorlieben und Einstellungen liegen auf dem Server (Services/Boerse/BoersenAssistentKonto.cs), der laufende
   Auftrag im Browser unter dem Kennzeichen des Kontos. Solange das Konto nicht geladen ist, zeigt der Assistent nichts.

   Ein Auftrag läuft Schritt für Schritt in diesem Browser und liegt in localStorage: Nach dem Neuladen geht er weiter, auch in einem anderen Tab.
   Der Marathon selbst rechnet auf dem Server und braucht die Seite nicht. Die Zahlen kommen immer aus den Antworten des Servers, nie vom Modell. */
(() => {
  if (TIEF) return;
  let CHAT = '', PLAN = '', konto = null, ladeFehler = '';
  const ALLE_VERSUCHE = 3, ZEILEN = 14;
  const lesen = (k, sonst) => { try { return JSON.parse(localStorage.getItem(k)) ?? sonst; } catch { return sonst; } };
  const schreiben = (k, v) => { try { localStorage.setItem(k, JSON.stringify(v)); } catch { toast('Nicht gespeichert', 'Der Browser hat keinen Platz mehr.', 'err'); } };
  const schlaf = s => new Promise(f => setTimeout(f, s * 1000));
  const allein = (n, f) => (navigator.locks ? navigator.locks.request(n, { ifAvailable: true }, s => (s ? f() : null)) : f());
  const p1 = x => (Number.isFinite(x) ? Math.round(x * 10) / 10 : null);
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x)} %`;
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');
  const TAKT = { wechsel: '12 Stunden und 1 Tag im Wechsel', '15m': '15 Minuten', '60m': '1 Stunde', '12h': '12 Stunden', '1d': '1 Tag', '1wk': '1 Woche' };
  const taktText = t => TAKT[t] || t.replace(/^(\d+)h$/, (_, n) => `${n} Stunde${n === '1' ? '' : 'n'}`).replace(/^(\d+)d$/, '$1 Tage');
  const namen = s => (s.aktien || []).map(a => a.name).join(', ');

  let chat = [], offen = false, anpassen = false, laedt = false, sicherUhr = 0, denkt = 0, rechnetHier = false;
  const plan = () => (PLAN ? lesen(PLAN, null) : null);
  const VORLIEBEN = ['merken', 'vergessen'];
  function chatSichern() {
    chat = chat.slice(-60);
    while (chat.length > 1 && JSON.stringify(chat).length > 400000) chat.shift();
    schreiben(CHAT, chat);
    clearTimeout(sicherUhr);
    sicherUhr = setTimeout(async () => { sicherUhr = 0; try { await api.post('/api/assistent/konto', { chat }); } catch { /* bleibt im Browser, der nächste Satz versucht es wieder */ } }, 1200);
  }
  async function kontoLaden() {
    if (laedt) return;
    laedt = true;
    try {
      const k = await api.get('/api/assistent/konto');
      if (!konto) {
        CHAT = `bh-assistent-chat-${k.konto}`; PLAN = `bh-assistent-auftrag-${k.konto}`;
        // Bis zum 27.12.2026 stand beides ohne Konto im Browser. Es gehört dem ersten Konto, das hier wieder öffnet.
        for (const [alt, neu] of [['bh-assistent-chat', CHAT], ['bh-assistent-auftrag', PLAN], ['bh-assistent-auftrag-letzter', PLAN + '-letzter']]) {
          const w = localStorage.getItem(alt);
          if (w === null) continue;
          if (localStorage.getItem(neu) === null) schreiben(neu, JSON.parse(w));
          localStorage.removeItem(alt);
        }
      }
      const hier = lesen(CHAT, []), neueste = l => l?.at(-1)?.ts || 0;
      konto = k; ladeFehler = '';
      if (!sicherUhr) chat = !k.chat || (k.chat.length && neueste(hier) > neueste(k.chat)) ? hier : k.chat;
    } catch (e) { ladeFehler = e.message || 'Nicht erreichbar'; }
    finally { laedt = false; zeichnen(); }
  }
  const kontoAendern = async d => { konto = { ...konto, ...await api.post('/api/assistent/konto', d), chat: null }; };
  const sagen = n => { chat.push({ ts: Date.now(), ...n }); chatSichern(); zeichnen(); };

  /* ───────── Zeiträume ───────── */
  const tag = d => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`;
  const vor = (d, n) => { const x = new Date(d); x.setDate(x.getDate() - n); return x; };
  function zeitraum(s) {
    const h = new Date();
    if (s.letzter_monat) return { von: new Date(h.getFullYear(), h.getMonth() - 1, 1), bis: new Date(h.getFullYear(), h.getMonth(), 0) };
    return { von: vor(h, Math.min(3650, Math.max(22, s.tage))), bis: h };
  }
  const datum = d => d.toLocaleDateString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric' });
  const spanne = z => `${datum(z.von)} bis ${datum(z.bis)}`;

  /* ───────── Aktien prüfen: Das Modell kann ein Kürzel falsch im Kopf haben ───────── */
  const gesehen = new Map();
  async function aktieSuchen(a) {
    const suchen = async q => (gesehen.has(q) ? gesehen.get(q) : (gesehen.set(q, await api.get('/api/search?q=' + encodeURIComponent(q))), gesehen.get(q)));
    const gleich = (l, s) => l.find(x => x.symbol.toUpperCase() === s.toUpperCase());
    let t = gleich(await suchen(a.symbol), a.symbol);
    if (!t) { const l = await suchen(a.name); t = l.find(x => x.symbol.endsWith('.DE')) || l[0]; }
    return t ? { symbol: t.symbol, name: t.name || a.name } : null;
  }
  async function pruefeAktien(schritte) {
    const fehlt = new Set();
    let davor = [];
    for (const s of schritte) if (Array.isArray(s.aktien)) {
      if (s.typ === 'massentest' && s.index) {
        const alle = (await api.get('/api/agent/reihe/indizes')).indizes, glatt = x => x.toLowerCase().replace(/[^a-z0-9äöüß]/g, ''), q = glatt(s.index);
        const i = alle.find(x => glatt(x.name) === q || x.id === s.index) || alle.filter(x => q.length > 2 && glatt(x.name).includes(q)).sort((a, b) => a.name.length - b.name.length)[0];
        if (i) Object.assign(s, { liste: i.id, index: i.name, anzahl: i.anzahl, aktien: [] }); else { fehlt.add(`Index „${s.index}“`); s.index = ''; if (!s.aktien.length) s.weg = true; }
        if (i || s.weg) continue;
      }
      if (!s.aktien.length) s.aktien = davor;
      else {
        const gut = [];
        for (const a of s.aktien) {
          let t;
          try { t = await aktieSuchen(a); } catch { t = a; }   // Kursdienst weg: Die Rechnung selbst meldet dann, wenn etwas nicht stimmt
          if (!t) fehlt.add(a.name); else if (!gut.some(x => x.symbol === t.symbol)) gut.push(t);
        }
        s.aktien = gut;
      }
      davor = s.aktien;
    }
    return { schritte: schritte.filter(s => !s.weg && (!Array.isArray(s.aktien) || s.aktien.length || s.liste)), fehlt: [...fehlt] };
  }

  /* ───────── Die Schritte ─────────
     text: eine Zeile für die Liste. rechnungen: wie viele Läufe das sind. tun(s, h): führt aus und gibt { text, zeilen?, notiz? } zurück.
     h.stand(text) zeigt den Fortschritt, h.merken() sichert den Auftrag, h.aus() sagt, ob abgebrochen wurde. */
  const aktiveVon = async was => window.laufVerlauf.laufende(await api.get(`/api/${was}/stand`));
  /// Je Aktie, Training und Takt genau ein Ergebnis, und zwar das erste: Das beste zu nehmen hieße, Glück mitzuzählen.
  const ersteVersuche = b => [...new Map(b.map(x => [x.erste, ...x.weitere].find(y => y.versuch === 'normal')).filter(x => x && !x.fehler)
    .sort((x, y) => y.ts - x.ts).map(x => [`${x.symbol}|${x.tief}|${x.taktName}`, x])).values()]
    .map(x => ({ symbol: x.symbol, aktie: x.name, info: `${x.tief ? 'Tief' : 'Kauf'}, ${x.taktName}`, ertrag: x.pruef, halten: x.halten, handel: x.handel }));
  /// So wie die Seite unter „Abstand zum Halten ↓“ ordnet: der beste Versuch. Jede Aktie steht nur einmal da, mit ihrem besten Ergebnis.
  const KI_BREMSE = { aus: '', klein: 'kauft kleiner bei Unruhe', kein: 'kauft nicht bei Unruhe', raus: 'verkauft bei Unruhe' };
  const mitKi = v => { const [, w, b] = v.split('-'); return `mit KI (${[w === '1' ? 'als Wissen' : '', KI_BREMSE[b]].filter(Boolean).join(', ') || 'ohne Bremse'})`; };
  function rangliste(versuche) {
    const je = new Map();
    for (const x of versuche) if (!x.fehler && !(je.get(x.symbol)?.abstand >= x.pruef - x.halten)) je.set(x.symbol, { x, abstand: x.pruef - x.halten });
    return [...je.values()].sort((a, b) => b.abstand - a.abstand).map(({ x }) => ({
      symbol: x.symbol, aktie: x.name, info: `${x.tief ? 'Tief' : 'Kauf'}, ${x.taktName}${x.versuch.startsWith('ki-') ? `, ${mitKi(x.versuch)}` : ''}`, ertrag: x.pruef, halten: x.halten, handel: x.handel,
      f: { weg: '/api/marathon/alsfonds', d: { ts: x.ts, symbol: x.symbol, tief: +x.tief, versuch: x.versuch, weite: x.weite, seed: x.seed } } }));
  }
  /// Alle Versuche des letzten Marathons. Der Stand der Seite enthält nur 100 Zeilen, das reicht für eine Rangliste nicht.
  async function letzterMarathon() {
    const l = (await api.get('/api/marathon/stand?bereich=lauf')).lauf;
    if (!l) return null;
    const alle = (await api.get('/api/marathon/alle')).zeilen, seine = alle.filter(x => (x.lauf ? x.lauf === l.beginn : x.ts >= l.beginn));
    return { l, versuche: seine };
  }
  /// Kauf- und Tiefentraining, je Takt drei Versuche; „wechsel“ sind zwei Takte
  const marathonZahl = s => s.aktien.length * 2 * ALLE_VERSUCHE * (s.takt === 'wechsel' ? 2 : 1);
  const GRUNDSTOCK = l => (l?.grundstock > 0 ? `Im Marathon werden ${nf(0).format(l.grundstock)} % des Geldes gleich am Anfang gekauft und gehalten (Grundstock), nur der Rest wird gehandelt.` : '');
  const WAS = { marathon: 'Marathon', live: 'Live', massentest: 'Massentest', kaufsuche: 'Kaufsätze Bruteforce' };
  /// Alle geprüften Aktien eines Massentests, die größte Differenz zuerst. Ein Ergebnis je Aktie, darum ist es zugleich die Rangliste.
  const massenZeilen = l => l.werte.filter(w => Number.isFinite(w.ertrag) && Number.isFinite(w.halten)).sort((a, b) => (b.ertrag - b.halten) - (a.ertrag - a.halten)).map(w => ({
    symbol: w.symbol, aktie: w.name, info: `${w.tief ? 'Tief' : 'Kauf'}, ${l.taktName}`, ertrag: w.ertrag, halten: w.halten, handel: w.handel,
    ...(Number.isFinite(w.fair) ? { fair: w.fair } : {}), f: { weg: '/api/massentest/alsfonds', d: { beginn: l.beginn, symbol: w.symbol } } }));
  const massenNotiz = l => `Massentest „${l.titel}“, ${l.teile > 1 ? `${l.teile} Zeiträume zu je ${l.tage} Tagen, Durchschnitt` : `${l.tage} Tage`}. Stand: ${l.aktiv ? `läuft noch, ${nf(0).format(l.prozent)} %` : l.fertig ? 'fertig' : 'angehalten'}.`;
  const massenTeile = s => { const grenze = s.takt.endsWith('h') ? 182 : 1095; return Math.max(1, Math.min(6, Math.floor(grenze / s.tage))); };
  const massenPasst = s => (s.takt.endsWith('h') && s.tage > 182 ? { ...s, takt: '1d' } : s);
  const ZEITRAUM = { '1d': 'heute', '5d': '5 Tage', '1mo': '1 Monat', '6mo': '6 Monate', ytd: 'seit Jahresbeginn', '1y': '1 Jahr', '5y': '5 Jahre', max: 'gesamte Zeit' };
  const gewinn = x => (Number.isFinite(x) ? proz(x) : 'unbekannt');
  /// Kurs und Verlauf als ein Satz. Alles ist hier ausgerechnet, das Modell gibt es nur wieder.
  async function kursSatz(a, zeit) {
    const q = await api.get('/api/quote?s=' + encodeURIComponent(a.symbol)), teile = [`${q.name || a.name}: ${money(q.price, q.currency)}${q.open ? '' : ' (Börse zu, letzter Kurs)'}`, `gegen gestern ${gewinn(q.changePct)}`];
    if (zeit !== '1d') {
      const p = (await api.get(`/api/chart?s=${encodeURIComponent(a.symbol)}&range=${zeit}`)).points.map(x => x[1]).filter(x => x > 0);
      if (p.length > 1) {
        let hoch = p[0], fall = 0;
        for (const x of p) { hoch = Math.max(hoch, x); fall = Math.max(fall, (1 - x / hoch) * 100); }
        teile.push(`${ZEITRAUM[zeit]} ${gewinn((p.at(-1) / p[0] - 1) * 100)}`, `dabei höchster ${money(Math.max(...p), q.currency)}, tiefster ${money(Math.min(...p), q.currency)}, größter Rückschlag ${nf(1, 1).format(fall)} %`);
      }
    }
    if (q.w52h && q.w52l) teile.push(`52 Wochen zwischen ${money(q.w52l, q.currency)} und ${money(q.w52h, q.currency)}`);
    return teile.join(', ');
  }
  const jeAktie = async (s, h, f) => {
    const texte = [];
    for (const [i, a] of s.aktien.entries()) { if (h.aus()) return {}; h.stand(`${i + 1} von ${s.aktien.length}: ${a.name}`); try { texte.push(await f(a)); } catch (e) { texte.push(`${a.name}: nicht zu bekommen (${e.message})`); } }
    return { text: 'geholt', texte };
  };
  const SCHRITTE = {
    massentest: {
      text: s0 => { const s = massenPasst(s0); return `Massentest mit ${s.liste ? `„${s.index}“ (${s.anzahl} Werte)` : `${s.aktien.length} ${s.aktien.length === 1 ? 'Aktie' : 'Aktien'}`}, Takt ${taktText(s.takt)}, geprüft auf ${massenTeile(s) > 1 ? `${massenTeile(s)} × ` : ''}${s.tage} Tagen, ${s.durchlaeufe} ${s.durchlaeufe === 1 ? 'Durchlauf' : 'Durchläufe'}${s.stunden ? `, höchstens ${s.stunden} Stunden` : ''}`; },
      rechnungen: () => 'rechnet auf dem Server, auch ohne offenen Browser',
      async tun(s0, h) {
        const s = Object.assign(s0, massenPasst(s0));
        while (!s.lauf) {
          const st = await api.get('/api/massentest/stand');
          if (h.aus()) return {};
          if (!st.laeuft && !st.fremd) {
            const r = await api.post('/api/massentest/starten', { ...(s.liste ? { liste: s.liste } : { werte: s.aktien.map(a => [a.symbol, a.name]) }), takt: s.takt, tage: s.tage, teile: massenTeile(s), geduld: 3, vier: true, runden: s.durchlaeufe, instanzen: 40, stunden: s.stunden, ki: true });
            s.lauf = r.beginn; h.merken();
          } else { h.stand(st.fremd ? 'wartet: Ein anderer Spieler rechnet gerade' : 'wartet: Es läuft schon ein Massentest'); await schlaf(30); }
        }
        for (;;) {
          let l;
          try { l = (await api.get(`/api/massentest/stand?beginn=${s.lauf}`)).lauf; } catch { if (h.aus()) return {}; await schlaf(10); continue; }
          if (l?.beginn !== s.lauf) throw new Error('Diesen Massentest gibt es auf dem Server nicht mehr.');
          if (h.aus()) return {};
          if (!l.aktiv) { const z = massenZeilen(l); return { text: `${l.fertig ? 'fertig' : 'angehalten'}, ${z.length} von ${l.werte.length} Aktien geprüft`, zeilen: z, notiz: massenNotiz(l) }; }
          h.stand(`${nf(0).format(l.prozent)} %, ${l.werte.filter(w => Number.isFinite(w.ertrag)).length} von ${l.werte.length} Aktien geprüft`);
          await schlaf(10);
        }
      },
    },
    kurs: {
      sofort: true,
      text: s => `Kurse ansehen, ${ZEITRAUM[s.zeitraum]}`,
      tun: (s, h) => jeAktie(s, h, a => kursSatz(a, s.zeitraum)),
    },
    analyse: {
      sofort: true,
      text: s => `${s.aktien.length === 1 ? s.aktien[0].name : `${s.aktien.length} Aktien`} auswerten, Takt ${taktText(s.takt)}`,
      async tun(s, h) {
        const [marathon, massen] = await Promise.all([api.get('/api/marathon/alle').then(x => x.zeilen, () => []), api.get('/api/massentest/stand').then(x => x.lauf, () => null)]);
        return jeAktie(s, h, async a => {
          const satz = [await kursSatz(a, '1y')];
          try {
            const r = await api.post('/api/agent/kursanalyse', { symbol: a.symbol, jahre: 2, takt: s.takt, einsatz: 10000 }), x = r.analyse, tag_ = t => new Date(t * 1000).toLocaleDateString('de-DE');
            satz.push(x.schwankungJahr ? `Ausgemessen von ${tag_(r.von)} bis ${tag_(r.bis)}: Schwankung ${nf(0).format(x.schwankungJahr)} % im Jahr, Ertrag ${gewinn(x.jahresertrag)} im Jahr, ${nf(0).format(x.aufwaertsAnteil)} % der Takte aufwärts. Nach einem Kauf fiel der Kurs in jedem zehnten Fall um mehr als ${nf(1, 1).format(x.dip90)} %, schlimmstenfalls um ${nf(1, 1).format(x.dipMax)} %` : 'Zu wenige Kurse zum Ausmessen');
          } catch (e) { satz.push(`Ausmessen ging nicht: ${e.message}`); }
          const v = ersteVersuche(marathon.filter(x => x.symbol === a.symbol).map(x => ({ erste: x, weitere: [] }))), mittel = f => v.reduce((t, x) => t + f(x), 0) / v.length;
          if (v.length) satz.push(`Marathon, Schnitt aus ${v.length} ersten Versuchen: ${proz(mittel(x => x.ertrag))}, nur halten ${proz(mittel(x => x.halten))}`);
          const m = massen && massenZeilen(massen).find(x => x.symbol === a.symbol);
          if (m) satz.push(`Letzter Massentest: ${proz(m.ertrag)}, nur halten ${proz(m.halten)}${m.fair !== undefined ? `, gegen gleich viel gehalten ${proz(m.fair)}` : ''}`);
          return satz.join('. ') + '.';
        });
      },
    },
    merken: { sofort: true, text: s => `Gemerkt: ${s.text}`, async tun(s) { await kontoAendern({ merken: s.text }); return { text: 'gilt ab jetzt für dein Konto' }; } },
    vergessen: { sofort: true, text: s => (s.nummer ? `Vorliebe ${s.nummer} löschen` : 'Alle Vorlieben löschen'), async tun(s) { await kontoAendern({ vergessen: s.nummer }); return { text: 'gelöscht' }; } },
    kitraining: {
      text: s => `Live KI Training starten: ${s.art === 'krypto' ? 'Krypto' : 'Aktien'}`,
      rechnungen: () => 'Danach antwortet dieser Chat nicht mehr, bis du es im Reiter „Live KI Training“ pausierst',
      async tun(s) { await api.post('/api/ki/starten', { art: s.art }); return { text: 'gestartet. Pausieren kannst du es im Reiter „Live KI Training“' }; },
    },
    pausieren: {
      text: s => `${WAS[s.was]} anhalten`,
      async tun(s) {
        if (s.was === 'kaufsuche') { const k = await api.get('/api/kaufsuche'); if (!k.bereit) throw new Error(k.hinweis); if (k.pausiert) return { text: 'war schon angehalten' }; await api.post('/api/kaufsuche/pause', { an: true }); return { text: 'angehalten, gefundene Sätze bleiben' }; }
        if (s.was === 'massentest') { const an = (await api.get('/api/massentest/stand')).laeuft; if (an) await api.post('/api/massentest/anhalten', {}); return { text: an ? 'angehalten' : 'es lief keiner' }; }
        const an = (await aktiveVon(s.was)).filter(l => !l.pausiert);
        for (const l of an) await api.post(`/api/${s.was}/pausieren`, { lauf: l.beginn });
        return { text: an.length ? 'angehalten' : 'es lief nichts' };
      },
    },
    fortsetzen: {
      text: s => `${WAS[s.was]} fortsetzen`,
      async tun(s) {
        if (s.was === 'kaufsuche') { const k = await api.get('/api/kaufsuche'); if (!k.bereit) throw new Error(k.hinweis); if (!k.pausiert && !k.beendet) return { text: 'läuft schon' }; await api.post('/api/kaufsuche/pause', { an: false }); return { text: 'sucht weiter' }; }
        if (s.was === 'massentest') { const l = (await api.get('/api/massentest/stand')).lauf; if (!l) throw new Error('Es gibt keinen Massentest.'); if (l.aktiv) return { text: 'läuft schon' }; await api.post('/api/massentest/weiter', { beginn: l.beginn }); return { text: 'läuft weiter' }; }
        const an = (await aktiveVon(s.was)).filter(l => l.pausiert);
        for (const l of an) await api.post(`/api/${s.was}/fortsetzen`, { lauf: l.beginn });
        return { text: an.length ? 'läuft weiter' : 'es war nichts angehalten' };
      },
    },
    marathon: {
      text: s => `Marathon mit ${s.aktien.length} ${s.aktien.length === 1 ? 'Aktie' : 'Aktien'}, Takt ${taktText(s.takt)}, ${s.stunden > 0 ? `${s.stunden} Stunden lang` : 'bis jede einmal fertig ist'}`,
      rechnungen: s => (s.stunden > 0 ? `mindestens ${nf(0).format(marathonZahl(s))} Rechnungen, danach geht es bis zum Zeitende von vorn los` : `${nf(0).format(marathonZahl(s))} Rechnungen`),
      async tun(s, h) {
        if (!s.lauf) {
          for (;;) {
            const st = await api.get('/api/marathon/stand'), an = window.laufVerlauf.laufende(st);
            if (h.aus()) return {};
            if (!st.fremd && (an.length === 0 || (an.length === 1 && kann('zweiterlauf')))) {
              const da = (await api.get('/api/indizes/eigene')).eigene.find(i => i.name === 'Assistent');
              // Dieselbe Liste wird wiederverwendet; ein laufender Marathon behält seine alten Aktien (BoersenIndizes.IndexSpeichern).
              const { id } = await api.post('/api/indizes/speichern', { ...(da ? { id: da.id } : {}), name: 'Assistent', werte: s.aktien.map(a => [a.symbol, a.name]) });
              await api.post('/api/marathon/starten', { stunden: s.stunden || 24, liste: id, kauf: 8, tief: 12, grundstock: 50, takt: s.takt, jahre: s.jahre > 0 ? Math.max(0.5, s.jahre) : 0, laenge: 'kurz', quote: 5, duelle: 0, kiMix: 0, ...(an.length ? { dazu: 1 } : {}) });
              s.lauf = Math.max(...window.laufVerlauf.laufende(await api.get('/api/marathon/stand')).map(l => l.beginn));
              s.seit = Date.now();
              h.merken();
              break;
            }
            h.stand(st.fremd ? 'wartet: Ein anderer Spieler rechnet gerade' : 'wartet: Es laufen schon Marathons');
            await schlaf(30);
          }
        }
        const soll = marathonZahl(s);
        let st, letzte = -1, still = Date.now(), notiz = '';
        for (;;) {
          try { st = await api.get(`/api/marathon/stand?bereich=lauf&lauf=${s.lauf}`); } catch (e) { if (h.aus()) return {}; await schlaf(10); continue; }
          if (st.lauf?.beginn !== s.lauf) throw new Error('Diesen Marathon gibt es auf dem Server nicht mehr.');
          let fertig = 0;
          for (const a of s.aktien) for (const tief of [false, true]) for (const { takt } of st.lauf.arten)
            fertig += Math.max(0, ...st.zeilen.filter(({ erste: x }) => x.symbol === a.symbol && x.tief === tief && x.taktName === takt)
              .map(b => (b.erste.fehler ? ALLE_VERSUCHE : Math.min(ALLE_VERSUCHE, 1 + b.weitere.length))));
          if (fertig !== letzte || st.lauf.pausiert) { letzte = fertig; still = Date.now(); }
          h.stand(st.lauf.pausiert ? 'pausiert, im Reiter „Marathon“ geht es weiter' : `${nf(0).format(fertig)} von ${nf(0).format(soll)} Rechnungen fertig`);
          if (!st.lauf.aktiv) break;
          if (h.aus() || (!s.stunden && fertig >= soll)) { await api.post('/api/marathon/stoppen', { lauf: s.lauf }); if (h.aus()) return {}; break; }
          if (!s.stunden && Date.now() - still > 45 * 60000) { notiz = 'Seit 45 Minuten kam kein neues Ergebnis, deshalb habe ich den Marathon beendet.'; await api.post('/api/marathon/stoppen', { lauf: s.lauf }); break; }
          await schlaf(10);
        }
        const zeilen = ersteVersuche(st.zeilen), ohne = s.aktien.filter(a => !zeilen.some(z => z.symbol === a.symbol)).map(a => a.name);
        return { text: `fertig, ${zeilen.length} Ergebnisse`, zeilen, rang: rangliste(st.zeilen.flatMap(b => [b.erste, ...b.weitere])), notiz: [notiz, GRUNDSTOCK(st.lauf), ohne.length ? `Ohne Ergebnis: ${ohne.join(', ')}.` : ''].filter(Boolean).join(' ') };
      },
    },
    pruefen: {
      text: s => `Auf Zeitspanne prüfen, ${s.letzter_monat ? 'letzter Kalendermonat' : `letzte ${nf(0).format(Math.max(22, s.tage))} Tage`} (${spanne(zeitraum(s))}), Takt ${s.takte.map(taktText).join(' und ')}`,
      rechnungen: s => `${nf(0).format(s.aktien.length * s.takte.length)} Plansuchen`,
      async tun(s, h) {
        s.zeilen ??= [];
        const z = zeitraum(s), geld = +localStorage.getItem('bh-zeitspanne-geld') || 10000, voll = {};
        for (const takt of s.takte) for (const a of s.aktien) {
          if (s.zeilen.some(x => x.symbol === a.symbol && x.takt === takt)) continue;
          if (h.aus()) return {};
          h.stand(`${s.zeilen.length + 1} von ${s.takte.length * s.aktien.length}: ${a.name}, ${taktText(takt)}`);
          const holen = von => api.post('/api/agent/antrainieren', { art: 'mix', symbol: a.symbol, jahre: 1, takt, vonDatum: tag(von), bisDatum: tag(z.bis), startgeld: geld, ki: false, bremseSofort: false, amount: geld / 8, maxSteps: 4, verkaufAnteil: 100, raster: null });
          let zeile = { symbol: a.symbol, aktie: a.name, takt, info: taktText(takt), fehler: 'Kein Ergebnis' };
          // In kurzen Zeiträumen hat eine Aktie oft weniger als die nötigen 60 Kerzen. Dann früher anfangen und das dazusagen.
          const tage = Math.round((z.bis - z.von) / 86400000);
          for (let laenge = tage, pech = 0; ;) {
            try {
              const r = await holen(vor(z.bis, laenge)), v = r.ergebnis?.empfohlen;
              (voll[takt] ??= []).push({ ...a, r, geld });
              zeile = v ? { ...zeile, fehler: undefined, ertrag: v.pruefErtrag, halten: r.haltenPruef, handel: v.pruefHandel, ...(laenge > tage || r.hinweis ? { hinweis: [laenge > tage ? `auf ${laenge} Tage verlängert, sonst zu wenige Kurse` : '', r.hinweis].filter(Boolean).join(' ') } : {}) } : { ...zeile, fehler: 'Kein Plan gefunden' };
              break;
            } catch (e) {
              if ((e.unterbrochen || e instanceof TypeError) && ++pech < 30 && !h.aus()) { await schlaf(5); continue; }
              const mehr = [45, 60, 90, 180].find(x => x > laenge);
              if (/zu wenig/i.test(e.message) && mehr && tage < 180) { laenge = mehr; continue; }
              zeile.fehler = e.message;
              break;
            }
          }
          s.zeilen.push(zeile);
          h.merken();
          // Auch in den Verlauf von „Auf Zeitspanne prüfen“, dort lässt sich jedes Ergebnis ausführlich ansehen
          if (voll[takt]?.length === s.aktien.length) await window.laufVerlauf.speichern({
            id: `pruef-${Date.now()}`, typ: 'pruef', ts: Math.floor(Date.now() / 1000), fertig: true, takt: taktText(takt), zeit: spanne(z),
            titel: s.aktien.length <= 2 ? namen(s) : `${s.aktien[0].name} und ${s.aktien.length - 1} weitere`,
            einst: { papiere: s.aktien, jahre: 1, takt, fondsTakt: null, vonDatum: tag(z.von), bisDatum: tag(z.bis), geld, raster: '', ki: false, sofort: false, live: null },
          }, s.zeilen.filter(x => x.takt === takt && !x.fehler).map(x => ({ symbol: x.symbol, name: x.aktie, ertrag: x.ertrag, halten: x.halten, handel: x.handel })), { ergebnisse: voll[takt], mitMeister: false });
        }
        return { text: `fertig, ${s.zeilen.filter(x => !x.fehler).length} von ${s.zeilen.length} mit Ergebnis`, zeilen: s.zeilen };
      },
    },
    warteschlange: {
      text: s => `${s.art === 'tief' ? 'Tiefentraining' : 'Kauftraining'} in die Warteschlange, Takt ${taktText(s.takt)}, ${nf(0, 1).format(s.jahre)} Jahre`,
      rechnungen: s => `${nf(0).format(s.aktien.length)} Trainings`,
      async tun(s, h) {
        const ort = s.art === 'tief' ? 'Tiefentraining' : 'Kauftraining', schluessel = s.art === 'tief' ? 'bh-schlange-tief' : 'bh-schlange-kauf';
        const meine = () => { try { return JSON.parse(sessionStorage.getItem(schluessel) || '[]').filter(e => e.marke === s.marke); } catch { return []; } };
        if (!s.marke) {
          if (s.art === 'tief') window.tiefAnzeigen('tief');   // baut den Rahmen, ohne den Reiter zu wechseln
          let f;
          for (let i = 0; i < 60 && !f; i++) {
            const w = s.art === 'tief' ? document.querySelector('#v-tief iframe')?.contentWindow : window;
            if (w?.trAnstellen?.bereit()) f = w.trAnstellen; else await schlaf(0.5);
          }
          if (!f) throw new Error(`Das ${ort} lässt sich gerade nicht öffnen.`);
          const marke = 'a' + Date.now();
          const drin = f.dazu(s.aktien, { takt: s.takt, jahre: s.jahre, marke });
          if (!drin) throw new Error('Die Warteschlange ist voll.');
          s.marke = marke;
          h.merken();
        }
        for (;;) {
          if (h.aus()) return {};
          const m = meine(), warten = m.filter(e => e.stand === 'wartet' || e.stand === 'laeuft');
          // sessionStorage gehört zum Tab: Ist er zu, ist auch die Schlange weg.
          if (!m.length) throw new Error('Die Einträge sind nicht mehr da: Der Tab wurde geschlossen oder sie wurden entfernt.');
          if (!warten.length) return { text: `fertig, ${m.length} Trainings`, texte: m.map(e => `${e.name}: ${e.kurz}`) };
          h.stand(`${m.length - warten.length} von ${m.length} fertig${warten.every(e => e.stand === 'wartet') ? ` (wartet, siehe Reiter „${ort}“)` : ''}`);
          await schlaf(3);
        }
      },
    },
    live: {
      text: s => `Live mit ${s.aktien.length} ${s.aktien.length === 1 ? 'Aktie' : 'Aktien'}, Takt ${taktText(s.takt)}`,
      rechnungen: () => 'rechnet, bis du es abbrichst',
      async tun(s) {
        const an = await aktiveVon('live');
        if (an.length > 1 || (an.length && !kann('zweiterlauf'))) throw new Error('Live läuft schon. Brich erst einen Lauf ab.');
        const wer = Object.fromEntries(s.aktien.map(a => [a.symbol, a.name]));
        await api.post('/api/live/starten', { liste: 'aktie:' + Object.keys(wer).sort().join(','), name: s.aktien.length <= 3 ? namen(s).slice(0, 80) : `${s.aktien.length} Aktien`, namen: wer, takt: s.takt, zeit: s.jahre > 0 ? String(s.jahre) : '', instanzen: 20, ...(an.length ? { dazu: 1 } : {}) });
        return { text: 'gestartet, läuft bis du es abbrichst' };
      },
    },
    /// Ersetzt die Auswahl. Was für andere Aktien gefunden wurde, bleibt auf dem Server gespeichert.
    kaufsuche: {
      text: s => `Kaufsätze Bruteforce: Kaufsätze suchen für ${namen(s)}`,
      rechnungen: () => 'ersetzt die Aktien im Vergleich, Gefundenes bleibt gespeichert. Sucht, bis nichts Besseres mehr kommt',
      async tun(s) {
        await api.post('/api/kaufsuche/aktie', { aktien: s.aktien.map(a => ({ symbol: a.symbol, name: a.name })) });
        if ((await api.get('/api/kaufsuche')).pausiert) await api.post('/api/kaufsuche/pause', { an: false });
        return { text: 'gestartet, hört von selbst auf und schickt dann eine Nachricht' };
      },
    },
    ergebnisse: {
      sofort: true,
      text: s => `Ergebnisse holen: ${{ marathon: 'letzter Marathon', massentest: 'letzter Massentest', kaufsuche: 'Kaufsätze Bruteforce', autopruefung: 'Automatisch geprüft', tops: 'Gewinner und Verlierer', live: 'letzter Live-Lauf', pruefungen: 'letzte Prüfungen', depot: 'Depot', auftrag: 'letzter Auftrag' }[s.was]}`,
      async tun(s) {
        if (s.was === 'marathon') {
          const m = await letzterMarathon();
          if (!m) return { text: 'Es gab noch keinen Marathon' };
          const { l, versuche } = m, erste = ersteVersuche(versuche.map(x => ({ erste: x, weitere: [] })));
          return { text: 'geholt', zeilen: erste, rang: rangliste(versuche), notiz: `Liste „${l.listenName}“, Stand: ${l.pausiert ? 'pausiert' : l.aktiv ? 'läuft noch' : 'beendet'}. ${GRUNDSTOCK(l)}` };
        }
        if (s.was === 'massentest') {
          const l = (await api.get('/api/massentest/stand')).lauf;
          return l ? { text: 'geholt', zeilen: massenZeilen(l), notiz: massenNotiz(l) } : { text: 'Es gab noch keinen Massentest' };
        }
        if (s.was === 'kaufsuche') {
          const k = await api.get('/api/kaufsuche');
          if (!k.bereit) return { text: k.hinweis };
          const gegen = x => `${nf(1, 1).format(Math.abs(x))} % ${x < 0 ? 'schlechter' : 'besser'}`, saetze = l => l.map(x => x.text).join(' und '), hart = window.kaufHaerte(k.haerte);
          return {
            text: 'geholt', texte: k.aktien.map(a => {
              const p = a.bereit && a.profile[a.sieger]?.paket;
              if (!p) return `${a.name}: ${a.bereit ? 'noch kein Kaufsatz gefunden' : a.hinweis}`;
              return `${a.name}: in beiden Zeiten mindestens ${gegen(p.wert)} als Halten (10 Jahre davor ${gegen(p.lernen.fair)}, letzte zwei Monate ${gegen(p.pruefen.fair)}). Kaufen, wenn ${saetze(p.kauf)}. Alles verkaufen, wenn ${saetze(p.verkauf)}. Profil ${a.profile[a.sieger].name}, ${a.fertig ? 'fertig gesucht' : k.pausiert ? 'angehalten' : 'sucht noch'}.`;
            }),
            notiz: `Danach wurde gesucht, es ist keine Vorhersage. ${hart ? `Härtetest an ${k.haerte.werte} eigenen Werten mit ${k.haerte.pruefungen} Prüfungen: In den zwei Monaten danach waren die Kaufsätze im Schnitt ${gegen(k.haerte.zahlen.danach)} als Halten, gewürfelte ${gegen(k.haerte.zahlen.zufall)}. ${hart.kurz}. ${hart.das}` : 'Der Härtetest rechnet noch.'}`,
          };
        }
        if (s.was === 'tops') {
          const t = await api.get('/api/tops'), z = x => `${x.name} (${x.index}): 3 Tage ${gewinn(x.drei)}, heute ${gewinn(x.tag)}`;
          return t.anzahl ? { text: 'geholt', texte: [...t.tops.slice(0, 8).map(x => 'Gewinner: ' + z(x)), ...t.flops.slice(0, 8).map(x => 'Verlierer: ' + z(x))] } : { text: 'Die Kurse werden gerade geladen, frag in ein paar Minuten noch einmal' };
        }
        if (s.was === 'live') {
          const st = await api.get('/api/live/stand'), l = st.lauf;
          if (!l) return { text: 'Es gab noch keinen Live-Lauf' };
          const z = await window.laufVerlauf.zeilen('live', { ts: l.beginn, einst: { liste: l.liste, zeit: l.zeit || '' } });
          return { text: 'geholt', zeilen: z.map(x => ({ ...x, aktie: x.name })), notiz: `„${l.listenName}“, Stand: ${l.aktiv ? 'läuft noch' : 'beendet'}. Jede Zeile ist ein Vergleich, eine Aktie kommt öfter vor. ertrag ist der des Meisters.` };
        }
        if (s.was === 'pruefungen') {
          const z = await window.laufVerlauf.letzte('pruef', 3);
          return z.length ? { text: 'geholt', zeilen: z.flatMap(({ kopf, zeilen }) => zeilen.map(x => ({ ...x, aktie: x.name, info: `${kopf.takt}, ${kopf.zeit}` }))) } : { text: 'Es gibt noch keine Prüfungen im Verlauf' };
        }
        if (s.was === 'autopruefung') {
          const l = window.autoPruefen.neuester();
          return l?.ergebnisse.length ? { text: 'geholt', zeilen: l.ergebnisse.map(x => ({ aktie: x.name, symbol: x.symbol, info: x.taktName, ertrag: x.ertrag, halten: x.halten, handel: x.handel, fehler: x.fehler })), notiz: (l.monate ? 'ertrag und halten sind der Schnitt je Monat aus den letzten 4 Monaten. ' : '') + (l.fertig ? '' : `Der Lauf rechnet noch, ${l.ergebnisse.length} von ${l.papiere.length} fertig.`) } : { text: 'Es gibt noch keine automatische Prüfung in diesem Browser' };
        }
        if (s.was === 'depot') return S?.initialized ? { text: 'geholt', daten: { waehrung: base(), gesamtwert: p1(S.total), cash: p1(S.cash), eingezahlt: p1(S.netDeposits), gewinn_oder_verlust: p1(S.pnl), positionen: S.positions.slice(0, 30).map(p => ({ name: p.name, symbol: p.symbol, wert: p1(p.value), gewinn: p1(p.pnl) })) } } : { text: 'Es gibt noch kein Depot' };
        const a = lesen(PLAN + '-letzter', null);
        return a ? { text: 'geholt', daten: a } : { text: 'Es gab noch keinen Auftrag' };
      },
    },
    index: {
      text: s => `Eigenen Index „${s.name}“ anlegen, ${s.aktien.length} ${s.aktien.length === 1 ? 'Aktie' : 'Aktien'}`,
      async tun(s) {
        const da = new Set((await api.get('/api/indizes/eigene')).eigene.map(i => i.name.toLowerCase())), wunsch = (s.name || '').trim().slice(0, 55) || 'Vom Assistenten';
        let name = wunsch;
        for (let i = 2; da.has(name.toLowerCase()); i++) name = `${wunsch} ${i}`;
        await api.post('/api/indizes/speichern', { name, werte: s.aktien.map(a => [a.symbol, a.name]) });
        window.eigeneIndizes.geaendert();
        return { text: `„${name}“ ist angelegt und steht jetzt in jeder Index-Auswahl` };
      },
    },
    fonds: {
      text: s => `Fonds aus ${s.aus === 'massentest' ? 'dem letzten Massentest' : s.aus === 'autopruefung' ? 'der automatischen Prüfung' : 'dem letzten Marathon'} anlegen, ${s.aktien.length} ${s.aktien.length === 1 ? 'Aktie' : 'Aktien'}`,
      async tun(s, h) {
        if (!kann('papierwahl')) throw new Error('Das geht erst nach dem nächsten Update des Servers.');
        if (s.aus === 'autopruefung') {
          if (!kann('satzfonds')) throw new Error('Das geht erst nach dem nächsten Update des Servers.');
          const r = await window.papierWahl.fondsBauen(s.aktien.map(a => ({ s: a.symbol, n: a.name })), h.stand, window.autoPruefen.fondsVon());
          return { text: `${r.name}: ${window.papierWahl.fondsText(r)}` };
        }
        let rang;
        if (s.aus === 'massentest') { const l = (await api.get('/api/massentest/stand')).lauf; rang = l ? massenZeilen(l) : []; }
        else { const m = await letzterMarathon(); rang = m ? rangliste(m.versuche) : []; }
        const r = await window.papierWahl.fondsBauen(s.aktien.map(a => ({ s: a.symbol, n: a.name, f: rang.find(x => x.symbol === a.symbol)?.f })), h.stand);
        return { text: `${r.name}: ${window.papierWahl.fondsText(r)}` };
      },
    },
    stoppen: {
      text: s => `${WAS[s.was]} abbrechen${s.was === 'massentest' ? '' : ' (alle laufenden)'}`,
      async tun(s) {
        if (s.was === 'massentest') return SCHRITTE.pausieren.tun(s);
        const an = await aktiveVon(s.was);
        for (const l of an) await api.post(`/api/${s.was}/stoppen`, { lauf: l.beginn });
        return { text: an.length ? 'abgebrochen, die Ergebnisse bleiben' : 'es lief nichts' };
      },
    },
    oeffnen: {
      sofort: true,
      text: s => `Reiter „${VIEW_NAME[s.was]}“ öffnen`,
      async tun(s) { if (!VIEW_NAME[s.was]) throw new Error('Diesen Reiter gibt es nicht.'); setView(s.was); return { text: 'geöffnet' }; },
    },
  };

  /* ───────── Zahlen für das Modell: fertig ausgerechnet, damit es nichts selbst rechnen muss ───────── */
  /// rang: die Rangliste des Marathons (beste Versuche, jede Aktie einmal). z sind die ersten Versuche, nur sie zählen für den Schnitt.
  function kurzfassung(z, wieviele, rang) {
    const gut = z.filter(x => !x.fehler && Number.isFinite(x.ertrag) && Number.isFinite(x.halten)), mittel = f => p1(gut.reduce((a, x) => a + f(x), 0) / gut.length);
    const eine = x => ({ aktie: x.aktie, symbol: x.symbol, einstellung: x.info, ertrag: p1(x.ertrag), halten: p1(x.halten), unterschied: p1(x.ertrag - x.halten), handel: x.handel, ...(Number.isFinite(x.fair) ? { fair: p1(x.fair) } : {}), ...(x.hinweis ? { hinweis: x.hinweis } : {}) });
    const nachAbstand = gut.slice().sort((a, b) => (b.ertrag - b.halten) - (a.ertrag - a.halten)), reihe = gut.length <= wieviele && !rang ? nachAbstand : window.papierWahl.einmal((rang || nachAbstand).map(x => ({ ...x, s: x.symbol })));
    const e = mittel(x => x.ertrag), h = mittel(x => x.halten), z1 = x => `${nf(1, 1).format(Math.abs(x))} %`;
    return {
      ergebnisse: gut.length,
      ...(gut.length ? { urteil: `${e > 0 ? `Gewinn von im Schnitt ${z1(e)}` : e < 0 ? `Verlust von im Schnitt ${z1(e)}` : 'Im Schnitt weder Gewinn noch Verlust'}, ${e > h ? 'besser' : e < h ? 'schlechter' : 'genauso gut'} als nur halten (${h > 0 ? 'Gewinn' : 'Verlust'} ${z1(h)})` } : {}),
      ...(gut.length ? { ertrag_schnitt: e, halten_schnitt: h, unterschied_schnitt: mittel(x => x.ertrag - x.halten), ...(gut.every(x => Number.isFinite(x.fair)) ? { fair_schnitt: mittel(x => x.fair) } : {}), besser_als_halten: gut.filter(x => x.ertrag > x.halten).length, im_plus: gut.filter(x => x.ertrag > 0).length, im_minus: gut.filter(x => x.ertrag < 0).length } : {}),
      ...(gut.length <= wieviele && !rang ? { alle: reihe.map(eine) } : { rangliste: `Abstand zum Halten absteigend, jede Aktie einmal${rang ? ', bester Versuch je Aktie wie auf der Seite. Der Schnitt oben zählt nur erste Versuche' : ''}`, aktien_insgesamt: reihe.length, beste: reihe.slice(0, 10).map((x, i) => ({ platz: i + 1, ...eine(x) })), schlechteste: reihe.slice(10).slice(-3).map(eine) }),
      ...(z.some(x => x.fehler) ? { ohne_ergebnis: z.filter(x => x.fehler).slice(0, 10).map(x => ({ aktie: x.aktie, einstellung: x.info, grund: x.fehler })) } : {}),
    };
  }
  const datenAus = p => p.schritte.map(s => ({ schritt: s.titel || SCHRITTE[s.typ].text(s), stand: s.fehler ? `Fehler: ${s.fehler}` : s.stand_ || s.text || s.stand, ...(s.notiz ? { hinweis: s.notiz } : {}), ...(s.ergebnis ? kurzfassung(s.ergebnis, p.schritte.length > 3 ? 6 : 10, s.rang) : {}), ...(s.texte ? { ergebnisse: s.texte } : {}), ...(s.daten ? { daten: s.daten } : {}) }));

  /* ───────── Der Auftrag ───────── */
  let gerade = null;   // die Arbeitskopie des Tabs, der rechnet
  async function abarbeiten() {
    if (rechnetHier || plan()?.stand !== 'laeuft') return;
    await allein('bh-assistent', async () => {
      const p = gerade = plan();
      if (p?.stand !== 'laeuft') return;
      rechnetHier = true;
      const aus = () => plan()?.id !== p.id || plan()?.stand !== 'laeuft';
      const merken = () => { if (!aus()) schreiben(PLAN, p); };
      try {
        for (const s of p.schritte) {
          if (s.stand === 'fertig' || s.stand === 'fehler') continue;
          if (aus()) return;
          s.stand = 'laeuft'; merken(); zeichnen();
          try {
            const r = await SCHRITTE[s.typ].tun(s, { aus, merken, stand: t => { if (s.text !== t) { s.text = t; merken(); fortschritt(); } } });
            if (aus()) return;
            Object.assign(s, { stand: 'fertig', text: r.text, ergebnis: r.zeilen, rang: r.rang, notiz: r.notiz, texte: r.texte, daten: r.daten });
            delete s.zeilen;
          } catch (e) {
            if (aus()) return;
            Object.assign(s, { stand: 'fehler', fehler: e.message || 'Kein Ergebnis' });
          }
          merken(); zeichnen();
        }
        p.stand = 'fertig';
        schreiben(PLAN, p);
        const daten = datenAus(p), nurLesen = p.schritte.every(s => SCHRITTE[s.typ].sofort);
        if (!nurLesen) { schreiben(PLAN + '-letzter', daten); toast('Auftrag fertig', 'Die Ergebnisse stehen im Assistenten.', 'ok'); }
        chat = lesen(CHAT, []);
        sagen({ rolle: 'auftrag', schritte: p.schritte.map(s => ({ ...s, ergebnis: (s.rang || s.ergebnis)?.slice(0, 60).map(({ f, ...x }) => x), rang: undefined })), daten });
        schreiben(PLAN, null);
        if (p.schritte.some(s => s.typ !== 'oeffnen' && s.typ !== 'stoppen' && s.typ !== 'live' && s.typ !== 'kaufsuche')) await fragen_();
      } finally { rechnetHier = false; gerade = null; zeichnen(); }
    });
  }
  /// Nur nachsehen, öffnen oder merken: ohne Auftrag, deshalb auch, während einer läuft.
  async function gleichTun(schritte) {
    const aus = () => false, merken = () => {};
    for (const s of schritte) {
      try { const e = await SCHRITTE[s.typ].tun(s, { aus, merken, stand: () => {} }); Object.assign(s, { stand: 'fertig', text_: e.text, ergebnis: e.zeilen, rang: e.rang, notiz: e.notiz, texte: e.texte, daten: e.daten }); }
      catch (e) { Object.assign(s, { stand: 'fehler', fehler: e.message || 'Kein Ergebnis' }); }
    }
    // „merken“ hat selbst ein Feld „text“; der Stand kommt erst danach hinein
    const titel = schritte.map(s => SCHRITTE[s.typ].text(s));
    schritte.forEach((s, i) => { s.titel = titel[i]; if (!VORLIEBEN.includes(s.typ)) s.text = s.text_; else s.stand_ = s.text_; delete s.text_; });
    const daten = datenAus({ schritte });
    sagen({ rolle: 'auftrag', schritte: schritte.map(s => ({ ...s, ergebnis: (s.rang || s.ergebnis)?.slice(0, 60).map(({ f, ...x }) => x), rang: undefined })), daten });
    return schritte.some(s => s.typ !== 'oeffnen' && !VORLIEBEN.includes(s.typ));
  }
  async function abbrechen() {
    const p = plan();
    if (!p || !await fragen('Den Auftrag abbrechen? Ein Marathon oder Massentest aus diesem Auftrag wird beendet, fertige Ergebnisse bleiben.')) return;
    const mt = p.schritte.find(s => s.typ === 'massentest' && s.stand === 'laeuft' && s.lauf), m = p.schritte.find(s => s.typ === 'marathon' && s.stand === 'laeuft' && s.lauf);
    schreiben(PLAN, null);
    try { if (mt && (await api.get('/api/massentest/stand')).laeuft === mt.lauf) await api.post('/api/massentest/anhalten', {}); } catch (e) { toast('Massentest nicht angehalten', e.message, 'err'); }
    try { if (m) await api.post('/api/marathon/stoppen', { lauf: m.lauf }); } catch (e) { toast('Marathon nicht beendet', e.message, 'err'); }
    sagen({ rolle: 'assistent', text: 'Der Auftrag ist abgebrochen.' });
  }

  /* ───────── Das Gespräch ───────── */
  const fuerModell = () => chat.filter(n => !n.fehler).slice(-14).map(n => (n.rolle === 'nutzer' ? { rolle: 'nutzer', text: n.text }
    : n.rolle === 'auftrag' ? { rolle: 'nutzer', text: `DATEN vom Spiel. Beantworte damit genau meine letzte Frage; war es keine Frage, fasse sie zusammen. Lass den Auftrag leer: ${JSON.stringify(n.daten)}`.slice(0, 5900) }
      : { rolle: 'assistent', text: JSON.stringify({ antwort: n.text, auftrag: n.auftrag || [] }) }));
  /// Schickt das Gespräch ab. Endet es mit Daten eines Auftrags, ist das die Bitte um eine Zusammenfassung.
  async function fragen_() {
    let weiter = false;
    denkt++; zeichnen();
    try {
      const zusammen = chat.at(-1)?.rolle === 'auftrag', r = await api.post('/api/assistent', { verlauf: fuerModell(), reiter: view });
      const bekannt = zusammen ? [] : r.auftrag.filter(s => SCHRITTE[s.typ]), { schritte, fehlt } = await pruefeAktien(bekannt);
      const auftrag = structuredClone(schritte), text = r.antwort + (fehlt.length ? `\n\nNicht gefunden und deshalb weggelassen: ${fehlt.join(', ')}.` : '');
      // Vorlieben werden immer gleich gemerkt; der Rest wartet auf den Klick, wenn etwas davon rechnet oder abbricht.
      const alles = schritte.every(s => SCHRITTE[s.typ].sofort), gleich = alles ? schritte : schritte.filter(s => VORLIEBEN.includes(s.typ)), rest = schritte.filter(s => !gleich.includes(s));
      sagen({ rolle: 'assistent', text, auftrag, ...(rest.length ? { vorschlag: rest } : {}) });
      if (gleich.length && await gleichTun(gleich)) weiter = true;
    } catch (e) { sagen({ rolle: 'assistent', fehler: true, text: e.message || 'Keine Antwort' }); }
    finally { denkt--; zeichnen(); }
    if (weiter) await fragen_();
  }
  function losgehen(schritte) {
    schreiben(PLAN, { id: Date.now(), stand: 'laeuft', schritte: structuredClone(schritte) });
    zeichnen();
    setTimeout(abarbeiten, 0);
  }
  function senden() {
    const f = $('#asiText'), t = f.value.trim();
    if (!t || denkt || !konto) return;
    f.value = '';
    sagen({ rolle: 'nutzer', text: t.slice(0, 4000) });
    fragen_();
  }

  /* ───────── Anzeige ───────── */
  const BEISPIELE = ['Wie steht Rheinmetall gerade?', 'Mach einen Massentest mit dem DAX', 'Merk dir: Ich rechne am liebsten im Takt 4 Stunden','Probiere adidas, Rheinmetall und Volkswagen im Marathon und prüfe sie danach auf 30 Tage im Takt 2 und 4 Stunden', 'Wie lief der letzte Marathon?', 'Welche Kaufsätze hat Bruteforce gefunden?', 'Was kannst du alles?'];
  const fett = t => esc(t).split(/```\w*\n?/).map((x, i) => (i % 2 ? `<pre>${x}</pre>` : x.replace(/\*\*(.+?)\*\*/g, '<b>$1</b>').replace(/\n/g, '<br>'))).join('');
  const STAND = { fertig: '✓', fehler: '✗', laeuft: '…' };
  const liste = (schritte, lauf) => `<ol class="asi-schritte">${schritte.map(s => `<li><b>${esc(SCHRITTE[s.typ].text(s))}</b>${s.aktien ? `<br><small>${s.aktien.map(a => `${esc(a.name)} <span class="muted">${esc(a.symbol)}</span>`).join(', ')}</small>` : ''}
    ${SCHRITTE[s.typ].rechnungen && !lauf ? `<br><small class="muted">${esc(SCHRITTE[s.typ].rechnungen(s))}</small>` : ''}
    ${lauf ? `<br><small class="${s.stand === 'fehler' ? 'neg' : 'muted'}">${STAND[s.stand] || '·'} ${esc(s.fehler || s.text || (s.stand === 'laeuft' ? 'beginnt' : 'wartet'))}</small>` : ''}</li>`).join('')}</ol>`;
  const tafel = s => (!s.ergebnis?.length ? '' : `<details${s.ergebnis.length <= ZEILEN ? ' open' : ''}><summary>${esc(s.titel || SCHRITTE[s.typ].text(s))}</summary><div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th class="r">Prüfteil</th><th class="r">Nur halten</th><th class="r">Handel</th></tr>
    ${s.ergebnis.map(x => `<tr><td>${kursLink(x.symbol, x.aktie)}<br><small class="muted">${esc([x.info, x.hinweis].filter(Boolean).join(', '))}</small></td>${x.fehler ? `<td colspan="3" class="muted" style="white-space:normal">${esc(x.fehler)}</td>`
      : `<td class="r ${klasse(x.ertrag)}"><b>${proz(x.ertrag)}</b></td><td class="r ${klasse(x.halten)}">${proz(x.halten)}</td><td class="r">${nf(0).format(x.handel || 0)}</td>`}</tr>`).join('')}</table></div>${s.notiz ? `<small class="muted">${esc(s.notiz)}</small>` : ''}</details>`);
  function nachricht(n, i) {
    if (n.rolle === 'auftrag') return `<div class="asi-n asi-erg">${n.schritte.map(s => tafel(s) || `<p><b>${esc(s.titel || SCHRITTE[s.typ].text(s))}</b><br><span class="${s.fehler ? 'neg' : 'muted'}">${esc(s.fehler || s.stand_ || s.text || '')}</span>${(s.texte || []).map(t => `<br><small>${esc(t)}</small>`).join('')}</p>`).join('')}</div>`;
    return `<div class="asi-n ${n.rolle === 'nutzer' ? 'asi-ich' : 'asi-ki'}${n.fehler ? ' neg' : ''}">${fett(n.text)}
      ${n.vorschlag ? `<div class="asi-plan">${liste(n.vorschlag)}<div class="btns links">${n.erledigt ? `<span class="muted">${esc(n.erledigt)}</span>` : `<button type="button" class="btn small" data-asi-start="${i}"${plan() ? ' disabled' : ''}>Starten</button> <button type="button" class="btn ghost small" data-asi-nein="${i}">Verwerfen</button>${plan() ? '<small class="muted">Erst muss der laufende Auftrag fertig sein.</small>' : ''}`}</div></div>` : ''}</div>`;
  }
  const laufText = () => { const p = gerade || plan(); return p?.stand === 'laeuft' ? `<div class="asi-lauf"><b>Auftrag läuft</b>${liste(p.schritte, true)}<small class="muted">Lass diese Seite offen, sonst geht es erst beim nächsten Öffnen weiter. Marathon und Massentest rechnen auch ohne sie.</small>
    <div class="btns links"><button type="button" class="btn ghost small" data-asi-aus>Auftrag abbrechen</button></div></div>` : ''; };
  function fortschritt() { const f = $('#asiLauf'); if (f) f.innerHTML = laufText(); knopf(); }
  function knopf() { const b = $('#btnAssistent'); if (b) { b.hidden = !kann('assistent'); b.textContent = plan() ? '💬 Assistent (arbeitet)' : '💬 Assistent'; b.setAttribute('aria-expanded', String(offen)); } }
  function zeichnen() {
    knopf();
    const f = $('#asiVerlauf');
    if (!f) return;
    const an = !!konto && anpassen;
    $('#asiAnpassen').classList.toggle('hidden', !an);
    for (const x of ['#asiVerlauf', '#asiLauf', '.asi-ein']) $(x).classList.toggle('hidden', an);
    $('[data-asi-anpassen]').disabled = !konto;
    $('[data-asi-anpassen]').setAttribute('aria-expanded', String(an));
    if (!konto) { f.innerHTML = `<div class="asi-n asi-ki muted">${ladeFehler ? `Dein Assistent lädt gerade nicht: ${esc(ladeFehler)}` : 'Lädt …'}</div>`; $('#asiSenden').disabled = true; return; }
    f.innerHTML = (chat.length ? chat.map(nachricht).join('') : `<div class="asi-n asi-ki">Sag mir, was du ausprobieren willst. Ich hole Kurse, werte Aktien aus, stelle Massentest, Marathon, Live und Trainings zusammen und fasse die Ergebnisse zusammen. Rechnungen startest du mit einem Klick. Kaufen und verkaufen kann ich nicht.<br><br>Ich gehöre nur zu deinem Konto. Sag „Merk dir …“, dann halte ich deine Vorlieben fest.</div>
      <div class="asi-bsp">${BEISPIELE.map(b => `<button type="button" class="btn ghost small" data-asi-bsp="${esc(b)}">${esc(b)}</button>`).join('')}</div>`)
      + (denkt ? '<div class="asi-n asi-ki muted">Denkt nach … meist 5 bis 25 Sekunden</div>' : '');
    fortschritt();
    $('#asiSenden').disabled = denkt > 0;
    f.scrollTop = f.scrollHeight;
  }
  /* ───────── Anpassen: gilt nur für dieses Konto ───────── */
  function anpassenZeigen() {
    const wahl = (id, werte, an) => `<select id="${id}">${werte.map(([w, t]) => `<option value="${esc(w)}"${String(an) === w ? ' selected' : ''}>${esc(t)}</option>`).join('')}</select>`;
    const tage = [['0', 'wählt der Assistent'], ['30', '30 Tage'], ['91', '3 Monate'], ['182', '6 Monate'], ['365', '1 Jahr'], ['730', '2 Jahre']];
    if (!tage.some(x => x[0] === String(konto.tage))) tage.push([String(konto.tage), `${konto.tage} Tage`]);
    $('#asiAnpassen').innerHTML = `<h3>Dein Assistent</h3><p class="muted">Gilt nur für dein Konto, auf jedem Gerät.</p>
      <label class="field"><span>Antworten</span>${wahl('asiLaenge', konto.laengen.map(x => [x, x]), konto.laenge)}</label>
      <label class="field"><span>Üblicher Takt</span>${wahl('asiTakt', [['', 'wählt der Assistent'], ...konto.takte.map(t => [t, taktText(t)])], konto.takt)}</label>
      <label class="field"><span>Übliche Zeitspanne</span>${wahl('asiTage', tage, konto.tage)}</label>
      <label class="field"><span>Vorlieben, eine je Zeile</span><textarea id="asiVorlieben" rows="8" placeholder="Zum Beispiel: Nenn mich Alex&#10;Zeig mir zuerst die Verlierer&#10;Ich interessiere mich für Rüstung und Krypto">${esc(konto.vorlieben.join('\n'))}</textarea></label>
      <small class="hint">Im Chat geht es auch: „Merk dir …“ oder „Vergiss …“. Höchstens ${konto.maxVorlieben} Zeilen mit je ${konto.maxZeichen} Zeichen.</small>
      <div class="btns links"><button type="button" class="btn primary small" data-asi-sichern>Speichern</button><button type="button" class="btn ghost small" data-asi-zurueck>Zurück zum Chat</button><button type="button" class="btn ghost small" data-asi-ursprung>Ursprungsfassung</button></div>`;
  }
  async function anpassenSichern(d) {
    try { await kontoAendern(d); anpassen = false; toast('Gespeichert', d.ursprung ? 'Der Assistent ist wieder in der Ursprungsfassung.' : 'Gilt ab der nächsten Antwort.', 'ok'); zeichnen(); }
    catch (e) { toast('Nicht gespeichert', e.message, 'err'); }
  }
  /* Breite in Prozent des Fensters, von Haus aus ein Drittel. Gezogen wird am linken Rand, mit der Tastatur per Pfeiltasten. */
  const BREITE = 'bh-assistent-breite', DRITTEL = 100 / 3;
  let breite = DRITTEL;
  function breiteSetzen(p, fertig) {
    breite = Math.min(70, Math.max(20, Number.isFinite(p) ? p : DRITTEL));
    document.documentElement.style.setProperty('--asi-breite', `max(300px, ${breite.toFixed(2)}vw)`);
    $('.asi-griff').setAttribute('aria-valuenow', Math.round(breite));
    if (fertig) { schreiben(BREITE, breite); window.dispatchEvent(new Event('resize')); }   // Kursbilder passen sich an
  }
  function griff() {
    const g = $('.asi-griff');
    breiteSetzen(lesen(BREITE, DRITTEL));
    g.onpointerdown = e => { if (e.button) return; e.preventDefault(); g.focus(); g.setPointerCapture(e.pointerId); document.body.classList.add('asi-zieht'); };
    g.onpointermove = e => { if (g.hasPointerCapture(e.pointerId)) breiteSetzen((window.innerWidth - e.clientX) / window.innerWidth * 100); };
    g.onlostpointercapture = () => { document.body.classList.remove('asi-zieht'); breiteSetzen(breite, true); };
    g.ondblclick = () => breiteSetzen(DRITTEL, true);
    g.onkeydown = e => { const d = { ArrowLeft: 3, ArrowRight: -3 }[e.key]; if (d) { e.preventDefault(); breiteSetzen(breite + d, true); } };
  }
  function bauen() {
    if ($('#asi')) return;
    document.body.insertAdjacentHTML('beforeend', `<aside id="asi" class="asi hidden" aria-label="Assistent">
      <div class="asi-griff" role="separator" aria-orientation="vertical" aria-label="Breite des Assistenten" aria-valuemin="20" aria-valuemax="70" tabindex="0" title="Ziehen: breiter oder schmaler. Doppelklick: wieder ein Drittel"></div>
      <div class="asi-kopf"><b>Assistent</b><button type="button" class="btn ghost small" data-asi-anpassen aria-expanded="false">⚙ Anpassen</button><button type="button" class="btn ghost small" data-asi-leer>Neues Gespräch</button><button type="button" class="btn ghost small" data-asi-zu aria-label="Assistent schließen">✕</button></div>
      <div id="asiVerlauf" class="asi-verlauf" aria-live="polite"></div><div id="asiAnpassen" class="asi-verlauf hidden"></div><div id="asiLauf"></div>
      <div class="asi-ein"><textarea id="asiText" rows="2" maxlength="4000" placeholder="Frage oder Auftrag" aria-label="Frage oder Auftrag"></textarea><button type="button" class="btn" id="asiSenden">Senden</button></div></aside>`);
    griff();
    $('#asiSenden').onclick = senden;
    $('#asiText').onkeydown = e => { if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); senden(); } else if (e.key === 'Escape') { e.stopPropagation(); zeigen(false); } };
    $('#asi').addEventListener('click', async e => {
      const b = e.target.closest('button');
      if (!b) return;
      const d = b.dataset;
      if ('asiZu' in d) zeigen(false);
      else if ('asiLeer' in d) { if (!denkt && konto) { anpassen = false; chat = []; chatSichern(); zeichnen(); } }
      else if ('asiAnpassen' in d) { anpassen = !anpassen; if (anpassen) anpassenZeigen(); zeichnen(); }
      else if ('asiZurueck' in d) { anpassen = false; zeichnen(); }
      else if ('asiSichern' in d) anpassenSichern({ einstellungen: { laenge: $('#asiLaenge').value, takt: $('#asiTakt').value, tage: +$('#asiTage').value, vorlieben: $('#asiVorlieben').value.split('\n') } });
      else if ('asiUrsprung' in d) { if (await fragen('Alle Vorlieben und Einstellungen löschen? Das Gespräch bleibt.')) anpassenSichern({ ursprung: true }); }
      else if ('asiAus' in d) abbrechen();
      else if (d.asiBsp) { $('#asiText').value = d.asiBsp; $('#asiText').focus(); }
      else if (d.asiStart) { const n = chat[+d.asiStart]; if (plan() || n.erledigt) return; n.erledigt = 'Gestartet'; chatSichern(); losgehen(n.vorschlag); }
      else if (d.asiNein) { chat[+d.asiNein].erledigt = 'Verworfen'; chatSichern(); zeichnen(); }
    });
  }
  function zeigen(an) {
    bauen();
    offen = an;
    $('#asi').classList.toggle('hidden', !an);
    document.body.classList.toggle('asi-offen', an);
    window.dispatchEvent(new Event('resize'));
    zeichnen();
    if (an && !denkt && !sicherUhr) kontoLaden();   // auf einem anderen Gerät kann weitergeschrieben worden sein
    if (an) $('#asiText').focus(); else $('#btnAssistent').focus();
  }
  $('#btnAssistent').onclick = () => zeigen(!offen);
  // Rechnet ein anderer Tab, kommt sein Stand hier an.
  window.addEventListener('storage', e => { if (!konto) return; if (e.key === CHAT) { chat = lesen(CHAT, []); zeichnen(); } else if (e.key === PLAN) (plan() ? fortschritt() : zeichnen()); });
  setInterval(() => { knopf(); if (S?.koennen && kann('assistent')) { if (konto) abarbeiten(); else kontoLaden(); } }, 4000);
})();
