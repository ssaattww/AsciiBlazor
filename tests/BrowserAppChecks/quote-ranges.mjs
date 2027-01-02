import assert from "node:assert/strict";
import { assertInlineField } from "./click-owners.mjs";
import { mkdir, writeFile, readFile } from "node:fs/promises";
import { join } from "node:path";

export async function verifyQuoteRanges({page,frame,action,pick,evidence,temp,measure=false}) {
    const dir=join(temp,"parsed-ranges");
    await mkdir(dir,{recursive:true});
    const file=join(dir,"ranges.adoc"), asset=join(dir,"Reading.cs");
    const code="// tag::first[]\nFIRST-ONLY\n// end::first[]\n// tag::second[]\nSECOND-ONLY\n// end::second[]\nNEVER-SHOW\n";
    const directive=attrs=>"include::Reading.cs["+attrs+"]";
    const source="\ufeff= 引用範囲\r\n:custom: 固有属性\r\n:docinfo: shared\r\n\r\n[source,text]\n----\r\n"+directive("lines=2")+ "\n----\r\n\r\nNeighbor {custom}\n";
    await writeFile(file,source);await writeFile(asset,code);
    await writeFile(join(dir,"docinfo.html"),"<style>pre,code{color:#ebf4fb;background-color:#243044}</style>");
    await pick("フォルダを開く",dir);
    await page.getByRole("button",{name:"ranges.adoc",exact:true}).click();
    const rendered=frame().locator("pre code").first(), editor=frame().getByRole("textbox",{name:"要素の AsciiDoc 構文"});
    const shown=async expected=>{
        await rendered.waitFor();
        await frame().getByText(expected,{exact:true}).first().waitFor();
        assert.equal(await rendered.textContent(),expected);
        assert(!(await frame().locator("body").innerText()).includes("NEVER-SHOW"));
    };
    const select=async attrs=>{
        await frame().getByRole("button",{name:"引用元・範囲を変更"}).click();
        await editor.waitFor();
        // Choose a caret in the directive-only editor before changing it.
        await editor.press("Home");
        assert.equal(await editor.inputValue(),directive(attrs));
    };
    const set=async(before,after,expected)=>{
        await select(before);
        const start=performance.now();
        await editor.fill(directive(after));
        await editor.press("Escape");
        await shown(expected);
        return performance.now()-start;
    };
    async function saveAndReopen(name,expected){
        const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","編集した文書のコピーをダウンロード")]);
        const path=join(dir,name);await download.saveAs(path);
        assert.deepEqual(await readFile(path),Buffer.from(expected));
        assert.deepEqual(await readFile(file),Buffer.from(source));
        assert.deepEqual(await readFile(asset),Buffer.from(code));
        await page.getByRole("button",{name:"コピーを取得できたことを確認",exact:true}).click();
        await action("ファイル","文書を閉じる");
        await pick("フォルダを開く",dir);
        await page.getByRole("button",{name,exact:true}).click();
    }
    const missing="［Reading.cs: lines、tag、tags のいずれか一つで引用範囲を指定してください。］";
    await shown("FIRST-ONLY");
    await page.screenshot({path:join(evidence,"quote-ranges-original.png")});
    const sourceEditor=page.getByRole("textbox",{name:"属性を含む要素の AsciiDoc 構文"});
    // Excerpt colors belong to the document; the application owns the active input.
    const quoteColors=()=>rendered.evaluate(el=>[getComputedStyle(el).color,getComputedStyle(el).backgroundColor]);
    const textColors=["rgb(235, 244, 251)","rgb(36, 48, 68)"];
    const initialScheme=await page.evaluate(()=>matchMedia("(prefers-color-scheme: dark)").matches?"dark":"light");
    try {
        const fills=[];
        for(const scheme of ["light","dark"]){
            await page.emulateMedia({colorScheme:scheme});
            assert.deepEqual(await quoteColors(),textColors);
            await rendered.click();await sourceEditor.waitFor();
            const rawFill=await assertInlineField(sourceEditor);
            await page.screenshot({path:join(evidence,"quote-"+scheme+"-source.png")});
            await sourceEditor.press("Escape");await sourceEditor.waitFor({state:"hidden"});await shown("FIRST-ONLY");
            await select("lines=2");
            const rangeFill=await assertInlineField(editor);
            assert.deepEqual(await quoteColors(),textColors);
            await page.screenshot({path:join(evidence,"quote-"+scheme+"-range.png")});
            await editor.press("Escape");await editor.waitFor({state:"hidden"});await shown("FIRST-ONLY");
            assert.deepEqual(await quoteColors(),textColors);
            await page.screenshot({path:join(evidence,"quote-"+scheme+"-closed.png")});
            fills.push([rawFill,rangeFill]);
        }
        assert(fills[0].every((fill,i)=>fill!==fills[1][i]),"Both fields follow the preferred color scheme");
    } finally { await page.emulateMedia({colorScheme:initialScheme}); }
    await select("lines=2");
    const excerpt=frame().getByRole("group",{name:"引用内容（読み取り専用）"});
    await excerpt.click();
    assert.equal(await editor.inputValue(),directive("lines=2"));
    assert(await excerpt.isVisible() && !await sourceEditor.isVisible());
    // Send to the element that actually received the pointer, without refocusing the editor.
    await page.keyboard.press("Escape");
    await editor.waitFor({state:"hidden"});
    await shown("FIRST-ONLY");
    assert(!await sourceEditor.isVisible());
    await rendered.click();
    await sourceEditor.waitFor();
    assert.equal(await sourceEditor.inputValue(),"[source,text]\n----\n"+directive("lines=2")+"\n----");
    await page.screenshot({path:join(evidence,"quote-block-source.png")});
    await sourceEditor.fill("[source,text]\n----\n"+directive("tag=second")+"\n----");
    await sourceEditor.press("Escape");await sourceEditor.waitFor({state:"hidden"});
    await shown("SECOND-ONLY");
    await saveAndReopen("from-block.adoc",source.replace("lines=2","tag=second"));
    await shown("SECOND-ONLY");await page.screenshot({path:join(evidence,"quote-block-reopened.png")});
    await set("tag=second","tags=first;second","FIRST-ONLY\nSECOND-ONLY");
    await set("tags=first;second","lines=2,tag=second",missing);
    await page.screenshot({path:join(evidence,"quote-ranges-conflict.png")});
    await set("lines=2,tag=second","",missing);
    await set("","lines=","［Reading.cs: 行範囲  を表示できません（全7行）。］");
    await set("lines=","tag=first","FIRST-ONLY");
    await select("tag=first");
    await editor.press("Control+z");
    await editor.press("Escape");
    await shown("［Reading.cs: 行範囲  を表示できません（全7行）。］");
    await select("lines=");
    await editor.press("Control+y");
    await editor.press("Escape");
    await shown("FIRST-ONLY");
    await page.screenshot({path:join(evidence,"quote-ranges-undo-redo.png")});
    if(measure) {
        const times=[];
        for(let i=0;i<34;i++){
            const before=i%2?"tag=second":"tag=first";
            const after=i%2?"tag=first":"tag=second";
            const duration=await set(before,after,i%2?"FIRST-ONLY":"SECOND-ONLY");
            if(i>=4)times.push(duration);
        }
        console.log("QUOTE_RANGE_TIMES "+JSON.stringify(times));
    }
    assert.equal(await readFile(file,"utf8"),source);
    await saveAndReopen("saved.adoc",source.replace("lines=2","tag=first"));
    assert.deepEqual(await readFile(join(dir,"from-block.adoc")),Buffer.from(source.replace("lines=2","tag=second")));
    await shown("FIRST-ONLY");
    const [html]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const htmlPath=join(evidence,"quote-ranges-reopened.html");await html.saveAs(htmlPath);
    const body=await readFile(htmlPath,"utf8");
    assert(body.includes("FIRST-ONLY")&&body.includes("Neighbor 固有属性")&&!body.includes("SECOND-ONLY")&&!body.includes("NEVER-SHOW"));
    assert(!body.includes("textarea.live-input") && !body.includes("element-metadata-editor"),"Export contains document styling only");
    assert.equal(await readFile(asset,"utf8"),code);
    await page.screenshot({path:join(evidence,"quote-ranges-reopened.png")});
    await action("ファイル","文書を閉じる");
    console.log("PASS: actual browser quote line/tag/tags, conflict/missing/empty, Undo/Redo, byte-exact copy/reopen, HTML and source unchanged.");
}
