// The parser knows block start lines, not the source of every rendered character.
// Partition the actual local file first; an uncertain visual match gets a labelled
// source disclosure, never a guessed write to the line that resembles its text.
const fence=/^(?:--|-{4,}|\.{4,}|_{4,}|\*{4,}|={4,}|\+{4,}|\/{4,}|[|!,:]={3,})$/;
function structural(context,line){
    if(context==='toc')return /^toc::\[.*\]$/.test(line);
    if(context==='thematic_break')return /^(?:'{3,}|-{3}|\*{3})$/.test(line);
    if(context==='page_break')return line==='<<<';
    if(context==='audio'||context==='video')return line.startsWith(context+'::');
    if(context==='ulist')return /^[*] +\[\[\[[^\]]+\]\]\]/.test(line);
    if(context==='table')return /^[|!,:]={3,}$/.test(line);
    if(context==='listing')return /^-{4,}$/.test(line);
    if(context==='literal')return /^\.{4,}$/.test(line);
    if(context==='quote'||context==='verse')return /^_{4,}$/.test(line);
    if(context==='example'||context==='admonition')return /^={4,}$/.test(line);
    if(context==='open')return line==='--';
    if(context==='sidebar')return /^\*{4,}$/.test(line);
    if(context==='stem'||context==='pass')return /^\+{4,}$/.test(line);
    return false;
}
function safeNeighbor(node){
    return node.closest('table, ul, ol, dl, blockquote, figure')||node;
}
export function attachSourceRegions(root,lines,nodes,slots,anchors,units){
    const occupied=new Uint8Array(lines.length);
    const places=[];
    for(const [node,a] of anchors){
        if(a.line>=0&&a.line<lines.length&&root.contains(node))places.push({node,...a});
    }
    for(const slot of slots)occupied.fill(1,slot.line,slot.line+(slot.count||1));
    for(const [node,slot] of nodes)if(root.contains(node))places.push({node,line:slot.line,context:null});
    places.sort((a,b)=>a.line-b.line);
    // Keep source that has no visual text reachable without adding a second
    // always-visible copy to the document. Only an immediately adjacent parser
    // owner receives element metadata. Other source stays in the document drawer.
    const drawers=new Map(),metadata=line=>/^(?:\[[^\n]*\]|\.[^\s.].*)$/.test(line);
    function safePlacement(node){
        let outer=safeNeighbor(node);
        for(let p=outer.parentElement;p&&p!==root;p=p.parentElement)
            if(p.matches('table,ul,ol,dl,li,blockquote,figure,pre,p,[data-edit-line]'))outer=p;
        return outer;
    }
    function nearestOwner(line,from,to){
        let target;
        if(lines[line]==='+'){
            // A continuation belongs to its own item even if Asciidoctor
            // nests that list inside another list (such as Q&A).
            target=places.find(p=>p.line===line-1&&p.node.closest('li'));
            return target?.node.closest('li')??null;
        }else if(metadata(lines[line])){
            let body=line+1;while(body<lines.length&&metadata(lines[body]))body++;
            target=places.find(p=>p.line===body);
            if(!target&&fence.test(lines[body]||''))
                target=places.find(p=>p.line===body+1);
        }else if(fence.test(lines[line])&&to>from+1){
            target=places.find(p=>p.line>=from&&p.line<to);
        }
        if(!target)return null;
        return safePlacement(target.node);
    }
    function drawer(owner){
        if(drawers.has(owner))return drawers.get(owner);
        const el=document.createElement('details'), label=document.createElement('summary');
        el.dataset.sourceDrawer=owner?'element':'document';
        if(!owner)label.textContent='文書設定・非表示の原文';
        el.append(label);
        if(owner){
            const key=String(drawers.size);
            owner.dataset.sourceOwner=key;
            // An outer owner can consist entirely of nested owners (e.g. Q&A).
            if(!owner.hasAttribute('data-edit-line'))owner.tabIndex=0;
            el.dataset.sourcePanel=key;
            el.hidden=true;
            label.textContent='属性・区切り';
            // Keep the panel outside the list/table even for an individual item.
            safePlacement(owner).before(el);
        }else root.append(el);
        drawers.set(owner,el);return el;
    }
    for(const [from,to] of units){
        for(let start=from;start<to;){
            if(occupied[start]||!lines[start].trim()){start++;continue;}
            let end=start+1;while(end<to&&!occupied[end])end++;
            const original=lines.slice(start,end).join('\n'), line=start;
            const candidate=start===from&&end===to?places.find(a=>a.line===start&&structural(a.context,lines[start])&&!a.node.hasAttribute('data-edit-line')&&!a.node.querySelector('[data-edit-line]')):null;
            const node=candidate?.node||document.createElement('span');
            if(candidate && ['toc','thematic_break','page_break','audio','video'].includes(candidate.context)){
                node.dataset.definition='true';
                if(candidate.context==='page_break'&&!node.textContent.trim())node.textContent='改ページ';
            }
            if(!candidate){
                node.dataset.sourceOnly='true';
                node.setAttribute('aria-label',end===start+1?'原文 '+(line+1)+' 行目':'原文 '+(line+1)+'–'+end+' 行目');
                drawer(nearestOwner(line,from,to)).append(node);
            }
            node.dataset.editLine=String(line);node.dataset.editKind='range';node.dataset.editPart='0';
            node.dataset.liveRaw=original;node.dataset.syntaxPrefix='';
            slots.push({line,original,count:end-start,kind:'range',part:0,offset:0,prefix:''});
            start=end;
        }
    }
}
