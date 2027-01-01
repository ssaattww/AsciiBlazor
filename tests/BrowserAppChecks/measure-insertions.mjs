import { createServer } from "node:http";
import { mkdtemp, mkdir, readFile, rm } from "node:fs/promises";
import { extname, join, resolve, sep } from "node:path";
import { tmpdir } from "node:os";
import { chromium } from "playwright-core";
import { verifyInsertions } from "./insertions.mjs";

const root=resolve(process.argv[2]), evidence=resolve(process.argv[3]);
const temp=await mkdtemp(join(tmpdir(),"ascii-insertions-"));
await mkdir(evidence,{recursive:true});
const mime={".js":"text/javascript",".html":"text/html",".wasm":"application/wasm",".css":"text/css",".json":"application/json"};
const server=createServer(async(req,res)=>{
    try {
        const path=new URL(req.url,"http://localhost").pathname;
        if(!path.startsWith("/app/"))throw Error();
        const file=resolve(root,path.slice(5)||"index.html");
        if(!file.startsWith(root+sep))throw Error();
        const bytes=await readFile(file);
        res.writeHead(200,{"Content-Type":mime[extname(file)]??"application/octet-stream"}).end(bytes);
    }catch{if(!res.headersSent)res.writeHead(404);res.end();}
});
await new Promise(r=>server.listen(0,"127.0.0.1",r));
let browser;
try {
    browser=await chromium.launch({executablePath:process.env.CHROMIUM,args:["--no-sandbox","--disable-dev-shm-usage"]});
    const page=await browser.newPage({viewport:{width:1280,height:900}});
    await page.goto("http://127.0.0.1:"+server.address().port+"/app/");
    const action=async(group,text)=>{await page.getByRole("button",{name:group,exact:true}).click();await page.getByRole("button",{name:text,exact:true}).click();};
    const pick=async(name,file)=>{const [chooser]=await Promise.all([page.waitForEvent("filechooser"),action("ファイル",name)]);await chooser.setFiles(file);};
    const frame=()=>page.frameLocator("iframe");
    await verifyInsertions({page,frame,action,pick,evidence,temp,measure:true});
}finally{await browser?.close();server.close();await rm(temp,{force:true,recursive:true});}
