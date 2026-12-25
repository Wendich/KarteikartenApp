'use strict';
/* Börsenspiel – Reiter „Fonds“: das im Schnell-Training antrainierte Kaufverhalten, aufgehoben
   und durchnummeriert.

   Ein Fonds ist eine Aufzeichnung, kein Handelnder: Er besitzt nichts und kauft nichts. Er hält
   fest, welche Wertpapiere zusammen trainiert wurden, welche Einstellung jeder Lerner dabei
   bekam, nach welcher Regel umgeschichtet wurde und was im Prüfteil herauskam. Daraus lassen sich
   mit einem Knopf echte Agenten anlegen – einer je Wertpapier, denn im Spiel gehört jeder Agent
   zu genau einem Papier.

   Gespeichert wird er im Spielstand (Services/Boerse/BoersenSpielFonds.cs), nicht im Browser:
   Ein Training rechnet eine halbe Minute, das darf kein Geräte- oder Browserwechsel wegwerfen.

   Nutzt die Hilfen aus app.js ($, $$, esc, api, money, parseNum, toast, refresh, setView, base,
   cs, nf, dt, kann, signed, S). */
(() => {
  const p1 = x => nf(1, 1).format(x);
  const proz = x => (x >= 0 ? '+' : '') + p1(x) + ' %';
  const klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : 'muted');
  /// Nur aus dem Tagestakt lässt sich ein Agent anlegen – der lernt im Spiel immer auf Tageskerzen.
  const TAKT_AGENT = '1d';

  const liste = () => (Array.isArray(S?.fonds) ? S.fonds : []).slice().sort((a, b) => b.nummer - a.nummer);

  function aufbauen() {
    const el = $('#v-fonds');
    if (!el) return;
    if (!kann('fonds')) {
      el.innerHTML = `<div class="panel"><p class="muted">Dieser Reiter ist erst nach der nächsten
        Auslieferung da.</p></div>`;
      return;
    }
    const f = liste();
    el.innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Fonds</h2>
        <span class="muted">${f.length} aufgehoben</span></div>
      <p class="muted" style="margin:0 0 10px">Ein <b>Fonds</b> ist das Kaufverhalten, das im
        <b>Schnell-Training</b> herausgekommen ist – aufgehoben, durchnummeriert und vergleichbar. Er hält fest,
        welche Wertpapiere zusammen trainiert wurden, welche Einstellung jeder Lerner bekam, nach welcher Regel
        umgeschichtet wurde und was im Prüfteil dabei herauskam.</p>
      <p class="muted" style="margin:0"><b>Ein Fonds handelt nicht.</b> Er besitzt nichts und kauft nichts – er
        ist eine Aufzeichnung. Mit „Agenten anlegen“ wird daraus Wirklichkeit: ein Agent je Wertpapier, und auch
        der macht erst einmal nur Vorschläge.</p>
    </div>
    ${f.length === 0 ? `<div class="panel"><p class="muted">Noch kein Fonds. Geh ins
      <b>Schnell-Training</b>, lass ein Training laufen und drück unten im Ergebnis auf
      <b>„Als Fonds aufheben“</b>.</p>
      <div class="btns"><button class="btn" id="foZumTraining">Zum Schnell-Training</button></div></div>`
      : vergleich(f) + f.map(karte).join('')}`;

    if ($('#foZumTraining')) $('#foZumTraining').onclick = () => setView('training');
    $$('#v-fonds [data-fo-agenten]').forEach(b => b.onclick = () => agentenAnlegen(b.dataset.foAgenten));
    $$('#v-fonds [data-fo-laden]').forEach(b => b.onclick = () => laden(b.dataset.foLaden));
    $$('#v-fonds [data-fo-weg]').forEach(b => b.onclick = () => loeschen(b.dataset.foWeg));
  }

  /* Die Übersicht: Welcher Fonds stand im Prüfteil am besten da? Sortiert nach dem Abstand zum
     Halten, nicht nach dem Ertrag – ein Fonds, der 20 Prozent macht, während sein Korb von allein
     30 Prozent gestiegen ist, hat nichts geleistet. */
  function vergleich(f) {
    if (f.length < 2) return '';
    const mit = f.filter(x => x.pruefung).sort((a, b) =>
      (b.pruefung.ertrag - b.pruefung.haltenErtrag) - (a.pruefung.ertrag - a.pruefung.haltenErtrag));
    if (mit.length < 2) return '';
    return `<div class="panel">
      <div class="panel-head"><h2>Im Vergleich</h2><span class="muted">nach dem Prüfteil</span></div>
      <div class="table-wrap"><table class="tbl">
        <tr><th>Fonds</th><th>Wertpapiere</th><th class="r">Prüfteil</th><th class="r">nur halten</th>
          <th class="r">Unterschied</th><th class="r">Rückschlag</th></tr>
        ${mit.map((x, i) => `<tr${i === 0 ? ' class="gewaehlt"' : ''}>
          <td><b>${esc(x.name)}</b>${i === 0 ? ' ✓' : ''}<br>
            <span class="muted">${esc(x.taktName || x.takt)}${x.umschichtungName
              ? ' · ' + esc(x.umschichtungName) : ''}</span></td>
          <td>${x.papiere.map(q => esc(q.name || q.symbol)).join(', ')}</td>
          <td class="r ${klasse(x.pruefung.ertrag)}">${proz(x.pruefung.ertrag)}</td>
          <td class="r ${klasse(x.pruefung.haltenErtrag)}">${proz(x.pruefung.haltenErtrag)}</td>
          <td class="r ${klasse(x.pruefung.ertrag - x.pruefung.haltenErtrag)}">
            ${proz(x.pruefung.ertrag - x.pruefung.haltenErtrag)}</td>
          <td class="r">${p1(x.pruefung.rueckschlag)} %</td></tr>`).join('')}
      </table></div>
      <small class="hint">Sortiert nach dem <b>Unterschied zum Halten</b>, nicht nach dem Ertrag: Ein Fonds, der
        20 Prozent macht, während seine Papiere von allein 30 Prozent gestiegen sind, hat nichts geleistet.
        Verglichen werden hier Fonds aus verschiedenen Zeiträumen und Takten – schau also auf beides.</small>
    </div>`;
  }

  function karte(f) {
    const pr = f.pruefung;
    const papiere = f.papiere || [];
    const imMarkt = f.einsatz * f.stufen * papiere.length;
    return `<div class="panel">
      <div class="panel-head"><h2>${esc(f.name)}</h2>
        <span class="muted">${f.art === 'korb' ? 'Korb aus ' + papiere.length + ' Wertpapieren' : 'Ein Wertpapier'}
          · Takt ${esc(f.taktName || f.takt)} · angelegt ${dt(f.created, false)}</span></div>

      <p class="muted" style="margin:0 0 10px">${papiere.map(q => `<b>${esc(q.name || q.symbol)}</b>`).join(' · ')}
        <br>Trainiert über ${dt(f.von, false)} bis ${dt(f.bis, false)}
        (${nf(0).format(f.takteLernen)} Takte lernen, ${nf(0).format(f.taktePruefen)} prüfen).</p>

      ${f.umschichtungName ? `<p class="muted" style="margin:0 0 10px"><b>Umschichtung:
        ${esc(f.umschichtungName)}</b> – ${esc(f.umschichtungErklaerung || '')}</p>` : ''}

      ${pr ? `<div class="probe-karten">
        <div class="probe-karte"><div class="t">Prüfteil</div>
          <div class="v ${klasse(pr.ertrag)}">${proz(pr.ertrag)}</div>
          <div class="sub">aus ${money(f.start, f.waehrung)} wurden ${money(pr.endwert, f.waehrung)}</div></div>
        <div class="probe-karte"><div class="t">Nur halten</div>
          <div class="v ${klasse(pr.haltenErtrag)}">${proz(pr.haltenErtrag)}</div>
          <div class="sub">hätte ${money(pr.halten, f.waehrung)} ergeben</div></div>
        <div class="probe-karte"><div class="t">Unterschied</div>
          <div class="v ${klasse(pr.ertrag - pr.haltenErtrag)}">${proz(pr.ertrag - pr.haltenErtrag)}</div>
          <div class="sub">Prozentpunkte – darauf kommt es an</div></div>
        <div class="probe-karte"><div class="t">Größter Rückschlag</div>
          <div class="v">${p1(pr.rueckschlag)} %</div><div class="sub">zwischendurch im Minus</div></div>
        <div class="probe-karte"><div class="t">Handel</div>
          <div class="v">${nf(0).format(pr.kaeufe + pr.verkaeufe)}</div>
          <div class="sub">${pr.kaeufe} Käufe, ${pr.verkaeufe} Verkäufe${pr.umschichtungen
            ? `, ${pr.umschichtungen}× umgeschichtet` : ''}</div></div>
        <div class="probe-karte"><div class="t">Notbremse</div>
          <div class="v">${nf(0).format(pr.notbremsen)}</div>
          <div class="sub">${pr.notbremsen ? 'hat gegriffen' : 'nie nötig'}</div></div>
      </div>` : '<p class="muted">Zu diesem Fonds wurden keine Prüfzahlen mitgegeben.</p>'}

      ${f.lern ? `<p class="muted" style="margin:10px 0 0">Zum Vergleich der <b>Lernteil</b>, auf dem ausgesucht
        wurde: ${proz(f.lern.ertrag)} gegen ${proz(f.lern.haltenErtrag)} beim Halten, Rückschlag
        ${p1(f.lern.rueckschlag)} %. Diese Zahl ist <b>geschönt</b> – auf diesem Abschnitt hat die Auswahl
        gesucht, bis etwas passte.</p>` : ''}

      <div class="table-wrap" style="margin-top:12px"><table class="tbl">
        <tr><th>Wertpapier</th><th>Einstellung des Lerners</th><th class="r">Beitrag</th>
          <th class="r">im Depot</th><th class="r">gemessen</th></tr>
        ${papiere.map(q => `<tr>
          <td><b>${esc(q.name || q.symbol)}</b><br><span class="muted">${esc(q.symbol)}</span></td>
          <td>${q.abgeleitet ? '★ ' : ''}${esc(q.einstellung)}<br>
            <span class="muted">Lernfenster ${nf(0).format(q.lernfenster)} Takte,
            ${nf(0).format(q.episoden)} Durchgänge</span></td>
          <td class="r ${klasse(q.beitrag)}">${q.beitrag ? signed(q.beitrag, v => money(v, f.waehrung)) : '–'}</td>
          <td class="r">${q.haltAnteil ? p1(q.haltAnteil) + ' %' : '–'}</td>
          <td class="r">${q.schwankung ? nf(0).format(q.schwankung) + ' % Schwankung' : '–'}${q.verlustVorschlag
            ? `<br><span class="muted">Notbremse: ${p1(q.verlustVorschlag)} % hätten gepasst</span>` : ''}</td>
          </tr>`).join('')}
      </table></div>

      <p class="muted" style="margin:10px 0 0">Startguthaben ${money(f.start, f.waehrung)},
        ${money(f.einsatz, f.waehrung)} je Stufe und Papier, ${f.stufen} Stufen – höchstens
        ${money(imMarkt, f.waehrung)} im Markt. Notbremse bei ${p1(f.verlust)} % Verlust${
          f.verkaufAnteil < 100 ? `, Verkauf von je ${p1(f.verkaufAnteil)} % des Bestands` : ''}.
        ${f.angelegt ? `<br>Daraus wurden schon <b>${f.angelegt}-mal Agenten angelegt</b>.` : ''}
        ${f.notiz ? `<br><span class="muted">${esc(f.notiz)}</span>` : ''}</p>

      <div class="btns" style="margin-top:14px">
        ${f.takt === TAKT_AGENT
          ? `<button class="btn" data-fo-agenten="${esc(f.id)}">Agenten anlegen (${papiere.length})</button>`
          : ''}
        <button class="btn ghost" data-fo-laden="${esc(f.id)}">Ins Schnell-Training laden</button>
        <button class="btn ghost" data-fo-weg="${esc(f.id)}">Löschen</button>
      </div>
      <small class="hint">${f.takt === TAKT_AGENT
        ? 'Angelegt wird ein Agent je Wertpapier, jeder mit seiner eigenen Einstellung. Sie machen zunächst '
          + '<b>nur Vorschläge</b> – handeln dürfen sie erst, wenn du das im Reiter „KI-Agent“ umstellst.'
        : `Aus dem Takt „${esc(f.taktName || f.takt)}“ lässt sich kein Agent anlegen: Der Agent im laufenden `
          + 'Spiel lernt immer auf Tageskerzen, ein Lernfenster bedeutete dort etwas ganz anderes. Lad den '
          + 'Fonds ins Schnell-Training und rechne ihn mit Tagestakt neu.'}
        ${f.umschichtung && f.umschichtung !== 'getrennt'
          ? '<br><b>Zur Umschichtung:</b> Angelegte Agenten schichten nicht um – jeder bekommt seinen eigenen '
            + 'Einsatz und bleibt dabei. Das entspricht „Jedem sein Topf“. Die gefundene Umschichtung musst du '
            + 'selbst von Hand machen; das Ergebnis oben sagt dir, ob sie sich überhaupt gelohnt hätte.'
          : ''}</small>
    </div>`;
  }

  /* Aus dem Fonds echte Agenten machen: einer je Wertpapier, über den gewöhnlichen Weg
     (/api/agent) – damit für sie dieselben Prüfungen gelten wie für jeden anderen Agenten. */
  async function agentenAnlegen(id) {
    const f = liste().find(x => x.id === id);
    if (!f) return;
    const schon = (S?.agents || []).filter(a => f.papiere.some(q => q.symbol === a.symbol));
    const frage = `Aus ${f.name} werden ${f.papiere.length} Agenten angelegt – einer je Wertpapier.`
      + (schon.length
        ? `\n\nAchtung: Für ${schon.map(a => a.symbol).join(', ')} gibt es schon einen Agenten. Je Wertpapier `
          + 'kann es nur einen geben; diese werden übersprungen.'
        : '')
      + '\n\nSie machen zunächst nur Vorschläge und handeln nichts von allein.';
    if (!confirm(frage)) return;

    let gemacht = 0;
    const fehler = [];
    for (const q of f.papiere) {
      if (schon.some(a => a.symbol === q.symbol)) continue;
      try {
        await api.post('/api/agent', {
          symbol: q.symbol,
          saetze: [f.satz || `Verkaufen, wenn der Kurs ${p1(f.verlust)} Prozent unter dem Einstand liegt`],
          amount: f.einsatz,
          maxSteps: f.stufen,
          verkaufAnteil: f.verkaufAnteil,
          mode: 'ask',
          active: true,
          art: 'q',
          q: { lernfenster: q.lernfenster, episoden: q.episoden, neuAlle: q.neuAlle || 20 },
        });
        gemacht++;
      } catch (e) {
        fehler.push(`${q.name || q.symbol}: ${e.message}`);
      }
    }
    if (gemacht) await api.post('/api/agent/fonds/angelegt', { id: f.id });
    await refresh();
    if (fehler.length) toast(gemacht ? 'Teilweise angelegt' : 'Nicht angelegt', fehler.join(' · '), 'err');
    else toast('Angelegt', `${gemacht} Agent${gemacht === 1 ? '' : 'en'} aus ${f.name} – sie machen Vorschläge`, 'ok');
    if (gemacht) setView('agent');
    else aufbauen();
  }

  /* Den Fonds zurück ins Schnell-Training legen: dieselben Papiere, derselbe Takt, dieselben
     Beträge. Das Formular steht dort, ein zweites hier wäre dieselbe Sache ein zweites Mal. */
  function laden(id) {
    const f = liste().find(x => x.id === id);
    if (!f) return;
    if (!window.trainingFuellen) { toast('Noch nicht bereit', 'Bitte die Seite einmal neu laden.', 'err'); return; }
    window.trainingFuellen(f);
  }

  async function loeschen(id) {
    const f = liste().find(x => x.id === id);
    if (!f) return;
    if (!confirm(`${f.name} löschen? Die Nummer wird nicht wieder vergeben.`)) return;
    try {
      await api.post('/api/agent/fonds/loeschen', { id });
      await refresh();
      toast('Gelöscht', `${f.name} ist weg`, 'ok');
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  window.fondsAnzeigen = v => {
    // Den Reiter gibt es erst, wenn der Server Fonds kennt – sonst stünde da ein Reiter, der nichts
    // speichern kann (wwwroot ist sofort live, der Serverteil erst nach dem Deploy).
    const tab = $('#fondsTab');
    if (tab) tab.style.display = kann('fonds') ? '' : 'none';
    const b = $('#fondsCount');
    if (b) b.textContent = liste().length || '';
    if (v === 'fonds') aufbauen();
  };
})();
