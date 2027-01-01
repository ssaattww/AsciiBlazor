import assert from "node:assert/strict";
import { createServer } from "node:http";
import { readFile, writeFile, mkdir, mkdtemp, cp, rm } from "node:fs/promises";
import { extname, join, resolve, sep } from "node:path";
import { tmpdir } from "node:os";
import { fileURLToPath } from "node:url";
import { chromium } from "playwright-core";

const root = resolve(process.argv[2]), evidence = resolve(process.argv[3]);
const temp = await mkdtemp(join(tmpdir(), "asciiblazor-web-"));
await mkdir(evidence, { recursive: true });
const mime = { ".js":"text/javascript", ".html":"text/html", ".wasm":"application/wasm", ".css":"text/css", ".json":"application/json" };
const server = createServer(async (req, res) => {
    try {
        const url = new URL(req.url, "http://localhost");
        if (!url.pathname.startsWith("/app/")) throw Error();
        const file = resolve(root, url.pathname.slice(5) || "index.html");
        if (!file.startsWith(root + sep)) throw Error();
        const bytes=await readFile(file);
        res.writeHead(200, { "Content-Type": mime[extname(file)] ?? "application/octet-stream" }).end(bytes);
    } catch { if (!res.headersSent) res.writeHead(404); res.end(); }
});
await new Promise(r=>server.listen(0,"127.0.0.1",r));
let browser, page;
try {
    const origin = "http://127.0.0.1:" + server.address().port;
    browser = await chromium.launch({ executablePath: process.env.CHROMIUM, args:["--no-sandbox","--disable-dev-shm-usage"] });
    page = await browser.newPage({ viewport: {width:1280,height:900} });
    const errors=[], external=[];
    page.on("pageerror", e=>errors.push(e.message));
    page.on("console", msg=>{ if (msg.type()==="error") console.error(msg.text()); });
    page.on("request", req=>{ if (/^https?:/.test(req.url()) && !req.url().startsWith(origin+"/")) external.push(req.url()); });
    await page.goto(origin+"/app/");
    const action = async (group, text) => {
        await page.getByRole("button", {name:group, exact:true}).click();
        await page.getByRole("button", {name:text, exact:true}).click();
    };
    const pick = async (name, file) => {
        const [chooser] = await Promise.all([page.waitForEvent("filechooser"),action("ファイル",name)]);
        await chooser.setFiles(file);
    };
    const frame = () => page.frameLocator("iframe");
    const catalog = fileURLToPath(new URL("../../samples/element-catalog/",import.meta.url));
    const selected = join(temp,"catalog");
    await cp(catalog,selected,{recursive:true});
    await pick("フォルダを開く",selected);
    await page.getByRole("button",{name:"element-catalog.adoc",exact:true}).click();
    await frame().getByRole("heading",{name:/観測ノート/}).first().waitFor();
    await frame().locator("img[alt='四角い観測窓']").first().waitFor();
    assert(await frame().locator("img[alt='四角い観測窓']").first().evaluate(img=>img.complete && img.naturalWidth>0));
    await frame().getByText(/public record Reading/).first().waitFor();
    await page.screenshot({path:join(evidence,"catalog.png")});
    console.log("PASS: published app under /app/, actual catalog with decoded image and tagged local quote");

    const source = join(temp,"entry.adoc");
    const original = Buffer.from("\ufeff= 動作確認\r\n\r\n最初の本文\r\n");
    await writeFile(source,original);
    await pick("文書を開く",source);
    const para=frame().getByText("最初の本文",{exact:true}).last();
    await para.click();
    const editor=frame().locator("[contenteditable=true]:focus, textarea:focus, input:focus").first();
    await editor.waitFor();
    await page.keyboard.press("End");
    await page.keyboard.insertText("追記");
    await page.keyboard.press("Control+z");
    await page.keyboard.press("Control+y");
    await page.keyboard.press("Escape");
    await frame().getByText("最初の本文追記",{exact:true}).first().waitFor();
    const dl=async(label,file)=>{
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル",label)]);
        await download.saveAs(file);
        assert.equal(await download.failure(),null);
    };
    const copy=join(temp,"copy.adoc");
    await dl("編集した文書のコピーをダウンロード",copy);
    assert.deepEqual(await readFile(source),original);
    assert.deepEqual(await readFile(copy),Buffer.from(original.toString("utf8").replace("最初の本文","最初の本文追記")));
    await pick("文書を開く",copy);
    await frame().getByText("最初の本文追記",{exact:true}).first().waitFor();
    const exported=join(temp,"export.html");
    await dl("HTML をダウンロード",exported);
    assert.match(await readFile(exported,"utf8"),/最初の本文追記/);
    assert.deepEqual(errors,[]);
    assert.deepEqual(external,[]);
    await page.screenshot({path:join(evidence,"reopened.png")});
    console.log("PASS: direct edit, Undo/Redo, byte-exact copy with BOM/CRLF, unchanged original, reopen and independent HTML download");
} catch (err) {
    if (page) { console.error((await page.locator("body").innerText()).slice(-1200)); await page.screenshot({path:join(evidence,"failure.png")}); }
    throw err;
} finally { await browser?.close(); server.close(); await rm(temp,{recursive:true,force:true}); }
