import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

export async function verifyListEntries({page,frame,action,pick,evidence,temp,catalog,section=null}){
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
        const document="\uFEFF= 観測記録\r\n\r\n"+related.replaceAll("\n","\r\n")+"\r\n";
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
        const shown=frame().getByText(id==="continued"?updated.slice(2):updated.split(/(?::{2,3}|;;) /)[1],{exact:true});
        await editor.press("Escape");
        await shown.last().waitFor();
        if(id==="delimiter"){
            await shown.last().click();await editor.waitFor();assert.equal(await editor.inputValue(),updated);
            await editor.press("Escape");await editor.waitFor({state:"hidden"});
        }
        await page.keyboard.press("Control+z");
        await frame().getByText(labels.at(-1),{exact:true}).last().waitFor();
        if(id==="delimiter"){
            await shown.last().click();await editor.waitFor();assert.equal(await editor.inputValue(),line);
            await editor.press("Escape");await editor.waitFor({state:"hidden"});
        }
        await page.keyboard.press("Control+y");
        await shown.last().waitFor();
        const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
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
        await row.fill("温度;; 摂氏");await row.press("Escape");
        await row.waitFor({state:"hidden"});await frame().getByText("摂氏",{exact:true}).last().waitFor();
        await page.keyboard.press("Control+z");
        await local.waitFor();assert.equal(await local.inputValue(),"* [ ] 済");
        await local.press("Control+z");
        assert.equal(await local.inputValue(),"* [x] 済");
        await local.press("Control+y");assert.equal(await local.inputValue(),"* [ ] 済");
        await local.press("Control+y");
        await frame().getByText("摂氏",{exact:true}).last().click();
        await row.waitFor();assert.equal(await row.inputValue(),"温度;; 摂氏");
        await row.press("Escape");
        const [dl]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const saved=join(temp,"list-entry-mixed-saved.adoc");await dl.saveAs(saved);
        assert.equal(await readFile(saved,"utf8"),"= 観測\n\n* [ ] 済\n** 子\n\n温度;; 摂氏\n");
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
    }
}
