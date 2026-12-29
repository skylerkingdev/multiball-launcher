// Multiball companion: one page, its views (Tables, Playlists, Games, Problems, Cabinet, and PinBot where it is installed), live over a WebSocket.
// Plain modules, no build step: the cabinet serves these files as they are.

import { upload, size } from './upload.js';

const $ = (sel, el = document) => el.querySelector(sel);
const main = $('#main');
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const icons = {
  star: '<svg class="fill" viewBox="0 0 24 24"><path d="m12 3.5 2.6 5.3 5.9.9-4.3 4.1 1 5.8-5.2-2.7-5.2 2.7 1-5.8-4.3-4.1 5.9-.9z"/></svg>',
  eye: '<svg viewBox="0 0 24 24"><path d="M2 12s3.6-7 10-7 10 7 10 7-3.6 7-10 7S2 12 2 12z"/><circle cx="12" cy="12" r="3"/></svg>',
  eyeOff: '<svg viewBox="0 0 24 24"><path d="M3 3l18 18M10.6 5.1A10 10 0 0 1 12 5c6.4 0 10 7 10 7a17 17 0 0 1-3.3 4.2M6.6 6.6C3.8 8.4 2 12 2 12s3.6 7 10 7c1.9 0 3.5-.6 4.9-1.4M9.9 9.9a3 3 0 0 0 4.2 4.2"/></svg>',
};

const S = {
  tab: /^#pair=/.test(location.hash) ? 'games' : location.hash.slice(1) || 'games',
  me: null, status: null, library: null, problems: null, devices: null,
  list: localStorage.getItem('mb.list') || '', search: '', filter: 'all', openPlaylist: null,
  add: null, files: null, archive: null, newer: new Map(), newerAsked: null,
  // The cabinet's QR code links here with the pairing code: pair at once, then drop it from the address.
  pairCode: location.hash.match(/^#pair=(\d{6})$/)?.[1] ?? null,
};
if (/^#pair=/.test(location.hash)) history.replaceState(null, '', location.pathname);

// ---------------------------------------------------------------- server

async function api(method, path, body) {
  // no-store: answers describe this PC right now (what is installed, what is running), never a cached copy.
  const opt = { method, headers: { 'X-Multiball': '1' }, credentials: 'same-origin', cache: 'no-store' };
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
  status: async () => { S.status = await api('GET', '/api/status'); $('#version').textContent = S.status.version; },
  library: async () => (S.library = await api('GET', '/api/library')),
  problems: async () => (S.problems = await api('GET', '/api/problems')),
  devices: async () => (S.devices = await api('GET', '/api/devices')),
  archive: async () => (S.archive = await api('GET', '/api/archive')),
  update: async () => (S.update = await api('GET', '/api/update')),
  pictures: async () => (S.pictures = await api('GET', '/api/pictures')),
  controls: async () => (S.controls = await api('GET', '/api/controls')),
  screens: async () => (S.screens = await api('GET', '/api/screens')),
  competitions: async () => (S.competitions = await api('GET', '/api/competitions')),
};

async function load(...what) {
  await Promise.all(what.map(w => loaders[w]()));
  updateBadge();
}

// ---------------------------------------------------------------- live updates

let socket, retry = 1000, offlineTimer;
/** The banner shows after a few seconds without the cabinet (a quick Multiball restart or update does not flash it). */
function setOnline(on) {
  const show = v => { $('#offline').hidden = !v; document.body.classList.toggle('offline', v); };
  if (on) { clearTimeout(offlineTimer); offlineTimer = null; show(false); }
  else if (!offlineTimer) offlineTimer = setTimeout(() => show(true), 4000); // started once per outage, not per retry
}
function connect() {
  const conn = $('#conn');
  socket = new WebSocket(`${location.protocol === 'https:' ? 'wss' : 'ws'}://${location.host}/api/live`);
  socket.onopen = () => { conn.className = 'conn on'; conn.title = 'Live'; retry = 1000; setOnline(true); refreshAll(); };
  socket.onmessage = async ev => {
    const msg = JSON.parse(ev.data);
    if (!msg.changed) return;
    if (msg.changed.includes('library')) S.pictures = S.found = S.newerAsked = null; // worked out again when shown
    const wanted = msg.changed.filter(k => k in loaders && (k !== 'devices' || S.devices) && (k !== 'archive' || S.archive) && (k !== 'update' || S.update) && (k !== 'controls' || S.controls) && (k !== 'screens' || S.screens));
    try { await load(...wanted); } catch { return; }
    if (S.tab === 'games' && (S.add || S.files)) {
      // These views hold typed values and uploads in progress: update their live parts only.
      if (S.add && wanted.includes('status')) updateTrial();
      if (S.files && wanted.includes('library') && !dialogOpen()) renderFiles();
      return;
    }
    if (wanted.some(k => viewNeeds[S.tab].includes(k)) && !dialogOpen()) render();
  };
  socket.onclose = () => {
    conn.className = 'conn off'; conn.title = 'Not connected: retrying';
    setOnline(false);
    if (S.me?.paired) setTimeout(connect, retry);
    retry = Math.min(retry * 2, 5000);
  };
}
const viewNeeds = { games: ['library'], playlists: ['library'], lists: ['library'], pinbot: [], problems: ['problems'], cabinet: ['status', 'devices', 'archive', 'update', 'controls', 'screens'] };
async function refreshAll() { await attempt(() => load('status', 'library', 'problems', 'competitions')); render(); }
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

function renderPair(code = '') {
  $('#tabs').hidden = true;
  main.innerHTML = `
  <div class="pair card">
    <h2>Pair this device</h2>
    <p class="muted">Pairing lets this ${esc(guessName().toLowerCase())} manage the cabinet. It is done once.</p>
    <p>1. Show a code on the cabinet: hold <b>Exit</b> on the cabinet, choose <b>Pair a phone or computer</b>, or press:</p>
    <button class="btn" id="req">Show a code on the cabinet</button>
    <p>2. Type the code shown on the cabinet:</p>
    <form id="pairform">
      <input class="codein" id="code" inputmode="numeric" autocomplete="one-time-code" maxlength="7" placeholder="000000" value="${esc(code)}" required>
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
  $('#tabs [data-tab=pinbot]').hidden = !S.competitions?.pinBot;
  if (S.tab === 'pinbot' && S.competitions && !S.competitions.pinBot) S.tab = 'games';
  for (const b of document.querySelectorAll('#tabs button')) b.classList.toggle('active', b.dataset.tab === S.tab);
  ({ games: renderGames, playlists: renderPlaylists, lists: renderLists, pinbot: renderPinBot, problems: renderProblems, cabinet: renderCabinet })[S.tab]();
}

function updateBadge() {
  const n = S.status?.unseen ?? 0;
  const b = $('#badge');
  b.hidden = n === 0;
  b.textContent = n;
}

/** Whether the cabinet takes this table's pictures by itself: its game has capture on and the table did not opt out. */
function autoCapture(g) { return !g.noCapture && !!S.library?.lists.find(l => l.id === g.list)?.capture; }

function listName(id) { return S.library?.lists.find(l => l.id === id)?.name ?? id; }

function thumb(g, w = 160) {
  const initials = g.name.replace(/^The /i, '').split(/\s+/).slice(0, 2).map(s => s[0]).join('').toUpperCase();
  return `<div class="thumb">${g.hasPicture ? `<img loading="lazy" src="/api/media/${encodeURIComponent(g.id)}/Playfield?w=${w}" alt="">` : esc(initials)}</div>`;
}

// Games --------------------------------------------------------------

function renderGames() {
  const lib = S.library;
  if (!lib) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  if (S.add) return renderAdd();
  if (S.files) return renderFiles();
  if (!lib.games.length) return renderNoTables();
  if (S.list && !lib.lists.some(l => l.id === S.list)) S.list = '';
  if (!S.newerAsked) loadNewer();
  const newer = S.newer;
  if (S.filter === 'newer' && !newer.size) S.filter = 'all';
  const q = S.search.trim().toLowerCase();
  const games = lib.games.filter(g =>
    (!S.list || g.list === S.list) &&
    (S.filter === 'all' ? !g.missing : S.filter === 'fav' ? g.favorite : S.filter === 'hidden' ? (g.hidden || g.autoHidden) : S.filter === 'newer' ? newer.has(g.id) : g.missing) &&
    (!q || g.name.toLowerCase().includes(q) || (g.manufacturer || '').toLowerCase().includes(q) || String(g.year || '').includes(q)));
  const chip = (id, name, n) => `<button class="chip ${S.list === id ? 'active' : ''}" data-list="${esc(id)}">${esc(name)}<b>${n}</b></button>`;
  const fchip = (id, name) => `<button class="chip ${S.filter === id ? 'active' : ''}" data-filter="${id}">${name}</button>`;
  main.innerHTML = `
    <div class="chips">${chip('', 'All games', lib.games.filter(g => !g.missing).length)}${lib.lists.map(l => chip(l.id, l.name, l.count)).join('')}</div>
    <div class="toolbar"><input type="search" id="search" placeholder="Search tables" value="${esc(S.search)}">${lib.lists.some(l => l.canAdd) ? '<button class="btn primary" data-action="addGame">Add a table</button>' : ''}</div>
    <div class="chips">${fchip('all', 'All')}${fchip('fav', 'Favorites')}${fchip('hidden', 'Hidden')}${lib.games.some(g => g.missing) ? fchip('missing', 'Missing files') : ''}${newer.size ? fchip('newer', `Maybe newer<b>${newer.size}</b>`) : ''}</div>
    ${S.filter === 'newer' ? '<p class="muted small">The Virtual Pinball Spreadsheet lists a higher version than the file gives. Authors do not always change the number in the file, so you may have it already: open a table and say so.</p>' : ''}
    <p class="muted small">${games.length} table${games.length === 1 ? '' : 's'}</p>
    <ul class="games">${games.map(g => `
      <li class="game ${g.hidden || g.autoHidden || g.missing ? 'dim' : ''}" data-game="${esc(g.id)}">
        ${thumb(g)}
        <div class="grow">
          <div class="name">${esc(g.name)}</div>
          <div class="sub">${[g.manufacturer, g.year, S.list ? null : listName(g.list), g.plays ? `${g.plays} play${g.plays === 1 ? '' : 's'}` : null].filter(Boolean).map(esc).join(' · ')}</div>
          <div>${g.new ? '<span class="tag ok">new</span>' : ''}${g.autoHidden ? '<span class="tag bad">hidden after failing</span>' : ''}${g.hidden ? '<span class="tag">hidden</span>' : ''}${g.missing ? '<span class="tag warn">file missing</span>' : ''}${newer.has(g.id) ? `<span class="tag warn">maybe newer: ${esc(newer.get(g.id).version)}</span>` : ''}</div>
        </div>
        <button class="icon-btn ${g.favorite ? 'on' : ''}" data-fav="${esc(g.id)}" title="Favorite" aria-label="Favorite">${icons.star}</button>
        <button class="icon-btn" data-hide="${esc(g.id)}" title="${g.hidden ? 'Show on the wheel' : 'Hide from the wheel'}" aria-label="Hide">${g.hidden ? icons.eyeOff : icons.eye}</button>
      </li>`).join('')}</ul>`;
  const search = $('#search');
  search.oninput = () => { S.search = search.value; const pos = search.selectionStart; renderGames(); const s = $('#search'); s.focus(); s.setSelectionRange(pos, pos); };
}

/** Which tables may have a newer version: asked for once the tables are on the page, as it can take a moment. */
async function loadNewer() {
  const mine = S.newerAsked = {};
  const list = await api('GET', '/api/newer').catch(() => []);
  if (S.newerAsked !== mine) return; // the library changed meanwhile: asked again
  const before = JSON.stringify([...S.newer.values()]);
  S.newer = new Map(list.map(n => [n.id, n]));
  if (JSON.stringify(list) !== before && S.tab === 'games' && !S.add && !S.files && !dialogOpen()) renderGames();
}

// A library without tables (a new cabinet): instead of an empty list, the games found on this PC and the way to add them.
function renderNoTables() {
  const lib = S.library;
  if (!S.found) {
    main.innerHTML = '<p class="muted center">Looking for games on this PC…</p>';
    api('GET', '/api/profiles').catch(() => []).then(p => {
      S.found = p;
      if (S.tab === 'games' && !S.add && !S.files && S.library && !S.library.games.length) renderGames();
    });
    return;
  }
  const found = S.found.filter(p => p.found && !p.usedBy.length);
  const where = p => p.fields.filter(f => f.default && f.kind !== 'text').slice(0, 1).map(f => ` ${esc(f.label)}: ${esc(f.default)}`).join('');
  main.innerHTML = `
    <h2>No tables yet</h2>
    ${lib.lists.length ? `<p class="muted">${lib.lists.map(l => esc(l.name)).join(', ')} ${lib.lists.length === 1 ? 'is' : 'are'} set up, but without tables so far.</p>
      ${lib.lists.some(l => l.canAdd) ? '<p><button class="btn primary" data-action="addGame">Add a table</button></p>' : ''}` : ''}
    ${found.length
      ? `<p>${found.length === 1 ? 'This game was' : 'These games were'} found on this PC. Add ${found.length === 1 ? 'it' : 'them'} to see ${found.length === 1 ? 'its' : 'their'} tables on the cabinet.</p>
        ${found.map(p => `
        <div class="card"><div class="row"><div class="grow"><div class="title">${esc(p.name)}</div>
          <div class="muted small">${p.tablesIn ? `${p.tables} table${p.tables === 1 ? '' : 's'} in ${esc(p.tablesIn)}.` : p.tables ? `${p.tables} tables.` : ''}${where(p)}</div></div>
          <button class="btn ${found.length > 1 ? '' : 'primary'}" data-action="addFound" data-id="${esc(p.id)}">Add</button></div></div>`).join('')}
        ${found.length > 1 ? `<p><button class="btn primary" data-action="addAllFound">Add all ${found.length}</button></p>` : ''}`
      : `<p class="muted">${lib.lists.length ? 'No other game was found on this PC.' : 'No pinball game was found on this PC by itself.'}</p>`}
    <p class="muted small">A game that was not found, or any other program, is added by telling where it is.</p>
    <button class="btn" data-action="addFromProfile">${found.length || lib.lists.length ? 'Add another game' : 'Add a game'}</button>`;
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

/** A game's launch setup: a new game set up by hand (list null), or an existing game's (s from /api/lists/{id}/setup). */
function setupDialog(list, s) {
  const kind = s.folder ? 'folder' : list && s.entries && s.entries.includes('\n') ? 'list' : list && s.entries && s.entries.trim() !== list.name ? 'list' : 'one';
  openDialog(`<h2>${list ? `${esc(list.name)}: how it starts` : 'Set up a game'}</h2>
    <p class="muted small">${list
      ? (list.profile ? 'It follows a profile: after a change here it keeps your setup, and offers the profile\u2019s again on its card.' : 'Its program, and where its entries come from.')
      : 'For anything Multiball Launcher has no profile for.'} Tip: in File Explorer, Shift + right-click a program and choose Copy as path.</p>
    ${list ? '' : `<label class="field"><span>Name on the cabinet</span><input type="text" name="name" value="${esc(s.name)}" maxlength="60" required></label>`}
    <label class="field"><span>Program to start</span><input type="text" name="target" value="${esc(s.target ?? '')}" placeholder="D:\\Arcade\\Frontend.exe" required></label>
    <label class="field"><span>Its entries</span><select name="kind">
      <option value="one" ${kind === 'one' ? 'selected' : ''}>Just the program (one entry on the wheel)</option>
      <option value="folder" ${kind === 'folder' ? 'selected' : ''}>Every file in a folder (ROMs, tables)</option>
      <option value="list" ${kind === 'list' ? 'selected' : ''}>A list I type in</option></select></label>
    <div id="custom-folder" hidden>
      <label class="field"><span>Folder</span><input type="text" name="folder" value="${esc(s.folder ?? '')}" placeholder="D:\\Roms"></label>
      <label class="field"><span>Files</span><input type="text" name="pattern" value="${esc(s.pattern ?? '*.*')}" placeholder="*.zip"></label>
    </div>
    <div id="custom-list" hidden>
      <label class="field"><span>Entries, one a line: Name, or Name = value</span><textarea name="entries" rows="6" placeholder="Galaga = galaga&#10;Pac-Man = pacman">${esc(s.entries ?? '')}</textarea></label>
      ${list ? '<p class="muted small">New lines are added; a changed value is saved. To remove an entry, use Remove on its page.</p>' : ''}
    </div>
    <label class="field"><span>Arguments</span><input type="text" name="arguments" value="${esc(s.arguments ?? '')}" placeholder="leave empty if it needs none"></label>
    <p class="muted small" id="custom-args"></p>
    <details ${list && (s.workingDirectory || s.watchProcess || s.startTimeout !== 60) ? 'open' : ''}><summary class="small">More</summary>
      <label class="field"><span>Start in folder</span><input type="text" name="workdir" value="${esc(s.workingDirectory ?? '')}" placeholder="the program's folder"></label>
      <label class="field"><span>Process to watch (when the program hands off to another, as a launcher does)</span><input type="text" name="watch" value="${esc(s.watchProcess ?? '')}" placeholder="game.exe"></label>
      <label class="field"><span>Seconds to wait for it to start</span><input type="number" name="timeout" value="${s.startTimeout ?? 60}" min="5" max="600"></label>
      ${list ? '' : '<label class="switch"><span>Take pictures of its screens the first time each entry is played</span><input type="checkbox" name="capture"></label>'}
    </details>
    <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">${list ? 'Save' : 'Add'}</button></div>`,
    () => {
      const f = $('#dialog-body'), k = f.kind.value;
      const body = {
        target: f.target.value, arguments: f.arguments.value, workingDirectory: f.workdir.value,
        watchProcess: f.watch.value, startTimeout: Number(f.timeout.value) || 60,
        folder: k === 'folder' ? f.folder.value : null, pattern: k === 'folder' ? f.pattern.value : null,
        entries: k === 'list' ? f.entries.value : null,
      };
      if (list) return attempt(() => api('PUT', `/api/lists/${encodeURIComponent(list.id)}/setup`, body), 'Saved');
      return attempt(() => api('POST', '/api/games/custom', { ...body, name: f.name.value, capture: f.capture.checked }), 'Added: it is on the cabinet now');
    });
  const f = $('#dialog-body');
  const hint = { one: 'The arguments start it as it is.', folder: 'Use {File} for the file\u2019s full path, {FileName} for its name without the extension. Example: "{File}"', list: 'Use {Value} for the entry\u2019s value, {Name} for its name. Example: --game {Value}' };
  const show = () => {
    $('#custom-folder').hidden = f.kind.value !== 'folder';
    $('#custom-list').hidden = f.kind.value !== 'list';
    $('#custom-args').textContent = hint[f.kind.value];
  };
  f.kind.onchange = show;
  show();
}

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

// Programs that run alongside games (a list's, or one game's own): started before the game and closed after it,
// unless they were already running or are set to keep running. forGame: { listName, listHelpers } for a game.
function helpersDialog(title, helpers, forGame, save) {
  const rows = [...(helpers || []), { name: '', target: '', arguments: '', closeTarget: '', closeArguments: '', keepRunning: false }];
  const row = (h, i) => `
    <div class="card" data-helper="${i}">
      <label class="field"><span>Name</span><input type="text" name="name" value="${esc(h.name)}" placeholder="e.g. Lights and feedback"></label>
      <label class="field"><span>Program</span><input type="text" name="target" value="${esc(h.target)}" placeholder="C:\\Tools\\tool.exe"></label>
      <label class="field"><span>Arguments</span><input type="text" name="arguments" value="${esc(h.arguments)}"></label>
      <label class="switch"><span>Keep it running after the table</span><input type="checkbox" name="keepRunning" ${h.keepRunning ? 'checked' : ''}></label>
      <details ${h.closeTarget ? 'open' : ''}><summary class="muted small">How to close it (optional)</summary>
        <p class="muted small">Without a close command its windows are asked to close, and it is ended if it doesn't.</p>
        <label class="field"><span>Close command</span><input type="text" name="closeTarget" value="${esc(h.closeTarget)}"></label>
        <label class="field"><span>Its arguments</span><input type="text" name="closeArguments" value="${esc(h.closeArguments)}"></label></details>
      ${i < rows.length - 1 ? '<p class="muted small" style="margin:0">Clear the program to remove it.</p>' : '<p class="muted small" style="margin:0">Fill in to add a program.</p>'}
    </div>`;
  openDialog(`
    <h2>${esc(title)}</h2>
    <p class="muted small">Started before the table and closed after it. A program that was already running is left alone. Placeholders like {Name} work in the program and arguments.</p>
    ${forGame ? `<label class="field"><span>This table runs</span><select name="mode">
      <option value="list" ${helpers ? '' : 'selected'}>The same as ${esc(forGame.listName)} (${forGame.listHelpers.length ? forGame.listHelpers.map(h => esc(h.name)).join(', ') : 'nothing'})</option>
      <option value="own" ${helpers ? 'selected' : ''}>Its own programs, below (none if empty)</option></select></label>` : ''}
    ${rows.map(row).join('')}
    <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
    () => {
      const f = $('#dialog-body');
      if (forGame && f.mode.value === 'list') return save(null);
      const list = [...f.querySelectorAll('[data-helper]')].map(c => {
        const v = n => c.querySelector(`[name=${n}]`);
        return { name: v('name').value, target: v('target').value, arguments: v('arguments').value,
          closeTarget: v('closeTarget').value || null, closeArguments: v('closeArguments').value, keepRunning: v('keepRunning').checked, closeTimeout: 5 };
      }).filter(h => h.target.trim());
      return save(list);
    });
}

// "About this table": what the installed file says it is, next to its game's tables on the Virtual Pinball Spreadsheet.
function aboutTable({ installed: i, game, have }) {
  const day = d => new Date(d).toLocaleDateString();
  const table = t => `
    <div class="card">
      <div class="row wrap"><b class="grow">${t.version ? `Version ${esc(t.version)}` : 'No version given'}${t.installed ? ' <span class="tag ok">Installed</span>' : ''}</b>
        ${t.url ? `<a class="btn small" href="${esc(t.url)}" target="_blank" rel="noopener">Open</a>` : ''}</div>
      <div class="muted small">${t.updated ? `Updated ${day(t.updated)}` : ''}${t.shared && !t.installed ? `${t.updated ? ' · ' : ''}${t.shared} author${t.shared === 1 ? '' : 's'} in common with yours` : ''}</div>
      ${t.comment ? `<div class="small">${esc(t.comment)}</div>` : ''}
      <div class="small">${esc(t.authors.join(', '))}</div>
      <div>${t.features.map(f => `<span class="tag">${esc(f)}</span>`).join('')}</div>
    </div>`;
  const n = game?.newer;
  return `
    ${!n ? '' : have ? `<p class="muted small">Version ${esc(n.version)} is listed, and you said you have it. <button class="btn small" type="button" data-have="">Not after all</button></p>` : `
    <div class="card">
      <b>Maybe newer: version ${esc(n.version)}</b>
      <div class="small">Yours says ${esc(n.yours)}.${n.updated && new Date(n.updated) < new Date(i.fileChanged) ? ' Your file is newer than this entry, so you may have it already.' : ''}</div>
      <div class="row wrap">${n.url ? `<a class="btn small" href="${esc(n.url)}" target="_blank" rel="noopener">Open its page</a>` : ''}
        <button class="btn small" type="button" data-have="${esc(n.version)}">I have this one</button></div>
    </div>`}
    <div class="card">
      <b>Installed: ${i.version ? `version ${esc(i.version)}` : 'the file gives no version'}</b>
      ${i.name ? `<div class="small">${esc(i.name)}</div>` : ''}
      ${i.authors ? `<div class="small">${esc(i.authors)}</div>` : ''}
      <div class="muted small">${i.released ? `Released ${esc(i.released)} · ` : ''}file changed ${day(i.fileChanged)}</div>
      ${i.backglass || i.backglassAuthor ? `<div class="muted small">Backglass: ${esc(i.backglass || 'no name')}${i.backglassAuthor ? `, by ${esc(i.backglassAuthor)}` : ''}</div>` : ''}
    </div>
    ${game ? `<p class="small">On the <a href="${esc(game.url)}" target="_blank" rel="noopener">Virtual Pinball Spreadsheet</a>: ${esc(game.title)}.
      ${game.tables.some(t => t.installed) ? '' : `<span class="muted">Yours is not listed for certain. ${game.tables[0].shared ? 'The closest by author come first.' : 'The newest come first.'}</span>`}</p>
      ${game.tables.slice(0, 4).map(table).join('')}
      ${game.tables.length > 4 ? `<details><summary class="muted small">${game.tables.length - 4} more</summary>${game.tables.slice(4).map(table).join('')}</details>` : ''}` : ''}`;
}

function openGame(g) {
  const lib = S.library;
  const playlists = lib.playlists.filter(p => !p.list || p.list === g.list);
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
      <label class="switch"><span>Pictures from the table (taken when played, if its game has capture on)</span><input type="checkbox" name="capture" ${g.noCapture ? '' : 'checked'}></label>
      <label class="field"><span>Take them this many seconds after the table has loaded (empty: ${g.listCaptureDelay}, its game's)</span><input type="number" name="captureDelay" min="1" max="120" step="1" value="${g.captureDelay ?? ''}" placeholder="${g.listCaptureDelay}"></label>
      <label class="switch"><span>In “${esc(lib.wheel.allLabel)}” (off: only in the playlists it is in)</span><input type="checkbox" name="inAll" ${g.playlistsOnly ? '' : 'checked'}></label>
    </div>
    ${/\.vpx$/i.test(g.file ?? '') ? '<details id="about"><summary>About this table: version and authors</summary><p class="muted small">Looking it up…</p></details>' : ''}
    <h3>Pictures</h3>
    <div class="pics">${['Playfield', 'Backglass', 'ScoreDisplay'].map(t => `
      <div class="pic"><img src="/api/media/${encodeURIComponent(g.id)}/${t}?w=240&v=${Date.now()}" alt="" onerror="this.style.visibility='hidden'">
        <span>${t === 'ScoreDisplay' ? 'Score display' : t}</span><button class="btn small" value="retake:${t}" formnovalidate>Reset</button></div>`).join('')}</div>
    <p class="muted small">${autoCapture(g)
      ? 'Taken from the table when it is played, or by holding the Take pictures button during play. Reset removes one; a new one is taken next play.'
      : 'Taken by holding the Take pictures button during play (automatic pictures are off for this table or its game). Reset removes one; the table shows its plain look until you take a new one.'}</p>
    ${g.autoHidden ? `<p class="tag bad">Hidden after failing: see Problems</p>` : ''}
    ${playlists.length ? `<h3>Playlists</h3><div class="card">${playlists.map(p => `
      <label class="switch"><span>${esc(p.name)}${p.readOnly ? ` <span class="muted small">(${p.source === 'profile' ? 'comes with the game' : 'from a file in the tables folder'})</span>` : ''}</span><input type="checkbox" name="pl" value="${esc(p.id)}" ${p.games.includes(g.id) ? 'checked' : ''} ${p.readOnly ? 'disabled' : ''}></label>`).join('')}</div>` : ''}
    ${g.file ? `<div class="row wrap"><button class="btn small" value="files" formnovalidate>Files</button><button class="btn small" value="addfiles" formnovalidate>Add files</button>
      <button class="btn small" value="test" formnovalidate>Test launch</button><button class="btn small danger" value="remove" formnovalidate>Remove table</button></div>` : ''}
    <div class="row wrap"><span class="muted small grow">Also runs: ${(g.helpers ?? lib.lists.find(l => l.id === g.list)?.helpers ?? []).map(h => esc(h.name)).join(', ') || 'nothing'}${g.helpers ? '' : ' (from its game)'}</span>
      <button class="btn small" value="helpers" formnovalidate>Programs</button></div>
    <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
    async how => {
      if (how === 'helpers') {
        const l = lib.lists.find(x => x.id === g.list);
        setTimeout(() => helpersDialog(`Programs that run with ${g.name}`, g.helpers, { listName: l?.name ?? 'its game', listHelpers: l?.helpers ?? [] },
          helpers => attempt(() => api('PATCH', `/api/games/${encodeURIComponent(g.id)}`, helpers ? { helpers } : { useListHelpers: true }), 'Saved')));
        return true;
      }
      if (how === 'files') { S.files = { id: g.id }; return true; }
      if (how === 'addfiles') { S.add = newAdd(g.list, g.id); return true; }
      if (how === 'test') { S.add = { ...newAdd(g.list, g.id), done: { gameId: g.id, name: g.name } }; startTest(g.id); return true; }
      if (how === 'remove') { removeGame(g); return false; }
      if (how.startsWith('retake:')) {
        const type = how.slice(7);
        if (await attempt(() => api('DELETE', `/api/media/${encodeURIComponent(g.id)}/${type}`), autoCapture(g) ? 'Reset; a new one is taken next play' : 'Reset; take a new one with the Take pictures button'))
          $('#dialog-body').querySelector(`button[value="retake:${type}"]`).parentElement.querySelector('img').style.visibility = 'hidden';
        return false;
      }
      const f = $('#dialog-body');
      const year = f.year.value ? parseInt(f.year.value, 10) : null;
      const ok = await attempt(() => api('PATCH', `/api/games/${encodeURIComponent(g.id)}`, {
        name: f.name.value, manufacturer: f.manufacturer.value, year, clearEmpty: true,
        hidden: !f.shown.checked, favorite: f.favorite.checked, noCapture: !f.capture.checked, captureDelay: f.captureDelay.value ? +f.captureDelay.value : 0, playlistsOnly: !f.inAll.checked,
      }));
      if (!ok) return false;
      for (const box of f.querySelectorAll('input[name=pl]')) {
        const p = S.library.playlists.find(x => x.id === box.value);
        const has = p.games.includes(g.id);
        if (box.checked === has || p.readOnly) continue;
        const games = box.checked ? [...p.games, g.id] : p.games.filter(x => x !== g.id);
        await attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, games }));
      }
      toast('Saved');
      return true;
    });
  const about = $('#about');
  const look = async () => {
    let html;
    try { html = aboutTable(await api('GET', `/api/games/${encodeURIComponent(g.id)}/about`)); }
    catch (e) { html = `<p class="muted small">This could not be read: ${esc(e.message)}</p>`; delete about.dataset.asked; }
    about.querySelector('summary').nextElementSibling.outerHTML = `<div>${html}</div>`;
  };
  about?.addEventListener('toggle', () => { // looked up when it is opened, not for every table you edit
    if (!about.open || about.dataset.asked) return;
    about.dataset.asked = '1';
    look();
  });
  about?.addEventListener('click', async e => {
    const b = e.target.closest('[data-have]');
    if (!b) return;
    b.disabled = true;
    if (await attempt(() => api('PUT', `/api/games/${encodeURIComponent(g.id)}/have`, { version: b.dataset.have || null }))) {
      loadNewer();
      await look();
    } else b.disabled = false;
  });
  if (S.filter === 'newer' && about) about.open = true;
}

// Lists (the games) ----------------------------------------------------

function renderLists() {
  const lib = S.library;
  if (!lib) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const w = lib.wheel;
  const shown = lib.lists.filter(l => !l.hidden);
  main.innerHTML = `
    <h2>On the cabinet</h2>
    <div class="card" id="wheelcard">

      <label class="field"><span>Menus</span><select name="menus">
        <option value="levels" ${w.menus === 'levels' ? 'selected' : ''}>Game → its playlists → tables</option>
        <option value="single" ${w.menus === 'single' ? 'selected' : ''}>One menu with games and playlists</option></select></label>
      <label class="field"><span>A game's own entry among its playlists is called</span><input type="text" name="allLabel" value="${esc(w.allLabel)}" maxlength="40"></label>
      <label class="switch"><span>Favorites in each game</span><input type="checkbox" name="favorites" ${w.favorites ? 'checked' : ''}></label>
      <label class="switch"><span>Recently played in each game</span><input type="checkbox" name="recentlyPlayed" ${w.recentlyPlayed ? 'checked' : ''}></label>
      <label class="switch"><span>Most played in each game</span><input type="checkbox" name="mostPlayed" ${w.mostPlayed ? 'checked' : ''}></label>
      <label class="field"><span>After a restart, start on</span><select name="startOn">
        <option value="last" ${w.startOn === 'last' ? 'selected' : ''}>The wheel used last</option>
        <option value="top" ${w.startOn === 'top' ? 'selected' : ''}>The first menu</option></select></label>
      <p class="muted small" style="margin-bottom:0">A game with nothing but its own entry opens its tables directly. Order games with the arrows below, and playlists on the Playlists page.</p>
    </div>
    <h2>Games</h2>
    <p class="muted small">Each game (VPX, Pinball FX…) has its own tables and its own way to start them. Hidden games stay here but leave the wheel.</p>
    ${lib.lists.map((l, i) => `
      <div class="card">
        <div class="row"><div class="grow"><div class="title">${esc(l.name)}</div><div class="muted small">${l.count} tables</div></div>
          <button class="icon-btn" data-action="moveList" data-id="${esc(l.id)}" data-dir="-1" ${i === 0 ? 'disabled' : ''} aria-label="Move up">↑</button>
          <button class="icon-btn" data-action="moveList" data-id="${esc(l.id)}" data-dir="1" ${i === lib.lists.length - 1 ? 'disabled' : ''} aria-label="Move down">↓</button>
          <button class="btn small" data-action="renameList" data-id="${esc(l.id)}">Rename</button></div>
        <label class="switch"><span>On the wheel</span><input type="checkbox" data-listhide="${esc(l.id)}" ${l.hidden ? '' : 'checked'}></label>
        <label class="switch"><span>Capture screens of tables without pictures</span><input type="checkbox" data-listcapture="${esc(l.id)}" ${l.capture ? 'checked' : ''}></label>
        <label class="switch"><span>In attract mode</span><input type="checkbox" data-listattract="${esc(l.id)}" ${l.inAttract ? 'checked' : ''}></label>
        <div class="row"><div class="grow muted small">Also runs: ${l.helpers.length ? l.helpers.map(h => esc(h.name)).join(', ') : 'nothing'}</div>
          <button class="btn small" data-action="listHelpers" data-id="${esc(l.id)}">Programs</button></div>
        <div class="row"><div class="grow muted small">Its program, and where its tables come from</div>
          <button class="btn small" data-action="editSetup" data-id="${esc(l.id)}">How it starts</button>
          <button class="btn small danger" data-action="removeList" data-id="${esc(l.id)}">Remove</button></div>
        <div class="row"><div class="grow muted small">${l.profile
            ? `Follows the ${esc(l.profileName ?? l.profile)} profile${l.profileName ? '' : ' (not on this cabinet)'}: new tables arrive by themselves`
            : 'Follows no profile'}</div>
          <button class="btn small" data-action="linkProfile" data-id="${esc(l.id)}">Profile</button></div>
        ${l.profile ? `<label class="field"><span>Tables a profile update brings</span><select data-listnew="${esc(l.id)}">
            <option value="show" ${l.newTables !== 'hide' ? 'selected' : ''}>Show them on the wheel</option>
            <option value="hide" ${l.newTables === 'hide' ? 'selected' : ''}>Hide them until I turn them on</option></select></label>` : ''}
        ${l.profileDiffers ? `<div class="row"><div class="grow muted small">Its launch setup is not the profile's current one (changed here, or the profile changed since).</div>
          <button class="btn small" data-action="useProfileSetup" data-id="${esc(l.id)}">Use the profile's</button></div>` : ''}
        ${l.canAdd ? `<details><summary class="muted small">Where added files go (${l.placement.length} rule${l.placement.length === 1 ? '' : 's'})</summary>
          ${l.placement.map((r, i) => `<div class="row rule"><code class="grow">${esc(r.pattern)}</code><span class="muted small grow">${r.target ? esc(placeName(r.target)) : 'left out'}${r.ifExists ? ` (when there is a ${esc(placeName(r.ifExists))})` : ''}</span>
            <button class="icon-btn" data-action="deleteRule" data-list="${esc(l.id)}" data-i="${i}" aria-label="Remove rule">×</button></div>`).join('')}
          <button class="btn small" data-action="addRule" data-list="${esc(l.id)}">Add a rule</button></details>` : ''}
      </div>`).join('')}
    <button class="btn" data-action="addFromProfile">Add a game</button>`;
  for (const box of main.querySelectorAll('[data-listhide]'))
    box.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(box.dataset.listhide)}`, { hidden: !box.checked })).then(ok => ok || renderLists());
  const wc = $('#wheelcard');
  wc.onchange = () => {
    const v = n => wc.querySelector(`[name=${n}]`);
    attempt(() => api('PUT', '/api/wheel', {
      menus: v('menus').value, allLabel: v('allLabel').value, startOn: v('startOn').value,
      favorites: v('favorites').checked, recentlyPlayed: v('recentlyPlayed').checked, mostPlayed: v('mostPlayed').checked,
    }), 'The cabinet is updated');
  };
  for (const box of main.querySelectorAll('[data-listattract]'))
    box.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(box.dataset.listattract)}`, { inAttract: box.checked }), 'The cabinet is updated');
  for (const sel of main.querySelectorAll('[data-listnew]'))
    sel.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(sel.dataset.listnew)}`, { newTables: sel.value }), 'Saved');
  for (const box of main.querySelectorAll('[data-listcapture]'))
    box.onchange = () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(box.dataset.listcapture)}`, { capture: box.checked }));
}

// Playlists -------------------------------------------------------------

function renderPlaylists() {
  const lib = S.library;
  if (!lib) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const open = S.openPlaylist && lib.playlists.find(p => p.id === S.openPlaylist);
  if (open) return renderPlaylist(open);
  main.innerHTML = `
    <h2>Playlists</h2>
    ${lib.playlists.length ? '' : '<p class="muted">No playlists yet.</p>'}
    ${[...lib.lists.map(l => l.id), null].map(listId => {
      const group = lib.playlists.filter(p => (p.list || null) === listId);
      if (!group.length) return '';
      return `<h3>${listId ? esc(listName(listId)) : 'Across games'}</h3>` + group.map((p, i) => `
      <div class="card row" data-action="openPlaylist" data-id="${esc(p.id)}" style="cursor:pointer">
        <div class="grow"><div class="title">${esc(p.name)}</div>
        <div class="muted small">${p.color ? `<span class="swatch" style="background:${esc(p.color)}"></span>` : ''}${p.games.length} tables${p.startHere ? ' · Starts here' : ''}${p.off ? ' · Off' : ''}${p.source === 'profile' ? ' · Comes with the game' : p.readOnly ? ' · From the tables folder' : ''}</div></div>
        <button class="icon-btn" data-action="movePlaylist" data-id="${esc(p.id)}" data-dir="-1" ${i === 0 ? 'disabled' : ''} aria-label="Move up">↑</button>
        <button class="icon-btn" data-action="movePlaylist" data-id="${esc(p.id)}" data-dir="1" ${i === group.length - 1 ? 'disabled' : ''} aria-label="Move down">↓</button>
      </div>`).join('');
    }).join('')}
    <div class="row wrap"><button class="btn primary" data-action="newPlaylist">New playlist</button>
      <button class="btn" data-action="importPlaylist">Import a playlist</button></div>`;
}

function renderPlaylist(p) {
  const games = p.games.map(game).filter(Boolean);
  main.innerHTML = `
    <button class="btn small" data-action="closePlaylist">‹ Playlists</button>
    <h2>${esc(p.name)}</h2>
    ${p.source === 'profile'
      ? `<p class="muted small">${esc(listName(p.list))} · ${games.length} tables. This playlist comes with the game. Its name and tables are kept up to date with the game's table list, so they cannot be changed here; it holds the tables this cabinet has. Settings says how it shows on this cabinet. To change its tables, make a copy. If you delete it, it does not come back.</p>
    <div class="row wrap"><button class="btn" data-action="renamePlaylist">Settings</button><button class="btn" data-action="copyPlaylist">Make a copy</button><button class="btn" data-action="exportPlaylist">Export</button><button class="btn danger" data-action="deletePlaylist">Delete</button></div>`
      : p.readOnly
      ? `<p class="muted small">${p.list ? esc(listName(p.list)) : 'All games'} · ${games.length} tables. This playlist comes from a file in the tables folder${p.file ? ` (${esc(p.file)})` : ''}. Its name and tables follow that file, so they cannot be changed here; tables this cabinet does not have are left out. Settings says how it shows on this cabinet. To change its tables, make a copy.</p>
    <div class="row wrap"><button class="btn" data-action="renamePlaylist">Settings</button><button class="btn" data-action="copyPlaylist">Make a copy</button><button class="btn" data-action="exportPlaylist">Export</button></div>`
      : `<p class="muted small">${p.list ? esc(listName(p.list)) : 'All games'} · ${games.length} tables. Picked from all tables: add tables from the table page (Tables → a table → Playlists).</p>
    <div class="row wrap"><button class="btn" data-action="renamePlaylist">Settings</button><button class="btn" data-action="exportPlaylist">Export</button>${S.library.lists.find(l => l.id === p.list)?.canAdd ? '<button class="btn" data-action="savePlaylistToFolder">Save to the tables folder</button>' : ''}<button class="btn danger" data-action="deletePlaylist">Delete</button></div>
    ${p.file ? `<p class="muted small">Saved to the tables folder as ${esc(p.file)}. Other cabinets that share the folder show it as a playlist. After changing the playlist, save it again to update the file.</p>` : ''}`}
    <ul class="games">${games.map(g => `
      <li class="game" data-game="${esc(g.id)}">${thumb(g)}<div class="grow"><div class="name">${esc(g.name)}</div><div class="sub">${esc(listName(g.list))}</div></div>
      ${p.readOnly ? '' : `<button class="btn small" data-action="removeFromPlaylist" data-id="${esc(g.id)}">Remove</button>`}</li>`).join('')}</ul>`;
}

function playlistForm(p) {
  const lists = S.library.lists;
  return `
    <h2>${p ? 'Playlist settings' : 'New playlist'}</h2>
    ${p?.readOnly ? `<p class="muted small">${p.source === 'profile' ? 'Its name comes with the game.' : 'Its name and its game come from the file in the tables folder.'}</p>` : ''}
    <label class="field"><span>Name</span><input type="text" name="name" value="${esc(p?.name)}" required maxlength="60" ${p?.readOnly ? 'disabled' : ''}></label>
    <label class="field"><span>Shown</span><select name="list" ${p?.readOnly ? 'disabled' : ''}>
      <option value="">With all games</option>${lists.map(l => `<option value="${esc(l.id)}" ${p?.list === l.id ? 'selected' : ''}>Under ${esc(l.name)}</option>`).join('')}</select></label>
    <label class="switch"><span>On the cabinet (off: kept here with its tables, but not in the cabinet's menus or attract mode)</span><input type="checkbox" name="shown" ${p?.off ? '' : 'checked'}></label>
    <label class="switch"><span>Own color on the cabinet (off: near black, like the rest)</span><input type="checkbox" name="colored" ${p?.color ? 'checked' : ''}></label>
    <label class="switch"><span>In attract mode (adds its tables to those of the games with attract mode on)</span><input type="checkbox" name="attract" ${p?.inAttract === true ? 'checked' : ''}></label>
    <label class="switch"><span>Start here when this game opens (off on all of a game's playlists: All games; not for a playlist shown with all games)</span><input type="checkbox" name="startHere" ${p?.startHere ? 'checked' : ''}></label>
    <label class="field"><span>Color</span><input type="color" name="color" value="${esc(p?.color || '#d06090')}"></label>
   <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`;
}

function moveIn(ids, id, dir) {
  const i = ids.indexOf(id), j = i + dir;
  if (i < 0 || j < 0 || j >= ids.length) return ids;
  [ids[i], ids[j]] = [ids[j], ids[i]];
  return ids;
}

const actions = {
  moveList: t => attempt(() => api('POST', '/api/order/lists', moveIn(S.library.lists.map(l => l.id), t.dataset.id, +t.dataset.dir))),
  movePlaylist: t => {
    // Moves within the playlists of the same list: swap with the neighbour in that group.
    const all = S.library.playlists, p = all.find(x => x.id === t.dataset.id);
    const group = all.filter(x => (x.list || null) === (p.list || null)).map(x => x.id);
    const moved = moveIn(group.slice(), p.id, +t.dataset.dir);
    let k = 0;
    const order = all.map(x => (x.list || null) === (p.list || null) ? moved[k++] : x.id);
    return attempt(() => api('POST', '/api/order/playlists', order));
  },
  listHelpers: t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    helpersDialog(`Programs that run with ${l.name}`, l.helpers, null,
      helpers => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(l.id)}`, { helpers }), 'Saved'));
  },
  renameList: t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    openDialog(`<h2>Rename game</h2><label class="field"><span>Name on the cabinet</span><input type="text" name="name" value="${esc(l.name)}" maxlength="60" required></label>
      <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
      () => attempt(() => api('PATCH', `/api/lists/${encodeURIComponent(l.id)}`, { name: $('#dialog-body').name.value }), 'Renamed'));
  },
  openPlaylist: t => { S.openPlaylist = t.dataset.id; renderPlaylists(); },
  closePlaylist: () => { S.openPlaylist = null; renderPlaylists(); },
  newPlaylist: () => openDialog(playlistForm(null), async () => {
    const f = $('#dialog-body');
    let id;
    const ok = await attempt(async () => { id = (await api('POST', '/api/playlists', { name: f.name.value, list: f.list.value || null, color: f.colored.checked ? f.color.value : null, inAttract: f.attract.checked ? true : null, startHere: f.startHere.checked, off: !f.shown.checked, games: [] })).id; }, 'Playlist made');
    if (ok) { S.openPlaylist = id; await load('library'); renderPlaylists(); }
    return ok;
  }),
  renamePlaylist: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    openDialog(playlistForm(p), () => {
      const f = $('#dialog-body');
      return attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, name: p.readOnly ? p.name : f.name.value, list: p.readOnly ? p.list : f.list.value || null, color: f.colored.checked ? f.color.value : null , inAttract: f.attract.checked ? true : null, startHere: f.startHere.checked, off: !f.shown.checked }), 'Saved');
    });
  },
  // The playlist's file goes into its game's tables folder: cabinets that share the folder show it as a playlist.
  savePlaylistToFolder: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    attempt(async () => {
      const r = await api('POST', `/api/playlists/${encodeURIComponent(p.id)}/save-to-folder`);
      toast(`Saved as ${r.path}`);
    });
  },
  // A playlist from a file cannot be changed; its copy is this cabinet's own.
  copyPlaylist: async () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    let r;
    if (!await attempt(async () => { r = await api('POST', `/api/playlists/${encodeURIComponent(p.id)}/copy`); }, 'Copied: this one is yours to change')) return;
    await load('library');
    S.openPlaylist = r.id;
    renderPlaylists();
  },
  // A playlist as a file for another cabinet: its tables by name, maker, year and file name, matched there on import.
  exportPlaylist: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    attempt(async () => {
      const file = await api('GET', `/api/playlists/${encodeURIComponent(p.id)}/export`);
      const url = URL.createObjectURL(new Blob([JSON.stringify(file, null, 2)], { type: 'application/json' }));
      const a = document.createElement('a');
      a.href = url;
      a.download = `${p.name.replace(/[\\/:*?"<>|]+/g, '-')}.multiball-playlist.json`;
      document.body.append(a);
      a.click();
      a.remove();
      setTimeout(() => URL.revokeObjectURL(url), 10000);
    }, 'Exported: import the file in the companion of the other cabinet');
  },
  importPlaylist: () => {
    const input = document.createElement('input');
    input.type = 'file';
    input.accept = '.json,application/json';
    input.onchange = async () => {
      const f = input.files?.[0];
      if (!f) return;
      let file;
      try { file = JSON.parse(await f.text()); } catch { toast('This is not a Multiball Launcher playlist file.', true); return; }
      let r;
      if (!await attempt(async () => { r = await api('POST', '/api/playlists/import', file); })) return;
      await load('library');
      S.openPlaylist = r.id;
      renderPlaylists();
      const total = r.matched + r.missing.length;
      if (!r.missing.length) { toast(`Imported ${r.name}: all ${total} tables`); return; }
      openDialog(`<h2>Imported ${esc(r.name)}</h2>
        <p class="muted">${r.matched} of ${total} tables are on this cabinet and in the playlist. These are not here, so they were left out:</p>
        <ul class="small">${r.missing.map(n => `<li>${esc(n)}</li>`).join('')}</ul>
        <p class="muted small">Add them to this cabinet, then add them to the playlist from their table page (or import the file again).</p>
        <div class="buttons"><button class="btn primary" value="ok">OK</button></div>`, () => true);
    };
    input.click();
  },
  deletePlaylist: () => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    confirmDialog(`Delete the playlist “${p.name}”?`, p.source === 'profile' ? 'The games stay; only the playlist goes. It came with the game and does not come back. To keep it but not show it, turn it off under Settings instead.' : p.file ? `The games stay; only the playlist goes. Its file in the tables folder (${p.file}) stays too, and shows here as a playlist from that file; remove the file as well to have it gone everywhere.` : 'The games stay; only the playlist goes.', 'Delete', async () => {
      const ok = await attempt(() => api('DELETE', `/api/playlists/${encodeURIComponent(p.id)}`), 'Playlist deleted');
      if (ok) { S.openPlaylist = null; }
      return ok;
    }, true);
  },
  removeFromPlaylist: t => {
    const p = S.library.playlists.find(x => x.id === S.openPlaylist);
    attempt(() => api('PUT', `/api/playlists/${encodeURIComponent(p.id)}`, { ...p, games: p.games.filter(x => x !== t.dataset.id) }));
  },
  // Games whose file is gone: look at them (the Games page's Missing files filter), or take them out of the library.
  showMissing: t => { S.tab = 'games'; S.list = t.dataset.id; S.filter = 'missing'; S.search = ''; history.replaceState(null, '', '#games'); render(); window.scrollTo(0, 0); },
  removeMissing: async t => {
    if (!S.library) await attempt(() => load('library'));
    const recheck = () => attempt(async () => { S.problems = await api('POST', '/api/health'); });
    const gone = (S.library?.games || []).filter(g => g.list === t.dataset.id && g.missing);
    if (!gone.length) { await recheck(); return render(); }
    const names = gone.slice(0, 8).map(g => g.name).join(', ') + (gone.length > 8 ? ` and ${gone.length - 8} more` : '');
    confirmDialog(`Remove ${gone.length} table${gone.length === 1 ? '' : 's'} from the library?`,
      `Their files are not in the tables folder any more: ${names}. They leave the library, and their pictures go to the archive (Cabinet → Archive). Other files of theirs that are still there, a ROM for example, stay where they are.`, 'Remove',
      async () => {
        let done = 0;
        for (const g of gone) { if (!await attempt(() => api('DELETE', `/api/games/${encodeURIComponent(g.id)}?missing=true`))) break; done++; }
        if (done) toast(`${done} table${done === 1 ? '' : 's'} removed`);
        await recheck();
        return true; // closes the dialog, which draws the page again
      }, true);
  },
  showAgain: t => attempt(() => api('POST', `/api/games/${encodeURIComponent(t.dataset.id)}/show-again`), 'Back on the wheel'),
  recheck: async t => { t.disabled = true; t.textContent = 'Checking…'; await attempt(async () => { S.problems = await api('POST', '/api/health'); }, 'Health check done'); render(); },
  closeGame: () => attempt(() => api('POST', '/api/actions/close-game'), 'Asked the game to close'),
  pictureRun: t => {
    const sel = $('#picture-scope'), p = S.pictures?.find(x => x.id === sel?.value);
    if (!p) return;
    const all = t.dataset.all === '1', n = all ? p.tables : p.missing;
    confirmDialog(all ? 'Retake all pictures?' : 'Take missing pictures?',
      `${p.name}: ${n} tables, about ${Math.max(1, Math.round(n * 45 / 60))} minutes. Each table starts on the cabinet, its pictures are taken, and it closes again.${all ? ' Old pictures are replaced as each table comes up.' : ''}`,
      'Start', () => attempt(() => api('POST', '/api/pictures/run', { scope: p.id, all }), 'Picture run started'));
  },
  addFromProfile: async () => {
    let profiles;
    try { profiles = await api('GET', '/api/profiles'); } catch (e) { toast(e.message, true); return; }
    const pick = profiles.find(p => p.found && !p.usedBy.length) ?? profiles[0];
    const fieldsHtml = p => (p?.fields ?? []).map(f => `<label class="field"><span>${esc(f.label)}${f.from ? ` <span class="muted small">(${esc(f.from)})</span>` : ''}</span><input type="text" name="f:${esc(f.id)}" value="${esc(f.default)}"></label>`).join('');
    const about = p => p ? `${esc(p.description)}${p.tablesIn ? ` ${p.tables} table${p.tables === 1 ? '' : 's'} in ${esc(p.tablesIn)} now.` : p.tables ? ` ${p.tables} tables.` : ''}${p.found ? ' Found on this cabinet.' : ' Not found on this cabinet (check the paths below).'}${p.usedBy.length ? ` Already used by ${p.usedBy.map(esc).join(', ')}.` : ''}` : '';
    const several = profiles.filter(p => p.found && !p.usedBy.length);
    openDialog(`<h2>Add a game</h2>
      ${several.length > 1 ? `<div class="card"><div class="row"><div class="grow muted small">Found on this PC: ${several.map(p => esc(p.name)).join(', ')}.</div>
        <button class="btn primary" value="all" formnovalidate>Add all ${several.length}</button></div></div>
        <p class="muted small">Or add one, and check where it was found:</p>` : ''}
      <label class="field"><span>Profile</span><select name="profile">
        ${profiles.map(p => `<option value="${esc(p.id)}" ${p === pick ? 'selected' : ''}>${esc(p.name)}${p.found ? '' : ' (not found here)'}</option>`).join('')}
        <option value="">Something else (set it up by hand)</option></select></label>
      <p class="muted small" id="profile-about">${about(pick)}</p>
      <label class="field"><span>Name on the cabinet</span><input type="text" name="name" value="${esc(pick?.name)}" maxlength="60"></label>
      <div id="profile-fields">${fieldsHtml(pick)}</div>
      <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="add">Add</button></div>`,
      async which => {
        const f = $('#dialog-body');
        if (which === 'all') {
          let r;
          if (!await attempt(async () => { r = await api('POST', '/api/profiles/add-found'); })) return false;
          toast(r.added.length ? `Added: ${r.added.join(', ')}` : 'Nothing new was found', !r.added.length);
          return true;
        }
        if (!f.profile.value) { setTimeout(() => actions.addCustom(f.name.value), 0); return true; }
        const fields = {};
        for (const i of f.querySelectorAll('input[name^="f:"]')) fields[i.name.slice(2)] = i.value;
        return attempt(() => api('POST', '/api/profiles/add', { profile: f.profile.value, name: f.name.value, fields }), 'Added: it is on the cabinet now');
      });
    const f = $('#dialog-body');
    f.profile.onchange = () => {
      const p = profiles.find(x => x.id === f.profile.value);
      $('#profile-about').innerHTML = p ? about(p) : 'Any program or emulator: an arcade frontend, another pinball game, a friend&rsquo;s app. Choose Add to set up how it starts.';
      $('#profile-fields').innerHTML = fieldsHtml(p);
      f.name.value = p?.name ?? '';
    };
  },
  // A game found on this PC, added as it was found (the same as Add a game with nothing changed).
  addFound: async t => {
    t.disabled = true;
    if (!await attempt(() => api('POST', '/api/profiles/add', { profile: t.dataset.id, name: '', fields: {} }), 'Added: it is on the cabinet now')) t.disabled = false;
  },
  // Every game found on this PC and not yet added, each as it was found.
  addAllFound: async t => {
    t.disabled = true;
    let r;
    if (!await attempt(async () => { r = await api('POST', '/api/profiles/add-found'); })) { t.disabled = false; return; }
    toast(r.added.length ? `Added: ${r.added.join(', ')}` : 'Nothing new was found', !r.added.length);
  },
  addCustom: name => setupDialog(null, { name: name ?? '', startTimeout: 60, pattern: '*.*' }),
  removeList: t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    confirmDialog(`Remove ${l.name}?`, `${l.name} and its ${l.count} tables leave Multiball Launcher, with its own playlists. No files are deleted: the program, its tables and ROMs stay where they are, and you can add it again with Add a game.`,
      'Remove', () => attempt(() => api('DELETE', `/api/lists/${encodeURIComponent(l.id)}`), `${l.name} removed`), true);
  },
  editSetup: async t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    let s;
    try { s = await api('GET', `/api/lists/${encodeURIComponent(l.id)}/setup`); } catch (e) { toast(e.message, true); return; }
    setupDialog(l, s);
  },
  linkProfile: async t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    let profiles;
    try { profiles = await api('GET', '/api/profiles'); } catch (e) { toast(e.message, true); return; }
    const current = profiles.find(p => p.id === l.profile);
    const value = (p, f) => p === current && l.profileFields && f.id in l.profileFields ? l.profileFields[f.id] : f.default;
    const fieldsHtml = p => (p?.fields ?? []).map(f => `<label class="field"><span>${esc(f.label)}${f.from && value(p, f) === f.default ? ` <span class="muted small">(${esc(f.from)})</span>` : ''}</span><input type="text" name="f:${esc(f.id)}" value="${esc(value(p, f))}"></label>`).join('');
    openDialog(`<h2>${esc(l.name)}: profile</h2>
      <p class="muted small">A game that follows a profile gets the tables added to it when the profile is updated, and its launch setup and the rules for where added files go too, as long as you have not changed them here. Your own changes to tables are never touched.</p>
      <label class="field"><span>Profile</span><select name="profile"><option value="">None</option>
        ${profiles.map(p => `<option value="${esc(p.id)}" ${p === current ? 'selected' : ''}>${esc(p.name)}</option>`).join('')}</select></label>
      <div id="profile-fields">${fieldsHtml(current)}</div>
      <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
      () => {
        const f = $('#dialog-body');
        const fields = {};
        for (const i of f.querySelectorAll('input[name^="f:"]')) fields[i.name.slice(2)] = i.value;
        return attempt(() => api('POST', `/api/lists/${encodeURIComponent(l.id)}/profile`, { profile: f.profile.value || null, fields }), 'Saved');
      });
    const f = $('#dialog-body');
    f.profile.onchange = () => { $('#profile-fields').innerHTML = fieldsHtml(profiles.find(x => x.id === f.profile.value)); };
  },
  useProfileSetup: t => {
    const l = S.library.lists.find(x => x.id === t.dataset.id);
    confirmDialog(`Use the ${l.profileName}'s launch setup?`, `${l.name} starts its tables the way the profile says from now on, and follows the profile's later changes. Any change you made to how it starts is replaced.`,
      'Use it', () => attempt(() => api('POST', `/api/lists/${encodeURIComponent(l.id)}/profile/setup`), 'Saved'));
  },
  learnControl: t => attempt(() => api('POST', `/api/controls/${encodeURIComponent(t.dataset.button)}/learn`), 'Press the key or button on the cabinet now'),
  removeControl: t => attempt(() => api('DELETE', `/api/controls/${encodeURIComponent(t.dataset.button)}?input=${encodeURIComponent(t.dataset.input)}`), 'Removed'),
  resetControls: () => confirmDialog('Back to the original controls?', 'The original keys and gamepad buttons come back; keys and buttons you added are forgotten.', 'Go back',
    () => attempt(() => api('POST', '/api/controls/reset'), 'Controls are back to the original ones')),
  rememberScreens: () => attempt(() => api('POST', '/api/screens/remember'), 'Remembered: these resolutions and refresh rates are kept'),
  identifyScreens: () => attempt(() => api('POST', '/api/screens/identify'), 'Each screen shows its name for a few seconds'),
  findScreens: () => confirmDialog('Find the screens again?', 'The biggest screen becomes the playfield, then the backglass, then the score display. Multiball Launcher restarts.', 'Find them again',
    () => attempt(() => api('POST', '/api/screens/find'), 'Restarting with the screens found again')),
  pictureStop: () => attempt(() => api('POST', '/api/pictures/stop'), 'Stopping after this table'),
  restartMultiball: () => confirmDialog('Restart Multiball Launcher?', 'The wheel goes away for a few seconds. A running game is closed first.', 'Restart Multiball Launcher',
    () => attempt(() => api('POST', '/api/actions/restart-multiball'), 'Multiball Launcher is restarting')),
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
  setRing: t => attempt(async () => { await api('PUT', '/api/update', { ring: t.dataset.ring }); await load('update'); render(); }),
  checkUpdates: () => attempt(async () => { S.update = await api('POST', '/api/update/check'); render(); setTimeout(() => load('update').then(render).catch(() => {}), 4000); }),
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

// Adding games and files -------------------------------------------------
// Files upload as soon as they are chosen; once all are on the cabinet it says where each will go (the list's rules),
// asks about files no rule covers, and places them when told to. Then the game can be test launched.

const placeName = t => t === '{GameFolder}' ? "The table's folder" : t.replace('{GameFolder}', "table's folder").replace('{Rom}', '<ROM>');

function newAdd(list, gameId = null) {
  const lists = S.library.lists.filter(l => l.canAdd);
  return { list: list || lists[0]?.id, gameId, files: [], plan: null, form: {}, busy: false, done: null, error: null };
}

function renderAdd() {
  const a = S.add;
  const g = a.gameId ? game(a.gameId) : null;
  const lists = S.library.lists.filter(l => l.canAdd);
  const uploading = a.files.some(f => f.state !== 'ready' && f.state !== 'failed');
  main.innerHTML = `
    <button class="btn small" data-action="closeAdd">‹ Tables</button>
    <h2>${g ? `Add files to ${esc(g.name)}` : 'Add a table'}</h2>
    ${a.done ? '' : `
    ${g ? '' : `<label class="field"><span>Game</span><select id="addlist">${lists.map(l => `<option value="${esc(l.id)}" ${l.id === a.list ? 'selected' : ''}>${esc(l.name)}</option>`).join('')}</select></label>`}
    <label class="drop" id="drop">
      <input type="file" id="pick" multiple hidden>
      <b>Choose files</b> or drop them here
      <span class="muted small">${g ? 'New versions replace the old ones (kept in the archive).' : 'The table file and its extras: backglass, ROM, a zip with all of them…'} Big files are fine: a dropped connection carries on where it stopped.</span>
    </label>
    <ul class="uploads">${a.files.map((f, i) => `
      <li><div class="grow"><div class="name">${esc(f.file.name)}</div>
        <div class="bar ${f.state}"><i style="width:${f.size ? Math.round(100 * f.sent / f.size) : 100}%"></i></div>
        <div class="muted small">${esc(f.state === 'ready' ? `${size(f.size)} · on the cabinet` : f.state === 'failed' ? f.error : `${size(f.sent)} of ${size(f.size)}${f.note ? ` · ${f.note}` : ''}`)}</div></div>
        <button class="icon-btn" data-action="dropUpload" data-i="${i}" aria-label="Remove">×</button></li>`).join('')}</ul>
    ${pendingNote()}
    <div id="plan">${a.plan ? planHtml(a.plan) : uploading ? '<p class="muted small">Waiting for the uploads to finish…</p>' : ''}</div>`}
    ${a.done ? doneHtml() : ''}`;
  const pick = $('#pick'), drop = $('#drop');
  if (pick) {
    pick.onchange = () => { addFiles([...pick.files]); pick.value = ''; };
    drop.ondragover = e => { e.preventDefault(); drop.classList.add('over'); };
    drop.ondragleave = () => drop.classList.remove('over');
    drop.ondrop = e => { e.preventDefault(); drop.classList.remove('over'); addFiles([...e.dataTransfer.files]); };
  }
  const sel = $('#addlist');
  if (sel) sel.onchange = () => { a.list = sel.value; a.plan = null; replan(); };
  for (const el of main.querySelectorAll('[data-form]')) el.oninput = el.onchange = () => { a.form[el.dataset.form] = el.value; if (el.dataset.form === 'rom' || el.dataset.form === 'parent') replanSoon(); };
  for (const el of main.querySelectorAll('[data-keepold]')) el.onchange = () => { a.keepOldTable = !el.checked; replanSoon(); };
  for (const el of main.querySelectorAll('[data-newpics]')) el.onchange = () => { a.newPictures = el.checked; replanSoon(); };
  for (const el of main.querySelectorAll('[data-place]')) el.onchange = () => placeUnknown(el);
}

function pendingNote() {
  // Uploads the cabinet holds but this page lost (a reload): the same file chosen again continues them.
  const mine = new Set(S.add.files.map(f => f.id).filter(Boolean));
  const left = (S.add.pending || []).filter(u => u.state === 'uploading' && !mine.has(u.id));
  const ready = (S.add.pending || []).filter(u => u.state === 'ready' && !mine.has(u.id));
  return (left.length ? `<p class="muted small">Unfinished on the cabinet: ${left.map(u => `${esc(u.name)} (${Math.round(100 * u.received / Math.max(1, u.size))}%)`).join(', ')}. Choose the same file again to carry on.</p>` : '')
    + (ready.length ? `<div class="card"><div class="muted small">Already uploaded, not placed yet:</div>${ready.map(u => `
      <div class="row rule"><span class="grow">${esc(u.name)} <span class="muted small">${size(u.size)}</span></span>
      <button class="btn small" data-action="useUpload" data-id="${esc(u.id)}">Use</button><button class="icon-btn" data-action="forgetUpload" data-id="${esc(u.id)}" aria-label="Delete">×</button></div>`).join('')}</div>` : '');
}

function planHtml(p) {
  const a = S.add;
  if (p.error && !p.items.length) return `<p class="tag bad">${esc(p.error)}</p>`;
  const v = k => a.form[k] ?? p[k] ?? '';
  return `
    ${p.isNew ? `
    <h3>The table</h3>
    <label class="field"><span>Name</span><input type="text" data-form="name" value="${esc(v('name'))}"></label>
    <div class="row">
      <label class="field grow"><span>Manufacturer</span><input type="text" data-form="manufacturer" value="${esc(v('manufacturer'))}"></label>
      <label class="field" style="width:110px"><span>Year</span><input type="number" data-form="year" value="${esc(v('year'))}"></label>
    </div>
    <label class="field"><span>Goes in</span><select data-form="parent">${p.parents.map(x => `<option value="${esc(x)}" ${x === (a.form.parent ?? p.parent) ? 'selected' : ''}>${esc(x)}</option>`).join('')}</select></label>
    <p class="muted small">${p.ownFolder === false ? 'Next to the other tables, in' : 'Its own folder'}: ${esc(p.gameFolder)}</p>` : ''}
    <label class="field"><span>ROM name</span><input type="text" data-form="rom" value="${esc(v('rom'))}" placeholder="none"></label>
    ${p.oldTable ? `<div class="card">
      <label class="switch"><span>Replace ${esc(p.oldTable)}<span class="muted small" style="display:block">${p.keepOldTable
        ? 'Off: the new file becomes a table of its own, and the old one stays.'
        : `The old file goes to the archive; the table keeps its pictures, plays and playlists.${p.renamed?.length ? ` These get the new name too (the old ones go to the archive): ${p.renamed.map(esc).join(', ')}.` : ''}`}</span></span>
      <input type="checkbox" data-keepold ${p.keepOldTable ? '' : 'checked'}></label></div>` : ''}
    ${p.oldScript ? `<p class="muted small">The old version's script, ${esc(p.oldScript)}, goes to the archive: beside the table, it would run instead of the new version's own.</p>` : ''}
    ${p.hasPictures ? `<div class="card">
      <label class="switch"><span>Take new pictures<span class="muted small" style="display:block">${p.newPictures
        ? 'The old pictures go to the archive; new ones are taken the next time the table is played.'
        : 'Off: the table keeps the pictures it has.'}</span></span>
      <input type="checkbox" data-newpics ${p.newPictures ? 'checked' : ''}></label></div>` : ''}
    <h3>Where the files go</h3>
    <ul class="placements">${p.items.map(i => `
      <li class="${i.unknown ? 'ask' : ''}"><div class="name">${esc(i.name)} <span class="muted small">${size(i.size)}</span></div>
      ${i.unknown ? `<label class="field"><span>No rule for this kind of file yet. Put ${esc(extOf(i.name))} files:</span><select data-place="${esc(extOf(i.name))}">
          <option value="">Choose…</option>${p.targets.map(t => `<option value="${esc(t)}">${esc(placeName(t))}</option>`).join('')}
          <option value="!other">Another folder…</option><option value="!skip">Leave them out</option></select></label>`
        : i.skip ? '<div class="muted small">left out</div>'
        : i.destination ? `<div class="muted small">${esc(i.destination)}${i.replaces ? ' <span class="tag warn">replaces a file (kept in the archive)</span>' : ''}</div>`
        : '<div class="tag bad">needs the ROM name</div>'}</li>`).join('')}</ul>
    ${p.gameRunning ? '<p class="tag warn">A game is running on the cabinet: the files are placed once it ends.</p>' : ''}
    ${p.error ? `<p class="tag bad">${esc(p.error)}</p>` : ''}
    <button class="btn primary" data-action="commitAdd" ${p.error || a.busy ? 'disabled' : ''}>${a.busy ? 'Placing…' : p.isNew ? 'Add to the cabinet' : 'Place the files'}</button>`;
}

const extOf = n => { const m = /\.[^.]+$/.exec(n); return m ? `*${m[0].toLowerCase()}` : n; };

function doneHtml() {
  const d = S.add.done;
  return `
    <div class="card"><div class="title">${esc(d.queued ? 'Waiting for the game on the cabinet to end' : `${d.name ?? 'The game'} is on the cabinet`)}</div>
    <p class="muted small">${d.queued ? 'The files are placed as soon as the cabinet is back on the wheel (see Cabinet).' : d.placed != null ? `${d.placed} file(s) placed${d.archived ? `, ${d.archived} old file(s) kept in the archive` : ''}.` : ''}</p>
    ${d.gameId ? `<div id="trial">${trialHtml()}</div>` : ''}
    <div class="row wrap">${d.gameId ? '<button class="btn" data-action="openDone">Open the table</button>' : ''}<button class="btn" data-action="addAnother">Add another</button></div></div>`;
}

function trialHtml() {
  const d = S.add?.done, t = S.status?.test;
  if (!d?.gameId) return '';
  if (!t || t.gameId !== d.gameId || !S.add.testing) return `<p>Start it once on the cabinet to check it works: it closes by itself.</p><button class="btn primary" data-action="testDone" ${S.status?.state !== 'wheel' ? 'disabled' : ''}>Test launch</button>`;
  const phase = { starting: 'Starting on the cabinet…', playing: t.message, closing: 'Closing it…' }[t.phase];
  if (t.phase !== 'done') return `<p class="big-state">${esc(phase || '…')}</p>`;
  return `<p class="tag ${t.clean ? 'ok' : 'bad'}">${esc(t.message)}</p><button class="btn" data-action="testDone">Test again</button>`;
}

function updateTrial() { const el = $('#trial'); if (el) el.innerHTML = trialHtml(); }

async function startTest(id) {
  S.add.testing = true;
  if (!await attempt(() => api('POST', `/api/games/${encodeURIComponent(id)}/test`))) S.add.testing = false;
  updateTrial();
}

function addFiles(list) {
  const a = S.add;
  for (const file of list) {
    if (a.files.some(f => f.file.name === file.name && f.file.size === file.size)) continue;
    const f = { file, size: file.size, sent: 0, state: 'uploading', note: '', id: null, ctl: new AbortController() };
    a.files.push(f);
    let last = 0;
    upload(file, p => {
      Object.assign(f, { sent: p.sent, state: p.state === 'ready' ? 'ready' : p.state, note: p.note || '' });
      const now = Date.now();
      if (now - last > 250 || p.state === 'ready') { last = now; if (S.add === a && !$('#plan input:focus')) renderAdd(); }
    }, f.ctl.signal).then(id => { f.id = id; f.state = 'ready'; if (S.add === a) replan(); })
      .catch(e => { f.state = 'failed'; f.error = e.message; if (S.add === a) renderAdd(); });
  }
  renderAdd();
}

let replanTimer;
function replanSoon() { clearTimeout(replanTimer); replanTimer = setTimeout(replan, 600); }

async function replan() {
  const a = S.add;
  if (!a || a.done) return;
  const ready = a.files.filter(f => f.state === 'ready' && f.id);
  if (!ready.length || a.files.some(f => f.state !== 'ready' && f.state !== 'failed')) { a.plan = null; return renderAdd(); }
  try { a.plan = await api('POST', '/api/setup/plan', request()); }
  catch (e) { a.plan = { error: e.message, items: [] }; }
  if (S.add === a) renderAdd();
}

function request() {
  const a = S.add, f = a.form;
  return {
    list: a.gameId ? null : a.list, gameId: a.gameId, uploads: a.files.filter(x => x.state === 'ready').map(x => x.id),
    name: f.name || null, manufacturer: f.manufacturer || null, year: f.year ? parseInt(f.year, 10) : null,
    rom: f.rom || null, parent: f.parent || null, keepOldTable: !!a.keepOldTable, newPictures: a.newPictures ?? null,
  };
}

async function placeUnknown(sel) {
  const a = S.add, pattern = sel.dataset.place;
  let target = sel.value;
  if (!target) return;
  if (target === '!skip') target = '';
  if (target === '!other') {
    target = prompt(`Full folder path for ${pattern} files (you can use {Rom} for the ROM name):`, '') ?? '';
    if (!target) return renderAdd();
  }
  const list = a.plan?.list || a.list;
  if (await attempt(() => api('POST', `/api/lists/${encodeURIComponent(list)}/rules`, { pattern, target }),
    target ? `${pattern} files now go to ${placeName(target)}` : `${pattern} files are left out from now on`)) await replan();
}

const setupActions = {
  addGame: () => { S.add = newAdd(S.list || null); api('GET', '/api/uploads').then(u => { if (S.add) { S.add.pending = u; renderAdd(); } }).catch(() => {}); renderAdd(); },
  closeAdd: () => {
    const busy = S.add.files.some(f => f.state !== 'ready' && f.state !== 'failed');
    if (busy && !confirm('Stop the uploads in progress? Choosing the same files later carries on where they stopped.')) return;
    S.add.files.forEach(f => f.ctl.abort());
    S.add = null; render();
  },
  dropUpload: t => {
    const a = S.add, f = a.files[+t.dataset.i];
    f.ctl.abort();
    if (f.id) api('DELETE', `/api/uploads/${f.id}`).catch(() => {});
    a.files.splice(+t.dataset.i, 1);
    replan();
  },
  commitAdd: async () => {
    const a = S.add;
    a.busy = true; renderAdd();
    let r;
    const ok = await attempt(async () => { r = await api('POST', '/api/setup/commit', request()); });
    a.busy = false;
    if (!ok) return renderAdd();
    a.done = { queued: r.queued, gameId: r.gameId, placed: r.placed, archived: r.archived, name: a.form.name || a.plan?.name };
    renderAdd();
  },
  useUpload: t => {
    const u = S.add.pending.find(x => x.id === t.dataset.id);
    S.add.files.push({ file: { name: u.name, size: u.size }, size: u.size, sent: u.size, state: 'ready', id: u.id, ctl: new AbortController() });
    replan();
  },
  forgetUpload: t => {
    S.add.pending = S.add.pending.filter(x => x.id !== t.dataset.id);
    attempt(() => api('DELETE', `/api/uploads/${t.dataset.id}`)).then(() => renderAdd());
  },
  testDone: () => startTest(S.add.done.gameId),
  openDone: async () => { const id = S.add.done.gameId; S.add = null; await load('library'); renderGames(); const g = game(id); if (g) openGame(g); },
  addAnother: () => { S.add = newAdd(S.add.list); renderAdd(); },
  closeFiles: () => { S.files = null; render(); },
  removeFile: t => {
    const p = t.dataset.path;
    confirmDialog(`Remove ${p.split(/[\\/]/).pop()}?`, 'It goes to the archive (Cabinet → Archive), where it can be put back.', 'Remove',
      () => attempt(() => api('DELETE', `/api/games/${encodeURIComponent(S.files.id)}/files?path=${encodeURIComponent(p)}`), 'Moved to the archive').then(ok => { if (ok) S.files.data = null; return ok; }), true);
  },
  restoreArchive: t => confirmDialog('Put these files back?', 'Whatever is at those places now is archived first.', 'Put back',
    () => attempt(() => api('POST', `/api/archive/${encodeURIComponent(t.dataset.id)}/restore`), 'Put back')),
  emptyArchive: async () => {
    if (!S.archive && !await attempt(() => load('archive'))) return;
    if (!S.archive.length) { toast('The archive is empty'); return; }
    confirmDialog(`Delete all ${S.archive.length} archive entries for good?`, `${size(S.archive.reduce((n, e) => n + e.size, 0))} of replaced and removed files are deleted from the cabinet and cannot be brought back.`, 'Delete for good',
      async () => {
        for (const e of [...S.archive]) if (!await attempt(() => api('DELETE', `/api/archive/${encodeURIComponent(e.id)}`))) break;
        await load('archive');
        await attempt(async () => { S.problems = await api('POST', '/api/health'); }); // the disk has room again: Problems says so
        return true;
      }, true);
  },
  deleteArchive: t => confirmDialog('Delete for good?', 'These files are deleted from the cabinet and cannot be brought back.', 'Delete for good',
    () => attempt(() => api('DELETE', `/api/archive/${encodeURIComponent(t.dataset.id)}`), 'Deleted'), true),
  deleteRule: t => attempt(() => api('DELETE', `/api/lists/${encodeURIComponent(t.dataset.list)}/rules/${t.dataset.i}`), 'Rule removed'),
  addRule: t => {
    const l = S.library.lists.find(x => x.id === t.dataset.list);
    openDialog(`<h2>File rule for ${esc(l.name)}</h2>
      <label class="field"><span>Files named like (several with ;)</span><input type="text" name="pattern" placeholder="*.zip" required></label>
      <label class="field"><span>Go to (a full folder path, or {GameFolder}; {Rom} is the ROM name). Empty: leave them out.</span><input type="text" name="target" placeholder="{GameFolder}"></label>
      <div class="buttons"><button class="btn" value="cancel" formnovalidate>Cancel</button><button class="btn primary" value="save">Save</button></div>`,
      () => { const f = $('#dialog-body'); return attempt(() => api('POST', `/api/lists/${encodeURIComponent(l.id)}/rules`, { pattern: f.pattern.value, target: f.target.value }), 'Rule saved'); });
  },
};

function removeGame(g) {
  confirmDialog(`Remove ${g.name}?`, 'It leaves the wheel and its files go to the archive (Cabinet → Archive), where they can be put back.', 'Remove',
    async () => attempt(() => api('DELETE', `/api/games/${encodeURIComponent(g.id)}`), `${g.name} removed`), true);
}

async function renderFiles() {
  const s = S.files;
  if (!s.data || s.data.gameId !== s.id) {
    main.innerHTML = '<p class="muted center">Loading…</p>';
    try { s.data = await api('GET', `/api/games/${encodeURIComponent(s.id)}/files`); }
    catch (e) { main.innerHTML = `<button class="btn small" data-action="closeFiles">‹ Tables</button><p class="tag bad">${esc(e.message)}</p>`; return; }
    if (S.files !== s) return;
  } else s.data = await api('GET', `/api/games/${encodeURIComponent(s.id)}/files`).catch(() => s.data);
  const d = s.data, g = game(s.id);
  const main_ = g?.file?.toLowerCase();
  main.innerHTML = `
    <button class="btn small" data-action="closeFiles">‹ Tables</button>
    <h2>${esc(d.name)}: files</h2>
    <p class="muted small">${d.folder ? `${esc(d.folder)}${d.ownFolder ? '' : ' (shared with other tables: only this table\'s files are listed)'}` : ''}</p>
    <ul class="files">${d.files.map(f => `
      <li><div class="grow"><div class="name">${esc(f.name)}</div><div class="muted small">${size(f.size)} · ${new Date(f.modified).toLocaleString()}</div></div>
      <a class="btn small" href="/api/games/${encodeURIComponent(s.id)}/download?path=${encodeURIComponent(f.path)}" download>Download</a>
      ${f.path.toLowerCase() === main_ ? '' : `<button class="btn small danger" data-action="removeFile" data-path="${esc(f.path)}">Remove</button>`}</li>`).join('')}</ul>
    <button class="btn primary" data-action="filesAdd">Add files</button>`;
}
setupActions.filesAdd = () => { const g = game(S.files.id); S.files = null; S.add = newAdd(g.list, g.id); renderAdd(); };

function updateHtml() {
  const u = S.update;
  if (!u) { load('update').then(() => S.tab === 'cabinet' && render()).catch(() => {}); return '<p class="muted small">Loading…</p>'; }
  if (!u.installed) return '<p class="muted small">This copy runs from a build folder, so it does not update itself.</p>';
  const rings = [['stable', 'Stable', 'A new version installs once it has been out for 2 days'], ['early', 'Early', 'Installs new versions as soon as they are out'], ['off', 'Off', 'Never updates by itself']];
  const state = u.checking ? 'Checking…' : u.ready ? `Version ${esc(u.ready)} is downloaded; it installs the next time the wheel sits idle for 2 minutes.` : esc(u.message || '');
  return `
    <label class="switch" style="margin-bottom:12px"><span>Start with Windows<br><span class="muted small">In cabinet mode, when Windows signs in</span></span>
      <input type="checkbox" id="start-with-windows" ${u.startsWithWindows ? 'checked' : ''}></label>
    <div class="actions" style="margin-top:0">${rings.map(([r, label, tip]) => `<button class="btn small${u.ring === r ? ' primary' : ''}" data-action="setRing" data-ring="${r}" title="${tip}">${label}</button>`).join('')}</div>
    <p class="muted small">${esc(rings.find(r => r[0] === u.ring)?.[2] ?? '')}. Updates are signed by the project, checked before they install, and never interrupt a game. If a new version does not start properly, the one before it comes back by itself.</p>
    ${state ? `<p class="small">${state}</p>` : ''}
    ${u.problem ? `<p class="small warn">${esc(u.problem)}</p>` : ''}
    <p class="muted small" style="margin-bottom:0">Version ${esc(u.version)}${u.lastCheck ? `, last checked ${new Date(u.lastCheck).toLocaleString()}` : ''}
      <button class="btn small" data-action="checkUpdates" ${u.ring === 'off' ? 'disabled' : ''} style="margin-left:8px">Check now</button></p>`;
}

function archiveHtml() {
  const a = S.archive;
  if (!a) { load('archive').then(() => S.tab === 'cabinet' && render()).catch(() => {}); return '<p class="muted small">Loading…</p>'; }
  if (!a.length) return '<p class="muted small">Empty. Files that are replaced or removed are kept here until you delete them.</p>';
  return `<div class="row" style="padding-bottom:8px"><div class="grow muted small">${a.length} entr${a.length === 1 ? 'y' : 'ies'}, ${size(a.reduce((n, e) => n + e.size, 0))}. Nothing here is deleted until you do it.</div>
      <button class="btn small danger" data-action="emptyArchive">Empty the archive</button></div>` + a.map(e => `
    <div class="row" style="padding:8px 0;border-top:1px solid var(--line)">
      <div class="grow"><div class="title">${esc(e.reason)}</div>
      <div class="muted small">${new Date(e.at).toLocaleString()} · ${e.files.length} file(s), ${size(e.size)}</div>
      <div class="muted small">${e.files.slice(0, 3).map(f => esc(f.split(/[\\/]/).pop())).join(', ')}${e.files.length > 3 ? '…' : ''}</div></div>
      <button class="btn small" data-action="restoreArchive" data-id="${esc(e.id)}">Put back</button>
      <button class="btn small danger" data-action="deleteArchive" data-id="${esc(e.id)}">Delete</button>
    </div>`).join('');
}

// A picture run: each table of a game or playlist is started, its pictures taken, and closed (also on the cabinet,
// System → Pictures).
function picturesHtml() {
  const b = S.status.pictures;
  if (!b && S.pictureRunning) S.pictures = null; // a run just ended: new counts
  S.pictureRunning = !!b;
  if (b) return `<div class="row"><div class="grow"><b>${b.stopping ? 'Stopping…' : `Taking pictures: ${b.at} of ${b.total}`}</b>
      <div class="muted small">${esc(b.scope)}${b.current ? ` · ${esc(b.current)}` : ''} · ${b.withPictures} done${b.problems ? `, ${b.problems} problems` : ''}</div></div>
      <button class="btn" data-action="pictureStop" ${b.stopping ? 'disabled' : ''}>Stop</button></div>`;
  if (!S.pictures) { load('pictures').then(render).catch(() => {}); return '<p class="muted">Loading…</p>'; }
  if (!S.pictures.length) return '<p class="muted">No games or playlists to work on.</p>';
  const keep = S.pictureScope && S.pictures.some(p => p.id === S.pictureScope) ? S.pictureScope : S.pictures[0].id;
  const p = S.pictures.find(x => x.id === keep);
  const idle = S.status.state === 'wheel';
  return `<p class="muted small">Starts each table on the cabinet, takes its pictures and closes it again. Tables switched to plain pictures are left out.</p>
    <label class="field"><span>Game or playlist</span><select id="picture-scope">
      ${S.pictures.map(x => `<option value="${esc(x.id)}" ${x.id === keep ? 'selected' : ''}>${esc(x.name)} (${x.missing} of ${x.tables} missing)</option>`).join('')}
    </select></label>
    <div class="actions">
      <button class="btn primary" data-action="pictureRun" data-all="0" ${idle && p.missing ? '' : 'disabled'}>Take missing (${p.missing})</button>
      <button class="btn" data-action="pictureRun" data-all="1" ${idle && p.tables ? '' : 'disabled'}>Retake all (${p.tables})</button>
    </div>`;
}

// Which keys and controller buttons make each cabinet button. Adding one is done on the cabinet: it waits for the press.
function controlsHtml() {
  const c = S.controls;
  if (!c) { load('controls').then(render).catch(() => {}); return '<p class="muted">Loading…</p>'; }
  const idle = S.status.state === 'wheel';
  return `<p class="muted small">Keys and controller buttons for each cabinet button. <b>Add</b> makes the cabinet wait 10 seconds for the key or button you press there.
      ${c.connected.length ? `Connected: ${c.connected.map(esc).join(', ')}.` : 'No game controller connected.'}</p>
    ${c.buttons.map(b => `<div class="control-row">
      <div class="title small">${esc(b.name)}</div>
      <div class="chips">${b.inputs.map(i => `<span class="chip">${esc(i.label)}<button class="chip-x" data-action="removeControl" data-button="${esc(b.id)}" data-input="${esc(i.name)}" ${b.inputs.length < 2 ? 'disabled title="Each button needs one"' : ''} aria-label="Remove ${esc(i.label)}">×</button></span>`).join('')}
        <button class="btn small" data-action="learnControl" data-button="${esc(b.id)}" ${idle ? '' : 'disabled'}>${c.learning === b.id ? 'Press it on the cabinet…' : 'Add'}</button></div>
    </div>`).join('')}
    <div class="control-row">
      <div class="title small">Take pictures during a game<span class="muted small" style="display:block">A key or a controller button. The coin button (usually 5) works well: a short press is still just a coin. Do not pick Start: holding it restarts many games.</span></div>
      <div class="chips"><span class="chip">${esc(c.captureKey)} (hold 3 seconds)</span>
        <button class="btn small" data-action="learnControl" data-button="Capture" ${idle ? '' : 'disabled'}>${c.learning === 'Capture' ? 'Press it on the cabinet…' : 'Change'}</button></div>
    </div>
    <label class="switch" style="margin-top:12px"><span>A tap of Exit closes games<span class="muted small" style="display:block">Off: hold Exit for a second to close a game; a tap goes to the game (Esc is often its menu).</span></span>
      <input type="checkbox" id="exit-tap" ${c.exitTap ? 'checked' : ''}></label>
    <label class="switch" style="margin-top:12px"><span>Gamepad closes games<span class="muted small" style="display:block">Hold ${esc(c.padExitName)} for 1.5 seconds during a game to close it.</span></span>
      <input type="checkbox" id="pad-exit" ${c.padExitInGames ? 'checked' : ''}></label>
    <p style="margin-bottom:0"><button class="btn small" data-action="resetControls">Back to the original controls</button></p>`;
}

// Which monitor is which. A change restarts Multiball Launcher on the cabinet; turning the wheel applies at once.
function screensHtml() {
  const c = S.screens;
  if (!c) { load('screens').then(render).catch(() => {}); return '<p class="muted">Loading…</p>'; }
  const idle = S.status.state === 'wheel';
  const label = d => `${esc(d.name)} · ${d.width}×${d.height}`;
  return `<p class="muted small">Which screen shows what. Changing one restarts Multiball Launcher. <b>Show which is which</b> puts each screen's name on it. The score display is the DMD screen on many cabinets.</p>
    ${c.roles.map(r => `<label class="field"><span>${esc(r.name)}${r.devicePath && !r.connected ? ` <span class="tag bad">${esc(r.monitorName || 'its screen')} is not connected</span>` : ''}</span>
      <select data-screen="${esc(r.id)}" ${idle ? '' : 'disabled'}>
        ${r.id === 'Playfield' ? '' : `<option value="" ${r.devicePath ? '' : 'selected'}>None</option>`}
        ${r.devicePath && !r.connected ? `<option value="${esc(r.devicePath)}" selected disabled>${esc(r.monitorName || 'Not connected')} (not connected)</option>` : ''}
        ${c.displays.map(d => `<option value="${esc(d.devicePath)}" ${d.devicePath === r.devicePath ? 'selected' : ''}>${label(d)}</option>`).join('')}
      </select></label>`).join('')}
    <label class="field"><span>Turn the wheel (until it reads upright on the playfield)</span>
      <select id="screen-rotation">${[0, 90, 180, 270].map(d => `<option value="${d}" ${d === c.rotation ? 'selected' : ''}>${d}°</option>`).join('')}</select></label>
    <label class="switch"><span>Put back resolution and refresh rate<span class="muted small" style="display:block">When Windows or a game changes a screen, it is set back the way it was. Turn off if you change them yourself.</span></span>
      <input type="checkbox" id="screen-restore" ${c.restore ? 'checked' : ''}></label>
    <p style="margin-bottom:0"><button class="btn small" data-action="identifyScreens" ${idle ? '' : 'disabled'}>Show which is which</button>
      <button class="btn small" data-action="rememberScreens" ${idle ? '' : 'disabled'}>Remember the current settings</button>
      <button class="btn small" data-action="findScreens" ${idle ? '' : 'disabled'}>Find the screens again</button></p>`;
}

document.addEventListener('change', e => {
  if (e.target.id === 'picture-scope') { S.pictureScope = e.target.value; render(); }
  if (e.target.dataset?.screen) {
    const role = e.target.dataset.screen, devicePath = e.target.value || null;
    attempt(() => api('PUT', `/api/screens/${encodeURIComponent(role)}`, { devicePath }), 'Saved: Multiball Launcher restarts with the new screens');
  }
  if (e.target.id === 'screen-restore') {
    const restore = e.target.checked;
    attempt(() => api('PUT', '/api/screens/options', { restore }), restore ? 'Screens are set back when changed' : 'Screens are left as they are');
  }
  if (e.target.id === 'screen-rotation') {
    const degrees = Number(e.target.value);
    attempt(() => api('PUT', '/api/screens/rotation', { degrees }), `Wheel turned ${degrees}°`);
  }
  if (e.target.id === 'start-with-windows') {
    const on = e.target.checked;
    attempt(async () => { await api('PUT', '/api/update', { startWithWindows: on }); await load('update'); render(); }, on ? 'Starts with Windows' : 'No longer starts with Windows');
  }
  if (e.target.id === 'pad-exit') {
    const on = e.target.checked;
    attempt(() => api('PUT', '/api/controls/options', { padExitInGames: on }),
      on ? 'A gamepad can now close games' : 'Gamepads are left alone during games');
  }
  if (e.target.id === 'exit-tap') {
    const on = e.target.checked;
    attempt(() => api('PUT', '/api/controls/options', { exitTap: on }),
      on ? 'A tap of Exit now closes games' : 'Hold Exit to close games');
  }
});

function jobsHtml() {
  const s = S.status;
  const items = [...(s.jobs || [])];
  const t = s.test;
  if (!items.length && !t) return '';
  return `<h3>Recent work</h3><div class="card">
    ${t ? `<div class="row"><div class="grow"><b>Test launch of ${esc(t.name)}</b><div class="muted small">${esc(t.phase === 'done' ? t.message : t.message || t.phase)}</div></div>${t.phase === 'done' ? `<span class="tag ${t.clean ? 'ok' : 'bad'}">${t.clean ? 'ok' : 'problem'}</span>` : ''}</div>` : ''}
    ${items.map(j => `<div class="row"><div class="grow"><b>${esc(j.what)}</b><div class="muted small">${esc(j.message || '')}</div></div><span class="tag ${j.state === 'done' ? 'ok' : j.state === 'failed' ? 'bad' : 'warn'}">${esc(j.state)}</span></div>`).join('')}
  </div>`;
}

// Problems -------------------------------------------------------------

let seenSent = false;
function renderProblems() {
  const p = S.problems;
  if (!p) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const items = p.problems;
  main.innerHTML = `
    <h2>Problems</h2>
    ${items.length ? '' : '<div class="card"><div class="title">Nothing needs you.</div><p class="muted small">Tables that fail, missing screens or devices and other trouble show up here.</p></div>'}
    ${items.map(x => `
      <div class="card problem ${x.kind === 'repaired' ? 'repaired' : ''} ${x.seen ? '' : 'new'}">
        <div class="title">${esc(x.kind === 'repaired' ? `Repaired: ${x.title}` : x.title)}</div>
        <div class="muted small">${esc(x.detail)}${x.at ? ` · ${new Date(x.at).toLocaleString()}` : ''}</div>
        ${x.gameId ? `<div style="margin-top:10px"><button class="btn small" data-action="showAgain" data-id="${esc(x.gameId)}">Show on the wheel again</button></div>` : ''}
        ${x.missingIn ? `<div style="margin-top:10px"><button class="btn small" data-action="showMissing" data-id="${esc(x.missingIn)}">Show them</button>
          <button class="btn small" data-action="removeMissing" data-id="${esc(x.missingIn)}">Remove them from the library</button></div>` : ''}
          ${x.emptyArchive ? `<div style="margin-top:10px"><button class="btn small danger" data-action="emptyArchive">Empty the archive</button></div>` : ''}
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

// PinBot ----------------------------------------------------------------

/** What PinBot says is running, as the wheel shows it. The tab is there only while PinBot is on the cabinet's PC. */
function renderPinBot() {
  const c = S.competitions;
  if (!c) { main.innerHTML = '<p class="muted center">Loading…</p>'; return; }
  const card = x => `
    <div class="card">
      <div class="row"><div class="grow"><div class="title">${esc(x.games[0]?.name ?? x.title)}</div>
        <div class="muted small">${esc(x.kind)} · ${x.players} player${x.players === 1 ? '' : 's'}</div></div>
        <span class="tag${x.over ? '' : ' ok'}">${esc(x.when)}</span></div>
      ${x.rows.length ? `<table class="standings">${x.rows.map(r => `<tr${r.mine ? ' class="mine"' : ''}><td>${esc(r.rank)}</td><td>${esc(r.name)}</td><td>${esc(r.score)}</td></tr>`).join('')}</table>`
        : '<p class="muted small">No scores yet: be the first.</p>'}
      ${x.games.length ? x.games.map(g => `<button class="btn small" data-game="${esc(g.id)}">Open ${x.games.length > 1 ? esc(g.name) : 'the table'}</button>`).join(' ')
        : '<p class="muted small" style="margin-bottom:0">This table is not on this cabinet.</p>'}
    </div>`;
  const now = c.items.filter(x => !x.over), over = c.items.filter(x => x.over);
  main.innerHTML = `
    <h2>Competitions</h2>
    ${now.length ? now.map(card).join('') : '<p class="muted">Nothing is running now.</p>'}
    ${over.length ? `<h2>Just ended</h2>${over.map(card).join('')}` : ''}
    <p class="muted small">Your own lines are marked. To start or end a challenge, hold Start on the table on the cabinet.</p>`;
}

const loadCompetitions = () => load('competitions').then(() => { if (S.tab === 'pinbot' && !dialogOpen()) render(); }).catch(() => {});
setInterval(() => { if (S.tab === 'pinbot' && S.me?.paired && !document.hidden) loadCompetitions(); }, 20000);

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
      <div class="muted small">${s.gameSince && s.state !== 'wheel' ? `since ${new Date(s.gameSince).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}` : `${s.games} tables on the wheel`}
      ${s.pendingAction ? ` · ${esc(s.pendingAction.replace('-', ' '))} once the game has closed` : ''}</div>
    </div>
    <div class="actions">
      <button class="btn" data-action="closeGame" ${s.state === 'wheel' ? 'disabled' : ''}>Back to the wheel</button>
      <button class="btn" data-action="restartMultiball">Restart Multiball Launcher</button>
      <button class="btn danger" data-action="restartPc" ${s.powerActions ? '' : 'disabled title="Off on this PC (desktop mode or the settings)"'}>Restart cabinet</button>
      <button class="btn danger" data-action="shutdown" ${s.powerActions ? '' : 'disabled title="Off on this PC (desktop mode or the settings)"'}>Shut down</button>
    </div>
    ${jobsHtml()}
    <h3>Pictures</h3>
    <div class="card">${picturesHtml()}</div>
    ${S.screens?.desktop ? '' : `<h3>Screens</h3>
    <div class="card">${screensHtml()}</div>`}
    <h3>Controls</h3>
    <div class="card">${controlsHtml()}</div>
    <h3>Starting and updates</h3>
    <div class="card">${updateHtml()}</div>
    <h3>About</h3>
    <div class="card"><dl class="kv">
      <dt>Cabinet</dt><dd>${esc(s.cabinet)}</dd>
      <dt>Multiball Launcher</dt><dd>${esc(s.version)}</dd>
      <dt>Address</dt><dd>${esc(s.address)}</dd>
      <dt>Running since</dt><dd>${new Date(s.startedAt).toLocaleString()}</dd>
      <dt>Tables</dt><dd>${s.games} on the wheel in ${s.lists} games</dd>
    </dl>
    <p style="margin-bottom:0"><a class="btn" href="/api/report" download>Download a report</a> <span class="muted small">A zip of the logs and settings. When something is wrong, attach it to <a href="https://github.com/skylerkingdev/multiball-launcher/issues/new/choose" target="_blank" rel="noopener">an issue</a>.</span></p></div>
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
    </div>
    <h3>Archive</h3>
    <div class="card">${archiveHtml()}</div>`;
}

// ---------------------------------------------------------------- start

Object.assign(actions, setupActions);

document.querySelector('#tabs').addEventListener('click', e => {
  const b = e.target.closest('button[data-tab]');
  if (!b) return;
  S.tab = b.dataset.tab;
  history.replaceState(null, '', '#' + S.tab);
  if (S.tab !== 'playlists') S.openPlaylist = null;
  render();
  if (S.tab === 'pinbot') loadCompetitions();
  window.scrollTo(0, 0);
});
window.addEventListener('hashchange', () => { S.tab = viewNeeds[location.hash.slice(1)] ? location.hash.slice(1) : 'games'; render(); });
if (!viewNeeds[S.tab]) S.tab = 'games';

async function start() {
  try { S.me = await (await fetch('/api/me', { credentials: 'same-origin' })).json(); }
  catch { main.innerHTML = '<p class="muted center">The cabinet is not answering. Is it on?</p>'; setTimeout(start, 5000); return; }
  const code = S.pairCode;
  S.pairCode = null;
  if (!S.me.paired && code && await attempt(() => api('POST', '/api/pair', { code, name: guessName() }), 'Paired'))
    S.me = await (await fetch('/api/me', { credentials: 'same-origin' })).json();
  if (!S.me.paired) return renderPair(code);
  render();
  connect();
}
start();
