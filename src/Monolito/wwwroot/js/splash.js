// Abertura "Galáxia": uma espiral de pontos gira e se junta no nome.
const Splash = (() => {
  const canvas = document.querySelector('#galaxy');
  const R = Math.random;
  const clamp = v => Math.max(0, Math.min(1, v));
  const out = t => 1 - Math.pow(1 - t, 4);
  const inOut = t => t < .5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
  const END = 2.6; // depois disso nada mais se mexe
  let ctx, w, h, step, dots = [], frame = 0;

  // pinta o nome fora da tela e guarda onde ficou branco
  function build() {
    const ratio = Math.min(devicePixelRatio, 1.5);
    w = canvas.width = Math.round(innerWidth * ratio);
    h = canvas.height = Math.round(innerHeight * ratio);
    ctx = canvas.getContext('2d');
    const off = document.createElement('canvas');
    off.width = w; off.height = h;
    const o = off.getContext('2d', { willReadFrequently: true });
    o.fillStyle = '#fff';
    o.textAlign = 'center';
    o.textBaseline = 'middle';
    o.font = `600 ${w * .09}px "Segoe UI Variable Display","Segoe UI"`;
    o.fillText('monólito', w / 2, h / 2);
    const data = o.getImageData(0, 0, w, h).data;
    step = Math.max(4, Math.round(w / 400));
    dots = [];
    for (let y = 0; y < h; y += step)
      for (let x = 0; x < w; x += step) {
        if (data[(y * w + x) * 4 + 3] <= 128) continue;
        const r = Math.pow(R(), .7);
        dots.push({
          x, y, r, c: clamp((x / w - .25) * 2), d: R() * .2,
          a: r * 7 + (R() < .5 ? 0 : Math.PI) + (R() - .5) * .7,
          rad: w * .04 + r * w * .3,
        });
      }
  }

  function paint(time) {
    ctx.globalCompositeOperation = 'source-over';
    ctx.fillStyle = time >= END ? 'rgb(2,2,10)' : 'rgba(2,2,10,.28)'; // deixa rastro
    ctx.fillRect(0, 0, w, h);
    ctx.globalCompositeOperation = 'lighter';
    const size = step * .66;
    for (const p of dots) {
      const spin = p.a + time * (2.6 - p.r * 1.4), grow = out(clamp(time / .5)), join = inOut(clamp((time - .7 - p.d) / .8));
      const gx = w / 2 + Math.cos(spin) * p.rad * grow, gy = h / 2 + Math.sin(spin) * p.rad * grow * .42;
      const hue = join < .6 ? 255 + p.r * 80 : 195 + p.c * 80;
      ctx.fillStyle = `hsla(${hue},95%,${66 + join * 24}%,${.35 + join * .65})`;
      ctx.fillRect(gx + (p.x - gx) * join, gy + (p.y - gy) * join, size, size);
    }
    // um reflexo passa pelo nome já formado
    const shine = (time - 1.6) / .6;
    if (shine > 0 && shine < 1) {
      const sx = w * (.22 + shine * .56);
      ctx.fillStyle = 'rgba(255,255,255,.7)';
      for (const p of dots) if (Math.abs(p.x - sx + (p.y - h / 2) * .5) < w * .014) ctx.fillRect(p.x - 1, p.y - 1, size + 2, size + 2);
    }
  }

  function stop() { cancelAnimationFrame(frame); }

  function play() {
    stop();
    let start = 0;
    const draw = now => {
      start ||= now;
      // a janela pode mudar de tamanho enquanto abre
      if (canvas.width !== Math.round(innerWidth * Math.min(devicePixelRatio, 1.5))) build();
      const time = (now - start) / 1000;
      paint(Math.min(time, END));
      if (time < END) frame = requestAnimationFrame(draw);
    };
    build();
    frame = requestAnimationFrame(draw);
  }

  // nome já formado, parado (tela de atualização)
  function still() {
    stop();
    build();
    paint(END);
  }

  return { play, still, stop };
})();
Splash.play();
