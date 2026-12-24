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
      append() {}, closest() { return null; }, setAttribute() {},
      replaceChildren() { this.replacements++; },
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
    } }, location: { protocol: state.protocol || 'https:' }, isSecureContext: state.secure ?? true,
    addEventListener(name, callback) { listeners[name] = callback; },
    localStorage: { getItem() {}, setItem(key, value) { writes.push({ key, value }); } },
    sessionStorage: { removeItem() {} }, URL, URLSearchParams, fetch, crypto: require('node:crypto').webcrypto,
    Date: class extends Date { static now() { return state.time; } },
    MTDTimeInput: require(path.join(assets, 'time-input.js')),
    setInterval(callback, ms) { intervals.set(ms, callback); return ms; }
  });
  const run = script => vm.runInContext(script, ctx);
  for (const script of ['i18n.js', 'app.js']) run(fs.readFileSync(path.join(assets, script), 'utf8'));
  await tick();
  return {
    element, state, document, writes, run, listeners, registrations, poll: () => run('poll()'),
    timer: async () => { state.time += 3000; intervals.get(3000)(); await tick(); },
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
