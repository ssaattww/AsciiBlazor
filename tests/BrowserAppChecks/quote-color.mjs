import assert from "node:assert/strict";
import {mkdir,writeFile,readFile} from "node:fs/promises";
import {join} from "node:path";

// The browser distribution intentionally has no dynamic lexical plugin. The
// actual C# host still computes markers; the installed DLL is exercised by
// QuoteHostChecks and native Windows CI.
export async function verifyQuoteColor({page,frame,action,pick,evidence,temp,measure=false}){
    const dir=join(temp,"quote-colors"), file=join(dir,"colors.adoc"), asset=join(dir,"Reading.cs");
    await mkdir(dir,{recursive:true});
    const code="// tag::first[]\nreturn 12;\n// end::first[]\n// tag::second[]\nreturn 42;\n// end::second[]\n";
    const directive=attrs=>"include::Reading.cs["+attrs+"]";
    const source="\ufeff= 引用色\r\n\r\n[source,csharp,highlight=1]\r\n----\r\n"+directive("tag=first")+"\r\n----\r\n\r\n[source,csharp,highlight=1]\r\n----\r\nreturn 100;\r\n----\r\n\r\nNeighbor\r\n";
    await writeFile(file,source);await writeFile(asset,code);
    await pick("フォルダを開く",dir);
    // Hold only the first frame handshake, just as a temporarily busy host.
    await page.evaluate(()=>{
        let held=null;
        function hold(e){if(e.data==="ascii-visual-ready"){e.stopImmediatePropagation();held=e;globalThis.colorReady=true;}}
        globalThis.colorReady=false;window.addEventListener("message",hold,true);
        globalThis.releaseColor=()=>{window.removeEventListener("message",hold,true);if(held)window.dispatchEvent(new MessageEvent("message",{data:held.data,source:held.source}));};
    });
    await page.getByRole("button",{name:"colors.adoc",exact:true}).click();
    const quoted=()=>frame().locator("pre code").first();
    const ordinary=frame().locator("pre code").nth(1);
    await ordinary.getByText("return 100;",{exact:true}).waitFor();
    await page.waitForFunction(()=>globalThis.colorReady);
    await ordinary.locator("xpath=ancestor::*[contains(concat(' ',normalize-space(@class),' '),' live-block ')][1]").focus();
    await page.keyboard.press("Enter");
    let editor=frame().locator("textarea:focus");
    await editor.waitFor();
    await editor.fill("return 101;");
    await editor.press("Home");
    const focusBefore=await editor.evaluate(el=>{
        globalThis.colorEditor=el;globalThis.colorConnected=false;
        window.addEventListener("message",e=>{if(e.source===parent&&(e.data==="ascii-visual-connect"||e.data?.type==="ascii-visual-connect"))globalThis.colorConnected=true;});
        return el.selectionStart;
    });
    await new Promise(r=>setTimeout(r,500));
    await page.evaluate(()=>globalThis.releaseColor());
    await editor.evaluate(()=>new Promise((resolve,reject)=>{
        const timer=setInterval(()=>{if(globalThis.colorConnected){clearInterval(timer);clearTimeout(timeout);resolve();}},10);
        const timeout=setTimeout(()=>{clearInterval(timer);reject(Error("code handshake did not arrive"));},3000);
    }));
    assert.deepEqual(await editor.evaluate(el=>[el===globalThis.colorEditor,el.value,el.selectionStart]),[true,"return 101;",focusBefore]);
    const mirror=frame().locator(".code-mirror .code-mark");
    const editColor=async text=>{
        const started=performance.now();await editor.fill(text);
        await mirror.filter({hasText:text}).waitFor();
        assert.equal(await mirror.textContent(),text);
        assert.equal(await editor.inputValue(),text);
        return performance.now()-started;
    };
    await editColor("return 102;");
    await editor.press("Home");await editor.press("Shift+ArrowRight");
    assert.deepEqual(await editor.evaluate(el=>[el.selectionStart,el.selectionEnd]),[0,1]);
    await editor.press("Control+z");editor=frame().locator("textarea:focus");
    await mirror.filter({hasText:"return 101;"}).waitFor();
    await editor.press("Control+y");await mirror.filter({hasText:"return 102;"}).waitFor();
    if(measure){
        const times=[];
        for(let i=0;i<34;i++){const duration=await editColor(i%2?"return 102;":"return 103;");if(i>=4)times.push(duration);}
        console.log("DIRECT_COLOR_TIMES "+JSON.stringify(times));
    }
    await page.screenshot({path:join(evidence,"color-direct-edit.png")});
    await editor.press("Escape");await ordinary.getByText("return 102;",{exact:true}).waitFor();
    const quoteEditor=frame().getByRole("textbox",{name:"要素の AsciiDoc 構文"});
    async function shown(expected){
        await quoted().locator(".code-mark").filter({hasText:expected}).waitFor();
        assert.equal(await quoted().textContent(),expected);
        assert.equal(await quoted().locator(".code-mark").count(),1);
        assert.equal(await quoted().locator('[class^="tok-"]').count(),0);
    }
    async function select(attrs){
        await quoted().click();await quoteEditor.waitFor();await quoteEditor.press("Home");
        assert.equal(await quoteEditor.inputValue(),directive(attrs));
    }
    async function set(before,after,expected){
        await select(before);const start=performance.now();
        await quoteEditor.fill(directive(after));await quoteEditor.press("Escape");await shown(expected);
        return performance.now()-start;
    }
    const failed="［Reading.cs: lines、tag、tags のいずれか一つで引用範囲を指定してください。］";
    await shown("return 12;");await page.screenshot({path:join(evidence,"color-quote-good.png")});
    await set("tag=first","tag=second","return 42;");
    await set("tag=second","tag=first","return 12;");
    await set("tag=first","lines=2,tag=first",failed);
    await page.screenshot({path:join(evidence,"color-quote-failed.png")});
    await select("lines=2,tag=first");await quoteEditor.press("Control+z");await quoteEditor.press("Escape");await shown("return 12;");
    await select("tag=first");await quoteEditor.press("Control+y");await quoteEditor.press("Escape");await shown(failed);
    await set("lines=2,tag=first","tag=first","return 12;");
    if(measure){
        const times=[];
        for(let i=0;i<34;i++){const duration=await set(i%2?"tag=second":"tag=first",i%2?"tag=first":"tag=second",i%2?"return 12;":"return 42;");if(i>=4)times.push(duration);}
        console.log("QUOTE_COLOR_TIMES "+JSON.stringify(times));
        // Measurement is isolated from copy acknowledgement; normal CI follows
        // the full byte-exact download, acknowledgement and reopen path below.
        assert.equal(await readFile(file,"utf8"),source);
        assert.equal(await readFile(asset,"utf8"),code);
        console.log("PASS: repeated direct/quote marker measurement, originals unchanged.");
        return;
    }
    const [saved]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(dir,"saved.adoc");await saved.saveAs(copy);
    assert.deepEqual(await readFile(copy),Buffer.from(source.replace("return 100;","return 102;")));
    assert.deepEqual(await readFile(file),Buffer.from(source));
    assert.equal(await readFile(asset,"utf8"),code);
    const confirm=page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true});
    try{await confirm.waitFor({timeout:5000});}catch(e){
        await page.screenshot({path:join(evidence,"color-copy-status.png")});
        throw Error(e.message+" "+(await page.locator("body").innerText()).slice(-1200));
    }
    await confirm.click();
    await action("ファイル","文書を閉じる");await pick("フォルダを開く",dir);
    await page.getByRole("button",{name:"saved.adoc",exact:true}).click();
    await shown("return 12;");await ordinary.getByText("return 102;",{exact:true}).waitFor();
    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const html=join(evidence,"color-reopened.html");await download.saveAs(html);
    const body=await readFile(html,"utf8");
    assert(body.includes("return 12;")&&body.includes("return 102;")&&body.includes("Neighbor")&&!body.includes("return 100;"));
    assert.equal((body.match(/class="code-mark"/g)||[]).length,2);
    await page.screenshot({path:join(evidence,"color-reopened.png")});
    await action("ファイル","文書を閉じる");
    console.log("PASS: actual color markers on direct and quoted code, delayed connect, failure, Undo/Redo, BOM/CRLF exact and offline HTML.");
}
