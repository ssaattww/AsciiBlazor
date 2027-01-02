import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

// Exercise the same catalog text that opens in the desktop application.
export async function verifyBlockSource({page,frame,action,pick,evidence,temp,catalog,section=null}){
    const source=await readFile(join(catalog,"element-catalog.adoc"),"utf8");
    const blocks=[
        ["quote","[quote,観測班,当番日誌]","観測は同じ条件で繰り返す。"],
        ["verse","[verse,観測班]","窓辺にひとつ"],
        ["note","[NOTE]\n====","二段落目です。"],
        ["example",".例\n====","観測前後の差を記録する一例です。"],
        ["sidebar",".補足\n****","小窓から見える範囲を測ります。"],
        ["open",".まとまり\n--","二つ目の段落です。"],
        ["literal","....\n字下げと","空白を保つ"],
        ["listing","----\n計器 A","計器 B"],
        ["code","[source,csharp]\n----\nvar temperature","var temperature"],
        ["stem","[stem]\n++++","r^2"],
        ["pass","++++\n<strong>","通過する文字列"]
    ];
    const start=source.indexOf("[NOTE]\n===="), stop=source.indexOf("\n'''",start);
    const slice=source.slice(start,stop).trimEnd();
    const prologue="\ufeff= 手元のカタログ\r\n\r\n";
    const edge="_____\n一段落目。\n\n二段落目。\n_____";
    const extra=[
        ["edge",edge,"二段落目。"],
        ["verse-repeat","[verse]\n____\nあ\nあ\n____","あ"],
        ["listing-repeat","----\nあ\nあ\n----","あ"],
        ["quote-repeat","____\n同じ。\n同じ。\n____","同じ。"],
        ["quote-inline","____\n*同じ* と *同じ*\n____","同じ"],
        ["quote-link","____\nlink:https://example.com[example]\n____","example"],
        ["quote-link-ja","____\nlink:https://example.com[参照先]\n____","参照先"],
        ["quote-link-after","____\nlink:https://example.com[後]\n____","後"],
        ["quote-link-authored","____\nlink:https://example.com[例] ［参照先の読み込みは後続対応］\n____","読み込み"],
        ["quote-open","[quote]\n--\n一段落目。\n\n二段落目。\n--","二段落目。"],
        ["quote-comment","____\n最初の行\n// コメント\n最後の行\n____","最後の行"],
        ["quote-dash","____\n前 -- 終点\n____","終点"],
        ["quote-copyright","____\n先 (C) 終点\n____","終点"],
        ["quote-attribute","____\n前 {foo} 終点\n____","終点"],
        ["quote-footnote","____\n前 ... -> footnote:[脚注] 終点\n____","終点"],
        ["block-title",".タイトル\n====\n本文\n====","タイトル"],
        ["pass-text","++++\nplain text only\n++++","text"],
        ["pass-roots","++++\n<strong>左</strong><em>右</em>\n++++","右"],
    ];
    for(const [id,lead,label] of [...blocks,...extra]){
        if(section&&section!==id)continue;
        const i=slice.indexOf(lead), authored=slice.slice(i).split("\n");
        let raw=lead;
        if(!extra.some(f=>f[0]===id)){
            assert(i>=0,id+" missing catalog entry");
            const open=authored.findIndex(line=>/^(?:--|[-_.*=+]{4,})$/.test(line));
            const close=authored.indexOf(authored[open],open+1);
            assert(open>=0&&close>open);raw=authored.slice(0,close+1).join("\n");
        }
        // Each case has an independently checkable preceding and following paragraph.
        const header=id==="quote-attribute"?prologue.replace("\r\n\r\n","\r\n:foo: 展開済み\r\n\r\n"):prologue;
        const original=header+"直前。\n\n"+raw.replaceAll("\n","\r\n")+"\r\n\n直後。\r\n";
        const input=join(temp,"block-"+id+".adoc");await writeFile(input,original);
        await pick("文書を開く",input);
        const body=()=>id.startsWith("quote-link")?
            frame().locator("[data-block-source] p").filter({hasText:label}).filter({visible:true}).last():
            frame().getByText(label,{exact:false}).filter({visible:true}).last();
        await body().waitFor();
        // Click the actual Japanese text, not an empty area of a paragraph's bounding box.
        const rect=await body().evaluate((node,label)=>{
            const w=document.createTreeWalker(node,NodeFilter.SHOW_TEXT);
            let result=null;
            for(let t=w.nextNode();t;t=w.nextNode()){
                if(t.parentElement?.closest("[data-link-notice]"))continue;
                const from=t.data.lastIndexOf(label);
                if(from<0)continue;
                const r=document.createRange();r.setStart(t,from);r.setEnd(t,from+1);
                const b=r.getBoundingClientRect(),outer=node.getBoundingClientRect();
                result={x:b.x-outer.x+Math.min(1,b.width/5),y:b.y-outer.y+b.height/2};
            }
            return result;
        },label);
        assert(rect,id+" rendered label");
        if(id==='quote'||id==='edge'||extra.some(f=>f[0]===id))await page.screenshot({path:join(evidence,'block-'+id+'-preview.png')});
        await body().click({position:rect});
        const editor=page.locator("textarea.element-metadata-editor:focus");
        await editor.waitFor();assert.equal(await editor.inputValue(),raw,id+" whole source");
        const caret=await editor.evaluate(e=>e.selectionStart);
        const expected=raw.lastIndexOf(label);
        assert(Math.abs(caret-expected)<=1,id+" caret "+caret+" expected "+expected);
        if(id!=="quote"&&id!=="edge"&&id!=="quote-comment"){
            if(extra.some(f=>f[0]===id))await page.screenshot({path:join(evidence,"block-"+id+"-edit.png")});
            await editor.press("Escape");await page.locator("textarea.element-metadata-editor").waitFor({state:"hidden"});
            if(id==="quote-link-ja"){
                // The adjacent generated notice still opens the owning block,
                // but must not pretend to be the real link-label character.
                await frame().locator("[data-block-source] [data-link-notice]").click();
                await editor.waitFor();assert.equal(await editor.inputValue(),raw);
                assert.notEqual(await editor.evaluate(e=>e.selectionStart),expected,"generated notice must not select the label");
                await editor.press("Escape");await page.locator("textarea.element-metadata-editor").waitFor({state:"hidden"});
            }
            await action("ファイル","文書を閉じる");
            console.log("PASS block source:",id,"whole raw, caret",caret);continue;
        }
        await page.screenshot({path:join(evidence,"block-"+id+"-edit.png")});
        const shown=word=>frame().getByText(id==="quote-comment"?"最初の行 "+word:word,{exact:true}).filter({visible:true}).last();
        const replacement=label+"変更";
        const changed=raw.replace(label,replacement);
        const revision=()=>page.locator("iframe").getAttribute("srcdoc");
        const observe=async(word,other,previous,dirty,stage)=>{
            await page.locator("textarea.element-metadata-editor").waitFor({state:"hidden"});
            await page.waitForFunction(old=>{
                const next=document.querySelector("iframe")?.getAttribute("srcdoc");
                return !!next&&next!==old;
            },previous);
            await shown(word).waitFor();
            await shown(other).waitFor({state:"hidden"});
            for(const neighbor of ["直前。","直後。"])await frame().getByText(neighbor,{exact:true}).waitFor();
            await page.waitForFunction(expected=>document.querySelector(".document-name")?.textContent.trim()===expected,
                "block-"+id+".adoc"+(dirty?" *":""));
            // Both the active iframe and the host handoff target legitimately
            // receive keyboard history while the new frame connects.
            await page.waitForFunction(()=>document.activeElement?.matches("iframe,.document-panel"));
            console.log("block source state",id,stage,JSON.stringify({
                rendered:await shown(word).textContent(),
                oppositeVisible:await shown(other).isVisible(),
                document:await page.locator(".document-name").textContent(),
                editorVisible:await page.locator("textarea.element-metadata-editor").isVisible(),
                hostFocus:await page.evaluate(()=>document.activeElement?.tagName),
                frameFocus:await frame().locator("body").evaluate(()=>document.activeElement?.tagName)
            }));
        };
        const beforeEdit=await revision();
        await editor.fill(changed);
        if(id==="quote"){
            await editor.dispatchEvent("compositionstart");
            await editor.press("Escape");
            assert(await editor.evaluate(e=>e===document.activeElement));
            await editor.dispatchEvent("compositionend");
        }
        await editor.press("Escape");
        await observe(replacement,label,beforeEdit,true,"commit");
        if(id==="quote-comment")await page.screenshot({path:join(evidence,"block-"+id+"-committed.png")});
        const beforeUndo=await revision();
        await page.keyboard.press("Control+z");
        await observe(label,replacement,beforeUndo,false,"undo");
        if(id==="quote-comment")await page.screenshot({path:join(evidence,"block-"+id+"-undo.png")});
        const beforeRedo=await revision();
        await page.keyboard.press("Control+y");
        await observe(replacement,label,beforeRedo,true,"redo");
        // Save as soon as the user-visible redo is proven; never wait on
        // implementation-specific controller readiness or use a sleep.
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const saved=join(temp,"block-"+id+"-saved.adoc");await download.saveAs(saved);
        assert.deepEqual(await readFile(saved),Buffer.from(original.replace(label,replacement)),id+" saved bytes");
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:false}).click();
        await action("ファイル","文書を閉じる");
        await pick("文書を開く",saved);
        await shown(replacement).waitFor();
        await shown(label).waitFor({state:"hidden"});
        await frame().getByText("直前。",{exact:true}).waitFor();
        await frame().getByText("直後。",{exact:true}).waitFor();
        await page.screenshot({path:join(evidence,"block-"+id+"-reopened.png")});
        await shown(replacement).click();await editor.waitFor();
        assert.equal(await editor.inputValue(),changed);
        await frame().getByText('直後。',{exact:true}).click();
        await editor.waitFor({state:'hidden'});await page.keyboard.press('Escape');
        await action("ファイル","文書を閉じる");
        console.log("PASS block source:",id,"caret, IME/Esc, byte preservation, Undo/Redo, save/reopen, next focus");
    }
}
