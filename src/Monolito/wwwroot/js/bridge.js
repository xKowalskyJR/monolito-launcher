// Conversa com o app (WebView2). Sem o app, usa dados de demonstração.
const Bridge = (() => {
  const host = window.chrome && window.chrome.webview;
  const pending = new Map();
  const listeners = {};
  let seq = 0;

  const emit = (name, data) => (listeners[name] || []).forEach(fn => fn(data));

  if (host) {
    host.addEventListener('message', e => {
      const m = e.data;
      if (m.event) return emit(m.event, m.data);
      const p = pending.get(m.id);
      if (!p) return;
      pending.delete(m.id);
      m.ok ? p.resolve(m.result) : p.reject(new Error(m.error));
    });
  }

  const names = ['Corrida Neon', 'Ilha Perdida', 'Estrada Infinita', 'Guardião', 'Órbita', 'Vale Sombrio'];
  const demo = {
    settings: { name: 'Jogador', sounds: true, music: true, volume: 60, bootAnimation: true, minimizeOnPlay: true, returnOnExit: true, autostart: false, onlineArt: true, checkUpdates: true, closeOnPlay: false, gridDbKey: '', photo: null, color: '#1b56d6', motto: '' },
    games: names.map((title, i) => ({ id: 'demo' + i, title, type: 'game', source: 'manual', playMinutes: i * 47, lastPlayed: 1000 - i }))
  };

  function fake(type, data) {
    if (type === 'init') return { ...demo, version: 'demo' };
    if (type === 'saveGame') {
      const i = demo.games.findIndex(g => g.id === data.id);
      if (i < 0) demo.games.push({ ...data, id: 'demo' + Date.now(), source: 'manual' }); else demo.games[i] = data;
      return { games: demo.games };
    }
    if (type === 'deleteGame') { demo.games = demo.games.filter(g => g.id !== data.id); return { games: demo.games }; }
    if (type === 'rescan') return { games: demo.games, added: 0 };
    if (type === 'searchArt') return { items: [], best: -1 };
    return {};
  }

  return {
    demo: !host,
    emit,
    on(name, fn) { (listeners[name] ||= []).push(fn); },
    call(type, data = {}) {
      if (!host) return Promise.resolve(JSON.parse(JSON.stringify(fake(type, data))));
      return new Promise((resolve, reject) => {
        const id = ++seq;
        pending.set(id, { resolve, reject });
        host.postMessage({ id, type, data });
      });
    }
  };
})();
