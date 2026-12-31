import { convert, Html5Converter } from '../vendor/asciidoctor-4.4.0/index.js';
import { createQuoteSlots } from './quote-slots.js';
import { tableSignature } from './table-grid.js';
import { visualMapping, editableDocument } from './visual-document.js';

// 許可するのは文書の構造だけ。URL、イベント、スタイル等の入力属性はコピーしない。
const elements = new Set(('h1 h2 h3 h4 h5 h6 p div span strong b em i del mark sub sup ' +
    'ul ol li dl dt dd table colgroup col caption thead tbody tfoot tr th td blockquote cite pre code kbd ' +
    'samp var bdi br hr small abbr details summary figure figcaption').split(' '));
const discarded = new Set('script style template head base meta link noscript'.split(' '));
const css = 'body{font:1rem/1.5 system-ui,sans-serif;color:#233347;overflow-wrap:anywhere}' +
    '.code-mark{background:#fff0a8;color:inherit}.code-mark:empty::before{content:"";display:inline-block;width:.75ch;height:.85em;background:#fff0a8}' +
    '.tok-keyword,.tok-directive{color:#6336a0}.tok-string{color:#94350e}.tok-number{color:#145a94}.tok-comment{color:#35623b}' +
    'mark.underline,span.underline{text-decoration:underline;background:transparent;color:inherit}mark.line-through,span.line-through{text-decoration:line-through;background:transparent;color:inherit}' +
    'pre{background:#f1f4f8;padding:.6rem;overflow:auto}table{border-collapse:collapse}' +
    'th,td{border:1px solid #aab7c7;padding:.25rem .6rem}li p,td p{margin:0}img{max-width:100%}';
const policy = "default-src 'none'; base-uri 'none'; form-action 'none'; style-src 'unsafe-inline'; img-src data:";

const localImageData = /^data:image\/(?:svg\+xml|png|jpeg);base64,/;

async function decodeImage(data) {
    const image = new Image();
    image.src = data;
    await image.decode();
    return image;
}

export async function canDisplayImage(data) {
    if (!localImageData.test(data)) return false;
    try {
        const image = await decodeImage(data);
        return image.naturalWidth > 0 && image.naturalHeight > 0;
    } catch { return false; }
}

function copyStructure(input, output, images, mapping, code) {
    for (const node of input.childNodes) {
        if (node.nodeType === Node.TEXT_NODE) {
            output.append(document.createTextNode(node.data));
            continue;
        }
        if (node.nodeType !== Node.ELEMENT_NODE) continue;
        const tag = node.localName;
        if (node.namespaceURI !== 'http://www.w3.org/1999/xhtml' || discarded.has(tag)) continue;
        if (tag === 'img') {
            const alt = node.getAttribute('alt') || '画像';
            const placeholder = document.createElement('span');
            output.append(placeholder);
            if (images.length < 128) {
                images.push({ placeholder, alt, target: node.getAttribute('src') || '',
                    width: node.getAttribute('width'), height: node.getAttribute('height') });
            } else {
                placeholder.textContent = '［' + alt + ': 文書内の画像数が上限（128件）を超えています。］';
            }
        } else if (tag === 'a') {
            copyStructure(node, output, images, mapping, code);
            output.append(document.createTextNode('［参照先の読み込みは後続対応］'));
        } else if (elements.has(tag)) {
            const element = document.createElement(tag);
            // Only the two built-in text roles are presentational; never copy arbitrary author classes.
            if(tag==='mark'||tag==='span')for(const role of ['underline','line-through'])
                if(node.classList.contains(role))element.classList.add(role);
            if (tag === "code" && node.hasAttribute(code.key))
                code.set(element, code.formats[Number(node.getAttribute(code.key))]);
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
            copyStructure(node, element, images, mapping, code);
            mapping?.remember(node, element);
            output.append(element);
        } else {
            output.append(document.createTextNode('［未対応の要素］'));
        }
    }
}

// The managed markup contains only token/line spans. Project those spans onto
// the existing text nodes so AsciiDoc callouts and other inline elements survive.
function applyCodeColors(node, html) {
    const tpl=document.createElement('template');tpl.innerHTML=html;
    if(tpl.content.textContent!==node.textContent)return false;
    if(!node.childElementCount){node.replaceChildren(tpl.content);return true;}
    const leaves=[];
    const walker=document.createTreeWalker(tpl.content,NodeFilter.SHOW_ELEMENT|NodeFilter.SHOW_TEXT);
    while(walker.nextNode()){
        const item=walker.currentNode;
        if(item.nodeType===Node.TEXT_NODE || !item.childNodes.length)leaves.push(item);
    }
    const original=document.createTreeWalker(node,NodeFilter.SHOW_TEXT), replacements=[];
    let i=0,offset=0;
    function append(fragment,leaf,text){
        let piece=leaf.nodeType===Node.TEXT_NODE?document.createTextNode(text):leaf.cloneNode(false);
        for(let parent=leaf.parentNode;parent!==tpl.content;parent=parent.parentNode){
            const wrapper=parent.cloneNode(false);wrapper.append(piece);piece=wrapper;
        }
        fragment.append(piece);
    }
    while(original.nextNode()){
        const text=original.currentNode,fragment=document.createDocumentFragment();
        let remaining=text.length;
        while(i<leaves.length && (remaining>0 || !leaves[i].textContent.length)){
            const leaf=leaves[i], value=leaf.textContent;
            const size=Math.min(remaining,value.length-offset);
            append(fragment,leaf,value.slice(offset,offset+size));
            remaining-=size;offset+=size;
            if(offset===value.length){i++;offset=0;}
        }
        if(remaining)return false;
        replacements.push([text,fragment]);
    }
    if(i!==leaves.length)return false;
    for(const [text,fragment] of replacements)text.replaceWith(fragment);
    return true;
}

// Supply scalar substitutions actually referenced in this fragment. Never use
// document attributes to override conversion mode, file/URI permissions or paths.
function fragmentAttributes(source,context){
    const reserved=new Set(['allow-uri-read','docfile','docdir','docname','docfilesuffix','max-include-depth','backend','doctype',
        'safe-mode-name','safe-mode-level','safe-mode-secure','outdir','outfile','outfilesuffix','showtitle','imagesdir','attribute-missing',
        'attribute-undefined','linkcss','stylesheet','stylesdir','webfonts','data-uri','docinfo','docinfodir','source-highlighter','constructor','prototype']);
    const attrs={};
    for(const [,key] of source.matchAll(/\{([a-z0-9][a-z0-9_-]*)\}/gi)){
        const name=key.toLowerCase();
        if(!reserved.has(name)&&context&&Object.hasOwn(context,name)&&typeof context[name]==='string')attrs[name]=context[name];
    }
    return attrs;
}
export async function prepareDocument(source, visual = false, live = false, imagesDir = '', context=null) {
    const quoteSlots = createQuoteSlots();
    const mapping = visual ? visualMapping(source, live, quoteSlots.localLine) : null;
    // Keep parser metadata separate from document markup. Only the active converter can issue a key.
    const key='data-src-'+crypto.randomUUID(), formats=[];
    class ListingMetadata extends (mapping?.converter ?? Html5Converter) {
        async convert_listing(node) {
            const html=await super.convert_listing(node);
            if(node.style!=='source') return html;
            const id=formats.push({language:node.getAttribute('language')??null,highlight:node.getAttribute('highlight')??null,start:node.getAttribute('start')??null})-1;
            return html.replace(/<pre\b([^>]*)><code\b/,m=>m+' '+key+'="'+id+'"');
        }
    }
    const html = await convert(source, { converter: ListingMetadata, ...(mapping && { sourcemap: true }), extension_registry: quoteSlots.registry, safe: 'secure', standalone: false, attributes: { ...fragmentAttributes(source,context), showtitle: '', ...(imagesDir && {imagesdir:imagesDir}) } });
    // template は非活性。取得したノードをライブ文書へ移さず、許可した要素を新規作成する。
    const input = document.createElement('template');
    input.innerHTML = html;
    const clean = document.createElement('div');
    const images = [];
    const code = Object.assign(new Map(), {key,formats});
    copyStructure(input.content, clean, images, mapping, code);
    const quotes = quoteSlots.bind(clean);
    return {
        editable: (syntax = false) => editableDocument(clean, css, policy, mapping, syntax),
        listItems: () => mapping.listItems(),
        imageTargets: () => images.map(image => image.target),
        quoteTargets: () => quotes.requests,
        codeListings(quoteResults, quoteHints=[]) {
            quotes.fill(quoteResults);
            return Array.from(code, ([node, format]) => ({ text:node.textContent, ...format, ...quotes.codeHint(node, quoteHints) }));
        },
        async render(results, quoteResults = [], editFragment = false, colored = []) {
            quotes.fill(quoteResults);
            for (const [index, image] of images.entries()) {
                const value = results[index];
                let reason = value || '画像ファイルを取得できません。';
                if (localImageData.test(value)) {
                    try {
                        const element = await decodeImage(value);
                        element.alt = image.alt;
                        for (const key of ['width', 'height'])
                            if (/^[1-9]\d{0,3}$/.test(image[key])) element[key] = Number(image[key]);
                        image.placeholder.replaceWith(element);
                        image.element=element;mapping?.rememberImage(element,image.target);
                        continue;
                    } catch { reason = '画像の内容を表示できません。'; }
                }
                const label = !/^(?:[a-z][a-z0-9+.\-]*:|[\/\\])/i.test(image.target) && image.target
                    ? image.alt + '（' + image.target + '）' : image.alt;
                image.placeholder.textContent = '［' + label + ': ' + reason + '］';
            }
            let i = 0;
            for (const [node, format] of code) {
                const html = colored[i++];
                // The managed host escapes every source character and emits only its fixed token spans.
                // Preserve AsciiDoc callouts and other authored inline structure.
                if(typeof html==='string')applyCodeColors(node,html);
                if(typeof html==='string'||format.highlight)mapping?.rememberCode(node,format);
            }
            let body=clean.innerHTML;
            if(editFragment){
                const clone=clean.cloneNode(true),targets=new Map(images.filter(i=>i.element).map(i=>[i.element,i.target]));
                const originals=clean.querySelectorAll('img');
                clone.querySelectorAll('img').forEach((el,i)=>{const target=targets.get(originals[i]);if(target)el.dataset.editImageTarget=target;});
                body=clone.innerHTML;
            }
            return '<!doctype html><html lang="ja"><head><meta charset="utf-8">' +
                '<meta http-equiv="Content-Security-Policy" content="' + policy + '"><style>' + css +
                '</style></head><body>' + body + '</body></html>';
        }
    };
}

// Reparse without resolving a single file or network resource. A literal edit must remain its original block kind.
export async function verifyVisual(source, edits, previous) {
    const key = slot => slot.line + ':' + (slot.part ?? 0);
    const before = new Map(previous.map(slot => [key(slot), slot]));
    // List labels exist only in the live parser map. Reproduce that map for their
    // save check; the one-line editor keeps its original literal-only contract.
    const live = edits.some(edit => ['block-text','list-text'].includes(before.get(key(edit))?.kind));
    const prepared = await prepareDocument(source, true, live);
    const slots = prepared.editable(live).slots;
    const after = new Map(slots.map(slot => [key(slot), slot]));
    return edits.every(edit => {
        const old = before.get(key(edit)), slot = after.get(key(edit));
        return old && slot && slot.original === edit.text && slot.prefix === old.prefix && slot.kind === old.kind;
    });
}

// Source-only parser metadata for C# structural edits. No file or quote provider is called.
export async function listStructureSlots(source) {
    const doc=await prepareDocument(source,true,true);
    return doc.listItems().sort((a,b)=>a.line-b.line);
}

// The local syntax editor owns one table, not a pair of loose delimiters that
// could swallow the next table or paragraph. Parse without resolving any assets.
export function tableMatches(document,expected){
    const tables=document.querySelectorAll('table');
    return tables.length===1&&JSON.stringify(tableSignature(tables[0]))===JSON.stringify(expected);
}

export async function verifyTableRanges(edits,slots,candidate=null,placements=null){
    const count=edits.reduce((n,e)=>n+(e.tableChecks?.length??0),0);
    if(count&&candidate===null)return false;
    if(candidate!==null){
        if(!placements||placements.length!==count)return false;
        if(count){
            try{
                const prepared=await prepareDocument(candidate.replace(/^\uFEFF/,''),true,true);
                const view=prepared.editable(true),doc=new DOMParser().parseFromString(view.html,'text/html');
                const used=new Set();
                for(const {line,check} of placements){
                    if(used.has(line))return false;used.add(line);
                    const owned=view.slots.filter(s=>s.tableRange&&s.line===line&&s.original===check.raw);
                    const tables=doc.querySelectorAll('table[data-edit-line="'+line+'"]');
                    if(owned.length!==1||tables.length!==1||JSON.stringify(tableSignature(tables[0]))!==JSON.stringify(check.expected))return false;
                }
            }catch{return false;}
        }
    }
    const starts=new Set(slots.filter(s=>s.tableRange).map(s=>s.line));
    const bySlot=new Map(slots.map(s=>[s.line+':'+(s.part??0),s]));
    for(const edit of edits){
        const context=bySlot.get(edit.line+':'+(edit.part??0))?.tableContext;
        if(!starts.has(edit.line))continue;
        const local=await prepareDocument(edit.text,true,true,'',context);
        const owned=local.editable(true).slots;
        if(owned.length!==1||!owned[0].tableRange||owned[0].line!==0||owned[0].original!==edit.text)return false;
    }
    return true;
}
