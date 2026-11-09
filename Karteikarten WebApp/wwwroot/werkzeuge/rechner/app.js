// Oberfläche: Tastenfeld, Tastatur, Verlauf, Speicher, Thema.
import { evaluate, setAngle, getAngle, getScope, math, format } from './engine.js';
import { initPanels } from './panels.js';

const $ = (id) => document.getElementById(id);
const expr = $('expr'), result = $('result');
// Eigener Namensraum: der Rechner teilt sich localStorage mit der übrigen Webapp.
const SPEICHER_PREFIX = 'rechner-';
const safeGet = (k) => { try { return localStorage.getItem(SPEICHER_PREFIX + k); } catch { return null; } };
const safeSet = (k, v) => { try { localStorage.setItem(SPEICHER_PREFIX + k, v); } catch { /* Speicher gesperrt */ } };

let memory = 0;
let justEvaluated = false;
let history = [];
try { history = JSON.parse(safeGet('verlauf') || '[]'); } catch { history = []; }
if (!Array.isArray(history)) history = [];

// ---- Tastendefinitionen: [Beschriftung, Einfügetext, Vorlesetext, Klasse] ----
const KEYS = [
  ['AC', 'clear', 'Alles löschen', 'op'], ['(', '(', 'Klammer auf'], [')', ')', 'Klammer zu'], ['%', '%', 'Prozent', 'op'],
  ['7', '7'], ['8', '8'], ['9', '9'], ['÷', '÷', 'Geteilt durch', 'op'],
  ['4', '4'], ['5', '5'], ['6', '6'], ['×', '×', 'Mal', 'op'],
  ['1', '1'], ['2', '2'], ['3', '3'], ['−', '−', 'Minus', 'op'],
  ['±', 'neg', 'Vorzeichen wechseln', 'op'], ['0', '0'], ['.', '.', 'Dezimalpunkt'], ['+', '+', 'Plus', 'op'],
  ['=', 'eval', 'Gleich', 'eq'],
];
const MEM = [['MC', 'mc', 'Speicher löschen'], ['MR', 'mr', 'Speicher abrufen'], ['M+', 'mplus', 'Zum Speicher addieren'], ['M−', 'mminus', 'Vom Speicher abziehen'], ['⌫', 'back', 'Rücktaste']];

const SCI = {
  Trigonometrie: [['sin', 'sin('], ['cos', 'cos('], ['tan', 'tan('], ['sin⁻¹', 'asin('], ['cos⁻¹', 'acos('], ['tan⁻¹', 'atan('],
    ['sinh', 'sinh('], ['cosh', 'cosh('], ['tanh', 'tanh('], ['sinh⁻¹', 'asinh('], ['cosh⁻¹', 'acosh('], ['tanh⁻¹', 'atanh(']],
  Funktionen: [['log', 'log10('], ['ln', 'ln('], ['log₂', 'log2('], ['eˣ', 'e^('], ['10ˣ', '10^('], ['xʸ', '^'],
    ['√', '√('], ['∛', '∛('], ['ʸ√x', 'nthRoot('], ['n!', '!'], ['|x|', 'abs('], ['mod', ' mod '], ['ans', 'ans'], [',', ',']],
  Konstanten: [['π', 'π'], ['e', 'e'], ['φ', 'φ'], ['c', 'c'], ['h', 'h'], ['G', 'G'], ['Nₐ', 'Na'], ['k', 'k'], ['i', 'i']],
  'Komplex, Zahlensysteme und Bitoperationen': [['0b', '0b'], ['0o', '0o'], ['0x', '0x'], ['AND', ' AND '], ['OR', ' OR '], ['XOR', ' XOR '], ['NOT', 'NOT '], ['<<', ' << '], ['>>', ' >> '], ['=', ' = ']],
};

function keyButton([label, act, aria, cls = '']) {
  const b = document.createElement('button');
  b.type = 'button';
  b.className = `k ${cls}`.trim();
  b.textContent = label;
  b.setAttribute('aria-label', aria || label);
  b.dataset.act = act;
  b.dataset.name = aria || label;
  return b;
}

function buildKeys() {
  $('keys').replaceChildren(...KEYS.map((k) => keyButton(k)));
  $('memrow').replaceChildren(...MEM.map((k, i) => {
    const b = keyButton(k);
    if (i < 4) b.setAttribute('aria-keyshortcuts', `Alt+${i + 1}`);
    return b;
  }));
  const sci = $('scikeys');
  sci.replaceChildren();
  for (const [title, keys] of Object.entries(SCI)) {
    const h = document.createElement('h3'); h.textContent = title;
    const g = document.createElement('div'); g.className = 'kgrid';
    g.replaceChildren(...keys.map(([l, ins]) => keyButton([l, ins, l, 'fn'])));
    sci.append(h, g);
  }
  const angle = $('angle');
  angle.replaceChildren(...['deg', 'rad', 'grad'].map((m) => {
    const b = document.createElement('button');
    b.type = 'button'; b.role = 'radio'; b.dataset.angle = m; b.textContent = m.toUpperCase();
    b.setAttribute('aria-checked', String(getAngle() === m));
    return b;
  }));
}

// ---- Editing helpers ----
function insert(text) {
  if (justEvaluated) {
    const startsOp = /^[+×÷−^!%]|^ (mod|AND|OR|XOR|<<|>>)/.test(text);
    expr.value = startsOp ? 'ans' : '';
    justEvaluated = false;
  }
  const s = expr.selectionStart ?? expr.value.length, e = expr.selectionEnd ?? s;
  expr.setRangeText(text, s, e, 'end');
  expr.focus();
  preview();
}

function setResult(text, cls = '') {
  result.className = `result ${cls}`.trim();
  result.textContent = text;
}

function preview() {
  if (!expr.value.trim()) return setResult('0');
  try { setResult(evaluate(expr.value, false).text || '0'); } catch { /* incomplete input: keep last preview */ }
}

function commit() {
  const src = expr.value.trim();
  if (!src) return;
  try {
    const { text } = evaluate(src);
    setResult(text, 'final pop');
    justEvaluated = true;
    addHistory(src, text);
    renderDefined();
  } catch (err) {
    setResult(err.message, 'err');
  }
}

function currentValue() {
  try { return math.number(evaluate(expr.value || '0', false).value); } catch { return NaN; }
}

// True when value is exactly `−( ... )` with the first "(" closing at the very end.
function wrapped(v) {
  if (!v.startsWith('−(')) return false;
  let depth = 0;
  for (let i = 1; i < v.length; i++) {
    if (v[i] === '(') depth++;
    else if (v[i] === ')' && --depth === 0) return i === v.length - 1;
  }
  return false;
}

function act(a) {
  switch (a) {
    case 'clear': expr.value = ''; justEvaluated = false; setResult('0'); expr.focus(); return;
    case 'back': expr.value = expr.value.slice(0, -1); justEvaluated = false; preview(); return;
    case 'neg': expr.value = wrapped(expr.value) ? expr.value.slice(2, -1) : expr.value ? `−(${expr.value})` : ''; preview(); return;
    case 'eval': return commit();
    case 'mc': memory = 0; break;
    case 'mr': insert(String(memory)); break;
    case 'mplus': case 'mminus': {
      const v = currentValue();
      if (!Number.isFinite(v)) return setResult('Für den Speicher wird eine Zahl gebraucht', 'err');
      memory += a === 'mplus' ? v : -v;
      break;
    }
    default: return insert(a);
  }
  $('memrow').firstElementChild.classList.toggle('on', memory !== 0);
  annunciators();
  $('memrow').children[1].title = `Speicher: ${format(memory)}`;
}

// ---- Verlauf ----
function addHistory(e, r) {
  history.push({ e, r });
  safeSet('verlauf', JSON.stringify(history));
  renderHistory();
}

function historyCsv() {
  const q = (s) => `"${String(s).replace(/"/g, '""')}"`;
  return ['Ausdruck,Ergebnis', ...history.map((h) => `${q(h.e)},${q(h.r)}`)].join('\n');
}

function renderHistory() {
  $('histempty').hidden = history.length > 0;
  $('history').replaceChildren(...history.slice().reverse().map((h) => {
    const li = document.createElement('li');
    const b = document.createElement('button');
    b.type = 'button';
    b.setAttribute('aria-label', `${h.e} gleich ${h.r} übernehmen`);
    const e = document.createElement('span'); e.className = 'he'; e.textContent = h.e;
    const r = document.createElement('span'); r.className = 'hr'; r.textContent = `= ${h.r}`;
    b.append(e, r);
    b.addEventListener('click', () => { expr.value = h.e; justEvaluated = false; expr.focus(); preview(); });
    li.append(b);
    return li;
  }));
}

function renderHistTools() {
  const mk = (label, aria, fn) => {
    const b = keyButton([label, label, aria]);
    b.addEventListener('click', fn);
    return b;
  };
  $('histtools').replaceChildren(
    mk('CSV', 'Verlauf als CSV speichern', () => {
      const a = document.createElement('a');
      a.href = URL.createObjectURL(new Blob([historyCsv()], { type: 'text/csv' }));
      a.download = 'rechenverlauf.csv'; a.click(); URL.revokeObjectURL(a.href);
    }),
    mk('Kopieren', 'Verlauf in die Zwischenablage kopieren', () => navigator.clipboard?.writeText(historyCsv())),
    mk('Leeren', 'Verlauf löschen', () => { history = []; safeSet('verlauf', '[]'); renderHistory(); }),
  );
}

function renderDefined() {
  const names = Object.entries(getScope()).filter(([k]) => !['pi', 'e', 'phi', 'c', 'h', 'G', 'Na', 'k', 'ans'].includes(k));
  const el = $('defined');
  el.hidden = !names.length;
  el.textContent = names.map(([k, v]) => (typeof v === 'function' ? `${k}(…)` : `${k} = ${format(v)}`)).join('  ·  ');
}

// ---- Verdrahtung ----
function annunciators() {
  $('an-angle').textContent = getAngle().toUpperCase();
  $('an-mem').classList.toggle('on', memory !== 0);
}

document.addEventListener('click', (e) => {
  const k = e.target.closest('.k[data-act]');
  if (k && k.closest('#keys, #memrow, #scikeys')) {
    return act(k.dataset.act);
  }
  const a = e.target.closest('#angle button');
  if (a) {
    setAngle(a.dataset.angle);
    for (const b of $('angle').children) b.setAttribute('aria-checked', String(b === a));
    annunciators();
    preview();
  }
});

expr.addEventListener('input', () => { justEvaluated = false; preview(); });
expr.addEventListener('keydown', (e) => {
  if (e.key === 'Enter') { e.preventDefault(); commit(); }
  else if (e.key === 'Escape') act('clear');
});
document.addEventListener('keydown', (e) => {
  const dm = /^Digit([1-4])$/.exec(e.code);
  if (e.altKey && dm) { e.preventDefault(); act(MEM[dm[1] - 1][1]); return; }
  const t = e.target;
  const editing = t.closest?.('input, textarea, select, dialog, button, [role=tab], [role=radio]');
  if (!editing && e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) expr.focus();
});

const panels = initPanels($('tabs'), $('panel'));
annunciators();
buildKeys();
renderHistTools();
renderHistory();
renderDefined();

// Thema der Hauptseite übernehmen: beim Umschalten meldet sich die Seite per postMessage,
// in anderen Tabs greift zusätzlich das storage-Ereignis.
function themaUebernehmen(wert) {
  const t = wert === 'light' ? 'light' : 'dark';
  if (document.documentElement.dataset.theme === t) return;
  document.documentElement.dataset.theme = t;
  panels.redraw();
}
addEventListener('message', (e) => {
  if (e.origin === location.origin && e.data && e.data.typ === 'thema') themaUebernehmen(e.data.wert);
});
addEventListener('storage', (e) => {
  if (e.key === 'karteikarten-theme') themaUebernehmen(e.newValue);
});

if (parent !== window) {
  // Höhe an die einbettende Seite melden, damit der Rahmen ohne eigenen Scrollbalken auskommt.
  const hoeheMelden = () => parent.postMessage({ typ: 'rechner-hoehe', hoehe: Math.ceil(document.body.getBoundingClientRect().height) }, location.origin);
  new ResizeObserver(hoeheMelden).observe(document.body);
  addEventListener('load', hoeheMelden);
  hoeheMelden();
} else {
  expr.focus();
}
