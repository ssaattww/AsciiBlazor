import assert from "node:assert/strict";
import {join} from "node:path";
import {readFile,writeFile} from "node:fs/promises";

const decorated = (frame, name, tag) => frame().locator(".live-block "+tag).filter({hasText:name}).last();
const input = frame => frame().getByRole("textbox",{name:"文字装飾の AsciiDoc 構文",exact:true});
export async function verifyInlineStyle({page,frame,action,pick,evidence,temp}){
    const source="\ufeff= 装飾\r\n:独自: 既存\r\n\r\n左 *同語* と *同語* 奥\r\n\r\nNeighbor\n\n[.custom]\n別段落\n";
    const path=join(temp,"inline-decoration.adoc");await writeFile(path,source);
    await pick("文書を開く",path);
    const raw=input(frame), menu=frame().getByRole("listbox",{name:"文字の装飾"});
    const word=decorated(frame,"同語","strong"), neighbor=frame().getByText("Neighbor",{exact:true}).last();
    await word.click();assert.equal(await raw.inputValue(),"*同語*");
    // During IME composition neither the keyboard nor pointer opens a helper or ends input.
    await raw.dispatchEvent("compositionstart",{bubbles:true});
    await raw.dispatchEvent("keydown",{key:"F10",shiftKey:true,isComposing:true,bubbles:true});
    await raw.dispatchEvent("contextmenu",{bubbles:true,cancelable:true});
    assert.equal(await menu.count(),0);
    await raw.dispatchEvent("compositionend",{bubbles:true});
    const viewport=page.viewportSize();await page.setViewportSize({width:390,height:520});
    await raw.press("Shift+F10");await menu.waitFor();assert.equal(await menu.inputValue(),"*");
    assert.deepEqual(await menu.locator("option").allTextContents(),["通常","太字","太字（語中）","斜体","斜体（語中）","等幅","等幅（語中）","目印","目印（語中）","下付き","上付き","下線","取消線"]);
    const r=await menu.boundingBox();assert(r&&r.x>=0&&r.y>=0&&r.x+r.width<=390&&r.y+r.height<=520,JSON.stringify(r));
    await page.screenshot({path:join(evidence,"inline-style-menu-narrow.png")});
    await menu.press("Escape");await menu.waitFor({state:"hidden"});await frame().locator("textarea:focus").waitFor();assert.equal(await raw.inputValue(),"*同語*");
    await page.setViewportSize(viewport);
    await raw.click({button:"right"});await menu.selectOption(".underline");await menu.waitFor({state:"hidden"});
    await frame().locator("textarea:focus").waitFor();assert.equal(await raw.inputValue(),"[.underline]#同語#");
    await raw.press("Shift+F10");await menu.waitFor();
    await neighbor.click();await menu.waitFor({state:"hidden"});assert.equal(await frame().locator("textarea:focus").inputValue(),"Neighbor");
    const underline=decorated(frame,"同語","span.underline");
    await underline.waitFor();assert.equal(await frame().locator(".live-block strong").count(),1);
    const focused=frame().locator("textarea:focus");
    await focused.press("Control+z");
    assert.equal(await focused.inputValue(),"左 *同語* と *同語* 奥");
    await focused.press("Control+y");
    assert.equal(await focused.inputValue(),"左 *同語* と [.underline]#同語# 奥");
    await focused.press("Escape");await underline.waitFor();
    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(temp,"style-saved.adoc");await download.saveAs(copy);
    assert.deepEqual(await readFile(copy),Buffer.from(source.replace("と *同語*","と [.underline]#同語#")));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();await page.reload();
    await pick("文書を開く",copy);await underline.waitFor();await page.screenshot({path:join(evidence,"inline-style-reopened.png")});
    await underline.click();await raw.fill("##手入力##");await raw.press("Shift+F10");await menu.selectOption("_");
    await menu.waitFor({state:"hidden"});await frame().locator("textarea:focus").waitFor();
    assert.equal(await raw.inputValue(),"##手入力##");
    await raw.fill("[.underline]#同語#");await raw.press("Escape");
    console.log("PASS inline decoration: 13 candidates, IME events, Escape/refocus, single neighbor click, undo/redo, exact BOM/mixed bytes and reopen.");
}

// Includes Playwright and scheduling time; counts only the dedicated helper request.
export async function measureInlineStyle({page,frame,pick,temp},mode){
    assert(["legacy","razor"].includes(mode));
    const file=join(temp,"style-measure.adoc");await writeFile(file,"= Measure\n\nLeft *Value* right.\n");
    await pick("文書を開く",file);await decorated(frame,"Value","strong").click();
    const raw=input(frame), menu=frame().getByRole("listbox",{name:"文字の装飾"}), open=[],apply=[],requests=[],typing=[];
    const count=()=>page.evaluate(()=>globalThis.insertProbe.events.filter(t=>t==="inline-style").length);
    let marker="*";
    for(let i=0;i<12;i++){
        const before=await count();
        await raw.press("Home");await raw.press("ArrowRight");await raw.pressSequentially("x");await raw.press("Backspace");
        const start=performance.now(),at=await count();await raw.press("Shift+F10");
        assert.equal(await menu.inputValue(),marker);const shown=performance.now();
        const next=marker==="*"?"_":"*";await menu.selectOption(next);await frame().locator("textarea:focus").waitFor();
        assert.equal(await raw.inputValue(),next+"Value"+next);
        const end=performance.now(),after=await count();
        if(i>=2){open.push(shown-start);apply.push(end-shown);requests.push(after-at);typing.push(at-before);}marker=next;
    }
    const stats=a=>{const v=a.toSorted((x,y)=>x-y);return {n:v.length,p50:+v[Math.ceil(.5*v.length)-1].toFixed(1),p95:+v[Math.ceil(.95*v.length)-1].toFixed(1)};};
    console.log("STYLE_PROBE "+JSON.stringify({mode,openMs:stats(open),applyMs:stats(apply),requests,typing}));
}

// Exercise shortcuts with the native select itself retaining keyboard focus.
export async function verifyStyleKeys({page,frame,pick,temp},mode="razor"){
    const file=join(temp,"style-shortcuts.adoc"), src="\ufeff= History\r\n\r\nLeft *前* right.\r\n";
    const raw=input(frame), menu=frame().getByRole("listbox",{name:"文字の装飾"});
    await writeFile(file,src);await pick("文書を開く",file);
    const open=async word=>{await decorated(frame,word,"strong").click();assert.equal(await raw.inputValue(),"*"+word+"*");};
    const show=async()=>{await raw.press("Shift+F10");await menu.waitFor();assert(await menu.evaluate(e=>e.matches(":focus")));};
    const restored=async word=>{
        const area=frame().getByRole("textbox",{name:"要素の AsciiDoc 構文",exact:true});
        await area.waitFor();assert.equal(await area.inputValue(),"Left *"+word+"* right.");
        assert.deepEqual(await area.evaluate(e=>[e.matches(":focus"),e.selectionStart,e.selectionEnd]),[true,8,8]);
        await area.press("Escape");await decorated(frame,word,"strong").waitFor();
    };
    const downloads=[];const observed=d=>downloads.push(d);page.on("download",observed);
    try{
        await open("前");await raw.fill("*後*");await show();await menu.press("Control+z");await restored("前");
        for(const [i,key] of ["Control+y","Control+Shift+z"].entries()){
            await open("前");await show();await menu.press(key);await restored("後");
            if(i===0){await open("後");await show();await menu.press("Control+z");await restored("前");}
        }
        await open("後");await show();
        const [saved]=await Promise.all([page.waitForEvent("download"),menu.press("Control+s")]);
        const copy=join(temp,"shortcut-copy.adoc");await saved.saveAs(copy);
        assert.deepEqual(await readFile(copy),Buffer.from(src.replace("前","後")));
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await page.reload();await pick("文書を開く",copy);await decorated(frame,"後","strong").waitFor();assert.equal(downloads.length,1);
        console.log("PASS select focus Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z: original and caret 8 restored; Ctrl+S: one exact download and reopen ("+mode+").");
    }finally{page.off("download",observed);}
}

// These physical clicks use the pre-open coordinates, without waiting for the option list.
export async function verifyStyleHandoff({page,frame,action,pick,temp},above){
    const file=join(temp,"style-handoff-"+above+".adoc"), body=frame().locator("body");
    await writeFile(file,"= Handoff\n\n"+(above?"Neighbor\n\nLeft *Value* right.":"Left *Value* right.\n\nNeighbor")+"\n");await pick("文書を開く",file);
    const word=decorated(frame,"Value","strong"), neighbor=frame().getByText("Neighbor",{exact:true}).last(), raw=input(frame);
    await word.click();const box=await neighbor.boundingBox();assert(box);
    // Keep any attempted helper request from reaching the host; both opening the
    // native menu and applying a choice must work even under that condition.
    await body.evaluate(()=>{
        const send=MessagePort.prototype.postMessage;window.styleTrips=0;
        MessagePort.prototype.postMessage=function(data,ports){
            if(data?.type==="inline-style"){window.styleTrips++;return;}
            return send.call(this,data,ports);
        };
    });
    await raw.press("Shift+F10");await page.mouse.click(box.x+box.width/2,box.y+box.height/2);
    const field=frame().locator("textarea:focus");assert.equal(await field.inputValue({timeout:2500}),"Neighbor");
    await page.keyboard.type("!");assert((await field.inputValue()).includes("!"));await page.keyboard.press("Control+z");await page.keyboard.press("Escape");
    await word.click();await raw.press("Shift+F10");
    const menu=frame().getByRole("listbox",{name:"文字の装飾"});await menu.selectOption("_");
    // With no intervening wait for the raw editor, transfer ownership immediately.
    await page.mouse.click(box.x+box.width/2,box.y+box.height/2);
    assert.equal(await field.inputValue({timeout:2500}),"Neighbor");
    await page.keyboard.press("End");await page.keyboard.type("?");assert.equal(await field.inputValue(),"Neighbor?");
    await decorated(frame,"Value","em").waitFor();await page.keyboard.press("Escape");
    await decorated(frame,"Value","em").click();assert.equal(await raw.inputValue(),"_Value_");await page.keyboard.press("Escape");
    assert.equal(await body.evaluate(()=>window.styleTrips),0);
    // This fixture intentionally changes both pieces of source. Close it before the next case.
    page.once("dialog",d=>d.accept());await action("ファイル","文書を閉じる");
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    console.log("PASS: native one-click handoff "+(above?"above":"below")+", typed in neighbor, applied while helper transport held.");
}
export async function verifyVisibleStyleKeys({page,frame,pick,temp}){
    const menu=frame().getByRole("listbox",{name:"文字の装飾"});
    for(const key of ["Enter","x","Escape","Tab","Shift+Tab"]){
        const path=join(temp,"style-visible-"+key+".adoc");await writeFile(path,"= Editing\n\nLeft *Value* right.\n\nNeighbor\n");await pick("文書を開く",path);
        await decorated(frame,"Value","strong").click();await input(frame).press("Shift+F10");await menu.waitFor();await page.keyboard.press(key);
        const state=await frame().locator("body").evaluate(()=>{const n=document.activeElement;return [n.tagName,n.getAttribute("aria-label"),n.value??""];});
        const expected=key==="Enter"||key==="x"?["SELECT","文字の装飾","*"]:key==="Escape"?["TEXTAREA","文字装飾の AsciiDoc 構文","*Value*"]:key==="Tab"?["DIV","段落 5 行目",""]:["BODY",null,""];
        assert.deepEqual(state,expected,key);assert.equal(await page.evaluate(()=>document.activeElement.tagName),"IFRAME");
        if(await menu.count())await menu.press("Escape");
        console.log("PASS native focus "+key+": "+JSON.stringify(state));
        await page.keyboard.press("Escape");
    }
}
