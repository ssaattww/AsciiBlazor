import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

export async function verifyListEntries({page,frame,action,pick,evidence,temp,catalog,section=null}){
    const holdFrame=()=>page.evaluateHandle(()=>{
        const gate={release:null};
        window.addEventListener("message",function hold(event){
            if(event.data!=="ascii-visual-ready" || event.source!==document.querySelector("iframe")?.contentWindow)return;
            window.removeEventListener("message",hold,true);event.stopImmediatePropagation();
            gate.release=()=>window.dispatchEvent(new MessageEvent("message",{source:event.source,data:event.data,origin:event.origin}));
        },true);
        return gate;
    });

    const source=await readFile(join(catalog,"element-catalog.adoc"),"utf8");
    const lists=source.slice(source.indexOf("== リストと継続"),source.indexOf("== 表と図")).trimEnd();
    const cases=[
        ["definition","温度:: 摂氏で記録します。",["温度","摂氏で記録します。"],"室温:: 摂氏で記録します。末尾::"],
        ["nested","朝の気圧::: 起床時に測ります。",["朝の気圧","起床時に測ります。"],"朝の気圧::: 起床直後に測ります。"],
        ["outdent","朝の気圧::: 起床時に測ります。",["朝の気圧","起床時に測ります。"],"朝の気圧:: 起床直後に測ります。"],
        ["delimiter","温度:: 摂氏で記録します。",["温度","摂氏で記録します。"],"温度;; 摂氏で記録します。"],
        ["question","いつ測りますか？:: 毎朝です。",["いつ測りますか？","毎朝です。"],"いつ測りますか？:: 夜です。"],
        ["continued","+\n項目に属する二つ目の段落です。",["項目に属する二つ目の段落です。"],"+\n項目に属する段落を更新。"]
    ];
    for(const [id,line,labels,updated] of cases){
        if(section&&section!==id)continue;
        // Match the actual catalog, including the parent of the nested entry and the Q&A-owned continuation.
        const [definitions,qanda,tail]=lists.slice(lists.indexOf("温度::")).split(/\n\n/);
        const related=id==="delimiter"?definitions.split("\n")[0]:["nested","outdent","definition"].includes(id)?definitions:qanda+"\n\n"+tail;
        const document="\uFEFF= 観測記録\r\n\r\n"+related.replaceAll("\n","\r\n")+(id==="delimiter"?"\n":"\r\n");
        const original=join(temp,"list-entry-"+id+".adoc");
        await writeFile(original,document);
        await pick("文書を開く",original);
        const editor=page.locator("textarea.element-metadata-editor:focus");
        for(let i=0;i<labels.length;i++){
            const label=labels[i], rendered=frame().getByText(label,{exact:true}).last();
            await rendered.scrollIntoViewIfNeeded();
            const bounds=await rendered.boundingBox();
            await rendered.click({position:{x:Math.min(2,bounds.width/2),y:bounds.height/2}});
            await editor.waitFor();
            assert.equal(await editor.inputValue(),line);
            const at=await editor.evaluate(e=>e.selectionStart);
            const expected=line.indexOf(label);
            assert(Math.abs(at-expected)<=1,id+" clicked caret "+at+" expected "+expected);
            if(i===labels.length-1)await page.screenshot({path:join(evidence,"list-entry-"+id+".png")});
            if(i<labels.length-1){await editor.press("Escape");await editor.waitFor({state:"hidden"});}
        }
        await editor.fill(updated);
        const revision=()=>page.locator("iframe").getAttribute("srcdoc");
        const nextRevision=previous=>page.waitForFunction(old=>document.querySelector("iframe")?.getAttribute("srcdoc")!==old,previous);
        const beforeEdit=id==="delimiter"?await revision():null;
        const shown=frame().getByText(id==="continued"?updated.slice(2):updated.split(/(?::{2,3}|;;) /)[1],{exact:true});
        await editor.press("Escape");
        await shown.last().waitFor();
        if(id==="delimiter"){
            await nextRevision(beforeEdit);
            await frame().locator('[data-entry-part="2"]').waitFor();
            await shown.last().click();await editor.waitFor();assert.equal(await editor.inputValue(),updated);
            await editor.press("Escape");await editor.waitFor({state:"hidden"});
        }
        const beforeUndo=id==="delimiter"?await revision():null;
        await page.keyboard.press("Control+z");
        await frame().getByText(labels.at(-1),{exact:true}).last().waitFor();
        if(id==="delimiter"){
            await nextRevision(beforeUndo);
            await frame().locator('[data-entry-part="2"]').waitFor();
            await shown.last().click();await editor.waitFor();assert.equal(await editor.inputValue(),line);
            await editor.press("Escape");await editor.waitFor({state:"hidden"});
        }
        const downloadName="編集した文書のコピーをダウンロード";
        // Hold the new frame's handshake, not its contents. :: and ;; look identical.
        const gate=id==="delimiter"?await holdFrame():null;
        await page.keyboard.press("Control+y");
        const save=async()=>{
            if(!gate){await shown.last().waitFor();return action("ファイル",downloadName);}
            await page.waitForFunction(g=>g.release!==null,gate);
            const file=page.getByRole("button",{name:"ファイル",exact:true});
            await file.click();
            await gate.evaluate(g=>g.release());await gate.dispose();
            // Keyboard navigation must stay in the open menu even as the new frame connects.
            await frame().locator('[data-entry-part="2"]').waitFor();
            assert.equal(await file.getAttribute("aria-expanded"),"true");
            await page.keyboard.press("Tab");
            assert.equal(await page.locator(":focus").textContent(),"文書を開く");
            await page.getByRole("button",{name:downloadName,exact:true}).click();
        };
        const [dl]=await Promise.all([page.waitForEvent("download"),save()]);
        const path=join(temp,id+"-saved.adoc");await dl.saveAs(path);
        const crlf=s=>s.replaceAll("\n","\r\n");
        assert.equal(await readFile(path,"utf8"),document.replace(crlf(line),crlf(updated)));
        const receipt=page.getByRole("button",{name:"コピーを取得できたことを確認",exact:false});
        await receipt.click();
        await action("ファイル","文書を閉じる");
        await pick("文書を開く",path);
        await shown.last().click();
        await editor.waitFor();assert.equal(await editor.inputValue(),updated);
        await editor.press("Escape");await editor.waitFor({state:"hidden"});
        await action("ファイル","文書を閉じる");
        console.log("PASS list entry:",id,"click/caret, Esc, Undo/Redo, byte-exact save/reopen");
    }
    if(!section){
        const append=join(temp,"list-entry-add.adoc"),start="温度:: 摂氏で記録します。",neighbor="気圧:: 観測";
        await writeFile(append,"= 観測\n\n"+start+"\n"+neighbor+"\n");await pick("文書を開く",append);
        await frame().getByText("温度",{exact:true}).last().click();
        const add=page.locator("textarea.element-metadata-editor:focus");
        await add.press("End");await add.press("Enter");await page.keyboard.insertText("湿度:: 記録します。");await add.press("Escape");
        await frame().getByText("湿度",{exact:true}).last().waitFor();
        const [copy]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const appended=join(temp,"list-entry-add-saved.adoc");await copy.saveAs(appended);
        assert.equal(await readFile(appended,"utf8"),"= 観測\n\n"+start+"\n湿度:: 記録します。\n"+neighbor+"\n");
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        const mixed=join(temp,"list-entry-mixed.adoc");
        await writeFile(mixed,"= 観測\n\n* [x] 済\n** 子\n\n温度:: 摂氏\n");
        await pick("文書を開く",mixed);
        await frame().getByText(/✓ 済/).last().click();
        const local=frame().locator("textarea:focus");
        await local.fill("* [ ] 済");await local.press("Escape");
        await frame().getByText(/❏ 済/).last().waitFor();
        await frame().getByText("温度",{exact:true}).last().click();
        const row=page.locator("textarea.element-metadata-editor:focus");
        await row.fill("温度;; 摂氏");
        await Promise.all([
            page.waitForEvent("framenavigated",f=>f.parentFrame()===page.mainFrame() && f.url()==="about:srcdoc"),
            row.press("Escape")
        ]);
        await row.waitFor({state:"hidden"});await frame().locator('[data-entry-part="2"]').waitFor();
        const gate=await holdFrame();
        await page.keyboard.press("Control+z");
        await page.waitForFunction(g=>g.release!==null,gate);
        const block=frame().getByText(/✓ 済/).last(),box=await block.boundingBox();
        // Actual pointer and keyboard input while the sandboxed document waits for its snapshot.
        await page.mouse.click(box.x+box.width/2,box.y+box.height/2);
        await page.keyboard.press("End");await page.keyboard.insertText("ALPHA");
        assert.equal(await frame().locator("textarea").count(),0);
        await gate.evaluate(g=>g.release());await gate.dispose();
        await local.waitFor();assert.equal(await local.inputValue(),"* [ ] 済");
        await local.press("Control+z");
        assert.equal(await local.inputValue(),"* [x] 済");
        await local.press("Control+y");assert.equal(await local.inputValue(),"* [ ] 済");
        await local.press("Control+y");
        await frame().getByText("摂氏",{exact:true}).last().click();
        await row.waitFor();assert.equal(await row.inputValue(),"温度;; 摂氏");
        await row.press("Escape");await row.waitFor({state:"hidden"});
        await frame().getByText(/❏ 済/).last().click();await local.press("End");
        await page.keyboard.insertText("X");await local.press("Escape");
        const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const saved=join(temp,"list-entry-mixed-saved.adoc");await dl.saveAs(saved);
        assert.equal(await readFile(saved,"utf8"),"= 観測\n\n* [ ] 済X\n** 子\n\n温度;; 摂氏\n");
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        await pick("文書を開く",saved);
        await frame().getByText(/❏ 済X/).last().waitFor();
        await action("ファイル","文書を閉じる");
    }
}


// These labels deliberately have no plain-text editing slot, but still belong to 気圧.
export async function verifyListOwnership({page,frame,action,pick,evidence,temp,section=null}){
    for(const [id,child,label,rejected] of [
        ["decorated","朝の気圧::: *起床時*","朝の気圧","気圧::: 一日の平均値"],
        ["multiline","補足:::\n次の行","補足","気圧だけ"]
    ]){
        if(section&&section!==id)continue;
        const original="= 観測\n\n温度:: 摂氏\n気圧:: 一日の平均値\n"+child+"\n\n後ろの段落。\n";
        const path=join(temp,"ownership-"+id+".adoc");
        await writeFile(path,original);
        await pick("文書を開く",path);
        const childLabel=frame().getByText(label,{exact:true}).last();
        const owner=()=>childLabel.evaluate(e=>e.closest("dl").parentElement.closest("dd")?.previousElementSibling?.textContent.trim());
        assert.equal(await owner(),"気圧");
        await frame().getByText("気圧",{exact:true}).last().click();
        const editor=page.locator("textarea.element-metadata-editor:focus");
        await editor.waitFor();await editor.fill(rejected);
        await editor.press("Escape");
        await page.getByText("この編集で別のリスト項目の所属が変わります。元の項目と区切りを確認してください。",{exact:true}).waitFor();
        await editor.waitFor();assert.equal(await editor.inputValue(),rejected);
        assert.equal(await owner(),"気圧");
        await page.screenshot({path:join(evidence,"ownership-refused-"+id+".png")});
        await editor.fill("気圧:: 一日の平均値を記録。");
        await editor.press("Escape");
        await frame().getByText("一日の平均値を記録。",{exact:true}).last().waitFor();
        assert.equal(await owner(),"気圧");
        await page.screenshot({path:join(evidence,"ownership-retained-"+id+".png")});
        const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const copy=join(temp,"ownership-"+id+"-saved.adoc");await dl.saveAs(copy);
        assert.equal(await readFile(copy,"utf8"),original.replace("気圧:: 一日の平均値","気圧:: 一日の平均値を記録。"));
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        console.log("PASS list ownership:",id,"protect hidden child, retry, byte-exact save");
    }
    if(!section||section==="shared"){
        const original="= 観測\n\n[qanda]\nいつ？::\n何時？:: 毎朝です。\nどこ？:: 同じ場所です。\n";
        const path=join(temp,"list-entry-shared.adoc");await writeFile(path,original);
        await pick("文書を開く",path);
        for(const text of ["いつ？","何時？","毎朝です。"])
            await frame().getByText(text,{exact:true}).last().waitFor();
        await frame().getByText("同じ場所です。",{exact:true}).last().click();
        const editor=page.locator("textarea.element-metadata-editor:focus");
        await editor.waitFor();assert.equal(await editor.inputValue(),"どこ？:: 同じ場所です。");
        await editor.fill("どこ？:: 別の場所です。");await editor.press("Escape");
        await frame().getByText("別の場所です。",{exact:true}).last().waitFor();
        for(const text of ["いつ？","何時？","毎朝です。"])
            await frame().getByText(text,{exact:true}).last().waitFor();
        const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const copy=join(temp,"list-entry-shared-saved.adoc");await dl.saveAs(copy);
        assert.equal(await readFile(copy,"utf8"),original.replace("同じ場所です。","別の場所です。"));
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        console.log("PASS: shared Q&A remains intact when an adjacent item is edited");
    }
    if(section&&section!=="ime")return;
    const path=join(temp,"list-entry-ime.adoc");
    await writeFile(path,"= 観測\n\n温度:: 摂氏\n");
    await pick("文書を開く",path);
    await frame().getByText("温度",{exact:true}).last().click();
    const editor=page.locator("textarea.element-metadata-editor:focus");
    await editor.waitFor();
    await editor.fill("温度:: 摂氏で記録します");
    const field=await editor.elementHandle();
    await field.evaluate(e=>{
        e.dispatchEvent(new CompositionEvent("compositionstart",{bubbles:true}));
        e.dispatchEvent(new KeyboardEvent("keydown",{key:"Escape",bubbles:true,isComposing:true}));
        e.dispatchEvent(new KeyboardEvent("keydown",{key:"Escape",bubbles:true}));
    });
    assert.equal(await field.evaluate(e=>e===document.activeElement&&e.isConnected),true);
    assert.equal(await editor.inputValue(),"温度:: 摂氏で記録します");
    await field.evaluate(e=>{
        e.dispatchEvent(new CompositionEvent("compositionend",{bubbles:true}));
        e.dispatchEvent(new KeyboardEvent("keydown",{key:"Escape",keyCode:229,bubbles:true}));
    });
    assert.equal(await field.evaluate(e=>e===document.activeElement&&e.isConnected),true);
    await page.screenshot({path:join(evidence,"list-entry-ime-compose.png")});
    await editor.press("Escape");
    await editor.waitFor({state:"hidden"});
    await frame().getByText("摂氏で記録します",{exact:true}).last().waitFor();
    const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(temp,"list-entry-ime-saved.adoc");await dl.saveAs(copy);
    assert.equal(await readFile(copy,"utf8"),"= 観測\n\n温度:: 摂氏で記録します\n");
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await action("ファイル","文書を閉じる");
    console.log("PASS list entry IME: composing Escape/229 retained field, ordinary Escape committed and exact save");
}
