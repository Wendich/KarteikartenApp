'use strict';
/* Röhrenmonitor um das Börsenspiel (Pages/Boerse/Index.cshtml, css/roehrenmonitor.css).

   Retro, Zeilen und Helligkeit merkt sich der Browser. Ausgeschaltet bleibt der Monitor nur bis zum nächsten Öffnen der Seite.
   Gewölbt wird zweimal nach derselben Rechnung: das Spiel selbst mit einem SVG-Filter (#woelbung) und der Schleier aus Bildzeilen,
   Vignette und Röhrenkante mit einem Shader. Klicks rechnet der Browser beim Filter nicht mit um. Weil die Wölbung dem Monitorbild
   folgt und klein ist, sind das in den Ecken rund 10 Punkte, in der Mitte nichts. Stärker wölben hieße danebenklicken. */
(() => {
  const roehre = document.getElementById('roehre'), rahmen = document.getElementById('boerse-rahmen');
  if (!roehre || !rahmen) return;
  const taste = n => roehre.querySelector(`[data-taste="${n}"]`);
  const lesen = (k, sonst) => { try { return localStorage.getItem('roehre-' + k) ?? sonst; } catch { return sonst; } };
  const merken = (k, v) => { try { localStorage.setItem('roehre-' + k, v); } catch { /* privates Fenster */ } };

  const DUNKELSTE = 4;                       // Stufen zu je 14 %, das Bild bleibt also immer lesbar
  let dunkel = Math.min(DUNKELSTE, Math.max(0, Math.round(+lesen('dunkel', 0)) || 0));
  let zeilen = lesen('zeilen', '1') === '1', retro = lesen('retro', '1') === '1', an = true;

  /* ───────── Schleier ───────── */
  const BOGEN = { x: 8, y: 9 };             // So weit wölben sich die Kanten der Schirmöffnung in images/roehrenmonitor.webp (Bildpunkte)
  const WERTE = { zeilenTiefe: 0.28, zeilenAbstand: 3.0, vignette: 0.30, kante: 400.0 };
  const leinwand = document.getElementById('roehre-schleier');
  const schleier = (() => {
    const gl = leinwand.getContext('webgl', { alpha: true, premultipliedAlpha: true, antialias: false });
    if (!gl) return null;
    const VS = 'attribute vec2 p; varying vec2 uv; void main() { uv = vec2(p.x, -p.y) * 0.5 + 0.5; gl_Position = vec4(p, 0.0, 1.0); }';
    const FS = `precision highp float;
      varying vec2 uv;
      uniform vec2 groesse;
      uniform vec2 bogen;
      uniform float tiefe, abstand, vignette, kante;
      void main() {
        vec2 q = uv * 2.0 - 1.0;
        q += q * q.yx * q.yx * bogen;
        q = q * 0.5 + 0.5;
        float zeile = 1.0 - tiefe * (0.5 + 0.5 * sin(q.y * groesse.y * 6.2831853 / abstand));
        vec2 v = q * (1.0 - q.yx);
        // Nie unter 60 %: In den Ecken stehen Knöpfe, ungebremst blieben dort nur 7 % Helligkeit.
        float rand = mix(0.6, 1.0, pow(clamp(v.x * v.y * 15.0, 0.0, 1.0), vignette));
        vec2 k = clamp(min(q, 1.0 - q) * kante, 0.0, 1.0);
        gl_FragColor = vec4(0.0, 0.0, 0.0, 1.0 - zeile * rand * k.x * k.y);
      }`;
    let ort = null;
    function bauen() {
      const pr = gl.createProgram();
      for (const [art, text] of [[gl.VERTEX_SHADER, VS], [gl.FRAGMENT_SHADER, FS]]) {
        const s = gl.createShader(art); gl.shaderSource(s, text); gl.compileShader(s); gl.attachShader(pr, s);
      }
      gl.linkProgram(pr);
      if (!gl.getProgramParameter(pr, gl.LINK_STATUS)) return false;
      gl.useProgram(pr);
      gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
      const p = gl.getAttribLocation(pr, 'p');
      gl.enableVertexAttribArray(p); gl.vertexAttribPointer(p, 2, gl.FLOAT, false, 0, 0);
      ort = Object.fromEntries(['groesse', 'bogen', 'tiefe', 'abstand', 'vignette', 'kante'].map(n => [n, gl.getUniformLocation(pr, n)]));
      return true;
    }
    if (!bauen()) return null;
    leinwand.addEventListener('webglcontextlost', e => e.preventDefault());
    leinwand.addEventListener('webglcontextrestored', () => { if (bauen()) schleierMalen(); });
    return { gl, get ort() { return ort; } };
  })();
  // Gemalt wird nur bei neuer Größe oder Taste, nicht laufend: Das Bild steht, also braucht es keine Rechenzeit.
  function schleierMalen() {
    if (!schleier) return;
    const { gl, ort } = schleier, dichte = window.devicePixelRatio || 1;
    const B = Math.round(leinwand.clientWidth * dichte), H = Math.round(leinwand.clientHeight * dichte);
    if (!B || !H || gl.isContextLost()) return;
    if (leinwand.width !== B) leinwand.width = B;
    if (leinwand.height !== H) leinwand.height = H;
    gl.viewport(0, 0, B, H);
    gl.uniform2f(ort.groesse, B, H);
    // In der schmalen Fassung reicht das Spiel bis in die Ecken, dort bleibt der Schirm flach.
    const flach = !roehre.classList.contains('bild');
    gl.uniform2f(ort.bogen, flach ? 0 : 2 * BOGEN.x * punkt / leinwand.clientWidth, flach ? 0 : 2 * BOGEN.y * punkt / leinwand.clientHeight);
    gl.uniform1f(ort.tiefe, zeilen ? WERTE.zeilenTiefe : 0);
    gl.uniform1f(ort.abstand, WERTE.zeilenAbstand * Math.max(1, Math.round(dichte)));
    gl.uniform1f(ort.vignette, WERTE.vignette);
    gl.uniform1f(ort.kante, WERTE.kante);
    gl.drawArrays(gl.TRIANGLES, 0, 3);
  }
  roehre.classList.toggle('ohne-gl', !schleier);

  /* ───────── Wölbung des Spiels ─────────
     Karte für feDisplacementMap: Rot = Verschiebung nach rechts, Grün = nach unten, 128 = keine. Wie beim Shader wächst sie mit dem Quadrat
     des Abstands zur Mitte. Die Form ist immer gleich, bei anderer Größe ändern sich nur Maße und Stärke. */
  const karte = document.getElementById('woelbung-karte'), weite = document.getElementById('woelbung-weite');
  function karteMalen() {
    const N = 128, c = document.createElement('canvas'); c.width = c.height = N;
    const k = c.getContext('2d'), bild = k.createImageData(N, N), gross = Math.max(BOGEN.x, BOGEN.y);
    for (let y = 0, o = 0; y < N; y++) for (let x = 0; x < N; x++, o += 4) {
      const u = (x + 0.5) / N * 2 - 1, v = (y + 0.5) / N * 2 - 1;
      bild.data[o] = Math.round(127.5 + 127.5 * u * v * v * BOGEN.x / gross);
      bild.data[o + 1] = Math.round(127.5 + 127.5 * v * u * u * BOGEN.y / gross);
      bild.data[o + 2] = 128; bild.data[o + 3] = 255;
    }
    k.putImageData(bild, 0, 0);
    karte.setAttribute('href', c.toDataURL());
  }
  function woelben() {
    if (!karte || !roehre.classList.contains('bild')) return;
    if (!karte.hasAttribute('href')) karteMalen();
    karte.setAttribute('width', rahmen.offsetWidth); karte.setAttribute('height', rahmen.offsetHeight);
    weite.setAttribute('scale', (2 * Math.max(BOGEN.x, BOGEN.y) * punkt).toFixed(2));
  }

  /* ───────── Größe ───────── */
  let punkt = 1;                             // Größe eines Bildpunkts aus images/roehrenmonitor.webp auf dem Bildschirm
  function messen() {
    const b = roehre.clientWidth;
    punkt = b / 1196;                                                // 1196 = Breite des Bildes
    roehre.style.setProperty('--s', punkt.toFixed(4) + 'px');
    roehre.classList.toggle('bild', b >= 1000);                      // darunter wären die Tasten im Bild zu klein
    schleierMalen(); woelben();
  }

  /* ───────── Tasten ───────── */
  function spielFaerben() {
    let d = null;
    try { d = rahmen.contentDocument; } catch { /* fremde Seite */ }
    if (!d?.documentElement) return;
    const alle = [d, d.querySelector('#v-tief iframe')?.contentDocument].filter(Boolean);
    for (const x of alle) {
      x.documentElement.classList.toggle('zeilen', zeilen);          // nur fürs Vollbild (boerse/spiel/roehre.css)
      if (x.documentElement.classList.contains('roehre') === retro) continue;
      x.documentElement.classList.toggle('roehre', retro);
      x.defaultView?.dispatchEvent(new Event('resize'));             // Kurven passen ihre Achsen an
    }
  }
  function zeigen() {
    roehre.style.setProperty('--abdunkeln', String(dunkel * 0.14));
    roehre.classList.toggle('zeilen', zeilen);
    roehre.classList.toggle('retro', retro);
    roehre.classList.toggle('aus', !an);
    taste('retro').setAttribute('aria-pressed', String(retro));
    taste('zeilen').setAttribute('aria-pressed', String(zeilen));
    taste('netz').setAttribute('aria-pressed', String(an));
    taste('hell').setAttribute('aria-label', `Helligkeit ${100 - dunkel * 14} %`);
    for (const n of ['retro', 'zeilen', 'hell', 'vollbild']) taste(n).disabled = !an;
  }
  function schalten() {
    an = !an;
    roehre.classList.toggle('an', an);       // Einblenden nur nach dem Einschalten, nicht beim Laden der Seite
    zeigen();
  }

  taste('retro').onclick = () => { retro = !retro; merken('retro', retro ? 1 : 0); zeigen(); spielFaerben(); };
  taste('zeilen').onclick = () => { zeilen = !zeilen; merken('zeilen', zeilen ? 1 : 0); zeigen(); schleierMalen(); spielFaerben(); };
  taste('hell').onclick = () => { dunkel = (dunkel + 1) % (DUNKELSTE + 1); merken('dunkel', dunkel); zeigen(); };
  taste('netz').onclick = schalten;
  document.getElementById('roehre-aus').onclick = schalten;
  // Den eigenen Knopf des Spiels drücken: Der kennt auch den Ersatz für Browser ohne Vollbild.
  taste('vollbild').onclick = () => rahmen.contentDocument?.getElementById('btnVollbild')?.click();
  rahmen.addEventListener('load', spielFaerben);
  zeigen();
  messen();
  new ResizeObserver(messen).observe(roehre);
})();
