const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const http = require('node:http');
const os = require('node:os');
const path = require('node:path');
const { spawn } = require('node:child_process');
const { once } = require('node:events');
const { setTimeout: delay } = require('node:timers/promises');

const assets = path.resolve(__dirname, '../ModernTubeDownloader/WebRemote/wwwroot');
const assetTypes = { '.js': 'text/javascript', '.css': 'text/css', '.html': 'text/html' };
const allowed = new Set(['/index.html', '/app.js', '/app.css', '/time-input.js', '/time-input.css', '/i18n.js', '/support.js', '/remote-queue.css']);
const job = { id: 'test-job', position: 1, title: 'Synthetic transfer with a long title',
    status: 'Queued', statusText: 'Queued', priority: 'Normal', priorityText: 'Normal', progress: 0 };
const live = { id: 'live-fixture', title: 'Studio session · synthetic LIVE', state: 'Recording', stateText: 'Recording', isActive: true,
    recordedSeconds: 127, bytes: 42 * 1048576, quality: '720p', partsCount: 2 };
const captures = process.env.MTD_STAGE6B_EVIDENCE;
let disconnected = false, paired = true, eligible = true, posts = 0, pairs = 0;
const pageRequests = [];

function respond(response, status, value) {
    response.writeHead(status, { 'Content-Type': 'application/json', 'Cache-Control': 'no-store' });
    response.end(JSON.stringify(value));
}

const server = http.createServer(async (request, response) => {
    const url = new URL(request.url, 'http://127.0.0.1');
    let route = url.pathname;
    if (route === '/') route = '/index.html';
    if (allowed.has(route)) {
        response.writeHead(200, { 'Content-Type': assetTypes[path.extname(route)] });
        response.end(await fs.readFile(path.join(assets, route.slice(1))));
        return;
    }
    if (route === '/locales.json') return respond(response, 404, {});
    if (route === '/api/auth-mode') return disconnected ? respond(response, 503, {}) :
        respond(response, 200, { authenticationRequired: true, desktopLanguage: 'en' });
    if (route === '/api/pair') { pairs++; paired = true; return respond(response, 200, {}); }
    if (!paired) return respond(response, 401, {});
    if (route === '/api/status')
        return respond(response, 200, { paused: false, authenticationRequired: true, readiness: {
            engine: 'Ready', ytDlp: true, ffmpeg: true, deno: true, storageBlocked: false, queueBlock: null, active: 2
        } });
    if (route === '/api/queue/page') {
        pageRequests.push(url.searchParams.toString());
        const page = Number(url.searchParams.get('page'));
        const item = eligible ? job : { ...job, status: 'DownloadingVideo', statusText: 'Downloading', progress: 40 };
        return respond(response, 200, { page, pageSize: 30, total: 62, items: page === 0 ? [item,
            { ...job, id: 'completed-fixture', position: 2, title: 'Archive session', status: 'Completed', statusText: 'Completed', progress: 100 },
            { ...job, id: 'scheduled-fixture', position: 3, title: 'Scheduled interview', status: 'Scheduled', statusText: 'Scheduled', priority: 'High', priorityText: 'High' }
        ] : [{ ...item, position: page * 30 + 1 }] });
    }
    if (route === '/api/live/page') return respond(response, 200, {
        page: Number(url.searchParams.get('page')), pageSize: 30, total: 31, items: [live]
    });
    if (route === '/api/queue/presets') return respond(response, 200, [{ id: 'mtd-fixture-archive', name: 'Archive · subtitles and metadata' }]);
    if (route.endsWith('/priority') && request.method === 'POST') {
        posts++;
        if (!eligible) return respond(response, 409, {});
        await delay(150);
        job.priority = job.priorityText = 'High';
        return respond(response, 200, {});
    }
    return respond(response, 404, {});
});

async function eventually(check, timeout = 10000) {
    const deadline = Date.now() + timeout;
    while (Date.now() < deadline) {
        const value = await check();
        if (value) return value;
        await delay(40);
    }
    throw new Error('The requested headless state did not arrive.');
}

// A disposable Kestrel host supplies a synthetic, one-time pairing code via stdin.
// Chromium permits a worker on loopback. Register it explicitly for this test,
// keeping the product's HTTPS-only registration rule unchanged.
async function exerciseShell(origin, send, run) {
    assert.match(origin, /^http:\/\/127\.0\.0\.1:[1-9][0-9]{0,4}$/);
    let code = '';
    for await (const chunk of process.stdin) code += chunk;
    await send('Network.enable');
    await send('Page.navigate', {url: origin + '/'});
    await eventually(() => run("document.getElementById('connectButton')?.disabled === false"));
    assert.equal(await run('!!navigator.serviceWorker.controller'), false);
    await run("navigator.serviceWorker.register('/sw.js',{scope:'/',updateViaCache:'none'}).then(()=>true)");
    await eventually(() => run('!!navigator.serviceWorker.controller'));
    const cachePaths = () => run(`(async()=>{
        const names=await caches.keys();
        if(names.length!==1||!/^mtd-remote-shell-[a-f0-9]{64}$/.test(names[0]))return [];
        return (await (await caches.open(names[0])).keys()).map(r=>r.url.slice(location.origin.length)).sort();
    })()`);
    const expected = ['/', '/app.css', '/app.js', '/i18n.js', '/support.js', '/time-input.css', '/time-input.js',
        '/remote-queue.css', '/locales.json', '/manifest.webmanifest','/icon-192.png','/icon-512.png','/icon-maskable-512.png'].sort();
    assert.deepEqual(await cachePaths(),expected);
    const pair = value => run(`$('pairingCode').value=${JSON.stringify(value)}; $('loginForm').requestSubmit()`);
    await pair('invalid');
    await eventually(()=>run("!!$('message').textContent && !$('connectButton').disabled"));
    assert.equal(await run("$('dashboard').hidden"),true);
    await pair(code.trim());
    code = '';
    await eventually(()=>run("!$('dashboard').hidden && connected && negotiated"));
    await run("$('url').value='https://example.test/never-send'; $('queueSearch').value='private-marker';");
    const network = offline => send('Network.emulateNetworkConditions', {
        offline, latency:0, downloadThroughput:-1, uploadThroughput:-1
    });
    await network(true);
    await eventually(()=>run("!navigator.onLine && $('addButton').disabled && $('pauseButton').disabled"));
    await run("$('addForm').requestSubmit();$('pauseButton').click()");
    await send('Page.reload');
    await eventually(()=>run("typeof connected==='boolean' && !navigator.onLine && !connected && $('url').value==='' && $('dashboard').hidden"));
    assert.deepEqual(await cachePaths(),expected);
    await network(false);
    await eventually(()=>run("!$('dashboard').hidden && connected && negotiated"));
    await run("$('logout').click()");
    await eventually(()=>run("$('dashboard').hidden && renderedReads.size===0 && uncertainAdds.size===0"));
    assert.equal(await run("fetch('/api/v1/status',{cache:'no-store'}).then(r=>r.status)"),401);
    assert.deepEqual(await cachePaths(),expected);
    assert.equal(await run("Object.keys(sessionStorage).length===0 && Object.keys(localStorage).every(k=>k==='mtdRemoteLanguage')"),true);
    assert.equal(await run('navigator.serviceWorker.getRegistration().then(r=>r.unregister())'),true);
    console.log('public shell 13/13, offline reload, reconnect and logout passed');
}

async function main() {
    const executable = process.argv[2];
    if (!executable) throw new Error('Pass the absolute path to the Chromium executable.');
    const tempRoot = await fs.realpath(os.tmpdir());
    const profile = await fs.mkdtemp(path.join(tempRoot, 'mtd-remote-ui-'));
    server.listen(0, '127.0.0.1');
    await once(server, 'listening');
    const child = spawn(executable, ['--headless=new', '--remote-debugging-port=0', '--no-first-run',
        '--disable-background-networking', '--disable-component-update', `--user-data-dir=${profile}`, 'about:blank'],
        { windowsHide: true, stdio: 'ignore' });
    let socket;
    try {
        const port = await eventually(async () => {
            try { return (await fs.readFile(path.join(profile, 'DevToolsActivePort'), 'utf8')).split(/\r?\n/)[0]; }
            catch { return undefined; }
        });
        const targets = await (await fetch(`http://127.0.0.1:${port}/json/list`)).json();
        socket = new WebSocket(targets.find(target => target.type === 'page').webSocketDebuggerUrl);
        await once(socket, 'open');
        let next = 0;
        const pending = new Map();
        socket.addEventListener('message', event => {
            const result = JSON.parse(event.data), task = pending.get(result.id);
            if (!task) return;
            pending.delete(result.id);
            if (result.error) task.reject(new Error(result.error.message)); else task.resolve(result.result);
        });
        const send = (method, params = {}) => new Promise((resolve, reject) => {
            pending.set(++next, { resolve, reject });
            socket.send(JSON.stringify({ id: next, method, params }));
        });
        const run = async expression => {
            const response = await send('Runtime.evaluate', { expression, returnByValue: true, awaitPromise: true });
            if (response.exceptionDetails) throw new Error(response.exceptionDetails.exception?.description || response.exceptionDetails.text);
            return response.result.value;
        };
        const visible = id => `!document.getElementById(${JSON.stringify(id)}).hidden`;
        async function capture(name) {
            const { data } = await send('Page.captureScreenshot', { format: 'png', captureBeyondViewport: false });
            await fs.writeFile(path.join(captures, name), Buffer.from(data, 'base64'));
        }
        const widthResults = [];
        await send('Page.enable');
        if (process.argv[3]) {
            await exerciseShell(process.argv[3], send, run);
            await send('Browser.close').catch(() => undefined);
            return;
        }
        await send('Page.addScriptToEvaluateOnNewDocument', { source: `
            window.supportRecorder = { attempts: 0, opened: [], copied: [], blocked: false };
            window.open = (url, target) => {
                supportRecorder.attempts++;
                if (url !== '' || target !== '_blank') throw new Error('Unexpected window request');
                if (supportRecorder.blocked) return null;
                const tab = { opener: window, location: { replace: address => {
                    if (tab.opener !== null) throw new Error('Tab still has an opener');
                    supportRecorder.opened.push(address);
                }} };
                return tab;
            };
            Object.defineProperty(navigator, 'clipboard', {value: {writeText: async address => supportRecorder.copied.push(address)}});
        ` });
        await send('Page.navigate', { url: `http://127.0.0.1:${server.address().port}/` });
        await eventually(() => run(`document.getElementById('readinessPanel') && ${visible('dashboard')} && ${visible('readinessPanel')}`));
        for (const width of [320, 360, 390, 430]) {
            await send('Emulation.setDeviceMetricsOverride', { width, height: 900, deviceScaleFactor: 1, mobile: true });
            const geometry = await run(`new Promise(resolve => requestAnimationFrame(() => resolve({
                viewport: innerWidth, document: document.documentElement.scrollWidth,
                controls: Array.from(document.querySelectorAll('#readinessPanel,#queueFilters,#queueNext,[data-priority-editor] select,#supportPanel,#supportAction'))
                  .every(control => { const bounds = control.getBoundingClientRect(); return bounds.left >= 0 && bounds.right <= innerWidth && bounds.width > 0; })
            })))`);
            assert.deepEqual(geometry, { viewport: width, document: width, controls: true });
            if (captures && [320, 430].includes(width)) {
                await fs.mkdir(captures, { recursive: true });
                await run('window.scrollTo(0,0)');
                await capture("remote-" + width + ".png");
                if (width === 430) {
                    await eventually(() => run("!!document.querySelector('[data-priority-editor] select')"));
                    await run("document.getElementById('queueHeading').scrollIntoView()");
                    await capture("remote-430-queue.png");
                    await run('window.scrollTo(0,0)');
                }
            }
            widthResults.push(geometry);
        }
        const supportUrl = 'https://ko-fi.com/programajsterofficial';
        const pressEnter = async () => {
            for (const type of ['keyDown', 'keyUp'])
                await send('Input.dispatchKeyEvent', { type, key: 'Enter', code: 'Enter', windowsVirtualKeyCode: 13, text: type === 'keyDown' ? '\r' : '' });
        };
        assert.equal(await run("supportRecorder.attempts"), 0);
        assert.equal(await run("$('supportAction').textContent"), 'Support development');
        await run("$('supportAction').click(); $('supportAction').focus()");
        assert.equal(await run("supportRecorder.attempts"), 0);
        await pressEnter();
        assert.deepEqual(await run("supportRecorder.opened"), [supportUrl]);
        await run("supportRecorder.blocked = true; $('supportAction').focus()");
        await pressEnter();
        assert.equal(await run("!$('supportFallback').hidden && document.activeElement === $('supportUrl')"), true);
        assert.equal(await run("$('supportUrl').value"), supportUrl);
        assert.deepEqual(await run("supportRecorder.copied"), []);
        await run("$('supportCopy').focus()");
        await pressEnter();
        assert.equal(await run("$('supportFallback').hidden && document.activeElement === $('supportAction')"), true);
        assert.deepEqual(await run("supportRecorder.copied"), [supportUrl]);
        assert.equal(await run("supportRecorder.attempts"), 2);
        await run("window.scrollTo(0,0)");
        await eventually(() => run("Array.from($('namedPreset').options).some(option => option.value === 'mtd-fixture-archive')"));
        await run(`$('url').value='https://www.youtube.com/watch?v=fixture'; $('namedPreset').value='mtd-fixture-archive'; $('quality').value='720'`);
        await run(`$('liveNext').click()`);
        await eventually(() => run(`$('livePage').textContent.startsWith('2 /')`));
        await run(`$('queueSearch').value = 'synthetic'; $('queueStatus').value = 'queued'; $('queueFilters').requestSubmit()`);
        await eventually(() => run(`$('queueNext').disabled === false`));
        await run(`$('queueNext').click()`);
        await eventually(() => run(`$('queuePage').textContent.startsWith('2 /')`));
        await run(`{ let editor=document.querySelector('[data-priority-editor] select'); editor.value='High'; editor.dispatchEvent(new Event('change')); }`);
        disconnected = true;
        await run('poll()');
        assert.equal(await run(`${visible('dashboard')} && !$('readinessPanel').hidden`), false);
        assert.equal(await run(visible('dashboard')), true);
        assert.equal(await run("!$('connectionNotice').hidden && $('connection').dataset.state === 'offline'"), true);
        if (captures) {
            await run('window.scrollTo(0,0)');
            await capture("remote-430-offline.png");
        }
        assert.equal(await run(`document.querySelector('[data-priority-editor] select').value`), 'High');
        disconnected = false;
        paired = false;
        await run('poll()');
        assert.equal(await run(visible('loginPanel')), true);
        await run(`$('pairingCode').value='fixture'; $('loginForm').requestSubmit()`);
        await eventually(() => run(visible('dashboard')));
        assert.equal(pairs, 1);
        assert.equal(await run("$('connectionNotice').hidden && $('connection').dataset.state === 'online'"), true);
        assert.equal(await run(`$('livePage').textContent.startsWith('2 /')`), true);
        assert.equal(await run(`$('url').value.endsWith('fixture') && $('namedPreset').value==='mtd-fixture-archive' && $('quality').value==='720'`), true);
        assert.equal(await run(`$('queuePage').textContent.startsWith('2 /') && $('queueSearch').value==='synthetic' && $('queueStatus').value==='queued'`), true);
        assert.equal(await run(`document.querySelector('[data-priority-editor] select').value`), 'High');
        eligible = false;
        await run(`{ let apply=document.querySelector('[data-priority-editor] button'); apply.click(); apply.click(); }`);
        await eventually(() => run(`!document.querySelector('[data-priority-editor] select')`));
        assert.equal(posts, 1);
        assert.equal(await run(`$('queue').textContent.includes('Downloading') && $('queuePage').textContent.startsWith('2 /')`), true);
        assert(pageRequests.includes('page=1&status=queued&q=synthetic'));
        console.log(JSON.stringify({ widths: widthResults, pairingAttempts: pairs, priorityPosts: posts, finalPage: 2, reconnect: 'passed', support: 'passed' }));
        await send('Browser.close').catch(() => undefined);
    } finally {
        socket?.close();
        if (child.exitCode === null) child.kill();
        if (child.exitCode === null) await Promise.race([once(child, 'exit'), delay(5000)]);
        server.close();
        const resolved = await fs.realpath(profile);
        assert.equal(path.dirname(resolved), tempRoot);
        assert(path.basename(resolved).startsWith('mtd-remote-ui-'));
        await fs.rm(resolved, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
    }
}

main().catch(error => { console.error(error); process.exitCode = 1; });
