// 同梱版のJS APIをそのまま呼ぶ。比較、集計、採否の規則はC#側に置く。
import {load} from '../../src/AsciiBlazor/wwwroot/vendor/asciidoctor-4.4.0/index.js';
import {performance} from 'node:perf_hooks';
const chunks = [];
for await (const chunk of process.stdin) chunks.push(chunk);
const {cases, asset} = JSON.parse(chunks.join(''));
const assetUrl = 'https://fixture.invalid/assets/Reading.cs';
globalThis.fetch = async url => {
    if (String(url) !== assetUrl) throw new Error('評価用の引用元以外は取得できません');
    return new Response(asset);
};
const options = {safe:'safe', standalone:false, sourcemap:true, base_dir:'https://fixture.invalid/',
    attributes:{'allow-uri-read':''}};
const results = [];
for (const item of cases) {
    const render = async () => (await load(item.source, options)).convert();
    const doc = await load(item.source, options);
    const html = await doc.convert();
    const samples = [];
    if (item.measure) {
        for (let i = 0; i < 10; i++) await render();
        for (let i = 0; i < 50; i++) {
            const start = performance.now();
            const output = await render();
            samples.push(performance.now() - start);
            if (output !== html) throw new Error('反復で変換結果が変化しました');
        }
    }
    const paragraphLines = [];
    function visit(block) {
        if (block.getContext?.() === 'paragraph') paragraphLines.push(block.getLineNumber());
        for (const child of block.getBlocks?.() ?? []) visit(child);
    }
    if (item.positions) visit(doc);
    results.push({name:item.name, html, samples, paragraphLines});
}
process.stdout.write(JSON.stringify(results));
