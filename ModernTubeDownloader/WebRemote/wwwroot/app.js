"use strict";
const $ = id => document.getElementById(id);
const i18n = MTDRemoteI18n;
const installedMode = navigator.standalone===true || ["standalone","fullscreen","minimal-ui","window-controls-overlay"]
  .some(mode=>globalThis.matchMedia?.(`(display-mode: ${mode})`).matches);
let messageKey = "", polling = false, queueSignature = null, liveSignature = null, sessionRevision = 0;
let admissionNotice = null;
function setText(node,value){if(node.textContent!==value)node.textContent=value}
let language = i18n.language, paused = false, timer = null, refreshing = false, authenticationRequired = true, admissionDeadline = 0;
let connected = false, readiness = null;
let hostAvailable = false, adding = false, pairing = false;
const requiredReads = ["status.read","queue.page","live.page"];
const versionHeader = "X-MTD-API-Versions";
const rowId = /^[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i;
const renderedReads = new Map();
const activeReads = new Set();
const readDeadlineMs = 12000;
const receiptWaitMs = 120000;
let stopWaitingForReceipt = null;
const uncertainAdds = new Map();
const pendingLimit = 16;
let nextAttempt = 0;
let offersAdmission = false, admissionSeen = false;
let readVersion = null, versionAdvertised = false, negotiated = false, needsPair = false;
let retryAfter = 0, retryDelay = 0;
const thumbnails = new Map();
const pendingThumbnails = new Map();
const priorityDrafts = new Map();
const priorityMutations = new Set();
let queueView = {page:0,status:"",q:""};
let liveView = {page:0,status:"",q:""};
let presetSignature = null, nextPresetRefresh = 0, pendingPresetId = null;
let visibleThumbnails = new Set();
function t(key){return i18n.t(key)}
function applyLanguage(){
  if(document.documentElement.lang!==language)document.documentElement.lang=language;
  document.title=`ModernTubeDownloader — ${t("subtitle")}`;
  for(const id of Object.keys(i18n.resources.en)){const element=$(id);if(element&&id!=="queue")setText(element,t(id))}
  for(const node of document.querySelectorAll("[data-label]"))setText(node,t(node.dataset.label));
  $("rangeMode").options[0].textContent=t("full");$("rangeMode").options[1].textContent=t("custom");
  $("footer").textContent=t(location.protocol==="https:"?"footerHttps":"footerHttp");
  $("logout").hidden=!authenticationRequired||$("dashboard").hidden;$("authDisabled").hidden=authenticationRequired;
  renderConnection();
  renderReadiness(readiness);
  $("pauseButton").textContent=t(paused?"resume":"pause");
  $("language").value=i18n.preference;
  for(const option of $("language").options){if(option.value==="app")option.textContent=t("followApp");if(option.value==="browser")option.textContent=t("browserLanguage")}
  renderMessage();renderPending();
  updateRangePreview();updateCountdown();
}
function timeParts(bound){return {hours:$(`${bound}Hours`).value,minutes:$(`${bound}Minutes`).value,seconds:$(`${bound}Seconds`).value}}
function updateRangePreview(){
  if($("rangeMode").value!=="custom"){$("rangePreview").textContent="";return}
  try{
    const range=MTDTimeInput.range("custom",timeParts("from"),timeParts("to"));
    $("rangePreview").textContent=`${range.from||t("rangeBeginning")} → ${range.to||t("rangeEnd")}`;
  }catch(error){$("rangePreview").textContent=t(error.message)}
}
function updateRangeMode(){
  const custom=$("rangeMode").value==="custom";
  $("rangeFields").hidden=!custom;
  for(const bound of ["from","to"])for(const unit of ["Hours","Minutes","Seconds"])$(`${bound}${unit}`).disabled=!custom;
  updateRangePreview();
}
function renderMessage(){
  let text=messageKey && (messageKey!=="connectionFailed" || $("connectionNotice").hidden)?t(messageKey):"";
  if(admissionNotice){
    const {added,duplicatesSkipped,warning}=admissionNotice;
    const numbers=new Intl.NumberFormat(language);
    text=added?t("admissionResult").replace("{0}",numbers.format(added)).replace("{1}",numbers.format(duplicatesSkipped))
      :t("admissionNone").replace("{0}",numbers.format(duplicatesSkipped));
    if(warning)text+=" "+t(warning);
  }
  setText($("message"),text);
}
function message(key){admissionNotice=null;messageKey=key;renderMessage()}
function showAdmission({added,duplicatesSkipped,warning}){
  messageKey="";
  admissionNotice={added,duplicatesSkipped,warning};
  renderMessage();
}
// Include response bodies in the deadline. Even a transport that ignores
// AbortSignal must not hold the current session's polling locks indefinitely.
async function boundedRead(request,controller=new AbortController()){
  activeReads.add(controller);
  const {signal}=controller;
  const expired=new Promise((_,reject)=>{
    signal.addEventListener("abort",()=>reject(new Error("connectionFailed")),{once:true});
  });
  const deadline=setTimeout(()=>controller.abort(),readDeadlineMs);
  try{return await Promise.race([request(signal),expired])}
  finally{
    clearTimeout(deadline);
    activeReads.delete(controller);
  }
}
// Only bound how long the UI waits for a versioned receipt. The mutation
// itself is never cancelled or repeated. A late reply has no UI side effects.
async function waitForReceipt(request){
  let release,deadline;
  const interrupted=new Promise((_,reject)=>{
    release=()=>reject(new Error("pendingUnknown"));
    stopWaitingForReceipt=release;
    deadline=setTimeout(release,receiptWaitMs);
  });
  try{return await Promise.race([request(),interrupted])}
  finally{
    clearTimeout(deadline);
    if(stopWaitingForReceipt===release)stopWaitingForReceipt=null;
  }
}
function resetReads(keepPoll=false){
  // The old request may already have committed. Keep its key but release
  // the old session's submit lock even if no reply ever arrives.
  stopWaitingForReceipt?.();
  offersAdmission=false;
  sessionRevision++;
  for(const controller of activeReads)controller.abort();
  if(!keepPoll)polling=false;
  refreshing=false;
  negotiated=false;
  renderedReads.clear();
  queueSignature=liveSignature=null;
  nextPresetRefresh=0;
}
function selectReadApi(versions,config){
  // A legacy host omits the header. Once a host has advertised a protocol,
  // losing that offer or receiving an unknown version must never downgrade it.
  if(typeof config?.authenticationRequired!=="boolean"||(installedMode&&!config.authenticationRequired)||
    (versionAdvertised&&(!config.authenticationRequired||!versions.includes("1")))){
    readVersion=null;
    showLogin(false,needsPair);
    readFailure();
    throw new Error("failed");
  }
  const version=versionAdvertised?1:0;
  if(readVersion!==version){resetReads(true);readVersion=version}
}
function readFailure(){
  hostAvailable=false;
  resetReads();
  retryDelay=Math.min(30000,retryDelay?retryDelay*2:3000);
  retryAfter=Date.now()+retryDelay;
  setConnected(false);
  renderPending();
  // The dashboard has its own connection notice. Losing the following GET
  // does not invalidate a receipt already confirmed by the host.
  if(!admissionNotice)message("connectionFailed");
}
function validateRead(key,value,path){
  if(value?.apiVersion!==1)throw new Error("failed");
  if(key==="status"){
    if(value.authenticationRequired!==true||typeof value.paused!=="boolean")throw new Error("failed");
    return;
  }
  const expected=Number(new URLSearchParams(path.split("?")[1]).get("page"));
  if(value.page!==expected||!Number.isInteger(value.pageSize)||value.pageSize<1||value.pageSize>30||
    !Number.isSafeInteger(value.total)||value.total<0||!Array.isArray(value.items)||value.items.length>value.pageSize||
    value.items.some(item=>typeof item?.id!=="string"||!rowId.test(item.id)))throw new Error("failed");
}
async function api(path, method="GET", body, readKey, requestId){
  if(navigator.onLine===false || (method!=="GET" && (path==="/api/pair" ? !hostAvailable : !connected)))
    throw new Error("connectionFailed");
  const session=sessionRevision,locale=language;
  const headers = {"X-MTD-Request":"1","X-MTD-Language":language,...(body?{"Content-Type":"application/json"}:{})};
  if(requestId)headers["Idempotency-Key"]=requestId;
  const previous=readKey&&renderedReads.get(readKey);
  if(previous&&previous.path===path&&previous.language===locale)headers["If-None-Match"]=previous.etag;
  const request=async signal=>{
    const response=await fetch(path,{method,headers,body:body?JSON.stringify(body):undefined,cache:"no-store",credentials:"same-origin",redirect:"error",signal});
    let value=null;
    if(![204,304,401,403].includes(response.status)&&response.headers.get("content-type")?.includes("application/json"))
      value=response.ok?await response.json():await response.json().catch(()=>null);
    return {response,value};
  };
  // Only reads can be cancelled here. An interrupted mutation may already
  // have been committed and must retain its original idempotency key.
  const {response,value}=await (method==="GET"?boundedRead(request):requestId?waitForReceipt(request):request());
  if(session!==sessionRevision)throw new Error("auth");
  if(response.status===401||response.status===403){
    showLogin();
    if(method!=="GET")message("auth");
    throw new Error("auth");
  }
  if(response.status===304&&headers["If-None-Match"]&&response.headers.get("ETag")===previous.etag)return previous.value;
  if(!response.ok){
    const code=value?.error;
    const known={"incompatible-options":"incompatible","sponsorblock-mark-requires-mkv":"sponsorblock-mark-requires-mkv","cookie-file-missing":"cookie-file-missing","cookie-file-unreadable":"cookie-file-unreadable","cookie-file-unsupported":"cookie-file-unsupported","cookie-file-rejected":"cookie-file-rejected","live-open-in-app":"liveDesktop"};
    const error=new Error(known[code] || (i18n.resources.en[code]?code:response.status===400 && code!=="analysis-failed"?"invalid":"failed"));
    error.status=response.status;
    // The host returns an empty 429 before admission. Do not treat a
    // transport exception or an unexpected payload as a host refusal.
    if(requestId&&response.status===429&&!response.redirected&&(!response.url||response.url===location.origin+path)&&
       (!response.headers.get("content-type")||
        value&&typeof value==="object"&&!Array.isArray(value)&&Object.keys(value).length===0))
      error.refused=true;
    throw error;
  }
  if(readKey){
    validateRead(readKey,value,path);
    const etag=response.headers.get("ETag");
    if(etag&&language===locale)renderedReads.set(readKey,{path,language:locale,etag,value});
    else renderedReads.delete(readKey);
  }
  return value;
}
async function negotiateReads(){
  const session=sessionRevision;
  const query=new URLSearchParams();
  for(const name of requiredReads)query.append("require",name);
  const offer=await api(`/api/v1/capabilities?${query}`);
  if(session!==sessionRevision)throw new Error("auth");
  if(offer?.apiVersion!==1||!Array.isArray(offer.capabilities)||
     !requiredReads.every(name=>offer.capabilities.includes(name))||
     offer.limits?.defaultPageSize!==30||!Number.isInteger(offer.limits.maxPageSize)||offer.limits.maxPageSize<30||
     !Number.isInteger(offer.limits.maxQueryLength)||offer.limits.maxQueryLength<120)
    throw new Error("failed");
  offersAdmission=offer.capabilities.includes("queue.add");
  if(offersAdmission)admissionSeen=true;
  negotiated=true;
}
function renderConnection(){
  $("connectButton").disabled=pairing||!hostAvailable;
  $("addButton").disabled=adding||!connected;
  for(const control of document.querySelectorAll("#pendingList button"))control.disabled=adding||!connected;
  $("pauseButton").disabled=$("logout").disabled=!connected;
  for(const control of document.querySelectorAll("[data-command]")){
    if(!connected&&!control.disabled){control.dataset.paused="1";control.disabled=true}
    else if(connected&&control.dataset.paused){delete control.dataset.paused;control.disabled=false}
  }
  const connection=$("connection");
  connection.dataset.state=connected?"online":"offline";
  setText(connection,t(connected?"online":"offline"));
  $("connectionNotice").hidden=connected||$("dashboard").hidden;
  setText($("connectionNotice"),$("connectionNotice").hidden?"":t("connectionFailed"));
}
function setConnected(value){
  connected=value;
  renderConnection();renderMessage();
  if(!value)renderReadiness(null);
}
function showLogin(discardEdits=false,waitForPair=true){
  resetReads();needsPair=waitForPair;
  message("");
  $("loginPanel").hidden=false;$("dashboard").hidden=true;$("logout").hidden=true;
  setConnected(false);retainThumbnails([]);
  admissionDeadline=0;updateCountdown();
  for(const id of ["queue","completedQueue","liveActive","liveScheduled","livePartial"])$(id).textContent="";
  for(const id of ["completedSummary","queuePage","livePage","readinessEngine","readinessTools","readinessStorage"])setText($(id),"");
  if(presetSignature!==null){
    pendingPresetId=$("namedPreset").value;
    $("namedPreset").replaceChildren($("presetNone"));presetSignature=null;
  }
  if(discardEdits){
    priorityDrafts.clear();pendingPresetId=null;uncertainAdds.clear();
    nextAttempt=0;
    $("url").value=$("pairingCode").value=$("queueSearch").value=$("liveSearch").value="";
    queueView={page:0,status:"",q:""};liveView={page:0,status:"",q:""};
    $("queueStatus").value=$("liveStatus").value="";
    $("addForm").reset?.();updateRangeMode();
  }
  renderPending();
}
function showDashboard(){$("loginPanel").hidden=true;$("dashboard").hidden=false;$("logout").hidden=!authenticationRequired;setConnected(true);renderPending()}
function renderReadiness(snapshot){
  readiness=snapshot;
  $("readinessPanel").hidden=!snapshot;
  if(!snapshot)return;
  const ready=value=>t(value?"readinessYes":"readinessNo");
  const engine={Ready:"readinessReady",Preparing:"readinessPreparing",Degraded:"readinessDegraded",Failed:"readinessFailed"};
  const reason={readOnly:"readinessReadOnly",diskFull:"readinessDiskFull",lowSpace:"readinessLowSpace",directory:"readinessDirectory",
    persistence:"readinessPersistence",paused:"readinessPaused",engine:"readinessFailed"};
  setText($("readinessEngine"),`${t(engine[snapshot.engine]||"readinessNo")} · ${t("readinessActive")} ${new Intl.NumberFormat(language).format(snapshot.active)}`);
  setText($("readinessTools"),`yt-dlp: ${ready(snapshot.ytDlp)} · FFmpeg: ${ready(snapshot.ffmpeg)} · Deno: ${ready(snapshot.deno)}`);
  setText($("readinessStorage"),t(reason[snapshot.queueBlock]||(snapshot.storageBlocked?"readinessPersistence":"readinessStorageClear")));
}
function button(label,handler){const element=document.createElement("button");element.type="button";element.dataset.command="1";element.textContent=label;element.addEventListener("click",handler);return element}
function duration(seconds){const total=Math.max(0,Math.floor(seconds||0));return [Math.floor(total/3600),Math.floor(total%3600/60),total%60].map(value=>String(value).padStart(2,"0")).join(":")}
function commandError(session,error){
  if(session===sessionRevision)message(error.message);
}
async function action(path,method="POST"){
  const session=sessionRevision;
  try{await api(path,method);message("");await refresh()}catch(error){commandError(session,error)}
}
async function setPriority(id, priority){
  const session=sessionRevision;
  try{await api(`/api/queue/${id}/priority`,"POST",{priority});message("");return true}
  catch(error){commandError(session,error);return false}
}
async function loadPresets(){
  const picker=$("namedPreset");
  if(document.activeElement===picker||Date.now()<nextPresetRefresh)return;
  nextPresetRefresh=Date.now()+30000;
  const session=sessionRevision;
  try{
    const presets=await api("/api/queue/presets");
    if(session!==sessionRevision)return;
    if(document.activeElement===picker){nextPresetRefresh=0;return}
    const signature=JSON.stringify(presets);
    if(signature===presetSignature)return;
    const selected=pendingPresetId??picker.value;
    pendingPresetId=null;
    picker.replaceChildren($("presetNone"),...presets.map(preset=>{
      const option=document.createElement("option");option.value=preset.id;option.textContent=preset.name;return option;
    }));
    picker.value=presets.some(preset=>preset.id===selected)?selected:"";
    presetSignature=signature;
  }catch(error){if(!admissionNotice&&session===sessionRevision&&error.message!=="auth")message(error.message)}
}
async function loadThumbnail(id,img){
  if(thumbnails.has(id)){img.src=thumbnails.get(id);return}
  let pending=pendingThumbnails.get(id);
  if(!pending){
    const controller=new AbortController();
    pending={controller,promise:boundedRead(async signal=>{
        const response=await fetch(`/api/queue/${id}/thumbnail`,{cache:"no-store",signal});
        if(response.ok)return response.blob();
      },controller).then(blob=>{
        if(!blob||controller.signal.aborted||!visibleThumbnails.has(id))return;
        const url=URL.createObjectURL(blob);
        thumbnails.set(id,url);
        return url;
      }).catch(()=>undefined).finally(()=>{
        if(pendingThumbnails.get(id)?.controller===controller)pendingThumbnails.delete(id);
      })};
    pendingThumbnails.set(id,pending);
  }
  const url=await pending.promise;
  if(url&&thumbnails.get(id)===url)img.src=url;
}
function retainThumbnails(ids){
  visibleThumbnails=new Set(ids);
  for(const [id,url] of thumbnails)if(!visibleThumbnails.has(id)){URL.revokeObjectURL(url);thumbnails.delete(id)}
  for(const [id,pending] of pendingThumbnails)if(!visibleThumbnails.has(id)){pending.controller.abort();pendingThumbnails.delete(id)}
}
function renderItem(item,compact){
  const row=document.createElement("article");row.className=`queueItem${compact?" compact":""}`;
  const content=document.createElement("div");const title=document.createElement("div");title.className="queueTitle";title.textContent=`${item.position}. ${item.title || "—"}`;
  const meta=document.createElement("div");meta.className="meta";meta.textContent=[item.statusText,compact?null:`${Math.round(item.progress||0)}%`,item.priorityText,item.quality,item.container,item.range,item.retryAttempt>1?`${t("retryCount")} ${item.retryAttempt}/${item.maximumAttempts}`:null].filter(Boolean).join(" · ");
  if(!compact){const img=document.createElement("img");img.className="thumb";img.alt="";if(item.hasThumbnail)loadThumbnail(item.id,img);row.append(img)}
  const actions=document.createElement("div");actions.className="actions";const base=`/api/queue/${item.id}`;
  if(["Waiting","DownloadingVideo","DownloadingAudio","Merging","Finalizing"].includes(item.status))actions.append(button(t("cancel"),()=>action(base+"/cancel")));
  if(["Failed","Cancelled","Partial","Interrupted"].includes(item.status))actions.append(button(t("retry"),()=>action(base+"/retry")));
  if(!["Waiting","DownloadingVideo","DownloadingAudio","Merging","Finalizing"].includes(item.status))actions.append(button(t("remove"),()=>action(base,"DELETE")));
  if(item.status==="Queued"){
    actions.append(button(t("up"),()=>action(base+"/up")));actions.append(button(t("down"),()=>action(base+"/down")));
    const priority=document.createElement("select");priority.dataset.command="1";priority.setAttribute("aria-label",t("priorityLabel"));
    const editor=document.createElement("div");editor.className="actions";editor.dataset.priorityEditor="1";
    for(const value of ["High","Normal","Low"]){
      const option=document.createElement("option");option.value=value;option.textContent=t("priority"+value);priority.append(option);
    }
    priority.value=priorityDrafts.get(item.id)||item.priority;
    const apply=button(t("queueFilterApply"),async()=>{
      if(priorityMutations.has(item.id)||priority.value===item.priority)return;
      apply.disabled=priority.disabled=true;
      priorityMutations.add(item.id);
      try{if(await setPriority(item.id,priority.value))priorityDrafts.delete(item.id)}
      finally{priorityMutations.delete(item.id);priority.disabled=false;renderConnection();apply.blur();queueSignature=null;void refresh()}
    });
    apply.disabled=priority.value===item.priority;
    priority.addEventListener("change",()=>{
      apply.disabled=priority.value===item.priority;
      if(apply.disabled)priorityDrafts.delete(item.id);else priorityDrafts.set(item.id,priority.value);
    });
    editor.append(priority,apply);
    actions.append(editor);
  }
  content.append(title,meta);
  if(!compact){const transfer=document.createElement("div");transfer.className="meta";transfer.textContent=[item.speed?`${(item.speed/1048576).toFixed(1)} MiB/s`:null,item.etaSeconds?`${t("eta")} ${Math.round(item.etaSeconds)} ${t("seconds")}`:null,item.error||null].filter(Boolean).join(" · ");content.append(transfer);{const bar=document.createElement("progress");bar.className="progress";bar.max=100;bar.value=Math.max(0,Math.min(100,item.progress||0));content.append(bar)}}
  content.append(actions);row.append(content);return row;
}
function renderQueue({items,page,pageSize,total}){
  const eligible=new Set(items.filter(item=>item.status==="Queued").map(item=>item.id));
  for(const id of priorityDrafts.keys())if(!eligible.has(id))priorityDrafts.delete(id);
  const active=items.filter(item=>item.status!=="Completed"),completed=items.filter(item=>item.status==="Completed");
  retainThumbnails(active.filter(item=>item.hasThumbnail).map(item=>item.id));
  const host=$("queue");host.replaceChildren(...active.map(item=>renderItem(item,false)));
  if(!items.length){const empty=document.createElement("div");empty.className="empty";empty.textContent=t("queueNoResults");host.append(empty)}
  const results=$("completedSection");
  results.hidden=completed.length===0;
  if(queueView.status==="completed")results.open=true;
  $("completedSummary").textContent=`${t("completed")} (${completed.length})`;
  $("completedQueue").replaceChildren(...completed.map(item=>renderItem(item,true)));
  const numbers=new Intl.NumberFormat(language);
  const pages=Math.max(1,Math.ceil(total/pageSize));
  setText($("queuePage"),`${numbers.format(page+1)} / ${numbers.format(pages)} · ${numbers.format(total)}`);
  $("queuePrevious").disabled=page===0;
  $("queueNext").disabled=page+1>=pages;
}

function renderLive({items:sessions,page,pageSize,total}){
  const grouped={liveActive:[],liveScheduled:[],livePartial:[]};
  for(const item of sessions){
    const row=document.createElement("article");row.className="queueItem compact";
    const content=document.createElement("div"),title=document.createElement("div"),meta=document.createElement("div"),actions=document.createElement("div");
    title.className="queueTitle";title.textContent=item.title||"—";meta.className="meta";actions.className="actions";
    const due=item.nextCheckAt||item.retryAt;
    meta.textContent=[item.stateText,duration(item.recordedSeconds),`${(item.bytes/1048576).toFixed(1)} MiB`,item.speed?`${(item.speed/1048576).toFixed(2)} MiB/s`:null,item.quality,`${t("parts")}: ${item.partsCount}`,due?`${t("nextLive")} ${Math.max(0,Math.ceil((Date.parse(due)-Date.now())/1000))} ${t("seconds")}`:null,item.error].filter(Boolean).join(" · ");
    const base=`/api/live/${item.id}`;
    if(item.isActive)actions.append(button(t("stopSave"),()=>action(base+"/stop")));
    if(item.isActive||["Pending","WaitingForLive"].includes(item.state))actions.append(button(t("cancel"),()=>action(base+"/cancel")));
    if(item.canResume)actions.append(button(t("resume"),()=>action(base+"/resume")));
    content.append(title,meta,actions);row.append(content);
    grouped[item.isActive||item.state==="Pending"?"liveActive":item.state==="WaitingForLive"?"liveScheduled":"livePartial"].push(row);
  }
  for(const [id,rows] of Object.entries(grouped)){
    if(!rows.length){const empty=document.createElement("div");empty.className="empty";empty.textContent=t("queue");rows.push(empty)}
    $(id).replaceChildren(...rows);
  }
  const numbers=new Intl.NumberFormat(language),pages=Math.max(1,Math.ceil(total/pageSize));
  setText($("livePage"),`${numbers.format(page+1)} / ${numbers.format(pages)} · ${numbers.format(total)}`);
  $("livePrevious").disabled=page===0;
  $("liveNext").disabled=page+1>=pages;
}

function updateCountdown(){const seconds=Math.max(0,Math.ceil((admissionDeadline-Date.now())/1000));const label=$("admissionCountdown");label.hidden=seconds===0;label.textContent=seconds?`${t("next")} ${seconds} ${t("seconds")}`:""}
async function refresh(){
  if(document.hidden||refreshing||readVersion===null||needsPair||!hostAvailable||navigator.onLine===false)return;
  refreshing=true;
  const requestedLanguage=language,requestedSession=sessionRevision,requestedQueue=queueView,requestedLive=liveView;
  try{
    if(readVersion===1&&!negotiated)await negotiateReads();
    if(document.hidden||requestedSession!==sessionRevision)return;
    const read=(key,route)=>readVersion===1?api("/api/v1/"+route,"GET",null,key):api("/api/"+route);
    const [status,queue,live]=await Promise.all([read("status","status"),
      read("queue",`queue/page?${new URLSearchParams(requestedQueue)}`),
      read("live",`live/page?${new URLSearchParams(requestedLive)}`)]);
    if(document.hidden||requestedLanguage!==language||requestedSession!==sessionRevision||requestedQueue!==queueView||requestedLive!==liveView)return;
    retryAfter=retryDelay=0;
    setConnected(true);
    if(messageKey==="connectionFailed")message("");
    renderReadiness(status.readiness||null);
    const lastPage=Math.max(0,Math.ceil(queue.total/queue.pageSize)-1);
    if(queue.page>lastPage){queueView={...queueView,page:lastPage};return}
    const lastLivePage=Math.max(0,Math.ceil(live.total/live.pageSize)-1);
    if(live.page>lastLivePage){liveView={...liveView,page:lastLivePage};return}
    const authChanged=authenticationRequired!==status.authenticationRequired;
    authenticationRequired=status.authenticationRequired;
    if(authChanged)applyLanguage();
    paused=status.paused;
    admissionDeadline=status.remainingAdmissionSeconds>0?Date.now()+status.remainingAdmissionSeconds*1000:0;
    updateCountdown();
    setText($("pauseButton"),t(paused?"resume":"pause"));
    const nextQueue=JSON.stringify([language,requestedQueue,queue]),nextLive=JSON.stringify([language,live]);
    if(nextQueue!==queueSignature&&priorityMutations.size===0&&!document.activeElement?.closest("[data-priority-editor]")){renderQueue(queue);queueSignature=nextQueue}
    if(nextLive!==liveSignature){renderLive(live);liveSignature=nextLive}
    if($("dashboard").hidden)showDashboard();
    void loadPresets();
  }catch(error){if(error.message!=="auth"&&requestedSession===sessionRevision)readFailure()}
  finally{
    if(requestedSession===sessionRevision){
      refreshing=false;
      if(requestedLanguage!==language||requestedQueue!==queueView||requestedLive!==liveView)void refresh();
    }
  }
}
$("queueFilters").addEventListener("submit",event=>{
  event.preventDefault();
  queueView={page:0,status:$("queueStatus").value,q:$("queueSearch").value.trim()};
  void refresh();
});
function changeQueuePage(offset){
  queueView={...queueView,page:Math.max(0,queueView.page+offset)};
  $("queuePrevious").disabled=$("queueNext").disabled=true;
  void refresh();
}
$("queuePrevious").addEventListener("click",()=>changeQueuePage(-1));
$("queueNext").addEventListener("click",()=>changeQueuePage(1));
$("liveFilters").addEventListener("submit",event=>{
  event.preventDefault();
  liveView={page:0,status:$("liveStatus").value,q:$("liveSearch").value.trim()};
  void refresh();
});
function changeLivePage(offset){
  liveView={...liveView,page:Math.max(0,liveView.page+offset)};
  $("livePrevious").disabled=$("liveNext").disabled=true;
  void refresh();
}
$("livePrevious").addEventListener("click",()=>changeLivePage(-1));
$("liveNext").addEventListener("click",()=>changeLivePage(1));
$("loginForm").addEventListener("submit",async event=>{
  event.preventDefault();if(pairing||!hostAvailable)return;pairing=true;renderConnection();
  const session=sessionRevision;
  try{
    await api("/api/pair","POST",{code:$("pairingCode").value.trim()});
    $("pairingCode").value="";message("");resetReads();needsPair=false;
    if(readVersion===null)await poll();else await refresh();
  }
  catch(error){commandError(session,error)}finally{pairing=false;renderConnection()}
});
$("logout").addEventListener("click",async()=>{
  const session=sessionRevision;
  try{await api("/api/logout","POST");showLogin(true)}catch(error){commandError(session,error)}
});
$("language").value=i18n.preference;
$("language").addEventListener("change",()=>{language=i18n.select($("language").value);applyLanguage();message("");if(!$("dashboard").hidden)refresh()});
// Remove obsolete credentials from older versions. Only the non-secret language preference persists.
try{sessionStorage.removeItem("mtdRemoteToken")}catch{}
$("pauseButton").addEventListener("click",()=>action(paused?"/api/queue/resume":"/api/queue/pause"));
$("rangeMode").addEventListener("change",updateRangeMode);
for(const bound of ["from","to"])for(const unit of ["Hours","Minutes","Seconds"])$(`${bound}${unit}`).addEventListener("input",updateRangePreview);
function admissionId(now, bytes){
  for(let i=5;i>=0;i--){bytes[i]=now%256;now=Math.floor(now/256)}
  bytes[6]=(bytes[6]&15)|112;
  bytes[8]=(bytes[8]&63)|128;
  const hex=Array.from(bytes,b=>b.toString(16).padStart(2,"0")).join("");
  return [hex.slice(0,8),hex.slice(8,12),hex.slice(12,16),hex.slice(16,20),hex.slice(20)].join("-");
}
function validateAdmission(result){
  if(!Number.isSafeInteger(result?.added)||result.added<0||
      !Number.isSafeInteger(result.duplicatesSkipped)||result.duplicatesSkipped<0||
      (result.warning!=null&&result.warning!=="sponsorblock-remove-experimental"))throw new Error("failed");
  return result;
}
function canReview(signature,entry){
  return !adding&&connected&&!needsPair&&!$("dashboard").hidden&&navigator.onLine!==false&&
    uncertainAdds.get(signature)===entry;
}
function focusPending(){
  (uncertainAdds.size?$("pendingHeading"):$("url")).focus?.();
}
function renderPending(){
  const visible=!$("dashboard").hidden&&!needsPair&&uncertainAdds.size>0;
  $("pendingPanel").hidden=!visible;
  $("pendingFull").hidden=!visible||uncertainAdds.size<pendingLimit;
  setText($("pendingHeading"),visible?`${t("pendingTitle")} (${uncertainAdds.size}/${pendingLimit})`:"");
  const rows=[];
  if(visible)for(const [signature,entry] of uncertainAdds){
    const row=document.createElement("li"),description=document.createElement("p");
    // A tab-local number and time distinguish operations without exposing
    // addresses, titles, query strings, presets or idempotency keys to the DOM.
    const label=`${t("retryCount")} #${entry.number} · ${new Date(entry.created).toLocaleString(language)} · ${t(entry.range)}`;
    description.textContent=label+" · "+t(entry.expired?"pendingExpired":"pendingUnknown");
    row.append(description);
    function control(key,handler){
      const action=document.createElement("button");
      action.type="button";action.className="secondary";action.textContent=t(key);
      action.setAttribute("aria-label",t(key)+" · "+label);
      action.disabled=adding||!connected;
      action.addEventListener("click",handler);
      row.append(action);
    }
    if(!entry.expired)control("retry",async()=>{
      if(!canReview(signature,entry))return;
      const session=sessionRevision;
      await runAdd(JSON.parse(signature));
      if(session===sessionRevision&&!$("dashboard").hidden)focusPending();
    });
    control("pendingRelease",()=>{
      if(!canReview(signature,entry)||!globalThis.confirm(label+"\n"+t("pendingCheck"))||!canReview(signature,entry))return;
      uncertainAdds.delete(signature);
      message("");renderPending();focusPending();
    });
    rows.push(row);
  }
  $("pendingList").replaceChildren(...rows);
}
function admissionOrigin(){
  if(!globalThis.isSecureContext)return null;
  if(location.protocol==="https:"||location.protocol==="http:"&&location.hostname==="127.0.0.1")
    return location.origin&&location.origin!=="null"?location.origin:null;
  return null;
}
async function checkReplay(signature,entry,session){
  function requireTarget(){
    if(!entry.origin||admissionOrigin()!==entry.origin||session!==sessionRevision||!connected||
       needsPair||!authenticationRequired||readVersion!==1||navigator.onLine===false||
       uncertainAdds.get(signature)!==entry)throw new Error("pendingUnverified");
  }
  requireTarget();
  if(entry.expired)throw new Error("pendingExpired");
  // v1 exposes no profile identifier. After a disconnect or a new pairing,
  // the user must also verify the PC and profile before any old body is sent.
  if(entry.session!==session&&!globalThis.confirm(entry.origin+"\n"+t("pendingVerify")))throw new Error("pendingUnverified");
  requireTarget();
  await negotiateReads();
  requireTarget();
  if(!offersAdmission)throw new Error("pendingUnverified");
  const status=await api("/api/v1/status");
  requireTarget();
  validateRead("status",status);
}
async function submitAdmission(body,session){
  if(readVersion===null||needsPair||!connected||navigator.onLine===false)throw new Error("connectionFailed");
  // The exact serialized command is the lookup key and the only saved copy
  // of its fields. This map never leaves this tab's JavaScript context.
  const signature=JSON.stringify(body);
  let entry=uncertainAdds.get(signature);
  const firstAttempt=!entry;
  if(entry){
    await checkReplay(signature,entry,session);
    if(session!==sessionRevision||admissionOrigin()!==entry.origin)throw new Error("pendingUnverified");
  }else{
    if(readVersion===1&&!negotiated)await negotiateReads();
    if(session!==sessionRevision)throw new Error("auth");
    if(!offersAdmission){
      if(admissionSeen)throw new Error("failed");
      return validateAdmission(await api("/api/queue/add","POST",body));
    }
    if(uncertainAdds.size>=pendingLimit)throw new Error("pendingFull");
    const created=Date.now();
    const id=admissionId(created,crypto.getRandomValues(new Uint8Array(16)));
    entry={id,created,origin:admissionOrigin(),session,number:++nextAttempt,expired:false,
      range:body.rangeMode==="custom"?"custom":"full"};
    uncertainAdds.set(signature,entry);
  }
  let response;
  try { response=await api("/api/v1/queue/add","POST",body,null,entry.id) }
  catch(error){
    if(session!==sessionRevision||uncertainAdds.get(signature)!==entry)throw error;
    // Kestrel refuses a fresh request before admission. A rejection during
    // replay says nothing about a previous, possibly committed request.
    // The host resolves a named preset before preparing any candidates.
    // Other conflicts (especially idempotency-conflict) remain uncertain.
    const unavailablePreset=body.presetId&&error.status===409&&error.message==="presetUnavailable";
    if(firstAttempt&&([400,413,415,422].includes(error.status)||error.refused||unavailablePreset)){
      uncertainAdds.delete(signature);
      throw error.refused?new Error("pendingRefused"):error;
    }
    if(error.status===410)entry.expired=true;
    throw new Error(entry.expired?"pendingExpired":"pendingUnknown");
  }
  if(session!==sessionRevision||response?.apiVersion!==1||response.requestId!==entry.id)
    throw new Error("failed");
  validateAdmission(response);
  if(uncertainAdds.get(signature)===entry)uncertainAdds.delete(signature);
  return response;
}
function readAddForm(){
  const rangeMode=$("rangeMode").value;
  const range=MTDTimeInput.range(rangeMode,timeParts("from"),timeParts("to"));
  const presetId=$("namedPreset").value||null;
  return {url:$("url").value,presetId,
    quality:$("quality").value||(presetId?null:"best"),container:$("container").value||(presetId?null:"Auto"),rangeMode,...range,
    useSubtitleDefaults:$("useSubtitleDefaults").checked||(presetId?null:false),
    useSponsorBlockDefaults:$("useSponsorBlockDefaults").checked||(presetId?null:false)};
}
async function runAdd(body){
  if(adding||!connected)return;
  adding=true;renderConnection();
  const session=sessionRevision;
  try{
    const result=await submitAdmission(body,session);
    if(session!==sessionRevision)return;
    if(result.added>0&&$("url").value===body.url){
      try{if(JSON.stringify(readAddForm())===JSON.stringify(body))$("url").value=""}
      catch{/* A partially edited range belongs to the new draft. */}
    }
    showAdmission(result);
    await refresh();
  }catch(error){
    commandError(session,error);
    if(session===sessionRevision&&error.message==="pendingFull")focusPending();
  }finally{
    adding=false;renderConnection();
    if(session===sessionRevision)renderPending();
  }
}
$("addForm").addEventListener("submit",async event=>{
  event.preventDefault();if(adding||!connected)return;
  try{await runAdd(readAddForm())}catch(error){message(error.message)}
});
// One polling cadence serves both the unpaired screen and dashboard.
async function poll(){
  if(document.hidden||polling||navigator.onLine===false)return;
  if(installedMode&&(!globalThis.isSecureContext||location.protocol!=="https:")){
    showLogin(true);readFailure();return;
  }
  let session=sessionRevision;
  polling=true;
  try{
    const {response,advertised,config}=await boundedRead(async signal=>{
      const response=await fetch("/api/auth-mode",{cache:"no-store",credentials:"same-origin",redirect:"error",signal});
      if(signal.aborted||session!==sessionRevision)throw new Error("auth");
      // Remember the version even if reading the response body later times out.
      const advertised=response.headers.has?.(versionHeader);
      if(advertised)versionAdvertised=true;
      return {response,advertised,config:response.ok?await response.json():null};
    });
    if(session!==sessionRevision)return;
    if(response.status===401||response.status===403){showLogin();return}
    if(!response.ok)throw new Error("failed");
    if(document.hidden||navigator.onLine===false)return;
    selectReadApi(advertised?response.headers.get(versionHeader).split(",").map(value=>value.trim()):[],config);
    session=sessionRevision;
    hostAvailable=true;renderConnection();
    const previousLanguage=language,previousAuthentication=authenticationRequired;
    authenticationRequired=config.authenticationRequired===true;
    if(!authenticationRequired)needsPair=false;
    language=i18n.setDesktopLanguage(config.desktopLanguage);
    if(language!==previousLanguage||authenticationRequired!==previousAuthentication)applyLanguage();
    await refresh();
  }catch{if(session===sessionRevision)readFailure()}
  finally{if(session===sessionRevision)polling=false}
}
async function bootstrap(){
  if(globalThis.isSecureContext && location.protocol==="https:" && navigator.serviceWorker){
    try { void navigator.serviceWorker.register("/sw.js",{scope:"/",updateViaCache:"none"}).catch(()=>{}) }
    catch { /* Installation may be disabled. The online UI remains available. */ }
  }
  try{
    const catalog=await boundedRead(async signal=>{
      const response=await fetch("/locales.json",{credentials:"same-origin",signal});
      if(response.ok)return response.json();
    });
    if(catalog&&i18n.installCatalog(catalog)){
      const choices=[{code:"app",nativeName:t("followApp")},...i18n.locales,{code:"browser",nativeName:t("browserLanguage")}];
      $("language").replaceChildren(...choices.map(locale=>{const option=document.createElement("option");option.value=locale.code;option.textContent=locale.nativeName;return option}));
      language=i18n.language;applyLanguage();
    }
  }catch{/* Static EN/PL fallback remains usable if the resource request fails. */}
  await poll();if(!timer)timer=setInterval(()=>{if(Date.now()>=retryAfter)void poll()},3000)
}
globalThis.addEventListener?.("offline",readFailure);
globalThis.addEventListener?.("online",()=>{retryDelay=retryAfter=0;void poll()});
updateRangeMode();applyLanguage();setInterval(()=>{if(!document.hidden&&!$("dashboard").hidden)updateCountdown()},1000);bootstrap();
