const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const assets = path.join(__dirname, '../ModernTubeDownloader/WebRemote/wwwroot');
const tick = () => new Promise(setImmediate);
const features = ['status.read', 'queue.page', 'live.page'];
const legacyRead = request => /^\/api\/(status|queue\/page|live\/page)$/.test(request.route);
const v1Read = request => request.route.startsWith('/api/v1/') && request.route !== '/api/v1/capabilities';
const json = (value, status = 200, headers = {}) => new Response(JSON.stringify(value), {
  status, headers: { 'Content-Type': 'application/json', ...headers }
});

// Run the embedded scripts and actual browser handlers with a deterministic clock.
// Only fetch, the document and browser storage are synthetic.
async function browser(initial = {}) {
  const elements = new Map(), intervals = new Map(), writes = [], listeners = {}, registrations = [];
  function node() {
    return {
      dataset: {}, listeners: {}, options: Array.from({ length: 8 }, () => ({})),
      value: '', textContent: '', hidden: false, replacements: 0,
      children: [], append(...nodes) { this.children.push(...nodes); }, closest() { return null; }, setAttribute() {},
      replaceChildren(...nodes) { this.children = nodes; this.replacements++; },
      addEventListener(name, handler) { this.listeners[name] = handler; }
    };
  }
  function element(id) {
    if (!elements.has(id)) elements.set(id, node());
    return elements.get(id);
  }
  element('dashboard').hidden = true;
  element('rangeMode').value = 'full';
  const state = {
    time: 100000, versions: '1', authenticated: true, required: true,
    requests: [], capabilities: features, fallback: null, ...initial
  };
  async function fetch(url, options) {
    const { pathname: route, searchParams } = new URL(url, 'https://localhost');
    const request = { url, route, searchParams, options };
    state.requests.push(request);
    const special = state.intercept?.(request);
    if (special) return special;
    if (route === '/locales.json') return json({}, 404);
    if (route === '/api/auth-mode') return json({ authenticationRequired: state.required, desktopLanguage: 'en' },
      200, state.versions === null ? {} : { 'X-MTD-API-Versions': state.versions });
    if (route === '/api/pair') { state.authenticated = true; return json({}); }
    if (route === '/api/logout') { state.authenticated = false; return json({}); }
    if (!state.authenticated && state.required) return json({}, 401);
    if (route === '/api/v1/capabilities') return json({
      apiVersion: 1, capabilities: state.capabilities,
      limits: { defaultPageSize: 30, maxPageSize: 30, maxQueryLength: 120, maxTitleLength: 512 }
    });
    if (route === '/api/queue/presets') return json([]);
    if (!v1Read(request) && !legacyRead(request)) return json({}, 404);
    const payload = route.endsWith('/status')
      ? { paused: true, authenticationRequired: state.required }
      : { page: Number(searchParams.get('page')), pageSize: 30, total: 60, items: [] };
    if (legacyRead(request)) return json(payload);
    const etag = '"fixture-' + options.headers['X-MTD-Language'] + '"';
    if (options.headers['If-None-Match'] === etag)
      return new Response(null, { status: 304, headers: { ETag: etag } });
    return json({ ...payload, apiVersion: 1 }, 200, { ETag: etag });
  }
  const document = { documentElement: {}, hidden: false, getElementById: element, createElement: node, querySelectorAll: () => [] };
  const ctx = vm.createContext({
    document, navigator: { languages: ['en-GB'], standalone:state.standalone, serviceWorker: {
      async register(path, options) { registrations.push([path, options.scope, options.updateViaCache]); }
    } }, location: { protocol: state.protocol || 'https:', origin: 'https://127.0.0.1:9413' }, isSecureContext: state.secure ?? true,
    addEventListener(name, callback) { listeners[name] = callback; }, confirm(text) { return state.confirm?.(text) ?? true; },
    localStorage: { getItem() {}, setItem(key, value) { writes.push({ key, value }); } },
    sessionStorage: { removeItem() {} }, URL, URLSearchParams, fetch, crypto: require('node:crypto').webcrypto,
    Date: class extends Date { static now() { return state.time; } }, AbortController, setTimeout, clearTimeout, ...initial.clock,
    MTDTimeInput: require(path.join(assets, 'time-input.js')),
    setInterval(callback, ms) { intervals.set(ms, callback); return ms; }
  });
  const run = script => vm.runInContext(script, ctx);
  for (const script of ['i18n.js', 'app.js']) run(fs.readFileSync(path.join(assets, script), 'utf8'));
  await tick();
  return {
    element, state, document, writes, run, listeners, registrations, poll: () => run('poll()'),
    timer: async () => { state.time += 3000; intervals.get(3000)?.(); await tick(); },
    pair: async () => {
      element('pairingCode').value = 'test-code';
      await element('loginForm').listeners.submit({ preventDefault() {} });
      await tick();
    }
  };
}

test('UUIDv7 preserves all timestamp bytes and repeats an uncertain add only on explicit resubmission', async () => {
  const keys=[];
  const {run,element,poll,writes}=await browser({time:0x018FABCDEF12,capabilities:[...features,'queue.add'],
    intercept:r=>{
      if(r.route!=='/api/v1/queue/add')return;
      const requestId=r.options.headers['Idempotency-Key'];
      keys.push(requestId);
      if(keys.length===1)return Promise.reject(new Error('lost'));
      return json({apiVersion:1,requestId,added:1,duplicatesSkipped:0});
    }});
  assert.equal(run('admissionId(Date.now(),new Uint8Array(16).fill(255))'),'018fabcd-ef12-7fff-bfff-ffffffffffff');
  const send=()=>element('addForm').listeners.submit({preventDefault(){}});
  const url='https://example.test/clip';
  element('url').value=url;
  await send();
  await poll();
  assert.equal(keys.length,1);
  assert.equal(element('url').value,url);
  assert.match(keys[0],/^018fabcd-ef12-7[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
  await send();
  assert.equal(keys[0],keys[1]);
  assert.equal(element('url').value,'');
  element('url').value=url;
  await send();
  assert.notEqual(keys[1],keys[2]);
  assert.equal(run('uncertainAdds.size'),0);
  assert.equal(JSON.stringify(writes).includes(url),false);
});

test('validation rejections release only new keys and a later conflict never counts as success',async()=>{
  const seen=[];
  let reject=400;
  const {run,element}=await browser({capabilities:[...features,'queue.add'],intercept:r=>{
    if(r.route!=='/api/v1/queue/add')return;
    seen.push(r.options.headers['Idempotency-Key']);
    return reject ? json({},reject) : Promise.reject(new Error('lost'));
  }});
  const send=()=>element('addForm').listeners.submit({preventDefault(){}});
  for(let i=0;i<20;i++){element('url').value='invalid'+i;await send()}
  assert.equal(run('uncertainAdds.size'),0);
  element('url').value='https://example.test/clip';
  for(reject of [0,400,409])await send();
  assert.equal(seen.length,23);
  assert.equal(new Set(seen.slice(-3)).size,1);
  assert.equal(run('uncertainAdds.size'),1);
  assert.equal(element('url').value,'https://example.test/clip');
});

test('an offline submit never queues a mutation and logout discards uncertain requests', async () => {
  const {run,element,state,poll}=await browser({capabilities:[...features,'queue.add']});
  const send=()=>element('addForm').listeners.submit({preventDefault(){}});
  element('url').value='https://example.test/clip';
  run('navigator.onLine=false');
  await send();
  run('navigator.onLine=true');
  await poll();
  assert.equal(state.requests.filter(r=>r.options.method==='POST').length,0);
  await send();
  assert.equal(run('uncertainAdds.size'),1);
  await element('logout').listeners.click();
  assert.equal(run('uncertainAdds.size'),0);
  assert.equal(element('url').value,'');
});

test('only secure HTTPS registers the worker and losing connectivity gates all commands until negotiation', async () => {
  for (const options of [{secure:false},{protocol:'http:'}]) assert.deepEqual((await browser(options)).registrations,[]);
  const {registrations,listeners,run,element,state,poll,pair}=await browser();
  assert.deepEqual(registrations,[['/sw.js','/','none']]);
  run('navigator.onLine=false');
  listeners.offline();
  const previous=state.requests.length;
  assert.equal(run('renderedReads.size'),0);
  for(const id of ['addButton','pauseButton','connectButton','logout'])assert.equal(element(id).disabled,true);
  await run('action("/api/queue/resume")');
  await run('action("/api/queue/item","DELETE")');
  await run('setPriority("item","High")');
  await pair();await poll();
  run('navigator.onLine=true');
  await run('action("/api/queue/resume")');
  assert.equal(state.requests.length,previous);
  listeners.online();
  await tick();
  const resumed=state.requests.slice(previous);
  assert.deepEqual(resumed.slice(0,2).map(r=>r.route),['/api/auth-mode','/api/v1/capabilities']);
  assert.ok(resumed.every(r=>!r.options.method||r.options.method==='GET'));
  assert.equal(element('pauseButton').disabled,false);
  element('queueSearch').value=element('liveSearch').value='sensitive';
  await element('logout').listeners.click();
  for(const id of ['queueSearch','liveSearch','pairingCode'])assert.equal(element(id).value,'');
});

test('an installed client refuses insecure origins and anonymous mode',async()=>{
  for(const options of [{secure:false},{protocol:'http:'},{required:false,versions:null}]){
    const {state,element}=await browser({standalone:true,...options});
    assert.equal(element('dashboard').hidden,true);
    assert.equal(element('connectButton').disabled,true);
    assert.equal(state.requests.some(r=>r.route.startsWith('/api/')&&r.route!=='/api/auth-mode'),false);
  }
  assert.equal((await browser({standalone:true})).element('dashboard').hidden,false);
});

test('a headerless legacy host keeps its original paged contract, including explicit anonymous mode', async () => {
  for (const required of [true, false]) {
    const { element, state } = await browser({ versions: null, required, authenticated: required });
    assert.equal(element('dashboard').hidden, false);
    assert.equal(state.requests.filter(legacyRead).length, 3);
    assert.equal(state.requests.some(r => r.route.startsWith('/api/v1/')), false);
  }
});

test('negotiation precedes reads and conditional polling keeps only the current locale and page in memory', async () => {
  const { element, state, poll, writes } = await browser({ versions: '11, 1, 2' });
  const negotiation = state.requests.find(r => r.route === '/api/v1/capabilities');
  assert.deepEqual(negotiation.searchParams.getAll('require'), features);
  assert.ok(state.requests.indexOf(negotiation) < state.requests.findIndex(v1Read));
  assert.equal(element('dashboard').hidden, false);
  const renders = element('queue').replacements;
  await poll();
  const reads = state.requests.filter(v1Read);
  assert.equal(reads.length, 6);
  assert.ok(reads.every(r => r.options.cache === 'no-store' && r.options.credentials === 'same-origin'));
  assert.ok(reads.slice(-3).every(r => r.options.headers['If-None-Match'] === '"fixture-en"'));
  assert.equal(element('queue').replacements, renders);
  element('queueNext').listeners.click();
  await tick();
  const next = state.requests.filter(v1Read).slice(-3);
  const queue = next.find(r => r.route.includes('/queue/'));
  assert.equal(queue.searchParams.get('page'), '1');
  assert.equal(queue.options.headers['If-None-Match'], undefined);
  assert.ok(next.find(r => r.route.includes('/live/')).options.headers['If-None-Match']);
  element('language').value = 'pl';
  element('language').listeners.change();
  await tick();
  assert.ok(state.requests.filter(v1Read).slice(-3).every(r => !r.options.headers['If-None-Match']));
  assert.equal(state.requests.filter(r => r.route === '/api/v1/capabilities').length, 1);
  assert.equal(state.requests.some(legacyRead), false);
  assert.ok(writes.every(entry => entry.key === 'mtdRemoteLanguage'));
});

test('unauthorized and revoked clients stop privileged polling until pairing and negotiate a fresh session', async () => {
  const { state, pair, poll, element, run } = await browser({ authenticated: false });
  assert.equal(state.requests.some(v1Read), false);
  await poll();
  assert.equal(state.requests.filter(r => r.route === '/api/v1/capabilities').length, 1);
  await pair();
  assert.equal(element('dashboard').hidden, false);
  assert.equal(run('renderedReads.size'), 3);
  state.authenticated = false;
  await poll();
  assert.equal(element('dashboard').hidden, true);
  assert.equal(run('renderedReads.size'), 0);
  await pair();
  assert.equal(element('dashboard').hidden, false);
  assert.ok(state.requests.filter(v1Read).slice(-3).every(r => !r.options.headers['If-None-Match']));
  assert.equal(state.requests.some(legacyRead), false);
  await element('logout').listeners.click();
  assert.equal(run('renderedReads.size'), 0);
});

test('incompatible offers, denied requests, and disappearing advertisements never allow a silent downgrade', async () => {
  for (const initial of [
    { versions: '11,2' }, { versions: '' }, { capabilities: ['queue.page'] },
    ...[401, 403, 404, 406, 429, 503].map(status => ({
      intercept: r => r.route === '/api/v1/capabilities' && json({}, status)
    }))
  ]) {
    const { state, element, poll } = await browser(initial);
    await poll();
    assert.equal(element('dashboard').hidden, true);
    assert.equal(state.requests.some(legacyRead), false);
    assert.equal(state.requests.some(v1Read), false);
  }
  const { state, poll, element } = await browser();
  state.versions = null;
  await poll();
  assert.equal(element('connection').dataset.state, 'offline');
  assert.equal(state.requests.some(legacyRead), false);
  state.versions = '1';
  await poll();
  assert.equal(element('connection').dataset.state, 'online');
  assert.equal(state.requests.filter(r => r.route === '/api/v1/capabilities').length, 2);
});

test('unexpected version, oversized page and unsafe action identifiers are rejected before rendering', async () => {
  for (const override of [{ apiVersion: 2 }, { page: 1 }, { pageSize: 31 }, { items: Array(31).fill({}) },
    { items: [{ id: '../../anywhere' }] }]) {
    const { state, element } = await browser({
      intercept: r => r.route === '/api/v1/queue/page' && json({
        apiVersion: 1, page: 0, pageSize: 30, total: 31, items: [], ...override
      })
    });
    assert.equal(element('dashboard').hidden, true);
    assert.equal(element('queue').replacements, 0);
    assert.equal(state.requests.some(legacyRead), false);
  }
});

test('a late read after logout cannot resurrect private views or validators', async () => {
  const { state, element, poll, run } = await browser();
  let release;
  state.intercept = r => r.route === '/api/v1/queue/page' && new Promise(resolve => { release = resolve; });
  const pending = poll();
  await tick();
  await element('logout').listeners.click();
  release(json({ apiVersion: 1, page: 0, pageSize: 30, total: 0, items: [] }, 200, { ETag: '"expired"' }));
  await pending;
  assert.equal(element('dashboard').hidden, true);
  assert.equal(run('renderedReads.size'), 0);
});

test('visible idle polling stays within the host budget, pauses in the background and backs off on errors', async () => {
  const { state, document, timer } = await browser();
  for (let index = 1; index < 20; index++) await timer();
  assert.equal(state.requests.filter(v1Read).length, 60);
  assert.ok(state.requests.length <= 84);
  const before = state.requests.length;
  document.hidden = true;
  for (let index = 0; index < 20; index++) await timer();
  assert.equal(state.requests.length, before);
  document.hidden = false;
  state.intercept = r => r.route === '/api/auth-mode' && json({}, 429);
  for (let index = 0; index < 10; index++) await timer();
  assert.ok(state.requests.length > before && state.requests.length <= before + 4);
});

// Controlled deadlines use the same three-second steps as the polling clock.
// Interceptors deliberately ignore AbortSignal, including while reading a body.
async function timedBrowser(options = {}) {
  const timers = new Map();
  let elapsed = 0;
  const clock = {
    setTimeout(callback, delay) { timers.set(callback, elapsed + delay); return callback; },
    clearTimeout(callback) { timers.delete(callback); }
  };
  const b = await browser({ standalone: true, ...options, clock });
  async function step() {
    elapsed += 3000;
    for (const [callback, due] of timers) {
      if (due <= elapsed) { timers.delete(callback); callback(); }
    }
    await tick();
    await b.timer();
  }
  return { ...b, step, timers };
}

function holdRead(b, route, body = false) {
  let release, signal;
  const pending = new Promise(resolve => { release = resolve; });
  b.state.intercept = request => {
    if (request.route !== route) return;
    signal = request.options.signal;
    if (!body) return pending;
    const response = json({});
    response.json = () => pending;
    return response;
  };
  return { release, get signal() { return signal; } };
}

test('reconnect negotiates immediately while a previous page hangs for 20 ticks and never replays commands', async () => {
  const b = await timedBrowser();
  const old = holdRead(b, '/api/v1/queue/page');
  const pending = b.poll();
  await tick();
  b.run('navigator.onLine=false');
  b.listeners.offline();
  b.state.intercept = null;
  b.run('navigator.onLine=true');
  const before = b.state.requests.length;
  b.listeners.online();
  await tick();
  const immediate = b.run('connected');
  for (let i = 0; i < 20; i++) await b.step();
  const requests = b.state.requests.slice(before);
  assert.equal(requests.filter(v1Read).length, 63);
  assert.deepEqual(requests.slice(0, 2).map(r => r.route), ['/api/auth-mode', '/api/v1/capabilities']);
  assert.ok(requests.every(r => !r.options.method || r.options.method === 'GET'));
  assert.ok(immediate && old.signal.aborted);
  assert.equal(b.element('addButton').disabled, false);
  assert.equal(b.timers.size, 0);
  await pending;
  const page = b.element('queuePage').textContent;
  old.release(json({apiVersion:1, page:0, pageSize:30, total:0, items:[]}, 200, {ETag:'"late"'}));
  await tick();
  assert.equal(b.element('queuePage').textContent, page);
  assert.notEqual(b.run('renderedReads.get("queue").etag'), '"late"');
});

test('read deadlines include authorization, capabilities, page bodies and the fallback catalog', async () => {
  for (const route of ['/api/auth-mode', '/api/v1/capabilities', '/api/v1/live/page', '/locales.json']) {
    let signal, release;
    const pending = new Promise(resolve => { release = resolve; });
    const b = await timedBrowser({intercept: request => {
      if (request.route !== route) return;
      signal = request.options.signal;
      if (route !== '/api/v1/live/page') return pending;
      const response = json({});
      response.json = () => pending;
      return response;
    }});
    b.state.intercept = null;
    for (let i = 0; i < 3; i++) await b.step();
    assert.equal(b.state.requests.filter(r => r.route === route).length, 1);
    assert.equal(b.run('connected'), false);
    await b.step();
    assert.equal(signal?.aborted, true, route);
    await b.step();
    assert.equal(b.run('connected'), true, route);
    release(json({}, 401));
    await tick();
    assert.equal(b.element('dashboard').hidden, false);
    assert.equal(b.timers.size, 0);
    assert.ok(b.state.requests.every(r => r.options.method !== 'POST'));
  }
});

test('logout and revocation interrupt pending reads and late replies cannot reopen the dashboard', async () => {
  for (const status of [0, 401, 403]) {
    const b = await timedBrowser();
    const old = holdRead(b, '/api/v1/queue/page', true);
    const intercept = b.state.intercept;
    if (status) b.state.intercept = r => r.route === '/api/v1/live/page' ? json({}, status) : intercept(r);
    const pending = b.poll();
    await tick();
    if (!status) await b.element('logout').listeners.click();
    assert.equal(old.signal?.aborted, true);
    await pending;
    assert.equal(b.element('dashboard').hidden, true);
    b.state.intercept = null;
    const before = b.state.requests.length;
    old.release({apiVersion:1, page:0, pageSize:30, total:0, items:[]});
    for (let i = 0; i < 20; i++) await b.step();
    assert.ok(b.state.requests.slice(before).every(r => r.route === '/api/auth-mode'));
    assert.equal(b.run('renderedReads.size'), 0);
    assert.equal(b.element('dashboard').hidden, true);
    assert.equal(b.timers.size, 0);
    await b.pair();
    assert.equal(b.element('dashboard').hidden, false);
  }
});

test('late authorization cannot cancel or unlock an in-flight poll in the new session', async () => {
  const b = await timedBrowser();
  const old = holdRead(b, '/api/auth-mode');
  const pending = b.poll();
  await tick();
  b.listeners.offline();
  const current = holdRead(b, '/api/v1/queue/page');
  b.listeners.online();
  await tick();
  assert.equal(current.signal?.aborted, false);
  old.release(json({}, 403));
  await pending;
  const count = b.state.requests.length;
  await b.step();
  assert.equal(b.state.requests.length, count);
  assert.equal(current.signal.aborted, false);
  current.release(json({apiVersion:1, page:0, pageSize:30, total:30, items:[]}));
  await tick();
  assert.equal(b.run('connected'), true);
  assert.equal(b.element('dashboard').hidden, false);
  assert.equal(b.timers.size, 0);
});

function send(b, url) {
  b.element('url').value = url;
  return b.element('addForm').listeners.submit({preventDefault() {}});
}

test('queue receipts distinguish full, partial and duplicate-only results in English and Polish on both routes', async () => {
  for (const versions of ['1', null]) {
    let payload;
    const b = await browser({versions, capabilities: [...features, 'queue.add'], intercept: r => {
      if (r.route !== (versions ? '/api/v1/queue/add' : '/api/queue/add')) return;
      return json({apiVersion:1, requestId:r.options.headers['Idempotency-Key'], ...payload});
    }});
    for (const [language, empty, added, skipped, caution] of [
      ['en', 'Nothing was added.', 'Added to queue', 'Duplicates skipped', 'experimental'],
      ['pl', 'Nic nie dodano.', 'Dodano do kolejki', 'Pominięte duplikaty', 'eksperymentaln']
    ]) {
      b.element('language').value = language;
      b.element('language').listeners.change();
      await tick();
      for (const [count, duplicates] of [[0, 1], [2, 1], [1, 0], [0, 0]]) {
        for (const warning of [null, 'sponsorblock-remove-experimental']) {
          payload = {added:count, duplicatesSkipped:duplicates, warning};
          const url = 'https://example.test/playlist';
          await send(b, url);
          const text = b.element('message').textContent;
          const expected = count ? added + ' (' + count + ').' : empty;
          assert.ok(text.startsWith(expected + ' ' + skipped + ' (' + duplicates + ').'), text);
          assert.equal(text.includes(caution), !!warning, text);
          if (!count) assert.ok(!text.includes(added), text);
          assert.equal(b.element('url').value, count ? '' : url);
          assert.equal(b.run('uncertainAdds.size'), 0);
        }
      }
    }
  }
});

test('a lost confirmation and explicit replay show the original counts and warning after a single admission', async () => {
  const keys = [], committed = new Map();
  let created = 0;
  const b = await browser({capabilities: [...features, 'queue.add'], intercept: r => {
    if (r.route !== '/api/v1/queue/add') return;
    const requestId = r.options.headers['Idempotency-Key'];
    keys.push(requestId);
    if (!committed.has(requestId)) {
      committed.set(requestId, {apiVersion:1, requestId, added:2, duplicatesSkipped:1, warning:'sponsorblock-remove-experimental'});
      created += 2;
      return Promise.reject(new Error('lost'));
    }
    return json(committed.get(requestId));
  }});
  const url = 'https://example.test/playlist';
  await send(b, url);
  assert.equal(b.element('url').value, url);
  b.listeners.offline();
  b.listeners.online();
  await tick();
  assert.equal(keys.length, 1);
  await send(b, url);
  assert.equal(keys.length, 2);
  assert.equal(keys[0], keys[1]);
  assert.equal(created, 2);
  assert.equal(b.run('uncertainAdds.size'), 0);
  assert.match(b.element('message').textContent, /^Added to queue \(2\)\. Duplicates skipped \(1\)\..*experimental/);
});

test('uncertain receipts survive 401, pairing and expiry without automatically retrying any of the 16 commands', async () => {
  for (const retry of [410, 429]) {
    const keys = [];
    const b = await browser({capabilities: [...features, 'queue.add'], intercept: r => {
      if (r.route !== '/api/v1/queue/add') return;
      keys.push(r.options.headers['Idempotency-Key']);
      if (keys.length > 16) return retry === 410 ? json({error:'idempotency-expired'}, 410) : new Response(null, {status:429});
      return Promise.reject(new Error('lost'));
    }});
    const url = 'https://example.test/clip/';
    for (let i = 0; i < 16; i++) {
      await send(b, url + i);
      b.state.time += 60000;
    }
    b.state.time += 25 * 60 * 60 * 1000;
    b.state.authenticated = false;
    await b.poll();
    assert.equal(b.element('dashboard').hidden, true);
    assert.equal(b.run('uncertainAdds.size'), 16);
    await b.pair();
    assert.equal(keys.length, 16);
    await send(b, url + 0);
    assert.equal(keys[16], keys[0]);
    assert.equal(b.run('uncertainAdds.size'), 16);
    await send(b, url + 16);
    assert.equal(keys.length, 17);
    assert.equal(b.element('url').value, url + 16);
  }
});

test('a v1 advertisement survives a timeout while parsing the authorization response', async () => {
  const b = await timedBrowser({versions:null, standalone:false, intercept:r => {
    if (r.route !== '/api/auth-mode') return;
    const response = json({}, 200, {'X-MTD-API-Versions':'1'});
    response.json = () => new Promise(() => {});
    return response;
  }});
  b.state.intercept = null;
  for (let i = 0; i < 6; i++) await b.step();
  assert.ok(b.state.requests.filter(r => r.route === '/api/auth-mode').length > 1);
  assert.equal(b.state.requests.some(legacyRead), false);
  assert.equal(b.element('dashboard').hidden, true);
  b.state.versions = '1';
  await b.poll();
  assert.equal(b.element('dashboard').hidden, false);
});

test('malformed counters or warnings do not consume an uncertain key or claim success', async () => {
  const keys = [];
  let override;
  const b = await browser({capabilities: [...features, 'queue.add'], intercept:r => {
    if (r.route !== '/api/v1/queue/add') return;
    const requestId = r.options.headers['Idempotency-Key'];
    keys.push(requestId);
    return json({apiVersion:1, requestId, added:1, duplicatesSkipped:0, ...override});
  }});
  const url = 'https://example.test/clip';
  for (override of [{added:-1}, {duplicatesSkipped:1.5}, {requestId:'other'}, {warning:'unknown'}]) {
    await send(b, url);
    assert.equal(b.element('url').value, url);
    assert.equal(b.run('uncertainAdds.size'), 1);
    assert.equal(b.element('message').textContent, b.run('t("failed")'));
  }
  assert.equal(new Set(keys).size, 1);
});

test('a confirmed admission survives a failed follow-up GET alongside the connection notice', async () => {
  for (const added of [0, 2]) {
    const b = await browser({capabilities: [...features, 'queue.add']});
    b.state.intercept = r => {
      if (r.route === '/api/v1/queue/add')
        return json({apiVersion:1, requestId:r.options.headers['Idempotency-Key'], added, duplicatesSkipped:1,
          warning:'sponsorblock-remove-experimental'});
      if (r.route === '/api/v1/queue/page') return json({}, 503);
    };
    const url = 'https://example.test/playlist';
    await send(b, url);
    assert.equal(b.element('connectionNotice').hidden, false);
    const text = b.element('message').textContent;
    assert.ok(text.startsWith(added ? 'Added to queue (2).' : 'Nothing was added.'), text);
    assert.match(text, /Duplicates skipped \(1\)\..*experimental/);
    assert.equal(b.element('url').value, added ? '' : url);
    assert.equal(b.run('uncertainAdds.size'), 0);
    b.state.intercept = null;
    await b.poll();
    assert.equal(b.element('connectionNotice').hidden, true);
    assert.equal(b.element('message').textContent, text);
    assert.equal(b.state.requests.filter(r => r.options.method === 'POST').length, 1);
    b.state.authenticated = false;
    await b.poll();
    assert.equal(b.element('message').textContent, '');
  }
});

test('obsolete POST replies and transport errors cannot overwrite messages after reconnect', async () => {
  for (const outcome of [200, 401, 'lost']) {
    const b = await browser({capabilities: [...features, 'queue.add']});
    let release, key;
    b.state.intercept = r => {
      if (r.route !== '/api/v1/queue/add') return;
      key = r.options.headers['Idempotency-Key'];
      return new Promise((resolve, reject) => {
        release = () => outcome === 'lost' ? reject(new Error('lost')) :
          resolve(json({apiVersion:1, requestId:key, added:1, duplicatesSkipped:0}, outcome));
      });
    };
    const url = 'https://example.test/clip';
    const pending = send(b, url);
    await tick();
    b.listeners.offline();
    b.listeners.online();
    await tick();
    assert.equal(b.run('connected'), true);
    b.run('message("invalid")');
    const current = b.element('message').textContent;
    release();
    await pending;
    assert.equal(b.element('message').textContent, current);
    assert.equal(b.element('dashboard').hidden, false);
    assert.equal(b.element('url').value, url);
    assert.equal(pendingKeys(b)[0], key);
    assert.equal(b.state.requests.filter(r => r.options.method === 'POST').length, 1);
  }
});

test('an active session still requests pairing after a rejected command', async () => {
  const b = await browser({capabilities: [...features, 'queue.add']});
  b.state.intercept = r => r.route === '/api/v1/queue/add' && json({}, 401);
  await send(b, 'https://example.test/clip');
  assert.equal(b.element('dashboard').hidden, true);
  assert.equal(b.element('message').textContent, b.run('t("auth")'));
  assert.equal(b.run('uncertainAdds.size'), 1);
});

function pendingKeys(b) {
  return Array.from(b.run('uncertainAdds.values()'), value => value.id ?? value);
}
function pendingRows(b) { return b.element('pendingList').children; }
function rowText(row) { return [row.textContent, ...row.children.map(rowText)].join(' '); }
function pendingButton(b, index, label) {
  const button = pendingRows(b)[index]?.children.find(node => node.textContent === b.run('t("' + label + '")'));
  assert.ok(button, label);
  return button;
}
function pendingBrowser(whenAdding) {
  return browser({capabilities: [...features, 'queue.add'], intercept: r => {
    if (r.route === '/api/v1/queue/add') return whenAdding(r.options);
  }});
}
const addPosts = b => b.state.requests.filter(r => r.route === '/api/v1/queue/add');
const missingReply = () => Promise.reject(new Error('lost'));
const refusal = () => new Response(null, {status:429});
const receipt = options => json({
  apiVersion:1, requestId:options.headers['Idempotency-Key'], added:1, duplicatesSkipped:0
});
const syntheticUrl = index => 'https://youtu.be/sensitive-id-' + index + '?token=private-canary#private-fragment';

test('R2: 16 fresh 429 refusals leave all slots free after 120 seconds, but retry refusal stays uncertain', async () => {
  let phase = 'refuse';
  const b = await pendingBrowser(options => phase === 'accept' ? receipt(options) :
    phase === 'lost' ? missingReply() : refusal());
  for (let i=0; i<16; i++) await send(b, syntheticUrl(i));
  for (let i=0; i<40; i++) await b.timer();
  assert.equal(addPosts(b).length,16);
  assert.equal(pendingKeys(b).length,0);
  assert.equal(b.element('message').textContent,b.run('t("pendingRefused")'));
  assert.equal(b.element('url').value,syntheticUrl(15));
  phase='lost';
  await send(b,syntheticUrl(16));
  const keys=pendingKeys(b);
  assert.equal(keys.length,1);
  phase='refuse';
  await send(b,syntheticUrl(16));
  assert.deepEqual(pendingKeys(b),keys);
  assert.equal(addPosts(b).at(-1).options.headers['Idempotency-Key'],keys[0]);
  assert.match(rowText(pendingRows(b)[0]),/Outcome unknown/);
  phase='accept';
  await send(b,syntheticUrl(17));
  assert.deepEqual(pendingKeys(b),keys);
  assert.equal(addPosts(b).length,19);
});

test('R2: 16 lost confirmations, 25h, 401, pair, 410, cancel and clear one attempt without a write', async () => {
  let phase='lost';
  const b = await pendingBrowser(options => phase === 'lost' ? missingReply() :
    phase === 'expired' ? json({error:'idempotency-expired'},410) : receipt(options));
  for (let i=0; i<16; i++) {
    await send(b,syntheticUrl(i));
    b.state.time += 60_000;
  }
  const keys=pendingKeys(b);
  assert.equal(new Set(keys).size,16);
  const draft=syntheticUrl(17);
  await send(b,draft);
  assert.equal(addPosts(b).length,16);
  assert.equal(b.element('url').value,draft);
  assert.equal(b.element('message').textContent,b.run('t("pendingFull")'));
  assert.equal(b.element('pendingPanel').hidden,false);
  assert.match(b.element('pendingHeading').textContent,/16\s*\/\s*16/);
  assert.equal(pendingRows(b).length,16);
  const list=rowText(b.element('pendingList'));
  assert.match(list,/#6/);
  assert.match(list,/\d+:\d+/);
  assert.doesNotMatch(list,/sensitive-id|token|private-|https|youtu\.be/);
  assert.ok(keys.every(key=>!list.includes(key)));
  assert.equal(b.writes.length,0);

  b.state.time+=25*60*60*1000;
  b.state.authenticated=false;
  await b.poll();
  assert.equal(b.element('dashboard').hidden,true);
  assert.equal(b.element('pendingPanel').hidden,true);
  assert.equal(pendingRows(b).length,0);
  assert.deepEqual(pendingKeys(b),keys);
  await b.pair();
  assert.deepEqual(pendingKeys(b),keys);
  assert.equal(addPosts(b).length,16);

  const prompts=[];
  b.state.confirm=text=>{prompts.push(text);return false;};
  await pendingButton(b,5,'retry').listeners.click();
  assert.equal(addPosts(b).length,16);
  assert.deepEqual(pendingKeys(b),keys);
  assert.match(prompts.at(-1),/same PC and profile/);
  phase='expired';
  b.state.confirm=()=>true;
  await pendingButton(b,5,'retry').listeners.click();
  assert.equal(addPosts(b).length,17);
  assert.equal(addPosts(b)[16].options.headers['Idempotency-Key'],keys[5]);
  assert.equal(addPosts(b)[16].options.body,addPosts(b)[5].options.body);
  assert.match(rowText(pendingRows(b)[5]),/expired.*unknown.*queue.*History/i);
  assert.equal(pendingRows(b)[5].children.some(node=>node.textContent==='Retry'),false);
  assert.deepEqual(pendingKeys(b),keys);
  const before=b.state.requests.length;
  b.state.confirm=text=>{prompts.push(text);return false;};
  const clear=pendingButton(b,5,'pendingRelease');
  clear.listeners.click();
  assert.deepEqual(pendingKeys(b),keys);
  assert.match(prompts.at(-1),/duplicate/);
  assert.ok(prompts.every(text=>!/(private-|token|sensitive-id)/.test(text)));
  b.state.confirm=()=>true;
  clear.listeners.click();
  clear.listeners.click();
  assert.equal(b.state.requests.length,before);
  assert.deepEqual(pendingKeys(b),keys.filter((_,i)=>i!==5));
  assert.equal(b.element('url').value,draft);
  assert.doesNotMatch(b.element('message').textContent,/Added to queue/);
  await b.poll();
  assert.equal(addPosts(b).length,17);
  phase='accept';
  await b.element('addForm').listeners.submit({preventDefault(){}});
  assert.equal(addPosts(b).length,18);
  assert.equal(JSON.parse(addPosts(b)[17].options.body).url,draft);
  assert.ok(!keys.includes(addPosts(b)[17].options.headers['Idempotency-Key']));
  assert.deepEqual(pendingKeys(b),keys.filter((_,i)=>i!==5));
  await b.element('logout').listeners.click();
  assert.deepEqual(pendingKeys(b),[]);
  assert.equal(pendingRows(b).length,0);
  assert.equal(b.element('url').value,'');
});

test('R2: revalidate origin, secure context and queue.add permission before disclosing a previous body', async () => {
  for (const change of ['origin','context','permission','revoked','offline','denied']) {
    const b=await pendingBrowser(missingReply);
    await send(b,syntheticUrl(0));
    const keys=pendingKeys(b);
    if(change==='origin')b.run('location.origin="https://127.0.0.1:9414"');
    if(change==='context')b.run('isSecureContext=false');
    if(change==='permission')b.state.capabilities=features;
    if(change==='revoked')b.state.authenticated=false;
    if(change==='offline')b.listeners.offline();
    if(change==='denied')b.state.intercept=r=>r.route==='/api/v1/status'&&json({},403);
    await send(b,syntheticUrl(0));
    assert.equal(addPosts(b).length,1,change);
    assert.deepEqual(pendingKeys(b),keys);
    if(change==='revoked'||change==='denied')assert.equal(b.element('dashboard').hidden,true);
  }
});

test('R2: double retry sends exactly the immutable selection and does not erase another URL or command', async () => {
  let accept=false;
  const b=await pendingBrowser(options=>accept?receipt(options):missingReply());
  b.element('quality').value='720';
  await send(b,syntheticUrl(0));
  b.element('quality').value='360';
  await send(b,syntheticUrl(1));
  const keys=pendingKeys(b);
  const retry=pendingButton(b,0,'retry');
  b.element('url').value=syntheticUrl(2);
  accept=true;
  const first=retry.listeners.click();
  const second=retry.listeners.click();
  await Promise.all([first,second]);
  await retry.listeners.click();
  const posts=addPosts(b);
  assert.equal(posts.length,3);
  assert.equal(posts[2].options.body,posts[0].options.body);
  assert.equal(posts[2].options.headers['Idempotency-Key'],keys[0]);
  assert.deepEqual(pendingKeys(b),[keys[1]]);
  assert.equal(b.element('url').value,syntheticUrl(2));
  assert.equal(b.element('quality').value,'360');
  assert.match(b.element('message').textContent,/Added to queue \(1\)/);
});

test('R2: late replies after reconnection cannot remove a new command or hold the submit lock', async () => {
  let release;
  const b=await pendingBrowser(options=>release?missingReply():new Promise(resolve=>{release=()=>resolve(receipt(options));}));
  const old=send(b,syntheticUrl(1));
  await tick();
  b.listeners.offline();
  b.listeners.online();
  await tick();
  await send(b,syntheticUrl(2));
  release();
  await old;
  assert.equal(addPosts(b).length,2);
  assert.equal(pendingKeys(b).length,2);
  assert.equal(b.element('url').value,syntheticUrl(2));
  assert.equal(b.writes.length,0);
});

test('R2: after 120 seconds a stalled POST releases only the UI lock, keeping its ID despite a late reply', async () => {
  let release;
  const b=await timedBrowser({capabilities:[...features,'queue.add'],intercept:r=>{
    if(r.route!=='/api/v1/queue/add')return;
    if(release)return receipt(r.options);
    return new Promise(resolve=>{release=()=>resolve(receipt(r.options));});
  }});
  const pending=send(b,syntheticUrl(1));
  await tick();
  const keys=pendingKeys(b);
  for(let i=0;i<39;i++)await b.step();
  assert.equal(b.run('adding'),true);
  assert.equal(b.run('connected'),true);
  await b.step();
  const unlocked=!b.run('adding');
  const sent=addPosts(b).length;
  release();
  await pending;
  assert.equal(unlocked,true);
  assert.equal(sent,1);
  assert.deepEqual(pendingKeys(b),keys);
  assert.equal(b.run('admissionNotice'),null);
  assert.equal(b.element('url').value,syntheticUrl(1));
  await pendingButton(b,0,'retry').listeners.click();
  assert.equal(addPosts(b).length,2);
  assert.equal(addPosts(b)[1].options.headers['Idempotency-Key'],keys[0]);
  assert.deepEqual(pendingKeys(b),[]);
  assert.equal(b.element('url').value,'');
});

test('R2: ambiguous 429 metadata or a transport exception with status 429 cannot free a key',async()=>{
  for(const respond of [()=>json({error:'unknown-host'},429),()=>Promise.reject({status:429})]){
    const b=await pendingBrowser(respond);
    await send(b,syntheticUrl(1));
    assert.equal(pendingKeys(b).length,1);
    assert.equal(b.element('url').value,syntheticUrl(1));
  }
});

test('R2: legacy requests without an idempotency key retain their original submit lock until completion',async()=>{
  let release,posts=0;
  const b=await browser({versions:null,intercept:r=>{
    if(r.route!=='/api/queue/add')return;
    if(++posts>1)return json({added:1,duplicatesSkipped:0});
    return new Promise(resolve=>{release=()=>resolve(json({added:1,duplicatesSkipped:0}));});
  }});
  const original=send(b,syntheticUrl(1));
  await tick();
  b.listeners.offline();
  b.listeners.online();
  await tick();
  await send(b,syntheticUrl(2));
  release();
  await original;
  assert.equal(posts,1);
  assert.equal(b.element('url').value,syntheticUrl(2));
  assert.equal(b.run('adding'),false);
  assert.deepEqual(pendingKeys(b),[]);
});

test('R2: only a first explicit preset refusal is final, never a conflicting key or a retry',async()=>{
  let outcome='presetUnavailable';
  const b=await pendingBrowser(()=>outcome?json({error:outcome},409):missingReply());
  b.element('namedPreset').value='12345678-1234-1234-1234-123456789012';
  await send(b,syntheticUrl(1));
  assert.equal(b.element('message').textContent,b.run('t("presetUnavailable")'));
  assert.equal(b.element('url').value,syntheticUrl(1));
  assert.equal(pendingKeys(b).length,0);
  outcome='idempotency-conflict';
  await send(b,syntheticUrl(2));
  assert.equal(pendingKeys(b).length,1);
  outcome=null;
  await send(b,syntheticUrl(3));
  const keys=pendingKeys(b);
  assert.equal(keys.length,2);
  outcome='presetUnavailable';
  await send(b,syntheticUrl(3));
  assert.deepEqual(pendingKeys(b),keys);
  assert.equal(addPosts(b).at(-1).options.headers['Idempotency-Key'],keys[1]);
  assert.equal(b.element('message').textContent,b.run('t("pendingUnknown")'));
});
