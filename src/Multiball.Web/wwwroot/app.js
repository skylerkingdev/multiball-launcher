// Multiball companion: one page, four views (Games, Lists, Problems, Cabinet), live over a WebSocket.
// Plain modules, no build step: the cabinet serves these files as they are.

const $ = (sel, el = document) => el.querySelector(sel);
const main = $('#main');
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const icons = {
  star: '<svg class="fill" viewBox="0 0 24 24"><path d="m12 3.5 2.6 5.3 5.9.9-4.3 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.3-4.1 5.9-.9z"/></svg>',
  eye: '<svg viewBox="0 0 24 24"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>',
  eyeOff: '<svg viewBox="0 0 24 24"><path d="M3 3l18 18M10.6 5.1A10 10 0 0 1 12 5c6.4 0 10 7 10 7a17 17 0 0 1-3.3 4.2M6.6 6.6C3.8 8.4 2 12 2 12s3.6 7 10 7c1.9 0 3.5-.6 4.9-1.4M9.9 9.9a3 3 0 0 0 4.2 4.2"/></svg>',
};

const S = {
  tab: location.hash.slice(1) || 'games',
  me: null, status: null, library: null, problems: null, devices: null,
  list: localStorage.getItem('mb.list') || '', search: '', filter: 'all', openPlaylist: null,
};

// ---------------------------------------------------------------- server

async function api(method, path, body) {
  const opt = { method, headers: { 'X-Multiball': '1' }, credentials: 'same-origin' };
  if (body !== undefined) { opt.headers['Content-Type'] = 'application/json'; opt.body = JSON.stringify(body); }
  const r = await fetch(path, opt);
  if (r.status === 401) { S.me = { paired: false }; renderPair(); throw new Error('not paired'); }
  const data = r.headers.get('content-type')?.includes('json') ? await r.json() : null;
  if (!r.ok) throw new Error(data?.error || `${r.status} ${r.statusText}`);
  return data;
}

function toast(text, bad = false) {
  const t = $('#toast');
  t.textContent = text;
  t.className = bad ? 'bad' : '';
  t.hidden = false;
  clearTimeout(toast.timer);
  toast.timer = setTimeout(() => (t.hidden = true), 3500);
}

async function attempt(fn, ok) {
  try { await fn(); if (ok) toast(ok); return true; } catch (e) { if (e.message !== 'not paired') toast(e.message, true); return false; }
}

const loaders = {
  status: async () => (S.status = await api('GET', '/api/status')),
  library: async () => (S.library = await api('GET', '/api/library')),
  problems: async () => (S.problems = await api('GET', '/api/problems')),
  devices: async () => (S.devices = await api('GET', '/api/devices')),
};

async function load(...what) {
  await Promise.all(what.map(w => loaders[w]()));
  updateBadge();
}

// ---------------------------------------------------------------- live updates

let socket, retry = 1000;
function connect() {
  const conn = $('#conn');
  socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/live`);
  socket.onopen = () => { conn.className = 'conn on'; conn.title = 'Live'; retry = 1000; refreshAll(); };
  socket.onmessage = async ev => {
    const msg = JSON.parse(ev.data);
    if (!msg.changed) return;
    const wanted = msg.changed.filter(k => k in loaders && (k !== 'devices' || S.devices));
    try { await load(...wanted); } catch { return; }
    if (wanted.some(k => viewNeeds[S.tab].includes(k)) && !dialogOpen()) render();
  };
  socket.onclose = () => {
    conn.className = 'conn off'; conn.title = 'Not connected: retrying';
    if (S.me?.paired) setTimeout(connect, retry);
    retry = Math.min(retry * 2, 5000);
  };
}
const viewNeeds = { games: ['library'], lists: ['library'], problems: ['problems'], cabinet: ['status', 'devices'] };
async function refreshAll() { await attempt(() => load('status', 'library', 'problems')); render(); }
const dialogOpen = () => $('#dialog').open;

// ---------------------------------------------------------------- pairing

function guessName() {
  const ua = navigator.userAgent;
  if (/iPhone/.test(ua)) return 'iPhone';
  if (/iPad/.test(ua)) return 'iPad';
  if (/Android/.test(ua)) return /Mobile/.test(ua) ? 'Android phone' : 'Android tablet';
  if (/Windows/.test(ua)) return 'Windows PC';
  if (/Mac OS X/.test(ua)) return 'Mac';
  return 'Browser';
}

function renderPair() {
  $('#tabs').hidden = true;
  main.innerHTML = `
  <div class="pair card">
    <h2>Pair this device</h2>
    <p class="muted">Pairing lets this ${esc(guessName().toLowerCase())} manage the cabinet. It is done once.</p>
    <p>1. Show a code on the cabinet: hold <b>Exit</b> on the cabinet, choose <b>Pair a phone or computer</b>, or press:</p>
    <button class="btn" id="req">Show a code on the cabinet</button>
    <p>2. Type the code shown on the cabinet:</p>
    <form id="pairform">
      <input class="codein" id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="7" placeholder="000000" required>
      <label class="field"><span>Name for this device</span><input type="text" id="devname" value="${esc(guessName())}" maxlength="60"></label>
      <button class="btn primary" style="width:100%">Pair</button>
    </form>
  </div>`;
  $('#req').onclick = () => attempt(() => api('POST', '/api/pair/request'), 'A code is now showing on the cabinet');
  $('#pairform').onsubmit = async e => {
    e.preventDefault();
    if (await attempt(() => api('POST', '/api/pair', { code: $('#code').value, name: $('#devname').value }), 'Paired')) start();
  };
  $('#code').focus();
}

// ---------------------------------------------------------------- views

function render() {
  if (!S.me?.paired) return renderPair();
  $('#tabs').hidden = false;
  for (const b of document.querySelectorAll('#tabs button')) b.classList.toggle('active', b.dataset.tab === S.tab);
  ({ games: renderGames, lists: renderLists, problems: renderProblems, cabinet: renderCabinet })[S.tab]();
}

function updateBadge() {
  const n = S.status?.unseen ?? 0;
  const b = $('#badge');
  b.hidden = n === 0;
  b.textContent = n;
}

function listName(id) { return S.library?.lists.find(l => l.id === id)?.name ?? id; }

function thumb(g, w = 160) {
  const initials = g.name.replace(/^The /i, '').split(/\s+/).slice(0, 2).map(s => s[0]).join('').toUpperCase();
  return `<div class="thumb">${g.hasWheel ? `<img loading="lazy" src="/api/media/${encodeURIComponent(g.id)}/Wheel?w=${w}" alt="">` : esc(initials)}</div>`;
}

// Games --------------------------------------------------------------

function renderGames() {
  const lib = S.library;
  if (!lib) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  if (S.list && !lib.lists.some(l => l.id === S.list)) S.list = '';
  const q = S.search.trim().toLowerCase();
  const games = lib.games.filter(g =>
    (!S.list || g.list === S.list) &&
    (S.filter === 'all' ? !g.missing : S.filter === 'fav' ? g.favorite : S.filter === 'hidden' ? (g.hidden || g.autoHidden) : g.missing) &&
    (!q || g.name.toLowerCase().includes(q) || (g.manufacturer || '').toLowerCase().includes(q) || String(g.year || '').includes(q)));
  const chip = (id, name, n) => `<button class="chip ${S.list === id ? 'active' : ''}" data-list="${esc(id)}">${esc(name)}<b>${n}</b></button>`;
  const fchip = (id, name) => `<button class="chip ${S.filter === id ? 'active' : ''}" data-filter="${id}">${name}</button>`;
  main.innerHTML = `
    <div class="chips">${chip('', 'All lists', lib.games.filter(g => !g.missing).length)}${lib.lists.map(l => chip(l.id, l.name, l.count)).join('')}</div>
    <div class="toolbar"><input type="search" id="search" placeholder="Search games" value="${esc(S.search)}"></div>
    <div class="chips">${fchip('all', 'All')}${fchip('fav', 'Favorites')}${fchip('hidden', 'Hidden')}${lib.games.some(g => g.missing) ? fchip('missing', 'Missing files') : ''}</div>
    <p class="muted small">${games.length} game${games.length === 1 ? '' : 's'}</p>
    <ul class="games">${games.map(g => `
      <li class="game ${g.hidden || g.autoHidden || g.missing ? 'dim' : ''}" data-game="${esc(g.id)}">
        ${thumb(g)}
        <div class="grow">
          <div class="name">${esc(g.name)}</div>
          <div class="sub">${[g.manufacturer, g.year, S.list ? null : listName(g.list), g.plays ? `${g.plays} play${g.plays === 1 ? '' : 's'}` : null].filter(Boolean).map(esc).join(' · ')}</div>
          <div>${g.autoHidden ? '<span class="tag bad">hidden after failing</span>' : ''}${g.hidden ? '<span class="tag">hidden</span>' : ''}${g.missing ? '<span class="tag warn">file missing</span>' : ''}</div>
        </div>
        <button class="icon-btn ${g.favorite ? 'on' : ''}" data-fav="${esc(g.id)}" title="Favorite" aria-label="Favorite">${icons.star}</button>
        <button class="icon-btn" data-hide="${esc(g.id)}" title="${g.hidden ? 'Show on the wheel' : 'Hide from the wheel'}" aria-label="Hide">${g.hidden ? icons.eyeOff : icons.eye}</button>
      </li>`).join('')}</ul>`;
  const search = $('#search');
  search.oninput = () => { S.search = search.value; const pos = search.selectionStart; renderGames(); const s = $('#search'); s.focus(); s.setSelectionRange(pos, pos); };
}

main.addEventListener('click', async e => {
  const t = e.target.closest('[data-list],[data-filter],[data-fav],[data-hide],[data-game],[data-action]');
  if (!t) return;
  if (t.dataset.list !== undefined) { S.list = t.dataset.list; localStorage.setItem('mb.list', S.list); return renderGames(); }
  if (t.dataset.filter) { S.filter = t.dataset.filter; return renderGames(); }
  if (t.dataset.fav) {
    e.stopPropagation();
    const g = game(t.dataset.fav);
    return attempt(() => api('PATCH', `/api/games/${encodeURIComponent(g.id)}`, { favorite: !g.favorite }));
  }
  if (t.dataset.hide) {
    e.stopPropagation();
    const g = game(t.dataset.hide);
    return attempt(() => api('PATCH', `/api/games/${encodeURIComponent(g.id)}`, { hidden: !g.hidden }), g.hidden ? `${g.name} is back on the wheel` : `${g.name} is hidden from the wheel`);
  }
  if (t.dataset.game) return openGame(game(t.dataset.game));
  if (t.dataset.action) return actions[t.dataset.action]?.(t);
});

const game = id => S.library.games.find(g => g.id === id);

function openDialog(html, onSubmit) {
  const d = $('#dialog'), body = $('#dialog-body');
  body.innerHTML = html;
  body.onsubmit = async e => {
    const btn = e.submitter;
    if (!btn || btn.value === 'cancel') return;
    e.preventDefault();
    if (await onSubmit(btn.value)) d.close();
  };
  d.onclose = () => render();
  d.showModal();
  body.querySelector('img.preview')?.addEventListener('error', e => e.target.remove());
}

function openGame(g) {
  const lib = S.library;
  const playlists = lib.playlists.filter(p => !p.tag && (!p.list || p.list === g.list));
  openDialog(`
    <h2>${esc(g.name)}</h2>
    <img class="preview" src="/api/media/${encodeURIComponent(g.id)}/Playfield?w=640" alt="">
    <p class="muted small">${esc(listName(g.list))}${g.file ? ` · ${esc(g.file)}` : ''}<br>${g.plays} play${g.plays === 1 ? '' : 's'}${g.lastPlayed ? `, last ${new Date(g.lastPlayed).toLocaleString()}` : ''}</p>
    <label class="field"><span>Name</span><input type="text" name="name" value="${esc(g.name)}" required></label>
    <div class="row">
      <label class="field grow"><span>Manufacturer</span><input type="text" name="manufacturer" value="${esc(g.manufacturer)}"></label>
      <label class="field" style="width:110px"><span>Year</span><input type="number" name="year" min="1930" max="2100" value="${esc(g.year)}"></label>
    </div>
    <div class="card">
      <label class="switch"><span>On the wheel</span><input type="checkbox" name="shown" ${g.hidden ? '' : 'checked'}></label>
      <label class="switch"><span>Favorite</span><input type="checkbox" name="favorite" ${g.favorite ? 'checked' : ''}></label>
      <label class="switch"><span>Capture screens when played</span><input type="checkbox" name="capture" ${g.noCapture ? '' : 'checked'}></label>
    </div>
    ${g.autoHidden ? `<p class="tag bad">Hidden after failing: see Problems</p>` : ''}
    ${playlists.length ? `<h3>Playlists</h3><div class="card">${playlists.map(p => `
      <label class="switch"><span>${esc(p.name)}</span><input type="checkbox" name="pl" value="${esc(p.id)}" ${p.games.includes(g.id) ? 'checked' : ''}></label>`).join('')}</div>` : ''}
    <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
    async () => {
      const f = $('#dialog-body');
      const year = f.year.value ? parseInt(f.year.value, 10) : null;
      const ok = await attempt(() => api('PATCH', `/api/games/${encodeURIComponent(g.id)}`, {
        name: f.name.value, manufacturer: f.manufacturer.value, year, clearEmpty: true,
        hidden: !f.shown.checked, favorite: f.favorite.checked, noCapture: !f.capture.checked,
      }));
      if (!ok) return false;
      for (const box of f.querySelectorAll('input[name=pl]')) {
        const p = S.library.playlists.find(x => x.id === box.value);
        const has = p.games.includes(g.id);
        if (box.checked === has) continue;
        const games = box.checked ? [...p.games, g.id] : p.games.filter(x => x !== g.id);
        await attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, games }));
      }
      toast('Saved');
      return true;
    });
}

// Lists and playlists -------------------------------------------------

function renderLists() {
  const lib = S.library;
  if (!lib) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const open = S.openPlaylist && lib.playlists.find(p => p.id === S.openPlaylist);
  if (open) return renderPlaylist(open);
  main.innerHTML = `
    <h2>Lists</h2>
    <p class="muted small">Each list is a kind of game with its own way to start it. Hidden lists stay here but leave the wheel.</p>
    ${lib.lists.map(l => `
      <div class="card">
        <div class="row"><div class="grow"><div class="title">${esc(l.name)}</div><div class="muted small">${l.count} games</div></div></div>
        <label class="switch"><span>On the wheel</span><input type="checkbox" data-listhide="${esc(l.id)}" ${l.hidden ? '' : 'checked'}></label>
        <label class="switch"><span>Capture screens of games without pictures</span><input type="checkbox" data-listcapture="${esc(l.id)}" ${l.capture ? 'checked' : ''}></label>
      </div>`).join('')}
    <h2>Playlists</h2>
    ${lib.playlists.length ? '' : '<p class="muted">No playlists yet.</p>'}
    ${lib.playlists.map(p => `
      <div class="card row" data-action="openPlaylist" data-id="${esc(p.id)}" style="cursor:pointer">
        <div class="grow"><div class="title">${esc(p.name)}</div>
        <div class="muted small">${p.tag ? `games tagged “${esc(p.tag)}”` : `${p.games.length} games`} · ${p.list ? esc(listName(p.list)) : 'all lists'}</div></div>
        <span class="muted">›</span>
      </div>`).join('')}
    <button class="btn primary" data-action="newPlaylist">New playlist</button>`;
  for (const box of main.querySelectorAll('[data-listhide]'))
    box.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(box.dataset.listhide)}`, { hidden: !box.checked })).then(ok => ok || renderLists());
  for (const box of main.querySelectorAll('[data-listcapture]'))
    box.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(box.dataset.listcapture)}`, { capture: box.checked }));
}

function renderPlaylist(p) {
  const games = p.games.map(game).filter(Boolean);
  main.innerHTML = `
    <button class="btn small" data-action="closePlaylist">‹ Lists</button>
    <h2>${esc(p.name)}</h2>
    <p class="muted small">${p.list ? esc(listName(p.list)) : 'All lists'} · ${games.length} games. Add games from the game page (Games → a game → Playlists).</p>
    <div class="row wrap"><button class="btn" data-action="renamePlaylist">Rename</button><button class="btn danger" data-action="deletePlaylist">Delete</button></div>
    <ul class="games">${games.map(g => `
      <li class="game" data-game="${esc(g.id)}">${thumb(g)}<div class="grow"><div class="name">${esc(g.name)}</div><div class="sub">${esc(listName(g.list))}</div></div>
      <button class="btn small" data-action="removeFromPlaylist" data-id="${esc(g.id)}">Remove</button></li>`).join('')}</ul>`;
}

function playlistForm(p) {
  const lists = S.library.lists;
  return `
    <h2>${p ? 'Rename playlist' : 'New playlist'}</h2>
    <label class="field"><span>Name</span><input type="text" name="name" value="${esc(p?.name)}" required maxlength="60"></label>
    <label class="field"><span>Shown</span><select name="list">
      <option value="">With all lists</option>${lists.map(l => `<option value="${esc(l.id)}" ${p?.list === l.id ? 'selected' : ''}>Under ${esc(l.name)}</option>`).join('')}</select></label>
    <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`;
}

const actions = {
  openPlaylist: t => { S.openPlaylist = t.dataset.id; renderLists(); },
  closePlaylist: () => { S.openPlaylist = null; renderLists(); },
  newPlaylist: () => openDialog(playlistForm(null), async () => {
    const f = $('#dialog-body');
    let id;
    const ok = await attempt(async () => { id = (await api('POST', '/api/playlists', { name: f.name.value, list: f.list.value || null, games: [] })).id; }, 'Playlist made');
    if (ok) { S.openPlaylist = id; await load('library'); renderLists(); }
    return ok;
  }),
  renamePlaylist: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    openDialog(playlistForm(p), () => {
      const f = $('#dialog-body');
      return attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, name: f.name.value, list: f.list.value || null }), 'Saved');
    });
  },
  deletePlaylist: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    confirmDialog(`Delete the playlist “${p.name}”?`, 'The games stay; only the playlist goes.', 'Delete', async () => {
      const ok = await attempt(() => api('DELETE', `/api/playlists/${encodeURIComponent(p.id)}`), 'Playlist deleted');
      if (ok) { S.openPlaylist = null; }
      return ok;
    }, true);
  },
  removeFromPlaylist: t => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, games: p.games.filter(x => x !== t.dataset.id) }));
  },
  showAgain: t => attempt(() => api('POST', `/api/games/${encodeURIComponent(t.dataset.id)}/show-again`), 'Back on the wheel'),
  recheck: async t => { t.disabled = true; t.textContent = 'Checking…'; await attempt(async () => { S.problems = await api('POST', '/api/health'); }, 'Health check done'); render(); },
  closeGame: () => attempt(() => api('POST', '/api/actions/close-game'), 'Asked the game to close'),
  restartMultiball: () => confirmDialog('Restart Multiball?', 'The wheel goes away for a few seconds. A running game is closed first.', 'Restart Multiball',
    () => attempt(() => api('POST', '/api/actions/restart-multiball'), 'Multiball is restarting')),
  restartPc: () => confirmDialog('Restart the cabinet?', 'A running game is closed first. The companion comes back once the cabinet is up.', 'Restart',
    () => attempt(() => api('POST', '/api/actions/restart'), 'The cabinet is restarting'), true),
  shutdown: () => confirmDialog('Shut down the cabinet?', 'A running game is closed first. You need to turn it on again by hand.', 'Shut down',
    () => attempt(() => api('POST', '/api/actions/shutdown'), 'The cabinet is shutting down'), true),
  pairAnother: async () => {
    let r;
    if (!await attempt(async () => { r = await api('POST', '/api/devices/pair'); })) return;
    openDialog(`<h2>Pair another device</h2>
      <p>On the other phone or computer, open <b>${esc(location.origin)}</b> and type this code (also showing on the cabinet):</p>
      <div class="code">${esc(r.code.slice(0, 3))} ${esc(r.code.slice(3))}</div>
      <p class="muted small center">Works once, until ${new Date(r.expires).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}.</p>
      <div class="buttons"><button class="btn primary" value="cancel">Done</button></div>`, async () => true);
  },
  removeDevice: t => {
    const d = S.devices.find(x => x.id === t.dataset.id);
    confirmDialog(`Remove ${d.name}?`, d.current ? 'This device will need a new code to manage the cabinet again.' : 'It will need a new code to manage the cabinet again.', 'Remove', async () => {
      const ok = await attempt(() => api(d.current ? 'POST' : 'DELETE', d.current ? '/api/logout' : `/api/devices/${encodeURIComponent(d.id)}`), `${d.name} removed`);
      if (ok && d.current) { S.me = { paired: false }; socket?.close(); renderPair(); }
      return ok;
    }, true);
  },
  renameDevice: t => {
    const d = S.devices.find(x => x.id === t.dataset.id);
    openDialog(`<h2>Rename device</h2><label class="field"><span>Name</span><input type="text" name="name" value="${esc(d.name)}" maxlength="60" required></label>
      <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
      () => attempt(() => api('PATCH', `/api/devices/${encodeURIComponent(d.id)}`, { name: $('#dialog-body').name.value })));
  },
};

function confirmDialog(title, text, yes, run, danger = false) {
  openDialog(`<h2>${esc(title)}</h2><p class="muted">${esc(text)}</p>
    <div class="buttons"><button class="btn" value="cancel">Cancel</button><button class="btn ${danger ? 'danger' : 'primary'}" value="yes">${esc(yes)}</button></div>`, run);
}

// Problems -------------------------------------------------------------

let seenSent = false;
function renderProblems() {
  const p = S.problems;
  if (!p) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const items = p.problems;
  main.innerHTML = `
    <h2>Problems</h2>
    ${items.length ? '' : '<div class="card"><div class="title">Nothing needs you.</div><p class="muted small">Games that fail, missing screens or devices and other trouble show up here.</p></div>'}
    ${items.map(x => `
      <div class="card problem ${x.kind === 'repaired' ? 'repaired' : ''} ${x.seen ? '' : 'new'}">
        <div class="title">${esc(x.kind === 'repaired' ? `Repaired: ${x.title}` : x.title)}</div>
        <div class="muted small">${esc(x.detail)}${x.at ? ` · ${new Date(x.at).toLocaleString()}` : ''}</div>
        ${x.gameId ? `<div style="margin-top:10px"><button class="btn small" data-action="showAgain" data-id="${esc(x.gameId)}">Show on the wheel again</button></div>` : ''}
      </div>`).join('')}
    <h3>Health check</h3>
    <div class="card">
      <div class="row"><div class="grow muted small">Last checked ${p.healthAt ? new Date(p.healthAt).toLocaleString() : 'never'}</div>
      <button class="btn small" data-action="recheck">Check again</button></div>
      ${p.health.map(h => `<div class="health-row"><span class="dot ${h.status}"></span><div><b>${esc(h.area)}</b> <span class="muted">${esc(h.message)}</span></div></div>`).join('')}
    </div>`;
  if (items.some(x => !x.seen) && !seenSent) {
    seenSent = true;
    setTimeout(() => api('POST', '/api/problems/seen').catch(() => {}).finally(() => (seenSent = false)), 1500);
  }
}

// Cabinet ---------------------------------------------------------------

function renderCabinet() {
  const s = S.status;
  if (!s) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  if (!S.devices) { load('devices').then(render).catch(() => {}); }
  const state = s.state === 'wheel' ? 'On the wheel'
    : s.state === 'starting' ? `Starting ${s.game?.name ?? 'a game'}…`
    : `Playing ${s.game?.name ?? 'a game'}`;
  main.innerHTML = `
    <div class="card">
      <div class="big-state">${esc(state)}</div>
      <div class="muted small">${s.gameSince && s.state !== 'wheel' ? `since ${new Date(s.gameSince).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}` : `${s.games} games on the wheel`}
      ${s.pendingAction ? ` · ${esc(s.pendingAction.replace('-', ' '))} once the game has closed` : ''}</div>
    </div>
    <div class="actions">
      <button class="btn" data-action="closeGame" ${s.state === 'wheel' ? 'disabled' : ''}>Back to the wheel</button>
      <button class="btn" data-action="restartMultiball">Restart Multiball</button>
      <button class="btn danger" data-action="restartPc" ${s.powerActions ? '' : 'disabled title="Turned off in the settings"'}>Restart cabinet</button>
      <button class="btn danger" data-action="shutdown" ${s.powerActions ? '' : 'disabled title="Turned off in the settings"'}>Shut down</button>
    </div>
    <h3>About</h3>
    <div class="card"><dl class="kv">
      <dt>Cabinet</dt><dd>${esc(s.cabinet)}</dd>
      <dt>Multiball</dt><dd>${esc(s.version)}</dd>
      <dt>Address</dt><dd>${esc(s.address)}</dd>
      <dt>Running since</dt><dd>${new Date(s.startedAt).toLocaleString()}</dd>
      <dt>Games</dt><dd>${s.games} on the wheel in ${s.lists} lists</dd>
    </dl>
    <p style="margin-bottom:0"><a class="btn" href="/api/report" download>Download a report</a></p></div>
    <h3>Paired devices</h3>
    <div class="card">
      ${(S.devices || []).map(d => `
        <div class="row" style="padding:8px 0;border-top:1px solid var(--line)">
          <div class="grow"><div class="title">${esc(d.name)}${d.current ? ' <span class="tag ok">this device</span>' : ''}</div>
          <div class="muted small">paired ${new Date(d.created).toLocaleDateString()}${d.lastSeen ? `, last used ${new Date(d.lastSeen).toLocaleString()}` : ''}</div></div>
          <button class="btn small" data-action="renameDevice" data-id="${esc(d.id)}">Rename</button>
          <button class="btn small danger" data-action="removeDevice" data-id="${esc(d.id)}">Remove</button>
        </div>`).join('')}
      <p style="margin-bottom:0"><button class="btn primary" data-action="pairAnother">Pair another device</button></p>
    </div>`;
}

// ---------------------------------------------------------------- start

document.querySelector('#tabs').addEventListener('click', e => {
  const b = e.target.closest('button[data-tab]');
  if (!b) return;
  S.tab = b.dataset.tab;
  history.replaceState(null, '', '#' + S.tab);
  if (S.tab !== 'lists') S.openPlaylist = null;
  render();
  window.scrollTo(0, 0);
});
window.addEventListener('hashchange', () => { S.tab = location.hash.slice(1) || 'games'; render(); });
if (!viewNeeds[S.tab]) S.tab = 'games';

async function start() {
  try { S.me = await (await fetch('/api/me', { credentials: 'same-origin' })).json(); }
  catch { main.innerHTML = '<p class="muted center">The cabinet is not answering. Is it on?</p>'; setTimeout(start, 5000); return; }
  if (!S.me.paired) return renderPair();
  render();
  connect();
}
start();
