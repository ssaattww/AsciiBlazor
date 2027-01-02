import { tableGrid, tableSignature } from './table-grid.js';
import { attachSourceRegions } from './source-regions.js';
import { syntaxFrame } from './syntax-frame.js';
import { Html5Converter } from '../vendor/asciidoctor-4.4.0/index.js';

// Read only plain PSV tables. Each separator in the source must account for exactly
// one cell in the parser, in the rendered order and at the parser's source line.
function tableSlots(table, lines, allowed) {
    const start = table.sourceLocation?.lineno - 1;
    if (lines[start] !== '|===') return null;
    const ranges = [];
    let line = start + 1;
    for (; line < lines.length && lines[line] !== '|==='; line++) {
        const row = lines[line];
        if (row === '') continue;
        if (!row.startsWith('|')) return null;
        let cursor = 0, part = 0;
        for (const raw of row.slice(1).split('|')) {
            const original = raw.trim();
            const padding = raw.length - raw.trimStart().length;
            if (!original || !allowed.test(original)) return null;
            ranges.push({ line, part: ++part, offset: cursor + 1 + padding, original, prefix: '', kind: 'cell' });
            cursor += raw.length + 1;
        }
    }
    if (line === lines.length) return null;
    let index = 0;
    for (const [, rows] of table.rows.bySection()) {
        for (const row of rows) for (const cell of row) {
            const slot = ranges[index++];
            if (!slot || cell.style || cell.rowspan || cell.colspan || cell.sourceLocation?.file ||
                cell.sourceLocation?.lineno !== slot.line + 1 || cell.text !== slot.original) return null;
        }
    }
    return index === ranges.length ? ranges : null;
}

// A marker exists only during this conversion. Static HTML and pasted markup cannot grant an edit slot.
export function visualMapping(source, live = false, quoteLine = ()=>undefined, units=null) {
    const lines = source.split(/\r\n|\r|\n/);
    const structure = { headerLine: null, bodyStartLine: 0, empty: source.trim() === '' };
    const key = 'data-ab-' + crypto.randomUUID();
    const slots = new Map(), anchors = new Map(), anchorNodes = new Map(), stemBodies = new Set(), blockTitles = new Map(), generatedNodes = new Set(), linkNotices = new Map(), listItems = [], definitions = [], listOwnership = [];
    let completeListStructure = true;
    const incompleteListRoots=new Set();
    const anchorKey=key+'-block', stemKey=key+'-stem', titleKey=key+'-title';
    const allowed = /^[\p{L}\p{N}（「『(][\p{L}\p{M}\p{N} （）「」『』()、。！？・，．,.!?]*$/u;
    function local(node) {
        if (node.sourceLocation?.file || node.document.isNested()) return false;
        for (let p = node.parent; p && p.context !== 'document'; p = p.parent)
            if (!['section', 'preamble'].includes(p.context)) return false;
        return true;
    }
    // Only local list ancestry can authorize editing the enclosing physical file.
    function localList(node) {
        for (let n=node; n && !local(n); n=n.parent) {
            if (n.sourceLocation?.file || n.document.isNested() ||
                !['ulist','olist','dlist','list_item','paragraph'].includes(n.context)) return false;
            if (!n.parent) return false;
        }
        return true;
    }
    // Parser ownership is independent of whether a rendered label can expose an edit slot.
    function rememberListOwner(item,parent,group=null) {
        if(!item.sourceLocation?.file&&Number.isInteger(item.sourceLocation?.lineno))
            listOwnership.push({line:item.sourceLocation.lineno-1,context:item.context,marker:item.marker??null,parentLine:parent,groupLine:group});
    }
    function rememberListAttachments(item,parent) {
        for(const child of item.getBlocks())
            if(!['ulist','olist','dlist'].includes(child.context))rememberListOwner(child,parent);
    }
    function oneText(node) {
        return node?.childNodes.length===1 && node.firstChild.nodeType===Node.TEXT_NODE;
    }
    // Preserve the renderer's <dt>, <em>, <p> and checkbox glyph around the editable span.
    function listLabel(target,line,part,offset,original,lead='',structure=null,sourceStart=offset,sourceEnd=offset+original.length) {
        const empty=structure&&original==='{empty}'&&target?.textContent===lead;
        if ((!oneText(target)&&!empty) || !original || !empty&&target.textContent!==lead+original ||
            lines[line]?.slice(offset,offset+original.length)!==original) return false;
        target.setAttribute(key,register({line,part,offset:sourceStart,original:lines[line].slice(sourceStart,sourceEnd),
            displayed:original,prefix:'',kind:'list-text',lead,...structure}));
        return true;
    }
    // AbstractBlock.convert has replayed the document's attributes for this
    // exact block. Keep a scalar snapshot, not a reference to the mutable
    // document-wide map (later blocks can redefine or unset attributes).
    function tableContext(node) {
        return Object.fromEntries(Object.entries(node.document.getAttributes())
            .filter(([key,value])=>/^[a-z0-9][a-z0-9_-]*$/.test(key)&&
                !['constructor','prototype'].includes(key)&&['string','number'].includes(typeof value))
            .map(([key,value])=>[key,String(value)]));
    }
    function register(slot) {
        const id = slots.size;
        slots.set(id, slot);
        return id;
    }
    function mark(html, tag, index, heading, node, context=null) {
        const line = lines[index];
        const quote = !heading && node.parent?.context === 'quote' &&
            lines[node.parent.sourceLocation?.lineno - 1] === '____';
        if (line === undefined || !(quote ? local(node.parent) && !node.sourceLocation?.file : local(node))) return html;
        if(live && !heading && !quote && (node.lines?.length!==1 || node.lines[0]!==line))return html;
        const prefix = heading ? line.match(/^={1,6} +/)?.[0] : '';
        if (prefix === undefined || Boolean(prefix) !== heading) return html;
        const original = line.slice(prefix.length);
        if ((!live || quote) && !allowed.test(original) || !original || original.endsWith(' ') || /^\d+\. /.test(original)) return html;
        const id = register({ line: index, prefix, original, part: 0, offset: 0,
            kind: quote ? 'quote' : heading ? 'heading' : 'paragraph' });
        if (live && !quote && (heading || node.lines?.length===1 && node.lines[0]===line && !/^include::/.test(line)))slots.get(id).localText=true;
        if (live && node.getAttribute) {slots.get(id).imagesDir=node.document.getAttribute('imagesdir','');slots.get(id).tableContext=context??tableContext(node);}
        return html.replace(tag, match => match + ' ' + key + '="' + id + '"');
    }
    // The converter chooses the body element; a match must agree at its original
    // physical line as well. In particular an admonition's generated label is
    // not a second editable copy of its source, even when its text is identical.
    function mapLiteralBody(html,n){
        const line=n.sourceLocation.lineno-1, raw=lines[line];
        if(typeof raw!=='string'||n.lines?.length!==1)return html;
        const body=n.lines[0];let select,prefix;
        if(n.context==='admonition'){select='td.content';prefix=raw.match(/^(?:NOTE|TIP|IMPORTANT|WARNING|CAUTION):[ \t]+/)?.[0];}
        else if(n.context==='literal'){select='pre';prefix=raw.match(/^[ \t]+/)?.[0];}
        else if(n.context==='open'&&n.style==='abstract'){select='blockquote';prefix='';}
        if(!select||prefix===undefined||!body||raw!==prefix+body)return html;
        const tpl=document.createElement('template');tpl.innerHTML=html;
        const target=tpl.content.querySelector(select);
        if(!oneText(target)||![body,'\n'+body+'\n'].includes(target.textContent))return html;
        const span=document.createElement('span');span.textContent=body;
        span.setAttribute(key,register({line,count:1,part:1,offset:prefix.length,prefix:'',original:body,kind:'block-text'}));
        target.replaceChildren(span);return tpl.innerHTML;
    }
    class MappedHtml extends Html5Converter {
        convert(node,transform=null,options=null) {
            const html=super.convert(node,transform,options);
            const directive=node.context==='listing'&&node.lines?.length===1?quoteLine(node.lines[0]):undefined;
            if(!live||transform && transform!==node.nodeName||node.document.isNested()||node.sourceLocation?.file&&directive===undefined||!node.sourceLocation
                ||!['admonition','audio','colist','dlist','example','floating_title','image','listing','literal','stem','toc','olist','open','paragraph','pass','quote','sidebar','table','thematic_break','ulist','verse','video','page_break'].includes(node.context))return html;
            const id=anchors.size;
            anchors.set(id,{line:node.sourceLocation.lineno-1,context:node.context,directive,count:node.lines?.length??0});
            return Promise.resolve(html).then(value=>{
                // Pass produces arbitrary sibling markup or bare text. The live
                // frame needs a single owner; the exported converter is untouched.
                if(node.context==='pass'){
                    const tpl=document.createElement('template');tpl.innerHTML=value;
                    const owner=document.createElement('div');owner.setAttribute(anchorKey,String(id));
                    owner.append(tpl.content);return owner.outerHTML;
                }
                if(node.context==='stem'||node.hasTitle()&&['quote','verse','admonition','example','sidebar','open','literal','listing'].includes(node.context)){
                    const tpl=document.createElement('template');tpl.innerHTML=value;
                    const root=tpl.content.firstElementChild;
                    if(node.context==='stem')root?.querySelector(':scope > .content')?.setAttribute(stemKey,'');
                    const title=root?.querySelector(':scope > .title');
                    if(title){
                        const caption=node.caption??'';
                        if(title.textContent.startsWith(caption))title.setAttribute(titleKey,String(caption.length));
                    }
                    value=tpl.innerHTML;
                }
                return mapLiteralBody(value,node)?.replace(/^<[a-z][a-z0-9]*\b/i,m=>m+' '+anchorKey+'="'+id+'"');
            });
        }
        async convert_embedded(n) {
            if (n.hasHeader()) {
                structure.headerLine = (n.header?.sourceLocation?.lineno ?? 1) - 1;
                // Insert before the first body block's attributes, never before the document header.
                const firstBody = n.getBlocks()[0];
                const stop = firstBody ? (firstBody.sourceLocation?.lineno ?? 1) - 1 : lines.length;
                let line = structure.headerLine + 1;
                while (line < stop && lines[line]?.trim() !== '') line++;
                structure.bodyStartLine = line < stop ? line + 1 : firstBody ? null : lines.length;
            }
            const context=live?tableContext(n):null;
            const html = await super.convert_embedded(n);
            if(live)structure.tailTableContext=tableContext(n);
            return n.hasHeader() ? mark(html, /^<h1\b/, n.header?.sourceLocation?.lineno - 1, true, n,context) : html;
        }
        async convert_floating_title(n) {
            const html=await super.convert_floating_title(n);
            return live?mark(html, /<h[1-6]\b/, n.sourceLocation?.lineno-1, true, n) : html;
        }
        async convert_section(n) {
            const context=live?tableContext(n):null;
            return mark(await super.convert_section(n), /<h[1-6]\b/, n.sourceLocation?.lineno - 1, true, n,context);
        }
        async convert_ulist(n) { const context=live?tableContext(n):null;return this.mapItems(n,await super.convert_ulist(n),context); }
        async convert_olist(n) { const context=live?tableContext(n):null;return this.mapItems(n,await super.convert_olist(n),context); }
        mapItems(n,html,context) {
            if (!live || !localList(n)) return html;
            const tpl=document.createElement('template');tpl.innerHTML=html;
            const list=tpl.content.firstElementChild?.querySelector(':scope > ol, :scope > ul'), parsed=n.getItems();
            const aligned=!!list&&list.children.length===parsed.length;
            // Keep the original split/join interaction only for a whole plain top-level list.
            const simple=aligned && local(n) && !n.hasTitle() && !n.hasOption('checklist') &&
                parsed.every((it,i)=>!it.hasBlocks() && !it.sourceLocation?.file &&
                    ['*','.'].includes(it.marker) && oneText(list.children[i].firstElementChild) &&
                    list.children[i].firstElementChild.textContent===it.text &&
                    lines[it.sourceLocation?.lineno-1]?.match(/^(?:\*|\.) +/u)?.[0]+it.text===lines[it.sourceLocation?.lineno-1]);
            let root=n;
            while(root.parent?.context==='list_item'&&['ulist','olist'].includes(root.parent.parent?.context))root=root.parent.parent;
            const incomplete=()=>{completeListStructure=false;incompleteListRoots.add(root.sourceLocation?.lineno-1);};
            parsed.forEach((it,i)=>{
                const line=it.sourceLocation?.lineno-1, raw=lines[line], label=aligned?list.children[i].firstElementChild:null;
                rememberListOwner(it,n.parent?.context==='list_item'?n.parent.sourceLocation?.lineno-1:null);
                rememberListAttachments(it,line);
                if (!raw || !it.marker || it.sourceLocation?.file){incomplete();return;}
                const m=raw.match(/^(\s*)(\S+)([ \t]+)(?:\[([xX *])\]([ \t]+))?/u);
                if (!m || m[2]!==it.marker||!/^([*]+|[.]+)$/.test(it.marker)){incomplete();return;}
                const authored=raw.slice(m[0].length);
                // Formatted text is still a physical label, even without an editor.
                // A multiline or transformed label cannot establish its complete extent.
                const substitutions=it.subs;
                let rawLabel;
                // Asciidoctor ListItem#getText returns its raw value while substitutions are disabled.
                try{it.subs=[];rawLabel=it.getText();}finally{it.subs=substitutions;}
                if(authored!==rawLabel&&!(authored==='{empty}'&&rawLabel===''))incomplete();
                const attachments=it.getBlocks().filter(child=>!['ulist','olist'].includes(child.context));
                let through=line;
                // Authorize a physical extent only when every attachment is a
                // parser-owned paragraph immediately after a literal continuation.
                const proven=attachments.every(child=>{
                    const first=child.sourceLocation?.lineno-1;
                    if(child.context!=='paragraph'||child.sourceLocation?.file||first!==through+2||
                        lines[through+1]!=='+'||!child.lines?.length||
                        !child.lines.every((value,j)=>value===lines[first+j]))return false;
                    through=first+child.lines.length-1;return true;
                });
                const structure={listPrefix:m[0],listMarker:it.marker,listRootLine:root.sourceLocation?.lineno-1,
                    listParentLine:n.parent?.context==='list_item'&&['ulist','olist'].includes(n.parent.parent?.context)?n.parent.sourceLocation?.lineno-1:null,
                    listOwnerLine:root.parent?.context==='list_item'?root.parent.sourceLocation?.lineno-1:null,
                    listHasContinuation:attachments.length>0,listAttachedThrough:attachments.length&&proven?through:null};
                listItems.push({line,prefix:'',original:authored,...structure});
                if(!label||label.tagName!=='P')return;
                if(authored!==it.text&&!(authored==='{empty}'&&it.text===''))return;
                if (simple)label.setAttribute(key,register({line,prefix:m[0],original:it.text,kind:'item',part:0,offset:0,tableContext:context,...structure}));
                else listLabel(label,line,1,m[0].length,authored,m[4]?(it.hasAttribute('checked')?'✓ ':'❏ '):'',structure,0);
            });
            return tpl.innerHTML;
        }
        async convert_colist(n) {
            const html=await super.convert_colist(n);
            if(!live||!local(n))return html;
            const tpl=document.createElement('template');tpl.innerHTML=html;
            const labels=tpl.content.querySelectorAll('ol > li > p'),items=n.getItems();
            if(labels.length!==items.length)return html;
            items.forEach((item,i)=>{
                const line=item.sourceLocation?.lineno-1,raw=lines[line],prefix=raw?.match(/^<(?:[0-9]+|\.)>[ \t]+/)?.[0];
                if(!item.sourceLocation?.file&&prefix&&raw===prefix+item.text)
                    listLabel(labels[i],line,1,prefix.length,item.text,'',{callout:true},0);
            });
            return tpl.innerHTML;
        }
        async convert_dlist(n) {
            const html=await super.convert_dlist(n);
            if (!live || !localList(n)) return html;
            const tpl=document.createElement('template');tpl.innerHTML=html;
            const qanda=n.style==='qanda', horizontal=n.style==='horizontal';
            const root=tpl.content.firstElementChild?.querySelector(horizontal?':scope > table > tbody':qanda?':scope > ol':':scope > dl');
            const entries=n.getItems();
            for (const [terms,dd] of entries) {
                const first=terms[0]?.sourceLocation?.lineno-1;
                const parent=n.parent?.context==='list_item'?n.parent.sourceLocation?.lineno-1:null;
                for(const term of terms)rememberListOwner(term,parent,first);
                if(dd)rememberListAttachments(dd,first);
            }
            if (!root)return html;
            let index=0;
            for(const [terms,dd] of entries){
                const dtLine=terms[0]?.sourceLocation?.lineno-1;
                if(Number.isInteger(dtLine))definitions.push({line:dtLine,listMarker:terms[0].marker,listRootLine:n.sourceLocation.lineno-1,
                    listParentLine:n.parent?.context==='list_item'?n.parent.sourceLocation?.lineno-1:null,
                    listHasContinuation:!!dd?.hasBlocks()});
                const row=root.children[index];
                const term=horizontal?row?.cells[0]:qanda?row?.querySelector(':scope > p > em'):row;
                const desc=horizontal?row?.cells[1]?.querySelector(':scope > p'):qanda?row?.children[terms.length]:root.children[index+terms.length]?.querySelector(':scope > p');
                index+=qanda||horizontal?1:terms.length+(dd?1:0);
                if(terms.length!==1 || !dd || !oneText(term) || !oneText(desc))continue;
                const dt=terms[0], line=dt.sourceLocation?.lineno-1, raw=lines[line];
                if(horizontal && term.textContent==='\n'+dt.text+'\n')term.firstChild.data=dt.text;
                if(!raw || dt.sourceLocation?.file || dd.sourceLocation?.file || dd.sourceLocation?.lineno!==line+1 ||
                    !dt.text || !dd.text || term.textContent!==dt.text || desc.textContent!==dd.text ||
                    !raw.startsWith(dt.text) || !raw.endsWith(dd.text))continue;
                const offset=raw.length-dd.text.length;
                if(!/^(?::{2,4}|;;)[ \t]+$/.test(raw.slice(dt.text.length,offset)))continue;
                const delimiter=raw.slice(dt.text.length,offset).trimEnd();
                const owner=n.parent?.context==='list_item'?n.parent.sourceLocation?.lineno-1:null;
                listLabel(term,line,1,0,dt.text,'',{termDelimiter:delimiter,listParentLine:owner},0,dt.text.length+delimiter.length);
                listLabel(desc,line,2,offset,dd.text);
            }
            return tpl.innerHTML;
        }
        async convert_image(n) {
            const context=live?tableContext(n):null;
            const html=await super.convert_image(n);
            if (!live || !local(n)) return html;
            const line=n.sourceLocation?.lineno-1,original=lines[line];
            if(!/^image::[^\n]+\[.*\]$/u.test(original??''))return html;
            const id=register({line,part:0,offset:0,prefix:'',original,kind:'image',tableContext:context,beforeMetadata:/^(?:\[|\.[^\s.])/.test(lines[line-1]||''),imagesDir:n.document.getAttribute('imagesdir','')});
            return html.replace(/^<div\b/,m=>m+' '+key+'="'+id+'"');
        }
        async convert_listing(n) {
            const html=await super.convert_listing(n);
            const line=live&&n.style!=='mermaid'&&n.lines?.length===1?quoteLine(n.lines[0]):undefined;
            if(line!==undefined && /^include::[^\n]+\[.*\]$/.test(lines[line]||'')&&
                lines[line-1]==='----'&&lines[line+1]==='----'){
                // Bind the read-only excerpt to the local directive only. Never
                // expose the fetched code as writable text from this file.
                const id=register({line,count:1,part:0,offset:0,prefix:'',original:lines[line],kind:'range',definition:true,quoteDirective:true,tableContext:tableContext(n),imagesDir:n.document.getAttribute('imagesdir','')});
                return html.replace(/<pre\b/,m=>m+' '+key+'="'+id+'"');
            }
            if(!live || !local(n))return html;
            const open=n.sourceLocation?.lineno-1;
            if(n.style==='mermaid'){
                const end=lines.indexOf('----',open+1);
                if(lines[open-1]!=='[mermaid]'||lines[open]!=='----'||end<=open)return html;
                const id=register({line:open-1,count:end-open+2,part:0,offset:0,prefix:'',original:lines.slice(open-1,end+1).join('\n'),kind:'range'});
                return html.replace(/^<div\b/,m=>m+' '+key+'="'+id+'"');
            }
            if(lines[open]!=='----')return html;
            const end=lines.indexOf('----',open+1);
            if(end<=open+1)return html;
            const original=lines.slice(open+1,end).join('\n');
            // Includes inside listings become external excerpts. Only exact locally authored text is writable.
            if(/^include::/m.test(original))return html;
            const tpl=document.createElement('template');tpl.innerHTML=html;
            const target=tpl.content.querySelector('pre code') ?? tpl.content.querySelector('pre');
            if(target?.childNodes.length!==1 || target.firstChild.nodeType!==Node.TEXT_NODE || target.textContent!==original)return html;
            target.setAttribute(key,register({line:open+1,count:end-open-1,prefix:'',original,kind:'code',part:0,offset:0}));
            return tpl.innerHTML;
        }
        async convert_table(n) {
            const context=live?tableContext(n):null;
            const html = await super.convert_table(n);
            if (!local(n)) return html;

            const template = document.createElement('template');
            template.innerHTML = html;
            const table = template.content.firstElementChild;
            if (table?.tagName !== 'TABLE') return html;
            if(live){
                const open=n.sourceLocation.lineno-1, fence=lines[open];
                if(!/^[|!,:]={3,}$/.test(fence))return html;
                const last=lines.indexOf(fence,open+1);
                if(last<0)return html;
                let from=open;
                while(from>0&&(/^(?:\[[^\r\n]+\]|\.[^\s.].*)$/.test(lines[from-1])))from--;
                const original=lines.slice(from,last+1).join('\n');
                table.setAttribute(key,register({line:from,count:last-from+1,part:0,offset:0,prefix:'',original,kind:'range',tableRange:true,tableContext:context,tableCaption:n.numeral!=null?n.caption:undefined,imagesDir:context?.imagesdir||''}));
                return template.innerHTML;
            }
            const ranges=tableSlots(n,lines,allowed);
            if(!ranges?.length)return html;
            const cells = [...table.rows].flatMap(row => [...row.cells]);
            if (ranges.length !== cells.length) return html;
            for (const [i, cell] of cells.entries()) {
                const label = cell.childNodes.length === 1 && cell.firstElementChild?.tagName === 'P'
                    ? cell.firstElementChild : cell;
                if (label.childNodes.length !== 1 || label.firstChild.nodeType !== Node.TEXT_NODE ||
                    label.textContent !== ranges[i].original) return html;
                label.setAttribute(key, register(ranges[i]));
            }
            return template.innerHTML;
        }
        async convert_paragraph(n) {
            const context=live?tableContext(n):null;
            const html = await super.convert_paragraph(n);
            if(live && n.parent?.context==='list_item' && localList(n) && n.lines?.length===1){
                const line=n.sourceLocation?.lineno-1;
                const tpl=document.createElement('template');tpl.innerHTML=html;
                if(lines[line]===n.lines[0] && listLabel(tpl.content.querySelector('p'),line,1,0,lines[line]))return tpl.innerHTML;
            }
            let line=n.sourceLocation?.lineno-1;
            // A condition can leave the cursor on its closing directive. Accept
            // the preceding body only if BOTH delimiters and ALL physical lines agree.
            const bodyStart=line-(n.lines?.length??0);
            if(live&&local(n)&&/^endif::[^[]*\[\]$/.test(lines[line]||'')&&
                /^(?:ifdef|ifndef|ifeval)::/.test(lines[bodyStart-1]||'')&&n.lines?.length&&
                n.lines.every((body,i)=>body===lines[bodyStart+i]))line=bodyStart;
            if(live && local(n) && !n.hasTitle() && n.lines?.length>1 &&
                n.lines.every((value,i)=>lines[line+i]===value)){
                // Asciidoctor supplies the block start and physical lines. Bind the entire
                // paragraph to those exact lines instead of displaying a separate source strip.
                const id=register({line,part:0,offset:0,prefix:'',kind:'range',count:n.lines.length,
                    original:n.lines.join('\n'),paragraphRange:true,tableContext:context,imagesDir:n.document.getAttribute('imagesdir','')});
                return html.replace(/<p\b/,match=>match+' '+key+'="'+id+'"');
            }
            return n.lines?.length === 1 && (live||!n.hasTitle())
                ? mark(html, /<p\b/, line, false, n,context) : html;
        }
    }
    const nodes = new Map(), resolvedImages = new WeakMap();
    const codeLanguages=new WeakMap(),diagramLines=new WeakMap();
    return {
        converter: MappedHtml, structure,
        listOwnership:()=>listOwnership,
        listItems(){
            if(!completeListStructure||new Set(listItems.map(item=>item.line)).size!==listItems.length)
                throw Error('リストの原文と全項目の対応を特定できません。');
            return listItems;
        },
        listTagSites(changed){
            const all=[...listItems,...definitions];
            const roots=new Set(all.filter(item=>changed.includes(item.line)).map(item=>item.listRootLine));
            if(roots.has(NaN)||incompleteListRoots.has(NaN)||[...roots].some(root=>incompleteListRoots.has(root))||
                new Set(all.map(item=>item.line)).size!==all.length)throw Error('変更するリストの原文と全項目の対応を特定できません。');
            return all;
        },
        rememberCode(node,language){ codeLanguages.set(node,language); },
        rememberDiagram(node,line){if(line!==null)diagramLines.set(node,line);},
        rememberImage(node,target,editable){resolvedImages.set(node,{target,editable});},
        rememberLinkNotice(notice,label){if(live)linkNotices.set(notice,label);},
        remember(input, output) {
            if(input.hasAttribute(stemKey))stemBodies.add(output);
            if(input.hasAttribute(titleKey))blockTitles.set(output,Number(input.getAttribute(titleKey)));
            if(input.matches("b.conum,sup.footnote"))generatedNodes.add(output);
            if(input.hasAttribute(anchorKey)){
                const loc=anchors.get(Number(input.getAttribute(anchorKey)));if(loc)anchorNodes.set(output,loc);
            }
            if (!input.hasAttribute(key)) return;
            const slot = slots.get(Number(input.getAttribute(key)));
            if(live && (slot?.kind==='image'||slot?.kind==='range'))nodes.set(output,slot);
            else if(live && slot?.kind==='list-text' &&
                (oneText(input)&&input.textContent===slot.lead+slot.displayed ||
                 slot.listPrefix&&slot.displayed==='{empty}'&&input.textContent===slot.lead))nodes.set(output,slot);
            else if(live && slot?.localText)nodes.set(output,slot);
            else if (slot && input.childNodes.length === 1 && input.firstChild.nodeType === Node.TEXT_NODE &&
                input.textContent === slot.original) nodes.set(output, slot);
            else if(live && slot && ['paragraph','heading'].includes(slot.kind) && input.childNodes.length &&
                [...input.querySelectorAll('*')].every(n=>['STRONG','EM','CODE'].includes(n.tagName)) &&
                slot.original.replace(/[*_`]/g,'')===input.textContent) nodes.set(output,slot);
        },
        decorate(sourceTree,owners=[]) {
            // Keep local-only source strips and private author metadata out of exports.
            const clean=sourceTree.cloneNode(true), editableNodes=new Map(), editableAnchors=new Map();
            const originalWalker=document.createTreeWalker(sourceTree,NodeFilter.SHOW_ALL);
            const cloneWalker=document.createTreeWalker(clean,NodeFilter.SHOW_ALL);
            const notices=[];
            while(originalWalker.nextNode()){
                const original=originalWalker.currentNode, clone=cloneWalker.nextNode();
                if(linkNotices.has(original)){
                    const length=linkNotices.get(original).reduce((sum,node)=>sum+(node.textContent?.length??0),0);
                    notices.push({clone,length});
                }
                if(original.nodeType!==Node.ELEMENT_NODE)continue;
                if(nodes.has(original))editableNodes.set(clone,nodes.get(original));
                if(codeLanguages.has(original))clone.dataset.codeFormat=JSON.stringify(codeLanguages.get(original));
                if(diagramLines.has(original))clone.dataset.diagramLine=String(diagramLines.get(original));
                if(resolvedImages.has(original)){
                    const {target,editable}=resolvedImages.get(original);
                    clone.dataset.editImageTarget=target;
                    if(editable)clone.dataset.editableDiagram='';
                }
                if(anchorNodes.has(original))editableAnchors.set(clone,anchorNodes.get(original));
                if(stemBodies.has(original))clone.dataset.stemBody='true';
                if(blockTitles.has(original))clone.dataset.blockTitle=String(blockTitles.get(original));
                if(generatedNodes.has(original))clone.dataset.generatedInline='true';
            }
            // Only application-generated notices are marked, and only on the
            // live clone. Authored text with the same characters stays ordinary.
            for(const {clone,length} of notices){
                const marker=document.createElement('span');
                marker.dataset.linkNotice=String(length);
                marker.dataset.generatedInline='true';
                clone.replaceWith(marker);marker.append(clone);
            }
            // Add an editor only to the live clone; exported markup and native <dt>/<em>
            // retain their original structure, and a checkbox stays outside the input.
            const ownerAt=new Map(owners.map(o=>[o.body,o]));
            const childBoundaries=new Set(owners.flatMap(o=>o.childBoundaries));
            const citationAt=new Map(owners.filter(o=>o.citation!=null).map(o=>[o.citation,o]));
            for(const [node,mark] of editableAnchors) {
                // A nearer parsed child is a boundary even when it has no attributes.
                const owner=mark.directive==null?ownerAt.get(mark.line):citationAt.get(mark.directive);
                if(owner?.context!==mark.context&&!childBoundaries.has(mark.line+":"+mark.context))continue;
                node.dataset.blockOrigin=String(mark.line);
                node.dataset.originContext=mark.context;
                node.dataset.originLines=String(mark.count);
                if(owner?.context===mark.context){
                    node.dataset.metadataLine=String(owner.body);
                    if(owner.blockSource)node.dataset.blockSource='true';
                    if(owner.childControls)node.dataset.metadataChildren=owner.childControls;
                }
            }
            for(const [node,slot] of editableNodes)if(slot.kind==='heading'&&ownerAt.has(slot.line)){
                node.dataset.blockOrigin=String(slot.line);
                node.dataset.metadataLine=String(slot.line);
            }
            for (const [node,slot] of [...editableNodes]) {
                if(slot.kind!=='list-text')continue;
                const span=document.createElement('span');span.textContent=slot.listPrefix&&slot.displayed==='{empty}'?'\u200b':slot.lead+slot.displayed;
                node.replaceChildren(span);
                editableNodes.delete(node);editableNodes.set(span,slot);
            }
            const used = new Set(), duplicate = new Set(), result = [];
            for (const { line, part } of editableNodes.values()) {
                const id = line + ':' + part;
                if (used.has(id)) duplicate.add(id);
                used.add(id);
            }
            for (const [node, slot] of editableNodes) {
                if (duplicate.has(slot.line + ':' + slot.part)) continue;
                if(live) {if(slot.quoteDirective)node.dataset.quoteDirective='true';if(slot.definition)node.dataset.definition='true';node.dataset.liveRaw=slot.prefix+slot.original;if(slot.tableRange){node.dataset.tableRange='true';if(slot.tableCaption!==undefined)node.dataset.tableCaption=slot.tableCaption;}if(slot.paragraphRange)node.dataset.paragraphRange='true';if(slot.tableContext)node.dataset.tableContext=JSON.stringify(slot.tableContext);if(slot.imagesDir)node.dataset.imagesDir=slot.imagesDir;if(slot.beforeMetadata)node.dataset.beforeMetadata='true';}
                node.dataset.editPart = String(slot.part);
                node.dataset.editKind = slot.kind;
                node.dataset.syntaxPrefix = slot.prefix;
                if(slot.listPrefix)node.dataset.listPrefix=slot.listPrefix;
                if(slot.termDelimiter)node.dataset.termDelimiter=slot.termDelimiter;
                if(slot.callout)node.dataset.callout='true';
                node.setAttribute('data-edit-line', String(slot.line));
                result.push(slot);
            }
            if (live) {
                const byLine=result.toSorted((a,b)=>a.line-b.line || a.part-b.part);
                for (const [el,slot] of editableNodes) {
                    const i=byLine.indexOf(slot), prev=byLine[i-1];
                    if (!prev || !['heading','paragraph','item'].includes(prev.kind) || !['heading','paragraph','item'].includes(slot.kind))continue;
                    if (lines.slice(prev.line+1,slot.line).every(line=>!line.trim())) el.dataset.joinBefore='true';
                }
            }
            if(live)attachSourceRegions(clean,lines,editableNodes,result,editableAnchors,units);
            return {clean,slots:result};
        }
    };
}

// This fixed program runs in a separate opaque-origin frame. Its only port returns text edits.
function replaceAppearance(layout) {
    const slots = ["head", "header", "footer"].map(name => ({
        start:document.querySelector('template[data-ascii-appearance="'+name+'-start"]'),
        end:document.querySelector('template[data-ascii-appearance="'+name+'-end"]'),
        html:layout[name]
    }));
    if (slots.some(s=>!s.start||!s.end||s.start.parentNode!==s.end.parentNode||
        !(s.start.compareDocumentPosition(s.end)&Node.DOCUMENT_POSITION_FOLLOWING)||typeof s.html!=="string")) return false;
    for (const s of slots) {
        const range=document.createRange();
        range.setStartAfter(s.start);range.setEndBefore(s.end);
        const fragment=range.createContextualFragment(s.html);
        range.deleteContents();range.insertNode(fragment);
    }
    return true;
}
function frameEditor(replaceAppearance) {
    const controls = [...document.querySelectorAll('[data-edit-line]')];
    let port;
    function dirty() { port?.postMessage(controls.some(e => e.textContent !== e.dataset.original)); }
    for (const el of controls) {
        el.dataset.original = el.textContent;
        el.contentEditable = 'plaintext-only';
        el.setAttribute('role', 'textbox');
        const label = { heading: '見出し', paragraph: '段落', cell: '表のセル', quote: '引用本文' }[el.dataset.editKind];
        el.setAttribute('aria-label', label + ' ' + (Number(el.dataset.editLine) + 1) + ' 行目' +
            (el.dataset.editKind === 'cell' ? ' ' + el.dataset.editPart + ' 番目' : ''));
        el.addEventListener('input', dirty);
        el.addEventListener('keydown', e => {
            if (e.isComposing) return;
            if (e.key === 'Escape') { el.textContent = el.dataset.original; dirty(); }
            if (e.key === 'Enter' || e.key === 'Escape') { e.preventDefault(); el.blur(); }
        });
        el.addEventListener('beforeinput', e => {
            if (['insertParagraph', 'insertLineBreak', 'insertFromDrop'].includes(e.inputType)) e.preventDefault();
        });
        el.addEventListener('drop', e => e.preventDefault());
    }
    window.addEventListener('message', function connect(e) {
        if (e.source !== parent || e.data?.type !== 'ascii-visual-connect' || !e.ports[0]) return;
        window.removeEventListener('message', connect);
        port = e.ports[0];
        port.onmessage = ({ data, ports }) => {
            if (data === 'resume') { document.body.inert = false; return; }
            if (data?.type==='appearance') { ports[0]?.postMessage(replaceAppearance(data.layout)); return; }
            document.body.inert = true;
            const changed = controls.filter(el => el.textContent !== el.dataset.original);
            ports[0]?.postMessage(changed.map(el => ({ line: Number(el.dataset.editLine), part: Number(el.dataset.editPart), text: el.innerText })));
        };
        dirty();
    });
    parent.postMessage('ascii-visual-ready', '*');
}

export function editableDocument(sourceTree, baseCss, policy, mapping, syntax = false, owners = [], insertions = [], recoveringHistory = false) {
    const {clean, slots} = mapping.decorate(sourceTree,owners);
    const nonce = crypto.randomUUID().replaceAll('-', '');
    const html = '<!doctype html><html lang="ja"><head><meta charset="utf-8"><meta http-equiv="Content-Security-Policy" content="' +
        policy + "; script-src 'nonce-" + nonce + "'; connect-src 'none'" + '"><style>' + baseCss +
        '.live-block{position:relative;min-height:1.25em}.live-block:focus-visible{outline:1px dotted currentColor}.live-block:last-of-type:empty{min-height:1.5em}.live-input{display:block;box-sizing:border-box;width:100%;min-height:1.5em;border:0;padding:0;margin:0;resize:none;overflow:hidden;background:transparent;color:inherit;font:inherit;line-height:inherit}.live-input:focus{outline:0}.inline-raw{position:relative;display:inline;vertical-align:baseline}.inline-raw>.live-input{display:inline-block;vertical-align:middle;max-width:100%;outline:1px dotted currentColor}.inline-raw>select{position:absolute;top:100%;left:0;z-index:3;background:Canvas;color:CanvasText}.live-block:has(>select){z-index:1}.live-block>select{position:absolute;top:100%;left:0;font:menu;z-index:2}.live-block p:only-child{margin-block:.4em}' +
        'details[data-source-panel]:not([hidden]){position:absolute;inset-inline-end:.5rem;z-index:3;background:Canvas;color:CanvasText;border:1px solid GrayText;border-radius:.22rem;max-inline-size:calc(100% - 1rem)}details[data-source-panel]>summary{font:menu;cursor:pointer;padding:.15rem .35rem}details[data-source-panel][open]{inline-size:min(30rem,90%);max-block-size:45vh;overflow:auto;padding:.3rem}' +
        ':is(td,th):has(>.table-value-action){position:relative}.table-value-action{position:absolute;inset-inline-end:4px;inset-block-start:4px;visibility:hidden;padding:0 .15em;border:1px solid ButtonText;border-radius:.2em;background:ButtonFace;color:ButtonText;cursor:pointer;font:menu}:is(td,th):is(:hover,:focus-within)>.table-value-action{visibility:visible}.table-value-action::before{content:"✎"}' +
        '.live-block.editable-table{padding:12px}.live-block td,.live-block th{height:1.5em;min-width:1.5em}.table-boundary{position:absolute;z-index:4;transform:translate(-50%,-50%);padding:0;width:1.35rem;height:1.35rem;border:1px solid ButtonText;border-radius:50%;font:menu;background:ButtonFace;color:ButtonText;line-height:1}.table-cell-menu{position:absolute;z-index:5;display:grid;padding:.22rem;background:Canvas;border:1px solid GrayText}.table-cell-menu button{text-align:start}.live-block [data-span-selection]{background:color-mix(in srgb, Highlight 18%, Canvas);outline:2px solid Highlight;outline-offset:-2px}.live-block [data-table-selected]{outline:2px solid Highlight;outline-offset:-2px}.live-block td:focus-visible,.live-block th:focus-visible{outline:2px solid Highlight}' +
        '.live-block:has(>.code-mirror){display:block}.code-mirror{position:absolute;inset:0;box-sizing:border-box;pointer-events:none;user-select:none;white-space:pre-wrap;overflow-wrap:break-word;overflow:hidden;padding:0;border:0;background:transparent}.live-input.colored-input{position:relative;color:transparent;caret-color:#233347}.live-input.colored-input::selection{color:HighlightText;background:Highlight}@media(forced-colors:active){.code-mirror{display:none}.live-input.colored-input{color:CanvasText;caret-color:CanvasText}}' +
        'body[aria-busy=true]::before{content:"履歴を復元中…";position:fixed;inset:0;z-index:10;display:grid;place-items:center;background:Canvas;color:CanvasText;cursor:progress}[contenteditable]:focus{outline:2px solid #467ab2;outline-offset:2px}</style></head><body>' + clean.innerHTML +
        '<script nonce="' + nonce + '">(' + (syntax ? syntaxFrame : frameEditor).toString() + ')(' + (syntax ? JSON.stringify({...mapping.structure, insertions}).replaceAll('<','\\u003c')+','+tableGrid.toString()+','+tableSignature.toString()+',' : '') + replaceAppearance.toString() + ',' + (recoveringHistory === true) + ')</' + 'script></body></html>';
    return { html, slots, listOwnership:syntax?mapping.listOwnership():[], headerLine: mapping.structure.headerLine, bodyStartLine: mapping.structure.bodyStartLine };
}

const mounts = new WeakMap();
const keyboardHandoffs = new WeakMap();
const historyTraceBatch = [];
let historyTraceTimer;
export function initializeSourceEditor(editor,offset){
    let composing=false;
    editor.addEventListener('compositionstart',()=>{composing=true;});
    editor.addEventListener('compositionend',()=>{composing=false;});
    // Blazor's delegated key handler must not close the textarea when an IME uses Escape.
    editor.addEventListener('keydown',e=>{
        if(e.key==='Escape'&&(composing||e.isComposing||e.keyCode===229))e.stopPropagation();
    });
    if(offset!==null)editor.setSelectionRange(offset,offset);
}

export function mountVisual(frame, html, dotnet, generation, figures = false, listEntries = [], restorePending = false, traceHistory = false) {
    const existing = mounts.get(frame);
    if (existing?.generation === generation) return existing.controller;
    existing?.controller.close();
    const { port1, port2 } = new MessageChannel();
    const flushTrace = ()=>{
        clearTimeout(historyTraceTimer); historyTraceTimer=undefined;
        if(historyTraceBatch.length)dotnet.invokeMethodAsync('HistoryFocusDiagnostic',historyTraceBatch.splice(0)).catch(()=>{});
    };
    const trace = (stage, details={})=>{
        if(!traceHistory)return;
        const active=document.activeElement;
        historyTraceBatch.push({session:generation,stage,state:{
            time:performance.timeOrigin+performance.now(), active:active?.tagName,
            frameActive:active===frame, hasFocus:document.hasFocus(),
            lease:keyboardHandoffs.has(frame), leaseGeneration:keyboardHandoffs.get(frame)?.generation??null, ...details
        }});
        if(historyTraceBatch.length>256)historyTraceBatch.shift();
        // Do not add interop traffic in the focus handoff itself.
        if(stage==='child-restored')flushTrace();
        else if(historyTraceTimer===undefined)historyTraceTimer=setTimeout(flushTrace,1500);
    };
    let latestQuoteRevision=0,latestDiagramRevision=0,latestBoundary=0, pendingFocus;
    const ready = new Promise((resolve) => {
        port1.onmessage = e => {
            if(e.data?.type==='history-focus-trace'){trace('child-restored',e.data.state);return;}
            if(e.data?.type==='history-focus-ready'&&pendingFocus){
                const request=pendingFocus;
                trace('restore-ready',{child:e.data.state});
                const handoff=keyboardHandoffs.get(frame);
                request.handoff=handoff;
                if(handoff)handoff.onCancel=()=>port1.postMessage({type:'history-focus-activate',keepFocus:false});
                const keepFocus=returnKeyboard(request.owner,true);
                port1.postMessage({type:'history-focus-activate',keepFocus});
                recoverySent?.(); request.resolve();
                return;
            }
            if(e.data?.type==='history-focus-complete'&&pendingFocus){
                if(keyboardHandoffs.get(frame)===pendingFocus.handoff)cancelKeyboardHandoff();
                pendingFocus=null;return;
            }
            if(e.data?.type==='cancel-inline-style'){
                dotnet.invokeMethodAsync('CancelInlineStyle',generation,e.data.id);return;
            }
            if (['table-layout','image-editor','inline-style'].includes(e.data?.type) && e.ports[0]) {
                const reply=e.ports[0];
                const rect=frame.getBoundingClientRect(),{raw,x,y}=e.data;
                const left=x==null?null:Math.round(rect.left+frame.clientLeft+x),top=y==null?null:Math.round(rect.top+frame.clientTop+y);
                const args=e.data.type==='image-editor'?['EditImageSource',generation,raw,e.data.index,e.data.caret,e.data.label,left,top,Math.round(e.data.width),e.data.field]:
                    e.data.type==='inline-style'?['ChooseInlineStyle',generation,e.data.id,raw,e.data.marker,e.data.opening,e.data.closing,left,top]:['EditTemplateTable',generation,raw,left,top];
                dotnet.invokeMethodAsync(...args)
                    .then(result=>reply.postMessage(result)).catch(()=>reply.postMessage(null)).finally(()=>reply.close());
                return;
            }
            if (e.data?.type === 'validate-table-source' && e.ports[0]) {
                const reply=e.ports[0];
                dotnet.invokeMethodAsync('ValidateTableSource',generation,e.data.raw,e.data.context)
                    .then(valid=>reply.postMessage(valid)).catch(()=>reply.postMessage(null)).finally(()=>reply.close());
                return;
            }
            if (e.data?.type === 'edit-figure' && e.ports[0]) {
                const reply=e.ports[0];
                if (!figures) { reply.postMessage(null);reply.close();return; }
                dotnet.invokeMethodAsync('EditFigure',generation,e.data.target??null,e.data.draft??null)
                    .then(value=>reply.postMessage(value)).catch(()=>reply.postMessage(null)).finally(()=>reply.close());
                return;
            }
            if (e.data?.type === 'color-code') {
                const {id, revision, listing}=e.data;
                if (typeof listing?.text === 'string' && listing.text.length <= 1048576)
                    dotnet.invokeMethodAsync('ColorLiveCode',generation,listing,null)
                        .then(html=>port1.postMessage({type:'colored-code',id,revision,html})).catch(()=>{});
                return;
            }
            if (e.data?.type === 'refresh-quotes') {
                const {revision, sites}=e.data;
                if(!Number.isSafeInteger(revision)||revision<=latestQuoteRevision||!Array.isArray(sites)||sites.length>64)return;
                latestQuoteRevision=revision;
                import('./file-preview.js').then(async ({prepareDocument})=>{
                    const prepared=await Promise.all(sites.map(site=>prepareDocument('[source]\n----\n'+site.raw+'\n----',false,false,site.imagesDir,site.context)));
                    const edits=sites.map((site,i)=>({line:site.line,request:prepared[i].quoteTargets()[0]??null}));
                    // A multi-include replacement needs full-document parsing; reserve its original slot.
                    const mapped=edits.map((edit,i)=>({edit,i})).filter(item=>prepared[item.i].quoteTargets().length<=1);
                    if(revision!==latestQuoteRevision)return;
                    const results=await dotnet.invokeMethodAsync('ReadLiveQuotes',generation,revision,mapped.map(item=>item.edit));
                    if(!results||revision!==latestQuoteRevision)return;
                    const resolved=new Map(mapped.map((item,i)=>[item.i,results[i]]));
                    await Promise.all(prepared.map(async (doc,i)=>{
                        const site=sites[i], result=resolved.get(i);
                        if(!Number.isSafeInteger(site.id))return;
                        const excerpts=result?[result.text]:[], hints=result?[{succeeded:result.succeeded,extension:result.extension}]:[];
                        const colors=await Promise.all(doc.codeListings(excerpts).map(listing=>
                            dotnet.invokeMethodAsync('ColorLiveCode',generation,{...listing,...site.format},hints).catch(()=>null)));
                        const targets=doc.imageTargets();
                        const images=targets.length?await dotnet.invokeMethodAsync('ReadLiveImages',generation,targets):{values:[],editableFigures:[]};
                        const parsed=new DOMParser().parseFromString(await doc.render(images.values,excerpts,true,colors,[],images.editableFigures),'text/html');
                        if(revision===latestQuoteRevision)port1.postMessage({type:'block-html',id:site.id,revision,html:parsed.body.innerHTML});
                    }));
                }).catch(()=>{});
                return;
            }
            if(e.data?.type==='refresh-diagrams'){
                const {revision,edits,sites}=e.data;
                if(!Number.isSafeInteger(revision)||revision<=latestDiagramRevision)return;
                latestDiagramRevision=revision;
                dotnet.invokeMethodAsync('LocateLiveDiagrams',generation,edits,sites).then(drawn=>{
                    if(revision===latestDiagramRevision)port1.postMessage({type:'diagram-images',revision,drawn:drawn??[]});
                }).catch(()=>{if(revision===latestDiagramRevision)port1.postMessage({type:'diagram-images',revision,drawn:[]});});
                return;
            }
            if(e.data?.type==='dismiss-table-selection'){
                dotnet.invokeMethodAsync('DismissTableOperation',generation).catch(()=>{});return;
            }
            if(e.data?.type==='table-selection'){
                const {id,raw,signature,row,column,x,y,context,tableCaption,caption}=e.data,rect=frame.getBoundingClientRect();
                dotnet.invokeMethodAsync('SelectTableOperation',generation,raw,signature,row,column,
                    Math.round(rect.x+frame.clientLeft+x),Math.round(rect.y+frame.clientTop+y),context??null,tableCaption??null,caption,e.data.endRow??row,e.data.endColumn??column,!!e.data.split)
                    .then(result=>port1.postMessage({type:'table-selection',id,result}))
                    .catch(()=>port1.postMessage({type:'table-selection',id}));return;
            }
            if(e.data?.type==='formatted-boundary'){
                const {id,raw,axis,at,head,signature,context,tableCaption,expectedCaption}=e.data;
                latestBoundary=id;
                (async()=>{
                    const spans=signature.map(row=>row.cells.map(c=>[c.colSpan,c.rowSpan]));
                    const edit=await dotnet.invokeMethodAsync('InsertFormattedTable',generation,raw,spans,axis,at,head);
                    if(!edit||latestBoundary!==id)return null;
                    const expected=structuredClone(signature);
                    const blank=tag=>({tag,colSpan:1,rowSpan:1,text:'',shape:''});
                    if(axis==='row')expected.splice(at,0,{section:'TBODY',cells:Array.from({length:edit.width},()=>blank('TD'))});
                    else expected.forEach((row,i)=>row.cells.splice(edit.physical[i],0,blank(row.cells[0].tag)));
                    // Verify before offering +. The same signature is checked again at save in the complete document.
                    const {prepareDocument,tableMatches}=await import('./file-preview.js');
                    const plan=await prepareDocument(edit.raw,false,false,'',context,null,{autoCaption:tableCaption});
                    const doc=new DOMParser().parseFromString(await plan.render([],[],true),'text/html');
                    return tableMatches(doc,expected,expectedCaption)?{edit,expected}:null;
                })().then(result=>{if(latestBoundary===id)port1.postMessage({type:'formatted-boundary',id,...result});},
                    ()=>port1.postMessage({type:'formatted-boundary',id}));return;
            }
            if (e.data?.type === 'render-block') {
                const {id,revision,raw}=e.data;
                if (typeof raw!=='string' || !Number.isSafeInteger(id) || !Number.isSafeInteger(revision)) return;
                import('./file-preview.js').then(async ({prepareDocument,tableMatches})=>{
                    const prepared=await prepareDocument(raw,false,false,typeof e.data.imagesDir==='string'?e.data.imagesDir:'',e.data.tableContext,null,e.data.isTable?{autoCaption:e.data.tableCaption}:null);
                    const targets=prepared.imageTargets();
                    const images=targets.length?await dotnet.invokeMethodAsync('ReadLiveImages',generation,targets):{values:[],editableFigures:[]};
                    const excerpts=[];
                    const colors=await Promise.all(prepared.codeListings(excerpts).map(listing=>
                        dotnet.invokeMethodAsync('ColorLiveCode',generation,listing,null).catch(()=>null)));
                    // Diagram images are resolved together from the entire edited document.
                    const parsed=new DOMParser().parseFromString(await prepared.render(images.values,excerpts,true,colors,[],images.editableFigures),'text/html');
                    if(e.data.tableExpected&&!tableMatches(parsed,e.data.tableExpected,e.data.expectedCaption)){
                        port1.postMessage({type:'table-invalid',id,revision});return;
                    }
                    port1.postMessage({type:'block-html',id,revision,html:parsed.body.innerHTML});
                }).catch(()=>{ if(e.data.tableExpected)port1.postMessage({type:'table-invalid',id,revision}); });
                return;
            }
            if(e.data?.type==='metadata-destination'){
                const {token,ownerLine,line,part,offset,row,column}=e.data;
                dotnet.invokeMethodAsync('MetadataDestination',generation,token,ownerLine,line,part,offset,row,column,frame.clientHeight,e.data.hit??null).catch(()=>{});return;
            }
            if(e.data?.type==='metadata-position'){
                const v=e.data,box=frame.getBoundingClientRect();
                dotnet.invokeMethodAsync('PositionElementMetadata',generation,v.token,Math.round(box.left+frame.clientLeft+v.x),
                    Math.round(box.top+frame.clientTop+v.y),Math.round(v.width),Math.round(v.height),
                    Math.round(box.top+frame.clientTop),Math.round(box.top+frame.clientTop+frame.clientHeight),Math.round(v.scroll)).catch(()=>{});return;
            }
            if(e.data?.type==='edit-list-entry'){
                const {line,part,offset}=e.data;
                dotnet.invokeMethodAsync('OpenListEntry',generation,line,part,offset,frame.clientHeight,e.data.beforeFrame).catch(()=>{});return;
            }
            if(e.data?.type==='edit-element-metadata'){
                dotnet.invokeMethodAsync('OpenElementMetadata',generation,e.data.line,frame.clientHeight,e.data.hit??null).catch(()=>{});return;
            }
            if (e.data === 'save-document') { dotnet.invokeMethodAsync('SaveLiveDocument', generation).catch(() => {}); return; }
            if(e.data?.type==='list-retag'){
                const {line,part,beforeFrame,timeline,focus}=e.data;
                dotnet.invokeMethodAsync('RenderLiveListTag',generation,line,part,timeline,beforeFrame,focus)
                    .then(ok=>{if(ok!==true)port1.postMessage('resume');}).catch(()=>port1.postMessage('resume'));
                return;
            }
            if(e.data?.type==='list-structure'){
                const {line,part,action,start,end,relativeLine,blockRaw,beforeFrame}=e.data;
                dotnet.invokeMethodAsync('EditLiveList',generation,line,part,action,start,end,relativeLine,blockRaw,e.data.viewportY,beforeFrame)
                    .then(ok=>{if(ok!==true)port1.postMessage('resume');}).catch(()=>port1.postMessage('resume'));
                return;
            }
            if(e.data?.type==='list-history'){
                trace('history-request',{reverse:e.data.reverse,child:e.data.diagnostic});
                dotnet.invokeMethodAsync('LiveListHistory',generation,e.data.reverse===true,e.data.redo??null,e.data.branchChanged===true,e.data.viewportY)
                    .then(ok=>{if(ok!==true)port1.postMessage('resume');}).catch(()=>port1.postMessage('resume'));
                return;
            }
            if (typeof e.data !== 'boolean') return;
            resolve();
            dotnet.invokeMethodAsync('VisualDirty', generation, e.data).catch(() => {});
        };
    });
    function connect(e) {
        if (e.source !== frame.contentWindow || e.data !== 'ascii-visual-ready') return;
        window.removeEventListener('message', connect);
        frame.contentWindow.postMessage({type:'ascii-visual-connect',figures,listEntries,traceHistory}, '*', [port2]);
    }
    window.addEventListener('message', connect);
    frame.srcdoc = html;
    let recoverySent;
    const recoveryReady = restorePending ? new Promise(resolve=>recoverySent=resolve) : Promise.resolve();
    function cancelKeyboardHandoff() {
        const handoff = keyboardHandoffs.get(frame);
        handoff?.cancel();
        return handoff;
    }
    function returnKeyboard(owner, retain=false) {
        trace("return-before",{ownerActive:document.activeElement===owner});
        const handoff = retain ? keyboardHandoffs.get(frame) : cancelKeyboardHandoff();
        if (!document.hasFocus() || retain && handoff?.owner!==owner) {trace("return-after",{keepFocus:false});return false;}
        const active = document.activeElement;
        // Native accessibility/iframe replacement can release DOM focus to BODY
        // without a user leaving the editor. Only a retained handoff may recover it.
        if (active === owner || active === document.body && handoff?.owner === owner)
            frame.focus({preventScroll:true});
        const keepFocus=document.activeElement===frame;trace("return-after",{keepFocus});
        return keepFocus;
    }
    const controller = {
        holdKeyboard(owner) {
            trace("hold-before",{ownerActive:document.activeElement===owner});
            cancelKeyboardHandoff();
            const active = document.activeElement;
            if (!document.hasFocus() || !(active === frame || active === owner ||
                owner.contains(active) && active.matches('textarea.element-metadata-editor'))) {trace('hold-rejected');return;}
            const abort = new AbortController();
            const handoff = {owner,generation,cancel(reason="release"){
                trace("lease-cancel",{reason});abort.abort(); keyboardHandoffs.delete(frame);
                if(reason!=="release")handoff.onCancel?.();
            }};
            const cancel=reason=>handoff.cancel(reason);
            keyboardHandoffs.set(frame,handoff);
            const options = {capture:true,signal:abort.signal};
            document.addEventListener('pointerdown', e=>{if(e.target!==frame)cancel('pointerdown');}, options);
            document.addEventListener('focusin', e=>{
                if(e.target!==owner&&e.target!==frame&&e.target!==document.body)cancel('focusin');
            }, options);
            document.addEventListener('keydown', e=>{if(e.key==='Tab')cancel('Tab');}, options);
            owner.focus({preventScroll:true});
            trace("hold-after",{ownerActive:document.activeElement===owner});
        },
        returnKeyboard,
        read() {
            return new Promise((resolve, reject) => {
                const query = new MessageChannel();
                let expired = false;
                const timer = setTimeout(() => { expired = true; query.port1.close(); port1.postMessage('resume'); reject(Error('visual frame unavailable')); }, 5000);
                query.port1.onmessage = e => { clearTimeout(timer); query.port1.close(); resolve(e.data); };
                Promise.all([ready,recoveryReady]).then(() => { if (!expired) port1.postMessage(null, [query.port2]); });
            });
        },
        insertElement(kind) { return Promise.all([ready,recoveryReady]).then(()=>port1.postMessage({type:'insert-element',kind})); },
        focusListItem(focus,redo=null,beforeFrame=null,keyboardOwner=null) {
            return ready.then(()=>{
                trace('restore-send',{guardFocus:!!keyboardOwner,beforeFrame:!!beforeFrame,redoCount:redo?.length??null,line:focus.line,part:focus.part,displayOnly:!!focus.displayOnly});
                const request={type:'focus-list-item',focus,redo,beforeFrame,guardFocus:!!keyboardOwner};
                if(keyboardOwner){
                    // Hydrate the replacement while the article still owns the keyboard.
                    // Focusing an inert frame can report parent focus before its child is focusable.
                    return new Promise(resolve=>{pendingFocus={owner:keyboardOwner,resolve};port1.postMessage(request);});
                }
                port1.postMessage(request);recoverySent?.();
            });
        },
        applyAppearance(layout) {
            return new Promise((resolve, reject) => {
                const query=new MessageChannel();
                let expired=false;
                const timer=setTimeout(()=>{expired=true;query.port1.close();reject(Error('appearance frame unavailable'));},5000);
                query.port1.onmessage=e=>{clearTimeout(timer);query.port1.close();resolve(e.data===true);};
                ready.then(()=>{if(!expired)port1.postMessage({type:'appearance',layout},[query.port2]);});
            });
        },
        resume() { port1.postMessage('resume'); },
        metadataSpace(height,line,token,focus,part=null) { return ready.then(()=>port1.postMessage({type:'metadata-space',height,line,token,focus,part})); },
        metadataScroll(scroll) { return ready.then(()=>port1.postMessage({type:'metadata-scroll',scroll})); },
        close(preserveKeyboard = false) {
            trace("close",{preserveKeyboard});
            if (!preserveKeyboard) cancelKeyboardHandoff();
            pendingFocus?.resolve();pendingFocus=null;
            window.removeEventListener('message', connect);
            port1.close();
            if (mounts.get(frame)?.controller === controller) mounts.delete(frame);
        }
    };
    mounts.set(frame, { generation, controller });
    return controller;
}
