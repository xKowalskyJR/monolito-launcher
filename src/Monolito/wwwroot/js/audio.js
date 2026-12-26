// Sons e música gerados na hora (originais), sem arquivos de áudio.
const Sound = (() => {
  let ctx, fx, music, timer, wet;
  const cfg = { sounds: true, music: true, volume: 60 };
  let present = true, nap;
  // sem música não há por que manter o áudio processando silêncio
  const doze = () => { clearTimeout(nap); if (!cfg.music) nap = setTimeout(() => ctx.suspend(), 6000); };

  function ensure() {
    if (ctx) return;
    ctx = new AudioContext();
    fx = ctx.createGain(); fx.connect(ctx.destination);
    music = ctx.createGain(); music.gain.value = 0;
    const lp = ctx.createBiquadFilter(); lp.type = 'lowpass'; lp.frequency.value = 1100;
    // eco suave para dar ambiente
    const delay = ctx.createDelay(1); delay.delayTime.value = .43;
    const fb = ctx.createGain(); fb.gain.value = .42;
    wet = ctx.createGain(); wet.connect(lp);
    wet.connect(delay); delay.connect(fb); fb.connect(delay); delay.connect(lp);
    lp.connect(music); music.connect(ctx.destination);
  }

  function tone(freq, dur, { gain = .12, type = 'sine', to, at = 0, attack = .005, out = fx } = {}) {
    const t = ctx.currentTime + at, o = ctx.createOscillator(), g = ctx.createGain();
    o.type = type; o.frequency.setValueAtTime(freq, t);
    if (to) o.frequency.exponentialRampToValueAtTime(to, t + dur);
    g.gain.setValueAtTime(0, t);
    g.gain.linearRampToValueAtTime(gain, t + attack);
    g.gain.exponentialRampToValueAtTime(.0001, t + dur);
    o.connect(g); g.connect(out); o.start(t); o.stop(t + dur + .05);
  }

  const effects = {
    move: () => tone(620, .07, { gain: .07, to: 520 }),
    select: () => { tone(660, .14); tone(990, .2, { at: .05, gain: .09 }); },
    back: () => tone(440, .14, { to: 300, gain: .09 }),
    tab: () => tone(330, .18, { to: 660, gain: .08, type: 'triangle' }),
    open: () => { tone(520, .2, { gain: .07 }); tone(780, .25, { at: .06, gain: .05 }); },
    launch: () => [392, 523, 659, 784].forEach((f, i) => tone(f, .9 - i * .1, { at: i * .08, gain: .07, type: 'triangle' })),
    boot: () => [196, 294, 392, 494, 587].forEach((f, i) => tone(f, 2.4, { at: i * .12, gain: .05, attack: .5 }))
  };

  const chords = [[130.8, 196, 329.6, 493.9], [110, 164.8, 261.6, 392], [87.3, 174.6, 261.6, 329.6], [98, 146.8, 293.7, 440]];
  let step = 0;
  function pad() {
    chords[step++ % chords.length].forEach((f, i) => tone(f, 9, { gain: .05, attack: 3, type: i ? 'sine' : 'triangle', out: wet }));
    tone([784, 659, 587, 988][step % 4], 2.5, { gain: .018, at: 3.5, attack: .05, out: wet });
  }

  function apply() {
    if (!ctx) return;
    fx.gain.value = cfg.volume / 100;
    music.gain.setTargetAtTime(cfg.music ? cfg.volume / 100 * .8 : 0, ctx.currentTime, .6);
    if (cfg.music && !timer) { pad(); timer = setInterval(pad, 7000); }
    if (!cfg.music && timer) { clearInterval(timer); timer = null; }
    if (present) ctx.resume();
    doze();
  }

  return {
    configure(s) { Object.assign(cfg, { sounds: s.sounds, music: s.music, volume: s.volume }); ensure(); apply(); },
    play(name) {
      if (!ctx || !cfg.sounds || !present) return;
      const start = () => { effects[name]?.(); doze(); };
      ctx.state === 'running' ? start() : ctx.resume().then(start);
    },
    // silencia quando você sai do launcher (Alt+Tab ou jogo aberto)
    active(on) {
      present = on;
      if (!ctx) return;
      if (on) { ctx.resume(); apply(); }
      else { clearInterval(timer); timer = null; ctx.suspend(); }
    }
  };
})();
