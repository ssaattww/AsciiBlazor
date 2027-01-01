// 公式エディターのローカル再現試験。ネットワークへは転送せず、指定ディレクトリからのみ応答する。
import assert from "node:assert/strict";
import { readFile, writeFile, mkdir } from "node:fs/promises";
import path from "node:path";
import { chromium } from "playwright-core";

const [webRoot, svgPath, evidenceDir] = process.argv.slice(2);
if (!webRoot || !svgPath || !evidenceDir) throw Error("usage: drawio-embed.mjs <webapp> <Duck fixture.svg> <output>");
const root = path.resolve(webRoot), input = await readFile(svgPath, "utf8");
await mkdir(evidenceDir, { recursive: true });
const host = "https://asciiblazor.localhost", editor = "https://drawio.localhost";
const external = [], local = new Set();
const mime = { html: "text/html", js: "application/javascript", css: "text/css", txt: "text/plain",
    svg: "image/svg+xml", png: "image/png", gif: "image/gif", xml: "application/xml", woff2: "font/woff2", json: "application/json" };
const browser = await chromium.launch({ executablePath: process.env.CHROMIUM, args: ["--disable-dev-shm-usage"] });
try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 950 }, serviceWorkers: "block" });
    await context.route("**/*", async route => {
        const url = new URL(route.request().url());
        if (url.href === host + "/") {
            const src = editor + "/index.html?embed=1&proto=json&offline=1&stealth=1&local=1&spin=1&ui=kennedy&lang=ja&noSaveBtn=1";
            return route.fulfill({ contentType: "text/html", body: '<meta charset=utf-8><iframe title="図を編集" style="width:100%;height:94vh" src="' + src + '"></iframe>' });
        }
        if (url.origin !== editor) { external.push(url.href); return route.abort(); }
        const file = path.resolve(root, "." + decodeURIComponent(url.pathname));
        if (!file.startsWith(root + path.sep)) return route.abort();
        local.add(url.pathname);
        return route.fulfill({ path: file, contentType: mime[path.extname(file).slice(1)] || "application/octet-stream" });
    });
    const page = await context.newPage();
    await page.addInitScript(({ editor, input }) => {
        if (window.top !== window) return;
        window.input = input; window.events = [];
        window.addEventListener("message", event => {
            if (event.origin !== editor || event.source !== document.querySelector("iframe")?.contentWindow) return;
            let message;
            try { message = JSON.parse(event.data); } catch { return; }
            window.events.push(message.event);
            const send = body => event.source.postMessage(JSON.stringify(body), editor);
            if (message.event === "init") {
                const svg = new DOMParser().parseFromString(window.input, "image/svg+xml");
                send({ action: "load", xml: svg.documentElement.getAttribute("content") });
            }
            if (message.event === "save") send({ action: "export", format: "xmlsvg", xml: message.xml, embedImages: false });
            if (message.event === "export") window.encoded = message.data;
        });
    }, { editor, input });
    await page.goto(host);
    const frame = page.frameLocator("iframe");
    await frame.getByText("ブラウザー", { exact: true }).last().dblclick();
    await page.keyboard.press("Control+a");
    await page.keyboard.insertText("動作確認ブラウザー");
    await page.keyboard.press("F2");
    await page.keyboard.press("Control+s");
    await page.waitForFunction(() => typeof window.encoded === "string");
    const encoded = await page.evaluate(() => window.encoded);
    const prefix = "data:image/svg+xml;base64,";
    assert.ok(encoded.startsWith(prefix));
    const result = Buffer.from(encoded.slice(prefix.length), "base64");
    await writeFile(path.join(evidenceDir, "edited.dio.svg"), result);
    await page.evaluate(svg => {
        window.input = svg;
        const frame = document.querySelector("iframe"); frame.src = frame.src;
    }, result.toString());
    await page.waitForFunction(() => window.events.filter(x => x === "load").length === 2);
    await frame.getByText("動作確認ブラウザー", { exact: true }).last().waitFor();
    await page.screenshot({ path: path.join(evidenceDir, "reopened.png") });
    assert.deepEqual(external, []);
    console.log(JSON.stringify({ events: await page.evaluate(() => window.events), external, local: [...local] }, null, 2));
} finally { await browser.close(); }
