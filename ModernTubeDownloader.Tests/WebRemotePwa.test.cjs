'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const folder = path.join(__dirname, '../ModernTubeDownloader/WebRemote/wwwroot');
const load = name => fs.readFileSync(path.join(folder, name), 'utf8');
const source = load('sw.js');
const origin = 'https://remote.example';
const revision = '1'.repeat(64);
const next = 'a'.repeat(64);
const name = value => 'mtd-remote-shell-' + value;
const shell = {
  '/': 'text/html', '/app.js': 'text/javascript', '/i18n.js': 'text/javascript',
  '/support.js': 'text/javascript', '/time-input.js': 'text/javascript',
  '/app.css': 'text/css', '/time-input.css': 'text/css', '/remote-queue.css': 'text/css',
  '/locales.json': 'application/json', '/manifest.webmanifest': 'application/manifest+json',
  '/icon-192.png': 'image/png', '/icon-512.png': 'image/png', '/icon-maskable-512.png': 'image/png'
};

// Each worker has independent event listeners and shares only the simulated
// origin's CacheStorage. Explicitly dispatch activation after an update.
function worker(rev = revision, store = new Map()) {
  const listeners = new Map();
  const state = { requests: [], claimed: false, writes: 0 };
  const caches = {
    has: async key => store.has(key),
    keys: async () => [...store.keys()],
    delete: async key => store.delete(key),
    match: async (url, options) => store.get(options.cacheName)?.get(url),
    open: async key => {
      if (!store.has(key)) store.set(key, new Map());
      const entries = store.get(key);
      return {
        put: async (url, response) => {
          if (++state.writes === state.rejectWrite) throw new Error('simulated quota');
          entries.set(url, response);
        },
        match: async url => entries.get(url)
      };
    }
  };
  const fetch = async (url, options) => {
    state.requests.push({ url, options });
    if (state.offline) throw new Error('offline');
    const response = {
      url, type: 'basic', status: 200, redirected: false,
      headers: new Headers({
        'X-MTD-Public-Revision': rev,
        'Cache-Control': 'public, max-age=0, must-revalidate',
        'Content-Type': shell[new URL(url).pathname] + '; charset=utf-8'
      })
    };
    if (url === origin + '/app.js') state.alter?.(response);
    return response;
  };
  const self = {
    location: { origin }, addEventListener: (type, handler) => listeners.set(type, handler),
    clients: { claim: async () => { state.claimed = true; } }
  };
  vm.runInNewContext(source.replace('__MTD_PUBLIC_REVISION__', rev), { self, caches, fetch });
  function lifecycle(type) {
    let task;
    listeners.get(type)({ waitUntil: promise => { task = promise; } });
    assert.ok(task);
    return task;
  }
  function dispatch(url, method = 'GET', headers = {}) {
    let result;
    listeners.get('fetch')({
      request: { url: new URL(url, origin).href, method, headers: new Headers(headers) },
      respondWith: promise => { result = promise; }
    });
    return result;
  }
  return { state, listeners, store, install: () => lifecycle('install'), activate: () => lifecycle('activate'), dispatch };
}

test('manifest has a stable origin-relative identity, standalone launch and complete MTD artwork', () => {
  const index = load('index.html');
  const manifest = JSON.parse(load('manifest.webmanifest'));
  assert.match(index, /<link rel="manifest" href="\/manifest.webmanifest">/);
  assert.match(index, /<link rel="apple-touch-icon" href="\/icon-192.png">/);
  assert.match(index, /name="theme-color" content="#080f20"/);
  assert.equal(manifest.id, '/');
  assert.equal(manifest.scope, '/');
  assert.equal(manifest.start_url, '/');
  assert.equal(manifest.display, 'standalone');
  assert.equal(manifest.name, 'ModernTubeDownloader Remote');
  assert.equal(manifest.short_name, 'MTD Remote');
  assert.equal(manifest.background_color, '#080f20');
  assert.equal(manifest.theme_color, '#080f20');
  assert.deepEqual(manifest.icons, [
    { src: '/icon-192.png', sizes: '192x192', type: 'image/png', purpose: 'any' },
    { src: '/icon-512.png', sizes: '512x512', type: 'image/png', purpose: 'any' },
    { src: '/icon-maskable-512.png', sizes: '512x512', type: 'image/png', purpose: 'maskable' }
  ]);
  for (const [, url] of index.matchAll(/(?:href|src)="(\/[^"]+)"/g)) assert.ok(shell[url], url);
});

test('only the 13 public static assets install with omitted credentials and serve offline', async () => {
  const w = worker();
  assert.deepEqual([...w.listeners.keys()].sort(), ['activate', 'fetch', 'install']);
  await w.install();
  assert.equal(w.state.claimed, false);
  await w.activate();
  assert.equal(w.state.claimed, true);
  const urls = Object.keys(shell).map(route => origin + route).sort();
  assert.deepEqual(w.state.requests.map(entry => entry.url).sort(), urls);
  assert.deepEqual([...w.store.get(name(revision)).keys()].sort(), urls);
  for (const { options } of w.state.requests) {
    assert.equal(options.method, 'GET');
    assert.equal(options.credentials, 'omit');
    assert.equal(options.redirect, 'error');
    assert.equal(options.mode, 'same-origin');
    assert.equal(options.cache, 'no-store');
    assert.equal(options.referrerPolicy, 'no-referrer');
    assert.equal(options.headers, undefined);
  }
  w.state.offline = true;
  for (const url of urls) assert.equal((await w.dispatch(url)).url, url);
  assert.equal(w.state.requests.length, 13);
});

test('API, bootstrap, authentication, logs, foreign origins, queries and mutations never reach worker storage or transport', async () => {
  const w = worker();
  await w.install();
  w.state.offline = true;
  for (const url of ['/api/auth-mode', '/api/pair', '/api/logout', '/api/v1/capabilities', '/api/v1/status',
    '/api/v1/queue/add', '/api/v1/queue/page?page=0', '/api/queue/a/thumbnail', '/api/live', '/history',
    '/logs', '/sw.js', '/other', '/?code=example', '/app.js?cache=1', '/APP.JS', 'https://external.example/app.js']) {
    for (const method of ['GET', 'POST', 'DELETE']) assert.equal(w.dispatch(url, method), undefined);
  }
  for (const method of ['POST', 'PUT', 'PATCH', 'HEAD', 'DELETE']) assert.equal(w.dispatch('/', method), undefined);
  for (const headers of [{ Authorization: 'test' }, { Cookie: 'test' }, { Range: 'bytes=0-4' }])
    assert.equal(w.dispatch('/app.js', 'GET', headers), undefined);
  assert.equal(w.state.requests.length, 13);
  assert.equal(w.state.writes, 13);
});

test('the entire install is rejected before caching a private, mismatched, partial or redirected asset', async () => {
  for (const alter of [
    r => r.headers.set('Cache-Control', 'public, private="session"'),
    r => r.headers.set('Cache-Control', 'public, No-Store'),
    r => r.headers.delete('Cache-Control'),
    r => r.headers.set('Content-Type', 'text/html'),
    r => r.headers.set('Set-Cookie', 'example'),
    r => r.headers.set('Vary', 'Accept-Encoding, Cookie'),
    r => r.headers.set('Vary', 'Authorization'),
    r => r.headers.delete('X-MTD-Public-Revision'),
    r => r.headers.set('X-MTD-Public-Revision', next),
    r => { r.url = origin + '/api/status'; },
    r => { r.type = 'opaque'; },
    r => { r.redirected = true; },
    r => { r.status = 206; },
    r => { r.status = 401; }
  ]) {
    const w = worker();
    w.state.alter = alter;
    await assert.rejects(w.install(), /Invalid public shell/);
    assert.equal(w.store.size, 0);
    assert.equal(w.state.writes, 0);
  }
  const broken = worker('unexpanded');
  await assert.rejects(broken.install(), /Missing public shell revision/);
  assert.equal(broken.state.requests.length, 0);
});

test('a failed or incomplete update leaves the last working shell intact', async () => {
  const current = worker();
  await current.install();
  await current.activate();
  const update = worker(next, current.store);
  update.state.rejectWrite = 3;
  await assert.rejects(update.install(), /simulated quota/);
  assert.deepEqual([...current.store.keys()], [name(revision)]);
  await update.install();
  current.store.get(name(next)).delete(origin + '/app.css');
  await assert.rejects(update.activate(), /Incomplete/);
  assert.equal(update.state.claimed, false);
  current.state.offline = true;
  assert.equal((await current.dispatch('/app.css')).headers.get('X-MTD-Public-Revision'), revision);
});

test('a complete update retires only known shell generations during activation', async () => {
  const first = worker();
  await first.install();
  await first.activate();
  const unrelated = ['another-app', 'mtd-remote-shell-manual', 'mtd-remote-other-' + revision];
  for (const key of unrelated) first.store.set(key, new Map());
  const update = worker(next, first.store);
  await update.install();
  assert.ok(first.store.has(name(revision)));
  assert.equal((await first.dispatch('/')).headers.get('X-MTD-Public-Revision'), revision);
  await update.activate();
  assert.deepEqual([...first.store.keys()].sort(), [...unrelated, name(next)].sort());
  assert.equal((await update.dispatch('/')).headers.get('X-MTD-Public-Revision'), next);
});

test('an evicted or invalid entry uses an anonymous network read without a runtime cache write', async () => {
  const w = worker();
  await w.install();
  const cache = w.store.get(name(revision));
  cache.delete(origin + '/app.js');
  cache.get(origin + '/i18n.js').headers.set('Cache-Control', 'private');
  await w.dispatch('/app.js');
  await w.dispatch('/i18n.js');
  assert.equal(w.state.requests.length, 15);
  assert.equal(w.state.writes, 13);
  assert.ok(w.state.requests.slice(-2).every(entry => entry.options.credentials === 'omit'));
  assert.equal(cache.has(origin + '/app.js'), false);
});
