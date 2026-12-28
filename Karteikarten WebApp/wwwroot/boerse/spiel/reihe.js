/* ───────── Massenabfertigung: ein ganzer Index durch die Automatik ─────────

   Das Kauftraining im Automatik-Modus nacheinander über jedes Wertpapier eines Index laufen
   lassen und am Ende eine Rangliste bekommen. Server: Services/Boerse/BoersenSpielReihe.cs.

   WARUM DAS NICHT EINE LANGE ANFRAGE IST: Ein einzelner Automatik-Lauf braucht eine halbe bis eine
   Minute, der DAX 40 also eine gute halbe Stunde. Vor der App sitzt ein Cloudflare-Tunnel, der
   nach 100 Sekunden abbricht. Deshalb startet die Anfrage die Reihe nur, und diese Seite holt sich
   danach alle paar Sekunden den Stand. Das überlebt auch ein Neuladen der Seite: Die Reihe läuft
   serverseitig weiter, und beim nächsten Öffnen des Reiters ist sie wieder da.

   WAS EINE REIHE NICHT IST: ein Suchlauf nach dem besten Papier. Vierzig Papiere durchzurechnen
   und das beste zu nehmen heißt, aus vierzig Zufallszahlen die größte zu ziehen – das Beste aus N
   Versuchen liegt allein durch Glück rund √(2·ln N) Streuungen über dem Mittel, beim DAX 40 also
   gut zwei. Darum steht in jeder Zeile neben dem Ertrag immer der Abstand zum bloßen Halten, und
   darum sagt der Hinweis unter der Tafel das auch.

   Nutzt die Hilfen aus app.js ($, $$, esc, api, toast, nf, proz, klasse, kann). */
(() => {
  'use strict';
  let indizes = [];
  let stand = null;
  let uhr = null;
  let sortierung = 'pruef';   // pruef | unterschied | name
  let nurPositive = false;
  let art = 'einzeln';        // einzeln | gemeinsam (ein Lerner für alle, BoersenSpielGemeinsam.cs)

  // $, $$, esc, api, toast, kann und parseNum kommen aus app.js (dort auf oberster Skriptebene,
  // also für jede Datei sichtbar). proz und klasse definiert hier wie jede andere Datei selbst.
  const z2 = new Intl.NumberFormat('de-DE', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const z0 = new Intl.NumberFormat('de-DE', { maximumFractionDigits: 0 });
  const proz = x => (x >= 0 ? '+' : '') + z2.format(x || 0) + ' %';
  const klasse = x => (x > 0 ? 'pos' : x < 0 ? 'neg' : '');

  function dauer(s) {
    if (!(s > 0)) return '';
    if (s < 90) return `${Math.round(s)} s`;
    if (s < 5400) return `${Math.round(s / 60)} min`;
    const h = Math.floor(s / 3600);
    return `${h} h ${Math.round((s - h * 3600) / 60)} min`;
  }

  /* ───────── Zeichnen ───────── */

  function auswahlBlock() {
    if (!indizes.length) return '<p class="muted">Die Liste der Indizes ließ sich nicht laden.</p>';
    const gruppen = [[1, 'Die großen'], [2, 'Weitere'], [3, 'Noch mehr'], [4, 'Krypto'], [5, 'Eigene']];
    return `<div class="row2">
      <label class="field"><span>Index</span>
        <select id="reIndex">
          ${gruppen.map(([stufe, titel]) => {
            const drin = indizes.filter(x => x.stufe === stufe);
            if (!drin.length) return '';
            return `<optgroup label="${esc(titel)}">${drin.map(x =>
              `<option value="${esc(x.id)}" data-n="${x.anzahl}"${x.id === 'dax' ? ' selected' : ''}
                >${esc(x.name)} – ${x.anzahl} Werte</option>`).join('')}</optgroup>`;
          }).join('')}
        </select>${window.eigeneIndizes.knopf()}</label>
      <label class="field"><span>Höchstens so viele Wertpapiere</span>
        <input id="reMax" type="number" min="1" max="600" step="1" value="40">
        <small class="muted" id="reSchaetzung"></small></label>
    </div>${kann('gemeinsam') ? `
    <label class="field"><span>Wie gelernt wird</span>
      <select id="reArt">
        <option value="einzeln"${art === 'einzeln' ? ' selected' : ''}>Jedes Wertpapier für sich – ein Lerner je Papier</option>
        <option value="gemeinsam"${art === 'gemeinsam' ? ' selected' : ''}>Ein gemeinsamer Lerner für alle</option>
      </select>
      <small class="muted">Der gemeinsame Lerner sucht eine Regel, die für alle Wertpapiere zugleich gilt.
        Die letzten Monate bleiben beim Lernen und Auswählen verdeckt und werden genau einmal geprüft.
        Aus dem Formular gelten nur Zeitraum, Takt und Startguthaben; Stufen und Notbremse
        spielen hier keine Rolle.</small></label>` : ''}`;
  }

  function fortschrittBlock() {
    if (!stand || !stand.da) return '';
    const anteil = stand.gesamt > 0 ? Math.round(100 * stand.fertig / stand.gesamt) : 0;
    return `<div style="margin:10px 0">
      <div style="height:10px;border-radius:5px;background:var(--rand,#2a2a2a);overflow:hidden">
        <div style="height:100%;width:${Math.max(2, anteil)}%;border-radius:5px;
          background:var(--gut,#4caf50);transition:width .4s ease"></div></div>
      <p class="muted" style="margin:6px 0 0;font-size:.9em">
        ${esc(stand.indexName)}: <b>${z0.format(stand.fertig)} von ${z0.format(stand.gesamt)}</b>
        ${stand.aktiv
          ? ` · ${stand.istGemeinsam && stand.fertig < stand.gesamt ? 'holt Kurse' : 'rechnet gerade'}: <b>${esc(stand.laeuftName || stand.laeuft || '…')}</b>${
              stand.restSekunden > 0 ? ` · noch etwa ${dauer(stand.restSekunden)}` : ''}`
          : stand.fehler || (stand.istGemeinsam && !stand.gemeinsam) ? ' · <b>ohne Ergebnis beendet</b>' : ' · <b>fertig</b>'}</p>
      ${stand.fehler ? `<p class="neg" style="margin:6px 0 0">${esc(stand.fehler)}</p>` : ''}
    </div>`;
  }

  function sortiert() {
    const z = (stand?.zeilen || []).filter(x => !x.fehler);
    const gefiltert = nurPositive ? z.filter(x => x.pruef > 0) : z;
    const kopie = gefiltert.slice();
    if (sortierung === 'pruef') kopie.sort((a, b) => b.pruef - a.pruef);
    else if (sortierung === 'unterschied') kopie.sort((a, b) => b.unterschied - a.unterschied);
    // Nach dem Zufallstest: kleinster p-Wert zuerst. Das ist die einzige der drei Ordnungen, die
    // nach KÖNNEN sortiert statt nach Ergebnis – nicht gerechnete Zeilen (−1) stehen hinten.
    else if (sortierung === 'koennen')
      kopie.sort((a, b) => ((a.pWert < 0 ? 9 : a.pWert) - (b.pWert < 0 ? 9 : b.pWert)));
    else kopie.sort((a, b) => (a.name || '').localeCompare(b.name || '', 'de'));
    return kopie;
  }

  /* Warum steht dieser Prüfteil so weit unter dem bloßen Halten? Die Antwort steckt immer in
     einer von drei Zahlen, und die Reihe liefert jetzt alle drei mit:

       1. GEBÜHREN. Jeder Handel kostet, und bei einer Mindestgebühr kostet ein kleiner Handel
          anteilig genauso viel wie ein großer. Wer den Einsatz auf acht Stufen verteilt, handelt
          mit einem Achtel – und zahlt dieselbe Gebühr. „gebuehrAnteil“ sagt, wie viel vom
          Startgeld allein dafür draufging.
       2. RATLOSIGKEIT. Eine Marktlage, die im Lernteil nie vorkam, zählt weder als Kauf- noch als
          Verkaufssignal: Der Lerner tut nichts, nicht aus Überzeugung, sondern aus Unkenntnis.
          „unbekanntAnteil“ ist der Anteil solcher Takte.
       3. EIN STEIGENDER MARKT. Hat das Papier von allein stark zugelegt, ist „nur halten“ ein
          harter Gegner, und jedes Zögern kostet Vorsprung. Dann ist die Zahl ehrlich und kein
          Fehler.

     Genannt wird die stärkste Ursache, nicht alle – ein Hinweis, der drei Gründe auf einmal
     aufzählt, wird nicht gelesen. */
  function warum(x) {
    if (x.unterschied > -5) return '';
    if ((x.gebuehrAnteil ?? 0) >= 10)
      return `<span class="muted" title="Gebühren fraßen ${z2.format(x.gebuehrAnteil)} % vom Startgeld"
        >Gebühren ${z0.format(x.gebuehrAnteil)} %</span>`;
    if ((x.unbekanntAnteil ?? 0) >= 15)
      return `<span class="muted" title="In ${z0.format(x.unbekanntAnteil)} % der Takte stand der Lerner
        vor einer Lage, die er nie gelernt hat">ratlos in ${z0.format(x.unbekanntAnteil)} %</span>`;
    if (x.halten > 20)
      return `<span class="muted" title="Das Papier ist von allein stark gestiegen – „nur halten“ ist
        hier ein harter Gegner">Markt lief davon</span>`;
    return '';
  }

  /* Das Ergebnis des gemeinsamen Lerners. Die eine Frage steht zuerst: Waren die Zeitpunkte besser
     als Zufall? Erst danach kommt der Vergleich mit dem Halten, denn wer wenig im Markt war, liegt
     in steigenden Kursen hinten, ohne etwas falsch gemacht zu haben. */
  function gemeinsamBlock() {
    const g = stand?.gemeinsam;
    if (!g) return '';
    const tag = ts => new Date(ts * 1000).toLocaleDateString('de-DE');
    const koennen = g.pWert <= 0.05;
    const besser = g.ertrag > g.halten;
    const urteil = koennen && besser
      ? 'Der gemeinsame Lerner war besser als Zufall und besser als bloßes Halten.'
      : koennen
        ? 'Die Zeitpunkte waren besser als Zufall, aber bloßes Halten brachte trotzdem mehr.'
        : besser
          ? 'Mehr als bloßes Halten, aber das kann Zufall sein – die Zeitpunkte bestehen den Test nicht.'
          : 'Kein Können nachweisbar, und bloßes Halten brachte mehr.';
    return `<div class="lernbox" style="margin-top:12px">
      <p style="margin:0 0 8px"><b class="${koennen && besser ? 'pos' : koennen || besser ? '' : 'neg'}">${urteil}</b></p>
      <p style="margin:0 0 6px">Endprüfung vom ${tag(g.endeAb)} bis ${tag(g.bis)}, Schnitt über
        ${z0.format(g.papiere)} Wertpapiere: Lerner <b class="${klasse(g.ertrag)}">${proz(g.ertrag)}</b>,
        nur halten <b class="${klasse(g.halten)}">${proz(g.halten)}</b>. Er war ${z0.format(g.marktzeit)} %
        der Zeit im Markt und zahlte ${z2.format(g.gebuehren)} % vom Startgeld an Gebühren.</p>
      <p style="margin:0 0 6px"><b>Zufallstest für die ganze Gruppe: p ${z2.format(g.pWert)}</b>
        (bestanden ab 0,05 und kleiner). Kursgewinn vor Gebühren: ${proz(g.zeitpunkte)} zu seinen
        Zeitpunkten, ${proz(g.zeitpunkteZufall)} im Schnitt, wenn man dieselben Marktzeiten verschiebt.</p>
      ${g.frueherePruefungen > 0 ? `<p class="neg" style="margin:0 0 6px"><b>Diese Monate hast du schon
        ${z0.format(g.frueherePruefungen)}-mal geprüft.</b> Der p-Wert gilt streng nur beim ersten Mal: Wer
        oft genug prüft, besteht irgendwann durch Glück. Unberührt sind erst wieder neue Kurse.</p>` : ''}
      <p class="muted" style="margin:0">Gelernt ab ${tag(g.von)}, ausgewählt ab ${tag(g.auswahlAb)}. Auf jede
        Marktlage kamen ${z0.format(g.jeLage)} Kurswerte. Gewählt: Weitblick ${z0.format(g.weitblick)} Takte,
        mindestens ${z0.format(g.mindestHalten)} Takte halten.</p>
      <details style="margin-top:6px"><summary>Die ${g.auswahl.length} verglichenen Einstellungen</summary>
        <table class="tbl"><tr><th class="r">Weitblick</th><th class="r">Mindestens halten</th>
          <th class="r">Vorsprung im Auswahlteil</th></tr>
        ${g.auswahl.map(x => `<tr${x.gewaehlt ? ' class="gewaehlt"' : ''}><td class="r">${z0.format(x.weitblick)}</td>
          <td class="r">${z0.format(x.mindestHalten)}</td>
          <td class="r ${klasse(x.vorsprung)}">${proz(x.vorsprung)}</td></tr>`).join('')}</table>
        <small class="muted">Vorsprung: Kursgewinn gegenüber gleich viel Marktzeit im Schnitt, nach Gebühren.</small>
      </details>
    </div>`;
  }

  function tafel() {
    if (!stand || !stand.da || !stand.zeilen.length) return '';
    const z = sortiert();
    const kaputt = stand.zeilen.filter(x => x.fehler);
    const knopf = (id, text, titel) => `<button type="button" class="btn ghost small${
      sortierung === id ? ' gewaehlt' : ''}" data-re-sort="${id}" title="${esc(titel)}">${esc(text)}</button>`;
    // ── Die Übersicht über allem ──
    // Eine einzelne schlechte Zeile ist Pech, vierzig schlechte sind eine Ursache. Diese Zahlen
    // beantworten genau diese Frage, und zwar bevor man die Tafel liest.
    const mittel = z.length ? z.reduce((a, x) => a + x.unterschied, 0) / z.length : 0;
    const vorn = z.filter(x => x.unterschied > 0).length;
    const gebuehrSchnitt = z.length ? z.reduce((a, x) => a + (x.gebuehrAnteil || 0), 0) / z.length : 0;
    const ratlosSchnitt = z.length ? z.reduce((a, x) => a + (x.unbekanntAnteil || 0), 0) / z.length : 0;
    const haltenSchnitt = z.length ? z.reduce((a, x) => a + x.halten, 0) / z.length : 0;
    // Die Datenlage steht ganz oben: Reicht der Stoff nicht, sind alle folgenden Zahlen Deutung
    // von Rauschen, und man soll das lesen, BEVOR man die Rangliste liest.
    const jeLageSchnitt = z.length ? z.reduce((a, x) => a + (x.jeLage || 0), 0) / z.length : 0;
    const stoffWarnung = jeLageSchnitt > 0 && jeLageSchnitt < 3
      ? `<p class="neg" style="margin:0 0 8px"><b>Vorsicht: Der Stoff reicht nicht.</b> Im Schnitt
         kamen auf jede gesehene Marktlage nur <b>${z2.format(jeLageSchnitt)} Beobachtungen</b>.
         Die Q-Tabelle hat 180 Fächer – mit weniger Beobachtungen als Fächern lässt sich jede
         Vergangenheit nachzeichnen und keine Zukunft treffen. Daher stehen oben Lernteile von
         +50 bis +90 % neben Prüfteilen um null. Das ist kein Fehler der einzelnen Papiere, sondern
         des Zeitraums: Zwei Jahre im Tagestakt sind rund 500 Börsentage, und wer zwei Jahre oder
         mehr wählt, schließt die feinen Takte aus, weil der Kursdienst sie nicht so weit zurück
         liefert. <b>Alles Weitere unten ist unter diesem Vorbehalt zu lesen.</b></p>`
      : jeLageSchnitt > 0 && jeLageSchnitt < 10
        ? `<p class="muted" style="margin:0 0 8px"><b>Der Stoff ist dünn:</b> im Schnitt
           ${z2.format(jeLageSchnitt)} Beobachtungen je gesehener Marktlage. Ein Teil der Tabelle
           steht auf ein oder zwei Beobachtungen.</p>`
        : '';
    const uebersicht = !z.length ? '' : `<div class="lernbox" style="margin-top:12px">
      ${stoffWarnung}
      <p style="margin:0 0 6px"><b>Über alle ${z0.format(z.length)} gerechneten Wertpapiere:</b>
        Der Lerner lag im Mittel <b class="${klasse(mittel)}">${proz(mittel)}</b> gegenüber bloßem
        Halten und stand bei <b>${z0.format(vorn)} von ${z0.format(z.length)}</b> vorn.
        Nur halten ergab im Schnitt <b class="${klasse(haltenSchnitt)}">${proz(haltenSchnitt)}</b>.</p>
      ${window.tendenz.zeile('reihe', stand.beginn ? z.map(x => window.tendenz.jahre(x.symbol, stand.jahre, stand.beginn)) : [])}
      <p style="margin:0 0 6px">Den <b>Zufallstest</b> bestanden
        <b class="${z.filter(x => x.pWert >= 0 && x.pWert <= 0.05).length > 0 ? 'pos' : 'neg'}"
          >${z0.format(z.filter(x => x.pWert >= 0 && x.pWert <= 0.05).length)} von
          ${z0.format(z.filter(x => x.pWert >= 0).length)}</b> gerechneten Wertpapieren
        (p ≤ 0,05). <span class="muted">Bei reinem Zufall wäre etwa jedes zwanzigste dabei – bei
        ${z0.format(z.filter(x => x.pWert >= 0).length)} geprüften also rund
        ${z2.format(z.filter(x => x.pWert >= 0).length * 0.05)}. Wer deutlich darüber liegt, hat
        mehr gefunden als Rauschen; wer darunter oder gleichauf liegt, hat nichts.</span></p>
      <p class="muted" style="margin:0">Gebühren im Schnitt
        <b class="${gebuehrSchnitt >= 10 ? 'neg' : ''}">${z2.format(gebuehrSchnitt)} %</b> vom
        Startgeld · ratlos in <b>${z2.format(ratlosSchnitt)} %</b> der Takte.
        ${gebuehrSchnitt >= 10
          ? '<br><b>Das sind die Gebühren.</b> Bei einer Mindestgebühr kostet ein kleiner Handel '
            + 'anteilig genauso viel wie ein großer: Wer den Einsatz auf acht Stufen verteilt, '
            + 'handelt mit einem Achtel und zahlt dieselbe Gebühr. Setz das Startguthaben höher '
            + 'oder die Stufenzahl niedriger – oder nimm einen gröberen Takt, dann wird seltener '
            + 'gehandelt.'
          : ratlosSchnitt >= 15
            ? '<br><b>Das ist Ratlosigkeit, nicht Zurückhaltung.</b> In so vielen Takten stand der '
              + 'Lerner vor einer Marktlage, die im Lernteil nie vorkam – dort tut er nichts, weil '
              + 'er nichts weiß. Ein längerer Zeitraum oder ein feinerer Takt gibt ihm mehr Takte '
              + 'zum Lernen, eine gröbere Rasterweite weniger Lagen zu unterscheiden.'
            : haltenSchnitt > 20
              ? '<br>Der Markt lief im gewählten Zeitraum von allein stark nach oben. Dann ist '
                + '„nur halten“ ein harter Gegner, und ein negativer Unterschied ist kein Fehler, '
                + 'sondern die ehrliche Auskunft, dass Handeln hier nichts gebracht hätte.'
              : ''}</p>
    </div>`;
    return (stand.istGemeinsam ? gemeinsamBlock() : uebersicht) + `<div class="table-wrap" style="margin-top:12px">
      <div class="btns" style="margin-bottom:8px">
        ${knopf('pruef', 'Wertsteigerung ↓', 'Nach dem Prüfteil, größter Ertrag zuerst')}
        ${knopf('unterschied', 'Abstand zum Halten ↓', 'Nach dem Vorsprung gegenüber bloßem Halten')}
        ${knopf('koennen', 'Zufallstest ↑', 'Nach dem p-Wert: wo die Zeitpunkte nachweislich etwas '
          + 'taugten, nicht wo das Ergebnis am größten war')}
        ${knopf('name', 'Nach Name', 'Alphabetisch')}
        <button type="button" class="btn ghost small${nurPositive ? ' gewaehlt' : ''}" data-re-pos="1"
          title="Nur Wertpapiere mit positivem Prüfteil zeigen">Nur positive</button>
      </div>
      <table class="tbl">
        <tr><th>#</th><th>Wertpapier</th><th class="r">Wertsteigerung</th><th class="r">Nur halten</th>
          <th class="r">Unterschied</th><th class="r">Zufallstest</th><th class="r">Handel</th>
          <th class="r">Gebühren</th><th>Einstellung</th><th></th></tr>
        ${z.map((x, i) => `<tr${i === 0 && sortierung !== 'name' ? ' class="gewaehlt"' : ''}>
          <td class="muted">${i + 1}</td>
          <td><b>${esc(x.name || x.symbol)}</b><br><span class="muted">${esc(x.symbol)}</span></td>
          <td class="r ${klasse(x.pruef)}"><b>${proz(x.pruef)}</b><br>
            ${stand.istGemeinsam ? '' : `<span class="muted">Lernteil ${proz(x.lern)}</span>`}</td>
          <td class="r ${klasse(x.halten)}">${proz(x.halten)}</td>
          <td class="r ${klasse(x.unterschied)}"><b>${proz(x.unterschied)}</b>${
            warum(x) ? `<br>${warum(x)}` : ''}</td>
          <td class="r ${x.pWert < 0 ? 'muted' : x.pWert <= 0.05 ? 'pos' : x.pWert <= 0.2 ? '' : 'neg'}">${
            x.pWert < 0 ? '–' : `p ${z2.format(x.pWert)}<br>
              <span class="muted">${z0.format(x.perzentil)}. Perzentil</span>`}</td>
          <td class="r">${z0.format(x.handel)}<br>
            <span class="muted">${z0.format(x.takte || 0)} Takte</span></td>
          <td class="r ${(x.gebuehrAnteil ?? 0) >= 10 ? 'neg' : ''}">${
            z2.format(x.gebuehrAnteil ?? 0)} %</td>
          <td class="muted">${esc(x.einstellung || '–')}${
            x.taktName ? `<br>${esc(x.taktName)}` : ''}</td>
          <td class="r"><button type="button" class="btn ghost small" data-re-laden="${esc(x.symbol)}"
            title="Dieses Wertpapier oben ins Formular setzen">Übernehmen</button>
            <button type="button" class="btn ghost small" data-re-pruef="${esc(x.symbol)}" data-n="${esc(x.name || x.symbol)}"
              data-t="${esc(x.takt || '')}" data-tn="${esc(x.taktName || '')}">Auf Zeitspanne prüfen</button></td>
        </tr>`).join('')}
      </table>
      ${kaputt.length ? `<p class="muted" style="margin:8px 0 0;font-size:.9em">
        <b>${z0.format(kaputt.length)} ${kaputt.length === 1 ? 'Wertpapier ließ' : 'Wertpapiere ließen'}
        sich nicht rechnen</b> – meist, weil der Kursdienst für den gewählten Zeitraum und Takt zu wenig
        hergibt: ${esc(kaputt.slice(0, 6).map(x => `${x.name || x.symbol} (${x.fehler})`).join('; '))}${
          kaputt.length > 6 ? ' …' : ''}</p>` : ''}
    </div>`;
  }

  function zeichnen() {
    const ziel = $('#trReihe');
    if (!ziel || !kann('reihe')) return;
    const laeuft = !!(stand && stand.da && stand.aktiv);
    ziel.innerHTML = `<div class="panel">
      <div class="panel-head"><h2>Ganzen Index durchrechnen</h2>
        <span class="muted">Je Wertpapier ein Lerner oder ein gemeinsamer für alle</span></div>
      <p class="muted" style="margin:0 0 10px">Nimmt die Einstellungen aus dem Formular oben
        (Zeitraum, Takt, Startguthaben, Einsatz) und lässt die <b>Automatik</b> damit über
        jedes Wertpapier des Index laufen. Am Ende steht eine Rangliste. Die Reihe läuft auf dem
        Server weiter, auch wenn du die Seite schließt.</p>
      ${laeuft ? '' : auswahlBlock()}
      ${fortschrittBlock()}
      <div class="btns" style="margin-top:10px">
        ${laeuft
          ? '<button type="button" class="btn" id="reStop">Reihe anhalten</button>'
          : '<button type="button" class="btn" id="reStart">Reihe starten</button>'}
        ${window.autoPruefen.feld('reihe')}
        ${stand && stand.da && !laeuft && stand.zeilen.length
          ? `${stand.gemeinsam && kann('mitlauf') ? (stand.fondsName
              ? `<span class="muted">Gespeichert als <b>${esc(stand.fondsName)}</b></span>`
              : '<button type="button" class="btn" id="reFonds">Als Fonds speichern</button>') : ''}
             <button type="button" class="btn ghost" id="reCsv">Als CSV speichern</button>
             <button type="button" class="btn ghost" id="reLeer">Liste leeren</button>` : ''}
      </div>
      ${tafel()}
      ${stand && stand.da && stand.zeilen.length ? `<small class="hint"><b>Lies die Spitze der Liste
        mit Vorsicht.</b> Vierzig Papiere durchzurechnen und das beste zu nehmen heißt, aus vierzig
        Zufallszahlen die größte zu ziehen: Das Beste aus N Versuchen liegt allein durch Glück rund
        √(2·ln N) Streuungen über dem Mittel – beim DAX 40 gut zwei. Die Spalte
        <b>Unterschied</b> ist deshalb die ehrlichere: Sie sagt, was der Lerner gegenüber bloßem
        Halten zustande gebracht hat. Ein Papier mit +40 % Wertsteigerung, dessen Kurs von allein um
        45 % gestiegen ist, hat nichts geleistet. Wer wirklich wissen will, ob ein Kandidat trägt,
        rechnet ihn einzeln nach.</small>` : ''}
    </div>`;
    verdrahten();
  }

  /* ───────── Bedienung ───────── */

  /* Wie lange ein einzelnes Papier grob braucht: Suche, Kursabruf und Prüfteil. Eine Schätzung, kein Versprechen; die Reihe zeigt später die gemessene Restzeit. */
  function jeStueck() {
    if (art === 'gemeinsam') return 2.5;   // nur Kurse holen, gerechnet wird einmal am Ende
    return 20;
  }

  function schaetzung() {
    const sel = $('#reIndex');
    const max = $('#reMax');
    const hin = $('#reSchaetzung');
    if (!sel || !max || !hin) return;
    const drin = +(sel.selectedOptions[0]?.dataset.n || 0);
    const n = Math.max(1, Math.min(drin, parseInt(max.value, 10) || drin));
    hin.textContent = `${n} von ${drin} · grob ${dauer(n * jeStueck())} Rechenzeit`;
  }

  function verdrahten() {
    const sel = $('#reIndex');
    const max = $('#reMax');
    if (sel) sel.onchange = () => { schaetzung(); };
    if (max) max.oninput = () => schaetzung();
    const wie = $('#reArt');
    if (wie) wie.onchange = () => { art = wie.value; schaetzung(); };
    schaetzung();

    $$('#trReihe [data-re-sort]').forEach(b => b.onclick = () => {
      sortierung = b.dataset.reSort;
      zeichnen();
    });
    const pos = $('#trReihe [data-re-pos]');
    if (pos) pos.onclick = () => { nurPositive = !nurPositive; zeichnen(); };

    $$('#trReihe [data-re-pruef]').forEach(b => b.onclick = () => window.zeitspannePruefen({
      papiere: [{ symbol: b.dataset.rePruef, name: b.dataset.n }], takt: b.dataset.t, taktName: b.dataset.tn, woher: 'aus der Reihe' }));
    $$('#trReihe [data-re-laden]').forEach(b => b.onclick = () => {
      // Das Papier oben ins Formular setzen, damit man es einzeln nachrechnen kann.
      if (typeof window.trPapierSetzen === 'function') {
        window.trPapierSetzen(b.dataset.reLaden);
        toast('Übernommen', `${b.dataset.reLaden} steht oben im Formular`, 'ok');
        $('#trForm')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
      } else {
        toast('Geht hier nicht', 'Trag das Kürzel oben von Hand ein', 'err');
      }
    });

    const start = $('#reStart');
    if (start) start.onclick = starten;
    const stop = $('#reStop');
    if (stop) stop.onclick = stoppen;
    const csv = $('#reCsv');
    if (csv) csv.onclick = csvSpeichern;
    const alsFonds = $('#reFonds');
    if (alsFonds) alsFonds.onclick = fondsSpeichern;
    const leer = $('#reLeer');
    if (leer) leer.onclick = leeren;
  }

  async function starten() {
    const sel = $('#reIndex');
    if (!sel) return;
    const drin = +(sel.selectedOptions[0]?.dataset.n || 0);
    const n = Math.max(1, Math.min(drin, parseInt($('#reMax')?.value, 10) || drin));
    const name = sel.selectedOptions[0]?.textContent || 'den Index';
    if (!await fragen(`${n} Wertpapiere aus ${name.split(' – ')[0]} ${art === 'gemeinsam' ? 'mit einem gemeinsamen Lerner' : 'nacheinander'} durchrechnen.\n\n`
      + `Das dauert grob ${dauer(n * jeStueck())} und belastet den Server die ganze Zeit. `
      + 'Die Reihe läuft weiter, auch wenn du die Seite schließt.\n\nStarten?')) return;

    // Genau die Einstellungen eines einzelnen Automatik-Laufs, aus derselben Quelle geholt
    // (training.js). Keine zweite Abschrift hier: Sonst liefe die Reihe irgendwann mit anderen
    // Werten als der Einzellauf, und man verglich Zahlen, die nicht vergleichbar sind.
    if (typeof window.trAutomatikEinstellungen !== 'function') {
      toast('Geht nicht', 'Das Kauftraining ist noch nicht geladen', 'err');
      return;
    }
    const daten = { ...window.trAutomatikEinstellungen(), index: sel.value, hoechstens: n, art };
    try {
      const r = await api.post('/api/agent/reihe/starten', daten);
      toast('Reihe läuft', r.hinweis || '', 'ok');
      await holen();
      takten();
    } catch (e) { toast('Nicht gestartet', e.message, 'err'); }
  }

  async function stoppen() {
    try {
      const r = await api.post('/api/agent/reihe/stoppen', {});
      toast('Angehalten', r.hinweis || '', 'ok');
      await holen();
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  async function fondsSpeichern() {
    try {
      const r = await api.post('/api/agent/reihe/alsfonds', {});
      await refresh();
      await holen();
      toast(`${r.name} gespeichert`, 'Er läuft ab jetzt auf neuen Kursen mit – zu sehen unter „Eigene Fonds“', 'ok');
    } catch (e) { toast('Nicht gespeichert', e.message, 'err'); }
  }

  async function leeren() {
    if (!await fragen('Die Rangliste wegräumen?')) return;
    try {
      await api.post('/api/agent/reihe/leeren', {});
      stand = null;
      zeichnen();
    } catch (e) { toast('Fehler', e.message, 'err'); }
  }

  function csvSpeichern() {
    const z = sortiert();
    const kopf = ['Rang', 'Wertpapier', 'Kuerzel', 'Wertsteigerung %', 'Nur halten %',
      'Unterschied pp', 'Lernteil %', 'Handel', 'Takte', 'Gebuehren % vom Startgeld',
      'Ratlos % der Takte', 'Rueckschlag %', 'Einstellung', 'Takt'];
    const zeilen = z.map((x, i) => [i + 1, x.name, x.symbol,
      (x.pruef ?? 0).toFixed(2).replace('.', ','), (x.halten ?? 0).toFixed(2).replace('.', ','),
      (x.unterschied ?? 0).toFixed(2).replace('.', ','), (x.lern ?? 0).toFixed(2).replace('.', ','),
      x.handel, x.takte ?? 0,
      (x.gebuehrAnteil ?? 0).toFixed(2).replace('.', ','),
      (x.unbekanntAnteil ?? 0).toFixed(1).replace('.', ','),
      (x.rueckschlag ?? 0).toFixed(2).replace('.', ','), x.einstellung, x.taktName || x.takt]);
    const txt = [kopf, ...zeilen]
      .map(r => r.map(f => `"${String(f ?? '').replace(/"/g, '""')}"`).join(';')).join('\r\n');
    const a = document.createElement('a');
    a.href = URL.createObjectURL(new Blob(['\ufeff' + txt], { type: 'text/csv' }));
    a.download = `reihe-${stand?.index || 'index'}.csv`;
    a.click();
    URL.revokeObjectURL(a.href);
  }

  /* ───────── Stand holen ───────── */

  async function holen() {
    try { stand = await api.get('/api/agent/reihe/stand'); } catch { /* egal */ }
    zeichnen();
  }

  function takten() {
    clearInterval(uhr);
    // Alle drei Sekunden. Häufiger bringt nichts – ein einzelnes Papier braucht eine halbe Minute.
    uhr = setInterval(async () => {
      await holen();
      if (!stand || !stand.da || !stand.aktiv) { clearInterval(uhr); uhr = null; }
    }, 3000);
  }

  async function aufbauen() {
    if (!kann('reihe')) return;
    if (!indizes.length) {
      try { indizes = (await api.get('/api/agent/reihe/indizes'))?.indizes || []; } catch { indizes = []; }
    }
    await holen();
    if (stand && stand.da && stand.aktiv) takten();
  }

  // Von training.js aufgerufen, sobald der Reiter gezeichnet ist.
  window.reiheAufbauen = aufbauen;
  window.eigeneIndizes.beiAenderung(() => { indizes = []; if ($('#reIndex')) aufbauen(); });
})();
