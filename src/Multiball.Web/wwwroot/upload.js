// Resumable, checked uploads (R-REM-10). Files go up in 8 MB chunks, each with its SHA-256 so the cabinet can refuse
// a damaged one, and the whole file's SHA-256 is checked at the end. A dropped connection is retried from where the
// cabinet says it got to; choosing the same file again after a reload continues the same upload.

const CHUNK = 8 << 20;

// SHA-256 in plain JS: browsers only offer crypto.subtle on https or localhost, and the companion is plain http on
// the home network. Incremental, so a big file is hashed as it is sent.
const K = new Uint32Array([
  0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5, 0xd807aa98, 0x12835b01,
  0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174, 0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc,
  0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da, 0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147,
  0x06ca6351, 0x14292967, 0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
  0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070, 0x19a4c116, 0x1e376c08,
  0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3, 0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
  0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2]);

export class Sha256 {
  constructor() {
    this.h = new Uint32Array([0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19]);
    this.buf = new Uint8Array(64); this.n = 0; this.len = 0; this.w = new Uint32Array(64);
  }
  update(d) {
    let i = 0;
    this.len += d.length;
    if (this.n) {
      const take = Math.min(64 - this.n, d.length);
      this.buf.set(d.subarray(0, take), this.n);
      this.n += take; i = take;
      if (this.n < 64) return this;
      this.block(this.buf, 0); this.n = 0;
    }
    for (; i + 64 <= d.length; i += 64) this.block(d, i);
    if (i < d.length) { this.buf.set(d.subarray(i), 0); this.n = d.length - i; }
    return this;
  }
  block(d, o) {
    const w = this.w, H = this.h;
    for (let t = 0; t < 16; t++, o += 4) w[t] = (d[o] << 24) | (d[o + 1] << 16) | (d[o + 2] << 8) | d[o + 3];
    for (let t = 16; t < 64; t++) {
      const x = w[t - 15], y = w[t - 2];
      w[t] = (w[t - 16] + (((x >>> 7) | (x << 25)) ^ ((x >>> 18) | (x << 14)) ^ (x >>> 3)) + w[t - 7]
        + (((y >>> 17) | (y << 15)) ^ ((y >>> 19) | (y << 13)) ^ (y >>> 10))) | 0;
    }
    let a = H[0], b = H[1], c = H[2], dd = H[3], e = H[4], f = H[5], g = H[6], h = H[7];
    for (let t = 0; t < 64; t++) {
      const t1 = (h + (((e >>> 6) | (e << 26)) ^ ((e >>> 11) | (e << 21)) ^ ((e >>> 25) | (e << 7))) + ((e & f) ^ (~e & g)) + K[t] + w[t]) | 0;
      const t2 = ((((a >>> 2) | (a << 30)) ^ ((a >>> 13) | (a << 19)) ^ ((a >>> 22) | (a << 10))) + ((a & b) ^ (a & c) ^ (b & c))) | 0;
      h = g; g = f; f = e; e = (dd + t1) | 0; dd = c; c = b; b = a; a = (t1 + t2) | 0;
    }
    H[0] += a; H[1] += b; H[2] += c; H[3] += dd; H[4] += e; H[5] += f; H[6] += g; H[7] += h;
  }
  hex() {
    const bits = this.len * 8;
    const pad = new Uint8Array((this.n < 56 ? 64 : 128) - this.n);
    pad[0] = 0x80;
    const v = new DataView(pad.buffer);
    v.setUint32(pad.length - 8, Math.floor(bits / 2 ** 32));
    v.setUint32(pad.length - 4, bits >>> 0);
    this.update(pad);
    return Array.from(this.h, x => x.toString(16).padStart(8, '0')).join('');
  }
}

async function chunkHash(bytes) {
  if (globalThis.crypto?.subtle) {
    const d = new Uint8Array(await crypto.subtle.digest('SHA-256', bytes));
    return Array.from(d, x => x.toString(16).padStart(2, '0')).join('');
  }
  return new Sha256().update(bytes).hex();
}

const sleep = ms => new Promise(r => setTimeout(r, ms));
const key = f => `mb.up:${f.name}:${f.size}:${f.lastModified}`;

async function call(method, path, body, headers = {}) {
  const r = await fetch(path, { method, body, credentials: 'same-origin', headers: { 'X-Multiball': '1', ...headers } });
  const data = r.headers.get('content-type')?.includes('json') ? await r.json() : null;
  if (!r.ok) { const e = new Error(data?.error || `${r.status} ${r.statusText}`); e.status = r.status; e.data = data; throw e; }
  return data;
}

/**
 * Uploads one file. onProgress({ sent, size, state, note }) is called as it goes. Resolves with the upload id once
 * the cabinet has the whole file and its checksum matched; rejects if the cabinet refuses it.
 */
export async function upload(file, onProgress, signal) {
  const report = (sent, state, note) => onProgress?.({ sent, size: file.size, state, note });
  let info = null;
  const known = localStorage.getItem(key(file));
  if (known) { try { info = await call('GET', `/api/uploads/${known}`); } catch { info = null; } }
  if (!info || info.state === 'failed') {
    info = await call('POST', '/api/uploads', JSON.stringify({ name: file.name, size: file.size }), { 'Content-Type': 'application/json' });
    localStorage.setItem(key(file), info.id);
  }
  if (info.state === 'ready') { report(file.size, 'ready'); return info.id; }

  let whole = new Sha256();
  let hashed = 0, offset = info.received, wait = 1000;
  while (true) {
    if (signal?.aborted) throw new Error('Stopped');
    try {
      // The whole-file hash follows what was sent; after a resume it first catches up on the part already there.
      while (hashed < offset) {
        const end = Math.min(offset, hashed + CHUNK);
        whole.update(new Uint8Array(await file.slice(hashed, end).arrayBuffer()));
        hashed = end;
        report(offset, 'checking', 'Reading what was already sent');
      }
      if (offset >= file.size) break;
      const end = Math.min(file.size, offset + CHUNK);
      const bytes = new Uint8Array(await file.slice(offset, end).arrayBuffer());
      const h = await chunkHash(bytes);
      report(offset, 'uploading');
      const r = await call('PUT', `/api/uploads/${info.id}?offset=${offset}`, bytes, { 'Content-Type': 'application/octet-stream', 'X-Chunk-Sha256': h });
      if (hashed === offset) { whole.update(bytes); hashed = end; }
      offset = r.received;
      wait = 1000;
      report(offset, 'uploading');
    } catch (e) {
      if (e.status === 404) { localStorage.removeItem(key(file)); throw new Error('The cabinet dropped this upload; add the file again.'); }
      if (e.status === 409 && e.data && typeof e.data.received === 'number') {
        // Damaged chunk or a gap: carry on from where the cabinet is.
        offset = e.data.received;
        if (hashed > offset) { hashed = 0; whole = new Sha256(); }
        continue;
      }
      if (e.status && e.status < 500 && e.status !== 408) throw e;
      report(offset, 'waiting', 'Connection lost, trying again…');
      await sleep(wait);
      wait = Math.min(wait * 2, 15000);
      try { const now = await call('GET', `/api/uploads/${info.id}`); offset = now.received; if (hashed > offset) { hashed = 0; whole = new Sha256(); } } catch { }
    }
  }
  report(file.size, 'checking', 'Checking the file on the cabinet');
  const digest = whole.hex();
  while (true) {
    try {
      await call('POST', `/api/uploads/${info.id}/complete`, JSON.stringify({ sha256: digest }), { 'Content-Type': 'application/json' });
      break;
    } catch (e) {
      if (e.status && e.status < 500) { localStorage.removeItem(key(file)); throw e; }
      report(file.size, 'waiting', 'Connection lost, trying again…');
      await sleep(wait);
      wait = Math.min(wait * 2, 15000);
    }
  }
  localStorage.removeItem(key(file));
  report(file.size, 'ready');
  return info.id;
}

export function size(n) {
  if (n < 1024) return `${n} B`;
  if (n < 1 << 20) return `${(n / 1024).toFixed(0)} KB`;
  if (n < 1 << 30) return `${(n / (1 << 20)).toFixed(1)} MB`;
  return `${(n / (1 << 30)).toFixed(2)} GB`;
}
