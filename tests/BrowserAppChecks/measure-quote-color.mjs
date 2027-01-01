import { createServer } from "node:http";
import { mkdtemp, mkdir, readFile, rm } from "node:fs/promises";
import { extname, join, resolve, sep } from "node:path";
import { tmpdir } from "node:os";
import { chromium } from "playwright-core";
import { verifyQuoteColor, verifyQuoteLimit } from "./quote-color.mjs";

const root=resolve(process.argv[2]), evidence=resolve(process.argv[3]);
const temp=await mkdtemp(join(tmpdir(),"ascii-quote-color-"));
await mkdir(evidence,{recursive:true});
const mime={".js":"text/javascript",".html":"text/html",".wasm":"application/wasm",".css":"text/css",".json":"application/json"};
// Observe existing calls in the served test copy, not the product.
const probe=(file,bytes)=>{
    const size="value=>new TextEncoder().encode(JSON.stringify(value)).length";
    if(file.endsWith("/js/file-preview.js")){
        const src=bytes.toString("utf8"), entry=/codeListings\(quoteResults(?:, quoteHints=\[\])?\) \{/;
        const output="return Array.from(code, ([node, format]) => ({";
        if(!entry.test(src)||!src.includes(output))throw Error("codeListings probe anchor");
        const finish=["...quotes.codePlacement(node) }));","...quotes.codeHint(node, quoteHints) }));"].find(x=>src.includes(x));
        if(!finish)throw Error("codeListings result probe anchor");
        return src.replace(entry,m=>m+" const before=("+size+")([...arguments]);")
           .replace(output,"const observed=Array.from(code, ([node, format]) => ({")
           .replace(finish,m=>m+" globalThis.quoteProbe.push(['listings',before,("+size+")(observed)]); return observed;");
    }
    if(file.endsWith("/js/visual-document.js")){
        const src=bytes.toString("utf8"), entry="    const existing = mounts.get(frame);", call="dotnet.invokeMethodAsync('ColorLiveCode',";
        if(!src.includes(entry)||!src.includes(call))throw Error("ColorLiveCode probe anchor");
        const wrapper="    const observeColor=(...args)=>{const before=("+size+")(args.slice(1));return dotnet.invokeMethodAsync(...args).then(result=>{globalThis.quoteProbe.push(['color',before,("+size+")(result)]);return result;});};\n";
        const readProbe="    const observeRead=(...args)=>dotnet.invokeMethodAsync(...args).then(result=>{globalThis.quoteProbe.push(['quote-read',args[3].length,result===null?null:result.length]);return result;});\n";
        return src.replaceAll(call,"observeColor('ColorLiveCode',").replace("dotnet.invokeMethodAsync('ReadLiveQuotes',","observeRead('ReadLiveQuotes',").replace(entry,wrapper+readProbe+entry);
    }
    return bytes;
};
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
    await page.addInitScript(()=>{globalThis.quoteProbe=[];});
    await page.goto("http://127.0.0.1:"+server.address().port+"/app/");
    const action=async(group,text)=>{await page.getByRole("button",{name:group,exact:true}).click();await page.getByRole("button",{name:text,exact:true}).click();};
    const pick=async(name,file)=>{const [chooser]=await Promise.all([page.waitForEvent("filechooser"),action("ファイル",name)]);await chooser.setFiles(file);};
    const frame=()=>page.frameLocator("iframe");
    if(["limit","overflow"].includes(process.argv[4]))await verifyQuoteLimit({page,frame,action,pick,evidence,temp,observeOverflow:process.argv[4]==="overflow"});
    else await verifyQuoteColor({page,frame,action,pick,evidence,temp,measure:process.argv[4]!=="quick"});
    console.log("QUOTE_COLOR_PROBE "+JSON.stringify(await page.evaluate(()=>globalThis.quoteProbe)));
}finally{await browser?.close();server.close();await rm(temp,{force:true,recursive:true});}
