const $ = s => document.querySelector(s);
const el = (tag, cls, text) => { const e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; };

const ICON = {
  search: '<circle cx="10" cy="10" r="6.5"/><path d="M15 15l6 6"/>',
  settings: '<circle cx="12" cy="12" r="3.2"/><path d="M12 2.5v3M12 18.5v3M2.5 12h3M18.5 12h3M5.3 5.3l2.1 2.1M16.6 16.6l2.1 2.1M18.7 5.3l-2.1 2.1M7.4 16.6l-2.1 2.1"/><circle cx="12" cy="12" r="6.8"/>',
  library: '<path d="M4 4h4v4H4zM10 4h4v4h-4zM16 4h4v4h-4zM4 10h4v4H4zM10 10h4v4h-4zM16 10h4v4h-4zM4 16h4v4H4zM10 16h4v4h-4zM16 16h4v4h-4z" fill="currentColor"/>',
  clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l4 2"/>',
  power: '<path d="M12 3v9M7 6a8 8 0 1010 0"/>',
  moon: '<path d="M19 15A8 8 0 019 5a8 8 0 1010 10z"/>',
  restart: '<path d="M19 12a7 7 0 11-2.5-5.4M19 4v4h-4"/>',
  desktop: '<path d="M3 5h18v11H3zM9 20h6M12 16v4"/>',
  close: '<path d="M6 6l12 12M18 6L6 18"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  play: '<rect x="3" y="5" width="18" height="14" rx="3"/><path d="M10 9l5 3-5 3z" fill="currentColor"/>',
  music: '<path d="M9 18V6l11-2v12"/><circle cx="6" cy="18" r="3"/><circle cx="17" cy="16" r="3"/>',
  launcher: '<rect x="3" y="4" width="18" height="16" rx="3"/><path d="M3 9h18M10 17l5-5M11 12h4v4"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M4 21a8 8 0 0116 0"/>'
};
const icon = n => `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${ICON[n]}</svg>`;

const state = { games: [], settings: {}, version: '', index: 1, zone: 'row', topIndex: 0, actIndex: 0, device: 'key', running: null, tab: 'all', sort: 0 };
const overlays = [];

/* ---------- Utilidades ---------- */
const hue = s => [...s].reduce((h, c) => (h * 31 + c.charCodeAt(0)) % 360, 7);
const gradient = g => `linear-gradient(145deg,hsl(${hue(g.title)} 55% 42%),hsl(${(hue(g.title) + 60) % 360} 60% 14%))`;
const scene = g => {
  const h = hue(g.title);
  return `radial-gradient(ellipse at 72% 32%,hsl(${h} 70% 55% / .85),transparent 45%),radial-gradient(ellipse at 40% 85%,hsl(${(h + 80) % 360} 60% 30% / .8),transparent 55%),linear-gradient(160deg,hsl(${(h + 200) % 360} 45% 22%),#070a12)`;
};
const playtime = m => !m ? '' : m < 60 ? `${m}m` : `${Math.floor(m / 60)}h ${m % 60}m`;
// "hoje", "ontem", "há 3 dias"... a partir de segundos desde 1970
function since(seconds) {
  const day = ms => new Date(ms).setHours(0, 0, 0, 0);
  const days = Math.round((day(Date.now()) - day(seconds * 1000)) / 86400000);
  if (days < 1) return 'hoje';
  if (days === 1) return 'ontem';
  if (days < 30) return `há ${days} dias`;
  return 'em ' + new Date(seconds * 1000).toLocaleDateString('pt-BR');
}
const sourceName = g => ({ steam: 'Steam', epic: 'Epic Games', manual: 'Adicionado por você' })[g.source] || '';
const current = () => homeItems()[state.index];
const canFolder = g => !!(g.installDir || (g.path && !/^https?:/i.test(g.path)));
const gigas = bytes => bytes >= 1e9 ? `${(bytes / 1073741824).toLocaleString('pt-BR', { maximumFractionDigits: 1 })} GB` : `${Math.max(1, Math.round(bytes / 1048576))} MB`;
// chama o app mostrando o motivo quando não dá certo
const ask = (type, data) => Bridge.call(type, data).catch(e => { toast(e.message); return null; });

function picture(game, box) {
  box.style.background = gradient(game);
  const label = el('div', 'label', game.title);
  if (!game.cover) return box.append(label);
  const img = el('img');
  img.decoding = 'async';
  img.onerror = () => { img.remove(); box.append(label); };
  img.src = game.cover;
  box.append(img);
}

function toast(text) {
  const t = $('#toast');
  t.textContent = text;
  t.classList.add('on');
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => t.classList.remove('on'), 2600);
}

/* ---------- Início ---------- */
function tabGames() {
  return state.games
    .filter(g => !g.hidden)
    .sort((a, b) => (b.lastPlayed || 0) - (a.lastPlayed || 0) || a.title.localeCompare(b.title));
}
function homeItems() {
  return [...tabGames().slice(0, 14), { special: 'library', title: 'Biblioteca de jogos' }];
}
const firstIndex = () => 0;

function buildRow() {
  const row = $('#row');
  row.textContent = '';
  homeItems().forEach((item, i) => {
    const tile = el('div', 'tile' + (item.special ? ' special lib' : ''));
    if (item.special) tile.innerHTML = icon(item.special);
    else picture(item, tile);
    tile.title = item.title;
    tile.onclick = () => {
      if (state.index === i) return activate(item);
      state.index = i; state.zone = 'row'; Sound.play('move'); render();
    };
    row.append(tile);
  });
  state.index = Math.min(state.index, row.children.length - 1);
}

// Posições da referência: focada em x=142 (148px), demais com 88px a cada 95px.
function layoutRow() {
  [...$('#row').children].forEach((tile, i) => {
    const d = i - state.index;
    const small = 88 / 148;
    const x = d === 0 ? 142 : d < 0 ? 43 + (d + 1) * 95 : 299 + (d - 1) * 95;
    tile.style.transform = d === 0 ? `translate(${x}px,0)` : `translate(${x}px,5px) scale(${small})`;
    tile.style.opacity = d < -2 ? 0 : 1;
    tile.classList.toggle('cur', d === 0);
    tile.classList.toggle('dim', d === 0 && state.zone !== 'row');
  });
}

let bgKey = '', bgTop = 0;
function setBackground(item) {
  const key = item.hero || item.title;
  if (key === bgKey) return;
  bgKey = key;
  const apply = image => {
    if (key !== bgKey) return;
    const layers = document.querySelectorAll('#bg .layer');
    bgTop ^= 1;
    layers[bgTop].style.backgroundImage = image;
    layers[bgTop].classList.add('on');
    layers[bgTop ^ 1].classList.remove('on');
  };
  const fallback = () => apply(scene(item));
  if (!item.hero) return fallback();
  const img = new Image();
  img.onload = () => apply(`url("${item.hero}")`);
  img.onerror = fallback;
  img.src = item.hero;
}

let shownKey = '';
// a luz do controle acompanha o jogo selecionado, só depois de parar nele: trocando rápido não manda nada
let lightTimer, lightId;
function padLight(id) {
  if (id === lightId) return;
  lightId = id;
  clearTimeout(lightTimer);
  lightTimer = setTimeout(() => Bridge.call('padLight', { id }).catch(() => {}), 900);
}
function renderHero() {
  const item = current();
  padLight(item.id || '');
  const key = JSON.stringify([item.id || item.special, item.title, item.logo, item.playMinutes, item.lastPlayed, state.running === item.id, !!item.launcherPath]);
  setBackground(item);
  if (key === shownKey) return;
  shownKey = key;

  $('#rowtitle span').textContent = item.title;
  const playing = !item.special && state.running === item.id;
  $('#rowtitle em').textContent = item.special ? '' : playing ? 'JOGANDO AGORA' : 'PC';
  $('#rowtitle em').classList.toggle('live', playing);

  const img = $('#herologo img'), h1 = $('#herologo h1');
  h1.textContent = item.title;
  img.style.display = 'none';
  h1.style.display = '';
  if (item.logo) {
    img.onload = () => { img.style.display = ''; h1.style.display = 'none'; };
    img.src = item.logo;
  } else img.removeAttribute('src');

  $('#herosub').textContent = item.special ? `${tabGames().length} jogos · cadastre novos aqui`
    : item.logo ? '' : sourceName(item);
  $('#play').textContent = item.special ? 'Abrir' : playing ? 'Continuar' : 'Jogar';
  if (!item.special && item.launcherPath) {
    const mark = el('i', 'haslauncher');
    mark.title = 'Tem launcher próprio';
    mark.innerHTML = icon('launcher');
    $('#play').append(mark);
  }
  $('#more').style.display = item.special ? 'none' : '';
  if (item.special) state.actIndex = 0;
  const time = $('#time');
  time.textContent = '';
  if (!item.special && item.playMinutes) {
    const total = el('b'), hours = Math.floor(item.playMinutes / 60), minutes = item.playMinutes % 60;
    const part = (value, unit) => total.append(String(value), el('u', '', unit));
    if (hours) part(hours.toLocaleString('pt-BR'), 'h');
    if (minutes || !hours) part(minutes, 'min');
    time.append(el('small', '', 'Tempo jogado'), total);
    if (item.lastPlayed) time.append(el('span', '', 'Jogado ' + since(item.lastPlayed)));
  }

  for (const node of [$('#rowtitle'), $('#hero')]) { node.classList.remove('in'); void node.offsetWidth; node.classList.add('in'); }
}

const topButtons = () => [...document.querySelectorAll('#free:not([hidden]), .ticon')];

/* ---------- Jogos grátis ---------- */
let freeGames = [];
const freeUntil = g => 'até ' + new Date(g.until).toLocaleDateString('pt-BR', { day: 'numeric', month: 'long' });
function showFree(games) {
  freeGames = games;
  const card = $('#free'), first = games[0];
  card.hidden = !first;
  if (first) {
    const img = card.querySelector('img');
    img.hidden = !first.image;
    img.onerror = () => img.hidden = true;
    if (first.image) img.src = first.image;
    card.querySelector('b').textContent = games.length > 1 ? `${first.title} +${games.length - 1}` : first.title;
  }
  state.topIndex = Math.min(state.topIndex, topButtons().length - 1);
  render();
}
async function loadFree() {
  const r = await Bridge.call('freeGames').catch(() => null); // sem internet: fica como está
  if (r) showFree(r.games);
}
function openFree() {
  const ov = openOverlay({ hints: [['ok', 'Resgatar'], ['back', 'Voltar']] });
  ov.root.append(el('h2', '', 'De graça na Epic'));
  const panel = el('div', 'scroll panel freelist');
  ov.root.append(panel);
  let first;
  for (const g of freeGames) {
    const row = item(ov, panel, g.title, [g.price && 'de ' + g.price, freeUntil(g)].filter(Boolean).join(' · '), () => {
      ask('openStore', { url: g.url });
      toast('Abrindo a loja para resgatar');
    });
    const img = el('img');
    img.src = g.image;
    img.onerror = () => img.remove();
    row.prepend(img);
    first ||= row;
  }
  panel.append(el('p', 'hint', 'O resgate é feito na página da loja, com a sua conta.'));
  setFocus(ov, first, true);
}

function render() {
  layoutRow();
  renderHero();
  topButtons().forEach((b, i) => b.classList.toggle('focus', state.zone === 'top' && i === state.topIndex));
  $('#play').classList.toggle('focus', state.zone === 'actions' && state.actIndex === 0);
  $('#more').classList.toggle('focus', state.zone === 'actions' && state.actIndex === 1);
  renderHints();
}

// Recarrega a lista mantendo o item selecionado.
function refresh(games) {
  const item = current();
  if (games) state.games = games;
  buildRow();
  const i = homeItems().findIndex(x => item && (x.id ? x.id === item.id : x.special === item.special));
  state.index = i >= 0 ? i : Math.min(state.index, homeItems().length - 1);
  shownKey = bgKey = '';
  render();
  overlays.forEach(o => o.refresh?.());
}

/* ---------- Ações ---------- */
function activate(item) {
  if (item.special === 'library') { Sound.play('open'); return openLibrary(); }
  launch(item);
}

async function launch(game, launcher = false) {
  if (launch.busy) return;
  if (state.running === game.id) return ask('resume');
  launch.busy = true;
  Sound.play('launch');
  const ov = openOverlay({ cls: 'launching', hints: [['back', 'Voltar ao launcher']] });
  if (game.hero) {
    const art = el('img', 'art');
    art.onerror = () => art.remove();
    art.src = game.hero;
    ov.root.append(art);
  }
  const pic = el('div', 'pic');
  picture(game, pic);
  // o círculo fecha até ficar tudo preto, como se o jogo estivesse tomando a tela
  ov.root.append(pic, el('p', '', launcher ? `Abrindo o launcher de ${game.title}…` : `Abrindo ${game.title}…`), el('div', 'iris'));
  try {
    const r = await Bridge.call('launch', { id: game.id, launcher });
    if (r.games) refresh(r.games);
    // se o jogo nunca aparecer (link de site, por exemplo), a tela volta sozinha
    setTimeout(() => closeOverlay(ov), /^https?:/i.test((launcher ? game.launcherPath : game.path) || '') ? 5000 : 30000);
  } catch (e) {
    closeOverlay(ov);
    toast(e.message);
  } finally {
    setTimeout(() => { launch.busy = false; }, 1500);
  }
}
const closeLaunching = () => overlays.filter(o => o.root.classList.contains('launching')).forEach(closeOverlay);

/* ---------- Telas sobrepostas ---------- */
function openOverlay({ cls = 'dark', hints, onBack } = {}) {
  const root = el('div', 'ov ' + cls);
  const ov = { root, hints, onBack, focused: null };
  overlays.at(-1)?.root.classList.toggle('under', cls.includes('dark'));
  overlays.push(ov);
  $('#overlays').append(root);
  document.body.classList.toggle('covered', overlays.some(o => /dark|launching/.test(o.root.className)));
  renderHints();
  return ov;
}

function closeOverlay(ov = overlays.at(-1)) {
  const i = overlays.indexOf(ov);
  if (i < 0) return;
  overlays.splice(i, 1);
  ov.root.classList.add('leaving'); // some com animação e depois sai da página
  setTimeout(() => ov.root.remove(), 200);
  overlays.at(-1)?.root.classList.remove('under');
  document.body.classList.toggle('covered', overlays.some(o => /dark|launching/.test(o.root.className)));
  renderHints();
}
const closeAll = () => { while (overlays.length) closeOverlay(); };

const focusables = ov => [...ov.root.querySelectorAll('[data-f]')];
// atraso em cascata na entrada de cada item
const stagger = node => node.style.setProperty('--i', Math.min(node.parentElement.childElementCount, 12));

function setFocus(ov, node, silent) {
  if (!node) return;
  ov.focused?.classList.remove('focus');
  if (document.activeElement !== node) document.activeElement?.blur();
  ov.focused = node;
  node.classList.add('focus');
  node.scrollIntoView({ block: 'nearest' });
  if (!silent) Sound.play('move');
}

function focusable(ov, node, action) {
  node.dataset.f = '';
  node.onclick = () => { setFocus(ov, node, true); action?.(); };
  node.onmousemove = () => { if (ov.focused !== node) setFocus(ov, node, true); };
  return node;
}

// Navegação espacial: escolhe o elemento mais próximo na direção pedida.
function moveFocus(ov, dir) {
  const list = focusables(ov);
  if (!list.includes(ov.focused)) return setFocus(ov, list[0]);
  const a = ov.focused.getBoundingClientRect();
  const horizontal = dir === 'left' || dir === 'right';
  const sign = dir === 'left' || dir === 'up' ? -1 : 1;
  let best, score = Infinity;
  // dentro de uma lista que rola, procura primeiro nela; só depois no resto da tela
  const scroll = ov.focused.closest('.scroll, .group');
  const inside = scroll && !horizontal && list.some(n => {
    const r = n.getBoundingClientRect();
    return n !== ov.focused && scroll.contains(n) && (r.y + r.height / 2 - (a.y + a.height / 2)) * sign >= 4;
  });
  for (const node of inside ? list.filter(n => scroll.contains(n)) : list) {
    if (node === ov.focused) continue;
    const b = node.getBoundingClientRect();
    const dx = b.x + b.width / 2 - (a.x + a.width / 2), dy = b.y + b.height / 2 - (a.y + a.height / 2);
    const main = (horizontal ? dx : dy) * sign;
    if (main < 4) continue;
    if (horizontal && Math.abs(dy) > a.height * .7) continue;
    const cross = Math.abs(horizontal ? dy : dx);
    const s = main + cross * (horizontal ? 2 : .35);
    // para cima/baixo, a linha mais próxima ganha
    const total = horizontal ? s : Math.round(main / 20) * 10000 + cross;
    if (total < score) { score = total; best = node; }
  }
  if (best) return setFocus(ov, best);
  if (horizontal && ov.root.querySelector('.editor')) {
    const other = list.find(n => !!n.closest('.group') === (dir === 'right') && !ov.focused.closest(dir === 'right' ? '.group' : '.form'));
    if (other) return setFocus(ov, other);
  }  // nada mais acima: mostra o topo da tela, que não tem nada para selecionar
  if (dir === 'up') ov.focused.closest('.scroll')?.scrollTo({ top: 0 });
}

function item(ov, parent, label, value, action, cls = '') {
  const b = el('button', 'item ' + cls);
  const right = el('span', '', value || '');
  b.append(el('span', '', label), right);
  b.value_ = right;
  parent.append(focusable(ov, b, () => { Sound.play('select'); action(); }));
  stagger(b);
  return b;
}

function confirmBox(text, yes, action) {
  const ov = openOverlay({ cls: 'shadow' });
  const box = el('div', 'dialog');
  box.append(el('p', '', text));
  ov.root.append(box);
  const no = item(ov, box, 'Cancelar', '', () => closeOverlay(ov));
  item(ov, box, yes, '', () => { closeOverlay(ov); action(); }, 'danger');
  setFocus(ov, no, true);
}

/* ---------- Biblioteca ---------- */
function card(ov, game, action) {
  const c = el('button', 'card' + (game.hidden ? ' ghost' : ''));
  const pic = el('div', 'pic');
  if (game.add) pic.innerHTML = `<div class="label">${icon('plus')}</div>`;
  else picture(game, pic);
  c.append(pic, el('small', '', (game.favorite ? '★ ' : '') + game.title));
  c.game = game;
  return focusable(ov, c, () => { Sound.play('select'); action(); });
}

const TABS = [
  ['all', 'Todos', g => !g.hidden],
  ['fav', 'Favoritos', g => !g.hidden && g.favorite],
  ['steam', 'Steam', g => !g.hidden && g.source === 'steam'],
  ['epic', 'Epic', g => !g.hidden && g.source === 'epic'],
  ['manual', 'Meus', g => !g.hidden && g.source === 'manual'],
  ['hidden', 'Ocultos', g => g.hidden]
];
const byTitle = (a, b) => a.title.localeCompare(b.title);
const SORTS = [
  ['A–Z', (a, b) => !!b.favorite - !!a.favorite || byTitle(a, b)],
  ['Recentes', (a, b) => (b.lastPlayed || 0) - (a.lastPlayed || 0) || byTitle(a, b)],
  ['Mais jogados', (a, b) => (b.playMinutes || 0) - (a.playMinutes || 0) || byTitle(a, b)]
];

function openLibrary() {
  const ov = openOverlay({ hints: [['ok', 'Abrir'], ['options', 'Opções'], ['search', 'Ordenar'], ['page', 'Abas'], ['back', 'Voltar']] });
  ov.root.append(el('h2', '', 'Biblioteca de jogos'));
  const bar = el('div', 'tabs'), grid = el('div', 'scroll grid tabbed');
  ov.root.append(bar, grid);
  const available = () => TABS.filter(([id, , test]) => id === 'all' || state.games.some(test));
  const chip = (label, on, action) => {
    const b = el('button', 'chip' + (on ? ' on' : ''), label);
    bar.append(focusable(ov, b, () => { Sound.play('select'); action(); }));
    return b;
  };
  const show = (focusChip) => {
    const keep = ov.focused?.game?.id;
    const tabs = available();
    if (!tabs.some(t => t[0] === state.tab)) state.tab = 'all';
    bar.textContent = grid.textContent = '';
    const chips = {};
    for (const [id, label, test] of tabs)
      chips[id] = chip(`${label}  ${state.games.filter(test).length}`, id === state.tab, () => { state.tab = id; show(id); });
    chips.sort = chip('Ordem: ' + SORTS[state.sort][0], false, () => ov.sort('sort'));
    chips.sort.classList.add('sort');
    if (state.tab === 'all') {
      const add = card(ov, { add: true, title: 'Cadastrar jogo' }, () => openEditor(null));
      add.querySelector('svg').style.width = '60px';
      grid.append(add);
    }
    state.games.filter(TABS.find(t => t[0] === state.tab)[2]).sort(SORTS[state.sort][1])
      .forEach(g => grid.append(card(ov, g, () => g.hidden ? openOptions(g) : launch(g))));
    const cards = [...grid.children];
    cards.forEach((n, i) => n.style.setProperty('--i', Math.min(i, 14)));
    setFocus(ov, chips[focusChip] || cards.find(n => n.game.id && n.game.id === keep) || cards.find(n => n.game.id) || cards[0], true);
  };
  ov.tab = dir => {
    const ids = available().map(t => t[0]);
    state.tab = ids[(ids.indexOf(state.tab) + dir + ids.length) % ids.length];
    grid.scrollTop = 0;
    ov.focused = null;
    Sound.play('tab');
    show();
  };
  ov.sort = focusChip => { state.sort = (state.sort + 1) % SORTS.length; Sound.play('tab'); show(focusChip); };
  ov.refresh = () => show();
  show();
}

/* ---------- Opções do jogo ---------- */
function openOptions(game) {
  const ov = openOverlay({ cls: 'shadow', hints: [['ok', 'Escolher'], ['back', 'Voltar']] });
  const side = el('div', 'side');
  side.append(el('h3', '', game.title));
  ov.root.append(side);
  const done = () => closeOverlay(ov);
  const save = async patch => { const r = await Bridge.call('saveGame', { ...game, ...patch }); done(); refresh(r.games); };

  const playing = state.running === game.id;
  const first = item(ov, side, playing ? 'Continuar jogando' : 'Jogar', '', () => { done(); launch(game); });
  if (playing) item(ov, side, 'Fechar o jogo', '', () => confirmBox(`Fechar "${game.title}"? O que não foi salvo no jogo pode se perder.`, 'Fechar o jogo', () => { done(); ask('closeGame'); }), 'danger');
  if (game.launcherPath) item(ov, side, 'Abrir launcher', '', () => { done(); launch(game, true); });
  item(ov, side, 'Informações do jogo', '', () => { done(); openInfo(game); });
  if (canFolder(game)) item(ov, side, 'Abrir pasta do jogo', '', () => { done(); ask('openFolder', { id: game.id }); });
  item(ov, side, game.favorite ? 'Tirar dos favoritos' : 'Favoritar', '', () => save({ favorite: !game.favorite }));
  item(ov, side, 'Editar informações e capas', '', () => { done(); openEditor(game); });
  item(ov, side, 'Buscar capas na internet', '', () => { done(); openArtPicker(game); });
  item(ov, side, game.hidden ? 'Mostrar novamente' : 'Ocultar', '', () => save({ hidden: !game.hidden }));
  if (game.source === 'manual') item(ov, side, 'Remover', '', () => confirmBox(`Remover "${game.title}" do launcher? O jogo continua instalado.`, 'Remover', async () => {
    const r = await Bridge.call('deleteGame', { id: game.id }); done(); refresh(r.games); toast('Removido');
  }), 'danger');
  setFocus(ov, first, true);
}

/* ---------- Informações do jogo ---------- */
function openInfo(game) {
  const ov = openOverlay({ cls: 'dark store ready info', hints: [['ok', 'Escolher'], ['back', 'Voltar']] });
  const bg = el('div', 'bg');
  if (game.hero) { const img = el('img'); img.onerror = () => img.remove(); img.src = game.hero; bg.append(img); }
  else bg.style.background = scene(game);
  const box = el('div', 'info'), icon_ = el('div', 'icon'), text = el('div');
  picture(game, icon_);
  const name = el('h3', '', game.title);
  if (game.logo) {
    const logo = el('img', 'logo');
    name.hidden = true;
    logo.onerror = () => { logo.remove(); name.hidden = false; };
    logo.src = game.logo;
    text.append(logo);
  }
  text.append(name);

  const stats = el('div', 'stats');
  const stat = (label, value) => {
    const s = el('div', 'stat'), b = el('b', '', value);
    s.append(el('em', '', label), b);
    stats.append(s);
    return b;
  };
  stat('Tempo jogado', playtime(game.playMinutes) || '—');
  stat('Última vez', game.lastPlayed ? since(game.lastPlayed) : 'nunca');
  stat('Plataforma', sourceName(game));
  const size = stat('No disco', 'calculando…');
  const where = el('p', 'where');
  const buttons = el('div', 'buttons');
  const button = (label, action) => {
    const b = el('button', 'cta', label);
    buttons.append(focusable(ov, b, () => { Sound.play('select'); action(); }));
    return b;
  };
  const first = button(state.running === game.id ? 'Continuar' : 'Jogar', () => { closeOverlay(ov); launch(game); });
  if (game.launcherPath) button('Abrir launcher', () => { closeOverlay(ov); launch(game, true); });
  if (canFolder(game)) button('Abrir pasta', () => ask('openFolder', { id: game.id }));
  text.append(stats, where, buttons);
  box.append(icon_, text);
  ov.root.append(bg, box);
  setFocus(ov, first, true);
  Bridge.call('gameInfo', { id: game.id }).then(r => {
    size.textContent = r.size ? gigas(r.size) : '—';
    where.textContent = r.folder || '';
  }).catch(() => size.textContent = '—');
}

/* ---------- Cadastro / edição ---------- */
function textField(ov, parent, label, value, onChange, multiline = false) {
  parent.append(el('div', 'lbl', label));
  const input = el(multiline ? 'textarea' : 'input', 'field');
  input.value = value || '';
  input.spellcheck = false;
  input.oninput = () => onChange(input.value);
  focusable(ov, input, () => {
    if (state.device !== 'key') openKeyboard(label, input.value, v => { input.value = v; onChange(v); }, null, multiline);
    else input.focus();
  });
  input.onmousemove = null;
  parent.append(input);
  return input;
}

// lista suspensa: abre as opções do lado e devolve a escolhida
function choose(title, options, current, pick) {
  const ov = openOverlay({ cls: 'shadow', hints: [['ok', 'Escolher'], ['back', 'Voltar']] });
  const side = el('div', 'side');
  side.append(el('h3', '', title));
  ov.root.append(side);
  let selected;
  for (const [value, label] of options) {
    const on = value === current;
    const row = item(ov, side, label, on ? '✓' : '', () => { closeOverlay(ov); pick(value); });
    if (on || !selected) selected = row;
  }
  setFocus(ov, selected, true);
}

const PRIORITIES = [['', 'Normal'], ['above', 'Acima do normal'], ['high', 'Alta']];
const BEHAVIORS = [['', 'Como nas Configurações'], ['keep', 'Manter aberto'], ['minimize', 'Minimizar'], ['tray', 'Ocultar na bandeja'], ['close', 'Fechar o Monólito']];
const ADVANCED = ['env', 'runAsAdmin', 'priority', 'onLaunch', 'watchProcess', 'preCommand', 'postCommand'];

// uma linha que abre e fecha um grupo de campos
function fold(ov, parent, label, open, fill) {
  const row = item(ov, parent, label, '', () => { open = !open; draw(); }, 'fold');
  const box = el('div', 'box');
  parent.append(box);
  const draw = () => {
    row.value_.textContent = open ? '▾' : '▸';
    box.textContent = '';
    box.hidden = !open;
    if (open) fill(box);
  };
  draw();
}

// linha de lista suspensa ligada a um campo do jogo
function dropdown(ov, parent, label, g, key, options) {
  const name = () => (options.find(o => o[0] === (g[key] || '')) || options[0])[1];
  const row = item(ov, parent, label, name(), () => choose(label, options, g[key] || '', v => { g[key] = v || null; row.value_.textContent = name(); }));
  return row;
}

function advancedFields(ov, box, g, imported) {
  if (!imported) {
    const env = textField(ov, box, 'Variáveis de ambiente, uma por linha (NOME=valor)', g.env, v => g.env = v, true);
    env.placeholder = 'DXVK_STATE_CACHE_PATH=D:\\cache';
    const admin = item(ov, box, 'Executar como administrador', g.runAsAdmin ? 'Sim' : 'Não', () => {
      g.runAsAdmin = !g.runAsAdmin;
      admin.value_.textContent = g.runAsAdmin ? 'Sim' : 'Não';
    });
    box.append(el('p', 'hint', 'Como administrador o Windows pede confirmação a cada abertura, e o Monólito não consegue voltar ao jogo nem fechá-lo.'));
  }
  dropdown(ov, box, 'Prioridade do processo', g, 'priority', PRIORITIES);
  dropdown(ov, box, 'Ao abrir o jogo, o Monólito', g, 'onLaunch', BEHAVIORS);
  textField(ov, box, 'Processo do jogo, se o arquivo acima abre outro (ex.: jogo.exe)', g.watchProcess, v => g.watchProcess = v);
  fold(ov, box, 'Ações antes e depois do jogo', !!(g.preCommand || g.postCommand), inner => {
    textField(ov, inner, 'Antes de abrir (espera terminar, até 60 s)', g.preCommand, v => g.preCommand = v);
    textField(ov, inner, 'Depois de fechar', g.postCommand, v => g.postCommand = v);
    inner.append(el('p', 'hint', 'O comando de depois só roda se o Monólito continuar aberto.'));
  });
}

function openEditor(original) {
  const g = original ? { ...original } : { title: '', type: 'game', source: 'manual', path: '', args: '' };
  const imported = g.source === 'steam' || g.source === 'epic';
  const ov = openOverlay({ hints: [['ok', 'Escolher'], ['options', 'Salvar'], ['back', 'Cancelar']] });
  ov.root.append(el('h2', '', original ? 'Editar jogo' : 'Cadastrar jogo'));
  const body = el('div', 'editor'), form = el('div', 'scroll form'), side = el('aside');
  body.append(form, side);
  ov.root.append(body);
  const section = text => form.append(el('h4', '', text));

  // prévia: como o jogo vai aparecer na tela inicial
  const preview = el('div', 'preview'), buttons = el('div', 'group');
  const draw = () => {
    preview.textContent = '';
    if (g.hero) { const bg = el('img', 'bg'); bg.onerror = () => bg.remove(); bg.src = g.hero; preview.append(bg); }
    const tile = el('div', 'thumb');
    picture({ ...g, title: g.title || 'Novo jogo' }, tile);
    preview.append(tile);
    const name = el('strong', '', g.title || 'Novo jogo');
    if (g.logo) {
      const logo = el('img', 'logo');
      name.hidden = true;
      logo.onerror = () => { logo.remove(); name.hidden = false; };
      logo.src = g.logo;
      preview.append(logo);
    }
    preview.append(name);
  };
  side.append(preview, buttons);

  let covers;
  // campo de arquivo com o botão "Procurar" do lado
  const fileField = (parent, label, key, picked, kind = 'exe') => {
    const input = textField(ov, parent, label, g[key], v => g[key] = v);
    const row = el('div', 'filerow');
    parent.insertBefore(row, input);
    row.append(input);
    // caminho comprido: mostra o fim, onde está o nome do arquivo
    const showEnd = () => requestAnimationFrame(() => input.scrollLeft = input.scrollWidth);
    input.addEventListener('blur', showEnd);
    showEnd();
    item(ov, row, 'Procurar…', '', async () => {
      const r = await Bridge.call('pickFile', { kind });
      if (!r.path) return;
      g[key] = input.value = r.path;
      showEnd();
      picked?.(r);
    }, 'small');
  };

  section('Jogo');
  const title = textField(ov, form, 'Nome', g.title, v => { g.title = v; draw(); covers.later(); });

  section('Como abrir');
  if (imported) form.append(el('p', 'hint', `Este jogo abre pela ${sourceName(g)}.`));
  else {
    fileField(form, 'Arquivo do jogo (.exe, .bat ou atalho)', 'path', r => {
      if (!g.title) g.title = title.value = r.name;
      draw();
      covers.search();
    });
    textField(ov, form, 'Linha de comando (opcional)', g.args, v => g.args = v);
    fileField(form, 'Pasta de início (opcional; vazio usa a pasta do arquivo)', 'workDir', null, 'folder');

    let hasLauncher = !!g.launcherPath;
    const toggle = item(ov, form, 'O jogo tem launcher próprio', hasLauncher ? 'Sim' : 'Não', () => {
      hasLauncher = !hasLauncher;
      toggle.value_.textContent = hasLauncher ? 'Sim' : 'Não';
      launcher();
    });
    const box = el('div', 'launcherbox');
    form.append(box);
    const launcher = () => {
      box.textContent = '';
      box.hidden = !hasLauncher;
      if (!hasLauncher) return;
      box.append(el('p', 'hint', 'O botão Jogar abre o arquivo de cima. O launcher fica em “Abrir launcher”, no menu do jogo.'));
      fileField(box, 'Arquivo do launcher', 'launcherPath');
      textField(ov, box, 'Linha de comando do launcher (opcional)', g.launcherArgs, v => g.launcherArgs = v);
    };
    launcher();
    ov.hasLauncher = () => hasLauncher;
  }

  // horas só dos jogos adicionados à mão: os da Steam e Epic vêm da loja
  const before = original?.playMinutes || 0;
  let hours = String(Math.floor(before / 60)), minutes = String(before % 60);
  if (original && !imported) {
    section('Tempo jogado');
    const digits = v => v.replace(/\D/g, '').slice(0, 5);
    const h = textField(ov, form, 'Horas', hours, v => h.value = hours = digits(v));
    const m = textField(ov, form, 'Minutos', minutes, v => m.value = minutes = digits(v));
  }
  const newTime = () => Number(hours || 0) * 60 + Math.min(59, Number(minutes || 0));

  fold(ov, form, 'Opções avançadas', false, box => advancedFields(ov, box, g, imported));

  section('Imagens');
  covers = coverPicker(ov, form, g, draw);
  form.append(covers.picks);

  let sure = false; // já confirmou a mudança de horas
  const save = async () => {
    g.title = g.title.trim();
    if (!g.title) return toast('Digite o nome');
    if (!imported && !g.path?.trim()) return toast('Escolha o arquivo do jogo');
    const bad = (g.env || '').split('\n').map(l => l.trim()).find(l => l && !l.startsWith('#') && l.indexOf('=') < 1);
    if (bad) return toast(`Variável sem “=”: ${bad}`);
    if (ov.hasLauncher && !ov.hasLauncher()) g.launcherPath = g.launcherArgs = null;
    else if (ov.hasLauncher && !g.launcherPath?.trim()) return toast('Escolha o arquivo do launcher');
    const time = original && !imported ? newTime() : before;
    if (time !== before && !sure) {
      const spell = t => playtime(t) || '0m';
      return confirmBox(`Deseja mesmo alterar o tempo jogado de ${spell(before)} para ${spell(time)}?`, 'Alterar', () => { sure = true; save(); });
    }
    let r = await Bridge.call('saveGame', g);
    if (time !== before) r = { ...r, ...await Bridge.call('setPlaytime', { id: r.id, minutes: time }) };
    sure = false;
    closeOverlay(ov);
    refresh(r.games);
    toast(original ? 'Salvo' : `${g.title} cadastrado`);
    if (!original && state.settings.onlineArt && !g.cover) {
      Bridge.call('fetchArt', { id: r.id }).then(a => a.found && refresh(a.games)).catch(() => {});
    }
  };
  item(ov, buttons, 'Salvar', '', save, 'primary');
  item(ov, buttons, 'Cancelar', '', () => closeOverlay(ov));
  ov.finish = save;
  draw();
  setFocus(ov, original ? title : focusables(ov)[2] || title, true);
}

// miniatura que falhou tenta mais uma vez; se falhar de novo, some o ícone de imagem quebrada
function thumbImage(src) {
  const img = el('img');
  let retried = false;
  img.onerror = () => {
    if (retried) return img.replaceWith(el('div', 'nothumb', 'Sem miniatura'));
    retried = true;
    setTimeout(() => img.src = src, 1500);
  };
  img.src = src;
  return img;
}

const sourceLabel = found => ({ psn: 'PlayStation', steam: 'Steam', griddb: 'SteamGridDB' })[found.source];
const SLOTS = [
  ['cover', 'Ícone', 'O quadrado na fileira de jogos'],
  ['hero', 'Fundo', 'A imagem da tela toda'],
  ['logo', 'Logo', 'O nome do jogo, em cima do botão Jogar']
];

// Capas dentro do cadastro: procura pelo nome e já preenche quando o nome bate.
function coverPicker(ov, panel, g, changed) {
  const note = el('p', 'hint');
  const slots = el('div', 'slots'), picks = el('div', 'picks');
  panel.append(note, slots);
  const mine = new Set(); // imagens que você escolheu à mão não são trocadas
  const shots = {}, actions = {};
  let asked = 0, timer, searched = g.title.trim();

  // um quadro para cada imagem, dizendo onde ela aparece
  for (const [key, label, where] of SLOTS) {
    const card = el('button', 'slot ' + key);
    shots[key] = el('div', 'shot');
    actions[key] = el('em');
    card.append(shots[key], el('strong', '', label), el('span', '', where), actions[key]);
    slots.append(focusable(ov, card, async () => {
      Sound.play('select');
      const r = await Bridge.call('pickFile', { kind: 'image' });
      if (!r.url) return;
      g[key] = r.url;
      mine.add(key);
      paint();
    }));
  }
  const paint = () => {
    changed?.();
    for (const [key] of SLOTS) {
      shots[key].textContent = '';
      if (g[key]) { const img = el('img'); img.src = g[key]; shots[key].append(img); }
      else shots[key].textContent = 'Sem imagem';
      actions[key].textContent = g[key] ? 'Trocar por um arquivo' : 'Escolher um arquivo';
    }
  };
  note.textContent = g.cover || g.hero || g.logo ? 'Estas são as imagens atuais.' : 'Digite o nome ou escolha o programa que eu procuro as imagens.';
  item(ov, panel, 'Procurar imagens na internet', '', () => {
    if (g.title.trim().length < 2) return toast('Digite o nome do jogo primeiro');
    search();
  });
  const apply = async (found, turn) => {
    note.textContent = `Baixando as capas de `+found.name+`…`;
    const art = await Bridge.call('previewArt', { source: found.source, choice: found.id });
    if (turn !== asked) return;
    for (const [key] of SLOTS) if (!mine.has(key)) g[key] = art[key] || null;
    note.textContent = art.found ? `Capas de ${found.name}. Se não for esse jogo, escolha outro abaixo.` : 'Esse não tem imagens. Escolha outro abaixo.';
    paint();
  };
  const search = async () => {
    clearTimeout(timer);
    const term = g.title.trim(), turn = ++asked;
    if (term.length < 2) return;
    searched = term;
    note.textContent = 'Procurando capas…';
    try {
      const r = await Bridge.call('searchArt', { term });
      if (turn !== asked) return;
      picks.textContent = '';
      r.items.forEach(found => {
        const b = el('button', 'pick');
        if (found.thumb) b.append(thumbImage(found.thumb));
        b.append(el('small', '', found.name), el('em', '', sourceLabel(found)));
        picks.append(focusable(ov, b, () => { Sound.play('select'); apply(found, ++asked).catch(e => note.textContent = e.message); }));
      });
      if (r.best >= 0) await apply(r.items[r.best], turn);
      else note.textContent = r.items.length ? 'Qual destes é o jogo?' : r.warning || 'Nada com esse nome. Ajuste o nome ou escolha arquivos.';
    } catch (e) {
      if (turn === asked) note.textContent = e.message;
    }
  };
  paint();
  return {
    picks,
    search,
    later() { clearTimeout(timer); if (g.title.trim() !== searched) timer = setTimeout(() => ov.root.isConnected && search(), 900); }
  };
}

/* ---------- Teclado virtual ---------- */
function openKeyboard(label, initial, done, onType, multiline = false) {
  let text = initial || '', upper = !text;
  const ov = openOverlay({ cls: 'shadow', hints: [['ok', 'Digitar'], ['search', 'Apagar'], ['options', 'Concluir'], ['back', 'Fechar']] });
  const box = el('div', 'osk');
  const out = el('div', 'out');
  box.append(el('div', 'lbl', label), out);
  ov.root.append(box);
  const letters = [];
  const show = () => {
    out.textContent = text + '▏';
    letters.forEach(k => k.textContent = upper ? k.ch.toUpperCase() : k.ch);
    onType?.(text);
  };
  const key = (row, label2, fn, cls = '') => {
    const k = el('button', 'key ' + cls, label2);
    row.append(focusable(ov, k, () => { Sound.play('move'); fn(); show(); }));
    return k;
  };
  for (const line of ['1234567890-', "qwertyuiop'", 'asdfghjklç:', 'zxcvbnm,./_']) {
    const row = el('div', 'keys');
    for (const ch of line) {
      const k = key(row, ch, () => { text += upper ? ch.toUpperCase() : ch; upper = false; });
      k.ch = ch;
      letters.push(k);
    }
    box.append(row);
  }
  const row = el('div', 'keys');
  key(row, 'Maiúsculas', () => upper = !upper, 'wide');
  key(row, 'Espaço', () => { text += ' '; upper = true; }, 'wide');
  ov.erase = () => { text = text.slice(0, -1); show(); };
  ov.finish = () => { done?.(text.trim()); closeOverlay(ov); };
  key(row, 'Apagar', ov.erase, 'wide');
  if (multiline) key(row, 'Nova linha', () => { text += '\n'; upper = true; }, 'wide');
  key(row, 'Concluir', ov.finish, 'wide');
  box.append(row);
  ov.type = ch => { text += ch; show(); };
  show();
  setFocus(ov, letters[10], true);
}

/* ---------- Busca ---------- */
function openSearch() {
  const ov = openOverlay({ hints: [['ok', 'Abrir'], ['options', 'Opções'], ['back', 'Voltar']] });
  ov.root.append(el('h2', '', 'Buscar'));
  const input = el('input', 'field');
  input.style.cssText = 'position:absolute;left:100px;top:122px;width:800px';
  input.placeholder = 'Nome do jogo';
  const grid = el('div', 'scroll grid results');
  ov.root.append(input, grid);
  const norm = s => s.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
  const fill = () => {
    grid.textContent = '';
    state.games.filter(g => !g.hidden && norm(g.title).includes(norm(input.value.trim())))
      .forEach(g => grid.append(card(ov, g, () => launch(g))));
  };
  focusable(ov, input, () => {
    if (state.device === 'key') return input.focus();
    openKeyboard('Buscar', input.value, () => setFocus(ov, grid.querySelector('[data-f]') || input, true), v => { input.value = v; fill(); });
  });
  input.onmousemove = null;
  input.oninput = fill;
  ov.refresh = fill;
  fill();
  setFocus(ov, input, true);
  input.onclick();
}

/* ---------- Configurações ---------- */
function openSettings() {
  const ov = openOverlay({ hints: [['ok', 'Alterar'], ['back', 'Voltar']] });
  ov.root.append(el('h2', '', 'Configurações'));
  const panel = el('div', 'scroll panel');
  ov.root.append(panel);
  const s = state.settings;
  const commit = () => { applySettings(); Bridge.call('saveSettings', s).catch(e => toast(e.message)); };
  const toggle = (label, key) => {
    const row = item(ov, panel, label, s[key] ? 'Ligado' : 'Desligado', () => {
      s[key] = !s[key];
      row.value_.textContent = s[key] ? 'Ligado' : 'Desligado';
      commit();
    });
    return row;
  };
  const first = item(ov, panel, 'Editar perfil', s.name, () => { closeOverlay(ov); openProfile(); });
  const modes = ['Minimizar para a bandeja', 'Minimizar na barra de tarefas', 'Fechar o launcher', 'Deixar o launcher aberto'];
  const mode = () => s.closeOnPlay ? 2 : !s.minimizeOnPlay ? 3 : s.trayOnPlay ? 0 : 1;
  const play = item(ov, panel, 'Ao abrir um jogo', modes[mode()], () => {
    const next = (mode() + 1) % 4;
    s.closeOnPlay = next === 2;
    s.minimizeOnPlay = next < 2;
    s.trayOnPlay = next === 0;
    play.value_.textContent = modes[next];
    commit();
  });
  const breaks = [0, 30, 60, 90, 120, 180];
  const every = m => !m ? 'Desligado' : 'a cada ' + (m < 60 ? m + ' min' : String(m / 60).replace('.', ',') + ' h');
  const pause = item(ov, panel, 'Lembrete de pausa', every(s.breakMinutes), () => {
    s.breakMinutes = breaks[(breaks.indexOf(s.breakMinutes) + 1) % breaks.length];
    pause.value_.textContent = every(s.breakMinutes);
    commit();
  });
  toggle('Luz do controle na cor do jogo', 'padLight').addEventListener('click', () => { lightId = null; setTimeout(() => padLight(current().id || ''), 100); });
  toggle('Mostrar jogos grátis da Epic', 'freeGames').addEventListener('click', () => setTimeout(loadFree, 300));
  toggle('Avisos de bateria do controle (fraca e carregada)', 'lowBattery');
  toggle('Controle vibra nos avisos', 'rumble');
  toggle('Controle como mouse (segure Share fora do launcher)', 'padMouse');
  toggle('Sons de navegação', 'sounds');
  toggle('Música ambiente', 'music');
  const vol = item(ov, panel, 'Volume', s.volume + '%', () => {
    s.volume = s.volume >= 100 ? 0 : s.volume + 10;
    vol.value_.textContent = s.volume + '%';
    commit();
  });
  toggle('Animação de abertura', 'bootAnimation');
  toggle('Voltar quando o jogo fechar', 'returnOnExit');
  toggle('Abrir junto com o Windows', 'autostart');
  toggle('Ao ligar o PC, começar escondido na bandeja', 'startInTray');
  toggle('Buscar capas na internet', 'onlineArt');
  const key = textField(ov, panel, 'Chave do SteamGridDB (opcional: capas quadradas e de jogos fora da Steam)', s.gridDbKey, v => { s.gridDbKey = v; commit(); });
  key.type = 'password';
  item(ov, panel, 'Como conseguir a chave (grátis)', 'abre o site', () => Bridge.call('keyPage'));
  item(ov, panel, 'Trocar todas as capas pelas da internet', '', () => confirmBox('Trocar as capas de todos os jogos? As imagens que você escolheu também são substituídas.', 'Trocar', async () => {
    toast('Buscando capas…');
    try { const r = await Bridge.call('allArt'); refresh(r.games); toast(`Capas atualizadas em ${r.count} jogo(s)`); }
    catch (e) { toast(e.message); }
  }));
  toggle('Atualizar sozinho ao abrir', 'checkUpdates');
  item(ov, panel, 'Procurar atualização', '', checkUpdate);
  item(ov, panel, 'Procurar jogos da Steam e Epic agora', '', async () => {
    toast('Procurando…');
    const r = await Bridge.call('rescan');
    refresh(r.games);
    toast(r.added ? `${r.added} jogo(s) novo(s)` : 'Nenhum jogo novo');
  });
  item(ov, panel, 'Salvar backup', 'biblioteca, horas, capas e perfil', async () => {
    const r = await ask('exportBackup');
    if (r?.saved) toast('Backup salvo');
  });
  item(ov, panel, 'Restaurar backup', '', async () => {
    const r = await ask('pickBackup');
    // um backup pode trazer comandos que rodam ao abrir o jogo: por isso o aviso
    if (r?.path) confirmBox('Trocar sua biblioteca, horas e perfil pelos deste arquivo? Só use um backup que você mesmo salvou.', 'Restaurar', async () => {
      if (await ask('importBackup', { path: r.path })) location.reload();
    });
  });
  item(ov, panel, 'Versão', state.version, () => {});
  setFocus(ov, first, true);
}

/* ---------- Perfil ---------- */
const COLORS = [['Azul', '#1b56d6'], ['Ciano', '#0e93ad'], ['Verde', '#1f9d63'], ['Dourado', '#b8860b'], ['Laranja', '#d9711f'], ['Vermelho', '#d63545'], ['Rosa', '#d63f8f'], ['Magenta', '#a62bb5'], ['Roxo', '#7b3fe4'], ['Grafite', '#4a5266']];
const AVATARS = ['astronauta', 'robo', 'gato', 'raposa', 'fantasma', 'alien', 'coruja', 'caveira', 'controle', 'foguete', 'planeta', 'ninja'].map(n => `avatars/${n}.svg`);

function paintAvatar(node) {
  const s = state.settings;
  const initial = (s.name || 'J').trim().charAt(0).toUpperCase() || 'J';
  node.textContent = '';
  if (!s.photo) return node.textContent = initial;
  const img = el('img');
  img.onerror = () => node.textContent = initial;
  img.src = s.photo;
  node.append(img);
}

// primeira abertura: nome e foto antes de procurar os jogos
function openWelcome() {
  const s = state.settings;
  s.name = '';
  const ov = openOverlay({ cls: 'dark welcome', hints: [['ok', 'Escolher']] });
  ov.locked = true; // só sai pelo botão
  const panel = el('div', 'scroll panel profile');
  ov.root.append(panel);
  const face = el('div', 'face');
  panel.append(el('h1', '', 'Boas-vindas ao monólito'), el('p', '', 'Como você quer aparecer?'), face);
  const paint = () => {
    paintAvatar(face);
    avatars.querySelectorAll('button').forEach(b => b.classList.toggle('on', (b.dataset.src || null) === (s.photo || null)));
  };
  const name = textField(ov, panel, 'Seu nome', '', v => { s.name = v.trim(); paint(); });
  name.placeholder = 'Jogador';
  name.maxLength = 24;

  panel.append(el('h3', '', 'Sua foto'));
  const avatars = el('div', 'avatars');
  panel.append(avatars);
  const choice = (node, src, label, action) => {
    node.title = label;
    if (src) node.dataset.src = src;
    avatars.append(focusable(ov, node, () => { Sound.play('select'); action(); }));
  };
  for (const src of AVATARS) {
    const b = el('button', 'av'), img = el('img');
    img.src = src;
    b.append(img);
    choice(b, src, src.split('/').pop().replace('.svg', ''), () => { s.photo = src; paint(); });
  }
  const own = el('button', 'av text', 'Sua foto');
  choice(own, 'arquivo', 'Escolher uma foto do computador', async () => {
    const r = await Bridge.call('pickFile', { kind: 'image' });
    if (!r.url) return;
    s.photo = own.dataset.src = r.url;
    paint();
  });
  choice(el('button', 'av text', 'Inicial'), null, 'Usar a letra do nome', () => { s.photo = null; paint(); });

  let busy = false;
  const go = el('button', 'item go', 'Continuar e procurar jogos');
  panel.append(focusable(ov, go, async () => {
    if (busy) return;
    busy = true;
    go.textContent = 'Procurando jogos…';
    Sound.play('select');
    try {
      s.name ||= 'Jogador';
      applySettings();
      await Bridge.call('saveSettings', s);
      const r = await Bridge.call('rescan');
      refresh(r.games);
      state.index = firstIndex();
      buildRow();
      render();
      closeOverlay(ov);
      const count = r.games.length;
      toast(count ? `${count} ${count === 1 ? 'jogo encontrado' : 'jogos encontrados'}` : 'Nenhum jogo encontrado. Adicione pelo botão +');
    } catch (e) {
      busy = false;
      go.textContent = 'Continuar e procurar jogos';
      toast(e.message);
    }
  }));
  paint();
  setFocus(ov, name, true);
  if (state.device === 'key') name.focus();
}

function openProfile() {
  const ov = openOverlay({ hints: [['page', 'Subir e descer'], ['ok', 'Escolher'], ['back', 'Voltar']] });
  const panel = el('div', 'scroll panel profile');
  ov.root.append(panel);
  const s = state.settings;

  // cartão do topo: avatar, nome e frase sobre a cor do perfil
  const who = el('div', 'who'), face = el('div', 'face'), text = el('div');
  const title = el('strong'), motto = el('p'), count = el('small');
  text.append(title, motto, count);
  who.append(face, text);
  const stats = el('div', 'stats');
  panel.append(who, stats);

  const stat = (label, value, extra) => {
    const card = el('div', 'stat');
    card.append(el('em', '', label), el('b', '', value));
    if (extra) card.append(el('span', '', extra));
    stats.append(card);
    return card;
  };
  const games = tabGames();
  const minutes = games.reduce((sum, g) => sum + (g.playMinutes || 0), 0);
  const ranked = games.filter(g => g.playMinutes).sort((a, b) => b.playMinutes - a.playMinutes);
  stat('Tempo jogado', `${Math.floor(minutes / 60)}h`, minutes >= 1440 ? `${Math.floor(minutes / 1440)} dias jogando` : 'no total');
  const last = [...games].filter(g => g.lastPlayed).sort((a, b) => b.lastPlayed - a.lastPlayed)[0];
  stat('Jogou por último', last?.title || '—', last ? since(last.lastPlayed) : 'nenhum ainda');
  const most = stat('Mais jogado', ranked[0]?.title || '—', ranked[0] ? playtime(ranked[0].playMinutes) : 'ainda sem horas');
  most.classList.add('wide');
  if (ranked[0]?.cover) { const img = el('img'); img.src = ranked[0].cover; most.prepend(img); }

  if (ranked.length > 1) {
    panel.append(el('h3', '', 'Seu pódio'));
    const top = el('div', 'top');
    ranked.slice(0, 4).forEach((g, i) => {
      const row = el('div', 'rank');
      const art = el('div', 'art');
      if (g.cover) { const img = el('img'); img.src = g.cover; art.append(img); }
      const info = el('div', 'info'), bar = el('i'), fill = el('u');
      fill.style.width = Math.max(3, g.playMinutes / ranked[0].playMinutes * 100) + '%';
      bar.append(fill);
      info.append(el('span', '', g.title), bar);
      row.append(el('b', '', String(i + 1)), art, info, el('em', '', playtime(g.playMinutes)));
      top.append(row);
    });
    panel.append(top);
  }

  const paint = () => {
    paintAvatar(face);
    title.textContent = s.name || 'Jogador';
    motto.textContent = s.motto || '';
    count.textContent = `${games.length} jogos na biblioteca`;
    avatars.querySelectorAll('button').forEach(b => b.classList.toggle('on', (b.dataset.src || null) === (s.photo || null)));
  };
  const commit = () => { applySettings(); paint(); Bridge.call('saveSettings', s).catch(e => toast(e.message)); };

  panel.append(el('h3', '', 'Avatar'));
  const avatars = el('div', 'avatars');
  panel.append(avatars);
  const choice = (node, src, label, action) => {
    node.title = label;
    if (src) node.dataset.src = src;
    avatars.append(focusable(ov, node, () => { Sound.play('select'); action(); }));
  };
  for (const src of AVATARS) {
    const b = el('button', 'av'), img = el('img');
    img.src = src;
    b.append(img);
    choice(b, src, src.split('/').pop().replace('.svg', ''), () => { s.photo = src; commit(); });
  }
  const own = el('button', 'av text', 'Sua foto');
  choice(own, s.photo && !AVATARS.includes(s.photo) ? s.photo : 'arquivo', 'Escolher uma foto do computador', async () => {
    const r = await Bridge.call('pickFile', { kind: 'image' });
    if (!r.url) return;
    s.photo = own.dataset.src = r.url;
    commit();
  });
  choice(el('button', 'av text', 'Inicial'), null, 'Usar a letra do nome', () => { s.photo = null; commit(); });

  panel.append(el('h3', '', 'Aparência e dados'));
  // cor: o botão abre um leque com todas
  const colorName = () => (COLORS.find(c => c[1] === s.color) || COLORS[0])[0];
  const fan = el('div', 'fan');
  const closeFan = () => { fan.textContent = ''; fan.classList.remove('open'); };
  const color = item(ov, panel, 'Cor do perfil', colorName(), () => {
    if (fan.childElementCount) return closeFan();
    let current;
    COLORS.forEach(([name, value], i) => {
      const b = el('button', 'swatch');
      const t = i / (COLORS.length - 1) * 2 - 1; // -1 na ponta esquerda, 1 na direita
      b.title = name;
      b.style.cssText = `--c:${value};--x:${t * 340}px;--y:${t * t * 46}px;--d:${i * 25}ms`;
      b.classList.toggle('on', value === s.color);
      if (value === s.color) current = b;
      fan.append(focusable(ov, b, () => {
        Sound.play('select');
        s.color = value;
        color.value_.textContent = name;
        commit();
        closeFan();
        setFocus(ov, color, true);
      }));
    });
    fan.classList.add('open');
    setFocus(ov, current || fan.firstChild, true);
    panel.scrollTop = panel.scrollHeight - panel.clientHeight - Math.max(0, panel.scrollHeight - fan.offsetTop - fan.offsetHeight - 160); // o leque inteiro na tela
  });
  color.classList.add('color');
  panel.append(fan);

  textField(ov, panel, 'Nome', s.name, v => { s.name = v; commit(); });
  textField(ov, panel, 'Frase do perfil', s.motto, v => { s.motto = v; commit(); });
  paint();
  setFocus(ov, avatars.querySelector('.on') || avatars.firstChild, true);
  panel.scrollTop = 0;
}

/* ---------- Escolher capas na internet ---------- */
// Página do resultado, como numa loja: mostra o que vai ser usado antes de aplicar.
function openArtStore(game, found, done) {
  const ov = openOverlay({ hints: [['ok', 'Escolher'], ['back', 'Voltar']] });
  ov.root.classList.add('store');
  const back = el('div', 'bg'), info = el('div', 'info');
  const icon = el('div', 'icon'), side = el('div'), title = el('div', 'title');
  const status = el('p', '', 'Baixando as imagens…'), buttons = el('div', 'buttons');
  if (found.thumb) icon.append(thumbImage(found.thumb));
  title.append(el('h3', '', found.name));
  side.append(title, el('em', '', sourceLabel(found)), status, buttons);
  info.append(icon, side);
  ov.root.append(back, info);

  const button = (text, action) => {
    const b = el('button', 'cta', text);
    buttons.append(focusable(ov, b, () => { Sound.play('select'); action(); }));
    return b;
  };
  let ready = false, busy = false;
  const use = button('Usar', async () => {
    if (!ready || busy) return;
    busy = true;
    status.textContent = 'Aplicando…';
    try {
      const applied = await Bridge.call('applyArt', { id: game.id, source: found.source, choice: found.id });
      if (!applied.found) status.textContent = 'Esse resultado não tem imagens. Volte e escolha outro';
      else if (overlays.includes(ov)) { closeOverlay(ov); done(applied.games); }
    } catch (e) { status.textContent = e.message; }
    busy = false;
  });
  button('Voltar', () => closeOverlay(ov));
  setFocus(ov, use, true);

  const picture = (src, cls, parent) => {
    const img = el('img', cls);
    img.src = src;
    parent.append(img);
    return img;
  };
  Bridge.call('previewArt', { source: found.source, choice: found.id }).then(art => {
    if (!overlays.includes(ov)) return;
    if (!art.found) { status.textContent = 'Esse resultado não tem imagens. Volte e escolha outro'; return; }
    ready = true;
    ov.root.classList.add('ready');
    if (art.hero) picture(art.hero, '', back);
    if (art.cover) { icon.textContent = ''; picture(art.cover, '', icon); }
    if (art.logo) { title.textContent = ''; picture(art.logo, 'logo', title); title.append(el('h3', 'small', found.name)); }
    const missing = [!art.cover && 'ícone', !art.hero && 'fundo', !art.logo && 'logo'].filter(Boolean);
    status.textContent = missing.length ? 'Este não tem ' + missing.join(' nem ') : 'Ícone, fundo e logo';
  }).catch(e => { if (overlays.includes(ov)) status.textContent = e.message; });
}

function openArtPicker(game) {
  const ov = openOverlay({ hints: [['ok', 'Ver'], ['back', 'Voltar']] });
  ov.root.append(el('h2', '', 'Capas para ' + game.title));
  const input = el('input', 'field searchbar');
  input.value = game.title;
  const grid = el('div', 'scroll grid results art');
  const note = el('p', 'note');
  ov.root.append(input, note, grid);
  let asked = 0;
  const search = async () => {
    const mine = ++asked;
    note.textContent = 'Procurando…';
    grid.textContent = '';
    try {
      const r = await Bridge.call('searchArt', { term: input.value });
      if (mine !== asked) return;
      note.textContent = r.warning || (r.items.length ? 'Escolha o jogo certo' : 'Nada encontrado. Tente outro nome');
      r.items.forEach((found, i) => {
        const c = el('button', 'card');
        const pic = el('div', 'pic');
        if (found.thumb) pic.append(thumbImage(found.thumb));
        else pic.append(el('div', 'label', found.name));
        c.append(pic, el('small', '', found.name), el('em', '', sourceLabel(found)));
        c.style.setProperty('--i', Math.min(i, 14));
        grid.append(focusable(ov, c, () => {
          Sound.play('select');
          openArtStore(game, found, games => { closeOverlay(ov); refresh(games); toast('Capas atualizadas'); });
        }));
      });
      if (grid.firstChild) setFocus(ov, grid.firstChild, true);
    } catch (e) {
      if (mine === asked) note.textContent = e.message;
    }
  };
  focusable(ov, input, () => {
    if (state.device === 'key') return input.focus();
    openKeyboard('Buscar', input.value, v => { input.value = v; search(); });
  });
  input.onmousemove = null;
  input.onchange = search;
  setFocus(ov, input, true);
  search();
}

/* ---------- Aviso de controle ---------- */
const PADART = '<svg class="ctl" viewBox="0 0 120 84"><path class="body" d="M34 10h52c14 0 22 12 27 34 5 21 4 34-6 36-9 2-15-12-24-20H37c-9 8-15 22-24 20-10-2-11-15-6-36C12 22 20 10 34 10z"/><rect class="pad" x="42" y="14" width="36" height="22" rx="6"/><path class="line" d="M25 28v14M18 35h14"/><circle class="dot" cx="95" cy="28" r="3"/><circle class="dot" cx="102" cy="35" r="3"/><circle class="dot" cx="95" cy="42" r="3"/><circle class="dot" cx="88" cy="35" r="3"/><circle class="stick" cx="44" cy="50" r="7"/><circle class="stick" cx="76" cy="50" r="7"/></svg>';
const LINK = {
  wireless: '<svg viewBox="0 0 24 24"><path d="M7 7l10 10-5 4V3l5 4L7 17"/></svg>',
  cable: '<svg viewBox="0 0 24 24"><path d="M9 3v5M15 3v5M6 8h12v3a6 6 0 01-12 0zM12 17v4"/></svg>',
};

function padToast(pad, number) {
  const box = $('#padtoast');
  const art = el('div', 'art'), link = el('i', pad.wireless ? 'bt' : 'usb'), text = el('div'), sub = el('small');
  art.innerHTML = PADART;
  link.innerHTML = LINK[pad.wireless ? 'wireless' : 'cable'];
  art.append(link);
  sub.append(el('span', '', `Controle ${number}`));
  if (pad.battery != null) {
    const cell = el('u', pad.battery <= 20 && !pad.charging ? 'low' : ''), fill = el('s');
    fill.style.width = pad.battery + '%';
    cell.append(fill);
    sub.append(el('span', 'sep', '•'), el('span', '', pad.charging ? `Carregando ${pad.battery}%` : `Bateria ${pad.battery}%`), cell);
  } else if (!pad.wireless) sub.append(el('span', 'sep', '•'), el('span', '', 'Com fio'));
  text.append(el('strong', '', `${pad.name} conectado`), sub);
  box.textContent = '';
  box.append(art, text);
  box.classList.add('on');
  clearTimeout(padToast.timer);
  padToast.timer = setTimeout(() => box.classList.remove('on'), 4500);
}

/* ---------- Atualização ---------- */
function showProgress({ percent, text }) {
  $('#upd').classList.add('on');
  $('#upd i').style.width = percent + '%';
  $('#upd p').textContent = text;
}

// A barra fica logo abaixo do nome, na própria tela de abertura.
async function runUpdate(latest) {
  const splash = $('#splash');
  closeAll();
  splash.classList.remove('gone', 'off');
  Splash.still();
  showProgress({ percent: 3, text: `Atualizando para a versão ${latest}…` });
  try {
    await Bridge.call('update', { latest }); // o programa fecha e abre de novo
  } catch (e) {
    showProgress({ percent: 0, text: 'Não deu para atualizar agora' });
    await new Promise(r => setTimeout(r, 2500));
    hideSplash();
    toast(e.message);
  }
}

function hideSplash() {
  const splash = $('#splash');
  splash.classList.add('off');
  setTimeout(() => { splash.classList.add('gone'); $('#upd').classList.remove('on'); Splash.stop(); }, 500);
}

async function checkUpdate() {
  toast('Procurando atualização…');
  try {
    const r = await Bridge.call('checkUpdate');
    if (r.available) await runUpdate(r.latest);
    else toast('Você já está na versão mais nova');
  } catch (e) {
    toast(e.message);
  }
}

// Ao abrir: sem resposta em poucos segundos (ou sem internet), segue direto para os jogos.
function findUpdate() {
  if (!state.settings.checkUpdates || Bridge.demo) return Promise.resolve(null);
  const limit = new Promise(r => setTimeout(() => r(null), 6000));
  const check = Bridge.call('checkUpdate').then(r => r.available && !r.tried ? r.latest : null).catch(() => null);
  return Promise.race([check, limit]);
}

/* ---------- Central de controle ---------- */
// cartão grande de um controle: desenho, ligação e bateria
function padCard(pad, number) {
  const card = el('div', 'ccpad'), art = el('div', 'art'), text = el('div', 'about');
  art.innerHTML = PADART;
  text.append(el('strong', '', pad.name), el('span', '', `Controle ${number} · ${pad.wireless ? 'sem fio' : 'no cabo'}`));
  if (pad.battery == null) text.append(el('em', '', 'Bateria não informada'));
  else {
    const low = pad.battery <= 20;
    const level = el('div', 'level' + (pad.charging ? ' charging' : low ? ' low' : ''));
    for (let i = 0; i < 10; i++) level.append(el('i', i < Math.ceil(pad.battery / 10) ? 'on' : ''));
    const note = pad.charging ? (pad.battery >= 100 ? 'Carregada' : 'Carregando') : low ? 'Ligue o cabo' : 'Bateria';
    const line = el('em');
    line.append(el('b', '', pad.battery + '%'), document.createTextNode(note));
    text.append(line, level);
  }
  card.append(art, text);
  return card;
}
function openControl() {
  const ov = openOverlay({ cls: 'shadow', hints: [['ok', 'Escolher'], ['back', 'Fechar']] });
  const bar = el('div', 'cc'), status = el('div', 'ccinfo');
  const day = new Date().toLocaleDateString('pt-BR', { weekday: 'long', day: 'numeric', month: 'long' });
  const cards = el('div', 'ccpads');
  const media = el('div', 'ccmedia');
  media.hidden = true;
  status.append(el('span', 'ccday', day[0].toUpperCase() + day.slice(1)), cards, media, el('small', 'cchint', 'Deslize para baixo no touchpad para fechar'));
  ov.root.append(bar, status);
  // redesenha só quando muda: cabo, Bluetooth ou bateria, com a tela aberta
  let shown;
  ov.pads = () => {
    const pads = window.pads?.() || [];
    const now = JSON.stringify(pads);
    if (now === shown) return;
    shown = now;
    cards.textContent = '';
    pads.forEach((pad, i) => cards.append(padCard(pad, i + 1)));
    if (!pads.length) cards.append(el('p', 'ccnone', 'Nenhum controle conectado'));
  };
  ov.pads();
  mediaCard(ov, media);
  const playing = state.games.find(g => g.id === state.running);
  const button = (name, label, action) => {
    const b = el('button', 'ccb');
    b.innerHTML = `<i>${icon(name)}</i>`;
    b.append(el('span', '', label));
    bar.append(focusable(ov, b, () => { Sound.play('select'); closeOverlay(ov); action(); }));
    stagger(b);
    return b;
  };
  const resume = playing && button('play', 'Voltar ao jogo', () => ask('resume'));
  if (playing) button('close', 'Fechar o jogo', () => confirmBox(`Fechar "${playing.title}"? O que não foi salvo no jogo pode se perder.`, 'Fechar o jogo', () => ask('closeGame')));
  const desktop = button('desktop', 'Área de trabalho', () => Bridge.call('minimize'));
  button('library', 'Biblioteca', openLibrary);
  button('settings', 'Configurações', openSettings);
  button('music', state.settings.music ? 'Música: ligada' : 'Música: desligada', () => {
    state.settings.music = !state.settings.music;
    applySettings();
    ask('saveSettings', state.settings);
    toast(state.settings.music ? 'Música ligada' : 'Música desligada');
  });
  button('moon', 'Suspender', () => Bridge.call('power', { action: 'sleep' }));
  button('restart', 'Reiniciar', () => confirmBox('Reiniciar o computador?', 'Reiniciar', () => Bridge.call('power', { action: 'restart' })));
  button('power', 'Desligar', () => confirmBox('Desligar o computador?', 'Desligar', () => Bridge.call('power', { action: 'shutdown' })));
  button('close', 'Fechar launcher', () => Bridge.call('exit'));
  setFocus(ov, resume || desktop, true);
}

// o que está tocando no Windows: aparece só quando há algo, e acompanha a troca de música
function mediaCard(ov, box) {
  const art = el('img'), text = el('div', 'about'), title = el('strong'), sub = el('span');
  text.append(title, sub);
  box.append(art, text);
  const show = track => {
    box.hidden = !track;
    if (!track) return;
    title.textContent = track.title;
    sub.textContent = [track.artist, track.app].filter(Boolean).join(' · ');
    art.hidden = !track.art;
    if (track.art && art.src !== track.art) art.src = track.art;
    toggle.textContent = track.playing ? '❚❚' : '▶';
  };
  const update = () => Bridge.call('media').then(r => show(r.track)).catch(() => {});
  const button = (label, action, name) => {
    const b = el('button', 'mbtn', label);
    b.title = name;
    box.append(focusable(ov, b, () => { Sound.play('select'); ask('mediaControl', { action }).then(() => setTimeout(update, 400)); }));
    return b;
  };
  button('⏮', 'prev', 'Anterior');
  const toggle = button('▶', 'toggle', 'Tocar ou pausar');
  button('⏭', 'next', 'Próxima');
  ov.media = show;
  update();
  const timer = setInterval(() => box.isConnected ? update() : clearInterval(timer), 2000);
}

/* ---------- Comandos (teclado, controle) ---------- */
// L1/R1: pula um trecho da tela, levando o foco junto
function pageScroll(ov, dir) {
  const box = ov.root.querySelector('.scroll');
  if (!box) return;
  const end = box.scrollHeight - box.clientHeight;
  const target = Math.max(0, Math.min(end, box.scrollTop + dir * box.clientHeight * .75));
  const frame = box.getBoundingClientRect(), scale = frame.height / box.offsetHeight;
  const shown = focusables(ov).filter(n => box.contains(n)).find(n => {
    const r = n.getBoundingClientRect(), y = (r.top - frame.top) / scale + box.scrollTop;
    return y >= target && y + r.height / scale <= target + box.clientHeight;
  });
  if (shown) {
    ov.focused?.classList.remove('focus');
    document.activeElement?.blur();
    ov.focused = shown;
    shown.classList.add('focus');
  }
  box.scrollTo({ top: target });
  Sound.play('move');
}
function command(cmd) {
  const ov = overlays.at(-1);
  if (cmd === 'control') {
    Sound.play('open');
    if (ov?.root.querySelector('.cc')) return closeOverlay(ov);
    return openControl();
  }
  if (ov) {
    if (['up', 'down', 'left', 'right'].includes(cmd)) return moveFocus(ov, cmd);
    if (ov.tab && (cmd === 'prev' || cmd === 'next')) return ov.tab(cmd === 'prev' ? -1 : 1);
    if (ov.sort && cmd === 'search') return ov.sort();
    if (cmd === 'prev' || cmd === 'next') return pageScroll(ov, cmd === 'prev' ? -1 : 1);
    if (cmd === 'ok') return ov.focused?.click();
    if (cmd === 'back') { if (ov.locked) return; Sound.play('back'); return closeOverlay(ov); }
    if (cmd === 'search' && ov.erase) return ov.erase();
    if (cmd === 'options') {
      if (ov.finish) return ov.finish();
      const g = ov.focused?.game;
      if (g && !g.add) { Sound.play('open'); openOptions(g); }
    }
    return;
  }

  if (cmd === 'search') { Sound.play('open'); return openSearch(); }
  const items = homeItems(), now = items[state.index];
  if (cmd === 'options') { if (now.special) return; Sound.play('open'); return openOptions(now); }
  const before = JSON.stringify([state.zone, state.index, state.topIndex, state.actIndex]);

  if (state.zone === 'row') {
    if (cmd === 'left') state.index = Math.max(0, state.index - 1);
    if (cmd === 'right') state.index = Math.min(items.length - 1, state.index + 1);
    if (cmd === 'up') { state.zone = 'top'; state.topIndex = topButtons().findIndex(b => b.dataset.act === 'search'); }
    if (cmd === 'down') { state.zone = 'actions'; state.actIndex = 0; }
    if (cmd === 'ok') return activate(now);
    if (cmd === 'back') state.index = firstIndex();
  } else if (state.zone === 'actions') {
    if (cmd === 'left') state.actIndex = 0;
    if (cmd === 'right' && !now.special) state.actIndex = 1;
    if (cmd === 'up' || cmd === 'back') state.zone = 'row';
    if (cmd === 'ok') {
      if (state.actIndex === 1) { Sound.play('open'); return openOptions(now); }
      return activate(now);
    }
  } else {
    if (cmd === 'left') state.topIndex = Math.max(0, state.topIndex - 1);
    if (cmd === 'right') state.topIndex = Math.min(topButtons().length - 1, state.topIndex + 1);
    if (cmd === 'down' || cmd === 'back') state.zone = 'row';
    if (cmd === 'ok') return topButtons()[state.topIndex].click();
  }
  if (before !== JSON.stringify([state.zone, state.index, state.topIndex, state.actIndex])) Sound.play('move');
  render();
}

// símbolos desenhados nas cores de cada controle
const psGlyph = (color, path) => `<svg viewBox="0 0 24 24" fill="none" stroke="${color}" stroke-width="2.4">${path}</svg>`;
function renderHints() {
  const glyph = {
    ps: {
      ok: psGlyph('#7cb2ff', '<path d="M6 6l12 12M18 6L6 18"/>'),
      back: psGlyph('#ff6b81', '<circle cx="12" cy="12" r="7"/>'),
      search: psGlyph('#ff9be0', '<path d="M6 6h12v12H6z"/>'),
      options: psGlyph('#4fe0b0', '<path d="M12 5l8 13.5H4z"/>')
    },
    xbox: { ok: 'A', back: 'B', search: 'X', options: 'Y' },
    key: { ok: 'Enter', back: 'Esc', search: 'F', options: 'O' }
  }[state.device];
  const box = $('#hints');
  box.textContent = '';
  const list = overlays.length ? overlays.at(-1).hints || [] : [['options', 'Opções'], ['search', 'Buscar']];
  for (const [key, label] of list) {
    const d = el('div');
    const wide = key === 'page'; // L1 R1 não cabe na bolinha
    const b = el('b', wide ? '' : state.device);
    if (wide) b.textContent = { ps: 'L1 R1', xbox: 'LB RB', key: 'PgUp PgDn' }[state.device];
    else if (state.device === 'ps') b.innerHTML = glyph[key]; else b.textContent = glyph[key];
    d.append(b, el('span', '', label));
    box.append(d);
  }
}

/* ---------- Início do programa ---------- */
function applySettings() {
  paintAvatar($('#avatar'));
  $('#who').textContent = state.settings.name || '';
  document.documentElement.style.setProperty('--accent', state.settings.color);
  Sound.configure(state.settings);
}

function fit() {
  const scale = Math.min(innerWidth / 1600, innerHeight / 900);
  const stage = $('#stage');
  stage.style.width = innerWidth / scale + 'px';
  stage.style.height = innerHeight / scale + 'px';
  stage.style.transform = `scale(${scale})`;
}

let clockText = '';
function tick() {
  const now = new Date();
  const time = now.toLocaleTimeString('pt-BR', { hour: '2-digit', minute: '2-digit' });
  const day = now.toLocaleDateString('pt-BR', { weekday: 'short', day: 'numeric', month: 'short' }).replace(/ de /g, ' ').replace(/\./g, '');
  if (time + day === clockText) return; // só mexe na tela quando muda
  clockText = time + day;
  $('#clock').replaceChildren(el('b', '', time), el('small', '', day));
}

async function start() {
  addEventListener('resize', fit);
  fit(); tick(); setInterval(tick, 5000);
  document.querySelector('[data-act=search]').innerHTML = icon('search');
  document.querySelector('[data-act=settings]').innerHTML = icon('settings');
  document.querySelector('[data-act=control]').innerHTML = icon('power');
  document.querySelectorAll('.ticon').forEach(b => b.onclick = () => { Sound.play('open'); ({ search: openSearch, settings: openSettings, control: openControl, profile: openProfile })[b.dataset.act](); });
  $('#who').onclick = () => { Sound.play('open'); openProfile(); };
  $('#free').onclick = () => { Sound.play('open'); openFree(); };
  $('#play').onclick = () => activate(current());
  $('#more').onclick = () => openOptions(current());

  const data = await Bridge.call('init');
  Object.assign(state, { games: data.games, settings: data.settings, version: data.version, running: data.running || null });
  applySettings();
  $('#ver').textContent = $('#splashver').textContent = 'v' + state.version;
  if (data.updated) setTimeout(() => toast('Atualizado para a versão ' + state.version), 2600);
  state.index = firstIndex();
  buildRow();
  render();
  if (data.welcome) openWelcome();

  const found = data.running ? Promise.resolve(null) : findUpdate();
  Bridge.on('update', showProgress);
  const intro = state.settings.bootAnimation && !data.running ? 2300 : 0;
  if (intro) Sound.play('boot');
  Promise.all([found, new Promise(r => setTimeout(r, intro))]).then(([latest]) => latest ? runUpdate(latest) : hideSplash());

  Bridge.on('games', d => refresh(d.games));
  Bridge.on('gameStarted', d => { state.running = d.id; shownKey = ''; render(); });
  // o launcher está saindo da frente: a tela preta só some depois que ele já sumiu
  Bridge.on('handoff', () => setTimeout(closeLaunching, 700));
  Bridge.on('gameExited', d => {
    if (state.running === d.id) state.running = null;
    closeLaunching();
    refresh(d.games);
    const game = d.games.find(g => g.id === d.id);
    if (game && d.minutes) toast(`Você jogou ${game.title} por ${playtime(d.minutes)}`);
  });
  Bridge.on('toast', d => toast(d.text));
  loadFree();
  setInterval(loadFree, 3 * 3600e3);
  window.appReady = true;
}
