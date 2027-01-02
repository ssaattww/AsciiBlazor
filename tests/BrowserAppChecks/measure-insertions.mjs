import { inspectVisibleStyleKeys, verifyStyleKeysInTransit, verifyStyleHandoff, measureInlineStyle, verifyInlineStyle, verifyStyleKeys } from "./inline-style.mjs";
import { createServer } from "node:http";
import { mkdtemp, mkdir, readFile, rm } from "node:fs/promises";
import { extname, join, resolve, sep } from "node:path";
import { tmpdir } from "node:os";
import { chromium } from "playwright-core";
import { measureImageEditing } from "./image-editing.mjs";
import { verifyInsertions, verifyDelayedInsertions } from "./insertions.mjs";

const root=resolve(process.argv[2]), evidence=resolve(process.argv[3]);
const temp=await mkdtemp(join(tmpdir(),"ascii-insertions-"));
await mkdir(evidence,{recursive:true});
const mime={".js":"text/javascript",".html":"text/html",".wasm":"application/wasm",".css":"text/css",".json":"application/json"};
// Observe the existing bridge in the served test copy only, without changing
// the editor or adding host requests. JSON sizes are UTF-8 at the JS boundary.
function probe(file,bytes){
    if(!file.endsWith("/js/visual-document.js"))return bytes;
    let src=bytes.toString("utf8");
    if(["visible-keys","held-keys","handoff","image","style-test","style","style-keys"].includes(process.argv[4])){
        const anchor="        port1.onmessage = e => {";if(!src.includes(anchor))throw Error("helper probe anchor");
        return src.replace(anchor,anchor+" globalThis.insertProbe.events.push(e.data?.type??typeof e.data);");
    }
    const entry="    const {clean, slots} = mapping.decorate(sourceTree,owners);";
    if(src.includes(entry))src=src.replace(entry,entry+" globalThis.insertProbe.editable.push(Array.isArray(arguments[6])?new TextEncoder().encode(JSON.stringify(arguments[6])).length:0);");
    const old="    const existing = mounts.get(frame);";
    const dispatch="        port1.onmessage = e => {";
    const call="insertElement(kind) { return ready.then";
    if(!src.includes(old)||!src.includes(dispatch)||!src.includes(call))throw Error("probe anchor");
    return src.replace(old,old+" globalThis.insertProbe.mounts.push(Array.isArray(arguments[4])?new TextEncoder().encode(JSON.stringify(arguments[4])).length:0);")
              .replace(dispatch,dispatch+" globalThis.insertProbe.events.push(e.data?.type??typeof e.data);")
              .replace(call,"insertElement(kind) { globalThis.insertProbe.inserts++; return ready.then");
}
const server=createServer(async(req,res)=>{
    try {
        const path=new URL(req.url,"http://localhost").pathname;
        if(!path.startsWith("/app/"))throw Error();
        const file=resolve(root,path.slice(5)||"index.html");
        if(!file.startsWith(root+sep))throw Error();
        const bytes=probe(file,await readFile(file));
        res.writeHead(200,{"Content-Type":mime[extname(file)]??"application/octet-stream"}).end(bytes);
    }catch{if(!res.headersSent)res.writeHead(404);res.end();}
});
await new Promise(r=>server.listen(0,"127.0.0.1",r));
let browser;
try {
    browser=await chromium.launch({executablePath:process.env.CHROMIUM,args:["--no-sandbox","--disable-dev-shm-usage","--disable-gpu"]});
    const page=await browser.newPage({viewport:{width:1280,height:900}});
    await page.addInitScript(()=>{globalThis.insertProbe={editable:[],mounts:[],events:[],inserts:0};});
    await page.goto("http://127.0.0.1:"+server.address().port+"/app/");
    const action=async(group,text)=>{await page.getByRole("button",{name:group,exact:true}).click();await page.getByRole("button",{name:text,exact:true}).click();};
    const pick=async(name,file)=>{const [chooser]=await Promise.all([page.waitForEvent("filechooser"),action("ファイル",name)]);await chooser.setFiles(file);};
    const frame=()=>page.frameLocator("iframe");
    if(process.argv[4]==="visible-keys")await inspectVisibleStyleKeys({page,frame,pick,temp},process.argv[5]);
    else if(process.argv[4]==="held-keys")await verifyStyleKeysInTransit({page,frame,pick,temp},process.argv[5]);
    else if(process.argv[4]==="handoff")await verifyStyleHandoff({page,frame,pick,temp},process.argv[5],process.argv[6]==="above");
    else if(process.argv[4]==="style-test")await verifyInlineStyle({page,frame,action,pick,evidence,temp});
    else if(process.argv[4]==="style-keys")await verifyStyleKeys({page,frame,pick,temp},process.argv[5]);
    else if(process.argv[4]==="style")await measureInlineStyle({page,frame,pick,temp},process.argv[5]);
    else if(process.argv[4]==="image")await measureImageEditing({page,frame,pick,temp},process.argv[5]);
    else if(process.argv[4]==="delayed")await verifyDelayedInsertions({page,frame,action,pick,evidence,temp});
    else await verifyInsertions({page,frame,action,pick,evidence,temp,measure:true});
    console.log("INSERTION_PROBE "+JSON.stringify(await page.evaluate(()=>globalThis.insertProbe)));
}finally{await browser?.close();server.close();await rm(temp,{force:true,recursive:true});}
