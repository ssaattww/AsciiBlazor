// Runs inside the opaque preview frame. Only parser-issued source anchors become editable.
export function syntaxFrame({headerLine, empty, tailTableContext, insertions: catalog}, tableGrid, tableSignature, replaceAppearance, recoveringHistory = false) {
    // Ordinary frames can accept edits before the host handshake. Only a frame
    // awaiting authoritative history is unavailable until that data is applied.
    if(recoveringHistory){document.body.inert=true;document.body.setAttribute("aria-busy","true");}
    function finishInitialRecovery(){
        if(!recoveringHistory)return;
        recoveringHistory=false;document.body.inert=false;document.body.removeAttribute("aria-busy");
    }
    const groups = [], undo = [], redo = [], listRegions = [];
    let localBranchChanged = false, traceHistory = false;
    const focusTrace=()=>({time:performance.timeOrigin+performance.now(),activeTag:document.activeElement?.tagName,hasFocus:document.hasFocus(),inert:document.body.inert,textarea:!!document.querySelector("textarea"),editorFocused:document.activeElement?.tagName==="TEXTAREA"});
    let port, active, helper, lastCaret, pendingHistoryFocus, listRequestFocus, composing = false, pointerTransfer = false, listPending = false, nextId = 0, revision = 0;
    const pending = new Map();
    let deferredLayout, quoteRefreshQueued = false;
    let diagramRevision=0, diagramTimer, diagramSignature;
    const names = {heading:'見出し', paragraph:'段落', cell:'表のセル', quote:'引用本文', item:'項目','list-text':'項目本文','block-text':'ブロック本文', code:'コード',image:'画像',range:'原文'};
    const insertions = new Map(catalog.map(item=>[item.key,item]));
    let figuresAvailable=false;
    function editFigure(target,draft=null) {
        const channel=new MessageChannel();
        document.body.inert=true;
        return new Promise(resolve=>{
            channel.port1.onmessage=e=>{channel.port1.close();document.body.inert=false;resolve(e.data);};
            port.postMessage({type:'edit-figure',target,draft},[channel.port2]);
        });
    }
    const parts = value => value.match(/^(={1,6} |\* |\. )?(.*)$/su);
    const groupValue = g => g.blocks.filter(b=>b.raw.length && b.raw!==b.placeholder).map(b=>b.raw).join('\n\n');
    function tableChecks(g){
        const checks=[];let line=0;
        for(const b of g.blocks.filter(b=>b.raw.length&&b.raw!==b.placeholder)){
            if(b.tableExpected)checks.push({raw:b.raw,expected:b.tableExpected,context:g.tableContext,relativeLine:line,caption:b.tableCaptionExpected});
            line+=b.raw.split('\n').length+1;
        }
        return checks;
    }
    function changes(from=groups) {
        return from.filter(g => groupValue(g)!==g.original).map(g => ({
            line:g.line, part:g.part, text:groupValue(g),
            ...(g.tableRange&&g.blocks[0]?.lineMap?{lineMap:g.blocks[0].lineMap}:{}),
            ...(g.blocks.some(b=>b.tableExpected)?{tableChecks:tableChecks(g)}:{}),
            operation:g.tail ? 'end' : !g.blocks.length ? 'join' : g.kind==='code' ? 'code' : g.kind==='image'?(g.blocks.length>1?'image-blocks':'image'):g.kind==='range'?'range':g.literal ? null : 'replace'
        }));
    }
    function dirty() { port?.postMessage(changes().length!==0); if(!active)refreshDiagrams(); }
    function diagramSites(){
        const sites=[];
        for(const g of groups){
            let relativeLine=0;
            for(const b of g.blocks){
                if(!b.raw||b.raw===b.placeholder)continue;
                for(const [index,node] of [...b.el.querySelectorAll('[data-diagram-line]')].entries()){
                    sites.push({node,b,site:{id:b.id,index,line:g.line,part:g.part,blockRaw:b.raw,relativeLine,diagramLine:Number(node.dataset.diagramLine)}});
                }
                relativeLine+=b.raw.split('\n').length+1;
            }
        }
        return sites;
    }
    function refreshDiagrams(){
        if(!port)return;
        const sites=diagramSites();
        if(!sites.length && diagramSignature===undefined)return;
        if(!sites.length){diagramSignature=undefined;++diagramRevision;clearTimeout(diagramTimer);return;}
        const edits=changes();
        const signature=JSON.stringify([edits,sites.map(x=>x.site)]);
        if(signature===diagramSignature)return;
        diagramSignature=signature;
        const token=++diagramRevision;
        clearTimeout(diagramTimer);
        diagramTimer=setTimeout(()=>{
            if(token!==diagramRevision)return;
            port.postMessage({type:'refresh-diagrams',revision:token,edits,sites:sites.map(x=>x.site)});
        },100);
    }
    function updateDiagram(node,text,value){
        const pre=document.createElement('pre');pre.textContent=text;
        const hint=document.createElement('p');hint.textContent=value;
        if(typeof value==='string'&&/^data:image\/svg\+xml;base64,/.test(value)){
            const image=document.createElement('img'); image.alt='Mermaid フローチャート';
            image.addEventListener('error',()=>{if(image.parentElement===node){hint.textContent='作図画像を表示できません。';node.replaceChildren(hint,pre);}}, {once:true});
            image.src=value;node.replaceChildren(image);
        }else node.replaceChildren(hint,pre);
    }
    function requestColor(b) {
        if (!port || !b.group.codeFormat) return;
        const input = active?.block===b ? active.input : null;
        input?.classList.remove('colored-input');
        b.el.querySelector('.code-mirror')?.remove();
        if (input && composing) return;
        b.colorRevision=++revision;
        port.postMessage({type:'color-code',id:b.id,revision:b.colorRevision,listing:{...b.group.codeFormat,text:b.raw}});
    }
    // Commit citation states at the display boundary (including Undo/Redo).
    // The host recomputes the shared quota in document order, not edit order.
    function refreshQuotes() {
        if(!port||quoteRefreshQueued)return;
        quoteRefreshQueued=true;
        queueMicrotask(()=>{
            quoteRefreshQueued=false;
            const token=++revision,sites=[];
            for(const g of groups.filter(g=>g.quoteDirective)){
                const b=g.blocks[0];
                g.quoteChanged=true;
                if(b){b.revision=token;pending.set(b.id,{b,raw:g.quoteRaw});}
                sites.push({id:b?.id,line:g.line,raw:g.quoteRaw,format:g.quoteFormat,imagesDir:g.imagesDir,context:g.tableContext});
            }
            port.postMessage({type:'refresh-quotes',revision:token,sites});
        });
    }
    function notify(b) {
        if (b.group.quoteDirective) return;
        const token = ++revision;
        b.revision=token;
        if (!port || !b.raw || b.group.literal&&b.group.kind!=='range' || b.raw===b.group.original&&!b.group.quoteChanged) return;
        pending.set(b.id,{b,raw:b.raw});
        port.postMessage({type:'render-block', id:b.id, revision:token, raw:b.raw,imagesDir:b.imagesDir??b.group.imagesDir,tableExpected:b.tableExpected,expectedCaption:b.tableCaptionExpected,isTable:b.group.tableRange,tableCaption:b.group.tableCaption,tableContext:b.group.paragraphRange||b.tableExpected||b.group.tableRange||/^\[cols=.*\]\n\|===/.test(b.raw)?b.group.tableContext:null});
    }
    const off = () => { if (helper) { helper.remove(); helper=null; } };
    function label(b) {
        const g=b.group;
        return g.tail ? '文書末尾の入力位置' : (names[g.kind]||'本文')+' '+(g.line+1)+' 行目'+(g.part?' '+g.part+' 番目':'');
    }
    const cellName=(cell,value)=>value||'空のセル ('+(cell.parentElement.rowIndex+1)+' 行 '+(cell.cellIndex+1)+' 列)';
    function syncFigureHandle(image){
        const existing=image.nextElementSibling?.matches('button.drawio-handle')?image.nextElementSibling:null;
        if(!figuresAvailable||!image.hasAttribute('data-editable-diagram')){existing?.remove();return;}
        if(existing)return;
        const button=document.createElement('button');
        button.type='button';button.className='drawio-handle';button.textContent='図を編集';image.after(button);
    }
    // Keep the button free of authored text: copying a cell or comparing its
    // rendered value must never include the pencil icon.
    function showCellValueAction(cell){
        const button=document.createElement('button');
        button.type='button';button.className='table-value-action';button.tabIndex=-1;
        button.ariaLabel=(cell.parentElement.rowIndex+1)+' 行 '+(cell.cellIndex+1)+' 列の値を編集';
        button.title=button.ariaLabel;cell.append(button);
    }
    function paint(b) {
        paintContent(b);
        if(b.group.quoteDirective){
            const button=document.createElement('button');
            button.type='button';button.className='quote-range-action';button.textContent='引用元・範囲を変更';
            button.onclick=e=>{e.stopPropagation();edit(b,0);};
            b.el.append(button);
        }
        for(const image of b.el.querySelectorAll('img[data-editable-diagram]'))syncFigureHandle(image);
        // A newly restored block must not reuse a picture allocated by an older document quota.
        if(port)for(const node of b.el.querySelectorAll('[data-diagram-line]')){
            if(node.querySelector('img'))updateDiagram(node,b.raw,'作図を更新中…');
        }
        const table=localTable(b);
        b.el.classList.toggle('editable-table',!!table);
        if(table){
            const grid=tableGrid(b.raw,table);
            for(const row of table.rows)for(const cell of row.cells){
                cell.tabIndex=0;cell.setAttribute('aria-label',cellName(cell,cell.textContent.trim()));
                if(grid?.canEditCell(row.rowIndex,cell.cellIndex))showCellValueAction(cell);
            }
        }
        if(b.el.parentElement?.tagName==='LI')b.el.parentElement.setAttribute('aria-label',b.el.textContent);
        if(port && b.el.querySelector('[data-diagram-line]')){diagramSignature=undefined;refreshDiagrams();}
    }
    // Map the rendered label to its parser-identified physical source segment.
    function listLabelParts(g,raw){
        if(g.listPrefix||g.callout){
            const marker=g.callout?/^<(?:[0-9]+|\.)>[ \t]+/:/^[ \t]*(?:\*+|\.+)[ \t]+(?:\[([xX *])\][ \t]+)?/;
            const m=raw.match(marker);
            if(m){
                const lead=m[1]?(m[1]===' '?'❏ ':'✓ '):'';
                const body=raw.slice(m[0].length);
                return {text:lead+(body==='{empty}'?'\u200b':body),offset:m[0].length,lead:lead.length};
            }
        }else if(g.termDelimiter){
            const delimiter=raw.match(/(?::{2,4}|;;)$/)?.[0];
            if(delimiter)return {text:raw.slice(0,-delimiter.length),offset:0,lead:0};
        }
        return {text:raw,offset:0,lead:0};
    }
    function paintContent(b) {
        const g=b.group, host=b.el;
        if(g.cell)g.cell.setAttribute('aria-label',b.raw);
        host.replaceChildren();
        if(b.invalidTable===b.raw&&b.tableExpected){
            const warning=document.createElement('small');warning.setAttribute('role','status');
            warning.textContent='入力した記法は表のセルや構造を変更します。取り消すか、AsciiDoc構文を編集してください。';
            const button=document.createElement('button');button.type='button';button.textContent='AsciiDoc構文を編集';
            button.onclick=e=>{e.stopPropagation();edit(b,0);};
            const draft=document.createElement('pre');draft.textContent=b.raw;host.append(warning,button,draft);return;
        }
        if (g.kind==='range'&&g.sourceOnly){
            const hint=document.createElement('small');hint.textContent=g.regionLabel+'：'+(b.raw.split('\n')[0]||'空行').slice(0,64);host.append(hint);return;
        }
        if (g.quoteDirective && g.quoteRaw!==b.raw){g.quoteRaw=b.raw;g.quoteChanged=true;refreshQuotes();}
        if (!g.quoteChanged && b.raw===g.original && g.blocks.length===1 && g.originalNode) {
            host.append(g.originalNode.cloneNode(true)); return;
        }
        if (b.html!==undefined && b.rendered===b.raw) {
            // Generated by the trusted parent's Asciidoctor allow-list pipeline; no authored attributes.
            const tpl=document.createElement('template'); tpl.innerHTML=b.html;
            // Asciidoctor wraps a reparsed paragraph in "<div>\n<p>…</p>\n</div>".
            // Only the two outer layout newlines are absent from the source.
            const shell=tpl.content.firstChild;
            if((g.kind==='paragraph'||g.paragraphRange) && tpl.content.childNodes.length===1 && shell.tagName==='DIV'){
                const [before,paragraph,after]=shell.childNodes;
                if(shell.childNodes.length===3 && paragraph.tagName==='P' && before.nodeType===Node.TEXT_NODE &&
                    before.data==='\n' && after.nodeType===Node.TEXT_NODE && after.data==='\n'){
                    before.remove();after.remove();
                }
            }
            if(g.kind==='image'&&g.originalNode?.querySelector('.content, img')){
                const preserved=g.originalNode.cloneNode(true), old=preserved.querySelector('img'), image=tpl.content.querySelector('img');
                if(old&&image){old.replaceWith(image);host.append(preserved);return;}
            }
            if (g.region && /^[*.] /.test(b.raw) && tpl.content.querySelector('li>p:only-child')) host.append(tpl.content.querySelector('li>p'));
            else host.append(tpl.content); return;
        }
        if(g.quoteDirective && /^include::[^\r\n]+\[.*\]$/.test(b.raw)){
            const status=document.createElement('small');status.setAttribute('role','status');status.textContent='引用を取得中…';
            host.append(status);return;
        }
        const [,prefix,body]=parts(b.raw);
        const tag=g.literal?'span':prefix?.startsWith('=')?'h'+(prefix.length-1):'p';
        const node=document.createElement(g.kind==='code'?'code':tag);
        node.textContent=(g.kind==='list-text'?listLabelParts(g,b.raw).text:g.literal?b.raw:body)||'\u200b';
        host.append(node);
        if (g.codeFormat) { if (b.coloredRaw===b.raw && typeof b.coloredHtml==='string') node.innerHTML=b.coloredHtml; else requestColor(b); }
        if ((g.kind==='cell'||g.kind==='quote') && (!/^[\p{L}\p{N}（「『(][\p{L}\p{M}\p{N} （）「」『』()、。！？・，．,.!?]*$/u.test(b.raw) || /^\d+\. | $/.test(b.raw))) {
            const warning=document.createElement('small');
            warning.setAttribute('role','status');warning.textContent='この欄には一行の通常の文章を入力してください。';
            host.append(warning);
        }
        notify(b);
    }
    // Before the first save, a newly inserted table belongs to a single document
    // edit. Resolve a plain cell by row/column, and change only its authored text.
    function localTable(b) {
        // A locally inserted template has no parser anchor until the first save.
        if(!b.group.tableRange&&(b.group.literal||!/^\[cols="1(?:,1)*"\]\n\|===\n/.test(b.raw)))return null;
        return b.el.querySelector('table');
    }
    function editInsertedCell(b,cell,caret=null){
        if(!cell)return false;
        const table=cell.closest('table');
        if(table!==localTable(b))return false;
        const ri=cell.parentElement.rowIndex,ci=cell.cellIndex;
        const found=tableGrid(b.raw,table)?.cellAt(ri,ci);
        if(!found)return false;
        const {start,value}=found;
        finish(active?.block===b&&active.cellStart!==undefined);
        if(!cell.isConnected)return false;
        const expected=b.tableExpected??tableSignature(table), caption=table.caption?.textContent??'';
        const input=document.createElement('textarea');input.className='live-input';input.rows=1;
        input.setAttribute('aria-label',(ri+1)+' 行 '+(ci+1)+' 列のセル');input.value=value;
        const prefix=b.raw.slice(0,start), suffix=b.raw.slice(start+value.length), original=b.raw;
        const warning=document.createElement('small');warning.setAttribute('role','status');warning.hidden=true;
        cell.replaceChildren(input,warning);active={block:b,input,initial:original,cellStart:start,cellWarning:warning};
        let accepted=value;
        const unsafe=text=>/[\\|\r\n]/.test(text||'');
        const explain=()=>{warning.textContent='区切りやバックスラッシュは表の余白をクリックし、表全体の原文で入力してください。';warning.hidden=false;};
        const save=()=>{
            if(unsafe(input.value)){
                if(!composing){const caret=input.selectionStart;input.value=accepted;input.setSelectionRange(caret,caret);explain();}
                return;
            }
            accepted=input.value;warning.hidden=true;
            const old=snapshot(b.group);b.raw=prefix+accepted+suffix;
            b.tableCaptionExpected=caption;
            b.tableExpected=expected.map((row,r)=>r!==ri?row:{...row,cells:row.cells.map((cell,c)=>c!==ci?cell:{...cell,text:accepted.trim()})});
            if(!composing)record(b.group,old,snapshot(b.group),b.group.blocks.indexOf(b),start);dirty();
        };
        input.addEventListener('beforeinput',e=>{if(!e.isComposing&&(e.inputType==='insertParagraph'||e.inputType==='insertLineBreak'||unsafe(e.data))){e.preventDefault();explain();}});
        input.addEventListener('paste',e=>{if(unsafe(e.clipboardData?.getData('text/plain'))){e.preventDefault();explain();}});
        input.addEventListener('input',save);
        let composition;
        input.addEventListener('compositionstart',()=>{composing=true;composition=snapshot(b.group);});
        input.addEventListener('compositionend',()=>{save();composing=false;if(unsafe(input.value))save();if(composition)record(b.group,composition,snapshot(b.group),b.group.blocks.indexOf(b),start);composition=null;finishUnfocused();});
        input.addEventListener('blur',()=>queueMicrotask(finishUnfocused));
        input.addEventListener('keydown',e=>{
            if(composing||e.isComposing)return;
            if(e.key==='ContextMenu'||e.shiftKey&&e.key==='F10'){e.preventDefault();tableMenu(b,cell);return;}
            if(e.key==='Escape'){e.preventDefault();input.value=value;save();finish();b.el.focus();}
            else if(e.key==='Enter'){e.preventDefault();finish();b.el.focus();}
        });
        input.focus({preventScroll:true});if(caret===null)input.select();else input.setSelectionRange(caret,caret);return true;
    }

    const tick=String.fromCharCode(96);
    const inlineMarkers={STRONG:['**','*'],EM:['__','_'],CODE:[tick+tick,tick],MARK:['##','#'],SUP:['^'],SUB:['~']};
    // Project only markup already identified by Asciidoctor's rendered elements.
    // Every character and marker must agree with the complete original paragraph;
    // the DOM positions distinguish equal-looking tokens without a text search.
    function inlineProjection(b,target=null){
        if(!['heading','paragraph','item'].includes(b.group.kind)&&!b.group.paragraphRange)return null;
        let raw=parts(b.raw)[1]?.length||0, visible=0, candidate;
        const positions=[raw];
        function consume(value){
            if(!b.raw.startsWith(value,raw))return false;
            raw+=value.length;return true;
        }
        function walk(n){
            if(n.nodeType===Node.TEXT_NODE){
                const start=raw;
                if(!consume(n.data))return false;
                for(let i=0;i<=n.data.length;i++)positions[visible+i]=start+i;
                visible+=n.data.length;return true;
            }
            if(n.nodeType!==Node.ELEMENT_NODE)return false;
            if(n.tagName==='BR')return consume(' +');
            const role=['underline','line-through'].find(r=>n.classList.contains(r));
            const choices=inlineMarkers[n.tagName]||(role?['##','#']:null);
            if(!choices&&!/^(?:P|DIV|SPAN|H[1-6])$/.test(n.tagName))return false;
            const start=raw, attribute=role?'[.'+role+']':'';
            if(!consume(attribute))return false;
            const marker=choices?.find(m=>b.raw.startsWith(m,raw))||'';
            if(choices&&!marker||!consume(marker))return false;
            const contentStart=raw;
            if(![...n.childNodes].every(walk))return false;
            if(!consume(marker))return false;
            if((n===target||start===target)&&marker)candidate={node:n,start,end:raw,marker:role?'.'+role:marker,opening:attribute+marker,closing:marker,contentStart};
            return true;
        }
        return [...b.el.childNodes].every(walk)&&raw===b.raw.length?{positions,candidate}:null;
    }
    function formattedToken(b,target){
        return target?inlineProjection(b,target)?.candidate??null:null;
    }
    function editInline(b,node,token,offset){
        const {start,end,marker}=token, original=b.raw.slice(start,end);
        const prefix=b.raw.slice(0,start),suffix=b.raw.slice(end);
        finish(active?.block===b);
        // finish can repaint the former editor; discard a now-detached target.
        if(!node.isConnected){edit(b,null);return;}
        const holder=document.createElement('span'), input=document.createElement('textarea');
        holder.className='inline-raw';input.className='live-input';input.rows=1;input.spellcheck=false;
        input.setAttribute('aria-label',marker?'文字装飾の AsciiDoc 構文':'画像の AsciiDoc 構文');input.value=original;
        node.replaceWith(holder);holder.append(input);
        active={block:b,input,initial:original,inline:{start,prefix,suffix,holder,node,marker,opening:token.opening??marker,closing:token.closing??marker}};
        const width=()=>{input.style.width=(Math.min(72,Math.max(5,[...input.value].length+2)))+'ch';};
        const update=()=>{const old=snapshot(b.group);b.raw=prefix+input.value+suffix;
            if(!composing)record(b.group,old,snapshot(b.group),b.group.blocks.indexOf(b),start+input.selectionStart);width();dirty();};
        let composition;
        input.addEventListener('input',update);
        input.addEventListener('compositionstart',()=>{composing=true;composition=snapshot(b.group);});
        input.addEventListener('compositionend',()=>{composing=false;update();if(composition)record(b.group,composition,snapshot(b.group),b.group.blocks.indexOf(b),start);composition=null;finishUnfocused();});
        input.addEventListener('blur',()=>queueMicrotask(finishUnfocused));
        input.addEventListener('keydown',e=>{
            if(composing||e.isComposing)return;
            if(e.key==='ContextMenu'||e.shiftKey&&e.key==='F10'){e.preventDefault();showHelper();return;}
            if(e.key==='Escape'){e.preventDefault();if(helper){off();input.focus();return;}finish();b.el.focus();}
            if(e.key==='Enter'&&!e.shiftKey){e.preventDefault();finish();b.el.focus();}
        });
        if(!marker)imageFields(b,input,0,holder);
        input.focus({preventScroll:true});const caret=Math.min(original.length,Math.max(0,(offset??start)-start));
        input.setSelectionRange(caret,caret);width();
    }
    function inlineStyleMenu(b,input){
        const part=active.inline, marker=part.marker;
        const sel=document.createElement('select');helper=sel;sel.setAttribute('aria-label','文字の装飾');
        for(const [m,n] of [['','通常'],['*','太字'],['**','太字（語中）'],['_','斜体'],['__','斜体（語中）'],[tick,'等幅'],[tick+tick,'等幅（語中）'],['#','目印'],['##','目印（語中）'],['~','下付き'],['^','上付き'],['.underline','下線'],['.line-through','取消線']])sel.add(new Option(n,m));
        sel.value=marker;sel.size=8;part.holder.append(sel);sel.focus();
        sel.addEventListener('change',()=>{
            const value=input.value;
            const {opening,closing}=part;
            if(!value.startsWith(opening)||!value.endsWith(closing)||value.length<opening.length+closing.length){off();input.focus();return;}
            const inner=value.slice(opening.length,closing.length?-closing.length:undefined), next=sel.value;
            part.opening=next.startsWith('.')?'['+next+']#':next;
            part.closing=next.startsWith('.')?'#':next;
            setText(part.opening+inner+part.closing,part.opening.length);part.marker=next;off();input.focus();
        });
        sel.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();off();input.focus();}});
        sel.addEventListener('blur',()=>queueMicrotask(()=>{if(helper===sel){off();finishUnfocused();}}));
    }

    let boundary, formatRequest, formatId=0;
    function clearBoundary(){
        boundary?.button.remove();boundary=null;
        if(formatRequest?.hint)formatRequest.cell.removeAttribute('title');
        formatRequest=null;
    }
    function tableChange(b,table,axis,index,remove){
        const grid=tableGrid(b.raw,table),next=grid?.change(axis,index,remove);
        if(next==null)return;
        finish(active?.block===b);
        const expected=structuredClone(b.tableExpected??tableSignature(table));
        const blank=tag=>({tag,colSpan:1,rowSpan:1,text:'',shape:''});
        if(axis==='row')expected.splice(index,Number(remove),...(remove?[]:[{section:'TBODY',cells:Array(grid.cols).fill(null).map(()=>blank('TD'))}]));
        else for(const row of expected)row.cells.splice(index,Number(remove),...(remove?[]:[blank(row.cells[0].tag)]));
        applyTableChange(b,next,expected,table.caption?.textContent??'');
    }
    function applyTableChange(b,next,expected,caption){
        finish(active?.block===b);off();clearBoundary();
        const old=snapshot(b.group);
        b.tableExpected=expected;b.tableCaptionExpected=caption;
        if(b.lineMap)b.lineMap=next.lineMap.map(i=>i<0?-1:b.lineMap[i]);
        b.raw=next.raw;
        record(b.group,old,snapshot(b.group),b.group.blocks.indexOf(b),0);
        paint(b);dirty();b.el.focus({preventScroll:true});
    }
    // A DOM cellIndex counts elements, not visual columns. Rows can start under a rowspan.
    const columnCache=new WeakMap();
    function logicalColumn(table,cell){
        if(columnCache.has(table))return columnCache.get(table)?.get(cell)??cell.cellIndex;
        if(!table.querySelector('[colspan]:not([colspan="1"]),[rowspan]:not([rowspan="1"])')){
            columnCache.set(table,null);return cell.cellIndex;
        }
        const positions=new WeakMap(),until=[];
        columnCache.set(table,positions);
        for(const row of table.rows){
            let col=0;
            for(const item of row.cells){
                while((until[col]??0)>row.rowIndex)col++;
                positions.set(item,col);
                for(let i=0;i<item.colSpan;i++)until[col++]=row.rowIndex+item.rowSpan;
            }
        }
        return positions.get(cell);
    }
    function edgeAt(table,cell,e){
        const rect=cell.getBoundingClientRect(),ri=cell.parentElement.rowIndex,ci=logicalColumn(table,cell);
        const tops=[[Math.abs(e.clientY-rect.top),'row',ri,rect.top],[Math.abs(e.clientY-rect.bottom),'row',ri+cell.rowSpan,rect.bottom],
            [Math.abs(e.clientX-rect.left),'column',ci,rect.left],[Math.abs(e.clientX-rect.right),'column',ci+cell.colSpan,rect.right]];
        const [dist,axis,at,edge]=tops.sort((a,z)=>a[0]-z[0])[0];
        return dist<=Math.min(6,(axis==='row'?rect.height:rect.width)/4)?{axis,at,edge}:null;
    }
    function hoverBoundary(b,e){
        if(boundary?.button.contains(e.target))return;
        if(helper||composing||e.buttons){clearBoundary();return;}
        const table=localTable(b);
        if(!table){clearBoundary();return;}
        let cell=e.target.closest('th,td');
        if(!cell){
            // A collapsed border or the outer gutter can hit the table/block, not a cell.
            const first=table.rows[0]?.cells[0],last=table.rows[table.rows.length-1]?.lastElementChild;
            if(!first||!last){clearBoundary();return;}
            const a=first.getBoundingClientRect(),z=last.getBoundingClientRect(),x=e.clientX,y=e.clientY;
            if(x<a.left-6||x>z.right+6||y<a.top-6||y>z.bottom+6){clearBoundary();return;}
            cell=document.elementFromPoint(Math.min(z.right-1,Math.max(a.left+1,x)),
                Math.min(z.bottom-1,Math.max(a.top+1,y)))?.closest('th,td');
        }
        if(cell?.closest('table')!==table){clearBoundary();return;}
        const hit=edgeAt(table,cell,e);
        if(!hit){clearBoundary();return;}
        const {axis,at,edge}=hit;
        if(boundary?.block===b&&boundary.button.isConnected&&boundary.axis===axis&&boundary.at===at&&boundary.cell===cell){
            // Follow the pointer along the same edge rather than leaving the + at its entry point.
            const box=b.el.getBoundingClientRect();
            if(axis==='row')boundary.button.style.left=e.clientX-box.left+'px';
            else boundary.button.style.top=e.clientY-box.top+'px';
            return;
        }
        const x=e.clientX,y=e.clientY;
        if(formatRequest?.cell===cell&&formatRequest.axis===axis&&formatRequest.at===at&&formatRequest.raw===b.raw){
            formatRequest.x=x;formatRequest.y=y;return;
        }
        clearBoundary();
        const ordinary=tableGrid(b.raw,table);
        if(ordinary?.layout){
            if(ordinary.can(axis,at,false))showBoundary(b,cell,axis,at,edge,x,y,()=>tableChange(b,table,axis,at,false));
            return;
        }
        if(!b.group.tableRange||active?.block===b||!port||table.tFoot)return;
        const id=++formatId;
        formatRequest={id,block:b,cell,axis,at,edge,x,y,raw:b.raw,caption:table.caption?.textContent??''};
        port.postMessage({type:'formatted-boundary',id,raw:b.raw,axis,at,head:table.tHead?.rows.length??0,
            signature:tableSignature(table),context:b.group.tableContext,tableCaption:b.group.tableCaption,expectedCaption:formatRequest.caption});
    }
    function showBoundary(b,cell,axis,at,edge,x,y,apply){
        const box=b.el.getBoundingClientRect(),button=document.createElement('button');
        button.type='button';button.className='table-boundary';button.textContent='＋';
        button.setAttribute('aria-label',(at+1)+(axis==='row'?' 行目に空行を挿入':' 列目に空列を挿入'));
        button.style.left=(axis==='column'?edge:x)-box.left+'px';
        button.style.top=(axis==='row'?edge:y)-box.top+'px';
        button.addEventListener('click',event=>{event.stopPropagation();apply();});
        b.el.append(button);boundary={block:b,button,cell,axis,at,edge};
    }
    // Pointer hit-testing and highlighting live with the DOM; C# validates the logical rectangle.
    let rangeStart, rangeEnd, dragging, swallowClick, selectedTableCell;
    function clearRange(){
        if(rangeStart)for(const c of rangeStart.closest('table')?.querySelectorAll('[data-span-selection]')??[])c.removeAttribute('data-span-selection');
        rangeStart=rangeEnd=dragging=null;
    }
    document.addEventListener('pointerdown',e=>{
        const cell=e.target.closest('td,th');
        if(e.button===2&&cell?.hasAttribute('data-span-selection'))return;
        clearRange();swallowClick=false;
        if(e.button===0&&cell&&!e.target.closest('textarea,input,button,select'))dragging=cell;
    },true);
    document.addEventListener('pointermove',e=>{
        if(!dragging||!(e.buttons&1))return;
        const table=dragging.closest('table'), cell=e.target.closest('td,th');
        if(!cell||cell.closest('table')!==table||cell===rangeEnd||(!rangeStart&&cell===dragging))return;
        rangeStart=dragging;rangeEnd=cell;
        const r1=dragging.parentElement.rowIndex,r2=cell.parentElement.rowIndex,c1=logicalColumn(table,dragging),c2=logicalColumn(table,cell);
        for(const r of table.rows)for(const c of r.cells){const col=logicalColumn(table,c);
            c.toggleAttribute('data-span-selection',r.rowIndex>=Math.min(r1,r2)&&r.rowIndex<=Math.max(r1,r2)&&col>=Math.min(c1,c2)&&col<=Math.max(c1,c2));}
        getSelection()?.removeAllRanges();
    },true);
    document.addEventListener('pointerup',e=>{if(e.button===0){swallowClick=!!rangeEnd;dragging=null;}},true);
    document.addEventListener('pointercancel',clearRange,true);
    document.addEventListener('click',e=>{if(swallowClick){swallowClick=false;e.preventDefault();e.stopImmediatePropagation();getSelection()?.removeAllRanges();}},true);
    document.addEventListener('keydown',e=>{if(e.key==='Escape')clearRange();},true);
    function clearTableSelection(){
        if(!selectedTableCell)return;
        selectedTableCell.cell.removeAttribute('data-table-selected');
        selectedTableCell=null;
        port.postMessage({type:'dismiss-table-selection'});
    }
    document.addEventListener('pointerdown',clearTableSelection,true);
    document.addEventListener('keydown',e=>{if(e.key==='Escape')clearTableSelection();},true);
    function tableMenu(b,cell,table=cell?.closest('table'),pair=null,showOperations=false){
        if(!table||table!==localTable(b))return;
        const ri=cell?.parentElement.rowIndex,ci=cell?.cellIndex;
        finish(active?.block===b);off();clearBoundary();
        const grid=tableGrid(b.raw,table);
        const range=!!(rangeEnd&&rangeEnd!==rangeStart&&cell?.hasAttribute('data-span-selection'));
        if(cell&&b.group.tableRange&&(range||pair||showOperations||!grid?.layout)){
            clearTableSelection();
            const id=++formatId,rect=cell.getBoundingClientRect(),caption=table.caption?.textContent??'';
            selectedTableCell={id,b,cell,raw:b.raw,caption};
            cell.setAttribute('data-table-selected','');
            if(pair&&!range){
                rangeStart=cell;rangeEnd=pair;
                cell.setAttribute('data-span-selection','');pair.setAttribute('data-span-selection','');
            }
            port.postMessage({type:'table-selection',id,raw:b.raw,signature:tableSignature(table),row:(range?rangeStart:cell).parentElement.rowIndex,column:logicalColumn(table,range?rangeStart:cell),
                endRow:(range?rangeEnd:pair??cell).parentElement.rowIndex,endColumn:logicalColumn(table,range?rangeEnd:pair??cell),split:!range&&!pair&&(cell.colSpan>1||cell.rowSpan>1),
                x:rect.left,y:rect.bottom,context:b.group.tableContext,tableCaption:b.group.tableCaption,caption});
            return;
        }
        // Keep the selected table visible while the menu owns focus.
        const menu=document.createElement('div');menu.className='table-cell-menu';menu.setAttribute('role','group');
        menu.setAttribute('aria-label','表の操作');helper=menu;
        const anchor=cell||table;
        const box=b.el.getBoundingClientRect(), rect=anchor.getBoundingClientRect();
        menu.style.left=Math.max(0,rect.left-box.left)+'px';menu.style.top=(rect.bottom-box.top)+'px';
        const action=(name,run,enabled=true)=>{
            const btn=document.createElement('button');btn.type='button';btn.textContent=name;btn.disabled=!enabled;
            btn.addEventListener('click',event=>{event.stopPropagation();run();});menu.append(btn);
        };
        if(grid?.layout&&cell){
            action(ri===0&&grid.head?'見出し行を保持':(ri+1)+' 行目を削除',
                ()=>tableChange(b,table,'row',ri,true),grid.can('row',ri,true));
            action((ci+1)+' 列目を削除',()=>tableChange(b,table,'column',ci,true),grid.can('column',ci,true));
            if(b.group.tableRange)action('セルを分割…',()=>tableMenu(b,cell,table,null,true));
        }else if(!grid?.layout){
            action('AsciiDoc構文を編集',()=>{off();edit(b,0);});
        }else{off();return;}
        menu.addEventListener('keydown',event=>{if(event.key==='Escape'){event.preventDefault();off();anchor.focus();}});
        menu.addEventListener('focusout',()=>queueMicrotask(()=>{if(helper===menu&&!pointerTransfer&&!menu.contains(document.activeElement))off();}));
        b.el.append(menu);menu.tabIndex=-1;(menu.querySelector('button:enabled')??menu).focus({preventScroll:true});
    }

    function refreshSourceOwners(g){
        if(g.sourceOwner===undefined)return;
        // Source attributes precede the first authored block. Splits and
        // insertions may share its editing group, not its attributes. Only a
        // contiguous run of same-kind list items still constitutes one list.
        const listMarker=b=>b?.raw.match(/^[*.] /)?.[0];
        const marker=listMarker(g.blocks[0]);
        let sameList=!!marker;
        for(const [i,b] of g.blocks.entries()){
            sameList=sameList&&listMarker(b)===marker;
            b.el.dataset.sourceOwner=i===0||sameList?g.sourceOwner:'';
        }
    }
    function add(g,raw,at,state=null) {
        const el=document.createElement(g.literal&&g.kind!=='range'?'span':'div');
        el.className='live-block'; el.tabIndex=0;
        el.dataset.liveLine=String(g.line);
        if(g.quoteDirective)el.dataset.quoteDirective='true';
        const b={group:g,el,raw,id:++nextId,lineMap:g.tableRange&&g.original===raw?raw.split('\n').map((_,i)=>i):null,...state};
        el.dataset.liveId=String(b.id);
        el.setAttribute('role','group');el.setAttribute('aria-label',label(b));
        if (g.blocks[at]) g.blocks[at].el.before(el);
        else if (at) g.blocks[at-1].el.after(el);
        else g.anchor.after(el);
        if(at===0&&g.originalNode?.dataset?.blockOrigin){
            el.dataset.blockOrigin=g.originalNode.dataset.blockOrigin;
            if(g.originalNode.dataset.metadataLine)el.dataset.metadataLine=g.originalNode.dataset.metadataLine;
            if(g.originalNode.dataset.blockSource)el.dataset.blockSource='true';
            el.dataset.originContext=g.originalNode.dataset.originContext??'';
            el.dataset.originLines=g.originalNode.dataset.originLines??'0';
            if(g.originalNode.dataset.metadataChildren)el.dataset.metadataChildren=g.originalNode.dataset.metadataChildren;
        }
        g.blocks.splice(at,0,b);refreshSourceOwners(g);paint(b);
        el.addEventListener('click',async event=>{
            if(helper?.contains(event.target)||active?.block===b&&(active.inline?active.inline.holder.contains(event.target):active.cellStart===undefined||event.target===active.input))return;
            if (!getSelection().isCollapsed) return;
            // Restore the previous inline token without replacing the newly clicked sibling.
            if(active?.inline && active.block===b)finish(true);
            if(g.definition){edit(b,0);return;}
            const image=event.target.closest('img')??event.target.closest('button.drawio-handle')?.previousElementSibling;
            if(figuresAvailable && event.target.closest('button.drawio-handle') && image?.hasAttribute('data-editable-diagram')){
                const target=image.dataset.editImageTarget;
                const result=await editFigure(target);
                if(!result?.ordinary){
                    if(result?.image){
                        function update(node){
                            if(node.dataset.editImageTarget!==target)return false;
                            node.src=result.image;node.toggleAttribute('data-editable-diagram',!!result.needsEditHandle);
                            if(node.isConnected)syncFigureHandle(node);
                            return true;
                        }
                        for(const node of document.querySelectorAll('img[data-edit-image-target]'))update(node);
                        for(const group of groups){
                            for(const node of group.originalNode?.querySelectorAll('img[data-edit-image-target]')??[])update(node);
                            for(const block of group.blocks){
                                if(!block.html?.includes('data-edit-image-target='))continue;
                                const cached=document.createElement('template');cached.innerHTML=block.html;
                                let changed=false;
                                for(const node of cached.content.querySelectorAll('img[data-edit-image-target]'))if(update(node))changed=true;
                                if(changed)block.html=cached.innerHTML;
                            }
                        }
                    }
                    return;
                }
            }
            const cell=event.target.closest('td,th');
            if(cell&&el.contains(cell)){
                const owner=localTable(b);if(!owner?.contains(cell))return;
                if(cell.closest('table')===owner && event.target.closest('button.table-value-action') && editInsertedCell(b,cell,0))return;
                edit(b,0);return;
            }
            if(localTable(b)){edit(b,0);return;}
            const point=document.caretRangeFromPoint?.(event.clientX,event.clientY);
            let offset=0;
            if (point && el.contains(point.startContainer)) {
                const r=document.createRange();r.selectNodeContents(el);r.setEnd(point.startContainer,point.startOffset);
                offset=rawOffset(b,r.toString().length);
            }
            const parsed=image&&image.dataset.editImageTarget?imageMacros(b.raw):[];
            const candidates=parsed.map((m,i)=>({m,i})).filter(({m})=>{
                const dir=(b.imagesDir??b.group.imagesDir)?.replace(/\/$/,'');
                const src=dir?dir+'/'+m[1]:m[1], alt=m[2].split(',')[0];
                return src===image.dataset.editImageTarget&&alt===image.alt;
            });
            const idx=candidates.length===1?candidates[0].i:null;
            if(idx!==null&&!parsed[idx][0].startsWith('image::')){
                const m=parsed[idx];editInline(b,image,{start:m.index,end:m.index+m[0].length,marker:null},m.index);return;
            }
            const styled=event.target.closest('strong,em,code,mark,sub,sup,span.underline,span.line-through'), tok=formattedToken(b,styled);
            if(tok){
                if(point&&styled.contains(point.startContainer)&&b.raw.slice(tok.contentStart,tok.end-tok.closing.length)===styled.textContent){
                    const within=document.createRange();within.selectNodeContents(styled);within.setEnd(point.startContainer,point.startOffset);
                    offset=tok.contentStart+within.toString().length;
                }
                editInline(b,styled,tok,offset);return;
            }
            if(active?.inline&&active.block===b)finish();
            edit(b,idx!==null?parsed[idx].index:image?null:offset,idx);
        });
        el.addEventListener('keydown',event=>{
            if(event.key==='Escape'&&!event.defaultPrevented&&!composing&&!event.isComposing&&event.keyCode!==229&&active?.block===b&&active.quoteView){
                event.preventDefault();
                if(helper){off();active.input.focus();return;}
                finish();el.focus();return;
            }
            const cell=event.target.closest('td,th');
            if(cell&&event.target===cell){
                if(cell.closest('table')!==localTable(b))return;
                if(event.key==='ContextMenu'||event.shiftKey&&event.key==='F10'){event.preventDefault();tableMenu(b,cell);return;}
                if(event.key==='Enter'||event.key==='F2'){event.preventDefault();if(!editInsertedCell(b,cell,0))edit(b,0);return;}
            }
            if (event.target!==el) return;
            if (event.key==='Enter'||event.key==='F2') {
                event.preventDefault();
                if(el.dataset.entryPart)openListEntry(el,0);else edit(b,0);
            }
        });
        el.addEventListener('contextmenu',event=>{
            event.preventDefault();
            const onPlus=boundary?.button.contains(event.target),cell=onPlus?boundary.cell:event.target.closest('td,th');
            const table=cell?.closest('table')??event.target.closest('table');
            if(table&&el.contains(table)){
                if(table!==localTable(b))return;
                const hit=onPlus?boundary:cell&&edgeAt(table,cell,event);
                let other=null;
                if(hit){
                    const rect=cell.getBoundingClientRect(),horizontal=hit.axis==='column';
                    const step=hit.edge===(horizontal?rect.left:rect.top)?-2:2;
                    const x=horizontal?hit.edge+step:event.clientX,y=horizontal?event.clientY:hit.edge+step;
                    other=document.elementsFromPoint(x,y).map(n=>n.closest('td,th')).find(c=>c&&c!==cell&&c.closest('table')===table);
                }
                tableMenu(b,cell,table,other);return;
            }
            if (active?.block!==b) {
                const p=document.caretRangeFromPoint?.(event.clientX,event.clientY);
                edit(b,p&&el.contains(p.startContainer)?(point(p.startContainer,p.startOffset)?.pos??null):0);
            }
            showHelper();
        });
        el.addEventListener('pointermove',event=>hoverBoundary(b,event));
        el.addEventListener('pointerleave',()=>{if(boundary?.block===b||formatRequest?.block===b)clearBoundary();});
        return b;
    }
    function register(target,tail=false) {
        const original=tail?'':(target.dataset.liveRaw ?? target.dataset.syntaxPrefix+target.textContent);
        const g={sourceOwner:target.dataset.sourceOnly?undefined:target.closest('[data-source-owner]')?.dataset.sourceOwner,line:tail?-1:Number(target.dataset.editLine),part:Number(target.dataset.editPart||0),
            original,quoteRaw:original,quoteDirective:target.dataset.quoteDirective==='true',quoteFormat:target.dataset.quoteDirective&&target.querySelector('[data-code-format]')?JSON.parse(target.querySelector('[data-code-format]').dataset.codeFormat):null,termDelimiter:target.dataset.termDelimiter,callout:target.dataset.callout==='true',definition:target.dataset.definition==='true',codeFormat:target.dataset.codeFormat ? JSON.parse(target.dataset.codeFormat) : null,listPrefix:target.dataset.listPrefix||null,paragraphRange:target.dataset.paragraphRange==='true',tableRange:target.dataset.tableRange==='true',tableCaption:target.dataset.tableCaption,kind:target.dataset.editKind,beforeMetadata:target.dataset.beforeMetadata==='true',sourceOnly:target.dataset.sourceOnly==='true',regionLabel:target.getAttribute('aria-label')||'',tableContext:tail?tailTableContext:(target.dataset.tableContext?JSON.parse(target.dataset.tableContext):null),imagesDir:target.dataset.imagesDir||'',tail,joinBefore:target.dataset.joinBefore==='true',blocks:[],anchor:document.createComment('source')};
        g.literal=['cell','quote','code','range','list-text','block-text'].includes(g.kind);
        for(const node of target.querySelectorAll('[data-diagram-line]'))node.dataset.diagramLine=String(Number(node.dataset.diagramLine)-g.line);
        if(g.kind==='cell'){
            // Keep native table rows/cells and their value-based accessible names.
            g.cell=target.closest('td,th');
            if(target===g.cell){
                const content=document.createDocumentFragment();
                content.append(...Array.from(target.childNodes));g.originalNode=content;
                target.append(g.anchor);target.removeAttribute('data-edit-line');
            }else target.replaceWith(g.anchor);
        }else target.replaceWith(g.anchor);
        if (!tail && !g.originalNode) {
            // Keep the original parser-rendered content: accessible headings, tables and quoted text.
            g.originalNode=target; target.removeAttribute('data-edit-line');
        }
        groups.push(g);add(g,original,0);return g;
    }
    // A new list item is a sibling, not a second paragraph in the old <li>. A change of kind
    // breaks the list into runs, keeping the authored list attributes on runs of the same type.
    function assignListSourceOwners(region){
        // Several original item slots can belong to one list. If an inserted
        // heading separates that list, only its first resulting block/run
        // remains adjacent to the authored attributes.
        const firstRuns=new Map();
        for(const g of region.groups){
            if(!g.listTemplate||g.sourceOwner===undefined)continue;
            for(const b of g.blocks){
                const parent=b.el.parentElement;
                const run=parent?.tagName==='LI'?parent.parentElement:b.el;
                if(!firstRuns.has(g.sourceOwner))firstRuns.set(g.sourceOwner,run);
                b.el.dataset.sourceOwner=firstRuns.get(g.sourceOwner)===run?g.sourceOwner:'';
            }
        }
    }
    function layoutLists() {
        for(const region of listRegions){
            const key=region.groups.flatMap(g=>g.blocks.map(b=>b.id+':'+(b.raw.match(/^[*.] /)?.[0]||''))).join(',');
            if(region.layout===key){assignListSourceOwners(region);continue;}
            const fragment=document.createDocumentFragment();
            let current=null, type='';
            for(const g of region.groups){
                fragment.append(g.anchor);
                for(const b of g.blocks){
                    const next=b.raw.startsWith('* ')?'UL':b.raw.startsWith('. ')?'OL':'';
                    if(!next){type='';current=null;fragment.append(b.el);continue;}
                    if(next!==type){
                        current=next===g.listTemplate?.tagName?g.listTemplate.cloneNode(false):document.createElement(next);
                        fragment.append(current);type=next;
                    }
                    const li=document.createElement('li');li.append(b.el);li.setAttribute('aria-label',b.el.textContent);current.append(li);
                }
            }
            region.el.replaceChildren(fragment);region.layout=key;assignListSourceOwners(region);
        }
    }
    function finish(keepTable=false) {
        if (!active) return;
        const {block,input,cellStart,inline,cellWarning,initial}=active;
        cellWarning?.remove();
        if(cellStart===undefined&&!inline)setRaw(block,input.value);
        lastCaret={block,start:(inline?.start??cellStart??0)+input.selectionStart,end:(inline?.start??cellStart??0)+input.selectionEnd,needsPosition:input.readOnly};
        const selection=getSelection();
        const anchor=selection&&!selection.isCollapsed ? point(selection.anchorNode,selection.anchorOffset) : null;
        const focus=anchor ? point(selection.focusNode,selection.focusOffset) : null;
        active=null; off();
        if(keepTable&&inline){
            const node=inline.node, value=input.value;
            if(value===initial)inline.holder.replaceWith(node);
            else {
                // A plain text change inside an unchanged, parser-proven wrapper
                // can update that node immediately without moving the clicked sibling.
                const body=inline.marker&&value.startsWith(inline.opening)&&value.endsWith(inline.closing)
                    ?value.slice(inline.opening.length,value.length-inline.closing.length):null;
                if(body!==null&&body.length&&/^[\p{L}\p{M}\p{N} ]+$/u.test(body)&&node.childNodes.length===1&&node.firstChild.nodeType===Node.TEXT_NODE){
                    const updated=node.cloneNode(false);updated.textContent=body;inline.holder.replaceWith(updated);
                }else inline.holder.replaceWith(document.createTextNode(value));
                notify(block);
            }
        }
        else if(keepTable&&cellStart!==undefined){const cell=input.closest('td,th');input.replaceWith(document.createTextNode(input.value));if(cell){cell.setAttribute('aria-label',cellName(cell,input.value));showCellValueAction(cell);}}else paint(block);
        // An empty, newly split paragraph is only a caret position until the user types.
        if ((!block.raw || block.raw===block.placeholder) && block.group.blocks.length>1) {
            const g=block.group,index=g.blocks.indexOf(block);
            g.blocks.splice(index,1);block.el.remove();
        }
        refreshSourceOwners(block.group);
        layoutLists();
        // Moving blocks into a list can invalidate the DOM Range of a drag in a
        // different block. Restore that selection by its original text offsets.
        if(anchor&&focus&&anchor.b!==block&&focus.b!==block&&anchor.b.el.isConnected&&focus.b.el.isConnected){
            selection.setBaseAndExtent(...domPoint(anchor.b,anchor.pos),...domPoint(focus.b,focus.pos));
        }
        dirty();
        if(deferredLayout){const prior=deferredLayout;deferredLayout=null;queueMicrotask(()=>retag(prior));}
        if(block.group.kind==='list-text' && (block.group.listPrefix||block.group.termDelimiter) &&
            (layoutMarker(block.group,initial)!==layoutMarker(block.group,block.raw)||undo.some(step=>step.changes.some(c=>c.g===block.group&&changesLayout(c))))) queueMicrotask(()=>retag(block));
    }
    function layoutMarker(g,raw){
        return g.termDelimiter?raw?.match(/(?::{2,4}|;;)$/)?.[0]:raw?.match(/^[ \t]*(\*+|\.+)[ \t]+/)?.[1];
    }
    function changesLayout({g,before,after}){
        return g.kind==='list-text'&&(g.listPrefix||g.termDelimiter)&&layoutMarker(g,before[0])!==layoutMarker(g,after[0]);
    }
    function retag(b){
        const g=b.group,step=undo.at(-1);
        if(!port||!step||!layoutMarker(g,b.raw)||composing||listPending||document.body.inert)return;
        // The full raw editor can restore its caret after remount; a nested cell or inline helper keeps its existing form until exit.
        if(active&&(active.inline||active.cellStart!==undefined||active.block.group.blocks.length!==1||helper)){deferredLayout=b;return;}
        const structural=undo.findIndex(entry=>entry.changes.some(changesLayout));
        if(structural<0)return;
        let priorGroups=groups.slice();
        const timeline=[];
        for(let i=undo.length-1;i>=structural;i--){
            const step=undo[i], prior=step.changes[0].g;
            priorGroups=priorGroups.map((group,j)=>{
                const old=step.changes.find(change=>change.g===groups[j])?.before;
                return old?{...group,blocks:old.states.map((state,k)=>({...group.blocks[k],...state}))}:group;
            });
            timeline.unshift({edits:changes(priorGroups),focus:{line:prior.line,part:prior.part,offset:step.caret,rawOffset:true}});
        }
        const first=undo[structural],prior=first.changes[0].g;
        const beforeFrame=frameState(priorGroups,undo.slice(0,structural),{group:groups.indexOf(prior),index:first.index,offset:first.caret});
        const focus=active?{line:active.block.group.line,part:active.block.group.part,offset:active.input.readOnly?null:active.input.selectionStart,end:active.input.selectionEnd,rawOffset:true}:{line:g.line,part:g.part,offset:0,displayOnly:true};
        if(active)listRequestFocus={b:active.block,start:active.input.selectionStart,end:active.input.selectionEnd};
        listPending=true;document.body.inert=true;
        port.postMessage({type:'list-retag',line:g.line,part:g.part,beforeFrame,timeline,focus});
    }
    function finishUnfocused(){
        if(active&&!composing&&!pointerTransfer&&!active.block.el.contains(document.activeElement))finish();
    }
    function blockState(b){
        return {raw:b.raw,lineMap:b.lineMap,tableExpected:b.tableExpected,tableCaptionExpected:b.tableCaptionExpected,invalidTable:b.invalidTable,imagesDir:b.imagesDir};
    }
    function sameState(a,b){
        return a.raw===b.raw&&a.lineMap===b.lineMap&&a.tableExpected===b.tableExpected&&a.tableCaptionExpected===b.tableCaptionExpected&&a.invalidTable===b.invalidTable&&a.imagesDir===b.imagesDir;
    }
    function restoreBlockState(b,state){
        if(sameState(b,state))return;
        Object.assign(b,state);
        pending.delete(b.id);b.revision=++revision;b.html=undefined;b.rendered=undefined;
    }
    function snapshot(g) {
        const values=g.blocks.map(b=>b.raw);
        values.states=g.blocks.map(blockState);
        return values;
    }
    // A raw edit may change physical lines. Preserve origins of unchanged prefix
    // and suffix lines; changed lines retain their position if the count is stable.
    function setRaw(b,raw){
        if(active?.block===b&&active.initialState?.raw===raw){restoreBlockState(b,active.initialState);return;}
        if(raw!==b.raw){b.tableExpected=null;b.tableCaptionExpected=null;b.invalidTable=null;}
        if(b.lineMap&&raw!==b.raw){
            const old=b.raw.split('\n'),next=raw.split('\n');
            if(old.length!==next.length){
                let i=0,j=0;
                while(i<old.length&&i<next.length&&old[i]===next[i])i++;
                while(j<old.length-i&&j<next.length-i&&old.at(-1-j)===next.at(-1-j))j++;
                b.lineMap=[...b.lineMap.slice(0,i),...Array(next.length-i-j).fill(-1),...b.lineMap.slice(old.length-j)];
            }
        }
        b.raw=raw;
        if(active?.block===b && active.quoteView){
            const {excerpt,notice}=active.quoteView;
            excerpt.hidden=raw!==active.initial;notice.hidden=!excerpt.hidden;
        }
    }
    function remember(changes,index,caret) {
        if (changes.every(({before,after})=>before.length===after.length && before.every((v,i)=>v===after[i]&&sameState(before.states[i],after.states[i]))))return;
        localBranchChanged=true;
        undo.push({changes,index,caret});if(undo.length>160)undo.shift();redo.length=0;
    }
    function record(g,before,after,index,caret){remember([{g,before,after}],index,caret);}
    function rebuild(g,values){
        for(const b of g.blocks){pending.delete(b.id);b.el.remove();}
        g.blocks=[];values.forEach((v,i)=>add(g,v,i,values.states?.[i]));
        if(g.quoteDirective&&!values.length){g.quoteRaw='';refreshQuotes();}
    }
    // A structural undo replaces the frame. Preserve its remaining text redo steps
    // as data only; group references belong exclusively to this instance of the frame.
    function exportSteps(steps){
        return steps.map(({changes,index,caret})=>({index,caret,changes:changes.map(({g,before,after})=>({
            group:groups.indexOf(g),before:before.states,after:after.states
        }))}));
    }
    function restoreSteps(target,steps){
        const snapshot=states=>Object.assign(states.map(s=>s.raw),{states});
        for(const {changes,index,caret} of steps||[])target.push({index,caret,changes:changes.map(c=>({
            g:groups[c.group],before:snapshot(c.before),after:snapshot(c.after)
        }))});
    }
    function history(reverse) {
        const from=reverse?redo:undo,to=reverse?undo:redo,step=from.pop();
        if (!step){
            if(port&&!listPending){const before=traceHistory?focusTrace():null;listPending=true;document.body.inert=true;port.postMessage({type:'list-history',reverse,redo:reverse?null:exportSteps(redo),branchChanged:localBranchChanged,viewportY:window.scrollY,...(traceHistory?{diagnostic:{before,after:focusTrace()}}:{})});}
            return;
        }
        if(active){const b=active.block;active=null;off();paint(b);}
        for(const {g,before,after} of step.changes)rebuild(g,reverse?after:before);
        const g=step.changes[0].g,b=g.blocks[Math.min(step.index,g.blocks.length-1)];
        layoutLists();if(b)edit(b,step.caret);
        to.push(step);dirty();
    }
    const ordered=()=>groups.flatMap(g=>g.blocks);
    function between(left,right){
        const a=groups.indexOf(left.group), z=groups.indexOf(right.group);
        if(a>z || left.group.literal || right.group.literal || right.group.tail && left.group!==right.group)return null;
        const span=groups.slice(a,z+1);
        return span.slice(1).every(g=>g.joinBefore&&!g.literal)?span:null;
    }
    function replaceRange(left,start,right,end,text){
        const span=between(left,right);if(!span)return false;
        const i=left.group.blocks.indexOf(left),j=right.group.blocks.indexOf(right);
        if(i<0||j<0||(left.group===right.group&&i>j))return false;
        if(span.some((g,k)=>g.blocks.slice(k===0?i:0,k===span.length-1?j+1:undefined).some(b=>b.tableExpected)))return false;
        const changes=span.map(g=>({g,before:snapshot(g)}));
        const head=changes[0].before.slice(0,i);
        const suffix=changes.at(-1).before.slice(j+1);
        const raw=left.raw.slice(0,start)+text+right.raw.slice(end);
        active=null;off();
        const values=[...head,raw,...suffix];
        values.states=[...changes[0].before.states.slice(0,i),null,...changes.at(-1).before.states.slice(j+1)];
        rebuild(left.group,values);
        for(const g of span.slice(1))rebuild(g,[]);
        for(const change of changes)change.after=snapshot(change.g);
        remember(changes,i,start);
        layoutLists();edit(left.group.blocks[i],start+text.length);dirty();return true;
    }
    function rawOffset(b,offset) {
        if(b.group.kind==='list-text'){
            const field=listLabelParts(b.group,b.raw);
            return b.el.textContent===field.text?field.offset+Math.max(0,offset-field.lead):null;
        }
        if(b.group.kind==='block-text')return b.raw===b.el.textContent?offset:null;
        const visible=b.el.textContent.replaceAll('\u200b',''), prefix=parts(b.raw)[1]?.length||0, src=b.raw.slice(prefix);
        if(src===visible)return prefix+offset;
        const projected=inlineProjection(b);
        if(projected&&offset<projected.positions.length)return projected.positions[offset];
        // A rendered explicit line break omits its authored " +". Use the
        // original source position only when every other character matches.
        if(b.group.paragraphRange&&b.el.querySelector('br')){
            const omitted=[...src.matchAll(/ \+(?=\n)/g)].map(m=>m.index);
            if(omitted.length===b.el.querySelectorAll('br').length&&src.replace(/ \+(?=\n)/g,'')===visible){
                let index=0,n=0;
                for(;n<offset&&index<src.length;index++){
                    if(omitted.includes(index))index++;
                    else n++;
                }
                return prefix+index;
            }
        }
        // Only recognize a fully verified sequence of elementary emphasis markers.
        if(src.replace(/[*_`]/g,'')===visible){
            let index=0,n=0;
            for(;n<offset&&index<src.length;index++)if(!/[*_`]/.test(src[index]))n++;
            return prefix+index;
        }
        const attrs=[...src.matchAll(/\{[\w-]+\}/gu)];
        if(attrs.length){
            const left=src.slice(0,attrs[0].index),last=attrs.at(-1), right=src.slice(last.index+last[0].length);
            if(!/[\[\]{}<>*_\x60\\]/.test(left)&&left&&visible.startsWith(left)&&offset<=left.length)return prefix+offset;
            if(!/[\[\]{}<>*_\x60\\]/.test(right)&&right&&visible.endsWith(right)&&offset>=visible.length-right.length)return b.raw.length-(visible.length-offset);
        }
        return null;
    }
    function point(node,offset) {
        const el=(node.nodeType===Node.ELEMENT_NODE?node:node.parentElement)?.closest('[data-live-id]');
        const b=ordered().find(b=>b.el===el);
        if(!b)return null;
        const range=document.createRange();range.selectNodeContents(el);range.setEnd(node,offset);
        const pos=rawOffset(b,range.toString().length);return pos===null?null:{b,pos};
    }
    function domPoint(b,pos) {
        const walker=document.createTreeWalker(b.el,NodeFilter.SHOW_TEXT);
        let n, last, prior=0;
        while((n=walker.nextNode())){
            last=n;
            const limit=prior+n.length;
            if(rawOffset(b,limit)>=pos){
                let lo=prior,hi=limit;
                while(lo<hi){const mid=(lo+hi)>>>1;if(rawOffset(b,mid)<pos)lo=mid+1;else hi=mid;}
                return [n,lo-prior];
            }
            prior=limit;
        }
        return last?[last,last.length]:[b.el,0];
    }
    // A textarea owns selection inside one block. Crossing its edge transfers that
    // selection to the rendered document so the next edit spans the actual paragraphs.
    function extendFromEditor(b,input,next,dir) {
        if(!next || !(dir>0?between(b,next):between(next,b)))return false;
        const anchor=input.selectionDirection==='backward'?input.selectionEnd:input.selectionStart;
        finish();
        const [node,offset]=domPoint(b,anchor),[end,pos]=domPoint(next,dir>0?0:next.raw.length);
        getSelection().setBaseAndExtent(node,offset,end,pos);
        return true;
    }
    function selected() {
        const sel=getSelection();if (!sel?.rangeCount||sel.isCollapsed||active)return null;
        const r=sel.getRangeAt(0),left=point(r.startContainer,r.startOffset),right=point(r.endContainer,r.endOffset);
        return left&&right ? [left.b,left.pos,right.b,right.pos] : null;
    }
    function replaceSelection(text) {
        const selection=selected();return selection&&replaceRange(...selection,text);
    }
    document.addEventListener('paste',e=>{
        if (!active && e.clipboardData && replaceSelection(e.clipboardData.getData('text/plain')))e.preventDefault();
    });
    function setText(value,start,end=start) {
        if(!active)return;
        const {block:b,input}=active, g=b.group, old=snapshot(g);
        input.value=value;setRaw(b,active.inline?active.inline.prefix+value+active.inline.suffix:value);
        input.setSelectionRange(start,end);
        record(g,old,snapshot(g),g.blocks.indexOf(b),(active.inline?.start||0)+start);grow(input);dirty();
    }
    function grow(input){if (active?.input===input && active.block.group.codeFormat) requestColor(active.block);input.style.height='auto';input.style.height=input.scrollHeight+'px';}
    function frameState(from,steps,focus){
        return {undo:exportSteps(steps),current:from.flatMap((g,i)=>{
            const state=g.blocks.map(blockState);
            return state.length===1&&state[0].raw===g.original&&!state[0].tableExpected?[]:[{group:i,state}];
        }),focus};
    }
    function listCommand(b,input,event){
        const g=b.group;
        if(!port||listPending||event.ctrlKey||event.metaKey||event.altKey)return false;
        const action=event.key==='Tab'?(event.shiftKey?'outdent':'indent'):
            event.key==='Enter'&&!event.shiftKey&&g.kind==='list-text'?'enter':null;
        if(!action)return false;
        const literal=g.kind==='list-text'&&g.listPrefix;
        const prefix=(literal||!g.literal&&!g.tail)?input.value.match(/^[ \t]*(?:\*+|\.+)[ \t]+(?:\[[xX *]\][ \t]+)?/)?.[0]:null;
        if(!prefix||input.value.includes('\n'))return false;
        const text=input.value.slice(prefix.length), empty=text==='{empty}'||text==='';
        const start=empty?0:Math.max(0,input.selectionStart-prefix.length);
        const end=empty?0:Math.max(0,input.selectionEnd-prefix.length);
        // A newly split plain-list item is still part of the original flow group.
        // Give C# the exact occurrence within that pending replacement.
        let relativeLine=-1;
        const focus={b,start:input.selectionStart,end:input.selectionEnd};
        if(!literal){
            if(empty&&b.raw===b.placeholder){
                // Materialize the caret-only item only for the pending C# command.
                // A denied level change restores the original placeholder unchanged.
                focus.temporary=b.raw;b.raw=prefix+'{empty}';input.value=b.raw;
            }
            const blocks=g.blocks.filter(b=>b.raw.length&&b.raw!==b.placeholder);
            const i=blocks.indexOf(b);if(i<0)return false;
            relativeLine=blocks.slice(0,i).reduce((n,b)=>n+b.raw.split('\n').length+1,0);
        }
        listRequestFocus=focus;
        const beforeFrame=frameState(groups,undo,{group:groups.indexOf(g),index:g.blocks.indexOf(b),offset:input.selectionStart});
        event.preventDefault();listPending=true;document.body.inert=true;
        port.postMessage({type:'list-structure',line:g.line,part:g.part,action,start,end,relativeLine,blockRaw:literal?'':b.raw,beforeFrame,viewportY:window.scrollY});
        return true;
    }
    function edit(b,offset,imageIndex=null) {
        if(active?.block===b&&(active.cellStart===undefined||composing))return;
        finish();
        // Undo/Redo may return to a source row after its owner lost focus.
        const panel=b.el.closest('[data-source-panel]');
        if(panel){selectSourceOwner(panel);panel.open=true;}
        const tableSource=!!localTable(b)||b.group.tableRange||!!b.tableExpected;
        const input=document.createElement('textarea');input.rows=1;input.spellcheck=false;
        input.className='live-input';
        const prior=b.el.firstElementChild;
        if(prior){const style=getComputedStyle(prior);input.style.font=style.font;input.style.marginBlock=style.marginBlock;}input.setAttribute('aria-label','要素の AsciiDoc 構文');
        input.value=b.raw;
        let quoteView;
        if(b.group.quoteDirective){
            // Keep the already rendered excerpt read-only; only the local directive is editable.
            const excerpt=document.createElement('div'), notice=document.createElement('small');
            excerpt.setAttribute('role','group');excerpt.setAttribute('aria-label','引用内容（読み取り専用）');
            b.el.querySelector(':scope > .quote-range-action')?.remove();
            excerpt.append(...b.el.childNodes);
            const label=document.createElement('label');label.textContent='引用元と範囲';
            input.id='quote-source-'+b.id;label.htmlFor=input.id;
            notice.setAttribute('role','status');notice.hidden=true;
            notice.textContent='Esc または別の要素をクリックすると、変更した範囲の引用内容を表示します。';
            b.el.replaceChildren(excerpt,notice,label,input);quoteView={excerpt,notice};
        }else b.el.replaceChildren(input);
        if(offset===null){
            const prompt=document.createElement('small');prompt.textContent='原文をクリックするか、矢印キーで入力位置を選んでください。';
            prompt.setAttribute('role','status');b.el.append(prompt);input.readOnly=true;
            const unlock=()=>{input.readOnly=false;prompt.remove();input.removeEventListener('pointerdown',unlock);input.removeEventListener('keydown',choose,true);};
            const choose=e=>{if(['ArrowLeft','ArrowRight','ArrowUp','ArrowDown','Home','End'].includes(e.key)||((e.ctrlKey||e.metaKey)&&e.key.toLowerCase()==='a'))unlock();};
            input.addEventListener('pointerdown',unlock);input.addEventListener('keydown',choose,true);offset=0;
        }
        active={block:b,input,quoteView,initial:b.raw,initialState:tableSource||b.lineMap?blockState(b):null};
        let compositionStart;
        input.addEventListener('compositionstart',()=>{composing=true;requestColor(b);compositionStart=snapshot(b.group);});
        input.addEventListener('compositionend',()=>{
            composing=false;setRaw(b,input.value);
            if(compositionStart)record(b.group,compositionStart,snapshot(b.group),b.group.blocks.indexOf(b),input.selectionStart);
            compositionStart=null;dirty();requestColor(b);
            finishUnfocused();
        });
        input.addEventListener('input',()=>{
            const old=snapshot(b.group);setRaw(b,input.value);
            if(!composing)record(b.group,old,snapshot(b.group),b.group.blocks.indexOf(b),input.selectionStart);
            grow(input);dirty();
        });
        function depart(){
            queueMicrotask(()=>{if(active?.block===b)finishUnfocused();});
        }
        input.addEventListener('blur',depart);
        input.addEventListener('keydown',e=>{
            if (composing || e.isComposing || e.keyCode===229) return;
            if(e.key==='Escape'){
                e.preventDefault();
                if(helper){off();input.focus();return;}
                if(tableSource && input.value!==active.initial){
                    const {initial,initialState}=active;
                    if(initialState.invalidTable===initial){
                        // Esc in the recovery editor returns to the original rejected cell draft.
                        setText(initial,0);
                    }else{
                        if(!port)return;
                        const draft=input.value,query=new MessageChannel();
                        query.port1.onmessage=({data:valid})=>{
                            query.port1.close();
                            if(active?.input!==input||input.value!==draft)return;
                            if(typeof valid!=='boolean'){
                                if(!b.el.querySelector('[role=status]')){const status=document.createElement('small');status.setAttribute('role','status');status.textContent='表の原文を確認できませんでした。Esc で再試行できます。';b.el.append(status);}
                                return;
                            }
                            if(!valid)setText(initial,0);
                            finish();b.el.focus();
                        };
                        port.postMessage({type:'validate-table-source',raw:draft,context:b.group.tableContext??null},[query.port2]);return;
                    }
                }
                finish();b.el.focus();return;
            }
            if(input.readOnly)return;
            if(listCommand(b,input,e))return;
            if (e.key==='ContextMenu'||(e.shiftKey&&e.key==='F10')) {e.preventDefault();showHelper();return;}
            if ((e.ctrlKey||e.metaKey)&&/^[0-6]$/.test(e.key)&&!b.group.literal){
                e.preventDefault();changeKind(e.key==='0'?'':'='.repeat(Number(e.key))+' ');return;
            }
            const index=b.group.blocks.indexOf(b), start=input.selectionStart,end=input.selectionEnd;
            if(e.key==='Enter'&&!e.shiftKey&&!e.ctrlKey&&!e.metaKey){
                if(b.group.kind==='code'||b.group.kind==='range'||b.raw.includes('\n'))return;
                if(b.group.kind==='image'){e.preventDefault();finish();b.el.focus();return;}
                e.preventDefault(); if(b.group.literal){finish();b.el.focus();return;}
                const g=b.group, old=snapshot(g),value=input.value;
                const listPrefix=value.match(/^(?:\*|\.) +/)?.[0];
                if(listPrefix && value.trim()===listPrefix.trim()){
                    setText('',0);return;
                }
                const right=(listPrefix && start>=listPrefix.length && value.trim()!==listPrefix.trim()?listPrefix:'')+value.slice(end);
                b.raw=value.slice(0,start);active=null;off();paint(b);
                const next=add(g,right,index+1);
                if(listPrefix && !value.slice(end) && right===listPrefix)next.placeholder=listPrefix;
                layoutLists();record(g,old,snapshot(g),index,start);
                edit(next,right.length-value.slice(end).length);
                if(listPrefix)active.input.scrollIntoView({block:'nearest',inline:'nearest'});
                dirty();return;
            }
            const all=ordered().filter(block=>{
                const drawer=block.el.closest('details[data-source-drawer]');
                return block===b||!drawer||drawer.open&&!drawer.hidden;
            }), idx=all.indexOf(b);
            const back=start===0&&end===0, forward=start===input.value.length&&start===end;
            if(e.shiftKey && !e.ctrlKey && !e.metaKey && (e.key==='ArrowLeft'||e.key==='ArrowRight')){
                const dir=e.key==='ArrowLeft'?-1:1;
                const tip=input.selectionDirection==='backward'?start:end;
                if((dir<0?tip===0:tip===input.value.length) && extendFromEditor(b,input,all[idx+dir],dir)){
                    e.preventDefault();return;
                }
            }
            if(!e.shiftKey && (e.key==='Backspace'&&back || e.key==='Delete'&&forward)){
                const left=e.key==='Backspace'?all[idx-1]:b,right=e.key==='Backspace'?b:all[idx+1];
                if(left&&right && replaceRange(left,left.raw.length,right,(parts(right.raw)[1]||'').length,'')){e.preventDefault();return;}
            }
            const up=e.key==='ArrowUp'&&!input.value.slice(0,start).includes('\n');
            const down=e.key==='ArrowDown'&&!input.value.slice(end).includes('\n');
            if (e.key==='ArrowLeft'&&back || e.key==='ArrowRight'&&forward || up || down || e.key==='Tab') {
                const dir=e.key==='ArrowLeft'||up||e.key==='Tab'&&e.shiftKey?-1:1,next=all[idx+dir];if(!next)return;
                if(e.shiftKey&&e.key!=='Tab')return;
                e.preventDefault();edit(next,up||down?Math.min(start,next.raw.length):dir<0?next.raw.length:0);
            }
        });
        if(b.group.kind==='image'||imageIndex!==null||/^image::/.test(b.raw))imageFields(b,input,imageIndex??0);
        input.focus({preventScroll:true});input.setSelectionRange(offset,offset);grow(input);
    }
    function imageMacros(raw){return [...raw.matchAll(/(?<![\\\w])image:{1,2}([^\s[\]]+)\[([^\]\n]*)\]/gu)];}
    function imageFields(b,raw,index,owner=b.el){
        // Positional macros have an unambiguous round trip. Named/quoted attributes
        // remain available in the same inline source editor; never normalize or discard them.
        const parse=()=>{
            const candidates=imageMacros(raw.value);
            const m=candidates[index];if(!m||/[="'\\]/.test(m[2]))return;
            const args=m[2]?m[2].split(','):[];
            if(args.length>3)return;
            return {m,args,prefix:m[0].startsWith('image::')?'image::':'image:'};
        };
        if(!parse())return;
        b.el.querySelector('.image-options')?.remove();
        const box=document.createElement('fieldset'),legend=document.createElement('legend');box.className='image-options';legend.textContent='画像の設定';box.append(legend);
        const fields=['参照先','代替テキスト','表示幅','表示高さ'].map((caption,i)=>{
            const label=document.createElement('label'),el=document.createElement('input');label.textContent=caption;label.append(el);box.append(label);
            el.setAttribute('aria-label',caption);
            if(i>1)el.inputMode='numeric';
            el.addEventListener('input',()=>{
                const parsed=parse();if(!parsed)return;
                const {m,args,prefix}=parsed, value=el.value;
                const invalid=i>1?!/^(?:[1-9]\d{0,3})?$/.test(value):i===1?/[\[\]\r\n,\\"'=]/.test(value):!value||/[\s\[\]]/.test(value);
                el.setCustomValidity(invalid?'表記を確認してください。':'');if(invalid){el.reportValidity();return;}
                if(i)args[i-1]=value;
                const adjusted=prefix+(i?m[1]:value)+'['+args.join(',')+']';
                setText(raw.value.slice(0,m.index)+adjusted+raw.value.slice(m.index+m[0].length),m.index);
            });
            return el;
        });
        const sync=()=>{const p=parse();box.disabled=!p;if(p){[p.m[1],...p.args].forEach((v,i)=>fields[i].value=v);for(let i=1+p.args.length;i<4;i++)fields[i].value='';}};
        sync();raw.oninput=sync;
        box.addEventListener('focusout',()=>queueMicrotask(finishUnfocused));
        box.addEventListener('keydown',e=>{if(e.key==='Escape'&&active?.block===b){e.preventDefault();setText(active.initial,0);finish();b.el.focus();}});
        owner.append(box);
    }
    function canTitle(b){return b.group.blocks[0]===b && (b.group.line===headerLine || (empty && b.group.tail) || (headerLine===null && b.group.line===0));}
    function changeKind(prefix){
        const {input,block}=active;
        if(prefix==='= ' && !canTitle(block))return;
        const match=parts(input.value), old=(match[1]||'').length;
        setText(prefix+match[2],Math.max(prefix.length,input.selectionStart-old+prefix.length));off();input.focus();
    }
    async function insertAtCaret(kind) {
        if (!insertions.has(kind) || composing || kind==='drawing'&&!figuresAvailable) return;
        if(active?.cellStart!==undefined||active?.inline)finish();
        const position=active?{block:active.block,start:active.input.selectionStart,end:active.input.selectionEnd,needsPosition:active.input.readOnly}:lastCaret;
        let b=position?.block;
        if (!b || !b.el.isConnected) b=groups.at(-1)?.blocks.at(-1);
        if (!b) return;
        const group=b.group;
        if(position?.needsPosition){if(!active)edit(b,null);return;}
        if (group.literal || group.line===headerLine) {
            // A block inside a title or table cell would change the meaning of nearby source.
            off();
            const hint=document.createElement('span');hint.setAttribute('role','status');
            hint.textContent='本文の段落または文書末尾にカーソルを置いて挿入してください。';
            b.el.append(hint);return;
        }
        const start=Math.min(position?.block===b ? position.start : b.raw.length,b.raw.length);
        const end=Math.min(position?.block===b ? position.end : start,b.raw.length);
        if(b.tableExpected&&(start!==end||start!==0&&start!==b.raw.length)){
            off();const hint=document.createElement('small');hint.setAttribute('role','status');hint.textContent='表の構造は「AsciiDoc構文を編集」で変更できます。';b.el.append(hint);return;
        }
        if(group.kind==='image'&&b.raw.startsWith('image::')&&(start!==end||start!==0&&start!==b.raw.length||start===0&&group.beforeMetadata)){
            off();const hint=document.createElement('small');hint.setAttribute('role','status');
            hint.textContent=group.beforeMetadata?'この画像は題名・属性を保持するため、末尾で次の要素を挿入できます。':'画像の先頭か末尾にカーソルを置いて挿入してください。';
            b.el.append(hint);return;
        }
        if(!active)edit(b,start);
        const input=active.input;
        off();
        const insertion=raw=>{
            const index=group.blocks.indexOf(b);
            if(index<0)return null;
            const before=snapshot(group), left=b.raw.slice(0,start), right=b.raw.slice(end);
            // Retain the two exact text fragments on opposite sides of the new block.
            const values=[...before.slice(0,index),...(left?[left]:[]),raw,...(right?[right]:[]),...before.slice(index+1)];
            values.states=[...before.states.slice(0,index),...(left?[left===b.raw?before.states[index]:null]:[]),null,
                ...(right?[right===b.raw?before.states[index]:null]:[]),...before.states.slice(index+1)];
            return {before,values,index,at:index+Number(!!left)};
        };
        const submit=(raw,plan=insertion(raw))=>{
            if(!plan)return;
            const {before,values,index,at}=plan;
            active=null;off();
            rebuild(group,values);layoutLists();
            const inserted=group.blocks[at];
            lastCaret={block:inserted,start:0,end:0};inserted.el.focus();
            record(group,before,snapshot(group),index,start);dirty();
        };
        if(kind==='drawing'){
            const name='figure-'+crypto.randomUUID().replaceAll('-','')+'.drawio.svg';
            const raw='image::'+name+'[図]',plan=insertion(raw);
            if(!plan)return;
            const draft=changes(groups.map(g=>g===group?{...g,blocks:plan.values.map((raw,i)=>({...plan.values.states[i],raw}))}:g));
            const result=await editFigure(null,{name,edits:draft});
            if(result?.reference===name&&result.target&&b.el.isConnected){
                const dir=result.target===name?'':result.target.slice(0,-name.length-1);
                plan.values.states[plan.at]={imagesDir:dir};
                submit(raw,plan);
            }
            return;
        }
        if(kind==='table'){
            const form=document.createElement('fieldset');helper=form;form.className='insert-table';
            const fields=[];
            for(const caption of ['行数','列数']){
                const label=document.createElement('label');label.textContent=caption;
                const field=document.createElement('input');field.type='number';field.required=true;field.min='1';field.max='32';field.value='2';
                label.append(field);form.append(label);fields.push(field);
            }
            const ok=document.createElement('button');ok.type='button';ok.textContent='表を挿入';form.append(ok);
            ok.addEventListener('click',e=>{
                e.preventDefault();const [rows,cols]=fields.map(f=>f.valueAsNumber);
                if(![rows,cols].every(v=>Number.isSafeInteger(v)&&v>0&&v<=32))return;
                const lines=Array.from({length:rows},(_,i)=>Array.from({length:cols},(_,k)=>'|セル'+(i+1)+'・'+(k+1)).join(' '));
                submit('[cols="'+Array(cols).fill('1').join(',')+'"]\n|===\n'+lines.join('\n')+'\n|===');
            });
            form.addEventListener('keydown',e=>{if(e.key==='Enter'&&e.target!==ok){e.preventDefault();ok.click();}if(e.key==='Escape'){e.preventDefault();off();input.focus();}});
            form.addEventListener('focusout',()=>queueMicrotask(()=>{if(helper===form&&!pointerTransfer&&!form.contains(document.activeElement)){off();finishUnfocused();}}));
            b.el.append(form);fields[0].focus();fields[0].select();return;
        }
        submit(insertions.get(kind).raw);
    }
    function showTableLayout(b,input){
        // Every line of a template table has the same number of PSV cells. A
        // cell span, user-defined column syntax or delimiter remains local raw text.
        const source=input.value, lines=source.split('\n');
        const head=lines[0].match(/^\[cols="(1(?:,1)*)"(,options="header")?\]$/);
        if(!head||lines[1]!=='|==='||lines.at(-1)!=='|===')return false;
        const columns=head[1].split(',').length, rows=lines.slice(2,-1);
        if(!rows.length||rows.some(r=>!r.startsWith('|')||r.includes('\\')||r.slice(1).split('|').length!==columns))return false;
        const form=document.createElement('fieldset');helper=form;form.className='table-options';
        const legend=document.createElement('legend');legend.textContent='表の設定';form.append(legend);
        const fields=[['行数',rows.length],['列数',columns]].map(([caption,count])=>{
            const field=document.createElement('input'),label=document.createElement('label');
            field.type='number';field.min='1';field.max=String(Math.max(count,32));field.value=String(count);
            label.append(caption,field);form.append(label);return field;
        });
        const consent=document.createElement('input'),confirm=document.createElement('label');
        consent.type='checkbox';confirm.append(consent,'末尾の行・列とその内容を削除');confirm.hidden=true;form.append(confirm);
        const update=()=>{confirm.hidden=!(fields[0].valueAsNumber<rows.length||fields[1].valueAsNumber<columns);if(confirm.hidden)consent.checked=false;};
        fields.forEach(f=>f.addEventListener('input',update));
        const ok=document.createElement('button');ok.type='button';ok.textContent='表に反映';form.append(ok);
        ok.addEventListener('click',()=>{
            const [r,c]=fields.map(f=>f.valueAsNumber);update();
            if(!fields.every(f=>f.reportValidity())||!Number.isInteger(r)||!Number.isInteger(c)||!confirm.hidden&&!consent.checked)return;
            const data=Array.from({length:r},(_,i)=>{
                const row=rows[i]?.slice(1).split('|')||[];
                // Reuse unchanged cell bytes, including their original spaces.
                for(let j=row.length;j<c;j++)row.push('セル'+(i+1)+'・'+(j+1)+(j+1<c?' ':''));
                return '|'+row.slice(0,c).join('|');
            });
            const raw=['[cols="'+Array(c).fill('1').join(',')+'"'+(head[2]||'')+']','|===',...data,'|==='].join('\n');
            setText(raw,0);off();input.focus();
        });
        form.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();e.stopPropagation();off();input.focus();}});
        form.addEventListener('focusout',()=>queueMicrotask(()=>{if(helper===form&&!pointerTransfer&&!form.contains(document.activeElement)){off();finishUnfocused();}}));
        b.el.append(form);fields[0].focus();fields[0].select();return true;
    }
    function showHelper(){
        if(!active||active.input.readOnly)return;
        let {block:b,input}=active;
        if(active.cellStart!==undefined){finish();edit(b,0);input=active.input;}
        off();
        if(active.inline&&active.inline.marker!==null){inlineStyleMenu(b,input);return;}
        const macros=[...input.value.matchAll(/(?<![\\\w])image:{1,2}[^\s[\]]+\[[^\]\n]*\]/gu)];
        const index=macros.findIndex(m=>m.index<=input.selectionStart&&input.selectionStart<=m.index+m[0].length);
        if(index>=0||b.group.kind==='image'){
            imageFields(b,input,Math.max(0,index),active.inline?.holder||b.el);
            const field=b.el.querySelector('.image-options input');
            if(field){field.focus();field.select();return;}
        }
        if(showTableLayout(b,input))return;
        if(active.block.group.literal)return;
        const sel=document.createElement('select');helper=sel;sel.setAttribute('aria-label','要素の種類');
        for(const [p,n] of [['','段落'],['= ','文書の題名'],['== ','見出し 1'],['=== ','見出し 2'],['==== ','見出し 3'],['===== ','見出し 4'],['====== ','見出し 5'],['* ','箇条書き'],['. ','番号付きリスト']])
            if(p!=='= '||canTitle(active.block))sel.add(new Option(n,p));
        const inserts=document.createElement('optgroup');inserts.label='カーソル位置に挿入';
        for(const {key,label} of insertions.values()){
            const option=new Option(label+'を挿入','insert:'+key);
            option.disabled=key==='drawing'&&!figuresAvailable;inserts.append(option);
        }
        sel.append(inserts);
        sel.value=parts(active.input.value)[1]||'';sel.size=sel.options.length;
        active.block.el.append(sel);sel.focus();
        sel.addEventListener('change',()=>sel.value.startsWith('insert:')?insertAtCaret(sel.value.slice(7)):changeKind(sel.value));
        sel.addEventListener('keydown',e=>{if(e.key==='Escape'){e.preventDefault();active.input.focus();off();}});
        sel.addEventListener('blur',()=>queueMicrotask(()=>{if(helper!==sel)return;off();finishUnfocused();}));
    }
    // The parser has paired each source panel with its owner. Keep that
    // identity through live-block replacement; rendered labels aren't unique.
    const sourcePanels=new Map([...document.querySelectorAll('[data-source-panel]')].map(el=>[el.dataset.sourcePanel,el]));
    let selectedPanel=null;
    function selectSourceOwner(target){
        const anchor=target?.closest?.('[data-source-panel],[data-source-owner]');
        const panel=sourcePanels.get(anchor?.dataset.sourcePanel??anchor?.dataset.sourceOwner)??null;
        if(panel===selectedPanel){
            if(panel&&!panel.contains(target))panel.open=false;
            return;
        }
        if(selectedPanel){selectedPanel.open=false;selectedPanel.hidden=true;}
        selectedPanel=panel;
        if(panel)panel.hidden=false;
    }
    document.addEventListener('focusin',e=>selectSourceOwner(e.target));
    document.addEventListener('click',e=>selectSourceOwner(e.target.isConnected?e.target:document.activeElement));
    window.addEventListener('blur',()=>selectSourceOwner(null));
    document.addEventListener('keydown',e=>{
        if(e.altKey&&e.key==='Enter'&&!e.isComposing&&!composing){
            e.preventDefault();e.stopPropagation();
            if(selectedPanel){selectedPanel.open=true;selectedPanel.querySelector('summary').focus();}
        }
    },true);
    let metadataAnchor, metadataSpace, metadataDisplay, metadataObserver, metadataRaf=0, metadataToken=0;
    function notifyMetadataPosition(){
        if(!metadataSpace || metadataRaf)return;
        metadataRaf=requestAnimationFrame(()=>{
            metadataRaf=0;if(!metadataSpace)return;
            const {x,y,width,height}=metadataSpace.getBoundingClientRect();
            port?.postMessage({type:'metadata-position',token:metadataToken,x,y,width,height,scroll:scrollY});
        });
    }
    let hiddenEntryParts=[];
    function releaseMetadataSpace(){
        for(const el of hiddenEntryParts)el.hidden=false;
        hiddenEntryParts=[];
        metadataObserver?.disconnect();metadataObserver=null;
        window.removeEventListener('scroll',notifyMetadataPosition);
        window.removeEventListener('resize',notifyMetadataPosition);
        if(metadataSpace){metadataSpace.remove();metadataAnchor.style.display=metadataDisplay;metadataSpace=null;}
    }
    function reserveMetadataSpace(height,line,token,part){
        releaseMetadataSpace();metadataToken=token;
        if(part!=null){
            const row=ordered().filter(b=>b.group.line===line&&b.el.dataset.entryPart);
            metadataAnchor=row.find(b=>b.group.part===part)?.el;
            hiddenEntryParts=row.filter(b=>b.el!==metadataAnchor).map(b=>b.el);
            for(const el of hiddenEntryParts)el.hidden=true;
        }else if(!metadataAnchor?.isConnected||Number(metadataAnchor.dataset.metadataLine)!==line)
            metadataAnchor=document.querySelector('[data-metadata-line="'+line+'"]');
        if(!metadataAnchor){port?.postMessage({type:'metadata-position',token,x:0,y:0,width:0,height:0,scroll:scrollY});return;}
        const rect=metadataAnchor.getBoundingClientRect();
        metadataDisplay=metadataAnchor.style.display;
        metadataSpace=document.createElement('div');
        metadataSpace.style.height=height+'px';
        metadataSpace.style.width=(part==null?rect.width:Math.max(rect.width,innerWidth-rect.left-16))+'px';metadataSpace.style.maxWidth='100%';
        metadataSpace.setAttribute('aria-hidden','true');
        metadataAnchor.before(metadataSpace);metadataAnchor.style.display='none';
        metadataSpace.scrollIntoView({block:"nearest"});
        metadataObserver=new ResizeObserver(notifyMetadataPosition);metadataObserver.observe(metadataSpace);
        window.addEventListener('scroll',notifyMetadataPosition,{passive:true});
        window.addEventListener('resize',notifyMetadataPosition);
        notifyMetadataPosition();
    }
    function metadataOwner(target){
        if(target.closest('textarea,input,button,summary,details[data-source-drawer],.table-cell-menu'))return null;
        // An open range editor owns its excerpt as well as its directive input.
        if(active?.quoteView && active.block.el.contains(target))return null;
        if(target.closest('[data-diagram-line],.drawio-handle') ||
            target.closest('img[data-edit-image-target]')?.closest('[data-live-id]') && target.closest('[data-block-origin]')?.dataset.originContext!=='image')return null;
        let block=target.closest('[data-block-origin]');
        if(block?.dataset.originContext==='paragraph' && block.dataset.metadataLine==null)
            {
                const parent=block.parentElement?.closest('[data-block-origin]');
                if(parent?.dataset.blockSource)block=parent;
            }
        return block?.dataset.metadataLine!=null&&!(block.dataset.metadataChildren&&target.closest(block.dataset.metadataChildren))?block:null;
    }
    document.addEventListener('pointerdown',event=>{
        if(!metadataSpace||event.button!==0)return;
        const caret=document.caretRangeFromPoint(event.clientX,event.clientY);
        const destination=caret&&point(caret.startContainer,caret.startOffset);
        const target=destination?.b??ordered().find(b=>b.el===event.target.closest('[data-live-id]'));
        const owner=target?.el.dataset.entryPart?null:metadataOwner(event.target);
        const ownerLine=owner?Number(owner.dataset.metadataLine):null;
        const cell=event.target.closest('button.table-value-action')?.closest('td,th');
        let offset=destination?.pos??null;
        if(cell){offset=null;if(caret&&cell.contains(caret.startContainer)){
            const range=document.createRange();range.selectNodeContents(cell);range.setEnd(caret.startContainer,caret.startOffset);offset=range.toString().length;
        }}
        port?.postMessage({type:'metadata-destination',token:metadataToken,ownerLine,hit:blockHit(event,owner),line:target?.group.line??-1,part:target?.group.part??0,offset,row:cell?.parentElement.rowIndex??null,column:cell?.cellIndex??null});
    },true);
    // Only collect browser coordinates here; the host resolves them against
    // physical lines within the parser-owned source range.
    function blockHit(event,owner){
        if(!owner?.dataset.blockSource)return null;
        const caret=document.caretRangeFromPoint(event.clientX,event.clientY);
        const n=caret?.startContainer;
        if(n?.nodeType!==Node.TEXT_NODE || !owner.contains(n))return null;
        const parent=n.parentElement, paragraph=parent.closest('[data-origin-context="paragraph"]');
        if(parent.closest('[data-generated-inline]'))return null;
        const title=parent.closest('[data-block-title]');
        let scope='metadata', target=parent, line=-1, count=0, generatedPrefix=0;
        if(title&&owner.contains(title)){scope='title';target=title;generatedPrefix=Number(title.dataset.blockTitle);}
        else if(paragraph && owner.contains(paragraph)){
            scope='paragraph';target=parent.closest('p')??paragraph;
            line=Number(paragraph.dataset.blockOrigin);count=Number(paragraph.dataset.originLines);
        }else{
            const body=parent.closest('pre,[data-stem-body]') ??
                (owner.dataset.originContext==='pass'?parent.closest('[data-origin-context="pass"]'):null);
            if(body && owner.contains(body)){scope='body';target=body;}
        }
        const prefix=document.createRange();prefix.selectNodeContents(target);
        prefix.setEnd(n,caret.startOffset);
        const column=prefix.toString().length;
        const links=[...target.querySelectorAll('[data-link-notice]')].map(notice=>{
            const before=document.createRange();before.selectNodeContents(target);before.setEndBefore(notice);
            const noticeStart=before.toString().length;
            return {labelStart:noticeStart-Number(notice.dataset.linkNotice),noticeStart,noticeEnd:noticeStart+notice.textContent.length};
        });
        return {line,text:target.textContent,column,count,scope,generatedPrefix,links};
    }
    function openListEntry(el,offset){
        const last=undo.at(-1);
        const beforeFrame=last?frameState(groups,undo,{group:groups.indexOf(last.changes[0].g),index:last.index,offset:last.caret}):null;
        port?.postMessage({type:'edit-list-entry',line:Number(el.dataset.liveLine),part:Number(el.dataset.entryPart),offset,beforeFrame});
    }
    document.addEventListener('click',event=>{
        if(event.button || event.detail>1 || getSelection()?.toString())return;
        const label=event.target.closest('[data-entry-part]');
        if(label && !event.target.closest('textarea,button,input')){
            const caret=document.caretRangeFromPoint(event.clientX,event.clientY);
            const at=caret&&point(caret.startContainer,caret.startOffset);
            event.stopPropagation();
            openListEntry(label,at?.b.el===label?at.pos:0);return;
        }
        const block=metadataOwner(event.target);if(!block)return;
        const line=block.dataset.metadataLine;
        event.stopPropagation();
        if(!metadataSpace)metadataAnchor=block;
        port?.postMessage({type:'edit-element-metadata',line:Number(line),hit:blockHit(event,block)});
    },true);
    const controls=[...document.querySelectorAll('[data-edit-line]')];
    // Asciidoctor wraps paragraphs and lists in separate anonymous divs. Flatten
    // only the wrappers proven to contain that block alone, never a section,
    // table, or unrelated content. Regions then model consecutive source slots,
    // independent of the list type currently being edited.
    function unwrapBlock(node){
        const wrapper=node.parentElement;
        if(wrapper?.tagName==='DIV' && !wrapper.attributes.length &&
           [...wrapper.childNodes].every(n=>n===node || n.nodeType===Node.TEXT_NODE&&!n.textContent.trim()))
            wrapper.replaceWith(node);
    }
    const lists=new Map();
    for(const el of controls){
        if(el.dataset.editKind==='paragraph')unwrapBlock(el);
        const list=el.dataset.editKind==='item'?el.closest('ol,ul'):null;
        if(list&&!lists.has(list)){
            const simple=[...list.children].every(li=>li.tagName==='LI'&&li.children.length===1&&li.firstElementChild.dataset.editKind==='item');
            if(simple){unwrapBlock(list);lists.set(list,list.cloneNode(false));}
            else lists.set(list,null);
        }
        const g=register(el);
        if(list&&lists.get(list)){
            g.listTemplate=lists.get(list);
            list.before(g.anchor,...g.blocks.map(b=>b.el));
        }
    }
    for(const [list,template] of lists)if(template)list.remove();
    // Section wrappers are presentation-only in the sanitized document. A section
    // consisting entirely of these editable flow blocks can also be flattened.
    // A wrapper containing any uneditable content stays in its original place.
    const flowNodes=new Set(groups.filter(g=>!g.literal&&(g.kind!=='item'||g.listTemplate)).flatMap(g=>[g.anchor,...g.blocks.map(b=>b.el)]));
    for(const wrapper of [...document.querySelectorAll('div:not([class])')].reverse()){
        if(!wrapper.attributes.length&&wrapper.childNodes.length&&
            [...wrapper.childNodes].every(n=>flowNodes.has(n)||n.nodeType===Node.TEXT_NODE&&!n.textContent.trim()))
            wrapper.replaceWith(...Array.from(wrapper.childNodes));
    }
    const tail=document.body.appendChild(document.createElement('p'));register(tail,true);
    const writable=g=>!g.literal && (g.kind!=='item'||g.listTemplate);
    function adjacent(left,right){
        if(!right.joinBefore || left.anchor.parentNode!==right.anchor.parentNode)return false;
        let n=left.blocks.at(-1).el.nextSibling;
        while(n&&n.nodeType===Node.TEXT_NODE&&!n.textContent.trim())n=n.nextSibling;
        return n===right.anchor;
    }
    for(let i=0;i<groups.length;){
        const first=groups[i];
        if(!writable(first)){i++;continue;}
        let end=i+1;
        while(end<groups.length&&writable(groups[end])&&adjacent(groups[end-1],groups[end]))end++;
        const region={el:document.createElement('div'),groups:groups.slice(i,end)};
        first.anchor.before(region.el);
        for(const g of region.groups)g.region=region;
        listRegions.push(region);
        i=end;
    }
    layoutLists();
    document.addEventListener('keydown',e=>{
        if(e.defaultPrevented || composing||e.isComposing)return;
        if(!(e.ctrlKey||e.metaKey)){
            if(e.shiftKey && (e.key==='ArrowLeft'||e.key==='ArrowRight') && selected()){
                const sel=getSelection(), old=[sel.anchorNode,sel.anchorOffset,sel.focusNode,sel.focusOffset];
                sel.modify('extend',e.key==='ArrowLeft'?'backward':'forward','character');
                const span=selected();
                if(span && !between(span[0],span[2]) || !sel.isCollapsed && !span)sel.setBaseAndExtent(...old);
                e.preventDefault();return;
            }
            if(!e.altKey && (e.key==='Backspace'||e.key==='Delete'||e.key.length===1) &&
                replaceSelection(e.key.length===1?e.key:''))e.preventDefault();
            return;
        }
        const key=e.key.toLowerCase();
        if(key==='z'||key==='y'){e.preventDefault();history(key==='y'||e.shiftKey);}
        if(key==='s'){e.preventDefault();port?.postMessage('save-document');}
    });
    // A pointer gesture moves focus before its click/contextmenu is dispatched.
    // Hold the old layout for any button, until the activation is handled or the
    // gesture ends. Keyboard focus and leaving the window need no such hold.
    document.addEventListener('pointerdown',e=>{
        // Focusing a second control inside the same block also blurs the first.
        // Keep its form alive until pointer activation has reached the destination.
        pointerTransfer=(active||helper?.classList.contains('table-cell-menu')&&helper.contains(e.target))&&document.activeElement!==e.target?{}:false;
    },true);
    function releasePointer(){
        pointerTransfer=false;
        finishUnfocused();
    }
    function completePointer(){
        if(!pointerTransfer)return;
        const transfer=pointerTransfer;
        // The browser dispatches click/contextmenu around pointerup; let the
        // destination consume that activation before painting the old block.
        setTimeout(()=>{if(pointerTransfer===transfer)releasePointer();},0);
    }
    for(const event of ['click','contextmenu','auxclick','pointerup','pointercancel'])
        window.addEventListener(event,completePointer);
    // Releasing over another frame does not deliver pointerup here.
    window.addEventListener('pointerout',e=>{if(!e.relatedTarget)completePointer();});
    document.addEventListener('keydown',()=>{if(pointerTransfer)releasePointer();},true);
    window.addEventListener('blur',()=>{pointerTransfer=false;if (!composing && active) finish();});
    window.addEventListener('message',function connect(e){
        if(e.source!==parent||e.data?.type!=='ascii-visual-connect'||!e.ports[0])return;
        window.removeEventListener('message',connect);port=e.ports[0];traceHistory=e.data.traceHistory===true;
        for(const site of e.data.listEntries||[]){
            const b=groups.find(g=>g.line===site.line&&g.part===site.part)?.blocks[0];
            if(b)b.el.dataset.entryPart=String(site.part);
        }
        figuresAvailable=e.data.figures===true&&insertions.has('drawing');
        if(figuresAvailable){
            const option=helper?.querySelector('option[value="insert:drawing"]');
            if(option)option.disabled=false;
            for(const image of document.querySelectorAll('img[data-editable-diagram]'))syncFigureHandle(image);
        }
        port.onmessage=({data,ports})=>{
            if(data?.type==='appearance'){ports[0]?.postMessage(replaceAppearance(data.layout));return;}
            if(data?.type==='colored-code'){
                const b=groups.flatMap(g=>g.blocks).find(b=>b.id===data.id);
                if(!b||b.colorRevision!==data.revision||typeof data.html!=='string')return;
                b.coloredHtml=data.html;b.coloredRaw=b.raw;
                if(active?.block!==b){if(b.el.isConnected)paint(b);return;}
                const input=active.input;if(composing||input.value!==b.raw)return;
                const mirror=document.createElement('div');mirror.className='code-mirror';mirror.setAttribute('aria-hidden','true');
                mirror.style.font=input.style.font;mirror.style.marginBlock=input.style.marginBlock;mirror.innerHTML=data.html;
                b.el.querySelector('.code-mirror')?.remove();input.before(mirror);input.classList.add('colored-input');
                return;
            }
            if(data?.type==='metadata-space'){
                if(data.height>0)reserveMetadataSpace(data.height,data.line,data.token,data.part);
                else {releaseMetadataSpace();if(data.focus)(metadataAnchor?.closest('[data-live-id]')??metadataAnchor)?.focus({preventScroll:true});}
                return;
            }
            if(data?.type==='metadata-scroll'){window.scrollTo(0,data.scroll);return;}
            if(data?.type==='insert-element'){insertAtCaret(data.kind);return;}
            if(data?.type==='history-focus-activate'){
                pendingHistoryFocus?.(data.keepFocus);return;
            }
            if(data?.type==='focus-list-item'){
                const restoreViewport=()=>{
                    // A replacement document starts at the top. Reveal the final editor
                    // from the previous reading position, not from that fresh origin.
                    if(data.focus.viewportY==null||!active)return;
                    window.scrollTo({top:data.focus.viewportY,behavior:'instant'});
                    active.input.scrollIntoView({block:'nearest',inline:'nearest',behavior:'instant'});
                };
                const diagnosticBefore=traceHistory?focusTrace():null;
                if(data.redo)restoreSteps(redo,data.redo);
                let restoreEditor;
                if(data.beforeFrame){
                    const prior=data.beforeFrame;
                    restoreSteps(undo,prior.undo);
                    for(const {group,state} of prior.current)rebuild(groups[group],Object.assign(state.map(s=>s.raw),{states:state}));
                    layoutLists();
                    restoreEditor=()=>{
                        const b=groups[prior.focus.group]?.blocks[prior.focus.index];
                        if(b){b.el.scrollIntoView({block:'nearest'});edit(b,prior.focus.offset);restoreViewport();}
                    };
                    dirty();
                } else {
                    restoreEditor=()=>{
                        const f=data.focus;
                        const g=groups.find(g=>g.line===f.line&&(f.rawOffset||f.displayOnly?g.part===f.part:g.listPrefix||g.kind==='paragraph'&&g.original==='{empty}'));
                        const b=g?.blocks[0];if(!b){
                            if(f.displayOnly){const owner=document.querySelector('[data-metadata-line="'+f.line+'"]');(owner?.closest('[data-live-id]')??owner)?.focus({preventScroll:true});}
                            return;
                        }
                        b.el.scrollIntoView({block:'nearest'});
                        if(f.displayOnly){b.el.focus({preventScroll:true});return;}
                        if(f.cellRow!=null&&f.cellColumn!=null){
                            const cell=localTable(b)?.rows[f.cellRow]?.cells[f.cellColumn];
                            if(cell&&editInsertedCell(b,cell,f.offset))return;
                        }
                        const prefix=g.listPrefix?.length??0;
                        edit(b,f.rawOffset?f.offset:prefix+f.offset);
                        if(active?.block===b){
                            if(f.selectAll)active.input.setSelectionRange(prefix,active.input.value.length);
                            else if(f.end!=null&&!active.input.readOnly)active.input.setSelectionRange(f.offset,f.end);
                            restoreViewport();
                        }
                    };
                }
                finishInitialRecovery();
                const restored=canFocus=>{
                    try{if(canFocus)restoreEditor();}
                    finally{if(traceHistory)port.postMessage({type:'history-focus-trace',state:{guardFocus:data.guardFocus,keepFocus:canFocus,canFocus,before:diagnosticBefore,after:focusTrace()}});}
                };
                if(!data.guardFocus){restored(true);return;}
                // The frame is now ready. Parent grants the current keyboard lease;
                // WebView2 may deliver native child focus after the parent call returns.
                const abort=new AbortController(), options={capture:true,signal:abort.signal};
                let granted=false;
                const complete=canFocus=>{
                    abort.abort();pendingHistoryFocus=null;
                    try{restored(canFocus);}finally{port.postMessage({type:'history-focus-complete'});}
                };
                const tryFocus=()=>{if(granted&&document.hasFocus())complete(true);};
                pendingHistoryFocus=keepFocus=>{if(!keepFocus){complete(false);return;}granted=true;tryFocus();};
                window.addEventListener('focus',tryFocus,options);
                window.addEventListener('pointerdown',()=>complete(false),options);
                window.addEventListener('keydown',()=>complete(false),options);
                port.postMessage({type:'history-focus-ready',state:traceHistory?focusTrace():null});
                return;
            }
            if(data?.type==='table-selection'){
                const selected=selectedTableCell;
                if(!selected||selected.id!==data.id)return;
                const {b,cell,raw,caption}=selected,result=data.result;
                cell.removeAttribute('data-table-selected');selectedTableCell=null;clearRange();
                if(!cell.isConnected||b.raw!==raw||active?.block===b||composing)return;
                if(result?.action==='source')edit(b,0);
                else if(result?.edit)applyTableChange(b,result.edit,result.expected,caption);
                else cell.focus({preventScroll:true});
                return;
            }
            if(data?.type==='formatted-boundary'){
                const f=formatRequest;
                if(!f||f.id!==data.id||!f.cell.isConnected||f.block.raw!==f.raw||active?.block===f.block||helper||composing)return;
                if(!data.edit){
                    f.cell.title='この境界は表の右クリックメニューから原文を編集できます。';f.hint=true;return;
                }
                showBoundary(f.block,f.cell,f.axis,f.at,f.edge,f.x,f.y,()=>{
                    if(f.cell.isConnected&&f.block.raw===f.raw&&active?.block!==f.block&&!composing)applyTableChange(f.block,data.edit,data.expected,f.caption);
                });return;
            }
            if(data?.type==='table-invalid'){
                const item=pending.get(data.id),b=item?.b;
                if(b&&b.revision===data.revision&&item.raw===b.raw){pending.delete(b.id);b.invalidTable=b.raw;if(active?.block!==b&&b.el.isConnected)paint(b);}
                return;
            }
            if(data?.type==='diagram-images'){
                if(data.revision!==diagramRevision)return;
                const sites=diagramSites();
                for(const {site,node} of sites){
                    const drawn=data.drawn.find(d=>d.id===site.id&&d.index===site.index);
                    if(drawn?.text!==undefined)updateDiagram(node,drawn.text,drawn.value??'作図を表示できません。');
                    else updateDiagram(node,site.blockRaw,'作図の位置を確認してください。');
                }
                return;
            }
            if(data?.type==='block-html'){
                const item=pending.get(data.id), b=item?.b;
                if(b && b.revision===data.revision && item.raw===b.raw){
                    pending.delete(b.id);b.rendered=b.raw;b.html=data.html;
                    if(active?.block!==b && b.el.isConnected)paint(b);
                    else if(active?.block===b&&active.quoteView&&active.initial===item.raw){
                        // A delayed resolver reply updates the excerpt without replacing the focused field.
                        active.quoteView.excerpt.innerHTML=data.html;
                    }
                    else if(active?.inline?.marker&&!composing&&!helper&&active.block===b&&document.activeElement===active.input){
                        // Apply the parser's result without ending the new inline edit.
                        const projected={...b,el:document.createElement('div')};
                        paintContent(projected);
                        const selected=inlineProjection(projected,active.inline.start)?.candidate;
                        if(selected?.end===active.inline.start+active.input.value.length){
                            const {input,inline}=active,at=input.selectionStart,end=input.selectionEnd,direction=input.selectionDirection;
                            inline.node=selected.node;
                            selected.node.replaceWith(inline.holder);
                            b.el.replaceChildren(...projected.el.childNodes);
                            input.focus({preventScroll:true});input.setSelectionRange(at,end,direction);
                        }
                    }
                }
                return;
            }
            if(data==='resume'){
                if(recoveringHistory)return;
                const focus=listRequestFocus;listRequestFocus=null;listPending=false;document.body.inert=false;
                if(focus?.b.el.isConnected){
                    if(focus.temporary!==undefined){
                        focus.b.raw=focus.temporary;
                        if(active?.block===focus.b)active.input.value=focus.temporary;
                        else paint(focus.b);
                        dirty();
                    }
                    edit(focus.b,focus.start);
                    if(active?.block===focus.b){active.input.focus({preventScroll:true});active.input.setSelectionRange(focus.start,focus.end);}
                }
                return;
            }
            pendingHistoryFocus?.(false);
            const value=changes();document.body.inert=true;ports[0]?.postMessage(value);
        };
        dirty();
    });
    parent.postMessage('ascii-visual-ready','*');
}
