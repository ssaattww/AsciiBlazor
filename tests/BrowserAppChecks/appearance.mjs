import {onlyTableSource} from "./click-owners.mjs";
import assert from "node:assert/strict";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

export async function assertCatalogAppearance(doc, color = "rgb(36, 84, 102)") {
    await doc.locator("header").getByText("観測班 ｜ フィールドノート", {exact:true}).waitFor();
    await doc.locator("footer").getByText("観測班 ｜ 記録の終わり", {exact:true}).waitFor();
    assert.equal(await doc.locator("h1").evaluate(el => getComputedStyle(el).color), color);
}

// Measure the text line boxes, not the caption element's specified width.
export async function verifyTableCaptions({page,frame,evidence}) {
    const original = page.viewportSize();
    const captions = frame().locator("caption").filter({hasText:/^Table [12]\. (観測結果|結合セル)$/});
    const measure = () => captions.evaluateAll(items => items.map(caption => {
        const text = document.createRange();
        text.selectNodeContents(caption);
        return {
            lines: new Set(Array.from(text.getClientRects(), rect => Math.round(rect.top))).size,
            width: caption.getBoundingClientRect().width,
            grid: caption.parentElement.tBodies[0].getBoundingClientRect().width,
            right: caption.getBoundingClientRect().right,
            viewport: document.documentElement.clientWidth,
        };
    }));
    await captions.first().waitFor();
    try {
        const wide = await measure();
        assert.deepEqual(wide.map(v=>v.lines),[1,1]);
        await captions.first().scrollIntoViewIfNeeded();
        await page.screenshot({path:join(evidence,"table-captions-wide.png")});
        assert(wide.some(v=>v.width>v.grid+4),"A narrow grid must not expand to its caption width");
        // Short catalog titles only need to wrap in a very small window.
        await page.setViewportSize({width:104,height:original.height});
        const narrow = await measure();
        assert(narrow.every(v=>v.lines>1 && v.right<=v.viewport+1),JSON.stringify(narrow));
        await page.screenshot({path:join(evidence,"table-captions-narrow.png")});
        await page.setViewportSize({width:original.width-200,height:original.height});
        const resized = await measure();
        assert.deepEqual(resized.map(v=>[v.lines,v.grid]),wide.map(v=>[v.lines,v.grid]));
    } finally { await page.setViewportSize(original); }
}

export async function verifyNestedTableCaptions({page,frame,action,pick,evidence,temp,browser}) {
    const {writeFile}=await import("node:fs/promises");
    const source='[cols="a,s"]\n|===\n|\n.表の説明\n!===\n!時刻 !気温\n\n!朝 !八度\n!===\n|確認\n|===';
    const file=join(temp,"nested-table-caption.adoc");
    await writeFile(file,"= 入れ子表\n\n"+source+"\n");
    await pick("文書を開く",file);
    async function verify(caption){
        assert.equal(await caption.innerText(),"Table 1. 表の説明");
        const layout=await caption.evaluate(el=>{
            const table=el.parentElement,cell=table.closest("td"),neighbor=cell.nextElementSibling;
            return {
                captionWidth:el.getBoundingClientRect().width,
                tableRight:table.getBoundingClientRect().right,
                captionRight:el.getBoundingClientRect().right,
                cellRight:cell.getBoundingClientRect().right,
                neighborLeft:neighbor.getBoundingClientRect().left
            };
        });
        assert(layout.captionWidth>24 && layout.tableRight<=layout.cellRight+1 &&
            layout.captionRight<=layout.neighborLeft+1,JSON.stringify(layout));
        return layout.captionWidth;
    }
    const caption=frame().locator("table table caption");
    await caption.waitFor();
    const width=await verify(caption);
    await caption.scrollIntoViewIfNeeded();
    await page.screenshot({path:join(evidence,"table-caption-nested.png")});
    // Complex tables continue to use the original source editor.
    for(const label of ["確認","八度"]){
        await frame().getByText(label,{exact:true}).click();
        const raw=await onlyTableSource(page,frame,source);
        await raw.press("Escape");await raw.waitFor({state:"hidden"});
    }
    await caption.waitFor();
    assert.equal(await verify(caption),width);

    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const html=join(evidence,"table-caption-nested.html");
    await download.saveAs(html);
    const offline=await browser.newContext({offline:true});
    try {
        const tab=await offline.newPage();
        await tab.goto(pathToFileURL(html).href);
        await verify(tab.locator("table table caption"));
        await tab.screenshot({path:join(evidence,"table-caption-nested-export.png")});
    } finally { await offline.close(); }
    assert(!(await page.locator(".document-name").innerText()).endsWith("*"));
    const dialogs=[];
    const observe=dialog=>{dialogs.push(dialog.type());return dialog.dismiss();};
    page.on("dialog",observe);
    try {
        await action("ファイル","文書を閉じる");
        await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    } finally { page.off("dialog",observe); }
    assert.deepEqual(dialogs,[]);
    console.log("PASS: nested table caption, surrounding cell sizing, localized source editing and HTML export");
}

export async function verifyAdmonitions({page,frame,action,evidence,browser}) {
    const kinds=["note","tip","important","warning","caution"];
    const mask=async(label)=>label.evaluate(el=>getComputedStyle(el,"::before").maskImage);
    const observed=new Set();
    for(const kind of kinds) {
        const label=frame().locator("td.admonition-"+kind).first();
        assert.equal((await label.innerText()).trim().toLowerCase(),kind);
        const image=await mask(label);
        assert.match(image,/data:image\/svg\+xml;base64,/); observed.add(image);
        const phrase=label.locator("xpath=following-sibling::td[1]");
        const text=(await phrase.innerText()).trim();
        await phrase.getByText(text,{exact:true}).first().click();
        const editor=page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文",exact:true});
        const authored=kind.toUpperCase()+": "+text;
        await editor.waitFor();assert.equal(await editor.inputValue(),authored);
        await editor.fill(authored+"追記");assert.equal(await editor.inputValue(),authored+"追記");await editor.press("Escape");
        console.log("admonition edit",kind,await phrase.innerText());
        await phrase.getByText(text+"追記",{exact:true}).first().waitFor();
    }
    assert.equal(observed.size,5);
    await frame().locator("td.admonition-tip").first().scrollIntoViewIfNeeded();
    await page.screenshot({path:join(evidence,"admonition-icons.png")});
    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const file=join(evidence,"catalog-appearance.html");
    await download.saveAs(file);
    const offline=await browser.newContext({offline:true});
    try {
        const tab=await offline.newPage();
        await tab.goto(pathToFileURL(file).href);
        await assertCatalogAppearance(tab);
        const exported = tab.locator("caption").filter({hasText:/^Table [12]\. (観測結果|結合セル)$/});
        assert.deepEqual(await exported.allTextContents(),["Table 1. 観測結果","Table 2. 結合セル"]);
        assert(await exported.evaluateAll(items=>items.every(caption=>{
            const text=document.createRange();text.selectNodeContents(caption);
            return new Set(Array.from(text.getClientRects(),rect=>Math.round(rect.top))).size===1;
        })));
        for(const kind of kinds){
            const label=tab.locator("td.admonition-"+kind).first();
            assert(observed.has(await mask(label)));
            assert((await label.locator("xpath=following-sibling::td[1]").innerText()).trim().endsWith("追記"));
        }
    } finally { await offline.close(); }
    page.once("dialog",d=>d.accept());
    await action("ファイル","文書を閉じる");
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    console.log("PASS: five catalog admonitions keep labels and direct edits; offline HTML uses five distinct embedded icons");
}

export async function verifyDocinfo({page,frame,action,pick,evidence,temp,browser}) {
    const {mkdir,writeFile,readFile}=await import("node:fs/promises");
    const dir=join(temp,"docinfo-fixtures");await mkdir(join(dir,"details"),{recursive:true});
    const files={
        "A.adoc":"= 文書 A\n:docinfo: shared,private-footer\n\nA の本文\n",
        "B.adoc":"= 文書 B\n:docinfo:\n\nB の本文\n",
        "C.adoc":"= 文書 C\n\nC の本文\n",
        "D.adoc":"= 文書 D\n:docinfo: shared\n:docinfodir: ../outside\n\nD の本文\n",
        "E.adoc":"= 文書 E\n:docinfo: shared-header\n:docinfodir: details\n\nE の本文\n",
        ...Object.fromEntries([["F","."],["G","./details"],["H","details/"],["I","/details"],["J","details/../details"],["K","C:/details"],["L","\\details"]].map(([name,dir])=>[name+".adoc","= 文書 "+name+"\n:docinfo: shared-header\n:docinfodir: "+dir+"\n\n本文\n"])),
        "details/docinfo-header.html":"<header>SUBFOLDER-HEADER</header>",
        "details/docinfo-footer.html":"<footer>UNSELECTED-SUBFOLDER-FOOTER</footer>",
        "docinfo.html":'<meta name="keywords" content="SHARED-HEAD"><style>h1{color:#112233} @import url(https://example.invalid/theme); p{background-image:url(https://example.invalid/pic)}</style><script type="application/json">"unused"</script>',
        "docinfo-header.html":'<header>SHARED-HEADER</header><iframe src="https://example.invalid/"></iframe>',
        "docinfo-footer.html":'<footer>SHARED-FOOTER</footer>',
        "A-docinfo-footer.html":'<footer>PRIVATE-A-FOOTER</footer>',
        "A-docinfo.html":'<meta name="keywords" content="UNSELECTED">',
        "B-docinfo.html":'<meta name="keywords" content="PRIVATE-B-HEAD">',
    };
    for(const [file,text] of Object.entries(files)) await writeFile(join(dir,file),text);
    const show=async name=>{await page.getByRole("button",{name:name+".adoc",exact:true}).click();await frame().getByRole("heading",{name:"文書 "+name,exact:true}).waitFor();};
    const keywords=()=>frame().locator('head meta[name=keywords]').getAttribute("content");
    const hostColor=()=>page.getByRole("button",{name:"設定",exact:true}).evaluate(e=>getComputedStyle(e).color);
    const colorBefore=await hostColor();
    await pick("フォルダを開く",dir);await show("A");
    assert.equal(await keywords(),"SHARED-HEAD");
    assert.deepEqual(await frame().locator("header,footer").allTextContents(),["SHARED-HEADER","SHARED-FOOTER","PRIVATE-A-FOOTER"]);
    assert.equal(await frame().locator("h1").evaluate(e=>getComputedStyle(e).color),"rgb(17, 34, 51)");
    assert.equal(await frame().locator('iframe,script[type="application/json"]').count(),0);
    await page.screenshot({path:join(evidence,"docinfo-before.png")});
    const paragraph=frame().getByText("A の本文",{exact:true}).first();
    await paragraph.click();
    const edit=frame().locator("textarea:focus").first();
    await edit.press("End");await edit.press("X");await edit.press("Escape");
    const changed=frame().getByText("A の本文X",{exact:true}).first();
    await changed.waitFor();
    await changed.click();await edit.press("Control+z");assert.equal(await edit.inputValue(),"A の本文");
    await edit.press("Control+y");assert.equal(await edit.inputValue(),"A の本文X");await edit.press("Escape");
    await changed.waitFor();
    await action("設定","文書の表示設定");
    const css="h1 {color: #993344} p{font-style:italic}";
    await page.getByRole("textbox",{name:"既定の CSS"}).fill(css);
    await page.getByRole("textbox",{name:"head の HTML"}).fill('<meta name="description" content="APP-HEAD">');
    await page.getByRole("textbox",{name:"本文の前の HTML"}).fill("<header>APP-HEADER</header>");
    await page.getByRole("textbox",{name:"本文の後の HTML"}).fill("<footer>APP-FOOTER</footer>");
    await page.screenshot({path:join(evidence,"docinfo-settings.png")});
    await page.getByRole("button",{name:"表示設定を保存",exact:true}).click();
    await frame().getByText("APP-HEADER",{exact:true}).waitFor();
    assert.deepEqual(await frame().locator("header,footer").allTextContents(),["APP-HEADER","SHARED-HEADER","APP-FOOTER","SHARED-FOOTER","PRIVATE-A-FOOTER"]);
    assert.equal(await hostColor(),colorBefore);
    assert.equal(await frame().locator("h1").evaluate(e=>getComputedStyle(e).color),"rgb(17, 34, 51)");
    await changed.waitFor();
    assert.equal(await changed.evaluate(e=>getComputedStyle(e).fontStyle),"italic");
    await changed.click();await edit.press("Control+z");assert.equal(await edit.inputValue(),"A の本文");
    await edit.press("Control+y");assert.equal(await edit.inputValue(),"A の本文X");await edit.press("Escape");
    await changed.waitFor();
    const [copy]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copyPath=join(temp,"appearance-copy.adoc");await copy.saveAs(copyPath);
    assert.equal(await readFile(copyPath,"utf8"),files["A.adoc"].replace("A の本文","A の本文X"));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).waitFor({state:"hidden"});
    await page.screenshot({path:join(evidence,"docinfo-after.png")});
    await action("表示","文書のプレビュー");
    await frame().getByText("PRIVATE-A-FOOTER",{exact:true}).waitFor();
    const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const html=join(evidence,"docinfo-export.html");await dl.saveAs(html);
    const output=await readFile(html,"utf8");
    assert(!/example\.invalid|UNSELECTED|<script\b/i.test(output));
    const offline=await browser.newContext({offline:true});
    try{
        const tab=await offline.newPage();await tab.goto(pathToFileURL(html).href);
        assert.deepEqual(await tab.locator("header,footer").allTextContents(),["APP-HEADER","SHARED-HEADER","APP-FOOTER","SHARED-FOOTER","PRIVATE-A-FOOTER"]);
        assert.equal(await tab.locator("h1").evaluate(e=>getComputedStyle(e).color),"rgb(17, 34, 51)");
    }finally{await offline.close();}
    await show("B");assert.equal(await keywords(),"PRIVATE-B-HEAD");
    const bodyB=frame().getByText("B の本文",{exact:true}).first();await bodyB.click();
    await edit.press("End");await edit.press("Y");
    await edit.press("Control+z");assert.equal(await edit.inputValue(),"B の本文");
    await edit.press("Control+y");assert.equal(await edit.inputValue(),"B の本文Y");
    await edit.press("Control+z");assert.equal(await edit.inputValue(),"B の本文");await edit.press("Escape");
    await bodyB.waitFor();
    assert.deepEqual(await frame().locator("header,footer").allTextContents(),["APP-HEADER","APP-FOOTER"]);
    assert.equal(await frame().locator("h1").evaluate(e=>getComputedStyle(e).color),"rgb(153, 51, 68)");
    for(const name of ["C","D"]){await show(name);assert.equal(await frame().locator('meta[name=keywords]').count(),0);}
    for(const [name, header] of [["E","SUBFOLDER-HEADER"],["F","SHARED-HEADER"],["G","SUBFOLDER-HEADER"],["H","SUBFOLDER-HEADER"],["I",null],["J",null],["K",null],["L",null]]) {
        await show(name);
        assert.deepEqual(await frame().locator("header,footer").allTextContents(),["APP-HEADER",...header?[header]:[],"APP-FOOTER"],name);
        assert.equal(await frame().locator("meta[name=keywords]").count(),0);
    }
    await pick("文書を開く",join(dir,"A.adoc"));
    await frame().getByRole("heading",{name:"文書 A",exact:true}).waitFor();
    assert.equal(await frame().locator('meta[name=keywords]').count(),0);
    await pick("文書を開く",copyPath);await frame().getByText("A の本文X",{exact:true}).first().waitFor();
    const stored=await page.evaluate(()=>Object.entries(localStorage));
    assert.equal(stored.length,1);assert(!/PRIVATE-|SHARED-|文書 [AB]|A の本文/.test(stored[0][1]));
    await page.reload();
    await action("設定","文書の表示設定");
    assert.equal(await page.getByRole("textbox",{name:"既定の CSS"}).inputValue(),css);
    await page.getByRole("textbox",{name:"既定の CSS"}).fill("h1 {color: #228844}");
    await page.getByRole("button",{name:"表示設定を保存",exact:true}).click();
    await page.getByRole("status").filter({hasText:"文書の表示設定を保存"}).waitFor();
    await pick("フォルダを開く",dir);await show("B");
    assert.equal(await frame().locator("h1").evaluate(e=>getComputedStyle(e).color),"rgb(34, 136, 68)");
    assert.equal(await keywords(),"PRIVATE-B-HEAD");
    assert.equal(await readFile(join(dir,"A.adoc"),"utf8"),files["A.adoc"]);
    // Use a separate on-disk profile: a page reload alone cannot prove persistence
    // across shutdown of the browser process.
    const {chromium}=await import("playwright-core");
    const profile=join(temp,"appearance-profile");
    for(const first of [true,false]) {
        const context=await chromium.launchPersistentContext(profile,{executablePath:process.env.CHROMIUM,args:["--no-sandbox","--disable-dev-shm-usage"]});
        try {
            const tab=context.pages()[0]??await context.newPage();
            await tab.goto(page.url());
            await tab.getByRole("button",{name:"設定",exact:true}).click();
            await tab.getByRole("button",{name:"文書の表示設定",exact:true}).click();
            const field=tab.getByRole("textbox",{name:"本文の前の HTML"});
            if(first) {
                await field.fill("<header>PROFILE-HEADER</header>");
                await tab.getByRole("button",{name:"表示設定を保存",exact:true}).click();
                await tab.getByRole("status").filter({hasText:"文書の表示設定を保存"}).waitFor();
            } else {
                assert.equal(await field.inputValue(),"<header>PROFILE-HEADER</header>");
                assert.equal(await tab.getByRole("textbox",{name:"既定の CSS"}).inputValue(),"");
            }
        }finally{ await context.close(); }
    }
    console.log("PASS: scoped docinfo in three slots, private/shared priority, folder-only grants, safe offline HTML; explicit settings survive restart and re-edit");
}
