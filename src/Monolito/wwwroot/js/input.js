// Teclado e controle. Nada é lido quando o launcher não está em foco.
(() => {
  const device = d => {
    document.body.classList.toggle('pad', d !== 'key');
    if (state.device !== d) { state.device = d; renderHints(); }
  };

  const keys = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right', Enter: 'ok', Escape: 'back', Backspace: 'back', KeyF: 'search', KeyO: 'options', Home: 'control', ContextMenu: 'options', PageUp: 'prev', PageDown: 'next' };

  addEventListener('keydown', e => {
    if (e.altKey || e.ctrlKey || e.metaKey) return; // Alt+Tab, Alt+F4 etc. são do Windows
    device('key');
    const ov = overlays.at(-1);
    if (ov?.type) { // teclado virtual aberto: aceita o teclado de verdade também
      if (e.key.length === 1) { ov.type(e.key); return e.preventDefault(); }
      if (e.code === 'Backspace') { ov.erase(); return e.preventDefault(); }
      if (e.code === 'Enter') { ov.finish(); return e.preventDefault(); }
    }
    const area = document.activeElement?.tagName === 'TEXTAREA';
    const typing = area || document.activeElement?.tagName === 'INPUT';
    if (typing) {
      if (e.code === 'Escape' || (!area && (e.code === 'Enter' || e.code === 'ArrowUp' || e.code === 'ArrowDown'))) {
        document.activeElement.blur();
        e.preventDefault();
        if (ov && (e.code === 'ArrowUp' || e.code === 'ArrowDown')) command(keys[e.code]);
        else if (ov && e.code === 'Enter') command('down');
      }
      return;
    }
    const cmd = keys[e.code];
    if (!cmd) return;
    e.preventDefault();
    if (!$('#splash').classList.contains('gone') || (e.repeat && (cmd === 'ok' || cmd === 'back'))) return;
    command(cmd);
  });

  addEventListener('mousemove', e => { if (e.movementX || e.movementY) device('key'); });
  addEventListener('contextmenu', e => e.preventDefault());
  let wheel = 0;
  addEventListener('wheel', e => {
    if (overlays.length || Date.now() - wheel < 90) return;
    wheel = Date.now();
    state.zone = 'row';
    command((e.deltaY || e.deltaX) > 0 ? 'right' : 'left');
  }, { passive: true });

  const buttons = { 4: 'prev', 5: 'next', 17: 'ok', 0: 'ok', 1: 'back', 2: 'search', 3: 'options', 9: 'options', 12: 'up', 13: 'down', 14: 'left', 15: 'right', 16: 'control', 8: 'control' };
  const directions = ['up', 'down', 'left', 'right'];
  const held = new Map(); // comando -> próximo instante de repetição
  let armed = false;      // só aceita depois que todos os botões foram soltos
  let hostActive = true;  // o app avisa quando a janela perde o foco

  // No app, quem lê o controle é o Windows (mensagens 'pad'); no navegador, a API de gamepad.
  const idle = () => ({ kind: 'ps', buttons: [], axes: [0, 0], touch: null });
  let native = idle();
  const latched = new Set(); // toque rápido entre dois quadros não se perde
  let swipe = null;
  const known = new Set();

  // espera um instante: a bateria só vem com a primeira leitura, e a abertura precisa sair da frente
  function announce(key) {
    setTimeout(() => {
      if (!$('#splash').classList.contains('gone')) return announce(key);
      const at = native.pads.findIndex(p => p.key === key);
      if (at >= 0) padToast(native.pads[at], at + 1);
    }, 700);
  }

  function onPad(s) {
    native = s;
    s.buttons.forEach(b => latched.add(b));
    overlays.at(-1)?.pads?.();
    wake();
    if (s.buttons.length || s.touch || s.axes.some(Boolean)) busy();
    for (const p of s.pads) if (!known.has(p.key)) { known.add(p.key); device(p.kind); announce(p.key); }
    for (const key of [...known]) if (!s.pads.some(p => p.key === key)) known.delete(key);
    if (s.buttons.length || s.touch) device(s.kind);
    // touchpad: deslizar o dedo anda pelos itens
    if (!s.touch) { swipe = null; return; }
    const [x, y] = s.touch;
    if (!swipe) { swipe = { x, y }; return; }
    const dx = x - swipe.x, dy = y - swipe.y;
    if (swipe.done) return; // o gesto que fechou não anda pela tela de trás
    let cmd;
    if (Math.abs(dx) >= 230 && Math.abs(dx) > Math.abs(dy)) cmd = dx > 0 ? 'right' : 'left';
    else if (Math.abs(dy) >= 220) cmd = dy > 0 ? 'down' : 'up';
    if (!cmd) return;
    swipe = { x, y };
    if (!hostActive || !$('#splash').classList.contains('gone')) return;
    // na tela do botão PS, deslizar para baixo fecha
    if (cmd === 'down' && overlays.at(-1)?.root.querySelector('.cc')) { swipe.done = true; cmd = 'back'; }
    command(cmd);
  }

  function read(down) {
    if (!Bridge.demo) {
      for (const b of [...native.buttons, ...latched]) if (buttons[b]) down.set(buttons[b], native.kind);
      latched.clear();
      stick(down, native.axes, native.kind);
      return;
    }
    for (const pad of navigator.getGamepads()) {
      if (!pad || pad.mapping !== 'standard') continue; // volante e pedais ficam de fora
      const kind = /054c|dualsense|dualshock|wireless controller/i.test(pad.id) ? 'ps' : 'xbox';
      pad.buttons.forEach((b, i) => { if (b.pressed && buttons[i]) down.set(buttons[i], kind); });
      stick(down, pad.axes, kind);
    }
  }

  function stick(down, [x = 0, y = 0], kind) {
    if (Math.abs(x) > .55 && Math.abs(x) >= Math.abs(y)) down.set(x < 0 ? 'left' : 'right', kind);
    else if (Math.abs(y) > .55) down.set(y < 0 ? 'up' : 'down', kind);
  }

  let polling = false;
  function wake() {
    if (polling) return;
    polling = true;
    requestAnimationFrame(poll);
  }

  function poll(now) {
    polling = false;
    if (Bridge.demo) wake(); // no navegador é preciso perguntar sempre
    if (!hostActive || (Bridge.demo && !document.hasFocus())) { held.clear(); latched.clear(); armed = false; return; }
    const down = new Map();
    read(down);
    if (down.size) wake(); // continua só enquanto houver o que repetir ou soltar
    if (!armed) { armed = down.size === 0; return; }
    for (const cmd of held.keys()) if (!down.has(cmd)) held.delete(cmd);
    for (const [cmd, kind] of down) {
      const next = held.get(cmd);
      if (next === undefined) held.set(cmd, now + 380);
      else if (now >= next && directions.includes(cmd)) held.set(cmd, now + 110);
      else continue;
      device(kind);
      if ($('#splash').classList.contains('gone')) command(cmd);
    }
  }
  wake();

  // esquecido na tela: as animações que não param descansam até alguém mexer
  let rest;
  const busy = () => {
    document.body.classList.remove('still');
    clearTimeout(rest);
    rest = setTimeout(() => document.body.classList.add('still'), 45000);
  };
  for (const type of ['keydown', 'mousemove', 'mousedown', 'wheel']) addEventListener(type, busy, { passive: true });
  busy();

  addEventListener('blur', () => Sound.active(false));
  addEventListener('focus', () => Sound.active(true));
  window.pads = () => native.pads || [];
  // em segundo plano as animações param, para não gastar placa de vídeo com o jogo aberto
  Bridge.on('active', d => { hostActive = d.on; if (!d.on) { native = idle(); swipe = null; } document.body.classList.toggle('idle', !d.on); Sound.active(d.on); if (d.on) { busy(); wake(); } });
  Bridge.on('pad', onPad);
  start();
})();
