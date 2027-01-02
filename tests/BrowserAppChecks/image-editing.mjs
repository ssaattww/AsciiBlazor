import assert from "node:assert/strict";
import {join} from "node:path";
import {mkdir,readFile,writeFile} from "node:fs/promises";

export async function verifyImageEditing({page,frame,action,pick,evidence,temp}){
    const folder=join(temp,"images");await mkdir(folder);
    const source="\ufeff= 画像\r\n\r\nimage::a.svg[一枚目,24,12]\r\n\r\n左 image:missing.svg[欠け] と image:b.svg[右] 奥\r\n\r\nNeighbor\r\n\r\nＸＸＸＸＸＸＸＸＸＸＸＸ image:b.svg[右端]\r\n\r\n並ぶ image:a.svg[南] と image:b.svg[北] 隣\r\n\r\n画像 image:a.svg[同名] と image:a.svg[同名]。\r\n\r\nimage::a.svg[名前,width=17,custom=keep]\r\n";
    for(const name of ["a","b"])await writeFile(join(folder,name+".svg"),'<svg xmlns="http://www.w3.org/2000/svg" width="40" height="30"><rect width="40" height="30" fill="teal"/></svg>');
    await writeFile(join(folder,"pictures.adoc"),source);
    await pick("フォルダを開く",folder);
    await page.getByRole("button",{name:"pictures.adoc",exact:true}).click();
    const img=name=>frame().getByRole("img",{name,exact:true}).first();
    const dlg=page.getByRole("dialog",{name:"画像の編集"});
    const f=name=>dlg.getByRole("textbox",{name,exact:true});
    const raw=dlg.locator("textarea");
    // Plain Enter commits the original macro; Shift+Enter is ordinary textarea input.
    for(const name of ["一枚目","右"]){
        await img(name).click();const original=await raw.inputValue();
        await raw.press("End");await raw.press("Enter");await dlg.waitFor({state:"hidden"});
        await img(name).click();assert.equal(await raw.inputValue(),original);
        await raw.dispatchEvent("keydown",{key:"Enter",isComposing:true,bubbles:true});assert(await raw.isVisible());
        await raw.press("End");await raw.press("Shift+Enter");assert.equal(await raw.inputValue(),original+"\n");
        await raw.press("Escape");await dlg.waitFor({state:"hidden"});
    }
    const viewport=page.viewportSize();await page.setViewportSize({width:640,height:800});
    await img("右端").click();await dlg.waitFor();
    const rectangles=await dlg.locator("textarea,input").evaluateAll(fields=>fields.map(e=>{const r=e.getBoundingClientRect();return [r.left,r.right];}));
    console.log("image controls at 640px",JSON.stringify(rectangles));assert.equal(rectangles.length,5);assert(rectangles.every(([left,right])=>left>=0&&right<=640),JSON.stringify(rectangles));
    await page.screenshot({path:join(evidence,"image-fields-narrow.png")});
    await f("表示高さ").click();await f("表示高さ").press("Escape");await dlg.waitFor({state:"hidden"});await page.setViewportSize(viewport);
    await img("一枚目").click();await dlg.waitFor();
    assert.equal(await raw.inputValue(),"image::a.svg[一枚目,24,12]");
    await f("参照先").fill("b.svg");await f("代替テキスト").fill("改訂窓");
    await f("表示幅").fill("10000");await dlg.getByRole("status").waitFor();
    assert.equal(await raw.inputValue(),"image::b.svg[改訂窓,24,12]");
    await f("表示幅").fill("80");await f("表示高さ").fill("40");
    assert.equal(await raw.inputValue(),"image::b.svg[改訂窓,80,40]");
    await page.screenshot({path:join(evidence,"image-fields.png")});
    const neighbor=frame().getByText("Neighbor",{exact:true}).last();
    await neighbor.click();const next=frame().locator("textarea:focus");
    assert.equal(await next.inputValue(),"Neighbor");await img("改訂窓").waitFor();
    assert.equal(await img("改訂窓").evaluate(e=>e.width),80);
    await next.press("Control+z");await raw.waitFor();assert.equal(await raw.inputValue(),"image::a.svg[一枚目,24,12]");
    await raw.press("Control+y");await page.waitForFunction(()=>document.querySelector(".image-source-editor textarea")?.value==="image::b.svg[改訂窓,80,40]");await neighbor.click();await img("改訂窓").waitFor();
    await img("右").click();assert.equal(await raw.inputValue(),"image:b.svg[右]");
    await f("代替テキスト").fill("破棄");await f("代替テキスト").press("Escape");await dlg.waitFor({state:"hidden"});await img("右").waitFor();
    await img("右").click();await raw.fill("image:b.svg[手動]");
    assert.equal(await f("代替テキスト").inputValue(),"手動");
    await f("代替テキスト").fill("右だけ");await neighbor.click();await img("右だけ").waitFor();
    await frame().getByRole("img",{name:"同名",exact:true}).last().click();
    assert(await frame().locator("textarea:focus").evaluate(e=>e.readOnly));assert.equal(await dlg.count(),0);
    await img("南").click();await f("代替テキスト").fill("南改");
    await img("北").click();assert.equal(await raw.inputValue(),"image:b.svg[北]");
    await f("代替テキスト").fill("北改");await neighbor.click();
    await img("南改").waitFor();await img("北改").waitFor();
    await next.press("Control+z");await neighbor.click();await img("北").waitFor();await img("南改").waitFor();
    await next.press("Control+y");await neighbor.click();await img("北改").waitFor();await img("南改").waitFor();
    await img("名前").click();assert.equal(await dlg.count(),0);
    await next.press("Home");await next.press("Shift+F10");
    const kinds=frame().getByLabel("要素の種類",{exact:true});await kinds.waitFor();await kinds.press("Escape");
    assert.equal(await next.inputValue(),"image::a.svg[名前,width=17,custom=keep]");
    const [saved]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(temp,"copy.adoc");await saved.saveAs(copy);
    const wanted=source.replace("a.svg[一枚目,24,12]","b.svg[改訂窓,80,40]").replace("b.svg[右]","b.svg[右だけ]").replace("a.svg[南]","a.svg[南改]").replace("b.svg[北]","b.svg[北改]");
    assert.equal(await readFile(copy,"utf8"),wanted);
    await writeFile(join(folder,"pictures.adoc"),await readFile(copy));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await page.reload();await img("改訂窓").waitFor({state:"hidden"});
    await pick("フォルダを開く",folder);await page.getByRole("button",{name:"pictures.adoc",exact:true}).click();
    await img("右だけ").waitFor();await img("改訂窓").waitFor();
    await page.screenshot({path:join(evidence,"image-reopened.png")});
}

// Compare packaged apps on the same machine. Measure the pointer-to-inspected-result
// path, including Playwright IPC, rather than interpreting it as renderer CPU time.
export async function measureImageEditing({page,frame,pick,temp},mode){
    assert(["legacy","razor"].includes(mode));
    const folder=join(temp,"image-measure");await mkdir(folder);
    await writeFile(join(folder,"a.svg"),'<svg xmlns="http://www.w3.org/2000/svg" width="24" height="12"><rect width="24" height="12"/></svg>');
    await writeFile(join(folder,"picture.adoc"),'= Image\n\nimage::a.svg[Start,24,12]\n\nNeighbor\n');
    await pick("フォルダを開く",folder);await page.getByRole("button",{name:"picture.adoc",exact:true}).click();
    const image=name=>frame().getByRole("img",{name,exact:true});
    const field=(mode==="legacy"?frame():page).getByLabel("代替テキスト",{exact:true});
    const events=()=>page.evaluate(()=>globalThis.insertProbe.events.filter(t=>t==="image-editor").length);
    const point=async locator=>{const r=await locator.boundingBox();return [r.x+r.width/2,r.y+r.height/2];};
    let name="Start";const open=[],commit=[],requests=[],typing=[];
    for(let i=0;i<12;i++){
        const start=await point(image(name)),b=await events(),t0=performance.now();
        await page.mouse.click(...start);assert.equal(await field.inputValue(),name);
        const t1=performance.now(),mid=await events();
        const next="Item"+i;await field.fill("");await field.pressSequentially(next);
        const end=await events(),away=await point(frame().getByText("Neighbor",{exact:true}).last()),t2=performance.now();
        await page.mouse.click(...away);assert.equal(await image(next).getAttribute("alt"),next);
        const t3=performance.now();
        if(i>=2){open.push(t1-t0);commit.push(t3-t2);requests.push(mid-b);typing.push(end-mid);}
        name=next;
    }
    const stats=v=>{const s=[...v].sort((a,b)=>a-b);return {n:s.length,p50:+s[Math.ceil(.5*s.length)-1].toFixed(1),p95:+s[Math.ceil(.95*s.length)-1].toFixed(1)};};
    console.log(JSON.stringify({mode,openMs:stats(open),commitMs:stats(commit),openRequests:requests,keyRequests:typing}));
}
