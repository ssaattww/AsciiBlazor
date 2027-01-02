// Two real static hosts on loopback: no mock of the WASM runtime, editor or save callback.
import assert from 'node:assert/strict';
import {createServer} from 'node:http';
import {readFile, writeFile, mkdir} from 'node:fs/promises';
import {resolve, extname, sep, join} from 'node:path';
import {chromium} from 'playwright-core';

const [probeRoot,productRoot,editorRoot,fixture,output] = process.argv.slice(2);
if (!output) throw Error('expected probe-wwwroot product-wwwroot installed-editor fixture.svg evidence-dir');
const files = join(output,'reopen'); await mkdir(files,{recursive:true});
const policy=(await readFile('src/AsciiBlazor.Drawio/bridge/editor.csp','utf8')).trim();
const mimes={'.html':'text/html','.js':'text/javascript','.wasm':'application/wasm','.css':'text/css','.json':'application/json','.txt':'text/plain','.svg':'image/svg+xml','.xml':'application/xml','.png':'image/png','.gif':'image/gif','.woff2':'font/woff2'};
const servers=[], origins=[], forbidden=[], seen=new Set();
async function serve(root,port,editor=false) {
    root=resolve(root);
    const server=createServer(async(req,res)=>{
        try {
            const url=new URL(req.url,'http://localhost');
            if(req.method!=='GET' && req.method!=='HEAD') throw Error('read-only');
            const file=resolve(root,'.'+decodeURIComponent(url.pathname==='/'?'/index.html':url.pathname));
            if(!file.startsWith(root+sep))throw Error('outside');
            const bytes=await readFile(file);
            const headers={'Content-Type':mimes[extname(file)]??'application/octet-stream'};
            if(editor&&url.pathname==='/index.html') headers['Content-Security-Policy']=policy;
            res.writeHead(200,headers).end(bytes);
        }catch{res.writeHead(404).end();}
    });
    await new Promise((ok,no)=>server.once('error',no).listen(port,'127.0.0.1',ok));
    servers.push(server);const origin='http://127.0.0.1:'+server.address().port;origins.push(origin);return origin;
}
let browser;
try {
    const app=await serve(probeRoot,0), product=await serve(productRoot,0);
    await serve(editorRoot,41862,true);
    browser=await chromium.launch({executablePath:process.env.CHROMIUM,args:['--disable-dev-shm-usage']});
    async function context(){
        const ctx=await browser.newContext({serviceWorkers:'block',viewport:{width:1280,height:900}});
        await ctx.route('**/*',r=>{
            const req=r.request(),u=new URL(req.url());
            if(!['http:','https:'].includes(u.protocol))return r.continue();
            if(!origins.includes(u.origin)||!['GET','HEAD'].includes(req.method())||req.postData()!==null||
                /mxfile|PRIVATE-PAGE|%3Cmx|%E4%BF%9D%E5%AD%98/i.test(u.search)){
                forbidden.push([req.method(),u.origin,u.pathname]);return r.abort();
            }
            seen.add(u.origin);return r.continue();
        });
        return ctx;
    }
    const ctx=await context(), page=await ctx.newPage();page.setDefaultTimeout(20000);
    const b=name=>page.getByRole('button',{name,exact:true}),can=()=>page.frameLocator('iframe[title="図を編集"]');
    const image=page.locator('#picture');
    async function saveLink(label,file){
        const [dl]=await Promise.all([page.waitForEvent('download'),page.getByRole('link',{name:label}).click()]);
        await dl.saveAs(file);assert.equal(await dl.failure(),null);
    }
    const snap=async()=>{await image.evaluate(e=>e.decode());return image.screenshot();};
    console.log('Starting WASM editor and real DLL checks');
    await page.goto(app+'/?drawio');
    await b('配布後の検証用 DLL を読み込む').click();
    await page.locator('#dll').filter({hasText:'開始時登録=False; 実DLLが編集サービスを登録; ホスト側の ILocalDiagramSurface が必要'}).waitFor();
    await page.locator('input[type=file]').setInputFiles(fixture);
    const orig=await image.getAttribute('src');
    await b('編集').click();await can().getByText('温度の図',{exact:true}).last().dblclick();
    await page.keyboard.press('Control+a');await page.keyboard.insertText('取消される図');await page.keyboard.press('F2');
    await b('取消').click();assert.equal(await image.getAttribute('src'),orig);
    await b('編集').click();await can().getByText('温度の図',{exact:true}).last().dblclick();
    await page.keyboard.press('Control+a');await page.keyboard.insertText('保存テスト');await page.keyboard.press('F2');
    await b('図を保存').click();await page.getByRole('status').filter({hasText:'保存しました'}).waitFor();
    console.log('Saved the edited official two-page graph');
    const edited=join(output,'edited-existing.drawio.svg');await saveLink('SVG を取得',edited);
    await b('編集').click();await can().getByText('保存テスト',{exact:true}).last().waitFor();
    await can().getByText('内部の図',{exact:true}).last().click();
    await can().getByText('PRIVATE-PAGE-8730',{exact:true}).last().waitFor();
    await page.screenshot({path:join(output,'editor-second-page.png')});
    await b('取消').click();
    await b('新規').click();const canvas=can().locator('.geDiagramContainer');await canvas.waitFor();
    await b('図を保存').click();await page.locator('iframe').waitFor({state:'detached'});
    const outSvg=join(files,'edited.drawio.svg');await saveLink('SVG を取得',outSvg);
    const bytes=await readFile(outSvg);assert.match(bytes.toString(),/mxfile/);assert.notDeepEqual(bytes,await readFile(edited));
    await saveLink('参照元の文書を取得',join(files,'diagram.adoc'));
    assert.match(await readFile(join(files,'diagram.adoc'),'utf8'),/^image::edited.drawio.svg\[作図\]$/m);
    // Use the labelled edited graph, rather than a transparent blank, for pixel comparisons.
    await page.locator('input[type=file]').setInputFiles(edited);await page.getByRole('status').filter({hasText:'図を開きました'}).waitFor();
    const before=await snap();await writeFile(join(output,'reference.png'),before);
    console.log('Saved both the new .adoc and SVG; starting fresh product');
    await ctx.close();
    const fresh=await context(), restored=await fresh.newPage();await restored.goto(product+'/');
    const rb=name=>restored.getByRole('button',{name,exact:true});
    restored.setDefaultTimeout(15000);
    async function within(p,end,label) {
        let timer;
        try{return await Promise.race([p,new Promise((_,reject)=>{timer=setTimeout(()=>reject(Error('Deadline at '+label)),Math.max(1,end-Date.now()));})]);}
        finally{clearTimeout(timer);}
    }
    async function openFolder() {
        const [chooser]=await Promise.all([restored.waitForEvent('filechooser'),(async()=>{await rb('ファイル').click();await rb('フォルダを開く').click();})()]);
        await chooser.setFiles(resolve(files));await rb('diagram.adoc').click();await rb('表示').click();await rb('文書のプレビュー').click();
        const end=Date.now()+15000;
        const parentState=()=>restored.evaluate(()=>{
            const f=document.querySelector('iframe.document-frame'), data=f?.srcdoc;
            const images=data?[...new DOMParser().parseFromString(data,'text/html').images]:[];
            return {title:f?.title,srcdocBytes:data?.length??0,images:images.map(im=>[im.alt,im.getAttribute('src')?.slice(0,24)]).slice(0,4)};
        });
        console.log('Preview requested; waiting for committed parent SVG',await within(parentState(),end,'parent state'));
        let uri;
        try {
            // Parent commit alone cannot satisfy the rendered-image check below.
            const handle=await within(restored.waitForFunction(()=>{
                const doc=document.querySelector('iframe[title="文書のプレビュー"][srcdoc]')?.srcdoc;
                if(!doc)return false;
                const img=new DOMParser().parseFromString(doc,'text/html').querySelector('img[alt="作図"]');
                const src=img?.getAttribute('src');return src?.startsWith('data:image/svg+xml;base64,')&&src;
            },undefined,{timeout:Math.max(1,end-Date.now()),polling:80}),end,'committed SVG');
            uri=await within(handle.jsonValue(),end,'parent SVG value');
        } catch(e) {
            console.error('Last parent state:',await within(parentState(),Date.now()+1000,'diagnostic parent state'));
            throw e;
        }
        console.log('Committed SVG URI length='+uri.length);
        let transitions=0,last='';
        while(Date.now()<end) {
            for(const frame of restored.frames().filter(f=>f.parentFrame()===restored.mainFrame())) {
                const url=frame.url().split('?')[0].slice(0,120);
                try {
                    const state=await within(frame.evaluate(expected=>{
                        const im=document.querySelector('img[alt="作図"]');
                        return {matched:im?.currentSrc===expected,complete:im?.complete??false,width:im?.naturalWidth??0};
                    },uri),end,'reading rendered frame '+url);
                    const info=JSON.stringify({url,...state});
                    if(info!==last){console.log('Frame observation: '+info);last=info;}
                    if(!state.matched||!state.complete||!state.width)continue;
                    console.log('Begin decode: '+info);
                    const measured=await within(frame.evaluate(async expected=>{
                        const im=document.querySelector('img[alt="作図"]');
                        if(!im||im.currentSrc!==expected)return null;
                        await im.decode();
                        return im.isConnected&&im.currentSrc===expected?{width:im.naturalWidth,src:im.currentSrc}:null;
                    },uri),end,'decoding rendered frame '+info);
                    console.log('End decode: width='+(measured?.width??0));
                    if(measured?.width){console.log('Rendered committed SVG: width='+measured.width+', frame transitions='+transitions);return measured;}
                } catch(error) {
                    if(Date.now()>=end||(!frame.isDetached()&&!/Frame was detached|Execution context was destroyed|Cannot find context with specified id/i.test(error.message)))throw error;
                    transitions++;console.log('Frame replaced; transition='+transitions);
                }
            }
            await new Promise(r=>setTimeout(r,40));
        }
        throw Error('Committed SVG not drawn by deadline. Last observation='+last+', frame transitions='+transitions);
    }
    let figure = await openFolder();
    // Both downloaded pieces of the newly-created diagram resolve on a fresh app session.
    assert.equal(figure.width,1);
    // Re-select a folder with the edited graph and compare its pixels without app-specific margins.
    await writeFile(outSvg,await readFile(edited));await restored.reload();
    figure=await openFolder();
    const actual=figure.src;assert.ok(figure.width>1 && actual.startsWith('data:image/svg+xml;base64,'));
    assert.match(Buffer.from(actual.split(',')[1],'base64').toString(),/保存テスト/);
    const picture=await fresh.newPage();await picture.setContent('<body style="margin:0"><img alt="view"></body>');
    const target=picture.getByRole('img');async function pixels(src){await target.evaluate((im,url)=>{im.src=url;return im.decode();},src);return target.screenshot();}
    const expected=await pixels('data:image/svg+xml;base64,'+(await readFile(edited)).toString('base64')), presented=await pixels(actual);
    assert.deepEqual(presented,expected);await writeFile(join(output,'product-preview.png'),presented);
    assert.deepEqual(forbidden,[]);assert.equal(seen.size,3);
    console.log('PASS: late-loaded actual DrawioModule registered ILocalDiagramEditor and needed a host surface; official WASM edit/cancel, saved 2-page SVG, fresh new-document reference and SVG, product preview matches edited pixels; external HTTP requests=0.');
} finally { await browser?.close(); for(const s of servers) s.close(); }
