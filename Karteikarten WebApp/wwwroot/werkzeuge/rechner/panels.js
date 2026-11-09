// Werkzeugreiter: Reiter und DOM für Funktionsplot, Matrizen, Statistik, Gleichungen, Einheiten, Zahlensysteme.
import { createGraph } from './graph.js';
import { UNITS, convertUnit, convertBase, MATRIX_OPS, matrixOp, stats, regression, polyRoots, solveSystem } from './tools.js';
import { format } from './engine.js';

const esc = (s) => String(s).replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' })[c]);
const field = (id, label, value = '') => `<label class="field">${label}<input id="${id}" value="${esc(value)}" autocomplete="off" spellcheck="false"></label>`;
const btn = (id, label) => `<button type="button" class="k tool-btn" id="${id}">${label}</button>`;
const opts = (arr) => arr.map((o) => `<option>${esc(o)}</option>`).join('');

// Ergebnis von fn() in ein Ausgabefeld schreiben; Fehler werden zu lesbaren Meldungen statt zu Abstürzen.
function run(out, fn) {
  try { out.textContent = fn(); out.classList.remove('err'); out.setAttribute('role', 'status'); } catch (e) {
    out.textContent = e.message || 'Etwas ist schiefgelaufen'; out.classList.add('err'); out.setAttribute('role', 'alert');
  }
}

const TABS = {
  Funktionsplot: (p) => {
    p.innerHTML = `<div class="row">${field('g-f', 'f(x) =', 'x^2/4 - 2')}${btn('g-plot', 'Zeichnen')}${btn('g-in', 'Vergrößern')}${btn('g-out', 'Verkleinern')}${btn('g-reset', 'Ansicht zurücksetzen')}</div>
      <canvas id="g-canvas" role="img" aria-label="Funktionsgraph. Ziehen verschiebt, Scrollen zoomt, Zeigen verfolgt die Kurve."></canvas><p class="trace" id="g-read" aria-live="polite">Ziehen verschiebt, Scrollen zoomt, Zeigen verfolgt die Kurve.</p><p class="out err" id="g-err" role="alert" hidden></p>`;
    const g = createGraph(p.querySelector('#g-canvas'), p.querySelector('#g-read'));
    const err = p.querySelector('#g-err');
    const plot = () => { try { g.plot(p.querySelector('#g-f').value); err.hidden = true; } catch (e) { err.textContent = e.message; err.hidden = false; } };
    const on = (sel, ev, fn) => p.querySelector(sel).addEventListener(ev, fn);
    on('#g-plot', 'click', plot);
    on('#g-f', 'keydown', (e) => e.key === 'Enter' && plot());
    on('#g-in', 'click', () => g.zoom(1.5));
    on('#g-out', 'click', () => g.zoom(1 / 1.5));
    on('#g-reset', 'click', () => g.reset());
    plot();
    return g;
  },
  Matrizen: (p) => {
    p.innerHTML = `<div class="row">${field('m-a', 'Matrix A', '[[1,2],[3,4]]')}${field('m-b', 'Matrix B', '[[0,1],[1,0]]')}</div>
      <div class="row">${Object.keys(MATRIX_OPS).map((o, i) => btn(`m-${i}`, o)).join('')}</div><p class="out" id="m-out" role="status">Rechenart auswählen.</p>`;
    Object.keys(MATRIX_OPS).forEach((op, i) => {
      p.querySelector(`#m-${i}`).addEventListener('click', () => run(p.querySelector('#m-out'), () => matrixOp(op, p.querySelector('#m-a').value, p.querySelector('#m-b').value)));
    });
  },
  Statistik: (p) => {
    p.innerHTML = `<div class="row">${field('s-x', 'Daten (X)', '2, 4, 4, 4, 5, 5, 7, 9')}${field('s-y', 'Y-Werte für die Regression (optional)', '')}${btn('s-go', 'Berechnen')}</div><p class="out" id="s-out" role="status">Zahlen mit Komma oder Leerzeichen getrennt eingeben.</p>`;
    p.querySelector('#s-go').addEventListener('click', () => run(p.querySelector('#s-out'), () => {
      const s = stats(p.querySelector('#s-x').value);
      const f = (v) => (v === undefined ? 'braucht mindestens 2 Werte' : format(v));
      let txt = `Anzahl ${s.count}\nMittelwert ${format(s.mean)}\nMedian ${format(s.median)}\nVarianz (Stichprobe) ${f(s.variance)}\nStandardabweichung (Stichprobe) ${f(s.stdDev)}`;
      const y = p.querySelector('#s-y').value.trim();
      if (y) { const r = regression(p.querySelector('#s-x').value, y); txt += `\n\nAusgleichsgerade: y = ${format(r.slope)}x ${r.intercept < 0 ? '−' : '+'} ${format(Math.abs(r.intercept))}\nKorrelation r = ${format(r.r)}`; }
      return txt;
    }));
  },
  Gleichungen: (p) => {
    p.innerHTML = `<div class="row">${field('e-p', 'Polynomkoeffizienten, höchste Potenz zuerst', '1 -3 2')}${btn('e-pgo', 'Nullstellen suchen')}</div><p class="out" id="e-pout" role="status">x² − 3x + 2 = 0</p>
      <div class="row">${field('e-a', 'Koeffizientenmatrix A', '[[2,1],[1,3]]')}${field('e-b', 'Rechte Seite b', '[3,5]')}${btn('e-sgo', 'System lösen')}</div><p class="out" id="e-sout" role="status">Löst A·x = b.</p>`;
    const list = (xs) => xs.map((r, i) => `x${i + 1} = ${r}`).join('\n');
    p.querySelector('#e-pgo').addEventListener('click', () => run(p.querySelector('#e-pout'), () => list(polyRoots(p.querySelector('#e-p').value))));
    p.querySelector('#e-sgo').addEventListener('click', () => run(p.querySelector('#e-sout'), () => list(solveSystem(p.querySelector('#e-a').value, p.querySelector('#e-b').value))));
  },
  Einheiten: (p) => {
    p.innerHTML = `<div class="row"><label class="field">Kategorie<select id="u-c">${opts(Object.keys(UNITS))}</select></label>${field('u-v', 'Wert', '1')}
      <label class="field">Von<select id="u-f"></select></label><label class="field">Nach<select id="u-t"></select></label></div><p class="out" id="u-out" role="status"></p>`;
    const $ = (s) => p.querySelector(s);
    const fill = () => { const l = UNITS[$('#u-c').value]; $('#u-f').innerHTML = opts(l); $('#u-t').innerHTML = opts(l); $('#u-t').selectedIndex = 1; calc(); };
    const calc = () => run($('#u-out'), () => `${$('#u-v').value} ${$('#u-f').value} = ${format(convertUnit($('#u-v').value, $('#u-f').value, $('#u-t').value))} ${$('#u-t').value}`);
    $('#u-c').addEventListener('change', fill);
    for (const s of ['#u-v', '#u-f', '#u-t']) $(s).addEventListener('input', calc);
    fill();
  },
  Zahlensysteme: (p) => {
    p.innerHTML = `<div class="row">${field('b-v', 'Zahl', '255')}<label class="field">Eingabesystem<select id="b-f"><option>DEC</option><option>BIN</option><option>OCT</option><option>HEX</option></select></label></div><p class="out" id="b-out" role="status"></p>
      <p class="trace">Die Bitoperatoren (AND, OR, XOR, NOT, &lt;&lt;, &gt;&gt;) stehen im Bereich der wissenschaftlichen Funktionen.</p>`;
    const calc = () => run(p.querySelector('#b-out'), () => Object.entries(convertBase(p.querySelector('#b-v').value, p.querySelector('#b-f').value)).map(([k, v]) => `${k}  ${v}`).join('\n'));
    p.querySelector('#b-v').addEventListener('input', calc); p.querySelector('#b-f').addEventListener('change', calc);
    calc();
  },
};

export function initPanels(tabsEl, panelEl) {
  let active = null, graph = null;
  const PANE_ID = 'tool-pane', tabId = (name) => `tab-${name.toLowerCase()}`;

  function select(name) {
    const hadFocus = tabsEl.contains(document.activeElement);
    active = name;
    graph = null;
    panelEl.replaceChildren();
    const pane = document.createElement('div');
    pane.id = PANE_ID;
    pane.setAttribute('role', 'tabpanel');
    pane.setAttribute('aria-labelledby', tabId(name));
    panelEl.append(pane);
    graph = TABS[name](pane) || null;
    paintTabs();
    if (hadFocus) tabsEl.querySelector('[tabindex="0"]')?.focus();
  }

  function paintTabs() {
    const names = Object.keys(TABS);
    tabsEl.replaceChildren(...names.map((name) => {
      const b = document.createElement('button');
      b.type = 'button'; b.role = 'tab'; b.textContent = name; b.id = tabId(name);
      b.className = 'tab';
      b.setAttribute('aria-selected', String(active === name));
      b.setAttribute('aria-controls', PANE_ID);
      b.tabIndex = name === active ? 0 : -1; // wanderndes tabindex
      b.addEventListener('click', () => select(name));
      return b;
    }));
  }

  // Pfeiltasten bewegen den Fokus zwischen den Reitern; Enter/Leertaste aktiviert.
  tabsEl.addEventListener('keydown', (e) => {
    const tabs = [...tabsEl.querySelectorAll('[role=tab]')];
    const i = tabs.indexOf(document.activeElement);
    if (i < 0) return;
    const next = { ArrowRight: (i + 1) % tabs.length, ArrowLeft: (i - 1 + tabs.length) % tabs.length, Home: 0, End: tabs.length - 1 }[e.key];
    if (next === undefined) return;
    e.preventDefault();
    for (const t of tabs) t.tabIndex = -1;
    tabs[next].tabIndex = 0;
    tabs[next].focus();
  });

  select('Funktionsplot');
  return { redraw() { graph?.redraw?.(); } };
}
