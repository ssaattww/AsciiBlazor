import assert from "node:assert/strict";
import { join } from "node:path";
import { pathToFileURL } from "node:url";

export async function verifyAdmonitions({page,frame,action,evidence,browser}) {
    const kinds=["note","tip","important","warning","caution"];
    const mask=async(label)=>label.evaluate(el=>getComputedStyle(el,"::before").maskImage);
    const observed=new Set();
    for(const kind of kinds) {
        const label=frame().locator("td.admonition-"+kind).first();
        assert.equal((await label.innerText()).trim().toLowerCase(),kind);
        const image=await mask(label);
        assert.match(image,/data:image\/svg\+xml;base64,/); observed.add(image);
        const phrase=label.locator("xpath=following-sibling::td[1]");
        const text=(await phrase.innerText()).trim();
        await phrase.getByText(text,{exact:true}).first().click();
        const editor=frame().locator("textarea:focus").first();
        assert.equal(await editor.inputValue(),text);
        await editor.press("End"); await editor.fill(text+"追記"); assert.equal(await editor.inputValue(),text+"追記"); await editor.press("Enter");
        console.log("admonition edit",kind,await phrase.innerText());
        await phrase.getByText(text+"追記",{exact:true}).first().waitFor();
    }
    assert.equal(observed.size,5);
    await frame().locator("td.admonition-tip").first().scrollIntoViewIfNeeded();
    await page.screenshot({path:join(evidence,"admonition-icons.png")});
    const [download]=await Promise.all([page.waitForEvent("download"),action("ファイル","HTML をダウンロード")]);
    const file=join(evidence,"catalog-appearance.html");
    await download.saveAs(file);
    const offline=await browser.newContext({offline:true});
    try {
        const tab=await offline.newPage();
        await tab.goto(pathToFileURL(file).href);
        for(const kind of kinds){
            const label=tab.locator("td.admonition-"+kind).first();
            assert(observed.has(await mask(label)));
            assert((await label.locator("xpath=following-sibling::td[1]").innerText()).trim().endsWith("追記"));
        }
    } finally { await offline.close(); }
    page.once("dialog",d=>d.accept());
    await action("ファイル","文書を閉じる");
    await page.getByRole("status").filter({hasText:"文書を閉じました"}).waitFor();
    console.log("PASS: five catalog admonitions keep labels and direct edits; offline HTML uses five distinct embedded icons");
}
