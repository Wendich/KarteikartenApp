'use strict';
/* Börsenspiel – Reiter „Fonds“: das im Kauftraining antrainierte Kaufverhalten, aufgehoben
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

  /* ───────── Reihenfolge der Fondsliste ─────────
     Grundordnung bleibt „neueste zuerst“ (höchste Nummer oben). Auf Knopfdruck lässt sie sich nach
     der Wertsteigerung ordnen.

     WELCHE Wertsteigerung – das ist hier die eigentliche Frage, denn ein Fonds hat zwei, und sie
     meinen Verschiedenes:
       · Ein noch nicht gekaufter Fonds hat nur den PRÜFTEIL aus dem Training. Das ist eine
         Rückrechnung auf vergangenen Kursen, kein verdientes Geld.
       · Ein laufender Fonds hat einen echten Gewinn oder Verlust: was seine Agenten seit dem Kauf
         zustande gebracht haben, gemessen am eingesetzten Geld.
     Beide in eine Spalte zu werfen, ohne es zu sagen, wäre ein stiller Vergleich von Rückrechnung
     mit Wirklichkeit. Deshalb steht in jeder Karte dabei, welche der beiden Zahlen sie geordnet
     hat, und die Liste sagt es im Kopf noch einmal. */
  let foSortierung = 'neu';     // neu | wert | abstand
  let foNurPositive = false;

  /// ALLE Fonds, ungefiltert und unsortiert. Jedes Nachschlagen nach Kennung geht hierüber, nie
  /// über liste(): Sonst fände ein eingeschalteter Filter den eigenen Fonds nicht mehr wieder, und
  /// Knöpfe wie „Kaufen“ oder „Bearbeiten“ liefen ins Leere – auch die im Reiter „Handeln“, der
  /// denselben Kaufbogen zeigt und vom Filter hier gar nichts weiß.
  const alle = () => (Array.isArray(S?.fonds) ? S.fonds : []);

  /// Die Zahl, nach der sortiert wird – und woher sie stammt.
  function wertsteigerung(f) {
    const laeuft = !!f.laeuft || (f.agentIds || []).length > 0;
    if (laeuft) {
      const st = stand(f);
      const bezug = f.einsatzLive || st.einstand || 0;
      if (bezug > 0) return { wert: (st.gv / bezug) * 100, art: 'echt' };
    }
    if (f.pruefung) return { wert: f.pruefung.ertrag, art: 'pruef' };
    return { wert: null, art: 'keine' };
  }

  /// Der Abstand zum bloßen Halten – gibt es nur aus dem Training.
  function abstand(f) {
    return f.pruefung ? f.pruefung.ertrag - f.pruefung.haltenErtrag : null;
  }

  const liste = () => {
    let f = (Array.isArray(S?.fonds) ? S.fonds : []).slice();
    if (foNurPositive) f = f.filter(x => (wertsteigerung(x).wert ?? -1) > 0);
    if (foSortierung === 'wert') {
      f.sort((a, b) => (wertsteigerung(b).wert ?? -1e9) - (wertsteigerung(a).wert ?? -1e9));
    } else if (foSortierung === 'abstand') {
      f.sort((a, b) => (abstand(b) ?? -1e9) - (abstand(a) ?? -1e9));
    } else {
      f.sort((a, b) => b.nummer - a.nummer);
    }
    return f;
  };

  function aufbauen() {
    const el = $('#fondsInhalt');
    if (!el) return;
    if (!kann('fonds')) {
      el.innerHTML = `<div class="panel"><p class="muted">Dieser Reiter ist erst nach der nächsten
        Auslieferung da.</p></div>`;
      return;
    }
    const f = liste();
    el.innerHTML = `
    <div class="panel">
      <div class="panel-head"><h2>Eigene Fonds</h2>
        <span class="muted">${f.length} ${foNurPositive ? 'im Plus' : 'aufgehoben'} · ${
          foSortierung === 'wert' ? 'größte Wertsteigerung zuerst'
          : foSortierung === 'abstand' ? 'größter Abstand zum Halten zuerst'
          : 'neueste zuerst'}</span></div>
      <div class="btns" style="margin:0 0 10px">
        <button class="btn ghost small${foSortierung === 'neu' ? ' gewaehlt' : ''}" data-fo-sort="neu"
          title="Die Grundordnung: zuletzt aufgehoben zuerst">Neueste zuerst</button>
        <button class="btn ghost small${foSortierung === 'wert' ? ' gewaehlt' : ''}" data-fo-sort="wert"
          title="Laufende nach echtem Gewinn, noch nicht gekaufte nach dem Prüfteil">Wertsteigerung ↓</button>
        <button class="btn ghost small${foSortierung === 'abstand' ? ' gewaehlt' : ''}" data-fo-sort="abstand"
          title="Nach dem Vorsprung gegenüber bloßem Halten – nur aus dem Training">Abstand zum Halten ↓</button>
        <button class="btn ghost small${foNurPositive ? ' gewaehlt' : ''}" data-fo-pos="1"
          title="Nur Fonds mit positiver Wertsteigerung">Nur positive</button>
      </div>
      ${foSortierung === 'wert' ? `<p class="muted" style="margin:0 0 10px;font-size:.9em">
        <b>Zwei verschiedene Zahlen stehen hier nebeneinander.</b> Ein <b>laufender</b> Fonds wird nach
        seinem echten Gewinn seit dem Kauf geordnet, ein <b>noch nicht gekaufter</b> nach dem Prüfteil
        aus dem Training – einer Rückrechnung auf vergangenen Kursen. In jeder Karte steht, welche
        der beiden es war.</p>` : ''}
      ${foSortierung === 'abstand' ? `<p class="muted" style="margin:0 0 10px;font-size:.9em">
        Den Abstand zum Halten gibt es nur aus dem <b>Training</b>. Fonds ohne Prüfteil stehen
        deshalb unten, auch wenn sie laufen und gut laufen.</p>` : ''}
      <p class="muted" style="margin:0 0 10px"><b>Du suchst Fonds zum Kaufen?</b> Die gibt es unter
        <b>Handeln</b>: Fonds und ETFs werden dort gehandelt wie eine Aktie, gesucht nach Namen
        („MSCI World“, „DWS Top Dividende“) oder nach ISIN. Dieser Reiter ist etwas anderes.</p>
      <p class="muted" style="margin:0 0 10px">Ein <b>eigener Fonds</b> ist das Kaufverhalten, das im
        <b>Kauftraining</b> herausgekommen ist – aufgehoben, durchnummeriert und vergleichbar. Er hält fest,
        welche Wertpapiere zusammen trainiert wurden, welche Einstellung jeder Lerner bekam, nach welcher Regel
        umgeschichtet wurde und was im Prüfteil dabei herauskam. An einer Börse gibt es ihn nicht – du hast ihn
        selbst zusammengestellt. Auch aus <b>Kaufsätze Bruteforce</b> lassen sich Fonds anlegen, dort laufen die
        Agenten gleich mit.</p>
      <p class="muted" style="margin:0"><b>Ein Fonds handelt nicht.</b> Er besitzt nichts und kauft nichts – er
        ist eine Aufzeichnung. Mit „Agenten anlegen“ wird daraus Wirklichkeit: ein Agent je Wertpapier, und auch
        der macht erst einmal nur Vorschläge.</p>
    </div>
    ${f.length === 0 ? (alle().length > 0
      ? `<div class="panel"><p class="muted">Kein Fonds steht gerade im Plus – von
          ${alle().length} insgesamt. Nimm „Nur positive“ wieder heraus, um alle zu sehen.</p></div>`
      : `<div class="panel"><p class="muted">Noch kein Fonds. Geh ins
      <b>Kauftraining</b>, lass ein Training laufen und drück unten im Ergebnis auf
      <b>„Als Fonds aufheben“</b>.</p>
      <div class="btns"><button class="btn" id="foZumTraining">Zum Kauftraining</button></div></div>`)
      : vergleich(f) + f.map(karte).join('')}`;

    if ($('#foZumTraining')) $('#foZumTraining').onclick = () => setView('training');
    $$('#v-fonds [data-fo-sort]').forEach(b => b.onclick = () => {
      foSortierung = b.dataset.foSort;
      aufbauen();
    });
    const foPos = $('#v-fonds [data-fo-pos]');
    if (foPos) foPos.onclick = () => { foNurPositive = !foNurPositive; aufbauen(); };
    verdrahten($('#v-fonds'));
  }

  /* Die Knöpfe eines Fondsbogens zum Leben erwecken – in irgendeinem Behälter, nicht nur im
     eigenen Reiter. Denn derselbe Kaufbogen steht seit dem 25.12.2026 auch unter „Handeln“: Wer
     dort nach seinem Fonds sucht, will ihn kaufen und nicht in einen anderen Reiter geschickt
     werden. Zwei Abschriften desselben Formulars wären zwei Stellen zum Vergessen. */
  function verdrahten(wo) {
    if (!wo) return;
    const alle = (name, fn) => wo.querySelectorAll(`[data-fo-${name}]`).forEach(b =>
      (b.onclick = () => fn(b.dataset[`fo${name[0].toUpperCase()}${name.slice(1)}`], b)));
    alle('agenten', id => agentenAnlegen(id));
    alle('laden', id => laden(id));
    alle('tagestakt', id => laden(id, true));
    alle('umrechnen', id => umrechnen(id));
    alle('as', (id, b) => zuAutoSaetzen(id, b.dataset.foSym));
    alle('aendern', id => aendernZeigen(id));
    alle('handeln', id => handelnZeigen(id));
    alle('aendernab', id => aendernSenden(id));
    alle('aendernzu', id => { const z = $('#foAendern-' + id); if (z) z.innerHTML = ''; });
    alle('weg', id => loeschen(id));
    alle('kaufen', id => fondsKaufen(id));
    alle('stop', id => fondsStoppen(id));
    alle('aufloesen', id => aufloesenZeigen(id));
    alle('mitlauf', id => mitlaufAuswerten(id));
    alle('agentenzeigen', () => $('#agentPanel').scrollIntoView({ behavior: 'smooth', block: 'start' }));
    alle('ansehen', id => window.fondsOeffnen && window.fondsOeffnen(id));
  }

  /* Den Kaufbogen eines Fonds irgendwo hinstellen – gebraucht von „Handeln“ (app.js).
     Gibt false zurück, wenn es den Fonds nicht mehr gibt; dann zeigt der Aufrufer seine eigene
     Meldung, statt dass hier stumm nichts passiert. */
  window.fondsKaufbogen = (id, ziel) => {
    const f = alle().find(x => x.id === id);
    if (!f || !ziel) return false;
    const papiere = f.papiere || [];
    const imMarkt = f.einsatz * f.stufen * Math.max(1, papiere.length);
    ziel.innerHTML = `<div class="panel">
      <div class="panel-head"><h2>${esc(f.name)}</h2>
        <span class="muted">${papiere.length === 1 ? 'Ein Wertpapier'
          : 'Korb aus ' + papiere.length + ' Wertpapieren'} · Takt ${esc(f.taktName || f.takt)}
          · aus ${ausPaketen(f) ? '„Kaufsätze Bruteforce“' : 'dem Kauftraining'}, nicht von einer Börse</span></div>
      <p class="muted" style="margin:0 0 10px">${papiere.map(q => esc(q.name || q.symbol)).join(', ')}${
        f.pruefung ? ` · im Prüfteil <b class="${klasse(f.pruefung.ertrag)}">${proz(f.pruefung.ertrag)}</b>
          gegenüber <b>${proz(f.pruefung.haltenErtrag)}</b> fürs bloße Halten${ausPaketen(f) ? ' mit gleich viel Geld' : ''}` : ''}</p>
      ${kaufBlock(f, papiere, imMarkt)}
      <div class="btns" style="margin-top:12px">
        <button class="btn ghost" data-fo-ansehen="${esc(f.id)}">Alles zu diesem Fonds ansehen</button>
      </div>
    </div>`;
    verdrahten(ziel);
    return true;
  };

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
          <th class="r">Unterschied</th><th class="r">Rückschlag</th><th></th></tr>
        ${mit.map((x, i) => `<tr${i === 0 ? ' class="gewaehlt"' : ''}>
          <td><b>${esc(x.name)}</b>${i === 0 ? ' ✓' : ''}<br>
            <span class="muted">${esc(x.taktName || x.takt)}${x.umschichtungName
              ? ' · ' + esc(x.umschichtungName) : ''}</span>${
            // Seit dem 25.12.2026 ist jeder Takt kaufbar: Der Agent denkt im Takt seines Fonds.
            ''}</td>
          <td>${x.gemeinsam ? `${esc(x.gemeinsam.index)}, gemeinsamer Lerner`
            : x.papiere.map(q => esc(q.name || q.symbol)).join(', ')}</td>
          <td class="r ${klasse(x.pruefung.ertrag)}">${proz(x.pruefung.ertrag)}</td>
          <td class="r ${klasse(x.pruefung.haltenErtrag)}">${proz(x.pruefung.haltenErtrag)}</td>
          <td class="r ${klasse(x.pruefung.ertrag - x.pruefung.haltenErtrag)}">
            ${proz(x.pruefung.ertrag - x.pruefung.haltenErtrag)}</td>
          <td class="r">${ausPaketen(x) ? '–' : `${p1(x.pruefung.rueckschlag)} %`}</td>
          <td class="r"><button class="btn ghost small" data-fo-weg="${esc(x.id)}"
            title="Diesen Fonds löschen">✕</button></td></tr>`).join('')}
      </table></div>
      <small class="hint">Sortiert nach dem <b>Unterschied zum Halten</b>, nicht nach dem Ertrag: Ein Fonds, der
        20 Prozent macht, während seine Papiere von allein 30 Prozent gestiegen sind, hat nichts geleistet.
        Verglichen werden hier Fonds aus verschiedenen Zeiträumen und Takten – schau also auf beides.
        Bei Fonds aus „Kaufsätze Bruteforce“ heißt „nur halten“: mit gleich viel Geld gehalten. Einen Rückschlag misst die Suche dort nicht.</small>
    </div>`;
  }

  /* ───────── Einen Fonds kaufen und laufen lassen ─────────
     Gekauft heißt: Für jedes Wertpapier des Fonds wird ein Agent mit der antrainierten Einstellung
     angelegt (Server: BoersenSpielFonds.FondsKaufenAsync). Der Fonds selbst handelt nicht – er ist
     die Klammer um diese Agenten und macht sie mit einem Griff wieder abschaltbar. */

  // Die Agenten, die zu diesem Fonds gehören, mit ihrem heutigen Stand.
  function seineAgenten(f) {
    return (S?.agents || []).filter(a => a.fondsId === f.id);
  }
  function stand(f) {
    const ag = seineAgenten(f);
    let wert = 0, einstand = 0, gebucht = 0, offen = 0, haltend = 0, vorschlaege = 0;
    for (const a of ag) {
      const kurs = S?.quotes?.[a.symbol]?.priceBase ?? null;
      if (a.heldQty > 0) { haltend++; if (kurs) wert += a.heldQty * kurs; else wert += a.heldCost; }
      einstand += a.heldCost || 0;
      gebucht += a.realized || 0;
      offen += (a.pending || []).length;
      vorschlaege += (a.pending || []).length;
    }
    return { ag, wert, einstand, gebucht, haltend, offen, vorschlaege, gv: wert - einstand + gebucht };
  }

  /// Die Kaufspanne eines laufenden Fonds. Je Papier ein anderer Kurs – gezeigt wird deshalb, bei
  /// wie vielen sie gerade greift, und die Kurse einzeln. Ohne Spanne steht hier nichts.
  function spanneZeile(agenten, waehrung) {
    const mit = agenten.filter(a => a.kaufAb > 0 || a.kaufBis > 0);
    if (!mit.length) return '';
    const gesperrt = mit.filter(a => a.kaufGesperrt);
    const text = a => esc(a.symbol) + ': '
      + (a.kaufAb > 0 && a.kaufBis > 0
        ? `${money(a.kaufAb, waehrung)} bis ${money(a.kaufBis, waehrung)}`
        : a.kaufAb > 0 ? `ab ${money(a.kaufAb, waehrung)}` : `bis ${money(a.kaufBis, waehrung)}`)
      + (a.kaufGesperrt ? ' <b class="neg">(Kurs außerhalb – kauft gerade nicht)</b>' : '');
    return `<p class="muted" style="margin:10px 0 0"><b>Kaufspanne</b> – gekauft wird nur innerhalb
      dieser Kurse, verkauft überall: ${mit.map(text).join(' · ')}.${
      gesperrt.length ? ` <b>${gesperrt.length} von ${mit.length}</b> liegen gerade außerhalb und kaufen
        deshalb nicht; verkaufen dürfen sie weiterhin.` : ''}</p>`;
  }

  /* ───────── Der gemeinsame Lerner: Mitlauf statt Kauf ─────────
     Er ist beim Speichern eingefroren worden. Gezeigt wird, was er seitdem auf neuen Kursen getan
     hätte (Server: BoersenSpielMitlauf.cs) – mit gedachtem Geld, ohne Agenten und ohne Depot. */
  const mitlaufUhr = {};

  function mitlaufBlock(f) {
    const g = f.gemeinsam;
    const m = g.mitlauf;
    const p2 = x => (x >= 0 ? '+' : '') + nf(2, 2).format(x) + ' %';
    const namen = new Map((f.papiere || []).map(q => [q.symbol, q.name || q.symbol]));
    const urteil = !m || m.pWert == null ? '' : m.pWert <= 0.05
      ? (m.ertrag > m.halten ? 'Bestanden: besser als Zufall und besser als bloßes Halten.'
        : 'Besser als Zufall, aber bloßes Halten brachte mehr.')
      : 'Nicht bestanden: Das Ergebnis kann Zufall sein.';
    return `<div class="probe-kopf" style="margin-top:14px">
      <b>Mitlauf auf neuen Kursen</b> seit ${dt(g.eingefroren, false)} – mit gedachten
      ${money(f.start, f.waehrung)} je Wertpapier. Dein Guthaben und dein Depot bleiben unberührt.
      ${!m ? '<p class="muted" style="margin:10px 0 0">Noch nicht ausgewertet.</p>'
        : !m.takte ? `<p class="muted" style="margin:10px 0 0">Seit dem Speichern gibt es noch keine
            abgeschlossenen neuen Kurse. Nachgesehen am ${dt(m.stand)}.</p>`
        : `<div class="probe-karten" style="margin-top:10px">
          ${karteK('Lerner', p2(m.ertrag), `Schnitt über ${m.papiere.length} Wertpapiere`, klasse(m.ertrag))}
          ${karteK('Nur halten', p2(m.halten), 'im selben Zeitraum', klasse(m.halten))}
          ${karteK('Unterschied', p2(m.ertrag - m.halten), 'Prozentpunkte', klasse(m.ertrag - m.halten))}
          ${karteK('Im Markt', p1(m.marktzeit) + ' %', `${nf(0).format(m.handel)} Handel, ${nf(2, 2).format(m.gebuehren)} % Gebühren`)}
        </div>
        <p class="muted" style="margin:10px 0 0">Kurse bis ${dt(m.bis)}, ${nf(0).format(m.takte)} Takte.${
          m.fehlend?.length ? ` <b>Ohne Kurse blieben:</b> ${m.fehlend.map(x => esc(namen.get(x) || x)).join(', ')}.` : ''}</p>
        <details style="margin-top:6px"><summary>Alle Wertpapiere</summary><div class="table-wrap"><table class="tbl">
          <tr><th>Wertpapier</th><th class="r">Lerner</th><th class="r">Nur halten</th><th class="r">Handel</th><th>Zuletzt</th></tr>
          ${m.papiere.slice().sort((a, b) => b.ertrag - a.ertrag).map(x => `<tr>
            <td>${esc(namen.get(x.symbol) || x.symbol)}</td><td class="r ${klasse(x.ertrag)}">${p2(x.ertrag)}</td>
            <td class="r ${klasse(x.halten)}">${p2(x.halten)}</td><td class="r">${nf(0).format(x.handel)}</td>
            <td>${x.drin ? 'investiert' : 'draußen'}</td></tr>`).join('')}</table></div></details>`}
      <p style="margin:10px 0 0">${m && m.pWert != null
        ? `<b>Zufallstest über die ersten 90 Tage: p ${nf(2, 2).format(m.pWert)}.</b> ${urteil}`
        : `<b>Das Urteil fällt am ${dt(g.pruefBis, false)}.</b> <span class="muted">Dann läuft der Zufallstest über
            90 Tage. Bis dahin sind die Zahlen ein Zwischenstand: Wer täglich prüft und beim ersten guten Wert
            aufhört, findet immer einen.</span>`}</p>
      <div class="btns" style="margin-top:12px">
        <button class="btn" data-fo-mitlauf="${esc(f.id)}">Mitlauf auswerten</button>
        <span class="muted" data-mitlauf-stand="${esc(f.id)}"></span></div>
    </div>`;
  }

  async function mitlaufAuswerten(id) {
    if (mitlaufUhr[id]) return;
    const zeigen = t => $$(`[data-mitlauf-stand="${id}"]`).forEach(x => (x.textContent = t));
    const fertig = async st => {
      clearInterval(mitlaufUhr[id]);
      delete mitlaufUhr[id];
      if (st.fehler) { zeigen(''); toast('Nicht ausgewertet', st.fehler, 'err'); return; }
      await refresh();
      if ($('#fonds-' + id)) aufbauen();
      const handel = document.getElementById('tradeFonds');
      if (handel && handel.querySelector(`[data-mitlauf-stand="${id}"]`)) window.fondsKaufbogen(id, handel);
      toast('Mitlauf ausgewertet', '', 'ok');
    };
    try {
      let st = await api.post('/api/agent/fonds/mitlauf', { id });
      const text = () => zeigen(`holt Kurse: ${st.fertig} von ${st.gesamt}`);
      text();
      mitlaufUhr[id] = setInterval(async () => {
        try { st = await api.get('/api/agent/fonds/mitlauf?id=' + encodeURIComponent(id)); } catch { return; }
        if (!mitlaufUhr[id]) return;
        if (st.aktiv) text(); else await fertig(st);
      }, 3000);
    } catch (e) { toast('Nicht ausgewertet', e.message, 'err'); }
  }

  function karteGemeinsam(f) {
    const g = f.gemeinsam;
    const pr = f.pruefung;
    return `<div class="panel" id="fonds-${esc(f.id)}">
      <div class="panel-head"><h2>${esc(f.name)}</h2>
        <button class="btn ghost small" data-fo-weg="${esc(f.id)}" style="margin-left:auto"
          title="Diesen Fonds löschen">✕ Löschen</button>
        <span class="muted" style="flex-basis:100%">Gemeinsamer Lerner · ${esc(g.index)} · ${(f.papiere || []).length}
          Wertpapiere · Takt ${esc(f.taktName || f.takt)} · gespeichert ${dt(f.created, false)}</span></div>
      ${mitlaufBlock(f)}
      <p class="muted" style="margin:12px 0 0"><b>Aus dem Training:</b> Endprüfung ${dt(g.pruefAb, false)} bis
        ${dt(f.bis, false)}, Lerner ${proz(pr.ertrag)}, nur halten ${proz(pr.haltenErtrag)}, Zufallstest
        p ${nf(2, 2).format(g.pWert)}. Weitblick ${nf(0).format(g.weitblick)} Takte, mindestens
        ${nf(0).format(f.mindestHalten)} Takte halten.</p>
      <small class="hint">Dieser Fonds ist eingefroren: Er lernt nicht nach und lässt sich nicht ändern, sonst wäre
        der Mitlauf kein ehrlicher Test. Kaufen lässt er sich nicht – er bräuchte je Wertpapier einen Agenten,
        und das Spiel erlaubt höchstens 30.</small>
    </div>`;
  }

  function kaufBlock(f, papiere, imMarkt) {
    if (f.gemeinsam) return mitlaufBlock(f);
    if (!kann('fondskaufen')) return '';

    if (f.laeuft) {
      const st = stand(f);
      return `<div class="probe-kopf" style="margin-top:14px">
        <b>${esc(f.name)} läuft</b> seit ${dt(f.gestartet, false)} mit ${nf(0).format(st.ag.length)}
        Agenten · ${money(f.einsatzLive, f.waehrung)} eingeplant ·
        ${f.modus === 'auto' ? 'handelt selbst' : 'macht nur Vorschläge'}
        <div class="probe-karten" style="margin-top:10px">
          ${karteK('Im Depot', money(st.wert, f.waehrung),
            `${st.haltend} von ${st.ag.length} Papieren gekauft`)}
          ${karteK('Dafür bezahlt', money(st.einstand, f.waehrung), 'Einstand der offenen Stücke')}
          ${karteK('Schon abgerechnet', signed(st.gebucht, v => money(v, f.waehrung)),
            'abgeschlossene Runden', klasse(st.gebucht))}
          ${karteK('Gewinn / Verlust', signed(st.gv, v => money(v, f.waehrung)),
            'offen und abgerechnet zusammen', klasse(st.gv))}
        </div>
        ${st.vorschlaege ? `<p class="muted" style="margin:10px 0 0"><b>${st.vorschlaege} Vorschläge warten</b>
          unten auf dieser Seite auf deine Bestätigung.</p>` : ''}
        ${spanneZeile(st.ag, f.waehrung)}
        <div class="btns" style="margin-top:12px">
          ${kann('fondsaufloesen') ? `<button class="btn" data-fo-aufloesen="${esc(f.id)}">Fonds auflösen …</button>` : ''}
          <button class="btn ghost" data-fo-stop="${esc(f.id)}">Fonds anhalten</button>
          <button class="btn ghost" data-fo-agentenzeigen="${esc(f.id)}">Seine Agenten ansehen</button>
        </div>
        ${st.ag.some(a => a.auslaufen) ? `<p class="muted" style="margin:10px 0 0"><b>Läuft aus:</b> ${st.ag.filter(a => a.auslaufen).map(a => esc(a.name)).join(', ')}. Diese Agenten kaufen nicht mehr und hören auf, sobald sie verkauft haben.</p>` : ''}
        <small class="hint"><b>Auflösen</b> lässt dich je Aktie wählen: verkaufen, auslaufen lassen oder behalten. Anhalten entfernt nur die Agenten. <b>Die gekauften Stücke bleiben im Depot
          liegen</b> – sie gehören dir, nicht dem Fonds. Verkaufen kannst du sie danach von Hand unter
          „Handeln“.</small>
      </div>`;
    }

    const belegt = papiere.filter(q => (S?.agents || []).some(a => a.symbol === q.symbol));
    const belegtHinweis = belegt.length
      ? `<p class="muted" style="margin:10px 0 0">Für <b>${belegt.map(q => esc(q.symbol)).join(', ')}</b>
          handelt schon ein Agent. Das steht dem nicht im Weg: Jeder Agent führt seinen eigenen Bestand
          und verkauft höchstens die eigenen Stücke – keiner kann die des anderen anfassen. Du kaufst
          also dazu, und im Depot steht beides zusammen in einer Position.</p>`
      : '';
    const geld = S?.available ?? S?.cash ?? 0;
    const vorschlag = Math.min(Math.round(imMarkt), Math.floor(geld));
    if (ausPaketen(f)) return `<div class="probe-kopf" style="margin-top:14px"><b>Diesen Fonds wieder starten</b> – je Aktie wird ein neuer Agent mit den Sätzen aus der Tabelle angelegt.
      ${belegtHinweis}
      <div class="row2" style="margin-top:10px">
        <label class="field"><span>Wie viel Geld soll der Fonds bekommen?</span><div class="input-row"><input id="foBetrag-${esc(f.id)}" type="text" inputmode="decimal" value="${inNum(vorschlag)}"><span class="unit">${esc(cs(f.waehrung))}</span></div>
          <small class="hint">Wird gleich auf ${papiere.length === 1 ? 'eine Aktie' : `${papiere.length} Aktien`} verteilt. Verfügbar sind ${money(geld, f.waehrung)}.</small></label>
        <label class="field"><span>Dürfen die Agenten selbst handeln?</span><select id="foModus-${esc(f.id)}"><option value="ask">Nur vorschlagen – du bestätigst jeden Handel</option><option value="auto"${f.modus === 'auto' ? ' selected' : ''}>Selbst handeln – ohne Rückfrage</option></select></label></div>
      <div class="btns" style="margin-top:10px"><button class="btn" data-fo-kaufen="${esc(f.id)}">Fonds starten</button></div></div>`;
    return `<div class="probe-kopf" style="margin-top:14px">
      <b>Diesen Fonds kaufen</b> – für jedes seiner ${papiere.length} Wertpapiere wird ein Agent mit
      ${papiere.some(q => q.eigen) ? 'den Regeln aus der Tabelle oben angelegt, bei geänderten Aktien also mit deinen.' : festerPlan(f) ? 'genau seinem gefundenen Handelsplan angelegt. Jede Aktie handelt für sich mit ihrem Anteil am Geld, umgeschichtet wird nicht.' : `genau der antrainierten Einstellung angelegt: Lernfenster, Durchgänge, Notbremse, Verkaufsanteil
      ${papiere.some(q => q.pause > 0) ? 'und Pause nach dem Ausstieg ' : ''}je Papier.`}
      ${belegtHinweis}
      <div class="row2" style="margin-top:10px">
        <label class="field"><span>Wie viel Geld soll der Fonds bekommen?</span>
          <div class="input-row"><input id="foBetrag-${esc(f.id)}" type="text" inputmode="decimal"
            value="${inNum(vorschlag)}"><span class="unit">${esc(cs(f.waehrung))}</span></div>
          <small class="hint">Wird auf ${papiere.length} Wertpapiere${papiere.some(q => q.regeln) ? ' gleich verteilt, dann auf die Stufen jeder Aktie' : ` und ${f.stufen} Stufen verteilt, also
            ${money(vorschlag / papiere.length / f.stufen, f.waehrung)} je Kauf`}. Verfügbar sind
            ${money(geld, f.waehrung)}. Er kauft nicht alles auf einmal – jeder Agent zieht seine Stufen,
            wenn sein ${festerPlan(f) ? 'Plan es sagt' : 'Lerner kaufen will'}.</small></label>
        <label class="field"><span>Wie sollen die Agenten handeln?</span>
          <select id="foModus-${esc(f.id)}">
            <option value="ask">Nur vorschlagen – du bestätigst jeden Handel</option>
            <option value="auto"${f.modus === 'auto' ? ' selected' : ''}>Selbst handeln – ohne Rückfrage</option>
          </select>
          <small class="hint">„Nur vorschlagen“ ist der ehrliche Anfang: Du siehst eine Woche lang, was er
            vorhat, bevor er es darf.</small></label>
      </div>
      <label class="field" style="margin-top:10px"><span>Kaufspanne – in welchem Bereich darf überhaupt
        gekauft werden? (freiwillig)</span>
        <div class="input-row">
          <span class="unit">nicht mehr kaufen ab</span>
          <input id="foAb-${esc(f.id)}" type="text" inputmode="decimal" value="0" style="max-width:4.5rem">
          <span class="unit">% unter dem heutigen Kurs, und nicht über</span>
          <input id="foBis-${esc(f.id)}" type="text" inputmode="decimal" value="0" style="max-width:4.5rem">
          <span class="unit">% darüber</span></div>
        <small class="hint">Beides <b>0 heißt aus</b> – dann entscheidet allein der ${festerPlan(f) ? 'Handelsplan' : 'Lerner'}, wie bisher.
          Sonst wird beim Kauf der heutige Kurs jedes Papiers festgehalten und daraus je ein fester
          Kurs gerechnet; die zwei Kurse stehen danach im Tagebuch des Agenten, du kannst sie also
          nachlesen. Das untere Ende ist gegen das Greifen ins fallende Messer: Unter diesem Kurs ist
          nicht mehr ein Rücksetzer im Gange, sondern etwas anderes, und der Lerner weiß davon nichts.
          Das obere Ende ist gegen das Hinterherlaufen: Was schon gelaufen ist, wird nicht mehr
          nachgekauft.<br><br>
          <b>Es gilt nur fürs Kaufen.</b> Verkaufen bleibt außerhalb der Spanne erlaubt – eine Sperre,
          die auch den Ausstieg blockiert, stünde genau dann im Weg, wenn die Notbremse greifen muss.
          Und das Kauftraining weiß von der Spanne nichts: Seine Zahlen sind ohne sie gerechnet.</small></label>
      <div class="btns" style="margin-top:10px">
        <button class="btn" data-fo-kaufen="${esc(f.id)}">Fonds kaufen</button>
      </div>
    </div>`;
  }

  // Kleine Karte wie im Training – eigene Hilfe, weil karte() hier der Fondsbogen ist.
  const karteK = (t, v, s, k = '') =>
    `<div class="probe-karte"><div class="t">${t}</div><div class="v ${k}">${v}</div>
      <div class="sub">${s}</div></div>`;

  async function fondsKaufen(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    const betrag = parseNum($(`#foBetrag-${id}`).value);
    const modus = $(`#foModus-${id}`).value;
    const kaufAbProz = Math.max(0, Math.min(90, parseNum($(`#foAb-${id}`)?.value) || 0));
    const kaufBisProz = Math.max(0, Math.min(500, parseNum($(`#foBis-${id}`)?.value) || 0));
    if (!(betrag > 0)) { toast('Betrag fehlt', 'Trag ein, wie viel Geld der Fonds bekommen soll', 'err'); return; }
    const spanne = !kaufAbProz && !kaufBisProz ? ''
      : '\n\nKaufspanne: nur kaufen'
        + (kaufAbProz ? ` ab ${p1(kaufAbProz)} % unter` : '')
        + (kaufAbProz && kaufBisProz ? ' und' : '')
        + (kaufBisProz ? ` bis ${p1(kaufBisProz)} % über` : '')
        + ' dem heutigen Kurs. Verkaufen bleibt überall erlaubt.';
    const frage = `${f.name} kaufen: ${f.papiere.length} Agenten mit zusammen ${money(betrag, f.waehrung)}.`
      + spanne
      + (modus === 'auto'
        ? '\n\nSie handeln dann OHNE Rückfrage. Wirklich so?'
        : '\n\nSie machen nur Vorschläge, die du bestätigen musst.');
    if (!await fragen(frage)) return;
    try {
      const r = await api.post('/api/agent/fonds/kaufen', { id, betrag, modus, kaufAbProz, kaufBisProz });
      await refresh();
      toast(`${f.name} läuft`, r.jeAktie ? `${r.agenten} Agenten, ${money(r.jeAktie, f.waehrung)} je Aktie` : `${r.agenten} Agenten, ${money(r.jeStufe, f.waehrung)} je Stufe`, 'ok');
      aufbauen();
      // Steht derselbe Bogen gerade unter „Handeln“, zeigte er sonst weiter das Kaufformular für
      // einen Fonds, der schon läuft – der nächste Klick liefe in einen Fehler vom Server.
      const imHandel = document.getElementById('tradeFonds');
      if (imHandel && !imHandel.classList.contains('hidden')) window.fondsKaufbogen(id, imHandel);
    } catch (e) {
      toast('Nicht gekauft', e.message, 'err');
    }
  }

  /* ───────── Fonds auflösen ─────────
     Je Aktie eine eigene Entscheidung (Server: BoersenSpielFondsAufloesen.cs). Oben steht immer, was dabei ungefähr herauskommt. */
  const AUFLOESEN = {
    verkaufen: ['Jetzt verkaufen', 'Verkauft sofort. Bei geschlossener Börse zur nächsten Öffnung. Bei weniger als 100 % bleibt der Rest in deinem Depot, und der Agent hört auf.'],
    auslaufen: ['Auslaufen lassen', 'Der Agent kauft nichts mehr. Er verkauft nach seinen eigenen Regeln und hört danach von selbst auf. Wann das ist, steht nicht fest.'],
    ziel: ['Zum Wunschkurs verkaufen', 'Legt eine Limit-Order an und beendet den Agenten. Verkauft wird erst, wenn der Kurs erreicht ist. Die Order steht unter „Orders“.'],
    behalten: ['Im Depot behalten', 'Der Agent hört auf, alle Stücke bleiben bei dir.'],
    weiter: ['Im Fonds weiterlaufen', 'Für diese Aktie ändert sich nichts. Der Fonds läuft mit ihr weiter.'],
  };
  function aufloesenZeigen(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    const P = seineAgenten(f).map(a => {
      const q = S?.quotes?.[a.symbol], kurs = q?.priceBase ?? null;
      return { a, q, kurs, wert: kurs ? a.heldQty * kurs : null, haelt: a.heldQty > 1e-9, was: a.auslaufen ? 'auslaufen' : a.heldQty > 1e-9 ? 'verkaufen' : 'behalten', anteil: '100', ziel: '' };
    });
    if (!P.length) return toast('Fonds auflösen', 'Dieser Fonds hat keine Agenten mehr.', 'err');
    const wahl = p => Object.entries(AUFLOESEN).filter(([k]) => p.haelt || k === 'behalten' || k === 'weiter').map(([k, [n]]) => `<option value="${k}"${p.was === k ? ' selected' : ''}>${!p.haelt && k === 'behalten' ? 'Agent beenden' : n}</option>`).join('');
    modal(`<h2>${esc(f.name)} auflösen</h2><p class="muted">Entscheide für jede Aktie einzeln, oder gleich für alle:</p>
      <div class="chips" id="faAlle">${['verkaufen', 'auslaufen', 'behalten', 'weiter'].map(k => `<button type="button" class="chip" data-k="${k}">Alle: ${AUFLOESEN[k][0]}</button>`).join('')}</div>
      <div style="max-height:46vh;overflow:auto;margin-top:12px">${P.map((p, i) => `<div style="padding:10px 0;border-top:1px solid var(--border)">
        <b>${esc(p.a.name)}</b> <span class="muted">${!p.haelt ? 'hält gerade nichts' : `${qf(p.a.heldQty)} Stück${p.wert == null ? ', gerade kein Kurs' : ` · ${money(p.wert, f.waehrung)} · <span class="${cls(p.wert - p.a.heldCost)}">${signed(p.wert - p.a.heldCost, v => money(v, f.waehrung))}</span>`}`}</span>
        <div class="row2" style="margin-top:6px"><label class="field"><span>Was soll passieren?</span><select data-was="${i}">${wahl(p)}</select></label>
          <label class="field" data-feld="${i}"><span></span><input inputmode="decimal" data-zahl="${i}" autocomplete="off"></label></div>
        <small class="hint" data-hint="${i}"></small></div>`).join('')}</div>
      <p id="faSumme" style="margin:12px 0" role="status"></p>
      <label class="check"><input type="checkbox" id="faWeg"> Fonds danach auch löschen, mit seinen gespeicherten Regeln</label>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="faLos"></button></div>`);
    const verkauft = p => p.haelt && (p.was === 'verkaufen' || p.was === 'ziel');
    const feld = i => {
      const p = P[i], el = $(`#modal [data-feld="${i}"]`), ein = $(`#modal [data-zahl="${i}"]`);
      el.style.visibility = verkauft(p) ? '' : 'hidden';
      el.querySelector('span').textContent = p.was === 'ziel' ? `Wunschkurs in ${p.q?.currency || f.waehrung}${p.q?.price ? ` (jetzt ${nf(2, 2).format(p.q.price)})` : ''}` : 'Wie viel Prozent?';
      ein.value = p.was === 'ziel' ? p.ziel : p.anteil;
      $(`#modal [data-was="${i}"]`).value = p.was;
      $(`#modal [data-hint="${i}"]`).textContent = !p.haelt && p.was === 'behalten' ? 'Der Agent hört auf. Zu verkaufen gibt es nichts.' : AUFLOESEN[p.was][1] + (p.was === 'auslaufen' && p.a.mode !== 'auto' ? ' Er macht nur Vorschläge: Den Verkauf musst du selbst bestätigen.' : '');
    };
    const summe = () => {
      let erloes = 0, gewinn = 0, geb = 0, ohne = 0;
      for (const p of P) if (p.haelt && p.was === 'verkaufen') {
        const t = (parseNum(p.anteil) || 0) / 100;
        if (p.wert == null) { ohne++; continue; }
        const g = fee(p.wert * t); geb += g; erloes += p.wert * t - g; gewinn += (p.wert - p.a.heldCost) * t - g;
      }
      const bleibt = P.some(p => p.was === 'weiter' || p.was === 'auslaufen');
      $('#faSumme').innerHTML = erloes || ohne ? `Sofort verkauft bringt das etwa <b>${money(erloes, f.waehrung)}</b>, davon <span class="${cls(gewinn)}">${signed(gewinn, v => money(v, f.waehrung))}</span> Gewinn oder Verlust. Gebühren: ${money(geb, f.waehrung)}.${ohne ? ` Für ${ohne} Aktien fehlt gerade der Kurs.` : ''}` : 'Es wird jetzt nichts verkauft.';
      $('#faWeg').disabled = bleibt; if (bleibt) $('#faWeg').checked = false;
      $('#faLos').textContent = P.every(p => p.was === 'weiter') ? 'Nichts ändern' : bleibt ? 'So übernehmen' : 'Fonds auflösen';
    };
    P.forEach((p, i) => {
      $(`#modal [data-was="${i}"]`).onchange = e => { p.was = e.target.value; feld(i); summe(); };
      $(`#modal [data-zahl="${i}"]`).oninput = e => { if (p.was === 'ziel') p.ziel = e.target.value; else p.anteil = e.target.value; summe(); };
      feld(i);
    });
    $$('#faAlle [data-k]').forEach(b => (b.onclick = () => { P.forEach((p, i) => { p.was = p.haelt || b.dataset.k === 'weiter' ? b.dataset.k : 'behalten'; p.anteil = '100'; feld(i); }); summe(); }));
    summe();
    $('#faLos').onclick = async () => {
      for (const p of P.filter(verkauft)) {
        const x = parseNum(p.was === 'ziel' ? p.ziel : p.anteil);
        if (!(x > 0) || (p.was === 'verkaufen' && (x < 1 || x > 100))) return toast(p.a.name, p.was === 'ziel' ? 'Gib einen Wunschkurs ein.' : 'Der Anteil muss zwischen 1 und 100 Prozent liegen.', 'err');
      }
      $('#faLos').disabled = true;
      try {
        const r = await api.post('/api/agent/fonds/aufloesen', { id, loeschen: $('#faWeg').checked, papiere: P.map(p => ({ agent: p.a.id, was: p.was, ...(!verkauft(p) ? (p.was === 'ziel' || p.was === 'verkaufen' ? { was: 'behalten' } : {}) : p.was === 'ziel' ? { kurs: parseNum(p.ziel) } : { anteil: parseNum(p.anteil) }) })) });
        closeModal(); await refresh(); aufbauen();
        const t = [[r.sofort, 'verkauft'], [r.wartend, 'werden zur Börsenöffnung verkauft'], [r.ziele, 'warten auf den Wunschkurs'], [r.auslaufend, 'laufen aus'], [r.behalten, 'bleiben im Depot']].filter(x => x[0]).map(x => `${x[0]} ${x[1]}`);
        toast(r.laeuft ? `${r.name} geändert` : `${r.name} aufgelöst${r.geloescht ? ' und gelöscht' : ''}`, [t.join(', '), ...r.hinweise].filter(Boolean).join('. ') || 'Keine Aktien betroffen', r.hinweise.length ? '' : 'ok');
      } catch (e) { $('#faLos') && ($('#faLos').disabled = false); toast('Nicht aufgelöst', e.message, 'err'); }
    };
  }

  async function fondsStoppen(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    if (!await fragen(`${f.name} anhalten? Seine Agenten werden entfernt. Die gekauften Stücke bleiben im Depot `
      + 'liegen – sie gehören dir und werden nicht verkauft.')) return;
    try {
      const r = await api.post('/api/agent/fonds/stoppen', { id });
      await refresh();
      toast(`${f.name} angehalten`, r.offen > 0
        ? `${r.entfernt} Agenten entfernt · ${money(r.offen, f.waehrung)} bleiben im Depot liegen`
        : `${r.entfernt} Agenten entfernt`, 'ok');
      aufbauen();
    } catch (e) {
      toast('Nicht angehalten', e.message, 'err');
    }
  }

  /// Aus mehreren Ergebnissen zusammengestellt: Jedes Papier hat eigene Regeln (q.regeln)
  const gemischt = f => (f.papiere || []).some(q => q.regeln || q.saetze?.length || q.paket);
  /// Aus „Kaufsätze Bruteforce“ (kaufsuche.js → fondsAnlegen): je Aktie ein gefundenes Satzpaar, kein Lerner, keine Stufen
  const ausPaketen = f => (f.papiere || []).length > 0 && f.papiere.every(q => q.paket);
  /// Feste Handelspläne aus „Auf Zeitspanne prüfen“ statt eines Lerners
  const festerPlan = f => (f.papiere || []).length > 0 && f.papiere.every(q => q.saetze?.length);
  const regelText = q => (q.regeln ? `<br><span class="muted">Takt ${esc(q.regeln.taktName)}, ${q.regeln.stufen} Stufen, ${q.regeln.verlust ? `Notbremse ${p1(q.regeln.verlust)} %` : 'keine Notbremse'}${q.regeln.verkaufAnteil < 100 ? `, Verkauf je ${p1(q.regeln.verkaufAnteil)} %` : ''}${q.regeln.pruefung ? `, Prüfteil ${proz(q.regeln.pruefung.ertrag)} (Halten ${proz(q.regeln.pruefung.haltenErtrag)})` : ''}</span>` : '');
  /// Vom Nutzer festgelegte Handelsweise dieses Papiers (q.eigen, Fenster „Wie soll er handeln?“)
  const eigenText = q => (q.eigen ? `<br><b>Von dir geändert:</b> ${q.eigen.art === 'q' ? 'Der Lerner entscheidet' : 'Deine Sätze entscheiden'}<br>
    <span class="muted">${q.eigen.saetze.length ? q.eigen.saetze.map(esc).join('<br>') : 'ohne Verkaufssätze'}</span>` : '');
  const handelnKnopf = f => (kann('fondshandeln') ? `<button class="btn${f.laeuft ? '' : ' ghost'}" data-fo-handeln="${esc(f.id)}">Wie soll er handeln?</button>` : '');
  function kartePaket(f) {
    const pr = f.pruefung, papiere = f.papiere, saetze = (ab, l) => `${l.length > 1 ? `<b>${esc(ab)}</b><br>` : ''}${l.map(esc).join('<br>')}`;
    return `<div class="panel" id="fonds-${esc(f.id)}">
      <div class="panel-head"><h2>${esc(f.name)}</h2><button class="btn ghost small" data-fo-weg="${esc(f.id)}" style="margin-left:auto">✕ Löschen</button>
        <span class="muted" style="flex-basis:100%">Aus „Kaufsätze Bruteforce“ · ${papiere.length === 1 ? 'eine Aktie' : `${papiere.length} Aktien`} · angelegt ${dt(f.created, false)}</span></div>
      <div class="table-wrap"><table class="tbl ks-umbruch"><thead><tr><th>Aktie</th><th>Kaufen, wenn</th><th>Alles verkaufen, wenn</th></tr></thead><tbody>${papiere.map(q => `<tr><td><b>${esc(q.name || q.symbol)}</b><div class="sub">Profil „${esc(q.einstellung)}“</div></td>
        <td>${saetze(q.paketText.kaufRegel, q.paketText.kauf)}</td><td>${saetze(q.paketText.verkaufRegel, q.paketText.verkauf)}<div class="sub">${esc(q.paketText.betrag)}</div></td></tr>`).join('')}</tbody></table></div>
      ${pr ? `<div class="probe-karten" style="margin-top:12px">
        ${karteK('Zwei Monate vor dem Anlegen', proz(pr.ertrag), `im Schnitt, ${nf(0).format(pr.kaeufe)} Käufe, ${nf(0).format(pr.verkaeufe)} Verkäufe`, klasse(pr.ertrag))}
        ${karteK('Nur halten', proz(pr.haltenErtrag), 'mit gleich viel Geld in der Aktie', klasse(pr.haltenErtrag))}
        ${karteK('Unterschied', proz(pr.ertrag - pr.haltenErtrag), 'danach wurde ausgesucht', klasse(pr.ertrag - pr.haltenErtrag))}</div>
        <p class="muted" style="margin:10px 0 0">Das heißt: So hätten die Sätze in der Zeit gehandelt, nach der sie ausgesucht wurden. Ein Beweis für später ist das nicht. Was der Fonds wirklich verdient, steht bei „Gewinn / Verlust“, sobald er läuft.</p>` : ''}
      ${kaufBlock(f, papiere, f.start)}
      <div class="btns" style="margin-top:14px">${kann('fondsbearbeiten') ? `<button class="btn ghost" data-fo-aendern="${esc(f.id)}">Umbenennen</button>` : ''}<button class="btn ghost" data-fo-weg="${esc(f.id)}">Löschen</button></div>
      <div id="foAendern-${esc(f.id)}"></div>
      <small class="hint">Jeder Agent schaut alle vier Stunden nach, genau wie die Suche, und hat seinen eigenen Anteil am Geld. Umgeschichtet wird nicht. Sucht „Kaufsätze Bruteforce“ weiter, ändert das diesen Fonds nicht.</small>
    </div>`;
  }
  function karte(f) {
    if (f.gemeinsam) return karteGemeinsam(f);
    if (ausPaketen(f)) return kartePaket(f);
    const pr = f.pruefung;
    const papiere = f.papiere || [];
    const imMarkt = f.einsatz * f.stufen * papiere.length;
    // Beim Sortieren nach Wertsteigerung sagt die Karte, WELCHE Zahl sie an diese Stelle gebracht
    // hat – echter Gewinn oder Rückrechnung. Ohne das stünden beide wortlos untereinander.
    const w = foSortierung === 'wert' ? wertsteigerung(f) : null;
    // Das Löschkreuz steht OBEN in der Karte, nicht nur unten in der Knopfzeile. Dort war es zwar
    // immer schon, aber hinter dem ganzen Kaufbogen und hinter vielen Knöpfen –
    // bei einem Korb aus sechs Papieren musste man dafür an der halben Seite vorbeiscrollen.
    const laeuftJetzt = !!f.laeuft || (f.agentIds || []).length > 0;
    return `<div class="panel" id="fonds-${esc(f.id)}">
      <div class="panel-head"><h2>${esc(f.name)}</h2>
        <button class="btn ghost small" data-fo-weg="${esc(f.id)}" style="margin-left:auto"
          title="${laeuftJetzt
            ? 'Dieser Fonds läuft – erst anhalten, dann löschen'
            : 'Diesen Fonds löschen'}">✕ Löschen</button>
        <span class="muted" style="flex-basis:100%">${f.art === 'korb' ? 'Korb aus ' + papiere.length + ' Wertpapieren' : 'Ein Wertpapier'}
          · Takt ${esc(f.taktName || f.takt)} · angelegt ${dt(f.created, false)}${
          w && w.wert !== null
            ? ` · <b class="${klasse(w.wert)}">${proz(w.wert)}</b> ${
                w.art === 'echt' ? 'echter Gewinn seit dem Kauf' : 'im Prüfteil (Rückrechnung)'}`
            : w ? ' · keine Zahl zum Ordnen' : ''}</span></div>

      <p class="muted" style="margin:0 0 10px">${papiere.map(q => `<b>${esc(q.name || q.symbol)}</b>`).join(' · ')}
        <br>Trainiert über ${dt(f.von, false)} bis ${dt(f.bis, false)}${gemischt(f) ? ', jede Aktie für sich.' : `
        (${nf(0).format(f.takteLernen)} Takte lernen, ${nf(0).format(f.taktePruefen)} prüfen).`}</p>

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
        <tr><th>Wertpapier</th><th>${festerPlan(f) ? 'Handelsplan' : 'Einstellung des Lerners'}</th><th class="r">Beitrag</th>
          <th class="r">im Depot</th><th class="r">gemessen</th></tr>
        ${papiere.map(q => `<tr>
          <td><b>${esc(q.name || q.symbol)}</b><br><span class="muted">${esc(q.symbol)}</span></td>
          <td>${q.abgeleitet ? '★ ' : ''}${esc(q.einstellung)}<br>
            <span class="muted">${q.saetze?.length ? q.saetze.map(esc).join('<br>') : `Lernfenster ${nf(0).format(q.lernfenster)} Takte,
            ${nf(0).format(q.episoden)} Durchgänge${q.pause > 0
              ? `, Pause ${nf(0).format(q.pause)} Takte` : ''}`}</span>${regelText(q)}${eigenText(q)}</td>
          <td class="r ${klasse(q.beitrag)}">${q.beitrag ? signed(q.beitrag, v => money(v, f.waehrung)) : '–'}</td>
          <td class="r">${q.haltAnteil ? p1(q.haltAnteil) + ' %' : '–'}</td>
          <td class="r">${q.schwankung ? nf(0).format(q.schwankung) + ' % Schwankung' : '–'}${q.verlustVorschlag
            ? `<br><span class="muted">Notbremse: ${p1(q.verlustVorschlag)} % hätten gepasst</span>` : ''}</td>
          </tr>`).join('')}
      </table></div>

      <p class="muted" style="margin:10px 0 0">Startguthaben ${money(f.start, f.waehrung)},
        ${money(f.einsatz, f.waehrung)} je Stufe und Papier, ${f.stufen} Stufen – höchstens
        ${money(imMarkt, f.waehrung)} im Markt. ${gemischt(f) ? 'Notbremse, Takt und Stufen hat jede Aktie selbst (Tabelle)' : `Notbremse bei ${p1(f.verlust)} % Verlust`}${
          f.verkaufAnteil < 100 ? `, Verkauf von je ${p1(f.verkaufAnteil)} % des Bestands` : ''}.
        ${f.angelegt ? `<br>Daraus wurden schon <b>${f.angelegt}-mal Agenten angelegt</b>.` : ''}
        ${f.notiz ? `<br><span class="muted">${esc(f.notiz)}</span>` : ''}</p>

      ${papiere.some(q => q.eigen) ? '<p class="warn">Du hast geändert, wie dieser Fonds handelt. Die Zahlen oben stammen aus dem Training und gelten nur für die alten Regeln.</p>' : ''}
      ${kaufBlock(f, papiere, imMarkt)}

      <div class="btns" style="margin-top:14px">
        ${handelnKnopf(f)}
        ${!kann('fondskaufen')
          ? `<button class="btn" data-fo-agenten="${esc(f.id)}">Agenten anlegen (${papiere.length})</button>`
          : ''}
        ${f.takt !== TAKT_AGENT && !gemischt(f)
          ? `<button class="btn ghost" data-fo-umrechnen="${esc(f.id)}"
              title="Dieselben Papiere und denselben Zeitraum im Tagestakt neu durchrechnen und als neuen Fonds aufheben"
              >Im Tagestakt neu rechnen</button>`
          : ''}
        ${gemischt(f) ? '' : `<button class="btn ghost" data-fo-laden="${esc(f.id)}">Ins Kauftraining laden</button>`}
        <button class="btn ghost" data-fo-as="${esc(f.id)}" data-fo-sym="*"
          title="Wertpapiere, Zeitraum und Takt dieses Fonds übernehmen">Auf Zeitspanne prüfen</button>
        ${kann('fondsbearbeiten') ? `<button class="btn ghost" data-fo-aendern="${esc(f.id)}"
          >Bearbeiten</button>` : ''}
        <button class="btn ghost" data-fo-weg="${esc(f.id)}">Löschen</button>
      </div>
      <div id="foAendern-${esc(f.id)}"></div>
      <small class="hint">Gekauft wird je Wertpapier ein Agent mit seiner eigenen Einstellung; zusammen
        sind sie der Fonds.${festerPlan(f) ? ' Wie in der Prüfung macht jeder höchstens einen Schritt je Takt.' : f.takt === TAKT_AGENT ? '' : ` Jeder von ihnen denkt im Takt „${
          esc(f.taktName || f.takt)}“ – genau dem, in dem hier gerechnet wurde. Ein Lernfenster von ${
          nf(0).format(papiere[0]?.lernfenster || 0)} Takten heißt dort dasselbe wie hier. Nachgeschaut wird
        trotzdem fortlaufend; der Takt sagt, wie grob der Lerner die Welt sieht, nicht wie oft er hinsieht.`}
        ${f.takt !== TAKT_AGENT && !festerPlan(f)
          ? '<br>Der Kursdienst reicht in feinen Takten weniger weit zurück als im Tagestakt. Lernt ein '
            + 'Agent deshalb zu wenig, steht das bei ihm als Hinweis – dann hilft „Im Tagestakt neu rechnen“.'
          : ''}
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
    const f = alle().find(x => x.id === id);
    if (!f) return;
    const schon = (S?.agents || []).filter(a => f.papiere.some(q => q.symbol === a.symbol));
    const frage = `Aus ${f.name} werden ${f.papiere.length} Agenten angelegt – einer je Wertpapier.`
      + (schon.length
        ? `\n\nFür ${[...new Set(schon.map(a => a.symbol))].join(', ')} gibt es schon einen Agenten. Das `
          + 'geht: Jeder führt seinen eigenen Bestand und verkauft höchstens die eigenen Stücke. Es werden '
          + 'also zusätzliche Agenten, keine Ersatz-Agenten.'
        : '')
      + '\n\nSie machen zunächst nur Vorschläge und handeln nichts von allein.';
    if (!await fragen(frage)) return;

    let gemacht = 0;
    const fehler = [];
    for (const q of f.papiere) {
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
          q: { lernfenster: q.lernfenster, episoden: q.episoden, neuAlle: q.neuAlle || 20, weitblick: q.weitblick || 0, fein: !!q.fein, wissen: !!q.wissen },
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
    aufbauen();
    if (gemacht) $('#agentPanel').scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  /* In einem Klick kaufbar machen: im Tagestakt neu rechnen, aufheben, Kaufbogen öffnen.
     Die Arbeit macht das Kauftraining (training.js → trainingNeuRechnen); hier steht nur der
     Knopf, weil hier die Stelle ist, an der man merkt, dass es nicht geht. */
  function umrechnen(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    if (!window.trainingNeuRechnen) { toast('Noch nicht bereit', 'Bitte die Seite einmal neu laden.', 'err'); return; }
    window.trainingNeuRechnen(f, TAKT_AGENT);
  }

  /* Den Fonds zurück ins Kauftraining legen: dieselben Papiere, derselbe Takt, dieselben
     Beträge. Das Formular steht dort, ein zweites hier wäre dieselbe Sache ein zweites Mal. */
  function laden(id, tagestakt = false) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    if (!window.trainingFuellen) { toast('Noch nicht bereit', 'Bitte die Seite einmal neu laden.', 'err'); return; }
    window.trainingFuellen(f, tagestakt);
  }

  /* Einen Fonds oder eines seiner Papiere in den Reiter „Auf Zeitspanne prüfen“ übernehmen (autosaetze.js).
     Nur Wertpapiere, genauer Zeitraum und Takt: Auf denselben Kursen sind die Ergebnisse vergleichbar. */
  function zuAutoSaetzen(id, symbol) {
    const f = alle().find(x => x.id === id);
    if (!f || !window.zeitspannePruefen) return;
    const jahre = f.von > 0 && f.bis > f.von ? (f.bis - f.von) / (365.25 * 24 * 3600) : 0;
    window.zeitspannePruefen({ papiere: (f.papiere || []).filter(q => symbol === '*' || q.symbol === symbol), jahre, von: f.von, bis: f.bis,
      takt: f.takt, taktName: f.taktName, woher: `aus deinem Fonds „${f.name}“` });
  }

  /// Von außen (Depot, Suchleiste): den Reiter öffnen und zu diesem Fonds springen.
  window.fondsOeffnen = id => {
    setView('fonds');
    // Zweiter Versuch im nächsten Bild: Kommt der Aufruf direkt nach dem Anlegen eines Fonds, ist
    // die Karte im Augenblick des Wechsels unter Umständen noch nicht gezeichnet.
    const hin = () => {
      const el = $('#fonds-' + (id || ''));
      if (el) el.scrollIntoView({ behavior: 'smooth', block: 'start' });
      return !!el;
    };
    if (!hin()) requestAnimationFrame(hin);
  };

  /* ───────── Einen Fonds nachträglich ändern ─────────

     Zwei Fälle, und der Unterschied ist wichtig genug, um ihn im Formular zu zeigen:

     Vor dem Kauf ist der Fonds nur ein Zettel – da lässt sich alles Sinnvolle ändern.

     Im Betrieb hängen an ihm Agenten mit offenen Positionen. Dann gehen nur die Regeln, die ein
     Agent von Takt zu Takt ohnehin neu liest, und sie werden in einem Zug auch IN die Agenten
     geschrieben. Sonst stünde im Fonds etwas anderes als das, wonach gehandelt wird – das wäre
     schlimmer als gar keine Änderung. Einsatz, Stufenzahl, Rasterweite und Stufenprofil bleiben
     gesperrt: Der Einsatz steckt in offenen Positionen, das Raster in den gelernten Tabellen.

     Die Wertpapiere selbst lassen sich nie tauschen. An ihnen hängen die Zahlen aus dem Training;
     tauscht man eines aus, stünden darüber weiter die Zahlen eines Laufs, der es nie gesehen hat.
     Dann löge der Fonds über sich selbst. Dafür gibt es „Ins Kauftraining laden“. */
  function aendernZeigen(id) {
    const f = alle().find(x => x.id === id);
    const ziel = $('#foAendern-' + id);
    if (!f || !ziel) return;
    if (ziel.innerHTML) { ziel.innerHTML = ''; return; }
    if (gemischt(f)) {
      ziel.innerHTML = `<div class="lernbox" style="margin:10px 0 0"><label class="field"><span>Name</span><input id="foNa-${esc(f.id)}" type="text" maxlength="60" value="${esc(f.name || '')}"></label>
        <p class="muted">Jede Aktie hat hier ihre eigenen Regeln, deshalb lässt sich an dieser Stelle nur der Name ändern.${kann('fondshandeln') && !ausPaketen(f) ? ' Die Regeln änderst du mit dem Knopf „Wie soll er handeln?“.' : ''}</p>
        <div class="btns"><button type="button" class="btn" data-fo-name>Speichern</button></div></div>`;
      ziel.querySelector('[data-fo-name]').onclick = async () => {
        try { const r = await api.post('/api/agent/fonds/bearbeiten', { id, name: $('#foNa-' + id).value.trim() || f.name }); await refresh(); toast(`${r.name} geändert`, '', 'ok'); }
        catch (e) { toast('Nicht geändert', e.message, 'err'); }
      };
      return;
    }
    const laeuft = !!f.laeuft || (f.agentIds || []).length > 0;
    const z = (x, v) => (x === undefined || x === null ? v : x);
    ziel.innerHTML = `<div class="lernbox" style="margin:10px 0 0">
      <p style="margin:0 0 8px"><b>${esc(f.name)} bearbeiten.</b>
        ${laeuft
          ? `Dieser Fonds <b>läuft</b>. Änderbar sind deshalb nur die Regeln, die seine
             ${nf(0).format((f.agentIds || []).length)} Agenten ohnehin bei jedem Takt neu lesen –
             und sie werden sofort auch in die Agenten geschrieben. Einsatz, Stufenzahl,
             Rasterweite, Stufenprofil und Verlustgrenze bleiben gesperrt: Der Einsatz steckt in
             offenen Positionen, das Raster in den gelernten Tabellen, und die Verlustgrenze ist
             bei jedem Agenten eine eigene Regel.`
          : 'Noch nicht gekauft – hier lässt sich alles Sinnvolle ändern.'}</p>
      <div class="row2">
        <label class="field"><span>Name</span>
          <input id="foNa-${esc(f.id)}" type="text" maxlength="60" value="${esc(f.name || '')}"></label>
        ${laeuft
          ? `<div class="field"><span>Verlustgrenze</span>
              <p class="muted" style="margin:4px 0 0">${nf(2).format(f.verlust || 0)} % –
              <b>im Betrieb hier nicht änderbar.</b> Bei einem laufenden Agenten ist die Notbremse
              keine Zahl, sondern eine eigene Regel, die ihre Treffer mitzählt und im Reiter
              „Laufende Agenten“ von Hand geändert worden sein kann. Sie von hier aus zu überschreiben
              würfe beides weg. Du änderst sie mit „Wie soll er handeln?“.</p></div>`
          : `<label class="field"><span>Verlustgrenze (0 = aus)</span>
              <input id="foVl-${esc(f.id)}" type="number" min="0" max="90" step="0.5" value="${z(f.verlust, 0)}">
              <small class="muted">Prozent unter dem Einstand</small></label>`}
      </div>
      <div class="row2">
        <label class="field"><span>Beim Verkaufen höchstens</span>
          <input id="foVa-${esc(f.id)}" type="number" min="1" max="100" step="1" value="${z(f.verkaufAnteil, 100)}">
          <small class="muted">Prozent des Bestands</small></label>
        <label class="field"><span>Kauffreude</span>
          <input id="foKf-${esc(f.id)}" type="number" min="0" max="100" step="1" value="${z(f.kaufFreude, 0)}">
          <small class="muted">0 = aus</small></label>
      </div>
      <div class="row2">
        <label class="field"><span>Mindesthaltedauer</span>
          <input id="foMh-${esc(f.id)}" type="number" min="0" max="2000" step="1" value="${z(f.mindestHalten, 0)}">
          <small class="muted">Takte, 0 = keine</small></label>
        <label class="field"><span>Sturmwarnung</span>
          <input id="foSf-${esc(f.id)}" type="number" min="0" max="10" step="0.25" value="${z(f.sturmFaktor, 0)}">
          <small class="muted">Vielfaches der üblichen Bewegung, 0 = aus</small></label>
      </div>
      <label class="zeile"><input type="checkbox" id="foSr-${esc(f.id)}" ${f.sturmRaus ? 'checked' : ''}>
        <span>Im Sturm auch aussteigen (sonst nur nicht einsteigen)</span></label>
      ${laeuft ? '' : `<div class="row2" style="margin-top:6px">
        <label class="field"><span>Startguthaben</span>
          <input id="foSt-${esc(f.id)}" type="number" min="100" step="100" value="${z(f.start, 10000)}"></label>
        <label class="field"><span>Einsatz je Stufe</span>
          <input id="foEi-${esc(f.id)}" type="number" min="1" step="1" value="${z(f.einsatz, 0)}"></label>
      </div>
      <div class="row2">
        <label class="field"><span>Stufenzahl</span>
          <input id="foSz-${esc(f.id)}" type="number" min="1" max="8" step="1" value="${z(f.stufen, 1)}"></label>
        <label class="field"><span>Rasterweite</span>
          <input id="foRw-${esc(f.id)}" type="number" min="0.1" max="6" step="0.05" value="${z(f.rasterWeite, 1)}">
          <small class="muted">Ändert, welche Tabellen der Agent beim Kauf lernt</small></label>
      </div>`}
      <label class="field" style="margin-top:6px"><span>Notiz</span>
        <input id="foNo-${esc(f.id)}" type="text" maxlength="400" value="${esc(f.notiz || '')}"></label>
      <div class="btns" style="margin-top:10px">
        <button class="btn" data-fo-aendernab="${esc(f.id)}">Änderungen übernehmen</button>
        <button class="btn ghost" data-fo-aendernzu="${esc(f.id)}">Abbrechen</button>
      </div>
      <small class="hint">Die <b>Wertpapiere</b> lassen sich hier nicht tauschen. An ihnen hängen die
        Zahlen aus dem Training – tauschtest du eines aus, stünden darüber weiter die Zahlen eines
        Laufs, der es nie gesehen hat, und der Fonds löge über sich selbst. Für eine andere Mischung
        nimm „Ins Kauftraining laden“ und rechne neu.</small>
    </div>`;
    verdrahten(ziel);
  }

  async function aendernSenden(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    const laeuft = !!f.laeuft || (f.agentIds || []).length > 0;
    const num = (sel, fallback) => {
      const el = $(sel);
      if (!el) return undefined;
      const v = parseFloat(String(el.value).replace(',', '.'));
      return Number.isFinite(v) ? v : fallback;
    };
    const daten = {
      id,
      name: ($('#foNa-' + id)?.value || '').trim() || f.name,
      notiz: $('#foNo-' + id)?.value || '',
      verkaufAnteil: num('#foVa-' + id, f.verkaufAnteil),
      kauffreude: num('#foKf-' + id, f.kaufFreude),
      mindestHalten: num('#foMh-' + id, f.mindestHalten),
      sturmFaktor: num('#foSf-' + id, f.sturmFaktor),
      sturmRaus: !!$('#foSr-' + id)?.checked,
    };
    // Die gesperrten Felder gar nicht erst mitschicken, wenn er läuft: Der Server weist eine
    // Anfrage, die sie enthält, zurück – und zwar absichtlich, damit nichts still verschluckt wird.
    if (!laeuft) {
      daten.verlust = num('#foVl-' + id, f.verlust);
      daten.start = num('#foSt-' + id, f.start);
      daten.einsatz = num('#foEi-' + id, f.einsatz);
      daten.stufen = num('#foSz-' + id, f.stufen);
      daten.rasterWeite = num('#foRw-' + id, f.rasterWeite);
    }
    try {
      const r = await api.post('/api/agent/fonds/bearbeiten', daten);
      await refresh();
      toast(`${r.name} geändert`, r.hinweis || 'Übernommen', 'ok');
    } catch (e) { toast('Nicht geändert', e.message, 'err'); }
  }

  /* ───────── „Wie soll er handeln?“ ─────────
     Je Wertpapier: Der Lerner entscheidet (Sätze sind nur sein Schutz) oder allein die Sätze des Nutzers. Der Server sagt, was gerade
     wirklich gilt, und bekommt nur die geänderten Papiere zurück. Satzfeld und Baukasten stammen aus agent.js. */
  async function handelnZeigen(id) {
    const H = window.satzHelfer;
    let d;
    try { d = await api.get('/api/agent/fonds/handeln?id=' + encodeURIComponent(id)); } catch (e) { toast('Fehler', e.message, 'err'); return; }
    const P = d.papiere.map(p => ({ ...p, alt: JSON.stringify([p.art, p.saetze]) }));
    const neu = p => JSON.stringify([p.art, p.saetze]) !== p.alt;
    let i = 0;
    modal(`<h2>${esc(d.name)}: Wie soll er handeln?</h2>
      ${P.length > 1 ? '<div class="chips links" id="fhWahl"></div>' : ''}
      <h3 class="dialog-h3" id="fhName"></h3>
      <div class="typ-wahl" id="fhArt" style="grid-template-columns:1fr 1fr">
        <button type="button" class="typ-karte" data-art="q"><b>Der Lerner entscheidet</b><span>Er kauft und verkauft, wie er es gelernt hat. Du gibst nur Verkaufssätze als Schutz mit.</span></button>
        <button type="button" class="typ-karte" data-art="saetze"><b>Meine Sätze entscheiden</b><span>Du bestimmst selbst, wann gekauft und wann verkauft wird.</span></button>
      </div>
      <p class="muted" id="fhInfo"></p>
      <label class="field"><span id="fhTitel"></span>
        <textarea id="fhSaetze" rows="5" spellcheck="false"></textarea>
        <small class="hint">Ein Satz je Zeile. Verkaufssätze haben Vorrang; greifen mehrere, gilt der oberste.</small></label>
      <div class="satz-deutung" id="fhDeutung"></div>
      ${H.baukasten('fh')}
      <details class="baukasten"><summary>Beispielsätze</summary><div class="chips links" id="fhBeispiele"></div></details>
      <div class="btns">
        ${P.length > 1 ? `<button type="button" class="btn ghost small" id="fhAlle">Für alle ${P.length} Aktien übernehmen</button>` : ''}
        <button type="button" class="btn ghost small" id="fhZurueck">Wieder wie trainiert</button>
      </div>
      <label class="field" style="margin-top:14px"><span>Darf er selbst handeln?</span><select id="fhModus">
        ${d.modus === 'gemischt' ? '<option value="" selected>Je Aktie verschieden – so lassen</option>' : ''}
        <option value="ask"${d.modus === 'ask' ? ' selected' : ''}>Nur vorschlagen – du bestätigst jeden Handel</option>
        <option value="auto"${d.modus === 'auto' ? ' selected' : ''}>Selbst handeln – ohne Rückfrage</option></select></label>
      <div class="btns"><button class="btn ghost" data-close>Abbrechen</button><button class="btn" id="fhSpeichern">Speichern</button></div>`);
    $('#fhBauMass option[value="zuversicht"]')?.remove();      // ein Fonds hat keinen Lern-Agenten
    const feld = $('#fhSaetze');
    const zeilen = () => feld.value.split('\n').map(z => z.trim()).filter(Boolean);
    const wahl = () => {
      if (!$('#fhWahl')) return;
      $('#fhWahl').innerHTML = P.map((p, k) => `<button type="button" class="chip${k === i ? ' on' : ''}" data-k="${k}">${esc(p.name)}${neu(p) ? ' ✎' : ''}</button>`).join('');
      $$('#fhWahl [data-k]').forEach(b => (b.onclick = () => { i = +b.dataset.k; zeigen(); }));
    };
    let warten = 0;
    const deuten = () => {
      clearTimeout(warten);
      warten = setTimeout(async () => {
        const p = P[i], regeln = await H.pruefen(feld.value, $('#fhDeutung'));
        if (p !== P[i] || !$('#fhDeutung')) return;
        const kauf = regeln.some(r => r.ok && r.side === 'buy'), verkauf = regeln.some(r => r.ok && r.side === 'sell');
        const sagt = p.art === 'q' && kauf ? 'Kaufsätze wirken hier nicht: Entscheidet der Lerner, kauft nur er. Nimm den Kaufsatz heraus oder wähle „Meine Sätze entscheiden“.'
          : p.art === 'q' && !verkauf ? 'Ohne Verkaufssatz gibt es keine Notbremse.'
          : p.art === 'saetze' && verkauf && !kauf ? 'Ohne Kaufsatz kauft er nichts mehr, er verkauft nur noch.' : '';
        if (sagt) $('#fhDeutung').insertAdjacentHTML('beforeend', `<p class="warn">${sagt}</p>`);
      }, 350);
    };
    const geschrieben = () => { P[i].saetze = zeilen(); wahl(); deuten(); };
    const artZeigen = () => {
      const p = P[i], q = p.art === 'q';
      $$('#fhArt [data-art]').forEach(b => b.classList.toggle('an', b.dataset.art === p.art));
      $('#fhArt').hidden = p.trainiertArt === 'saetze';          // fester Plan: Es gibt keinen Lerner
      $('#fhArt').style.display = p.trainiertArt === 'saetze' ? 'none' : '';
      $('#fhTitel').textContent = q ? 'Verkaufssätze zum Schutz' : 'Deine Kauf- und Verkaufssätze';
      $('#fhInfo').textContent = q ? (p.kaufSatz ? `Aus dem Training gehört dazu: ${p.kaufSatz}` : '')
        : `Der Fonds rechnet im Takt „${p.takt}“: Je Takt macht er höchstens einen Schritt, bei längeren Takten einen am Tag. ${p.stufen > 1
          ? `Sein Geld ist auf ${p.stufen} Käufe verteilt, danach kauft er erst nach einem Verkauf wieder.`
          : 'Er kauft nur einmal mit seinem ganzen Geld. Nachkaufen geht erst nach einem Verkauf.'}${p.pause > 0
          ? ` Hat er alles verkauft, wartet er ${p.pause} ${/^1 Tag$/.test(p.takt) ? 'Börsentage' : `Takte (je ${p.takt})`}, bevor er wieder kauft.` : ''}`;
      const was = $('#fhBauWas'), kaufen = was.querySelector('[value="kaufen"]');
      kaufen.disabled = q;
      if (q && was.value === 'kaufen') { was.value = 'verkaufen'; was.onchange(); }
      $('#fhBeispiele').innerHTML = H.beispiele.filter(b => !/zuversicht/i.test(b) && (!q || /verkaufen/i.test(b)))
        .map(b => `<button type="button" class="chip" data-satz="${esc(b)}">+ ${esc(b)}</button>`).join('');
      H.beispieleVerdrahten($('#fhBeispiele'), feld, geschrieben);
    };
    const zeigen = () => {
      $('#fhName').textContent = P[i].name + (P[i].haelt ? ' (gerade im Depot)' : '');
      feld.value = P[i].saetze.join('\n');
      wahl(); artZeigen(); deuten();
    };
    H.baukastenVerdrahten('fh', feld, geschrieben);
    feld.oninput = geschrieben;
    $$('#fhArt [data-art]').forEach(b => (b.onclick = () => { P[i].art = b.dataset.art; wahl(); artZeigen(); deuten(); }));
    $('#fhZurueck').onclick = () => { P[i].art = P[i].trainiertArt; P[i].saetze = [...P[i].trainiert]; zeigen(); };
    if ($('#fhAlle')) $('#fhAlle').onclick = () => {
      const { art, saetze } = P[i], ohne = art === 'q' ? P.filter(p => p.trainiertArt === 'saetze') : [];
      P.forEach(p => { if (!ohne.includes(p)) { p.art = art; p.saetze = [...saetze]; } });
      wahl();
      toast('Für alle übernommen', ohne.length ? `Außer ${ohne.map(p => p.name).join(', ')}: ohne Lerner` : 'Gilt erst nach dem Speichern', 'ok');
    };
    $('#fhSpeichern').onclick = async () => {
      const papiere = P.filter(neu).map(p => ({ symbol: p.symbol, art: p.art, saetze: p.saetze }));
      const modus = $('#fhModus').value, anders = modus && modus !== d.modus;
      if (!papiere.length && !anders) { closeModal(); toast('Nichts geändert', '', 'ok'); return; }
      if (d.laeuft && modus !== 'ask' && !await fragen(`${d.name} läuft und handelt ohne Rückfrage. Trifft einer der Sätze schon jetzt zu, `
        + 'kauft oder verkauft er vielleicht sofort. Wirklich so?')) return;
      try {
        const r = await api.post('/api/agent/fonds/handeln', { id, papiere, ...(anders ? { modus } : {}) });
        closeModal();
        await refresh();
        toast(`${r.name} geändert`, r.agenten ? `Gilt ab sofort für ${r.agenten} ${r.agenten === 1 ? 'laufenden Agenten' : 'laufende Agenten'}` : d.laeuft ? 'Gilt ab sofort' : 'Gilt, sobald du ihn kaufst', 'ok');
      } catch (e) { toast('Nicht geändert', e.message, 'err'); }
    };
    zeigen();
  }

  async function loeschen(id) {
    const f = alle().find(x => x.id === id);
    if (!f) return;
    const ag = seineAgenten(f);
    // Einen laufenden Fonds weist der Server ohnehin ab (BoersenSpielFonds.FondsLoeschenAsync) –
    // er würde seine Agenten als Waisen zurücklassen. Das hier zu sagen, bevor man klickt, ist
    // besser, als es hinterher als Fehlermeldung zu lesen.
    if (f.laeuft || ag.length > 0) {
      toast(`${f.name} läuft noch`,
        `${ag.length} ${ag.length === 1 ? 'Agent handelt' : 'Agenten handeln'} für ihn. `
        + 'Halte ihn erst an – dann sind auch seine Agenten weg und er lässt sich löschen.', 'err');
      return;
    }
    if (!await fragen(`${f.name} löschen?\n\n`
      + 'Weg ist dann die Aufzeichnung: welche Wertpapiere zusammen trainiert wurden, welche '
      + 'Einstellung jeder Lerner bekam und was im Prüfteil herauskam. Die Nummer wird nicht '
      + 'wieder vergeben.\n\n'
      + 'Nicht betroffen: dein Depot, dein Geld und alle Agenten, die nicht zu diesem Fonds '
      + 'gehören. Ein Fonds besitzt nichts.')) return;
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
    if (b) b.textContent = alle().length || '';
    if (v === 'fonds') aufbauen();
  };
})();
