// Used inside the preview frame. Never infer a cell from its displayed value alone:
// authored PSV rows, DOM order/sections and every cell must agree.
export function tableGrid(raw, table) {
    const lines=raw.split('\n'), open=lines.indexOf('|===');
    if(open<0 || lines.at(-1)!=='|===' || lines.indexOf('|===',open+1)!==lines.length-1)return null;
    let attr=-1, cols=null, explicitHeader=false, layout=true, weight=null;
    for(let i=0;i<open;i++){
        if(/^\.[^\s.]/.test(lines[i])||/^\[\[[^\[\]]+\]\]$/.test(lines[i]))continue;
        const match=lines[i].match(/^\[(?:cols="([1-9]\d*(?:,[1-9]\d*)*)"(?=,|\]))?(?:,?options="(header)")?\]$/);
        if(!match||attr!==-1)return null;
        attr=i;cols=match[1]?.split(',').length;explicitHeader=!!match[2];
        if(match[1]){
            const weights=match[1].split(',');weight=weights[0];
            if(weights.some(w=>w!==weight))layout=false;
        }
    }
    const rows=[], dom=[...table.rows];let headerGap=false;
    for(let i=open+1;i<lines.length-1;i++){
        if(lines[i]===''){
            if(rows.length===1)headerGap=true;
            continue;
        }
        if(!lines[i].startsWith('|')||lines[i].includes('\\'))return null;
        const parts=lines[i].slice(1).split('|'), row=dom[rows.length];
        cols??=parts.length;
        if(!row||parts.length!==cols||row.cells.length!==cols)return null;
        const plain=[];
        for(let j=0;j<cols;j++){
            const cell=row.cells[j],value=parts[j].trim(), editor=cell.querySelector(':scope > textarea.live-input');
            if(cell.colSpan!==1||cell.rowSpan!==1)return null;
            plain[j]=!!(editor||!cell.querySelector(':not(p)')&&cell.querySelectorAll('p').length<=1)&&
                (editor?editor.value:cell.textContent.trim())===value&&!/[\r\n\\|]/.test(value);
            if(!plain[j])layout=false;
        }
        rows.push({line:i,parts,plain});
    }
    const head=table.tHead?.rows.length||0;
    if(!rows.length||dom.length!==rows.length||table.tFoot||head!==Number(explicitHeader||headerGap))return null;
    const can=(axis,at,remove)=>layout&&Number.isInteger(at)&&at>=0&&(
        axis==='row' ? at>=head && (remove?at<rows.length && rows.length-head>1:at<=rows.length) :
        axis==='column' && (remove?at<cols && cols>1:at<=cols));
    function change(axis,at,remove){
        if(!can(axis,at,remove))return null;
        const next=[...lines], lineMap=lines.map((_,i)=>i);
        if(axis==='row'){
            const i=rows[at]?.line??lines.length-1;
            next.splice(i,Number(remove),...(remove?[]:['|'.repeat(cols)]));
            lineMap.splice(i,Number(remove),...(remove?[]:[-1]));
            if(remove&&!head){
                // A gap immediately after the first body row would create an implicit heading.
                const first=rows[at===0?1:0].line, gap=lineMap.indexOf(first)+1;
                let end=gap;
                while(next[end]==='')end++;
                next.splice(gap,end-gap);
                lineMap.splice(gap,end-gap);
            }
        }else{
            for(const {line,parts} of rows){
                const row=[...parts];row.splice(at,Number(remove),...(remove?[]:['']));next[line]='|'+row.join('|');
            }
            if(weight!==null)next[attr]=next[attr].replace(/cols="[1-9]\d*(?:,[1-9]\d*)*"/,'cols="'+Array(cols+(remove?-1:1)).fill(remove&&cols===2?'1':weight).join(',')+'"');
        }
        return {raw:next.join('\n'),lineMap};
    }
    function cellAt(ri,ci){
        const row=rows[ri],part=row?.parts[ci];if(part===undefined||!row.plain[ci])return null;
        const start=lines.slice(0,row.line).reduce((n,s)=>n+s.length+1,0)+1+
            row.parts.slice(0,ci).reduce((n,s)=>n+s.length+1,0)+part.length-part.trimStart().length;
        return {start,value:part.trim()};
    }
    return {rows:rows.length,cols,head,layout,can,change,cellAt};
}

// Ignore editing decoration and paragraph wrappers in a plain table cell. For
// the other cells retain the rendered content, nested tags and span geometry.
export function tableSignature(table) {
    if(!table)return null;
    const structure=node=>node.nodeType===3?node.data:[node.tagName,...[...node.childNodes].map(structure)];
    return [...table.rows].map(row=>({section:row.parentElement.tagName,cells:[...row.cells].map(cell=>({
        tag:cell.tagName,colSpan:cell.colSpan,rowSpan:cell.rowSpan,text:cell.textContent.trim(),
        shape:!cell.querySelector(':not(p)')&&cell.querySelectorAll('p').length<=1?'':JSON.stringify(structure(cell))
    }))}));
}

// Attribute snapshots belong to the opened source. If a referenced definition
// (or a transitive reference in its value) changes in the same draft, save that
// change separately or intentionally edit the table's local source.
export function tableAttributeConflict(raw, entries, line) {
    const refs=text=>[...text.matchAll(/\{([a-z0-9][a-z0-9_-]*)\}/gi)].map(m=>m[1].toLowerCase());
    const names=new Set(refs(raw));
    if(!names.size)return false;
    const changed=new Set(), definitions=new Map();
    const assignments=text=>{
        const result=new Map();
        for(const row of text.split('\n')){
            const match=row.match(/^:!?([a-z0-9][a-z0-9_-]*)!?:.*$/i);
            if(!match)continue;
            const name=match[1].toLowerCase(), rows=result.get(name)??[];
            rows.push(row);result.set(name,rows);
        }
        return result;
    };
    for(const entry of entries){
        if(line>=0&&entry.line>line)continue;
        const before=assignments(entry.before),after=assignments(entry.after);
        for(const name of new Set([...before.keys(),...after.keys()])){
            const old=before.get(name)??[],next=after.get(name)??[];
            if(JSON.stringify(old)!==JSON.stringify(next))changed.add(name);
            definitions.set(name,[...(definitions.get(name)??[]),...old.flatMap(refs),...next.flatMap(refs)]);
        }
        if(entry.before!==entry.after&&/^= /.test(entry.before))changed.add('doctitle');
    }
    for(const name of names)for(const dependency of definitions.get(name)??[])names.add(dependency);
    return [...names,'attribute-missing','attribute-undefined'].some(name=>changed.has(name));
}
