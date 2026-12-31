// Test-only observer for the WebView in the smoke test's isolated, loopback profile.
// Scroll the rendered text into view. Only the Windows driver sends pointer/keyboard input.
import {writeFileSync} from 'node:fs';
const [port, encoded, readyFile] = process.argv.slice(2);
const preflight = encoded === '--preflight';
const {label, text} = preflight ? {} : JSON.parse(Buffer.from(encoded, 'base64').toString('utf8'));
if (!/^\d+$/.test(port) || +port < 1 || +port > 65535) throw Error('Invalid loopback port');
const endpoint = new URL((await (await fetch('http://127.0.0.1:'+port+'/json/version',{signal:AbortSignal.timeout(3000)})).json()).webSocketDebuggerUrl);
if(endpoint.protocol!=='ws:' || !['localhost','127.0.0.1'].includes(endpoint.hostname) || endpoint.port!==port ||
   !/^\/devtools\/browser\/[\w-]+$/.test(endpoint.pathname)) throw Error('Unexpected WebView endpoint');
// Windows verified listener ownership for this runner's isolated WebView profile.
const socket = new WebSocket('ws://127.0.0.1:' + port + endpoint.pathname);
const deadline = setTimeout(() => { console.error('Timed out observing the real pointer.'); process.exit(1); }, 20000);
const pending = new Map(); let seq = 0;
socket.onmessage = ({data}) => { const m = JSON.parse(data); if (pending.has(m.id)) {
    const {resolve,reject} = pending.get(m.id); pending.delete(m.id);
    if (m.error) reject(Error(m.error.message)); else resolve(m.result);
}};
function call(method, params = {}, sessionId) {
    const id = ++seq; return new Promise((resolve,reject) => {
        pending.set(id,{resolve,reject}); socket.send(JSON.stringify({id,method,params,sessionId}));
    });
}
function observe(label, text) {
    const el = [...document.querySelectorAll('[data-live-id]')].find(e => e.getAttribute('aria-label') === label);
    if (!el || el.textContent !== text) return false;
    const range = document.createRange(); range.selectNodeContents(el);
    function hit() {
        const r = range.getBoundingClientRect(), x = r.left+r.width/2, y = r.top+r.height/2;
        const at = document.elementFromPoint(x,y);
        return {x,y,view:innerHeight,hit:at?.closest('[data-live-id]')?.getAttribute('aria-label') ?? at?.tagName ?? null};
    }
    const before = hit(); el.scrollIntoView({block:'center',inline:'nearest',behavior:'instant'});
    const after = hit(); if (after.hit !== label) throw Error('Text obscured after scroll: '+JSON.stringify({before,after}));
    // Isolated test world; passive listeners only observe the OS gesture.
    globalThis.gesture = new Promise(resolve => {
        const events = [];
        for (const type of ['pointerdown','pointerup','click']) document.addEventListener(type,e=>{
            events.push({type, trusted:e.isTrusted, x:e.screenX,y:e.screenY, hit:e.target.closest('[data-live-id]')?.getAttribute('aria-label')});
            if(type==='click') setTimeout(()=>resolve({events,focus:document.activeElement?.closest('[data-live-id]')?.getAttribute('aria-label'),
                value:document.activeElement?.value}),0);
        },{capture:true,passive:true,once:true});
    });
    return {before,after};
}
try {
    await new Promise((resolve,reject)=>{socket.onopen=resolve;socket.onerror=reject});
    let found;
    const {targetInfos} = await call('Target.getTargets');
    for (const t of targetInfos.filter(t=>['page','webview','iframe'].includes(t.type))) {
        const {sessionId:s} = await call('Target.attachToTarget',{targetId:t.targetId,flatten:true});
        if(preflight) {
            const check=await call('Runtime.evaluate',{expression:"document.title==='AsciiBlazor' && !!document.querySelector('nav.app-menu[aria-label=メニューバー]')",returnByValue:true},s);
            if(check.result?.value===true){found=true;break}
            continue;
        }
        const {frameTree} = await call('Page.getFrameTree',{},s);
        const frames = n => [n.frame,...(n.childFrames??[]).flatMap(frames)];
        for(const f of frames(frameTree).filter(f=>f.url==='about:srcdoc')) {
            const {executionContextId:contextId} = await call('Page.createIsolatedWorld',{frameId:f.id,worldName:'AsciiBlazorPointerCheck'},s);
            const r=await call('Runtime.evaluate',{contextId,expression:'('+observe+')('+JSON.stringify(label)+','+JSON.stringify(text)+')',returnByValue:true},s);
            if(r.exceptionDetails) throw Error(r.exceptionDetails.exception?.description??r.exceptionDetails.text);
            if(r.result.value){found={s,contextId,layout:r.result.value};break}
        }
        if(found)break;
    }
    if(preflight) {
        if(!found)throw Error('AsciiBlazor menu not found in application endpoint');
        console.log('PASS: loopback connection reached the actual AsciiBlazor menu.');
    } else {
    if(!found)throw Error('Rendered text missing in the test document: '+label);
    writeFileSync(readyFile, JSON.stringify(found.layout));
    const result=await call('Runtime.evaluate',{contextId:found.contextId,expression:'gesture',awaitPromise:true,returnByValue:true},found.s);
    const v=result.result.value;
    if(!v || v.events.length!==3 || v.events.some(e=>!e.trusted||e.hit!==label) || v.focus!==label || v.value!==text) throw Error('Unexpected real target or focus: '+JSON.stringify(v));
    console.log('PASS native pointer (down/up/click/focus): '+JSON.stringify(v.events[0]));
    }
} finally {clearTimeout(deadline);socket.close()}
