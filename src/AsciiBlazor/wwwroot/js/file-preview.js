import { load, convert, Html5Converter } from '../vendor/asciidoctor-4.4.0/index.js';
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

function copyStructure(input, output, images, mapping, code, diagrams) {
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
            const first=output.childNodes.length;
            copyStructure(node, output, images, mapping, code, diagrams);
            const label=[];
            for(let i=first;i<output.childNodes.length;i++)label.push(output.childNodes[i]);
            const notice=document.createTextNode('［参照先の読み込みは後続対応］');
            output.append(notice);
            mapping?.rememberLinkNotice(notice,label);
        } else if (elements.has(tag)) {
            const element = document.createElement(tag);
            // Only the two built-in text roles are presentational; never copy arbitrary author classes.
            if(tag==='mark'||tag==='span')for(const role of ['underline','line-through'])
                if(node.classList.contains(role))element.classList.add(role);
            // Only a genuine Asciidoctor admonition may produce this presentation marker.
            if (tag === 'td' && node.hasAttribute(code.key + '-admonition'))
                element.className = 'admonition-' + node.getAttribute(code.key + '-admonition');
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
            copyStructure(node, element, images, mapping, code, diagrams);
            if(node.hasAttribute(diagrams.key)) diagrams.set(element,diagrams.inputs[Number(node.getAttribute(diagrams.key))]);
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
export async function prepareDocument(source, visual = false, live = false, imagesDir = '', context=null, units=null, tableFragment=null) {
    const quoteSlots = createQuoteSlots();
    const mapping = visual ? visualMapping(source, live, quoteSlots.localLine, units) : null;
    // Keep parser metadata separate from document markup. Only the active converter can issue a key.
    const key='data-src-'+crypto.randomUUID(), formats=[], diagramKey=key+'-diagram', inputs=[];
    const lines=source.replaceAll('\r\n','\n').replaceAll('\r','\n').split('\n');
    let docinfo = null;
    class ListingMetadata extends (mapping?.converter ?? Html5Converter) {
        async convert_embedded(node) {
            docinfo = { scope:node.getAttribute("docinfo"), directory:node.getAttribute("docinfodir") };
            return super.convert_embedded(node);
        }
        async convert_admonition(node) {
            const html = await super.convert_admonition(node);
            const kind = node.getAttribute('name');
            if (!['note','tip','important','warning','caution'].includes(kind)) return html;
            const template = document.createElement('template');
            template.innerHTML = html;
            const label = template.content.querySelector('td.icon');
            if (!label) return html;
            label.setAttribute(key + '-admonition', kind);
            // Keep the accessible label even if :icons: asks for a linked font or image.
            if (label.querySelector('img, i')) label.textContent = node.getAttribute('textlabel');
            return template.innerHTML;
        }
        async convert_table(node) {
            // Reparse the body in the original table's document context. A
            // fragment has its own counter, but the original parser already
            // assigned the numbered caption prefix in the enclosing document.
            // An explicit caption in the source still takes precedence.
            if(tableFragment?.autoCaption!==undefined && node.numeral!=null && !node.document.isNested() && node.parent?.context==='document')
                node.caption=tableFragment.autoCaption;
            return super.convert_table(node);
        }
        async convert_listing(node) {
            const html=await super.convert_listing(node);
            if(node.style==='mermaid'){
                const open=(node.sourceLocation?.lineno??0)-1;
                const fence=lines[open]??'', close=/^-{4,}$/.test(fence)?lines.indexOf(fence,open+1):-1;
                const local=!node.sourceLocation?.file && close>open;
                const supported=local && lines[open-1]==='[mermaid]' && fence==='----';
                const text=local?lines.slice(open+1,close).join('\n'):'';
                const id=inputs.push({text,supported,line:local?open-1:null})-1;
                const tpl=document.createElement('template');tpl.innerHTML=html;
                const root=tpl.content.firstElementChild, pre=root?.querySelector('pre');
                if(!root||!pre)return html;
                // Replace the include placeholders before binding quote requests.
                // Diagrams never resolve a quoted file or URL as drawing input.
                pre.textContent=local?text:'[mermaid]';
                root.setAttribute(diagramKey,String(id));
                return tpl.innerHTML;
            }
            if(node.style!=='source') return html;
            const id=formats.push({language:node.getAttribute('language')??null,highlight:node.getAttribute('highlight')??null,start:node.getAttribute('start')??null})-1;
            return html.replace(/<pre\b([^>]*)><code\b/,m=>m+' '+key+'="'+id+'"');
        }
    }
    const inheritedCaption=tableFragment&&context?{
        ...(Object.hasOwn(context,'table-caption')?{'table-caption':context['table-caption']}:{'table-caption!':''}),
        ...(Object.hasOwn(context,'caption')?{caption:context.caption}:{})
    }:{};
    const html = await convert(source, { converter: ListingMetadata, sourcemap: true, extension_registry: quoteSlots.registry, safe: 'secure', standalone: false, attributes: { ...fragmentAttributes(source,context), ...inheritedCaption, showtitle: '', ...(imagesDir && {imagesdir:imagesDir}) } });
    // template は非活性。取得したノードをライブ文書へ移さず、許可した要素を新規作成する。
    const input = document.createElement('template');
    input.innerHTML = html;
    const clean = document.createElement('div');
    const images = [];
    const code = Object.assign(new Map(), {key,formats});
    const diagrams=Object.assign(new Map(),{key:diagramKey,inputs});
    copyStructure(input.content, clean, images, mapping, code, diagrams);
    const quotes = quoteSlots.bind(clean);
    return {
        editable: (syntax = false, owners = [], insertions = [], recoveringHistory = false) => ({ ...editableDocument(clean, css, policy, mapping, syntax, owners, insertions, recoveringHistory), quoteLines:quotes.lines }),
        docinfoOptions: () => docinfo,
        listOwnership: () => mapping.listOwnership(),
        listItems: () => mapping.listItems(),
        listTagSites: changed => mapping.listTagSites(changed),
        imageTargets: () => images.map(image => image.target),
        quoteTargets: () => quotes.requests,
        diagramInputs: () => [...diagrams.values()],
        codeListings(quoteResults) {
            quotes.fill(quoteResults);
            return Array.from(code, ([node, format]) => ({ text:node.textContent, ...format, ...quotes.codePlacement(node) }));
        },
        async render(results, quoteResults = [], editFragment = false, colored = [], drawn = [], editableFigures = []) {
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
                        image.element=element;mapping?.rememberImage(element,image.target,editableFigures.includes(image.target));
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
            let diagramIndex=0;
            for(const [node,input] of diagrams){
                const value=drawn[diagramIndex++], pre=node.querySelector('pre');
                if(!pre)continue;
                const holder=document.createElement('div');holder.className='diagram-preview';
                pre.replaceWith(holder);holder.append(pre);
                mapping?.rememberDiagram(holder,input.line);
                if(editFragment && input.line!==null)holder.dataset.diagramLine=String(input.line);
                if(localImageData.test(value)){
                    try{
                        const image=await decodeImage(value);
                        if(image.naturalWidth>0 && image.naturalHeight>0){
                            image.alt='Mermaid フローチャート';
                            pre.replaceWith(image);continue;
                        }
                    }catch{}
                }
                const notice=document.createElement('p');
                notice.textContent=localImageData.test(value)?'作図画像を表示できません。':value||(editFragment?'作図を更新中…':'作図プラグインを有効にしてください。');
                pre.before(notice);
            }
            let body=clean.innerHTML;
            if(editFragment){
                const clone=clean.cloneNode(true),targets=new Map(images.filter(i=>i.element).map(i=>[i.element,i.target]));
                const originals=clean.querySelectorAll('img');
                clone.querySelectorAll('img').forEach((el,i)=>{
                    const target=targets.get(originals[i]);
                    if(target){el.dataset.editImageTarget=target;if(editableFigures.includes(target))el.dataset.editableDiagram='';}
                });
                body=clone.innerHTML;
            }
            return '<!doctype html><html lang="ja"><head><meta charset="utf-8">' +
                '<meta http-equiv="Content-Security-Policy" content="' + policy + '"><style>' + css +
                '</style></head><body>' + body + '</body></html>';
        }
    };
}

// Reparse without resolving a single file or network resource. A literal edit must remain its original block kind.
export async function verifyVisual({source, live, checks, units}) {
    const key = slot => slot.line + ':' + (slot.part ?? 0);
    const prepared = await prepareDocument(source, true, live, '', null, units);
    const slots = prepared.editable(live).slots;
    const after = new Map(slots.map(slot => [key(slot), slot]));
    return checks.every(check => {
        const slot = after.get(key(check));
        if(slot && slot.original===check.text && slot.prefix===check.prefix && slot.kind===check.kind)return true;
        // Removing a checkbox may turn the entire list into the plain editor.
        const plain=check.kind==='list-text'&&check.part===1&&after.get(check.line+':0');
        return !!plain&&plain.kind==='item'&&plain.prefix+plain.original===check.text;
    });
}

// Source-only parser metadata for C# structural edits. No file or quote provider is called.
export async function listStructureSlots(source) {
    const doc=await prepareDocument(source,true,true);
    return doc.listItems().sort((a,b)=>a.line-b.line);
}

// One parser snapshot per source. The C# host compares ownership, including
// siblings and labels without editable slots.
export async function listTagSites(source,changed){
    return (await prepareDocument(source,true,true)).listTagSites(changed);
}

// The local syntax editor owns one table, not a pair of loose delimiters that
// could swallow the next table or paragraph. Parse without resolving any assets.
// Call the bundled Asciidoctor renderer for the C# selection menu's candidate.
export async function verifyRenderedTable(raw, expected, context, tableCaption, caption) {
    const plan = await prepareDocument(raw, false, false, '', context, null, {autoCaption:tableCaption});
    const doc = new DOMParser().parseFromString(await plan.render([], [], true), 'text/html');
    return tableMatches(doc, expected, caption);
}

export function tableMatches(document,expected,caption=null){
    const tables=document.querySelectorAll('table');
    return tables.length===1&&(caption==null||(tables[0].caption?.textContent??'')===caption)&&JSON.stringify(tableSignature(tables[0]))===JSON.stringify(expected);
}

export async function verifyTableRanges({candidate,placements,ranges,units}){
    if(placements.length){
        if(typeof candidate!=='string')return false;
        try{
            const prepared=await prepareDocument(candidate.replace(/^\uFEFF/,''),true,true,'',null,units);
            const view=prepared.editable(true),doc=new DOMParser().parseFromString(view.html,'text/html');
            for(const {line,raw,expected,caption} of placements){
                const owned=view.slots.filter(s=>s.tableRange&&s.line===line&&s.original===raw);
                const tables=doc.querySelectorAll('table[data-edit-line="'+line+'"]');
                if(owned.length!==1||tables.length!==1||(caption!=null&&(tables[0].caption?.textContent??'')!==caption)||JSON.stringify(tableSignature(tables[0]))!==JSON.stringify(expected))return false;
            }
        }catch{return false;}
    }
    for(const {raw,context,units} of ranges){
        const local=await prepareDocument(raw,true,true,'',context,units);
        const owned=local.editable(true).slots;
        if(owned.length!==1||!owned[0].tableRange||owned[0].line!==0||owned[0].original!==raw)return false;
    }
    return true;
}

export function showTableMenu(dialog) { dialog.showModal(); }
export function showInlineEditor(dialog,caret=null,field=true) {
    if(!dialog?.isConnected)return;
    dialog.show();
    const input=dialog.querySelector(field?'input,select':'textarea');
    input.focus({preventScroll:true});
    if(field)input.select?.();else input.setSelectionRange(caret,caret);
    // Keep native select navigation; only cancel browser defaults for handled document commands.
    if(input.tagName==='SELECT')input.addEventListener('keydown',e=>{if(!e.isComposing&&(e.ctrlKey||e.metaKey)&&['s','y','z'].includes(e.key.toLowerCase()))e.preventDefault();});
    dialog.addEventListener('focusout',e=>{if(dialog.isConnected && !dialog.contains(e.relatedTarget))dialog.close();});
}

// Return only physical positions from the bundled parser; never fetch includes from a probe.
export async function metadataNodes(source, key) {
    const slots=createQuoteSlots();
    const doc=await load(source,{safe:'secure',sourcemap:true,extension_registry:slots.registry});
    const nodes=doc.findBy({}).filter(n=>n.sourceLocation&&!n.document.isNested());
    const indexes=new Map(nodes.map((n,i)=>[n,i]));
    return nodes.map(n=>({line:n.sourceLocation.file?-1:n.sourceLocation.lineno-1,context:n.context,
        parent:indexes.get(n.parent)??-1,lines:n.lines?.length??0,style:n.style??null,
        sourceLines:['paragraph','listing','literal','verse'].includes(n.context)?n.lines:null,attributes:n.subs?.includes('attributes')??false,
        linePreserving:['listing','literal','verse'].includes(n.context)&&(n.subs??[]).every(s=>['specialcharacters','callouts'].includes(s)),
        citation:n.lines?.length===1?slots.localLine(n.lines[0])??null:null,
        marker:key&&Object.hasOwn(n.attributes??{},key)?Number(n.attributes[key]):null}));
}
