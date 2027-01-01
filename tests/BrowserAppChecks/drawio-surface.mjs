// WebView2 のプロセス間通知だけを置き換え、配布するブリッジと固定版エディターはそのまま使う。
import assert from 'node:assert/strict';
import {readFile, writeFile, mkdir} from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {chromium} from 'playwright-core';

const [editorDir, input, outDir] = process.argv.slice(2);
if (!outDir) throw Error('usage: drawio-surface.mjs <installed editor> <Duck .dio.svg> <output>');
await mkdir(outDir,{recursive:true});
const bridgeDir=fileURLToPath(new URL('../../src/AsciiBlazor.Drawio/bridge/',import.meta.url));
const origins=new Map([['https://bridge.asciiblazor.localhost',bridgeDir],['https://editor.asciiblazor.localhost',editorDir]]);
const host=[...origins.keys()][0], outside=[];
const mime={html:'text/html',js:'application/javascript',css:'text/css',txt:'text/plain',svg:'image/svg+xml',png:'image/png',gif:'image/gif',xml:'application/xml',woff2:'font/woff2',json:'application/json'};
const browser=await chromium.launch({executablePath:process.env.CHROMIUM,args:['--disable-dev-shm-usage']});
try {
    const context=await browser.newContext({viewport:{width:1280,height:950},serviceWorkers:'block'});
    let gate;
    await context.route('**/*',async route=>{
        const url=new URL(route.request().url()),root=origins.get(url.origin);
        if(!root){outside.push(url.href);return route.abort();}
        const file=path.resolve(root,'.'+decodeURIComponent(url.pathname));
        if(!file.startsWith(path.resolve(root)+path.sep))return route.abort();
        const headers=path.basename(file)==='index.html'&&root===editorDir ? {'Content-Security-Policy':(await readFile(path.join(bridgeDir,'editor.csp'),'utf8')).trim()} : {};
        if(root===editorDir){
            if(url.pathname==='/index.html'){
                gate.requested();
                await gate.released;
                gate.policyServed=true;
            }else gate.editorResourceObserved=true;
        }
        await route.fulfill({path:file,headers,contentType:mime[path.extname(file).slice(1)]??'application/octet-stream'});
    });
    async function open(source) {
        const page=await context.newPage();
        let requested,release;
        const arrived=new Promise(r=>requested=r),released=new Promise(r=>release=r);
        gate={requested,released,policyServed:false,editorResourceObserved:false};
        await page.exposeBinding('verifyEditorBoundary',()=>gate.policyServed&&gate.editorResourceObserved);
        await page.addInitScript(source=>{
            if(window!==window.top)return;
            const callbacks=[];window.readyMessages=0;
            window.testDiagnostic=text=>callbacks.forEach(cb=>cb({data:{event:"diagnostic",text}}));
            window.chrome??={};
            window.chrome.webview={
                addEventListener:(name,callback)=>callbacks.push(callback),
                async postMessage(message){
                    if(message.event==='ready'){
                        window.readyMessages++;
                        // The same order-dependent fail-closed gate as native WebView2.
                        if(!await window.verifyEditorBoundary()){window.guardRefused=true;return;}
                        const xml=new DOMParser().parseFromString(source,'text/xml').documentElement;
                        const model=xml.localName==='mxfile'?source:xml.getAttribute('content');
                        callbacks.forEach(cb=>cb({data:{event:'open',model}}));
                    } else if(message.event==='save')window.exported=message.svg;
                    else if(message.event==='exit')window.cancelled=true;
                }
            };
        },source);
        await page.goto(host+'/index.html',{waitUntil:'domcontentloaded'});
        try{
            await arrived;
            // Do not release the genuine iframe index until ready is still absent.
            // Wrong-origin and wrong-window init messages may not open the gate either.
            await page.evaluate(()=>{
                const frame=document.querySelector('iframe');
                for(const [origin,source] of [['https://editor.asciiblazor.localhost',window],['https://wrong.invalid',frame.contentWindow]])
                    window.dispatchEvent(new MessageEvent('message',{origin,source,data:'{"event":"init"}'}));
            });
            assert.equal(await page.evaluate(()=>window.readyMessages),0,'Native ready was emitted before the official iframe initialized.');
            await page.evaluate(()=>window.testDiagnostic('profile=別; script=未取得 <b>plain</b>'));
            assert.equal(await page.locator('#status').textContent(),'図を開いています… profile=別; script=未取得 <b>plain</b>');
            assert.equal(await page.locator('#status b').count(),0,'Diagnostic is plain text.');
        }finally{release();}
        await page.waitForFunction(()=>!document.getElementById('save').disabled);
        await page.evaluate(()=>{
            const frame=document.querySelector('iframe');
            window.dispatchEvent(new MessageEvent('message',{origin:'https://editor.asciiblazor.localhost',source:frame.contentWindow,data:'{"event":"init"}'}));
        });
        assert.equal(await page.evaluate(()=>window.readyMessages),1,'Duplicate init emitted another ready.');
        assert.equal(await page.evaluate(()=>!!window.guardRefused),false,'Native guard refused normal editor startup.');
        await page.evaluate(()=>window.testDiagnostic('late'));
        assert.equal(await page.locator('#status').textContent(),'','Late diagnostic must not change loaded editor status.');
        return page;
    }
    async function save(page){
        await page.getByRole('button',{name:'図を保存'}).click();
        await page.waitForFunction(()=>typeof window.exported==='string');
        return await page.evaluate(()=>window.exported);
    }
    const jp='動作確認ブラウザー';
    let page=await open(await readFile(input,'utf8'));
    await page.frameLocator('iframe').getByText('ブラウザー',{exact:true}).last().dblclick();
    await page.keyboard.press('Control+a');await page.keyboard.insertText(jp);await page.keyboard.press('F2');
    const duck=await save(page);
    await page.close();page=await open(duck);
    await page.frameLocator('iframe').getByText(jp,{exact:true}).last().waitFor();
    await page.screenshot({path:path.join(outDir,'official-reopen.png')});
    await page.getByRole('button',{name:'取り消す'}).click();
    assert.equal(await page.evaluate(()=>window.cancelled && !window.exported),true);await page.close();
    await writeFile(path.join(outDir,'duck.dio.svg'),duck);
    const diagram=(name,id,label)=>'<diagram name="'+name+'" id="'+id+'"><mxGraphModel><root><mxCell id="0"/><mxCell id="1" parent="0"/><mxCell id="2" value="'+label+'" style="rounded=1;whiteSpace=wrap;html=1;" vertex="1" parent="1"><mxGeometry x="100" y="80" width="160" height="80" as="geometry"/></mxCell></root></mxGraphModel></diagram>';
    const model='<mxfile>'+diagram('公開する図','visible','&lt;b&gt;温度の図&lt;/b&gt;')+diagram('内部の図','secret','PRIVATE-PAGE-8730')+'</mxfile>';
    page=await open(model);
    await page.frameLocator('iframe').getByText('温度の図',{exact:true}).last().waitFor();
    const multiple=await save(page);
    await writeFile(path.join(outDir,'two-pages.drawio.svg'),multiple);
    await page.close();page=await open(multiple);
    await page.frameLocator('iframe').getByText('内部の図',{exact:true}).last().click();
    await page.frameLocator('iframe').getByText('PRIVATE-PAGE-8730',{exact:true}).last().waitFor();
    await page.screenshot({path:path.join(outDir,'second-page.png')});
    await page.close();
    page=await open('<mxfile><diagram name="ページ 1"><mxGraphModel><root><mxCell id="0"/><mxCell id="1" parent="0"/></root></mxGraphModel></diagram></mxfile>');
    // A figure inserted from the caret starts blank; saving an untouched canvas must be safe too.
    const empty=await save(page);assert.ok(empty.includes('&lt;mxfile'));
    assert.deepEqual(outside,[]);console.log('PASS: delayed official iframe initialization authorizes native only after policy/local resource observation; wrong source/origin and duplicate init rejected; official edit/save/reopen, cancel, Japanese formatting, two-page local model; external requests=0');
}finally{await browser.close();}
