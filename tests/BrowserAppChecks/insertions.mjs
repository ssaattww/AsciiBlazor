import assert from "node:assert/strict";
import {join} from "node:path";
import {readFile,writeFile} from "node:fs/promises";

export async function verifyInsertions({page,frame,action,pick,evidence,temp,measure=false}) {
    const file=join(temp,"insertions.adoc");
    const source="\ufeff= 挿入の確認\r\n\r\nLeftRight\r\n\r\nNeighbor\r\n";
    await writeFile(file,source);
    await pick("文書を開く",file);
    const menu=page.getByRole("button",{name:"挿入",exact:true});
    const labels=["表","画像","見出し","箇条書き","番号付きリスト","コードブロック","引用"];
    const paragraph=frame().getByText("LeftRight",{exact:true}).last();
    const active=frame().locator("textarea:focus");
    const context=frame().locator("select:focus");
    const heading=frame().getByRole("heading",{name:"見出し",exact:true});
    async function caret(){
        if(!(await active.count()))await paragraph.click();
        await active.waitFor();
        await active.press("Home");
        await active.press("ArrowRight");await active.press("ArrowRight");
        await active.press("ArrowRight");await active.press("ArrowRight");
        assert.equal(await active.evaluate(input=>input.selectionStart),4);
    }
    await menu.click();
    const top=page.locator(".menu-title[aria-expanded=true] + .menu-dropdown button");
    assert.deepEqual(await top.allTextContents(),[...labels,"コード引用"]);
    assert(await top.first().isEnabled());
    await page.screenshot({path:join(evidence,"insertion-menu.png")});
    await page.keyboard.press("Escape");
    async function openContext(){
        await page.keyboard.press("Shift+F10");
        await context.waitFor();
        assert.deepEqual(await context.locator("optgroup option").allTextContents(),labels.map(label=>label+"を挿入"));
    }
    await caret();await openContext();
    await page.screenshot({path:join(evidence,"insertion-context.png")});
    await page.keyboard.press("Escape");
    assert.equal(await active.evaluate(input=>input.selectionStart),4);
    const times=[];
    for(let i=0;i<(measure?34:2);i++){
        // Escape and Undo return to the same paragraph; don't measure the file picker.
        await caret();
        const start=performance.now();
        await openContext();
        const opened=performance.now();
        await context.selectOption("insert:heading");
        await heading.waitFor();
        const rendered=performance.now();
        if(i>=4)times.push([opened-start,rendered-opened]);
        await page.keyboard.press("Control+z");await active.waitFor();assert.equal(await active.inputValue(),"LeftRight");
    }
    // Top command and keyboard history use the same source template.
    await caret();await action("挿入","見出し");await heading.waitFor();
    await page.keyboard.press("Control+z");await active.waitFor();assert.equal(await active.inputValue(),"LeftRight");
    await page.keyboard.press("Control+y");await heading.waitFor();
    await page.keyboard.press("Control+z");await active.waitFor();assert.equal(await active.inputValue(),"LeftRight");
    await caret();await openContext();await context.selectOption("insert:table");
    const form=page.getByRole("dialog",{name:"表の挿入",exact:true});
    const newRows=form.getByRole("spinbutton",{name:"行数"}),newCols=form.getByRole("spinbutton",{name:"列数"});
    const insert=form.getByRole("button",{name:"表を挿入",exact:true});
    assert.equal(await newRows.inputValue(),"2");assert.equal(await newCols.inputValue(),"2");
    assert(await newRows.evaluate(e=>e===document.activeElement));
    for(const invalid of ["","0","33","2.5"]){
        await newRows.fill(invalid);assert(await insert.isDisabled());
        await newRows.press("Enter");assert(await form.isVisible());
    }
    await newRows.press("Escape");await active.waitFor();
    assert.equal(await active.inputValue(),"LeftRight");assert.equal(await active.evaluate(e=>e.selectionStart),4);
    await action("挿入","表");await newRows.waitFor();
    // One ordinary click leaves the helper and edits the clicked paragraph itself.
    await frame().getByText("Neighbor",{exact:true}).last().click({timeout:2500});
    await form.waitFor({state:"detached"});assert.equal(await active.inputValue(),"Neighbor");
    await active.press("Escape");await caret();
    await action("挿入","表");await newRows.waitFor();
    await page.getByRole("button",{name:"ファイル",exact:true}).click();
    await form.waitFor({state:"detached"});await page.getByRole("button",{name:"文書を開く",exact:true}).waitFor();
    await page.keyboard.press("Escape");await caret();
    await action("挿入","表");await newRows.waitFor();await newCols.fill("3");
    await page.screenshot({path:join(evidence,"new-table-at-caret.png")});
    const confirmed=performance.now();
    await newCols.press("Enter");await frame().getByText("セル2・3",{exact:true}).waitFor();
    console.log("New table 2x3: Enter to observed rendered cell (driver, ms): "+Math.round(performance.now()-confirmed));
    await page.keyboard.press("Control+z");await active.waitFor();assert.equal(await active.inputValue(),"LeftRight");
    await page.keyboard.press("Control+y");await frame().getByText("セル2・3",{exact:true}).waitFor();
    const table='[cols="1,1,1"]\r\n|===\r\n|セル1・1 |セル1・2 |セル1・3\r\n|セル2・1 |セル2・2 |セル2・3\r\n|===';
    const cell=frame().getByRole("cell",{name:"セル2・3",exact:true});
    await cell.click({position:{x:10,y:10}});
    const raw=frame().getByRole("textbox",{name:"要素の AsciiDoc 構文",exact:true});
    await raw.waitFor();assert.equal(await raw.inputValue(),table.replaceAll("\r\n","\n"));
    await page.screenshot({path:join(evidence,"inserted-table-source.png")});
    const beforeLayout=await raw.inputValue();
    const expanded=beforeLayout.replace('1,1,1"', '1,1,1,1"')
        .replace('セル1・3\n','セル1・3|セル1・4\n').replace('セル2・3\n','セル2・3|セル2・4\n|セル3・1 |セル3・2 |セル3・3 |セル3・4\n');
    const layout=page.getByRole("dialog",{name:"表の設定"});
    const rows=layout.getByRole("spinbutton",{name:"行数"}),cols=layout.getByRole("spinbutton",{name:"列数"});
    const apply=layout.getByRole("button",{name:"表に反映"});
    const openLayout=async()=>{await raw.press("Shift+F10");await layout.waitFor();};
    async function expectRaw(expected){
        await layout.waitFor({state:"hidden"});
        for(let i=0;i<100;i++){if(await raw.inputValue()===expected&&await raw.evaluate(e=>e===document.activeElement))return;await page.waitForTimeout(20);}
        assert.fail("table source or focus not restored");
    }
    await openLayout();assert.equal(await rows.inputValue(),"2");assert.equal(await cols.inputValue(),"3");
    await rows.fill("1");assert(await apply.isDisabled());
    await page.screenshot({path:join(evidence,"table-layout-shrink-consent.png")});
    await page.keyboard.press("Escape");await expectRaw(beforeLayout);
    await openLayout();await rows.fill("3");await cols.fill("4");await apply.click();await expectRaw(expanded);
    await raw.press("Control+z");await expectRaw(beforeLayout);
    await raw.press("Control+y");await expectRaw(expanded);
    await openLayout();await rows.fill("2");await cols.fill("3");
    await layout.getByRole("checkbox").check();await apply.click();
    await expectRaw(beforeLayout);
    // h before an existing separator styles the following cell. Preserve the exact raw table.
    const styled=beforeLayout.replace("セル1・1 |セル1・2","残す h|消す");
    await raw.fill(styled);await raw.press("Shift+F10");await context.waitFor();
    assert.equal(await layout.count(),0);assert.equal(await raw.inputValue(),styled);
    await context.press("Escape");await expectRaw(styled);
    // The same h at the end of a line is text; refuse only the column increase that reinterprets it.
    const literalTail=beforeLayout.replace("セル1・3\n","末尾 h\n");
    await raw.fill(literalTail);await openLayout();await cols.fill("4");
    await layout.getByRole("status").filter({hasText:"セル末尾の文字"}).waitFor();
    assert(await apply.isDisabled());await page.screenshot({path:join(evidence,"table-layout-literal-tail.png")});
    await cols.fill("3");await rows.fill("3");assert(await apply.isEnabled());
    await page.keyboard.press("Escape");await expectRaw(literalTail);
    await raw.fill(beforeLayout);
    const insertedRaw=await raw.inputValue();
    await raw.fill(insertedRaw.replace("セル1・1","追加直後"));await raw.press("Escape");
    await frame().getByRole("cell",{name:"追加直後",exact:true}).waitFor();
    await cell.hover();
    const pencil=cell.getByRole("button",{name:"2 行 3 列の値を編集",exact:true});
    await pencil.click();
    const value=frame().getByRole("textbox",{name:"2 行 3 列のセル",exact:true});
    await value.waitFor();assert.equal(await value.inputValue(),"セル2・3");
    await value.fill("右セル");
    // Leave the first editor active: a physical hover/click on the next pencil
    // must commit that cell, without opening or replacing the whole table.
    const next=frame().getByRole("cell",{name:"セル2・2",exact:true});
    await next.hover();
    await next.getByRole("button",{name:"2 行 2 列の値を編集",exact:true}).click();
    const nextValue=frame().getByRole("textbox",{name:"2 行 2 列のセル",exact:true});
    await nextValue.waitFor();assert.equal(await nextValue.inputValue(),"セル2・2");
    await frame().getByRole("cell",{name:"右セル",exact:true}).waitFor();
    await nextValue.fill("中央セル");await nextValue.press("Enter");
    await frame().getByRole("cell",{name:"中央セル",exact:true}).waitFor();
    await page.screenshot({path:join(evidence,"inserted-table.png")});
    const [saved]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(temp,"inserted-copy.adoc");await saved.saveAs(copy);
    const expected=source.replace("LeftRight","Left\r\n\r\n"+table.replace("セル1・1","追加直後").replace("セル2・2 |セル2・3","中央セル |右セル")+"\r\n\r\nRight");
    assert.deepEqual(await readFile(copy),Buffer.from(expected));
    assert.deepEqual(await readFile(file),Buffer.from(source));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await action("ファイル","文書を閉じる");
    await pick("文書を開く",copy);
    await frame().getByText("中央セル",{exact:true}).waitFor();
    await frame().getByText("右セル",{exact:true}).waitFor();
    await page.screenshot({path:join(evidence,"insertion-reopened.png")});
    // Reopened parser-owned table: Escape keeps valid raw and restores its
    // last valid source if the closing delimiter is removed.
    const reopened=frame().getByRole("cell",{name:"追加直後",exact:true});
    await reopened.click({position:{x:8,y:8}});await raw.waitFor();
    const before=await raw.inputValue(),after=before.replace("追加直後","再開後");
    await raw.fill(after);await raw.press("Escape");
    const changed=frame().getByRole("cell",{name:"再開後",exact:true});await changed.waitFor();
    await changed.click({position:{x:8,y:8}});await raw.waitFor();assert.equal(await raw.inputValue(),after);
    await raw.fill(after.slice(0,-4));await raw.press("Escape");await changed.waitFor();
    const [again]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const finalCopy=join(temp,"raw-table-copy.adoc");await again.saveAs(finalCopy);
    assert.deepEqual(await readFile(finalCopy),Buffer.from(expected.replace("追加直後","再開後")));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await action("ファイル","文書を閉じる");await pick("文書を開く",finalCopy);
    await changed.waitFor();await frame().getByText("Neighbor",{exact:true}).waitFor();
    await action("ファイル","文書を閉じる");
    if(measure)console.log("INSERTION_TIMES "+JSON.stringify(times));
    console.log("PASS: actual editor insertion menus, caret, heading undo/redo, 2x3 table, exact-byte copy and reopen.");
}

// Delay the real frame handshake while exercising the actual document UI.
// This test also runs against the pre-migration application for comparison.
export async function verifyDelayedInsertions({page,frame,action,pick,evidence,temp}) {
    const labels=["表","画像","見出し","箇条書き","番号付きリスト","コードブロック","引用"];
    for(const [delay,mouse,early] of [[500,true,false],[2000,false,false],[500,false,true]]){
        const file=join(temp,"delayed-"+delay+"-"+early+".adoc"),source="\ufeff= 遅い接続\r\n\r\nLeftRight\r\n\r\nNeighbor\r\n";
        await writeFile(file,source);
        await page.evaluate(()=>{
            let held=null;
            function hold(e){
                if(e.data==='ascii-visual-ready'){
                    e.stopImmediatePropagation();held=e;globalThis.delayedReady=true;
                }
            }
            globalThis.delayedReady=false;
            window.addEventListener("message",hold,true);
            globalThis.releaseDelayed=()=>{
                window.removeEventListener("message",hold,true);
                if(held)window.dispatchEvent(new MessageEvent("message",{data:held.data,source:held.source}));
            };
        });
        await pick("文書を開く",file);
        const paragraph=frame().getByText("LeftRight",{exact:true}).last();
        await paragraph.click();
        const input=frame().locator("textarea:focus");
        await input.waitFor();
        await input.press("Home");
        for(let i=0;i<4;i++)await input.press("ArrowRight");
        if(mouse)await input.click({button:"right"});
        else await page.keyboard.press("Shift+F10");
        const menu=frame().locator("select:focus");
        await menu.waitFor();
        await page.waitForFunction(()=>globalThis.delayedReady);
        assert.deepEqual(await menu.locator("optgroup option").allTextContents(),labels.map(l=>l+"を挿入"));
        const previous=await menu.evaluate(el=>{
            globalThis.delayedMenu=el;
            globalThis.delayedConnected=false;
            window.addEventListener("message",e=>{
                if(e.source===parent&&(e.data==='ascii-visual-connect'||e.data?.type==='ascii-visual-connect'))globalThis.delayedConnected=true;
            });
            const field=el.closest(".live-block").querySelector("textarea");
            return {index:el.selectedIndex, start:field.selectionStart,end:field.selectionEnd};
        });
        if(!mouse)assert.equal(previous.start,4);
        if(early)await menu.selectOption("insert:heading");
        if(!early)await page.screenshot({path:join(evidence,"delayed-"+delay+"-before.png")});
        await new Promise(resolve=>setTimeout(resolve,delay));
        await page.evaluate(()=>globalThis.releaseDelayed());
        const block=frame().locator(".live-block").first();
        // Wait for the receiving frame, not merely for the host to post.
        await block.evaluate(()=>new Promise((resolve,reject)=>{
            const timer=setInterval(()=>{
                if(globalThis.delayedConnected){clearInterval(timer);clearTimeout(timeout);resolve();}
            },10);
            const timeout=setTimeout(()=>{clearInterval(timer);reject(Error("handshake did not arrive"));},3000);
        }));
        if(!early){
            assert.deepEqual(await menu.evaluate(el=>{
                const field=el.closest(".live-block").querySelector("textarea");
                return {same:el===globalThis.delayedMenu,index:el.selectedIndex,start:field.selectionStart,end:field.selectionEnd};
            }),{same:true,...previous});
            assert.deepEqual(await menu.locator("optgroup option").allTextContents(),labels.map(l=>l+"を挿入"));
            await page.screenshot({path:join(evidence,"delayed-"+delay+"-after.png")});
            await menu.selectOption("insert:heading");
        }
        const heading=frame().getByRole("heading",{name:"見出し",exact:true});
        // An insertion completed before connection may await its next edit to
        // render, as on the older app. Verify its source via save in that case.
        if(!early){
            await heading.waitFor();
            await page.keyboard.press("Control+z");
            assert.equal(await frame().locator("textarea:focus").inputValue(),"LeftRight");
            await page.keyboard.press("Control+y");await heading.waitFor();
        }
        const [saved]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const copy=join(temp,"delayed-copy-"+delay+"-"+early+".adoc");await saved.saveAs(copy);
        const text="LeftRight",left=text.slice(0,previous.start),right=text.slice(previous.end);
        const expected=source.replace(text,[left,"== 見出し",right].filter(Boolean).join("\r\n\r\n"));
        assert.deepEqual(await readFile(copy),Buffer.from(expected));
        assert.deepEqual(await readFile(file),Buffer.from(source));
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        console.log("PASS: delayed frame ("+delay+"ms, "+(mouse?"right-click":early?"early insertion":"Shift+F10")+") preserves menu/selection and original bytes.");
    }
}
