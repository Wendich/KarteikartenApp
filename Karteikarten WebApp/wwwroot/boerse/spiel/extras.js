'use strict';
/* Börsenspiel – Zusatzfunktionen: Aufteilung (Kreisdiagramm), Dividenden, Sparpläne, Rangliste und Gruppen.
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, pct, signed, cls, dt, modal, closeModal, toast, refresh, S). */
(() => {
  /* ───────── Aufteilung ───────── */
  const ART = { EQUITY: 'Aktien', ETF: 'ETFs', CRYPTOCURRENCY: 'Krypto', MUTUALFUND: 'Fonds', INDEX: 'Indizes', CURRENCY: 'Devisen', FUTURE: 'Futures' };
  const LAND = {
    DE: 'Deutschland', F: 'Deutschland', PA: 'Frankreich', L: 'Großbritannien', AS: 'Niederlande', MI: 'Italien', MC: 'Spanien',
    SW: 'Schweiz', VI: 'Österreich', BR: 'Belgien', CO: 'Dänemark', ST: 'Schweden', OL: 'Norwegen', HE: 'Finnland', IR: 'Irland', LS: 'Portugal',
    T: 'Japan', HK: 'Hongkong', SS: 'China', SZ: 'China', KS: 'Südkorea', KQ: 'Südkorea', NS: 'Indien', BO: 'Indien', TO: 'Kanada', V: 'Kanada',
    AX: 'Australien', SA: 'Brasilien', MX: 'Mexiko', TW: 'Taiwan', SI: 'Singapur', JO: 'Südafrika',
  };
  const FARBEN = ['#4f8cff', '#22c55e', '#f5b942', '#a78bfa', '#f05252', '#2dd4bf', '#fb923c', '#e879f9', '#94a3b8', '#84cc16', '#38bdf8', '#facc15'];
  let modus = 'art';

  function land(p) {
    const t = p.quote?.type;
    if (t === 'CRYPTOCURRENCY' || /-(EUR|USD)$/.test(p.symbol)) return 'Krypto';
    const m = /\.([A-Z]{1,2})$/.exec(p.symbol);
    return m ? (LAND[m[1]] || 'Sonstige') : 'USA';
  }
  function teile() {
    const g = new Map();
    const add = (k, v) => g.set(k, (g.get(k) || 0) + v);
    for (const p of S.positions) {
      if (!(p.value > 0)) continue;
      if (modus === 'art') add(ART[p.quote?.type] || 'Sonstige', p.value);
      else if (modus === 'region') add(land(p), p.value);
      else add(muenze(p) ? muenzName(p) : p.name, p.value);   // SOL-EUR und SOL-USD sind ein Stück vom Kuchen
    }
    let liste = [...g].sort((a, b) => b[1] - a[1]);
    if (liste.length > 10) {
      const rest = liste.slice(9).reduce((a, x) => a + x[1], 0);
      liste = [...liste.slice(0, 9), ['Weitere', rest]];
    }
    if (S.cash > 0.005) liste.push(['Bargeld', S.cash]);
    return liste;
  }
  function aufteilung() {
    const el = $('#alloc'); if (!el) return;
    const liste = teile();
    const summe = liste.reduce((a, x) => a + x[1], 0);
    if (!summe) { el.innerHTML = '<div class="muted">Noch nichts im Depot.</div>'; return; }
    const R = 70, r = 44, C = 80;
    let w = -Math.PI / 2, boegen = '';
    liste.forEach(([name, v], i) => {
      const farbe = name === 'Bargeld' ? '#475569' : FARBEN[i % FARBEN.length];
      const anteil = v / summe;
      if (anteil >= 0.9999) { boegen += `<circle cx="${C}" cy="${C}" r="${(R + r) / 2}" fill="none" stroke="${farbe}" stroke-width="${R - r}"><title>${esc(name)}: 100 %</title></circle>`; return; }
      const w2 = w + anteil * 2 * Math.PI, gross = anteil > 0.5 ? 1 : 0;
      const p = (rad, a) => `${(C + rad * Math.cos(a)).toFixed(2)} ${(C + rad * Math.sin(a)).toFixed(2)}`;
      boegen += `<path d="M ${p(R, w)} A ${R} ${R} 0 ${gross} 1 ${p(R, w2)} L ${p(r, w2)} A ${r} ${r} 0 ${gross} 0 ${p(r, w)} Z" fill="${farbe}"><title>${esc(name)}: ${nf(1, 1).format(anteil * 100)} %</title></path>`;
      w = w2;
    });
    el.innerHTML = `<svg viewBox="0 0 160 160" class="donut" role="img" aria-label="Aufteilung des Depots">${boegen}
        <text x="${C}" y="${C - 4}" text-anchor="middle" class="d1">${liste.length}</text><text x="${C}" y="${C + 12}" text-anchor="middle" class="d2">Teile</text></svg>
      <table class="tbl legende">${liste.map(([name, v], i) => `<tr><td><i style="background:${name === 'Bargeld' ? '#475569' : FARBEN[i % FARBEN.length]}"></i>${esc(name)}</td>
        <td class="r">${nf(1, 1).format(v / summe * 100)} %</td><td class="r muted">${money(v)}</td></tr>`).join('')}</table>`;
  }
  $$('#allocMode button').forEach(b => b.onclick = () => {
    modus = b.dataset.m;
    $$('#allocMode button').forEach(x => x.classList.toggle('on', x === b));
    aufteilung();
  });

  /* ───────── Dividenden ───────── */
  function dividenden() {
    const d = S.dividends || [];
    $('#divInfo').textContent = d.length ? `insgesamt ${money(S.dividendsTotal)}` : 'Echte Ausschüttungen werden am Ex-Tag gutgeschrieben (ohne Steuern).';
    $('#divTable').innerHTML = d.length
      ? `<tr><th>Ex-Tag</th><th>Wertpapier</th><th class="r">Stück</th><th class="r">je Stück</th><th class="r">Gutschrift</th></tr>` + d.map(x => `<tr>
          <td>${dt(x.ts, false)}</td><td><div class="name">${esc(x.name)}</div><div class="sub">${esc(x.symbol)}</div></td>
          <td class="r">${qf(x.qty)}</td><td class="r">${px(x.perShare, x.currency)}</td><td class="r pos">+${money(x.amount)}</td></tr>`).join('')
      : `<tr class="empty-row"><td colspan="5">Noch keine Dividenden. Halte Aktien über den Ex-Tag, dann wird die Ausschüttung hier automatisch gutgeschrieben.</td></tr>`;
  }

  /* ───────── Sparpläne ───────── */
  const WOCHENTAG = ['', 'Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag'];
  /// Stunden als lesbarer Abstand: 0,5 → 30 Minuten, 2,5 → 2,5 Stunden, 72 → 3 Tage
  const taktTeile = h => h >= 24 && Math.abs(h / 24 - Math.round(h / 24)) < 1e-6 ? [Math.round(h / 24), 'd'] : h >= 1 ? [+h.toFixed(4), 'h'] : [+(h * 60).toFixed(2), 'min'];
  const TAKT_NAME = { min: ['Minute', 'Minuten'], h: ['Stunde', 'Stunden'], d: ['Tag', 'Tage'] };
  const TAKT_STUNDEN = { min: 1 / 60, h: 1, d: 24 };
  const taktText = h => { const [n, e] = taktTeile(h); return `alle ${nf(0, 2).format(n)} ${TAKT_NAME[e][n === 1 ? 0 : 1]}`.replace('alle 1 Stunde', 'jede Stunde').replace('alle 1 Tag', 'jeden Tag'); };
  const rhythmus = p => p.interval === 'takt' ? taktText(p.takt) : p.interval === 'weekly' ? `jeden ${WOCHENTAG[p.day]}` : `monatlich am ${p.day}.`;
  /// Grenzen eines Plans mit ihrem letzten Stand, dazu das angesparte Geld
  function grenzenZeilen(p) {
    if (!p.grenzen?.length) return '';
    const st = p.stand || [];
    const zeilen = st.length ? st.map(z => `<div class="sub ${z.passt ? 'pos' : ''}">${z.passt ? '✓' : '○'} ${esc(z.text)}${z.schwelle ? ` (${money(z.schwelle)})` : ''}</div>`)
      : [`<div class="sub">${p.grenzen.length === 1 ? 'eine Grenze' : p.grenzen.length + ' Grenzen'}, noch nicht geprüft</div>`];
    return zeilen.join('') + (p.grenzen.length > 1 ? `<div class="sub">${p.alle ? 'alle müssen passen' : 'eine genügt'}</div>` : '')
      + (p.angespart > 0 ? `<div class="sub"><b>${money(p.angespart)} angespart</b></div>` : '');
  }
  function plaene() {
    const liste = S.plans || [];
    $('#planTable').innerHTML = liste.length
      ? `<tr><th>Wertpapier</th><th class="r">Sparrate</th><th>Rhythmus</th><th>Nächste Ausführung</th><th>Zuletzt</th><th></th></tr>` + liste.map(p => `<tr data-id="${esc(p.id)}">
          <td class="click-sym" data-s="${esc(p.symbol)}" style="cursor:pointer"><div class="name">${esc(p.name)}</div><div class="sub">${esc(p.symbol)}</div></td>
          <td class="r"><b>${money(p.amount)}</b></td>
          <td>${rhythmus(p)}${grenzenZeilen(p)}</td>
          <td>${p.active ? dt(p.next) : '<span class="muted">pausiert</span>'}</td>
          <td>${p.lastRun ? dt(p.lastRun, false) + `<div class="sub">${esc(p.lastNote || '')}</div>` : '<span class="muted">–</span>'}</td>
          <td><div class="acts">
            <button class="btn small ghost" data-act="toggle">${p.active ? 'Pausieren' : 'Fortsetzen'}</button>
            <button class="btn small ghost" data-act="jetzt" ${p.active ? '' : 'disabled'} title="Unabhängig vom Termin jetzt einmal kaufen">Jetzt ausführen</button>
            <button class="btn small ghost" data-act="edit">Ändern</button>
            <button class="btn small danger" data-act="del">Löschen</button></div></td></tr>`).join('')
      : `<tr class="empty-row"><td colspan="6">Noch kein Sparplan. Lege einen an – z. B. 100 € monatlich in einen MSCI-World-ETF.</td></tr>`;
    $$('#planTable td.click-sym').forEach(td => td.onclick = () => openSymbol(td.dataset.s));
    $$('#planTable tr[data-id]').forEach(tr => {
      const p = liste.find(x => x.id === tr.dataset.id);
      tr.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
        try {
          if (b.dataset.act === 'edit') { sparplanDialog(p); return; }
          if (b.dataset.act === 'jetzt') {
            await api.post('/api/sparplan/jetzt', { id: p.id });
            await refresh();
            const neu = (S.plans || []).find(x => x.id === p.id);
            toast('Sparplan ausgeführt', neu?.lastNote || p.name, 'ok');
            return;
          }
          if (b.dataset.act === 'del') {
            if (!await fragen(`Sparplan „${p.name}“ löschen?`)) return;
            await api.post('/api/sparplan/loeschen', { id: p.id });
            toast('Sparplan gelöscht', p.name, 'ok');
          } else {
            await api.post('/api/sparplan', { id: p.id, amount: p.amount, interval: p.interval, day: p.day, active: !p.active });
            toast(p.active ? 'Sparplan pausiert' : 'Sparplan fortgesetzt', p.name, 'ok');
          }
          await refresh();
        } catch (e) { toast('Fehler', e.message, 'err'); }
      });
    });
  }

  function sparplanDialog(p = {}) {
    const neu = !p.id;
    const interval = p.interval || 'monthly';
    modal(`<h2>${neu ? 'Neuer Sparplan' : 'Sparplan ändern'}</h2>
      ${p.symbol ? `<p><b>${esc(p.name || p.symbol)}</b> <span class="muted">${esc(p.symbol)}</span></p>`
        : `<label class="field"><span>Wertpapier</span><div class="search-box"><input id="plSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. MSCI World" autocomplete="off"><div class="search-results" id="plTreffer"></div></div></label>
           <p class="muted" id="plGewaehlt">Noch nichts gewählt.</p>`}
      <div class="row2">
        <label class="field"><span>Sparrate in ${cs(base())} (inkl. Gebühr)</span><input id="plBetrag" type="text" inputmode="decimal" value="${p.amount ? inNum(p.amount) : '100'}"></label>
        <label class="field"><span>Rhythmus</span><select id="plRhythmus"><option value="monthly" ${interval === 'monthly' ? 'selected' : ''}>monatlich</option><option value="weekly" ${interval === 'weekly' ? 'selected' : ''}>wöchentlich</option>${kann('sparfein') ? `<option value="takt" ${interval === 'takt' ? 'selected' : ''}>eigener Takt</option>` : ''}</select></label>
        <label class="field" id="plTagFeld"><span id="plTagText">Tag</span><select id="plTag"></select></label>
        <div class="field" id="plTaktFeld" style="display:none"><span>Kaufen alle</span><div style="display:flex;gap:6px">
          <input id="plTakt" type="text" inputmode="decimal" aria-label="Abstand der Käufe" style="min-width:0;flex:1" value="${inNum(p.takt ? taktTeile(p.takt)[0] : 2.5)}">
          <select id="plEinheit" aria-label="Einheit" style="width:auto">${Object.entries(TAKT_NAME).map(([e, n]) => `<option value="${e}" ${e === (p.takt ? taktTeile(p.takt)[1] : 'h') ? 'selected' : ''}>${n[1]}</option>`).join('')}</select></div></div>
      </div>
      <p id="plKosten" style="font-size:12.5px;margin:0 0 10px"></p>
      ${kann('spargrenzen') ? '<div id="plGrenzen"></div>' : ''}
      <p class="muted" style="font-size:12px">Gebühr laut deinen Einstellungen: ${money(fee(parseNum(p.amount) || 100))} je Ausführung.</p>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="plSpeichern">${neu ? 'Sparplan anlegen' : 'Speichern'}</button></div>`);
    let symbol = p.symbol || null;
    const taktWert = () => parseNum($('#plTakt').value) * TAKT_STUNDEN[$('#plEinheit').value];
    const taktFehler = () => $('#plRhythmus').value === 'takt' && !(taktWert() >= 0.2499 && taktWert() <= 8784) ? 'Der Takt muss zwischen 15 Minuten und 366 Tagen liegen.' : '';
    /// Was der eigene Takt im Monat kostet – feine Takte lassen sonst unbemerkt viel Gebühr liegen
    const kosten = () => {
      const feld = $('#plKosten'), rate = parseNum($('#plBetrag').value), t = taktWert();
      const an = $('#plRhythmus').value === 'takt';
      feld.style.display = an ? '' : 'none';
      if (!an) return;
      const f = taktFehler();
      if (f || !(rate > 0)) { feld.innerHTML = `<span class="neg">${f || 'Bitte eine Sparrate angeben.'}</span>`; return; }
      // Aktien: rund 8,5 Handelsstunden an 21 Tagen; Krypto rund um die Uhr
      const krypto = /-(USD|EUR)$/.test(symbol || '');
      const n = krypto ? 730.5 / t : t >= 24 ? Math.min(21, 730.5 / t) : 21 * (t >= 8.5 ? 1 : 1 + Math.floor(8.5 / t));
      const g = fee(rate), viel = g / rate > 0.02;
      const jeMonat = n >= 1 ? `Etwa ${nf(0).format(n)} Käufe im Monat: ${money(n * rate)} Sparrate` : `Etwa ${nf(0, 1).format(n * 12)} Käufe im Jahr: ${money(n * 12 * rate)} Sparrate`;
      feld.innerHTML = `${jeMonat}, davon <b class="${viel ? 'neg' : ''}">${money((n >= 1 ? n : n * 12) * g)} Gebühren (${nf(0, 1).format(100 * g / rate)} %)</b>.`
        + (krypto ? '' : ' Gekauft wird nur, solange die Börse offen ist.')
        + (n > 500 ? ' Das Spiel behält 10.000 Buchungen, die ältesten fallen dann weg.' : '');
    };
    const tage = () => {
      const eigen = $('#plRhythmus').value === 'takt';
      $('#plTagFeld').style.display = eigen ? 'none' : '';
      $('#plTaktFeld').style.display = eigen ? '' : 'none';
      kosten();
      const w = $('#plRhythmus').value === 'weekly';
      $('#plTagText').textContent = w ? 'Wochentag' : 'Tag im Monat';
      const wahl = p.interval === $('#plRhythmus').value ? p.day : 1;
      $('#plTag').innerHTML = (w ? [1, 2, 3, 4, 5] : Array.from({ length: 28 }, (_, i) => i + 1))
        .map(t => `<option value="${t}" ${t === wahl ? 'selected' : ''}>${w ? WOCHENTAG[t] : t + '.'}</option>`).join('');
    };
    $('#plRhythmus').onchange = tage; tage();
    $('#plTakt').oninput = $('#plEinheit').onchange = $('#plBetrag').oninput = kosten;
    const taktFeld = () => ($('#plRhythmus').value === 'takt' ? { takt: taktWert() } : {});
    const grenzen = $('#plGrenzen') ? window.sparGrenzen($('#plGrenzen'), p, () => ({
      symbol, amount: parseNum($('#plBetrag').value), interval: $('#plRhythmus').value, day: +$('#plTag').value, ...taktFeld(), fehler: taktFehler() })) : null;
    if (!p.symbol) {
      let timer;
      $('#plSuche').oninput = e => {
        clearTimeout(timer);
        const q = e.target.value.trim();
        if (!q) { $('#plTreffer').innerHTML = ''; return; }
        timer = setTimeout(async () => {
          try {
            const r = await api.get('/api/search?q=' + encodeURIComponent(q));
            $('#plTreffer').innerHTML = r.length ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('') : '<div class="sr muted">Nichts gefunden</div>';
            $$('#plTreffer .sr[data-s]').forEach(el => el.onclick = () => {
              symbol = el.dataset.s;
              $('#plGewaehlt').innerHTML = `Gewählt: <b>${esc(el.dataset.n)}</b> <span class="muted">${esc(symbol)}</span>`;
              $('#plTreffer').innerHTML = ''; $('#plSuche').value = '';
              kosten();
            });
          } catch (err) { $('#plTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
        }, 280);
      };
    }
    $('#plSpeichern').onclick = async () => {
      if (!symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      if (taktFehler()) { toast('Takt prüfen', taktFehler(), 'err'); return; }
      const g = grenzen?.werte();
      if (g?.fehler) { toast('Grenzen prüfen', g.fehler, 'err'); return; }
      try {
        const r = await api.post('/api/sparplan', { ...g, ...taktFeld(), id: p.id, symbol, amount: parseNum($('#plBetrag').value), interval: $('#plRhythmus').value, day: +$('#plTag').value, active: p.active ?? true });
        closeModal();
        toast(neu ? 'Sparplan angelegt' : 'Sparplan gespeichert', 'Nächste Ausführung: ' + dt(r.next), 'ok');
        await refresh();
        if (neu && view !== 'plans') setView('plans');
      } catch (e) { toast('Fehler', e.message, 'err'); }
    };
  }
  window.sparplanDialog = sparplanDialog;
  $('#newPlanBtn').onclick = () => sparplanDialog();

  /* ───────── Rangliste ───────── */
  let zeitraum = 'gesamt', rangZuletzt = 0, gruppenZuletzt = 0;
  const ZEIT = { woche: 'der letzten 7 Tage', monat: 'der letzten 30 Tage', gesamt: 'seit Spielbeginn' };
  async function rangliste(erzwingen) {
    if (!erzwingen && Date.now() - rangZuletzt < 30000) return;
    rangZuletzt = Date.now();
    let r;
    try { r = await api.get('/api/rangliste?zeitraum=' + zeitraum); } catch (e) { $('#rankInfo').textContent = e.message; return; }
    $('#rankInfo').innerHTML = (r.dabei
      ? `Du bist auf <b>Platz ${r.meinRang} von ${r.anzahl}</b> (Rendite ${ZEIT[r.zeitraum]}, bereinigt um Ein- und Auszahlungen).`
      : `Du erscheinst nicht in der öffentlichen Rangliste${r.mein ? ` – deine Rendite ${ZEIT[r.zeitraum]}: <b class="${cls(r.mein.pct)}">${pct(r.mein.pct)}</b>` : ''}.
         <button class="btn small" id="rankJoin">Mitmachen</button>`)
      + ' Aktualisiert alle 5 Minuten.';
    $('#rankTable').innerHTML = r.liste.length
      ? `<tr><th class="r">Platz</th><th>Spieler</th><th class="r">Rendite</th><th class="r">Gewinn</th><th>Dabei seit</th></tr>` + r.liste.map(x => `<tr class="${x.ich ? 'ich' : ''}">
          <td class="r">${x.rang <= 3 ? ['🥇', '🥈', '🥉'][x.rang - 1] : x.rang}</td><td>${esc(x.name)}${x.ich ? ' <span class="muted">(du)</span>' : ''}</td>
          <td class="r ${cls(x.pct)}"><b>${pct(x.pct)}</b></td><td class="r ${cls(x.gewinn)}">${signed(x.gewinn)}</td><td>${dt(x.seit, false)}</td></tr>`).join('')
      : `<tr class="empty-row"><td colspan="5">Noch niemand in der Rangliste – sei der Erste!</td></tr>`;
    const knopf = $('#rankJoin');
    if (knopf) knopf.onclick = async () => {
      try { await api.post('/api/settings', { ranking: true }); toast('Du bist jetzt in der Rangliste', 'Spielername änderbar unter ⚙ Einstellungen', 'ok'); await refresh(); rangliste(true); }
      catch (e) { toast('Fehler', e.message, 'err'); }
    };
  }
  $$('#rankRange button').forEach(b => b.onclick = () => {
    zeitraum = b.dataset.z;
    $$('#rankRange button').forEach(x => x.classList.toggle('on', x === b));
    rangliste(true);
  });

  /* ───────── Gruppen ───────── */
  let gruppenDaten = null;
  const offen = new Set(JSON.parse(localStorage.getItem('boerse-gruppen-offen') || '[]'));
  async function gruppen(erzwingen) {
    if (!erzwingen && Date.now() - gruppenZuletzt < 30000) return;
    gruppenZuletzt = Date.now();
    try { gruppenDaten = await api.get('/api/gruppen'); } catch (e) { $('#myGroups').innerHTML = `<p class="neg">${esc(e.message)}</p>`; return; }
    const { meine, offen: liste } = gruppenDaten;
    $('#myGroups').innerHTML = meine.length ? meine.map(g => {
      const ich = g.mitglieder.find(m => m.ich);
      return `<details class="gruppe" data-id="${esc(g.id)}" ${offen.has(g.id) ? 'open' : ''}>
        <summary><b>${esc(g.name)}</b> <span class="muted">· ${g.mitglieder.length} Mitglied${g.mitglieder.length === 1 ? '' : 'er'}${g.ende ? (g.beendet ? ' · beendet am ' : ' · bis ') + dt(g.ende, false) : ''}${g.offen ? '' : ' · geschlossen'}</span>
          ${ich ? `<span class="platz">Platz ${ich.rang} · <span class="${cls(ich.pct)}">${pct(ich.pct)}</span></span>` : ''}</summary>
        ${g.beschreibung ? `<p class="muted">${esc(g.beschreibung)}</p>` : ''}
        <div class="gruppe-info">
          <span>Einladungscode: <code class="code">${esc(g.code)}</code> <button class="btn small ghost" data-act="kopieren">Kopieren</button></span>
          <span class="muted">Wertung: ${g.wertung === 'gesamt' ? 'Rendite seit Spielbeginn' : 'Rendite seit Beitritt'}</span>
        </div>
        <div class="table-wrap"><table class="tbl"><tr><th class="r">Platz</th><th>Spieler</th><th class="r">Rendite</th><th class="r">Gewinn</th><th>Beigetreten</th>${g.gruender ? '<th></th>' : ''}</tr>
          ${g.mitglieder.map(m => `<tr class="${m.ich ? 'ich' : ''}"><td class="r">${m.rang <= 3 ? ['🥇', '🥈', '🥉'][m.rang - 1] : m.rang}</td>
            <td>${esc(m.name)}${m.gruender ? ' <span class="tag gruender">Gründer</span>' : ''}${m.ich ? ' <span class="muted">(du)</span>' : ''}${m.aktiv ? '' : ' <span class="muted">(kein Spiel)</span>'}</td>
            <td class="r ${cls(m.pct)}"><b>${pct(m.pct)}</b></td><td class="r ${cls(m.gewinn)}">${signed(m.gewinn)}</td><td>${dt(m.beigetreten, false)}</td>
            ${g.gruender ? `<td>${m.ich ? '' : `<button class="btn small ghost" data-act="entfernen" data-m="${esc(m.id)}" data-n="${esc(m.name)}">Entfernen</button>`}</td>` : ''}</tr>`).join('')}
        </table></div>
        <div class="btns links">
          ${g.gruender ? '<button class="btn small ghost" data-act="einstellungen">⚙ Einstellungen</button>' : ''}
          <button class="btn small danger" data-act="verlassen">Gruppe verlassen</button>
        </div>
      </details>`;
    }).join('') : '<p class="muted">Du bist noch in keiner Gruppe. Gründe eine und schick den Code an Freunde – oder tritt unten einer Gruppe bei.</p>';
    $$('#myGroups details').forEach(d => d.ontoggle = () => {
      d.open ? offen.add(d.dataset.id) : offen.delete(d.dataset.id);
      localStorage.setItem('boerse-gruppen-offen', JSON.stringify([...offen]));
    });
    $$('#myGroups [data-act]').forEach(b => b.onclick = () => gruppenAktion(b, meine.find(g => g.id === b.closest('details').dataset.id)));
    $('#openGroups').innerHTML = liste.length
      ? `<tr><th>Gruppe</th><th class="r">Mitglieder</th><th>Wertung</th><th>Ende</th><th></th></tr>` + liste.map(g => `<tr>
          <td><div class="name">${esc(g.name)}</div>${g.beschreibung ? `<div class="sub">${esc(g.beschreibung)}</div>` : ''}</td>
          <td class="r">${g.anzahl}</td><td>${g.wertung === 'gesamt' ? 'seit Spielbeginn' : 'seit Beitritt'}</td><td>${g.ende ? dt(g.ende, false) : 'offen'}</td>
          <td><button class="btn small" data-join="${esc(g.id)}">Beitreten</button></td></tr>`).join('')
      : '<tr class="empty-row"><td colspan="5">Gerade keine öffentlich auffindbaren Gruppen.</td></tr>';
    $$('#openGroups [data-join]').forEach(b => b.onclick = () => beitreten({ id: b.dataset.join }));
  }

  async function gruppenAktion(b, g) {
    try {
      switch (b.dataset.act) {
        case 'kopieren':
          await navigator.clipboard?.writeText(g.code).catch(() => { });
          toast('Code kopiert', `${g.code} – schick ihn an deine Freunde`, 'ok');
          return;
        case 'entfernen':
          if (!await fragen(`${b.dataset.n} aus der Gruppe entfernen?`)) return;
          await api.post('/api/gruppe/entfernen', { id: g.id, mitglied: b.dataset.m });
          toast('Mitglied entfernt', b.dataset.n, 'ok');
          break;
        case 'verlassen':
          if (!await fragen(g.gruender && g.mitglieder.length > 1
            ? `„${g.name}“ verlassen? Das am längsten dabei gewesene Mitglied wird neuer Gründer.`
            : g.mitglieder.length === 1 ? `„${g.name}“ verlassen? Du bist das letzte Mitglied – die Gruppe wird gelöscht.` : `„${g.name}“ verlassen?`)) return;
          await api.post('/api/gruppe/verlassen', { id: g.id });
          toast('Gruppe verlassen', g.name, 'ok');
          break;
        case 'einstellungen':
          gruppenDialog(g);
          return;
      }
      gruppen(true);
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  const datumWert = ts => ts ? new Date(ts * 1000 - new Date(ts * 1000).getTimezoneOffset() * 60000).toISOString().slice(0, 10) : '';
  function gruppenDialog(g = null) {
    const neu = !g;
    g ||= { name: '', beschreibung: '', offen: true, auffindbar: false, wertung: 'beitritt', ende: null };
    modal(`<h2>${neu ? 'Gruppe gründen' : 'Gruppe: Einstellungen'}</h2>
      <label class="field"><span>Name</span><input id="grName" type="text" maxlength="40" value="${esc(g.name)}" placeholder="z. B. Börsen-Stammtisch"></label>
      <label class="field"><span>Beschreibung (optional)</span><input id="grText" type="text" maxlength="300" value="${esc(g.beschreibung)}" placeholder="z. B. Wer schafft bis Weihnachten die meiste Rendite?"></label>
      <div class="row2">
        <label class="field"><span>Wertung</span><select id="grWertung">
          <option value="beitritt" ${g.wertung === 'beitritt' ? 'selected' : ''}>Rendite seit Beitritt (fair für Nachzügler)</option>
          <option value="gesamt" ${g.wertung === 'gesamt' ? 'selected' : ''}>Rendite seit Spielbeginn</option></select></label>
        <label class="field"><span>Ende (optional)</span><input id="grEnde" type="date" value="${datumWert(g.ende)}"></label>
      </div>
      <label class="check"><input type="checkbox" id="grOffen" ${g.offen ? 'checked' : ''}> Neue Mitglieder dürfen beitreten – auch nachträglich</label><br>
      <label class="check"><input type="checkbox" id="grAuffindbar" ${g.auffindbar ? 'checked' : ''}> Unter „Offene Gruppen“ für alle sichtbar (sonst nur mit Einladungscode)</label>
      ${neu ? '' : `<h3>Einladungscode</h3><p><code class="code">${esc(g.code)}</code> <button class="btn small ghost" id="grCode">Neuen Code erzeugen</button>
        <span class="muted" style="font-size:12px">Der alte Code gilt dann nicht mehr.</span></p>`}
      <div class="btns" style="justify-content:space-between">
        ${neu ? '<span></span>' : '<button class="btn danger" id="grLoeschen">Gruppe löschen</button>'}
        <span><button class="btn ghost" data-close>Abbrechen</button> <button class="btn" id="grSpeichern">${neu ? 'Gründen' : 'Speichern'}</button></span></div>`);
    $('#grSpeichern').onclick = async () => {
      const ende = $('#grEnde').value ? new Date($('#grEnde').value + 'T23:59:59').getTime() / 1000 : null;
      const daten = { id: g.id, name: $('#grName').value, beschreibung: $('#grText').value, wertung: $('#grWertung').value, ende, offen: $('#grOffen').checked, auffindbar: $('#grAuffindbar').checked };
      try {
        if (neu) {
          const r = await api.post('/api/gruppe/neu', daten);
          offen.add(r.id); localStorage.setItem('boerse-gruppen-offen', JSON.stringify([...offen]));
          toast('Gruppe gegründet', `Einladungscode: ${r.code}`, 'ok');
        } else {
          await api.post('/api/gruppe/einstellungen', daten);
          toast('Gruppe gespeichert', daten.name, 'ok');
        }
        closeModal(); gruppen(true);
      } catch (e) { toast('Fehler', e.message, 'err'); }
    };
    if (!neu) {
      $('#grCode').onclick = async () => {
        try { const r = await api.post('/api/gruppe/code', { id: g.id }); g.code = r.code; toast('Neuer Code', r.code, 'ok'); closeModal(); gruppen(true); }
        catch (e) { toast('Fehler', e.message, 'err'); }
      };
      $('#grLoeschen').onclick = async () => {
        if (!await fragen(`Gruppe „${g.name}“ für alle Mitglieder löschen?`)) return;
        try { await api.post('/api/gruppe/loeschen', { id: g.id }); toast('Gruppe gelöscht', g.name, 'ok'); closeModal(); gruppen(true); }
        catch (e) { toast('Fehler', e.message, 'err'); }
      };
    }
  }
  $('#newGroupBtn').onclick = () => gruppenDialog();

  async function beitreten(daten) {
    try {
      const r = await api.post('/api/gruppe/beitreten', daten);
      offen.add(r.id); localStorage.setItem('boerse-gruppen-offen', JSON.stringify([...offen]));
      toast('Beigetreten', r.name, 'ok');
      $('#joinCode').value = '';
      gruppen(true);
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }
  $('#joinBtn').onclick = () => {
    const code = $('#joinCode').value.trim();
    if (!code) { toast('Bitte Einladungscode eingeben', '', 'err'); return; }
    beitreten({ code });
  };
  $('#joinCode').onkeydown = e => { if (e.key === 'Enter') $('#joinBtn').click(); };

  /* ───────── Einstieg aus app.js ───────── */
  window.extrasAnzeigen = v => {
    if (!S?.initialized) return;
    if (v === 'overview') aufteilung();
    else if (v === 'tx') dividenden();
    else if (v === 'plans') plaene();
    else if (v === 'rank') { rangliste(); gruppen(); }
  };
})();
