import assert from 'node:assert/strict';
import {readFile} from 'node:fs/promises';
import {join} from 'node:path';

export async function verifyDrawioShare({page, action, frame, browser, selected, evidence, temp}){
    await page.getByRole('button',{name:'drawio.adoc',exact:true}).click();
    const img=frame().getByRole('img',{name:'温度の作図例'});
    await img.waitFor();
    await img.evaluate(im=>im.decode());
    await page.screenshot({path:join(evidence,'drawio-wasm-document.png')});
    const [download]=await Promise.all([page.waitForEvent('download'),action('ファイル','HTML をダウンロード')]);
    const output=join(temp,'drawio-shared.html');await download.saveAs(output);assert.equal(await download.failure(),null);
    const html=await readFile(output,'utf8');
    const original=await readFile(join(selected,'assets','drawio-pages.drawio.svg'));
    const context=await browser.newContext({offline:true,viewport:{width:860,height:500},colorScheme:'light'});
    const opened=await context.newPage();
    try{
        await opened.setContent(html);
        const shared=opened.getByRole('img',{name:'温度の作図例'});
        await shared.evaluate(im=>im.decode());
        const data=await shared.getAttribute('src');assert.match(data,/^data:image\/svg\+xml;base64,/);
        const xml=Buffer.from(data.split(',')[1],'base64').toString();
        assert.match(xml,/温度の図/);assert.match(xml,/foreignObject/);assert.doesNotMatch(xml,/mxfile|PRIVATE-PAGE-8730|<metadata|\scontent="/);
        assert.match(original.toString(),/mxfile/);
        await opened.screenshot({path:join(evidence,'drawio-offline-html.png')});
        // Identical viewports and element bounds: compare the pixels of the figure,
        // not the app chrome or generated XML (which intentionally differ).
        async function raster(src){
            await opened.setContent('<style>body{margin:0;background:white}img{display:block}</style><img alt="figure">');
            const el=opened.getByRole('img',{name:'figure'});
            await el.evaluate((im,uri)=>{im.src=uri;return im.decode();},src);
            return await el.screenshot();
        }
        assert.deepEqual(await raster(data),await raster('data:image/svg+xml;base64,'+original.toString('base64')));
        console.log('PASS: WASM displayed the local editable SVG; downloaded offline HTML matches its pixels and excludes the model and second page.');
    }finally{await context.close();}
}
