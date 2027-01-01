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
    const form=frame().locator(".insert-table");
    await form.getByRole("spinbutton").nth(0).fill("2");
    await form.getByRole("spinbutton").nth(1).fill("3");
    await form.getByRole("button",{name:"表を挿入",exact:true}).click();
    await frame().getByText("セル2・3",{exact:true}).waitFor();
    await page.screenshot({path:join(evidence,"inserted-table.png")});
    const [saved]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    const copy=join(temp,"inserted-copy.adoc");await saved.saveAs(copy);
    const table='[cols="1,1,1"]\r\n|===\r\n|セル1・1 |セル1・2 |セル1・3\r\n|セル2・1 |セル2・2 |セル2・3\r\n|===';
    const expected=source.replace("LeftRight","Left\r\n\r\n"+table+"\r\n\r\nRight");
    assert.deepEqual(await readFile(copy),Buffer.from(expected));
    assert.deepEqual(await readFile(file),Buffer.from(source));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await action("ファイル","文書を閉じる");
    await pick("文書を開く",copy);
    await frame().getByText("セル2・3",{exact:true}).waitFor();
    await page.screenshot({path:join(evidence,"insertion-reopened.png")});
    await action("ファイル","文書を閉じる");
    if(measure)console.log("INSERTION_TIMES "+JSON.stringify(times));
    console.log("PASS: actual editor insertion menus, caret, heading undo/redo, 2x3 table, exact-byte copy and reopen.");
}
