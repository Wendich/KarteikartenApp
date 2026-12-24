'use strict';
/* Börsenspiel – Reiter „KI-Agent“: Sätze schreiben, Vorschläge bestätigen, Tagebuch lesen und den
   Probelauf auf alte Kurse starten.
   Gegenstück zu Services/Boerse/BoersenSpielAgent.cs (Sätze, Motor) und
   Services/Boerse/BoersenSpielProbelauf.cs (Probelauf).
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, qf, pct, cls, dt, inNum, parseNum,
   modal, closeModal, toast, refresh, setView, view, openSymbol, base, cs, fee, nf, signed,
   lineChart, S). */
(() => {
  const ART = { ask: 'Nur vorschlagen', auto: 'Selbst handeln' };
  const LOGFARBE = { buy: 'pos', sell: '', ask: '', skip: 'muted', info: 'muted' };
  const LOGNAME = { buy: 'Kauf', sell: 'Verkauf', ask: 'Vorschlag', skip: 'Übersprungen', info: 'Hinweis' };
  const MASS = {
    tag: 'Tagesveränderung', einstand: 'Einstand', bezug: 'Bezugskurs',
    letzterkauf: 'letzter Kauf', hoch52: '52-Wochen-Hoch', tief52: '52-Wochen-Tief', kurs: 'fester Kurs',
  };

  const quote = a => S.quotes?.[a.symbol] || {};
  const kurs = a => quote(a).priceBase ?? null;
  const einstand = a => (a.heldQty > 1e-9 ? a.heldCost / a.heldQty : null);
  const p2 = x => nf(1, 2).format(x);

  /* ───────── Sätze in Kurse umrechnen – genau wie RegelGrund im Server ─────────
     Wichtig: dieselbe Rechnung, damit in der Tabelle steht, was der Agent wirklich prüft. */
  function regelZiel(a, r) {
    const q = quote(a);
    if (r.mass === 'tag') return { art: 'tag', ziel: r.hoch ? r.wert : -r.wert, ist: q.changePct ?? null };
    if (r.absolut) return { art: 'kurs', bezug: null, ziel: r.wert };
    const fx = q.fx ?? 1;
    const bezug =
      r.mass === 'einstand' ? einstand(a)
      : r.mass === 'bezug' ? (a.refPrice > 0 ? a.refPrice : null)
      : r.mass === 'letzterkauf' ? (a.heldQty > 1e-9 && a.lastBuyPrice ? a.lastBuyPrice : (a.refPrice > 0 ? a.refPrice : null))
      : r.mass === 'hoch52' ? (q.w52h ? q.w52h * fx : null)
      : r.mass === 'tief52' ? (q.w52l ? q.w52l * fx : null)
      : null;
    return { art: 'kurs', bezug, ziel: bezug ? bezug * (1 + (r.hoch ? r.wert : -r.wert) / 100) : null };
  }

  /* Kann dieser Satz gerade überhaupt greifen? */
  function moeglich(a, r) {
    if (!r.aktiv) return false;
    if (r.side === 'sell' && !(a.heldQty > 1e-9)) return false;
    if (r.side === 'buy' && a.steps >= a.maxSteps) return false;
    const z = regelZiel(a, r);
    return z.art === 'tag' ? z.ist != null : z.ziel != null;
  }

  function faellig(a, r) {
    if (!moeglich(a, r)) return false;
    const z = regelZiel(a, r);
    if (z.art === 'tag') return r.hoch ? z.ist >= z.ziel : z.ist <= z.ziel;
    const k = kurs(a);
    return k != null && (r.hoch ? k >= z.ziel : k <= z.ziel);
  }

  /* Wie weit ist der Kurs noch von diesem Satz entfernt (in Prozent)? */
  function abstand(a, r) {
    const z = regelZiel(a, r), k = kurs(a);
    if (z.art === 'tag') return z.ist == null ? null : Math.abs(z.ziel - z.ist);
    if (k == null || z.ziel == null) return null;
    return Math.abs(z.ziel - k) / k * 100;
  }

  /* Eine Zeile „so steht dieser Satz gerade da“ */
  function regelZeile(a, r) {
    const z = regelZiel(a, r);
    const f = faellig(a, r);
    const w = base();
    const ziel = z.art === 'tag'
      ? `${z.ziel >= 0 ? '+' : '−'}${p2(Math.abs(z.ziel))} % am Tag`
      : (z.ziel == null ? 'noch kein Bezug' : px(z.ziel, w));
    const ist = z.art === 'tag' && z.ist != null ? ` <span class="muted">(heute ${pct(z.ist)})</span>` : '';
    return `<div class="regel ${r.side === 'buy' ? 'kauf' : 'verkauf'}${f ? ' faellig' : ''}${moeglich(a, r) ? '' : ' ruht'}">
      <span class="w">${r.side === 'buy' ? 'Kauft' : 'Verkauft'}</span>
      <b>${esc(ziel)}</b>${ist}
      <span class="muted">${esc(MASS[r.mass] || r.mass)}</span>
      ${r.treffer ? `<span class="muted">· ${r.treffer}×</span>` : ''}
      <div class="satz">„${esc(r.satz)}“</div>
    </div>`;
  }

  /* Was steht als Nächstes an? */
  function naechstes(a) {
    const k = kurs(a);
    if (k == null) return { text: 'Kurs gerade nicht verfügbar', cls: 'muted' };
    if (!a.active) return { text: 'pausiert', cls: 'muted' };
    if (a.openOrders?.length) return { text: 'eigene Order offen – wartet auf die Börsenöffnung', cls: '' };
    if (a.pending?.length) return { text: 'wartet auf deine Entscheidung', cls: '' };
    const regeln = a.regeln || [];
    const faellige = regeln.filter(r => faellig(a, r));
    if (faellige.length) {
      const r = faellige.find(x => x.side === 'sell') || faellige[0];
      return { text: (r.side === 'sell' ? 'Verkauf fällig' : 'Kauf fällig') + ' – greift beim nächsten Durchlauf', cls: r.side === 'sell' ? 'pos' : 'pos' };
    }
    const offen = regeln.filter(r => moeglich(a, r)).map(r => [r, abstand(a, r)]).filter(x => x[1] != null);
    if (!offen.length) {
      if (a.steps >= a.maxSteps && !(a.heldQty > 1e-9)) return { text: 'alle Stufen gezogen', cls: 'muted' };
      return { text: a.heldQty > 1e-9 ? 'hält und wartet' : 'wartet auf eine Kaufgelegenheit', cls: 'muted' };
    }
    offen.sort((x, y) => x[1] - y[1]);
    const [r, d] = offen[0];
    const z = regelZiel(a, r);
    const ziel = z.art === 'tag' ? `${z.ziel >= 0 ? '+' : '−'}${p2(Math.abs(z.ziel))} % am Tag` : px(z.ziel, base());
    return { text: `${r.side === 'buy' ? 'Kauf' : 'Verkauf'} bei ${ziel} – noch ${p2(d)} ${z.art === 'tag' ? 'Prozentpunkte' : '%'}`, cls: '' };
  }

  /* ───────── Offene Vorschläge ───────── */
  function vorschlaege() {
    const liste = [];
    for (const a of S.agents || []) for (const v of a.pending || []) liste.push([a, v]);
    $('#agentVorschlaegePanel').classList.toggle('hidden', liste.length === 0);
    if (!liste.length) { $('#agentVorschlaege').innerHTML = ''; return; }
    $('#agentVorschlaege').innerHTML = liste.map(([a, v]) => {
      const kauf = v.side === 'buy';
      const rest = Math.max(0, Math.round((v.until - (S.now || 0)) / 60));
      return `<div class="vorschlag" data-a="${esc(a.id)}" data-v="${esc(v.id)}">
        <div class="vorschlag-kopf">
          <span class="seite ${kauf ? 'pos' : 'neg'}">${kauf ? 'Kaufen' : 'Verkaufen'}</span>
          <b>${esc(a.name)}</b> <span class="muted">${esc(a.symbol)}</span>
          <span class="muted">noch ${rest} min gültig</span>
        </div>
        ${v.satz ? `<div class="vorschlag-satz">Dein Satz: „${esc(v.satz)}“</div>` : ''}
        <div class="vorschlag-text">${esc(v.reason)}</div>
        <div class="vorschlag-zahlen">
          <span>Kurs beim Vorschlag <b>${px(v.price, base())}</b></span>
          <span>Stück <b>${qf(v.qty)}</b></span>
          ${kauf ? `<span>Einsatz <b>${money(v.amount)}</b> <span class="muted">(inkl. ${money(fee(v.amount))} Gebühr)</span></span>`
            : `<span>Anteil <b>${p2(v.anteil ?? 100)} %</b> des eigenen Bestands</span>`}
        </div>
        <div class="btns">
          <button class="btn small ghost" data-act="nein">Verwerfen</button>
          <button class="btn small ${kauf ? 'buy' : 'sell'}" data-act="ja">${kauf ? 'Jetzt kaufen' : 'Jetzt verkaufen'}</button>
        </div>
      </div>`;
    }).join('');
    $$('#agentVorschlaege .vorschlag').forEach(el => el.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
      const ja = b.dataset.act === 'ja';
      if (ja && !confirm('Diesen Vorschlag jetzt zum aktuellen Kurs ausführen?')) return;
      b.disabled = true;
      try {
        const r = await api.post('/api/agent/vorschlag', { id: el.dataset.a, vorschlag: el.dataset.v, ok: ja });
        toast(ja ? 'Ausgeführt' : 'Verworfen', r.note || '', ja ? 'ok' : '');
        await refresh();
      } catch (e) { b.disabled = false; toast('Fehler', e.message, 'err'); }
    }));
  }

  /* ───────── Tabelle der Agenten ───────── */
  function tabelle() {
    const liste = S.agents || [];
    const w = base();
    $('#agentInfo').textContent = liste.length ? `${liste.length} von 10` : '';
    $('#agentTable').innerHTML = liste.length
      ? `<tr><th>Wertpapier</th><th class="r">Kurs</th><th class="r">Bezug</th><th>Seine Sätze</th><th class="r">Bestand</th>
         <th class="r">Runden</th><th>Betriebsart</th><th>Nächstes</th><th></th></tr>`
      + liste.map(a => {
        const k = kurs(a), n = naechstes(a), ein = einstand(a);
        return `<tr data-id="${esc(a.id)}" class="${a.active ? '' : 'aus'}">
          <td class="click-sym" data-s="${esc(a.symbol)}" style="cursor:pointer"><div class="name">${esc(a.name)}</div><div class="sub">${esc(a.symbol)}</div></td>
          <td class="r">${k == null ? '–' : px(k, w)}</td>
          <td class="r">${px(a.refPrice, w)}<div class="sub">${dt(a.refAt, false)}</div></td>
          <td class="regeln">${(a.regeln || []).map(r => regelZeile(a, r)).join('') || '<span class="muted">keine Sätze</span>'}</td>
          <td class="r">${a.heldQty > 1e-9 ? `${qf(a.heldQty)}<div class="sub">Einstand ${px(ein, w)}</div>` : '<span class="muted">leer</span>'}
            <div class="sub">Stufe ${a.steps} von ${a.maxSteps}</div></td>
          <td class="r"><span class="${cls(a.realized)}">${signed(a.realized)}</span><div class="sub">${a.buys} Käufe, ${a.sells} Verkäufe</div></td>
          <td>${esc(ART[a.mode] || a.mode)}<div class="sub">${money(a.amount)} je Stufe</div></td>
          <td class="${n.cls}">${esc(n.text)}</td>
          <td><div class="acts">
            <button class="btn small ghost" data-act="toggle">${a.active ? 'Pausieren' : 'Fortsetzen'}</button>
            <button class="btn small ghost" data-act="probe" title="Diese Sätze auf alte Kurse anwenden">Probelauf</button>
            <button class="btn small ghost" data-act="pegeln" title="Bezugskurs auf den aktuellen Kurs setzen">Neu einpegeln</button>
            <button class="btn small ghost" data-act="edit">Sätze ändern</button>
            <button class="btn small danger" data-act="del">Löschen</button></div></td></tr>`;
      }).join('')
      : `<tr class="empty-row"><td colspan="9">Noch kein Agent. Lege einen an und schreibe ihm Sätze – zum Beispiel:
           „Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt“ und
           „Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt“.</td></tr>`;
    $$('#agentTable td.click-sym').forEach(td => td.onclick = () => openSymbol(td.dataset.s));
    $$('#agentTable tr[data-id]').forEach(tr => {
      const a = liste.find(x => x.id === tr.dataset.id);
      tr.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
        try {
          if (b.dataset.act === 'edit') { agentDialog(a); return; }
          if (b.dataset.act === 'probe') { probeUebernehmen(a); return; }
          if (b.dataset.act === 'del') {
            if (!confirm(`Agent für „${a.name}“ löschen? Gekaufte Stücke bleiben in deinem Depot.`)) return;
            await api.post('/api/agent/loeschen', { id: a.id });
            toast('Agent gelöscht', a.name, 'ok');
          } else if (b.dataset.act === 'pegeln') {
            const r = await api.post('/api/agent/pegeln', { id: a.id });
            toast('Neu eingepegelt', `Bezugskurs ${px(r.refPrice, base())}`, 'ok');
          } else {
            await api.post('/api/agent', { id: a.id, amount: a.amount, maxSteps: a.maxSteps, mode: a.mode, active: !a.active });
            toast(a.active ? 'Agent pausiert' : 'Agent fortgesetzt', a.name, 'ok');
          }
          await refresh();
        } catch (e) { toast('Fehler', e.message, 'err'); }
      });
    });
  }

  /* ───────── Tagebuch ───────── */
  function tagebuch() {
    const zeilen = [];
    for (const a of S.agents || []) for (const l of a.log || []) zeilen.push([a, l]);
    zeilen.sort((x, y) => y[1].ts - x[1].ts);
    $('#agentLogPanel').classList.toggle('hidden', zeilen.length === 0);
    $('#agentLog').innerHTML = zeilen.length
      ? `<tr><th>Zeit</th><th>Wertpapier</th><th>Art</th><th>Was</th></tr>`
      + zeilen.slice(0, 120).map(([a, l]) => `<tr>
          <td>${dt(l.ts)}</td>
          <td><div class="name">${esc(a.name)}</div><div class="sub">${esc(a.symbol)}</div></td>
          <td class="${LOGFARBE[l.kind] || ''}">${esc(LOGNAME[l.kind] || l.kind)}</td>
          <td>${esc(l.text)}</td></tr>`).join('')
      : '';
  }

  /* ───────── Sätze prüfen lassen („So verstehe ich das“) ───────── */
  let pruefLauf = 0;
  async function saetzePruefen(text, ziel) {
    const lauf = ++pruefLauf;
    const zeilen = text.split('\n').map(z => z.trim()).filter(Boolean);
    if (!zeilen.length) { ziel.innerHTML = '<div class="muted">Noch kein Satz geschrieben.</div>'; return []; }
    try {
      const r = await api.post('/api/agent/saetze', { saetze: zeilen });
      if (lauf !== pruefLauf) return [];
      ziel.innerHTML = r.regeln.map(x => x.ok
        ? `<div class="satz-ok"><span class="haken">✓</span><div><b>${esc(x.satz)}</b><div class="muted">${esc(x.klartext)}</div></div></div>`
        : `<div class="satz-fehler"><span class="haken">✗</span><div><b>${esc(x.satz)}</b><div class="neg">${esc(x.fehler)}</div></div></div>`).join('')
        + (r.hinweis ? `<div class="muted" style="margin-top:6px">${esc(r.hinweis)}</div>` : '');
      return r.regeln;
    } catch (e) {
      if (lauf !== pruefLauf) return [];
      ziel.innerHTML = `<div class="neg">${esc(e.message)}</div>`;
      return [];
    }
  }

  const BEISPIELE = [
    'Wenn der Kurs aktuell über 5 Prozent plus steht, verkaufen',
    'Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt',
    'Verkaufen, wenn der Kurs 10 Prozent unter dem Einstand liegt',
    'Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt',
    'Wenn der Kurs heute 4 Prozent minus macht, kaufen',
    'Die Hälfte verkaufen, wenn der Kurs 12 Prozent über dem Einstand liegt',
    'Für 200 Euro kaufen, wenn der Kurs 15 Prozent unter dem Jahreshoch liegt',
    'Verkaufen, wenn der Kurs über 180 liegt',
  ];
  const beispielKnoepfe = id => BEISPIELE.map(b =>
    `<button type="button" class="chip" data-ziel="${id}" data-satz="${esc(b)}">+ ${esc(b)}</button>`).join('');

  function beispieleVerdrahten(wurzel, textfeld, nachher) {
    $$('.chip[data-satz]', wurzel).forEach(b => b.onclick = () => {
      const alt = textfeld.value.trim();
      textfeld.value = (alt ? alt + '\n' : '') + b.dataset.satz;
      nachher();
    });
  }

  /* ───────── Agent anlegen und ändern ───────── */
  function agentDialog(a = {}) {
    const neu = !a.id;
    const w = cs(base());
    const saetze = (a.regeln || []).map(r => r.satz).join('\n');
    modal(`<h2>${neu ? 'Neuer KI-Agent' : 'Sätze und Einstellungen ändern'}</h2>
      ${a.symbol ? `<p><b>${esc(a.name || a.symbol)}</b> <span class="muted">${esc(a.symbol)}</span></p>`
        : `<label class="field"><span>Wertpapier</span><div class="search-box"><input id="agSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. MSCI World" autocomplete="off"><div class="search-results" id="agTreffer"></div></div></label>
           <p class="muted" id="agGewaehlt">Noch nichts gewählt.</p>`}
      <label class="field"><span>Seine Sätze – ein Satz je Zeile</span>
        <textarea id="agSaetze" rows="5" spellcheck="false" placeholder="Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt&#10;Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt">${esc(saetze)}</textarea>
        <small class="hint">Verkaufssätze haben Vorrang. Greifen mehrere Sätze derselben Seite, gilt der oberste.</small>
      </label>
      <div class="chips links" id="agBeispiele">${beispielKnoepfe('agSaetze')}</div>
      <div class="satz-deutung" id="agDeutung"></div>
      <div class="row2">
        <label class="field"><span>Einsatz je Stufe in ${esc(w)} (inkl. Gebühr)</span><input id="agBetrag" type="text" inputmode="decimal" value="${a.amount ? inNum(a.amount) : '100'}"></label>
        <label class="field"><span>Stufen (wie oft nachkaufen)</span><select id="agStufen">${
          Array.from({ length: 10 }, (_, i) => i + 1).map(n => `<option value="${n}" ${n === (a.maxSteps || 3) ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
      </div>
      <label class="field"><span>Betriebsart</span>
        <select id="agArt">
          <option value="ask" ${(a.mode || 'ask') === 'ask' ? 'selected' : ''}>Nur vorschlagen – du bestätigst jeden Handel</option>
          <option value="auto" ${a.mode === 'auto' ? 'selected' : ''}>Selbst handeln – ohne Rückfrage</option>
        </select>
        <small class="hint" id="agArtHinweis"></small>
      </label>
      <div class="agent-vorschau" id="agVorschau"></div>
      <div class="btns">
        <button class="btn ghost" data-close>Abbrechen</button>
        <button class="btn ghost" id="agProbe">Erst im Probelauf testen</button>
        <button class="btn" id="agSpeichern">${neu ? 'Agent anlegen' : 'Speichern'}</button>
      </div>`);

    let symbol = a.symbol || null, symName = a.name || null, vorschauKurs = neu ? null : a.refPrice;

    const artHinweis = () => {
      $('#agArtHinweis').textContent = $('#agArt').value === 'auto'
        ? 'Der Agent legt die Order selbst an. Lies die Sätze vorher genau gegen – am besten nach einem Probelauf.'
        : 'Empfohlen zum Ausprobieren: Der Agent rührt nichts an, sondern legt dir jeden Handel vor.';
    };
    $('#agArt').onchange = artHinweis; artHinweis();

    let timerSatz;
    const deuten = () => {
      clearTimeout(timerSatz);
      timerSatz = setTimeout(() => saetzePruefen($('#agSaetze').value, $('#agDeutung')), 350);
    };
    $('#agSaetze').oninput = deuten;
    deuten();
    beispieleVerdrahten($('#agBeispiele'), $('#agSaetze'), deuten);

    function vorschau() {
      const b = parseNum($('#agBetrag').value), st = +$('#agStufen').value;
      if (isNaN(b) || b <= 0) { $('#agVorschau').innerHTML = ''; return; }
      const zeile = (t, v, extra = '') => `<div><span>${t}</span><b>${v}</b> <span class="muted">${extra}</span></div>`;
      $('#agVorschau').innerHTML = '<h3>Womit der Agent rechnet</h3>'
        + (vorschauKurs ? zeile('Bezugskurs' + (neu ? ' (beim Anlegen der aktuelle Kurs)' : ''), px(vorschauKurs, base()))
          : '<div class="muted">Bezugskurs wird beim Anlegen auf den aktuellen Kurs gesetzt.</div>')
        + zeile('Höchster Einsatz', money(b * st), `${st} Stufen à ${money(b)}`)
        + zeile('Gebühr je Handel', money(fee(b)), 'laut deinen Einstellungen')
        + zeile('Geprüft wird', 'alle 20 Sekunden', 'solange das Spiel läuft')
        + (b * st > (S.available || 0) ? `<div class="neg">Achtung: Dein verfügbares Guthaben (${money(S.available)}) reicht nicht für alle ${st} Stufen.</div>` : '');
    }
    $('#agBetrag').oninput = vorschau;
    $('#agStufen').onchange = vorschau;
    vorschau();

    if (!a.symbol) {
      let timer;
      $('#agSuche').oninput = e => {
        clearTimeout(timer);
        const q = e.target.value.trim();
        if (!q) { $('#agTreffer').innerHTML = ''; return; }
        timer = setTimeout(async () => {
          try {
            const r = await api.get('/api/search?q=' + encodeURIComponent(q));
            $('#agTreffer').innerHTML = r.length
              ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
              : '<div class="sr muted">Nichts gefunden</div>';
            $$('#agTreffer .sr[data-s]').forEach(el => el.onclick = async () => {
              symbol = el.dataset.s; symName = el.dataset.n;
              $('#agGewaehlt').innerHTML = `Gewählt: <b>${esc(symName)}</b> <span class="muted">${esc(symbol)}</span>`;
              $('#agTreffer').innerHTML = ''; $('#agSuche').value = '';
              try { vorschauKurs = (await api.get('/api/quote?s=' + encodeURIComponent(symbol))).priceBase ?? null; } catch { vorschauKurs = null; }
              vorschau();
            });
          } catch (err) { $('#agTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
        }, 280);
      };
    }

    $('#agProbe').onclick = () => {
      const daten = {
        symbol, name: symName, saetze: $('#agSaetze').value,
        amount: parseNum($('#agBetrag').value), maxSteps: +$('#agStufen').value,
      };
      closeModal();
      probeFuellen(daten);
    };

    $('#agSpeichern').onclick = async () => {
      if (!symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const art = $('#agArt').value;
      if (art === 'auto' && !confirm('Der Agent handelt dann ohne Rückfrage nach deinen Sätzen. Wirklich so?')) return;
      try {
        const r = await api.post('/api/agent', {
          id: a.id, symbol,
          saetze: $('#agSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
          amount: parseNum($('#agBetrag').value),
          maxSteps: +$('#agStufen').value,
          mode: art, active: a.active ?? true,
        });
        closeModal();
        toast(neu ? 'Agent angelegt' : 'Agent gespeichert', neu ? 'Eingepegelt bei ' + px(r.refPrice, base()) : symName || '', 'ok');
        await refresh();
        if (neu && view !== 'agent') setView('agent');
      } catch (e) { toast('Fehler', e.message, 'err'); }
    };
  }

  /* ───────── Probelauf auf alte Kurse ─────────
     Der Agent sieht dabei immer nur die Kurse bis zum jeweiligen Zeitpunkt – siehe
     Services/Boerse/BoersenSpielProbelauf.cs. Das Depot bleibt unberührt. */
  const ZEITRAEUME = [
    ['Letztes Jahr', -365, 0, '1d'],
    ['Letzte 5 Jahre', -1826, 0, '1wk'],
    ['Finanzkrise 2008', '2007-10-01', '2009-06-30', '1d'],
    ['Corona-Absturz 2020', '2020-01-02', '2020-12-31', '1d'],
    ['Zinswende 2022', '2022-01-03', '2022-12-30', '1d'],
    ['Letzter Monat (stündlich)', -30, 0, '60m'],
  ];
  const TAGE = t => new Date(Date.now() + t * 86400000).toISOString().slice(0, 10);
  const datum = v => (typeof v === 'number' ? TAGE(v) : v);

  let probeSymbol = null, probeName = null;

  let probeGebaut = false;
  function probeSicherstellen() {
    if (probeGebaut || !S?.initialized) return;
    probeGebaut = true;
    probeAufbauen();
  }

  function probeFuellen(d = {}) {
    probeSicherstellen();
    if (!probeGebaut) { toast('Einen Moment', 'Der Spielstand wird noch geladen.', ''); return; }
    if (d.symbol) { probeSymbol = d.symbol; probeName = d.name || d.symbol; }
    if (d.saetze != null) $('#pbSaetze').value = Array.isArray(d.saetze) ? d.saetze.join('\n') : d.saetze;
    if (d.amount) $('#pbBetrag').value = inNum(d.amount);
    if (d.maxSteps) $('#pbStufen').value = d.maxSteps;
    probeKopf();
    probeDeuten();
    if (view !== 'agent') setView('agent');
    $('#probePanel').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  const probeUebernehmen = a => probeFuellen({
    symbol: a.symbol, name: a.name, saetze: (a.regeln || []).map(r => r.satz),
    amount: a.amount, maxSteps: a.maxSteps,
  });

  function probeKopf() {
    $('#pbGewaehlt').innerHTML = probeSymbol
      ? `Wertpapier: <b>${esc(probeName || probeSymbol)}</b> <span class="muted">${esc(probeSymbol)}</span>`
      : '<span class="muted">Noch kein Wertpapier gewählt.</span>';
  }

  let probeTimer;
  function probeDeuten() {
    clearTimeout(probeTimer);
    probeTimer = setTimeout(() => saetzePruefen($('#pbSaetze').value, $('#pbDeutung')), 350);
  }

  function probeAufbauen() {
    const w = cs(base());
    $('#probeForm').innerHTML = `
      <label class="field"><span>Wertpapier</span><div class="search-box">
        <input id="pbSuche" type="search" placeholder="Name, Kürzel oder ISIN" autocomplete="off">
        <div class="search-results" id="pbTreffer"></div></div></label>
      <p class="muted" id="pbGewaehlt"></p>
      <div class="chips links" id="pbZeitraeume">${ZEITRAEUME.map((z, i) =>
        `<button type="button" class="chip" data-z="${i}">${esc(z[0])}</button>`).join('')}</div>
      <div class="row2">
        <label class="field"><span>Von</span><input id="pbVon" type="date" value="${TAGE(-365)}" max="${TAGE(0)}"></label>
        <label class="field"><span>Bis</span><input id="pbBis" type="date" value="${TAGE(0)}" max="${TAGE(0)}"></label>
        <label class="field"><span>Takt – so oft wird der Agent gefragt</span>
          <select id="pbTakt">
            <option value="5m">alle 5 Minuten (nur die letzten ~55 Tage)</option>
            <option value="15m">alle 15 Minuten (nur die letzten ~55 Tage)</option>
            <option value="60m">jede Stunde (nur die letzten ~2 Jahre)</option>
            <option value="1d" selected>jeden Börsentag zum Schluss</option>
            <option value="1wk">jede Woche</option>
            <option value="1mo">jeden Monat</option>
          </select></label>
      </div>
      <div class="row2">
        <label class="field"><span>Startguthaben in ${esc(w)}</span><input id="pbStart" type="text" inputmode="decimal" value="10.000"></label>
        <label class="field"><span>Einsatz je Stufe in ${esc(w)}</span><input id="pbBetrag" type="text" inputmode="decimal" value="1.000"></label>
        <label class="field"><span>Stufen</span><select id="pbStufen">${
          Array.from({ length: 10 }, (_, i) => i + 1).map(n => `<option value="${n}" ${n === 3 ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
      </div>
      <label class="field"><span>Die Sätze – ein Satz je Zeile</span>
        <textarea id="pbSaetze" rows="4" spellcheck="false">Verkaufen, wenn der Kurs 6 Prozent über meinem Einstand liegt
Verkaufen, wenn der Kurs 10 Prozent unter dem Einstand liegt
Kaufen, wenn der Kurs 3 Prozent unter dem letzten Kauf liegt</textarea></label>
      <div class="chips links" id="pbBeispiele">${beispielKnoepfe('pbSaetze')}</div>
      <div class="satz-deutung" id="pbDeutung"></div>
      <div class="btns"><button class="btn" id="pbStarten">Probelauf starten</button></div>`;

    probeKopf();
    $('#pbSaetze').oninput = probeDeuten;
    probeDeuten();
    beispieleVerdrahten($('#pbBeispiele'), $('#pbSaetze'), probeDeuten);

    $$('#pbZeitraeume .chip').forEach(b => b.onclick = () => {
      const [, von, bis, takt] = ZEITRAEUME[+b.dataset.z];
      $('#pbVon').value = datum(von);
      $('#pbBis').value = datum(bis);
      $('#pbTakt').value = takt;
    });

    let timer;
    $('#pbSuche').oninput = e => {
      clearTimeout(timer);
      const q = e.target.value.trim();
      if (!q) { $('#pbTreffer').innerHTML = ''; return; }
      timer = setTimeout(async () => {
        try {
          const r = await api.get('/api/search?q=' + encodeURIComponent(q));
          $('#pbTreffer').innerHTML = r.length
            ? r.map(x => `<div class="sr" data-s="${esc(x.symbol)}" data-n="${esc(x.name)}"><div><div class="n">${esc(x.name)}</div><div class="muted">${esc(x.symbol)}</div></div><div class="m">${esc(x.type)}</div></div>`).join('')
            : '<div class="sr muted">Nichts gefunden</div>';
          $$('#pbTreffer .sr[data-s]').forEach(el => el.onclick = () => {
            probeSymbol = el.dataset.s; probeName = el.dataset.n;
            $('#pbTreffer').innerHTML = ''; $('#pbSuche').value = '';
            probeKopf();
          });
        } catch (err) { $('#pbTreffer').innerHTML = `<div class="sr neg">${esc(err.message)}</div>`; }
      }, 280);
    };

    $('#pbStarten').onclick = async () => {
      if (!probeSymbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const b = $('#pbStarten');
      b.disabled = true; b.textContent = 'Rechnet …';
      $('#probeErgebnis').innerHTML = '<div class="muted">Der Agent geht den Zeitraum Takt für Takt durch …</div>';
      try {
        const r = await api.post('/api/agent/probelauf', {
          symbol: probeSymbol,
          saetze: $('#pbSaetze').value.split('\n').map(z => z.trim()).filter(Boolean),
          amount: parseNum($('#pbBetrag').value),
          start: parseNum($('#pbStart').value),
          maxSteps: +$('#pbStufen').value,
          von: $('#pbVon').value, bis: $('#pbBis').value, takt: $('#pbTakt').value,
        });
        probeErgebnis(r);
      } catch (e) {
        $('#probeErgebnis').innerHTML = `<div class="neg">${esc(e.message)}</div>`;
      } finally { b.disabled = false; b.textContent = 'Probelauf starten'; }
    };
  }

  function probeErgebnis(r) {
    const w = r.currency;
    const karte = (t, v, sub = '') => `<div class="probe-karte"><div class="t">${t}</div><div class="v">${v}</div><div class="sub">${sub}</div></div>`;
    const besser = r.rendite - r.haltenRendite;
    $('#probeErgebnis').innerHTML = `
      <div class="probe-kopf">
        <h3>${esc(r.name)} <span class="muted">${esc(r.symbol)}</span></h3>
        <div class="muted">${dt(r.von, false)} bis ${dt(r.bis, false)} · Takt ${esc(r.takt)} · ${nf(0).format(r.schritte)} Abfragen</div>
      </div>
      <div class="probe-karten">
        ${karte('Endwert', money(r.endwert, w), `Start ${money(r.start, w)}`)}
        ${karte('Mit deinen Sätzen', `<span class="${cls(r.rendite)}">${pct(r.rendite)}</span>`, signed(r.endwert - r.start))}
        ${karte('Nur halten', `<span class="${cls(r.haltenRendite)}">${pct(r.haltenRendite)}</span>`, `Kurs selbst ${pct(r.kursRendite)}`)}
        ${karte('Unterschied', `<span class="${cls(besser)}">${pct(besser)}</span>`, besser >= 0 ? 'die Sätze waren besser' : 'einfach halten war besser')}
        ${karte('Handel', `${r.kaeufe} Käufe / ${r.verkaeufe} Verkäufe`, `Gebühren ${money(r.gebuehren, w)}`)}
        ${karte('Abgeschlossene Runden', `${r.gewinnRunden} von ${r.runden} im Plus`,
          r.runden ? `beste ${signed(r.besteRunde)}, schlechteste ${signed(r.schlechtesteRunde)}` : 'keine Runde beendet')}
        ${karte('Größter Rückschlag', `<span class="neg">−${p2(r.rueckschlag)} %</span>`, 'vom höchsten Depotwert aus')}
        ${karte('Am Ende', r.bestand > 1e-9 ? `${qf(r.bestand)} Stück` : 'nichts im Bestand',
          r.bestand > 1e-9 ? `Wert ${money(r.bestandWert, w)} · Einstand ${px(r.einstand, w)}` : `Geld ${money(r.geld, w)}`)}
      </div>
      <p class="muted hinweis">${esc(r.hinweis)}${r.fx !== 1 ? ` Umgerechnet von ${esc(r.handelswaehrung)} mit dem heutigen Kurs (${nf(2, 4).format(r.fx)}).` : ''}
        ${r.uebersprungen ? ` ${r.uebersprungen} Mal wurde ein Satz übersprungen${r.letzterHinweis ? ': ' + esc(r.letzterHinweis) : ''}.` : ''}</p>
      <div class="chart" id="probeChart"></div>
      <h3 class="probe-h3">Was welcher Satz bewirkt hat</h3>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Satz</th><th>Seite</th><th class="r">Ausgelöst</th><th>So verstanden</th></tr>
        ${r.regeln.map(x => `<tr>
          <td>„${esc(x.satz)}“</td>
          <td class="${x.side === 'buy' ? 'pos' : ''}">${x.side === 'buy' ? 'Kauf' : 'Verkauf'}</td>
          <td class="r">${nf(0).format(x.treffer)}×</td>
          <td class="muted">${esc(x.klartext)}</td></tr>`).join('')}
      </table></div>
      <h3 class="probe-h3">Jeder einzelne Handel${r.handelGekuerzt ? ' <span class="muted">(die ersten 300)</span>' : ''}</h3>
      <div class="table-wrap probe-handel"><table class="tbl">
        <tr><th>Zeitpunkt</th><th>Was</th><th class="r">Kurs</th><th class="r">Stück</th><th class="r">Betrag</th><th class="r">Runde</th><th>Weil</th></tr>
        ${r.handel.length ? r.handel.map(h => `<tr>
          <td>${dt(h.ts, r.taktSchluessel !== '1d' && r.taktSchluessel !== '1wk' && r.taktSchluessel !== '1mo')}</td>
          <td class="${h.side === 'buy' ? 'pos' : ''}">${h.side === 'buy' ? 'Kauf' + (h.step ? ' (Stufe ' + h.step + ')' : '') : 'Verkauf'}</td>
          <td class="r">${px(h.price, w)}</td>
          <td class="r">${qf(h.qty)}</td>
          <td class="r">${money(h.amount, w)}<div class="sub">Gebühr ${money(h.fee, w)}</div></td>
          <td class="r">${h.round == null ? '–' : `<span class="${cls(h.round)}">${signed(h.round)}</span>`}</td>
          <td class="muted">${esc(h.reason)}</td></tr>`).join('')
          : '<tr class="empty-row"><td colspan="7">Kein einziger Satz hat in diesem Zeitraum gegriffen.</td></tr>'}
      </table></div>`;

    const el = $('#probeChart');
    if (el) lineChart(el, r.punkte.map(p => [p[0], p[1]]), {
      fmtY: (v, d) => nf(0, Math.min(2, d)).format(v),
      levels: [{ value: r.start, color: '#8b97a6', label: 'Start', dash: '4 4' }],
      empty: 'Keine Kurve',
    });
  }

  /* ───────── Einstieg aus app.js ───────── */
  window.agentDialog = agentDialog;
  window.probelaufFuellen = probeFuellen;
  $('#newAgentBtn').onclick = () => agentDialog();

  window.agentAnzeigen = v => {
    if (!S?.initialized) return;
    if (v === 'agent') { probeSicherstellen(); vorschlaege(); tabelle(); tagebuch(); }
  };
  window.agentBadge = () => {
    const n = (S?.agents || []).reduce((x, a) => x + (a.pending?.length || 0), 0);
    $('#agentCount').textContent = n || '';
  };
})();
