import assert from "node:assert/strict";
import {readFile,writeFile} from "node:fs/promises";
import {join} from "node:path";

export async function assertInlineField(locator){
    const state=await locator.evaluate(el=>{
        const s=getComputedStyle(el);
        const edge=(s.outlineStyle==="solid" && parseFloat(s.outlineWidth)>=2) ||
            (s.borderLeftStyle==="solid" && parseFloat(s.borderLeftWidth)>=2);
        return {edge,text:s.color,fill:s.backgroundColor};
    });
    assert(state.edge && state.text!==state.fill && state.fill!=="rgba(0, 0, 0, 0)","Inline input needs a visible edge and legible text");
    return state.fill;
}

// Tables from the parser and newly mapped table slots use two inline hosts.
export async function onlyTableSource(page,frame,expected){
    const candidates=[page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文",exact:true}),
        frame().getByRole("textbox",{name:"要素の AsciiDoc 構文",exact:true})];
    const input=await Promise.any(candidates.map(async field=>{await field.waitFor();return field;}));
    assert.equal((await Promise.all(candidates.map(field=>field.isVisible()))).filter(Boolean).length,1,
        "One inline source editor should own the clicked table");
    assert.equal(await input.inputValue(),expected);
    return input;
}

// Use the catalog that a person opens, not a duplicate of its source in the test.
export async function verifyCatalogClicks({page,frame,evidence,catalog}){
    const source=await readFile(join(catalog,"element-catalog.adoc"),"utf8");
    const blocks=source.replaceAll("\r\n","\n").split(/\n\n/);
    for(const [tag,display,table] of [
        ["NOTE: 観測前",frame().getByText("観測前に零点を確認します。",{exact:true})],
        ["TIP: 視点",frame().getByText("視点を固定すると読み取りやすくなります。",{exact:true})],
        [" インデントによる",frame().getByText("インデントによるリテラル段落",{exact:true})],
        [".ローカル引用（",frame().getByText(/public record Reading/).first()],
        [".観測窓\n",frame().locator("img[alt='四角い観測窓']").first()],
        [".観測結果\n",frame().getByText("八度",{exact:true}).first(),true],
        [".結合セル\n",frame().getByText("両方の列",{exact:true}),true],
        ["[format=csv,options=header]",frame().getByText("良好",{exact:true}),true]
    ]){
        const matches=blocks.filter(b=>b.startsWith(tag));assert.equal(matches.length,1,tag);
        await display.click({position:{x:10,y:10}});
        const input=table?await onlyTableSource(page,frame,matches[0]):
            page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文",exact:true});
        await input.waitFor();assert.equal(await input.inputValue(),matches[0],tag);
        await assertInlineField(input);
        await input.press("Escape");await input.waitFor({state:"hidden"});
        console.log("PASS catalog click:",tag.trim().split("\n")[0]);
    }
    const cell=frame().getByRole("cell",{name:"八度",exact:true}).first();
    await cell.hover();
    const pencil=cell.getByRole("button",{name:/列の値を編集$/});
    await pencil.waitFor();await page.screenshot({path:join(evidence,"catalog-cell-pencil.png")});
    await pencil.click();
    const value=frame().getByRole("textbox",{name:/行 .* 列のセル$/});
    await value.waitFor();assert.equal(await value.inputValue(),"八度");await assertInlineField(value);await value.press("Enter");
    console.log("PASS: catalog local quote, image, ordinary/spanning/CSV table clicks preserve complete author source; explicit pencil edits just one value.");
}

export async function verifyTableOwner({page,frame,action,pick,evidence,temp}){
    const lines=['[#weather.custom]','// 注記','.観測','[cols="1,1"]','|===','|朝 |八度','|昼 |十二度','|==='];
    const block=lines.join("\n"),original="\ufeff= 記録\r\n\r\n隣の前。\n\n"+lines.join("\r\n")+"\n\n隣の後。\r\n\r\nNOTE: 零点を確認。\n\n  字下げを保つ。\r\n";
    const file=join(temp,"weather.adoc"),saved=join(temp,"weather-saved.adoc");
    await writeFile(file,original);await pick("文書を開く",file);
    const value=txt=>frame().getByText(txt,{exact:true});
    const open=async(txt,expected)=>{
        await value(txt).click({position:{x:10,y:10}});
        const input=page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文",exact:true});
        await input.waitFor();assert.equal(await input.inputValue(),expected);
        return input;
    };
    const input=await open("八度",block);await input.fill(block.replace("八度","九度"));await input.press("Escape");
    await value("九度").waitFor();await value("十二度").waitFor();await value("隣の前。").waitFor();await value("隣の後。").waitFor();
    // A missing close would otherwise consume the following paragraphs in the table.
    const valid=block.replace("八度","九度");
    const invalid=await open("九度",valid);await invalid.fill(valid.slice(0,-4));await invalid.press("Escape");
    await invalid.waitFor({state:"hidden"});await value("九度").waitFor();await value("隣の後。").waitFor();
    const restored=await open("九度",valid);await restored.press("Escape");
    const note=await open("零点を確認。","NOTE: 零点を確認。");
    await note.fill("TIP: 零点を確認。");await note.press("Escape");
    await frame().locator("td.admonition-tip + td").getByText("零点を確認。",{exact:true}).waitFor();
    const literal=await open("字下げを保つ。","  字下げを保つ。");await literal.press("Escape");
    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
    await download.saveAs(saved);assert.deepEqual(await readFile(saved),Buffer.from(original.replace("八度","九度").replace("NOTE:","TIP:")));
    assert.deepEqual(await readFile(file),Buffer.from(original));
    await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
    await action("ファイル","文書を閉じる");await pick("文書を開く",saved);
    await frame().locator("td.admonition-tip + td").getByText("零点を確認。",{exact:true}).waitFor();
    const again=await open("九度",block.replace("八度","九度"));
    await page.screenshot({path:join(evidence,"table-attributes-reopened.png")});await again.press("Escape");
    await action("ファイル","文書を閉じる");
    console.log("PASS: clicking the table's value retains its custom ID/role, comment, caption and columns; exact-byte save/reopen and neighbors checked.");
}
