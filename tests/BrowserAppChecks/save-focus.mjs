import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

// An unmodified save keeps the editing session; a changed save writes and remounts.
export async function verifySaveFocus({page,frame,pick,evidence,temp}){
    const source="\uFEFF= Example\r\n\r\n* Alpha\r\n* Bravo\r\n";
    const file=join(temp,"save-focus.adoc");
    await writeFile(file,source);
    await pick("文書を開く",file);
    await frame().getByText("Alpha",{exact:true}).last().click();
    const field=frame().locator("textarea:focus");
    await field.press("End");
    await page.keyboard.press("Shift+ArrowLeft");
    await page.keyboard.press("Shift+ArrowLeft");
    const owner=await field.elementHandle();
    const state=el=>[el===document.activeElement,el.value,el.selectionStart,el.selectionEnd,el.selectionDirection];
    const before=await owner.evaluate(state);
    assert.deepEqual(before,[true,"* Alpha",5,7,"backward"]);
    // Wait for a paint while the read is frozen, then let the normal resume run.
    await page.evaluate(()=>{
        const post=MessagePort.prototype.postMessage;
        MessagePort.prototype.postMessage=function(message,...args){
            if(message!=="resume")return post.call(this,message,...args);
            MessagePort.prototype.postMessage=post;
            requestAnimationFrame(()=>requestAnimationFrame(()=>post.call(this,message,...args)));
        };
    });
    const resumed=await owner.evaluateHandle(()=>{
        const result={done:false};
        let frozen=false;
        const observer=new MutationObserver(()=>{
            if(document.body.inert)frozen=true;
            else if(frozen){observer.disconnect();result.done=true;}
        });
        observer.observe(document.body,{attributes:true,attributeFilter:["inert"]});
        return result;
    });
    await page.keyboard.press("Control+s");
    await (await owner.ownerFrame()).waitForFunction(s=>s.done,resumed,{timeout:5000});
    assert.deepEqual(await owner.evaluate(state),before);
    await page.keyboard.type("X");
    assert.deepEqual((await owner.evaluate(state)).slice(0,4),[true,"* AlpX",6,6]);
    await page.screenshot({path:join(evidence,"unchanged-save-input.png")});
    await page.keyboard.press("Control+z");
    assert.equal(await field.inputValue(),"* Alpha");
    await page.keyboard.press("Control+y");
    assert.equal(await field.inputValue(),"* AlpX");
    const [download]=await Promise.all([page.waitForEvent("download"),page.keyboard.press("Control+s")]);
    const saved=join(temp,"save-focus-copy.adoc");
    await download.saveAs(saved);
    assert.deepEqual(await readFile(saved),Buffer.from(source.replace("Alpha","AlpX")));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await pick("文書を開く",saved);
    await frame().getByText("AlpX",{exact:true}).last().click();
    assert.equal(await field.inputValue(),"* AlpX");
    await resumed.dispose();
    await owner.dispose();
    console.log("PASS: unchanged save keeps selected characters, keyboard undo/redo, changed save bytes and reopened row");
}
