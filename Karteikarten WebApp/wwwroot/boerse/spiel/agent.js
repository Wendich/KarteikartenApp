'use strict';
/* Börsenspiel – Reiter „KI-Agent“: Agenten einpegeln, Vorschläge bestätigen, Tagebuch lesen.
   Gegenstück zu Services/Boerse/BoersenSpielAgent.cs.
   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, px, qf, pct, cls, dt, inNum, parseNum,
   modal, closeModal, toast, refresh, setView, view, openSymbol, base, cs, fee, S). */
(() => {
  const ART = { ask: 'Nur vorschlagen', auto: 'Selbst handeln' };
  const LOGFARBE = { buy: 'pos', sell: '', ask: '', skip: 'muted', info: 'muted' };
  const LOGNAME = { buy: 'Kauf', sell: 'Verkauf', ask: 'Vorschlag', skip: 'Übersprungen', info: 'Hinweis' };

  const kurs = a => S.quotes?.[a.symbol]?.priceBase ?? null;
  const einstand = a => (a.heldQty > 1e-9 ? a.heldCost / a.heldQty : null);

  /* Die drei Schwellen als Kurse – genau wie sie der Server rechnet (AgentSchwelle). */
  function schwellen(a) {
    const ein = einstand(a);
    const bezug = a.heldQty > 1e-9 && a.lastBuyPrice ? a.lastBuyPrice : a.refPrice;
    return {
      bezug,
      kauf: bezug > 0 ? bezug * (1 - a.buyDropPct / 100) : null,
      gewinn: ein != null ? ein * (1 + a.takeProfitPct / 100) : null,
      verlust: ein != null && a.stopLossPct > 0 ? ein * (1 - a.stopLossPct / 100) : null,
      ein,
    };
  }

  /* Wie weit ist der Kurs noch von der nächsten Schwelle entfernt? */
  function naechstes(a) {
    const k = kurs(a), s = schwellen(a);
    if (k == null) return { text: 'Kurs gerade nicht verfügbar', cls: 'muted' };
    if (!a.active) return { text: 'pausiert', cls: 'muted' };
    if (a.openOrders?.length) return { text: 'eigene Order offen – wartet auf die Börsenöffnung', cls: '' };
    if (a.pending?.length) return { text: 'wartet auf deine Entscheidung', cls: '' };
    if (s.gewinn != null && k >= s.gewinn) return { text: 'Gewinnmitnahme fällig', cls: 'pos' };
    if (s.verlust != null && k <= s.verlust) return { text: 'Verlustgrenze fällig', cls: 'neg' };
    if (s.kauf != null && k <= s.kauf && a.steps < a.maxSteps) return { text: 'Kauf fällig', cls: 'pos' };
    const weit = [];
    if (s.kauf != null && a.steps < a.maxSteps) weit.push(['Kauf bei ' + px(s.kauf, base()), (k - s.kauf) / k * 100]);
    if (s.gewinn != null) weit.push(['Verkauf bei ' + px(s.gewinn, base()), (s.gewinn - k) / k * 100]);
    if (s.verlust != null) weit.push(['Notverkauf bei ' + px(s.verlust, base()), (k - s.verlust) / k * 100]);
    if (!weit.length) return { text: a.steps >= a.maxSteps ? 'alle Stufen gezogen – wartet auf den Verkauf' : 'wartet', cls: 'muted' };
    weit.sort((x, y) => x[1] - y[1]);
    return { text: `${weit[0][0]} – noch ${nf(1, 1).format(Math.abs(weit[0][1]))} %`, cls: '' };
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
        <div class="vorschlag-text">${esc(v.reason)}</div>
        <div class="vorschlag-zahlen">
          <span>Kurs beim Vorschlag <b>${px(v.price, base())}</b></span>
          <span>Stück <b>${qf(v.qty)}</b></span>
          ${kauf ? `<span>Einsatz <b>${money(v.amount)}</b> <span class="muted">(inkl. ${money(fee(v.amount))} Gebühr)</span></span>` : ''}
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
      ? `<tr><th>Wertpapier</th><th class="r">Kurs</th><th class="r">Bezug</th><th>Schwellen</th><th class="r">Bestand</th>
         <th class="r">Runden</th><th>Betriebsart</th><th>Nächstes</th><th></th></tr>`
      + liste.map(a => {
        const s = schwellen(a), k = kurs(a), n = naechstes(a), ein = s.ein;
        return `<tr data-id="${esc(a.id)}" class="${a.active ? '' : 'aus'}">
          <td class="click-sym" data-s="${esc(a.symbol)}" style="cursor:pointer"><div class="name">${esc(a.name)}</div><div class="sub">${esc(a.symbol)}</div></td>
          <td class="r">${k == null ? '–' : px(k, w)}</td>
          <td class="r">${px(a.refPrice, w)}<div class="sub">${dt(a.refAt, false)}</div></td>
          <td class="schwellen">
            <div>Kauf <b>${s.kauf == null ? '–' : px(s.kauf, w)}</b> <span class="muted">(−${nf(1, 2).format(a.buyDropPct)} %)</span></div>
            <div>Gewinn <b>${s.gewinn == null ? '–' : px(s.gewinn, w)}</b> <span class="muted">(+${nf(1, 2).format(a.takeProfitPct)} %)</span></div>
            <div>${a.stopLossPct > 0 ? `Verlust <b>${s.verlust == null ? '–' : px(s.verlust, w)}</b> <span class="muted">(−${nf(1, 2).format(a.stopLossPct)} %)</span>` : '<span class="muted">Verlustgrenze aus</span>'}</div>
          </td>
          <td class="r">${a.heldQty > 1e-9 ? `${qf(a.heldQty)}<div class="sub">Einstand ${px(ein, w)}</div>` : '<span class="muted">leer</span>'}
            <div class="sub">Stufe ${a.steps} von ${a.maxSteps}</div></td>
          <td class="r"><span class="${cls(a.realized)}">${signed(a.realized)}</span><div class="sub">${a.buys} Käufe, ${a.sells} Verkäufe</div></td>
          <td>${esc(ART[a.mode] || a.mode)}<div class="sub">${money(a.amount)} je Stufe</div></td>
          <td class="${n.cls}">${esc(n.text)}</td>
          <td><div class="acts">
            <button class="btn small ghost" data-act="toggle">${a.active ? 'Pausieren' : 'Fortsetzen'}</button>
            <button class="btn small ghost" data-act="pegeln" title="Bezugskurs auf den aktuellen Kurs setzen">Neu einpegeln</button>
            <button class="btn small ghost" data-act="edit">Ändern</button>
            <button class="btn small danger" data-act="del">Löschen</button></div></td></tr>`;
      }).join('')
      : `<tr class="empty-row"><td colspan="9">Noch kein Agent. Lege einen an – z. B. auf einen MSCI-World-ETF:
           kaufen bei −3 %, verkaufen bei +6 %, Notverkauf bei −10 %, 100 ${esc(cs(w))} je Stufe, erst einmal nur vorschlagen lassen.</td></tr>`;
    $$('#agentTable td.click-sym').forEach(td => td.onclick = () => openSymbol(td.dataset.s));
    $$('#agentTable tr[data-id]').forEach(tr => {
      const a = liste.find(x => x.id === tr.dataset.id);
      tr.querySelectorAll('[data-act]').forEach(b => b.onclick = async () => {
        try {
          if (b.dataset.act === 'edit') { agentDialog(a); return; }
          if (b.dataset.act === 'del') {
            if (!confirm(`Agent für „${a.name}“ löschen? Gekaufte Stücke bleiben in deinem Depot.`)) return;
            await api.post('/api/agent/loeschen', { id: a.id });
            toast('Agent gelöscht', a.name, 'ok');
          } else if (b.dataset.act === 'pegeln') {
            const r = await api.post('/api/agent/pegeln', { id: a.id });
            toast('Neu eingepegelt', `Bezugskurs ${px(r.refPrice, base())}`, 'ok');
          } else {
            await api.post('/api/agent', { ...felder(a), id: a.id, active: !a.active });
            toast(a.active ? 'Agent pausiert' : 'Agent fortgesetzt', a.name, 'ok');
          }
          await refresh();
        } catch (e) { toast('Fehler', e.message, 'err'); }
      });
    });
  }

  const felder = a => ({
    amount: a.amount, buyDropPct: a.buyDropPct, takeProfitPct: a.takeProfitPct,
    stopLossPct: a.stopLossPct, maxSteps: a.maxSteps, mode: a.mode,
  });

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

  /* ───────── Anlegen und Ändern ───────── */
  function agentDialog(a = {}) {
    const neu = !a.id;
    const w = cs(base());
    modal(`<h2>${neu ? 'Neuer KI-Agent' : 'Agent ändern'}</h2>
      ${a.symbol ? `<p><b>${esc(a.name || a.symbol)}</b> <span class="muted">${esc(a.symbol)}</span></p>`
        : `<label class="field"><span>Wertpapier</span><div class="search-box"><input id="agSuche" type="search" placeholder="Name, Kürzel oder ISIN – z. B. MSCI World" autocomplete="off"><div class="search-results" id="agTreffer"></div></div></label>
           <p class="muted" id="agGewaehlt">Noch nichts gewählt.</p>`}
      <div class="row2">
        <label class="field"><span>Einsatz je Stufe in ${esc(w)} (inkl. Gebühr)</span><input id="agBetrag" type="text" inputmode="decimal" value="${a.amount ? inNum(a.amount) : '100'}"></label>
        <label class="field"><span>Stufen (wie oft nachkaufen)</span><select id="agStufen">${
          Array.from({ length: 10 }, (_, i) => i + 1).map(n => `<option value="${n}" ${n === (a.maxSteps || 3) ? 'selected' : ''}>${n}</option>`).join('')}</select></label>
      </div>
      <div class="row2">
        <label class="field"><span>Kaufschwelle: Kurs fällt um … %</span><div class="input-row"><input id="agKauf" type="text" inputmode="decimal" value="${inNum(a.buyDropPct ?? 3)}"><span class="unit">%</span></div></label>
        <label class="field"><span>Gewinnmitnahme: Kurs steigt um … %</span><div class="input-row"><input id="agGewinn" type="text" inputmode="decimal" value="${inNum(a.takeProfitPct ?? 6)}"><span class="unit">%</span></div></label>
        <label class="field"><span>Verlustgrenze: Kurs fällt um … % (0 = aus)</span><div class="input-row"><input id="agVerlust" type="text" inputmode="decimal" value="${inNum(a.stopLossPct ?? 10)}"><span class="unit">%</span></div></label>
      </div>
      <label class="field"><span>Betriebsart</span>
        <select id="agArt">
          <option value="ask" ${(a.mode || 'ask') === 'ask' ? 'selected' : ''}>Nur vorschlagen – du bestätigst jeden Handel</option>
          <option value="auto" ${a.mode === 'auto' ? 'selected' : ''}>Selbst handeln – ohne Rückfrage</option>
        </select>
        <small class="hint" id="agArtHinweis"></small>
      </label>
      <div class="agent-vorschau" id="agVorschau"></div>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="agSpeichern">${neu ? 'Agent anlegen' : 'Speichern'}</button></div>`);

    let symbol = a.symbol || null, symName = a.name || null, vorschauKurs = neu ? null : a.refPrice;

    const artHinweis = () => {
      $('#agArtHinweis').textContent = $('#agArt').value === 'auto'
        ? 'Der Agent legt die Order selbst an. Prüfe die Schwellen vorher genau.'
        : 'Empfohlen zum Ausprobieren: Der Agent rührt nichts an, sondern legt dir jeden Handel vor.';
    };
    $('#agArt').onchange = artHinweis; artHinweis();

    function vorschau() {
      const b = parseNum($('#agBetrag').value), kp = parseNum($('#agKauf').value),
        gp = parseNum($('#agGewinn').value), vp = parseNum($('#agVerlust').value), st = +$('#agStufen').value;
      if ([b, kp, gp].some(x => isNaN(x) || x <= 0)) { $('#agVorschau').innerHTML = ''; return; }
      const k = vorschauKurs;
      const zeile = (t, v, extra = '') => `<div><span>${t}</span><b>${v}</b> <span class="muted">${extra}</span></div>`;
      $('#agVorschau').innerHTML = `<h3>So würde der Agent arbeiten</h3>`
        + (k ? zeile('Bezugskurs' + (neu ? ' (beim Anlegen der aktuelle Kurs)' : ''), px(k, base())) : '<div class="muted">Bezugskurs wird beim Anlegen auf den aktuellen Kurs gesetzt.</div>')
        + (k ? zeile('Kauft ab', px(k * (1 - kp / 100), base()), `−${nf(1, 2).format(kp)} %`) : '')
        + (k ? zeile('Verkauft ab', px(k * (1 - kp / 100) * (1 + gp / 100), base()), `+${nf(1, 2).format(gp)} % auf den Einstand der 1. Stufe`) : '')
        + (k && vp > 0 ? zeile('Notverkauf ab', px(k * (1 - kp / 100) * (1 - vp / 100), base()), `−${nf(1, 2).format(vp)} % auf den Einstand der 1. Stufe`) : '')
        + zeile('Höchster Einsatz', money(b * st), `${st} Stufen à ${money(b)}`)
        + zeile('Gebühr je Handel', money(fee(b)), 'laut deinen Einstellungen')
        + (b * st > (S.available || 0) ? `<div class="neg">Achtung: Dein verfügbares Guthaben (${money(S.available)}) reicht nicht für alle ${st} Stufen.</div>` : '');
    }
    ['agBetrag', 'agKauf', 'agGewinn', 'agVerlust'].forEach(id => $('#' + id).oninput = vorschau);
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

    $('#agSpeichern').onclick = async () => {
      if (!symbol) { toast('Bitte ein Wertpapier wählen', '', 'err'); return; }
      const art = $('#agArt').value;
      if (neu && art === 'auto' && !confirm('Der Agent handelt dann ohne Rückfrage. Wirklich so anlegen?')) return;
      try {
        const r = await api.post('/api/agent', {
          id: a.id, symbol,
          amount: parseNum($('#agBetrag').value),
          buyDropPct: parseNum($('#agKauf').value),
          takeProfitPct: parseNum($('#agGewinn').value),
          stopLossPct: parseNum($('#agVerlust').value),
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

  window.agentDialog = agentDialog;
  $('#newAgentBtn').onclick = () => agentDialog();

  /* ───────── Einstieg aus app.js ───────── */
  window.agentAnzeigen = v => {
    if (!S?.initialized) return;
    if (v === 'agent') { vorschlaege(); tabelle(); tagebuch(); }
  };
  window.agentBadge = () => {
    const n = (S?.agents || []).reduce((x, a) => x + (a.pending?.length || 0), 0);
    $('#agentCount').textContent = n || '';
  };
})();
