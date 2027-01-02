'use strict';
/* Börsenspiel – Reiter „KI-Team“ (deploy/boerse/kitraining/team.py, gestartet von Services/Boerse/KiTraining.cs): 24 Netze führen ein gemeinsames Depot mit Spielgeld.
   Dazu eigenes Geld beim Team und „Auf Zeitspanne prüfen“ (Services/Boerse/BoersenSpielKiTeam.cs). Alle Zahlen kommen fertig vom Server. Tage sind Kalendertage seit 1970. */
(() => {
  let d = null, mein = null, test = null, testSuche = '', testOrdnung = 'vor', testAlle = false, listen = [], offen = false, uhr = 0, holt = false, fehler = '', suche = '', alleZeigen = false;
  const ziel = () => $('#v-kiteam');
  const rund = x => Math.round((x || 0) * 10) / 10 || 0, z1 = x => nf(1, 1).format(rund(x)), proz = x => `${rund(x) > 0 ? '+' : ''}${z1(x)} %`, punkte = x => `${rund(x) > 0 ? '+' : ''}${z1(x)}`, farbe = x => cls(rund(x));
  const geld = x => money(x, 'EUR'), plus = x => `${x > 0 ? '+' : ''}${geld(x)}`, tag = x => new Date(x * 864e5).toLocaleDateString('de-DE', { timeZone: 'UTC' });
  const REGION = { US: 'USA', EU: 'Europa' };
  const wuchs = (e, n) => (e.kurve.length ? (e.kurve.at(-1)[n] / e.start - 1) * 100 : 0);

  /* Zwei Linien auf einer Achse, beide in Euro */
  function bild(e) {
    const k = e.kurve, W = 900, H = 240, L = 62, U = 22, alle = k.flatMap(p => [p[1], p[2]]), lo = Math.min(...alle), hi = Math.max(...alle), sp = hi - lo || 1;
    const x = i => L + i * (W - L - 8) / Math.max(1, k.length - 1), y = v => 8 + (hi - v) * (H - U - 16) / sp;
    const linie = (n, f, strich) => `<polyline fill="none" stroke="${f}" stroke-width="2" ${strich ? 'stroke-dasharray="6 4"' : ''} points="${k.map((p, i) => `${x(i).toFixed(1)},${y(p[n]).toFixed(1)}`).join(' ')}"/>`;
    const achse = v => `<line x1="${L}" x2="${W - 8}" y1="${y(v)}" y2="${y(v)}" stroke="currentColor" opacity=".25"/><text x="${L - 6}" y="${y(v) + 4}" text-anchor="end" font-size="11" fill="currentColor">${nf(0).format(v)}</text>`;
    const marken = [lo, hi, ...((e.start - lo) / sp > .12 && (hi - e.start) / sp > .12 ? [e.start] : [])];
    return `<svg viewBox="0 0 ${W} ${H}" style="width:100%;display:block" role="img" aria-label="Verlauf: KI-Team ${geld(k.at(-1)[1])}, nur halten ${geld(k.at(-1)[2])}">${marken.map(achse).join('')}${linie(2, 'currentColor', true)}${linie(1, 'var(--green)')}
      <text x="${L}" y="${H - 4}" font-size="11" fill="currentColor">${tag(k[0][0])}</text><text x="${W - 8}" y="${H - 4}" text-anchor="end" font-size="11" fill="currentColor">${tag(k.at(-1)[0])}</text></svg>
      <small class="hint"><b style="color:var(--green)">━</b> KI-Team · <b>╍</b> nur halten: am ersten Tag in jede Aktie gleich viel, danach nichts tun</small>`;
  }

  const karte = (l, v, s, f = '') => `<div class="card"><div class="l">${l}</div><div class="v ${f}">${v}</div><div class="s muted">${s}</div></div>`;
  const karten = e => `<div class="cards ma-karten">${karte('KI-Team', geld(e.wert), proz(wuchs(e, 1)), farbe(wuchs(e, 1)))}${karte('Nur halten', geld(e.halten), proz(wuchs(e, 2)), farbe(wuchs(e, 2)))}
    ${karte('Unterschied', plus(e.wert - e.halten), `${punkte(wuchs(e, 1) - wuchs(e, 2))} Punkte`, farbe((e.wert - e.halten) / e.start * 100))}${karte('Bezahlte Gebühren', geld(e.kosten), `${nf(0).format(e.handel)} Käufe und Verkäufe`)}</div>`;

  function naechste(a) {
    return a.regionen.map(r => r.offen ? `<b>${REGION[r.region]}:</b> Entschieden nach dem Kurs vom ${tag(r.beschluss)}. Gehandelt wird zum nächsten Schlusskurs.`
      : `<b>${REGION[r.region]}:</b> Entschieden nach dem Kurs vom ${tag(r.beschluss)}. ${r.noch <= 1 ? 'Nach dem nächsten Börsentag entscheidet das Team neu.' : `In ${r.noch} Börsentagen entscheidet das Team neu.`}`).join('<br>');
  }

  function depot(a) {
    const laeuft = a.kurve.length > 1, tage = Math.max(a.kurve.length - 1, 0), vor = a.wert - a.halten, alt = Date.now() / 1000 - a.ts > 5 * 86400;
    return `<div class="panel"><div class="panel-head"><h2>Das Muster-Depot</h2><span class="muted">${laeuft ? `seit ${tag(a.kurve[0][0])}, ${geld(a.start)} Spielgeld` : `${geld(a.start)} Spielgeld`}</span></div>
      ${alt ? `<p class="warn">Die letzte Rechnung ist vom ${new Date(a.ts * 1000).toLocaleDateString('de-DE')}. Seitdem kamen keine neuen Kurse.</p>` : ''}
      ${laeuft ? `<p class="pg-text"><b class="${farbe(vor / a.start * 100)}">${Math.abs(vor) < a.start * .0005 ? 'Gerade gleichauf mit dem Halten.' : vor > 0 ? 'Das Team liegt vor dem Halten.' : 'Das Team liegt hinter dem Halten.'}</b>
          ${tage < 120 ? `Erst ${nf(0).format(tage)} ${tage === 1 ? 'Börsentag' : 'Börsentage'}: Das ist noch Zufall. Ein erstes Urteil lohnt sich nach etwa einem halben Jahr.` : `${nf(0).format(tage)} Börsentage seit dem Start.`}</p>${karten(a)}${bild(a)}`
        : '<p class="pg-text"><b>Das Team hat sich entschieden und kauft zum nächsten Börsenschluss.</b> Ab dann steht hier jeden Abend, ob es besser ist als Halten.</p>'}
      <p class="pg-text" style="margin-bottom:0">${naechste(a)}</p></div>`;
  }

  /* Das lernende Team: nach jedem Börsentag ein neues Netz (team_lernen.py) */
  function lernend(a) {
    const l = a.lernend, buch = d.lernen || [], neu = buch.filter(x => x.genommen), letzte = [...buch].reverse().slice(0, 10), tage = l ? l.kurve.length - 1 : 0;
    return `<div class="panel"><div class="panel-head"><h2>Das lernende Team</h2><span class="muted">${d.lerntGerade ? 'lernt gerade' : `${nf(0).format(neu.length)} neue Netze`}</span></div>
      <p class="pg-text">Es startet mit denselben 24 Netzen. Nach jedem Börsentag lernt ein neues Netz mit allen Kursen seit 1990 bis heute und ersetzt das älteste. Das läuft auf dem Prozessor, Gemma bleibt dabei an.</p>
      ${l ? `<div class="cards ma-karten">${karte('Lernendes Team', geld(l.wert), proz((l.wert / a.start - 1) * 100), farbe((l.wert / a.start - 1) * 100))}${karte('Festes Team', geld(a.wert), proz(wuchs(a, 1)), farbe(wuchs(a, 1)))}${karte('Unterschied', plus(l.wert - a.wert), `${nf(0).format(tage)} ${tage === 1 ? 'Börsentag' : 'Börsentage'}`, farbe((l.wert - a.wert) / a.start * 100))}</div>` : ''}
      <p class="muted">${tage < 120 ? 'Ob das Weiterlernen hilft, zeigt erst der Vergleich nach etwa einem halben Jahr. Bisher ist das nicht bewiesen.' : 'Beide Teams handeln seit dem Start mit gleich viel Geld.'}</p>
      ${letzte.length ? `<details class="lernbox klapp"><summary>Was zuletzt gelernt wurde</summary><div class="table-wrap"><table class="tbl"><tr><th>Wann</th><th>Netz</th><th class="r">Rechenzeit</th><th>Ergebnis</th></tr>${letzte.map(x => `<tr><td>${new Date(x.ts * 1000).toLocaleDateString('de-DE')}</td><td>Nr. ${x.nr}, schaut ${x.name.split('-')[1]} Tage zurück</td><td class="r">${nf(0).format(x.sekunden / 60)} min</td><td>${x.genommen ? 'aufgenommen' : 'verworfen, es lag in den letzten zwei Jahren nie vor dem Halten'}</td></tr>`).join('')}</table></div></details>` : ''}</div>`;
  }

  const meinung = w => (w >= 3 ? ['viel mehr als üblich', 'pos'] : w >= 1.25 ? ['mehr als üblich', 'pos'] : w > .75 ? ['wie üblich', 'muted'] : w > 0 ? ['weniger als üblich', 'neg'] : ['nicht mehr dabei', 'neg']);
  function liste() {
    const a = d.anzeige, s = suche.trim().toLowerCase(), l = a.aktien.filter(x => !s || x.s.toLowerCase().includes(s) || x.n.toLowerCase().includes(s)), gekauft = a.handel > 0;
    return `<div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th>Das Team will</th>${gekauft ? '<th class="r">Im Depot</th><th class="r">Anteil</th><th class="r">Seit Kauf</th>' : ''}</tr>
      ${(alleZeigen ? l : l.slice(0, 20)).map(x => { const [t, f] = meinung(x.w); return `<tr><td>${kursLink(x.s, x.n)}</td><td><b class="${f}">${t}</b><br><small class="muted">das ${nf(1, 1).format(x.w)}-Fache</small></td>
        ${gekauft ? `<td class="r">${geld(x.g)}</td><td class="r">${nf(2, 2).format(x.a)} %</td><td class="r ${x.p == null ? '' : farbe(x.p)}">${x.p == null ? '–' : proz(x.p)}</td>` : ''}</tr>`; }).join('') || `<tr><td colspan="5" class="muted">Nichts gefunden.</td></tr>`}</table></div>
      ${!alleZeigen && l.length > 20 ? `<button type="button" class="btn ghost small" id="kteAlle" style="margin-top:8px">Alle ${nf(0).format(l.length)} zeigen</button>` : ''}`;
  }
  function listeZeichnen() {
    $('#kteListe').innerHTML = liste();
    if ($('#kteAlle')) $('#kteAlle').onclick = () => { alleZeigen = true; listeZeichnen(); };
  }

  const aktien = a => `<div class="panel"><div class="panel-head"><h2>${a.handel ? 'Was im Depot liegt' : 'Was das Team kaufen will'}</h2><span class="muted">${nf(0).format(a.aktien.length)} Aktien</span></div>
      <p class="muted" style="margin-top:0">Das 1-Fache heißt: so viel Geld, als bekäme jede Aktie gleich viel. Das Team gibt jeder bekannten Aktie etwas, den Lieblingen viel mehr.</p>
      <label class="field"><span>Aktie suchen</span><input id="kteSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel" value="${esc(suche)}"></label><div id="kteListe"></div></div>`;

  const seite = (titel, l, f) => `<div><h3 class="probe-h3">${titel}</h3>${l.length ? `<table class="tbl">${l.map(x => `<tr><td>${kursLink(x.s, x.n)}</td><td class="r ${f}">${geld(x.g)}</td></tr>`).join('')}</table>` : '<p class="muted">nichts</p>'}</div>`;
  const wechsel = a => (a.wechsel.length ? `<div class="panel"><div class="panel-head"><h2>Zuletzt umgeschichtet</h2><span class="muted">die größten Beträge</span></div>${a.wechsel.map(w => `<p style="margin:10px 0 0"><b>${REGION[w.region]}</b> am ${tag(w.tag)}, zusammen ${geld(w.summe)}</p>
      <div style="display:grid;grid-template-columns:repeat(auto-fit,minmax(240px,1fr));gap:0 18px">${seite('Gekauft', w.kauf, 'pos')}${seite('Verkauft', w.verkauf, 'neg')}</div>`).join('')}</div>` : '');

  const gruppen = e => `<div class="table-wrap"><table class="tbl"><tr><th>So lief die Aktie</th><th class="r">Aktien</th><th class="r">KI-Team</th><th class="r">Nur halten</th>${e.gruppen[0].viel == null ? '' : '<th class="r">Viel Geld drin</th><th class="r">Im Plus</th>'}</tr>${e.gruppen.map(g => `<tr><td>${esc(g.name)}</td><td class="r">${nf(0).format(g.zahl)}</td><td class="r ${cls(g.ki)}">${plus(g.ki)}</td><td class="r ${cls(g.halten)}">${plus(g.halten)}</td>${g.viel == null ? '' : `<td class="r">${nf(0).format(g.viel)} % der Zeit</td><td class="r">${g.zahl ? `${nf(0).format(g.plus / g.zahl * 100)} %` : '–'}</td>`}</tr>`).join('')}</table></div>`;

  /* ───────── Eigenes Geld beim Team ───────── */
  const listenWahl = id => `<select id="${id}"><option value="alle">Alle Aktien, die das Team kennt</option>${listen.map(x => `<option value="${esc(x.id)}">${esc(x.name)} (${x.anzahl})</option>`).join('')}</select>`;
  const geldForm = () => `<div class="panel"><div class="panel-head"><h2>Geld einzahlen</h2><span class="muted" id="kteFrei"></span></div>
      <p class="muted" style="margin-top:0">Gib dem Team Geld aus deinem Spiel. Es verwaltet damit alle Aktien oder nur die einer Liste, zum Beispiel den DAX oder deinen eigenen Index.</p>
      <div class="row2"><label class="field"><span>Betrag</span><div class="input-row"><input id="kteBetrag" type="text" inputmode="decimal" value="1.000"><span class="unit">${esc(cs(base()))}</span></div></label>
        <label class="field"><span>Welche Aktien?</span>${listenWahl('kteListeWahl')}</label></div>
      <label class="field"><span>Wer verwaltet es?</span><select id="kteTeamArt"><option value="fest">Festes Team: geprüft, bleibt immer gleich</option><option value="lernend">Lernendes Team: bekommt nach jedem Börsentag ein neues Netz</option></select></label>
      <label class="as-ki"><input type="checkbox" id="kteAuffuellen" checked><span>Fehlendes Geld neu einzahlen. Dann ist der Betrag nicht durch dein Guthaben begrenzt.</span></label>
      <div class="btns links"><button type="button" class="btn primary" id="kteEinzahlen">Geld einzahlen</button></div>
      <small class="hint">Gekauft wird zum nächsten Börsenschluss, den noch niemand kennt. Kauf und Verkauf kosten 0,25 %. Auszahlen geht jederzeit, das Geld ist nach dem nächsten Börsentag da.</small></div><div id="kteDepots"></div>`;

  function meinDepot(x) {
    const vor = x.gewinn - x.gewinnHalten, m = v => money(v), pm = v => `${v > 0 ? '+' : ''}${m(v)}`;
    return `<div class="panel"><div class="panel-head"><h2>Mein Geld: ${esc(x.name)}</h2><span class="muted">${x.team === 'lernend' ? 'lernendes Team' : 'festes Team'}, seit ${new Date(x.erstellt * 1000).toLocaleDateString('de-DE')}</span></div>
      <div class="cards ma-karten">${karte(x.beendet ? 'Aufgelöst' : 'Wert jetzt', m(x.beendet ? x.eingezahlt + x.gewinn : x.wert), `eingezahlt ${m(x.eingezahlt)}`)}${karte('Gewinn', pm(x.gewinn), 'nach Gebühren', cls(x.gewinn))}${karte('Nur halten', pm(x.gewinnHalten), 'dieselben Aktien, gleich viel in jede', cls(x.gewinnHalten))}${karte('Unterschied', pm(vor), `${nf(0).format(x.tage)} ${x.tage === 1 ? 'Börsentag' : 'Börsentage'}`, cls(vor))}</div>
      ${x.wartet > 0 ? `<p class="pg-text"><b>${m(x.wartet)}</b> ${x.tage ? 'sind' : 'sind eingezahlt und'} noch nicht überall angelegt. Das geschieht zum nächsten Börsenschluss.</p>` : ''}${x.auszahlung ? '<p class="pg-text">Eine Auszahlung läuft. Das Geld kommt nach dem nächsten Börsentag auf dein Guthaben.</p>' : ''}
      ${x.kurve.length > 1 ? bild({ kurve: x.kurve, start: 0 }, 'Gewinn') : ''}
      ${x.beendet ? '' : `<div class="btns links"><button type="button" class="btn" data-dazu="${x.id}">Dazulegen</button>${x.auszahlung ? '' : `<button type="button" class="btn" data-teil="${x.id}">Teil auszahlen</button><button type="button" class="btn" data-alles="${x.id}">Alles auszahlen</button>`}</div>`}
      ${x.aktien.length ? `<details class="lernbox klapp" data-merken="d${x.id}"><summary>Die größten Positionen</summary><div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th class="r">Wert</th><th class="r">Seit Kauf</th></tr>${x.aktien.map(y => `<tr><td>${kursLink(y.s, y.n)}</td><td class="r">${m(y.g)}</td><td class="r ${y.p == null ? '' : farbe(y.p)}">${y.p == null ? '–' : proz(y.p)}</td></tr>`).join('')}</table></div></details>` : ''}
      <details class="lernbox klapp" data-merken="b${x.id}"><summary>Ein- und Auszahlungen</summary><div class="table-wrap"><table class="tbl">${x.buchungen.map(b => `<tr><td>${new Date(b.ts * 1000).toLocaleDateString('de-DE')}</td><td>${b.betrag > 0 ? 'Eingezahlt' : b.anteil >= 1 ? 'Alles ausgezahlt' : 'Teil ausgezahlt'}</td><td class="r">${b.betrag > 0 ? m(b.betrag) : b.ausgezahlt == null ? 'läuft' : m(b.ausgezahlt)}</td></tr>`).join('')}</table></div></details></div>`;
  }

  function meinZeichnen() {
    if (!$('#kteDepots') || !mein) return;
    $('#kteFrei').textContent = mein.spiel ? `frei: ${money(mein.frei)}` : '';
    const auf = new Set($$('#kteDepots details[open]').map(x => x.dataset.merken));
    $('#kteDepots').innerHTML = (mein.depots || []).map(meinDepot).join('');
    $$('#kteDepots details').forEach(x => { x.open = auf.has(x.dataset.merken); });
    $$('#kteDepots [data-dazu]').forEach(b => b.onclick = () => betragFragen(b.dataset.dazu, true));
    $$('#kteDepots [data-teil]').forEach(b => b.onclick = () => betragFragen(b.dataset.teil, false));
    $$('#kteDepots [data-alles]').forEach(b => b.onclick = async () => {
      const x = mein.depots.find(y => y.id === b.dataset.alles);
      if (await fragen(x.tage ? `„${x.name}“ auflösen? Alles wird zum nächsten Börsenschluss verkauft, zurzeit etwa ${money(x.wert)}.` : `„${x.name}“ auflösen? Es ist noch nichts gekauft, du bekommst ${money(x.wert)} sofort zurück.`)) buchen('auszahlen', { depot: x.id, alles: true }, b);
    });
  }
  async function buchen(was, daten, knopf) {
    if (knopf) knopf.disabled = true;
    try {
      mein = await api.post(`/api/ki/team/${was}`, daten);
      toast('KI-Team', was === 'einzahlen' ? 'Das Geld ist beim Team. Gekauft wird zum nächsten Börsenschluss.' : daten.alles && !mein.depots.some(x => x.id === daten.depot) ? 'Das Geld ist wieder auf deinem Guthaben.' : 'Die Auszahlung läuft. Das Geld kommt nach dem nächsten Börsentag.', 'ok');
      closeModal(); meinZeichnen(); refresh();
    } catch (e) { toast('KI-Team', e.message, 'err'); }
    if (knopf) knopf.disabled = false;
  }
  function betragFragen(id, rein) {
    const x = mein.depots.find(y => y.id === id);
    modal(`<h2>${rein ? 'Geld dazulegen' : 'Teil auszahlen'}</h2><p class="muted">${esc(x.name)}, zurzeit ${money(x.wert)}</p><label class="field"><span>Betrag</span><div class="input-row"><input id="kteMehr" type="text" inputmode="decimal"><span class="unit">${esc(cs(base()))}</span></div></label>
      ${rein ? '<label class="as-ki"><input type="checkbox" id="kteMehrNeu" checked><span>Fehlendes Geld neu einzahlen</span></label>' : '<small class="hint">Verkauft wird zum nächsten Börsenschluss. Der Betrag kann deshalb etwas abweichen.</small>'}
      <div class="btns"><button type="button" class="btn" id="kteMehrNein">Abbrechen</button><button type="button" class="btn primary" id="kteMehrJa">${rein ? 'Dazulegen' : 'Auszahlen'}</button></div>`);
    $('#kteMehrNein').onclick = closeModal;
    $('#kteMehrJa').onclick = e => buchen(rein ? 'einzahlen' : 'auszahlen', { depot: id, betrag: parseNum($('#kteMehr').value), auffuellen: rein && $('#kteMehrNeu').checked }, e.target);
    $('#kteMehr').focus();
  }

  /* ───────── Auf Zeitspanne prüfen ───────── */
  const iso = x => x.toISOString().slice(0, 10), vorJahren = n => { const x = new Date(); x.setFullYear(x.getFullYear() - n); return iso(x); };
  const ZEITEN = [['Seit 2024', () => ['2024-01-01', iso(new Date())]], ['Letzte 12 Monate', () => [vorJahren(1), iso(new Date())]], ['Letzte 5 Jahre', () => [vorJahren(5), iso(new Date())]], ['Finanzkrise', () => ['2007-07-01', '2009-12-31']], ['Corona', () => ['2020-01-01', '2021-12-31']], ['Seit 2000', () => ['2000-01-01', iso(new Date())]]];
  const testForm = () => `<div class="panel"><div class="panel-head"><h2>Auf Zeitspanne prüfen</h2><span class="muted">ab dem Jahr 2000</span></div>
      <p class="muted" style="margin-top:0">Was hätte das Team damals gemacht? In jedem Jahr entscheiden Netze, die nur ältere Kurse kannten.</p>
      <div class="chips" id="kteZeiten" style="margin-bottom:10px">${ZEITEN.map(([n], i) => `<button type="button" class="chip" data-zeit="${i}">${n}</button>`).join('')}</div>
      <div class="row2"><label class="field"><span>Von</span><input id="kteVon" type="date" min="2000-01-01" value="2024-01-01"></label><label class="field"><span>Bis</span><input id="kteBis" type="date" value="${iso(new Date())}"></label></div>
      <div class="row2"><label class="field"><span>Welche Aktien?</span>${listenWahl('kteTestListe')}</label><label class="field"><span>Startgeld</span><div class="input-row"><input id="kteTestStart" type="text" inputmode="decimal" value="10.000"><span class="unit">${esc(cs(base()))}</span></div></label></div>
      <div class="btns links"><button type="button" class="btn primary" id="ktePruefen">Prüfen</button></div><div id="kteTest" style="margin-top:12px"></div></div>`;

  function testListe() {
    const s = testSuche.trim().toLowerCase(), wert = { vor: x => x.ki - x.halten, hinten: x => x.halten - x.ki, ki: x => x.ki, fall: x => -x.kurs }[testOrdnung];
    const l = test.aktien.filter(x => (!s || x.s.toLowerCase().includes(s) || x.n.toLowerCase().includes(s))).sort((a, b) => wert(b) - wert(a));
    $('#kteTestAktien').innerHTML = `<div class="table-wrap"><table class="tbl"><tr><th>Aktie</th><th class="r">Kurs</th><th class="r">KI-Team</th><th class="r">Nur halten</th><th class="r">Viel Geld drin</th></tr>${(testAlle ? l : l.slice(0, 20)).map(x => `<tr><td>${kursLink(x.s, x.n)}</td><td class="r ${farbe(x.kurs)}">${proz(x.kurs)}</td><td class="r ${cls(x.ki)}"><b>${plus(x.ki)}</b></td><td class="r ${cls(x.halten)}">${x.dabei ? plus(x.halten) : 'später dazu'}</td><td class="r">${nf(0).format(x.viel)} % der Zeit</td></tr>`).join('') || '<tr><td colspan="5" class="muted">Nichts gefunden.</td></tr>'}</table></div>
      ${!testAlle && l.length > 20 ? `<button type="button" class="btn ghost small" id="kteTestAlle" style="margin-top:8px">Alle ${nf(0).format(l.length)} zeigen</button>` : ''}<small class="hint">„Viel Geld drin“ heißt: mehr als der Durchschnitt.</small>`;
    if ($('#kteTestAlle')) $('#kteTestAlle').onclick = () => { testAlle = true; testListe(); };
  }

  function testZeigen() {
    const t = test, p = (a, b) => (b / a - 1) * 100, vor = t.ki - t.halten, jahre = (t.bis - t.von) / 365.25, im = x => ((x / t.start) ** (1 / jahre) - 1) * 100, lang = jahre > 6;
    const urteil = (v, was) => `<li>${was}: im Schnitt <b class="${farbe(v.mitte)}">${punkte(v.mitte)} Punkte</b> je zwei Monate, ${v.unsicher == null ? 'der Zeitraum ist zu kurz für ein Urteil' : `Zufall bis ± ${z1(v.unsicher)}. ${v.mitte > v.unsicher ? 'Das ist mehr, als Zufall allein erklärt' : v.mitte < -v.unsicher ? 'Der Rückstand ist größer als Zufall' : 'Der Abstand kann Zufall sein'}. Besser war es in ${v.vorn} von ${v.zahl} Abschnitten`}.</li>`;
    $('#kteTest').innerHTML = `<p class="pg-text"><b class="${farbe(vor / t.start * 100)}">${vor > 0 ? 'Das Team lag vorn.' : 'Halten hätte mehr gebracht.'}</b> ${esc(t.liste)}, ${nf(0).format(t.zahl)} Aktien, ${tag(t.von)} bis ${tag(t.bis)}.</p><ul class="ca-liste">${urteil(t.gegenHalten, 'Gegen Halten')}${urteil(t.gegenGleich, 'Gegen gleich verteilt')}</ul>
      <div class="cards ma-karten">${karte('KI-Team', geld(t.ki), `${proz(p(t.start, t.ki))}${jahre >= 1.5 ? `, im Jahr ${proz(im(t.ki))}` : ''}`, farbe(p(t.start, t.ki)))}${karte('Nur halten', geld(t.halten), `${proz(p(t.start, t.halten))}${jahre >= 1.5 ? `, im Jahr ${proz(im(t.halten))}` : ''}`, farbe(p(t.start, t.halten)))}
        ${karte('Gleich verteilt, ohne KI', geld(t.gleich), `${proz(p(t.start, t.gleich))}${jahre >= 1.5 ? `, im Jahr ${proz(im(t.gleich))}` : ''}`, farbe(p(t.start, t.gleich)))}${karte('Größter Rückschlag', `${z1(t.tief)} %`, `halten ${z1(t.tiefHalten)} %, gleich ${z1(t.tiefGleich)} %`)}${karte('Bezahlte Gebühren', geld(t.gebuehren), `${nf(0).format(t.handel)} Käufe und Verkäufe`)}</div>
      ${bild({ kurve: t.kurve, start: t.start })}<small class="hint">„Gleich verteilt“ gibt jeder Aktie gleich viel und nimmt auch Firmen auf, die erst später an die Börse kamen. „Nur halten“ kauft einmal am Anfang.</small>
      <h3 class="probe-h3">Fallende und steigende Aktien getrennt</h3>${gruppen(t)}<small class="hint">Bei gefallenen Aktien ist ein kleinerer Verlust als beim Halten schon ein gutes Ergebnis.</small>
      ${t.jahre.length > 1 ? `<h3 class="probe-h3">Jahr für Jahr</h3><div class="table-wrap"><table class="tbl"><tr><th>Jahr</th><th class="r">KI-Team</th><th class="r">Nur halten</th><th class="r">Gleich verteilt</th></tr>${[...t.jahre].reverse().map(x => `<tr><td>${new Date(x.bis * 864e5).getUTCFullYear()}</td><td class="r ${farbe(x.ki)}">${proz(x.ki)}</td><td class="r ${farbe(x.halten)}">${proz(x.halten)}</td><td class="r ${farbe(x.gleich)}">${proz(x.gleich)}</td></tr>`).join('')}</table></div>` : ''}
      <h3 class="probe-h3">Jede Aktie einzeln</h3><div class="row2"><label class="field"><span>Aktie suchen</span><input id="kteTestSuche" type="search" autocomplete="off" placeholder="Name oder Kürzel" value="${esc(testSuche)}"></label>
        <label class="field"><span>Reihenfolge</span><select id="kteTestOrdnung"><option value="vor">Größter Vorsprung vor dem Halten</option><option value="hinten">Größter Rückstand</option><option value="ki">Größter Gewinn</option><option value="fall">Am stärksten gefallen</option></select></label></div><div id="kteTestAktien"></div>
      <p class="warn">${lang ? '<b>So viel Geld wäre es in Wirklichkeit nicht geworden.</b> ' : ''}In den Listen stehen nur Firmen, die es heute noch gibt. Deshalb sieht jedes alte Ergebnis zu gut aus, auch ohne KI. Je länger die Zeit, desto mehr macht das aus.${lang ? ' Achte auf die Punkte je zwei Monate, nicht auf den Endbetrag.' : ''}</p>`;
    $('#kteTestOrdnung').value = testOrdnung;
    $('#kteTestSuche').oninput = e => { testSuche = e.target.value; testListe(); };
    $('#kteTestOrdnung').onchange = e => { testOrdnung = e.target.value; testListe(); };
    testListe();
  }

  async function pruefen() {
    const b = $('#ktePruefen');
    b.disabled = true; b.textContent = 'Rechnet …';
    try { test = await api.post('/api/ki/team/pruefen', { von: $('#kteVon').value, bis: $('#kteBis').value, liste: $('#kteTestListe').value, start: parseNum($('#kteTestStart').value) }); testAlle = false; testZeigen(); }
    catch (e) { $('#kteTest').innerHTML = `<p class="neg">${esc(e.message)}</p>`; }
    b.disabled = false; b.textContent = 'Prüfen';
  }

  // Feste Messwerte vom 02.01.2027 (pleiten.py, beide Sicherungen, 0,25 % Kosten). Ändern sich nur mit einem neuen Team.
  const pruefung = `<div class="panel"><div class="panel-head"><h2>Wie gut ist das Team geprüft?</h2><span class="muted">Stand 02.01.2027</span></div>
      <div class="table-wrap"><table class="tbl"><tr><th>Vorsprung gegen Halten, je zwei Monate</th><th class="r">Punkte</th><th class="r">Zufall bis</th></tr>
        <tr><td>2000 bis 2023, zwölf Zeiträume</td><td class="r pos"><b>+1,0</b></td><td class="r">± 0,3</td></tr><tr><td>Davon ohne das höhere Risiko</td><td class="r pos"><b>+0,8</b></td><td class="r">± 0,3</td></tr>
        <tr><td>Gegenprobe mit gemischten Kursen (128-Tage-Netze)</td><td class="r">+0,1</td><td class="r">± 0,1</td></tr></table></div>
      <ul class="ca-liste"><li style="margin-bottom:10px"><b>Das heißt:</b> In der Vergangenheit war der Vorsprung größer als Zufall. Bei gemischten Kursen, in denen es nichts zu lernen gibt, blieb fast nichts übrig.</li>
        <li style="margin-bottom:10px"><b>Rechne in Zukunft mit weniger.</b> Dieses Team ist das beste aus vielen Versuchen, und in den alten Kursen fehlen Firmen, die pleitegingen.</li>
        <li><b>Vor einem Crash schützt es nicht.</b> Es ist immer voll angelegt und fiel in schlechten Zeiten mindestens so tief wie das Halten, von 2000 bis 2023 um 42 statt 41 %.</li></ul></div>`;

  const kopf = `<div class="panel"><div class="panel-head"><h2>KI-Team</h2><button type="button" class="btn small" id="kteGemma" hidden>Gemma erklären lassen</button></div>
      <p class="pg-text">Diese KI hat selbst gelernt zu handeln. 24 Netze entscheiden gemeinsam, in welche von rund 1.200 Aktien aus den USA und Europa wie viel Geld kommt. <b>Einmal je Woche</b> schichten sie um. Jeden Abend nach Börsenschluss wird nachgerechnet, ob sie das Halten schlagen.</p>
      <details class="lernbox klapp"><summary>So arbeitet das Team</summary><ul class="ca-liste"><li>Die eine Hälfte der Netze schaut 64 Börsentage zurück, die andere 128. Gerechnet wird ihr Durchschnitt.</li>
        <li>Jeder Kauf und Verkauf kostet 0,25 %. Kleine Änderungen lässt das Team deshalb sein.</li><li>Keine Aktie bekommt beim Umschichten mehr als 5 % des Geldes ihrer Region. In kleinen Listen sind es höchstens das Dreifache des Üblichen. Aktien, die in einem Jahr über die Hälfte verloren haben, werden nie bevorzugt.</li>
        <li>Entschieden wird am Abend, gehandelt zum Schlusskurs des nächsten Börsentags. Jede Entscheidung wird vorher gespeichert und nie nachträglich geändert.</li>
        <li>Dividenden und Wechselkurse sind nicht eingerechnet, weder beim Team noch beim Halten.</li></ul></details></div>`;

  async function geruest() {
    ziel().innerHTML = `${kopf}<div id="kteGeld"></div><div id="ktePruefung"></div><div id="kteTeam"><div class="panel muted">Wird geladen …</div></div>${pruefung}
      <p class="warn">Das ist ein Versuch mit Spielgeld, echtes Geld wird nie bewegt. Niemand kann Kurse sicher vorhersagen.</p>`;
    // Nur Listen, aus denen das Team gelernt hat (Listen in KiTraining.cs), und eigene
    try { listen = (await api.get('/api/agent/reihe/indizes')).indizes.filter(x => ['dax', 'mdax', 'tecdax', 'sdax', 'sp500', 'ndx', 'stoxx600'].includes(x.id) || x.id.startsWith('eigen-')); } catch { /* dann bleibt „Alle“ */ }
    $('#kteGeld').innerHTML = geldForm(); $('#ktePruefung').innerHTML = testForm();
    $('#kteGemma').hidden = !kann('assistent') || !window.assistentFragen;
    $('#kteGemma').onclick = () => window.assistentFragen('Erklär mir in einfachen Worten, was das KI-Team gerade macht und wie es um mein Geld dort steht.');
    $('#kteEinzahlen').onclick = e => buchen('einzahlen', { betrag: parseNum($('#kteBetrag').value), liste: $('#kteListeWahl').value, team: $('#kteTeamArt').value, auffuellen: $('#kteAuffuellen').checked }, e.target);
    $$('#kteZeiten [data-zeit]').forEach(b => b.onclick = () => { [$('#kteVon').value, $('#kteBis').value] = ZEITEN[b.dataset.zeit][1](); pruefen(); });
    $('#ktePruefen').onclick = pruefen;
    meinZeichnen(); pruefen();
  }

  function zeichnen() {
    if (!offen || !$('#kteTeam')) return;
    const a = d?.anzeige, fokus = document.activeElement?.id === 'kteSuche';
    $('#kteTeam').innerHTML = fehler && !d ? `<div class="panel"><p class="neg" style="margin:0">${esc(fehler)}</p></div>` : !d ? '<div class="panel muted">Wird geladen …</div>'
      : a ? depot(a) + lernend(a) + aktien(a) + wechsel(a) + (a.kurve.length > 120 ? `<div class="panel"><div class="panel-head"><h2>Fallende und steigende Aktien seit dem Start</h2></div>${gruppen(a)}</div>` : '') : '<div class="panel"><p class="muted" style="margin:0">Das Team entscheidet gerade zum ersten Mal. Das dauert etwa eine Minute.</p></div>';
    if (!a) return;
    listeZeichnen();
    $('#kteSuche').oninput = e => { suche = e.target.value; alleZeigen = false; listeZeichnen(); };
    if (fokus) $('#kteSuche').focus();
  }

  async function holen() {
    if (holt) return;
    holt = true;
    try {
      const [neu, m] = await Promise.all([api.get('/api/ki/team'), api.get('/api/ki/team/depots')]), anders = !d || neu.anzeige?.ts !== d.anzeige?.ts || neu.lerntGerade !== d.lerntGerade || neu.lernen?.length !== d.lernen?.length;
      if (JSON.stringify(m) !== JSON.stringify(mein)) { mein = m; meinZeichnen(); }
      d = neu; fehler = ''; if (anders) zeichnen();
    } catch (e) { fehler = e.message; if (!d) zeichnen(); }
    finally { holt = false; }
    clearTimeout(uhr);
    if (offen) uhr = setTimeout(holen, d?.anzeige ? 300000 : 10000);
  }

  window.kiTeamAnzeigen = v => {
    const reiter = $('#tabs [data-view="kiteam"]');
    if (!reiter || !kann('kiteam') || TIEF) return;
    reiter.hidden = false;
    const auf = v === 'kiteam';
    if (auf === offen) return;
    offen = auf; clearTimeout(uhr);
    if (auf) { if (!$('#kteTeam')) geruest(); zeichnen(); holen(); }
  };
})();
