// Run from PendingRemoteTests in a disposable, loopback-only browser profile.
// The pairing codes come from the parent test over stdin. Never print browser
// exceptions, HTTP bodies, headers, URLs or browser profile paths.
const assert = require('node:assert/strict');
const fs = require('node:fs/promises');
const {spawn} = require('node:child_process');
const {once} = require('node:events');
const {setTimeout: delay} = require('node:timers/promises');
const path = require('node:path');
const os = require('node:os');
const {createInterface} = require('node:readline');

let phase = 'setup';
async function eventually(check) {
  const end = Date.now()+12000;
  while (Date.now()<end) {
    const value = await check();
    if (value) return value;
    await delay(50);
  }
  throw new Error('timeout');
}

async function main() {
  const [executable, base, pin] = process.argv.slice(2);
  assert.ok(path.isAbsolute(executable));
  assert.match(base,/^https:\/\/127\.0\.0\.1:[1-9][0-9]{0,4}\/$/);
  assert.match(pin,/^[a-zA-Z0-9+/]{43}=$/);
  const input = createInterface({input:process.stdin, terminal:false});
  const codes = input[Symbol.asyncIterator]();
  const temp = await fs.realpath(os.tmpdir());
  const profile = await fs.mkdtemp(path.join(temp,'mtd-pending-browser-'));
  const child = spawn(executable,[
    '--headless=new','--remote-debugging-port=0','--no-first-run','--disable-sync',
    '--disable-background-networking','--disable-component-update','--no-proxy-server',
    '--host-resolver-rules=MAP * ~NOTFOUND, EXCLUDE 127.0.0.1',
    '--user-data-dir='+profile,'--ignore-certificate-errors-spki-list='+pin,'about:blank'
  ],{windowsHide:true,stdio:'ignore'});
  let socket, send;
  const exited=once(child,'exit');
  try {
    phase='browser startup';
    const port=await eventually(async()=>{
      try { return (await fs.readFile(path.join(profile,'DevToolsActivePort'),'utf8')).split(/\r?\n/)[0]; }
      catch { return undefined; }
    });
    assert.match(port,/^\d+$/);
    const targets=await (await fetch('http://127.0.0.1:'+port+'/json/list')).json();
    const target=targets.find(value=>value.type==='page');
    assert.equal(new URL(target.webSocketDebuggerUrl).host,'127.0.0.1:'+port);
    socket=new WebSocket(target.webSocketDebuggerUrl);
    await once(socket,'open');
    let index=0, failed=false;
    const commands=new Map(), adds=[], dialogs=[];
    send=(method,params={})=>new Promise((resolve,reject)=>{
      commands.set(++index,{resolve,reject});
      socket.send(JSON.stringify({id:index,method,params}));
    });
    socket.addEventListener('message', event=>{
      const {id,method,params,error,result}=JSON.parse(event.data);
      if(method==='Fetch.requestPaused'){
        const {requestId,request,responseStatusCode}=params;
        const key=Object.entries(request.headers).find(([name])=>name.toLowerCase()==='idempotency-key')?.[1];
        adds.push({key,status:responseStatusCode,body:request.postData});
        // Only the first acknowledgement is dropped, at the response stage:
        // the HTTP request and the host's queue admission are both real.
        const release=adds.length===1?send('Fetch.failRequest',{requestId,errorReason:'Failed'}):
          send('Fetch.continueRequest',{requestId});
        release.catch(()=>{failed=true;});
      }else if(method==='Page.javascriptDialogOpening'){
        if(!dialogs.length||params.type!=='confirm')failed=true;
        send('Page.handleJavaScriptDialog',{accept:dialogs.shift()===true}).catch(()=>{failed=true;});
      }
      const task=commands.get(id);
      if(!task)return;
      commands.delete(id);
      if(error)task.reject(new Error('browser command failed'));else task.resolve(result);
    });
    const run=async expression=>{
      const reply=await send('Runtime.evaluate',{expression,returnByValue:true,awaitPromise:true});
      if(reply.exceptionDetails)throw new Error('page evaluation failed');
      return reply.result.value;
    };
    const waitFor=expression=>eventually(()=>run(expression));
    const pair=async code=>{
      assert.ok(code);
      await run("$('pairingCode').focus()");
      await send('Input.insertText',{text:code});
      await run("$('loginForm').requestSubmit()");
      await waitFor("!$('dashboard').hidden&&connected&&offersAdmission&&negotiated");
    };
    const touch=async selector=>{
      const point=await run("(()=>{const node=document.querySelector("+JSON.stringify(selector)+");"+
        "node.scrollIntoView({block:'center'});const r=node.getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2};})()");
      await send('Input.dispatchTouchEvent',{type:'touchStart',touchPoints:[point]});
      await send('Input.dispatchTouchEvent',{type:'touchEnd',touchPoints:[]});
    };
    const button='#pendingList button';
    const keyboardActivate=async()=>{
      await send('Page.bringToFront');
      assert.equal(await run("document.querySelector('#pendingList button').focus();document.activeElement===document.querySelector('#pendingList button')"),true);
      // Native buttons activate on Space release. A raw Enter key-down alone
      // omits the character event that Chromium uses for Enter activation.
      const key={code:'Space',key:' ',windowsVirtualKeyCode:32,nativeVirtualKeyCode:32};
      await send('Input.dispatchKeyEvent',{type:'keyDown',text:' ',unmodifiedText:' ',...key});
      await send('Input.dispatchKeyEvent',{type:'keyUp',...key});
    };
    await send('Page.enable');
    await send('Network.enable');
    await send('Fetch.enable',{patterns:[{urlPattern:base+'api/v1/queue/add',requestStage:'Response'}]});
    phase='HTTPS and pairing';
    await send('Page.navigate',{url:base});
    await waitFor("document.getElementById('connectButton')?.disabled===false&&typeof needsPair==='boolean'&&needsPair");
    assert.equal(await run('window.isSecureContext&&location.href==='+JSON.stringify(base)),true);
    await pair((await codes.next()).value);
    phase='lost confirmation';
    await run("$('url').value='https://www.youtube.com/watch?v=fixture-preset';$('addForm').requestSubmit()");
    await waitFor('!adding&&uncertainAdds.size===1');
    assert.deepEqual(adds.map(a=>a.status),[200]);
    assert.ok(adds[0].key&&adds[0].body);
    phase='four widths';
    await send('Emulation.setTouchEmulationEnabled',{enabled:true});
    for(const width of [320,360,390,430]){
      await send('Emulation.setDeviceMetricsOverride',{width,height:840,deviceScaleFactor:1,mobile:true});
      await run("$('language').value='"+(width===320||width===390?'pl':'en')+"';$('language').dispatchEvent(new Event('change'))");
      await waitFor('innerWidth==='+width+'&&!refreshing');
      const fit=await run(`(()=>{
        const panel=$('pendingPanel'),actions=Array.from(panel.querySelectorAll('button'));
        return !panel.hidden&&actions.length===2&&document.documentElement.scrollWidth<=innerWidth&&
          panel.scrollWidth<=panel.clientWidth&&!/fixture|watch|https/i.test(panel.textContent)&&
          actions.every(b=>b.getAttribute('aria-label')&&b.getBoundingClientRect().height>=44&&
            b.getBoundingClientRect().width>=44&&b.getBoundingClientRect().right<=innerWidth);
      })()`);
      assert.equal(fit,true);
    }
    phase='offline then online';
    const network=offline=>send('Network.emulateNetworkConditions',{offline,latency:0,downloadThroughput:-1,uploadThroughput:-1});
    await network(true);
    await waitFor("!navigator.onLine&&!connected&&document.querySelector('#pendingList button').disabled");
    await network(false);
    await waitFor("connected&&negotiated&&!document.querySelector('#pendingList button').disabled");
    assert.equal(adds.length,1);
    phase='401 and re-pair';
    console.log('revoke');
    const fresh=(await codes.next()).value;
    await run('poll()');
    await waitFor("needsPair&&$('dashboard').hidden&&$('pendingPanel').hidden&&!$('pendingList').childElementCount&&uncertainAdds.size===1");
    await pair(fresh);
    assert.equal(adds.length,1);
    phase='keyboard decline';
    dialogs.push(false);
    await keyboardActivate();
    phase='keyboard target dialog';
    await eventually(()=>!dialogs.length);
    phase='keyboard cancellation';
    await waitFor('!adding');
    assert.equal(adds.length,1);
    phase='touch replay';
    dialogs.push(true);
    await touch(button);
    await waitFor("!adding&&uncertainAdds.size===0&&admissionNotice?.added===1&&admissionNotice?.duplicatesSkipped===0");
    assert.equal(dialogs.length,0);
    assert.deepEqual(adds.map(a=>a.status),[200,200]);
    assert.equal(adds[0].key,adds[1].key);
    assert.equal(adds[0].body,adds[1].body);
    phase='server expiry';
    // Age just the synthetic key at creation. Kestrel uses its own clock.
    await run(`(()=>{const now=Date.now;try{Date.now=()=>now()-25*60*60*1000;
      $('url').value='https://www.youtube.com/watch?v=fixture-expired';$('addForm').requestSubmit();
    } finally {Date.now=now;}})()`);
    await waitFor("!adding&&uncertainAdds.size===1&&$('pendingList').querySelectorAll('button').length===1");
    assert.deepEqual(adds.map(a=>a.status),[200,200,410]);
    phase='cancel and confirm local reconciliation';
    dialogs.push(false);
    await keyboardActivate();
    await eventually(()=>!dialogs.length);
    assert.equal(await run("uncertainAdds.size===1&&admissionNotice===null"),true);
    dialogs.push(true);
    await touch(button);
    await waitFor("uncertainAdds.size===0&&$('pendingPanel').hidden&&admissionNotice===null");
    assert.equal(dialogs.length,0);
    assert.equal(adds.length,3);
    assert.equal(failed,false);
    phase='privacy and logout';
    assert.equal(await run(`(async()=>{
      for(const name of await caches.keys()){
        const urls=(await (await caches.open(name)).keys()).map(r=>r.url);
        if(urls.some(url=>url.includes('/api/')||url.includes('fixture-')))return false;
      }
      return Object.keys(sessionStorage).length===0&&Object.keys(localStorage).every(k=>k==='mtdRemoteLanguage');
    })()`),true);
    await run("$('logout').click()");
    await waitFor("$('dashboard').hidden&&$('url').value===''&&uncertainAdds.size===0");
    console.log('receipt replayed, expiry reconciled, four widths passed');
  } finally {
    input.close();
    if(send&&socket.readyState===WebSocket.OPEN)
      await Promise.race([send('Browser.close').catch(()=>{}),delay(1000)]);
    socket?.close();
    if(child.exitCode===null&&child.signalCode===null){
      await Promise.race([exited,delay(2500)]);
      if(child.exitCode===null&&child.signalCode===null)child.kill();
    }
    await exited;
    // Only the just-created, canonical child directory belongs to this run.
    if(path.dirname(profile)===temp&&await fs.realpath(profile)===profile)
      await fs.rm(profile,{recursive:true,maxRetries:5,retryDelay:200});
  }
}
main().catch(()=>{console.error('R2 browser failure during '+phase);process.exitCode=1;});
