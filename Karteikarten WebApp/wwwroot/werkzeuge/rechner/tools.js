// Reine Rechenlogik der Werkzeugreiter (Einheiten, Zahlensysteme, Matrizen, Statistik, Loeser). Kein DOM.
import { math, format, rawEvaluate } from './engine.js';

// ---- Einheiten ----
export const UNITS = {
  'Länge': ['m', 'km', 'cm', 'mm', 'mile', 'yard', 'ft', 'inch'],
  Masse: ['kg', 'g', 'mg', 'lb', 'oz'],
  Temperatur: ['degC', 'degF', 'K'],
  Zeit: ['s', 'minute', 'hour', 'day', 'week'],
  Daten: ['bit', 'byte', 'kB', 'MB', 'GB', 'TB'],
};

export function convertUnit(value, from, to) {
  if (String(value).trim() === '' || !Number.isFinite(+value)) throw new Error('Zum Umrechnen bitte eine Zahl eingeben');
  return math.unit(+value, from).toNumber(to);
}

// ---- Zahlensysteme ----
const RADIX = { BIN: 2, OCT: 8, DEC: 10, HEX: 16 };
export function convertBase(text, from) {
  const s = String(text).trim().toLowerCase();
  const r = RADIX[from];
  const digits = '0123456789abcdef'.slice(0, r);
  if (!s.replace(/^-/, '') || [...s.replace(/^-/, '')].some((ch) => !digits.includes(ch))) throw new Error(`Keine gültige ${from}-Zahl`);
  const neg = s.startsWith('-');
  let n = 0n;
  for (const ch of s.replace(/^-/, '')) n = n * BigInt(r) + BigInt(digits.indexOf(ch));
  if (neg) n = -n;
  const out = {};
  for (const [name, radix] of Object.entries(RADIX)) out[name] = n.toString(radix).toUpperCase();
  return out;
}

// ---- Matrizen ----
const parseM = (s) => {
  const v = rawEvaluate(s);
  if (!math.isMatrix(v) && !Array.isArray(v)) throw new Error('Matrix muss so aussehen: [[1,2],[3,4]]');
  return v;
};
export const MATRIX_OPS = {
  'A + B': (a, b) => math.add(a, b),
  'A × B': (a, b) => math.multiply(a, b),
  'det A': (a) => math.det(a),
  'inv A': (a) => math.inv(a),
  'Aᵀ': (a) => math.transpose(a),
};
export function matrixOp(op, aText, bText) {
  const a = parseM(aText);
  const b = op.includes('B') ? parseM(bText) : undefined;
  return format(MATRIX_OPS[op](a, b));
}

// ---- Statistik ----
export function parseList(s) {
  const xs = String(s).split(/[\s,;]+/).filter(Boolean).map(Number);
  if (!xs.length || xs.some((n) => !Number.isFinite(n))) throw new Error('Zahlen mit Komma oder Leerzeichen getrennt eingeben');
  return xs;
}
export function stats(list) {
  const xs = parseList(list);
  const sample = xs.length > 1; // Stichprobenvarianz ist für n = 1 nicht definiert
  return {
    count: xs.length, mean: math.mean(xs), median: math.median(xs),
    variance: sample ? math.variance(xs) : undefined, stdDev: sample ? math.std(xs) : undefined,
  };
}
export function regression(xText, yText) {
  const x = parseList(xText), y = parseList(yText);
  if (x.length !== y.length || x.length < 2) throw new Error('X und Y brauchen gleich viele Werte, mindestens 2');
  const mx = math.mean(x), my = math.mean(y);
  const sxy = math.sum(x.map((v, i) => (v - mx) * (y[i] - my)));
  const sxx = math.sum(x.map((v) => (v - mx) ** 2));
  const syy = math.sum(y.map((v) => (v - my) ** 2));
  if (sxx === 0) throw new Error('Die X-Werte dürfen nicht alle gleich sein');
  const slope = sxy / sxx;
  return { slope, intercept: my - slope * mx, r: syy === 0 ? NaN : sxy / Math.sqrt(sxx * syy) };
}

// ---- Gleichungslöser ----
// Polynomnullstellen nach Durand–Kerner. Koeffizienten mit höchster Potenz zuerst.
export const MAX_DEGREE = 10;
export function polyRoots(text) {
  let c = parseList(text);
  while (c.length && c[0] === 0) c.shift();
  if (c.length < 2) throw new Error('Mindestens 2 Koeffizienten nötig (z. B. 1 -3 2)');
  const n = c.length - 1;
  if (n > MAX_DEGREE) throw new Error(`Der Grad ist auf ${MAX_DEGREE} begrenzt`);
  c = c.map((v) => v / c[0]);
  const P = (z) => c.reduce((acc, k) => math.add(math.multiply(acc, z), k), math.complex(0, 0));
  let r = Array.from({ length: n }, (_, i) => math.pow(math.complex(0.4, 0.9), i));
  let delta = NaN;
  for (let it = 0; it < 500; it++) {
    delta = 0;
    r = r.map((zi, i) => {
      let d = P(zi);
      for (let j = 0; j < n; j++) if (j !== i) d = math.divide(d, math.subtract(zi, r[j]));
      delta = Math.max(delta, math.abs(d));
      return math.subtract(zi, d);
    });
    if (delta < 1e-13) break;
  }
  // Mehrfache Nullstellen bleiben knapp über 1e-13 stehen; deshalb zählt auch ein winziger relativer Rest |P(z)|. NaN scheitert.
  const sumC = c.reduce((a, k) => a + Math.abs(k), 0);
  const ok = (z) => math.abs(P(z)) <= 1e-9 * sumC * Math.max(1, math.abs(z)) ** n;
  if (!(delta < 1e-13) && !r.every(ok)) throw new Error('Die Nullstellen sind nicht konvergiert');
  return r.map((z) => {
    const re = Math.abs(z.re) < 1e-9 ? 0 : z.re, im = Math.abs(z.im) < 1e-9 ? 0 : z.im;
    return format(im === 0 ? re : math.complex(re, im));
  });
}
export function solveSystem(aText, bText) {
  const a = parseM(aText), b = rawEvaluate(bText);
  const sol = math.lusolve(a, b);
  return math.flatten(math.matrix(sol)).toArray().map(format);
}
