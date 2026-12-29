'use strict';
/* Börsenspiel – „Was die Zahlen bedeuten“: unter jedem Ergebnis ein Stichpunkt je Zahl (was ist das?) mit einem Schluss aus dem echten Wert
   („Das heißt: …“) und am Ende ein Fazit. Benutzt von autopruefen.js, live.js, massentest.js, marathon.js und verlauf.js. */
window.erklaerung = (() => {
  const ist = Number.isFinite, GLEICH = 0.5, BETRAG = 10000;
  const proz = x => `${x > 0 ? '+' : ''}${nf(1, 1).format(x)} %`, klasse = x => (x > 0.05 ? 'pos' : x < -0.05 ? 'neg' : '');
  const geld = x => money(Math.round(x), base(), 0), ausBetrag = x => geld(BETRAG * (1 + x / 100));
  /// Ein Stichpunkt. wert: Zahl in Prozent, fertiger Text oder null (dann steht nur die Beschreibung da)
  const punkt = (name, wert, was, folge) => `<li><b>${name}${ist(wert) ? ` <span class="${klasse(wert)}">${proz(wert)}</span>` : wert ? ` ${wert}` : ''}:</b> ${was}${folge ? `<br>Das heißt: ${folge}` : ''}</li>`;
  const kasten = (punkte, fazit) => { const p = punkte.filter(Boolean); return p.length ? `<section class="ze"><h3>Was die Zahlen bedeuten</h3><ul>${p.join('')}</ul>${fazit ? `<p><b>Fazit:</b> ${fazit}</p>` : ''}</section>` : ''; };

  const halten = (x, je = '') => ist(x) && punkt('Nur halten', x, 'Du kaufst am ersten Tag und machst danach nichts. Das ist der Maßstab für alles andere.',
    `Aus ${geld(BETRAG)} wären ${je}${ausBetrag(x)} geworden. Die Kurse sind im Schnitt ${x > 0.05 ? 'gestiegen' : x < -0.05 ? 'gefallen' : 'gleich geblieben'}.`);
  const ertrag = (name, x, was, je = '') => ist(x) && punkt(name, x, was, `Aus ${geld(BETRAG)} wären ${je}${ausBetrag(x)} geworden.`);
  const differenz = (name, a, b, von = 'Prüfung') => {
    if (!ist(a) || !ist(b)) return '';
    const d = a - b, g = geld(Math.abs(d) * BETRAG / 100);
    return punkt(name, d, `${von} minus Nur halten, also ${proz(a)} minus ${proz(b)}. Plus heißt besser als Halten, Minus schlechter.`,
      Math.abs(d) < GLEICH ? 'Handeln und Halten brachten fast dasselbe.' : d > 0 ? `Das Handeln brachte ${g} mehr als Halten, gerechnet auf ${geld(BETRAG)}.` : `Das Handeln brachte ${g} weniger als Halten, gerechnet auf ${geld(BETRAG)}.`);
  };
  const fair = (x, name = 'Gegen gleich viel') => ist(x) && punkt(name, x, 'Vergleich mit Halten, bei dem genauso viel Geld in der Aktie steckt wie beim Handeln. So zählt nur, ob zu guten Zeitpunkten gekauft und verkauft wurde.',
    Math.abs(x) < GLEICH ? 'Die Zeitpunkte brachten fast nichts.' : x > 0 ? 'Die Zeitpunkte waren im Schnitt gut.' : 'Die Zeitpunkte waren im Schnitt schlecht.');
  const besser = (n, von) => von > 0 && punkt('Besser als Halten', `${nf(0).format(n)} von ${nf(0).format(von)}`, 'Bei so vielen brachte das Handeln mehr als Halten.',
    n * 2 > von ? 'Bei mehr als der Hälfte lohnte sich das Handeln.' : n * 2 === von ? 'Es steht genau halb und halb.' : 'Bei den meisten wäre Halten besser gewesen.');
  const handel = () => punkt('Handel', null, 'So oft wurde gekauft oder verkauft. Jeder Handel kostet Gebühr. „keiner“ heißt: Das Geld blieb liegen, deshalb 0 %.');

  /// Der Schluss aus Ertrag, Halten und, wenn es sie gibt, der Zahl „gegen gleich viel“
  function fazit(a, b, f) {
    if (!ist(a) || !ist(b)) return '';
    const d = a - b, zufall = 'Ob das so bleibt, zeigt eine einzige Zeitspanne nicht.';
    if (Math.abs(d) < GLEICH) return 'Handeln und Halten waren etwa gleich gut. Halten macht weniger Arbeit.';
    if (d < 0) return `Einfach halten wäre hier besser gewesen.${a > 0.05 ? ' Gewinn gab es trotzdem, nur weniger.' : ''}`;
    if (ist(f) && f < GLEICH) return 'Besser als Halten, aber nur, weil weniger Geld in der Aktie steckte. Die Zeitpunkte selbst brachten nichts.';
    return a < -0.05 ? `Das Handeln hat weniger verloren als Halten, aber trotzdem Geld verloren. ${zufall}` : `Das Handeln war hier besser als Halten. ${zufall}`;
  }
  return { punkt, kasten, halten, ertrag, differenz, fair, besser, handel, fazit, proz };
})();
