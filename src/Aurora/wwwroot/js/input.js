// Teclado e controle. Nada é lido quando o launcher não está em foco.
(() => {
  const device = d => {
    document.body.classList.toggle('pad', d !== 'key');
    if (state.device !== d) { state.device = d; renderHints(); }
  };

  const keys = { ArrowUp: 'up', ArrowDown: 'down', ArrowLeft: 'left', ArrowRight: 'right', Enter: 'ok', Escape: 'back', Backspace: 'back', KeyF: 'search', KeyO: 'options', KeyQ: 'prevTab', KeyE: 'nextTab', Home: 'control', ContextMenu: 'options' };

  addEventListener('keydown', e => {
    if (e.altKey || e.ctrlKey || e.metaKey) return; // Alt+Tab, Alt+F4 etc. são do Windows
    device('key');
    const ov = overlays.at(-1);
    if (ov?.type) { // teclado virtual aberto: aceita o teclado de verdade também
      if (e.key.length === 1) { ov.type(e.key); return e.preventDefault(); }
      if (e.code === 'Backspace') { ov.erase(); return e.preventDefault(); }
      if (e.code === 'Enter') { ov.finish(); return e.preventDefault(); }
    }
    const typing = document.activeElement?.tagName === 'INPUT';
    if (typing) {
      if (e.code === 'Escape' || e.code === 'Enter' || e.code === 'ArrowUp' || e.code === 'ArrowDown') {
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

  const buttons = { 0: 'ok', 1: 'back', 2: 'search', 3: 'options', 4: 'prevTab', 5: 'nextTab', 9: 'options', 12: 'up', 13: 'down', 14: 'left', 15: 'right', 16: 'control', 8: 'control' };
  const directions = ['up', 'down', 'left', 'right'];
  const held = new Map(); // comando -> próximo instante de repetição
  let armed = false;      // só aceita depois que todos os botões foram soltos
  let hostActive = true;  // o app avisa quando a janela perde o foco

  function poll(now) {
    requestAnimationFrame(poll);
    if (!hostActive || !document.hasFocus()) { held.clear(); armed = false; return; }
    const down = new Map();
    for (const pad of navigator.getGamepads()) {
      if (!pad) continue;
      const kind = /054c|dualsense|dualshock|wireless controller/i.test(pad.id) ? 'ps' : 'xbox';
      pad.buttons.forEach((b, i) => { if (b.pressed && buttons[i]) down.set(buttons[i], kind); });
      const [x = 0, y = 0] = pad.axes;
      if (Math.abs(x) > .55 && Math.abs(x) >= Math.abs(y)) down.set(x < 0 ? 'left' : 'right', kind);
      else if (Math.abs(y) > .55) down.set(y < 0 ? 'up' : 'down', kind);
    }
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
  requestAnimationFrame(poll);

  addEventListener('blur', () => Sound.active(false));
  addEventListener('focus', () => Sound.active(true));
  Bridge.on('active', d => { hostActive = d.on; Sound.active(d.on); });
  start();
})();
