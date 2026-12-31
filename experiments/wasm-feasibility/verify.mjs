// Static-only distribution proof. Node's standard library and Chromium CDP are test tools, not runtime dependencies.
import assert from 'node:assert/strict';
import {spawn} from 'node:child_process';
import {createServer} from 'node:http';
import {readdir, readFile, writeFile, mkdir, mkdtemp, rm, stat} from 'node:fs/promises';
import {join, resolve, sep, extname} from 'node:path';
import {tmpdir} from 'node:os';
import {setTimeout as pause} from 'node:timers/promises';

const root = resolve(process.argv[2] ?? 'dist');
const out = resolve(process.argv[3] ?? 'evidence');
const browser = process.env.CHROMIUM ?? 'chromium';
const work = await mkdtemp(join(tmpdir(), 'wasm-check-'));
await mkdir(out, {recursive:true});
const downloads = join(work,'downloads');
await mkdir(downloads);
const requests = [];
const consoleEvents = [], exceptions = [];
let stage = 'prepare static HTTP';
const step = name => { stage = name; console.log('STEP: '+name); };
const mime = {'.html':'text/html; charset=utf-8','.wasm':'application/wasm','.js':'text/javascript','.json':'application/json','.css':'text/css','.dat':'application/octet-stream','.webcil':'application/octet-stream','.mjs':'text/javascript','.txt':'text/plain'};
const server = createServer(async (req, res) => {
    const pathname = new URL(req.url,'http://localhost').pathname;
    const file = resolve(root, '.' + (pathname === '/' ? '/index.html' : pathname));
    try {
        if (!file.startsWith(root+sep)) throw Error('outside root');
        const data = await readFile(file);
        const type = mime[extname(file)] ?? 'application/octet-stream';
        requests.push({path:pathname, status:200, bytes:data.length, type});
        res.writeHead(200, {'Content-Type':type, 'Content-Length':data.length, 'Cache-Control':'no-store'});
        res.end(data);
    } catch {
        requests.push({path:pathname, status:404, bytes:0});
        res.writeHead(404, {'Content-Type':'text/plain'});
        res.end('Not found');
    }
});
await new Promise(r=>server.listen(0,'127.0.0.1',r));
const url = 'http://127.0.0.1:' + server.address().port;
const child = spawn(browser,['--headless','--no-sandbox','--disable-dev-shm-usage','--disable-gpu','--no-first-run','--remote-debugging-port=0','--window-size=1280,900','--user-data-dir='+join(work,'profile'),'about:blank'],{stdio:['ignore','ignore','pipe']});
let endpoint, stderr='';
child.stderr.on('data', b => {stderr += b; endpoint ??= stderr.match(/DevTools listening on (ws:\/\/[^\s]+)/)?.[1]});
const until = async (f, desc) => {
    const deadline=Date.now()+90000;
    do {const result = await f(); if(result) return result; await pause(100);} while(Date.now()<deadline);
    throw Error('Timeout: '+desc);
};
let ws, call, ev, primaryFailure, lastFrameProbe;
const result = {checks:[]};
try {
    step('published static files');
    for (const file of ['index.html','_framework/blazor.webassembly.js','js/file-preview.js','vendor/asciidoctor-4.4.0/index.js'])
        assert.ok((await stat(join(root,file))).isFile(),'Published asset: '+file);
    step('Chromium startup');
    await until(()=>endpoint,'Chromium startup');
    const tab = await (await fetch('http://'+new URL(endpoint).host+'/json/new?about:blank',{method:'PUT'})).json();
    ws=new WebSocket(tab.webSocketDebuggerUrl);
    await new Promise((r,j)=>{ws.addEventListener('open',r,{once:true});ws.addEventListener('error',j,{once:true});});
    let id=0;
    const pending=new Map(), iframeSessions=new Map();
    ws.addEventListener('message',e=>{
        const msg=JSON.parse(e.data);
        if(msg.method==='Target.attachedToTarget' && msg.params.targetInfo.type==='iframe')
            iframeSessions.set(msg.params.sessionId,msg.params.targetInfo.targetId);
        if(msg.method==='Target.detachedFromTarget') iframeSessions.delete(msg.params.sessionId);
        if(msg.method==='Runtime.exceptionThrown') exceptions.push(msg.params.exceptionDetails);
        if(msg.method==='Runtime.consoleAPICalled') consoleEvents.push({type:msg.params.type,args:msg.params.args.map(arg=>arg.value??arg.description)});
        if(msg.method==='Log.entryAdded') consoleEvents.push(msg.params.entry);
        if(msg.method==='Network.loadingFailed') consoleEvents.push({type:'network',error:msg.params.errorText});
        if(msg.id&&pending.has(msg.id)){const {r,j}=pending.get(msg.id);pending.delete(msg.id);msg.error?j(Error(JSON.stringify(msg.error))):r(msg.result);}
    });
    call=(method,params={},sessionId)=>new Promise((r,j)=>{
        const n=++id;
        const timer=setTimeout(()=>{pending.delete(n);j(Error('CDP timeout: '+method));},15000);
        const finish=f=>value=>{clearTimeout(timer);f(value);};
        pending.set(n,{r:finish(r),j:finish(j)});
        ws.send(JSON.stringify({id:n,method,params,...(sessionId&&{sessionId})}));
    });
    ev=async (expression,contextId,sessionId)=> {
        const response=await call('Runtime.evaluate',{expression,returnByValue:true,...(contextId&&{contextId})},sessionId);
        if(response.exceptionDetails)throw Error(JSON.stringify(response.exceptionDetails));
        return response.result.value;
    };
    const click=async sel=>{
        const xy=await ev("(()=>{const r=document.querySelector("+JSON.stringify(sel)+").getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()");
        for(const type of ['mouseMoved','mousePressed','mouseReleased'])await call('Input.dispatchMouseEvent',{type,...xy,button:'left',clickCount:1});
    };
    const waitText=text=>until(()=>ev("document.querySelector('#status')?.textContent.includes("+JSON.stringify(text)+")"),text);
    const frame=async expression=>{
        // A sandboxed srcdoc may run in an out-of-process iframe. Its DOM is
        // absent from the parent Page.getFrameTree. Keep the actual sandbox
        // and evaluate inside the child CDP session with an isolated world.
        const {frameTree}=await call('Page.getFrameTree');
        const parentId=frameTree.frame.id;
        let target=frameTree.childFrames?.find(x=>x.frame.url==='about:srcdoc')?.frame;
        let sessionId;
        lastFrameProbe={main:frameTree,attached:[...iframeSessions.values()]};
        if(!target){
            for(const [session] of iframeSessions){
                try {
                    const {frameTree:child}=await call('Page.getFrameTree',{},session);
                    if(child.frame.url==='about:srcdoc' && child.frame.parentId===parentId){
                        target=child.frame;sessionId=session;break;
                    }
                } catch (error) {
                    // The previous frame may disappear during srcdoc replacement.
                    if(iframeSessions.has(session)) throw error;
                }
            }
        }
        if(!target) return null;
        result.previewFrameTransport=sessionId?'oopif':'same-process';
        const {executionContextId}=await call('Page.createIsolatedWorld',{frameId:target.id,worldName:'verification'},sessionId);
        return ev(expression,executionContextId,sessionId);
    };
    const check=(name,ok)=>{assert.ok(ok,name);result.checks.push(name)};
    const metrics=()=>({requests:requests.length,bodyBytes:requests.reduce((a,b)=>a+b.bytes,0)});
    await call('Target.setAutoAttach',{autoAttach:true,waitForDebuggerOnStart:false,flatten:true});
    await call('Page.enable'); await call('Runtime.enable'); await call('Log.enable'); await call('Network.enable');
    await call('Page.bringToFront');
    await call('Browser.setDownloadBehavior',{behavior:'allow',downloadPath:downloads});
    step('boot from static HTTP');
    await call('Page.navigate',{url});
    await until(()=>ev("!!document.querySelector('#sample')"),'boot');
    result.firstLoad=metrics();
    check('boot via HTTP, no pre-rendered app',await ev("document.querySelector('#status').textContent.includes('文書を選んで')"));
    step('click sample');
    await click('#sample');
    await waitText('sample.html を表示');
    step('verify sample frame');
    await until(async()=>await frame("document.querySelector('h1')?.textContent==='ブラウザーでの表示確認'"),'sample rendered');
    check('Japanese heading, bold, list, code via bundled converter',await frame("document.querySelector('strong').textContent==='太字' && document.querySelectorAll('li').length===2 && document.querySelector('code').textContent.includes('こんにちは')"));
    check('preview frame and heading have visible layout',await ev("document.querySelector('#preview').getBoundingClientRect().height>0") &&
        await frame("document.querySelector('h1').getBoundingClientRect().width>0 && document.querySelector('h1').getBoundingClientRect().height>0"));
    result.afterSample=metrics();
    await writeFile(join(out,'issue-41-wasm-preview.png'),Buffer.from((await call('Page.captureScreenshot',{format:'png'})).data,'base64'));
    // This exercises browser FileInput change; the native OS chooser itself is not automated.
    const open=async path=>{
        const {root:{nodeId}}=await call('DOM.getDocument');
        const {nodeId:input}=await call('DOM.querySelector',{nodeId,selector:'#file'});
        await call('DOM.setFileInputFiles',{nodeId:input,files:[path]});
    };
    const sample=join(work,'試験.adoc');
    await writeFile(sample,'\ufeff= ファイル入力確認\n\n* 内容を保持\n\n++++\n<script>window.untrustedExecuted=true</script>\n++++\n');
    step('select valid document');
    await open(sample); await waitText('試験.html を表示');
    await until(async()=>await frame("document.querySelector('h1')?.textContent==='ファイル入力確認'"),'file rendered');
    check('file UTF-8 BOM and untrusted script stripped',await frame("document.body.textContent.includes('内容を保持') && !document.querySelector('script') && !window.untrustedExecuted"));
    check('iframe sandbox and CSP',await ev("document.querySelector('#preview').getAttribute('sandbox')==='' && document.querySelector('#preview').srcdoc.includes(\"default-src 'none'\")"));
    step('download HTML');
    await click('#export');
    const exported=join(downloads,'試験.html');
    await until(async()=>await stat(exported).then(s=>s.size>0).catch(()=>false),'download');
    const saved=await readFile(exported,'utf8');
    check('download exact displayed srcdoc',saved===await ev("document.querySelector('#preview').srcdoc"));
    step('invalid UTF-8');
    const bad=join(work,'bad.adoc');await writeFile(bad,Buffer.from([255,254,255]));
    await open(bad);await waitText('UTF-8 の文書');
    check('invalid UTF-8 preserves preview and download',await ev("document.querySelector('#preview').srcdoc.includes('ファイル入力確認') && document.querySelector('#export').download==='試験.html'"));
    step('oversized input');
    const oversize=join(work,'oversize.adoc');await writeFile(oversize,Buffer.alloc(1024*1024+1,65));
    await open(oversize);await waitText('1 MiB 以下');
    await until(()=>ev("!document.querySelector('#file').disabled"),'oversized file handled');
    check('over 1 MiB file retains previous document',await ev("document.querySelector('#preview').srcdoc.includes('ファイル入力確認')"));
    step('reload and keyboard');
    await call('Page.reload',{ignoreCache:true});
    await until(()=>ev("document.querySelector('#status')?.textContent.includes('文書を選んで')"),'reload');
    check('reload at root works; files are not persisted',await ev("!document.querySelector('#preview')"));
    await call('Input.dispatchKeyEvent',{type:'keyDown',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
    await call('Input.dispatchKeyEvent',{type:'keyUp',key:'Tab',code:'Tab',windowsVirtualKeyCode:9});
    check('sample button is first keyboard focus',await ev("document.activeElement.id==='sample'"));
    // CDP keyDown needs the Enter character to generate keypress and native button activation.
    await call('Input.dispatchKeyEvent',{type:'keyDown',key:'Enter',code:'Enter',windowsVirtualKeyCode:13,nativeVirtualKeyCode:13,text:'\r',unmodifiedText:'\r'});
    await call('Input.dispatchKeyEvent',{type:'keyUp',key:'Enter',code:'Enter',windowsVirtualKeyCode:13});
    await waitText('sample.html を表示');
    await until(async()=>await frame("document.querySelector('h1')?.textContent==='ブラウザーでの表示確認'"),'keyboard sample rendered');
    check('keyboard activation renders',await frame("document.querySelector('h1').getBoundingClientRect().height>0"));
    step('routing, MIME and size');
    check('unknown route is HTTP 404 without SPA fallback',(await fetch(url+'/unknown')).status===404);
    const wasm=requests.find(x=>x.path.endsWith('.wasm'));
    check('WASM MIME',wasm?.type==='application/wasm');
    check('Asciidoctor.js MIME and request',requests.some(x=>x.path==='/vendor/asciidoctor-4.4.0/index.js'&&x.type==='text/javascript'));
    check('no unhandled JS exceptions',exceptions.length===0);
    const files=await readdir(root,{recursive:true});
    const sizes=await Promise.all(files.map(f=>stat(join(root,f))));
    result.distribution={files:sizes.filter(s=>s.isFile()).length,bytes:sizes.filter(s=>s.isFile()).reduce((n,s)=>n+s.size,0)};
    result.wasmRequests=requests.filter(x=>x.path.endsWith('.wasm')).map(x=>({path:x.path,type:x.type})).filter((x,i,a)=>a.findIndex(y=>y.path===x.path)===i);
    result.downloadBytes=Buffer.byteLength(saved);
    result.requestsThroughReload=metrics();
    await writeFile(join(out,'issue-41-wasm-results.json'),JSON.stringify(result,null,2)+'\n');
    console.log(JSON.stringify(result,null,2));
} catch (error) {
    primaryFailure = error;
    // The inputs are synthetic. Keep diagnostic state even if a later cleanup operation fails.
    const diagnostic = {stage, error:String(error.stack??error), url, requests, consoleEvents, exceptions, stderr, lastFrameProbe};
    if (ev && ws?.readyState === WebSocket.OPEN) {
        try {
            diagnostic.dom = await ev("({url:location.href,ready:document.readyState,status:document.querySelector('#status')?.textContent,body:document.body?.innerText.slice(0,1500),frame:document.querySelector('#preview')?.getAttribute('srcdoc')?.slice(0,2500)})");
            await writeFile(join(out,'failure.png'),Buffer.from((await call('Page.captureScreenshot',{format:'png'})).data,'base64'));
        } catch (captureError) { diagnostic.captureError=String(captureError); }
    }
    await writeFile(join(out,'failure.json'),JSON.stringify(diagnostic,null,2)+'\n');
    console.error(JSON.stringify(diagnostic,null,2));
    throw error;
} finally {
    // Browser.close requests orderly shutdown; CDP is expected to disconnect.
    if(ws?.readyState === WebSocket.OPEN){ws.send(JSON.stringify({id:1000000,method:'Browser.close'}));ws.close();}
    server.close();
    if(child.exitCode===null && child.signalCode===null){
        const exited = new Promise(r=>child.once('exit',r));
        await Promise.race([exited,pause(5000)]);
        if(child.exitCode===null && child.signalCode===null){child.kill('SIGTERM');await exited;}
    }
    try { await rm(work,{recursive:true,force:true,maxRetries:10,retryDelay:300}); }
    catch (cleanupError) {
        console.error('Cleanup failed:',cleanupError);
        if (!primaryFailure) throw cleanupError;
    }
}
