import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

export async function verifyListScroll({page,frame,action,pick,evidence,temp}) {
    const active=()=>frame().locator("textarea:focus");
    const read=()=>active().evaluate(el=>({
        value:el.value,start:el.selectionStart,end:el.selectionEnd,scroll:scrollY,
        top:el.getBoundingClientRect().top,bottom:el.getBoundingClientRect().bottom,height:innerHeight
    }));
    async function editing(value){
        const state=await read();
        assert.equal(state.value,value);
        return state;
    }
    for(const [name,rows,mark,edge] of [
        ["nested",["* 親","** 照度を確認する","** 次の観測","* 記録"],"** ",false],
        ["ordered",[". 照度を確認する",". 次の観測"],". ",false],
        ["checklist",["* [ ] 照度を確認する","* [ ] 次の観測"],"* [ ] ",true]
    ]){
        const beforeText="照度を確認する", first="追加項目";
        const file=join(temp,"list-"+name+".adoc");
        const context=label=>["----",...Array.from({length:48},(_,i)=>label+i+" の観測データ。"),"----",""].join("\r\n");
        const source=["\ufeff= 観測記録","",context("午前"),...rows,"",context("午後")].join("\r\n");
        await writeFile(file,source);
        await pick("文書を開く",file);
        const target=frame().getByText(beforeText,{exact:false}).last();
        await target.click();
        await page.keyboard.press("End");
        await active().evaluate((el,edge)=>{
            const bounds=el.getBoundingClientRect();
            const desired=edge?innerHeight-bounds.height-2:(innerHeight-bounds.height)/2;
            scrollBy(0,bounds.top-desired);
        },edge);
        const before=await read();
        assert.equal(before.value,mark+beforeText);
        assert(before.scroll>0 && before.top>0);
        if(name==="nested")await page.screenshot({path:join(evidence,"list-scroll-before.png")});

        async function structuralKey(key){
            if(name==="ordered"){await page.keyboard.press(key);return;}
            await Promise.all([
                page.waitForEvent("framenavigated",f=>f.parentFrame()===page.mainFrame() && f.url()==="about:srcdoc"),
                page.keyboard.press(key)
            ]);
        }
        const enter=async()=>{
            await structuralKey("Enter");
            // Simple lists edit a local blank marker; nested/check lists use the
            // structural editor's selected {empty} placeholder for the same new row.
            const value=mark+(name==="ordered"?"":"{empty}");
            const state=await editing(value);
            assert.equal(state.start,mark.length);
            assert.equal(state.end,value.length);
            return state;
        };
        const after=await enter();
        assert(after.top>=-1 && after.bottom<=after.height+1, name+" added editor is fully visible");
        if(edge){
            const required=Math.max(0,after.bottom+after.scroll-before.scroll-after.height);
            assert(required>0 && Math.abs(after.scroll-before.scroll-required)<=1, name+" reveal only overflow");
        }else assert(Math.abs(after.scroll-before.scroll)<=1,name+" keep the viewport");
        if(name==="nested")await page.screenshot({path:join(evidence,"list-scroll-after.png")});
        await page.keyboard.insertText(first);
        await editing(mark+first);
        const separator=name==="ordered"?"\r\n\r\n":"\r\n";
        let added=mark+first;
        if(name==="ordered"){
            const next=await enter();
            assert(Math.abs(next.scroll-after.scroll)<=1, "repeated insertion keeps the viewport");
            await page.keyboard.insertText("再測定");
            await editing(mark+"再測定");
            await page.keyboard.press("Control+z");
            await editing(mark);
            await page.keyboard.press("Control+y");
            await editing(mark+"再測定");
            added+=separator+mark+"再測定";
        }
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const copy=join(temp,name+"-copy.adoc");await download.saveAs(copy);
        assert.deepEqual(await readFile(copy),Buffer.from(source.replace(mark+beforeText,mark+beforeText+separator+added)));
        console.log("PASS: list "+name+" Enter scroll "+before.scroll+" → "+after.scroll+", editor top "+before.top+" → "+after.top+"; caret and saved bytes");
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
    }
}
