import { verifyStyleKeysInTransit, verifyStyleHandoff, verifyInlineStyle, verifyStyleKeys } from "./inline-style.mjs";
import { verifyImageEditing } from "./image-editing.mjs";
import { verifyCatalogClicks,verifyTableOwner } from "./click-owners.mjs";
import { verifyBlockSource } from "./block-source.mjs";
import { verifyListEntries, verifyListOwnership } from "./list-entries.mjs";
import { verifyListScroll } from "./list-scroll.mjs";
import { verifyQuoteColor, verifyQuoteLimit } from "./quote-color.mjs";
import { verifyInsertions, verifyDelayedInsertions } from "./insertions.mjs";
import { verifyQuoteRanges } from "./quote-ranges.mjs";
import { verifyDrawioShare } from "./drawio-share.mjs";
import { assertCatalogAppearance, verifyAdmonitions, verifyDocinfo, verifyTableCaptions, verifyNestedTableCaptions } from "./appearance.mjs";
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
    // Log the browser-owned prompt lifecycle independently from Playwright's
    // Dialog object. A protocol failure remains a failure, even if the page survives.
    let departureSequence=0;
    const cancelDeparture=async(cdp,method)=>{
        const sequence=++departureSequence;
        const observe=(phase,data={})=>console.log("beforeunload",JSON.stringify({
            sequence,method,phase,browser:browser.version(),ms:Math.round(performance.now()),...data
        }));
        const opening=e=>observe("cdp-opening",{type:e.type,frameId:e.frameId,hasBrowserHandler:e.hasBrowserHandler});
        const closed=e=>observe("cdp-closed",{frameId:e.frameId,result:e.result});
        cdp.on("Page.javascriptDialogOpening",opening);
        cdp.on("Page.javascriptDialogClosed",closed);
        // Keep a subscription until dismissal finishes so Playwright cannot
        // automatically close the dialog when its last listener is removed.
        const keepDialogOpen=()=>{};
        page.on("dialog",keepDialogOpen);
        try {
            await cdp.send("Page.enable");
            const waiting = page.waitForEvent("dialog",{timeout:10000});
            observe("request");
            const operation = cdp.send(method);
            const dialog = await waiting;
            observe("playwright-opening",{type:dialog.type()});
            assert.equal(dialog.type(),"beforeunload");
            observe("dismiss-start");
            await dialog.dismiss();
            observe("dismiss-completed");
            await operation;
            observe("request-completed");
            assert(!page.isClosed());
        } finally {
            page.off("dialog",keepDialogOpen);
            cdp.off("Page.javascriptDialogOpening",opening);
            cdp.off("Page.javascriptDialogClosed",closed);
        }
    };
    // Request reload at the browser protocol level, like the tab-close test below.
    // Playwright reload has a navigation deadline even while a beforeunload
    // prompt is open; a slow runner may cancel the operation before dismissal.
    const cancelReload=async()=>{
        const cdp=await page.context().newCDPSession(page);
        try { await cancelDeparture(cdp,"Page.reload"); }
        finally { await cdp.detach(); }
    };
    const reloadWithoutPrompt=async()=>{
        const dialogs=[];
        const watch=d=>{dialogs.push(d.type());return d.accept();};
        page.on("dialog",watch);
        await page.reload();
        await page.getByRole("button",{name:"ファイル",exact:true}).waitFor();
        page.off("dialog",watch);
        assert.deepEqual(dialogs,[]);
    };
    // With no document, arrows skip disabled Save/Export. An outside click dismisses the popup.
    const fileMenu = page.getByRole("button",{name:"ファイル",exact:true});
    const openCommand = page.getByRole("button",{name:"文書を開く",exact:true});
    await fileMenu.click();
    await fileMenu.press("ArrowUp");
    await page.waitForFunction(()=>document.activeElement?.textContent==="フォルダを開く");
    await page.keyboard.press("ArrowDown");
    await page.waitForFunction(()=>document.activeElement?.textContent==="文書を開く");
    await page.keyboard.press("Escape");
    await openCommand.waitFor({state:"hidden"});
    await page.waitForFunction(()=>document.activeElement?.textContent==="ファイル");
    await fileMenu.click();
    await openCommand.waitFor();
    await page.mouse.click(600,300);
    await openCommand.waitFor({state:"hidden"});
    const catalog = fileURLToPath(new URL("../../samples/element-catalog/",import.meta.url));
    const selected = join(temp,"catalog");
    await cp(catalog,selected,{recursive:true});
    await pick("フォルダを開く",selected);
    await verifyDrawioShare({page, action, frame, browser, selected, evidence, temp});
    await page.getByRole("button",{name:"element-catalog.adoc",exact:true}).click();
    await frame().getByRole("heading",{name:/観測ノート/}).first().waitFor();
    await frame().locator("img[alt='四角い観測窓']").first().waitFor();
    assert(await frame().locator("img[alt='四角い観測窓']").first().evaluate(img=>img.complete && img.naturalWidth>0));
    await frame().getByText(/public record Reading/).first().waitFor();
    await assertCatalogAppearance(frame());
    const visibleSize = await page.locator("iframe").boundingBox();
    assert(visibleSize.width > 850 && visibleSize.height > 750, "document should fill available viewport");
    await page.screenshot({path:join(evidence,"catalog.png")});
    const embedded = frame().locator("img[alt='四角い観測窓']").first();
    await embedded.scrollIntoViewIfNeeded();
    await page.screenshot({path:join(evidence,"catalog-image.png")});
    await frame().getByText(/public record Reading/).first().scrollIntoViewIfNeeded();
    await page.screenshot({path:join(evidence,"catalog-quote.png")});
    console.log("PASS: published app under /app/, actual catalog with decoded image and tagged local quote");
    for(const [label,raw] of [["摂氏で記録します。","温度:: 摂氏で記録します。"],["毎朝です。","いつ測りますか？:: 毎朝です。"],["項目に属する二つ目の段落です。","+\n項目に属する二つ目の段落です。"]]){
        await frame().getByText(label,{exact:true}).last().click();
        const input=page.locator("textarea.element-metadata-editor:focus");await input.waitFor();
        assert.equal(await input.inputValue(),raw);await input.press("Escape");await input.waitFor({state:"hidden"});
    }

    await verifyCatalogClicks({page,frame,evidence,catalog});
    await verifyTableCaptions({page,frame,evidence});
    await verifyAdmonitions({page, frame, action, evidence, browser});
    await verifyNestedTableCaptions({page,frame,action,pick,evidence,temp,browser});
    await verifyTableOwner({page,frame,action,pick,evidence,temp});
    // Re-select the copied folder so the browser reads the newly saved sidecar.
    const sheet = join(selected,"docinfo.html");
    await writeFile(sheet,(await readFile(sheet,"utf8")).replace("#245466","#8b4513"));
    await pick("フォルダを開く",selected);
    await page.getByRole("button",{name:"element-catalog.adoc",exact:true}).click();
    await action("表示","文書のプレビュー");
    await assertCatalogAppearance(frame(),"rgb(139, 69, 19)");
    await page.screenshot({path:join(evidence,"catalog-docinfo-custom.png")});
    await verifyQuoteRanges({page,frame,action,pick,evidence,temp});
    await verifyQuoteColor({page,frame,action,pick,evidence,temp});
    await verifyStyleKeysInTransit({page,frame,pick,temp});
    await verifyStyleHandoff({page,frame,pick,temp});
    await verifyStyleHandoff({page,frame,pick,temp},"held",true);
    await verifyStyleHandoff({page,frame,pick,temp},"render",true);
    await verifyInlineStyle({page,frame,action,pick,evidence,temp});
    await verifyStyleKeys({page,frame,pick,temp});
    await verifyImageEditing({page,frame,action,pick,evidence,temp});
    await verifyInsertions({page,frame,action,pick,evidence,temp});
    await verifyListScroll({page,frame,action,pick,evidence,temp});
    await verifyListEntries({page,frame,action,pick,evidence,temp,catalog});
    await verifyListOwnership({page,frame,action,pick,evidence,temp});
    await verifyBlockSource({page,frame,action,pick,evidence,temp,catalog});
    await verifyDelayedInsertions({page,frame,action,pick,evidence,temp});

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
    assert.equal(await editor.inputValue(),"最初の本文");
    await page.keyboard.press("Control+y");
    assert.equal(await editor.inputValue(),"最初の本文追記");
    await page.locator(".document-name").filter({hasText:"*"}).waitFor();
    await cancelReload();
    // Browser confirmation can take focus out of the frame. Exercise that ordinary blur path
    // in both Chrome variants, then reselect the same preserved paragraph for editing.
    const dirtyEntry=page.locator(".document-name").filter({hasText:"entry.adoc *"});
    await dirtyEntry.click();
    const retainedParagraph=frame().getByText("最初の本文追記",{exact:true}).first();
    await retainedParagraph.waitFor();
    await dirtyEntry.waitFor();
    await retainedParagraph.click();
    assert.equal(await editor.inputValue(),"最初の本文追記");
    await page.keyboard.press("Escape");
    await frame().getByText("最初の本文追記",{exact:true}).first().waitFor();
    const dl=async(label,file)=>{
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル",label)]);
        await download.saveAs(file);
        assert.equal(await download.failure(),null);
    };
    const copy=join(temp,"copy.adoc");
    await dl("編集した文書のコピーをダウンロード",copy);
    const confirmCopy=()=>page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true});
    await confirmCopy().waitFor();
    await cancelReload();
    await frame().getByText("最初の本文追記",{exact:true}).first().waitFor();
    const retry=join(temp,"retry.adoc");
    await dl("編集した文書のコピーをダウンロード",retry);
    assert.deepEqual(await readFile(copy),await readFile(retry));
    await confirmCopy().click();
    await confirmCopy().waitFor({state:"hidden"});
    assert(!(await page.locator(".document-name").innerText()).endsWith("*"));
    await reloadWithoutPrompt();
    assert.deepEqual(await readFile(source),original);
    assert.deepEqual(await readFile(copy),Buffer.from(original.toString("utf8").replace("最初の本文","最初の本文追記")));
    await pick("文書を開く",copy);
    await frame().getByText("最初の本文追記",{exact:true}).first().waitFor();
    const exported=join(temp,"export.html");
    await dl("HTML をダウンロード",exported);
    assert.match(await readFile(exported,"utf8"),/最初の本文追記/);
    await page.screenshot({path:join(evidence,"reopened.png")});
    const metadata = join(temp,"metadata.adoc");
    await writeFile(metadata,"= 属性の確認\n\n[discrete]\n== 対象の見出し\n");
    await pick("文書を開く",metadata);
    await frame().getByRole("heading",{name:"対象の見出し"}).click();
    const meta=page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文"});
    await meta.waitFor();
    const metaChanged=(await meta.inputValue()).replace("対象の見出し","変更中の見出し");
    await meta.fill(metaChanged);
    await page.locator(".document-name").filter({hasText:"*"}).waitFor();
    await cancelReload();
    const dirtyMetadata=page.locator(".document-name").filter({hasText:"metadata.adoc *"});
    await dirtyMetadata.click();
    const retainedHeading=frame().getByRole("heading",{name:"変更中の見出し"});
    await retainedHeading.waitFor();
    await dirtyMetadata.waitFor();
    await retainedHeading.click();
    assert.equal(await meta.inputValue(),metaChanged);
    await meta.press("Escape");
    await frame().getByRole("heading",{name:"変更中の見出し"}).waitFor();
    page.once("dialog",d=>d.accept());
    await action("ファイル","文書を閉じる");
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    const fixtures = join(temp,"同名の資料");
    for (const [sub, value] of [["東","EAST-ONLY"],["西","WEST-ONLY"]]) {
        const location = join(fixtures,sub);
        await mkdir(location,{recursive:true});
        await writeFile(join(location,"同名.adoc"),"= "+sub+"の資料\n\n[source]\n----\ninclude::part.txt[lines=2..2]\n----\n\n[source]\n----\ninclude::missing.txt[lines=1..1]\n----\n\nimage::absent.png[欠損]\n");
        await writeFile(join(location,"part.txt"),"excluded\n"+value+"\nexcluded\n");
    }
    await pick("フォルダを開く",fixtures);
    for (const [sub, value, other] of [["東","EAST-ONLY","WEST-ONLY"],["西","WEST-ONLY","EAST-ONLY"]]) {
        await page.getByRole("button",{name:sub,exact:true}).click();
        await page.getByRole("button",{name:sub+"/同名.adoc",exact:true}).click();
        await frame().getByText(value,{exact:true}).first().waitFor();
        const shown = await frame().locator("body").innerText();
        assert(!shown.includes(other) && !shown.includes("excluded"));
        assert(shown.includes("引用元が見つかりません") && shown.includes("画像ファイルが見つかりません"));
        await page.getByRole("button",{name:"上の階層へ",exact:true}).click();
    }
    console.log("PASS: same-named documents and quoted files stay in their selected directory; missing assets have local diagnostics");
    const cancelChoice=async(label)=>{
        await Promise.all([page.waitForEvent("filechooser"),action("ファイル",label)]);
        // Headless Chromium intercepts the native picker. Deliver the browser's standard cancel event.
        await page.locator('input[type=file]').last().dispatchEvent("cancel");
        await page.getByRole("status").filter({hasText:label.startsWith("文書") ? "文書の選択を取り消しました" : "フォルダの選択を取り消しました"}).waitFor();
        await frame().getByText("WEST-ONLY",{exact:true}).first().waitFor();
    };
    await cancelChoice("文書を開く");
    await cancelChoice("フォルダを開く");
    await action("表示","ソース表示");
    let raw = page.getByRole("textbox",{name:"AsciiDoc ソース"});
    await raw.fill((await raw.inputValue())+"\n閉じる前の変更");
    await cancelReload();
    assert((await raw.inputValue()).endsWith("閉じる前の変更"));
    // Playwright page.close can destroy its context directly. Request a browser tab close instead.
    const cdp=await page.context().newCDPSession(page);
    await cancelDeparture(cdp,"Page.close");
    await cdp.detach();
    assert((await raw.inputValue()).endsWith("閉じる前の変更"));
    const closeDirty=async(accept)=>{
        page.once("dialog", dialog=>accept?dialog.accept():dialog.dismiss());
        await action("ファイル","文書を閉じる");
    };
    await closeDirty(false);
    assert((await raw.inputValue()).endsWith("閉じる前の変更"));
    await closeDirty(true);
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    assert.equal(await page.locator("iframe,textarea").count(),0);
    await reloadWithoutPrompt();
    console.log("PASS: standard beforeunload guards unsaved direct/metadata/source edits and unconfirmed copies; confirmed copy/discard bypass it");
    console.log("PASS: cancel file/folder selection preserves the document, rejecting close preserves unsaved source, accepting closes it");
    await page.setViewportSize({width:440,height:532});
    const keyFocus=async(name)=>page.waitForFunction(value=>document.activeElement?.textContent.trim()===value,name);
    await page.getByRole("button",{name:"設定",exact:true}).click();
    await page.keyboard.press("ArrowDown");await keyFocus("引用元の設定");
    await page.keyboard.press("Tab");await keyFocus("文書の表示設定");
    const appearanceBounds=await page.getByRole("button",{name:"文書の表示設定",exact:true}).boundingBox();
    assert(appearanceBounds.x>=0 && appearanceBounds.x+appearanceBounds.width<=440);
    await page.keyboard.press("Enter");
    await page.getByRole("textbox",{name:"既定の CSS"}).waitFor();
    await page.getByRole("button",{name:"パネルを閉じる",exact:true}).click();
    await page.getByRole("textbox",{name:"既定の CSS"}).waitFor({state:"hidden"});
    await page.getByRole("button",{name:"設定",exact:true}).click();
    await page.keyboard.press("ArrowDown");
    await page.keyboard.press("Tab");await keyFocus("文書の表示設定");
    await page.keyboard.press("Tab");await keyFocus("プラグイン管理");
    await page.keyboard.press("Tab");await keyFocus("ヘルプ");
    assert.equal(await page.getByRole("button",{name:"引用元の設定",exact:true}).isVisible(),false);
    await page.keyboard.press("Space");
    await page.getByRole("button",{name:"AsciiBlazor について",exact:true}).waitFor();
    await page.keyboard.press("ArrowLeft");await keyFocus("設定");
    await page.keyboard.press("ArrowDown");await keyFocus("引用元の設定");
    await page.keyboard.press("Enter");
    await page.setViewportSize({width:1280,height:900});
    console.log("PASS: compact Settings keyboard focus reaches both commands, next Help heading, and original quote settings");
    await page.getByRole("status").filter({hasText:"設定を提供する引用プラグインがありません"}).waitFor();
    assert.equal(await page.locator('input[type=password]').count(),0);
    assert.equal(await page.evaluate(()=>localStorage.length + sessionStorage.length),0);
    console.log("PASS: browser host exposes no credential field or persisted browser secrets");
    await page.getByRole("button",{name:"パネルを閉じる",exact:true}).click();
    await action("設定","プラグイン管理");
    const manager = page.getByRole("region",{name:"プラグイン管理",exact:true});
    await manager.getByText("ブラウザー版は外部 DLL の保存・起動に対応していません。",{exact:false}).waitFor();
    assert.equal(await manager.getByRole("button").count(),0);
    await page.screenshot({path:join(evidence,"plugin-manager-browser.png")});
    await page.getByRole("button",{name:"パネルを閉じる",exact:true}).click();
    await verifyDocinfo({page,frame,action,pick,evidence,temp,browser});
    const blocked=await browser.newContext({acceptDownloads:false});
    page=await blocked.newPage();
    page.on("pageerror",e=>errors.push(e.message));
    page.on("request",req=>{if (/^https?:/.test(req.url())&&!req.url().startsWith(origin+"/"))external.push(req.url());});
    await page.goto(origin+"/app/");
    await pick("文書を開く",source);
    await frame().getByText("最初の本文",{exact:true}).waitFor();
    await action("表示","ソース表示");
    raw = page.getByRole("textbox",{name:"AsciiDoc ソース"});
    await raw.fill((await raw.inputValue())+"\nダウンロード失敗時の変更");
    for(let i=0;i<2;i++){
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        assert(await download.failure(),"download should be rejected by this browser context");
        await confirmCopy().waitFor();
        assert((await raw.inputValue()).endsWith("ダウンロード失敗時の変更"));
        assert((await page.locator(".document-name").innerText()).endsWith("*"));
    }
    await page.screenshot({path:join(evidence,"download-retry.png")});
    await action("ファイル","文書を開く");
    const openWarning=page.getByRole("region",{name:"未保存の変更"});
    await openWarning.waitFor();
    const [blockedOpen]=await Promise.all([page.waitForEvent("download"),page.getByRole("button",{name:"コピーをダウンロードして開く",exact:true}).click()]);
    assert(await blockedOpen.failure());
    await openWarning.waitFor();
    assert((await raw.inputValue()).endsWith("ダウンロード失敗時の変更"));
    await page.getByRole("button",{name:"開くのを取り消す",exact:true}).click();
    await raw.fill((await raw.inputValue())+"、追加修正");
    await confirmCopy().waitFor({state:"hidden"});
    await closeDirty(false);
    assert((await raw.inputValue()).endsWith("ダウンロード失敗時の変更、追加修正"));
    await cancelReload();
    assert((await raw.inputValue()).endsWith("ダウンロード失敗時の変更、追加修正"));
    await page.screenshot({path:join(evidence,"download-blocked.png")});
    await closeDirty(true);
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    await reloadWithoutPrompt();
    assert.deepEqual(await readFile(source),original);
    console.log("PASS: rejected downloads remain retryable, changed content invalidates old receipt, close/reload cancellation retains edits and original");
    await verifyQuoteLimit({page,frame,action,pick,evidence,temp});
    assert.deepEqual(errors,[]);
    assert.deepEqual(external,[]);
    console.log("PASS: direct edit, Undo/Redo, byte-exact copy with BOM/CRLF, unchanged original, reopen and independent HTML download");
} catch (err) {
    if (page && !page.isClosed()) { console.error((await page.locator("body").innerText()).slice(-1200)); await page.screenshot({path:join(evidence,"failure.png")}); }
    throw err;
} finally { await browser?.close(); server.close(); await rm(temp,{recursive:true,force:true}); }
