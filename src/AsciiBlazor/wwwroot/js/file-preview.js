import { convert } from '../vendor/asciidoctor-4.4.0/index.js';

// 許可するのは文書の構造だけ。URL、イベント、スタイル等の入力属性はコピーしない。
const elements = new Set(('h1 h2 h3 h4 h5 h6 p div span strong b em i del mark sub sup ' +
    'ul ol li dl dt dd table colgroup col caption thead tbody tfoot tr th td blockquote cite pre code kbd ' +
    'samp var bdi br hr small abbr details summary figure figcaption').split(' '));
const discarded = new Set('script style template head base meta link noscript'.split(' '));
const css = 'body{font:1rem/1.5 system-ui,sans-serif;color:#233347;overflow-wrap:anywhere}' +
    'pre{background:#f1f4f8;padding:.6rem;overflow:auto}table{border-collapse:collapse}' +
    'th,td{border:1px solid #aab7c7;padding:.25rem .6rem}li p,td p{margin:0}';
const policy = "default-src 'none'; base-uri 'none'; form-action 'none'; style-src 'unsafe-inline'";

function copyStructure(input, output) {
    for (const node of input.childNodes) {
        if (node.nodeType === Node.TEXT_NODE) {
            output.append(document.createTextNode(node.data));
            continue;
        }
        if (node.nodeType !== Node.ELEMENT_NODE) continue;
        const tag = node.localName;
        if (node.namespaceURI !== 'http://www.w3.org/1999/xhtml' || discarded.has(tag)) continue;
        if (tag === 'img') {
            output.append(document.createTextNode('［画像は後続対応: ' + (node.getAttribute('alt') || '画像') + '］'));
        } else if (tag === 'a') {
            copyStructure(node, output);
            output.append(document.createTextNode('［参照先の読み込みは後続対応］'));
        } else if (elements.has(tag)) {
            const element = document.createElement(tag);
            // 表の結合は数値に限定する。入力属性の名前・文字列は出力に渡さない。
            if (tag === 'td' || tag === 'th') {
                element.colSpan = node.colSpan;
                element.rowSpan = node.rowSpan;
            } else if (tag === "ol") {
                // 開始番号、番号の書式と逆順指定だけを保持する。
                if (node.hasAttribute("start")) element.start = node.start;
                if (["1", "a", "A", "i", "I"].includes(node.type)) element.type = node.type;
                if (node.reversed) element.reversed = true;
            }
            copyStructure(node, element);
            output.append(element);
        } else {
            output.append(document.createTextNode('［未対応の要素］'));
        }
    }
}

export async function convertDocument(source) {
    const html = await convert(source, { safe: 'secure', standalone: false, attributes: { showtitle: '' } });
    // template は非活性。取得したノードをライブ文書へ移さず、許可した要素を新規作成する。
    const input = document.createElement('template');
    input.innerHTML = html;
    const clean = document.createElement('div');
    copyStructure(input.content, clean);
    return '<!doctype html><html lang="ja"><head><meta charset="utf-8">' +
        '<meta http-equiv="Content-Security-Policy" content="' + policy + '"><style>' + css +
        '</style></head><body>' + clean.innerHTML + '</body></html>';
}
